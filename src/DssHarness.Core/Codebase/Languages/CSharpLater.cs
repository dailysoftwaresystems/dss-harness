using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The one owner of what the C# part reads of a compiler that an older SDK's lacks, so the part names nothing of it and runs through each
/// (<see cref="CSharpCompilers.Lacking"/>): the compiler of SDK 8.0.1xx is Roslyn 4.8, of 9.0.3xx 4.14, of 10.0.1xx 5.0. What came with a syntax the older
/// one never meets - an extension block, a partial property - is told by its kind, a number, or by the member the compiler has or none; and what a
/// collection expression makes, which 4.8 parses and binds and tells no operation of, by the compiler's binding of the very calls
/// C# says it stands for.
/// </summary>
internal static class CSharpLater
{
    private static readonly Func<IPropertySymbol, IPropertySymbol?>? Definition = Reads<Func<IPropertySymbol, IPropertySymbol?>>(typeof(IPropertySymbol), "PartialDefinitionPart");
    private static readonly Func<IPropertySymbol, IPropertySymbol?>? Implementation = Reads<Func<IPropertySymbol, IPropertySymbol?>>(typeof(IPropertySymbol), "PartialImplementationPart");

    /// <summary>What reads an operation of a collection expression, and one of a spread in it; null of a compiler that tells none.</summary>
    private static readonly (Func<IOperation, ImmutableArray<IOperation>> Elements, Func<IOperation, IMethodSymbol?> Made, Func<IOperation, ITypeSymbol?> Spread)? Collections = Told();

    /// <summary><paramref name="node"/> as an extension block; null where it is none.</summary>
    /// <param name="node">A piece of a tree.</param>
    public static TypeDeclarationSyntax? ExtensionBlock(SyntaxNode? node) => node is TypeDeclarationSyntax type && type.IsKind(SyntaxKind.ExtensionBlockDeclaration) ? type : null;

    /// <summary>Whether <paramref name="type"/> is an extension block's.</summary>
    /// <param name="type">A type.</param>
    public static bool IsExtension(ITypeSymbol type) => type.TypeKind == TypeKind.Extension;

    /// <summary>The definition of the partial property <paramref name="property"/> implements; null where it implements none.</summary>
    /// <param name="property">A property.</param>
    public static IPropertySymbol? DefinitionOf(IPropertySymbol property) => Definition?.Invoke(property);

    /// <summary>The implementation of the partial property <paramref name="property"/> defines; null where it has none.</summary>
    /// <param name="property">A property.</param>
    public static IPropertySymbol? ImplementationOf(IPropertySymbol property) => Implementation?.Invoke(property);

    /// <summary>Whether <paramref name="operation"/> is a collection expression's, which a compiler that tells no such operation gives as one of no kind.</summary>
    /// <param name="operation">An operation.</param>
    public static bool IsCollection([NotNullWhen(true)] IOperation? operation)
        => operation is { Kind: OperationKind.CollectionExpression } or { Kind: OperationKind.None, Syntax: CollectionExpressionSyntax };

    /// <summary>The value each element of the collection expression <paramref name="operation"/> gives it, in their order.</summary>
    /// <param name="operation">A collection expression's operation (<see cref="IsCollection"/>).</param>
    public static IEnumerable<IOperation> ElementsOf(IOperation operation)
        => operation.Kind == OperationKind.CollectionExpression && Collections is { } told ? told.Elements(operation) : operation.ChildOperations;

    /// <summary>What the collection expression <paramref name="operation"/> makes and is given; one no code writes among them, which a call makes of the arguments it lists for a <c>params</c> parameter that is no array.</summary>
    /// <param name="operation">A collection expression's operation (<see cref="IsCollection"/>).</param>
    /// <param name="model">The model of its tree.</param>
    public static CSharpCollection CollectionOf(IOperation operation, SemanticModel model)
        => operation.Kind == OperationKind.CollectionExpression && Collections is { } told
            ? new(operation.Type, told.Made(operation), [.. told.Elements(operation).Select(one => new CSharpElement(one.Syntax, one.Kind == OperationKind.Spread ? told.Spread(one) : null, one))], null)
            : BoundOf((CollectionExpressionSyntax)operation.Syntax, model);

    /// <summary>The type of the value <paramref name="element"/> gives its collection, as <see cref="CSharpBinder.Taken"/> says a value's; of a spread, each value's.</summary>
    /// <param name="element">An element of a collection expression.</param>
    /// <param name="model">The model of its tree.</param>
    public static ITypeSymbol? TypeOf(CSharpElement element, SemanticModel model)
    {
        if (element.Item is not null || element.Syntax is not ExpressionElementSyntax { Expression: var written })
        {
            return element.Item ?? (element.Value is { } value ? CSharpBinder.Taken(value) : null);
        }

        // A null is of no type, as the compiler's operation of it says.
        while (written is ParenthesizedExpressionSyntax held)
        {
            Work.Step();
            written = held.Expression;
        }

        var told = model.GetTypeInfo(written);
        return written.IsKind(SyntaxKind.NullLiteralExpression) ? null : told.Type is null || model.GetConversion(written).IsUserDefined ? told.ConvertedType : told.Type;
    }

    /// <summary>
    /// What <paramref name="syntax"/> makes, as the compiler binds what C# says it stands for: the method the type's
    /// <c>CollectionBuilder</c> attribute names, given the elements; else a constructor of no arguments, where the type is a class or a structure that is walked.
    /// Nothing the repository declares makes any other - an array, a span, an interface's.
    /// </summary>
    internal static CSharpCollection BoundOf(CollectionExpressionSyntax syntax, SemanticModel model)
    {
        var type = model.GetTypeInfo(syntax).ConvertedType;
        var elements = syntax.Elements.Select(element => new CSharpElement(element, element is SpreadElementSyntax spread ? ItemOf(model.GetTypeInfo(spread.Expression).Type) : null, null)).ToList();
        var unsaid = syntax.Elements.Zip(elements).FirstOrDefault(one => one.First is SpreadElementSyntax && one.Second.Item is null).First is { } spreading ? $"what '{spreading}' gives each element is not told by its type" : null;

        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Interface } named)
        {
            return new(type, null, elements, unsaid);
        }

        IMethodSymbol? made = null;

        if (named.OriginalDefinition.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.CollectionBuilderAttribute") is { } built)
        {
            if (built.ConstructorArguments is [{ Value: INamedTypeSymbol builder }, { Value: string method }])
            {
                var item = ItemOf(named);
                var given = named.TypeArguments.IsEmpty ? string.Empty : $"<{string.Join(", ", named.TypeArguments.Select(Whole))}>";
                made = item is null ? null : Called($"{Whole(builder)}.{method}{given}(default(global::System.ReadOnlySpan<{Whole(item)}>))");
            }

            return new(type, made, elements, made is null ? $"the method that builds a '{named.ToDisplayString()}' is not told" : unsaid);
        }

        if (named.TypeKind == TypeKind.Interface || named.SpecialType != SpecialType.None || !named.AllInterfaces.Any(face => face.SpecialType == SpecialType.System_Collections_IEnumerable))
        {
            return new(type, null, elements, unsaid);
        }

        made = Called($"new {Whole(named)}()");
        return new(type, made, elements, made is null ? $"the constructor that makes a '{named.ToDisplayString()}' is not told" : unsaid);

        IMethodSymbol? Called(string call) => model.GetSpeculativeSymbolInfo(syntax.SpanStart, SyntaxFactory.ParseExpression(call), SpeculativeBindingOption.BindAsExpression).Symbol as IMethodSymbol;
    }

    /// <summary>What walking a value of <paramref name="type"/> gives, as its one <c>IEnumerable&lt;T&gt;</c>, its array or its span says; null where none or more than one does.</summary>
    private static ITypeSymbol? ItemOf(ITypeSymbol? type) => type switch
    {
        IArrayTypeSymbol array => array.ElementType,
        INamedTypeSymbol { IsGenericType: true, TypeArguments: [var item], Name: "Span" or "ReadOnlySpan", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } => item,
        not null => type.AllInterfaces.Append(type as INamedTypeSymbol).Where(face => face?.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T).ToList() is [{ } only] ? only.TypeArguments[0] : null,
        _ => null,
    };

    private static string Whole(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static (Func<IOperation, ImmutableArray<IOperation>> Elements, Func<IOperation, IMethodSymbol?> Made, Func<IOperation, ITypeSymbol?> Spread)? Told()
    {
        var compiler = typeof(IOperation).Assembly;

        return compiler.GetType("Microsoft.CodeAnalysis.Operations.ICollectionExpressionOperation") is { } collection && compiler.GetType("Microsoft.CodeAnalysis.Operations.ISpreadOperation") is { } spread
            && Of<ImmutableArray<IOperation>>(collection, "Elements") is { } elements && Of<IMethodSymbol?>(collection, "ConstructMethod") is { } made && Of<ITypeSymbol?>(spread, "ElementType") is { } item
            ? (elements, made, item) : null;

        // A property of an operation's own interface, read of any operation that is one.
        static Func<IOperation, T>? Of<T>(Type type, string name)
            => (Func<IOperation, T>?)typeof(CSharpLater).GetMethod(nameof(Cast), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.MakeGenericMethod(type, typeof(T)).Invoke(null, [name]);
    }

    private static Func<IOperation, T>? Cast<TOperation, T>(string name)
        where TOperation : class, IOperation
        => Reads<Func<TOperation, T>>(typeof(TOperation), name) is { } read ? operation => read((TOperation)operation) : null;

    private static TRead? Reads<TRead>(Type type, string name)
        where TRead : Delegate
        => type.GetProperty(name)?.GetMethod?.CreateDelegate<TRead>();
}

/// <summary>What a collection expression makes and is given.</summary>
/// <param name="Type">The type it makes a value of; null where the compiler says none.</param>
/// <param name="Made">The method that makes it: a constructor, or the one its type's builder names; null of an array, a span or an interface's.</param>
/// <param name="Elements">Each element, in their order.</param>
/// <param name="Unsaid">What the compiler does not say of it; null where it says all.</param>
internal sealed record CSharpCollection(ITypeSymbol? Type, IMethodSymbol? Made, IReadOnlyList<CSharpElement> Elements, string? Unsaid);

/// <summary>One element of a collection expression.</summary>
/// <param name="Syntax">What the code writes.</param>
/// <param name="Item">Of a spread, the type of what each value it gives is; null of any other.</param>
/// <param name="Value">The compiler's operation of it; null of a compiler that tells none.</param>
internal sealed record CSharpElement(SyntaxNode Syntax, ITypeSymbol? Item, IOperation? Value);
