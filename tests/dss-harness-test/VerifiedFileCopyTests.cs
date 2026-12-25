using System.Text;
using NSubstitute;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>Bytes no file holds yet, written as a copy between trees is: proved before they are put in place.</summary>
public sealed class VerifiedFileCopyTests
{
    private static readonly byte[] Merged = Encoding.UTF8.GetBytes("what two changes of one file merged to\n");

    [Fact]
    public async Task BytesInHand_AreWrittenToTheirDestination_ItsDirectoryMade_AndNothingIsLeftBesideIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var destination = temp.Combine("made", "for", "it", "merged.txt");

        var written = await VerifiedFileCopy.WriteAsync(harness.FileSystem, harness.FilePermissions, Merged, destination, executable: false, TestContext.Current.CancellationToken);

        Assert.Equal(FileContent.Of(Merged), written);
        Assert.Equal(Merged, File.ReadAllBytes(destination));
        Assert.Equal(["merged.txt"], Directory.EnumerateFiles(Path.GetDirectoryName(destination)!).Select(Path.GetFileName));
    }

    /// <summary>
    /// What is put in place is what was read back, and bytes that came out other than they were given never replace the
    /// file that was there: a merge is not written over a tree's file as something neither side made.
    /// </summary>
    [Fact]
    public async Task BytesThatDoNotReadBackAsGiven_AreNotPutInPlace_AndWhatWasWrittenIsTakenBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var destination = temp.WriteFile("merged.txt", "what the tree held");
        var fileSystem = new WritingOtherBytes(harness.FileSystem);

        var refusal = await Assert.ThrowsAsync<IOException>(()
            => VerifiedFileCopy.WriteAsync(fileSystem, harness.FilePermissions, Merged, destination, executable: false, TestContext.Current.CancellationToken));

        Assert.Equal(
            $"'{destination}' was written as 5 byte(s) with SHA-256 {FileContentHash.Of("other"u8)}, where it was given "
            + $"{Merged.Length} with {FileContentHash.Of(Merged)}; what was written was not put in place.",
            refusal.Message);
        Assert.Equal("what the tree held", File.ReadAllText(destination));
        Assert.Equal(["merged.txt"], Directory.EnumerateFiles(temp.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// The bit asked for is given to what is written before it takes the destination's place, so the file is never in
    /// place with another: and it is the bit asked for, whatever the file replaced held.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFileWritten_IsGivenTheBitItIsAskedFor_BeforeItIsPutInPlace(bool executable)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var destination = temp.WriteFile("run.sh", "#!/bin/sh\n");
        var permissions = Substitute.For<IFilePermissions>();
        var given = new List<(string Path, bool Executable, bool InPlace)>();

        permissions
            .When(asked => asked.SetExecutable(Arg.Any<string>(), Arg.Any<bool>()))
            .Do(call => given.Add((call.ArgAt<string>(0), call.ArgAt<bool>(1), File.ReadAllBytes(destination).SequenceEqual(Merged))));

        await VerifiedFileCopy.WriteAsync(harness.FileSystem, permissions, Merged, destination, executable, TestContext.Current.CancellationToken);

        var (path, bit, inPlace) = Assert.Single(given);
        Assert.StartsWith(destination + ".tmp-", path, StringComparison.Ordinal);
        Assert.Equal(executable, bit);
        Assert.False(inPlace, "The file was in place before it was given its bit.");
        Assert.Equal(Merged, File.ReadAllBytes(destination));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OnAPlatformThatKeepsTheBit_TheFileWrittenHoldsTheOneAskedFor_NotTheOneOfTheFileReplaced(bool replaced, bool asked)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var destination = temp.WriteFile("run.sh", "#!/bin/sh\n");
        harness.FilePermissions.SetExecutable(destination, replaced);

        await VerifiedFileCopy.WriteAsync(harness.FileSystem, harness.FilePermissions, Merged, destination, asked, TestContext.Current.CancellationToken);

        Assert.Equal(asked, harness.FilePermissions.IsExecutable(destination));
        Assert.Equal(Merged, File.ReadAllBytes(destination));
    }

    /// <summary>
    /// A file's bytes written anew are written as bytes in hand are, and the file written carries none of the source's
    /// attributes: one made from a read-only file is not read-only, and is given the bit asked for.
    /// </summary>
    [Fact]
    public async Task AFilesBytesWrittenAnew_AreWrittenAsBytesInHand_NoneOfItsAttributesCarried()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var source = temp.Combine("source.txt");
        File.WriteAllBytes(source, Merged);
        File.SetAttributes(source, FileAttributes.ReadOnly);
        var destination = temp.Combine("kept", "copy");

        try
        {
            var written = await VerifiedFileCopy.RewriteAsync(
                harness.FileSystem,
                harness.FilePermissions,
                temp.Path,
                source,
                destination,
                FileContentHash.Of(Merged),
                executable: false,
                TestContext.Current.CancellationToken);

            Assert.Equal(FileContent.Of(Merged), written);
            Assert.Equal(Merged, File.ReadAllBytes(destination));
            Assert.False(File.GetAttributes(destination).HasFlag(FileAttributes.ReadOnly));
        }
        finally
        {
            File.SetAttributes(source, FileAttributes.Normal);
        }
    }

    /// <summary>
    /// A file whose bytes are written anew that holds other bytes now than when it was measured is not written, in the words
    /// a copy of one says it: what would be written is not what was weighed.
    /// </summary>
    [Fact]
    public async Task AFileThatHoldsOtherBytesThanMeasured_IsNotWrittenAnew_NorCopied_InOneSentence()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var source = temp.WriteFile("source.txt", "changed since\n");
        var measured = FileContentHash.Of(Merged);
        var now = FileContentHash.Of("changed since\n"u8);
        var said = $"'{source}' holds other content now than when it was measured - SHA-256 {now}, where it was {measured} - so it was not copied.";

        var rewritten = await Assert.ThrowsAsync<IOException>(() => VerifiedFileCopy.RewriteAsync(
            harness.FileSystem, harness.FilePermissions, sourceRoot: null, source, temp.Combine("rewritten"), measured, executable: false, TestContext.Current.CancellationToken));
        var copied = await Assert.ThrowsAsync<IOException>(() => VerifiedFileCopy.CopyAsync(
            harness.FileSystem, source, temp.Combine("copied"), measured, TestContext.Current.CancellationToken));

        Assert.Equal(said, rewritten.Message);
        Assert.Equal(said, copied.Message);
        Assert.Equal(["source.txt"], Directory.EnumerateFiles(temp.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// A file written anew is read a block at a time, never held whole, so its size is no limit; and it is given the bit it
    /// is asked for before it is put in place.
    /// </summary>
    [Fact]
    public async Task AFileWrittenAnew_IsNeverReadWhole_AndIsGivenItsBitBeforeItIsPutInPlace()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        byte[] contents = [.. Enumerable.Range(0, 300_000).Select(at => (byte)(at % 251))];
        var source = temp.Combine("source.bin");
        File.WriteAllBytes(source, contents);
        var destination = temp.WriteFile("kept.bin", "what was there");
        var fileSystem = new NothingHeldWhole(harness.FileSystem);
        var permissions = Substitute.For<IFilePermissions>();
        var given = new List<(bool Executable, bool InPlace)>();

        permissions
            .When(asked => asked.SetExecutable(Arg.Any<string>(), Arg.Any<bool>()))
            .Do(call => given.Add((call.ArgAt<bool>(1), File.ReadAllText(destination) != "what was there")));

        var written = await VerifiedFileCopy.RewriteAsync(fileSystem, permissions, temp.Path, source, destination, FileContentHash.Of(contents), executable: true, TestContext.Current.CancellationToken);

        Assert.Equal(FileContent.Of(contents), written);
        Assert.Equal(contents, File.ReadAllBytes(destination));
        Assert.Equal([(true, false)], given);
    }

    /// <summary>
    /// A file of a tree written anew is opened once, so what is written is what was measured; and one a link put on its way
    /// leads to is never it, though it holds the same bytes.
    /// </summary>
    [Fact]
    public async Task AFileOfATreeWrittenAnew_IsOpenedOnce_AndNoLinkPutOnItsWayLeadsToAnother()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var tree = Path.Combine(temp.Path, "tree");
        var source = Path.Combine(tree, "deep", "source.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllBytes(source, Merged);
        outside.WriteFile("source.txt", Encoding.UTF8.GetString(Merged));
        var meanwhile = new AgentFoldMergeTests.MeanwhileFileSystem(harness.FileSystem, source, 2, () => File.WriteAllText(source, "put there since"));
        var token = TestContext.Current.CancellationToken;

        var written = await VerifiedFileCopy.RewriteAsync(
            meanwhile, harness.FilePermissions, tree, source, temp.Combine("kept", "copy"), FileContentHash.Of(Merged), executable: false, token);

        Assert.Equal(FileContent.Of(Merged), written);
        Assert.Equal(Merged, File.ReadAllBytes(temp.Combine("kept", "copy")));
        Assert.Equal(Merged, File.ReadAllBytes(source));

        // The same bytes, so nothing but the link itself tells the two files apart.
        _ = await Assert.ThrowsAsync<LinkOnTheWayException>(() => VerifiedFileCopy.RewriteAsync(
            new LinkedAtOpen(harness.FileSystem, Path.Combine(tree, "deep"), outside.Path),
            harness.FilePermissions,
            tree,
            source,
            temp.Combine("linked", "copy"),
            FileContentHash.Of(Merged),
            executable: false,
            token));

        Assert.Equal(["copy"], Directory.EnumerateFiles(temp.Combine("kept")).Select(Path.GetFileName));
        Assert.False(Directory.Exists(temp.Combine("linked")) && Directory.EnumerateFileSystemEntries(temp.Combine("linked")).Any(), "What the link leads to was written.");
    }

    /// <summary>A file written anew that does not read back as it was read is not put in place, and what was written is taken back.</summary>
    [Fact]
    public async Task AFileWrittenAnewThatDoesNotReadBackAsRead_IsNotPutInPlace_AndWhatWasWrittenIsTakenBack()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var harness = new HarnessFactory();
        var source = other.Combine("source.txt");
        File.WriteAllBytes(source, Merged);
        var destination = temp.WriteFile("kept.txt", "what was there");

        var refusal = await Assert.ThrowsAsync<IOException>(() => VerifiedFileCopy.RewriteAsync(
            new WritingOtherBytes(harness.FileSystem), harness.FilePermissions, sourceRoot: null, source, destination, FileContentHash.Of(Merged), executable: false, TestContext.Current.CancellationToken));

        Assert.Equal(
            $"'{destination}' was written as 5 byte(s) with SHA-256 {FileContentHash.Of("other"u8)}, where it was given "
            + $"{Merged.Length} with {FileContentHash.Of(Merged)}; what was written was not put in place.",
            refusal.Message);
        Assert.Equal("what was there", File.ReadAllText(destination));
        Assert.Equal(["kept.txt"], Directory.EnumerateFiles(temp.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// A copy whose temporary cannot be taken back once its put in place ended - a holder of the destination holding it too,
    /// as on Windows - names the temporary left beside why it ended, never in its place: a failure as the file failure it
    /// is, both said; a stop as the stop it is, of the caller's own token, carrying what it left - raised as a file failure,
    /// a caller that takes one for an answer of its own went on past the stop. The destination is as it was either way.
    /// Red where the stop is raised as a file failure, or what was left is not named (VerifiedFileCopy.PlaceAsync).
    /// </summary>
    /// <param name="stopped">Whether the put in place ends by a stop, rather than a refusal.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATemporaryThatCannotBeTakenBack_IsNamedBesideWhyTheCopyEnded_AStopStayingAStop(bool stopped)
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var destination = temp.WriteFile("kept.txt", "what was there");
        var fileSystem = new HeldWhilePutInPlace(harness.FileSystem, stopped ? stop : null);

        var ended = await Record.ExceptionAsync(()
            => VerifiedFileCopy.WriteAsync(fileSystem, harness.FilePermissions, Merged, destination, executable: false, stop.Token));
        var temporary = Assert.Single(Directory.EnumerateFiles(temp.Path, "kept.txt.tmp-*"));

        if (stopped)
        {
            var leaving = Assert.IsType<StoppedLeavingException>(ended);
            Assert.Equal(stop.Token, leaving.CancellationToken);
            Assert.Equal($"'{temporary}', the temporary copy made for '{destination}', could not be removed: the temporary copy is held", leaving.Left);
            Assert.Equal(
                $"Interrupted before completion. Then, met beside it: '{temporary}', the temporary copy made for '{destination}', could not be removed: "
                + "the temporary copy is held.",
                KnownCauses.Meaning(leaving).Message);
        }
        else
        {
            var failed = Assert.IsType<TemporaryLeftException>(ended);
            Assert.Equal(
                $"the destination is held. Then, met beside it: '{temporary}', the temporary copy made for '{destination}', could not be removed: the temporary copy is held.",
                failed.Message);
            Assert.Equal("the destination is held.", failed.Ended.Message);
        }

        Assert.Equal("what was there", File.ReadAllText(destination));
    }

    /// <summary>
    /// A copy the system ends - its abort of a call, which the runtime raises as a cancellation nobody gave - and whose
    /// temporary then cannot be taken back is the file failure that abort is (KnownCauses.FileFailure), both said: never a
    /// stop, which would end a command as interrupted that no one interrupted. The destination is as it was. Red where a
    /// cancellation is read as a stop by its type alone (TemporaryBeside.TakeBack).
    /// </summary>
    [Fact]
    public async Task ATemporaryThatCannotBeTakenBack_AfterTheSystemsAbort_IsNamedBesideAFileFailure_NeverAStop()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var destination = temp.WriteFile("kept.txt", "what was there");
        var fileSystem = new HeldWhilePutInPlace(harness.FileSystem, stop: null, new OperationCanceledException("the system ended the call."));

        var failed = await Assert.ThrowsAsync<TemporaryLeftException>(()
            => VerifiedFileCopy.WriteAsync(fileSystem, harness.FilePermissions, Merged, destination, executable: false, TestContext.Current.CancellationToken));
        var temporary = Assert.Single(Directory.EnumerateFiles(temp.Path, "kept.txt.tmp-*"));

        Assert.Equal(
            $"the system ended the call. Then, met beside it: '{temporary}', the temporary copy made for '{destination}', could not be removed: the temporary copy is held.",
            failed.Message);
        Assert.Equal("what was there", File.ReadAllText(destination));
    }

    /// <summary>
    /// A copy whose put in place ends by what is neither a file failure nor a stop - a refusal of its own, of the code it ends
    /// with - and whose temporary then cannot be taken back is that refusal still: its code kept and its words first, the
    /// temporary left named after them (KnownCauses.BesideFailure) - never the temporary unsaid, nor the refusal read as a
    /// file failure. The destination is as it was. Red where what is neither a file failure nor a stop ends the copy with its
    /// temporary dropped unsaid (VerifiedFileCopy.PlaceAsync).
    /// </summary>
    [Fact]
    public async Task ATemporaryThatCannotBeTakenBack_AfterARefusal_IsTheRefusalStill_TheTemporaryNamedAfterIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var destination = temp.WriteFile("kept.txt", "what was there");
        var fileSystem = new HeldWhilePutInPlace(harness.FileSystem, stop: null, new HarnessException(HarnessExit.CommandFailed, "the destination is refused."));

        var raised = await Assert.ThrowsAsync<HarnessException>(()
            => VerifiedFileCopy.WriteAsync(fileSystem, harness.FilePermissions, Merged, destination, executable: false, TestContext.Current.CancellationToken));
        var temporary = Assert.Single(Directory.EnumerateFiles(temp.Path, "kept.txt.tmp-*"));

        Assert.Equal(
            (HarnessExit.CommandFailed, $"the destination is refused. Then, met beside it: '{temporary}', the temporary copy made for '{destination}', could not be removed: the temporary copy is held."),
            (raised.ExitCode, raised.Message));
        Assert.Equal("what was there", File.ReadAllText(destination));
    }

    /// <summary>A file system that writes other bytes than it is given, as a disk that garbles a write would.</summary>
    private sealed class WritingOtherBytes(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
            => base.WriteAllBytesAtomicAsync(path, "other"u8.ToArray(), cancellationToken);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomic(path, into =>
            {
                write(Stream.Null);
                into.Write("other"u8);
            }, cancellationToken);
    }

    /// <summary>
    /// A file system whose put of a temporary in place ends - by a stop of <paramref name="stop"/>'s, as a wait for a holder
    /// its caller ended does, or, where none is given, by <paramref name="ending"/>, refused as held where none is given -
    /// and whose temporaries, once made, cannot be removed.
    /// </summary>
    private sealed class HeldWhilePutInPlace(IFileSystem inner, CancellationTokenSource? stop, Exception? ending = null) : PassThroughFileSystem(inner)
    {
        public override async Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            if (stop is null)
            {
                throw ending ?? new IOException("the destination is held.");
            }

            await stop.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
        }

        public override void DeleteFile(string path)
        {
            if (Path.GetFileName(path).Contains(".tmp-", StringComparison.Ordinal) && File.Exists(path))
            {
                throw new IOException("the temporary copy is held.");
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>A file system that writes no bytes already in hand: what is written is made as it is written.</summary>
    private sealed class NothingHeldWhole(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException($"'{path}' was written from bytes held whole");
    }
}
