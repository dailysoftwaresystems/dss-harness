using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What a copy keeps of a file that arrives in pieces (<see cref="LocalSyncTransport"/>): each piece a file of its own,
/// named by the digits of where it ends, and nothing else is one.
/// </summary>
public sealed class LocalSyncPiecesTests
{
    /// <summary>
    /// A file of a copy whose reading the system ends - fails, denies, as of a file this account may not read, or aborts - is
    /// said by name, with the copy and what the system said, as a transfer that failed: never a defect of the tool's, nor a
    /// file that is not there.
    /// </summary>
    [Theory]
    [InlineData("failed", "The device is not ready.")]
    [InlineData("denied", "Access to the path is denied.")]
    [InlineData("aborted", "the system ended the call.")]
    public async Task AFileOfACopyTheSystemEndsTheReadingOf_IsSaidByName_WithWhy(string how, string said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        temp.WriteFile(Path.Combine("out", "log.txt"), "a line\n");

        var transport = SyncKit.Transport(harness, new UnreadFiles(harness.FileSystem, RaisingStream.Raised(how)));
        var unread = await Assert.ThrowsAsync<HarnessException>(() => transport.PullFileAsync(temp.Path, "out/log.txt", 0, 16, [], token));

        Assert.Equal((HarnessExit.FileFailed, $"'out/log.txt' could not be read in '{temp.Path}': {said}", NoFileReason.None), (unread.ExitCode, unread.Message, unread.NoFile));
    }

    /// <summary>
    /// A read of a copy says by itself that no file is at the path, and what is there instead - nothing, a directory, a link on
    /// the way - so whoever answers a file gone since its tree was read never takes one that could not be read for it, nor a
    /// link, which the same run meets again, for a file that went; each is what stands in the read's way, no command's failure,
    /// refused (13) by the one maker of what stands in a copy's way (<see cref="SyncRefusals.Unmade"/>) - never a leg's failure
    /// (20), which is a wrapped command's alone, nor a file failure the harness met (16). Red where any of the three kept 20.
    /// </summary>
    [Fact]
    public async Task AReadOfACopy_SaysWhereNoFileIsAtThePath_ANothing_ADirectory_AndALink()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        Directory.CreateDirectory(temp.Combine("out"));
        temp.WriteFile(Path.Combine("elsewhere", "log.txt"), "a line\n");
        TestLinks.DirectoryLink(temp.Combine("linked"), temp.Combine("elsewhere"));

        foreach (var (path, reason, exit) in new[]
        {
            ("gone.txt", NoFileReason.Nothing, HarnessExit.Refused),
            ("out", NoFileReason.Directory, HarnessExit.Refused),
            ("linked/log.txt", NoFileReason.Link, HarnessExit.Refused),
        })
        {
            var none = await Assert.ThrowsAsync<HarnessException>(() => SyncKit.Transport(new HarnessFactory()).ReadFileAsync(temp.Path, path, 0, 16, token));

            Assert.Equal((exit, reason), (none.ExitCode, none.NoFile));
        }
    }

    /// <summary>
    /// A file that ends before what it held as it was opened was written while it was read: said so, never as one that could
    /// not be read, and refused (13) with its mark, so whoever carries it answers a tree that moved by the mark - never as a
    /// command's failure (20), which none was. So does a whole read whose pieces are not together what the first said of the
    /// file. Red where either ended as a command that failed (SyncRefusals.ChangedAsRead).
    /// </summary>
    [Fact]
    public async Task AFileThatEndsShortAsItIsRead_IsSaidToHaveChanged()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        temp.WriteFile(Path.Combine("out", "log.txt"), "a line\n");

        var cut = await Assert.ThrowsAsync<HarnessException>(() => SyncKit
            .Transport(harness, new CutShort(harness.FileSystem))
            .PullFileAsync(temp.Path, "out/log.txt", 0, 16, [], token));

        Assert.Equal(
            (HarnessExit.Refused, true, NoFileReason.None, $"'out/log.txt' changed in '{temp.Path}' while it was read: it ended before what it held as it was opened. Read it again once it has settled."),
            (cut.ExitCode, cut.Changed, cut.NoFile, cut.Message));

        var pieces = Substitute.For<ISyncTransport>();

        pieces.Host.Returns(HostId.Local);
        pieces.PieceBytes.Returns(2);
        pieces.ReadFileAsync(temp.Path, "big.bin", Arg.Any<long>(), 2, token)
            .Returns(call => call.ArgAt<long>(2) == 0
                ? SyncFilePiece.Starting(new FileContent(4, FileContentHash.Of([1, 2, 3, 4])), [1, 2])
                : SyncFilePiece.Following(4, [1, 2]));

        var written = await Assert.ThrowsAsync<HarnessException>(() => SyncPieces.ReadWholeAsync(pieces, temp.Path, "big.bin", token));

        Assert.Equal(
            (HarnessExit.Refused, true, $"'big.bin' changed in '{temp.Path}' on {HostId.Local} while it was read a piece at a time; read it again once it has settled."),
            (written.ExitCode, written.Changed, written.Message));
    }

    /// <summary>
    /// The piece a read of this machine's starts a file with says what the whole of it holds, however little of it the piece
    /// is, and a later piece never does: asked of one, it is this tool's own mistake, never an answer. Red where a later
    /// piece answered as though it did.
    /// </summary>
    [Fact]
    public async Task APieceThatStartsAFile_SaysWhatTheWholeOfItHolds_AndALaterOneNever()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        temp.WriteFile("a.txt", "abcd");

        var transport = SyncKit.Transport(new HarnessFactory());
        var first = await transport.ReadFileAsync(temp.Path, "a.txt", 0, 2, token);
        var later = await transport.ReadFileAsync(temp.Path, "a.txt", 2, 2, token);

        Assert.Equal((new FileContent(4, FileContentHash.Of("abcd"u8)), false), (first.Whole, first.IsWholeFile));
        Assert.Equal((4L, null, false), (later.Length, later.Content, later.IsWholeFile));
        Assert.Throws<InvalidOperationException>(() => later.Whole);
    }

    /// <summary>
    /// A pull, and a file brought back, whose file changes on the host between two of its pieces is refused (13) naming the
    /// file and the host, nothing put in its place: what it read moved, and no command failed, so never 20. Red where the
    /// copy of a file between two trees raised it as a command that failed (SyncService.CopyVerifiedAsync).
    /// </summary>
    [Fact]
    public async Task AFileThatChangesOnTheHostBetweenItsPieces_IsRefused_NothingPutInItsPlace()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var vps = HostId.Ssh("vps");
        var read = FileContentHash.Of([1, 2, 3, 4]);
        var from = Substitute.For<ISyncTransport>();

        SyncFilePiece Piece(long offset) => offset == 0 ? SyncFilePiece.Starting(new FileContent(4, read), [1, 2]) : SyncFilePiece.Following(4, [3, 5]);

        from.Host.Returns(vps);
        from.PieceBytes.Returns(2);
        from.PullFileAsync("/srv/copy", "out/big.bin", Arg.Any<long>(), 2, Arg.Any<IReadOnlyList<IsolatedPath>>(), token).Returns(call => Piece(call.ArgAt<long>(2)));
        from.PullFilesAsync("/srv/copy", Arg.Any<IReadOnlyList<string>>(), 2, Arg.Any<IReadOnlyList<IsolatedPath>>(), token).Returns([Piece(0)]);
        from.ReadFileAsync("/srv/copy", "out/big.bin", Arg.Any<long>(), 2, token).Returns(call => Piece(call.ArgAt<long>(2)));

        var said = $"'out/big.bin' changed on {vps} while it was read a piece at a time to be copied to {HostId.Local}: it was {read}, 4 byte(s), as its "
            + "first piece was read. Nothing was put in its place.";
        var service = SyncKit.Service(harness);
        var pulled = await service.PullAsync(from, "/srv/copy", temp.Combine("landing"), ["out/big.bin"], [], token);

        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Refused, said), pulled.Stopped);
        Assert.Empty(pulled.Files);
        Assert.Equal(["out/big.bin"], pulled.Left);
        Assert.False(File.Exists(temp.Combine("landing", "out", "big.bin")));

        var brought = await Assert.ThrowsAsync<HarnessException>(() => service.BringBackAsync(from, "/srv/copy", "out/big.bin", temp.Combine("log.txt"), token));

        Assert.Equal((HarnessExit.Refused, true, said), (brought.ExitCode, brought.Changed, brought.Message));
        Assert.False(File.Exists(temp.Combine("log.txt")));
    }

    /// <summary>The file system, but each file opened to read ends five bytes before what its length says, as one cut since it was opened does.</summary>
    private sealed class CutShort(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => new Cut(path);

        private sealed class Cut(string path) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)
        {
            public override long Length => base.Length + 5;
        }
    }

    /// <summary>The file system, but the system ends the opening of each file to read as <paramref name="raised"/> says.</summary>
    private sealed class UnreadFiles(IFileSystem inner, Exception raised) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => throw raised;
    }

    /// <summary>
    /// A file written whole into a copy is read back where it lands before it is put in place, as one made of pieces is: one
    /// that reads back otherwise than it was sent - what landed is not what was written - is refused as what arrived otherwise
    /// (16 on this machine, the connection's where a host's agent wrote it), never a command's failure (20) as a file that
    /// did not land as it was read was; and nothing is put in its place, the file made beside it gone. Red where the write
    /// put what it wrote in place unread (LocalSyncTransport.WriteFileAsync).
    /// </summary>
    [Fact]
    public async Task AWholeFileThatLandsOtherwiseThanItWasSent_IsRefusedAsArrivedOtherwise_NothingPutInItsPlace()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var other = temp.Combine("other.bin");
        var root = temp.Combine("copy");
        var path = Path.Combine(root, "a.bin");

        await File.WriteAllTextAsync(other, "abX", token);
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(path, "old", token);

        var transport = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new LandsOtherwise(other)));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.WriteFileAsync(root, "a.bin", "abcd"u8.ToArray(), token));

        Assert.Equal(
            (HarnessExit.FileFailed, true,
                $"'a.bin' did not land in '{root}' as it was sent: it was sent as {FileContentHash.Of("abcd"u8)}, 4 byte(s), and reads back as "
                + $"{FileContentHash.Of("abX"u8)}, 3 byte(s). Nothing was put in its place."),
            (refused.ExitCode, refused.ArrivedOtherwise, refused.Message));
        Assert.Equal("old", await File.ReadAllTextAsync(path, token));
        Assert.Equal(["a.bin"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    /// <summary>
    /// A file carried in pieces whose check - its pieces read back before it is put in place - refuses it, for they hold other
    /// bytes than were read, and whose file made beside its place then cannot be removed, is refused still in the check's
    /// words and code, the file made named after them (KnownCauses.BesideFailure): never left unsaid, nor said in the check's
    /// place. The file at its place is as it was. Red where what is neither a file failure nor a stop ends the write with its
    /// file made dropped unsaid (HeldDirectory.Write, by LocalSyncTransport.PlacePiecesAsync).
    /// </summary>
    [Fact]
    public async Task PiecesTheCheckRefuses_WhoseFileMadeCannotBeRemoved_AreRefusedInTheChecksWords_TheFileMadeNamedAfterThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new HeldThrough(harness.FileSystem, new RefusingRemoval(name => name.StartsWith("big.bin.tmp-", StringComparison.Ordinal), "the file made is held"));
        var transport = SyncKit.Transport(harness, files);
        var root = temp.Combine("copy");
        var path = Path.Combine(root, "big.bin");
        var token = TestContext.Current.CancellationToken;

        await transport.WritePieceAsync(root, "big.bin", FileContentHash.Of("abcX"u8), 0, "abcd"u8.ToArray(), token);
        await File.WriteAllTextAsync(path, "old", token);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.PlacePiecesAsync(root, "big.bin", new FileContent(4, FileContentHash.Of("abcX"u8)), token));
        var begun = Assert.Single(Directory.GetFiles(root, "big.bin.tmp-*"));

        Assert.Equal(
            (HarnessExit.FileFailed,
                $"'big.bin' did not land in '{root}' as it was sent: it was sent as {FileContentHash.Of("abcX"u8)}, 4 byte(s), and reads "
                + $"back as {FileContentHash.Of("abcd"u8)}, 4 byte(s). Nothing was put in its place. Then, met beside it: '{begun}', "
                + $"the temporary copy made for '{path}', could not be removed: the file made is held."),
            (refused.ExitCode, refused.Message));
        Assert.Equal("old", await File.ReadAllTextAsync(path, token));
    }

    /// <summary>
    /// An entry among the pieces whose name the system gives as bytes that are no UTF-8 is no piece: said by its bytes and
    /// refused as no file sent, both where a piece out of its turn asks what arrived and where the pieces are put in place -
    /// never asked for by what it reads as, which names another entry or none, and never opened. Nothing is put in the
    /// file's place.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task APieceNamedByBytesThatAreNoUtf8_IsSaidByThem_AndRefusedAsNoPiece()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Only Linux and macOS name an entry by bytes that need be no UTF-8.");

        using var temp = new TempDirectory();
        var transport = SyncKit.Transport(new HarnessFactory());
        var root = temp.Combine("copy");
        var token = TestContext.Current.CancellationToken;

        await transport.WritePieceAsync(root, "big.bin", SyncKit.AnyContent, 0, new byte[] { 1, 2, 3 }, token);

        var kept = Assert.Single(Directory.GetDirectories(Assert.Single(Directory.GetDirectories(Path.Combine(root, LocalSyncTransport.PiecesDirectory)))));
        Assert.SkipUnless(TestLinks.FileByBytes([.. Encoding.UTF8.GetBytes(kept + "/"), 0x30, 0xFF], [9]), "This file system refuses a name that is no UTF-8, as macOS's does.");

        var said = $"What is kept of 'big.bin' in '{root}' until the rest of it arrives is no file sent: '0\\xFF' is named as no piece is. "
            + "Send it again from its start.";

        var writing = await Assert.ThrowsAsync<HarnessException>(() => transport.WritePieceAsync(root, "big.bin", SyncKit.AnyContent, 9, new byte[] { 4 }, token));
        Assert.Equal(said, writing.Message);

        var placing = await Assert.ThrowsAsync<HarnessException>(() => transport.PlacePiecesAsync(root, "big.bin", new FileContent(3, SyncKit.AnyContent), token));
        Assert.Equal(said, placing.Message);
        Assert.False(File.Exists(Path.Combine(root, "big.bin")));
    }
}
