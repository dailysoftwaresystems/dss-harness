using DssHarness.Core;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>The name of each contract some source of the tool looks for the implementations of (<see cref="CoreImplementations{T}"/>), as the compiler's parser reads them.</summary>
    private static HashSet<string> ContractsAScanLooksFor()
        => SourcesUnderSrc()
            .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<GenericNameSyntax>())
            .Where(name => name.Identifier.ValueText == nameof(CoreImplementations<object>))
            .Select(name => Rightmost(name.TypeArgumentList.Arguments[0]))
            .ToHashSet(StringComparer.Ordinal);
}
