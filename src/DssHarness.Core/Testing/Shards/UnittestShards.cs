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
/// loader through <c>unittest.main(testRunner=..., module=None, argv=["unittest", *args])</c>, which reads every option the
/// command gives exactly as <c>python -m unittest</c> does - a <c>-k</c> pattern, a start directory, a top level - and runs
/// nothing; the ids are printed one a line, the module's dotted path from the top level, the classes and the method. An id
/// given as an argument runs that test alone, and several are alternatives; <c>-k</c> narrows what they choose, as it narrowed
/// the listing.
/// </para>
/// <para>
/// <c>python -m unittest</c> writes no report of each test that a file could hold: only its verbose lines on stderr. So a
/// shard is started as <c>python -c</c> with a program of ours (<see cref="ShardReporters.Unittest"/>) that calls unittest's own
/// <c>main</c> with the command's arguments unchanged and a runner whose result class records each test and, once the run is
/// over, writes one JUnit file where <see cref="ShardReporters.ReportVariable"/> names; unittest itself runs every test and
/// prints what it always prints, in the verbose form the strategy asks for. A command whose program is not that module
/// invocation is refused by <see cref="Matches"/>. A run or a listing that finds no test ends 5 (<see cref="NoTests"/>); a name
/// unittest does not know is a failed test, never a pass.
/// </para>
/// </remarks>
public sealed class UnittestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "unittest-junit.xml";

    private const string Module = "unittest";

    private const string Verbose = "-v";
    private const string Code = "-c";

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set("-k -p -s -t --durations"),
        Flags = RunnerOptions.Set("-v --verbose -b --buffer -c --catch -f --failfast --locals -h --help"),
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

    /// <summary>
    /// The program that lists: unittest's <c>main</c> with a runner whose run walks the suite it loaded, prints each test's id and
    /// returns an empty result. <c>exit=False</c> keeps the process from ending itself over a result it never had.
    /// </summary>
    internal const string Lister =
        "import sys, unittest\n"
        + "class Lister(unittest.TextTestRunner):\n"
        + "    def run(self, test):\n"
        + "        def walk(suite):\n"
        + "            for item in suite:\n"
        + "                if isinstance(item, unittest.TestSuite):\n"
        + "                    yield from walk(item)\n"
        + "                else:\n"
        + "                    yield item\n"
        + "        for item in walk(test):\n"
        + "            print(item.id())\n"
        + "        return unittest.TestResult()\n"
        + "unittest.main(testRunner=Lister, module=None, argv=['unittest', *sys.argv[1:]], exit=False)\n";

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
        var answer = await tests.Ask(Asked(tests.Command, start, Lister, start.Own), cancellationToken).ConfigureAwait(false);
        var ids = answer.Output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToList();

        if (answer.ExitCode == NoTests && ids.Count == 0)
        {
            return new TestListing([]);
        }

        if (answer.ExitCode != 0 || ids.Count == 0)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"unittest did not list the tests it would run: {answer.Said}. No test was run.");
        }

        return new TestListing([.. ids.Select(id => new TestUnit(id, [new ListedTest(id, id)]))]);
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

                return run with
                {
                    Command = Asked(run.Command, start, ShardReporters.TextOf(ShardReporters.Unittest), words.With(verbose, [.. ids]), environment),
                    Report = ShardReports.At(tests, report),
                };
            },
            id => id.Length + 1);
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
    /// where no type runs it. One of a class a function makes answers none: its id holds the function's locals, and its
    /// caller may make it many times (<see cref="AffectedTest.Groups"/>, a group code makes).
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        if (test.Groups?.Contains(null) == true)
        {
            return [];
        }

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
    /// <paramref name="command"/> as it has Python run <paramref name="program"/> in the place of the module: Python's own options,
    /// then <c>-c</c>, the program and the module's arguments - <c>-m unittest</c> left out - in the command's environment or the
    /// one given.
    /// </summary>
    /// <param name="command">The command: the leg's, or a shard's.</param>
    /// <param name="start">How it starts the module.</param>
    /// <param name="program">The program Python is given.</param>
    /// <param name="own">The module's arguments.</param>
    /// <param name="environment">The environment it runs with; the command's own where left out.</param>
    private static TestCommand Asked(TestCommand command, RunnerStart start, string program, IReadOnlyList<string> own, IReadOnlyDictionary<string, string>? environment = null)
        => command with { Arguments = [.. PythonStart.OptionsOf(start), Code, program, .. own], Environment = environment ?? command.Environment };
}
