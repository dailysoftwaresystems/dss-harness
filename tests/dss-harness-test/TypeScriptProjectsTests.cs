using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// Each way a repository lays out its TypeScript and JavaScript, bound by the project's own compiler as a sync binds it: what one call leads to, that an edit of what it calls chooses the test that comes to
/// it and no test beside, and that the sync after the edit leaves the graph a whole build makes.
/// </summary>
public sealed class TypeScriptProjectsTests
{
    private const string Cart = "export class Cart {\n  total() { return 1; }\n}\n";
    private const string Runner = "declare function it(name: string, run: () => void): void;\n";
    private const string Test = "import { used } from './use.js';\nit('uses', () => { used(); });\n";
    private const string Apart = "it('is apart', () => { });\n";
    private const string Module = """{ "name": "app", "type": "module" }""";
    private const string Bundled = "\"module\": \"esnext\", \"moduleResolution\": \"bundler\", \"types\": []";
    private const string Noded = "\"module\": \"nodenext\", \"types\": []";

    /// <summary>One layout: its files, the links in it by where they stand, what the call leads to, the file edited with what of it is written otherwise, and the tests that are to run.</summary>
    private sealed record Shape((string Path, string Text)[] Files, string From, string[] To, string Edited, string[] Tests)
    {
        public (string Link, string Target)[] Links { get; init; } = [];

        public string Was { get; init; } = "return 1;";

        public string Now { get; init; } = "const kept = 1; return kept;";
    }

    private static readonly Dictionary<string, Func<Shape>> Shapes = new(StringComparer.Ordinal)
    {
        ["npm workspace to sources"] = () => Workspace("node_modules/@shop/cart", """{ "name": "@shop/cart", "type": "module", "exports": "./src/index.ts" }"""),
        ["pnpm workspace to sources"] = () => Workspace("packages/app/node_modules/@shop/cart", """{ "name": "@shop/cart", "type": "module", "exports": { ".": { "types": "./src/index.ts", "default": "./src/index.ts" } } }"""),
        ["workspace to a build with its outDir"] = () => Workspace(
            "node_modules/@shop/cart",
            """{ "name": "@shop/cart", "type": "module", "exports": { ".": { "types": "./dist/index.d.ts", "default": "./dist/index.js" } } }""",
            ("packages/cart/dist/index.d.ts", "export declare class Cart {\n    total(): number;\n}\n")),
        ["workspace to a build with declaration maps"] = () => Workspace(
            "node_modules/@shop/cart",
            """{ "name": "@shop/cart", "type": "module", "types": "./out/index.d.ts", "main": "./out/index.js" }""",
            ("packages/cart/out/index.d.ts", "export declare class Cart {\n    total(): number;\n}\n//# sourceMappingURL=index.d.ts.map\n"),
            ("packages/cart/out/index.d.ts.map", """{"version":3,"file":"index.d.ts","sourceRoot":"","sources":["../src/index.ts"],"names":[],"mappings":"AAAA,qBAAa,IAAI;IACf,KAAK;CACN"}""")),
        ["project references, nothing built"] = () => new(
            [
                ("tsconfig.json", """{ "files": [], "references": [{ "path": "./packages/cart" }, { "path": "./packages/app" }] }"""),
                ("packages/cart/tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "composite": true, "rootDir": "src", "outDir": "dist" }, "include": ["src"] }"""),
                ("packages/cart/src/index.ts", Cart),
                ("packages/app/tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "composite": true, "rootDir": "src", "outDir": "dist" }, "include": ["src"], "references": [{ "path": "../cart" }] }"""),
                ("packages/app/src/runner.d.ts", Runner),
                ("packages/app/src/use.ts", "import { Cart } from '../../cart/src/index.js';\nexport function used() { return new Cart().total(); }\n"),
                ("packages/app/src/use.test.ts", Test),
                ("packages/app/src/apart.test.ts", Apart),
                ("package.json", Module),
            ],
            "typescript:packages/app/src/use.ts.used", ["typescript:packages/cart/src/index.ts.Cart.total"], "packages/cart/src/index.ts", ["packages/app/src/use.test.ts.'uses'"]),
        ["project references by a package's name, nothing built"] = () => new(
            [
                ("packages/cart/package.json", """{ "name": "@shop/cart", "type": "module", "exports": { ".": { "types": "./dist/index.d.ts", "default": "./dist/index.js" } } }"""),
                ("packages/cart/tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "composite": true, "rootDir": "src", "outDir": "dist" }, "include": ["src"] }"""),
                ("packages/cart/src/index.ts", Cart),
                ("packages/app/package.json", Module),
                ("packages/app/tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "composite": true, "rootDir": "src", "outDir": "dist" }, "include": ["src"], "references": [{ "path": "../cart" }] }"""),
                ("packages/app/src/runner.d.ts", Runner),
                ("packages/app/src/use.ts", "import { Cart } from '@shop/cart';\nexport function used() { return new Cart().total(); }\n"),
                ("packages/app/src/use.test.ts", Test),
                ("packages/app/src/apart.test.ts", Apart),
                ("package.json", """{ "private": true, "workspaces": ["packages/*"] }"""),
            ],
            "typescript:packages/app/src/use.ts.used", ["typescript:packages/cart/src/index.ts.Cart.total"], "packages/cart/src/index.ts", ["packages/app/src/use.test.ts.'uses'"])
        {
            Links = [("node_modules/@shop/cart", "packages/cart")],
        },
        ["a tsconfig of references alone"] = () => App(
            """{ "files": [], "references": [{ "path": "./tsconfig.app.json" }, { "path": "./tsconfig.node.json" }] }""",
            "import { Cart } from './cart.js';",
            ("tsconfig.app.json", $$"""{ "compilerOptions": { {{Bundled}}, "noEmit": true }, "include": ["src"] }"""),
            ("tsconfig.node.json", $$"""{ "compilerOptions": { {{Bundled}}, "noEmit": true }, "include": ["vite.config.ts"] }"""),
            ("vite.config.ts", "export default {};\n")),
        ["paths"] = () => App($$"""{ "compilerOptions": { {{Bundled}}, "paths": { "@/*": ["./src/*"] } }, "include": ["src"] }""", "import { Cart } from '@/cart';"),
        ["baseUrl"] = () => App($$"""{ "compilerOptions": { {{Bundled}}, "baseUrl": "./src", "ignoreDeprecations": "6.0" }, "include": ["src"] }""", "import { Cart } from 'cart';"),
        ["rootDirs"] = () => App(
            $$"""{ "compilerOptions": { {{Bundled}}, "rootDirs": ["./src", "./other"] }, "include": ["src", "other"] }""", "import { Cart } from './far.js';", ("other/far.ts", "export { Cart } from '../src/cart.js';\n")),
        ["package imports to sources"] = () => App(Plain(Noded), "import { Cart } from '#cart';", ("package.json", """{ "name": "app", "type": "module", "imports": { "#cart": "./src/cart.ts" } }""")),
        ["package imports to a build that is not made"] = () => App(
            $$"""{ "compilerOptions": { {{Noded}}, "rootDir": "src", "outDir": "dist" }, "include": ["src"] }""", "import { Cart } from '#cart';",
            ("package.json", """{ "name": "app", "type": "module", "imports": { "#cart": "./dist/cart.js" } }""")),
        ["a package's own name"] = () => App(
            $$"""{ "compilerOptions": { {{Noded}}, "rootDir": "src", "outDir": "dist" }, "include": ["src"] }""", "import { Cart } from 'app/cart';",
            ("package.json", """{ "name": "app", "type": "module", "exports": { "./cart": "./dist/cart.js" } }""")),
        ["a tsconfig that extends a package's"] = () => App(
            """{ "extends": "@shop/config/base.json", "include": ["src"] }""", "import { Cart } from '@/cart';",
            ("packages/config/package.json", """{ "name": "@shop/config" }"""),
            ("packages/config/base.json", $$"""{ "compilerOptions": { {{Bundled}}, "paths": { "@/*": ["${configDir}/src/*"] } } }""")) with
        {
            Links = [("node_modules/@shop/config", "packages/config")],
        },
        ["several tsconfigs over one file"] = () => App(
            Plain(Bundled), "import { Cart } from './cart';",
            ("tsconfig.build.json", """{ "extends": "./tsconfig.json", "exclude": ["**/*.test.ts"] }"""),
            ("tsconfig.strict.json", """{ "extends": "./tsconfig.json", "compilerOptions": { "strict": true } }""")),
        ["sources imported with their own ending"] = () => App(
            $$"""{ "compilerOptions": { {{Bundled}}, "noEmit": true, "allowImportingTsExtensions": true }, "include": ["src"] }""", "import { Cart } from './cart.ts';"),
        ["a barrel"] = () => App(Plain(Bundled), "import { Cart } from './index';", ("src/index.ts", "export * from './all';\n"), ("src/all.ts", "export { Cart as Cart } from './cart';\n")),
        ["a namespace import of a barrel"] = () => Called(App(Plain(Bundled), "import * as shop from './index';", ("src/index.ts", "export * as carts from './cart';\n")), "new shop.carts.Cart().total()"),
        ["a dynamic import"] = () => Using(App(Plain(Bundled), string.Empty), "export async function used() {\n  const { Cart } = await import('./cart');\n  return new Cart().total();\n}\n"),
        ["a dynamic import then"] = () => Using(App(Plain(Bundled), string.Empty), "export function used() {\n  return import('./cart').then(cart => new cart.Cart().total());\n}\n"),
        ["import equals and export equals"] = () => App(Plain(Noded), "import Cart = require('./cart.cjs');", ("src/cart.cts", $"{Cart.Replace("export ", string.Empty, StringComparison.Ordinal)}export = Cart;\n"), ("package.json", """{ "name": "app" }""")) with
        {
            To = ["typescript:src/cart.cts.Cart.total"],
            Edited = "src/cart.cts",
        },
        ["an enum and a namespace"] = () => Using(
            App(Plain(Bundled), string.Empty, ("src/cart.ts", "export enum Size { Small = 1, Large = 2 }\nexport namespace Prices {\n  export function total(size: Size) { return 1; }\n}\n")),
            "import { Prices, Size } from './cart';\nexport function used() { return Prices.total(Size.Large); }\n") with
        {
            To = ["typescript:src/cart.ts.Prices.total"],
        },
        ["decorators"] = () => Using(
            App(Plain(Bundled), string.Empty, ("src/cart.ts", "export function logged(value: Function, context: ClassMethodDecoratorContext) { return 1; }\n")),
            "import { logged } from './cart';\nclass Shop {\n  @logged\n  open() { }\n}\nexport function used() { new Shop().open(); }\n") with
        {
            To = ["typescript:src/use.ts.Shop.open"],
            Now = "return 2;",
        },
        ["a tree that does not compile"] = () => App(
            Plain(Bundled), "import { Cart } from './cart';\nconst wrong: number = 'text';",
            ("src/broken.ts", "export function broken( { return ;\nclass { }\n"), ("src/missing.ts", "import { none } from './nowhere';\nnone();\n")),
        ["modules of both kinds"] = () => App(
            Plain(Noded), "import { Cart } from './cart.mjs';\nimport { old } from './old.cjs';\nold();", ("src/cart.ts", null!), ("src/cart.mts", Cart), ("src/old.cts", "export function old() { return 2; }\n")) with
        {
            To = ["typescript:src/cart.mts.Cart.total"],
            Edited = "src/cart.mts",
        },
        ["declarations by hand beside JavaScript"] = () => App(
            Plain(Bundled), "import { Cart } from './cart.js';", ("src/cart.ts", null!), ("src/cart.js", Cart), ("src/cart.d.ts", "export declare class Cart {\n  total(): number;\n}\n")) with
        {
            To = ["javascript:src/cart.js.Cart.total", "typescript:src/cart.d.ts.Cart.total"],
            Edited = "src/cart.js",
        },
        ["JavaScript and a jsconfig"] = () => Script(
            ("jsconfig.json", $$"""{ "compilerOptions": { {{Bundled}}, "paths": { "@/*": ["./src/*"] } }, "include": ["src"] }"""), "import { Cart } from '@/cart';\nexport function used() { return new Cart().total(); }\n"),
        ["JavaScript and no configuration"] = () => Script(("README.md", "# App\n"), "import { Cart } from './cart.js';\nexport function used() { return new Cart().total(); }\n"),
        ["JavaScript typed by its comments"] = () => Script(
            ("tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "allowJs": true, "checkJs": true, "noEmit": true }, "include": ["src"] }"""),
            "import { made } from './made.js';\n/** @param {import('./cart.js').Cart} cart */\nfunction priced(cart) { return cart.total(); }\nexport function used() { return priced(made()); }\n",
            ("src/made.js", "import { Cart } from './cart.js';\n/** @returns {Cart} */\nexport function made() { return new Cart(); }\n")) with
        {
            From = "javascript:src/use.js.priced",
        },
        ["CommonJS"] = () => Script(
            ("package.json", """{ "name": "app" }"""), "const { Cart } = require('./cart');\nfunction used() { return new Cart().total(); }\nmodule.exports = { used };\n",
            ("src/cart.js", "class Cart {\n  total() { return 1; }\n}\nmodule.exports = { Cart };\n"), ("src/use.test.js", "const { used } = require('./use');\nit('uses', () => { used(); });\n")),
        ["CommonJS by exports"] = () => Script(
            ("package.json", """{ "name": "app" }"""), "const cart = require('./cart');\nexports.used = function used() { return cart.total(); };\n",
            ("src/cart.js", "exports.total = function () { return 1; };\n"), ("src/use.test.js", "const { used } = require('./use');\nit('uses', () => { used(); });\n")) with
        {
            To = ["javascript:src/cart.js.total"],
        },
        ["CommonJS and a tsconfig"] = () => Script(
            ("tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "allowJs": true, "noEmit": true }, "include": ["src"] }"""), "const { Cart } = require('./cart');\nfunction used() { return new Cart().total(); }\nmodule.exports = { used };\n",
            ("package.json", """{ "name": "app" }"""), ("src/cart.js", "class Cart {\n  total() { return 1; }\n}\nmodule.exports = { Cart };\n"), ("src/use.test.js", "const { used } = require('./use');\nit('uses', () => { used(); });\n")),
        ["TypeScript and no configuration"] = () => App(null!, "import { Cart } from './cart.ts';", ("src/use.test.ts", "import { used } from './use.ts';\nit('uses', () => { used(); });\n")),
        ["a script outside the configuration"] = () => new(
            [
                ("package.json", Module), ("tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "noEmit": true }, "include": ["src"] }"""), ("src/runner.d.ts", Runner), ("src/cart.ts", Cart), ("src/apart.test.ts", Apart),
                ("scripts/use.ts", "import { Cart } from '../src/cart.ts';\nexport function used() { return new Cart().total(); }\n"), ("scripts/use.test.ts", "import { used } from './use.ts';\nit('uses', () => { used(); });\n"),
            ],
            "typescript:scripts/use.ts.used", ["typescript:src/cart.ts.Cart.total"], "src/cart.ts", ["scripts/use.test.ts.'uses'"]),
        ["JSX of React"] = () => Markup("react-jsx", "react", "className"),
        ["JSX of Preact"] = () => Markup("react-jsx", "preact", "class"),
        ["node:test"] = () => Framework("import { test } from 'node:test';", ("node_modules/@types/node/package.json", """{ "name": "@types/node", "version": "1.0.0", "types": "index.d.ts" }"""),
            ("node_modules/@types/node/index.d.ts", "declare module 'node:test' {\n  export function test(name: string, run: () => void): Promise<void>;\n  export { test as it };\n}\n")) with
        {
            Tests = ["src/use.test.ts.'uses'"],
        },
        ["vitest"] = () => Framework("import { test } from 'vitest';", ("node_modules/vitest/package.json", """{ "name": "vitest", "type": "module", "version": "1.0.0", "exports": { ".": { "types": "./dist/index.d.ts" } } }"""),
            ("node_modules/vitest/dist/index.d.ts", "export { test, it } from '@vitest/runner';\n"),
            ("node_modules/@vitest/runner/package.json", """{ "name": "@vitest/runner", "type": "module", "version": "1.0.0", "types": "./dist/index.d.ts" }"""),
            ("node_modules/@vitest/runner/dist/index.d.ts", "interface TestAPI { (name: string, run: () => void): void }\nexport declare const test: TestAPI;\nexport declare const it: TestAPI;\n")),
        ["jest by its globals"] = () => Framework(string.Empty, ("node_modules/@types/jest/package.json", """{ "name": "@types/jest", "version": "1.0.0", "types": "index.d.ts" }"""),
            ("node_modules/@types/jest/index.d.ts", "declare var test: jest.It;\ndeclare var it: jest.It;\ndeclare namespace jest {\n  interface It { (name: string, run: () => void): void }\n}\n")),
        ["jest by its own module"] = () => Framework("import { test } from '@jest/globals';", ("node_modules/@jest/globals/package.json", """{ "name": "@jest/globals", "version": "1.0.0", "types": "index.d.ts" }"""),
            ("node_modules/@jest/globals/index.d.ts", "declare const _default: { (name: string, run: () => void): void };\nexport declare const test: typeof _default;\nexport declare const it: typeof _default;\n")),
        ["mocha"] = () => Framework(string.Empty, ("node_modules/@types/mocha/package.json", """{ "name": "@types/mocha", "version": "1.0.0", "types": "index.d.ts" }"""),
            ("node_modules/@types/mocha/index.d.ts", "declare namespace Mocha {\n  interface TestFunction { (title: string, run: () => void): void }\n}\ndeclare var it: Mocha.TestFunction;\ndeclare var test: Mocha.TestFunction;\n")),
    };

    /// <summary>Each layout with each compiler, but one version 7 reads no more.</summary>
    public static TheoryData<string, string> Laid
    {
        get
        {
            var data = new TheoryData<string, string>();

            foreach (var (shape, major) in Shapes.Keys.SelectMany(shape => new[] { (shape, "6"), (shape, "7") }).Where(row => row != ("baseUrl", "7")))
            {
                data.Add(shape, major);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Laid))]
    public async Task EachLayout_IsBound_AndAnEditChoosesItsTestAlone(string shape, string major)
    {
        var laid = Shapes[shape]();
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules", "dist/", "out/");

        foreach (var (path, text) in laid.Files.GroupBy(file => file.Path).Select(file => file.Last()).Where(file => file.Text is not null))
        {
            graph.Write(path, text);
        }

        foreach (var (link, target) in laid.Links)
        {
            var at = Path.Combine([graph.Tree, .. link.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            TestLinks.DirectoryLink(at, Path.Combine([graph.Tree, .. target.Split('/')]));
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Equal(laid.To, Calls().Where(called => laid.To.Contains(called) || called.EndsWith(".total", StringComparison.Ordinal)));

        var was = laid.Files.Last(file => file.Path == laid.Edited).Text;
        Assert.Contains(laid.Was, was, StringComparison.Ordinal);
        graph.Write(laid.Edited, was.Replace(laid.Was, laid.Now, StringComparison.Ordinal));
        var asked = (await OlderSideTests.AskAsync(graph, laid.Edited)).Answer;
        Assert.Equal((string.Empty, string.Join(", ", laid.Tests)), (string.Join(", ", asked.Lacking.Select(lack => lack.ToString())), string.Join(", ", asked.Tests.Select(test => test.Test.Qualified).Order(StringComparer.Ordinal))));

        await graph.SyncAsync();
        var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);
        await graph.SyncAsync(rebuild: true);
        Assert.Empty(edges.Except(graph.Symbols().Edges).Select(edge => $"no whole build has {edge}").Concat(graph.Symbols().Edges.Except(edges).Select(edge => $"a whole build has {edge}")));
        Assert.Equal(graph.Manifest().Digest, digest);

        string[] Calls() => [.. graph.Symbols().Edges.Where(edge => edge.From == laid.From && edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.To).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Scripts a page loads one after another name each other's globals, by no import: those no configuration includes are one project to the compiler, so such a name leads to the script that declares it.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AGlobalOfAnotherScript_WithNoConfiguration_IsBound(string major)
    {
        using var tree = new TypeScriptTrees();
        tree.Install(major).Write("package.json", """{ "name": "page" }""").Write("cart.js", "function total() { return 1; }\n").Write("use.js", "function used() { return total(); }\n");
        await tree.BindAsync();

        Assert.Equal(["used calls total"], tree.LinksOf("use.js"));
        Assert.Empty(tree.MarksOf("use.js"));
    }

    private static string Plain(string options) => $$"""{ "compilerOptions": { {{options}} }, "include": ["src"] }""";

    private static Shape App(string configuration, string import, params (string Path, string Text)[] files)
        => new(
            [
                ("package.json", Module), ("tsconfig.json", configuration), ("src/runner.d.ts", Runner), ("src/cart.ts", Cart),
                ("src/use.ts", $"{import}\nexport function used() {{ return new Cart().total(); }}\n"),
                ("src/use.test.ts", Test), ("src/apart.test.ts", Apart), .. files,
            ],
            "typescript:src/use.ts.used", ["typescript:src/cart.ts.Cart.total"], "src/cart.ts", ["src/use.test.ts.'uses'"]);

    private static Shape Using(Shape shape, string text) => shape with { Files = [.. shape.Files, ("src/use.ts", text)] };

    private static Shape Called(Shape shape, string call)
        => shape with { Files = [.. shape.Files.Select(file => file.Path == "src/use.ts" ? (file.Path, file.Text.Replace("new Cart().total()", call, StringComparison.Ordinal)) : file)] };

    private static Shape Workspace(string link, string manifest, params (string Path, string Text)[] files)
        => new(
            [
                ("package.json", """{ "private": true, "workspaces": ["packages/*"] }"""),
                ("packages/cart/package.json", manifest),
                ("packages/cart/tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "declaration": true, "rootDir": "src", "outDir": "dist" }, "include": ["src"] }"""),
                ("packages/cart/src/index.ts", Cart),
                ("packages/app/package.json", """{ "name": "app", "type": "module", "dependencies": { "@shop/cart": "workspace:*" } }"""),
                ("packages/app/tsconfig.json", $$"""{ "compilerOptions": { {{Noded}}, "noEmit": true, "allowImportingTsExtensions": true }, "include": ["src"] }"""),
                ("packages/app/src/runner.d.ts", Runner),
                ("packages/app/src/use.ts", "import { Cart } from '@shop/cart';\nexport function used() { return new Cart().total(); }\n"),
                ("packages/app/src/use.test.ts", Test),
                ("packages/app/src/apart.test.ts", Apart),
                .. files,
            ],
            "typescript:packages/app/src/use.ts.used", ["typescript:packages/cart/src/index.ts.Cart.total"], "packages/cart/src/index.ts", ["packages/app/src/use.test.ts.'uses'"])
        {
            Links = [(link, "packages/cart")],
        };

    private static Shape Script((string Path, string Text) configuration, string use, params (string Path, string Text)[] files)
        => new(
            [
                ("package.json", Module), configuration, ("src/runner.d.ts", Runner), ("src/cart.js", Cart), ("src/use.js", use),
                ("src/use.test.js", Test), ("src/apart.test.js", Apart), .. files,
            ],
            "javascript:src/use.js.used", ["javascript:src/cart.js.Cart.total"], "src/cart.js", ["src/use.test.js.'uses'"]);

    private static Shape Markup(string jsx, string package, string member)
        => new(
            [
                ("package.json", Module),
                ("tsconfig.json", $$"""{ "compilerOptions": { {{Bundled}}, "jsx": "{{jsx}}", "jsxImportSource": "{{package}}", "noEmit": true }, "include": ["src"] }"""),
                ($"node_modules/{package}/package.json", $$"""{ "name": "{{package}}", "version": "1.0.0", "types": "index.d.ts", "exports": { ".": "./index.d.ts", "./jsx-runtime": "./jsx-runtime.d.ts" } }"""),
                ($"node_modules/{package}/index.d.ts", "export {};\n"),
                ($"node_modules/{package}/jsx-runtime.d.ts", $"export namespace JSX {{\n  interface Element {{ type: string }}\n  interface IntrinsicElements {{ p: {{ {member}?: string; children?: unknown }} }}\n}}\nexport function jsx(type: unknown, props: unknown): JSX.Element;\n"),
                ("src/runner.d.ts", Runner),
                ("src/cart.tsx", "export function Cart(props: { size: number }) {\n  const said = 1;\n  return <p>{said + props.size}</p>;\n}\n"),
                ("src/use.tsx", "import { Cart } from './cart';\nexport function used() { return <Cart size={2} />; }\n"),
                ("src/use.test.tsx", "import { used } from './use';\nit('uses', () => { used(); });\n"),
                ("src/apart.test.ts", Apart),
            ],
            "typescript:src/use.tsx.used", ["typescript:src/cart.tsx.Cart"], "src/cart.tsx", ["src/use.test.tsx.'uses'"])
        {
            Was = "const said = 1;",
            Now = "const said = 2;",
        };

    private static Shape Framework(string import, params (string Path, string Text)[] files)
    {
        var app = App("""{ "compilerOptions": { "module": "esnext", "moduleResolution": "bundler", "types": ["*"] }, "include": ["src"] }""", "import { Cart } from './cart.js';", files);
        return app with
        {
            Files =
            [
                .. app.Files.Where(file => file.Path != "src/runner.d.ts"),
                ("src/use.test.ts", $"{import}\nimport {{ used }} from './use.js';\ntest('uses', () => {{ used(); }});\n"),
                ("src/apart.test.ts", $"{import}\ntest('is apart', () => {{ }});\n"),
            ],
        };
    }
}
