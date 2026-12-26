using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Which folder of a tree configures mypy or pyright, by the files each looks for and in its order (<see cref="PythonCheckers"/>).</summary>
public sealed class PythonCheckersTests
{
    /// <summary>A tree that configures neither is one project, its root's, which configures none.</summary>
    [Fact]
    public void ATreeThatConfiguresNoChecker_IsOneProjectOfItsRoot()
        => Assert.Equal([new PythonProject("", null, null)], PythonCheckers.Projects(Files(("pyproject.toml", "[project]\nname = 'shop'\n"), ("setup.cfg", "[metadata]\nname = shop\n"))));

    /// <summary>mypy takes the first of its files in its order: its own two whatever they hold, a shared one by its table or section alone.</summary>
    [Fact]
    public void MypysConfiguration_IsTheFirstOfItsFilesThatIsMypys()
    {
        const string Table = "[tool.mypy]\nstrict = true\n";
        const string Section = "[mypy]\nstrict = True\n";

        Assert.Equal("mypy.ini", Mypy(("mypy.ini", ""), (".mypy.ini", ""), ("pyproject.toml", Table), ("setup.cfg", Section)));
        Assert.Equal(".mypy.ini", Mypy((".mypy.ini", ""), ("pyproject.toml", Table), ("setup.cfg", Section)));
        Assert.Equal("pyproject.toml", Mypy(("pyproject.toml", Table), ("setup.cfg", Section)));
        Assert.Equal("setup.cfg", Mypy(("pyproject.toml", "[tool.mypyc]\na = 'b'\n"), ("setup.cfg", Section)));
        Assert.Null(Mypy(("setup.cfg", "[mypy-shop.*]\nstrict = True\n")));

        // The overrides of a pyproject.toml stand under its table, so they alone make it mypy's.
        Assert.Equal("pyproject.toml", Mypy(("pyproject.toml", "[[tool.mypy.overrides]]\nmodule = 'shop'\n")));

        static string? Mypy(params (string, string)[] files) => Assert.Single(PythonCheckers.Projects(Files(files))).Mypy;
    }

    /// <summary>pyright takes its own file, else a pyproject.toml by its table alone.</summary>
    [Fact]
    public void PyrightsConfiguration_IsItsOwnFileElseTheTableOfAPyproject()
    {
        const string Table = "[tool.pyright]\ninclude = ['src']\n";

        Assert.Equal("pyrightconfig.json", Pyright(("pyrightconfig.json", "{}"), ("pyproject.toml", Table)));
        Assert.Equal("pyproject.toml", Pyright(("pyproject.toml", Table)));
        Assert.Null(Pyright(("pyproject.toml", "[tool.mypy]\nstrict = true\n")));

        static string? Pyright(params (string, string)[] files) => Assert.Single(PythonCheckers.Projects(Files(files))).Pyright;
    }

    /// <summary>A file is of the nearest folder at or above it that configures a checker, and of the root where none does.</summary>
    [Fact]
    public void AFile_IsOfTheNearestFolderThatConfiguresAChecker()
    {
        var projects = PythonCheckers.Projects(Files(("api/mypy.ini", ""), ("api/admin/pyrightconfig.json", "{}"), ("web/pyproject.toml", "[project]\nname = 'web'\n")));

        Assert.Equal([new PythonProject("", null, null), new PythonProject("api", "api/mypy.ini", null), new PythonProject("api/admin", null, "api/admin/pyrightconfig.json")], projects);

        var byFolder = projects.ToDictionary(project => project.Folder, StringComparer.Ordinal);
        Assert.Equal(
            ["", "", "api", "api", "api/admin"],
            new[] { "setup.py", "web/app.py", "api/app.py", "api/adminx/app.py", "api/admin/sub/app.py" }.Select(path => PythonCheckers.ProjectOf(byFolder, path).Folder));
    }

    /// <summary>Only the names of the files the two look for may configure one, in any folder.</summary>
    [Fact]
    public void OnlyTheFilesTheCheckersLookFor_MayConfigureOne()
        => Assert.Equal(
            ["mypy.ini", "a/.mypy.ini", "a/b/pyproject.toml", "setup.cfg", "pyrightconfig.json"],
            new[] { "mypy.ini", "a/.mypy.ini", "a/b/pyproject.toml", "setup.cfg", "pyrightconfig.json", "tox.ini", "mypy.ini/a.py", "Mypy.ini" }.Where(PythonCheckers.MayConfigure));

    private static Dictionary<string, string> Files(params (string Path, string Text)[] files) => files.ToDictionary(file => file.Path, file => file.Text, StringComparer.Ordinal);
}
