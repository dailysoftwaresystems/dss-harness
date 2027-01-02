using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// vitest's tests in shards, each source file a unit: listed by its <c>list --filesOnly</c>, given by their whole paths, and
/// read back from its JSON report. One before 3.0 is refused: nothing would show that its shards ran every file.
/// </summary>
/// <remarks>
/// <para>
/// Read from the source of vitest 4.1.12, and of 3.0.0's command line. Measured with 4.1.12: what it says of its version,
/// its listing of every file and of those one path chooses, and its report (<c>fixtures/shards/vitest</c>); not its tests
/// in shards, nor 3.0.0. <c>list --filesOnly</c> runs no test and loads no test's file. A vitest that has no <c>list</c> would read the word as a file to test, and run it, so one is
/// first asked which it is. 3.0.0 is the first whose use of <c>--filesOnly</c> was read; 2.1.0 declares it.
/// </para>
/// <para>
/// A path given to vitest chooses every file whose own begins with it, or, below the directory its project is read from,
/// holds it, whatever its case; it reads no file of them, and takes them no other way. One that begins with <c>-</c> or
/// <c>@</c> is given from <c>./</c>, which it reads against the same directory. A lone <c>--</c> ends what it takes for a
/// file to test (its parser, <c>cac</c>, puts every word after it apart), so a command that gives one is refused: what
/// follows it is not read here. Files that are chosen together are
/// kept together: those that a path may choose (<see cref="PartsOfPaths"/>), where the one listing given every such path
/// has them, or each that it may, where one command line holds no such listing: a listing reads every file, and more than
/// one would read them all again for each. Of several projects that hold a file, each runs and reports it.
/// </para>
/// <para>
/// A reporter given on its command line replaces every one its configuration names, though one of the same name keeps its
/// options there, an <c>outputFile</c> among them; where that names the JSON report's file, no shard's report is found, and
/// each is red. An <c>--outputFile</c> that names no reporter is every reporter's, and is given to each by its name here.
/// </para>
/// </remarks>
public sealed class VitestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "vitest.json";

    /// <summary>What a listing is written to, below its results directory.</summary>
    private const string ListName = "vitest-list.json";

    /// <summary>What the projects of one worker are written to, below its results directory: a name no test's file has, given too as the path of the one file its run is of.</summary>
    private const string WorkersName = "vitest-workers.json";

    private const string Run = "run";
    private const string Reporter = "--reporter";
    private const string Output = "--outputFile";
    private const string JsonOutput = "--outputFile.json";
    private const string Json = "json";

    /// <summary>The first vitest whose listing of files alone is known to run none of them.</summary>
    private static readonly Version ListsFiles = new(3, 0);

    /// <summary>The first vitest whose every way to say one worker is one number of each project: before it, each of its pools had options of its own for it.</summary>
    private static readonly Version SaysWorkers = new(4, 0);

    private static readonly Regex VersionLine = LinearRegex.Compile(@"(^|\s)vitest/(?<version>\d+\.\d+\.\d+)");

    private static readonly Regex OfALine = LinearRegex.Compile(@":\d+(-\d+)?\z");

    private static readonly string[] Modules = ["node_modules/vitest/vitest.mjs", "node_modules/.bin/vitest"];

    /// <summary>What vitest reads the first of its words as, where it is one of them, and not as a file to test.</summary>
    private static readonly IReadOnlySet<string> Commands = RunnerOptions.Set("run related watch dev bench init list complete");

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set(
            "--root -r --config -c --update -u --testNamePattern -t --dir --api --silent --attachmentsDir --bail --browser --changed "
            + "--configLoader --diff --environment --exclude --execArgv --experimental --hookTimeout --inspect --inspectBrk --listTags "
            + "--maxConcurrency --maxWorkers --mergeReports --mode --outputFile --outputFile.json --outputFile.junit --outputFile.html "
            + "--pool --project --reporter --reporters --retry --sequence --shard --slowTestThreshold --tagsFilter --teardownTimeout "
            + "--testTimeout --vmMemoryLimit --minWorkers --workspace"),
        Flags = RunnerOptions.Set(
            "--watch -w --ui --open --coverage --typecheck --cache --expect --allowOnly --clearCache --clearScreen --color "
            + "--dangerouslyIgnoreUnhandledErrors --detectAsyncLeaks --disableConsoleIntercept --dom --expandSnapshotDiff "
            + "--fileParallelism --globals --hideSkippedTests --includeTaskLocation --isolate --logHeapUsage --passWithNoTests "
            + "--printConsoleTrace --run --standalone --strictTags --coverage.enabled --browser.headless"),
        Named = Camel,
        Place = TargetPlace.Path,
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--shard"] = "which splits its tests again in each shard",
        ["--watch"] = Waits,
        ["-w"] = Waits,
        ["--ui"] = Waits,
        ["--standalone"] = Waits,
        ["--mergeReports"] = "with which it runs no test",
    };

    private const string Waits = "with which it does not end";

    /// <inheritdoc/>
    public string Runner => "vitest";

    /// <inheritdoc/>
    public string? TakesWhole => "vitest is given files here, never one test of them";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Vitest];

    /// <inheritdoc/>
    /// <remarks>Each unit of its file: its units are the files of its tests (<see cref="SourceFiles.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <inheritdoc/>
    /// <remarks>A unit that names no file (<see cref="SourceFiles.MayHold"/>): a test whose file no unit is, no unit holds.</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => SourceFiles.MayHold(listing);

    /// <inheritdoc/>
    /// <remarks>Read of vitest 4.1.12's code: its report's <c>success</c> is that it found files and none of them, nor of their tests, failed; it ends 1 by that, by a coverage threshold missed, by an error outside its tests and by the bound on its imports.</remarks>
    public string? Untold => "vitest ends 1 where a test failed, as it does where a coverage threshold was missed or an error came outside its tests, and its report's success counts failed files and tests alone, so neither tells a run that failed by its red tests alone from one that failed beside them too";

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
        var (command, files) = TargetsOf(words);

        return start.Problem
            ?? words.UnclearProblem
            ?? (words.Ended ? $"its args give '{RunnerOptions.Ends}', after which vitest takes no word for a file to test, and what it does with them is not read here" : null)
            ?? words.Refused(Refused)
            ?? (command is null or Run ? null : $"its args have vitest run '{command}', and not its tests alone: give '{Run}'")
            ?? (files.FirstOrDefault(file => OfALine.IsMatch(file)) is { } line ? $"its args name a line of a file, '{line}', and a shard is given whole files" : null)
            ?? OutputsOf(words)
                .Select(output => ShardReports.Apart(tests, output.Path, RootOf(words)))
                .FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var words = Options.Read(start.Own);

        if (await VersionAsync(tests, start, cancellationToken).ConfigureAwait(false) is var version && version < ListsFiles)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"vitest {version} is not known to list the files it would test and run none of them, and nothing else would show that its shards "
                + $"ran every one: {ListsFiles} is the first that is. No test was run. Update vitest, or run its tests without {ShardSplit.ShardsOption}.");
        }

        var told = OneWorker.Of(words, ["--maxWorkers"], ["--no-file-parallelism", "--no-fileParallelism"], ["--fileParallelism"]);
        (IReadOnlySet<string> limited, string? untold) = told is not null ? (new HashSet<string>(), null)
            : version < SaysWorkers ? (new HashSet<string>(), $"vitest {version} has options of each of its pools that run its files one at a time, which are not read: {SaysWorkers} is the first with one for all")
            : await LimitedAsync().ConfigureAwait(false);
        var listed = await FilesAsync(TargetsOf(words).Files).ConfigureAwait(false);
        var named = new SourceFiles(tests.Files, tests.Start);
        var units = named.Units(listed.Select(file => file.File));
        var alone = listed.Where(file => limited.Contains(file.Project)).Select(file => named.Name(file.File)).ToHashSet(StringComparer.Ordinal);
        var ties = new Ties();

        foreach (var (chosen, with) in await ChosenWithAsync(units).ConfigureAwait(false))
        {
            ties.Tie(chosen, with);
        }

        var tied = units.GroupBy(unit => ties.Of(unit.Name), StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);

        // A project of one worker is one vitest runs once every other's files have ended, one of its files after another.
        return new TestListing([.. units.Select(unit => unit with { Together = tied.Contains(ties.Of(unit.Name)) ? ties.Of(unit.Name) : null, Alone = alone.Contains(unit.Name) })])
        {
            OneAtATime = told ?? untold,
        };

        // Those a path may choose another with are given to one listing together, which has every file they do choose. Each
        // listing reads every file, so there is one at most: where one command line does not hold them all, each is kept
        // with every file it may choose, unasked, which keeps more together and never fewer.
        async Task<IReadOnlyList<(string Chosen, string With)>> ChosenWithAsync(IReadOnlyList<TestUnit> units)
        {
            var may = PartsOfPaths.Of(units.Select(unit => unit.Name)).Distinct().ToLookup(pair => pair.Chosen, pair => pair.With, StringComparer.Ordinal);

            IReadOnlyList<TestUnit> asked = [.. units.Where(unit => may.Contains(unit.Name))];
            var sources = new SourceFiles(tests.Files, tests.Start);
            var chosen = GivenText.Divide(asked, unit => GivenText.LengthOf(Options.Placed(unit.Given!).Text), around: 0, out _, GivenText.RoomOf(tests.Command, start.ByShell)) is [_]
                ? (await FilesAsync([.. asked.Select(unit => unit.Given!)]).ConfigureAwait(false)).Select(file => sources.Name(file.File)).ToHashSet(StringComparer.Ordinal)
                : null;

            return [.. asked.SelectMany(unit => may[unit.Name].Where(with => chosen?.Contains(with) ?? true).Select(with => (unit.Name, with)))];
        }

        // The names of the projects of one worker, by a run of a file there is none of, whose reporter is handed them: no
        // listing of vitest's says them, and no test's file is loaded.
        async Task<(IReadOnlySet<string> Limited, string? Untold)> LimitedAsync()
        {
            var workers = Path.Combine(tests.Results, WorkersName);
            var reporter = Path.Combine(tests.Results, "vitest-workers.mjs");

            tests.Write(reporter, ShardReporters.TextOf(ShardReporters.VitestWorkers), cancellationToken);
            tests.Delete(workers);

            var none = words.With(
                [$"{Reporter}={reporter}", "--passWithNoTests", "--coverage.enabled=false"],
                [Options.Placed(workers)],
                [Reporter, "--reporters", "--passWithNoTests", "--coverage", "--coverage.enabled", .. words.Options.Select(option => option.Name).Where(IsOutput)]);
            var asked = ShardReporters.ManyProcessors(tests, start.Giving(tests.Command, [Run, .. none]), cancellationToken);

            await tests.Ask(asked with { Environment = new EnvironmentVariables(asked.Environment) { [ShardReporters.ReportVariable] = workers } }, cancellationToken).ConfigureAwait(false);

            return tests.Wrote(workers) && ShardReporters.NamesIn(tests.ReadText(workers)) is { } projects
                ? (projects.ToHashSet(StringComparer.Ordinal), null)
                : (new HashSet<string>(), "which of its projects vitest gives one worker could not be asked");
        }

        async Task<IReadOnlyList<(string File, string Project)>> FilesAsync(IReadOnlyList<string> files)
        {
            var list = Path.Combine(tests.Results, ListName);

            tests.Delete(list);

            var asked = words.With(["--filesOnly", $"--json={list}"], [.. files.Select(Options.Placed)]);
            var answer = await tests.Ask(start.Giving(tests.Command, ["list", .. asked]), cancellationToken).ConfigureAwait(false);

            return answer.ExitCode == 0 && tests.Wrote(list) && Read(tests.ReadText(list)) is { } found
                ? found
                : throw new HarnessException(HarnessExit.CommandFailed, $"vitest could not list the files it would test as JSON: {answer.Said}. No test was run.");
        }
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
            paths => Reported(tests, next(), paths));
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => SourceFiles.ListedAs(test);

    /// <summary>
    /// How <paramref name="command"/> starts vitest, read in <paramref name="tree"/>; null where it does not, or not so
    /// that it is known: what a filter's units are given as, and what it is given already, is told by it
    /// (<see cref="FilterUnits"/>).
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => RunnerStart.OfNode(tree, command, "vitest", Modules);

    private static RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfNode(tests, command, "vitest", Modules);

    /// <summary>
    /// <paramref name="run"/>, once and not watching, of the files given, with its JSON report below its own results
    /// directory beside every reporter its command names: the default one, which says what they came to, where it names
    /// none.
    /// </summary>
    private static ShardRun Reported(SplitTests tests, ShardRun run, IReadOnlyList<PlacedTarget> files)
    {
        var start = StartOf(tests, run.Command)!;
        var words = Options.Read(start.Own);
        var reporters = ReportersOf(words);
        var outputs = OutputsOf(words);

        if (!outputs.Any(output => output.Reporter == Json))
        {
            outputs = [.. outputs, (Json, Path.Combine(run.Results, ReportName))];
        }

        IEnumerable<string> reporting = reporters.Count == 0 ? ["default", Json] : reporters.Contains(Json) ? reporters : [.. reporters, Json];
        var own = words.With(
            [.. outputs.Select(output => $"{Output}.{output.Reporter}={output.Path}"), .. reporting.Select(reporter => $"{Reporter}={reporter}")],
            files,
            [Reporter, "--reporters", .. words.Options.Select(option => option.Name).Where(IsOutput)]);

        return run with
        {
            Command = start.Giving(run.Command, [Run, .. own]),
            Report = ShardReports.At(tests, outputs.Last(output => output.Reporter == Json).Path, RootOf(words)),
        };
    }

    /// <summary>What the command has vitest read a relative path against; null where that is where it starts.</summary>
    private static string? RootOf(RunnerWords words) => words.Values("--root", "-r").LastOrDefault();

    private static IReadOnlyList<string> ReportersOf(RunnerWords words) => [.. words.Values(Reporter, "--reporters").Distinct(StringComparer.Ordinal)];

    private static bool IsOutput(string option) => option == Output || option.StartsWith($"{Output}.", StringComparison.Ordinal);

    /// <summary>Where each reporter writes, as the command says: one it names for no reporter is each of its reporters'.</summary>
    private static IReadOnlyList<(string Reporter, string Path)> OutputsOf(RunnerWords words)
        =>
        [
            .. words.Options.Where(option => IsOutput(option.Name)).SelectMany(option => option.Values.SelectMany(path => option.Name == Output
                ? ReportersOf(words).Where(reporter => reporter != "default").Select(reporter => (reporter, path))
                : [(option.Name[(Output.Length + 1)..], path)])),
        ];

    /// <summary>The command vitest reads its first word as, where it does, and the files it is told to test.</summary>
    private static (string? Command, IReadOnlyList<string> Files) TargetsOf(RunnerWords words)
        => words.Targets.Count > 0 && Commands.Contains(words.Targets[0]) ? (words.Targets[0], [.. words.Targets.Skip(1)]) : (null, words.Targets);

    /// <summary>Which vitest the leg's tests run on.</summary>
    private static async Task<Version> VersionAsync(SplitTests tests, RunnerStart start, CancellationToken cancellationToken)
    {
        var answer = await tests.Ask(start.Giving(tests.Command, ["--version"]), cancellationToken).ConfigureAwait(false);

        return answer.ExitCode == 0 && VersionLine.Match(answer.Output) is { Success: true } found && Version.TryParse(found.Groups["version"].Value, out var version)
            ? version
            : throw new HarnessException(
                HarnessExit.CommandFailed,
                $"vitest did not say which version it is - {answer.Said} - and an older one runs tests where it is asked to list them. No test was run.");
    }

    /// <summary>The files of <paramref name="list"/>, each with the project it is of, no name where there is one alone; null where it is no list of them.</summary>
    private static IReadOnlyList<(string File, string Project)>? Read(string list)
    {
        try
        {
            return JsonDepth.ParseNode(list, JsonDepth.LastStands) is JsonArray listed
                && listed.Select(file => (File: ResultFiles.TextOf(ResultFiles.Member(file, "file")), Project: ResultFiles.TextOf(ResultFiles.Member(file, "projectName")) ?? string.Empty)).ToList() is var files
                && files.TrueForAll(file => file.File is not null)
                    ? [.. files.Select(file => (file.File!, file.Project))]
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An option by the one spelling of it the sets hold: vitest takes each with its words parted by dashes too, up to its first point.</summary>
    private static string Camel(string option)
    {
        var point = option.IndexOf('.', StringComparison.Ordinal);
        var whole = point < 0 ? option : option[..point];

        return RunnerOptions.Camel(whole) + option[whole.Length..];
    }
}
