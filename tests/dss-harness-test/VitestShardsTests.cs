using System.Text.Json;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How vitest's tests are listed, given and reported, as the source of 4.1.12 and 3.0.0's command line say; what its
/// captures hold is in <see cref="ShardCapturesTests"/>.
/// </summary>
public sealed class VitestShardsTests : IDisposable, IListsItsFixture<VitestShards>
{
    private const string Version = "vitest/4.1.12 linux-x64 node-v22.12.0\n";

    private readonly TempDirectory _temp = new();
    private readonly VitestShards _strategy = new();

    // The projects of one worker its stub says; null where it says none. And what it was asked for them with.
    private string[]? _limited = [];
    private TestCommand? _workers;

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// vitest leaves untold whether a failed run's failure is its red tests' alone, whatever it ended with: it ends 1 where a
    /// test failed as where a coverage threshold was missed, and its report's success counts failed files and tests alone.
    /// </summary>
    /// <param name="exitCode">What vitest ended with; none where it ended otherwise.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(null)]
    public async Task Vitest_LeavesItUntold_WhetherAFailureIsItsRedTestsAlone(int? exitCode)
    {
        const string Untold = "vitest ends 1 where a test failed, as it does where a coverage threshold was missed or an error came outside its tests, and its report's success counts failed files and tests alone, so neither tells a run that failed by its red tests alone from one that failed beside them too";

        Assert.Equal((null, Untold, Untold), (((ITestShardStrategy)_strategy).Tells, _strategy.Untold, await ((ITestShardStrategy)_strategy).BeyondAsync(Shards.Ended(exitCode), TestContext.Current.CancellationToken)));
    }

    /// <summary>
    /// vitest is asked which it is before it is asked to list, and lists its files alone, by what the command chooses them
    /// by: each is a unit, named from where the tests start and given whole. Files no path chooses together are asked about
    /// no more.
    /// </summary>
    [Fact]
    public async Task Each_file_vitest_lists_is_a_unit()
    {
        var asked = new List<string>();
        var tests = Tests("npx|vitest|run|--project|web|--test-name-pattern=adds|src", Answering(asked, _ => ["src/a.test.ts", "src/b.test.ts"]));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(
            [("src/a.test.ts", "src/a.test.ts", Whole("src/a.test.ts"), null), ("src/b.test.ts", "src/b.test.ts", Whole("src/b.test.ts"), null)],
            listing.Units.Select(unit => (unit.Name, unit.Source, unit.Given, unit.Together)));
        Assert.Equal(
            ["npx vitest --version", "npx vitest list --project web --test-name-pattern=adds --filesOnly --json={list} src"],
            asked);
    }

    /// <summary>
    /// A path given to vitest may choose other files too, so those it may are asked about together, and each that is chosen
    /// is kept with it in one shard: one that a listing shows is not, as a project's own directory may have it, runs apart.
    /// </summary>
    [Theory]
    [InlineData("a.test.ts|sub/a.test.ts|x.test.ts|sub/x.test.ts", "a.test.ts+sub/a.test.ts x.test.ts+sub/x.test.ts")]
    [InlineData("a.test.ts|sub/a.test.ts|x.test.ts", "a.test.ts+sub/a.test.ts")]
    [InlineData("a.test.ts|x.test.ts", "")]
    public async Task Files_one_path_chooses_together_are_kept_together(string chosen, string together)
    {
        var asked = new List<string>();
        var tests = Tests(
            "node|node_modules/vitest/vitest.mjs",
            Answering(asked, given => given.Count == 0 ? ["a.test.ts", "sub/a.test.ts", "x.test.ts", "sub/x.test.ts", "one.test.ts"] : chosen.Split('|')));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(
            together.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            listing.Units.Where(unit => unit.Together is not null).GroupBy(unit => unit.Together).Select(group => string.Join('+', group.Select(unit => unit.Name))));
        Assert.Equal(
            [
                "node node_modules/vitest/vitest.mjs --version",
                "node node_modules/vitest/vitest.mjs list --filesOnly --json={list}",
                $"node node_modules/vitest/vitest.mjs list --filesOnly --json={{list}} {Whole("a.test.ts")} {Whole("x.test.ts")}",
            ],
            asked);
    }

    /// <summary>
    /// Each listing reads every file, so the files paths may choose are listed once, however many there are: given every
    /// such path where one command line holds them all, and otherwise not, each being kept with every file it may choose.
    /// </summary>
    [Theory]
    [InlineData(10, true)]
    [InlineData(2_000, false)]
    public async Task Files_paths_may_choose_are_listed_once_however_many(int pairs, bool fits)
    {
        var asked = new List<string>();
        var named = Enumerable.Range(0, pairs).Select(at => $"t{at}.test.ts").ToList();
        var tests = Tests("node|node_modules/vitest/vitest.mjs", Answering(asked, _ => named.SelectMany(name => (string[])[name, $"sub/{name}"])));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(
            named.Select(name => $"sub/{name}+{name}").Order(StringComparer.Ordinal),
            listing.Units.GroupBy(unit => unit.Together).Select(group => string.Join('+', group.Select(unit => unit.Name).Order(StringComparer.Ordinal))).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "node node_modules/vitest/vitest.mjs --version",
                "node node_modules/vitest/vitest.mjs list --filesOnly --json={list}",
                .. fits ? (string[])[$"node node_modules/vitest/vitest.mjs list --filesOnly --json={{list}} {string.Join(' ', named.Select(Whole))}"] : [],
            ],
            asked);
    }

    /// <summary>One whose use of a listing of files alone is not known is refused, and is asked for none: the first that is known lists its files.</summary>
    [Fact]
    public async Task One_before_3_is_refused_and_asked_for_no_list()
    {
        var asked = new List<string>();

        Assert.Equal(
            "vitest 2.1.9 is not known to list the files it would test and run none of them, and nothing else would show that its shards ran "
            + "every one: 3.0 is the first that is. No test was run. Update vitest, or run its tests without --shards.",
            await RefusedAsync(Answering(asked, _ => ["a.test.ts"], "vitest/2.1.9 linux-x64 node-v22.12.0")));
        Assert.Single(asked);

        var listing = await _strategy.ListAsync(
            Tests("npx|vitest|run", Answering(asked, _ => ["a.test.ts"], "npm notice\nvitest/3.0.0 win32-x64 node-v22.12.0\r\n")),
            TestContext.Current.CancellationToken);

        Assert.Equal(["a.test.ts"], listing.Units.Select(unit => unit.Name));
    }

    /// <summary>
    /// One that does not say which it is - which an older one, that would read <c>list</c> as a file and run its tests,
    /// need not - is asked nothing more, and one that lists nothing that reads is refused: neither is read as no tests.
    /// </summary>
    [Fact]
    public async Task One_that_does_not_say_which_it_is_or_list_its_files_is_refused()
    {
        var asked = new List<string>();

        Assert.Equal(
            "vitest did not say which version it is - it exited 0: vitest 4 - and an older one runs tests where it is asked to list them. No test was run.",
            await RefusedAsync(Answering(asked, _ => [], "vitest 4")));
        Assert.Single(asked);

        foreach (var written in (string?[])[null, "{}", "[{\"projectName\":\"a\"}]", "[{\"file\":\"a"])
        {
            Assert.Equal(
                "vitest could not list the files it would test as JSON: it exited 0 and said nothing. No test was run.",
                await RefusedAsync(new Answers((command, at) =>
                {
                    // Asked for its version, then for its projects' workers, which it does not say here, and then to list.
                    if (at == 2 && written is not null)
                    {
                        File.WriteAllText(ListOf(command), written);
                    }

                    return new ShardAnswer(0, at == 0 ? Version : string.Empty, string.Empty);
                })));
        }
    }

    /// <summary>Why listing the tests vitest started by <c>npx vitest</c> is refused, the refusal being the command's failure.</summary>
    private async Task<string> RefusedAsync(Answers answers)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("npx|vitest", answers), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        return refused.Message;
    }

    /// <summary>
    /// A shard runs its files once, whatever the command says of watching, by their whole paths in place of its own, and
    /// writes its JSON report beside every reporter the command names, the default one where it names none. A file the
    /// command names for every reporter is each one's still, by its name.
    /// </summary>
    [Theory]
    [InlineData("npx|vitest|src", "npx vitest run --outputFile.json={report} --reporter=default --reporter=json /a.ts /b.ts", "vitest.json")]
    [InlineData("vitest|run|-t|adds|--reporter|junit|--outputFile|{results}/r.xml", "vitest run -t adds --outputFile.junit={results}/r.xml --outputFile.json={report} --reporter=junit --reporter=json /a.ts /b.ts", "vitest.json")]
    [InlineData("vitest|--reporter=default|--reporter=json|--outputFile={results}/own.json", "vitest run --outputFile.json={results}/own.json --reporter=default --reporter=json /a.ts /b.ts", "own.json")]
    [InlineData("vitest|--reporters=json|--output-file.json|{results}/own.json", "vitest run --outputFile.json={results}/own.json --reporter=json /a.ts /b.ts", "own.json")]
    public void A_shards_files_are_given_whole_with_a_report_of_their_own(string command, string given, string report)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("/a.ts"), Unit("/b.ts")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, report), run.Report);
        Assert.Equal(
            given.Replace("{report}", run.Report, StringComparison.Ordinal).Replace("{results}", run.Results, StringComparison.Ordinal),
            Line(run.Command));
    }

    /// <summary>Files kept together are in one run, however many runs the rest of the shard's take.</summary>
    [Fact]
    public void Files_kept_together_are_given_to_one_run()
    {
        var tests = Tests("npx|vitest");
        IReadOnlyList<TestUnit> units = [.. Enumerable.Range(0, 300).Select(at => Unit($"/app/{at:D4}/{new string('x', 60)}.ts") with { Together = at % 150 == 0 ? "both" : null })];
        var runs = _strategy.Give(tests, new TestListing([]), units, Shards.Next(tests));

        Assert.InRange(runs.Count, 4, 8);
        Assert.Equal(units.Select(unit => unit.Given).Order(StringComparer.Ordinal), runs.SelectMany(Files).Order(StringComparer.Ordinal));
        Assert.Single(runs, run => Files(run).Contains(units[0].Given) && Files(run).Contains(units[150].Given));

        static IEnumerable<string?> Files(ShardRun run) => run.Command.Arguments.Where(argument => argument.StartsWith("/app/", StringComparison.Ordinal));
    }

    /// <summary>
    /// What has vitest split again, not end, run something else or a part of a file is refused before anything is built, and so
    /// is a report each shard would write over, and a lone <c>--</c>, after which vitest takes no word for a file to test.
    /// </summary>
    [Theory]
    [InlineData("vitest|--shard|1/2", "its args give '--shard', which splits its tests again in each shard")]
    [InlineData("vitest|-w", "its args give '-w', with which it does not end")]
    [InlineData("vitest|--ui", "its args give '--ui', with which it does not end")]
    [InlineData("vitest|--merge-reports", "its args give '--mergeReports', with which it runs no test")]
    [InlineData("vitest|bench", "its args have vitest run 'bench', and not its tests alone: give 'run'")]
    [InlineData("vitest|related|a.ts", "its args have vitest run 'related', and not its tests alone: give 'run'")]
    [InlineData("vitest|run|a.test.ts:12", "its args name a line of a file, 'a.test.ts:12', and a shard is given whole files")]
    [InlineData("vitest|run|--|src", "its args give '--', after which vitest takes no word for a file to test, and what it does with them is not read here")]
    [InlineData("vitest|--reporter=json|--outputFile=r.json", "its args write a report to 'r.json', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("vitest|--coverage|false", "its args give '--coverage false', and nothing says whether that is an option and its value or a test beside it: join the two with '=', or give the test first")]
    [InlineData("vitest|--reporter=junit|--outputFile=r.xml", "its args write a report to 'r.xml', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("vitest|run|bench", null)]
    [InlineData("vitest|--reporter=default|--outputFile=r.json", null)]
    [InlineData("vitest|run|--coverage|--no-file-parallelism|--coverage.reporter=text|-t|adds|src", null)]
    public void What_vitest_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>A report is each shard's own where vitest reads its path, against the root the command names.</summary>
    [Fact]
    public void A_reports_path_is_read_against_the_root()
    {
        var tests = Tests("vitest|--root|web|--reporter=json|--outputFile=../results/listing/r.json");

        Assert.Null(_strategy.Problem(tests));
        Assert.Equal(
            Path.Combine(tests.Results, "r.json"),
            Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("/a.ts")], () => new ShardRun(tests.Command, tests.Results))).Report);
        Assert.NotNull(_strategy.Problem(Tests("vitest|--reporter=json|--outputFile=../results/listing/r.json")));
    }

    /// <summary>A test was listed as the file that holds it.</summary>
    [Fact]
    public void A_test_was_listed_as_its_file()
        => Assert.Equal(["src/a.test.ts"], _strategy.ListedAs(new ReportedTest("adds", null, 1) { Source = "src/a.test.ts" }));

    /// <inheritdoc/>
    /// <remarks>
    /// vitest lists the fixture's Vue project as its capture shows (<c>vue-list.json</c>, of where the project stood), below
    /// where the project is.
    /// </remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
    {
        const string Stood = "D:/a/app/app/";

        AffectedProjects.CopyTo(AffectedProjects.Folder(nameof(VitestShards)), _temp);

        var listed = JsonDepth.ParseDocument(ShardFixtures.Text("vitest", "vue-list.json"));
        var files = listed.RootElement.EnumerateArray().Select(file => file.GetProperty("file").GetString()![Stood.Length..]).ToList();

        return _strategy.ListAsync(Tests("npx|vitest|run", Answering([], _ => files)), cancellationToken);
    }

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(VitestShards));

    private static TestUnit Unit(string path) => new(path, []) { Source = path, Given = path };

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>Where a listing is asked to be written.</summary>
    private static string ListOf(TestCommand command) => command.Arguments.Single(argument => argument.StartsWith("--json=", StringComparison.Ordinal))["--json=".Length..];

    private string Whole(string file) => _temp.Combine(file).Replace('\\', '/');

    /// <summary>Says its version, and lists the files it is told to of those it is given; every command is kept, with where its listing goes taken out.</summary>
    private Answers Answering(List<string> asked, Func<IReadOnlyList<string>, IEnumerable<string>> lists, string version = Version)
        => new((command, at) =>
        {
            if (at == 0)
            {
                asked.Add(Line(command));
                return new ShardAnswer(0, version, string.Empty);
            }

            if (command.Environment.TryGetValue(ShardReporters.ReportVariable, out var workers))
            {
                _workers = command;

                if (_limited is not null)
                {
                    File.WriteAllText(workers!, JsonSerializer.Serialize(_limited));
                }

                return new ShardAnswer(0, string.Empty, string.Empty);
            }

            var list = ListOf(command);
            IReadOnlyList<string> given = [.. command.Arguments.SkipWhile(argument => argument != $"--json={list}").Skip(1).Where(Path.IsPathRooted)];

            asked.Add(Line(command).Replace(list, "{list}", StringComparison.Ordinal));
            File.WriteAllText(list, JsonSerializer.Serialize(lists(given).Select(file => new { file = Whole(file), projectName = "web" })));
            return new ShardAnswer(0, string.Empty, string.Empty);
        });

    /// <summary>
    /// No two shards run at once where the command has its runner run its files one at a time, which is its author's word for tests
    /// that never run beside each other. One that says nothing of it, or how many at once, has them run beside each other.
    /// </summary>
    /// <param name="command">The leg's command.</param>
    /// <param name="told">What of it says so; <see langword="null"/> where nothing does.</param>
    [Theory]
    [InlineData("vitest|run", null)]
    [InlineData("vitest|run|--no-file-parallelism", "--no-file-parallelism")]
    [InlineData("vitest|run|--fileParallelism=false", "--fileParallelism=false")]
    [InlineData("vitest|run|--file-parallelism", null)]
    [InlineData("vitest|run|--maxWorkers=1", "--maxWorkers=1")]
    [InlineData("vitest|run|--max-workers|4", null)]
    public async Task ACommandToldToRunItsFilesOneAtATime_HasItsShardsRunSo(string command, string? told)
    {
        _temp.WriteFile("a.test.js", string.Empty);

        var listing = await new VitestShards().ListAsync(Tests(command, Answering([], _ => ["a.test.js"])), TestContext.Current.CancellationToken);

        Assert.Equal(told is null ? null : $"its command gives '{told}', which has its tests run one at a time", listing.OneAtATime);
    }

    /// <summary>
    /// The files of a project vitest gives one worker run with nothing beside them, as vitest runs them, whatever of its
    /// configuration says so: a run of no file has the harness's reporter handed each project as vitest resolved it, on a machine
    /// of many processors. Where it says nothing, or vitest is one whose pools each had options for it, no two shards run at once.
    /// </summary>
    /// <param name="limited">The project of one worker; <see langword="null"/> where nothing is said.</param>
    /// <param name="version">Which vitest it is.</param>
    /// <param name="alone">Whether its files run with nothing beside them.</param>
    /// <param name="told">Why no two shards run at once.</param>
    [Theory]
    [InlineData("web", "vitest/5.1.2 linux-x64 node-v22.12.0", true, null)]
    [InlineData("other", "vitest/4.0.0 linux-x64 node-v22.12.0", false, null)]
    [InlineData(null, "vitest/5.1.2 linux-x64 node-v22.12.0", false, "which of its projects vitest gives one worker could not be asked")]
    [InlineData("web", "vitest/3.2.4 linux-x64 node-v22.12.0", false, "vitest 3.2.4 has options of each of its pools that run its files one at a time, which are not read: 4.0 is the first with one for all")]
    public async Task AProjectOfOneWorker_HasItsFilesRunBesideNothing(string? limited, string version, bool alone, string? told)
    {
        _limited = limited is null ? null : [limited];

        var listing = await _strategy.ListAsync(Tests("vitest|run|--reporter=dot|--coverage|--project|web|src", Answering([], _ => ["src/a.test.js", "src/b.test.js"], version)), TestContext.Current.CancellationToken);

        Assert.Equal((alone, alone, told), (listing.Units[0].Alone, listing.Units[1].Alone, listing.OneAtATime));

        if (_workers is { } asked)
        {
            var written = asked.Environment[ShardReporters.ReportVariable]!;

            Assert.Equal(["vitest", "run", "--project", "web"], [asked.Program, .. asked.Arguments.Take(3)]);
            Assert.Equal(["--passWithNoTests", "--coverage.enabled=false", written], asked.Arguments.TakeLast(3));
            Assert.Equal(ShardReporters.TextOf(ShardReporters.VitestWorkers), File.ReadAllText(asked.Arguments[^4]["--reporter=".Length..]));
            Assert.Contains("node-processors.cjs", asked.Environment["NODE_OPTIONS"], StringComparison.Ordinal);
        }

        Assert.Equal(version.StartsWith("vitest/3", StringComparison.Ordinal), _workers is null);
    }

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
