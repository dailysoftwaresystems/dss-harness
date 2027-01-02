using System.Globalization;
using DssHarness.Core.Platform;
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
    /// <summary>
    /// Nothing it defines tells a failure of its run by its red tests alone from one beside them, so each is left untold,
    /// naming why, whatever the run ended with.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task ItsFailure_IsNeverToldItsRedTestsAlone_NamingWhy(int exitCode)
    {
        const string Untold = "a doctest program ends 1 where a test failed, as any program does at whatever else fails it - a main of its own, which may run more than its tests, what runs as it exits, a sanitizer's report - and its report says nothing of those, so neither tells a run that failed by its red tests alone from one that failed beside them too";
        ITestShardStrategy strategy = new DoctestShards();

        Assert.Equal((null, Untold, Untold), (strategy.Tells, strategy.Untold, await strategy.BeyondAsync(Shards.Ended(exitCode), TestContext.Current.CancellationToken)));
    }

    /// <summary>Given <c>--duration=true</c>, its report says what each case that ran took, both runs of one of two subcases together: of a case of 2.5.3 that slept a quarter of a second each time.</summary>
    [Fact]
    public void ItsReport_SaysWhatEachCaseTook()
    {
        var reported = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ShardFixtures.Text("doctest", "timed-report.xml"))), reported.Add));
        Assert.Equal([("slow", 0.524303, true, false), ("red", 0.000937, true, true), ("left", null, false, false)], reported.Where(test => !test.Loaded || test.Name == "left").Select(test => (test.Name, test.Seconds, test.Ran, test.Red)));
    }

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

    /// <summary>
    /// doctest is known by the options only its programs take - any with its prefix, its test-case filter and a filter of its
    /// own words with its <c>=</c>, a flag only it has by its long name - and never by a name another program may take - a
    /// suite or a file to choose, a script's own <c>--test-suite=</c>, a flag of a common word - nor in a command another
    /// runner is known by from how it starts.
    /// </summary>
    [Theory]
    [InlineData("units|--test-case=in*", true)]
    [InlineData("units|--no-path-filenames=true", true)]
    [InlineData("units|--no-skip=true", false)]
    [InlineData("units|--dt-list-test-cases", true)]
    [InlineData("units|-tc=in*", true)]
    [InlineData("units|-tce=slow", true)]
    [InlineData("units|--subcase=once", true)]
    [InlineData("units|--no-intro", true)]
    [InlineData("units|-ts=math", false)]
    [InlineData("units|--test-suite=unit", false)]
    [InlineData("python|run_tests.py|--test-suite=unit", false)]
    [InlineData("units|--source-file=a.cpp", false)]
    [InlineData("units|--no-skip", false)]
    [InlineData("units|--no-version", false)]
    [InlineData("units|--no-run", false)]
    [InlineData("units|--no-colors|data.txt", false)]
    [InlineData("units|--order-by=name", false)]
    [InlineData("units|-rs=7", false)]
    [InlineData("units|--random", false)]
    [InlineData("units|--help|--out=x.xml", false)]
    [InlineData("units", false)]
    [InlineData("ctest|--test-case=in*", false)]
    [InlineData("pytest|--test-case=in*", false)]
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
    /// command's own filter taken out - of several doctest reads the last alone - and its XML report below the shard's results,
    /// which says what each test case took.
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
            $"units --no-colors --test-case=adds,with a\\, comma and \\\\ backslash,with : colons and / slashes --duration=true --reporters=xml --out={run.Report}",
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
    [InlineData("units|--quiet", "its args give 'quiet', with which it writes nothing, the report each shard is read by among it")]
    [InlineData("units|-q", "its args give 'quiet', with which it writes nothing, the report each shard is read by among it")]
    [InlineData("units|-cs|-fc|--test-case=in*", null)]
    public void What_doctest_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>
    /// A listing writes none of a shard's reports: where the command's <c>--out</c> writes refuses its shards and never its
    /// listing; what has doctest run a range, count instead of running or end always well refuses both. A listing of its
    /// program starts it with its reporters and its <c>--out</c>, in any of their spellings, taken off.
    /// </summary>
    [Theory]
    [InlineData("units|--out=r.xml", null)]
    [InlineData("units|--reporters=junit|-o=r.xml", null)]
    [InlineData("units|--first=3", "its args give 'first', with which it runs a range of its tests by their numbers, which are each shard's own")]
    [InlineData("units|-c", "its args give 'count', with which it counts its tests and runs none")]
    public void Where_its_report_is_written_refuses_no_listing(string command, string? problem)
    {
        Assert.Equal(problem, _strategy.ListingProblem(Tests(command)));
        Assert.NotNull(_strategy.Problem(Tests(command)));
        Assert.Equal("units --no-intro --test-case=adds", Line(_strategy.Unreported(Tests("units|--reporters=junit|--no-intro|--dt-out=r.xml|-r=console|--test-case=adds"))));

        // As doctest_discover_tests gives each entry its JUnit report: its reporter and its file, each an argument of its own.
        Assert.Equal(
            "units --test-case=with a\\, comma",
            Line(_strategy.Unreported(Tests("units|--test-case=with a\\, comma|--reporters=junit|--out=D:/a/junit/with a, comma.xml"))));
    }

    /// <summary>
    /// How each name is given doctest's filter is read as doctest reads a name and a filter, a byte of UTF-8 at a time with
    /// the case of ASCII letters folded. Names alike so are tied. A name with a wildcard is given by its name where no other
    /// can match it: none other of its length begins as it does before its first wildcard - <c>b?</c>, of two bytes, beside
    /// <c>bcd</c> - or none ends as it does after its last - <c>with * stars? and</c>, beside <c>with a</c>. Every other is
    /// given by its place, and so are the names read alike with it: <c>a??</c>, which matches <c>aé</c> of three bytes;
    /// <c>a*</c>; <c>is empty?</c>, which matches <c>is empty!</c>. Given <c>--case-sensitive</c>, names that differ in case
    /// are none. On a Windows leg a name beyond ASCII is given as the pattern of its bytes, a <c>?</c> for each byte beyond
    /// ASCII - <c>café ✓</c> as <c>caf?? ???</c>, read alike with <c>CAFÉ ✓</c> and tied to it - and by its place where that
    /// pattern can match another name: <c>cafè</c> and <c>cafë</c>, of one length and one start; on any other leg, by its name.
    /// </summary>
    [Fact]
    public void How_a_name_is_given_is_read_as_doctest_reads_its_filter()
    {
        var (placed, tied, patterns) = DoctestShards.Chosen(
            ["adds", "Adds", "a??", "aé", "a*", "b?", "bcd", "is empty?", "Is Empty?", "is empty!", "with * stars? and", "with a"],
            caseSensitive: false,
            windows: false);
        var (sensitive, apart, _) = DoctestShards.Chosen(["adds", "Adds"], caseSensitive: true, windows: false);
        var (beyond, alike, bytes) = DoctestShards.Chosen(["café ✓", "CAFé ✓", "cafè", "cafë", "adds", "Adds"], caseSensitive: false, windows: true);
        var (elsewhere, _, named) = DoctestShards.Chosen(["café ✓", "cafè", "cafë"], caseSensitive: false, windows: false);

        Assert.Equal(["Is Empty?", "a*", "a??", "is empty?"], placed.Order(StringComparer.Ordinal));
        Assert.Equal(["Adds", "adds"], Assert.Single(tied));
        Assert.Empty(patterns);
        Assert.Empty(sensitive);
        Assert.Empty(apart);
        Assert.Equal(["cafè", "cafë"], beyond.Order(StringComparer.Ordinal));
        Assert.Equal(["Adds|adds", "CAFé ✓|café ✓"], alike.Select(names => string.Join('|', names)).Order(StringComparer.Ordinal));
        Assert.Equal(["CAFé ✓=CAF?? ???", "café ✓=CAF?? ???"], bytes.Select(pair => $"{pair.Key}={pair.Value}").Order(StringComparer.Ordinal));
        Assert.Empty(elsewhere);
        Assert.Empty(named);
    }

    /// <summary>A name's bytes beyond ASCII are each a <c>?</c> of its pattern, as many as its UTF-8 gives a character; within ASCII, each character itself.</summary>
    [Theory]
    [InlineData("café ✓", "caf?? ???")]
    [InlineData("ascii * only?", "ascii * only?")]
    [InlineData("emoji 😀 end", "emoji ???? end")]
    public void A_names_pattern_of_its_bytes_holds_a_wildcard_a_byte_beyond_ASCII(string name, string pattern)
        => Assert.Equal(pattern, DoctestShards.BytesOf(name));

    /// <summary>
    /// How a listing's names are given is found in steps linear in its names - a family of wildcard names that begin and end
    /// alike and are of one length among them - for no name is ever matched against another.
    /// </summary>
    [Fact]
    public void How_a_listings_names_are_given_is_found_in_linear_work()
        => LinearWork.Holds(
            size =>
            {
                IReadOnlyList<string> names = [.. Enumerable.Range(0, size).SelectMany(at => new[] { $"case {at}", $"Case {at}", $"does {at} work?", $"t?{at}?" })];

                return () => _ = DoctestShards.Chosen(names, caseSensitive: false, windows: false);
            },
            200,
            "how doctest's names are given");

    /// <summary>
    /// A test whose name no filter chooses alone is given by its place among the tests the listing names, in their order:
    /// each range of a shard's places a run of doctest's <c>--first</c> and <c>--last</c>, with every filter of the command's
    /// own, for the places are numbers among the tests those choose. The tests of a run of consecutive places are dealt as
    /// one, and so are the runs one name's places are in; names read alike given so are tied to nothing else, and the
    /// shard's other tests are given by their names, in a run of their own.
    /// </summary>
    [Fact]
    public async Task A_test_no_filter_chooses_alone_is_given_by_its_place()
    {
        const string Listed = "<doctest binary=\"units\">"
            + "<TestCase name=\"is empty?\" testsuite=\"\" filename=\"units.cpp\" line=\"1\"/>"
            + "<TestCase name=\"a?c\" testsuite=\"\" filename=\"units.cpp\" line=\"2\"/>"
            + "<TestCase name=\"is empty!\" testsuite=\"\" filename=\"units.cpp\" line=\"3\"/>"
            + "<TestCase name=\"abc\" testsuite=\"\" filename=\"units.cpp\" line=\"4\"/>"
            + "<TestCase name=\"a?c\" testsuite=\"other\" filename=\"units.cpp\" line=\"5\"/>"
            + "<TestCase name=\"Is Empty?\" testsuite=\"\" filename=\"units.cpp\" line=\"6\"/>"
            + "</doctest>";
        var tests = Tests("units|--test-case=*|--no-colors", Writing([], Listed));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var runs = _strategy.Give(tests, listing, listing.Units, Shards.Next(tests));

        Assert.Equal(["is empty?", "a?c", "is empty!", "abc", "Is Empty?"], listing.Units.Select(unit => unit.Name));
        Assert.Equal(["\n0", "\n0", null, null, "\n0"], listing.Units.Select(unit => unit.Together));
        Assert.Equal(
            [
                $"units --no-colors --test-case=is empty!,abc --duration=true --reporters=xml --out={runs[0].Report}",
                $"units --test-case=* --no-colors --first=1 --last=2 --duration=true --reporters=xml --out={runs[1].Report}",
                $"units --test-case=* --no-colors --first=5 --last=6 --duration=true --reporters=xml --out={runs[2].Report}",
            ],
            runs.Select(run => Line(run.Command)));
        Assert.Equal([.. runs.Select(run => Path.Combine(run.Results, DoctestShards.ReportName))], runs.Select(run => run.Report));
    }

    /// <summary>
    /// On a Windows leg, where a program reads its command line in the system's code page, a name beyond ASCII is given as the
    /// pattern of its bytes, a <c>?</c> for each byte beyond ASCII, and by its place where that pattern could match another
    /// name; on any other, by its name.
    /// </summary>
    [Fact]
    public async Task On_a_Windows_leg_a_name_beyond_ASCII_is_given_as_the_pattern_of_its_bytes()
    {
        const string Listed = "<doctest binary=\"units\">"
            + "<TestCase name=\"cafè\" testsuite=\"\" filename=\"units.cpp\" line=\"1\"/>"
            + "<TestCase name=\"cafë\" testsuite=\"\" filename=\"units.cpp\" line=\"2\"/>"
            + "</doctest>";
        var linux = Tests("units", Writing([], ShardFixtures.Text("doctest", "list.xml")));
        var windows = linux with { Platform = PlatformNames.Windows };
        var alike = Tests("units", Writing([], Listed)) with { Platform = PlatformNames.Windows };
        var cancel = TestContext.Current.CancellationToken;

        Assert.Equal(["units --test-case=fails,caf?? ??? --duration=true --reporters=xml --out={report}"], Given(windows, await _strategy.ListAsync(windows, cancel), "fails", "café ✓"));
        Assert.Equal(["units --test-case=fails,café ✓ --duration=true --reporters=xml --out={report}"], Given(linux, await _strategy.ListAsync(linux, cancel), "fails", "café ✓"));
        Assert.Equal(["units --first=1 --last=2 --duration=true --reporters=xml --out={report}"], Given(alike, await _strategy.ListAsync(alike, cancel), "cafè", "cafë"));

        IEnumerable<string> Given(SplitTests tests, TestListing listing, params string[] names)
            => _strategy.Give(tests, listing, [.. listing.Units.Where(unit => names.Contains(unit.Name, StringComparer.Ordinal))], Shards.Next(tests))
                .Select(run => Line(run.Command).Replace(run.Report!, "{report}", StringComparison.Ordinal));
    }

    /// <summary>
    /// The tests of each run of consecutive places are dealt to one shard, however many shards there are, so each run is one
    /// process of the shard that holds it, never a process a test: three runs of ten, dealt to four shards, are three runs.
    /// </summary>
    [Fact]
    public async Task Each_run_of_consecutive_places_is_one_process_of_one_shard()
    {
        var listed = new System.Text.StringBuilder("<doctest binary=\"units\">");
        var line = 0;

        for (var run = 0; run < 3; run++)
        {
            listed.Append(CultureInfo.InvariantCulture, $"<TestCase name=\"plain {run}\" testsuite=\"\" filename=\"units.cpp\" line=\"{++line}\"/>");

            for (var at = 0; at < 10; at++)
            {
                listed.Append(CultureInfo.InvariantCulture, $"<TestCase name=\"r{run}?{at}\" testsuite=\"\" filename=\"units.cpp\" line=\"{++line}\"/>");
            }
        }

        var tests = Tests("units", Writing([], listed.Append("</doctest>").ToString()));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var next = Shards.Next(tests);
        var ranges = ShardDealer.Deal(listing.Units, 4)
            .SelectMany(shard => _strategy.Give(tests, listing, shard, next))
            .Select(run => run.Command.Arguments.Where(argument => argument.StartsWith("--first=", StringComparison.Ordinal) || argument.StartsWith("--last=", StringComparison.Ordinal)))
            .Where(range => range.Any())
            .Select(range => string.Join(' ', range))
            .Order(StringComparer.Ordinal);

        Assert.Equal(["--first=13 --last=22", "--first=2 --last=11", "--first=24 --last=33"], ranges);
    }

    /// <summary>How a listing's placed tests are dealt is found in steps linear in its places, however many runs a name's places are in.</summary>
    [Fact]
    public void How_placed_tests_are_dealt_is_found_in_linear_work()
        => LinearWork.Holds(
            size =>
            {
                IReadOnlyList<(string Name, string Suite)> cases = [.. Enumerable.Range(0, size).SelectMany(at => new[] { ($"a?{at % 7}", "s"), ($"plain {at}", "s") })];
                IReadOnlySet<string> placed = cases.Select(test => test.Name).Where(name => name.Contains('?', StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);

                return () => _ = DoctestShards.PlacedRuns(cases, placed).ToList();
            },
            200,
            "how doctest's placed tests are dealt");

    /// <summary>
    /// A ctest entry's own test-case filter is taken off its program, its other filters kept, and read of the program's
    /// listing as doctest reads a filter: its patterns apart at each comma no backslash escapes, each matched as doctest
    /// matches one, a wildcard too; a filter given no value is none, and chooses every name.
    /// </summary>
    [Theory]
    [InlineData("units|--test-case=adds", "Adds|adds")]
    [InlineData("units|--test-case=fails|-tc=with a\\, comma and \\\\ backslash,fails", "fails|with a, comma and \\ backslash")]
    [InlineData("units|--test-case=with * stars? and", "with * stars? and")]
    [InlineData("units|--test-case=gone", "")]
    [InlineData("units|--test-case=in*", "in a begun suite|in a decorated suite|in a suite")]
    [InlineData("units|--test-case=", null)]
    public void An_entrys_own_filter_is_read_of_its_programs_listing(string command, string? chosen)
    {
        IReadsItsFilter reads = _strategy;
        var tests = Tests($"{command}|--test-suite=*");
        var program = tests with { Command = reads.Unfiltered(tests)! };
        var choose = reads.Chooser(program, new TestListing([.. Names.Select(name => new TestUnit(name, []))]));

        Assert.Equal("units --test-suite=*", Line(program.Command));
        Assert.Equal(chosen?.Split('|', StringSplitOptions.RemoveEmptyEntries) ?? [.. Names.Distinct().Order(StringComparer.Ordinal)], choose(tests)!.Order(StringComparer.Ordinal));
        Assert.Equal("units --no-skip", Line(reads.Unfiltered(Tests("units|--no-skip"))!));
    }

    /// <summary>
    /// Each filter is read as doctest reads it, which its help says of every filter - comma separated strings, wildcards,
    /// any of them matching - and its source of how: <c>wildcmp</c> by the bytes of a name's UTF-8, a <c>?</c> one byte,
    /// the case of ASCII letters folded unless <c>--case-sensitive</c> or <c>--cs</c> says yes as doctest reads a yes or is
    /// given as a flag; of one spelling of the option the last given a value, its unprefixed spelling before its <c>dt-</c>
    /// one, and its long and short spellings together; an empty pattern none.
    /// </summary>
    [Theory]
    [InlineData("--test-case=*SIZES*", "sizes<double>|sizes<int>")]
    [InlineData("--test-case=*SIZES*|--case-sensitive", "")]
    [InlineData("--test-case=*SIZES*|-cs=No", "sizes<double>|sizes<int>")]
    [InlineData("--test-case=*SIZES*|--dt-cs=ON", "")]
    [InlineData("--test-case=*SIZES*|--case-sensitive|-cs=No", "sizes<double>|sizes<int>")]
    [InlineData("--test-case=*SIZES*|--cs=maybe", "sizes<double>|sizes<int>")]
    [InlineData("--test-case=sizes<int>,shapes<*>", "shapes<char>|shapes<float>|shapes<long>|shapes<short>|sizes<int>")]
    [InlineData("--test-case=s?zes<int>", "sizes<int>")]
    [InlineData("--test-case=café ?", "")]
    [InlineData("--test-case=café ???", "café ✓")]
    [InlineData("--test-case=*s", "  Scenario: a cart empties|Adds|adds|fails|over two lines|with : colons and / slashes")]
    [InlineData("--test-case=a*s*", "Adds|adds")]
    [InlineData("--test-case=adds|--test-case=", "Adds|adds")]
    [InlineData("--dt-test-case=fails|--test-case=adds", "Adds|adds")]
    [InlineData("--dt-test-case=fails", "fails")]
    [InlineData("--tc=fails|--test-case=adds", "Adds|adds|fails")]
    [InlineData("--test-case=,adds,,", "Adds|adds")]
    [InlineData("--test-case=,", null)]
    [InlineData("--test-case=*", null)]
    public void Each_filter_is_read_as_doctest_reads_it(string arguments, string? chosen)
    {
        IReadsItsFilter reads = _strategy;
        var tests = Tests($"units|{arguments}");
        var program = tests with { Command = reads.Unfiltered(tests)! };
        var choose = reads.Chooser(program, new TestListing([.. Names.Select(name => new TestUnit(name, []))]));

        Assert.Equal(chosen?.Split('|', StringSplitOptions.RemoveEmptyEntries) ?? [.. Names.Distinct().Order(StringComparer.Ordinal)], choose(tests)!.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The test-case filters of a program's entries that each name a test, as <c>doctest_discover_tests</c> gives one an entry,
    /// are read in work linear in the entries: a name with no wildcard is looked up, and no entry asks every name.
    /// </summary>
    [Fact]
    public void Entries_filters_of_names_are_read_in_work_linear_in_the_entries()
        => LinearWork.Holds(
            size =>
            {
                IReadsItsFilter reads = _strategy;
                var names = Enumerable.Range(0, size).Select(at => $"t{at:D6}").ToList();
                var entries = names.Select(name => Tests($"units|--test-case={name}")).ToList();
                var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))]);

                return () =>
                {
                    var choose = reads.Chooser(entries[0] with { Command = reads.Unfiltered(entries[0])! }, listing);

                    foreach (var entry in entries)
                    {
                        Assert.Single(choose(entry)!);
                    }
                };
            },
            100,
            "doctest's filters of names");

    /// <summary>On a Windows leg a pattern beyond ASCII is not read here: the program reads its command line in the system's code page.</summary>
    [Fact]
    public void On_a_Windows_leg_a_pattern_beyond_ASCII_is_not_read()
    {
        IReadsItsFilter reads = _strategy;
        var tests = Tests("units|--test-case=café*") with { Platform = PlatformNames.Windows };
        var ascii = Tests("units|--test-case=adds") with { Platform = PlatformNames.Windows };
        var choose = reads.Chooser(tests with { Command = reads.Unfiltered(tests)! }, new TestListing([.. Names.Select(name => new TestUnit(name, []))]));

        Assert.Null(choose(tests));
        Assert.Equal(["Adds", "adds"], choose(ascii)!.Order(StringComparer.Ordinal));
    }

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
