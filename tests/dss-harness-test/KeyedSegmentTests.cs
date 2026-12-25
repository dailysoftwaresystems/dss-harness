using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// One segment of a pattern matched over the key a check that refuses compares names by (<see cref="KeyedSegment"/>):
/// where the pattern's letters match a name, the key of the name is matched - and so every spelling a file system takes
/// for it - and a segment the key cannot match soundly reads as why, matched never.
/// </summary>
public sealed class KeyedSegmentTests
{
    /// <summary>
    /// A segment matches the key of a name wherever its letters match a spelling of it: a star any run of the key; literal
    /// text in any case, <c>ß</c> as <c>ss</c> and <c>ss</c> as <c>ß</c>, composed as decomposed, marks in either order,
    /// one Georgian script as another, a dotless i as I and I as a dotless i; a <c>?</c> what one character may key to -
    /// the <c>ss</c> of a <c>ß</c>, nothing for a default-ignorable one, and so nothing at all, refusing more than its
    /// letters say, but never more than the widest key of one character, eighteen units; a bracket the characters it is.
    /// And no other name.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <param name="name">A name, keyed before it is matched.</param>
    /// <param name="matched">Whether the segment matches it.</param>
    [Theory]
    [InlineData("*.env", "A.ENV", true)]
    [InlineData("stra\u00DFe", "STRASSE", true)]
    [InlineData("strasse", "Stra\u00DFe", true)]
    [InlineData("caf\u00E9", "cafe\u0301", true)]
    [InlineData("*.e\u0316\u0301x", "a.e\u0301\u0316x", true)]
    [InlineData("\u10A0*", "\u10D0x", true)]
    [InlineData("\u0131*", "Ix", true)]
    [InlineData("I*", "\u0131x", true)]
    [InlineData("stra?e", "STRASSE", true)]
    [InlineData("a?b", "a\u200Cb", true)]
    [InlineData("a?b", "ab", true)]
    [InlineData("[ab]x", "[AB]x", true)]
    [InlineData("[ab]x", "ax", false)]
    [InlineData("*.env", "a.txt", false)]
    [InlineData("stra\u00DFe", "strase", false)]
    [InlineData("a?b", "axxxxxxxxxxxxxxxxxxxb", false)]
    [InlineData("x", "y", false)]
    public void ASegment_MatchesTheKeyOfEverySpellingItsLettersMatch(string segment, string name, bool matched)
    {
        var (read, unsound) = KeyedSegment.Read(segment);

        Assert.Null(unsound);
        Assert.Equal(matched, read!.Matches(UnicodeFolding.Key(name)));
    }

    /// <summary>
    /// A segment holding literal text right beside a wildcard that begins or ends there with what the key may join to the
    /// wildcard's match reads as why, and as no segment: a combining mark after a star, a mark before one, half of a
    /// surrogate pair after a question mark, and an iota before a star - ordered among marks as the subscript is.
    /// </summary>
    [Fact]
    public void ASegmentTheKeyCannotMatchSoundly_ReadsAsWhy()
    {
        const string After = "right after a wildcard, beginning with a mark of a canonical class other than 0 once decomposed (an accented letter's), an iota or half of a surrogate pair, which the key a "
            + "refusal compares names by may join to what the wildcard matches, so no match of it is sure";
        const string Before = "right before a wildcard, ending with a mark of a canonical class other than 0 once decomposed (an accented letter's), an iota or half of a surrogate pair, which the key a "
            + "refusal compares names by may join to what the wildcard matches, so no match of it is sure";

        foreach (var (segment, why) in new[]
        {
            ("*\u0301x", $"holds '\u0301x' {After}"),
            ("xe\u0301*", $"holds 'xe\u0301' {Before}"),
            ("?\uDC00", $"holds '\uDC00' {After}"),
            ("\u03B1\u03B9*", $"holds '\u03B1\u03B9' {Before}"),
        })
        {
            Assert.Equal(((KeyedSegment?)null, why), KeyedSegment.Read(segment));
        }
    }

    /// <summary>
    /// A segment is read in steps linear in it, and matches a name in steps linear in the name: a segment of literal runs
    /// and wildcards, a bracket among its characters, grown; a name a segment of every piece matches, grown.
    /// </summary>
    [Fact]
    public void ASegment_IsReadAndMatched_InStepsLinear()
    {
        LinearWork.Holds(size => () => Assert.Null(KeyedSegment.Read(string.Concat(Enumerable.Repeat("a\u00DF*?[a-c]", size))).Unsound), 100, "a segment read");

        var segment = KeyedSegment.Read("*a?b*stra\u00DFe[a-c]*").Segment!;

        LinearWork.Holds(
            size =>
            {
                var keyed = UnicodeFolding.Key(string.Concat(Enumerable.Repeat("xa\u00DFb", size)) + "STRASSE[A-C]");
                return () => Assert.True(segment.Matches(keyed));
            },
            100,
            "a name matched");
    }
}
