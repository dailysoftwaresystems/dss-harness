using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How jasmine's tests are listed, given, held and reported, as 7.0.0 measured them (<c>fixtures/shards/jasmine</c>):
/// its <c>enumerate</c> trees, and the events its reporter is told (<see cref="ShardReporterTests"/>).
/// </summary>
public sealed class JasmineShardsTests : IDisposable, IListsItsFixture<JasmineShards>
{
    /// <summary>The full names of the specs jasmine enumerates, in their order.</summary>
    private static readonly string[] Names =
    [
        "cart adds", "cart removes", "cart when empty counts nothing", "cart when empty deeply counts nothing", "cart waits", "cart fails", "cart is pending by name",
        "pending is pending by xit", "pending a pending group never runs",
        @"special (chars) [here] + * ? ^ $ | \ / a.b|c (d) [e] f+ g* h? i$ j^ k\l /m",
        @"special (chars) [here] + * ? ^ $ | \ / adds",
        @"special (chars) [here] + * ? ^ $ | \ / adds more",
        @"special (chars) [here] + * ? ^ $ | \ / café ✓",
        "rows holds a|b", "rows holds c & d", "order adds", "order multiplies",
    ];

    private readonly TempDirectory _temp = new();

    private readonly JasmineShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>jasmine is known by how it is started: itself, or by Node with its package's file - and not when its name is another program's.</summary>
    [Theory]
    [InlineData("jasmine|--no-color", true)]
    [InlineData("node|node_modules/jasmine/bin/jasmine.js", true)]
    [InlineData("npx|jasmine", true)]
    [InlineData("jest", false)]
    public void It_is_known_by_how_it_is_started(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// A listing is jasmine's <c>enumerate</c>, asked with the configuration the command names as the variable alone it reads;
    /// each spec is a unit by its full name, pending ones among them, for the listing tells none apart and names no file.
    /// </summary>
    [Fact]
    public async Task Each_spec_jasmine_enumerates_is_a_unit_by_its_full_name()
    {
        var asked = new List<TestCommand>();
        var listing = await _strategy.ListAsync(Tests("jasmine|--no-color|--config=spec/support/jasmine.json", Saying(asked)), TestContext.Current.CancellationToken);

        Assert.Equal(Names, listing.Units.Select(unit => unit.Name));
        Assert.All(listing.Units, unit =>
        {
            Assert.Null(unit.Source);
            Assert.False(unit.Tests[0].Off);
            Assert.Equal(unit.Name, unit.Tests[0].Given);
        });
        var command = Assert.Single(asked);

        Assert.Equal("jasmine enumerate", string.Join(' ', [command.Program, .. command.Arguments]));
        Assert.Equal(Path.Combine(_temp.Path, "spec", "support", "jasmine.json"), command.Environment["JASMINE_CONFIG_PATH"]);
    }

    /// <summary>
    /// Specs of one full name - one in each of two files - are one unit, holding both: a filter of the name runs both, so
    /// two units of it would run each twice, and a choice of its tests would name it twice.
    /// </summary>
    [Fact]
    public async Task Specs_of_one_full_name_are_one_unit_holding_each()
    {
        const string Twice = """[{"description":"cart","type":"suite","children":[{"description":"adds","type":"spec"}]},{"description":"cart","type":"suite","children":[{"description":"adds","type":"spec"},{"description":"sums","type":"spec"}]}]""";
        var listing = await _strategy.ListAsync(Tests("jasmine", new Answers((_, _) => new ShardAnswer(0, Twice, string.Empty))), TestContext.Current.CancellationToken);

        Assert.Equal([("cart adds", 2), ("cart sums", 1)], listing.Units.Select(unit => (unit.Name, unit.Tests.Count)));
    }

    /// <summary>
    /// A shard is given its units by an anchored regular expression of their escaped names, with a reporter of the harness's
    /// beside its results directory that writes its JUnit report below them.
    /// </summary>
    [Fact]
    public void A_shards_specs_are_given_by_an_anchored_expression_and_a_reporter_of_the_harness()
    {
        var tests = Tests("jasmine|--no-color");
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("cart adds"), Unit("order adds")], Shards.Next(tests)));

        Assert.Equal($"jasmine --no-color --filter=^(?:cart\\ adds|order\\ adds)$ --reporter={run.Results}.reporter.cjs", Line(run.Command));
        Assert.Equal(Path.Combine(run.Results, JasmineShards.ReportName), run.Report);
        Assert.Equal(run.Report, run.Command.Environment[ShardReporters.ReportVariable]);
        Assert.Equal(ShardReporters.TextOf(ShardReporters.Jasmine), File.ReadAllText($"{run.Results}.reporter.cjs"));
    }

    /// <summary>What has jasmine choose its specs again, run them in workers, stop early, name a reporter, or run a command of its own is refused, as are spec files its listing cannot be told.</summary>
    [Theory]
    [InlineData("jasmine|spec/aSpec.js", "its args name the spec file 'spec/aSpec.js', and jasmine's listing cannot be told it: name the file in the configuration's spec_files, or start jasmine without it")]
    [InlineData("jasmine|--filter=adds", "its args give '--filter', with which it chooses its specs again in each shard, and only the last given is read")]
    [InlineData("jasmine|--filter-path=[\"cart\",\"adds\"]", "its args give '--filter-path', with which it chooses its specs again in each shard, and only the last given is read")]
    [InlineData("jasmine|--parallel=2", "its args give '--parallel', with which it runs its spec files in workers of its own, and a shard's report is one process's")]
    [InlineData("jasmine|--reporter=./r.js", "its args give '--reporter', with which it names a reporter of its own, and each shard is given the one that writes its report")]
    [InlineData("jasmine|--fail-fast", "its args give '--fail-fast', with which it stops at its first failure, and a shard would report fewer than it was dealt")]
    [InlineData("jasmine|enumerate", "its args have jasmine run its 'enumerate' command, and not its specs alone")]
    [InlineData("jasmine|--helper=spec/helpers/*.js", "its args give '--helper', with which it loads a file beside its configuration's, which jasmine's listing cannot be told: name it in the configuration")]
    [InlineData("jasmine|--require=./setup.js", "its args give '--require', with which it loads a file beside its configuration's, which jasmine's listing cannot be told: name it in the configuration")]
    [InlineData("jasmine|--no-color|PORT=8080", null)]
    [InlineData("jasmine|--config=spec/support/jasmine.json", null)]
    public void What_jasmine_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>
    /// Two specs of one full name are one unit of both, as one filter of that name runs both: never two units of one name,
    /// which a shard given one would run the other of.
    /// </summary>
    [Fact]
    public async Task Specs_of_one_full_name_are_one_unit()
    {
        var listing = await _strategy.ListAsync(
            Tests("jasmine", new Answers((_, _) => new ShardAnswer(
                0,
                """[{"description":"cart","type":"suite","children":[{"description":"adds","type":"spec"},{"description":"adds","type":"spec"},{"description":"removes","type":"spec"}]}]""",
                string.Empty))),
            TestContext.Current.CancellationToken);

        Assert.Equal([("cart adds", 2), ("cart removes", 1)], listing.Units.Select(unit => (unit.Name, unit.Tests.Count)));
    }

    /// <summary>
    /// A shard whose run defined a spec its listing does not name - one a file its configuration does not name defined - is
    /// red, naming it: no shard runs it. The reporter names it apart from what ran, as jasmine told it was filtered out; a spec
    /// the listing names that a shard was not given is none of that, and neither is a report that cannot be read, whose
    /// reading says it.
    /// </summary>
    [Fact]
    public void A_shard_that_defined_a_spec_its_listing_does_not_name_is_red()
    {
        var tests = Tests("jasmine");
        var listing = new TestListing([Unit("cart adds"), Unit("cart removes")]);
        var run = Assert.Single(_strategy.Give(tests, listing, [Unit("cart adds")], Shards.Next(tests)));

        Directory.CreateDirectory(run.Results);
        File.WriteAllText(
            run.Report!,
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <testsuites><testsuite name="jasmine"><properties><property name="excluded" value="cart removes"/><property name="excluded" value="helper adds"/></properties>
            <testcase name="cart adds" classname="jasmine" file="spec/aSpec.js" time="0.001"/></testsuite></testsuites>
            """);

        Assert.Equal(
            "jasmine defined 1 spec(s) its listing does not name, which no shard runs: helper adds. Its listing loads what its configuration names, and nothing else",
            _strategy.Otherwise(tests, listing, run));

        File.WriteAllText(run.Report!, "<testsuites><testsuite name=\"jasmine\"><testcase name=\"cart adds\"/>");

        Assert.Null(_strategy.Otherwise(tests, listing, run));
    }

    /// <summary>A listing that is no JSON of suites and specs is refused, and no test is read as none.</summary>
    [Fact]
    public async Task A_listing_that_is_no_json_of_specs_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("jasmine", new Answers((command, _) => new ShardAnswer(0, string.Empty, "no specs"))), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("jasmine did not enumerate its specs as one JSON document: it exited 0: no specs. No test was run.", refused.Message);
    }

    /// <summary>A test was listed by its full name, whatever dots its name holds, and never by its file, which its report names beside it.</summary>
    [Fact]
    public void A_test_was_listed_by_its_full_name()
    {
        Assert.Equal(["cart adds"], _strategy.ListedAs(new ReportedTest("cart adds", null, 0.001)));
        Assert.Equal([Names[9]], _strategy.ListedAs(new ReportedTest(Names[9], null, 0.001) { Source = "spec/aSpec.js" }));
    }

    /// <summary>A graph test is held by the unit of its full name; a title code makes holds nothing, for the listing names no file.</summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_unit_of_its_full_name()
    {
        var listing = await ((IListsItsFixture)this).ListedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["cart adds"], Named(_strategy.Holding(listing, ["cart"], "adds")));
        Assert.Equal(["pending a pending group never runs"], Named(_strategy.Holding(listing, ["pending", "a pending group"], "never runs")));
        Assert.Empty(_strategy.Holding(listing, null, "adds"));
        Assert.Empty(_strategy.Holding(listing, ["cart", null], "adds"));
        Assert.Empty(_strategy.Holding(listing, ["cart"], null));
    }

    /// <inheritdoc/>
    /// <remarks>jasmine enumerates the fixture's specs as its capture shows, wherever its project is.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
        => _strategy.ListAsync(Tests("jasmine", Saying([])), cancellationToken);

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(JasmineShards));

    private static TestUnit Unit(string name) => new(name, [new ListedTest(name, name)]) { Given = name };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>Says what jasmine says of its <c>enumerate</c>: its capture on the standard output, exit 0, and keeps every command.</summary>
    private Answers Saying(List<TestCommand> asked)
        => new((command, _) =>
        {
            asked.Add(command);

            return new ShardAnswer(0, ShardFixtures.Text("jasmine", "enumerate.json"), string.Empty);
        });

    /// <summary>
    /// A failed run's failure is its red specs' alone where jasmine ended 3, each spec it was dealt was reported, and the
    /// report the reporter given it wrote names no failure outside a spec; anything else leaves it untold, naming what.
    /// </summary>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="reported">Whether each spec it was dealt reported an outcome.</param>
    /// <param name="properties">What its report names beside its specs.</param>
    /// <param name="beyond">Why it may have failed beyond its red specs; empty where it did not.</param>
    [Theory]
    [InlineData(3, true, "<property name=\"excluded\" value=\"cart adds\"/>", "")]
    [InlineData(3, true, "<property name=\"outside\" value=\"cart: the store did not close\"/><property name=\"outside\" value=\"the whole run: late\"/>", "jasmine ends 3 where a spec failed, and its run failed outside its specs too, in cart: the store did not close; the whole run: late")]
    [InlineData(3, true, "<property", "jasmine ends 3 where a spec failed, and what its report says of its run could not be read: ")]
    [InlineData(3, false, "", "jasmine ends 3 where a spec failed, and its reports do not hold an outcome of each test it was dealt, as those of a run that stopped before its last do not")]
    [InlineData(3, null, "", "jasmine ends 3 where a spec failed, and which tests it was dealt is not listed, so whether each reported an outcome is not read")]
    [InlineData(1, true, "", "jasmine ended 1, and it ends 3 where a spec failed")]
    [InlineData(null, true, "", "jasmine ended otherwise than with a code of its own, and it ends 3 where a spec failed")]
    public async Task ARunsFailure_IsItsRedSpecsAlone_WhereItsReportNamesNoneOutsideThem(int? exitCode, bool? reported, string properties, string beyond)
    {
        var report = _temp.WriteFile("report.xml", $"<testsuites><testsuite><properties>{properties}</properties><testcase name=\"cart removes\"><failure message=\"no\"/></testcase></testsuite></testsuites>");
        var asked = new Answers((_, _) => new ShardAnswer(0, "jasmine v7.0.0\njasmine-core v7.0.2\n", string.Empty));
        var said = await _strategy.BeyondAsync(Shards.Ended(exitCode, tests: Tests("npx|jasmine|--no-color", asked)) with { Reported = reported, Report = report }, TestContext.Current.CancellationToken);

        // What a broken document's reader says of it is its own.
        Assert.Equal(beyond, beyond.EndsWith(": ", StringComparison.Ordinal) ? said![..beyond.Length] : said ?? string.Empty);

        // Asked its version only where nothing else leaves it untold.
        Assert.Equal(beyond.Length == 0 ? ["npx jasmine version"] : [], asked.Asked.Select(question => string.Join(' ', [question.Program, .. question.Arguments])));
    }

    /// <summary>A jasmine whose code was not read, or that says no version of its own, tells nothing by how it ended.</summary>
    /// <param name="exitCode">What it ends with, asked its version.</param>
    /// <param name="answer">What it says.</param>
    /// <param name="beyond">Why its run is left untold.</param>
    [Theory]
    [InlineData(0, "jasmine v5.13.0\njasmine-core v5.13.0\n", "it is jasmine 5.13.0, a version whose rules are not read here: those of its final releases of 7.0 are")]
    [InlineData(0, "jasmine v7.0.0-beta.1\njasmine-core v7.0.0\n", "it is jasmine 7.0.0-beta.1, a version whose rules are not read here: those of its final releases of 7.0 are")]
    [InlineData(0, "jasmine-core v7.0.2", "jasmine did not say its version, asked: ")]
    [InlineData(1, "jasmine v7.0.0", "jasmine did not say its version, asked: ")]
    public async Task AJasmineWhoseCodeWasNotRead_LeavesItsRunUntold(int exitCode, string answer, string beyond)
    {
        var report = _temp.WriteFile("report.xml", "<testsuites><testsuite><testcase name=\"cart removes\"><failure message=\"no\"/></testcase></testsuite></testsuites>");
        var tests = Tests("jasmine", new Answers((_, _) => new ShardAnswer(exitCode, answer, string.Empty)));

        Assert.StartsWith(beyond, await _strategy.BeyondAsync(Shards.Ended(3, tests: tests) with { Reported = true, Report = report }, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    /// <summary>A report its specs took away leaves it untold: it is no failure of the harness's, which would lose the red specs read elsewhere.</summary>
    [Fact]
    public async Task ARunWhoseReportIsNotThere_IsLeftUntold()
        => Assert.Equal(
            "jasmine ends 3 where a spec failed, and its report is not there, so what that says of its run is not read",
            await _strategy.BeyondAsync(Shards.Ended(3) with { Reported = true, Report = _temp.Combine("gone", "report.xml") }, TestContext.Current.CancellationToken));

    /// <summary>How help says jasmine tells it, whole.</summary>
    [Fact]
    public void Jasmine_says_what_tells_that_its_red_specs_alone_failed_it()
        => Assert.Equal(
            "its exit code 3, which it ends with where its run failed - and with none of its other codes: 1 at an error of its own, 2 where its run was not complete, 4 where Node.js "
                + "ended before it did - where the report the reporter it is given wrote holds an outcome of each spec it was dealt and names no failure outside a spec, as what a suite or "
                + "the run set up or took down is, and jasmine says it is a final release of 7.0, asked by its version command",
            _strategy.Tells);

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
