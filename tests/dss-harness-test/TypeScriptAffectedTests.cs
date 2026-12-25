using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What TypeScript's implementation says, besides what JavaScript's does (<see cref="JavaScriptAffectedTests"/>), for a
/// change to be followed to the tests it affects: what its decorators and its ambient declarations are, what of its types stands as it runs, the types no
/// value is made of, the members a string names, the types a test names, and what is reached through a file that
/// re-exports others.
/// </summary>
public sealed class TypeScriptAffectedTests
{
    /// <summary>
    /// A field given a value runs with its type, and one an ambient class declares, or a constructor's parameter declares,
    /// does not.
    /// </summary>
    [Fact]
    public void AFieldGivenAValue_RunsWithItsType_AndAnAmbientOneWithNothing()
    {
        var extract = Read("src/store.ts", """
            @Injectable()
            export class Store extends Base {
              @Input() items = [];
              @HostListener('click') open(): void {}
              label?: string;
              override close(): void {}
              load(): void {}
              constructor(private readonly log: Log) { super(); }
            }

            export class Plain {}

            declare class Outside {
              readonly size = 1;
            }
            """);

        Assert.Equal(["items", "constructor"], extract.Nodes.Where(node => node.WithHolder).Select(node => node.Name));

        // A word says what overrides; without one, a method of a class that extends another asks.
        Assert.Equal(
            [("open", 4, true), ("close", 6, false), ("load", 7, true)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Overrides).Select(reference => (reference.Name, reference.Line, reference.Probe)));
    }

    /// <summary>
    /// A member a string names is a node where that is a name on one line; what the body or the value of any other calls
    /// - one that a blank string or one of two lines names, or that the code computes - is its type's. A module's block is
    /// named as its string is written, on one line.
    /// </summary>
    [Fact]
    public void AMemberAStringNames_IsANode_WhereThatIsANameOnOneLine()
    {
        const string Text = """
            export interface Shape { ' ': number; 'full name': string }
            export enum Color { ' ' = first(), 'dark red' = 2 }
            export class Cart {
              ' ' = second();
              [KEY]: number = third();
              'two\nlines'() { fourth(); }
              'add all'() {}
              7() {}
            }
            declare module `a
            b` {}
            """;

        var extract = Read("src/names.ts", Text);

        Assert.Equal(
            ["7", "Cart", "Color", "Shape", "`a b`", "add all", "dark red", "full name"],
            extract.Nodes.Select(node => node.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                ("typescript:src/names.ts.Color", "first", 2), ("typescript:src/names.ts.Cart", "second", 4), ("typescript:src/names.ts.Cart", "third", 5),
                ("typescript:src/names.ts.Cart", "fourth", 6),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).OrderBy(reference => reference.Line).Select(reference => (reference.From.Whole(), reference.Name, reference.Line)));
        Assert.Null(extract.Problem("typescript", CodeFileText.Lines(Text).Count));
    }

    /// <summary>
    /// A test's type arguments, on its table and on its name, are types it names, and what its table holds is its code; a
    /// typed pattern takes a module's names as one with no type does.
    /// </summary>
    [Fact]
    public void ATestsTypeArguments_AreTypesItNames_AndATypedPatternTakesAModulesNames()
    {
        var extract = Read("test/price.test.ts", """
            import { test } from 'vitest';

            test.each<[number, Price]>([[1, free]])('costs %i', (amount: number) => {});
            test<Fixture>('typed', async ({ db }) => {
              const { run }: Runner = await import('./run.js');
            });
            """);
        const string Costs = "typescript:test/price.test.ts.'costs %i'";
        const string Typed = "typescript:test/price.test.ts.'typed'";

        Assert.Equal(
            [new RunnerTestRow(Costs, CodeTestFrameworks.Vitest, "costs %i", Cases: true), new RunnerTestRow(Typed, CodeTestFrameworks.Vitest, "typed")],
            RunnerTestRow.Of(extract));
        Assert.Contains((Costs, CodeEdgeKinds.References, "Price", 3), References(extract));
        Assert.Contains((Costs, CodeEdgeKinds.Uses, "free", 3), References(extract));
        Assert.Contains((Typed, CodeEdgeKinds.References, "Fixture", 4), References(extract));
        Assert.Contains((Typed, CodeEdgeKinds.Uses, "run", 5), References(extract));
        Assert.DoesNotContain(extract.References, reference => reference.Name == "default");

        static IEnumerable<(string From, string Kind, string Name, int Line)> References(FileExtract extract)
            => extract.References.Select(reference => (reference.From.Whole(), reference.Kind, reference.Name, reference.Line));
    }

    /// <summary>
    /// A name reached through a file that re-exports others links straight to its declaration, whatever form re-exports
    /// it - everything another file exports, a name of its own, one renamed, a default by a name, and a name the file
    /// imports and exports by another - so a change of what that file does not name is no change of its importers.
    /// </summary>
    [Fact]
    public void ANameAFileReExports_LinksToItsDeclaration_WhateverNameItIsGiven()
    {
        var linked = Link(
            ("ui/index.ts", """
                export * from './cart';
                export { add } from './add';
                export { total as sum } from './total';
                export { default as Panel } from './panel';
                import { rate } from './rate';
                export { rate as price };
                """),
            ("ui/cart.ts", "export function open(): void {}\n"),
            ("ui/add.ts", "export function add(): void {}\n"),
            ("ui/total.ts", "export function total(): number { return 1; }\nexport function sum(): void {}\n"),
            ("ui/panel.ts", "export default function panel(): void {}\n"),
            ("ui/rate.ts", "export function rate(): number { return 1; }\nexport function price(): void {}\n"),
            ("app.ts", "import { open, add, sum, Panel, price } from './ui';\nexport function go(): void {\n  open();\n  add();\n  sum();\n  Panel();\n  price();\n}\n"));

        Assert.Equal(
            [
                ("typescript:ui/cart.ts.open", 3), ("typescript:ui/add.ts.add", 4), ("typescript:ui/total.ts.total", 5), ("typescript:ui/panel.ts.panel", 6),
                ("typescript:ui/rate.ts.rate", 7),
            ],
            linked.Edges.Where(edge => edge is { From: "typescript:app.ts.go", Kind: CodeEdgeKinds.Calls }).OrderBy(edge => edge.Line).Select(edge => (edge.To, edge.Line)));
    }

    /// <summary>
    /// A type TypeScript erases runs nothing: a test that reaches a class by a type alone - a parameter's, a return's, a
    /// variable's, a field's, a type argument's, a cast's, an alias's, what a class <c>implements</c> - is not chosen where the
    /// class's constructor changed. What stands as the code runs is: a <c>new</c>, a class built on it, the class as a value, on
    /// one line with its type too, an <c>instanceof</c> and a <c>typeof</c> of code; and the type a decorator's class,
    /// parameter, field or method is written with, itself and no type argument of it.
    /// </summary>
    /// <param name="code">The code that uses the class.</param>
    /// <param name="runs">Whether the test that calls it is chosen.</param>
    [Theory]
    [InlineData("export function use(one: Shape | null = null): Shape | null { return one; }", false)]
    [InlineData("export function use(): number { const all: Shape[] = []; return all.length; }", false)]
    [InlineData("export function use(): number { return new Map<string, Shape>().size; }", false)]
    [InlineData("export function use(): unknown { return ({} as Shape); }", false)]
    [InlineData("export function use(): unknown { return <Shape>{}; }", false)]
    [InlineData("export function use(): unknown { return ({} satisfies Partial<Shape>); }", false)]
    [InlineData("type Kept = Shape | null;\nexport function use(): Kept { return null; }", false)]
    [InlineData("interface Holder { held: Shape }\nexport function use(): Holder | null { return null; }", false)]
    [InlineData("class Kept { held?: Shape; constructor(private one?: Shape) {} }\nexport function use(): unknown { return new Kept(); }", false)]
    [InlineData("class Kept implements Shape { area(): number { return 2; } }\nexport function use(): unknown { return new Kept(); }", false)]
    [InlineData("class Box<T> { held?: T; }\nclass Kept extends Box<Shape> {}\nexport function use(): unknown { return new Kept(); }", false)]
    [InlineData("export function use(): unknown { const kind: typeof Shape | null = null; return kind; }", false)]
    [InlineData("export function use(): unknown { return new Shape(); }", true)]
    [InlineData("export function use(): unknown { const one: Shape = new Shape(); return one; }", true)]
    [InlineData("export function use(one?: unknown): unknown { return one instanceof Shape; }", true)]
    [InlineData("export function use(): unknown { return typeof Shape; }", true)]
    [InlineData("export function use(): unknown { const Kind = Shape; return Kind; }", true)]
    [InlineData("class Kept extends Shape {}\nexport function use(): unknown { return new Kept(); }", true)]
    [InlineData("function Service(): any { return () => {}; }\n@Service()\nclass Kept { constructor(private one: Shape) {} }\nexport function use(): unknown { return Kept; }", true)]
    [InlineData("function Service(): any { return () => {}; }\n@Service()\nclass Kept { constructor(private all: Array<Shape>) {} }\nexport function use(): unknown { return Kept; }", false)]
    [InlineData("function Inject(): any { return () => {}; }\nclass Kept { constructor(@Inject() private one: Shape) {} }\nexport function use(): unknown { return new Kept(null as any); }", true)]
    [InlineData("function Column(): any { return () => {}; }\nclass Kept { @Column() held?: Shape; }\nexport function use(): unknown { return new Kept().held; }", true)]
    [InlineData("function Get(): any { return () => {}; }\nclass Kept { @Get() load(one: Shape): void {} }\nexport function use(): unknown { return new Kept().load(null as any); }", true)]
    public void AType_RunsOnlyWhereTheCodeKeepsIt(string code, bool runs)
    {
        const string Shape = "src/shape.ts";
        var tree = AffectedTree.Of(
            (Shape, "export class Shape {\n  sides: number;\n  constructor() { this.sides = 4; }\n  area(): number { return 1; }\n}\n"),
            ("src/use.ts", $"import {{ Shape }} from './shape';\n{code}\n"),
            ("tests/use.test.ts", "import { test } from 'vitest';\nimport { Shape } from '../src/shape';\nimport { use } from '../src/use';\ntest('makes', () => { new Shape(); });\ntest('uses', () => { use(); });\n"));

        Assert.Equal(
            runs ? ["typescript:tests/use.test.ts.'makes'", "typescript:tests/use.test.ts.'uses'"] : ["typescript:tests/use.test.ts.'makes'"],
            AffectedTree.Named(tree.Affected(Shape, "typescript:src/shape.ts.Shape.constructor").Tests));
    }

    /// <summary>A class an interface of its name adds to from another file is a class: what it erases of another runs nothing, as any class's.</summary>
    [Fact]
    public void AClassMergedWithAnInterface_ErasesItsTypesAsAnyClassDoes()
    {
        const string Kept = "tests/kept.test.ts";
        var tree = AffectedTree.Of(
            (Kept, "class Shape {\n  sides: number;\n  constructor() { this.sides = 4; }\n}\nclass Box<T> { held?: T; }\nclass Kept extends Box<Shape> {}\ntest('makes', () => { new Shape(); });\ntest('keeps', () => { new Kept(); });\n"),
            ("src/more.ts", "interface Kept { label?: string }\n"));

        Assert.Equal(2, tree.Queries.PartsOf("typescript:Kept").Count);
        Assert.Equal(["typescript:tests/kept.test.ts.'makes'"], AffectedTree.Named(tree.Affected(Kept, "typescript:Shape.constructor").Tests));
    }

    /// <summary>
    /// A file imported for its types alone (<c>import type</c>, <c>export type</c>) is not loaded: a change of what loading it does
    /// runs the tests of a file that imports it, and none of one that only takes its types. A <c>type</c> on a name leaves the import.
    /// </summary>
    /// <param name="import">How the file imports it.</param>
    /// <param name="loads">Whether that loads it.</param>
    [Theory]
    [InlineData("import type { Kind } from './start';", false)]
    [InlineData("import type * as Kinds from './start';", false)]
    [InlineData("export type { Kind } from './start';", false)]
    [InlineData("import { type Kind } from './start';", true)]
    [InlineData("import type { Kind } from './start'; import './start';", true)]
    [InlineData("import { Kind } from './start';", true)]
    [InlineData("import './start';", true)]
    public void AnImportOfTypesAlone_LoadsNothing(string import, bool loads)
    {
        const string Start = "src/start.ts";
        var tree = AffectedTree.Of(
            (Start, "export type Kind = 'a' | 'b';\nconsole.log('started');\n"),
            ("src/use.ts", $"{import}\nexport function use(): number {{ return 1; }}\n"),
            ("tests/use.test.ts", "import { test } from 'vitest';\nimport { use } from '../src/use';\ntest('uses', () => { use(); });\n"));

        Assert.Equal(loads ? ["typescript:tests/use.test.ts.'uses'"] : Array.Empty<string>(), AffectedTree.Named(tree.Affected(Start, null).Tests));
    }

    /// <summary>What a Vue component's compiler makes props of is no type erased: a change of the interface, of one it is built on, or of one prop of either, reaches the test that mounts the component.</summary>
    [Theory]
    [InlineData("defineProps<Props>()", true)]
    [InlineData("withDefaults(defineProps<Partial<Props>>(), {})", true)]
    [InlineData("defineModel<Props>()", true)]
    [InlineData("ref<Props>()", false)]
    public void WhatAComponentsCompilerReads_IsKept(string code, bool runs)
    {
        const string Props = "src/props.ts";
        var tree = AffectedTree.Of(
            (Props, "export interface Base { size: number }\nexport interface Props extends Base { title: string }\n"),
            ("src/Card.vue", $"<script setup lang=\"ts\">\nimport type {{ Props }} from './props';\nconst held = {code};\n</script>\n<template><p>card</p></template>\n"),
            ("tests/card.test.ts", "import { test } from 'vitest';\nimport { mount } from '@vue/test-utils';\nimport Card from '../src/Card.vue';\ntest('mounts', () => { mount(Card); });\n"));

        foreach (var changed in (string[])["Props", "Base", "Props.title", "Base.size"])
        {
            Assert.Equal(runs ? ["typescript:tests/card.test.ts.'mounts'"] : Array.Empty<string>(), AffectedTree.Named(tree.Affected(Props, $"typescript:src/props.ts.{changed}").Tests));
        }
    }

    private static FileExtract Read(string path, string text) => new TypeScriptExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>The files linked together, each read by TypeScript's implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "typescript", Read(file.Path, file.Text)))], TreeRoots.Any);
}
