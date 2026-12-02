using System.Text.RegularExpressions;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Cypress's tests in shards, from its official documentation alone - <b>nothing of this was measured: Cypress is not
/// downloaded</b>: each spec file a unit, found by its name as the configuration's <c>e2e</c> testing type's
/// <c>specPattern</c> says (its default where that names none), given one run a file through <c>--spec</c>, and read back
/// from the JUnit report of the <c>junit</c> reporter Cypress bundles.
/// </summary>
/// <remarks>
/// <para>
/// Documented, not measured. <c>cypress run</c> runs the end-to-end testing type unless told <c>--component</c>, which is
/// refused here, and takes <c>--spec</c> as a comma-separated list of spec files, each of which must also match the type's
/// <c>specPattern</c> to run; the default is <c>cypress/e2e/**/*.cy.{js,jsx,ts,tsx}</c>, and a run reads its project from a
/// configuration file, <c>cypress.config.js</c>, <c>.mjs</c>, <c>.cjs</c> or <c>.ts</c>, without which it runs none. Cypress
/// has no way to list its specs without running them, so they are found here by name: from the <c>specPattern</c> and the
/// <c>excludeSpecPattern</c> the configuration's <c>e2e</c> block writes as a literal - a string or an array of strings - and
/// from the default where that block writes no <c>specPattern</c>; never from its component block, nor from a comment. Its
/// file is read by JavaScript's and TypeScript's rules (<see cref="JsLexer"/>): the <c>e2e</c> key of the object a
/// configuration exports or gives to <c>defineConfig</c>. A configuration that computes either - a name, a call, a template
/// with a hole, a spread into the block - refuses the leg, naming why, as does a pattern that holds what is read here as
/// nothing but itself and Cypress's patterns read otherwise (<c>[ ] ( ) !</c>).
/// </para>
/// <para>
/// The documentation shows the <c>junit</c> reporter given its file by <c>--reporter-options mochaFile=</c>, and a JUnit
/// report names each test, not its file: each unit is given a run of its own, whose report is of the one spec it was given
/// (<see cref="ShardRun.Source"/>).
/// </para>
/// </remarks>
public sealed class CypressShards : ITestShardStrategy
{
    /// <summary>What a run's report is called.</summary>
    public const string ReportName = "cypress.xml";

    private const string Program = "cypress";

    private const string Run = "run";

    private const string Spec = "--spec";

    private const string SpecPattern = "specPattern";

    private const string ExcludeSpecPattern = "excludeSpecPattern";

    /// <summary>The default pattern of the documented end-to-end testing type.</summary>
    private const string DefaultPattern = "cypress/e2e/**/*.cy.{js,jsx,ts,tsx}";

    /// <summary>What a pattern holds that Cypress reads as more than itself, and is read here as nothing but itself.</summary>
    private const string Unread = "[]()!";

    private static readonly string[] Modules = ["node_modules/cypress/bin/cypress"];

    /// <summary>The configuration files Cypress reads, in the order it reads them.</summary>
    private static readonly string[] Configurations = ["cypress.config.js", "cypress.config.mjs", "cypress.config.cjs", "cypress.config.ts"];

    /// <summary>Each option by its whole name, of the letters its documentation gives some.</summary>
    private static readonly Dictionary<string, string> Whole = new(StringComparer.Ordinal)
    {
        ["-b"] = "--browser",
        ["-c"] = "--config",
        ["-C"] = "--config-file",
        ["-e"] = "--env",
        ["-k"] = "--key",
        ["-p"] = "--port",
        ["-P"] = "--project",
        ["-q"] = "--quiet",
        ["-r"] = "--reporter",
        ["-o"] = "--reporter-options",
        ["-s"] = Spec,
        ["-t"] = "--tag",
    };

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set("--config --config-file --browser --spec --reporter --reporter-options --tag --key --ci-build-id --group --env --port --host --project"),
        Flags = RunnerOptions.Set("--headed --no-exit --dev --headless --record --parallel --quiet --e2e --component"),
        Lists = RunnerOptions.Set("--env"),
        Named = option => Whole.GetValueOrDefault(option, option),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        [Spec] = "with which it chooses its spec files again in each shard",
        ["--config"] = "with which it changes the pattern its spec files are found by, and the files are found here from the configuration's",
        ["--config-file"] = "with which it names another configuration, whose pattern the files are found here without",
        ["--project"] = "with which it reads its project, and finds its spec files, in another directory than its tests start in: start them there",
        ["--component"] = "with which it runs its component specs, and only its end-to-end specs are found here",
        ["--parallel"] = "with which Cypress's service splits the spec files itself",
        ["--record"] = "with which it sends its run to Cypress's service",
        ["--group"] = "with which Cypress's service splits the spec files itself",
        ["--tag"] = "with which Cypress's service splits the spec files itself",
        ["--reporter"] = "with which it names a reporter of its own, and each shard is given the one that writes its report",
        ["--reporter-options"] = "with which it names what its reporter writes, and each shard names its own",
        ["--headed"] = "with which it opens a browser window, and a leg's tests are run where no one watches",
    };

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
            ?? PatternsOf(tests).Unread;
    }

    /// <inheritdoc/>
    public Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (patterns, leftOut, unread) = PatternsOf(tests);

        if (unread is not null)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"Cypress's spec files could not be found: {unread}. No test was run.");
        }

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

        // One run a unit: a run's report is of the one spec it was given, which its JUnit report does not name.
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
                    Command = start.Giving(run.Command, [.. words.Targets, .. words.With([Spec, unit.Given!, "--reporter", "junit", "--reporter-options", $"mochaFile={report}"], [])]),
                    Report = ShardReports.At(tests, report, tests.Start),
                    Source = unit.Given,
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

    /// <summary>
    /// The patterns the spec files are found by, and those that leave some out, as the configuration Cypress reads below where
    /// the tests start says; or why they cannot be known, to end a sentence that names the leg's tests.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    private static (IReadOnlyList<string> Patterns, IReadOnlyList<string> LeftOut, string? Unread) PatternsOf(SplitTests tests)
    {
        if (Configurations.FirstOrDefault(name => tests.Files.FileExists(Path.Combine(tests.Start, name))) is not { } file)
        {
            return ([], [], $"no configuration file of Cypress's ({string.Join(", ", Configurations)}) is where its tests start, and Cypress runs none without one");
        }

        using var text = CodeText.Of(tests.Files.ReadAllText(Path.Combine(tests.Start, file)));
        var read = E2e.Read(JsLexer.Scan(text, markup: false).Scan);

        if (read.Unread is { } why)
        {
            return ([], [], $"'{file}' {why}, and the spec files are found by it: write it as a string or an array of strings in its e2e block");
        }

        IReadOnlyList<string> patterns = read.Patterns ?? [DefaultPattern];
        IReadOnlyList<string> leftOut = read.LeftOut ?? [];

        return patterns.Concat(leftOut).FirstOrDefault(pattern => pattern.AsSpan().IndexOfAny(Unread) >= 0) is { } unread
            ? ([], [], $"'{file}' writes the pattern '{unread}', whose {string.Join(", ", Unread.Where(character => unread.Contains(character, StringComparison.Ordinal)).Select(character => $"'{character}'"))} Cypress reads as more than a character, and the spec files are found here by '*', '**', '?' and '{{a,b}}' alone: write it with those")
            : (patterns, leftOut, null);
    }

    /// <summary>What a configuration's <c>e2e</c> block writes of the patterns its spec files are found by.</summary>
    private static class E2e
    {
        /// <summary>
        /// Reads the <c>e2e</c> key of the object a configuration exports or gives a call - one whose brace follows a
        /// <c>(</c>, a <c>=</c> or <c>default</c> - and of it the patterns: each <see langword="null"/> where the block writes no
        /// such key, and why they cannot be read where it computes the block or either of them.
        /// </summary>
        /// <param name="scan">The configuration's tokens.</param>
        public static (IReadOnlyList<string>? Patterns, IReadOnlyList<string>? LeftOut, string? Unread) Read(ScannedText scan)
        {
            var opened = new Stack<int>();
            var found = new List<int>();

            for (var at = 0; at < scan.Count; at++)
            {
                if (scan.Opens(at))
                {
                    opened.Push(at);
                }
                else if ((scan.Is(at, "}") || scan.Is(at, ")") || scan.Is(at, "]")) && opened.Count > 0)
                {
                    opened.Pop();
                }
                else if (Key(scan, at) == "e2e" && opened.TryPeek(out var open) && scan.Is(open, "{") && Exported(scan, open))
                {
                    found.Add(at);
                }
            }

            return found switch
            {
                [] => (null, null, null),
                [var key] => scan.Is(key + 2, "{")
                    ? Block(scan, key + 2)
                    : (null, null, "computes its e2e block, where its spec files' pattern is"),
                _ => (null, null, "writes its e2e block more than once"),
            };
        }

        /// <summary>Whether the object whose brace is at <paramref name="open"/> is one a configuration exports or gives a call.</summary>
        private static bool Exported(ScannedText scan, int open)
            => scan.Previous(open) is var before and >= 0 && (scan.Is(before, "(") || scan.Is(before, "=") || scan.Is(before, "default"));

        /// <summary>The name of the key at <paramref name="at"/>, written as a name or a plain string and followed by <c>:</c>; null where it is none.</summary>
        private static string? Key(ScannedText scan, int at)
            => scan.Is(at + 1, ":") && (scan.IsName(at) ? scan.Text(at) : scan.Value(at)) is { } name ? name : null;

        /// <summary>The patterns of the block whose brace is at <paramref name="open"/>.</summary>
        private static (IReadOnlyList<string>? Patterns, IReadOnlyList<string>? LeftOut, string? Unread) Block(ScannedText scan, int open)
        {
            var close = Math.Min(scan.Past(open) - 1, scan.Count);
            IReadOnlyList<string>? patterns = null, leftOut = null;

            for (var at = open + 1; at < close; at = Next(scan, at, close) + 1)
            {
                if (scan.Is(at, "..."))
                {
                    return (null, null, "spreads another object into its e2e block, which may give its spec files' pattern");
                }

                var key = Key(scan, at) ?? (scan.IsName(at) ? scan.Text(at) : null);

                if (key is not (SpecPattern or ExcludeSpecPattern))
                {
                    continue;
                }

                if (!scan.Is(at + 1, ":") || Strings(scan, at + 2, Next(scan, at, close)) is not { } values)
                {
                    return (null, null, $"computes its {key}");
                }

                if (key == SpecPattern)
                {
                    patterns = values;
                }
                else
                {
                    leftOut = values;
                }
            }

            return (patterns, leftOut, null);
        }

        /// <summary>Where the entry of the block that begins at <paramref name="at"/> ends: its <c>,</c>, or the block's end.</summary>
        private static int Next(ScannedText scan, int at, int close)
        {
            while (at < close && !scan.Is(at, ","))
            {
                at = scan.Opens(at) ? scan.Past(at) : at + 1;
            }

            return at;
        }

        /// <summary>
        /// The strings of the value from <paramref name="at"/> to <paramref name="end"/>: one plain string, or an array of
        /// them; null where it is anything else.
        /// </summary>
        private static IReadOnlyList<string>? Strings(ScannedText scan, int at, int end)
        {
            if (end == at + 1)
            {
                return scan.Value(at) is { } one ? [one] : null;
            }

            if (!scan.Is(at, "[") || scan.Past(at) != end)
            {
                return null;
            }

            var values = new List<string>();

            for (var item = at + 1; item < end - 1; item += 2)
            {
                if (scan.Value(item) is not { } value || !(scan.Is(item + 1, ",") || item + 1 == end - 1))
                {
                    return null;
                }

                values.Add(value);
            }

            return values;
        }
    }

    /// <summary>
    /// A pattern as Cypress's documentation writes one, as the regular expression that reads the same paths: <c>**</c> any
    /// depth of directories, <c>*</c> within a name, <c>?</c> one character of a name, <c>{a,b}</c> one of the two, and every
    /// other character itself - one Cypress reads otherwise is refused first (<see cref="PatternsOf"/>). Documented shapes
    /// alone; nothing here was measured.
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
