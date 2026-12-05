using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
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
/// <para>
/// A listing to deal the tests starts ctest alone - its version, and <c>--show-only=json-v1</c> - and nothing of an entry's.
/// Only one for the affected-tests selection (<see cref="SplitTests.ForSelection"/>) lists what each entry's program holds:
/// once for each program, where the entry's strategy reads the entry's own filter here (<see cref="IReadsItsFilter"/>) -
/// so the listings are as many as the programs <c>gtest_discover_tests</c>, <c>doctest_discover_tests</c> and
/// <c>catch_discover_tests</c> start, not as their entries, the report each entry is given to write taken off as its filter
/// is - and by the entry's own command where it does not, or the filter is one it does not read. Where an entry's report is
/// written refuses none: no listing writes it.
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

    /// <summary>How the listing's <c>About</c> keeps an entry whose program no strategy can say the tests of.</summary>
    internal const string Unknown = "unknown=";

    /// <inheritdoc/>
    public string Runner => Ctest.Program;

    /// <inheritdoc/>
    /// <remarks>Its entries run programs, of any framework or none: a program the changes reach may be any entry's.</remarks>
    public bool RunsPrograms => true;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("ctest reads a name as a regular expression of its own, matched anywhere in a test's name, which is not read here");

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return Ctest.Is(tests.Invocation.Runner);
    }

    /// <inheritdoc/>
    /// <remarks>ctest, by any of its names.</remarks>
    public bool Reads(string program) => Ctest.Is(program);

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
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var version = await VersionAsync(tests, cancellationToken).ConfigureAwait(false);
        var answer = await tests.Ask(tests.Command with { Arguments = [.. tests.Command.Arguments, CtestEntries.ShowOnly] }, cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0)
        {
            throw Unlisted(answer.Said);
        }

        var read = string.IsNullOrWhiteSpace(answer.Output) ? CtestRead.Refused("it wrote nothing") : CtestEntries.Read(answer.Output);

        if (read.Tests is not { } listed)
        {
            throw Unlisted(read.Why!);
        }

        // What each entry's program holds only the selection reads, so only a listing for it asks: dealing the tests starts nothing of theirs.
        var (programs, unknown) = tests.ForSelection
            ? await ProgramsAsync(tests, listed, cancellationToken).ConfigureAwait(false)
            : (new Dictionary<string, IReadOnlyList<ProgramListing>>(StringComparer.Ordinal), Array.Empty<string>());

        return new TestListing(UnitsOf(listed), [version.ToString(), .. unknown.Select(name => $"{Unknown}{name}")]) { Programs = programs };

        static HarnessException Unlisted(string why)
            => new(HarnessExit.CommandFailed, $"ctest could not list the tests to split into shards: {why}. No test was run.");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A ctest entry runs a program, and which tests that holds is the program's own strategy's to say, by its own printed
    /// name (<see cref="TestListing.Programs"/>): an entry holds a test where that strategy's <c>Holding</c> answers any unit
    /// of what it listed of the entry's command. Where any entry's program is known to no strategy - a command that names no
    /// framework's own option, a script, an entry of an environment of its own - that entry may hold any test, so none is
    /// answered for any: a doubt, and the leg runs whole; which entries those are the listing keeps. So is every entry of a
    /// listing not made for the selection, which lists no program (<see cref="SplitTests.ForSelection"/>). The entries are
    /// indexed once for the listing (<see cref="Entries"/>): the programs' listings of one strategy and one place are asked
    /// as one, so a test asks each strategy once, and the entries that hold what it answers are found by one lookup a unit:
    /// an entry whose own filter was read holds the test where a unit it chooses does (<see cref="ProgramListing.Chosen"/>).
    /// The work for a test is the strategies and what holds it, never the entries nor the programs.
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        var entries = ListingIndex.Own(listing, nameof(CtestShards), Entries.Of);

        if (!entries.Known)
        {
            return [];
        }

        var holding = new HashSet<TestUnit>(ReferenceEqualityComparer.Instance);

        foreach (var group in entries.Groups)
        {
            Work.Step();

            var reached = new HashSet<Program>(ReferenceEqualityComparer.Instance);

            foreach (var unit in group.Strategy.Holding(group.Listing, test))
            {
                Work.Step();

                var program = entries.Owner[unit];

                if (reached.Add(program))
                {
                    holding.UnionWith(program.Whole);
                }

                if (program.Choosing.TryGetValue(unit.Name, out var choosing))
                {
                    holding.UnionWith(choosing);
                }
            }
        }

        return [.. holding.OrderBy(unit => entries.Place[unit])];
    }

    /// <summary>
    /// A listing's entries by the programs they start (<see cref="TestListing.Programs"/>), made once for it in steps linear
    /// in the entries and the names they choose: whether every entry's program is known, each listing of a program once, and
    /// of each the entries that choose each of its names and those that hold whatever it holds.
    /// </summary>
    private sealed class Entries
    {
        private Entries(TestListing listing)
        {
            var programs = new Dictionary<TestListing, Program>(ReferenceEqualityComparer.Instance);
            var place = new Dictionary<TestUnit, int>(ReferenceEqualityComparer.Instance);

            for (var at = 0; at < listing.Units.Count && Known; at++)
            {
                Work.Step();

                var entry = listing.Units[at];

                place.TryAdd(entry, at);

                if (!listing.Programs.TryGetValue(entry.Name, out var started))
                {
                    Known = false;
                    break;
                }

                foreach (var program in started)
                {
                    if (!programs.TryGetValue(program.Listing, out var known))
                    {
                        programs[program.Listing] = known = new Program(program.Strategy, program.Listing);
                    }

                    if (program.Chosen is not { } chosen)
                    {
                        known.Whole.Add(entry);
                        continue;
                    }

                    foreach (var name in chosen)
                    {
                        Work.Step();

                        if (!known.Choosing.TryGetValue(name, out var choosing))
                        {
                            known.Choosing[name] = choosing = [];
                        }

                        choosing.Add(entry);
                    }
                }
            }

            var owner = new Dictionary<TestUnit, Program>(ReferenceEqualityComparer.Instance);

            foreach (var program in programs.Values)
            {
                foreach (var unit in program.Listing.Units)
                {
                    Work.Step();
                    owner[unit] = program;
                }
            }

            // The listings of one strategy that start in one place are asked as one, their units together - and their words
            // of each unit, where each listing says it has one a unit (TestListing.AboutEachUnit) - so a test asks each
            // strategy once, however many programs.
            Groups =
            [
                .. programs.Values
                    .GroupBy(program => (program.Strategy, program.Listing.StartsIn, program.Listing.AboutEachUnit))
                    .Select(same => new Group(
                        same.Key.Strategy,
                        new TestListing([.. same.SelectMany(program => program.Listing.Units)], same.Key.AboutEachUnit ? [.. same.SelectMany(program => program.Listing.About)] : [])
                        {
                            StartsIn = same.Key.StartsIn,
                            AboutEachUnit = same.Key.AboutEachUnit,
                        })),
            ];
            Owner = owner;
            Place = place;
        }

        /// <summary>Whether every entry's program is known.</summary>
        public bool Known { get; } = true;

        /// <summary>The listings of the programs the entries start, those of one strategy and one place as one.</summary>
        public IReadOnlyList<Group> Groups { get; } = [];

        /// <summary>The program each unit of those listings is of.</summary>
        public IReadOnlyDictionary<TestUnit, Program> Owner { get; } = new Dictionary<TestUnit, Program>();

        /// <summary>Each entry's place in the listing, the first where it is listed twice.</summary>
        public IReadOnlyDictionary<TestUnit, int> Place { get; }

        /// <summary>Indexes <paramref name="listing"/>.</summary>
        /// <param name="listing">A listing of ctest's.</param>
        public static Entries Of(TestListing listing) => new(listing);
    }

    /// <summary>The listings of one strategy's programs that start in one place, as one listing.</summary>
    /// <param name="Strategy">The strategy that listed them.</param>
    /// <param name="Listing">Their units together.</param>
    private sealed record Group(ITestShardStrategy Strategy, TestListing Listing);

    /// <summary>One program's listing, as several entries may start it, with the entries that start it.</summary>
    /// <param name="Strategy">The strategy that listed it.</param>
    /// <param name="Listing">What it listed.</param>
    private sealed record Program(ITestShardStrategy Strategy, TestListing Listing)
    {
        /// <summary>The entries that hold whatever it holds: their own filter is not read here.</summary>
        public List<TestUnit> Whole { get; } = [];

        /// <summary>The entries that choose each of its names by their own filter.</summary>
        public Dictionary<string, List<TestUnit>> Choosing { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// What the program of each entry is, as the one strategy whose <see cref="ITestShardStrategy.Matches"/> holds for the
    /// entry's own command listed it - asked once for each program, its filter and its reports taken off, where the strategy
    /// reads that filter here, else once for each command, its reports taken off (<see cref="ITestShardStrategy.Unreported"/>),
    /// by that strategy's own listing, which runs no test - and the names of the entries no strategy can say that of: one
    /// whose command no strategy, or more than one, knows; one whose listing it would refuse
    /// (<see cref="ITestShardStrategy.ListingProblem"/>) - its program where its filter is read here, else as it stands - but
    /// never for where a report is written, which no listing writes; one that sets its own environment or names no directory
    /// it starts in, which the listing could not start as ctest does; and one whose listing failed, however it did.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="listed">The entries ctest listed.</param>
    /// <param name="cancellationToken">Stops the listings.</param>
    private static async Task<(IReadOnlyDictionary<string, IReadOnlyList<ProgramListing>> Programs, IReadOnlyList<string> Unknown)> ProgramsAsync(
        SplitTests tests,
        IReadOnlyList<CtestTest> listed,
        CancellationToken cancellationToken)
    {
        var asked = new Dictionary<string, Listed?>(StringComparer.Ordinal);
        var programs = new Dictionary<string, List<ProgramListing>>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var unknownNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in listed)
        {
            var program = await ProgramOfAsync(tests, entry, asked, cancellationToken).ConfigureAwait(false);

            if (program is null)
            {
                if (unknownNames.Add(entry.Name))
                {
                    unknown.Add(entry.Name);
                }

                continue;
            }

            if (!programs.TryGetValue(entry.Name, out var held))
            {
                programs[entry.Name] = held = [];
            }

            held.Add(program);
        }

        // A name one of whose entries is unknown is unknown whole: any of them may be the one that holds a test.
        return (
            programs.Where(name => !unknownNames.Contains(name.Key)).ToDictionary(name => name.Key, name => (IReadOnlyList<ProgramListing>)name.Value, StringComparer.Ordinal),
            unknown);
    }

    /// <summary>What one command listed, and how the entries that start its program choose of it; none where they are not read here.</summary>
    /// <param name="Listing">What it listed.</param>
    /// <param name="Chooser">What each entry chooses of it (<see cref="IReadsItsFilter.Chooser"/>).</param>
    private sealed record Listed(TestListing Listing, Func<SplitTests, IReadOnlySet<string>?>? Chooser);

    /// <summary>The entry's program as its one strategy listed it; null where no strategy can say (<see cref="ProgramsAsync"/>).</summary>
    private static async Task<ProgramListing?> ProgramOfAsync(SplitTests tests, CtestTest entry, Dictionary<string, Listed?> asked, CancellationToken cancellationToken)
    {
        if (entry.Command is not { Count: > 0 } whole
            || entry.Property("ENVIRONMENT") is not null
            || entry.Property("ENVIRONMENT_MODIFICATION") is not null
            || entry.Property("WORKING_DIRECTORY")?.Value.Shown is not [var start])
        {
            return null;
        }

        var own = Starting(tests, new TestCommand(whole[0], [.. whole.Skip(1)], tests.Command.Environment, start));
        var serving = TestShardStrategies.Serving([.. TestShardStrategies.All.Where(strategy => strategy is not CtestShards)], own);

        if (serving is not [var strategy])
        {
            return null;
        }

        // The program the entry starts, choosing every test and writing no report of its own, listed once for every entry
        // that starts it, and the entry's own filter read of that listing - what would refuse the program's listing refuses
        // the entry; else, where the filter is one not read here, the entry's own command, its reports taken off. Where an
        // entry has its reports written is no listing's: a shard's refusal of that refuses no entry.
        if (strategy is IReadsItsFilter reads && reads.Unfiltered(own) is { } unfiltered)
        {
            var program = Starting(own, unfiltered);

            if (strategy.ListingProblem(program) is not null
                || await ListedAsync(program, strategy, reads, asked, cancellationToken).ConfigureAwait(false) is not { Chooser: { } chooser } listed)
            {
                return null;
            }

            if (chooser(own) is { } chosen)
            {
                return new ProgramListing(strategy, listed.Listing) { Chosen = chosen };
            }
        }

        var itself = Starting(own, strategy.Unreported(own));

        return strategy.ListingProblem(itself) is null && await ListedAsync(itself, strategy, null, asked, cancellationToken).ConfigureAwait(false) is { } listedItself
            ? new ProgramListing(strategy, listedItself.Listing)
            : null;
    }

    /// <summary>
    /// The leg's tests as <paramref name="command"/> runs them, from where it starts - its test applications too, as where no
    /// build says otherwise a leg's are (<see cref="SplitTests.ApplicationsStart"/>): ctest starts the entry's program there.
    /// </summary>
    /// <param name="tests">The leg's tests, or an entry's.</param>
    /// <param name="command">The command, with the directory it starts in.</param>
    private static SplitTests Starting(SplitTests tests, TestCommand command)
        => tests with
        {
            Invocation = tests.Invocation with
            {
                Runner = command.Program,
                Args = command.Arguments,
                FilterArg = null,
                ExcludeArg = null,
                LabelArg = null,
                WorkingDirectory = command.WorkingDirectory,
                Shard = null,
            },
            Command = command,
            Start = command.WorkingDirectory!,
            ApplicationsStart = command.WorkingDirectory,
        };

    /// <summary>
    /// What <paramref name="strategy"/> lists of <paramref name="own"/>'s command, asked once for each command and the
    /// directory it starts in, with how the entries that start it choose of it where <paramref name="reads"/> says;
    /// null where the listing failed, however it did.
    /// </summary>
    private static async Task<Listed?> ListedAsync(SplitTests own, ITestShardStrategy strategy, IReadsItsFilter? reads, Dictionary<string, Listed?> asked, CancellationToken cancellationToken)
    {
        var key = string.Join('\n', [strategy.Runner, own.Start, own.Command.Program, .. own.Command.Arguments]);

        if (asked.TryGetValue(key, out var known))
        {
            return known;
        }

        Listed? found = null;

        try
        {
            var listing = reads is null
                ? await strategy.ListAsync(own, cancellationToken).ConfigureAwait(false)
                : await reads.ProgramAsync(own, cancellationToken).ConfigureAwait(false);

            found = new Listed(listing, reads?.Chooser(own, listing));
        }
        catch (Exception failed) when (failed is HarnessException or IOException or UnauthorizedAccessException or JsonException or XmlException or NotSupportedException)
        {
            // A program whose listing failed - refused, or unable to read or write what it reads - says nothing of what it
            // holds: its entry is unknown, and the leg runs whole.
        }

        asked[key] = found;
        return found;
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

            return [Reported(tests, run.With(FileOption, run.Given))];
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
            GivenText.Whole(units).Select(part => part.Select(unit => Escaped(unit.Name)).ToList()),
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

        return [.. runs.Select(run => Reported(tests, next().With(Ctest.FilterArg, begins + string.Join('|', run.SelectMany(group => group)) + ends)))];
    }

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
    private static ShardRun Reported(SplitTests tests, ShardRun run)
    {
        var named = Ctest.Values(run.Command.Arguments, [ReportOption]).Values.LastOrDefault();
        var report = named ?? Path.Combine(run.Results, ReportName);

        return (named is null ? run.With(ReportOption, report) : run).With(OfNoTests) with { Report = ShardReports.At(tests, report) };
    }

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
}
