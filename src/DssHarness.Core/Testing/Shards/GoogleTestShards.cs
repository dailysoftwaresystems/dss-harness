using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A GoogleTest program's tests in shards, each test a unit of its own: listed by its <c>--gtest_list_tests</c>, given by
/// their whole names, and read back from its XML report. It is known by its options, every one of which begins with
/// <c>--gtest_</c> (<see cref="OwnProgram"/>).
/// </summary>
/// <remarks>
/// <para>
/// Read from the source of GoogleTest 1.17.0, and of some of 1.18.0; measured end to end with 1.18.0 on Windows - the
/// listing of a project of tests, the filter each shard is given and the report each wrote, held to the run that was
/// not split - and the rest was not. A listing is of what its filter chooses, its disabled tests among them, whatever
/// shard it is told it is; the report of a run is of those its filter chooses too, a disabled one told apart. Asked for
/// an XML report as it lists, it writes the list as one, which is read in place of what it prints, where its program's
/// own lines may stand too; but it prints its list all the same, and the two must hold the same tests, each as often:
/// where its command starts several programs, each writes over the list of the one before it, and what it printed shows
/// the tests the written list leaves out. One that writes none is read by what it prints, each line of which must be
/// one of a list's. Of one option given twice it takes the last. An option it does not know, and one whose
/// value is not joined to it, has it print its help, run nothing and exit 0.
/// </para>
/// <para>
/// A filter is whole names with <c>:</c> between, and nothing escapes what else it reads: a name that holds <c>:</c>,
/// <c>*</c>, <c>?</c> or <c>-</c>, as a type's own name may, can be given no way. It reads its options from a file too, one
/// a line, but where it is built with Abseil's; so where one command line may not hold every name, it is first asked to
/// list by a file that chooses none, which shows whether it read it. Where it did not, a shard is as many runs as hold its
/// names. Its own split, by <c>GTEST_TOTAL_SHARDS</c> and <c>GTEST_SHARD_INDEX</c>, is never used: nothing would say which
/// tests each shard is to run.
/// </para>
/// </remarks>
public sealed class GoogleTestShards : ITestShardStrategy, IOwnOptions, IReadsItsFilter
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "gtest.xml";

    /// <summary>What every option begins with.</summary>
    private const string Own = "--gtest_";

    private const string List = "--gtest_list_tests";

    /// <summary>The option that chooses its tests.</summary>
    internal const string Filter = "--gtest_filter";

    private const string Output = "--gtest_output";
    private const string FlagFile = "--gtest_flagfile";
    private const string RunsDisabled = "--gtest_also_run_disabled_tests";
    private const string Xml = "xml:";
    private const string ListName = "gtest-list.xml";
    private const string AskedName = "gtest-flags.txt";
    private const string Disabled = "DISABLED_";

    /// <summary>What a filter reads as its own, and nothing escapes; and what ends a line of a file of options.</summary>
    private const string Special = ":*?-\r\n";

    /// <summary>The options that read nothing unless their value is joined to them.</summary>
    internal static readonly IReadOnlySet<string> Joined = RunnerOptions.Set(
        "--gtest_filter --gtest_output --gtest_flagfile --gtest_repeat --gtest_random_seed --gtest_color --gtest_death_test_style "
        + "--gtest_stack_trace_depth --gtest_stream_result_to --gtest_total_shards --gtest_shard_index");

    private static readonly string[] Splits = ["GTEST_TOTAL_SHARDS", "GTEST_SHARD_INDEX"];

    /// <summary>What names its report where no option does, the first before the second.</summary>
    private static readonly string[] Outputs = ["GTEST_OUTPUT", "XML_OUTPUT_FILE"];

    /// <summary>A suite, as a line of what is printed names it.</summary>
    private static readonly Regex SuiteLine = LinearRegex.Compile(@"^(?<suite>\S.*?)\.(  # TypeParam = .*)?\z");

    /// <summary>A test of the suite above it.</summary>
    private static readonly Regex TestLine = LinearRegex.Compile(@"^  (?<test>\S.*?)(  # GetParam\(\) = .*)?\z");

    /// <inheritdoc/>
    public string Runner => "GoogleTest";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.GoogleTest];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    /// <remarks>
    /// Read as an entry's own filter is (<see cref="NamedByFilter"/>): given alone after <c>--gtest_filter=</c>, a name chooses
    /// what GoogleTest's filter of it does, its wildcards among it (<see cref="Choice"/>). Not read where it holds a <c>:</c>
    /// or a <c>-</c>: the names given together are one filter with <c>:</c> between them, in which either parts it otherwise
    /// than it alone.
    /// </remarks>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.AsSpan().IndexOfAny(':', '-') >= 0
            ? NamedChoice.Unread($"'{name}' holds a ':' or a '-', which part the names given together otherwise than it alone, so what it chooses is not read here")
            : NamedByFilter.Of(this, tests, listing, name);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A test of one suite, both named whole: the unit <c>Suite.Test</c>; and of a test a runner makes cases of - typed or
    /// parameterized - every unit its listing prints for it, <c>[prefix/]Suite[/n].Test[/n or name]</c>: the name split at
    /// its first dot, the suite one of the parts before it and the test the first part after it, by <c>/</c>. None where
    /// code makes the suite's name or the test's.
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        if (test is not { Groups: [{ } suite], Name: { } name })
        {
            return [];
        }

        return test.Cases
            ? ListingIndex.Sliced(listing, nameof(GoogleTestShards), CasesOf, (TextSlice.Of(suite), TextSlice.Of(name)))
            : ListingIndex.Named(listing, $"{suite}.{name}");
    }

    /// <summary>
    /// What a listed unit is a case of: a suite and a test for each part of its name before its first dot, by <c>/</c>, as the
    /// suite, with the first part after it as the test - so <c>Typed/0.Holds</c>, <c>Some/ByValue.Holds/0</c> and
    /// <c>Mine/TypedP/0.Shrinks</c> are each found by their own suite's and test's names. Each a slice of the name
    /// (<see cref="ListingIndex.Sliced"/>).
    /// </summary>
    private static IEnumerable<(TextSlice Suite, TextSlice Test)> CasesOf(string name, TextSlices slices)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);

        if (dot < 0)
        {
            yield break;
        }

        var after = name.IndexOf('/', dot + 1);
        var test = slices.Slice(dot + 1, after < 0 ? name.Length : after);

        for (var start = 0; start <= dot;)
        {
            var slash = name.IndexOf('/', start, dot - start);
            var end = slash < 0 ? dot : slash;

            yield return (slices.Slice(start, end), test);

            start = end + 1;
        }
    }

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, this);
    }

    /// <inheritdoc/>
    bool IOwnOptions.IsOwn(string argument) => IsOwnOption(argument);

    /// <inheritdoc/>
    /// <remarks>None: GoogleTest's tests are a program of their own, known by an option only its programs take, whatever it is called.</remarks>
    public bool Reads(string program) => false;

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return ListingProblem(tests)
            ?? OutputOf(tests.Command) switch
            {
                null => Outputs.FirstOrDefault(variable => tests.Variable(variable) is { Length: > 0 }) is { } written
                    ? $"its environment sets {written}, a report that each shard would write over the others': name it in args, as '{Output}={Xml}' and a path under '{{resultsDir}}'"
                    : null,
                { } output when !output.StartsWith(Xml, StringComparison.Ordinal) || output.EndsWith('/') || output.EndsWith('\\')
                    => $"its report is '{output}', and each shard is read by one that is XML, in a file it names: give it as '{Xml}' and a path under '{{resultsDir}}'",
                { } output => ShardReports.Apart(tests, output[Xml.Length..]),
            };
    }

    /// <inheritdoc/>
    /// <remarks>Its report, in args or its environment, is none of a listing's: the listing names its own after it.</remarks>
    public string? ListingProblem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var args = tests.Command.Arguments;

        if (args.FirstOrDefault(Joined.Contains) is { } apart)
        {
            return $"its args give '{apart}' with no '=' after it, with which GoogleTest prints its help and runs no test: join its value to it, as in '{apart}=value'";
        }

        // A list written as XML reads as a report of tests that ran.
        if (args.FirstOrDefault(argument => argument.StartsWith(List, StringComparison.Ordinal)) is { } lists)
        {
            return $"its args give '{lists}', with which GoogleTest lists its tests and runs none";
        }

        if (args.FirstOrDefault(argument => argument.StartsWith("--gtest_total_shards=", StringComparison.Ordinal) || argument.StartsWith("--gtest_shard_index=", StringComparison.Ordinal)) is { } split)
        {
            return $"its args give '{split}', with which GoogleTest splits its tests again in each shard";
        }

        return Splits.FirstOrDefault(variable => tests.Variable(variable) is { Length: > 0 }) is { } set
            ? $"its environment sets {set}, with which GoogleTest splits its tests again in each shard"
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>Each <c>--gtest_output=</c> taken off.</remarks>
    public TestCommand Unreported(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return tests.Command with { Arguments = [.. tests.Command.Arguments.Where(argument => !argument.StartsWith($"{Output}=", StringComparison.Ordinal))] };
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var list = Path.Combine(tests.Results, ListName);
        var listed = await ListedAsync().ConfigureAwait(false);

        if (listed.FirstOrDefault(test => $"{test.Suite}.{test.Name}".AsSpan().IndexOfAny(Special) >= 0) is ({ } suite, { } named))
        {
            throw Unlisted($"lists '{suite}.{named}', and no filter of its chooses a name alone that holds ':', '*', '?', '-' or a line's end. Give it another name");
        }

        // What a file of its own options may ask for is not read: what is disabled may run where there is one.
        var off = !tests.Command.Arguments.Any(argument => argument.StartsWith(RunsDisabled, StringComparison.Ordinal) || argument.StartsWith(FlagFile, StringComparison.Ordinal))
            && tests.Variable("GTEST_ALSO_RUN_DISABLED_TESTS") is null;
        IReadOnlyList<TestUnit> units =
        [
            .. listed.GroupBy(test => $"{test.Suite}.{test.Name}", StringComparer.Ordinal)
                .Select(same => new TestUnit(same.Key, [.. same.Select(test => new ListedTest(same.Key, same.Key) { Off = off && (IsDisabled(test.Suite) || IsDisabled(test.Name)) })])),
        ];

        return units.Sum(unit => (long)GivenText.LengthWithin($"{unit.Name}:")) > GivenText.RoomOf(tests.Command) && await ReadsAFileAsync().ConfigureAwait(false)
            ? new TestListing(units, FlagFile)
            : new TestListing(units);

        // Asked for nothing but a list, whichever of its options it reads.
        async Task<bool> ReadsAFileAsync()
        {
            var file = Path.Combine(tests.Results, AskedName);

            tests.Files.WriteAllTextAtomic(file, $"{Filter}=-*\n");

            return (await AskedAsync($"{FlagFile}={file}").ConfigureAwait(false)).ExitCode == 0
                && tests.Files.FileExists(list)
                && Read(() => new StreamReader(tests.Files.OpenRead(list), Encoding.UTF8), out var problem).Count == 0
                && problem is null;
        }

        async Task<ShardAnswer> AskedAsync(params IReadOnlyList<string> added)
        {
            tests.Files.DeleteFile(list);

            return await tests.Ask(With(tests.Command, [List, $"{Output}={Xml}{list}", .. added]), cancellationToken).ConfigureAwait(false);
        }

        async Task<IReadOnlyList<(string Suite, string Name)>> ListedAsync()
        {
            var answer = await AskedAsync().ConfigureAwait(false);

            if (answer.ExitCode != 0)
            {
                throw Unlisted($"could not list its tests: {answer.Said}");
            }

            string? problem;
            var written = tests.Files.FileExists(list);
            var found = written
                ? Read(() => new StreamReader(tests.Files.OpenRead(list), Encoding.UTF8), out problem)
                : Printed(answer.Output, out problem);

            if (problem is not null)
            {
                throw Unlisted($"could not list its tests: {problem}");
            }

            return written && Unmatched(found, answer.Output) is { } unmatched ? throw Unlisted(unmatched) : found;
        }

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"GoogleTest {why}. No test was run.");
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        if (!listing.About.Contains(FlagFile, StringComparer.Ordinal))
        {
            return GivenText.Runs(
                Runner,
                units,
                unit => unit.Name,
                GivenText.RoomOf(tests.Command),
                names => Reported(tests, next(), $"{Filter}={string.Join(':', names)}"),
                joined: ($"{Filter}=", name => GivenText.LengthWithin($"{name}:")));
        }

        var run = next();

        tests.Files.WriteAllTextAtomic(run.Given, $"{Filter}={string.Join(':', units.Select(unit => unit.Name))}\n");

        return [Reported(tests, run, $"{FlagFile}={run.Given}")];
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test.Fulls;
    }

    private static bool IsOwnOption(string argument) => argument.StartsWith(Own, StringComparison.Ordinal);

    /// <inheritdoc/>
    /// <remarks>
    /// Its <c>--gtest_filter=</c> in its place <c>--gtest_filter=*</c>, which chooses every test whatever its environment's
    /// <c>GTEST_FILTER</c> or <c>TESTBRIDGE_TEST_ONLY</c> says, and its report taken off (<see cref="Unreported"/>); none
    /// where it names a file of its options (<c>--gtest_flagfile</c>), which every program but one built with Abseil's flags
    /// reads - GoogleTest's own flag, where <c>GTEST_USE_OWN_FLAGFILE_FLAG_</c> is set - so what it chooses is not read here.
    /// </remarks>
    TestCommand? IReadsItsFilter.Unfiltered(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return tests.Command.Arguments.Any(argument => argument.StartsWith(FlagFile, StringComparison.Ordinal))
            ? null
            : tests.Command with { Arguments = [.. Unreported(tests).Arguments.Where(argument => !IsFilter(argument)), $"{Filter}=*"] };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The filter GoogleTest reads - its last <c>--gtest_filter=</c>, else <c>GTEST_FILTER</c>, else
    /// <c>TESTBRIDGE_TEST_ONLY</c>, else <c>*</c> - matched as it matches one (<see cref="Choice"/>) against each name of the
    /// listing, a name of one with no wildcard looked up in one table of them. Not read on a Windows leg where the filter holds
    /// what is beyond ASCII: the program reads its command line in the system's code page, and its filter matches bytes.
    /// </remarks>
    Func<SplitTests, IReadOnlySet<string>?> IReadsItsFilter.Chooser(SplitTests program, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var names = listing.Units.Select(unit => unit.Name).ToList();
        var listed = names.ToHashSet(StringComparer.Ordinal);
        var bytes = names.ToDictionary(name => name, Encoding.UTF8.GetBytes, StringComparer.Ordinal);

        return tests =>
        {
            var filter = tests.Command.Arguments.LastOrDefault(IsFilter)?[(Filter.Length + 1)..]
                ?? tests.Variable("GTEST_FILTER")
                ?? tests.Variable("TESTBRIDGE_TEST_ONLY")
                ?? "*";

            if (tests.Platform == PlatformNames.Windows && filter.AsSpan().ContainsAnyExceptInRange((char)0, (char)0x7F))
            {
                return null;
            }

            var choice = new Choice(filter);

            // Where every pattern it may be chosen by is a whole name, only those names are asked.
            return (choice.Positive.Globs.Count == 0 ? choice.Positive.Exact.Where(listed.Contains) : names)
                .Where(name =>
                {
                    Work.Step();
                    return choice.Matches(name, bytes[name]);
                })
                .ToHashSet(StringComparer.Ordinal);
        };
    }

    /// <summary>Whether <paramref name="argument"/> gives the filter, as GoogleTest reads it: joined to its value.</summary>
    private static bool IsFilter(string argument) => argument.StartsWith($"{Filter}=", StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="name"/> matches <paramref name="pattern"/> as GoogleTest matches a wildcard pattern
    /// (<c>PatternMatchesString</c>): byte by byte of their UTF-8, a <c>?</c> any one byte and a <c>*</c> any run of them,
    /// the last <c>*</c> taken one byte further where what follows it fails - in steps of their lengths' product at most.
    /// </summary>
    /// <param name="name">A test's whole name, as UTF-8.</param>
    /// <param name="pattern">The pattern, as UTF-8.</param>
    internal static bool PatternMatches(ReadOnlySpan<byte> name, ReadOnlySpan<byte> pattern)
    {
        var (at, wild, nextWild, nextAt) = (0, 0, 0, 0);

        while (wild < pattern.Length || at < name.Length)
        {
            Work.Step();

            if (wild < pattern.Length)
            {
                switch (pattern[wild])
                {
                    case (byte)'?':
                        if (at < name.Length)
                        {
                            (wild, at) = (wild + 1, at + 1);
                            continue;
                        }

                        break;

                    case (byte)'*':
                        (nextWild, nextAt) = (wild, at + 1);
                        wild++;
                        continue;

                    default:
                        if (at < name.Length && name[at] == pattern[wild])
                        {
                            (wild, at) = (wild + 1, at + 1);
                            continue;
                        }

                        break;
                }
            }

            // A byte failed to match: the last '*' takes one byte more, where there is one.
            if (0 < nextAt && nextAt <= name.Length)
            {
                (wild, at) = (nextWild, nextAt);
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>
    /// A filter as GoogleTest reads one (<c>PositiveAndNegativeUnitTestFilter</c>): apart at its first <c>-</c> into the
    /// patterns a test must match one of and those it must match none of - the rest after further dashes joined back with
    /// them - an empty first part before a <c>-</c> being <c>*</c>; with no <c>-</c>, an empty filter matches only an empty name.
    /// </summary>
    internal sealed class Choice
    {
        /// <summary>Reads <paramref name="filter"/>.</summary>
        /// <param name="filter">The filter's value.</param>
        public Choice(string filter)
        {
            ArgumentNullException.ThrowIfNull(filter);

            var parts = filter.Split('-');

            Positive = new Patterns(parts.Length > 1 && parts[0].Length == 0 ? "*" : parts[0]);
            Negative = parts.Length > 1 ? new Patterns(string.Join('-', parts[1..])) : null;
        }

        /// <summary>The patterns a test must match one of.</summary>
        public Patterns Positive { get; }

        /// <summary>The patterns a test must match none of; none where the filter holds no <c>-</c>.</summary>
        public Patterns? Negative { get; }

        /// <summary>Whether the test of <paramref name="name"/> is chosen.</summary>
        /// <param name="name">A test's whole name.</param>
        /// <param name="bytes">Its UTF-8.</param>
        public bool Matches(string name, byte[] bytes) => Positive.Matches(name, bytes) && Negative?.Matches(name, bytes) != true;
    }

    /// <summary>
    /// Patterns apart at each <c>:</c>, an empty one among them (<c>UnitTestFilter</c>): those with no <c>*</c> or <c>?</c>
    /// match a name equal to them, found in one table; the others as wildcards (<see cref="PatternMatches"/>).
    /// </summary>
    internal sealed class Patterns
    {
        /// <summary>Reads <paramref name="patterns"/>.</summary>
        /// <param name="patterns">The patterns with <c>:</c> between.</param>
        public Patterns(string patterns)
        {
            foreach (var pattern in patterns.Split(':'))
            {
                if (pattern.AsSpan().IndexOfAny('*', '?') >= 0)
                {
                    Globs.Add(Encoding.UTF8.GetBytes(pattern));
                }
                else
                {
                    Exact.Add(pattern);
                }
            }
        }

        /// <summary>The patterns that are whole names.</summary>
        public HashSet<string> Exact { get; } = new(StringComparer.Ordinal);

        /// <summary>The wildcard patterns, as UTF-8.</summary>
        public List<byte[]> Globs { get; } = [];

        /// <summary>Whether a name matches any of them.</summary>
        /// <param name="name">A test's whole name.</param>
        /// <param name="bytes">Its UTF-8.</param>
        public bool Matches(string name, byte[] bytes) => Exact.Contains(name) || Globs.Exists(glob => PatternMatches(bytes, glob));
    }

    /// <summary>Whether a suite or a test of this name is disabled, as GoogleTest's own filter of them reads it.</summary>
    private static bool IsDisabled(string name) => name.StartsWith(Disabled, StringComparison.Ordinal) || name.Contains($"/{Disabled}", StringComparison.Ordinal);

    /// <summary>
    /// <paramref name="command"/> with the options given after the last of its own, so each takes the place of one before
    /// it, and is read by the program that one is: what follows may be another's, or no option.
    /// </summary>
    private static TestCommand With(TestCommand command, IReadOnlyList<string> options)
    {
        var arguments = command.Arguments;
        var after = Enumerable.Range(0, arguments.Count).LastOrDefault(at => IsOwnOption(arguments[at]), arguments.Count - 1) + 1;

        return command with { Arguments = [.. arguments.Take(after), .. options, .. arguments.Skip(after)] };
    }

    /// <summary>What a command's args say of its report; null where they say nothing.</summary>
    private static string? OutputOf(TestCommand command)
        => command.Arguments.LastOrDefault(argument => argument.StartsWith($"{Output}=", StringComparison.Ordinal))?[(Output.Length + 1)..];

    /// <summary><paramref name="run"/> of what <paramref name="chosen"/> chooses, with its XML report where its command writes one, or among its results.</summary>
    private static ShardRun Reported(SplitTests tests, ShardRun run, string chosen)
    {
        var report = OutputOf(run.Command) is { } output ? output[Xml.Length..] : Path.Combine(run.Results, ReportName);

        return run with { Command = With(run.Command, [$"{Output}={Xml}{report}", chosen]), Report = ShardReports.At(tests, report) };
    }

    /// <summary>The tests of a list written as XML, and why it is none; a report of tests that ran is none.</summary>
    private static IReadOnlyList<(string Suite, string Name)> Read(Func<TextReader> open, out string? problem)
    {
        var tests = new List<(string Suite, string Name)>();
        var ran = false;

        try
        {
            using var text = open();
            using var reader = JUnitReport.ReaderOf(text);

            if (JUnitReport.RootOf(reader) is not "testsuites" and var root)
            {
                problem = $"its list's root is '{root}', and not 'testsuites'";
                return [];
            }

            JUnitReport.ElementsOf(reader, () => reader.LocalName == "testsuite", suite =>
            {
                foreach (var test in suite.Elements().Where(test => test.Name.LocalName == "testcase"))
                {
                    ran |= test.Attribute("status") is not null;
                    tests.Add(((string?)suite.Attribute("name") ?? string.Empty, (string?)test.Attribute("name") ?? string.Empty));
                }
            });

            problem = ran ? "it ran its tests where it was asked to list them" : null;
        }
        catch (XmlException ex)
        {
            problem = JUnitReport.Unread(ex, open);
        }

        return tests;
    }

    /// <summary>
    /// Why the list a program wrote as XML is not shown to be every test its command runs: the program prints its list as
    /// it writes it, and the two differ, as where the command starts more than one program, each of which writes over the
    /// list of the one before it and runs tests no shard would be dealt. Null where they hold the same tests, each as
    /// often. What is printed is read as a list wherever it is one: a suite's line and the tests under it.
    /// </summary>
    private static string? Unmatched(IReadOnlyList<(string Suite, string Name)> written, string output)
    {
        var printed = new List<string>();
        string? suite = null;

        foreach (var line in output.Split('\n').Select(line => line.TrimEnd('\r')))
        {
            if (suite is not null && TestLine.Match(line) is { Success: true } test)
            {
                printed.Add($"{suite}.{test.Groups["test"].Value}");
            }
            else
            {
                suite = SuiteLine.Match(line) is { Success: true } named ? named.Groups["suite"].Value : null;
            }
        }

        var listed = written.Select(test => $"{test.Suite}.{test.Name}").ToList();
        var more = Unlike(printed, listed);
        var fewer = Unlike(listed, printed);

        return more.Count == 0 && fewer.Count == 0
            ? null
            : $"printed {ReportText.Counted(printed.Count, "test")} as it listed them and wrote {listed.Count} in its list as XML, "
                + (more.Count > 0 ? $"'{more[0]}' printed more often than written" : $"'{fewer[0]}' written more often than printed")
                + " - as where its command starts more than one program, each writing over the list of the one before it, and "
                + "runs tests no shard would be dealt. Start one test program itself";

        // Each name the first holds more often than the second, in order.
        static List<string> Unlike(List<string> some, List<string> others)
        {
            var left = others.GroupBy(name => name, StringComparer.Ordinal).ToDictionary(same => same.Key, same => same.Count(), StringComparer.Ordinal);
            var unlike = new List<string>();

            foreach (var name in some)
            {
                if (left.GetValueOrDefault(name) > 0)
                {
                    left[name]--;
                }
                else
                {
                    unlike.Add(name);
                }
            }

            return unlike;
        }
    }

    /// <summary>
    /// The tests of a list as it is printed, and why it is none. What its program prints before its first suite is passed
    /// over, but a test; everything from there on must be of the list, for what broke a line up may have lost a test.
    /// </summary>
    private static IReadOnlyList<(string Suite, string Name)> Printed(string output, out string? problem)
    {
        var tests = new List<(string Suite, string Name)>();
        string? suite = null;
        problem = null;

        foreach (var line in output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0))
        {
            if (TestLine.Match(line) is { Success: true } test)
            {
                if (suite is null)
                {
                    problem = $"it printed '{line}' before any suite, and wrote no list as XML";
                    return tests;
                }

                tests.Add((suite, test.Groups["test"].Value));
            }
            else if (SuiteLine.Match(line) is { Success: true } named)
            {
                suite = named.Groups["suite"].Value;
            }
            else if (suite is not null)
            {
                problem = $"it printed '{line}' in its list, and wrote none as XML: have its program print nothing of its own there";
                return tests;
            }
        }

        return tests;
    }
}
