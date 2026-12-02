using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>Which declaration holds each line of a file, and what each holds itself.</summary>
public sealed class CodeHeldLinesTests
{
    /// <summary>
    /// A line is held by the innermost declaration that spans it, and by none outside them all; each declaration is told
    /// as it begins, with the one around it, the outer of two that begin on one line first.
    /// </summary>
    [Fact]
    public void ALine_IsHeldByTheInnermostDeclarationThatSpansIt()
    {
        var begun = new List<string>();

        var innermost = CodeHeldLines.Innermost(
            [Node("B", 3, 4), Node("B.x", 3, 3), Node("A", 2, 6), Node("C", 6, 6), Node("D", 8, 8)],
            9,
            (node, around) => begun.Add($"{node.Id.Whole()} in {around?.Id.Whole() ?? "none"}"));

        Assert.Equal([null, null, "A", "B.x", "B", "A", "C", null, "D", null], innermost.Select(node => node?.Id.Whole()));
        Assert.Equal(["A in none", "B in A", "B.x in B", "C in A", "D in none"], begun);
    }

    /// <summary>
    /// A declaration holds the lines none inside it does, and each declaration inside it, by its id alone, where it begins:
    /// so what changes inside an inner one is no change of it. A name declared more than once holds what each of them does,
    /// in their order, and one that holds nothing itself is none.
    /// </summary>
    [Fact]
    public void ADeclaration_HoldsItsOwnLines_AndEachInsideItByItsIdAlone()
    {
        string[] lines = ["using", "class A", "  B 1", "  B 2", "  a", "  C", "}", "", "class A", "  a 2"];
        string[] inside = [.. lines.Select(line => line.Replace("B ", "other ", StringComparison.Ordinal))];

        var own = CodeHeldLines.Own([Node("A", 2, 7), Node("A.B", 3, 4), Node("A.C", 6, 6), Node("A.C.D", 6, 6), Node("A", 9, 10)], lines);

        Assert.Equal(["class A", "<A.B>", "  a", "<A.C>", "}", "class A", "  a 2"], Said("A"));
        Assert.Equal(["  B 1", "  B 2"], Said("A.B"));
        Assert.Equal(["<A.C.D>"], Said("A.C"));
        Assert.Equal(["  C"], Said("A.C.D"));
        Assert.Empty(Said("Z"));
        Assert.Equal(own["A"], CodeHeldLines.Own([Node("A", 2, 7), Node("A.B", 3, 4), Node("A.C", 6, 6), Node("A", 9, 10)], inside)["A"]);

        IEnumerable<string> Said(string id) => own[id].Select(piece => piece.Line ?? $"<{piece.Inner!.Whole()}>");
    }

    private static ExtractNode Node(string id, int start, int end) => new(id, CodeNodeKinds.Member, id, id, start, end, id) { Digest = "digest" };
}
