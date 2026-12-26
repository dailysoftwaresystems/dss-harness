using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Whether the code of a function given to a call is read by the compiler for one type alone. It reads such code once for each overload that may take the function, by the types each gives it, and takes the one it can: what the code
/// was bound to where it took another is said by nothing it is bound to now.
/// </summary>
internal static class CSharpGivenFunctions
{
    /// <summary>
    /// Whether what <paramref name="argument"/> holds is read once: it is of a type by itself, whatever it is given to, or each overload that may take the call's arguments gives a function written among them the same types. False
    /// where the compiler does not say what the others are. A step each overload the call may be of.
    /// </summary>
    /// <param name="model">The compiler's reading of the file.</param>
    /// <param name="argument">An argument a function is written in.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public static bool IsReadOnce(SemanticModel model, ArgumentSyntax argument, CancellationToken cancellationToken)
    {
        // A part of a tuple is given to what the tuple is.
        if (argument.Parent is TupleExpressionSyntax || IsOfItself(argument.Expression))
        {
            return true;
        }

        if (argument is not { Parent: ArgumentListSyntax { Arguments: var arguments, Parent: { } call } } || model.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol bound)
        {
            return false;
        }

        // What is called is a value, a function itself: there is no other.
        if (bound.MethodKind is MethodKind.DelegateInvoke or MethodKind.FunctionPointerSignature)
        {
            return true;
        }

        IEnumerable<ISymbol> others = call is InvocationExpressionSyntax invoked ? model.GetMemberGroup(invoked.Expression, cancellationToken) : bound.ContainingType.InstanceConstructors;
        var met = false;

        foreach (var other in others.OfType<IMethodSymbol>())
        {
            Work.Step();
            met |= SymbolEqualityComparer.Default.Equals(Declared(other), Declared(bound));

            if (MayTake(other, arguments) && !IsAlike(Declared(bound), Declared(other)))
            {
                return false;
            }
        }

        return met;
    }

    /// <summary>Whether a value written so is of a type nothing it is given to says; not so a function, nor what hands on what it is given to - a tuple, a choice of two, a list, a <c>new()</c> - or is not known here.</summary>
    private static bool IsOfItself(ExpressionSyntax value) => value switch
    {
        ParenthesizedExpressionSyntax within => IsOfItself(within.Expression),
        BinaryExpressionSyntax put => !put.IsKind(SyntaxKind.CoalesceExpression),
        _ => value is InvocationExpressionSyntax or ObjectCreationExpressionSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or ConditionalAccessExpressionSyntax or CastExpressionSyntax or AwaitExpressionSyntax
            or IsPatternExpressionSyntax or InterpolatedStringExpressionSyntax or PrefixUnaryExpressionSyntax,
    };

    private static IMethodSymbol Declared(IMethodSymbol method) => (method.ReducedFrom ?? method).OriginalDefinition;

    /// <summary>
    /// Whether two are alike in all they take but in what a function answers, so a function given to either is given the same types. Two that write the same of type parameters of other names are taken for unlike, and two of
    /// types that have such parameters of their own, which one name may say two of.
    /// </summary>
    private static bool IsAlike(IMethodSymbol one, IMethodSymbol other)
        => (SymbolEqualityComparer.Default.Equals(one.ContainingType, other.ContainingType) || (!one.ContainingType.IsGenericType && !other.ContainingType.IsGenericType))
            && one.Parameters.Select(Said).SequenceEqual(other.Parameters.Select(Said), StringComparer.Ordinal);

    private static string Said(IParameterSymbol parameter)
        => FunctionOf(parameter.Type) is { } function ? $"({string.Join(", ", function.Parameters.Select(part => $"{part.RefKind} {part.Type.ToDisplayString()}"))})" : $"{parameter.RefKind} {parameter.Type.ToDisplayString()}";

    /// <summary>What a function of <paramref name="type"/> is called with: a delegate's, or the one an expression tree is of; null of any other.</summary>
    private static IMethodSymbol? FunctionOf(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol { DelegateInvokeMethod: { } invoked } => invoked,
        INamedTypeSymbol { Name: "Expression", TypeArguments: [INamedTypeSymbol of] } => of.DelegateInvokeMethod,
        _ => null,
    };

    /// <summary>Whether <paramref name="method"/> may take <paramref name="arguments"/> by their count and by the functions written among them: one that takes fewer or more, or no function of so many parameters there, is not read for.</summary>
    private static bool MayTake(IMethodSymbol method, SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        // An extension's first is what it is called on.
        IParameterSymbol[] parameters = [.. Declared(method).Parameters.Skip(method.ReducedFrom is null ? 0 : 1)];

        if ((arguments.Count > parameters.Length && parameters is not [.., { IsParams: true }]) || arguments.Count < parameters.Count(parameter => !parameter.IsOptional && !parameter.IsParams))
        {
            return false;
        }

        return arguments.Index().All(argument =>
        {
            var count = argument.Item.Expression switch
            {
                SimpleLambdaExpressionSyntax => 1,
                ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters.Count,
                AnonymousMethodExpressionSyntax { ParameterList: { } list } => list.Parameters.Count,
                _ => -1,
            };
            var taken = argument.Item.NameColon is { } named ? parameters.FirstOrDefault(parameter => parameter.Name == named.Name.Identifier.ValueText) : parameters.ElementAtOrDefault(argument.Index);

            // What is no delegate may still take a function by the type it is of itself.
            return count < 0 || taken is null or { IsParams: true } || (FunctionOf(taken.Type) is { } function ? function.Parameters.Length == count
                : taken.Type is { TypeKind: TypeKind.TypeParameter or TypeKind.Error or TypeKind.Dynamic } or { SpecialType: SpecialType.System_Object or SpecialType.System_Delegate or SpecialType.System_MulticastDelegate }
                    or { Name: "Expression" or "LambdaExpression" or "ICloneable" or "ISerializable" });
        });
    }
}
