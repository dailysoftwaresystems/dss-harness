using DssHarness.Core;

namespace DssHarness.Tests;

/// <summary>Pins an algorithm's work linear by the steps it counts (<see cref="Work"/>), never by a clock.</summary>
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

        long[] steps = [.. new[] { size, 2 * size, 3 * size }.Select(each => Work.Counted(of(each)))];
        Assert.True(steps[0] > 0, Said(what, $"no step was counted at size {size}"));
        Assert.True(steps[1] - steps[0] == steps[2] - steps[1], Said(what, $"the steps at sizes {size}, {2 * size} and {3 * size} grow unevenly: {string.Join(", ", steps)}"));
        return steps;
    }

    /// <summary><paramref name="said"/>, with what is counted named before it where it is.</summary>
    /// <param name="what">What is counted, or none.</param>
    /// <param name="said">What is said.</param>
    private static string Said(string? what, string said) => what is null ? said : $"{what}: {said}";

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

        Assert.True(steps[0] > 0, $"no step was counted at size {size}");
        Assert.True(steps[1] - steps[0] == steps[2] - steps[1], $"the steps at sizes {size}, {2 * size} and {3 * size} grow unevenly: {string.Join(", ", steps)}");
        return steps;
    }
}
