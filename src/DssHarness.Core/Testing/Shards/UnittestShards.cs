using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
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
/// listing. A shard's are given after a lone <c>--</c>, which unittest's parser takes nothing after for an option and which
/// keeps an id first from being read as <c>discover</c>; it reads no file of arguments (read in Python's source). Where the command discovers its tests - <c>discover</c> first, or no test named - a shard is given the ids in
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
        Place = TargetPlace.AfterEnds,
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
    public string? TakesWhole => null;

    /// <inheritdoc/>
    /// <remarks>
    /// Read of unittest's own code in Python 3.11.15, 3.12.13 and 3.14.3 (<c>TestProgram.runTests</c>, <c>TestResult.wasSuccessful</c>):
    /// it ends 1 where a test failed, errored or passed unexpectedly, or a class's or a module's fixture failed, each of which
    /// the program a shard is started as records as a test's (<see cref="ShardReporters.Unittest"/>), and 5 where it ran none.
    /// An error nothing caught ends Python 1 too, but before that program wrote its report, which it does once the run is over.
    /// </remarks>
    public string? Tells
        => $"its exit code {Failed}, which it ends with where a test failed, errored or passed unexpectedly, or a class's or a module's fixture failed, which is told of each of its tests - "
            + "and with neither of its other codes: 5 where it ran no test, 2 at a usage error - where the report of the program it is started as, written once its run is over, holds an outcome of "
            + "each test it was dealt";

    /// <inheritdoc/>
    public Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ended);

        return Task.FromResult(
            ended.ExitCode != Failed ? $"unittest ended {ended.Code}, and it ends {Failed} where a test failed"
            : ended.Unreported is { } unreported ? $"unittest ends {Failed} where a test failed, and {unreported}"
            : null);
    }

    /// <summary>What unittest ends with where a test failed.</summary>
    private const int Failed = 1;

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Unittest];

    /// <inheritdoc/>
    public int? NoTests => 5;

    /// <inheritdoc/>
    public bool Matches(SplitTests tests) => StartOf(tests.Command) is not null;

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
        var environment = new EnvironmentVariables(tests.Command.Environment)
        {
            [ShardReporters.ReportVariable] = list,
            [ListVariable] = "1",
        };

        tests.Delete(list);

        var answer = await tests.Ask(Asked(tests.Command, start, start.Own, environment), cancellationToken).ConfigureAwait(false);

        // The program writes the file whatever it found; none where unittest could not read the command.
        if (answer.ExitCode != 0 || !tests.Wrote(list))
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"unittest did not list the tests it would run: {answer.Said}. No test was run.");
        }

        var ids = tests.ReadText(list).Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0);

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
            unit => Options.Placed(unit.Tests[0].Given),
            GivenText.RoomOf(tests.Command) - GivenText.LengthOf(ShardReporters.TextOf(ShardReporters.Unittest)),
            ids =>
            {
                var run = next();
                var start = StartOf(run.Command)!;
                var words = Options.Read(start.Own);
                var report = Path.Combine(run.Results, ReportName);
                var environment = new EnvironmentVariables(run.Command.Environment)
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

        // The id is its class and its name joined, where its report writes the two apart.
        return [test.Joined];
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

    /// <inheritdoc/>
    /// <remarks>
    /// None but for a test whose class or name code makes: an id is
    /// its test's file, types and name, so a test named whole that no unit is of is not listed.
    /// </remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        return ask.Unheld.Any(test => test.Name is null || test.Groups?.Contains(null) == true) ? ask.UnknownTo(this, listing) : [];
    }

    /// <summary>
    /// The units that hold a test the graph places in the file at <paramref name="path"/> and names <paramref name="name"/> in the
    /// types <paramref name="types"/>: those whose id is a module, the types and the name, each a dotted segment, the module the
    /// file's dotted path, its end - for a leg's tests may start below the tree's root - or a module that ends with it. A function
    /// is no test of unittest's: a test no type declares answers none. Found through the listing's index of each whole id and
    /// each end of one after a dot, made once (<see cref="ListingIndex.Own"/>), keyed by the module with the rest, so every unit
    /// found holds the test, however many modules share a class and a name: a step for each unit indexed and each unit found,
    /// and one for each character of what is asked (<see cref="Work.Step"/>).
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

        return name is null || types.Count == 0 ? [] : Found(ListingIndex.Own(listing, nameof(UnittestShards), made => Ids.Of(made, name => name)), path, [.. types, name]);
    }

    /// <inheritdoc/>
    /// <remarks>By the class each id names, whatever its test is named: the class's file as <see cref="Holding(TestListing, AffectedTest)"/> reads one.</remarks>
    public IEnumerable<TestUnit> OfProjects(TestListing listing, AffectedLack lack)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(lack);

        var classes = ListingIndex.Own(listing, $"{nameof(UnittestShards)}:{nameof(OfProjects)}", made => Ids.Of(made, name => name[..Math.Max(name.LastIndexOf('.'), 0)]));

        return Work.Each(lack.Types).SelectMany(type => type.Files.SelectMany(file => Found(classes, file, type.Types))).Distinct<TestUnit>(ReferenceEqualityComparer.Instance);
    }

    /// <summary>The units of <paramref name="ids"/> whose id is a module and <paramref name="names"/>, each a dotted segment, the module that of the file at <paramref name="path"/>.</summary>
    private static IEnumerable<TestUnit> Found(Ids ids, string path, IReadOnlyList<string> names)
    {
        var whole = CodeGraphIds.Slashed(path);
        var dotted = (whole.EndsWith(".py", StringComparison.Ordinal) ? whole[..^3] : whole).Replace('/', '.');
        var asked = string.Join('.', [dotted, .. names]);
        var slices = new TextSlices(asked);

        // A module that ends with the dotted path: an id that ends with all that is asked, after a dot. The dotted path or an
        // end of it after a dot: an id that is the rest of what is asked from there. No id is two of these, each of its own length.
        return ids.Ends[slices.Whole]
            .Concat(dotted.Index().Where(at => at.Item == '.').Select(at => at.Index + 1).Prepend(0).SelectMany(start => ids.Wholes[slices.Slice(start, asked.Length)]))
            .Select(Met);

        static TestUnit Met(TestUnit unit)
        {
            Work.Step();

            return unit;
        }
    }

    /// <summary>
    /// A listing's units by their whole ids (<see cref="Wholes"/>) and by every end of their ids after a dot (<see cref="Ends"/>),
    /// each unit under each once - each end of an id is of its own length - in the listing's order; each unit by itself, however
    /// like another it is. Each key is a slice of the id, never a copy (<see cref="TextSlice"/>): characters linear in the ids'
    /// length, however many dots an id holds.
    /// </summary>
    /// <param name="Wholes">The units by their whole ids.</param>
    /// <param name="Ends">The units by every end of their ids after a dot.</param>
    private sealed record Ids(ILookup<TextSlice, TestUnit> Wholes, ILookup<TextSlice, TestUnit> Ends)
    {
        /// <summary>The index of <paramref name="listing"/>.</summary>
        /// <param name="listing">What unittest listed.</param>
        /// <param name="idOf">What of a unit's name it is found by.</param>
        public static Ids Of(TestListing listing, Func<string, string> idOf)
        {
            var units = listing.Units
                .Select(unit =>
                {
                    Work.Step();

                    var id = idOf(unit.Name);

                    return (Unit: unit, Id: id, Slices: new TextSlices(id));
                })
                .ToList();

            return new(
                units.ToLookup(one => one.Slices.Whole, one => one.Unit),
                units
                    .SelectMany(one => one.Id.Index().Where(at => at.Item == '.').Select(at => (End: one.Slices.Slice(at.Index + 1, one.Id.Length), one.Unit)))
                    .ToLookup(pair => pair.End, pair => pair.Unit));
        }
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
    private static TestCommand Asked(TestCommand command, RunnerStart start, IReadOnlyList<string> own, EnvironmentVariables environment)
        => command with { Arguments = [.. PythonStart.OptionsOf(start), Code, ShardReporters.TextOf(ShardReporters.Unittest), .. own], Environment = environment };
}
