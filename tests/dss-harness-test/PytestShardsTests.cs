using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How pytest's tests are listed, given, held and reported, as 9.2.0 measured them (<c>fixtures/shards/pytest</c>);
/// what its capture holds is read by <see cref="RunnerReportsTests"/>.
/// </summary>
public sealed class PytestShardsTests : IDisposable, IListsItsFixture<PytestShards>
{
    /// <summary>
    /// What pytest prints of a collection of two, as <c>--collect-only -q</c> measured - one <c>-q</c> is <c>--verbosity=-1</c>,
    /// as the listing asks: a node id a line, a warnings summary, a count.
    /// </summary>
    private const string Collected =
        "tests/test_cart.py::test_adds\ntests/test_cart.py::test_stacked[a-1]\n\n============================= warnings summary ===============================\n"
        + "tests/test_cart.py:63: PytestUnknownMarkWarning: Unknown pytest.mark.slow\n\n-- Docs: https://docs.pytest.org/en/stable/how-to/capture-warnings.html\n2 tests collected in 0.01s\n";

    private readonly TempDirectory _temp = new();

    private readonly PytestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>What pytest's failure beyond its red tests is said after, where it ended 1.</summary>
    private const string Ends1 = "pytest ends 1 where a test failed, whatever else its run came to, and ";

    /// <summary>The line pytest ends a run of two tests, one failed, with: how they came out and how long it ran.</summary>
    private const string Summary = "========================= 1 failed, 1 passed in 0.05s ==========================\n";

    /// <summary>What is said of a run whose output shows no header of pytest's.</summary>
    private const string NoHeader = "its output shows no header of pytest's - -q and --no-header leave it out - so which plugins it ran with is not read";

    /// <summary>What is said of a run whose output does not end with pytest's summary.</summary>
    private const string NoSummary = "its output does not end with pytest's summary of how its tests came out, so what ended its run after them is not read";

    /// <summary>What is said of a test module that binds <c>pytest_plugins</c> at its top, after its path.</summary>
    private const string ModulePlugins = ", a module pytest may import for its tests, binds pytest_plugins at its top, and pytest loads the plugins it names";

    /// <summary>What a run given its tests by node id is given.</summary>
    private const string Given = "pytest|tests/test_cart.py::test_adds";

    /// <summary>
    /// pytest says a failed run's failure is its red tests' alone by its exit code 1, which it ends with only where tests it
    /// ran failed, where the run loads no plugin beyond pytest's own - here, the first way it may: the header that run printed
    /// names none it ran with - its line of them absent or empty, a line a test printed after the header none; one that names
    /// any leaves it untold, naming them, and one whose output shows no header - <c>-q</c> and <c>--no-header</c> leave it
    /// out, the latter its platform's line with it - or cannot be read leaves it unread, as one whose header names no root
    /// directory does - and its output whose summary is not its last line, as <c>-q</c> prints it, beside. Every
    /// other ending says why its run may have failed beyond them, by what pytest ends with it for, whatever it printed.
    /// </summary>
    /// <param name="exitCode">What pytest ended with; none where it ended otherwise.</param>
    /// <param name="output">
    /// What it printed: <c>plugins</c>, <c>none</c>, <c>empty</c>, <c>later</c>, <c>quiet</c>, <c>no-header</c>,
    /// <c>no-platform</c>, <c>no-root</c> or <c>unread</c> where
    /// it cannot be read.
    /// </param>
    /// <param name="beyond">Why its run may have failed beyond its red tests; empty where its failure is theirs alone.</param>
    [Theory]
    [InlineData(1, "none", "")]
    [InlineData(1, "empty", "")]
    [InlineData(1, "later", "")]
    [InlineData(1, "plugins", Ends1 + "its header names the plugins it ran with, cov-6.0.0, timeout-2.3.1")]
    [InlineData(1, "quiet", Ends1 + NoHeader + "; " + NoSummary)]
    [InlineData(1, "no-header", Ends1 + NoHeader)]
    [InlineData(1, "no-platform", Ends1 + NoHeader)]
    [InlineData(1, "no-root", Ends1 + "its header names no root directory, so neither its configuration file nor which conftest.py files pytest loads for its tests is read")]
    [InlineData(1, "unread", Ends1 + "its output could not be read, so which plugins it ran with is not read: " + PhaseOutputTests.Unread.Said)]
    [InlineData(0, "none", "pytest ended 0, which it ends with where no test it ran failed, so what failed its run is none of its tests")]
    [InlineData(2, "none", "pytest ended 2, which it ends with where its run was interrupted")]
    [InlineData(3, "none", "pytest ended 3, which it ends with at an internal error")]
    [InlineData(4, "none", "pytest ended 4, which it ends with at a usage error")]
    [InlineData(5, "none", "pytest ended 5, which it ends with where it collected no test")]
    [InlineData(9, "none", "pytest ended 9, none of the codes it ends with of its own")]
    [InlineData(null, "none", "pytest ended otherwise than with a code of its own")]
    public async Task AFailedRun_IsItsRedTestsAlone_OnlyWherePytestEnded1_AndItsHeaderNamesNoPlugin(int? exitCode, string output, string beyond)
    {
        const string Starts = "============================= test session starts ==============================\n";
        const string Versions = "platform linux -- Python 3.14.3, pytest-9.2.0, pluggy-1.6.0\n";
        const string Platform = Versions + "rootdir: {root}\nconfigfile: pytest.ini\n";
        const string Ran = "collected 2 items\n\ntests/test_cart.py .F                                                    [100%]\n";
        var printed = output switch
        {
            "plugins" => Starts + Platform + "plugins: cov-6.0.0, timeout-2.3.1\n" + Ran + Summary,
            "empty" => Starts + Platform + "plugins: \n" + Ran + Summary,
            "later" => Starts + Platform + Ran + "plugins: cov-6.0.0\n" + Summary,
            "quiet" => ".F                                                                       [100%]\n1 failed, 1 passed in 0.05s\n",
            "no-header" => Starts + Ran + Summary,
            "no-platform" => Starts + "rootdir: {root}\nplugins: \n" + Ran + Summary,
            "no-root" => Starts + Versions + Ran + Summary,
            _ => Starts + Platform + Ran + Summary,
        };
        _temp.WriteFile("pytest.ini", "[pytest]\n");
        var ended = Ended(exitCode, Shards.RootedIn(printed, _temp.Path), Tests(Given));

        Assert.Equal(beyond.Length == 0 ? null : beyond, await _strategy.BeyondAsync(output == "unread" ? ended with { Output = new PhaseOutputTests.Unread() } : ended, TestContext.Current.CancellationToken));
        Assert.Equal(
            "its exit code 1, which pytest ends with where tests it collected and ran failed - and with none of its other codes: 2 where its run "
                + "was interrupted, 3 at an internal error, 4 at a usage error, 5 where it collected no test - where its header names a final "
                + "release from 9.0.0 through 9.2; it was started as pytest "
                + "found on its search path, as the script an installer writes for pytest's command, or as Python given -m pytest where it "
                + "starts holds no module or package of pytest's name; its reports hold an outcome of each test it was to run - each a shard "
                + "was dealt, or as many as it says it collected, with no error collecting - its output says nothing between rows of ! and "
                + "ends with its summary, what it wrote to stderr, kept apart from its stdout, holds no line that holds Traceback (most "
                + "recent call last):, with which Python begins its report of an exception nothing caught, as one raised once its tests "
                + "ended writes, and that of a group of them after an indent and a margin - with -s or --capture=no a test's own such "
                + "report goes there too and leaves the run untold - and no -x, --maxfail or --stepwise "
                + "stops it early; and it loads no plugin beyond pytest's own: its "
                + "header names none, -p names none but one it unloads (no:) on its command line, in PYTEST_ADDOPTS, in an addopts -o gives "
                + "or in its configuration file's addopts, each file of arguments (@) read in place, PYTEST_PLUGINS "
                + "is not set, no test module or package's __init__.py it may import binds pytest_plugins at its top, and no conftest.py pytest "
                + "may load for its tests binds pytest_plugins or any other name that begins pytest_, a hook's, at its top - none of them "
                + "binding a name there by code no statement of it says, globals(), exec or its own module through sys.modules - one in each "
                + "directory from each path it is given - its testpaths, or where it starts, where it is given none - up to its root "
                + "directory, or past it up to where --confcutdir or its configuration file's directory stops it, "
                + "and each below a directory it is given, ignored or not, as its tree's listing lists them, but in a "
                + "directory pytest passes by - its norecursedirs, a virtual environment, __pycache__",
            _strategy.Tells);
        Assert.Null(((ITestShardStrategy)_strategy).Untold);
    }

    /// <summary>
    /// A plugin <c>-p</c> loads leaves a failed run's failure untold, naming where and which, in each place pytest reads its
    /// options: its command line, as <c>-p name</c> or <c>-pname</c>; <c>PYTEST_ADDOPTS</c> in its environment, split as
    /// pytest splits it; an <c>addopts</c> either sets with <c>-o</c> or <c>--override-ini</c>, however it is joined; and the
    /// <c>addopts</c> of the configuration file its header names from its root directory, wherever that file is, read by the
    /// owner of pytest's configuration - a pytest.ini's or a pyproject.toml's. One <c>-p no:</c> unloads loads none. A place
    /// that cannot be read as pytest reads it, and a configuration file that cannot be read, leave it unread - the latter
    /// once, its testpaths none, where it is given nothing - as one outside its tree does what pytest loads up to its
    /// directory; every reason is said, in that order.
    /// </summary>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="options">What <c>PYTEST_ADDOPTS</c> holds; none where it is not set.</param>
    /// <param name="config">The configuration file its header names; none where it names none.</param>
    /// <param name="file">What that file holds; none where there is no such file.</param>
    /// <param name="beyond">
    /// Why its run may have failed beyond its red tests, after what pytest ends 1 for, why the file could not be read as
    /// <c>{missing}</c>; empty where it may not.
    /// </param>
    [Theory]
    [InlineData(Given + "|-p|no:cacheprovider", null, "pytest.ini", "[pytest]\n", "")]
    [InlineData("pytest|-p|tests.plug|tests/test_cart.py::test_adds", null, "pytest.ini", "[pytest]\n", "its command line loads the plugin tests.plug with -p")]
    [InlineData("pytest|-ptests.plug|-p|cov|tests/test_cart.py::test_adds", null, "pytest.ini", "[pytest]\n", "its command line loads the plugins tests.plug, cov with -p")]
    [InlineData(Given, "-p xdist -p no:randomly", "pytest.ini", "[pytest]\n", "PYTEST_ADDOPTS in its environment loads the plugin xdist with -p")]
    [InlineData(Given, "-p 'xdist", "pytest.ini", "[pytest]\n", "PYTEST_ADDOPTS in its environment cannot be read as pytest reads it - something in it never closes - so which plugins it loads is not read")]
    [InlineData(Given, null, "pytest.ini", "[pytest]\naddopts = -p tests.plug -q\n", "the addopts of 'pytest.ini', its configuration file, loads the plugin tests.plug with -p")]
    [InlineData(Given, null, "pytest.ini", "[pytest]\naddopts = -p no:cacheprovider\n", "")]
    [InlineData(Given, null, "pytest.ini", "[pytest]\naddopts = -p 'tests.plug\n", "the addopts of 'pytest.ini', its configuration file, cannot be read as pytest reads it - something in it never closes - so which plugins it loads is not read")]
    [InlineData(Given, null, "pyproject.toml", "[tool.pytest.ini_options]\naddopts = [\"-p\", \"tests.plug\"]\n", "the addopts of 'pyproject.toml', its configuration file, loads the plugin tests.plug with -p")]
    [InlineData(Given, null, "pyproject.toml", "[tool.pytest.ini_options]\naddopts = \"-p tests.plug\n", "the addopts of 'pyproject.toml', its configuration file, cannot be read as pytest reads it - something in it never closes - so which plugins it loads is not read")]
    [InlineData("pytest|-o|addopts=-p tests.plug|tests/test_cart.py::test_adds", null, "pytest.ini", "[pytest]\n", "the addopts that its command line sets with -o loads the plugin tests.plug with -p")]
    [InlineData("pytest|-oaddopts=-p tests.plug|tests/test_cart.py::test_adds", null, "pytest.ini", "[pytest]\n", "the addopts that its command line sets with -o loads the plugin tests.plug with -p")]
    [InlineData(Given, "--override-ini='addopts=-p tests.plug'", "pytest.ini", "[pytest]\n", "the addopts that PYTEST_ADDOPTS in its environment sets with -o loads the plugin tests.plug with -p")]
    [InlineData(Given, null, "pytest.ini", null, "its configuration file, 'pytest.ini', could not be read, so which plugins its addopts load is not read: {missing}")]
    [InlineData("pytest", null, "pytest.ini", null, "its configuration file, 'pytest.ini', could not be read, so which plugins its addopts load is not read: {missing}")]
    [InlineData(Given, null, "sub/pytest.ini", "[pytest]\naddopts = -p tests.plug\n", "the addopts of 'sub/pytest.ini', its configuration file, loads the plugin tests.plug with -p")]
    [InlineData(Given, null, "../pytest.ini", null, "its configuration file, '../pytest.ini', could not be read, so which plugins its addopts load is not read: {missing}; its configuration file, '../pytest.ini', is not in its tree, so which conftest.py files pytest loads up to its directory is not read")]
    [InlineData("pytest|-p|cov|tests/test_cart.py::test_adds", "-p xdist", "pytest.ini", "[pytest]\naddopts = -p tests.plug\n", "its command line loads the plugin cov with -p; PYTEST_ADDOPTS in its environment loads the plugin xdist with -p; the addopts of 'pytest.ini', its configuration file, loads the plugin tests.plug with -p")]
    public async Task AFailedRun_IsUntold_WhereMinusPLoadsAPlugin_InEachPlacePytestReadsItsOptions(string line, string? options, string config, string? file, string beyond)
    {
        if (file is not null)
        {
            _temp.WriteFile(config, file);
        }

        // A configuration file that is not there could not be read, as its file system says.
        var tests = Tests(line);
        var missing = beyond.Contains("{missing}", StringComparison.Ordinal)
            ? Assert.ThrowsAny<IOException>(() => Core.FileSystem.WholeFiles.ReadAllText(tests.Files, Path.Combine(tests.Start, config))).Message.TrimEnd('.')
            : string.Empty;
        var ended = Ended(1, Printed(config), tests) with
        {
            Variables = options is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["PYTEST_ADDOPTS"] = options },
        };

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond.Replace("{missing}", missing, StringComparison.Ordinal), await _strategy.BeyondAsync(ended, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// <c>PYTEST_PLUGINS</c> set in a failed run's environment leaves its failure untold, by its name in every spelling of it,
    /// whatever it holds; one it is started without loads none.
    /// </summary>
    /// <param name="name">The variable's name as it is spelled; none where none is given.</param>
    /// <param name="value">What it holds; none where it is started without it.</param>
    /// <param name="beyond">Why its run may have failed beyond its red tests, after what pytest ends 1 for; empty where it may not.</param>
    [Theory]
    [InlineData(null, null, "")]
    [InlineData("PYTEST_PLUGINS", null, "")]
    [InlineData("PYTEST_PLUGINS", "tests.plug", "PYTEST_PLUGINS is set in its environment, and pytest loads each plugin it names")]
    [InlineData("PYTEST_PLUGINS", "", "PYTEST_PLUGINS is set in its environment, and pytest loads each plugin it names")]
    [InlineData("pytest_plugins", "tests.plug", "pytest_plugins is set in its environment, and pytest loads each plugin it names")]
    public async Task AFailedRun_IsUntold_WherePytestPluginsIsSetInItsEnvironment(string? name, string? value, string beyond)
    {
        _temp.WriteFile("pytest.ini", "[pytest]\n");

        var ended = Ended(1, Printed("pytest.ini"), Tests(Given)) with
        {
            Variables = name is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { [name] = value },
        };

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond, await _strategy.BeyondAsync(ended, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A conftest.py pytest may load for a failed run's tests leaves its failure untold where it binds a name at its top that
    /// begins <c>pytest_</c>, as the graph's reading of Python reads it: its <c>pytest_plugins</c>, and a hook it declares or
    /// imports alike; one that holds fixtures alone, and one pytest loads for none of them, leave it told. Those it may load
    /// are one in each directory from each path it is given - a node id by its file - up to its root directory, and past it
    /// up to where <c>--confcutdir</c> stops it; and each below a directory it is given - in whatever case, with a slash
    /// after it or not - as the tree's own listing names them, which a run given files alone, or node ids, lists none of;
    /// where it is given nothing, below each of its <c>testpaths</c>, and below where it starts where they are none, or
    /// one may not be there. One that cannot be read, or is not read whole - a bracket that never closes, a <c>*</c> import
    /// - leaves it unread, as one the listing names in another encoding than UTF-8 does, a listing that fails, a path given
    /// outside its tree or one that may be an option's value, testpaths that never close, what <c>--pyargs</c> finds as
    /// modules, and what the listing names below a directory it is given as one entry that may be a directory pytest collects
    /// in - a repository of its own, a submodule or a link, or a file named in another encoding - but in a directory pytest
    /// passes by. A test module or a package's <c>__init__.py</c> pytest may import for its tests leaves it untold where it
    /// binds <c>pytest_plugins</c> at its top, whose plugins pytest loads with it - never by a hook, which pytest calls of no
    /// test module: each file it is given, the <c>__init__.py</c> of each directory a conftest.py it may load may be in, and
    /// below a directory it is given each <c>__init__.py</c> and each module its <c>python_files</c> name - its configuration
    /// file's, pytest's own where it sets none, and each <c>-o</c> sets - or each module where a pattern of them cannot be
    /// matched, but in a directory it passes by, though it loads the conftest.py of one; one that cannot be read, or is not
    /// read whole, leaves it unread. A module that may bind a name at its top by
    /// code no statement of it says - a write through <c>globals()</c>, code <c>exec</c> runs, its own module through
    /// <c>sys.modules</c>, a <c>__getattr__</c> of its own - is not read whole; one a function binds there by a
    /// <c>global</c> statement binds it.
    /// </summary>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="config">What its pytest.ini holds.</param>
    /// <param name="conftest">Where a conftest.py, a test module or a package's module is, from where its tests start; none where there is none.</param>
    /// <param name="code">
    /// What it holds; <c>held</c> where it cannot be read, <c>unlisted</c> where its tree cannot be listed, <c>latin</c> where
    /// its listing names it in another encoding; <c>nested</c> where its listing names its directory alone as a repository of
    /// its own, <c>linked</c> as one entry, and <c>latin-file</c> where it names a file in another encoding beside it alone.
    /// </param>
    /// <param name="beyond">Why its run may have failed beyond its red tests, after what pytest ends 1 for; empty where it may not.</param>
    [Theory]
    [InlineData(Given, Ini, null, null, "")]
    [InlineData(Given, Ini, "conftest.py", Fixtures, "")]
    [InlineData(Given, Ini, "conftest.py", "pytest_plugins = [\"tests.plug\"]\n", "'conftest.py', which pytest may load for its tests, binds pytest_plugins at its top" + Hook)]
    [InlineData(Given, Ini, "tests/conftest.py", "def pytest_runtest_setup(item):\n    pass\n", "'tests/conftest.py', which pytest may load for its tests, binds pytest_runtest_setup at its top" + Hook)]
    [InlineData(Given, Ini, "tests/conftest.py", "from tests.hooks import pytest_configure\n", "'tests/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest|tests/unit/test_x.py::test_x", Ini, "tests/conftest.py", Configure, "'tests/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData(Given, Ini, "other/conftest.py", Configure, "")]
    [InlineData(Given, Ini, "tests/unit/conftest.py", Configure, "")]
    [InlineData("pytest|tests/unit/test_x.py::test_x", Ini, "tests/unit/conftest.py", "pytest_plugins = \"tests.plug\"\n\n\ndef pytest_configure(config):\n    pass\n", "'tests/unit/conftest.py', which pytest may load for its tests, binds pytest_plugins, pytest_configure at its top" + Hook)]
    [InlineData(Given, Ini, "conftest.py", "from tests.hooks import *\n", "'conftest.py', which pytest may load for its tests, is not read whole - a * import at its top binds names it does not say - so whether it loads a plugin or is one is not read")]
    [InlineData(Given, Ini, "conftest.py", "hooks = [\n", "'conftest.py', which pytest may load for its tests, is not read whole - its line 1 holds a bracket that never closes: what follows it is read as held in it - so whether it loads a plugin or is one is not read")]
    [InlineData(Given, Ini, "tests/conftest.py", "held", "'tests/conftest.py', which pytest may load for its tests, could not be read, so whether it loads a plugin or is one is not read: it is held")]
    [InlineData(Given, Ini, "conftest.py", "globals()[\"pytest_configure\"] = print\n", "'conftest.py', which pytest may load for its tests, is not read whole - its line 1 holds a call of globals, whose names are the module's, by which its code may bind a name at its top that no statement of it says - so whether it loads a plugin or is one is not read")]
    [InlineData(Given, Ini, "conftest.py", "import sys\n\nsetattr(sys.modules[__name__], \"pytest_configure\", print)\n", "'conftest.py', which pytest may load for its tests, is not read whole - its line 3 holds its own module reached through sys.modules, whose attributes are its names, by which its code may bind a name at its top that no statement of it says - so whether it loads a plugin or is one is not read")]
    [InlineData(Given, Ini, "conftest.py", "def __getattr__(name):\n    return print\n", "'conftest.py', which pytest may load for its tests, is not read whole - its top binds __getattr__, by which its module answers for names no statement of it binds - so whether it loads a plugin or is one is not read")]
    [InlineData(Given, Ini, "conftest.py", "def plug():\n    global pytest_plugins\n    pytest_plugins = [\"tests.plug\"]\n", "'conftest.py', which pytest may load for its tests, binds pytest_plugins at its top" + Hook)]
    [InlineData(Given, Ini, "tests/test_cart.py", "pytest_plugins = [\"tests.plug\"]\n", "'tests/test_cart.py'" + ModulePlugins)]
    [InlineData(Given, Ini, "tests/test_cart.py", "def pytest_configure(config):\n    pass\n", "")]
    [InlineData(Given, Ini, "tests/__init__.py", "pytest_plugins = \"tests.plug\"\n", "'tests/__init__.py'" + ModulePlugins)]
    [InlineData(Given, Ini, "__init__.py", "pytest_plugins = \"tests.plug\"\n", "'__init__.py'" + ModulePlugins)]
    [InlineData(Given, Ini, "other/__init__.py", "pytest_plugins = \"tests.plug\"\n", "")]
    [InlineData(Given, Ini, "tests/test_cart.py", "from tests.helpers import *\n", "'tests/test_cart.py', a module pytest may import for its tests, is not read whole - a * import at its top binds names it does not say - so whether it loads a plugin is not read")]
    [InlineData(Given, Ini, "tests/test_cart.py", "exec(\"pytest_plugins = ['tests.plug']\")\n", "'tests/test_cart.py', a module pytest may import for its tests, is not read whole - its line 1 holds a call of exec, whose code a string holds, by which its code may bind a name at its top that no statement of it says - so whether it loads a plugin is not read")]
    [InlineData(Given, Ini, "tests/test_cart.py", "held", "'tests/test_cart.py', a module pytest may import for its tests, could not be read, so whether it loads a plugin is not read: it is held")]
    [InlineData("pytest|tests", Ini, "tests/unit/test_more.py", "pytest_plugins = [\"tests.plug\"]\n", "'tests/unit/test_more.py'" + ModulePlugins)]
    [InlineData("pytest|tests", Ini, "tests/unit/__init__.py", "pytest_plugins = [\"tests.plug\"]\n", "'tests/unit/__init__.py'" + ModulePlugins)]
    [InlineData("pytest|tests", Ini, "tests/unit/helpers.py", "pytest_plugins = [\"tests.plug\"]\n", "")]
    [InlineData("pytest|tests", Ini, "tests/build/test_more.py", "pytest_plugins = [\"tests.plug\"]\n", "")]
    [InlineData("pytest|tests", "[pytest]\nnorecursedirs = testdata\n", "tests/testdata/test_more.py", "pytest_plugins = [\"tests.plug\"]\n", "")]
    [InlineData("pytest|tests", "[pytest]\npython_files = check_*.py\n", "tests/unit/check_more.py", "pytest_plugins = [\"tests.plug\"]\n", "'tests/unit/check_more.py'" + ModulePlugins)]
    [InlineData("pytest|tests", "[pytest]\npython_files = check_*.py\n", "tests/unit/test_more.py", "pytest_plugins = [\"tests.plug\"]\n", "")]
    [InlineData("pytest|-o|python_files=helpers.py|tests", Ini, "tests/unit/helpers.py", "pytest_plugins = [\"tests.plug\"]\n", "'tests/unit/helpers.py'" + ModulePlugins)]
    [InlineData("pytest|-o|python_files=C:x.py|tests", Ini, "tests/unit/helpers.py", "pytest_plugins = [\"tests.plug\"]\n", "'tests/unit/helpers.py'" + ModulePlugins)]
    [InlineData("pytest|tests", Ini, "tests/unit/conftest.py", Configure, "'tests/unit/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest|tests", Ini, "tests/unit/conftest.py", Fixtures, "")]
    [InlineData("pytest|tests/", Ini, "tests/unit/conftest.py", Configure, "'tests/unit/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest|Tests", Ini, "tests/unit/conftest.py", Configure, "'tests/unit/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest|tests/test_cart.py", Ini, "tests/unit/conftest.py", "unlisted", "")]
    [InlineData("pytest|tests", Ini, "tests/sub/conftest.py", "nested", "'tests/sub', below a directory it is given, is a repository of its own, whose files its tree's listing does not name, so which conftest.py files pytest loads in it is not read")]
    [InlineData("pytest|tests", Ini, "tests/node_modules/conftest.py", "nested", "")]
    [InlineData("pytest|tests", Ini, "tests/sub/conftest.py", "linked", "'tests/sub', below a directory it is given, is a directory its tree's listing names as one entry - a submodule, or a link - so which conftest.py files pytest loads in it is not read")]
    [InlineData("pytest|tests", Ini, "tests/sub/conftest.py", "latin-file", "'tests/\\351.py', below a directory it is given, is not named in UTF-8, so whether pytest collects in it is not read")]
    [InlineData("pytest|tests/gone.py::test_x", Ini, "tests/unit/conftest.py", "unlisted", "")]
    [InlineData("pytest|tests", Ini, "other/conftest.py", Configure, "")]
    [InlineData("pytest|tests", Ini, "tests/unit/conftest.py", "unlisted", "its tree's files could not be listed, so which conftest.py files pytest loads below the directories it is given is not read: git could not list them")]
    [InlineData("pytest|tests", Ini, "tests/unit/conftest.py", "latin", "'tests/\\351/conftest.py', which pytest may load for its tests, is not named in UTF-8, so whether it loads a plugin or is one is not read")]
    [InlineData("pytest", Ini, "other/conftest.py", Configure, "'other/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest", "[pytest]\ntestpaths = tests\n", "other/conftest.py", Configure, "")]
    [InlineData("pytest", "[pytest]\ntestpaths = tests\n", "tests/unit/conftest.py", Configure, "'tests/unit/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest", "[pytest]\ntestpaths = gone\n", "other/conftest.py", Configure, "'other/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest", "[pytest]\ntestpaths = test*\n", "other/conftest.py", Configure, "'other/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest|-o|testpaths=gone", "[pytest]\ntestpaths = tests\n", "other/conftest.py", Configure, "'other/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook)]
    [InlineData("pytest", "[pytest]\ntestpaths = 'tests\n", null, null, "the testpaths of 'pytest.ini', its configuration file, cannot be read as pytest reads it - something in it never closes - so which conftest.py files pytest loads for its tests is not read")]
    [InlineData("pytest|-o|testpaths='tests", Ini, null, null, "the testpaths that its command line sets with -o cannot be read as pytest reads it - something in it never closes - so which conftest.py files pytest loads for its tests is not read")]
    [InlineData("pytest|--confcutdir=tests|tests/unit/test_x.py::test_x", Ini, null, null, "")]
    [InlineData("pytest|--confcutdir=..|tests/test_cart.py::test_adds", Ini, null, null, "its command line gives --confcutdir '..', which is not in its tree, so which conftest.py files pytest loads up to it is not read")]
    [InlineData("pytest|../tests/test_cart.py::test_adds", Ini, null, null, "it is given '../tests/test_cart.py::test_adds', which is not in its tree, so which conftest.py files pytest loads for it is not read")]
    [InlineData("pytest|--pyargs|pkg.tests", Ini, null, null, "its command line gives --pyargs, with which pytest finds what it is given as modules where Python imports them, so which conftest.py files it loads for them is not read")]
    [InlineData("pytest|--strange|tests", Ini, null, null, "its command line gives '--strange tests', and nothing says whether that is an option and its value or a test beside it, so which conftest.py files pytest loads for its tests is not read")]
    public async Task AFailedRun_IsUntold_WhereAConftestPytestMayLoadForItsTests_LoadsAPluginOrIsOne(string line, string config, string? conftest, string? code, string beyond)
    {
        _temp.WriteFile("pytest.ini", config);
        _temp.WriteFile("tests/test_cart.py", "def test_adds():\n    pass\n");

        if (conftest is not null && code is not ("unlisted" or "latin" or "nested" or "latin-file"))
        {
            _temp.WriteFile(conftest, code is "held" or "linked" ? Configure : code!);
        }

        var tests = Tests(line);

        tests = code switch
        {
            "held" => tests with { Files = new Held(tests.Files, _temp.Combine(conftest!)) },
            "unlisted" => tests with { Listed = _ => throw DssHarness.Core.Git.GitFailure.Of("git could not list them.") },
            "nested" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName(Path.GetDirectoryName(conftest)!.Replace('\\', '/') + "/", IsUtf8: true)]) },
            "linked" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName(Path.GetDirectoryName(conftest)!.Replace('\\', '/'), IsUtf8: true)]) },
            "latin-file" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName("tests/\uFFFD.py", IsUtf8: false) { Quoted = "tests/\\351.py" }]) },
            "latin" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName("tests/�/conftest.py", IsUtf8: false) { Quoted = "tests/\\351/conftest.py" }]) },
            _ => tests,
        };

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond, await _strategy.BeyondAsync(Ended(1, Printed("pytest.ini"), tests), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A failed run's conftest.py files are read in its tree, by its own listing, so a run whose root directory, or where its
    /// tests start, is not in it leaves them unread; one whose root directory is below its tree's is read up to there.
    /// </summary>
    [Fact]
    public async Task AFailedRun_IsUntold_WhereItsRootDirectoryOrItsStartIsNotInItsTree()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        _temp.WriteFile("pytest.ini", "[pytest]\n");
        _temp.WriteFile("conftest.py", Configure);

        var tests = Tests(Given);
        var elsewhere = Path.Combine(Path.GetDirectoryName(_temp.Path)!, "elsewhere");
        var below = tests with { Tree = _temp.Combine("sub") };

        Assert.Equal(
            Ends1 + $"its root directory, '{elsewhere}', is not in its tree, so which conftest.py files pytest loads for its tests is not read",
            await _strategy.BeyondAsync(Ended(1, Printed(string.Empty).Replace(_temp.Path, elsewhere, StringComparison.Ordinal), tests), cancellationToken));
        Assert.Equal(
            Ends1 + $"its tests start in '{_temp.Path}', which is not in its tree, so which conftest.py files pytest loads for them is not read",
            await _strategy.BeyondAsync(Ended(1, Printed(string.Empty).Replace(_temp.Path, _temp.Combine("sub"), StringComparison.Ordinal), below), cancellationToken));
        Assert.Equal(
            Ends1 + "'conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook,
            await _strategy.BeyondAsync(Ended(1, Printed(string.Empty), tests), cancellationToken));
    }

    /// <summary>
    /// The conftest.py files pytest may load for a failed run's tests are read up to the highest directory it may stop at -
    /// its root directory, its configuration file's and each <c>--confcutdir</c> names - so one above its root directory is
    /// read where its configuration file, or <c>--confcutdir</c>, is above it too, and left out where neither is, one that
    /// stops it below its root directory leaving its root directory's read. One below where it starts is read where it is
    /// given nothing and starts elsewhere than its root directory, whose testpaths pytest reads only there, as where it has
    /// no configuration file to give it any, and where one of its testpaths is a pattern that may match nothing, wherever a
    /// path it spells is. Below a directory it is given, one in a directory pytest passes by as it collects is left out: one
    /// its norecursedirs names by a pattern of its name - pytest's own where its configuration file sets none, even an empty
    /// list of them set, or one that never closes; each -o sets one it may read; as fnmatch matches it on every system,
    /// letters' case as written and in lower case alike; one of a path read past, a class's separator among them - a virtual
    /// environment unless --collect-in-virtualenv is given, and __pycache__; but never one it is given or above one, in any
    /// case, nor below the plain part of a pattern, one given whole there too, and the conftest.py of one right below a
    /// directory it is given whose name begins test, never of one deeper.
    /// </summary>
    /// <param name="root">Its root directory, from where its tests start.</param>
    /// <param name="config">Its configuration file as its header names it, from its root directory; empty where it names none.</param>
    /// <param name="ini">What that file holds.</param>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="hooked">Each file it holds - each conftest.py one that declares a hook - from where its tests start, parted by <c>|</c>.</param>
    /// <param name="beyond">Each conftest.py that is said to bind one, parted by <c>|</c>; empty where none is.</param>
    [Theory]
    [InlineData("tests", "", "", Given, "conftest.py", "")]
    [InlineData("tests", "", "", Given, "conftest.py|tests/conftest.py", "tests/conftest.py")]
    [InlineData("tests", "../pytest.ini", Ini, Given, "conftest.py", "conftest.py")]
    [InlineData("tests", "", "", "pytest|--confcutdir=.|tests/test_cart.py::test_adds", "conftest.py", "conftest.py")]
    [InlineData("tests", "", "", "pytest|--confcutdir=tests/unit|tests/test_cart.py::test_adds", "conftest.py|tests/conftest.py", "tests/conftest.py")]
    [InlineData("tests", "pytest.ini", "[pytest]\ntestpaths = tests\n", "pytest", "other/conftest.py", "other/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\ntestpaths = tests\n", "pytest", "other/conftest.py", "")]
    [InlineData("", "", "", "pytest", "other/conftest.py", "other/conftest.py")]
    [InlineData("", "", "", "pytest|tests", "tests/build/conftest.py", "")]
    [InlineData("", "pytest.ini", Ini, "pytest|tests", "tests/build/conftest.py", "")]
    [InlineData("", "", "", "pytest|tests", "tests/.venv/lib/conftest.py", "")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs = vendored\n", "pytest|tests", "tests/build/conftest.py|tests/vendored/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs =\n", "pytest|tests", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pyproject.toml", "[tool.pytest.ini_options]\nnorecursedirs = []\n", "pytest|tests", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "", "", "pytest|-o|norecursedirs=other|tests", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs = Build\n", "pytest|tests", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs = [!b]uild\n", "pytest|tests", "tests/Build/conftest.py", "tests/Build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs = 'build\n", "pytest|tests", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs = tests/build\n", "pytest|tests", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs = [/-9]*\n", "pytest|tests", "tests/2024/conftest.py", "tests/2024/conftest.py")]
    [InlineData("", "", "", "pytest|tests", "tests/env/pyvenv.cfg|tests/env/lib/conftest.py", "")]
    [InlineData("", "", "", "pytest|tests", "tests/env/conda-meta/history|tests/env/lib/conftest.py", "")]
    [InlineData("", "", "", "pytest|--collect-in-virtualenv|tests", "tests/env/pyvenv.cfg|tests/env/lib/conftest.py", "tests/env/lib/conftest.py")]
    [InlineData("", "", "", "pytest|tests", "tests/__pycache__/conftest.py", "")]
    [InlineData("", "pytest.ini", "[pytest]\nnorecursedirs = test_data\n", "pytest|tests", "tests/test_data/conftest.py|tests/test_data/deep/conftest.py|tests/unit/test_data/conftest.py", "tests/test_data/conftest.py")]
    [InlineData("", "", "", "pytest|tests|tests/build/unit", "tests/build/other/conftest.py", "tests/build/other/conftest.py")]
    [InlineData("", "", "", "pytest|Tests|Tests/Build/unit", "tests/build/other/conftest.py", "tests/build/other/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\ntestpaths = tests/*\n", "pytest", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\ntestpaths = tests/* tests\n", "pytest", "tests/build/conftest.py", "tests/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\ntestpaths = tests/*/build tests/unit\n", "pytest", "tests/unit/build/conftest.py", "tests/unit/build/conftest.py")]
    [InlineData("", "pytest.ini", "[pytest]\ntestpaths = tests/[x]\n", "pytest", "tests/[x]/conftest.py|other/conftest.py", "other/conftest.py|tests/[x]/conftest.py")]
    public async Task AFailedRun_ReadsTheConftestsPytestMayLoad_UpToWhereItMayStop_AndWhereItMayCollect(string root, string config, string ini, string line, string hooked, string beyond)
    {
        _temp.WriteFile("tests/test_cart.py", "def test_adds():\n    pass\n");

        if (config.Length > 0)
        {
            _temp.WriteFile(Path.GetRelativePath(_temp.Path, Path.GetFullPath(Path.Combine(_temp.Path, root, config))), ini);
        }

        foreach (var conftest in hooked.Split('|'))
        {
            _temp.WriteFile(conftest, Configure);
        }

        Assert.Equal(
            beyond.Length == 0 ? null : Ends1 + string.Join("; ", beyond.Split('|').Select(conftest => $"'{conftest}', which pytest may load for its tests, binds pytest_configure at its top" + Hook)),
            await _strategy.BeyondAsync(Ended(1, Printed(config, _temp.Combine(root)), Tests(line)), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A failed run is read where the pytest its header names is one whose rules are read, its final releases from 9.0.0
    /// through 9.2: any other - a pre-release, a development build, an older or a newer one - leaves it untold, naming it. A
    /// virtual environment it passes by is one by its <c>pyvenv.cfg</c> or by a conda environment's history, never by an
    /// activate script; and a file of arguments its command names is not read of any other version.
    /// </summary>
    /// <param name="version">The version of pytest its header names.</param>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="files">
    /// Each file there, from where its tests start, parted by <c>|</c>: a conftest.py that declares a hook, a pytest.ini that
    /// sets nothing and its configuration file, a file of arguments that loads a plugin; any other empty.
    /// </param>
    /// <param name="beyond">Why its run may have failed beyond its red tests, after what pytest ends 1 for; empty where it may not.</param>
    [Theory]
    [InlineData("9.2.0", Given, "", "")]
    [InlineData("9.2.7", Given, "", "")]
    [InlineData("9.0.0", Given, "", "")]
    [InlineData("9.3.0", Given, "", "its header names pytest 9.3.0, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are")]
    [InlineData("10.0.0", Given, "", "its header names pytest 10.0.0, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are")]
    [InlineData("8.4.2", Given, "", "its header names pytest 8.4.2, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are")]
    [InlineData("9.1", Given, "", "its header names pytest 9.1, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are")]
    [InlineData("9.1.0rc1", Given, "", "its header names pytest 9.1.0rc1, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are")]
    [InlineData("9.2.1.dev3+g0123abc", Given, "", "its header names pytest 9.2.1.dev3+g0123abc, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are")]
    [InlineData("9.0.0", "pytest|tests", "tests/env/bin/activate|tests/env/lib/conftest.py", UnknownEnvironment)]
    [InlineData("9.0.0", "pytest|tests", "tests/env/pyvenv.cfg|tests/env/lib/conftest.py", "")]
    [InlineData("9.0.0", "pytest|tests", "tests/env/conda-meta/history|tests/env/lib/conftest.py", "")]
    [InlineData("9.0.0", "pytest|@args.txt", "args.txt", "its command line loads the plugin tests.plug with -p")]
    [InlineData("8.4.2", "pytest|@args.txt", "args.txt", "its header names pytest 8.4.2, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are; its command line gives '@args.txt', which names the file of arguments 'args.txt', and which version ran is not read, so which plugins it loads is not read")]
    public async Task AFailedRun_IsReadByTheRulesOfThePytestItsHeaderNames_AndUntoldOfAnyOther(string version, string line, string files, string beyond)
    {
        foreach (var file in files.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            _temp.WriteFile(file, Path.GetFileName(file) switch
            {
                "conftest.py" => Configure,
                "pytest.ini" => Ini,
                "args.txt" => "-p\ntests.plug\ntests/test_cart.py::test_adds\n",
                _ => string.Empty,
            });
        }

        var tests = Tests(line);
        var config = files.Split('|').Contains("pytest.ini", StringComparer.Ordinal) ? "pytest.ini" : string.Empty;

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond, await _strategy.BeyondAsync(Ended(1, Printed(config, version: version), tests), TestContext.Current.CancellationToken));
    }

    /// <summary>What is said of the conftest.py of a virtual environment its version does not know as one.</summary>
    private const string UnknownEnvironment = "'tests/env/lib/conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook;

    /// <summary>
    /// A word that begins with <c>@</c> is read as pytest reads it: as the file of arguments it names from where pytest
    /// starts, its words one a line in its place - each line's end any of those Python parts lines at, a last line that ends
    /// with none a word too - on its command line, in <c>PYTEST_ADDOPTS</c>, in its configuration file's <c>addopts</c> alike -
    /// and the file's own such words in turn; what they give is read as any other words are. A
    /// file that cannot be read, or is read inside itself, leaves it untold, naming it.
    /// </summary>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="options">What <c>PYTEST_ADDOPTS</c> holds; none where it is not set.</param>
    /// <param name="config">What its pytest.ini holds.</param>
    /// <param name="arguments">What <c>args.txt</c> holds; none where there is no such file.</param>
    /// <param name="beyond">
    /// Why its run may have failed beyond its red tests, after what pytest ends 1 for, why the file could not be read as
    /// <c>{missing}</c>; empty where it may not.
    /// </param>
    [Theory]
    [InlineData("pytest|@args.txt", null, Ini, "-p\ntests.plug\ntests/test_cart.py::test_adds\n", "its command line loads the plugin tests.plug with -p")]
    [InlineData("pytest|@args.txt", null, Ini, "-k\nadds\r\ntests/test_cart.py::test_adds", "")]
    [InlineData("pytest|@args.txt", null, Ini, "-x\r\ntests/test_cart.py::test_adds", "its command line gives -x, with which pytest stops before its last test")]
    [InlineData("pytest|@args.txt", null, Ini, "--confcutdir=..\ntests/test_cart.py::test_adds\n", "its command line gives --confcutdir '..', which is not in its tree, so which conftest.py files pytest loads up to it is not read")]
    [InlineData("pytest|@args.txt", null, Ini, "@args.txt\n", "its command line gives '@args.txt', a file of arguments read inside itself, which pytest never ends reading, so which plugins it loads is not read")]
    [InlineData("pytest|@gone.txt", null, Ini, null, "its command line gives '@gone.txt', a file of arguments that could not be read: {missing}, so which plugins it loads is not read")]
    [InlineData(Given, "@args.txt", Ini, "-p\ntests.plug\n", "PYTEST_ADDOPTS in its environment loads the plugin tests.plug with -p")]
    [InlineData(Given, null, "[pytest]\naddopts = @args.txt\n", "-p\ntests.plug", "the addopts of 'pytest.ini', its configuration file, loads the plugin tests.plug with -p")]
    public async Task AFileOfArguments_IsReadInItsPlace_AsPytestReadsIt(string line, string? options, string config, string? arguments, string beyond)
    {
        _temp.WriteFile("pytest.ini", config);

        if (arguments is not null)
        {
            _temp.WriteFile("args.txt", arguments);
        }

        var tests = Tests(line);
        var missing = beyond.Contains("{missing}", StringComparison.Ordinal)
            ? Assert.ThrowsAny<IOException>(() => tests.Files.ReadAllText(Path.GetFullPath(Path.Combine(tests.Start, "gone.txt")))).Message.TrimEnd('.')
            : string.Empty;
        var ended = Ended(1, Printed("pytest.ini"), tests) with
        {
            Variables = options is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["PYTEST_ADDOPTS"] = options },
        };

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond.Replace("{missing}", missing, StringComparison.Ordinal), await _strategy.BeyondAsync(ended, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A failed run is its red tests' alone only where it ran each test it was to run and nothing ended it beside them: its
    /// reports hold an outcome of each, as what read them says - one that holds fewer, or whose count is not read, leaves it
    /// untold - its output says nothing between rows of <c>!</c> - where pytest says it stopped early, was interrupted, or a
    /// test asked it to exit - and ends with its summary, not with what Python printed after it; what it wrote to stderr,
    /// kept apart, holds no report of Python's of an exception nothing caught - one raised as it cleaned up, which Python
    /// reports on stderr while the summary waits in stdout's buffer, so the summary comes last all the same - and was kept
    /// apart at all; and no option that stops it early is given in any place pytest reads its options.
    /// </summary>
    /// <param name="output">
    /// What it printed: <c>summary</c>, ending with its summary; <c>stopped</c> and <c>exit</c>, saying it stopped early or a
    /// test asked it to exit between rows of <c>!</c>; <c>after</c>, with a line after its summary; <c>traceback</c>, Python's
    /// report of an exception on stderr, its summary last; <c>group</c>, its report of a group of them so, no line of it
    /// beginning with the header; <c>nested</c>, of a group in a group; <c>warned</c>, a warning on stderr; <c>woven</c>, its
    /// summary last with what it wrote to stderr not kept apart.
    /// </param>
    /// <param name="reported">Whether its reports hold an outcome of each test it was to run; none where that is not read.</param>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="config">What its pytest.ini holds.</param>
    /// <param name="beyond">Why its run may have failed beyond its red tests, after what pytest ends 1 for; empty where it may not.</param>
    [Theory]
    [InlineData("summary", true, Given, Ini, "")]
    [InlineData("stopped", true, Given, Ini, "its output says 'stopping after 1 failures' between rows of !, as pytest says where its run stops before its last test or is interrupted")]
    [InlineData("exit", true, Given, Ini, "its output says '_pytest.outcomes.Exit: enough' between rows of !, as pytest says where its run stops before its last test or is interrupted")]
    [InlineData("after", true, Given, Ini, NoSummary)]
    [InlineData("traceback", true, Given, Ini, "it wrote a line holding 'Traceback (most recent call last):' to stderr, with which Python begins its report of an exception nothing caught, and that of a group of them after an indent and a margin - one that ended its run after its tests, or, with its capture off (-s, --capture=no), one a test printed there")]
    [InlineData("traceback", true, "pytest|-s|tests/test_cart.py::test_adds", Ini, "it wrote a line holding 'Traceback (most recent call last):' to stderr, with which Python begins its report of an exception nothing caught, and that of a group of them after an indent and a margin - one that ended its run after its tests, or, with its capture off (-s, --capture=no), one a test printed there")]
    [InlineData("group", true, Given, Ini, "it wrote a line holding 'Traceback (most recent call last):' to stderr, with which Python begins its report of an exception nothing caught, and that of a group of them after an indent and a margin - one that ended its run after its tests, or, with its capture off (-s, --capture=no), one a test printed there")]
    [InlineData("nested", true, Given, Ini, "it wrote a line holding 'Traceback (most recent call last):' to stderr, with which Python begins its report of an exception nothing caught, and that of a group of them after an indent and a margin - one that ended its run after its tests, or, with its capture off (-s, --capture=no), one a test printed there")]
    [InlineData("warned", true, Given, Ini, "")]
    [InlineData("woven", true, Given, Ini, "what it wrote to stderr was not kept apart from what it wrote to stdout, so whether Python reported an exception that ended its run after its tests is not read")]
    [InlineData("summary", false, Given, Ini, "its reports do not hold an outcome of each test it was to run, as those of a run that stopped before its last test do not")]
    [InlineData("summary", null, Given, Ini, "how many tests it was to run is not read - its output says no count of what it collected that can be read, as one that met an error collecting says one beside it - so whether its reports hold an outcome of each is not read")]
    [InlineData("summary", true, "pytest|-x|tests/test_cart.py::test_adds", Ini, "its command line gives -x, with which pytest stops before its last test")]
    [InlineData("summary", true, "pytest|--maxfail=2|tests/test_cart.py::test_adds", Ini, "its command line gives --maxfail, with which pytest stops before its last test")]
    [InlineData("summary", true, "pytest|-o|addopts=--stepwise|tests/test_cart.py::test_adds", Ini, "the addopts that its command line sets with -o gives --stepwise, with which pytest stops before its last test")]
    [InlineData("summary", true, Given, "[pytest]\naddopts = --sw-skip\n", "the addopts of 'pytest.ini', its configuration file, gives --sw-skip, with which pytest stops before its last test")]
    public async Task AFailedRun_IsUntold_WhereItMayNotHaveRunEachTest_OrSomethingEndedItBesideThem(string output, bool? reported, string line, string config, string beyond)
    {
        _temp.WriteFile("pytest.ini", config);

        var printed = Printed("pytest.ini");

        // Python's report of an exception raised as pytest cleaned up: on stderr, while the summary waited in stdout's buffer.
        const string Traceback = "Traceback (most recent call last):\n  File \"/usr/lib/python3/site-packages/_pytest/config/__init__.py\", line 1, in _ensure_unconfigure\npytest.PytestUnraisableExceptionWarning: Exception ignored in: <function Rate.__del__>\n";

        // Python's report of a group of them, as pytest raises where it collected more than one: its header after an indent
        // and a margin, each one in it after one of its own; and of a group in a group, whose header is after the inner margin.
        const string Group = "  + Exception Group Traceback (most recent call last):\n"
            + "  |   File \"/usr/lib/python3/site-packages/_pytest/unraisableexception.py\", line 1, in collect_unraisable\n"
            + "  | ExceptionGroup: multiple unraisable exception warnings (2 sub-exceptions)\n"
            + "  +-+---------------- 1 ----------------\n"
            + "    | pytest.PytestUnraisableExceptionWarning: Exception ignored in: <function Rate.__del__>\n"
            + "    +---------------- 2 ----------------\n"
            + "    | pytest.PytestUnraisableExceptionWarning: Exception ignored in: <function Cart.__del__>\n"
            + "    +------------------------------------\n";
        const string Nested = "  + Exception Group Traceback (most recent call last):\n"
            + "  |   File \"/usr/lib/python3/site-packages/_pytest/threadexception.py\", line 1, in collect_thread_exception\n"
            + "  | ExceptionGroup: multiple thread exception warnings (2 sub-exceptions)\n"
            + "  +-+---------------- 1 ----------------\n"
            + "    | Exception Group Traceback (most recent call last):\n"
            + "    |   File \"/tree/tests/test_cart.py\", line 9, in rate\n"
            + "    | ExceptionGroup: rates (1 sub-exception)\n"
            + "    +-+---------------- 1 ----------------\n"
            + "      | Traceback (most recent call last):\n"
            + "      |   File \"/tree/tests/test_cart.py\", line 3, in fetch\n"
            + "      | KeyError: 'rate'\n"
            + "      +------------------------------------\n"
            + "    +---------------- 2 ----------------\n"
            + "    | pytest.PytestUnhandledThreadExceptionWarning: Exception in thread Thread-2\n"
            + "    +------------------------------------\n";
        var errors = output switch
        {
            "traceback" => Traceback,
            "group" => Group,
            "nested" => Nested,
            "warned" => "/tree/tests/test_cart.py:3: DeprecationWarning: rates are cached\n",
            _ => string.Empty,
        };
        var ended = Ended(1, output switch
        {
            "stopped" => printed.Replace(Summary, "!!!!!!!!!!!!!!!!!!!!!!!!!! stopping after 1 failures !!!!!!!!!!!!!!!!!!!!!!!!!!!\n" + Summary, StringComparison.Ordinal),
            "exit" => printed.Replace(Summary, "!!!!!!!!!!!!!!!!!!!! _pytest.outcomes.Exit: enough !!!!!!!!!!!!!!!!!!!!\n" + Summary, StringComparison.Ordinal),
            "after" => printed + "Exception ignored in atexit callback: <function flush at 0x7f>\n",
            _ => errors + printed,
        }, Tests(line), errors) with { Reported = reported };

        ended = output == "woven" ? ended with { Output = Core.Execution.PhaseOutput.Of(printed) } : ended;

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond, await _strategy.BeyondAsync(ended, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// How many tests a run was to run is what its line of what it collected says: those it kept - those it selected, or
    /// those it collected less those it deselected - and a case for each module it skipped as it collected, which its report
    /// names too; none where the line says an error collecting, where it printed no such line - <c>-q</c> leaves it out - or
    /// where its output cannot be read.
    /// </summary>
    /// <param name="line">The line it printed after its header.</param>
    /// <param name="count">How many tests it was to run; none where that is not read.</param>
    [Theory]
    [InlineData("collected 2 items", 2)]
    [InlineData("collected 1 item", 1)]
    [InlineData("collecting ... collected 4 items", 4)]
    [InlineData("collected 5 items / 2 deselected / 3 selected", 3)]
    [InlineData("collected 5 items / 2 deselected", 3)]
    [InlineData("collected 3 items / 1 skipped", 4)]
    [InlineData("collected 3 items / 1 error", null)]
    [InlineData("collected 3 items / 2 errors / 1 deselected / 2 selected", null)]
    [InlineData("1 failed, 1 passed in 0.05s", null)]
    public void HowManyTestsARunWasToRun_IsWhatItsLineOfWhatItCollectedSays(string line, int? count)
    {
        Assert.Equal(count, _strategy.Collected(Core.Execution.PhaseOutput.Of(Printed("pytest.ini").Replace("collected 2 items", line, StringComparison.Ordinal))));
        Assert.Null(_strategy.Collected(new PhaseOutputTests.Unread()));
    }

    /// <summary>
    /// A failed run is pytest's own only where what started it was pytest: its program by its name, which its search path
    /// finds; the script an installer writes for its command - pip's and pypa's installer's, uv's - starting Python by its
    /// path, through env or through the shell; or Python, by any of its names, bare or by a path, given <c>-m pytest</c> where
    /// it starts holds no module or package of pytest's name, which Python would import first - a directory of that name
    /// without an <c>__init__</c> is a namespace's part, which the installed one goes before. Another program by a path, or
    /// one that cannot be read, leaves it untold.
    /// </summary>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="there">
    /// What is there: for a program by its path, what it is - <c>pip</c>, <c>uv</c>, <c>env</c>, <c>shell</c>, <c>other</c> -
    /// none where it is not there; for Python, a file where it starts, empty.
    /// </param>
    /// <param name="beyond">
    /// Why its run may have failed beyond its red tests, after what pytest ends 1 for, why the program could not be read as
    /// <c>{missing}</c>; empty where it may not.
    /// </param>
    [Theory]
    [InlineData("pytest", null, "")]
    [InlineData("python|-m|pytest", null, "")]
    [InlineData(".venv/bin/python|-m|pytest", null, "")]
    [InlineData("python3.13|-B|-m|pytest", "pytest_cov.py", "")]
    [InlineData("python|-m|pytest", "pytest/plugin.py", "")]
    [InlineData("python|-m|pytest", "pytest.py", "where it starts holds 'pytest.py', which Python given -m pytest imports before the pytest it installed, so what it ran is not read")]
    [InlineData("python|-m|pytest", "Pytest.pyc", "where it starts holds 'Pytest.pyc', which Python given -m pytest imports before the pytest it installed, so what it ran is not read")]
    [InlineData("python|-m|pytest", "pytest.cpython-313-x86_64-linux-gnu.so", "where it starts holds 'pytest.cpython-313-x86_64-linux-gnu.so', which Python given -m pytest imports before the pytest it installed, so what it ran is not read")]
    [InlineData("python|-m|pytest", "pytest/__init__.py", "where it starts holds 'pytest/__init__.py', which Python given -m pytest imports before the pytest it installed, so what it ran is not read")]
    [InlineData(".venv/bin/pytest", "pip", "")]
    [InlineData(".venv/bin/pytest", "uv", "")]
    [InlineData(".venv/bin/pytest", "env", "")]
    [InlineData(".venv/bin/pytest", "shell", "")]
    [InlineData(".venv/bin/pytest", "other", "'.venv/bin/pytest', which started it, is not the script an installer writes for pytest's command - a program of its own, as Windows' launcher is, is not read - so what it ran is not read")]
    [InlineData(".venv/bin/pytest", null, "'.venv/bin/pytest', which started it, could not be read, so whether it is the script an installer writes for pytest's command is not read: {missing}")]
    public async Task AFailedRun_IsPytestsOwn_OnlyWhereWhatStartedItWasPytest(string line, string? there, string beyond)
    {
        _temp.WriteFile("pytest.ini", Ini);

        var program = line.Split('|')[0];

        if (there is not null)
        {
            _temp.WriteFile(Path.GetFileName(program) == "pytest" ? program : there, there switch
            {
                "pip" => Pip,
                "uv" => Uv,
                "env" => Pip.Replace("#!/home/me/shop/.venv/bin/python", "#!/usr/bin/env python3", StringComparison.Ordinal),
                "shell" => Pip.Replace("#!/home/me/shop/.venv/bin/python\n", "#!/bin/sh\n'''exec' \"/home/me/my shop/.venv/bin/python\" \"$0\" \"$@\"\n' '''\n", StringComparison.Ordinal),
                "other" => "#!/bin/sh\nexec python -m pytest -p tests.plug \"$@\"\n",
                _ => string.Empty,
            });
        }

        var tests = Tests(line);
        var missing = beyond.Contains("{missing}", StringComparison.Ordinal)
            ? Assert.ThrowsAny<IOException>(() => tests.Files.ReadAllText(Path.Combine(tests.Start, program))).Message.TrimEnd('.')
            : string.Empty;

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond.Replace("{missing}", missing, StringComparison.Ordinal), await _strategy.BeyondAsync(Ended(1, Printed("pytest.ini"), tests), TestContext.Current.CancellationToken));
    }

    /// <summary>The script pip writes for pytest's command (distlib's), Python started by its path.</summary>
    private const string Pip = """
        #!/home/me/shop/.venv/bin/python
        # -*- coding: utf-8 -*-
        import re
        import sys
        from pytest import console_main
        if __name__ == '__main__':
            sys.argv[0] = re.sub(r'(-script\.pyw|\.exe)?$', '', sys.argv[0])
            sys.exit(console_main())

        """;

    /// <summary>The script uv writes for pytest's command.</summary>
    private const string Uv = """
        #!/home/me/shop/.venv/bin/python3
        # -*- coding: utf-8 -*-
        import sys
        from pytest import console_main
        if __name__ == "__main__":
            if sys.argv[0].endswith("-script.pyw"):
                sys.argv[0] = sys.argv[0][:-11]
            elif sys.argv[0].endswith(".exe"):
                sys.argv[0] = sys.argv[0][:-4]
            sys.exit(console_main())

        """;

    /// <summary>
    /// A file of arguments is read in its place, by the version pytest says it is asked with
    /// <c>--version</c> once as its tests are listed, and never before - for what refuses a split, for the listing and for each
    /// shard's command alike. Before it is asked such a word is read as nothing yet: no split is refused for it, and it is what
    /// pytest collects by. A file that
    /// cannot be read refuses the split, naming it, as a version whose rules are not read does, naming both, and one that says
    /// no version, or says one in an answer that did not end well; pytest is not asked where no word names such a file; and each shard's command is read by the version its
    /// listing says, none refusing it.
    /// </summary>
    [Fact]
    public async Task A_file_of_arguments_is_read_in_its_place_where_the_pytest_that_runs_reads_one()
    {
        var token = TestContext.Current.CancellationToken;

        _temp.WriteFile("stop.txt", "-x\n");
        _temp.WriteFile("args.txt", "-k\nadds\n-c\nother.ini\ntests\n");
        _temp.WriteFile("tests.txt", "tests/unit\n");

        var gone = Tests("pytest|@gone.txt");
        var missing = Assert.ThrowsAny<IOException>(() => gone.Files.ReadAllText(Path.GetFullPath(Path.Combine(gone.Start, "gone.txt")))).Message.TrimEnd('.');

        // Before pytest is asked which it is.
        Assert.Null(_strategy.Problem(Tests("pytest|@stop.txt")));
        Assert.Equal(["@args.txt"], _strategy.CollectsBy(Tests("pytest|@args.txt")));
        Assert.Equal(["@gone.txt"], _strategy.CollectsBy(Tests("pytest|-q|@gone.txt")));
        Assert.Equal(["-c other.ini"], _strategy.CollectsBy(Tests("pytest|-c|other.ini|tests")));

        // As its tests are listed, by the version it says: the file's words in its place, and the listing says it.
        var asked = new List<string>();
        var listing = await _strategy.ListAsync(Tests("pytest|@args.txt", Versioned(asked, "9.0.0", 0, Collected)), token);

        Assert.Equal(["pytest --version", "pytest -k adds -c other.ini -p dssharness_groups --collect-only --verbosity=-1 tests"], asked);
        Assert.Equal(["9.0.0"], listing.About);

        var tests = Tests("pytest|@args.txt");
        var run = Assert.Single(_strategy.Give(tests, listing, [Unit("tests/test_cart.py::test_adds")], Shards.Next(tests)));

        Assert.Equal($"pytest -k adds -c other.ini --junitxml={run.Report} --basetemp={run.Results}.basetemp -- tests/test_cart.py::test_adds", Line(run.Command));

        // What refuses the split, as the version that runs reads the words; and a version whose rules are not read.
        const string Refused = "pytest cannot be given a choice of its tests as its command gives them: its args give ";

        Assert.Equal(
            Refused + "'-x', with which it stops before its last test, and a shard would report fewer than it was dealt. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("pytest|@stop.txt", Versioned([], "9.0.0", 0, Collected)), token))).Message);
        Assert.Equal(
            Refused + $"'@gone.txt', a file of arguments that could not be read: {missing}. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("pytest|@gone.txt", Versioned([], "9.2.0", 0, Collected)), token))).Message);

        asked.Clear();

        Assert.Equal(
            Refused + "'@args.txt', which names the file of arguments 'args.txt', and the pytest "
                + "that runs says it is pytest 9.3.0, a version whose rules are not read here: those of its final releases from 9.0.0 through 9.2 are: "
                + "install one of those, or give the words that file holds in its place. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("pytest|@args.txt", Versioned(asked, "9.3.0", 0, Collected)), token))).Message);
        Assert.Equal(["pytest --version"], asked);
        Assert.Equal(
            "pytest did not say which version it is - it exited 0 and said nothing - so the file of arguments its command names is not read. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("pytest|@args.txt", new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty))), token))).Message);
        Assert.Equal(
            "pytest did not say which version it is - it exited 3: INTERNALERROR> KeyError: 'rate' - so the file of arguments its command names is not read. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("pytest|@args.txt", new Answers((_, _) => new ShardAnswer(3, "pytest 9.0.0\n", "INTERNALERROR> KeyError: 'rate'\n"))), token))).Message);

        // Where no word names a file of arguments, pytest is not asked which it is.
        asked.Clear();

        var plain = await _strategy.ListAsync(Tests("pytest|tests", Versioned(asked, "9.0.0", 0, Collected)), token);

        Assert.Equal(["pytest -p dssharness_groups --collect-only --verbosity=-1 tests"], asked);
        Assert.Empty(plain.About);

        // A listing that says no version gives no shard a word pytest may read either way.
        Assert.Equal(
            "pytest cannot be given a shard's tests as its command gives them: its args give '@args.txt', which names the file of "
                + "arguments 'args.txt', and which pytest runs is not known before it is asked. No test was run.",
            Assert.Throws<HarnessException>(() => _strategy.Give(tests, new TestListing([]), [Unit("tests/test_cart.py::test_adds")], Shards.Next(tests))).Message);
    }

    /// <summary>A pytest.ini that sets nothing.</summary>
    private const string Ini = "[pytest]\n";

    /// <summary>A conftest.py that holds a fixture alone.</summary>
    private const string Fixtures = "import pytest\n\n\n@pytest.fixture\ndef cart():\n    return []\n";

    /// <summary>A conftest.py that declares a hook.</summary>
    private const string Configure = "def pytest_configure(config):\n    pass\n";

    /// <summary>What is said of a conftest.py that binds a name that begins <c>pytest_</c>, after its names.</summary>
    private const string Hook = " - pytest_plugins loads the plugins it names, and any other name that begins pytest_ is a hook pytest calls of it";

    /// <summary>
    /// What a run of <paramref name="version"/> that failed by a test printed, its header naming no plugin it ran with, its
    /// root directory <paramref name="root"/> - where its tests start where none is given - and <paramref name="config"/> as
    /// its configuration file where it names one, and ending with its summary.
    /// </summary>
    /// <param name="config">The configuration file; empty where it read none.</param>
    /// <param name="root">Its root directory, whole; none where it is where its tests start.</param>
    /// <param name="version">The version of pytest its header names.</param>
    private string Printed(string config, string? root = null, string version = "9.2.0")
        => "============================= test session starts ==============================\n"
            + $"platform linux -- Python 3.14.3, pytest-{version}, pluggy-1.6.0\nrootdir: {root ?? _temp.Path}\n"
            + (config.Length == 0 ? string.Empty : $"configfile: {config}\n")
            + "collected 2 items\n\ntests/test_cart.py .F                                                    [100%]\n\n" + Summary;

    /// <summary>
    /// How a run ended whose reports hold an outcome of each test it was to run, as what read them says: with
    /// <paramref name="exitCode"/>, having printed <paramref name="output"/>, of it <paramref name="errors"/> to stderr,
    /// started as <paramref name="tests"/>' command.
    /// </summary>
    /// <param name="exitCode">What it ended with; none where it ended otherwise.</param>
    /// <param name="output">What it printed, both streams.</param>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="errors">What of it went to stderr.</param>
    private static RedRunEnded Ended(int? exitCode, string output, SplitTests tests, string errors = "") => Shards.Ended(exitCode, output, tests, errors) with { Reported = true };

    /// <summary>A file system whose file <paramref name="held"/> cannot be opened, as one another process holds.</summary>
    /// <param name="inner">The file system.</param>
    /// <param name="held">The file.</param>
    private sealed class Held(Core.FileSystem.IFileSystem inner, string held) : PassThroughFileSystem(inner)
    {
        /// <inheritdoc/>
        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(held), StringComparison.Ordinal) ? throw new IOException("it is held.") : base.OpenRead(path);
    }

    /// <summary>
    /// pytest is known by its own program, by its name as a program's is read (its Windows end and trailing dots gone), or by
    /// Python given <c>-m pytest</c> after Python's own options alone; by nothing
    /// else - not after a script, whose arguments they are, nor after <c>-c</c>'s code, whose arguments they are too, nor
    /// after an option of Python's that prints and ends; and by Windows' launcher given <c>-m pytest</c>, past the version it
    /// takes as its first word, which a shard's command keeps first.
    /// </summary>
    [Theory]
    [InlineData("python|tools/run.py|-m|pytest", false)]
    [InlineData("python|-c|import pytest|-m|pytest", false)]
    [InlineData("python|-V|-m|pytest", false)]
    [InlineData("pytest", true)]
    [InlineData("pytest|-q|tests", true)]
    [InlineData("pytest.exe.|-q|tests", true)]
    [InlineData("python|-m|pytest|tests", true)]
    [InlineData("python|-B|-m|pytest", true)]
    [InlineData("python|-X|utf8=1|-m|pytest", true)]
    [InlineData("py|-3.7-64|-X|utf8=1|-m|pytest", true)]
    [InlineData("py|-X|utf8=1|-3.7|-m|pytest", false)]
    [InlineData("python|-m|unittest", false)]
    [InlineData("python|script.py", false)]
    [InlineData("python", false)]
    public void It_is_known_by_pytest_or_by_python_given_its_module(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// What Windows' launcher of Python starts a module with keeps the version it takes first ahead of Python's own options,
    /// where a shard's command starts it again: the launcher reads it as its first word alone. Red where the version is
    /// read as Python's, or left out of what starts the module.
    /// </summary>
    [Fact]
    public void The_launchers_version_stays_first_in_what_starts_the_module()
    {
        var start = PythonStart.Of(new TestCommand("py", ["-3.12", "-B", "-m", "pytest", "-q"], new EnvironmentVariables()), "pytest")!;

        Assert.Equal(["-3.12", "-B", "-m", "pytest", "|", "-q", "|", "-3.12", "-B"], [.. start.Before, "|", .. start.Own, "|", .. PythonStart.OptionsOf(start)]);
    }

    /// <summary>
    /// A listing is a collection that runs nothing, asked of the command's own options and directories at one verbosity
    /// below its default, whatever <c>-q</c> or <c>-v</c> it gives, and told to write UTF-8, whatever the machine's own code
    /// page. Each node id is a unit with its file, its test named as pytest's report names it; the warnings summary between
    /// the ids and the count is no test.
    /// </summary>
    [Fact]
    public async Task Each_node_id_pytest_collects_is_a_unit_with_its_file()
    {
        var asked = new List<string>();
        var listing = await _strategy.ListAsync(Tests("python|-m|pytest|-k|adds|-q|-v|tests", Saying(asked, 0, Collected)), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("tests/test_cart.py::test_adds", "tests/test_cart.py", "tests/test_cart.py::test_adds", "tests.test_cart.test_adds"),
                ("tests/test_cart.py::test_stacked[a-1]", "tests/test_cart.py", "tests/test_cart.py::test_stacked[a-1]", "tests.test_cart.test_stacked[a-1]"),
            ],
            listing.Units.Select(unit => (unit.Name, unit.Source, unit.Tests[0].Given, unit.Tests[0].Name)));
        Assert.Equal("python -m pytest -k adds -q -v -p dssharness_groups --collect-only --verbosity=-1 tests", asked.Single());
    }

    /// <summary>The listing is told to write UTF-8, so a name beyond ASCII reads as pytest has it on any machine.</summary>
    [Fact]
    public async Task A_listing_is_written_in_utf8()
    {
        var asked = new List<TestCommand>();

        await _strategy.ListAsync(
            Tests("pytest", new Answers((command, _) =>
            {
                asked.Add(command);
                _temp.WriteFile("tests/test_cart.py", string.Empty);

                return new ShardAnswer(0, "tests/test_cart.py::test_caf\u00e9\n", string.Empty);
            })),
            TestContext.Current.CancellationToken);

        Assert.Equal("utf-8", Assert.Single(asked).Environment["PYTHONIOENCODING"]);
    }

    /// <summary>
    /// A node id is from pytest's root directory, and a shard reads one from where it starts: a listing that names a file not
    /// there - pytest started below its root - is refused, and no test is read as none.
    /// </summary>
    [Fact]
    public async Task A_node_id_of_no_file_where_the_tests_start_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(
                Tests("pytest", new Answers((_, _) => new ShardAnswer(0, "app/tests/test_cart.py::test_adds\n1 test collected in 0.01s\n", string.Empty))),
                TestContext.Current.CancellationToken));

        Assert.Equal(
            "pytest lists tests of 'app/tests/test_cart.py', which is no file below where its tests start: its node ids are from its root "
                + "directory, and a shard given them would find none. Start pytest at its root directory. No test was run.",
            refused.Message);
    }

    /// <summary>A collection that collects nothing ends 5 and lists no unit; any other ending, or no node id, is refused and no test is read as none.</summary>
    [Fact]
    public async Task A_collection_of_nothing_lists_nothing_and_any_other_ending_is_refused()
    {
        var none = await _strategy.ListAsync(Tests("pytest|-k|nothing", Saying([], 5, "no tests collected (35 deselected) in 0.02s\n")), TestContext.Current.CancellationToken);

        Assert.Empty(none.Units);
        Assert.Equal(5, _strategy.NoTests);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("pytest|tests/test_gone.py", Saying([], 4, "ERROR: file or directory not found: tests/test_gone.py\n\nno tests ran in 0.01s\n")), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("pytest did not list the tests it collected: it exited 4: ERROR: file or directory not found: tests/test_gone.py. No test was run.", refused.Message);
    }

    /// <summary>A node id no argument chooses alone - one that holds '::' inside its brackets - is refused, and no test is read as none.</summary>
    [Fact]
    public async Task A_node_id_no_argument_chooses_alone_is_refused()
    {
        const string id = "tests/test_cart.py::test_value[a::b]";

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("pytest", Saying([], 0, $"tests/test_cart.py::test_value[a-b]\n{id}\n\n2 tests collected in 0.01s\n")), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal($"pytest lists '{id}', and no argument can choose that node id alone: one that holds '::' inside its brackets cannot be given. No test was run.", refused.Message);
    }

    /// <summary>
    /// A node id that begins with '-' or '@' is listed as any other: a shard is given it after a lone <c>--</c> and from
    /// <c>./</c>, which pytest reads as that file, never as an option or a file of arguments.
    /// </summary>
    [Fact]
    public async Task A_node_id_that_begins_as_an_option_or_a_file_of_arguments_is_listed()
    {
        _temp.WriteFile("-tests/test_cart.py");
        _temp.WriteFile("@tests/test_cart.py");

        var listing = await _strategy.ListAsync(
            Tests("pytest", Saying([], 0, "-tests/test_cart.py::test_adds\n@tests/test_cart.py::test_adds\n\n2 tests collected in 0.01s\n")),
            TestContext.Current.CancellationToken);

        Assert.Equal(["-tests/test_cart.py::test_adds", "@tests/test_cart.py::test_adds"], listing.Units.Select(unit => unit.Name));
    }

    /// <summary>
    /// A shard is given its units by their node ids after a lone <c>--</c>, in place of the command's own directories, with its JUnit report below the
    /// shard's results, in whatever family the project's configuration says, and a <c>--basetemp</c> of its own beside them,
    /// last of its options - in place of the command's own, and read by pytest over one its configuration's <c>addopts</c> or
    /// <c>PYTEST_ADDOPTS</c> gives - for each pytest empties it as it starts.
    /// </summary>
    [Theory]
    [InlineData("python|-m|pytest|-k|adds|tests|--color=yes", "python -m pytest -k adds --color=yes")]
    [InlineData("pytest|--basetemp=tmp|-k|adds|tests", "pytest -k adds")]
    [InlineData("pytest|--basetemp|tmp|tests", "pytest")]
    public void A_shards_tests_are_given_by_node_id_with_a_report_and_a_base_temp_of_their_own(string command, string kept)
    {
        var tests = Tests(command);
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit("tests/test_cart.py::test_adds"), Unit("tests/test_cart.py::test_stacked[a-1]")], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, PytestShards.ReportName), run.Report);
        Assert.Equal(
            $"{kept} --junitxml={run.Report} --basetemp={run.Results}.basetemp -- tests/test_cart.py::test_adds tests/test_cart.py::test_stacked[a-1]",
            Line(run.Command));
    }

    /// <summary>
    /// A configuration that sets <c>verbosity_test_cases</c> has pytest print its collection by that, over <c>--verbosity</c> -
    /// a tree, or a count of each file, with no node id: a listing that ended well and named none is asked again with that key
    /// overridden last, which pytest reads over the configuration's, and its node ids are the units.
    /// </summary>
    [Fact]
    public async Task A_collection_printed_by_its_configurations_verbosity_is_asked_again_with_it_overridden()
    {
        var asked = new List<string>();
        var answers = new Answers((command, _) =>
        {
            asked.Add(Line(command));

            return command.Arguments.Contains("--override-ini=verbosity_test_cases=-1", StringComparer.Ordinal)
                ? new ShardAnswer(0, Collected, string.Empty)
                : new ShardAnswer(0, "<Dir app>\n  <Dir tests>\n    <Module test_cart.py>\n      <Function test_adds>\n\n2 tests collected in 0.01s\n", string.Empty);
        });
        _temp.WriteFile("tests/test_cart.py", string.Empty);

        var listing = await _strategy.ListAsync(Tests("pytest|tests", answers), TestContext.Current.CancellationToken);

        Assert.Equal(["tests/test_cart.py::test_adds", "tests/test_cart.py::test_stacked[a-1]"], listing.Units.Select(unit => unit.Name));
        Assert.Equal(
            ["pytest -p dssharness_groups --collect-only --verbosity=-1 tests", "pytest -p dssharness_groups --collect-only --verbosity=-1 --override-ini=verbosity_test_cases=-1 tests"],
            asked);
    }

    /// <summary>
    /// What has pytest stop early, choose its tests from its cache, wait for a person, collect or print instead of running, reach a
    /// network, or write a report each shard would write over, is refused, as are node ids of its own; an override of its
    /// configuration, a plugin's value after <c>-p</c>, and a <c>--basetemp</c>, in whose place each shard is given its own, stay.
    /// </summary>
    [Theory]
    [InlineData("pytest|tests/test_cart.py::test_adds", "its args choose tests by node id, 'tests/test_cart.py::test_adds', and a shard is given node ids in place of the command's own: give a directory or a file")]
    [InlineData("pytest|-x", "its args give '-x', with which it stops before its last test, and a shard would report fewer than it was dealt")]
    [InlineData("pytest|--lf", "its args give '--lf', with which it chooses its tests from its cache of the last run, and each shard would write that cache over the others'")]
    [InlineData("pytest|--collect-only", "its args give '--collect-only', with which it collects its tests and runs none")]
    [InlineData("pytest|--pdb", "its args give '--pdb', with which it waits for a person")]
    [InlineData("pytest|-n|2", "its args give '-n', with which it runs its tests in processes of its own, and a shard's report is one process's")]
    [InlineData("pytest|--pastebin=mode", "its args give '--pastebin', with which it sends its results to a pastebin service, and a leg's tests reach no network")]
    [InlineData("pytest|--junit-xml=r.xml", "its args give '--junit-xml', with which it writes a report where each shard would write over the others': each shard names its own")]
    [InlineData("pytest|--basetemp=tmp", null)]
    [InlineData("pytest|-o|junit_family=xunit2|-p|no:cacheprovider|tests", null)]
    [InlineData("pytest|-q|-k|adds|-m|slow|tests", null)]
    [InlineData("python|-B|-m|pytest|--ignore=tests/sub|tests", null)]
    public void What_pytest_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>
    /// What has pytest collect its tests by what the codebase graph does not read is reported as the command gives it: another
    /// configuration or root, a plugin loaded in either spelling, and an override of the options that name its tests - never a
    /// plugin unloaded, an override of anything else, nor an option that chooses among what it collects.
    /// </summary>
    [Theory]
    [InlineData("pytest|-c|other.ini|tests", "-c other.ini")]
    [InlineData("pytest|--config-file=other.toml|tests", "--config-file=other.toml")]
    [InlineData("pytest|--rootdir|sub|tests", "--rootdir sub")]
    [InlineData("pytest|-p|xdist.plugin|-pcustom|tests", "-p xdist.plugin,-pcustom")]
    [InlineData("python|-m|pytest|-o|python_files=check_*.py|--override-ini=python_classes=Check|-o|python_functions = check_*|tests", "-o python_files=check_*.py,--override-ini=python_classes=Check,-o python_functions = check_*")]
    [InlineData("pytest|-p|no:cacheprovider|-pno:doctest|-p|custom|tests", "-p custom")]
    [InlineData("pytest|-o|junit_family=xunit2|-k|adds|-m|slow|tests", "")]
    public void What_has_pytest_collect_by_what_the_graph_does_not_read_is_reported_as_given(string command, string collects)
        => Assert.Equal(collects.Length == 0 ? [] : collects.Split(','), _strategy.CollectsBy(Tests(command)));

    /// <summary>
    /// A configuration file pytest is handed is read: where it names tests as one above each path pytest is given does, or as pytest does by itself where the tree's root holds none, the graph reads them so, and the
    /// option is not said; else it is, and so is one that cannot be read, or whose own options change what pytest collects.
    /// </summary>
    /// <param name="handed">What the file handed holds; none where it is not there.</param>
    /// <param name="root">What the tree's pytest.ini holds; none where there is none.</param>
    /// <param name="below">What tests/pytest.ini holds; none where there is none.</param>
    /// <param name="args">What pytest is given besides.</param>
    /// <param name="said">Whether the option is said.</param>
    [Theory]
    [InlineData("addopts = -q", null, null, "tests", false)]
    [InlineData("addopts = -q", "addopts = -v", null, "tests", false)]
    [InlineData("python_files = check_*.py", "python_files = check_*.py", null, "tests", false)]
    [InlineData("python_files = check_*.py", null, "python_files = check_*.py", "tests/test_a.py::test_one", false)]
    [InlineData("python_files = check_*.py", "python_files = test_*.py", "python_files = check_*.py", "tests", false)]
    [InlineData("python_files = check_*.py", null, "python_files = check_*.py", "tests|other", true)]
    [InlineData("python_files = check_*.py", null, "python_files = check_*.py", null, true)]
    [InlineData("python_files = check_*.py", null, null, "tests", true)]
    [InlineData("addopts = -q", "python_files = check_*.py", null, "tests", true)]
    [InlineData("python_classes = Check", "python_functions = check", null, "tests", true)]
    [InlineData("python_files = 'check_*.py", "python_files = 'check_*.py", null, "tests", true)]
    [InlineData("addopts = -q -o junit_family=xunit2", null, null, "tests", false)]
    [InlineData("addopts = -o python_files=check_*.py", null, null, "tests", true)]
    [InlineData("addopts = -p no:cacheprovider -pno:doctest", null, null, "tests", false)]
    [InlineData("addopts = -q -p collects.more", null, null, "tests", true)]
    [InlineData("addopts = @args.txt", null, null, "tests", true)]
    [InlineData("addopts = 'open", null, null, "tests", true)]
    [InlineData(null, null, null, "tests", true)]
    [InlineData("addopts = -q", null, null, "--pyargs|tests", true)]
    public void TheConfigurationPytestIsHanded_IsSaid_OnlyWhereItNamesTestsOtherwiseThanTheGraph(string? handed, string? root, string? below, string? args, bool said)
    {
        foreach (var (path, holds) in new[] { ("ci/run.ini", handed), ("pytest.ini", root), ("tests/pytest.ini", below) })
        {
            if (holds is not null)
            {
                _temp.WriteFile(path, $"[pytest]\n{holds}\n");
            }
        }

        var given = args is null ? string.Empty : "|" + args;

        Assert.Equal(said ? ["-c ci/run.ini"] : [], _strategy.CollectsBy(Tests("pytest|-c|ci/run.ini" + given)));

        // Of two, pytest reads the last.
        Assert.Equal(said ? ["-c gone.ini", "--config-file=ci/run.ini"] : [], _strategy.CollectsBy(Tests("pytest|-c|gone.ini|--config-file=ci/run.ini" + given)));
        Assert.Equal(["-c ci/run.ini", "-c gone.ini"], _strategy.CollectsBy(Tests("pytest|-c|ci/run.ini|-c|gone.ini" + given)));
    }

    /// <summary>A pyproject.toml pytest would find itself is not said, though it is handed; one that holds none of pytest's tables is passed over as pytest does.</summary>
    [Fact]
    public void AProjectsOwnFile_HandedToPytest_IsNotSaid()
    {
        _temp.WriteFile("pyproject.toml", "[tool.pytest.ini_options]\npython_files = [\"check_*.py\"]\n");
        _temp.WriteFile("tests/pyproject.toml", "[project]\nname = \"tests\"\n");

        Assert.Empty(_strategy.CollectsBy(Tests("pytest|-c|pyproject.toml|tests")));
        Assert.Equal(["-c tests/pyproject.toml"], _strategy.CollectsBy(Tests("pytest|-c|tests/pyproject.toml|tests")));
    }

    /// <summary>
    /// A test was listed by the name pytest's report gives it, which its listing made of its node id as pytest does
    /// (<c>mangle_test_address</c>): the file's path dotted and without <c>.py</c>, each class, and its name with what its
    /// brackets hold, a dot or a <c>::</c> there kept; never by the file a report may name, which is where its function is
    /// declared.
    /// </summary>
    [Fact]
    public void A_test_was_listed_by_the_name_its_report_gives_its_node_id()
    {
        Assert.Equal(["tests.test_cart.TestCart.test_total[a-1]"], _strategy.ListedAs(new ReportedTest("test_total[a-1]", "tests.test_cart.TestCart", 0.001) { Source = "tests/base.py" }));
        Assert.Equal(["adds", "adds.adds"], _strategy.ListedAs(new ReportedTest("adds", null, 0.001)));
        Assert.Equal("tests.test_cart.TestCart.TestInner.test_deep", PytestShards.Reported("tests/test_cart.py::TestCart::TestInner::test_deep"));
        Assert.Equal("tests.sub.test_more.test_value[a.b::c]", PytestShards.Reported("tests/sub/test_more.py::test_value[a.b::c]"));
    }

    /// <summary>
    /// Every test the whole run's report names, in each family pytest writes - a function of the module and a test of a class
    /// among them - was listed by a test its collection lists, for the two were measured of one project: what a leg's shards
    /// are held to.
    /// </summary>
    [Theory]
    [InlineData("whole-junit.xml")]
    [InlineData("whole-xunit1.xml")]
    [InlineData("whole-xunit2.xml")]
    public async Task Every_test_of_the_whole_report_was_listed_by_a_test_it_collected(string report)
    {
        var listing = await _strategy.ListAsync(Tests("python|-B|-m|pytest", Saying([], 0, ShardFixtures.Text("pytest", "collect-quiet.txt"))), TestContext.Current.CancellationToken);
        var names = listing.Units.SelectMany(unit => unit.Tests).Select(test => test.Name).ToHashSet(StringComparer.Ordinal);
        var reported = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ShardFixtures.Text("pytest", report))), reported.Add));
        Assert.Contains(reported, test => test.Class == "tests.test_cart");
        Assert.Contains(reported, test => test.Class == "tests.test_cart.TestCart");
        Assert.All(reported, test => Assert.Contains(Assert.Single(_strategy.ListedAs(test)), names));
    }

    /// <summary>
    /// A graph test is held by the unit of its file, types and name joined as a node id, and by those whose id goes on in
    /// brackets, its cases, whether or not the graph saw what made them (a fixture's params, a hook); a name the id only
    /// begins with, a file of another unit's, and a name code makes hold nothing.
    /// </summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_unit_of_its_file_types_and_name()
    {
        var listing = await _strategy.ListAsync(
            Tests("pytest", Saying([], 0, "tests/test_cart.py::test_adds\ntests/test_cart.py::TestCart::test_total[a-1]\ntests/test_cart.py::TestCart::test_total[a-2]\n3 tests collected in 0.01s\n")),
            TestContext.Current.CancellationToken);

        Assert.Equal(["tests/test_cart.py::TestCart::test_total[a-1]", "tests/test_cart.py::TestCart::test_total[a-2]"], Named(_strategy.Holding(listing, "tests/test_cart.py", ["TestCart"], "test_total")));
        Assert.Empty(_strategy.Holding(listing, "tests/test_cart.py", ["TestCart"], "test_tot"));
        Assert.Equal(["tests/test_cart.py::test_adds"], Named(_strategy.Holding(listing, "tests/test_cart.py", [], "test_adds")));
        Assert.Empty(_strategy.Holding(listing, "src/shop/cart.py", [], "test_adds"));
        Assert.Empty(_strategy.Holding(listing, "tests/test_cart.py", ["TestCart"], null));
    }

    /// <summary>
    /// A test a base class declares in one file is held by the unit of each class built on it, by the files that declare the
    /// type that runs it, which may be another; a function no type runs, by its own file.
    /// </summary>
    [Fact]
    public async Task A_test_a_base_class_declares_is_held_by_the_units_of_the_classes_that_run_it()
    {
        var listing = await _strategy.ListAsync(
            Tests("pytest", Saying([], 0, "tests/test_sub.py::TestSub::test_shared\ntests/base.py::test_alone\n2 tests collected in 0.01s\n")),
            TestContext.Current.CancellationToken);

        Assert.Equal(["tests/test_sub.py::TestSub::test_shared"], Named(_strategy.Holding(listing, Graph("tests/base.py", ["TestSub"], "test_shared", ["tests/test_sub.py"]))));
        Assert.Empty(_strategy.Holding(listing, Graph("tests/base.py", ["TestSub"], "test_shared", ["tests/base.py"])));
        Assert.Equal(["tests/base.py::test_alone"], Named(_strategy.Holding(listing, Graph("tests/base.py", [], "test_alone", ["tests/base.py"]))));
    }

    /// <summary>
    /// A test of a class a function makes is held by no unit, though one of its class's name and its own stands in its
    /// file: pytest names it by whatever its caller binds the class to, as many times as it is made - a group code makes.
    /// </summary>
    [Fact]
    public async Task A_test_of_a_class_a_function_makes_is_held_by_no_unit()
    {
        var listing = await _strategy.ListAsync(
            Tests("pytest", Saying([], 0, "tests/test_made.py::TestMade::test_runs\ntests/test_made.py::TestOther::test_runs\n2 tests collected in 0.01s\n")),
            TestContext.Current.CancellationToken);
        var made = Graph("tests/test_made.py", ["TestMade"], "test_runs", ["tests/test_made.py"]);

        Assert.Equal(["tests/test_made.py::TestMade::test_runs"], Named(_strategy.Holding(listing, made)));
        Assert.Empty(_strategy.Holding(listing, made with { Groups = [null] }));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// pytest collects the fixture's project as its capture shows (<c>collect-quiet.txt</c>), started where the project is
    /// copied, whose files its node ids name: an id of a file not below where its tests start is refused.
    /// </remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
    {
        AffectedProjects.CopyTo(AffectedProjects.Folder(nameof(PytestShards)), _temp);

        return _strategy.ListAsync(Tests("python|-B|-m|pytest", Saying([], 0, ShardFixtures.Text("pytest", "collect-quiet.txt"))), cancellationToken);
    }

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(PytestShards));

    /// <summary>A graph test of pytest's at <paramref name="path"/>, run by the last of <paramref name="types"/>, which <paramref name="files"/> declare.</summary>
    private static AffectedTest Graph(string path, IReadOnlyList<string> types, string name, IReadOnlyList<string> files)
        => new($"{path}:{name}", name, path, 1, 2, ["pytest"]) { Name = name, RunBy = types.LastOrDefault(), Types = types, Files = files };

    private static TestUnit Unit(string id) => new(id, [new ListedTest(id, id)]) { Given = id };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>
    /// Says what pytest says of its collection - the given output, the given exit - where the tests start, which holds each
    /// file a node id of it names, as pytest's root does - a line of pytest's own words, such as an error that names a node id
    /// it did not find, names none; and keeps every command's line.
    /// </summary>
    private Answers Saying(List<string> asked, int exit, string output)
        => new((command, _) =>
        {
            asked.Add(Line(command));

            foreach (var file in output.Split('\n').Where(line => line.Contains("::", StringComparison.Ordinal) && !line.StartsWith("ERROR: ", StringComparison.Ordinal)).Select(line => line[..line.IndexOf("::", StringComparison.Ordinal)]))
            {
                if (!File.Exists(_temp.Combine(file)))
                {
                    _temp.WriteFile(file, string.Empty);
                }
            }

            return new ShardAnswer(exit, output, string.Empty);
        });

    /// <summary>
    /// Says <paramref name="version"/> where pytest is asked which it is, as it says it from 7.0, and what <see cref="Saying"/>
    /// says to anything else; keeps every command's line.
    /// </summary>
    private Answers Versioned(List<string> asked, string version, int exit, string output)
    {
        var saying = Saying(asked, exit, output);

        return new((command, _) =>
        {
            if (command.Arguments is not [.., "--version"])
            {
                return saying.Answer(command);
            }

            asked.Add(Line(command));

            return new ShardAnswer(0, $"pytest {version}\n", string.Empty);
        });
    }

    /// <summary>
    /// Tests of one group of pytest-xdist's are dealt as one, as the harness's own module, which the listing has pytest load
    /// from the front of where Python looks, says of each; one of two groups ties both. Where Python is told to read no
    /// variable, no module can be handed to it, and where it wrote nothing nothing is known: no two shards run at once, and the listing says why.
    /// </summary>
    /// <param name="command">The leg's command.</param>
    /// <param name="wrote">What the module wrote; <see langword="null"/> where it wrote nothing.</param>
    /// <param name="together">Which of the four tests are dealt with which, by the first of them.</param>
    /// <param name="told">Whether the groups are told.</param>
    [Theory]
    [InlineData("pytest", "{}", "a b c d", true)]
    [InlineData("pytest", "{\"t.py::a\":[\"db\"],\"t.py::c\":[\"db\"],\"t.py::d\":[\"net\"]}", "a b a d", true)]
    [InlineData("python|-m|pytest", "{\"t.py::a\":[\"db\"],\"t.py::b\":[\"net\",\"db\"],\"t.py::d\":[\"net\"]}", "a a c a", true)]
    [InlineData("pytest", null, "a b c d", false)]
    [InlineData("python|-I|-m|pytest", null, "a b c d", false)]
    public async Task TestsOfOneXdistGroup_AreDealtAsOne(string command, string? wrote, string together, bool told)
    {
        const string Modules = "PYTHONPATH";

        _temp.WriteFile("t.py", string.Empty);

        var tests = Tests(command, new Answers((question, _) =>
        {
            Assert.Equal(!command.Contains("-I", StringComparison.Ordinal), question.Arguments.Contains("dssharness_groups"));

            if (question.Arguments.Contains("dssharness_groups"))
            {
                var places = question.Environment[Modules].Split(Path.PathSeparator);

                Assert.Equal("own", places[1]);
                Assert.Equal(ShardReporters.TextOf(ShardReporters.PytestGroups), File.ReadAllText(Path.Combine(places[0], "dssharness_groups.py")));

                if (wrote is not null)
                {
                    File.WriteAllText(question.Environment[ShardReporters.ReportVariable], wrote);
                }
            }

            return new ShardAnswer(0, "t.py::a\nt.py::b\nt.py::c\nt.py::d\n\n4 tests collected\n", string.Empty);
        }));
        var listing = await _strategy.ListAsync(tests with { Variable = name => name == Modules ? "own" : null }, TestContext.Current.CancellationToken);
        var first = listing.Units.Select(unit => unit.Name[^1..]).ToList();

        Assert.Equal(together, string.Join(' ', listing.Units.Select((unit, at) => unit.Together is null ? first[at] : first[listing.Units.ToList().FindIndex(other => other.Together == unit.Together)])));
        Assert.Equal(told ? null : "which of its tests pytest-xdist's groups keep in one process could not be asked", listing.OneAtATime);
    }

    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(
            _temp.Path,
            words[0],
            results => [.. words[1..].Select(word => word.Replace("{results}", results, StringComparison.Ordinal))],
            answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }
}
