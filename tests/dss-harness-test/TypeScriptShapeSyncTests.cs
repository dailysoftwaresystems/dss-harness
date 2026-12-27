using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A change asks the files whose code takes what moved of what others show, and no other; and leaves the graph a whole build of the same tree makes, whatever the change is: each kind of tie between two
/// files is changed here in each way it may be, one after the other, and each time the graph is held to a whole build's.
/// </summary>
public sealed class TypeScriptShapeSyncTests
{
    /// <summary>The files every row starts from.</summary>
    private static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>
    {
        ["src/base.ts"] = "export class Base {\n  size() { return 1; }\n  name = 'base';\n}\n",
        ["src/cart.ts"] = "import { Base } from './base.js';\nfunction one() { return 1; }\nexport class Cart extends Base {\n  total() { return one(); }\n}\nexport interface Kind { run(): number; }\nexport function free() { return 1; }\n",
        ["src/make.ts"] = "import { Cart } from './cart.js';\nexport function make() { const cart = new Cart(); return cart; }\nexport function plain() { return 1; }\n",
        ["src/held.ts"] = "function add() { return 1; }\nfunction sum() { return 2; }\nexport const held = { add, run: () => add() };\nexport const other = { sum };\n",
        ["src/index.ts"] = "export * from './make.js';\nexport { held as kept } from './held.js';\nexport { default as first } from './first.js';\nexport * as carts from './cart.js';\n",
        ["src/first.ts"] = "export default function first() { return { deep: { value: 1 } }; }\n",
        ["src/use.ts"] = "import { make, kept } from './index.js';\nexport function use() { return make().size() + make().total() + kept.add() + kept.run(); }\n",
        ["src/whole.ts"] = "import * as all from './index.js';\nexport function whole() { return all.first().deep.value + all.plain() + new all.carts.Cart().total(); }\n",
        ["src/kind.ts"] = "import type { Kind } from './cart.js';\nexport class Runs implements Kind { run() { return 1; } }\nexport function runs(kind: Kind) { return kind.run(); }\n",
        ["src/script.js"] = "/** @param {import('./cart.js').Cart} cart */\nexport function script(cart) { return cart.total(); }\nexport const made = { script };\n",
        ["src/late.ts"] = "export async function late() { return (await import('./first.js')).default().deep; }\n",
        ["src/plain.ts"] = "import { plain } from './make.js';\nexport function takesPlain() { return plain(); }\n",
        ["src/apart.ts"] = "export function apart() { return 1; }\n",
        ["src/auto.d.ts"] = "export {};\ndeclare global { const brought: typeof import('./brought.js'); }\n",
        ["src/brought.ts"] = "import { one } from './one.js';\nfunction add() { return 1; }\nfunction sum() { return 1; }\nexport const held = { count: add };\nexport const kept = { sum, one };\n",
        ["src/uses.ts"] = "export function uses() { return brought.held.count() + brought.kept.one.size(); }\n",
        ["src/main.ts"] = "import { use } from './use.js';\nconst { deep } = { deep: use };\ndeep();\nexport const main = deep;\n",
        ["src/ofMain.ts"] = "import { main } from './main.js';\nexport function ofMain() { return main(); }\n",
        ["src/types.d.ts"] = "type Held = import('./cart.js').Cart;\n",
        ["src/typed.ts"] = "import { Cart } from './cart.js';\nexport const typed: Held = new Cart();\n",
        ["src/maker.ts"] = "import { Cart } from './cart.js';\nexport function maker(): Held { return new Cart(); }\n",
        ["src/byMaker.ts"] = "import { maker } from './maker.js';\nexport const byMaker = maker();\n",
        ["src/ofMaker.ts"] = "import { byMaker } from './byMaker.js';\nexport function ofMaker() { return byMaker.total(); }\n",
        ["src/ofTyped.ts"] = "import { typed } from './typed.js';\nexport function ofTyped() { return typed.total(); }\n",
        ["src/found.js"] = "import { one, two } from './one.js';\n/** @returns {any} */\nfunction find() { return [one, two]; }\nexport function found() { return /** @type {typeof one} */ (find()); }\n",
        ["src/ofFound.ts"] = "import { found } from './found.js';\nexport function ofFound() { return found().size(); }\n",
        ["src/one.ts"] = "function add() { return 1; }\nfunction sum() { return 1; }\nexport const one = { size: add };\nexport const two = { size: sum };\n",
        ["src/between.ts"] = "import { one, two } from './one.js';\nfunction same<T>(held: T) { return held; }\nexport function between() { return one; }\nexport const spread = { ...one };\nexport const same1 = same(one);\nexport const given = one;\nexport default between();\nexport const names = [two];\nexport function apart2() { return 1; }\n",
        ["src/far.ts"] = "import first, { between, spread, same1, given } from './between.js';\nexport function far() { return between().size() + spread.size() + same1.size() + given.size() + first.size(); }\n",
    };

    /// <summary>Each run of changes: the file, what is written in place of what, and the files asked, where the row says them.</summary>
    public static TheoryData<string, string> Runs { get; } = new(((string[])["6", "7"]).SelectMany(major => Changes.Keys.Select(run => (major, run))));

    private static Dictionary<string, (string File, string Was, string Now, string? Asked)[]> Changes => new()
    {
        ["bodies"] =
        [
            ("src/base.ts", "return 1;", "return 2;", "base.ts"),
            ("src/cart.ts", "return one();", "const kept = one(); return kept;", "cart.ts"),
            ("src/make.ts", "const cart = new Cart(); return cart;", "return new Cart();", "make.ts"),
            ("src/cart.ts", "function one() { return 1; }", "// moved\n\nfunction one() { return 1; }\nfunction more() { return 1; }", "cart.ts"),
            ("src/held.ts", "run: () => add()", "run: () => { return add(); }", "held.ts"),
            ("src/main.ts", "\ndeep();\n", "\ndeep();\ndeep();\n", "main.ts"),
        ],
        ["members"] =
        [
            ("src/base.ts", "size() { return 1; }", "size() { return 1; }\n  more() { return 1; }", null),
            ("src/cart.ts", "total() { return one(); }", "total() { return one(); }\n  size() { return 2; }", null),
            ("src/cart.ts", "total() { return one(); }", "total() { return `${one()}`; }", null),
            ("src/base.ts", "  size() { return 1; }\n", "", null),
            ("src/cart.ts", "  size() { return 2; }\n", "", null),
        ],
        ["constructors"] =
        [
            ("src/base.ts", "  name = 'base';\n", "  name = 'base';\n  constructor() { void 1; }\n", null),
            ("src/base.ts", "void 1;", "void 2;", "base.ts"),
            ("src/cart.ts", "  total() {", "  constructor() { super(); }\n  total() {", null),
            ("src/cart.ts", "  constructor() { super(); }\n", "", null),
            ("src/base.ts", "  constructor() { void 2; }\n", "", null),
        ],
        ["given"] =
        [
            ("src/held.ts", "{ add, run:", "{ add: sum, run:", null),
            ("src/held.ts", "add: sum, run:", "add, run:", null),
            ("src/held.ts", "run: () => add()", "run: add", null),
            ("src/held.ts", "export const other = { sum };", "export const other = { sum: add };", "held.ts"),
            ("src/held.ts", "export const held = { add, run: add };", "const made = { add, run: add };\nexport const held = made;", null),
        ],
        ["ignored"] =
        [
            ("src/brought.ts", "function add() { return 1; }", "function add() { return 2; }", "brought.ts"),
            ("src/brought.ts", "count: add", "count: sum", null),
            ("src/one.ts", "one = { size: add }", "one = { size: sum }", null),
            ("src/brought.ts", "held = { count: sum }", "held = { counted: sum }", null),
        ],
        ["globals"] =
        [
            ("src/cart.ts", "total() { return one(); }", "total() { return 2; }", "cart.ts"),
            ("src/cart.ts", "export class Cart extends Base {\n  total() { return 2; }\n}", "export class Before extends Base {\n  total() { return 2; }\n}\nexport class Cart extends Before { }", null),
        ],
        ["unnamed"] =
        [
            ("src/found.js", "typeof one", "typeof two", null),
            ("src/one.ts", "one = { size: add }", "one = { size: sum }", null),
            ("src/one.ts", "one = { size: sum }", "one = { size: () => 1 }", null),
            ("src/between.ts", "return held; }", "const kept = held; return kept; }", "between.ts far.ts"),
            ("src/between.ts", "return one;", "return two;", null),
            ("src/between.ts", "function apart2() { return 1; }", "function apart2() { return 2; }", "between.ts"),
            ("src/between.ts", "{ ...one }", "{ ...two }", null),
            ("src/one.ts", "two = { size: sum }", "two = { size: add }", null),
        ],
        ["names"] =
        [
            ("src/make.ts", "export function plain() { return 1; }", "export function plain() { return 1; }\nexport function free() { return 1; }", null),
            ("src/index.ts", "held as kept", "other as kept", null),
            ("src/index.ts", "other as kept", "held as kept", null),
            ("src/index.ts", "export * from './make.js';\n", "export { make } from './make.js';\nexport { free as plain } from './cart.js';\n", null),
            ("src/index.ts", "export { default as first } from './first.js';\n", "", null),
        ],
        ["types"] =
        [
            ("src/first.ts", "{ value: 1 }", "{ value: 1, more: () => 2 }", null),
            ("src/cart.ts", "run(): number;", "run(): string;", null),
            ("src/cart.ts", "export interface Kind { run(): string; }", "export interface Stop { run(): number; }\nexport interface Kind extends Stop { }", null),
            ("src/cart.ts", "extends Base", "", null),
            ("src/cart.ts", "export class Cart  {", "export class Cart extends Base {", null),
        ],
        ["files"] =
        [
            ("src/apart.ts", "export function apart() { return 1; }", "export function apart() { return ''; }\nexport default apart;", "apart.ts"),
            ("src/first.ts", "export default function first()", "export default function second()", null),
            ("src/script.js", "return cart.total();", "return `${cart.total()}`;", "script.js"),
            ("src/make.ts", "export function make() { const cart = new Cart(); return cart; }", "export function make() { const local = { size() { return 1; }, total() { return 2; } }; return local; }", null),
            ("src/make.ts", "import { Cart } from './cart.js';\n", "", null),
        ],
    };

    [Theory]
    [MemberData(nameof(Runs))]
    public async Task EachChange_AsksWhatTakesWhatMoved_AndLeavesAWholeBuildsGraph(string major, string run)
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        var heard = new HeardRunner(graph.Harness.ProcessRunner);
        graph.Own = heard;
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        TypeScriptTrees.InstallIn(graph.Tree, major);
        graph.Exclude("node_modules/", "auto.d.ts");
        graph.Write("package.json", """{ "name": "app", "type": "module" }""");
        graph.Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [], "allowJs": true, "checkJs": true, "strict": true, "target": "es2022" }, "include": ["src"] }""");

        foreach (var (path, text) in Files)
        {
            graph.Write(path, text);
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        var texts = Files.ToDictionary(StringComparer.Ordinal);

        foreach (var (file, was, now, asked) in Changes[run])
        {
            Assert.Contains(was, texts[file], StringComparison.Ordinal);
            texts[file] = texts[file].Replace(was, now, StringComparison.Ordinal);
            graph.Write(file, texts[file]);
            heard.Opened();
            var synced = await graph.SyncAsync();
            var opened = heard.Opened();

            // A tool that failed leaves files bound to nothing, and says why: no fault of what is asked again, and named here.
            Assert.True(synced.Notes.Count == 0, $"'{was}' made '{now}': {string.Join("\n", synced.Notes)}");
            var (edges, digest) = (graph.Symbols().Edges, graph.Manifest().Digest);

            if (asked is not null)
            {
                // What a class is built on is opened to tell what its members answer, and is asked nothing; nor is one git ignores.
                Assert.Equal(asked.Split(' '), opened.Except(asked == "cart.ts" ? ["base.ts"] : run == "ignored" ? ["auto.d.ts"] : []).Order(StringComparer.Ordinal));
            }

            Assert.DoesNotContain("plain.ts", run == "bodies" ? opened : []);
            await graph.SyncAsync(rebuild: true);
            Assert.True(edges.ToHashSet().SetEquals(graph.Symbols().Edges), $"'{was}' made '{now}', asked {string.Join(", ", opened)}: "
                + string.Join("\n", edges.Except(graph.Symbols().Edges).Select(edge => $"no whole build has {edge}").Concat(graph.Symbols().Edges.Except(edges).Select(edge => $"a whole build has {edge}"))));
            Assert.Equal(graph.Manifest().Digest, digest);
        }
    }
}
