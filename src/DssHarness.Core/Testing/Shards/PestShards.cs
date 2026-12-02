using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Mutations;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Pest's tests in shards, each test file a unit: listed by PHPUnit's <c>--list-tests-xml</c>, which Pest takes, given by a
/// regular expression of their classes through <c>--filter</c>, and read back from the JUnit report of the run. Each closure
/// file is a PHPUnit class of Pest's own making, <c>P\</c> and its path from the project's root, and that class is the unit.
/// </summary>
/// <remarks>
/// <para>
/// Measured with Pest 5.3.7 (PHPUnit 13.4.7, PHP 8.4.28; <c>fixtures/shards/pest</c>) twice: with none of its plugins
/// registered, and with the 22 its Composer plugin registers, as a project that installs Pest has them. Its listing, what
/// its filter chooses, its JUnit report, PHPUnit's TeamCity log and its exit codes were the same both times; only what it
/// prints is its own printer's, and its own options (its shard, its workers, its mutation testing, its test impact
/// analysis, a new configuration) are read where the plugins are. The class of a file is lossy from its path - the basename without <c>.php</c> and cut at its
/// first dot, the path's first letter upper-cased, separators to backslashes, and every character that is not a letter, a digit
/// or a backslash removed - so the file of a unit is computed forward for each file below the test directory, as the listing
/// names the closure's file only as <c>eval()'d code</c>. Pest overrides PHPUnit's name filter: a test's name is its class
/// WITHOUT the <c>P\</c>, <c>::</c>, its description and its data set, so <c>--filter='/^(?:Class|Class)::/'</c> runs exactly
/// the files it names, and a class name with the prefix, a path or a bare word selects nothing or too much. The JUnit report
/// names each test by its description under a <c>testsuite</c> named by the class, so a reported test is told its unit by the
/// class the report gives it. Pest's own ways of choosing (<c>--dirty</c>, <c>--todo</c>, <c>--tia</c>, <c>--shard</c>, ...) and
/// PHPUnit's that a shard would repeat are refused before anything is built.
/// </para>
/// <para>
/// A test that depends on one of another file is skipped where that did not run before it, and passes; each run keeps
/// PHPUnit's TeamCity log, by which <see cref="DependenceSkips"/> tells it, as PHPUnit's strategy does. A run that finds no
/// test ends 1, which is a failure's code too, so a shard is never dealt nothing. An <c>arch()</c> test is a test like any
/// other, with its plugin or without. What runs no test of the project's, or runs it in workers, is refused; how
/// <c>--parallel</c> reports was not measured, for it is refused.
/// </para>
/// </remarks>
public sealed class PestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "pest-junit.xml";

    /// <summary>What a run's log of what it did is called where the leg's command names none of its own.</summary>
    public const string LogName = "pest-teamcity.txt";

    /// <summary>What a listing is written to, below its results directory.</summary>
    private const string ListName = "pest-list.xml";

    /// <summary>How a unit's tests are kept in the listing's <c>About</c>, for the log: <c>Class::method</c> as PHPUnit names them.</summary>
    private const string Method = "method=";

    private const string Program = "pest";

    private const string Prefix = "P\\";

    private const string Filter = "--filter";
    private const string Report = "--log-junit";
    private const string Log = "--log-teamcity";
    private const string List = "--list-tests-xml";
    private const string Directory = "--test-directory";

    /// <summary>
    /// What takes a value in the argument after it, as Pest 5.3.7's own help lists it with its plugins registered: PHPUnit's
    /// options, and Pest's own beside them.
    /// </summary>
    private static readonly IReadOnlySet<string> Takes = RunnerOptions.Set(
        "--bootstrap --extension --include-path --cache-directory --cache-result-file --generate-baseline --use-baseline --testsuite "
        + "--exclude-testsuite --group --exclude-group --covers --uses --requires-php-extension --list-tests-xml --filter --exclude-filter "
        + "--test-suffix --test-files-file --run-test-id --test-id-filter-file --default-time-limit --timeout --order-by --random-order-seed "
        + "--repeat --retry --columns --diff-context --log-junit --log-otr --log-teamcity --log-events-text --log-events-verbose-text "
        + "--testdox-html --testdox-text --test-directory --assignee --issue --ticket --pr --pull-request --ci-build-id --seed --memory-limit "
        + "--printer --configuration -c -d --coverage-filter --coverage-clover --coverage-openclover --coverage-cobertura --coverage-crap4j "
        + "--coverage-html --coverage-jsonl --coverage-php --coverage-text --coverage-xml");

    /// <summary>
    /// What takes no value, or one only after an <c>=</c> in its own argument: PHPUnit's, and those Pest's plugins add - its
    /// coverage's least and exact percentages, its mutation testing's and its test impact analysis's options.
    /// </summary>
    private static readonly IReadOnlySet<string> TakesNone = RunnerOptions.Set(
        "--path-coverage --branch-coverage --disable-coverage-ignore --disable-coverage-targeting --exclude-source-from-xml-coverage "
        + "--include-git-information --no-coverage --no-logging --only-summary-for-coverage-text --show-uncovered-for-coverage-text "
        + "--warm-coverage-cache --without-class-view --without-file-view --generate-configuration --migrate-configuration "
        + "--validate-configuration --stop-on-defect --stop-on-error --stop-on-failure --stop-on-warning --stop-on-risky --stop-on-deprecation "
        + "--stop-on-notice --stop-on-skipped --stop-on-incomplete --min --exactly --only-covered --update-snapshots --init --ai --baseline "
        + "--baselined --fresh --locally --refetch --no-tia --class --id --ignore --everything --covered-only --clear-cache --no-cache "
        + "--ignore-min-score-on-zero-mutations --stop-on-uncovered --stop-on-untested "
        + "--no-configuration --no-extensions --all --list-suites --list-groups --list-test-files --list-test-ids --list-tests --process-isolation "
        + "--globals-backup --static-backup --strict-coverage --require-coverage-contribution --strict-global-state --disallow-test-output "
        + "--enforce-time-limit --do-not-report-useless-tests --do-not-report-useless-tests --dont-report-useless-tests --ignore-baseline "
        + "--fail-on-empty-test-suite --fail-on-warning --fail-on-risky --fail-on-deprecation --fail-on-self-deprecation "
        + "--fail-on-direct-deprecation --fail-on-indirect-deprecation --fail-on-phpunit-deprecation --fail-on-phpunit-notice "
        + "--fail-on-phpunit-warning --fail-on-notice --fail-on-skipped --fail-on-incomplete --fail-on-all-issues "
        + "--do-not-fail-on-empty-test-suite --do-not-fail-on-warning --do-not-fail-on-risky --do-not-fail-on-deprecation "
        + "--do-not-fail-on-self-deprecation --do-not-fail-on-direct-deprecation --do-not-fail-on-indirect-deprecation "
        + "--do-not-fail-on-phpunit-deprecation --do-not-fail-on-phpunit-notice --do-not-fail-on-phpunit-warning --do-not-fail-on-notice "
        + "--do-not-fail-on-skipped --do-not-fail-on-incomplete --record-test-run-history --do-not-record-test-run-history --cache-test-index "
        + "--do-not-cache-test-index --ignore-dependencies --resolve-dependencies --random-order --reverse-order --stderr --no-progress "
        + "--no-results --no-output --display-incomplete --display-skipped --display-deprecations --display-phpunit-deprecations "
        + "--display-phpunit-notices --display-errors --display-notices --display-warnings --display-all-issues --reverse-list --compact "
        + "--teamcity --testdox --testdox-summary --debug --with-telemetry --profile --coverage --new --dirty --todo --todos --flaky --notes "
        + "--shard --update-shards --tia --filtered --mutate --arch --profanity --parallel -p --bail --colors -n --no-ansi -q --quiet");

    private static readonly RunnerOptions Options = new()
    {
        Valued = Takes,
        Flags = TakesNone,
        TakesOptions = true,
        Named = RunnerOptions.Begun(Takes, TakesNone),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        [Filter] = Chosen,
        ["--exclude-filter"] = Chosen,
        ["--group"] = Chosen,
        ["--exclude-group"] = Chosen,
        ["--run-test-id"] = Chosen,
        ["--test-id-filter-file"] = Chosen,
        ["--test-files-file"] = Chosen,
        ["--process-isolation"] = "with which it runs each test in a process of its own, and a shard's report is one process's",
        ["--parallel"] = Workers,
        ["-p"] = Workers,
        ["--bail"] = Stops,
        ["--stop-on-defect"] = Stops,
        ["--stop-on-error"] = Stops,
        ["--stop-on-failure"] = Stops,
        ["--stop-on-warning"] = Stops,
        ["--stop-on-risky"] = Stops,
        ["--stop-on-deprecation"] = Stops,
        ["--stop-on-notice"] = Stops,
        ["--stop-on-skipped"] = Stops,
        ["--stop-on-incomplete"] = Stops,
        ["--repeat"] = Again,
        ["--retry"] = Again,
        [List] = "with which it lists its tests and runs none",
        ["--list-tests"] = "with which it lists its tests and runs none",
        ["--list-test-files"] = "with which it lists its files and runs none",
        ["--list-test-ids"] = "with which it lists its tests and runs none",
        ["--list-groups"] = "with which it lists and runs none",
        ["--list-suites"] = "with which it lists and runs none",
        [Report] = "with which it writes a report where each shard would write over the others': each shard names its own",
        [Log] = "with which it writes a log where each shard would write over the others': each shard names its own",
        ["--log-otr"] = "with which it writes a report where each shard would write over the others': each shard names its own",
        ["--dirty"] = "with which it chooses its tests from what changed in the repository",
        ["--todo"] = "with which it runs only the tests marked todo",
        ["--todos"] = "with which it runs only the tests marked todo",
        ["--flaky"] = "with which it runs only the tests that were flaky",
        ["--notes"] = "with which it chooses its tests by their notes",
        ["--assignee"] = "with which it chooses its tests by who is assigned to them",
        ["--issue"] = "with which it chooses its tests by their issue",
        ["--ticket"] = "with which it chooses its tests by their ticket",
        ["--pr"] = "with which it chooses its tests by their pull request",
        ["--pull-request"] = "with which it chooses its tests by their pull request",
        ["--shard"] = "which splits its tests again in each shard",
        ["--update-shards"] = "with which it rewrites its shard timings",
        ["--tia"] = "with which it chooses its tests by what changed, as this harness does",
        ["--filtered"] = "with which it chooses its tests by what they are",
        ["--mutate"] = "with which it mutates the code its tests cover, and runs no test alone",
        ["--new"] = "with which it runs only the tests that are new",
        ["--init"] = "with which it writes a configuration of its own and runs no test",
        ["--ai"] = "with which it runs a snippet of code as a test, and none of the project's",
        ["--baseline"] = "with which it prints where its test impact analysis is kept and runs no test",
        ["--generate-configuration"] = "with which it writes a configuration and runs no test",
        ["--migrate-configuration"] = "with which it rewrites its configuration and runs no test",
        ["--validate-configuration"] = "with which it checks its configuration and runs no test",
        ["--warm-coverage-cache"] = "with which it fills its coverage cache and runs no test",
    };

    private const string Chosen = "with which it chooses its tests again in each shard, and a shard is given whole files";
    private const string Workers = "with which it runs its files in workers of its own, and a shard's report is one process's";
    private const string Stops = "with which it stops before its last test, and a shard would report fewer than it was dealt";
    private const string Again = "with which it runs a test more than once, and its report would name it more often than it was listed";

    /// <inheritdoc/>
    public string Runner => "Pest";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return StartOf(tests.Command) is not null;
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;
        var words = Options.Read(start.Own);

        return start.Problem
            ?? words.UnclearProblem
            ?? words.Refused(Refused);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;
        var words = Options.Read(start.Own);
        var list = Path.Combine(tests.Results, ListName);

        tests.Files.DeleteFile(list);

        var answer = await tests.Ask(start.Giving(tests.Command, words.With([$"{List}={list}"], null, Report, Log)), cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Files.FileExists(list))
        {
            throw Unlisted($"did not list its tests as XML: {answer.Said}");
        }

        string? problem = null;
        var classes = new List<(string Name, string? File)>();
        var methods = new List<(string Class, string Id, string Name)>();

        try
        {
            using var text = new StreamReader(tests.Files.OpenRead(list), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var reader = JUnitReport.ReaderOf(text);

            if (JUnitReport.RootOf(reader) is not "testSuite" and var root)
            {
                problem = $"the root of what it wrote is '{root}', and a listing's is 'testSuite'";
            }
            else
            {
                JUnitReport.ElementsOf(reader, () => reader.LocalName == "testClass", element =>
                {
                    var name = (string?)element.Attribute("name") ?? string.Empty;
                    var file = (string?)element.Attribute("file");

                    classes.Add((name, file is null || file.Contains("'d code", StringComparison.Ordinal) ? null : file));

                    foreach (var method in element.Elements().Where(method => method.Name.LocalName == "testMethod"))
                    {
                        methods.Add((name, (string?)method.Attribute("id") ?? string.Empty, (string?)method.Attribute("name") ?? string.Empty));
                    }
                });
            }
        }
        catch (XmlException ex)
        {
            problem = JUnitReport.Unread(ex, () => new StreamReader(tests.Files.OpenRead(list), Encoding.UTF8, detectEncodingFromByteOrderMarks: true));
        }

        if (problem is not null)
        {
            throw Unlisted($"could not list its tests: {problem}");
        }

        if (classes.FirstOrDefault(group => !group.Name.StartsWith(Prefix, StringComparison.Ordinal) && group.File is null) is { } unplaced)
        {
            throw Unlisted($"lists the class '{unplaced.Name}' with no file, and no unit can be given for it");
        }

        var sources = new SourceFiles(tests.Files, tests.Start);
        var files = Files(tests, words);

        return new TestListing(
            [.. classes.Select(group => new TestUnit(group.Name, [])
            {
                Source = sources.Name(group.File ?? files.GetValueOrDefault(group.Name) ?? throw Unlisted($"lists the class '{group.Name}', and no file below its test directory has that name in Pest's way: name the file as its class, or start Pest with its --test-directory")),
                Given = System.Text.RegularExpressions.Regex.Escape(group.Name[Prefix.Length..]),
            })],
            [.. methods.Select(method => $"{Method}{method.Class}::{method.Name}")]);

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"Pest {why}. No test was run.");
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
            unit => unit.Given!,
            GivenText.RoomOf(tests.Command),
            classes =>
            {
                var run = next();
                var start = StartOf(run.Command)!;
                var words = Options.Read(start.Own);
                var report = Path.Combine(run.Results, ReportName);
                var log = Path.Combine(run.Results, LogName);
                var command = start.Giving(run.Command, words.With([$"{Report}={report}", $"{Log}={log}", $"{Filter}=/^(?:{string.Join('|', classes)})::/"], null, Filter, "--exclude-filter", Report, Log));

                return run with
                {
                    Command = command,
                    Report = ShardReports.At(tests, report),
                    About = [ShardReports.At(tests, log), .. classes.SelectMany(given => (string[])[Regex.Unescape(given), $"{Prefix}{Regex.Unescape(given)}"])],
                };
            },
            given => given.Length + 1);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A reported test is of the class the report gives it, which is the unit's name with its backslashes as dots, and its name
    /// is the description, which may hold a dot of its own: so each class its whole dotted name may begin with is told, the
    /// longest first, with Pest's prefix and without it, and the listing says which is a unit. A class's name holds no dot.
    /// </remarks>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return Owners(test.Full);

        static IEnumerable<string> Owners(string full)
        {
            for (var at = full.LastIndexOf('.'); at > 0; at = full.LastIndexOf('.', at - 1))
            {
                var owner = Dotted(full[..at]);

                yield return $"{Prefix}{owner}";
                yield return owner;
            }
        }
    }

    /// <inheritdoc/>
    public string? Otherwise(SplitTests tests, TestListing listing, ShardRun run)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(run);

        var log = Path.GetRelativePath(run.Results, run.About[0]).Replace('\\', '/');
        var (wanted, unread) = DependenceSkips.Read(tests.Files, run, log, run.About.Skip(1).ToHashSet(StringComparer.Ordinal));

        if (unread is not null)
        {
            return unread;
        }

        // The log names a dependency as PHPUnit does, by the class and the method; the listing kept them so.
        var listed = listing.About.Where(entry => entry.StartsWith(Method, StringComparison.Ordinal)).Select(entry => entry[Method.Length..]).ToHashSet(StringComparer.Ordinal);

        return DependenceSkips.Problem("Pest", wanted, listed, log);
    }

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return Holding(listing, test.Path);
    }

    /// <summary>The units that hold a test the graph places in the file at <paramref name="path"/>: the unit of that file, whatever its tests.</summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="path">The test's file, from the tree's root, with <c>/</c> between.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, string path)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(path);

        return listing.Units.Where(unit => SourceFiles.Holds(unit.Source, path));
    }

    /// <summary>How <paramref name="command"/> starts Pest: PHP given Pest's file, or Pest's own program; null where it does not.</summary>
    /// <param name="command">The command.</param>
    private static RunnerStart? StartOf(TestCommand command)
    {
        var arguments = command.Arguments;

        if (IsPest(command.Program))
        {
            return new RunnerStart { Program = command.Program, Before = [], Own = arguments, Problem = command.Program.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? $"'{command.Program}' {Batch}" : null };
        }

        if (Path.GetFileName(command.Program.Replace('\\', '/')) is not { } name || !IsPhp(name))
        {
            return null;
        }

        var at = 0;

        while (at < arguments.Count && arguments[at].StartsWith('-'))
        {
            if (arguments[at] is "-d" or "-c")
            {
                at++;
            }
            else if (arguments[at] != "-n" && !arguments[at].StartsWith("-d", StringComparison.Ordinal))
            {
                return null;
            }

            at++;
        }

        return at < arguments.Count && IsPest(arguments[at])
            ? new RunnerStart
            {
                Program = command.Program,
                Before = [.. arguments.Take(at + 1)],
                Own = [.. arguments.Skip(at + 1)],
                Problem = arguments[at].EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ? $"'{command.Program} {arguments[at]}' {Batch}" : null,
            }
            : null;
    }

    private const string Batch = "is a batch file, whose arguments cmd.exe reads again, and each shard's filter holds what cmd reads as its own: start PHP, and give it the path of Pest";

    private static bool IsPest(string path) => string.Equals(Path.GetFileName(path.Replace('\\', '/')), Program, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="name"/> is PHP's program: <c>php</c>, a version's, with <c>.exe</c> or without.</summary>
    /// <param name="name">The program's file name.</param>
    private static bool IsPhp(string name)
    {
        var stem = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

        return string.Equals(stem, "php", StringComparison.OrdinalIgnoreCase)
            || (stem.StartsWith("php", StringComparison.OrdinalIgnoreCase) && stem[3..].All(character => char.IsDigit(character) || character is '.' or '-'));
    }

    /// <summary>
    /// The file of each class Pest makes of a file below its test directory, computed forward as Pest names it; a class whose
    /// file the listing names is not looked for.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="words">The command's own arguments, read.</param>
    private static Dictionary<string, string> Files(SplitTests tests, RunnerWords words)
    {
        var directory = Path.GetFullPath(words.Values(Directory).LastOrDefault() ?? "tests", tests.Start);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            foreach (var file in tests.Files.EnumerateFiles(directory, recursive: true).Where(file => file.EndsWith(".php", StringComparison.Ordinal)))
            {
                files.TryAdd(ClassOf(Path.GetRelativePath(tests.Start, file)), file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What cannot be read names nothing: a class whose file is not named is refused for it.
        }

        return files;
    }

    /// <summary>Pest's own rule for the class it makes of the file at <paramref name="path"/> (<c>Factories\TestCaseFactory.php</c> 91-109): its path from the root with its first letter upper-cased, the basename without <c>.php</c> and cut at its first dot, the separators backslashes, and nothing left but letters, digits and backslashes, under <c>P\</c>.</summary>
    /// <param name="path">The file's path from the tests' start.</param>
    internal static string ClassOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var whole = path.Replace('\\', '/');
        var slash = whole.LastIndexOf('/');
        var basename = whole[(slash + 1)..];
        var folder = slash >= 0 ? whole[..slash] : string.Empty;

        if (basename.EndsWith(".php", StringComparison.Ordinal))
        {
            basename = basename[..^4];
        }

        var dot = basename.IndexOf('.', StringComparison.Ordinal);

        if (dot >= 0)
        {
            basename = basename[..dot];
        }

        var upper = folder.Length > 0 ? char.ToUpperInvariant(folder[0]) + folder[1..] : folder;
        var spelled = $"{upper}/{basename}";

        return Prefix + new string([.. spelled.Select(character => character == '/' ? '\\' : character).Where(character => char.IsLetterOrDigit(character) || character == '\\')]);
    }

    private static string Dotted(string owner) => owner.Replace('.', '\\');
}
