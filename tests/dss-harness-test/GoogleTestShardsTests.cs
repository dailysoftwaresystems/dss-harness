using System.Text;
using System.Xml.Linq;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How a GoogleTest program's tests are listed, given and reported, as the source of 1.17.0 says; what its captures hold
/// is in <see cref="ShardCapturesTests"/>.
/// </summary>
public sealed class GoogleTestShardsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly GoogleTestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each test is a unit by its suite and its name, a typed or a parameterised one with which of its types or values it
    /// has, once however often it is listed; and one that is disabled, or whose suite is, never runs. It is asked by the
    /// whole command, its own report left unread, and what its program prints beside the list it prints, on lines a
    /// Windows program ends with a carriage return, passed over.
    /// </summary>
    [Fact]
    public async Task Each_test_is_a_unit()
    {
        const string Written =
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <testsuites tests="7" name="AllTests">
              <testsuite name="MathTest" tests="2">
                <testcase name="Adds" file="m.cc" line="3" />
                <testcase name="DISABLED_Divides" file="m.cc" line="7" />
              </testsuite>
              <testsuite name="Typed/0" tests="1">
                <testcase name="Works" type_param="int" file="t.cc" line="3" />
              </testsuite>
              <testsuite name="All/DISABLED_ByValue" tests="1">
                <testcase name="Holds/0" value_param="1" file="v.cc" line="3" />
              </testsuite>
              <testsuite name="All/ByValue" tests="3">
                <testcase name="Holds/1" value_param="2" file="v.cc" line="9" />
                <testcase name="Holds/1" value_param="2" file="v.cc" line="9" />
                <testcase name="Holds/DISABLED_two" value_param="2" file="v.cc" line="9" />
              </testsuite>
            </testsuites>
            """;
        var answers = Listing(Written, output: $"Running main() from main.cc\nNot of the list\n{Printed(Written)}Torn down:\n  every environment\n".Replace("\n", "\r\n", StringComparison.Ordinal));
        var listing = await _strategy.ListAsync(Tests("./unit|--gtest_filter=*|--gtest_output=xml:{results}/own.xml|--fast", answers), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("MathTest.Adds", 1, false),
                ("MathTest.DISABLED_Divides", 1, true),
                ("Typed/0.Works", 1, false),
                ("All/DISABLED_ByValue.Holds/0", 1, true),
                ("All/ByValue.Holds/1", 2, false),
                ("All/ByValue.Holds/DISABLED_two", 1, true),
            ],
            listing.Units.Select(unit => (unit.Name, unit.Tests.Count, unit.Tests.All(test => test.Off && test.Name == unit.Name))));
        Assert.All(listing.Units, unit => Assert.All(unit.Tests, test => Assert.Equal(unit.Name, test.Name)));
        Assert.Empty(listing.About);
        Assert.Equal(["./unit --gtest_filter=* --gtest_output=xml:{results}/own.xml --gtest_list_tests --gtest_output=xml:{list} --fast"], answers.Asked.Select(Asked));
    }

    /// <summary>Nothing says a disabled test does not run where its command may ask for them, in its args, its environment or a file of options.</summary>
    [Theory]
    [InlineData("./unit|--gtest_shuffle", "", true)]
    [InlineData("./unit|--gtest_also_run_disabled_tests", "", false)]
    [InlineData("./unit|--gtest_also_run_disabled_tests=1", "", false)]
    [InlineData("./unit|--gtest_flagfile=flags.txt", "", false)]
    [InlineData("./unit|--gtest_shuffle", "GTEST_ALSO_RUN_DISABLED_TESTS", false)]
    public async Task A_disabled_test_may_run_where_it_may_be_asked_for(string command, string variable, bool off)
    {
        var tests = Tests(command, Listing(List("ATest", "DISABLED_B"))) with { Variable = name => name == variable ? "1" : null };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(off, Assert.Single(Assert.Single(listing.Units).Tests).Off);
    }

    /// <summary>One that writes no list as XML is read by what it prints, with what its types and its values are left out, and whatever it prints before its first suite.</summary>
    [Theory]
    [InlineData("Running main() from gtest_main.cc\r\nMathTest.\r\n  Adds\r\n  DISABLED_B\r\nTyped/0.  # TypeParam = std::vector<int>\r\n  Works\r\nAll/ByValue.\r\n  Holds/0  # GetParam() = \"a  # b\"\r\n", "MathTest.Adds|MathTest.DISABLED_B|Typed/0.Works|All/ByValue.Holds/0")]
    [InlineData("Running main() from gtest_main.cc\n", "")]
    [InlineData("", "")]
    public async Task One_that_writes_no_XML_is_read_by_what_it_prints(string output, string units)
    {
        var listing = await _strategy.ListAsync(Tests("./unit|--gtest_shuffle", Listing(null, output: output)), TestContext.Current.CancellationToken);

        Assert.Equal(units.Split('|', StringSplitOptions.RemoveEmptyEntries), listing.Units.Select(unit => unit.Name));
    }

    /// <summary>
    /// What is no whole list is refused and said, so that none of it is ever read as all of it: tests that ran instead, and
    /// a printed one that something else's line stands in. So is a name no filter chooses alone.
    /// </summary>
    [Theory]
    [InlineData(1, "<testsuites/>", "", "could not list its tests: it exited 1 and said nothing")]
    [InlineData(1, null, "cannot open display\n", "could not list its tests: it exited 1: cannot open display")]
    [InlineData(0, "<report/>", "", "could not list its tests: its list's root is 'report', and not 'testsuites'")]
    [InlineData(0, "<testsuites><testsuite name=\"A\"><testcase name=\"B\" status=\"run\"/></testsuite></testsuites>", "", "could not list its tests: it ran its tests where it was asked to list them")]
    [InlineData(0, null, "  Adds\n", "could not list its tests: it printed '  Adds' before any suite, and wrote no list as XML")]
    [InlineData(0, null, "A.\n  B\nloaded 3 files\n  C\n", "could not list its tests: it printed 'loaded 3 files' in its list, and wrote none as XML: have its program print nothing of its own there")]
    [InlineData(0, "<testsuites><testsuite name=\"Typed/std::byte\"><testcase name=\"B\"/></testsuite></testsuites>", "", "lists 'Typed/std::byte.B', and no filter of its chooses a name alone that holds ':', '*', '?', '-' or a line's end. Give it another name")]
    [InlineData(0, null, "A.\n  B-C\n", "lists 'A.B-C', and no filter of its chooses a name alone that holds ':', '*', '?', '-' or a line's end. Give it another name")]
    public async Task What_is_no_whole_list_or_cannot_be_chosen_is_refused(int exit, string? list, string output, string why)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("./unit|--gtest_shuffle", Listing(list, exit, output.Length == 0 ? null : output)), TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, $"GoogleTest {why}. No test was run."), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A command that starts more than one program - a script that hands its args to each - leaves the list of the last one
    /// written, each writing over the one before it, and would run the others' tests in no shard while every shard passed:
    /// what they printed as they listed holds those, and the listing is refused. So is one that prints fewer than it wrote,
    /// and one whose programs list the same test.
    /// </summary>
    [Theory]
    [InlineData("ATest.\n  One\n  Two\nRunning main() from gtest_main.cc\nBTest.\n  Three\n", 3, "'ATest.One' printed more often than written")]
    [InlineData("BTest.\n  Three\nBTest.\n  Three\n", 2, "'BTest.Three' printed more often than written")]
    [InlineData("", 0, "'BTest.Three' written more often than printed")]
    public async Task A_command_that_starts_more_than_one_program_is_refused(string output, int printed, string unlike)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("./run_unit_tests.sh|--gtest_color=no", Listing(List("BTest", "Three"), output: output)), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed, $"GoogleTest printed {printed} test(s) as it listed them and wrote 1 in its list as XML, {unlike} - as where its command starts "
                + "more than one program, each writing over the list of the one before it, and runs tests no shard would be dealt. Start one test program itself. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>A list that breaks off is refused: what stands before the break is never read as all of it.</summary>
    [Fact]
    public async Task A_list_that_breaks_off_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(
            Tests("./unit|--gtest_shuffle", Listing("<testsuites><testsuite name=\"A\"><testcase name=\"B\"/></testsuite>", output: "A.\n  B\n")),
            TestContext.Current.CancellationToken));

        Assert.StartsWith("GoogleTest could not list its tests: it is no XML: ", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard's tests are given by their whole names, with its XML report the run's own, where the command writes it or
    /// among its results: after the last of GoogleTest's own options, so in place of the command's, and given to its
    /// program rather than to what starts it or what follows.
    /// </summary>
    [Theory]
    [InlineData("./unit|--gtest_filter=Math*", "./unit --gtest_filter=Math* --gtest_output=xml:{report} --gtest_filter=A.B:C/0.D/1", "gtest.xml")]
    [InlineData("./unit", "./unit --gtest_output=xml:{report} --gtest_filter=A.B:C/0.D/1", "gtest.xml")]
    [InlineData("./unit|--fast", "./unit --fast --gtest_output=xml:{report} --gtest_filter=A.B:C/0.D/1", "gtest.xml")]
    [InlineData(
        "valgrind|-q|./unit|--gtest_output=xml:{results}/own.xml|--gtest_shuffle|--|data.txt",
        "valgrind -q ./unit --gtest_output=xml:{results}/own.xml --gtest_shuffle --gtest_output=xml:{results}/own.xml --gtest_filter=A.B:C/0.D/1 -- data.txt",
        "own.xml")]
    public void A_shards_tests_are_given_by_their_whole_names(string command, string given, string report)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("A.B"), Unit("C/0.D/1")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, report), run.Report);
        Assert.Equal(
            given.Replace("{report}", run.Report, StringComparison.Ordinal).Replace("{results}", run.Results, StringComparison.Ordinal),
            Line(run.Command));
    }

    /// <summary>
    /// Where one line may not hold every name, the program is asked to list by a file of options that chooses nothing. One
    /// that lists nothing read it, and is given each shard's names in such a file; any other is given them in as many runs
    /// as hold them, each once. The names chosen, not how many are listed, say how many runs.
    /// </summary>
    [Theory]
    [InlineData("<testsuites tests=\"0\"/>", 0, true)]
    [InlineData("all", 0, false)]
    [InlineData(null, 0, false)]
    [InlineData("<testsuites tests=\"0\"/>", 1, false)]
    [InlineData("<testsuites", 0, false)]
    public async Task Names_one_line_does_not_hold_are_given_in_a_file_where_it_reads_one(string? second, int exit, bool file)
    {
        IReadOnlyList<string> names = [.. Enumerable.Range(0, 600).Select(at => $"T{at:D4}{new string('x', 80)}")];
        var all = List("A", [.. names]);
        var chosen = string.Empty;
        var answers = new Answers((command, at) =>
        {
            if (at == 0 || second is not null)
            {
                File.WriteAllText(ListOf(command), at == 0 || second == "all" ? all : second!);
            }

            if (at == 1)
            {
                chosen = File.ReadAllText(command.Arguments.Single(argument => argument.StartsWith("--gtest_flagfile=", StringComparison.Ordinal))["--gtest_flagfile=".Length..]);
            }

            return new ShardAnswer(at == 0 ? 0 : exit, at == 0 ? Printed(all) : string.Empty, string.Empty);
        });
        var tests = Tests("./unit|--gtest_shuffle", answers);
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal((2, "--gtest_filter=-*\n"), (answers.Asked.Count, chosen));
        Assert.Equal(names.Select(name => $"A.{name}"), listing.Units.Select(unit => unit.Name));

        var runs = _strategy.Give(tests, listing, listing.Units, Shards.Next(tests));

        if (file)
        {
            var run = Assert.Single(runs);

            Assert.Equal($"./unit --gtest_shuffle --gtest_output=xml:{run.Report} --gtest_flagfile={run.Given}", Line(run.Command));
            Assert.Equal($"--gtest_filter={string.Join(':', listing.Units.Select(unit => unit.Name))}\n", File.ReadAllText(run.Given));
            return;
        }

        Assert.Equal(3, runs.Count);
        Assert.Equal(
            listing.Units.Select(unit => unit.Name),
            runs.SelectMany(run => run.Command.Arguments.Single(argument => argument.StartsWith("--gtest_filter=", StringComparison.Ordinal))["--gtest_filter=".Length..].Split(':')));
        Assert.All(runs, run => Assert.InRange(Line(run.Command).Length, 1, GivenText.Longest + 500));
        Assert.Equal(3, runs.Select(run => run.Report).Distinct().Count());
        Assert.Single(_strategy.Give(tests, listing, [.. listing.Units.Take(200)], Shards.Next(tests)));
    }

    /// <summary>What has GoogleTest run nothing, or split its tests again, is refused before anything is built, and so is a report that is not each shard's own XML.</summary>
    [Theory]
    [InlineData("./unit|--gtest_filter|A.*", "", "its args give '--gtest_filter' with no '=' after it, with which GoogleTest prints its help and runs no test: join its value to it, as in '--gtest_filter=value'")]
    [InlineData("./unit|--gtest_list_tests", "", "its args give '--gtest_list_tests', with which GoogleTest lists its tests and runs none")]
    [InlineData("./unit|--gtest_total_shards=2", "", "its args give '--gtest_total_shards=2', with which GoogleTest splits its tests again in each shard")]
    [InlineData("./unit|--gtest_shard_index=0", "", "its args give '--gtest_shard_index=0', with which GoogleTest splits its tests again in each shard")]
    [InlineData("./unit|--gtest_shuffle", "GTEST_TOTAL_SHARDS", "its environment sets GTEST_TOTAL_SHARDS, with which GoogleTest splits its tests again in each shard")]
    [InlineData("./unit|--gtest_shuffle", "GTEST_SHARD_INDEX", "its environment sets GTEST_SHARD_INDEX, with which GoogleTest splits its tests again in each shard")]
    [InlineData("./unit|--gtest_shuffle", "GTEST_OUTPUT", "its environment sets GTEST_OUTPUT, a report that each shard would write over the others': name it in args, as '--gtest_output=xml:' and a path under '{resultsDir}'")]
    [InlineData("./unit|--gtest_shuffle", "XML_OUTPUT_FILE", "its environment sets XML_OUTPUT_FILE, a report that each shard would write over the others': name it in args, as '--gtest_output=xml:' and a path under '{resultsDir}'")]
    [InlineData("./unit|--gtest_output=xml:{results}/r.xml", "GTEST_OUTPUT", null)]
    [InlineData("./unit|--gtest_output=json:r.json", "", "its report is 'json:r.json', and each shard is read by one that is XML, in a file it names: give it as 'xml:' and a path under '{resultsDir}'")]
    [InlineData("./unit|--gtest_output=xml", "", "its report is 'xml', and each shard is read by one that is XML, in a file it names: give it as 'xml:' and a path under '{resultsDir}'")]
    [InlineData("./unit|--gtest_output=xml:made/", "", "its report is 'xml:made/', and each shard is read by one that is XML, in a file it names: give it as 'xml:' and a path under '{resultsDir}'")]
    [InlineData("./unit|--gtest_output=xml:r.xml", "", "its args write a report to 'r.xml', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("./unit|--gtest_output=xml:r.xml|--gtest_output=xml:{results}/r.xml", "", null)]
    [InlineData("./unit|--gtest_filter=A.*|--gtest_shuffle|--gtest_flagfile=f.txt|--fast", "", null)]
    public void What_would_not_be_the_shards_own_is_refused(string command, string variable, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command) with { Variable = name => name == variable ? "1" : null }));

    /// <summary>
    /// A listing writes none of a shard's reports: where the command's report is written, in args or its environment, refuses
    /// its shards and never its listing; what has GoogleTest run nothing or split its tests again refuses both. A listing of
    /// its program starts it with every <c>--gtest_output=</c> taken off.
    /// </summary>
    [Theory]
    [InlineData("./unit|--gtest_output=xml:r.xml", "", null)]
    [InlineData("./unit|--gtest_output=json:r.json", "", null)]
    [InlineData("./unit|--gtest_shuffle", "GTEST_OUTPUT", null)]
    [InlineData("./unit|--gtest_shuffle", "XML_OUTPUT_FILE", null)]
    [InlineData("./unit|--gtest_list_tests", "", "its args give '--gtest_list_tests', with which GoogleTest lists its tests and runs none")]
    [InlineData("./unit|--gtest_shuffle", "GTEST_TOTAL_SHARDS", "its environment sets GTEST_TOTAL_SHARDS, with which GoogleTest splits its tests again in each shard")]
    public void Where_its_report_is_written_refuses_no_listing(string command, string variable, string? problem)
    {
        var tests = Tests(command) with { Variable = name => name == variable ? "1" : null };

        Assert.Equal(problem, _strategy.ListingProblem(tests));
        Assert.NotNull(_strategy.Problem(tests));
        Assert.Equal(
            "./unit --gtest_shuffle --gtest_filter=A.*",
            Line(_strategy.Unreported(Tests("./unit|--gtest_output=xml:r.xml|--gtest_shuffle|--gtest_output=json:o.json|--gtest_filter=A.*"))));
    }

    /// <summary>A program is known by any of GoogleTest's options, as its filter or among its args; ctest and <c>dotnet test</c>, which may hand one on, never are.</summary>
    [Theory]
    [InlineData("./unit|--gtest_color=no", null, true)]
    [InlineData("unit.exe", "--gtest_filter", true)]
    [InlineData("./unit|--color=no", "--filter", false)]
    [InlineData("./unit|x--gtest_color=no", null, false)]
    [InlineData("ctest|--gtest_color=no", null, false)]
    [InlineData("dotnet|test|--gtest_color=no", null, false)]
    public void A_program_is_known_by_its_options(string command, string? filter, bool matched)
        => Assert.Equal(matched, _strategy.Matches(Tests(command, filter: filter)));

    /// <summary>A test was listed by its suite and its name, as a JUnit reader finds them.</summary>
    [Fact]
    public void A_test_was_listed_by_its_suite_and_its_name()
    {
        Assert.Equal(["All/ByValue.Holds/1"], _strategy.ListedAs(new ReportedTest("Holds/1", "All/ByValue", 1)));
        Assert.Equal(["Same", "Same.Same"], _strategy.ListedAs(new ReportedTest("Same", null, 1)));
    }

    private static TestUnit Unit(string name) => new(name, [new ListedTest(name, name)]);

    /// <summary>
    /// A ctest entry's own <c>--gtest_filter=</c> is taken off its program, which is given <c>--gtest_filter=*</c> in its
    /// place, and read of the program's listing as GoogleTest reads it: the last given, its names, wildcards and exclusions;
    /// one given no value chooses only an empty name, so none.
    /// </summary>
    [Theory]
    [InlineData("units|--gtest_filter=Cart.Adds", "Cart.Adds")]
    [InlineData("units|--gtest_filter=Cart.Removes|--gtest_filter=Cart.Adds:Inst/Shop.Sells/0", "Cart.Adds Inst/Shop.Sells/0")]
    [InlineData("units|--gtest_filter=Cart.Gone", "")]
    [InlineData("units|--gtest_filter=Cart.*", "Cart.Adds Cart.Removes")]
    [InlineData("units|--gtest_filter=-Cart.Adds", "Cart.Removes Inst/Shop.Sells/0")]
    [InlineData("units|--gtest_filter=", "")]
    [InlineData("units", "Cart.Adds Cart.Removes Inst/Shop.Sells/0")]
    public void An_entrys_own_filter_is_read_of_its_programs_listing(string command, string chosen)
    {
        IReadsItsFilter reads = _strategy;
        var tests = Tests(command);
        var program = tests with { Command = reads.Unfiltered(tests)! };
        var choose = reads.Chooser(program, new TestListing([new TestUnit("Cart.Adds", []), new TestUnit("Cart.Removes", []), new TestUnit("Inst/Shop.Sells/0", [])]));

        Assert.Equal("units --gtest_filter=*", Line(program.Command));
        Assert.Equal(chosen.Split(' ', StringSplitOptions.RemoveEmptyEntries), choose(tests)!.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Each filter GoogleTest's own guide shows (<c>docs/advanced.md</c>, "Running a Subset of the Tests") chooses what the
    /// guide says it runs, and so does a <c>?</c>, which is one byte of a name's UTF-8, and a filter that holds more than one
    /// <c>-</c>, of which the first alone starts what it excludes.
    /// </summary>
    [Theory]
    [InlineData("*", "BarDeathTest.Dies BarTest.Constructor BarTest.Foo FooTest.Bar FooTest.Baz FooTest.NullPointer Other.Null Ünits.Test")]
    [InlineData("FooTest.*", "FooTest.Bar FooTest.Baz FooTest.NullPointer")]
    [InlineData("*Null*:*Constructor*", "BarTest.Constructor FooTest.NullPointer Other.Null")]
    [InlineData("-*DeathTest.*", "BarTest.Constructor BarTest.Foo FooTest.Bar FooTest.Baz FooTest.NullPointer Other.Null Ünits.Test")]
    [InlineData("FooTest.*-FooTest.Bar", "FooTest.Baz FooTest.NullPointer")]
    [InlineData("FooTest.*:BarTest.*-FooTest.Bar:BarTest.Foo", "BarTest.Constructor FooTest.Baz FooTest.NullPointer")]
    [InlineData("FooTest.Ba?", "FooTest.Bar FooTest.Baz")]
    [InlineData("FooTest.Bar-", "FooTest.Bar")]
    [InlineData("FooTest.*-Foo-Test.Bar", "FooTest.Bar FooTest.Baz FooTest.NullPointer")]
    [InlineData("?nits.Test", "")]
    [InlineData("??nits.Test", "Ünits.Test")]
    [InlineData("*.*z:*.*z", "FooTest.Baz")]
    public void Each_filter_GoogleTests_guide_shows_chooses_what_it_says(string filter, string chosen)
    {
        IReadsItsFilter reads = _strategy;
        var tests = Tests($"units|--gtest_filter={filter}");
        var listing = new TestListing(
        [
            .. new[] { "FooTest.Bar", "FooTest.Baz", "FooTest.NullPointer", "BarTest.Foo", "BarTest.Constructor", "BarDeathTest.Dies", "Other.Null", "Ünits.Test" }
                .Select(name => new TestUnit(name, [])),
        ]);

        Assert.Equal(chosen.Split(' ', StringSplitOptions.RemoveEmptyEntries), reads.Chooser(tests, listing)(tests)!.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The filters of a program's entries that each name its tests whole, as <c>gtest_discover_tests</c> gives one an entry,
    /// are read in work linear in the entries: each name is looked up, and no entry asks every name of the listing.
    /// </summary>
    [Fact]
    public void Entries_filters_of_whole_names_are_read_in_work_linear_in_the_entries()
        => LinearWork.Holds(
            size =>
            {
                IReadsItsFilter reads = _strategy;
                var names = Enumerable.Range(0, size).Select(at => $"Cart.Test{at}").ToList();
                var entries = names.Select(name => Tests($"units|--gtest_filter={name}")).ToList();
                var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))]);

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
            "GoogleTest's filters of whole names");

    /// <summary>
    /// Where the command gives no filter, the environment's <c>GTEST_FILTER</c> is read, else <c>TESTBRIDGE_TEST_ONLY</c>, as
    /// GoogleTest reads them, and the program's listing is given <c>--gtest_filter=*</c> over either. A command that reads its
    /// options from a file, and one on a Windows leg whose filter is beyond ASCII, are not read here.
    /// </summary>
    [Fact]
    public void A_filter_the_environment_gives_is_read_and_one_not_read_here_is_said()
    {
        IReadsItsFilter reads = _strategy;
        var listing = new TestListing([new TestUnit("Cart.Adds", []), new TestUnit("Cart.Removes", []), new TestUnit("Shop.Sells", [])]);
        var tests = Tests("units|--gtest_color=no");
        var both = tests with { Variable = name => name switch { "GTEST_FILTER" => "Cart.*", "TESTBRIDGE_TEST_ONLY" => "Shop.*", _ => null } };
        var bridged = tests with { Variable = name => name == "TESTBRIDGE_TEST_ONLY" ? "Shop.*" : null };
        var given = Tests("units|--gtest_filter=Cart.Adds") with { Variable = both.Variable };
        var windows = Tests("units|--gtest_filter=Café.*") with { Platform = PlatformNames.Windows };

        Assert.Equal("units --gtest_color=no --gtest_filter=*", Line(reads.Unfiltered(both)!));
        Assert.Equal(["Cart.Adds", "Cart.Removes"], reads.Chooser(both, listing)(both)!.Order(StringComparer.Ordinal));
        Assert.Equal(["Shop.Sells"], reads.Chooser(bridged, listing)(bridged)!.Order(StringComparer.Ordinal));
        Assert.Equal(["Cart.Adds"], reads.Chooser(given, listing)(given)!.Order(StringComparer.Ordinal));
        Assert.Null(reads.Unfiltered(Tests("units|--gtest_flagfile=flags.txt|--gtest_filter=Cart.Adds")));
        Assert.Null(reads.Chooser(windows, listing)(windows));
        Assert.Equal(["Cart.Adds", "Cart.Removes"], reads.Chooser(tests, listing)(Tests("units|--gtest_filter=Cart.*") with { Platform = PlatformNames.Windows })!.Order(StringComparer.Ordinal));
    }

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>A list, as XML, of a suite and its tests.</summary>
    private static string List(string suite, params string[] tests)
        => $"<testsuites><testsuite name=\"{suite}\">{string.Concat(tests.Select(test => $"<testcase name=\"{test}\"/>"))}</testsuite></testsuites>";

    /// <summary>Where a list is asked to be written: the last report asked for.</summary>
    private static string ListOf(TestCommand command)
        => command.Arguments.Last(argument => argument.StartsWith("--gtest_output=xml:", StringComparison.Ordinal))["--gtest_output=xml:".Length..];

    /// <summary>What was asked, with where its list and its results go taken out.</summary>
    private static string Asked(TestCommand command)
        => Line(command)
            .Replace(ListOf(command), "{list}", StringComparison.Ordinal)
            .Replace(Path.GetDirectoryName(ListOf(command))!, "{results}", StringComparison.Ordinal);

    /// <summary>
    /// Writes <paramref name="list"/> as XML where it is told to, unless that is null, prints and ends: what it is told to
    /// print, or where nothing is said, the list as GoogleTest prints it as it writes one.
    /// </summary>
    private static Answers Listing(string? list, int exit = 0, string? output = null)
        => new((command, _) =>
        {
            if (list is not null)
            {
                File.WriteAllText(ListOf(command), list);
            }

            return new ShardAnswer(exit, output ?? (list is null ? string.Empty : Printed(list)), string.Empty);
        });

    /// <summary>
    /// A list written as XML as GoogleTest prints it: each suite's line, with its type where it has one, and its tests under
    /// it, each with its value where it has one; nothing where it is no XML.
    /// </summary>
    private static string Printed(string list)
    {
        XDocument document;

        try
        {
            document = XDocument.Parse(list);
        }
        catch (System.Xml.XmlException)
        {
            return string.Empty;
        }

        var printed = new StringBuilder();

        foreach (var suite in document.Root!.Elements("testsuite"))
        {
            var type = suite.Elements("testcase").Select(test => (string?)test.Attribute("type_param")).FirstOrDefault(type => type is not null);

            printed.Append($"{(string?)suite.Attribute("name")}.{(type is null ? string.Empty : $"  # TypeParam = {type}")}\n");

            foreach (var test in suite.Elements("testcase"))
            {
                printed.Append($"  {(string?)test.Attribute("name")}{((string?)test.Attribute("value_param") is { } value ? $"  # GetParam() = {value}" : string.Empty)}\n");
            }
        }

        return printed.ToString();
    }

    /// <summary>
    /// Of the units named for a work item, listed together, each name given after GoogleTest's own filter option chose what
    /// its filter of that name alone chooses, as an entry's own filter is read: the test of its whole name, its case as
    /// written - none where the listing holds none - and each test its wildcards match. A name that holds ':' or '-', which
    /// part the names given together otherwise than it alone, and one given after another option, are not read, and say why.
    /// </summary>
    [Fact]
    public void A_name_given_after_its_filter_option_chose_what_its_filter_of_it_alone_chooses()
    {
        TestUnit adds = new("Math.Adds", []), lower = new("Math.adds", []);
        var listing = new TestListing([adds, lower]);
        var tests = Tests("units|--gtest_output=xml:{results}/r.xml", filter: $"{GoogleTestShards.Filter}=");
        var other = Tests("units|--gtest_output=xml:{results}/r.xml", filter: "--only");

        Assert.Same(adds, Assert.Single(_strategy.Named(tests, listing, "Math.Adds").Units!));
        Assert.Empty(_strategy.Named(tests, listing, "Math.Gone").Units!);
        Assert.Equal([adds, lower], _strategy.Named(tests, listing, "Math.*").Units!);
        Assert.Same(lower, Assert.Single(_strategy.Named(tests, listing, "Math.a?ds").Units!));
        Assert.Equal(
            "'Math.Adds:Math.Subs' holds a ':' or a '-', which part the names given together otherwise than it alone, so what it chooses is not read here",
            _strategy.Named(tests, listing, "Math.Adds:Math.Subs").Untold);
        Assert.Null(_strategy.Named(tests, listing, "Math.*-Math.Adds").Units);
        Assert.Equal(
            "its names are given after '--only', which is not the filter GoogleTest is read here by",
            _strategy.Named(other, listing, "Math.Adds").Untold);
    }

    private SplitTests Tests(string command, Answers? answers = null, string? filter = null)
    {
        var words = command.Split('|');

        return Shards.Tests(
            _temp.Path,
            words[0],
            results => [.. words[1..].Select(word => word.Replace("{results}", results, StringComparison.Ordinal))],
            answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")),
            filter);
    }
}
