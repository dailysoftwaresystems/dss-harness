using DssHarness.Core;

namespace DssHarness.Tests;

/// <summary>
/// Pins an algorithm's work linear by the steps it counts (<see cref="Work"/>), never by a clock - and what it makes, by
/// what that writes.
/// </summary>
internal static class LinearWork
{
    /// <summary>
    /// Asserts that what <paramref name="of"/> makes for a size takes some steps at <paramref name="size"/>, and as many more
    /// from it to twice it as from twice it to three times it: work linear in the size, which any faster growth fails,
    /// however small the size. What it makes is made before it is counted. Answers the steps at each of the three sizes.
    /// </summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    public static long[] Holds(Func<int, Action> of, int size, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);
        return Grows(each => Work.Counted(of(each)), size, what);
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> measures at a size - the steps an algorithm takes, the characters what it
    /// makes writes - is some at <paramref name="size"/>, and as much more from it to twice it as from twice it to three
    /// times it: linear in the size, which any faster growth fails, however small the size. Answers the measure at each of
    /// the three sizes.
    /// </summary>
    /// <param name="of">What is measured at a size.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is measured, named in what is said where it fails; none where it is the test alone.</param>
    public static long[] Grows(Func<int, long> of, int size, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);
        return Even([.. new[] { size, 2 * size, 3 * size }.Select(of)], size, what);
    }

    /// <summary>As <see cref="Holds"/>, of what is awaited.</summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="size">The first size.</param>
    public static async Task<long[]> HoldsAsync(Func<int, Func<Task>> of, int size)
    {
        ArgumentNullException.ThrowIfNull(of);

        var steps = new long[3];

        for (var at = 0; at < 3; at++)
        {
            steps[at] = await Work.CountedAsync(of((at + 1) * size));
        }

        return Even(steps, size, null);
    }

    /// <summary>
    /// Asserts that <paramref name="measured"/>, at <paramref name="size"/>, twice it and three times it, is some at the
    /// first, and grows as much from the first to the second as from the second to the third; answers it.
    /// </summary>
    /// <param name="measured">What was measured at each of the three sizes.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is measured, or none.</param>
    private static long[] Even(long[] measured, int size, string? what)
    {
        Assert.True(measured[0] > 0, Said(what, $"nothing was measured at size {size}"));
        Assert.True(measured[1] - measured[0] == measured[2] - measured[1], Said(what, $"what is measured at sizes {size}, {2 * size} and {3 * size} grows unevenly: {string.Join(", ", measured)}"));
        return measured;
    }

    /// <summary><paramref name="said"/>, with what is measured named before it where it is.</summary>
    /// <param name="what">What is measured, or none.</param>
    /// <param name="said">What is said.</param>
    private static string Said(string? what, string said) => what is null ? said : $"{what}: {said}";
}
