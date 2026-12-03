using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Playwright Test's tests in shards, each source file of each of its projects a unit: listed by its <c>--list</c>, given
/// in a file under <c>--test-list</c>, and read back from its JSON report.
/// </summary>
/// <remarks>
/// <para>
/// Read from the source of Playwright 1.65.1 and from its release notes, by which 1.56 is the first that takes
/// <c>--test-list</c>. Measured with 1.65.1: its listing, a project's file listed with the projects it needs, its report
/// (<c>fixtures/shards/playwright</c>), and its tests run in shards that ran what its whole run did; 1.56 was not run, nor a
/// project that tears another down.
/// A listing loads every file and runs no test, no global setup and no web server. A
/// line of a test list is a project in brackets and a file, parted by <c>›</c> where the line holds one, each trimmed; a
/// line and a column at the end of a file's name are taken off it. A file's tests are run where it has a line, and, of
/// those another file defines for it, where that has one for the same project too. The list narrows what the command's
/// own paths, names and projects choose, and one that chooses nothing is no error, which is caught by what was reported. A
/// test left marked <c>only</c> keeps every other of its run from running and no listing says so, so its shard is red.
/// </para>
/// <para>
/// A project that others depend on, and one that tears another down, runs whole in every run that needs it, whatever was
/// chosen. No report says which those are, so where there are several projects each is listed again, by one file of it:
/// every other project in that listing is one it needs. Those are dealt to no shard (<see cref="TestListing.Needed"/>),
/// and what they write for the tests after them, each shard that needs them writes.
/// </para>
/// <para>
/// Each run starts by removing the directories its projects write to, another run's beside it among them, so each shard
/// is given one of its own. <c>--reporter</c> takes the place of every reporter the configuration names.
/// </para>
/// </remarks>
public sealed class PlaywrightShards : ITestShardStrategy
{
    /// <summary>What a run's report is called.</summary>
    public const string ReportName = "playwright-shard.json";

    /// <summary>What a run's tests write to, below its results directory, where the leg's command names nothing else.</summary>
    private const string OutputName = "output";

    private const string ListName = "playwright-list.json";
    private const string NeededName = "playwright-needed.txt";
    private const string Test = "test";
    private const string TestList = "--test-list";
    private const string Output = "--output";
    private const string Reporter = "--reporter";
    private const string Json = "json";
    private const string Parts = " › ";

    /// <summary>The first Playwright that reads the tests it runs from a file.</summary>
    private static readonly Version ReadsAFile = new(1, 56);

    private static readonly Regex VersionStart = LinearRegex.Compile(@"^(?<version>\d+\.\d+)");

    private static readonly Regex OfALine = LinearRegex.Compile(@":\d+\z");

    private static readonly string[] Modules = ["node_modules/@playwright/test/cli.js", "node_modules/playwright/cli.js", "node_modules/.bin/playwright"];

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set(
            "--add-reporter --browser --config -c --debug --global-timeout --grep -g --grep-invert -G --last-failed-file --max-failures "
            + "--only-changed --output --repeat-each --reporter --retries --run-agents --shard --shuffle --test-list --test-list-invert "
            + "--timeout --trace --tsconfig --ui-host --ui-port --update-snapshots -u --update-source-method --workers -j"),
        Flags = RunnerOptions.Set(
            "--fail-on-flaky-tests --forbid-only --fully-parallel --headed --ignore-snapshots --last-failed --list --no-deps "
            + "--pass-with-no-tests --quiet --ui -x"),
        Lists = RunnerOptions.Set("--project"),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["--shard"] = "which splits its tests again in each shard",
        [TestList] = "which is how each shard is given its tests, and Playwright takes it once",
        ["--last-failed"] = "with which it runs the tests that failed last, as the shards beside it write them",
        ["--ui"] = Waits,
        ["--debug"] = Waits,
    };

    private const string Waits = "with which it waits for a person";

    /// <inheritdoc/>
    public string Runner => "Playwright";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Playwright];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("Playwright reads a name as a regular expression of JavaScript's, matched anywhere in a test's name, which is not read here");

    /// <inheritdoc/>
    /// <remarks>Each unit of its file, one for each project that runs the file (<see cref="SourceFiles.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return StartOf(tests, tests.Command) is not null;
    }

    /// <inheritdoc/>
    /// <remarks>Playwright's own program, Node.js and the package managers that start it (<see cref="RunnerStart.ReadsNode"/>).</remarks>
    public bool Reads(string program) => RunnerStart.ReadsNode(program, "playwright");

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var words = Options.Read(start.Own);

        return start.Problem
            ?? words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (words.Values(Output).FirstOrDefault(output => ShardReports.Apart(tests, output) is not null) is { } apart
                ? $"its args give '{Output}' as '{apart}', which each shard would empty as it starts, and the others' files in it: name it under '{{resultsDir}}', or leave it out"
                : null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var words = Options.Read(start.Own);
        var sources = new SourceFiles(tests.Files, tests.Start);
        var listed = await FilesAsync([]).ConfigureAwait(false);
        var projects = listed.DistinctBy(file => file.Project, StringComparer.Ordinal).ToList();
        var needed = new HashSet<string>(StringComparer.Ordinal);

        if (projects.Count > 1 && !words.Gives("--no-deps"))
        {
            var list = Path.Combine(tests.Results, NeededName);

            foreach (var one in projects)
            {
                tests.Files.WriteAllTextAtomic(list, one.Lines() + "\n");
                needed.UnionWith((await FilesAsync([$"{TestList}={list}"]).ConfigureAwait(false)).Select(file => file.Project).Where(project => project != one.Project));
            }
        }

        return new TestListing(
        [
            .. listed.Where(file => !needed.Contains(file.Project))
                .Select(file => new TestUnit(NameOf(file.Project, file.Source), [.. file.Tests]) { Source = file.Source, Given = file.Lines() }),
        ])
        {
            Needed = listed.Where(file => needed.Contains(file.Project)).SelectMany(file => file.Tests).Select(test => test.Name).ToHashSet(StringComparer.Ordinal),
        };

        async Task<IReadOnlyList<ProjectFile>> FilesAsync(IReadOnlyList<string> added)
        {
            var list = Path.Combine(tests.Results, ListName);

            tests.Files.DeleteFile(list);

            var asked = Reporting(start, tests.Command, words.With([.. added, "--list", $"{Reporter}={Json}"], TargetsOf(words), Reporter, "--add-reporter"), list);
            var answer = await tests.Ask(asked, cancellationToken).ConfigureAwait(false);

            if (answer.ExitCode != 0 || !tests.Files.FileExists(list))
            {
                throw Unlisted($"could not list its tests as JSON: {answer.Said}");
            }

            var files = new OrderedDictionary<(string Project, string Below), ProjectFile>();
            var (_, version, problem) = PlaywrightReport.Read(() => tests.Files.OpenRead(list), test =>
            {
                if (!files.TryGetValue((test.Project, test.Below), out var file))
                {
                    files[(test.Project, test.Below)] = file = new ProjectFile(test.Project, test.Below, sources.Name(test.Source));
                }

                file.Defined.Add(test.Defined);
                file.Tests.Add(new ListedTest(NameOf(test.Project, file.Source, test.Title), string.Empty) { Off = test.Skipped });
            });

            if (problem is not null)
            {
                throw Unlisted($"wrote a listing that could not be read: {problem}");
            }

            return VersionStart.Match(version ?? string.Empty) is { Success: true } found && Version.Parse(found.Groups["version"].Value) >= ReadsAFile
                ? [.. files.Values]
                : throw Unlisted($"{version ?? "of no version it says"} reads no list of the tests it runs from a file, as {ReadsAFile} and later do");
        }

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"Playwright {why}. No test was run.");
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var run = next();
        var start = StartOf(tests, run.Command)!;
        var words = Options.Read(start.Own);
        var reporters = words.Values(Reporter).SelectMany(reporter => reporter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
        IReadOnlyList<string> output = words.Gives(Output) ? [] : [$"{Output}={Path.Combine(run.Results, OutputName)}"];
        var report = Path.Combine(run.Results, ReportName);

        // Each test is read against every line, so one that several files share is given once.
        tests.Files.WriteAllTextAtomic(run.Given, string.Concat(units.SelectMany(unit => unit.Given!.Split('\n')).Distinct(StringComparer.Ordinal).Select(line => line + "\n")));

        return
        [
            run with
            {
                Command = Reporting(
                    start,
                    run.Command,
                    words.With(
                        [$"{TestList}={run.Given}", .. output, $"{Reporter}={string.Join(',', (reporters.Count == 0 ? ["list"] : reporters).Append(Json).Distinct(StringComparer.Ordinal))}"],
                        TargetsOf(words),
                        Reporter),
                    report),
                Report = report,
            },
        ];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test is { Source: { } source, Project: { } project } ? [NameOf(project, source, test.Name)] : [];
    }

    /// <summary>
    /// How <paramref name="command"/> starts Playwright's tests, read in <paramref name="tree"/>; null where it does not, or not so
    /// that it is known: what a filter's units are given as, and what it is given already, is told by it
    /// (<see cref="FilterUnits"/>).
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => Started(RunnerStart.OfNode(tree, command, "playwright", Modules));

    /// <summary>How a command starts Playwright's tests, its own first word being what has it do so.</summary>
    private static RunnerStart? StartOf(SplitTests tests, TestCommand command) => Started(RunnerStart.OfNode(tests, command, "playwright", Modules));

    /// <summary>A start of Playwright's, as one of its tests, where its own first word has it test.</summary>
    private static RunnerStart? Started(RunnerStart? start)
        => start is { Own: [Test, ..] } ? start with { Before = [.. start.Before, Test], Own = [.. start.Own.Skip(1)] } : null;

    /// <summary>What the command is told to test, after a <c>--</c> where its options are ended by one.</summary>
    private static IReadOnlyList<string> TargetsOf(RunnerWords words) => words.Ended ? [RunnerOptions.Ends, .. words.Targets] : words.Targets;

    /// <summary>
    /// <paramref name="command"/> with the arguments given, its JSON report written to <paramref name="report"/>: both
    /// variables that name it, for the first is the later, and is the one read where there are both.
    /// </summary>
    private static TestCommand Reporting(RunnerStart start, TestCommand command, IReadOnlyList<string> own, string report)
        => start.Giving(command, own) with
        {
            Environment = new Dictionary<string, string>(command.Environment)
            {
                ["PLAYWRIGHT_JSON_OUTPUT_FILE"] = report,
                ["PLAYWRIGHT_JSON_OUTPUT_NAME"] = report,
            },
        };

    /// <summary>A file of a project, as Playwright's own lines name it, or a test of one.</summary>
    private static string NameOf(string project, params IReadOnlyList<string> parts) => string.Join(Parts, project.Length == 0 ? parts : [$"[{project}]", .. parts]);

    /// <summary>The line of a test list that names all of a project's tests a file defines, and nothing else.</summary>
    /// <exception cref="HarnessException">No line does.</exception>
    private static string LineOf(string project, string defined)
    {
        var separator = Parts.Trim();

        foreach (var named in new[] { project, defined })
        {
            if (named.Contains(separator, StringComparison.Ordinal) || named.AsSpan().IndexOfAny('\r', '\n') >= 0 || named.Trim() != named)
            {
                throw Unnamed(named, $"holds '{separator}' or a line's end, or begins or ends with a blank");
            }
        }

        return OfALine.IsMatch(defined) ? throw Unnamed(defined, "ends as the line of a file does") : $"[{project}]{Parts}{defined}";

        static HarnessException Unnamed(string name, string why)
            => new(HarnessExit.CommandFailed, $"No line of the list of tests Playwright reads names '{name}', which {why}. No test was run. Give it another name.");
    }

    /// <summary>A source file as one project holds it.</summary>
    /// <param name="project">The project, empty where it has no name.</param>
    /// <param name="below">The file, as Playwright names it.</param>
    /// <param name="source">The file, as a leg's source files are named.</param>
    private sealed class ProjectFile(string project, string below, string source)
    {
        public string Project => project;

        public string Source => source;

        /// <summary>Its tests, as they are listed.</summary>
        public List<ListedTest> Tests { get; } = [];

        /// <summary>The files that define them, as Playwright names them.</summary>
        public SortedSet<string> Defined { get; } = new(StringComparer.Ordinal);

        /// <summary>The lines of a test list that name its tests, the file's own first: without it, the others' would have none to load.</summary>
        public string Lines() => string.Join('\n', Defined.Prepend(below).Distinct(StringComparer.Ordinal).Select(defined => LineOf(project, defined)));
    }
}
