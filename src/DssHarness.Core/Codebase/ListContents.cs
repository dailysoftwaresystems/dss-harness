namespace DssHarness.Core.Codebase;

/// <summary>
/// Two lists of a fact are one by their contents, item by item in order - never by which list holds them: what a record of the
/// graph's equality weighs a list it holds by (<see cref="ExtractRoot"/>), so what two builds of a file each make alike is one fact, kept once where their reads are
/// joined. Each item is weighed by its own equality.
/// </summary>
public static class ListContents
{
    /// <summary>Whether <paramref name="one"/> and <paramref name="other"/> hold the same items in the same order, or are both absent.</summary>
    /// <typeparam name="T">What the lists hold.</typeparam>
    /// <param name="one">A list; null where absent.</param>
    /// <param name="other">Another; null where absent.</param>
    public static bool Equal<T>(IReadOnlyList<T>? one, IReadOnlyList<T>? other)
        => ReferenceEquals(one, other) || (one is not null && other is not null && one.Count == other.Count && one.SequenceEqual(other));

    /// <summary>The hash of what <paramref name="list"/> holds, in order: alike for two <see cref="Equal"/> says are one; 0 where it is absent.</summary>
    /// <typeparam name="T">What the list holds.</typeparam>
    /// <param name="list">A list; null where absent.</param>
    public static int Hash<T>(IReadOnlyList<T>? list)
    {
        if (list is null)
        {
            return 0;
        }

        var hash = new HashCode();
        hash.Add(list.Count);

        foreach (var item in list)
        {
            hash.Add(item);
        }

        return hash.ToHashCode();
    }
}
