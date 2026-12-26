using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A repository is the same one by whichever path it is given: a language's own tool names a file by the path the system gives it, which is another than the one the tree was given by, and the file is the
/// tree's all the same.
/// </summary>
public sealed class SpelledRootSyncTests
{
    /// <summary>The framework this process runs on, whose targeting packs the machine's SDK holds; before <see cref="Files"/>, which are written with it.</summary>
    private static readonly string Framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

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
        ["vue"] =
        [
            ("package.json", """{ "name": "app", "type": "module" }"""),
            ("tsconfig.json", VueResolverTests.Configuration),
            ("src/cart.ts", "export class Cart { total() { return 1; } }\nexport class Order { total() { return 2; } }\n"),
            ("src/make.ts", "import { Cart, Order } from './cart';\nexport function make() { return new Cart(); }\nexport const kept = Order;\n"),
            ("src/Use.vue", "<script setup lang=\"ts\">\nimport { make } from './make';\nfunction used() { return make().total(); }\n</script>\n<template><b @click=\"used()\">{{ make().total() }}</b></template>\n"),
            ("src/Page.vue", "<script setup lang=\"ts\">\nimport Use from './Use.vue';\n</script>\n<template><Use /></template>\n"),
        ],
        ["php"] =
        [
            ("composer.json", """{ "name": "acme/shop", "autoload": { "psr-4": { "Shop\\\\": "src/" } } }"""),
            ("src/Cart.php", "<?php\nnamespace Shop;\nclass Cart { public function total(): int { return 1; } }\n"),
            ("src/Order.php", "<?php\nnamespace Shop;\nclass Order { public function total(): int { return 2; } }\n"),
            ("src/make.php", "<?php\nnamespace Shop;\nfunction make(): Cart { return new Cart(); }\n"),
            ("src/use.php", "<?php\nnamespace Shop;\nrequire_once __DIR__ . '/make.php';\nfunction used(): int { return make()->total(); }\n"),
        ],
        // Bound by the machine's own build tool, what names a file to it above the tree's root beside: a Razor file's C# names the file by its own path, and a project writes where the folder's properties say.
        ["csharp"] =
        [
            ("Directory.Build.props", "<Project><PropertyGroup><ImplicitUsings>enable</ImplicitUsings><PathMap>$(MSBuildThisFileDirectory)=/_/</PathMap></PropertyGroup></Project>\n"),
            ("Lib/Lib.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{Framework}</TargetFramework></PropertyGroup></Project>\n"),
            ("Lib/Cart.cs", "namespace Lib;\npublic class Cart { public int total() => 1; }\npublic class Order { public int total() => 2; }\n"),
            ("Lib/Make.cs", "namespace Lib;\npublic static class Makes { public static Cart make() => new Cart(); public static Order Kept = new(); }\n"),
            ("App/App.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk.Razor\"><PropertyGroup><TargetFramework>{Framework}</TargetFramework></PropertyGroup><ItemGroup><FrameworkReference Include=\"Microsoft.AspNetCore.App\" /><ProjectReference Include=\"../Lib/Lib.csproj\" /></ItemGroup></Project>\n"),
            ("App/Page.razor", "<Part Size=\"3\" />\n<p>@used()</p>\n@code {\n    public int used() => Lib.Makes.make().total();\n}\n"),
            ("App/Part.razor", "<b>@Size</b>\n@code { [Microsoft.AspNetCore.Components.Parameter] public int Size { get; set; } }\n"),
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
    [InlineData("csharp", "", "short")]
    [InlineData("csharp", "", "link")]
    [InlineData("csharp", "whole", "link")]
    [InlineData("typescript", "6", "short")]
    [InlineData("typescript", "7", "short")]
    [InlineData("typescript", "6", "link")]
    [InlineData("typescript", "7", "link")]
    [InlineData("vue", "", "short")]
    [InlineData("vue", "", "link")]
    [InlineData("php", "", "short")]
    [InlineData("php", "", "link")]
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
        var own = graph.Tree;
        var root = spelling == "short" ? ShortOf(graph.Tree) : LinkTo(graph.Tree);

        if (language == "dart")
        {
            graph.WithDart("shop");
        }
        else if (language == "csharp")
        {
            graph.Exclude("obj/");
            graph.WithBuildTool();

            // A build that makes its paths whole itself, as a target does from where the system says the project's folder is.
            if (tool == "whole")
            {
                graph.Write("Directory.Build.targets", """
                    <Project>
                      <Target Name="WholePaths" BeforeTargets="GenerateMSBuildEditorConfigFileCore">
                        <ItemGroup>
                          <WholeFile Include="$([System.IO.Path]::GetFullPath('%(AdditionalFiles.Identity)'))" TargetPath="%(AdditionalFiles.TargetPath)" Condition="'%(AdditionalFiles.Identity)' != ''" />
                          <AdditionalFiles Remove="@(AdditionalFiles)" />
                          <AdditionalFiles Include="@(WholeFile)" />
                        </ItemGroup>
                      </Target>
                    </Project>
                    """);
            }
        }
        else if (language == "python")
        {
            var machine = tool == "mypy" ? new PythonTools.Machine(await PythonTools.WithAsync(tool), null) : new PythonTools.Machine(null, PythonTools.Pyright());
            graph.Resolving(machine.Resolver(graph));
            graph.Write(tool == "mypy" ? "mypy.ini" : "pyrightconfig.json", tool == "mypy" ? "[mypy]\n" : "{}\n");
        }
        else if (language == "vue")
        {
            TypeScriptTrees.InstallVueIn(graph.Tree);
        }
        else if (language == "typescript")
        {
            TypeScriptTrees.InstallIn(graph.Tree, tool);
        }

        foreach (var (path, text) in Files[language])
        {
            // Such a build says where it writes by whole paths too, and a project that uses another finds it there.
            graph.Write(path, tool == "whole" ? text.Replace("<PathMap>", "<BaseOutputPath>$([System.IO.Path]::GetFullPath('out'))/</BaseOutputPath><PathMap>", StringComparison.Ordinal) : text);
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        var edges = graph.Symbols().Edges;
        Assert.Contains(edges, edge => Links(edge, "used", "Cart.total"));

        graph.GivenAs(root);
        await graph.SyncAsync(rebuild: true);
        var read = (await graph.ReadOnlyAsync())!;
        Assert.Empty(Files[language].SelectMany(file => read.Extract(file.Path)?.Dynamic ?? []).Where(mark => mark.Kind == CodeGraphResolverMarks.Unbound).Select(mark => mark.Why));
        var now = graph.Symbols().Edges;

        if (!edges.SequenceEqual(now))
        {
            Assert.Fail(string.Join('\n', edges.Except(now).Select(edge => $"no more: {edge}").Concat(now.Except(edges).Select(edge => $"come: {edge}"))));
        }

        var made = Files[language].Single(file => string.Equals(Path.GetFileNameWithoutExtension(file.Path), "make", StringComparison.OrdinalIgnoreCase));
        graph.Write(made.Path, made.Text.Replace("Cart make", "Order make", StringComparison.Ordinal).Replace("=> Cart()", "=> Order()", StringComparison.Ordinal).Replace("new Cart", "new Order", StringComparison.Ordinal)
            .Replace("-> Cart", "-> Order", StringComparison.Ordinal).Replace("): Cart", "): Order", StringComparison.Ordinal).Replace("return Cart", "return Order", StringComparison.Ordinal));
        await graph.SyncAsync();

        // And back by its own path, what was kept by the other read there.
        Assert.Contains(graph.Symbols().Edges, edge => Links(edge, "used", "Order.total"));
        graph.GivenAs(own);
        graph.Write(made.Path, made.Text);
        await graph.SyncAsync();
        Assert.Equal(edges, graph.Symbols().Edges);

        // A Razor file's own names are links by any path: its page uses the part it holds.
        if (language == "csharp")
        {
            Assert.Contains(graph.Symbols().Edges, edge => Links(edge, "App.Page", "App.Part"));
        }

        // A C# method's key says its parameters too, and these take none.
        static bool Links(CodeEdge edge, string from, string to)
            => edge.From.Replace("()", string.Empty, StringComparison.Ordinal).EndsWith(from, StringComparison.Ordinal) && edge.To.Replace("()", string.Empty, StringComparison.Ordinal).EndsWith(to, StringComparison.Ordinal);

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
