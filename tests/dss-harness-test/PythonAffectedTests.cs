using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What Python's implementation says for a change to be followed to the tests it affects: the paths its code makes, what a
/// runner lists each test by, what runs with what holds it or is found by no name, what a string names, and where a fixture
/// is given from.
/// </summary>
public sealed class PythonAffectedTests
{
    /// <summary>
    /// A path is what the code joins - by <c>/</c>, <c>+</c> and strings side by side, by <c>os.path</c>'s calls and
    /// <c>pathlib</c>'s classes and members, from the file itself and its separators - each function told by what the file's
    /// imports bind, and each string of it is part of it and no name of its own.
    /// </summary>
    [Fact]
    public void APath_IsWhatTheCodeJoins_AndItsStringsAreNoNamesOfTheirOwn()
    {
        var extract = Read("src/pkg/loader.py", """
            import os
            import os.path as osp
            from os.path import dirname as up, join
            from pathlib import Path, PurePosixPath as Pure


            def joined():
                a = os.path.join("data", "a.json")
                b = osp.join(os.path.dirname(os.path.abspath(__file__)), "b.json")
                c = join(up(up(__file__)), "c", "c.json")
                d = Path(__file__).parent / "d" / "d.json"
                e = Path(__file__).resolve().parents[1] / "e.json"
                f = Pure("f").joinpath("in", "f.json")
                g = os.path.dirname(__file__) + os.sep + "g" + os.sep + "g.json"
                h = "h/" "h.json"
                i = (Path(__file__).parent / os.pardir / "i.json").read_text()
                j = open(str(Path("j", "j.json")))
                return os.fspath(Path(__file__).parent.absolute().joinpath("k.json"))
            """);

        Assert.Equal(
            [
                Path("data/a.json", 8), Path("b.json", 9, beside: true), Path("../c/c.json", 10, beside: true), Path("d/d.json", 11, beside: true),
                Path("../e.json", 12, beside: true), Path("f/in/f.json", 13), Path("g/g.json", 14, beside: true), Path("h/h.json", 15),
                Path("../i.json", 16, beside: true), Path("j/j.json", 17), Path("k.json", 18, beside: true),
            ],
            extract.Paths);
        Assert.Equal(
            [
                "data", "a.json", "b.json", "c", "c.json", "d", "d.json", "e.json", "f", "in", "f.json", "g", "g.json", "h/", "h.json", "i.json", "j", "j.json", "k.json",
            ],
            Joined(extract).Where(literal => literal.Joined).Select(literal => literal.Value));
        Assert.All(Joined(extract), literal => Assert.True(literal.Joined, literal.Value));

        static ExtractPath Path(string names, int line, bool beside = false) => new(names, line) { Node = "python:src.pkg.loader.joined", Beside = beside };
    }

    /// <summary>
    /// A value the reader does not see is any directory before the first name, any names between two, and the rest of a name
    /// or every file after the last - in an f-string's field as between two strings, one awaited and one divided in place
    /// alike - and a separator a field names is one; a path none of whose names is seen is none, and neither is what a member
    /// the reader does not know makes of one.
    /// </summary>
    [Fact]
    public void AValueNotSeen_BeforeBetweenAndAfterAPathsNames_IsAnyOfThem()
    {
        var extract = Read("src/loader.py", """
            import os
            from pathlib import Path
            ROOT = Path.cwd()
            async def computed(name, root):
                a = f"{root}/schemas/a.json"
                b = os.getcwd() + "/b/b.json"
                c = "data/" + name + "/c.json"
                d = Path(__file__).parent / "d" / f"{name}.json"
                e = os.path.join("logs", name)
                f = Path(__file__).with_name("f.json")
                g = ROOT / "g" / "g.json"
                h = f"{os.sep}h{os.sep}h.json"
                i = Path(__file__).parent / f"{name}_test.py"
                j = "s/" + await name()
                root /= "r.json"
                return f"{name}-{root}"
            """);

        Assert.Equal(
            [
                Path("schemas/a.json", 5, open: true), Path("b/b.json", 6, open: true), Path("data", 7, within: "**/c.json"), Path("d", 8, beside: true, within: "**/*.json"),
                Path("logs", 9, within: "**"), Path("g/g.json", 11, open: true), Path("h/h.json", 12), Path(".", 13, beside: true, within: "**/*_test.py"),
                Path("s", 14, within: "**"), Path("r.json", 15, open: true),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("/schemas/a.json", true), ("/b/b.json", true), ("data/", true), ("/c.json", true), ("d", true), (".json", true), ("logs", true), ("f.json", false),
                ("g", true), ("g.json", true), ("h", true), ("h.json", true), ("_test.py", true), ("s/", true), ("r.json", true), ("-", false),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, bool beside = false, string? within = null, bool open = false) => new(names, line) { Node = "python:src.loader.computed", Beside = beside, Within = within, Open = open };
    }

    /// <summary>
    /// A directory the code lists - by <c>os</c>'s calls and a path's own - is everything in it, and a pattern it looks for -
    /// by <c>glob</c>'s calls, whatever name the file gives them, or a path's - is what it matches, at any depth where the
    /// call looks so.
    /// </summary>
    [Fact]
    public void ADirectoryListed_AndAPatternLookedFor_AreWhatTheyHoldAndMatch()
    {
        var extract = Read("tests/cases.py", """
            import glob
            import glob as finder
            import os
            from glob import iglob as look
            from pathlib import Path
            def listed(root):
                a = os.listdir(os.path.join(os.path.dirname(__file__), "cases"))
                b = os.scandir("b")
                c = list(os.walk("c/c"))
                d = Path("fixtures").iterdir()
                e = sorted((Path(__file__).parent / "sql").glob("*.sql"))
                f = Path("img").rglob("*.[jp]pg")
                g = glob.glob("g/*.json")
                h = look(f"{root}/pages/**/*.yaml", recursive=True)
                i = finder.glob(os.path.join("i", root, "*.md"))
                k = os.listdir(os.path.dirname(__file__))
                m = sorted(Path(__file__).parent.iterdir())
                n = Path(__file__).stem
                return [path for path in Path("j").walk()]
            """);

        Assert.Equal(
            [
                Path("cases", 7, "**", beside: true), Path("b", 8, "**"), Path("c/c", 9, "**"), Path("fixtures", 10, "**"), Path("sql", 11, "*.sql", beside: true),
                Path("img", 12, "**/*.*pg"), Path("g", 13, "*.json"), Path("pages", 14, "**/*.yaml", open: true), Path("i", 15, "**/*.md"),
                Path(".", 16, "**", beside: true), Path(".", 17, "**", beside: true), Path("j", 19, "**"),
            ],
            extract.Paths);
        Assert.Equal(
            ["cases", "b", "c/c", "fixtures", "sql", "*.sql", "img", "*.[jp]pg", "g/*.json", "/pages/**/*.yaml", "i", "*.md", "j"],
            Joined(extract).Where(literal => literal.Joined).Select(literal => literal.Value));

        static ExtractPath Path(string names, int line, string within, bool beside = false, bool open = false) => new(names, line) { Node = "python:tests.cases.listed", Beside = beside, Within = within, Open = open };
    }

    /// <summary>
    /// A string <c>%</c> or <c>str.format</c> fills, right after it, is a path by what it says besides, each value put in it
    /// one not seen - a conversion's key, flags and width its own, a field's format with the fields it holds, a doubled
    /// percent sign or brace one of itself - and a string written the same that nothing fills is none.
    /// </summary>
    [Fact]
    public void AStringThatIsFilled_IsAPathByWhatItSaysBesides()
    {
        var extract = Read("src/names.py", """
            def named(kind, size, table):
                a = "a/%s.json" % kind
                b = "b/%(kind)-10s/%03.1f%%.txt" % table
                c = "c/{}/c.json".format(kind)
                d = "{root}/d/{{d}}.json".format_map(table)
                e = "e/{kind!r:>{size}}.json".format(kind=kind, size=size)
                f = "%s: %s" % (kind, size)
                g = "g/%s.json"
                h = "h/{}.json".strip()
                i = "i/%(kind)s.json" % table
                return "%d" % size
            """);

        Assert.Equal(
            [
                Path("a", 2, "**/*.json"), Path("b", 3, "**/*%.txt"), Path("c", 4, "**/c.json"), Path("d/{d}.json", 5, null, open: true), Path("e", 6, "**/*.json"),
                Path("i", 10, "**/*.json"),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("a/%s.json", true), ("b/%(kind)-10s/%03.1f%%.txt", true), ("c/{}/c.json", true), ("{root}/d/{{d}}.json", true), ("e/{kind!r:>{size}}.json", true),
                ("%s: %s", false), ("g/%s.json", false), ("h/{}.json", false), ("i/%(kind)s.json", true), ("%d", false),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, string? within, bool open = false) => new(names, line) { Node = "python:src.names.named", Within = within, Open = open };
    }

    /// <summary>
    /// The path of the <c>request</c> pytest gives a test file's test or fixture is the file itself, in a function of theirs
    /// too - never of a parameter of that name nothing gives, nor of one its body gives another value, nor in a
    /// <c>conftest.py</c>, whose fixtures serve other files' tests: there a path from it begins at any directory.
    /// </summary>
    [Fact]
    public void TheRequestsPath_IsTheTestsOwnFile_WherePytestGivesIt()
    {
        var extract = Read("tests/test_data.py", """
            import pytest
            def test_reads(request):
                return (request.path.parent / "a.json").read_text()
            def test_nested(request):
                def inner():
                    return request.fspath.dirname + "/b.json"
                def other(request):
                    return request.path.parent / "c.json"
                return inner()
            def test_rebound(request):
                request = made()
                return request.path.parent / "d.json"
            @pytest.fixture
            def data(request):
                return request.path.parent / "e" / "e.json"
            def helper(request):
                return request.path.parent / "f.json"
            """);

        Assert.Equal(
            [
                Path("test_reads", "a.json", 3, beside: true), Path("test_nested.inner", "b.json", 6, beside: true), Path("test_nested.other", "c.json", 8, open: true),
                Path("test_rebound", "d.json", 12, open: true), Path("data", "e/e.json", 15, beside: true), Path("helper", "f.json", 17, open: true),
            ],
            extract.Paths);

        var shared = Read("tests/conftest.py", """
            import pytest
            @pytest.fixture
            def shared(request):
                return request.path.parent / "g.json"
            """);

        Assert.Equal([new ExtractPath("g.json", 4) { Node = "python:tests.conftest.shared", Open = true }], shared.Paths);

        static ExtractPath Path(string node, string names, int line, bool beside = false, bool open = false) => new(names, line) { Node = $"python:tests.test_data.{node}", Beside = beside, Open = open };
    }

    /// <summary>
    /// What joins no path makes none, and leaves each string its own: a string's own <c>join</c>, a function named as one
    /// that does of another package or of a parameter, a class the file itself declares, an address, a string alone, a
    /// method no path has, two strings on two lines - where a <c>Path</c> another module passes on, and a function the file
    /// names otherwise, do.
    /// </summary>
    [Fact]
    public void WhatMakesNoPath_LeavesEachStringItsOwn()
    {
        var extract = Read("src/pkg/other.py", """
            import os as system
            import shutil
            from .places import Path
            from sqlalchemy import join
            from os.path import join as put
            class PurePath:
                pass
            def made(values, os):
                a = ", ".join(values)
                b = join("users", "orders")
                c = PurePath("c", "c.json")
                d = os.path.join("d", "d.json")
                e = shutil.move("e", "e.json")
                f = "https://" + values[0] + "/f.json"
                g = open("g/g.json")
                h = values.split("h", 2)
                k = "l/"
                "l.json"
                return Path("i", "i.json"), system.path.join("j", "j.json"), put("k", "k.json")
            """);

        Assert.Equal([Path("i/i.json"), Path("j/j.json"), Path("k/k.json")], extract.Paths);
        Assert.Equal(
            [
                (", ", false), ("users", false), ("orders", false), ("c", false), ("c.json", false), ("d", false), ("d.json", false), ("e", false), ("e.json", false),
                ("https://", false), ("/f.json", false), ("g/g.json", false), ("h", false), ("l/", false), ("l.json", false),
                ("i", true), ("i.json", true), ("j", true), ("j.json", true), ("k", true), ("k.json", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names) => new(names, 19) { Node = "python:src.pkg.other.made" };
    }

    /// <summary>
    /// A fixture of a plugin that reads a folder beside the test's file by the file's name is a path to that folder, of each
    /// test of a test file that needs it, and never of another function, nor of a <c>conftest.py</c>'s fixture, whose name is
    /// no test's.
    /// </summary>
    [Fact]
    public void AFixtureThatReadsAFolderByTheFilesName_IsAPathToIt()
    {
        var extract = Read("tests/test_report.py", """
            def test_data(datadir, lazy_shared_datadir):
                pass
            def test_kept(file_regression):
                pass
            def test_shown(snapshot):
                pass
            def helper(datadir):
                pass
            """);

        Assert.Equal(
            [
                Path("test_data", "test_report", 1), Path("test_data", "data", 1), Path("test_kept", "test_report", 3),
                Path("test_shown", "__snapshots__/test_report.ambr", 5), Path("test_shown", "__snapshots__/test_report", 5),
                Path("test_shown", "snapshots/test_report", 5), Path("test_shown", "snapshots/snap_test_report.py", 5),
            ],
            extract.Paths);
        Assert.Null(Read("tests/conftest.py", "import pytest\n@pytest.fixture\ndef report(datadir):\n    return datadir\n").Paths);

        static ExtractPath Path(string node, string names, int line) => new(names, line) { Node = $"python:tests.test_report.{node}", Beside = true };
    }

    /// <summary>
    /// A test is listed by its own name: a function's and a method's of a class pytest alone runs by pytest, and a method's
    /// of any other class - a <c>TestCase</c> subclass, one that may be one, one that is none and a test class may be built
    /// on - by unittest too, each method for the test classes that run it alone. A fixture, a function inside another and
    /// what is not named as a test are listed by nothing, nor is a function of a file no runner collects.
    /// </summary>
    [Fact]
    public void ATest_IsListedByItsName_ForTheFrameworksThatMayRunIt()
    {
        var extract = Read("tests/test_cart.py", """
            import pytest
            import unittest
            from shop.testing import CartCase

            def test_adds():
                def test_inner():
                    pass

            async def test_waits():
                pass

            def helper():
                pass

            @pytest.fixture
            def test_data():
                return 1

            class TestCart:
                def test_total(self):
                    pass

                def check(self):
                    pass

            class TestBuilt(CartCase):
                def test_built(self):
                    pass

            class CartTest(unittest.TestCase):
                def testKept(self):
                    pass

            class Built(CartCase):
                def test_by_type(self):
                    pass

            class Mixin:
                def test_shared(self):
                    pass

                @pytest.fixture
                def test_given(self):
                    return 1
            """);

        Assert.Equal(
            [
                ("python:tests.test_cart.test_adds", "test_adds", "pytest", false), ("python:tests.test_cart.test_waits", "test_waits", "pytest", false),
                ("python:tests.test_cart.TestCart.test_total", "test_total", "pytest", true),
                ("python:tests.test_cart.TestBuilt.test_built", "test_built", "pytest unittest", true),
                ("python:tests.test_cart.CartTest.testKept", "testKept", "pytest unittest", true),
                ("python:tests.test_cart.Built.test_by_type", "test_by_type", "pytest unittest", true),
                ("python:tests.test_cart.Mixin.test_shared", "test_shared", "pytest unittest", true),
            ],
            Listed(extract));
        Assert.DoesNotContain(extract.Nodes, node => node.Listed is { Cases: true } or { Groups: not null } or { Title: not null } or { Tags: not null });
        Assert.Equal(
            ["test_adds", "test_waits", "test_total", "test_built", "testKept"],
            extract.Nodes.Where(node => node is { Kind: CodeNodeKinds.Member, Test: true }).Select(node => node.Name));

        var helpers = Read("src/shop/testing.py", """
            import unittest

            class CartCase(unittest.TestCase):
                def test_kept(self):
                    pass

            class Mixin:
                def test_shared(self):
                    pass

            def test_none():
                pass
            """);

        Assert.Equal(
            [
                ("python:src.shop.testing.CartCase.test_kept", "test_kept", "pytest unittest", true),
                ("python:src.shop.testing.Mixin.test_shared", "test_shared", "pytest unittest", true),
            ],
            Listed(helpers));
    }

    /// <summary>
    /// A test of a class a function or a method makes - declared in it, or in a class that is - is run by whatever name the
    /// caller binds the class to, as many times as it makes it: listed by its own name in a group code makes, which every
    /// runner's strategy takes for no unit it can name. One of a class the module declares is listed by its name alone.
    /// </summary>
    [Fact]
    public void ATestOfAClassAFunctionMakes_IsListedInAGroupCodeMakes()
    {
        var extract = Read("tests/test_made.py", """
            import unittest

            def make_case(base):
                class TestMade(base):
                    def test_runs(self):
                        pass

                    class TestInner:
                        def test_inner(self):
                            pass
                return TestMade

            class TestPlain:
                def test_plain(self):
                    pass

                def make(self):
                    class TestMethodMade:
                        def test_deep(self):
                            pass
                    return TestMethodMade

            TestA = make_case(unittest.TestCase)
            """);

        Assert.Equal(
            [
                ("python:tests.test_made.TestPlain.make.TestMethodMade.test_deep", "test_deep", "?"), ("python:tests.test_made.TestPlain.test_plain", "test_plain", null),
                ("python:tests.test_made.make_case.TestMade.TestInner.test_inner", "test_inner", "?"), ("python:tests.test_made.make_case.TestMade.test_runs", "test_runs", "?"),
            ],
            extract.Nodes.Where(node => node.Listed is not null)
                .Select(node => (node.Id.Whole(), node.Listed!.Name, node.Listed.Groups is { } groups ? string.Join(" > ", groups.Select(group => group ?? "?")) : null))
                .OrderBy(test => test.Item1, StringComparer.Ordinal));
    }

    /// <summary>
    /// A test* name a pytest file's top or a test class binds to a value rather than declares is a test pytest collects -
    /// listed as a function or a method of its name is - that runs what the value is, its code the value's: a call of make
    /// there is the test's. One bound to a value that says nothing of what it runs - an element, an operator's result - is
    /// marked, as is a name of an earlier target list and one given a part of a
    /// value not taken apart, whose code another name holds; any other name is no test.
    /// </summary>
    [Fact]
    public void ATestBoundToAValue_IsATestOfWhatTheValueIs()
    {
        var extract = Read("tests/test_bound.py", """
            def make(n):
                def check():
                    assert n
                return check

            test_one = make(1)
            test_other = CASES[0]
            helper = make(2)
            test_a = test_b = make(3)
            test_c, test_d = make(4)

            class TestBound:
                test_two = staticmethod(make(2))
            """);

        Assert.Equal(
            [
                ("python:tests.test_bound.TestBound.test_two", "test_two", true), ("python:tests.test_bound.test_a", "test_a", false), ("python:tests.test_bound.test_b", "test_b", false),
                ("python:tests.test_bound.test_c", "test_c", false), ("python:tests.test_bound.test_d", "test_d", false), ("python:tests.test_bound.test_one", "test_one", false),
                ("python:tests.test_bound.test_other", "test_other", false),
            ],
            extract.Nodes.Where(node => node.Listed is not null).Select(node => (node.Id.Whole(), node.Listed!.Name, node.Listed.ByType)).OrderBy(test => test.Item1, StringComparer.Ordinal));
        Assert.Contains(extract.References, reference => reference.From.Whole() == "python:tests.test_bound.test_one" && reference is { Kind: CodeEdgeKinds.Calls, Name: "make" });
        Assert.Contains(extract.References, reference => reference.From.Whole() == "python:tests.test_bound.test_b" && reference is { Kind: CodeEdgeKinds.Calls, Name: "make" });

        // A name of an earlier target list, and one given a part of a value not taken apart, run what the reader does not tell.
        Assert.Equal([(7, PythonReading.BoundTest), (9, PythonReading.BoundTest), (10, PythonReading.BoundTest)], extract.Dynamic.Where(mark => mark.Kind == PythonReading.BoundTest).Select(mark => (mark.Line, mark.Kind)));
    }

    /// <summary>
    /// A runner makes cases of a test by a parameter set of its own, of its class - in a decorator or its <c>pytestmark</c> -
    /// or of its module; by a decorator of parameterized, ddt or absl; by the <c>params=</c> of a fixture it needs, through
    /// any number of others; and of every test of the file where a fixture used for each, or named by a mark, has some, or
    /// the file says <c>pytest_generate_tests</c>. Nothing else makes any: a fixture that says none, one no test needs, and
    /// one used for every test that says it is not.
    /// </summary>
    [Fact]
    public void ATestsCases_AreItsParameterSets_ItsLibrarysDecorators_AndItsFixturesParameters()
    {
        Assert.Equal(
            [
                ("test_set", true), ("test_parameterized", true), ("test_fixture", true), ("test_through", true), ("test_none", false),
                ("test_data", true), ("test_product", true), ("test_expanded", true), ("test_plain", false), ("test_first", true), ("test_second", true),
            ],
            Cases("""
                import ddt
                import pytest
                from absl.testing import parameterized as absl
                from parameterized import parameterized

                @pytest.fixture(params=[1, 2])
                def each(request):
                    return request.param

                @pytest.fixture
                def between(each):
                    return each

                @pytest.fixture
                def through(between):
                    return between

                @pytest.fixture(params=None)
                def one():
                    return 1

                @pytest.fixture(autouse=False, params=[1])
                def never():
                    return 1

                @pytest.mark.parametrize("value", [1, 2])
                def test_set(value):
                    pass

                @parameterized([1, 2])
                def test_parameterized(value):
                    pass

                def test_fixture(each):
                    pass

                def test_through(through):
                    pass

                def test_none(one, tmp_path):
                    pass

                @ddt.ddt
                class TestData:
                    @ddt.data(1, 2)
                    def test_data(self, value):
                        pass

                    @absl.product([1], [2])
                    def test_product(self, a, b):
                        pass

                    @parameterized.expand([1])
                    def test_expanded(self, value):
                        pass

                    def test_plain(self):
                        pass

                @pytest.mark.parametrize("a", [1])
                class TestEach:
                    def test_first(self, a):
                        pass

                class TestMarked:
                    pytestmark = [pytest.mark.slow, pytest.mark.parametrize("a", [1])]

                    def test_second(self, a):
                        pass
                """));
        Assert.Equal([("test_one", true)], Cases("import pytest\npytestmark = pytest.mark.parametrize(\"a\", [1])\ndef test_one(a):\n    pass\n"));
        Assert.Equal([("test_one", true)], Cases("import pytest\n@pytest.fixture(autouse=True, params=[1])\ndef every():\n    pass\ndef test_one():\n    pass\n"));
        Assert.Equal([("test_one", true)], Cases("import pytest\n@pytest.fixture(params=[1])\ndef each():\n    pass\n@pytest.mark.usefixtures(\"each\")\ndef test_one():\n    pass\n"));
        Assert.Equal([("test_one", true)], Cases("def pytest_generate_tests(metafunc):\n    pass\ndef test_one(made):\n    pass\n"));

        // Each of two thousand fixtures needs the one before it, and the first has parameters.
        var chained = string.Concat(Enumerable.Range(1, 2_000).Select(at => $"@pytest.fixture\ndef f{at}(f{at - 1}):\n    pass\n"));
        Assert.Equal([("test_last", true), ("test_other", false)], Cases($"import pytest\n{chained}@pytest.fixture(params=[1])\ndef f0():\n    pass\ndef test_last(f2000):\n    pass\ndef test_other(f2001):\n    pass\n"));

        static List<(string? Name, bool Cases)> Cases(string text)
            => [.. Read("tests/test_cases.py", text).Nodes.Where(node => node.Listed is not null).Select(node => (node.Listed!.Name, node.Listed.Cases))];
    }

    /// <summary>
    /// No runner runs a test class's own tests where it cannot be made - an <c>abc</c> class one of whose own methods is
    /// abstract - nor pytest those of one it alone runs that says <c>__test__ = False</c> or makes itself; what unittest may
    /// run, it runs. A class of a test file that says <c>__test__ = True</c> is a test class whatever its name, as pytest
    /// collects it, and one of any other file is none.
    /// </summary>
    [Fact]
    public void ATestClassWhoseOwnTestsNoRunnerRuns_SaysSo()
    {
        const string on = """
            class Checks:
                __test__ = True

                def test_on(self):
                    pass
            """;
        var extract = Read("tests/test_none.py", $"""
            import abc
            import unittest
            from abc import ABC, abstractmethod
            from shop.testing import CartCase

            class TestAbstract(ABC):
                @abstractmethod
                def made(self):
                    pass

            class TestMeta(unittest.TestCase, metaclass=abc.ABCMeta):
                @property
                @abc.abstractmethod
                def made(self):
                    pass

            class TestFilled(ABC):
                def test_filled(self):
                    pass

            class TestLoose:
                @abstractmethod
                def made(self):
                    pass

            class TestOff:
                __test__ = False

            class TestMade:
                def __init__(self):
                    pass

            class TestNew:
                def __new__(cls):
                    pass

            class TestPlain:
                def setup_method(self):
                    pass

            class CartTest(unittest.TestCase):
                __test__ = False

                def __init__(self, name):
                    pass

            class TestBuilt(CartCase):
                def __init__(self):
                    pass

            class Shared(CartCase, ABC):
                @abstractmethod
                def made(self):
                    pass

            class Helper(metaclass=abc.ABCMeta):
                @abstractmethod
                def made(self):
                    pass

            {on}
            """);

        Assert.Equal(["TestAbstract", "TestMeta", "TestOff", "TestMade", "TestNew", "Shared"], extract.Nodes.Where(node => node.RunsNone).Select(node => node.Name));
        Assert.Equal([("python:tests.test_none.Checks.test_on", "test_on", "pytest", true)], Listed(extract).Where(test => test.Name == "test_on"));
        Assert.True(Node(extract, "python:tests.test_none.Checks").Test);
        Assert.True(Node(extract, "python:tests.test_none.Checks.test_on").Test);

        var other = Read("src/checks.py", on);

        Assert.False(Node(other, "python:src.checks.Checks").Test);
        Assert.False(Node(other, "python:src.checks.Checks.test_on").Test);
    }

    /// <summary>
    /// What runs with what holds it, and never by its name, says so: a special method, a module's own among them, what
    /// unittest and pytest run around a class's or a module's tests, a hook of pytest's by its name or its mark, a fixture
    /// used for every test, the names pytest reads, and each name a class's body gives a value or a type. A set-up of one is
    /// none of the other, and neither is a name inside a function, an attribute a method assigns, a module's other names, a
    /// fixture whatever its name, or pytest's old <c>setup</c> outside a test file.
    /// </summary>
    [Fact]
    public void WhatRunsWithItsHolder_SaysSo_WhereItsHolderRunsIt()
    {
        var extract = Read("tests/test_holder.py", """
            import pytest
            pytest_plugins = []
            pytestmark = pytest.mark.slow
            size = 1
            def setup_module():
                pass
            def setUpModule():
                pass
            def setUp():
                pass
            def setup():
                pass
            def pytest_configure(config):
                pass
            @pytest.hookimpl(tryfirst=True)
            def configure(config):
                pass
            def __getattr__(name):
                pass
            def helper():
                def __enter__():
                    pass
            @pytest.fixture(autouse=True)
            def every():
                pass
            @pytest.fixture(autouse=SCOPED)
            def some():
                pass
            @pytest.fixture(autouse=False)
            def pytest_named():
                pass
            class TestCart:
                __test__ = True
                limit: int
                price = 2
                def __init__(self):
                    self.count = 0
                def setup_method(self):
                    pass
                def setUpClass(cls):
                    pass
                def setUpModule(self):
                    pass
                def teardown(self):
                    pass
                def __len(self):
                    pass
                def test_total(self):
                    pass
            """);

        Assert.Equal(
            [
                "pytest_plugins", "pytestmark", "setup_module", "setUpModule", "setup", "pytest_configure", "configure", "__getattr__", "every", "some",
                "__test__", "limit", "price", "__init__", "setup_method", "setUpClass", "teardown",
            ],
            extract.Nodes.Where(node => node.WithHolder).OrderBy(node => node.Start).Select(node => node.Name));
        Assert.Equal(
            ["setup_module"],
            Read("src/extension.py", "def setup(app):\n    pass\ndef setup_module():\n    pass\n").Nodes.Where(node => node.WithHolder).Select(node => node.Name));
    }

    /// <summary>
    /// What finds or makes declarations as the code runs is marked so, with the kind of the limit it shows: an attribute, a
    /// module or a declaration a computed name names, a module loaded from a file, those found in a package or named by
    /// installed ones, code a string holds, what <c>globals</c>, <c>getmembers</c> and <c>__subclasses__</c> find and a class
    /// made as the code runs. What only sets, takes away or asks for an attribute finds none, and nothing of those names
    /// that is another value's, the file's own or a parameter is one of them.
    /// </summary>
    [Fact]
    public void WhatFindsOrMakesDeclarationsAsItRuns_IsMarkedSo()
    {
        var extract = Read("src/find.py", """
            import importlib
            import importlib.util as util
            import inspect
            import pkgutil
            import runpy
            import sys
            import types
            from importlib import import_module as load
            from importlib.metadata import entry_points
            from operator import attrgetter, methodcaller
            def finds(name, model, Base):
                getattr(model, name)
                setattr(model, name, 1)
                delattr(model, name)
                hasattr(model, name)
                attrgetter("tag", name)
                methodcaller(name)
                importlib.import_module(name)
                importlib.import_module(".near")
                load(name)
                __import__(name)
                util.spec_from_file_location(name, name)
                runpy.run_module(name)
                runpy.run_path(name)
                sys.modules[name]
                pkgutil.resolve_name(name)
                pkgutil.iter_modules()
                entry_points()
                eval(name)
                exec(name)
                globals()
                inspect.getmembers(model)
                types.new_class(name)
                type(name, (Base,), {})
                Base.__subclasses__()
                model.getattr(name).eval(name)
                return type(model), vars(model)
            """);

        Assert.Equal(
            [
                (12, PythonReading.ComputedAttribute), (13, PythonReading.ComputedAttribute), (14, PythonReading.ComputedAttribute),
                (15, PythonReading.ComputedAttribute), (16, PythonReading.ComputedAttribute), (17, PythonReading.ComputedAttribute),
                .. Enumerable.Range(18, 11).Select(line => (line, PythonReading.DynamicImport)),
                (29, PythonReading.ComputedCode), (30, PythonReading.ComputedCode),
                .. Enumerable.Range(31, 5).Select(line => (line, PythonReading.FoundDeclarations)),
            ],
            Marks(extract));
        Assert.Equal(
            [(8, PythonReading.FunctionValue)],
            Marks(Read("src/own.py", """
                from .own import eval, import_module
                def globals():
                    pass
                def finds(exec, name):
                    eval(name)
                    import_module(name)
                    globals()
                    exec(name)
                """)));
        Assert.Equal([(1, PythonReading.DynamicImport)], Marks(Read("conftest.py", "pytest_plugins = [\"shop.plugin\", name()]\n")));

        static List<(int Line, string Kind)> Marks(FileExtract extract) => [.. extract.Dynamic.Select(mark => (mark.Line, mark.Kind))];
    }

    /// <summary>
    /// What a string names where the code is given it is what the code would name itself, and no mark: a module an import of
    /// the file, made once - beside the file where the call is given its package, with a program's <c>__main__</c> - what a
    /// name is resolved to a use of it, and an attribute of a value whose type the file does not say what it may name of each
    /// member of its name, a doubt, but for one the language keeps to itself and the file's own module.
    /// </summary>
    [Fact]
    public void WhatAStringNames_IsAnImportOrAUse_AndNoMark()
    {
        const string load = """
            import importlib
            import pkgutil
            import runpy
            import sys
            from operator import attrgetter


            def load(cart):
                importlib.import_module("shop.plugins")
                importlib.import_module("shop.plugins")
                importlib.import_module(".near", __package__)
                importlib.import_module(name=".near", package=__name__)
                __import__("shop.old")
                runpy.run_module("shop.tool")
                sys.modules[__name__], sys.modules["shop.late"]
                pkgutil.resolve_name("shop.cart:Cart.total")
                getattr(cart, "count"), hasattr(cart, "__class__")
                return attrgetter("owner.name", "lines")
            """;
        var extract = Read("shop/load.py", load);

        Assert.Empty(extract.Dynamic);
        Assert.Equal(
            ["import shop.plugins", "import .near", "import shop.old", "import shop.tool", "import shop.tool.__main__", "import shop.late", "\"shop/cart/Cart\""],
            extract.Imports.Select(import => import.Prefix).Where(prefix => prefix is not null && (prefix.Contains(' ') || prefix.Contains('"'))).Distinct());
        Assert.Equal([9], extract.Imports.Where(import => import.Prefix == "import shop.plugins").Select(import => import.Line).Distinct());
        Assert.Equal(
            [("count", 17), ("owner", 18), ("name", 18), ("lines", 18)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses && reference.Qualifier?.Kind == CodeQualifierKinds.Value).Select(reference => (reference.Name, reference.Line)));

        var linked = Link(
            ("shop/__init__.py", string.Empty),
            ("shop/load.py", load),
            ("shop/plugins.py", "SIZE = 1\n"),
            ("shop/near.py", "SIZE = 1\n"),
            ("shop/old.py", "SIZE = 1\n"),
            ("shop/late.py", "SIZE = 1\n"),
            ("shop/tool/__init__.py", string.Empty),
            ("shop/tool/__main__.py", "SIZE = 1\n"),
            ("shop/cart.py", "class Cart:\n    def total(self):\n        return 1\n\n    def count(self):\n        return 1\n"));

        Assert.Equal(
            [
                ("file:shop/__init__.py", 1), ("file:shop/plugins.py", 9), ("file:shop/near.py", 11), ("file:shop/old.py", 13), ("file:shop/tool/__init__.py", 14), ("file:shop/tool/__main__.py", 14),
                ("file:shop/late.py", 15), ("file:shop/cart.py", 16),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:shop/load.py")
                .OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal).Select(edge => (edge.To, edge.Line)));
        Assert.Equal(
            [
                new CodeEdge("python:shop.load.load", "python:shop.cart.Cart.total", CodeEdgeKinds.Uses, 16, CodeConfidences.Exact),
                new CodeEdge("python:shop.load.load", "python:shop.cart.Cart.count", CodeEdgeKinds.Uses, 17, CodeConfidences.Doubted),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses && edge.From == "python:shop.load.load").OrderBy(edge => edge.Line));
    }

    /// <summary>
    /// What a mock takes the place of by its dotted path - a module's function, a class's method, whoever names it -
    /// is a use of it through an import of its module made once, and what one takes the place of by an attribute's name
    /// of a module or a class an import binds a use of its member of that name, as its dotted path is; a path of one name
    /// names nothing.
    /// </summary>
    [Fact]
    public void WhatAMockTakesThePlaceOf_IsUsed()
    {
        const string test = """
            from unittest import mock
            from unittest.mock import patch
            import shop.cart


            @patch("shop.cart.total")
            @mock.patch("shop.cart.Cart.count")
            def test_patched(count, total):
                patch.object(shop.cart, "TAX", 2)


            def test_given(monkeypatch, mocker):
                monkeypatch.setattr("shop.cart.total", None)
                monkeypatch.setattr(shop.cart.Cart, "count", None)
                mocker.patch("shop.cart.TAX", 3)
                with patch("shop.cart.total"), patch("nowhere"):
                    pass
                with patch("top.run"):
                    pass
            """;
        var linked = Link(
            ("shop/__init__.py", string.Empty),
            ("shop/cart.py", "TAX = 1\n\n\ndef total():\n    return TAX\n\n\nclass Cart:\n    def count(self):\n        return 1\n"),
            ("top.py", "def run():\n    return 1\n"),
            ("tests/test_cart.py", test));

        Assert.Equal(
            [
                Use("test_patched", "shop.cart.total", 6), Use("test_patched", "shop.cart.Cart.count", 7), Use("test_patched", "shop.cart.TAX", 9),
                Use("test_given", "shop.cart.total", 13), Use("test_given", "shop.cart.Cart", 14), Use("test_given", "shop.cart.Cart.count", 14),
                Use("test_given", "shop.cart.TAX", 15), Use("test_given", "shop.cart.total", 16), Use("test_given", "top.run", 18),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses && edge.From.StartsWith("python:tests.", StringComparison.Ordinal))
                .OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal([6], Read("tests/test_cart.py", test).Imports.Where(import => import.Prefix == "\"shop/cart\"").Select(import => import.Line).Distinct());

        static CodeEdge Use(string from, string to, int line, string confidence = CodeConfidences.Exact)
            => new($"python:tests.test_cart.{from}", $"python:{to}", CodeEdgeKinds.Uses, line, confidence);
    }

    /// <summary>
    /// A fixture a string names is needed by what names it, as one a parameter names is: by a mark - a decorator's, a
    /// class's, whose own fixture is nearer than any, or a <c>pytestmark</c>'s - by the request, a method's class's fixture
    /// the nearest, and by a lazy fixture among a set's values. One named by what the code computes is marked.
    /// </summary>
    [Fact]
    public void AFixtureAStringNames_IsNeededByWhatNamesIt()
    {
        const string test = """
            import pytest
            from pytest_lazyfixtures import lf

            pytestmark = pytest.mark.usefixtures("db")


            @pytest.mark.usefixtures("cache", "user")
            def test_marked():
                pass


            def test_asked(request, name):
                request.getfixturevalue("cache")
                request.getfixturevalue(name)


            @pytest.mark.parametrize("value", [lf("user")])
            def test_lazy(value):
                pass


            @pytest.mark.usefixtures("user")
            class TestShop:
                @pytest.fixture
                def user(self):
                    return 4

                def test_own(self, user):
                    pass

                def test_in_class(self, request):
                    request.getfixturevalue("user")
            """;

        Assert.Equal(
            [
                ("pytestmark", "db", 4), ("test_marked", "cache", 7), ("test_marked", "user", 7), ("test_asked", "name", 12), ("test_asked", "request", 12), ("test_asked", "cache", 13), ("test_lazy", "user", 17), ("TestShop", "user", 22),
                ("TestShop.test_own", "user", 28), ("TestShop.test_in_class", "request", 31), ("TestShop.test_in_class", "user", 32),
            ],
            Read("tests/test_shop.py", test).References.Where(PythonFixtures.Asks).Select(reference => (reference.From.Whole()["python:tests.test_shop.".Length..], reference.Name, reference.Line)).OrderBy(needed => needed.Line).ThenBy(needed => needed.Name, StringComparer.Ordinal));
        Assert.Equal(
            [(14, PythonReading.FoundDeclarations)],
            Read("tests/test_shop.py", test).Dynamic.Select(mark => (mark.Line, mark.Kind)));
    }

    /// <summary>
    /// A fixture a <c>test*</c> method names where nothing says its class is a test class is asked for alone, so none is
    /// missed where there is none; a test class's method needs its own.
    /// </summary>
    [Fact]
    public void AFixtureAMethodOfNoTestClassNames_IsAskedForAlone()
    {
        var extract = Read("tests/test_mixin.py", """
            class Mixin:
                def test_shared(self, db):
                    pass

            class TestCart:
                def test_total(self, db):
                    pass
            """);

        Assert.Equal(
            [("python:tests.test_mixin.Mixin.test_shared", "db", true), ("python:tests.test_mixin.TestCart.test_total", "db", false)],
            extract.References.Where(reference => reference.Qualifier?.Kind == CodeQualifierKinds.Fixture).Select(reference => (reference.From.Whole(), reference.Name, reference.Probe)));
    }

    /// <summary>
    /// What is run before a file's own top is an import of it, on its first line, where the tree holds it: the
    /// <c>__init__.py</c> of its package, and of the one around a package - an empty one's too; and of a file a runner
    /// collects - a package's <c>__init__.py</c> only where python_files names it, as any module - and a
    /// <c>conftest.py</c>, each <c>conftest.py</c> of its directory and of those above it. Nothing of a stub, and nothing binds
    /// a name by it.
    /// </summary>
    [Fact]
    public void WhatIsRunBeforeAFilesTop_IsAnImportOfIt()
    {
        var linked = Link(
            ("conftest.py", Fixtures("first")),
            ("shop/__init__.py", "def total():\n    return 1\n"),
            ("shop/cart.py", "def count():\n    return total()\n"),
            ("shop/stub.pyi", "def load(): ...\n"),
            ("shop/deep/__init__.py", string.Empty),
            ("tests/conftest.py", Fixtures("second")),
            ("tests/api/test_api.py", "def test_api():\n    pass\n"),
            ("tests/api/tests.py", "SIZE = 1\n"),
            ("tests/api/helpers.py", "SIZE = 1\n"),
            ("other/conftest.py", Fixtures("third")));

        Assert.Equal(
            [
                Before("other/conftest.py", "conftest.py"), Before("shop/cart.py", "shop/__init__.py"), Before("shop/deep/__init__.py", "shop/__init__.py"),
                Before("tests/api/test_api.py", "conftest.py"), Before("tests/api/test_api.py", "tests/conftest.py"),
                Before("tests/api/tests.py", "conftest.py"), Before("tests/api/tests.py", "tests/conftest.py"), Before("tests/conftest.py", "conftest.py"),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Calls);

        static CodeEdge Before(string file, string runs) => new($"file:{file}", $"file:{runs}", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact);
    }

    /// <summary>
    /// A class another's body holds, which no code names, is used by that one: a model's <c>Meta</c>; one a function or the
    /// module holds is used by nothing but what names it.
    /// </summary>
    [Fact]
    public void AClassAnotherHolds_IsUsedByThatOne()
    {
        var linked = Link(("shop/models.py", "class Order:\n    class Meta:\n        ordering = 1\n\n\ndef made():\n    class Local:\n        pass\n"));

        Assert.Equal(
            [new CodeEdge("python:shop.models.Order", "python:shop.models.Order.Meta", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses));
    }

    /// <summary>
    /// What a module's top does outside its declarations is one node's code, held by nothing and looked up in the module:
    /// what it calls, each string and each path written there. Of a module whose top names nothing there is none, and its
    /// strings are the file's.
    /// </summary>
    [Fact]
    public void WhatAModulesTopDoes_IsOneNodesCode()
    {
        var extract = Read("pkg/app.py", """
            import os


            def total():
                return 1


            print(total())
            print("a.json", os.path.join("data", "b.json"))
            """);
        var top = Assert.Single(extract.Nodes, node => node.Top);

        Assert.Equal("python:pkg/app.py.(module)", top.Id.Whole());
        Assert.Equal(("(module)", CodeNodeKinds.Member, "module", 1, 9), (top.Name, top.Kind, top.SubKind, top.Start, top.End));
        Assert.Equal("pkg.app", top.Scope!.Whole());
        Assert.Null(top.Parent);
        Assert.Contains(("total", 8), extract.References.Where(reference => reference.From == top.Id && reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.Name, reference.Line)));
        Assert.DoesNotContain(extract.References, reference => reference.From == "python:pkg.app");
        Assert.Equal([new ExtractPath("data/b.json", 9) { Node = top.Id }], extract.Paths);
        Assert.Equal(
            [("a.json", top.Id.Whole(), false), ("data", top.Id.Whole(), true), ("b.json", top.Id.Whole(), true)],
            extract.Literals!.Select(literal => (literal.Value, Assert.Single(literal.Places).Node!.Whole(), literal.Places[0].Joined)));

        var silent = Read("pkg/data.py", "LIMIT = 1\nprint(\"x\")\n");

        Assert.DoesNotContain(silent.Nodes, node => node.Top);
        Assert.Null(Assert.Single(Assert.Single(silent.Literals!).Places).Node);
    }

    /// <summary>
    /// A change of a function is none of what its module's top does, though nothing but the module holds the function, and a
    /// change of a line of the top is the top's alone.
    /// </summary>
    [Fact]
    public void AFunctionsChange_IsNoneOfItsModulesTop()
    {
        const string before = "import os\n\n\ndef total():\n    return 1\n\n\nprint(total())";

        Assert.Equal(["python:pkg.app.total"], Changed(before.Replace("return 1", "return 2", StringComparison.Ordinal)));
        Assert.Equal(["python:pkg/app.py.(module)"], Changed(before.Replace("print(total())", "print(total(), 1)", StringComparison.Ordinal)));

        static IEnumerable<string> Changed(string after)
            => CodebaseGraphChanges.Compared("pkg/app.py", Read("pkg/app.py", before), before.Split('\n'), Read("pkg/app.py", after), after.Split('\n')).Select(node => node.Id);
    }

    /// <summary>
    /// Each member a <c>Protocol</c> declares is marked, by its name and its node, whichever way the class names the protocol - by an
    /// import of either module, under another name, generic - and none of what makes an object, of a class that only names one, or of a class of that name of the file's own.
    /// </summary>
    [Fact]
    public void EachMemberOfAProtocol_IsMarked()
    {
        var extract = Read("shop/pay.py", """
            import typing as t
            from typing import Generic, Protocol, TypeVar
            from typing_extensions import Protocol as Shape

            T = TypeVar("T")


            class Pays(Protocol):
                cost: int

                def __init__(self) -> None: ...

                def pay(self) -> int: ...


            class Holds(t.Protocol[T]):
                def get(self) -> T: ...


            class Closes(Shape):
                def close(self) -> None: ...


            class Card(Pays):
                def pay(self) -> int:
                    return 1
            """);

        Assert.Equal(
            [("cost", "python:shop.pay.Pays.cost"), ("pay", "python:shop.pay.Pays.pay"), ("get", "python:shop.pay.Holds.get"), ("close", "python:shop.pay.Closes.close")],
            extract.Dynamic.Where(mark => mark.Kind == CodeGraphLimit.MetByShape).Select(mark => (mark.Unbound!, mark.Node!.Whole())));
        Assert.Empty(Read("shop/own.py", "class Protocol:\n    pass\n\n\nclass Pays(Protocol):\n    def pay(self): ...\n").Dynamic);
    }

    /// <summary>
    /// A change of a member a <c>Protocol</c> has too says that protocol, where the class does not name it - a member of its own that is
    /// linked, the protocol's own and a function of no class say nothing -, and so does each answer of what reaches it.
    /// </summary>
    [Fact]
    public void AMemberAProtocolHasToo_IsSaidToBeReachableThroughIt()
    {
        var tree = Shapes();

        Assert.Equal(
            ["shop/card.py: 'shop.card.Card.pay' changed in it, and may be reached through 'shop.pay.Pays.pay' (1 more of that name), for a class stands in for a type that has its members without naming it, so a test that reaches the change through that alone is not chosen"],
            Said(tree, "shop/card.py", "python:shop.card.Card.pay"));
        Assert.Empty(Said(tree, "shop/card.py", "python:shop.card.Card.name"));

        Assert.Empty(Said(tree, "shop/card.py", "python:shop.card.pay"));
        Assert.Empty(Said(tree, "shop/pay.py", "python:shop.pay.Pays.pay"));

        var of = tree.Queries.NotBound.Of(new("python") { Names = ["pay"], Reached = ["python:shop.card.Card.pay"], MayRead = _ => true });
        Assert.Equal("'shop.card.Card.pay' may be reached through 'shop.pay.Pays.pay' (1 more of that name) in shop/pay.py: a class stands in for a type that has its members without naming it, and no compiler says which do", of[^1]);
        Assert.Contains("a type your reads do not reach", tree.Queries.NotBound.Of(new("python") { Reached = ["python:shop.card.Card.pay"], MayRead = _ => false })[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(tree.Queries.NotBound.Of(new("python") { Names = ["name"], Reached = ["python:shop.card.Card.name"], MayRead = _ => true }), line => line.Contains("may be reached", StringComparison.Ordinal));
    }

    /// <summary>A change of what such a member uses comes to it and ends there, which is said of the file that declares it. Red where the changed member alone is asked for.</summary>
    [Fact]
    public void AChangeThatComesToAMemberAProtocolHasToo_SaysItMayBeReachedThroughIt()
    {
        var tree = Shapes();

        Assert.Equal(
            ["shop/card.py: 'shop.card.Slip.pay' in it comes to what changed, and may be reached through 'shop.pay.Pays.pay' (1 more of that name), for a class stands in for a type that has its members without naming it, so a test that reaches the change through that alone is not chosen"],
            Said(tree, "shop/card.py", "python:shop.card.total"));
        Assert.Contains("'shop.card.Card.pay' changed in it, 'shop.card.Slip.pay' in it comes to what changed, and may", Assert.Single(tree.Affected(new GraphAffecting("shop/card.py") { Id = "python:shop.card.Card.pay" }, new GraphAffecting("shop/card.py") { Id = "python:shop.card.total" }).Doubts).Why, StringComparison.Ordinal);
    }

    /// <summary>A member of a language that shares no name with a Protocol's is said to be reachable through none. Red where the name alone is held to.</summary>
    [Fact]
    public void AMemberOfAnotherLanguage_IsReachableThroughNoProtocol()
    {
        var tree = Shapes();

        Assert.NotEmpty(tree.Queries.PartsOf("javascript:web/cache.js.Cache.pay"));
        Assert.Null(tree.Queries.Affecting.ShapesOf("javascript:web/cache.js.Cache.pay"));
        Assert.Empty(Said(tree, "web/cache.js", "javascript:web/cache.js.Cache.pay"));
    }

    /// <summary>
    /// A changed file whose member's name is written in a place nothing binds, and which a Protocol has too, says both: each is a way a
    /// test may reach it that is not told. Red where the second is taken for the first.
    /// </summary>
    [Fact]
    public void AMemberNamedInAPlaceNothingBinds_AndAProtocolsToo_IsSaidOfBoth()
    {
        var tree = Shapes().Rebound("shop/pay.py", extract => extract with { Dynamic = [.. extract.Dynamic, new ExtractDynamic(13, "mypy types it as any", MypyBinder.Untyped) { Unbound = "pay" }] });

        Assert.Collection(
            Said(tree, "shop/card.py", "python:shop.card.Card.pay"),
            said => Assert.StartsWith("shop/card.py: 'pay' changed in it, and 1 place(s) in 1 file(s) that nothing binds may mean it by that name", said, StringComparison.Ordinal),
            said => Assert.StartsWith("shop/card.py: 'shop.card.Card.pay' changed in it, and may be reached through 'shop.pay.Pays.pay'", said, StringComparison.Ordinal));
    }

    /// <summary>Two Protocols of a member's name, a class that meets them without naming either, one that does through what it calls, and a class of another language.</summary>
    private static AffectedTree Shapes()
        => AffectedTree.Of(
            ("shop/pay.py", """
                from typing import Protocol


                class Pays(Protocol):
                    def pay(self) -> int: ...


                class Gives(Protocol):
                    def pay(self) -> int: ...


                def run(p: Pays) -> int:
                    return p.pay()
                """),
            ("shop/card.py", """
                class Card:
                    def pay(self) -> int:
                        return 1

                    def name(self) -> str:
                        return "card"


                def pay() -> int:
                    return 2


                def total() -> int:
                    return 3


                class Slip:
                    def pay(self) -> int:
                        return total()
                """),
            ("web/cache.js", "export class Cache { pay() { return 1; } }\n"));

    private static IReadOnlyList<string> Said(AffectedTree tree, string path, string id)
        => [.. tree.Affected(path, id).Doubts.Where(doubt => doubt.Kind == GraphAffectedDoubts.UnboundName).Select(doubt => $"{doubt.Path}: {doubt.Why}")];

    /// <summary>The implementation's limits, each by its name, and the signs of each: every kind of mark the reading makes is one of a limit's.</summary>
    [Fact]
    public void EachMark_IsASignOfOneLimit()
    {
        var limits = new PythonExtractor().Help.DoesNotSee;

        Assert.Equal(
            [
                "computed-attributes", "dynamic-imports", "found-declarations", "named-by-strings", "unseen-roots", "monkey-patching",
                "plain-decorators", "bound-tests", "exec-eval", "untyped-values", "unchecked-projects", "unplaced-names", "computed-all", "unclosed", "unclosed-strings", "refused-escapes", "unreadable-heads",
                "module-getattr", "unnamed-fixtures", "protocols", "lambdas", "test-helpers", "test-order", "test-cases", "lowercase-annotations", "outside-attributes",
                "computed-paths", "other-patterns", "package-files", "plugin-files", "manifests",
            ],
            limits.Select(limit => limit.Name));
        Assert.Equal(
            [
                ("computed-attributes", PythonReading.ComputedAttribute), ("dynamic-imports", PythonReading.DynamicImport), ("found-declarations", PythonReading.FoundDeclarations),
                ("unseen-roots", CodeGraphLimit.OutsideImport), ("bound-tests", PythonReading.BoundTest), ("exec-eval", PythonReading.ComputedCode),
                ("untyped-values", MypyBinder.Untyped), ("untyped-values", PythonReading.FunctionValue), ("unchecked-projects", CodeGraphResolverMarks.Unbound), ("unplaced-names", CodeGraphResolverMarks.Unplaced), ("computed-all", PythonReading.ComputedExports),
                ("unclosed", PythonReading.Unclosed), ("unclosed-strings", PythonReading.UnclosedOnItsLine), ("refused-escapes", PythonReading.RefusedEscape), ("unreadable-heads", PythonReading.UnreadHead),
                ("unnamed-fixtures", PythonFixtures.Unbound), ("protocols", CodeGraphLimit.MetByShape),
            ],
            limits.SelectMany(limit => limit.Signs.Select(sign => (limit.Name, sign))));
    }

    private static FileExtract Read(string path, string text) => new PythonExtractor().Extract(new CodeFileInput(path, text));

    private static ExtractNode Node(FileExtract extract, string id) => Assert.Single(extract.Nodes, node => node.Id == id);

    /// <summary>Each place each literal of <paramref name="extract"/> is written, and whether it is part of a path there.</summary>
    private static List<(string Value, bool Joined)> Joined(FileExtract extract)
        => [.. (extract.Literals ?? []).SelectMany(literal => literal.Places.Select(place => (literal.Value, place.Joined)))];

    /// <summary>What a runner lists each test of <paramref name="extract"/> by: its name, the frameworks that may run it, and whether a test type alone does.</summary>
    private static List<(string Id, string? Name, string Frameworks, bool ByType)> Listed(FileExtract extract)
        => [.. extract.Nodes.Where(node => node.Listed is not null).Select(node => (node.Id.Whole(), node.Listed!.Name, string.Join(' ', node.Listed.Frameworks), node.Listed.ByType))];

    /// <summary>A module that declares a fixture of each of <paramref name="names"/>.</summary>
    private static string Fixtures(params string[] names)
        => "import pytest\n" + string.Concat(names.Select(name => $"\n\n@pytest.fixture\ndef {name}():\n    return 1\n"));

    /// <summary>The files linked together, each read by Python's implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "python", Read(file.Path, file.Text)))], TreeRoots.Any);
}
