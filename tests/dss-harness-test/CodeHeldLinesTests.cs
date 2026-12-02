using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>What is inside what among a file's declarations, which lines each holds itself, and what each holds.</summary>
public sealed class CodeHeldLinesTests
{
    /// <summary>
    /// A declaration's own lines are its span less what is inside it: what its file nests in it, what is declared in the
    /// scope a type of the file names, and, of what stands for the file's top, all that is declared beside it - never what
    /// only stands within its lines, which holds those lines as its own too. One rule of who holds a line, so a change and
    /// a line no told declaration holds are told alike: red where what is inside what were read by the spans alone.
    /// </summary>
    [Fact]
    public void ADeclarationsOwnLines_AreItsSpanLessWhatIsInsideIt_ByWhatIsInsideWhat()
    {
        ExtractNode[] nodes =
        [
            Node("(top)", 1, 16) with { Top = true },
            Node("A", 2, 6),
            Node("A.B", 3, 4, parent: "A"),
            Node("A.B.x", 3, 3, parent: "A.B"),
            Node("A.C", 6, 6, parent: "A"),
            Node("D", 8, 8),
            Node("F", 10, 14),
            Node("G", 11, 12),
            Node("V", 17, 20) with { Kind = CodeNodeKinds.Type },
            Node("V.m", 18, 18) with { Scope = QualifiedName.Of("V") },
        ];
        var held = new CodeHeldLines(nodes);

        IReadOnlyList<(int Start, int End)> Own(string id)
        {
            var node = nodes.Single(one => one.Id.Whole() == id);
            return held.Of(node).Runs(node.Start, node.End);
        }

        Assert.Equal([(1, 1), (7, 7), (9, 9), (15, 16)], Own("(top)"));
        Assert.Equal([(2, 2), (5, 5)], Own("A"));
        Assert.Equal([(4, 4)], Own("A.B"));
        Assert.Equal([(3, 3)], Own("A.B.x"));

        // What its file does not nest in it is not inside it, wherever it stands: its lines are its own too.
        Assert.Equal([(10, 14)], Own("F"));
        Assert.Equal([(11, 12)], Own("G"));
        Assert.Equal([(17, 17), (19, 20)], Own("V"));
        Assert.Same(held.Of(nodes[1]), held.Of(nodes[1]));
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
        ExtractNode[] nodes = [Node("A", 2, 7), Node("A.B", 3, 4, parent: "A"), Node("A.C", 6, 6, parent: "A"), Node("A.C.D", 6, 6, parent: "A.C"), Node("A", 9, 10)];

        var held = new CodeHeldLines(nodes);

        Assert.Equal(["class A", "<A.B>", "  a", "<A.C>", "}", "class A", "  a 2"], Said(held, "A", lines));
        Assert.Equal(["  B 1", "  B 2"], Said(held, "A.B", lines));
        Assert.Equal(["<A.C.D>"], Said(held, "A.C", lines));
        Assert.Equal(["  C"], Said(held, "A.C.D", lines));
        Assert.Empty(Said(held, "Z", lines));
        Assert.Equal(held.Pieces("A", lines), new CodeHeldLines([.. nodes.Where(node => node.Id.Whole() != "A.C.D")]).Pieces("A", inside));

        static IEnumerable<string> Said(CodeHeldLines held, string id, IReadOnlyList<string> lines) => held.Pieces(id, lines).Select(piece => piece.Line ?? $"<{piece.Inner!.Whole()}>");
    }

    /// <summary>
    /// A changed line is held by each declaration whose own lines it is, as the change was told by: one written within
    /// another's lines that its file does not nest in it is held by both, so a change either is told by leaves no line
    /// untold - and one neither is told by does.
    /// </summary>
    [Fact]
    public void AChangedLine_IsToldByEachDeclarationWhoseOwnLinesItIs()
    {
        ExtractNode[] nodes = [Node("F", 1, 4), Node("G", 2, 3)];
        string[] before = ["f", "g 1", "g 2", "end"];
        string[] after = ["f", "g 1", "g 3", "end"];
        var hunks = CodeLineDiff.Hunks(before, after);

        bool Untold(params string[] told)
            => CodeUntoldLines.Any(nodes, before, nodes, after, hunks, [.. told.Select(id => new CodeChangedNode(id, CodeNodeKinds.Member, id, "f.txt", 1, 4, CodeChanges.Changed, [], null))]);

        Assert.Equal([new CodeLineHunk(3, 1, 1, 3)], hunks);
        Assert.False(Untold("F"));
        Assert.False(Untold("G"));
        Assert.True(Untold());
    }

    private static ExtractNode Node(string id, int start, int end, string? parent = null)
        => new(id, CodeNodeKinds.Member, id, id, start, end, id) { Digest = "digest", Parent = parent is null ? null : QualifiedName.Of(parent) };
}
