using System.Buffers.Binary;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The digest of a set made of no order: the sum, modulo 2^256, of each member's SHA-256 - so it is the same in whatever
/// order the members are put in, and a member put in or taken out moves it by one step, whatever else the set holds. The
/// one owner of that sum: a manifest's digest (<see cref="CodeGraphEntrySum"/>) and what tells one round of a link's bases
/// from another (<see cref="CodeGraphLinker.BasesFound"/>) are made of it.
/// </summary>
/// <param name="Low">Its low 128 bits.</param>
/// <param name="High">Its high 128 bits.</param>
internal readonly record struct OrderFreeSum(UInt128 Low, UInt128 High)
{
    /// <summary>How many bytes each half of the sum is: a <see cref="UInt128"/>'s, 128 bits.</summary>
    private const int HalfBytes = 128 / 8;

    /// <summary>This sum with the member whose SHA-256 is <paramref name="digest"/> put in.</summary>
    /// <param name="digest">The member's SHA-256: 32 bytes.</param>
    public OrderFreeSum Plus(ReadOnlySpan<byte> digest)
    {
        var (low, high) = Halves(digest);
        var sumLow = unchecked(Low + low);
        return new(sumLow, unchecked(High + high + (sumLow < Low ? UInt128.One : UInt128.Zero)));
    }

    /// <summary>This sum with the member whose SHA-256 is <paramref name="digest"/> taken out: one it holds.</summary>
    /// <param name="digest">The member's SHA-256: 32 bytes.</param>
    public OrderFreeSum Minus(ReadOnlySpan<byte> digest)
    {
        var (low, high) = Halves(digest);
        return new(unchecked(Low - low), unchecked(High - high - (Low < low ? UInt128.One : UInt128.Zero)));
    }

    /// <summary>This sum with the member <paramref name="text"/> - its UTF-8 bytes digested - put in.</summary>
    public OrderFreeSum Plus(string text) => Plus(DigestOf(text));

    /// <summary>This sum with the member <paramref name="text"/> taken out: one it holds.</summary>
    public OrderFreeSum Minus(string text) => Minus(DigestOf(text));

    /// <summary>The sum spelt as a digest is (<see cref="FileContentHash.Spelt"/>), its highest first.</summary>
    public override string ToString()
    {
        Span<byte> bytes = stackalloc byte[FileContentHash.ByteLength];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, High);
        BinaryPrimitives.WriteUInt128BigEndian(bytes[HalfBytes..], Low);
        return FileContentHash.Spelt(bytes);
    }

    /// <summary>The SHA-256 of <paramref name="text"/>'s UTF-8 bytes.</summary>
    private static byte[] DigestOf(string text) => FileContentHash.BytesOf(Encoding.UTF8.GetBytes(text));

    /// <summary>A SHA-256 as two halves of 128 bits: its last <see cref="HalfBytes"/> bytes the low, its first the high.</summary>
    private static (UInt128 Low, UInt128 High) Halves(ReadOnlySpan<byte> digest)
        => (BinaryPrimitives.ReadUInt128BigEndian(digest[HalfBytes..]), BinaryPrimitives.ReadUInt128BigEndian(digest[..HalfBytes]));
}
