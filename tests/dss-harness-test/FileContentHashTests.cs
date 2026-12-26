using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>What a file or a stream holds is hashed by one implementation, read a block at a time.</summary>
public sealed class FileContentHashTests
{
    /// <summary>SHA-256 of no bytes.</summary>
    private const string OfNothing = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    /// <summary>SHA-256 of the three bytes <c>abc</c>.</summary>
    private const string OfAbc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    /// <summary>
    /// A stream is hashed from where it stands to its end, as its bytes in hand hash: a stream that gives a little at a
    /// time and cannot seek is read to its end over three megabytes, a stream partly read is hashed from where it was
    /// left, and each is left at its end and open, since its caller owns it.
    /// </summary>
    [Fact]
    public async Task AStream_HashesAsItsBytesDo()
    {
        var bytes = new byte[(3 << 20) + 17];
        new Random(20261119).NextBytes(bytes);

        using var trickle = new Trickle(bytes, start: 100, most: 1000);
        using var partlyRead = new MemoryStream(Encoding.ASCII.GetBytes("xyzabc")) { Position = 3 };
        using var empty = new MemoryStream();

        Assert.Equal(FileContentHash.Of(bytes.AsSpan(100)), await FileContentHash.OfStreamAsync(trickle, TestContext.Current.CancellationToken));
        Assert.Equal(OfAbc, await FileContentHash.OfStreamAsync(partlyRead, TestContext.Current.CancellationToken));
        Assert.Equal(OfNothing, await FileContentHash.OfStreamAsync(empty, TestContext.Current.CancellationToken));
        Assert.Equal(0, trickle.Left);
        Assert.Equal((6L, true), (partlyRead.Position, partlyRead.CanRead));
    }

    /// <summary>
    /// What is read through the hash, or written through it, is given on byte for byte and hashed as it passes, a stream that gives a little at a time
    /// among them, and the stream it stands before is left open. Red where a byte is given on unhashed, or hashed and not given on.
    /// </summary>
    [Fact]
    public void AStreamReadOrWrittenThroughAHash_IsGivenOnWhole_AndHashedAsItPasses()
    {
        var bytes = new byte[100_003];
        new Random(20261225).NextBytes(bytes);
        using var trickle = new Trickle(bytes, start: 0, most: 1000);
        using var read = new MemoryStream();
        using var written = new MemoryStream();
        using var ofRead = FileContentHash.Running();
        using var ofWritten = FileContentHash.Running();

        using (var through = FileContentHash.Through(trickle, ofRead))
        {
            through.CopyTo(read);
        }

        using (var through = FileContentHash.Through(written, ofWritten))
        {
            through.Write(bytes, 0, 7);
            through.Write(bytes.AsSpan(7));
        }

        Assert.Equal(bytes, read.ToArray());
        Assert.Equal(bytes, written.ToArray());
        Assert.Equal((FileContentHash.Of(bytes), FileContentHash.Of(bytes)), (ofRead.Content(), ofWritten.Content()));
        Assert.Equal((true, true), (trickle.CanRead, written.CanWrite));
    }

    /// <summary>
    /// A digest's shape is known in one place: a hash this gives is spelt as one, and so is a message's id past its prefix -
    /// a text a character short or long, in capitals, or holding a character no lowercase hex digit is, is not. Red where
    /// the owner's check or a message's id's takes another length or alphabet than a hash's (FileContentHash.Spells,
    /// StoredStream.NamesAMessage); a reader that spells the same shape again is the architecture row's
    /// (ArchitectureTests.TheShapeOfADigest_IsSpeltByItsOneOwner_AndEachReaderAsksIt).
    /// </summary>
    [Fact]
    public void ADigestsShape_IsSpeltByItsOwner_AndAMessagesIdAsksIt()
    {
        var digest = FileContentHash.OfText("a text");

        Assert.True(FileContentHash.Spells(digest));
        Assert.True(DssHarness.Core.Agents.StoredStream.NamesAMessage(DssHarness.Core.Agents.StoredStream.MessageId("a text")));
        Assert.Equal(
            [false, false, false, false, false],
            new[] { digest[1..], digest + "0", digest.ToUpperInvariant(), digest[..^1] + "g", string.Empty }.Select(text => FileContentHash.Spells(text)));
        Assert.Equal(
            [false, false, false],
            new[] { digest, "call-" + digest, DssHarness.Core.Agents.StoredStream.MessagePrefix + digest[1..] }.Select(DssHarness.Core.Agents.StoredStream.NamesAMessage));
    }

    /// <summary>
    /// A digest within a text is found by the pattern of the shape's one owner (FileContentHash.Pattern), which takes what
    /// the owner spells as a digest and nothing else - a text a character short or long, in capitals, or holding a
    /// character no lowercase hex digit is - and a report's digest is found by a pattern built on it, each half the
    /// owner's: what ReportDigest.Of reads as one, and no more. Red where the pattern takes another alphabet or length than
    /// the owner's check (FileContentHash.Pattern), or a report's digest's pattern finds another shape than ReportDigest.Of
    /// reads; a pattern that spells the same shape again apart from its owner is the architecture row's
    /// (ArchitectureTests.TheShapeOfADigest_IsSpeltByItsOneOwner_AndEachReaderAsksIt).
    /// </summary>
    [Fact]
    public void ADigestsPattern_FindsWhatItsOwnerSpells_AndAReportsDigestIsFoundByIt()
    {
        var digest = FileContentHash.OfText("a text");
        var whole = DssHarness.Core.Text.LinearRegex.Compile($"^(?:{FileContentHash.Pattern})$");
        string[] texts = [digest, digest[1..], digest + "0", digest.ToUpperInvariant(), digest[..^1] + "g", string.Empty];

        Assert.Equal([true, false, false, false, false, false], texts.Select(text => whole.IsMatch(text)));
        Assert.Equal(texts.Select(text => FileContentHash.Spells(text)), texts.Select(text => whole.IsMatch(text)));

        var report = DssHarness.Core.Text.LinearRegex.Compile($"^(?:{DssHarness.Core.Build.ReportDigest.Pattern})$");
        var said = $"{DssHarness.Core.Build.ReportDigest.Mark}{DssHarness.Core.Build.ReportDigest.WholeKind}{digest}.{digest}";
        string[] values = [said, said.ToUpperInvariant(), said[..^1], $"{said}0", said.Replace(".", "-", StringComparison.Ordinal)];

        Assert.Equal([true, false, false, false, false], values.Select(value => report.IsMatch(value)));
        Assert.Equal(values.Select(value => DssHarness.Core.Build.ReportDigest.Of(value) is not null), values.Select(value => report.IsMatch(value)));
    }

    /// <summary>
    /// A digest's first digits are told by the shape's one owner (FileContentHash.SpellsPrefix): one to a whole digest's
    /// length of its lower-case digits, and nothing else - no empty text, nothing longer than a digest, no capital, no
    /// character no digest holds - and found within a text by the owner's prefix pattern (FileContentHash.PrefixPattern)
    /// exactly where the owner tells them; and a temporary's name made of what a put is ends in its digest's first eight.
    /// Red where the prefix check or its pattern takes another length or alphabet than a digest's, or a temporary's digits
    /// are not the first eight of the digest of what the put is; a reader that spells the same digits again apart from
    /// their owner is the architecture row's (ArchitectureTests.TheShapeOfADigest_IsSpeltByItsOneOwner_AndEachReaderAsksIt).
    /// </summary>
    [Fact]
    public void ADigestsFirstDigits_AreToldByItsOwner_AndFoundByItsPrefixPattern()
    {
        var digest = FileContentHash.OfText("a text");
        var prefix = DssHarness.Core.Text.LinearRegex.Compile($"^(?:{FileContentHash.PrefixPattern})$");
        string[] texts = ["0", "abcdef", digest, digest + "0", string.Empty, "ABCDEF", "abcdeg"];

        Assert.Equal([true, true, true, false, false, false, false], texts.Select(text => FileContentHash.SpellsPrefix(text)));
        Assert.Equal(texts.Select(text => FileContentHash.SpellsPrefix(text)), texts.Select(text => prefix.IsMatch(text)));

        var seed = "a put"u8.ToArray();
        var temporary = TemporaryBeside.For("file.json", seed);

        Assert.Equal("file.json.tmp-" + FileContentHash.Of(seed)[..8], temporary);
        Assert.True(TemporaryBeside.Is(temporary));
        Assert.True(TemporaryBeside.Is(TemporaryBeside.For("file.json")));
        Assert.False(TemporaryBeside.Is("file.json.tmp-ABCDEF01"));
    }

    /// <summary>
    /// A digest in capitals - a lock's name - is made and told by the digest's one owner: the digest's own characters in
    /// capitals, as many as a digest holds, and nothing else - no lower-case letter, no other length, no character no digest
    /// holds - and a text that is no digest is never put in capitals as one. Red where either takes another length or
    /// alphabet than a digest's, or the two disagree; a reader that spells the shape again apart from its owner is the
    /// architecture row's (ArchitectureTests.TheShapeOfADigest_IsSpeltByItsOneOwner_AndEachReaderAsksIt).
    /// </summary>
    [Fact]
    public void ADigestInCapitals_IsMadeAndToldByItsOwner()
    {
        var digest = FileContentHash.OfText("a place");
        var capitals = FileContentHash.InCapitals(digest);
        string[] texts = [capitals, digest, capitals[1..], capitals + "0", string.Empty, capitals[..^1] + "G", capitals[..^1] + "a"];

        Assert.Equal(digest.ToUpperInvariant(), capitals);
        Assert.Equal([true, false, false, false, false, false, false], texts.Select(text => FileContentHash.SpellsInCapitals(text)));
        Assert.Equal(
            "'ABCDEF' is not spelt as a digest. (Parameter 'digest')",
            Assert.Throws<ArgumentException>(() => FileContentHash.InCapitals("ABCDEF")).Message);
    }

    /// <summary>
    /// A digest is spelt from its bytes by its owner alone, and cut to its first half there alone: the half its first
    /// HalfLength characters, of a digest only; the spelling of a digest's bytes the digest it gives, of its bytes only - so a
    /// name kept short (a lock's, a resolver's record's) and a sum of digests are spelt as every digest is.
    /// </summary>
    [Fact]
    public void ADigestIsSpeltAndHalvedByItsOwner()
    {
        var digest = FileContentHash.OfText("a project");
        var bytes = System.Text.Encoding.UTF8.GetBytes("a project");

        Assert.Equal(digest[..FileContentHash.HalfLength], FileContentHash.HalfOf(digest));
        Assert.Equal(32, FileContentHash.HalfLength);
        Assert.Equal(digest, FileContentHash.Spelt(FileContentHash.BytesOf(bytes)));
        Assert.Equal(
            "'ABCDEF' is not spelt as a digest. (Parameter 'digest')",
            Assert.Throws<ArgumentException>(() => FileContentHash.HalfOf("ABCDEF")).Message);
        Assert.Equal(
            "A hash is 32 bytes, not 31. (Parameter 'hash')",
            Assert.Throws<ArgumentException>(() => FileContentHash.Spelt(new byte[31])).Message);
    }

    /// <summary>
    /// A stream read without waiting is hashed as the same stream read with waiting is: from where it stands to its end, a
    /// stream that gives a little at a time and cannot seek read to its end over three megabytes, and each left at its end
    /// and open.
    /// </summary>
    [Fact]
    public void AStreamReadWithoutWaiting_HashesAsItsBytesDo()
    {
        var bytes = new byte[(3 << 20) + 17];
        new Random(20261205).NextBytes(bytes);

        using var trickle = new Trickle(bytes, start: 100, most: 1000);
        using var partlyRead = new MemoryStream(Encoding.ASCII.GetBytes("xyzabc")) { Position = 3 };
        using var empty = new MemoryStream();

        Assert.Equal(FileContentHash.Of(bytes.AsSpan(100)), FileContentHash.OfStream(trickle));
        Assert.Equal(OfAbc, FileContentHash.OfStream(partlyRead));
        Assert.Equal(OfNothing, FileContentHash.OfStream(empty));
        Assert.Equal(0, trickle.Left);
        Assert.Equal((6L, true), (partlyRead.Position, partlyRead.CanRead));
    }

    /// <summary>A file is hashed as the stream of its bytes is, with its length beside it.</summary>
    [Fact]
    public async Task AFile_HashesAsItsStreamDoes()
    {
        using var directory = new TempDirectory();
        var file = directory.WriteFile("abc.txt", "abc");

        Assert.Equal(
            new FileContent(3, OfAbc),
            await FileContentHash.OfAsync(new PhysicalFileSystem(FilePermissionsFactory.Create()), file, TestContext.Current.CancellationToken));
    }

    /// <summary>A stream that cannot seek and gives at most a few bytes a read, from a start within its bytes.</summary>
    private sealed class Trickle(byte[] bytes, int start, int most) : Stream
    {
        private int _at = start;

        /// <summary>How many bytes are still to be read.</summary>
        public int Left => bytes.Length - _at;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var given = Math.Min(Math.Min(buffer.Length, most), Left);
            bytes.AsSpan(_at, given).CopyTo(buffer);
            _at += given;
            return given;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
