using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// Syncs of a repository of TypeScript and JavaScript that follow one another, through the graph's service and a real compiler
/// (<see cref="TypeScriptTrees.InstallIn"/>): what a file no change touched is linked to follows what it uses, and each sync leaves the graph a
/// whole build of the same tree makes.
/// </summary>
public sealed class TypeScriptSyncTests
{
    private const string Use = "typescript:src/use.ts.used";
    private const string Script = "javascript:src/plain.js.plain";

    /// <summary>
    /// What a file uses without importing it is followed as an import is: the type a comment of JavaScript names in another module, and what a file declares in
    /// another module's name or to the program, given by a later sync, moved to another file, and gone.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task EachSync_FollowsWhatNoImportNames(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "allowJs": true }, "include": ["src"] }""");
        graph.Write("src/cart.ts", "export class Cart { add() { return 1; } }\n");
        graph.Write("src/base.ts", "export class Base { }\n");
        graph.Write("src/plain.js", "/** @param {import('./cart.js').Cart} cart */\nexport function plain(cart) { return cart.add(); }\n");
        graph.Write("src/use.ts", "import { Cart } from './cart.js';\nexport function used() { return new Cart().total(); }\nexport function told() { return everywhere(); }\n");
        await graph.CommitAsync();

        await graph.SyncAsync();
        Unlacking(graph);
        Assert.Equal(["typescript:src/cart.ts.Cart.add"], Called(Script));
        Assert.Empty(Called(Use));

        // The member moves to a base another file declares.
        graph.Write("src/base.ts", "export class Base { add() { return 1; } }\n");
        graph.Write("src/cart.ts", "import { Base } from './base.js';\nexport class Cart extends Base { }\n");
        await SyncedAsync();
        Assert.Equal(["typescript:src/base.ts.Base.add"], Called(Script));

        // A module declares in another's name and to the program: what uses either names neither.
        graph.Write("src/more.ts", "import './cart.js';\ndeclare module './cart.js' { interface Cart { total(): number } }\ndeclare global { function everywhere(): number }\n");
        await SyncedAsync();
        Assert.Single(Called(Use));
        Assert.Single(Called("typescript:src/use.ts.told"));

        File.Delete(Path.Combine(graph.Tree, "src", "more.ts"));
        graph.Write("src/moved.ts", "import './cart.js';\ndeclare module './cart.js' { interface Cart { total(): number } }\n");
        await SyncedAsync();
        Assert.Single(Called(Use));
        Assert.Empty(Called("typescript:src/use.ts.told"));

        string[] Called(string from) => CalledIn(graph, from);
        Task SyncedAsync() => SettledAsync(graph);
    }

    /// <summary>
    /// A project whose file imports a package nobody built is lacking, and one that imports a file of it is not, whichever compiler binds each: a change behind the package runs the
    /// tests of both, and one of the bound project's own what its links say and no more.
    /// </summary>
    [Theory]
    [InlineData("7", "7")]
    [InlineData("7", "6")]
    public async Task APackageNobodyBuilt_CostsWhatIsBuiltOnIt_AndNoChangeBesideIt(string tool, string app)
    {
        const string Runner = "declare function it(name: string, run: () => void): void;\n";
        const string Configuration = """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true } }""";
        const string Module = """{ "type": "module" }""";
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, app);
        TypeScriptTrees.InstallIn(Path.Combine(graph.Tree, "tool"), tool);
        graph.Exclude("node_modules/");
        graph.Write("old/package.json", """{ "name": "@acme/old", "type": "module", "types": "./dist/index.d.ts" }""");
        graph.Write("old/src/gone.ts", "export function gone() { return 1; }\n");
        graph.Write("old/tsconfig.json", Configuration);
        graph.Write("tool/package.json", Module);
        graph.Write("tool/tsconfig.json", Configuration);
        graph.Write("tool/runner.d.ts", Runner);
        graph.Write("tool/use.ts", "import { gone } from '@acme/old';\nexport function used() { return gone(); }\n");
        graph.Write("tool/use.test.ts", "import { used } from './use.js';\nit('uses', () => { used(); });\n");
        graph.Write("app/package.json", Module);
        graph.Write("app/tsconfig.json", Configuration);
        graph.Write("app/runner.d.ts", Runner);
        graph.Write("app/leaf.ts", "export function leaf() { return 1; }\n");
        graph.Write("app/leaf.test.ts", "import { leaf } from './leaf.js';\nit('is a leaf', () => { leaf(); });\n");
        graph.Write("app/run.test.ts", "import { used } from '../tool/use.js';\nit('runs', () => { used(); });\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Write("app/leaf.ts", "export function leaf() { return 2; }\n");
        var leaf = (await OlderSideTests.AskAsync(graph, "app/leaf.ts")).Answer;
        Assert.Empty(leaf.Lacking);
        Assert.Equal(["app/leaf.test.ts.'is a leaf'"], leaf.Tests.Select(reached => reached.Test.Qualified));

        graph.Write("old/src/gone.ts", "export function gone() { return 2; }\n");
        var gone = (await OlderSideTests.AskAsync(graph, "old/src/gone.ts")).Answer;
        Assert.Contains("'tool/use.ts' imports '@acme/old'", Assert.Single(gone.Lacking).Why, StringComparison.Ordinal);
        Assert.Equal(["app/leaf.test.ts.'is a leaf'", "app/run.test.ts.'runs'", "tool/use.test.ts.'uses'"], gone.Tests.Select(reached => reached.Test.Qualified).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The first view of a tree with nothing changed asks the compiler nothing, for its graph is made from the main checkout's; a change of one of its files asks that one and
    /// what imports it, in this process and in another; and each time it is bound as one asked of every file is - a workspace's package, linked in the main checkout, by the
    /// tree's own copy of it, through a file not asked too.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AViewOfAnUnchangedTree_AsksNoFile_AndOneChange_ThatAndItsImporters(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        File.WriteAllText(Path.Combine(graph.Tree, "node_modules", ".modules.yaml"), "{\n  \"hoist\": true,\n  \"storeDir\": \"here\"\n}\n");
        Directory.CreateDirectory(Path.Combine(graph.Tree, "node_modules", "@acme"));
        graph.Exclude("node_modules", "worktrees/");
        graph.Write("package.json", """{ "name": "shop", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true }, "include": ["src"] }""");
        graph.Write("packages/core/package.json", """{ "name": "@acme/core", "type": "module", "exports": "./src/core.ts" }""");
        graph.Write("packages/core/tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [] } }""");
        graph.Write("packages/core/src/core.ts", "export class Core { private kept = 1; size() { return this.kept; } }\n");
        graph.Write("src/held.ts", "import { Core } from '@acme/core';\nexport function held() { return new Core(); }\n");
        graph.Write("src/use.ts", "import { held } from './held.js';\nexport function use() { return held().size(); }\n");
        graph.Write("src/apart.ts", "export function apart() { return 1; }\n");
        TestLinks.DirectoryLink(Path.Combine(graph.Tree, "node_modules", "@acme", "core"), Path.Combine(graph.Tree, "packages", "core"));
        await graph.CommitAsync();
        await graph.SyncAsync();
        Unlacking(graph);
        var starts = heard.Starts;
        Assert.Equal(["apart.ts", "core.ts", "held.ts", "use.ts"], heard.Opened());

        await graph.RunGitAsync("worktree", "add", "--detach", "worktrees/a");
        var tree = Path.Combine(graph.Tree, "worktrees", "a");
        await graph.SyncViewAsync("a", tree);
        Assert.Equal(starts, heard.Starts);

        await File.WriteAllTextAsync(Path.Combine(tree, "src", "use.ts"), "import { held } from './held.js';\nexport function use() { return held().size() + 1; }\n", TestContext.Current.CancellationToken);
        await graph.SyncViewAsync("a", tree);
        Assert.DoesNotContain("apart.ts", heard.Opened());
        await AsWholeAsync();

        // Another process holds nothing but the records.
        graph.Restarted();
        await File.WriteAllTextAsync(Path.Combine(tree, "packages", "core", "src", "core.ts"), "export class Core { private kept = 2; size() { return this.kept; } more() { return 1; } }\n", TestContext.Current.CancellationToken);
        heard.Opened();
        await graph.SyncViewAsync("a", tree);
        var opened = heard.Opened();
        Assert.DoesNotContain("apart.ts", opened);
        Assert.Contains("use.ts", opened);
        await AsWholeAsync();

        async Task AsWholeAsync()
        {
            var bound = Extracts();
            Unlacking(graph);
            await graph.Service.SyncAsync(graph.Request("a", tree, rebuild: true), TestContext.Current.CancellationToken);
            Assert.Equal(Extracts(), bound);
        }

        Dictionary<string, string?> Extracts()
        {
            var view = graph.Store.ReadGraphView(graph.Run, "a")!.Files;
            return graph.Manifest().Files.Select(file => file.Key).Order(StringComparer.Ordinal).ToDictionary(path => path, path => (view.GetValueOrDefault(path) ?? graph.Manifest().Files[path])?.Extract, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// A view is bound by the generated files of its own tree, which git ignores, and never by the main checkout's: one it holds otherwise, one the main checkout has none of, one it has none
    /// of itself, and one written again later, each asking what names it and what reaches that, and no other.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AView_IsBoundByItsOwnGeneratedFiles(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/", "worktrees/", "gen/");
        graph.Write("package.json", """{ "name": "shop", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true }, "include": ["src"] }""");
        graph.Write("src/cart.ts", "export class Cart { total() { return 1; } }\nexport class Order { total() { return 2; } }\n");
        graph.Write("src/use.ts", "import { load } from './gen/api.js';\nexport function used() { return load().total(); }\n");
        graph.Write("src/later.ts", "import { load } from './gen/later.js';\nexport function later() { return load().total(); }\n");
        graph.Write("src/none.ts", "import { load } from './gen/none.js';\nexport function none() { return load().total(); }\n");
        graph.Write("src/apart.ts", "export function apart() { return 1; }\n");
        graph.Write("src/given.ts", "import { load } from './gen/index.js';\nexport function given() { return load().total(); }\n");
        graph.Write("README.md", "# Shop\n");
        Generate(graph.Tree, "operations", "Cart");
        Give(graph.Tree);
        Generate(graph.Tree, "api", "Cart");
        Generate(graph.Tree, "none", "Cart");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Unlacking(graph);

        await graph.RunGitAsync("worktree", "add", "--detach", "worktrees/a");
        var tree = Path.Combine(graph.Tree, "worktrees", "a");
        Generate(tree, "api", "Order");
        Generate(tree, "later", "Order");
        Generate(tree, "operations", "Order");
        Give(tree);
        await File.WriteAllTextAsync(Path.Combine(tree, "README.md"), "# The shop\n", TestContext.Current.CancellationToken);
        heard.Opened();
        await graph.SyncViewAsync("a", tree);
        Assert.Equal(["given.ts", "later.ts", "none.ts", "use.ts"], Asked());
        Assert.Equal(["typescript:src/cart.ts.Order.total"], Called("src/given.ts", "given"));
        Assert.Equal(["typescript:src/cart.ts.Order.total"], Called("src/use.ts", "used"));
        Assert.Equal(["typescript:src/cart.ts.Order.total"], Called("src/later.ts", "later"));
        Assert.Empty(Called("src/none.ts", "none"));

        graph.Restarted();
        Generate(tree, "api", "Cart");
        await File.WriteAllTextAsync(Path.Combine(tree, "README.md"), "# A shop\n", TestContext.Current.CancellationToken);
        await graph.SyncViewAsync("a", tree);
        Assert.Equal(["use.ts"], Asked());
        Assert.Equal(["typescript:src/cart.ts.Cart.total"], Called("src/use.ts", "used"));

        Assert.Equal(["typescript:src/cart.ts.Order.total"], Called("src/later.ts", "later"));

        // The file behind another is written again; the one that gives it on stands as it did.
        Generate(tree, "operations", "Cart");
        await graph.SyncViewAsync("a", tree);
        Assert.Equal(["given.ts"], Asked());
        Assert.Equal(["typescript:src/cart.ts.Cart.total"], Called("src/given.ts", "given"));

        await graph.SyncViewAsync("a", tree);
        Assert.Empty(heard.Opened());

        // The generated files opened to be gone behind are none of the graph's.
        string[] Asked() => [.. heard.Opened().Where(file => file is not ("api.ts" or "later.ts" or "operations.ts" or "index.ts") || file == "later.ts")];

        static void Give(string root) => File.WriteAllText(Path.Combine(root, "src", "gen", "index.ts"), "export * from './operations.js';\n");

        static void Generate(string root, string name, string type)
        {
            Directory.CreateDirectory(Path.Combine(root, "src", "gen"));
            File.WriteAllText(Path.Combine(root, "src", "gen", $"{name}.ts"), $"import {{ {type} }} from '../cart.js';\nexport function load() {{ return new {type}(); }}\n");
        }

        string[] Called(string path, string function) => ViewCalled(graph, path, function, "total");
    }

    /// <summary>What the function <paramref name="function"/> of the file at <paramref name="path"/> calls by <paramref name="name"/>, as the view of the agent's tree holds it.</summary>
    private static string[] ViewCalled(CodebaseGraphTree graph, string path, string function, string name)
            => [.. graph.Store.ReadGraphExtract(graph.Run.GraphExtractFile((graph.Store.ReadGraphView(graph.Run, "a")!.Files.GetValueOrDefault(path) ?? graph.Manifest().Files[path]).Extract!), out _, out _)!.Extract.References
                .Where(reference => reference.Kind == CodeEdgeKinds.Calls && reference.From.Whole().EndsWith(function, StringComparison.Ordinal) && reference.Name == name).SelectMany(reference => reference.Targets ?? [])];

    /// <summary>
    /// A file git ignores that comes is found by whoever may name it, and by no other: one an alias of the configuration names, one a name finds before the file it found, and one that declares to
    /// every file, which is followed when it is written again too.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AnIgnoredFileThatComes_IsFoundByWhoMayNameIt(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/", "gen/", "imports.d.ts", "ambient.d.ts", "stub.ts");
        graph.Write("package.json", """{ "name": "shop", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "preserve", "types": [], "strict": true, "paths": { "@/*": ["./src/*"] } }, "include": ["src"] }""");
        graph.Write("src/cart.ts", "export class Cart { total() { return 1; } }\nexport class Order { total() { return 2; } }\n");
        graph.Write("src/alias.ts", "import { load } from '@/gen/api';\nexport function alias() { return load().total(); }\n");
        graph.Write("src/stub.d.ts", "import { Cart } from './cart';\nexport declare function load(): Cart;\n");
        graph.Write("src/first.ts", "import { load } from './stub';\nexport function first() { return load().total(); }\n");
        graph.Write("src/auto.ts", "export function auto() { return useCart().total(); }\n");
        graph.Write("src/more.ts", "export function more() { return useOrder().total(); }\n");
        graph.Write("src/legacy.ts", "import { load } from 'legacy';\nexport function legacy() { return load().total(); }\n");
        graph.Write("src/member.ts", "export function member(held: Held) { return held.cart.total(); }\n");
        graph.Write("src/held.d.ts", "interface Held { size: number; }\n");
        graph.Write("src/apart.ts", "export function apart() { return 1; }\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Unlacking(graph);
        Assert.Contains("typescript:src/cart.ts.Cart.total", CalledIn(graph, "typescript:src/first.ts.first"));
        heard.Opened();

        await ComesAsync("gen/api.ts", "import { Order } from '../cart';\nexport function load() { return new Order(); }\n", "alias", "Order");
        await ComesAsync("stub.ts", "import { Order } from './cart';\nexport function load() { return new Order(); }\n", "first", "Order");
        await ComesAsync("imports.d.ts", "export {};\ndeclare global { const useCart: () => import('./cart').Cart; }\n", "auto", "Cart");
        await ComesAsync("imports.d.ts", "export {};\ndeclare global { const useCart: () => import('./cart').Order; }\n", "auto", "Order");

        // One that stands already is written again with more: what named it before is no answer that ended in it.
        const string More = "export {};\ndeclare global { const useCart: () => import('./cart').Order; const useOrder: () => import('./cart').Order; interface Held { cart: import('./cart').Cart; } }\n";
        await ComesAsync("imports.d.ts", More, "more", "Order");
        Assert.Contains("typescript:src/cart.ts.Cart.total", CalledIn(graph, "typescript:src/member.ts.member"));
        await ComesAsync("ambient.d.ts", "declare module 'legacy' { export function load(): import('./cart').Cart; }\n", "legacy", "Cart");
        await SettledAsync(graph);

        async Task ComesAsync(string file, string text, string by, string type)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(graph.Tree, "src", file))!);
            await File.WriteAllTextAsync(Path.Combine(graph.Tree, "src", file), text, TestContext.Current.CancellationToken);
            await graph.SyncAsync();
            var opened = heard.Opened();
            Assert.Contains($"{by}.ts", opened);
            Assert.DoesNotContain("apart.ts", opened);
            Assert.Contains($"typescript:src/cart.ts.{type}.total", CalledIn(graph, $"typescript:src/{by}.ts.{by}"));
        }
    }

    /// <summary>
    /// A view with an install and a build of its own takes the main checkout's graph over too: a package is led from the view's own build to its source, through a file not asked, and a map
    /// that names another source there has what names the package asked.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AViewWithItsOwnInstallAndBuild_IsLedToItsSources(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Exclude("node_modules/", "worktrees/", "dist/");
        graph.Write("package.json", """{ "name": "shop", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true }, "include": ["src"] }""");
        graph.Write("packages/core/package.json", """{ "name": "@acme/core", "type": "module", "types": "./dist/core.d.ts" }""");
        graph.Write("packages/core/tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [] }, "include": ["src"] }""");
        graph.Write("packages/core/src/core.ts", "export class Core { size() { return 1; } }\n");
        graph.Write("packages/core/src/other.ts", "export class Core { size() { return 1; } }\n");
        graph.Write("src/held.ts", "import { Core } from '@acme/core';\nexport function held() { return new Core(); }\n");
        graph.Write("src/use.ts", "import { held } from './held.js';\nexport function use() { return held().size(); }\n");
        await graph.CommitAsync();
        Install(graph.Tree);
        await graph.SyncAsync();
        Unlacking(graph);
        Assert.Contains("typescript:packages/core/src/core.ts.Core.size", CalledIn(graph, "typescript:src/use.ts.use"));

        await graph.RunGitAsync("worktree", "add", "--detach", "worktrees/a");
        var tree = Path.Combine(graph.Tree, "worktrees", "a");
        Install(tree);
        var starts = heard.Starts;
        await graph.SyncViewAsync("a", tree);
        Assert.Equal(starts, heard.Starts);

        await File.WriteAllTextAsync(Path.Combine(tree, "src", "use.ts"), "import { held } from './held.js';\nexport function use() { return held().size() + 1; }\n", TestContext.Current.CancellationToken);
        heard.Opened();
        await graph.SyncViewAsync("a", tree);
        Assert.DoesNotContain("held.ts", heard.Opened());
        Assert.Equal(["typescript:packages/core/src/core.ts.Core.size"], ViewCalled(graph, "src/use.ts", "use", "size"));

        await File.WriteAllTextAsync(Path.Combine(tree, "packages", "core", "dist", "core.d.ts.map"), Map("other"), TestContext.Current.CancellationToken);
        await graph.SyncViewAsync("a", tree);
        Assert.Equal(["typescript:packages/core/src/other.ts.Core.size"], ViewCalled(graph, "src/use.ts", "use", "size"));

        void Install(string root)
        {
            TypeScriptTrees.InstallIn(root, major);
            File.WriteAllText(Path.Combine(root, "node_modules", ".modules.yaml"), "{\n  \"hoist\": true\n}\n");
            Directory.CreateDirectory(Path.Combine(root, "node_modules", "@acme"));
            TestLinks.DirectoryLink(Path.Combine(root, "node_modules", "@acme", "core"), Path.Combine(root, "packages", "core"));
            Directory.CreateDirectory(Path.Combine(root, "packages", "core", "dist"));
            File.WriteAllText(Path.Combine(root, "packages", "core", "dist", "core.d.ts"), "export declare class Core { size(): number; }\n");
            File.WriteAllText(Path.Combine(root, "packages", "core", "dist", "core.d.ts.map"), Map("core"));
        }

        static string Map(string source) => $$"""{ "version": 3, "file": "core.d.ts", "sources": ["../src/{{source}}.ts"], "names": [], "mappings": "" }""";
    }

    /// <summary>
    /// A script speaks to every file with no import: where it is gone, or made a module, every file is asked, in another process and at a view's first sync as in the process that bound it.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AScriptGoneOrMadeAModule_AsksEveryFile_WhoeverSyncs(bool view, bool gone)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, "7");
        graph.Exclude("node_modules/", "worktrees/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "moduleDetection": "legacy", "types": [] }, "include": ["src"] }""");
        graph.Write("src/globals.ts", "function total() { return 1; }\n");
        graph.Write("src/use.ts", "export function used() { return total(); }\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Single(CalledIn(graph, Use));
        var tree = graph.Tree;

        if (view)
        {
            await graph.RunGitAsync("worktree", "add", "--detach", "worktrees/a");
            tree = Path.Combine(graph.Tree, "worktrees", "a");
        }

        graph.Restarted();
        heard.Opened();
        var script = Path.Combine(tree, "src", "globals.ts");

        if (gone)
        {
            File.Delete(script);
        }
        else
        {
            await File.WriteAllTextAsync(script, "export function total() { return 1; }\n", TestContext.Current.CancellationToken);
        }

        await (view ? graph.SyncViewAsync("a", tree) : graph.SyncAsync());
        Assert.Contains("use.ts", heard.Opened());
    }

    /// <summary>A change another process syncs asks the file changed and what imports it, and leaves the graph a whole build makes.</summary>
    [Fact]
    public async Task AChangeAnotherProcessSyncs_AsksWhatItReaches_AndNoOther()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, "7");
        graph.Exclude("node_modules/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [] }, "include": ["src"] }""");
        graph.Write("src/one.ts", "export function one() { return 1; }\n");
        graph.Write("src/two.ts", "import { one } from './one.js';\nexport function two() { return one(); }\n");
        graph.Write("src/apart.ts", "export function apart() { return 1; }\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        heard.Opened();

        graph.Restarted();
        graph.Write("src/one.ts", "export function one() { return 2; }\nexport function more() { return one(); }\n");
        await graph.SyncAsync();

        Assert.Equal(["one.ts", "two.ts"], heard.Opened());
        await SettledAsync(graph);
    }

    private static string[] CalledIn(CodebaseGraphTree graph, string from) => [.. graph.Symbols().Edges.Where(edge => edge.From == from && edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.To).Order(StringComparer.Ordinal)];

    /// <summary>Holds that no file is lacking: each was bound.</summary>
    private static void Unlacking(CodebaseGraphTree graph)
        => Assert.All(Directory.EnumerateFiles(graph.Run.GraphExtractsDirectory, "*", SearchOption.AllDirectories), extract => Assert.DoesNotContain("\"lack\"", CodebaseGraphTree.ExtractText(extract), StringComparison.Ordinal));
    /// <summary>Syncs, and holds what the graph is to what a whole build of the same tree makes.</summary>
    private static async Task SettledAsync(CodebaseGraphTree graph)
    {
        await graph.SyncAsync();
        var (symbols, digest) = (graph.Symbols(), graph.Manifest().Digest);
        Unlacking(graph);
        await graph.SyncAsync(rebuild: true);
        Assert.Empty(symbols.Edges.Except(graph.Symbols().Edges).Select(edge => $"no whole build has {edge}").Concat(graph.Symbols().Edges.Except(symbols.Edges).Select(edge => $"a whole build has {edge}")));
        Assert.Equal(graph.Manifest().Digest, digest);
    }

    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task EachSync_LinksAnUnchangedFileToWhatItUsesNow(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "allowJs": true }, "include": ["src"] }""");
        graph.Write("src/size.ts", "export function size() { return 1; }\nexport function other() { return 2; }\n");
        graph.Write("src/gone.ts", "export function gone() { return 3; }\n");
        graph.Write("src/again.ts", "export * from './size.js';\n");
        graph.Write("src/use.ts", "import { size } from './again.js';\nimport { gone } from './gone.js';\nexport function used() { return size() + gone(); }\n");
        graph.Write("src/plain.js", "import { size } from './size.js';\nexport function plain() { return size(); }\n");
        await graph.CommitAsync();

        await graph.SyncAsync();
        Unlacking(graph);
        Assert.Equal(["typescript:src/gone.ts.gone", "typescript:src/size.ts.size"], Called(Use));
        Assert.Equal(["typescript:src/size.ts.size"], Called(Script));

        // Nothing changed.
        var still = graph.Manifest().Digest;
        await graph.SyncAsync();
        Assert.Equal(still, graph.Manifest().Digest);

        // What the files use is moved in its file, and is bound as it was.
        graph.Write("src/size.ts", "export function other() { return 2; }\n\nexport function size(): number { return 1; }\n");
        await SyncedAsync();
        Assert.Equal(["typescript:src/gone.ts.gone", "typescript:src/size.ts.size"], Called(Use));

        // It is of another kind, then of another name: each unchanged file is bound to what stands there, or to nothing.
        graph.Write("src/size.ts", "export const size = other;\nexport function other() { return 2; }\n");
        await SyncedAsync();
        Assert.Contains(graph.Symbols().Edges, edge => edge.From == Script && edge.To == "typescript:src/size.ts.size");

        graph.Write("src/size.ts", "export function length() { return 1; }\nexport function other() { return 2; }\n");
        await SyncedAsync();
        Assert.Equal(["typescript:src/gone.ts.gone"], Called(Use));
        Assert.Empty(Called(Script));

        // A file is gone, and come back.
        File.Delete(Path.Combine(graph.Tree, "src", "gone.ts"));
        await SyncedAsync();
        Assert.Empty(Called(Use));

        graph.Write("src/gone.ts", "export function gone() { return 4; }\n");
        await SyncedAsync();
        Assert.Equal(["typescript:src/gone.ts.gone"], Called(Use));

        string[] Called(string from) => CalledIn(graph, from);
        Task SyncedAsync() => SettledAsync(graph);
    }
}
