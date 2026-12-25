using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>What C#'s resolver reads of code outside the repository (<see cref="CSharpLibraries"/>): each id a model names is its library's, named once.</summary>
public sealed class CSharpLibrariesTests
{
    /// <summary>
    /// Every id the models <see cref="CSharpLibraries.All"/> holds name is one its library declares, each named once, as the compiler names it by its
    /// documentation id: a model naming one no compiler binds would never be met - the sequences' interfaces and the
    /// attribute usage the binder reads by id among them. Each member reflection's model names by its type and its name is one that
    /// type declares, said once. Each attribute class of the test frameworks' table this build has the framework of - xUnit's, and the
    /// runtime's - is one its library declares.
    /// </summary>
    [Fact]
    public void EveryMemberALibrarysModelNames_IsOneItsLibraryDeclares()
    {
        var references = CSharpTrees.Framework
            .Append(typeof(Microsoft.Extensions.DependencyInjection.ActivatorUtilities).Assembly.Location)
            .Append(typeof(Xunit.FactAttribute).Assembly.Location)
            .Append(typeof(Xunit.Assert).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("models", references: references);
        var said = CSharpLibraries.Reflection.SelectMany(finding => finding.Members.Select(member => (finding.Type, Member: member))).ToList();

        Assert.DoesNotContain(CSharpLibraries.All, id => DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is null);
        Assert.Equal(CSharpLibraries.All.Count, CSharpLibraries.All.Distinct(StringComparer.Ordinal).Count());
        Assert.Subset(CSharpLibraries.All.ToHashSet(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal) { CSharpLibraries.SequenceType, CSharpLibraries.AsyncSequenceType, CSharpLibraries.AttributeUsageType });
        Assert.DoesNotContain(said, one => DocumentationCommentId.GetFirstSymbolForDeclarationId(one.Type, compilation) is not INamedTypeSymbol type || type.GetMembers(one.Member).IsEmpty);
        Assert.Equal(said.Count, said.Distinct().Count());
        Assert.DoesNotContain(
            CSharpLibraries.TestAttributes.Where(attribute => attribute.Value.Framework is null || attribute.Value.Framework == CodeTestFrameworks.XUnit).Select(attribute => attribute.Key),
            id => DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is not INamedTypeSymbol { TypeKind: TypeKind.Class } type || type.BaseType is null);
        Assert.Equal(["Assembly", "SearchOption.TopDirectoryOnly", "new FactAttribute"], new[] { CSharpLibraries.AssemblyType, CSharpLibraries.TopDirectoryOnly, "M:Xunit.FactAttribute.#ctor(System.String)" }.Select(CSharpLibraries.ShortOf));
    }

    /// <summary>
    /// A model's table that names an id twice is refused where it is made, whether it is keyed by the id or a set of ids: a
    /// dictionary's second row of an id would write over the first, and a set would drop the second, so the rule one of them
    /// says would be lost with nothing said. A table that names each id once keeps every row, in its order.
    /// </summary>
    [Fact]
    public void AModelsTableNamingAnIdTwice_IsRefused_NeverWrittenOverOrDropped()
    {
        Assert.Equal(
            [("T:Shop.B", 2), ("T:Shop.A", 1)],
            CSharpLibraries.Table<string, int>([("T:Shop.B", 2), ("T:Shop.A", 1)]).Select(entry => (entry.Key, entry.Value)));
        Assert.Equal(["T:Shop.A", "T:Shop.B"], CSharpLibraries.Set<string>(["T:Shop.B", "T:Shop.A"]).Order(StringComparer.Ordinal));
        Assert.Equal(
            "A library model names 'T:Shop.A' twice; a model says each id once.",
            Assert.Throws<InvalidOperationException>(() => CSharpLibraries.Table<string, int>([("T:Shop.A", 1), ("T:Shop.B", 2), ("T:Shop.A", 3)])).Message);
        Assert.Equal(
            "A library model names 'T:Shop.B' twice; a model says each id once.",
            Assert.Throws<InvalidOperationException>(() => CSharpLibraries.Set<string>(["T:Shop.B", "T:Shop.A", "T:Shop.B"])).Message);
    }

    /// <summary>
    /// An extension's call is told alike however the compiler gives its symbol - reduced, as a call on its first argument binds
    /// it, or as its static class declares it, as the call's operation gives it: what reflection does by it and its
    /// documentation id are its static class's, and a member no model names is told nothing.
    /// </summary>
    [Fact]
    public void AnExtensionsCall_IsToldAlike_ReducedOrAsItsClassDeclaresIt()
    {
        var references = CSharpTrees.Framework.Select(path => MetadataReference.CreateFromFile(path));
        var tree = CSharpSyntaxTree.ParseText("using System.Linq;\nusing System.Reflection;\nclass Finds\n{\n    object All() => typeof(Finds).GetRuntimeMethods();\n    object Other() => typeof(Finds).GetTypeInfo();\n    object None() => new[] { 1 }.AsEnumerable();\n}\n", cancellationToken: TestContext.Current.CancellationToken);
        var compilation = CSharpCompilation.Create("finds", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree);
        var calls = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>().ToList();
        var reduced = calls.Select(call => (IMethodSymbol)model.GetSymbolInfo(call, TestContext.Current.CancellationToken).Symbol!).ToList();
        var declared = calls.Select(call => ((Microsoft.CodeAnalysis.Operations.IInvocationOperation)model.GetOperation(call, TestContext.Current.CancellationToken)!).TargetMethod).ToList();

        Assert.All(reduced, method => Assert.NotNull(method.ReducedFrom));
        Assert.All(declared, method => Assert.Null(method.ReducedFrom));
        Assert.Equal(new string?[] { CSharpFindings.Members, null, null }, reduced.Select(CSharpLibraries.FindingOf));
        Assert.Equal(new string?[] { CSharpFindings.Members, null, null }, declared.Select(CSharpLibraries.FindingOf));
        Assert.Equal(
            new string?[] { "M:System.Reflection.RuntimeReflectionExtensions.GetRuntimeMethods(System.Type)", "M:System.Reflection.IntrospectionExtensions.GetTypeInfo(System.Type)", "M:System.Linq.Enumerable.AsEnumerable``1(System.Collections.Generic.IEnumerable{``0})" },
            reduced.Select(CSharpLibraries.IdOf));
        Assert.Equal(reduced.Select(CSharpLibraries.IdOf), declared.Select(CSharpLibraries.IdOf));
    }
}
