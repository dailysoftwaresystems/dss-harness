using System.Text.RegularExpressions;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of Node's own runner (<c>node --test</c>) in shards, each file a unit: the files are found as Node finds them,
/// by their names under where it starts, given by their paths, and read back from a report a reporter of ours writes through
/// Node's own <c>--test-reporter</c> hook. It is known by <c>node</c> given <c>--test</c> among its own options, before
/// any file: Node's options end at the first argument that is none.
/// </summary>
/// <remarks>
/// <para>
/// Measured with Node.js 22.12.0 (<c>fixtures/shards/node</c>); its default patterns read from its documentation and its
/// source. Node lists nothing without running: where its command names no file it takes every <c>.js</c>, <c>.cjs</c> and
/// <c>.mjs</c> below where it starts named <c>test</c>, or whose name ends in <c>.test</c>, <c>-test</c> or <c>_test</c> or
/// begins with <c>test-</c>, or that lies at any depth below a directory named <c>test</c> - a helper there is a test file
/// too - and never below <c>node_modules</c>; and a <c>.ts</c>, <c>.mts</c> and <c>.cts</c> of those names too where it
/// strips TypeScript's types (<see cref="TypedAsync"/>). The files are found here by the same names; a file named on the
/// command line is taken as it is, and a pattern is refused, for it would be guessed at. Each file runs in a process of its
/// own, and a file that holds no test is reported as one test named by the file, which is the file's.
/// </para>
/// <para>
/// No reporter of Node's names a test's file - the <c>junit</c> reporter's class is <c>test</c> for every test, TAP's top
/// level is the <c>describe</c> suites - so the strategy gives it a reporter of its own (<see cref="ShardReporters.Node"/>),
/// by a <c>file:</c> URL (a bare path is refused on Windows), which writes the shape jest's reporter writes, with each
/// test's file, once at its end where <c>--test-reporter-destination</c> names; beside it, Node's own <c>tap</c> reporter
/// prints to the console what the whole run prints where its output is no terminal, so the success pattern is matched as
/// it is on the whole run. A shard's files that one command line cannot hold are given over as many runs as hold them, each
/// with its own report. What chooses tests among a file's (<c>--test-only</c>, <c>--test-name-pattern</c>,
/// <c>--test-skip-pattern</c>, <c>--test-shard</c>), what does not end (<c>--watch</c>), what runs every file in one process
/// (<c>--experimental-test-isolation=none</c>) and the reporter options are refused before anything is built. A file Node
/// cannot find ends 1, so a unit the listing named and the run lost is red, never a pass.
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

    /// <summary>The directory, and the file's name without its ending, Node takes a file by wherever it is.</summary>
    private const string TestName = "test";

    /// <summary>Node's own reporter of what the whole run prints where its output is no terminal, kept on a shard's console.</summary>
    private const string Tap = "tap";

    /// <summary>Where a reporter of Node's prints to the console.</summary>
    private const string Console = "stdout";

    private static readonly string[] Endings = [".js", ".cjs", ".mjs"];

    /// <summary>What Node's runner takes beside <see cref="Endings"/> where Node strips TypeScript's types.</summary>
    private static readonly string[] TypeScriptEndings = [".ts", ".mts", ".cts"];

    /// <summary>What has Node strip TypeScript's types, and so take its files as tests too: the second implies the first.</summary>
    private static readonly string[] TypeScript = ["--experimental-strip-types", "--experimental-transform-types"];

    /// <summary>What has Node strip no types, and so take no TypeScript file as a test.</summary>
    private const string NoTypeScript = "--no-experimental-strip-types";

    /// <summary>The first Node of the 22 line that strips TypeScript's types where it is told nothing of it.</summary>
    private static readonly Version StripsIn22 = new(22, 18, 0);

    /// <summary>The first Node past the 22 line that strips TypeScript's types where it is told nothing of it, and every one after.</summary>
    private static readonly Version Strips = new(23, 6, 0);

    /// <summary>What <c>node --version</c> says.</summary>
    private static readonly Regex VersionLine = LinearRegex.Compile(@"^v(?<version>\d+\.\d+\.\d+)$");

    private static readonly IReadOnlySet<string> NodeFlags = RunnerOptions.Set(
        "--test --no-warnings --warnings --enable-source-maps --source-maps --experimental-vm-modules --experimental-strip-types "
        + "--no-experimental-strip-types --experimental-transform-types --experimental-json-modules --trace-warnings --trace-uncaught "
        + "--abort-on-uncaught-exception --disallow-code-generation-from-strings --test-force-exit --test-only --watch "
        + "--watch-preserve-output --test-update-snapshots --inspect-brk --no-deprecation");

    private static readonly RunnerOptions Options = new()
    {
        EndsAtTarget = true,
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
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("node's test runner reads a name as a regular expression of JavaScript's, matched anywhere in a test's name, which is not read here");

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
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = StartOf(tests.Command)!;
        var files = words.Targets.Count > 0
            ? Named(tests, words.Targets)
            : Found(tests, await TypedAsync(tests, words, cancellationToken).ConfigureAwait(false) ? [.. Endings, .. TypeScriptEndings] : Endings);

        return new TestListing(new SourceFiles(tests.Files, tests.Start).Units(files));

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
        static IReadOnlyList<string> Found(SplitTests tests, IReadOnlyList<string> endings)
            => [.. tests.Files.EnumerateFiles(tests.Start, recursive: true)
                .Select(file => Path.GetRelativePath(tests.Start, file).Replace('\\', '/'))
                .Where(file => !file.Split('/').Contains(Modules, StringComparer.Ordinal) && IsTestFile(file, endings))
                .Order(StringComparer.Ordinal)];

        // Node's default: **/{test,test/**/*,test-*,*[._-]test}.{js,mjs,cjs}, and ts, mts, cts where it strips types, of a file's
        // path below where it starts.
        static bool IsTestFile(string file, IReadOnlyList<string> endings)
        {
            var parts = file.Split('/');
            var name = parts[^1];

            if (endings.FirstOrDefault(ending => name.EndsWith(ending, StringComparison.Ordinal)) is not { } ending)
            {
                return false;
            }

            var stem = name[..^ending.Length];

            return parts[..^1].Contains(TestName, StringComparer.Ordinal)
                || stem == TestName
                || stem.StartsWith($"{TestName}-", StringComparison.Ordinal)
                || (stem.Length > TestName.Length && stem.EndsWith(TestName, StringComparison.Ordinal) && stem[^(TestName.Length + 1)] is '.' or '_' or '-');
        }
    }

    /// <summary>
    /// Whether Node takes TypeScript's files as tests too, as its runner's default pattern does where it strips their types
    /// (<c>lib/internal/test_runner/utils.js</c>, read in 22.12.0: <c>.ts</c>, <c>.mts</c> and <c>.cts</c> beside the others,
    /// where <c>--experimental-strip-types</c> holds). The last of <see cref="TypeScript"/> and <see cref="NoTypeScript"/>
    /// given says - in <c>NODE_OPTIONS</c>, which Node reads before its command line, then on the line; where none is, the
    /// Node that runs says by its version, asked of it: it strips types of itself from 22.18.0 of the 22 line and from 23.6.0
    /// on, read from Node's releases, not measured.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="words">Its command, read as Node's.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">Node did not say its version where it decides.</exception>
    private static async Task<bool> TypedAsync(SplitTests tests, RunnerWords words, CancellationToken cancellationToken)
    {
        bool? said = null;

        foreach (var option in EnvironmentOptions(tests.Variable("NODE_OPTIONS")).Concat(words.Options.Select(option => option.Name)))
        {
            said = TypeScript.Contains(option, StringComparer.Ordinal) ? true : option == NoTypeScript ? false : said;
        }

        if (said is { } given)
        {
            return given;
        }

        var answer = await tests.Ask(tests.Command with { Arguments = ["--version"] }, cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || VersionLine.Match(answer.Output.Trim()) is not { Success: true } line)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"node did not say which version it is - {answer.Said} - which says whether it takes TypeScript's files as tests. No test was run.");
        }

        var version = Version.Parse(line.Groups["version"].Value);

        return version >= Strips || (version.Major == StripsIn22.Major && version >= StripsIn22);
    }

    /// <summary>
    /// The words of <c>NODE_OPTIONS</c>, as Node reads them: apart where a blank stands outside quotes, a <c>"</c> beginning
    /// and ending what is quoted, and a backslash within quotes giving the character after it.
    /// </summary>
    /// <param name="options">What the variable holds; none where it is not set.</param>
    private static IEnumerable<string> EnvironmentOptions(string? options)
    {
        var word = new System.Text.StringBuilder();
        var (quoted, begun) = (false, false);

        for (var at = 0; at < (options?.Length ?? 0); at++)
        {
            var character = options![at];

            if (character == '\\' && quoted && at + 1 < options.Length)
            {
                character = options[++at];
            }
            else if (character == ' ' && !quoted)
            {
                if (begun)
                {
                    yield return word.ToString();
                    (word, begun) = (new System.Text.StringBuilder(), false);
                }

                continue;
            }
            else if (character == '"')
            {
                quoted = !quoted;
                continue;
            }

            word.Append(character);
            begun = true;
        }

        if (begun)
        {
            yield return word.ToString();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        // As many runs as hold the files, each with its own report, and Node's own report of the whole run on its console.
        return GivenText.Runs(
            Runner,
            units,
            unit => unit.Given!,
            GivenText.RoomOf(tests.Command),
            files =>
            {
                var run = next();
                var report = Path.Combine(run.Results, ReportName);
                var reporter = ShardReporters.UrlOf(ShardReporters.Write(tests.Files, run, ShardReporters.Node, ReporterFile));

                return run with
                {
                    Command = run.Command with
                    {
                        Arguments = StartOf(run.Command)!.With(
                            [$"{ReporterOption}={Tap}", $"{Destination}={Console}", $"{ReporterOption}={reporter}", $"{Destination}={report}"],
                            [.. files]),
                    },
                    Report = ShardReports.At(tests, report),
                };
            });
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => SourceFiles.ListedAs(test);

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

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
