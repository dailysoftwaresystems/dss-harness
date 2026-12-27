using System.Xml.Linq;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How a Catch2 program's tests are listed, given and reported, as the source of 3.16.1 says; what its captures hold is in
/// <see cref="ShardCapturesTests"/>.
/// </summary>
public sealed class Catch2ShardsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly Catch2Shards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each test is a unit, named without the blanks around its name as its reports name it, and given in quotes with what
    /// Catch2 reads as its own there escaped. The command's own specs choose what is listed, and none of its reports is
    /// written.
    /// </summary>
    [Fact]
    public async Task Each_test_is_a_unit()
    {
        var answers = Listing("Adds", "  Scenario: a \"quoted\", [tagged] ~one\t", @"back\slash*es", "Adds");
        var listing = await _strategy.ListAsync(
            Tests("./unit|-r|junit::out={results}/r.xml|--order|rand|--out|{results}/o.txt|-sb|[fast]|~[slow],Adds", answers),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("Adds", "\"Adds\"|\"Adds\"", null),
                ("Scenario: a \"quoted\", [tagged] ~one", "\"Scenario: a \\\"quoted\\\"\\, [tagged] ~one\"", null),
                (@"back\slash*es", @"""back\\slash*es""", (string?)null),
            ],
            listing.Units.Select(unit => (unit.Name, string.Join('|', unit.Tests.Select(test => test.Given)), unit.Together)));
        Assert.All(listing.Units, unit => Assert.All(unit.Tests, test => Assert.Equal((unit.Name, false), (test.Name, test.Off))));
        Assert.Equal(
            ["./unit --order rand -sb --list-tests --reporter=xml::out={list} --reporter=xml::out=- [fast] ~[slow],Adds"],
            answers.Asked.Select(command => Line(command).Replace(ListOf(command), "{list}", StringComparison.Ordinal)));
    }

    /// <summary>Catch2 takes names that differ in their case alone for one another, so those tests are dealt as one, and no other is.</summary>
    [Fact]
    public async Task Names_that_differ_in_their_case_run_together()
    {
        var listing = await _strategy.ListAsync(Tests("./unit|--rng-seed|1", Listing("Adds", "Clears", "adds", "ADDS", "Clears")), TestContext.Current.CancellationToken);

        Assert.Equal(
            [("Adds", "Adds"), ("Clears", null), ("adds", "Adds"), ("ADDS", (string?)"Adds")],
            listing.Units.Select(unit => (unit.Name, unit.Together)));
    }

    /// <summary>What is no listing of Catch2 3's is refused and said, and so is a name it can be given no way: neither is ever read as fewer tests.</summary>
    [Theory]
    [InlineData(2, null, "did not list its tests as XML, as Catch2 3 does: it exited 2: Unrecognised token: --list-tests")]
    [InlineData(0, null, "did not list its tests as XML, as Catch2 3 does: it exited 0: Unrecognised token: --list-tests")]
    [InlineData(1, "<MatchingTests/>", "did not list its tests as XML, as Catch2 3 does: it exited 1: Unrecognised token: --list-tests")]
    [InlineData(0, "<Catch2TestRun/>", "could not list its tests: the root of what it wrote is 'Catch2TestRun', and a listing's is 'MatchingTests'")]
    [InlineData(0, "", "lists '', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' or is of several lines. Give it another name")]
    [InlineData(0, "*adds", "lists '*adds', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' or is of several lines. Give it another name")]
    [InlineData(0, "adds*", "lists 'adds*', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' or is of several lines. Give it another name")]
    [InlineData(0, "exclude:adds", "lists 'exclude:adds', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' or is of several lines. Give it another name")]
    [InlineData(0, "adds\nmore", "lists 'adds\nmore', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' or is of several lines. Give it another name")]
    public async Task What_is_no_listing_or_cannot_be_chosen_is_refused(int exit, string? written, string why)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(
            Tests("./unit|--rng-seed|1", new Answers((command, _) =>
            {
                var listing = written is null ? string.Empty : written.StartsWith('<') ? written : Listed("Adds", written);

                if (written is not null)
                {
                    File.WriteAllText(ListOf(command), listing);
                }

                return new ShardAnswer(exit, listing, "Unrecognised token: --list-tests\n");
            })),
            TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, $"Catch2 {why}. No test was run."), (refused.ExitCode, refused.Message));
    }

    /// <summary>A listing that breaks off is refused: what stands before the break is never read as all of it.</summary>
    [Fact]
    public async Task A_listing_that_breaks_off_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(
            Tests("./unit|--rng-seed|1", new Answers((command, _) =>
            {
                File.WriteAllText(ListOf(command), "<MatchingTests><TestCase><Name>Adds</Name></TestCase>");
                return new ShardAnswer(0, string.Empty, string.Empty);
            })),
            TestContext.Current.CancellationToken));

        Assert.StartsWith("Catch2 could not list its tests: it is no XML: ", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A command that starts more than one program - a script that hands its args to each - lists only the last one's tests,
    /// each writing over the file of the one before it, and would run the others' in no shard while every shard passed: it
    /// is refused, by the lists printed beside that file, one for each program. So is one that prints none.
    /// </summary>
    [Theory]
    [InlineData(2, "printed 2 list(s) of its tests beside the one it wrote")]
    [InlineData(0, "printed 0 list(s) of its tests beside the one it wrote")]
    public async Task A_command_that_starts_more_than_one_program_is_refused(int programs, string printed)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(
            Tests("./run_unit_tests.sh|--rng-seed|1", new Answers((command, _) =>
            {
                // Each program writes its list over the one before it, and prints it.
                string[] lists = [Listed("adds"), Listed("clears")];
                var started = lists.Take(programs).ToList();

                File.WriteAllText(ListOf(command), lists[^1]);
                return new ShardAnswer(0, string.Concat(started.Select(list => $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n{list}\n")), string.Empty);
            })),
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed, $"Catch2 {printed}, where one program prints one - as where its command starts more than one program, each writing over "
                + "the list of the one before it, and runs tests no shard would be dealt. Start one test program itself. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>What a program prints around its one list is no list: one is counted where its root begins, and nowhere else.</summary>
    [Fact]
    public async Task What_a_program_prints_around_its_list_is_no_list()
    {
        var listing = await _strategy.ListAsync(
            Tests("./unit|--rng-seed|1", new Answers((command, _) =>
            {
                File.WriteAllText(ListOf(command), Listed("adds"));
                return new ShardAnswer(0, $"set up <MatchingTestsMore\n{Listed("adds")}\ntorn down\n", string.Empty);
            })),
            TestContext.Current.CancellationToken);

        Assert.Equal(["adds"], listing.Units.Select(unit => unit.Name));
    }

    /// <summary>What starts the program in place of it is refused before anything is asked, where its own program is given as a test: a file is no spec of one.</summary>
    [Fact]
    public async Task What_starts_the_program_is_refused()
    {
        _temp.WriteFile("bin/unit");

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("valgrind|bin/unit|--rng-seed|1"), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed, "Catch2 cannot be told from what starts it: its args name the file 'bin/unit', which is no test of its. Start its program itself. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A shard's tests are given in a file, a line each, in place of the command's own specs and its own file. Its XML
    /// report, with what each test took, is written beside every reporter the command names, the one Catch2 prints by where
    /// it names none, and a run whose tests are all skipped passes. Of what the command gives already, nothing is given again.
    /// </summary>
    [Theory]
    [InlineData("./unit|[fast]|-f|mine.txt|~[slow]", "./unit --reporter=console --reporter=xml::out={report} --durations=yes --allow-running-no-tests --input-file={given}")]
    [InlineData("./unit|-r|junit::out={results}/r.xml|-d=no|--allow-running-no-tests|--|[fast]", "./unit -r junit::out={results}/r.xml -d=no --allow-running-no-tests --reporter=xml::out={report} --input-file={given}")]
    public void A_shards_tests_are_given_in_a_file(string command, string given)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("Adds", "Adds"), Unit("a b", "a b", "a b")], Shards.Next(tests)));

        Assert.Equal("Adds\na b\n", File.ReadAllText(run.Given));
        Assert.Equal(Path.Combine(run.Results, "catch2-shard.xml"), run.Report);
        Assert.Equal(
            given.Replace("{report}", run.Report, StringComparison.Ordinal)
                .Replace("{given}", run.Given, StringComparison.Ordinal)
                .Replace("{results}", run.Results, StringComparison.Ordinal),
            Line(run.Command));
    }

    /// <summary>What splits the tests again, what Catch2 would read as an option on one system alone, and a report each shard would write over are refused before anything is built.</summary>
    [Theory]
    [InlineData("./unit|--shard-count|2", "", "its args give '--shard-count', which splits its tests again in each shard")]
    [InlineData("./unit|--shard-index:1", "", "its args give '--shard-index', which splits its tests again in each shard")]
    [InlineData("./unit|--rng-seed|1", "BAZEL_TEST", "its environment sets BAZEL_TEST, with which Catch2 takes its tests and its shards from Bazel")]
    [InlineData("./unit|-r|junit::out=r.xml", "", "its args write a report to 'r.xml', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("./unit|--rng-seed|1|-o|o.txt", "", "its args write a report to 'o.txt', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("./unit|--unheard-of|x", "", "its args give '--unheard-of x', and nothing says whether that is an option and its value or a test beside it: join the two with '=', or give the test first")]
    [InlineData("./unit|-r|junit::out={results}/r.xml|-r|console::out=-::colour-mode=none|--out=%stdout|-sba|[fast]|~[slow]", "", null)]
    [InlineData("./unit|--rng-seed|1", "TESTBRIDGE_TEST_ONLY", "its environment sets TESTBRIDGE_TEST_ONLY, which a Catch2 built with its Bazel support runs in place of the specs it is given, and nothing here says how it was built")]
    [InlineData("./unit|--rng-seed|1", "XML_OUTPUT_FILE", "its environment sets XML_OUTPUT_FILE, a JUnit report a Catch2 built with its Bazel support writes beside its own, which each shard would write over the others'")]
    [InlineData("./unit|--rng-seed|1", "TEST_SHARD_INDEX", null)]
    public void What_would_not_be_the_shards_own_is_refused(string command, string variable, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command) with { Variable = name => name == variable ? "1" : null }));

    /// <summary>
    /// A Catch2 built with its Bazel support reads its environment as it would under Bazel, whatever else says so
    /// (<c>readBazelEnvVars</c>), and nothing says how it was built: where the environment sets every variable Bazel splits
    /// tests by, the tests are refused, as they are split again.
    /// </summary>
    [Fact]
    public void Bazels_split_set_whole_is_refused()
        => Assert.Equal(
            "its environment sets TEST_SHARD_INDEX, TEST_TOTAL_SHARDS, TEST_SHARD_STATUS_FILE, with which a Catch2 built with its Bazel support splits its tests again in each shard",
            _strategy.Problem(Tests("./unit|--rng-seed|1") with { Variable = name => name is "TEST_SHARD_INDEX" or "TEST_TOTAL_SHARDS" or "TEST_SHARD_STATUS_FILE" ? "1" : null }));

    /// <summary>
    /// A listing writes none of a shard's reports: where the command's reports are written, in args or its environment,
    /// refuses its shards and never its listing; what splits its tests again, or runs other tests than its specs choose,
    /// refuses both. A listing of its program starts it with its reporters and its <c>--out</c> taken off, each in any of its
    /// spellings: its value after a blank in its own argument too, as Catch2 reads it and <c>catch_discover_tests</c> writes
    /// an entry's.
    /// </summary>
    [Theory]
    [InlineData("./unit|-r|junit::out=r.xml", "", null)]
    [InlineData("./unit|--rng-seed|1|-o|o.txt", "", null)]
    [InlineData("./unit|--rng-seed|1", "XML_OUTPUT_FILE", null)]
    [InlineData("./unit|--shard-count|2", "", "its args give '--shard-count', which splits its tests again in each shard")]
    [InlineData("./unit|--rng-seed|1", "TESTBRIDGE_TEST_ONLY", "its environment sets TESTBRIDGE_TEST_ONLY, which a Catch2 built with its Bazel support runs in place of the specs it is given, and nothing here says how it was built")]
    public void Where_its_reports_are_written_refuses_no_listing(string command, string variable, string? problem)
    {
        var tests = Tests(command) with { Variable = name => name == variable ? "1" : null };

        Assert.Equal(problem, _strategy.ListingProblem(tests));
        Assert.NotNull(_strategy.Problem(tests));
        Assert.Equal("./unit --rng-seed 1 [fast]", Line(_strategy.Unreported(Tests("./unit|-r|junit::out=r.xml|--rng-seed|1|-o|o.txt|--reporter|console|[fast]"))));
        Assert.Equal("./unit --rng-seed 1 cart adds", Line(_strategy.Unreported(Tests("./unit|cart adds|--rng-seed 1|--reporter junit|--out D:/a/junit/cart_adds.xml"))));
    }

    /// <summary>Only on Windows does Catch2 read a spec that begins with '/' as an option, so only there is one refused.</summary>
    [Theory]
    [InlineData(PlatformNames.Windows, "its args give '/path', which Catch2 reads as an option on Windows: put it in quotes of its own, as in '\"/path\"'")]
    [InlineData(PlatformNames.Linux, null)]
    [InlineData(PlatformNames.MacOs, null)]
    public void A_spec_that_begins_with_a_slash_is_refused_on_Windows_alone(string platform, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests("./unit|--rng-seed|1|/path") with { Platform = platform }));

    /// <summary>
    /// A program is known by a reporter given a file of its own, an option only Catch2 takes, or one of its options given its
    /// value after a blank in one argument, which only Catch2's parser reads so - as <c>catch_discover_tests</c> gives every
    /// entry <c>--order decl</c> - though not by that option given otherwise; ctest, which may hand one on, never is.
    /// </summary>
    [Theory]
    [InlineData("./unit|sells\\, then counts|--order decl", null, true)]
    [InlineData("./unit|clears all|--reporter junit", null, true)]
    [InlineData("./unit|--order|decl", null, false)]
    [InlineData("./unit|--order=decl", null, false)]
    [InlineData("./unit|--orders decl", null, false)]
    [InlineData("./unit|-r junit", null, false)]
    [InlineData("./unit|-r|xml::out=r.xml", null, true)]
    [InlineData("./unit|--rng-seed|1", null, true)]
    [InlineData("./unit|--rng-seed=1", null, true)]
    [InlineData("./unit|--rng-seed:1", null, true)]
    [InlineData("./unit|--rng-seed 1", null, true)]
    [InlineData("./unit", "--allow-running-no-tests", true)]
    [InlineData("./unit|-r|xml", null, false)]
    [InlineData("./unit|--rng-seeds|1", null, false)]
    [InlineData("ctest|--rng-seed=1", null, false)]
    public void A_program_is_known_by_its_options(string command, string? filter, bool matched)
        => Assert.Equal(matched, _strategy.Matches(Tests(command, filter: filter)));

    /// <summary>A test was listed by its name, which its report says alone.</summary>
    [Fact]
    public void A_test_was_listed_by_its_name() => Assert.Equal(["a.b"], _strategy.ListedAs(new ReportedTest("a.b", null, 1)));

    private static TestUnit Unit(string name, params string[] given) => new(name, [.. given.Select(one => new ListedTest(name, one))]);

    /// <summary>The test cases of a listing, each with the tags Catch2 writes for it, as the listing keeps them.</summary>
    private static readonly (string Name, string Tags)[] Cases =
    [
        ("Cart adds", "[fast]"), ("Cart removes", "[cart][fast]"), ("sizes, of two", string.Empty), ("hidden one", "[.][slow]"),
        ("integration", "[.][integration]"), ("throws", "[!throws]"), ("private helper", "[cart]"),
    ];

    /// <summary>
    /// A ctest entry's own specs are read of its program's listing - which its reporter is taken off too - as Catch2's
    /// parser reads them and its spec matches a test case, by its name and its tags: a name whatever the case of its ASCII
    /// letters and the blanks around it, in quotes or not, a <c>*</c> at either end; a tag whatever its case, <c>[.foo]</c>
    /// as <c>.</c> and <c>foo</c>; <c>~</c> and <c>exclude:</c> leave out; a <c>,</c> between filters any of which may
    /// match, specs given apart all of which must; a hidden test only where a filter has a pattern it must match, and with
    /// no spec every other; one tagged <c>[!throws]</c> left out by <c>--nothrow</c> where a spec is given. A spec Catch2
    /// finds invalid - a <c>,</c> in quotes or in a tag - and one that may name a tag alias are not read here.
    /// </summary>
    [Theory]
    [InlineData("", "Cart adds|Cart removes|private helper|sizes, of two|throws")]
    [InlineData("Cart adds", "Cart adds")]
    [InlineData("  CART ADDS ", "Cart adds")]
    [InlineData("\"cart adds\"", "Cart adds")]
    [InlineData("cart*", "Cart adds|Cart removes")]
    [InlineData("*s", "Cart adds|Cart removes|throws")]
    [InlineData("*e*", "Cart removes|hidden one|integration|private helper|sizes, of two")]
    [InlineData("~cart adds", "Cart removes|private helper|sizes, of two|throws")]
    [InlineData("exclude:cart adds", "Cart removes|private helper|sizes, of two|throws")]
    [InlineData("~*private*", "Cart adds|Cart removes|sizes, of two|throws")]
    [InlineData("[cart]", "Cart removes|private helper")]
    [InlineData("[CART]", "Cart removes|private helper")]
    [InlineData("[fast][cart]", "Cart removes")]
    [InlineData("[fast],[cart]", "Cart adds|Cart removes|private helper")]
    [InlineData("~[fast]", "private helper|sizes, of two|throws")]
    [InlineData("exclude:[fast]", "private helper|sizes, of two|throws")]
    [InlineData("[.]", "hidden one|integration")]
    [InlineData("[.integration]", "integration")]
    [InlineData("[slow]", "hidden one")]
    [InlineData("*", "Cart adds|Cart removes|hidden one|integration|private helper|sizes, of two|throws")]
    [InlineData("sizes\\, of two", "sizes, of two")]
    [InlineData("cart adds,sizes\\, of two", "Cart adds|sizes, of two")]
    [InlineData("cart*|~*removes", "Cart adds")]
    [InlineData("throws", "throws")]
    [InlineData("throws|--nothrow", "")]
    [InlineData("--nothrow", "Cart adds|Cart removes|private helper|sizes, of two|throws")]
    [InlineData("cart gone", "")]
    [InlineData("\"cart, adds\"", null)]
    [InlineData("[fast,cart]", null)]
    [InlineData("[@quick]", null)]
    public void An_entrys_own_specs_are_read_as_Catch2_reads_them(string arguments, string? chosen)
    {
        IReadsItsFilter reads = _strategy;
        var tests = Tests(arguments.Length == 0 ? "units|--reporter|console" : $"units|--reporter|console|{arguments}");
        var program = tests with { Command = reads.Unfiltered(tests)! };

        Assert.Equal("units *", Line(program.Command));
        Assert.Equal(chosen?.Split('|', StringSplitOptions.RemoveEmptyEntries), reads.Chooser(program, KeptCases())(tests)?.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A file of specs, given with no spec beside it, is read as Catch2 reads it: a line each, its blanks cut, an empty one
    /// or a comment left out, each in quotes unless it begins with one, any of them matching. Not read here: one given beside
    /// specs, whose order among them Catch2 keeps; one that cannot be read; and on a Windows leg, a spec beyond ASCII or one
    /// that begins with <c>/</c>.
    /// </summary>
    [Fact]
    public void A_file_of_specs_is_read_and_a_spec_not_read_here_is_said()
    {
        IReadsItsFilter reads = _strategy;
        var file = Path.Combine(_temp.Path, "specs.txt");

        File.WriteAllText(file, "cart adds\r\n# a comment\n\n  private helper  \n");

        var given = Tests($"units|--input-file={file}");
        var choose = reads.Chooser(given with { Command = reads.Unfiltered(given)! }, KeptCases());

        Assert.Equal("units *", Line(reads.Unfiltered(given)!));
        Assert.Equal(["Cart adds", "private helper"], choose(given)!.Order(StringComparer.Ordinal));
        Assert.Null(choose(Tests($"units|-f|{file}|cart adds")));
        Assert.Null(choose(Tests($"units|--input-file={Path.Combine(_temp.Path, "gone.txt")}")));
        Assert.Null(choose(Tests("units|café") with { Platform = PlatformNames.Windows }));
        Assert.Null(choose(Tests("units|/cart") with { Platform = PlatformNames.Windows }));
        Assert.Equal(["Cart adds"], choose(Tests("units|cart adds") with { Platform = PlatformNames.Windows })!);
    }

    /// <summary>
    /// The specs of a program's entries that each name a test, as <c>catch_discover_tests</c> gives one an entry, are read in
    /// work linear in the entries: a name matched whole asks only the test cases of that name.
    /// </summary>
    [Fact]
    public void Entries_specs_of_names_are_read_in_work_linear_in_the_entries()
        => LinearWork.Holds(
            size =>
            {
                IReadsItsFilter reads = _strategy;
                var names = Enumerable.Range(0, size).Select(at => $"t{at:D6}").ToList();
                var entries = names.Select(name => Tests($"units|{name}")).ToList();
                var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))], [.. names.Select(name => $"{name}\n[fast]")]);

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
            "Catch2's specs of names");

    /// <summary>
    /// A name and a tag are matched whatever the case of their ASCII letters, as Catch2's <c>toLower</c> folds a byte, and of
    /// no other letter.
    /// </summary>
    [Fact]
    public void Only_ASCII_letters_are_matched_whatever_their_case()
    {
        IReadsItsFilter reads = _strategy;
        var listing = new TestListing([new TestUnit("Ça marche", [])], ["Ça marche\n[Été]"]);

        Assert.Equal(["Ça marche"], Chosen("ÇA MARCHE"));
        Assert.Empty(Chosen("ça marche"));
        Assert.Equal(["Ça marche"], Chosen("[ÉTé]"));
        Assert.Empty(Chosen("[ÉTÉ]"));

        IReadOnlySet<string> Chosen(string spec)
        {
            var tests = Tests($"units|{spec}");

            return reads.Chooser(tests, listing)(tests)!;
        }
    }

    /// <summary>
    /// Catch2 takes one file of specs, its option binding one value, and refuses a second as a token it does not know, so it
    /// runs no test: a command that gives two is not read. A file is read as Catch2 reads it, its bytes as UTF-8 - a byte
    /// order mark kept as the first line's own, which then names no test - and one that is no UTF-8 is not read.
    /// </summary>
    [Fact]
    public void One_file_of_specs_is_read_as_catch2_reads_it_and_a_second_is_refused()
    {
        IReadsItsFilter reads = _strategy;
        var file = Path.Combine(_temp.Path, "adds.txt");
        var marked = Path.Combine(_temp.Path, "marked.txt");
        var invalid = Path.Combine(_temp.Path, "invalid.txt");

        File.WriteAllText(file, "cart adds\n");
        File.WriteAllBytes(marked, [0xEF, 0xBB, 0xBF, .. "cart adds\nprivate helper\n"u8]);
        File.WriteAllBytes(invalid, [.. "cart "u8, 0xFF, .. " adds\n"u8]);

        var one = Tests($"units|--input-file|{file}");
        var choose = reads.Chooser(one with { Command = reads.Unfiltered(one)! }, KeptCases());

        Assert.Equal(["Cart adds"], choose(one)!);
        Assert.Null(choose(Tests($"units|--input-file|{file}|-f|{file}")));
        Assert.Equal(["private helper"], choose(Tests($"units|--input-file|{marked}"))!);
        Assert.Null(choose(Tests($"units|--input-file|{invalid}")));
    }

    /// <summary>A listing of <see cref="Cases"/>, as <see cref="Catch2Shards.ListAsync"/> keeps it.</summary>
    private static TestListing KeptCases()
        => new([.. Cases.Select(test => new TestUnit(test.Name, []))], [.. Cases.Select(test => $"{test.Name}\n{test.Tags}")]);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>Where a listing is asked to be written: the file, not the output it is printed to beside it.</summary>
    internal static string ListOf(TestCommand command)
        => command.Arguments.Single(argument => argument.StartsWith("--reporter=xml::out=", StringComparison.Ordinal) && argument != "--reporter=xml::out=-")["--reporter=xml::out=".Length..];

    /// <summary>A listing of tests of these names, as Catch2's source has its XML reporter write one.</summary>
    internal static string Listed(params string[] names)
        => new XElement(
            "MatchingTests",
            names.Select(name => new XElement(
                "TestCase",
                new XElement("Name", name),
                new XElement("ClassName"),
                new XElement("Tags", "[fast]"),
                new XElement("SourceInfo", new XElement("File", "unit.cpp"), new XElement("Line", 3))))).ToString();

    /// <summary>Writes a listing of tests of these names where it is told to, and prints it, as one program does.</summary>
    private static Answers Listing(params string[] names)
        => new((command, _) =>
        {
            File.WriteAllText(ListOf(command), Listed(names));
            return new ShardAnswer(0, Listed(names), string.Empty);
        });

    /// <summary>
    /// A failed run's failure is its red tests' alone where Catch2 ended 42, each test it was dealt was reported, and its own
    /// XML report says a release whose code was read wrote it; anything else leaves it untold, naming what.
    /// </summary>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="reported">Whether each test it was dealt reported an outcome.</param>
    /// <param name="version">What its report says of the version that wrote it, as an attribute.</param>
    /// <param name="beyond">Why it may have failed beyond its red tests; none where it did not.</param>
    [Theory]
    [InlineData(42, true, "catch2-version=\"3.16.1\"", null)]
    [InlineData(42, true, "catch2-version=\"3.15.0\"", "Catch2 ends 42 where a test failed, and its report was written by Catch2 3.15.0, a version whose rules are not read here: those of its final releases of 3.16 are")]
    [InlineData(42, true, "catch2-version=\"3.17.0\"", "Catch2 ends 42 where a test failed, and its report was written by Catch2 3.17.0, a version whose rules are not read here: those of its final releases of 3.16 are")]
    [InlineData(42, true, "", "Catch2 ends 42 where a test failed, and its report names no version of Catch2")]
    [InlineData(42, false, "", "Catch2 ends 42 where a test failed, and its reports do not hold an outcome of each test it was dealt, as those of a run that stopped before its last do not")]
    [InlineData(1, true, "", "Catch2 ended 1, and it ends 42 where a test failed")]
    [InlineData(23, true, "", "Catch2 ended 23, and it ends 42 where a test failed")]
    public async Task ARunsFailure_IsItsRedTestsAlone_WhereItEndedByThem(int exitCode, bool reported, string version, string? beyond)
    {
        var report = _temp.WriteFile("red.xml", ShardFixtures.Text("catch2", "report.xml").Replace("catch2-version=\"3.16.1\"", version, StringComparison.Ordinal));

        Assert.Equal(beyond, await new Catch2Shards().BeyondAsync(Shards.Ended(exitCode) with { Reported = reported, Report = report }, TestContext.Current.CancellationToken));
    }

    /// <summary>How help says Catch2 tells it, whole.</summary>
    [Fact]
    public void Catch2_says_what_tells_that_its_red_tests_alone_failed_it()
        => Assert.Equal(
            "its exit code 42, which it ends with where a test failed - and with none of its other codes: 1 at an error, 2 where it ran no test, 3 where a spec matched none, 4 where each test was "
                + "skipped, 5 and 6 for a spec or a reporter it cannot read - where its own XML report was written by a final release of 3.16 and holds an outcome of each test it was dealt",
            new Catch2Shards().Tells);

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
