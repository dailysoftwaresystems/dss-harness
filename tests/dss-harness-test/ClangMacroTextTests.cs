using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>The words of a file as its preprocessor meets them (<see cref="ClangMacroText"/>), and what of its names macros may join (<see cref="ClangMacroPieces"/>).</summary>
public sealed class ClangMacroTextTests
{
    [Theory]
    [InlineData("int a = LIMIT;", "Code int 1, Code a 1, Code LIMIT 1")]
    [InlineData("#define LIMIT(x) A_##x \\\n  B // C\nD", "Defined LIMIT 1, Text x 1, Text A_ 1, Joining ## 1, Text x 1, Text B 2, Code D 3")]
    [InlineData("  # if A /* B\n C */ && D\nE", "Directive A 1, Directive D 2, Code E 3")]
    [InlineData("#undef A\n#include <b.h>\n#", "Defined A 1, Directive b 2, Directive h 2")]
    [InlineData("a // b \\\nc\nd", "Code a 1, Code d 3")]
    [InlineData("\"a \\\" b\" c 'd' 1'000 e", "Code c 1, Code 1'000 1, Code e 1")]
    [InlineData("#error don't\nA", "Directive don 1, Code A 2")]
    [InlineData("R\"x(\" A\n)\" )x\" B", "Code B 2")]
    [InlineData("u8R\"(A)\" B LIMIT_R\"C\" D", "Code B 1, Code LIMIT_R 1, Code D 1")]
    [InlineData("\u00e9t\u00e9 a#b", "Code \u00e9t\u00e9 1, Code a 1, Code b 1")]
    public void EachWord_IsToldByWhereItStands(string text, string words)
        => Assert.Equal(words, string.Join(", ", ClangMacroText.Words(text).Select(word => $"{word.Kind} {text.Substring(word.At, word.Length)} {word.Line}")));

    [Theory]
    [InlineData("PICK(debug) + 1", 11)]
    [InlineData("PICK /* a ( */ (\"(\", ')', (b)) (c);", 34)]
    [InlineData("PICK + (1)", 4)]
    [InlineData("PICK(debug", 4)]
    public void AUse_EndsWithAllItIsGiven(string text, int end) => Assert.Equal((uint)end, ClangMacroText.GivenEnd(text, 4));

    [Theory]
    [InlineData("LEVEL_debug", true)]
    [InlineData("LEVEL_", false)]
    [InlineData("LEVEL_debug2", true)]
    [InlineData("LEVEL_trace", false)]
    [InlineData("debugLEVEL_", true)]
    public void AName_IsJoinedOfTwoWordsOrMore(string name, bool isMade)
    {
        var pieces = new ClangMacroPieces();
        pieces.Add("LEVEL_", ClangWordKind.Text);
        pieces.Add("debug", ClangWordKind.Code);
        pieces.Add("2", ClangWordKind.Code);

        Assert.False(pieces.Make(name));

        pieces.Add("##", ClangWordKind.Joining);

        Assert.Equal(isMade, pieces.Make(name));
    }
}
