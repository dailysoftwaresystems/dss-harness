using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How Playwright's tests are listed, given and reported, as the source of 1.65.1 says; what its captures hold is in
/// <see cref="ShardCapturesTests"/>.
/// </summary>
public sealed class PlaywrightShardsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly PlaywrightShards _strategy = new();

    /// <summary>The projects the configuration limits to one worker; <see langword="null"/> where the reporter wrote nothing.</summary>
    private IReadOnlyList<string>? _limited = [];

    /// <summary>How many workers the listing says the run has.</summary>
    private int _workers = 4;

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each file of each project is a unit that holds its tests, by what the command chooses them by, and no test of it is
    /// run: its reporter writes nowhere else, and each project of several is asked about by one file of it.
    /// </summary>
    [Fact]
    public async Task Each_file_of_each_project_is_a_unit()
    {
        var asked = new List<string>();
        Listed[] listed = [new("chromium", "a.spec.ts", "opens"), new("chromium", "a.spec.ts", "menu > closes"), new("chromium", "sub/b.spec.ts", "signs in"), new("", "a.spec.ts", "opens")];
        var tests = Tests(
            "npx|playwright|test|--reporter=html,list|--project|chromium|-g|opens|sub",
            Answering(asked, (given, lines) => given is null ? listed : listed.Where(test => lines.Contains($"[{test.Project}] › {test.File}"))));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("[chromium] › e2e/a.spec.ts", "e2e/a.spec.ts", "[chromium] › a.spec.ts", "[chromium] › e2e/a.spec.ts › opens|[chromium] › e2e/a.spec.ts › menu > closes"),
                ("e2e/a.spec.ts", "e2e/a.spec.ts", "[] › a.spec.ts", "e2e/a.spec.ts › opens"),
                ("[chromium] › e2e/sub/b.spec.ts", "e2e/sub/b.spec.ts", "[chromium] › sub/b.spec.ts", "[chromium] › e2e/sub/b.spec.ts › signs in"),
            ],
            listing.Units.Select(unit => (unit.Name, unit.Source, unit.Given, string.Join('|', unit.Tests.Select(test => test.Name)))));
        Assert.Empty(listing.Needed);
        Assert.Equal(
            [
                "npx playwright test --project chromium -g opens --list --reporter={workers},json sub",
                "npx playwright test --project chromium -g opens --test-list={lines} --list --reporter=json sub",
                "npx playwright test --project chromium -g opens --test-list={lines} --list --reporter=json sub",
            ],
            asked);
    }

    /// <summary>
    /// The files of a project its configuration limits to one worker never run beside each other, so they are dealt as one,
    /// and another project's are not tied to them. Where the whole run has one worker no two shards run at once, and nor do
    /// they where the configuration's limits could not be read: each says why.
    /// </summary>
    /// <param name="limited">The projects limited to one worker, <c>|</c> between; <see langword="null"/> where nothing says them.</param>
    /// <param name="workers">How many workers the run has.</param>
    /// <param name="together">What each unit is dealt with others by, in order.</param>
    /// <param name="oneAtATime">Why no two shards run at once; <see langword="null"/> where they may.</param>
    [Theory]
    [InlineData("", 4, "||", null)]
    [InlineData("one", 4, "project one||project one", null)]
    [InlineData("", 1, "||", "its command or its configuration gives Playwright one worker, which runs its files one at a time")]
    [InlineData(null, 4, "||", "which of its projects Playwright limits to one worker could not be read of its configuration")]
    public async Task FilesOfOneWorker_NeverRunBesideEachOther(string? limited, int workers, string together, string? oneAtATime)
    {
        _limited = limited?.Split('|', StringSplitOptions.RemoveEmptyEntries);
        _workers = workers;

        Listed[] listed = [new("one", "a.spec.ts", "x"), new("one", "b.spec.ts", "x"), new("many", "a.spec.ts", "x")];
        var listing = await _strategy.ListAsync(
            Tests("playwright|test", Answering([], (given, lines) => given is null ? listed : listed.Where(test => lines.Contains($"[{test.Project}] › {test.File}")))),
            TestContext.Current.CancellationToken);

        Assert.Equal((together, oneAtATime), (string.Join('|', listing.Units.Select(unit => unit.Together)), listing.OneAtATime));
    }

    /// <summary>
    /// The projects another of the tests' needs, which Playwright runs whole in each run that needs them, are dealt to no
    /// shard and their tests are known: those any project's own listing holds beside it. Where the command has it run none,
    /// no project is asked about, and each is dealt.
    /// </summary>
    [Theory]
    [InlineData("playwright|test", 4, "[chromium] › e2e/a.spec.ts", "[sign in] › e2e/auth.setup.ts › signs in|[sign out] › e2e/auth.teardown.ts › signs out")]
    [InlineData("playwright|test|--no-deps", 1, "[sign in] › e2e/auth.setup.ts|[chromium] › e2e/a.spec.ts|[sign out] › e2e/auth.teardown.ts", "")]
    public async Task The_projects_others_need_are_dealt_to_no_shard(string command, int times, string units, string needed)
    {
        var asked = new List<string>();
        Listed[] listed = [new("sign in", "auth.setup.ts", "signs in"), new("chromium", "a.spec.ts", "opens"), new("sign out", "auth.teardown.ts", "signs out")];
        var tests = Tests(
            command,
            Answering(asked, (_, lines) => lines.Count == 0 || lines.Contains("[chromium] › a.spec.ts") ? listed : listed.Where(test => lines.Contains($"[{test.Project}] › {test.File}"))));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(units.Split('|'), listing.Units.Select(unit => unit.Name));
        Assert.Equal(needed.Split('|', StringSplitOptions.RemoveEmptyEntries), listing.Needed.Order(StringComparer.Ordinal));
        Assert.Equal(times, asked.Count);
    }

    /// <summary>
    /// A test another file defines is run only where that file has a line for its project too, so each such file has one
    /// beside the unit's own, as the units that need it are given and as their project is asked about. A test marked to be
    /// skipped as it is loaded would never run.
    /// </summary>
    [Fact]
    public async Task A_file_that_defines_anothers_tests_has_a_line_too()
    {
        var lines = new List<string>();
        Listed[] listed =
        [
            new("chromium", "a.spec.ts", "opens") { Defined = "shared.ts" },
            new("chromium", "b.spec.ts", "opens") { Defined = "shared.ts" },
            new("chromium", "b.spec.ts", "waits") { Skipped = true },
            new("webkit", "a.spec.ts", "opens") { Defined = "shared.ts" },
        ];
        var tests = Tests(
            "playwright|test",
            Answering([], (_, given) =>
            {
                lines.Add(string.Join('|', given));
                return given.Count == 0 ? listed : listed.Where(test => given.Contains($"[{test.Project}] › {test.File}"));
            }));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(["", "[chromium] › a.spec.ts|[chromium] › shared.ts", "[webkit] › a.spec.ts|[webkit] › shared.ts"], lines);
        Assert.Equal(
            ["[chromium] › a.spec.ts\n[chromium] › shared.ts", "[webkit] › a.spec.ts\n[webkit] › shared.ts", "[chromium] › b.spec.ts\n[chromium] › shared.ts"],
            listing.Units.Select(unit => unit.Given));
        Assert.Equal([false, false, false, true], listing.Units.SelectMany(unit => unit.Tests).Select(test => test.Off));

        var run = Assert.Single(_strategy.Give(tests, listing, [listing.Units[0], listing.Units[2]], Shards.Next(tests)));

        Assert.Equal("[chromium] › a.spec.ts\n[chromium] › shared.ts\n[chromium] › b.spec.ts\n", File.ReadAllText(run.Given));
    }

    /// <summary>
    /// A shard's files are given in a file, whatever the command's own paths, which still hold, and it writes its JSON
    /// report beside every reporter the command names - the one Playwright prints by where it names none - and its tests'
    /// files to a directory of its own: each run empties that first.
    /// </summary>
    [Theory]
    [InlineData("npx|playwright|test|-g|opens|sub", "npx playwright test -g opens --test-list={given} --output={output} --reporter=list,json sub")]
    [InlineData("playwright|test|--reporter=html,json|--reporter|dot|--|-x", "playwright test --test-list={given} --output={output} --reporter=html,json,dot -- -x")]
    [InlineData("playwright|test|--output|{results}/made", "playwright test --output {results}/made --test-list={given} --reporter=list,json")]
    public void A_shards_files_are_given_in_a_file(string command, string given)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("[chromium] › a.spec.ts"), Unit("[] › b c.spec.ts")], Shards.Next(tests)));

        Assert.Equal("[chromium] › a.spec.ts\n[] › b c.spec.ts\n", File.ReadAllText(run.Given));
        Assert.Equal(Path.Combine(run.Results, "playwright-shard.json"), run.Report);
        Assert.Equal(
            given.Replace("{given}", run.Given, StringComparison.Ordinal)
                .Replace("{output}", Path.Combine(run.Results, "output"), StringComparison.Ordinal)
                .Replace("{results}", run.Results, StringComparison.Ordinal),
            Line(run.Command));
        Assert.Equal((run.Report, run.Report), (run.Command.Environment["PLAYWRIGHT_JSON_OUTPUT_FILE"], run.Command.Environment["PLAYWRIGHT_JSON_OUTPUT_NAME"]));
    }

    /// <summary>
    /// A shard's JSON report is named by the variables Playwright reads, spelt as it reads them, over a command whose
    /// environment names one in another case: the harness's spelling and value stand in the configured one's place, the
    /// rest of the environment kept, so a system that tells spellings apart hands Playwright
    /// <c>PLAYWRIGHT_JSON_OUTPUT_FILE</c> and the report is written where the shard reads it - kept under the configured
    /// spelling, Playwright there would write it nowhere the shard looks.
    /// </summary>
    [Fact]
    public void A_shards_report_variables_stand_over_a_configured_one_of_another_case()
    {
        var command = Tests("playwright|test");
        var tests = command with
        {
            Command = command.Command with { Environment = new EnvironmentVariables([new("playwright_json_output_file", "elsewhere.json"), new("CI", "1")]) },
        };
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("[chromium] › a.spec.ts")], Shards.Next(tests)));
        var report = run.Report;

        Assert.NotNull(report);
        Assert.Equal(
            [("CI", "1"), ("PLAYWRIGHT_JSON_OUTPUT_FILE", report), ("PLAYWRIGHT_JSON_OUTPUT_NAME", report)],
            run.Command.Environment.Select(variable => (variable.Key, variable.Value)).OrderBy(variable => variable.Key, StringComparer.Ordinal));
        Assert.Equal(report, ProcessRunner.Sees(PhaseEnvironment.Layered(run.Command.Environment))["PLAYWRIGHT_JSON_OUTPUT_FILE"]);
    }

    /// <summary>
    /// One whose listing does not say it reads a file of what it is given, or that could not be read, is refused: it is
    /// never read as no tests, and nothing is run by a list it may not read.
    /// </summary>
    [Theory]
    [InlineData(0, "1.55.1", "1.55.1 is not known to take a file whole in its list of the tests it runs, as 1.59 and later do")]
    [InlineData(0, null, "of no version it says is not known to take a file whole in its list of the tests it runs, as 1.59 and later do")]
    [InlineData(1, "1.65.1", "could not list its tests as JSON: it exited 1: Error: no tests found")]
    [InlineData(0, "none", "could not list its tests as JSON: it exited 0: Error: no tests found")]
    [InlineData(0, "{}", "wrote a listing that could not be read: it is no report of Playwright's")]
    [InlineData(0, "1.56.0", "1.56.0 is not known to take a file whole in its list of the tests it runs, as 1.59 and later do")]
    [InlineData(0, "1.58.2", "1.58.2 is not known to take a file whole in its list of the tests it runs, as 1.59 and later do")]
    [InlineData(0, "1.59.0", null)]
    [InlineData(0, "2.0.0-alpha-1", null)]
    public async Task One_that_lists_nothing_that_reads_or_reads_no_file_is_refused(int exit, string? version, string? why)
    {
        var tests = Tests("playwright|test", new Answers((command, _) =>
        {
            if (version != "none")
            {
                File.WriteAllText(
                    command.Environment["PLAYWRIGHT_JSON_OUTPUT_FILE"],
                    version == "{}" ? version : JsonSerializer.Serialize(new { config = new { rootDir = _temp.Path, version }, suites = Array.Empty<object>() }));
            }

            return new ShardAnswer(exit, "Error: no tests found", string.Empty);
        }));

        if (why is null)
        {
            Assert.Empty((await _strategy.ListAsync(tests, TestContext.Current.CancellationToken))!.Units);
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, $"Playwright {why}. No test was run."), (refused.ExitCode, refused.Message));
    }

    /// <summary>A name no line can hold is refused, and said: one it parts its lines by, one of several lines, one a blank begins or ends, and a file that ends as a line of one does.</summary>
    [Theory]
    [InlineData("a › b", "a.spec.ts", "'a › b', which holds '›' or a line's end, or begins or ends with a blank")]
    [InlineData("web ", "a.spec.ts", "'web ', which holds '›' or a line's end, or begins or ends with a blank")]
    [InlineData("web", "a\nb.ts", "'a\nb.ts', which holds '›' or a line's end, or begins or ends with a blank")]
    [InlineData("web", "a.spec.ts:12", "'a.spec.ts:12', which ends as the line of a file does")]
    public async Task A_name_no_line_holds_is_refused(string project, string file, string named)
    {
        var tests = Tests("playwright|test", Answering([], (_, _) => [new Listed(project, file, "opens")]));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed, $"No line of the list of tests Playwright reads names {named}. No test was run. Give it another name."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>Only its tests are split, and not what chooses them again, waits for a person, or has shards empty each other's files.</summary>
    [Theory]
    [InlineData("playwright|test|--shard=1/2", "its args give '--shard', which splits its tests again in each shard")]
    [InlineData("playwright|test|--test-list|x.txt", "its args give '--test-list', which is how each shard is given its tests, and Playwright takes it once")]
    [InlineData("playwright|test|--last-failed", "its args give '--last-failed', with which it runs the tests that failed last, as the shards beside it write them")]
    [InlineData("playwright|test|--ui", "its args give '--ui', with which it waits for a person")]
    [InlineData("playwright|test|--debug", "its args give '--debug', with which it waits for a person")]
    [InlineData("playwright|test|--output=made", "its args give '--output' as 'made', which each shard would empty as it starts, and the others' files in it: name it under '{resultsDir}', or leave it out")]
    [InlineData("playwright|test|--headed|--project|a|b|-x|--retries|2|sub", null)]
    [InlineData("playwright|test|--output|{results}/made", null)]
    public void What_Playwright_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>Playwright's other commands run no tests of its own, and are not its tests.</summary>
    [Theory]
    [InlineData("playwright|test", true)]
    [InlineData("npx|playwright|test|a", true)]
    [InlineData("node|node_modules/@playwright/test/cli.js|test", true)]
    [InlineData("playwright|show-report", false)]
    [InlineData("playwright", false)]
    [InlineData("playwright|--version|test", false)]
    public void Only_its_tests_are_matched(string command, bool matched) => Assert.Equal(matched, _strategy.Matches(Tests(command)));

    /// <summary>A test was listed by its project, its file and its titles, as Playwright's own lines name it; one of a report that says neither was not.</summary>
    [Fact]
    public void A_test_was_listed_by_its_project_its_file_and_its_titles()
    {
        Assert.Equal(["[web] › a.spec.ts › menu > opens"], _strategy.ListedAs(new ReportedTest("menu > opens", null, 1) { Source = "a.spec.ts", Project = "web" }));
        Assert.Equal(["a.spec.ts › opens"], _strategy.ListedAs(new ReportedTest("opens", null, 1) { Source = "a.spec.ts", Project = string.Empty }));
        Assert.Empty(_strategy.ListedAs(new ReportedTest("opens", null, 1) { Source = "a.spec.ts" }));
    }

    private static TestUnit Unit(string line) => new(line, []) { Given = line };

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>
    /// Lists, below <c>e2e</c>, the tests it is told to of the lines it is given, and of the file of them where there is
    /// one, as Playwright 1.65.1's reporter writes them; every command is kept, with where those lines are taken out.
    /// </summary>
    private Answers Answering(List<string> asked, Func<string?, IReadOnlyList<string>, IEnumerable<Listed>> lists)
        => new((command, _) =>
        {
            var given = command.Arguments.SingleOrDefault(argument => argument.StartsWith("--test-list=", StringComparison.Ordinal))?["--test-list=".Length..];
            var listed = lists(given, given is null ? [] : File.ReadAllLines(given));

            // The harness's own reporter, beside the JSON one, says which projects are limited to one worker.
            if (command.Arguments.SingleOrDefault(argument => argument.StartsWith("--reporter=", StringComparison.Ordinal) && argument.EndsWith(",json", StringComparison.Ordinal)) is { } also)
            {
                Assert.Equal(ShardReporters.TextOf(ShardReporters.PlaywrightWorkers), File.ReadAllText(also["--reporter=".Length..^",json".Length]));

                if (_limited is not null)
                {
                    File.WriteAllText(command.Environment[ShardReporters.ReportVariable], JsonSerializer.Serialize(_limited));
                }
            }

            asked.Add((given is null ? Line(command) : Line(command).Replace(given, "{lines}", StringComparison.Ordinal))
                .Replace(_temp.Combine("results", "listing", "playwright-workers.cjs"), "{workers}", StringComparison.Ordinal));
            Assert.Equal(command.Environment["PLAYWRIGHT_JSON_OUTPUT_FILE"], command.Environment["PLAYWRIGHT_JSON_OUTPUT_NAME"]);

            // Each test is in what describes it, as its titles say.
            File.WriteAllText(command.Environment["PLAYWRIGHT_JSON_OUTPUT_FILE"], JsonSerializer.Serialize(new
            {
                config = new { rootDir = _temp.Combine("e2e").Replace('\\', '/'), version = "1.65.1", workers = _workers },
                suites = listed.GroupBy(test => test.File).Select(file => new
                {
                    title = file.Key,
                    file = file.Key,
                    specs = file.Where(test => !test.Title.Contains(" > ", StringComparison.Ordinal)).Select(Spec),
                    suites = file.Where(test => test.Title.Contains(" > ", StringComparison.Ordinal))
                        .Select(test => new { title = test.Title.Split(" > ")[0], file = file.Key, specs = new[] { Spec(test with { Title = test.Title.Split(" > ")[1] }) } }),
                }),
            }));

            return new ShardAnswer(0, string.Empty, string.Empty);

            static object Spec(Listed test) => new
            {
                title = test.Title,
                file = test.Defined ?? test.File,
                tests = new[] { new { projectName = test.Project, expectedStatus = test.Skipped ? "skipped" : "passed", results = Array.Empty<object>() } },
            };
        });

    /// <summary>
    /// A failed run's failure is its red tests' alone where Playwright ended 1, its JSON report was written by a release whose
    /// code was read, holds each test it was dealt, names no error outside a test and counts no flaky one, and its command
    /// names no reporter that may fail it; anything else leaves it untold, naming what.
    /// </summary>
    /// <param name="exitCode">What it ended with.</param>
    /// <param name="command">What started it.</param>
    /// <param name="was">What of the captured report is changed; empty where nothing is.</param>
    /// <param name="now">What stands in its place.</param>
    /// <param name="beyond">Why it may have failed beyond its red tests, after what it ends 1 for; empty where it did not.</param>
    [Theory]
    [InlineData(1, "playwright|test|--reporter=list,json", "", "", "")]
    [InlineData(1, "npx|playwright|test|--reporter=json", "\n  \"errors\": [],", "\n  \"errors\": [{ \"message\": \"teardown\" }],", "its report names 1 error(s) outside its tests")]
    [InlineData(1, "playwright|test|--reporter=json", "\"flaky\": 0", "\"flaky\": 2", "its report counts 2 flaky test(s), which Playwright may be asked to fail for")]
    [InlineData(1, "playwright|test|--reporter=json", "\"version\": \"1.65.1\"", "\"version\": \"1.64.0\"", "its report was written by Playwright 1.64.0, a version whose rules are not read here: those of its final releases of 1.59, 1.60, 1.62, 1.65 are")]
    [InlineData(1, "playwright|test|--reporter=html,json|--add-reporter=./own.ts", "", "", "its command names the reporter 'html', which may fail its run too; its command names the reporter './own.ts', which may fail its run too")]
    [InlineData(130, "playwright|test|--reporter=json", "", "", "130")]
    public async Task ARunsFailure_IsItsRedTestsAlone_WhereItsReportNamesNoErrorOutsideThem(int exitCode, string command, string was, string now, string beyond)
    {
        var whole = ShardFixtures.Text("playwright", "report.json").ReplaceLineEndings("\n");

        Assert.Contains(was, whole, StringComparison.Ordinal);

        var report = _temp.WriteFile("red.json", was.Length == 0 ? whole : whole.Replace(was, now, StringComparison.Ordinal));

        Assert.Equal(
            beyond.Length == 0 ? null : beyond == "130" ? "Playwright ended 130, and it ends 1 where a test did not pass" : $"Playwright ends 1 where a test did not pass, and {beyond}",
            await new PlaywrightShards().BeyondAsync(Shards.Ended(exitCode, tests: Tests(command)).Reporting(_temp.Path, report), TestContext.Current.CancellationToken));
    }

    /// <summary>How help says Playwright tells it, whole.</summary>
    [Fact]
    public void Playwright_says_what_tells_that_its_red_tests_alone_failed_it()
        => Assert.Equal(
            "its exit code 1, which it ends with where a test did not pass, where its JSON report was written by a final release of 1.59, 1.60, 1.62, 1.65, holds an outcome of each test it was "
                + "dealt, names no error outside a test - a worker's, a global setup's or teardown's, the whole run's time run out - and counts no flaky test, which it may be asked to fail for, and its "
                + "command names no reporter but list, line, dot, null, github, json, for another may fail its run too",
            new PlaywrightShards().Tells);

    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(
            _temp.Path,
            words[0],
            results => [.. words[1..].Select(word => word.Replace("{results}", results, StringComparison.Ordinal))],
            answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }

    /// <summary>A test a listing holds.</summary>
    private sealed record Listed(string Project, string File, string Title)
    {
        /// <summary>The file that defines it; its own where none is given.</summary>
        public string? Defined { get; init; }

        /// <summary>Whether it is marked to be skipped.</summary>
        public bool Skipped { get; init; }
    }
}
