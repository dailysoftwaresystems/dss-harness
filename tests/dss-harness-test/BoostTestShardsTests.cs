using DssHarness.Core.Platform;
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
    /// Boost.Test is known by the parameters only its programs take - its filter, its listings, its own machinery - and not by
    /// a name another program may take, a program of gflags among them, which may define any of its logging and reporting
    /// names, nor in a command another runner is known by from how it starts.
    /// </summary>
    [Theory]
    [InlineData("units|--run_test=shop/*", true)]
    [InlineData("units|--list_content", true)]
    [InlineData("units|--catch_system_errors=no", true)]
    [InlineData("units|--no_catch_system_errors", true)]
    [InlineData("units|--log_level=test_suite", false)]
    [InlineData("units|--no_color_output", false)]
    [InlineData("units|--report_level=detailed|--show_progress", false)]
    [InlineData("converter|--output_format=json|in.txt|out.json", false)]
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
    /// On a Windows leg, whose program reads its command line in the system's code page while Boost.Test matches a name's
    /// UTF-8, a level of a unit's path beyond ASCII is given by the ASCII it begins with and a <c>*</c>, or a <c>*</c> and the
    /// ASCII it ends with, where that matches no other unit beside it - a disabled one and a suite among them - and as it is
    /// where none does; a unit's name is its path as Boost.Test writes it, and what a shard ran is told by it. Elsewhere each
    /// unit is given by its path.
    /// </summary>
    [Fact]
    public async Task On_a_Windows_leg_a_level_beyond_ASCII_is_given_by_a_pattern_of_its_ASCII()
    {
        const string Listed = "pâte*\n    one*\nshop*\n    café*\n    cafe*\n    crème*\n    thé_vert*\n    thé_noir \n";
        var answers = new Answers((command, _) =>
        {
            File.WriteAllText(command.Arguments.Single(argument => argument.StartsWith("--report_sink=", StringComparison.Ordinal))["--report_sink=".Length..], Listed);
            return new ShardAnswer(0, string.Empty, string.Empty);
        });
        var tests = Tests("units", answers) with { Platform = PlatformNames.Windows };
        var windows = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var elsewhere = await _strategy.ListAsync(Tests("units", answers), TestContext.Current.CancellationToken);

        Assert.Equal(
            [("pâte/one", "p*/one"), ("shop/café", "shop/café"), ("shop/cafe", "shop/cafe"), ("shop/crème", "shop/cr*"), ("shop/thé_vert", "shop/*_vert")],
            windows.Units.Select(unit => (unit.Name, unit.Given)));
        Assert.All(elsewhere.Units, unit => Assert.Equal(unit.Name, unit.Given));

        var run = Assert.Single(_strategy.Give(tests, windows, [windows.Units[3]], Shards.Next(tests)));

        File.WriteAllText(run.Report!, "<TestResult><TestSuite name=\"Master Test Suite\"><TestCase name=\"shop/crème\" result=\"passed\"/></TestSuite></TestResult>");

        Assert.Contains("--run_test=shop/cr*", run.Command.Arguments);
        Assert.Null(_strategy.Otherwise(tests, windows, run));
    }

    /// <summary>
    /// How each level beyond ASCII of a Windows leg's paths is given is found in steps linear in the names: each counted in
    /// a tree of the names beside it, never against each of them.
    /// </summary>
    [Fact]
    public async Task How_each_level_beyond_ASCII_is_given_is_found_in_linear_work()
        => await LinearWork.HoldsAsync(
            size =>
            {
                var listed = "shop*\n" + string.Concat(Enumerable.Range(0, size).Select(at => $"    tëst{at:D6}*\n"));
                var tests = Tests(
                    "units",
                    new Answers((command, _) =>
                    {
                        File.WriteAllText(command.Arguments.Single(argument => argument.StartsWith("--report_sink=", StringComparison.Ordinal))["--report_sink=".Length..], listed);
                        return new ShardAnswer(0, string.Empty, string.Empty);
                    })) with { Platform = PlatformNames.Windows };

                return async () => Assert.All((await _strategy.ListAsync(tests, TestContext.Current.CancellationToken)).Units, unit => Assert.StartsWith("shop/*st", unit.Given, StringComparison.Ordinal));
            },
            200);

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

    /// <summary>
    /// A listing writes neither a shard's log nor its report: naming the two together, a log where every shard writes it,
    /// and a variable of its environment of either refuse its shards and never its listing; what has Boost.Test list instead
    /// of running, or pass whatever its tests came to, and a variable of its environment that chooses its tests refuse both.
    /// A listing of its program starts it with every parameter of its log and its report taken off.
    /// </summary>
    [Theory]
    [InlineData("units|--logger=HRF,all", "", null)]
    [InlineData("units|--output_format=XML", "", null)]
    [InlineData("units|--log_sink=boost.log", "", null)]
    [InlineData("units", "BOOST_TEST_REPORT_SINK", null)]
    [InlineData("units|--list_content", "", "its args give 'list_content', with which it lists its tests and runs none")]
    [InlineData("units|--result_code=no", "", "its args give '--result_code=no', with which it ends as one that passed, whatever its tests came to")]
    [InlineData("units", "BOOST_TEST_RUN_FILTERS", "its environment sets BOOST_TEST_RUN_FILTERS, which each shard would read over the report and the choice it is given: unset it, or give the option in args")]
    public void Where_its_log_and_report_are_written_refuses_no_listing(string command, string variable, string? problem)
    {
        var tests = Tests(command) with { Variable = name => name == variable ? "1" : null };

        Assert.Equal(problem, _strategy.ListingProblem(tests));
        Assert.NotNull(_strategy.Problem(tests));
        Assert.Equal(
            "units --catch_system_errors=no --show_progress",
            Line(_strategy.Unreported(Tests("units|--log_level=all|--catch_system_errors=no|--log_sink=b.log|--report_format=XML|--report_level=detailed|--report_sink=r.xml|--logger=HRF,all|--output_format=XML|--log_format=XML|--show_progress"))));
    }

    /// <summary>A variable of the environment Boost.Test reads as a parameter is refused, for each shard would inherit it over what it is given.</summary>
    [Fact]
    public void A_variable_of_its_environment_is_refused()
        => Assert.Equal(
            "its environment sets BOOST_TEST_LOG_LEVEL, which each shard would read over the report and the choice it is given: unset it, or give the option in args",
            _strategy.Problem(Tests("units|--log_level=test_suite") with { Variable = name => name == "BOOST_TEST_LOG_LEVEL" ? "test_suite" : null }));

    /// <summary>
    /// No code Boost.Test ends with is taken for a run that found nothing to run: the 200 of a run that selects nothing is
    /// every setup error's too, and a dealt path always runs, so a shard that ends 200 is red, never a pass of none.
    /// </summary>
    [Fact]
    public void No_code_it_ends_with_is_taken_for_one_that_ran_nothing()
        => Assert.Null(((ITestShardStrategy)_strategy).NoTests);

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

    /// <summary>A program's tree as <c>--list_content</c> writes it: a suite with a disabled case and a suite inside, a suite of a label, and a case alone.</summary>
    internal const string Listed = "shop*\n    adds*\n    removes*\n    slow_one \n    cart*\n        sells*\n        sells_twice*\nother*\n    one*\ntop*\n";

    /// <summary>
    /// The same tree as <c>--list_content=DOT</c> draws it, read from Boost.Test's <c>dot_content_reporter</c>: <c>removes</c>
    /// depends on <c>adds</c>, <c>adds</c> and <c>other</c> carry the label <c>fast</c>, <c>slow_one</c> the label
    /// <c>slow</c>.
    /// </summary>
    internal const string Drawn = "digraph G {rankdir=LR;\n"
        + "tu1[shape=ellipse,peripheries=2,fontname=Helvetica,color=green,label=\"units\"];\n{\n"
        + "tu2[shape=Mrecord,fontname=Helvetica,color=green,label=\"shop|units.cpp(3)\"];\ntu1 -> tu2;\n{\n"
        + "tu3[shape=Mrecord,fontname=Helvetica,color=green,label=\"adds|units.cpp(5)|labels: @fast\"];\ntu2 -> tu3;\n"
        + "tu4[shape=Mrecord,fontname=Helvetica,color=green,label=\"removes|units.cpp(9)\"];\ntu2 -> tu4;\n"
        + "tu4 -> tu3[color=red,style=dotted,constraint=false];\n"
        + "tu5[shape=Mrecord,fontname=Helvetica,color=yellow,label=\"slow_one|units.cpp(12)|labels: @slow\"];\ntu2 -> tu5;\n"
        + "tu6[shape=Mrecord,fontname=Helvetica,color=green,label=\"cart|units.cpp(15)\"];\ntu2 -> tu6;\n{\n"
        + "tu7[shape=Mrecord,fontname=Helvetica,color=green,label=\"sells|units.cpp(16)\"];\ntu6 -> tu7;\n"
        + "tu8[shape=Mrecord,fontname=Helvetica,color=green,label=\"sells_twice|units.cpp(18)\"];\ntu6 -> tu8;\n}\n}\n"
        + "tu9[shape=Mrecord,fontname=Helvetica,color=green,label=\"other|units.cpp(22)|labels: @fast\"];\ntu1 -> tu9;\n{\n"
        + "tu10[shape=Mrecord,fontname=Helvetica,color=green,label=\"one|units.cpp(23)\"];\ntu9 -> tu10;\n}\n"
        + "tu11[shape=Mrecord,fontname=Helvetica,color=green,label=\"top|units.cpp(26)\"];\ntu1 -> tu11;\n}\n}\n";

    /// <summary>
    /// A ctest entry's own <c>--run_test</c> is taken off its program, its log with it, and the program's whole tree is
    /// listed once - written and drawn - and the filter read as Boost.Test reads it, its help's selection and disabler
    /// filters (<c>unit_test_parameters.ipp</c>) as its source applies them (<c>deduce_run_status</c>): a path of levels,
    /// each of names with a <c>*</c> at either end or none, a suite named whole, a disabled case named run, a test's
    /// dependencies run with it; <c>@</c> a label; <c>!</c> a disabler, <c>+</c> an enabler; colons and repeated options
    /// together. A filter Boost.Test refuses to set up is not read here.
    /// </summary>
    [Theory]
    [InlineData("", "other/one|shop/adds|shop/cart/sells|shop/cart/sells_twice|shop/removes|top")]
    [InlineData("--run_test=shop/adds", "shop/adds")]
    [InlineData("-t|shop/adds", "shop/adds")]
    [InlineData("--run_test=shop/removes", "shop/adds|shop/removes")]
    [InlineData("--run_test=shop", "shop/adds|shop/cart/sells|shop/cart/sells_twice|shop/removes|shop/slow_one")]
    [InlineData("--run_test=shop/slow_one", "shop/slow_one")]
    [InlineData("--run_test=shop/cart/sells*", "shop/cart/sells|shop/cart/sells_twice")]
    [InlineData("--run_test=shop/cart/*twice", "shop/cart/sells_twice")]
    [InlineData("--run_test=shop/*/sells", "shop/cart/sells")]
    [InlineData("--run_test=*/*art*/*", "shop/cart/sells|shop/cart/sells_twice")]
    [InlineData("--run_test=shop/cart/*ell*", "shop/cart/sells|shop/cart/sells_twice")]
    [InlineData("--run_test=shop/adds,removes", "shop/adds|shop/removes")]
    [InlineData("--run_test=shop/adds:top", "shop/adds|top")]
    [InlineData("--run_test=@fast", "other/one|shop/adds")]
    [InlineData("--run_test=@slow", "shop/slow_one")]
    [InlineData("--run_test=!shop", "other/one|top")]
    [InlineData("--run_test=!@fast", "shop/cart/sells|shop/cart/sells_twice|shop/removes|top")]
    [InlineData("--run_test=shop|--run_test=!shop/cart", "shop/adds|shop/removes|shop/slow_one")]
    [InlineData("--run_test=+shop/slow_one", "other/one|shop/adds|shop/cart/sells|shop/cart/sells_twice|shop/removes|shop/slow_one|top")]
    [InlineData("--run_test=/", "other/one|shop/adds|shop/cart/sells|shop/cart/sells_twice|shop/removes|shop/slow_one|top")]
    [InlineData("--run_test=shop/cart/sells/deeper", "")]
    [InlineData("--run_test=nothing", "")]
    [InlineData("--run_test=", null)]
    [InlineData("--run_test=!", null)]
    public async Task An_entrys_own_filter_is_read_of_its_programs_whole_tree(string arguments, string? chosen)
    {
        IReadsItsFilter reads = _strategy;
        var asked = new List<string>();
        var tests = Tests(arguments.Length == 0 ? "units|--log_level=test_suite" : $"units|--log_level=test_suite|{arguments}");
        var program = Tests("units|--log_level=test_suite", Drawing(asked));
        var listing = await reads.ProgramAsync(program, TestContext.Current.CancellationToken);

        Assert.Equal("units", Line(reads.Unfiltered(tests)!));
        Assert.Equal(["units --log_level=test_suite --list_content --report_sink={list}", "units --log_level=test_suite --list_content=DOT --report_sink={list}"], asked);
        Assert.Equal(
            ["shop/adds", "shop/removes", "shop/slow_one", "shop/cart/sells", "shop/cart/sells_twice", "other/one", "top"],
            listing.Units.Select(unit => unit.Name));
        Assert.Equal(chosen?.Split('|', StringSplitOptions.RemoveEmptyEntries), reads.Chooser(program, listing)(tests)?.Order(StringComparer.Ordinal));
    }

    /// <summary>A graph that is not the tree the program wrote - a unit more, or another status - refuses the listing.</summary>
    [Theory]
    [InlineData("color=yellow,label=\"top|")]
    [InlineData("color=green,label=\"top|units.cpp(26)\"];\ntu1 -> tu11;\ntu12[shape=Mrecord,fontname=Helvetica,color=green,label=\"more|")]
    public async Task A_graph_that_is_not_the_tree_written_is_refused(string unlike)
    {
        IReadsItsFilter reads = _strategy;
        var drawn = Drawn.Replace("color=green,label=\"top|", unlike, StringComparison.Ordinal);
        var program = Tests("units", new Answers((command, _) =>
        {
            var list = command.Arguments.Single(argument => argument.StartsWith("--report_sink=", StringComparison.Ordinal))["--report_sink=".Length..];

            File.WriteAllText(list, command.Arguments.Contains("--list_content=DOT") ? drawn : Listed);
            return new ShardAnswer(0, string.Empty, string.Empty);
        }));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => reads.ProgramAsync(program, TestContext.Current.CancellationToken));

        Assert.Equal("Boost.Test drew a graph of its tests that is not the tree it listed. No test was run.", refused.Message);
    }

    /// <summary>
    /// The filters of a program's entries that each name a test case by its path, one an entry, are read in work linear in
    /// the entries: a level of whole names asks only those, and no entry walks the tree.
    /// </summary>
    [Fact]
    public void Entries_paths_are_read_in_work_linear_in_the_entries()
        => LinearWork.Holds(
            size =>
            {
                IReadsItsFilter reads = _strategy;
                var names = Enumerable.Range(0, size).Select(at => $"t{at:D6}").ToList();
                var listing = new TestListing(
                    [.. names.Select(name => new TestUnit($"suite/{name}", []))],
                    ["-1 s e\nsuite", .. names.Select(name => $"0 c e\n{name}")]);
                var entries = names.Select(name => Tests($"units|--run_test=suite/{name}")).ToList();

                return () =>
                {
                    var choose = reads.Chooser(entries[0], listing);

                    foreach (var entry in entries)
                    {
                        Assert.Single(choose(entry)!);
                    }
                };
            },
            100,
            "Boost.Test's paths");

    /// <summary>Writes the tree where it is asked to, written or drawn as the option asks, and keeps each command's line with the path taken out.</summary>
    private static Answers Drawing(List<string> asked)
        => new((command, _) =>
        {
            var list = command.Arguments.Single(argument => argument.StartsWith("--report_sink=", StringComparison.Ordinal))["--report_sink=".Length..];

            asked.Add(Line(command).Replace(list, "{list}", StringComparison.Ordinal));
            File.WriteAllText(list, command.Arguments.Contains("--list_content=DOT") ? Drawn : Listed);

            return new ShardAnswer(0, string.Empty, string.Empty);
        });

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

    /// <summary>
    /// A failed run's failure is its red tests' alone where Boost.Test ended 201, each test it was dealt was reported, and no
    /// suite of its XML report counts a failed check that no test of it does; anything else leaves it untold, naming what.
    /// </summary>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="reported">Whether each test it was dealt reported an outcome.</param>
    /// <param name="was">What of the captured report is changed; empty where nothing is.</param>
    /// <param name="now">What stands in its place.</param>
    /// <param name="beyond">Why it may have failed beyond its red tests; none where it did not.</param>
    [Theory]
    [InlineData(201, true, "", "", null)]
    [InlineData(201, true, "assertions_failed=\"2\"", "assertions_failed=\"3\"", "Boost.Test ends 201 where a check of a test failed, and a check failed in the suite 'Master Test Suite' and in no test of it, as in what it set up or took down")]
    [InlineData(201, true, "name=\"cart\" result=\"passed\" assertions_passed=\"2\" assertions_failed=\"0\"", "name=\"cart\" result=\"failed\" assertions_passed=\"2\" assertions_failed=\"1\"", "Boost.Test ends 201 where a check of a test failed, and a check failed in the suite 'cart' and in no test of it, as in what it set up or took down")]
    [InlineData(201, true, "test_suites_timed_out=\"0\"><TestSuite name=\"shop\"", "test_suites_timed_out=\"1\"><TestSuite name=\"shop\"", "Boost.Test ends 201 where a check of a test failed, and a suite in 'Master Test Suite' ran out of its time")]
    [InlineData(201, false, "", "", "Boost.Test ends 201 where a check of a test failed, and its reports do not hold an outcome of each test it was dealt, as those of a run that stopped before its last do not")]
    [InlineData(200, true, "", "", "Boost.Test ended 200, and it ends 201 where a check of a test failed")]
    public async Task ARunsFailure_IsItsRedTestsAlone_WhereNoSuiteFailedOfItself(int exitCode, bool reported, string was, string now, string? beyond)
    {
        var whole = ShardFixtures.Text("boost", "whole-report.xml");
        var report = _temp.WriteFile("red.xml", was.Length == 0 ? whole : whole.Replace(was, now, StringComparison.Ordinal));

        Assert.Contains(was, whole, StringComparison.Ordinal);
        Assert.Equal(beyond, await new BoostTestShards().BeyondAsync(Shards.Ended(exitCode) with { Reported = reported, Report = report }, TestContext.Current.CancellationToken));
    }

    /// <summary>How help says Boost.Test tells it, whole.</summary>
    [Fact]
    public void Boost_says_what_tells_that_its_red_tests_alone_failed_it()
        => Assert.Equal(
            "its exit code 201, which it ends with where a check failed or a test ran out of its time - and with neither of its other codes: 200 at any other failure, an error of its own among them, "
                + "0 where none was - where its XML report holds an outcome of each test it was dealt, counts no failed check on a suite beyond those of what stands in it, as one of what a suite or "
                + "the whole program set up or took down is, and says no suite ran out of its time",
            new BoostTestShards().Tells);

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
