using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>How a range of a package's <c>types@</c> condition is read: as TypeScript 6.0.3's <c>VersionRange</c> reads one, tested against 5.9.3.</summary>
public sealed class TypeScriptVersionRangeTests
{
    /// <summary>
    /// A range holds TypeScript 5.9.3 as TypeScript reads it (<c>src/compiler/semver.ts</c>): nothing, <c>*</c> and every
    /// wildcard every version; a partial version each version it leaves open; each operator by its bounds - <c>~</c> and
    /// <c>^</c> up to the next minor or major, <c>&lt;</c> and <c>&gt;=</c> of a partial from its prerelease <c>0</c>,
    /// <c>&lt;=</c> and <c>&gt;</c> of a partial past its last part; a hyphen range from its left to its right; any
    /// alternative of <c>||</c>, an empty one passed over; a version with no prerelease after one with; a build passed over; and
    /// a range it cannot read - one with an alternative of blanks alone among them - or whose prerelease its <c>Version</c>
    /// refuses, whatever its operator, none.
    /// </summary>
    [Fact]
    public void ARange_HoldsTypeScript_AsTypeScriptReadsIt()
    {
        (string Range, bool Holds)[] expected =
        [
            (string.Empty, true), (" || ", true), ("*", true), ("x", true), ("X.x.X", true),
            ("5", true), ("4", false), ("5.9", true), ("5.8", false), ("5.x.x", true), ("5.9.3", true), ("=5.9.3", true), ("5.9.2", false), ("5.9.3+build.1", true),
            (">=5.9.3", true), (">5.9.3", false), (">5.9", false), (">5", false), (">4", true), ("<=5", true), ("<=5.9", true), ("<5.9", false), ("<5.10", true),
            ("<6", true), ("<5.9.3", false), ("<5.9.4-0", true), ("<=5.9.3-beta", false), (">=5.9.3-beta", true), (">=5.9.3-beta.1", true),
            ("~5.9.0", true), ("~5.8", false), ("~5", true), ("^5.0.0", true), ("^4.9", false), ("^0.0.3", false), ("^5.9.4", false),
            ("5.0 - 5.9", true), ("5.0 - 5", true), ("5.0 - 5.9.2", false), ("* - 5.9.3", true), ("5.9.4 - *", false),
            ("4 || 5", true), ("4 || 6", false), ("5||||6", true), ("5 ||  || 6", false), ("5 || 6 || ", true), (">=5.0 <5.9", false), (">=5.0 <6", true),
            ("<*", false), (">*", false), (">=*", true),
            ("5 || bad", false), (">= 5.0", false), ("05", false), ("5.9.3-01", false), ("5.9.3-1a", false), ("5.9.3-", false), ("5.9-beta", false), ("5.9.3+a+b", false),
            (">=5.9.3-01", false), (">=5.9.3-1a", false), (">=5.9.3-", false), (">=5.9.3-1", true), (">=5.9.3-a1.0", true),
            ("5_0", false), ("5 - ", false), ("- 5", false), ("<>5", false), ("<", false), ("5_0 - 6", false),
            ("99999999999999999999", false), ("<99999999999999999999", true),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Range, TypeScriptVersionRange.Holds(row.Range, new Version(5, 9, 3)))));
    }

    /// <summary>What a package gives a TypeScript of 6 or later is read as the newest served takes it, and what it keeps for an older one is not. Red where a range is read as an older release would.</summary>
    [Theory]
    [InlineData(">=6", true)]
    [InlineData(">=5.0", true)]
    [InlineData("^7", true)]
    [InlineData("<6", false)]
    [InlineData("5", false)]
    [InlineData("<=5.9", false)]
    public void ARange_IsReadAsTheNewestTypeScriptServedReadsIt(string range, bool holds)
        => Assert.Equal(holds, TypeScriptVersionRange.Holds(range, TypeScriptCompilers.Newest));
}
