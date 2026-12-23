using System.Globalization;
using System.Text;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// A log read and opened by the place its lines go to: a part of it read alone, from where a reading stopped or up to where
/// the record that names it says its lines end, and its writer opening it there at the cost of one byte; and which of its
/// lines are whole, the one rule its readers and its writer go by.
/// </summary>
public sealed class LogRangeTests
{
    /// <summary>One line of the logs read here.</summary>
    private sealed record Entry(int Number, string Said);

    private static CountedFiles Files() => new(new HarnessFactory().FileSystem);

    private static string Line(int number) => string.Create(CultureInfo.InvariantCulture, $"{{\"number\":{number},\"said\":\"é {new string('x', number % 7)}\"}}\n");

    /// <summary>A log of <paramref name="count"/> entries, numbered from 1.</summary>
    private static string Log(TempDirectory temp, int count) => temp.WriteFile("lines.jsonl", string.Concat(Enumerable.Range(1, count).Select(Line)));

    /// <summary>How many bytes the first <paramref name="count"/> entries take.</summary>
    private static long Bytes(int count) => Enumerable.Range(1, count).Sum(number => (long)Encoding.UTF8.GetByteCount(Line(number)));

    private static InvalidDataException Refused(int line, string why) => new(string.Create(CultureInfo.InvariantCulture, $"line {line}: {why}"));

    /// <summary>
    /// A part of a log is read alone: the entries after the place an earlier reading gave, up to the byte the log's lines are
    /// said to go to, each with its place in the whole log - and of the log's bytes those of the part, with the one before
    /// them that ends the line it begins after.
    /// </summary>
    [Fact]
    public void APartOfALog_IsReadAlone()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var path = Log(temp, 5_000);

        var read = JsonStateFile.EachOfLog<Entry>(files, path, Refused, new LogPlace(Bytes(2_000), 2_000), Bytes(2_010)).ToList();

        Assert.Equal(Enumerable.Range(2_001, 10), read.Select(entry => entry.Record!.Number));
        Assert.Equal(Enumerable.Range(2_001, 10).Select(number => new LogPlace(Bytes(number), number)), read.Select(entry => entry.Whole));
        Assert.All(read, entry => Assert.Null(entry.Torn));
        Assert.Equal(Bytes(2_010) - Bytes(2_000) + 1, files.ReadFrom("lines.jsonl"));
    }

    /// <summary>
    /// A log's entries are given as they are read, one at a time: the first is in hand with one piece of the log read,
    /// however long the log.
    /// </summary>
    [Fact]
    public void ALogsEntries_AreGivenAsTheyAreRead()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var path = Log(temp, 10_000);

        Assert.Equal(1, JsonStateFile.EachOfLog<Entry>(files, path, Refused).First().Record!.Number);

        Assert.True(new FileInfo(path).Length > 3 * (1 << 16));
        Assert.Equal(1 << 16, files.ReadFrom("lines.jsonl"));
    }

    /// <summary>
    /// A torn last line is set aside with the place it begins at, so a reading goes on from there once the line is whole, and
    /// reads nothing it read before; a log that has nothing new gives nothing.
    /// </summary>
    [Fact]
    public void AReading_GoesOnFromWhereATornLineBegan()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var path = Log(temp, 3);
        var whole = new LogPlace(Bytes(3), 3);
        File.AppendAllText(path, Line(4)[..9]);

        var read = JsonStateFile.EachOfLog<Entry>(files, path, Refused).ToList();

        Assert.Equal([1, 2, 3], read.Take(3).Select(entry => entry.Record!.Number));
        Assert.Equal(LogRecord<Entry>.SetAside(Line(4)[..9], whole), read[3]);

        File.AppendAllText(path, Line(4)[9..]);
        files.Forget();

        Assert.Equal([LogRecord<Entry>.Of(new Entry(4, "é xxxx"), new LogPlace(Bytes(4), 4))], JsonStateFile.EachOfLog<Entry>(files, path, Refused, whole));
        Assert.Equal(Bytes(4) - Bytes(3) + 1, files.ReadFrom("lines.jsonl"));
        Assert.Empty(JsonStateFile.EachOfLog<Entry>(files, path, Refused, new LogPlace(Bytes(4), 4)));
    }

    /// <summary>
    /// A line is whole where a line feed ended it and it holds no NUL. What is not at the log's end is set aside, up to its
    /// first NUL; a NUL with a whole line after it is damage in a log whose every line is on the disk before the next, and the
    /// beginning of what was lost in one written a batch at a time. The log's next writer cuts exactly what its reader set
    /// aside, and of damage nothing.
    /// </summary>
    [Theory]
    [InlineData("a\nb\n", false, 2, null)]
    [InlineData("a\nb", false, 1, "b")]
    [InlineData("a\nb\0\0c\n", false, 1, "b\0")]
    [InlineData("a\n\0\0\0\n", false, 1, "\0")]
    [InlineData("a\n\0\0\n\0b", false, 1, "\0")]
    [InlineData("\0\0", false, 0, "\0")]
    [InlineData("a\nb\0\nc\n", false, 1, "b\0", LogLineKind.Damaged)]
    [InlineData("a\nb\0\nc\nd", false, 1, "b\0", LogLineKind.Damaged)]
    [InlineData("a\nb\n", true, 2, null)]
    [InlineData("a\nb", true, 1, "b")]
    [InlineData("a\nb\0\nc\n", true, 1, "b\0")]
    [InlineData("a\nb\n\0\0c\nd\n", true, 2, "\0")]
    public void WhichLinesOfALogAreWhole_IsOneRule_ForItsReadersAndItsWriter(string holds, bool batched, int whole, string? never, LogLineKind kind = LogLineKind.SetAside)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("lines.jsonl", holds);
        var ends = new LogPlace(whole * 2, whole);

        var read = LogLines.Read(Files(), path, batched: batched).ToList();

        Assert.Equal(whole, read.Count(line => line.Kind == LogLineKind.Whole));
        Assert.Equal(never is null ? [] : [new LogLine(never, kind, ends)], read.Where(line => line.Kind != LogLineKind.Whole));

        AppendLog.Open(Files(), path, batched).Dispose();

        Assert.Equal(kind == LogLineKind.Damaged ? holds[..(holds.LastIndexOf('\n') + 1)] : holds[..(int)ends.Bytes], File.ReadAllText(path));
    }

    /// <summary>
    /// Of lines another record says a log holds none is set aside, for each was on the disk before it was said: one that holds
    /// a NUL is refused by its number, the last of them too, however the log is written.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALineSaidToBeThere_IsNeverSetAside(bool batched)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("lines.jsonl", Line(1) + "{\"number\":\0}\n" + Line(3));

        var refused = Assert.Throws<InvalidDataException>(() => JsonStateFile.EachOfLog<Entry>(Files(), path, Refused, through: Bytes(1) + 13, batched: batched).ToList());

        Assert.Equal("line 2: it holds a NUL, which no line of a log holds", refused.Message);
        Assert.Equal([1], JsonStateFile.EachOfLog<Entry>(Files(), path, Refused, through: Bytes(1), batched: batched).Select(entry => entry.Record!.Number));
    }

    /// <summary>A line that is no entry is refused by its number in the whole log, wherever the reading began.</summary>
    [Fact]
    public void ALineThatIsNoEntry_IsRefusedByItsNumberInTheLog()
    {
        using var temp = new TempDirectory();
        var path = Log(temp, 3);
        File.AppendAllText(path, "null\n");

        var refused = Assert.Throws<InvalidDataException>(() => JsonStateFile.EachOfLog<Entry>(Files(), path, Refused, new LogPlace(Bytes(2), 2)).ToList());

        Assert.Equal("line 4: it holds null", refused.Message);
    }

    /// <summary>
    /// A place no line of the log ends at is refused, saying what the log holds: past its end, and within a line - whether the
    /// reading begins there or is said to go there.
    /// </summary>
    [Fact]
    public void APlaceNoLineEndsAt_IsRefused()
    {
        using var temp = new TempDirectory();
        var path = Log(temp, 3);
        var holds = Bytes(3);

        string Said(LogPlace from, long? through)
        {
            var cut = Assert.Throws<LogCutException>(() => JsonStateFile.EachOfLog<Entry>(Files(), path, Refused, from, through).ToList());
            Assert.Equal((path, holds), (cut.Path, cut.Holds));
            return cut.Message;
        }

        Assert.Equal($"'{path}' holds {holds} bytes, and its lines are said to go to byte {holds + 40}: something cut it.", Said(new LogPlace(holds + 40, 4), null));
        Assert.Equal($"'{path}' holds {holds} bytes, and its lines are said to go to byte {holds + 40}: something cut it.", Said(default, holds + 40));
        Assert.Equal($"No line of '{path}' ends at byte {Bytes(1) + 1}, where its lines are said to end: something other than its writer wrote it.", Said(new LogPlace(Bytes(1) + 1, 1), null));
        Assert.Equal($"No line of '{path}' ends at byte {Bytes(2) - 1}, where its lines are said to end: something other than its writer wrote it.", Said(default, Bytes(2) - 1));
    }

    /// <summary>
    /// A log that is not there holds nothing, and one whose lines are said to be there - up to a byte, or before the one a
    /// reading goes on from - is refused as cut, and said to be gone. Red where the reading raises it as the file system
    /// does, or as a log cut that stands (LogLines.Opened).
    /// </summary>
    [Fact]
    public void ALogThatIsNotThere_HoldsNothing_AndIsMissedWhereItsLinesAreSaidToBeThere()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lines.jsonl");

        Assert.Empty(JsonStateFile.EachOfLog<Entry>(Files(), path, Refused));
        Assert.Empty(JsonStateFile.EachOfLog<Entry>(Files(), path, Refused, through: 0));

        foreach (var (from, through) in new (LogPlace, long?)[] { (default, 12), (new LogPlace(12, 1), null) })
        {
            var gone = Assert.Throws<LogCutException>(() => JsonStateFile.EachOfLog<Entry>(Files(), path, Refused, from, through).ToList());
            Assert.Equal(($"'{path}' holds 0 bytes, and its lines are said to go to byte 12: something cut it.", true), (gone.Message, gone.Missing));
        }
    }

    /// <summary>A byte order mark an editor wrote at a log's start is none of its first line, as it is none of a text file's.</summary>
    [Fact]
    public void AByteOrderMarkAtALogsStart_IsNoneOfItsFirstLine()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lines.jsonl");
        File.WriteAllText(path, Line(1) + Line(2), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Assert.Equal([1, 2], JsonStateFile.ReadLog<Entry>(Files(), path, (_, _) => null, Refused).Records.Select(entry => entry.Number));
    }

    /// <summary>
    /// A log is opened where its own record says its lines end at the cost of the one byte that ends the last of them,
    /// however much it holds: a line appended past it, and half of another, are cut, and the next line is the first after
    /// those the record names.
    /// </summary>
    [Fact]
    public void ALogOpenedWhereItsLinesAreSaidToEnd_ReadsOneByteOfIt_AndCutsWhatCameAfter()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var path = Log(temp, 10_000);
        File.AppendAllText(path, Line(10_001) + Line(10_002)[..9]);

        using (var log = AppendLog.Open(files, path, Bytes(10_000)))
        {
            Assert.Equal(1, files.ReadFrom("lines.jsonl"));
            Assert.Equal(Bytes(10_000), log.Length);

            log.Append(Line(10_001).TrimEnd('\n'));
        }

        Assert.Equal(string.Concat(Enumerable.Range(1, 10_001).Select(Line)), File.ReadAllText(path));
    }

    /// <summary>A log opened at its start holds nothing, whatever it held, and nothing of it is read.</summary>
    [Fact]
    public void ALogOpenedAtItsStart_HoldsNothing()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var path = Log(temp, 3);

        AppendLog.Open(files, path, at: 0).Dispose();

        Assert.Equal(0, new FileInfo(path).Length);
        Assert.Equal(0, files.ReadFrom("lines.jsonl"));
    }

    /// <summary>
    /// A line appended whose record could not be written is taken back: the log is cut to where it was, and the next line
    /// takes its place.
    /// </summary>
    [Fact]
    public void ALineTakenBack_LeavesTheLogAsItWas()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lines.jsonl");

        using (var log = AppendLog.Open(Files(), path))
        {
            log.Append(Line(1).TrimEnd('\n'));
            var before = log.Length;
            log.Append(Line(2).TrimEnd('\n'));

            log.CutTo(before);
            log.Append(Line(3).TrimEnd('\n'));
        }

        Assert.Equal(Line(1) + Line(3), File.ReadAllText(path));
    }

    /// <summary>
    /// A log whose record names bytes of it, and that is not there, is refused as one cut - by the opening that waits for a
    /// holder as by the one that does not - and nothing is made in its place, neither the log nor its writer's claim: the one
    /// owner of that for every writer of such a log. One whose record names none of it is made. Red where the opening at a
    /// byte count makes the log, or its claim, before it finds the lines gone (AppendLog's opening at a byte count,
    /// IFileSystem.OpenExistingForAppend).
    /// </summary>
    /// <param name="onceFree">Whether the log is opened by the opening that waits for a holder.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALogItsRecordNamesBytesOf_ThatIsNotThere_IsRefusedAsCut_NothingMade(bool onceFree)
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lines.jsonl");
        var files = new HarnessFactory().FileSystem;

        AppendLog Opened(long at) => onceFree
            ? AppendLog.OpenOnceFree(files, path, at, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken)
            : AppendLog.Open(files, path, at);

        var refused = Assert.Throws<LogCutException>(() => Opened(7));
        Assert.Equal(($"'{path}' holds 0 bytes, and its lines are said to go to byte 7: something cut it.", true), (refused.Message, refused.Missing));
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));

        using (Opened(0))
        {
        }

        Assert.Equal(["lines.jsonl", "lines.jsonl.lock"], Directory.EnumerateFiles(temp.Path).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal));

        // The same log there and holding none of them is cut, and is said to be there.
        Assert.False(Assert.Throws<LogCutException>(() => Opened(7)).Missing);
    }

    /// <summary>
    /// A log whose record names bytes of it, beneath a place held made once that was removed, is raised as that place's
    /// removal, never as a log something cut: the place is what went, and whoever reads it says so. Red where the opening of a
    /// log that must be there raises the removal as a directory not there, or takes the removal for the log's own
    /// (PhysicalFileSystem.OpenExistingForAppend, AppendLog's opening at a byte count).
    /// </summary>
    /// <param name="onceFree">Whether the log is opened by the opening that waits for a holder.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALogItsRecordNamesBytesOf_BeneathARemovedPlace_IsThatPlacesRemoval_NeverOneCut(bool onceFree)
    {
        using var temp = new TempDirectory();
        var place = temp.Combine("s1");
        var path = Path.Combine(place, "lines.jsonl");
        var files = new HarnessFactory().FileSystem;
        Directory.CreateDirectory(place);

        using (files.MadeOnce(place))
        {
            Directory.Delete(place);

            var removed = Assert.Throws<PlaceRemovedException>(() => onceFree
                ? AppendLog.OpenOnceFree(files, path, 7, _ => { }, TimeProvider.System, TestContext.Current.CancellationToken)
                : AppendLog.Open(files, path, 7));

            Assert.Equal($"'{place}' was removed, and is not made again, so '{path}' at or beneath it was not made", removed.Message);
            Assert.False(Directory.Exists(place));
        }
    }

    /// <summary>
    /// A log whose record names bytes of it, in a directory this process may not look in, is raised as that denial, never as
    /// a log something cut: the file system's own opening looks at what stands there, not at whether it can tell that
    /// something does. Red where a path this process may not look at is taken for one that is not there
    /// (PhysicalAppendFile.Open).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void ALogItsRecordNamesBytesOf_ThatThisProcessMayNotLookAt_IsRaisedAsTheDenial_NeverAsOneCut()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Mode bits say who may look in a directory on Linux and macOS.");

        using var temp = new TempDirectory();
        var locked = temp.Combine("locked");
        var path = temp.WriteFile(Path.Combine("locked", "lines.jsonl"), Line(1));
        var files = new HarnessFactory().FileSystem;
        File.SetUnixFileMode(locked, UnixFileMode.None);

        try
        {
            Assert.SkipWhen(File.Exists(path), "This process looks in every directory: it runs as root.");
            Assert.Throws<UnauthorizedAccessException>(() => AppendLog.Open(files, path, Bytes(1)));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal(Line(1), File.ReadAllText(path));
        Assert.Equal([path], Directory.EnumerateFiles(locked));
    }

    /// <summary>A log is cut at no place but where one of its lines ends: another is refused, saying why, and nothing is cut.</summary>
    [Fact]
    public void ALogCutWhereNoLineEnds_IsRefused_AndNothingIsCut()
    {
        using var temp = new TempDirectory();
        var path = Log(temp, 3);
        var holds = Bytes(3);
        var within = Bytes(1) + 1;
        var noLine = $"No line of '{path}' ends at byte {within}, where its lines are said to end: something other than its writer wrote it.";
        var shorter = $"'{path}' holds {holds} bytes, and its lines are said to go to byte {holds + 1}: something cut it.";

        Assert.Equal(noLine, Assert.Throws<LogCutException>(() => AppendLog.Open(Files(), path, within)).Message);
        Assert.Equal(shorter, Assert.Throws<LogCutException>(() => AppendLog.Open(Files(), path, holds + 1)).Message);

        // Opened once each refusal let go of it.
        using (var log = AppendLog.Open(Files(), path))
        {
            Assert.Equal(noLine, Assert.Throws<LogCutException>(() => log.CutTo(within)).Message);
            Assert.Equal(shorter, Assert.Throws<LogCutException>(() => log.CutTo(holds + 1)).Message);
        }

        Assert.Equal(string.Concat(Enumerable.Range(1, 3).Select(Line)), File.ReadAllText(path));
    }
}
