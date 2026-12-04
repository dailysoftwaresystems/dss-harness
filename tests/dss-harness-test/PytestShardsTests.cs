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
    private const string Ends1 = "pytest ends 1 where a test failed, whatever else a plugin it loads did, and ";

    /// <summary>What a run given its tests by node id is given.</summary>
    private const string Given = "pytest|tests/test_cart.py::test_adds";

    /// <summary>
    /// pytest says a failed run's failure is its red tests' alone by its exit code 1, which it ends with only where tests it
    /// ran failed, where the run loads no plugin beyond pytest's own - here, the first way it may: the header that run printed
    /// names none it ran with - its line of them absent or empty, a line a test printed after the header none; one that names
    /// any leaves it untold, naming them, and one whose output shows no header - <c>-q</c> and <c>--no-header</c> leave it
    /// out, the latter its platform's line with it - or cannot be read leaves it unread, as one whose header names no root
    /// directory does. A pytest before 8 names its configuration file in the line of its root directory, where it is read
    /// as a later one's own line is. Every other ending says why its run may have failed beyond them, by what pytest ends
    /// with it for, whatever it printed.
    /// </summary>
    /// <param name="exitCode">What pytest ended with; none where it ended otherwise.</param>
    /// <param name="output">
    /// What it printed: <c>plugins</c>, <c>none</c>, <c>empty</c>, <c>later</c>, <c>quiet</c>, <c>no-header</c>,
    /// <c>no-platform</c>, <c>no-root</c>, <c>before-8</c> - whose configuration file loads a plugin - or <c>unread</c> where
    /// it cannot be read.
    /// </param>
    /// <param name="beyond">Why its run may have failed beyond its red tests; empty where its failure is theirs alone.</param>
    [Theory]
    [InlineData(1, "none", "")]
    [InlineData(1, "empty", "")]
    [InlineData(1, "later", "")]
    [InlineData(1, "plugins", Ends1 + "its header names the plugins it ran with, cov-6.0.0, timeout-2.3.1")]
    [InlineData(1, "quiet", Ends1 + "its output shows no header of pytest's - -q and --no-header leave it out - so which plugins it ran with is not read")]
    [InlineData(1, "no-header", Ends1 + "its output shows no header of pytest's - -q and --no-header leave it out - so which plugins it ran with is not read")]
    [InlineData(1, "no-platform", Ends1 + "its output shows no header of pytest's - -q and --no-header leave it out - so which plugins it ran with is not read")]
    [InlineData(1, "no-root", Ends1 + "its header names no root directory, so neither its configuration file nor which conftest.py files pytest loads for its tests is read")]
    [InlineData(1, "before-8", Ends1 + "the addopts of 'pytest.ini', its configuration file, loads the plugin tests.plug with -p")]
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
            "plugins" => Starts + Platform + "plugins: cov-6.0.0, timeout-2.3.1\n" + Ran,
            "empty" => Starts + Platform + "plugins: \n" + Ran,
            "later" => Starts + Platform + Ran + "plugins: cov-6.0.0\n",
            "quiet" => ".F                                                                       [100%]\n",
            "no-header" => Starts + Ran,
            "no-platform" => Starts + "rootdir: {root}\nplugins: \n" + Ran,
            "no-root" => Starts + Versions + Ran,
            "before-8" => Starts + Versions + "rootdir: {root}, configfile: pytest.ini, testpaths: tests\n" + Ran,
            _ => Starts + Platform + Ran,
        };
        _temp.WriteFile("pytest.ini", output == "before-8" ? "[pytest]\naddopts = -p tests.plug\n" : "[pytest]\n");
        var ended = Shards.Ended(exitCode, Shards.RootedIn(printed, _temp.Path), Tests(Given));

        Assert.Equal(beyond.Length == 0 ? null : beyond, await _strategy.BeyondAsync(output == "unread" ? ended with { Output = new PhaseOutputTests.Unread() } : ended, TestContext.Current.CancellationToken));
        Assert.Equal(
            "its exit code 1, which pytest ends with where tests it collected and ran failed - and with none of its other codes: 2 where its run was interrupted, 3 at an internal error, 4 at a usage error, 5 where it collected no test - where its run loads no plugin beyond pytest's own: its header names none, -p names none but one it unloads (no:) on its command line, in PYTEST_ADDOPTS, in an addopts -o gives or in its configuration file's addopts, PYTEST_PLUGINS is not set, and no conftest.py pytest may load for its tests binds pytest_plugins or any other name that begins pytest_, a hook's, at its top: one in each directory from each path it is given - its testpaths, or where it starts, where it is given none - up to its root directory, or past it up to where --confcutdir or its configuration file's directory stops it, and each below a directory it is given, ignored or not, as its tree's listing lists them, but in a directory pytest passes by - its norecursedirs, a virtual environment, __pycache__",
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
        var ended = Shards.Ended(1, Printed(config), tests) with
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

        var ended = Shards.Ended(1, Printed("pytest.ini"), Tests(Given)) with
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
    /// passes by.
    /// </summary>
    /// <param name="line">The run's command, its words parted by <c>|</c>.</param>
    /// <param name="config">What its pytest.ini holds.</param>
    /// <param name="conftest">Where a conftest.py is, from where its tests start; none where there is none.</param>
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
            "unlisted" => tests with { Listed = _ => throw new HarnessException(HarnessExit.CommandFailed, "git could not list them.") },
            "nested" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName(Path.GetDirectoryName(conftest)!.Replace('\\', '/') + "/", IsUtf8: true)]) },
            "linked" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName(Path.GetDirectoryName(conftest)!.Replace('\\', '/'), IsUtf8: true)]) },
            "latin-file" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName("tests/\uFFFD.py", IsUtf8: false) { Quoted = "tests/\\351.py" }]) },
            "latin" => tests with { Listed = _ => Task.FromResult<IReadOnlyList<Core.Git.GitName>>([new Core.Git.GitName("tests/�/conftest.py", IsUtf8: false) { Quoted = "tests/\\351/conftest.py" }]) },
            _ => tests,
        };

        Assert.Equal(beyond.Length == 0 ? null : Ends1 + beyond, await _strategy.BeyondAsync(Shards.Ended(1, Printed("pytest.ini"), tests), TestContext.Current.CancellationToken));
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
            await _strategy.BeyondAsync(Shards.Ended(1, Printed(string.Empty).Replace(_temp.Path, elsewhere, StringComparison.Ordinal), tests), cancellationToken));
        Assert.Equal(
            Ends1 + $"its tests start in '{_temp.Path}', which is not in its tree, so which conftest.py files pytest loads for them is not read",
            await _strategy.BeyondAsync(Shards.Ended(1, Printed(string.Empty).Replace(_temp.Path, _temp.Combine("sub"), StringComparison.Ordinal), below), cancellationToken));
        Assert.Equal(
            Ends1 + "'conftest.py', which pytest may load for its tests, binds pytest_configure at its top" + Hook,
            await _strategy.BeyondAsync(Shards.Ended(1, Printed(string.Empty), tests), cancellationToken));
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
            await _strategy.BeyondAsync(Shards.Ended(1, Printed(config, _temp.Combine(root)), Tests(line)), TestContext.Current.CancellationToken));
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
    /// What a run that failed by a test printed, its header naming no plugin it ran with, its root directory
    /// <paramref name="root"/> - where its tests start where none is given - and <paramref name="config"/> as its
    /// configuration file where it names one.
    /// </summary>
    /// <param name="config">The configuration file; empty where it read none.</param>
    /// <param name="root">Its root directory, whole; none where it is where its tests start.</param>
    private string Printed(string config, string? root = null)
        => "============================= test session starts ==============================\n"
            + $"platform linux -- Python 3.14.3, pytest-9.2.0, pluggy-1.6.0\nrootdir: {root ?? _temp.Path}\n"
            + (config.Length == 0 ? string.Empty : $"configfile: {config}\n")
            + "collected 2 items\n\ntests/test_cart.py .F                                                    [100%]\n";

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
    /// pytest is known by its own program, or by Python given <c>-m pytest</c> after Python's own options alone; by nothing
    /// else - not after a script, whose arguments they are, nor after an option of Python's that prints and ends.
    /// </summary>
    [Theory]
    [InlineData("python|tools/run.py|-m|pytest", false)]
    [InlineData("python|-V|-m|pytest", false)]
    [InlineData("pytest", true)]
    [InlineData("pytest|-q|tests", true)]
    [InlineData("python|-m|pytest|tests", true)]
    [InlineData("python|-B|-m|pytest", true)]
    [InlineData("python|-X|utf8=1|-m|pytest", true)]
    [InlineData("python|-m|unittest", false)]
    [InlineData("python|script.py", false)]
    [InlineData("python", false)]
    public void It_is_known_by_pytest_or_by_python_given_its_module(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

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
        Assert.Equal("python -m pytest -k adds -q -v --collect-only --verbosity=-1 tests", asked.Single());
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
            () => _strategy.ListAsync(Tests("pytest|tests/test_cart.py::matches_nothing", Saying([], 4, "ERROR: not found: tests/test_cart.py::matches_nothing\ncollected 0 items\n")), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("pytest did not list the tests it collected: it exited 4: ERROR: not found: tests/test_cart.py::matches_nothing. No test was run.", refused.Message);
    }

    /// <summary>A node id no argument chooses alone - one that begins with '-', or holds '::' inside its brackets - is refused, and no test is read as none.</summary>
    [Theory]
    [InlineData("tests/test_cart.py::test_value[a::b]")]
    [InlineData("-tests/test_cart.py::test_x")]
    public async Task A_node_id_no_argument_chooses_alone_is_refused(string id)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("pytest", Saying([], 0, $"tests/test_cart.py::test_value[a-b]\n{id}\n\n2 tests collected in 0.01s\n")), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal($"pytest lists '{id}', and no argument can choose that node id alone: one that begins with '-' or holds '::' inside its brackets cannot be given. No test was run.", refused.Message);
    }

    /// <summary>
    /// A shard is given its units by their node ids in place of the command's own directories, with its JUnit report below the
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
            $"{kept} --junitxml={run.Report} --basetemp={run.Results}.basetemp tests/test_cart.py::test_adds tests/test_cart.py::test_stacked[a-1]",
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
            ["pytest --collect-only --verbosity=-1 tests", "pytest --collect-only --verbosity=-1 --override-ini=verbosity_test_cases=-1 tests"],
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
    /// configuration or root, a plugin in either spelling, and an override of the options that name its tests - never an
    /// override of anything else, nor an option that chooses among what it collects.
    /// </summary>
    [Theory]
    [InlineData("pytest|-c|other.ini|tests", "-c other.ini")]
    [InlineData("pytest|--config-file=other.toml|tests", "--config-file=other.toml")]
    [InlineData("pytest|--rootdir|sub|tests", "--rootdir sub")]
    [InlineData("pytest|-p|xdist.plugin|-pcustom|tests", "-p xdist.plugin,-pcustom")]
    [InlineData("python|-m|pytest|-o|python_files=check_*.py|--override-ini=python_classes=Check|-o|python_functions = check_*|tests", "-o python_files=check_*.py,--override-ini=python_classes=Check,-o python_functions = check_*")]
    [InlineData("pytest|-o|junit_family=xunit2|-k|adds|-m|slow|tests", "")]
    public void What_has_pytest_collect_by_what_the_graph_does_not_read_is_reported_as_given(string command, string collects)
        => Assert.Equal(collects.Length == 0 ? [] : collects.Split(','), _strategy.CollectsBy(Tests(command)));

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
