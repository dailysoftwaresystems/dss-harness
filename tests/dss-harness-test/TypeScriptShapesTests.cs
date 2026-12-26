using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>What a file shows others, made of the compiler's declarations of it and of its own text (<see cref="TypeScriptShapes"/>).</summary>
public sealed class TypeScriptShapesTests
{
    private const string Declared = "export declare const cart: {\n    total: () => number;\n};\n";

    /// <summary>A change of a body, or of where a declaration stands, shows nothing: what it shows is alike.</summary>
    [Fact]
    public void ABody_ShowsNothing()
    {
        var was = Shape("function add() { return 1; }\nexport const cart = { total: () => { return add(); } };\n", Declared);
        var now = Shape("// Moved down.\nfunction add() { return 2; }\nfunction more() { return 1; }\n\nexport const cart = { total: () => { const kept = add(); return kept + more(); } };\n", Declared);

        Assert.Equal(Told(was), Told(now));
    }

    /// <summary>What a member is given, and the declaration it stands in, is where a link to it goes, which its type does not say.</summary>
    [Theory]
    [InlineData("function total() { return 1; }\nfunction sum() { return 1; }\nexport const cart = { total };\n", "function total() { return 1; }\nfunction sum() { return 1; }\nexport const cart = { total: sum };\n")]
    [InlineData("export const cart = { total: () => 1 };\n", "const made = { total: () => 1 };\nexport const cart = made;\n")]
    [InlineData("import { sum } from './sum';\nimport { all } from './all';\nexport const cart = { total: sum };\n", "import { sum } from './sum';\nimport { all } from './all';\nexport const cart = { total: all };\n")]
    public void WhatAMemberIs_IsShown_ThoughItsTypeIsAlike(string was, string now)
        => Assert.NotEqual(Row(Shape(was, Declared), "cart"), Row(Shape(now, Declared), "cart"));

    /// <summary>
    /// A type with no name says nothing of where its members are from: what is made of one moves with the code that makes it, and with whatever that code uses, of the file and of others; one a literal at
    /// the file's top gives does not.
    /// </summary>
    [Theory]
    [InlineData("const one = { size() { return 1; } };\nconst two = { size() { return 2; } };\nexport function make() { return one; }\n", "return one;", "return two;", "~make")]
    [InlineData("function add() { return 1; }\nfunction sum() { return 1; }\nconst one = { size: add };\nexport function make() { return one; }\n", "size: add", "size: sum", "~one")]
    [InlineData("function add() { return 1; }\nfunction sum() { return 1; }\nconst { one } = { one: { size: add } };\nexport function make() { return one; }\n", "size: add", "size: sum", "~one")]
    [InlineData("const one = { size() { return 1; } };\nconst two = { size() { return 2; } };\nexport function make()\n{\n  return one;\n}\n", "return one;", "return two;", "~make")]
    [InlineData("const one = { size() { return 1; } };\nconst two = { size() { return 2; } };\nexport const make = tag`${one}`;\n", "{one", "{two", "~make")]
    [InlineData("import { one } from './one';\nexport const make = { ...one };\n", "{ ...one }", "{ ...one, ...one }", "~make")]
    [InlineData("import { one } from './one';\nexport const make = one;\n", "= one", "= (one)", "~make")]
    public void ATypeWithNoName_MovesWithTheCodeThatMakesIt(string text, string was, string now, string moved)
    {
        ArgumentNullException.ThrowIfNull(text);
        var declared = Declares(text);
        var (before, after) = (Shape(text, declared), Shape(text.Replace(was, now, StringComparison.Ordinal), declared));

        Assert.Contains("~make", Of(before, "make"));
        Assert.NotEqual(Row(before, moved), Row(after, moved));

        if (moved != "~make")
        {
            Assert.Contains(moved, Of(before, "~make"));
        }

        if (text.Contains("import", StringComparison.Ordinal))
        {
            Assert.Contains("one.ts#one", Of(before, "~make"));
        }
    }

    /// <summary>What the code that makes it uses none of moves it nowhere, in whichever body.</summary>
    [Fact]
    public void ATypeWithNoName_IsNotMovedByOtherCode()
    {
        const string Text = "import { other } from './other';\nconst one = { size() { return 1; } };\nexport function make() { return one; }\nexport function apart() { return other(1); }\n";
        const string Declared = "export declare function make(): {\n    size(): number;\n};\nexport declare function apart(): number;\n";
        var (was, now) = (Shape(Text, Declared), Shape(Text.Replace("other(1)", "other(2)", StringComparison.Ordinal), Declared));

        Assert.Equal(Told(was), Told(now));
        Assert.DoesNotContain(was.Rows!, row => row.Of.Contains("other.ts#other"));
    }

    /// <summary>What a default with no name is made of is its own statement's code; one the compiler names as no code does is made of all the file's.</summary>
    [Theory]
    [InlineData("export default make();\n", "_default", "~default")]
    [InlineData("export class Cart extends mixed(make()) { }\n", "Cart_base", "~")]
    public void AnotherNameOfTheCompilers_IsMadeOfTheCodeItIsFor(string last, string name, string code)
        => Assert.Contains(code, Of(Shape("const one = { size() { return 1; } };\nfunction make() { return one; }\n" + last, $"declare const {name}: {{\n    size(): number;\n}};\nexport {{}};\n"), name));

    private static IReadOnlyList<string> Of(ExtractShape shape, string name) => shape.Rows!.Single(row => row.Name == name).Of;

    private static string Declares(string text) => text.Contains("function make", StringComparison.Ordinal)
        ? "export declare function make(): {\n    size(): number;\n};\n"
        : "export declare const make: {\n    size(): number;\n};\n";

    /// <summary>What a file's code takes is told by the names of its clauses, and whole where no clause names any.</summary>
    [Fact]
    public void WhatTheCodeTakes_IsToldByName()
    {
        var shape = Shape(
            """
            import first, { size as sizeOf, type Kind } from './one';
            import * as all from './two';
            import React from 'react';
            import './side';
            import old = require('./old');
            export { given } from './given';
            const late = import('./late');
            export function use() { return sizeOf(first, all, React, old, late); }

            """,
            "import { Kind } from './one';\nexport { given } from './given';\nexport declare function use(): Kind | import('./far').Far;\n");

        Assert.Equal(["given.ts#given", "late.ts#", "old.ts#", "one.ts#Kind", "one.ts#default", "one.ts#size", "side.ts#", "two.ts#"], shape.Takes);
        Assert.Equal(["far.ts#Far", "one.ts#Kind"], shape.Rows!.Single(row => row.Name == "use").Of);
        Assert.Equal(["use"], shape.Rows!.Single(row => row.Name == ">use").Of);
        Assert.Equal(["given.ts#given"], shape.Rows!.Single(row => row.Name == ">given").Of);
        Assert.Equal("one.ts", shape.Modules!["./one"]);
        Assert.DoesNotContain("react", shape.Modules!.Keys);
    }

    /// <summary>A name neither the file nor its clauses give is what declares it to every file, whatever the file's own code names.</summary>
    [Fact]
    public void ANameDeclaredToEveryFile_IsWhatDeclaresIt()
        => Assert.Equal(["told.d.ts#"], Of(Shape("import { make } from './make';\nexport const cart = make();\n", "export declare const cart: Three<Other, Told, More>;\n"), "cart"));

    /// <summary>A name whose module is not told may be of anything the file reaches; and with no declarations nothing of what it shows is told.</summary>
    [Fact]
    public void WhatIsNotTold_IsSaid()
    {
        Assert.Contains(ExtractShape.Untold, Row(Shape("export const cart = 1;\n", "export declare const cart: import('dark').Dark;\n"), "cart"), StringComparison.Ordinal);
        Assert.Null(Shape("export const cart = 1;\n", null).Rows);
    }

    private static string Row(ExtractShape shape, string name) => shape.Rows!.Single(row => row.Name == name) is var row ? $"{row.Digest} {string.Join(' ', row.Of)}" : string.Empty;

    private static IReadOnlyList<string> Told(ExtractShape shape) => [.. shape.Rows!.Select(row => $"{row.Name} {row.Digest} {string.Join(' ', row.Of)}"), .. shape.Takes];

    private static ExtractShape Shape(string text, string? declarations)
    {
        var held = CodeText.Of(text.ReplaceLineEndings("\n"));
        var file = new TypeScriptFile("cart.ts", held, new JsReading(TypeScriptExtractor.Name, "cart.ts", held, true).ReadAsked());
        return TypeScriptShapes.Of(file, markup: false, declarations?.ReplaceLineEndings("\n"), seen: [], everywhere: name => name == "Told" ? ["told.d.ts#"] : [], name => name == "dark" ? null : name.StartsWith("./", StringComparison.Ordinal) ? $"{name[2..]}.ts" : string.Empty);
    }
}
