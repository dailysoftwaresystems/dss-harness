using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Whether a file that may put the question of <c>where T : new()</c> (<see cref="CSharpQuestions.New"/>) by a call puts it of none of the types whose answer moved: only where each place a method of that constraint
/// may be called at is of one of a few shapes, named here, of which the compiler says it: a call it takes for one method, on a type or a plain value and with plain values alone, each of a type of its own that is none of those types nor
/// made of one; an initializer of such elements, of a type with one <c>Add</c>; a list declared, set or returned as what asks for no <c>Add</c> another could be; and a name of the code's own. Any other shape - a type argument written, a function, a method or a choice of two given to such a call,
/// a list given to any - leaves the file to be bound again, so a case nobody thought of costs a binding, and never leaves a link the compiler no longer makes. A member that writes no name a value of one of the types is had by has none, whatever
/// the compiler reads it for, and the compiler is not asked of it.
/// </summary>
/// <remarks>What the file is bound to now is asked, of the compilation the change is in: a value of a type gone since is had there by nothing but what is in error, which is no proof.</remarks>
/// <param name="calls">The names of the methods, properties and indexers that put the question.</param>
/// <param name="types">The simple names of the types whose answer moved, of each built on one, and of what stands for one.</param>
/// <param name="given">The names a value of one of those is had by, those among them.</param>
internal sealed class CSharpUninferred(IReadOnlySet<string> calls, IReadOnlySet<string> types, IReadOnlySet<string> given)
{
    /// <summary>A collection's initializer, or a collection expression, calls it with no word of it.</summary>
    private const string Adding = "Add";

    private readonly bool _adds = calls.Contains(Adding);

    /// <summary>Whether a call of <paramref name="name"/> can be told: the code writes the name, or makes a collection by it. Another C# looks up where the code writes none may be called anywhere.</summary>
    /// <param name="name">The name of a method that puts the question.</param>
    public static bool IsTold(string name) => name == Adding || name is not (CSharpSurface.Indexer or CSharpSurface.Operator or CSharpSurface.Constructor) && !CSharpSurface.IsLookedUp(name);

    /// <summary>Whether <paramref name="tree"/>, of <paramref name="compilation"/>, is so proven.</summary>
    /// <param name="compilation">The build.</param>
    /// <param name="tree">A source of it.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public bool Is(CSharpCompilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
    {
        var model = compilation.GetSemanticModel(tree);
        var settled = new CSharpSettled(model, cancellationToken);
        var giving = new Dictionary<SyntaxNode, bool>();

        foreach (var node in tree.GetRoot(cancellationToken).DescendantNodes())
        {
            Work.Step();

            var place = node switch
            {
                SimpleNameSyntax name => calls.Contains(name.Identifier.ValueText),
                InitializerExpressionSyntax { RawKind: (int)SyntaxKind.CollectionInitializerExpression } or CollectionExpressionSyntax => _adds,
                _ => false,
            };

            if (place && MayHave(node) && !IsProven(node))
            {
                return false;
            }
        }

        return true;

        // Whether the member a place is in may have a value of one of the types: by a name it writes, or C# looks up there, or by one of what each type it is in is named, given or built on. The statements of a file with no
        // type of its own are one, for one has what another declares.
        bool MayHave(SyntaxNode place)
        {
            var member = place.FirstAncestorOrSelf<MemberDeclarationSyntax>() is { } within and not GlobalStatementSyntax ? within : tree.GetRoot(cancellationToken);

            if (!giving.TryGetValue(member, out var may))
            {
                giving[member] = may = Writes(member) || member.Ancestors().OfType<TypeDeclarationSyntax>().Any(type => given.Contains(type.Identifier.ValueText)
                    || (type.ParameterList is { } taken && Writes(taken)) || (type.BaseList is { } on && Writes(on)));
            }

            return may;
        }

        bool Writes(SyntaxNode within) => within.DescendantNodesAndSelf().Any(node =>
        {
            Work.Step();
            return (node is SimpleNameSyntax name && given.Contains(name.Identifier.ValueText)) || CSharpSurface.ImpliedBy(node.Kind()).Any(given.Contains);
        });

        // The shapes proven, each where the code around it is read once: whatever is none of these is not.
        bool IsProven(SyntaxNode place) => place switch
        {
            // Its name alone, for its words.
            SimpleNameSyntax { Parent: ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } } } => true,
            IdentifierNameSyntax name => (IsCalled(name) is { } call ? IsPlainCall(name, call) : IsOwn(name)) && settled.Is(name),
            InitializerExpressionSyntax listed => IsPlainlyAdded(listed) && settled.Is(listed),
            CollectionExpressionSyntax listed => IsPlainlyGiven(listed) && settled.Is(listed),
            _ => false,
        };

        // The call the name is of; null where what it names is not called.
        static InvocationExpressionSyntax? IsCalled(IdentifierNameSyntax name)
        {
            ExpressionSyntax whole = name.Parent switch
            {
                MemberAccessExpressionSyntax access when access.Name == name => access,
                MemberBindingExpressionSyntax bound => bound,
                _ => name,
            };
            return whole.Parent is InvocationExpressionSyntax call && call.Expression == whole ? call : null;
        }

        // A call the compiler takes for one method, by its name with no type argument, of a type, of the code's own or of a plain value, with plain values alone: each type any method of the name infers is had of those.
        bool IsPlainCall(IdentifierNameSyntax name, InvocationExpressionSyntax call)
            => model.GetSymbolInfo(call, cancellationToken).Symbol is not null
                && call.ArgumentList.Arguments.All(argument => IsPlain(argument.Expression))
                && name.Parent switch
                {
                    MemberAccessExpressionSyntax access => IsCalledOnPlain(access),
                    MemberBindingExpressionSyntax bound => bound.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault(each => each.WhenNotNull.Span.Contains(name.Span)) is { } may && IsPlain(may.Expression),
                    _ => true,
                };

        // What is named, and not called, is no method and no extension's: nothing is inferred for it.
        bool IsOwn(IdentifierNameSyntax name) => model.GetSymbolInfo(name, cancellationToken).Symbol is INamespaceOrTypeSymbol or ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or IFieldSymbol
            or IPropertySymbol { ContainingType.TypeKind: not TypeKind.Extension };

        // An initializer each of whose elements is plain, given to what is of none of them and has one Add of its own.
        bool IsPlainlyAdded(InitializerExpressionSyntax listed)
        {
            var into = listed.Parent switch
            {
                BaseObjectCreationExpressionSyntax made => model.GetTypeInfo(made, cancellationToken).Type,
                AssignmentExpressionSyntax set => model.GetTypeInfo(set.Left, cancellationToken).Type,
                _ => null,
            };

            return into is not null && IsApart(into) && OwnAdd(into) is not null
                && listed.Expressions.All(element => model.GetCollectionInitializerSymbolInfo(element, cancellationToken).Symbol is not null
                    && (element is InitializerExpressionSyntax many ? many.Expressions.All(IsPlain) : IsPlain(element)));
        }

        // A collection expression made into what asks for no Add another could be, where what it is made into is said by the code it stands in: what is declared, set or returned, a cast, or a choice between it and a plain
        // value or another list. One given to a call is made into what the call takes, which is not told here.
        bool IsPlainlyGiven(CollectionExpressionSyntax listed)
        {
            var at = OutOfParentheses(listed);

            if (at.Parent is ConditionalExpressionSyntax choice)
            {
                if (!IsPlainOrList(choice.WhenTrue == at ? choice.WhenFalse : choice.WhenTrue))
                {
                    return false;
                }

                at = OutOfParentheses(choice);
            }
            else if (at.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } either)
            {
                if (!IsPlain(either.Left))
                {
                    return false;
                }

                at = OutOfParentheses(either);
            }

            // What holds it may be of a type by itself, and makes the list one, wherever it stands.
            return at.Parent switch
            {
                _ when at != listed && model.GetTypeInfo(at, cancellationToken).Type is not null => AsksForNoAdd(model.GetTypeInfo(listed, cancellationToken).ConvertedType),
                CastExpressionSyntax cast => AsksForNoAdd(model.GetTypeInfo(cast, cancellationToken).Type),
                ReturnStatementSyntax when model.GetEnclosingSymbol(listed.SpanStart, cancellationToken) is not IMethodSymbol { MethodKind: not MethodKind.AnonymousFunction } => false,
                EqualsValueClauseSyntax or AssignmentExpressionSyntax or ArrowExpressionClauseSyntax or ReturnStatementSyntax => AsksForNoAdd(model.GetTypeInfo(listed, cancellationToken).ConvertedType),
                _ => false,
            };
        }

        static ExpressionSyntax OutOfParentheses(ExpressionSyntax value)
        {
            while (value.Parent is ParenthesizedExpressionSyntax around)
            {
                Work.Step();
                value = around;
            }

            return value;
        }

        bool IsPlainOrList(ExpressionSyntax value)
        {
            while (value is ParenthesizedExpressionSyntax around)
            {
                Work.Step();
                value = around.Expression;
            }

            return value is CollectionExpressionSyntax || IsPlain(value);
        }

        // Whether a member is asked of a plain value, or of a namespace or a type that is none of them: an extension's static member is inferred of the type.
        bool IsCalledOnPlain(MemberAccessExpressionSyntax access) => IsPlain(access.Expression) || model.GetSymbolInfo(access.Expression, cancellationToken).Symbol switch
        {
            INamespaceSymbol => true,
            ITypeSymbol type => IsApart(type),
            _ => false,
        };

        // A value of a type the compiler gives it by itself, whatever it is given to, that is of none of the types: by how it is written, so no function, no method, no list, no choice of two and no new() is one, and a tuple by its parts.
        bool IsPlain(ExpressionSyntax value)
        {
            var open = new Stack<ExpressionSyntax>([value]);

            while (open.TryPop(out var at))
            {
                Work.Step();

                if (at is TupleExpressionSyntax parts)
                {
                    foreach (var part in parts.Arguments)
                    {
                        open.Push(part.Expression);
                    }
                }
                else if (at is not (LiteralExpressionSyntax or IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax or ConditionalAccessExpressionSyntax
                        or ObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax or CastExpressionSyntax or AwaitExpressionSyntax or BinaryExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax
                        or WithExpressionSyntax or InterpolatedStringExpressionSyntax or IsPatternExpressionSyntax or TypeOfExpressionSyntax or ThisExpressionSyntax or ParenthesizedExpressionSyntax)
                    || model.GetTypeInfo(at, cancellationToken).Type is not { } type || !IsApart(type))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Whether a collection expression made into <paramref name="type"/> asks for no <c>Add</c> another could be: an array, an interface, a span and what a method its attribute names makes ask for none, and a type that has one alone of its own,
    /// for what it is counted out by, takes that - each element has to be made such a one, and a member goes before an extension's.
    /// </summary>
    private static bool AsksForNoAdd(ITypeSymbol? type) => type switch
    {
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var valued] } => AsksForNoAdd(valued),
        IArrayTypeSymbol or INamedTypeSymbol { TypeKind: TypeKind.Interface } => true,
        INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } made => made.OriginalDefinition.GetAttributes().Any(marked => marked.AttributeClass is { Name: "CollectionBuilderAttribute" })
            || (made is { ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }, ContainingType: null, Name: "Span" or "ReadOnlySpan", Arity: 1 } && CSharpBinder.Outside(made))
            || (OwnAdd(made) is { Arity: 0, Parameters: [{ RefKind: RefKind.None } taken] } && CountedBy(made) is { } counted && SymbolEqualityComparer.Default.Equals(taken.Type, counted)),
        _ => false,
    };

    /// <summary>The one <c>Add</c> <paramref name="type"/>, and what it is built on, declares, where any code may call it; null where there is none, or are two.</summary>
    private static IMethodSymbol? OwnAdd(ITypeSymbol type)
    {
        IMethodSymbol? own = null;

        for (var at = type; at is not null; at = at.BaseType)
        {
            Work.Step();

            foreach (var each in at.GetMembers(Adding).Where(each => each is not IMethodSymbol { ExplicitInterfaceImplementations.Length: > 0 }))
            {
                if (own is not null || each is not IMethodSymbol { DeclaredAccessibility: Accessibility.Public, IsStatic: false } method)
                {
                    return null;
                }

                own = method;
            }
        }

        return own;
    }

    /// <summary>What <paramref name="type"/> is counted out by, as its own method says it.</summary>
    private static ITypeSymbol? CountedBy(INamedTypeSymbol type)
        => type.GetMembers(WellKnownMemberNames.GetEnumeratorMethodName).OfType<IMethodSymbol>().Where(one => one is { DeclaredAccessibility: Accessibility.Public, IsStatic: false, Parameters: [] })
            .SelectMany(one => one.ReturnType.GetMembers(WellKnownMemberNames.CurrentPropertyName)).OfType<IPropertySymbol>().FirstOrDefault()?.Type;

    /// <summary>Whether <paramref name="type"/> is known, and neither one of the types nor made of one.</summary>
    private bool IsApart(ITypeSymbol type)
    {
        var open = new Stack<ITypeSymbol>([type]);
        var met = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);

        while (open.TryPop(out var at))
        {
            Work.Step();

            if (!met.Add(at))
            {
                continue;
            }

            switch (at)
            {
                // A type parameter of the code's own answers by its own constraints, but is made of what it is held to.
                case ITypeParameterSymbol parameter:
                    foreach (var held in parameter.ConstraintTypes)
                    {
                        open.Push(held);
                    }

                    break;

                case IArrayTypeSymbol array:
                    open.Push(array.ElementType);
                    break;

                case IPointerTypeSymbol pointer:
                    open.Push(pointer.PointedAtType);
                    break;

                case INamedTypeSymbol { TypeKind: not (TypeKind.Error or TypeKind.Extension) } named:
                    if (types.Contains(named.Name))
                    {
                        return false;
                    }

                    foreach (var one in named.TypeArguments)
                    {
                        open.Push(one);
                    }

                    if (named.ContainingType is { } within)
                    {
                        open.Push(within);
                    }

                    // Made by the compiler of what the code gives it: the types of its parts are said by nothing else.
                    foreach (var member in named.IsAnonymousType ? named.GetMembers().OfType<IPropertySymbol>() : [])
                    {
                        open.Push(member.Type);
                    }

                    break;

                default:
                    return false;
            }
        }

        return true;
    }
}
