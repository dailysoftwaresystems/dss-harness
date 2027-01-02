using System.Globalization;

namespace DssHarness.Core.Space;

/// <summary>What a person typed to choose among numbered lines: numbers and ranges, parted by commas or blanks.</summary>
public static class ItemPick
{
    /// <summary>The word that chooses every item recommended.</summary>
    public const string Recommended = "recommended";

    /// <summary>
    /// The numbers <paramref name="typed"/> names among 1 to <paramref name="count"/>, each once in their order; <see langword="null"/>,
    /// with why in <paramref name="problem"/>, where a part of it is no number or range there - never a part of what was typed.
    /// </summary>
    /// <param name="typed">What was typed.</param>
    /// <param name="count">How many lines there are.</param>
    /// <param name="problem">What does not read; empty where all does.</param>
    public static IReadOnlyList<int>? Read(string typed, int count, out string problem)
    {
        ArgumentNullException.ThrowIfNull(typed);

        var picked = new SortedSet<int>();

        foreach (var part in typed.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ends = part.Split('-');

            if (ends.Length > 2 || !Number(ends[0], out var first) || !Number(ends[^1], out var last) || first > last)
            {
                problem = $"'{part}' is no number or range from 1 to {count.ToString(CultureInfo.InvariantCulture)}";
                return null;
            }

            picked.UnionWith(Enumerable.Range(first, last - first + 1));
        }

        problem = string.Empty;
        return [.. picked];

        bool Number(string text, out int number) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= 1 && number <= count;
    }
}
