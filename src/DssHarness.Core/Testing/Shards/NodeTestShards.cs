using System.IO.Enumeration;
using System.Text.RegularExpressions;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of Node's own runner (<c>node --test</c>) in shards, each file a unit: the files are found as Node finds them,
/// by their names under where it starts, given by their paths, and read back from a report a reporter of ours writes through
/// Node's own <c>--test-reporter</c> hook. It is known by <c>node</c> given <c>--test</c> before any file.
/// </summary>
/// <remarks>
/// <para>
/// Measured with Node.js 22.12.0 (<c>fixtures/shards/node</c>). Node lists nothing without running: where its command names
/// no file it takes every <c>.js</c>, <c>.cjs</c> and <c>.mjs</c> below where it starts whose name ends in
/// <c>.test</c>, <c>-test</c> or <c>_test</c>, begins with <c>test-</c>, is <c>test</c>, or that lies under any directory
/// named <c>test</c> - a helper there is a test file too - and never below <c>node_modules</c>. The files are found here by
/// the same names; a file named on the command line is taken as it is, and a pattern is refused, for it would be guessed at.
/// Each file runs in a process of its own, and a file that holds no test is reported as one test named by the file.
/// </para>
/// <para>
/// No reporter of Node's names a test's file - the <c>junit</c> reporter's class is <c>test</c> for every test, TAP's top
/// level is the <c>describe</c> suites - so the strategy gives it a reporter of its own (<see cref="ShardReporters.Node"/>),
/// by a <c>file:</c> URL (a bare path is refused on Windows), which writes the shape jest's reporter writes, with each
/// test's file, once at its end where <c>--test-reporter-destination</c> names. What chooses tests among a file's
/// (<c>--test-only</c>, <c>--test-name-pattern</c>, <c>--test-skip-pattern</c>, <c>--test-shard</c>), what does not end
/// (<c>--watch</c>), what runs every file in one process (<c>--experimental-test-isolation=none</c>) and the reporter
/// options are refused before anything is built. A file Node cannot find ends 1, so a unit the listing named and the run
/// lost is red, never a pass.
/// </para>
/// </remarks>
public sealed class NodeTestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "node-reporter.json";

    /// <summary>What the reporter is written as, beside a shard's results directory.</summary>
    private const string ReporterFile = ".reporter.mjs";

    private const string Program = "node";

    private const string Test = "--test";
    private const string ReporterOption = "--test-reporter";
    private const string Destination = "--test-reporter-destination";

    /// <summary>The directory Node never takes a test file from below, as a segment of a path with <c>/</c> or <c>\</c>.</summary>
    private const string Modules = "node_modules";

    private static readonly string[] Endings = [".js", ".cjs", ".mjs"];

    private static readonly string[] ByName = ["*.test.js", "*.test.cjs", "*.test.mjs", "*-test.js", "*-test.cjs", "*-test.mjs", "*_test.js", "*_test.cjs", "*_test.mjs", "test-*.js", "test-*.cjs", "test-*.mjs"];

    private static readonly IReadOnlySet<string> NodeFlags = RunnerOptions.Set(
        "--test --no-warnings --warnings --enable-source-maps --source-maps --experimental-vm-modules --experimental-strip-types "
        + "--no-experimental-strip-types --experimental-transform-types --experimental-json-modules --trace-warnings --trace-uncaught "
        + "--abort-on-uncaught-exception --disallow-code-generation-from-strings --test-force-exit --test-only --watch "
        + "--watch-preserve-output --test-update-snapshots --inspect-brk --no-deprecation");

    private static readonly RunnerOptions Options = new()
    {
        Flags = NodeFlags,
        Valued = RunnerOptions.Set(
            "-r --require --import --loader --experimental-loader -C --conditions --env-file --env-file-if-exists --title --icu-data-dir "
            + "--unhandled-rejections --experimental-default-type --disable-warning --inspect --test-concurrency --test-name-pattern "
            + "--test-skip-pattern --test-shard --test-timeout --test-reporter --test-reporter-destination --experimental-test-isolation "
            + "--watch-path --test-coverage-branches --test-coverage-exclude --test-coverage-functions --test-coverage-include "
            + "--test-coverage-lines"),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--test-only"] = "with which it runs only the tests marked only, and a shard is given whole files",
        ["--test-name-pattern"] = "with which it chooses tests inside their files again in each shard",
        ["--test-skip-pattern"] = "with which it passes over tests inside their files again in each shard",
        ["--test-shard"] = "which splits its tests again in each shard",
        ["--watch"] = "with which it does not end",
        ["--watch-path"] = "with which it does not end",
        ["--experimental-test-isolation"] = "with which it runs every file in one process, and the report names no file",
        ["--test-reporter"] = "with which it names a reporter of its own, and each shard is given the one that writes its report",
        ["--test-reporter-destination"] = "with which it names where its reporter writes, and each shard is given its own",
        ["--test-update-snapshots"] = "with which it writes the snapshots the tests compare with",
    };

    /// <inheritdoc/>
    public string Runner => "node --test";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Node];

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return GivesTest(tests.Command) && StartOf(tests.Command) is { } words && words.Gives(Test);
    }

    /// <summary>
    /// Whether <paramref name="command"/> starts Node.js and gives it <c>--test</c> among its own options: those before the
    /// first word that is none - its script, which every word after is handed to, or the first file <c>--test</c> runs -
    /// each that takes a value with it. Read no further: no word after them is Node's own.
    /// </summary>
    private static bool GivesTest(TestCommand command)
    {
        if (!IsNode(command.Program))
        {
            return false;
        }

        var arguments = command.Arguments;

        for (var at = 0; at < arguments.Count; at++)
        {
            var argument = arguments[at];

            if (argument == Test)
            {
                return true;
            }

            if (argument is "--" or "-" || !argument.StartsWith('-'))
            {
                return false;
            }

            at += !argument.Contains('=', StringComparison.Ordinal) && Options.Valued.Contains(argument) ? 1 : 0;
        }

        return false;
    }

    /// <inheritdoc/>
    /// <remarks>Node.js, whose <c>--test</c> runs its tests.</remarks>
    public bool Reads(string program) => string.Equals(program, Program, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        if (StartOf(tests.Command) is not { } words)
        {
            return "its args are not node --test with its files after Node's own options";
        }

        var pattern = words.Targets.FirstOrDefault(target => target.IndexOfAny("*?".ToCharArray()) >= 0);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (pattern is null ? null : $"its args name the pattern '{pattern}', and the files are found here by name as Node finds them: give the files, or none");
    }

    /// <inheritdoc/>
    public Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = StartOf(tests.Command)!;

        return Task.FromResult(new TestListing(new SourceFiles(tests.Files, tests.Start).Units(words.Targets.Count > 0 ? Named(tests, words.Targets) : Found(tests))));

        // The files the command names, each as it is given, where it is a file.
        static IReadOnlyList<string> Named(SplitTests tests, IReadOnlyList<string> targets)
        {
            foreach (var target in targets)
            {
                if (!tests.Files.FileExists(Path.GetFullPath(target, tests.Start)))
                {
                    throw new HarnessException(HarnessExit.CommandFailed, $"node --test is told to test '{target}', which is no file below where the tests start. No test was run.");
                }
            }

            return targets;
        }

        // Every file Node would take by its names, below where the tests start and never below node_modules.
        static IReadOnlyList<string> Found(SplitTests tests)
            => [.. tests.Files.EnumerateFiles(tests.Start, recursive: true)
                .Where(file => !UnderModules(file))
                .Where(IsTestFile)
                .Select(file => Path.GetRelativePath(tests.Start, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal)];

        static bool UnderModules(string file)
            => file.Split(['/', '\\']).Any(part => part == Modules);

        static bool IsTestFile(string file)
        {
            var name = Path.GetFileName(file);

            return Endings.Any(ending => name.EndsWith(ending, StringComparison.Ordinal))
                && (ByName.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, name)) || Path.GetFileName(Path.GetDirectoryName(file)) == "test");
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var run = next();
        var report = Path.Combine(run.Results, ReportName);
        var reporter = ShardReporters.UrlOf(ShardReporters.Write(tests.Files, run, ShardReporters.Node, ReporterFile));
        var words = StartOf(run.Command)!;

        return
        [
            run with
            {
                Command = run.Command with
                {
                    Arguments = words.With([$"{ReporterOption}={reporter}", $"{Destination}={report}"], [.. units.Select(unit => unit.Given!)]),
                },
                Report = ShardReports.At(tests, report),
            },
        ];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => SourceFiles.ListedAs(test);

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <summary>The units that hold a test the graph places in the file at <paramref name="path"/>: the unit of that file, whatever its tests.</summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="path">The test's file, from the tree's root, with <c>/</c> between.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, string path)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(path);

        return ListingIndex.OfFile(listing, path);
    }

    /// <summary>
    /// The command's own arguments read as Node's, where it is <c>node</c> with options and files; null where its program is
    /// another or an argument no set names takes what follows it.
    /// </summary>
    /// <param name="command">The command.</param>
    private static RunnerWords? StartOf(TestCommand command)
        => IsNode(command.Program)
            ? Options.Read([.. command.Arguments.Where(argument => argument != "--")])
            : null;

    /// <summary>Whether <paramref name="program"/> is Node.js's, by its name or its path, its Windows program's end or none.</summary>
    private static bool IsNode(string program)
        => string.Equals(Path.GetFileName(program.Replace('\\', '/')), Program, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(program.Replace('\\', '/')), $"{Program}.exe", StringComparison.OrdinalIgnoreCase);
}
