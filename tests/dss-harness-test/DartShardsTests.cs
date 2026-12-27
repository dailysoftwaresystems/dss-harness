using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How the tests of <c>dart test</c> and <c>flutter test</c> are found, given and reported, as the source of test_core
/// 0.6.18 and of Flutter 3.47.2 says; what their captures hold is in <see cref="ShardCapturesTests"/>.
/// </summary>
public sealed class DartShardsTests : IDisposable
{
    private const string Asking = @"--name=\b\B --file-reporter=json:{list}";

    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each file that holds tests by its name is a unit, below what the command is told to test or below <c>test</c>, and a
    /// file it names is one by any name. Where nothing may have one passed over, nothing is asked.
    /// </summary>
    [Theory]
    [InlineData("dart|test", "test/a_test.dart|test/sub/b_test.dart")]
    [InlineData("dart|--enable-asserts|test|-n|adds|test/sub|tool/check.dart", "test/sub/b_test.dart|tool/check.dart")]
    [InlineData("dart|test|-x|slow|test/sub|./test/sub/b_test.dart", "test/sub/b_test.dart")]
    [InlineData("dart|test|tool", "")]
    public async Task Each_test_file_is_a_unit(string command, string units)
    {
        Write("test/sub/b_test.dart", "test/a_test.dart", "test/helper.dart", "test/a_test.dart.bak", "tool/check.dart", "lib/c_test.dart");

        var listing = await new DartShards().ListAsync(Tests(command), TestContext.Current.CancellationToken);

        Assert.Equal(units.Split('|', StringSplitOptions.RemoveEmptyEntries), listing.Units.Select(unit => unit.Name));
        Assert.All(listing.Units, unit => Assert.Equal(unit.Name, unit.Source));
        Assert.All(listing.Units, unit => Assert.Empty(unit.Tests));
    }

    /// <summary>
    /// A file that says what may have it passed over is asked about, by having the runner load it with a name no test has,
    /// and is a unit only where it was loaded; every other is one unasked. What else the command chooses is asked with it.
    /// </summary>
    [Fact]
    public async Task A_file_that_may_be_passed_over_is_asked_about()
    {
        Write("test/a_test.dart");
        _temp.WriteFile("test/chrome_test.dart", "@TestOn('chrome')\nlibrary;\n");
        _temp.WriteFile("test/slow_test.dart", "@Tags(['slow'])\nlibrary;\n");

        var asked = new List<string>();
        var listing = await new DartShards().ListAsync(
            Tests("dart|test|-x|never|--file-reporter|json:{results}/own.jsonl", Loading(asked, "test/slow_test.dart")),
            TestContext.Current.CancellationToken);

        Assert.Equal(["test/a_test.dart", "test/slow_test.dart"], listing.Units.Select(unit => unit.Name));
        Assert.Equal([$"dart test -x never {Asking} test/chrome_test.dart test/slow_test.dart"], asked);
    }

    /// <summary>
    /// Where a configuration the runner may read names what chooses files, or may spell it, every file is asked about: the
    /// project's, the one the command names, the one a variable does, and the user's own, which may include another. A
    /// variable that names one stands in place of the user's.
    /// </summary>
    [Theory]
    [InlineData("dart|test", "dart_test.yaml", "paths: [other]", "", true)]
    [InlineData("dart|test", "dart_test.yaml", "filename: '*.dart'", "", true)]
    [InlineData("dart|test", "dart_test.yaml", "on_os: {windows: {test_on: '!windows'}}", "", true)]
    [InlineData("dart|test", "dart_test.yaml", "\"\\x70aths\": [other]", "", true)]
    [InlineData("dart|test", "dart_test.yaml", "timeout: 2x", "", false)]
    [InlineData("dart|test", "other.yaml", "paths: [other]", "", false)]
    [InlineData("dart|test|--configuration|other.yaml", "other.yaml", "paths: [other]", "", true)]
    [InlineData("dart|test|--configuration|other.yaml", "dart_test.yaml", "paths: [other]", "", false)]
    [InlineData("dart|test", "other.yaml", "include: more.yaml", "DART_TEST_CONFIG=other.yaml", true)]
    [InlineData("dart|test", "home/.dart_test.yaml", "include: more.yaml", "HOME=home", true)]
    [InlineData("dart|test", "local/DartTest.yaml", "include: more.yaml", "LOCALAPPDATA=local", true)]
    [InlineData("dart|test", "home/.dart_test.yaml", "include: more.yaml", "HOME=home DART_TEST_CONFIG=other.yaml", false)]
    [InlineData("flutter|test", "dart_test.yaml", "filename: '*.dart'", "", false)]
    [InlineData("flutter|test", "dart_test.yaml", "add_tags: [slow]", "", true)]
    public async Task A_configuration_that_may_choose_files_has_the_runner_asked(string command, string file, string text, string variables, bool every)
    {
        Write("test/a_test.dart", "test/b_test.dart");
        _temp.WriteFile(file, text);

        var set = variables.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(variable => variable.Split('=')).ToDictionary(pair => pair[0], pair => _temp.Combine(pair[1]));
        var asked = new List<string>();
        DartRunnerShards strategy = command.StartsWith("dart", StringComparison.Ordinal) ? new DartShards() : new FlutterShards();
        var listing = await strategy.ListAsync(
            Tests(command, Loading(asked, "test/a_test.dart", "other/c_test.dart")) with { Variable = name => set.GetValueOrDefault(name) },
            TestContext.Current.CancellationToken);

        string[] units = every ? ["test/a_test.dart", "other/c_test.dart"] : ["test/a_test.dart", "test/b_test.dart"];

        Assert.Equal(units, listing.Units.Select(unit => unit.Name));
        Assert.Equal(every ? [$"{command.Replace('|', ' ')} {Asking}"] : Array.Empty<string>(), asked);
    }

    /// <summary>
    /// Where only Dart's runner can tell which files it loads, it is asked about everything the command is told to test: a
    /// target it reads as a URI, or that is not there.
    /// </summary>
    [Theory]
    [InlineData("test/a%5Ftest.dart")]
    [InlineData("te#st")]
    [InlineData("gone")]
    public async Task A_target_only_the_runner_reads_is_asked_about(string target)
    {
        Write("test/a_test.dart", "test/a%5Ftest.dart", "te#st/b_test.dart");

        var asked = new List<string>();
        var listing = await new DartShards().ListAsync(Tests($"dart|test|test|{target}", Loading(asked, "test/a_test.dart")), TestContext.Current.CancellationToken);

        Assert.Equal(["test/a_test.dart"], listing.Units.Select(unit => unit.Name));
        Assert.Equal([$"dart test {Asking} test {target}"], asked);
    }

    /// <summary>
    /// A target named by what the system takes no file by - a '?' on Windows - is none here for any process: Dart's runner is
    /// asked about it, as about one that is not there, never a look that failed taken for a directory whose listing raises
    /// it. Windows' alone: Linux and macOS take '?' in a name, and <see cref="A_target_only_the_runner_reads_is_asked_about"/>
    /// holds a target that is not there on every system.
    /// </summary>
    [Fact]
    public async Task A_target_named_by_what_the_system_takes_no_file_by_is_asked_about()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses '?' in a name.");

        Write("test/a_test.dart");

        var asked = new List<string>();
        var listing = await new DartShards().ListAsync(Tests("dart|test|test|te?st", Loading(asked, "test/a_test.dart")), TestContext.Current.CancellationToken);

        Assert.Equal(["test/a_test.dart"], listing.Units.Select(unit => unit.Name));
        Assert.Equal([$"dart test {Asking} test te?st"], asked);
    }

    /// <summary>
    /// Dart's runner follows a link to a directory, and on Windows takes a file whatever the case of its name, so it is
    /// asked where there is either; Flutter's does neither, and is asked nothing.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_link_or_a_name_in_another_case_has_Darts_asked(bool linked, bool cased)
    {
        Write("test/a_test.dart", "test/b_test.dart");

        if (cased)
        {
            Write("test/c_Test.dart");
        }

        var files = new Linking(_harness.FileSystem, linked ? [_temp.Combine("test", "shared")] : []);
        var asked = new List<string>();

        foreach (DartRunnerShards strategy in (DartRunnerShards[])[new DartShards(), new FlutterShards()])
        {
            var tests = Tests(strategy.Runner.Replace(' ', '|'), Loading(asked, "test/a_test.dart")) with { Files = files };

            string[] units = strategy is DartShards ? ["test/a_test.dart"] : ["test/a_test.dart", "test/b_test.dart"];

            Assert.Equal(units, (await strategy.ListAsync(tests, TestContext.Current.CancellationToken))!.Units.Select(unit => unit.Name));
        }

        Assert.Equal([$"dart test {Asking}"], asked);
    }

    /// <summary>What the runner did not say, or did not say whole, is refused, and so is a directory that could not be read: neither is ever read as no files.</summary>
    [Theory]
    [InlineData(null, "dart test did not say which files it would test: it exited 1: Could not find package test.")]
    [InlineData("", "dart test did not say which files it would test: it is no XML and no JSON, one of which every report of each test is.")]
    [InlineData("{\"protocolVersion\":\"0.1.1\",\"type\":\"start\",\"time\":0}\n", "dart test did not say which files it would test: it ends before its run did.")]
    public async Task A_listing_that_is_not_whole_is_refused(string? written, string message)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new DartShards().ListAsync(
            Tests("dart|test", new Answers((command, _) =>
            {
                if (written is not null)
                {
                    File.WriteAllText(ListOf(command), written);
                }

                return new ShardAnswer(1, string.Empty, "Could not find package test");
            })),
            TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, $"{message} No test was run."), (refused.ExitCode, refused.Message));

        Directory.CreateDirectory(_temp.Combine("test"));
        refused = await Assert.ThrowsAsync<HarnessException>(() => new DartShards().ListAsync(
            Tests("dart|test") with { Files = new Linking(_harness.FileSystem, null) },
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, "Which files dart test would test could not be told: The directory is held. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>Files one line does not hold are asked about, and given, in as many as it takes, each once; every run has a report of its own.</summary>
    [Fact]
    public async Task Files_one_line_does_not_hold_are_asked_about_and_given_in_several()
    {
        IReadOnlyList<string> names = [.. Enumerable.Range(0, 400).Select(at => $"test/{at:D4}{new string('x', 90)}_test.dart")];

        foreach (var name in names)
        {
            _temp.WriteFile(name, "@Tags(['slow'])");
        }

        var strategy = new DartShards();
        var asked = new List<string>();
        var tests = Tests("dart|test|-x|never", Loading(asked, [.. names]));
        var listing = await strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(names, listing.Units.Select(unit => unit.Name));
        Assert.InRange(asked.Count, 2, 4);
        Assert.All(asked, line => Assert.InRange(line.Length, 1, GivenText.Longest + 500));

        var runs = strategy.Give(tests, listing, listing.Units, Shards.Next(tests));

        Assert.Equal(names, runs.SelectMany(run => run.Command.Arguments.Where(argument => argument.EndsWith("_test.dart", StringComparison.Ordinal))));
        Assert.Equal(asked.Count, runs.Count);
        Assert.Equal(runs.Select(run => Path.Combine(run.Results, "dart-shard.jsonl")), runs.Select(run => run.Report));
        Assert.Equal(runs.Count, runs.Select(run => run.Report).Distinct().Count());
    }

    /// <summary>
    /// A shard's files stand in place of what the command is told to test, and its JSON stream is the run's own: where the
    /// command writes one, or among its results. What Dart's reads as a URI's own is escaped, and no file is given as an
    /// option or a scheme.
    /// </summary>
    [Theory]
    [InlineData("dart|test|-n|adds|test/sub|--file-reporter=json:{results}/own.jsonl", "dart test -n adds --file-reporter=json:{results}/own.jsonl a_test.dart ./-b_test.dart c%2520%23%3F%5C_test.dart ./ab:c/d_test.dart", "own.jsonl")]
    [InlineData("dart|test|--|test/sub", "dart test --file-reporter=json:{report} a_test.dart ./-b_test.dart c%2520%23%3F%5C_test.dart ./ab:c/d_test.dart", "dart-shard.jsonl")]
    public void A_shards_files_stand_in_place_of_the_commands(string command, string given, string report)
    {
        var tests = Tests(command);
        var run = Assert.Single(new DartShards().Give(
            tests,
            new TestListing([]),
            [Unit("a_test.dart"), Unit("-b_test.dart"), Unit(@"c%20#?\_test.dart"), Unit("ab:c/d_test.dart")],
            Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, report), run.Report);
        Assert.Equal(
            given.Replace("{report}", run.Report, StringComparison.Ordinal).Replace("{results}", run.Results, StringComparison.Ordinal),
            Line(run.Command));
    }

    /// <summary>Flutter's takes a path as it is, and one with a <c>?</c> never: what follows it would choose among the file's tests.</summary>
    [Fact]
    public void Flutters_files_are_given_as_they_are()
    {
        var tests = Tests("flutter|test|--coverage|test/sub");
        var run = Assert.Single(new FlutterShards().Give(tests, new TestListing([]), [Unit("test/a%20#b_test.dart"), Unit("-c_test.dart")], Shards.Next(tests)));

        Assert.Equal($"flutter test --coverage --file-reporter=json:{run.Report} test/a%20#b_test.dart ./-c_test.dart", Line(run.Command));

        var refused = Assert.Throws<HarnessException>(() => new FlutterShards().Give(tests, new TestListing([]), [Unit("a?_test.dart")], Shards.Next(tests)));

        Assert.Equal(
            (HarnessExit.CommandFailed, "flutter test cannot be given 'a?_test.dart', for it reads what follows a '?' as which of a file's tests to run. No test was run. Give the file another name."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>What splits the tests again, chooses some of a file's, waits for a person or writes another report is refused before anything is built.</summary>
    [Theory]
    [InlineData("dart|test|--total-shards=2|--shard-index=0", "its args give '--total-shards', which splits its tests again in each shard")]
    [InlineData("dart|test|--shard-index|0", "its args give '--shard-index', which splits its tests again in each shard")]
    [InlineData("dart|test|--pause-after-load", "its args give '--pause-after-load', with which it waits for a person")]
    [InlineData("flutter|test|--start-paused", "its args give '--start-paused', with which it waits for a person")]
    [InlineData("dart|test|test/a_test.dart?line=3", "its args choose some of a file's tests, by 'test/a_test.dart?line=3', and a shard is given whole files")]
    [InlineData("dart|test|--file-reporter|json:r.jsonl", "its args write a report to 'r.jsonl', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("dart|test|--file-reporter|compact:{results}/r.txt", "its args give '--file-reporter' as 'compact:{results}/r.txt', and it takes one, which is how each shard's report is written: give it as 'json:' and a path")]
    [InlineData("dart|test|--unheard-of|x", "its args give '--unheard-of x', and nothing says whether that is an option and its value or a test beside it: join the two with '=', or give the test first")]
    [InlineData("flutter|test|integration_test/app_test.dart", "its args have it run the integration tests in 'integration_test/app_test.dart', which need a device that one run has at a time")]
    [InlineData("flutter|test|./Integration_Test", "its args have it run the integration tests in './Integration_Test', which need a device that one run has at a time")]
    [InlineData("dart|test|integration_test", null)]
    [InlineData("dart|test|-n|-x|--reporter=expanded|-j4|--no-color|--file-reporter|json:{results}/r.jsonl|test", null)]
    [InlineData("flutter|test|--no-pub|--dart-define=A=b|-d|windows|test/integration_test", null)]
    public void What_would_not_be_the_shards_own_is_refused(string command, string? problem)
    {
        DartRunnerShards strategy = command.StartsWith("dart", StringComparison.Ordinal) ? new DartShards() : new FlutterShards();
        var tests = Tests(command);

        Assert.Equal(problem?.Replace("{results}/", $"{tests.Results}/", StringComparison.Ordinal), strategy.Problem(tests));
    }

    /// <summary>
    /// What starts the runner is kept in front of what a listing and a shard give it: <c>dart run</c>'s own options, and
    /// fvm, whose shell's line holds less.
    /// </summary>
    [Fact]
    public async Task What_starts_it_is_kept_in_front()
    {
        _temp.WriteFile("test/a_test.dart", "@Tags(['slow'])\nlibrary;\n");

        var asked = new List<string>();
        var tests = Tests("fvm|dart|run|--enable-asserts|test|-j|1|test", Loading(asked, "test/a_test.dart"));
        var listing = await new DartShards().ListAsync(tests, TestContext.Current.CancellationToken);
        var run = Assert.Single(new DartShards().Give(tests, listing, listing.Units, Shards.Next(tests)));

        Assert.Equal([$"fvm dart run --enable-asserts test -j 1 {Asking} test/a_test.dart"], asked);
        Assert.Equal($"fvm dart run --enable-asserts test -j 1 --file-reporter=json:{run.Report} test/a_test.dart", Line(run.Command));

        IReadOnlyList<TestUnit> many = [.. Enumerable.Range(0, 100).Select(at => Unit($"test/{new string('a', 90)}{at}_test.dart"))];

        Assert.Equal(
            (1, true),
            (new DartShards().Give(Tests("dart|run|test"), listing, many, Shards.Next(Tests("dart|run|test"))).Count,
                new DartShards().Give(tests, listing, many, Shards.Next(tests)).Count > 1));

        // So does what is asked about, each of those files among it.
        foreach (var unit in many)
        {
            _temp.WriteFile(unit.Name, "@Tags(['slow'])\nlibrary;\n");
        }

        asked.Clear();
        await new DartShards().ListAsync(Tests("dart|run|test", Loading(asked)), TestContext.Current.CancellationToken);

        Assert.Single(asked);

        asked.Clear();
        await new DartShards().ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.True(asked.Count > 1);
    }

    /// <summary>
    /// Each is told by how its tests are started, and a test was listed as the file that holds it. Their runs share what
    /// their compilers start from, so no two run at once.
    /// </summary>
    [Fact]
    public void Each_is_told_by_its_program_and_its_command()
    {
        Assert.True(new DartShards().Matches(Tests("dart|--enable-asserts|test")));
        Assert.True(new DartShards().Matches(Tests("dart|run|test")));
        Assert.False(new DartShards().Matches(Tests("flutter|test")));
        Assert.True(new FlutterShards().Matches(Tests("flutter|test")));
        Assert.True(new FlutterShards().Matches(Tests("fvm|flutter|test")));
        Assert.Equal(
            ("each run of dart test writes the one file that every other's compiler starts from", "each run of flutter test writes the one file that every other's compiler starts from"),
            (new DartShards().OneAtATime, new FlutterShards().OneAtATime));
        Assert.Equal(["test/a_test.dart"], new DartShards().ListedAs(new ReportedTest("adds", null, 1) { Source = "test/a_test.dart" }));
        Assert.Equal((79, 79), (new DartShards().NoTests, new FlutterShards().NoTests));
    }

    private static TestUnit Unit(string name) => new(name, []) { Source = name, Given = name };

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>Where the runner is asked to write what it loaded.</summary>
    private static string ListOf(TestCommand command)
        => command.Arguments.Single(argument => argument.StartsWith("--file-reporter=json:", StringComparison.Ordinal))["--file-reporter=json:".Length..];

    /// <summary>
    /// A failed run's failure is its red tests' alone where its runner ended 1, the JSON report its own command names was
    /// written by a release whose code is read and ends by saying that every test ended and one did not pass, and - of
    /// Flutter's, whose report names no version - Flutter says it is such a release, was asked for no coverage and no way of
    /// its own to run them, and said no error of its own on stderr. Anything else leaves it untold, naming what.
    /// </summary>
    /// <param name="command">What started it, <c>{results}</c> its results directory.</param>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="version">The version its report names, as JSON writes it.</param>
    /// <param name="end">The report's last line; empty where it has none.</param>
    /// <param name="flutter">What Flutter answers asked its version; none where nothing is asked.</param>
    /// <param name="beyond">Why it may have failed beyond its red tests, after what it ends 1 for; empty where it did not.</param>
    [Theory]
    [InlineData("dart|test", 1, "\"1.31.1\"", Done, null, "")]
    [InlineData("dart|run|test", 1, "\"1.30.0\"", Done, null, "")]
    [InlineData("dart|test", 1, "\"1.29.0\"", Done, null, "its report was written by test 1.29.0, a version whose rules are not read here: those of its final releases from 1.30.0 through 1.31 are")]
    [InlineData("dart|test", 1, "\"1.32.0\"", Done, null, "its report was written by test 1.32.0, a version whose rules are not read here: those of its final releases from 1.30.0 through 1.31 are")]
    [InlineData("dart|test", 1, "null", Done, null, "its report names no version of what wrote it")]
    [InlineData("dart|test", 1, "\"1.31.1\"", "", null, "its report does not end by saying its run is done, as that of a run ended as its tests ran does not")]
    [InlineData("dart|test", 1, "\"1.31.1\"", """{"success":null,"type":"done","time":9}""", null, "its report does not end by saying that every test ended and one did not pass, as that of a run closed before its last test does not")]
    [InlineData("dart|test", 1, "\"1.31.1\"", """{"success":true,"type":"done","time":9}""", null, "its report does not end by saying that every test ended and one did not pass, as that of a run closed before its last test does not")]
    [InlineData("flutter|test", 1, "null", Done, "3.47.2", "")]
    [InlineData("fvm|flutter|test", 1, "null", Done, "3.44.0", "")]
    [InlineData("flutter|test", 1, "null", Done, "3.41.0", "it is Flutter 3.41.0, a version whose rules are not read here: those of its final releases from 3.44.0 through 3.47 are")]
    [InlineData("flutter|test", 1, "null", Done, "3.48.0-1.0.pre", "it is Flutter 3.48.0-1.0.pre, a version whose rules are not read here: those of its final releases from 3.44.0 through 3.47 are")]
    [InlineData("flutter|test", 1, "null", Done, "", "Flutter did not say its version, asked: it exited 1: no")]
    [InlineData("flutter|test|--coverage", 1, "null", Done, null, "it was given --coverage, by which it may end 1 too")]
    [InlineData("flutter|test|--branch-coverage|--experimental-faster-testing", 1, "null", Done, null, "it was given --branch-coverage, by which it may end 1 too; it was given --experimental-faster-testing, by which it may end 1 too")]
    public async Task ARunsFailure_IsItsRedTestsAlone_WhereItsReportEndsSo(string command, int exitCode, string version, string end, string? flutter, string beyond)
    {
        var asked = new List<string>();
        var runner = command.Contains("flutter", StringComparison.Ordinal) ? (ITestShardStrategy)new FlutterShards() : new DartShards();

        Assert.Equal(
            beyond.Length == 0 ? null : $"{runner.Runner} ends 1 where a test did not pass, and {beyond}",
            await runner.BeyondAsync(Red(command, exitCode, version, end, asked, flutter), TestContext.Current.CancellationToken));
        Assert.Equal(flutter is null ? [] : [$"{command.Replace("|test", string.Empty, StringComparison.Ordinal).Replace('|', ' ')} --version --machine"], asked);
    }

    /// <summary>
    /// What else says a run may have failed beyond its red tests: another code than a test's, each file it was dealt not
    /// reported, a command that names no file for the report, and of Flutter's a crash of its own on stderr, in either of its
    /// words, or a stderr not kept apart. Flutter is asked nothing then.
    /// </summary>
    [Fact]
    public async Task ARunEndedOtherwise_MayHaveFailedBeyondItsRedTests()
    {
        ITestShardStrategy dart = new DartShards();
        ITestShardStrategy flutter = new FlutterShards();
        var asked = new List<string>();
        var whole = Red("dart|test", 1, "\"1.31.1\"", Done, asked);
        var app = Red("flutter|test", 1, "null", Done, asked);

        Assert.Equal("dart test ended 70, and it ends 1 where a test did not pass", await dart.BeyondAsync(whole with { ExitCode = 70 }, TestContext.Current.CancellationToken));
        Assert.Equal("flutter test ended otherwise than with a code of its own, and it ends 1 where a test did not pass", await flutter.BeyondAsync(app with { ExitCode = null }, TestContext.Current.CancellationToken));

        // A leg's one process is listed nothing it was dealt, and its report says itself that every test ended.
        Assert.Null(await dart.BeyondAsync(whole with { Reported = null }, TestContext.Current.CancellationToken));
        Assert.Equal(
            "dart test ends 1 where a test did not pass, and its report does not hold a test of each file it was dealt, or could not be read whole",
            await dart.BeyondAsync(whole with { Reported = false }, TestContext.Current.CancellationToken));
        Assert.Equal(
            "dart test ends 1 where a test did not pass, and its command names no file for its JSON report, by '--file-reporter=json:' and a path, so how it says its run ended is not read",
            await dart.BeyondAsync(whole with { Command = whole.Command with { Arguments = ["test"] } }, TestContext.Current.CancellationToken));

        foreach (var crash in new[] { "Oops; flutter has exited unexpectedly: \"Bad state\".", "Feature flags enabled: cli-animations" })
        {
            Assert.Equal(
                "flutter test ends 1 where a test did not pass, and it wrote to stderr what it writes where an error of its own ends it",
                await flutter.BeyondAsync(app with { Output = PhaseOutput.Of(crash, crash) }, TestContext.Current.CancellationToken));
        }

        Assert.Equal(
            "flutter test ends 1 where a test did not pass, and what it wrote to stderr was not kept apart from what it wrote to stdout, so whether an error of its own ended it is not read",
            await flutter.BeyondAsync(app with { Output = PhaseOutput.Of("printed") }, TestContext.Current.CancellationToken));

        // A report its tests took away leaves it untold: no failure of the harness's, which would lose the red tests read elsewhere.
        foreach (var (runner, run, report) in new[] { (dart, whole, "dart.jsonl"), (flutter, app, "flutter.jsonl") })
        {
            File.Delete(Path.Combine(run.Tests.Results, report));

            Assert.Equal(
                $"{runner.Runner} ends 1 where a test did not pass, and its report is not there, so what that says of its run is not read",
                await runner.BeyondAsync(run, TestContext.Current.CancellationToken));
        }

        Assert.Empty(asked);
    }

    /// <summary>
    /// A Flutter the system would not start to say its version leaves the run untold, and one whose question the harness
    /// refused: neither takes its red tests away. A defect passes as it came.
    /// </summary>
    [Fact]
    public async Task AFlutterThatCannotBeAskedItsVersion_LeavesItsRunUntold()
    {
        ITestShardStrategy flutter = new FlutterShards();
        var app = Red("flutter|test", 1, "null", Done, []);

        foreach (var raised in new Exception[] { new ProgramStartException("flutter", "no process left"), new HarnessException(HarnessExit.CommandFailed, "it went quiet") })
        {
            Assert.Equal(
                "flutter test ends 1 where a test did not pass, and Flutter could not be asked its version, so whether its code was read is not known",
                await flutter.BeyondAsync(app with { Tests = app.Tests with { Ask = (_, _) => throw raised } }, TestContext.Current.CancellationToken));
        }

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => flutter.BeyondAsync(app with { Tests = app.Tests with { Ask = (_, _) => throw new InvalidOperationException("a defect") } }, TestContext.Current.CancellationToken));
    }

    /// <summary>How help says each tells it, whole.</summary>
    [Fact]
    public void Each_says_what_tells_that_its_red_tests_alone_failed_it()
    {
        Assert.Equal(
            "its exit code 1, which it ends with where a test did not pass, a file's loading among them - and with none of its other codes: 64, 65 and 66 for what it was "
                + "given, 70 at an error of its own, 79 where it found no test - where the JSON report its command has it write to a file names a final release of test from "
                + "1.30.0 through 1.31 as what wrote it and ends by saying that every test ended and one did not pass",
            new DartShards().Tells);
        Assert.Equal(
            "its exit code 1, which it ends with where Dart's runner, which it runs, ends so, a test of it having not passed, where the JSON report its command has it write to a "
                + "file ends by saying that every test ended and one did not pass, it says it is a final release of Flutter from 3.44.0 through 3.47, asked with --version, nothing it "
                + "was given has it collect coverage or run by --experimental-faster-testing, either of which may end it so too, and what it wrote to stderr, kept apart from its "
                + "stdout, holds neither Oops; flutter has exited unexpectedly nor Feature flags enabled:, one of which it writes where an error of its own ends it",
            new FlutterShards().Tells);
    }

    /// <summary>How the JSON stream ends of a run all of whose tests ended, one not passed.</summary>
    private const string Done = """{"success":false,"type":"done","time":928}""";

    /// <summary>
    /// A run of <paramref name="command"/> that wrote the captured report of <c>test</c> 1.31.1, a test of it red, begun and
    /// ended as is said, to the file its command names; Flutter's version asked is kept, and answered <paramref name="flutter"/>.
    /// </summary>
    private RedRunEnded Red(string command, int exitCode, string version, string end, List<string> asked, string? flutter = null)
    {
        var tests = Tests($"{command}|--file-reporter=json:{{results}}/{command.Split('|')[0]}.jsonl", new Answers((question, _) =>
        {
            asked.Add(Line(question));

            return flutter is { Length: > 0 } ? new ShardAnswer(0, $"{{\n  \"frameworkVersion\": \"{flutter}\",\n  \"channel\": \"stable\"\n}}\n", string.Empty) : new ShardAnswer(1, string.Empty, "no\n");
        }));
        var written = ShardFixtures.Text("dart", "report.jsonl")
            .Replace("\"runnerVersion\":\"1.31.1\"", $"\"runnerVersion\":{version}", StringComparison.Ordinal)
            .Replace("{\"testID\":9,\"result\":\"success\"", "{\"testID\":9,\"result\":\"failure\"", StringComparison.Ordinal)
            .Replace("{\"success\":true,\"type\":\"done\",\"time\":928}", end, StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(tests.Results, $"{command.Split('|')[0]}.jsonl"), written);

        return Shards.Ended(exitCode, "printed", tests) with { Reported = true };
    }

    private void Write(params string[] files)
    {
        foreach (var file in files)
        {
            _temp.WriteFile(file);
        }
    }

    /// <summary>
    /// Loads <paramref name="files"/>, those of them it is given where it is given any file that ends as one, and says so as
    /// a real stream of <c>test</c> 1.31.1 does, by this system's paths; every command is kept, with where that goes taken out.
    /// </summary>
    private Answers Loading(List<string> asked, params string[] files)
        => new((command, _) =>
        {
            var list = ListOf(command);
            var given = command.Arguments.Where(argument => argument.EndsWith("_test.dart", StringComparison.Ordinal)).ToList();

            asked.Add(Line(command).Replace(list, "{list}", StringComparison.Ordinal));
            File.WriteAllText(list, string.Concat((string[])
            [
                "{\"protocolVersion\":\"0.1.1\",\"runnerVersion\":\"1.31.1\",\"pid\":1,\"type\":\"start\",\"time\":0}\n",
                .. files.Where(file => given.Count == 0 || given.Contains(file)).Select((file, at) =>
                    $"{{\"suite\":{{\"id\":{at * 2},\"platform\":\"vm\",\"path\":{JsonSerializer.Serialize(file.Replace('/', Path.DirectorySeparatorChar))}}},\"type\":\"suite\",\"time\":0}}\n"
                    + $"{{\"test\":{{\"id\":{(at * 2) + 1},\"name\":\"loading {file}\",\"suiteID\":{at * 2},\"groupIDs\":[]}},\"type\":\"testStart\",\"time\":1}}\n"
                    + $"{{\"testID\":{(at * 2) + 1},\"result\":\"success\",\"skipped\":false,\"hidden\":true,\"type\":\"testDone\",\"time\":9}}\n"),
                "{\"success\":true,\"type\":\"done\",\"time\":10}\n",
            ]));

            return new ShardAnswer(79, string.Empty, "No tests ran.");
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

    /// <summary>Says which links to directories there are, or that they could not be read where that is null.</summary>
    private sealed class Linking(IFileSystem inner, IReadOnlyList<string>? links) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectoryLinks(string path) => links ?? throw new IOException("The directory is held.");
    }
}
