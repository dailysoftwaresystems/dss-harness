using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// jest's tests in shards, each source file a unit: listed by its <c>--listTests</c>, given by their paths under
/// <c>--runTestsByPath</c>, and read back from its JSON report.
/// </summary>
/// <remarks>
/// Read from the documentation and the source of jest 30.5.2, and the documentation of 29.7; what 30.5.2 lists and
/// reports of a project's whole run was measured, on Node.js 22.12.0, and the rest was not. A path given to jest is a
/// regular expression whose case is ignored, found anywhere in a file's path, and one that is no expression has it run
/// every test; <c>--runTestsByPath</c> takes each as the path it is, of the files its configuration holds, and passes
/// over any other without a word, which is caught by what it reports. It reads no file of them. One that begins with
/// <c>-</c> or <c>@</c> is given from <c>./</c>, which it resolves to the same file (<c>findTestsByPaths</c>): a lone
/// <c>--</c> is not relied on, which a package manager that starts jest may take for its own. What chooses tests by
/// what changed, or by what they import, is asked before the paths and has them passed over. A listing keeps what the
/// command's own paths, its filter module and its projects choose, and jest 30 writes one to <c>--outputFile</c>. A
/// file that two projects hold is listed once, and reported by each.
/// </remarks>
public sealed class JestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "jest.json";

    private const string List = "--listTests";
    private const string Json = "--json";
    private const string ByPath = "--runTestsByPath";
    private const string Report = "--outputFile";

    private static readonly string[] Modules = ["node_modules/jest/bin/jest.js", "node_modules/jest-cli/bin/jest.js", "node_modules/.bin/jest"];

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set(
            "--cacheDirectory --changedSince --collectCoverageFrom --config -c --coverageDirectory --coverageProvider --coverageThreshold --env "
            + "--filter --globals --globalSetup --globalTeardown --haste --maxConcurrency --maxWorkers -w --moduleNameMapper --notifyMode "
            + "--openHandlesTimeout --outputFile --preset --prettierPath --resolver --rootDir --runner --seed --shard --testEnvironment "
            + "--testEnvironmentOptions --testFailureExitCode --testNamePattern -t --testPathPattern --testResultsProcessor --testRunner "
            + "--testSequencer --testTimeout --transform --workerGracefulExitTimeout --workerIdleMemoryLimit"),
        Flags = RunnerOptions.Set(
            "--all --automock --bail -b --cache --changedFilesWithAncestor --ci --clearCache --clearMocks --collectCoverage --collectTests "
            + "--color --colors --coverage --debug --detectLeaks --detectOpenHandles --errorOnDeprecated --expand -e --findRelatedTests "
            + "--forceExit --injectGlobals --json --lastCommit --listTests --logHeapUsage --noStackTrace --notify --onlyChanged -o "
            + "--onlyFailures -f --passWithNoTests --randomize --resetMocks --resetModules --restoreMocks --runInBand -i --runTestsByPath "
            + "--showConfig --showSeed --silent --skipFilter --testLocationInResults --updateSnapshot -u --useStderr --verbose "
            + "--waitForUnhandledRejections --watch --watchAll --watchman --workerThreads"),
        Lists = RunnerOptions.Set(
            "--coveragePathIgnorePatterns --coverageReporters --ignoreProjects --moduleDirectories --moduleFileExtensions "
            + "--modulePathIgnorePatterns --modulePaths --projects --reporters --roots --selectProjects --setupFiles --setupFilesAfterEnv "
            + "--snapshotSerializers --testMatch --testPathIgnorePatterns --testPathPatterns --testRegex --transformIgnorePatterns "
            + "--unmockedModulePathPatterns --watchPathIgnorePatterns"),
        Named = RunnerOptions.Camel,
        Place = TargetPlace.Path,
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--shard"] = "which splits its tests again in each shard",
        ["--onlyFailures"] = FailedLast,
        ["-f"] = FailedLast,
        ["--onlyChanged"] = Passed,
        ["-o"] = Passed,
        ["--changedSince"] = Passed,
        ["--changedFilesWithAncestor"] = Passed,
        ["--lastCommit"] = Passed,
        ["--findRelatedTests"] = Passed,
        ["--watch"] = Waits,
        ["--watchAll"] = Waits,
    };

    private const string FailedLast = "with which it runs the tests that failed last, as the shards beside it write them";
    private const string Passed = "with which jest passes over the files each shard is given";
    private const string Waits = "with which it does not end";

    /// <inheritdoc/>
    public string Runner => "jest";

    /// <inheritdoc/>
    public string? TakesWhole => "jest is given files here, never one test of them";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Jest];

    /// <inheritdoc/>
    /// <remarks>Each unit of its file: its units are the files of its tests (<see cref="SourceFiles.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <inheritdoc/>
    /// <remarks>A unit that names no file (<see cref="SourceFiles.MayHold"/>): a test whose file no unit is, no unit holds.</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => SourceFiles.MayHold(listing);

    /// <inheritdoc/>
    public string? Untold => "jest ends with one code wherever its run failed, and its report says that as one success, false wherever a test failed, so neither tells a run that failed by its red tests alone from one that failed beside them too";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return StartOf(tests, tests.Command) is not null;
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var words = Options.Read(start.Own);

        return start.Problem
            ?? words.UnclearProblem
            ?? words.Refused(Refused)
            ?? words.Values(Report).Select(report => ShardReports.Apart(tests, report)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var asked = Options.Read(start.Own).With([List, Json], null, List, Json, Report);
        var answer = await tests.Ask(start.Giving(tests.Command, asked), cancellationToken).ConfigureAwait(false);

        // What a configuration prints, or a package manager, is beside the one line jest writes its list on.
        var lists = Processes.LineSplitter.LinesOf(answer.Output).Select(PathsOf).OfType<IReadOnlyList<string>>().ToList();

        return answer.ExitCode == 0 && lists is [var paths]
            ? new TestListing(new SourceFiles(tests.Files, tests.Start).Units(paths))
            {
                OneAtATime = OneWorker.Of(Options.Read(start.Own), ["--maxWorkers", "-w"], ["--runInBand", "-i"]) ?? await ConfiguredAsync(tests, start, cancellationToken).ConfigureAwait(false),
            }
            : throw new HarnessException(
                HarnessExit.CommandFailed,
                "jest did not list the files it would test as one line of JSON"
                + $"{(answer.ExitCode == 0 ? $", but {lists.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : string.Empty)}: {answer.Said}. No test was run.");
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        return GivenText.Runs(
            Runner,
            units,
            unit => Options.Placed(unit.Given!),
            GivenText.RoomOf(tests.Command, StartOf(tests, tests.Command)!.ByShell),
            paths =>
            {
                var run = next();
                var start = StartOf(tests, run.Command)!;
                var words = Options.Read(start.Own);
                var report = words.Values(Report).LastOrDefault() ?? Path.Combine(run.Results, ReportName);

                return run with
                {
                    Command = start.Giving(run.Command, words.With([$"{Report}={report}", Json, ByPath], paths, Report, Json, ByPath)),
                    Report = ShardReports.At(tests, report),
                };
            });
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => SourceFiles.ListedAs(test);

    /// <summary>
    /// How <paramref name="command"/> starts jest, read in <paramref name="tree"/>; null where it does not, or not so
    /// that it is known: what a filter's units are given as, and what it is given already, is told by it
    /// (<see cref="FilterUnits"/>).
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => RunnerStart.OfNode(tree, command, "jest", Modules);

    private static RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfNode(tests, command, "jest", Modules);

    /// <summary>
    /// Why no two shards run at once by jest's configuration, whatever form it is in: jest says it as it has resolved it, on a
    /// machine of many processors (<see cref="ShardReporters.ManyProcessors"/>). One worker is the author's word; and a
    /// runner of a project's own may say it is serial, which only its code tells. <see langword="null"/> where neither is so.
    /// </summary>
    private static async Task<string?> ConfiguredAsync(SplitTests tests, RunnerStart start, CancellationToken cancellationToken)
    {
        const string Own = "jest-runner";

        var asked = start.Giving(tests.Command, Options.Read(start.Own).With(["--showConfig"], null, List, Json, Report));
        var answer = await tests.Ask(ShardReporters.ManyProcessors(tests, asked, cancellationToken), cancellationToken).ConfigureAwait(false);

        // What a package manager prints, or a configuration, is around the one object, whose braces stand alone on their lines.
        var lines = Processes.LineSplitter.LinesOf(answer.Output).ToList();
        var (from, to) = (lines.IndexOf("{"), lines.LastIndexOf("}"));

        try
        {
            if (answer.ExitCode == 0 && from >= 0 && to > from && JsonDepth.ParseNode(string.Join('\n', lines[from..(to + 1)]), JsonDepth.LastStands) is JsonObject said
                && ResultFiles.Member(ResultFiles.Member(said, "globalConfig"), "maxWorkers") is JsonValue workers && workers.TryGetValue(out int most) && ResultFiles.Member(said, "configs") is JsonArray configs)
            {
                return most == 1 ? "its configuration gives jest one worker, which runs its files one at a time"
                    : configs.Select(config => ResultFiles.TextOf(ResultFiles.Member(config, "runner"))).OfType<string>().FirstOrDefault(runner => !runner.Split('/', '\\').Contains(Own, StringComparer.Ordinal)) is { } runner
                        ? $"its configuration has jest run files by '{runner}', which may run them one at a time and says so in its code alone"
                        : null;
            }
        }
        catch (JsonException)
        {
            // No configuration of jest's: said below.
        }

        return "how many workers jest's configuration gives it could not be asked";
    }

    /// <summary>The paths <paramref name="line"/> lists; null where it is no list of them.</summary>
    private static IReadOnlyList<string>? PathsOf(string line)
    {
        if (!line.StartsWith('['))
        {
            return null;
        }

        try
        {
            return JsonDepth.ParseNode(line, JsonDepth.LastStands) is JsonArray listed && listed.Select(ResultFiles.TextOf).ToList() is var paths && paths.TrueForAll(path => path is not null)
                ? [.. paths.OfType<string>()]
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
