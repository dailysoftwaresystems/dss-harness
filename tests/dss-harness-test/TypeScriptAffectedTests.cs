using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What TypeScript's implementation says, besides what JavaScript's does (<see cref="JavaScriptAffectedTests"/>), for a
/// change to be followed to the tests it affects: what its decorators and its ambient declarations are, the types no
/// value is made of, the members a string names, the types a test names, and what is reached through a file that
/// re-exports others.
/// </summary>
public sealed class TypeScriptAffectedTests
{
    /// <summary>
    /// What a decorator is written on - a class, a field, a method - is found by what reads that decorator, whatever it
    /// is, and is marked so; a field given a value runs with its type, and one an ambient class declares, or a
    /// constructor's parameter declares, does not.
    /// </summary>
    [Fact]
    public void WhatADecoratorIsWrittenOn_IsFound_AndAnAmbientFieldRunsWithNothing()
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

        Assert.Equal(["Store", "items", "open"], extract.Nodes.Where(node => node.Found).Select(node => node.Name));
        Assert.Equal(["items", "constructor"], extract.Nodes.Where(node => node.WithHolder).Select(node => node.Name));

        // A word says what overrides; without one, a method of a class that extends another asks.
        Assert.Equal(
            [("open", 4, true), ("close", 6, false), ("load", 7, true)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Overrides).Select(reference => (reference.Name, reference.Line, reference.Probe)));
    }

    /// <summary>
    /// No value is made of a type alias, an abstract class or an interface - but an interface where every file declares
    /// what the program has, which may be one with a class another file declares there: a script's, a global's, and those
    /// of a namespace or an ambient module of either. One may be made of any class but an abstract one, and of an enum.
    /// </summary>
    [Fact]
    public void ATypeNoValueIsMadeOf_IsMarked_ButAnInterfaceThatMayBeOneWithAClass()
    {
        Assert.Equal(
            [
                ("Base", true), ("Circle", false), ("Color", false), ("Env", true), ("Given", false), ("Held", true), ("Host", true), ("Kept", true),
                ("Process", false), ("Shape", true), ("Size", true), ("Window", false),
            ],
            Types("src/shapes.ts", """
                export interface Shape { size: Size }
                export type Size = 'small' | 'large';
                export abstract class Base {}
                export class Circle extends Base {}
                declare class Given {}
                export enum Color { Red }
                export namespace Inner {
                  export interface Held { shape: Shape }
                  export abstract class Kept {}
                }
                declare global {
                  interface Window { shape: Shape }
                  namespace NodeJS {
                    interface Process { shape: Shape }
                    type Env = string;
                    abstract class Host {}
                  }
                }
                """));
        Assert.Equal(
            [("App", false), ("Id", true), ("Item", false), ("Options", false), ("Page", true)],
            Types("src/globals.ts", """
                interface App { page: Page }
                type Id = string;
                declare abstract class Page {}
                declare namespace Api {
                  interface Item { id: Id }
                }
                declare module 'pkg' {
                  interface Options { id: Id }
                }
                """));

        static IEnumerable<(string Name, bool Unmade)> Types(string path, string text)
            => Read(path, text).Nodes.Where(node => node.Kind == CodeNodeKinds.Type).OrderBy(node => node.Name, StringComparer.Ordinal).Select(node => (node.Name, node.Unmade));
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

    private static FileExtract Read(string path, string text) => new TypeScriptExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>The files linked together, each read by TypeScript's implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "typescript", Read(file.Path, file.Text)))]);
}
