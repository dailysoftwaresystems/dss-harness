using System.Text.RegularExpressions;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// pytest's tests in shards, each node id a unit: listed by its <c>--collect-only</c> at the verbosity that prints a node
/// id a line, given by their node ids on the command line, and read back from its JUnit report, whose class and name pytest
/// makes of each node id. It is known by <c>pytest</c> started itself or through <c>python -m pytest</c>.
/// </summary>
/// <remarks>
/// <para>
/// Measured with pytest 9.2.0 on Python 3.14.3 (<c>fixtures/shards/pytest</c>). The listing prints a node id a line, from
/// pytest's root directory - a function's <c>path::name</c>, a method's <c>path::Class::name</c>, a parameterized one's with
/// its id in brackets - and ends with a warnings summary where there are warnings and a count. It is asked with
/// <c>--verbosity=-1</c> last, which sets what any <c>-q</c> or <c>-v</c> before it - the command's own, or its configuration's
/// <c>addopts</c> - would count. pytest prints its collection by its configuration's <c>verbosity_test_cases</c> where that
/// sets one, over the verbosity (read in its source): a tree, or a count of each file, with no node id. A listing that ended
/// well and named none is so asked again, with <c>--override-ini=verbosity_test_cases=-1</c> last, which pytest reads over
/// the configuration's and every override before it; one that names none still is refused. A node id given as an argument selects exactly
/// that test, in every form its id takes, read from where pytest starts: one whose file is not below there - a root directory
/// above it - would be found by no shard, and the listing is refused; one pytest does not know is a usage error (4), and a
/// run or a listing that collects nothing ends 5 (<see cref="NoTests"/>). <c>-k</c>, <c>-m</c>, <c>--ignore</c> and
/// <c>--deselect</c> narrow the collection, and the listing is made with them; the command's own positional arguments, where
/// they are node ids, would narrow it in a way a shard's ids replace, and are refused. A nested class is not collected. The
/// listing's output is asked for in UTF-8 (<c>PYTHONIOENCODING</c>), whatever the system's own encoding is.
/// </para>
/// <para>
/// pytest names each test of its JUnit report by its node id, whatever family it writes (<c>mangle_test_address</c>): its
/// file's path with dots and without <c>.py</c>, then its classes, is the class, and the rest - the name and its brackets - the
/// name. So each listed test is named so, and a reported one is told its unit by that alone, whichever file declares the
/// function - a base class's in another module as much as its own. Each pytest empties its <c>--basetemp</c> as it starts, so
/// each shard is given one of its own beside its results directory, last on its line, which pytest reads over any the
/// command, its configuration's <c>addopts</c> or <c>PYTEST_ADDOPTS</c> gives: none is emptied under the shards beside it. A
/// run leaves <c>.pytest_cache/</c> below where it starts, as the whole run would.
/// </para>
/// </remarks>
public sealed class PytestShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "pytest-junit.xml";

    private const string Program = "pytest";

    private const string Module = "-m";

    private const string Report = "--junitxml";
    private const string Alternative = "--junit-xml";
    private const string Separator = "::";

    /// <summary>
    /// The directory every pytest empties as it starts and its tests' temporary paths are made in: each shard is given one of
    /// its own, last on its line, so that none the command, its configuration's <c>addopts</c> or <c>PYTEST_ADDOPTS</c> gives
    /// is emptied under the shards beside it.
    /// </summary>
    private const string BaseTemp = "--basetemp";

    /// <summary>What is beside a shard's results directory that is its own <see cref="BaseTemp"/>.</summary>
    private const string BaseTempEnding = ".basetemp";

    /// <summary>
    /// The configuration's key pytest reads over <c>--verbosity</c> for how it prints its collection
    /// (<c>Config.get_verbosity(VERBOSITY_TEST_CASES)</c> in <c>_printcollecteditems</c>, read in 9.2.0's source).
    /// </summary>
    private const string TestCasesVerbosity = "verbosity_test_cases";

    /// <summary>What has Python write its output in UTF-8, whatever the system's encoding is.</summary>
    private const string OutputEncoding = "PYTHONIOENCODING";

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set(
            "--maxfail --pdbcls --capture --cache-show --lfnf --last-failed-no-failures --durations --durations-min --verbosity -r --report-chars "
            + "--tb --show-capture --color --code-highlight --pastebin --junitxml --junit-xml --junitprefix --junit-prefix -W --pythonwarnings "
            + "--max-warnings --ignore --ignore-glob --deselect --confcutdir --import-mode --doctest-report --doctest-glob -c --config-file "
            + "--rootdir --basetemp --debug -o --override-ini --assert --log-level --log-format --log-date-format --log-cli-level "
            + "--log-cli-format --log-cli-date-format --log-file --log-file-mode --log-file-level --log-file-format --log-file-date-format "
            + "--log-auto-indent --log-disable -k -m -n --numprocesses --dist --maxprocesses --rsyncdir -p"),
        Flags = RunnerOptions.Set(
            "-x --exitfirst --strict-config --strict-markers --strict --fixtures --funcargs --fixtures-per-test --pdb --trace --runxfail --lf "
            + "--last-failed --ff --failed-first --nf --new-first --cache-clear --sw --stepwise --sw-skip --stepwise-skip --sw-reset "
            + "--stepwise-reset -v --verbose --no-header --no-summary --no-fold-skipped --force-short-summary -q --quiet --disable-warnings "
            + "--disable-pytest-warnings -l --showlocals --no-showlocals --xfail-tb --full-trace -V --version -h --help --collect-only --co "
            + "--pyargs --noconftest --keep-duplicates --collect-in-virtualenv --continue-on-collection-errors --doctest-modules "
            + "--doctest-ignore-import-errors --doctest-continue-on-failure --disable-plugin-autoload --trace-config --setup-only "
            + "--setup-show --setup-plan --no-cov"),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["-x"] = Stops,
        ["--exitfirst"] = Stops,
        ["--maxfail"] = Stops,
        ["--lf"] = Cache,
        ["--last-failed"] = Cache,
        ["--ff"] = Cache,
        ["--failed-first"] = Cache,
        ["--nf"] = Cache,
        ["--new-first"] = Cache,
        ["--sw"] = Cache,
        ["--stepwise"] = Cache,
        ["--sw-skip"] = Cache,
        ["--stepwise-skip"] = Cache,
        ["--sw-reset"] = Cache,
        ["--stepwise-reset"] = Cache,
        ["--lfnf"] = Cache,
        ["--last-failed-no-failures"] = Cache,
        ["--pdb"] = Waits,
        ["--trace"] = Waits,
        ["--pdbcls"] = Waits,
        ["--collect-only"] = "with which it collects its tests and runs none",
        ["--co"] = "with which it collects its tests and runs none",
        ["--setup-only"] = "with which it sets its fixtures up and runs no test",
        ["--setup-plan"] = "with which it prints its plan and runs no test",
        ["--fixtures"] = "with which it lists its fixtures and runs no test",
        ["--funcargs"] = "with which it lists its fixtures and runs no test",
        ["--fixtures-per-test"] = "with which it lists its fixtures and runs no test",
        ["--markers"] = "with which it lists its markers and runs no test",
        ["-V"] = "with which it prints its version and runs no test",
        ["--version"] = "with which it prints its version and runs no test",
        ["-h"] = "with which it prints its help and runs no test",
        ["--help"] = "with which it prints its help and runs no test",
        ["--pastebin"] = "with which it sends its results to a pastebin service, and a leg's tests reach no network",
        [Report] = "with which it writes a report where each shard would write over the others': each shard names its own",
        [Alternative] = "with which it writes a report where each shard would write over the others': each shard names its own",
        ["--junitprefix"] = "with which it changes the names its report gives tests, by which each shard is held to what it was dealt",
        ["--junit-prefix"] = "with which it changes the names its report gives tests, by which each shard is held to what it was dealt",
        ["-n"] = Workers,
        ["--numprocesses"] = Workers,
        ["--dist"] = Workers,
        ["--maxprocesses"] = Workers,
    };

    private const string Stops = "with which it stops before its last test, and a shard would report fewer than it was dealt";
    private const string Cache = "with which it chooses its tests from its cache of the last run, and each shard would write that cache over the others'";
    private const string Waits = "with which it waits for a person";
    private const string Workers = "with which it runs its tests in processes of its own, and a shard's report is one process's";

    /// <inheritdoc/>
    public string Runner => "pytest";

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Pytest, Codebase.CodeTestFrameworks.Unittest];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    /// <remarks>
    /// The options that have pytest read another configuration or root than the one above each file (<c>-c</c>,
    /// <c>--config-file</c>, <c>--rootdir</c>), load a plugin (<c>-p</c>), or name its tests by a rule of its own
    /// (<c>-o</c>, <c>--override-ini</c> of <c>python_files</c>, <c>python_classes</c> or <c>python_functions</c>).
    /// </remarks>
    public IReadOnlyList<string> CollectsBy(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return [.. Options.Read(StartOf(tests.Command)!.Own).Options
            .Where(option => option.Name is "-c" or "--config-file" or "--rootdir" or "-p"
                || (option.Name is "-o" or "--override-ini" && option.Values.Any(value => value.Split('=')[0].Trim() is "python_files" or "python_classes" or "python_functions")))
            .Select(option => string.Join(' ', option.Arguments))];
    }

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("pytest reads a name as a node id, a path or a keyword expression, as its filter option says, which is not read here");

    /// <inheritdoc/>
    public int? NoTests => 5;

    /// <inheritdoc/>
    /// <remarks>
    /// pytest's own exit codes (its <c>ExitCode</c>): 1 alone says tests it ran failed; 5 was measured (<see cref="NoTests"/>).
    /// A plugin may end a run beside its tests, so a run is its red tests' alone only where its own header names none it ran
    /// with: its line of them, after the line of its platform and versions, absent or empty (<see cref="Header"/>). One whose
    /// header is not in its output - <c>-q</c> and <c>--no-header</c> leave it out - is not read.
    /// </remarks>
    public string? Tells => "its exit code 1, which pytest ends with where tests it collected and ran failed - and with none of its other codes: 2 where its run was interrupted, 3 at an internal error, 4 at a usage error, 5 where it collected no test - where the header its run prints names no plugin it ran with";

    /// <inheritdoc/>
    /// <remarks>Its failure is its red tests' alone where pytest ended 1 and its header names no plugin (<see cref="Tells"/>); anything else says why not.</remarks>
    public string? Beyond(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.ExitCode != 1)
        {
            return ended.ExitCode switch
            {
                0 => "pytest ended 0, which it ends with where no test it ran failed, so what failed its run is none of its tests",
                2 => "pytest ended 2, which it ends with where its run was interrupted",
                3 => "pytest ended 3, which it ends with at an internal error",
                4 => "pytest ended 4, which it ends with at a usage error",
                5 => "pytest ended 5, which it ends with where it collected no test",
                null => "pytest ended otherwise than with a code of its own",
                { } code => $"pytest ended {code.ToString(System.Globalization.CultureInfo.InvariantCulture)}, none of the codes it ends with of its own",
            };
        }

        IReadOnlyList<string>? header;

        try
        {
            header = Header(ended.Output);
        }
        catch (Execution.PhaseOutputUnreadException ex)
        {
            return $"its output could not be read, so which plugins it ran with is not read: {ex.Message.TrimEnd('.')}";
        }

        return header is null
            ? "its output shows no header of pytest's - -q and --no-header leave it out - so which plugins it ran with is not read"
            : header.FirstOrDefault(line => line.StartsWith(PluginsLine, StringComparison.Ordinal)) is { } plugins && plugins[PluginsLine.Length..].Trim() is { Length: > 0 } names
                ? $"its header names the plugins it ran with, {names}, any of which may end its run beside its tests"
                : null;
    }

    /// <summary>The line pytest begins the header of its session with.</summary>
    private static readonly Regex SessionStarts = LinearRegex.Compile(@"^=+ test session starts =+$");

    /// <summary>The line of its header that says its platform and its versions, which <c>--no-header</c> leaves out, and its first.</summary>
    private static readonly Regex PlatformLine = LinearRegex.Compile(@"^platform \S+ -- Python \S+, pytest-");

    /// <summary>What the line of its header that names the plugins it ran with begins with.</summary>
    private const string PluginsLine = "plugins:";

    /// <summary>
    /// The lines of the header pytest printed of its session in <paramref name="output"/>, the first its platform's: those
    /// after the line that begins it, up to the first that says what it collects or is empty; <see langword="null"/> where
    /// the output holds none, or one without its platform's line.
    /// </summary>
    /// <exception cref="Execution.PhaseOutputUnreadException">The output could not be read.</exception>
    private static List<string>? Header(Execution.PhaseOutput output)
    {
        var header = output.Lines()
            .Select(line => line.TrimEnd())
            .SkipWhile(line => !SessionStarts.IsMatch(line))
            .Skip(1)
            .TakeWhile(line => line.Length > 0 && !line.StartsWith("collect", StringComparison.Ordinal))
            .ToList();

        return header is [var first, ..] && PlatformLine.IsMatch(first) ? header : null;
    }

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return StartOf(tests.Command) is not null;
    }

    /// <inheritdoc/>
    /// <remarks>pytest's own program, and Python, which starts it as a module (<see cref="PythonStart.Reads"/>).</remarks>
    public bool Reads(string program) => string.Equals(program, Program, StringComparison.OrdinalIgnoreCase) || PythonStart.Reads(program);

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;
        var words = Options.Read(start.Own);

        return start.Problem
            ?? words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (words.Targets.FirstOrDefault(target => target.Contains(Separator, StringComparison.Ordinal)) is { } node
                ? $"its args choose tests by node id, '{node}', and a shard is given node ids in place of the command's own: give a directory or a file"
                : null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;
        var environment = new Dictionary<string, string>(tests.Command.Environment, StringComparer.OrdinalIgnoreCase) { [OutputEncoding] = "utf-8" };
        var (answer, ids) = await ListedAsync([]).ConfigureAwait(false);

        // A configuration that sets verbosity_test_cases has pytest print its collection by that, over --verbosity: a tree, or a
        // count of each file. It is then asked again with the key set where it reads it, last of its overrides.
        if (answer.ExitCode == 0 && ids.Count == 0)
        {
            (answer, ids) = await ListedAsync([$"--override-ini={TestCasesVerbosity}=-1"]).ConfigureAwait(false);
        }

        if (answer.ExitCode == NoTests && ids.Count == 0)
        {
            return new TestListing([]);
        }

        if (answer.ExitCode != 0 || ids.Count == 0)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"pytest did not list the tests it collected: {answer.Said}. No test was run.");
        }

        if (ids.FirstOrDefault(id => !Nameable(id)) is { } unnameable)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"pytest lists '{unnameable}', and no argument can choose that node id alone: one that begins with '-' or holds '::' inside its brackets cannot be given. No test was run.");
        }

        // A node id is from pytest's root directory, and a shard's is read from where it starts: each file must be there.
        if (ids.Select(FileOf).Distinct(StringComparer.Ordinal).FirstOrDefault(file => !tests.Files.FileExists(Path.Combine(tests.Start, file))) is { } elsewhere)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"pytest lists tests of '{elsewhere}', which is no file below where its tests start: its node ids are from its root directory, "
                + "and a shard given them would find none. Start pytest at its root directory. No test was run.");
        }

        var sources = new SourceFiles(tests.Files, tests.Start);

        return new TestListing([.. ids.Select(id => new TestUnit(id, [new ListedTest(Reported(id), id)]) { Source = sources.Name(FileOf(id)) })]);

        static string FileOf(string id) => id[..id.IndexOf(Separator, StringComparison.Ordinal)];

        // The collection asked with what is given last, and the node ids it printed before its first blank line.
        async Task<(ShardAnswer Answer, List<string> Ids)> ListedAsync(IReadOnlyList<string> last)
        {
            var listing = start.Giving(tests.Command, Options.Read(start.Own).With(["--collect-only", "--verbosity=-1", .. last], null, Report, Alternative)) with { Environment = environment };
            var said = await tests.Ask(listing, cancellationToken).ConfigureAwait(false);

            return (said, [.. said.Output.Split('\n').Select(line => line.TrimEnd('\r')).TakeWhile(line => line.Length > 0).Where(line => line.Contains(Separator, StringComparison.Ordinal))]);
        }
    }

    /// <summary>
    /// How pytest's JUnit report names the test of the node id <paramref name="id"/>, its class and its name joined by a dot
    /// (<c>mangle_test_address</c>): the file's path, its separators dots and without <c>.py</c>, then each class, then the name
    /// with what its brackets hold - a dot there kept.
    /// </summary>
    /// <param name="id">The node id.</param>
    internal static string Reported(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var bracket = id.IndexOf('[', StringComparison.Ordinal);
        var (path, cases) = bracket < 0 ? (id, string.Empty) : (id[..bracket], id[bracket..]);
        var names = path.Split(Separator);
        var file = names[0].Replace('/', '.');

        names[0] = file.EndsWith(".py", StringComparison.Ordinal) ? file[..^3] : file;

        return string.Join('.', names) + cases;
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
                var report = Path.Combine(run.Results, ReportName);

                return run with
                {
                    Command = start.Giving(run.Command, Options.Read(start.Own).With([$"{Report}={report}", $"{BaseTemp}={run.Results}{BaseTempEnding}"], [.. ids], Report, Alternative, BaseTemp)),
                    Report = ShardReports.At(tests, report, tests.Start),
                };
            });
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By its class and its name, joined as the report joined them (<see cref="Reported"/>), which the listing named each test
    /// by: the file the report may name, where the function is declared, says nothing of the node id. A case whose class is its
    /// own name is told both ways, as the report's reader may have made it.
    /// </remarks>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test.Fulls;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By the files that declare the type that runs it (<see cref="AffectedTest.Files"/>): a test a base class declares is
    /// run by each class built on it, its node id naming the file of that class, which may be another; by its own file
    /// where no type runs it. One of a class a function makes answers none: pytest names it by whatever its caller binds
    /// the class to (<see cref="AffectedTest.Groups"/>, a group code makes).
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
    /// The units that hold a test the graph places in the file at <paramref name="path"/>, declared in the types
    /// <paramref name="types"/> and named <paramref name="name"/>: those whose node id is the file's path, the types and the
    /// name joined by <c>::</c>, or that and its case's id in brackets: a name of Python's never holds one, so an id that goes on
    /// in brackets is a case of the test, whatever made its cases - a mark on it, a fixture's <c>params</c>, a hook of a
    /// <c>conftest.py</c>, which the test's own declaration may not say. A name code makes answers none. Found by the listing's
    /// index of each file's units by their ids after the file, their cases' brackets left out
    /// (<see cref="ListingIndex.OfFile(TestListing, string, string, Func{TestUnit, IEnumerable{string}}, string)"/>).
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

        if (name is null)
        {
            return [];
        }

        var expected = string.Join(Separator, [.. types, name]);

        return ListingIndex.OfFile(listing, path, nameof(PytestShards), unit => [Test(unit.Name)], expected);

        // The id after its file, without the brackets that name one of its cases: a name of Python's never holds one.
        static string Test(string id)
        {
            var rest = id[(id.IndexOf(Separator, StringComparison.Ordinal) + Separator.Length)..];

            return rest.IndexOf('[', StringComparison.Ordinal) is var bracket and >= 0 ? rest[..bracket] : rest;
        }
    }

    /// <summary>Whether <paramref name="command"/> starts pytest: by its own program, or by Python given <c>-m pytest</c>.</summary>
    /// <param name="command">The command.</param>
    private static RunnerStart? StartOf(TestCommand command)
    {
        var name = Path.GetFileName(command.Program.Replace('\\', '/'));
        var stem = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

        return string.Equals(stem, Program, StringComparison.OrdinalIgnoreCase)
            ? new RunnerStart { Program = command.Program, Before = [], Own = command.Arguments }
            : PythonStart.Of(command, Program);
    }

    /// <summary>Whether a node id can be given as one argument that chooses it alone.</summary>
    /// <param name="id">The node id.</param>
    private static bool Nameable(string id)
    {
        var bracket = id.IndexOf('[', StringComparison.Ordinal);

        return id[0] != '-' && (bracket < 0 || id[(bracket + 1)..].IndexOf(Separator, StringComparison.Ordinal) < 0);
    }
}
