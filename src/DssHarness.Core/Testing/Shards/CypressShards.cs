using System.Text.RegularExpressions;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Lexing;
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
/// Two more things give Cypress its configuration over what the block writes, and each refuses the leg where it may: the
/// block's <c>setupNodeEvents</c> hook, whose returned object Cypress takes as its configuration (<see cref="E2e.Hook"/>), and
/// a variable of the environment Cypress reads as the option of its name (<see cref="Overriding"/>). Neither can be told
/// from the text of the configuration, so such a leg is split by a <c>shard</c> form of its test settings, never by the
/// default pattern.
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

    /// <summary>The e2e block's hook, whose returned object Cypress takes as its configuration.</summary>
    private const string SetupNodeEvents = "setupNodeEvents";

    /// <summary>What begins, in any case, the name of a variable of the environment Cypress reads as an option of its configuration.</summary>
    private const string EnvironmentPrefix = "CYPRESS_";

    /// <summary>What begins, in any case of ASCII, every name Cypress may read so; a name beyond ASCII among them is not read here.</summary>
    private const string PrefixLetters = "cypre";

    /// <summary>What follows a reason the spec files cannot be found from the configuration's text: what splits such a leg.</summary>
    private const string SplitIt = $"give its test settings a {ConfiguredShardStrategy.Key} form of their own, which says how its tests are split";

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

        if (Overriding(tests) is { } set)
        {
            return ([], [], set);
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

    /// <summary>
    /// Why a variable of the environment the tests start in may set a pattern their spec files are found by over the
    /// configuration's, naming the first such by its name; null where none does.
    /// </summary>
    /// <remarks>
    /// <para>
    /// As Cypress's source reads its environment (<c>packages/config</c>: <c>getProcessEnvVars</c>, <c>parseEnv</c>,
    /// <c>matchesConfigKey</c>) - read, not measured: a variable that holds anything, whose name upper-cased begins with
    /// <c>CYPRESS_</c>, is read past its first eight characters as the option so named, or else as the one lodash's
    /// <c>camelCase</c> names its lower-case (<see cref="OptionOf"/>), and an option so found is set over the configuration's.
    /// Its environment alone is read so: what <c>--env</c> and <c>cypress.env.json</c> set, and the configuration's own
    /// <c>env</c>, are values of <c>Cypress.env()</c>, never options.
    /// </para>
    /// <para>
    /// A name in ASCII is read here as that source reads it. One that holds a character beyond ASCII is not: JavaScript
    /// upper-cases it by Unicode's full mappings, and lodash splits it into words and takes the marks off its letters by
    /// tables of its own. Its upper case begins with <c>CYPRE</c> only where its first five characters are those letters in
    /// either case: no other character's upper case is one of them, and the one whose full mapping begins with <c>Y</c>,
    /// U+1E99, has a combining ring after it (Unicode's <c>SpecialCasing.txt</c>, read). So such a name is refused where it
    /// begins so, and is none of Cypress's otherwise.
    /// </para>
    /// </remarks>
    /// <param name="tests">The leg's tests.</param>
    private static string? Overriding(SplitTests tests)
    {
        string? first = null, why = null;

        foreach (var (name, value) in tests.Variables())
        {
            if (value is not { Length: > 0 } || (first is not null && string.CompareOrdinal(name, first) >= 0)
                || !name.StartsWith(PrefixLetters, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!System.Text.Ascii.IsValid(name))
            {
                (first, why) = (name, $"its environment sets '{name}', a name beyond ASCII that begins as those Cypress reads as options of its configuration do, and is not read here as Cypress reads one, so whether it sets the pattern its spec files are found by is not known: unset it for the leg, or {SplitIt}");
            }
            else if (name.StartsWith(EnvironmentPrefix, StringComparison.OrdinalIgnoreCase) && OptionOf(name[EnvironmentPrefix.Length..]) is { } option)
            {
                (first, why) = (name, $"its environment sets '{name}', which Cypress reads as its {option} over the one its configuration gives, by which its spec files are found: unset it for the leg, or {SplitIt}");
            }
        }

        return why;
    }

    /// <summary>
    /// The option of the two its spec files are found by that Cypress reads <paramref name="rest"/>, a variable's name in ASCII
    /// past <c>CYPRESS_</c>, as: that name itself, or what lodash's <c>camelCase</c> makes of it in lower case - its
    /// apostrophes taken out, its words the runs of its letters and of its digits, each word after the first with its first
    /// letter upper-cased, joined; null where it is neither.
    /// </summary>
    /// <remarks>
    /// lodash 4.17.21, read: <c>camelCase</c> lower-cases each word of <c>words(deburr(string).replace(reApos, ''))</c> and
    /// capitalizes each after the first; on ASCII, <c>deburr</c> changes nothing, <c>reApos</c> takes out <c>'</c>, and
    /// <c>words</c> splits lower-case letters from digits and from every other character. Neither option holds a digit, so a
    /// name that does is neither.
    /// </remarks>
    /// <param name="rest">The name past its prefix.</param>
    private static string? OptionOf(string rest)
    {
        if (rest is SpecPattern or ExcludeSpecPattern)
        {
            return rest;
        }

        var camel = new System.Text.StringBuilder();
        var words = 0;
        var inWord = false;

        foreach (var character in rest.ToLowerInvariant())
        {
            if (char.IsAsciiDigit(character))
            {
                return null;
            }

            if (character == '\'')
            {
                continue;
            }

            if (!char.IsAsciiLetterLower(character))
            {
                inWord = false;
                continue;
            }

            if (!inWord)
            {
                inWord = true;
                words++;
                camel.Append(words > 1 ? char.ToUpperInvariant(character) : character);
                continue;
            }

            camel.Append(character);
        }

        var made = camel.ToString();

        return made is SpecPattern or ExcludeSpecPattern ? made : null;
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
                    case EntryKind.Computed or EntryKind.Valued when entry.Key == SetupNodeEvents:
                        if (Hook(scan, entry.Kind, entry.Value, entry.End) is { } hook)
                        {
                            return (null, null, $"{hook}, and what such a hook makes of the pattern Cypress finds its spec files by is not read here: {SplitIt}");
                        }

                        break;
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

        /// <summary>
        /// Why the e2e block's <c>setupNodeEvents</c>, the entry of <paramref name="kind"/> from <paramref name="at"/> to
        /// <paramref name="end"/>, may give Cypress another configuration than the one it was given, to end a sentence that
        /// begins with the configuration file's name; null where it provably gives none.
        /// </summary>
        /// <remarks>
        /// Cypress's documentation of its configuration API says it takes an object the hook returns, or a promise's, as its
        /// configuration, diffed against the one it gave the hook, and changes nothing where the hook returns nothing. So the hook
        /// is read where it is written out in the block - a method, a function or an arrow function with a body, its parameters
        /// plain names - and gives none where it returns no value of its own, and reads its config, its second parameter, by its
        /// members alone: it assigns, deletes, updates or calls none of them, hands the config itself to nothing, and names
        /// neither <c>arguments</c> nor <c>eval</c>, which reach it by no name. Anything else is refused, never read as a hook
        /// that gives no pattern: a hook given by a name, a call or a <c>require</c>, which is not read here, too.
        /// </remarks>
        private static string? Hook(ScannedText scan, EntryKind kind, int at, int end)
        {
            if (HookParts(scan, kind, at, end) is not { } parts)
            {
                return $"gives its e2e block's {SetupNodeEvents} by code not written out there";
            }

            var (parameters, body) = parts;

            if (ParameterNames(scan, parameters) is not { } names)
            {
                return $"has its e2e block's {SetupNodeEvents} take its parameters in a form other than plain names";
            }

            if (body < 0 || ReturnsAValue(scan, body))
            {
                return $"has its e2e block's {SetupNodeEvents} return a value, which Cypress takes as its configuration";
            }

            return ConfigUse(scan, body, names.Count > 1 ? scan.Text(names[1]) : null) switch
            {
                Use.Unnamed => $"has its e2e block's {SetupNodeEvents} name arguments or eval, which reach its config by no name",
                Use.Handed => $"has its e2e block's {SetupNodeEvents} change its config or hand it on",
                _ => null,
            };
        }

        /// <summary>How a hook's body uses its config.</summary>
        private enum Use
        {
            /// <summary>By reading its members alone.</summary>
            Read,

            /// <summary>By anything else: a member assigned, deleted, updated or called, or the config itself handed on.</summary>
            Handed,

            /// <summary>By <c>arguments</c> or <c>eval</c>, which may reach it by no name.</summary>
            Unnamed,
        }

        /// <summary>
        /// Where a hook written out from <paramref name="at"/> to <paramref name="end"/> has its parameters' bracket - -1 of an
        /// arrow function that takes one name alone, which is no config - and its body's brace - -1 where its body is an
        /// expression, which returns its value; null where it is not written out: a method, <c>async</c> or not, of an entry of
        /// <paramref name="kind"/> <see cref="EntryKind.Computed"/>; else a <c>function</c> or an arrow function, <c>async</c>
        /// or not, the whole value of a <see cref="EntryKind.Valued"/> entry. A type said of what it returns may stand between
        /// its parameters and its body.
        /// </summary>
        private static (int Parameters, int Body)? HookParts(ScannedText scan, EntryKind kind, int at, int end)
        {
            if (kind == EntryKind.Computed)
            {
                var name = scan.Is(at, "async") && !scan.Is(at + 1, "(") ? at + 1 : at;

                if (!scan.Is(name, SetupNodeEvents) || !scan.Is(name + 1, "(") || BodyAfter(scan, name + 1, end) is not { } method)
                {
                    return null;
                }

                return (name + 1, method);
            }

            var start = scan.Is(at, "async") && (scan.Is(at + 1, "function") || scan.Is(at + 1, "(") || (scan.IsName(at + 1) && scan.Is(at + 2, "=>"))) ? at + 1 : at;

            if (scan.Is(start, "function"))
            {
                var open = scan.IsName(start + 1) ? start + 2 : start + 1;

                if (!scan.Is(open, "(") || BodyAfter(scan, open, end) is not { } function)
                {
                    return null;
                }

                return (open, function);
            }

            int parameters, arrow;

            if (scan.Is(start, "("))
            {
                (parameters, arrow) = (start, ArrowAfter(scan, scan.Past(start), end));
            }
            else if (scan.IsName(start) && scan.Is(start + 1, "=>"))
            {
                (parameters, arrow) = (-1, start + 1);
            }
            else
            {
                return null;
            }

            if (arrow < 0)
            {
                return null;
            }

            if (!scan.Is(arrow + 1, "{"))
            {
                return (parameters, -1);
            }

            if (scan.Past(arrow + 1) != end)
            {
                return null;
            }

            return (parameters, arrow + 1);
        }

        /// <summary>
        /// Where the body of a function whose parameters' bracket is at <paramref name="open"/> begins, it being the last of
        /// what ends at <paramref name="end"/>, right after the parameters or after a type said of what it returns; null where
        /// anything else stands there.
        /// </summary>
        private static int? BodyAfter(ScannedText scan, int open, int end)
        {
            var past = scan.Past(open);
            var body = scan.Match(end - 1);

            if (end - 1 <= past || !scan.Is(end - 1, "}") || body < past || !scan.Is(body, "{"))
            {
                return null;
            }

            if (body != past && !scan.Is(past, ":"))
            {
                return null;
            }

            return body;
        }

        /// <summary>
        /// Where the arrow of an arrow function is, whose parameters end before <paramref name="past"/>: right there, or after a
        /// type said of what it returns, the first at the top level before <paramref name="end"/>; -1 where none is.
        /// </summary>
        private static int ArrowAfter(ScannedText scan, int past, int end)
        {
            if (scan.Is(past, "=>"))
            {
                return past;
            }

            if (!scan.Is(past, ":"))
            {
                return -1;
            }

            for (var at = past + 1; at < end; at = scan.Opens(at) ? scan.Past(at) : at + 1)
            {
                if (scan.Is(at, "=>"))
                {
                    return at;
                }
            }

            return -1;
        }

        /// <summary>
        /// Where each of the parameters in the bracket at <paramref name="open"/> is named, each a plain name with a type said of
        /// it or not - none where it is -1, of an arrow function that takes one name alone, which is no config; null where any
        /// is anything else: a pattern, a default, the rest, or a type said of <c>this</c>, after which the config is another.
        /// </summary>
        private static List<int>? ParameterNames(ScannedText scan, int open)
        {
            if (open < 0)
            {
                return [];
            }

            var names = new List<int>();
            var close = scan.Past(open) - 1;

            for (var at = open + 1; at < close;)
            {
                var next = Next(scan, at, close);

                if (!scan.IsName(at) || scan.Is(at, "this") || !(next == at + 1 || scan.Is(at + 1, ":") || (scan.Is(at + 1, "?") && (next == at + 2 || scan.Is(at + 2, ":")))))
                {
                    return null;
                }

                // A type said of it holds no code; a default after it is code that runs.
                for (var part = at + 1; part < next; part = scan.Opens(part) ? scan.Past(part) : part + 1)
                {
                    if (scan.Is(part, "="))
                    {
                        return null;
                    }
                }

                names.Add(at);
                at = next + 1;
            }

            return names;
        }

        /// <summary>
        /// Whether the body whose brace is at <paramref name="body"/> returns a value of its own: a <c>return</c> with anything
        /// after it but its statement's end, which a function, an arrow function or a method written inside it does not count
        /// for. A method is known as one only in an object written where an expression is, and anything not known as a
        /// function's is the body's own, so a return is never passed over that is the body's.
        /// </summary>
        private static bool ReturnsAValue(ScannedText scan, int body)
        {
            var close = scan.Past(body) - 1;
            var methods = new HashSet<int>();
            var objects = new HashSet<int>();

            for (var at = body + 1; at < close;)
            {
                if (scan.Is(at, "return") && !Member(scan, at) && !scan.Is(at + 1, ":"))
                {
                    if (!scan.Is(at + 1, ";") && !scan.Is(at + 1, "}"))
                    {
                        return true;
                    }
                }
                else if (scan.Is(at, "=>") && scan.Is(at + 1, "{"))
                {
                    at = scan.Past(at + 1);
                    continue;
                }
                else if (scan.Is(at, "function") && !Member(scan, at) && FunctionBody(scan, at) is { } nested)
                {
                    at = scan.Past(nested);
                    continue;
                }
                else if (scan.Is(at, "{") && methods.Contains(at))
                {
                    at = scan.Past(at);
                    continue;
                }
                else if (scan.Is(at, "{") && (objects.Contains(at) || IsExpression(scan, at - 1)))
                {
                    Methods(scan, at, methods, objects);
                }

                at++;
            }

            return false;
        }

        /// <summary>Whether the name at <paramref name="at"/> is a member's, after <c>.</c> or <c>?.</c>, and no word of the language's.</summary>
        private static bool Member(ScannedText scan, int at) => scan.Is(at - 1, ".") || scan.Is(at - 1, "?.");

        /// <summary>The brace of the body of the <c>function</c> at <paramref name="at"/>, right after its parameters; null where none is there.</summary>
        private static int? FunctionBody(ScannedText scan, int at)
        {
            var open = at + 1;

            open = scan.Is(open, "*") ? open + 1 : open;
            open = scan.IsName(open) ? open + 1 : open;

            return scan.Is(open, "(") && scan.Past(open) is var past && scan.Is(past, "{") ? past : null;
        }

        /// <summary>Whether what follows the token at <paramref name="before"/> is an expression, and a brace there an object's.</summary>
        private static bool IsExpression(ScannedText scan, int before)
            => scan.Is(before, "(") || scan.Is(before, "[") || scan.Is(before, ",") || scan.Is(before, "=") || scan.Is(before, "?")
                || scan.Is(before, "...") || scan.Is(before, "||") || scan.Is(before, "&&") || scan.Is(before, "??");

        /// <summary>
        /// Adds the brace of each method's body of the object whose brace is at <paramref name="open"/> to
        /// <paramref name="methods"/>, and the brace of each object an entry of it is to <paramref name="objects"/>.
        /// </summary>
        private static void Methods(ScannedText scan, int open, HashSet<int> methods, HashSet<int> objects)
        {
            foreach (var entry in Entries(scan, open))
            {
                if (entry.Kind == EntryKind.Valued)
                {
                    if (scan.Is(entry.Value, "{") && scan.Past(entry.Value) == entry.End)
                    {
                        objects.Add(entry.Value);
                    }

                    continue;
                }

                // A method: what may stand before its key, its key - a name, a string, a number, or one in brackets - its
                // parameters, and its body last, a type said of what it returns or not between them.
                var key = entry.Value;

                while (key + 1 < entry.End && (scan.Is(key, "async") || scan.Is(key, "get") || scan.Is(key, "set") || scan.Is(key, "static") || scan.Is(key, "*")) && !scan.Is(key + 1, "("))
                {
                    key++;
                }

                var parameters = scan.Is(key, "[") ? scan.Past(key) : key + 1;

                if (entry.Kind != EntryKind.Spread && scan.Is(parameters, "(") && BodyAfter(scan, parameters, entry.End) is { } body)
                {
                    methods.Add(body);
                }
            }
        }

        /// <summary>
        /// How the body whose brace is at <paramref name="body"/> uses <paramref name="config"/>, the name of its config, and
        /// whether it names <c>arguments</c> or <c>eval</c>: read by its members alone - each use of the name a chain of
        /// <c>.</c> or <c>?.</c> and names, neither assigned, deleted, updated nor called, nor part of what is assigned to as a
        /// whole, as <c>[config.a] = b</c> is - or anything else. Each token is looked at a bounded number of times.
        /// </summary>
        private static Use ConfigUse(ScannedText scan, int body, string? config)
        {
            var close = scan.Past(body) - 1;

            // How many uses of the name come before each token of the body, so a bracket asks of those it holds at once.
            var uses = new int[close - body + 1];

            for (var at = body + 1; at < close; at++)
            {
                uses[at - body] = uses[at - body - 1];

                if ((scan.Is(at, "arguments") || scan.Is(at, "eval")) && !Member(scan, at))
                {
                    return Use.Unnamed;
                }

                if (config is null || !scan.Is(at, config) || Member(scan, at))
                {
                    continue;
                }

                if (!MembersRead(scan, at, close))
                {
                    return Use.Handed;
                }

                uses[at - body]++;
            }

            uses[close - body] = uses[close - body - 1];

            for (var at = body + 1; at < close; at++)
            {
                if ((scan.Is(at, "[") || scan.Is(at, "{")) && scan.Past(at) is var past && past <= close
                    && (scan.Is(past, "=") || scan.Is(past, "of") || scan.Is(past, "in"))
                    && uses[past - 1 - body] > uses[at - body])
                {
                    return Use.Handed;
                }
            }

            return Use.Read;
        }

        /// <summary>
        /// Whether the use of a config's name at <paramref name="at"/> reads its members alone: the name is followed by one or
        /// more <c>.</c> or <c>?.</c> and a name, and what follows the chain neither calls, indexes, assigns nor updates it, and
        /// nothing before it updates or deletes it.
        /// </summary>
        private static bool MembersRead(ScannedText scan, int at, int close)
        {
            if (scan.Is(at - 1, "delete") || (Adjacent(scan, at - 2, at - 1) && ((scan.Is(at - 1, "+") && scan.Is(at - 2, "+")) || (scan.Is(at - 1, "-") && scan.Is(at - 2, "-")))))
            {
                return false;
            }

            var after = at + 1;

            while ((scan.Is(after, ".") || scan.Is(after, "?.")) && scan.IsName(after + 1))
            {
                after += 2;
            }

            if (after == at + 1 || after >= close)
            {
                return after != at + 1;
            }

            if (scan[after].Kind == ScanTokenKind.Name)
            {
                return !scan.Is(after, "in") && !scan.Is(after, "of");
            }

            if (scan.Is(after, ";") || scan.Is(after, ")") || scan.Is(after, "]") || scan.Is(after, "}") || scan.Is(after, ",") || scan.Is(after, "?")
                || scan.Is(after, ":") || scan.Is(after, "===") || scan.Is(after, "!==") || scan.Is(after, "==") || scan.Is(after, "!=")
                || scan.Is(after, "&&") || scan.Is(after, "||") || scan.Is(after, "??") || scan.Is(after, "**"))
            {
                return true;
            }

            // An operator of single characters: written together, they assign where they end with '=' - but '<=' and '>=',
            // which compare - and update where they begin with '++' or '--'.
            var run = new System.Text.StringBuilder();

            for (var part = after; part < close && scan[part].Kind == ScanTokenKind.Punctuation && scan[part].Length == 1 && (part == after || Adjacent(scan, part - 1, part)); part++)
            {
                var character = scan.Text(part)[0];

                if (!"+-*/%<>&|^=".Contains(character, StringComparison.Ordinal))
                {
                    break;
                }

                run.Append(character);
            }

            var written = run.ToString();

            return written.Length > 0
                && !written.StartsWith("++", StringComparison.Ordinal)
                && !written.StartsWith("--", StringComparison.Ordinal)
                && (!written.EndsWith('=') || written is "<=" or ">=");
        }

        /// <summary>Whether the tokens at <paramref name="first"/> and <paramref name="second"/> are written with nothing between them.</summary>
        private static bool Adjacent(ScannedText scan, int first, int second)
            => first >= 0 && second < scan.Count && scan[first].End == scan[second].Start;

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
