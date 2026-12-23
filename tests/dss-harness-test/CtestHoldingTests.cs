using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Which of ctest's entries holds a test a change reaches, as ctest 4.3.2 listed a project of every kind of entry
/// (<c>fixtures/shards/ctest/programs-show-only.json</c>) and as its doctest program listed itself
/// (<c>doc-list.xml</c>): an entry's program is asked by the one strategy that knows its command, and says itself which
/// tests it holds; an entry no strategy knows holds what the leg's build says its program is made of
/// (<see cref="CtestProgramsTests"/>), and hides nothing of the others.
/// </summary>
public sealed class CtestHoldingTests : IDisposable, IListsItsFixture<CtestShards>
{
    private readonly TempDirectory _temp = new();
    private readonly CtestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// An entry whose command names no framework's own option - the bare program, as <c>add_test(NAME doc COMMAND
    /// doc_units)</c> declares it, which would run its tests if asked another framework's listing option - a script, one of
    /// another language, and one its framework's strategy would refuse (<c>--no-run</c>) are unknown, and the listing names
    /// each; each entry known is still answered for the tests it holds, and none of those is. Each
    /// known program is asked once for each directory, by its own strategy's listing alone, its entries' own filters - a
    /// wildcard that may choose more among them - taken off and read of that one answer.
    /// </summary>
    [Fact]
    public async Task An_entry_no_strategy_knows_hides_nothing_of_the_others()
    {
        var asked = new List<TestCommand>();
        var listing = await _strategy.ListAsync(Tests(ShardFixtures.Text("ctest", "programs-show-only.json"), asked), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "4.3.2", $"{CtestShards.Unknown}doc", $"{CtestShards.Unknown}doc_no_run", $"{CtestShards.Unknown}plain", $"{CtestShards.Unknown}script",
                $"{CtestShards.Unknown}python",
            ],
            listing.About);
        Assert.Equal(["doc_one", "doc_none", "fails", "from_a_directory", "disabled", "will_fail"], Entries(listing.Programs.Keys));
        Assert.All(listing.Programs.Values, programs => Assert.IsType<DoctestShards>(Assert.Single(programs).Strategy));
        Assert.Equal(
            ["--list-test-cases", "--list-test-cases"],
            asked.Skip(2).Select(command => string.Join(' ', command.Arguments.TakeWhile(argument => argument != "--reporters=xml"))));
        Assert.Equal(["D:/a/app/app/build", "D:/a/app/app"], asked.Skip(2).Select(command => command.WorkingDirectory));
        Assert.Equal(["fails", "will_fail"], _strategy.Holding(listing, Doctest("fails")).Select(unit => unit.Name));
        Assert.Equal(["from_a_directory", "disabled"], _strategy.Holding(listing, Doctest("adds")).Select(unit => unit.Name));
    }

    /// <summary>
    /// A listing only to deal the tests to shards starts ctest alone - its version, and its description of the entries - and
    /// nothing of any entry's program, which only the selection reads: it names no program, so the selection, were it asked,
    /// would be told no entry holds a test.
    /// </summary>
    [Fact]
    public async Task A_listing_to_deal_the_tests_starts_nothing_of_an_entrys()
    {
        var asked = new List<TestCommand>();
        var listing = await _strategy.ListAsync(
            Tests(ShardFixtures.Text("ctest", "programs-show-only.json"), asked) with { ForSelection = false },
            TestContext.Current.CancellationToken);

        Assert.Equal(["4.3.2"], listing.About);
        Assert.Empty(listing.Programs);
        Assert.Equal(["--version", $"--test-dir build {CtestEntries.ShowOnly}"], asked.Select(command => string.Join(' ', command.Arguments)));
        Assert.Equal(11, listing.Units.Count);
        Assert.Empty(_strategy.Holding(listing, Doctest("adds")));
    }

    /// <summary>
    /// An entry whose program's listing fails however it does - here, where it starts from another directory than the
    /// others, the file it writes cannot be written - is one whose program no strategy can say, as any other unknown entry
    /// is: the listing still lists every entry, and names it; the entries whose own listing did not fail are known.
    /// </summary>
    [Fact]
    public async Task An_entry_whose_listing_fails_in_any_way_is_unknown()
    {
        var listing = await _strategy.ListAsync(
            Tests(ShardFixtures.Text("ctest", "programs-show-only.json"), [], fails: command => command.WorkingDirectory == "D:/a/app/app"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "4.3.2", $"{CtestShards.Unknown}doc", $"{CtestShards.Unknown}doc_no_run", $"{CtestShards.Unknown}plain", $"{CtestShards.Unknown}script",
                $"{CtestShards.Unknown}python", $"{CtestShards.Unknown}from_a_directory",
            ],
            listing.About);
        Assert.Equal(["doc_one", "doc_none", "fails", "disabled", "will_fail"], Entries(listing.Programs.Keys));
    }

    /// <summary>
    /// Where every entry's program is known, an entry holds a test where its program's own strategy says what it listed
    /// holds it - doctest's, by the test's name - and a test no program is told to list is held by none, and may be in the
    /// entry whose program lists a test the graph knows none of; one of another framework alone is in no such program. The entry
    /// is the capture's <c>doc</c>, given an option only doctest takes that chooses nothing (<c>--no-intro</c>), so its
    /// program lists itself as the capture shows.
    /// </summary>
    [Fact]
    public async Task An_entry_holds_a_test_where_its_programs_own_strategy_says_so()
    {
        var listing = await ((IListsItsFixture)this).ListedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["4.3.2"], listing.About);
        Assert.Equal(["doc"], _strategy.Holding(listing, Doctest("adds")).Select(unit => unit.Name));
        Assert.Equal(["doc"], _strategy.Holding(listing, Doctest("sizes", cases: true)).Select(unit => unit.Name));

        var gone = Doctest("is listed by no program");
        var jest = gone with { Frameworks = ["jest"] };

        Assert.Empty(_strategy.Holding(listing, gone));
        Assert.Equal(["doc"], _strategy.MayHold(listing, new UntoldAsk([gone], [gone], [Doctest("adds")])).Select(one => one.Unit.Name));
        Assert.Empty(_strategy.MayHold(listing, new UntoldAsk([Doctest("adds")], [], [])));
        Assert.Empty(_strategy.MayHold(listing, new UntoldAsk([Doctest("adds"), jest], [jest], [])));
    }

    /// <summary>
    /// Entries that start one program alike, each with a filter of its own its strategy reads here - doctest's test-case
    /// filter, as doctest_discover_tests adds one, a wildcard among them - list the program once, their filters taken off, and
    /// each holds what its filter chooses of that listing: among several entries, only those that choose a test hold it; one
    /// whose filter chooses no listed name holds none. One that starts it otherwise - given an option only doctest takes,
    /// that chooses nothing, and no filter - lists it as it starts it, and holds every test; and one whose filter is not read
    /// here - a name beyond ASCII on a Windows leg, whose program reads its command line in the system's code page - is
    /// listed by its own command, and holds what that lists.
    /// </summary>
    [Fact]
    public async Task Entries_of_one_program_list_it_once_and_each_holds_what_its_filter_chooses()
    {
        var asked = new List<TestCommand>();
        var document = JsonDepth.ParseNode(Kept(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc", "doc_one", "doc_none", "fails", "will_fail"))!;
        var entries = document["tests"]!.AsArray();
        var beyond = entries[2]!.DeepClone();

        entries[0]!["command"]!.AsArray().Add("--no-intro");
        beyond["name"] = "beyond";
        beyond["command"] = new JsonArray("D:/a/app/app/build/doc_units.exe", "--test-case=caf\u00e9");
        entries.Add(beyond);

        var listing = await _strategy.ListAsync(Tests(document.ToJsonString(), asked) with { Platform = PlatformNames.Windows }, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["--no-intro --list-test-cases --reporters=xml", "--list-test-cases --reporters=xml", "--test-case=caf\u00e9 --list-test-cases --reporters=xml"],
            asked.Where(command => Path.GetFileName(command.Program) == "doc_units.exe")
                .Select(command => string.Join(' ', command.Arguments.Where(argument => !argument.StartsWith("--out=", StringComparison.Ordinal)))));
        Assert.Equal(["doc", "fails", "will_fail", "beyond"], _strategy.Holding(listing, Doctest("fails")).Select(unit => unit.Name));
        Assert.Equal(["doc", "doc_one", "beyond"], _strategy.Holding(listing, Doctest("in a suite")).Select(unit => unit.Name));
        Assert.Equal(["doc", "beyond"], _strategy.Holding(listing, Doctest("adds")).Select(unit => unit.Name));
        Assert.Empty(_strategy.Holding(listing, Doctest("is listed by no program")));
    }

    /// <summary>
    /// Which entries hold each test a change reaches is found in work linear in the entries and the tests: the entries are
    /// indexed once for the listing, and a test asks the program they share once and finds its entries by one lookup - one
    /// entry a test, as <c>gtest_discover_tests</c> makes them, is never their product.
    /// </summary>
    [Fact]
    public void Which_entries_hold_each_test_is_found_in_work_linear_in_the_entries()
        => LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(0, size).Select(at => $"Cart.Test{at}").ToList();
                var program = new TestListing([.. names.Select(name => new TestUnit(name, []))]);
                var googleTest = new GoogleTestShards();
                var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))], "4.3.2")
                {
                    Programs = names.ToDictionary(
                        name => name,
                        name => (IReadOnlyList<ProgramListing>)[new ProgramListing(googleTest, program) { Chosen = new HashSet<string>([name], StringComparer.Ordinal) }],
                        StringComparer.Ordinal),
                };
                var tests = Enumerable.Range(0, size)
                    .Select(at => new AffectedTest($"units.cpp:{at}", $"Cart.Test{at}", "tests/units.cpp", at, at, ["googletest"]) { Groups = ["Cart"], Name = $"Test{at}" })
                    .ToList();

                return () =>
                {
                    foreach (var test in tests)
                    {
                        Assert.Equal([test.Qualified], _strategy.Holding(listing, test).Select(unit => unit.Name));
                    }
                };
            },
            100,
            "which ctest entries hold each test");

    /// <summary>
    /// Which entries hold each test is found in work linear in the programs too: a program an entry, a test a program, as a
    /// leg of one test program a test makes them, is never the tests times the programs - the listings of one strategy are
    /// asked as one.
    /// </summary>
    [Fact]
    public void Which_entries_hold_each_test_is_found_in_work_linear_in_the_programs()
        => LinearWork.Holds(
            size =>
            {
                var names = Enumerable.Range(0, size).Select(at => $"Cart.Test{at}").ToList();
                var googleTest = new GoogleTestShards();
                var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))], "4.3.2")
                {
                    Programs = names.ToDictionary(
                        name => name,
                        name => (IReadOnlyList<ProgramListing>)[new ProgramListing(googleTest, new TestListing([new TestUnit(name, [])])) { Chosen = new HashSet<string>([name], StringComparer.Ordinal) }],
                        StringComparer.Ordinal),
                };
                var tests = Enumerable.Range(0, size)
                    .Select(at => new AffectedTest($"units.cpp:{at}", $"Cart.Test{at}", "tests/units.cpp", at, at, ["googletest"]) { Groups = ["Cart"], Name = $"Test{at}" })
                    .ToList();

                return () =>
                {
                    foreach (var test in tests)
                    {
                        Assert.Equal([test.Qualified], _strategy.Holding(listing, test).Select(unit => unit.Name));
                    }
                };
            },
            100,
            "which ctest entries of many programs hold each test");

    /// <summary>
    /// An entry whose filter its strategy reads here is weighed as the program its filter leaves: Boost.Test's own
    /// <c>--run_test</c>, which that strategy refuses where it is to run shards, is read of its program's tree, and each
    /// entry holds what it chooses - a test it depends on among them.
    /// </summary>
    [Fact]
    public async Task An_entrys_filter_its_strategy_refuses_for_shards_is_read_of_its_program()
    {
        var document = JsonDepth.ParseNode(Kept(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc_one", "doc_none"))!;
        var entries = document["tests"]!.AsArray();

        entries[0]!["command"] = new JsonArray("D:/a/app/app/build/boost_units.exe", "--log_level=test_suite", "--run_test=shop/removes");
        entries[1]!["command"] = new JsonArray("D:/a/app/app/build/boost_units.exe", "--log_level=test_suite", "--run_test=other");

        var listing = await _strategy.ListAsync(BoostLeg(document, []), TestContext.Current.CancellationToken);

        Assert.Equal(["doc_one"], _strategy.Holding(listing, Boost("shop", "adds")).Select(unit => unit.Name));
        Assert.Equal(["doc_none"], _strategy.Holding(listing, Boost("other", "one")).Select(unit => unit.Name));
        Assert.Empty(_strategy.Holding(listing, Boost(null, "top")));
    }

    /// <summary>
    /// Entries that each write a report of their own where no shard's results are - as <c>doctest_discover_tests</c>'
    /// <c>JUNIT_OUTPUT_DIR</c> has each give <c>--reporters=junit</c> and an <c>--out</c> of its own - are refused by no
    /// listing, which writes none of them: their program is listed once, its filters and their reports taken off, and each
    /// holds what its filter chooses of it. Entries whose filter is not read here, alike but for their reports, are listed
    /// once by their own command, their reports taken off too, and each holds what that lists - a test of a suite where
    /// those listings say the unit is in it, for each says doctest's suites of each unit.
    /// </summary>
    [Fact]
    public async Task Entries_that_each_write_their_own_report_list_their_program_once()
    {
        var asked = new List<TestCommand>();
        var document = JsonDepth.ParseNode(Kept(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc_one", "doc_none", "fails", "will_fail"))!;
        var entries = document["tests"]!.AsArray();

        foreach (var name in new[] { "beyond", "beyond_too" })
        {
            var beyond = entries[2]!.DeepClone();

            beyond["name"] = name;
            beyond["command"] = new JsonArray("D:/a/app/app/build/doc_units.exe", "--test-case=caf\u00e9");
            entries.Add(beyond);
        }

        foreach (var entry in entries)
        {
            entry!["command"]!.AsArray().Add("--reporters=junit");
            entry["command"]!.AsArray().Add($"--out=D:/a/app/app/build/junit/{entry["name"]!.GetValue<string>()}.xml");
        }

        var listing = await _strategy.ListAsync(Tests(document.ToJsonString(), asked) with { Platform = PlatformNames.Windows }, TestContext.Current.CancellationToken);

        Assert.Equal(["4.3.2"], listing.About);
        Assert.Equal(
            ["--list-test-cases --reporters=xml", "--test-case=caf\u00e9 --list-test-cases --reporters=xml"],
            asked.Where(command => Path.GetFileName(command.Program) == "doc_units.exe")
                .Select(command => string.Join(' ', command.Arguments.Where(argument => !argument.StartsWith("--out=", StringComparison.Ordinal)))));
        Assert.Equal(["fails", "will_fail", "beyond", "beyond_too"], _strategy.Holding(listing, Doctest("fails")).Select(unit => unit.Name));
        Assert.Equal(["doc_one", "beyond", "beyond_too"], _strategy.Holding(listing, Doctest("in a suite")).Select(unit => unit.Name));
        Assert.Equal(["doc_one", "beyond", "beyond_too"], _strategy.Holding(listing, Doctest("in a suite", suite: "math")).Select(unit => unit.Name));
        Assert.Empty(_strategy.Holding(listing, Doctest("in a suite", suite: "other")));
    }

    /// <summary>
    /// Entries as each framework's own CMake function adds them, an entry a test, are known by the form it writes them in,
    /// and list their program once, each holding what its own filter chooses of it - so a leg of them narrows. Their forms
    /// as each script writes its <c>add_test</c>: <c>gtest_discover_tests</c>' (CMake 4.3's
    /// <c>GoogleTestAddTests.cmake</c>) the program, <c>--gtest_filter=</c> the test, <c>--gtest_also_run_disabled_tests</c>,
    /// and <c>--gtest_output=xml:</c> a file of its own where <c>XML_OUTPUT_DIR</c> names a directory;
    /// <c>doctest_discover_tests</c>' (doctest 2.5.3's <c>doctestAddTests.cmake</c>) <c>--test-case=</c> the test, its commas
    /// escaped, then <c>--reporters=junit</c> and <c>--out=</c> a file of its own where <c>JUNIT_OUTPUT_DIR</c> names one;
    /// <c>catch_discover_tests</c>' (Catch2 3.16.1's <c>CatchAddTests.cmake</c>) the test's name, its <c>\</c>, <c>,</c>,
    /// <c>[</c>, <c>]</c> and <c>;</c> escaped, then a reporter where <c>REPORTER</c> names one, <c>--order decl</c>, and an
    /// <c>--out</c> where <c>OUTPUT_DIR</c> names a directory - each of those three one argument, its value after a blank,
    /// as only Catch2's parser reads one.
    /// </summary>
    [Fact]
    public async Task Entries_as_each_frameworks_cmake_function_adds_them_are_known_by_their_form()
    {
        const string GoogleTestProgram = "D:/a/app/app/build/gtest_units.exe";
        const string DoctestProgram = "D:/a/app/app/build/doc_units.exe";
        const string Catch2Program = "D:/a/app/app/build/catch_units.exe";
        var document = JsonDepth.ParseNode(Kept(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc_none"))!;
        var entries = document["tests"]!.AsArray();
        var model = entries[0]!.DeepClone();
        var asked = new List<TestCommand>();

        entries.Clear();

        // Where each starts is a directory of this machine's: Catch2's listing looks there for a file its specs may name.
        foreach (var property in model["properties"]!.AsArray().Where(property => property!["name"]!.GetValue<string>() == "WORKING_DIRECTORY"))
        {
            property!["value"] = _temp.Path;
        }

        foreach (var (name, command) in new (string, JsonArray)[]
        {
            ("Cart.Totals", new JsonArray(GoogleTestProgram, "--gtest_filter=Cart.Totals", "--gtest_also_run_disabled_tests", "--gtest_output=xml:D:/a/app/app/build/xml/Cart.Totals.xml")),
            ("Cart.Empties", new JsonArray(GoogleTestProgram, "--gtest_filter=Cart.Empties", "--gtest_also_run_disabled_tests")),
            ("with a, comma and \\ backslash", new JsonArray(DoctestProgram, "--test-case=with a\\, comma and \\ backslash", "--reporters=junit", "--out=D:/a/app/app/build/junit/with a, comma and - backslash.xml")),
            ("adds", new JsonArray(DoctestProgram, "--test-case=adds")),
            ("sells, then counts", new JsonArray(Catch2Program, "sells\\, then counts", "--reporter junit", "--order decl", "--out D:/a/app/app/build/junit/sells__then_counts.xml")),
            ("clears all", new JsonArray(Catch2Program, "clears all", "--order decl")),
        })
        {
            var entry = model.DeepClone();

            entry["name"] = name;
            entry["command"] = command;
            entries.Add(entry);
        }

        var tests = Shards.Tests(
            _temp.Path,
            Ctest.Program,
            _ => ["--test-dir", "build"],
            new Answers((command, _) =>
            {
                if (command.Program == Ctest.Program)
                {
                    return command.Arguments is ["--version"]
                        ? new ShardAnswer(0, "ctest version 4.3.2\n\nCMake suite maintained and supported by Kitware (kitware.com/cmake).\n", string.Empty)
                        : new ShardAnswer(0, document.ToJsonString(), string.Empty);
                }

                asked.Add(command);

                switch (command.Program)
                {
                    case GoogleTestProgram:
                        return new ShardAnswer(0, "Cart.\n  Totals\n  Empties\n", string.Empty);

                    case DoctestProgram:
                        File.WriteAllText(command.Arguments.Single(argument => argument.StartsWith("--out=", StringComparison.Ordinal))["--out=".Length..], ShardFixtures.Text("ctest", "doc-list.xml"));
                        return new ShardAnswer(0, string.Empty, string.Empty);

                    default:
                        Assert.Equal(Catch2Program, command.Program);

                        var listed = Catch2ShardsTests.Listed("sells, then counts", "clears all");

                        File.WriteAllText(Catch2ShardsTests.ListOf(command), listed);
                        return new ShardAnswer(0, $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n{listed}\n", string.Empty);
                }
            })) with { ForSelection = true };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(["4.3.2"], listing.About);
        Assert.Equal([GoogleTestProgram, DoctestProgram, Catch2Program], asked.Select(command => command.Program));
        Assert.Equal(["Cart.Totals"], _strategy.Holding(listing, GoogleTestOf("Cart", "Totals")).Select(unit => unit.Name));
        Assert.Equal(["Cart.Empties"], _strategy.Holding(listing, GoogleTestOf("Cart", "Empties")).Select(unit => unit.Name));
        Assert.Equal(["with a, comma and \\ backslash"], _strategy.Holding(listing, Doctest("with a, comma and \\ backslash")).Select(unit => unit.Name));
        Assert.Equal(["adds"], _strategy.Holding(listing, Doctest("adds")).Select(unit => unit.Name));
        Assert.Equal(["sells, then counts"], _strategy.Holding(listing, Catch2Of("sells, then counts")).Select(unit => unit.Name));
        Assert.Equal(["clears all"], _strategy.Holding(listing, Catch2Of("clears all")).Select(unit => unit.Name));

        static AffectedTest GoogleTestOf(string suite, string name)
            => new($"units.cpp:{name}", $"{suite}.{name}", "tests/units.cpp", 1, 2, ["googletest"]) { Groups = [suite], Name = name };

        static AffectedTest Catch2Of(string name)
            => new($"units.cpp:{name}", name, "tests/units.cpp", 1, 2, ["catch2"]) { Name = name };
    }

    /// <summary>
    /// An entry that gives its program a test's name and nothing else - <c>catch_discover_tests</c>' form without the
    /// <c>--order decl</c> 3.16.1 adds - names no framework's option, as a plain program's bare <c>add_test</c> does: it is
    /// known to no strategy, nothing of its program is asked, and the listing names it, so what its program is made of alone
    /// says what it runs.
    /// </summary>
    [Fact]
    public async Task An_entry_of_a_name_alone_is_known_to_none()
    {
        var document = JsonDepth.ParseNode(Kept(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc_none"))!;
        var asked = new List<TestCommand>();

        document["tests"]![0]!["command"] = new JsonArray("D:/a/app/app/build/catch_units.exe", "sells\\, then counts");

        var listing = await _strategy.ListAsync(Tests(document.ToJsonString(), asked), TestContext.Current.CancellationToken);

        Assert.Equal(["4.3.2", $"{CtestShards.Unknown}doc_none"], listing.About);
        Assert.Equal([Ctest.Program, Ctest.Program], asked.Select(command => command.Program));
        Assert.Empty(_strategy.Holding(listing, new AffectedTest("units.cpp:sells", "sells, then counts", "tests/units.cpp", 1, 2, ["catch2"]) { Name = "sells, then counts" }));
    }

    /// <summary>
    /// Where an entry has its log and its report written refuses no listing, which writes neither, though it refuses the
    /// leg's shards: Boost.Test entries that each name a log of their own where no shard's results are, in a leg whose
    /// environment names its report's format, list their program once - its log taken off with the filters, the report its
    /// listing is written to its own - and each holds what its filter chooses.
    /// </summary>
    [Fact]
    public async Task Where_an_entry_writes_its_log_and_its_report_refuses_no_listing()
    {
        var asked = new List<TestCommand>();
        var document = JsonDepth.ParseNode(Kept(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc_one", "doc_none"))!;
        var entries = document["tests"]!.AsArray();

        entries[0]!["command"] = new JsonArray("D:/a/app/app/build/boost_units.exe", "--log_sink=D:/a/app/app/build/one.log", "--run_test=shop/removes");
        entries[1]!["command"] = new JsonArray("D:/a/app/app/build/boost_units.exe", "--log_sink=D:/a/app/app/build/none.log", "--run_test=other");

        var tests = BoostLeg(document, asked) with { Variable = name => name == "BOOST_TEST_REPORT_FORMAT" ? "XML" : null };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var program = tests with { Command = new TestCommand("D:/a/app/app/build/boost_units.exe", [], tests.Command.Environment) };

        Assert.Equal(
            (null, "its environment sets BOOST_TEST_REPORT_FORMAT, which each shard would read over the report and the choice it is given: unset it, or give the option in args"),
            (new BoostTestShards().ListingProblem(program), new BoostTestShards().Problem(program)));
        Assert.Equal(
            ["--list_content", "--list_content=DOT"],
            asked.Select(command => string.Join(' ', command.Arguments.Where(argument => !argument.StartsWith("--report_sink=", StringComparison.Ordinal)))));
        Assert.Equal(["doc_one"], _strategy.Holding(listing, Boost("shop", "adds")).Select(unit => unit.Name));
        Assert.Equal(["doc_none"], _strategy.Holding(listing, Boost("other", "one")).Select(unit => unit.Name));
    }

    /// <summary>
    /// The listings of one strategy's programs, made one, keep what each says of each unit only where each says that it says
    /// one thing a unit (<see cref="TestListing.AboutEachUnit"/>), never where its count of words happens to be its count of
    /// units: doctest's suites of a unit are read where its listing says them so, and a listing of one word said of the
    /// whole, whatever that word is, says no unit's suites - so a test of a suite it holds is answered by none of its units.
    /// </summary>
    [Fact]
    public void A_programs_words_of_each_unit_are_kept_where_its_listing_says_it_has_one_a_unit()
    {
        var doctest = new DoctestShards();
        var listing = new TestListing([new TestUnit("a", []), new TestUnit("b", [])], "4.3.2")
        {
            Programs = new Dictionary<string, IReadOnlyList<ProgramListing>>(StringComparer.Ordinal)
            {
                ["a"] = [new ProgramListing(doctest, new TestListing([new TestUnit("in a suite", [])], "suite=math") { AboutEachUnit = true })],
                ["b"] = [new ProgramListing(doctest, new TestListing([new TestUnit("in a suite", [])], "suite=math"))],
            },
        };

        Assert.Equal(["a"], _strategy.Holding(listing, new AffectedTest("units.cpp:in a suite", "in a suite", "tests/units.cpp", 1, 2, ["doctest"]) { Name = "in a suite", Groups = ["math"] }).Select(unit => unit.Name));
    }

    /// <summary>A graph test of Boost.Test's, of <paramref name="suite"/> where one is named.</summary>
    private static AffectedTest Boost(string? suite, string name)
        => new($"units.cpp:{name}", name, "tests/units.cpp", 1, 2, ["boost"]) { Groups = suite is null ? [] : [suite], Name = name };

    /// <summary>
    /// ctest's leg listed for the selection, answering ctest as 4.3.2 did with <paramref name="document"/>'s entries, and their
    /// Boost.Test program as it lists and draws itself, written where it is asked to; each of the program's commands told to
    /// <paramref name="asked"/>.
    /// </summary>
    private SplitTests BoostLeg(JsonNode document, List<TestCommand> asked)
        => Shards.Tests(
            _temp.Path,
            Ctest.Program,
            _ => ["--test-dir", "build"],
            new Answers((command, _) =>
            {
                if (command.Program == Ctest.Program)
                {
                    return command.Arguments is ["--version"]
                        ? new ShardAnswer(0, "ctest version 4.3.2\n\nCMake suite maintained and supported by Kitware (kitware.com/cmake).\n", string.Empty)
                        : new ShardAnswer(0, document.ToJsonString(), string.Empty);
                }

                asked.Add(command);

                var sink = command.Arguments.Single(argument => argument.StartsWith("--report_sink=", StringComparison.Ordinal))["--report_sink=".Length..];

                File.WriteAllText(sink, command.Arguments.Contains("--list_content=DOT") ? BoostTestShardsTests.Drawn : BoostTestShardsTests.Listed);
                return new ShardAnswer(0, string.Empty, string.Empty);
            })) with { ForSelection = true };

    /// <summary>
    /// Entries that start one xUnit.net program, each with a filter of its own runner's, list the program once, those
    /// filters taken off, and each holds the classes its filter chooses of that listing as xUnit.net matches it.
    /// </summary>
    [Fact]
    public async Task Entries_of_one_xunit_program_list_it_once_and_each_holds_what_its_filter_chooses()
    {
        const string Program = "D:/a/app/app/build/xunit_units.exe";
        const string Listed = """
            [{"Assembly":"D:\\a\\app\\app\\build\\xunit_units.dll","DisplayName":"Shop.Cart.Adds","ID":"1","Class":"Shop.Cart","Method":"Adds"},
            {"Assembly":"D:\\a\\app\\app\\build\\xunit_units.dll","DisplayName":"Shop.Cart+Line.Totals","ID":"2","Class":"Shop.Cart+Line","Method":"Totals","Traits":{"Category":["Slow"]}}]
            """;
        var document = JsonDepth.ParseNode(Kept(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc_one", "doc_none"))!;
        var entries = document["tests"]!.AsArray();
        var asked = new List<TestCommand>();

        entries[0]!["command"] = new JsonArray(Program, "-class", "Shop.Cart");
        entries[1]!["command"] = new JsonArray(Program, "-trait", "Category=Slow");

        var tests = Shards.Tests(
            _temp.Path,
            Ctest.Program,
            _ => ["--test-dir", "build"],
            new Answers((command, _) =>
            {
                if (command.Program == Ctest.Program)
                {
                    return command.Arguments is ["--version"]
                        ? new ShardAnswer(0, "ctest version 4.3.2\n\nCMake suite maintained and supported by Kitware (kitware.com/cmake).\n", string.Empty)
                        : new ShardAnswer(0, document.ToJsonString(), string.Empty);
                }

                asked.Add(command);

                return command.Arguments is ["-assemblyInfo"]
                    ? new ShardAnswer(0, """{"core-framework":"4.0.2"}""", string.Empty)
                    : new ShardAnswer(0, Listed, string.Empty);
            })) with { ForSelection = true };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal([["-list", "full/json"], ["-assemblyInfo"]], asked.Select(command => command.Arguments));
        Assert.Equal(["doc_one"], _strategy.Holding(listing, Xunit("Cart")).Select(unit => unit.Name));
        Assert.Equal(["doc_none"], _strategy.Holding(listing, Xunit("Cart", "Line")).Select(unit => unit.Name));

        static AffectedTest Xunit(params string[] types)
            => new("CartTests.cs:Adds", "Adds", "tests/CartTests.cs", 1, 2, ["xunit"]) { Types = types, Scope = "Shop", Name = "Adds" };
    }

    /// <summary>ctest's description of its entries with only those named <paramref name="names"/> kept, as they are.</summary>
    private static string Kept(string described, params string[] names)
    {
        var document = JsonDepth.ParseNode(described)!;
        var tests = document["tests"]!.AsArray();

        foreach (var entry in tests.Where(entry => !names.Contains(entry!["name"]!.GetValue<string>(), StringComparer.Ordinal)).ToList())
        {
            tests.Remove(entry);
        }

        return document.ToJsonString();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// ctest lists the capture's <c>doc</c> entry alone, given doctest's <c>--no-intro</c>, and its program lists itself as
    /// its capture shows: the program is built of the fixture's project, wherever it is.
    /// </remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
        => _strategy.ListAsync(Tests(Only(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc"), []), cancellationToken);

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(CtestShards));

    /// <summary>A graph test of doctest's, of the suite <paramref name="suite"/> names, or of none the graph names.</summary>
    private static AffectedTest Doctest(string name, bool cases = false, string? suite = null)
        => new($"units.cpp:{name}", name, "tests/units.cpp", 1, 2, ["doctest"]) { Name = name, Cases = cases, Groups = suite is null ? null : [suite] };

    /// <summary>The entries of the capture among <paramref name="names"/>, in their order there.</summary>
    private static IEnumerable<string> Entries(IEnumerable<string> names)
    {
        string[] order = ["doc", "doc_one", "doc_none", "doc_no_run", "plain", "script", "fails", "python", "from_a_directory", "disabled", "will_fail"];

        return names.OrderBy(name => Array.IndexOf(order, name));
    }

    /// <summary>ctest's description of its entries with only the one named <paramref name="name"/> kept, given doctest's <c>--no-intro</c> as well.</summary>
    private static string Only(string described, string name)
    {
        var document = JsonDepth.ParseNode(described)!;
        var tests = document["tests"]!.AsArray();

        foreach (var entry in tests.Where(entry => entry!["name"]!.GetValue<string>() != name).ToList())
        {
            tests.Remove(entry);
        }

        tests.Single()!["command"]!.AsArray().Add("--no-intro");
        return document.ToJsonString();
    }

    /// <summary>
    /// ctest's leg listed for the selection, answering ctest as 4.3.2 did and the entries' doctest program as it listed itself,
    /// its listing written where it is asked to - but where <paramref name="fails"/> says of its command, which fails as a file
    /// that cannot be written does; every other command is no question it was measured to answer.
    /// </summary>
    private SplitTests Tests(string described, List<TestCommand> asked, Func<TestCommand, bool>? fails = null)
        => Shards.Tests(
            _temp.Path,
            Ctest.Program,
            _ => ["--test-dir", "build"],
            new Answers((command, _) =>
            {
                asked.Add(command);

                if (command.Program == Ctest.Program)
                {
                    return command.Arguments is ["--version"]
                        ? new ShardAnswer(0, "ctest version 4.3.2\n\nCMake suite maintained and supported by Kitware (kitware.com/cmake).\n", string.Empty)
                        : new ShardAnswer(0, described, string.Empty);
                }

                Assert.Equal("doc_units.exe", Path.GetFileName(command.Program));

                if (fails?.Invoke(command) == true)
                {
                    throw new IOException("The process cannot access the file because it is being used by another process.");
                }

                File.WriteAllText(command.Arguments.Single(argument => argument.StartsWith("--out=", StringComparison.Ordinal))["--out=".Length..], ShardFixtures.Text("ctest", "doc-list.xml"));

                return new ShardAnswer(0, string.Empty, string.Empty);
            })) with { ForSelection = true };
}
