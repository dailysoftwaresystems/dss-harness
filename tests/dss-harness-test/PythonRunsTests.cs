using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>In how many runs a checker reads a project, by where Python finds each module (<see cref="PythonRuns"/>, <see cref="PythonModules"/>).</summary>
public sealed class PythonRunsTests
{
    /// <summary>A project of packages under <c>src/</c> and tests beside it is one run, <c>src</c> on its path.</summary>
    [Fact]
    public void AProjectOfOnePackage_IsOneRunWithItsFolderOnThePath()
    {
        var plan = Of([], ("src/shop/__init__.py", ["shop"]), ("src/shop/cart.py", ["shop", "os"]), ("tests/test_cart.py", ["shop", "pytest"]), ("setup.py", ["setuptools"]));

        Assert.Equal(["src: src/shop/__init__.py src/shop/cart.py tests/test_cart.py setup.py"], Said(plan));
        Assert.Empty(plan.Unplaced);
    }

    /// <summary>
    /// Two hundred folders each with a <c>conftest.py</c> and a <c>test_utils.py</c> nothing imports are one run: a name no file asks
    /// for takes none of its own, and each file after the first of a name is read from a copy where it has no other.
    /// </summary>
    [Fact]
    public void NamesakesNothingImports_AreOneRun()
    {
        var files = Enumerable.Range(0, 200).SelectMany(at => new[] { ($"tests/t{at}/conftest.py", (string[])["shop"]), ($"tests/t{at}/test_utils.py", ["shop"]) }).ToArray();
        var run = Assert.Single(Of([], [("shop/__init__.py", []), .. files]).Runs);

        Assert.Equal(401, run.Files.Count);
        Assert.Empty(run.Folders);
        Assert.DoesNotContain(PythonModules.Of(run), module => module.Copied);
        Assert.Equal(["shop", "tests.t0.conftest", "tests.t0.test_utils"], PythonModules.Of(run).Take(3).Select(module => module.Module));
    }

    /// <summary>
    /// Two folders of tests that each import a <c>helpers.py</c> beside them are two runs, each with its own folder on the path and
    /// never the other's, which would answer with the other's helpers; the files that import neither are in the first alone.
    /// </summary>
    [Fact]
    public void ANameTakenFromTwoFolders_IsTwoRuns()
    {
        var plan = Of(
            [],
            ("shop/__init__.py", []), ("a/helpers.py", []), ("a/test_x.py", ["helpers", "shop"]), ("b/helpers.py", []), ("b/test_x.py", ["helpers", "shop"]), ("c/test_y.py", ["shop"]));

        Assert.Equal(["a: shop/__init__.py a/helpers.py a/test_x.py b/helpers.py c/test_y.py", "b: b/test_x.py"], Said(plan));
    }

    /// <summary>As many runs as the folders one name is taken from, however many names they share.</summary>
    [Fact]
    public void TheRuns_AreAsManyAsTheFoldersOneNameIsTakenFrom()
    {
        var plan = Of(
            [],
            [.. Enumerable.Range(0, 5).SelectMany(at => new[] { ($"t{at}/helpers.py", (string[])[]), ($"t{at}/data.py", []), ($"t{at}/test_x.py", ["helpers"]), ($"t{at}/test_y.py", ["data", "helpers"]) })]);

        Assert.Equal(["t0", "t1", "t2", "t3", "t4"], plan.Runs.Select(run => Assert.Single(run.Folders)));
        Assert.Equal(["t3/test_x.py", "t3/test_y.py"], plan.Runs[3].Files);
    }

    /// <summary>A file that takes a name from the project's own folder, or from outside it, is in no run where another folder gives it that name.</summary>
    [Fact]
    public void AFileThatTakesANameElsewhere_IsInNoRunThatGivesItAnother()
    {
        // The root's helpers for tests/deep, which has none beside it; a's own for a.
        Assert.Equal(["a: helpers.py a/helpers.py a/test_x.py", ": deep/test_y.py"], Said(Of([], ("helpers.py", []), ("a/helpers.py", []), ("a/test_x.py", ["helpers"]), ("deep/test_y.py", ["helpers"]))));

        // Two folders hold a package 'app' and nothing says which test_z takes: neither may stand on its path.
        Assert.Equal(
            ["one: one/app/__init__.py", "two: two/app/__init__.py", ": test_z.py"],
            Said(Of([], ("one/app/__init__.py", ["app"]), ("two/app/__init__.py", ["app"]), ("test_z.py", ["app"]))));
    }

    /// <summary>pytest puts the folder of a <c>conftest.py</c> above a test on the path; the project's configuration names others.</summary>
    [Fact]
    public void TheFolderOfAConftestAbove_AndTheConfiguredOnes_AreLookedInAfterTheFilesOwn()
    {
        Assert.Equal(["tests: tests/conftest.py tests/helpers.py tests/unit/test_x.py"], Said(Of([], ("tests/conftest.py", []), ("tests/helpers.py", []), ("tests/unit/test_x.py", ["helpers"]))));
        Assert.Equal([": tests/helpers.py tests/unit/test_x.py"], Said(Of([], ("tests/helpers.py", []), ("tests/unit/test_x.py", ["helpers"]))));
        Assert.Equal(["lib: lib/helpers.py unit/test_x.py"], Said(Of(["lib"], ("lib/helpers.py", []), ("unit/test_x.py", ["helpers"]))));
    }

    /// <summary>A file that imports the package by the folder it stands in - <c>src.shop</c> - is in a run without that folder on the path: a file has one name in a run.</summary>
    [Fact]
    public void AFileThatNamesTheFolderAPackageStandsIn_IsInARunWithoutIt()
        => Assert.Equal(
            ["src: src/shop/__init__.py src/shop/cart.py tests/test_a.py", ": tests/test_b.py"],
            Said(Of([], ("src/shop/__init__.py", []), ("src/shop/cart.py", ["shop"]), ("tests/test_a.py", ["shop"]), ("tests/test_b.py", ["src.shop"]))));

    /// <summary>A file no one process could run is in no run, and says so.</summary>
    [Fact]
    public void AFileThatTakesOneNameFromTwoFolders_IsInNoRun()
    {
        var plan = Of([], ("src/shop/__init__.py", []), ("tests/test_a.py", ["shop", "src.shop"]), ("tests/test_b.py", ["shop"]));

        Assert.Equal(
            [new("tests/test_a.py", "it takes its modules from folders that give the name 'src' to two, and one process holds one module of a name")],
            plan.Unplaced);
        Assert.Equal(["src: src/shop/__init__.py tests/test_b.py"], Said(plan));
    }

    /// <summary>
    /// Two folders of tests with a <c>helpers.py</c> each import a third module that itself imports <c>helpers</c>: Python gives it
    /// the helpers of the folder the process starts in, so the tests of each are answered by a run with their own folder on its path,
    /// told from what the first run read, and the module's own answers by one that gives it none.
    /// </summary>
    [Fact]
    public void AFileThatReachesANameThroughAnother_IsMovedToARunOfItsOwnPath()
    {
        var plan = Of([], ("common.py", ["helpers"]), ("tests/a/helpers.py", []), ("tests/a/test_x.py", ["common"]), ("tests/b/helpers.py", []), ("tests/b/test_x.py", ["common"]), ("tests/c/test_y.py", ["common"]));
        Assert.Equal([": common.py tests/a/helpers.py tests/a/test_x.py tests/b/helpers.py tests/b/test_x.py tests/c/test_y.py"], Said(plan));

        Assert.Equal([1, 2], plan.Move(0, file => file == "common.py" || file.EndsWith("helpers.py", StringComparison.Ordinal) ? [] : ["common.py"]));
        Assert.Equal([": common.py tests/a/helpers.py tests/b/helpers.py tests/c/test_y.py", "tests/a: tests/a/test_x.py", "tests/b: tests/b/test_x.py"], Said(plan));

        // Its own path gives every name now, so a file moved is moved no more: each is asked of twice at most.
        Assert.Empty(plan.Move(1, _ => ["common.py"]));
    }

    /// <summary>A run with another folder's module on its path for some of its files gives it to no file that reaches the name through a third.</summary>
    [Fact]
    public void AFileInTheRunOfAnotherFolder_IsMovedWhereItReachesThatFoldersName()
    {
        var plan = Of([], ("common.py", ["helpers"]), ("tests/a/helpers.py", []), ("tests/a/test_x.py", ["common", "helpers"]), ("tests/b/helpers.py", []), ("tests/b/test_x.py", ["common"]), ("tests/b/test_y.py", []));
        Assert.Equal([": common.py tests/a/helpers.py tests/b/helpers.py tests/b/test_x.py tests/b/test_y.py", "tests/a: tests/a/test_x.py"], Said(plan));

        Assert.Equal([2], plan.Move(0, file => file.EndsWith("test_x.py", StringComparison.Ordinal) ? ["common.py"] : []));
        Assert.Equal([": common.py tests/a/helpers.py tests/b/helpers.py tests/b/test_y.py", "tests/a: tests/a/test_x.py", "tests/b: tests/b/test_x.py"], Said(plan));
        Assert.Empty(plan.Move(1, file => file == "tests/a/test_x.py" ? ["common.py"] : []));
    }

    /// <summary>A module and the stub beside it are two files of one name: the module is read in a run of such modules alone, by its own name, so what it imports beside it is found; one run holds them all.</summary>
    [Fact]
    public void AModuleBesideItsStub_IsReadInARunOfSuchAlone()
    {
        var plan = Of([], ("pkg/__init__.py", []), ("pkg/util.py", ["pkg"]), ("pkg/util.pyi", []), ("pkg/more.py", ["pkg"]), ("pkg/more.pyi", []), ("use.py", ["pkg"]));

        Assert.Equal([(false, ["pkg/__init__.py", "pkg/util.pyi", "pkg/more.pyi", "use.py"]), (true, ["pkg/util.py", "pkg/more.py"])], plan.Runs.Select(run => (run.Beside, run.Files.ToArray())));
        Assert.Equal([new("pkg/util.py", "pkg.util", false), new("pkg/more.py", "pkg.more", false)], PythonModules.Of(plan.Runs[1]));
    }

    /// <summary>A file is named by its path from the nearest folder of the run's path; one whose name another has, or that can have none, is read from a copy.</summary>
    [Fact]
    public void AFilesName_IsItsPathFromTheNearestFolder_AndACopysWhereItIsTaken()
        => Assert.Equal(
            [
                new("src/shop/__init__.py", "shop", false), new("src/shop/cart.py", "shop.cart", false), new("a/conftest.py", "conftest", false), new("b/conftest.py", $"{PythonModules.Copy}1", true),
                new("my-tests/test_x.py", $"{PythonModules.Copy}2", true), new("tests/run-me.py", $"{PythonModules.Copy}3", true), new("tests/test_x.py", "tests.test_x", false),
                new("src/shop/st.pyi", "shop.st", false), new("src/shop/st.py", $"{PythonModules.Copy}4", true), new("__init__.py", $"{PythonModules.Copy}5", true),
            ],
            PythonModules.Of(new(["a", "b", "src"], ["src/shop/__init__.py", "src/shop/cart.py", "a/conftest.py", "b/conftest.py", "my-tests/test_x.py", "tests/run-me.py", "tests/test_x.py", "src/shop/st.pyi", "src/shop/st.py", "__init__.py"])));

    /// <summary>
    /// A name that is a mere folder in each place is of every folder on the path that holds it, a file's own among them, so each file of it is found where it stands; the first folder that holds a module or a package of the name
    /// takes it whole, and only then is it none of what is installed.
    /// </summary>
    [Fact]
    public void ANamespace_IsOfEveryFolderThatHoldsIt()
    {
        var plan = Of(
            ["one", "two"],
            ("one/acme/cart.py", []), ("two/acme/bill.py", []), ("tests/acme/help.py", []), ("tests/test_x.py", ["acme.cart", "acme.bill", "acme.help", "shop"]), ("one/shop/data.py", []), ("two/shop/__init__.py", []));

        Assert.Equal([("two", false), ("one", false), ("tests", false), ("", false), ("two", true)], new[] { "acme/bill.py", "acme/cart.py", "acme/help.py", "acme/gone.py", "shop/data.py" }.Select(From));

        (string, bool) From(string target) => plan.TakenFromEach("tests/test_x.py", target) is var (folders, whole) ? (string.Join(' ', folders), whole) : default;
    }

    /// <summary>Where a namespace's modules stand is told in a step a file, a folder and an import, however many folders hold it, named by the configuration or not.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANamespaceOfManyFolders_IsToldInStepsLinearInThem(bool configured)
        => LinearWork.HoldsAtAnyWidth(size =>
        {
            var modules = Enumerable.Range(0, size).ToList();
            var files = modules.Select(at => new PythonRunFile($"p{at}/acme/m{at}.py", [])).Append(new("tests/test_x.py", [.. modules.Select(at => $"acme.m{at}")])).ToList();
            return () =>
            {
                var plan = new PythonRuns(files, configured ? [.. modules.Select(at => $"p{at}")] : []);
                Assert.All(modules, at => Assert.Equal([$"p{at}"], plan.TakenFromEach("tests/test_x.py", $"acme/m{at}.py").Folders));
            };
        });

    /// <summary>A file of one name that many folders hold is found in a step for each that imports it, in the folder its own path has: none goes through the others for it.</summary>
    [Fact]
    public void AFileOfOneNameInManyFolders_IsFoundInStepsLinearInWhoImportsIt()
        => LinearWork.HoldsAtAnyWidth(size =>
        {
            var folders = Enumerable.Range(0, size).ToList();
            var files = folders.SelectMany(at => (PythonRunFile[])[new($"p{at}/conftest.py", []), new($"p{at}/tests/helpers.py", []), new($"p{at}/tests/test_x.py", ["tests.helpers"])]).ToList();
            var plan = new PythonRuns(files, []);
            _ = plan.TakenFromEach("p0/tests/test_x.py", "tests/helpers.py");
            return () => Assert.All(folders, at => Assert.Contains($"p{at}", plan.TakenFromEach($"p{at}/tests/test_x.py", "tests/helpers.py").Folders));
        });

    /// <summary>The plan's work, and that of the names of its files, is linear in the files, their folders and their imports, whatever they share a name.</summary>
    [Fact]
    public void ThePlansWork_IsLinearInTheFiles()
        => LinearWork.HoldsAtAnySize(
            folders =>
            {
                var files = Enumerable.Range(0, folders).SelectMany(at => new[] { ($"tests/t{at}/conftest.py", (string[])["shop"]), ($"tests/t{at}/test_x.py", ["shop", "helpers"]) });
                (string, string[])[] all = [("src/shop/__init__.py", []), ("tests/conftest.py", []), ("tests/helpers.py", []), .. files];
                var given = all.Select(file => new PythonRunFile(file.Item1, file.Item2)).ToList();

                return () => _ = PythonModules.Of(Assert.Single(new PythonRuns(given, []).Runs));
            },
            "the plan of a project's runs");

    private static PythonRuns Of(IReadOnlyList<string> configured, params (string Path, string[] Imports)[] files)
        => new([.. files.Select(file => new PythonRunFile(file.Path, file.Imports))], configured);

    private static IEnumerable<string> Said(PythonRuns plan) => plan.Runs.Select(run => $"{string.Join(',', run.Folders)}: {string.Join(' ', run.Files)}".TrimStart(' '));
}
