using System.Diagnostics;
using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// A phase's stamp record read back (<see cref="PhaseClock"/>): when a line of its log was written, and how long ago - or
/// why that cannot be told, never a guess.
/// </summary>
public sealed class PhaseClockTests
{
    /// <summary>
    /// A line is stamped by the first write that ended past its first byte: each line of one write alike, and none past the
    /// last whole stamp - a stamp its killed writer left part of among them. Red where a line past the record is given the
    /// last stamp, or a torn one is read.
    /// </summary>
    [Fact]
    public void ALine_HasTheStampOfTheWriteThatCarriedIt_AndNoneWhereTheRecordEndsBeforeIt()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("test.clock");

        using (var written = File.Create(record))
        {
            PhaseClock.Write(written, 30, TimeSpan.FromTicks(100));
            PhaseClock.Write(written, 40, TimeSpan.FromTicks(200));
            written.Write(new byte[PhaseClock.Size - 1]);
        }

        var clock = new ManualClock();

        clock.Advance(TimeSpan.FromTicks(1200));

        using var read = PhaseClock.Open(new HarnessFactory().FileSystem, record, clock);

        Assert.Equal([100, 100, 100, 200, 200, null, null], new long[] { 0, 10, 29, 30, 39, 40, 500 }.Select(at => read.StampOf(at)?.Ticks));
        Assert.Equal(new PhaseSpan(TimeSpan.FromTicks(1000).TotalSeconds, null), read.Since(39, null));
        Assert.Equal(new PhaseSpan(null, "the phase's stamp record ends before this line"), read.Since(40, null));
        Assert.Equal(new PhaseSpan(TimeSpan.FromTicks(100).TotalSeconds, null), read.Between(0, 30));
        Assert.Equal(new PhaseSpan(null, "the phase's stamp record ends before this line"), read.Between(0, 40));
    }

    /// <summary>
    /// How long ago is told only where the caller finds the writer standing here: elsewhere its reason is the answer, though
    /// the line has a stamp. Red where the span is measured all the same.
    /// </summary>
    [Fact]
    public void HowLongAgo_IsUntoldInTheCallersWords_WhereTheWriterDoesNotStandHere()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("test.clock");

        using (var written = File.Create(record))
        {
            PhaseClock.Write(written, 30, TimeSpan.FromTicks(0));
        }

        using var read = PhaseClock.Open(new HarnessFactory().FileSystem, record, new ManualClock());

        Assert.Equal(new PhaseSpan(null, "its writer has ended"), read.Since(0, "its writer has ended"));
        Assert.Equal(new PhaseSpan(0, null), read.Since(0, null));
    }

    /// <summary>A phase with no stamp record - an earlier release's - tells no time, and says why. Red where it raises, or answers 0.</summary>
    [Fact]
    public void APhaseWithNoRecord_TellsNoTime_AndSaysWhy()
    {
        using var temp = new TempDirectory();
        using var read = PhaseClock.Open(new HarnessFactory().FileSystem, temp.Combine("test.clock"), new ManualClock());

        const string Why = "the phase has no stamp record: an earlier release ran it, or its record could not be made";

        Assert.Null(read.StampOf(0));
        Assert.Equal(new PhaseSpan(null, Why), read.Since(0, null));
        Assert.Equal(new PhaseSpan(null, Why), read.Between(0, 1));
    }

    /// <summary>
    /// A stamp is in one unit whatever its writer's clock counts in: nine tenths of a second and two seconds on a clock of
    /// nanoseconds, as Linux's and macOS's is, are the same read on one of 100 nanoseconds, as Windows's is, and the other
    /// way round. Red where the writer's timestamp is kept as it stands: two hundred seconds, or a fiftieth of one.
    /// </summary>
    [Theory]
    [InlineData(1_000_000_000, 10_000_000)]
    [InlineData(10_000_000, 1_000_000_000)]
    [InlineData(3_000_000, 1_000_000_000)]
    public void AStamp_IsInOneUnit_WhateverMachineWroteItOrReadsIt(long writers, long readers)
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("test.clock");

        using (var written = File.Create(record))
        {
            PhaseClock.Write(written, 30, PhaseClock.Now(new ClockOf(writers, writers / 10 * 9)));
            PhaseClock.Write(written, 40, PhaseClock.Now(new ClockOf(writers, writers / 10 * 29)));
        }

        using var read = PhaseClock.Open(new HarnessFactory().FileSystem, record, new ClockOf(readers, readers * 5));

        Assert.Equal([TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(2.9)], new long[] { 0, 30 }.Select(read.StampOf));
        Assert.Equal(new PhaseSpan(2, null), read.Between(0, 30));
        Assert.Equal(new PhaseSpan(2.1, null), read.Since(30, null));
    }

    /// <summary>
    /// A record is read while it grows: a line with no stamp yet has one once it is written. Red where the record's length
    /// is taken once.
    /// </summary>
    [Fact]
    public void ARecordThatGrows_TellsTheLinesStampedSince()
    {
        using var temp = new TempDirectory();
        var record = temp.Combine("test.clock");
        var files = new HarnessFactory().FileSystem;

        using var written = files.OpenToWrite(record);

        PhaseClock.Write(written, 30, TimeSpan.FromTicks(7));

        using var read = PhaseClock.Open(files, record, new ManualClock());

        Assert.Equal(((long?)7, (long?)null), (read.StampOf(29)?.Ticks, read.StampOf(30)?.Ticks));

        PhaseClock.Write(written, 60, TimeSpan.FromTicks(9));

        Assert.Equal(((long?)9, (long?)7), (read.StampOf(30)?.Ticks, read.StampOf(29)?.Ticks));
    }

    /// <summary>
    /// Every line asked in the order of the log costs reads that grow as the record does, and one line alone the record's
    /// halves: red where each is looked for from the start, or the record is read whole for one.
    /// </summary>
    [Fact]
    public void StampsAreFound_ReadingNoMoreThanTheyNeed()
    {
        using var temp = new TempDirectory();

        long Reads(int stamps, Func<int, IEnumerable<long>> asked)
        {
            var record = temp.Combine(stamps.ToString(CultureInfo.InvariantCulture) + ".clock");
            var bytes = new MemoryStream();

            for (var index = 1; index <= stamps; index++)
            {
                PhaseClock.Write(bytes, index * 10L, TimeSpan.FromTicks(index));
            }

            File.WriteAllBytes(record, bytes.ToArray());

            var files = new CountedReads(new HarnessFactory().FileSystem);

            using var read = PhaseClock.Open(files, record, new ManualClock());

            foreach (var at in asked(stamps))
            {
                Must.Hold(read.StampOf(at)?.Ticks == (at / 10) + 1, $"the byte {at} was given the stamp of another write");
            }

            return files.Bytes;
        }

        static IEnumerable<long> Every(int stamps) => Enumerable.Range(0, stamps).Select(index => index * 10L);

        var each = new[] { 1_000, 2_000, 3_000 }.Select(size => Reads(size, Every)).ToList();

        Assert.Equal(each[1] - each[0], each[2] - each[1]);

        // One line of 65,536 stamps: steps that double to it, halves back, and its own stamp - never the record's 1,048,576 bytes.
        Assert.InRange(Reads(65_536, stamps => [(stamps * 10L) - 1]), PhaseClock.Size, 34 * PhaseClock.Size);
    }

    /// <summary>
    /// A stamp another process of this machine took is on this process's own clock, on every system the tool runs on: taken
    /// between two of this one, it reads between them. What a live phase's times stand on, for they are read by another
    /// process than the one that wrote them.
    /// </summary>
    [Fact]
    public async Task AStampAnotherProcessTook_IsOnThisProcessesClock()
    {
        var runner = new HarnessFactory().ProcessRunner;
        var before = TimeProvider.System.GetTimestamp();
        var result = await runner.RunAsync(TestHost.ChildRequest("print-timestamp"), TestContext.Current.CancellationToken);
        var after = TimeProvider.System.GetTimestamp();
        var words = result.StandardOutput.Trim().Split(' ');

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(Stopwatch.Frequency, long.Parse(words[1], CultureInfo.InvariantCulture));
        Assert.InRange(long.Parse(words[0], CultureInfo.InvariantCulture), before, after);
    }

    /// <summary>A machine's clock that counts <paramref name="frequency"/> to the second, and stands at <paramref name="now"/>.</summary>
    private sealed class ClockOf(long frequency, long now) : TimeProvider
    {
        public override long TimestampFrequency => frequency;

        public override long GetTimestamp() => now;
    }

    /// <summary>A file system that counts the bytes asked of what it opens.</summary>
    private sealed class CountedReads(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The bytes read.</summary>
        public long Bytes { get; private set; }

        public override Stream OpenRead(string path) => new Counted(base.OpenRead(path), this);

        private sealed class Counted(Stream inner, CountedReads counts) : Stream
        {
            public override bool CanRead => true;

            public override bool CanSeek => true;

            public override bool CanWrite => false;

            public override long Length => inner.Length;

            public override long Position
            {
                get => inner.Position;
                set => inner.Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var read = inner.Read(buffer, offset, count);

                counts.Bytes += read;

                return read;
            }

            public override void Flush() => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
