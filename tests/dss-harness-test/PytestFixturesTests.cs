using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>What is read of the fixtures pytest says each test runs with (<see cref="PytestFixtures"/>).</summary>
public sealed class PytestFixturesTests
{
    /// <summary>Each test with each fixture it is given and the line its code begins on; pytest's own left out, and what a fixture's documentation says no fixture.</summary>
    [Fact]
    public void EachTest_IsReadWithTheFixturesPytestGivesIt()
    {
        var answer = PytestFixtures.Read(
            """
            ============================= test session starts =============================
            platform win32 -- Python 3.14.3, pytest-9.0.2, pluggy-1.7.0 -- C:\Python\python.exe
            rootdir: C:\shop
            collected 3 items

            --------------------------- fixtures used by test_a ---------------------------
            ------------------------- (tests\sub\test_sub.py:10) --------------------------
            _always -- tests\sub\conftest.py:10
                no docstring available
            own -- tests\sub\test_sub.py:6
                Makes one.
                <blank>
                cart -- tests\sub\nowhere.py:3
            tmp_path -- ...\_pytest\tmpdir.py:258
                Return a temporary directory.
            cart -- ..\shared\conftest.py:5
                no docstring available

            ------------------------- fixtures used by test_b[1] --------------------------
            --------------------------- (tests/test_cart.py:7) ----------------------------

            ============================ no tests ran in 0.02s =============================
            """.Replace("<blank>", string.Empty, StringComparison.Ordinal).Replace('\\', Path.DirectorySeparatorChar),
            out var unread)!;
        var uses = answer.Uses;

        Assert.Null(unread);
        Assert.Equal(("C:\\shop", 0), (answer.Root!.Replace('/', '\\'), answer.Uncollected.Count));
        Assert.Equal([new("tests/sub/test_sub.py", 9), new("tests/test_cart.py", 6)], uses.Select(use => use.Test));
        Assert.Equal([("_always", new("tests/sub/conftest.py", 9)), ("own", new("tests/sub/test_sub.py", 5)), ("cart", new PytestPlace("../shared/conftest.py", 4))], uses[0].Fixtures);
        Assert.Empty(uses[1].Fixtures);
    }

    /// <summary>An answer with a place in a way not known is none, whole, with what is not known: never the part before it.</summary>
    [Theory]
    [InlineData("(tests/a.py:4)\ncart -- tests/conftest.py:4\ncart from tests/conftest.py", "where a fixture is, in 'cart from tests/conftest.py'")]
    [InlineData("(tests/a.py:4)\ncart -- tests/conftest.py", "where a fixture is, in 'cart -- tests/conftest.py'")]
    [InlineData("tests/a.py:4", "where a test is, after 'fixtures used by test_a'")]
    [InlineData("(tests/a.py)", "where a test is, after 'fixtures used by test_a'")]
    public void AnAnswerWrittenOtherwise_IsNoneWithWhy(string after, string why)
    {
        Assert.Null(PytestFixtures.Read($"--- fixtures used by test_a ---\n{after}\n", out var unread));
        Assert.Equal(why, unread);
    }

    /// <summary>Each file it could not collect is told with its own error, and the tests of the others beside it; an output that counts more of them than it names, or none it collected, is no answer.</summary>
    [Fact]
    public void AFileItCouldNotCollect_IsToldWithWhy()
    {
        const string Said = """
            rootdir: /shop, configfile: pytest.ini
            collected 1 item / 2 errors

            ---- fixtures used by test_a ----
            ---- (tests/test_a.py:4) ----
            card -- tests/conftest.py:4

            ==== ERRORS ====
            ____ ERROR collecting tests/test_gone.py ____
            tests/test_gone.py:1: in <module>
                import gone
            <frozen importlib._bootstrap>:1387: in _gcd_import
                ???
            src/shop/odd name.py:12: in <module>
                import gone
            E     File "/shop/src/shop/broken.py", line 3
            E   ModuleNotFoundError: No module named 'gone'
            ____ ERROR collecting tests/deep ____
            ==== short test summary info ====
            ERROR tests/test_gone.py
            """;

        var answer = PytestFixtures.Read(Said, out var unread)!;
        Assert.Null(unread);
        Assert.Equal("/shop", answer.Root);
        Assert.Equal([("card", new PytestPlace("tests/conftest.py", 3))], Assert.Single(answer.Uses).Fixtures);
        Assert.Equal([("tests/deep", "it says not why"), ("tests/test_gone.py", "ModuleNotFoundError: No module named 'gone'")], answer.Uncollected.Select(file => (file.Key, file.Value.Why)).Order());
        Assert.Equal(["/shop/src/shop/broken.py", "<frozen importlib._bootstrap>", "src/shop/odd name.py", "tests/test_gone.py"], answer.Uncollected["tests/test_gone.py"].Through);
        Assert.Empty(answer.Uncollected["tests/deep"].Through);

        Assert.Equal(0, answer.LeftOut);
        Assert.Equal(3, PytestFixtures.Read(Said.Replace("2 errors", "2 errors / 3 deselected / 1 selected", StringComparison.Ordinal), out _)!.LeftOut);
        Assert.Equal(1, PytestFixtures.Read("collected 2 items / 1 deselected / 1 selected\n", out _)!.LeftOut);

        Assert.Null(PytestFixtures.Read(Said.Replace("2 errors", "3 errors", StringComparison.Ordinal), out unread));
        Assert.Equal("which files it could not collect", unread);
        Assert.Null(PytestFixtures.Read("usage: pytest", out unread));
        Assert.Equal("how many tests it collected", unread);
    }

    /// <summary>A run that did not collect is no answer, said with its first words and its last; one with nothing collected is one.</summary>
    [Fact]
    public void ARunThatEndedOtherwise_IsNoAnswer()
    {
        Assert.Equal([null, null], new[] { 0, 5 }.Select(exit => PytestFixtures.Failure(exit, "collected 0 items", "a warning")));
        Assert.Equal("pytest ended with 4: ImportError while loading conftest '/shop/conftest.py'. No module named 'gone'", PytestFixtures.Failure(4, string.Empty, "ImportError while loading conftest '/shop/conftest.py'.\nconftest.py:1: in <module>\nE   No module named 'gone'\n"));
        Assert.Equal("pytest ended with 1: it broke", PytestFixtures.Failure(1, "it broke\n", string.Empty));
        Assert.Equal("pytest ended with 2 and said nothing", PytestFixtures.Failure(2, string.Empty, string.Empty));
        Assert.True(PytestFixtures.ReadsNoArguments(4, "ERROR: file or directory not found: @/graph/tests\n", "@/graph/tests"));
        Assert.False(PytestFixtures.ReadsNoArguments(4, "ERROR: file or directory not found: tests/test_a.py\n", "@/graph/tests"));
    }
}
