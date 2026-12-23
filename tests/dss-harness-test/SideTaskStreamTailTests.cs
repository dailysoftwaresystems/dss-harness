using System.Text;
using System.Text.Json;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// The side-task's stored stream read as it grows (<see cref="Working.StreamTail"/>): one that cannot seek held open and
/// read on, each byte once - what it gave past the fold's last whole line carried to the next fold, which reads only what
/// follows - and one that can seek read from the fold's place at each fold, so a torn tail cut and written past is followed.
/// </summary>
public sealed class SideTaskStreamTailTests
{
    private const string StreamFile = "stream.jsonl";

    /// <summary>
    /// A one-way stream whose read fails part way through - some bytes of a line taken, then a failure - is read on by the
    /// next fold from where it stands, the bytes the failed read took carried: every event folded once, none lost, and no
    /// byte read twice. Red where what a failed read took is dropped, or the stream let go and read again (StreamTail.Fold).
    /// </summary>
    [Fact]
    public void AOneWayStreamWhoseReadFailsOnce_FoldsEachEventOnce_ReadingNoByteTwice()
    {
        var files = new OneWayFiles();
        using var tail = new Working.StreamTail(files, StreamFile);
        files.Append(Line("first"), Line("second"));

        Assert.Equal(["first", "second"], Texts(tail.Fold()));

        files.Append(Line("third"));
        files.FailNextAfter = 5;

        Assert.Throws<IOException>(() => tail.Fold());

        files.Append(Line("fourth"));

        Assert.Equal(["first", "second", "third", "fourth"], Texts(tail.Fold()));
        Assert.Equal((1, files.Length), (files.Opens, files.Read));
    }

    /// <summary>
    /// A one-way stream every fold of which meets half a line - the rest of the line the fold before met, then half of the
    /// next - is opened once and each of its bytes read once, however many folds: n folds read the stream's bytes and no
    /// more, linear in them, every line folded once it ends. Red where a fold that met half a line lets the stream go and
    /// reads it again, or drops the half it carried (StreamTail.Fold).
    /// </summary>
    [Fact]
    public void AOneWayStreamMeetingHalfALineAtEveryFold_IsReadOnce_LinearInItsBytes()
    {
        LinearWork.Grows(
            folds =>
            {
                var files = new OneWayFiles();
                using var tail = new Working.StreamTail(files, StreamFile);
                var rest = string.Empty;

                for (var fold = 0; fold < folds; fold++)
                {
                    var line = Line($"line-{fold:D6}");
                    files.Append(rest, line[..(line.Length / 2)]);
                    rest = line[(line.Length / 2)..];

                    Assert.Equal(Enumerable.Range(0, fold).Select(each => $"line-{each:D6}"), Texts(tail.Fold()));
                }

                files.Append(rest);

                Assert.Equal(Enumerable.Range(0, folds).Select(each => $"line-{each:D6}"), Texts(tail.Fold()));
                Assert.Equal((1, files.Length), (files.Opens, files.Read));
                return files.Read;
            },
            10,
            "the bytes read of a one-way stream meeting half a line at every fold");
    }

    /// <summary>
    /// A one-way stream holding one line written across every fold - a long tool result streamed in pieces - looks through
    /// each of its bytes for a line's end once, however many folds the line is written across: what a fold looked through
    /// and found no end in is never looked through again, so the folds' work is linear in the line's bytes, the line folded
    /// once it ends. Red where a fold looks through the whole half line it carries again (StreamTail.Folded).
    /// </summary>
    [Fact]
    public void AOneWayStreamWhoseOneLineIsWrittenAcrossEveryFold_LooksThroughEachByteOnce_LinearInItsBytes()
    {
        LinearWork.Grows(
            folds =>
            {
                var files = new OneWayFiles();
                using var tail = new Working.StreamTail(files, StreamFile);
                var text = new string('a', folds * 10);
                var line = Line(text);
                var piece = line.Length / folds;

                for (var fold = 0; fold < folds - 1; fold++)
                {
                    files.Append(line.Substring(fold * piece, piece));

                    Assert.Empty(Texts(tail.Fold()));
                }

                files.Append(line[((folds - 1) * piece)..]);

                Assert.Equal([text], Texts(tail.Fold()));
                Assert.Equal((1, files.Length, files.Length), (files.Opens, files.Read, tail.LookedThrough));
                return tail.LookedThrough;
            },
            10,
            "the bytes looked through for a line's end of one line written across every fold");
    }

    /// <summary>
    /// A one-way stream whose every fold ends on a whole line is opened once and read on from where it stood: each byte
    /// read once. Red where a stream that cannot seek is let go after a fold that ended on a whole line (StreamTail.Fold).
    /// </summary>
    [Fact]
    public void AOneWayStreamOfWholeLines_IsOpenedOnce_EachByteReadOnce()
    {
        var files = new OneWayFiles();
        using var tail = new Working.StreamTail(files, StreamFile);

        for (var turn = 0; turn < 5; turn++)
        {
            files.Append(Line($"turn-{turn}"));
            tail.Fold();
        }

        Assert.Equal(Enumerable.Range(0, 5).Select(turn => $"turn-{turn}"), Texts(tail.Fold()));
        Assert.Equal((1, files.Length), (files.Opens, files.Read));
    }

    /// <summary>
    /// A stream that can seek, a fold of which read past its last whole line - a torn tail - which whoever opens the stream
    /// next cuts and writes past, as the stored stream's appending does (AppendLog.Open), is read from the fold's place by
    /// the next fold: the line written past the cut folded, the torn bytes never. Red where a stream that can seek carries
    /// what a fold read past its last whole line (StreamTail.Fold).
    /// </summary>
    [Fact]
    public void AStreamThatCanSeek_WhoseTornTailIsCutAndWrittenPast_FoldsTheLinesPastTheCut()
    {
        using var temp = new TempDirectory();
        var stream = temp.WriteFile(StreamFile, Line("first") + "{\"$type\":\"textDel");
        using var tail = new Working.StreamTail(new PhysicalFileSystem(FilePermissionsFactory.Create()), stream);

        Assert.Equal(["first"], Texts(tail.Fold()));

        File.WriteAllText(stream, Line("first") + Line("second"));

        Assert.Equal(["first", "second"], Texts(tail.Fold()));
    }

    /// <summary>
    /// The first fold of a stream that can seek folds its lines as it reads them, carrying no more than a line and a piece
    /// at once, however long the stream: never the stream whole. Red where the fold reads the stream to its end before it
    /// folds a line (StreamTail.ReadOn).
    /// </summary>
    [Fact]
    public void TheFirstFoldOfAStreamThatCanSeek_CarriesALineAndAPieceAtMost_HoweverLongTheStream()
    {
        foreach (var lines in new[] { 4000, 16000 })
        {
            using var temp = new TempDirectory();
            var stream = temp.WriteFile(StreamFile, string.Concat(Enumerable.Range(0, lines).Select(line => Line($"line {line:D6}"))));
            using var tail = new Working.StreamTail(new PhysicalFileSystem(FilePermissionsFactory.Create()), stream);

            Assert.Equal(lines, Texts(tail.Fold()).Count());

            // A piece of the fold's reading - a log's piece, 64 KiB - and what a line it cut left at the most, never the stream.
            var line = Encoding.UTF8.GetByteCount(Line("line 000000"));
            Assert.InRange(tail.CarriedAtMost, LogLines.Piece, LogLines.Piece + line);
            Assert.True(new FileInfo(stream).Length > 2 * (LogLines.Piece + line), "the stream is not long enough to tell");
        }
    }

    /// <summary>
    /// A stream that can seek, folded again and again under one id as it grows, reads each of its bytes once, and at each
    /// fold after the first the one line its place's mark names: what a chat of n folds reads is the stream's length and n - 1
    /// marked lines, never the stream again from its start at a fold. Red where the mark's start is not where its line
    /// begins, each fold then reading the stream from its start (StreamTail.FoldedUnder).
    /// </summary>
    [Fact]
    public void AStreamThatCanSeek_FoldedAgainAndAgain_ReadsItsLengthAndOneMarkedLineAFold()
    {
        foreach (var folds in new[] { 10, 100 })
        {
            using var temp = new TempDirectory();
            var stream = temp.WriteFile(StreamFile, string.Empty);
            var counted = new CountedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create()));
            using var tail = new Working.StreamTail(counted, stream);

            for (var fold = 0; fold < folds; fold++)
            {
                File.AppendAllText(stream, Line($"turn-{fold:D4}"));
                _ = tail.Fold();
            }

            var line = Encoding.UTF8.GetByteCount(Line("turn-0000"));
            Assert.Equal(Enumerable.Range(0, folds).Select(fold => $"turn-{fold:D4}"), Texts(tail.Fold()));
            Assert.Equal(((long)folds * line) + ((long)folds * line), counted.ReadFrom(Path.GetFileName(stream)));
        }
    }

    /// <summary>A line of the stream: a message of the person's, which the fold reads as an item of the conversation.</summary>
    private static string Line(string text) => JsonSerializer.Serialize<AgentEvent>(new MessageSent(text, AgentMessageKind.ChatMessage), JsonStateFile.LineOptions) + "\n";

    /// <summary>
    /// A stream that can seek is read on from the fold's place only where it is still the stream folded: one its owner made
    /// again - a new id beside it, its first line another of the same length, the line at the place the same bytes, and more
    /// after it - and one written again under the same id, longer, with other lines before the place, are each folded from
    /// their start. Red where the stream is told by its length alone (StreamTail.FoldedUnder).
    /// </summary>
    [Fact]
    public void AStreamThatCanSeek_MadeAgainOrWrittenAgainLonger_IsFoldedFromItsStart()
    {
        using var temp = new TempDirectory();
        var stream = temp.WriteFile(StreamFile, Line("first") + Line("second"));
        var id = temp.WriteFile(StoredStream.LogIdFileName, EntryLogHead.NewLog());
        using var tail = new Working.StreamTail(new PhysicalFileSystem(FilePermissionsFactory.Create()), stream);

        Assert.Equal(["first", "second"], Texts(tail.Fold()));

        File.WriteAllText(stream, Line("fresh") + Line("second") + Line("third"));
        File.WriteAllText(id, EntryLogHead.NewLog());

        Assert.Equal(["fresh", "second", "third"], Texts(tail.Fold()));

        File.WriteAllText(stream, Line("fresh!") + Line("second") + Line("third") + Line("fourth"));

        Assert.Equal(["fresh!", "second", "third", "fourth"], Texts(tail.Fold()));
    }

    /// <summary>The texts of the conversation's items as the fold stands, in order: each line folded, as it was written.</summary>
    private static string[] Texts(Working.ConversationFold fold)
        => [.. fold.Whole.Items().Items.Select(each => Assert.IsType<MessageSent>(each.Engine).Text)];

    /// <summary>
    /// A file system holding one stream in memory, whose reads go one way only: each open reads from the stream's start,
    /// sees what is appended after it, and fails where told to, part way through a read.
    /// </summary>
    private sealed class OneWayFiles() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        private readonly List<byte> _bytes = [];

        /// <summary>How many times the stream was opened.</summary>
        public int Opens { get; private set; }

        /// <summary>Every byte read of the stream so far.</summary>
        public long Read { get; private set; }

        /// <summary>The stream's length.</summary>
        public long Length => _bytes.Count;

        /// <summary>Where set, the next read hands this many bytes, and the one after it fails.</summary>
        public int? FailNextAfter { get; set; }

        public void Append(params string[] lines)
        {
            foreach (var line in lines)
            {
                _bytes.AddRange(Encoding.UTF8.GetBytes(line));
            }
        }

        public override bool FileExists(string path) => string.Equals(path, StreamFile, StringComparison.Ordinal) || base.FileExists(path);

        public override Stream OpenRead(string path)
        {
            if (!string.Equals(path, StreamFile, StringComparison.Ordinal))
            {
                return base.OpenRead(path);
            }

            Opens++;
            return new OneWay(this);
        }

        private sealed class OneWay(OneWayFiles files) : Stream
        {
            private int _at;
            private bool _failing;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_failing)
                {
                    _failing = false;
                    throw new IOException("the read failed part way");
                }

                if (files.FailNextAfter is { } handed)
                {
                    files.FailNextAfter = null;
                    _failing = true;
                    count = Math.Min(count, handed);
                }

                var read = Math.Max(0, Math.Min(count, files._bytes.Count - _at));
                files._bytes.CopyTo(_at, buffer, offset, read);
                _at += read;
                files.Read += read;

                return read;
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
