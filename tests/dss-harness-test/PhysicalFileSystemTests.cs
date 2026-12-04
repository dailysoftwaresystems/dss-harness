using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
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

    /// <summary>DELETE, which a look opens an entry with, as a deletion does.</summary>
    private const uint DeleteAccess = 0x00010000;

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
        files.WriteAtomic(temp.Combine("target", "c.txt"), stream => begun = files.FinalPathOf(stream));

        Assert.Equal(Path.Combine(real, "target"), Path.GetDirectoryName(begun));
        Assert.StartsWith("c.txt.tmp-", Path.GetFileName(begun), StringComparison.Ordinal);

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
    public void MoveDirectory_MovesItWhole()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("from", "sub", "file.txt"), "x");

        Create().MoveDirectory(temp.Combine("from"), temp.Combine("to"));

        Assert.False(Directory.Exists(temp.Combine("from")));
        Assert.True(File.Exists(temp.Combine(Path.Combine("to", "sub", "file.txt"))));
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
    /// to another volume are handed back to Windows' own rename, nothing renamed meanwhile; and a rename Windows refuses is raised as the runtime's own file
    /// calls raise it, naming where the file was to go.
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
            Assert.False(Win32Files.TryReplace(source, destination, (_, _) => unsupported), $"error {unsupported} was not handed back to Windows' own rename");
        }

        Assert.Equal(("new", "old"), (File.ReadAllText(source), File.ReadAllText(destination)));

        var refused = Assert.Throws<UnauthorizedAccessException>(() => Win32Files.TryReplace(source, destination, (_, _) => 5));

        Assert.Equal($"{new Win32Exception(5).Message} : '{destination}'", refused.Message);
        Assert.Equal(32, Assert.Throws<IOException>(() => Win32Files.TryReplace(source, destination, (_, _) => 32)).HResult);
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
            Assert.Equal(SharingViolation, Assert.Throws<IOException>(() => Win32Files.TryReplace(source, destination)).HResult);
        }

        Assert.True(Win32Files.TryReplace(source, destination));
        Assert.Equal("new", File.ReadAllText(destination));
    }

    /// <summary>
    /// On Windows, a rename refused by a holder - a sharing violation, which Windows reports while another program holds
    /// the file there or the one just written - is tried again for as long as the holder holds, past any count of tries:
    /// forty refusals and then a rename that lands. Each wait is told as it begins, naming the file held and the system's
    /// words, how long the rename has waited, and when it tries again - the waits doubling from ten milliseconds to five
    /// minutes.
    /// </summary>
    [Fact]
    public async Task AHeldRename_IsRetriedWhileHeld_Naming()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename for another program's hold.");

        using var temp = new TempDirectory();
        var destination = temp.Combine("record.json");
        File.WriteAllText(destination, "old");
        const string Held = "The process cannot access the file because it is being used by another process.";
        var calls = 0;

        var (refused, told) = await RenamedAsync(temp.Combine("new.json"), destination, (_, _) =>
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
                    var next = LedgerReport.FormatDuration(wait < 15 ? TimeSpan.FromMilliseconds(10 << wait) : Waits.SaidEvery);

                    return $"{(waited.Length == 0 ? "waits for" : $"has waited {waited} for")} the rename over '{destination}': "
                        + $"another program holds '{destination}' ({Held.TrimEnd('.')}); {(next is "" or "0s" ? "tries again now" : $"tries again in {next}")}";
                }),
            ],
            told);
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
        Assert.Equal([$"waits for the rename over '{destination}': Access to the path '{destination}' is denied.; tries again now"], told);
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
            renamed = await RenamedAsync(source, destination, PhysicalFileSystem.Replace, told =>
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
                replace,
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
    private const int DeepTree = 10_000;

    /// <summary>How many links the long chain a measure of room follows is made of: more than any system follows itself.</summary>
    private const int LongChain = 70;

    /// <summary>
    /// A tree ten thousand directories deep is removed whole from the directory it is in, holding the directories of two
    /// levels at most while it goes - the one being emptied, and the next one down or back up - however deep it is: three
    /// handles with the anchor's. Made and removed in a child on a small stack, so a removal that recursed once a level
    /// would end that child, never this run.
    /// </summary>
    /// <remarks>
    /// Seconds on Linux, minutes on macOS and Windows - the systems' own, measured by
    /// <see cref="ADeepTree_HowLongItsMakingAndRemovalTake_IsMeasured"/>: the held directories make the same calls of the
    /// system at every depth (a listing, an identity, a check for a mount, a directory made, one opened above and one removed
    /// a level) and take as long as those calls made alone, which there take longer than the depth grows. Made, then removed,
    /// 2,500 / 5,000 / 10,000 deep, in seconds (2026-12-04): macOS 7.5 + 15.7 / 35.8 + 74.9 / 155 + 323 held, 7.4 + 15.6 /
    /// 35.7 + 75.0 / 155 + 326 by the calls alone; Windows 5.6 + 4.5 / 24 + 35 / 179 + 149 held, 5.4 + 4.2 / 30 + 35 /
    /// 171 + 148 by the calls alone. So no time bounds it.
    /// </remarks>
    [Fact]
    public async Task ATenThousandDeepTree_IsDeletedOneHandleAtATime()
    {
        var answer = await ChildRun.MethodAsync(typeof(PhysicalFileSystemTests), nameof(DeleteDeepTree), TestContext.Current.CancellationToken);

        Assert.Equal(new ChildRunAnswer(0, "removed: True; the most directories held at once: 3\n", string.Empty), answer);
    }

    /// <summary>
    /// <see cref="ATenThousandDeepTree_IsDeletedOneHandleAtATime"/>'s child: the tree made one directory at a time below a
    /// held anchor, then removed, every directory handle the removal holds counted.
    /// </summary>
    private static string DeleteDeepTree() => SmallStack.Run(() =>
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
    });

    /// <summary>
    /// A measurement, never an assertion, run only when asked for by name (<c>--explicit on</c>): how long making and then
    /// removing a tree 2,500, 5,000 and 10,000 directories deep takes on this machine - through the held directories, as
    /// <see cref="ATenThousandDeepTree_IsDeletedOneHandleAtATime"/> makes and removes one, and through the system's own calls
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
        var above = new List<byte[]> { native.IdentityOf(anchor, Said)! };
        held = native.OpenDirectory(anchor, "tree", Said).Handle!;

        for (var below = 1; below < depth; below++)
        {
            _ = native.Entries(held, Said);
            above.Add(native.IdentityOf(held, Said)!);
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
    /// is raised by the systems that open it to name it, and is where its links lead on Linux, which takes a name as it is.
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
                Assert.ThrowsAny<IOException>(() => files.FinalPathAt(temp.Combine("way", "none")));
            }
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

        Assert.Equal(Path.Combine(Create().FinalPathAt(temp.Path), "pipe"), await named.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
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

        Create().WriteAllTextAtomic(path, "ação");

        Assert.Equal(Encoding.UTF8.GetBytes("ação"), File.ReadAllBytes(path));

        // What compares what it would write with what a tree holds is told the same bytes, with nothing written.
        Assert.Equal(File.ReadAllBytes(path), WholeFiles.BytesOf(File.ReadAllText(path)));
    }

    [Fact]
    public void WriteAllTextAtomic_ReplacesAnExistingFile_AndLeavesNoTemporaryFileBehind()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("config.json", "old");

        Create().WriteAllTextAtomic(path, "new");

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
        }));

        Assert.Equal("There is not enough space on the disk.", raised.Message);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(temp.Path));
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
        fileSystem.WriteAtomic(secret, stream => stream.Write("KEY=2\n"u8));
        fileSystem.WriteAllTextAtomic(temp.Combine("new.txt"), "new");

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
        var refused = await Record.ExceptionAsync(() => Task.Run(() => fileSystem.OpenRead(pipe).Dispose(), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Equal($"'{pipe}' is a pipe, which is no file to read", Assert.IsType<IOException>(refused).Message);
        Assert.Equal("text", fileSystem.ReadAllText(temp.WriteFile("plain.txt", "text")));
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
        var copied = await Record.ExceptionAsync(() => Task.Run(() => fileSystem.CopyFile(pipe, temp.Combine("copy")), cancellationToken).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken));
        var kept = await Record.ExceptionAsync(() => Task.Run(() => fileSystem.CopyToTemporaryFile(pipe), cancellationToken).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken));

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
            fileSystem.WriteAllTextAtomic(path, "new");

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
        fileSystem.WriteAllTextAtomic(temp.Combine("warm.txt"), "warm");

        var before = GC.GetAllocatedBytesForCurrentThread();
        fileSystem.WriteAllTextAtomic(path, text);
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
                    fileSystem.WriteAllTextAtomic(path, content);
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
    /// directories, /proc on Linux and /dev on macOS, and a directory just made beside a file is none. Windows has its own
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
    /// What is held under <paramref name="tree"/> once what held it has ended, looked at until nothing is: what a
    /// process lets go of as it ends is waited for rather than guessed at.
    /// </summary>
    private static IReadOnlyList<HeldEntry> HeldOnceLetGo(string tree)
    {
        IReadOnlyList<HeldEntry> held = [];

        SpinWait.SpinUntil(() => (held = Create().FindHeld(tree, TestContext.Current.CancellationToken)).Count == 0, TimeSpan.FromSeconds(10));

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

        public override HeldOpen OpenToPass(SafeFileHandle parent, string name, string path) => Counted(base.OpenToPass(parent, name, path));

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
}
