using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>
    /// A failure made of what a git command said is handed that command's end too, by the makers that read off it whether this
    /// tool would not run it there (<see cref="DssHarness.Core.Git.GitFailure"/>): made of the words alone, a refusal no other
    /// try changes is taken for a git that did not answer, and the step it stops is run again for nothing.
    /// </summary>
    [Fact]
    public void AFailureMadeOfGitsWords_IsHandedTheCommandsEnd()
        => Assert.Empty(ToolCompiled.Value.SyntaxTrees.SelectMany(tree => GitsWordsAlone(tree.GetRoot())
            .Select(node => $"{Path.GetFileName(tree.FilePath)}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}")));

    /// <summary>What <see cref="AFailureMadeOfGitsWords_IsHandedTheCommandsEnd"/> refuses, and what it lets by.</summary>
    [Theory]
    [InlineData(true, "throw GitFailure.Of($\"no: {result.FailureSentence}\");")]
    [InlineData(true, "throw GitFailure.Of(\"no: \" + result.FailureMessage, worktreesUntold: true);")]
    [InlineData(true, "return GitFailure.Answer($\"no: {result.StandardError.Trim()}\");")]
    [InlineData(true, "throw new HarnessException(HarnessExit.CommandFailed, $\"no: {result.FailureSentence}\");")]
    [InlineData(false, "throw GitFailure.Of($\"no: {result.FailureSentence}\", met: result);")]
    [InlineData(false, "throw GitFailure.OfTheCommand($\"no: {result.FailureSentence}\", result);")]
    [InlineData(false, "throw GitFailure.Of(\"git answered with less than it said it would.\");")]
    public void GitsWordsAlone_AreFound(bool found, string statement)
        => Assert.Equal(found, GitsWordsAlone(CSharpSyntaxTree.ParseText($"class C {{ object M() {{ {statement} }} }}", cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken)).Any());

    /// <summary>Each making under <paramref name="root"/> of a failure that says a git command's words and is not handed its end.</summary>
    private static IEnumerable<Microsoft.CodeAnalysis.SyntaxNode> GitsWordsAlone(Microsoft.CodeAnalysis.SyntaxNode root)
        => root.DescendantNodes().Where(node => node switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "GitFailure" }, Name.Identifier.Text: "Of" or "Answer" } } made
                => made.ArgumentList.Arguments.All(argument => argument.NameColon?.Name.Identifier.Text != "met") && Reads(made.ArgumentList, "FailureSentence", "FailureMessage", "StandardError"),
            ObjectCreationExpressionSyntax { Type: IdentifierNameSyntax { Identifier.Text: "HarnessException" }, ArgumentList: { } arguments }
                => arguments.Arguments.FirstOrDefault()?.Expression.ToString() == "HarnessExit.CommandFailed" && Reads(arguments, "FailureSentence", "FailureMessage"),
            _ => false,
        });

    private static bool Reads(ArgumentListSyntax arguments, params string[] names)
        => arguments.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(read => names.Contains(read.Name.Identifier.Text, StringComparer.Ordinal));
}
