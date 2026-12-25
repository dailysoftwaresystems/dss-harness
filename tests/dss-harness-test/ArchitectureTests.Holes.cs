using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>
    /// A string of the tool that writes a hole of C# - <c>{</c>, a name, and a member of it, a call or an index - is an
    /// interpolated one: without its <c>$</c> it compiles, and a person reads the source of the expression where its value
    /// was meant. A name alone in braces - <c>{product}</c>, <c>${CLAUDE_EFFORT}</c> - is a placeholder the tool itself
    /// fills or tells of, and is let by; so is one a workflow's template writes - <c>{run.red}</c>, <c>{item.title}</c> -, which the
    /// help tells of: its members begin with a small letter, where a member of C# begins with a capital.
    /// </summary>
    [Fact]
    public void AStringThatWritesAHoleOfCSharp_IsInterpolated()
    {
        static IEnumerable<string> Written(string source)
            => CSharpSyntaxTree.ParseText(source).GetRoot(TestContext.Current.CancellationToken)
                .DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(literal => literal.IsKind(SyntaxKind.StringLiteralExpression) && HoleOfCSharp().IsMatch(literal.Token.ValueText))
                .Select(literal => literal.Token.ValueText);

        Assert.Empty(SourcesUnderSrc().SelectMany(source => Written(string.Join('\n', source.Lines)).Select(text => $"{source.Relative}: {text}")));
        Assert.Equal(
            ["a {b.Mend(c)}", "{call(1)}", "{at[0]}", "{maybe?.Name}", "{run.Id}", "{run.red.Length}", "{run.red} {b.Name}"],
            Written("""
                _ = "a {b.Mend(c)}" + "{call(1)}" + "{at[0]}" + "{maybe?.Name}" + "{run.Id}" + "{run.red.Length}" + "{run.red} {b.Name}" + "{run.red} {item.title}" + $"{b.Mend(c)}" + "{product} {{x}} ${CLAUDE_...} {Registry:";
                """));
    }

    /// <summary>A hole of C# left in a text: a name in a brace, then a member that begins with a capital, a call or an index.</summary>
    [GeneratedRegex(@"\{[A-Za-z_]\w*(\.[a-z]\w*)*(\?\.[A-Za-z_]|\.[A-Z]|\(|\[)")]
    private static partial Regex HoleOfCSharp();
}
