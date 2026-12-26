using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Which files a change of what one shows is followed to (<see cref="TypeScriptMoves"/>).</summary>
public sealed class TypeScriptMovesTests
{
    /// <summary>What moves is followed by its name through each file that gives it on or makes a type of it, and no file that takes another name of any of them is asked.</summary>
    [Fact]
    public void ANameThatMoved_IsFollowedByWhatIsMadeOfIt()
    {
        var files = new Dictionary<string, ExtractShape?>
        {
            ["cart.ts"] = Shows([Row("Cart"), Row(">Cart", "Cart"), Row("Other"), Row(">Other", "Other")]),
            ["make.ts"] = Shows([Row("make", "cart.ts#Cart"), Row(">make", "make"), Row("plain"), Row(">plain", "plain")], "cart.ts#Cart"),
            ["index.ts"] = Shows([Row(">plain", "make.ts#plain")]) with { Stars = ["make.ts", "cart.ts"] },
            ["use.ts"] = Shows([], "index.ts#make"),
            ["names.ts"] = Shows([], "index.ts#"),
            ["plain.ts"] = Shows([], "index.ts#plain"),
            ["other.ts"] = Shows([], "cart.ts#Other"),
        };
        var moves = new TypeScriptMoves(files);

        Assert.Empty(moves.Taking());

        moves.Show("cart.ts", files["cart.ts"], files["cart.ts"]);
        Assert.Empty(moves.Taking());

        moves.Show("cart.ts", files["cart.ts"], Shows([Row("Cart") with { Digest = "moved" }, Row(">Cart", "Cart"), Row("Other"), Row(">Other", "Other")]));
        Assert.Equal(["make.ts", "names.ts", "use.ts"], moves.Taking());
        Assert.Empty(moves.Taking());
    }

    /// <summary>A name that comes or goes moves whoever takes it, one that found it elsewhere among them.</summary>
    [Fact]
    public void ANameThatComesOrGoes_Moves()
    {
        var index = Shows([]) with { Stars = ["far.ts"] };
        var files = new Dictionary<string, ExtractShape?>
        {
            ["far.ts"] = Shows([Row("size"), Row(">size", "size")]),
            ["index.ts"] = index,
            ["use.ts"] = Shows([], "index.ts#size"),
            ["later.ts"] = Shows([], "index.ts#later"),
        };
        var moves = new TypeScriptMoves(files);

        moves.Show("index.ts", index, Shows([Row("size"), Row(">size", "size")]) with { Stars = ["far.ts"] });
        Assert.Equal(["use.ts"], moves.Taking());

        moves.Show("far.ts", files["far.ts"], Shows([Row("size"), Row(">size", "size"), Row(">later", "size")]));
        Assert.Equal(["later.ts"], moves.Taking());
    }

    /// <summary>What a file shows that is not told moves whole, and with it all that is made of it; so does a name whose module is not told.</summary>
    [Fact]
    public void WhatIsNotTold_MovesWithAnything()
    {
        var files = new Dictionary<string, ExtractShape?>
        {
            ["cart.ts"] = Shows([Row("Cart"), Row(">Cart", "Cart")]),
            ["dark.ts"] = new ExtractShape(null, ["cart.ts#Cart"]),
            ["use.ts"] = Shows([], "dark.ts#any"),
            ["loose.ts"] = Shows([Row("loose", ExtractShape.Untold), Row(">loose", "loose")]),
            ["taker.ts"] = Shows([], "loose.ts#loose"),
            ["none.ts"] = null,
        };
        var moves = new TypeScriptMoves(files);
        Assert.Equal(["none.ts", "taker.ts"], moves.Taking());

        moves.Show("cart.ts", files["cart.ts"], null);
        Assert.Equal(["dark.ts", "use.ts"], moves.Taking());
    }

    /// <summary>A default is given on by no star; what a module gives whole moves every name of it.</summary>
    [Fact]
    public void ADefaultIsNotGivenOn_AndAWholeValueIsEveryName()
    {
        var files = new Dictionary<string, ExtractShape?>
        {
            ["one.ts"] = Shows([Row("x"), Row(">default", "x")]),
            ["old.ts"] = Shows([Row("y"), Row(">=", "y")]),
            ["index.ts"] = Shows([]) with { Stars = ["one.ts"] },
            ["use.ts"] = Shows([], "index.ts#default"),
            ["take.ts"] = Shows([], "old.ts#part"),
        };
        var moves = new TypeScriptMoves(files);

        moves.Show("one.ts", files["one.ts"], Shows([Row("x") with { Digest = "moved" }, Row(">default", "x")]));
        moves.Show("old.ts", files["old.ts"], Shows([Row("y") with { Digest = "moved" }, Row(">=", "y")]));
        Assert.Equal(["take.ts"], moves.Taking());
    }

    private static ExtractShape Shows(IReadOnlyList<ExtractShapeRow> rows, params string[] takes) => new(rows, takes);

    private static ExtractShapeRow Row(string name, params string[] of) => new(name, "as it was", of);
}
