using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A log answered raw is read on from where the last reading ended, by a cursor its reader keeps: whole lines alone, none
/// twice, and never a log made again since taken for the one read.
/// </summary>
public sealed class LogReadOnTests
{
    /// <summary>
    /// Each reading gives the whole lines after the cursor it is handed and the cursor the next goes on from; half a line is
    /// given once it is whole, and a reading that finds nothing new answers the same cursor.
    /// </summary>
    [Fact]
    public void EachReading_GoesOnFromTheLast_GivingEachWholeLineOnce()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var log = temp.WriteFile("a.log", "one\ntwo\nthr");

        var first = LogReadOn.Read(files, log);
        var nothing = LogReadOn.Read(files, log, first.Next);

        File.AppendAllText(log, "ee\n\nfive\n");

        var then = LogReadOn.Read(files, log, nothing.Next);

        Assert.Equal(["one", "two"], first.Lines);
        Assert.Equal((1, false), (first.First, first.More));
        Assert.Empty(nothing.Lines);
        Assert.Equal((3, first.Next, false), (nothing.First, nothing.Next, nothing.More));
        Assert.Equal(["three", "", "five"], then.Lines);
        Assert.Equal(3, then.First);
        Assert.Matches("^[A-Za-z0-9._-]+$", then.Next);
        Assert.Equal("0", LogReadOn.Read(files, temp.WriteFile("empty.log")).Next);
    }

    /// <summary>A reading asked for so many lines gives no more, says whether the log holds another, and the next begins at it.</summary>
    [Fact]
    public void AReadingAskedForSoManyLines_SaysWhetherThereAreMore()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var log = temp.WriteFile("a.log", "one\ntwo\nthree\nfour\n");

        var first = LogReadOn.Read(files, log, lines: 3);
        var rest = LogReadOn.Read(files, log, first.Next, lines: 1);

        Assert.Equal(["one", "two", "three"], first.Lines);
        Assert.True(first.More);
        Assert.Equal(["four"], rest.Lines);
        Assert.Equal((4, false), (rest.First, rest.More));
        Assert.Equal(LogReadOn.Read(files, log).Next, rest.Next);
    }

    /// <summary>
    /// A log cut, made again with other lines, or made again under an id of its own since the cursor was given is refused, and
    /// nothing of it read as the rest of the one read.
    /// </summary>
    [Theory]
    [InlineData("one\n", null, "holds 4 bytes, and its lines are said to go to byte 8: something cut it. Nothing is read on from there: read it from its start.")]
    [InlineData("six\nten\nmore\n", null, "is not the one read there: something other than its writer made it again. Nothing is read on from there: read it from its start.")]
    [InlineData("one\ntwo\nmore\n", "another", "is another log than the one read to byte 8: it was made again since. Nothing is read on from there: read it from its start.")]
    public void ALogMadeAgainSinceTheCursor_IsRefused(string now, string? id, string why)
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var log = temp.WriteFile("a.log", "one\ntwo\n");
        var first = LogReadOn.Read(files, log, ask: () => new LogId("first"));

        temp.WriteFile("a.log", now);

        var refused = Assert.Throws<HarnessException>(() => LogReadOn.Read(files, log, first.Next, ask: () => new LogId(id ?? "first")));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.EndsWith(why, refused.Message, StringComparison.Ordinal);
        Assert.Contains(log, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A text that is no cursor this tool wrote - none of its shape, or another spelling of one - is a usage error, whatever the log.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("8")]
    [InlineData("8.2.4.short.")]
    [InlineData("4.1.4.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA.")]
    [InlineData("08.2.4.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA.")]
    [InlineData("-8.2.4.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA.")]
    public void ATextThatIsNoCursor_IsAUsageError(string from)
    {
        using var temp = new TempDirectory();
        var log = temp.WriteFile("a.log", "one\ntwo\n");

        var refused = Assert.Throws<HarnessException>(() => LogReadOn.Read(new HarnessFactory().FileSystem, log, from));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal($"'{from}' is no place to read on from: give the 'next' an earlier reading of the same log answered.", refused.Message);
    }

    /// <summary>A log that is not there is refused, named; one that cannot be read is in the code of that failure.</summary>
    [Fact]
    public void ALogThatIsNotThere_IsRefused_AndOneUnreadIsAFileFailure()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var gone = temp.Combine("gone.log");
        var held = temp.WriteFile("held.log", "one\n");

        var refused = Assert.Throws<HarnessException>(() => LogReadOn.Read(files, gone));
        var unread = Assert.Throws<HarnessException>(() => LogReadOn.Read(new Unreadable(files), held));

        Assert.Equal((HarnessExit.Refused, $"There is no '{gone}'."), (refused.ExitCode, refused.Message));
        Assert.Equal((HarnessExit.FileFailed, $"'{held}' could not be read: the disk failed."), (unread.ExitCode, unread.Message));
    }

    /// <summary>
    /// What a reading costs is what it reads: from a cursor, the one line before it and the lines after it, however long the log
    /// before them.
    /// </summary>
    [Theory]
    [InlineData(1_000)]
    [InlineData(20_000)]
    public void AReadingFromACursor_ReadsNothingBeforeTheLineThatEndsThere(int before)
    {
        using var temp = new TempDirectory();
        var files = new BytesRead(new HarnessFactory().FileSystem);
        var log = temp.WriteFile("a.log", string.Concat(Enumerable.Repeat("a line of the log\n", before)));
        var next = LogReadOn.Read(files, log).Next;

        File.AppendAllText(log, "the next\n");
        files.Count = 0;

        Assert.Equal(["the next"], LogReadOn.Read(files, log, next).Lines);
        Assert.Equal("a line of the log\n".Length + "the next\n".Length, files.Count);
    }

    private sealed class Unreadable(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => throw new IOException("the disk failed");
    }

    /// <summary>The file system, counting the bytes read of every file.</summary>
    internal sealed class BytesRead(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public long Count { get; set; }

        public override Stream OpenRead(string path) => new Counting(base.OpenRead(path), this);

        /// <summary>Where the file counted stands: an agent's read is decided again by that.</summary>
        public override string FinalPathOf(Stream opened) => base.FinalPathOf(opened is Counting counting ? counting.Inner : opened);

        private sealed class Counting(Stream stream, BytesRead files) : Stream
        {
            internal Stream Inner => stream;

            public override bool CanRead => true;

            public override bool CanSeek => true;

            public override bool CanWrite => false;

            public override long Length => stream.Length;

            public override long Position { get => stream.Position; set => stream.Position = value; }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

            public override int Read(Span<byte> buffer)
            {
                var read = stream.Read(buffer);

                files.Count += read;

                return read;
            }

            public override long Seek(long offset, SeekOrigin origin) => stream.Seek(offset, origin);

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    stream.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
