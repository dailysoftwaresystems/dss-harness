using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>What a batch of a sync writes in a copy (<see cref="LocalSyncTransport.WriteFilesAsync"/>): its files side by side, each whole, and which it says where some cannot be written.</summary>
public sealed class LocalSyncBatchTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A file of a batch is begun before the one before it is written, both into a directory neither found there, and each holds
    /// what was sent. Red where they are written one after another: the first waits for a second that never comes.
    /// </summary>
    [Fact]
    public async Task TheFilesOfABatch_AreWrittenSideBySide()
    {
        Assert.SkipWhen(CodebaseGraphService.ReadTogether < 2, "This machine's processors are too few for two files at once.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        using var both = new CountdownEvent(2);
        var transport = SyncKit.Transport(harness, new MeetingFiles(harness.FileSystem, both));

        await transport.WriteFilesAsync(temp.Path, [Of("made/deep/a.txt", "a"), Of("made/deep/b.txt", "b")], Token);

        Assert.True(both.IsSet);
        Assert.Equal(("a", "b"), (File.ReadAllText(temp.Combine("made", "deep", "a.txt")), File.ReadAllText(temp.Combine("made", "deep", "b.txt"))));
        Assert.Equal(["a.txt", "b.txt"], Directory.EnumerateFileSystemEntries(temp.Combine("made", "deep")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Many files over many directories, more than are written at once, each land as sent; and where two of a batch cannot be
    /// written, the first of the two in the batch's order is said, whichever failed first, the files before it written.
    /// </summary>
    [Fact]
    public async Task EachFileOfABatch_LandsAsSent_AndTheFirstThatCannotIsSaid()
    {
        using var temp = new TempDirectory();
        var transport = SyncKit.Transport(new HarnessFactory());
        var files = Enumerable.Range(0, 200).Select(at => Of($"d{at % 7}/e{at % 3}/f{at}.txt", $"text {at}")).ToList();

        await transport.WriteFilesAsync(temp.Combine("copy"), files, Token);

        Assert.All(files, file => Assert.Equal(file.Contents, File.ReadAllBytes(temp.Combine("copy", file.Path))));

        Directory.CreateDirectory(temp.Combine("copy", "taken1"));
        Directory.CreateDirectory(temp.Combine("copy", "taken2"));
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.WriteFilesAsync(temp.Combine("copy"), [Of("before.txt", "before"), Of("taken1", "x"), Of("taken2", "y"), .. files], Token));

        Assert.StartsWith("'taken1' could not be written to ", refused.Message, StringComparison.Ordinal);
        Assert.Equal("before", File.ReadAllText(temp.Combine("copy", "before.txt")));
    }

    private static SyncFileContent Of(string path, string text) => new(path, Encoding.UTF8.GetBytes(text), null);

    /// <summary>A file system under which each file written waits, before its directory is held, until another is as far.</summary>
    private sealed class MeetingFiles(IFileSystem inner, CountdownEvent both) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (make && asked?.EndsWith(".txt", StringComparison.Ordinal) == true && !both.IsSet)
            {
                both.Signal();
                Assert.True(both.Wait(TestBound.Hang.Span, Token), "No other file of the batch was begun while this one was to be written.");
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }
}
