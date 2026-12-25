using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>The one search for where a run of items stands in a longer sequence: every place found where it ends, in one pass linear in the two.</summary>
public sealed class RunSearchTests
{
    /// <summary>
    /// Every place a run stands at is found where it ends, however the run repeats its own start: a place begun inside a
    /// match that failed, and one that overlaps a whole place before it, which a match carried on past that place takes up.
    /// </summary>
    /// <param name="run">What is sought.</param>
    /// <param name="sequence">What it is sought in.</param>
    /// <param name="ends">Where each place of it ends.</param>
    [Theory]
    [InlineData("aab", "aaab", new[] { 3 })]
    [InlineData("abcabd", "abcabcabd", new[] { 8 })]
    [InlineData("aa", "aaaa", new[] { 1, 2, 3 })]
    [InlineData("abab", "ababab abab", new[] { 3, 5, 10 })]
    [InlineData("a", "bab", new[] { 1 })]
    [InlineData("ab", "ba", new int[0])]
    public void EveryPlace_IsFoundWhereItEnds(string run, string sequence, int[] ends)
    {
        Assert.Equal(ends, Ends(new RunSearch<char>(run.AsMemory()), sequence.ToCharArray()));
    }

    /// <summary>
    /// Over seeded random runs and sequences of small alphabets - where runs repeat their own starts most - the places the
    /// search finds are the places a run stands at, as a comparison at each place says.
    /// </summary>
    [Fact]
    public void ThePlacesFound_AreThePlacesTheRunStandsAt()
    {
        var random = new Random(20261207);

        foreach (var alphabet in new[] { 1, 2, 3 })
        {
            for (var round = 0; round < 400; round++)
            {
                var run = Letters(random, 1 + random.Next(8), alphabet);
                var sequence = Letters(random, random.Next(40), alphabet);
                var standing = Enumerable.Range(run.Length - 1, Math.Max(sequence.Length - run.Length + 1, 0))
                    .Where(end => sequence.AsSpan(end + 1 - run.Length, run.Length).SequenceEqual(run));

                Assert.Equal(standing, Ends(new RunSearch<char>(run), sequence));
            }
        }
    }

    /// <summary>
    /// Items are told alike by their own equality - a character in another case is another, and a cell's words are told
    /// alike as words. A run of no items is no search, and a match longer than the run is none it answered.
    /// </summary>
    [Fact]
    public void Items_AreToldAlikeByTheirOwnEquality()
    {
        var words = new RunSearch<string>(new[] { "the", "fix" });

        Assert.Empty(Ends(new RunSearch<char>("AbA".AsMemory()), "xaBaBa".ToCharArray()));
        Assert.Equal([5], Ends(new RunSearch<char>("AbA".AsMemory()), "xaBAbA".ToCharArray()));
        Assert.Equal([2], Ends(words, new[] { "and", "the", "fix", "the" }));
        Assert.Throws<ArgumentException>(() => new RunSearch<char>(ReadOnlyMemory<char>.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => words.Next(3, "the"));
    }

    /// <summary>
    /// A run that repeats its own start all but once, sought in a sequence of that start alone - where a search from each
    /// item would compare the run whole at every one - takes steps that grow evenly with the two: each item looked at once,
    /// and each failed match taken up again once.
    /// </summary>
    [Fact]
    public void ASearch_TakesStepsLinearInTheRunAndTheSequence()
    {
        LinearWork.Holds(
            size =>
            {
                var run = new string('a', size - 1) + "b";
                var sequence = new string('a', 2 * size).ToCharArray();

                return () => Assert.Empty(Ends(new RunSearch<char>(run.AsMemory()), sequence));
            },
            100);
    }

    /// <summary>Where each place <paramref name="search"/>'s run stands at in <paramref name="sequence"/> ends, in order.</summary>
    /// <typeparam name="T">What the two hold.</typeparam>
    /// <param name="search">The search.</param>
    /// <param name="sequence">What it is sought in.</param>
    private static List<int> Ends<T>(RunSearch<T> search, T[] sequence)
    {
        var ends = new List<int>();

        for (int at = 0, matched = 0; at < sequence.Length; at++)
        {
            if ((matched = search.Next(matched, sequence[at])) == search.Length)
            {
                ends.Add(at);
            }
        }

        return ends;
    }

    /// <summary><paramref name="count"/> letters, each one of the first <paramref name="alphabet"/>.</summary>
    /// <param name="random">What picks them.</param>
    /// <param name="count">How many.</param>
    /// <param name="alphabet">How many letters they are picked from.</param>
    private static char[] Letters(Random random, int count, int alphabet)
        => [.. Enumerable.Range(0, count).Select(_ => (char)('a' + random.Next(alphabet)))];
}
