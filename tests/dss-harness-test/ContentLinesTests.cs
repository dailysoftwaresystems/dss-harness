using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>What a file holds by its lines, byte for byte: told equal or not however long a line is, and no text told of bytes that are none.</summary>
public sealed class ContentLinesTests
{
    /// <summary>
    /// Two lines are the same where every byte of them is, the line feed that ends each with the rest: a carriage return
    /// before it is a byte of its line, and so is a last line's missing feed. Nothing is a line of an empty file.
    /// </summary>
    [Fact]
    public void ALine_IsItsBytes_WithTheLineFeedThatEndsIt()
    {
        var lines = Of("one\ntwo\r\none\n\ntwo\n\r\ntwo\r\n").Lines!;

        Assert.Equal(7, lines.Count);
        Assert.Equal(5, lines.Distinct().Count());
        Assert.Equal((lines[0], lines[1]), (lines[2], lines[6]));
        Assert.Equal(lines.Take(1), Of("one\n").Lines);
        Assert.NotEqual(lines.Take(1), Of("one").Lines);
        Assert.Equal(Of("a\nb").Lines![0], Of("a\n").Lines!.Single());
        Assert.Empty(Of(string.Empty).Lines!);
    }

    /// <summary>
    /// A file is read once, a block at a time, and what it holds is the same wherever its blocks end: its digest is that of
    /// all of it, and its lines are told apart by their last byte however many blocks each spans.
    /// </summary>
    [Fact]
    public void AFilesLines_AreTheSame_WhereverItsBlocksEnd()
    {
        var long1 = new string('a', 200_000);
        var text = $"short\n{long1}b\n{long1}c\n{long1}b\nno end";
        var bytes = Encoding.UTF8.GetBytes(text);
        var whole = Of(text);

        Assert.Equal(FileContentHash.Of(bytes), whole.Content);
        Assert.Equal(5, whole.Lines!.Count);
        Assert.Equal(4, whole.Lines.Distinct().Count());
        Assert.Equal(whole.Lines[1], whole.Lines[3]);

        foreach (var block in new[] { 1000, 4096, 65_537 })
        {
            using var read = new InBlocks(bytes, block);
            var held = ContentLines.Of(read, TestContext.Current.CancellationToken);

            Assert.Equal((whole.Content, 0), (held.Content, held.Lines!.Except(whole.Lines).Count()));
            Assert.Equal(whole.Lines, held.Lines);
        }
    }

    /// <summary>Bytes with a NUL among them, wherever it stands, are no text in lines: they have a digest and no lines.</summary>
    /// <param name="text">What the file holds.</param>
    [Theory]
    [InlineData("\0")]
    [InlineData("one\ntwo\0\n")]
    [InlineData("\0one\ntwo\n")]
    public void BytesWithANul_HaveNoLines(string text)
    {
        var held = Of(text);

        Assert.Equal((FileContentHash.Of(Encoding.UTF8.GetBytes(text)), true), (held.Content, held.Lines is null));

        // However far from its start.
        Assert.Null(Of(new string('a', 100_000) + "\n" + text).Lines);
    }

    private static ContentLines Of(string text)
    {
        using var read = new MemoryStream(Encoding.UTF8.GetBytes(text));

        return ContentLines.Of(read, TestContext.Current.CancellationToken);
    }

    /// <summary>A file that gives at most <paramref name="most"/> bytes at each read.</summary>
    private sealed class InBlocks(byte[] bytes, int most) : MemoryStream(bytes)
    {
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, most)]);

        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, most));
    }
}
