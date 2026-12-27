using System.Collections.Frozen;
using Microsoft.CodeAnalysis;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the chain of bases of each type a binder reads answers - the first of them a table of the frameworks' types keys,
/// every one of them a set of ids names, the nearest to declare a property or field of a name, and the members of a name
/// each declares - each type's answer found from its base's by the one fold of a chain (<see cref="BaseChains.Folded"/>)
/// and kept for every file the binder reads: so a chain costs its length once a table, a set or a name, however many
/// attributes, named arguments, expressions and types built on it ask of it, never its length again for each. An answer of
/// many is a link of a type's own beside its base's (<see cref="Linked{T}"/>), shared by every type built on it, never
/// copied. With them, what members answer an interface, told by one walk of the types built on one another (<see cref="AnswersAnInterface"/>),
/// and what members override one of code outside the repository, each told from what it overrides (<see cref="OverridesOutside"/>).
/// </summary>
/// <param name="assemblies">The assemblies the bind compiles, each build's.</param>
public sealed class CSharpBases(IReadOnlyList<IAssemblySymbol> assemblies)
{
    /// <summary>Held while an answer is told or kept: the files of a bind that ask are read and bound side by side, and each answer is told once.</summary>
    private readonly Lock _telling = new();

    /// <summary>
    /// Of each table asked, by the table itself: the first of each type's chain whose documentation id it keys, with that id,
    /// by the type's definition; none where none is.
    /// </summary>
    private readonly Dictionary<object, Dictionary<INamedTypeSymbol, (ITypeSymbol At, string Id)?>> _keyed = new(ReferenceEqualityComparer.Instance);

    /// <summary>Of each name asked: the nearest of each type's chain that declares a property or field of it, by the type's definition; none where none does.</summary>
    private readonly Dictionary<string, Dictionary<INamedTypeSymbol, INamedTypeSymbol?>> _declaring = new(StringComparer.Ordinal);

    /// <summary>Of each name asked: the fields, properties and methods of it each type of each type's chain declares, by the type as it is constructed.</summary>
    private readonly Dictionary<string, Dictionary<INamedTypeSymbol, Linked<ISymbol>?>> _named = new(StringComparer.Ordinal);

    /// <summary>Of each name asked: the nearest of each type's chain that overrides the member of <see cref="object"/> of it (<see cref="OverrideOf"/>), by the type's definition; none where none does.</summary>
    private readonly Dictionary<string, Dictionary<INamedTypeSymbol, IMethodSymbol?>> _overriding = new(StringComparer.Ordinal);

    /// <summary>What compares two values of each type asked (<see cref="EqualsOf"/>).</summary>
    private readonly Dictionary<INamedTypeSymbol, ISymbol?> _comparing = new(SymbolEqualityComparer.Default);

    /// <summary>The members that answer a member of an interface for a type of their own assembly (<see cref="AnswersAnInterface"/>), told a tree of types at a time.</summary>
    private readonly CSharpAnswers _answers = new(assemblies);

    /// <summary>Of each member asked and each it overrides, at any remove, by its definition: whether code outside the repository first declared it (<see cref="OverridesOutside"/>).</summary>
    private readonly Dictionary<ISymbol, bool> _outside = new(SymbolEqualityComparer.Default);

    /// <summary>
    /// Whether what <paramref name="member"/> overrides was first declared by code outside the repository, which calls every
    /// override of it: the member's answer that of the one it overrides, each found once a bind and kept - so a chain of
    /// overrides costs its length, however many of its members, files and projects ask, never its length again for each.
    /// </summary>
    /// <param name="member">A member's symbol, of the repository's.</param>
    internal bool OverridesOutside(ISymbol member)
    {
        lock (_telling)
        {
            return ToldOutside(member);
        }
    }

    private bool ToldOutside(ISymbol member)
    {
        var overriding = new List<ISymbol>();
        var at = member.OriginalDefinition;
        bool outside;

        while (true)
        {
            Work.Step();

            if (_outside.TryGetValue(at, out outside))
            {
                break;
            }

            overriding.Add(at);

            if (CSharpBinder.OverriddenOf(at) is not { } next)
            {
                outside = CSharpBinder.Outside(at);
                break;
            }

            at = next.OriginalDefinition;
        }

        foreach (var one in overriding)
        {
            _outside[one] = outside;
        }

        return outside;
    }

    /// <summary>
    /// Whether <paramref name="member"/> answers a member of an interface - of one of code outside the repository alone, where
    /// <paramref name="outside"/> (<see cref="CSharpBinder.RunsByContract"/>) - for a type of its own assembly
    /// (<see cref="CSharpAnswers"/>): told by one walk of the types its own type is built on and of each built on the first of
    /// them, once a bind for each, whichever member, file and assembly is asked first - so a type of many parts, each in a file
    /// of its own, is told once, never once a file; a member a type of another file maps is told as one whichever file is read
    /// first; and a chain of bases many assemblies build on is walked once, never once for each of them, nor once for each
    /// compilation that reads it.
    /// </summary>
    /// <param name="member">A member's symbol.</param>
    /// <param name="outside">Whether only interfaces of code outside the repository are read.</param>
    internal bool AnswersAnInterface(ISymbol member, bool outside)
    {
        lock (_telling)
        {
            return _answers.Answers(member, outside);
        }
    }

    /// <summary>What one type of a chain gives of many - its own, then the link of the types it is built on - none where it gives none.</summary>
    /// <param name="Own">What the type itself gives, never none.</param>
    /// <param name="Based">The link of the types it is built on; none where they give nothing.</param>
    private sealed record Linked<T>(IReadOnlyList<T> Own, Linked<T>? Based)
    {
        /// <summary>Each of <paramref name="link"/>'s, the nearest type's first.</summary>
        public static IEnumerable<T> Each(Linked<T>? link)
        {
            for (var at = link; at is not null; at = at.Based)
            {
                foreach (var one in at.Own)
                {
                    Work.Step();
                    yield return one;
                }
            }
        }
    }

    /// <summary>
    /// The fields, properties and methods named <paramref name="name"/> of <paramref name="type"/> and of each type it is
    /// built on, as each is constructed, its own first.
    /// </summary>
    /// <param name="type">A bound type; none of none.</param>
    /// <param name="name">The members' name.</param>
    internal IReadOnlyList<ISymbol> MembersNamed(INamedTypeSymbol? type, string name)
    {
        lock (_telling)
        {
            if (!_named.TryGetValue(name, out var kept))
            {
                _named[name] = kept = new(SymbolEqualityComparer.Default);
            }

            return [.. Linked<ISymbol>.Each(BaseChains.Folded(
                type,
                kept,
                null,
                (one, based) => Work.Each(one.GetMembers(name)).Where(member => member is IFieldSymbol or IPropertySymbol or IMethodSymbol).ToList() is { Count: > 0 } own ? new Linked<ISymbol>(own, based) : based))];
        }
    }

    /// <summary>
    /// The first of <paramref name="type"/> and the types it is built on, its own first, whose documentation id
    /// (<see cref="CSharpLibraries.IdOf"/>) <paramref name="table"/> keys, with that id and what the table says of it; none
    /// where none is: the one walk of a type up its bases to what a table keys.
    /// </summary>
    /// <param name="type">A bound type; none of none.</param>
    /// <param name="table">The table, by the documentation ids it keys.</param>
    internal (ITypeSymbol At, string Id, T Said)? FirstUp<T>(ITypeSymbol? type, IReadOnlyDictionary<string, T> table)
        => First(type, table, table.ContainsKey) is (var at, var id) ? (at, id, table[id]) : null;

    /// <summary>
    /// The nearest of <paramref name="type"/> and the types it is built on, its own first, that declares a property or field
    /// named <paramref name="name"/> - the one a compiler binds an attribute's named argument of that name to - as its
    /// definition; none where none does.
    /// </summary>
    /// <param name="type">An attribute's class, as its compiler binds it; none of none.</param>
    /// <param name="name">The property's or field's name.</param>
    internal INamedTypeSymbol? Declaring(INamedTypeSymbol? type, string name)
    {
        lock (_telling)
        {
            if (!_declaring.TryGetValue(name, out var kept))
            {
                _declaring[name] = kept = new(SymbolEqualityComparer.Default);
            }

            return BaseChains.Folded(type, kept, null, (one, based) => Work.Each(one.GetMembers(name)).Any(member => member is IPropertySymbol or IFieldSymbol) ? one : based, byDefinition: true);
        }
    }

    /// <summary>
    /// The nearest override, of <paramref name="type"/> or a type it is built on, of the member of <see cref="object"/> named
    /// <paramref name="name"/> - <c>ToString</c>, <c>Equals</c>, <c>GetHashCode</c> -, which a call of that one on a value of the type
    /// runs; null where none overrides it.
    /// </summary>
    /// <param name="type">A bound type.</param>
    /// <param name="name">The member's name.</param>
    internal IMethodSymbol? OverrideOf(INamedTypeSymbol type, string name)
    {
        lock (_telling)
        {
            if (!_overriding.TryGetValue(name, out var kept))
            {
                _overriding[name] = kept = new(SymbolEqualityComparer.Default);
            }

            return BaseChains.Folded(
                type,
                kept,
                null,
                (one, based) => Work.Each(one.GetMembers(name)).OfType<IMethodSymbol>().FirstOrDefault(member => member is { IsOverride: true, Parameters: [] or [{ Type.SpecialType: SpecialType.System_Object }] }) ?? based,
                byDefinition: true);
        }
    }

    /// <summary>
    /// The parts a value of <paramref name="type"/> is compared and printed by, each by its own type: of a nullable, what it is one of; of a tuple, each of its elements; of an anonymous type, each of its properties. Null of any other type.
    /// </summary>
    /// <param name="type">A bound type.</param>
    internal static IEnumerable<ITypeSymbol>? PartsOf(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [var one] } => [one],
        INamedTypeSymbol { IsTupleType: true, TupleElements: var elements } => elements.Select(element => element.Type),
        INamedTypeSymbol { IsAnonymousType: true } made => made.GetMembers().OfType<IPropertySymbol>().Select(value => value.Type),
        _ => null,
    };

    /// <summary>The names of a library's calls that make a text of the values they are given: <c>string</c>'s and <c>StringBuilder</c>'s (<see cref="Prints"/>).</summary>
    private static readonly FrozenSet<string> Printing = FrozenSet.ToFrozenSet(["Concat", "Join", "Format", "Append", "AppendFormat", "AppendJoin", "Insert"], StringComparer.Ordinal);

    /// <summary>Whether <paramref name="name"/> is one a call that prints what it is given may have (<see cref="Prints"/>).</summary>
    /// <param name="name">A method's name.</param>
    internal static bool IsPrinting(string name) => Printing.Contains(name);

    /// <summary>Whether <paramref name="method"/>, of a name that may, prints each value it is given: <c>string</c>'s or <c>StringBuilder</c>'s.</summary>
    /// <param name="method">A method of a library's.</param>
    /// <param name="formatted">Whether it asks a value that says how to be formatted, and not its <c>ToString</c> alone.</param>
    internal static bool Prints(IMethodSymbol method, out bool formatted)
    {
        formatted = method.Name is "Format" or "AppendFormat";
        return method.ContainingType is { SpecialType: SpecialType.System_String } or { Name: "StringBuilder", ContainingNamespace: { Name: "Text", ContainingNamespace: { Name: nameof(System), ContainingNamespace.IsGlobalNamespace: true } } };
    }

    /// <summary>What each value of <paramref name="type"/>, a sequence, is of: an array's, a span's, or what it is enumerated as. Null of none, and of a text.</summary>
    /// <param name="type">A bound type; null for none.</param>
    internal static ITypeSymbol? ElementOf(ITypeSymbol? type) => type switch
    {
        null or { SpecialType: SpecialType.System_String } => null,
        IArrayTypeSymbol array => array.ElementType,
        INamedTypeSymbol { Name: "Span" or "ReadOnlySpan", TypeArguments: [var one] } => one,
        INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Collections_Generic_IEnumerable_T, TypeArguments: [var one] } => one,
        _ => type.AllInterfaces.FirstOrDefault(face => face.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)?.TypeArguments[0],
    };

    /// <summary>Whether the runtime compares a value of <paramref name="type"/>, where no code says how, by the values it holds: a structure's <c>Equals</c> and <c>GetHashCode</c>; it prints a structure by its name alone.</summary>
    /// <param name="type">A bound type.</param>
    /// <param name="name">The member's name.</param>
    internal static bool IsComparedByWhatItHolds(INamedTypeSymbol type, string name)
        => type is { TypeKind: TypeKind.Struct, IsRecord: false, IsRefLikeType: false } && name is WellKnownMemberNames.ObjectEquals or WellKnownMemberNames.ObjectGetHashCode;

    /// <summary>Each value one of <paramref name="type"/> holds: its fields of a value, an automatic property's as that property. A field its compiler makes for anything but a property or an event is no declaration.</summary>
    /// <param name="type">A bound type.</param>
    internal static IEnumerable<ISymbol> HeldBy(INamedTypeSymbol type)
        => type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic && (!field.IsImplicitlyDeclared || field.AssociatedSymbol is not null)).Select(field => field.AssociatedSymbol ?? field);

    /// <summary>
    /// What compares two values of <paramref name="type"/> as <see cref="EqualityComparer{T}.Default"/> does: what answers
    /// <see cref="IEquatable{T}"/> of the type itself, where it is one, else its override of <see cref="object.Equals(object)"/>
    /// (<see cref="OverrideOf"/>); null where it has neither.
    /// </summary>
    /// <param name="type">A bound type.</param>
    internal ISymbol? EqualsOf(INamedTypeSymbol type)
    {
        lock (_telling)
        {
            if (!_comparing.TryGetValue(type, out var compares))
            {
                var contract = Work.Each(type.AllInterfaces).FirstOrDefault(one => one is { MetadataName: "IEquatable`1", ContainingNamespace: { Name: nameof(System), ContainingNamespace.IsGlobalNamespace: true } }
                    && CSharpBinder.Outside(one) && SymbolEqualityComparer.Default.Equals(one.TypeArguments[0], type));
                _comparing[type] = compares = contract?.GetMembers(WellKnownMemberNames.ObjectEquals).FirstOrDefault() is { } asked
                    ? type.FindImplementationForInterfaceMember(asked)
                    : OverrideOf(type, WellKnownMemberNames.ObjectEquals);
            }

            return compares;
        }
    }

    /// <summary>
    /// The first of <paramref name="type"/> and the types it is built on whose documentation id <paramref name="keyed"/>
    /// takes, with that id, kept by <paramref name="table"/>; a type no fold keeps - an array, a type parameter - asked itself
    /// before its chain.
    /// </summary>
    private (ITypeSymbol At, string Id)? First(ITypeSymbol? type, object table, Func<string, bool> keyed)
    {
        lock (_telling)
        {
            return FirstOf(type, table, keyed);
        }
    }

    private (ITypeSymbol At, string Id)? FirstOf(ITypeSymbol? type, object table, Func<string, bool> keyed)
    {
        if (!_keyed.TryGetValue(table, out var kept))
        {
            _keyed[table] = kept = new(SymbolEqualityComparer.Default);
        }

        if (type is not null and not INamedTypeSymbol)
        {
            Work.Step();

            if (Own(type, null) is { } itself)
            {
                return itself;
            }
        }

        return BaseChains.Folded<(ITypeSymbol At, string Id)?>(type as INamedTypeSymbol ?? type?.BaseType, kept, null, Own, byDefinition: true);

        // A type's own answer where the table keys it, else its base's.
        (ITypeSymbol At, string Id)? Own(ITypeSymbol one, (ITypeSymbol At, string Id)? based)
            => CSharpLibraries.IdOf(one) is { } id && keyed(id) ? (one, id) : based;
    }
}
