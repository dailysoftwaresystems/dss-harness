using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>How mypy is asked, and what its end is read as (<see cref="MypyCommand"/>).</summary>
public sealed class MypyCommandTests
{
    /// <summary>
    /// mypy is given the project's configuration, a cache of the graph's own and what to check, each one word and no file's an option,
    /// and an empty file in the place of each it cannot parse; a project with none is asked with none, never the user's own.
    /// </summary>
    [Fact]
    public void Mypy_IsAskedWithTheProjectsConfigurationAndTheGraphsOwnCache()
    {
        Assert.Equal<IEnumerable<string>>(
            [
                "--config-file=/shop/mypy.ini", "--cache-dir=/graph/cache", "--export-ref-info", "--check-untyped-defs", "--explicit-package-bases", "--namespace-packages", "--output=json", "--no-error-summary", "--platform=linux",
                "--no-sqlite-cache", "--no-fixed-format-cache", "--no-native-parser", "--shadow-file", "a b.py", "/graph/empty.py", "src/shop.py", "./-x.py", "./@y.py",
            ],
            MypyCommand.Arguments("/shop/mypy.ini", "/graph/cache", null, "linux", ["src/shop.py", "-x.py", "@y.py"], MypyCommand.Forms, ["a b.py"], "/graph/empty.py"));

        Assert.Equal<IEnumerable<string>>(
            ["--config-file=", "--cache-dir=/graph/cache", "--export-ref-info", "--check-untyped-defs", "--explicit-package-bases", "--namespace-packages", "--output=json", "--no-error-summary"],
            MypyCommand.Arguments(null, "/graph/cache", null, null, [], [], [], "/graph/empty.py"));
    }

    /// <summary>An option a version of mypy lacks is told from its own answer; no other end says one.</summary>
    [Fact]
    public void AnOptionMypyLacks_IsToldFromItsOwnAnswer()
    {
        const string Usage = "usage: mypy [-h] [-v] [-V] [more options; see below]\n            [-m MODULE] [-p PACKAGE] [-c PROGRAM_TEXT] [files ...]\nmypy: error: unrecognized arguments: ";

        Assert.Equal(["--no-native-parser", "--export-ref-info"], MypyCommand.Untaken(2, $"{Usage}--no-native-parser --export-ref-info\r\n"));
        Assert.Null(MypyCommand.Untaken(1, $"{Usage}--no-native-parser\n"));
        Assert.Null(MypyCommand.Untaken(2, "mypy: error: Cannot find config file 'x'\n"));
    }

    /// <summary>A run that checked every file answered, errors or none: they are the project's own, and none of the binding's.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ARunThatCheckedEveryFile_Answered(int exit) => Assert.IsType<MypyOutcome.Checked>(MypyCommand.Read(exit, Error("a.py", 3, "misc", "Incompatible types"), ""));

    /// <summary>A run stopped at a file that does not parse, or whose name another has, names it; the note before it is no error.</summary>
    [Fact]
    public void ARunStoppedAtAFile_NamesIt()
    {
        Assert.Equal(
            new MypyOutcome.Unparsed(new("pkg/second.py", 1, "Expected an expression")),
            MypyCommand.Read(2, $$"""{"file": "x.py", "line": 1, "message": "a note", "code": "misc", "severity": "note"}""" + "\n" + Error(OperatingSystem.IsWindows() ? @"pkg\\second.py" : "pkg/second.py", 1, "syntax", "Expected an expression"), ""));
        Assert.Equal(
            new MypyOutcome.Named(new("d2/conftest.py", 0, "Duplicate module named 'conftest' (also at 'd1/conftest.py')")),
            MypyCommand.Read(2, Error("d2/conftest.py", -1, "misc", "Duplicate module named 'conftest' (also at 'd1/conftest.py')"), ""));
    }

    /// <summary>Any other end is a failure, in mypy's own words where it has some: a stop at something else, a crash, an end of its own.</summary>
    [Fact]
    public void AnyOtherEnd_IsAFailureInMypysWords()
    {
        Assert.Equal(new MypyOutcome.Failed("mypy stopped at 'mypy.ini': Can't find plugin 'nope.py'"), MypyCommand.Read(2, Error("mypy.ini", 2, "misc", "Can't find plugin 'nope.py'"), ""));
        Assert.Equal(new MypyOutcome.Failed("mypy failed: KeyError: 'x'"), MypyCommand.Read(1, "", "Traceback (most recent call last):\n  File \"mypy\"\nKeyError: 'x'\n"));
        Assert.Equal(new MypyOutcome.Failed("mypy ended with 2: mypy: error: Cannot find config file 'x'"), MypyCommand.Read(2, "no JSON\n", "usage: mypy\nmypy: error: Cannot find config file 'x'\n"));
        Assert.Equal(new MypyOutcome.Failed("mypy ended with -9 and said nothing"), MypyCommand.Read(-9, "", ""));
    }

    private static string Error(string file, int line, string code, string message)
        => $$"""{"file": "{{file}}", "line": {{line}}, "column": 0, "message": "{{message}}", "hint": null, "code": "{{code}}", "severity": "error"}""" + "\n";
}
