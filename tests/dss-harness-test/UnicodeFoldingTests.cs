using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The key a check that refuses compares names by (<see cref="UnicodeFolding"/>, <see cref="PathCase.Refusing"/>): two
/// spellings any file system takes for one name have one key - in either normalization, as macOS finds a name; folded in
/// full, as a folded directory on Linux finds one, where an ignore-case comparison of the runtime's tells them apart; each
/// unit upper-cased, as Windows finds one - and the key is no coarser than that asks, so two names none takes for one have
/// two. The table is the generator's, of the Unicode Character Database's 16.0.0.
/// </summary>
public sealed class UnicodeFoldingTests
{
    /// <summary>
    /// The table embedded in the core is the generator's, of the Unicode Character Database's 16.0.0: the canonical class of
    /// 934 code points, the canonical decomposition of 2,081, what folding in full and decomposing for compatibility make of
    /// 4,842 others, and the 4,174 default-ignorable code points. A table regenerated from another version answers other numbers.
    /// </summary>
    [Fact]
    public void TheEmbeddedTable_HoldsUnicodesFoldingOfItsVersion()
        => Assert.Equal(
            ("16.0.0", 934, 2081, 4842, 4174),
            (UnicodeFolding.Version, UnicodeFolding.ClassCount, UnicodeFolding.CanonicalCount, UnicodeFolding.MappedCount, UnicodeFolding.IgnorableCount));

    /// <summary>
    /// Two spellings a file system takes for one name have one key, the one given: composed and decomposed, as macOS takes
    /// them, a Hangul syllable among them; marks in either order; <c>ß</c> and <c>ẞ</c> as <c>ss</c>, as Unicode's full folding
    /// takes them, where the runtime's ignore-case comparison does not; the kelvin sign and the angstrom sign as the letters
    /// they decompose to; a ligature as its letters; a joiner HFS+ ignores left out; a letter of four bytes as its other case;
    /// a dotless i as I, as Windows upper-cases it; Asomtavruli and Nuskhuri as Mkhedruli, as a table of Unicode 2.1's lower
    /// cases takes them; and an iota subscript upper-cased where it stands - by Windows, which normalizes nothing - as the
    /// subscript macOS moves past a mark. A path keeps its separators, and a compatibility form of one - the <c>a/c</c> of
    /// <c>U+2100</c>, a fullwidth solidus - keys as the fullwidth form, which no file system takes for a separator.
    /// </summary>
    /// <param name="one">One spelling.</param>
    /// <param name="other">The other.</param>
    /// <param name="key">The key both have.</param>
    [Theory]
    [InlineData("é", "é", "é")]
    [InlineData("Ångström", "ÅNGSTRÖM", "ångström")]
    [InlineData("가", "가", "가")]
    [InlineData("á̖", "á̖", "á̖")]
    [InlineData("Straße", "STRASSE", "strasse")]
    [InlineData("ẞ", "ss", "ss")]
    [InlineData("K", "k", "k")]
    [InlineData("ﬁ", "FI", "fi")]
    [InlineData("a‌b", "ab", "ab")]
    [InlineData("\U00010400", "\U00010428", "\U00010428")]
    [InlineData("ı", "I", "i")]
    [InlineData("Ⴀ", "ა", "ა")]
    [InlineData("ⴀ", "ა", "ა")]
    [InlineData("ᾀ", "αἸ", "ἀι")]
    [InlineData("w/Straße-Café", "W/STRASSE-CAFÉ", "w/strasse-café")]
    [InlineData("\u2100", "A\uFF0FC", "a\uFF0Fc")]
    public void TwoSpellingsAFileSystemTakesForOneName_HaveOneKey(string one, string other, string key)
        => Assert.Equal((key, key), (UnicodeFolding.Key(one), UnicodeFolding.Key(other)));

    /// <summary>
    /// Two names no file system takes for one have two keys: other letters; other marks, or a mark on one letter and none;
    /// a capital I with a dot - an i and a dot, never an i alone; another kind of breathing; and a slash that is no separator,
    /// a fullwidth one among them, though the separator is what it decomposes to.
    /// </summary>
    /// <param name="one">One name.</param>
    /// <param name="other">The other.</param>
    [Theory]
    [InlineData("a", "b")]
    [InlineData("é", "è")]
    [InlineData("é", "e")]
    [InlineData("İ", "i")]
    [InlineData("ἀ", "ἁ")]
    [InlineData("a/b", "a∕b")]
    [InlineData("a/b", "a\uFF0Fb")]
    public void TwoNamesNoFileSystemTakesForOne_HaveTwoKeys(string one, string other)
        => Assert.NotEqual(UnicodeFolding.Key(one), UnicodeFolding.Key(other));

    /// <summary>
    /// Every character the runtime's ignore-case comparison takes for another - its upper case, as Windows takes a name - has
    /// the key that one has, and so has its lower case, as HFS+ takes a name: of every code point, the dotless i among them,
    /// so the key is never finer than such a comparison anywhere.
    /// </summary>
    [Fact]
    public void EveryCaseTheRuntimeTakesForAnother_HasOneKey()
    {
        var finer = new StringBuilder();

        for (var point = 0; point <= 0x10FFFF; point++)
        {
            if (point is >= 0xD800 and <= 0xDFFF)
            {
                continue;
            }

            var character = char.ConvertFromUtf32(point);
            var key = UnicodeFolding.Key(character);
            Same(character.ToUpperInvariant(), key, point);
            Same(character.ToLowerInvariant(), key, point);
        }

        Assert.Equal(string.Empty, finer.ToString());

        void Same(string other, string key, int point)
        {
            if (!string.Equals(UnicodeFolding.Key(other), key, StringComparison.Ordinal))
            {
                finer.Append(System.Globalization.CultureInfo.InvariantCulture, $" U+{point:X4}");
            }
        }
    }

    /// <summary>
    /// The most units of text the key of one character may be (<see cref="UnicodeFolding.Widest"/>) is eighteen, as the
    /// table says: the key of <c>U+FDFA</c>, whose compatibility decomposition is the longest there is.
    /// </summary>
    [Fact]
    public void TheWidestKeyOfOneCharacter_IsEighteenUnits()
        => Assert.Equal((18, 18), (UnicodeFolding.Widest, UnicodeFolding.Key("\uFDFA").Length));

    /// <summary>
    /// Text keys alone as it keys among any text beside it (<see cref="UnicodeFolding.Bounded"/>) at an end where the code
    /// point there is of class 0 at every step of the key: ASCII at both; a mark at its start not there; a mark at its end
    /// not there, nor a composed letter whose decomposition ends in one; an iota at its end not there, which the key orders
    /// among marks as the subscript, nor the subscript, which folds to an iota; text the key leaves out at both; and a
    /// letter at both ends, its marks between.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="opens">Whether it keys alone at its start.</param>
    /// <param name="closes">Whether it keys alone at its end.</param>
    [Theory]
    [InlineData("abc", true, true)]
    [InlineData("\u0301x", false, true)]
    [InlineData("xe\u0301", true, false)]
    [InlineData("\u00E9", true, false)]
    [InlineData("\u03B1\u03B9", true, false)]
    [InlineData("x\u0345", true, false)]
    [InlineData("\u200C", true, true)]
    [InlineData("e\u0316\u0301x", true, true)]
    public void TextKeysAloneAtAnEnd_WhereNothingTheKeyOrdersMovesPastIt(string text, bool opens, bool closes)
        => Assert.Equal((opens, closes), UnicodeFolding.Bounded(text));

    /// <summary>
    /// Half of a surrogate pair at an end of text keys apart from what stands beside it there, which may be the other half
    /// and make one character with it: a low half at the start, a high half at the end.
    /// </summary>
    [Fact]
    public void HalfOfASurrogatePairAtAnEnd_KeysApartFromWhatStandsBesideIt()
        => Assert.Equal(((false, true), (true, false)), (UnicodeFolding.Bounded("\uDC00x"), UnicodeFolding.Bounded("x\uD800")));

    /// <summary>
    /// A key is made in steps linear in the name: each code point decomposed and mapped a bounded number of times, each run of
    /// marks put in order by counting its classes - a name of marks out of order, of a subscript among marks and of letters
    /// that fold to two, grown; one letter with one run of marks out of order, grown; and a name of ASCII alone, grown: each
    /// costs steps that grow evenly. So is text weighed at its ends (<see cref="UnicodeFolding.Bounded"/>).
    /// </summary>
    [Fact]
    public void AKey_IsMadeInStepsLinearInTheName()
    {
        LinearWork.Holds(size => Keyed(string.Concat(Enumerable.Repeat("É̖́ᾀß‌/가", size))), 100, "a name outside ASCII");
        LinearWork.Holds(size => Keyed("a" + string.Concat(Enumerable.Repeat("̖́", size))), 100, "one run of marks");
        LinearWork.Holds(size => Keyed(string.Concat(Enumerable.Repeat("Ab/", size))), 100, "a name of ASCII");
        LinearWork.Holds(
            size => () => Assert.Equal((true, true), UnicodeFolding.Bounded(string.Concat(Enumerable.Repeat("\u00C9\u0316\u0301\u1F80\u00DF\u200C", size)) + "x")),
            100,
            "text weighed at its ends");

        static Action Keyed(string name) => () => Assert.NotEmpty(UnicodeFolding.Key(name));
    }
}
