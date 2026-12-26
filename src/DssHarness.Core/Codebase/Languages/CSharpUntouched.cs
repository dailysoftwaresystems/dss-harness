using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Whether a file that writes the name of a member that moved is bound as it was: only where the compiler says of each place it writes one of the names that what it is looked up on is no type the member is had by, and that
/// what the code there is given to is bound to one thing. Whatever is not so proven - a name bound to nothing or to one of several, a value of <c>dynamic</c>, a place of a kind not known here - leaves the file to be bound again:
/// so a case nobody thought of costs a binding, and never leaves a link the compiler no longer makes.
/// </summary>
/// <remarks>
/// What the names are bound to now is asked, of the compilation the change is in, and not what they were bound to: one bound before to what moved is told by its last binding (<see cref="CSharpReach"/>), and so is one left in error.
/// </remarks>
/// <param name="names">The names.</param>
/// <param name="worded">Those, and each a text alone may name: a text an attribute is given by the name of a constant is no proof where it holds one.</param>
/// <param name="below">The whole name of each type one of the members is looked up on: the type it is declared in, and each built on that.</param>
/// <param name="kin">The whole name of each type of the sources one of those is built on, with them.</param>
/// <param name="outside">The documentation id, without what begins it, of each type outside the sources one of those is built on.</param>
internal sealed class CSharpUntouched(IReadOnlySet<string> names, IReadOnlySet<string> worded, IReadOnlySet<string> below, IReadOnlySet<string> kin, IReadOnlySet<string> outside)
{
    private readonly bool _apart = names.Contains(WellKnownMemberNames.DeconstructMethodName);
    private readonly bool _prints = names.Contains(WellKnownMemberNames.ObjectToString);
    private readonly bool _queries = names.Any(CSharpSurface.IsQueried);

    /// <summary>Whether <paramref name="tree"/>, of <paramref name="compilation"/>, is so proven.</summary>
    /// <param name="compilation">The build.</param>
    /// <param name="tree">A source of it.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public bool Is(CSharpCompilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
    {
        var model = compilation.GetSemanticModel(tree);
        var given = new Dictionary<(SyntaxNode At, bool Function), bool>();

        foreach (var node in tree.GetRoot(cancellationToken).DescendantNodes(descendIntoTrivia: true))
        {
            Work.Step();

            var proven = node switch
            {
                SimpleNameSyntax name when names.Contains(name.Identifier.ValueText) => Named(name),
                QueryExpressionSyntax when _queries => false,
                AttributeArgumentSyntax { Expression: not LiteralExpressionSyntax } argument => Texted(argument.Expression),
                AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax } } taken when _apart => TakenApart(model.GetDeconstructionInfo(taken), taken.Left, model.GetTypeInfo(taken.Right, cancellationToken).Type, taken.Right as TupleExpressionSyntax, taken.Right),
                ForEachVariableStatementSyntax each when _apart => TakenApart(model.GetDeconstructionInfo(each), each.Variable, model.GetForEachStatementInfo(each).ElementType, null, each.Expression),
                InvocationExpressionSyntax { ArgumentList.Arguments: var arguments } call when _prints && NameOf(call) is { } called && CSharpBases.IsPrinting(called) => arguments.All(argument => Listed(argument.Expression)),
                InterpolationSyntax written when _prints => Printed(written.Expression),
                BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } put when _prints => !IsText(put) || (Printed(put.Left) && Printed(put.Right)),
                AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.AddAssignmentExpression } put when _prints => !IsText(put) || Printed(put.Right),
                RecursivePatternSyntax { PositionalPatternClause: not null } when _apart => Matched(node),
                VarPatternSyntax { Designation: ParenthesizedVariableDesignationSyntax parts } when _apart => Varied(parts),
                _ => true,
            };

            if (!proven)
            {
                return false;
            }
        }

        return true;

        bool IsText(ExpressionSyntax put) => model.GetTypeInfo(put, cancellationToken).Type is not { SpecialType: not SpecialType.System_String, TypeKind: not (TypeKind.Error or TypeKind.Dynamic) };

        // Whether a value put in a text is of no type one of the members is looked up on; one of no type is a null, or a text itself.
        bool Printed(ExpressionSyntax value)
            => (model.GetTypeInfo(value, cancellationToken).Type is { } type ? IsApart(type) : value.IsKind(SyntaxKind.NullLiteralExpression)) && Settled(value);

        // Whether what a call may print is of none, nor made of one: a sequence's elements are printed each.
        bool Listed(ExpressionSyntax value)
        {
            if (value is CollectionExpressionSyntax listed)
            {
                return listed.Elements.All(element => Printed((element as ExpressionElementSyntax)?.Expression ?? ((SpreadElementSyntax)element).Expression)) && listed.Elements.All(element => element is ExpressionElementSyntax);
            }

            var open = new Stack<ITypeSymbol>(model.GetTypeInfo(value, cancellationToken).Type is { } type ? [type] : []);

            var met = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);

            while (open.TryPop(out var at))
            {
                Work.Step();

                // A sequence may be one of itself.
                if (!met.Add(at))
                {
                    continue;
                }

                if (!IsApart(at))
                {
                    return false;
                }

                foreach (var one in at is IArrayTypeSymbol array ? [array.ElementType] : (at as INamedTypeSymbol)?.TypeArguments ?? [])
                {
                    open.Push(one);
                }

                // A sequence of the repository's own says what it is one of by what it is built on.
                if (!CSharpBinder.Outside(at) && CSharpBases.ElementOf(at) is { } element)
                {
                    open.Push(element);
                }
            }

            return Printed(value);
        }

        static string? NameOf(InvocationExpressionSyntax call) => call.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax bound => bound.Name.Identifier.ValueText,
            SimpleNameSyntax name => name.Identifier.ValueText,
            _ => null,
        };

        // Whether no text the argument is, or is made of, names one of them.
        bool Texted(ExpressionSyntax argument)
            => !argument.DescendantNodesAndSelf().OfType<ExpressionSyntax>().Any(one => one is not (LiteralExpressionSyntax or TypeSyntax { Parent: MemberAccessExpressionSyntax })
                && model.GetConstantValue(one, cancellationToken) is { HasValue: true, Value: string text } && CSharpSurface.Words(text).Any(worded.Contains));

        bool Named(SimpleNameSyntax name)
        {
            var info = model.GetSymbolInfo(name, cancellationToken);

            if (info.Symbol is not { } symbol)
            {
                // The members of a name written for its words alone are each looked at.
                return info.CandidateReason == CandidateReason.MemberGroup && info.CandidateSymbols.All(one => IsApart(one)) && Settled(name);
            }

            // What the code has of its own hides whatever a type has.
            if (symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol or ILabelSymbol or ITypeParameterSymbol)
            {
                return true;
            }

            if (symbol is INamespaceSymbol)
            {
                return Settled(name);
            }

            var on = name.Parent switch
            {
                MemberAccessExpressionSyntax access when access.Name == name => access.Expression,
                MemberBindingExpressionSyntax bound when bound.Name == name => name.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault(whole => whole.WhenNotNull.Span.Contains(name.Span))?.Expression,
                _ => null,
            };

            // On a value, or on a type: whatever it has by the name is a member of that, of what that is built on, or an extension's given to it.
            if (on is not null)
            {
                return (model.GetTypeInfo(on, cancellationToken).Type ?? model.GetSymbolInfo(on, cancellationToken).Symbol as ITypeSymbol) is { } type ? IsApart(type) && Settled(name) : model.GetSymbolInfo(on, cancellationToken).Symbol is INamespaceSymbol && Settled(name);
            }

            return IsApart(symbol) && Settled(name);
        }

        // Whether each value a pattern takes apart by "var (one, two)", and by such a one within, is so proven: the compiler says it of each such pair of parentheses.
        bool Varied(ParenthesizedVariableDesignationSyntax parts) => parts.DescendantNodesAndSelf().OfType<ParenthesizedVariableDesignationSyntax>().All(Matched);

        // Whether what is matched part by part is a tuple, whose parts are matched as they stand - each that is matched part by part itself is a place of its own -, or is of no type one of the members is looked up on and taken
        // apart by a method that is none of them. One taken apart as whatever may be one, or by nothing the compiler says, is no proof.
        bool Matched(SyntaxNode place)
        {
            Work.Step();

            return model.GetOperation(place, cancellationToken) is IRecursivePatternOperation matched
                && (matched.DeconstructSymbol is IMethodSymbol method ? IsApart(matched.MatchedType) && Calls(method) : matched is { DeconstructSymbol: null, MatchedType: INamedTypeSymbol { IsTupleType: true } })
                && Settled(place);
        }

        // Whether a method that takes a value apart is none of them, nor gives one a part they are looked up on.
        bool Calls(IMethodSymbol method) => IsApart(method) && method.Parameters.All(part => IsApart(part.Type)) && (method.TypeArguments.Length == 0 || method.TypeArguments.All(IsApart));

        // Whether each value taken apart, the whole and each of its parts, is of no type one of the members is looked up on, nor any it is taken apart into: a tuple gives each part as it stands - one written there by what
        // is written, of no type where that is a null or a [] -, and any other value by the method that takes it apart. One taken apart by nothing the compiler says is no proof.
        bool TakenApart(DeconstructionInfo info, SyntaxNode into, ITypeSymbol? type, TupleExpressionSyntax? written, SyntaxNode place)
        {
            var open = new Stack<(DeconstructionInfo Info, SyntaxNode Into, ITypeSymbol? Type, TupleExpressionSyntax? Written)>([(info, into, type, written)]);

            while (open.TryPop(out var at))
            {
                Work.Step();

                // A part that takes its value whole takes nothing apart.
                if (CSharpBinder.PartsOf(at.Into) is not { } parts)
                {
                    continue;
                }

                IReadOnlyList<(ITypeSymbol? Type, TupleExpressionSyntax? Written)> given;

                if (at.Info.Method is { } method)
                {
                    if (at.Type is not { } taken || !IsApart(taken) || !Calls(method))
                    {
                        return false;
                    }

                    given = [.. method.Parameters.Select(part => ((ITypeSymbol?)part.Type, (TupleExpressionSyntax?)null))];
                }
                else if (at.Written is { } tuple)
                {
                    given = [.. tuple.Arguments.Select(part => (model.GetTypeInfo(part.Expression, cancellationToken).Type, part.Expression as TupleExpressionSyntax))];
                }
                else if (at.Type is INamedTypeSymbol { IsTupleType: true } held)
                {
                    given = [.. held.TupleElements.Select(part => ((ITypeSymbol?)part.Type, (TupleExpressionSyntax?)null))];
                }
                else
                {
                    return false;
                }

                var nested = at.Info.Nested.IsDefault ? [] : at.Info.Nested;

                if (nested.Length != parts.Count || given.Count != parts.Count)
                {
                    return false;
                }

                for (var part = 0; part < parts.Count; part++)
                {
                    open.Push((nested[part], parts[part], given[part].Type, given[part].Written));
                }
            }

            return Settled(place);
        }

        // Whether each call the place's code is given to, as a function or a part of one, is bound to one thing, and gives it one type whichever overload it is (CSharpGivenFunctions): the compiler reads such code once for each type it may be given, and a place it reads for one it did not take is said by no binding, nor is one it took before and does not now.
        bool Settled(SyntaxNode place)
        {
            var climbed = new List<(SyntaxNode At, bool Function)>();
            var (at, function, settled) = (place, false, true);

            // Up to the member, or to where another place climbed from already.
            while (at is not null and not MemberDeclarationSyntax)
            {
                Work.Step();

                if (given.TryGetValue((at, function), out var known))
                {
                    settled = known;
                    break;
                }

                climbed.Add((at, function));
                function |= at is AnonymousFunctionExpressionSyntax or QueryExpressionSyntax;
                at = at.Parent;
            }

            for (var back = climbed.Count - 1; back >= 0; back--)
            {
                var (step, within) = climbed[back];

                if (settled && step is QueryExpressionSyntax)
                {
                    settled = false;
                }
                else if (settled && within && step is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax or ElementAccessExpressionSyntax)
                {
                    settled = model.GetSymbolInfo(step, cancellationToken).Symbol is not null;
                }
                else if (settled && within && step is ArgumentSyntax argument)
                {
                    settled = CSharpGivenFunctions.IsReadOnce(model, argument, cancellationToken);
                }

                given[climbed[back]] = settled;
            }

            return settled;
        }
    }

    /// <summary>Whether <paramref name="symbol"/>, found by a name with nothing said it is looked up on, is a member of a type that is neither one of those nor what one is built on, and no extension.</summary>
    private bool IsApart(ISymbol symbol)
        => symbol is not (IMethodSymbol { IsExtensionMethod: true } or IMethodSymbol { ReducedFrom: not null }) && (symbol is INamedTypeSymbol { ContainingType: null }
            || (symbol.ContainingType is { } holder && !CSharpLater.IsExtension(holder) && IsApart(holder) && !kin.Contains(CSharpSurface.WholeOf(holder))
                && !(CSharpBinder.Outside(holder.OriginalDefinition) && outside.Contains(holder.OriginalDefinition.GetDocumentationCommentId()?[2..] ?? string.Empty))));

    /// <summary>Whether <paramref name="type"/> is known, and no type one of the members is looked up on.</summary>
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
                case ITypeParameterSymbol parameter:
                    foreach (var held in parameter.ConstraintTypes)
                    {
                        open.Push(held);
                    }

                    break;

                case IArrayTypeSymbol or IPointerTypeSymbol or IFunctionPointerTypeSymbol:
                    break;

                // One is looked up on as what it is made of, and compared and printed by it.
                case var made when CSharpBases.PartsOf(made) is { } parts:
                    foreach (var part in parts)
                    {
                        open.Push(part);
                    }

                    break;

                case INamedTypeSymbol { TypeKind: not TypeKind.Error } named when !CSharpLater.IsExtension(named):
                    if (below.Contains(CSharpSurface.WholeOf(named)))
                    {
                        return false;
                    }

                    break;

                default:
                    return false;
            }
        }

        return true;
    }
}
