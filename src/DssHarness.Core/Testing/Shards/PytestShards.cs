using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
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
/// that test, in every form its id takes, read from where pytest starts. A shard's are given after a lone <c>--</c>, which
/// pytest's parser takes nothing after for an option, and one that begins with <c>-</c> or <c>@</c> from <c>./</c>, which
/// names the same file: pytest reads the file of arguments a word that begins with <c>@</c> names after it too, and
/// its plugin manager looks for <c>-p</c> among every word (read in its source). One whose file is not below where pytest
/// starts - a root directory above it - would be found by no shard, and the listing is refused; one pytest does not know is a usage error (4), and a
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

    /// <summary>The module a listing has pytest load, which says which tests are of one group of pytest-xdist's (<see cref="ShardReporters.PytestGroups"/>).</summary>
    private const string Groups = "dssharness_groups";

    /// <summary>Where Python looks for modules before its own places.</summary>
    private const string ModulesPath = "PYTHONPATH";

    /// <summary>Python's options with which it reads no variable, <see cref="ModulesPath"/> among them.</summary>
    private const string ReadsNoVariable = "EI";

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
            "-s -x --exitfirst --strict-config --strict-markers --strict --fixtures --funcargs --fixtures-per-test --pdb --trace --runxfail --lf "
            + "--last-failed --ff --failed-first --nf --new-first --cache-clear --sw --stepwise --sw-skip --stepwise-skip --sw-reset "
            + "--stepwise-reset -v --verbose --no-header --no-summary --no-fold-skipped --force-short-summary -q --quiet --disable-warnings "
            + "--disable-pytest-warnings -l --showlocals --no-showlocals --xfail-tb --full-trace -V --version -h --help --collect-only --co "
            + "--pyargs --noconftest --keep-duplicates --collect-in-virtualenv --continue-on-collection-errors --doctest-modules "
            + "--doctest-ignore-import-errors --doctest-continue-on-failure --disable-plugin-autoload --trace-config --setup-only "
            + "--setup-show --setup-plan --no-cov"),
        Place = TargetPlace.PathAfterEnds,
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
    public string? TakesWhole => null;

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Pytest, Codebase.CodeTestFrameworks.Unittest];

    /// <inheritdoc/>
    /// <remarks>
    /// The options that have pytest read another configuration or root than the one above each file (<c>-c</c>,
    /// <c>--config-file</c> - but where the file it names is read, and names tests as one above them does, by which the graph
    /// reads them (<see cref="IsNamedAlike"/>) - <c>--rootdir</c>), load a plugin (<c>-p</c>, but of <c>no:</c>, which unloads one), or name its tests by a rule of its own
    /// (<c>-o</c>, <c>--override-ini</c> of <c>python_files</c>, <c>python_classes</c> or <c>python_functions</c>).
    /// </remarks>
    public IReadOnlyList<string> CollectsBy(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;

        // Asked before it runs, when which pytest runs - and so whether it reads a file of arguments - is not known yet: such a
        // word may give any of them, and is said itself.
        var (words, unread) = Own(tests, start, version: null);

        if (unread is not null)
        {
            return [.. start.Own.Where(word => word.StartsWith('@'))];
        }

        // Of several, pytest reads the last.
        var alike = words.Values(Configures).LastOrDefault() is { } file && IsNamedAlike(tests, words, file);

        return [.. words.Options
            .Where(option => ChangesWhatIsCollected(option) && !(alike && Configures.Contains(option.Name, StringComparer.Ordinal)))
            .Select(option => string.Join(' ', option.Arguments))];
    }

    /// <summary>Whether <paramref name="option"/> may have pytest collect as tests what the graph does not read (<see cref="CollectsBy"/>).</summary>
    private static bool ChangesWhatIsCollected(RunnerWord option)
        => Configures.Contains(option.Name, StringComparer.Ordinal) || option.Name is "--rootdir" || PluginsOf(option).Any()
            || (Overrides.Contains(option.Name, StringComparer.Ordinal) && option.Values.Any(value => Codebase.Pytest.PytestNaming.Settings.Contains(OverriddenKey(value), StringComparer.Ordinal)));

    /// <summary>The plugins <paramref name="option"/> loads: none where it is no <see cref="Loads"/>, nor where it unloads the one it names (<see cref="Unloads"/>), by which pytest collects nothing more.</summary>
    private static IEnumerable<string> PluginsOf(RunnerWord option)
        => option.Name == Loads ? option.Values.Where(plugin => !plugin.StartsWith(Unloads, StringComparison.Ordinal)) : [];

    /// <summary>The options that hand pytest its configuration file.</summary>
    private static readonly string[] Configures = ["-c", "--config-file"];

    /// <summary>
    /// Whether <paramref name="file"/>, the configuration pytest is handed, names tests as a configuration pytest finds above each path it is given does, or, where the tree's root holds none, as pytest does by itself:
    /// the graph reads a file by each of those. Not where one of them cannot be read, nor where what it is given is not told by its path, nor where its <see cref="ConfiguredOptions"/> change what pytest collects
    /// (<see cref="ChangesWhatIsCollected"/>), name a file of arguments or cannot be read.
    /// </summary>
    private static bool IsNamedAlike(SplitTests tests, RunnerWords words, string file)
    {
        if (words.Options.Any(option => option.Name == Modules) || Naming(Path.GetFullPath(Path.Combine(tests.Start, file)), handed: true).Naming is not { } named)
        {
            return false;
        }

        var tree = Path.TrimEndingDirectorySeparator(Path.GetFullPath(tests.Tree));
        var comparison = PathCase.ComparisonOf(PathCase.In(tests.Files, tests.Tree));
        var known = new Dictionary<string, bool>(StringComparer.Ordinal);

        return (words.Targets.Count == 0 ? [string.Empty] : words.Targets).All(target
            => IsAlike(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(tests.Start, target.Split("::", 2)[0])))));

        // Whether a run of what is below a place finds one that names tests so: at it, or above it as far as the tree's root.
        bool IsAlike(string place)
        {
            var passed = new List<string>();
            var alike = false;

            for (var at = place; PathContainment.IsInsideOrSame(tree, at, comparison); at = Path.GetDirectoryName(at)!)
            {
                Work.Step();

                if (known.TryGetValue(at, out alike))
                {
                    break;
                }

                passed.Add(at);

                var found = Codebase.Pytest.PytestConfiguration.Ranked.Select(name => Path.Combine(at, name)).Where(tests.Files.IsFileOrUnlooked).Select(found => Naming(found, handed: false)).FirstOrDefault(one => one.Holds);
                var isRoot = string.Equals(at, tree, comparison);

                alike = found.Holds ? found.Naming is { } naming && IsSame(naming) : isRoot && IsSame(Codebase.Pytest.PytestNaming.Defaults);

                if (alike || isRoot)
                {
                    break;
                }
            }

            foreach (var at in passed)
            {
                known[at] = alike;
            }

            return alike;
        }

        bool IsSame(IReadOnlyList<IReadOnlyList<string>> naming) => naming.Zip(named).All(each => each.First.ToHashSet(StringComparer.Ordinal).SetEquals(each.Second));

        (bool Holds, IReadOnlyList<IReadOnlyList<string>>? Naming) Naming(string whole, bool handed)
        {
            try
            {
                using var code = Codebase.CodeText.Of(tests.Files.ReadAllText(whole));

                var naming = Codebase.Pytest.PytestConfiguration.NamingOf(whole, code.Lines, out var holds);

                return (holds, handed && !IsPlain(Codebase.Pytest.PytestConfiguration.PytestArgs(whole, code.Lines, ConfiguredOptions, out _)) ? null : naming);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return (true, null);
            }
        }

        static bool IsPlain(List<string>? given) => given is not null && !given.Exists(word => word.StartsWith('@')) && !Options.Read(given).Options.Any(ChangesWhatIsCollected);
    }

    /// <inheritdoc/>
    public int? NoTests => 5;

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// pytest's own exit codes (its <c>ExitCode</c>): 1 alone says tests it ran failed; 5 was measured (<see cref="NoTests"/>).
    /// Read only of a version whose rules are read (<see cref="PytestRules.Unknown"/>), started as pytest itself (<see cref="Started"/>),
    /// whose reports account for each test it was to run and that nothing stopped early (<see cref="Ending"/>,
    /// <see cref="StopsEarly"/>). A plugin may end a run beside its tests, so a run is its red tests' alone only where it loads
    /// none beyond pytest's own, by any way pytest loads one, each read where pytest reads it (<see cref="BeyondAsync"/>): the plugins installed that
    /// it loaded, which its own header names - its line of them, after the line of its platform and versions, absent or
    /// empty (<see cref="Header"/>), one whose header is not in its output - <c>-q</c> and <c>--no-header</c> leave it
    /// out - not read; a plugin <c>-p</c> loads, in each place pytest reads its options (<see cref="Places"/>) - but one
    /// <c>-p no:</c> unloads; those <c>PYTEST_PLUGINS</c> names; and each <c>conftest.py</c> it may load for its tests, a
    /// plugin of its own, that loads others by its <c>pytest_plugins</c> or is one by a hook, and each module it may import for its
    /// tests, whose <c>pytest_plugins</c> it loads (<see cref="ConftestsAsync"/>).
    /// </para>
    /// </remarks>
    public string? Tells
        => "its exit code 1, which pytest ends with where tests it collected and ran failed - and with none of its other codes: 2 where its run "
            + "was interrupted, 3 at an internal error, 4 at a usage error, 5 where it collected no test - where its header names a final "
            + $"release from {PytestRules.Oldest.ToString(3)} through {PytestRules.Newest.ToString(2)}; "
            + "it was started as pytest found on its search path, as the script an installer writes for pytest's "
            + "command, or as Python given -m pytest where it starts holds no module or package of pytest's name; its reports hold an outcome "
            + "of each test it was to run - each a shard was dealt, or as many as it says it collected, with no error collecting - its output "
            + "says nothing between rows of ! and ends with its summary, what it wrote to stderr, kept apart from its stdout, holds no line "
            + "that holds Traceback (most recent call last):, with which Python begins its report of an exception nothing caught, as one "
            + "raised once its tests ended writes, and that of a group of them after an indent and a margin - with -s or --capture=no a "
            + "test's own such report goes there too and leaves the run untold - and no -x, --maxfail or --stepwise stops it early; and it "
            + "loads no "
            + "plugin beyond pytest's own: its header names none, -p names none but one it unloads (no:) on its command line, in "
            + "PYTEST_ADDOPTS, in an addopts -o gives or in its configuration file's addopts, each file of arguments (@) read in place, "
            + "PYTEST_PLUGINS is not set, no test module or package's __init__.py it may import binds pytest_plugins at "
            + "its top, and no conftest.py pytest may load for its tests binds pytest_plugins or any other name that begins pytest_, a hook's, "
            + "at its top - none of them binding a name there by code no statement of it says, globals(), exec or its own module through "
            + "sys.modules - one in each directory from each path it is given - its testpaths, or where it starts, where it is given none - up "
            + "to its root directory, or past it up to where --confcutdir or its configuration file's directory stops it, "
            + "and each below a directory it is given, ignored or not, as its tree's listing lists them, but in "
            + "a directory pytest passes by - its norecursedirs, a virtual environment, __pycache__";

    /// <inheritdoc/>
    /// <remarks>
    /// Its failure is its red tests' alone where pytest ended 1 and it loads no plugin beyond pytest's own (<see cref="Tells"/>);
    /// anything else says why not, each way it may load one that is not read or loads one named.
    /// </remarks>
    public async Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken)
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

        var why = new List<string>();

        // What started it: pytest's own program, or Python given -m pytest (Started).
        if (Started(ended) is { } started)
        {
            why.Add(started);
        }

        List<string>? header = null;
        var known = false;

        try
        {
            header = Header(ended.Output);

            if (header is null)
            {
                why.Add("its output shows no header of pytest's - -q and --no-header leave it out - so which plugins it ran with is not read");
            }
            else
            {
                // The version its header names, whose rules it is read by: one whose rules are not read leaves it untold.
                var unknown = PytestRules.Unknown(PlatformLine.Match(header[0]).Groups[ReleaseGroup].Value);
                known = unknown is null;

                if (!known)
                {
                    why.Add($"its header names {unknown}");
                }
            }

            // How its run ended, as it printed it: no early stop said, its summary last.
            why.AddRange(Ending(ended.Output));
        }
        catch (Execution.PhaseOutputUnreadException ex)
        {
            why.Add($"its output could not be read, so which plugins it ran with is not read: {ex.Message.TrimEnd('.')}");
        }

        // An outcome of each test it was to run in its reports: each it was dealt, or as many as it says it collected.
        if (ended.Reported is not true)
        {
            why.Add(ended.Reported is null
                ? "how many tests it was to run is not read - its output says no count of what it collected that can be read, as one that met an error collecting says one beside it - so whether its reports hold an outcome of each is not read"
                : "its reports do not hold an outcome of each test it was to run, as those of a run that stopped before its last test do not");
        }

        // The plugins installed that it loaded, by their distributions: what its header's line of them names.
        if (Said(header, PluginsLine) is { Length: > 0 } installed)
        {
            why.Add($"its header names the plugins it ran with, {installed}");
        }

        // Its root directory, whole, as its header names it: where its configuration file is named from, and where it stops
        // loading conftest.py files above its tests.
        var root = Said(header, RootLine) is { Length: > 0 } named ? named : null;

        if (header is not null && root is null)
        {
            why.Add($"its header names no root directory, so neither its configuration file nor which {Conftest} files pytest loads for its tests is read");
        }

        // Each plugin -p loads, in each place pytest reads its options, but one it unloads; and each option that stops it before
        // its last test.
        var (places, configured) = Places(ended, header, root, known, why);

        foreach (var (place, words) in places)
        {
            if (words.Options.SelectMany(PluginsOf).ToList() is { Count: > 0 } loaded)
            {
                why.Add($"{place} loads {(loaded.Count == 1 ? "the plugin" : "the plugins")} {string.Join(", ", loaded)} with {Loads}");
            }

            if (words.Options.FirstOrDefault(option => StopsEarly.Contains(option.Name)) is { } stops)
            {
                why.Add($"{place} gives {stops.Name}, with which pytest stops before its last test");
            }
        }

        // The plugins its environment names, which pytest loads as it starts.
        why.AddRange(Set(ended, PluginsVariable).Select(variable => $"{variable.Name} is set in its environment, and pytest loads each plugin it names"));

        if (root is not null && known)
        {
            await ConftestsAsync(ended, root, places, configured, why, cancellationToken).ConfigureAwait(false);
        }

        return why.Count == 0 ? null : $"pytest ends 1 where a test failed, whatever else its run came to, and {ReportText.Apart(why)}";
    }

    /// <summary>
    /// The options that stop pytest before its last test: at the first failure or the count <c>--maxfail</c> gives, and at the
    /// first failure of a step through its tests (<c>--stepwise</c>, in each of its spellings).
    /// </summary>
    private static readonly IReadOnlySet<string> StopsEarly = RunnerOptions.Set("-x --exitfirst --maxfail --sw --stepwise --sw-skip --stepwise-skip --sw-reset --stepwise-reset");

    /// <summary>
    /// A line pytest writes between rows of <c>!</c> where its run stops before its last test or is interrupted - <c>stopping
    /// after 1 failures</c>, <c>Interrupted: ...</c>, an exit a test asked for (<c>_pytest.outcomes.Exit: ...</c>) - with what it says.
    /// </summary>
    private static readonly Regex StoppedLine = LinearRegex.Compile(@"^!{3,} (.+) !{3,}$");

    /// <summary>The line pytest ends its run with: how its tests came out and how long it ran, between rows of <c>=</c>.</summary>
    private static readonly Regex SummaryLine = LinearRegex.Compile(@"^=+ .+ in [0-9]+(\.[0-9]+)?s( \([0-9:]+\))? =+$");

    /// <summary>
    /// What Python begins its report of an exception nothing caught with, on stderr: at a line's start, and in that of a group
    /// of them - as pytest raises where, as it cleans up, it collected more than one exception Python could not raise, as one in
    /// a <c>__del__</c>, or more than one a thread did not catch - after an indent and a margin
    /// (<c>  + Exception Group Traceback ...</c>, and <c>| </c> before each nested one), so it is read anywhere in a line.
    /// pytest writes its own reports of its tests to stdout, so one on
    /// stderr is Python's - an exception that ended its run after its session, as one raised as it cleans up does, after its
    /// summary is written - or, where its capture is off (<c>-s</c>, <c>--capture=no</c>), what a test of it printed there.
    /// </summary>
    private const string PythonTraceback = "Traceback (most recent call last):";

    /// <summary>
    /// Why the run that printed <paramref name="output"/> may have ended by more than its tests, as pytest printed it: each line
    /// between rows of <c>!</c> it wrote where it stopped early or was interrupted (<see cref="StoppedLine"/>), the first; what
    /// it wrote to stderr holding Python's report of an exception nothing caught (<see cref="PythonTraceback"/>), or not kept
    /// apart from stdout - the output weaves the two in no order to trust, so a summary last is no evidence that nothing
    /// ended the run after it; and an output whose last line is not its summary (<see cref="SummaryLine"/>) - what Python
    /// printed after it, an error that ended it once its session was over.
    /// </summary>
    /// <param name="output">What it printed.</param>
    /// <exception cref="Execution.PhaseOutputUnreadException">The output could not be read.</exception>
    private static IEnumerable<string> Ending(Execution.PhaseOutput output)
    {
        var lines = output.Lines().Select(line => line.TrimEnd()).ToList();

        if (lines.Select(line => StoppedLine.Match(line)).FirstOrDefault(match => match.Success) is { } stopped)
        {
            yield return $"its output says '{stopped.Groups[1].Value}' between rows of !, as pytest says where its run stops before its last test or is interrupted";
        }

        if (output.Errors is not { } errors)
        {
            yield return "what it wrote to stderr was not kept apart from what it wrote to stdout, so whether Python reported an exception that ended its run after its tests is not read";
        }
        else if (errors.Lines().Any(line => line.Contains(PythonTraceback, StringComparison.Ordinal)))
        {
            yield return $"it wrote a line holding '{PythonTraceback}' to stderr, with which Python begins its report of an exception nothing caught, and that of a group of them after an indent and a margin - one that ended its run after its tests, or, with its capture off (-s, --capture=no), one a test printed there";
        }

        if (lines.LastOrDefault(line => line.Length > 0) is not { } last || !SummaryLine.IsMatch(last))
        {
            yield return "its output does not end with pytest's summary of how its tests came out, so what ended its run after them is not read";
        }
    }

    /// <summary>The option that loads a plugin by its module's name, or unloads one (<see cref="Unloads"/>).</summary>
    private const string Loads = "-p";

    /// <summary>What a value of <see cref="Loads"/> begins with that unloads the plugin it names, and loads none.</summary>
    private const string Unloads = "no:";

    /// <summary>The variable whose words pytest reads before its command line's, as it reads those.</summary>
    private const string OptionsVariable = "PYTEST_ADDOPTS";

    /// <summary>The variable whose plugins, by their modules' names with commas between, pytest loads as it starts.</summary>
    private const string PluginsVariable = "PYTEST_PLUGINS";

    /// <summary>The option of pytest's configuration whose words it reads before its command line's.</summary>
    private const string ConfiguredOptions = "addopts";

    /// <summary>The option of pytest's configuration whose paths it collects where it is given none, and starts in its root directory.</summary>
    private const string TestPaths = "testpaths";

    /// <summary>The options that set a key of pytest's configuration for its run, over its configuration file's, as <c>key=value</c>.</summary>
    private static readonly string[] Overrides = ["-o", "--override-ini"];

    /// <summary>The option that moves where pytest stops loading <see cref="Conftest"/> files above its tests' directories.</summary>
    private const string ConftestCut = "--confcutdir";

    /// <summary>The option with which pytest finds what it is given as modules, where Python imports them.</summary>
    private const string Modules = "--pyargs";

    /// <summary>The file pytest loads as a plugin of its own from each directory of its tests, down from where it stops.</summary>
    private const string Conftest = "conftest.py";

    /// <summary>The file a package's module is: pytest imports it as it collects in the package, as it imports a test module.</summary>
    private const string Package = "__init__.py";

    /// <summary>What a module pytest imports as its tests' ends with.</summary>
    private const string PythonModule = ".py";

    /// <summary>The name whose plugins pytest loads with the module that binds it at its top: a conftest.py, a test module, a package's.</summary>
    private const string Plugins = "pytest_plugins";

    /// <summary>
    /// What each name a module binds begins with that pytest reads of a plugin of its own: <c>pytest_plugins</c>, the plugins
    /// it loads with it, and each hook it calls.
    /// </summary>
    private const string PluginNames = "pytest_";

    /// <summary>What a <see cref="TestPaths"/> entry holds that makes it a pattern, as Python's <c>glob</c> reads it.</summary>
    private static readonly char[] Pattern = ['*', '?', '['];

    /// <summary>What parts a path pytest reads from its configuration - a <see cref="TestPaths"/> entry, a pattern of <see cref="NoRecursion"/> - on any system.</summary>
    private static readonly char[] Separators = ['/', '\\'];

    /// <summary>
    /// The option of pytest's configuration whose patterns name the directories it passes by as it collects - each matched to a
    /// directory's name where it holds no separator, to its whole path where it does.
    /// </summary>
    private const string NoRecursion = "norecursedirs";

    /// <summary>pytest's own <see cref="NoRecursion"/>, where its configuration sets none (pytest 9.2.0's <c>main.py</c>).</summary>
    private static readonly string[] Unrecursed = ["*.egg", ".*", "_darcs", "build", "CVS", "dist", "node_modules", "venv", "{arch}"];

    /// <summary>The directory pytest passes by wherever it is, as it collects: Python's cache of what it compiled.</summary>
    private const string Caches = "__pycache__";

    /// <summary>The option that has pytest collect in a virtual environment too.</summary>
    private const string InEnvironments = "--collect-in-virtualenv";

    /// <summary>
    /// What the name of a directory right below one pytest is given begins with whose <see cref="Conftest"/> it loads before it
    /// collects, whether it collects in it or not, in any case on Windows (its <c>_try_load_conftest</c>).
    /// </summary>
    private const string LoadedFirst = "test";

    /// <summary>
    /// The reading of Python every <see cref="Conftest"/> is read by: the graph's, through the contract it reads a module's top
    /// by, found in the graph's registry - no implementation of the graph is named outside its own folder.
    /// </summary>
    private static Codebase.Pytest.IPythonModuleTops Python
        => Codebase.CodeGraphExtractors.OfThisBuild.All.OfType<Codebase.Pytest.IPythonModuleTops>().Single();

    /// <summary>The configuration file a run read, as its header names it.</summary>
    /// <param name="Named">The file, as its header names it, from its root directory.</param>
    /// <param name="Whole">The file, whole.</param>
    /// <param name="Testpaths">
    /// What its <see cref="TestPaths"/> holds, as pytest reads it; none where it sets none, or it could not be read, which is
    /// said already; <see langword="null"/> where something in it never closes.
    /// </param>
    /// <param name="Unrecursing">
    /// What its <see cref="NoRecursion"/> holds, as pytest reads it; none where it could not be read, or something in it never
    /// closes, so pytest may pass no directory by; <see langword="null"/> where it sets none, and pytest's own are read.
    /// </param>
    /// <param name="Modules">
    /// The patterns of its <c>python_files</c>, the modules pytest imports as its tests' as it collects, as pytest reads them -
    /// pytest's own where it sets none; <see langword="null"/> where it could not be read, or something in it never closes, so
    /// any module may be one.
    /// </param>
    private sealed record Configured(string Named, string Whole, List<string>? Testpaths, List<string>? Unrecursing, IReadOnlyList<string>? Modules);

    /// <summary>
    /// The key of pytest's configuration a value given one of <see cref="Overrides"/> sets: what stands before its first
    /// <c>=</c>, trimmed. The one reading of it.
    /// </summary>
    /// <param name="value">The value.</param>
    private static string OverriddenKey(string value) => value.Split('=', 2)[0].Trim();

    /// <summary>What each value <paramref name="words"/> give <see cref="Overrides"/> sets the key <paramref name="key"/> to, in order.</summary>
    /// <param name="words">A command line's words, read.</param>
    /// <param name="key">The key of pytest's configuration.</param>
    private static IEnumerable<string> Overridden(RunnerWords words, string key)
        => words.Values(Overrides).Where(value => value.Contains('=', StringComparison.Ordinal) && OverriddenKey(value) == key).Select(value => value[(value.IndexOf('=', StringComparison.Ordinal) + 1)..]);

    /// <summary>
    /// Each variable its program starts with that is <paramref name="name"/> and holds a value, by its name, in every spelling
    /// of it - one pytest reads whatever its case on Windows - in order.
    /// </summary>
    /// <param name="ended">How the run ended.</param>
    /// <param name="name">The variable.</param>
    private static IEnumerable<(string Name, string Value)> Set(RedRunEnded ended, string name)
        => ended.Variables
            .Where(variable => EnvironmentVariables.ConfiguredNames.Equals(variable.Key, name) && variable.Value is not null)
            .Select(variable => (Name: variable.Key, Value: variable.Value!))
            .OrderBy(variable => variable.Name, StringComparer.Ordinal);

    /// <summary>
    /// The run's options in each place pytest reads them, by what says that place, each read as its command line is
    /// (<see cref="Options"/>): its command line; <see cref="OptionsVariable"/> in its environment, split as pytest splits
    /// it (<see cref="Codebase.Pytest.PytestConfiguration.ShellWords"/>); the <see cref="ConfiguredOptions"/> each of
    /// those gives with <see cref="Overrides"/>, which pytest reads in place of its configuration file's; and its
    /// configuration file's - the file its header names from its root directory (<paramref name="root"/>), read by the one
    /// owner of pytest's configuration (<see cref="Codebase.Pytest.PytestConfiguration.PytestArgs"/>) - with what else of
    /// that file is read; each with the words of each file of arguments it names in their place
    /// (<see cref="PytestRules.Expanded"/>). Why one cannot be read is added to <paramref name="why"/>.
    /// </summary>
    /// <param name="ended">How the run ended.</param>
    /// <param name="header">The lines of the header it printed; none where it printed none, or it cannot be read.</param>
    /// <param name="root">Its root directory, whole, as its header names it; none where it names none.</param>
    /// <param name="known">Whether the rules of the version its header names are read (<see cref="PytestRules.Unknown"/>).</param>
    /// <param name="why">Why its failure may be beyond its red tests.</param>
    private static (List<(string Place, RunnerWords Words)> Places, Configured? Config) Places(RedRunEnded ended, List<string>? header, string? root, bool known, List<string> why)
    {
        var tests = ended.Tests;
        var places = new List<(string Place, RunnerWords Words)>();

        Add("its command line", [.. StartOf(ended.Command)!.Own]);

        foreach (var (name, value) in Set(ended, OptionsVariable))
        {
            Add($"{name} in its environment", Codebase.Pytest.PytestConfiguration.ShellWords(value));
        }

        // An addopts its options set with -o, which pytest reads over its configuration file's: read beside it.
        foreach (var (place, words) in places.ToList())
        {
            foreach (var given in Overridden(words, ConfiguredOptions))
            {
                Add($"the {ConfiguredOptions} that {place} sets with -o", Codebase.Pytest.PytestConfiguration.ShellWords(given));
            }
        }

        if (root is null || Said(header, ConfigLine) is not { Length: > 0 } file)
        {
            return (places, null);
        }

        var whole = Path.Combine(root, file);
        string text;

        try
        {
            text = tests.Files.ReadAllText(whole);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            why.Add($"its configuration file, '{file}', could not be read, so which plugins its {ConfiguredOptions} load is not read: {ex.Message.TrimEnd('.')}");
            return (places, new Configured(file, whole, [], [], null));
        }

        using var code = Codebase.CodeText.Of(text);

        var called = Path.GetFileName(whole);
        var unrecursing = Codebase.Pytest.PytestConfiguration.PytestArgs(called, code.Lines, NoRecursion, out var unrecurses);

        var named = Codebase.Pytest.PytestConfiguration.PytestArgs(called, code.Lines, Codebase.Pytest.PytestNaming.Files, out var names);

        Add($"the {ConfiguredOptions} of '{file}', its configuration file,", Codebase.Pytest.PytestConfiguration.PytestArgs(called, code.Lines, ConfiguredOptions, out _));
        return (places, new Configured(file, whole, Codebase.Pytest.PytestConfiguration.PytestArgs(called, code.Lines, TestPaths, out _), unrecurses ? unrecursing ?? [] : null, names ? named : Codebase.Pytest.PytestNaming.DefaultFiles));

        // The words of a place, each file of arguments they name read in place, as the version reads them.
        void Add(string place, List<string>? words)
        {
            var (expanded, unread) = words is null ? (null, null) : PytestRules.Expanded(tests.Files, tests.Start, words, known ? null : "which version ran is not read");

            if (words is null)
            {
                why.Add($"{place} cannot be read as pytest reads it - something in it never closes - so which plugins it loads is not read");
            }
            else if (unread is not null)
            {
                why.Add($"{place} gives {unread}, so which plugins it loads is not read");
            }
            else
            {
                places.Add((place, Options.Read(expanded!)));
            }
        }
    }

    /// <summary>
    /// Adds to <paramref name="why"/> why a <see cref="Conftest"/> pytest may load for the run's tests may load a plugin, or be
    /// one beside pytest's own: of every one it may load - more than it loads, never fewer - each that binds a name at its top
    /// that begins <see cref="PluginNames"/>, as its reading reads them (<see cref="Codebase.Pytest.IPythonModuleTops.TopNames"/>):
    /// its <c>pytest_plugins</c>, whose plugins pytest loads with it, and any other, a hook pytest calls of it - one declared,
    /// assigned or imported alike. Those it may load are each in a directory from each path it is given - in every place it
    /// reads its options (<paramref name="places"/>), a node id by its file - or, where it is given none, from each of its
    /// <see cref="TestPaths"/> where it starts in its root directory, and from where it starts where it does not, or none of
    /// them may be there; up to the first directory above its root directory, its configuration file's and each that
    /// <see cref="ConftestCut"/> names - where pytest stops at one of them; and each below a directory it is given, ignored or not, as the tree's own listing
    /// lists them (<see cref="SplitTests.Listed"/>), but in a directory pytest passes by as it collects - <see cref="Caches"/>,
    /// a virtual environment (<see cref="PytestRules.Environments"/>) unless
    /// <see cref="InEnvironments"/> is given, and one each <see cref="NoRecursion"/> it may read names by a pattern of its name,
    /// as fnmatch matches it on every system (<see cref="Codebase.Pytest.PytestNaming.FnmatchEverywhere"/>), pytest's own
    /// (<see cref="Unrecursed"/>) where its configuration file sets none - never one it is given or above one it is given, in
    /// any case, nor below the plain part of a pattern, and its own <see cref="Conftest"/> read where it is right below one it
    /// is given and its name begins <see cref="LoadedFirst"/>. And each module it may import as its tests', or as a package's
    /// (<see cref="Package"/>), that binds <see cref="Plugins"/> at its top, whose plugins pytest loads with it: each file it is
    /// given, the <see cref="Package"/> of each directory a <see cref="Conftest"/> it may load may be in, and below a directory it is given each
    /// <see cref="Package"/> and each module a pattern of the <c>python_files</c> it may read names - its configuration file's,
    /// pytest's own where it reads none, and each <see cref="Overrides"/> sets - or each module where one of them cannot be read
    /// or matched. One that cannot be read, a path the tree's listing cannot place, what the listing names as one entry that
    /// may be a directory pytest collects in, and what pytest finds as a module (<see cref="Modules"/>) are not read.
    /// </summary>
    /// <param name="ended">How the run ended.</param>
    /// <param name="root">Its root directory, whole, as its header names it.</param>
    /// <param name="places">Its options, in each place pytest reads them (<see cref="Places"/>).</param>
    /// <param name="configured">The configuration file it read; none where it read none.</param>
    /// <param name="why">Why its failure may be beyond its red tests.</param>
    /// <param name="cancellationToken">Cancels the listing of its tree.</param>
    private static async Task ConftestsAsync(
        RedRunEnded ended,
        string root,
        List<(string Place, RunnerWords Words)> places,
        Configured? configured,
        List<string> why,
        CancellationToken cancellationToken)
    {
        var tests = ended.Tests;

        // What a command line gives that may be an option's value or a test is not known to be either.
        if (places.FirstOrDefault(place => place.Words.Unclear is not null) is { Place: { } unclear, Words: { } read })
        {
            why.Add($"{unclear} gives {read.Unclear}, and nothing says whether that is an option and its value or a test beside it, so which {Conftest} files pytest loads for its tests is not read");
            return;
        }

        if (places.FirstOrDefault(place => place.Words.Gives(Modules)) is { Place: { } modules })
        {
            why.Add($"{modules} gives {Modules}, with which pytest finds what it is given as modules where Python imports them, so which {Conftest} files it loads for them is not read");
            return;
        }

        // Where its root directory is in the tree, and where its tests start.
        if (Placed(tests, root) is not { } rooted)
        {
            why.Add($"its root directory, '{root}', is not in its tree, so which {Conftest} files pytest loads for its tests is not read");
            return;
        }

        if (Placed(tests, tests.Start) is not { } started)
        {
            why.Add($"its tests start in '{tests.Start}', which is not in its tree, so which {Conftest} files pytest loads for them is not read");
            return;
        }

        // Each directory pytest may stop at, loading none above it: its root directory, its configuration file's and each
        // --confcutdir names - one alone is where it stops, so it reads up to the highest of them.
        var cuts = new List<string> { rooted };

        if (configured is not null)
        {
            if (Placed(tests, configured.Whole) is not { } file)
            {
                why.Add($"its configuration file, '{configured.Named}', is not in its tree, so which {Conftest} files pytest loads up to its directory is not read");
                return;
            }

            cuts.Add(Codebase.CodeGraphIds.DirectoryOf(file));
        }

        foreach (var (place, words) in places)
        {
            foreach (var cut in words.Values(ConftestCut))
            {
                if (Placed(tests, cut) is not { } stops)
                {
                    why.Add($"{place} gives {ConftestCut} '{cut}', which is not in its tree, so which {Conftest} files pytest loads up to it is not read");
                    return;
                }

                cuts.Add(stops);
            }
        }

        // What it is given, a node id by its file; and where it is given none, what it collects then: each whole, but the plain
        // part of a pattern, below which pytest collects from what the pattern matches.
        List<(string Path, bool Node, bool Whole, string Said)> given =
        [
            .. places.SelectMany(place => place.Words.Targets)
                .Select(target => target.IndexOf(Separator, StringComparison.Ordinal) is var node and >= 0
                    ? (target[..node], true, true, $"it is given '{target}'")
                    : (target, false, true, $"it is given '{target}'")),
        ];

        if (given.Count == 0)
        {
            if (Unnamed(tests, rooted, started, places, configured, why) is not { } collected)
            {
                return;
            }

            given = collected;
        }

        // Each directory from each path up to where pytest may stop, a file's from its directory: each is added once, and a
        // walk up ends at the first it reaches that is, or that is above every directory it may stop at.
        var directories = new HashSet<string>(StringComparer.Ordinal);

        // Each directory it is given, by whether it is given whole; and each it is given, or above one, which pytest never passes
        // by - each wherever its case differs.
        var below = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Each module pytest may import as a test module, or as a package's __init__.py, for what it is given - whose
        // pytest_plugins it loads: each file it is given; the __init__.py of each directory from them up to where it may stop;
        // and below a directory it is given, where it collects, each __init__.py and each module the patterns of each
        // python_files it may read name - its configuration file's, pytest's own where it reads none, and each -o sets - or
        // any module where one of them cannot be read or matched.
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        List<IReadOnlyList<string>?> naming =
        [
            configured is null ? Codebase.Pytest.PytestNaming.DefaultFiles : configured.Modules,
            .. places.SelectMany(place => Overridden(place.Words, Codebase.Pytest.PytestNaming.Files)).Select(value => (IReadOnlyList<string>?)Codebase.Pytest.PytestConfiguration.ShellWords(value)),
        ];
        var patterns = naming.Any(named => named is null || named.Any(Codebase.Pytest.PytestNaming.Unmatchable)) ? null : naming.SelectMany(named => named!).ToList();

        foreach (var (path, node, whole, said) in given)
        {
            if (Placed(tests, path) is not { } placed)
            {
                why.Add($"{said}, which is not in its tree, so which {Conftest} files pytest loads for it is not read");
                return;
            }

            // A node id names a file; anything else is a file or a directory, as it is there.
            var file = node || tests.Files.FileExists(Path.Combine(tests.Start, path));

            if (!file)
            {
                below[placed] = whole && below.GetValueOrDefault(placed, true);
            }
            else if (placed.EndsWith(PythonModule, StringComparison.Ordinal))
            {
                imported.Add(placed);
            }

            for (var directory = file ? Codebase.CodeGraphIds.DirectoryOf(placed) : placed;
                 !cuts.All(cut => Above(directory, cut)) && directories.Add(directory) && directory.Length > 0;
                 directory = Codebase.CodeGraphIds.DirectoryOf(directory))
            {
            }

            for (var up = placed; held.Add(up) && up.Length > 0; up = Codebase.CodeGraphIds.DirectoryOf(up))
            {
            }
        }

        // Each below a directory it is given, as the tree's listing names them - ignored or not - but in a directory pytest passes
        // by (Reached): the patterns of each NoRecursion it may read, pytest's own where its configuration file sets none; whether
        // it collects in a virtual environment; and the files the listing names, by which one is known.
        var reached = new Dictionary<string, Reach>(StringComparer.Ordinal);
        List<IReadOnlyList<string>> passing =
        [
            configured?.Unrecursing ?? [.. Unrecursed],
            .. places.SelectMany(place => Overridden(place.Words, NoRecursion)).Select(value => (IReadOnlyList<string>)(Codebase.Pytest.PytestConfiguration.ShellWords(value) ?? [])),
        ];
        var inEnvironments = places.Any(place => place.Words.Gives(InEnvironments));
        var files = new HashSet<string>(StringComparer.Ordinal);

        if (below.Count > 0)
        {
            IReadOnlyList<Git.GitName> listed;

            try
            {
                listed = await tests.Listed(cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                why.Add($"its tree's files could not be listed, so which {Conftest} files pytest loads below the directories it is given is not read: {ex.Message.TrimEnd('.')}");
                return;
            }

            files.UnionWith(listed.Where(entry => entry.IsUtf8).Select(entry => entry.Text));

            foreach (var entry in listed)
            {
                // A repository of its own, which the listing does not look into, is named as a directory: a separator after it.
                var repository = entry.Text.EndsWith('/');
                var path = repository ? entry.Text[..^1] : entry.Text;
                var reach = Reached(Codebase.CodeGraphIds.DirectoryOf(path));

                if (reach is Reach.Outside or Reach.Passed)
                {
                    continue;
                }

                if (!repository && entry.IsUtf8 && (reach is Reach.Collected or Reach.Unpruned)
                    && (Codebase.CodeGraphIds.FileName(path) == Package
                        || (patterns is null ? path.EndsWith(PythonModule, StringComparison.Ordinal) : Codebase.Pytest.PytestNaming.CollectsFile(path, patterns))))
                {
                    imported.Add(path);
                }

                if (!repository && Codebase.CodeGraphIds.FileName(path) == Conftest)
                {
                    if (entry.IsUtf8)
                    {
                        directories.Add(Codebase.CodeGraphIds.DirectoryOf(path));
                    }
                    else
                    {
                        why.Add($"'{entry.Quoted}', which pytest may load for its tests, is not named in UTF-8, so whether it loads a plugin or is one is not read");
                    }
                }
                else if (Reached(path) is not Reach.Passed)
                {
                    // What the listing names as one entry may be a directory pytest collects in: a repository of its own, a
                    // submodule, or a link to a directory.
                    if (repository)
                    {
                        why.Add($"'{path}', below a directory it is given, is a repository of its own, whose files its tree's listing does not name, so which {Conftest} files pytest loads in it is not read");
                    }
                    else if (!entry.IsUtf8)
                    {
                        why.Add($"'{entry.Quoted}', below a directory it is given, is not named in UTF-8, so whether pytest collects in it is not read");
                    }
                    else if (tests.Files.IsDirectoryOrUnlooked(Path.Combine(tests.Tree, path)))
                    {
                        why.Add($"'{path}', below a directory it is given, is a directory its tree's listing names as one entry - a submodule, or a link - so which {Conftest} files pytest loads in it is not read");
                    }
                }
            }
        }

        foreach (var directory in directories.Order(StringComparer.Ordinal))
        {
            var conftest = Codebase.CodeGraphIds.In(directory, Conftest);

            imported.Add(Codebase.CodeGraphIds.In(directory, Package));

            if (TopOf(conftest, "which pytest may load for its tests", "whether it loads a plugin or is one") is not { } top)
            {
                continue;
            }

            if (top.Unread is { } unread)
            {
                why.Add($"'{conftest}', which pytest may load for its tests, is not read whole - {unread} - so whether it loads a plugin or is one is not read");
            }
            else if (top.Names.Where(name => name.StartsWith(PluginNames, StringComparison.Ordinal)).ToList() is { Count: > 0 } plugin)
            {
                why.Add($"'{conftest}', which pytest may load for its tests, binds {string.Join(", ", plugin)} at its top - pytest_plugins loads the plugins it names, and any other name that begins {PluginNames} is a hook pytest calls of it");
            }
        }

        // Each module once, a conftest.py read as one above: of a module pytest imports for its tests it reads its
        // pytest_plugins alone, and calls no hook of it.
        foreach (var module in imported.Where(module => Codebase.CodeGraphIds.FileName(module) != Conftest))
        {
            if (TopOf(module, "a module pytest may import for its tests", "whether it loads a plugin") is not { } top)
            {
                continue;
            }

            if (top.Unread is { } unread)
            {
                why.Add($"'{module}', a module pytest may import for its tests, is not read whole - {unread} - so whether it loads a plugin is not read");
            }
            else if (top.Names.Contains(Plugins, StringComparer.Ordinal))
            {
                why.Add($"'{module}', a module pytest may import for its tests, binds {Plugins} at its top, and pytest loads the plugins it names");
            }
        }

        // What the top of the file at path binds, as the graph reads Python; none where it is not there, or could not be read,
        // which is said, as what it is and what of it is not read then.
        (IReadOnlyList<string> Names, string? Unread)? TopOf(string path, string what, string whether)
        {
            var at = Path.Combine(tests.Tree, path);

            if (!tests.Files.IsFileOrUnlooked(at))
            {
                return null;
            }

            string text;

            try
            {
                text = tests.Files.ReadAllText(at);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                why.Add($"'{path}', {what}, could not be read, so {whether} is not read: {ex.Message.TrimEnd('.')}");
                return null;
            }

            using var code = Codebase.CodeText.Of(text);
            return Python.TopNames(new Codebase.CodeFileInput(path, code));
        }

        // How far pytest may collect in a directory, by the nearest one it is given at or above it, once each.
        Reach Reached(string directory)
        {
            if (reached.TryGetValue(directory, out var known))
            {
                return known;
            }

            var parent = directory.Length == 0 ? Reach.Outside : Reached(Codebase.CodeGraphIds.DirectoryOf(directory));
            var reach = below.TryGetValue(directory, out var whole)
                ? whole && parent != Reach.Unpruned ? Reach.Collected : Reach.Unpruned
                : parent switch
                {
                    Reach.Outside => Reach.Outside,
                    Reach.Passed or Reach.Own => Reach.Passed,
                    Reach.Unpruned => Reach.Unpruned,
                    _ => held.Contains(directory) || !Passes(directory) ? Reach.Collected
                        : below.ContainsKey(Codebase.CodeGraphIds.DirectoryOf(directory))
                            && Codebase.CodeGraphIds.FileName(directory).StartsWith(LoadedFirst, StringComparison.OrdinalIgnoreCase) ? Reach.Own
                        : Reach.Passed,
                };

            reached[directory] = reach;
            return reach;
        }

        // Whether pytest passes the directory by as it collects: Python's cache; a virtual environment, unless it is told to
        // collect in one; and one a pattern of a name matches in every NoRecursion it may read, as fnmatch matches it on every
        // system - one of a path, which pytest matches to the path where it runs, each system's separators apart, is left to read.
        bool Passes(string directory)
        {
            var name = Codebase.CodeGraphIds.FileName(directory);

            return name == Caches
                || (!inEnvironments && PytestRules.Environments.Any(marker => files.Contains(Codebase.CodeGraphIds.In(directory, marker))))
                || passing.All(patterns => patterns.Any(pattern => pattern.IndexOfAny(Separators) < 0 && Codebase.Pytest.PytestNaming.FnmatchEverywhere(name, pattern)));
        }
    }

    /// <summary>How far pytest may collect in a directory, by the nearest one a run gives it at or above it.</summary>
    private enum Reach
    {
        /// <summary>Below no directory it is given.</summary>
        Outside,

        /// <summary>Passed by as it collects, or below one passed by: nothing in it is collected.</summary>
        Passed,

        /// <summary>Passed by, but its <see cref="Conftest"/> loaded before pytest collects (<see cref="LoadedFirst"/>): nothing below it is collected.</summary>
        Own,

        /// <summary>Collected, below a directory it is given whole: a directory below it may be passed by.</summary>
        Collected,

        /// <summary>Collected, below the plain part of a pattern, where any directory may be one the pattern matches: none below it is passed by.</summary>
        Unpruned,
    }

    /// <summary>
    /// What pytest collects where it is given nothing, each by what says it: where it starts in its root directory, each of
    /// its <see cref="TestPaths"/> - its configuration file's and each <see cref="Overrides"/> sets, any of which it reads - a
    /// pattern below the directory before its first part that holds one; and where it starts where it does not, or none of
    /// them may be there - a pattern, or a path that is not. <see langword="null"/> where what one holds cannot be read, which
    /// is added to <paramref name="why"/>.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="rooted">Its root directory, in its tree.</param>
    /// <param name="started">Where its tests start, in its tree.</param>
    /// <param name="places">Its options, in each place pytest reads them (<see cref="Places"/>).</param>
    /// <param name="configured">The configuration file it read; none where it read none.</param>
    /// <param name="why">Why its failure may be beyond its red tests.</param>
    private static List<(string Path, bool Node, bool Whole, string Said)>? Unnamed(
        SplitTests tests,
        string rooted,
        string started,
        List<(string Place, RunnerWords Words)> places,
        Configured? configured,
        List<string> why)
    {
        var collected = new List<(string Path, bool Node, bool Whole, string Said)>();
        var anywhere = true;

        // pytest reads its testpaths only where it starts in its root directory: two spellings of one directory are read as two
        // directories, where it collects where it starts, which holds more.
        if (string.Equals(started, rooted, StringComparison.Ordinal))
        {
            var testpaths = new List<(string Source, List<string>? Paths)>();

            if (configured is not null)
            {
                testpaths.Add(($"the {TestPaths} of '{configured.Named}', its configuration file,", configured.Testpaths));
            }

            foreach (var (place, words) in places)
            {
                testpaths.AddRange(Overridden(words, TestPaths).Select(value => ($"the {TestPaths} that {place} sets with -o", Codebase.Pytest.PytestConfiguration.ShellWords(value))));
            }

            if (testpaths.FirstOrDefault(source => source.Paths is null) is { Source: { } unclosed })
            {
                why.Add($"{unclosed} cannot be read as pytest reads it - something in it never closes - so which {Conftest} files pytest loads for its tests is not read");
                return null;
            }

            // Where there are none, or any of them may hold no path that is there - none at all among them - pytest may collect
            // where it starts.
            anywhere = testpaths.Count == 0;

            foreach (var (_, paths) in testpaths)
            {
                var there = false;

                foreach (var entry in paths!)
                {
                    var parts = entry.Split(Separators);
                    var plain = parts.TakeWhile(part => part.IndexOfAny(Pattern) < 0).ToList();

                    there |= plain.Count == parts.Length
                        && (tests.Files.FileExists(Path.Combine(tests.Start, entry)) || tests.Files.DirectoryExists(Path.Combine(tests.Start, entry)));
                    collected.Add((string.Join('/', plain), false, plain.Count == parts.Length, $"its {TestPaths} give '{entry}'"));
                }

                anywhere |= !there;
            }
        }

        if (anywhere)
        {
            collected.Add((string.Empty, false, true, $"it starts in '{tests.Start}'"));
        }

        return collected;
    }

    /// <summary>
    /// Where the directory <paramref name="path"/> names is in the leg's tree, from its root with <c>/</c> between - empty for
    /// the root itself - a relative path read from where its tests start, as the machine that holds them writes it;
    /// <see langword="null"/> where it is not in it. It is placed by a file named in it, as the reading of a path places a
    /// file, each empty part between two slashes passed by.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="path">The path, as it is written; empty for where its tests start.</param>
    private static string? Placed(SplitTests tests, string path)
    {
        var conftest = path.Length == 0 ? Conftest : $"{path}/{Conftest}";

        return Platform.PlatformPaths.RelativeAsWritten(tests.Tree, conftest, tests.Start) is { } placed ? Codebase.CodeGraphIds.DirectoryOf(placed) : null;
    }

    /// <summary>Whether the directory <paramref name="directory"/> is above <paramref name="cut"/>, and not it, both from the tree's root.</summary>
    /// <param name="directory">A directory, from the tree's root.</param>
    /// <param name="cut">Another.</param>
    private static bool Above(string directory, string cut)
        => directory.Length == 0 ? cut.Length > 0 : cut.StartsWith(directory + "/", StringComparison.Ordinal);

    /// <summary>The line pytest begins the header of its session with.</summary>
    private static readonly Regex SessionStarts = LinearRegex.Compile(@"^=+ test session starts =+$");

    /// <summary>
    /// The line of its header that says its platform and its versions, which <c>--no-header</c> leaves out, and its first: pytest's
    /// own version its <see cref="ReleaseGroup"/>.
    /// </summary>
    private static readonly Regex PlatformLine = LinearRegex.Compile(@"^platform \S+ -- Python \S+, pytest-(?<release>[^,\s]+)");

    /// <summary>The group of <see cref="PlatformLine"/> that holds pytest's version.</summary>
    private const string ReleaseGroup = "release";

    /// <summary>What the line of its header that names the plugins it ran with begins with.</summary>
    private const string PluginsLine = "plugins:";

    /// <summary>What the line of its header that names its root directory, whole, begins with.</summary>
    private const string RootLine = "rootdir:";

    /// <summary>
    /// What the line of its header that names the configuration file it read begins with, the file named from its root
    /// directory; no such line where it read none.
    /// </summary>
    private const string ConfigLine = "configfile:";

    /// <summary>
    /// What the line of <paramref name="header"/> that begins with <paramref name="begins"/> says after that; <see langword="null"/>
    /// where it has none.
    /// </summary>
    /// <param name="header">The lines of a header.</param>
    /// <param name="begins">What the line begins with.</param>
    private static string? Said(List<string>? header, string begins)
        => header?.FirstOrDefault(line => line.StartsWith(begins, StringComparison.Ordinal)) is { } line ? line[begins.Length..].Trim() : null;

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

    /// <summary>
    /// The line pytest says what it collected with, once it has (its terminal reporter's <c>report_collect</c>, read in 9.2.0's
    /// source): how many tests, then each count of what else came of it - its errors, those it deselected, the modules it
    /// skipped, and how many it selected where it did not keep them all.
    /// </summary>
    private static readonly Regex CollectedLine = LinearRegex.Compile(@"^(?:collecting \.\.\. )?collected (?<count>[0-9]{1,9}) items?(?<rest>(?: / [0-9]{1,9} (?:errors?|deselected|skipped|selected))*)$");

    /// <summary>One count of what else came of a collection, after <see cref="CollectedLine"/>'s count of tests.</summary>
    private static readonly Regex CollectedPart = LinearRegex.Compile(@" / (?<count>[0-9]{1,9}) (?<what>errors?|deselected|skipped|selected)");

    /// <inheritdoc/>
    /// <remarks>
    /// Its first line that says what it collected (<see cref="CollectedLine"/>): the tests it kept - those it selected, or all
    /// those it collected less those it deselected - and a test case for each module it skipped as it collected, which its
    /// JUnit report names too. None where the line says an error collecting, after which its report names what it could not
    /// collect, or where it says none - <c>-q</c> leaves it out.
    /// </remarks>
    public int? Collected(Execution.PhaseOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        Match line;

        try
        {
            line = output.Lines().Select(said => CollectedLine.Match(said.TrimEnd())).FirstOrDefault(match => match.Success) ?? Match.Empty;
        }
        catch (Execution.PhaseOutputUnreadException)
        {
            return null;
        }

        if (!line.Success)
        {
            return null;
        }

        var collected = Count(line);
        int? selected = null;
        var deselected = 0;
        var skipped = 0;

        foreach (Match part in CollectedPart.Matches(line.Groups["rest"].Value))
        {
            switch (part.Groups["what"].Value)
            {
                case "error" or "errors":
                    return null;
                case "deselected":
                    deselected = Count(part);
                    break;
                case "skipped":
                    skipped = Count(part);
                    break;
                default:
                    selected = Count(part);
                    break;
            }
        }

        return (selected ?? collected - deselected) + skipped;

        static int Count(Match said) => int.Parse(said.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return StartOf(tests.Command) is not null;
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;

        // Asked before it runs, when which pytest runs is not known yet: a file of arguments its words name is read, and what
        // it gives refused, as its tests are listed, once it is (ListAsync).
        return ProblemOf(start, Own(tests, start, version: null).Words, unread: null);
    }

    /// <summary>
    /// Why a split of the tests <paramref name="start"/> starts pytest on, given <paramref name="words"/> of its own, is
    /// refused, to end a sentence that names them; <see langword="null"/> where it is not. The one reading of it, before
    /// pytest runs (<see cref="Problem"/>) and as its tests are listed, its words read as the version that runs reads them
    /// (<see cref="ListAsync"/>).
    /// </summary>
    /// <param name="start">How the command starts pytest.</param>
    /// <param name="words">Its own words, as they are read (<see cref="Own"/>).</param>
    /// <param name="unread">Why they cannot be read; <see langword="null"/> where they can.</param>
    private static string? ProblemOf(RunnerStart start, RunnerWords words, string? unread)
        => start.Problem
            ?? (unread is null ? null : $"its args give {unread}")
            ?? words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (words.Targets.FirstOrDefault(target => target.Contains(Separator, StringComparison.Ordinal)) is { } node
                ? $"its args choose tests by node id, '{node}', and a shard is given node ids in place of the command's own: give a directory or a file"
                : null);

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests.Command)!;
        var environment = new EnvironmentVariables(tests.Command.Environment) { [OutputEncoding] = "utf-8" };

        // Which pytest runs, asked once where its own words name a file of arguments, which that version alone says it reads:
        // the listing and each shard's command are given its words as it reads them (Own), and the listing says it (Give).
        var version = start.Own.Any(word => word.StartsWith('@')) ? await VersionAsync(tests, start, environment, cancellationToken).ConfigureAwait(false) : null;
        var (own, unread) = Own(tests, start, version);

        if (ProblemOf(start, own, unread) is { } problem)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"pytest cannot be given a choice of its tests as its command gives them: {problem}. No test was run.");
        }

        IReadOnlyList<string> about = version is null ? [] : [version];

        // Which tests one process keeps no listing says: a module of the harness's own does, where Python can be told where it is.
        var grouping = !start.Before.Any(word => word.Length > 1 && word[0] == '-' && word[1] != '-' && word.AsSpan(1).IndexOfAny(ReadsNoVariable) >= 0);
        var grouped = Path.Combine(tests.Results, "pytest-groups.json");

        if (grouping)
        {
            var modules = Path.Combine(tests.Results, Groups);
            var before = environment.TryGetValue(ModulesPath, out var given) ? given : tests.Variable(ModulesPath);

            tests.Write(Path.Combine(modules, $"{Groups}.py"), ShardReporters.TextOf(ShardReporters.PytestGroups), cancellationToken);
            environment[ModulesPath] = string.IsNullOrEmpty(before) ? modules : $"{modules}{Path.PathSeparator}{before}";
            environment[ShardReporters.ReportVariable] = grouped;
        }

        var (answer, ids) = await ListedAsync([]).ConfigureAwait(false);

        // A configuration that sets verbosity_test_cases has pytest print its collection by that, over --verbosity: a tree, or a
        // count of each file. It is then asked again with the key set where it reads it, last of its overrides.
        if (answer.ExitCode == 0 && ids.Count == 0)
        {
            (answer, ids) = await ListedAsync([$"--override-ini={TestCasesVerbosity}=-1"]).ConfigureAwait(false);
        }

        if (answer.ExitCode == NoTests && ids.Count == 0)
        {
            return new TestListing([], about);
        }

        if (answer.ExitCode != 0 || ids.Count == 0)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"pytest did not list the tests it collected: {answer.Said}. No test was run.");
        }

        if (ids.FirstOrDefault(id => !Nameable(id)) is { } unnameable)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"pytest lists '{unnameable}', and no argument can choose that node id alone: one that holds '::' inside its brackets cannot be given. No test was run.");
        }

        // A node id is from pytest's root directory, and a shard's is read from where it starts: each file must be there.
        if (ids.Select(FileOf).Distinct(StringComparer.Ordinal).FirstOrDefault(file => !tests.Files.IsFileOrRaise(Path.Combine(tests.Start, file))) is { } elsewhere)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"pytest lists tests of '{elsewhere}', which is no file below where its tests start: its node ids are from its root directory, "
                + "and a shard given them would find none. Start pytest at its root directory. No test was run.");
        }

        var sources = new SourceFiles(tests.Files, tests.Start);

        var groups = grouping && tests.Wrote(grouped) ? ShardReporters.NamesOfEach(tests.ReadText(grouped)) : null;
        var ties = new Ties();
        var first = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (id, group) in (groups ?? new Dictionary<string, IReadOnlyList<string>>()).SelectMany(test => test.Value.Select(name => (test.Key, name))))
        {
            Work.Step();

            if (!first.TryAdd(group, id))
            {
                ties.Tie(id, first[group]);
            }
        }

        return new TestListing(
            [
                .. ids.Select(id => new TestUnit(id, [new ListedTest(Reported(id), id)])
                {
                    Source = sources.Name(FileOf(id)),
                    Together = groups?.ContainsKey(id) == true ? $"group of {ties.Of(id)}" : null,
                }),
            ],
            about)
        {
            OneAtATime = groups is null ? "which of its tests pytest-xdist's groups keep in one process could not be asked" : null,
        };

        static string FileOf(string id) => id[..id.IndexOf(Separator, StringComparison.Ordinal)];

        // The collection asked with what is given last, and the node ids it printed before its first blank line.
        async Task<(ShardAnswer Answer, List<string> Ids)> ListedAsync(IReadOnlyList<string> last)
        {
            var listing = start.Giving(tests.Command, own.With([.. grouping ? (string[])["-p", Groups] : [], "--collect-only", "--verbosity=-1", .. last], null, Report, Alternative)) with { Environment = environment };
            var said = await tests.Ask(listing, cancellationToken).ConfigureAwait(false);

            return (said, [.. Processes.LineSplitter.LinesOf(said.Output).TakeWhile(line => line.Length > 0).Where(line => line.Contains(Separator, StringComparison.Ordinal))]);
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
        ArgumentNullException.ThrowIfNull(listing);

        // Its words as the pytest that listed them reads them, which its listing says where they name a file of arguments.
        var version = listing.About is [var said] ? said : null;

        return GivenText.Runs(
            Runner,
            units,
            unit => Options.Placed(unit.Tests[0].Given),
            GivenText.RoomOf(tests.Command),
            ids =>
            {
                var run = next();
                var start = StartOf(run.Command)!;
                var report = Path.Combine(run.Results, ReportName);
                var (own, unread) = Own(tests, start, version);

                if (unread is not null)
                {
                    throw new HarnessException(HarnessExit.CommandFailed, $"pytest cannot be given a shard's tests as its command gives them: its args give {unread}. No test was run.");
                }

                return run with
                {
                    Command = start.Giving(run.Command, own.With([$"{Report}={report}", $"{BaseTemp}={run.Results}{BaseTempEnding}"], [.. ids], Report, Alternative, BaseTemp)),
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

    /// <inheritdoc/>
    /// <remarks>
    /// None but for a test whose class or name code makes, and where the command collects by what the graph does not read: an id is
    /// its test's file, types and name, so a test named whole that no unit is of is not listed.
    /// </remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        return ask.Collects || ask.Unheld.Any(test => test.Name is null || test.Groups?.Contains(null) == true) ? ask.UnknownTo(this, listing) : [];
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

    /// <summary>
    /// The words pytest is given of its own by <paramref name="start"/>, read as its command line is (<see cref="Options"/>),
    /// each file of arguments they name read in its place
    /// (<see cref="PytestRules.Expanded"/>): the one reading of them for what refuses a split, the listing and each shard's
    /// command - which reads them where they are, so that each shard is given them, read - as a run's are read where it is told
    /// by (<see cref="Places"/>). A version whose rules are not read leaves such a word unread, naming the version; and so does
    /// none, before pytest is asked which it is. Why they cannot be read where they cannot; its words as they stand then, for
    /// nothing is split.
    /// </summary>
    /// <param name="tests">The leg's tests: where they start, and the file system they are on.</param>
    /// <param name="start">How the command starts pytest.</param>
    /// <param name="version">
    /// Which pytest runs, as it says it (<see cref="VersionAsync"/>); <see langword="null"/> before it is asked, or where its
    /// words name no file of arguments and it is not.
    /// </param>
    private static (RunnerWords Words, string? Unread) Own(SplitTests tests, RunnerStart start, string? version)
    {
        var (expanded, unread) = PytestRules.Expanded(
            tests.Files,
            tests.Start,
            start.Own,
            version is null ? "which pytest runs is not known before it is asked"
                : PytestRules.Unknown(version) is { } unknown ? $"the pytest that runs says it is {unknown}: install one of those, or give the words that file holds in its place" : null);

        return (Options.Read(expanded ?? start.Own), unread);
    }

    /// <summary>What pytest says on stdout asked with <c>--version</c>: its version.</summary>
    private static readonly Regex VersionSaid = LinearRegex.Compile(@"^pytest (?<version>\S+)$");

    /// <summary>
    /// Which pytest the leg's command starts, as it says it asked with <c>--version</c> through the same start and in the
    /// same environment as its listing: what decides whether a file of arguments its words name is read (<see cref="Own"/>).
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="start">How the command starts pytest.</param>
    /// <param name="environment">What its listing is started with.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">It did not say which version it is: no test is run.</exception>
    private static async Task<string> VersionAsync(SplitTests tests, RunnerStart start, EnvironmentVariables environment, CancellationToken cancellationToken)
    {
        var answer = await tests.Ask(start.Giving(tests.Command, ["--version"]) with { Environment = environment }, cancellationToken).ConfigureAwait(false);

        return answer.ExitCode == 0
            && answer.Output.Split('\n').Select(line => VersionSaid.Match(line.TrimEnd('\r'))).FirstOrDefault(match => match.Success) is { } said
            ? said.Groups["version"].Value
            : throw new HarnessException(
                HarnessExit.CommandFailed,
                $"pytest did not say which version it is - {answer.Said} - so the file of arguments its command names is not read. No test was run.");
    }

    /// <summary>
    /// Why what started the run that ended as <paramref name="ended"/> may not have been pytest itself, as a clause;
    /// <see langword="null"/> where it was. Python given <c>-m pytest</c> - Python by the one rule of its programs' names
    /// (<see cref="PythonStart.Reads"/>), bare or by a path - is pytest unless where it starts holds a module or a package of
    /// pytest's name, which Python imports first, before its own installed one (<see cref="Shadows"/>); pytest's own program
    /// named bare is the one its search path finds; one named by a path is pytest only where its file is the console script
    /// an installer writes for pytest's command (<see cref="ConsoleScript"/>) - not a program of its own, such as Windows'
    /// launcher, whose script cannot be read.
    /// </summary>
    /// <param name="ended">How the run ended, and what it was started as.</param>
    private static string? Started(RedRunEnded ended)
    {
        var tests = ended.Tests;
        var program = ended.Command.Program;

        if (PythonStart.Reads(program))
        {
            return Shadows(tests.Files, tests.Start);
        }

        if (program.IndexOfAny(Separators) < 0)
        {
            return null;
        }

        string text;

        try
        {
            text = tests.Files.ReadAllText(Path.Combine(tests.Start, program));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"'{program}', which started it, could not be read, so whether it is the script an installer writes for pytest's command is not read: {ex.Message.TrimEnd('.')}";
        }

        return ConsoleScript(text)
            ? null
            : $"'{program}', which started it, is not the script an installer writes for pytest's command - a program of its own, as Windows' launcher is, is not read - so what it ran is not read";
    }

    /// <summary>
    /// Why Python given <c>-m pytest</c> in <paramref name="start"/>, which puts where it starts first on its path, may import
    /// another <c>pytest</c> there before the one it installed, as a clause - the first it finds; <see langword="null"/> where
    /// nothing there is one. Each name its importer finds a module or a package by (its <c>FileFinder</c>): a directory of
    /// pytest's name that holds a package's <c>__init__</c> - one without is part of a namespace, which an installed package
    /// goes before - then a module of its name, its source, its compiled code or an extension of Python's built for any version
    /// or system. Matched in any case, as <c>PYTHONCASEOK</c> has it matched, and whatever options Python is given: more than
    /// Python imports, never fewer. Where what is there cannot be listed, any of them may be.
    /// </summary>
    /// <param name="files">The file system where it starts is on.</param>
    /// <param name="start">Where it starts, whole.</param>
    private static string? Shadows(IFileSystem files, string start)
    {
        try
        {
            var package = Path.Combine(start, Program);

            var shadow = files.IsDirectoryOrUnlooked(package) && files.EnumerateFiles(package, recursive: false).Select(Path.GetFileName).OfType<string>().FirstOrDefault(name => Imported(name, "__init__")) is { } init
                ? $"{Program}/{init}"
                : files.EnumerateFiles(start, recursive: false).Select(Path.GetFileName).OfType<string>().FirstOrDefault(name => Imported(name));

            return shadow is null ? null : $"where it starts holds '{shadow}', which Python given {Module} {Program} imports before the pytest it installed, so what it ran is not read";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"where it starts could not be listed, so whether it holds a module of pytest's name, which Python given {Module} {Program} imports before the pytest it installed, is not read: {ex.Message.TrimEnd('.')}";
        }

        // A name the importer finds the module by: its source, compiled code or an extension, for any version or system.
        static bool Imported(string name, string module = Program)
        {
            if (!name.StartsWith(module + ".", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var suffix = name[module.Length..].ToLowerInvariant();

            return suffix is ".py" or ".pyw" or ".pyc" || suffix.EndsWith(".so", StringComparison.Ordinal) || suffix.EndsWith(".pyd", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The scripts installers write for a command of pytest's (its entry point, <c>pytest:console_main</c>), each line after
    /// its comments, blank lines and how it starts Python, a <c>'</c> for each <c>"</c>: pip's and pypa's installer's
    /// (distlib's <c>SCRIPT_TEMPLATE</c>, <c>installer.scripts</c>), and uv's.
    /// </summary>
    private static readonly string[][] ConsoleScripts =
    [
        [
            "import re",
            "import sys",
            "from pytest import console_main",
            "if __name__ == '__main__':",
            @"    sys.argv[0] = re.sub(r'(-script\.pyw|\.exe)?$', '', sys.argv[0])",
            "    sys.exit(console_main())",
        ],
        [
            "import sys",
            "from pytest import console_main",
            "if __name__ == '__main__':",
            "    if sys.argv[0].endswith('-script.pyw'):",
            "        sys.argv[0] = sys.argv[0][:-11]",
            "    elif sys.argv[0].endswith('.exe'):",
            "        sys.argv[0] = sys.argv[0][:-4]",
            "    sys.exit(console_main())",
        ],
    ];

    /// <summary>
    /// How an installer's script starts Python where the path of its program cannot stand in its first line - it holds a
    /// blank, or is too long: by the shell, which runs Python with the script, the path quoted (distlib's
    /// <c>_build_shebang</c>); followed by a line that closes the string Python reads those lines as.
    /// </summary>
    private static readonly Regex ShellStart = LinearRegex.Compile(@"^'''exec' (""[^""]+""|\S+) ""\$0"" ""\$@""$");

    /// <summary>
    /// Whether <paramref name="text"/> is the console script an installer writes for pytest's command: a first line that
    /// starts Python - by its path, through <c>env</c>, or through the shell (<see cref="ShellStart"/>) - then one of
    /// <see cref="ConsoleScripts"/>.
    /// </summary>
    /// <param name="text">The file's text.</param>
    private static bool ConsoleScript(string text)
    {
        var lines = text.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).ToList();

        if (lines is not [var first, ..] || !first.StartsWith("#!", StringComparison.Ordinal))
        {
            return false;
        }

        var shebang = first[2..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var at = 1;

        if (shebang is ["/bin/sh"])
        {
            if (lines.Count < 3 || ShellStart.Match(lines[1]) is not { Success: true } shell || lines[2] != "' '''" || !PythonStart.Reads(shell.Groups[1].Value.Trim('"')))
            {
                return false;
            }

            at = 3;
        }
        else if (shebang switch { [var alone] => alone, ["/usr/bin/env", var named] => named, _ => null } is not { } python || !PythonStart.Reads(python))
        {
            return false;
        }

        var script = lines.Skip(at).Where(line => !line.StartsWith('#')).Select(line => line.Replace('"', '\'')).ToList();

        return ConsoleScripts.Any(written => script.SequenceEqual(written, StringComparer.Ordinal));
    }

    /// <summary>
    /// Whether <paramref name="command"/> starts pytest: by its own program, as the one reading of a program's name reads it
    /// (<see cref="ProgramTable.IsNamed"/>), or by Python given <c>-m pytest</c>.
    /// </summary>
    /// <param name="command">The command.</param>
    private static RunnerStart? StartOf(TestCommand command)
    {
        return ProgramTable.IsNamed(command.Program, Program)
            ? new RunnerStart { Program = command.Program, Before = [], Own = command.Arguments }
            : PythonStart.Of(command, Program);
    }

    /// <summary>Whether a node id can be given as one argument that chooses it alone.</summary>
    /// <param name="id">The node id.</param>
    private static bool Nameable(string id)
    {
        var bracket = id.IndexOf('[', StringComparison.Ordinal);

        return bracket < 0 || id[(bracket + 1)..].IndexOf(Separator, StringComparison.Ordinal) < 0;
    }
}
