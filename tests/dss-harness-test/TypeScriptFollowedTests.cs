using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What the compiler answers is followed to the tree's own source: a package's found in another checkout or in what a build made, a test
/// made through the project's own function, a member that answers a type the compiler works out.
/// </summary>
public sealed class TypeScriptFollowedTests
{
    private const string Module = """{ "name": "app", "type": "module" }""";
    private const string Configuration = """{ "compilerOptions": { "target": "es2022", "module": "nodenext", "strict": true, "types": [], "allowJs": true }, "include": ["."] }""";
    private const string Package = """{ "name": "@acme/core", "type": "module", "exports": "./src/index.ts" }""";

    /// <summary>
    /// A worktree with no packages of its own, whose workspace's package the main checkout's node_modules links to its own sources: what uses it
    /// is linked to the worktree's file as it stands there, a member the worktree alone holds among it, through any file between.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AWorktree_IsBoundToItsOwnSources_NotToTheMainCheckouts(string major)
    {
        using var tree = Worktree(major);
        tree.Write("packages/core/src/index.ts", "// Changed here alone.\nexport { Cart } from './cart.js';\nexport default class Box {}\n")
            .Write("packages/core/src/cart.ts", "export class Cart {\n  first() { return 1; }\n  added() { return 2; }\n}\n")
            .Write("packages/web/make.ts", "import { Cart } from '@acme/core';\nexport function make() { return new Cart(); }\n")
            .Write("packages/web/use.ts", "import { make } from './make.js';\nimport Box from '@acme/core';\nexport function use() { return make().added(); }\nexport function box() { return new Box(); }\n");

        await tree.BindAsync();

        Assert.All(tree.Held.Values, file => Assert.Null(file.Lack));
        Assert.Equal(["packages/web/make.ts.make instantiates packages/core/src/cart.ts.Cart by packages/core/src/cart.ts.Cart"], tree.LinksOf("packages/web/make.ts"));
        Assert.Equal([
            "packages/web/use.ts.box instantiates packages/core/src/index.ts.Box by packages/core/src/index.ts.Box",
            "packages/web/use.ts.use calls packages/core/src/cart.ts.Cart.added",
            "packages/web/use.ts.use calls packages/web/make.ts.make",
        ], tree.LinksOf("packages/web/use.ts"));
        Assert.Equal(["../core/src/index.ts"], tree.Held["packages/web/make.ts"].Imports.Select(import => import.Target));
        Assert.Empty(tree.MarksOf("packages/web/use.ts"));

        // What is changed in the package is followed by the next sync, in which the file that names the package is not asked.
        tree.Write("packages/web/use.ts", "import { make } from './make.js';\nexport function use() { return make().first(); }\n");
        await tree.BindAsync("packages/web/use.ts");
        Assert.Equal(["packages/web/use.ts"], tree.Answered.Keys);
        Assert.Contains("packages/web/use.ts.use calls packages/core/src/cart.ts.Cart.first", tree.LinksOf("packages/web/use.ts"));

        tree.Write("packages/core/src/cart.ts", "export class Cart {\n  first() { return 1; }\n}\n");
        await tree.BindAsync("packages/core/src/cart.ts");
        Assert.Contains("packages/web/make.ts", tree.Answered.Keys);
    }

    /// <summary>Where the tree's manifest gives the package's name other files than the main checkout's, or the compiler finds none of that name, every test is to run, with why.</summary>
    [Fact]
    public async Task APackageOfTheTree_FoundByNoFileOfIt_LeavesTheProjectsLacking()
    {
        using var tree = Worktree("7");
        tree.Write("packages/core/src/index.ts", "export const one = 1;\n").Write("packages/core/src/other.ts", "export const two = 1;\n")
            .Write("packages/core/package.json", Package.Replace("index", "other", StringComparison.Ordinal))
            .Write("packages/web/use.ts", "import { one } from '@acme/core';\nexport const used = one;\n");

        await tree.BindAsync();
        Assert.Contains("'packages/core/package.json' says other files for the package's names than where it is installed", tree.Held["packages/web/use.ts"].Lack?.Why, StringComparison.Ordinal);

        tree.Write("packages/core/package.json", Package).Write("packages/web/use.ts", "import { one } from '@acme/core/none';\nexport const used = one;\n");
        await tree.BindAsync("packages/core/package.json", "packages/web/use.ts");
        Assert.Contains("'packages/web/use.ts' imports '@acme/core/none', a package of this repository ('packages/core/package.json')", tree.Held["packages/web/use.ts"].Lack?.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// A package's name that finds what its build made, which the graph does not read, leads to the source its project makes it from, or its
    /// source map names; where nothing says which that is, the import and each use are marked, and are never TypeScript's own.
    /// </summary>
    [Theory]
    [InlineData("6", "tsconfig")]
    [InlineData("7", "tsconfig")]
    [InlineData("7", "map")]
    [InlineData("6", "none")]
    [InlineData("7", "none")]
    public async Task WhatABuildMade_LeadsToItsSource_OrIsMarked(string major, string by)
    {
        using var tree = new TypeScriptTrees();
        tree.Install(major).Write("package.json", Module).Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [] }, "include": ["web"] }""")
            .Write("core/package.json", """{ "name": "@acme/core", "type": "module", "types": "./dist/cart.d.ts", "main": "./dist/cart.js" }""")
            .Write("core/src/cart.ts", "export class Cart { add() { return 1; } }\n")
            .Write("web/use.ts", "import { Cart } from '@acme/core';\nexport function use() { return new Cart().add(); }\n");
        tree.Tree.WriteFile("core/dist/cart.d.ts", "export declare class Cart {\n    add(): number;\n}\n");
        tree.Tree.WriteFile("core/dist/cart.js", "export class Cart { add() { return 1; } }\n");
        Directory.CreateDirectory(tree.Tree.Combine("node_modules", "@acme"));
        TestLinks.DirectoryLink(tree.Tree.Combine("node_modules", "@acme", "core"), tree.Tree.Combine("core"));

        if (by == "tsconfig")
        {
            tree.Write("core/tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "outDir": "dist", "rootDir": "src", "declaration": true, "types": [] }, "include": ["src"] }""");
        }
        else if (by == "map")
        {
            tree.Tree.WriteFile("core/dist/cart.js.map", """{ "version": 3, "file": "cart.js", "sources": ["../src/cart.ts"], "names": [], "mappings": "" }""");
        }

        await tree.BindAsync();

        Assert.Equal(by == "none" ? [] : ["web/use.ts.use calls core/src/cart.ts.Cart.add", "web/use.ts.use instantiates core/src/cart.ts.Cart by core/src/cart.ts.Cart"], tree.LinksOf("web/use.ts"));
        Assert.Equal(by == "none" ? ["1 unplaced", "2 unplaced", "2 unplaced"] : [], tree.MarksOf("web/use.ts"));
        Assert.Equal(by == "none" ? [] : ["../core/src/cart.ts"], tree.Held["web/use.ts"].Imports.Select(import => import.Target));
    }

    /// <summary>
    /// A class answers what it implements and extends whatever the compiler works that out of: an alias of an object's type, a type made of
    /// another, an interface built on one, a mixin's answer, a value.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AClass_AnswersWhateverTypeItIsBuiltOn(string major)
    {
        using var tree = new TypeScriptTrees();
        tree.Install(major).Write("package.json", Module).Write("tsconfig.json", Configuration)
            .Write("repo.ts", """
                export type Repo = { find(id: number): string; save(): void };
                export interface Named extends Partial<Repo> { name(): string }
                export class Base { run() { return this.handle(); } handle() { return 1; } }
                export function sends<T extends new (...args: any[]) => Base>(base: T) { return class extends base { sent() { return 2; } }; }
                export const Mixed = sends(Base);
                """)
            .Write("use.ts", """
                import { Base, Mixed, sends, type Named, type Repo } from './repo.js';
                export class Alias implements Repo { find(id: number) { return ''; } save() {} }
                export class Part implements Partial<Repo> { save() {} own() {} } export class Two implements Pick<Repo, 'find'> { find() { return ''; } }
                export class Through implements Named { name() { return ''; } find() { return ''; } }
                export class Mail extends sends(Base) { handle() { return 3; } }
                export class More extends Mail { handle() { return 4; } sent() { return 5; } }
                export class Value extends Mixed { handle() { return 6; } }
                export const literal: Repo = { find() { return ''; }, save() {} };
                export function call(repo: Repo) { repo.save(); }
                """);

        await tree.BindAsync();

        Assert.All(tree.Held.Values, file => Assert.Null(file.Lack?.Why));
        Assert.Equal([
            "repo.ts.Named.name dispatches use.ts.Through.name",
            "repo.ts.Repo.find dispatches use.ts.Alias.find",
            "repo.ts.Repo.find dispatches use.ts.Through.find",
            "repo.ts.Repo.find dispatches use.ts.Two.find",
            "repo.ts.Repo.find dispatches use.ts.literal",
            "repo.ts.Repo.save dispatches use.ts.Alias.save",
            "repo.ts.Repo.save dispatches use.ts.Part.save",
            "repo.ts.Repo.save dispatches use.ts.literal",
        ], tree.LinksOf("use.ts").Where(link => link.Contains(" dispatches ", StringComparison.Ordinal)));
        Assert.Equal([
            "use.ts.Mail.handle overrides repo.ts.Base.handle",
            "use.ts.More.handle overrides use.ts.Mail.handle",
            "use.ts.Value.handle overrides repo.ts.Base.handle",
        ], tree.LinksOf("use.ts").Where(link => link.Contains(" overrides ", StringComparison.Ordinal)));
        Assert.Contains("use.ts.call calls repo.ts.Repo.save", tree.LinksOf("use.ts"));
    }

    /// <summary>
    /// A call of the project's own test function is a test, where the compiler's links lead from it to a framework's: a value made by extend keeps
    /// its title, a function's test may have another; one that leads to none, or marks a test, is none.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task ACallOfTheProjectsOwnTestFunction_IsATest(string major)
    {
        using var tree = new TypeScriptTrees();
        tree.Install(major).Write("package.json", Module).Write("tsconfig.json", Configuration)
            .Write("node_modules.d.ts", "declare module 'vitest' {\n  export const test: { (name: string, run: (given: any) => void): void; extend(given: object): typeof test; step(name: string, run: () => void): void };\n  export function describe(name: string, run: () => void): void;\n}\n")
            .Write("src/cart.ts", "export function add() { return 1; }\n")
            .Write("test/fixtures.ts", """
                import { test as base } from 'vitest';
                const once = base.extend({});
                export const authed = once.extend({ cart: async ({}, use: any) => { await use(1); } });
                export function admin(name: string, run: () => void) { base(`admin ${name}`, run); }
                export const twice = (name: string, run: () => void) => admin(name, run);
                export function step(name: string, run: () => void) { base.step(name, run); }
                """)
            .Write("test/cart.test.ts", """
                import { add } from '../src/cart.js';
                import { admin, authed as signed, step, twice } from './fixtures.js';
                signed('adds', () => { add(); step('part', () => { add(); }); });
                admin('counts', () => { add(); });
                twice('again', () => { add(); });
                step('none', () => { add(); });
                """);

        await tree.BindAsync();

        var tests = tree.Held["test/cart.test.ts"].Nodes.Where(node => node.Test).Select(node => (node.Name, node.Listed?.Name)).ToList();
        Assert.Equal([("'adds'", "adds"), ("'counts'", null), ("'again'", null)], tests);
        Assert.Contains("test/cart.test.ts.'adds' calls 'vitest'.test | test/fixtures.ts.authed", tree.LinksOf("test/cart.test.ts"));
        Assert.Contains("test/cart.test.ts.'again' calls test/fixtures.ts.twice", tree.LinksOf("test/cart.test.ts"));
        Assert.Contains("test/cart.test.ts.'adds' calls src/cart.ts.add", tree.LinksOf("test/cart.test.ts"));
        Assert.Contains("test/cart.test.ts.'again' calls src/cart.ts.add", tree.LinksOf("test/cart.test.ts"));
    }

    /// <summary>
    /// A configuration above that includes a test the project's own leaves out is the test's, and what it is bound by is that one's options; one that does not
    /// read leaves lacking the project whose test it may be of, and no other.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AConfigurationAboveTheProjects_IsATestsOwn_AndOneThatDoesNotRead_LeavesItsProjectAlone(string major)
    {
        using var tree = new TypeScriptTrees();
        tree.Install(major).Write("package.json", Module)
            .Write("tsconfig.json", """{ "files": [], "references": [{ "path": "./one" }] }""")
            .Write("tsconfig.spec.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "paths": { "@one/*": ["./one/src/*"] } }, "include": ["one/test"] }""")
            .Write("one/tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "composite": true }, "include": ["src"] }""")
            .Write("one/src/size.ts", "export function size() { return 1; }\n")
            .Write("one/test/size.test.ts", "import { size } from '@one/size.js';\nexport function used() { return size(); }\ntest('one', () => { used(); });\n")
            .Write("two/package.json", Module)
            .Write("two/tsconfig.old.json", """{ "extends": "@gone/base", "include": ["."] }""")
            .Write("two/old.test.ts", "test('old', () => { });\n");

        await tree.BindAsync();

        Assert.Null(tree.Held["one/test/size.test.ts"].Lack);
        Assert.Contains("one/test/size.test.ts.used calls one/src/size.ts.size", tree.LinksOf("one/test/size.test.ts"));
        Assert.Contains("which other tsconfig does is not told", tree.Held["two/old.test.ts"].Lack?.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file that does not parse leaves each other file led to the configuration that includes it bound by that one: the error is of the file, and none of the
    /// configuration's. One of the configuration's own beside it, an option no compiler knows, leaves them lacking as one alone does.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AFileThatDoesNotParse_LeavesTheOthersOfItsConfigurationBound(string major)
    {
        using var tree = new TypeScriptTrees();
        const string Specified = """{ "compilerOptions": { "module": "nodenext", "types": []OPTION }, "include": ["test"] }""";
        tree.Install(major).Write("package.json", Module)
            .Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "composite": true }, "include": ["src"] }""")
            .Write("tsconfig.spec.json", Specified.Replace("OPTION", string.Empty, StringComparison.Ordinal))
            .Write("src/size.ts", "export function size() { return 1; }\n")
            .Write("test/size.test.ts", "import { size } from '../src/size.js';\nexport function used() { return size(); }\ntest('one', () => { used(); });\n")
            .Write("test/broken.test.ts", "export function half( {\ntest('two', () => { });\n");

        await tree.BindAsync();

        Assert.Null(tree.Held["test/size.test.ts"].Lack);
        Assert.Contains("test/size.test.ts.used calls src/size.ts.size", tree.LinksOf("test/size.test.ts"));

        tree.Write("tsconfig.spec.json", Specified.Replace("OPTION", ", \"noSuchOption\": true", StringComparison.Ordinal));
        await tree.BindAsync();

        Assert.Contains("which other tsconfig does is not told", tree.Held["test/size.test.ts"].Lack?.Why, StringComparison.Ordinal);
    }

    /// <summary>A package of the repository that finds no file leaves lacking the project of the file that imports it, and every other bound, one that imports that file among them.</summary>
    [Fact]
    public async Task APackageNobodyBuilt_LeavesTheProjectThatImportsIt_AndNoOther()
    {
        using var tree = new TypeScriptTrees();
        tree.Install("7").Write("package.json", Module)
            .Write("old/package.json", """{ "name": "@acme/old", "type": "module", "types": "./dist/index.d.ts" }""")
            .Write("tool/package.json", Module).Write("tool/tsconfig.json", Configuration).Write("tool/use.ts", "import { gone } from '@acme/old';\nexport const used = gone;\n")
            .Write("app/package.json", Module).Write("app/tsconfig.json", Configuration).Write("app/run.ts", "import { used } from '../tool/use.js';\nexport const ran = used;\n")
            .Write("web/package.json", Module).Write("web/tsconfig.json", Configuration).Write("web/one.ts", "export function one() { return 1; }\nexport function two() { return one(); }\n");
        Directory.CreateDirectory(tree.Tree.Combine("node_modules", "@acme"));
        TestLinks.DirectoryLink(tree.Tree.Combine("node_modules", "@acme", "old"), tree.Tree.Combine("old"));

        await tree.BindAsync();

        Assert.Equal("tool/tsconfig.json", tree.Held["tool/use.ts"].Lack?.Project);
        Assert.Contains("'tool/use.ts' imports '@acme/old', a package of this repository ('old/package.json')", tree.Held["tool/use.ts"].Lack?.Why, StringComparison.Ordinal);
        Assert.Null(tree.Held["app/run.ts"].Lack);
        Assert.Equal(["app/run.ts.ran uses tool/use.ts.used"], tree.LinksOf("app/run.ts"));
        Assert.Null(tree.Held["web/one.ts"].Lack);
        Assert.Equal(["web/one.ts.two calls web/one.ts.one"], tree.LinksOf("web/one.ts"));

        // A sync of one file asks again what lacks, and none of what imports that.
        tree.Write("web/one.ts", "export function one() { return 2; }\nexport function two() { return one(); }\n");
        await tree.BindAsync("web/one.ts", "tool/use.ts");
        Assert.Equal(["tool/use.ts", "web/one.ts"], tree.Answered.Keys.Order(StringComparer.Ordinal));
        Assert.NotNull(tree.Held["tool/use.ts"].Lack);

        // Once the package is built, what imports the file that lacked for it is asked too.
        tree.Tree.WriteFile("old/dist/index.d.ts", "export declare const gone: number;\n");
        await tree.BindAsync("tool/use.ts");
        Assert.Equal(["app/run.ts", "tool/use.ts"], tree.Answered.Keys.Order(StringComparer.Ordinal));
        Assert.Null(tree.Held["tool/use.ts"].Lack);
    }

    /// <summary>A JavaScript file larger than the server reads by itself is shown to it at a sync that does not ask of it too, so what imports it stays bound.</summary>
    [Fact]
    public async Task AJavaScriptFileOfMoreThanFourMegabytes_IsShown_WhetherAskedOrNot()
    {
        using var tree = new TypeScriptTrees();
        tree.Install("6").Write("package.json", Module).Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "allowJs": true }, "include": ["*.js", "*.ts"] }""")
            .Write("big.js", "export function big() { return 1; }\n" + string.Concat(Enumerable.Repeat("// " + new string('x', 1021) + "\n", 4200)))
            .Write("use.ts", "import { big } from './big.js';\nexport function use() { return big(); }\n");
        await tree.BindAsync();
        Assert.Contains("use.ts.use calls big.js.big", tree.LinksOf("use.ts"));

        tree.Write("use.ts", "import { big } from './big.js';\nexport function use() { return big() + 1; }\n");
        await tree.BindAsync("use.ts");

        Assert.Equal(["use.ts"], tree.Answered.Keys);
        Assert.Contains("use.ts.use calls big.js.big", tree.LinksOf("use.ts"));
    }

    /// <summary>A member a library adds to a framework's word makes a test no title of which is told, so its file is run; one of the framework's own that makes none, none.</summary>
    [Fact]
    public async Task AMemberALibraryAddsToAFrameworksWord_MakesATestWithNoTitle()
    {
        using var tree = new TypeScriptTrees();
        tree.Install("7").Write("package.json", Module).Write("tsconfig.json", Configuration)
            .Write("src/cart.ts", "export function add() { return 1; }\n")
            .Write("test/cart.test.ts", "import { it } from '@effect/vitest';\nimport { add } from '../src/cart.js';\nit.effect('adds', () => { add(); });\n");
        tree.Tree.WriteFile("node_modules/@effect/vitest/package.json", """{ "name": "@effect/vitest", "version": "1.0.0", "types": "index.d.ts" }""");
        tree.Tree.WriteFile("node_modules/@effect/vitest/index.d.ts", "export declare const it: { (name: string, run: () => void): void; effect(name: string, run: () => void): void };\n");

        await tree.BindAsync();

        Assert.Equal([("'adds'", null)], tree.Held["test/cart.test.ts"].Nodes.Where(node => node.Test).Select(node => (node.Name, node.Listed?.Name)));
        Assert.Contains("test/cart.test.ts.'adds' calls src/cart.ts.add", tree.LinksOf("test/cart.test.ts"));
        Assert.Contains("3 library-test", tree.MarksOf("test/cart.test.ts"));
    }

    /// <summary>
    /// What answers a member written inside a type that gives it no node of its own is linked from the type, to which a call of the member is; and a type a class
    /// implements is asked of whatever its text holds.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AMemberWithNoNode_IsAnsweredThroughItsType(string major)
    {
        using var tree = new TypeScriptTrees();
        tree.Install(major).Write("package.json", Module).Write("tsconfig.json", Configuration)
            .Write("repo.ts", """
                export type Repo = Readonly<{ find(id: number): string }>;
                export type Shape = { kind: 'c'; area(): number } | { kind: 's'; area(): number };
                export type Api<At extends string> = { get(at: At): string; put(): void };
                export class Sql implements Repo { find() { return ''; } }
                export const circle: Shape = { kind: 'c', area() { return 1; } };
                export class Users implements Pick<Api<'https://example.org'>, 'get'> { get() { return ''; } } export class After implements Repo { find() { return ''; } }
                export function call(repo: Repo, shape: Shape) { return repo.find(1) + shape.area(); }
                """);

        await tree.BindAsync();

        Assert.Equal([
            "repo.ts.Api.get dispatches repo.ts.Users.get",
            "repo.ts.Repo dispatches repo.ts.After.find",
            "repo.ts.Repo dispatches repo.ts.Sql.find",
            "repo.ts.Shape dispatches repo.ts.circle",
        ], tree.LinksOf("repo.ts").Where(link => link.Contains(" dispatches ", StringComparison.Ordinal)));
        Assert.Contains("repo.ts.call calls repo.ts.Repo", tree.LinksOf("repo.ts"));
    }

    /// <summary>A package marked for nothing said its source is led there once its build writes what says it, with no file of the graph changed for it; and a member brackets call past a <c>!</c> is asked as any.</summary>
    [Fact]
    public async Task ABuildThatSaysTheSource_TakesTheMarkAway()
    {
        using var tree = new TypeScriptTrees();
        tree.Install("7").Write("package.json", Module).Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "strict": true }, "include": ["web"] }""")
            .Write("core/package.json", """{ "name": "@acme/core", "type": "module", "types": "./dist/cart.d.ts" }""")
            .Write("core/src/cart.ts", "export class Cart { add() { return 1; } }\n")
            .Write("web/use.ts", "import { Cart } from '@acme/core';\nexport function use(cart: Cart | null) { return cart!['add'](); }\n").Write("web/apart.ts", "export const apart = 1;\n");
        tree.Tree.WriteFile("core/dist/cart.d.ts", "export declare class Cart {\n    add(): number;\n}\n");
        Directory.CreateDirectory(tree.Tree.Combine("node_modules", "@acme"));
        TestLinks.DirectoryLink(tree.Tree.Combine("node_modules", "@acme", "core"), tree.Tree.Combine("core"));
        await tree.BindAsync();
        Assert.Contains("1 unplaced", tree.MarksOf("web/use.ts"));

        tree.Tree.WriteFile("core/dist/cart.d.ts.map", """{ "version": 3, "file": "cart.d.ts", "sources": ["../src/cart.ts"], "names": [], "mappings": "" }""");
        tree.Write("web/apart.ts", "export const apart = 2;\n");
        await tree.BindAsync("web/apart.ts");

        Assert.Empty(tree.MarksOf("web/use.ts"));
        Assert.Contains("web/use.ts.use calls core/src/cart.ts.Cart.add", tree.LinksOf("web/use.ts"));
    }

    /// <summary>What an install brings is seen where the package manager writes no record of it in node_modules, as Bun does not, and where Yarn 1 writes its own.</summary>
    [Theory]
    [InlineData("node_modules/left/package.json", """{ "name": "left", "version": "2.0.0" }""")]
    [InlineData("node_modules/.yarn-integrity", "two")]
    public async Task AnInstall_HasEveryFileAskedAgain(string moved, string text)
    {
        using var tree = new TypeScriptTrees();
        tree.Install("7").Write("package.json", Module).Write("tsconfig.json", Configuration).Write("one.ts", "export const one = 1;\n").Write("two.ts", "export const two = 1;\n");
        tree.Tree.WriteFile("node_modules/left/package.json", """{ "name": "left", "version": "1.0.0" }""");
        await tree.BindAsync();
        tree.Write("one.ts", "export const one = 2;\n");
        await tree.BindAsync("one.ts");
        Assert.Equal(["one.ts"], tree.Answered.Keys);

        tree.Tree.WriteFile(moved, text);
        tree.Write("one.ts", "export const one = 3;\n");
        await tree.BindAsync("one.ts");
        Assert.Equal(["one.ts", "two.ts"], tree.Answered.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>A worktree kept in a checkout whose node_modules holds TypeScript of <paramref name="major"/> and a link to its own copy of the package <c>@acme/core</c>, which holds a member no more in the worktree.</summary>
    private static TypeScriptTrees Worktree(string major)
    {
        var tree = new TypeScriptTrees { At = ".worktrees/one" };
        TypeScriptTrees.InstallIn(tree.Tree.Path, major);
        tree.Tree.WriteFile(".git/HEAD", "ref: refs/heads/main\n");
        tree.Tree.WriteFile(".worktrees/one/.git", $"gitdir: {tree.Tree.Combine(".git", "worktrees", "one")}\n");
        tree.Tree.WriteFile("packages/core/package.json", Package);
        tree.Tree.WriteFile("packages/core/src/index.ts", "export class Cart {\n\n\n  removed() { return 1; }\n}\nexport const one = 1;\n");
        Directory.CreateDirectory(tree.Tree.Combine("node_modules", "@acme"));
        TestLinks.DirectoryLink(tree.Tree.Combine("node_modules", "@acme", "core"), tree.Tree.Combine("packages", "core"));
        return tree.Write("package.json", Module).Write("tsconfig.json", Configuration).Write("packages/core/package.json", Package);
    }
}
