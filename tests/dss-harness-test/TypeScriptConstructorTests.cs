using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>What makes a value of a class runs the constructor that is, and what uses a class at all what that does as it is evaluated: by the project's own compiler, through the graph's own sync, so an edit of either chooses the tests that come to it and no other.</summary>
public sealed class TypeScriptConstructorTests
{
    private const string Shop = """
        export class Own {
          items: number;
          constructor(n: number) { this.items = n + 0; }
          use() { return 1; }
          static still() { return 2; }
        }
        export class Below extends Own {}
        export class Far extends Below {}
        export class Chained extends Own { constructor() { super(1); } }
        export class FarChained extends Far { constructor() { super(2); } }
        export class Bare { use() { return 3; } }
        export class Over {
          constructor(a: number);
          constructor(a: string);
          constructor(a: unknown) { void (a ?? 4); }
        }
        export const Expr = class { constructor() { void 5; } };
        export const Named = class Inner { constructor() { void 6; } };
        export class Generic<T> { held?: T; constructor() { void 7; } }
        function start() { return 8; }
        export class Fielded { first = start(); }
        export class Kept {
          static count = 1;
          static { void 10; }
          static one() { return 1; }
          static create() { return new this(); }
          constructor() { void 13; }
        }
        export class Under extends Kept {}
        export function made() { return new Own(1); }
        export function given(of: new (n: number) => Own) { return new of(1); }
        export function hold(of: unknown) { return of; }
        export default Own;
        """;

    private const string Tests = """
        import * as shop from './shop.js';
        import Given from './shop.js';
        import { Own, Below, Far, Chained, FarChained, Bare, Over, Expr, Named, Generic, Fielded, Kept, Under, made, given, hold } from './shop.js';
        import { Area, Wide } from './area.js';
        it('own', () => { new Own(1); });
        it('starred', () => { new shop.Own(1); });
        it('below', () => { new Below(1); });
        it('far', () => { new Far(1); });
        it('chained', () => { new Chained(); });
        it('farchained', () => { new FarChained(); });
        it('defaulted', () => { new Given(1); });
        it('bare', () => { new Bare(); });
        it('over', () => { new Over('a'); });
        it('expr', () => { new Expr(); });
        it('named', () => { new Named(); });
        it('generic', () => { new Generic<number>(); });
        it('fielded', () => { new Fielded(); });
        it('made', () => { made(); });
        it('given', () => { given(Own); });
        it('lent', () => { given(Below); });
        it('still', () => { Own.still(); });
        it('typed', () => { const one: Own | Kept | undefined = undefined; void one; });
        it('area', () => { new Area(1); });
        it('wide', () => { new Wide(1); });
        it('makes', () => { new Kept(); });
        it('creates', () => { Kept.create(); });
        it('reads', () => { void Kept.count; });
        it('runs', () => { Kept.one(); });
        it('holds', () => { hold(Kept); });
        it('asks', () => { void (hold(1) instanceof Kept); });
        it('asksby', () => { void (hold(1) instanceof shop.Kept); });
        it('compares', () => { void (hold(1) === Kept || shop.Kept !== hold(1)); });
        it('cases', () => { switch (hold(1)) { case Kept: break; } });
        it('under', () => { Under.one(); });
        it('apart', () => { });
        """;

    private static readonly (string Path, string Text)[] App =
    [
        ("package.json", """{ "name": "app", "type": "module" }"""),
        ("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "target": "es2022", "strict": true, "types": [] }, "include": ["src"] }"""),
        ("src/runner.d.ts", "declare function it(name: string, run: () => void): void;\n"),
        ("src/shop.ts", Shop), ("src/shop.test.ts", Tests),
        ("src/area.js", "export class Area {\n  constructor(n) { this.n = n + 20; }\n}\nexport class Wide extends Area {}\n"),
        ("src/area.d.ts", "export declare class Area {\n  n: number;\n  constructor(n: number);\n}\nexport declare class Wide extends Area {}\n"),
    ];

    /// <summary>Each edit, by what of the file it writes otherwise, with the tests it chooses.</summary>
    private static readonly (string Path, string Was, string Now, string Chosen)[] Edits =
    [
        ("src/shop.ts", "n + 0", "n + 1", "below chained defaulted far farchained given lent made own starred"),
        ("src/shop.ts", "super(1)", "super(11)", "chained"),
        ("src/shop.ts", "super(2)", "super(12)", "farchained"),
        ("src/shop.ts", "a ?? 4", "a ?? 44", "over"),
        ("src/shop.ts", "void 5", "void 55", "expr"),
        ("src/shop.ts", "void 6", "void 66", "named"),
        ("src/shop.ts", "void 7", "void 77", "generic"),
        ("src/shop.ts", "return 8", "return 88", "fielded"),
        ("src/shop.ts", "void 13", "void 133", "creates holds makes"),
        ("src/shop.ts", "void 10", "void 100", "asks asksby cases compares creates holds makes reads runs under"),
        ("src/shop.ts", "return 2;", "return 22;", "still"),
        ("src/shop.ts", "return 3;", "return 33;", ""),
        ("src/area.js", "n + 20", "n + 21", "area wide"),
        ("src/area.d.ts", "constructor(n: number);", "constructor(n: number, m?: number);", "area wide"),
    ];

    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AConstructorAndAStaticBlock_AreReachedByWhatRunsThem_AndByNothingElse(string major)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        TypeScriptTrees.InstallIn(graph.Tree, major);
        await SyncAsync(graph, App);

        Assert.Equal(
            Edits.Select(edit => $"{edit.Now}: {edit.Chosen}"),
            await ChosenAsync(graph, App, Edits));

        // Who calls it, as an agent is told: what makes a value by it, and each class that runs it with no constructor of its own.
        string[] callers = [.. graph.Symbols().Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.To == "typescript:src/shop.ts.Own.constructor").Select(edge => edge.From.Replace("typescript:src/", string.Empty, StringComparison.Ordinal)).Distinct().Order(StringComparer.Ordinal)];
        Assert.Equal(
            ["shop.test.ts.'below'", "shop.test.ts.'defaulted'", "shop.test.ts.'far'", "shop.test.ts.'own'", "shop.test.ts.'starred'", "shop.ts.Below", "shop.ts.Chained.constructor", "shop.ts.Far", "shop.ts.FarChained.constructor", "shop.ts.made"],
            callers);
        Assert.DoesNotContain(graph.Symbols().Edges, edge => edge.Kind == CodeEdgeKinds.Calls && edge.From.Contains("Bare", StringComparison.Ordinal));
    }

    /// <summary>A Vue component whose script gives a class out is made as it is mounted, its constructor and what the class above it does run then; and one whose setup makes a value runs that one's.</summary>
    [Fact]
    public async Task AComponentThatIsAClass_RunsItsConstructorAsItIsMounted()
    {
        (string Path, string Text)[] files =
        [
            App[0], App[2],
            ("tsconfig.json", """{ "compilerOptions": { "module": "esnext", "moduleResolution": "bundler", "target": "es2022", "strict": true, "types": [] }, "include": ["src"] }"""),
            ("src/base.ts", "export class Vue { kept = 1; constructor() { void 3; } }\nexport function mount(of: unknown) { return of; }\nexport class Store { constructor() { void 7; } }\n"),
            ("src/Cart.vue", "<script lang=\"ts\">\nimport { Vue } from './base.js';\nexport default class Cart extends Vue {\n  constructor() { super(); void 5; }\n}\n</script>\n<template><p>x</p></template>\n"),
            ("src/Shop.vue", "<script setup lang=\"ts\">\nimport { Store } from './base.js';\nconst store = new Store();\n</script>\n<template><p>{{ store }}</p></template>\n"),
            ("src/cart.test.ts", "import Cart from './Cart.vue';\nimport Shop from './Shop.vue';\nimport { mount } from './base.js';\nit('mounts', () => { mount(Cart); });\nit('news', () => { new Cart(); });\nit('shop', () => { mount(Shop); });\nit('apart', () => { });\n"),
        ];
        (string Path, string Was, string Now, string Chosen)[] edits =
        [
            ("src/Cart.vue", "void 5", "void 55", "mounts news"),
            ("src/base.ts", "void 3", "void 33", "mounts news"),
            ("src/base.ts", "kept = 1", "kept = 2", "mounts news"),
            ("src/base.ts", "void 7", "void 77", "shop"),
        ];
        using var graph = await CodebaseGraphTree.CreateAsync();
        TypeScriptTrees.InstallVueIn(graph.Tree);
        await SyncAsync(graph, files);

        Assert.Equal(edits.Select(edit => $"{edit.Now}: {edit.Chosen}"), await ChosenAsync(graph, files, edits));
    }

    private static async Task SyncAsync(CodebaseGraphTree graph, (string Path, string Text)[] files)
    {
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Exclude("node_modules");

        foreach (var (path, text) in files)
        {
            graph.Write(path, text);
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
    }

    /// <summary>What each of <paramref name="edits"/>, made alone, chooses: the titles, or what is lacking.</summary>
    private static async Task<List<string>> ChosenAsync(CodebaseGraphTree graph, (string Path, string Text)[] files, (string Path, string Was, string Now, string Chosen)[] edits)
    {
        var chosen = new List<string>();

        foreach (var (path, was, now, _) in edits)
        {
            var text = files.First(file => file.Path == path).Text;
            Assert.Equal(2, text.Split(was).Length);
            graph.Write(path, text.Replace(was, now, StringComparison.Ordinal));
            var asked = (await OlderSideTests.AskAsync(graph, path)).Answer;
            chosen.Add($"{now}: {string.Join(' ', asked.Lacking.Select(lack => lack.ToString()).Concat(asked.Tests.Select(test => test.Test.Qualified[(test.Test.Qualified.IndexOf('\'', StringComparison.Ordinal) + 1)..^1]).Order(StringComparer.Ordinal)))}");
            graph.Write(path, text);
        }

        await graph.SyncAsync();
        return chosen;
    }
}
