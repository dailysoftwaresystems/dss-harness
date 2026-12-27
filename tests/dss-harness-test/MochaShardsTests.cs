using DssHarness.Core.Codebase;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How mocha's tests are listed, given, held and reported, as 12.0.3 measured them (<c>fixtures/shards/mocha</c>);
/// what its capture holds is read by <see cref="RunnerReportsTests"/>.
/// </summary>
public sealed class MochaShardsTests : IDisposable, IListsItsFixture<MochaShards>
{
    /// <summary>Where the capture says its project stood, as mocha spells a whole path: with <c>\</c>, or with <c>\\</c> inside JSON.</summary>
    private const string Root = @"D:\a\app\app";

    /// <summary>The full titles of mocha's dry run, in their order.</summary>
    private static readonly string[] Titles =
    [
        "cart adds", "cart removes", "cart waits", "cart fails", "cart when empty counts nothing", "cart when empty deeply counts nothing", "order adds",
        @"special (chars) [here] + * ? ^ $ | \ / a.b|c (d) [e] f+ g* h? i$ j^ k\l /m",
        @"special (chars) [here] + * ? ^ $ | \ / adds",
        @"special (chars) [here] + * ? ^ $ | \ / adds more",
        @"special (chars) [here] + * ? ^ $ | \ / café ✓",
        "pending is pending by name", "pending is pending by xit", "pending skips itself", "pending multiplies", "a pending group never runs", "rows holds a|b", "rows holds c & d",
    ];

    private readonly TempDirectory _temp = new();

    private readonly MochaShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>mocha is known by how it is started: itself, by Node, through a package manager - and not when its name is another program's.</summary>
    [Theory]
    [InlineData("mocha|--recursive", true)]
    [InlineData("node|node_modules/mocha/bin/mocha.js|--recursive", true)]
    [InlineData("npx|mocha|--recursive", true)]
    [InlineData("npm|test", false)]
    [InlineData("jest|--recursive", false)]
    public void It_is_known_by_how_it_is_started(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// A listing is a dry run asked as JSON into a file, of the command's own files and options; each test is a unit by its full
    /// title with the file it is in, and the ones the dry run says are pending are marked so.
    /// </summary>
    [Fact]
    public async Task Each_test_mocha_lists_is_a_unit_by_its_full_title_with_its_file()
    {
        var asked = new List<string>();
        var listing = await _strategy.ListAsync(Tests("mocha|--recursive", Writing(asked)) with { Start = Root, Tree = Root }, TestContext.Current.CancellationToken);

        Assert.Equal(Titles, listing.Units.Select(unit => unit.Name));
        Assert.Equal(
            [.. Enumerable.Repeat(@"test/cart.spec.js", 11), .. Enumerable.Repeat(@"test/sub/b.spec.js", 7)],
            listing.Units.Select(unit => unit.Source));
        Assert.Equal(
            ["pending is pending by xit", "a pending group never runs"],
            listing.Units.Where(unit => unit.Tests[0].Off).Select(unit => unit.Name));
        Assert.Equal("mocha --recursive --dry-run --reporter json --reporter-option output={list}", asked.Single());
    }

    /// <summary>
    /// A shard is given its units by an anchored regular expression of their escaped titles, in place of the command's own
    /// reporter options, with the JSON report written below the shard's results.
    /// </summary>
    [Fact]
    public void A_shards_tests_are_given_by_an_anchored_expression_with_a_report_of_their_own()
    {
        var tests = Tests("mocha|--recursive|--reporter=spec|--reporter-option|quiet");
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("cart adds"), Unit("order adds")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, MochaShards.ReportName), run.Report);
        Assert.Equal($"mocha --recursive --grep=^(?:cart\\ adds|order\\ adds)$ --no-posix-exit-codes --reporter json --reporter-option output={run.Report}", Line(run.Command));
    }

    /// <summary>
    /// A title is weighed as its expression is written on a command line, with the escape a shell that reads it again puts
    /// before each character of its own, so no run's expression is longer than one line holds: titles of many blanks are
    /// given in more runs than their bare lengths would say.
    /// </summary>
    [Fact]
    public void A_titles_length_is_weighed_with_a_shells_escapes()
    {
        var tests = Tests("mocha");
        IReadOnlyList<TestUnit> units = [.. Enumerable.Range(0, 2000).Select(at => Unit($"cart adds a b c d e f g h {at}"))];
        var runs = _strategy.Give(tests, new TestListing([]), units, Shards.Next(tests));

        Assert.True(runs.Count > 1);
        Assert.All(runs, run => Assert.InRange(GivenText.LengthOf(run.Command.Arguments.Single(argument => argument.StartsWith("--grep=", StringComparison.Ordinal))), 0, GivenText.Longest));
        Assert.Equal(units.Count, runs.Sum(run => run.Command.Arguments.Single(argument => argument.StartsWith("--grep=", StringComparison.Ordinal)).Split('|').Length));
    }

    /// <summary>
    /// What has mocha choose its tests again, not end, run its files in workers, stop early, run a test again or report instead
    /// of running is refused, as is a report each shard would write over.
    /// </summary>
    [Theory]
    [InlineData("mocha|--grep=adds", "its args give '--grep', with which it chooses its tests again in each shard, and only the last given is read")]
    [InlineData("mocha|-g|adds", "its args give '--grep', with which it chooses its tests again in each shard, and only the last given is read")]
    [InlineData("mocha|--fgrep=adds", "its args give '--fgrep', with which it chooses its tests again in each shard, and only the last given is read")]
    [InlineData("mocha|--invert", "its args give '--invert', with which it chooses its tests again in each shard, and only the last given is read")]
    [InlineData("mocha|--watch", "its args give '--watch', with which it does not end")]
    [InlineData("mocha|--parallel", "its args give '--parallel', with which it runs its files in workers of its own, and a shard's report is one process's")]
    [InlineData("mocha|--bail", "its args give '--bail', with which it stops at its first failure, and a shard would report fewer than it was dealt")]
    [InlineData("mocha|--retries|2", "its args give '--retries', with which it runs a failed test again, and its report would name it more often than it was listed")]
    [InlineData("mocha|--dry-run", "its args give '--dry-run', with which it reports its tests and runs none")]
    [InlineData("mocha|--reporter-option|output=r.json", "its args write a report to 'r.json', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("mocha|--recursive|--reporter=spec|--reporter-option|foo=bar", null)]
    public void What_mocha_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>
    /// A dry run that is no JSON document of tests is refused, naming the listing it wrote and why it is none, and no test is
    /// read as none.
    /// </summary>
    [Fact]
    public async Task A_dry_run_that_is_no_json_of_tests_is_refused()
    {
        var tests = Tests("mocha", new Answers((command, _) =>
        {
            File.WriteAllText(command.Arguments.Last()["output=".Length..], "{\"stats\": {}}");

            return new ShardAnswer(0, string.Empty, string.Empty);
        }));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            $"mocha's listing '{Path.Combine(tests.Results, "mocha-list.json")}' could not be read: it holds no list of tests, each with its full title. No test was run.",
            refused.Message);
    }

    /// <summary>
    /// Which listed test is pending is read as its report is read (<see cref="ResultFiles.MochaNotRun"/>): by its file and its
    /// full title, so of two tests of one full title in two files the one of the file the pending list names is the one not run.
    /// </summary>
    [Fact]
    public async Task A_pending_test_is_told_by_its_file_and_its_full_title()
    {
        const string Listed = "{\"stats\": {}, \"tests\": ["
            + "{\"title\": \"adds\", \"fullTitle\": \"cart adds\", \"file\": \"D:\\\\a\\\\app\\\\app\\\\test\\\\a.spec.js\"}, "
            + "{\"title\": \"adds\", \"fullTitle\": \"cart adds\", \"file\": \"D:\\\\a\\\\app\\\\app\\\\test\\\\b.spec.js\"}], "
            + "\"pending\": [{\"title\": \"adds\", \"fullTitle\": \"cart adds\", \"file\": \"D:\\\\a\\\\app\\\\app\\\\test\\\\b.spec.js\"}]}";
        var tests = Tests("mocha|--recursive", new Answers((command, _) =>
        {
            File.WriteAllText(command.Arguments.Last()["output=".Length..], Listed);

            return new ShardAnswer(0, string.Empty, string.Empty);
        })) with { Start = Root, Tree = Root };

        var unit = Assert.Single((await _strategy.ListAsync(tests, TestContext.Current.CancellationToken)).Units);

        Assert.Equal([false, true], unit.Tests.Select(test => test.Off));
        Assert.Equal(["test/a.spec.js", "test/b.spec.js"], unit.Sources);
    }

    /// <summary>A test was listed by its full title.</summary>
    [Fact]
    public void A_test_was_listed_by_its_full_title()
        => Assert.Equal(["cart adds"], _strategy.ListedAs(new ReportedTest("cart adds", null, 0.001) { Source = @"test/cart.spec.js" }));

    /// <summary>
    /// A graph test is held by the unit of its full title in its file; where code makes a title, by every unit of its file, for
    /// the listing names each test's file. A title of another file holds none.
    /// </summary>
    [Fact]
    public async Task A_graph_test_is_held_by_its_full_title_or_by_its_file()
    {
        var listing = await ((IListsItsFixture)this).ListedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["cart adds"], Named(_strategy.Holding(listing, "test/cart.spec.js", ["cart"], "adds")));
        Assert.Equal(Titles[..11], Named(_strategy.Holding(listing, "test/cart.spec.js", ["cart", null], "adds")));
        Assert.Equal(Titles[..11], Named(_strategy.Holding(listing, "test/cart.spec.js", ["cart"], null)));
        Assert.Empty(_strategy.Holding(listing, "test/sub/b.spec.js", ["cart"], "adds"));
        Assert.Empty(_strategy.Holding(listing, "test/nothing.spec.js", ["cart"], "adds"));
    }

    /// <summary>
    /// A graph test a helper of another file makes runs in the files of the code that calls the helper: it is held by those
    /// files' units, never by the helper's own file's, which holds none.
    /// </summary>
    [Fact]
    public async Task A_test_a_helper_makes_is_held_by_the_files_that_run_it()
    {
        var listing = await ((IListsItsFixture)this).ListedAsync(TestContext.Current.CancellationToken);
        var made = new AffectedTest("javascript:test/shared.js.adds", "adds", "test/shared.js", 2, 2, [CodeTestFrameworks.Mocha]) { Groups = ["cart"], Name = "adds", Files = ["test/cart.spec.js"] };

        Assert.Equal(["cart adds"], Named(_strategy.Holding(listing, made)));
        Assert.Empty(_strategy.Holding(listing, made with { Files = [] }));
    }

    /// <inheritdoc/>
    /// <remarks>The dry run lists the fixture as its capture shows, where the capture says its project stood.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
        => _strategy.ListAsync(Tests("mocha|--recursive", Writing([])) with { Start = Root, Tree = Root }, cancellationToken);

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(MochaShards));

    private static TestUnit Unit(string title) => new(title, [new ListedTest(title, title)]) { Given = title };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>
    /// A dry run whose JSON names a test by a string that is no Unicode text - half of a surrogate pair escaped alone, as
    /// JavaScript writes a lone one - is no listing, refused as any listing that is no JSON is, naming the listing and why in
    /// the words of the one owner of JSON's reading, and nothing is thrown.
    /// </summary>
    [Fact]
    public async Task A_listing_that_names_a_test_by_no_unicode_text_is_refused()
    {
        var answers = new Answers((command, _) =>
        {
            File.WriteAllText(command.Arguments.Last()["output=".Length..], ShardFixtures.Text("mocha", "list.json").Replace("\"title\": \"adds\"", "\"title\": \"adds \\ud800\"", StringComparison.Ordinal));

            return new ShardAnswer(0, string.Empty, string.Empty);
        });

        var tests = Tests("mocha|--recursive", answers) with { Start = Root, Tree = Root };
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(
            $"mocha's listing '{Path.Combine(tests.Results, "mocha-list.json")}' could not be read: it is no JSON: {JsonDepth.NoUnicode}. No test was run.",
            refused.Message);
    }

    /// <summary>Says what mocha says of its dry run: writes the capture where it is asked to, exits 0, and keeps the command's line with the listing's path taken out.</summary>
    private Answers Writing(List<string> asked)
        => new((command, _) =>
        {
            var list = command.Arguments.Last()["output=".Length..];

            asked.Add(Line(command).Replace(list, "{list}", StringComparison.Ordinal));
            File.WriteAllText(list, ShardFixtures.Text("mocha", "list.json"));

            return new ShardAnswer(0, string.Empty, string.Empty);
        });

    /// <summary>
    /// A failed run's failure is its red tests' alone where mocha ended with as many failures as its JSON report counts, each
    /// test it was dealt was reported, nothing on stderr says an error nothing caught, and it says it is a release whose code
    /// was read; anything else leaves it untold, naming what, and asks it nothing.
    /// </summary>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="command">What started it.</param>
    /// <param name="counted">How many failures its report counts.</param>
    /// <param name="errors">What it wrote to stderr.</param>
    /// <param name="version">What it answers asked its version; none where it is not asked.</param>
    /// <param name="beyond">Why it may have failed beyond its red tests; none where it did not.</param>
    [Theory]
    [InlineData(2, "mocha", 2, "a test's own word", "12.0.3", null)]
    [InlineData(2, "npx|mocha", 2, "", "11.7.5", "it is mocha 11.7.5, a version whose rules are not read here: those of its final releases of 12.0 are")]
    [InlineData(2, "mocha", 2, "", "", "mocha did not say its version, asked: it exited 0 and said nothing")]
    [InlineData(3, "mocha", 2, "", null, "mocha ended 3, and it ends with how many failures it counted, 255 at most, where its report counts 2")]
    [InlineData(255, "mocha", 255, "", null, "mocha ended 255, and it ends with how many failures it counted, 255 at most, where its report counts 255")]
    [InlineData(1, "mocha|--posix-exit-codes", 1, "", null, "it was given --posix-exit-codes, with which mocha ends 1 however many failed")]
    [InlineData(2, "mocha", 2, "Error: late\n    at x.js:1\n\nNode.js v26.15.1", null, "it wrote to stderr what Node.js ends its word of an error nothing caught with, which mocha's exit code does not say")]
    public async Task ARunsFailure_IsItsRedTestsAlone_WhereItEndedWithAsManyAsItReports(int exitCode, string command, int counted, string errors, string? version, string? beyond)
    {
        var asked = new List<string>();
        var tests = Tests(command, new Answers((question, _) =>
        {
            asked.Add(string.Join(' ', [question.Program, .. question.Arguments]));

            return new ShardAnswer(0, $"{version}\n", string.Empty);
        }));
        var report = _temp.WriteFile("red.json", ShardFixtures.Text("mocha", "whole.json").Replace("\"failures\": 2,", $"\"failures\": {counted},", StringComparison.Ordinal));
        var ended = Shards.Ended(exitCode, "printed", tests, errors) with { Reported = true, Report = report };

        Assert.Equal(beyond, await new MochaShards().BeyondAsync(ended, TestContext.Current.CancellationToken));
        Assert.Equal(version is null ? [] : [$"{command.Replace('|', ' ')} --version"], asked);
    }

    /// <summary>
    /// A shard's mocha is told to end with how many failed, whatever a configuration file asks: with one red test and a
    /// global teardown that threw it would end 1 beside a report that counts 1, where that file asks for it and mocha starts
    /// itself again for an option of Node.js's (seen of 12.0.3). What the command itself says of it stands, said once.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="given">What each shard's says of it.</param>
    [Theory]
    [InlineData("mocha|--expose-gc", "--no-posix-exit-codes")]
    [InlineData("mocha|--no-posix-exit-codes", "--no-posix-exit-codes")]
    [InlineData("mocha|--posix-exit-codes", "--posix-exit-codes")]
    public void AShard_IsToldToEndWithHowManyFailed_WhereItsCommandSaysNothingOfIt(string command, string given)
    {
        var tests = Tests(command);
        var run = Assert.Single(new MochaShards().Give(tests, new TestListing([Unit("cart adds")]), [Unit("cart adds")], Shards.Next(tests)));

        Assert.Equal([given], run.Command.Arguments.Where(argument => argument.Contains("posix", StringComparison.Ordinal)));
    }

    /// <summary>How help says mocha tells it, whole.</summary>
    [Fact]
    public void Mocha_says_what_tells_that_its_red_tests_alone_failed_it()
        => Assert.Equal(
            "its exit code, how many failures it counted, where that is as many as its JSON report counts and under 255, the most it says, --posix-exit-codes is not given, with which it ends 1 "
                + "however many failed, and which a shard's --no-posix-exit-codes takes back where a configuration file asks for it, it says it is a final release of 12.0, asked with --version, its report holds an outcome of each test it was dealt, and what it wrote to stderr, kept apart "
                + "from its stdout, holds no line of Node.js's version alone, with which Node.js ends its word of an error nothing caught",
            new MochaShards().Tells);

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
