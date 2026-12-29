using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.Configuration;
using DssHarness.Core.Json;

namespace DssHarness.Tests;

/// <summary>What Python's files are bound to by pyright's answers (<see cref="PyrightBinder"/>, <see cref="PyrightServer"/>), and which files it is asked of (<see cref="PythonResolver"/>).</summary>
public sealed class PythonResolverPyrightTests : IDisposable
{
    private const string Cart = "class Pays:\n    def pay(self): ...\n\nclass Card(Pays):\n    def pay(self): ...\n    def lonely(self): ...\n\ndef make(): ...\n";

    private readonly PyrightDouble _pyright = new();

    public void Dispose() => _pyright.Dispose();

    /// <summary>
    /// A reference is linked to what stands at each place pyright says it is declared at - two, of a value of two types - and never by
    /// its name: a member pyright gives no place is none, said at its line, and one declared outside the repository is outside it. What a
    /// base's member is called for goes on to each that stands in its place.
    /// </summary>
    [Fact]
    public async Task AReference_IsLinkedToWhatStandsAtThePlacesPyrightSays()
    {
        using var tree = await TreeAsync(
            ("shop/__init__.py", string.Empty),
            ("shop/cart.py", Cart),
            ("alike.py", "class Other:\n    def lonely(self): ...\n"),
            ("use.py", "import os\nfrom shop.cart import Pays\n\ndef run(pays, value):\n    pays.pay()\n    value.lonely()\n    os.getcwd()\n    Pays()\n"));
        _pyright.Declared["shop/cart.py:3:11"] = ["shop/cart.py:0:6"];
        _pyright.Declared["use.py:4:9"] = ["shop/cart.py:1:8", "shop/cart.py:4:8"];
        _pyright.Declared["use.py:6:7"] = ["../typeshed/stdlib/os/__init__.pyi:9:4"];
        _pyright.Declared["use.py:7:4"] = ["shop/cart.py:0:6"];

        await tree.SyncAsync();

        Assert.Equal(["python:use.run calls python:shop.cart.Card.pay", "python:use.run calls python:shop.cart.Pays.pay", "python:use.run instantiates python:shop.cart.Pays"], Leaving(tree, "python:use.run"));
        var use = (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("use.py")!;
        Assert.Equal([(6, "lonely, bound to nothing: pyright says no place it is declared at")], use.Dynamic.Where(mark => mark.Kind == MypyBinder.Untyped).Select(mark => (mark.Line, mark.Why)));
        Assert.Equal(["outside:os:os.getcwd"], use.References.Single(reference => reference.Name == "getcwd").Targets!);
        Assert.Contains("python:shop.cart.Pays.pay dispatches python:shop.cart.Card.pay", Leaving(tree, "python:shop.cart.Pays.pay"));
        Assert.Contains("python:shop.cart.Card.pay overrides python:shop.cart.Pays.pay", Leaving(tree, "python:shop.cart.Card.pay"));
    }

    /// <summary>After a change pyright is asked of the file that changed and each that reaches it through what it imports, and of no other - nor of one that names nothing to ask of; where none did, it is not started.</summary>
    [Fact]
    public async Task AfterAChange_ItIsAskedOfWhatReachesIt()
    {
        using var tree = await TreeAsync(("a.py", "def f(): ...\nf()\n"), ("a0.py", "x = 1\n"), ("b.py", "import a\na.f()\n"), ("c.py", "import b\nb.g()\n"), ("d.py", "def h(): ...\nh()\n"));
        await tree.SyncAsync();
        Assert.Equal<IEnumerable<string>>(["a.py", "b.py", "c.py", "d.py"], Assert.Single(_pyright.Asked));

        await tree.SyncAsync();
        Assert.Single(_pyright.Asked);

        tree.Write("a.py", "def g(): ...\ng()\n");
        await tree.SyncAsync();
        Assert.Equal(2, _pyright.Asked.Count);
        Assert.Equal<IEnumerable<string>>(["a.py", "b.py", "c.py"], _pyright.Asked[1]);

        // What named a file that went is asked of again.
        File.Delete(Path.Combine(tree.Tree, "b.py"));
        await tree.SyncAsync();
        Assert.Equal<IEnumerable<string>>(["c.py"], _pyright.Asked[2]);
    }

    /// <summary>
    /// The checker a project configures binds it, and none in its place where that one is not there; where it configures both, or
    /// neither, and both are there, mypy does; and pyright where it alone is.
    /// </summary>
    [Theory]
    [InlineData(true, "", "mypy")]
    [InlineData(false, "", "pyright")]
    [InlineData(true, "pyrightconfig.json", "pyright")]
    [InlineData(true, "pyrightconfig.json mypy.ini", "mypy")]
    [InlineData(false, "mypy.ini", "'mypy.ini' configures mypy, and none is installed for it")]
    public async Task TheCheckerAProjectConfigures_BindsIt(bool mypy, string configures, string by)
    {
        using var pyright = new PyrightDouble { WithMypy = mypy };
        using var tree = await TreeAsync([("a.py", "x = 1\n"), .. configures.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(file => (file, file == "mypy.ini" ? "[mypy]\n" : "{}\n"))]);
        _ = tree.Resolving(pyright.Resolver(tree));

        await tree.SyncAsync();

        Assert.Equal((by == "mypy", by == "pyright"), (pyright.RanMypy, pyright.Asked.Count > 0));
        var lack = (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("a.py")!.Lack?.Why;
        Assert.StartsWith(by == "mypy" ? "mypy ended with 2" : by == "pyright" ? string.Empty : by, lack ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// A class built on one outside the repository is a test class where pyright's answers lead from that one to unittest's
    /// <c>TestCase</c>, whatever its name; one named so that comes to none of it is none.
    /// </summary>
    [Fact]
    public async Task ATestClass_IsOneByWhatItsOutsideBaseIsBuiltOn()
    {
        using var outside = new TempDirectory();
        var library = outside.WriteFile("site-packages/lib/__init__.py", "from unittest import TestCase\n\nclass Suite(TestCase): ...\n\nclass FakeTestCase: ...\n");
        var unittest = outside.WriteFile("typeshed/stdlib/unittest/case.pyi", "class TestCase:\n    def run(self): ...\n");
        using var tree = await TreeAsync(("checks.py", "from lib import Suite, FakeTestCase\n\nclass Works(Suite):\n    def test_one(self): ...\n\nclass Fakes(FakeTestCase):\n    def test_two(self): ...\n"));
        string From(string file) => Path.GetRelativePath(tree.Tree, file).Replace('\\', '/');
        _pyright.Declared["checks.py:2:12"] = [$"{From(library)}:2:6"];
        _pyright.Declared["checks.py:5:12"] = [$"{From(library)}:4:6"];
        _pyright.Declared[$"{From(library)}:2:12"] = [$"{From(unittest)}:0:6"];

        await tree.SyncAsync();

        var checks = (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("checks.py")!;
        Assert.Equal([("Works", true), ("Fakes", false)], checks.Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => (node.Name, node.TestBase)));
        Assert.Equal([$"{From(library)}"], _pyright.Asked[0].Skip(1).Distinct());
    }

    /// <summary>
    /// Of a tree that may hold agents' work each checker runs inside the isolation decided for it, which lets it write the tree, the
    /// graph's folder for such files and mypy's caches, and nothing the tool hands it; where one is required and there is none,
    /// neither runs, said.
    /// </summary>
    [Fact]
    public async Task OfATreeOfAgentsWork_EachCheckerRunsInsideTheIsolation()
    {
        using var mypy = new MypyDouble();
        _ = mypy.Of("a", "a.py");
        var mechanism = new PassThroughMechanism();

        foreach (var pyright in new[] { false, true })
        {
            var isolation = TestIsolation.Under(mechanism);
            using var tree = await AgentsAsync(isolation, pyright);
            await tree.SyncAsync();

            Assert.Same(mechanism, Assert.Single(pyright ? _pyright.Started : mypy.Started).Isolation?.Mechanism);
            var writes = Assert.Single(isolation.Executions).WritableRoots;
            Assert.Contains(writes, root => Path.GetFileName(root) == "mypy");
            Assert.DoesNotContain(writes, root => Path.GetFileName(root) == "handed");

            // An agent's own tree is bound over a copy of the first's caches: its children are told of the place those are copied from nowhere.
            var worktree = await tree.WorktreeAsync("a1");
            await File.WriteAllTextAsync(Path.Combine(worktree, "a.py"), "x = 2\n", TestContext.Current.CancellationToken);
            await tree.SyncViewAsync("a1", worktree);
            var first = tree.Run.GraphResolvedDirectory("base");
            var child = (pyright ? _pyright.Started : mypy.Started)[^1];
            Assert.DoesNotContain(isolation.Executions[^1].WritableRoots, root => root.StartsWith(first, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(child.Arguments.Concat(child.Environment.Values).Append(pyright ? null : await File.ReadAllTextAsync(child.Arguments[^1][1..], TestContext.Current.CancellationToken)), word => word?.Contains(first, StringComparison.OrdinalIgnoreCase) == true);

            using var none = await AgentsAsync(TestIsolation.UnavailableToExecutions("no sandbox is here", "install one"), pyright);
            await none.SyncAsync();
            Assert.Equal(2, (pyright ? _pyright.Started : mypy.Started).Count);
            Assert.Contains("no sandbox is here", (await CodebaseGraphToolTests.QueriesAsync(none)).ExtractOf("a.py")!.Lack!.Why, StringComparison.Ordinal);
        }

        async Task<CodebaseGraphTree> AgentsAsync(TestIsolation isolation, bool pyright)
        {
            var tree = await CodebaseGraphTree.CreateAsync();
            tree.Isolation = isolation;
            tree.AgentsWork = new GraphAgentsWork(new HarnessConfig(), tree.Layout);
            tree.Write("a.py", "x = 1\n");
            await tree.CommitAsync();
            return tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(pyright ? _pyright.Resolver(tree) : mypy.Resolver(tree));
        }
    }

    /// <summary>A pyright that breaks binds nothing of its project, said with its own words; the project is bound at the first sync it answers.</summary>
    [Fact]
    public async Task APyrightThatBreaks_IsSaid()
    {
        using var tree = await TreeAsync(("a.py", "def f(): ...\ndef g():\n    f()\n"));
        _pyright.Declared["a.py:2:4"] = ["a.py:0:4"];
        _pyright.Ends = true;
        await tree.SyncAsync();
        Assert.Contains("it broke", (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("a.py")!.Lack!.Why, StringComparison.Ordinal);

        _pyright.Ends = false;
        await tree.SyncAsync();
        Assert.Equal(["python:a.g calls python:a.f"], Leaving(tree, "python:a.g"));
    }

    /// <summary>
    /// A pyright that breaks off at a question after others it answered costs the project it was asked of alone: each file of that one lacks its binding, with why, the sync names it, another project
    /// stands, and the next sync binds it as a whole build does. Red where the other project is let go with it, and where nothing says it.
    /// </summary>
    [Fact]
    public async Task APyrightThatBreaksOff_CostsItsProjectAlone_AndIsSaid()
    {
        const string Text = "def f(): ...\ndef g():\n    f()\n    f()\n";
        using var tree = await TreeAsync(("one/pyproject.toml", "[tool.pyright]\n"), ("one/a.py", Text), ("two/pyproject.toml", "[tool.pyright]\n"), ("two/b.py", Text));

        // Each project's server runs in its folder, by which its files are named here.
        foreach (var at in new[] { "a.py", "b.py" })
        {
            _pyright.Declared[$"{at}:2:4"] = _pyright.Declared[$"{at}:3:4"] = [$"{at}:0:4"];
        }

        _pyright.BreaksAt = "a.py:3:4";

        var synced = await tree.SyncAsync();

        // That each project is read from nothing is said beside it.
        var said = Assert.Single(synced.Notes, note => note.Contains("pyright failed", StringComparison.Ordinal));
        Assert.Contains("pyright failed as it was asked of 'one', and each file of it is bound to nothing until the next sync asks again: ", said, StringComparison.Ordinal);
        Assert.Contains("the pipe is closed", said, StringComparison.Ordinal);
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.StartsWith("pyright failed: ", queries.ExtractOf("one/a.py")!.Lack!.Why, StringComparison.Ordinal);
        Assert.Null(queries.ExtractOf("two/b.py")!.Lack);
        Assert.Equal([3, 4], Calls("two/b.py"));

        _pyright.BreaksAt = null;
        Assert.DoesNotContain((await tree.SyncAsync()).Notes, note => note.Contains("failed", StringComparison.Ordinal));
        Assert.Equal([3, 4], Calls("one/a.py"));
        await TypeScriptEndsTests.AsAWholeBuildAsync(tree);

        IEnumerable<int> Calls(string file) => tree.Symbols().Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.From.EndsWith(".g", StringComparison.Ordinal) && edge.From.Contains(Path.GetFileNameWithoutExtension(file) + ".", StringComparison.Ordinal)).Select(edge => edge.Line).Order();
    }

    /// <summary>
    /// What a disk takes no more of costs no file its binding: the older record goes, with its journal, the sync says why, and the next has every project asked again. Red where the language is let go for
    /// it, and where the older record is gone on from.
    /// </summary>
    [Fact]
    public async Task ARecordTheDiskDoesNotTake_IsTakenOut_AndSaid()
    {
        using var tree = await TreeAsync(("a.py", "def f(): ...\ndef g():\n    f()\n"));
        var full = new FullDisk(tree.Harness.FileSystem, "python.json");
        tree.Resolving(_pyright.Resolver(tree, new(full, tree.Output)));
        _pyright.Declared["a.py:2:4"] = ["a.py:0:4"];
        full.IsFull = true;

        var synced = await tree.SyncAsync();

        Assert.True(full.Refused > 0);
        Assert.Contains($"what Python was bound from could not be kept, so the next sync binds all of it again: {FullDisk.Why}", Assert.Single(synced.Notes, note => note.Contains("could not be kept", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Equal(["python:a.g calls python:a.f"], Leaving(tree, "python:a.g"));
        Assert.Empty(full.Standing(tree.Run.GraphDirectory));

        full.IsFull = false;
        tree.Write("a.py", "def f(): ...\ndef g():\n    f()\n\n");
        Assert.DoesNotContain((await tree.SyncAsync()).Notes, note => note.Contains("could not be kept", StringComparison.Ordinal));
        Assert.Single(full.Standing(tree.Run.GraphDirectory));
        Assert.Equal(["python:a.g calls python:a.f"], Leaving(tree, "python:a.g"));
    }

    /// <summary>An answer in a shape not known is refused whole, and none is no place.</summary>
    [Theory]
    [InlineData("null", "")]
    [InlineData("[]", "")]
    [InlineData("""{"uri": "file:///c%3A/a%20b.py", "range": {"start": {"line": 1, "character": 2}}}""", "1:2")]
    [InlineData("""[{"uri": "file:///a.py", "range": {"start": {"line": 1, "character": 2}}}, {"targetUri": "file:///a.py"}]""", null)]
    [InlineData("""[{"uri": "https://a.py", "range": {"start": {"line": 1, "character": 2}}}]""", null)]
    [InlineData("""[{"uri": "file:///a.py", "range": {"start": {"line": -1, "character": 2}}}]""", null)]
    public void AnAnswerInAnotherShape_IsRefused(string answer, string? places)
    {
        var document = JsonDepth.ParseDocument(answer);

        if (places is null)
        {
            Assert.Throws<ToolServerException>(() => PyrightServer.Read(document.RootElement).ToList());
        }
        else
        {
            Assert.Equal(places, string.Join(' ', PyrightServer.Read(document.RootElement).Select(place => $"{place.Line}:{place.Character}")));
        }
    }

    /// <summary>What stands outside the repository is named by its package and its module, wherever that is installed.</summary>
    [Theory]
    [InlineData("C:\\env\\Lib\\site-packages\\requests\\api.py", "outside:requests:requests.api.get")]
    [InlineData("/env/lib/python3.14/site-packages/requests/__init__.py", "outside:requests:requests.get")]
    [InlineData("/node_modules/pyright/dist/typeshed/stdlib/os/__init__.pyi", "outside:os:os.get")]
    [InlineData("/node_modules/pyright/dist/typeshed/stubs/requests-mock/mocker.pyi", "outside:mocker:mocker.get")]
    [InlineData("/somewhere/lib.py", null)]
    public void WhatIsOutside_IsNamedByItsModule(string file, string? id) => Assert.Equal(id, PyrightBinder.OutsideOf(file.Replace('\\', Path.DirectorySeparatorChar), "get"));

    /// <summary>A class's members are looked for in Python's own order of its bases; where they have none together, in none; and the work is one for each class of a line.</summary>
    [Fact]
    public void AClassesOrder_IsPythonsOwn()
    {
        var bases = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["O"] = [], ["A"] = ["O"], ["B"] = ["O"], ["C"] = ["A", "B"], ["D"] = ["B", "A"], ["E"] = ["C", "D"], ["Round"] = ["Trip"], ["Trip"] = ["Round"],
        };
        var functions = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["O"] = ["f", "__init__"], ["A"] = ["f"], ["B"] = ["f", "g"], ["C"] = ["__init__"] };
        var orders = new PythonOrders(type => bases[type], type => (functions.GetValueOrDefault(type) ?? []).ToDictionary(name => name, name => $"{type}.{name}", StringComparer.Ordinal));

        Assert.Equal(["C", "A", "B", "O"], orders.OrderOf("C"));
        Assert.Equal(["E"], orders.OrderOf("E"));
        Assert.Equal("Round", orders.OrderOf("Round")[0]);
        Assert.Equal(("A.f", "B.g", "C.__init__", null), (orders.FirstOf("C", "f", past: true), orders.FirstOf("C", "g", past: false), orders.FirstOf("C", "__init__", past: false), orders.FirstOf("C", "h", past: false)));
        orders.Tell([("A", "f", true), ("C", "g", true), ("Round", "f", true), ("Round", "f", false)]);
        Assert.Equal(("O.f", "B.g", null), (orders.FirstOf("A", "f", past: true), orders.FirstOf("C", "g", past: true), orders.FirstOf("Round", "f", past: false)));
        Assert.Equal([("O.f", "A.f")], orders.Answering("A"));
        Assert.Equal([("B.f", "A.f"), ("O.f", "B.f")], orders.Answering("C"));
    }

    /// <summary>
    /// A line of classes, each built on the one before it, is told every member that stands before one of it, and the constructor
    /// its last makes, in a step for each class, however long it is: the exception to the linear rule the owner named (2026-12-25) is of
    /// classes of several bases alone.
    /// </summary>
    [Fact]
    public void ALineOfClasses_IsToldInAStepForEach()
        => LinearWork.HoldsAtAnySize(size =>
        {
            var bases = Enumerable.Range(0, size).ToDictionary(at => $"c{at}", at => at == 0 ? (IReadOnlyList<string>)[] : [$"c{at - 1}"], StringComparer.Ordinal);
            var functions = Enumerable.Range(0, size).ToDictionary(at => $"c{at}", at => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal) { ["all"] = $"c{at}.all", [$"own{at}"] = $"c{at}.own", ["__init__"] = $"c{at}.init" }.Where(function => at == 0 || function.Key != "__init__").ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);

            return () =>
            {
                var orders = new PythonOrders(type => bases[type], type => functions[type]);
                orders.Tell(functions.SelectMany(type => type.Value.Keys.Select(name => (type.Key, name, true))).Append(($"c{size - 1}", "__init__", false)));
                Assert.Equal(("c0.init", null), (orders.FirstOf($"c{size - 1}", "__init__", past: false), orders.FirstOf($"c{size - 1}", $"own{size - 1}", past: true)));
                Assert.Equal(size - 1, functions.Keys.Sum(type => orders.Answering(type).Count()));
            };
        });

    private async Task<CodebaseGraphTree> TreeAsync(params (string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        return tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(_pyright.Resolver(tree));
    }

    private static List<string> Leaving(CodebaseGraphTree tree, string from) => [.. tree.Symbols().Edges.Where(edge => edge.From == from).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Distinct().Order(StringComparer.Ordinal)];
}
