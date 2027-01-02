using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of Dart's runner in shards, each source file a unit, however it is started: the files it would load are
/// found as it finds them, given by their paths, and read back from its JSON stream.
/// </summary>
/// <remarks>
/// <para>
/// Read from the source of test_core 0.6.18, which is <c>test</c> 1.31's, and of Flutter 3.47.2. Measured with <c>test</c>
/// 1.31.1 on Dart 3.11.1 and with Flutter 3.47.2: the file one asks about, its whole run's report
/// (<c>fixtures/shards/dart</c> and <c>flutter</c>), two at once (below), and each one's tests run in shards that ran what
/// its whole run did. Dart's report names its files from where its tests start, Flutter's whole. It lists nothing. A file it is given is always loaded, but where its own <c>@TestOn</c> names another platform, or its own
/// <c>@Tags</c> are excluded, and then it is passed over without a word: so each file that holds either word is asked about,
/// by having the runner load it with a name no test can have. Where its configuration names what may choose files, or
/// pass over one, every file is, and what includes another may name any of it: the one that stands for every project of
/// this user's may include one, and can name none of it itself. It loads a file and declares its tests, and runs none.
/// </para>
/// <para>
/// Every run starts its compiler from one file that every other run of the project may write as it reads it: <c>dart
/// test</c> copies over it as it ends, and <c>flutter test</c> as it runs, with nothing to keep two apart. So no two of one
/// leg's shards run at once (<see cref="TestListing.OneAtATime"/>). Two that do were measured to fail: of 100 runs of <c>dart test</c>,
/// four at a time over one project, 6 exited 255 as they ended, the file being there when they copied over it, some with
/// their report cut short; of 48 of <c>flutter test</c>, one could not load its file for the same reason and never ended,
/// and the compiler of another exited.
/// </para>
/// <para>
/// Where a name or a tag chooses tests in some files alone, a shard that has none of those ends with 79, as it would where
/// nothing had any, and no option changes that (<see cref="ITestShardStrategy.NoTests"/>). Its own split,
/// <c>--total-shards</c>, parts the tests within each file, and is never used: the files can always be told.
/// </para>
/// </remarks>
public abstract class DartRunnerShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "dart-shard.jsonl";

    /// <summary>What every file found by its name ends with.</summary>
    protected const string Ending = "_test.dart";

    private const string ListName = "dart-list.jsonl";
    private const string Test = "test";
    private const string Report = "--file-reporter";
    private const string Json = "json:";

    /// <summary>A name no test can have - the edge of a word, where there is none - without what cmd.exe would read as its own.</summary>
    private const string NoName = @"--name=\b\B";

    /// <summary>What a file says it is passed over by, as its source has it.</summary>
    private static readonly string[] Marks = ["TestOn", "Tags"];

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--total-shards"] = Splits,
        ["--shard-index"] = Splits,
        ["--pause-after-load"] = Waits,
        ["--debug"] = Waits,
        ["--start-paused"] = Waits,
    };

    private const string Splits = "which splits its tests again in each shard";
    private const string Waits = "with which it waits for a person";

    /// <inheritdoc/>
    public string Runner => $"{Program} {Test}";

    /// <inheritdoc/>
    public string? TakesWhole => $"{Program} {Test} is given files here, never one test of them";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Dart];

    /// <inheritdoc/>
    /// <remarks>Each unit of its file: its units are the files of its tests (<see cref="SourceFiles.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <inheritdoc/>
    /// <remarks>A unit that names no file (<see cref="SourceFiles.MayHold"/>): a test whose file no unit is, no unit holds.</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => SourceFiles.MayHold(listing);

    /// <inheritdoc/>
    public int? NoTests => 79;

    /// <summary>Why no two of its runs may run at once (<see cref="TestListing.OneAtATime"/>).</summary>
    private string OneAtATime => $"each run of {Runner} writes the one file that every other's compiler starts from";

    /// <inheritdoc/>
    /// <remarks>
    /// Read of test_core's own code, 0.6.16 through 0.6.18 (<c>executable.dart</c>, <c>Runner.run</c>, <c>Engine.success</c>):
    /// it ends 1 only where a test it ran did not pass - a file's loading and what sets a group up and takes it down are tests
    /// of its own, which its report names - or where it was closed before they ended, which its report ends by saying
    /// (<c>done</c>, its <c>success</c> null); 64, 65 and 66 say what it was given could not be read, 70 an error of its own,
    /// what its coverage could not write among them, and 79 that it found no test. A test that ends the process itself, 1
    /// among its codes, leaves the report without its end.
    /// </remarks>
    public abstract string? Tells { get; }

    /// <inheritdoc/>
    /// <remarks>All it reads is read of the run as it ended, and of the report its own command names (<see cref="Tells"/>).</remarks>
    public async Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.ExitCode != TestFailed)
        {
            return $"{Runner} ended {ended.Code}, and it ends {TestFailed} where a test did not pass";
        }

        var why = new List<string>();
        var start = StartOf(ended.Tests, ended.Command)!;
        var words = Options.Read(start.Own);

        if (words.Values(Report).LastOrDefault() is not { } report || !report.StartsWith(Json, StringComparison.Ordinal))
        {
            why.Add($"its command names no file for its JSON report, by '{Report}={Json}' and a path, so how it says its run ended is not read");
        }
        else
        {
            why.AddRange(EndOf(ended.Tests, ShardReports.At(ended.Tests, report[Json.Length..])));
        }

        if (ended.Reported is false)
        {
            why.Add("its report does not hold a test of each file it was dealt, or could not be read whole");
        }

        await MoreAsync(ended, start, words, why, cancellationToken).ConfigureAwait(false);

        return why.Count == 0 ? null : $"{Runner} ends {TestFailed} where a test did not pass, and {ReportText.Apart(why)}";
    }

    /// <summary>What it ends with where a test did not pass.</summary>
    private protected const int TestFailed = 1;

    /// <summary>
    /// What the runner's report calls the releases read, by the version of the package <c>test</c> that made it: 1.30.0 holds
    /// test_core 0.6.16, 1.31.0 0.6.17 and 1.31.1 0.6.18.
    /// </summary>
    private protected static readonly RunnerReleases Releases = RunnerReleases.Through("test", new Version(1, 30, 0), new Version(1, 31));

    /// <summary>
    /// Why the version of the runner a report names is not one read: <paramref name="version"/>, as its first event says it,
    /// or that it names none; <see langword="null"/> where it is, or where another reading says it (<see cref="MoreAsync"/>).
    /// </summary>
    /// <param name="version">The version; <see langword="null"/> where it names none.</param>
    private protected abstract string? UnreadVersion(string? version);

    /// <summary>Adds to <paramref name="why"/> what else of a run that ended <see cref="TestFailed"/> may have failed it beside its tests, each as a clause.</summary>
    /// <param name="ended">How the run ended.</param>
    /// <param name="start">How its command starts the runner.</param>
    /// <param name="words">What its command gives the runner.</param>
    /// <param name="why">What leaves it untold already, each as a clause: the runner is asked nothing where there is any.</param>
    /// <param name="cancellationToken">Cancels what it asks.</param>
    private protected abstract Task MoreAsync(RedRunEnded ended, RunnerStart start, RunnerWords words, List<string> why, CancellationToken cancellationToken);

    /// <summary>
    /// What the report at <paramref name="path"/> says of its run that leaves it untold, each as a clause: a version not read,
    /// by its first event, and any end but that every test ended and one did not pass, by its last.
    /// </summary>
    private IEnumerable<string> EndOf(SplitTests tests, string path)
    {
        string? first = null;
        string? last = null;

        if (ShardReports.SaysOfItsRun(tests.Files, tests.Root, path, stream =>
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);

            while (reader.ReadLine() is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    first ??= line;
                    last = line;
                }
            }
        }) is { } unread)
        {
            yield return unread;
            yield break;
        }

        if (Event(first, "start") is not { } began)
        {
            yield return "its report does not begin by saying what wrote it";
        }
        else if (UnreadVersion(ResultFiles.TextOf(ResultFiles.Member(began, "runnerVersion"))) is { } unknown)
        {
            yield return unknown;
        }

        if (Event(last, "done") is not { } done)
        {
            yield return "its report does not end by saying its run is done, as that of a run ended as its tests ran does not";
        }
        else if (ResultFiles.Member(done, "success")?.GetValueKind() != JsonValueKind.False)
        {
            yield return "its report does not end by saying that every test ended and one did not pass, as that of a run closed before its last test does not";
        }

        // The event a line of the report is, where it is one of that type.
        static JsonObject? Event(string? line, string type)
        {
            try
            {
                return line is not null && JsonDepth.ParseNode(line, JsonDepth.LastStands) is JsonObject told && ResultFiles.TextOf(ResultFiles.Member(told, "type")) == type ? told : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    /// <summary>The program whose <c>test</c> command it is.</summary>
    protected abstract string Program { get; }

    /// <summary>How its command line is read.</summary>
    private protected abstract RunnerOptions Options { get; }

    /// <summary>What of its configuration may choose the files it loads, or pass over one, by the name of each key.</summary>
    private protected abstract IReadOnlyList<string> Choosing { get; }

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

        var words = Options.Read(StartOf(tests, tests.Command)!.Own);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (words.Targets.FirstOrDefault(target => target.Contains('?', StringComparison.Ordinal)) is { } chosen
                ? $"its args choose some of a file's tests, by '{chosen}', and a shard is given whole files"
                : null)
            ?? words.Targets.Select(target => TargetProblem(tests, target)).FirstOrDefault(problem => problem is not null)
            ?? words.Values(Report).Select(report => report.StartsWith(Json, StringComparison.Ordinal)
                ? ShardReports.Apart(tests, report[Json.Length..])
                : $"its args give '{Report}' as '{report}', and it takes one, which is how each shard's report is written: give it as '{Json}' and a path")
                .FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var words = Options.Read(start.Own);
        var sources = new SourceFiles(tests.Files, tests.Start);
        IReadOnlyList<TestUnit> units = [];
        IReadOnlyList<TestUnit> asked = [];
        bool told;

        try
        {
            var found = MayChoose(tests, words) ? null : Found(tests, words.Targets);

            told = found is not null;

            if (found is not null)
            {
                units = sources.Units(found);
                asked = [.. units.Where(unit => Marked(tests, unit))];
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Which files {Runner} would test could not be told: {why} No test was run.");
        }

        if (!told)
        {
            return new TestListing(sources.Units(await LoadedAsync(null).ConfigureAwait(false))) { OneAtATime = OneAtATime };
        }

        var loaded = new HashSet<string>(StringComparer.Ordinal);
        var parts = GivenText.Divide(asked, unit => GivenText.LengthOf(PathOf(unit).Text), around: 0, out var tooLong, GivenText.RoomOf(tests.Command, start.ByShell))
            ?? throw Unlisted($"cannot be given '{tooLong!.Name}', which is longer than one command line holds");

        foreach (var part in parts)
        {
            loaded.UnionWith((await LoadedAsync([.. part.Select(PathOf)]).ConfigureAwait(false)).Select(sources.Name));
        }

        var doubted = asked.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);

        return new TestListing([.. units.Where(unit => !doubted.Contains(unit.Name) || loaded.Contains(unit.Name))]) { OneAtATime = OneAtATime };

        // The files it loads of those it is told to test - its command's own, where none is given - no test of which has
        // the name it is told to run.
        async Task<IReadOnlyList<string>> LoadedAsync(IReadOnlyList<PlacedTarget>? targets)
        {
            var list = Path.Combine(tests.Results, ListName);

            tests.Delete(list);

            var answer = await tests.Ask(
                start.Giving(tests.Command, words.With([NoName, $"{Report}={Json}{list}"], targets, Report)),
                cancellationToken).ConfigureAwait(false);

            if (!tests.Wrote(list))
            {
                throw Unlisted($"did not say which files it would test: {answer.Said}");
            }

            var files = new List<string>();

            // One that would not load is told as a test that failed, and fails again in the shard it is dealt to.
            return ResultFiles.ReadTests(() => tests.OpenRead(list), test => files.AddRange(SourceFiles.ListedAs(test))) is { } problem
                ? throw Unlisted($"did not say which files it would test: {problem}")
                : files;
        }

        HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"{Runner} {why}. No test was run.");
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
            PathOf,
            GivenText.RoomOf(tests.Command, StartOf(tests, tests.Command)!.ByShell),
            paths =>
            {
                var run = next();
                var start = StartOf(tests, run.Command)!;
                var words = Options.Read(start.Own);
                var report = words.Values(Report).LastOrDefault() is { } named ? named[Json.Length..] : Path.Combine(run.Results, ReportName);

                return run with
                {
                    Command = start.Giving(run.Command, words.With([$"{Report}={Json}{report}"], paths, Report)),
                    Report = ShardReports.At(tests, report),
                };
            });
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => SourceFiles.ListedAs(test);

    /// <summary>Why what its command is told to test cannot be split, to end a sentence that names the leg's tests; null where it can.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="target">What its command is told to test.</param>
    private protected virtual string? TargetProblem(SplitTests tests, string target) => null;

    /// <summary>The argument that gives the runner the file at <paramref name="path"/>, from where the tests start.</summary>
    /// <param name="path">The path, with <c>/</c> between.</param>
    private protected abstract string Argument(string path);

    /// <summary>
    /// The files it would load, each as a path, found by their names below a directory and by themselves where it is told
    /// of one; null where only the runner can tell.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="targets">What its command is told to test, as it is given.</param>
    private protected abstract IReadOnlyList<string>? Found(SplitTests tests, IReadOnlyList<string> targets);

    /// <summary>The files below <paramref name="directory"/>, whose names say they hold tests as the runner reads them.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="directory">The directory, whole.</param>
    private protected static IEnumerable<string> Below(SplitTests tests, string directory)
        => tests.Files.EnumerateFiles(directory, recursive: true).Order(StringComparer.Ordinal).Where(file => file.EndsWith(Ending, StringComparison.Ordinal));

    /// <summary>The argument that gives the runner <paramref name="unit"/>: never one it would read as an option (<see cref="RunnerOptions.Placed(string)"/>).</summary>
    private PlacedTarget PathOf(TestUnit unit) => Options.Placed(Argument(unit.Name));

    private RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfDart(tests, command, Program);

    /// <summary>
    /// Whether a configuration it may read holds the name of a key that may choose the files it loads, or pass over one,
    /// wherever that stands; or an escape, which may spell one.
    /// </summary>
    private bool MayChoose(SplitTests tests, RunnerWords words)
        => ConfigurationsOf(tests, words)
            .Select(path => Path.GetFullPath(path, tests.Start))
            .Where(tests.Files.IsFileOrUnlooked)
            .Select(path => tests.Files.ReadAllText(path))
            .Any(text => text.Contains('\\', StringComparison.Ordinal) || Choosing.Any(key => text.Contains(key, StringComparison.Ordinal)));

    /// <summary>The configurations it may read: the project's, and those every project of this user's has, each system's among them.</summary>
    private static IEnumerable<string> ConfigurationsOf(SplitTests tests, RunnerWords words)
    {
        yield return words.Values("--configuration").LastOrDefault() ?? "dart_test.yaml";

        if (tests.Variable("DART_TEST_CONFIG") is { } named)
        {
            yield return named;
            yield break;
        }

        if (tests.Variable("LOCALAPPDATA") is { Length: > 0 } local)
        {
            yield return Path.Combine(local, "DartTest.yaml");
        }

        if (tests.Variable("HOME") is { Length: > 0 } home)
        {
            yield return Path.Combine(home, ".dart_test.yaml");
        }
    }

    /// <summary>Whether the source of <paramref name="unit"/> holds what may have it passed over, as an annotation or otherwise.</summary>
    private static bool Marked(SplitTests tests, TestUnit unit)
        => tests.Files.ReadAllText(Path.GetFullPath(unit.Name, tests.Start)) is var text && Marks.Any(mark => text.Contains(mark, StringComparison.Ordinal));
}

/// <summary>
/// <c>dart test</c>'s tests in shards (<see cref="DartRunnerShards"/>): what it is told to test or, where that is nothing,
/// its <c>test</c> directory.
/// </summary>
/// <remarks>
/// It reads what it is told to test as a URI, so what a URI reads as its own in a file's name is escaped. It follows a
/// link to a directory, and on Windows finds a file whatever the case of its name; where either may add a file to those
/// found here, the runner is asked.
/// </remarks>
public sealed class DartShards : DartRunnerShards
{
    /// <inheritdoc/>
    public override string? Tells
        => $"its exit code {TestFailed}, which it ends with where a test did not pass, a file's loading among them - and with none of its other codes: 64, 65 "
            + "and 66 for what it was given, 70 at an error of its own, 79 where it found no test - where the JSON report its command has it "
            + $"write to a file names a final release of test {Releases.Said} as what wrote it and ends by saying that every test ended and one did not pass";

    /// <inheritdoc/>
    private protected override string? UnreadVersion(string? version)
        => version is null ? "its report names no version of what wrote it" : Releases.Unknown(version) is { } unknown ? $"its report was written by {unknown}" : null;

    /// <inheritdoc/>
    /// <remarks>Nothing: whatever of its own fails after its tests ends it otherwise.</remarks>
    private protected override Task MoreAsync(RedRunEnded ended, RunnerStart start, RunnerWords words, List<string> why, CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <inheritdoc/>
    protected override string Program => "dart";

    /// <inheritdoc/>
    private protected override RunnerOptions Options { get; } = new()
    {
        Valued = RunnerOptions.Set(
            "--name -n --plain-name -N --tags -t --tag --exclude-tags -x --exclude-tag --platform -p --compiler -c --preset -P "
            + "--concurrency -j --total-shards --shard-index --pub-serve --timeout --suite-load-timeout --coverage --coverage-path "
            + "--coverage-package --test-randomize-ordering-seed --reporter -r --file-reporter --configuration --dart2js-args "
            + "--precompiled"),
        Flags = RunnerOptions.Set(
            "--help -h --version --run-skipped --ignore-timeouts --pause-after-load --debug --branch-coverage --chain-stack-traces "
            + "--no-retry --use-data-isolate-strategy --fail-fast --verbose-trace --js-trace --color"),
        TakesOptions = true,
        Place = TargetPlace.Path,
    };

    /// <inheritdoc/>
    private protected override IReadOnlyList<string> Choosing { get; } = ["paths", "filename", "include", "test_on", "add_tags"];

    /// <inheritdoc/>
    private protected override string Argument(string path)
    {
        var escaped = path.Replace("%", "%25", StringComparison.Ordinal)
            .Replace("#", "%23", StringComparison.Ordinal)
            .Replace("?", "%3F", StringComparison.Ordinal)
            .Replace("\\", "%5C", StringComparison.Ordinal);

        // A colon in its first part would end a scheme.
        return !Path.IsPathRooted(path) && escaped.Split('/')[0].Contains(':', StringComparison.Ordinal) ? $"./{escaped}" : escaped;
    }

    /// <inheritdoc/>
    private protected override IReadOnlyList<string>? Found(SplitTests tests, IReadOnlyList<string> targets)
    {
        var found = new List<string>();

        foreach (var target in targets.Count == 0 ? ["test"] : targets)
        {
            // What a URI's path reads as its own. A URI that has a scheme names nothing here, and is asked about for that.
            if (target.AsSpan().IndexOfAny("%#") >= 0)
            {
                return null;
            }

            var path = Path.GetFullPath(target, tests.Start);

            if (tests.Files.IsFileOrUnlooked(path))
            {
                found.Add(path);
            }
            else if (tests.Files.IsDirectoryOrUnlooked(path)
                && !tests.Files.EnumerateDirectoryLinks(path).Any()
                && !tests.Files.EnumerateFiles(path, recursive: true).Any(file => file.EndsWith(Ending, StringComparison.OrdinalIgnoreCase) && !file.EndsWith(Ending, StringComparison.Ordinal)))
            {
                found.AddRange(Below(tests, path));
            }
            else
            {
                return null;
            }
        }

        return found;
    }
}

/// <summary>
/// <c>flutter test</c>'s tests in shards (<see cref="DartRunnerShards"/>): the files it finds, whole, as it hands them to
/// Dart's runner. Integration tests run on a device, which one run has at a time, and are not split.
/// </summary>
/// <remarks>
/// It finds them itself, by the end of their names and through no link to a directory, so no key of its configuration
/// chooses them. Its runs share the tests' assets too, below <c>build</c>, which each writes again where they are old.
/// </remarks>
public sealed class FlutterShards : DartRunnerShards
{
    private const string Integration = "integration_test";

    /// <summary>The releases of Flutter whose own code was read for what fails a run of it beside its tests.</summary>
    private static readonly RunnerReleases Flutters = RunnerReleases.Through("Flutter", new Version(3, 44, 0), new Version(3, 47));

    /// <summary>What has it collect coverage once its tests ended, which ends it as a test does where it fails.</summary>
    private static readonly string[] Coverage = ["--coverage", "--merge-coverage", "--branch-coverage"];

    /// <summary>What has it run every file in one engine by a way of its own, whose end was not read.</summary>
    private const string Faster = "--experimental-faster-testing";

    /// <summary>
    /// What it writes to stderr where it ends by an error of its own, each a part of a line: as it writes a report of the
    /// crash, and as it writes none, on what it takes for continuous integration.
    /// </summary>
    private static readonly string[] Crashes = ["Oops; flutter has exited unexpectedly", "Feature flags enabled:"];

    /// <inheritdoc/>
    /// <remarks>
    /// Read of Flutter's own code, 3.44.0 through 3.47.2 (<c>commands/test.dart</c>, <c>test/runner.dart</c>, <c>runner.dart</c>):
    /// it runs Dart's runner in its own process and ends as that ends, but it ends 1 too where the coverage it is asked for
    /// could not be collected, and by an error of its own as it takes its tests' platform down, which it says on stderr.
    /// </remarks>
    public override string? Tells
        => $"its exit code {TestFailed}, which it ends with where Dart's runner, which it runs, ends so, a test of it having not passed, where the JSON report its command "
            + "has it write to a file ends by saying that every test ended and one did not pass, it says it is a final release of Flutter "
            + $"{Flutters.Said}, asked with --version, nothing it was given has it collect coverage or run by {Faster}, either of which may end it so "
            + $"too, and what it wrote to stderr, kept apart from its stdout, holds neither {Crashes[0]} nor {Crashes[1]}, one of which it writes where an error of its own ends it";

    /// <inheritdoc/>
    /// <remarks>None: Flutter's report names none, so Flutter is asked for its own (<see cref="MoreAsync"/>).</remarks>
    private protected override string? UnreadVersion(string? version) => null;

    /// <inheritdoc/>
    private protected override async Task MoreAsync(RedRunEnded ended, RunnerStart start, RunnerWords words, List<string> why, CancellationToken cancellationToken)
    {
        foreach (var option in Coverage.Append(Faster).Where(option => words.Gives(option)))
        {
            why.Add($"it was given {option}, by which it may end {TestFailed} too");
        }

        try
        {
            if (ended.Output.Errors is not { } errors)
            {
                why.Add("what it wrote to stderr was not kept apart from what it wrote to stdout, so whether an error of its own ended it is not read");
            }
            else if (errors.Lines().Any(line => Crashes.Any(crash => line.Contains(crash, StringComparison.Ordinal))))
            {
                why.Add("it wrote to stderr what it writes where an error of its own ends it");
            }
        }
        catch (Execution.PhaseOutputUnreadException ex)
        {
            why.Add($"what it wrote to stderr could not be read: {ex.Message.TrimEnd('.')}");
        }

        // Asked only of a run nothing else leaves untold: it is a start of Flutter's.
        if (why.Count == 0
            && await Flutters.UnreadAsync(ended, start.Program, [.. start.Before.SkipLast(1), "--version", "--machine"], Version, cancellationToken).ConfigureAwait(false) is { } unread)
        {
            why.Add(unread);
        }

        // What it prints asked so is one JSON object.
        static string? Version(string answer)
        {
            try
            {
                return ResultFiles.TextOf(ResultFiles.Member(JsonDepth.ParseNode(answer, JsonDepth.LastStands), "frameworkVersion"));
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    /// <inheritdoc/>
    protected override string Program => "flutter";

    /// <inheritdoc/>
    private protected override RunnerOptions Options { get; } = new()
    {
        Valued = RunnerOptions.Set(
            "--name --plain-name --tags -t --exclude-tags -x --coverage-path --coverage-package --concurrency -j --platform "
            + "--test-randomize-ordering-seed --total-shards --shard-index --reporter -r --file-reporter --timeout --dart-define -D "
            + "--dart-define-from-file --flavor --device-user --device-id -d --dds-port --enable-experiment "
            + "--frontend-server-starter-path --wrap-column --packages --local-engine-src-path --local-engine --local-engine-host "
            + "--local-web-sdk --debug-logs-dir"),
        Flags = RunnerOptions.Set(
            "--help -h --verbose -v --start-paused --fail-fast --run-skipped --coverage --merge-coverage --branch-coverage --ipv6 "
            + "--update-goldens --test-assets --ignore-timeouts --experimental-faster-testing --enable-vmservice --machine --wasm "
            + "--uninstall --pub --track-widget-creation --enable-impeller --dds --fatal-warnings --cross-origin-isolation "
            + "--disable-service-auth-codes --disable-service-origin-check --prefixed-errors --quiet --wrap --version --color "
            + "--version-check --enable-analytics --disable-analytics --suppress-analytics --show-test-device "
            + "--show-web-server-device --ci"),
        TakesOptions = true,
        Place = TargetPlace.Path,
    };

    /// <inheritdoc/>
    private protected override IReadOnlyList<string> Choosing { get; } = ["include", "test_on", "add_tags"];

    /// <inheritdoc/>
    private protected override string? TargetProblem(SplitTests tests, string target)
        => PathContainment.IsInsideOrSame(Path.Combine(tests.Start, Integration), Path.GetFullPath(target, tests.Start), StringComparison.OrdinalIgnoreCase)
            ? $"its args have it run the integration tests in '{target}', which need a device that one run has at a time"
            : null;

    /// <inheritdoc/>
    private protected override string Argument(string path)
        => path.Contains('?', StringComparison.Ordinal)
            ? throw new HarnessException(
                HarnessExit.CommandFailed,
                $"flutter test cannot be given '{path}', for it reads what follows a '?' as which of a file's tests to run. No test was run. Give the file another name.")
            : path;

    /// <inheritdoc/>
    private protected override IReadOnlyList<string>? Found(SplitTests tests, IReadOnlyList<string> targets)
    {
        var found = new List<string>();

        foreach (var target in targets.Count == 0 ? ["test"] : targets)
        {
            var path = Path.GetFullPath(target, tests.Start);

            if (tests.Files.IsDirectoryOrUnlooked(path))
            {
                found.AddRange(Below(tests, path));
            }
            else if (tests.Files.IsFileOrUnlooked(path))
            {
                found.Add(path);
            }
            else
            {
                return null;
            }
        }

        return found;
    }
}
