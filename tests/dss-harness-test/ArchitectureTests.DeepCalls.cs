using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>The one owner of a call given a stack for its depth, by its path relative to <c>src</c>.</summary>
    private const string SizedStacks = @"DssHarness.Core\Walks\DeepCalls.cs";

    /// <summary>
    /// The calls given a stack as deep as their input nests (<c>DeepCalls</c>), each a library's own recursion, which nothing
    /// else can be made of: how many a source makes, by its path relative to <c>src</c>.
    /// </summary>
    private static readonly (string File, int Calls)[] LibrariesRecursions =
    [
        (@"DssHarness.Core\Codebase\Languages\CSharpExtractor.cs", 2),
        (@"DssHarness.Core\Orchestration\Flow\FrozenDefinition.cs", 1),
        (@"DssHarness.Core\Yaml\YamlReading.cs", 1),
    ];

    /// <summary>
    /// Only a library's recursion is given a stack for its depth: each collection the runtime makes goes through a thread's
    /// whole stack, so a recursion of the tool's own that deep takes time that grows faster than its depth, though the steps
    /// it counts grow evenly and no count shows it. So no source calls anything of <c>DeepCalls</c> but the libraries' own
    /// (<see cref="LibrariesRecursions"/>), and none outside it asks the runtime how much stack is left or gives a thread a
    /// stack of a size, however it writes it. What this counts is the stacks asked for: that a walk of the tool's own is no
    /// call inside a call at all is held by its own row on a small stack (<see cref="SmallStack"/>), which such a walk ends at
    /// 100,000 levels.
    /// </summary>
    [Fact]
    public void OnlyALibrarysRecursion_IsGivenAStackForItsDepth()
    {
        var calls = new List<(string File, int Calls)>();
        var elsewhere = new List<string>();

        foreach (var (file, lines) in SourcesUnderSrc().OrderBy(source => source.Relative, StringComparer.Ordinal))
        {
            var text = string.Join('\n', lines);

            if (file == SizedStacks || !(text.Contains("DeepCalls", StringComparison.Ordinal) || text.Contains("SufficientExecutionStack", StringComparison.Ordinal) || text.Contains("Thread", StringComparison.Ordinal)))
            {
                continue;
            }

            var nodes = CSharpSyntaxTree.ParseText(text, cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken)
                .DescendantNodes()
                .ToList();

            if (nodes.OfType<MemberAccessExpressionSyntax>().Count(access => Last(access.Expression) == "DeepCalls") is > 0 and var made)
            {
                calls.Add((file, made));
            }

            elsewhere.AddRange(nodes
                .Where(node => node is UsingDirectiveSyntax { Name: { } named } && Last(named) == "DeepCalls"
                    || node is SimpleNameSyntax { Identifier.ValueText: "EnsureSufficientExecutionStack" or "TryEnsureSufficientExecutionStack" }
                    || node is BaseObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: > 1 } creation && Made(creation) == "Thread")
                .Select(node => $"{file}: {node}"));
        }

        Assert.Equal(LibrariesRecursions, calls);
        Assert.Empty(elsewhere);

        // The last name of what an expression or a type names: however much of its namespace it writes.
        static string? Last(SyntaxNode? node) => node?.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().LastOrDefault()?.Identifier.ValueText;

        // The type a creation makes: its own, or that of the declaration it fills where it names none.
        static string? Made(BaseObjectCreationExpressionSyntax creation)
            => Last(creation is ObjectCreationExpressionSyntax { Type: var type } ? type : creation.FirstAncestorOrSelf<VariableDeclarationSyntax>()?.Type);
    }
}
