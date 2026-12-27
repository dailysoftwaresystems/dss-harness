using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>What is read off the declarations a compiler writes of a file (<see cref="TypeScriptDeclarations"/>).</summary>
public sealed class TypeScriptDeclarationsTests
{
    [Fact]
    public void EachDeclaration_IsHeldByItsName_WithWhatItIsMadeOf()
    {
        var read = Read("""
            import type { Line } from './line.js';
            import base, { size as sizeOf } from './base.js';
            import * as all from './all.js';
            import old = require('./old.js');
            declare const hidden: Line, other: Map<string, number>;
            export declare class Cart<T> extends base<{
                a: T;
            }> {
                private kept;
                lines(): Line[];
                "by-name": all.Kind;
            }
            export declare function make(): import("./made.js").Made.Part;
            export declare const whole: typeof import("./whole.js");
            export type Name = `size-${Size}`;
            export default function (): void;
            export {};

            """);

        Assert.Equal(["hidden", "other", "Cart", "make", "whole", "Name", "default"], read.Rows.Select(row => row.Name));
        Assert.Equal(("./line.js", "Line"), read.Taken["Line"]);
        Assert.Equal(("./base.js", "default"), read.Taken["base"]);
        Assert.Equal(("./base.js", "size"), read.Taken["sizeOf"]);
        Assert.Equal(("./all.js", string.Empty), read.Taken["all"]);
        Assert.Equal(("./old.js", string.Empty), read.Taken["old"]);
        Assert.Superset(new HashSet<string> { "base", "Line", "all", "kept", "lines", "by-name" }, read.Rows[2].Words.ToHashSet());
        Assert.DoesNotContain("Kind", read.Rows[2].Words);
        Assert.Equal([("./made.js", "Made")], read.Rows[3].Modules);
        Assert.Equal([("./whole.js", string.Empty)], read.Rows[4].Modules);
        Assert.Contains("Size", read.Rows[5].Words);
        Assert.Equal(["Cart", "make", "whole", "Name", "default"], read.Exports.Keys);
        Assert.Equal((null, "Cart"), read.Exports["Cart"]);
    }

    [Fact]
    public void WhatIsGivenOn_IsToldByTheModuleItIsOf()
    {
        var read = Read("""
            declare const cart: number;
            export { cart as basket, type cart as type };
            export { default as first, size } from './size.js';
            export * from './all.js';
            export * as ns from './ns.js';
            export default cart;

            """);

        Assert.Equal((null, "cart"), read.Exports["basket"]);
        Assert.Equal((null, "cart"), read.Exports["type"]);
        Assert.Equal(("./size.js", "default"), read.Exports["first"]);
        Assert.Equal(("./size.js", "size"), read.Exports["size"]);
        Assert.Equal(("./ns.js", string.Empty), read.Exports["ns"]);
        Assert.Equal(["./all.js"], read.Stars);
        Assert.Equal((null, "export default"), read.Exports["default"]);
        Assert.Contains("cart", read.Rows.Single(row => row.Name == "export default").Words);
        Assert.Equal((null, "export ="), Read("declare const cart: number;\nexport = cart;\n").Exports[TypeScriptDeclarations.Whole]);
    }

    /// <summary>A change inside one declaration is of its row alone, whatever line the others are moved to.</summary>
    [Fact]
    public void ADeclaration_IsItsOwnTextAlone()
    {
        var before = Read("export declare function one(): number;\nexport interface Two {\n    size: number;\n}\n");
        var after = Read("export declare function none(): void;\nexport declare function one(): number;\nexport interface Two {\n    size: string;\n}\n");

        Assert.Equal(before.Rows.Single(row => row.Name == "one").Text, after.Rows.Single(row => row.Name == "one").Text);
        Assert.NotEqual(before.Rows.Single(row => row.Name == "Two").Text, after.Rows.Single(row => row.Name == "Two").Text);
    }

    [Theory]
    [InlineData("declare module './cart.js' {\n    interface Cart {\n    }\n}\n")]
    [InlineData("declare global {\n    var size: number;\n}\n")]
    [InlineData("export as namespace Cart;\n")]
    [InlineData("size();\n")]
    public void AStatementOfNoModule_LeavesNothingTold(string text) => Assert.Null(TypeScriptDeclarations.Of(text));

    private static TypeScriptDeclarations Read(string text)
    {
        var read = TypeScriptDeclarations.Of(text.ReplaceLineEndings("\n"));
        Assert.NotNull(read);
        return read;
    }
}
