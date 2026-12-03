using System.Text;
using System.Xml;
using DssHarness.Core.Mutations;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A doctest program's tests in shards, each test case a unit: listed by its <c>--list-test-cases</c> as its XML reporter
/// writes the list, given by their names through <c>--test-case=</c>, and read back from doctest's own XML report. It is
/// known by the options only doctest's programs take (<see cref="OwnProgram"/>): every one may be written with a
/// <c>dt-</c> prefix, and the names only doctest has tell it.
/// </summary>
/// <remarks>
/// <para>
/// Measured with doctest 2.5.3 on MSVC 14.52 (<c>fixtures/shards/doctest</c>). A listing is of what the command's own
/// filters leave, its skipped tests only where <c>--no-skip</c> asks for them; its XML reporter writes it as
/// <c>&lt;doctest&gt;&lt;TestCase name= testsuite= filename= line= skipped=&gt;</c>, the suite the innermost one alone. A
/// template's cases are named by its text and the type in angle brackets (<c>sizes&lt;int&gt;</c>). The filters are
/// whole-name wildcards, <c>*</c> and <c>?</c>, matched without regard to case unless <c>--case-sensitive</c> is given, so
/// every test a name's filter would run besides it - its case-alike, what its wildcards match - is tied with it in one shard.
/// Of several <c>--test-case=</c> the last alone is read, so the shard's is the only one on its command line; the suite, file
/// and exclusion filters stay, for the listing was made with them. A comma and a backslash in a name are escaped to the filter.
/// A name written across two lines is listed, and reported, in an attribute, which every XML reader gives back with one blank
/// in place of the break: its unit is named so, and a filter of that name chooses nothing, so a shard dealt it reports none of
/// it and is red - never a pass that ran less. Name such a test on one line.
/// </para>
/// <para>
/// The read-back is doctest's XML report (<c>--reporters=xml --out=</c>), not its JUnit reporter, which writes one case a
/// subcase leaf where the listing has the test once. The report names every test case of the program, those not chosen as
/// <c>skipped="true"</c> with no results: those are read as loaded, not run. doctest has one output, so a shard's console
/// holds only what its tests print. A run that chooses nothing ends as one that passed.
/// </para>
/// </remarks>
public sealed class DoctestShards : ITestShardStrategy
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

    /// <summary>The names that, spelled without their dashes and prefix, only a doctest program takes.</summary>
    private static readonly IReadOnlySet<string> Own = RunnerOptions.Set(
        "test-case test-case-exclude source-file source-file-exclude test-suite test-suite-exclude subcase subcase-exclude "
        + "list-test-cases list-test-suites list-reporters no-run no-skip no-exitcode no-intro no-version no-colors force-colors "
        + "no-breaks gnu-file-line no-path-filenames strip-file-prefixes no-line-numbers abort-after order-by rand-seed "
        + "subcase-filter-levels no-throw case-sensitive");

    private static readonly RunnerOptions Options = new()
    {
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
    };

    private const string Range = "with which it runs a range of its tests by their numbers, which are each shard's own";
    private const string Inside = "with which it chooses inside a test, and a shard is given whole tests";

    /// <inheritdoc/>
    public string Runner => "doctest";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Doctest];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("doctest reads a name as wildcard patterns matched by its own rules, its case folded unless asked otherwise, which this build does not read for a name");

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, IsOwn);
    }

    /// <inheritdoc/>
    /// <remarks>None: doctest's tests are a program of their own, known by an option only its programs take, whatever it is called.</remarks>
    public bool Reads(string program) => false;

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? words.Values(Out).Select(path => ShardReports.Apart(tests, path)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);
        var list = Path.Combine(tests.Results, ListName);

        tests.Files.DeleteFile(list);

        var answer = await tests.Ask(
            tests.Command with { Arguments = words.With(["--list-test-cases", "--reporters=xml", $"--out={list}"], null, Reporters, Out) },
            cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Files.FileExists(list))
        {
            throw Unlisted($"did not list its tests as XML, as its XML reporter does: {answer.Said}");
        }

        string? problem = null;
        var cases = new List<(string Name, string Suite)>();

        try
        {
            using var text = new StreamReader(tests.Files.OpenRead(list), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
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
            problem = JUnitReport.Unread(ex, () => new StreamReader(tests.Files.OpenRead(list), Encoding.UTF8, detectEncodingFromByteOrderMarks: true));
        }

        if (problem is not null)
        {
            throw Unlisted($"could not list its tests: {problem}");
        }

        if (cases.Exists(test => test.Name.Length == 0))
        {
            throw Unlisted($"lists a test case of no name, and no test-case filter chooses it alone. Give it a name");
        }

        var ties = new Ties();
        var spelled = cases.Select(test => test.Name).Distinct(StringComparer.Ordinal).ToList();
        var caseSensitive = words.Gives(CaseSensitive);

        // A filter is a wildcard pattern matched without regard to case: whatever else it would run is tied to it, so the
        // two are never dealt apart and the shard that runs one runs exactly what it was dealt.
        foreach (var pattern in spelled)
        {
            foreach (var other in spelled.Where(other => !string.Equals(other, pattern, StringComparison.Ordinal) && Wildcmp(other, pattern, caseSensitive)))
            {
                ties.Tie(pattern, other);
            }
        }

        var groups = spelled.GroupBy(ties.Of, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);

        var units = cases.GroupBy(test => test.Name, StringComparer.Ordinal)
            .Select(same => (Unit: new TestUnit(same.Key, [.. same.Select(test => new ListedTest(test.Name, Quoted(test.Name)))])
            {
                Together = groups[ties.Of(same.Key)] is { Count: > 1 } tied ? tied[0] : null,
            }, Suites: string.Join(Suites, same.Select(test => test.Suite).Distinct(StringComparer.Ordinal))))
            .ToList();

        return new TestListing([.. units.Select(unit => unit.Unit)], [.. units.Select(unit => $"{Suite}{unit.Suites}")])
        {
            MayBeGone = "a test doctest skips is listed only where --no-skip asks for it",
        };

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"doctest {why}. No test was run.");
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
            unit => unit.Tests[0].Given,
            GivenText.RoomOf(tests.Command),
            names => Reported(tests, next(), string.Join(',', names)),
            name => name.Length + 1);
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

        return [test.Name];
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
    /// Whether <paramref name="name"/> is matched by doctest's filter <paramref name="pattern"/>: <c>*</c> any run of characters,
    /// <c>?</c> one, the rest itself, without regard to case unless asked otherwise (<c>detail::wildcmp</c>), read in two
    /// passes that each move forward only.
    /// </summary>
    /// <param name="name">The test case's name.</param>
    /// <param name="pattern">The filter, as a test case's name is given back to it.</param>
    /// <param name="caseSensitive">Whether <c>--case-sensitive</c> is given.</param>
    private static bool Wildcmp(string name, string pattern, bool caseSensitive)
    {
        var at = 0;
        var wild = 0;
        var star = -1;
        var resume = 0;

        while (at < name.Length)
        {
            if (wild < pattern.Length && Same(pattern[wild], name[at]))
            {
                at++;
                wild++;
            }
            else if (wild < pattern.Length && pattern[wild] == '*')
            {
                star = wild++;
                resume = at;
            }
            else if (star >= 0)
            {
                wild = star + 1;
                at = ++resume;
            }
            else
            {
                return false;
            }
        }

        while (wild < pattern.Length && pattern[wild] == '*')
        {
            wild++;
        }

        return wild == pattern.Length;

        bool Same(char one, char other) => one == '?' || (caseSensitive ? one == other : char.ToLowerInvariant(one) == char.ToLowerInvariant(other));
    }

    /// <summary>Whether <paramref name="argument"/> gives an option only doctest's programs take: by its prefix, or by a name only doctest has.</summary>
    /// <param name="argument">The argument.</param>
    private static bool IsOwn(string argument)
        => argument.StartsWith("--dt-", StringComparison.Ordinal) || argument.StartsWith("-dt-", StringComparison.Ordinal)
            || (argument.StartsWith('-') && Own.Contains(Named(argument.Split('=', 2)[0])));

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

    /// <summary><paramref name="run"/>, of what <paramref name="chosen"/> chooses, with its XML report below its own results directory in place of any output its command names.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="run">The run, made as any is.</param>
    /// <param name="chosen">The names, escaped, joined as the filter takes them.</param>
    private static ShardRun Reported(SplitTests tests, ShardRun run, string chosen)
    {
        var words = Options.Read(run.Command.Arguments);
        var report = Path.Combine(run.Results, ReportName);

        return run with
        {
            Command = run.Command with { Arguments = words.With([$"--{Filter}={chosen}", "--reporters=xml", $"--out={report}"], null, Filter, Reporters, Out) },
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
}
