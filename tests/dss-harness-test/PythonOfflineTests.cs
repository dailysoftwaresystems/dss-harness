using System.Collections.Concurrent;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DssHarness.Tests;

/// <summary>
/// The tools that bind Python fetch nothing, install nothing and leave nothing of theirs outside the graph's folder, whatever the project's own configuration has them do: held by the real ones, with no program of theirs told
/// where to fetch from.
/// </summary>
public sealed class PythonOfflineTests
{
    /// <summary>A project that has mypy install the stubs it misses, write reports and start workers is bound with none of that done.</summary>
    [Theory]
    [InlineData("mypy.ini", "[mypy]\ninstall_types = True\nnon_interactive = True\nnum_workers = 2\nlinecount_report = out/lines\njunit_xml = out/junit.xml\nplugins =\n    tools/my plug.py:own\n")]
    [InlineData("pyproject.toml", "[tool.mypy]\ninstall_types = true\nnon_interactive = true\nlinecount_report = \"out/lines\"\njunit_xml = \"out/junit.xml\"\nplugins = [\"tools/my plug.py:own\"]\n")]
    public async Task Mypy_InstallsAndWritesNothing_WhateverTheProjectHasItDo(string file, string configuration)
    {
        var starts = new Watched();
        using var tree = await SyncedAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null, starts),
            (file, configuration), ("cart.py", "import yaml\n\n\ndef make() -> int:\n    return yaml.dump(1)\n"), ("use.py", "from cart import make\n\n\ndef used() -> int:\n    return make()\n"),
            ("tools/my plug.py", "from mypy.plugin import Plugin\n\n\nclass Own(Plugin):\n    pass\n\n\ndef own(version: str) -> type[Plugin]:\n    return Own\n"));

        Assert.Equal(["python:cart.make"], Reached(tree, "python:use.used"));
        Assert.DoesNotContain(starts.Said, said => said.Contains("Installing missing stub packages", StringComparison.Ordinal));
    }

    /// <summary>A project whose options have pytest write a report, a log and what it traced has each test's fixtures told with none of them written.</summary>
    [Fact]
    public async Task Pytest_WritesNothing_WhateverTheProjectHasItDo()
    {
        _ = await PythonTools.WithAsync("pytest");
        using var tree = await SyncedAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            ("pytest.ini", "[pytest]\naddopts = --junitxml=out.xml --debug trace.log --log-file run.log -p plug\nlog_file = other.log\n"), ("plug.py", "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n"),
            ("test_a.py", "def test_a(card):\n    assert card\n"));

        Assert.Equal(["python:plug.card"], Reached(tree, "python:test_a.test_a"));
    }

    /// <summary>The options are those of the file pytest itself takes for the tests asked of, below the folder the checker's project is: what it has pytest write is left out, and what loads its fixtures is not taken for another file's.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("[pytest]\naddopts = --junitxml=root.xml --cov=src\n")]
    public async Task Pytest_IsGivenTheOptionsOfTheFileItTakes(string? above)
    {
        _ = await PythonTools.WithAsync("pytest");
        using var tree = await SyncedAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            [("mypy.ini", "[mypy]\n"), ("svc/pytest.ini", "[pytest]\npythonpath = .\naddopts = --junitxml=out.xml -p plug\n"), ("svc/plug.py", "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n"),
                ("svc/a/test_a.py", "def test_a(card):\n    assert card\n"), ("svc/b/test_b.py", "def test_b(card):\n    assert card\n"), .. above is null ? [] : ((string, string)[])[("pytest.ini", above)]]);

        Assert.Equal(["python:svc.plug.card"], Reached(tree, "python:svc.a.test_a.test_a"));
        Assert.Equal(["python:svc.plug.card"], Reached(tree, "python:svc.b.test_b.test_b"));
    }

    /// <summary>pyright makes a folder of its own in a temporary one, and leaves it where it is ended: that one is the graph's, and goes with the run.</summary>
    [Fact]
    public async Task Pyright_LeavesNothingInTheTemporaryFolder()
    {
        using var temporary = new TempDirectory();
        var starts = new Watched { Temporary = temporary.Path };
        using var tree = await SyncedAsync(new PythonTools.Machine(null, PythonTools.Pyright(), starts), ("cart.py", "def make() -> int:\n    return 1\n"), ("use.py", "from cart import make\n\n\ndef used() -> int:\n    return make()\n"));

        Assert.Equal(["python:cart.make"], Reached(tree, "python:use.used"));

        Assert.Empty(Directory.EnumerateFileSystemEntries(temporary.Path));
        var own = Assert.Single(starts.Own.Distinct());
        Assert.StartsWith(tree.Run.GraphResolvedDirectory("base"), own, StringComparison.Ordinal);
        Assert.False(Directory.Exists(own));
    }

    /// <summary>A program of Python's is started with no installer it may run let onto the network, and with none of what the user's shell tells pytest and mypy.</summary>
    [Fact]
    public async Task AProgramOfPythons_IsStartedWithNoInstallerLetOut()
    {
        var starts = Substitute.For<IProcessRunner>();
        IReadOnlyDictionary<string, string?>? given = null;
        starts.RunAsync(Arg.Do<ProcessRequest>(request => given = request.Environment), Arg.Any<CancellationToken>()).ThrowsAsync(new ProgramStartException("python", "none there."));
        _ = await PythonChildren.RunAsync(starts, "python", [], Path.GetTempPath(), new Dictionary<string, string?>(StringComparer.Ordinal), TestContext.Current.CancellationToken);

        Assert.Equal(("1", "1"), (given!["PIP_NO_INDEX"], given["UV_OFFLINE"]));
        Assert.All((string[])["PYTHONPATH", "MYPYPATH", "MYPY_NUM_WORKERS", "PYTEST_ADDOPTS", "PYTEST_PLUGINS", "PYTEST_DEBUG"], name => Assert.Null(given[name]));
    }

    /// <summary>What is left out of a configuration of mypy, and that the rest of it reads as it did where it stood; a configuration that sets none of it is handed as it is.</summary>
    [Fact]
    public void WhatAConfigurationOfMypyHasItFetchOrWrite_IsLeftOut()
    {
        var folder = OperatingSystem.IsWindows() ? "C:/shop" : "/shop";
        Assert.Null(MypySettings.Without("[mypy]\nstrict = True\nplugins = plug.py\n[mypy-shop.report]\nignore_missing_imports = True\n", folder, _ => true));
        Assert.Equal(
            $"[mypy]\ndssharness_left_out_1 = True\ndssharness_left_out_2=out\nmypy_path = {folder}/src:{folder}/lib\nplugins = {folder}/tools/plug.py, pydantic.mypy, gone.py\n",
            MypySettings.Without("[mypy]\ninstall_types = True\nhtml_report=out\nmypy_path = $MYPY_CONFIG_FILE_DIR/src:${MYPY_CONFIG_FILE_DIR}/lib\nplugins = tools/plug.py, pydantic.mypy, gone.py\n", folder, path => !path.EndsWith("gone.py", StringComparison.Ordinal)));
        Assert.Equal(
            $"[mypy]\ndssharness_left_out_1 = out\nplugins: {folder}/a b.py:own, {folder}/plug.py,\n  {folder}/deep/c.py:make\n  gone.py:own\n  pydantic.mypy\nfiles = plug.py\n",
            MypySettings.Without("[mypy]\nhtml_report = out\nplugins: a b.py:own, plug.py,\n  deep/c.py:make\n  gone.py:own\n  pydantic.mypy\nfiles = plug.py\n", folder, path => !path.EndsWith("gone.py", StringComparison.Ordinal)));
        Assert.Equal("[tool]\nmypy = { \"dssharness_left_out_1\" = true, dssharness_left_out_2 = \"a.xml\" }\n", MypySettings.Without("[tool]\nmypy = { \"non_interactive\" = true, junit_xml = \"a.xml\" }\n", folder, _ => false));
    }

    /// <summary>A comment by which mypy says nothing of a file is another's of the same length, so every line and column is the file's; one that says so of a line, or of some errors, stays.</summary>
    [Fact]
    public void ACommentThatHasMypySayNothingOfAFile_IsLeftOut()
    {
        Assert.Equal("\ufeff# mypy  ignore-errors\nx = 1\n", Without("\ufeff# mypy: ignore-errors\nx = 1\n"));
        Assert.Equal("#!/usr/bin/python\r\n\r\n# type  ignore\r\nx = 1\r\n", Without("#!/usr/bin/python\r\n\r\n# type: ignore\r\nx = 1\r\n"));
        Assert.Equal("x = 1\n# mypy  strict, ignore_errors=True\n", Without("x = 1\n# mypy: strict, ignore_errors=True\n"));
        Assert.Null(Without("# mypy: disable-error-code=misc\nx = 1  # type: ignore\n# type: ignore\n"));

        static string? Without(string text) => MypySettings.Without(System.Text.Encoding.UTF8.GetBytes(text)) is { } without ? System.Text.Encoding.UTF8.GetString(without) : null;
    }

    /// <summary>What is left out of pytest's options, each with its value written apart or not, and every other kept word for word; options with none of it are pytest's to read where they stand.</summary>
    [Fact]
    public void WhatAProjectsOptionsHavePytestWriteOrSend_IsLeftOut()
    {
        Assert.Equal(["-o", "log_file="], PytestFixtures.Arguments("/cache", ["-p", "plug", "--ds=a.b"]).TakeLast(2));
        Assert.Equal(
            "addopts='-p' 'plug' '-k' 'a '\"'\"'b' '-ra'",
            PytestFixtures.Arguments("/cache", ["-p", "plug", "--doctest-modules", "--doctest-glob", "*.txt", "--pastebin=all", "--debug", "-k", "a 'b", "--cov=src", "--cov", "src", "--cov-branch", "-ra", "--html", "a.html", "--junit-xml=x", "--json-report", "--json-report-file=out/r.json"])[^1]);
    }

    private static List<string> Reached(CodebaseGraphTree tree, string from) => [.. tree.Symbols().Edges.Where(edge => edge.From == from && edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Uses or CodeEdgeKinds.References && edge.From == from).Select(edge => edge.To).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>The tree of <paramref name="files"/>, synced: with those files alone in it after.</summary>
    private static async Task<CodebaseGraphTree> SyncedAsync(PythonTools.Machine machine, params (string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        var before = Held();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(machine.Resolver(tree));
        await tree.SyncAsync();
        Assert.Equal(before, Held());
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.All(files.Where(file => file.Path.EndsWith(".py", StringComparison.Ordinal)), file => Assert.Null(queries.ExtractOf(file.Path)!.Lack?.Why));
        return tree;

        List<string> Held() => [.. Directory.EnumerateFileSystemEntries(tree.Tree, "*", SearchOption.AllDirectories).Select(entry => Path.GetRelativePath(tree.Tree, entry)).Where(entry => !entry.StartsWith(".git", StringComparison.Ordinal) && !entry.StartsWith(".orchestrators", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
    }

    /// <summary>The machine's programs, what each said and where each was told to put what is of its run alone.</summary>
    private sealed class Watched : IProcessRunner
    {
        public ConcurrentQueue<string> Said { get; } = new();

        public ConcurrentQueue<string> Own { get; } = new();

        /// <summary>What each child takes for the machine's temporary folder, but where it is told one by a name of its tool's own.</summary>
        public string? Temporary { get; init; }

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var environment = new Dictionary<string, string?>(request.Environment ?? new Dictionary<string, string?>(), StringComparer.Ordinal);

            if (environment.GetValueOrDefault("PYRIGHT_TMPDIR") is { } own)
            {
                Own.Enqueue(own);
            }

            foreach (var name in Temporary is null ? [] : (string[])["TEMP", "TMP", "TMPDIR"])
            {
                Assert.Equal(environment.GetValueOrDefault("PYRIGHT_TMPDIR"), environment.GetValueOrDefault(name));
                environment[name] = Temporary;
            }

            var result = await PythonTools.Runner.RunAsync(request with { Environment = environment }, cancellationToken);
            Said.Enqueue(result.StandardOutput + result.StandardError);
            return result;
        }

        public ProgramLocation Locate(string command) => PythonTools.Runner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => PythonTools.Runner.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => ((IProcessRunner)PythonTools.Runner).Sees(environment);
    }
}
