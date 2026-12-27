using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How unittest's tests are listed, given, held and reported, as Python 3.14.3 measured them (<c>fixtures/shards/unittest</c>):
/// the listing is unittest's own loader through its <c>main</c>, and the run goes through the same <c>main</c> with a result
/// class of the harness's (<see cref="ShardReporterTests"/>).
/// </summary>
public sealed class UnittestShardsTests : IDisposable, IListsItsFixture<UnittestShards>
{
    private const string Ids = "tests.test_cart.Nested.test_deep\ntests.sub.test_deep.Deep.test_deep\n";

    private readonly TempDirectory _temp = new();

    private readonly UnittestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// unittest is known by Python given <c>-m unittest</c> after Python's own options alone; by nothing else - not after a
    /// script, whose arguments they are, nor after an option of Python's that prints and ends, or stays; by Windows'
    /// launcher, <c>py</c>, past the version it takes as its first word alone - not one after Python's options, nor
    /// <c>pyw</c>, which runs Python with no console.
    /// </summary>
    [Theory]
    [InlineData("python|-m|unittest", true)]
    [InlineData("python3|-B|-m|unittest|tests", true)]
    [InlineData("python|-W|ignore|-m|unittest|-k|deep", true)]
    [InlineData("python|tools/run.py|-m|unittest", false)]
    [InlineData("python|-V|-m|unittest", false)]
    [InlineData("python|-i|-m|unittest", false)]
    [InlineData("py|-m|unittest", true)]
    [InlineData("py|-3.12|-B|-m|unittest", true)]
    [InlineData("py.exe|-V:PythonCore/3.12|-m|unittest", true)]
    [InlineData("py|-B|-3.12|-m|unittest", false)]
    [InlineData("pyw|-m|unittest", false)]
    [InlineData("python|-m|pytest", false)]
    [InlineData("python|script.py", false)]
    [InlineData("python", false)]
    public void It_is_known_by_python_given_its_module(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// A listing is unittest's own <c>main</c>, asked through <c>python -c</c> of the same program of the harness's that runs a
    /// shard, told by its environment to list, and where: it writes each test's dotted id to that file and runs none, so what
    /// a test module prints as it is imported is no id. It is given the command's own arguments unchanged; each id is a unit.
    /// </summary>
    [Fact]
    public async Task Each_test_unittest_loads_is_a_unit_by_its_id()
    {
        var asked = new List<TestCommand>();
        var listing = await _strategy.ListAsync(Tests("python|-B|-m|unittest|-k|deep|tests.test_cart", Saying(asked, 0, Ids)), TestContext.Current.CancellationToken);

        Assert.Equal(["tests.test_cart.Nested.test_deep", "tests.sub.test_deep.Deep.test_deep"], listing.Units.Select(unit => unit.Name));
        Assert.All(listing.Units, unit => Assert.Equal(unit.Name, unit.Tests[0].Given));
        var command = asked.Single();

        Assert.Equal("python", command.Program);
        Assert.Equal(["-B", "-c", ShardReporters.TextOf(ShardReporters.Unittest), "-k", "deep", "tests.test_cart"], command.Arguments);
        Assert.Equal("1", command.Environment[UnittestShards.ListVariable]);
        Assert.StartsWith(Path.Combine(_temp.Path, "results"), command.Environment[ShardReporters.ReportVariable], StringComparison.Ordinal);
    }

    /// <summary>
    /// A listing that finds no test writes no id and lists no unit; one that ended otherwise than well, or wrote no file, is
    /// refused, and no test is read as none.
    /// </summary>
    [Fact]
    public async Task A_listing_of_nothing_lists_nothing_and_any_other_ending_is_refused()
    {
        var none = await _strategy.ListAsync(Tests("python|-m|unittest|-k|nothing|tests.test_cart", Saying([], 0, string.Empty)), TestContext.Current.CancellationToken);

        Assert.Empty(none.Units);
        Assert.Equal(5, _strategy.NoTests);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("python|-m|unittest|tests.test_cart.CartTest.matches_nothing", Saying([], 1, "matches_nothing (unittest.loader._FailedTest.matches_nothing) ... ERROR\n")), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("unittest did not list the tests it would run: it exited 1: matches_nothing (unittest.loader._FailedTest.matches_nothing) ... ERROR. No test was run.", refused.Message);

        var unwritten = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("python|-m|unittest", new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty))), TestContext.Current.CancellationToken));

        Assert.Equal("unittest did not list the tests it would run: it exited 0 and said nothing. No test was run.", unwritten.Message);
    }

    /// <summary>
    /// A shard runs through the same <c>main</c> with a result class of the harness's, given its units by their ids after a lone
    /// <c>--</c> in place of the command's own names, in the verbose form, and told by its environment where its one report goes.
    /// </summary>
    [Fact]
    public void A_shards_tests_run_through_the_same_main_with_a_result_class_of_the_harness()
    {
        var tests = Tests("python|-B|-m|unittest|-k|deep|tests.test_cart");
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("tests.test_cart.Nested.test_deep")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, UnittestShards.ReportName), run.Report);
        Assert.Equal(run.Report, run.Command.Environment[ShardReporters.ReportVariable]);
        Assert.Equal(
            ["-B", "-c", ShardReporters.TextOf(ShardReporters.Unittest), "-k", "deep", "-v", "--", "tests.test_cart.Nested.test_deep"],
            run.Command.Arguments);
        Assert.False(run.Command.Environment.ContainsKey(UnittestShards.TopLevelVariable));
    }

    /// <summary>
    /// The program of the harness's rides each run's line through <c>-c</c> beside its ids, so what it takes of the line is no
    /// room for them: ids that one line would hold without it are given in as many runs as hold them with it, every one once.
    /// </summary>
    [Fact]
    public void A_runs_ids_are_weighed_beside_the_program_on_its_line()
    {
        var tests = Tests("python|-m|unittest");
        IReadOnlyList<TestUnit> units = [.. Enumerable.Range(0, 23).Select(at => Unit($"tests.test_{at + 10}.{new string('t', 980)}"))];
        var program = GivenText.LengthOf(ShardReporters.TextOf(ShardReporters.Unittest));
        var each = (GivenText.Longest - program) / GivenText.LengthOf(units[0].Name);
        var runs = _strategy.Give(tests, new TestListing([]), units, Shards.Next(tests));

        // Without the program the 23 ids, of a thousand characters each, fit one line; beside it, as many as the rest holds.
        Assert.True(units.Sum(unit => GivenText.LengthOf(unit.Name)) <= GivenText.Longest);
        Assert.Equal((units.Count + each - 1) / each, runs.Count);
        Assert.NotEqual(1, runs.Count);
        Assert.Equal(units.Select(unit => unit.Name), runs.SelectMany(run => run.Command.Arguments.Where(argument => argument.StartsWith("tests.", StringComparison.Ordinal))));
        Assert.All(runs, run => Assert.True(program + run.Command.Arguments.Where(argument => argument.StartsWith("tests.", StringComparison.Ordinal)).Sum(GivenText.LengthOf) <= GivenText.Longest));
    }

    /// <summary>
    /// A discovery's ids are named from its top level, which it put first on Python's path to import them: a shard given them
    /// in its place is told that directory - its <c>-t</c>, its third word, else where it starts - so it imports them so too,
    /// and its options of discovery, which a run of ids would refuse, are left out.
    /// </summary>
    [Theory]
    [InlineData("python|-m|unittest|discover|-s|tests|-t|.", ".")]
    [InlineData("python|-m|unittest|discover|--start-directory|tests|--pattern|*_test.py", "tests")]
    [InlineData("python|-m|unittest|discover|tests|test*.py|src", "src")]
    [InlineData("python|-m|unittest|discover", ".")]
    public void A_discoverys_tests_are_given_with_its_top_level(string command, string top)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("tests.test_cart.Nested.test_deep")], Shards.Next(tests)));

        Assert.Equal(["-c", ShardReporters.TextOf(ShardReporters.Unittest), "-v", "--", "tests.test_cart.Nested.test_deep"], run.Command.Arguments);
        Assert.Equal(Path.GetFullPath(top, _temp.Path), run.Command.Environment[UnittestShards.TopLevelVariable]);
    }

    /// <summary>
    /// What has unittest stop at its first failure or handle its tests' interrupts is refused before anything is built; its own
    /// <c>-k</c>, its discovery options, its buffer and <c>--locals</c> stay, for the listing is made with them.
    /// </summary>
    [Theory]
    [InlineData("python|-m|unittest|-f", "its args give '-f', with which it stops at its first failure, and a shard would report fewer than it was dealt")]
    [InlineData("python|-m|unittest|--failfast", "its args give '--failfast', with which it stops at its first failure, and a shard would report fewer than it was dealt")]
    [InlineData("python|-m|unittest|-c", "its args give '-c', with which it handles its tests' interrupts, and each shard is started as python -c")]
    [InlineData("python|-m|unittest|--catch", "its args give '--catch', with which it handles its tests' interrupts, and each shard is started as python -c")]
    [InlineData("python|-m|unittest|-h", "its args give '-h', with which it prints its help and runs no test")]
    [InlineData("python|-m|unittest|-b|--locals|-k|deep|-s|tests|-t|.", null)]
    public void What_unittest_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>A test was listed by its dotted id, whatever dots its id holds and the JUnit reader takes for a class's end.</summary>
    [Fact]
    public void A_test_was_listed_by_its_id()
        => Assert.Equal(["tests.test_cart.Nested.test_deep"], _strategy.ListedAs(new ReportedTest("test_deep", "tests.test_cart.Nested", 0.001)));

    /// <summary>
    /// A graph test is held by the units whose id ends with its types and its name after a module that meets its file's path, from
    /// the tree's root or from where the tests start; a function is no test of unittest's.
    /// </summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_units_of_its_file_types_and_name()
    {
        var listing = await _strategy.ListAsync(Tests("python|-m|unittest", Saying([], 0, Ids)), TestContext.Current.CancellationToken);

        Assert.Equal(["tests.test_cart.Nested.test_deep"], Named(_strategy.Holding(listing, "tests/test_cart.py", ["Nested"], "test_deep")));
        Assert.Equal(["tests.sub.test_deep.Deep.test_deep"], Named(_strategy.Holding(listing, "tests/sub/test_deep.py", ["Deep"], "test_deep")));
        Assert.Equal(["tests.test_cart.Nested.test_deep"], Named(_strategy.Holding(listing, "pkg/tests/test_cart.py", ["Nested"], "test_deep")));
        Assert.Empty(_strategy.Holding(listing, "src/shop/cart.py", ["Nested"], "test_deep"));
        Assert.Empty(_strategy.Holding(listing, "tests/test_cart.py", [], "test_deep"));
        Assert.Empty(_strategy.Holding(listing, "tests/test_cart.py", ["Nested"], null));
    }

    /// <summary>
    /// A test of a class a function makes is held by no unit, though one of its class's name and its own stands in its
    /// module: its id holds the function's locals, and its caller may make it many times - a group code makes.
    /// </summary>
    [Fact]
    public async Task A_test_of_a_class_a_function_makes_is_held_by_no_unit()
    {
        var listing = await _strategy.ListAsync(Tests("python|-m|unittest", Saying([], 0, "tests.test_made.Made.test_runs\n")), TestContext.Current.CancellationToken);
        var made = new AffectedTest("tests/test_made.py:test_runs", "test_runs", "tests/test_made.py", 1, 2, ["unittest"]) { Name = "test_runs", RunBy = "Made", Types = ["Made"] };

        Assert.Equal(["tests.test_made.Made.test_runs"], Named(_strategy.Holding(listing, made)));
        Assert.Empty(_strategy.Holding(listing, made with { Groups = [null] }));
    }

    /// <summary>
    /// A unit's module is what its id holds before the types and the name: the file's dotted path, its end or one that ends with
    /// it, its classes written in any case; modules that share a class and a name each hold only their own file's test.
    /// </summary>
    [Fact]
    public void Each_module_holds_only_its_own_files_test_of_a_class_and_name_they_share()
    {
        var listing = new TestListing(
        [
            Unit("shop.tests.ModelTests.test_str"),
            Unit("cart.tests.ModelTests.test_str"),
            Unit("site.cart.tests.ModelTests.test_str"),
            Unit("tests.models.lower_case.test_str"),
        ]);

        Assert.Equal(["shop.tests.ModelTests.test_str"], Named(_strategy.Holding(listing, "shop/tests.py", ["ModelTests"], "test_str")));
        Assert.Equal(
            ["cart.tests.ModelTests.test_str", "site.cart.tests.ModelTests.test_str"],
            Named(_strategy.Holding(listing, "cart/tests.py", ["ModelTests"], "test_str")).Order(StringComparer.Ordinal));
        Assert.Equal(["cart.tests.ModelTests.test_str"], Named(_strategy.Holding(listing, "src/cart/tests.py", ["ModelTests"], "test_str")));
        Assert.Equal(["tests.models.lower_case.test_str"], Named(_strategy.Holding(listing, "tests/models.py", ["lower_case"], "test_str")));
        Assert.Empty(_strategy.Holding(listing, "shop/models.py", ["ModelTests"], "test_str"));
    }

    /// <summary>
    /// A test a base class declares in one file is held by the unit of each class built on it, whose module is the file that
    /// declares the type that runs it, which may be another; by no other.
    /// </summary>
    [Fact]
    public async Task A_test_a_base_class_declares_is_held_by_the_units_of_the_classes_that_run_it()
    {
        var listing = await _strategy.ListAsync(Tests("python|-m|unittest", Saying([], 0, "tests.test_sub.Sub.test_shared\n")), TestContext.Current.CancellationToken);

        Assert.Equal(["tests.test_sub.Sub.test_shared"], Named(_strategy.Holding(listing, Graph("tests/base.py", ["Sub"], "test_shared", ["tests/test_sub.py"]))));
        Assert.Empty(_strategy.Holding(listing, Graph("tests/base.py", ["Sub"], "test_shared", ["tests/base.py"])));
    }

    /// <inheritdoc/>
    /// <remarks>unittest discovers the fixture's tests as its capture shows (<c>list-discover.txt</c>), wherever the project is.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
        => _strategy.ListAsync(Tests("python|-B|-m|unittest|discover|-s|tests|-t|.", Saying([], 0, ShardFixtures.Text("unittest", "list-discover.txt"))), cancellationToken);

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(UnittestShards));

    /// <summary>A graph test of unittest's at <paramref name="path"/>, run by the last of <paramref name="types"/>, which <paramref name="files"/> declare.</summary>
    private static AffectedTest Graph(string path, IReadOnlyList<string> types, string name, IReadOnlyList<string> files)
        => new($"{path}:{name}", name, path, 1, 2, ["unittest"]) { Name = name, RunBy = types.LastOrDefault(), Types = types, Files = files };

    private static TestUnit Unit(string id) => new(id, [new ListedTest(id, id)]) { Given = id };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    /// <summary>
    /// Says what the harness's program says of a listing: where it ends well, the given ids written to the file its
    /// environment names, and a line a test module printed as it was imported on its output; else the given output. It
    /// ends as given, and keeps every command.
    /// </summary>
    private static Answers Saying(List<TestCommand> asked, int exit, string output)
        => new((command, _) =>
        {
            asked.Add(command);

            if (exit != 0)
            {
                return new ShardAnswer(exit, output, string.Empty);
            }

            File.WriteAllText(command.Environment[ShardReporters.ReportVariable], output);

            return new ShardAnswer(0, "connecting to the database\n", string.Empty);
        });

    /// <summary>
    /// A failed run's failure is its red tests' alone where unittest ended 1 and the report the program it is started as wrote,
    /// once its run was over, holds each test it was dealt; anything else leaves it untold, naming what.
    /// </summary>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="reported">Whether each test it was dealt reported an outcome.</param>
    /// <param name="beyond">Why it may have failed beyond its red tests; none where it did not.</param>
    [Theory]
    [InlineData(1, true, null)]
    [InlineData(1, false, "unittest ends 1 where a test failed, and its reports do not hold an outcome of each test it was dealt, as those of a run that stopped before its last do not")]
    [InlineData(1, null, "unittest ends 1 where a test failed, and which tests it was dealt is not listed, so whether each reported an outcome is not read")]
    [InlineData(5, true, "unittest ended 5, and it ends 1 where a test failed")]
    [InlineData(null, true, "unittest ended otherwise than with a code of its own, and it ends 1 where a test failed")]
    public async Task ARunsFailure_IsItsRedTestsAlone_WhereItsReportHoldsEachItWasDealt(int? exitCode, bool? reported, string? beyond)
        => Assert.Equal(beyond, await new UnittestShards().BeyondAsync(Shards.Ended(exitCode) with { Reported = reported }, TestContext.Current.CancellationToken));

    /// <summary>How help says unittest tells it, whole.</summary>
    [Fact]
    public void Unittest_says_what_tells_that_its_red_tests_alone_failed_it()
        => Assert.Equal(
            "its exit code 1, which it ends with where a test failed, errored or passed unexpectedly, or a class's or a module's fixture failed, which is told of each of its tests - and with "
                + "neither of its other codes: 5 where it ran no test, 2 at a usage error - where the report of the program it is started as, written once its run is over, holds an outcome of each "
                + "test it was dealt",
            new UnittestShards().Tells);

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
