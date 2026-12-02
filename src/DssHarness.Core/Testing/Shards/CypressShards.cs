using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Cypress's tests in shards, each spec file a unit: the files are found by their names as Cypress's configuration's
/// <c>specPattern</c> says (its default where no configuration names one), given one run a file through <c>--spec</c>, and read
/// back from the JSON of its Mocha reporter. <b>Nothing of this was measured: Cypress is not downloaded</b>, and every fact
/// here rests on Cypress's official documentation alone. Where its report names no file, a shard is red and says so, never a
/// wrong pass.
/// </summary>
/// <remarks>
/// <para>
/// Documented, not measured. <c>cypress run</c> takes <c>--spec</c> as a comma-separated list of spec files, each of which must
/// also match the configuration's <c>specPattern</c> to run; the default is <c>cypress/e2e/**/*.cy.{js,jsx,ts,tsx}</c>. Cypress
/// has no way to list its specs without running them, so they are found here by name: from the pattern where the configuration
/// file writes it as a literal, a string or an array of strings, and from the default where there is no configuration file. A
/// configuration that computes its pattern refuses the leg, naming why. The documentation does not say that its reports name a
/// test's file, so each unit is given a run of its own - every test a run's report names is of the one spec it was given - and
/// the report is the JSON of Mocha's reporter (<c>--reporter json</c>), which the harness reads where it names each test's file
/// and holds red where it names none.
/// </para>
/// </remarks>
public sealed class CypressShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "cypress.json";

    private const string Program = "cypress";

    private const string Run = "run";

    private const string Spec = "--spec";

    /// <summary>The default pattern of the documented configuration.</summary>
    private const string DefaultPattern = "cypress/e2e/**/*.cy.{js,jsx,ts,tsx}";

    private static readonly string[] Modules = ["node_modules/cypress/bin/cypress"];

    /// <summary>The configuration files Cypress reads, in the order it reads them.</summary>
    private static readonly string[] Configurations = ["cypress.config.js", "cypress.config.mjs", "cypress.config.cjs", "cypress.config.ts"];

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set("--config --config-file --browser --spec --reporter --reporter-options --tag --key --ci-build-id --group --env --port --host --project"),
        Flags = RunnerOptions.Set("--headed --no-exit --dev --headless --record --parallel --quiet"),
        Lists = RunnerOptions.Set("--env"),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        [Spec] = "with which it chooses its spec files again in each shard",
        ["--config"] = "with which it changes the pattern its spec files are found by, and the files are found here from the configuration's",
        ["--config-file"] = "with which it names another configuration, whose pattern the files are found here without",
        ["--parallel"] = "with which Cypress's service splits the spec files itself",
        ["--record"] = "with which it sends its run to Cypress's service",
        ["--group"] = "with which Cypress's service splits the spec files itself",
        ["--tag"] = "with which Cypress's service splits the spec files itself",
        ["--reporter"] = "with which it names a reporter of its own, and each shard is given the one that writes its report",
        ["--reporter-options"] = "with which it names what its reporter writes, and each shard names its own",
        ["--headed"] = "with which it opens a browser window, and a leg's tests are run where no one watches",
    };

    private static readonly Regex Literal = LinearRegex.Compile(
        @"\b(?<key>specPattern|excludeSpecPattern)\s*:\s*(?:'(?<one>[^'\r\n]*)'|""(?<two>[^""\r\n]*)""|\[(?<many>[^\]]*)\])");

    private static readonly Regex Quoted = LinearRegex.Compile(@"'(?<one>[^'\r\n]*)'|""(?<two>[^""\r\n]*)""");

    /// <inheritdoc/>
    public string Runner => "Cypress";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Cypress];

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        // Known by how it is started, whatever its command: one that is not `run` is refused by Problem, naming why.
        return StartOf(tests, tests.Command) is not null;
    }

    /// <inheritdoc/>
    /// <remarks>Cypress's own program, Node.js and the package managers that start it (<see cref="RunnerStart.ReadsNode"/>).</remarks>
    public bool Reads(string program) => RunnerStart.ReadsNode(program, Program);

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var words = Options.Read(start.Own);

        return start.Problem
            ?? words.UnclearProblem
            ?? words.Refused(Refused)
            // Without `run` Cypress opens its console application or prints its help: no leg's tests run so.
            ?? (words.Targets.FirstOrDefault() switch
            {
                Run => null,
                null => $"its args give cypress no command, and it runs its specs given '{Run}' alone",
                var first => $"its args have cypress run '{first}', and not its specs alone: give '{Run}'",
            })
            ?? (Configuration(tests) is { } file && Literals(tests.Files.ReadAllText(Path.Combine(tests.Start, file)), "specPattern") is not { Count: > 0 }
                ? $"'{file}' writes its specPattern in a way that cannot be read as text, and the spec files are found by it: write the pattern as a string or an array of strings"
                : null);
    }

    /// <inheritdoc/>
    public Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var text = Configuration(tests) is { } file ? tests.Files.ReadAllText(Path.Combine(tests.Start, file)) : null;
        IReadOnlyList<string> patterns = text is null ? [DefaultPattern] : Literals(text, "specPattern");
        IReadOnlyList<string> leftOut = text is null ? [] : Literals(text, "excludeSpecPattern");
        var pattern = patterns.Select(one => LinearRegex.Compile(Glob.Of(one))).ToList();
        var exclude = leftOut.Select(one => LinearRegex.Compile(Glob.Of(one))).ToList();
        var files = tests.Files.EnumerateFiles(tests.Start, recursive: true)
            .Select(file => Path.GetRelativePath(tests.Start, file).Replace('\\', '/'))
            .Where(file => !file.Split('/').Any(part => part == "node_modules"))
            .Where(file => pattern.Any(one => one.IsMatch(file)) && !exclude.Any(one => one.IsMatch(file)))
            .Order(StringComparer.Ordinal);

        return Task.FromResult(new TestListing(new SourceFiles(tests.Files, tests.Start).Units(files)));
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        // One run a unit: a run's report is of the one spec it was given, whatever it names of files.
        return
        [
            .. units.Select(unit =>
            {
                var run = next();
                var start = StartOf(tests, run.Command)!;
                var report = Path.Combine(run.Results, ReportName);

                var words = Options.Read(start.Own);

                // Its targets begin with its command, `run`, and come before its options as the command gives them; the
                // spec is given by its option.
                return run with
                {
                    Command = start.Giving(run.Command, [.. words.Targets, .. words.With([Spec, unit.Given!, "--reporter", "json", "--reporter-options", $"output={report}"], [])]),
                    Report = ShardReports.At(tests, report, tests.Start),
                };
            }),
        ];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => SourceFiles.ListedAs(test);

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <summary>The units that hold a test the graph places in the file at <paramref name="path"/>: the unit of that file.</summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="path">The test's file, from the tree's root, with <c>/</c> between.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, string path)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(path);

        return ListingIndex.OfFile(listing, path);
    }

    /// <summary>How <paramref name="command"/> starts Cypress, read in <paramref name="tree"/>; null where it does not.</summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => RunnerStart.OfNode(tree, command, Program, Modules);

    private static RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfNode(tests, command, Program, Modules);

    /// <summary>The configuration file Cypress reads below where the tests start, the first of its names there.</summary>
    /// <param name="tests">The leg's tests.</param>
    private static string? Configuration(SplitTests tests) => Configurations.FirstOrDefault(name => tests.Files.FileExists(Path.Combine(tests.Start, name)));

    /// <summary>The literals a configuration writes for <paramref name="key"/>: a string, or each string of an array of them.</summary>
    /// <param name="text">The configuration's text.</param>
    /// <param name="key">The key.</param>
    private static IReadOnlyList<string> Literals(string text, string key)
        =>
        [
            .. Literal.Matches(text).Where(match => match.Groups["key"].Value == key).SelectMany(match => match.Groups["many"].Value is { Length: > 0 } many
                ? Quoted.Matches(many).Select(inner => inner.Groups["one"].Value is { Length: > 0 } one ? one : inner.Groups["two"].Value)
                : [match.Groups["one"].Value is { Length: > 0 } one ? one : match.Groups["two"].Value]),
        ];

    /// <summary>
    /// A pattern as Cypress's documentation writes one, as the regular expression that reads the same paths: <c>**</c> any
    /// depth of directories, <c>*</c> within a name, <c>?</c> one character of a name, <c>{a,b}</c> one of the two, and every
    /// other character itself. Documented shapes alone; nothing here was measured.
    /// </summary>
    private static class Glob
    {
        /// <summary><paramref name="pattern"/> as a regular expression, anchored at both ends.</summary>
        /// <param name="pattern">The documented pattern.</param>
        public static string Of(string pattern)
        {
            ArgumentNullException.ThrowIfNull(pattern);

            var text = new System.Text.StringBuilder("^");
            var open = 0;

            for (var at = 0; at < pattern.Length; at++)
            {
                switch (pattern[at])
                {
                    case '{':
                        open++;
                        text.Append("(?:");
                        break;
                    case ',' when open > 0:
                        text.Append('|');
                        break;
                    case '}' when open > 0:
                        open--;
                        text.Append(')');
                        break;
                    case '*':
                        if (at + 1 < pattern.Length && pattern[at + 1] == '*')
                        {
                            if (at + 2 < pattern.Length && pattern[at + 2] == '/')
                            {
                                // "**/" is any depth of directories, and none.
                                text.Append("(?:.*/)?");
                                at += 2;
                            }
                            else
                            {
                                text.Append(".*");
                                at++;
                            }
                        }
                        else
                        {
                            text.Append("[^/]*");
                        }
                        break;
                    case '?':
                        text.Append("[^/]");
                        break;
                    default:
                        text.Append(Regex.Escape(pattern[at].ToString()));
                        break;
                }
            }

            return text.Append('$').ToString();
        }
    }
}
