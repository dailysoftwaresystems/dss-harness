using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A repository is the same one by whichever path it is given: a language's own tool names a file by the path the system gives it, which is another than the one the tree was given by, and the file is the
/// tree's all the same.
/// </summary>
public sealed class SpelledRootSyncTests
{
    /// <summary>The files, by the language that binds them, and an edit of one that moves a link of another.</summary>
    private static readonly Dictionary<string, (string Path, string Text)[]> Files = new(StringComparer.Ordinal)
    {
        ["typescript"] =
        [
            ("package.json", """{ "name": "app", "type": "module" }"""),
            ("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true }, "include": ["src"] }"""),
            ("tsconfig.checks.json", """{ "extends": "./tsconfig.json", "include": ["checks"] }"""),
            ("checks/unit.ts", "import { Cart } from '../src/cart.js';\nexport function checked() { return new Cart().total(); }\n"),
            ("src/cart.ts", "export class Cart { total() { return 1; } }\nexport class Order { total() { return 2; } }\n"),
            ("src/make.ts", "import { Cart, Order } from './cart.js';\nexport function make() { return new Cart(); }\nexport const kept = Order;\n"),
            ("src/use.ts", "import { make } from './make.js';\nexport function used() { return make().total(); }\n"),
        ],
        ["dart"] =
        [
            ("lib/cart.dart", "class Cart { int total() => 1; }\nclass Order { int total() => 2; }\n"),
            ("lib/make.dart", "import 'cart.dart';\nCart make() => Cart();\n"),
            ("lib/use.dart", "import 'make.dart';\nint used() => make().total();\n"),
        ],
        ["python"] =
        [
            ("cart.py", "class Cart:\n    def total(self) -> int:\n        return 1\n\n\nclass Order:\n    def total(self) -> int:\n        return 2\n"),
            ("make.py", "from cart import Cart, Order\n\nkept = Order\n\n\ndef make() -> Cart:\n    return Cart()\n"),
            ("use.py", "from make import make\n\n\ndef used() -> int:\n    return make().total()\n"),
        ],
    };

    [Theory]
    [InlineData("typescript", "6", "short")]
    [InlineData("typescript", "7", "short")]
    [InlineData("typescript", "6", "link")]
    [InlineData("typescript", "7", "link")]
    [InlineData("dart", "", "short")]
    [InlineData("dart", "", "link")]
    [InlineData("python", "mypy", "short")]
    [InlineData("python", "mypy", "link")]
    [InlineData("python", "pyright", "short")]
    [InlineData("python", "pyright", "link")]
    public async Task ATree_IsBoundAlike_ByWhicheverPathItIsGiven(string language, string tool, string spelling)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Exclude("node_modules/");
        using var beside = new TempDirectory();
        var root = spelling == "short" ? ShortOf(graph.Tree) : LinkTo(graph.Tree);

        if (language == "dart")
        {
            graph.WithDart("shop");
        }
        else if (language == "python")
        {
            var machine = tool == "mypy" ? new PythonTools.Machine(await PythonTools.WithAsync(tool), null) : new PythonTools.Machine(null, PythonTools.Pyright());
            graph.Resolving(machine.Resolver(graph));
            graph.Write(tool == "mypy" ? "mypy.ini" : "pyrightconfig.json", tool == "mypy" ? "[mypy]\n" : "{}\n");
        }
        else
        {
            TypeScriptTrees.InstallIn(graph.Tree, tool);
        }

        foreach (var (path, text) in Files[language])
        {
            graph.Write(path, text);
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        var edges = graph.Symbols().Edges;
        Assert.Contains(edges, edge => edge.To.EndsWith("Cart.total", StringComparison.Ordinal) && edge.From.EndsWith("used", StringComparison.Ordinal));

        graph.GivenAs(root);
        await graph.SyncAsync(rebuild: true);
        Assert.Equal(edges, graph.Symbols().Edges);

        var made = Files[language].Single(file => Path.GetFileNameWithoutExtension(file.Path) == "make");
        graph.Write(made.Path, made.Text.Replace("Cart make", "Order make", StringComparison.Ordinal).Replace("=> Cart()", "=> Order()", StringComparison.Ordinal).Replace("new Cart", "new Order", StringComparison.Ordinal)
            .Replace("-> Cart", "-> Order", StringComparison.Ordinal).Replace("return Cart", "return Order", StringComparison.Ordinal));
        await graph.SyncAsync();
        Assert.Contains(graph.Symbols().Edges, edge => edge.To.EndsWith("Order.total", StringComparison.Ordinal) && edge.From.EndsWith("used", StringComparison.Ordinal));

        string LinkTo(string folder)
        {
            var link = beside.Combine("linked");
            TestLinks.DirectoryLink(link, folder);
            return link;
        }

        static string ShortOf(string folder)
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names a place by a short name.");
            return TestLinks.ShortOf(folder) is { } named && named.Contains('~', StringComparison.Ordinal) ? named : Skipped();
        }

        static string Skipped()
        {
            Assert.Skip("This volume keeps no short names.");
            return string.Empty;
        }
    }
}
