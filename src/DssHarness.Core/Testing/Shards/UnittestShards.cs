using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// unittest's tests in shards, each test a unit by its dotted id: listed by unittest's own loader through its <c>main</c>
/// (given a runner that lists and runs nothing), given by their ids on the command line, and read back from a JUnit report a
/// result class of ours writes through the same <c>main</c>. It is known by Python given <c>-m unittest</c>.
/// </summary>
/// <remarks>
/// <para>
/// Measured with Python 3.14.3 (<c>fixtures/shards/unittest</c>). unittest has no listing option, so the strategy asks its
/// loader through a program of ours (<see cref="ShardReporters.Unittest"/>) that calls
/// <c>unittest.main(testRunner=..., module=None, argv=["unittest", *args])</c>, which reads every option the command gives
/// exactly as <c>python -m unittest</c> does - a <c>-k</c> pattern, a discovery's start directory, pattern and top level -
/// and runs nothing: the ids are written to a file of the listing's own, one a line, the module's dotted path from the top
/// level, the classes and the method, so what a test module prints as it is imported is never taken for one. An id given as
/// an argument runs that test alone, and several are alternatives; <c>-k</c> narrows what they choose, as it narrowed the
/// listing. Where the command discovers its tests - <c>discover</c> first, or no test named - a shard is given the ids in
/// place of the discovery and its options, and the program puts the discovery's top level first on Python's path, as the
/// discovery did, so each id is imported as the listing named it.
/// </para>
/// <para>
/// <c>python -m unittest</c> writes no report of each test that a file could hold: only its verbose lines on stderr. So a
/// shard is started as <c>python -c</c> with the same program, which calls unittest's own <c>main</c> with the command's
/// arguments and a runner whose result class records each test and how long it took and, once the run is over, writes one
/// JUnit file where <see cref="ShardReporters.ReportVariable"/> names; unittest itself runs every test and prints what it
/// always prints, in the verbose form the strategy asks for. A class or a module whose fixture skips or fails is told of
/// each of its tests, as the whole run tells it of the fixture. A command whose program is not that module invocation is
/// refused by <see cref="Matches"/>. A run that finds no test ends 5 (<see cref="NoTests"/>); a name unittest does not know
/// is a failed test, never a pass.
/// </para>
/// </remarks>
public sealed class UnittestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "unittest-junit.xml";

    /// <summary>What the program is told by that it lists, where it is <c>1</c>, and runs nothing.</summary>
    internal const string ListVariable = "DSSHARNESS_LIST";

    /// <summary>What the program is told by the top level a discovery listed its ids from, which it puts first on Python's path.</summary>
    internal const string TopLevelVariable = "DSSHARNESS_TOP_LEVEL";

    /// <summary>What a listing is written to, below its results directory.</summary>
    private const string ListName = "unittest-list.txt";

    private const string Module = "unittest";

    private const string Verbose = "-v";
    private const string Code = "-c";
    private const string Discover = "discover";

    /// <summary>The options only a discovery reads: its start directory, its pattern and its top level.</summary>
    private static readonly string[] Discovery = ["-s", "--start-directory", "-p", "--pattern", "-t", "--top-level-directory"];

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set("-k -p --pattern -s --start-directory -t --top-level-directory --durations"),
        Flags = RunnerOptions.Set("-v --verbose -q --quiet -b --buffer -c --catch -f --failfast --locals -h --help"),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["-f"] = "with which it stops at its first failure, and a shard would report fewer than it was dealt",
        ["--failfast"] = "with which it stops at its first failure, and a shard would report fewer than it was dealt",
        ["-c"] = "with which it handles its tests' interrupts, and each shard is started as python -c",
        ["--catch"] = "with which it handles its tests' interrupts, and each shard is started as python -c",
        ["-h"] = "with which it prints its help and runs no test",
        ["--help"] = "with which it prints its help and runs no test",
    };

    /// <inheritdoc/>
    public string Runner => "unittest";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Unittest];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("unittest reads a name as a pattern matched anywhere in a test's dotted name, which is not read here");

    /// <inheritdoc/>
    public int? NoTests => 5;

    /// <inheritdoc/>
    public bool Matches(SplitTests tests) => StartOf(tests.Command) is not null;

    /// <inheritdoc/>
    /// <remarks>Python, which starts it as a module (<see cref="PythonStart.Reads"/>).</remarks>
    public bool Reads(string program) => PythonStart.Reads(program);

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(StartOf(tests.Command)!.Own);

        return words.UnclearProblem ?? words.Refused(Refused);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;
        var list = Path.Combine(tests.Results, ListName);
        var environment = new Dictionary<string, string>(tests.Command.Environment, StringComparer.OrdinalIgnoreCase)
        {
            [ShardReporters.ReportVariable] = list,
            [ListVariable] = "1",
        };

        tests.Files.DeleteFile(list);

        var answer = await tests.Ask(Asked(tests.Command, start, start.Own, environment), cancellationToken).ConfigureAwait(false);

        // The program writes the file whatever it found; none where unittest could not read the command.
        if (answer.ExitCode != 0 || !tests.Files.FileExists(list))
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"unittest did not list the tests it would run: {answer.Said}. No test was run.");
        }

        var ids = tests.Files.ReadAllText(list).Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0);

        return new TestListing([.. ids.Select(id => new TestUnit(id, [new ListedTest(id, id)]))]);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        // The program rides each run's line beside its ids, through -c: what it takes of the line is no room for them.
        return GivenText.Runs(
            Runner,
            units,
            unit => unit.Tests[0].Given,
            GivenText.RoomOf(tests.Command) - GivenText.LengthOf(ShardReporters.TextOf(ShardReporters.Unittest)),
            ids =>
            {
                var run = next();
                var start = StartOf(run.Command)!;
                var words = Options.Read(start.Own);
                var report = Path.Combine(run.Results, ReportName);
                var environment = new Dictionary<string, string>(run.Command.Environment, StringComparer.OrdinalIgnoreCase)
                {
                    [ShardReporters.ReportVariable] = report,
                };
                string[] verbose = words.Gives(Verbose) ? [] : [Verbose];

                // The ids of a discovery are from its top level, which a run that names them imports from as the discovery did.
                if (TopLevelOf(words) is { } top)
                {
                    environment[TopLevelVariable] = Path.GetFullPath(top, tests.Start);
                }

                return run with
                {
                    Command = Asked(run.Command, start, words.With(verbose, [.. ids], Discovery), environment),
                    Report = ShardReports.At(tests, report),
                };
            });
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        // A dotted id would be split at its last dot for a class and a name: the whole is the id.
        return [test.Full];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By the files that declare the type that runs it (<see cref="AffectedTest.Files"/>): a test a base class declares is
    /// run by each class built on it, its dotted id naming the module of that class, which may be another; by its own file
    /// where no type runs it.
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        IReadOnlyList<string> files = test.Files.Count > 0 ? test.Files : [test.Path];

        return files.SelectMany(file => Holding(listing, file, test.Types, test.Name)).Distinct<TestUnit>(ReferenceEqualityComparer.Instance);
    }

    /// <summary>
    /// The units that hold a test the graph places in the file at <paramref name="path"/> and names <paramref name="name"/> in the
    /// types <paramref name="types"/>: those whose id ends with the types and the name, each a dotted segment, after a module
    /// that is the file's dotted path or its end, for a leg's tests may start below the tree's root. A function is no test of
    /// unittest's: a test no type declares answers none. Found through the listing's index of every end of each id after a
    /// dot, made once (<see cref="ListingIndex.Own"/>): a step for each unit indexed and each unit found (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="path">The test's file, from the tree's root, with <c>/</c> between.</param>
    /// <param name="types">The running type's name after the types around it, outermost first.</param>
    /// <param name="name">The test's own name.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, string path, IReadOnlyList<string> types, string? name)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(types);

        if (name is null || types.Count == 0)
        {
            return [];
        }

        var whole = path.Replace('\\', '/');
        var dotted = (whole.EndsWith(".py", StringComparison.Ordinal) ? whole[..^3] : whole).Replace('/', '.');
        var expected = string.Join('.', [.. types, name]);

        return ListingIndex.Own(listing, nameof(UnittestShards), Ends.Of)[TextSlice.Of(expected)]
            .Where(unit => Holds(unit.Name));

        // A step for each unit asked of, whatever it answers.
        bool Holds(string id)
        {
            Work.Step();

            return id.Length > expected.Length && id.EndsWith($".{expected}", StringComparison.Ordinal) && Meets(ModuleOf(id));
        }

        // The module is the id before its classes, which are written with a capital: its end meets the file's dotted path.
        bool Meets(string module)
            => dotted == module || dotted.EndsWith($".{module}", StringComparison.Ordinal) || module.EndsWith($".{dotted}", StringComparison.Ordinal);

        static string ModuleOf(string id) => string.Join('.', id.Split('.').TakeWhile(part => part.Length > 0 && char.IsLower(part[0])));
    }

    /// <summary>
    /// A listing's units by every end of their ids after a dot, each unit under each once - each end of an id is of its own
    /// length - in the listing's order; each unit by itself, however like another it is. Each end is a slice of the id, never a
    /// copy (<see cref="TextSlice"/>): characters linear in the ids' length, however many dots an id holds.
    /// </summary>
    private static class Ends
    {
        /// <summary>The index of <paramref name="listing"/>.</summary>
        /// <param name="listing">What unittest listed.</param>
        public static ILookup<TextSlice, TestUnit> Of(TestListing listing)
            => listing.Units
                .SelectMany(unit =>
                {
                    Work.Step();

                    var slices = new TextSlices(unit.Name);

                    return unit.Name.Index().Where(at => at.Item == '.').Select(at => (End: slices.Slice(at.Index + 1, unit.Name.Length), Unit: unit));
                })
                .ToLookup(pair => pair.End, pair => pair.Unit);
    }

    /// <summary>How <paramref name="command"/> starts unittest: Python given <c>-m unittest</c>; null where it does not.</summary>
    /// <param name="command">The command.</param>
    private static RunnerStart? StartOf(TestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return PythonStart.Of(command, Module);
    }

    /// <summary>
    /// The top level the command's discovery imports its tests from, as unittest reads it - its <c>-t</c>, else the third of
    /// its words after <c>discover</c>, else its start directory, <c>-s</c> or the first of them, else where it starts - read
    /// against where the tests start; <see langword="null"/> where the command names its tests and discovers none.
    /// </summary>
    /// <param name="words">The module's arguments, read.</param>
    private static string? TopLevelOf(RunnerWords words)
    {
        var discovers = words.Targets is [var first, ..] && string.Equals(first, Discover, StringComparison.OrdinalIgnoreCase);

        if (!discovers && words.Targets.Count > 0)
        {
            return null;
        }

        IReadOnlyList<string> given = discovers ? [.. words.Targets.Skip(1)] : [];

        return words.Values("-t", "--top-level-directory").LastOrDefault()
            ?? given.ElementAtOrDefault(2)
            ?? words.Values("-s", "--start-directory").LastOrDefault()
            ?? given.ElementAtOrDefault(0)
            ?? ".";
    }

    /// <summary>
    /// <paramref name="command"/> as it has Python run the program of ours (<see cref="ShardReporters.Unittest"/>) in the place
    /// of the module: Python's own options, then <c>-c</c>, the program and the module's arguments - <c>-m unittest</c> left out -
    /// in the environment given.
    /// </summary>
    /// <param name="command">The command: the leg's, or a shard's.</param>
    /// <param name="start">How it starts the module.</param>
    /// <param name="own">The module's arguments.</param>
    /// <param name="environment">The environment it runs with.</param>
    private static TestCommand Asked(TestCommand command, RunnerStart start, IReadOnlyList<string> own, IReadOnlyDictionary<string, string> environment)
        => command with { Arguments = [.. PythonStart.OptionsOf(start), Code, ShardReporters.TextOf(ShardReporters.Unittest), .. own], Environment = environment };
}
