using System.Text;
using System.Xml;
using DssHarness.Core.Mutations;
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
/// whole-name wildcards, <c>*</c> and <c>?</c>, matched without regard to case unless <c>--case-sensitive</c> is given, so
/// every test a name's filter would run besides it - its case-alike, what its wildcards match - is tied with it in one shard.
/// They are matched as doctest matches them, byte by byte of a name's UTF-8 with only its ASCII letters' case folded, a
/// <c>?</c> one byte: a name without a wildcard is tied to the names it equals so read, found by one table of them, and one
/// with a wildcard is matched only against the names that begin as it does and are of a length it can match, never
/// against every other.
/// Of several <c>--test-case=</c> the last alone is read, so the shard's is the only one on its command line; the suite, file
/// and exclusion filters stay, for the listing was made with them. A comma and a backslash in a name are escaped to the filter.
/// A name written across two lines is listed, and reported, in an attribute, which every XML reader gives back with one blank
/// in place of the break: its unit is named so, and a filter of that name chooses nothing, so a shard dealt it reports none of
/// it and is red - never a pass that ran less. Name such a test on one line.
/// </para>
/// <para>
/// The read-back is doctest's XML report (<c>--reporters=xml --out=</c>), not its JUnit reporter, which writes one case a
/// subcase leaf where the listing has the test once. The report names every test case of the program, those not chosen as
/// <c>skipped="true"</c> with no results: those are read as loaded, not run. Each shard is given <c>--duration=true</c>, with
/// which the report says what each case that ran took, as its source writes it (not measured). doctest has one output, so a
/// shard's console holds only what its tests print. A run that chooses nothing ends as one that passed.
/// </para>
/// </remarks>
public sealed class DoctestShards : ITestShardStrategy, IOwnOptions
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
    /// option that takes a value, and as no other runner's command names one.
    /// </summary>
    private static readonly IReadOnlySet<string> OwnFilters = RunnerOptions.Set(
        "test-case test-case-exclude source-file source-file-exclude test-suite test-suite-exclude subcase subcase-exclude "
        + "subcase-filter-levels strip-file-prefixes");

    /// <summary>
    /// The flags, by their long names, that only a doctest program takes. Its short ones (<c>-ns</c>, <c>-ltc</c>) and the
    /// names another runner takes too (<c>no-colors</c>, <c>order-by</c>, <c>rand-seed</c>, <c>list-reporters</c>) tell
    /// nothing.
    /// </summary>
    private static readonly IReadOnlySet<string> OwnFlags = RunnerOptions.Set(
        "list-test-cases list-test-suites no-skip no-intro no-version no-breaks gnu-file-line no-path-filenames no-line-numbers");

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
        ["quiet"] = "with which it writes nothing, the report each shard is read by among it",
    };

    private const string Range = "with which it runs a range of its tests by their numbers, which are each shard's own";
    private const string Inside = "with which it chooses inside a test, and a shard is given whole tests";

    /// <inheritdoc/>
    public string Runner => "doctest";

    /// <inheritdoc/>
    /// <remarks>doctest has one output, which a shard's report takes: its console holds only what its tests print.</remarks>
    public bool PrintsItsSummary => false;

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, this);
    }

    /// <inheritdoc/>
    bool IOwnOptions.IsOwn(string argument) => IsOwnOption(argument);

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

        // A filter is a wildcard pattern matched without regard to case: whatever else it would run is tied to it, so the
        // two are never dealt apart and the shard that runs one runs exactly what it was dealt.
        foreach (var (pattern, other) in Chosen(spelled, words.Gives(CaseSensitive)))
        {
            ties.Tie(pattern, other);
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
            name => GivenText.LengthWithin($"{name},"));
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
    /// angle brackets. Where the graph names a suite, only a unit of that suite answers; where it names none (the test is in
    /// none, or code makes the suite's name), a unit of any suite does. A name code makes answers none.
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

        var suite = groups is { Count: > 0 } ? groups[^1] : null;

        return listing.Units.Where((unit, at) => Holds(unit.Name)
            && (suite is null || (listing.About.ElementAtOrDefault(at) is { } about && about.StartsWith(Suite, StringComparison.Ordinal)
                && about[Suite.Length..].Split(Suites).Contains(suite, StringComparer.Ordinal))));

        bool Holds(string listed) => listed == name || (cases && listed.Length > name.Length && listed.StartsWith(name, StringComparison.Ordinal) && listed[name.Length] == '<');
    }

    /// <summary>
    /// Each pair of <paramref name="names"/> one of which, given to doctest's filter as a unit is given, would run the other
    /// too: those read alike, and each that a name holding a wildcard matches (<see cref="Wildcmp"/>). A name is read as doctest
    /// reads a name and a filter, by the bytes of its UTF-8 with the case of each ASCII letter folded unless
    /// <paramref name="caseSensitive"/> (<c>tolower</c> in the C locale, <c>detail::wildcmp</c>). Names read alike are found by
    /// one table of them; a name with a wildcard is matched against the names in order of their length and then their bytes
    /// that begin as it does before its first wildcard and are of a length it can match - its own where it holds no
    /// <c>*</c>, any as long as what it holds besides its stars where it does - each such run found by a search of that order:
    /// never every name against every other.
    /// </summary>
    /// <param name="names">The listed names, each once.</param>
    /// <param name="caseSensitive">Whether <c>--case-sensitive</c> is given.</param>
    internal static IEnumerable<(string Pattern, string Other)> Chosen(IReadOnlyList<string> names, bool caseSensitive)
    {
        ArgumentNullException.ThrowIfNull(names);

        var named = names.ToLookup(name => Read(name, caseSensitive), StringComparer.Ordinal);

        foreach (var alike in named)
        {
            foreach (var other in alike.Skip(1))
            {
                yield return (alike.First(), other);
            }
        }

        var keys = named.Select(alike => alike.Key).OrderBy(key => key.Length).ThenBy(key => key, StringComparer.Ordinal).ToArray();
        var blocks = new SortedDictionary<int, (int Start, int End)>();

        for (var at = 0; at < keys.Length; at++)
        {
            blocks[keys[at].Length] = blocks.TryGetValue(keys[at].Length, out var block) ? (block.Start, at + 1) : (at, at + 1);
        }

        foreach (var pattern in keys.Where(key => key.AsSpan().IndexOfAny('*', '?') >= 0))
        {
            var prefix = pattern[..pattern.AsSpan().IndexOfAny('*', '?')];
            var stars = pattern.AsSpan().Count('*');
            var least = pattern.Length - stars;

            foreach (var (length, block) in blocks)
            {
                if (stars == 0 ? length != pattern.Length : length < least)
                {
                    continue;
                }

                for (var at = Lower(keys, block.Start, block.End, prefix); at < block.End && keys[at].StartsWith(prefix, StringComparison.Ordinal); at++)
                {
                    Work.Step();

                    if (!ReferenceEquals(keys[at], pattern) && Wildcmp(keys[at], pattern))
                    {
                        yield return (named[pattern].First(), named[keys[at]].First());
                    }
                }
            }
        }

        // The first of the keys from start to end, in their order, that is not before the prefix.
        static int Lower(string[] keys, int start, int end, string prefix)
        {
            while (start < end)
            {
                var middle = start + ((end - start) / 2);

                if (string.CompareOrdinal(keys[middle], prefix) < 0)
                {
                    start = middle + 1;
                }
                else
                {
                    end = middle;
                }
            }

            return start;
        }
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
    /// Whether <paramref name="name"/> is matched by doctest's filter <paramref name="pattern"/>, both read as doctest reads them
    /// (<see cref="Read"/>): <c>*</c> any run of bytes, <c>?</c> one, the rest itself (<c>detail::wildcmp</c>), read in two passes
    /// that each move forward only.
    /// </summary>
    /// <param name="name">The test case's name, read.</param>
    /// <param name="pattern">The filter, read.</param>
    private static bool Wildcmp(string name, string pattern)
    {
        var at = 0;
        var wild = 0;
        var star = -1;
        var resume = 0;

        while (at < name.Length)
        {
            if (wild < pattern.Length && (pattern[wild] == '?' || pattern[wild] == name[at]))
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
    }

    /// <summary>
    /// Whether <paramref name="argument"/> gives an option only doctest's programs take: any with its <c>dt-</c> prefix, a filter
    /// of its own with its <c>=</c>, or a flag of its own by its long name.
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
            || (equals > 0 ? OwnFilters.Contains(Named(option)) : OwnFlags.Contains(spelled));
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
            Command = run.Command with { Arguments = words.With([$"--{Filter}={chosen}", Timed, "--reporters=xml", $"--out={report}"], null, Filter, Reporters, Out) },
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
