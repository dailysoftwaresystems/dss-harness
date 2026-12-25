using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>The one rule of which changes of a sequence stand apart from all another makes of it: what is proved to, and nothing else.</summary>
public sealed class SequenceApartTests
{
    /// <summary>
    /// A change stands apart where an unchanged item, that occurs once in each of the three and in one order, lies between
    /// it and each of the other's. Nothing does of one on top of the other's, beside it, made alike, in a place the other
    /// moved, or of an item new in both, wherever each put it. Where nothing was changed, every change stands apart, and none does.
    /// </summary>
    /// <param name="before">What both were made of, an item a letter.</param>
    /// <param name="after">What the changes made of it.</param>
    /// <param name="other">What the other made of it.</param>
    /// <param name="any">Whether one change at least stands apart.</param>
    /// <param name="all">Whether every one does.</param>
    [Theory]

    // Nothing changed, by the one, the other, or either.
    [InlineData("", "", "", false, true)]
    [InlineData("abc", "abc", "abc", false, true)]
    [InlineData("abc", "abc", "xyz", false, true)]
    [InlineData("abc", "xbc", "abc", true, true)]

    // An unchanged item between the two, and none.
    [InlineData("abc", "xbc", "aby", true, true)]
    [InlineData("abcd", "axcd", "abyd", false, false)]
    [InlineData("abc", "xabc", "yabc", false, false)]
    [InlineData("abc", "abxc", "abyc", false, false)]
    [InlineData("abc", "abxc", "abc", true, true)]

    // On top of the other's, alike, and one of each beside one that is apart.
    [InlineData("abc", "axc", "ayc", false, false)]
    [InlineData("abc", "axc", "axc", false, false)]
    [InlineData("abcde", "axcye", "axcde", true, false)]
    [InlineData("abcde", "axcye", "azcde", true, false)]
    [InlineData("abcde", "axcye", "axcze", false, false)]
    [InlineData("abc", "ac", "ac", false, false)]
    [InlineData("abc", "ac", "axc", false, false)]
    [InlineData("abc", "ac", "abc", true, true)]
    [InlineData("abc", "", "abx", false, false)]
    [InlineData("abc", "", "abc", true, true)]
    [InlineData("", "x", "", true, true)]
    [InlineData("", "x", "y", false, false)]
    [InlineData("abc", "xbc", "", false, false)]

    // An item new in both at two places, with one that is apart or alone; and one that was there before.
    [InlineData("abcd", "xabcd", "abcdx", false, false)]
    [InlineData("abcd", "xabyd", "abcdx", true, false)]
    [InlineData("abcd", "aabcd", "abcda", true, true)]
    [InlineData("abcd", "xbcd", "abcx", false, false)]

    // An item that recurs is nothing unchanged between two, and neither is one that moved.
    [InlineData("a-b", "x-b", "a-y", true, true)]
    [InlineData("a-b-c", "x-b-c", "a-y-c", false, false)]
    [InlineData("-a-", "-a--", "--a-", true, true)]
    [InlineData("---", "----", "--", false, false)]
    [InlineData("abcd", "xbcd", "bacd", false, false)]
    [InlineData("abcd", "bacd", "bacd", false, false)]
    [InlineData("abcdef", "abxdef", "acbdey", false, false)]
    [InlineData("abcdef", "axcdef", "abcfde", true, true)]
    [InlineData("abcde", "abcxe", "bcdea", true, true)]
    public void AChange_StandsApart_OnlyWhereItIsProvedTo(string before, string after, string other, bool any, bool all)
    {
        var apart = SequenceApart.Of<char>([.. before], [.. after], [.. other]);

        Assert.Equal((any, all), (apart.Any, apart.All));
    }

    /// <summary>
    /// An item that only parts places parts them as any other does, and is in none of them: added, taken out or moved, by
    /// the one or the other, it is no change, keeps no place from being the same as another, and has none that counts read
    /// as moved around it.
    /// </summary>
    /// <param name="before">What both were made of, an item a letter: a capital only parts places.</param>
    /// <param name="after">What the changes made of it.</param>
    /// <param name="other">What the other made of it.</param>
    /// <param name="any">Whether one change at least stands apart.</param>
    /// <param name="all">Whether every one does.</param>
    [Theory]
    [InlineData("aMb", "xMb", "aMy", true, true)]
    [InlineData("ab", "xb", "ay", false, false)]
    [InlineData("ab", "aMb", "ab", false, true)]
    [InlineData("aMb", "ab", "aMb", false, true)]
    [InlineData("ab", "aMb", "aMb", false, true)]
    [InlineData("ab", "xb", "aMb", true, true)]
    [InlineData("ab", "xMb", "aNbM", true, true)]
    [InlineData("aMb", "aMbN", "NaMb", false, true)]
    [InlineData("MaNb", "NaMb", "MaNb", false, true)]
    [InlineData("MNOab", "bMNOa", "MNOab", true, true)]
    [InlineData("aMNOb", "MNOab", "aMNOb", false, true)]
    [InlineData("aMNOb", "MNOxb", "aMNOb", true, true)]
    [InlineData("MaNb", "NxMb", "MaNb", true, true)]
    public void AnItemThatOnlyParts_PartsPlaces_AndIsNoChange(string before, string after, string other, bool any, bool all)
    {
        var apart = SequenceApart.Of<char>([.. before], [.. after], [.. other], char.IsAsciiLetterUpper);

        Assert.Equal((any, all), (apart.Any, apart.All));
    }

    /// <summary>
    /// A run of changed items is one that stands apart where all of it lies in one place whose change does: not one that
    /// reaches into another place, or holds an item that parts two, and not one of no item.
    /// </summary>
    [Fact]
    public void ARunOfChangedItems_StandsApart_WhereAllOfItLiesInOnePlaceThatDoes()
    {
        // Parted by b, e and f: a was changed alone, c and d by both, and after f one item was added.
        var apart = SequenceApart.Of<char>([.. "abcdef"], [.. "xbyzefg"], [.. "abwdef"]);

        Assert.Equal((true, false), (apart.Any, apart.All));
        Assert.True(apart.Holds(0, 1, 0, 1));
        Assert.True(apart.Holds(0, 1, 0, 0));
        Assert.True(apart.Holds(6, 0, 0, 1));
        Assert.False(apart.Holds(2, 2, 2, 2));
        Assert.False(apart.Holds(2, 1, 2, 0));
        Assert.True(apart.Holds(6, 0, 6, 1));
        Assert.False(apart.Holds(0, 2, 0, 2));
        Assert.False(apart.Holds(0, 2, 0, 1));
        Assert.False(apart.Holds(1, 1, 1, 1));
        Assert.False(apart.Holds(0, 1, 6, 1));
        Assert.False(apart.Holds(0, 0, 0, 0));

        // A place nothing was changed in holds no change.
        Assert.False(SequenceApart.Of<char>([.. "aab"], [.. "aabx"], [.. "aab"]).Holds(0, 1, 0, 1));
    }

    /// <summary>
    /// Over seeded random sequences, each place of items that recur and parted from the next by one of its own, a change
    /// stands apart where the other holds its place as it was and none of it is new in both. Whatever the sequences, no
    /// change stands apart of one made alike, and each does where the other made none.
    /// </summary>
    [Fact]
    public void EachChange_StandsApart_ByWhatTheOtherHoldsInItsPlace_AndWhatIsNewInBoth()
    {
        // Each item a place holds is in the first of every one of them twice, and so parts none.
        int[] recurring = [0, 1, 2, 0, 1, 2];
        const int New = 1000;
        var random = new Random(20261201);

        for (var round = 0; round < 3000; round++)
        {
            List<(List<int> Was, List<int> Made, List<int> Others)> places = [.. Enumerable.Range(0, random.Next(1, 7)).Select(_ =>
            {
                var was = Items();
                return (was, random.Next(2) == 0 ? [.. was] : Items(), random.Next(2) == 0 ? [.. was] : Items());
            })];

            if (random.Next(2) == 0)
            {
                places[random.Next(places.Count)].Made.Add(New);
            }

            if (random.Next(2) == 0)
            {
                places[random.Next(places.Count)].Others.Add(New);
            }

            var changed = places.Where(place => !place.Was.SequenceEqual(place.Made)).ToList();
            var standing = changed.Where(place => place.Was.SequenceEqual(place.Others) && !(place.Made.Contains(New) && places.Any(one => one.Others.Contains(New)))).ToList();
            var (before, after, other) = (Whole(place => place.Was), Whole(place => place.Made), Whole(place => place.Others));
            var apart = SequenceApart.Of(before, after, other);

            Assert.Equal((standing.Count > 0, standing.Count == changed.Count), (apart.Any, apart.All));
            Assert.Equal((false, changed.Count == 0), (SequenceApart.Of(before, after, after).Any, SequenceApart.Of(before, after, after).All));
            Assert.Equal((changed.Count > 0, true), (SequenceApart.Of(before, after, before).Any, SequenceApart.Of(before, after, before).All));

            int[] Whole(Func<(List<int> Was, List<int> Made, List<int> Others), List<int>> of)
                => [.. recurring, .. places.SelectMany((place, at) => new[] { 10 + at }.Concat(of(place)))];
        }

        List<int> Items() => [.. Enumerable.Range(0, random.Next(4)).Select(_ => random.Next(3))];
    }

    /// <summary>
    /// Long sequences are told apart in time that grows with them alone, however few of their items occur once: two hundred
    /// thousand items that recur, with one edit of each side's own at either end of one that does not, are told at once.
    /// </summary>
    [Fact]
    public void SequencesOfItemsThatRecur_AreToldInTimeThatGrowsWithThemAlone()
    {
        const int Half = 100_000;
        int[] repeated = [.. Enumerable.Range(0, Half).Select(at => at % 3)];
        int[] before = [.. repeated, 9, .. repeated];

        Assert.True(SequenceApart.Of(before, [.. repeated, 1, 1, 9, .. repeated], [.. repeated, 9, 2, 2, .. repeated]).All);
        Assert.False(SequenceApart.Of(before, [.. repeated, 1, 1, 9, .. repeated], [0, .. repeated, 9, .. repeated]).Any);
        Assert.True(SequenceApart.Of([.. Enumerable.Range(0, 2 * Half)], [.. Enumerable.Range(0, 2 * Half).Select(at => at % 4 == 0 ? -at - 1 : at)], [.. Enumerable.Range(0, 2 * Half).Select(at => at % 4 == 2 ? -at - 1 : at)]).All);
    }
}
