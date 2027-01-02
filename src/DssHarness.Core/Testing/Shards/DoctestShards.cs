using System.Globalization;
using System.Text;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A doctest program's tests in shards, each test case a unit: listed by its <c>--list-test-cases</c> as its XML reporter
/// writes the list, given by their names through <c>--test-case=</c>, and read back from doctest's own XML report. It is
/// known by the options no other runner takes (<see cref="OwnProgram"/>): any written with doctest's <c>dt-</c> prefix, a
/// filter of its own given with its <c>=</c> - doctest reads a value only so - and the long names of the flags only doctest
/// has; never by a name another runner takes too, such as <c>--no-colors</c> or <c>--order-by</c>.
/// </summary>
/// <remarks>
/// <para>
/// Measured with doctest 2.5.3 on MSVC 14.52 (<c>fixtures/shards/doctest</c>). A listing is of what the command's own
/// filters leave, its skipped tests only where <c>--no-skip</c> asks for them; its XML reporter writes it as
/// <c>&lt;doctest&gt;&lt;TestCase name= testsuite= filename= line= skipped=&gt;</c>, the suite the innermost one alone. A
/// template's cases are named by its text and the type in angle brackets (<c>sizes&lt;int&gt;</c>). The filters are
/// whole-name wildcards, <c>*</c> and <c>?</c>, with no escape for either, matched as doctest matches them: byte by byte of
/// a name's UTF-8, a <c>?</c> one byte, the case of ASCII letters alone folded unless <c>--case-sensitive</c> is given. A
/// name without a wildcard, as a filter, runs the names it equals so read, which are tied with it in one shard, found by one
/// table of them. One with a wildcard is given by its name where no other name can match it - none begins as it does
/// before its first wildcard, or none ends as it does after its last, of its length where it holds no <c>*</c>, each
/// counted in one tree of the names - and otherwise by its place: doctest numbers the tests that pass the command's
/// filters in the order it runs them, and <c>--first</c> and <c>--last</c> run those of one range of the numbers, which the
/// listing, made in that order with those filters, gives (<c>Context::run</c>). So no name is ever matched against
/// another. On a Windows leg, whose program reads its command line in the system's code page, a name beyond ASCII is given
/// as the pattern of its bytes, a <c>?</c> for each byte beyond ASCII, weighed as any name with a wildcard is. The tests of
/// each run of consecutive places given so are dealt as one, so a shard runs each such run in one process, which keeps every
/// filter of the command, and never a process a test.
/// Of several <c>--test-case=</c> the last that holds a value is read, and of several <c>--tc=</c> too, the two together;
/// the shard's is the only one on a command line that gives names; the suite, file and exclusion filters stay, for the
/// listing was made with them. A ctest entry's own test-case filter is read here as doctest reads it (<see cref="IReadsItsFilter"/>). A comma and a backslash in a name are
/// escaped to the filter.
/// A name written across two lines is listed, and reported, in an attribute, which every XML reader gives back with one blank
/// in place of the break: its unit is named so, and a filter of that name chooses nothing, so a shard dealt it reports none of
/// it and is red - never a pass that ran less. Name such a test on one line.
/// </para>
/// <para>
/// The read-back is doctest's XML report (<c>--reporters=xml --out=</c>), not its JUnit reporter, which writes one case a
/// subcase leaf where the listing has the test once. The report names every test case of the program, those not chosen as
/// <c>skipped="true"</c> with no results: those are read as loaded, not run. Each shard is given <c>--duration=true</c>, with
/// which the report says what each case that ran took, every run of it for its subcases together (measured with 2.5.3). doctest has one output, so a
/// shard's console holds only what its tests print. A run that chooses nothing ends as one that passed.
/// </para>
/// </remarks>
public sealed class DoctestShards : ITestShardStrategy, IOwnOptions, IReadsItsFilter
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "doctest-report.xml";

    /// <summary>What a listing is written to, below its results directory.</summary>
    private const string ListName = "doctest-list.xml";

    /// <summary>What every option may be written with before its name.</summary>
    private const string Prefix = "dt-";

    private const string Filter = "test-case";
    private const string Reporters = "reporters";
    private const string Out = "out";
    private const string CaseSensitive = "case-sensitive";

    /// <summary>What has its report say how long each test case took; of several, doctest reads the last.</summary>
    private const string Timed = "--duration=true";

    /// <summary>
    /// What begins a listed test's <see cref="ListedTest.Given"/> where it is given by its place, before the place: a line's
    /// end, which no name read from an attribute of doctest's listing holds.
    /// </summary>
    private const char Placed = '\n';

    /// <summary>
    /// What a test-case filter reads as a separator and as an escape; a backslash before either gives the character, and
    /// before any other is itself (<c>parseCommaSepArgs</c>), so nothing else is escaped.
    /// </summary>
    private const string Special = "\\,";

    /// <summary>How a unit's suites are kept in the listing's <c>About</c>, one entry a unit in its order.</summary>
    private const string Suite = "suite=";

    /// <summary>
    /// What is between the suites of one unit - a name in several suites is one unit, which a filter runs in each - in its
    /// entry of <c>About</c>: a line's end, which no name read from an attribute of doctest's listing holds.
    /// </summary>
    private const char Suites = '\n';

    /// <summary>Each option of one spelling, by its whole name: before what reads it as the type is made.</summary>
    private static readonly Dictionary<string, string> Whole = new(StringComparer.Ordinal)
    {
        ["?"] = "help",
        ["h"] = "help",
        ["v"] = "version",
        ["c"] = "count",
        ["ltc"] = "list-test-cases",
        ["lts"] = "list-test-suites",
        ["lr"] = "list-reporters",
        ["tc"] = Filter,
        ["tce"] = "test-case-exclude",
        ["sf"] = "source-file",
        ["sfe"] = "source-file-exclude",
        ["ts"] = "test-suite",
        ["tse"] = "test-suite-exclude",
        ["sc"] = "subcase",
        ["sce"] = "subcase-exclude",
        ["r"] = Reporters,
        ["o"] = Out,
        ["ob"] = "order-by",
        ["rs"] = "rand-seed",
        ["f"] = "first",
        ["l"] = "last",
        ["aa"] = "abort-after",
        ["scfl"] = "subcase-filter-levels",
        ["s"] = "success",
        ["cs"] = CaseSensitive,
        ["e"] = "exit",
        ["d"] = "duration",
        ["m"] = "minimal",
        ["q"] = "quiet",
        ["nt"] = "no-throw",
        ["ne"] = "no-exitcode",
        ["nr"] = "no-run",
        ["ni"] = "no-intro",
        ["nv"] = "no-version",
        ["nc"] = "no-colors",
        ["fc"] = "force-colors",
        ["nb"] = "no-breaks",
        ["ns"] = "no-skip",
        ["gfl"] = "gnu-file-line",
        ["npf"] = "no-path-filenames",
        ["sfp"] = "strip-file-prefixes",
        ["nln"] = "no-line-numbers",
    };

    /// <summary>
    /// The filters, by their whole names, that only a doctest program takes, given with their <c>=</c>: as doctest reads every
    /// option that takes a value, and as no other program's command names one - its test-case filter, by which it is chosen,
    /// and the filters of doctest's own words. A name another program may well take (<c>test-suite</c>, <c>source-file</c>, a
    /// script's own options) tells nothing, so no command of another program is taken for doctest's, nor started to list it.
    /// </summary>
    private static readonly IReadOnlySet<string> OwnFilters = RunnerOptions.Set(
        "test-case test-case-exclude source-file-exclude test-suite-exclude subcase subcase-exclude subcase-filter-levels strip-file-prefixes");

    /// <summary>
    /// The flags, by their long names, that only a doctest program takes. Its short ones (<c>-ns</c>, <c>-ltc</c>) and the
    /// names another program takes too (<c>no-colors</c>, <c>order-by</c>, <c>rand-seed</c>, <c>list-reporters</c>,
    /// <c>no-skip</c>, <c>no-version</c>) tell nothing.
    /// </summary>
    private static readonly IReadOnlySet<string> OwnFlags = RunnerOptions.Set(
        "list-test-cases list-test-suites no-intro no-breaks gnu-file-line no-path-filenames no-line-numbers");

    private static readonly RunnerOptions Options = new()
    {
        // Handed no name in place of its command's own targets: a shard's tests are chosen inside an option's value or a file.
        Place = TargetPlace.Unsaid,
        Valued = RunnerOptions.Set(
            "test-case test-case-exclude source-file source-file-exclude test-suite test-suite-exclude subcase subcase-exclude "
            + "reporters out order-by rand-seed first last abort-after subcase-filter-levels strip-file-prefixes"),
        Flags = RunnerOptions.Set(
            "help version count list-test-cases list-test-suites list-reporters success case-sensitive exit duration minimal quiet "
            + "no-throw no-exitcode no-run no-intro no-version no-colors force-colors no-breaks no-skip gnu-file-line "
            + "no-path-filenames no-line-numbers"),
        Named = Named,
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["first"] = Range,
        ["last"] = Range,
        ["subcase"] = Inside,
        ["subcase-exclude"] = Inside,
        ["subcase-filter-levels"] = Inside,
        ["count"] = "with which it counts its tests and runs none",
        ["list-test-cases"] = "with which it lists its tests and runs none",
        ["list-test-suites"] = "with which it lists its suites and runs none",
        ["list-reporters"] = "with which it lists its reporters and runs none",
        ["no-run"] = "with which it runs no test",
        ["help"] = "with which it prints its help and runs no test",
        ["version"] = "with which it prints its version and runs no test",
        ["no-exitcode"] = "with which it ends as one that passed, whatever its tests came to",
        ["quiet"] = "with which it writes nothing, the report each shard is read by among it",
    };

    private const string Range = "with which it runs a range of its tests by their numbers, which are each shard's own";
    private const string Inside = "with which it chooses inside a test, and a shard is given whole tests";

    /// <summary>What doctest reads as a yes, whatever the case of its letters.</summary>
    private static readonly string[] Yes = ["1", "true", "on", "yes"];

    /// <summary>What doctest reads as a no, whatever the case of its letters.</summary>
    private static readonly string[] No = ["0", "false", "off", "no"];

    /// <inheritdoc/>
    public string Runner => "doctest";

    /// <inheritdoc/>
    public string? TakesWhole => null;

    /// <inheritdoc/>
    /// <remarks>Read of doctest 2.5.3's own code (<c>Context::run</c>): it answers <c>EXIT_FAILURE</c>, 1, where a test failed, to a <c>main</c> that doctest writes or the tests' own code, which goes on as it says.</remarks>
    public string? Untold => "a doctest program ends 1 where a test failed, as any program does at whatever else fails it - a main of its own, which may run more than its tests, what runs as it exits, a sanitizer's report - and its report says nothing of those, so neither tells a run that failed by its red tests alone from one that failed beside them too";

    /// <inheritdoc/>
    /// <remarks>doctest has one output, which a shard's report takes: its console holds only what its tests print.</remarks>
    public bool PrintsItsSummary => false;

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Doctest];

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, this);
    }

    /// <inheritdoc/>
    bool IOwnOptions.IsOwn(string argument) => IsOwnOption(argument);

    /// <inheritdoc/>
    /// <remarks>
    /// Its <c>--test-case=</c>, in any of its spellings, taken off, and its reports (<see cref="Unreported"/>); its other
    /// filters stay, and the listing applies them.
    /// </remarks>
    TestCommand? IReadsItsFilter.Unfiltered(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem is null ? tests.Command with { Arguments = words.With([], null, Filter, Reporters, Out) } : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The patterns doctest reads of its test-case filter (<see cref="TestCases"/>), each matched as doctest matches one
    /// (<see cref="Wildcmp"/>) against each name of the listing read as doctest reads a name (<see cref="Read"/>) - a pattern
    /// with no wildcard looked up in one table of them - under the case rule its command gives (<see cref="IsCaseSensitive"/>);
    /// no pattern chooses every name. Not read on a Windows leg where a pattern holds what is beyond ASCII: the program reads
    /// its command line in the system's code page, and its filter matches bytes.
    /// </remarks>
    Func<SplitTests, IReadOnlySet<string>?> IReadsItsFilter.Chooser(SplitTests program, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(listing);

        var caseSensitive = IsCaseSensitive(program.Command.Arguments);
        var keys = listing.Units.Select(unit => unit.Name).Distinct(StringComparer.Ordinal).ToLookup(name => Read(name, caseSensitive), StringComparer.Ordinal);

        return tests =>
        {
            var patterns = TestCases(tests.Command.Arguments);

            if (patterns.Count == 0)
            {
                return keys.SelectMany(alike => alike).ToHashSet(StringComparer.Ordinal);
            }

            if (PlatformNames.Same(tests.Platform, PlatformNames.Windows) && patterns.Any(pattern => pattern.AsSpan().ContainsAnyExceptInRange((char)0, (char)0x7F)))
            {
                return null;
            }

            var chosen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var key in patterns.Select(pattern => Read(pattern, caseSensitive)))
            {
                if (key.AsSpan().IndexOfAny('*', '?') < 0)
                {
                    chosen.UnionWith(keys[key]);
                    continue;
                }

                foreach (var alike in keys.Where(alike => Wildcmp(alike.Key, key)))
                {
                    chosen.UnionWith(alike);
                }
            }

            return chosen;
        };
    }

    /// <summary>
    /// The patterns of a command's test-case filter as doctest reads them: of <c>test-case=</c> and of <c>tc=</c> each the value
    /// its option reader finds (<see cref="OptionValue"/>), apart at each comma no backslash escapes, a backslash before a comma
    /// or a backslash taken off, and an empty part left out (<c>parseCommaSepArgs</c>); the two together.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    internal static IReadOnlyList<string> TestCases(IReadOnlyList<string> arguments)
        => [.. new[] { "test-case=", "tc=" }.Select(option => OptionValue(arguments, option)).OfType<string>().SelectMany(Patterns)];

    /// <summary>
    /// The value doctest reads of an option (<c>parseOption</c>): as <paramref name="option"/> is written, else with its
    /// <c>dt-</c> prefix (<see cref="OptionIn"/>); null where neither is given a value.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="option">The option's name, with its <c>=</c>.</param>
    private static string? OptionValue(IReadOnlyList<string> arguments, string option)
        => OptionIn(arguments, option, value: true) ?? OptionIn(arguments, Prefix + option, value: true);

    /// <summary>
    /// Where doctest finds an option (<c>parseOptionImpl</c>): from the last argument to the first, the first that holds
    /// <paramref name="pattern"/> with only dashes before it, and at least one - for a value, the first such with a value
    /// after it; for a flag, the first that ends with it. The value, or for a flag the empty text; null where none is.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="pattern">The option's name, with its <c>=</c> where it takes a value.</param>
    /// <param name="value">Whether a value is read.</param>
    private static string? OptionIn(IReadOnlyList<string> arguments, string pattern, bool value)
    {
        for (var at = arguments.Count - 1; at >= 0; at--)
        {
            Work.Step();

            var argument = arguments[at];
            var found = argument.IndexOf(pattern, StringComparison.Ordinal);

            if (found <= 0 || argument.AsSpan(0, found).ContainsAnyExcept('-'))
            {
                continue;
            }

            var rest = argument[(found + pattern.Length)..];

            if (!value ? rest.Length == 0 : rest.Length > 0)
            {
                return rest;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a command's filters are matched by case, as doctest reads it (<c>DOCTEST_PARSE_AS_BOOL_OR_FLAG</c>): the
    /// value of <c>case-sensitive=</c>, else of <c>cs=</c>, where it is a yes or a no doctest knows; else whether either is
    /// given as a flag; else not.
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    internal static bool IsCaseSensitive(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        foreach (var option in new[] { "case-sensitive=", "cs=" })
        {
            if (OptionValue(arguments, option) is not { } given)
            {
                continue;
            }

            if (Array.Exists(Yes, word => Ascii.EqualsIgnoreCase(given, word)))
            {
                return true;
            }

            if (Array.Exists(No, word => Ascii.EqualsIgnoreCase(given, word)))
            {
                return false;
            }
        }

        return new[] { "case-sensitive", "cs" }.Any(flag => OptionIn(arguments, flag, value: false) is not null || OptionIn(arguments, Prefix + flag, value: false) is not null);
    }

    /// <summary>
    /// Whether <paramref name="name"/> matches <paramref name="pattern"/> as doctest's <c>detail::wildcmp</c> matches them,
    /// both read as doctest reads a name (<see cref="Read"/>): a <c>?</c> any one character, a <c>*</c> any run of them, the
    /// last <c>*</c> taken one character further where what follows it fails.
    /// </summary>
    /// <param name="name">A name, read.</param>
    /// <param name="pattern">A pattern, read.</param>
    internal static bool Wildcmp(string name, string pattern)
    {
        var (at, wild) = (0, 0);

        // Up to the first '*', each character matched alike or by a '?'.
        while (at < name.Length && (wild == pattern.Length || pattern[wild] != '*'))
        {
            Work.Step();

            if (wild == pattern.Length || (pattern[wild] != name[at] && pattern[wild] != '?'))
            {
                return false;
            }

            (wild, at) = (wild + 1, at + 1);
        }

        var (resumeWild, resumeAt) = (wild, at);

        while (at < name.Length)
        {
            Work.Step();

            if (wild < pattern.Length && pattern[wild] == '*')
            {
                if (++wild == pattern.Length)
                {
                    return true;
                }

                (resumeWild, resumeAt) = (wild, at + 1);
            }
            else if (wild < pattern.Length && (pattern[wild] == name[at] || pattern[wild] == '?'))
            {
                (wild, at) = (wild + 1, at + 1);
            }
            else
            {
                (wild, at) = (resumeWild, resumeAt++);
            }
        }

        while (wild < pattern.Length && pattern[wild] == '*')
        {
            wild++;
        }

        return wild == pattern.Length;
    }

    /// <summary>The patterns a test-case filter gives, apart at each comma no backslash escapes, a backslash before a comma or a backslash taken off, an empty one left out (<c>parseCommaSepArgs</c>).</summary>
    /// <param name="filter">The filter's value.</param>
    private static IEnumerable<string> Patterns(string filter)
    {
        var pattern = new StringBuilder();

        for (var at = 0; at < filter.Length; at++)
        {
            Work.Step();

            if (filter[at] == '\\' && at + 1 < filter.Length && Special.Contains(filter[at + 1], StringComparison.Ordinal))
            {
                pattern.Append(filter[++at]);
            }
            else if (filter[at] == ',')
            {
                if (pattern.Length > 0)
                {
                    yield return pattern.ToString();
                }

                pattern.Clear();
            }
            else
            {
                pattern.Append(filter[at]);
            }
        }

        if (pattern.Length > 0)
        {
            yield return pattern.ToString();
        }
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return ListingProblem(tests)
            ?? Options.Read(tests.Command.Arguments).Values(Out).Select(path => ShardReports.Apart(tests, path)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    /// <remarks>Where its <c>--out</c> writes is none of a listing's, which names its own in its place.</remarks>
    public string? ListingProblem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem ?? words.Refused(Refused);
    }

    /// <inheritdoc/>
    /// <remarks>Its <c>--reporters</c> and its <c>--out</c>, in any of their spellings, taken off.</remarks>
    public TestCommand Unreported(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem is null ? tests.Command with { Arguments = words.With([], null, Reporters, Out) } : tests.Command;
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);
        var list = Path.Combine(tests.Results, ListName);

        tests.Delete(list);

        var answer = await tests.Ask(
            tests.Command with { Arguments = words.With(["--list-test-cases", "--reporters=xml", $"--out={list}"], null, Reporters, Out) },
            cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Wrote(list))
        {
            throw Unlisted($"did not list its tests as XML, as its XML reporter does: {answer.Said}");
        }

        string? problem = null;
        var cases = new List<(string Name, string Suite)>();

        try
        {
            using var text = new StreamReader(tests.OpenRead(list), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var reader = JUnitReport.ReaderOf(text);

            if (JUnitReport.RootOf(reader) is not "doctest" and var root)
            {
                problem = $"the root of what it wrote is '{root}', and a listing's is 'doctest'";
            }
            else
            {
                JUnitReport.ElementsOf(reader, () => reader.LocalName == "TestCase", element => cases.Add(((string?)element.Attribute("name") ?? string.Empty, (string?)element.Attribute("testsuite") ?? string.Empty)));
            }
        }
        catch (XmlException ex)
        {
            problem = JUnitReport.Unread(ex, () => new StreamReader(tests.OpenRead(list), Encoding.UTF8, detectEncodingFromByteOrderMarks: true));
        }

        if (problem is not null)
        {
            throw Unlisted($"could not list its tests: {problem}");
        }

        if (cases.Exists(test => test.Name.Length == 0))
        {
            throw Unlisted($"lists a test case of no name, and no test-case filter chooses it alone. Give it a name");
        }

        // A filter is a wildcard pattern matched without regard to case: whatever else a name given as one would run is tied
        // to it, so the two are never dealt apart and the shard that runs one runs exactly what it was dealt; a name no filter
        // of it chooses alone is given by its place, the test's number among those listed, which doctest's range reads.
        var (placed, tied, patterns) = Chosen([.. cases.Select(test => test.Name).Distinct(StringComparer.Ordinal)], IsCaseSensitive(tests.Command.Arguments), PlatformNames.Same(tests.Platform, PlatformNames.Windows));
        var together = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var alike in tied)
        {
            foreach (var name in alike)
            {
                together[name] = alike[0];
            }
        }

        foreach (var (name, run) in PlacedRuns(cases, placed))
        {
            together[name] = run;
        }

        var units = cases.Select((test, at) => (test.Name, test.Suite, Place: at + 1))
            .GroupBy(test => test.Name, StringComparer.Ordinal)
            .Select(same => (Unit: new TestUnit(same.Key, [.. same.Select(test => new ListedTest(test.Name, placed.Contains(test.Name) ? $"{Placed}{test.Place.ToString(CultureInfo.InvariantCulture)}" : Quoted(patterns.GetValueOrDefault(test.Name, test.Name))))])
            {
                Together = together.GetValueOrDefault(same.Key),
            }, Suites: string.Join(Suites, same.Select(test => test.Suite).Distinct(StringComparer.Ordinal))))
            .ToList();

        return new TestListing([.. units.Select(unit => unit.Unit)], [.. units.Select(unit => $"{Suite}{unit.Suites}")])
        {
            MayBeGone = "a test doctest skips is listed only where --no-skip asks for it",
            AboutEachUnit = true,
        };

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"doctest {why}. No test was run.");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The units given by their names are in as few runs as their names fit; those given by their places are in a run for
    /// each range of places among them, which runs exactly those: each run of consecutive places is dealt as one
    /// (<see cref="PlacedRuns"/>), so a shard holds whole ones.
    /// </remarks>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var named = units.Where(unit => !IsPlaced(unit)).ToList();
        var runs = new List<ShardRun>();

        if (named.Count > 0)
        {
            runs.AddRange(GivenText.Runs(
                Runner,
                named,
                unit => unit.Tests[0].Given,
                GivenText.RoomOf(tests.Command),
                names => Reported(tests, next(), [$"--{Filter}={string.Join(',', names)}"], Filter),
                joined: ($"--{Filter}=", name => GivenText.LengthWithin($"{name},"))));
        }

        var places = units.Where(IsPlaced)
            .SelectMany(unit => unit.Tests.Select(test => int.Parse(test.Given.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture)))
            .Order()
            .ToList();

        for (var at = 0; at < places.Count;)
        {
            var (first, last) = (places[at], places[at]);

            while (++at < places.Count && places[at] == last + 1)
            {
                last = places[at];
            }

            runs.Add(Reported(tests, next(), [$"--first={first.ToString(CultureInfo.InvariantCulture)}", $"--last={last.ToString(CultureInfo.InvariantCulture)}"]));
        }

        return runs;

        static bool IsPlaced(TestUnit unit) => unit.Tests[0].Given.StartsWith(Placed);
    }

    /// <summary>
    /// What each name given by its places is dealt with: the placed tests of each run of consecutive places are dealt as one,
    /// so a shard runs each such run in one process (<see cref="Give"/>) and never one a test; runs a name's places are in
    /// are one too, for a unit is dealt whole. Found in steps linear in the places: one pass numbers the runs, one links each
    /// name's later runs to its first, and one walk of those links groups them.
    /// </summary>
    /// <param name="cases">The listed test cases, in the order doctest runs them, which their places count.</param>
    /// <param name="placed">The names given by their places.</param>
    /// <returns>Each placed name, with what it is dealt with: a line's end and its group's number, which no name holds.</returns>
    internal static IEnumerable<(string Name, string Run)> PlacedRuns(IReadOnlyList<(string Name, string Suite)> cases, IReadOnlySet<string> placed)
    {
        // Each run of consecutive placed places, numbered in their order.
        var runOf = new int[cases.Count];
        var links = new List<List<int>>();

        for (var at = 0; at < cases.Count; at++)
        {
            Work.Step();

            if (!placed.Contains(cases[at].Name))
            {
                runOf[at] = -1;
            }
            else if (at > 0 && runOf[at - 1] >= 0)
            {
                runOf[at] = runOf[at - 1];
            }
            else
            {
                runOf[at] = links.Count;
                links.Add([]);
            }
        }

        // A name's runs, linked to the first of them both ways.
        var firstRun = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var at = 0; at < cases.Count; at++)
        {
            Work.Step();

            if (runOf[at] >= 0 && !firstRun.TryAdd(cases[at].Name, runOf[at]) && firstRun[cases[at].Name] is var first && first != runOf[at])
            {
                links[first].Add(runOf[at]);
                links[runOf[at]].Add(first);
            }
        }

        // Each group of linked runs, named by its first.
        var group = new int[links.Count];
        Array.Fill(group, -1);

        for (var run = 0; run < links.Count; run++)
        {
            if (group[run] >= 0)
            {
                continue;
            }

            var reached = new Stack<int>([run]);
            group[run] = run;

            while (reached.TryPop(out var one))
            {
                foreach (var other in links[one])
                {
                    Work.Step();

                    if (group[other] < 0)
                    {
                        group[other] = run;
                        reached.Push(other);
                    }
                }
            }
        }

        return firstRun.Select(name => (name.Key, $"{Placed}{group[name.Value].ToString(CultureInfo.InvariantCulture)}"));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A word of the report that is no test - a test case left out by the shard's filter or marked to skip, told as loaded -
    /// is held by no unit: the report names every test case of the program, and a shard is held to the ones it was given.
    /// </remarks>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        if (test.Loaded)
        {
            return [];
        }

        return test.Names;
    }

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return Holding(listing, test.Groups, test.Name, test.Cases);
    }

    /// <summary>
    /// The units that hold a test the graph lists by <paramref name="name"/> in the suite <paramref name="groups"/> names
    /// innermost: those whose name is that name, and for a template's test those whose name begins with it and continues in
    /// angle brackets. Where the graph names a suite, only a unit of that suite answers - one whose suites the listing does
    /// not say, as a listing of several programs made one may not, answers none; where it names none (the test is in none,
    /// or code makes the suite's name), a unit of any suite does. A name code makes answers none; a template's name that
    /// holds an angle bracket itself is answered by its cases in any suite - more, never fewer. Found through the listing's
    /// index (<see cref="NameIndex"/>), made once (<see cref="ListingIndex.Own"/>): every unit found holds the test, however
    /// many programs of a listing made one share a name - a step for each unit indexed, each character of its names and
    /// suites, each key it is indexed under, and each unit found (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="groups">The graph's names of the suites around the test, outermost first; a <see langword="null"/> entry where code makes one.</param>
    /// <param name="name">The test's own name, as doctest prints it.</param>
    /// <param name="cases">Whether a runner makes several cases of it.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, IReadOnlyList<string?>? groups, string? name, bool cases)
    {
        ArgumentNullException.ThrowIfNull(listing);

        if (name is null)
        {
            return [];
        }

        var index = ListingIndex.Own(listing, nameof(DoctestShards), NameIndex.Of);
        var asked = TextSlice.Of(name);
        var suite = groups is { Count: > 0 } && groups[^1] is { } innermost ? TextSlice.Of(innermost) : (TextSlice?)null;

        // The unit of its own name, in its suite or any; where it has cases, each named for it before its first angle
        // bracket in its suite, or any - and any such case of a name that holds an angle bracket, in any suite.
        var own = suite is { } within ? index.InSuite[(asked, true, within)] : index.AnySuite[(asked, true)];
        IEnumerable<TestUnit> templated = !cases ? []
            : suite is { } inner && !name.Contains('<', StringComparison.Ordinal) ? index.InSuite[(asked, false, inner)]
            : index.AnySuite[(asked, false)];

        return own.Concat(templated).Select(unit =>
        {
            Work.Step();

            return unit;
        });
    }

    /// <summary>
    /// A listing's units by every name a test of the graph's is held by - its own, whole, and the name before each of its
    /// angle brackets, a template test's, whose cases are named for their types - of any suite (<see cref="AnySuite"/>); and
    /// by each suite the listing says it is in, joined to its whole name and to its name before its first angle bracket
    /// alone (<see cref="InSuite"/>). So a unit is indexed under as many keys as its names and twice its suites, never
    /// their product, each name and suite a slice, never a copy (<see cref="TextSlice"/>); each unit once under each key,
    /// in the listing's order.
    /// </summary>
    /// <param name="AnySuite">The units by each name, whatever their suites.</param>
    /// <param name="InSuite">
    /// The units by each of their suites, with their whole name, and with their name before its first angle bracket where
    /// it has one; none whose suites the listing does not say.
    /// </param>
    private sealed record NameIndex(
        ILookup<(TextSlice Name, bool Whole), TestUnit> AnySuite,
        ILookup<(TextSlice Name, bool Whole, TextSlice Suite), TestUnit> InSuite)
    {
        /// <summary>The index of <paramref name="listing"/>.</summary>
        /// <param name="listing">What doctest listed: its own, or the listings of several of its programs made one.</param>
        public static NameIndex Of(TestListing listing)
        {
            var units = listing.Units
                .Select((unit, at) =>
                {
                    Work.Step();

                    // Its suites as the listing says them, a unit in its order; none where a listing made of several says none.
                    IReadOnlyList<TextSlice> suites = listing.About.ElementAtOrDefault(at) is { } about && about.StartsWith(Suite, StringComparison.Ordinal)
                        ? [.. about[Suite.Length..].Split(Suites).Distinct(StringComparer.Ordinal).Select(TextSlice.Of)]
                        : [];

                    return (Unit: unit, Names: Names(unit.Name).ToList(), Suites: suites);
                })
                .ToList();

            return new(
                units.SelectMany(one => one.Names.Select(key => Keyed(key, one.Unit))).ToLookup(pair => pair.Key, pair => pair.Unit),
                units.SelectMany(one => one.Suites.SelectMany(suite => Joined(one.Names, suite).Select(key => Keyed(key, one.Unit)))).ToLookup(pair => pair.Key, pair => pair.Unit));

            // Its whole name with the suite, and its name before its first angle bracket - the second name, where it has one.
            static IEnumerable<(TextSlice Name, bool Whole, TextSlice Suite)> Joined(List<(TextSlice Name, bool Whole)> names, TextSlice suite)
                => names.Take(2).Select(key => (key.Name, key.Whole, suite));

            // A step for each key a unit is indexed under.
            static (TKey Key, TestUnit Unit) Keyed<TKey>(TKey key, TestUnit unit)
            {
                Work.Step();

                return (key, unit);
            }
        }

        /// <summary>
        /// The names a unit is found by: its own, whole, and what comes before each of its angle brackets, first to last,
        /// each once - each of a length of its own - and each a slice of its name.
        /// </summary>
        private static IEnumerable<(TextSlice Name, bool Whole)> Names(string name)
        {
            var slices = new TextSlices(name);

            yield return (slices.Whole, true);

            for (var at = name.IndexOf('<', StringComparison.Ordinal); at >= 0; at = name.IndexOf('<', at + 1))
            {
                yield return (slices.Slice(0, at), false);
            }
        }
    }

    /// <summary>
    /// How each of <paramref name="names"/> is given doctest's filter, where a name is a pattern of it. One without a wildcard
    /// chooses the names read alike with it - as doctest reads a name and a filter, by the bytes of its UTF-8 with the case of
    /// each ASCII letter folded unless <paramref name="caseSensitive"/> (<c>tolower</c> in the C locale, <c>detail::wildcmp</c>) -
    /// which are tied, found by one table of them. One with a wildcard is given by its name where it can match no other
    /// (<see cref="Spelled.Alone"/>), tied as any is; every other is given by its places. On a Windows leg, whose program reads
    /// its command line in the system's code page, a name beyond ASCII is given as the pattern of its bytes - a <c>?</c> for
    /// each byte beyond ASCII (<see cref="BytesOf"/>), which every code page carries - weighed as any name with a wildcard is,
    /// and given by its places where that pattern can match another. No name is matched against another.
    /// </summary>
    /// <param name="names">The listed names, each once.</param>
    /// <param name="caseSensitive">Whether <c>--case-sensitive</c> is given.</param>
    /// <param name="windows">Whether the leg is a Windows one.</param>
    /// <returns>
    /// The names given by their places; those given by their names that are read alike, two or more each in their ordinal
    /// order; and each name given as another pattern than itself, with that pattern.
    /// </returns>
    internal static (IReadOnlySet<string> Placed, IReadOnlyList<IReadOnlyList<string>> Tied, IReadOnlyDictionary<string, string> Patterns) Chosen(
        IReadOnlyList<string> names,
        bool caseSensitive,
        bool windows)
    {
        ArgumentNullException.ThrowIfNull(names);

        var spelled = new Spelled(names, caseSensitive);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var tied = new List<IReadOnlyList<string>>();
        var patterns = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var alike in spelled.Keys)
        {
            var ordered = alike.Order(StringComparer.Ordinal).ToList();

            // Names read alike hold their bytes beyond ASCII at the same places: one pattern of them chooses them all.
            var pattern = windows && alike.Key.AsSpan().ContainsAnyExceptInRange((char)0, (char)0x7F) ? BytesOf(ordered[0]) : null;

            if (!spelled.Alone(pattern is null ? alike.Key : Read(pattern, caseSensitive)))
            {
                placed.UnionWith(alike);
                continue;
            }

            if (pattern is not null)
            {
                foreach (var name in ordered)
                {
                    patterns[name] = pattern;
                }
            }

            if (ordered.Count > 1)
            {
                tied.Add(ordered);
            }
        }

        return (placed, tied, patterns);
    }

    /// <summary>
    /// <paramref name="name"/> as a pattern of its bytes doctest matches it by: each character within ASCII itself, and a
    /// <c>?</c> for each byte of the UTF-8 of every other - a character that is no Unicode text as the three of the one that
    /// stands for it, as the name's bytes are read (<see cref="Read"/>).
    /// </summary>
    /// <param name="name">The name.</param>
    internal static string BytesOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var pattern = new StringBuilder(name.Length);

        foreach (var rune in name.EnumerateRunes())
        {
            if (rune.IsAscii)
            {
                pattern.Append((char)rune.Value);
            }
            else
            {
                pattern.Append('?', rune.Utf8SequenceLength);
            }
        }

        return pattern.ToString();
    }

    /// <summary>A name as doctest reads it: a character a byte of its UTF-8, an ASCII letter in lower case unless <paramref name="caseSensitive"/>.</summary>
    /// <param name="name">The name.</param>
    /// <param name="caseSensitive">Whether <c>--case-sensitive</c> is given.</param>
    private static string Read(string name, bool caseSensitive)
    {
        var bytes = Encoding.UTF8.GetBytes(name);

        return string.Create(bytes.Length, (bytes, caseSensitive), static (read, given) =>
        {
            for (var at = 0; at < given.bytes.Length; at++)
            {
                var one = given.bytes[at];

                read[at] = (char)(!given.caseSensitive && one is >= (byte)'A' and <= (byte)'Z' ? one + ('a' - 'A') : one);
            }
        });
    }

    /// <summary>
    /// Whether <paramref name="argument"/> gives an option only doctest's programs take: any with its <c>dt-</c> prefix, a filter
    /// of its own with its <c>=</c>, or a flag of its own by its long name, alone or with the value doctest reads after its <c>=</c>.
    /// </summary>
    /// <param name="argument">The argument.</param>
    private static bool IsOwnOption(string argument)
    {
        if (!argument.StartsWith('-'))
        {
            return false;
        }

        var equals = argument.IndexOf('=', StringComparison.Ordinal);
        var option = equals > 0 ? argument[..equals] : argument;
        var spelled = option.TrimStart('-');

        return spelled.StartsWith(Prefix, StringComparison.Ordinal)
            || OwnFlags.Contains(spelled)
            || (equals > 0 && OwnFilters.Contains(Named(option)));
    }

    /// <summary>An option by its whole name: its dashes, its <c>dt-</c> prefix and its short spelling taken off.</summary>
    /// <param name="option">The option as it is written, without its value.</param>
    private static string Named(string option)
    {
        var name = option.TrimStart('-');

        if (name.StartsWith(Prefix, StringComparison.Ordinal))
        {
            name = name[Prefix.Length..];
        }

        return Whole.GetValueOrDefault(name, name);
    }

    /// <summary>
    /// <paramref name="run"/>, of what <paramref name="chosen"/> chooses, with its XML report below its own results directory in
    /// place of any output its command names.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="run">The run, made as any is.</param>
    /// <param name="chosen">The options that choose its tests: a filter of their names, or the range of their places.</param>
    /// <param name="replaced">The option of the command's that <paramref name="chosen"/> takes the place of, if any.</param>
    private static ShardRun Reported(SplitTests tests, ShardRun run, IReadOnlyList<string> chosen, params string[] replaced)
    {
        var words = Options.Read(run.Command.Arguments);
        var report = Path.Combine(run.Results, ReportName);

        return run with
        {
            Command = run.Command with { Arguments = words.With([.. chosen, Timed, "--reporters=xml", $"--out={report}"], null, [.. replaced, Reporters, Out]) },
            Report = ShardReports.At(tests, report),
        };
    }

    /// <summary><paramref name="name"/> as a filter holds it: a comma and a backslash escaped.</summary>
    /// <param name="name">The name.</param>
    private static string Quoted(string name)
    {
        var quoted = new System.Text.StringBuilder(name.Length);

        foreach (var character in name)
        {
            if (Special.Contains(character))
            {
                quoted.Append('\\');
            }

            quoted.Append(character);
        }

        return quoted.ToString();
    }

    /// <summary>
    /// A listing's names as doctest's filter reads them (<see cref="Read"/>): each such key with the names read as it, and
    /// the keys in one tree of their characters and in one of them read backwards (<see cref="KeyTree"/>), where each place
    /// counts the keys below it - how many begin, or end, with any text, and how many of each length do. Built and asked in
    /// steps linear in the names.
    /// </summary>
    private sealed class Spelled
    {
        private readonly KeyTree _forward = new();
        private readonly KeyTree _backward = new();

        /// <summary>Reads <paramref name="names"/>.</summary>
        /// <param name="names">The listed names, each once.</param>
        /// <param name="caseSensitive">Whether <c>--case-sensitive</c> is given.</param>
        public Spelled(IReadOnlyList<string> names, bool caseSensitive)
        {
            Keys = names.ToLookup(name => Read(name, caseSensitive), StringComparer.Ordinal);

            foreach (var alike in Keys)
            {
                _forward.Add(alike.Key);
                _backward.Add(KeyTree.Backwards(alike.Key));
            }
        }

        /// <summary>Each key, with the names read as it.</summary>
        public ILookup<string, string> Keys { get; }

        /// <summary>
        /// Whether <paramref name="key"/>, as a filter, matches no other key: it holds no wildcard; or no other key begins as it
        /// does before its first wildcard, or none ends as it does after its last, as every key it matches must - of its own
        /// length where it holds no <c>*</c>, a <c>?</c> one character.
        /// </summary>
        /// <param name="key">One of the keys.</param>
        public bool Alone(string key)
        {
            var first = key.AsSpan().IndexOfAny('*', '?');

            if (first < 0)
            {
                return true;
            }

            int? length = key.AsSpan().Contains('*') ? null : key.Length;

            return _forward.Count(key.AsSpan(0, first), length) == 1
                || _backward.Count(KeyTree.Backwards(key[(key.AsSpan().LastIndexOfAny('*', '?') + 1)..]), length) == 1;
        }
    }
}
