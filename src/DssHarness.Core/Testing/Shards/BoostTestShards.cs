using System.Globalization;
using System.Text;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A Boost.Test program's tests in shards, each test case a unit, by its path from the master suite: listed by its
/// <c>--list_content</c>, given by their paths through <c>--run_test=</c>, and read back from its XML report. It is known
/// by the parameters only Boost.Test's programs take (<see cref="Own"/>), never by one another runner takes too
/// (<c>--random</c>, <c>--logger</c>).
/// </summary>
/// <remarks>
/// <para>
/// Measured with Boost.Test 1.92.0, header-only, on MSVC 14.52 (<c>fixtures/shards/boost</c>). The listing is written to the
/// results reporter's stream, so <c>--report_sink=</c> has it in a file: a line a test unit, four spaces of indentation a
/// suite, the master suite left out, a star after a unit enabled by default and a blank after a disabled one, and a
/// description after a colon where one is given. A data test is a suite named for the test holding a case a sample, named
/// by its index (<c>prices/_0</c>); a template test's cases carry their type (<c>sizes&lt;int&gt;</c>). A test case is a line
/// no line lies deeper under. What a unit's mark says is its own status as the program set it up, a case under a disabled
/// suite inheriting it, and a suite with no enabled case - an empty one, a data test of no sample - disabled
/// (<c>finalize_default_run_status</c>, Boost's source).
/// </para>
/// <para>
/// Boost itself changes every test unit's name: a leading <c>&amp;</c> is dropped, the blanks at its ends are cut, and each
/// of <c>: * @ + ! / ,</c> becomes an underscore, so a path is always expressible and the strategy normalizes what the
/// graph lists the same way. Of several <c>--run_test=</c> the tests of all run, and a colon separates alternatives in one;
/// the shard's is the only one on its command line. A disabled unit named by its path RUNS, so a unit the listing shows as
/// disabled is no unit: the whole run runs none of it, and no shard is given it. <c>--list_content</c> lists every unit
/// whatever the command's own <c>--run_test</c> chooses, so a command that gives one is refused for shards - they would run
/// what it leaves out; a ctest entry's own <c>--run_test</c> is read here as Boost.Test reads it, of its program's whole
/// tree (<see cref="IReadsItsFilter"/>). A program on Windows reads its command line in the system's code page, and
/// Boost.Test matches a name by its bytes, which are UTF-8: there a level of a path beyond ASCII is given by the ASCII it
/// begins with and a <c>*</c>, or a <c>*</c> and the ASCII it ends with, where that matches no other unit beside it, and as
/// it is where none does - which a code page other than UTF-8 reads as another name, so that shard is red
/// (<see cref="Levels"/>). A suite named alone selects nothing. A run that selects nothing
/// ends with 200, which is every setup error's too, so no shard is taken to have passed by it; a failure ends with 201.
/// </para>
/// <para>
/// The read-back is the XML report (<c>--report_format=XML --report_level=detailed</c>), which names each unit that ran once
/// under its suites and leaves the others in the counts alone; the JUnit log names every unit of the program, the ones not
/// run too, and changes names further, so it is not read.
/// </para>
/// </remarks>
public sealed class BoostTestShards : ITestShardStrategy, IOwnOptions, IReadsItsFilter
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "boost-report.xml";

    /// <summary>What a listing is written to, below its results directory.</summary>
    private const string ListName = "boost-list.txt";

    /// <summary>What a listing drawn as a graph (<c>--list_content=DOT</c>) is written to, below its results directory.</summary>
    private const string DrawnName = "boost-list.dot";

    /// <summary>How a dependency is drawn after the unit that depends and the one it depends on.</summary>
    private const string Depends = "[color=red,style=dotted,constraint=false];";

    /// <summary>What begins the labels of a unit drawn in the graph.</summary>
    private const string Labelled = "|labels:";

    /// <summary>How many spaces of indentation a suite lies under the one around it.</summary>
    private const int Indent = 4;

    private const string Filter = "run_test";
    private const string Environment = "BOOST_TEST_";

    /// <summary>What Boost.Test replaces by an underscore in every test unit's name.</summary>
    private const string Replaced = ":*@+!/,";

    private const string Waits = "with which it does not end";

    /// <summary>
    /// The parameters only a Boost.Test program takes, as its help names them - its test filter, its listings, and the
    /// machinery of Boost.Test's own words; a boolean one may be written <c>no_</c> too. The names another program may take as
    /// well - <c>--help</c>, <c>--version</c>, <c>--usage</c>, <c>--random</c>, <c>--logger</c>, and every name a program of
    /// flags written with underscores, as gflags reads them, may well define (<c>--log_level</c>, <c>--log_format</c>,
    /// <c>--log_sink</c>, <c>--output_format</c>, <c>--report_level</c>, <c>--report_format</c>, <c>--report_sink</c>,
    /// <c>--result_code</c>, <c>--show_progress</c>, <c>--color_output</c>, <c>--build_info</c>) - are left out: they tell
    /// nothing, so no command of another program is taken for Boost.Test's, nor started to list it.
    /// </summary>
    private static readonly IReadOnlySet<string> Own = RunnerOptions.Set(
        "auto_start_dbg break_exec_path catch_system_errors detect_fp_exceptions detect_memory_leaks list_content list_labels "
        + "report_memory_leaks_to run_test save_pattern use_alt_stack wait_for_debugger");

    private static readonly RunnerOptions Options = new()
    {
        // Handed no name in place of its command's own targets: a shard's tests are chosen inside an option's value or a file.
        Place = TargetPlace.Unsaid,
        Valued = RunnerOptions.Set(
            "auto_start_dbg break_exec_path detect_memory_leaks list_content list_labels log_format log_level log_sink logger "
            + "output_format random report_format report_level report_memory_leaks_to report_sink run_test save_pattern "
            + "wait_for_debugger"),
        Flags = RunnerOptions.Set(
            "build_info catch_system_errors color_output detect_fp_exceptions help list_content list_labels result_code "
            + "show_progress usage use_alt_stack version"),
        Named = Named,
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["list_content"] = "with which it lists its tests and runs none",
        ["list_labels"] = "with which it lists its labels and runs none",
        ["help"] = "with which it prints its help and runs none",
        ["usage"] = Waits,
        ["version"] = "with which it prints its version and runs none",
        ["wait_for_debugger"] = Waits,
        ["auto_start_dbg"] = Waits,
        [Filter] = "with which it chooses its tests again in each shard, and its listing lists every test whatever that chooses: "
            + "the shards would run what it leaves out",
    };

    /// <summary>What names the log and the report together: a shard's, which is given a report of its own, and no listing's.</summary>
    private static readonly Dictionary<string, string> RefusedReports = new(StringComparer.Ordinal)
    {
        ["logger"] = "with which it names the log and the report together, and each shard is given a report of its own",
        ["output_format"] = "with which it names the log and the report together, and each shard is given a report of its own",
    };

    /// <summary>
    /// The parameters that only say how and where it writes its log and its report, which a listing writes none of: its
    /// listing is written to the stream its <c>--report_sink</c> names, whatever its format and level say.
    /// </summary>
    private static readonly string[] Reporting = ["log_format", "log_level", "log_sink", "logger", "output_format", "report_format", "report_level", "report_sink"];

    /// <summary>What a boolean parameter is given where it is said no to.</summary>
    private static readonly IReadOnlySet<string> No = RunnerOptions.Set("no false n 0 off");

    /// <summary>
    /// The environment variables Boost.Test reads as its options, which each shard would inherit over its own: those that
    /// choose or list its tests, or say what it ends with, which a listing would inherit too, and then those of its log and
    /// its report alone.
    /// </summary>
    private static readonly string[] Environments =
    [
        $"{Environment}RUN_FILTERS", $"{Environment}LIST_CONTENT", $"{Environment}LIST_LABELS", $"{Environment}RESULT_CODE",
        $"{Environment}RANDOM", $"{Environment}SAVE_PATTERN",
    ];

    /// <summary>The environment variables of its log and its report, which a listing writes none of (<see cref="Environments"/>).</summary>
    private static readonly string[] ReportEnvironments =
    [
        $"{Environment}LOG_LEVEL", $"{Environment}LOG_FORMAT", $"{Environment}LOG_SINK", $"{Environment}LOGGER", $"{Environment}OUTPUT_FORMAT",
        $"{Environment}REPORT_FORMAT", $"{Environment}REPORT_LEVEL", $"{Environment}REPORT_SINK",
    ];

    /// <inheritdoc/>
    public string Runner => "Boost.Test";

    /// <inheritdoc/>
    public string? TakesWhole => null;

    /// <inheritdoc/>
    /// <remarks>Its console prints no summary of a shard's: the report it is given is written where its results reporter would print it.</remarks>
    public bool PrintsItsSummary => false;

    /// <summary>What Boost.Test ends with where a check failed (<c>boost::exit_test_failure</c>).</summary>
    private const int Failed = 201;

    /// <inheritdoc/>
    /// <remarks>
    /// Read of 1.92.0's own code (<c>unit_test_main</c>, <c>test_results::result_code</c>, <c>results_collector_t</c>), and no
    /// report of its says which Boost wrote it: it ends 201 where more checks failed than were expected to, or a test ran out
    /// of its time, and 200 at any other failure, an error of its own among them. A check that fails, or an exception thrown,
    /// as a suite or the whole program is set up or taken down is counted on that suite and on no test of it, so each suite's
    /// own count is held to those of what stands in it. No other end of a program is 201.
    /// </remarks>
    public string? Tells
        => $"its exit code {Failed}, which it ends with where a check failed or a test ran out of its time - and with neither of its other codes: 200 at any other failure, an error of its own among "
            + "them, 0 where none was - where its XML report holds an outcome of each test it was dealt, counts no failed check on a suite beyond those of what stands in it, as one of what a suite or the "
            + "whole program set up or took down is, and says no suite ran out of its time";

    /// <inheritdoc/>
    public bool FailsWith(int? code) => code == Failed;

    /// <inheritdoc/>
    public Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken) => Task.FromResult(Beyond(ended));

    /// <summary>Why a run that failed, as <paramref name="ended"/> says, may have failed beyond its red tests; <see langword="null"/> where it did not (<see cref="Tells"/>).</summary>
    private static string? Beyond(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.ExitCode != Failed)
        {
            return $"Boost.Test ended {ended.Code}, and it ends {Failed} where a check of a test failed";
        }

        string? suite = null;
        var why = ended.Unreported
            ?? ShardReports.SaysOfItsRun(ended.Tests.Files, ended.Tests.Root, ended.Report, stream =>
            {
                using var reader = JUnitReport.ReaderOf(new StreamReader(stream, Encoding.UTF8));

                suite = FailedOfItself(reader);
            })
            ?? suite;

        return why is null ? null : $"Boost.Test ends {Failed} where a check of a test failed, and {why}";
    }

    /// <summary>
    /// The first suite <paramref name="report"/> says failed of itself, as a clause: it counts more failed checks than what
    /// stands in it, or says it ran out of its time; <see langword="null"/> where none did. Each element is read once.
    /// </summary>
    private static string? FailedOfItself(XmlReader report)
    {
        // Each suite around what is read: its name, the failed checks it counts, and those what stands in it counts.
        var around = new Stack<(string Name, long Counted, long Within)>();

        while (report.Read())
        {
            if (report.NodeType == XmlNodeType.Element && report.LocalName is "TestSuite" or "TestCase")
            {
                var name = report.GetAttribute("name") ?? string.Empty;
                var failed = Count(report, "assertions_failed");

                if (report.LocalName == "TestSuite" && Count(report, "test_suites_timed_out") > 0)
                {
                    return $"a suite in '{name}' ran out of its time";
                }

                if (around.TryPop(out var suite))
                {
                    around.Push(suite with { Within = suite.Within + failed });
                }

                if (report.LocalName == "TestSuite" && !report.IsEmptyElement)
                {
                    around.Push((name, failed, 0));
                }
                else if (report.LocalName == "TestSuite" && failed > 0)
                {
                    return Said(name);
                }
            }
            else if (report.NodeType == XmlNodeType.EndElement && report.LocalName == "TestSuite" && around.TryPop(out var ended) && ended.Counted > ended.Within)
            {
                return Said(ended.Name);
            }
        }

        return null;

        static string Said(string name) => $"a check failed in the suite '{name}' and in no test of it, as in what it set up or took down";

        static long Count(XmlReader at, string name) => long.TryParse(at.GetAttribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Boost];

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

        return ListingProblem(tests)
            ?? words.Refused(RefusedReports)
            ?? words.Values("log_sink").Where(sink => sink is not ("stdout" or "stderr")).Select(sink => ShardReports.Apart(tests, sink)).FirstOrDefault(problem => problem is not null)
            ?? Set(tests, ReportEnvironments);
    }

    /// <inheritdoc/>
    /// <remarks>Its log and its report, in args or its environment, are none of a listing's, which is written where it names.</remarks>
    public string? ListingProblem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (words.Options.FirstOrDefault(option => option.Name == "result_code" && SaysNo(option)) is { } passes
                ? $"its args give '{passes.Arguments[0]}', with which it ends as one that passed, whatever its tests came to"
                : null)
            ?? Set(tests, Environments);

        // A boolean parameter said no to: by its no_ spelling, or by its value.
        static bool SaysNo(RunnerWord option)
            => (option.Arguments is [var given, ..] && given.TrimStart('-').StartsWith("no_", StringComparison.Ordinal))
                || (option.Values is [var value] && No.Contains(value.ToLowerInvariant()));
    }

    /// <inheritdoc/>
    /// <remarks>Each parameter of its log and its report taken off (<see cref="Reporting"/>).</remarks>
    public TestCommand Unreported(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem is null ? tests.Command with { Arguments = words.With([], null, Reporting) } : tests.Command;
    }

    /// <summary>Why the first of <paramref name="variables"/> the environment of <paramref name="tests"/> sets refuses them; none where it sets none.</summary>
    private static string? Set(SplitTests tests, string[] variables)
        => variables.FirstOrDefault(variable => tests.Variable(variable) is { Length: > 0 }) is { } set
            ? $"its environment sets {set}, which each shard would read over the report and the choice it is given: unset it, or give the option in args"
            : null;

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var units = Units(await ContentAsync(tests, "--list_content", ListName, cancellationToken).ConfigureAwait(false), PlatformNames.Same(tests.Platform, PlatformNames.Windows));

        return new TestListing([.. units.Select(unit => unit.Unit)], [.. units.Select(unit => unit.Path)]) { AboutEachUnit = true };
    }

    /// <summary>What <paramref name="option"/> has the program list, written by its results reporter to a file of <paramref name="name"/>.</summary>
    private static async Task<string> ContentAsync(SplitTests tests, string option, string name, CancellationToken cancellationToken)
    {
        var words = Options.Read(tests.Command.Arguments);
        var list = Path.Combine(tests.Results, name);

        tests.Delete(list);

        var answer = await tests.Ask(
            tests.Command with { Arguments = words.With([option, $"--report_sink={list}"], null, Filter, "report_sink") },
            cancellationToken).ConfigureAwait(false);

        return answer.ExitCode != 0 || !tests.Wrote(list)
            ? throw Unlisted($"did not list its tests as {option} writes them: {answer.Said}")
            : tests.ReadText(list);
    }

    private static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"Boost.Test {why}. No test was run.");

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
            unit => unit.Given!,
            GivenText.RoomOf(tests.Command),
            paths => Reported(tests, next(), string.Join(':', paths)),
            joined: ($"--{Filter}=", path => GivenText.LengthWithin($"{path}:")));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By its path, which its own XML report's reader names it by; its JUnit report writes the suites of the path apart from
    /// the name, a dot between them.
    /// </remarks>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return [test.Class is { } suites ? $"{suites.Replace('.', '/')}/{test.Name}" : test.Name];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A test case told to depend on another runs that one first wherever the dependent runs, so a shard given the dependent
    /// reports a unit another shard was dealt. The listing says nothing of any dependency, so the shard is red, and this
    /// says why, as PHPUnit's and Pest's do of the tests a run skipped for want of another.
    /// </remarks>
    public string? Otherwise(SplitTests tests, TestListing listing, ShardRun run)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(run);

        if (run.Report is not { } report)
        {
            return null;
        }

        // What it was given is its own --run_test, the only one on its line, by its colon: each a unit's path, or what names
        // the unit at each level on a Windows leg (Levels), which stands for the unit's own path.
        var paths = Options.Read(run.Command.Arguments).Values(Filter).SelectMany(value => value.Split(':')).ToHashSet(StringComparer.Ordinal);
        var given = listing.Units.Where(unit => unit.Given is { } named && paths.Contains(named)).Select(unit => unit.Name).Concat(paths).ToHashSet(StringComparer.Ordinal);
        var listed = listing.Units.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
        var others = new SortedSet<string>(StringComparer.Ordinal);

        try
        {
            ResultFiles.ReadTests(() => UnfollowedFiles.OpenRead(tests.Files, run.Root, report), test =>
            {
                if (test.Ran && listed.Contains(test.Name) && !given.Contains(test.Name))
                {
                    others.Add(test.Name);
                }
            });
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is LinkOnTheWayException or NotSupportedException)
        {
            // The reading of its reports, which every shard's are held to, says that it could not be read.
            return null;
        }

        return others.Count == 0
            ? null
            : $"it ran {ReportText.Counted(others.Count, "test case")} of other shards, which a test case it was given depends on: {Names.Line([.. others], "its report")}. "
                + $"A listing of Boost.Test's says no test's dependencies, so run the leg's tests without {ShardSplit.ShardsOption}";
    }

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return Holding(listing, test.Groups, test.Name, test.Cases);
    }

    /// <summary>
    /// The units that hold a test the graph lists by <paramref name="name"/> in the suites <paramref name="groups"/> names:
    /// those whose path is the suites' names and it, each as Boost.Test normalizes a name. For a test of several cases,
    /// those under its path too: a data test's cases lie under <c>/_</c>, a template test's carry <c>&lt;</c> after the
    /// name, a parameterized test's (<c>BOOST_PARAM_TEST_CASE</c>) <c>_</c> and the case's number. Where code makes a suite's
    /// name (a <see langword="null"/> group), a unit of that name, or of its cases, under any suite answers. A name code makes
    /// answers none. Found through the listing's index of every path, the path before each place a case's name goes on, and
    /// the same of a path's last part, made once (<see cref="ListingIndex.Own"/>): a step for each unit indexed and each unit
    /// found (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="groups">The graph's names of the suites around the test, outermost first; a <see langword="null"/> entry where code makes one.</param>
    /// <param name="name">The test's own name as the graph read it.</param>
    /// <param name="cases">Whether a runner makes several cases of it.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, IReadOnlyList<string?>? groups, string? name, bool cases)
    {
        ArgumentNullException.ThrowIfNull(listing);

        if (name is null)
        {
            return [];
        }

        var own = Normal(name);
        var index = ListingIndex.Own(listing, nameof(BoostTestShards), PathIndex.Of);

        if (groups is null || groups.All(group => group is not null))
        {
            var path = string.Join('/', (groups ?? []).Select(group => Normal(group!)).Append(own));

            var key = TextSlice.Of(path);

            return Found(index.Paths[key], cases ? index.Cases[key] : []).Where(unit => Holds(unit.Name, path, cases));
        }

        // Under any suite: the path's whole, or its end after any of its slashes - which, as a name Boost.Test normalizes holds
        // none, is its last part, or the part a case's name goes on from.
        var last = TextSlice.Of(own);

        return Found(index.Lasts[last], cases ? index.LastCases[last] : []).Where(unit => Anywhere(unit.Name, own, cases));

        // Each unit found once, the same unit whatever its name and tests are like.
        static IEnumerable<TestUnit> Found(IEnumerable<TestUnit> whole, IEnumerable<TestUnit> ofCases)
            => whole.Concat(ofCases).Distinct<TestUnit>(ReferenceEqualityComparer.Instance);

        static bool Anywhere(string listed, string own, bool cases)
        {
            for (var at = -1; at < listed.Length; at = listed.IndexOf('/', at + 1) is var next and >= 0 ? next : listed.Length)
            {
                if (Holds(listed.AsSpan(at + 1), own, cases))
                {
                    return true;
                }
            }

            return false;
        }

        static bool Holds(ReadOnlySpan<char> listed, string path, bool cases)
        {
            Work.Step();

            return listed.SequenceEqual(path) || (cases && listed.Length > path.Length && listed.StartsWith(path, StringComparison.Ordinal) && Case(listed[path.Length..]));
        }
    }

    /// <summary>
    /// What follows a test's path in the name of one of its cases: a data test's <c>/_</c> and the case's number, a template
    /// test's type in angle brackets, a parameterized test's <c>_</c> and the case's number.
    /// </summary>
    /// <param name="rest">What follows the path, at least one character.</param>
    private static bool Case(ReadOnlySpan<char> rest)
        => rest[0] == '<'
            || (rest.StartsWith("/_", StringComparison.Ordinal) && rest.Length > 2)
            || (rest[0] == '_' && rest.Length > 1 && !rest[1..].ContainsAnyExceptInRange('0', '9'));

    /// <summary>
    /// A listing's units by each path a test of the graph's is held by: its whole path (<see cref="Paths"/>), the path before
    /// each place the name of one of a test's cases goes on (<see cref="Cases"/>), and the same of its last part alone, for a
    /// test whose suite's name code makes (<see cref="Lasts"/>, <see cref="LastCases"/>). Each unit is under each key once, in
    /// the listing's order - each unit by itself, however like another it is: the listings of several programs made one may
    /// list the same names. Each key is a slice of the unit's name, never a copy (<see cref="TextSlice"/>): characters linear
    /// in the names' length, however many places a name holds.
    /// </summary>
    private sealed class PathIndex
    {
        private PathIndex(TestListing listing)
        {
            var paths = new List<(TextSlice, TestUnit)>();
            var cases = new List<(TextSlice, TestUnit)>();
            var lasts = new List<(TextSlice, TestUnit)>();
            var lastCases = new List<(TextSlice, TestUnit)>();

            foreach (var unit in listing.Units)
            {
                Work.Step();

                var name = unit.Name;
                var slices = new TextSlices(name);
                var slash = -1;
                var lastBases = new HashSet<TextSlice>();

                paths.Add((slices.Whole, unit));

                for (var at = 0; at < name.Length; at++)
                {
                    if (Case(name.AsSpan(at)))
                    {
                        // Each before a place of its own length, so each once; a last part may be one before another's.
                        cases.Add((slices.Slice(0, at), unit));

                        if (slices.Slice(slash + 1, at) is var lastBase && lastBases.Add(lastBase))
                        {
                            lastCases.Add((lastBase, unit));
                        }
                    }

                    if (name[at] == '/')
                    {
                        slash = at;
                    }
                }

                lasts.Add((slices.Slice(slash + 1, name.Length), unit));
            }

            Paths = Lookup(paths);
            Cases = Lookup(cases);
            Lasts = Lookup(lasts);
            LastCases = Lookup(lastCases);
        }

        /// <summary>Each unit by its whole path.</summary>
        public ILookup<TextSlice, TestUnit> Paths { get; }

        /// <summary>Each unit by the path before each place a case's name goes on.</summary>
        public ILookup<TextSlice, TestUnit> Cases { get; }

        /// <summary>Each unit by its path's last part.</summary>
        public ILookup<TextSlice, TestUnit> Lasts { get; }

        /// <summary>Each unit by the part of its path a case's name goes on from, from the slash before it.</summary>
        public ILookup<TextSlice, TestUnit> LastCases { get; }

        /// <summary>The index of <paramref name="listing"/>.</summary>
        public static PathIndex Of(TestListing listing) => new(listing);

        private static ILookup<TextSlice, TestUnit> Lookup(List<(TextSlice Key, TestUnit Unit)> pairs)
            => pairs.ToLookup(pair => pair.Key, pair => pair.Unit);
    }

    /// <summary>Whether <paramref name="argument"/> gives a parameter only Boost.Test's programs take.</summary>
    /// <param name="argument">The argument.</param>
    private static bool IsOwnOption(string argument)
        => argument.StartsWith("--", StringComparison.Ordinal) && Own.Contains(Named(argument.Split('=', 2)[0]));

    /// <summary>A parameter by the name its help gives it: its dashes and a <c>no_</c> taken off, and <c>-t</c>, the short name of <c>--run_test</c>, read as it.</summary>
    /// <param name="option">The option as it is written, without its value.</param>
    private static string Named(string option)
    {
        if (option == "-t")
        {
            return Filter;
        }

        var name = option.TrimStart('-');

        return name.StartsWith("no_", StringComparison.Ordinal) ? name[3..] : name;
    }

    /// <summary>
    /// The test cases of a listing the whole run runs, as <c>--list_content</c> writes them: a line a unit, a suite one a deeper
    /// line lies under, a test case the last of a branch - an enabled one alone, for a disabled one runs in no whole run and
    /// would run in a shard that named it, and a suite of no enabled case is disabled too. A line that is no unit refuses the
    /// listing.
    /// </summary>
    /// <param name="text">The listing.</param>
    /// <param name="windows">
    /// Whether the program runs on Windows, where each unit is given by the name each of its levels is given there
    /// (<see cref="Levels"/>); elsewhere by its path.
    /// </param>
    private static IReadOnlyList<(TestUnit Unit, string Path)> Units(string text, bool windows)
    {
        var lines = Lines(text);
        var levels = windows ? Levels(lines) : null;
        var suites = new List<(string Name, string Given)>();
        var units = new List<(TestUnit Unit, string Path)>();

        for (var at = 0; at < lines.Count; at++)
        {
            var (depth, name, enabled) = lines[at];

            if (suites.Count > depth)
            {
                suites.RemoveRange(depth, suites.Count - depth);
            }

            var level = (Name: name, Given: levels?[at] ?? name);

            if (at + 1 < lines.Count && lines[at + 1].Depth > depth)
            {
                suites.Add(level);
                continue;
            }

            if (enabled)
            {
                var path = string.Join('/', [.. suites.Select(suite => suite.Name), name]);

                units.Add((new TestUnit(path, [new ListedTest(path, path)]) { Given = string.Join('/', [.. suites.Select(suite => suite.Given), level.Given]) }, path));
            }
        }

        return units;
    }

    /// <summary>
    /// How each unit of <paramref name="lines"/> is named at its level of a path a Windows leg's program is given: a name
    /// within ASCII as it is; one beyond it by the ASCII it begins with and a <c>*</c>, or a <c>*</c> and the ASCII it ends
    /// with, where that matches no other unit beside it - every one under the same suite, a disabled one and a suite among
    /// them - as Boost.Test matches a level with a <c>*</c> at an end, and runs a disabled unit a pattern matches as it runs one
    /// named by its path (1.92.0 on Windows: <c>shop/cr*</c> ran a disabled <c>shop/crate</c> beside <c>shop/crème</c>, and
    /// <c>shop/crème</c> given whole matched nothing in code page 1252). A program there reads its command line in the system's
    /// code page, and Boost.Test matches a name by its bytes, which are UTF-8; ASCII is alike in both. A name no such pattern
    /// chooses alone is given as it is, which a program reads in a code page that is not UTF-8 as another name: its shard is
    /// red. Found in steps linear in the names: the names beside each other in a tree of their characters, and in one of them
    /// read backwards (<see cref="KeyTree"/>).
    /// </summary>
    private static string?[] Levels(List<(int Depth, string Name, bool Enabled)> lines)
    {
        var parents = new int[lines.Count];
        var open = new Stack<int>();
        var beside = new Dictionary<int, (KeyTree Forward, KeyTree Backward)>();

        for (var at = 0; at < lines.Count; at++)
        {
            while (open.Count > lines[at].Depth)
            {
                open.Pop();
            }

            parents[at] = open.Count > 0 ? open.Peek() : -1;

            if (!beside.TryGetValue(parents[at], out var trees))
            {
                beside[parents[at]] = trees = (new KeyTree(), new KeyTree());
            }

            trees.Forward.Add(lines[at].Name);
            trees.Backward.Add(KeyTree.Backwards(lines[at].Name));
            open.Push(at);
        }

        var levels = new string?[lines.Count];

        for (var at = 0; at < lines.Count; at++)
        {
            var name = lines[at].Name;
            var first = name.AsSpan().IndexOfAnyExceptInRange((char)0, (char)0x7F);

            if (first < 0)
            {
                continue;
            }

            var end = name[(name.AsSpan().LastIndexOfAnyExceptInRange((char)0, (char)0x7F) + 1)..];
            var (forward, backward) = beside[parents[at]];

            levels[at] = forward.Count(name.AsSpan(0, first), null) == 1 ? $"{name[..first]}*"
                : backward.Count(KeyTree.Backwards(end), null) == 1 ? $"*{end}"
                : null;
        }

        return levels;
    }

    /// <summary>The lines of a listing <c>--list_content</c> writes, each a unit: its depth under the master suite, its name, and whether it is enabled by default.</summary>
    private static List<(int Depth, string Name, bool Enabled)> Lines(string text)
        => [.. Processes.LineSplitter.LinesOf(text).Where(line => line.Length > 0).Select(Line)];

    private static (int Depth, string Name, bool Enabled) Line(string line)
    {
        var spaces = line.TakeWhile(character => character == ' ').Count();
        var body = line[spaces..];
        var colon = body.IndexOf(": ", StringComparison.Ordinal);
        var head = colon >= 0 ? body[..colon] : body;
        var enabled = head.EndsWith('*');
        var cut = head.LastIndexOf(enabled ? '*' : ' ');

        return spaces % Indent != 0 || cut <= 0
            ? throw Unlisted($"wrote a line of its listing that is no test unit, '{line}'")
            : (spaces / Indent, head[..cut].TrimEnd(), enabled);
    }

    /// <inheritdoc/>
    /// <remarks>Every <c>--run_test</c> taken off, and its log and its report (<see cref="Unreported"/>).</remarks>
    TestCommand? IReadsItsFilter.Unfiltered(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem is null ? tests.Command with { Arguments = words.With([], null, [Filter, .. Reporting]) } : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its test tree whole: every unit as <c>--list_content</c> writes it, and as <c>--list_content=DOT</c> draws it - whether
    /// a unit is a suite, its labels, what it depends on - the two read side by side, for both walk the tree in one order
    /// (read from the source of 1.92.0, the graph not measured). Its units are every test case, those disabled by default
    /// too, for a filter that names one runs it; its <see cref="TestListing.About"/> the tree, a unit an entry.
    /// </remarks>
    async Task<TestListing> IReadsItsFilter.ProgramAsync(SplitTests program, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(program);

        var listed = Lines(await ContentAsync(program, "--list_content", ListName, cancellationToken).ConfigureAwait(false));
        var tree = Tree.Drawn(listed, await ContentAsync(program, "--list_content=DOT", DrawnName, cancellationToken).ConfigureAwait(false));

        return new TestListing(
            [.. Enumerable.Range(0, tree.Count).Where(unit => !tree.Suite[unit]).Select(unit => new TestUnit(tree.Path[unit], [new ListedTest(tree.Path[unit], tree.Path[unit])]) { Given = tree.Path[unit] })],
            tree.Kept());
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Every <c>--run_test</c> of the entry, each apart at its colons, read as Boost.Test reads them and applied to the tree
    /// as it applies them (<c>deduce_run_status</c>): a selector disables every unit first, and it and an enabler (<c>+</c>)
    /// enable the units they name, all below each, the suites above it, and every unit each of those depends on, in turn;
    /// a disabler (<c>!</c>) then disables the units it names and all below them. A path names a unit by its suites' names
    /// and its own, apart at <c>/</c>, each level a list apart at <c>,</c> of names, each <c>*</c>, or with a <c>*</c> at its
    /// start, its end or both; a suite at the path's last level is named whole, and <c>@</c> names each unit of a label not
    /// below another of it. The test cases left enabled are chosen; with no filter, those enabled by default. Not read: a
    /// filter Boost.Test refuses to set up - an empty one - which the entry's own listing refuses too. The master suite's
    /// own labels and dependencies are taken as none: the listing does not draw its labels.
    /// </remarks>
    Func<SplitTests, IReadOnlySet<string>?> IReadsItsFilter.Chooser(SplitTests program, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var tree = Tree.Kept(listing.About);

        return tests =>
        {
            var given = Options.Read(tests.Command.Arguments).Values(Filter);

            return tree is null ? null : given.Count == 0 ? tree.Defaults() : tree.Run(given);
        };
    }

    /// <summary>
    /// A program's test tree, the master suite left out, its units in the order Boost.Test walks them - each suite before
    /// what is below it - each by its parent's place (<c>-1</c> under the master suite), whether it is a suite, whether it is
    /// enabled by default, what it depends on, its name and its labels.
    /// </summary>
    internal sealed class Tree
    {
        private const int Master = -1;

        private readonly int[] _parent;
        private readonly bool[] _enabled;
        private readonly int[][] _dependencies;
        private readonly string[] _name;
        private readonly string[][] _labels;
        private readonly int[] _end;
        private readonly Dictionary<(int Parent, string Name), int> _child = [];
        private readonly Dictionary<int, List<int>> _children = [];
        private readonly Dictionary<string, List<int>> _labelled = new(StringComparer.Ordinal);
        private readonly HashSet<string> _defaults;

        private Tree(int[] parent, bool[] suite, bool[] enabled, int[][] dependencies, string[] name, string[][] labels)
        {
            _parent = parent;
            Suite = suite;
            _enabled = enabled;
            _dependencies = dependencies;
            _name = name;
            _labels = labels;
            Count = parent.Length;
            Path = new string[Count];
            _end = new int[Count];

            var open = new Stack<int>();

            for (var unit = 0; unit < Count; unit++)
            {
                Work.Step();

                while (open.Count > 0 && open.Peek() != parent[unit])
                {
                    _end[open.Pop()] = unit;
                }

                Path[unit] = parent[unit] == Master ? name[unit] : $"{Path[parent[unit]]}/{name[unit]}";
                _child[(parent[unit], name[unit])] = unit;

                if (!_children.TryGetValue(parent[unit], out var siblings))
                {
                    _children[parent[unit]] = siblings = [];
                }

                siblings.Add(unit);
                open.Push(unit);

                // A unit of a label is named by it where no unit above it is of it.
                foreach (var label in labels[unit].Distinct(StringComparer.Ordinal))
                {
                    if (!Above(unit).Any(above => labels[above].Contains(label, StringComparer.Ordinal)))
                    {
                        if (!_labelled.TryGetValue(label, out var tops))
                        {
                            _labelled[label] = tops = [];
                        }

                        tops.Add(unit);
                    }
                }
            }

            while (open.Count > 0)
            {
                _end[open.Pop()] = Count;
            }

            _defaults = Enumerable.Range(0, Count).Where(unit => !suite[unit] && enabled[unit]).Select(unit => Path[unit]).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>How many units it holds.</summary>
        public int Count { get; }

        /// <summary>Whether each unit is a suite.</summary>
        public bool[] Suite { get; }

        /// <summary>Each unit's path, as a shard gives it and a listing names it.</summary>
        public string[] Path { get; }

        /// <summary>
        /// The tree of a listing written and of one drawn as a graph, read side by side: each unit's depth, name and default
        /// status from the first, whether it is a suite, its labels and its dependencies from the second, which must agree
        /// with the first unit for unit.
        /// </summary>
        /// <param name="listed">The units <c>--list_content</c> wrote.</param>
        /// <param name="drawn">The graph <c>--list_content=DOT</c> drew.</param>
        public static Tree Drawn(IReadOnlyList<(int Depth, string Name, bool Enabled)> listed, string drawn)
        {
            var parent = new List<int>();
            var suite = new List<bool>();
            var labels = new List<string[]>();
            var places = new Dictionary<string, int>(StringComparer.Ordinal);
            var dependencies = new List<(string Unit, string On)>();
            var open = new Stack<int>();
            int? last = null;

            foreach (var line in Processes.LineSplitter.LinesOf(drawn).Where(line => line.Length > 0))
            {
                Work.Step();

                if (line.StartsWith("digraph ", StringComparison.Ordinal))
                {
                    continue;
                }

                if (line == "{")
                {
                    if (last is not { } opened)
                    {
                        throw Unlisted("drew a suite of no unit in its graph");
                    }

                    if (opened != Master)
                    {
                        suite[opened] = true;
                    }

                    open.Push(opened);
                    continue;
                }

                if (line == "}")
                {
                    open.TryPop(out _);
                    continue;
                }

                var bracket = line.IndexOf('[', StringComparison.Ordinal);
                var arrow = line.IndexOf(" -> ", StringComparison.Ordinal);

                if (!line.StartsWith("tu", StringComparison.Ordinal) || (bracket < 0 && arrow < 0))
                {
                    throw Unlisted($"drew a line of its graph that is no test unit, '{line}'");
                }

                if (arrow > 0 && (bracket < 0 || arrow < bracket))
                {
                    if (line.EndsWith(Depends, StringComparison.Ordinal))
                    {
                        dependencies.Add((line[..arrow], line[(arrow + 4)..^Depends.Length]));
                    }

                    continue;
                }

                if (open.Count == 0)
                {
                    places[line[..bracket]] = Master;
                    last = Master;
                    continue;
                }

                var at = line.LastIndexOf(Labelled, StringComparison.Ordinal);
                var said = at >= 0 && line.EndsWith("\"];", StringComparison.Ordinal) ? line[(at + Labelled.Length)..^3] : string.Empty;

                last = places[line[..bracket]] = parent.Count;
                parent.Add(open.Peek());
                suite.Add(false);
                labels.Add(said.StartsWith(" @", StringComparison.Ordinal) ? said[2..].Split(" @") : []);

                var index = parent.Count - 1;

                if (index >= listed.Count
                    || listed[index].Depth != open.Count - 1
                    || listed[index].Enabled != line.Contains(",color=green,", StringComparison.Ordinal))
                {
                    throw Unlisted("drew a graph of its tests that is not the tree it listed");
                }
            }

            if (parent.Count != listed.Count)
            {
                throw Unlisted("drew a graph of its tests that is not the tree it listed");
            }

            var depends = Enumerable.Range(0, parent.Count).Select(_ => new List<int>()).ToArray();

            foreach (var (unit, on) in dependencies)
            {
                if (!places.TryGetValue(unit, out var dependent) || !places.TryGetValue(on, out var needed))
                {
                    throw Unlisted($"drew a dependency of a unit it drew none of, '{unit} -> {on}'");
                }

                if (dependent != Master && needed != Master)
                {
                    depends[dependent].Add(needed);
                }
            }

            return new Tree([.. parent], [.. suite], [.. listed.Select(unit => unit.Enabled)], [.. depends.Select(on => on.ToArray())], [.. listed.Select(unit => unit.Name)], [.. labels]);
        }

        /// <summary>
        /// The tree a listing keeps (<see cref="Kept()"/>), a unit an entry; null where they are not such entries, as of a
        /// listing made otherwise.
        /// </summary>
        /// <param name="about">The listing's <see cref="TestListing.About"/>.</param>
        public static Tree? Kept(IReadOnlyList<string> about)
        {
            var parent = new int[about.Count];
            var suite = new bool[about.Count];
            var enabled = new bool[about.Count];
            var dependencies = new int[about.Count][];
            var name = new string[about.Count];
            var labels = new string[about.Count][];

            for (var unit = 0; unit < about.Count; unit++)
            {
                var lines = about[unit].Split('\n');
                var words = lines[0].Split(' ');

                if (lines.Length < 2 || words.Length < 3 || !int.TryParse(words[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parent[unit])
                    || parent[unit] < Master || parent[unit] >= unit || words[1] is not ("s" or "c") || words[2] is not ("e" or "d"))
                {
                    return null;
                }

                (suite[unit], enabled[unit], name[unit], labels[unit]) = (words[1] == "s", words[2] == "e", lines[1], lines[2..]);
                dependencies[unit] = new int[words.Length - 3];

                for (var at = 3; at < words.Length; at++)
                {
                    if (!int.TryParse(words[at], NumberStyles.None, CultureInfo.InvariantCulture, out dependencies[unit][at - 3]) || dependencies[unit][at - 3] >= about.Count)
                    {
                        return null;
                    }
                }
            }

            return new Tree(parent, suite, enabled, dependencies, name, labels);
        }

        /// <summary>The tree as a listing keeps it in its <see cref="TestListing.About"/>, a unit an entry: its place's numbers, a line's end, its name, and a line for each label.</summary>
        public IReadOnlyList<string> Kept()
            => [.. Enumerable.Range(0, Count).Select(unit =>
                $"{_parent[unit].ToString(CultureInfo.InvariantCulture)} {(Suite[unit] ? 's' : 'c')} {(_enabled[unit] ? 'e' : 'd')}"
                + string.Concat(_dependencies[unit].Select(on => $" {on.ToString(CultureInfo.InvariantCulture)}"))
                + $"\n{_name[unit]}"
                + string.Concat(_labels[unit].Select(label => $"\n{label}")))];

        /// <summary>The paths of the test cases enabled by default, found once.</summary>
        public IReadOnlySet<string> Defaults() => _defaults;

        /// <summary>
        /// The paths of the test cases <paramref name="filters"/> leave enabled, as Boost.Test's <c>deduce_run_status</c> leaves
        /// them; null where it would refuse a filter as it sets up.
        /// </summary>
        /// <param name="filters">The values of every <c>--run_test</c>.</param>
        public IReadOnlySet<string>? Run(IReadOnlyList<string> filters)
        {
            var enable = new List<int>();
            var disable = new List<int>();
            var selector = false;

            foreach (var filter in filters)
            {
                if (filter.Length == 0)
                {
                    return null;
                }

                foreach (var token in filter.Split(':', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kind = token[0] is '!' or '+' ? token[0] : ' ';
                    var named = kind == ' ' ? token : token[1..];

                    if (named.Length == 0)
                    {
                        return null;
                    }

                    selector |= kind == ' ';

                    var into = kind == '!' ? disable : enable;

                    if (named[0] == '@')
                    {
                        into.AddRange(_labelled.GetValueOrDefault(named[1..]) ?? []);
                    }
                    else
                    {
                        Named(named, into);
                    }
                }
            }

            // Each unit whose status the filters changed; any other keeps its first: disabled under a selector, else its default.
            var changed = new Dictionary<int, bool>();

            while (enable.Count > 0)
            {
                var unit = enable[^1];

                enable.RemoveAt(enable.Count - 1);

                if (Enabled(unit))
                {
                    continue;
                }

                for (var below = unit == Master ? 0 : unit; below < (unit == Master ? Count : _end[unit]); below++)
                {
                    Enable(below);
                }

                if (unit == Master)
                {
                    changed[Master] = true;
                }

                for (var above = unit == Master ? Master : _parent[unit]; above != Master; above = _parent[above])
                {
                    Enable(above);
                }
            }

            while (disable.Count > 0)
            {
                var unit = disable[^1];

                disable.RemoveAt(disable.Count - 1);

                if (!Enabled(unit))
                {
                    continue;
                }

                for (var below = unit == Master ? 0 : unit; below < (unit == Master ? Count : _end[unit]); below++)
                {
                    Work.Step();
                    changed[below] = false;
                }

                if (unit == Master)
                {
                    changed[Master] = false;
                }
            }

            return (selector ? changed.Where(unit => unit.Value).Select(unit => unit.Key) : Enumerable.Range(0, Count).Where(Enabled))
                .Where(unit => unit != Master && !Suite[unit] && Enabled(unit))
                .Select(unit => Path[unit])
                .ToHashSet(StringComparer.Ordinal);

            bool Enabled(int unit) => changed.TryGetValue(unit, out var now) ? now : !selector && (unit == Master ? _defaults.Count > 0 : _enabled[unit]);

            // A unit enabled, and each it depends on that is not, to be enabled in turn.
            void Enable(int unit)
            {
                Work.Step();
                changed[unit] = true;
                enable.AddRange(_dependencies[unit].Where(on => !Enabled(on)));
            }
        }

        /// <summary>
        /// The units a path names, as Boost.Test's <c>name_filter</c> finds them: from the master suite down, each level's
        /// names matched against the units of the one above, a suite at the last level named whole, a test case only there;
        /// a level of whole names asks only those, and the master suite is named by a path of no level.
        /// </summary>
        private void Named(string path, List<int> into)
        {
            var levels = path.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(level => level.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Component.Of).ToList())
                .ToList();

            if (levels.Count == 0)
            {
                into.Add(Master);
                return;
            }

            Walk(Master, 1);

            void Walk(int suite, int depth)
            {
                var components = levels[depth - 1];
                var units = components.TrueForAll(component => component.Whole)
                    ? components.Select(component => _child.TryGetValue((suite, component.Name), out var unit) ? unit : (int?)null).OfType<int>().Distinct()
                    : _children.GetValueOrDefault(suite) ?? [];

                foreach (var unit in units)
                {
                    Work.Step();

                    if (!components.Exists(component => component.Passes(_name[unit])))
                    {
                        continue;
                    }

                    if (Suite[unit])
                    {
                        if (depth < levels.Count)
                        {
                            Walk(unit, depth + 1);
                        }
                        else
                        {
                            into.Add(unit);
                        }
                    }
                    else if (depth == levels.Count)
                    {
                        into.Add(unit);
                    }
                }
            }
        }

        /// <summary>The units above <paramref name="unit"/>, nearest first, the master suite left out.</summary>
        private IEnumerable<int> Above(int unit)
        {
            for (var above = _parent[unit]; above != Master; above = _parent[above])
            {
                yield return above;
            }
        }
    }

    /// <summary>
    /// One name of a level of a path, as Boost.Test's <c>name_filter::component</c> reads it: <c>*</c> any name; a <c>*</c>
    /// at both ends, one that holds what is between; at its start, one that ends with the rest; at its end, one that begins
    /// with what is before it; else the name whole.
    /// </summary>
    /// <param name="Name">What is matched, its stars taken off.</param>
    /// <param name="AtStart">Whether a star is at its start.</param>
    /// <param name="AtEnd">Whether a star is at its end.</param>
    internal sealed record Component(string Name, bool AtStart, bool AtEnd)
    {
        /// <summary>Whether it is a name whole, which no other matches.</summary>
        public bool Whole => !AtStart && !AtEnd;

        /// <summary>Reads one name of a level.</summary>
        /// <param name="name">The name as the filter gives it.</param>
        public static Component Of(string name)
            => name == "*" ? new(string.Empty, true, true)
                : name.Length > 1 && name[0] == '*' && name[^1] == '*' ? new(name[1..^1], true, true)
                : name[0] == '*' ? new(name[1..], true, false)
                : name[^1] == '*' ? new(name[..^1], false, true)
                : new(name, false, false);

        /// <summary>Whether it passes a unit of <paramref name="name"/>.</summary>
        /// <param name="name">A unit's name.</param>
        public bool Passes(string name) => (AtStart, AtEnd) switch
        {
            (true, true) => name.Contains(Name, StringComparison.Ordinal),
            (true, false) => name.EndsWith(Name, StringComparison.Ordinal),
            (false, true) => name.StartsWith(Name, StringComparison.Ordinal),
            _ => name == Name,
        };
    }

    /// <summary>Boost.Test's own rule for a test unit's name, so a path the graph gives is spelled as the runner spells it.</summary>
    /// <param name="name">The name as it was written.</param>
    internal static string Normal(string name)
    {
        var trimmed = name.StartsWith('&') ? name[1..] : name;

        return string.Concat(trimmed.Trim().Select(character => Replaced.Contains(character) ? '_' : character));
    }

    /// <summary><paramref name="run"/>, of what <paramref name="chosen"/> chooses, with its XML report below its own results directory in place of any report its command names.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="run">The run, made as any is.</param>
    /// <param name="chosen">The paths, joined as the filter takes them.</param>
    private static ShardRun Reported(SplitTests tests, ShardRun run, string chosen)
    {
        var words = Options.Read(run.Command.Arguments);
        var report = Path.Combine(run.Results, ReportName);

        return run with
        {
            Command = run.Command with
            {
                Arguments = words.With(
                    [$"--{Filter}={chosen}", "--report_format=XML", "--report_level=detailed", $"--report_sink={report}"],
                    null,
                    Filter,
                    "report_format",
                    "report_level",
                    "report_sink"),
            },
            Report = ShardReports.At(tests, report),
        };
    }
}
