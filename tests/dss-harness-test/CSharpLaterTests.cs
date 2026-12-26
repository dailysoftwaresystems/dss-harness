using DssHarness.Core.Codebase.Languages;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>What an older SDK's compiler does not tell (<see cref="CSharpLater"/>), held to what one that does says.</summary>
public sealed class CSharpLaterTests
{
    private const string Types = """
        using System.Collections;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;
        public class Bag : IEnumerable<int> { public Bag() { } public void Add(int one) { } public IEnumerator<int> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }
        public class Sized : IEnumerable<int> { public Sized(int size = 1) { } public Sized(string of) { } public void Add(int one) { } public IEnumerator<int> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }
        public class Listed : IEnumerable<int> { public Listed(params string[] of) { } public void Add(int one) { } public IEnumerator<int> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }
        public struct Few : IEnumerable<int> { public void Add(int one) { } public IEnumerator<int> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }
        public class Under : Bag { }
        public class Of<T> : IEnumerable<T> { public void Add(T one) { } public IEnumerator<T> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }
        [CollectionBuilder(typeof(Builds), nameof(Builds.Stack))] public class Stack : IEnumerable<int> { public IEnumerator<int> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }
        [CollectionBuilder(typeof(Builds), nameof(Builds.Row))] public class Row<T> : IEnumerable<T> { public IEnumerator<T> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }
        [CollectionBuilder(typeof(Builds), nameof(Builds.Faced))] public interface IFaced : IEnumerable<int> { }
        public static class Builds { public static Stack Stack(System.ReadOnlySpan<int> items) => null!; public static string Stack(int more) => ""; public static Row<T> Row<T>(System.ReadOnlySpan<T> items) => null!; public static Row<int> Row(int more) => null!; public static IFaced Faced(System.ReadOnlySpan<int> items) => null!; }
        """;

    /// <summary>
    /// What a collection expression makes, and what each value a spread in it gives is, is told by the type it is converted to as the compiler's own operation of it says it: by a
    /// constructor of no arguments, one whose arguments may be left out, the method its type's builder names, or none.
    /// </summary>
    [Theory]
    [InlineData("Bag", "[1, 2]", "Bag.Bag()")]
    [InlineData("Bag", "[]", "Bag.Bag()")]
    [InlineData("Bag", "[1, .. new Bag(), .. new int[1], .. new List<int>()]", "Bag.Bag()", "int, int, int")]
    [InlineData("Sized", "[1]", "Sized.Sized(int)")]
    [InlineData("Listed", "[1]", "Listed.Listed(params string[])")]
    [InlineData("Few", "[1]", "Few.Few()")]
    [InlineData("Under", "[1]", "Under.Under()")]
    [InlineData("Of<string>", "[\"\", .. new Of<string>()]", "Of<T>.Of()", "string")]
    [InlineData("Stack", "[1, .. new Stack()]", "Builds.Stack(System.ReadOnlySpan<int>)", "int")]
    [InlineData("Row<string>", "[\"\"]", "Builds.Row<T>(System.ReadOnlySpan<T>)")]
    [InlineData("IFaced", "[1]", "Builds.Faced(System.ReadOnlySpan<int>)")]
    [InlineData("List<int>", "[1]", "System.Collections.Generic.List<T>.List()")]
    [InlineData("int[]", "[1]", null)]
    [InlineData("IEnumerable<int>", "[1]", null)]
    [InlineData("IList<int>", "[1]", null)]
    [InlineData("System.ReadOnlySpan<int>", "[1]", null)]
    public void WhatACollectionMakes_IsToldByItsType_AsTheCompilersOperationTellsIt(string type, string written, string? made, string items = "")
    {
        var (model, collection) = Written(type, written);
        var told = CSharpLater.CollectionOf(model.GetOperation(collection, TestContext.Current.CancellationToken)!, model);
        var bound = CSharpLater.BoundOf(collection, model);

        Assert.True(CSharpLater.IsCollection(model.GetOperation(collection, TestContext.Current.CancellationToken)));
        Assert.Equal(made, told.Made?.OriginalDefinition.ToDisplayString());
        Assert.Equal(made, bound.Made?.OriginalDefinition.ToDisplayString());
        Assert.Equal(told.Type, bound.Type, SymbolEqualityComparer.Default);
        Assert.Equal(told.Elements.Select(element => (element.Syntax.Span, element.Item?.ToDisplayString())), bound.Elements.Select(element => (element.Syntax.Span, element.Item?.ToDisplayString())));
        Assert.Equal(items, string.Join(", ", bound.Elements.Select(element => element.Item?.ToDisplayString()).OfType<string>()));
        Assert.Null(told.Unsaid);
        Assert.Null(bound.Unsaid);
    }

    /// <summary>What each element gives is of the type the code has it of, whichever compiler's elements they are: a value's own, what its type's own conversion gives, and what a spread walks.</summary>
    [Fact]
    public void WhatEachElementGives_IsOfTheTypeTheCodeHasItOf()
    {
        var (model, collection) = Written("object[]", "[1, \"\", new Bag(), .. new int[1], null, default(Few), (object)2]");
        var (other, converted) = Written("Money[]", "[2, new Money(), new(), null]", "public class Money { public static implicit operator Money(int of) => null!; }");

        Assert.Equal("int, string, Bag, int, , Few, object", Types(CSharpLater.CollectionOf(model.GetOperation(collection, TestContext.Current.CancellationToken)!, model), model));
        Assert.Equal("int, string, Bag, int, , Few, object", Types(CSharpLater.BoundOf(collection, model), model));
        Assert.Equal("Money, Money, Money, ", Types(CSharpLater.CollectionOf(other.GetOperation(converted, TestContext.Current.CancellationToken)!, other), other));
        Assert.Equal("Money, Money, Money, ", Types(CSharpLater.BoundOf(converted, other), other));

        static string Types(CSharpCollection told, SemanticModel model) => string.Join(", ", told.Elements.Select(element => CSharpLater.TypeOf(element, model)?.ToDisplayString()));
    }

    /// <summary>What a call makes of the arguments it lists for a <c>params</c> parameter that is no array is a collection no code writes: told as one that is written, each argument of the type the code has it of.</summary>
    [Fact]
    public void WhatACallListsForAParamsCollection_IsTold_ThoughNoCodeWritesIt()
    {
        var tree = CSharpSyntaxTree.ParseText("using System.Collections; using System.Collections.Generic; class Bag : IEnumerable<object> { public void Add(object one) { } public IEnumerator<object> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; } class Uses { void Take(params Bag held) { } void Go() { Take(1, \"\"); } }", cancellationToken: TestContext.Current.CancellationToken);
        var model = Compiled(tree).GetSemanticModel(tree);
        var call = Assert.IsAssignableFrom<Microsoft.CodeAnalysis.Operations.IInvocationOperation>(model.GetOperation(tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>().Single(), TestContext.Current.CancellationToken));
        var value = call.Arguments.Single().Value;

        Assert.True(CSharpLater.IsCollection(value));
        var told = CSharpLater.CollectionOf(value, model);
        Assert.Equal("Bag.Bag()", told.Made?.ToDisplayString());
        Assert.Equal("int, string", string.Join(", ", told.Elements.Select(element => CSharpLater.TypeOf(element, model)?.ToDisplayString())));
    }

    /// <summary>What a type does not say of it is said, never passed over: a spread of what is walked by two types' values.</summary>
    [Fact]
    public void ASpreadWhoseTypeTellsNoOneValue_IsSaidUntold()
    {
        var (model, collection) = Written("List<object>", "[.. new Both()]", "public class Both : IEnumerable<int>, IEnumerable<string> { IEnumerator<int> IEnumerable<int>.GetEnumerator() => null!; public IEnumerator<string> GetEnumerator() => null!; IEnumerator IEnumerable.GetEnumerator() => null!; }");

        Assert.Equal("what '.. new Both()' gives each element is not told by its type", CSharpLater.BoundOf(collection, model).Unsaid);
    }

    /// <summary>An extension block, its type and a partial property's two parts are told by their kinds as the compiler's own names of them say.</summary>
    [Fact]
    public void AnExtensionBlock_AndAPartialPropertysParts_AreTold()
    {
        var tree = CSharpSyntaxTree.ParseText("static class E { extension(int one) { public int Two => 2; } } partial class P { public partial int A { get; } public partial int A => 1; }", new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken);
        var model = Compiled(tree).GetSemanticModel(tree);
        var types = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<TypeDeclarationSyntax>().ToList();
        var block = Assert.Single(types, type => CSharpLater.ExtensionBlock(type) is not null);
        var parts = types[^1].Members.Select(member => (IPropertySymbol)model.GetDeclaredSymbol(member, TestContext.Current.CancellationToken)!).ToList();

        Assert.IsType<ExtensionBlockDeclarationSyntax>(block);
        Assert.Equal([false, true, false], types.Select(type => CSharpLater.IsExtension(model.GetDeclaredSymbol(type, TestContext.Current.CancellationToken)!)));
        Assert.Equal((parts[1], (IPropertySymbol?)null), (CSharpLater.ImplementationOf(parts[0]), CSharpLater.DefinitionOf(parts[0])));
        Assert.Equal((parts[0], (IPropertySymbol?)null), (CSharpLater.DefinitionOf(parts[1]), CSharpLater.ImplementationOf(parts[1])));
    }

    private static (SemanticModel Model, CollectionExpressionSyntax Collection) Written(string type, string written, string more = "")
    {
        var tree = CSharpSyntaxTree.ParseText($"{Types}\n{more}\nclass Uses {{ void Go() {{ {type} held = {written}; }} }}", cancellationToken: TestContext.Current.CancellationToken);
        return (Compiled(tree).GetSemanticModel(tree), tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<CollectionExpressionSyntax>().Last());
    }

    private static CSharpCompilation Compiled(SyntaxTree tree)
    {
        var compilation = CSharpCompilation.Create("Later", [tree], [.. new[] { typeof(object).Assembly, System.Reflection.Assembly.Load("System.Runtime"), System.Reflection.Assembly.Load("System.Collections") }.Select(assembly => MetadataReference.CreateFromFile(assembly.Location))], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(each => each.Severity == DiagnosticSeverity.Error));
        return compilation;
    }
}
