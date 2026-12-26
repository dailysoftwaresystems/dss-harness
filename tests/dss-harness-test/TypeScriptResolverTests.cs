using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>TypeScript and JavaScript are linked by what the project's own compiler binds, and by nothing else (<see cref="TypeScriptResolver"/>).</summary>
public sealed class TypeScriptResolverTests : IDisposable
{
    private const string Configuration = """{ "compilerOptions": { "target": "es2022", "module": "nodenext", "strict": true, "types": [], "allowJs": true, "jsx": "preserve" }, "include": ["src"] }""";

    private readonly TypeScriptTrees _tree = new();

    public void Dispose() => _tree.Dispose();

    private TypeScriptTrees Project(string major) => _tree.Install(major).Write("package.json", """{ "name": "app", "type": "module" }""").Write("tsconfig.json", Configuration);

    /// <summary>Every kind of link, each by what the compiler bound; a name alike elsewhere is linked to nothing.</summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task EachName_IsLinkedToWhatTheCompilerBinds_AndNothingByItsSpelling(string major)
    {
        Project(major)
            .Write("src/shape.ts", """
                export interface Shape { size(): number; name: string; }
                export abstract class Base { abstract area(): number; twice() { return this.area() * 2; } }
                export class Square extends Base implements Shape {
                  name = "square";
                  constructor(private side: number) { super(); }
                  size() { return this.side; }
                  area() { return this.side * this.side; }
                }
                export function make(side: number): Shape { return new Square(side); }
                """)
            .Write("src/other.ts", """
                export class Lone { size() { return 1; } lonely() { return 2; } }
                export function lonely() { return 3; }
                """)
            .Write("src/use.ts", """
                import { make, Square, type Shape } from "./shape.js";
                declare const untyped: any;
                export const literal: Shape = { name: "one", size() { return 3; } };
                export function through(shape: Shape) { return shape.size(); }
                export function direct() { return new Square(2).size() + through(make(1)); }
                export function loose() { return untyped.lonely(); }
                export class Cube extends Square { size() { return super.size() * 6; } }
                """);

        await _tree.BindAsync();

        Assert.Equal([
            "src/shape.ts.Base.twice calls src/shape.ts.Base.area",
            "src/shape.ts.Shape.name dispatches src/shape.ts.Square.name",
            "src/shape.ts.Shape.size dispatches src/shape.ts.Square.size",
            "src/shape.ts.Square implements src/shape.ts.Shape",
            "src/shape.ts.Square inherits src/shape.ts.Base",
            "src/shape.ts.Square.area overrides src/shape.ts.Base.area",
            "src/shape.ts.Square.area uses src/shape.ts.Square.side",
            "src/shape.ts.Square.constructor calls src/shape.ts.Base by src/shape.ts.Base",
            "src/shape.ts.Square.size uses src/shape.ts.Square.side",
            "src/shape.ts.make calls src/shape.ts.Square.constructor by src/shape.ts.Square.constructor",
            "src/shape.ts.make instantiates src/shape.ts.Square by src/shape.ts.Square.constructor",
            "src/shape.ts.make references (type) src/shape.ts.Shape",
        ], _tree.LinksOf("src/shape.ts"));
        Assert.Equal([
            "src/shape.ts.Shape.size dispatches src/use.ts.Cube.size",
            "src/shape.ts.Shape.size dispatches src/use.ts.literal",
            "src/use.ts.Cube calls src/shape.ts.Square.constructor",
            "src/use.ts.Cube inherits src/shape.ts.Square",
            "src/use.ts.Cube.size calls src/shape.ts.Square.size",
            "src/use.ts.Cube.size overrides src/shape.ts.Square.size",
            "src/use.ts.direct calls src/shape.ts.Square.constructor by src/shape.ts.Square.constructor",
            "src/use.ts.direct calls src/shape.ts.Square.size",
            "src/use.ts.direct calls src/shape.ts.make",
            "src/use.ts.direct calls src/use.ts.through",
            "src/use.ts.direct instantiates src/shape.ts.Square by src/shape.ts.Square.constructor",
            "src/use.ts.literal references (type) src/shape.ts.Shape",
            "src/use.ts.loose uses src/use.ts.untyped",
            "src/use.ts.through calls src/shape.ts.Shape.size",
            "src/use.ts.through references (type) src/shape.ts.Shape",
        ], _tree.LinksOf("src/use.ts"));
        Assert.Empty(_tree.LinksOf("src/other.ts"));
        Assert.Equal(["6 any-value"], _tree.MarksOf("src/use.ts"));
        Assert.Empty(_tree.MarksOf("src/shape.ts"));
    }

    /// <summary>
    /// JavaScript is bound by the same compiler, its CommonJS modules, its markup's components and what its tests call among it;
    /// a member of an untyped value, a module that is nowhere and one a mock names are said and linked to nothing, though a
    /// declaration of that name stands beside.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task JavaScript_ItsMarkupAndItsTests_AreBound_AndWhatHasNoType_IsSaid(string major)
    {
        _tree.Install(major).Write("package.json", """{ "name": "app" }""").Write("jsconfig.json", """{ "compilerOptions": { "module": "nodenext", "jsx": "preserve", "types": [] } }""")
            .Write("lib/area.js", """
                class Area { of(side) { return side * side; } }
                function twice(value) { return value * 2; }
                module.exports = { Area, twice };
                """)
            .Write("lib/loose.js", """
                const { Area, twice } = require('./area');
                const gone = require('./gone');
                function use(any) { return any.of(2) + new Area().of(twice(3)); }
                module.exports = { use };
                """)
            .Write("lib/view.jsx", """
                import './view.css';
                export function Button(props) { return <button className="big">{props.text}</button>; }
                export const Page = () => <div><Button text="go" /></div>;
                """)
            .Write("lib/view.css", ".big { color: red; }")
            .Write("lib/area.test.js", """
                const { twice } = require('./area');
                jest.mock('./loose');
                describe('area', () => {
                  it('doubles', () => { expect(twice(2)).toBe(4); });
                });
                """);

        await _tree.BindAsync();

        Assert.Equal([
            "lib/loose.js.(module) references lib/area.js.Area",
            "lib/loose.js.(module) uses lib/area.js.Area",
            "lib/loose.js.(module) uses lib/area.js.twice",
            "lib/loose.js.(module) uses lib/loose.js.use",
            "lib/loose.js.use calls lib/area.js.Area.of",
            "lib/loose.js.use calls lib/area.js.twice",
            "lib/loose.js.use instantiates lib/area.js.Area by lib/area.js.Area",
        ], _tree.LinksOf("lib/loose.js"));
        Assert.Equal(["2 unfound-module", "3 any-value"], _tree.MarksOf("lib/loose.js"));
        Assert.Equal(["lib/view.jsx.Button uses ?", "lib/view.jsx.Page calls lib/view.jsx.Button"], _tree.LinksOf("lib/view.jsx"));
        var styled = Assert.Single(_tree.Held["lib/view.jsx"].References, reference => reference.Styles);
        Assert.Equal((".big", null), (styled.Name, styled.Targets));
        Assert.Equal(["./view.css"], _tree.Held["lib/view.jsx"].Imports.Select(import => import.Target));
        Assert.Equal(["lib/area.test.js.'area'.'doubles' calls lib/area.js.twice", "lib/area.test.js.(module) uses lib/area.js.twice"], _tree.LinksOf("lib/area.test.js"));
        Assert.Equal(["2 any-value", "2 mocked-module", "2 undeclared-name", "4 any-value", "4 undeclared-name"], _tree.MarksOf("lib/area.test.js").Order(StringComparer.Ordinal));
        Assert.Equal(["area.js"], _tree.Held["lib/area.test.js"].Imports.Select(import => import.Target));
    }

    /// <summary>
    /// A change binds the files that reach the changed one through their imports, at any remove, and no other; a file come where a
    /// module's name found none binds the file that names it; a configuration that changed binds every file.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AChange_BindsWhatReachesIt_AndNoOther(string major)
    {
        Project(major)
            .Write("src/first.ts", "export function first() { return 1; }\n")
            .Write("src/second.ts", "import { first } from './first.js';\nexport const second = first();\n")
            .Write("src/third.ts", "import { second } from './second.js';\nexport const third = second.toFixed();\n")
            .Write("src/apart.ts", "export function apart() { return 1; }\n")
            .Write("src/waiting.ts", "import { late } from './late.js';\nexport const waited = late();\n");
        await _tree.BindAsync();
        Assert.Equal(5, _tree.Answered.Count);
        Assert.Equal(["1 unfound-module"], _tree.MarksOf("src/waiting.ts"));

        _tree.Write("src/first.ts", "export function first() { return 'one'; }\n");
        await _tree.BindAsync("src/first.ts");
        Assert.Equal(["src/first.ts", "src/second.ts", "src/third.ts"], _tree.Answered.Keys.Order(StringComparer.Ordinal));

        _tree.Write("src/late.ts", "export function late() { return 1; }\n");
        await _tree.BindAsync("src/late.ts");
        Assert.Equal(["src/late.ts", "src/waiting.ts"], _tree.Answered.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["src/waiting.ts.waited calls src/late.ts.late"], _tree.LinksOf("src/waiting.ts").Where(link => link.Contains(" calls ", StringComparison.Ordinal)));

        _tree.Write("src/late.ts", null);
        await _tree.BindAsync("src/late.ts");
        Assert.Equal(["1 unfound-module"], _tree.MarksOf("src/waiting.ts"));

        _tree.Write("tsconfig.json", Configuration.Replace("es2022", "es2023", StringComparison.Ordinal));
        await _tree.BindAsync("tsconfig.json");
        Assert.Equal(5, _tree.Answered.Count);
    }

    /// <summary>A project with no TypeScript is lacking whole, by its folder and how it gets one, though its names could be matched by their spelling; one beside it that has one is bound.</summary>
    [Fact]
    public async Task AProjectWithNoTypeScript_IsLackingWhole()
    {
        _tree.Write("web/package.json", "{}")
            .Write("web/one.js", "export function one() { return 1; }\n")
            .Write("web/two.js", "import { one } from './one.js';\none();\n");

        await _tree.BindAsync();

        Assert.Equal(["web/one.js", "web/two.js"], _tree.Answered.Keys.Order(StringComparer.Ordinal));
        Assert.All(_tree.Held.Values, file => Assert.Equal(
            new ExtractLack("typescript", "no TypeScript is installed for it: no node_modules from 'web' up to the tree's root holds one - " + TypeScriptCompilers.Installing) { Project = "web/package.json" }, file.Lack));
        Assert.All(_tree.Held.Values, file => Assert.All(file.References, reference => Assert.Empty(reference.Targets!)));
    }

    /// <summary>
    /// The version a side of a change holds is bound with its own texts, and what imports them, nothing written: a call goes to what
    /// the version declares, one of a file the version holds none of to nothing, though that file stands in the tree.
    /// </summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AVersion_IsBoundByItsOwnTexts(string major)
    {
        Project(major)
            .Write("src/first.ts", "export function now() { return 1; }\n")
            .Write("src/added.ts", "export function added() { return 1; }\n")
            .Write("src/use.ts", "import * as first from './first.js';\nimport { added } from './added.js';\nexport const used = first.now() + added();\n")
            .Write("src/apart.ts", "export const apart = 1;\n");
        await _tree.BindAsync();

        var bound = await _tree.BindVersionAsync(new()
        {
            ["src/first.ts"] = "export function before() { return 1; }\n",
            ["src/added.ts"] = null,
            ["src/use.ts"] = "import * as first from './first.js';\nimport { added } from './added.js';\nexport const used = first.before() + added();\n",
        });

        Assert.Equal(["src/first.ts", "src/use.ts"], bound.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("src/use.ts.used calls src/first.ts.before", TypeScriptTrees.LinksOf(bound["src/use.ts"]));
        Assert.DoesNotContain(TypeScriptTrees.LinksOf(bound["src/use.ts"]), link => link.Contains("added", StringComparison.Ordinal));
        Assert.Equal(["2 unfound-module"], bound["src/use.ts"].Dynamic.Select(mark => $"{mark.Line} {mark.Kind}"));
    }

    /// <summary>
    /// A test that did not change is bound on the older side of a change of the file it calls, to the declaration the change removed,
    /// renamed or gave another type.
    /// </summary>
    [Theory]
    [InlineData("6", "export function other() { return 1; }\n")]
    [InlineData("7", "export function other() { return 1; }\n")]
    [InlineData("6", "export function broad(side: number) { return side * side; }\n")]
    [InlineData("7", "export function broad(side: number) { return side * side; }\n")]
    [InlineData("6", "export class area { constructor(readonly side: string) { } }\n")]
    [InlineData("7", "export class area { constructor(readonly side: string) { } }\n")]
    public async Task AnUnchangedTest_IsBoundOnTheOlderSide_ToWhatTheChangeTookAway(string major, string now)
    {
        Project(major)
            .Write("src/area.ts", now)
            .Write("src/area.test.ts", "import { area } from './area.js';\ndeclare function it(name: string, run: () => void): void;\nit('is a square', () => { area(2); });\n");
        await _tree.BindAsync();

        var bound = await _tree.BindVersionAsync(new() { ["src/area.ts"] = "export function area(side: number) { return side * side; }\n" });

        Assert.Equal(["src/area.test.ts", "src/area.ts"], bound.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("src/area.test.ts.'is a square' calls src/area.ts.area", TypeScriptTrees.LinksOf(bound["src/area.test.ts"]));
        Assert.All(bound.Values, file => Assert.Null(file.Lack));
    }

    /// <summary>
    /// A file written in place of one of another extension is found by the older one's name: what named that one is not told, and
    /// says so; a file come beside others, whose name none had, is only absent.
    /// </summary>
    [Fact]
    public async Task AFileThatTookAnothersName_LeavesTheOlderSideUntold()
    {
        Project("6")
            .Write("src/area.ts", "export function area() { return 1; }\n")
            .Write("src/area.test.ts", "import { area } from './area.js';\nexport const tested = area();\n");
        await _tree.BindAsync();

        var untold = await Assert.ThrowsAsync<CodeGraphLackingException>(() => _tree.BindVersionAsync(new() { ["src/area.ts"] = null, ["src/area.js"] = "export function area() { return 1; }\n" }));
        Assert.Equal("what named 'src/area.js' before the change is not told: 'src/area.ts' stands now where a module's name found it, and TypeScript finds that one", untold.Message);

        var beside = await _tree.BindVersionAsync(new() { ["src/area.test.ts"] = null, ["src/area.ts"] = "export function area() { return 2; }\n" });
        Assert.Equal(["src/area.ts"], beside.Keys);
    }

    /// <summary>
    /// What a file is asked and what a class inherits are steps of the text's length: twice the code, nested twice as deep, and
    /// twice the classes, each built on the last and answering the first's interface, take twice the steps.
    /// </summary>
    [Fact]
    public async Task TwiceTheCode_TakesTwiceTheSteps()
    {
        static long Read(int deep)
        {
            var text = string.Concat(Enumerable.Repeat("f({ a() { return g(b.c, ", deep)) + "1" + string.Concat(Enumerable.Repeat("); } });\n", deep));
            return DssHarness.Core.Work.Counted(() => Assert.Equal(deep * 5, new JsReading("typescript", "a.ts", text, typescript: true).ReadAsked().Sites.Count));
        }

        Assert.InRange(Read(800), Read(400) * 1.9, Read(400) * 2.1);

        async Task<long> Bound(int classes)
        {
            using var tree = new TypeScriptTrees();
            tree.Install("7").Write("package.json", """{ "name": "app", "type": "module" }""").Write("tsconfig.json", Configuration);
            tree.Write("src/a.ts", "export interface I { m(): void; }\nexport class C0 implements I { m() { } }\n" + string.Concat(Enumerable.Range(1, classes).Select(at => $"export class C{at} extends C{at - 1} {{ m() {{ }} }}\n")));
            var steps = await Task.Run(() => DssHarness.Core.Work.Counted(() => tree.BindAsync().GetAwaiter().GetResult()));
            Assert.Equal(classes, tree.LinksOf("src/a.ts").Count(link => link.Contains(" overrides ", StringComparison.Ordinal)));
            Assert.Equal(classes + 1, tree.LinksOf("src/a.ts").Count(link => link.Contains(" dispatches ", StringComparison.Ordinal)));
            return steps;
        }

        var (few, many) = (await Bound(100), await Bound(200));
        Assert.InRange(many, few * 1.5, few * 2.1);
    }

    /// <summary>
    /// Version 6 is told every file at once, before it is asked of any: it works its program out anew after each message that opens one, so files told one by
    /// one would cost the square of them.
    /// </summary>
    [Fact]
    public async Task EveryFile_IsOpenedInOneMessage_BeforeAnyQuestion()
    {
        var heard = new HeardRunner(new HarnessFactory().ProcessRunner);
        using var tree = new TypeScriptTrees(runner: heard);
        tree.Install("6").Write("package.json", """{ "name": "app", "type": "module" }""").Write("tsconfig.json", Configuration)
            .Write("src/one.ts", "export const one = 1;\n").Write("src/two.ts", "import { one } from './one.js';\nexport const two = one;\n").Write("src/three.ts", "import { two } from './two.js';\nexport const three = two;\n");

        await tree.BindAsync();

        Assert.All(tree.Held.Values, file => Assert.Null(file.Lack));
        var said = heard.Said.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.Clone()).ToList();
        var opening = Assert.Single(said, message => message.GetProperty("command").GetString() is "open" or "updateOpen");
        Assert.Equal(3, opening.GetProperty("arguments").GetProperty("openFiles").GetArrayLength());
        Assert.Equal(1, opening.GetProperty("seq").GetInt32());
        Assert.Contains("--canUseWatchEvents", heard.Started);
    }

    /// <summary>What an object is taken apart into is read of it, whatever name it is given; an object's own data, and what the language itself writes, are nothing's.</summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task ANameTakenApart_IsTheMembers_AndAWordOfTheLanguage_IsNone(string major)
    {
        Project(major)
            .Write("src/size.ts", """
                export interface Size { wide: number; tall: number; }
                export const size: Size = { wide: 1, tall: 2 };
                """)
            .Write("src/use.ts", """
                import { size } from "./size.js";
                export abstract class Taken {
                  static readonly unit = "px" as const;
                  protected abstract area(): number;
                  async wide() { const { wide: across } = size; return across; }
                }
                export function tall({ tall }: typeof size) { return new.target ?? [tall, arguments] satisfies unknown[]; }
                """);

        await _tree.BindAsync();

        Assert.Equal(
            [
                "src/use.ts.Taken.wide uses src/size.ts.Size.wide",
                "src/use.ts.Taken.wide uses src/size.ts.size",
                "src/use.ts.tall uses src/size.ts.Size.tall",
                "src/use.ts.tall uses src/size.ts.size",
            ],
            _tree.LinksOf("src/use.ts"));
        Assert.Empty(_tree.MarksOf("src/use.ts"));
    }

    /// <summary>A project whose JavaScript is more than TypeScript 6's server takes by itself is bound as any, at a sync of one file too, and one beside it by its own configuration.</summary>
    [Fact]
    public async Task AProjectOfMoreJavaScriptThanTheServerTakes_IsBoundAsAny()
    {
        Project("6").Write("src/size.ts", "export function size() { return 1; }\n").Write("src/use.ts", "import { size } from './size.js';\nexport function use() { return size(); }\n")
            .Write("beside/tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [] } }""").Write("beside/one.ts", "export function one() { return 1; }\nexport function two() { return one(); }\n");
        _tree.Tree.WriteFile("src/big.js", "//" + new string('x', 21 * 1024 * 1024));

        await _tree.BindAsync();

        Assert.All(_tree.Held.Values, file => Assert.Null(file.Lack));
        Assert.Equal(["src/use.ts.use calls src/size.ts.size"], _tree.LinksOf("src/use.ts"));
        Assert.Equal(["beside/one.ts.two calls beside/one.ts.one"], _tree.LinksOf("beside/one.ts"));

        _tree.Write("src/use.ts", "import { size } from './size.js';\nexport function use() { return size() + 1; }\n");
        await _tree.BindAsync("src/use.ts");
        Assert.Equal(["src/use.ts.use calls src/size.ts.size"], _tree.LinksOf("src/use.ts"));
    }

    /// <summary>An alias a configuration maps, and a project it references that was never built, lead to the source that declares the name; the same name declared beside it is another's.</summary>
    [Theory]
    [InlineData("6")]
    [InlineData("7")]
    public async Task AnAliasAndAReferencedProject_LeadToTheSource(string major)
    {
        _tree.Install(major).Write("package.json", """{ "name": "app", "type": "module" }""")
            .Write("tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "strict": true, "types": [], "paths": { "@kit/*": ["./kit/src/*"] } }, "include": ["src"], "references": [{ "path": "./kit" }] }""")
            .Write("kit/tsconfig.json", """{ "compilerOptions": { "module": "nodenext", "composite": true, "outDir": "out", "rootDir": "src", "types": [] }, "include": ["src"] }""")
            .Write("kit/src/size.mts", "export function size() { return 1; }\n")
            .Write("src/other.ts", "export function size() { return 2; }\n")
            .Write("src/use.cts", "import type { size as named } from '@kit/size.mjs';\nexport const one = 1;\n")
            .Write("src/use.ts", "import { size } from '@kit/size.mjs';\nexport const used = size();\n");

        await _tree.BindAsync();

        Assert.Equal(["src/use.ts.used calls kit/src/size.mts.size"], _tree.LinksOf("src/use.ts"));
        Assert.Equal(["../kit/src/size.mts"], _tree.Held["src/use.ts"].Imports.Select(import => import.Target));
        Assert.Equal([true], _tree.Held["src/use.cts"].Imports.Select(import => import.TypeOnly));
        Assert.Empty(_tree.MarksOf("src/use.ts"));
    }

    /// <summary>
    /// A TypeScript whose server has no question for the code behind a declaration written beside it, as one before 4.7, still binds the file: to the declaration, saying what it is not led to. The server here is
    /// version 6's own with that one command taken out, so it answers it as it does any it does not know.
    /// </summary>
    [Fact]
    public async Task ACompilerTooOldToLeadToTheCodeOfADeclaration_BindsTheFileToTheDeclaration_AndSaysSo()
    {
        Project("6").Write("src/area.js", "export function area() { return 1; }\n").Write("src/area.d.ts", "export declare function area(): number;\n")
            .Write("src/size.ts", "export function size() { return 1; }\n")
            .Write("src/shop.ts", "import { area } from './area.js';\nimport { size } from './size.js';\nexport const cost = () => area();\nexport const tall = () => size();\n");
        await _tree.BindAsync();
        Assert.Equal(["src/shop.ts.cost calls src/area.js.area | src/area.d.ts.area", "src/shop.ts.tall calls src/size.ts.size"], _tree.LinksOf("src/shop.ts"));
        Assert.Empty(_tree.MarksOf("src/shop.ts"));

        const string Command = "[\"findSourceDefinition\" /* FindSourceDefinition */]:";
        var library = _tree.Tree.Combine("node_modules", "typescript", "lib", "typescript.js");
        var text = await File.ReadAllTextAsync(library, TestContext.Current.CancellationToken);
        Assert.Equal(2, text.Split(Command).Length);
        await File.WriteAllTextAsync(library, text.Replace(Command, "[\"taken out\"]:", StringComparison.Ordinal), TestContext.Current.CancellationToken);

        await _tree.BindAsync("src/shop.ts");

        Assert.Null(_tree.Held["src/shop.ts"].Lack);
        Assert.Equal(["src/shop.ts.cost calls src/area.d.ts.area", "src/shop.ts.tall calls src/size.ts.size"], _tree.LinksOf("src/shop.ts"));
        Assert.All(_tree.Held["src/shop.ts"].Dynamic, mark => Assert.Equal(TypeScriptBinder.Undescribed, mark.Kind));
        Assert.Contains(_tree.Held["src/shop.ts"].Dynamic, mark => mark.Line == 3 && mark.Why.Contains("'src/area.d.ts'", StringComparison.Ordinal));
    }

    /// <summary>
    /// A configuration the compiler would refuse to write by - over its own JavaScript, into a folder with no root named, or with names of TypeScript files, all of which a project another tool builds may
    /// hold - still says which files it includes, and binds them.
    /// </summary>
    [Theory]
    [InlineData("6", "\"allowJs\": true")]
    [InlineData("7", "\"allowJs\": true")]
    [InlineData("6", "\"allowJs\": true, \"outDir\": \"out\"")]
    [InlineData("7", "\"allowJs\": true, \"outDir\": \"out\"")]
    [InlineData("6", "\"allowJs\": true, \"allowImportingTsExtensions\": true")]
    [InlineData("7", "\"allowJs\": true, \"allowImportingTsExtensions\": true")]
    [InlineData("6", "\"allowJs\": true, \"declaration\": true, \"emitDeclarationOnly\": true, \"outDir\": \"out\"")]
    [InlineData("7", "\"allowJs\": true, \"declaration\": true, \"emitDeclarationOnly\": true, \"outDir\": \"out\"")]
    public async Task AConfigurationThatCouldNotWrite_StillSaysWhatItIncludes(string major, string settings)
    {
        Project(major).Write("src/size.ts", "export function size() { return 1; }\n")
            .Write("tsconfig.test.json", $$"""{ "compilerOptions": { "module": "nodenext", "types": [], {{settings}} }, "include": ["test"] }""")
            .Write("test/size.test.js", "import { size } from '../src/size.js';\ntest('one', () => { size(); });\n");

        await _tree.BindAsync();

        Assert.Null(_tree.Held["test/size.test.js"].Lack);
        Assert.Contains("test/size.test.js.'one' calls src/size.ts.size", _tree.LinksOf("test/size.test.js"));
    }

    /// <summary>
    /// A file no configuration includes is bound by the project the compiler makes for it, a test's as any; one that several others include is marked and its project bound on; where one of them
    /// holds a test, which any change might reach unseen, the project is lacking for it, and each file a configuration compiles bound all the same.
    /// </summary>
    [Fact]
    public async Task AFileSeveralConfigurationsInclude_IsMarked_AndATestOfOne_LeavesItsProjectLacking_AndOneNoneIncludesIsBound()
    {
        Project("7").Write("src/size.ts", "export function size() { return 1; }\nexport const used = size();\n")
            .Write("lone/size.test.js", "import { size } from '../src/size.js';\ntest('one', () => { size(); });\n");

        foreach (var name in (string[])["one", "two"])
        {
            _tree.Write($"tsconfig.{name}.json", """{ "compilerOptions": { "module": "nodenext", "allowJs": true, "types": [] }, "include": ["eslint.config.js", "test"] }""");
        }

        _tree.Write("eslint.config.js", "export default [];\n");
        await _tree.BindAsync();

        Assert.Contains("lone/size.test.js.'one' calls src/size.ts.size", _tree.LinksOf("lone/size.test.js"));
        Assert.Null(_tree.Held["lone/size.test.js"].Lack);

        Assert.Null(_tree.Held["eslint.config.js"].Lack);
        Assert.Equal(["1 unbound"], _tree.MarksOf("eslint.config.js"));

        _tree.Write("test/size.test.js", "import { size } from '../src/size.js';\ntest('one', () => { size(); });\n");
        await _tree.BindAsync("test/size.test.js");

        Assert.Equal(
            "a test of it is compiled by no configuration: no tsconfig.json or jsconfig.json leads to it, and 'tsconfig.one.json' and 'tsconfig.two.json' each include it - include it in one, or name the one it is compiled by in the \"references\" of the project's tsconfig.json: { \"path\": \"./tsconfig.test.json\" }",
            _tree.Held["test/size.test.js"].Lack?.Why);
        Assert.Equal("tsconfig.json", _tree.Held["test/size.test.js"].Lack?.Project);
        Assert.Equal(["src/size.ts.used calls src/size.ts.size"], _tree.LinksOf("src/size.ts"));
    }
}
