using System.Buffers.Binary;
using System.Text;
using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>What an object's table of symbols says (<see cref="ObjectSymbols"/>): a real build's are read by <c>TestAffected_OfHowABuildIsMade_RunsWhatTheBuildSaysItChanges</c>.</summary>
public sealed class ObjectSymbolsTests
{
    /// <summary>A small object of COFF's: a name it gives, one it needs, one of its own, and one it tells the linker to take in.</summary>
    [Fact]
    public void AnObject_SaysWhatItGivesAndNeeds()
    {
        var held = Coff();
        var symbols = ObjectSymbols.Of(held)!;

        Assert.Equal(["gives"], symbols.Defines);
        Assert.Equal(["kept", "needs"], symbols.Needs.Order(StringComparer.Ordinal));
        Assert.Null(ObjectSymbols.Of(held.AsSpan(0, held.Length - 30)));
    }

    /// <summary>A library this build does not make takes what its objects take, its own tables passed over; one with a member that cannot be read says nothing.</summary>
    [Fact]
    public void ALibrary_TakesWhatItsObjectsTake()
    {
        var library = Library(Coff());

        Assert.Equal(["kept", "needs"], ObjectSymbols.NeedsOf(library)!.Order(StringComparer.Ordinal));
        Assert.Null(ObjectSymbols.NeedsOf([.. library, .. Member("b.o/", [1, 2, 3])]));
    }

    /// <summary>An archive of <paramref name="held"/>.</summary>
    internal static byte[] Library(byte[] held) => [.. "!<arch>\n"u8, .. Member("/", [1, 2, 3]), .. Member("a.o/", held)];

    private static byte[] Member(string name, byte[] held) => [.. Encoding.ASCII.GetBytes($"{name,-48}{held.Length,-10}`\n"), .. held, .. held.Length % 2 == 1 ? "\n"u8.ToArray() : []];

    /// <summary>An object of COFF's that gives one name, needs another, holds one of its own and tells the linker to take in a fourth.</summary>
    internal static byte[] Coff(string gives = "gives", string needs = "needs")
    {
        var said = "/DEFAULTLIB:c /INCLUDE:kept "u8.ToArray();
        var names = new List<byte>([0, 0, 0, 0]);
        var held = new byte[20 + 40 + said.Length + (3 * 18)];
        BinaryPrimitives.WriteUInt16LittleEndian(held, 0x8664);
        BinaryPrimitives.WriteUInt16LittleEndian(held.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(held.AsSpan(8), (uint)(60 + said.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(held.AsSpan(12), 3);
        ".drectve"u8.CopyTo(held.AsSpan(20));
        BinaryPrimitives.WriteUInt32LittleEndian(held.AsSpan(36), (uint)said.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(held.AsSpan(40), 60);
        said.CopyTo(held.AsSpan(60));
        Symbol(0, gives, section: 1, storage: 2);
        Symbol(1, needs, section: 0, storage: 2);
        Symbol(2, "own", section: 1, storage: 3);

        BinaryPrimitives.WriteInt32LittleEndian(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(names), names.Count);
        return [.. held, .. names];

        void Symbol(int at, string name, short section, byte storage)
        {
            var symbol = held.AsSpan(60 + said.Length + (at * 18), 18);
            // One of more than eight letters stands in the table that follows.
            if (name.Length > 8)
            {
                BinaryPrimitives.WriteInt32LittleEndian(symbol[4..], names.Count);
                names.AddRange([.. Encoding.ASCII.GetBytes(name), 0]);
            }
            else
            {
                Encoding.ASCII.GetBytes(name).CopyTo(symbol);
            }

            BinaryPrimitives.WriteInt16LittleEndian(symbol[12..], section);
            symbol[16] = storage;
        }
    }

    /// <summary>An object of COFF's that gcc made to be compiled as it is linked gives none of its names yet.</summary>
    [Fact]
    public void AnObjectCompiledAsItIsLinked_SaysNothing() => Assert.Null(ObjectSymbols.Of(Coff("__gnu_lto_slim")));

    /// <summary>What is of no form read here, or holds a compiler's own code, says nothing: whoever links it may take in any of it.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("BC\u00c0\u00de a compiler's own code")]
    [InlineData("\u007fELF")]
    [InlineData("\0\0\u00ff\u00ff\u0001\0 what is made as it is linked, of a form of the compiler's own, for as long as a header is")]
    public void WhatIsNoObject_SaysNothing(string held) => Assert.Null(ObjectSymbols.Of(Encoding.Latin1.GetBytes(held)));
}
