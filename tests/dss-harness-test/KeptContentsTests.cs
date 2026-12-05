using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>Contents kept as plain files, each named by its own digest (<see cref="KeptContents"/>), from bytes no file holds.</summary>
public sealed class KeptContentsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Bytes in hand are kept as a file's are, under the digest they hash to: byte for byte, and once - written again only
    /// where the file kept there no longer holds them. Where they cannot be kept, why is said, and nothing is left of them.
    /// </summary>
    [Fact]
    public async Task BytesInHand_AreKeptUnderTheirOwnDigest_Once_AndWhyIsSaidWhereTheyCannotBe()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var fileSystem = new FullDiskFileSystem(harness.FileSystem);
        var kept = new KeptContents(fileSystem, harness.FilePermissions, name => temp.Combine(Path.Combine("kept", name)));
        byte[] contents = [0xFF, 0x00, (byte)'\r', (byte)'\n'];
        var digest = FileContentHash.Of(contents);
        var file = temp.Combine(Path.Combine("kept", digest));
        var written = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);

        Assert.Equal((digest, null), await kept.KeepAsync(contents, Token));
        File.SetLastWriteTimeUtc(file, written);
        Assert.Equal((digest, null), await kept.KeepAsync(contents, Token));

        Assert.Equal(written, File.GetLastWriteTimeUtc(file));
        Assert.Equal(contents, File.ReadAllBytes(file));

        File.WriteAllText(file, "damaged\n");
        Assert.Equal(new KeptContent(file, Holds: false), await kept.FindAsync(digest, Token));
        Assert.Equal((digest, null), await kept.KeepAsync(contents, Token));

        Assert.Equal(new KeptContent(file, Holds: true), await kept.FindAsync(digest, Token));
        Assert.Equal(contents, File.ReadAllBytes(file));

        byte[] others = [1];
        fileSystem.Full = true;

        Assert.Equal((FileContentHash.Of(others), FullDiskFileSystem.Why.TrimEnd('.')), await kept.KeepAsync(others, Token));
        Assert.Null(await kept.FindAsync(FileContentHash.Of(others), Token));
        Assert.Equal([digest], Directory.EnumerateFiles(temp.Combine("kept")).Select(Path.GetFileName));
    }
}
