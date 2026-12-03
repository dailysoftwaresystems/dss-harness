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
/// from the default where that block writes no <c>specPattern</c>, or the configuration no block; never from its component
/// block, nor from a comment. Its file is read by JavaScript's and TypeScript's rules (<see cref="JsLexer"/>): the <c>e2e</c>
/// key of the one object it exports - by <c>export default</c> or <c>module.exports =</c> - itself or given alone to
/// <c>defineConfig</c>. Where that object is not written out whole - the configuration exports a name, a call of anything
/// else, another file's <c>require</c>, or none, or the object spreads another into itself or computes a key - its block may
/// give a pattern no reading here sees, so the default is never taken for it: the leg is refused, naming why, as it is where
/// the block or a pattern is computed - a name, a call, a template with a hole, a spread - and where a pattern holds what is
/// read here as nothing but itself and Cypress's patterns read otherwise (<c>[ ] ( ) !</c>). So a configuration that cannot
/// be read refuses its leg before it is built, as a command this strategy cannot read does, and is never read as the default.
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
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("Cypress reads a name as a glob of spec files, which is not read here");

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
            return ([], [], $"'{file}' {why}");
        }

        IReadOnlyList<string> patterns = read.Patterns ?? [DefaultPattern];
        IReadOnlyList<string> leftOut = read.LeftOut ?? [];

        return patterns.Concat(leftOut).FirstOrDefault(pattern => pattern.AsSpan().IndexOfAny(Unread) >= 0) is { } unread
            ? ([], [], $"'{file}' writes the pattern '{unread}', whose {string.Join(", ", Unread.Where(character => unread.Contains(character, StringComparison.Ordinal)).Select(character => $"'{character}'"))} Cypress reads as more than a character, and the spec files are found here by '*', '**', '?' and '{{a,b}}' alone: write it with those")
            : (patterns, leftOut, null);
    }

    /// <summary>What a configuration's <c>e2e</c> block writes of the patterns its spec files are found by.</summary>
    /// <remarks>
    /// Read only where the whole of it is written out: the one object the configuration exports - by <c>export default</c> or
    /// <c>module.exports =</c>, itself or given alone to <c>defineConfig</c>, as Cypress's documentation writes it - whose own
    /// keys are each a name or a plain string; its <c>e2e</c> key's block, whose keys are too; and its two patterns. Where any of
    /// that is computed, spread from another object, or not found, the patterns are not taken for the default: they are said
    /// to be unread, and the leg is refused naming why.
    /// </remarks>
    private static class E2e
    {
        /// <summary>What follows a reason the patterns are not read where the remedy is to write them plainly in the block.</summary>
        private const string WriteThem = ", and the spec files are found by it: write it as a string or an array of strings in its e2e block";

        /// <summary>What follows a reason the exported object is not read.</summary>
        private const string ExportIt = ", and the e2e block that gives its spec files' pattern is read here from an object written out whole alone: "
            + "export the object itself, or give it alone to defineConfig, as Cypress's documentation does";

        /// <summary>The name of the documented helper a configuration's object is given to.</summary>
        private const string DefineConfig = "defineConfig";

        /// <summary>
        /// Reads the <c>e2e</c> key of the object the configuration exports, and of it the patterns: each
        /// <see langword="null"/> where the block writes no such key, or the object no block; and why they cannot be read
        /// where the configuration exports no object written out whole, or computes or spreads any of what holds them.
        /// </summary>
        /// <param name="scan">The configuration's tokens.</param>
        public static (IReadOnlyList<string>? Patterns, IReadOnlyList<string>? LeftOut, string? Unread) Read(ScannedText scan)
        {
            var exported = Exports(scan);

            if (exported.Count != 1)
            {
                return (null, null, exported.Count == 0 ? $"exports no configuration{ExportIt}" : $"exports its configuration more than once{ExportIt}");
            }

            if (ObjectOf(scan, exported[0]) is not { } open)
            {
                return (null, null, $"exports what it computes, not an object written out whole{ExportIt}");
            }

            int? block = null;

            foreach (var entry in Entries(scan, open))
            {
                switch (entry.Kind)
                {
                    case EntryKind.Spread:
                        return (null, null, $"spreads another object into the object it exports, which may give it an e2e block{ExportIt}");
                    case EntryKind.ComputedKey:
                        return (null, null, $"computes a key of the object it exports, which may be an e2e block{ExportIt}");
                    case EntryKind.Valued when entry.Key == "e2e":
                        if (block is not null)
                        {
                            return (null, null, $"writes its e2e block more than once{WriteThem}");
                        }

                        if (!scan.Is(entry.Value, "{") || scan.Past(entry.Value) != entry.End)
                        {
                            return (null, null, $"computes its e2e block, where its spec files' pattern is{WriteThem}");
                        }

                        block = entry.Value;
                        break;
                    case EntryKind.Computed when entry.Key == "e2e":
                        return (null, null, $"computes its e2e block, where its spec files' pattern is{WriteThem}");
                }
            }

            return block is { } e2e ? Block(scan, e2e) : (null, null, null);
        }

        /// <summary>
        /// Where each value a configuration exports begins: after <c>export default</c>, after <c>module.exports =</c> and after
        /// <c>export =</c>, at the top level of its text alone, each once.
        /// </summary>
        private static List<int> Exports(ScannedText scan)
        {
            var exported = new List<int>();

            for (var at = 0; at < scan.Count; at = scan.Opens(at) ? scan.Past(at) : at + 1)
            {
                if (scan.Is(at, "export") && (scan.Is(at + 1, "default") || scan.Is(at + 1, "=")))
                {
                    exported.Add(at + 2);
                }
                else if (scan.Is(at, "module") && scan.Is(at + 1, ".") && scan.Is(at + 2, "exports"))
                {
                    // Anything assigned to it, or to a key of it, is exported; only the whole of it, given an object, is read.
                    exported.Add(scan.Is(at + 3, "=") ? at + 4 : -1);
                }
                else if (scan.Is(at, "exports") && scan.Is(at + 1, ".") && !scan.Is(at - 1, "."))
                {
                    exported.Add(-1);
                }
            }

            return exported;
        }

        /// <summary>
        /// Where the brace of the object exported from <paramref name="at"/> is, written out whole there: itself, or given
        /// alone to <c>defineConfig</c> - only a type said of it after <c>as</c> or <c>satisfies</c> beside it - with nothing that
        /// computes from it after; null where what is exported is anything else.
        /// </summary>
        private static int? ObjectOf(ScannedText scan, int at)
        {
            if (at < 0)
            {
                return null;
            }

            int open, end;

            if (scan.Is(at, "{"))
            {
                (open, end) = (at, scan.Past(at));
            }
            else
            {
                var name = scan.Is(at, DefineConfig) ? at : scan.IsName(at) && scan.Is(at + 1, ".") && scan.Is(at + 2, DefineConfig) ? at + 2 : -1;

                if (name < 0 || !scan.Is(name + 1, "(") || !scan.Is(name + 2, "{"))
                {
                    return null;
                }

                open = name + 2;
                end = scan.Past(name + 1);

                // The call holds the object alone - a trailing comma after it, or a type said of it, beside it.
                var after = scan.Past(open);

                if (!(after == end - 1 || (scan.Is(after, ",") && after + 1 == end - 1) || scan.Is(after, "as") || scan.Is(after, "satisfies")))
                {
                    return null;
                }
            }

            // What follows is the statement's end, or a type said of it; a name begins a statement of its own. Anything else
            // - a member, a call, an operator - computes another value of it.
            return end >= scan.Count || scan.Is(end, ";") || scan.IsName(end) ? open : null;
        }

        /// <summary>The kinds of entry an object written out holds.</summary>
        private enum EntryKind
        {
            /// <summary>A key, a name or a plain string, and its value after <c>:</c>.</summary>
            Valued,

            /// <summary>A name that gives its value by code: a method, a getter or a setter, or a name alone, which is a variable's.</summary>
            Computed,

            /// <summary>A key written as an expression in brackets.</summary>
            ComputedKey,

            /// <summary>Another object spread into it.</summary>
            Spread,
        }

        /// <summary>
        /// The entries of the object whose brace is at <paramref name="open"/>, each with its kind, its key where it has one,
        /// where its value begins and where it ends: before its <c>,</c> or the object's end.
        /// </summary>
        private static IEnumerable<(EntryKind Kind, string? Key, int Value, int End)> Entries(ScannedText scan, int open)
        {
            var close = Math.Min(scan.Past(open) - 1, scan.Count);

            for (var at = open + 1; at < close;)
            {
                var end = Next(scan, at, close);
                var entry = at;

                at = end + 1;

                if (scan.Is(entry, "..."))
                {
                    yield return (EntryKind.Spread, null, entry, end);
                }
                else if (scan.Is(entry, "["))
                {
                    yield return (EntryKind.ComputedKey, null, entry, end);
                }
                else if (Key(scan, entry) is { } key)
                {
                    yield return (EntryKind.Valued, key, entry + 2, end);
                }
                else
                {
                    // A method, a getter, a setter, an async or generator method, or a name alone: each named by the key it gives.
                    var named = entry;

                    while (named + 1 < end && (scan.Is(named, "get") || scan.Is(named, "set") || scan.Is(named, "async") || scan.Is(named, "*")))
                    {
                        named++;
                    }

                    yield return scan.Is(named, "[")
                        ? (EntryKind.ComputedKey, null, entry, end)
                        : (EntryKind.Computed, scan.IsName(named) ? scan.Text(named) : scan.Value(named), entry, end);
                }
            }
        }

        /// <summary>The name of the key at <paramref name="at"/>, written as a name or a plain string and followed by <c>:</c>; null where it is none.</summary>
        private static string? Key(ScannedText scan, int at)
            => scan.Is(at + 1, ":") && (scan.IsName(at) ? scan.Text(at) : scan.Value(at)) is { } name ? name : null;

        /// <summary>The patterns of the block whose brace is at <paramref name="open"/>.</summary>
        private static (IReadOnlyList<string>? Patterns, IReadOnlyList<string>? LeftOut, string? Unread) Block(ScannedText scan, int open)
        {
            IReadOnlyList<string>? patterns = null, leftOut = null;

            foreach (var entry in Entries(scan, open))
            {
                switch (entry.Kind)
                {
                    case EntryKind.Spread:
                        return (null, null, $"spreads another object into its e2e block, which may give its spec files' pattern{WriteThem}");
                    case EntryKind.ComputedKey:
                        return (null, null, $"computes a key of its e2e block, which may be its spec files' pattern{WriteThem}");
                    case EntryKind.Computed when entry.Key is SpecPattern or ExcludeSpecPattern:
                        return (null, null, $"computes its {entry.Key}{WriteThem}");
                    case EntryKind.Valued when entry.Key is SpecPattern or ExcludeSpecPattern:
                        if (Strings(scan, entry.Value, entry.End) is not { } values)
                        {
                            return (null, null, $"computes its {entry.Key}{WriteThem}");
                        }

                        if (entry.Key == SpecPattern)
                        {
                            patterns = values;
                        }
                        else
                        {
                            leftOut = values;
                        }

                        break;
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
