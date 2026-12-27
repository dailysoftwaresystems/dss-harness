using System.Collections;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The files of several languages as one set (<see cref="CodeGraphTree.Linked(IReadOnlyList{string})"/>): what a resolver that
/// binds several is asked of, each language's own set looked at in turn, never copied. A file is of one language, so the sets
/// hold no path twice.
/// </summary>
internal sealed class CodeGraphPathsTogether : IReadOnlySet<string>
{
    /// <summary>Each language's files.</summary>
    private readonly IReadOnlyList<IReadOnlySet<string>> _sets;

    private CodeGraphPathsTogether(IReadOnlyList<IReadOnlySet<string>> sets) => _sets = sets;

    /// <summary>The files of each of <paramref name="languages"/>, as <paramref name="of"/> gives them: of one language, its very set.</summary>
    /// <param name="languages">The languages.</param>
    /// <param name="of">The files of a language.</param>
    public static IReadOnlySet<string> Of(IReadOnlyList<string> languages, Func<string, IReadOnlySet<string>> of)
        => languages is [var alone] ? of(alone) : new CodeGraphPathsTogether([.. languages.Select(of)]);

    /// <inheritdoc/>
    public int Count => _sets.Sum(set => set.Count);

    /// <inheritdoc/>
    public bool Contains(string item)
    {
        foreach (var set in _sets)
        {
            if (set.Contains(item))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator() => _sets.SelectMany(set => set).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    public bool IsProperSubsetOf(IEnumerable<string> other) => Whole().IsProperSubsetOf(other);

    /// <inheritdoc/>
    public bool IsProperSupersetOf(IEnumerable<string> other) => Whole().IsProperSupersetOf(other);

    /// <inheritdoc/>
    public bool IsSubsetOf(IEnumerable<string> other) => Whole().IsSubsetOf(other);

    /// <inheritdoc/>
    public bool IsSupersetOf(IEnumerable<string> other) => other.All(Contains);

    /// <inheritdoc/>
    public bool Overlaps(IEnumerable<string> other) => other.Any(Contains);

    /// <inheritdoc/>
    public bool SetEquals(IEnumerable<string> other) => Whole().SetEquals(other);

    /// <summary>Every path in one set of its own, for a question asked of all of them: a step each.</summary>
    private HashSet<string> Whole() => Work.Each(this).ToHashSet(StringComparer.Ordinal);
}
