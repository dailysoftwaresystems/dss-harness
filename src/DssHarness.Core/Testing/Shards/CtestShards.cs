using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// ctest's tests in shards, each test a unit of its own: listed by ctest's description of them, given by their names in a
/// file, and read back from its JUnit report.
/// </summary>
/// <remarks>
/// <para>
/// Measured with ctest 4.3.2 and 3.29.2. <c>--tests-from-file</c> takes each name as it is, a line each - one that begins
/// with a blank or a <c>#</c> among them - keeps only those the command's own <c>-R</c>, <c>-E</c>, <c>-L</c> and
/// <c>-I</c> choose too, in its arguments and in a preset, the union of them where it asks for that, and passes over a name
/// it does not know. A file it cannot read it exits 8 over, and a relative one it reads against its build directory.
/// CMake's manual says 3.29 is the first that takes it, and 3.29.2 passes over an option it does not know, so a ctest is
/// asked which it is before it is given a file. One older, and a name no line of a file holds, is given by <c>-R</c> with
/// every name escaped, after any other <c>-R</c>: of several, ctest keeps the last, and what is given was chosen by the one
/// before it. <c>-I</c> is read after it, of the tests it leaves, and so is refused beside it.
/// <c>--rerun-failed</c> passes over the file altogether. Of several <c>--no-tests</c> it keeps the last too; where that
/// is <c>ignore</c> and every test it is given is disabled, it exits 0, says nothing of them, and reports each.
/// </para>
/// <para>
/// What ctest holds to only within one process keeps its tests in one shard: a fixture's, which it would set up again in
/// each; a test and what it depends on; the tests of one resource lock; and those that take a share of the machine's
/// resources. A fixture's are told by its own properties, though both list them among the dependencies too: an older
/// ctest was not measured. <c>RUN_SERIAL</c> is honoured across the shards. Shards run at once in one build directory each report
/// rightly, and write over each other's <c>CTestCostData.txt</c>, so what a test takes is read from the reports alone.
/// </para>
/// </remarks>
public sealed class CtestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "ctest-junit.xml";

    private const string FileOption = "--tests-from-file";
    private const string ReportOption = "--output-junit";
    private const string RerunFailed = "--rerun-failed";
    private const string OfNoTests = "--no-tests=ignore";

    /// <summary>The first ctest that reads the names of the tests it runs from a file.</summary>
    private static readonly Version ReadsAFile = new(3, 29);

    private static readonly Regex VersionLine = LinearRegex.Compile(@"^ctest3? version (?<version>\d+\.\d+(\.\d+)?)");

    /// <summary>What a pattern of ctest's reads as anything but itself.</summary>
    private const string Special = @"^$.[]-*+?|()\";

    /// <inheritdoc/>
    public string Runner => Ctest.Program;

    /// <inheritdoc/>
    public string Reports => "*.xml";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return Ctest.Is(tests.Invocation.Runner);
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var args = tests.Command.Arguments;

        if (Ctest.RerunsFailed(tests.Command.Program, args))
        {
            return $"its args give '{RerunFailed}', with which ctest passes over the tests it is given and runs those that failed last";
        }

        if (Ctest.Values(args, [FileOption]).Values.Count > 0)
        {
            return $"its args give '{FileOption}', which is how each shard is given its tests, and ctest takes it once";
        }

        return Ctest.Values(args, [ReportOption]).Values.Select(report => ShardReports.Apart(tests, report)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing?> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var version = await VersionAsync(tests, cancellationToken).ConfigureAwait(false);
        var answer = await tests.Ask(tests.Command with { Arguments = [.. tests.Command.Arguments, CtestEntries.ShowOnly] }, cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0)
        {
            throw Unlisted(answer.Said);
        }

        var read = string.IsNullOrWhiteSpace(answer.Output) ? CtestRead.Refused("it wrote nothing") : CtestEntries.Read(answer.Output);

        return read.Tests is { } listed ? new TestListing(UnitsOf(listed), version.ToString()) : throw Unlisted(read.Why!);

        static HarnessException Unlisted(string why)
            => new(HarnessExit.CommandFailed, $"ctest could not list the tests to split into shards: {why}. No test was run.");
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        var version = Version.Parse(listing.About[0]);

        // A line holds no end of a line: a name with one is given as every name is to a ctest that reads no file.
        if (version >= ReadsAFile && !units.Any(unit => unit.Name.AsSpan().IndexOfAny('\r', '\n') >= 0))
        {
            var run = next();

            tests.Files.WriteAllTextAtomic(run.Given, string.Concat(units.Select(unit => unit.Name + "\n")));

            return [Reported(run.With(FileOption, run.Given))];
        }

        // Why they are given by a pattern, and what would have them given in a file.
        var (why, instead) = version < ReadsAFile
            ? ($"ctest {version} reads no file of the tests it is given", $"Use ctest {ReadsAFile} or later, which does.")
            : ("ctest reads no name of several lines from a file of the tests it is given", "Give it a name of one line.");

        if (Widens(tests) is { } widens)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{why}, and {widens}, beside which a pattern of them may choose others. Nothing of them was run. {instead}");
        }

        const string begins = "^(", ends = ")$";

        var runs = GivenText.Divide(
            units.GroupBy(unit => (Together: unit.Together is not null, Name: unit.Together ?? unit.Name)).Select(group => group.Select(unit => Escaped(unit.Name)).ToList()),
            group => group.Sum(name => name.Length + 1),
            begins.Length + ends.Length,
            out var tooLong);

        if (runs is null)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{why}, and "
                + (tooLong!.Count == 1 ? "the name of one of them is" : $"the names of {tooLong.Count} of them, which must run in one ctest, are")
                + $" longer than one command line holds. Nothing of them was run. {instead}");
        }

        return [.. runs.Select(run => Reported(next().With(Ctest.FilterArg, begins + string.Join('|', run.SelectMany(group => group)) + ends)))];
    }

    /// <inheritdoc/>
    public ShardRun Split(SplitTests tests, int shard, int shards, ShardRun run)
        => throw new NotSupportedException("ctest lists its tests, and is given the ones each shard was dealt.");

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return [test.Full];
    }

    /// <summary>
    /// <paramref name="run"/>, reporting each test into its own results directory where its command does not already, and
    /// failing over no tests never: ctest counts a disabled one as none, so a shard that holds nothing else would fail
    /// where the whole run passes. Its report still names each, and what it was given and did not report is red.
    /// </summary>
    private static ShardRun Reported(ShardRun run)
        => (Ctest.Values(run.Command.Arguments, [ReportOption]).Values.Count > 0 ? run : run.With(ReportOption, Path.Combine(run.Results, ReportName)))
            .With(OfNoTests);

    /// <summary>
    /// What in the leg's command may have ctest choose other tests than a pattern after it does, as no file does; null
    /// where nothing would.
    /// </summary>
    private static string? Widens(SplitTests tests)
    {
        var (program, args) = (tests.Command.Program, tests.Command.Arguments);

        if (Ctest.Unites(program, args))
        {
            return $"its args give '{args.First(argument => Ctest.Unites(program, [argument]))}'";
        }

        if (Ctest.ChoosesByIndex(program, args))
        {
            return $"its args give '{args.First(argument => Ctest.ChoosesByIndex(program, [argument, string.Empty]))}'";
        }

        if (Ctest.PresetIn(program, args) is not { } preset)
        {
            return null;
        }

        return CtestPresets.FiltersOf(tests.Files, tests.Start, preset) switch
        {
            (_, { } unread) => $"its test preset '{preset}' cannot be read to say what it chooses, for {unread}",
            ({ } filters, _) when filters.Contains(CtestPresets.Union) => $"its test preset '{preset}' takes the union of what its filters choose",
            ({ } filters, _) when filters.Contains(Ctest.ByNamePresetFilter) => $"its test preset '{preset}' chooses tests by name itself",
            ({ } filters, _) when filters.Contains(Ctest.ByIndexPresetFilter) => $"its test preset '{preset}' chooses tests by their numbers",
            _ => null,
        };
    }

    /// <summary>Which ctest the leg's tests run on.</summary>
    private static async Task<Version> VersionAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        var answer = await tests.Ask(tests.Command with { Arguments = ["--version"] }, cancellationToken).ConfigureAwait(false);

        return VersionLine.Match(answer.Output) is { Success: true } found && Version.TryParse(found.Groups["version"].Value, out var version)
            ? version
            : throw new HarnessException(
                HarnessExit.CommandFailed,
                $"ctest did not say which version it is - {answer.Said} - so nothing says how it is given the tests of a shard. No test was run.");
    }

    /// <summary><paramref name="name"/> as a pattern that matches it alone.</summary>
    private static string Escaped(string name)
    {
        var escaped = new StringBuilder(name.Length);

        foreach (var character in name)
        {
            if (Special.Contains(character, StringComparison.Ordinal))
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }

    /// <summary>
    /// A unit for each name ctest lists, those it must run in one process told so: tests tied one to the next, by anything
    /// that ties two, are one group to its end, and a group one of whose tests must run serially does so whole.
    /// </summary>
    private static IReadOnlyList<TestUnit> UnitsOf(IReadOnlyList<CtestTest> tests)
    {
        var named = new Dictionary<string, List<CtestTest>>(StringComparer.Ordinal);
        var names = new List<string>();

        foreach (var test in tests)
        {
            if (!named.TryGetValue(test.Name, out var alike))
            {
                named[test.Name] = alike = [];
                names.Add(test.Name);
            }

            alike.Add(test);
        }

        // A fixture nothing chosen sets up or cleans up ties no two tests: there is nothing for each shard to do again.
        var fixtures = tests
            .SelectMany(test => Shown(test, "FIXTURES_SETUP").Concat(Shown(test, "FIXTURES_CLEANUP")))
            .ToHashSet(StringComparer.Ordinal);

        var ties = new Ties();
        var tiedBy = new Dictionary<(string What, string Named), string>();

        foreach (var test in tests)
        {
            foreach (var dependency in Shown(test, "DEPENDS").Where(named.ContainsKey))
            {
                ties.Tie(test.Name, dependency);
            }

            var by = Shown(test, "RESOURCE_LOCK").Select(resource => (What: "lock", Named: resource))
                .Concat(new[] { "FIXTURES_SETUP", "FIXTURES_REQUIRED", "FIXTURES_CLEANUP" }
                    .SelectMany(property => Shown(test, property))
                    .Where(fixtures.Contains)
                    .Select(fixture => (What: "fixture", Named: fixture)))
                .Concat(test.Property("RESOURCE_GROUPS") is null ? [] : [(What: "groups", Named: string.Empty)]);

            foreach (var tie in by)
            {
                if (!tiedBy.TryAdd(tie, test.Name))
                {
                    ties.Tie(test.Name, tiedBy[tie]);
                }
            }
        }

        var groups = names.GroupBy(ties.Of, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var alone = groups
            .Where(group => group.Value.Any(name => named[name].Any(test => Shown(test, "RUN_SERIAL") is ["true"])))
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        return
        [
            .. names.Select(name => new TestUnit(name, [.. named[name].Select(test => new ListedTest(test.Name, test.Name) { Off = Shown(test, "DISABLED") is ["true"] })])
            {
                Together = groups[ties.Of(name)] is { Count: > 1 } group ? group[0] : null,
                Alone = alone.Contains(ties.Of(name)),
            }),
        ];

        static IReadOnlyList<string> Shown(CtestTest test, string property) => test.Property(property)?.Value.Shown ?? [];
    }

    /// <summary>Which tests are tied to one another, however many stand between two of them.</summary>
    private sealed class Ties
    {
        private readonly Dictionary<string, string> _above = new(StringComparer.Ordinal);

        /// <summary>What every test tied to <paramref name="name"/> is said by, and none other.</summary>
        public string Of(string name)
        {
            var top = name;

            while (_above.TryGetValue(top, out var above))
            {
                top = above;
            }

            // Each on the way is held straight under it, so asking again is one step, however long the ties ran.
            while (_above.TryGetValue(name, out var above) && above != top)
            {
                _above[name] = top;
                name = above;
            }

            return top;
        }

        /// <summary>Ties <paramref name="one"/> and everything tied to it to <paramref name="other"/>.</summary>
        public void Tie(string one, string other)
        {
            var (first, second) = (Of(one), Of(other));

            if (!string.Equals(first, second, StringComparison.Ordinal))
            {
                _above[first] = second;
            }
        }
    }
}
