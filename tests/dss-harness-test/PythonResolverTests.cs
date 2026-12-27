using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What Python's files are bound to, of what mypy answers (<see cref="PythonResolver"/>, <see cref="MypyBinder"/>).</summary>
public sealed class PythonResolverTests : IDisposable
{
    private const string Cart = "class Pays:\n    def pay(self): ...\n\nclass Card(Pays):\n    def pay(self): ...\n    def lonely(self): ...\n\ndef make(): ...\n";

    private readonly MypyDouble _mypy = new();

    public void Dispose() => _mypy.Dispose();

    /// <summary>
    /// A reference is linked to the declaration mypy says it reaches - through an import of another name, a member by the class of
    /// its order that declares it - and never to one of its name: a member of a value of no known type is none, said at its line, as is
    /// one the class does not declare; and what the repository does not hold is outside it.
    /// </summary>
    [Fact]
    public async Task AReference_IsLinkedToWhatMypySays_AndNeverByItsName()
    {
        using var tree = await TreeAsync(
            ("shop/__init__.py", string.Empty),
            ("shop/cart.py", Cart),
            ("alike.py", "class Other:\n    def lonely(self): ...\n"),
            ("use.py", "import os\nfrom shop.cart import make as build\n\ndef run(value):\n    build().lonely()\n    value.lonely()\n    build().nothing()\n    os.getcwd()\n"));
        Shop();
        _ = _mypy.Of("alike", "alike.py").Class("Other", ["builtins.object"], "lonely");
        _ = _mypy.Of("os", "/typeshed/os.pyi").Function("getcwd");
        _ = _mypy.Of("use", "use.py").Function("run").Import("build", "shop.cart.make", "shop.cart")
            .At(5, 4, "shop.cart.make").At(5, 4, "shop.cart.Card.lonely").At(6, 4, "*.lonely").At(7, 4, "shop.cart.make").At(7, 4, "shop.cart.Card.nothing").At(8, 4, "os.getcwd");

        await tree.SyncAsync();

        Assert.Equal(["python:use.run calls python:shop.cart.Card.lonely", "python:use.run calls python:shop.cart.make"], Leaving(tree, "python:use.run"));
        var use = await ExtractAsync(tree, "use.py");
        Assert.True(use.Bound);
        Assert.Equal(
            [
                (6, "lonely, bound to nothing: it is reached through a value whose type mypy does not know"),
                (7, "nothing, bound to nothing: mypy finds no declaration of shop.cart.Card.nothing"),
            ],
            use.Dynamic.Where(mark => mark.Kind == MypyBinder.Untyped).Select(mark => (mark.Line, mark.Why)));
        Assert.Equal(["outside:os:os.getcwd"], use.References.Single(reference => reference.Name == "getcwd").Targets!);
    }

    /// <summary>A call of a base's member goes on to each member that stands in its place in a class built on it, however the class's own order puts them.</summary>
    [Fact]
    public async Task ACallOfABasesMember_GoesOnToEachThatStandsInItsPlace()
    {
        using var tree = await TreeAsync(
            ("shop/__init__.py", string.Empty),
            ("shop/cart.py", Cart),
            ("use.py", "from shop.cart import Pays, Card\n\ndef run(pays: Pays):\n    pays.pay()\n\nclass Loud:\n    def pay(self): ...\n\nclass Both(Loud, Card): ...\n"));
        Shop();
        _ = _mypy.Of("use", "use.py").Function("run").Import("Pays", "shop.cart.Pays", "shop.cart").Import("Card", "shop.cart.Card")
            .Class("Loud", ["builtins.object"], "pay").Several("Both", ["use.Loud", "shop.cart.Card"], ["use.Loud", "shop.cart.Card", "shop.cart.Pays", "builtins.object"])
            .At(4, 4, "shop.cart.Pays.pay").At(9, 11, "use.Loud").At(9, 17, "shop.cart.Card");

        await tree.SyncAsync();

        Assert.Equal(["python:use.run calls python:shop.cart.Pays.pay", "python:use.run references python:shop.cart.Pays"], Leaving(tree, "python:use.run"));
        Assert.Contains("python:shop.cart.Pays.pay dispatches python:shop.cart.Card.pay", Leaving(tree, "python:shop.cart.Pays.pay"));
        Assert.Equal(["python:shop.cart.Card.pay dispatches python:use.Loud.pay"], Leaving(tree, "python:shop.cart.Card.pay").Where(edge => edge.Contains("dispatches", StringComparison.Ordinal)));
        Assert.Equal(["python:use.Both inherits python:use.Loud", "python:use.Both mixesIn python:shop.cart.Card"], Leaving(tree, "python:use.Both"));
    }

    /// <summary>A name an annotation holds is linked as mypy's records of names say, a string's too; one an import mypy could not follow gives, or a function's own import, is none, said.</summary>
    [Fact]
    public async Task ANameOfAnAnnotation_IsLinkedAsMypysRecordsOfNamesSay()
    {
        using var tree = await TreeAsync(
            ("shop/__init__.py", string.Empty),
            ("shop/cart.py", Cart),
            ("use.py", "from shop.cart import Card as Held\nfrom gone import Lost\n\ndef run(a: Held, b: \"Held | None\", c: Lost):\n    from shop.cart import Pays\n    d: Pays = a\n"));
        Shop();
        _ = _mypy.Of("use", "use.py").Function("run").Import("Held", "shop.cart.Card", "shop.cart").Import("Lost", null);

        await tree.SyncAsync();

        Assert.Equal(["python:use.run references python:shop.cart.Card"], Leaving(tree, "python:use.run"));
        Assert.Equal([(4, "Lost"), (6, "Pays")], (await ExtractAsync(tree, "use.py")).Dynamic.Where(mark => mark.Kind == MypyBinder.Untyped).Select(mark => (mark.Line, mark.Why.Split(',')[0])));
    }

    /// <summary>A name the file's own folder gives a module of the project's, which mypy read from its library, is bound to neither, said.</summary>
    [Fact]
    public async Task AModuleOfTheProjects_MypyTookFromItsLibrary_IsNotBound()
    {
        using var tree = await TreeAsync(("types.py", "def make(): ...\n"), ("use.py", "import types\n\ndef run():\n    types.make()\n    types.new_class()\n"));
        _ = _mypy.Of("types", "/typeshed/types.pyi").Function("new_class");
        _ = _mypy.Of("use", "use.py").Function("run").At(4, 4, "types.make").At(5, 4, "types.new_class");

        await tree.SyncAsync();

        Assert.Empty(Leaving(tree, "python:use.run"));
        Assert.Equal([4, 5], (await ExtractAsync(tree, "use.py")).Dynamic.Where(mark => mark.Kind == MypyBinder.Untyped).Select(mark => mark.Line));
    }

    /// <summary>
    /// After a change mypy is asked again and each file whose record moved is bound again, one the change does not name among them; a
    /// change of no Python file asks nothing, and one that changes nothing a module declares binds that file alone.
    /// </summary>
    [Fact]
    public async Task AfterAChange_EachFileWhoseRecordMoved_IsBoundAgain()
    {
        using var tree = await TreeAsync(("shop/__init__.py", string.Empty), ("shop/cart.py", Cart), ("use.py", "from shop.cart import make\n\ndef run():\n    make().lonely()\n"));
        Shop();
        MypyModule Use() => _mypy.Of("use", "use.py").Function("run").Import("make", "shop.cart.make", "shop.cart").At(4, 4, "shop.cart.make");
        _ = Use().At(4, 4, "shop.cart.Card.lonely");
        await tree.SyncAsync();
        var tag = tree.Manifest().Files["use.py"].Settings;
        Assert.Single(_mypy.Runs);

        tree.Write("notes.md", "# Notes\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        Assert.Single(_mypy.Runs);

        tree.Write("shop/cart.py", $"# Of the shop.\n{Cart}");
        await tree.SyncAsync();
        Assert.Equal((2, tag), (_mypy.Runs.Count, tree.Manifest().Files["use.py"].Settings));

        // make gives another class now: what the call after it reaches is another's.
        tree.Write("shop/cart.py", $"{Cart}\nclass Slip:\n    def lonely(self): ...\n");
        _ = Shop().Class("Slip", ["builtins.object"], "lonely");
        _ = Use().At(4, 4, "shop.cart.Slip.lonely");
        await tree.SyncAsync();

        Assert.NotEqual(tag, tree.Manifest().Files["use.py"].Settings);
        Assert.Equal(["python:use.run calls python:shop.cart.Slip.lonely", "python:use.run calls python:shop.cart.make"], Leaving(tree, "python:use.run"));
        Assert.Equal(["shop/__init__.py", "shop/cart.py", "use.py"], _mypy.Runs[^1][^3..].Order(StringComparer.Ordinal));
    }

    /// <summary>A project whose environment holds no mypy is bound to nothing, said with how to get it, and bound at the first sync after it is there; so is one a package was installed for since.</summary>
    [Fact]
    public async Task WithoutMypy_AProjectIsBoundToNothing_UntilItIsThere()
    {
        using var tree = await TreeAsync(("use.py", "def make(): ...\n\ndef run():\n    make()\n"));
        _ = _mypy.Of("use", "use.py").Function("make").Function("run").At(4, 4, "use.make");
        _mypy.Installed = false;

        await tree.SyncAsync();

        Assert.Empty(Leaving(tree, "python:use.run"));
        var lack = (await ExtractAsync(tree, "use.py")).Lack!;
        Assert.Equal("no type checker of Python is installed for it; ", lack.Why[.."no type checker of Python is installed for it; ".Length]);
        Assert.Contains("python -m pip install mypy", lack.Why, StringComparison.Ordinal);
        Assert.Contains("npm install pyright", lack.Why, StringComparison.Ordinal);
        Assert.Equal([lack], await _mypy.Resolver(tree).LackingAsync(tree.Tree, ["use.py", "notes.md"], TestContext.Current.CancellationToken));

        _mypy.Installed = true;
        await tree.SyncAsync();
        Assert.Equal(["python:use.run calls python:use.make"], Leaving(tree, "python:use.run"));
        Assert.Null((await ExtractAsync(tree, "use.py")).Lack);
        Assert.Single(_mypy.Runs);

        await tree.SyncAsync();
        Assert.Single(_mypy.Runs);

        _mypy.Install("types_requests-2.32.dist-info");
        await tree.SyncAsync();
        Assert.Equal(2, _mypy.Runs.Count);
    }

    /// <summary>A mypy that fails binds nothing of its project, said with its own words, and the graph is made all the same.</summary>
    [Fact]
    public async Task AMypyThatFails_IsSaid_AndTheGraphIsMade()
    {
        using var tree = await TreeAsync(("use.py", "def make(): ...\n\ndef run():\n    make()\n"));
        _mypy.Ends = new ProcessResult(2, string.Empty, "Error importing plugin 'shop.plugin'\n", TimeSpan.Zero, TimedOut: false);

        await tree.SyncAsync();

        Assert.Equal("mypy ended with 2: Error importing plugin 'shop.plugin'", (await ExtractAsync(tree, "use.py")).Lack!.Why);
        Assert.Empty(Leaving(tree, "python:use.run"));
    }

    /// <summary>
    /// A run of mypy from nothing is said with why, and there is none but where nothing is kept: a project that fails - a slip in its
    /// configuration - keeps its cache, by which the next run goes; one whose records are written otherwise, which mypy's own cache then is,
    /// begins anew, said by what was wrong. Red where any failure takes a sound cache out, or a run from nothing is said by nobody.
    /// </summary>
    [Fact]
    public async Task ARunFromNothing_IsSaid_AndAFailureThatIsNotOfTheCacheMakesNone()
    {
        using var tree = await TreeAsync(("mypy.ini", "[mypy]\n"), ("use.py", "def make(): ...\n\ndef run():\n    make()\n"));
        MypyModule Use() => _mypy.Of("use", "use.py").Function("make").Function("run");
        _ = Use().At(4, 4, "use.make");
        const string First = "mypy reads the Python of the root from nothing: it kept nothing of it yet";

        Assert.Equal([Said(First)], (await tree.SyncAsync()).Notes);
        Assert.Empty((await tree.SyncAsync()).Notes);

        _mypy.Ends = new ProcessResult(2, string.Empty, "mypy.ini: No [mypy] section in config file\n", TimeSpan.Zero, TimedOut: false);
        tree.Write("mypy.ini", "[mypi]\n");
        Assert.Empty((await tree.SyncAsync()).Notes);
        Assert.NotNull((await ExtractAsync(tree, "use.py")).Lack);

        _mypy.Ends = null;
        tree.Write("mypy.ini", "[mypy]\n");
        Assert.Empty((await tree.SyncAsync()).Notes);
        Assert.Equal(["python:use.run calls python:use.make"], Leaving(tree, "python:use.run"));

        _ = Use().At(0, 4, "use.make");
        tree.Write("use.py", "def make(): ...\n\ndef run():\n    make()\n\n");
        Assert.Empty((await tree.SyncAsync()).Notes);
        var why = (await ExtractAsync(tree, "use.py")).Lack!.Why;
        Assert.Contains("is not written as this reader knows it", why, StringComparison.Ordinal);

        _ = Use().At(4, 4, "use.make");
        Assert.Equal([Said($"mypy reads the Python of the root from nothing: what it kept was taken out, as {why}")], (await tree.SyncAsync()).Notes);
        Assert.Null((await ExtractAsync(tree, "use.py")).Lack);

        string Said(string anew) => CodebaseGraphService.ResolvedAnew(tree.Run, CodebaseGraphService.BaseView, anew);
    }

    /// <summary>
    /// A project folders below the root, whose tests load a conftest.py above it that is of no project it knows, is bound as any other: what
    /// that file imports is looked for from its own folder. Red where its path is read as one of the project's.
    /// </summary>
    [Fact]
    public async Task AConftestAboveTheProject_IsReadFromItsOwnFolder()
    {
        using var tree = await TreeAsync(
            ("conftest.py", "import pytest\nfrom common import card\n"), ("common.py", "import pytest\n\n@pytest.fixture\ndef card():\n    return 1\n"),
            ("services/api/mypy.ini", "[mypy]\n"), ("services/api/test_a.py", "def test_a(card): ...\n"));
        _ = _mypy.Of("test_a", "test_a.py").Function("test_a");
        _ = _mypy.Of("conftest", "conftest.py").Import("card", "common.card", "common");
        _ = _mypy.Of("common", "common.py").Function("card");
        var asked = 0;
        _mypy.WithPytest = true;
        _mypy.Pytest = request =>
        {
            asked++;
            return new(0, "collected 1 item\n--- fixtures used by test_a ---\n--- (test_a.py:2) ---\ncard -- ../../common.py:4\n", string.Empty, TimeSpan.Zero, TimedOut: false);
        };

        await tree.SyncAsync();
        Assert.Null((await ExtractAsync(tree, "services/api/test_a.py")).Lack);
        Assert.Equal(["python:services.api.test_a.test_a references python:common.card"], Leaving(tree, "python:services.api.test_a.test_a"));

        // A file that conftest.py takes a fixture from is one the answer is made of.
        tree.Write("common.py", "import pytest\n\n@pytest.fixture\ndef card():\n    return 2\n");
        await tree.SyncAsync();
        Assert.Equal(2, asked);

        // So is one that stands between the project and the root now, where none did.
        tree.Write("services/conftest.py", "import pytest\n");
        await tree.SyncAsync();
        Assert.Equal(3, asked);
        await tree.SyncAsync();
        Assert.Equal(3, asked);
    }

    /// <summary>The nearest folder that configures mypy is the project of a file, run from there with that configuration; a class outside the repository that is a TestCase makes the classes built on it tests.</summary>
    [Fact]
    public async Task AProject_IsTheNearestFolderThatConfiguresMypy()
    {
        using var tree = await TreeAsync(("app/mypy.ini", "[mypy]\n"), ("app/test_it.py", "from lib import Base\n\nclass ItWorks(Base):\n    def test_one(self): ...\n"), ("top.py", "x = 1\n"));
        _ = _mypy.Of("unittest.case", "/typeshed/unittest/case.pyi").Class("TestCase", ["builtins.object"]);
        _ = _mypy.Of("lib", "/site-packages/lib.py").Class("Base", ["unittest.case.TestCase", "builtins.object"]);
        _ = _mypy.Of("test_it", "test_it.py").Import("Base", "lib.Base", "lib").Class("ItWorks", ["lib.Base", "unittest.case.TestCase", "builtins.object"], "test_one").At(3, 14, "lib.Base");
        _ = _mypy.Of("top", "top.py");

        await tree.SyncAsync();

        Assert.Equal(2, _mypy.Runs.Count);
        Assert.Equal($"--config-file={Path.Combine(tree.Tree, "app", "mypy.ini")}", _mypy.Runs[1][0]);
        Assert.Equal(["test_it.py"], _mypy.Runs[1][^1..]);
        Assert.Equal([("ItWorks", true, true)], (await ExtractAsync(tree, "app/test_it.py")).Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => (node.Name, node.TestByType, node.TestBase)));
    }

    /// <summary>
    /// mypy looks at one platform's code alone: a file that asks which it runs on is asked of for each, that file and no other, and each
    /// name is bound to what the platform whose code it is in binds it to, with no doubt left of it; one behind a condition on the
    /// version of Python, which no run looks at, is said, and a local of the same words as one of its own is not one.
    /// </summary>
    [Fact]
    public async Task CodeOfAnotherPlatform_IsBoundToo_AndCodeNoRunLooksAtIsSaid()
    {
        using var tree = await TreeAsync(
            ("starts.py", "def windows(): ...\ndef linux(): ...\ndef old(): ...\n"),
            ("use.py", "import sys\nfrom starts import windows, linux, old\n\ndef run(value):\n    if sys.platform == \"win32\":\n        windows()\n    else:\n        linux()\n    if sys.version_info < (3, 0):\n        old()\n"));
        _ = _mypy.Of("sys", "/typeshed/sys.pyi").Function("platform").Function("version_info");
        _ = _mypy.Of("starts", "starts.py").Function("windows").Function("linux").Function("old");
        _ = _mypy.Of("use", "use.py").Function("run").Import("windows", "starts.windows", "starts").Import("linux", "starts.linux").Import("old", "starts.old")
            .At(5, 7, "sys.platform").At(6, 8, "starts.windows", "win32").At(8, 8, "starts.linux", "linux").At(8, 8, "starts.linux", "darwin").At(9, 7, "sys.version_info");

        await tree.SyncAsync();

        Assert.Equal(["python:use.run calls python:starts.linux", "python:use.run calls python:starts.windows"], Leaving(tree, "python:use.run"));
        Assert.Equal([(10, "old")], (await ExtractAsync(tree, "use.py")).Dynamic.Where(mark => mark.Kind == MypyBinder.Untyped).Select(mark => (mark.Line, mark.Why.Split(',')[0])));
        Assert.Equal([null, "linux", "darwin"], _mypy.Runs.Select(words => words.SingleOrDefault(word => word.StartsWith("--platform=", StringComparison.Ordinal))?["--platform=".Length..]));
        Assert.All(_mypy.Runs.Skip(1), words => Assert.Equal((true, false), (words.Contains("use.py"), words.Contains("starts.py"))));

        // Known since then without its references being read.
        tree.Write("starts.py", "def windows(): ...\ndef linux(): ...\ndef old(): ...\n# more\n");
        await tree.SyncAsync();
        Assert.Equal(6, _mypy.Runs.Count);
    }

    /// <summary>
    /// A member a class far up its line now declares is what the member of its name goes on from, though mypy checks no file between
    /// again: its records say what each declares, and nothing of the file at the end of the line moved.
    /// </summary>
    [Fact]
    public async Task AMemberDeclaredFartherUpALineOfClasses_IsFollowed()
    {
        using var tree = await TreeAsync(("a.py", "class A: ...\n"), ("b.py", "from a import A\nclass B(A): ...\n"), ("d.py", "from b import B\nclass D(B):\n    def f(self): ...\n"));
        _ = _mypy.Of("a", "a.py").Class("A", ["builtins.object"]);
        _ = _mypy.Of("b", "b.py").Import("A", "a.A", "a").Class("B", ["a.A", "builtins.object"]).At(2, 8, "a.A");
        _ = _mypy.Of("d", "d.py").Import("B", "b.B", "b").Class("D", ["b.B", "a.A", "builtins.object"], "f").At(2, 8, "b.B");
        await tree.SyncAsync();
        Assert.Equal(["python:d.D contains python:d.D.f", "python:d.D inherits python:b.B"], Leaving(tree, "python:d.D"));

        tree.Write("a.py", "class A:\n    def f(self): ...\n");
        _ = _mypy.Of("a", "a.py").Class("A", ["builtins.object"], "f");
        await tree.SyncAsync();

        Assert.Equal(["python:a.A.f dispatches python:d.D.f"], Leaving(tree, "python:a.A.f"));
        Assert.Equal(["python:d.D.f overrides python:a.A.f"], Leaving(tree, "python:d.D.f"));
    }

    /// <summary>
    /// Where pytest does not answer - it is not there, it ends otherwise, its answer is written otherwise - the project is said lacking it in
    /// its own words, each file bound but for its fixtures, and nothing is kept: it is asked at the next sync, mypy, whose answer stands, not, and binds then. A file it
    /// cannot collect, whose words name no file its error came through, is said so, and asked of again with the next change of the project.
    /// </summary>
    [Fact]
    public async Task AnAnswerPytestDidNotGive_IsKeptOfNoFile()
    {
        using var tree = await TreeAsync(("conftest.py", "import pytest\n\n@pytest.fixture\ndef card():\n    return 1\n"), ("test_a.py", "def helps(): ...\n\ndef test_a(card):\n    helps()\n"), ("use.py", "x = 1\n"));
        _ = _mypy.Of("conftest", "conftest.py").Function("card");
        _ = _mypy.Of("test_a", "test_a.py").Function("helps").Function("test_a").At(4, 4, "test_a.helps");
        _ = _mypy.Of("use", "use.py");
        const string Used = "collected 1 item\n--- fixtures used by test_a ---\n--- (test_a.py:4) ---\ncard -- conftest.py:4\n";
        var asked = new List<string>();

        await SaidAsync(null, "no pytest is installed for it");
        Assert.Empty(asked);
        await SaidAsync(new(4, string.Empty, "ImportError while loading conftest\n", TimeSpan.Zero, TimedOut: false), "pytest ended with 4: ImportError while loading conftest");
        await SaidAsync(new(0, "written otherwise\n", string.Empty, TimeSpan.Zero, TimedOut: false), "pytest's answer is not written as this reader knows it: how many tests it collected");
        await SaidAsync(new(0, Used, string.Empty, TimeSpan.Zero, TimedOut: false), null);
        Assert.Equal(3, asked.Count);

        // mypy answered of all of it at the first, and nothing it read moved since: pytest alone is asked again.
        Assert.Single(_mypy.Runs);

        await tree.SyncAsync();
        tree.Write("use.py", "x = 2\n");
        await tree.SyncAsync();
        Assert.Equal(3, asked.Count);

        // One it cannot collect.
        tree.Write("test_a.py", "import gone\ndef helps(): ...\n\ndef test_a(card):\n    helps()\n");
        _mypy.Pytest = Answering(new(0, "collected 0 items / 1 error\n___ ERROR collecting test_a.py ___\nE   No module named 'gone'\n", string.Empty, TimeSpan.Zero, TimedOut: false));
        await tree.SyncAsync();
        var test = await ExtractAsync(tree, "test_a.py");
        Assert.Null(test.Lack);
        Assert.Equal(["the fixture card, bound to nothing: pytest does not say which the tests of the file are given, so all of them run where any they may be given changes: No module named 'gone'"], test.Dynamic.Where(mark => mark.Kind == PythonFixtures.Unbound).Select(mark => mark.Why));
        Assert.Equal(["file:test_a.py uses generated:fixtures:conftest.py.#given"], Leaving(tree, "file:test_a.py").Where(edge => edge.Contains(" uses ", StringComparison.Ordinal)));
        tree.Write("use.py", "x = 3\n");
        await tree.SyncAsync();
        Assert.Equal(5, asked.Count);

        async Task SaidAsync(ProcessResult? ends, string? why)
        {
            _mypy.WithPytest = ends is not null;
            _mypy.Pytest = ends is null ? _mypy.Pytest : Answering(ends);
            await tree.SyncAsync();
            var held = await ExtractAsync(tree, "test_a.py");

            if (why is null)
            {
                Assert.Null(held.Lack);
                Assert.Equal(["python:test_a.test_a calls python:test_a.helps", "python:test_a.test_a references python:conftest.card", "python:test_a.test_a tests python:test_a.helps"], Leaving(tree, "python:test_a.test_a"));
            }
            else
            {
                Assert.StartsWith(why, held.Lack!.Why, StringComparison.Ordinal);
                Assert.Equal(["python:test_a.test_a calls python:test_a.helps", "python:test_a.test_a tests python:test_a.helps"], Leaving(tree, "python:test_a.test_a"));
                Assert.Null((await ExtractAsync(tree, "use.py")).Lack);
            }
        }

        Func<ProcessRequest, ProcessResult> Answering(ProcessResult ends)
            => request =>
            {
                asked.Add(request.Arguments[^1]);
                Assert.Equal(tree.Tree, request.Environment["PYTHONPATH"]);
                return ends;
            };
    }

    /// <summary>
    /// That pytest cannot collect a file is its answer of it, kept: it is asked of that file again where the file, one its error came through or what such a one
    /// imports changed, or the packages did, and for no other change. Until then the file leads to every fixture it may be given, near and far, which an answer
    /// shows as its own and never what stands between. A module that is nowhere is mended by no text of another file those import. Red where each change has pytest load every broken file again.
    /// </summary>
    /// <param name="error">What pytest says of the files.</param>
    /// <param name="byText">Whether what an imported file holds may mend it.</param>
    [Theory]
    [InlineData("ModuleNotFoundError: No module named 'gone'", false)]
    [InlineData("NameError: name 'x' is not defined", true)]
    [InlineData("OSError: no such file: '<root>/data/one.txt'", true)]
    public async Task AFilePytestCannotCollect_IsAskedOfAgain_WhereWhatItsErrorCameThroughChanged(string error, bool byText)
    {
        using var tree = await TreeAsync(
            ("tests/conftest.py", "import pytest\nfrom far import *\n\n@pytest.fixture\ndef card():\n    return 1\n"), ("far.py", "import pytest\n\n@pytest.fixture\ndef deep():\n    return 1\n"),
            ("tests/in/test_a.py", "import shop\n\ndef test_a(card): ...\n"), ("tests/in/test_b.py", "import shop\n\ndef test_b(card): ...\n"), ("shop.py", "import base\nimport gone\n"), ("base.py", "x = 1\n"), ("use.py", "x = 1\n"));

        foreach (var (name, path) in new[] { ("tests.conftest", "tests/conftest.py"), ("far", "far.py"), ("tests.in.test_a", "tests/in/test_a.py"), ("tests.in.test_b", "tests/in/test_b.py"), ("shop", "shop.py"), ("base", "base.py"), ("use", "use.py") })
        {
            _ = _mypy.Of(name, path);
        }

        _ = _mypy.Of("tests.conftest", "tests/conftest.py").Function("card");
        _ = _mypy.Of("far", "far.py").Function("deep");
        _ = _mypy.Of("tests.in.test_a", "tests/in/test_a.py").Function("test_a");
        _ = _mypy.Of("tests.in.test_b", "tests/in/test_b.py").Function("test_b");
        var asked = 0;

        // What it says names no place of this one tree.
        var said = error.Replace("<root>/", string.Empty, StringComparison.Ordinal);
        error = error.Replace("<root>", tree.Tree, StringComparison.Ordinal);
        string Broken(string test) => $"____ ERROR collecting tests/in/{test}.py ____\ntests/in/{test}.py:1: in <module>\n    import shop\nshop.py:2: in <module>\n    import gone\nE   {error}\n";
        _mypy.WithPytest = true;
        _mypy.Pytest = _ =>
        {
            asked++;
            return new(0, $"collected 0 items / 2 errors\n==== ERRORS ====\n{Broken("test_a")}{Broken("test_b")}==== end ====\n", string.Empty, TimeSpan.Zero, TimedOut: false);
        };
        var notes = (await tree.SyncAsync()).Notes;
        Assert.Equal(1, asked);
        Assert.Equal(
            CodebaseGraphService.ResolvedAnew(tree.Run, CodebaseGraphService.BaseView, $"pytest does not say the fixtures of 2 of the 2 files of tests it was asked of in the root, so all the tests of such a file run where one it may be given changes: {said}"),
            notes[0]);

        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.All(["python:tests.conftest.card", "python:far.deep"], fixture =>
        {
            Assert.Equal(["file:tests/in/test_a.py", "file:tests/in/test_b.py"], queries.Related(fixture, "users", 1).Select(user => user.Card.Id).Order(StringComparer.Ordinal));
            Assert.Equal(2, queries.Steps(fixture, [(GraphSide.In, CodeEdgeKinds.Uses)]).Count);
        });

        // One said the way on for both, from the folder of the two up, though no conftest.py stands in it.
        var (near, above, far) = (CodeGraphGeneratedMember.Given("tests/in/conftest.py"), CodeGraphGeneratedMember.Given("tests/conftest.py"), CodeGraphGeneratedMember.Given("far.py"));
        Assert.Equal(
            new[] { (near, above), (above, "python:tests.conftest.card"), (above, far), (far, "python:far.deep") }.Order(),
            tree.Symbols().Edges.Where(edge => edge.From.StartsWith("generated:", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To)).Order());

        await AfterAsync("use.py", "x = 2\n", 1);
        var more = byText ? 1 : 0;
        await AfterAsync("base.py", "x = 2\n", 1 + more);
        await AfterAsync("shop.py", "import base\nimport gone\n# more\n", 2 + more);
        await AfterAsync("use.py", "x = 3\n", 2 + more);
        await AfterAsync("tests/in/test_a.py", "import shop\n\ndef test_a(card): ...\n# more\n", 3 + more);

        // The module is there now.
        _ = _mypy.Of("gone", "gone.py");
        await AfterAsync("gone.py", "x = 1\n", 4 + more);

        async Task AfterAsync(string path, string text, int times)
        {
            tree.Write(path, text);
            await tree.SyncAsync();
            Assert.Equal(times, asked);
        }
    }

    /// <summary>
    /// Of tests two configurations of pytest's are of, the run of one that did not answer is asked again at the next sync, whatever the other's said, and the other's is not, for as long as it does not; and each time the graph is as one made whole. Red where its files are kept as answered of, or where a second
    /// failure is taken for the project's.
    /// </summary>
    [Fact]
    public async Task ARunOfPytestThatDidNotAnswer_IsAskedAgain_WhereAnotherDid()
    {
        const string Fixture = "import pytest\n\n@pytest.fixture\ndef card():\n    return 1\n";
        (string, string)[] files =
        [
            ("pytest.ini", "[pytest]\n"), ("conftest.py", Fixture), ("test_a.py", "def test_a(card): ...\n"),
            ("back/pytest.ini", "[pytest]\n"), ("back/conftest.py", Fixture), ("back/test_b.py", "def test_b(card): ...\n"),
        ];
        using var tree = await TreeAsync(files);
        _ = _mypy.Of("conftest", "conftest.py").Function("card");
        _ = _mypy.Of("test_a", "test_a.py").Function("test_a");
        _ = _mypy.Of("back.conftest", "back/conftest.py").Function("card");
        _ = _mypy.Of("back.test_b", "back/test_b.py").Function("test_b");
        var asked = new List<string>();
        var service = false;
        _mypy.WithPytest = true;
        _mypy.Pytest = request =>
        {
            var folder = Path.GetFileName(request.WorkingDirectory!);
            asked.Add(folder == "back" ? folder : "root");
            return folder == "back" && !service ? new(4, string.Empty, "ImportError while loading conftest\n", TimeSpan.Zero, TimedOut: false)
                : Named(folder == "back" ? "test_b" : "test_a");
        };

        await tree.SyncAsync();
        Assert.Equal(["back", "root"], asked);
        var first = await SaidAsync(tree);
        Assert.Contains((await ExtractAsync(tree, "back/test_b.py")).Dynamic, mark => mark.Why.EndsWith("pytest ended with 4: ImportError while loading conftest", StringComparison.Ordinal));

        // Still not there: the run is asked again and fails again, and nothing of the project moves.
        await tree.SyncAsync();
        Assert.Equal(["back", "root", "back"], asked);
        Assert.Equal(first, await SaidAsync(tree));
        Assert.Equal(first, await WholeAsync());

        service = true;
        asked.Clear();
        await tree.SyncAsync();
        await tree.SyncAsync();
        Assert.Equal(["back"], asked);
        Assert.Equal(await WholeAsync(), await SaidAsync(tree));
        Assert.Equal(["python:back.test_b.test_b references python:back.conftest.card"], Leaving(tree, "python:back.test_b.test_b"));

        async Task<string> WholeAsync()
        {
            using var whole = await TreeAsync(files);
            await whole.SyncAsync();
            return await SaidAsync(whole);
        }

        // Every link, and what each file lacks and is marked with.
        async Task<string> SaidAsync(CodebaseGraphTree of)
        {
            var said = of.Symbols().Edges.Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal).ToList();

            foreach (var (path, _) in files.Where(file => file.Item1.EndsWith(".py", StringComparison.Ordinal)))
            {
                var extract = await ExtractAsync(of, path);
                said.Add($"{path} {extract.Lack?.Why} {string.Join('|', extract.Dynamic.Select(mark => $"{mark.Line} {mark.Kind} {mark.Why}"))}");
            }

            return string.Join('\n', said);
        }

        static ProcessResult Named(string test) => new(0, $"collected 1 item\n--- fixtures used by {test} ---\n--- ({test}.py:2) ---\ncard -- conftest.py:4\n", string.Empty, TimeSpan.Zero, TimedOut: false);
    }

    /// <summary>
    /// Files of tests that are one module to pytest are asked of in as many runs as there are of one, each file in one run: no run is given what another collects. Files a package tells apart, and any where an option has pytest go by
    /// their paths, are in one.
    /// </summary>
    [Theory]
    [InlineData("", "a/test_x.py b/test_y.py p/a/test_x.py|b/test_x.py|c/test_x.py")]
    [InlineData("addopts = --import-mode=importlib\n", "a/test_x.py b/test_x.py b/test_y.py c/test_x.py p/a/test_x.py")]
    public async Task FilesOfTestsOfOneName_AreEachInOneRun(string options, string runs)
    {
        string[] tests = ["a/test_x.py", "b/test_x.py", "b/test_y.py", "c/test_x.py", "p/a/test_x.py"];
        using var tree = await TreeAsync(
            [("pytest.ini", $"[pytest]\n{options}"), ("conftest.py", "import pytest\n\n@pytest.fixture\ndef card():\n    return 1\n"), ("p/__init__.py", ""), ("p/a/__init__.py", ""), .. tests.Select(test => (test, "def test_it(card): ...\n"))]);

        foreach (var path in (string[])["conftest.py", "p/__init__.py", "p/a/__init__.py", .. tests])
        {
            _ = _mypy.Of(path[..^3].Replace('/', '.').Replace(".__init__", "", StringComparison.Ordinal), path);
        }

        var asked = new List<string>();
        _mypy.WithPytest = true;
        _mypy.Pytest = request =>
        {
            asked.Add(string.Join(' ', File.ReadAllLines(request.Arguments[^1][1..])));
            return new(0, "collected 0 items\n", string.Empty, TimeSpan.Zero, TimedOut: false);
        };

        await tree.SyncAsync();
        Assert.Equal(runs, string.Join('|', asked));
    }

    /// <summary>
    /// What ends a run of pytest's ends each other of its configuration that it is above, with no start of theirs: one start a sync for a <c>conftest.py</c> of the root that does not load, or an option not known, however many files of
    /// tests are of one name. One of a folder ends its own alone, and one that ends otherwise no other.
    /// </summary>
    [Theory]
    [InlineData(4, "ImportError while loading conftest '{0}/conftest.py'.\n", "0")]
    [InlineData(4, "ERROR: usage: __main__.py [options]\n__main__.py: error: unrecognized arguments: --nope\n", "0")]
    [InlineData(4, "ImportError while loading conftest '{0}/t0/conftest.py'.\n", "0 1 2 3 4")]
    [InlineData(4, "ERROR: set DB_URL\n", "0 1 2 3 4")]
    [InlineData(4, "ERROR: file or directory not found: t0/test_x.py\n", "0 1 2 3 4")]
    [InlineData(3, "INTERNALERROR> Exit\n", "0 1 2 3 4")]
    public async Task WhatEndsARunOfPytest_IsLearntByOneStart(int exit, string error, string started)
    {
        var tests = Enumerable.Range(0, 5).Select(at => $"t{at}/test_x.py").ToList();
        using var tree = await TreeAsync([("conftest.py", "import pytest\n\n@pytest.fixture\ndef card():\n    return 1\n"), ("t0/conftest.py", "import gone\n"), .. tests.Select(test => (test, "def test_it(card): ...\n"))]);

        foreach (var path in (string[])["conftest.py", "t0/conftest.py", .. tests])
        {
            _ = _mypy.Of(path[..^3].Replace('/', '.'), path);
        }

        var asked = new List<string>();
        _mypy.WithPytest = true;
        _mypy.Pytest = request =>
        {
            asked.Add(string.Join(' ', File.ReadAllLines(request.Arguments[^1][1..]))[1..2]);
            return asked[^1] == "0" ? new(exit, string.Empty, error.Replace("{0}", tree.Tree, StringComparison.Ordinal), TimeSpan.Zero, TimedOut: false) : new(0, "collected 0 items\n", string.Empty, TimeSpan.Zero, TimedOut: false);
        };

        await tree.SyncAsync();
        Assert.Equal(started, string.Join(' ', asked));

        // The next sync asks again of what is owed alone, with one start.
        asked.Clear();
        await tree.SyncAsync();
        Assert.Equal("0", string.Join(' ', asked));
    }

    /// <summary>
    /// A process begun again binds one changed file by what the last one kept: no file that did not change is read again, nor its extract, though what each imports and asks pytest for says how the
    /// project is run; and what is kept is written as the change is, never whole. Red where a sync's work or what it writes grows with the files that stayed as they were.
    /// </summary>
    [Fact]
    public async Task AProcessBegunAgain_ReadsAndWritesWhatChangedAlone()
    {
        string[] others = [.. Enumerable.Range(0, 12).Select(at => $"other{at}")];
        using var tree = await TreeAsync([("conftest.py", "import pytest\n\n@pytest.fixture\ndef card():\n    return 1\n"), ("use.py", "def use(): ...\n"), ("test_a.py", "def test_a(card): ...\n"), .. others.Select(name => ($"{name}.py", $"import use\n\ndef {name}(): ...\n"))]);
        _ = _mypy.Of("conftest", "conftest.py").Function("card");
        _ = _mypy.Of("use", "use.py").Function("use");
        _ = _mypy.Of("test_a", "test_a.py").Function("test_a");

        foreach (var name in others)
        {
            _ = _mypy.Of(name, $"{name}.py").Function(name);
        }

        _mypy.WithPytest = true;
        _mypy.Pytest = _ => new(0, "collected 1 item\n--- fixtures used by test_a ---\n--- (test_a.py:2) ---\ncard -- conftest.py:4\n", string.Empty, TimeSpan.Zero, TimedOut: false);
        await tree.SyncAsync();
        var stayed = tree.Manifest().Files.Where(file => file.Key.EndsWith(".py", StringComparison.Ordinal) && file.Key != "use.py").ToDictionary(file => Path.GetFileName(tree.Run.GraphExtractFile(file.Value.Extract!)), file => file.Key, StringComparer.Ordinal);

        var files = new CountedFiles(PythonTools.Files);
        _ = tree.WithFiles(files).Resolving(_mypy.Resolver(tree, files));
        tree.Write("use.py", "def use(): ...\n# more\n");

        Assert.Equal(1, (await tree.SyncAsync()).Extracted);
        Assert.Equal([], files.Reads.Keys.Select(stayed.GetValueOrDefault).OfType<string>());
        Assert.Equal(0, files.WrittenTo("python.json"));
        Assert.InRange(files.WrittenTo("python.journal.jsonl"), 1, 4000);
        Assert.Equal(["python:test_a.test_a references python:conftest.card"], Leaving(tree, "python:test_a.test_a"));
    }

    /// <summary>A pytest that reads no file of arguments is asked of the whole folder.</summary>
    [Fact]
    public async Task APytestThatReadsNoFileOfArguments_IsAskedOfTheFolder()
    {
        using var tree = await TreeAsync(("conftest.py", "import pytest\n\n@pytest.fixture\ndef card():\n    return 1\n"), ("test_a.py", "def test_a(card): ...\n"));
        _ = _mypy.Of("conftest", "conftest.py").Function("card");
        _ = _mypy.Of("test_a", "test_a.py").Function("test_a");
        _mypy.WithPytest = true;
        _mypy.Pytest = request => request.Arguments[^1] == "." ? new(0, "collected 1 item\n--- fixtures used by test_a ---\n--- (test_a.py:2) ---\ncard -- conftest.py:4\n", string.Empty, TimeSpan.Zero, TimedOut: false)
            : new(4, string.Empty, $"ERROR: file or directory not found: {request.Arguments[^1]}\n", TimeSpan.Zero, TimedOut: false);

        await tree.SyncAsync();
        Assert.Equal(["python:test_a.test_a references python:conftest.card"], Leaving(tree, "python:test_a.test_a"));
    }

    /// <summary>Records of mypy's in another shape are its project's lack, whose cache is taken out, and no other project's.</summary>
    [Fact]
    public async Task RecordsNotKnown_AreTheirProjectsLackAlone()
    {
        using var tree = await TreeAsync(("app/mypy.ini", "[mypy]\n"), ("app/a.py", "def f(): ...\n"), ("top.py", "def g(): ...\n\ndef h():\n    g()\n"));
        _ = _mypy.Of("top", "top.py").Function("g").Function("h").At(4, 4, "top.g");

        await tree.SyncAsync();

        Assert.Equal(["python:top.h calls python:top.g"], Leaving(tree, "python:top.h"));
        Assert.Contains("mypy checked no such module", (await ExtractAsync(tree, "app/a.py")).Lack!.Why, StringComparison.Ordinal);

        _ = _mypy.Of("a", "a.py").Function("f");
        await tree.SyncAsync();
        Assert.Null((await ExtractAsync(tree, "app/a.py")).Lack);
    }

    /// <summary>The records of the shop's modules.</summary>
    private MypyModule Shop()
    {
        _ = _mypy.Of("shop", "shop/__init__.py");
        return _mypy.Of("shop.cart", "shop/cart.py").Class("Pays", ["builtins.object"], "pay").Class("Card", ["shop.cart.Pays", "builtins.object"], "pay", "lonely").Function("make").At(4, 11, "shop.cart.Pays");
    }

    private async Task<CodebaseGraphTree> TreeAsync(params (string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        return tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(_mypy.Resolver(tree));
    }

    private static List<string> Leaving(CodebaseGraphTree tree, string from) => [.. tree.Symbols().Edges.Where(edge => edge.From == from).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Distinct().Order(StringComparer.Ordinal)];

    private static async Task<FileExtract> ExtractAsync(CodebaseGraphTree tree, string path) => (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf(path)!;
}
