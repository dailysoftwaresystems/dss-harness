using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How the tests of Node's own runner are found by name, given and held, as 22.12.0 measured them (<c>fixtures/shards/node</c>):
/// its default patterns, and the events a reporter is told (<see cref="ShardReporterTests"/>).
/// </summary>
public sealed class NodeTestShardsTests : IDisposable, IListsItsFixture<NodeTestShards>
{
    private readonly TempDirectory _temp = new();

    private readonly NodeTestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Node's runner is known by <c>node</c> given <c>--test</c> before any file, with Node's own options before it, and by
    /// nothing else: a <c>--test</c> after a script is the script's own.
    /// </summary>
    [Theory]
    [InlineData("node|script.js|--test", false)]
    [InlineData("node|--test", true)]
    [InlineData("node|--no-warnings|--test|test/a.test.mjs", true)]
    [InlineData("node|--import|./setup.mjs|--test", true)]
    [InlineData("node|script.js", false)]
    [InlineData("node", false)]
    [InlineData("node|--test-only|x", false)]
    [InlineData("node|--env-file=.env|app.js", false)]
    public void It_is_known_by_node_given_test(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// Where its command names no file, the files are found as Node 22 finds them (<c>**/{test,test/**/*,test-*,*[._-]test}.?(c|m)js</c>):
    /// a <c>.js</c>, <c>.cjs</c> or <c>.mjs</c> file named <c>test</c>, <c>test-</c> and more, or more and <c>.test</c>,
    /// <c>_test</c> or <c>-test</c>, anywhere, and every one below a directory named <c>test</c>, never below
    /// <c>node_modules</c>; a name that merely holds <c>test</c>, a directory of another name, and a file of another
    /// language are none. Each is a unit named from where the tests start.
    /// </summary>
    [Fact]
    public async Task The_files_node_would_take_by_their_names_are_the_units()
    {
        foreach (var file in (string[])[
                     "test/a.test.mjs", "test/sub/b_test.js", "test/c-test.js", "test/helper.js", "test/d_spec.js", "src/x.test.js", "src/keep.js",
                     "src/test.js", "src/test-util.mjs", "src/my_test.cjs", "src/contest.js", "src/x.test.ts", "lib/testing/x.js", "test.ts",
                     "node_modules/dep/x.test.js", "node_modules/test/x.js", "docs/test-styles.css",
                 ])
        {
            _temp.WriteFile(file, string.Empty);
        }

        var listing = await _strategy.ListAsync(Tests("node|--test"), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "src/my_test.cjs", "src/test-util.mjs", "src/test.js", "src/x.test.js", "test/a.test.mjs", "test/c-test.js", "test/d_spec.js",
                "test/helper.js", "test/sub/b_test.js",
            ],
            listing.Units.Select(unit => unit.Name));
        Assert.All(listing.Units, unit => Assert.Equal((unit.Name, unit.Name), (unit.Source, unit.Given)));
    }

    /// <summary>The files the command names are the units, as they are given; one that is no file is refused, and a pattern is refused before anything is built.</summary>
    [Fact]
    public async Task The_files_the_command_names_are_the_units_as_they_are_given()
    {
        _temp.WriteFile("test/a.test.mjs", string.Empty);
        _temp.WriteFile("test/helper.js", string.Empty);

        var listing = await _strategy.ListAsync(Tests("node|--test|test/helper.js|test/a.test.mjs"), TestContext.Current.CancellationToken);

        Assert.Equal(["test/helper.js", "test/a.test.mjs"], listing.Units.Select(unit => unit.Name));
        Assert.Equal(
            "node --test is told to test 'test/nothing.test.mjs', which is no file below where the tests start. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(
                () => _strategy.ListAsync(Tests("node|--test|test/nothing.test.mjs"), TestContext.Current.CancellationToken))).Message);
        Assert.Equal(
            "its args name the pattern 'test/**/*.test.mjs', and the files are found here by name as Node finds them: give the files, or none",
            _strategy.Problem(Tests("node|--test|test/**/*.test.mjs")));
    }

    /// <summary>
    /// A shard runs its files in one process with a reporter of the harness's, given by a <c>file:</c> URL and written beside the
    /// shard's results directory, whose one file below them is the report; Node's own TAP reporter keeps its console.
    /// </summary>
    [Fact]
    public void A_shards_files_run_once_with_a_reporter_of_the_harness()
    {
        var tests = Tests("node|--no-warnings|--test|test");
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("test/a.test.mjs"), Unit("test/sub/b_test.js")], Shards.Next(tests)));

        var reporter = $"{run.Results}.reporter.mjs";

        Assert.Equal(
            $"node --no-warnings --test --test-reporter=tap --test-reporter-destination=stdout --test-reporter={ShardReporters.UrlOf(reporter)} "
                + $"--test-reporter-destination={run.Report} test/a.test.mjs test/sub/b_test.js",
            Line(run.Command));
        Assert.Equal(Path.Combine(run.Results, NodeTestShards.ReportName), run.Report);
        Assert.Equal(ShardReporters.TextOf(ShardReporters.Node), File.ReadAllText(reporter));
        Assert.StartsWith("file:///", new Uri(reporter).AbsoluteUri, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard's files are given in as many runs as one command line holds them, each with its own report: every file once,
    /// none left out.
    /// </summary>
    [Fact]
    public void A_shards_files_are_given_in_as_many_runs_as_hold_them()
    {
        var tests = Tests("node|--test");
        IReadOnlyList<TestUnit> units = [.. Enumerable.Range(0, 200).Select(at => Unit($"test/{new string('a', 140)}{at}.test.js"))];
        var runs = _strategy.Give(tests, new TestListing([]), units, Shards.Next(tests));

        Assert.Equal(2, runs.Count);
        Assert.Equal(units.Select(unit => unit.Given), runs.SelectMany(run => run.Command.Arguments.Where(argument => argument.StartsWith("test/", StringComparison.Ordinal))));
        Assert.Equal(2, runs.Select(run => run.Report).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// What has Node choose tests among a file's, split them, not end, run every file in one process, name a reporter, or take
    /// TypeScript's files by patterns of its own where the command names none, is refused before anything is built.
    /// </summary>
    [Theory]
    [InlineData("node|--test|--test-only", "its args give '--test-only', with which it runs only the tests marked only, and a shard is given whole files")]
    [InlineData("node|--test|--test-name-pattern=adds", "its args give '--test-name-pattern', with which it chooses tests inside their files again in each shard")]
    [InlineData("node|--test|--test-skip-pattern=slow", "its args give '--test-skip-pattern', with which it passes over tests inside their files again in each shard")]
    [InlineData("node|--test|--test-shard=1/2", "its args give '--test-shard', which splits its tests again in each shard")]
    [InlineData("node|--test|--watch", "its args give '--watch', with which it does not end")]
    [InlineData("node|--test|--experimental-test-isolation=none", "its args give '--experimental-test-isolation', with which it runs every file in one process, and the report names no file")]
    [InlineData("node|--test|--test-reporter=tap", "its args give '--test-reporter', with which it names a reporter of its own, and each shard is given the one that writes its report")]
    [InlineData("node|--test|--test-reporter-destination=out.tap", "its args give '--test-reporter-destination', with which it names where its reporter writes, and each shard is given its own")]
    [InlineData("node|--test|--test-concurrency=2|test", null)]
    [InlineData("node|--test|--no-warnings", null)]
    [InlineData("node|--experimental-strip-types|--test", "its args give '--experimental-strip-types', with which Node takes TypeScript's files as tests too, by patterns not measured here: give the files, or leave it out")]
    [InlineData("node|--experimental-strip-types|--test|test/a.test.ts", null)]
    public void What_node_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>A test was listed as the file that holds it, as the reporter of the harness names it.</summary>
    [Fact]
    public void A_test_was_listed_as_its_file()
        => Assert.Equal(["test/a.test.mjs"], _strategy.ListedAs(new ReportedTest("adds", null, 0.001) { Source = "test/a.test.mjs" }));

    /// <summary>A graph test is held by the unit of its file, whatever its tests; a file the listing does not hold holds nothing.</summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_unit_of_its_file()
    {
        _temp.WriteFile("test/a.test.mjs", string.Empty);
        var listing = await _strategy.ListAsync(Tests("node|--test"), TestContext.Current.CancellationToken);

        Assert.Equal(["test/a.test.mjs"], Named(_strategy.Holding(listing, "test/a.test.mjs")));
        Assert.Empty(_strategy.Holding(listing, "test/b.test.mjs"));
    }

    /// <inheritdoc/>
    /// <remarks>Node finds the fixture's files by its default patterns, as where they were measured.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(string project, CancellationToken cancellationToken)
    {
        AffectedProjects.CopyTo(project, _temp);

        return _strategy.ListAsync(Tests("node|--test"), cancellationToken);
    }

    private static TestUnit Unit(string path) => new(path, []) { Source = path, Given = path };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    private SplitTests Tests(string command)
    {
        var words = command.Split('|');

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }
}
