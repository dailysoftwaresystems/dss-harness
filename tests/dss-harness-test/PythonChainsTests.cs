using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Which name of a chain each of mypy's answers is of, where it says of all of them the one place the chain begins (<see cref="PythonChains"/>).</summary>
public sealed class PythonChainsTests
{
    /// <summary>A chain's answers are its names' in turn, though two have one name, with the first name's where it has one and without where it has none.</summary>
    [Fact]
    public void AChainsAnswers_AreItsNamesInTurn()
    {
        const string Text = "make().add(1).add\ncart.add(2).add\n";

        Assert.Equal(
            ["0 m.make", "7 m.Cart.add", "14 m.Other.add", "23 m.Cart.add", "30 *.add"],
            Told(Text, new(1, 0, "m.make"), new(1, 0, "m.Cart.add"), new(1, 0, "m.Other.add"), new(2, 0, "m.Cart.add"), new(2, 0, "*.add")));
    }

    /// <summary>A name imported by another is answered by the one it was declared by, and is given it all the same.</summary>
    [Fact]
    public void ANameImportedByAnother_IsAnsweredByItsOwn() => Assert.Equal(["0 m.make", "2 m.Cart.add"], Told("f.g\n", new(1, 0, "m.make"), new(1, 0, "m.Cart.add")));

    /// <summary>Answers that are not as many as the names, or name what the chain does not, are given to none; a chain walked twice is answered twice.</summary>
    [Fact]
    public void AnswersThatDoNotFitTheChain_AreGivenToNone()
    {
        Assert.Empty(Told("a.b.c.d\n", new MypyReference(1, 0, "m.X.b"), new(1, 0, "m.X.c")));
        Assert.Empty(Told("a.b\n", new MypyReference(1, 0, "*.c")));
        Assert.Empty(Told("a.b\n", new MypyReference(1, 1, "m.X.b")));
        Assert.Equal(["2 m.X.b"], Told("a.b\n", new(1, 0, "m.X.b"), new(1, 0, "m.X.b")));
        Assert.Equal(["0 m.a", "2 m.X.b"], Told("a.b\n", new(1, 0, "m.a"), new(1, 0, "m.X.b"), new(1, 0, "m.a"), new(1, 0, "m.X.b")));
    }

    /// <summary>Where a chain begins: at its bracket, its string, its first line; a keyword, an operator and a statement of its own end one.</summary>
    [Theory]
    [InlineData("(a + b).c\n", 1, 0, "8 m.X.c")]
    [InlineData("\"x\" 'y'.c\n", 1, 0, "8 m.X.c")]
    [InlineData("[1][0].c\n", 1, 0, "7 m.X.c")]
    [InlineData("return (a).c\n", 1, 7, "11 m.X.c")]
    [InlineData("x = -a.c\n", 1, 5, "7 m.X.c")]
    [InlineData("a\n(b).c\n", 2, 0, "6 m.X.c")]
    [InlineData("(a\n    .b()\n    .c)\n", 1, 1, null)]
    [InlineData("x = a \\\n  .c\n", 1, 4, "11 m.X.c")]
    [InlineData("f(a.c)[a.c]\n", 1, 7, "9 m.X.c")]
    [InlineData("f\"{x:{a.c}}\"\n", 1, 6, "8 m.X.c")]
    public void AChain_BeginsWhereMypySaysItsExpressionDoes(string text, int line, int column, string? told)
        => Assert.Equal(told is null ? [] : [told], Told(text, new MypyReference(line, column, "m.X.c")));

    /// <summary>The first name after a call of super has no answer of mypy's, so those after it are given theirs and it none.</summary>
    [Fact]
    public void WhatACallOfSuperReaches_HasNoAnswer()
        => Assert.Equal(["0 builtins.super", "12 m.X.b"], Told("super().add.b\n", new(1, 0, "builtins.super"), new(1, 0, "m.X.b")));

    /// <summary>A column counts bytes of UTF-8 and a name's place the text's own characters; where a mypy counts otherwise, only lines of ASCII are told.</summary>
    [Fact]
    public void AColumn_CountsBytes_AndALineOfOtherLettersIsNotToldWhereItDoesNot()
    {
        const string Text = "\"é€😀\"; a.b\r\nc.d\n";
        MypyReference[] references = [new(1, 13, "m.X.b"), new(2, 0, "m.X.d")];

        Assert.Equal(["10 m.X.b", "15 m.X.d"], Told(Text, references));
        Assert.Equal([8L, 10L], PythonChains.Of(Text).Told(references, bytes: false).Unfit.Order());
        Assert.Equal([new(15, "m.X.d")], PythonChains.Of(Text).Told(references, bytes: false).Told);
    }

    /// <summary>The work is linear in the text, however long one chain or deep its brackets.</summary>
    [Theory]
    [InlineData("a", ".b", "")]
    [InlineData("a", ".b(c", ")")]
    public void TheWork_IsLinearInTheText(string first, string again, string close)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var text = first + string.Concat(Enumerable.Repeat(again, size)) + string.Concat(Enumerable.Repeat(close, size)) + "\n";
                var references = Enumerable.Repeat(new MypyReference(1, 0, "m.X.b"), size).ToList();
                return () => _ = PythonChains.Of(text).Told(references);
            },
            "a file's chains");

    private static IEnumerable<string> Told(string text, params MypyReference[] references)
        => PythonChains.Of(text).Told(references).Told.OrderBy(told => told.Key).Select(told => $"{told.Key} {told.Value}");
}
