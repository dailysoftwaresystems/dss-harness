using System.Numerics;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>The key of a slice of a text (<see cref="TextSlice"/>), and the hash of it its text's prefixes make (<see cref="TextSlices"/>).</summary>
public sealed class TextSliceTests
{
    /// <summary>
    /// The texts known to meet one another's hash modulo 2^64 - the Thue-Morse text of 2^11 characters and its complement,
    /// for every odd base; two texts that differ only 64 characters before their ends, for every even one - hash apart, so an
    /// index of such texts never compares each key with each.
    /// </summary>
    [Fact]
    public void TextsThatMeetModuloTwoToThe64_HashApart()
    {
        var morse = string.Concat(Enumerable.Range(0, 1 << 11).Select(at => BitOperations.PopCount((uint)at) % 2 == 0 ? 'a' : 'b'));
        var complement = string.Concat(morse.Select(character => character == 'a' ? 'b' : 'a'));
        var tail = new string('c', 64);

        Assert.Equal(
            (false, false),
            (TextSlice.Of(morse).GetHashCode() == TextSlice.Of(complement).GetHashCode(), TextSlice.Of($"a{tail}").GetHashCode() == TextSlice.Of($"b{tail}").GetHashCode()));
    }

    /// <summary>
    /// A slice's key is its characters wherever they stand: equal to the same characters sliced from another text and to the
    /// whole of a text of them, and its hash with them; never equal to other characters of its length; and a text of NULs
    /// hashes apart from one a character shorter.
    /// </summary>
    [Fact]
    public void ASlice_IsItsCharacters_WhereverTheyStand()
    {
        var slices = new TextSlices("pkg.tests.Cart.test_adds");
        var other = new TextSlices("tests.Cart.test_adds.more");

        Assert.Equal(
            (true, true, true, false, false),
            (
                slices.Slice(4, 24) == other.Slice(0, 20),
                slices.Slice(4, 24) == TextSlice.Of("tests.Cart.test_adds"),
                slices.Slice(4, 24).GetHashCode() == TextSlice.Of("tests.Cart.test_adds").GetHashCode(),
                slices.Slice(4, 24) == TextSlice.Of("tests.Cart.test_addz"),
                TextSlice.Of("\0\0").GetHashCode() == TextSlice.Of("\0").GetHashCode()));
    }
}
