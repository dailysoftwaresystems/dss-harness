using Microsoft.CodeAnalysis;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Which classes are attributes': those built on <c>System.Attribute</c>. Told once of each type met on the way up, so of each of a chain of types in steps of the chain, however many files bound side by side ask.
/// </summary>
internal sealed class CSharpAttributeClasses
{
    private readonly Lock _telling = new();
    private readonly Dictionary<INamedTypeSymbol, bool> _told = new(SymbolEqualityComparer.Default);

    /// <summary>Whether <paramref name="type"/> is an attribute's class.</summary>
    public bool Holds(INamedTypeSymbol type)
    {
        lock (_telling)
        {
            var above = new Stack<INamedTypeSymbol>();
            var found = false;

            for (var at = type.OriginalDefinition; at is not null && !_told.TryGetValue(at, out found); at = at.BaseType?.OriginalDefinition)
            {
                Work.Step();
                above.Push(at);
            }

            while (above.TryPop(out var at))
            {
                _told[at] = found |= at.BaseType is { Name: nameof(Attribute), ContainingNamespace: { Name: nameof(System), ContainingNamespace.IsGlobalNamespace: true } };
            }

            return found;
        }
    }
}
