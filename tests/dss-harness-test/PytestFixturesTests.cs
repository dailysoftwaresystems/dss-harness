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

    /// <summary>Words of a run used wrongly that may be of what it alone was asked are of another once two ended with them, and that one is below each conftest.py both were below that no run that answered was.</summary>
    [Fact]
    public void WhatTwoRunsEndedWith_EndsEachBelowTheSameConftests()
    {
        const string Words = "pytest ended with 4: ERROR: set DB_URL";
        var endings = Over("", "in", "a", "b");
        endings.Ended(["in/x/test_x.py", "a/test_y.py"], Words, null, usage: true);
        Assert.Null(endings.Of(["in/y/test_x.py"]));
        endings.Ended(["in/y/test_x.py"], Words, null, usage: true);

        // What is said is the root's or in's: below both, a run ends; below one alone it is asked, and its answer leaves in's.
        Assert.Equal(Words, endings.Of(["in/z/test_x.py", "b/test_x.py"]));
        Assert.Null(endings.Of(["b/test_x.py"]));
        endings.Answered(["b/test_x.py"]);
        Assert.Equal(Words, endings.Of(["in/z/test_x.py"]));

        // Of a configuration with one at the root alone it is every run's, until one answers.
        var all = Over("");
        all.Ended(["a/test_x.py"], Words, null, usage: true);
        all.Ended(["b/test_x.py"], Words, null, usage: true);
        Assert.Equal(Words, all.Of(["c/test_x.py"]));
        all.Answered(["d/test_x.py"]);
        Assert.Null(all.Of(["c/test_x.py"]));

        // Two that may each have said them by its own tell nothing of a third; a run below neither does, with either.
        var copies = Over("", "a", "b");
        copies.Ended(["a/test_x.py"], Words, null, usage: true);
        copies.Ended(["b/test_x.py"], Words, null, usage: true);
        Assert.Null(copies.Of(["c/test_x.py"]));
        copies.Ended(["c/test_x.py"], Words, null, usage: true);
        Assert.Equal(Words, copies.Of(["d/test_x.py"]));

        // What is learnt of one folder stays, whoever says the same after.
        var one = Over("", "a", "b");
        one.Ended(["a/test_x.py"], Words, null, usage: true);
        one.Ended(["a/in/test_x.py"], Words, null, usage: true);
        one.Ended(["b/test_x.py"], Words, null, usage: true);
        Assert.Equal(Words, one.Of(["a/on/test_x.py"]));
        Assert.Null(one.Of(["c/test_x.py"]));

        // One that ended otherwise says nothing of another, however many did.
        var crashed = Over("");
        crashed.Ended(["a/test_x.py"], Words, null, usage: false);
        crashed.Ended(["b/test_x.py"], Words, null, usage: false);
        Assert.Null(crashed.Of(["c/test_x.py"]));

        static PytestEndings Over(params string[] conftests) => new(folder => conftests.Contains(folder));
    }

    /// <summary>What a run costs to be looked at, and to end, is of its own files alone, however many ended before it, each folder's with words of its own.</summary>
    [Fact]
    public void WhatARunCosts_IsTheSameHoweverManyEndedBefore()
    {
        Assert.Equal(StepsOf(200) - StepsOf(100), StepsOf(300) - StepsOf(200));

        static long StepsOf(int folders)
        {
            var endings = new PytestEndings(folder => folder.Length > 0);
            return Core.Work.Counted(() =>
            {
                for (var folder = 1000; folder < 1000 + folders; folder++)
                {
                    var why = $"pytest ended with 4: ERROR: set {folder}";
                    Assert.Null(endings.Of([$"{folder}/test_x.py"]));
                    endings.Ended([$"{folder}/test_x.py"], why, null, usage: true);
                    Assert.Null(endings.Of([$"{folder}/test_y.py"]));
                    endings.Ended([$"{folder}/test_y.py"], why, null, usage: true);
                    Assert.Equal(why, endings.Of([$"{folder}/test_z.py"]));
                    endings.Ended([$"{folder}/test_z.py"], why + " alone", null, usage: true);
                }
            });
        }
    }

    /// <summary>A run is started in its configuration's folder, or in the last with a bracket in its name; no folder leaves out the bracket of a file's own name.</summary>
    [Theory]
    [InlineData("", "tests/test_x.py", "")]
    [InlineData("svc", "svc/tests/test_x.py", "svc")]
    [InlineData("", "app/[id]/in/test_x.py", "app/[id]")]
    [InlineData("", "app/[id]/[slug]/test_x.py", "app/[id]/[slug]")]
    [InlineData("app/[id]", "app/[id]/in/test_x.py", "app/[id]")]
    [InlineData("", "app/test_[x].py", null)]
    public void ARun_IsStartedWhereNoBracketIsInWhatItIsGiven(string home, string path, string? folder) => Assert.Equal(folder, PytestFixtures.StartsIn(home, path));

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
        Assert.False(answer.Uncollected["tests/deep"].IsOfOneName);

        // One of a module another file of tests has, whose words come before any error's.
        var alike = PytestFixtures.Read(Said.Replace("ERROR collecting tests/deep ____", "ERROR collecting tests/deep ____\nimport file mismatch:\nimported module 'test_x' has this __file__ attribute:\n  /shop/a/test_x.py", StringComparison.Ordinal), out _)!.Uncollected["tests/deep"];
        Assert.Equal(("import file mismatch", true), (alike.Why, alike.IsOfOneName));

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
