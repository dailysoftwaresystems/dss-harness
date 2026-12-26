using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// A Python project bound by the real mypy, the real pyright and the real pytest, of the environment <see cref="PythonTools"/> names:
/// what each says of an untyped receiver, <c>getattr</c>, a name alike elsewhere, an override, a <c>Protocol</c> and a fixture is
/// read as it writes it. Skipped by name where one is not on the machine.
/// </summary>
public sealed class PythonCheckersRealTests
{
    /// <summary>The project, in the same words for both.</summary>
    private static readonly (string Path, string Text)[] Project =
    [
        ("src/shop/__init__.py", string.Empty),
        ("src/shop/cart.py", """
            from typing import Protocol


            class Pays(Protocol):
                def pay(self) -> int: ...


            class Card:
                def pay(self) -> int:
                    return 1

                def lonely(self) -> int:
                    return self.pay()


            class Gold(Card):
                def pay(self) -> int:
                    return super().pay()


            def make() -> Card:
                return Gold()
            """),
        ("src/shop/alike.py", "class Other:\n    def pay(self) -> int:\n        return 2\n\n    def lonely(self) -> int:\n        return 3\n"),
        ("src/shop/use.py", """
            from .cart import Card as Held, Pays, make


            def known(pays: Pays, held: "Held") -> int:
                return pays.pay() + make().lonely() + held.pay()


            def unknown(value, name):
                value.lonely()
                getattr(value, name)()
                getattr(value, "lonely")()


            é = make().lonely()
            """),
        ("tests/conftest.py", "import pytest\n\nfrom shop.cart import make\n\n\n@pytest.fixture\ndef card():\n    return make()\n\n\n@pytest.fixture\ndef full(card):\n    return card\n"),
        ("tests/deep/conftest.py", "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n"),
        ("tests/deep/test_deep.py", "def test_deep(full):\n    assert full\n"),
        ("tests/test_use.py", "import unittest\n\nfrom shop import use\n\n\ndef test_known(card):\n    assert use.known(card, card)\n\n\nclass Cases(unittest.TestCase):\n    def test_case(self):\n        use.unknown(1, \"x\")\n"),
        ("pyproject.toml", "[tool.pytest.ini_options]\npythonpath = [\"src\"]\n"),
    ];

    /// <summary>mypy binds the project, an edit seen by the next sync, and pytest its fixtures: each by the tests given it.</summary>
    [Fact]
    public async Task TheRealMypyAndPytest_BindAProject()
    {
        var python = await PythonTools.WithAsync("mypy");
        _ = await PythonTools.WithAsync("pytest");
        using var tree = await TreeAsync(new PythonTools.Machine(python, null));

        await tree.SyncAsync();
        await HoldsAsync(tree);

        // What a fixture asks for is what the test given it was given: the deeper folder's own, by no rule of the nearest file.
        Assert.Equal(["python:tests.deep.conftest.card"], Reached(tree, "python:tests.conftest.full"));
        Assert.Equal(["python:tests.conftest.full"], Reached(tree, "python:tests.deep.test_deep.test_deep"));
        Assert.Contains("python:tests.conftest.card", Reached(tree, "python:tests.test_use.test_known"));

        // make gives another class now: the file that calls it, which did not change, is bound to that one's member.
        tree.Write("src/shop/cart.py", Project[1].Text.Replace("def make() -> Card:", "class Slip:\n    def lonely(self) -> int:\n        return 4\n\n\ndef make() -> Slip:", StringComparison.Ordinal).Replace("return Gold()", "return Slip()", StringComparison.Ordinal));
        await tree.SyncAsync();
        Assert.Contains("python:src.shop.cart.Slip.lonely", Reached(tree, "python:src.shop.use.known"));
        Assert.DoesNotContain("python:src.shop.cart.Card.lonely", Reached(tree, "python:src.shop.use.known"));
        Assert.Empty(Directory.EnumerateDirectories(tree.Tree, ".mypy_cache", SearchOption.AllDirectories));
    }

    /// <summary>pyright binds the same project alike, an edit seen by the next sync.</summary>
    [Fact]
    public async Task TheRealPyright_BindsAProject()
    {
        var server = PythonTools.Pyright();
        using var tree = await TreeAsync(new PythonTools.Machine(null, server));

        await tree.SyncAsync();
        await HoldsAsync(tree);

        tree.Write("src/shop/cart.py", Project[1].Text.Replace("    def lonely(self)", "    def other(self)", StringComparison.Ordinal));
        await tree.SyncAsync();
        Assert.DoesNotContain("python:src.shop.cart.Card.lonely", Reached(tree, "python:src.shop.use.known"));
        Assert.Contains((5, "lonely"), await DoubtsAsync(tree, "src/shop/use.py"));
    }

    /// <summary>
    /// The graph is synced again with the real checker of an earlier sync's tree: where nothing changed it holds what it held; a file that did
    /// not change is bound again where what it uses did, and keeps the rest it was bound to; and one whose file went is bound to nothing
    /// there, said, the sync ending as every other.
    /// </summary>
    [Theory]
    [InlineData("mypy")]
    [InlineData("pyright")]
    public async Task ASyncAfterAnother_BindsAnUnchangedFileAnew_WhereWhatItUsesMoved(string checker)
    {
        using var tree = await TreeAsync(
            checker == "mypy" ? new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null) : new PythonTools.Machine(null, PythonTools.Pyright()),
            [
                ("cart.py", "class Card:\n    def lonely(self) -> int:\n        return 1\n\n\ndef make() -> Card:\n    return Card()\n"), ("other.py", "def helps() -> int:\n    return 1\n"),
                ("use.py", "from cart import make\nfrom other import helps\n\n\ndef run() -> int:\n    return make().lonely() + helps()\n"),
            ]);
        await tree.SyncAsync();
        string[] first = ["python:cart.Card.lonely", "python:cart.make", "python:other.helps"];
        Assert.Equal(first, Reached(tree, "python:use.run"));

        await tree.SyncAsync();
        Assert.Equal(first, Reached(tree, "python:use.run"));

        tree.Write("cart.py", "class Slip:\n    def lonely(self) -> int:\n        return 2\n\n\ndef make() -> Slip:\n    return Slip()\n");
        await tree.SyncAsync();
        Assert.Equal(["python:cart.Slip.lonely", "python:cart.make", "python:other.helps"], Reached(tree, "python:use.run"));

        File.Delete(Path.Combine(tree.Tree, "cart.py"));
        await tree.SyncAsync();
        Assert.Equal(["python:other.helps"], Reached(tree, "python:use.run"));
        Assert.Contains((6, "lonely"), await DoubtsAsync(tree, "use.py"));
        Assert.Null((await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("use.py")!.Lack);
    }

    /// <summary>
    /// What a sync asks the real mypy: nothing where nothing changed, and one run of the one project an edit is of, over what its last run
    /// kept, by which it reads the edited module alone again. Red where a project no edit is of is asked, or one is asked from nothing: then
    /// mypy writes the records of its own library too, and no answer is another for it.
    /// </summary>
    [Fact]
    public async Task AnEdit_AsksItsOwnProjectAlone_OfTheEditedModule_AndNoEditAsksNone()
    {
        var starts = new Counting();
        string[] projects = ["one", "two", "three"];
        using var tree = await TreeAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null, starts),
            Shops(projects));
        Assert.Equal(("one three two", true), await AskedAsync());
        Assert.Equal((string.Empty, false), await AskedAsync());

        tree.Write("two/two_cart.py", "def make() -> int:\n    return 3\n");
        Assert.Equal(("two", false), await AskedAsync());
        Assert.Equal((string.Empty, false), await AskedAsync());

        foreach (var project in projects)
        {
            Assert.Equal([$"python:{project}.{project}_cart.make"], Reached(tree, $"python:{project}.{project}_use.run"));
        }

        // The projects asked, one name a run, and whether any was asked from nothing.
        async Task<(string, bool)> AskedAsync()
        {
            var before = Records();
            starts.In.Clear();
            await tree.SyncAsync();
            var written = Records().Where(record => before.GetValueOrDefault(record.Key) != record.Value).Select(record => Path.GetFileName(record.Key)).ToHashSet(StringComparer.Ordinal);
            var anew = written.Contains("builtins.data.json");
            Assert.True(anew || written.IsSubsetOf(["two_cart.data.json"]), string.Join(' ', written));
            return (string.Join(' ', starts.In.Order(StringComparer.Ordinal)), anew);
        }

        Dictionary<string, DateTime> Records()
            => tree.Run.GraphResolvedDirectory("base") is var kept && Directory.Exists(kept) ? Directory.EnumerateFiles(kept, "*.data.json", SearchOption.AllDirectories).ToDictionary(file => file, File.GetLastWriteTimeUtc, StringComparer.Ordinal) : [];
    }

    /// <summary>
    /// A second tree of the repository, as each agent works in one, goes by what the real mypy kept of the first: an unchanged tree is asked of
    /// nothing, and one with a file changed of that file's project alone, over a copy of that project's cache. What is kept of the first is
    /// as it was, and an older side of the second tree's change is bound over a copy too. Red where an agent's first sync reads any project from nothing.
    /// </summary>
    [Fact]
    public async Task ASecondTree_AsksOnlyTheProjectOfWhatItChanged_AndNotFromNothing()
    {
        var starts = new Counting();
        string[] projects = ["one", "two", "three"];
        using var tree = await TreeAsync(new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null, starts), Shops(projects));
        Assert.Single((await tree.SyncAsync()).Notes);
        var first = Records("base");
        Assert.NotEmpty(first);

        var worktree = await tree.WorktreeAsync("a1");
        starts.In.Clear();
        Assert.Empty((await tree.SyncViewAsync("a1", worktree)).Notes);
        Assert.Empty(starts.In);
        Assert.Empty(Records("a1"));

        await File.WriteAllTextAsync(Path.Combine(worktree, "two", "two_cart.py"), "def make() -> int:\n    return 3\n", TestContext.Current.CancellationToken);
        Assert.Empty((await tree.SyncViewAsync("a1", worktree)).Notes);
        Assert.Equal(["two"], starts.In);

        // The library's records are the first tree's, copied: mypy wrote none of its own.
        var own = Records("a1");
        Assert.NotEmpty(own);
        Assert.Equal(["two_cart.data.json"], own.Where(record => first.GetValueOrDefault(record.Key) != record.Value).Select(record => Path.GetFileName(record.Key)));
        Assert.Equal(first.OrderBy(record => record.Key, StringComparer.Ordinal), Records("base").OrderBy(record => record.Key, StringComparer.Ordinal));

        // A link among what is to be copied is followed by nothing: that project alone is read from nothing, said, and the sync ends as any other.
        var cache = Path.GetDirectoryName(first.Keys.First(record => Path.GetFileName(record) == "three_cart.data.json"))!;
        TestLinks.DirectoryLink(Path.Combine(tree.Run.GraphResolvedDirectory("base"), cache, "led"), tree.Tree);
        await File.WriteAllTextAsync(Path.Combine(worktree, "three", "three_cart.py"), "def make() -> int:\n    return 3\n", TestContext.Current.CancellationToken);
        starts.In.Clear();
        var note = Assert.Single((await tree.SyncViewAsync("a1", worktree)).Notes);
        Assert.Contains("mypy reads the Python of 'three' from nothing: what it kept for the tree this one's graph was made from could not be copied: it holds '", note, StringComparison.Ordinal);
        Assert.Contains("led', which is neither a folder nor an ordinary file", note, StringComparison.Ordinal);
        Assert.Equal(["three"], starts.In);

        Dictionary<string, DateTime> Records(string view)
            => tree.Run.GraphResolvedDirectory(view) is var kept && Directory.Exists(kept) ? Directory.EnumerateFiles(kept, "*.data.json", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(kept, file), File.GetLastWriteTimeUtc, StringComparer.Ordinal) : [];
    }

    /// <summary>Projects of two modules each, one of which calls the other.</summary>
    private static (string, string)[] Shops(string[] projects)
        => [.. projects.SelectMany(project => new[]
        {
            ($"{project}/mypy.ini", "[mypy]\n"),
            ($"{project}/{project}_cart.py", "def make() -> int:\n    return 1\n"),
            ($"{project}/{project}_use.py", $"from {project}_cart import make\n\n\ndef run() -> int:\n    return make()\n"),
        })];

    /// <summary>
    /// The older side of a change is a copy of the Python files and what configures them, so a conftest.py that reads another file as it is
    /// loaded breaks there: the real pytest then answers nothing of it, and what the real mypy says is not lost with it - the test that called what the change took
    /// away is chosen, and those of a file whose tests ask for a fixture the change took away. An option by which pytest goes by what last failed changes nothing of its answers.
    /// </summary>
    [Fact]
    public async Task AnOlderSidePytestCannotLoad_KeepsWhatTheCheckerSays()
    {
        _ = await PythonTools.WithAsync("pytest");
        const string Cart = "def make() -> int:\n    return 1\n\n\ndef keeps() -> int:\n    return 2\n";
        const string Fixtures = "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n\n\n@pytest.fixture\ndef slip():\n    return 2\n";
        using var kept = new TempDirectory();
        using var tree = await TreeAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            [
                ("pytest.ini", "[pytest]\naddopts = --ff\n"), ("settings.txt", "one\n"), ("shop/mypy.ini", "[mypy]\n"), ("shop/fix.py", Fixtures), ("shop/cart.py", Cart),
                ("shop/conftest.py", "import pathlib\n\nfrom fix import *\n\npathlib.Path(__file__).parent.parent.joinpath(\"settings.txt\").read_text()\n"),
                ("shop/test_cart.py", "from cart import make\n\n\ndef test_cart():\n    assert make()\n"),
                ("shop/test_keeps.py", "from cart import keeps\n\n\ndef test_keeps():\n    assert keeps()\n"),
                ("shop/test_card.py", "def test_card(card):\n    assert card\n"),
            ]);
        await tree.SyncAsync();
        Assert.Equal(["python:shop.fix.card"], Reached(tree, "python:shop.test_card.test_card"));

        var cart = Cart[Cart.IndexOf("def keeps", StringComparison.Ordinal)..];
        tree.Write("shop/cart.py", cart);
        await tree.SyncAsync();
        Assert.Equal(["test_cart"], Names(await AffectedByAsync(tree, kept, "shop/cart.py", cart)));
        tree.Write("shop/cart.py", Cart);

        var fixtures = Fixtures[..Fixtures.IndexOf("\n\n\n@pytest.fixture\ndef slip", StringComparison.Ordinal)] + "\n";
        tree.Write("shop/fix.py", fixtures.Replace("card", "other", StringComparison.Ordinal));
        await tree.SyncAsync();
        Assert.Contains("test_card", Names(await AffectedByAsync(tree, kept, "shop/fix.py", fixtures.Replace("card", "other", StringComparison.Ordinal))));
    }

    /// <summary>
    /// A process begun again asks pyright of a changed file, and tells which member of a class answers a call by the classes the last one kept: no extract of a file that stayed is
    /// read, and what the changed class stands in the place of is bound. Red where the order of the classes reads every file of the tree again.
    /// </summary>
    [Fact]
    public async Task AProcessBegunAgain_TellsTheOrdersOfPyrightsClasses_ByWhatWasKept()
    {
        var machine = new PythonTools.Machine(null, PythonTools.Pyright());
        using var tree = await TreeAsync(
            machine,
            [
                ("pyrightconfig.json", "{}\n"), ("base.py", "class Base:\n    def pay(self) -> int:\n        return 1\n"), ("mid.py", "from base import Base\n\n\nclass Mid(Base):\n    pass\n"),
                ("last.py", "from mid import Mid\n\n\nclass Last(Mid):\n    pass\n"), ("beside.py", "class Beside:\n    def pay(self) -> int:\n        return 2\n"),
            ]);
        await tree.SyncAsync();
        var stayed = tree.Manifest().Files.Where(file => file.Key == "beside.py").ToDictionary(file => Path.GetFileName(tree.Run.GraphExtractFile(file.Value.Extract!)), file => file.Key, StringComparer.Ordinal);

        var files = new CountedFiles(PythonTools.Files);
        _ = tree.WithFiles(files).Resolving(new PythonResolver(machine, files, new(files, tree.Output), () => new PythonInstalls(files, OperatingSystem.IsWindows(), machine)));
        tree.Write("last.py", "from mid import Mid\n\n\nclass Last(Mid):\n    def pay(self) -> int:\n        return 3\n");
        await tree.SyncAsync();

        Assert.DoesNotContain("beside.py", files.Reads.Keys.Select(stayed.GetValueOrDefault));
        Assert.Contains(tree.Symbols().Edges, edge => edge.Kind == CodeEdgeKinds.Dispatches && edge.From == "python:base.Base.pay" && edge.To == "python:last.Last.pay");
    }

    /// <summary>
    /// A module git ignores is in no older side of a change, so a value reached through it is of no type there: where the change takes away what a test calls on such a value, the test is
    /// chosen all the same.
    /// </summary>
    [Fact]
    public async Task AModuleGitIgnores_LeavesNoTestThatReachesThroughItUnsaid()
    {
        const string Card = "class Card:\n    def pay(self) -> int:\n        return 1\n\n    def stay(self) -> int:\n        return 2\n";
        using var kept = new TempDirectory();
        using var tree = await TreeAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            [
                (".gitignore", "made.py\n"), ("mypy.ini", "[mypy]\n"), ("shop.py", Card), ("made.py", "from shop import Card\n\n\ndef make() -> Card:\n    return Card()\n"),
                ("test_pay.py", "from made import make\n\n\ndef test_pay() -> None:\n    make().pay()\n"), ("test_stay.py", "from made import make\n\n\ndef test_stay() -> None:\n    make().stay()\n"),
            ]);
        await tree.SyncAsync();
        Assert.Equal(["python:shop.Card.pay"], Reached(tree, "python:test_pay.test_pay"));

        var after = Card.Replace("pay", "paid", StringComparison.Ordinal);
        tree.Write("shop.py", after);
        await tree.SyncAsync();
        Assert.Contains("test_pay", Names(await AffectedByAsync(tree, kept, "shop.py", after)));
    }

    /// <summary>
    /// A run of the real pytest goes by nothing of the one before it, though an option of the project has it go by what last failed: a file it could
    /// not collect once, which it writes down as failed, leaves out no test of another file later. Where the project's own options leave tests
    /// out, a file whose tests are not told of is said and asked again, never kept as one that asks for nothing.
    /// </summary>
    [Fact]
    public async Task WhatPytestOnceCouldNotCollect_LeavesNoOtherTestOut()
    {
        _ = await PythonTools.WithAsync("pytest");
        using var tree = await TreeAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            [
                ("pytest.ini", "[pytest]\naddopts = --lf\n"), ("conftest.py", "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n"),
                ("test_a.py", "import nowhere_at_all\n\n\ndef test_a(card):\n    assert card\n"), ("test_b.py", "def test_b(card):\n    assert card\n"),
            ]);
        await tree.SyncAsync();

        tree.Write("test_a.py", "def test_a(card):\n    assert card\n");
        tree.Write("test_b.py", "def test_b(card):\n    assert card == 1\n");
        await tree.SyncAsync();
        Assert.Equal(["python:conftest.card"], Reached(tree, "python:test_a.test_a"));
        Assert.Equal(["python:conftest.card"], Reached(tree, "python:test_b.test_b"));

        tree.Write("pytest.ini", "[pytest]\naddopts = --lf --lfnf=none\n");
        await tree.SyncAsync();
        Assert.Contains((await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("test_b.py")!.Dynamic, mark => mark.Why.Contains("it left 2 tests out of what it was asked", StringComparison.Ordinal));
        Assert.Equal(["file:test_a.py", "file:test_b.py"], (await CodebaseGraphToolTests.QueriesAsync(tree)).Related("python:conftest.card", "users", 1).Select(user => user.Card.Id).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A run of the real pytest that ends as used wrongly for what it alone was asked - a folder's conftest.py whose hook says so, a file gone since it was listed - leaves the others of its configuration asked and answered; and a file
    /// below a folder with a bracket in its name, which pytest takes for a parameter's values, is answered of too. Where no file configures pytest, so are it and one in a folder with a <c>setup.py</c>, each by the fixture of the root.
    /// </summary>
    [Theory]
    [InlineData("hook")]
    [InlineData("bracket")]
    [InlineData("bracket, no configuration")]
    [InlineData("package, no configuration")]
    [InlineData("gone")]
    public async Task WhatOneRunOfPytestAloneEndedAt_LeavesTheOthersAnswered(string at)
    {
        _ = await PythonTools.WithAsync("pytest");
        const string Test = "def test_x(card):\n    assert card\n";
        var first = at.StartsWith("bracket", StringComparison.Ordinal) ? "a[1]" : "a";
        List<(string Path, string Text)> files = [("conftest.py", "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n"), .. new[] { first, "b", "c" }.Select(folder => ($"{folder}/test_x.py", Test))];

        if (!at.EndsWith("no configuration", StringComparison.Ordinal))
        {
            files.Add(("pytest.ini", "[pytest]\n"));
        }
        else if (first == "a")
        {
            files.Add(("a/setup.py", "NAME = \"a\"\n"));
        }

        if (at == "hook")
        {
            files.Add(("a/conftest.py", "import pytest\n\n\ndef pytest_configure(config):\n    raise pytest.UsageError(\"set DB_URL\")\n"));
        }

        CodebaseGraphTree? made = null;
        var starts = new Around(there =>
        {
            // Gone as pytest runs, and back as an editor that writes a file anew has it.
            if (at == "gone" && there)
            {
                File.WriteAllText(Path.Combine(made!.Tree, "a", "test_x.py"), Test);
            }
            else if (at == "gone")
            {
                File.Delete(Path.Combine(made!.Tree, "a", "test_x.py"));
            }
        });
        using var tree = made = await TreeAsync(new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null, starts), files);
        await tree.SyncAsync();

        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.All(["b/test_x.py", "c/test_x.py"], path => Assert.Equal((null, 0), (queries.ExtractOf(path)!.Lack?.Why, queries.ExtractOf(path)!.Dynamic.Count)));
        Assert.All(["python:b.test_x.test_x", "python:c.test_x.test_x"], test => Assert.Equal(["python:conftest.card"], Reached(tree, test)));
        var alone = queries.ExtractOf($"{first}/test_x.py")!;
        Assert.Null(alone.Lack);
        var said = at switch { "hook" => "pytest ended with 4: ERROR: set DB_URL", "gone" => "ERROR: file or directory not found: a/test_x.py", _ => null };

        if (said is null)
        {
            Assert.Empty(alone.Dynamic);
            Assert.Equal(["python:conftest.card"], Reached(tree, alone.Nodes.Single(node => node.Test).Id.Whole()));
        }
        else
        {
            Assert.Contains(alone.Dynamic, mark => mark.Why.Contains(said, StringComparison.Ordinal));
        }
    }

    /// <summary>The machine's programs, with something done before each run of pytest, told false, and after it, told true.</summary>
    private sealed class Around(Action<bool> pytest) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var asked = request.Arguments.Contains("--fixtures-per-test");

            if (asked)
            {
                pytest(false);
            }

            var result = await PythonTools.Runner.RunAsync(request, cancellationToken);

            if (asked)
            {
                pytest(true);
            }

            return result;
        }

        public ProgramLocation Locate(string command) => PythonTools.Runner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => PythonTools.Runner.Locate(command, startsIn);
    }

    /// <summary>
    /// A graph a person asks to be made again goes by nothing kept of it: the real mypy reads each project from nothing, of the first tree and, at its
    /// next change, of an agent's, whose cache was a copy. Red where a rebuild leaves a record a wrong answer would go by.
    /// </summary>
    [Fact]
    public async Task ARebuild_LeavesNothingMypyKept()
    {
        var starts = new Counting();
        using var tree = await TreeAsync(new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null, starts), Shops(["one", "two"]));
        await tree.SyncAsync();
        var worktree = await tree.WorktreeAsync("a1");
        await File.WriteAllTextAsync(Path.Combine(worktree, "one", "one_cart.py"), "def make() -> int:\n    return 3\n", TestContext.Current.CancellationToken);
        await tree.SyncViewAsync("a1", worktree);
        Assert.NotEmpty(Kept("a1"));
        starts.In.Clear();

        var note = Assert.Single((await tree.SyncAsync(rebuild: true)).Notes);

        Assert.EndsWith("mypy reads the Python of 'one', 'two' from nothing: it kept nothing of it yet.", note, StringComparison.Ordinal);
        Assert.Equal(["one", "two"], starts.In.Order(StringComparer.Ordinal));
        Assert.NotEmpty(Kept("base"));
        Assert.Empty(Kept("a1"));
        Assert.Equal(["python:one.one_cart.make"], Reached(tree, "python:one.one_use.run"));

        string[] Kept(string view) => Directory.Exists(tree.Run.GraphResolvedDirectory(view)) ? Directory.GetFiles(tree.Run.GraphResolvedDirectory(view), "*", SearchOption.AllDirectories) : [];
    }

    /// <summary>This machine's programs, each start of mypy named by the folder it is started in.</summary>
    private sealed class Counting : Core.Processes.IProcessRunner
    {
        public List<string> In { get; } = [];

        public Task<Core.Processes.ProcessResult> RunAsync(Core.Processes.ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Arguments.Contains("mypy"))
            {
                In.Add(Path.GetFileName(request.WorkingDirectory!));
            }

            return PythonTools.Runner.RunAsync(request, cancellationToken);
        }

        public Core.Hosts.ProgramLocation Locate(string command) => PythonTools.Runner.Locate(command);

        public Core.Hosts.ProgramLocation Locate(string command, string startsIn) => PythonTools.Runner.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => ((Core.Processes.IProcessRunner)PythonTools.Runner).Sees(environment);
    }

    /// <summary>
    /// An edit is followed through what the real mypy bound to the test whose code runs it: the one of a member's caller by its
    /// annotation, and never the one that calls the member on a value of no known type, nor one that calls a member alike elsewhere.
    /// </summary>
    [Fact]
    public async Task AnEdit_IsFollowedThroughWhatTheRealMypyBound_ToTheTestsItAffects()
    {
        const string Card = "class Card:\n    def lonely(self) -> int:\n        return 1\n";
        const string Alike = "class Other:\n    def lonely(self) -> int:\n        return 2\n";
        using var kept = new TempDirectory();
        using var tree = await TreeAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            [
                ("cart.py", Card),
                ("alike.py", Alike),
                ("use.py", "from cart import Card\n\n\ndef known(card: Card) -> int:\n    return card.lonely()\n\n\ndef unknown(value):\n    return value.lonely()\n"),
                ("test_use.py", "from alike import Other\nfrom cart import Card\nfrom use import known, unknown\n\n\ndef test_known():\n    assert known(Card())\n\n\ndef test_unknown():\n    assert unknown(Card())\n\n\ndef test_alike():\n    assert Other().lonely()\n"),
            ]);
        await tree.SyncAsync();

        Assert.Equal(["test_known"], await AffectedAsync("cart.py", Card, "return 1", "return 3"));
        Assert.Equal(["test_alike"], await AffectedAsync("alike.py", Alike, "return 2", "return 4"));

        async Task<List<string>> AffectedAsync(string path, string before, string was, string now)
        {
            var after = before.Replace(was, now, StringComparison.Ordinal);
            tree.Write(path, after);
            await tree.SyncAsync();
            return Names(await AffectedByAsync(tree, kept, path, after));
        }
    }

    /// <summary>What the change of the file at <paramref name="path"/>, synced, from what is committed to <paramref name="after"/> - no file where it is null - affects.</summary>
    private static async Task<CodebaseAffected> AffectedByAsync(CodebaseGraphTree tree, TempDirectory kept, string path, string? after)
    {
        var now = after is null ? CodeFileSide.Nothing : new CodeFileSide.Bytes(kept.WriteFile("after.py", after), FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(after)));
        var before = new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim());
        var compared = await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides(path, before, now)], reach: true, TestContext.Current.CancellationToken);
        Assert.Null(compared.Unheld);
        return CodebaseAffected.Of(await CodebaseGraphToolTests.QueriesAsync(tree), [.. compared.Before!.Changes.Select(change => change.Change)], [compared.Before!]);
    }

    private static List<string> Names(CodebaseAffected affected) => [.. affected.Tests.Select(test => test.Listed.Name!).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Code a condition gives another platform is bound by the real mypy on this one, and to the name of that platform's own; code for
    /// another version of Python is said. A module beside its stub is read by its own name, so what it imports beside it is bound. A
    /// member a class farther up a line of classes now declares is followed, though mypy checks no file between again.
    /// </summary>
    [Fact]
    public async Task TheRealMypy_IsAskedOfEachPlatform_OfAModuleBesideItsStub_AndOfALineOfClasses()
    {
        using var tree = await TreeAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            [
                ("starts.py", "def windows() -> int:\n    return 1\n\n\ndef linux() -> int:\n    return 2\n\n\ndef mac() -> int:\n    return 3\n\n\ndef old() -> int:\n    return 4\n"),
                ("use.py", "import sys\n\nfrom starts import linux, mac, old, windows\n\n\ndef run(old_one):\n    if sys.platform == \"win32\":\n        windows()\n    elif sys.platform == \"linux\":\n        linux()\n    else:\n        mac()\n    if sys.version_info < (3, 0):\n        old()\n    old_one()\n"),
                ("pkg/__init__.py", string.Empty), ("pkg/cart.py", "class Cart:\n    def pay(self) -> int:\n        return 1\n"),
                ("pkg/util.pyi", "def helper() -> int: ...\n"), ("pkg/util.py", "from .cart import Cart\n\n\ndef helper():\n    return Cart().pay()\n"),
                ("a.py", "class A:\n    pass\n"), ("b.py", "from a import A\n\n\nclass B(A):\n    pass\n"), ("d.py", "from b import B\n\n\nclass D(B):\n    def f(self) -> int:\n        return 1\n"),
            ]);

        await tree.SyncAsync();

        Assert.Equal(["python:starts.linux", "python:starts.mac", "python:starts.windows"], Reached(tree, "python:use.run"));
        Assert.Equal([(14, "old")], await DoubtsAsync(tree, "use.py"));
        Assert.Equal(["python:pkg.cart.Cart", "python:pkg.cart.Cart.pay"], Reached(tree, "python:pkg.util.helper"));

        tree.Write("a.py", "class A:\n    def f(self) -> int:\n        return 2\n");
        await tree.SyncAsync();
        Assert.Contains(tree.Symbols().Edges, edge => (edge.From, edge.To, edge.Kind) == ("python:a.A.f", "python:d.D.f", CodeEdgeKinds.Dispatches));
        Assert.Equal(["python:starts.linux", "python:starts.mac", "python:starts.windows"], Reached(tree, "python:use.run"));
    }

    /// <summary>The version of Python a project is checked for may move: the real mypy then keeps the answers of both in one cache, and the project is bound all the same.</summary>
    [Fact]
    public async Task TheVersionOfPythonAProjectIsCheckedFor_MayMove()
    {
        using var tree = await TreeAsync(new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null), [("mypy.ini", "[mypy]\npython_version = 3.12\n"), ("use.py", "def make() -> int:\n    return 1\n\n\ndef run() -> int:\n    return make()\n")]);
        await tree.SyncAsync();

        foreach (var version in new[] { "3.13", "3.12" })
        {
            tree.Write("mypy.ini", $"[mypy]\npython_version = {version}\n");
            await tree.SyncAsync();
            Assert.Null((await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("use.py")!.Lack);
            Assert.Equal(["python:use.make"], Reached(tree, "python:use.run"));
        }
    }

    /// <summary>
    /// A fixture an import of an import gives a conftest.py is followed as it is edited; a file of tests the real pytest cannot collect is
    /// said so, with the tests of every other bound; a conftest.py that breaks leaves the project's fixtures lacking, said, until it is mended.
    /// </summary>
    [Fact]
    public async Task TheRealPytest_IsAskedAgain_WhereverAFixtureComesFrom_AndWhereItDidNotAnswer()
    {
        _ = await PythonTools.WithAsync("pytest");
        const string Conftest = "from fixtures import *\n";
        using var tree = await TreeAsync(
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null),
            [
                ("conftest.py", Conftest), ("fixtures/__init__.py", "from .db import *\n"),
                ("fixtures/db.py", "import pytest\n\n\n@pytest.fixture\ndef conn():\n    return 1\n\n\n@pytest.fixture\ndef db():\n    return 2\n"),
                ("test_known.py", "def test_known(db):\n    assert db\n"),
                ("alone.py", "def alone():\n    return 1\n"), ("test_alone.py", "from alone import alone\n\n\ndef test_alone():\n    assert alone()\n"),
                ("test_gone.py", "import nowhere_at_all\n\n\ndef test_gone(db):\n    assert db\n"),
            ]);
        await tree.SyncAsync();
        Assert.Equal(["python:fixtures.db.db"], Reached(tree, "python:test_known.test_known"));
        Assert.Empty(Reached(tree, "python:fixtures.db.db"));
        Assert.Empty(Reached(tree, "python:test_gone.test_gone"));
        Assert.Contains((await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("test_gone.py")!.Dynamic, mark => mark.Why.Contains("so all of them run where any they may be given changes: ModuleNotFoundError: No module named 'nowhere_at_all'", StringComparison.Ordinal));

        const string Asking = "import pytest\n\n\n@pytest.fixture\ndef conn():\n    return 1\n\n\n@pytest.fixture\ndef db(conn):\n    return conn\n";
        tree.Write("fixtures/db.py", Asking);
        await tree.SyncAsync();
        Assert.Equal(["python:fixtures.db.conn"], Reached(tree, "python:fixtures.db.db"));

        // The tests of the file that is not collected run where a fixture it may be given changes, as those told theirs do.
        using var kept = new TempDirectory();
        Assert.Equal(["test_gone", "test_known"], Names(await AffectedByAsync(tree, kept, "fixtures/db.py", Asking)));

        tree.Write("conftest.py", $"import nowhere_at_all\n{Conftest}");
        await tree.SyncAsync();
        var lack = (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("test_known.py")!.Lack!.Why;
        Assert.StartsWith("pytest ended with 4: ImportError while loading conftest", lack, StringComparison.Ordinal);
        Assert.EndsWith("No module named 'nowhere_at_all'", lack, StringComparison.Ordinal);

        tree.Write("conftest.py", Conftest);
        await tree.SyncAsync();
        Assert.Null((await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("test_known.py")!.Lack);
        Assert.Equal(["python:fixtures.db.db"], Reached(tree, "python:test_known.test_known"));
    }

    /// <summary>
    /// An agent's worktree is bound by the environment of the main checkout it stands in, into which the project is installed to be
    /// edited, so its packages are named there: what the real mypy, the real pyright and the real pytest read is the worktree's own code
    /// all the same, and nothing is written in that environment. Where the worktree has no such module and the main checkout gives its
    /// own, the project is said lacking, and is bound to nothing of the main checkout's.
    /// </summary>
    [Theory]
    [InlineData("mypy")]
    [InlineData("pyright")]
    public async Task AWorktree_IsBoundByTheMainCheckoutsEnvironment_ToItsOwnCode(string checker)
    {
        var pyright = checker == "pyright" ? PythonTools.Pyright() : null;
        var python = await PythonTools.WithAsync("mypy");
        _ = await PythonTools.WithAsync("pytest");
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string Fixture = "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n";
        Write(kit.Main, ".gitignore", $"{await File.ReadAllTextAsync(Path.Combine(kit.Main, ".gitignore"), token)}\n.venv/\n");
        Write(kit.Main, "src/shop/__init__.py", string.Empty);
        Write(kit.Main, "src/shop/py.typed", string.Empty);
        Write(kit.Main, "src/shop/cart.py", "class Cart:\n    def old(self) -> int:\n        return 1\n");
        Write(kit.Main, "src/shop/fix.py", Fixture);
        Write(kit.Main, "src/shop_more/__init__.py", "def more() -> int:\n    return 1\n");
        Write(kit.Main, "src/shop_more/py.typed", string.Empty);
        var environment = Path.Combine(kit.Main, ".venv");
        Assert.Equal(0, (await PythonTools.Runner.RunAsync(new() { FileName = python, Arguments = ["-m", "venv", "--without-pip", environment] }, token)).ExitCode);
        var packages = OperatingSystem.IsWindows() ? Path.Combine(environment, "Lib", "site-packages") : Path.Combine(Directory.GetDirectories(Path.Combine(environment, "lib"), "python3*").Single(), "site-packages");
        var held = (await PythonTools.Runner.RunAsync(new() { FileName = python, Arguments = ["-c", "import mypy, pytest, os\nfor one in (mypy, pytest): print(os.path.dirname(os.path.dirname(one.__file__)))"] }, token)).StandardOutput.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct();
        await File.WriteAllLinesAsync(Path.Combine(packages, "__editable__.shop.pth"), [.. held, Path.Combine(kit.Main, "src")], token);

        // Where each is told to be; the package itself is the one the line of the .pth file names.
        Write(packages, "mypy/__main__.py", string.Empty);
        Write(packages, "pytest/__main__.py", string.Empty);
        string[] Installed() => [.. Directory.EnumerateFiles(environment, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        var before = Installed();

        var machine = new PythonTools.Machine(null, pyright);
        var graphs = Graphs(kit, machine);
        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test");
        await graphs.SyncAsync(request, token);
        var worktree = await kit.CreateAgentAsync("a1");
        Assert.False(Directory.Exists(Path.Combine(worktree, ".venv")));
        Directory.Delete(Path.Combine(worktree, "src", "shop_more"), recursive: true);
        Write(worktree, "src/shop/cart.py", "class Cart:\n    def new(self) -> int:\n        return 1\n");
        Write(worktree, "tests/conftest.py", "from shop.fix import card\n");
        Write(worktree, "tests/test_cart.py", "from shop.cart import Cart\n\n\ndef test_cart(card):\n    assert Cart().new()\n");
        Write(worktree, "pyproject.toml", "[project]\nname = \"shop\"\n");

        if (pyright is not null)
        {
            Write(worktree, "pyrightconfig.json", "{}\n");
        }

        var its = request with { Worktree = new CodebaseGraphWorktree("a1", worktree) };
        await graphs.SyncAsync(its, token);
        Assert.Equal(["python:src.shop.cart.Cart", "python:src.shop.cart.Cart.new", "python:src.shop.fix.card"], await BoundAsync("tests/test_cart.py"));
        Assert.Equal(before, Installed());

        // A module the worktree does not hold, which the environment gives from the main checkout.
        Write(worktree, "tests/test_more.py", "from shop_more import more\n\n\ndef test_more():\n    assert more()\n");
        await graphs.SyncAsync(its, token);
        using var read = (await graphs.ReadOnlyAsync(kit.Layout, "a1", null, token))!;
        Assert.Contains("code of the checkout at", read.Extract("tests/test_more.py")!.Lack!.Why, StringComparison.Ordinal);
        Assert.Equal(before, Installed());

        async Task<List<string>> BoundAsync(string path)
        {
            using var now = (await graphs.ReadOnlyAsync(kit.Layout, "a1", null, token))!;
            var extract = now.Extract(path)!;
            Assert.Null(extract.Lack);
            return [.. extract.References.SelectMany(reference => reference.Targets ?? []).Where(target => !CodeGraphOutside.Is(target)).Distinct().Order(StringComparer.Ordinal)];
        }

        static void Write(string folder, string path, string text)
        {
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
    }

    /// <summary>
    /// What a change takes away is bound as the checker binds it before the change: a test whose file never changes, which reached a
    /// declaration removed, renamed, given another type or whose file went, is among those the change affects, through a caller of its
    /// own file or not; and the one that reaches a member alike elsewhere is not.
    /// </summary>
    [Theory]
    [InlineData("mypy")]
    [InlineData("pyright")]
    public async Task WhatAChangeTookAway_IsFollowedToTheTestThatReachedIt(string checker)
    {
        const string Cart = "class Card:\n    def lonely(self) -> int:\n        return 1\n\n\nclass Slip:\n    def lonely(self) -> int:\n        return 2\n\n\ndef make() -> Card:\n    return Card()\n";
        using var kept = new TempDirectory();
        using var tree = await TreeAsync(
            checker == "mypy" ? new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null) : new PythonTools.Machine(null, PythonTools.Pyright()),
            [
                ("shop/__init__.py", string.Empty), ("shop/cart.py", Cart),
                ("shop/use.py", "from .cart import make\n\n\ndef used() -> int:\n    return make().lonely()\n"),
                ("alike.py", "class Other:\n    def lonely(self) -> int:\n        return 2\n\n\ndef make() -> Other:\n    return Other()\n"),
                ("test_use.py", "from shop.use import used\n\n\ndef test_used():\n    assert used()\n"),
                ("test_alike.py", "from alike import make\n\n\ndef test_alike():\n    assert make().lonely()\n"),
            ]);
        await tree.SyncAsync();

        foreach (var after in new[]
        {
            Cart[..Cart.IndexOf("\n\ndef make", StringComparison.Ordinal)],
            Cart.Replace("def make", "def build", StringComparison.Ordinal),
            Cart.Replace("-> Card:\n    return Card()", "-> Slip:\n    return Slip()", StringComparison.Ordinal),
            Cart.Replace("    def lonely(self) -> int:\n        return 1\n", "    pass\n", StringComparison.Ordinal),
            null,
        })
        {
            if (after is null)
            {
                File.Delete(Path.Combine(tree.Tree, "shop", "cart.py"));
            }
            else
            {
                tree.Write("shop/cart.py", after);
            }

            await tree.SyncAsync();
            var affected = await AffectedByAsync(tree, kept, "shop/cart.py", after);
            Assert.Equal(["test_used"], Names(affected));
            Assert.Empty(affected.Lacking);
        }
    }

    /// <summary>The graphs of the runs of <paramref name="kit"/>, whose Python <paramref name="machine"/>'s tools bind, in a person's own hands.</summary>
    private static CodebaseGraphService Graphs(OrchestrationKit kit, PythonTools.Machine machine)
    {
        var files = kit.Harness.FileSystem;
        var store = kit.Harness.OrchestrationStore;
        return new CodebaseGraphService(kit.Harness.GitClient, files, store, CodeGraphExtractors.OfThisBuild, new HostPlatform(), new RunningToolDouble(), kit.Harness.Output, TimeProvider.System, new CodeGraphResolvers([new PythonResolver(machine, files, store, () => new PythonInstalls(files, OperatingSystem.IsWindows(), machine))], machine), kit.Harness.GraphToolchains(files));
    }

    /// <summary>
    /// Inside this machine's own isolation the real mypy, or the real pyright, and pytest bind an agent's tree just as they bind a
    /// person's own copy of it with none held: run where a mechanism proves itself.
    /// </summary>
    [Theory]
    [InlineData("mypy")]
    [InlineData("pyright")]
    public async Task InsideTheSystemsOwnIsolation_TheProjectIsBoundAsOutsideIt(string checker)
    {
        var pyright = checker == "pyright" ? PythonTools.Pyright() : null;
        (string Path, string Text)[] project = pyright is null ? Project : [.. Project, ("pyrightconfig.json", "{}\n")];
        var python = await PythonTools.WithAsync("mypy");
        _ = await PythonTools.WithAsync("pytest");
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var files = new IsolatedFiles(kit.Harness.FileSystem);
        var store = new OrchestrationStore(files, kit.Harness.Output);
        var machine = new PythonTools.Machine(python, pyright, RealIsolation.Runner());
        using var toolchains = new GraphToolchains(RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path), files, WindowsDouble.Disks(), new HostPlatform(), kit.Harness.Output, new DssHarness.Core.Orchestration.AgentsWork(kit.Harness.FileSystem, kit.Harness.GitClient, kit.Harness.OrchestrationStore, kit.Harness.Identity));
        var resolver = new PythonResolver(machine, files, store, () => new PythonInstalls(files, OperatingSystem.IsWindows(), machine));
        var graphs = new CodebaseGraphService(kit.Harness.GitClient, files, store, CodeGraphExtractors.OfThisBuild, new HostPlatform(), new RunningToolDouble(), kit.Harness.Output, TimeProvider.System, new CodeGraphResolvers([resolver], machine), toolchains);
        var request = new CodebaseGraphSync(new HarnessLayout(kit.Main, kit.Main), kit.Layout, CodebaseGraphShape.Default, OrchestrationKit.Settings.Root!, false, "test");
        await graphs.SyncAsync(request, token);
        var bound = new List<string>();

        foreach (var (agent, work) in new[] { ("a1", null), ("a2", new GraphAgentsWork(new HarnessConfig { Worktrees = OrchestrationKit.Settings }, new HarnessLayout(kit.Main, kit.Main))) })
        {
            var worktree = await kit.CreateAgentAsync(agent);

            foreach (var (path, text) in project)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(worktree, path))!);
                await File.WriteAllTextAsync(Path.Combine(worktree, path), text, token);
            }

            await graphs.SyncAsync(request with { Worktree = new CodebaseGraphWorktree(agent, worktree), AgentsWork = work }, token);

            using var read = (await graphs.ReadOnlyAsync(kit.Layout, agent, work, token))!;
            Assert.All(project.Where(file => file.Path.EndsWith(".py", StringComparison.Ordinal)), file => Assert.Null(read.Extract(file.Path)!.Lack));
            bound.Add(string.Join('\n', new[] { "src/shop/use.py", "tests/deep/test_deep.py" }.Select(path => System.Text.Json.JsonSerializer.Serialize(read.Extract(path)!, JsonStateFile.LineOptions))));
        }

        Assert.Contains("python:tests.conftest.full", bound[0], StringComparison.Ordinal);
        Assert.Equal(bound[0], bound[1]);
    }

    /// <summary>What both say of the project.</summary>
    private static async Task HoldsAsync(CodebaseGraphTree tree)
    {
        Assert.Equal(
            ["python:src.shop.cart.Card", "python:src.shop.cart.Card.lonely", "python:src.shop.cart.Card.pay", "python:src.shop.cart.Pays", "python:src.shop.cart.Pays.pay", "python:src.shop.cart.make"],
            Reached(tree, "python:src.shop.use.known"));
        Assert.Empty(Reached(tree, "python:src.shop.use.unknown"));
        Assert.Equal([8 + 1, 11], (await DoubtsAsync(tree, "src/shop/use.py")).Where(doubt => doubt.Name == "lonely").Select(doubt => doubt.Line));
        Assert.Contains(tree.Symbols().Edges, edge => (edge.From, edge.To, edge.Kind) == ("python:src.shop.cart.Card.pay", "python:src.shop.cart.Gold.pay", CodeEdgeKinds.Dispatches));
        Assert.Contains("python:src.shop.use.known", Reached(tree, "python:tests.test_use.test_known"));
        Assert.Contains("python:src.shop.use.unknown", Reached(tree, "python:tests.test_use.Cases.test_case"));
    }

    private static async Task<List<(int Line, string Name)>> DoubtsAsync(CodebaseGraphTree tree, string path)
        => [.. (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf(path)!.Dynamic.Where(mark => mark.Kind == MypyBinder.Untyped).Select(mark => (mark.Line, mark.Why.Split(',')[0]))];

    /// <summary>Every declaration an edge leaves <paramref name="from"/> to, but what it stands in the place of and what is held.</summary>
    private static List<string> Reached(CodebaseGraphTree tree, string from)
        => [.. tree.Symbols().Edges.Where(edge => edge.From == from && edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Uses or CodeEdgeKinds.References or CodeEdgeKinds.Instantiates && edge.From == from).Select(edge => edge.To).Distinct().Order(StringComparer.Ordinal)];

    private static async Task<CodebaseGraphTree> TreeAsync(PythonTools.Machine machine, IReadOnlyList<(string Path, string Text)>? project = null)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        foreach (var (path, text) in project ?? Project)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        return tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(machine.Resolver(tree));
    }
}
