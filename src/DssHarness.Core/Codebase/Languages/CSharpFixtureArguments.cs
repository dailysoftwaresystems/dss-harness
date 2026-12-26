using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What an attribute built on one of NUnit's fixture attributes (<see cref="CSharpLibraries.FixtureAttributes"/>) gives that
/// attribute's own constructor, and its <c>TypeArgs</c>, as the compiler binds each constructor of the chain from the one an
/// attribute is made by up to it: each <c>base(...)</c>, <c>this(...)</c> and primary constructor's base call, the
/// <c>base()</c> its compiler binds where none is written - for a constructor the compiler makes, the base's constructor
/// that takes no argument it binds - and each write of the framework's own <c>TypeArgs</c> in a constructor's body; and each
/// write of it in the setter of a property of the repository's attribute a named argument of the usage sets. Of each
/// constructor and setter, kept once a bind, which of its parameters' values reach those, and whether another value does:
/// so a chain costs its length once, however many classes bear attributes of it. Where the compiler gives no code of a
/// constructor of the chain or of such a setter - one of code outside the repository other than the framework's own - or
/// the chain comes back to itself, nothing says a value reaches it, and none is said to; so too of code the chain does not
/// read that one hands the attribute itself to: a method, a member a type built on it may override.
/// </summary>
/// <param name="models">The semantic model of a tree of the bind, by the tree; null of a tree none of its compilations holds.</param>
/// <param name="bases">What the chains of bases of the bind's types answer: which type declares the property a named argument sets.</param>
public sealed class CSharpFixtureArguments(Func<SyntaxTree, SemanticModel?> models, CSharpBases bases)
{
    /// <summary>The name of NUnit's fixture attribute's property that says the types a generic class's type parameters are filled with.</summary>
    internal const string TypeArgs = "TypeArgs";

    /// <summary>What reaches the framework's attribute of a constructor's: a value none of its parameters gives, and each parameter whose value does.</summary>
    private readonly record struct Handed(bool Own, IReadOnlySet<int> Passed);

    /// <summary>One value a constructor hands up its chain: the parameter of the next constructor it is given to - none for a write of <c>TypeArgs</c> - and what it is (<see cref="Classify"/>).</summary>
    private readonly record struct Hand(int Target, bool Some, int Parameter);

    /// <summary>Held while an answer is told or kept: the files of a bind that ask are read and bound side by side, and each answer is told once.</summary>
    private readonly Lock _telling = new();

    /// <summary>Of each constructor and setter read, by its definition: what reaches the framework's attribute of it.</summary>
    private readonly Dictionary<IMethodSymbol, Handed> _kept = new(SymbolEqualityComparer.Default);

    /// <summary>
    /// Whether <paramref name="data"/>, an attribute built on a fixture attribute of NUnit's, gives that attribute arguments
    /// or <c>TypeArgs</c> through the constructor it is made by, or through the setter of a property of the repository's a
    /// named argument of it sets: a value its chain or the setter hands up, or one of the usage's own values that reaches it
    /// (<see cref="Gives(TypedConstant)"/>). None by a constructor the compiler does not bind.
    /// </summary>
    /// <param name="data">The attribute as the compiler binds it.</param>
    internal bool Gives(AttributeData data)
    {
        lock (_telling)
        {
            return Told(data);
        }
    }

    private bool Told(AttributeData data)
    {
        if (data.AttributeConstructor is { } made && Of(made) is var handed
            && (handed.Own || handed.Passed.Any(at => at < data.ConstructorArguments.Length && Gives(data.ConstructorArguments[at]))))
        {
            return true;
        }

        foreach (var (name, value) in data.NamedArguments)
        {
            Work.Step();

            if (Set(data.AttributeClass, name) is { } set && (set.Own || (set.Passed.Count > 0 && Gives(value))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="value"/>, an argument of an attribute's usage, is a value: anything but an array of no items.</summary>
    /// <param name="value">The argument as the compiler binds it.</param>
    internal static bool Gives(TypedConstant value) => value.Kind != TypedConstantKind.Array || value.IsNull || !value.Values.IsEmpty;

    /// <summary>
    /// What reaches the framework's attribute of <paramref name="constructor"/>: walked up its chain to a constructor kept or
    /// the framework's own, each of which hands on its every parameter, then each constructor of it kept from the one above.
    /// </summary>
    private Handed Of(IMethodSymbol constructor)
    {
        var chain = new List<(IMethodSymbol At, List<Hand> Hands)>();
        var on = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        Handed reached;

        for (var at = constructor.OriginalDefinition; ; )
        {
            Work.Step();

            if (_kept.TryGetValue(at, out reached))
            {
                break;
            }

            if (CSharpLibraries.IdOf(at.ContainingType?.OriginalDefinition) is { } id && CSharpLibraries.FixtureAttributes.Contains(id))
            {
                reached = _kept[at] = new Handed(false, at.Parameters.Select(parameter => parameter.Ordinal).ToHashSet());
                break;
            }

            if (!on.Add(at) || Read(at) is not ({ } next, var hands))
            {
                reached = new Handed(false, new HashSet<int>());
                break;
            }

            chain.Add((at, hands));
            at = next.OriginalDefinition;
        }

        for (var index = chain.Count - 1; index >= 0; index--)
        {
            var (at, hands) = chain[index];
            reached = _kept[at] = Fold(hands, reached);
        }

        return reached;
    }

    /// <summary>
    /// What reaches the framework's attribute of a constructor of a chain or a setter, which hands <paramref name="hands"/> on to
    /// <paramref name="next"/> - what reaches it of the constructor the one chains to, or of the framework's own property the
    /// other writes: what reaches it of the next's own, and of each hand that reaches - one written in its own body (no
    /// target), or given to a parameter the next hands on - its value, and the parameter whose value it hands. The one fold
    /// of hands.
    /// </summary>
    private static Handed Fold(IReadOnlyList<Hand> hands, Handed next)
    {
        var own = next.Own;
        var passed = new HashSet<int>();

        foreach (var hand in hands)
        {
            Work.Step();

            if (hand.Target < 0 || next.Passed.Contains(hand.Target))
            {
                own |= hand.Some;

                if (hand.Parameter >= 0)
                {
                    passed.Add(hand.Parameter);
                }
            }
        }

        return new Handed(own, passed);
    }

    /// <summary>The framework's own property a setter writes: it takes what it is given, and gives nothing of its own (<see cref="Fold"/>).</summary>
    private static readonly Handed Written = new(false, new HashSet<int>());

    /// <summary>
    /// The constructor <paramref name="constructor"/> chains to and what it hands it - each argument, and each write of the
    /// framework's <c>TypeArgs</c> in its body - as the compiler binds its code; null where the compiler gives none of it.
    /// </summary>
    private (IMethodSymbol Next, List<Hand> Hands)? Read(IMethodSymbol constructor)
    {
        if (constructor.IsImplicitlyDeclared)
        {
            return Unwritten(constructor.ContainingType);
        }

        foreach (var reference in constructor.DeclaringSyntaxReferences)
        {
            Work.Step();

            if (reference.GetSyntax() is not (ConstructorDeclarationSyntax or TypeDeclarationSyntax { ParameterList: not null }) || models(reference.SyntaxTree) is not { } model
                || model.GetOperation(reference.GetSyntax()) is not IConstructorBodyOperation body)
            {
                continue;
            }

            var call = body.Initializer switch
            {
                IExpressionStatementOperation { Operation: IInvocationOperation chained } => chained,
                IInvocationOperation chained => chained,
                _ => null,
            };

            if ((call is null ? Unwritten(constructor.ContainingType) : (call.TargetMethod, new List<Hand>())) is not ({ } next, var hands))
            {
                return null;
            }

            foreach (var argument in call?.Arguments ?? [])
            {
                Work.Step();
                var (some, parameter) = Classify(argument.Value, constructor);
                hands.Add(new Hand(argument.Parameter?.Ordinal ?? -1, some, parameter));
            }

            if (body.Syntax is ConstructorDeclarationSyntax declared && ((SyntaxNode?)declared.Body ?? declared.ExpressionBody) is { } code)
            {
                Hands(constructor, model, code, hands);
            }

            return (next, hands);
        }

        return null;
    }

    /// <summary>
    /// What reaches the framework's attribute of the setter of the property named <paramref name="name"/> of the attribute
    /// class <paramref name="type"/>, as a named argument of a usage sets it, read once a bind: none of a field, of one of the
    /// framework's own properties - the one owner of its <c>TypeArgs</c> is <see cref="CSharpDataSource.FrameworkNamed"/>,
    /// and its others write none - and of a setter the compiler makes (an automatic property's); of a setter of the
    /// repository's, each write of the framework's <c>TypeArgs</c> in its body, the value it is given by its parameter; none
    /// known of one of code outside the repository.
    /// </summary>
    private Handed? Set(INamedTypeSymbol? type, string name)
    {
        if (bases.Declaring(type, name) is not { } owner || CSharpLibraries.DeclaresTestProperties(owner)
            || owner.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault()?.SetMethod?.OriginalDefinition is not { } set)
        {
            return null;
        }

        if (_kept.TryGetValue(set, out var kept))
        {
            return kept;
        }

        var hands = new List<Hand>();

        foreach (var reference in set.DeclaringSyntaxReferences)
        {
            Work.Step();

            if (reference.GetSyntax() is AccessorDeclarationSyntax accessor && ((SyntaxNode?)accessor.Body ?? accessor.ExpressionBody) is { } code && models(reference.SyntaxTree) is { } model)
            {
                Hands(set, model, code, hands);
            }
        }

        return _kept[set] = Fold(hands, Written);
    }

    /// <summary>
    /// What the body <paramref name="code"/> of <paramref name="method"/> - a constructor of a chain, a setter - hands the
    /// framework's attribute, added to <paramref name="hands"/>: each write of the framework's own <c>TypeArgs</c> in it, by
    /// what its value is (<see cref="Classify"/>).
    /// </summary>
    private static void Hands(IMethodSymbol method, SemanticModel model, SyntaxNode code, List<Hand> hands)
    {
        foreach (var (target, value) in CSharpWrites.In(model, code))
        {
            if (target is IPropertyReferenceOperation { Property: { Name: TypeArgs } property } && CSharpLibraries.DeclaresTestProperties(property.ContainingType))
            {
                var (some, parameter) = Classify(value.Plain, method);
                hands.Add(new Hand(-1, some, parameter));
            }
        }
    }

    /// <summary>
    /// The base's constructor a constructor of <paramref name="type"/> that names none chains to, as overload resolution binds a
    /// <c>base()</c>: the one that takes no parameter, else the one whose every parameter is optional or a params array, given
    /// its defaults - each optional parameter a value, a params array no item; null where there is no one such.
    /// </summary>
    private static (IMethodSymbol Next, List<Hand> Hands)? Unwritten(INamedTypeSymbol type)
    {
        var constructors = type.BaseType?.InstanceConstructors ?? [];
        var next = constructors.FirstOrDefault(constructor => constructor.Parameters.IsEmpty)
            ?? (constructors.Where(constructor => constructor.Parameters.All(parameter => parameter.IsOptional || parameter.IsParams)).ToList() is [var only] ? only : null);

        if (next is null)
        {
            return null;
        }

        return (next, [.. next.Parameters.Select(parameter => new Hand(parameter.Ordinal, !parameter.IsParams, -1))]);
    }

    /// <summary>
    /// What <paramref name="value"/>, handed up a chain in <paramref name="method"/> - a constructor, a setter - is: the value
    /// of one of its parameters (the parameter's place); an array or a collection of no items (none); else a value - what no
    /// code says among them.
    /// </summary>
    private static (bool Some, int Parameter) Classify(IOperation? value, IMethodSymbol method)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        return value switch
        {
            IParameterReferenceOperation { Parameter: var parameter } when SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol.OriginalDefinition, method.OriginalDefinition) => (false, parameter.Ordinal),
            IArrayCreationOperation { Initializer: { } items } => (!items.ElementValues.IsEmpty, -1),
            IArrayCreationOperation { DimensionSizes: [{ ConstantValue: { HasValue: true, Value: 0 } }] } => (false, -1),
            not null when CSharpLater.IsCollection(value) => (value.Syntax is CollectionExpressionSyntax written ? written.Elements.Count > 0 : CSharpLater.ElementsOf(value).Any(), -1),
            _ => (true, -1),
        };
    }
}
