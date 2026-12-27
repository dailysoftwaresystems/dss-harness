using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>A qualified name is the text its parts write, however it was made, and nothing is written beside that text to tell so.</summary>
public sealed class QualifiedNameTests
{
    /// <summary>
    /// A name's whole text is its parts in order, the text it begins with first - the nearest name's before that of the ones before it -, empty
    /// parts among them; and one of a single part is that very text. Red where a part or a beginning is put out of its place.
    /// </summary>
    [Fact]
    public void AWholeName_IsItsPartsInOrder_WhatItBeginsWithFirst()
    {
        const string Alone = "Alone";
        var type = QualifiedName.Of("Shop").Under("Cart");

        Assert.Same(Alone, QualifiedName.Of(Alone).Whole());
        Assert.Equal(string.Empty, QualifiedName.Of(string.Empty).Whole());
        Assert.Equal("Shop.Cart", type.Whole());
        Assert.Equal("Shop.Cart.Add(int)", type.Under("Add").Under("(int)", "").Whole());
        Assert.Equal("Shop.Cart", type.Under(string.Empty, "").Whole());
        Assert.Equal("csharp:Shop.Cart", type.Prepend("csharp:").Whole());
        Assert.Equal("csharp:Shop.Cart.Add", type.Prepend("csharp:").Under("Add").Whole());
        Assert.Equal("b:a:Shop.Cart", type.Prepend("a:").Prepend("b:").Whole());
        Assert.Equal("b:a:Shop.Cart.Add", type.Prepend("a:").Under("Add").Prepend("b:").Whole());
        Assert.Equal(("b:a:Shop.Cart.Add".Length, "b:a:Shop.Cart.Add"), (type.Prepend("a:").Under("Add").Prepend("b:").Length, $"{type.Prepend("a:").Under("Add").Prepend("b:")}"));
    }

    /// <summary>
    /// A name is another where both write one text, whatever their parts, and where a character of it differs in any part they are not; and it is, or begins with,
    /// a text by the same rule. Red where a part is held to another's place, or where names of other parts are never the same.
    /// </summary>
    [Fact]
    public void ANameIsAnother_ByItsTextAlone_WhereverItsPartsPart()
    {
        QualifiedName[] alike =
        [
            QualifiedName.Of("csharp:Shop.Cart.Add"),
            QualifiedName.Of("Shop").Under("Cart").Under("Add").Prepend("csharp:"),
            QualifiedName.Of("Shop").Prepend("csharp:").Under("Cart").Under("Add"),
            QualifiedName.Of("Shop.Cart").Prepend("csharp:").Under("Add"),
            QualifiedName.Of("csharp:Shop").Under("Cart.Add"),
            QualifiedName.Of("Shop").Under("Cart").Under("Add").Prepend("sharp:").Prepend("c"),
        ];

        foreach (var one in alike)
        {
            Assert.All(alike, other => Assert.True(one.Equals(other) && one.GetHashCode() == other.GetHashCode(), $"{one} is made otherwise than {other}"));
            Assert.True(one.Is("csharp:Shop.Cart.Add"));
            Assert.True(one.StartsWith(string.Empty));

            for (var at = 0; at < one.Length; at++)
            {
                var otherwise = string.Concat("csharp:Shop.Cart.Add".AsSpan(0, at), "#", "csharp:Shop.Cart.Add".AsSpan(at + 1));

                Assert.False(one.Is(otherwise));
                Assert.False(one.Equals(QualifiedName.Of(otherwise)));
                Assert.True(one.StartsWith("csharp:Shop.Cart.Add"[..at]));
                Assert.False(one.StartsWith(otherwise[..(at + 1)]));
            }

            Assert.False(one.Is("csharp:Shop.Cart.Ad"));
            Assert.False(one.StartsWith("csharp:Shop.Cart.Adds"));
        }
    }

    /// <summary>
    /// Of the memory a whole name takes, its text is all: a name of many parts, told whole, told whether it is a text or equal to one made of the same parts,
    /// takes no more than its texts do. Red where the parts are gathered in lists before they are written.
    /// </summary>
    [Fact]
    public void AWholeName_TakesTheMemoryOfItsTextAlone_AndAComparisonNone()
    {
        var (one, other) = (Deep(), Deep());
        var text = one.Whole();
        _ = (one.Equals(other), one.Is(text), one.StartsWith(text));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var same = one.Equals(other) && one.Is(text) && one.StartsWith(text);
        var compared = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        var again = one.Whole();
        var written = GC.GetAllocatedBytesForCurrentThread() - before;

        // A string: its header, its length, its characters and the one that ends it, to the next eight bytes.
        Assert.Equal((true, 0L, text), (same, compared, again));
        Assert.Equal((IntPtr.Size + IntPtr.Size + sizeof(int) + (2 * (text.Length + 1)) + 7) / 8 * 8, written);

        static QualifiedName Deep() => Enumerable.Range(0, 50).Aggregate(QualifiedName.Of("Shop"), (name, at) => name.Under($"T{at}")).Prepend("csharp:");
    }
}
