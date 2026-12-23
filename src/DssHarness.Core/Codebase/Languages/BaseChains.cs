using Microsoft.CodeAnalysis;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The one fold of a type's chain of bases whose answer each type gives the types built on it: a type's answer is found once,
/// from its base's, and kept, so a chain of any depth - and every chain that shares its bases - costs its length.
/// </summary>
internal static class BaseChains
{
    /// <summary>
    /// The answer of <paramref name="type"/>: up its chain - itself, then each type it is built on, while
    /// <paramref name="within"/> takes it - to the first type <paramref name="kept"/> holds, else past the last with
    /// <paramref name="above"/>; then down, each type's answer <paramref name="step"/> of its own and its base's, kept.
    /// </summary>
    /// <param name="type">The type; <paramref name="above"/> of none.</param>
    /// <param name="kept">The answers found, by each type - its definition's where <paramref name="byDefinition"/> says so.</param>
    /// <param name="above">The answer of what stands above the chain: no type, or one <paramref name="within"/> does not take.</param>
    /// <param name="step">A type's answer, of the type - its definition, where <paramref name="byDefinition"/> says so - and its base's answer.</param>
    /// <param name="byDefinition">Whether a type is kept and stepped by its definition rather than as it is constructed.</param>
    /// <param name="within">Whether a type is of the chain; every type is where none is given.</param>
    public static T Folded<T>(INamedTypeSymbol? type, Dictionary<INamedTypeSymbol, T> kept, T above, Func<INamedTypeSymbol, T, T> step, bool byDefinition = false, Func<INamedTypeSymbol, bool>? within = null)
    {
        var chain = new List<INamedTypeSymbol>();
        var answer = above;

        for (var at = type; at is not null && (within is null || within(at)); at = at.BaseType)
        {
            Work.Step();
            var key = byDefinition ? at.OriginalDefinition : at;

            if (kept.TryGetValue(key, out var known))
            {
                answer = known;
                break;
            }

            chain.Add(key);
        }

        for (var at = chain.Count - 1; at >= 0; at--)
        {
            Work.Step();
            answer = step(chain[at], answer);
            kept[chain[at]] = answer;
        }

        return answer;
    }
}
