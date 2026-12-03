using DssHarness.Core.FileSystem;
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
/// leg's shards run at once (<see cref="OneAtATime"/>). Two that do were measured to fail: of 100 runs of <c>dart test</c>,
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
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Dart];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("package:test reads a name as a regular expression of Dart's, matched anywhere in a test's name, which is not read here");

    /// <inheritdoc/>
    /// <remarks>Each unit of its file: its units are the files of its tests (<see cref="SourceFiles.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <inheritdoc/>
    public int? NoTests => 79;

    /// <inheritdoc/>
    public virtual string? OneAtATime => $"each run of {Runner} writes the one file that every other's compiler starts from";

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
    /// <remarks>The runner's program, and fvm, which starts it (<see cref="RunnerStart.ReadsDart"/>).</remarks>
    public bool Reads(string program) => RunnerStart.ReadsDart(program, Program);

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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"Which files {Runner} would test could not be told: {ex.Message.TrimEnd('.')}. No test was run.",
                ex);
        }

        if (!told)
        {
            return new TestListing(sources.Units(await LoadedAsync(null).ConfigureAwait(false)));
        }

        var loaded = new HashSet<string>(StringComparer.Ordinal);
        var parts = GivenText.Divide(asked, unit => GivenText.LengthOf(PathOf(unit)), around: 0, out var tooLong, GivenText.RoomOf(tests.Command, start.ByShell))
            ?? throw Unlisted($"cannot be given '{tooLong!.Name}', which is longer than one command line holds");

        foreach (var part in parts)
        {
            loaded.UnionWith((await LoadedAsync([.. part.Select(PathOf)]).ConfigureAwait(false)).Select(sources.Name));
        }

        var doubted = asked.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);

        return new TestListing([.. units.Where(unit => !doubted.Contains(unit.Name) || loaded.Contains(unit.Name))]);

        // The files it loads of those it is told to test - its command's own, where none is given - no test of which has
        // the name it is told to run.
        async Task<IReadOnlyList<string>> LoadedAsync(IReadOnlyList<string>? targets)
        {
            var list = Path.Combine(tests.Results, ListName);

            tests.Files.DeleteFile(list);

            var answer = await tests.Ask(
                start.Giving(tests.Command, words.With([NoName, $"{Report}={Json}{list}"], targets, Report)),
                cancellationToken).ConfigureAwait(false);

            if (!tests.Files.FileExists(list))
            {
                throw Unlisted($"did not say which files it would test: {answer.Said}");
            }

            var files = new List<string>();

            // One that would not load is told as a test that failed, and fails again in the shard it is dealt to.
            return ResultFiles.ReadTests(() => tests.Files.OpenRead(list), test => files.AddRange(SourceFiles.ListedAs(test))) is { } problem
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

    /// <summary>The argument that gives the runner <paramref name="unit"/>: never one it would read as an option.</summary>
    private string PathOf(TestUnit unit) => Argument(unit.Name.StartsWith('-') ? $"./{unit.Name}" : unit.Name);

    private RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfDart(tests, command, Program);

    /// <summary>
    /// Whether a configuration it may read holds the name of a key that may choose the files it loads, or pass over one,
    /// wherever that stands; or an escape, which may spell one.
    /// </summary>
    private bool MayChoose(SplitTests tests, RunnerWords words)
        => ConfigurationsOf(tests, words)
            .Select(path => Path.GetFullPath(path, tests.Start))
            .Where(tests.Files.FileExists)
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

            if (tests.Files.FileExists(path))
            {
                found.Add(path);
            }
            else if (tests.Files.DirectoryExists(path)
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

            if (tests.Files.DirectoryExists(path))
            {
                found.AddRange(Below(tests, path));
            }
            else if (tests.Files.FileExists(path))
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
