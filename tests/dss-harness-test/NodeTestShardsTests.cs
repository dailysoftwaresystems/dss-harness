using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How the tests of Node's own runner are found by name, given and held, as 22.12.0 measured them (<c>fixtures/shards/node</c>):
/// its default patterns, and the events a reporter is told (<see cref="ShardReporterTests"/>).
/// </summary>
public sealed class NodeTestShardsTests : IDisposable, IListsItsFixture<NodeTestShards>
{
    private readonly TempDirectory _temp = new();

    private readonly NodeTestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Node's runner is known by <c>node</c> given <c>--test</c> before any file, with Node's own options before it, and by
    /// nothing else: a <c>--test</c> after a script is the script's own. <c>node</c> is known by its name as a program's is
    /// read, Windows' trailing dots gone.
    /// </summary>
    [Theory]
    [InlineData("node|script.js|--test", false)]
    [InlineData("node|--test", true)]
    [InlineData("node.exe.|--test", true)]
    [InlineData("node|--no-warnings|--test|test/a.test.mjs", true)]
    [InlineData("node|--import|./setup.mjs|--test", true)]
    [InlineData("node|script.js", false)]
    [InlineData("node", false)]
    [InlineData("node|--test-only|x", false)]
    [InlineData("node|--env-file=.env|app.js", false)]
    public void It_is_known_by_node_given_test(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// Where its command names no file, the files are found as Node 22.12.0 finds them (<c>**/{test,test/**/*,test-*,*[._-]test}.{js,mjs,cjs}</c>):
    /// a <c>.js</c>, <c>.cjs</c> or <c>.mjs</c> file named <c>test</c>, <c>test-</c> and more, or more and <c>.test</c>,
    /// <c>_test</c> or <c>-test</c>, anywhere, and every one at any depth below a directory named <c>test</c> - a plain helper
    /// two levels below it, and below one that is itself deep in the tree - never below <c>node_modules</c>, nor a file or a
    /// directory whose name begins with a dot, which Node's walk passes over; a name that merely holds <c>test</c>, a directory
    /// of another name, and a file of another language - TypeScript's, where Node strips no types - are none. On a Linux leg
    /// the names are as written. Each is a unit named from where the tests start.
    /// </summary>
    [Fact]
    public async Task The_files_node_would_take_by_their_names_are_the_units()
    {
        foreach (var file in (string[])[
                     "test/a.test.mjs", "test/sub/b_test.js", "test/c-test.js", "test/helper.js", "test/d_spec.js", "src/x.test.js", "src/keep.js",
                     "src/test.js", "src/test-util.mjs", "src/my_test.cjs", "src/contest.js", "src/x.test.ts", "lib/testing/x.js", "test.ts",
                     "node_modules/dep/x.test.js", "node_modules/test/x.js", "docs/test-styles.css", "test/sub/plain.js", "pkg/test/unit/x.mjs",
                     ".config/test/x.js", ".storybook/test-runner.js", "test/.hidden/a.test.js", "src/.x.test.js", "test/.eslintrc.js",
                     "src/Cart.Test.js",
                 ])
        {
            _temp.WriteFile(file, string.Empty);
        }

        var listing = await _strategy.ListAsync(Tests("node|--test"), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "pkg/test/unit/x.mjs", "src/my_test.cjs", "src/test-util.mjs", "src/test.js", "src/x.test.js", "test/a.test.mjs", "test/c-test.js",
                "test/d_spec.js", "test/helper.js", "test/sub/b_test.js", "test/sub/plain.js",
            ],
            listing.Units.Select(unit => unit.Name));
        Assert.All(listing.Units, unit => Assert.Equal((unit.Name, unit.Name), (unit.Source, unit.Given)));
    }

    /// <summary>
    /// On a Windows or a macOS leg Node matches a name with a wildcard in its pattern whatever the case of its ASCII letters -
    /// <c>test-*</c>, <c>*[._-]test</c> and the ending below a directory named <c>test</c> - and <c>test.js</c> and the directory
    /// <c>test</c> as they are written, for they hold none; on a Linux leg every name as written.
    /// </summary>
    [Theory]
    [InlineData(PlatformNames.Windows, "src/Cart.Test.js|src/Test-utils.mjs|src/b_TEST.cjs|test/helpers/Setup.JS")]
    [InlineData(PlatformNames.MacOs, "src/Cart.Test.js|src/Test-utils.mjs|src/b_TEST.cjs|test/helpers/Setup.JS")]
    [InlineData(PlatformNames.Linux, "")]
    public async Task The_names_with_a_wildcard_are_matched_as_nodes_system_matches_them(string platform, string expected)
    {
        foreach (var file in (string[])["src/Cart.Test.js", "src/Test-utils.mjs", "src/b_TEST.cjs", "test/helpers/Setup.JS", "src/Test.js", "lib/Test/x.js", "src/test.JS"])
        {
            _temp.WriteFile(file, string.Empty);
        }

        var listing = await _strategy.ListAsync(Tests("node|--test") with { Platform = platform }, TestContext.Current.CancellationToken);

        Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries), listing.Units.Select(unit => unit.Name));
    }

    /// <summary>
    /// Each shard prints with the reporter the whole run of the Node that runs prints with where its output is no terminal,
    /// which that Node's version says: <c>tap</c> below 23.0.0, <c>spec</c> from it - the version asked once, as the files are found.
    /// </summary>
    [Theory]
    [InlineData("v22.12.0", "tap")]
    [InlineData("v22.18.0", "tap")]
    [InlineData("v23.0.0", "spec")]
    [InlineData("v24.1.0", "spec")]
    public async Task A_shard_prints_with_the_reporter_its_whole_run_prints_with(string version, string reporter)
    {
        _temp.WriteFile("test/a.test.mjs", string.Empty);

        var answers = new Answers((_, _) => new ShardAnswer(0, $"{version}\n", string.Empty));
        var tests = Tests("node|--test", answers);
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var run = Assert.Single(_strategy.Give(tests, listing, listing.Units, Shards.Next(tests)));

        Assert.Equal([reporter, version[1..]], listing.About);
        Assert.Equal(["node --version"], answers.Asked.Select(Line));
        Assert.Equal(
            ["--test", $"--test-reporter={reporter}", "--test-reporter-destination=stdout"],
            run.Command.Arguments.Take(3));
    }

    /// <summary>
    /// Where Node strips TypeScript's types its runner takes a <c>.ts</c>, <c>.mts</c> and <c>.cts</c> file of a test's name
    /// too. The last flag that says so says, those of <c>NODE_OPTIONS</c> - its words as Node reads them, apart at a blank
    /// outside quotes - before the command's; where none does, the version of the Node that runs, asked of it: from 22.18.0
    /// of 22, and from 23.6.0 on, it strips them of itself.
    /// </summary>
    [Theory]
    [InlineData("node|--test", null, "v22.12.0", false)]
    [InlineData("node|--test", null, "v22.17.1", false)]
    [InlineData("node|--test", null, "v22.18.0", true)]
    [InlineData("node|--test", null, "v23.5.0", false)]
    [InlineData("node|--test", null, "v23.6.0", true)]
    [InlineData("node|--test", null, "v24.1.0", true)]
    [InlineData("node|--experimental-strip-types|--test", null, "v22.12.0", true)]
    [InlineData("node|--experimental-transform-types|--test", null, "v22.12.0", true)]
    [InlineData("node|--no-experimental-strip-types|--test", null, "v24.1.0", false)]
    [InlineData("node|--experimental-strip-types|--no-experimental-strip-types|--test", null, "v24.1.0", false)]
    [InlineData("node|--test", "--max-old-space-size=4096 --experimental-strip-types", "v22.12.0", true)]
    [InlineData("node|--test", "\"--no-experimental-strip-types\"", "v24.1.0", false)]
    [InlineData("node|--experimental-strip-types|--test", "--no-experimental-strip-types", "v22.12.0", true)]
    [InlineData("node|--test", "--title=\"--experimental-strip-types x\"", "v22.12.0", false)]
    public async Task TypeScripts_files_are_tests_where_the_node_that_runs_strips_types(string command, string? options, string version, bool typed)
    {
        foreach (var file in (string[])["test/a.test.mjs", "src/x.test.ts", "src/y.test.mts", "src/z.test.cts", "src/types.ts", "test/helper.ts"])
        {
            _temp.WriteFile(file, string.Empty);
        }

        var answers = new Answers((_, _) => new ShardAnswer(0, $"{version}\n", string.Empty));
        var tests = Tests(command, answers) with { Variable = name => name == "NODE_OPTIONS" ? options : null };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(
            typed ? (string[])["src/x.test.ts", "src/y.test.mts", "src/z.test.cts", "test/a.test.mjs", "test/helper.ts"] : ["test/a.test.mjs"],
            listing.Units.Select(unit => unit.Name));
        Assert.Equal(["node --version"], answers.Asked.Select(Line));
    }

    /// <summary>A Node that does not say its version, which decides its whole run's reporter and which files are tests, is refused, and no test is run.</summary>
    [Fact]
    public async Task A_node_that_does_not_say_its_version_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("node|--test", new Answers((_, _) => new ShardAnswer(9, string.Empty, "node: bad option: --version"))), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            "node did not say which version it is - it exited 9: node: bad option: --version - which says the reporter its whole run prints with, "
                + "whether it reads each file it is given as a pattern, and whether it takes TypeScript's files as tests. No test was run.",
            refused.Message);
    }

    /// <summary>
    /// From Node 21.0.0, which reads each file it is given as a pattern of its glob, a shard's file is given with each
    /// character that pattern reads as more than itself - a wildcard, a class's start, an extglob's '(' - as the class of it
    /// alone, so Node takes that file and no other; below 21.0.0 it is given as it is. The version is the one the Node that
    /// listed the files said, on the leg's own machine, kept with the listing.
    /// </summary>
    [Theory]
    [InlineData("v22.12.0", "test/a[[]1].test.js")]
    [InlineData("v21.0.0", "test/a[[]1].test.js")]
    [InlineData("v20.18.0", "test/a[1].test.js")]
    public async Task A_shards_file_is_given_as_a_pattern_that_names_it_alone_where_node_reads_one(string version, string given)
    {
        _temp.WriteFile("test/a[1].test.js", string.Empty);

        var tests = Tests("node|--test", new Answers((_, _) => new ShardAnswer(0, $"{version}\n", string.Empty)));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var run = Assert.Single(_strategy.Give(tests, listing, listing.Units, Shards.Next(tests)));

        Assert.Equal(["test/a[1].test.js"], listing.Units.Select(unit => unit.Name));
        Assert.Equal(version[1..], listing.About[1]);
        Assert.Equal(given, run.Command.Arguments[^1]);
    }

    /// <summary>
    /// Each of '*', '?', '[' and '(' is given as the class of it alone, from Node 21.0.0 and never below it; a ']' outside a
    /// class and a '!' that begins a path are themselves to Node's glob, which says nonegate.
    /// </summary>
    [Theory]
    [InlineData("test/a*b?.test.js", "21.0.0", "test/a[*]b[?].test.js")]
    [InlineData("test/@(x).test.js", "22.12.0", "test/@[(]x).test.js")]
    [InlineData("!a].test.js", "22.12.0", "!a].test.js")]
    [InlineData("test/a*b?.test.js", "20.18.0", "test/a*b?.test.js")]
    public void Each_character_a_glob_reads_as_more_than_itself_is_its_own_class(string path, string version, string given)
        => Assert.Equal(given, NodeTestShards.GivenAs(path, Version.Parse(version)));

    /// <summary>
    /// From Node 21.0.0 a file no pattern of its glob names alone - one whose braces it would expand before anything else is
    /// read, or that holds a '\', which it reads as '/' - is refused as the files are listed, naming it and why, and no test
    /// is run; below 21.0.0, and a '}' before any '{', are no reason.
    /// </summary>
    [Fact]
    public async Task A_file_no_pattern_names_alone_is_refused_where_node_reads_one()
    {
        _temp.WriteFile("test/{a,b}.test.js", string.Empty);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("node|--test", new Answers((_, _) => new ShardAnswer(0, "v22.12.0\n", string.Empty))), TestContext.Current.CancellationToken));
        var older = await _strategy.ListAsync(Tests("node|--test", new Answers((_, _) => new ShardAnswer(0, "v20.18.0\n", string.Empty))), TestContext.Current.CancellationToken);

        Assert.Equal(
            (HarnessExit.CommandFailed, "node --test would be given 'test/{a,b}.test.js', and Node 22.12.0 reads each file it is given as a pattern, whose braces it "
                + "expands before it reads anything else, which no class or escape keeps them from: no argument names that file alone. No test was run."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(["test/{a,b}.test.js"], older.Units.Select(unit => unit.Name));
        Assert.Equal("which reads each '\\' in it as '/' between names", NodeTestShards.UnnamedBecause("test/a\\b.test.js", new Version(21, 0, 0)));
        Assert.Null(NodeTestShards.UnnamedBecause("test/}a{.test.js", new Version(22, 12, 0)));
    }

    /// <summary>The files the command names are the units, as they are given; one that is no file is refused, and a pattern is refused before anything is built.</summary>
    [Fact]
    public async Task The_files_the_command_names_are_the_units_as_they_are_given()
    {
        _temp.WriteFile("test/a.test.mjs", string.Empty);
        _temp.WriteFile("test/helper.js", string.Empty);

        var listing = await _strategy.ListAsync(Tests("node|--test|test/helper.js|test/a.test.mjs"), TestContext.Current.CancellationToken);

        Assert.Equal(["test/helper.js", "test/a.test.mjs"], listing.Units.Select(unit => unit.Name));
        Assert.Equal(
            "node --test is told to test 'test/nothing.test.mjs', which is no file below where the tests start. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(
                () => _strategy.ListAsync(Tests("node|--test|test/nothing.test.mjs"), TestContext.Current.CancellationToken))).Message);
        Assert.Equal(
            "its args name the pattern 'test/**/*.test.mjs', and the files are found here by name as Node finds them: give the files, or none",
            _strategy.Problem(Tests("node|--test|test/**/*.test.mjs")));
    }

    /// <summary>
    /// A shard runs its files in one process with a reporter of the harness's, given by a <c>file:</c> URL and written beside the
    /// shard's results directory, whose one file below them is the report; Node's own TAP reporter keeps its console.
    /// </summary>
    [Fact]
    public void A_shards_files_run_once_with_a_reporter_of_the_harness()
    {
        var tests = Tests("node|--no-warnings|--test|test");
        var run = Assert.Single(_strategy.Give(tests, new TestListing([], "tap", "22.12.0"), [Unit("test/a.test.mjs"), Unit("test/sub/b_test.js")], Shards.Next(tests)));

        var reporter = $"{run.Results}.reporter.mjs";

        Assert.Equal(
            $"node --no-warnings --test --test-reporter=tap --test-reporter-destination=stdout --test-reporter={ShardReporters.UrlOf(reporter)} "
                + $"--test-reporter-destination={run.Report} test/a.test.mjs test/sub/b_test.js",
            Line(run.Command));
        Assert.Equal(Path.Combine(run.Results, NodeTestShards.ReportName), run.Report);
        Assert.Equal(ShardReporters.TextOf(ShardReporters.Node), File.ReadAllText(reporter));
        Assert.StartsWith("file:///", new Uri(reporter).AbsoluteUri, StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard's files are given in as many runs as one command line holds them, each with its own report: every file once,
    /// none left out.
    /// </summary>
    [Fact]
    public void A_shards_files_are_given_in_as_many_runs_as_hold_them()
    {
        var tests = Tests("node|--test");
        IReadOnlyList<TestUnit> units = [.. Enumerable.Range(0, 200).Select(at => Unit($"test/{new string('a', 140)}{at}.test.js"))];
        var runs = _strategy.Give(tests, new TestListing([], "tap", "22.12.0"), units, Shards.Next(tests));

        Assert.Equal(2, runs.Count);
        Assert.Equal(units.Select(unit => unit.Given), runs.SelectMany(run => run.Command.Arguments.Where(argument => argument.StartsWith("test/", StringComparison.Ordinal))));
        Assert.Equal(2, runs.Select(run => run.Report).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// What has Node choose tests among a file's, split them, not end, run every file in one process, or name a reporter, is
    /// refused before anything is built; what has it strip TypeScript's types is not, nor an option's spelling after the
    /// first file it is given, which Node reads as one more file and never as its own.
    /// </summary>
    [Theory]
    [InlineData("node|--test|--test-only", "its args give '--test-only', with which it runs only the tests marked only, and a shard is given whole files")]
    [InlineData("node|--test|--test-name-pattern=adds", "its args give '--test-name-pattern', with which it chooses tests inside their files again in each shard")]
    [InlineData("node|--test|--test-skip-pattern=slow", "its args give '--test-skip-pattern', with which it passes over tests inside their files again in each shard")]
    [InlineData("node|--test|--test-shard=1/2", "its args give '--test-shard', which splits its tests again in each shard")]
    [InlineData("node|--test|--watch", "its args give '--watch', with which it does not end")]
    [InlineData("node|--test|--experimental-test-isolation=none", "its args give '--experimental-test-isolation', with which it runs every file in one process, and the report names no file")]
    [InlineData("node|--test|--test-reporter=tap", "its args give '--test-reporter', with which it names a reporter of its own, and each shard is given the one that writes its report")]
    [InlineData("node|--test|--test-reporter-destination=out.tap", "its args give '--test-reporter-destination', with which it names where its reporter writes, and each shard is given its own")]
    [InlineData("node|--test|--test-concurrency=2|test", null)]
    [InlineData("node|--test|--no-warnings", null)]
    [InlineData("node|--experimental-strip-types|--test", null)]
    [InlineData("node|--experimental-strip-types|--test|test/a.test.ts", null)]
    [InlineData("node|--test|test/a.test.mjs|--test-only", null)]
    public void What_node_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>A test was listed as the file that holds it, as the reporter of the harness names it.</summary>
    [Fact]
    public void A_test_was_listed_as_its_file()
        => Assert.Equal(["test/a.test.mjs"], _strategy.ListedAs(new ReportedTest("adds", null, 0.001) { Source = "test/a.test.mjs" }));

    /// <summary>A graph test is held by the unit of its file, whatever its tests; a file the listing does not hold holds nothing.</summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_unit_of_its_file()
    {
        _temp.WriteFile("test/a.test.mjs", string.Empty);
        var listing = await _strategy.ListAsync(Tests("node|--test"), TestContext.Current.CancellationToken);

        Assert.Equal(["test/a.test.mjs"], Named(_strategy.Holding(listing, GraphTests.In("test/a.test.mjs"))));
        Assert.Empty(_strategy.Holding(listing, GraphTests.In("test/b.test.mjs")));
    }

    /// <inheritdoc/>
    /// <remarks>Node finds the fixture's files by its default patterns, as where they were measured.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
    {
        AffectedProjects.CopyTo(AffectedProjects.Folder(nameof(NodeTestShards)), _temp);

        return _strategy.ListAsync(Tests("node|--test"), cancellationToken);
    }

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(NodeTestShards));

    private static TestUnit Unit(string path) => new(path, []) { Source = path, Given = path };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>The leg's tests of <paramref name="command"/>, its words apart at <c>|</c>; a Node that says it is 22.12.0, where it is asked, unless <paramref name="answers"/> say otherwise.</summary>
    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], answers ?? new Answers((_, _) => new ShardAnswer(0, "v22.12.0\n", string.Empty)));
    }
}
