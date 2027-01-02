using System.Text.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How jest's tests are listed, given and reported, as its documentation and the source of 30.5.2 say; what its captures
/// hold is in <see cref="ShardCapturesTests"/>.
/// </summary>
public sealed class JestShardsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly JestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// jest leaves untold whether a failed run's failure is its red tests' alone, whatever it ended with: it ends with one
    /// code wherever its run failed, and its report's success is false wherever a test failed.
    /// </summary>
    /// <param name="exitCode">What jest ended with; none where it ended otherwise.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public async Task Jest_LeavesItUntold_WhetherAFailureIsItsRedTestsAlone(int? exitCode)
    {
        const string Untold = "jest ends with one code wherever its run failed, and its report says that as one success, false wherever a test failed, so neither tells a run that failed by its red tests alone from one that failed beside them too";

        Assert.Equal((null, Untold, Untold), (((ITestShardStrategy)_strategy).Tells, _strategy.Untold, await ((ITestShardStrategy)_strategy).BeyondAsync(Shards.Ended(exitCode), TestContext.Current.CancellationToken)));
    }

    /// <summary>
    /// Each file jest lists is a unit, named from where the tests start and given as jest wrote it, whatever its
    /// configuration prints beside the list. What chooses files is asked too, and the command's own report is not written.
    /// </summary>
    [Fact]
    public async Task Each_file_jest_lists_is_a_unit()
    {
        IReadOnlyList<string> paths = [_temp.Combine("src", "a.test.js"), _temp.Combine("b (x).test.js")];
        var answers = new Answers((_, _) => new ShardAnswer(0, $"Determining...\n{JsonSerializer.Serialize(paths)}\r\nDone in 1s\n[not a list\n", "a warning"));
        var tests = Tests("npx|jest|--ci|-t|adds|src|--outputFile={results}/own.json", answers);
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(
            [("src/a.test.js", "src/a.test.js", paths[0]), ("b (x).test.js", "b (x).test.js", paths[1])],
            listing.Units.Select(unit => (unit.Name, unit.Source, unit.Given)));
        Assert.All(listing.Units, unit => Assert.Empty(unit.Tests));
        Assert.Equal(["npx jest --ci -t adds --listTests --json src", "npx jest --ci -t adds --showConfig src"], answers.Asked.Select(Line));
    }

    /// <summary>No file listed is no unit, and what is no one list of paths is refused with what jest said: it is never read as none.</summary>
    [Theory]
    [InlineData(0, "[]\n", null)]
    [InlineData(1, "[]\n", ": it exited 1: []")]
    [InlineData(0, "/app/a.test.js\n", ", but 0: it exited 0: /app/a.test.js")]
    [InlineData(0, "[\"a\"]\n[\"b\"]\n", ", but 2: it exited 0: [\"a\"]")]
    [InlineData(0, "[1]\n", ", but 0: it exited 0: [1]")]
    public async Task A_listing_that_is_no_one_list_is_refused(int exit, string output, string? said)
    {
        var tests = Tests("jest", new Answers((_, _) => new ShardAnswer(exit, output, string.Empty)));

        if (said is null)
        {
            Assert.Empty((await _strategy.ListAsync(tests, TestContext.Current.CancellationToken))!.Units);
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed, $"jest did not list the files it would test as one line of JSON{said}. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// The files a shard is dealt are given by their paths, which jest takes as they are, in place of what the command
    /// chooses files by, and its JSON report is the run's own: where the command writes one, or among its results.
    /// </summary>
    [Theory]
    [InlineData("node|node_modules/jest/bin/jest.js|--ci|-t|adds|src", "node node_modules/jest/bin/jest.js --ci -t adds --outputFile={report} --json --runTestsByPath /a.js /b c.js", "jest.json")]
    [InlineData("jest|--outputFile|{results}/own.json|--json", "jest --outputFile={results}/own.json --json --runTestsByPath /a.js /b c.js", "own.json")]
    [InlineData("jest|--runTestsByPath|--json|/c.js", "jest --outputFile={report} --json --runTestsByPath /a.js /b c.js", "jest.json")]
    public void A_shards_files_are_given_by_their_paths(string command, string given, string report)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("/a.js"), Unit("/b c.js")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, report), run.Report);
        Assert.Equal(
            given.Replace("{report}", run.Report, StringComparison.Ordinal).Replace("{results}", run.Results, StringComparison.Ordinal),
            Line(run.Command));
    }

    /// <summary>Files one line does not hold are given to several runs of one shard, each once and in order, and each run has a report of its own.</summary>
    [Fact]
    public void Files_one_line_does_not_hold_are_given_to_several_runs()
    {
        var tests = Tests("npx|jest");
        IReadOnlyList<TestUnit> units = [.. Enumerable.Range(0, 400).Select(at => Unit($"/app/{at:D4}/{new string('x', 60)}.test.js"))];
        var runs = _strategy.Give(tests, new TestListing([]), units, Shards.Next(tests));

        Assert.InRange(runs.Count, 5, 10);
        Assert.Equal(units.Select(unit => unit.Given), runs.SelectMany(run => run.Command.Arguments.SkipWhile(argument => argument != "--runTestsByPath").Skip(1)));
        Assert.All(runs, run => Assert.InRange(Line(run.Command).Length, 1, GivenText.LongestForAShell + 500));
        Assert.Equal(runs.Count, runs.Select(run => run.Report).Distinct().Count());
    }

    /// <summary>
    /// What has jest pass over the files it is given, choose among them again, or never end is refused before anything is
    /// built, in either spelling of it, and so is a report each shard would write over. Anything else is not.
    /// </summary>
    [Theory]
    [InlineData("jest|--shard=1/2", "its args give '--shard', which splits its tests again in each shard")]
    [InlineData("jest|-o", "its args give '-o', with which jest passes over the files each shard is given")]
    [InlineData("jest|--only-changed", "its args give '--onlyChanged', with which jest passes over the files each shard is given")]
    [InlineData("jest|--changedSince|main", "its args give '--changedSince', with which jest passes over the files each shard is given")]
    [InlineData("jest|--findRelatedTests|a.js", "its args give '--findRelatedTests', with which jest passes over the files each shard is given")]
    [InlineData("jest|-if", "its args give '-f', with which it runs the tests that failed last, as the shards beside it write them")]
    [InlineData("jest|--watchAll", "its args give '--watchAll', with which it does not end")]
    [InlineData("jest|--json|--outputFile|r.json", "its args write a report to 'r.json', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("jest|--unheard-of|x", "its args give '--unheard-of x', and nothing says whether that is an option and its value or a test beside it: join the two with '=', or give the test first")]
    [InlineData("jest|--ci|-t|adds|--bail|--coverage|--selectProjects|a|b|--no-cache|src", null)]
    [InlineData("jest|--outputFile={results}/r.json|--json", null)]
    public void What_jest_would_choose_by_again_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>A test was listed as the file that holds it, and so was the file's own loading.</summary>
    [Fact]
    public void A_test_was_listed_as_its_file()
        => Assert.Equal(["src/a.test.js"], _strategy.ListedAs(new ReportedTest("adds", null, 1) { Source = "src/a.test.js" }));

    private static TestUnit Unit(string path) => new(path, []) { Source = path, Given = path };

    private static string Line(DssHarness.Core.Testing.TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>
    /// No two shards run at once where the command has its runner run its files one at a time, which is its author's word for tests
    /// that never run beside each other. One that says nothing of it, or how many at once, has them run beside each other.
    /// </summary>
    /// <param name="command">The leg's command.</param>
    /// <param name="told">What of it says so; <see langword="null"/> where nothing does.</param>
    [Theory]
    [InlineData("jest", null)]
    [InlineData("jest|--runInBand", "--runInBand")]
    [InlineData("jest|-i", "-i")]
    [InlineData("jest|--run-in-band", "--run-in-band")]
    [InlineData("jest|--runInBand=false", null)]
    [InlineData("jest|--maxWorkers=1", "--maxWorkers=1")]
    [InlineData("jest|-w|1", "-w 1")]
    [InlineData("jest|--maxWorkers|4", null)]
    [InlineData("jest|--maxWorkers=50%", null)]
    public async Task ACommandToldToRunItsFilesOneAtATime_HasItsShardsRunSo(string command, string? told)
    {
        var listing = await new JestShards().ListAsync(Tests(command, Configured(4, "/app/node_modules/jest-runner/build/index.js")), TestContext.Current.CancellationToken);

        Assert.Equal(told is null ? null : $"its command gives '{told}', which has its tests run one at a time", listing.OneAtATime);
    }

    /// <summary>
    /// No two shards run at once where jest's configuration gives it one worker, as jest says it once it has resolved it - on a
    /// machine of many processors, which its Node.js is told beside the options it is given already -; nor where a project's
    /// files are run by a runner that is not jest's, or jest says no configuration.
    /// </summary>
    /// <param name="workers">How many workers it says; none where it says no configuration.</param>
    /// <param name="runner">What runs a project's files.</param>
    /// <param name="told">Why no two shards run at once.</param>
    [Theory]
    [InlineData(999, "/app/node_modules/jest-runner/build/index.js", null)]
    [InlineData(999, "C:\\app\\node_modules\\jest-runner\\build\\index.js", null)]
    [InlineData(1, "/app/node_modules/jest-runner/build/index.js", "its configuration gives jest one worker, which runs its files one at a time")]
    [InlineData(999, "/app/node_modules/jest-serial-runner/index.js", "its configuration has jest run files by '/app/node_modules/jest-serial-runner/index.js', which may run them one at a time and says so in its code alone")]
    [InlineData(null, "", "how many workers jest's configuration gives it could not be asked")]
    public async Task AConfigurationOfOneWorker_HasItsShardsRunOneAtATime(int? workers, string runner, string? told)
    {
        var answers = Configured(workers, runner);
        var tests = Tests("jest", answers) with { Variable = name => name == "NODE_OPTIONS" ? "--no-warnings" : null };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var options = answers.Asked[^1].Environment["NODE_OPTIONS"]!;

        Assert.Equal(told, listing.OneAtATime);
        Assert.StartsWith("--no-warnings --require \"", options, StringComparison.Ordinal);
        Assert.Equal(
            ShardReporters.TextOf(ShardReporters.NodeProcessors),
            File.ReadAllText(options["--no-warnings --require \"".Length..^1].Replace(@"\\", @"\", StringComparison.Ordinal)));
    }

    /// <summary>Lists one file, and says a configuration of <paramref name="workers"/> as jest does, between what a package manager prints.</summary>
    private static Answers Configured(int? workers, string runner)
        => new((command, _) => new ShardAnswer(
            0,
            !command.Arguments.Contains("--showConfig") ? "[\"/a.test.js\"]\n"
                : workers is null ? "nothing\n"
                : $"> jest\n{{\n  \"configs\": [ {{ \"runner\": {JsonSerializer.Serialize(runner)} }} ],\n  \"globalConfig\": {{ \"maxWorkers\": {workers} }}\n}}\nDone\n",
            string.Empty));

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
