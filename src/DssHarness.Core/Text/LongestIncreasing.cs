namespace DssHarness.Core.Text;

/// <summary>
/// The one search for a longest increasing subsequence, by patience sorting: in k log k of how many values there are,
/// and in room for two numbers a value.
/// </summary>
internal static class LongestIncreasing
{
    /// <summary>Finds a longest subsequence of <paramref name="values"/> in which each is larger than the one before it, read from its last value back.</summary>
    /// <param name="values">The values, no two of them equal.</param>
    /// <param name="tops">Room for an index a value.</param>
    /// <param name="previous">Given, at each value's index, the index of the value before it in the longest that ends with it; -1 where it is the first.</param>
    /// <returns>The index of the subsequence's last value; -1 where there are no values.</returns>
    public static int Last(ReadOnlySpan<int> values, Span<int> tops, Span<int> previous)
    {
        // Each value is put on the first pile whose top is larger, and remembers the top of the pile before it; the last
        // pile's top, followed back, is a longest increasing subsequence.
        var piles = 0;

        for (var at = 0; at < values.Length; at++)
        {
            var low = 0;
            var high = piles;

            while (low < high)
            {
                var middle = (low + high) >>> 1;

                if (values[tops[middle]] < values[at])
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            previous[at] = low > 0 ? tops[low - 1] : -1;
            tops[low] = at;

            if (low == piles)
            {
                piles++;
            }
        }

        return piles == 0 ? -1 : tops[piles - 1];
    }
}
