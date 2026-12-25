namespace DssHarness.Core.Walks;

/// <summary>Finds a place among things in order by asking about the middle of those left, so it asks few however many there are.</summary>
public static class Bisect
{
    /// <summary>
    /// The first of <paramref name="count"/> places that <paramref name="reached"/> holds for, where it holds for every
    /// place after one it holds for; <paramref name="count"/> where it holds for none.
    /// </summary>
    /// <param name="count">How many places there are, from 0.</param>
    /// <param name="reached">Whether a place is the one looked for, or after it.</param>
    public static int First(int count, Func<int, bool> reached)
    {
        ArgumentNullException.ThrowIfNull(reached);

        var (from, to) = (0, count);

        while (from < to)
        {
            var middle = from + ((to - from) / 2);
            (from, to) = reached(middle) ? (from, middle) : (middle + 1, to);
        }

        return from;
    }
}
