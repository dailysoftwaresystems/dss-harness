using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A Boost.Test program's tests in shards, each test case a unit, by its path from the master suite: listed by its
/// <c>--list_content</c>, given by their paths through <c>--run_test=</c>, and read back from its XML report. It is known
/// by the options only Boost.Test's programs take (<see cref="Own"/>).
/// </summary>
/// <remarks>
/// <para>
/// Measured with Boost.Test 1.92.0, header-only, on MSVC 14.52 (<c>fixtures/shards/boost</c>). The listing is written to the
/// results reporter's stream, so <c>--report_sink=</c> has it in a file: a line a test unit, four spaces of indentation a
/// suite, the master suite left out, a star after a unit enabled by default and a blank after a disabled one, and a
/// description after a colon where one is given. A data test is a suite named for the test holding a case a sample, named
/// by its index (<c>prices/_0</c>); a template test's cases carry their type (<c>sizes&lt;int&gt;</c>). A test case is a line
/// no line lies deeper under; an empty suite reads as one.
/// </para>
/// <para>
/// Boost itself changes every test unit's name: a leading <c>&amp;</c> is dropped, the blanks at its ends are cut, and each
/// of <c>: * @ + ! / ,</c> becomes an underscore, so a path is always expressible and the strategy normalizes what the
/// graph lists the same way. Of several <c>--run_test=</c> the tests of all run, and a colon separates alternatives in one;
/// the shard's is the only one on its command line. A disabled unit named by its path RUNS, so a unit the listing shows as
/// disabled is never dealt. A suite named alone selects nothing. A run that selects nothing, or names a disabled unit,
/// ends with 200 (<see cref="NoTests"/>); a failure with 201.
/// </para>
/// <para>
/// The read-back is the XML report (<c>--report_format=XML --report_level=detailed</c>), which names each unit that ran once
/// under its suites and leaves the others in the counts alone; the JUnit log names every unit of the program, the ones not
/// run too, and changes names further, so it is not read.
/// </para>
/// </remarks>
public sealed class BoostTestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "boost-report.xml";

    /// <summary>What a listing is written to, below its results directory.</summary>
    private const string ListName = "boost-list.txt";

    /// <summary>How many spaces of indentation a suite lies under the one around it.</summary>
    private const int Indent = 4;

    private const string Filter = "run_test";
    private const string Environment = "BOOST_TEST_";

    /// <summary>What Boost.Test replaces by an underscore in every test unit's name.</summary>
    private const string Replaced = ":*@+!/,";

    private const string Waits = "with which it does not end";

    /// <summary>The parameters only a Boost.Test program takes, as its help names them; a boolean one may be written <c>no_</c> too. The names every program may take (<c>--help</c>, <c>--version</c>) are left out: they tell nothing.</summary>
    private static readonly IReadOnlySet<string> Own = RunnerOptions.Set(
        "auto_start_dbg break_exec_path build_info catch_system_errors color_output detect_fp_exceptions detect_memory_leaks "
        + "list_content list_labels log_format log_level log_sink logger output_format random report_format report_level "
        + "report_memory_leaks_to report_sink result_code run_test save_pattern show_progress usage use_alt_stack "
        + "wait_for_debugger");

    private static readonly RunnerOptions Options = new()
    {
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
        ["logger"] = "with which it names the log and the report together, and each shard is given a report of its own",
        ["output_format"] = "with which it names the log and the report together, and each shard is given a report of its own",
    };

    /// <summary>The environment variables Boost.Test reads as its options, which each shard would inherit over its own.</summary>
    private static readonly string[] Environments =
    [
        $"{Environment}RUN_FILTERS", $"{Environment}LIST_CONTENT", $"{Environment}LIST_LABELS", $"{Environment}LOG_LEVEL",
        $"{Environment}LOG_FORMAT", $"{Environment}LOG_SINK", $"{Environment}LOGGER", $"{Environment}OUTPUT_FORMAT",
        $"{Environment}REPORT_FORMAT", $"{Environment}REPORT_LEVEL", $"{Environment}REPORT_SINK", $"{Environment}RESULT_CODE",
        $"{Environment}RANDOM", $"{Environment}SAVE_PATTERN",
    ];

    /// <inheritdoc/>
    public string Runner => "Boost.Test";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Boost];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("Boost.Test reads a name as a path of suites and cases, which names every case below a suite and may hold wildcards, lists and labels, and this build does not read it so");

    /// <inheritdoc/>
    public int? NoTests => 200;

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return OwnProgram.Takes(tests, IsOwn);
    }

    /// <inheritdoc/>
    /// <remarks>None: Boost.Test's tests are a program of their own, known by an option only its programs take, whatever it is called.</remarks>
    public bool Reads(string program) => false;

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (words.Values(Filter).FirstOrDefault(value => value.IndexOfAny(['@', '!']) >= 0) is { } byOther
                ? $"its args give '{Filter}' as '{byOther}', which chooses by label or excludes a unit, and each shard is given whole paths"
                : null)
            ?? (Environments.FirstOrDefault(variable => tests.Variable(variable) is { Length: > 0 }) is { } set
                ? $"its environment sets {set}, which each shard would read over the report and the choice it is given: unset it, or give the option in args"
                : null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(tests.Command.Arguments);
        var list = Path.Combine(tests.Results, ListName);

        tests.Files.DeleteFile(list);

        var answer = await tests.Ask(
            tests.Command with { Arguments = words.With(["--list_content", $"--report_sink={list}"], null, Filter, "report_sink") },
            cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Files.FileExists(list))
        {
            throw Unlisted($"did not list its tests as --list_content writes them: {answer.Said}");
        }

        var units = Units(tests.Files.ReadAllText(list));

        return new TestListing([.. units.Select(unit => unit.Unit)], [.. units.Select(unit => unit.Path)])
        {
            MayBeGone = "a unit Boost.Test disables is listed, and runs where it is named by its path",
        };

        static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"Boost.Test {why}. No test was run.");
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
            unit => unit.Given!,
            GivenText.RoomOf(tests.Command),
            paths => Reported(tests, next(), string.Join(':', paths)),
            path => path.Length + 1);
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return [test.Name];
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

        // What it was given is its own --run_test, the only one on its line, by its colon.
        var given = Options.Read(run.Command.Arguments).Values(Filter).SelectMany(value => value.Split(':')).ToHashSet(StringComparer.Ordinal);
        var listed = listing.Units.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
        var others = new SortedSet<string>(StringComparer.Ordinal);

        try
        {
            ResultFiles.ReadTests(() => UnfollowedFiles.OpenRead(tests.Files, run.Results, report), test =>
            {
                if (test.Ran && listed.Contains(test.Name) && !given.Contains(test.Name))
                {
                    others.Add(test.Name);
                }
            });
        }
        catch (Exception ex) when (ex is LinkOnTheWayException or IOException or UnauthorizedAccessException or NotSupportedException)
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
    private static bool IsOwn(string argument)
        => argument.StartsWith("--", StringComparison.Ordinal) && Own.Contains(Named(argument.Split('=', 2)[0]));

    /// <summary>A parameter by the name its help gives it: its dashes and a <c>no_</c> taken off.</summary>
    /// <param name="option">The option as it is written, without its value.</param>
    private static string Named(string option)
    {
        var name = option.TrimStart('-');

        return name.StartsWith("no_", StringComparison.Ordinal) ? name[3..] : name;
    }

    /// <summary>
    /// The test units of a listing, as <c>--list_content</c> writes them: a line a unit, a suite one a deeper line lies
    /// under, a test case the last of a branch. A line that is no unit refuses the listing.
    /// </summary>
    /// <param name="text">The listing.</param>
    private static IReadOnlyList<(TestUnit Unit, string Path)> Units(string text)
    {
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).Select(Line).ToList();
        var suites = new List<string>();
        var units = new List<(TestUnit Unit, string Path)>();

        for (var at = 0; at < lines.Count; at++)
        {
            var (depth, name, enabled) = lines[at];

            if (suites.Count > depth)
            {
                suites.RemoveRange(depth, suites.Count - depth);
            }

            var path = string.Join('/', [.. suites, name]);

            if (at + 1 < lines.Count && lines[at + 1].Depth > depth)
            {
                suites.Add(name);
                continue;
            }

            units.Add((new TestUnit(path, [new ListedTest(path, path) { Off = !enabled }]) { Given = path }, path));
        }

        return units;

        static (int Depth, string Name, bool Enabled) Line(string line)
        {
            var spaces = line.TakeWhile(character => character == ' ').Count();
            var body = line[spaces..];
            var colon = body.IndexOf(": ", StringComparison.Ordinal);
            var head = colon >= 0 ? body[..colon] : body;
            var enabled = head.EndsWith('*');
            var cut = head.LastIndexOf(enabled ? '*' : ' ');

            if (spaces % Indent != 0 || cut <= 0)
            {
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"Boost.Test wrote a line of its listing that is no test unit, '{line}'. No test was run.");
            }

            return (spaces / Indent, head[..cut].TrimEnd(), enabled);
        }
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
