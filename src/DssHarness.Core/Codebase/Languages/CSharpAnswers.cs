using Microsoft.CodeAnalysis;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The members, by their definitions, that answer a member of an interface for a type of their own assembly, of the types of a
/// bind's assemblies - an instance member an instance one, a static member a static abstract or virtual one: each that a type's
/// own base list maps one to (<see cref="CSharpBinder.Mapped"/>), the type's own or a base's, which answers it for the type that
/// maps it, never for the type that declares it alone - so a base's member that a type built on it maps answers too -; and each
/// that overrides an answer where one of the types that map that answer, or that an override of it answers for, is its own type
/// or a base of it, which the compiler runs in the answer's place - never where only a type beside it does. A member answers so
/// for a type of its own assembly alone, which every type that maps it or that an override of it answers for is, whatever else
/// the walk tells: what a type of another assembly built on it maps is that assembly's, so what a member answers is the same
/// whichever assemblies are bound with its own.
/// </summary>
/// <remarks>
/// What a member answers is said by the types of its own type's tree alone: the chain that is built on, up to its first type of
/// source, and every type built on that one. So the tree of the type asked is told and no other, whole and once - whichever of
/// its members, files and assemblies asks first, and whichever file declares the type that maps it: down the chain, each answer
/// counted while the walk stands at or below a type that maps it. No member of a type of another tree is made. Which types are
/// built on which is told of every type of the assemblies by its base alone, once a bind, and only as a type that another may be
/// built on, or that is built on one of source, is asked: a sealed or static class, a structure and an interface built on none
/// is a tree of its own. Asked of every member, the work is linear in the types, their members and what their base lists name.
/// </remarks>
/// <param name="assemblies">The assemblies the bind compiles.</param>
internal sealed class CSharpAnswers(IReadOnlyList<IAssemblySymbol> assemblies)
{
    private readonly HashSet<IAssemblySymbol> _assemblies = new(assemblies, SymbolEqualityComparer.Default);

    /// <summary>What is told of interfaces of code outside the repository, and what of every interface: the types whose tree is, and the members that answer.</summary>
    private readonly (HashSet<INamedTypeSymbol> Told, HashSet<ISymbol> Answering) _outside = Nothing(), _every = Nothing();

    /// <summary>Which types are built on which (<see cref="Placed"/>); null until asked.</summary>
    private (HashSet<INamedTypeSymbol> Types, Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> Below)? _placed;

    /// <summary>
    /// Whether <paramref name="member"/> answers a member of an interface - of one of code outside the repository alone, where
    /// <paramref name="outside"/> - for a type of its own assembly; none of a type neither of the assemblies nor one theirs are built on.
    /// </summary>
    /// <param name="member">A member's symbol, of a type.</param>
    /// <param name="outside">Whether only interfaces of code outside the repository are read.</param>
    public bool Answers(ISymbol member, bool outside)
    {
        var (told, answering) = outside ? _outside : _every;
        var definition = member.OriginalDefinition;
        var type = definition.ContainingType.OriginalDefinition;

        if (!told.Contains(type))
        {
            if (_assemblies.Contains(type.ContainingAssembly) && BasedOf(type) is null && !MayBeBuiltOn(type))
            {
                Tell(type, below: null, outside, told, answering);
            }
            else if (Placed() is var (types, below) && types.Contains(type))
            {
                var top = type;

                while (BasedOf(top) is { } based)
                {
                    Work.Step();
                    top = based;
                }

                Tell(top, below, outside, told, answering);
            }
        }

        return answering.Contains(definition);
    }

    private static (HashSet<INamedTypeSymbol> Told, HashSet<ISymbol> Answering) Nothing() => (new(SymbolEqualityComparer.Default), new(SymbolEqualityComparer.Default));

    /// <summary>The type of source <paramref name="type"/> is built on, by its definition; null where it is built on none.</summary>
    private static INamedTypeSymbol? BasedOf(INamedTypeSymbol type)
        => type.BaseType?.OriginalDefinition is { } based && !CSharpBinder.Outside(based) ? based : null;

    /// <summary>Whether another type may be built on <paramref name="type"/>: a class neither sealed nor static.</summary>
    private static bool MayBeBuiltOn(INamedTypeSymbol type) => type is { TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false };

    /// <summary>
    /// Each type of the assemblies, and each type of source it is built on, with those built on each, told once a bind by each
    /// type's base alone: each type once, however many of the assemblies build on it.
    /// </summary>
    private (HashSet<INamedTypeSymbol> Types, Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> Below) Placed()
    {
        if (_placed is { } known)
        {
            return known;
        }

        var below = new Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>(SymbolEqualityComparer.Default);
        var types = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var spaces = new Stack<INamespaceOrTypeSymbol>(assemblies.Select(assembly => assembly.GlobalNamespace));

        while (spaces.TryPop(out var space))
        {
            foreach (var inner in space is INamespaceSymbol @namespace ? @namespace.GetMembers() : (IEnumerable<INamespaceOrTypeSymbol>)space.GetTypeMembers())
            {
                Work.Step();
                spaces.Push(inner);

                for (var at = inner as INamedTypeSymbol; at is not null && types.Add(at);)
                {
                    Work.Step();

                    if (BasedOf(at) is { } based)
                    {
                        (below.TryGetValue(based, out var under) ? under : below[based] = []).Add(at);
                        at = based;
                    }
                }
            }
        }

        _placed = (types, below);
        return (types, below);
    }

    /// <summary>Tells the tree of <paramref name="top"/>, a chain's first type of source, whose types are built on it as <paramref name="below"/> says - none where it is null: each member of them that answers put in <paramref name="answering"/>, and each of them in <paramref name="told"/>.</summary>
    private static void Tell(INamedTypeSymbol top, Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>? below, bool outside, HashSet<INamedTypeSymbol> told, HashSet<ISymbol> answering)
    {
        // Each answer, by how many of the types the walk stands at or below answer with it.
        var held = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
        var walk = new Stack<(INamedTypeSymbol Type, List<ISymbol>? Left)>([(top, null)]);

        while (walk.TryPop(out var step))
        {
            Work.Step();

            // The walk leaves a type: what it answers with is no longer of the types the walk stands at.
            if (step.Left is { } left)
            {
                foreach (var answer in left)
                {
                    Work.Step();
                    held[answer]--;
                }

                continue;
            }

            told.Add(step.Type);
            var own = new List<ISymbol>();

            foreach (var (_, answer) in CSharpBinder.Mapped(step.Type, contract => !outside || CSharpBinder.Outside(contract)))
            {
                Hold(own, answer.OriginalDefinition, step.Type);
            }

            // What overrides an answer answers in its place: nothing does where no type the walk stands at answers with any.
            foreach (var member in held.Count == 0 ? [] : step.Type.GetMembers())
            {
                Work.Step();

                if (CSharpBinder.OverriddenOf(member) is { } overridden && held.GetValueOrDefault(overridden.OriginalDefinition) > 0)
                {
                    Hold(own, member.OriginalDefinition, step.Type);
                }
            }

            walk.Push((step.Type, own));

            foreach (var under in below?.GetValueOrDefault(step.Type) ?? [])
            {
                Work.Step();
                walk.Push((under, null));
            }
        }

        // An answer of the type the walk stands at: one of its own assembly's members answers there.
        void Hold(List<ISymbol> own, ISymbol answer, INamedTypeSymbol at)
        {
            if (SymbolEqualityComparer.Default.Equals(answer.ContainingAssembly, at.ContainingAssembly))
            {
                answering.Add(answer);
            }

            own.Add(answer);
            held[answer] = held.GetValueOrDefault(answer) + 1;
        }
    }
}
