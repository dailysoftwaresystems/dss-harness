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

    /// <summary>A test was listed by its full name, whatever dots its name holds and the JUnit reader takes for a class's end.</summary>
    [Fact]
    public void A_test_was_listed_by_its_full_name()
    {
        Assert.Equal(["cart adds"], _strategy.ListedAs(new ReportedTest("cart adds", null, 0.001)));
        Assert.Equal([Names[9]], _strategy.ListedAs(new ReportedTest(Names[9][(Names[9].LastIndexOf('.') + 1)..], Names[9][..Names[9].LastIndexOf('.')], 0.001)));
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
