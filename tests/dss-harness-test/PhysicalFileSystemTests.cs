using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

public sealed class PhysicalFileSystemTests
{
    private static PhysicalFileSystem Create() => new(FilePermissionsFactory.Create());

    /// <summary>A program that waits, sending nothing anywhere but this machine, while a test looks at what it holds.</summary>
    private static string Ping => Path.Combine(Environment.SystemDirectory, "PING.EXE");

    /// <summary>ERROR_SHARING_VIOLATION, which Windows answers an entry another program holds with.</summary>
    private const int SharingViolation = 32;

    /// <summary>The HRESULT the runtime gives ERROR_SHARING_VIOLATION: its code in the Win32 facility, marked a failure.</summary>
    private const int SharingViolationResult = unchecked((int)0x80070020);

    /// <summary>DELETE, which a look opens an entry with, as a deletion does.</summary>
    private const uint DeleteAccess = 0x00010000;

    /// <summary>
    /// The identifier a file system gives itself is read from the system on 64-bit Linux - sixteen lower-case hexadecimal
    /// digits, the same however often it is asked, apart from another file system's, and the very <c>f_fsid</c> coreutils'
    /// <c>stat --file-system --format=%i</c> prints, asked in the row: its two words, read as the system lays them, are that
    /// number, whichever word order the tool was built to print them in - read from any other field of the answer, a word
    /// such as the count of files two default disks share, two distributions read one identity - and a path that is not
    /// there is the system's refusal in its own words, as every file call's; asked elsewhere, it is refused, naming the place.
    /// </summary>
    [Fact]
    public void TheIdentifierOfAFileSystem_IsTheSystemsOwn_OnLinux_AndRefusedElsewhere()
    {
        using var temp = new TempDirectory();
        var files = Create();

        if (!OperatingSystem.IsLinux())
        {
            Assert.Equal(
                $"What file system '{temp.Path}' lies on is told by its identifier on 64-bit Linux alone.",
                Assert.Throws<PlatformNotSupportedException>(() => files.FileSystemIdOf(temp.Path)).Message);
            return;
        }

        var missing = temp.Combine("gone");
        var id = files.FileSystemIdOf(temp.Path);

        Assert.Equal(16, id.Length);
        Assert.All(id, digit => Assert.True(char.IsAsciiHexDigitLower(digit), id));
        Assert.Equal(id, files.FileSystemIdOf(temp.Path));
        Assert.NotEqual(id, files.FileSystemIdOf("/proc"));

        var bytes = Convert.FromHexString(id);
        ulong first = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0, 4));
        ulong second = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4, 4));

        Assert.Contains(StatSaysTheIdentifierOf(temp.Path), new[] { (first << 32) | second, (second << 32) | first });
        Assert.Equal(
            $"Could not find '{missing}': {UnixErrors.Said(UnixErrors.NoSuchEntry)}.",
            Assert.Throws<FileNotFoundException>(() => files.FileSystemIdOf(missing)).Message);
    }

    /// <summary>What coreutils' <c>stat</c> says the identifier of the file system <paramref name="path"/> lies on is.</summary>
    private static ulong StatSaysTheIdentifierOf(string path)
    {
        using var stat = Process.Start(new ProcessStartInfo("stat", ["--file-system", "--format=%i", path]) { RedirectStandardOutput = true })!;
        var said = stat.StandardOutput.ReadToEnd();

        stat.WaitForExit();
        Assert.Equal(0, stat.ExitCode);
        return ulong.Parse(said.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A rename asked to replace nothing is had nowhere where the system says it takes no such flag - EINVAL, Linux's answer
    /// for a file system without it; ENOSYS, a kernel without the call; ENOTSUP, macOS's answer for a file system without
    /// it, 45 there and 95 on Linux - and never where it says anything of the rename itself: EEXIST, something stands
    /// there; EPERM, EACCES. Read as anything else, macOS's ENOTSUP ended the rename as a failure, never trying the next way.
    /// </summary>
    [Fact]
    public void ARenameThatNeverReplaces_IsHadNowhere_OnlyWhereTheSystemSaysItTakesNoSuchFlag()
    {
        int[] answered = [UnixErrors.Invalid, OperatingSystem.IsMacOS() ? 78 : 38, OperatingSystem.IsMacOS() ? 45 : 95, UnixErrors.Exists, 1, 13];

        Assert.Equal([true, true, true, false, false, false], answered.Select(UnixErrors.RenameFlagRefused));
    }

    /// <summary>
    /// A directory's size is what its files hold, below it at any depth, walking no directory link:
    /// what a link points at is not this directory's to free. A directory that is not there holds nothing.
    /// </summary>
    [Fact]
    public void DirectorySize_AddsUpItsFiles_WalkingNoDirectoryLink()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "a.bin"), new string('a', 1000));
        temp.WriteFile(Path.Combine("tree", "sub", "deeper", "b.bin"), new string('b', 24));
        temp.WriteFile(Path.Combine("outside", "big.bin"), new string('c', 5000));
        var tree = temp.Combine("tree");

        Assert.Equal(1024, Create().DirectorySize(tree));
        Assert.Equal(0, Create().DirectorySize(temp.Combine("absent")));

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(Path.Combine(tree, "out"), temp.Combine("outside")));

        Assert.Equal(1024, Create().DirectorySize(tree));
    }

    /// <summary>
    /// An open file is named where it stands, every link on its way followed as they stood at its open: a file opened
    /// through a directory link is named under the link's target, one written by an atomic write is named in its own
    /// directory, and one moved while open is named where it went, never by the path another file now holds. A stream on
    /// no file names nothing.
    /// </summary>
    [Fact]
    public void FinalPathOf_NamesWhereTheOpenFileStands()
    {
        using var temp = new TempDirectory();
        var files = Create();
        var real = files.ResolveLinks(temp.Path);
        temp.WriteFile(Path.Combine("target", "a.txt"), "a");
        temp.WriteFile(Path.Combine("plain", "b.txt"), "b");
        TestLinks.DirectoryLink(temp.Combine("linked"), temp.Combine("target"));

        using (var opened = files.OpenRead(temp.Combine("linked", "a.txt")))
        {
            Assert.Equal(Path.Combine(real, "target", "a.txt"), files.FinalPathOf(opened));
        }

        using (var opened = files.OpenRead(temp.Combine("plain", "b.txt")))
        {
            // The open file moved, and another put at its name: the open file is named where it is, never by its old path.
            File.Move(temp.Combine("plain", "b.txt"), temp.Combine("plain", "moved.txt"));
            File.WriteAllText(temp.Combine("plain", "b.txt"), "another");

            Assert.Equal(Path.Combine(real, "plain", "moved.txt"), files.FinalPathOf(opened));
        }

        string? begun = null;
        files.WriteAtomic(temp.Combine("target", "c.txt"), stream => begun = files.FinalPathOf(stream), TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(real, "target"), Path.GetDirectoryName(begun));
        Assert.StartsWith("c.txt.tmp-", Path.GetFileName(begun), StringComparison.Ordinal);

        // The temporary's name is told as one by whoever lists its directory; no other name is.
        Assert.True(TemporaryBeside.Is(begun!));
        Assert.All(new[] { "c.txt", "c.tmp-0a1b2c3", "c.tmp-0a1b2c3d4", "c.tmp-0a1b2c3G", "c-tmp-0a1b2c3d", ".tmp-0a1b2c3d" }, name => Assert.False(TemporaryBeside.Is(name)));

        using var memory = new MemoryStream();
        Assert.Equal(
            "a MemoryStream is open on no file this file system opened, so where it stands cannot be named",
            Assert.Throws<NotSupportedException>(() => files.FinalPathOf(memory)).Message);
    }

    /// <summary>
    /// A file read whole - as bytes or as text - is read while another program holds it open for writing, as a stream read
    /// of it is: a log being appended to among them.
    /// </summary>
    [Fact]
    public async Task AWholeRead_ReadsAFileAnotherProgramHoldsOpenForWriting()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("growing.log");
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());

        using (var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            writer.Write("line one\n"u8);
            writer.Flush();

            Assert.Equal("line one\n"u8.ToArray(), fileSystem.ReadAllBytes(path));
            Assert.Equal("line one\n"u8.ToArray(), await fileSystem.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
            Assert.Equal("line one\n", fileSystem.ReadAllText(path));
        }
    }

    /// <summary>
    /// A file's lines are split at a line feed alone - a carriage return before it kept - each saying whether a feed ended
    /// it, with no empty line after a file's last feed, a byte order mark left out or read as the encoding it names, a line
    /// longer than a block whole, and a feed at either edge of a block read once.
    /// </summary>
    [Fact]
    public void FileLines_AreSplitAtALineFeedAlone_EachSayingWhetherOneEndedIt()
    {
        using var temp = new TempDirectory();
        var longLine = new string('x', 40_000);
        var path = temp.Combine("log.jsonl");
        File.WriteAllBytes(path, [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes($"a\r\n\nb\rc\n{longLine}\ntorn")]);
        var ended = temp.WriteFile("ended.jsonl", "a\n");

        Assert.Equal(
            [new FileLine("a\r", true), new FileLine("", true), new FileLine("b\rc", true), new FileLine(longLine, true), new FileLine("torn", false)],
            FileLines.Read(Create(), path));
        Assert.Equal([new FileLine("a", true)], FileLines.Read(Create(), ended));
        Assert.Empty(FileLines.Read(Create(), temp.WriteFile("empty.jsonl", "")));

        // A feed that is the last character of a block read, and one that is the first of the next.
        var block = 16 << 10;
        Assert.Equal(
            [new FileLine(new string('y', block - 1), true), new FileLine("z", true)],
            FileLines.Read(Create(), temp.WriteFile("last.jsonl", new string('y', block - 1) + "\nz\n")));
        Assert.Equal(
            [new FileLine(new string('y', block), true), new FileLine("z", false)],
            FileLines.Read(Create(), temp.WriteFile("first.jsonl", new string('y', block) + "\nz")));

        // A file a byte order mark says is UTF-16.
        var wide = temp.Combine("wide.jsonl");
        File.WriteAllBytes(wide, [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes("a\u00E7\nb")]);
        Assert.Equal([new FileLine("a\u00E7", true), new FileLine("b", false)], FileLines.Read(Create(), wide));
    }

    /// <summary>
    /// Whether a log's whole lines end with given bytes is answered alike where its stream cannot be placed, read through
    /// once, as where it is read back from its end: a torn line a killed writer left set aside, no whole line where it
    /// holds none, an end longer than its whole lines never matched, and the bytes before its last line feed kept whole
    /// across the edge of a block read. Red where the read through once loses what came before the block that holds its
    /// last line feed.
    /// </summary>
    [Fact]
    public void WholeLinesEndWith_ReadThroughOnce_AnswersAsReadBackFromItsEnd()
    {
        using var temp = new TempDirectory();

        // A last line feed 4 bytes into the second block read, the 9 bytes before it in the first.
        var spanning = "a\n" + new string('y', (16 << 10) + 2) + "\nzz";
        (string Text, string End, bool Ends)[] cases =
        [
            ("a\nb\n", "b\n", true),
            ("a\nb\nc", "b\n", true),
            ("a\nb\nc", "c", false),
            ("a\nb\n", "", false),
            ("abc", "", true),
            ("abc", "c", false),
            ("", "", true),
            ("", "x", false),
            ("a\nzz", "xa\n", false),
            (spanning, new string('y', 9) + "\n", true),
            (spanning, "a\n", false),
        ];

        for (var at = 0; at < cases.Length; at++)
        {
            var (text, end, ends) = cases[at];
            var path = temp.WriteFile($"log{at}.jsonl", text);
            var bytes = Encoding.UTF8.GetBytes(end);

            Assert.Equal(
                (at, ends, ends),
                (at, FileLines.WholeLinesEndWith(Create(), path, bytes), FileLines.WholeLinesEndWith(new Onward(Create()), path, bytes)));
        }
    }

    /// <summary>
    /// A log shortened while its bytes are read back from its end - its torn line taken back by its next writer between
    /// the look at its length and the read - is answered as one that no longer ends so: no, never a failure of the read.
    /// Red where the read past its new end is raised.
    /// </summary>
    [Fact]
    public void WholeLinesEndWith_OfALogShortenedWhileReadBack_AnswersNo()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("log.jsonl", "a\nb\n");
        var end = Encoding.UTF8.GetBytes("b\n");

        Assert.True(FileLines.WholeLinesEndWith(Create(), path, end));
        Assert.False(FileLines.WholeLinesEndWith(new Overstated(Create()), path, end));
    }

    /// <summary>
    /// A file made new (CreateNew) beneath a place held made once that is removed as it is put in place - its second name
    /// failing as the place goes, and its temporary's removal failing there too - is refused as that place removed (13),
    /// naming the place and the file, never raised as the two failures the removal caused. Raised together, the file
    /// failures were taken for one the harness met (16), and the place's removal was never said.
    /// </summary>
    [Fact]
    public void AFileMadeNewBeneathAPlaceRemovedAsItIsPutInPlace_IsRefusedAsThatPlaceRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows puts a file made new in place by a rename, and removes its temporary as it closes it.");
        using var temp = new TempDirectory();
        var run = temp.Combine("r1");
        var place = Path.Combine(run, "asks");
        var claim = Path.Combine(place, "records.json.lock");
        Directory.CreateDirectory(place);
        var files = new PhysicalFileSystem(
            FilePermissionsFactory.Create(),
            (_, name) =>
            {
                Directory.Delete(run, recursive: true);
                throw new IOException($"'{name}' could not be made a second name: No such file or directory", 2);
            });

        using (files.MadeOnce(place))
        {
            var removed = Assert.Throws<PlaceRemovedException>(() => files.CreateNew(claim, [1], Path.Combine(place, ".records.json.lock.making")));

            Assert.Equal($"'{place}' was removed, and is not made again, so '{claim}' at or beneath it was not made", removed.Message);
        }

        Assert.False(Directory.Exists(run));
    }

    /// <summary>
    /// A place held made once is made by no writer again, nor anything above it: beneath it a directory and a whole file are
    /// made while it stands; once it is removed no directory, no whole write and no write of bytes beneath it makes it
    /// again - each refused naming the place and what it was to make, a whole write's file never its directory, nothing
    /// made - and only once the hold is let go is it made as any directory is. Red where a whole write's removal names the
    /// directory it was to make (PhysicalFileSystem.Beside, through Made's making).
    /// </summary>
    [Fact]
    public async Task APlaceHeldMadeOnce_IsMadeAgainByNoWriteBeneathIt_OnceRemoved()
    {
        using var temp = new TempDirectory();
        var files = Create();
        var run = temp.Combine("r1");
        var place = Path.Combine(run, "asks", "s1");
        Directory.CreateDirectory(place);

        using (files.MadeOnce(place))
        {
            files.CreateDirectory(Path.Combine(place, "sessions", "a"));
            files.WriteAllTextAtomic(Path.Combine(place, "work", "notes.md"), "kept", TestContext.Current.CancellationToken);

            Assert.True(Directory.Exists(Path.Combine(place, "sessions", "a")));
            Assert.Equal("kept", File.ReadAllText(Path.Combine(place, "work", "notes.md")));

            Directory.Delete(run, recursive: true);

            var made = Assert.Throws<PlaceRemovedException>(() => files.CreateDirectory(Path.Combine(place, "sessions", "b")));
            var written = Assert.Throws<PlaceRemovedException>(() => files.WriteAllTextAtomic(Path.Combine(place, "result.json"), "{}", TestContext.Current.CancellationToken));
            var bytes = await Assert.ThrowsAsync<PlaceRemovedException>(() => files.WriteAllBytesAtomicAsync(Path.Combine(place, "user.md"), [1], TestContext.Current.CancellationToken));

            Assert.Equal(
                [
                    $"'{place}' was removed, and is not made again, so '{Path.Combine(place, "sessions", "b")}' at or beneath it was not made",
                    $"'{place}' was removed, and is not made again, so '{Path.Combine(place, "result.json")}' at or beneath it was not made",
                    $"'{place}' was removed, and is not made again, so '{Path.Combine(place, "user.md")}' at or beneath it was not made",
                ],
                [made.Message, written.Message, bytes.Message]);
            Assert.False(Directory.Exists(run));
        }

        files.CreateDirectory(place);

        Assert.True(Directory.Exists(place));
    }

    /// <summary>
    /// Whatever failure a write beneath a place held made once meets once the place is gone - a whole write into the
    /// directory it found standing or of bytes, a file opened to append - made or only where it is there - or to write, a copy - is the place's removal, the failure kept as
    /// its cause, wherever in the write it was met; where the place stands, a failure beneath it is raised as it came. Red
    /// where only a directory's make reads the removal (PhysicalFileSystem.RaiseWhereRemoved).
    /// </summary>
    [Fact]
    public async Task AWriteBeneathAPlaceHeldMadeOnce_ThatFailsOnceItIsGone_IsItsRemoval_WhereverItFails()
    {
        using var temp = new TempDirectory();
        var files = Create();
        var run = temp.Combine("r1");
        var place = Path.Combine(run, "asks", "s1");
        var source = temp.WriteFile("source.txt", "copied");
        Directory.CreateDirectory(place);

        using (files.MadeOnce(place))
        {
            Assert.Throws<DirectoryNotFoundException>(() => files.WriteAtomicIntoExisting(Path.Combine(place, "missing", "x.json"), stream => stream.WriteByte(1), TestContext.Current.CancellationToken));

            Directory.Delete(run, recursive: true);

            PlaceRemovedException[] met =
            [
                Assert.Throws<PlaceRemovedException>(() => files.WriteAtomicIntoExisting(Path.Combine(place, "result.json"), stream => stream.WriteByte(1), TestContext.Current.CancellationToken)),
                Assert.Throws<PlaceRemovedException>(() => files.OpenForAppend(Path.Combine(place, "stream.jsonl")).Dispose()),
                Assert.Throws<PlaceRemovedException>(() => files.OpenExistingForAppend(Path.Combine(place, "turns.jsonl")).Dispose()),
                Assert.Throws<PlaceRemovedException>(() => files.OpenToWrite(Path.Combine(place, "log.txt")).Dispose()),
                Assert.Throws<PlaceRemovedException>(() => files.CopyFile(source, Path.Combine(place, "copy.txt"))),
                await Assert.ThrowsAsync<PlaceRemovedException>(() => files.WriteAllBytesAtomicAsync(Path.Combine(place, "bytes.json"), [1], TestContext.Current.CancellationToken)),
            ];

            Assert.Equal(
                new[] { "result.json", "stream.jsonl", "turns.jsonl", "log.txt", "copy.txt", "bytes.json" }.Select(name => $"'{place}' was removed, and is not made again, so '{Path.Combine(place, name)}' at or beneath it was not made"),
                met.Select(removed => removed.Message));
            Assert.All(met, removed => Assert.True(removed.InnerException is { } failed && KnownCauses.FileFailure(failed), removed.InnerException?.ToString()));
            Assert.False(Directory.Exists(run));
        }
    }

    /// <summary>
    /// A put in place beneath a place held made once that fails once the place is gone - a directory moved there whole, a
    /// file renamed over one there - is the place's removal, the failure kept as its cause, as every other write's is, what
    /// was to be put left where it stood: the seam's one sentence true of every write member. Red where the put in place's
    /// failure is raised as it came (PhysicalFileSystem.PutInPlaceAsync).
    /// </summary>
    [Fact]
    public async Task APutInPlaceBeneathAPlaceHeldMadeOnce_ThatFailsOnceItIsGone_IsItsRemoval()
    {
        using var temp = new TempDirectory();
        var files = Create();
        var run = temp.Combine("r1");
        var place = Path.Combine(run, "asks", "s1");
        var file = temp.WriteFile("source.txt", "renamed");
        var directory = temp.Combine("moved");
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(place);

        using (files.MadeOnce(place))
        {
            Directory.Delete(run, recursive: true);

            PlaceRemovedException[] met =
            [
                await Assert.ThrowsAsync<PlaceRemovedException>(() => files.MoveDirectoryAsync(directory, Path.Combine(place, "moved"), TestContext.Current.CancellationToken)),
                await Assert.ThrowsAsync<PlaceRemovedException>(() => files.ReplaceFileAsync(file, Path.Combine(place, "result.json"), TestContext.Current.CancellationToken)),
            ];

            Assert.Equal(
                new[] { "moved", "result.json" }.Select(name => $"'{place}' was removed, and is not made again, so '{Path.Combine(place, name)}' at or beneath it was not made"),
                met.Select(removed => removed.Message));
            Assert.All(met, removed => Assert.True(removed.InnerException is { } failed && KnownCauses.FileFailure(failed), removed.InnerException?.ToString()));
            Assert.Equal((true, true, false), (Directory.Exists(directory), File.Exists(file), Directory.Exists(run)));
        }
    }

    /// <summary>
    /// A whole write beneath a place held made once whose place is removed as it writes - its directory made, its temporary
    /// open, the place gone before the put in place - is the place's removal, nothing of it left: Linux and macOS let a
    /// directory go with a file open in it; and the next whole write there, of a stream or of bytes, the one body of both,
    /// meets the same removal at its directory's make, naming the file it was to write. Red where the put in place's failure
    /// is raised as it came, and where the make's removal names the directory or the byte write is a body of its own
    /// (PhysicalFileSystem.WholeAsync).
    /// </summary>
    [Fact]
    public async Task AWholeWriteWhosePlaceIsRemovedAsItWrites_IsThePlacesRemoval()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows removes no directory a file open in it holds.");

        using var temp = new TempDirectory();
        var files = Create();
        var run = temp.Combine("r1");
        var place = Path.Combine(run, "asks", "s1");
        var result = Path.Combine(place, "result.json");
        Directory.CreateDirectory(place);

        using (files.MadeOnce(place))
        {
            var removed = Assert.Throws<PlaceRemovedException>(() => files.WriteAtomic(
                result,
                stream =>
                {
                    stream.WriteByte(1);
                    Directory.Delete(run, recursive: true);
                },
                TestContext.Current.CancellationToken));

            Assert.Equal($"'{place}' was removed, and is not made again, so '{result}' at or beneath it was not made", removed.Message);
            Assert.False(Directory.Exists(run));

            PlaceRemovedException[] after =
            [
                Assert.Throws<PlaceRemovedException>(() => files.WriteAtomic(result, stream => stream.WriteByte(1), TestContext.Current.CancellationToken)),
                await Assert.ThrowsAsync<PlaceRemovedException>(() => files.WriteAllBytesAtomicAsync(result, [1], TestContext.Current.CancellationToken)),
            ];

            Assert.All(after, met => Assert.Equal(removed.Message, met.Message));
            Assert.False(Directory.Exists(run));
        }
    }

    /// <summary>A whole read of a file's bytes stops when asked, rather than reading the rest of the file.</summary>
    [Fact]
    public async Task ReadAllBytesAsync_StopsWhenAsked()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("large.bin", new string('a', 1 << 20));
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().ReadAllBytesAsync(path, stopped.Token));
    }

    /// <summary>A file read as text is UTF-8, its byte order mark left out, unless a byte order mark says it is another encoding.</summary>
    [Fact]
    public void ReadAllText_ReadsUtf8_OrTheEncodingAByteOrderMarkNames()
    {
        using var temp = new TempDirectory();
        var plain = temp.Combine("plain.txt");
        var marked = temp.Combine("marked.txt");
        var wide = temp.Combine("wide.txt");
        File.WriteAllBytes(plain, Encoding.UTF8.GetBytes("a\u00E7\u00E3o"));
        File.WriteAllBytes(marked, [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("a\u00E7\u00E3o")]);
        File.WriteAllBytes(wide, [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes("a\u00E7\u00E3o")]);

        Assert.Equal("a\u00E7\u00E3o", Create().ReadAllText(plain));
        Assert.Equal("a\u00E7\u00E3o", Create().ReadAllText(marked));
        Assert.Equal("a\u00E7\u00E3o", Create().ReadAllText(wide));
    }

    /// <summary>
    /// A build directory linked onto another filesystem is measured there, and named by it: measured through the
    /// path as written, it was the room of the filesystem the link sits on.
    /// </summary>
    [Fact]
    public void SpaceAt_FollowsALinkOntoAnotherFilesystem()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && Directory.Exists("/dev/shm"), "Linux keeps a filesystem of its own at /dev/shm.");

        using var temp = new TempDirectory();
        var elsewhere = Path.Combine("/dev/shm", "dss-harness-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(elsewhere);

        try
        {
            Directory.CreateSymbolicLink(temp.Combine("build"), elsewhere);

            var room = Create().SpaceAt(Path.Combine(temp.Combine("build"), "arm64-gcc-debug"));

            Assert.Equal("/dev/shm", room.Filesystem);
        }
        finally
        {
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    /// <summary>
    /// A directory this user cannot read counts as nothing, rather than ending the count: a leftover of a build run
    /// as another user once failed every clean of the build directory it was in, dry runs among them.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void DirectorySize_CountsADirectoryItCannotRead_AsNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Mode bits say who may read a directory on Linux and macOS.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "a.bin"), new string('a', 1000));
        temp.WriteFile(Path.Combine("tree", "locked", "b.bin"), new string('b', 24));
        var tree = temp.Combine("tree");
        var locked = Path.Combine(tree, "locked");

        File.SetUnixFileMode(locked, UnixFileMode.None);

        try
        {
            // Root reads it all the same.
            Assert.Contains(Create().DirectorySize(tree), new[] { 1000L, 1024L });
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// A directory removed as it is measured holds nothing, and ends no measure: one listed in the directory above it and gone
    /// before its own listing - the files beside it, and what the directories after it hold, still counted - and the directory
    /// asked of itself, gone since it was looked at. Red where the measure raises that the directory is not there.
    /// </summary>
    [Fact]
    public void DirectorySize_OfADirectoryGoneAsItIsListed_IsNothing_TheRestStillCounted()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");

        temp.WriteFile(Path.Combine("tree", "a.bin"), new string('a', 1000));

        foreach (var name in new[] { "first", "second" })
        {
            temp.WriteFile(Path.Combine("tree", name, "below", "b.bin"), new string('b', 24));
        }

        var went = new List<string>();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create())
        {
            Measuring = directory =>
            {
                // The first directory below the tree, whichever of the two the system lists first.
                if (went.Count == 0 && Path.GetDirectoryName(directory) == tree)
                {
                    went.Add(directory);
                    Directory.Delete(directory, recursive: true);
                }
            },
        };

        Assert.Equal(1024, files.DirectorySize(tree));
        Assert.False(Directory.Exists(Assert.Single(went)));

        var gone = new PhysicalFileSystem(FilePermissionsFactory.Create()) { Measuring = directory => Directory.Delete(directory, recursive: true) };

        Assert.Equal(0, gone.DirectorySize(tree));
        Assert.Contains(
            Prose.Words("while one gone by the time it is listed - the directory, or one below it, removed as it is measured - holds nothing, and ends no measure"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory whose own listing this user is refused is never measured as holding nothing: the refusal is raised, as
    /// every listing raises it, for its caller to answer in its own shape - a clean says the directory could not be measured,
    /// never that it held nothing - while a directory below it this user cannot read still counts as nothing
    /// (<see cref="DirectorySize_CountsADirectoryItCannotRead_AsNothing"/>). Red where the measure takes a listing that
    /// failed for an empty one.
    /// </summary>
    [Fact]
    public void DirectorySize_OfADirectoryThatCannotBeListed_RaisesWhy_NeverAMeasureOfNothing()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "a.bin"), new string('a', 1000));
        var tree = temp.Combine("tree");
        using var closed = TestLinks.Unlisted(tree);

        Assert.SkipWhen(closed is null, "This user lists every directory, as root reads past a mode.");

        var listing = Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFileSystemEntries(tree));

        Assert.Equal(listing.Message, Assert.Throws<UnauthorizedAccessException>(() => Create().DirectorySize(tree)).Message);
        Assert.Contains(
            Prose.Words(
                "a directory's size is never measured as nothing where the look at it or its own listing failed, nor past a place "
                + $"whose way cannot be told, on either file system (`{nameof(IFileSystem)}.{nameof(IFileSystem.DirectorySize)}`, "
                + "raised for each caller to answer in its own shape)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The room on a filesystem is measured where the path is, or - for a directory not made yet - where the
    /// nearest directory above it is, which is the filesystem it will be made on; and named by where that
    /// filesystem is mounted, above the path.
    /// </summary>
    [Fact]
    public void SpaceAt_MeasuresTheFilesystem_OfTheNearestDirectoryThatExists()
    {
        using var temp = new TempDirectory();
        var here = Create().SpaceAt(temp.Path);
        var notYet = Create().SpaceAt(temp.Combine(Path.Combine("not", "made", "yet")));

        Assert.True(here.TotalBytes > 0, $"a filesystem of {here.TotalBytes} bytes");
        Assert.InRange(here.FreeBytes, 0, here.TotalBytes);
        Assert.Equal(here.Filesystem, notYet.Filesystem);
        Assert.Equal(here.TotalBytes, notYet.TotalBytes);
        Assert.StartsWith(
            here.Filesystem,
            Path.GetFullPath(temp.Path),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// A drive is named as Windows spells it, whichever case a path gave it: named as written, 'c:\' where somebody typed
    /// it so, one drive was two filesystems to every claim on its room, and each claim counted nothing against the other.
    /// </summary>
    [Fact]
    public void SpaceAt_NamesADrive_WhicheverCaseThePathSpelledIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names a filesystem by a drive letter.");

        using var temp = new TempDirectory();
        var path = Path.GetFullPath(temp.Path);
        var lower = char.ToLowerInvariant(path[0]) + path[1..];
        var upper = char.ToUpperInvariant(path[0]) + path[1..];

        Assert.Equal(Create().SpaceAt(upper).Filesystem, Create().SpaceAt(lower).Filesystem);
        Assert.Equal(Path.GetPathRoot(upper), Create().SpaceAt(lower).Filesystem);
    }

    /// <summary>A directory moves whole, and what it held is where it went.</summary>
    [Fact]
    public async Task MoveDirectory_MovesItWhole()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("from", "sub", "file.txt"), "x");

        await Create().MoveDirectoryAsync(temp.Combine("from"), temp.Combine("to"), TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(temp.Combine("from")));
        Assert.True(File.Exists(temp.Combine(Path.Combine("to", "sub", "file.txt"))));
    }

    /// <summary>
    /// A directory whose move another program refuses by holding a file in it - on Windows, a file open sharing no
    /// deletion - is moved once the holder lets go, the wait told and naming the held file; elsewhere, where no hold
    /// refuses a rename, it moves at once, nothing told. Red where a directory's move is not waited out for a hold
    /// (PhysicalFileSystem.MoveDirectoryAsync, by ReplaceWithAsync and HolderOf).
    /// </summary>
    [Fact]
    public async Task MoveDirectory_RefusedForAHeldFileInIt_IsWaitedOut_AndMovesOnceItIsLetGo()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("from", "sub", "file.txt"), "x");

        var told = new List<string>();
        var holder = new FileStream(temp.Combine(Path.Combine("from", "sub", "file.txt")), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        try
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create(), wait =>
            {
                told.Add(wait.Line());
                holder.Dispose();
            });

            await files.MoveDirectoryAsync(temp.Combine("from"), temp.Combine("to"), TestContext.Current.CancellationToken);
        }
        finally
        {
            await holder.DisposeAsync();
        }

        Assert.Equal(
            (false, true, OperatingSystem.IsWindows() ? 1 : 0),
            (Directory.Exists(temp.Combine("from")), File.Exists(temp.Combine(Path.Combine("to", "sub", "file.txt"))), told.Count));
        Assert.All(told, line => Assert.Contains(Path.Combine("from", "sub", "file.txt"), line, StringComparison.Ordinal));
    }

    /// <summary>
    /// A directory moved to where a directory stands is refused at once, nothing waited or told, both left as they were.
    /// Red where a destination that stands is waited on (PhysicalFileSystem.ReplaceWithAsync, as MoveDirectoryAsync takes it).
    /// </summary>
    [Fact]
    public async Task MoveDirectory_ToWhereADirectoryStands_IsRefusedAtOnce()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("from", "file.txt"), "x");
        temp.WriteFile(Path.Combine("to", "other.txt"), "y");

        var told = new List<string>();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create(), wait => told.Add(wait.Line()));

        await Assert.ThrowsAsync<IOException>(() => files.MoveDirectoryAsync(temp.Combine("from"), temp.Combine("to"), TestContext.Current.CancellationToken));
        Assert.Equal(
            (true, true, 0),
            (File.Exists(temp.Combine(Path.Combine("from", "file.txt"))), File.Exists(temp.Combine(Path.Combine("to", "other.txt"))), told.Count));
    }

    /// <summary>
    /// On Windows, a directory moved whole while another program holds a file in it, sharing no deletion, whose caller asks
    /// it to stop as the wait for the holder begins, stops: the wait ends as asked, raised as a stop that says what it left
    /// undone - nothing put at the destination, and what the move waited on (StoppedLeavingException.Undone) - the directory
    /// where it was with what it held - never waiting on until the holder lets go, which it does at the second wait told, so a
    /// wait the stop never reaches ends in a move that went through, never in a row that waits for ever. Driven from the
    /// wait being told, so no time of the machine's is waited. Red where the stop asked is not handed to the wait
    /// (PhysicalFileSystem.MoveDirectoryAsync), or the stop says nothing of the move it left undone (PhysicalFileSystem.ReplaceWithAsync).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AMoveOfADirectoryWaitingOnAHolder_EndsWhenItsCallerAsksItToStop_TheDirectoryWhereItWas()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to move a directory while a file in it is held without its deletion shared.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("from", "sub", "file.txt"), "x");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var told = new List<string>();
        var holder = new FileStream(temp.Combine(Path.Combine("from", "sub", "file.txt")), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Exception? ended;

        try
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create(), wait =>
            {
                told.Add(wait.Line());
                LetGoAtTheSecond(told.Count, stop, [holder]);
            });

            ended = await Record.ExceptionAsync(() => files.MoveDirectoryAsync(temp.Combine("from"), temp.Combine("to"), stop.Token));
        }
        finally
        {
            await holder.DisposeAsync();
        }

        var leaving = Assert.IsType<StoppedLeavingException>(ended);
        var to = temp.Combine("to");

        Assert.Equal(
            $"nothing was put at '{to}', which stands as it stood: the stop came as the put waited to try again - {CauseTold(Assert.Single(told), to)}",
            leaving.Undone);
        Assert.Equal(
            (true, false),
            (File.Exists(temp.Combine(Path.Combine("from", "sub", "file.txt"))), Directory.Exists(to)));
    }

    /// <summary>
    /// On Windows, what holds an entry against its deletion is found, and what a deletion goes through is not: a
    /// file open without sharing its deletion is held, though it shares writing, and so is a read-only one; a file
    /// open sharing its deletion, a watcher on a directory and a read-only file nobody has open are not. Nothing
    /// held is nothing found, and neither is a directory that is not there.
    /// </summary>
    [Fact]
    public void FindHeld_FindsAFileOpenWithoutSharingItsDeletion_AndNothingADeletionGoesThrough()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete what another program holds.");

        using var temp = new TempDirectory();
        var held = temp.WriteFile(Path.Combine("tree", "sub", "held.txt"), "x");
        var shared = temp.WriteFile(Path.Combine("tree", "sub", "shared.txt"), "x");
        var readOnly = temp.WriteFile(Path.Combine("tree", "read-only.txt"), "x");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var tree = temp.Combine("tree");

        try
        {
            Assert.Empty(Create().FindHeld(tree, TestContext.Current.CancellationToken));
            Assert.Empty(Create().FindHeld(temp.Combine("absent"), TestContext.Current.CancellationToken));

            using (new FileStream(shared, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (new FileSystemWatcher(Path.Combine(tree, "sub")) { EnableRaisingEvents = true })
            {
                Assert.Empty(Create().FindHeld(tree, TestContext.Current.CancellationToken));

                using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var found = Assert.Single(Create().FindHeld(tree, TestContext.Current.CancellationToken));

                    PathAssert.Same(held, found.Path);
                    Assert.Equal(new Win32Exception(SharingViolation).Message, found.Reason);
                }

                // A read-only file refuses writing to anyone, which is no hold; open without sharing its deletion, it is.
                using (new FileStream(readOnly, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    PathAssert.Same(readOnly, Assert.Single(Create().FindHeld(tree, TestContext.Current.CancellationToken)).Path);
                }
            }
        }
        finally
        {
            File.SetAttributes(readOnly, FileAttributes.Normal);
        }
    }

    /// <summary>
    /// On Windows, a directory that is another process's current directory is held - the one looked through, or one
    /// under it - and so is a file a program is running from, though it shares its deletion; none once the process
    /// has ended.
    /// </summary>
    [Fact]
    public void FindHeld_FindsADirectoryAProcessRunsIn_AndAProgramRunningFromTheTree()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete what another program holds.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "cwd", "file.txt"), "x");
        var tree = temp.Combine("tree");
        var directory = Path.Combine(tree, "cwd");
        var program = Path.Combine(tree, "bin", "waits.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.Copy(Ping, program);

        foreach (var current in new[] { tree, directory })
        {
            using (Waiting.In(current))
            {
                PathAssert.Same(current, Assert.Single(Create().FindHeld(tree, TestContext.Current.CancellationToken)).Path);
            }

            Assert.Empty(HeldOnceLetGo(tree));
        }

        using (Waiting.Running(program, temp.Path))
        {
            PathAssert.Same(program, Assert.Single(Create().FindHeld(tree, TestContext.Current.CancellationToken)).Path);
        }

        Assert.Empty(HeldOnceLetGo(tree));
    }

    /// <summary>
    /// On Windows, a link in the tree is asked about as itself, which is what a deletion removes, and never through:
    /// where it leads, another process's current directory holding a file open, is no part of the tree.
    /// </summary>
    [Fact]
    public void FindHeld_AsksALinkAboutItself_NeverWhereItLeads()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete what another program holds.");

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var outside = temp.Combine("outside");
        var held = temp.WriteFile(Path.Combine("outside", "held.txt"), "x");
        Directory.CreateDirectory(tree);
        TestLinks.Junction(Path.Combine(tree, "out"), outside);

        using (Waiting.In(outside))
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // Held where it leads, and nothing of it through the link.
            Assert.Equal(2, Create().FindHeld(outside, TestContext.Current.CancellationToken).Count);
            Assert.Empty(Create().FindHeld(tree, TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// On Windows, a program starting in a directory while the directory is looked at is refused it as its own, and
    /// runs holding nothing there, so no later look finds it.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void FindHeld_FindsNothingOfAProgramStartedInADirectoryWhileItWasLookedAt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete what another program holds.");

        using var temp = new TempDirectory();
        var directory = temp.Combine("tree");
        Directory.CreateDirectory(directory);

        Waiting started;

        // Opened as a look opens it, and let go once the program has set itself up.
        using (var look = Win32Files.Open(directory, DeleteAccess, Win32Files.BackupSemantics))
        {
            Assert.False(look.IsInvalid);
            started = Waiting.In(directory);
        }

        using (started)
        {
            Assert.Empty(Create().FindHeld(directory, TestContext.Current.CancellationToken));
        }
    }

    /// <summary>On Windows, a file held deeper than the 260 characters a path is read to without a prefix is found.</summary>
    [Fact]
    public void FindHeld_FindsAFileHeldDeeperThanTheShortPathLimit()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete what another program holds.");

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var held = Path.Combine([tree, .. Enumerable.Repeat(new string('d', 50), 6), "held.txt"]);
        Directory.CreateDirectory(Path.GetDirectoryName(held)!);
        File.WriteAllText(held, "x");

        Assert.True(held.Length > 260, $"'{held}' is not deeper than the short path limit.");

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            PathAssert.Same(held, Assert.Single(Create().FindHeld(tree, TestContext.Current.CancellationToken)).Path);
        }
    }

    /// <summary>
    /// A path is written as Windows reads it past 260 characters: a drive path and a UNC path each with the prefix it
    /// takes, and a path that already names a device, by either separator, or is from a root its text cannot place, left as
    /// it is. The prefix turns off Windows'
    /// own tidying of a path, so a '.' or '..' part is resolved, and a forward slash made a backslash, first - and a name
    /// ending in a dot, which only the prefix reaches, is kept.
    /// </summary>
    [Theory]
    [SupportedOSPlatform("windows")]
    [InlineData(@"C:\repo\.worktrees\a", @"\\?\C:\repo\.worktrees\a")]
    [InlineData(@"C:\repo\tree\..\copy-1\data", @"\\?\C:\repo\copy-1\data")]
    [InlineData(@"C:/repo/./tree/", @"\\?\C:\repo\tree")]
    [InlineData(@"C:\repo\name.", @"\\?\C:\repo\name.")]
    [InlineData(@"\\server\share\repo\..\other", @"\\?\UNC\server\share\other")]
    [InlineData(@"\\server\share\repo", @"\\?\UNC\server\share\repo")]
    [InlineData(@"\\?\C:\repo", @"\\?\C:\repo")]
    [InlineData(@"\\.\C:\repo", @"\\.\C:\repo")]
    [InlineData(@"\??\C:\repo", @"\??\C:\repo")]
    [InlineData(@"\??\UNC\machine.invalid\share", @"\??\UNC\machine.invalid\share")]
    [InlineData("//./C:/repo", "//./C:/repo")]
    [InlineData(@"\?repo", @"\?repo")]
    public void Extended_WritesAPathAsWindowsReadsItPastTheShortLimit(string path, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a path this way.");

        Assert.Equal(expected, Win32Files.Extended(path));
    }

    /// <summary>
    /// On Windows, a volume or a Windows that cannot rename as POSIX does - each error it answers so with - and a file to go
    /// to another volume are handed back to Windows' own rename, nothing renamed meanwhile; and a rename Windows refuses is
    /// raised of the type the runtime's own file calls raise, naming where the file was to go: a file not there a
    /// <see cref="FileNotFoundException"/>, a folder on the way not there - or an entry on it that is no directory - a
    /// <see cref="DirectoryNotFoundException"/> - a source gone, or its folder, so too -, a path too long a <see cref="PathTooLongException"/>, an aborted call the
    /// caller's stop - an <see cref="OperationCanceledException"/> on its token - only where the stop it hands is given, any
    /// other - the abort while that stop stands among them - an <see cref="IOException"/> whose HRESULT is the runtime's for
    /// the error, one already an HRESULT as it is, of any facility - so a caller tells a file gone from a refusal by its
    /// type, and a hold by its HRESULT. Red where any other carries the bare error as its HRESULT, or one already an HRESULT
    /// is made the Win32 facility's, or where an abort is a stop whatever the caller's stop says.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void TryReplace_HandsAVolumeThatCannotRenameAsPosixBackToWindowsOwnRename()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows renames through a handle's information.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");

        foreach (var unsupported in new[] { 1, 17, 50, 87 })
        {
            Assert.False(Win32Files.TryReplace(source, destination, (_, _) => unsupported, TestContext.Current.CancellationToken), $"error {unsupported} was not handed back to Windows' own rename");
        }

        Assert.Equal(("new", "old"), (File.ReadAllText(source), File.ReadAllText(destination)));

        var refused = Assert.Throws<UnauthorizedAccessException>(() => Win32Files.TryReplace(source, destination, (_, _) => 5, TestContext.Current.CancellationToken));

        Assert.Equal($"{new Win32Exception(5).Message} : '{destination}'", refused.Message);
        Assert.Equal(
            [
                (SharingViolationResult, $"{new Win32Exception(SharingViolation).Message} : '{destination}'"),
                (unchecked((int)0x80070021), $"{new Win32Exception(33).Message} : '{destination}'"),
                (unchecked((int)0x80070050), $"{new Win32Exception(80).Message} : '{destination}'"),
                (SharingViolationResult, $"{new Win32Exception(SharingViolationResult).Message} : '{destination}'"),
                (unchecked((int)0x80004005), $"{new Win32Exception(unchecked((int)0x80004005)).Message} : '{destination}'"),
                (unchecked((int)0x800703E3), $"{new Win32Exception(995).Message} : '{destination}'"),
            ],
            new[] { SharingViolation, 33, 80, SharingViolationResult, unchecked((int)0x80004005), 995 }.Select(error =>
                Assert.Throws<IOException>(() => Win32Files.TryReplace(source, destination, (_, _) => error, TestContext.Current.CancellationToken)) is var raised ? (raised.HResult, raised.Message) : default));
        Assert.Equal($"{new Win32Exception(206).Message} : '{destination}'", Assert.Throws<PathTooLongException>(() => Win32Files.TryReplace(source, destination, (_, _) => 206, TestContext.Current.CancellationToken)).Message);

        using (var stopped = new CancellationTokenSource())
        {
            // The abort met once the caller's own stop is given is that stop, on its token.
            stopped.Cancel();
            var stop = Assert.Throws<OperationCanceledException>(() => Win32Files.TryReplace(source, destination, (_, _) => 995, stopped.Token));

            Assert.Equal(($"{new Win32Exception(995).Message} : '{destination}'", stopped.Token), (stop.Message, stop.CancellationToken));
        }

        var gone = Assert.Throws<FileNotFoundException>(() => Win32Files.TryReplace(source, destination, (_, _) => 2, TestContext.Current.CancellationToken));

        Assert.Equal(($"{new Win32Exception(2).Message} : '{destination}'", destination), (gone.Message, gone.FileName));
        Assert.Equal($"{new Win32Exception(3).Message} : '{destination}'", Assert.Throws<DirectoryNotFoundException>(() => Win32Files.TryReplace(source, destination, (_, _) => 3, TestContext.Current.CancellationToken)).Message);
        Assert.Equal($"{new Win32Exception(267).Message} : '{destination}'", Assert.Throws<DirectoryNotFoundException>(() => Win32Files.TryReplace(source, destination, (_, _) => 267, TestContext.Current.CancellationToken)).Message);

        var none = temp.Combine("none.json");
        var nowhere = temp.Combine("none", "new.json");

        Assert.Equal(none, Assert.Throws<FileNotFoundException>(() => Win32Files.TryReplace(none, destination, TestContext.Current.CancellationToken)).FileName);
        Assert.Throws<DirectoryNotFoundException>(() => Win32Files.TryReplace(nowhere, destination, TestContext.Current.CancellationToken));
        Assert.Equal(("new", "old"), (File.ReadAllText(source), File.ReadAllText(destination)));
    }

    /// <summary>
    /// On Windows, the system's abort of a file call (ERROR_OPERATION_ABORTED), which the runtime raises as a stop whoever
    /// asked for one, is read by the one reading of a failed Windows file call
    /// (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>) as the caller's stop only where the caller's own token
    /// is cancelled - an <see cref="OperationCanceledException"/> on that token, in Windows' words naming the path - and
    /// otherwise as a failure like any other: an <see cref="IOException"/> in Windows' words with the runtime's HRESULT,
    /// naming the path refused - a call that takes no token, as a held directory's and the open of what a path names, always
    /// so - which every catch of a file failure takes as one, so no command ends as interrupted for a stop nobody gave. Red
    /// where an abort is a stop whatever the caller's token says, or never one.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void TheSystemsAbortOfAWindowsFileCall_IsTheCallersStopOnlyWhereItsOwnTokenIsCancelled()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only a Windows file call is read by Windows' words and HRESULTs.");

        using var temp = new TempDirectory();
        using var stopped = new CancellationTokenSource();
        var path = temp.Combine("file.txt");
        var said = $"{new Win32Exception(Win32Files.OperationAborted).Message} : '{path}'";
        stopped.Cancel();

        foreach (var failed in new[] { Win32Files.Failed(Win32Files.OperationAborted, path, CancellationToken.None), Win32Files.Failed(Win32Files.OperationAborted, path, TestContext.Current.CancellationToken) })
        {
            var refused = Assert.IsType<IOException>(failed);

            Assert.Equal((said, unchecked((int)0x800703E3), path, true), (refused.Message, refused.HResult, Win32Files.RefusedPath(refused), KnownCauses.FileFailure(refused)));
        }

        var stop = Assert.IsType<OperationCanceledException>(Win32Files.Failed(Win32Files.OperationAborted, path, stopped.Token));

        Assert.Equal((said, stopped.Token), (stop.Message, stop.CancellationToken));
    }

    /// <summary>
    /// On Windows, a file a held directory cannot open because another program holds it - a sharing violation - is raised
    /// as the runtime's own file calls raise it, by the one reading of a failed Windows call
    /// (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>): Windows' words naming the file, and the runtime's HRESULT, so it is read as a
    /// hold (<see cref="WindowsHolds.HeldBy"/>) as one the runtime raises is. Red where a held directory's failure has a
    /// reading of its own - other words, or the bare error as its HRESULT.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AFileAHeldDirectoryCannotOpenForAnotherProgramsHold_IsRaisedAsTheRuntimeRaisesIt_AndReadAsAHold()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses an open for another program's hold.");

        using var temp = new TempDirectory();
        var file = temp.WriteFile("held.txt", "x");

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var held = HeldDirectory.Hold(temp.Path, temp.Path, make: false))
        {
            var refused = Assert.Throws<IOException>(() => held.OpenRead("held.txt"));

            Assert.Equal(($"{new Win32Exception(SharingViolation).Message} : '{file}'", true), (refused.Message, WindowsHolds.HeldBy(refused)));
        }
    }

    /// <summary>
    /// A file put in place by a caller already asked to stop is put there all the same, on every system: a stop ends only a
    /// wait after a refused rename, never the first try. Red where the stop is asked before the first rename
    /// (Retrying.RunAsync, or PhysicalFileSystem.ReplaceFileAsync of its own).
    /// </summary>
    [Fact]
    public async Task ReplaceFile_AskedAfterItsCallerStopped_IsMadeStill()
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        stop.Cancel();

        await Create().ReplaceFileAsync(source, destination, stop.Token);

        Assert.Equal((false, "new"), (File.Exists(source), File.ReadAllText(destination)));
    }

    /// <summary>
    /// A rename Windows refuses because the old file is held by a holder that shares no deletion - a scanner's brief look
    /// at a file nobody here holds - is refused by the rename itself at once, raised as the runtime's own file calls raise
    /// it: waiting it out is the write's own, the one bounded wait every replace takes.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void TryReplace_RefusesAHeldDestinationAtOnce_TheWaitBeingTheWritesOwn()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows renames through a handle's information.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");

        using (new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.Equal(SharingViolationResult, Assert.Throws<IOException>(() => Win32Files.TryReplace(source, destination, TestContext.Current.CancellationToken)).HResult);
        }

        Assert.True(Win32Files.TryReplace(source, destination, TestContext.Current.CancellationToken));
        Assert.Equal("new", File.ReadAllText(destination));
    }

    /// <summary>
    /// On Windows, a rename refused by a holder - a sharing violation, which Windows reports while another program holds
    /// the file there or the one just written - is tried again for as long as the holder holds, past any count of tries:
    /// forty refusals and then a rename that lands. Each wait is told as it begins, naming the files held - either of the
    /// two, where the refusal, as the runtime's own move's, names none - and the system's words, how long the rename has
    /// waited, and when it tries again - the waits doubling from ten milliseconds to one second, and never past it.
    /// </summary>
    [Fact]
    public async Task AHeldRename_IsRetriedWhileHeld_Naming()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename for another program's hold.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(destination, "old");
        const string Held = "The process cannot access the file because it is being used by another process.";
        var calls = 0;

        var (refused, told) = await RenamedAsync(source, destination, (_, _) =>
        {
            if (++calls <= 40)
            {
                throw new IOException(Held, unchecked((int)0x80070020));
            }
        });

        Assert.Null(refused);
        Assert.Equal(41, calls);
        Assert.Equal(
            [
                .. Enumerable.Range(0, 40).Select(wait =>
                {
                    var waited = LedgerReport.FormatDuration(Waits.SaidEvery * wait);
                    var next = LedgerReport.FormatDuration(wait < 7 ? TimeSpan.FromMilliseconds(10 << wait) : Waits.LooksAgainEvery);

                    return $"{(waited.Length == 0 ? "waits for" : $"has waited {waited} for")} the rename over '{destination}': "
                        + $"another program holds '{source}' or '{destination}' ({Held.TrimEnd('.')}); {(next is "" or "0s" ? "tries again now" : $"tries again in {next}")}";
                }),
            ],
            told);
    }

    /// <summary>
    /// On Windows, a rename over a file held for a minute and a half is made within a second of the holder letting go, however
    /// long the waits before it, and said as it begins to wait, after five seconds and then not for five minutes: red where
    /// the waits go on doubling, whose look at a minute and twenty-two seconds is followed by none for as long again.
    /// </summary>
    [Fact]
    public async Task ARenameOverAFileHeldLong_IsMadeWithinASecondOfItsLettingGo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename for another program's hold.");

        using var temp = new TempDirectory();
        var (source, destination) = (temp.Combine("new.json"), temp.Combine("record.json"));
        var (clock, letGo) = (new TimerClock(), TimeSpan.FromSeconds(90));
        var (told, made) = (new List<TimeSpan>(), TimeSpan.Zero);

        async Task<bool> Renamed()
        {
            await PhysicalFileSystem.ReplaceWithAsync(
                source,
                destination,
                (_, _, _) =>
                {
                    if (clock.Moved < letGo)
                    {
                        throw new IOException("The process cannot access the file because it is being used by another process.", unchecked((int)0x80070020));
                    }

                    made = clock.Moved;
                },
                wait => told.Add(wait.Waited),
                clock,
                TestContext.Current.CancellationToken);

            return true;
        }

        await ClockDrive.UntilEndedAsync(clock, Renamed(), TimeSpan.FromMilliseconds(10), mostSteps: 20_000, TestContext.Current.CancellationToken);

        Assert.InRange(made, letGo, letGo + Waits.LooksAgainEvery);
        Assert.Equal([TimeSpan.Zero, Waits.SaidSoon], told.Select(waited => TimeSpan.FromSeconds(Math.Floor(waited.TotalSeconds))));
    }

    /// <summary>
    /// A wait for a file another process has open names that process from its second line on, by its id and name, as Windows
    /// says it, and the rename lands once that process ends. Red where the line says no more than that a program holds it.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AWaitForAFileAnotherProcessHolds_NamesThatProcess()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows alone says which process has a file open.");

        using var temp = new TempDirectory();
        var (source, destination) = (temp.WriteFile("new.json", "new"), temp.WriteFile("record.json", "old"));
        var start = TestHost.StartOf(TestHost.ChildRequest("hold-file", destination));
        start.RedirectStandardOutput = true;
        using var holder = System.Diagnostics.Process.Start(start)!;
        var told = new List<WaitTold>();

        try
        {
            Assert.Equal("held", await holder.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

            var clock = new TimerClock();

            async Task<bool> Renamed()
            {
                await PhysicalFileSystem.ReplaceWithAsync(
                    source,
                    destination,
                    PhysicalFileSystem.Replace,
                    wait =>
                    {
                        told.Add(wait);

                        if (told.Count == 2)
                        {
                            holder.Kill();
                            holder.WaitForExit();
                        }
                    },
                    clock,
                    TestContext.Current.CancellationToken);

                return true;
            }

            await ClockDrive.UntilEndedAsync(clock, Renamed(), Waits.SaidSoon, mostSteps: 100, TestContext.Current.CancellationToken);
        }
        finally
        {
            if (!holder.HasExited)
            {
                holder.Kill();
            }
        }

        Assert.Equal([null, $"pid {holder.Id} ({Path.GetFileNameWithoutExtension(TestHost.StartOf(TestHost.ChildRequest("hold-file", destination)).FileName)})"], told.Select(wait => wait.Holder));
        Assert.Equal("new", File.ReadAllText(destination));
    }

    /// <summary>
    /// On Windows, a sharing violation the rename itself raises (<see cref="Win32Files.TryReplace(string, string, CancellationToken)"/>) whose
    /// holder has let go before the look is read as a hold, as one the runtime raises is - waited out for as long as it
    /// comes back, each wait told naming the file and Windows' words, never raised after one more try - and the rename
    /// lands once it lets go. Red where the rename's refusal carries the bare error as its HRESULT.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ASharingViolationTheRenameItselfRaises_IsWaitedOutAsAHold()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows renames through a handle's information.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        var calls = 0;

        var (refused, told) = await RenamedAsync(source, destination, (from, to) =>
        {
            if (++calls <= 3)
            {
                Win32Files.TryReplace(from, to, (_, _) => SharingViolation, TestContext.Current.CancellationToken);
            }

            PhysicalFileSystem.Replace(from, to, TestContext.Current.CancellationToken);
        });

        var said = $"{new Win32Exception(SharingViolation).Message} : '{destination}'";

        Assert.Null(refused);
        Assert.Equal(4, calls);
        Assert.Equal(
            [
                $"waits for the rename over '{destination}': another program holds '{destination}' ({said}); tries again now",
                $"has waited 5m00s for the rename over '{destination}': another program holds '{destination}' ({said}); tries again now",
                $"has waited 10m00s for the rename over '{destination}': another program holds '{destination}' ({said}); tries again now",
            ],
            told);
        Assert.Equal((false, "new"), (File.Exists(source), File.ReadAllText(destination)));
    }

    /// <summary>
    /// On Windows, a rename whose open of the file just written is refused for a sharing violation, its holder gone before
    /// the look, is waited out naming the file Windows refused - that file, never the one it goes over - and lands once it
    /// is let go. Red where the wait names the destination whatever Windows refused.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ARenameWhoseOpenOfTheFileWrittenIsRefusedForAHold_IsWaitedOutNamingThatFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename's open for another program's hold.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        var calls = 0;

        var (refused, told) = await RenamedAsync(source, destination, (from, to) =>
        {
            if (++calls == 1)
            {
                // Held while the rename opens it, let go as its refusal leaves: the look after it finds no holder.
                using var holder = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.None);
                Win32Files.TryReplace(from, to, TestContext.Current.CancellationToken);
            }

            PhysicalFileSystem.Replace(from, to, TestContext.Current.CancellationToken);
        });

        Assert.Null(refused);
        Assert.Equal(2, calls);
        Assert.Equal(
            [$"waits for the rename over '{destination}': another program holds '{source}' ({new Win32Exception(SharingViolation).Message} : '{source}'); tries again now"],
            told);
        Assert.Equal((false, "new"), (File.Exists(source), File.ReadAllText(destination)));
    }

    /// <summary>
    /// A stop given while a rename waits out a hold - the wait begun and told - ends the wait at once, raised as a stop that
    /// says what it left undone and what the rename waited on, nothing renamed: the wait is the caller's to end, however
    /// long the hold would last. A put given no stop of its own stands whatever stop came: the stop of the work it is made
    /// for (<see cref="FileHolds.StoppedBy"/>), given as it waits, never ends its wait, and it lands once the holder lets go
    /// - a record of what already happened, an archive asked for, an index swapped in. Each row ends by a counted drive of
    /// the clock, never by hanging. Red where the wait the rename takes is not on the caller's token, or, given none, ends
    /// at its work's.
    /// </summary>
    [Theory]
    [SupportedOSPlatform("windows")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStopGivenWhileARenameWaitsOutAHold_EndsTheWaitItWasGiven_NeverOneOfAPutGivenNone(bool byTheWork)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename for another program's hold.");

        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new TimerClock();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        var (calls, told) = (0, new List<string>());
        using var work = byTheWork ? FileHolds.StoppedBy(stop.Token) : null;

        async Task<bool> Renamed()
        {
            await PhysicalFileSystem.ReplaceWithAsync(
                source,
                destination,
                (from, to, given) =>
                {
                    // Held at the first try alone: the try after the wait finds the holder gone.
                    if (++calls == 1)
                    {
                        Win32Files.TryReplace(from, to, (_, _) => SharingViolation, given);
                    }

                    PhysicalFileSystem.Replace(from, to, given);
                },
                wait =>
                {
                    told.Add(wait.Line());
                    stop.Cancel();
                },
                clock,
                byTheWork ? CancellationToken.None : stop.Token);

            return true;
        }

        var ended = await Record.ExceptionAsync(() => ClockDrive.UntilEndedAsync(clock, Renamed(), Waits.SaidEvery, mostSteps: 100, TestContext.Current.CancellationToken));
        var held = $"another program holds '{destination}' ({new Win32Exception(SharingViolation).Message} : '{destination}')";

        Assert.Equal([$"waits for the rename over '{destination}': {held}; tries again now"], told);
        Assert.Equal(
            byTheWork
                ? (2, (Type?)null, (string?)null, (string?)null, false, "new")
                : (1, (Type?)typeof(StoppedLeavingException), (string?)$"nothing was put at '{destination}', which stands as it stood: the stop came as the put waited to try again - {held}", (string?)"new", true, "old"),
            (calls, ended?.GetType(), (ended as StoppedLeavingException)?.Undone, File.Exists(source) ? File.ReadAllText(source) : null, File.Exists(source), File.ReadAllText(destination)));
        Assert.Equal(byTheWork ? default : stop.Token, (ended as StoppedLeavingException)?.CancellationToken ?? default);
    }

    /// <summary>
    /// A rename refused the same way on the same state - the same words, the files as they were - is tried once more, after
    /// the first wait, and then its refusal is raised as it was: no wait changes an answer that came twice alike.
    /// </summary>
    [Fact]
    public async Task ARenameRefusedTheSameWayTwice_IsRaisedAsItWas()
    {
        using var temp = new TempDirectory();
        var destination = temp.Combine("record.json");
        File.WriteAllText(destination, "old");
        var calls = 0;

        var (refused, told) = await RenamedAsync(temp.Combine("new.json"), destination, (_, _) =>
        {
            calls++;
            throw new UnauthorizedAccessException($"Access to the path '{destination}' is denied.");
        });

        Assert.Equal($"Access to the path '{destination}' is denied.", Assert.IsType<UnauthorizedAccessException>(refused).Message);
        Assert.Equal(2, calls);
        Assert.Equal([$"waits for the rename over '{destination}': Access to the path '{destination}' is denied; tries again now"], told);
    }

    /// <summary>
    /// On Windows, a rename the system ends as aborted (ERROR_OPERATION_ABORTED, which the runtime raises as a stop) while the
    /// caller's own stop still stands - the rename's own (<see cref="Win32Files.TryReplace(string, string, CancellationToken)"/>) or Windows'
    /// own move's, whose runtime raises a stop in its own words - is no stop anyone asked for: a refusal like any other,
    /// tried once more and raised as an <see cref="IOException"/> in Windows' words naming where the file was to go, with the
    /// runtime's HRESULT, nothing renamed - so a reader of the rename's failure reads a failure, and no command ends as
    /// interrupted for it. Red where the abort leaves the rename's tries as a stop.
    /// </summary>
    [Theory]
    [SupportedOSPlatform("windows")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARenameTheSystemEndsAsAborted_WhileTheCallersStopStands_IsARefusalInWindowsWords(bool windowsOwnMove)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows ends a rename as aborted.");

        using var temp = new TempDirectory();
        var source = temp.WriteFile("new.json", "new");
        var destination = temp.WriteFile("record.json", "old");
        var calls = 0;

        var (refused, told) = await RenamedAsync(source, destination, (from, to) =>
        {
            calls++;

            if (windowsOwnMove)
            {
                throw new OperationCanceledException();
            }

            Win32Files.TryReplace(from, to, (_, _) => Win32Files.OperationAborted, TestContext.Current.CancellationToken);
        });

        var said = $"{new Win32Exception(995).Message} : '{destination}'";

        Assert.NotNull(refused);
        Assert.Equal((typeof(IOException), said, unchecked((int)0x800703E3)), (refused.GetType(), refused.Message, refused.HResult));
        Assert.Equal(2, calls);
        Assert.Equal([$"waits for the rename over '{destination}': {said}; tries again now"], told);
        Assert.Equal(("new", "old"), (File.ReadAllText(source), File.ReadAllText(destination)));
    }

    /// <summary>
    /// On Windows, a rename the system ends as aborted once the caller's own stop is given - the rename's own, handed that
    /// stop (<see cref="Win32Files.TryReplace(string, string, CancellationToken)"/>), or Windows' own move's, whose runtime
    /// raises a stop whoever asked for one - is that stop, read as every failed Windows file call's abort is
    /// (<see cref="Win32Files.Failed(int, string, CancellationToken)"/>): raised as the stop at once, saying what it left
    /// undone and why, the rename tried once, no wait told as for a refusal, nothing renamed. Red where the rename is not handed the caller's stop, or the abort is
    /// read without it.
    /// </summary>
    [Theory]
    [SupportedOSPlatform("windows")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARenameTheSystemEndsAsAborted_OnceTheCallersStopIsGiven_IsThatStop_NoWaitTold(bool windowsOwnMove)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows ends a rename as aborted.");

        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var source = temp.WriteFile("new.json", "new");
        var destination = temp.WriteFile("record.json", "old");
        var (calls, told) = (0, new List<string>());

        var stopped = await Assert.ThrowsAsync<StoppedLeavingException>(() => PhysicalFileSystem.ReplaceWithAsync(
            source,
            destination,
            (from, to, given) =>
            {
                calls++;
                stop.Cancel();

                if (windowsOwnMove)
                {
                    throw new OperationCanceledException();
                }

                Win32Files.TryReplace(from, to, (_, _) => Win32Files.OperationAborted, given);
            },
            wait => told.Add(wait.Line()),
            new TimerClock(),
            stop.Token));

        Assert.Equal((stop.Token, 1), (stopped.CancellationToken, calls));
        Assert.Equal(
            $"nothing was put at '{destination}', which stands as it stood: the stop came as the system ended the rename - {new Win32Exception(Win32Files.OperationAborted).Message} : '{destination}'",
            stopped.Undone);
        Assert.Empty(told);
        Assert.Equal(("new", "old"), (File.ReadAllText(source), File.ReadAllText(destination)));
    }

    /// <summary>
    /// A rename refused in a new way each time is tried again each time, the waits doubling, until it lands: an answer
    /// that changes is one a further try may change again.
    /// </summary>
    [Fact]
    public async Task ARenameRefusedInANewWayEachTime_IsTriedAgain_UntilItLands()
    {
        using var temp = new TempDirectory();
        var destination = temp.Combine("record.json");
        var calls = 0;

        var (refused, told) = await RenamedAsync(temp.Combine("new.json"), destination, (_, _) =>
        {
            if (++calls <= 4)
            {
                throw new IOException($"the volume answered {calls}");
            }
        });

        Assert.Null(refused);
        Assert.Equal(5, calls);
        Assert.Equal(4, told.Count);
    }

    /// <summary>
    /// A rename refused where a directory stands at the destination is refused at once: no wait moves a directory, so the
    /// refusal is the caller's own, the rename is called once, and nothing is told.
    /// </summary>
    [Fact]
    public async Task ARenameRefusedWhereADirectoryStandsAtTheDestination_IsRefusedAtOnce()
    {
        using var temp = new TempDirectory();
        var destination = temp.Combine("record.json");
        Directory.CreateDirectory(destination);
        var calls = 0;

        var (refused, told) = await RenamedAsync(temp.Combine("new.json"), destination, (_, _) =>
        {
            calls++;
            throw new UnauthorizedAccessException($"Access to the path '{destination}' is denied.");
        });

        Assert.IsType<UnauthorizedAccessException>(refused);
        Assert.Equal(1, calls);
        Assert.Empty(told);
    }

    /// <summary>
    /// On Windows, a write renamed over a file a holder shares no deletion with waits the holder out and lands - the real
    /// rename refused while the holder stands, each wait naming the file it holds, tried again once it lets go - and the
    /// reader that came after reads the new.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AReplaceOverAFileAHolderSharesNoDeletionWith_WaitsItOut_AndLands()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename over a file held without its deletion shared.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        var holder = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        (Exception? Refused, List<string> Told) renamed;

        try
        {
            // The holder lets go as the second wait is told: the rename was refused twice while it stood.
            renamed = await RenamedAsync(source, destination, (from, to) => PhysicalFileSystem.Replace(from, to, TestContext.Current.CancellationToken), told =>
            {
                if (told.Count == 2)
                {
                    holder.Dispose();
                }
            });
        }
        finally
        {
            holder.Dispose();
        }

        Assert.Null(renamed.Refused);
        Assert.Equal(2, renamed.Told.Count);
        Assert.All(renamed.Told, line => Assert.Contains($"the rename over '{destination}': another program holds '{destination}' (", line, StringComparison.Ordinal));
        Assert.False(File.Exists(source));
        Assert.Equal("new", File.ReadAllText(destination));
    }

    /// <summary>
    /// On Windows, a rename denied (ERROR_ACCESS_DENIED) for what another program does, which no look finds held, is waited
    /// out for as long as it lasts, each wait told, and lands: over a file another program deletes and still holds open,
    /// over one a program runs from, and by Windows' own move over one held as the rename met it and let go before the look.
    /// Red where a denial with no holder found is tried once more and raised.
    /// </summary>
    /// <param name="kind">What denies it.</param>
    [Theory]
    [InlineData("deleting")]
    [InlineData("deleting where the folder lets this user remove nothing")]
    [InlineData("running")]
    [InlineData("let go")]
    [SupportedOSPlatform("windows")]
    public async Task ARenameDeniedForWhatAnotherProgramDoes_IsWaitedOut_AndLands(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies a rename over a file for what another program does with it.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        IDisposable? holder = null;

        using var rights = kind.EndsWith("remove nothing", StringComparison.Ordinal) ? RemovingNothing(temp.Path) : null;

        if (kind.StartsWith("deleting", StringComparison.Ordinal))
        {
            // Windows' older deletion, which keeps the name until the last handle of the file is closed.
            holder = DeletedOnceClosed(destination);
        }
        else if (kind == "running")
        {
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), destination, overwrite: true);
            var program = Process.Start(new ProcessStartInfo(destination, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            holder = new EndedProgram(program);
        }

        var tries = 0;
        (Exception? Refused, List<string> Told) renamed;

        try
        {
            renamed = await RenamedAsync(
                source,
                destination,
                (from, to) =>
                {
                    if (kind == "let go" && ++tries <= 4)
                    {
                        using var scanner = new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        PhysicalFileSystem.Renaming(() => File.Move(from, to, overwrite: true));
                    }

                    PhysicalFileSystem.Replace(from, to, TestContext.Current.CancellationToken);
                },
                told =>
                {
                    if (told.Count == 4)
                    {
                        holder?.Dispose();
                    }
                });
        }
        finally
        {
            holder?.Dispose();
        }

        Assert.Null(renamed.Refused);
        Assert.Equal(4, renamed.Told.Count);

        // A program that runs from it is named between the two, from the second line on.
        Assert.All(renamed.Told, line =>
        {
            Assert.Contains($"the rename over '{destination}'", line, StringComparison.Ordinal);
            Assert.Contains(": another program ", line, StringComparison.Ordinal);
        });
        Assert.Equal((false, "new"), (File.Exists(source), File.ReadAllText(destination)));
    }

    /// <summary>
    /// On Windows, a rename denied for a right this user lacks is raised at once, in Windows' own words, no wait told: over a
    /// read-only file, over one neither its own access nor its folder's lets this user remove, and into a folder that takes
    /// nothing new. Red where a missing right is waited for, or tried again.
    /// </summary>
    /// <param name="missing">What is missing.</param>
    [Theory]
    [InlineData("read-only")]
    [InlineData("the file's")]
    [InlineData("the folder's")]
    [SupportedOSPlatform("windows")]
    public async Task ARenameDeniedForARightThisUserLacks_IsRaisedAtOnce(string missing)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The rights read are Windows'.");

        using var temp = new TempDirectory();
        var folder = Directory.CreateDirectory(temp.Combine("folder"));
        var source = temp.Combine(Path.Combine("folder", "new.json"));
        var destination = temp.Combine(Path.Combine("folder", "record.json"));
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        var user = WindowsIdentity.GetCurrent().User!;
        var file = new FileInfo(destination);
        var tries = 0;
        (Exception? Refused, List<string> Told) renamed;

        try
        {
            switch (missing)
            {
                case "read-only":
                    file.IsReadOnly = true;
                    break;

                case "the file's":
                    Deny(file, FileSystemRights.Delete);
                    DenyIn(FileSystemRights.DeleteSubdirectoriesAndFiles);
                    break;

                default:
                    DenyIn(FileSystemRights.CreateFiles);
                    break;
            }

            renamed = await RenamedAsync(source, destination, (from, to) =>
            {
                tries++;
                PhysicalFileSystem.Replace(from, to, TestContext.Current.CancellationToken);
            });
        }
        finally
        {
            // Each rule added is taken away, so the directory goes with the test.
            folder.SetAccessControl(Without(folder.GetAccessControl()));
            file.Refresh();
            file.SetAccessControl(Without(file.GetAccessControl()));
            file.IsReadOnly = false;
        }

        Assert.Equal($"{new Win32Exception(5).Message} : '{destination}'", Assert.IsType<UnauthorizedAccessException>(renamed.Refused).Message);
        Assert.Equal((1, 0, "old"), (tries, renamed.Told.Count, File.ReadAllText(destination)));

        void Deny(FileInfo of, FileSystemRights right)
        {
            var access = of.GetAccessControl();
            access.AddAccessRule(new FileSystemAccessRule(user, right, AccessControlType.Deny));
            of.SetAccessControl(access);
        }

        void DenyIn(FileSystemRights right)
        {
            var access = folder.GetAccessControl();
            access.AddAccessRule(new FileSystemAccessRule(user, right, AccessControlType.Deny));
            folder.SetAccessControl(access);
        }

        T Without<T>(T access)
            where T : FileSystemSecurity
        {
            foreach (FileSystemAccessRule rule in access.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType == AccessControlType.Deny)
                {
                    access.RemoveAccessRule(rule);
                }
            }

            return access;
        }
    }

    /// <summary>
    /// The folder at <paramref name="path"/> granting this user what Modify alone does: what is in it is removed by each
    /// file's own right, never by the folder's; as it was again once disposed.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static IDisposable RemovingNothing(string path)
    {
        var folder = new DirectoryInfo(path);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Deny);
        var access = folder.GetAccessControl();
        access.AddAccessRule(rule);
        folder.SetAccessControl(access);
        return new RightsPutBack(folder, rule);
    }

    /// <summary>A folder's rule taken away again as it is disposed.</summary>
    [SupportedOSPlatform("windows")]
    private sealed class RightsPutBack(DirectoryInfo folder, FileSystemAccessRule rule) : IDisposable
    {
        public void Dispose()
        {
            var access = folder.GetAccessControl();
            access.RemoveAccessRule(rule);
            folder.SetAccessControl(access);
        }
    }

    /// <summary>A program ended, and waited for, as it is disposed.</summary>
    private sealed class EndedProgram(Process program) : IDisposable
    {
        public void Dispose()
        {
            if (!program.HasExited)
            {
                program.Kill();
            }

            program.WaitForExit();
        }
    }

    /// <summary>
    /// A file being deleted is not found by whoever opens one that must be there - a read of it, whole or in a directory held, a
    /// writer that goes on with it, a removal of one nothing holds -, as on every other system, and nothing is made beside it. Red
    /// where Windows' denial of a file on its way out is taken for a right this user lacks.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AFileBeingDeleted_IsNotFound_ByAnyOpenOfOneThatMustBeThere()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies the open of a file being deleted.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var going = temp.WriteFile("going.txt", "x");

        using (var held = HeldDirectory.Hold(temp.Path, temp.Path, make: false))
        using (DeletedOnceClosed(going))
        {
            Assert.Equal(going, Assert.Throws<FileNotFoundException>(() => files.OpenRead(going)).FileName);
            Assert.Equal(going, Assert.Throws<FileNotFoundException>(() => held.OpenRead("going.txt")).FileName);
            Assert.Equal(going, Assert.Throws<FileNotFoundException>(() => files.OpenExistingForAppend(going)).FileName);
            Assert.Equal(new UnheldRemoval(UnheldEnd.NotIt), files.RemoveUnheld(going, _ => true));
            Assert.Equal([going], Directory.EnumerateFileSystemEntries(temp.Path));
        }

        // Gone by the time it is asked, as a deletion met in its moment most often is.
        Assert.Equal((DeniedName.Gone, DeniedName.Gone), (WindowsHolds.AfterADenial(going), WindowsHolds.AfterADenial(temp.Combine("none", "going.txt"))));
        _ = Assert.Throws<FileNotFoundException>(() => files.OpenRead(going));
    }

    /// <summary>
    /// What is asked by a junction on the way is asked of the directory it leads to: a file being deleted there, and whatever is below a
    /// directory being deleted there, is gone. Red where the folder is held as the link, relative to which Windows opens nothing
    /// (WindowsHeld.Asked).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AFileBeingDeleted_ByAJunctionOnTheWay_IsNotFound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies the open of a file being deleted.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var directory = Directory.CreateDirectory(temp.Combine("kept")).FullName;
        var steps = Directory.CreateDirectory(Path.Combine(directory, "steps")).FullName;
        File.WriteAllText(Path.Combine(directory, "going.txt"), "x");
        TestLinks.Junction(temp.Combine("junction"), directory);

        using (DeletedOnceClosed(Path.Combine(directory, "going.txt")))
        using (DeletedOnceClosed(steps))
        {
            _ = Assert.Throws<FileNotFoundException>(() => files.OpenRead(temp.Combine("junction", "going.txt")));
            _ = Assert.Throws<FileNotFoundException>(() => files.OpenRead(temp.Combine("junction", "steps", "owner.json")));
        }
    }

    /// <summary>
    /// Nothing is there below a directory being deleted, for a look, a read, or a writer of a file that must be there. Red where
    /// Windows' denial of whatever is asked below one is taken for a right this user lacks (WindowsHeld.Asked).
    /// </summary>
    /// <param name="below">What is asked, below the directory.</param>
    [Theory]
    [InlineData("owner.json")]
    [InlineData("steps/owner.json")]
    [SupportedOSPlatform("windows")]
    public void BelowADirectoryBeingDeleted_NothingIsThere(string below)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies what is asked below a directory being deleted.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var going = Directory.CreateDirectory(temp.Combine("going")).FullName;
        var path = Path.GetFullPath(Path.Combine(going, below));

        using (DeletedOnceClosed(going))
        {
            Assert.Equal(path, Assert.Throws<FileNotFoundException>(() => files.OpenRead(path)).FileName);
            Assert.Equal((PathKind.None, null), (files.KindOf(path), files.StandingOf(path)));
            Assert.Equal(path, Assert.Throws<FileNotFoundException>(() => files.OpenExistingForAppend(path)).FileName);
            Assert.Equal(new UnheldRemoval(UnheldEnd.NotIt), files.RemoveUnheld(path, _ => true));
        }

        Assert.False(Directory.Exists(going));
    }

    /// <summary>
    /// In a directory held, an entry being deleted is not there for any look at it, any open of it and any removal, as on every
    /// other system, though Windows lists its name until its last handle is closed; and nothing is made in its place meanwhile. Red where the status Windows
    /// gives of it is read by its error alone, which says a right denied (WindowsHeld.ErrorOf).
    /// </summary>
    /// <param name="directory">Whether the entry is a directory.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public void InADirectoryHeld_AnEntryBeingDeleted_IsNotThere(bool directory)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies what is asked of an entry being deleted.");

        using var temp = new TempDirectory();
        var going = directory ? Directory.CreateDirectory(temp.Combine("going")).FullName : temp.WriteFile("going", "x");

        using var held = HeldDirectory.Hold(temp.Path, temp.Path, make: false);

        using (DeletedOnceClosed(going))
        {
            Assert.Equal(["going"], held.Entries().Select(entry => entry.Name));
            NothingAt(held, "going");
            _ = Assert.Throws<UnauthorizedAccessException>(() => held.Below("going", make: true));
        }

        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// In a directory held that is itself being deleted, or was deleted since, nothing is there, and nothing can be made. Red
    /// where Windows' denial of whatever is asked in one is taken for a right this user lacks.
    /// </summary>
    /// <param name="gone">Whether its deletion is over, its name gone, rather than waiting for the last handle.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public void InADirectoryHeldThatIsBeingDeleted_NothingIsThere(bool gone)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies what is asked in a directory being deleted.");

        using var temp = new TempDirectory();
        var going = Directory.CreateDirectory(temp.Combine("going")).FullName;

        using var held = HeldDirectory.Hold(going, going, make: false);
        using var deleting = gone ? null : DeletedOnceClosed(going);

        if (gone)
        {
            Directory.Delete(going);
        }

        Assert.Empty(held.Entries());
        NothingAt(held, "owner.json");
        _ = Assert.Throws<UnauthorizedAccessException>(() => held.Below("owner.json", make: true));
    }

    /// <summary>Asserts that every look at <paramref name="name"/> in <paramref name="held"/>, every open of it and every removal of it finds nothing there.</summary>
    private static void NothingAt(HeldDirectory held, string name)
    {
        Assert.Equal((PathKind.None, null, null, null), (held.KindOf(name), held.StandingOf(name), held.LinkOf(name), held.IdentityOf(name)));
        _ = Assert.Throws<FileNotFoundException>(() => held.OpenRead(name));
        _ = Assert.Throws<FileNotFoundException>(() => held.NameOf(name));
        _ = Assert.Throws<DirectoryNotFoundException>(() => held.Below(name, make: false));
        _ = Assert.Throws<FileNotFoundException>(() => held.Move(name, held, "moved", replace: false));
        _ = Assert.Throws<FileNotFoundException>(() => held.DeleteFile(name));
        Assert.False(held.RemoveIfEmpty(name));
        held.DeleteDirectory(name);
    }

    /// <summary>
    /// In a directory held, an entry that stands and that this user may do nothing with is denied, or told as it stands, and never said
    /// to be gone. Red where a denial is taken for a deletion by its error, not by Windows' own status.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void InADirectoryHeld_AnEntryThatStandsAndIsDenied_IsNeverSaidToBeGone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies an entry being deleted in the words of a right denied.");

        using var temp = new TempDirectory();
        var kept = temp.WriteFile("kept.txt", "x");

        using var held = HeldDirectory.Hold(temp.Path, temp.Path, make: false);

        using (Denied(new FileInfo(kept), FileSystemRights.ReadData | FileSystemRights.Delete))
        using (Denied(new DirectoryInfo(temp.Path), FileSystemRights.DeleteSubdirectoriesAndFiles))
        {
            // Whoever runs this, and however it was started: the rights that look and write past a denial off.
            Assert.True(RefusedEnd.With(RefusedEnd.BackupPrivilege, enabled: false, () => Assert.True(RefusedEnd.With(RefusedEnd.RestorePrivilege, enabled: false, () =>
            {
                _ = Assert.Throws<UnauthorizedAccessException>(() => held.OpenRead("kept.txt"));
                _ = Assert.Throws<UnauthorizedAccessException>(() => held.DeleteFile("kept.txt"));
                Assert.Equal((PathKind.File, 1L), (held.KindOf("kept.txt"), held.StandingOf("kept.txt")?.Length));
            }))));
        }

        Assert.Equal("x", File.ReadAllText(kept));
    }

    /// <summary>
    /// What a link leads to that is being deleted, or is in a directory that is, is not found by whoever opens it by the link,
    /// as one that leads nowhere is not; the link itself stands, and every look at it says so. Red where the name asked after
    /// the denial is the link's, which opens (WindowsHolds.AfterADenial).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void WhatALinkLeadsToThatIsBeingDeleted_IsNotFound_AndTheLinkStands()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies the open of a file being deleted.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var target = temp.WriteFile("target.txt", "x");
        var directory = Directory.CreateDirectory(temp.Combine("directory")).FullName;
        var junction = temp.Combine("junction");
        TestLinks.Junction(junction, directory);
        List<string> links = [junction];

        // This system makes a symbolic link only for whoever may: asked of each it made.
        foreach (var (name, says) in new[] { ("link.txt", target), ("beside.txt", "target.txt"), ("below.txt", Path.Combine(directory, "owner.json")) })
        {
            if (TestLinks.Try(() => File.CreateSymbolicLink(temp.Combine(name), says)))
            {
                links.Add(temp.Combine(name));
            }
        }

        using (DeletedOnceClosed(target))
        using (DeletedOnceClosed(directory))
        {
            foreach (var link in links)
            {
                Assert.Equal(DeniedName.Gone, WindowsHolds.AfterADenial(link, followed: true));
                Assert.NotEqual(DeniedName.Gone, WindowsHolds.AfterADenial(link));
                Assert.Equal(link, Assert.Throws<FileNotFoundException>(() => files.OpenRead(link)).FileName);
                Assert.Equal(link, Assert.Throws<FileNotFoundException>(() => files.OpenExistingForAppend(link)).FileName);
                Assert.Equal(new UnheldRemoval(UnheldEnd.NotIt), files.RemoveUnheld(link, _ => true));
                Assert.Equal((PathKind.Link, true, null), (files.KindOf(link), files.IsLink(link), files.OpensAt(link)));
            }

            _ = Assert.Throws<FileNotFoundException>(() => HeldDirectory.Hold(junction, junction, make: false));
            _ = Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateNames(junction));
        }
    }

    /// <summary>
    /// A directory being deleted is not there to be listed, held, dated or named, nor is anything below it; and a file being
    /// deleted is removed as one already gone. Red where Windows' denial is raised as it came (FileHolds.OrNotThere).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void ADirectoryBeingDeleted_IsNotThereToBeListedOrDated()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies what is asked of a directory being deleted.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var directory = Directory.CreateDirectory(temp.Combine("going")).FullName;
        var file = temp.WriteFile("going.txt", "x");

        using (DeletedOnceClosed(directory))
        using (DeletedOnceClosed(file))
        {
            foreach (var going in new[] { directory, Path.Combine(directory, "steps") })
            {
                _ = Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateFiles(going, recursive: false));
                _ = Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateDirectories(going));
                _ = Assert.Throws<DirectoryNotFoundException>(() => files.EnumerateNames(going));
                _ = Assert.Throws<FileNotFoundException>(() => HeldDirectory.Hold(going, going, make: false));
                Assert.Null(files.OpensAt(going));
            }

            var below = Path.Combine(directory, "owner.json");
            _ = Assert.Throws<FileNotFoundException>(() => files.LastWriteTimeUtc(below));
            _ = Assert.Throws<FileNotFoundException>(() => files.CreationTimeUtc(below));
            _ = Assert.Throws<DirectoryNotFoundException>(() => files.DirectoryLastWriteTimeUtc(below));
            files.DeleteFile(file);
        }

        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// A directory is never said to be made where one of its name, or one on its way, is being deleted still: nothing stands
    /// there, and it is refused as another program's hold, which it is, so whoever waits for one makes it once it has gone. Red
    /// where the runtime's word that a listed name stands is taken.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void ADirectoryBeingDeleted_IsNeverSaidMade_AndIsOnceItHasGone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps the name of a directory being deleted.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var going = Directory.CreateDirectory(temp.Combine("going")).FullName;
        var below = Path.Combine(going, "steps", "one");

        using (DeletedOnceClosed(going))
        {
            foreach (var asked in new[] { going, below })
            {
                var met = Assert.Throws<IOException>(() => files.CreateDirectory(asked));
                Assert.True(FileHolds.HeldElsewhere(met));
                Assert.Equal($"'{asked}' is being deleted, or lies in what is, and nothing can be made there until the last program at it lets go of it.", met.Message);
            }
        }

        files.CreateDirectory(below);
        Assert.True(Directory.Exists(below));
    }

    /// <summary>
    /// A listing of all a directory holds passes over one beneath it that is being deleted, as every other system says it is not
    /// there, and lists the rest; one that stands and this user may not list is still refused. Red where Windows' refusal of the
    /// first ends the listing.
    /// </summary>
    /// <param name="deleting">Whether it is being deleted, rather than denied this user.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SupportedOSPlatform("windows")]
    public void AListingOfAllBelow_PassesOverADirectoryBeingDeleted_AndNoneThatIsDenied(bool deleting)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a directory being deleted listed.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var going = Directory.CreateDirectory(temp.Combine("b")).FullName;
        string[] rest = [temp.WriteFile(Path.Combine("a", "one.txt"), "x"), temp.WriteFile(Path.Combine("c", "d", "two.txt"), "x")];

        using IDisposable met = deleting ? DeletedOnceClosed(going) : Denied(new DirectoryInfo(going), FileSystemRights.ListDirectory);

        if (deleting)
        {
            Assert.Equal(rest, files.EnumerateFiles(temp.Path, recursive: true).Order(StringComparer.Ordinal));
        }
        else
        {
            Assert.True(RefusedEnd.With(RefusedEnd.BackupPrivilege, enabled: false, () => _ = Assert.Throws<UnauthorizedAccessException>(() => files.EnumerateFiles(temp.Path, recursive: true).ToList())));
        }
    }

    /// <summary>
    /// What a listing passes over is the refusal of the very directory it opens, where that one is being deleted: once it was
    /// opened, a failure met anywhere else is no matter of it, though it is being deleted by then, and is not passed over.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AListingOfAllBelow_PassesOverNoOtherFailure_ForADirectoryDeletedOnceItWasOpened()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a directory being deleted listed.");

        using var temp = new TempDirectory();
        var going = Directory.CreateDirectory(temp.Combine("a")).FullName;
        var passesOver = typeof(FileSystemEnumerator<string>).GetMethod("ContinueOnError", BindingFlags.Instance | BindingFlags.NonPublic)!;
        IEnumerator<string>? walk = null;
        var passed = new List<bool>();

        using (walk = new DirectoryWalk<string>(
            temp.Path,
            (ref FileSystemEntry _) =>
            {
                using var deleted = DeletedOnceClosed(going);

                Assert.True(FileHolds.BeingDeleted(going));
                passed.Add((bool)passesOver.Invoke(walk, [5])!);
                return true;
            },
            static (ref FileSystemEntry entry) => entry.ToFullPath(),
            static (ref FileSystemEntry _) => true,
            new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).GetEnumerator())
        {
            Assert.True(walk.MoveNext());
        }

        Assert.Equal([false], passed);
    }

    /// <summary>
    /// A directory a walk comes back to by its id is gone where it is being deleted, and one that stands and is denied this user
    /// is denied. Red where Windows' denial of an id being deleted is raised as it came (WindowsHeld.OpenAbove).
    /// </summary>
    /// <param name="deleting">Whether it is being deleted, rather than denied this user.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SupportedOSPlatform("windows")]
    public void ADirectoryComeBackToByItsId_IsGoneWhereItIsBeingDeleted_AndDeniedWhereItStands(bool deleting)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows comes back to a directory by its id.");

        using var temp = new TempDirectory();
        var native = new WindowsHeld();
        var above = Directory.CreateDirectory(temp.Combine("above")).FullName;
        using var beside = native.OpenAnchor(temp.Path);
        byte[] identity;

        using (var held = native.OpenAnchor(above))
        {
            identity = Assert.IsType<byte[]>(native.IdentityOf(held, WalkedPath.Whole(above)));
        }

        using (deleting ? DeletedOnceClosed(above) : Denied(new DirectoryInfo(above), FileSystemRights.FullControl))
        {
            var raised = Record.Exception(() => native.OpenAbove(beside, identity, above).Dispose());

            if (deleting)
            {
                Assert.Equal(above, Assert.IsType<FileNotFoundException>(raised).FileName);
            }
            else if (raised is not null)
            {
                // Whoever holds the right to back files up, turned on, opens it; anyone else is denied.
                _ = Assert.IsType<UnauthorizedAccessException>(raised);
            }
        }
    }

    /// <summary>
    /// What stands and is denied this user is denied as the system says it, never said to be gone: a file this user may not read, by
    /// its own name, by a link to it or on its way and in a directory this user may do nothing with - its look there too -, and a directory. With the right
    /// to back files up turned on, as Git's bash turns an administrator's on, a look passes what denies it: it finds the file, as it stands. Red where a denial is
    /// taken for a deletion without asking the name, or where the name is asked of a link on its way rather than of where that leads.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AFileThatStands_AndIsDenied_IsNeverSaidToBeGone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies a file being deleted in the words of a right denied.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var directory = Directory.CreateDirectory(temp.Combine("kept")).FullName;
        var kept = Path.Combine(directory, "kept.txt");
        File.WriteAllText(kept, "x");
        var paths = new List<string> { kept, temp.Combine("junction", "kept.txt") };
        TestLinks.Junction(temp.Combine("junction"), directory);

        // This system makes a symbolic link only for whoever may: asked of each it made.
        if (TestLinks.Try(() => TestLinks.DirectoryLink(temp.Combine("link"), directory)))
        {
            paths.Add(temp.Combine("link", "kept.txt"));
        }

        if (TestLinks.Try(() => TestLinks.FileLink(temp.Combine("linked.txt"), kept)))
        {
            paths.Add(temp.Combine("linked.txt"));
        }

        using (Denied(new FileInfo(kept), FileSystemRights.ReadData))
        {
            foreach (var path in paths)
            {
                Assert.NotEqual(DeniedName.Gone, WindowsHolds.AfterADenial(path));
                _ = Assert.Throws<UnauthorizedAccessException>(() => files.OpenRead(path));
                _ = Assert.Throws<UnauthorizedAccessException>(() => files.OpenExistingForAppend(path));
                Assert.Equal(UnheldEnd.Untold, files.RemoveUnheld(path, _ => true).End);
            }

            using (Denied(new DirectoryInfo(directory), FileSystemRights.FullControl))
            {
                _ = Assert.Throws<UnauthorizedAccessException>(() => files.OpenRead(kept));

                using (Denied(new FileInfo(kept), FileSystemRights.FullControl))
                {
                    // Whoever runs this, and however it was started: the one right that looks past a denial off, then on for whoever holds it.
                    Assert.True(RefusedEnd.With(RefusedEnd.BackupPrivilege, enabled: false, () =>
                    {
                        _ = Assert.Throws<UnauthorizedAccessException>(() => files.KindOf(kept));
                        _ = Assert.Throws<UnauthorizedAccessException>(() => files.StandingOf(kept));
                    }));
                    _ = RefusedEnd.With(RefusedEnd.BackupPrivilege, enabled: true, () => Assert.Equal((PathKind.File, 1L), (files.KindOf(kept), files.StandingOf(kept)?.Length)));
                }
            }
        }

        _ = Assert.Throws<UnauthorizedAccessException>(() => files.OpenRead(directory));
        Assert.Equal("x", File.ReadAllText(kept));
    }

    /// <summary><paramref name="rights"/> of <paramref name="entry"/> denied this user until it is disposed.</summary>
    [SupportedOSPlatform("windows")]
    internal static IDisposable Denied(FileSystemInfo entry, FileSystemRights rights)
    {
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, rights, AccessControlType.Deny);
        Changed(access => access.AddAccessRule(rule));
        return new Undone(() => Changed(access => access.RemoveAccessRule(rule)));

        void Changed(Action<FileSystemSecurity> change)
        {
            if (entry is FileInfo file)
            {
                var access = file.GetAccessControl(AccessControlSections.Access);
                change(access);
                file.SetAccessControl(access);
            }
            else
            {
                var directory = (DirectoryInfo)entry;
                var access = directory.GetAccessControl(AccessControlSections.Access);
                change(access);
                directory.SetAccessControl(access);
            }
        }
    }

    /// <summary>Does <paramref name="undo"/> once it is disposed.</summary>
    private sealed class Undone(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>A handle of <paramref name="path"/> whose file, or empty directory, is deleted as Windows' older deletion does: marked, and gone once the handle is closed.</summary>
    [SupportedOSPlatform("windows")]
    internal static SafeFileHandle DeletedOnceClosed(string path)
    {
        const int FileDispositionInfo = 4;
        var handle = Win32Files.Open(path, 0x00010000, Directory.Exists(path) ? Win32Files.BackupSemantics : 0);
        Assert.False(handle.IsInvalid);
        Assert.True(SetFileInformationByHandle(handle, FileDispositionInfo, [1], 1), new Win32Exception(Marshal.GetLastPInvokeError()).Message);
        return handle;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, byte[] information, uint size);

    /// <summary>
    /// On Windows, a file put in place over one a holder shares no deletion with, whose caller asks it to stop as the wait
    /// for the holder begins, stops: the wait ends as asked, raised as a stop that says the record was left unwritten -
    /// nothing put at the destination, and what the put waited on (StoppedLeavingException.Undone), having left nothing of
    /// its own making - the destination as it was and the file it was to put there where it was - never waiting on until the
    /// holder lets go, which it does at the second wait told, so a wait the stop never reaches ends in a put that went
    /// through, never in a row that waits for ever. Driven from the wait being told, as a directory's move is
    /// (<see cref="AMoveOfADirectoryWaitingOnAHolder_EndsWhenItsCallerAsksItToStop_TheDirectoryWhereItWas"/>), so no time of
    /// the machine's is waited. Red where the stop asked is not handed to the wait (PhysicalFileSystem.ReplaceFileAsync), or
    /// the stop says nothing of the put it left undone (PhysicalFileSystem.ReplaceWithAsync).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AReplaceWaitingOnAHolder_EndsWhenItsCallerAsksItToStop_TheFilesAsTheyWere()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename over a file held without its deletion shared.");

        using var temp = new TempDirectory();
        var source = temp.Combine("new.json");
        var destination = temp.Combine("record.json");
        File.WriteAllText(source, "new");
        File.WriteAllText(destination, "old");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var told = new List<string>();
        var holder = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Exception? ended;

        try
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create(), wait =>
            {
                told.Add(wait.Line());
                LetGoAtTheSecond(told.Count, stop, [holder]);
            });

            ended = await Record.ExceptionAsync(() => files.ReplaceFileAsync(source, destination, stop.Token));
        }
        finally
        {
            await holder.DisposeAsync();
        }

        var leaving = Assert.IsType<StoppedLeavingException>(ended);

        Assert.Equal(
            ($"nothing was put at '{destination}', which stands as it stood: the stop came as the put waited to try again - {CauseTold(Assert.Single(told), destination)}", (string?)null, stop.Token),
            (leaving.Undone, leaving.Left, leaving.CancellationToken));
        Assert.Equal(("old", "new"), (File.ReadAllText(destination), File.ReadAllText(source)));
    }

    /// <summary>
    /// A whole write whose caller's stop was asked before it - a record of what already happened, written as its work
    /// ends - is made all the same, on every system: the file written and put in place, since a stop ends only a wait
    /// between two tries of the put, never its first; so a record a command names is there at a stop. Red where the retry
    /// asks the stop before its first try (Retrying.RunAsync), or the write of bytes hands the stop to the write of its
    /// temporary (PhysicalFileSystem.WriteAllBytesAtomicAsync).
    /// </summary>
    [Fact]
    public async Task AWholeWriteAskedAfterItsCallerStopped_IsMadeStill_TheRecordInPlace()
    {
        using var temp = new TempDirectory();
        var streamed = temp.WriteFile("streamed.json", "old");
        var bytes = temp.WriteFile("bytes.json", "old");
        var into = temp.WriteFile("into.json", "old");
        var stopped = new CancellationToken(canceled: true);
        var files = Create();

        files.WriteAtomic(streamed, stream => stream.Write("streamed"u8), stopped);
        await files.WriteAllBytesAtomicAsync(bytes, "bytes"u8.ToArray(), stopped);
        files.WriteAtomicIntoExisting(into, stream => stream.Write("into"u8), stopped);

        Assert.Equal(
            ("streamed", "bytes", "into", 3),
            (File.ReadAllText(streamed), File.ReadAllText(bytes), File.ReadAllText(into), Directory.GetFiles(temp.Path).Length));
    }

    /// <summary>
    /// The cause the wait a row's line tells was for, as the line says it: what follows the rename it is told for, up to
    /// when it tries again - so a row asserts the stop's words whole, whatever words Windows gives the hold.
    /// </summary>
    /// <param name="line">The wait's line.</param>
    /// <param name="destination">Where the rename puts its file.</param>
    private static string CauseTold(string line, string destination)
    {
        var said = $"waits for the rename over '{destination}': ";
        var again = line.LastIndexOf("; tries again ", StringComparison.Ordinal);

        Assert.StartsWith(said, line, StringComparison.Ordinal);
        Assert.True(again > said.Length, $"'{line}' says no try again");

        return line[said.Length..again];
    }

    /// <summary>
    /// An atomic write whose put in place fails, its temporary file held so it cannot be removed, says that file beside the
    /// failure, by the one rule every whole write keeps (TemporaryBeside.TakeBack): a file failure in the failure's own words
    /// with the file left after them, the failure within as it came (TemporaryLeftException) - never the file left unsaid. The file written stays as it was. Red where the
    /// temporary is taken back as before, its removal's failure dropped (PhysicalFileSystem.WriteAtomic).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AnAtomicWriteThatFails_ItsTemporaryHeld_SaysItBesideTheFailure()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file held without its deletion shared.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        FileStream? holder = null;

        try
        {
            var full = new IOException("There is not enough space on the disk.");
            var raised = Assert.Throws<TemporaryLeftException>(() => Create().WriteAtomic(path, stream =>
            {
                stream.Write("half of the new"u8);
                holder = new FileStream(((FileStream)stream).Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                throw full;
            }, TestContext.Current.CancellationToken));
            var begun = Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*"));

            Assert.Equal(
                $"There is not enough space on the disk. Then, met beside it: '{begun}', the temporary copy made for '{path}', could not be removed: "
                + $"The process cannot access the file '{begun}' because it is being used by another process.",
                raised.Message);
            Assert.Same(full, raised.Ended);
            Assert.Equal("old", File.ReadAllText(path));
        }
        finally
        {
            holder?.Dispose();
        }
    }

    /// <summary>
    /// A put within another, both ended by one file failure and neither able to take its temporary back, raises that failure
    /// as it came - the first ending, kept - in its own words once, then both temporaries left, the inner put's first
    /// (TemporaryLeftException): never the inner put's raising taken for the ending, which would say the inner put's
    /// temporary twice and answer no reader of the ending by its type. Red where a put carries on what the put within it
    /// raised as its ending (TemporaryLeftException).
    /// </summary>
    [Fact]
    public void APutWithinAnother_NeitherTemporaryRemoved_KeepsTheFirstEnding_EachTemporarySaidOnce()
    {
        var full = new IOException("There is not enough space on the disk.");
        var inner = Assert.Throws<TemporaryLeftException>(() => TemporaryBeside.TakeBack(full, "inner.tmp", "inner.txt", () => throw new IOException("it is held")));
        var raised = Assert.Throws<TemporaryLeftException>(() => TemporaryBeside.TakeBack(inner, "outer.tmp", "outer.txt", () => throw new IOException("it is held")));

        Assert.Same(full, TemporaryBeside.Ending(raised));
        Assert.Equal(
            "There is not enough space on the disk. Then, met beside it: 'inner.tmp', the temporary copy made for 'inner.txt', could not be removed: it is held; "
                + "and 'outer.tmp', the temporary copy made for 'outer.txt', could not be removed: it is held.",
            raised.Message);
    }

    /// <summary>
    /// A copy to the temporary directory that fails part way - the disk it reads from failing - whose part copied then
    /// cannot be removed - read-only, which Windows refuses to remove - raises the failure as the file failure it is, in its
    /// words, then the part copied left (TemporaryBeside.TakeBack): never the part dropped unsaid. Red where a part copied
    /// that cannot be removed is passed over (PhysicalFileSystem.CopyToTemporaryFile).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void ACopyToTheTemporaryDirectoryThatFailsPartWay_WhosePartCannotBeRemoved_SaysItLeft()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file kept read-only.");

        using var temp = new TempDirectory();
        using var opened = new FailingAsCopied(temp.WriteFile("source.txt", "the source"));

        try
        {
            var raised = Assert.Throws<TemporaryLeftException>(() => Create().CopyToTemporaryFile(opened));

            Assert.Equal(
                $"The disk could not be read. Then, met beside it: '{opened.Copy}', the part copied of a copy made in the temporary directory, could not be removed: Access to the path '{opened.Copy}' is denied.",
                raised.Message);
            Assert.Equal("part", File.ReadAllText(opened.Copy!));
        }
        finally
        {
            if (opened.Copy is { } copy && File.Exists(copy))
            {
                File.SetAttributes(copy, FileAttributes.Normal);
                File.Delete(copy);
            }
        }
    }

    /// <summary>
    /// A copy to the temporary directory its read ends - the disk it reads from failing, with bytes still waiting in the
    /// copy's buffer - whose close then fails as it flushes them - at a place past the largest file the volume holds, as a
    /// full disk refuses - raises what ended the copy, never the close's failure in its place, by the one rule of a close
    /// after an ending (TemporaryBeside.Written); the part copied goes all the same. Red where the copy's stream is closed
    /// around the copy, its flush's failure raised in the ending's place (PhysicalFileSystem.CopyFile).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void ACopyToTheTemporaryDirectoryItsReadEnds_WhoseCloseThenFails_RaisesWhatEndedIt_ThePartGone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows' volumes are known to refuse every write past the largest file they hold; a sparse file elsewhere may take it.");

        using var temp = new TempDirectory();
        using var opened = new EndedWithBytesBuffered(temp.WriteFile("source.txt", "the source"));

        var raised = Record.Exception(() => Create().CopyToTemporaryFile(opened));

        Assert.Same(opened.Ended, raised);
        Assert.False(File.Exists(opened.Copy));
    }

    /// <summary>
    /// An atomic write of bytes ended by what is neither a file failure nor a stop - a defect, met as the file's mode is
    /// copied to its temporary - takes its temporary back all the same, by the one rule every whole write keeps
    /// (TemporaryBeside.TakeBack): the defect raised as it came, the file written as it was, nothing beside it. Red where
    /// only a file failure or a stop takes the temporary back (PhysicalFileSystem.WriteAllBytesAtomicAsync).
    /// </summary>
    [Fact]
    public async Task AnAtomicWriteOfBytesEndedByADefect_TakesItsTemporaryBack_TheDefectRaised()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        var defect = new InvalidOperationException("a defect of the mode's copy");
        var files = new PhysicalFileSystem(new ModeCopyFaulting(FilePermissionsFactory.Create(), defect));

        Assert.Same(defect, await Record.ExceptionAsync(() => files.WriteAllBytesAtomicAsync(path, "new"u8.ToArray(), TestContext.Current.CancellationToken)));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(temp.Path));
    }

    /// <summary>
    /// An atomic write its writer ends - a failure of its own, raised with bytes still waiting in the stream's buffer -
    /// whose close then fails as it flushes them - a range of the temporary another handle locked, as a full disk refuses -
    /// raises what the writer ended it with, never the close's failure in its place, by the one rule of a close after an
    /// ending (TemporaryBeside.Closed); the temporary goes all the same, and the file written stays as it was. Red where
    /// the temporary's stream is closed around the writer, its flush's failure raised in the ending's place
    /// (PhysicalFileSystem.WriteAtomic).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AnAtomicWriteItsWriterEnds_WhoseCloseThenFails_RaisesWhatEndedIt_TheTemporaryGone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a write to a range another handle locked.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        var ended = new IOException("the copy could not be read");
        FileStream? holder = null;
        Exception? raised;

        try
        {
            raised = Record.Exception(() => Create().WriteAtomic(path, stream =>
            {
                stream.Write("still in the buffer"u8);
                holder = new FileStream(((FileStream)stream).Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                holder.Lock(0, 1024);
                throw ended;
            }, TestContext.Current.CancellationToken));
        }
        finally
        {
            holder?.Dispose();
        }

        Assert.Same(ended, raised);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(temp.Path));
    }

    /// <summary>
    /// An atomic write its writer refuses - a refusal of its own, of the code it ends with - whose temporary file is held so
    /// it cannot be removed, is that refusal still: its code kept and its words first, the file left named after them by the
    /// one owner of a second failure beside the first (KnownCauses.BesideFailure). The file written stays as it was. Red
    /// where what is neither a file failure nor a stop ends the write with its temporary dropped unsaid
    /// (PhysicalFileSystem.WriteAtomic).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AnAtomicWriteItsWriterRefuses_ItsTemporaryHeld_IsTheRefusalStill_TheFileNamedAfterIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file held without its deletion shared.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        FileStream? holder = null;

        try
        {
            var raised = Assert.Throws<HarnessException>(() => Create().WriteAtomic(path, stream =>
            {
                stream.Write("half of the new"u8);
                holder = new FileStream(((FileStream)stream).Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                throw new HarnessException(HarnessExit.CommandFailed, "the record is refused.");
            }, TestContext.Current.CancellationToken));
            var begun = Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*"));

            Assert.Equal(
                (HarnessExit.CommandFailed, $"the record is refused. Then, met beside it: '{begun}', the temporary copy made for '{path}', could not be removed: "
                    + $"The process cannot access the file '{begun}' because it is being used by another process."),
                (raised.ExitCode, raised.Message));
            Assert.Equal("old", File.ReadAllText(path));
        }
        finally
        {
            holder?.Dispose();
        }
    }

    /// <summary>
    /// An atomic write of bytes stopped while its put in place waits on a holder, its temporary file held so it cannot be
    /// removed, is raised as the stop it is, carrying the file it left and why (StoppedLeavingException) - never a stop that
    /// drops it, nor a file failure in the stop's place. The file written stays as it was, the temporary with the bytes
    /// meant for it. Driven from the wait being told, the holders let go at the second (<see cref="LetGoAtTheSecond"/>), so no
    /// time of the machine's is waited and no wait is waited out for ever. Red where the temporary is taken back as before,
    /// its removal's failure dropped (PhysicalFileSystem.WriteAllBytesAtomicAsync).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AnAtomicWriteOfBytesStoppedWhileItWaits_ItsTemporaryHeld_IsTheStopCarryingWhatItLeft()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename over, or remove, a file held without its deletion shared.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var told = new List<string>();
        List<FileStream> holders = [new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)];
        Exception? ended;

        try
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create(), wait =>
            {
                told.Add(wait.Line());

                if (told.Count == 1)
                {
                    holders.Add(new FileStream(Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*")), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                }

                LetGoAtTheSecond(told.Count, stop, holders);
            });

            ended = await Record.ExceptionAsync(() => files.WriteAllBytesAtomicAsync(path, "new"u8.ToArray(), stop.Token));
        }
        finally
        {
            foreach (var holder in holders)
            {
                await holder.DisposeAsync();
            }
        }

        var begun = Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*"));
        var leaving = Assert.IsType<StoppedLeavingException>(ended);

        Assert.Equal(
            ($"'{begun}', the temporary copy made for '{path}', could not be removed: The process cannot access the file '{begun}' because it is being used by another process",
                $"nothing was put at '{path}', which stands as it stood: the stop came as the put waited to try again - {CauseTold(Assert.Single(told), path)}"),
            (leaving.Left, leaving.Undone));
        Assert.Equal(("old", "new"), (File.ReadAllText(path), File.ReadAllText(begun)));
    }

    /// <summary>
    /// An atomic write streamed through its writer, stopped while its put in place waits on a holder, its temporary file held
    /// so it cannot be removed, is raised as the stop it is, carrying the file it left and why (StoppedLeavingException), as
    /// the write of bytes is: the caller's stop - which every caller hands it - ends the synchronous replace's wait, never
    /// waited out for as long as the holder holds. The file written stays as it was, the temporary with the bytes meant for
    /// it. Driven from the wait being told, the holders let go at the second (<see cref="LetGoAtTheSecond"/>), so no wait is
    /// waited out for ever. Red where the synchronous replace is handed no stop (PhysicalFileSystem.WriteAtomic).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AnAtomicWriteStoppedWhileItWaits_ItsTemporaryHeld_IsTheStopCarryingWhatItLeft()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename over, or remove, a file held without its deletion shared.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var told = new List<string>();
        List<FileStream> holders = [new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)];
        Exception? ended;

        try
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create(), wait =>
            {
                told.Add(wait.Line());

                if (told.Count == 1)
                {
                    holders.Add(new FileStream(Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*")), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                }

                LetGoAtTheSecond(told.Count, stop, holders);
            });

            ended = Record.Exception(() => files.WriteAtomic(path, stream => stream.Write("new"u8), stop.Token));
        }
        finally
        {
            foreach (var holder in holders)
            {
                holder.Dispose();
            }
        }

        var begun = Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*"));
        var leaving = Assert.IsType<StoppedLeavingException>(ended);

        Assert.Equal(
            ($"'{begun}', the temporary copy made for '{path}', could not be removed: The process cannot access the file '{begun}' because it is being used by another process",
                $"nothing was put at '{path}', which stands as it stood: the stop came as the put waited to try again - {CauseTold(Assert.Single(told), path)}"),
            (leaving.Left, leaving.Undone));
        Assert.Equal(("old", "new", stop.Token), (File.ReadAllText(path), File.ReadAllText(begun), leaving.CancellationToken));
    }

    /// <summary>
    /// What a row whose caller stops a wait for a holder does as each wait is told: the stop asked at the first; and the
    /// holders let go at the second, which only a wait the stop never reached is told - so that wait ends in a rename that
    /// went through, which the row reads as red, never in one waited out for ever.
    /// </summary>
    /// <param name="told">How many waits were told so far, this one among them.</param>
    /// <param name="stop">The stop the caller asks.</param>
    /// <param name="holders">What holds the files the rename is refused for.</param>
    internal static void LetGoAtTheSecond(int told, CancellationTokenSource stop, IEnumerable<FileStream> holders)
    {
        if (told == 1)
        {
            stop.Cancel();
        }

        if (told == 2)
        {
            foreach (var holder in holders)
            {
                holder.Dispose();
            }
        }
    }

    /// <summary>
    /// Renames through <paramref name="replace"/> as a replace does, on a clock the test moves by five minutes each time the
    /// rename waits, every wait told kept: what was refused at last, if anything was, and the lines told.
    /// </summary>
    /// <param name="source">The file to put in place.</param>
    /// <param name="destination">Where to put it.</param>
    /// <param name="replace">Stands in for the rename itself.</param>
    /// <param name="onTold">Given the lines told so far, each time one is told.</param>
    private static async Task<(Exception? Refused, List<string> Told)> RenamedAsync(
        string source,
        string destination,
        Action<string, string> replace,
        Action<List<string>>? onTold = null)
    {
        var clock = new TimerClock();
        var told = new List<string>();
        var cancellationToken = TestContext.Current.CancellationToken;

        async Task<bool> Renamed()
        {
            await PhysicalFileSystem.ReplaceWithAsync(
                source,
                destination,
                (from, to, _) => replace(from, to),
                wait =>
                {
                    told.Add(wait.Line());
                    onTold?.Invoke(told);
                },
                clock,
                cancellationToken);

            return true;
        }

        try
        {
            await ClockDrive.UntilEndedAsync(clock, Renamed(), Waits.SaidEvery, mostSteps: 100, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (ex, told);
        }

        return (null, told);
    }

    /// <summary>How deep the deep tree a removal is tried on nests: one directory in the next, a file at the bottom.</summary>
    private const int DeepTree = 2_500;

    /// <summary>How many links the long chain a measure of room follows is made of: more than any system follows itself.</summary>
    private const int LongChain = 70;

    /// <summary>
    /// A tree 2,500 directories deep, a path longer than Linux or macOS takes whole, is removed whole from the directory it
    /// is in, holding the directories of two levels at most while it goes - the one being emptied, and the next one down or
    /// back up - however deep it is: three handles with the anchor's. Made and removed in a child on a stack of 256 KiB,
    /// about a hundred bytes a level, so a removal that recursed once a level would end that child, never this run.
    /// </summary>
    /// <remarks>
    /// Its time is the systems' own, and grows faster than the depth on macOS and Windows, measured by
    /// <see cref="ADeepTree_HowLongItsMakingAndRemovalTake_IsMeasured"/>: the held directories make the same calls of the
    /// system at every depth (a listing, an identity, a check for a mount, a directory made, one opened above and one removed
    /// a level) and take as long as those calls made alone, which there take longer than the depth grows. Made, then removed,
    /// 2,500 / 5,000 / 10,000 deep, in seconds (2026-12-04): macOS 7.5 + 15.7 / 35.8 + 74.9 / 155 + 323 held, 7.4 + 15.6 /
    /// 35.7 + 75.0 / 155 + 326 by the calls alone; Windows 5.6 + 4.5 / 24 + 35 / 179 + 149 held, 5.4 + 4.2 / 30 + 35 /
    /// 171 + 148 by the calls alone. So no time bounds it.
    /// </remarks>
    [Fact]
    public async Task ADeepTree_IsDeletedOneHandleAtATime()
    {
        var answer = await ChildRun.MethodAsync(typeof(PhysicalFileSystemTests), nameof(DeleteDeepTree), TestContext.Current.CancellationToken);

        Assert.Equal(new ChildRunAnswer(0, "removed: True; the most directories held at once: 3\n", string.Empty), answer);
    }

    /// <summary>
    /// <see cref="ADeepTree_IsDeletedOneHandleAtATime"/>'s child: the tree made one directory at a time below a
    /// held anchor, then removed, every directory handle the removal holds counted.
    /// </summary>
    private static string DeleteDeepTree() => TestThread.Run(() =>
    {
        using var temp = new TempDirectory();
        var native = new CountingHandles(HeldDirectory.SystemNative);
        using var anchor = HeldDirectory.Hold(native, temp.Path, temp.Path, make: false);
        var level = anchor.Below("tree", make: true);

        for (var depth = 1; depth < DeepTree; depth++)
        {
            var below = level.Below("d", make: true);
            level.Dispose();
            level = below;
        }

        level.Write("bottom.txt", stream => stream.WriteByte(1));
        level.Dispose();
        native.Most = 0;

        anchor.DeleteDirectory("tree");

        return $"removed: {anchor.KindOf("tree") == PathKind.None}; the most directories held at once: {native.Most}\n";
    }, 256 * 1024);

    /// <summary>
    /// A measurement, never an assertion, run only when asked for by name (<c>--explicit on</c>): how long making and then
    /// removing a tree 2,500, 5,000 and 10,000 directories deep takes on this machine - through the held directories, as
    /// <see cref="ADeepTree_IsDeletedOneHandleAtATime"/> makes and removes one, and through the system's own calls
    /// alone, made as the held directories make them (each directory made, opened and listed below the one held, the one
    /// above it opened by <c>..</c>, and each removed by its name from it) with no path spelt - and how many calls of each
    /// the held directories make of the system a level. Told as the reason it is skipped, so the log of any run shows it:
    /// what takes four times as long each time the depth doubles through the system's calls alone is the system's; through
    /// the held directories alone, the tool's.
    /// </summary>
    [Fact(Explicit = true)]
    public void ADeepTree_HowLongItsMakingAndRemovalTake_IsMeasured()
    {
        var told = new StringBuilder();

        foreach (var depth in (int[])[2_500, 5_000, 10_000])
        {
            var (made, removed, calls) = HeldDeepTree(depth);
            var (bareMade, bareRemoved) = BareDeepTree(depth);
            var each = string.Join(", ", calls.OrderBy(call => call.Key, StringComparer.Ordinal).Select(call => FormattableString.Invariant($"{call.Key} {(double)call.Value / depth:F2}")));

            told.Append(FormattableString.Invariant(
                $"{depth} deep: held, made {made.TotalMilliseconds:F0} ms, removed {removed.TotalMilliseconds:F0} ms; the system's calls alone, made {bareMade.TotalMilliseconds:F0} ms, removed {bareRemoved.TotalMilliseconds:F0} ms; the held directories' calls a level: {each}\n"));
        }

        Assert.Skip(told.ToString());
    }

    /// <summary>
    /// A tree <paramref name="depth"/> directories deep made one directory at a time below a held anchor, then removed whole
    /// (<see cref="HeldDirectory.DeleteDirectory(string)"/>): how long each took, and every call made of the system counted.
    /// </summary>
    private static (TimeSpan Made, TimeSpan Removed, IReadOnlyDictionary<string, int> Calls) HeldDeepTree(int depth)
    {
        using var temp = new TempDirectory();
        var native = System.Reflection.DispatchProxy.Create<IHeldNative, CountedNative>();
        using var anchor = HeldDirectory.Hold(native, temp.Path, temp.Path, make: false);
        var clock = Stopwatch.StartNew();
        var level = anchor.Below("tree", make: true);

        for (var below = 1; below < depth; below++)
        {
            var next = level.Below("d", make: true);
            level.Dispose();
            level = next;
        }

        level.Dispose();
        var made = clock.Elapsed;
        clock.Restart();
        anchor.DeleteDirectory("tree");
        var removed = clock.Elapsed;

        return (made, removed, ((CountedNative)(object)native).Calls);
    }

    /// <summary>
    /// A tree <paramref name="depth"/> directories deep made and removed by the system's own calls alone, as the held
    /// directories make them, with no path spelt: each directory made below the one held; then, from the top, each opened
    /// below the one held and listed, and once at the bottom, the one above each opened by <c>..</c> and the one below
    /// removed from it by its name. How long each took.
    /// </summary>
    private static (TimeSpan Made, TimeSpan Removed) BareDeepTree(int depth)
    {
        const string Said = "a level";
        using var temp = new TempDirectory();
        var native = HeldDirectory.SystemNative;
        using var anchor = native.OpenAnchor(temp.Path);
        var clock = Stopwatch.StartNew();
        var held = native.MakeDirectory(anchor, "tree", Said);

        for (var below = 1; below < depth; below++)
        {
            var next = native.MakeDirectory(held, "d", Said);
            held.Dispose();
            held = next;
        }

        held.Dispose();
        var made = clock.Elapsed;
        clock.Restart();
        var above = new List<byte[]> { native.IdentityOf(anchor, WalkedPath.Whole(Said))! };
        held = native.OpenDirectory(anchor, "tree", Said).Handle!;

        for (var below = 1; below < depth; below++)
        {
            _ = native.Entries(held, Said);
            above.Add(native.IdentityOf(held, WalkedPath.Whole(Said))!);
            var next = native.OpenDirectory(held, "d", Said).Handle!;
            held.Dispose();
            held = next;
        }

        _ = native.Entries(held, Said);

        for (var level = depth - 1; level >= 1; level--)
        {
            var up = native.OpenAbove(held, above[level], Said);
            held.Dispose();
            native.Remove(up, "d", directory: true, Said);
            held = up;
        }

        held.Dispose();
        native.Remove(anchor, "tree", directory: true, Said);

        return (made, clock.Elapsed);
    }

    /// <summary>
    /// What a measure of room is taken at is where the path leads, every link along it followed by the one walk of links
    /// (<see cref="LinkPaths"/>) - a chain of seventy, longer than the system follows itself on Linux, macOS and Windows -
    /// and then the nearest directory there that exists; and the room there is measured, never refused for the chain.
    /// </summary>
    [Fact]
    public void PhysicalFileSystem_FollowsLinksThroughLinkPaths()
    {
        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        Directory.CreateDirectory(temp.Combine("target"));

        // Made from the chain's head down, each to one not made yet: a junction made to one already made answers with
        // the chain it leads to resolved whole, and the system resolves a chain of links no further than its own budget -
        // made to one not there yet, the chain closes only when its last link is made, and the walk of it is the
        // harness's own.
        for (var index = 0; index < LongChain; index++)
        {
            TestLinks.DirectoryLink(temp.Combine($"link{index}"), index == LongChain - 1 ? temp.Combine("target") : temp.Combine($"link{index + 1}"));
        }

        Assert.Equal(Path.Combine(real, "target"), PhysicalFileSystem.MeasuredAt(temp.Combine("link0")));
        Assert.Equal(Path.Combine(real, "target"), PhysicalFileSystem.MeasuredAt(temp.Combine("link0", "build", "not-made")));
        Assert.True(Create().SpaceAt(temp.Combine("link0", "build")).TotalBytes > 0);
    }

    /// <summary>
    /// Room asked of a path whose walk meets a place it cannot see past - a link in a directory this user may not look in,
    /// which may lead onto any disk - is never measured where the path is written, nor left unmeasured: where it is taken
    /// at is raised, naming the place, by the measure too. Linux and macOS, where a directory's mode keeps this user out;
    /// one who looks past it, as root does, skips the test.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void RoomAskedPastAPlaceTheWalkCannotSeePast_IsNeverMeasuredWhereThePathIsWritten()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user out on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var locked = temp.Combine("locked");
        var asked = Path.Combine(locked, "way", "build");

        Directory.CreateSymbolicLink(Path.Combine(Directory.CreateDirectory(locked).FullName, "way"), Directory.CreateDirectory(temp.Combine("target")).FullName);
        File.SetUnixFileMode(locked, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(Directory.Exists(Path.Combine(locked, "way")), "This user reads past a directory's permissions.");

            var why = $"Where '{asked}' leads cannot be told past '{Path.Combine(real, "locked")}', which is a directory this process may not look up 'way' in, so whether a link is there cannot be told";

            Assert.Equal(why + ".", Assert.Throws<UntoldPathException>(() => PhysicalFileSystem.MeasuredAt(asked)).Message);
            Assert.Equal(why + ".", Assert.Throws<UntoldPathException>(() => DiskSpace.Measure(Create(), asked)).Message);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>On Windows, an interruption stops the looking between one entry and the next, rather than after the walk.</summary>
    [Fact]
    public void FindHeld_StopsForAnInterruption()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete what another program holds.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "file.txt"), "x");

        Assert.ThrowsAny<OperationCanceledException>(() => Create().FindHeld(temp.Combine("tree"), new CancellationToken(canceled: true)));
    }

    /// <summary>
    /// On Windows, every junction under a tree is removed as the link it is - one leading out of the tree and one
    /// leading back into it - and nothing either leads to; a symbolic link, which git removes itself, is left.
    /// </summary>
    [Fact]
    public void RemoveJunctions_RemovesEachJunctionAsALink_NeverWhatItLeadsTo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has directory junctions.");

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var outside = temp.WriteFile(Path.Combine("outside", "canary.txt"), "kept");
        var inside = temp.WriteFile(Path.Combine("tree", "real", "inner.txt"), "kept too");
        Directory.CreateDirectory(Path.Combine(tree, "build"));
        TestLinks.Junction(Path.Combine(tree, "build", "out"), temp.Combine("outside"));
        TestLinks.Junction(Path.Combine(tree, "back"), Path.Combine(tree, "real"));
        var symbolic = TestLinks.Try(() => Directory.CreateSymbolicLink(Path.Combine(tree, "linked"), temp.Combine("outside")));

        var removed = Create().RemoveJunctions(tree);

        Assert.Equal(
            [Path.Combine(tree, "back"), Path.Combine(tree, "build", "out")],
            removed.Order(StringComparer.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(Path.Combine(tree, "back")));
        Assert.False(Directory.Exists(Path.Combine(tree, "build", "out")));
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(inside));
        Assert.Equal(symbolic, Directory.Exists(Path.Combine(tree, "linked")));
    }

    /// <summary>
    /// A tree named through a '..' part - a sibling of another tree, named from inside it - has its junctions removed as
    /// any tree's are: the name Windows is handed is resolved first, never refused as one that is not a name.
    /// </summary>
    [Fact]
    public void RemoveJunctions_OnATreeNamedThroughDotDot_RemovesItsJunctions()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has directory junctions.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("outside", "canary.txt"), "kept");
        Directory.CreateDirectory(temp.Combine("tree"));
        Directory.CreateDirectory(temp.Combine("sibling"));
        TestLinks.Junction(temp.Combine("sibling", "data"), temp.Combine("outside"));

        var named = Path.Combine(temp.Path, "tree", "..", "sibling");
        var removed = Create().RemoveJunctions(named);

        Assert.Single(removed);
        Assert.False(Directory.Exists(temp.Combine("sibling", "data")));
        Assert.True(File.Exists(temp.Combine("outside", "canary.txt")));

        Create().DeleteDirectory(named);
        Assert.False(Directory.Exists(temp.Combine("sibling")));
    }

    /// <summary>
    /// A tree holding a junction is deleted whole and nothing the junction leads to goes with it: the runtime's own
    /// recursive delete removes a junction and then reports it refused, leaving every directory above it.
    /// </summary>
    [Fact]
    public void DeleteDirectory_DeletesATreeHoldingAJunction_AndNothingItLeadsTo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has directory junctions.");

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var outside = temp.WriteFile(Path.Combine("outside", "canary.txt"), "kept");
        Directory.CreateDirectory(Path.Combine(tree, "a", "b"));
        TestLinks.Junction(Path.Combine(tree, "a", "b", "out"), temp.Combine("outside"));

        Create().DeleteDirectory(tree);

        Assert.False(Directory.Exists(tree));
        Assert.True(File.Exists(outside));
    }

    /// <summary>
    /// A directory of the tree swapped for a link to a place outside, back and forth, while the tree is removed, leads
    /// the removal nowhere outside: each entry is removed relative to the directory it is in, held, so a link put where
    /// a directory was is removed as the link and the files outside stay.
    /// </summary>
    [Fact]
    public async Task DeleteDirectory_WhileADirectoryIsSwappedForALink_DeletesNothingOutside()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var files = Create();
        var tree = temp.Combine("tree");
        var x = Path.Combine(tree, "x");
        var real = temp.Combine("x-dir");
        var link = temp.Combine("x-link");
        var victim = outside.WriteFile("victim.txt", "the user's own file");
        Directory.CreateDirectory(real);

        TestLinks.OrSkip(() => TestLinks.DirectoryLink(link, outside.Path));

        using var stop = new CancellationTokenSource();
        var swapper = Task.Run(() => UnfollowedFilesTests.Swap(x, real, link, stop.Token), TestContext.Current.CancellationToken);

        try
        {
            for (var until = Environment.TickCount64 + 3000; Environment.TickCount64 < until && File.Exists(victim);)
            {
                Directory.CreateDirectory(tree);
                Quietly(() => File.WriteAllText(Path.Combine(real, "victim.txt"), "the remover's own"));
                Quietly(() => files.DeleteDirectory(tree));
            }
        }
        finally
        {
            await stop.CancelAsync();
            await swapper;
        }

        Assert.Equal("the user's own file", File.ReadAllText(victim));
        Assert.Single(Directory.GetFiles(outside.Path));
    }

    /// <summary>Does what <paramref name="act"/> does; a refusal or a file held at that instant passes, as the swap makes them.</summary>
    private static void Quietly(Action act)
    {
        try
        {
            act();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A tree that is itself a junction is not walked, so nothing behind it is looked at or removed.</summary>
    [Fact]
    public void RemoveJunctions_OnATreeThatIsItselfAJunction_TouchesNothingBehindIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has directory junctions.");

        using var temp = new TempDirectory();
        var behind = temp.Combine("behind");
        Directory.CreateDirectory(Path.Combine(behind, "deeper"));
        TestLinks.Junction(Path.Combine(behind, "deeper", "inner"), temp.Combine("behind"));
        TestLinks.Junction(temp.Combine("tree"), behind);

        Assert.Empty(Create().RemoveJunctions(temp.Combine("tree")));
        Assert.True(Directory.Exists(Path.Combine(behind, "deeper", "inner")));
    }

    /// <summary>
    /// A junction this process may not remove - the one reading of a failed Windows call raises the denial as an
    /// <see cref="UnauthorizedAccessException"/> (<see cref="Win32Files.Failed"/>) - stops the removal of a tree's junctions
    /// as any refusal does: naming it, with what was removed before it, never a denial passing the removal by.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AJunctionThisProcessMayNotRemove_StopsTheRemovalNamingIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows removes a junction this way.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("held"));
        Directory.CreateDirectory(temp.Combine("tree"));
        TestLinks.Junction(temp.Combine("tree", "junction"), temp.Combine("held"));

        JunctionRemovalException refused;

        using (TestLinks.Undeletable(temp.Combine("tree", "junction")))
        {
            refused = Assert.Throws<JunctionRemovalException>(() => Create().RemoveJunctions(temp.Combine("tree")));
        }

        Assert.Contains(temp.Combine("tree", "junction"), refused.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(temp.Combine("tree", "junction")), "the junction it may not remove was removed");
    }

    /// <summary>
    /// What is open is there, whatever Windows' words where it will not name it - ERROR_PATH_NOT_FOUND on a volume with no
    /// drive letter: refused in those words, a denial apart, and never of a type that says nothing is there. So each reader
    /// that takes such a type for nothing there says the file could not be read, or goes the safe way: a git directory's
    /// file is raised and not answered as missing, a tree whose alternates it reads is taken to borrow what the work writes,
    /// a pull says the file could not be read, and a place is told as one that could not be named.
    /// </summary>
    /// <param name="error">The error Windows gives as it is asked the name.</param>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(267)]
    [SupportedOSPlatform("windows")]
    public async Task WhatIsOpen_AndWindowsWillNotName_IsNeverReadAsNothingThere(int error)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names what is open this way.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new PhysicalFileSystem(harness.FilePermissions) { Native = new Unnameable(error) };
        var git = temp.Combine("git");
        var alternates = temp.WriteFile(Path.Combine("git", "objects", "info", "alternates"), temp.Combine("elsewhere", "objects") + "\n");
        var pins = new GitDirectoryPins();
        var words = new Win32Exception(error).Message;
        var type = error == 5 ? typeof(UnauthorizedAccessException) : typeof(IOException);

        temp.WriteFile(Path.Combine("tree", "log.txt"), "a line\n");
        pins.Pin(temp.Combine("tree"), git, git, written: [temp.Combine("tree")]);

        var named = Record.Exception(() => files.FinalPathAt(git));
        var read = Record.Exception(() => GitDirectoryFiles.Read(files, git, alternates, _ => false));
        var pulled = await Assert.ThrowsAsync<HarnessException>(() => SyncKit.Transport(harness, files).PullFileAsync(
            temp.Combine("tree"), "log.txt", 0, 16, [new IsolatedPath(temp.Combine("secrets"), Directory: true)], TestContext.Current.CancellationToken));
        var told = WindowsMountReach.Opened(git, files, WindowsDouble.Disks());

        Assert.Equal((type, $"{words} : '{git}'"), (named?.GetType(), named?.Message));
        Assert.Equal((type, $"{words} : '{Path.GetDirectoryName(alternates)}'"), (read?.GetType(), read?.Message));
        Assert.True(pins.BorrowsWritten(pins.Of(temp.Combine("tree"))!, files), "a tree whose alternates could not be read was taken to borrow nothing the work writes");
        Assert.Equal((HarnessExit.FileFailed, $"'log.txt' could not be read in '{temp.Combine("tree")}': {ReportText.Sentence($"{words} : '{temp.Combine("tree", "log.txt")}'")}"), (pulled.ExitCode, pulled.Message));
        Assert.Equal((null, $"'{git}' could not be opened and named: {words} : '{git}'"), (told.Place, told.Why));
    }

    /// <summary>
    /// The end of a held directory's listing is the two errors Windows ends one by - no more entries, and nothing found at
    /// all, its answer of a volume's root that holds nothing - and no other.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AHeldDirectorysListing_EndsWhereWindowsSaysNoMore_AndWhereAVolumesRootHoldsNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows ends a listing by an error.");

        Assert.Equal([2, 18], Enumerable.Range(0, 1000).Where(WindowsHeld.ListsNoMore));
    }

    /// <summary>This system's way of acting on held directories, but that Windows gives <paramref name="error"/> wherever it is asked the name of what is open.</summary>
    [SupportedOSPlatform("windows")]
    private sealed class Unnameable(int error) : PassThroughNative
    {
        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path) => OpenedFiles.NamedByWindows(path.Text, _ => (0, error));
    }

    /// <summary>
    /// A junction's look and removal raise a failed Windows call as the one reading of one raises it
    /// (<see cref="Win32Files.Failed"/>), naming the path: an entry gone between a walk's listing and the look is a
    /// <see cref="FileNotFoundException"/>, a file gone told from a refusal by its type alone; and a handle Windows will not
    /// name is refused naming the path it was opened by (<see cref="Win32Files.FailedHeld"/>).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AJunctionsLookAndRemoval_AndAHandlesNaming_RaiseAsTheOneReadingOfAFailedWindowsCall()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows looks at a junction this way.");

        using var temp = new TempDirectory();
        var gone = temp.Combine("gone");
        using var nothing = new SafeFileHandle(IntPtr.Zero, ownsHandle: false);

        var looked = Assert.IsType<FileNotFoundException>(Record.Exception(() => WindowsJunctions.KindOf(gone)));
        var removed = Assert.IsType<FileNotFoundException>(Record.Exception(() => WindowsJunctions.Remove(gone)));
        var named = Assert.IsType<IOException>(Record.Exception(() => OpenedFiles.FinalPath(nothing, gone)));

        Assert.All(new[] { looked.Message, removed.Message, named.Message }, message => Assert.EndsWith($"'{gone}'", message, StringComparison.Ordinal));
    }

    /// <summary>
    /// A volume mounted on a directory has a junction's tag, and is told apart by what it says it leads to: that volume, by
    /// its number, where a junction says a path, whatever that is called. Each is a link, and a directory is neither.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AMountedVolume_IsToldFromAJunction_ByWhatItSays()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume on a directory.");

        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("Volume{x}"));
        TestLinks.Junction(temp.Combine("junction"), temp.Combine("Volume{x}"));
        TestLinks.Junction(temp.Combine("mounted"), TestLinks.OnItsVolume(temp.Combine("Volume{x}")));

        try
        {
            Assert.Equal(
                [(JunctionKind.Junction, true), (JunctionKind.MountedVolume, true), (JunctionKind.None, false)],
                new[] { "junction", "mounted", "Volume{x}" }.Select(name => (WindowsJunctions.KindOf(temp.Combine(name)), Create().IsLink(temp.Combine(name)))));
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(temp.Combine("mounted"));
        }
    }

    /// <summary>Linux and macOS have no junctions, and nothing is removed there.</summary>
    [Fact]
    public void RemoveJunctions_RemovesNothing_OnLinuxAndMacOs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has directory junctions; see those tests.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "a.txt"), "x");
        TestLinks.Try(() => Directory.CreateSymbolicLink(temp.Combine(Path.Combine("tree", "linked")), temp.Combine("tree")));

        Assert.Empty(Create().RemoveJunctions(temp.Combine("tree")));
        Assert.True(File.Exists(temp.Combine(Path.Combine("tree", "a.txt"))));
    }

    /// <summary>On Linux and macOS nothing an open file or a current directory does stops a deletion, so nothing is held.</summary>
    [Fact]
    public void FindHeld_FindsNothing_OnLinuxAndMacOs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows refuses to delete what another program holds; see those tests.");

        using var temp = new TempDirectory();
        var held = temp.WriteFile(Path.Combine("tree", "held.txt"), "x");

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Empty(Create().FindHeld(temp.Combine("tree"), TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// How a link to a file stands says that it is one, and its length is its own, not that of what it leads to: one look
    /// tells both, as one that leads to nothing. A file is no link, and a directory no file.
    /// </summary>
    [Fact]
    public void StandingOf_SaysWhichFileIsALink()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteFile("file.txt", "twelve bytes");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(temp.Combine("link"), file));
        File.CreateSymbolicLink(temp.Combine("nowhere"), temp.Combine("absent"));
        Directory.CreateDirectory(temp.Combine("directory"));

        Assert.Equal((12, false), (Create().StandingOf(file)!.Length, Create().StandingOf(file)!.Link));
        Assert.True(Create().StandingOf(temp.Combine("link"))!.Link);
        Assert.NotEqual(12, Create().StandingOf(temp.Combine("link"))!.Length);
        Assert.True(Create().StandingOf(temp.Combine("nowhere"))!.Link);
        Assert.Null(Create().StandingOf(temp.Combine("directory")));
        Assert.Null(Create().StandingOf(temp.Combine("absent")));
    }

    /// <summary>
    /// On Linux and macOS a link says nothing of what kind of thing it leads to. One to a directory stands as any other
    /// does, as long as what it says, and is dated by itself and as no directory is: so nobody learns from one whether what
    /// it leads to is there, or is a directory. On Windows each is made for one kind, and one made for a directory is no file.
    /// </summary>
    [Fact]
    public void ALink_StandsAndIsDatedTheSame_WhateverItLeadsTo()
    {
        using var temp = new TempDirectory();
        var files = Create();
        var links = new[] { "to-directory", "to-file", "nowhere" }.Select(name => temp.Combine(name)).ToList();
        string[] targets = ["directóry", "file.txt", "gone"];

        Directory.CreateDirectory(temp.Combine(targets[0]));
        temp.WriteFile(targets[1], "file");
        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(links[0], targets[0]);
            File.CreateSymbolicLink(links[1], targets[1]);
            File.CreateSymbolicLink(links[2], targets[2]);
        });

        if (OperatingSystem.IsWindows())
        {
            Assert.Null(files.StandingOf(links[0]));
            Assert.Throws<FileNotFoundException>(() => files.LastWriteTimeUtc(links[0]));
            return;
        }

        foreach (var (link, target) in links.Zip(targets))
        {
            var standing = files.StandingOf(link)!;

            Assert.Equal((true, Encoding.UTF8.GetByteCount(target)), (standing.Link, standing.Length));
            Assert.Equal((standing.Written, standing.Created), (files.LastWriteTimeUtc(link), files.CreationTimeUtc(link)));
            Assert.Equal(new FileInfo(link).LastWriteTimeUtc, standing.Written);
            Assert.Throws<DirectoryNotFoundException>(() => files.DirectoryLastWriteTimeUtc(link));
        }
    }

    /// <summary>
    /// A directory that cannot be looked up raises what kept it from being, and gives no time: it is never taken for one
    /// that is gone, nor dated as what is not there reads.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ADirectoryThatCannotBeLookedUp_IsNotDated()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no directory that can be listed and not searched.");

        using var temp = new TempDirectory();
        var above = temp.Combine("unsearchable");
        var directory = Directory.CreateDirectory(Path.Combine(above, "in")).FullName;

        File.SetUnixFileMode(above, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(Directory.Exists(directory), "This user reads past a directory's permissions.");
            Assert.Throws<UnauthorizedAccessException>(() => Create().DirectoryLastWriteTimeUtc(directory));
        }
        finally
        {
            File.SetUnixFileMode(above, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// What is at a path is named as a file opened there is, a directory too, through each link on the way. What is not there
    /// is raised by the systems that open it to name it as the runtime raises a file not found - so it is told apart from
    /// what is there and will not open - and is where its links lead on Linux, which takes a name as it is.
    /// </summary>
    [Fact]
    public void FinalPathAt_NamesWhatIsThere_AsFinalPathOfDoes()
    {
        using var temp = new TempDirectory();
        var files = Create();
        var file = temp.WriteFile(Path.Combine("target", "a.txt"), "a");

        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("target"));

        using (var opened = files.OpenRead(file))
        {
            var named = files.FinalPathOf(opened);

            Assert.Equal(named, files.FinalPathAt(temp.Combine("way", "a.txt")));
            Assert.Equal(named, files.FinalPathAt(file));
            Assert.Equal(Path.GetDirectoryName(named), files.FinalPathAt(temp.Combine("way")));

            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(Path.Combine(Path.GetDirectoryName(named)!, "none"), files.FinalPathAt(temp.Combine("way", "none")));
            }
            else
            {
                Assert.Throws<FileNotFoundException>(() => files.FinalPathAt(temp.Combine("way", "none")));
            }
        }
    }

    /// <summary>
    /// A directory closed to this process stands where it did: it is named with the links on its way followed and, on macOS, in the letter case the disk keeps, whichever it is
    /// asked by. What is past it is not told. Red where macOS was asked to open it.
    /// </summary>
    [Fact]
    public void FinalPathAt_NamesADirectoryThisProcessMayNotOpen_AndOnMacOsNothingPastIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no mode bits.");

        using var temp = new TempDirectory();
        var files = Create();
        temp.WriteFile(Path.Combine("target", "Closed", "a.txt"), "a");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("target"));
        var closed = temp.Combine("target", "Closed");
        var stands = files.FinalPathAt(closed);

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(closed, UnixFileMode.None);

        try
        {
            Assert.SkipWhen(File.Exists(Path.Combine(closed, "a.txt")), "This user searches past a directory's permissions.");
            Assert.Equal(stands, files.FinalPathAt(temp.Combine("way", "Closed")));

            if (OperatingSystem.IsMacOS())
            {
                Assert.Throws<UnauthorizedAccessException>(() => files.FinalPathAt(temp.Combine("way", "Closed", "a.txt")));

                if (Directory.Exists(temp.Combine("way", "CLOSED")))
                {
                    Assert.Equal(stands, files.FinalPathAt(temp.Combine("way", "CLOSED")));
                }
            }
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// What is at a path, opened as the system opens it to start a program there, is named as a file opened there is - a
    /// directory too, through each link on the way - and is nothing where the system opens nothing: nothing there, or a
    /// directory on its way that is none (<see cref="IFileSystem.OpensAt"/>). One this process may not open - on Windows one
    /// whose attributes it is denied in a directory it may not list, on Linux and macOS one past a directory it may not
    /// search - is there, so it is raised, never answered as nothing. Red where what is not there is raised, where a link is
    /// named as itself, or where what may not be opened reads as nothing there.
    /// </summary>
    [Fact]
    public void OpensAt_NamesWhatTheSystemOpens_AndNothingWhereItOpensNothing()
    {
        using var temp = new TempDirectory();
        var files = Create();
        var file = temp.WriteFile(Path.Combine("target", "a.txt"), "a");

        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("target"));

        using (var opened = files.OpenRead(file))
        {
            var named = files.FinalPathOf(opened);

            Assert.Equal(named, files.OpensAt(temp.Combine("way", "a.txt")));
            Assert.Equal(Path.GetDirectoryName(named), files.OpensAt(temp.Combine("way")));
        }

        Assert.Null(files.OpensAt(temp.Combine("way", "none")));
        Assert.Null(files.OpensAt(temp.Combine("none", "a.txt")));

        var target = temp.Combine("target");

        if (OperatingSystem.IsWindows())
        {
            using var closed = TestLinks.Unlisted(target, "a.txt");

            Assert.SkipWhen(closed is null, "This user lists a directory past its permissions.");
            Assert.Throws<UnauthorizedAccessException>(() => files.OpensAt(file));
            return;
        }

        File.SetUnixFileMode(target, UnixFileMode.None);

        try
        {
            Assert.SkipWhen(File.Exists(file), "This user searches past a directory's permissions.");
            Assert.Throws<UnauthorizedAccessException>(() => files.OpensAt(file));
        }
        finally
        {
            File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// An open file named by its volume's device is named as by its drive's letter, however it was opened - through a link, in another case, a directory, a drive's
    /// root - with no drive's root opened where Windows says what its letter is linked to; by no letter put over a directory, the drive's root itself or below it, nor
    /// one of another device; and by none where the handle holds nothing: what stands in where a container may not ask the letter (<see cref="OpenedFiles.ByDevice(SafeFileHandle, string)"/>).
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AnOpenFile_IsNamedByItsVolumesDevice_AsByItsDrivesLetter()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names a drive by a letter.");

        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("target", "a.txt"), "a");
        TestLinks.DirectoryLink(temp.Combine("way"), temp.Combine("target"));

        foreach (var path in new[] { temp.Combine("target", "a.txt"), temp.Combine("way", "A.TXT"), temp.Combine("way"), Path.GetPathRoot(temp.Path)! })
        {
            using var opened = Win32Files.OpenDirectory(path);

            Assert.Equal(OpenedFiles.FinalPath(opened, path), OpenedFiles.ByDevice(opened, path));

            // The drive the path names is asked first, and is no more than that.
            Assert.Equal(OpenedFiles.FinalPath(opened, path), OpenedFiles.ByDevice(opened, @"Q:\elsewhere"));
        }

        // The letter the file was opened by comes first, and is passed by where it is only put over a place of another: every letter here opens the drive's root.
        var file = temp.Combine("target", "a.txt");

        using (var opened = Win32Files.OpenDirectory(file))
        {
            var named = OpenedFiles.FinalPath(opened, file);
            var own = Path.GetPathRoot(named)!;
            var device = Win32Files.DosDevice(own[..2]);

            Assert.NotNull(device);

            string? Told(string drive, Func<string, string?> linked) => OpenedFiles.ByDevice(opened, file, [drive], linked);

            Assert.Equal(named, Told(own, _ => null));
            Assert.Null(Told(own, _ => @"\??\" + own));
            Assert.Null(Told(own, letter => $@"\Device\LanmanRedirector\;{letter}0\server\share"));

            // A letter no drive has opens nothing, so its link alone names the file.
            var free = "ZYXWVUTSRQPONMLKJIHGFEDCBA".Select(letter => $@"{letter}:\").Except(Environment.GetLogicalDrives()).First();

            Assert.Equal(free + named[own.Length..], Told(free, _ => device));
            Assert.Null(Told(free, _ => null));
        }

        using var none = new SafeFileHandle(IntPtr.Zero, ownsHandle: false);

        Assert.Null(OpenedFiles.ByDevice(none, temp.Path));
    }

    /// <summary>
    /// The name the system gives an open file, or what is at a path, is taken only once it is walked by name to that very
    /// file: one that names another - here a file beside it - or only the last names of its path, as macOS gives for a path
    /// deeper than it keeps, is refused, naming why; the true one is taken. Linux names what is at a path where its links
    /// lead, opening nothing, so there the open file's name alone is asked of the system.
    /// </summary>
    [Fact]
    public void TheNameTheSystemGivesAnOpenFile_IsTakenOnlyWhereItLeadsToThatFile()
    {
        using var temp = new TempDirectory();
        var top = Create().ResolveLinks(temp.Path);
        var named = Path.Join(top, "a", "held.txt");
        var other = Path.Join(top, "other.txt");
        var tail = Path.Join("a", "held.txt");

        Directory.CreateDirectory(Path.Join(top, "a"));
        File.WriteAllText(named, "held");
        File.WriteAllText(other, "other");

        foreach (var (told, why) in new[] { (other, "another is there"), (tail, "it is no whole path") })
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create()) { Native = new Telling(told) };
            var refused = $"'{told}', the name the system gives, is not taken: {why}.";

            using (var opened = files.OpenRead(named))
            {
                Assert.Equal(refused, Assert.Throws<IOException>(() => files.FinalPathOf(opened)).Message);
            }

            if (!OperatingSystem.IsLinux())
            {
                Assert.Equal(refused, Assert.Throws<IOException>(() => files.FinalPathAt(named)).Message);
            }
        }

        var truly = new PhysicalFileSystem(FilePermissionsFactory.Create()) { Native = new Telling(named) };

        using (var opened = truly.OpenRead(named))
        {
            Assert.Equal(named, truly.FinalPathOf(opened));
        }

        Assert.Equal(named, truly.FinalPathAt(named));
    }

    /// <summary>
    /// A path that is no whole one on this system - which the system reads against whatever directory is current, on
    /// Windows a drive's letter and colon alone as the directory current on that drive - is never opened to be named: it is
    /// refused as an argument no caller may give, naming it, so no place is ever judged at a directory that only happened
    /// to be current.
    /// </summary>
    [Fact]
    public void FinalPathAt_RefusesAPathThatIsNoWholeOne_NamingIt()
    {
        var files = Create();
        string[] asked = OperatingSystem.IsWindows() ? ["x", "X:", "X:x", @"\x", "/x"] : ["x", @"C:\x"];

        Assert.Equal(
            [.. asked.Select(path => ((string?)"path", $"'{path}' is no whole path, which is read against whatever directory is current, so it is never opened (Parameter 'path')"))],
            asked.Select(Refused));

        (string?, string) Refused(string path)
        {
            var refused = Assert.Throws<ArgumentException>(() => files.FinalPathAt(path));

            return (refused.ParamName, refused.Message);
        }
    }

    /// <summary>
    /// macOS takes a name in another letter case, with a character that folds to one of its own, or with an accent written
    /// apart from its letter. What is there has the name it was made with, whichever of those it is asked by.
    /// </summary>
    [Theory]
    [InlineData("kube", "KUBE")]
    [InlineData("kube", "\u212Aube")]
    [InlineData("ssh", "\u017Fsh")]
    [InlineData("caf\u00E9", "cafe\u0301")]
    [InlineData("cafe\u0301", "CAF\u00C9")]
    public void OnMacOs_WhatIsThere_IsNamedAsItWasMade(string made, string asked)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS takes a name that is spelt this way for another.");

        using var temp = new TempDirectory();

        temp.WriteFile(Path.Combine(made, "key"), "key");
        Assert.SkipUnless(File.Exists(temp.Combine(asked, "KEY")), "This volume tells letter cases apart.");

        Assert.Equal(Path.Combine(Create().FinalPathAt(temp.Path), made, "key"), Create().FinalPathAt(temp.Combine(asked, "KEY")));
        Assert.Equal(Path.Combine(Create().FinalPathAt(temp.Path), made), Create().FinalPathAt(temp.Combine(asked)));
    }

    /// <summary>macOS is asked what is at a path without waiting on it, as reading a pipe that nothing writes does.</summary>
    [Fact]
    public async Task OnMacOs_APipe_IsNamedWithoutWaitingOnIt()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only macOS is asked by opening what is there where that can be a pipe.");

        using var temp = new TempDirectory();

        using (var made = Process.Start("mkfifo", [temp.Combine("pipe")]))
        {
            await made.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, made.ExitCode);
        }

        var named = Task.Run(() => Create().FinalPathAt(temp.Combine("pipe")), TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(Create().FinalPathAt(temp.Path), "pipe"), await named.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A link is told from what it points at, and from a directory below a link, which is not one itself;
    /// nothing at all is no link.
    /// </summary>
    [Fact]
    public void IsLink_IsTheLinkItself_NotWhatIsBelowOrBeyondIt()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("target", "sub", "file.txt"), "x");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("link"), temp.Combine("target")));

        Assert.True(Create().IsLink(temp.Combine("link")));
        Assert.False(Create().IsLink(temp.Combine("target")));
        Assert.False(Create().IsLink(temp.Combine(Path.Combine("link", "sub"))));
        Assert.False(Create().IsLink(temp.Combine("absent")));
    }

    /// <summary>
    /// What a symbolic link names is told as git stores it, never followed: a path of its own, one nothing is at, and a
    /// directory alike, its separators forward slashes where the platform's own are not. A file, a directory, what is below
    /// a link and nothing at all name nothing.
    /// </summary>
    [Fact]
    public void SymbolicLinkTarget_IsWhatTheLinkItselfNames_AsGitStoresIt_NeverWhereItLeads()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("target", "file.txt"), "x");
        var nowhere = Path.Combine("no", "where.txt");

        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(temp.Combine("dangling"), nowhere);
            Directory.CreateSymbolicLink(temp.Combine("link"), "target");
        });

        Assert.Equal(
            ["no/where.txt", "target", null, null, null, null],
            new[] { "dangling", "link", "target", Path.Combine("target", "file.txt"), Path.Combine("link", "file.txt"), "absent" }
                .Select(path => Create().SymbolicLinkTarget(temp.Combine(path))));
    }

    /// <summary>A junction is a link, and no symbolic link, which is the one kind a commit can hold: it names nothing.</summary>
    [Fact]
    public void SymbolicLinkTarget_OfAJunction_IsNone()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has junctions.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("target"));
        TestLinks.Junction(temp.Combine("junction"), temp.Combine("target"));

        Assert.True(Create().IsLink(temp.Combine("junction")));
        Assert.Null(Create().SymbolicLinkTarget(temp.Combine("junction")));
    }

    [Fact]
    public void WriteAllTextAtomic_WritesUtf8WithoutAByteOrderMark_CreatingParentDirectories()
    {
        // A byte order mark at the start of config.json or .gitignore is a stray
        // character to every tool that does not expect one.
        using var temp = new TempDirectory();
        var path = temp.Combine("nested", "deeper", "config.json");

        Create().WriteAllTextAtomic(path, "ação", TestContext.Current.CancellationToken);

        Assert.Equal(Encoding.UTF8.GetBytes("ação"), File.ReadAllBytes(path));

        // What compares what it would write with what a tree holds is told the same bytes, with nothing written.
        Assert.Equal(File.ReadAllBytes(path), WholeFiles.BytesOf(File.ReadAllText(path)));
    }

    /// <summary>
    /// A text written whole whose writing meets a full disk raises what the write met, as it came: its writer's close after
    /// it, flushing to the same full disk, is no end of its own (TemporaryBeside.Written). Red where the writer is closed
    /// around the writing, its flush's failure raised in the write's place (WholeFiles.WriteAllTextAtomic).
    /// </summary>
    [Fact]
    public void WriteAllTextAtomic_WhoseWriteMeetsAFullDisk_RaisesTheWritesFailure_NeverItsWritersClose()
    {
        using var temp = new TempDirectory();
        var full = new FullAsItWritesFileSystem(Create()) { Full = true };

        var raised = Assert.Throws<IOException>(() => full.WriteAllTextAtomic(temp.Combine("config.json"), new string('x', 10_000), TestContext.Current.CancellationToken));

        Assert.Equal(FullAsItWritesFileSystem.WriteFailed, raised.Message);
    }

    [Fact]
    public void WriteAllTextAtomic_ReplacesAnExistingFile_AndLeavesNoTemporaryFileBehind()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("config.json", "old");

        Create().WriteAllTextAtomic(path, "new", TestContext.Current.CancellationToken);

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(temp.Path));
    }

    /// <summary>
    /// A write that fails part of the way through leaves the file as it was, and no temporary file beside it: the rename
    /// that puts the new file in place is never made.
    /// </summary>
    [Fact]
    public void WriteAtomic_AWriteThatFails_LeavesTheFileAsItWas_AndNoTemporaryFileBehind()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");

        var raised = Assert.Throws<IOException>(() => Create().WriteAtomic(path, stream =>
        {
            stream.Write("half of the new"u8);
            throw new IOException("There is not enough space on the disk.");
        }, TestContext.Current.CancellationToken));

        Assert.Equal("There is not enough space on the disk.", raised.Message);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(temp.Path));
    }

    /// <summary>
    /// What a whole write's writer wrote is put on the disk where it asks it, before the file is in its place; a stream open
    /// on no file this file system opened is refused, naming what it is.
    /// </summary>
    [Fact]
    public void PutOnDisk_IsAskedByAWholeWritesWriter_AndRefusesAStreamOnNoFile()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("log.jsonl");
        var files = Create();

        files.WriteAtomic(
            path,
            stream =>
            {
                stream.Write("one\n"u8);
                files.PutOnDisk(stream);
                Assert.False(File.Exists(path));
                stream.Write("two\n"u8);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal("one\ntwo\n", File.ReadAllText(path));

        using var memory = new MemoryStream();

        Assert.Equal(
            "a MemoryStream is open on no file this file system opened, so what it holds cannot be put on the disk",
            Assert.Throws<NotSupportedException>(() => files.PutOnDisk(memory)).Message);
    }

    /// <summary>
    /// A write into its directory as it stands never makes that directory: where it is not there - removed by another
    /// process, which owns its end - the write fails, and nothing is made in its place; into one that is there, the file is
    /// written whole, as by any atomic write, and no temporary file is left beside it.
    /// </summary>
    [Fact]
    public void WriteAtomicIntoExisting_NeverMakesItsDirectory()
    {
        using var temp = new TempDirectory();
        var gone = temp.Combine("gone", "record.json");
        var there = temp.Combine("record.json");

        Assert.Throws<DirectoryNotFoundException>(() => Create().WriteAtomicIntoExisting(gone, stream => stream.Write("{}"u8), TestContext.Current.CancellationToken));
        Create().WriteAtomicIntoExisting(there, stream => stream.Write("{}"u8), TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(temp.Combine("gone")));
        Assert.Equal("{}", File.ReadAllText(there));
        Assert.Equal([there], Directory.GetFiles(temp.Path));
    }

    /// <summary>
    /// A file written whole again, by either atomic write, keeps its mode: a script stays one the system runs, and a file
    /// of its owner's alone stays so. A file new to its place keeps the mode it was made with.
    /// </summary>
    [Fact]
    public async Task AnAtomicWrite_KeepsTheModeOfTheFileItReplaces()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no mode with a file.");

        using var temp = new TempDirectory();
        var fileSystem = Create();
        var permissions = FilePermissionsFactory.Create();
        var script = temp.WriteFile("run.sh", "#!/bin/sh\n");
        var secret = temp.WriteFile("secret.env", "KEY=1\n");
        permissions.SetExecutable(script, executable: true);
        fileSystem.ProtectSecretFile(secret);

        await fileSystem.WriteAllBytesAtomicAsync(script, "#!/bin/sh\necho again\n"u8.ToArray(), TestContext.Current.CancellationToken);
        fileSystem.WriteAtomic(secret, stream => stream.Write("KEY=2\n"u8), TestContext.Current.CancellationToken);
        fileSystem.WriteAllTextAtomic(temp.Combine("new.txt"), "new", TestContext.Current.CancellationToken);

        Assert.True(permissions.IsExecutable(script), "a write took the script's execute bit");
        Assert.True(permissions.IsPrivate(secret), "a write opened a file of its owner's alone to others");
        Assert.False(permissions.IsExecutable(temp.Combine("new.txt")));
    }

    /// <summary>
    /// A pipe is refused before it is opened, said for what it is: its open would wait for a writer past any stop. A
    /// regular file beside it is read as ever.
    /// </summary>
    [Fact]
    public async Task OpenRead_RefusesAPipe_BeforeOpeningIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no pipe among a directory's files.");

        using var temp = new TempDirectory();
        var fileSystem = Create();
        var pipe = temp.Combine("pipe");
        using (var made = System.Diagnostics.Process.Start("mkfifo", [pipe]))
        {
            await made.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, made.ExitCode);
        }

        // Opened beside the test, so an open that waits fails the test rather than holding it.
        var refused = await Record.ExceptionAsync(() => Task.Run(() => fileSystem.OpenRead(pipe).Dispose(), TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.Equal($"'{pipe}' is a pipe, which is no file to read", Assert.IsType<IOException>(refused).Message);
        Assert.Equal("text", fileSystem.ReadAllText(temp.WriteFile("plain.txt", "text")));
    }

    /// <summary>
    /// A socket, whose open each system refuses in its own words - ENXIO on Linux, EOPNOTSUPP on macOS - is refused said
    /// for what it is, as a stat would say it, never as the open's failure.
    /// </summary>
    [Fact]
    public void OpenRead_RefusesASocket_SayingWhatItIs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A read on Windows opens no socket by its path.");

        using var temp = new TempDirectory();
        var socketPath = temp.Combine("s");
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
        socket.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(socketPath));

        Assert.Equal($"'{socketPath}' is a socket, which is no file to read", Assert.Throws<IOException>(() => Create().OpenRead(socketPath).Dispose()).Message);
    }

    /// <summary>
    /// A copy opens what it copies as a read does, so a pipe is refused before anything waits on it, and nothing is
    /// written of it: its open would wait for a writer past any stop.
    /// </summary>
    [Fact]
    public async Task ACopy_RefusesAPipe_BeforeWaitingOnIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no pipe among a directory's files.");

        using var temp = new TempDirectory();
        var fileSystem = Create();
        var pipe = temp.Combine("pipe");
        var cancellationToken = TestContext.Current.CancellationToken;

        using (var made = System.Diagnostics.Process.Start("mkfifo", [pipe]))
        {
            await made.WaitForExitAsync(cancellationToken);
            Assert.Equal(0, made.ExitCode);
        }

        // Copied beside the test, so a copy that waits fails the test rather than holding it.
        var copied = await Record.ExceptionAsync(() => Task.Run(() => fileSystem.CopyFile(pipe, temp.Combine("copy")), cancellationToken).WaitAsync(TestBound.Hang, cancellationToken));
        var kept = await Record.ExceptionAsync(() => Task.Run(() => fileSystem.CopyToTemporaryFile(pipe), cancellationToken).WaitAsync(TestBound.Hang, cancellationToken));

        Assert.Equal($"'{pipe}' is a pipe, which is no file to read", Assert.IsType<IOException>(copied).Message);
        Assert.Equal($"'{pipe}' is a pipe, which is no file to read", Assert.IsType<IOException>(kept).Message);
        Assert.False(File.Exists(temp.Combine("copy")));
    }

    /// <summary>
    /// A copy is of what was opened, and keeps what the system's own copy keeps of it: its date, and on Linux and macOS its
    /// mode. One is never made over another that is there unless asked, nor ever over the file it copies, which is left as
    /// it is.
    /// </summary>
    [Fact]
    public void ACopy_KeepsItsDateAndMode_AndIsNeverMadeOverWhatItCopies()
    {
        using var temp = new TempDirectory();
        var fileSystem = Create();
        var source = temp.WriteFile("source.txt", "source");
        var copy = temp.Combine("copy.txt");
        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        File.SetLastWriteTimeUtc(source, written);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        fileSystem.CopyFile(source, copy);

        var copied = fileSystem.CopyToTemporaryFile(source);

        try
        {
            foreach (var made in new[] { copy, copied })
            {
                Assert.Equal(("source", written), (File.ReadAllText(made), File.GetLastWriteTimeUtc(made)));

                if (!OperatingSystem.IsWindows())
                {
                    Assert.Equal(File.GetUnixFileMode(source), File.GetUnixFileMode(made));
                }
            }
        }
        finally
        {
            File.Delete(copied);
        }

        File.WriteAllText(copy, "other, and longer than the source");
        Assert.ThrowsAny<IOException>(() => fileSystem.CopyFile(source, copy));
        Assert.Equal("other, and longer than the source", File.ReadAllText(copy));
        fileSystem.CopyFile(source, copy, overwrite: true);
        Assert.Equal("source", File.ReadAllText(copy));

        Assert.ThrowsAny<IOException>(() => fileSystem.CopyFile(source, source, overwrite: true));
        Assert.Equal("source", File.ReadAllText(source));
    }

    /// <summary>
    /// A walk that passes by what it cannot read gives every file it reaches - never through a directory link - and tells
    /// of a directory beneath it it could not read, where a whole walk would stop at it; the directory walked itself
    /// unread fails it.
    /// </summary>
    [Fact]
    public void AReachableWalk_PassesByADirectoryItCannotRead()
    {
        using var temp = new TempDirectory();
        var fileSystem = Create();
        temp.WriteFile("top.txt", "t");
        temp.WriteFile(Path.Combine("a", "x.txt"), "x");
        temp.WriteFile(Path.Combine("a", "b", "y.txt"), "y");
        var unread = new List<string>();

        Assert.Equal(
            fileSystem.EnumerateFiles(temp.Path, recursive: true).Order(StringComparer.Ordinal),
            fileSystem.EnumerateReachableFiles(temp.Path, (place, _) => unread.Add(place)).Order(StringComparer.Ordinal));
        Assert.Empty(unread);

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var locked = temp.Combine("locked");
        temp.WriteFile(Path.Combine("locked", "z.txt"), "z");
        File.SetUnixFileMode(locked, UnixFileMode.None);

        try
        {
            Assert.SkipWhen(Lists(locked), "This process reads every directory: it runs as root.");

            var reached = fileSystem.EnumerateReachableFiles(temp.Path, (place, _) => unread.Add(place)).Select(file => Path.GetRelativePath(temp.Path, file)).Order(StringComparer.Ordinal);

            Assert.Equal([Path.Combine("a", "b", "y.txt"), Path.Combine("a", "x.txt"), "top.txt"], reached);
            Assert.Equal([locked], unread);
            Assert.Throws<UnauthorizedAccessException>(() => fileSystem.EnumerateReachableFiles(locked, (_, _) => { }).ToList());
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // Whether this process lists the directory all the same, as one that runs as root lists every one.
        static bool Lists(string directory)
        {
            try
            {
                _ = Directory.EnumerateFileSystemEntries(directory).Any();
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// A file a reader holds open, as every read here holds one - sharing its deletion - is replaced all the same, on every
    /// system: the reader goes on reading the file it opened, and the next to open it reads the new one. A record is
    /// streamed while it is read, and another sync may write it meanwhile.
    /// </summary>
    [Fact]
    public void WriteAtomic_ReplacesAFileAReaderHoldsOpen_WhichGoesOnReadingTheOldOne()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("graph.json", "old");
        var fileSystem = Create();

        using (var reader = new StreamReader(fileSystem.OpenRead(path)))
        {
            fileSystem.WriteAllTextAtomic(path, "new", TestContext.Current.CancellationToken);

            Assert.Equal("old", reader.ReadToEnd());
            Assert.Equal("new", fileSystem.ReadAllText(path));
        }

        Assert.Equal([path], Directory.GetFiles(temp.Path));
    }

    /// <summary>
    /// A large text is encoded a little at a time, never into one buffer: encoding it at once takes a buffer of the most
    /// bytes it could encode to, three times its length, which the runtime's shared pool then keeps.
    /// </summary>
    [Fact]
    public void WriteAllTextAtomic_EncodesALargeTextALittleAtATime()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("large.txt");
        var text = new string('a', 8 << 20);
        var fileSystem = Create();
        fileSystem.WriteAllTextAtomic(temp.Combine("warm.txt"), "warm", TestContext.Current.CancellationToken);

        var before = GC.GetAllocatedBytesForCurrentThread();
        fileSystem.WriteAllTextAtomic(path, text, TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(text.Length, new FileInfo(path).Length);
        Assert.True(allocated < text.Length / 8, $"writing a text of {text.Length:N0} characters allocated {allocated:N0} bytes");
    }

    [Fact]
    public async Task WriteAllTextAtomic_SurvivesConcurrentWriters()
    {
        // Two runs initialising one repository race exactly like this. No writer may fail,
        // and the file must end up as one writer's whole content, never a mixture.
        using var temp = new TempDirectory();
        var path = temp.Combine("config.json");
        var fileSystem = Create();
        var contents = Enumerable.Range(0, 8).Select(index => new string((char)('a' + index), 8192)).ToArray();

        await Task.WhenAll(contents.Select(content => Task.Run(
            () =>
            {
                for (var round = 0; round < 5; round++)
                {
                    fileSystem.WriteAllTextAtomic(path, content, TestContext.Current.CancellationToken);
                }
            },
            TestContext.Current.CancellationToken)));

        Assert.Contains(File.ReadAllText(path), contents);
        Assert.Equal([path], Directory.GetFiles(temp.Path));
    }

    [Fact]
    public void DeleteDirectory_RemovesReadOnlyFiles()
    {
        // git marks its object files read only, and Windows refuses to delete those.
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var file = temp.WriteFile(Path.Combine("tree", "objects", "ab", "cdef"), "blob");
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);

        Create().DeleteDirectory(tree);

        Assert.False(Directory.Exists(tree));
    }

    [Fact]
    public void DeleteDirectory_DoesNothing_WhenTheDirectoryIsAbsent()
    {
        using var temp = new TempDirectory();

        Create().DeleteDirectory(temp.Combine("absent"));

        Assert.True(Directory.Exists(temp.Path));
    }

    /// <summary>
    /// A link is removed as itself by either removal wherever it leads - to a directory, whose content stays, and to one gone
    /// since, as a junction on Windows whose target is gone - and emptying refuses it, for the directory it leaves standing is
    /// none, and leaves the link. Red where a removal asks where the link leads: one to nothing is then left, and said gone.
    /// </summary>
    /// <param name="removal">The member that removes.</param>
    /// <param name="toNothing">Whether what the link leads to is gone.</param>
    [Theory]
    [InlineData(nameof(IFileSystem.DeleteFile), true)]
    [InlineData(nameof(IFileSystem.DeleteFile), false)]
    [InlineData(nameof(IFileSystem.DeleteDirectory), true)]
    [InlineData(nameof(IFileSystem.DeleteDirectory), false)]
    [InlineData(nameof(IFileSystem.EmptyDirectory), true)]
    [InlineData(nameof(IFileSystem.EmptyDirectory), false)]
    public void ALinkToADirectory_IsRemovedAsItself_WhereverItLeads(string removal, bool toNothing)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var files = Create();
        var kept = outside.WriteFile(Path.Combine("target", "kept.txt"), "kept");
        var link = temp.Combine("link");
        TestLinks.DirectoryLink(link, Path.GetDirectoryName(kept)!);

        if (toNothing)
        {
            File.Delete(kept);
            Directory.Delete(Path.GetDirectoryName(kept)!);
        }

        switch (removal)
        {
            case nameof(IFileSystem.DeleteFile):
                files.DeleteFile(link);
                break;
            case nameof(IFileSystem.DeleteDirectory):
                files.DeleteDirectory(link);
                break;
            default:
                Assert.Throws<LinkOnTheWayException>(() => files.EmptyDirectory(link, [], TestContext.Current.CancellationToken));
                break;
        }

        Assert.Equal(removal == nameof(IFileSystem.EmptyDirectory) ? PathKind.Link : PathKind.None, files.KindOf(link));
        Assert.Equal(!toNothing, File.Exists(kept));
    }

    /// <summary>
    /// Each removal of a place the file system would not look at - its directory one this process may list but not search -
    /// raises what kept it, and the place stays: never taken for one already gone, which only a look that found none says.
    /// Red where a removal asks whether the place exists alone.
    /// </summary>
    /// <param name="removal">The member that removes.</param>
    [Theory]
    [InlineData(nameof(IFileSystem.DeleteFile))]
    [InlineData(nameof(IFileSystem.DeleteDirectory))]
    [InlineData(nameof(IFileSystem.EmptyDirectory))]
    [UnsupportedOSPlatform("windows")]
    public void ARemovalOfAPlaceThatCannotBeLookedAt_RaisesWhatKeptIt_NeverTakingItForGone(string removal)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user out on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var files = Create();
        var file = temp.WriteFile(Path.Combine("closed", "kept.txt"), "kept");
        var inside = temp.WriteFile(Path.Combine("closed", "tree", "kept.txt"), "kept");
        var closed = temp.Combine("closed");

        File.SetUnixFileMode(closed, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(File.Exists(file), "This user reads past a directory's permissions.");

            Assert.Throws<UnauthorizedAccessException>(removal switch
            {
                nameof(IFileSystem.DeleteFile) => () => files.DeleteFile(file),
                nameof(IFileSystem.DeleteDirectory) => () => files.DeleteDirectory(Path.Combine(closed, "tree")),
                _ => () => files.EmptyDirectory(Path.Combine(closed, "tree"), [], TestContext.Current.CancellationToken),
            });
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.Equal((true, true), (File.Exists(file), File.Exists(inside)));
        Assert.Contains(
            Prose.Words(
                "A removal asks what stands at the name too (`IFileSystem.DeleteFile`, `DeleteDirectory`, `EmptyDirectory`), and so does "
                + "the look whether what it removed is gone: a link is removed as itself wherever it leads, to nothing too - "
                + "`EmptyDirectory`, which leaves the directory standing, refuses one - it does nothing only where the file system looked "
                + "and found none, and where the look failed it raises what kept it, so what still stands is never said to be gone."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Emptying a directory deletes everything in it but the entries it is told to keep - a file and a directory of
    /// that name, whatever they hold - read-only files and paths past 260 characters among what goes, and a link in it
    /// as the link, never what it leads to; the directory itself stays. An absent directory is nothing to empty.
    /// </summary>
    [Fact]
    public void EmptyDirectory_DeletesAllButWhatIsKept_LinksAsThemselves_AndPathsPastTheShortLimit()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var tree = temp.Combine("tree");
        var canary = outside.WriteFile("canary.txt", "kept");
        var kept = temp.WriteFile(Path.Combine("tree", ".git"), "gitdir: elsewhere");
        var keptBelow = temp.WriteFile(Path.Combine("tree", "kept", "inside.txt"), "kept with its directory");
        var readOnly = temp.WriteFile(Path.Combine("tree", "objects", "ab", "cdef"), "blob");
        File.SetAttributes(readOnly, File.GetAttributes(readOnly) | FileAttributes.ReadOnly);
        var deep = Path.Combine(tree, "build");

        while (deep.Length <= 300)
        {
            deep = Path.Combine(deep, "a-directory-a-build-makes-deep-in-its-tree");
        }

        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "object.o"), "made by a build");
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(tree, "out"), outside.Path));

        Create().EmptyDirectory(tree, [".git", "kept"], TestContext.Current.CancellationToken);

        Assert.Equal([".git", "kept"], Directory.EnumerateFileSystemEntries(tree).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("gitdir: elsewhere", File.ReadAllText(kept));
        Assert.True(File.Exists(keptBelow));
        Assert.True(File.Exists(canary));

        Create().EmptyDirectory(temp.Combine("absent"), [], TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(temp.Combine("absent")));
    }

    /// <summary>
    /// Emptying a directory that is stopped deletes no further entry once it is: the interruption is met between one entry
    /// and the next, and what is kept stays.
    /// </summary>
    [Fact]
    public void EmptyDirectory_Stopped_DeletesNothingMore()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        temp.WriteFile(Path.Combine("tree", ".git"), "gitdir: elsewhere");
        temp.WriteFile(Path.Combine("tree", "a.txt"), "a");
        temp.WriteFile(Path.Combine("tree", "b.txt"), "b");
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();

        Assert.Throws<OperationCanceledException>(() => Create().EmptyDirectory(tree, [".git"], stopped.Token));

        Assert.Equal([".git", "a.txt", "b.txt"], Directory.EnumerateFileSystemEntries(tree).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// On Linux and macOS a removal tells a directory a volume is mounted on - which it never goes into, so a mount in a tree
    /// it deletes or empties keeps everything on it - from one of the volume it is in: the system's own mounts are such
    /// directories, /proc on Linux and /dev on macOS, and a directory just made beside a file is none. Told alike without
    /// opening it to read, as one this user may not open is (HeldDirectory.IsMountedUnopened). Windows has its own
    /// test: a mounted volume there is a reparse point, refused as itself by its removal.
    /// </summary>
    [Fact]
    public void AVolumeMountedOnADirectory_IsToldFromADirectoryOfTheVolumeItIsIn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a volume mounted on a directory is a reparse point, never held as a directory.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("child"));
        using var system = Create().Hold("/", "/", make: false);
        using var tree = Create().Hold(temp.Path, temp.Path, make: false);

        Assert.True(system.IsMountedOn(OperatingSystem.IsLinux() ? "proc" : "dev"));
        Assert.False(tree.IsMountedOn("child"));

        Assert.All(
            OperatingSystem.IsLinux() ? new[] { "proc", "dev" } : ["dev"],
            name => Assert.True(system.IsMountedUnopened(Assert.Single(system.Entries(), entry => entry.Name == name)), name));
        Assert.False(tree.IsMountedUnopened(Assert.Single(tree.Entries())));
    }

    /// <summary>
    /// The device a file is on, as the runtime's own stat reads it - what tells a mounted volume from the directory it is
    /// mounted in where the system marks no mount - is one for two files of one volume, and another for a file of the
    /// system's own mount: read at any other place of the status, a time or a file's number, the two files would differ.
    /// </summary>
    [Fact]
    public void TheDeviceAFileIsOn_IsItsVolumes()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows numbers no device this way; its mounted volumes are reparse points.");
            return;
        }

        using var temp = new TempDirectory();
        var one = temp.WriteFile("one.txt", "one");
        var two = temp.WriteFile(Path.Combine("child", "two.txt"), "two, longer");
        var elsewhere = OperatingSystem.IsLinux() ? "/proc/self/status" : "/dev/null";
        using var first = File.OpenHandle(one);
        using var second = File.OpenHandle(two);
        using var other = File.OpenHandle(elsewhere);

        Assert.Equal(UnixFiles.DeviceOf(first, one), UnixFiles.DeviceOf(second, two));
        Assert.NotEqual(UnixFiles.DeviceOf(first, one), UnixFiles.DeviceOf(other, elsewhere));
    }

    /// <summary>
    /// A removal never goes into a directory a volume is mounted on, whichever system says one is: deleting a tree with one
    /// in it, or emptying the directory it is in, is refused there, naming it, and nothing on that volume is removed - nor
    /// the tree, which still holds it. Emptied, a dataset bind-mounted in a worktree would go with the worktree. No test may
    /// mount a volume, nor go near the contents of one a system mounts, so the system's answer is stood in for, for one
    /// ordinary directory of a scratch tree, which is all a removal that went into it could reach.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADirectoryAVolumeIsMountedOn_IsNeverGoneInto_ByADeletionOrAnEmptying(bool emptying)
    {
        using var temp = new TempDirectory();
        var precious = temp.WriteFile(Path.Combine("tree", "mounted", "deep", "precious.txt"), "the volume's");
        var mounted = temp.Combine("tree", "mounted");
        using var held = HeldDirectory.Hold(new MountedOn(HeldDirectory.SystemNative, mounted), temp.Path, emptying ? temp.Combine("tree") : temp.Path, make: false);

        var refused = Assert.Throws<JunctionRemovalException>(() =>
        {
            if (emptying)
            {
                held.Empty([], TestContext.Current.CancellationToken);
            }
            else
            {
                held.DeleteDirectory("tree", TestContext.Current.CancellationToken);
            }
        });

        Assert.Equal((mounted, HeldDirectory.MountedThere, 0), (refused.Path, refused.Reason, refused.Removed.Count));
        Assert.Equal([precious], Directory.EnumerateFileSystemEntries(temp.Combine("tree"), "*", SearchOption.AllDirectories).Where(File.Exists));
        Assert.Equal("the volume's", File.ReadAllText(precious));
    }

    /// <summary>
    /// Two removals of one tree at once - as two agents forgetting one earlier run - each end with it removed: an entry the
    /// other removed first is taken as removed, a file or a directory, and so is the directory the other finished removing.
    /// Every entry here is removed by another just before this removal reaches it (<see cref="RemovedFirst"/>), deleting the
    /// tree or emptying the directory it is in, and every removal it asked was made.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATreeAnotherRemovesAtOnce_IsRemoved_AnEntryGoneFirstTakenAsRemoved(bool emptying)
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "a.txt"), "a");
        temp.WriteFile(Path.Combine("tree", "sub", "deeper", "b.txt"), "b");
        var native = new RemovedFirst(HeldDirectory.SystemNative);
        using var held = HeldDirectory.Hold(native, temp.Path, emptying ? temp.Combine("tree") : temp.Path, make: false);

        if (emptying)
        {
            held.Empty([], TestContext.Current.CancellationToken);
        }
        else
        {
            held.DeleteDirectory("tree", TestContext.Current.CancellationToken);
        }

        string[] left = emptying ? [temp.Combine("tree")] : [];
        Assert.Equal(emptying ? 4 : 5, native.Removed);
        Assert.Equal(left, Directory.EnumerateFileSystemEntries(temp.Path, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// A removal whose walk comes back to a directory another removal of the same tree took away meanwhile, with all it
    /// held, walks what is left of the tree again and ends with the tree removed: the other is ahead in one branch alone,
    /// and the branch it had not reached is removed by this one. The directory gone is taken as gone whether the system
    /// says a file not found or a part of the path not found (<see cref="AboveRemovedFirst"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATreeWhoseWalkComesBackToADirectoryAnotherRemoved_IsWalkedAgain_AndRemovedWhole(bool asAPath)
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "a", "b", "c.txt"), "c");
        temp.WriteFile(Path.Combine("tree", "z", "y", "d.txt"), "d");
        var native = new AboveRemovedFirst(HeldDirectory.SystemNative, asAPath);
        using var held = HeldDirectory.Hold(native, temp.Path, temp.Path, make: false);

        held.DeleteDirectory("tree", TestContext.Current.CancellationToken);

        Assert.Equal(1, native.Gone);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// A walk of a tree never descends through a directory link: one leads out of the tree, to files
    /// it does not contain, and one leads back into it, round and round. Both are here - a link out,
    /// and a link to the tree's own root - and the walk lists the tree's own file and ends. The links
    /// it passed over are exactly the ones a caller who has to say so is told about.
    /// </summary>
    [Fact]
    public void EnumerateFiles_Recursive_NeverDescendsThroughADirectoryLink_AndTheLinksAreNamed()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("outside", "elsewhere.txt"), "x");
        var own = temp.WriteFile(Path.Combine("tree", "sub", "own.txt"), "x");
        var tree = temp.Combine("tree");

        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(Path.Combine(tree, "out"), temp.Combine("outside"));
            Directory.CreateSymbolicLink(Path.Combine(tree, "sub", "loop"), tree);
        });

        var files = Create().EnumerateFiles(tree, recursive: true).ToList();
        var links = Create().EnumerateDirectoryLinks(tree).Order(StringComparer.Ordinal).ToList();

        Assert.Equal([own], files);
        Assert.Equal([Path.Combine(tree, "out"), Path.Combine(tree, "sub", "loop")], links);
    }

    /// <summary>
    /// The walk that dates what it finds reads each file's time as the file system keeps it, walks
    /// where the plain walk walks and nowhere else, and dates a link as itself: a link into the tree
    /// from outside it, made now to a file dated a day ahead, is dated now.
    /// </summary>
    [Fact]
    public void EnumerateWrittenFiles_DatesEachFile_WalkingNoDirectoryLink_AndALinkAsItself()
    {
        using var temp = new TempDirectory();
        var target = temp.WriteFile(Path.Combine("outside", "ahead.txt"), "x");
        var own = temp.WriteFile(Path.Combine("tree", "sub", "own.txt"), "x");
        var tree = temp.Combine("tree");
        var ownTime = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);

        File.SetLastWriteTimeUtc(own, ownTime);
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddDays(1));

        TestLinks.OrSkip(() =>
        {
            Directory.CreateSymbolicLink(Path.Combine(tree, "out"), temp.Combine("outside"));
            File.CreateSymbolicLink(Path.Combine(tree, "linked.txt"), target);
        });

        var written = Create().EnumerateWrittenFiles(tree).OrderBy(file => file.Path, StringComparer.Ordinal).ToList();

        Assert.Equal([Path.Combine(tree, "linked.txt"), own], written.Select(file => file.Path));
        Assert.True(written[0].LastWriteTimeUtc < DateTime.UtcNow.AddHours(1), $"the link was dated {written[0].LastWriteTimeUtc:O}, as what it points at");
        Assert.Equal(ownTime, written[1].LastWriteTimeUtc);

        // One level of the same walk: the link to a file as itself, and no link to a directory among the directories.
        var level = Create().ListWritten(tree);
        Assert.Equal([written[0]], level.Files);
        Assert.Equal([Path.Combine(tree, "sub")], level.Directories);
    }

    /// <summary>
    /// A file the walk listed but could not stat is asked again directly, for when it was written and what
    /// it holds, and one gone since the walk listed it - its directory gone too, or not - is left out rather
    /// than failing the walk: on Linux and macOS a file removed between the listing and the stat is exactly
    /// that, and one deleted at the wrong moment left a build nothing to date its changes against.
    /// </summary>
    [Fact]
    public void Dated_AsksAgainAFileTheWalkCouldNotStat_AndLeavesOutOneGoneSince()
    {
        using var temp = new TempDirectory();
        var kept = temp.WriteFile("kept.txt", "x");
        var keptTime = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        var unstatted = DateTime.FromFileTimeUtc(0);

        File.SetLastWriteTimeUtc(kept, keptTime);

        var dated = Create().Dated(
        [
            new WrittenFile(temp.Combine("gone.txt"), unstatted),
            new WrittenFile(kept, unstatted),
            new WrittenFile(temp.Combine("gone", "scratch.o"), unstatted),
        ]).ToList();

        Assert.Equal([new WrittenFile(kept, keptTime) { Length = 1 }], dated);
    }

    /// <summary>
    /// Asked when a path holding no file was last written, it raises rather than answering: the runtime
    /// answers 1601 for nothing there, which reads as a real time, and its own time for a directory, which
    /// is no file's. A file's is its own. A directory's, which is what was last put in it, is asked apart, and raises for
    /// nothing there and for a file.
    /// </summary>
    [Fact]
    public void LastWriteTimeUtc_RaisesForAPathHoldingNoFile_NothingThereOrADirectory()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteFile("file.txt", "x");
        var written = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);

        File.SetLastWriteTimeUtc(file, written);
        Directory.CreateDirectory(temp.Combine("folder"));

        Assert.Equal(written, Create().LastWriteTimeUtc(file));
        Assert.Throws<FileNotFoundException>(() => Create().LastWriteTimeUtc(temp.Combine("absent.txt")));
        Assert.Throws<FileNotFoundException>(() => Create().LastWriteTimeUtc(temp.Combine("folder")));

        Directory.SetLastWriteTimeUtc(temp.Combine("folder"), written);

        Assert.Equal(written, Create().DirectoryLastWriteTimeUtc(temp.Combine("folder")));
        Assert.Throws<DirectoryNotFoundException>(() => Create().DirectoryLastWriteTimeUtc(temp.Combine("absent")));
        Assert.Throws<DirectoryNotFoundException>(() => Create().DirectoryLastWriteTimeUtc(file));

        temp.WriteFile(Path.Combine("folder", "new.txt"));
        Assert.True(Create().DirectoryLastWriteTimeUtc(temp.Combine("folder")) > written);
    }

    /// <summary>
    /// A file dated is read back with the date it was given, ahead of now as a mutation sweep dates a site it wrote, and
    /// its bytes stay as they were; a path holding no file - nothing there, or a directory - is raised as not found,
    /// as asking its date is, rather than dating a directory or answering that access was denied.
    /// </summary>
    [Fact]
    public void SetLastWriteTimeUtc_DatesAFile_AndRaisesForAPathHoldingNone()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteFile("site.cpp", "int x;");
        var ahead = new DateTime(2099, 1, 2, 3, 4, 6, DateTimeKind.Utc);

        Directory.CreateDirectory(temp.Combine("folder"));
        Create().SetLastWriteTimeUtc(file, ahead);

        Assert.Equal(ahead, Create().LastWriteTimeUtc(file));
        Assert.Equal("int x;", File.ReadAllText(file));
        Assert.Throws<FileNotFoundException>(() => Create().SetLastWriteTimeUtc(temp.Combine("absent.txt"), ahead));
        Assert.Throws<FileNotFoundException>(() => Create().SetLastWriteTimeUtc(temp.Combine("folder"), ahead));
        Assert.False(File.Exists(temp.Combine("absent.txt")), "dating a path holding nothing made a file there");
    }

    /// <summary>
    /// A file that is there, and whose time cannot be read - in a directory that can be listed but not
    /// searched, or read not at all - raises rather than being left out as gone: nothing says it is. A name
    /// starting with '.', hidden on Linux and macOS as a build directory's .ninja_log is, is no different.
    /// </summary>
    [Theory]
    [InlineData("listed.txt", UnixFileMode.UserRead)]
    [InlineData(".ninja_log", UnixFileMode.UserRead)]
    [InlineData("listed.txt", UnixFileMode.UserWrite)]
    [UnsupportedOSPlatform("windows")]
    public void Dated_RaisesForAFileThatIsThere_WhoseTimeCannotBeRead(string name, UnixFileMode mode)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no directory that can be listed and not searched.");

        using var temp = new TempDirectory();
        var file = temp.WriteFile(Path.Combine("unsearchable", name), "x");
        var directory = temp.Combine("unsearchable");

        File.SetUnixFileMode(directory, mode);

        try
        {
            Assert.SkipWhen(File.Exists(file), "This user reads past a directory's permissions.");

            var raised = Record.Exception(() => Create().Dated([new WrittenFile(file, DateTime.FromFileTimeUtc(0))]).ToList());

            Assert.True(raised is IOException or UnauthorizedAccessException, $"raised {raised?.GetType().Name ?? "nothing"}");
        }
        finally
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>A tree with no link in it has none to name.</summary>
    [Fact]
    public void EnumerateDirectoryLinks_NamesNothing_WhereThereIsNoLink()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("tree", "sub", "own.txt"), "x");

        Assert.Empty(Create().EnumerateDirectoryLinks(temp.Combine("tree")));
    }

    [Fact]
    public void DeleteDirectory_RemovesALink_WithoutTouchingWhatItPointsAt()
    {
        using var temp = new TempDirectory();
        var outside = temp.WriteFile(Path.Combine("outside", "keep.txt"), "keep");
        File.SetAttributes(outside, File.GetAttributes(outside) | FileAttributes.ReadOnly);

        // A read-only file inside the tree forces the path that clears attributes, which is
        // where following the link would reach the target.
        var tree = temp.Combine("tree");
        var locked = temp.WriteFile(Path.Combine("tree", "locked.txt"), "x");
        File.SetAttributes(locked, File.GetAttributes(locked) | FileAttributes.ReadOnly);

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(Path.Combine(tree, "link"), temp.Combine("outside")));

        Create().DeleteDirectory(tree);

        Assert.False(Directory.Exists(tree));
        Assert.True(File.Exists(outside), "Deleting the tree deleted a file outside it.");
        Assert.True(
            File.GetAttributes(outside).HasFlag(FileAttributes.ReadOnly),
            "Deleting the tree changed a file outside it.");
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void ProtectSecretFile_LeavesOnlyOwnerReadAndWrite_OnLinuxAndMacOs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows protects files with access lists; see the Windows test.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile(".secret", "key");
        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        Create().ProtectSecretFile(path);

        // ssh refuses a private key that anyone but its owner can read.
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void ProtectSecretFile_GrantsOnlyTheCurrentUser_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux and macOS protect files with mode bits; see that test.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile(".secret", "key");

        Create().ProtectSecretFile(path);

        var security = new FileInfo(path).GetAccessControl();
        var rules = security
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToList();

        using var identity = WindowsIdentity.GetCurrent();

        // Inheritance would keep whatever the directory grants, which is what this removes.
        Assert.True(security.AreAccessRulesProtected, "The file still inherits its directory's permissions.");
        var rule = Assert.Single(rules);
        Assert.Equal(identity.User, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights & FileSystemRights.FullControl);
    }

    [Fact]
    public void ProtectSecretFile_Throws_ForAMissingFile()
    {
        using var temp = new TempDirectory();

        Assert.Throws<FileNotFoundException>(() => Create().ProtectSecretFile(temp.Combine("absent")));
    }

    [Fact]
    public void FilePermissions_MatchTheRunningPlatform()
    {
        // The expectation comes from RuntimeInformation, not from the code under test.
        var expected = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? nameof(WindowsFilePermissions)
            : nameof(PosixFilePermissions);

        Assert.Equal(expected, FilePermissionsFactory.Create().GetType().Name);
    }

    [Fact]
    public void IsExecutable_IsFalse_ForAMissingFile()
    {
        using var temp = new TempDirectory();

        Assert.False(FilePermissionsFactory.Create().IsExecutable(temp.Combine("absent")));
    }

    /// <summary>
    /// A file opened for appending has one writer on every system: a second open for appending is refused while the
    /// first stands - before it reads or cuts a byte, so a line the first is still writing is not taken for a torn one -
    /// a reader reads beside the writer all the while, and once the first has closed the next writer opens. Linux and
    /// macOS lock a file only by advice, and grant a second writer what the first was granted unless the writer claims
    /// something no other open may share.
    /// </summary>
    [Fact]
    public void OpenForAppend_RefusesASecondWriterWhileTheFirstStands_AndAReaderStillReads()
    {
        using var temp = new TempDirectory();
        var disk = Create();
        var path = temp.Combine("stream.jsonl");

        using (var first = disk.OpenForAppend(path))
        {
            first.AppendFlushed("{\"a\":1}\n"u8);

            // A line the first is still writing: a second writer's recovery would take it for a torn one and cut it.
            first.AppendFlushed("{\"b\""u8);

            // Raised as a hold, and as nothing else does: a caller leaves a held file to its writer, and only a held one.
            var refused = Assert.Throws<AppendFileHeldException>(() => disk.OpenForAppend(path));

            Assert.Equal($"'{path}' is not opened for writing: another writer holds its claim '{path}.lock'. Nothing was read or written.", refused.Message);

            using (var reading = new StreamReader(disk.OpenRead(path)))
            {
                Assert.Equal("{\"a\":1}\n{\"b\"", reading.ReadToEnd());
            }

            first.AppendFlushed(":2}\n"u8);
        }

        Assert.Equal("{\"a\":1}\n{\"b\":2}\n", File.ReadAllText(path));

        using var next = disk.OpenForAppend(path);

        Assert.Equal(16, next.Length);
    }

    /// <summary>
    /// A claim that cannot be taken for any reason but another writer's - here one that is a link leading to itself, which
    /// no system opens, as a read-only file system or a failing disk refuses one - is a plain failure saying why, never a
    /// hold: a caller that leaves a held file to its writer would wait forever on what no writer holds.
    /// </summary>
    [Fact]
    public void OpenForAppend_SaysAClaimThatCouldNotBeTaken_AsNoHold()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("stream.jsonl");
        var claim = path + PhysicalAppendFile.ClaimSuffix;

        TestLinks.OrSkip(() => File.CreateSymbolicLink(claim, claim));

        var refused = Assert.Throws<IOException>(() => Create().OpenForAppend(path));

        Assert.Equal($"'{path}' is not opened for writing: its claim '{claim}' could not be taken ({refused.InnerException!.Message}). Nothing was read or written.", refused.Message);
        Assert.False(File.Exists(path));
    }

    /// <summary>
    /// A file that must be there and goes between the look at it and its opening is raised as not there, and the claim this
    /// opening made for it goes with it, so nothing is left made; a claim that stood before is its writers', and stays. Red
    /// where the opening leaves the claim it made beside no file (PhysicalAppendFile.Open).
    /// </summary>
    /// <param name="claimed">Whether the file's claim stood before, left by an earlier writer.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileThatMustBeThere_GoneBetweenTheLookAndItsOpening_LeavesNoClaimMadeForIt(bool claimed)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("stream.jsonl", "{}\n");
        var claim = path + PhysicalAppendFile.ClaimSuffix;

        if (claimed)
        {
            File.WriteAllText(claim, string.Empty);
        }

        Assert.Throws<FileNotFoundException>(() => PhysicalAppendFile.Open(
            path,
            (opened, options) =>
            {
                if (opened == path)
                {
                    Assert.True(File.Exists(claim), "the claim is taken before the file is opened");
                    File.Delete(path);
                }

                return new FileStream(opened, options);
            },
            existing: true));

        Assert.Equal(claimed ? [claim] : [], Directory.EnumerateFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// An append is the system's at once: the file is opened with no buffer of its own, so what was written is in the file
    /// before any flush - and a write the disk refuses is refused by that write, never held to be written, and refused
    /// again, when the file is closed.
    /// </summary>
    [Fact]
    public void OpenForAppend_HoldsNothingInABufferOfItsOwn()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("stream.jsonl");

        using var file = PhysicalAppendFile.Open(path, (opened, options) => new Flushing(opened, options, fails: () => false, flushes: false));

        file.AppendFlushed("{\"a\":1}\n"u8);

        using var reading = new StreamReader(Create().OpenRead(path));

        Assert.Equal("{\"a\":1}\n", reading.ReadToEnd());
    }

    /// <summary>
    /// An append the disk would not put on the disk is taken back, so a line the record counted lost does not land later,
    /// and closing the file raises nothing more: the failure is the append's, raised once.
    /// </summary>
    [Fact]
    public void OpenForAppend_TakesBackAnAppendTheDiskWouldNotKeep_AndClosesQuietly()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("stream.jsonl");
        var full = false;

        var file = PhysicalAppendFile.Open(path, (opened, options) => new Flushing(opened, options, fails: () => full, flushes: true));

        file.AppendFlushed("{\"a\":1}\n"u8);
        full = true;

        var failed = Assert.Throws<IOException>(() => file.AppendFlushed("{\"b\":2}\n"u8));

        full = false;
        file.Dispose();

        Assert.Equal(Flushing.Full, failed.Message);
        Assert.Equal("{\"a\":1}\n", File.ReadAllText(path));
    }

    /// <summary>
    /// What was written of an append is taken back whatever the system ended it by - its abort of the call, which the runtime
    /// raises as a cancellation nobody gave, and a denial, as its failure: the append's end is raised as it came, and where
    /// the taking back is ended too, the append's end is still the one raised.
    /// </summary>
    [Theory]
    [InlineData("failed", true)]
    [InlineData("denied", true)]
    [InlineData("aborted", true)]
    [InlineData("failed", false)]
    [InlineData("denied", false)]
    [InlineData("aborted", false)]
    public void OpenForAppend_TakesBackAnAppendTheSystemEnds_HoweverItEndsIt(string how, bool flushed)
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("stream.jsonl");
        Exception? ends = null;
        Exception? keeps = null;

        using (var file = PhysicalAppendFile.Open(path, (opened, options) => new Ended(opened, options, () => ends, () => keeps)))
        {
            void Append(string line)
            {
                if (flushed)
                {
                    file.AppendFlushed(Encoding.UTF8.GetBytes(line));
                }
                else
                {
                    file.Append(Encoding.UTF8.GetBytes(line));
                }
            }

            Append("{\"a\":1}\n");
            ends = RaisingStream.Raised(how);

            Assert.Same(ends, Record.Exception(() => Append("{\"b\":2}\n")));

            ends = null;
            Append("{\"c\":3}\n");
            ends = RaisingStream.Raised(how);
            keeps = RaisingStream.Raised(how);

            Assert.Same(ends, Record.Exception(() => Append("{\"d\":4}\n")));
        }

        Assert.Equal("{\"a\":1}\n{\"c\":3}\n{\"d\":4}\n", File.ReadAllText(path));
    }

    /// <summary>
    /// A claim whose open the system ends is no hold, however it ends it - its failure, a denial, its abort: said as the
    /// claim that could not be taken, naming it and what the system said, the file itself never opened.
    /// </summary>
    [Theory]
    [InlineData("failed", "The device is not ready.")]
    [InlineData("denied", "Access to the path is denied.")]
    [InlineData("aborted", "the system ended the call.")]
    public void OpenForAppend_SaysAClaimTheSystemEndsTheOpenOf_AsNoHold_HoweverItEndsIt(string how, string said)
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("stream.jsonl");
        var opened = new List<string>();

        var refused = Assert.Throws<IOException>(() => PhysicalAppendFile.Open(path, (asked, _) =>
        {
            opened.Add(asked);
            throw RaisingStream.Raised(how);
        }));

        Assert.Equal($"'{path}' is not opened for writing: its claim '{path}.lock' could not be taken ({said}). Nothing was read or written.", refused.Message);
        Assert.Equal([path + ".lock"], opened);
    }

    /// <summary>
    /// What is held under <paramref name="tree"/> once what held it has ended, looked at until nothing is: what a
    /// process lets go of as it ends is waited for rather than guessed at.
    /// </summary>
    private static IReadOnlyList<HeldEntry> HeldOnceLetGo(string tree)
    {
        IReadOnlyList<HeldEntry> held = [];

        TestWaits.Until(() => (held = Create().FindHeld(tree, TestContext.Current.CancellationToken)).Count == 0, () => string.Join(", ", held));

        return held;
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it says a volume is mounted on <paramref name="mounted"/>, an
    /// ordinary directory: what a removal would destroy, going into it, is a test's own scratch files.
    /// </summary>
    private sealed class MountedOn(IHeldNative system, string mounted) : PassThroughNative(system)
    {
        public override bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path)
            => string.Equals(path, mounted, StringComparison.Ordinal) || base.IsMountedOn(parent, child, path);
    }

    /// <summary>
    /// This system's way of acting on held directories, but that another removes each entry first: every removal asked of
    /// it is made, then asked again as the one that came second, which finds nothing there.
    /// </summary>
    private sealed class RemovedFirst(IHeldNative system) : PassThroughNative(system)
    {
        /// <summary>The entries removed by the other, one for each removal asked.</summary>
        public int Removed { get; private set; }

        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            base.Remove(parent, name, directory, path);
            Removed++;
            base.Remove(parent, name, directory, path);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that another removal of the same tree is ahead in the branch
    /// walked first: as the walk comes back to that branch's directory below the tree, the other has just removed it with
    /// all it held, and the system finds it gone - a file not found, or a part of the path where <c>asAPath</c> - while the
    /// other branch stands, not yet reached by that other.
    /// </summary>
    private sealed class AboveRemovedFirst(IHeldNative system, bool asAPath) : PassThroughNative(system)
    {
        /// <summary>The directories found gone: one at most.</summary>
        public int Gone { get; private set; }

        public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path)
        {
            if (Gone > 0 || Path.GetFileName(path) is not ("a" or "z"))
            {
                return base.OpenAbove(child, identity, path);
            }

            Gone++;

            using (var above = base.OpenAbove(child, identity, path))
            {
                foreach (var entry in base.Entries(above, path))
                {
                    base.Remove(above, entry.Name, directory: true, Path.Combine(path, entry.Name));
                }
            }

            Directory.Delete(path);

            throw asAPath ? new DirectoryNotFoundException($"Could not find a part of the path '{path}'.") : new FileNotFoundException($"Could not find '{path}'.", path);
        }
    }

    /// <summary>
    /// A file whose contents another part of the system gives - a deduplicated volume's, a cloud's - is no link, and is opened
    /// by its name in a held directory for its contents, as by its path: here none gives them, and both opens are refused by
    /// that. Red where it is opened as the reparse point it is, which gives bytes that are not its contents.
    /// </summary>
    [Fact]
    public void AFileWhoseContentsAnotherGives_IsOpenedForThem_NeverAsItsReparsePoint()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows keeps such files.");

        using var temp = new TempDirectory();
        var file = temp.WriteFile("given.txt", "");

        if (OperatingSystem.IsWindows())
        {
            TestLinks.GivenByAnother(file);
        }

        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        using var held = files.Hold(temp.Path, temp.Path, make: false);

        Assert.Equal(PathKind.File, files.KindOf(file));
        Assert.Equal(Assert.ThrowsAny<IOException>(() => files.OpenRead(file)).HResult, Assert.ThrowsAny<IOException>(() => held.OpenRead("given.txt")).HResult);
    }

    /// <summary>
    /// A cloud's file is a reparse point that is no link, and its contents come back whole by its name in a held directory, as
    /// by its path: real ones, of a folder registered with Windows as a cloud's for this row alone. Red where the file opened
    /// again is not the one opened first, or its contents are not asked for by an id its volume knows.
    /// </summary>
    [Fact]
    public void AFileOfACloudsFolder_IsReadWhole_ByItsNameInAHeldDirectory()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows keeps such files.");

        using var temp = new TempDirectory();
        var words = string.Concat(Enumerable.Range(0, 20_000).Select(at => $"line {at}\n"));
        var file = temp.WriteFile("given.txt", words);

        if (OperatingSystem.IsWindows())
        {
            using var cloud = TestLinks.CloudFolder(temp.Path, file, out var refused);

            Assert.SkipWhen(cloud is null, $"Windows makes no cloud's file here: {refused}");
            Assert.True((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0, "the file is no reparse point, so its contents are asked for by no open of their own");

            var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
            using var held = files.Hold(temp.Path, temp.Path, make: false);
            using var read = new StreamReader(held.OpenRead("given.txt"));

            Assert.Equal(PathKind.File, files.KindOf(file));
            Assert.Equal(words, read.ReadToEnd());
        }
    }

    /// <summary>
    /// A file Windows keeps compressed for a program (<c>compact /exe</c>) has its contents given by a filter that shows no
    /// reparse point to any open: read by its name in a held directory, they are the file's own, as by its path.
    /// </summary>
    [Fact]
    public async Task AFileAFilterOfWindowsGives_IsReadWhole_ByItsNameInAHeldDirectory()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows keeps such files.");

        using var temp = new TempDirectory();
        var words = string.Concat(Enumerable.Range(0, 20_000).Select(at => $"line {at}\n"));
        var file = temp.WriteFile("given.txt", words);
        var made = await new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()).RunAsync(
            new ProcessRequest { FileName = Path.Combine(Environment.SystemDirectory, "compact.exe"), Arguments = ["/c", "/exe:xpress4k", file] },
            TestContext.Current.CancellationToken);

        if (OperatingSystem.IsWindows())
        {
            Assert.SkipUnless(TestLinks.RoomOf(file) < words.Length, $"this volume keeps no file so: compact ended with {made.ExitCode}: {made.StandardOutput}{made.StandardError}");
        }

        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        using var held = files.Hold(temp.Path, temp.Path, make: false);
        using var read = new StreamReader(held.OpenRead("given.txt"));

        Assert.Equal(PathKind.File, files.KindOf(file));
        Assert.Equal(words, await read.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// This system's own way of acting on held directories, every call made of it counted by the name of what was asked
    /// (<see cref="System.Reflection.DispatchProxy"/>, which makes the type that stands in for <see cref="IHeldNative"/>).
    /// </summary>
    internal class CountedNative : System.Reflection.DispatchProxy
    {
        public Dictionary<string, int> Calls { get; } = new(StringComparer.Ordinal);

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            Calls[targetMethod.Name] = Calls.GetValueOrDefault(targetMethod.Name) + 1;

            return targetMethod.Invoke(HeldDirectory.SystemNative, System.Reflection.BindingFlags.DoNotWrapExceptions, binder: null, args, culture: null);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, counting the directory handles it gives that are open at once: the
    /// most seen, each time it gives one.
    /// </summary>
    private sealed class CountingHandles(IHeldNative system) : PassThroughNative(system)
    {
        private readonly List<SafeFileHandle> _given = [];

        /// <summary>The most directory handles open at once, as each was given.</summary>
        public int Most { get; set; }

        public override SafeFileHandle OpenAnchor(string path) => Counted(base.OpenAnchor(path));

        public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => Counted(base.OpenDirectory(parent, name, path));

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path) => Counted(base.OpenToPass(parent, name, path));

        public override SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path) => Counted(base.MakeDirectory(parent, name, path));

        public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path) => Counted(base.OpenAbove(child, identity, path));

        /// <summary><paramref name="opened"/>, its handle counted where it holds one.</summary>
        private HeldOpen Counted(HeldOpen opened)
        {
            if (opened.Handle is { } handle)
            {
                Counted(handle);
            }

            return opened;
        }

        /// <summary><paramref name="handle"/>, counted among those open, with the most open at once taken again.</summary>
        private SafeFileHandle Counted(SafeFileHandle handle)
        {
            _given.RemoveAll(given => given.IsClosed);
            _given.Add(handle);
            Most = Math.Max(Most, _given.Count);

            return handle;
        }
    }

    /// <summary>The file system, giving each file it opens to be read as a stream that cannot be placed, as a pipe's.</summary>
    private sealed class Onward(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => new Held(base.OpenRead(path), placed: false);
    }

    /// <summary>
    /// The file system, giving each file it opens to be read as a stream that says a length 4 bytes longer than it holds:
    /// a log shortened by that much between the look at its length and the read of its bytes.
    /// </summary>
    private sealed class Overstated(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => new Held(base.OpenRead(path), placed: true);
    }

    /// <summary>
    /// A stream read as the one it holds is: placed where <paramref name="placed"/> says, its length then said 4 bytes
    /// longer than it holds; forward only otherwise.
    /// </summary>
    private sealed class Held(Stream inner, bool placed) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => placed;

        public override bool CanWrite => false;

        public override long Length => placed ? inner.Length + 4 : throw new NotSupportedException();

        public override long Position
        {
            get => placed ? inner.Position : throw new NotSupportedException();
            set => inner.Position = placed ? value : throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => placed ? inner.Seek(offset, origin) : throw new NotSupportedException();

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

    /// <summary>
    /// A file whose flush to the disk fails while <paramref name="fails"/> says so, as a full disk's does, and does nothing
    /// where <paramref name="flushes"/> says not, so that only what the write itself put in the file is there.
    /// </summary>
    private sealed class Flushing(string path, FileStreamOptions options, Func<bool> fails, bool flushes) : FileStream(path, options)
    {
        /// <summary>What a full disk says to a flush.</summary>
        public const string Full = "There is not enough space on the disk.";

        public override void Flush(bool flushToDisk)
        {
            if (fails())
            {
                throw new IOException(Full);
            }

            if (flushes)
            {
                base.Flush(flushToDisk);
            }
        }
    }

    /// <summary>
    /// A file whose write, once it is in the file, ends as <paramref name="ends"/> says, and whose cutting back ends as
    /// <paramref name="keeps"/> says; each as any file's where it says nothing.
    /// </summary>
    private sealed class Ended(string path, FileStreamOptions options, Func<Exception?> ends, Func<Exception?> keeps) : FileStream(path, options)
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            base.Write(buffer);

            if (ends() is { } ended)
            {
                throw ended;
            }
        }

        public override void SetLength(long value)
        {
            if (keeps() is { } kept)
            {
                throw kept;
            }

            base.SetLength(value);
        }
    }

    /// <summary>
    /// A program left waiting in a directory of the test's choosing, ended when it is disposed, however the test
    /// ends: one left running would hold the test's directory after it.
    /// </summary>
    private sealed class Waiting : IDisposable
    {
        private readonly Process _process;

        private Waiting(Process process) => _process = process;

        /// <summary>
        /// Starts ping waiting a minute in <paramref name="directory"/>, and returns once it has written its first
        /// line, by which it has opened that directory as its own.
        /// </summary>
        /// <remarks>
        /// Nothing may be looked at before: a program opening its directory while it is looked at holds nothing there
        /// (<see cref="FindHeld_FindsNothingOfAProgramStartedInADirectoryWhileItWasLookedAt"/>), so looking again and
        /// again until it held its directory sometimes waited for what would never come.
        /// </remarks>
        public static Waiting In(string directory)
        {
            var waiting = Start(Ping, directory);

            if (waiting._process.StandardOutput.ReadLine() is null)
            {
                waiting.Dispose();
                throw new InvalidOperationException($"'{Ping}' ended before it wrote anything.");
            }

            return waiting;
        }

        /// <summary>
        /// Starts <paramref name="program"/>, a copy of ping, waiting a minute in <paramref name="directory"/>: the
        /// file it runs from is held from the moment it is started. A copy writes nothing to wait for - the words it
        /// prints are kept beside the original.
        /// </summary>
        public static Waiting Running(string program, string directory) => Start(program, directory);

        private static Waiting Start(string program, string directory)
            => new(Process.Start(new ProcessStartInfo(program)
            {
                ArgumentList = { "-n", "60", "127.0.0.1" },
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            })!);

        public void Dispose()
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }

            _process.WaitForExit();
            _process.Dispose();
        }
    }

    /// <summary>
    /// A file opened to read whose copy fails part way - the disk it is read from failing - once it has written a part and
    /// made the part read-only, which Windows refuses to remove: the copy named.
    /// </summary>
    private sealed class FailingAsCopied(string path) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        /// <summary>The copy the part was written to, once it is begun.</summary>
        public string? Copy { get; private set; }

        public override void CopyTo(Stream destination, int bufferSize)
        {
            var copy = (FileStream)destination;

            Copy = copy.Name;
            copy.Write("part"u8);
            copy.Flush();
            File.SetAttributes(copy.SafeFileHandle, FileAttributes.ReadOnly);

            throw new IOException("The disk could not be read.");
        }
    }

    /// <summary>
    /// A file opened to read whose copy ends by a failure of its read (<see cref="Ended"/>) once bytes wait in the copy's
    /// buffer at a place past the largest file a volume holds, so the copy's close, flushing them, fails too.
    /// </summary>
    private sealed class EndedWithBytesBuffered(string path) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        /// <summary>The copy the bytes were written to, once it is begun.</summary>
        public string? Copy { get; private set; }

        /// <summary>What ended the copy.</summary>
        public IOException Ended { get; } = new("The disk could not be read.");

        public override void CopyTo(Stream destination, int bufferSize)
        {
            var copy = (FileStream)destination;

            Copy = copy.Name;
            copy.Position = long.MaxValue / 2;
            copy.Write("still in the buffer"u8);

            throw Ended;
        }
    }

    /// <summary>This system's file permissions, but that the copy of a file's mode onto another meets <paramref name="fault"/>, as a defect would.</summary>
    private sealed class ModeCopyFaulting(IFilePermissions real, Exception fault) : IFilePermissions
    {
        public bool KeepsExecutable => real.KeepsExecutable;

        public bool IsRecordedExecutable(string path) => real.IsRecordedExecutable(path);

        public void ProtectSecret(string path) => real.ProtectSecret(path);

        public bool IsExecutable(string path) => real.IsExecutable(path);

        public void SetExecutable(string path, bool executable) => real.SetExecutable(path, executable);

        public void SetReadOnly(string path) => real.SetReadOnly(path);

        public void CopyMode(string from, string to) => throw fault;

        public bool IsPrivate(string path) => real.IsPrivate(path);

        public bool IsWritableByOthers(string path) => real.IsWritableByOthers(path);
    }
}
