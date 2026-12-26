using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>The names by which .NET itself makes a decimal of another number, but for a cast and a constructor: what is bound to tell.</summary>
    private static readonly HashSet<string> DecimalMakers = new(StringComparer.Ordinal) { "ToDecimal", "CreateChecked", "CreateSaturating", "CreateTruncating" };

    /// <summary>
    /// A double becomes a decimal by its one owner alone (<c>AgentPrices.Decimal</c>), of the digits a double holds for
    /// certain: .NET's own conversion - a cast, <c>new decimal</c>, <c>Convert.ToDecimal</c>, <c>decimal.CreateChecked</c> -
    /// writes out the double's binary value since .NET 11, so five thousandths of a dollar are said with 28 digits. No source of
    /// the tool asks it. A decimal read of a text's own digits passes, as JSON's is. Read from every source as the compiler binds it.
    /// </summary>
    [Fact]
    public void NoDoubleBecomesADecimal_ButByItsOneOwner()
        => Assert.Empty(ToolCompiled.Value.SyntaxTrees.SelectMany(tree => DecimalsOfDoubles(ToolCompiled.Value, tree))
            .Select(node => $"{Path.GetFileName(node.SyntaxTree.FilePath)}({node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}): {node}, to be asked of AgentPrices.Decimal"));

    /// <summary>The guard above finds each way .NET makes a decimal of a double or a float, and passes what makes one of a whole number or of digits.</summary>
    [Fact]
    public void EachWayADoubleBecomesADecimal_IsFound()
    {
        var token = TestContext.Current.CancellationToken;
        string[] lines =
        [
            "public static class Control",
            "{",
            "    public static void Asks(double real, float small, double? maybe, long whole, string text, System.Text.Json.Nodes.JsonValue value)",
            "    {",
            "        _ = (decimal)real; // found",
            "        _ = (decimal)small; // found",
            "        _ = (decimal?)maybe; // found",
            "        _ = (System.Decimal)(real * 2); // found",
            "        _ = new decimal(real); // found",
            "        decimal made = new(small); // found",
            "        _ = System.Convert.ToDecimal(real); // found",
            "        System.Func<double, decimal> convert = System.Convert.ToDecimal; // found",
            "        _ = decimal.CreateChecked(real); // found",
            "        _ = decimal.CreateSaturating(small); // found",
            "        _ = (decimal)whole;",
            "        _ = new decimal(whole);",
            "        _ = System.Convert.ToDecimal(whole);",
            "        _ = decimal.CreateChecked(whole);",
            "        _ = decimal.Parse(text);",
            "        _ = value.TryGetValue<decimal>(out made);",
            "        _ = (double)made;",
            "        decimal? none = null;",
            "        _ = (decimal?)none ?? 1.5m;",
            "    }",
            "}",
        ];
        var control = CSharpSyntaxTree.ParseText(string.Join('\n', lines), AsBuilt, "Control.cs", cancellationToken: token);
        var compilation = ToolCompiled.Value.AddSyntaxTrees(control);

        Assert.Empty(compilation.GetSemanticModel(control).GetDiagnostics(cancellationToken: token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        Assert.Equal(
            lines.Index().Where(line => line.Item.EndsWith("// found", StringComparison.Ordinal)).Select(line => line.Index),
            DecimalsOfDoubles(compilation, control).Select(node => node.GetLocation().GetLineSpan().StartLinePosition.Line));
    }

    /// <summary>Where <paramref name="tree"/>, a source of <paramref name="compilation"/>, has .NET make a decimal of a double or a float, in the source's order.</summary>
    private static IEnumerable<SyntaxNode> DecimalsOfDoubles(CSharpCompilation compilation, SyntaxTree tree)
    {
        var token = TestContext.Current.CancellationToken;
        var model = compilation.GetSemanticModel(tree);

        return tree.GetRoot(token).DescendantNodes().Where(node => node switch
        {
            CastExpressionSyntax cast when cast.Type.ToString().Contains("ecimal", StringComparison.Ordinal)
                => Is(model.GetTypeInfo(cast, token).Type, SpecialType.System_Decimal) && IsReal(model.GetTypeInfo(cast.Expression, token).Type),
            BaseObjectCreationExpressionSyntax { ArgumentList.Arguments.Count: 1 } made when made is not ObjectCreationExpressionSyntax spelt || spelt.Type.ToString().Contains("ecimal", StringComparison.Ordinal)
                => model.GetSymbolInfo(made, token).Symbol is IMethodSymbol { ContainingType.SpecialType: SpecialType.System_Decimal, Parameters: [var one] } && IsReal(one.Type),
            // Bound by its name, so one handed on as a delegate is found as one called is.
            SimpleNameSyntax name when DecimalMakers.Contains(name.Identifier.ValueText)
                => model.GetSymbolInfo(name, token).Symbol is IMethodSymbol { Parameters: [var of, ..] } method && Is(method.ReturnType, SpecialType.System_Decimal) && IsReal(of.Type),
            _ => false,
        });

        static bool IsReal(ITypeSymbol? type) => Is(type, SpecialType.System_Double) || Is(type, SpecialType.System_Single);

        static bool Is(ITypeSymbol? type, SpecialType special)
            => type?.SpecialType == special || type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var held] } && held.SpecialType == special;
    }
}
