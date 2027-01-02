using System.Text.RegularExpressions;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Lexing;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Cypress's tests in shards, from its official documentation and its source alone - <b>nothing of this was measured: Cypress is not
/// downloaded</b>: each spec file a unit, found by its name as the configuration's <c>e2e</c> testing type's
/// <c>specPattern</c> says (its default where that names none), given one run a file through <c>--spec</c>, and read back
/// from the JUnit report of the <c>junit</c> reporter Cypress bundles.
/// </summary>
/// <remarks>
/// <para>
/// Documented, not measured. <c>cypress run</c> runs the end-to-end testing type unless told <c>--component</c>, which is
/// refused here, and takes <c>--spec</c> as a comma-separated list of spec files, each of which must also match the type's
/// <c>specPattern</c> to run; the default is <c>cypress/e2e/**/*.cy.{js,jsx,ts,tsx}</c>, and a run reads its project from a
/// configuration file (<see cref="Codebase.CodeTestFrameworks.CypressConfigurations"/>), without which it runs none, and with more than one of which it stops.
/// Cypress has no way to list its specs without running them, so they are found here by name, as its own search finds them
/// (<see cref="Glob"/>): from the <c>specPattern</c> and the
/// <c>excludeSpecPattern</c> the configuration's <c>e2e</c> block writes as a literal - a string or an array of strings - and
/// from the default where that block writes no <c>specPattern</c>, or the configuration no block; never from its component
/// block, nor from a comment. Its file is read by JavaScript's and TypeScript's rules (<see cref="JsLexer"/>): the <c>e2e</c>
/// key of the one object it exports - by <c>export default</c> or <c>module.exports =</c> - itself or given alone to
/// <c>defineConfig</c>. Where that object is not written out whole - the configuration exports a name, a call of anything
/// else, another file's <c>require</c>, or none, or the object spreads another into itself or computes a key - its block may
/// give a pattern no reading here sees, so the default is never taken for it: the leg is refused, naming why, as it is where
/// the block or a pattern is computed - a name, a call, a template with a hole, a spread - and where a pattern holds what
/// Cypress's search reads in a way not read here (<see cref="Glob"/>). So a configuration that cannot be read refuses its
/// leg before it is built, as a command this strategy cannot read does, and is never read as the default.
/// </para>
/// <para>
/// Two more things give Cypress its configuration over what the block writes, and each refuses the leg where it may: the
/// block's <c>setupNodeEvents</c> hook, whose returned object Cypress takes as its configuration (<see cref="E2e.Hook"/>), and
/// a variable of the environment Cypress reads as the option of its name (<see cref="Overriding"/>). Neither can be told
/// from the text of the configuration, so such a leg is split by a <c>shard</c> form of its test settings, never by the
/// default pattern. So is a leg whose configuration writes <c>additionalIgnorePattern</c>, by which Cypress's search leaves
/// spec files out as its run mode gives it that, which is not read here (<see cref="E2e.Ignoring"/>).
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

    /// <summary>
    /// The option Cypress's search leaves spec files out by beside <see cref="ExcludeSpecPattern"/>: its <c>findSpecs</c>
    /// gives its glob both to ignore (Cypress 16.5.0's <c>packages/data-context/src/sources/ProjectDataSource.ts</c>, read),
    /// and how its run mode gives it this one was not read.
    /// </summary>
    private const string AdditionalIgnorePattern = "additionalIgnorePattern";

    /// <summary>The e2e block's hook, whose returned object Cypress takes as its configuration.</summary>
    private const string SetupNodeEvents = "setupNodeEvents";

    /// <summary>What begins, in any case, the name of a variable of the environment Cypress reads as an option of its configuration.</summary>
    private const string EnvironmentPrefix = "CYPRESS_";

    /// <summary>What begins, in any case of ASCII, every name Cypress may read so; a name beyond ASCII among them is not read here.</summary>
    private const string PrefixLetters = "cypre";

    /// <summary>What follows a reason the spec files cannot be found from the configuration's text: what splits such a leg.</summary>
    private const string SplitIt = $"give its test settings a {ConfiguredShardStrategy.Key} form of their own, which says how its tests are split";

    /// <summary>The default pattern of the end-to-end testing type (Cypress 16.5.0's <c>packages/config/src/options.ts</c>, read).</summary>
    private const string DefaultPattern = "cypress/e2e/**/*.cy.{js,jsx,ts,tsx}";

    /// <summary>
    /// The default pattern the end-to-end testing type leaves out where its block writes no <c>excludeSpecPattern</c>
    /// (Cypress 16.5.0's <c>packages/config/src/options.ts</c>, read).
    /// </summary>
    private const string DefaultLeftOut = "*.hot-update.js";

    private static readonly string[] Modules = ["node_modules/cypress/bin/cypress"];

    /// <summary>The options of Cypress's configuration that change which spec files its search finds: the one list of them.</summary>
    private static readonly string[] SearchOptions = [SpecPattern, ExcludeSpecPattern, AdditionalIgnorePattern];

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
        // Handed no name in place of its command's own targets: a shard's tests are chosen inside an option's value or a file.
        Place = TargetPlace.Unsaid,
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
    public bool FailsWith(int? code) => code > 0;

    /// <inheritdoc/>
    public string Runner => "Cypress";

    /// <inheritdoc/>
    public string? TakesWhole => "Cypress is given spec files, never one test of them";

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

        var (specs, unread) = PatternsOf(tests);

        if (unread is not null)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"Cypress's spec files could not be found: {unread}. No test was run.");
        }

        var (files, unfound) = Glob.Files(tests, specs!);

        if (unfound is not null)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"Cypress's spec files could not be found: {unfound}. No test was run.");
        }

        return Task.FromResult(new TestListing(new SourceFiles(tests.Files, tests.Start).Units(files!)));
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
                // spec is given by its option, written so Cypress finds that file alone (Glob.Spec), and from ./ where it
                // begins with '-': its server reads the word after --spec as an option of its own then (minimist), and
                // resolves ./ to the same file.
                return run with
                {
                    Command = start.Giving(run.Command, [.. words.Targets, .. words.With([Spec, Glob.Spec(RunnerOptions.FromHere(unit.Given!)), "--reporter", "junit", "--reporter-options", $"mochaFile={report}"], [])]),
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

    /// <inheritdoc/>
    /// <remarks>A unit that names no file (<see cref="SourceFiles.MayHold"/>): a test whose file no unit is, no unit holds.</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => SourceFiles.MayHold(listing);

    /// <summary>How <paramref name="command"/> starts Cypress, read in <paramref name="tree"/>; null where it does not.</summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => RunnerStart.OfNode(tree, command, Program, Modules);

    private static RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfNode(tests, command, Program, Modules);

    /// <summary>
    /// The patterns the spec files are found by, and those that leave some out, as the configuration Cypress reads where the
    /// tests start says and its search reads them; or why they cannot be known, to end a sentence that names the leg's tests.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    private static (Glob.Specs? Specs, string? Unread) PatternsOf(SplitTests tests)
    {
        var found = Codebase.CodeTestFrameworks.CypressConfigurations.Where(name => tests.Files.IsFileOrUnlooked(Path.Combine(tests.Start, name))).ToList();

        if (found.Count != 1)
        {
            return (null, found.Count == 0
                ? $"no configuration file of Cypress's ({string.Join(", ", Codebase.CodeTestFrameworks.CypressConfigurations)}) is where its tests start, and Cypress runs none without one"
                : $"more than one configuration file of Cypress's is where its tests start ({string.Join(", ", found)}), and Cypress stops a run that finds more than one: keep one");
        }

        var file = found[0];

        if (Overriding(tests) is { } set)
        {
            return (null, set);
        }

        using var text = CodeText.Of(tests.Files.ReadAllText(Path.Combine(tests.Start, file)));
        var read = E2e.Read(JsLexer.Scan(text, markup: false).Scan);

        return read.Unread is { } why
            ? (null, $"'{file}' {why}")
            : Glob.Read(tests, file, read.Patterns ?? [DefaultPattern], read.LeftOut ?? [DefaultLeftOut]);
    }

    /// <summary>
    /// Why a variable of the environment the tests start in may set an option their spec files are found by
    /// (<see cref="SearchOptions"/>) over the configuration's, naming the first such by its name; null where none does.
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
                || !name.StartsWith(PrefixLetters, EnvironmentVariables.ConfiguredComparison))
            {
                continue;
            }

            if (!System.Text.Ascii.IsValid(name))
            {
                (first, why) = (name, $"its environment sets '{name}', a name beyond ASCII that begins as those Cypress reads as options of its configuration do, and is not read here as Cypress reads one, so whether it sets the pattern its spec files are found by is not known: unset it for the leg, or {SplitIt}");
            }
            else if (name.StartsWith(EnvironmentPrefix, EnvironmentVariables.ConfiguredComparison) && OptionOf(name[EnvironmentPrefix.Length..]) is { } option)
            {
                (first, why) = (name, $"its environment sets '{name}', which Cypress reads as its {option} over the one its configuration gives, by which its spec files are found: unset it for the leg, or {SplitIt}");
            }
        }

        return why;
    }

    /// <summary>
    /// The option its spec files are found by (<see cref="SearchOptions"/>) that Cypress reads <paramref name="rest"/>, a
    /// variable's name in ASCII past <c>CYPRESS_</c>, as: that name itself, or what lodash's <c>camelCase</c> makes of it in
    /// lower case - its apostrophes taken out, its words the runs of its letters and of its digits, each word after the first
    /// with its first letter upper-cased, joined; null where it is none.
    /// </summary>
    /// <remarks>
    /// lodash 4.17.21, read: <c>camelCase</c> lower-cases each word of <c>words(deburr(string).replace(reApos, ''))</c> and
    /// capitalizes each after the first; on ASCII, <c>deburr</c> changes nothing, <c>reApos</c> takes out <c>'</c>, and
    /// <c>words</c> splits lower-case letters from digits and from every other character. No such option holds a digit, so a
    /// name that does is none.
    /// </remarks>
    /// <param name="rest">The name past its prefix.</param>
    private static string? OptionOf(string rest)
    {
        if (SearchOptions.Contains(rest, StringComparer.Ordinal))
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

        return SearchOptions.Contains(made, StringComparer.Ordinal) ? made : null;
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
        /// where the configuration exports no object written out whole, computes or spreads any of what holds them, or writes
        /// <see cref="AdditionalIgnorePattern"/> (<see cref="Ignoring"/>).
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
                    case EntryKind.Valued or EntryKind.Computed when entry.Key == AdditionalIgnorePattern:
                        return (null, null, Ignoring(string.Empty));
                }
            }

            return block is { } e2e ? Block(scan, e2e) : (null, null, null);
        }

        /// <summary>
        /// Why a configuration that writes <see cref="AdditionalIgnorePattern"/>, <paramref name="where"/>, is not read, to
        /// follow its file's name: the search Cypress's run mode makes leaves spec files out by it as it is given it, which is
        /// not read here. Written at the top level or in the block, it is refused either way: how Cypress merges the two was
        /// not read either.
        /// </summary>
        /// <param name="where">Where it is written, after a space; empty for the top level.</param>
        private static string Ignoring(string where)
            => $"writes {AdditionalIgnorePattern}{where}, by which Cypress's search leaves spec files out, and how its run mode gives the search that is not read here: take it out, or {SplitIt}";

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
                    case EntryKind.Valued or EntryKind.Computed when entry.Key == AdditionalIgnorePattern:
                        return (null, null, Ignoring(" in its e2e block"));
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
        /// configuration, diffed against the one it gave the hook, and its Usage says: "If you don't return an object, then
        /// Cypress doesn't modify the configuration." (docs.cypress.io, <c>api/node-events/configuration-api</c>). So the hook
        /// is read where it is written out in the block - a method, a function or an arrow function with a body, its parameters
        /// plain names - and gives none where it returns no value of its own, and reads its config, its second parameter, by its
        /// members alone: it assigns, deletes, updates or calls none of them, hands the config itself to nothing, and names
        /// neither <c>arguments</c> nor <c>eval</c>, which reach it by no name. A member it hands on - to
        /// <c>Object.assign(config.env, x)</c>, to <c>plugin(config.env)</c> - is read as a member read (<see cref="MembersRead"/>):
        /// by that line it changes nothing where the hook returns nothing, and the rule on what it returns carries the reading.
        /// Anything else is refused, never read as a hook that gives no pattern: a hook given by a name, a call or a
        /// <c>require</c>, which is not read here, too.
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
    /// Cypress's search for its spec files, as its source reads - nothing of it was measured. Cypress 16.5.0's
    /// <c>getFilesByGlob</c> (<c>packages/data-context/src/sources/FileDataSource.ts</c>) takes the tests' start, and a
    /// separator, off a pattern that begins with them, reads a pattern's <c>\</c> as <c>/</c> on Windows, and gives globby
    /// 11.1.0 the patterns with the start as their <c>cwd</c>, <c>onlyFiles</c>, <c>absolute</c>, and as <c>ignore</c> the
    /// excluding patterns as written - <c>*.hot-update.js</c> where the e2e block writes none - and
    /// <c>**/node_modules/**</c>, unless the start or a pattern holds <c>node_modules</c>. globby reads a pattern, of either
    /// kind, that names a directory as every file below it (dir-glob 3.0.1), and fast-glob 3.3.3 does the rest by its
    /// defaults, <c>dot</c> false among them: it expands braces first, reads slashes run together as one past the first
    /// character, looks for a pattern without <c>*</c> or <c>?</c> as a file where it names, and walks for any other from the
    /// directory its parts before the first glob name (glob-parent 5.1.2) - all of a pattern's choices from the start where
    /// one of them is walked from there - matching what it walks by picomatch 2.3.1 past a leading <c>./</c>: <c>*</c>,
    /// <c>?</c> and <c>**</c> are never the first <c>.</c> of a name the pattern does not write, <c>**</c> alone in its part
    /// is any depth of names, and with anything else there one <c>*</c>. An excluding pattern leaves out the files it
    /// matches as though <c>dot</c> were true, and, where it ends with <c>/**</c> or its last part names one name, each
    /// directory it matches below where a walk starts, read with <c>dot</c> false, is not walked into.
    /// </summary>
    /// <remarks>
    /// What that search reads in a way not read here is refused, naming why: <c>[ ] ( ) ! | "</c> and <c>\</c> - but in a
    /// Windows leg's pattern, which Cypress reads as <c>/</c> - braces that are not each a choice parted by <c>,</c> (one
    /// with none, a range among them, one not closed or not opened) or that stand beside a quote, whose text their expansion
    /// reads; a path from the root of the file system; and a directory named <c>.</c> or <c>..</c> past a leading
    /// <c>./</c>, which a walk reads where it stands before its first glob and an excluding pattern never does.
    /// </remarks>
    private static class Glob
    {
        /// <summary>A part of a pattern that is any depth of names.</summary>
        private const string Globstar = "**";

        /// <summary>What a pattern or the tests' start holds where Cypress leaves <see cref="NodeModulesLeftOut"/> out.</summary>
        private const string NodeModules = "node_modules";

        /// <summary>What Cypress leaves out of every search but one whose start or pattern holds <see cref="NodeModules"/>.</summary>
        private const string NodeModulesLeftOut = "**/node_modules/**";

        /// <summary>What a pattern holds that Cypress's search reads in a way not read here.</summary>
        private const string Unread = "[]()!|\"\\";

        /// <summary>What follows a reason a pattern is not read: what is.</summary>
        private const string WriteWithThose = ", and the spec files are found here by '*', '**', '?' and '{a,b}' alone: write it with those";

        /// <summary>What a spec file's path holds that <see cref="Spec"/> gives Cypress in a class of its own.</summary>
        private const string Classed = "*?[{()|+\"'`,\\";


        /// <summary>
        /// What <c>--spec</c> gives Cypress the spec file at <paramref name="path"/> - from where the tests start, with
        /// <c>/</c> between - as, and no other file: its path with what Cypress's reading of it takes as more than a
        /// character written so it is that character alone. Read, not measured, in Cypress 16.5.0's source and the glob
        /// libraries its lock file holds. Its CLI (<c>cli/lib/exec/spawn.ts</c>) gives its server its own working directory,
        /// which is where the run starts, and the server (<c>packages/server/lib/util/args.ts</c>) takes off quotes that
        /// begin and end the value, parts it at each <c>,</c> before which as many <c>[</c> and <c>{</c> stand as <c>]</c>
        /// and <c>}</c> (<c>parseSpecArgv</c>), and resolves each part from that directory; its search takes the directory
        /// off again (<see cref="Glob"/>), and fast-glob 3.3.3 hands picomatch 2.3.1 the rest with <c>posix</c> true, after
        /// braces 3.0.3, which reads <c>[...]</c> as text, and a quote outside one as none. So each of
        /// <c>* ? [ { ( ) | + " ' ` \</c> is written as the class of its one character by a range - <c>[*-*]</c> -
        /// which picomatch reads as that class alone (a <c>-</c> in it is a sign of a class, so the class is never matched
        /// as written as well); a <c>,</c> so where as many of those signs stand before it as of their ends, and as itself
        /// otherwise, so the server never parts the value there; and a <c>!</c> that begins the path, a negation to both
        /// fast-glob and picomatch, as <c>@(!)</c>, the choice of it alone. A <c>]</c> or a <c>}</c> nothing opened is
        /// itself to picomatch, and <c>@</c> and <c>!</c> are only before a <c>(</c>, written as its class.
        /// </summary>
        /// <param name="path">The spec file, as <see cref="Files"/> names it.</param>
        public static string Spec(string path)
        {
            var spec = new System.Text.StringBuilder(path.Length);

            // The '[' and '{' Cypress's server has counted in the value so far, less its ']' and '}'.
            var open = 0;

            for (var at = 0; at < path.Length; at++)
            {
                var character = path[at];
                var written = at == 0 && character == '!' ? "@(!)"
                    : character == ',' && open != 0 ? ","
                    : character == '\\' ? @"[\\-\\]"
                    : Classed.Contains(character, StringComparison.Ordinal) ? $"[{character}-{character}]"
                    : character.ToString();

                spec.Append(written);
                open += written.Count(one => one is '[' or '{') - written.Count(one => one is ']' or '}');
            }

            return spec.ToString();
        }

        /// <summary>The patterns of a configuration as fast-glob is given them.</summary>
        /// <param name="Walked">The walks its patterns with a <c>*</c> or a <c>?</c> are walked by, one for each.</param>
        /// <param name="Named">Each pattern without, a file's path from the start.</param>
        /// <param name="LeftOut">Each excluding pattern.</param>
        public sealed record Specs(IReadOnlyList<Walk> Walked, IReadOnlyList<string> Named, IReadOnlyList<string> LeftOut);

        /// <summary>
        /// One walk of fast-glob's: the choices of one pattern written, each a glob, that part in their last name alone, so
        /// start in one directory. globby 11.1.0 gives fast-glob a call of its own for each pattern written
        /// (<c>generateGlobTasks</c>, read), and fast-glob 3.3.3 walks by a deep filter of the patterns it walks together
        /// (<c>src/providers/provider.ts</c>, read), so no pattern's deep filter takes a directory for another's; choices that
        /// part in their last name alone take the same directories, walked together or apart. How fast-glob parts a call's
        /// patterns into walks, and which it looks for as files (<c>src/managers/tasks.ts</c>), was not read, so a pattern
        /// whose choices could part otherwise is refused (<see cref="BracesUnread"/>).
        /// </summary>
        /// <param name="Root">The directory below the tests' start the walk starts in; empty for the start.</param>
        /// <param name="Patterns">The choices walked.</param>
        public sealed record Walk(string Root, IReadOnlyList<string> Patterns);

        /// <summary>
        /// The search <paramref name="patterns"/> and <paramref name="leftOut"/>, as <paramref name="file"/> writes them or as
        /// their defaults are, give Cypress; or why it is not read here, to end a sentence that names the leg's tests.
        /// </summary>
        /// <param name="tests">The leg's tests.</param>
        /// <param name="file">The configuration's file.</param>
        /// <param name="patterns">The patterns the spec files are found by.</param>
        /// <param name="leftOut">The patterns that leave some of them out.</param>
        public static (Specs? Specs, string? Unread) Read(SplitTests tests, string file, IReadOnlyList<string> patterns, IReadOnlyList<string> leftOut)
        {
            var windows = PlatformNames.Same(tests.Platform, PlatformNames.Windows);
            var separator = windows ? '\\' : '/';
            var start = tests.Start.TrimEnd(separator) + separator;
            var walked = new List<Walk>();
            var named = new List<string>();
            var excluded = new List<string>();

            foreach (var written in patterns)
            {
                var pattern = written.StartsWith(start, StringComparison.Ordinal) ? written[start.Length..] : written;
                var (alternatives, why) = Alternatives(tests, file, written, SpeltPath.ForwardOn(pattern, windows), windows);

                if (alternatives is null)
                {
                    return (null, why);
                }

                if (alternatives is [var one] && !IsDynamic(one))
                {
                    named.Add(one);
                }
                else if (alternatives.Count > 0)
                {
                    walked.Add(new Walk(Base(alternatives[0]), alternatives));
                }
            }

            IReadOnlyList<string> ignored = tests.Start.Contains(NodeModules, StringComparison.Ordinal) || patterns.Any(pattern => pattern.Contains(NodeModules, StringComparison.Ordinal))
                ? leftOut
                : [.. leftOut, NodeModulesLeftOut];

            foreach (var written in ignored)
            {
                var (alternatives, why) = Alternatives(tests, file, written, written, windows);

                if (alternatives is null)
                {
                    return (null, why);
                }

                excluded.AddRange(alternatives);
            }

            return (new Specs(walked, named, excluded), null);
        }

        /// <summary>
        /// The spec files <paramref name="specs"/> finds, each by its path from where the tests start, once, in order; or why
        /// Cypress's search fails where it looks, to end a sentence. fast-glob 3.3.3 follows a link to a directory by its
        /// default (<c>followSymbolicLinks</c>, its <c>src/settings.ts</c>), as far as its deep filter takes it
        /// (<see cref="Walked"/>), and lists a link to a file as the file, but one whose stat fails as no file
        /// (<see cref="Met"/>); and its error filter lets an error pass where a path is not there alone
        /// (<c>src/providers/filters/error.ts</c>), so a walk that starts at a file, a path looked for below a file, a link
        /// looked for or walked from that leads round to itself or below a file (<see cref="Look"/>), a directory walked into
        /// that cannot be read, and a link that leads back into a directory its walk is in where its deep filter takes every
        /// directory below, which it follows round until the system stops it, fail the search, and are refused here, naming
        /// why; as is a search where what it looks at cannot be looked at or followed here (<see cref="Unseen"/>), or on a
        /// Windows leg is, or leads through, a link of another kind than what it leads to (<see cref="Crossed"/>), so what
        /// Cypress's own does there cannot be told.
        /// </summary>
        /// <param name="tests">The leg's tests.</param>
        /// <param name="specs">What finds them.</param>
        public static (IReadOnlyCollection<string>? Files, string? Unfound) Files(SplitTests tests, Specs specs)
        {
            var leftOut = specs.LeftOut.Select(pattern => LinearRegex.Compile(Expression(pattern, dot: true))).ToList();
            var notWalked = specs.LeftOut.Where(Deep).Select(pattern => LinearRegex.Compile(Expression(pattern, dot: false))).ToList();
            var found = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var path in specs.Named)
            {
                var (kind, fails) = Look(tests, path);

                if (fails is not null)
                {
                    return (null, fails);
                }

                if (kind == PathKind.File && !leftOut.Exists(pattern => pattern.IsMatch(path)))
                {
                    found.Add(path);
                }
            }

            foreach (var walk in specs.Walked)
            {
                var (kind, fails) = Look(tests, walk.Root);

                if (fails is not null || kind == PathKind.File)
                {
                    return (null, fails ?? $"its search walks the file '{walk.Root}' as a directory, and fails there");
                }

                if (kind == PathKind.Directory && Walked(tests, walk, leftOut, notWalked, found) is { } unfound)
                {
                    return (null, unfound);
                }
            }

            return (found, null);
        }

        /// <summary>
        /// Adds to <paramref name="found"/> the spec files <paramref name="walk"/> finds, walked as fast-glob walks: a
        /// directory read at a time, from its root, into each directory below that its deep filter takes and no excluding
        /// pattern it reads leaves out, a link to a directory followed; or why the search fails where it walks, to end a
        /// sentence. fast-glob reads a directory it walks into whole, so one that cannot be read fails the search there,
        /// only a path not there passing its error filter, and one it does not walk into is never read. What an entry is, or
        /// where a link leads (<see cref="Met"/>), is asked of one the walk would list or walk into alone - an entry among
        /// the files where it would walk into it too, as a link this machine cannot follow is listed as a file, passed over
        /// where it would not list it and nothing is at it - and on a
        /// Windows leg, which keeps a link a file's or a directory's, of one it would list or walk into as either
        /// (<see cref="Crossed"/>). An entry this machine hides, or a link that leads into what it hides, is in no list
        /// (<see cref="IFileSystem.EnumerateFiles(string, bool, Action{string})"/>): where the walk would list it or walk into
        /// it, its kind not told, the search is not read (<see cref="Unseen"/>).
        /// </summary>
        /// <param name="tests">The leg's tests.</param>
        /// <param name="walk">The walk.</param>
        /// <param name="leftOut">The excluding patterns, as files are matched by them.</param>
        /// <param name="notWalked">The excluding patterns fast-glob's deep filter reads, as directories are matched by them.</param>
        /// <param name="found">The spec files found so far.</param>
        private static string? Walked(SplitTests tests, Walk walk, List<Regex> leftOut, List<Regex> notWalked, SortedSet<string> found)
        {
            var patterns = walk.Patterns.Select(pattern => LinearRegex.Compile(Expression(pattern, dot: false))).ToList();
            var deep = walk.Patterns.Select(DeepPattern.Of).ToList();
            var windows = PlatformNames.Same(tests.Platform, PlatformNames.Windows);
            var pending = new Stack<(string Directory, string Path, List<string> Above)>();

            pending.Push((Path.Combine(tests.Start, walk.Root), walk.Root, []));

            // Whether the walk lists what is at a path as a file, and walks into it as a directory.
            bool Lists(string path) => patterns.Exists(pattern => pattern.IsMatch(path)) && !leftOut.Exists(pattern => pattern.IsMatch(path));
            bool Enters(string path) => !Skipped(path, notWalked) && DeepPattern.Takes(deep, path);

            while (pending.TryPop(out var at))
            {
                List<string> files;
                List<string> directories;
                var hidden = new List<string>();

                try
                {
                    files = [.. tests.Files.EnumerateFiles(at.Directory, recursive: false, hidden.Add)];
                    directories = [.. tests.Files.EnumerateDirectories(at.Directory)];
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    return $"its search cannot read the directory {(at.Path.Length == 0 ? "where the tests start" : $"'{at.Path}'")}, and fails there";
                }

                // What this machine hides, or a link that leads into it, is in neither list, and what it is is not told: where
                // the walk would list it as a file or walk into it as a directory, the leg's system meets there what cannot be
                // looked at here, the first by name refused. A hidden place the walk never looks at refuses nothing.
                foreach (var entry in hidden.Order(StringComparer.Ordinal))
                {
                    var path = Below(at.Path, entry);

                    if (Lists(path) || Enters(path))
                    {
                        return Unseen(path);
                    }
                }

                foreach (var file in files)
                {
                    var path = Below(at.Path, file);
                    var lists = Lists(path);

                    // An entry among the files may be a link this machine lists as a file and the leg's system follows into a
                    // directory - on a Windows leg a file's link to a directory, on any a link this machine cannot follow -
                    // which is asked about where the walk would walk into it as one. Asked about for that alone, one that has
                    // nothing at its own name is passed over: fast-glob stats no plain file it does not list, and the stat it
                    // takes of a link, listed or not, fails there with ENOENT, which it lets pass (Met).
                    if (!lists && !Enters(path))
                    {
                        continue;
                    }

                    (PathKind Kind, string? Target, string? Crossed) met;

                    try
                    {
                        met = Met(tests, path, file, passable: !lists);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        return Unseen(path);
                    }

                    if (met.Crossed is { } crossed)
                    {
                        return crossed;
                    }

                    if (lists && met.Kind == PathKind.File)
                    {
                        found.Add(path);
                    }
                }

                foreach (var directory in directories)
                {
                    var path = Below(at.Path, directory);
                    var enters = Enters(path);

                    // On a Windows leg an entry among the directories may be a directory's link to a file, which is asked
                    // about where the walk would list it as one.
                    if (!enters && !(windows && Lists(path)))
                    {
                        continue;
                    }

                    (PathKind Kind, string? Target, string? Crossed) met;
                    List<string> above;

                    try
                    {
                        met = Met(tests, path, directory, passable: false);
                        above = met.Target is null || !enters ? at.Above : [.. at.Above, Resolved(tests, at.Directory)];
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        return Unseen(path);
                    }

                    if (met.Crossed is { } crossed)
                    {
                        return crossed;
                    }

                    if (!enters || met.Kind != PathKind.Directory)
                    {
                        continue;
                    }

                    if (met.Target is { } target && above.Exists(one => Holds(target, one, windows)) && DeepPattern.Unbounded(deep, path))
                    {
                        return $"the link '{path}' leads back into a directory its search walks through, below which it looks at every depth, and it follows the link round until the system stops it";
                    }

                    pending.Push((directory, path, above));
                }
            }

            return null;
        }

        /// <summary>
        /// Why a search is not read where what is at <paramref name="path"/>, or where a link it looks for, through or past
        /// leads, cannot be looked at here, to end a sentence: what the
        /// system answers Cypress's own search there is not told by what this machine answers here.
        /// </summary>
        private static string Unseen(string path)
            => $"what is at '{path}' cannot be looked at or followed here, so what Cypress's own search does there cannot be told";

        /// <summary>
        /// The path from where the tests start of <paramref name="entry"/>, which the read of the directory whose path is
        /// <paramref name="path"/> gave: by its name as the read gave it, never made whole, which would take a name Windows
        /// takes for another (<see cref="SpeltPath.TakesForAnother(string)"/>) for that other.
        /// </summary>
        private static string Below(string path, string entry)
        {
            var below = Path.GetFileName(entry);

            return path.Length == 0 ? below : $"{path}/{below}";
        }

        /// <summary><paramref name="path"/> with every link along it followed, no separator at its end.</summary>
        private static string Resolved(SplitTests tests, string path)
            => Path.TrimEndingDirectorySeparator(tests.Files.ResolveLinks(path));

        /// <summary>
        /// What fast-glob takes <paramref name="entry"/>, whose path from where the tests start is <paramref name="path"/>,
        /// met where a walk reads its directory, for: what is there, or for a link what it leads to, every link on the way
        /// followed (<see cref="Through"/>) - a file, a directory, or nothing where the system's stat of the link fails,
        /// which fast-glob neither walks nor lists: with <c>throwErrorOnBrokenSymbolicLink</c> false, its default,
        /// @nodelib/fs.scandir keeps a link whose stat fails, whatever the failure, as the link it is, no file and no
        /// directory (<c>src/providers/async.ts</c>, read), and fast-glob's <c>onlyFiles</c>, its default, lists files alone.
        /// That stat fails where the link leads round to itself (Windows' Node and Linux's, asked), nowhere, below a file or,
        /// outside Windows, past a directory this process may not search, where the walk of links is denied as the stat is.
        /// On a Windows leg a walk denied on the way is raised, never read as a failed stat: Windows passes a directory no
        /// handle here holds where the account may bypass traverse checking, so what the stat finds past it cannot be told
        /// (<see cref="UntoldPathException"/>). A link this machine's walk cannot follow - one whose bytes of
        /// where it leads are no UTF-8, which Linux follows as they are (<see cref="LinkPaths.Resolve(string)"/>) - is raised
        /// so too, never read as one whose stat fails: the leg's system may follow it where this cannot, and what it finds
        /// there cannot be told. Refused by its name (<see cref="Unseen"/>) is an entry the directory read gave that cannot be
        /// looked at here by its own name: one the system takes for another where it is asked for (<see cref="SpeltPath.TakesForAnother(string)"/>)
        /// - on Windows one that ends in a dot or a space, or a device's name, before Windows 11 with any extension, which a
        /// look here takes for another entry, and Node's look, by the whole name, does not - asked of nothing; one this
        /// machine hides (<see cref="Unhidden"/>); and
        /// one the one ask of what is there (<see cref="IFileSystem.KindOf(string)"/>) finds nothing at - a name this machine
        /// cannot look at again as it was read, as one whose bytes are no UTF-8 is on Linux, read with each such byte as
        /// U+FFFD, or one gone since: fast-glob lists a file by what the read said of it, stating no file, and walks into a
        /// directory by it, and the leg's system may hold one there. But one among the files the walk would not list, asked
        /// about only as it would walk into it were it a link that leads to a directory (<paramref name="passable"/>), that
        /// has nothing at its own name is taken for nothing: fast-glob stats no plain file it does not list, and the stat it
        /// takes of a link, listed or not, to know whether to walk into it, fails there with <c>ENOENT</c>, which it lets pass
        /// - a link gone since, and one whose name is no UTF-8, as Node's directory read gives that name with each such byte
        /// as U+FFFD, as this machine reads it, and its stat of the name fails.
        /// </summary>
        /// <param name="tests">The leg's tests.</param>
        /// <param name="path">Its path from where the tests start.</param>
        /// <param name="entry">The entry, as the directory read gave it.</param>
        /// <param name="passable">Whether it is among the files, and the walk would not list it.</param>
        /// <returns>
        /// What it is taken for; where it leads where it is a link that can be followed; and why the search is not read where a
        /// link followed on the way to it is of another kind than what it leads to (<see cref="Crossed"/>).
        /// </returns>
        /// <exception cref="IOException">
        /// The system takes its name for another; it is hidden here, or whether it is cannot be told; nothing is there to look at, but where
        /// <paramref name="passable"/>; or what is there cannot be asked.
        /// </exception>
        /// <exception cref="UntoldPathException">
        /// Where it leads cannot be told past a place the walk of links could not see past - the link itself, where it cannot be
        /// followed here, among them - but for one it was denied outside Windows: let through as itself, to end the command naming the place.
        /// </exception>
        /// <exception cref="UnauthorizedAccessException">This process may not look at it.</exception>
        private static (PathKind Kind, string? Target, string? Crossed) Met(SplitTests tests, string path, string entry, bool passable)
        {
            if (SpeltPath.TakesForAnother(entry))
            {
                throw new IOException($"The system takes '{entry}', which the directory read gave, for another name where it is asked for: what is there cannot be looked at by its own here.");
            }

            var kind = Unhidden(tests, entry, tests.Files.KindOf(entry));

            if (kind == PathKind.None && !passable)
            {
                throw new IOException($"Nothing is at '{entry}', which the directory read gave: its name cannot be looked at again here, or it is gone.");
            }

            if (kind != PathKind.Link)
            {
                return (kind, null, null);
            }

            string target;
            List<(string Link, string To)> followed;

            try
            {
                (target, followed) = Through(tests, entry);
            }
            catch (LinkCycleException)
            {
                // Round to itself: its stat fails, and fast-glob keeps it as the link it is.
                return (PathKind.None, null, null);
            }
            catch (UntoldPathException untold) when (untold.Denied && !PlatformNames.Same(tests.Platform, PlatformNames.Windows))
            {
                // Past what this process may not look at: the walk is denied where the system's stat is, and fast-glob keeps
                // the link as the link it is.
                return (PathKind.None, null, null);
            }

            return (Led(tests, target), target, Crossed(tests, path, followed));
        }

        /// <summary>
        /// What the end <paramref name="end"/> of a link the walk followed is taken for: what is there, as a stat that follows
        /// links says - a file, a directory, or nothing where neither is, but where this machine hides it (<see cref="Unhidden"/>).
        /// The one reading of where a followed link leads, for what is met (<see cref="Met"/>) and for each link on the way to
        /// it (<see cref="Crossed"/>).
        /// </summary>
        /// <exception cref="IOException">It is hidden here, or whether it is cannot be told.</exception>
        /// <exception cref="UntoldPathException">Whether it is hidden here cannot be told past a place the walk of links could not see past: let through as itself.</exception>
        /// <exception cref="UnauthorizedAccessException">Whether it is hidden here cannot be told: this process may not ask the name a directory keeps for an entry on the way.</exception>
        private static PathKind Led(SplitTests tests, string end)
            => Unhidden(tests, end, tests.Files.FileExists(end) ? PathKind.File : tests.Files.DirectoryExists(end) ? PathKind.Directory : PathKind.None);

        /// <summary>
        /// <paramref name="kind"/>, what is at <paramref name="at"/> was taken for, but raised where that is nothing and this
        /// machine hides it, or whether it does cannot be told (<see cref="IFileSystem.IsHidden"/>): the leg's system meets
        /// there what cannot be looked at here - a denial on macOS and Windows - never nothing, so the leg is refused
        /// (<see cref="Unseen"/>), never passed over.
        /// </summary>
        /// <exception cref="IOException">It is hidden here, or whether it is cannot be told.</exception>
        /// <exception cref="UntoldPathException">Whether it is hidden here cannot be told past a place the walk of links could not see past: let through as itself.</exception>
        /// <exception cref="UnauthorizedAccessException">Whether it is hidden here cannot be told: this process may not ask the name a directory keeps for an entry on the way.</exception>
        private static PathKind Unhidden(SplitTests tests, string at, PathKind kind)
            => kind == PathKind.None && tests.Files.IsHidden(at) ? throw new IOException("What is there is hidden here, and nothing of it is told.") : kind;

        /// <summary>
        /// <paramref name="link"/> with every link along it followed, no separator at its end, and each link the one walk of
        /// them followed on the way - a link it leads through, one on the way of what one says, and its own last - by where
        /// that is and where it leads (<see cref="IFileSystem.ResolveLinks(string, Action{string, string})"/>).
        /// </summary>
        private static (string Target, List<(string Link, string To)> Followed) Through(SplitTests tests, string link)
        {
            var followed = new List<(string Link, string To)>();
            var target = Path.TrimEndingDirectorySeparator(tests.Files.ResolveLinks(link, (one, to) => followed.Add((one, to))));

            return (target, followed);
        }

        /// <summary>
        /// Why a search is not read where, on a Windows leg, a link of <paramref name="followed"/>, followed on the way to what
        /// is at <paramref name="path"/> from where the tests start - its own, one it leads through, or one on the way of what
        /// one says - leads to a file or a directory of another kind than the link is, to end a sentence; null where none
        /// does. Windows keeps a link a file's or a directory's, which the one look at what is there itself tells, never
        /// followed (<see cref="IFileSystem.KindOf(string, bool)"/>) - under a held isolation as the directory held that the
        /// link is in reads it, where whether a directory is there follows the link; one gone since it was followed is not
        /// read. What the stat Cypress's own search takes of such a link, or through one, answers on Windows was not read, so
        /// the leg is refused, naming the first such link the walk ended following, wherever the search would list or walk
        /// into what leads through it as either, look for it or walk from it. Node 22.12, asked,
        /// answers that stat EPERM for a file's link to a directory and ENOENT for a directory's link to a file, which would
        /// pass both over as links whose stat fails; but that is not the Node Cypress bundles, whose answers were not read,
        /// so neither is passed over on its word. Outside Windows a link is of no kind of its own.
        /// </summary>
        private static string? Crossed(SplitTests tests, string path, List<(string Link, string To)> followed)
        {
            if (!PlatformNames.Same(tests.Platform, PlatformNames.Windows))
            {
                return null;
            }

            foreach (var (link, to) in followed)
            {
                var led = Led(tests, to);

                if (led == PathKind.None)
                {
                    continue;
                }

                var own = tests.Files.KindOf(link, linkKind: true);

                if (own == PathKind.None)
                {
                    throw new IOException($"Nothing is at '{link}', a link the walk of links followed: it is gone since.");
                }

                // A link told as one is of no kind of its own on this machine.
                if (own == PathKind.Link || own == led)
                {
                    continue;
                }

                var named = FromStart(tests, link);
                var what = $"a {Kind(own)} link that leads to a {Kind(led)}";

                return string.Equals(named, path, StringComparison.OrdinalIgnoreCase)
                    ? $"the link '{path}' is {what}, and what Cypress's own search does at such a link on Windows is not read here"
                    : $"the link '{path}' leads through the link '{named}', {what}, and what Cypress's own search does at such a link on Windows is not read here";
            }

            return null;

            static string Kind(PathKind kind) => kind == PathKind.Directory ? "directory" : "file";
        }

        /// <summary>
        /// The link at <paramref name="link"/>, with no link on the way to it, named by its path from where the tests start,
        /// every link along that followed too, where it is below there; else whole.
        /// </summary>
        private static string FromStart(SplitTests tests, string link)
        {
            var start = Resolved(tests, tests.Start);

            return link.Length > start.Length && Holds(start, link, PlatformNames.Same(tests.Platform, PlatformNames.Windows))
                ? PathContainment.Forward(Path.GetRelativePath(start, link))
                : link;
        }

        /// <summary>
        /// What a look for <paramref name="path"/>, from where the tests start, finds there, each name on the way to it and
        /// its own looked at as the leg's system follows them (<see cref="Followed"/>); with why the look fails, to end a
        /// sentence, where the leg's system fails it. fast-glob looks for a named path by @nodelib/fs.stat, which fails where
        /// a link's stat does, with <c>throwErrorOnBrokenSymbolicLink</c> set as <c>followSymbolicLinks</c> is
        /// (<c>src/readers/reader.ts</c>, read), and starts a walk by reading its root as a directory; only a path not there
        /// passes its error filter. A look below a file fails outside Windows (ENOTDIR), and finds nothing on Windows, where
        /// libuv reads what Windows answers there as ENOENT (<c>src/win/error.c</c>, read; Node's answers there, asked).
        /// </summary>
        private static (PathKind Kind, string? Fails) Look(SplitTests tests, string path)
        {
            var windows = PlatformNames.Same(tests.Platform, PlatformNames.Windows);

            for (var slash = path.IndexOf('/'); ; slash = path.IndexOf('/', slash + 1))
            {
                var name = slash < 0 ? path : path[..slash];
                var (kind, fails) = Followed(tests, name, onTheWay: slash >= 0, windows);

                if (slash < 0 || fails is not null)
                {
                    return (kind, fails);
                }

                if (kind == PathKind.File && !windows)
                {
                    return (kind, $"its search looks for '{path}' below the file '{name}', and fails there");
                }

                if (kind != PathKind.Directory)
                {
                    return (PathKind.None, null);
                }
            }
        }

        /// <summary>
        /// What the leg's system finds at <paramref name="path"/>, from where the tests start, a link there followed: a file,
        /// a directory, or nothing, which a link that leads nowhere finds and a name this machine cannot hold; with why a look
        /// fails there, to end a sentence: where a link leads round to itself - on Windows only at the end of the look, as
        /// Node's look through one on the way to a name finds nothing there (asked of the installed Node: ENOENT, and ELOOP
        /// where the look ends) - or, outside Windows, below a file; and why it is not read where what is there, or where a
        /// link there leads, cannot be looked at or followed here (<see cref="Unseen"/>) - a name the system takes for another
        /// where it is asked for among them, told from where the tests start (<see cref="SpeltPath.TakesForAnother(string, string)"/>),
        /// which a look here takes for that other, and Node's look, by the whole name, does not - or on a Windows leg a link there, or
        /// one it leads through, is of another kind than what it leads to (<see cref="Crossed"/>). Nothing is there only where
        /// the one ask of what is there (<see cref="IFileSystem.KindOf(string)"/>) says so: a path this process may not look at is no
        /// path not there, as fast-glob's error filter lets a path not there alone pass, and nor is one this machine hides, or
        /// one a link there leads to that it hides (<see cref="Unhidden"/>). A place the walk of links could not see past on the
        /// way is no look that fails here: it is let through as itself (<see cref="UntoldPathException"/>), to end the command
        /// naming the place.
        /// </summary>
        private static (PathKind Kind, string? Fails) Followed(SplitTests tests, string path, bool onTheWay, bool windows)
        {
            // A name this machine cannot hold is nowhere here, as Windows answers a look for one (libuv's ENOENT): asked of
            // nothing, as the ask of what is there raises for it.
            if (HeldDirectory.NotOneNameHere(path.AsSpan(path.LastIndexOf('/') + 1)))
            {
                return (PathKind.None, null);
            }

            var at = Path.Combine(tests.Start, path);

            // A name the system takes for another is looked at here as that other, and by Node's look as itself: asked of
            // nothing. Told from where the tests start, as Node's look is, and never from where this process is.
            if (SpeltPath.TakesForAnother(path, tests.Start))
            {
                return (PathKind.None, Unseen(path));
            }

            (PathKind Kind, string? Target) led;
            string? crossed;

            try
            {
                var kind = Unhidden(tests, at, tests.Files.KindOf(at));

                if (kind != PathKind.Link)
                {
                    return (kind, null);
                }

                var (target, followed) = Through(tests, at);

                led = (Unhidden(tests, target, tests.Files.KindOf(target)), target);
                crossed = Crossed(tests, path, followed);
            }
            catch (LinkCycleException)
            {
                return (PathKind.None, windows && onTheWay ? null : $"the link '{path}' leads round to itself, and its search fails there");
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return (PathKind.None, Unseen(path));
            }

            if (crossed is not null)
            {
                return (PathKind.None, crossed);
            }

            if (led.Kind is PathKind.File or PathKind.Directory)
            {
                return (led.Kind, null);
            }

            if (led.Kind == PathKind.Link)
            {
                // Where it leads is a link this machine's walk could not read.
                return (PathKind.None, Unseen(path));
            }

            for (var above = Path.GetDirectoryName(led.Target); !windows && above is not null; above = Path.GetDirectoryName(above))
            {
                if (tests.Files.FileExists(above))
                {
                    return (PathKind.None, $"the link '{path}' leads below a file, and its search fails there");
                }
            }

            return (PathKind.None, null);
        }

        /// <summary>Whether the directory <paramref name="directory"/> is <paramref name="holder"/> or below it, both resolved.</summary>
        private static bool Holds(string holder, string directory, bool windows)
        {
            var comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            return directory.Equals(holder, comparison)
                || (directory.StartsWith(holder, comparison) && directory.Length > holder.Length && directory[holder.Length] == Path.DirectorySeparatorChar)
                || (holder.Length > 0 && holder[^1] == Path.DirectorySeparatorChar && directory.StartsWith(holder, comparison));
        }

        /// <summary>
        /// A pattern as fast-glob 3.3.3's deep filter reads it to choose the directories its walk goes into
        /// (<c>src/providers/matchers/partial.ts</c> and <c>matcher.ts</c>, read): its parts, and how many come before the
        /// first that holds <c>**</c>, its first section; a pattern with no such part is complete.
        /// </summary>
        /// <param name="Parts">Each part as picomatch matches a name by it.</param>
        /// <param name="Section">How many parts its first section holds.</param>
        /// <param name="Complete">Whether no part holds <c>**</c>.</param>
        private sealed record DeepPattern(IReadOnlyList<Regex> Parts, int Section, bool Complete)
        {
            /// <summary><paramref name="pattern"/>, one choice of its braces, as the deep filter reads it.</summary>
            public static DeepPattern Of(string pattern)
            {
                var parts = pattern.Split('/');
                var section = Array.FindIndex(parts, part => part.Contains(Globstar, StringComparison.Ordinal));

                return new([.. parts.Select(part => LinearRegex.Compile("^" + Part(part, dot: false) + "$"))], section < 0 ? parts.Length : section, section < 0);
            }

            /// <summary>
            /// Whether the deep filter takes the directory at <paramref name="path"/>: of the patterns that are not complete or
            /// have more parts than it has levels, one not complete past its first section, or one each of whose first parts
            /// matches its part.
            /// </summary>
            public static bool Takes(List<DeepPattern> deep, string path)
            {
                var parts = path.Split('/');

                return deep.Exists(one => (!one.Complete || one.Parts.Count > parts.Length)
                    && ((!one.Complete && parts.Length > one.Section) || parts.Select((part, at) => one.Parts[at].IsMatch(part)).All(matches => matches)));
            }

            /// <summary>Whether the deep filter takes every directory at any depth below <paramref name="path"/>: a pattern not complete is past its first section there.</summary>
            public static bool Unbounded(List<DeepPattern> deep, string path)
            {
                var levels = path.Count(character => character == '/') + 1;

                return deep.Exists(one => !one.Complete && levels > one.Section);
            }
        }

        /// <summary>
        /// The choices <paramref name="pattern"/>, as Cypress gives it, comes to as fast-glob reads them - a directory's every
        /// file below it, its braces expanded, slashes run together read as one, a leading <c>./</c> passed over - or why it
        /// is not read here, naming it as <paramref name="written"/>. Whether a pattern names a directory dir-glob 3.0.1 asks
        /// of the pattern as it stands, from where the tests start, by a stat that fails its search where it fails but for
        /// nothing there (path-type's, which was not read): that is the one look (<see cref="Look"/>), and a pattern, of
        /// either kind, whose look fails is refused naming why. Whether fast-glob expands braces before it parts the choices
        /// of a pattern into walks and looks for some as files, or walks and matches the pattern as its braces stand
        /// (<c>src/managers/tasks.ts</c>), was not read, so braces are read only where both come to the same
        /// (<see cref="BracesUnread"/>), and refused elsewhere.
        /// </summary>
        private static (IReadOnlyList<string>? Alternatives, string? Unread) Alternatives(SplitTests tests, string file, string written, string pattern, bool windows)
        {
            var writes = $"'{file}' writes the pattern '{written}', ";

            if (pattern.AsSpan().IndexOfAny(Unread) >= 0)
            {
                return (null, $"{writes}whose {string.Join(", ", Unread.Where(character => pattern.Contains(character, StringComparison.Ordinal)).Select(character => $"'{character}'"))} Cypress reads as more than a character{WriteWithThose}");
            }

            // dir-glob: a pattern that names a directory below the start is Node's path.posix.join of it and '**'. Its
            // stat of the pattern is the one look (Look): one that fails, but for nothing there, fails the search.
            var (kind, fails) = Look(tests, pattern);

            if (fails is not null)
            {
                return (null, fails);
            }

            if (kind == PathKind.Directory)
            {
                pattern = Joined(pattern);
            }

            if (Expanded(pattern) is not { } expanded)
            {
                return (null, $"{writes}whose braces are not each a choice parted by ',' that holds no quote{WriteWithThose}");
            }

            if (expanded.Count > 1 && BracesUnread(pattern, expanded) is { } unread)
            {
                return (null, $"{writes}{unread}: write each choice as a pattern of its own");
            }

            var alternatives = new List<string>();

            foreach (var one in expanded)
            {
                var alternative = OneSlash(one);

                alternative = alternative.StartsWith("./", StringComparison.Ordinal) ? alternative[2..] : alternative;

                if (alternative.StartsWith('/') || (windows && alternative.Length > 1 && char.IsAsciiLetter(alternative[0]) && alternative[1] == ':'))
                {
                    return (null, $"{writes}whose path begins at the root of the file system, and the spec files are found here by their paths from where the tests start: write it so");
                }

                if (alternative.Split('/').FirstOrDefault(part => part is "." or "..") is { } place)
                {
                    return (null, $"{writes}whose '{place}' names a directory by where it stands, and the spec files are found here by their paths from where the tests start: write it without");
                }

                if (alternative.Length > 0)
                {
                    alternatives.Add(alternative);
                }
            }

            return (alternatives, null);
        }

        /// <summary>
        /// Why the braces of <paramref name="pattern"/>, whose choices are <paramref name="expanded"/>, are not read, to
        /// follow its name; null where they are. Where every brace stands in its last name after a <c>*</c> or <c>?</c> there,
        /// its choices are each a glob of the same directories, walked from one directory by deep filters that take the same
        /// directories however fast-glob parts them into walks, none looked for as a file, and a name's first <c>.</c> is
        /// matched by them as by the pattern as its braces stand, the glob that may take it standing before them - but for a
        /// <c>**</c> in that name, as written or in a choice, which picomatch 2.3.1 (<c>lib/parse.js</c>, read) reads beside
        /// braces as they stand otherwise than in the choices they expand to: <c>**{.a,.b}</c> beginning a name as any depth
        /// of names, where <c>**.a</c> is one <c>*</c>, and <c>*{*,x}</c> as one name, where <c>**</c> alone is any depth.
        /// </summary>
        private static string? BracesUnread(string pattern, List<string> expanded)
        {
            var name = pattern.LastIndexOf('/') + 1;
            var glob = pattern.AsSpan(name).IndexOfAny('*', '?');

            return glob < 0 || pattern.AsSpan(0, name + glob).Contains('{')
                ? "whose braces are not all in its last name after a '*' or '?' there, and how Cypress's search walks and matches braces elsewhere is not read here"
                : expanded.Exists(choice => choice.AsSpan(name).Contains(Globstar, StringComparison.Ordinal))
                    ? "whose last name holds '**' with its braces, as written or once they are expanded, which Cypress's search reads one way as its braces stand and another as they expand, and which it takes is not read here"
                    : null;
        }

        /// <summary>
        /// Node's <c>path.posix.join</c> of <paramref name="directory"/> and <c>**</c>, as dir-glob makes it of a pattern that
        /// names a directory: its empty parts and <c>.</c> taken out, and each <c>..</c> with the part before it.
        /// </summary>
        private static string Joined(string directory)
        {
            var rooted = directory.StartsWith('/');
            var parts = new List<string>();

            foreach (var part in $"{directory}/{Globstar}".Split('/'))
            {
                if (part.Length == 0 || part == ".")
                {
                    continue;
                }

                if (part == ".." && parts.Count > 0 && parts[^1] != "..")
                {
                    parts.RemoveAt(parts.Count - 1);
                }
                else if (part != ".." || !rooted)
                {
                    parts.Add(part);
                }
            }

            return (rooted ? "/" : string.Empty) + string.Join('/', parts);
        }

        /// <summary>
        /// What fast-glob's brace expansion, micromatch's, makes of <paramref name="pattern"/>: each choice of each pair of
        /// braces in turn, those inside them too; null where a brace is not one of a pair that holds a ',' at its own depth -
        /// whose text, a range's too, the expansion reads otherwise - or a quote stands beside one, whose text it reads.
        /// </summary>
        private static List<string>? Expanded(string pattern)
        {
            var open = pattern.IndexOf('{', StringComparison.Ordinal);
            var close = pattern.IndexOf('}', StringComparison.Ordinal);

            if (open < 0 && close < 0)
            {
                return [pattern];
            }

            if (open < 0 || close < open || pattern.AsSpan().IndexOfAny('\'', '`') >= 0)
            {
                return null;
            }

            var items = new List<string>();
            var depth = 0;
            var from = open + 1;
            var end = -1;

            for (var at = open; at < pattern.Length && end < 0; at++)
            {
                switch (pattern[at])
                {
                    case '{':
                        depth++;
                        break;
                    case '}':
                        depth--;

                        if (depth == 0)
                        {
                            items.Add(pattern[from..at]);
                            end = at;
                        }

                        break;
                    case ',' when depth == 1:
                        items.Add(pattern[from..at]);
                        from = at + 1;
                        break;
                }
            }

            if (end < 0 || items.Count < 2 || Expanded(pattern[(end + 1)..]) is not { } after)
            {
                return null;
            }

            var expanded = new List<string>();

            foreach (var item in items)
            {
                if (Expanded(item) is not { } choices)
                {
                    return null;
                }

                expanded.AddRange(choices.SelectMany(choice => after.Select(rest => pattern[..open] + choice + rest)));
            }

            return expanded;
        }

        /// <summary><paramref name="pattern"/> with each run of slashes read as one, past its first character, as fast-glob reads it.</summary>
        private static string OneSlash(string pattern)
        {
            var text = new System.Text.StringBuilder(pattern.Length);

            foreach (var character in pattern)
            {
                if (character != '/' || text.Length < 2 || text[^1] != '/')
                {
                    text.Append(character);
                }
            }

            return text.ToString();
        }

        /// <summary>Whether fast-glob reads <paramref name="pattern"/> as a glob, and walks for it, and not as a file's path.</summary>
        private static bool IsDynamic(string pattern) => pattern.AsSpan().IndexOfAny('*', '?') >= 0;

        /// <summary>
        /// Where fast-glob walks from for <paramref name="pattern"/>: glob-parent's parent of it - its parts before its last,
        /// up to the first that holds a <c>*</c>, or a <c>?</c> after <c>.</c> or <c>+</c>, the only one is-glob 4.0.3 reads as a
        /// glob there - joined; empty for where the tests start.
        /// </summary>
        private static string Base(string pattern)
        {
            var parts = pattern.Split('/');
            var kept = 0;

            while (kept < parts.Length - 1 && !parts[kept].Contains('*', StringComparison.Ordinal) && !parts[kept].Contains(".?", StringComparison.Ordinal) && !parts[kept].Contains("+?", StringComparison.Ordinal))
            {
                kept++;
            }

            return string.Join('/', parts[..kept]);
        }

        /// <summary>Whether fast-glob's deep filter reads <paramref name="pattern"/>, an excluding one: one that ends with <c>/**</c>, or whose last part is no glob.</summary>
        private static bool Deep(string pattern)
            => pattern.EndsWith("/" + Globstar, StringComparison.Ordinal) || !IsDynamic(pattern[(pattern.LastIndexOf('/') + 1)..]);

        /// <summary>
        /// Whether the directory at <paramref name="path"/>, below where its walk starts, matches one of
        /// <paramref name="notWalked"/>, which fast-glob does not walk into: its own path alone, as fast-glob's deep filter
        /// asks of each directory it meets once (<c>src/providers/filters/deep.ts</c>) - each directory above it was asked as
        /// the walk met it, and where the walk starts never is - so each match is a step (<see cref="Work.Step"/>), linear in
        /// the directories walked.
        /// </summary>
        private static bool Skipped(string path, List<Regex> notWalked)
            => notWalked.Exists(pattern =>
            {
                Work.Step();
                return pattern.IsMatch(path);
            });

        /// <summary>
        /// <paramref name="pattern"/>, one choice of its braces, as the regular expression picomatch 2.3.1 matches a path by,
        /// anchored at both ends: with <paramref name="dot"/> false, no <c>*</c>, <c>?</c> or <c>**</c> is the first <c>.</c>
        /// of a name (as its <c>test/dotfiles.js</c> holds it); <c>**</c> alone in its part any depth of names, the one it ends
        /// a pattern with the directory before it too; globstars one after another one.
        /// </summary>
        private static string Expression(string pattern, bool dot)
        {
            var name = dot ? "[^/]+" : "[^/.][^/]*";
            var parts = new List<string>();

            foreach (var part in pattern.Split('/'))
            {
                if (part != Globstar || parts.Count == 0 || parts[^1] != Globstar)
                {
                    parts.Add(part);
                }
            }

            var text = new System.Text.StringBuilder("^");

            for (var at = 0; at < parts.Count; at++)
            {
                var last = at == parts.Count - 1;

                if (parts[at] != Globstar)
                {
                    text.Append(Part(parts[at], dot)).Append(last ? string.Empty : "/");
                }
                else if (parts.Count == 1)
                {
                    text.Append(name + "(?:/" + name + ")*");
                }
                else if (last)
                {
                    text.Length--;
                    text.Append("(?:/" + name + ")*");
                }
                else
                {
                    text.Append("(?:" + name + "/)*");
                }
            }

            return text.Append('$').ToString();
        }

        /// <summary>
        /// A part of a pattern between its slashes, not <c>**</c> alone, as picomatch reads it: each run of <c>*</c> one, and with
        /// <paramref name="dot"/> false a <c>*</c> or a <c>?</c> it begins with never a <c>.</c>.
        /// </summary>
        private static string Part(string part, bool dot)
        {
            var after = part.TrimStart('*');
            var rest = Characters(after);

            if (after.Length == part.Length)
            {
                return !dot && after.StartsWith('?') ? "[^/.]" + Characters(after[1..]) : rest;
            }

            if (dot)
            {
                return after.Length == 0 ? "[^/]+" : "[^/]*" + rest;
            }

            // The '*' it begins with takes a first character that is no '.', or none, and what follows begins with no '.'.
            return after.Length == 0 ? "[^/.][^/]*"
                : after[0] == '.' ? "[^/.][^/]*" + rest
                : "(?:[^/.][^/]*" + rest + "|" + (after[0] == '?' ? "[^/.]" + Characters(after[1..]) : rest) + ")";
        }

        /// <summary>The characters of a part: each run of <c>*</c> any run of characters but <c>/</c>, <c>?</c> one, every other itself.</summary>
        private static string Characters(string part)
        {
            var text = new System.Text.StringBuilder();

            for (var at = 0; at < part.Length; at++)
            {
                if (part[at] == '*')
                {
                    text.Append("[^/]*");

                    while (at + 1 < part.Length && part[at + 1] == '*')
                    {
                        at++;
                    }
                }
                else
                {
                    text.Append(part[at] == '?' ? "[^/]" : Regex.Escape(part[at].ToString()));
                }
            }

            return text.ToString();
        }
    }
}
