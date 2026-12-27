using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>Which environment is a project's and which mypy it is checked by, told by looking (<see cref="PythonInstalls"/>), and the folders its configuration names (<see cref="PythonRoots"/>).</summary>
public sealed class PythonInstallsTests : IDisposable
{
    private readonly TempDirectory _tree = new();
    private readonly TempDirectory _elsewhere = new();

    public void Dispose()
    {
        _tree.Dispose();
        _elsewhere.Dispose();
    }

    /// <summary>The environment is the nearest folder's: its .venv before its venv before the one other it holds; none is chosen of two that no name tells apart.</summary>
    [Fact]
    public async Task TheEnvironment_IsTheNearestFoldersOwn()
    {
        Environment("env");
        Assert.Equal(_tree.Combine("env"), await Of("app/deep"));

        Environment("other");
        Assert.Null(await Of("app/deep"));

        Environment("venv");
        Assert.Equal(_tree.Combine("venv"), await Of("app/deep"));

        Environment(".venv");
        Assert.Equal(_tree.Combine(".venv"), await Of("app/deep"));

        Environment("app/venv");
        Assert.Equal(_tree.Combine("app", "venv"), await Of("app/deep"));
        Assert.Equal(_tree.Combine(".venv"), await Of(string.Empty));

        async Task<string?> Of(string folder) => (await Installs(null, null).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).EnvironmentOf(_tree.Path, folder) is { } found ? Path.GetFullPath(found.Folder) : null;
    }

    /// <summary>Where no folder holds one, the one the command was started in is the project's; and a folder with no interpreter is none.</summary>
    [Fact]
    public async Task WithoutOne_TheOneTheCommandIsRunInIs()
    {
        _tree.WriteFile(".venv/pyvenv.cfg", string.Empty);
        Assert.Null((await Installs(null, null).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).EnvironmentOf(_tree.Path, string.Empty));
        Environment("active");
        Assert.Equal(_tree.Combine("active"), (await Installs(null, _tree.Combine("active")).OverAsync(_elsewhere.Path, TestContext.Current.CancellationToken)).EnvironmentOf(_elsewhere.Path, string.Empty)?.Folder);
        Assert.Null((await Installs(null, "active").OverAsync(_elsewhere.Path, TestContext.Current.CancellationToken)).EnvironmentOf(_elsewhere.Path, string.Empty));
    }

    /// <summary>mypy is the environment's, run by its interpreter; else the PATH's, told to read the environment's packages; and its key moves with a package of either.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Mypy_IsTheEnvironments_ElseThePaths(bool windows)
    {
        var (python, packages) = windows ? ("Scripts/python.exe", "Lib/site-packages") : ("bin/python", "lib/python3.14/site-packages");
        Assert.Null((await Installs(null, null, windows).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).MypyOf(_tree.Path, string.Empty));

        // A mypy of its own, whose interpreter stands beside it.
        var program = Path.GetFullPath(_elsewhere.WriteFile(windows ? "Scripts/mypy.exe" : "bin/mypy", string.Empty));
        var own = Path.GetFullPath(_elsewhere.WriteFile(python, string.Empty));
        Directory.CreateDirectory(_elsewhere.Combine(packages));
        var alone = (await Installs(program, null, windows).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).MypyOf(_tree.Path, string.Empty)!;
        Assert.Equal((program, 0, own, null), (alone.Program, alone.Leading.Count, alone.Python, alone.Reads));

        _tree.WriteFile(".venv/pyvenv.cfg", string.Empty);
        var project = Path.GetFullPath(_tree.WriteFile($".venv/{python}", string.Empty));
        _tree.WriteFile($".venv/{packages}/requests-2.32.dist-info/METADATA", string.Empty);
        var reading = (await Installs(program, null, windows).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).MypyOf(_tree.Path, string.Empty)!;
        Assert.Equal((program, project, project), (reading.Program, reading.Python, reading.Reads));
        Assert.NotEqual(alone.Key, reading.Key);

        _tree.WriteFile($".venv/{packages}/mypy/__main__.py", string.Empty);
        var held = (await Installs(program, null, windows).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).MypyOf(_tree.Path, string.Empty)!;
        Assert.Equal((project, project, null), (held.Program, held.Python, held.Reads));
        Assert.Equal(["-m", "mypy"], held.Leading);

        _tree.WriteFile($".venv/{packages}/mypy-2.5.0.dist-info/METADATA", string.Empty);
        Assert.NotEqual(held.Key, (await Installs(program, null, windows).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).MypyOf(_tree.Path, string.Empty)!.Key);
    }

    /// <summary>
    /// A worktree with no environment of its own has the one the main checkout has for the same folder, before the one
    /// the command is run in; what is that checkout's own code is told from what is installed there, and from what is no checkout's.
    /// </summary>
    [Fact]
    public async Task AWorktree_HasTheMainCheckoutsEnvironment()
    {
        Environment("app/.venv");
        Environment("active");
        _tree.WriteFile("trees/a1/app/x.py", string.Empty);
        var tree = _tree.Combine("trees", "a1");
        Assert.Equal(_tree.Combine("active"), await Of(tree, "app/deep"));

        // A folder another repository stands in, or a submodule of it, is none of that one's checkouts.
        Directory.CreateDirectory(_tree.Combine(".git", "worktrees", "a1"));
        Assert.Equal(_tree.Combine("active"), await Of(tree, "app/deep"));

        _tree.WriteFile("trees/a1/.git", $"gitdir: {PathContainment.Forward(_tree.Combine(".git", "worktrees", "a1"))}\n");
        Assert.Equal(_tree.Combine("app", ".venv"), await Of(tree, "app/deep"));
        Assert.Equal(_tree.Combine("active"), await Of(tree, "lib"));

        var installs = await Installs(null, null).OverAsync(tree, TestContext.Current.CancellationToken);
        Assert.Equal(_tree.Path, installs.OfAnother(tree, _tree.Combine("src", "shop", "cart.py")));
        Assert.Null(installs.OfAnother(tree, _tree.Combine("app", ".venv", "Lib", "site-packages", "requests", "api.py")));
        Assert.Null(installs.OfAnother(tree, _elsewhere.Combine("cart.py")));

        // A project of that checkout installed to be edited is the worktree's own folder; what is outside the repository, and a line that runs code, name none of it.
        Assert.Empty(installs.SourcesOf(tree, "app/deep"));
        _tree.WriteFile("trees/a1/libs/pay/src/pay.py", string.Empty);
        _tree.WriteFile("app/.venv/Lib/site-packages/pay.pth", $"# pay\nimport pay\n{_tree.Combine("libs", "pay", "src")}\n{_tree.Combine("libs", "gone")}\n{_elsewhere.Path}\n");
        Assert.Equal(["libs/pay/src"], (await Installs(null, null).OverAsync(tree, TestContext.Current.CancellationToken)).SourcesOf(tree, "app/deep"));

        async Task<string?> Of(string root, string folder) => (await Installs(null, _tree.Combine("active")).OverAsync(root, TestContext.Current.CancellationToken)).EnvironmentOf(root, folder) is { } found ? Path.GetFullPath(found.Folder) : null;
    }

    /// <summary>The PATH's pyright is the package its program is a file of, or the one beside the program, whatever the folder that holds both is named.</summary>
    [Theory]
    [InlineData("tools/pyright-langserver", "tools/node_modules/pyright")]
    [InlineData("pyright/pyright-langserver", "pyright/node_modules/pyright")]
    [InlineData("lib/node_modules/pyright/langserver.index.js", "lib/node_modules/pyright")]
    public async Task Pyright_IsThePackageOfThePathsProgram(string program, string package)
    {
        var server = Path.GetFullPath(_elsewhere.WriteFile($"{package}/langserver.index.js", string.Empty));
        var path = program.EndsWith(".js", StringComparison.Ordinal) ? server : _elsewhere.WriteFile(program, string.Empty);

        Assert.Equal(server, (await Installs(null, null, pyright: path).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PyrightOf(_tree.Path, string.Empty)?.Server);
        Assert.Null((await Installs(null, null).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PyrightOf(_tree.Path, string.Empty));
    }

    /// <summary>The program of pip's package of that name, which fetches pyright, and Node.js where there is none, as it runs, is no pyright: none is started where it is all there is.</summary>
    [Fact]
    public async Task ThePyrightOfPipsPackage_IsNone()
    {
        _elsewhere.WriteFile("venv/lib/python3.14/site-packages/pyright/langserver.py", string.Empty);
        var path = _elsewhere.WriteFile("venv/bin/pyright-langserver", "#!/venv/bin/python\n");

        Assert.Null((await Installs(null, null, pyright: path).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PyrightOf(_tree.Path, string.Empty));
    }

    /// <summary>pytest is the environment's, run by its interpreter; the PATH's where the project has no environment, and none in place of one an environment lacks.</summary>
    [Fact]
    public async Task Pytest_IsTheEnvironments_ElseThePathsWhereThereIsNone()
    {
        Assert.Null((await Installs(null, null).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PytestOf(_tree.Path, string.Empty));
        var program = Path.GetFullPath(_elsewhere.WriteFile("Scripts/pytest.exe", string.Empty));
        var alone = (await Installs(null, null, pytest: program).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PytestOf(_tree.Path, string.Empty)!;
        Assert.Equal((program, 0), (alone.Program, alone.Leading.Count));
        _elsewhere.WriteFile("Lib/site-packages/pytest-9.0.2.dist-info/METADATA", string.Empty);
        Assert.NotEqual(alone.Key, (await Installs(null, null, pytest: program).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PytestOf(_tree.Path, string.Empty)!.Key);

        Environment(".venv");
        Assert.Null((await Installs(null, null, pytest: program).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PytestOf(_tree.Path, string.Empty));
        _tree.WriteFile(".venv/Lib/site-packages/pytest/__main__.py", string.Empty);
        var held = (await Installs(null, null, pytest: program).OverAsync(_tree.Path, TestContext.Current.CancellationToken)).PytestOf(_tree.Path, string.Empty)!;
        Assert.Equal((_tree.Combine(".venv", "Scripts", "python.exe"), "-m pytest"), (held.Program, string.Join(' ', held.Leading)));
    }

    /// <summary>The folders mypy_path names of the project, in each form it is written in; one outside it is mypy's own to look in.</summary>
    [Theory]
    [InlineData("mypy.ini", "[mypy]\nmypy_path = src, ./stubs:/opt/lib,../beside\n    $MYPY_CONFIG_FILE_DIR/gen\n[mypy-shop]\nmypy_path = no\n", "src stubs gen")]
    [InlineData("setup.cfg", "[mypy]\nmypy_path = lib\\inner\n", "lib/inner")]
    [InlineData("pyproject.toml", "[tool.mypy]\nmypy_path = [\"src\", \"a/../b\"]\n", "src b")]
    [InlineData("pyproject.toml", "[tool.mypy]\nmypy_path = \"${MYPY_CONFIG_FILE_DIR}\"\n", "")]
    public void MypysPath_IsReadOfItsConfiguration(string file, string text, string folders) => Assert.Equal(folders, string.Join(' ', PythonRoots.OfMypy(file, text)));

    private void Environment(string folder)
    {
        _tree.WriteFile($"{folder}/pyvenv.cfg", string.Empty);
        _tree.WriteFile($"{folder}/Scripts/python.exe", string.Empty);
    }

    private static PythonInstalls Installs(string? mypy, string? active, bool windows = true, string? pytest = null, string? pyright = null) => new(PythonTools.Files, windows, new Machine(mypy, active, pytest, pyright));

    /// <summary>A machine whose PATH holds a mypy and a pytest or none, and whose environment names an active environment or none.</summary>
    private sealed class Machine(string? mypy, string? active, string? pytest, string? pyright) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => throw new InvalidOperationException("nothing is run to look");

        public ProgramLocation Locate(string command) => command == "mypy" && mypy is not null ? new(command, ProgramFound.OnPath, mypy) : command == "pytest" && pytest is not null ? new(command, ProgramFound.OnPath, pytest)
            : command == "pyright-langserver" && pyright is not null ? new(command, ProgramFound.OnPath, pyright) : command == "node" && pyright is not null ? new(command, ProgramFound.OnPath, "node") : new(command, ProgramFound.Nowhere);

        public ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => new Dictionary<string, string?>(StringComparer.Ordinal) { ["VIRTUAL_ENV"] = active };
    }
}
