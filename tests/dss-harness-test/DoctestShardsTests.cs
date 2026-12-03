using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How doctest's tests are listed, given, held and reported, as 2.5.3 measured them (<c>fixtures/shards/doctest</c>);
/// what its capture holds is read by <see cref="RunnerReportsTests"/>.
/// </summary>
public sealed class DoctestShardsTests : IDisposable, IListsItsFixture<DoctestShards>
{
    private const string List = "doctest-list.xml";

    /// <summary>The names doctest's listing gives its test cases, in their order; <c>twice</c> is in two suites and is one unit.</summary>
    private static readonly string[] Names =
    [
        "adds", "  Scenario: a cart empties", "in a suite", "decorated", "  Scenario: nested scenario", "in a begun suite", "in a decorated suite",
        "holds a fixture", "sizes<int>", "sizes<double>", "shapes<char>", "shapes<long>", "shapes<float>", "shapes<short>", "expected failure", "fails",
        "with a, comma and \\ backslash", "with * stars? and", "Adds", "a \"quoted\" name", "with : colons and / slashes", "over two lines", "café ✓", "twice",
    ];

    private readonly TempDirectory _temp = new();

    private readonly DoctestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>doctest is known by the options only its programs take, with their prefix or without, and never by a name every program may take.</summary>
    [Theory]
    [InlineData("units|--test-case=in*", true)]
    [InlineData("units|--dt-list-test-cases", true)]
    [InlineData("units|-tc=in*", true)]
    [InlineData("units|--no-run", true)]
    [InlineData("units|--help|--out=x.xml", false)]
    [InlineData("units", false)]
    [InlineData("ctest|--test-case=in*", false)]
    public void It_is_known_by_its_own_options_alone(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// A listing is asked of the command's own filters, as the XML reporter writes it, and each test case is a unit by its name; two
    /// cases of one name are one unit. A test a name's filter would run beside it is kept with it: doctest matches a filter
    /// without regard to case, so <c>adds</c> and <c>Adds</c> never run apart.
    /// </summary>
    [Fact]
    public async Task Each_test_case_doctest_lists_is_a_unit_and_what_its_filter_would_run_stays_with_it()
    {
        var asked = new List<string>();
        var listing = await _strategy.ListAsync(Tests("units|--test-case=in*", Writing(asked, ShardFixtures.Text("doctest", "list.xml"))), TestContext.Current.CancellationToken);

        Assert.Equal(Names, listing.Units.Select(unit => unit.Name));
        Assert.Equal(
            [
                ("adds", "Adds"), ("sizes<int>", (string?)null), ("with * stars? and", null), ("Adds", "Adds"), ("twice", null),
            ],
            listing.Units.Where(unit => unit.Name is "adds" or "Adds" or "with * stars? and" or "twice" or "sizes<int>").Select(unit => (unit.Name, unit.Together)));
        Assert.Equal(
            ["", "", "math", "math", "deep", "begun", "said by a decorator", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "", "same\nother"],
            listing.About.Select(about => about["suite=".Length..]));
        Assert.Equal(["adds", "Adds"], listing.Units[0].Names.Concat(listing.Units[18].Names));
        Assert.Equal(["twice", "twice"], listing.Units[23].Tests.Select(test => test.Name));
        Assert.Equal("units --test-case=in* --list-test-cases --reporters=xml --out={list}", asked.Single());
        Assert.All(listing.Units, unit => Assert.Null(unit.Source));
    }

    /// <summary>
    /// A shard is given its units by their names, escaped as a filter takes them - a comma and a backslash, and nothing else,
    /// for doctest reads a backslash before any other character as itself - and joined by the filter's separator, with the
    /// command's own filter taken out - of several doctest reads the last alone - and its XML report below the shard's results.
    /// </summary>
    [Fact]
    public async Task A_shards_tests_are_given_by_name_with_a_report_of_their_own()
    {
        var listing = await _strategy.ListAsync(Tests("units", Writing([], ShardFixtures.Text("doctest", "list.xml"))), TestContext.Current.CancellationToken);
        var tests = Tests("units|--test-case=in*|--dt-reporters=console::out=-|--no-colors");
        var run = Assert.Single(_strategy.Give(
            tests,
            listing,
            [.. listing.Units.Where(unit => unit.Name is "adds" or "with a, comma and \\ backslash" or "with : colons and / slashes")],
            Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, DoctestShards.ReportName), run.Report);
        Assert.Equal(
            $"units --no-colors --test-case=adds,with a\\, comma and \\\\ backslash,with : colons and / slashes --reporters=xml --out={run.Report}",
            Line(run.Command));
    }

    /// <summary>What has doctest run a range, choose inside a test, count or list instead of running, end always well, or write over a report is refused before anything is built.</summary>
    [Theory]
    [InlineData("units|--first=3", "its args give 'first', with which it runs a range of its tests by their numbers, which are each shard's own")]
    [InlineData("units|-l", "its args give 'last', with which it runs a range of its tests by their numbers, which are each shard's own")]
    [InlineData("units|--subcase=once", "its args give 'subcase', with which it chooses inside a test, and a shard is given whole tests")]
    [InlineData("units|-c", "its args give 'count', with which it counts its tests and runs none")]
    [InlineData("units|--list-test-cases", "its args give 'list-test-cases', with which it lists its tests and runs none")]
    [InlineData("units|-nr", "its args give 'no-run', with which it runs no test")]
    [InlineData("units|--no-exitcode", "its args give 'no-exitcode', with which it ends as one that passed, whatever its tests came to")]
    [InlineData("units|--out=r.xml", "its args write a report to 'r.xml', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("units|--test-case=in*|--test-suite=math|--dt-out={results}/own.xml", null)]
    public void What_doctest_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>A listing that names no test case, or that doctest does not write, is refused and no test is read as none.</summary>
    [Fact]
    public async Task A_listing_doctest_does_not_write_is_refused()
    {
        var asked = new List<string>();

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("units", new Answers((command, _) => new ShardAnswer(1, string.Empty, "something went wrong"))), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("doctest did not list its tests as XML, as its XML reporter does: it exited 1: something went wrong. No test was run.", refused.Message);
    }

    /// <summary>A listing that holds a test case of no name is refused, for no filter chooses it alone; one whose names are all there is not.</summary>
    [Fact]
    public async Task A_listing_of_a_test_case_of_no_name_is_refused()
    {
        const string Named = "<doctest binary=\"units\"><TestCase name=\"adds\" filename=\"units.cpp\" line=\"1\"/>";

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("units", Writing([], $"{Named}<TestCase name=\"\" filename=\"units.cpp\" line=\"2\"/></doctest>")), TestContext.Current.CancellationToken));
        var listing = await _strategy.ListAsync(Tests("units", Writing([], $"{Named}</doctest>")), TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("doctest lists a test case of no name, and no test-case filter chooses it alone. Give it a name. No test was run.", refused.Message);
        Assert.Equal(["adds"], listing.Units.Select(unit => unit.Name));
    }

    /// <summary>
    /// A test was listed by its name, whatever it came to and whatever doctest's report says of its subcases; a word of the
    /// report that is no test - a test case the shard's filter left out, told as loaded - is held by no unit, though it names
    /// a unit another shard was dealt.
    /// </summary>
    [Fact]
    public void A_test_was_listed_by_its_name_and_a_word_that_is_no_test_by_none()
    {
        Assert.Equal(["adds"], _strategy.ListedAs(new ReportedTest("adds", null, null)));
        Assert.Equal(["fails"], _strategy.ListedAs(new ReportedTest("fails", null, null)));
        Assert.Empty(_strategy.ListedAs(new ReportedTest("adds", null, null, Ran: false) { Loaded = true }));
    }

    /// <summary>
    /// A graph test is held by the units of its name in the suite the graph names innermost - a name in two suites is one
    /// unit, which holds the test of each - by a template's cases under their types, and by a unit of any suite where the
    /// graph names none or code makes the name; a name code makes holds nothing.
    /// </summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_units_of_its_name_and_suite()
    {
        var listing = await ((IListsItsFixture)this).ListedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["twice"], Named(_strategy.Holding(listing, ["same"], "twice", cases: false)));
        Assert.Equal(["twice"], Named(_strategy.Holding(listing, ["other"], "twice", cases: false)));
        Assert.Empty(_strategy.Holding(listing, ["math"], "twice", cases: false));
        Assert.Equal(["sizes<int>", "sizes<double>"], Named(_strategy.Holding(listing, null, "sizes", cases: true)));
        Assert.Empty(_strategy.Holding(listing, null, "sizes", cases: false));
        Assert.Equal(["  Scenario: a cart empties"], Named(_strategy.Holding(listing, [null], "  Scenario: a cart empties", cases: false)));
        Assert.Empty(_strategy.Holding(listing, ["math"], "adds", cases: false));
        Assert.Empty(_strategy.Holding(listing, null, null, cases: false));
    }

    /// <summary>
    /// A listing of several programs made one - as ctest makes its entries' one - holds each program's unit by its own suite
    /// where every listing said each unit's; where they did not, which suite each is in is not known, and a test the graph
    /// names a suite of is held by none: a doubt that runs the leg whole. A test of no suite is held by every unit of its
    /// name, each by itself, however like another it is.
    /// </summary>
    [Fact]
    public void A_listing_of_several_programs_made_one_holds_each_unit_by_its_own_suite()
    {
        TestUnit shop = new("adds", []), other = new("adds", []);
        var said = new TestListing([shop, other], "suite=shop", "suite=other");
        var unsaid = new TestListing([shop, other]);

        Assert.Same(shop, Assert.Single(_strategy.Holding(said, ["shop"], "adds", cases: false)));
        Assert.Same(other, Assert.Single(_strategy.Holding(said, ["other"], "adds", cases: false)));
        Assert.Empty(_strategy.Holding(unsaid, ["shop"], "adds", cases: false));

        foreach (var listing in new[] { said, unsaid })
        {
            var both = _strategy.Holding(listing, null, "adds", cases: false).ToList();

            Assert.Equal(2, both.Count);
            Assert.Same(shop, both[0]);
            Assert.Same(other, both[1]);
        }
    }

    /// <inheritdoc/>
    /// <remarks>The program of the fixture lists itself as its capture shows, wherever its project is.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
        => _strategy.ListAsync(Tests("units", Writing([], ShardFixtures.Text("doctest", "list.xml"))), cancellationToken);

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(DoctestShards));

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>Says what doctest says of its listing: writes <paramref name="text"/> where it is asked to, exits 0, and keeps every command's line with the listing's path taken out.</summary>
    private Answers Writing(List<string> asked, string text)
        => new((command, _) =>
        {
            var list = command.Arguments.Single(argument => argument.StartsWith("--out=", StringComparison.Ordinal))["--out=".Length..];

            asked.Add(Line(command).Replace(list, "{list}", StringComparison.Ordinal));
            File.WriteAllText(list, text);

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
