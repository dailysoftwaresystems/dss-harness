using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// What a copy keeps of a file that arrives in pieces (<see cref="LocalSyncTransport"/>): each piece a file of its own,
/// named by the digits of where it ends, and nothing else is one.
/// </summary>
public sealed class LocalSyncPiecesTests
{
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

        await transport.WritePieceAsync(root, "big.bin", 0, new byte[] { 1, 2, 3 }, token);

        var kept = Assert.Single(Directory.GetDirectories(Path.Combine(root, LocalSyncTransport.PiecesDirectory)));
        Assert.SkipUnless(TestLinks.FileByBytes([.. Encoding.UTF8.GetBytes(kept + "/"), 0x30, 0xFF], [9]), "This file system refuses a name that is no UTF-8, as macOS's does.");

        var said = $"What is kept of 'big.bin' in '{root}' until the rest of it arrives is no file sent: '0\\xFF' is named as no piece is. "
            + "Send it again from its start.";

        var writing = await Assert.ThrowsAsync<HarnessException>(() => transport.WritePieceAsync(root, "big.bin", 9, new byte[] { 4 }, token));
        Assert.Equal(said, writing.Message);

        var placing = await Assert.ThrowsAsync<HarnessException>(() => transport.PlacePiecesAsync(root, "big.bin", new FileContent(3, "unread"), token));
        Assert.Equal(said, placing.Message);
        Assert.False(File.Exists(Path.Combine(root, "big.bin")));
    }
}
