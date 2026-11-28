using System.Globalization;
using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// A sync end to end, against a real tree and a real copy. The transport is the local one, which is
/// the same implementation a host runs on its own side, so what this proves holds there too.
/// </summary>
public sealed class SyncServiceTests
{
    [Fact]
    public async Task AFirstSync_CreatesTheCopy_AndItBecomesAGitRepository()
    {
        // Nothing creates a host's copy by hand any more: the first sync to a fresh host is what
        // has to work, or every leg needs a clone made by somebody.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            var result = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(result.Created);
            Assert.True(result.Verified);
            Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")));
            Assert.True(Directory.Exists(Path.Combine(copy, ".git")), "The copy is not a git repository.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A first sync through a host's agent to a copy whose directories the host does not have yet makes them with it: the
    /// agent starts in the host's home, never in the copy's parent, which it refused as a host keeping no copy - a
    /// repositoryPath of ~/src/app on a host with no ~/src failed every sync until someone made it by hand.
    /// </summary>
    [Fact]
    public async Task AFirstSyncThroughAnAgent_MakesTheDirectoriesTheCopysPathNames()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var parent = SyncKit.CopyPath(temp);
        var copy = Path.Combine(parent, "not", "there", "copy");

        try
        {
            var result = await service.SyncAsync(temp.Path, SyncKit.AgentHere(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(result.Created);
            Assert.True(result.Verified);
            Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(parent);
        }
    }

    /// <summary>
    /// A copy kept in the slot of a host's copy of the tree is made there, the slot with it - through a host's agent too,
    /// which starts in the host's copy, a sync withholding the slot - and a later sync of either leaves the other as it
    /// is: the host's copy may be in use, and the copy kept in it is.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyKeptInAHostsCopy_IsMadeInItsSlot_AndEachIsSyncedAlone(bool throughAnAgent)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var hostCopy = SyncKit.CopyPath(temp);
        ISyncTransport Transport() => throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
        var own = HarnessLayout.InSlot(hostCopy, HarnessLayout.LegsDirectoryName, "abc1234");

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, Transport(), hostCopy, new SyncOptions(), cancellationToken)).Verified);
            Assert.False(Directory.Exists(Path.Combine(hostCopy, HarnessLayout.LegsDirectoryName)), "the sync carried the slot");

            await service.SyncAsync(temp.Path, Transport(), own, new SyncOptions(DryRun: true) { Adoptable = false, KeptIn = hostCopy }, cancellationToken);

            Assert.False(Directory.Exists(own), "a dry run made the copy");

            var made = await service.SyncAsync(temp.Path, Transport(), own, new SyncOptions { Adoptable = false, KeptIn = hostCopy }, cancellationToken);

            Assert.True(made.Verified);
            Assert.True(File.Exists(Path.Combine(own, "src", "a.c")));

            File.WriteAllText(Path.Combine(temp.Path, "src", "added-later.c"), "int later;");

            var again = await service.SyncAsync(temp.Path, Transport(), own, new SyncOptions { Adoptable = false, KeptIn = hostCopy }, cancellationToken);

            Assert.True(again.Verified);
            Assert.True(File.Exists(Path.Combine(own, "src", "added-later.c")));
            Assert.False(File.Exists(Path.Combine(hostCopy, "src", "added-later.c")), "a sync of the copy kept in the host's copy synced the host's copy too");

            var shared = await service.SyncAsync(temp.Path, Transport(), hostCopy, new SyncOptions(), cancellationToken);

            Assert.True(shared.Verified);
            Assert.True(File.Exists(Path.Combine(hostCopy, "src", "added-later.c")));
            Assert.True(File.Exists(Path.Combine(own, "src", "a.c")), "the sync of the host's copy removed the copy kept in it");
        }
        finally
        {
            SyncKit.DeleteIfPresent(hostCopy);
        }
    }

    /// <summary>
    /// A directory this tool did not make where a leg's own copy is kept in a host's copy is refused, saying it is on that
    /// host and to move it away there - never the remedy of a leg's copy on this machine, nor --adopt, which takes over no
    /// copy of a leg's own.
    /// </summary>
    [Fact]
    public async Task ADirectoryWhereALegsOwnCopyIsKeptOnAHost_IsRefused_SayingToMoveItAwayThere()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var hostCopy = SyncKit.CopyPath(temp);
        var own = HarnessLayout.InSlot(hostCopy, HarnessLayout.LegsDirectoryName, "abc1234");

        try
        {
            Directory.CreateDirectory(own);
            File.WriteAllText(Path.Combine(own, "notes.txt"), "somebody's");

            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path,
                new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi")),
                own,
                new SyncOptions { Adoptable = false, KeptIn = hostCopy },
                cancellationToken));

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Contains($"It is where a leg's own copy is kept on ssh pi: move it away there. Nothing was changed.", refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("--in-place", refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("--adopt", refused.Message, StringComparison.Ordinal);
            Assert.Equal("somebody's", File.ReadAllText(Path.Combine(own, "notes.txt")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(hostCopy);
        }
    }

    /// <summary>
    /// A copy's git index holds every file the sync carried and the configuration it placed, and nothing
    /// else: a file the tree drops leaves it on the next sync. Written without staging one, a copy's index
    /// named nothing, so every build there fingerprinted no input and each after the first started from
    /// clean, while every guard watching the inputs watched nothing.
    /// </summary>
    [Fact]
    public async Task ACopysIndex_HoldsExactlyWhatTheSyncCarried()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        async Task<IReadOnlyList<string>> IndexedAsync()
            => [.. (await harness.GitClient.ListIndexAsync(copy, cancellationToken)).Select(entry => entry.Path).Order(StringComparer.Ordinal)];

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var indexed = await IndexedAsync();
            Assert.Contains("src/a.c", indexed);
            Assert.Contains("src/b.c", indexed);
            Assert.Contains(".gitignore", indexed);
            Assert.Contains(".harness-config/config.json", indexed);

            // Nothing the copy holds that the sync did not carry: the marker is the harness's own.
            Assert.DoesNotContain($".harness-config/{HarnessLayout.SyncedCopyMarkerName}", indexed);

            File.Delete(Path.Combine(temp.Path, "src", "a.c"));
            await harness.CommitAllAsync(temp.Path, "drop a", cancellationToken);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.DoesNotContain("src/a.c", await IndexedAsync());
            Assert.Contains("src/b.c", await IndexedAsync());
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy made before its index was kept - one whose index names nothing - is put right by the next
    /// sync, even one that carries nothing: the consumer's copies are all such copies, and waiting for a
    /// file to change before a build can keep its directory would leave them rebuilding from clean.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseIndexNamesNothing_IsPutRightByASyncThatCarriesNothing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            // As every copy made before this was: its files there, and its index naming none of them.
            var emptied = await harness.GitClient.RunAsync(copy, ["read-tree", "--empty"], cancellationToken: cancellationToken);
            Assert.True(emptied.Succeeded, emptied.FailureMessage);
            Assert.Empty(await harness.GitClient.ListIndexAsync(copy, cancellationToken));

            var again = await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.Empty(again.Plan.Writes);
            Assert.Contains(
                "src/a.c",
                (await harness.GitClient.ListIndexAsync(copy, cancellationToken)).Select(entry => entry.Path));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy placed inside another repository's work tree is made a repository of its own, and the other
    /// one's index is never written: git found that repository from the copy, so staging what the sync
    /// carried put every file into it, and took out whatever it tracked below the copy.
    /// </summary>
    [Fact]
    public async Task ACopyInsideAnotherRepository_IsARepositoryOfItsOwn_AndTheOtherIndexIsLeftAlone()
    {
        using var temp = new TempDirectory();
        using var outer = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);

        var created = await harness.GitClient.RunAsync(outer.Path, ["init", "--quiet", "."], cancellationToken: cancellationToken);
        Assert.True(created.Succeeded, created.FailureMessage);

        var copy = outer.Combine("hosts", "copy");

        await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

        Assert.Empty(await harness.GitClient.ListIndexAsync(outer.Path, cancellationToken));
        Assert.Equal(string.Empty, (await harness.GitClient.GetLocationAsync(copy, cancellationToken))?.Prefix);
        Assert.Contains(
            "src/a.c",
            (await harness.GitClient.ListIndexAsync(copy, cancellationToken)).Select(entry => entry.Path));
    }

    /// <summary>
    /// A file the sync writes where the copy held a link is a file of the copy like any other - the write
    /// replaced the link - and its index holds it. Taken for one beyond a link, it was left out, and every
    /// build and guard there passed over it until the next sync.
    /// </summary>
    [Fact]
    public async Task AFileWrittenWhereTheCopyHeldALink_IsInItsIndex()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var replaced = Path.Combine(copy, "src", "a.c");
            File.Delete(replaced);

            try
            {
                File.CreateSymbolicLink(replaced, "b.c");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Assert.Skip($"This machine cannot make a link: {ex.Message}");
            }

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.Null(new FileInfo(replaced).LinkTarget);
            Assert.Contains(
                "src/a.c",
                (await harness.GitClient.ListIndexAsync(copy, cancellationToken)).Select(entry => entry.Path));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A sync carries its writes in batches, so the far side is asked once for many files rather than once
    /// for each. Over a connection one asking is one session, and a session costs a connection, an
    /// authentication and whatever the host's login profile does: a file at a time, a consumer's first sync
    /// of a worktree's copy opened 2,446 sessions, ran 1,136 seconds, and outlasted the host's wake.
    /// </summary>
    [Fact]
    public async Task ASyncCarriesItsWritesInBatches_AskingTheFarSideFarFewerTimesThanItHasFiles()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        // More files than one batch may hold, so the grouping itself is exercised rather than assumed.
        var extra = SyncServe.MostFilesInABatch + 20;

        for (var index = 0; index < extra; index++)
        {
            await File.WriteAllTextAsync(
                Path.Combine(temp.Path, "src", $"f{index.ToString("D4", CultureInfo.InvariantCulture)}.c"),
                $"file {index}\n",
                cancellationToken);
        }

        await harness.CommitAllAsync(temp.Path, "many files", cancellationToken);

        try
        {
            var recording = new RecordingTransport(SyncKit.Transport(harness));

            var result = await service.SyncAsync(temp.Path, recording, copy, new SyncOptions(), cancellationToken);

            Assert.True(result.Verified);
            Assert.True(recording.Written.Count > extra, $"only {recording.Written.Count} files were written");

            // Nothing of the plan crosses on its own: a file at a time is the cost this exists to avoid, and
            // a batch that merely wrapped single writes would satisfy any bound on how many batches there
            // are. The one write outside a batch is the configuration, placed on its own after the transfer
            // so that a copy which failed part way never looks like one a leg could run in.
            Assert.Equal(1, recording.SingleWrites);

            // And the batches are as few as the bounds allow, not merely fewer than the files: sessions grow
            // with the tree's size divided by a batch, which is what makes a first sync finish.
            Assert.InRange(recording.Batches, 1, (recording.Written.Count / SyncServe.MostFilesInABatch) + 2);

            // No file is lost to the grouping, and the count bound is the one that fired here.
            Assert.True(File.Exists(Path.Combine(copy, "src", "f0000.c")));
            Assert.True(File.Exists(Path.Combine(copy, "src", $"f{(extra - 1).ToString("D4", CultureInfo.InvariantCulture)}.c")));
            Assert.Equal(recording.Written.Count, recording.Written.Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy made from a reading of the tree is the tree as it was read: a file edited and put back since is carried
    /// as it was read, one added since is not carried, the configuration placed is the one read whatever the file holds
    /// by then, and the copy is verified against the reading. So a run's hosts test the tree the run began with,
    /// whatever passed through the tree and left it again before their syncs came round.
    /// </summary>
    [Fact]
    public async Task ACopyMadeFromAReading_IsTheTreeAsItWasRead_WhateverPassedThroughItAndLeftItSince()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var configuration = Path.Combine(temp.Path, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var configured = await File.ReadAllBytesAsync(configuration, cancellationToken);

        try
        {
            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);

            // A mutant, gone again before the sync comes round; a file the tree did not have when it was read; and the
            // configuration half saved.
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "mutant\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "a\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "new\n", cancellationToken);
            await File.WriteAllTextAsync(configuration, "{ \"half", cancellationToken);

            var result = await service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(result.Verified);
            Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(copy, "src", "a.c"), cancellationToken));
            Assert.False(File.Exists(Path.Combine(copy, "src", "c.c")));
            Assert.Equal(
                configured,
                await File.ReadAllBytesAsync(Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName), cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A file larger than a piece, edited while it crosses a piece at a time - to the same size, after its first piece was
    /// read as the tree was - stops the sync as a tree that moved, naming it: the copy is not given a file made of two
    /// editions, nothing is put at its path, and what was sent of it is removed where it was kept aside. Only the whole of
    /// it, hashed as its pieces are read, tells: each piece read is a piece of the file as it stood when read.
    /// </summary>
    [Fact]
    public async Task AFileLargerThanAPieceThatChangesWhileItCrosses_StopsTheSync_AndLeavesNothingAside()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var big = Path.Combine(temp.Path, "src", "big.bin");

        // The one file larger than a piece is the one under test: init leaves 'README.md', '.gitignore' and the seeded
        // anchor registries under '.plans' more bytes than a piece of 4 each, which would carry each in a request of its
        // own before the file under test was reached. Made no larger than a piece - the sync carries bytes only, parsing
        // none of them - everything else crosses in one batch and only 'big.bin' is carried a piece at a time.
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "README.md"), "r\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".gitignore"), "b\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, AnchorSettings.DefaultPendingAnchorsPath), "p\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, AnchorSettings.DefaultDoneAnchorsPath), "d\n", cancellationToken);

        await File.WriteAllTextAsync(big, "abcdefghij", cancellationToken);

        var transport = new RecordingTransport(SyncKit.AgentHere(harness, pieceBytes: 4))
        {
            AfterPiece = (path, offset) =>
            {
                if (path == "src/big.bin" && offset == 0)
                {
                    File.WriteAllText(big, "abcdXXXXij");
                }
            },
        };

        try
        {
            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);
            var moved = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(reading, transport, copy, new SyncOptions(), cancellationToken));

            Assert.Equal((LegExit.InputsMoved, SyncKit.Moved(HostId.Ssh("vps"), "src/big.bin", "changed", copy)), (moved.ExitCode, moved.Message));
            Assert.Equal([("src/big.bin", 0L, 4), ("src/big.bin", 4L, 4), ("src/big.bin", 8L, 2)], transport.PiecesSent);
            Assert.Empty(transport.Placed);
            Assert.Equal(["src/big.bin"], transport.Dropped);
            Assert.False(File.Exists(Path.Combine(copy, "src", "big.bin")), "a file made of two editions was put in place");
            Assert.False(Directory.Exists(Path.Combine(copy, LocalSyncTransport.PiecesDirectory)), "what was sent of it was left aside");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A file to be carried that no longer holds what was read of it - edited, even to the same size, or removed, or
    /// made a directory, since - stops the sync at the first, as a tree that moved, naming it: the copy cannot be the
    /// tree that was read, so it is neither made a repository nor given its configuration as though it were. One the
    /// copy already holds as it was read is not carried, so a later edit to it moves nothing.
    /// </summary>
    [Fact]
    public async Task AFileThatNoLongerHoldsWhatWasRead_StopsTheSync_NamingIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var a = Path.Combine(temp.Path, "src", "a.c");
        var b = Path.Combine(temp.Path, "src", "b.c");

        Task<SyncResult> SyncAsync(SyncSource reading)
            => service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

        string Said(string path, string what) => SyncKit.Moved(HostId.Local, path, what, copy);

        try
        {
            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);

            // An edit of the same size, as a flipped operator is: its size alone would not tell it.
            await File.WriteAllTextAsync(a, "A\n", cancellationToken);
            File.Delete(b);

            var changed = await Assert.ThrowsAsync<HarnessException>(() => SyncAsync(reading));

            Assert.Equal(LegExit.InputsMoved, changed.ExitCode);
            Assert.Equal(Said("src/a.c", "changed"), changed.Message);
            Assert.False(Directory.Exists(Path.Combine(copy, ".git")));
            Assert.False(File.Exists(Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName)));
            Assert.Equal(CopyMark.Unfinished, await SyncKit.Transport(harness).ReadMarkAsync(copy, cancellationToken));

            await File.WriteAllTextAsync(a, "a\n", cancellationToken);
            Assert.Equal(Said("src/b.c", "was removed"), (await Assert.ThrowsAsync<HarnessException>(() => SyncAsync(reading))).Message);

            Directory.CreateDirectory(b);
            Assert.Equal(Said("src/b.c", "was removed"), (await Assert.ThrowsAsync<HarnessException>(() => SyncAsync(reading))).Message);

            // Made the tree as it was read once the tree holds it again; then a file the copy holds as it was read, edited,
            // moves nothing.
            Directory.Delete(b);
            await File.WriteAllTextAsync(b, "b\n", cancellationToken);
            Assert.True((await SyncAsync(reading)).Verified);
            Assert.Equal(CopyMark.Complete, await SyncKit.Transport(harness).ReadMarkAsync(copy, cancellationToken));

            await File.WriteAllTextAsync(a, "A\n", cancellationToken);
            Assert.True((await SyncAsync(reading)).Verified);
            Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(copy, "src", "a.c"), cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A move found part way leaves what was already carried, drops the batch then being gathered, carries nothing
    /// after it and deletes nothing: the copy is left part made, as the failure says, for the next sync of a settled
    /// tree to put right from what the copy holds.
    /// </summary>
    [Fact]
    public async Task AMoveFoundPartWay_LeavesWhatWasCarried_AndCarriesAndDeletesNothingMore()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        string Numbered(int index) => Path.Combine("src", $"f{index.ToString("D4", CultureInfo.InvariantCulture)}.c");

        try
        {
            // A copy holding a file the tree then drops, which the sync would delete, among enough others that the
            // deletion is well inside the bound.
            for (var index = 0; index < 5; index++)
            {
                await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", $"e{index}.c"), $"kept {index}\n", cancellationToken);
            }

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
            File.Delete(Path.Combine(temp.Path, "src", "b.c"));

            // More files than a batch holds ahead of the one that moves, and one after it.
            for (var index = 0; index < SyncServe.MostFilesInABatch + 20; index++)
            {
                await File.WriteAllTextAsync(Path.Combine(temp.Path, Numbered(index)), $"file {index}\n", cancellationToken);
            }

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "m.c"), "m\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "z.c"), "z\n", cancellationToken);

            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "m.c"), "M\n", cancellationToken);

            var stopped = await Assert.ThrowsAsync<HarnessException>(
                () => service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(LegExit.InputsMoved, stopped.ExitCode);
            Assert.Contains("'src/m.c' changed", stopped.Message, StringComparison.Ordinal);

            Assert.True(File.Exists(Path.Combine(copy, Numbered(0))));
            Assert.False(File.Exists(Path.Combine(copy, Numbered(SyncServe.MostFilesInABatch + 19))));
            Assert.False(File.Exists(Path.Combine(copy, "src", "z.c")));
            Assert.True(File.Exists(Path.Combine(copy, "src", "b.c")));

            // Marked as the part-made copy it is, though the sync before had finished it: a run on what is staged there,
            // or a carry into it, is refused until a sync finishes it again.
            Assert.Equal(CopyMark.Unfinished, await SyncKit.Transport(harness).ReadMarkAsync(copy, cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A sync made from a reading decides what it may delete by the configuration read, not the file as it stands by
    /// then: an entry taken out of sync.neverTransfer since does not expose what it protected on the host, which a
    /// sync deciding by the file deleted before anything noticed the tree had moved.
    /// </summary>
    [Fact]
    public async Task ASyncFromAReading_DecidesByTheConfigurationRead_NotTheFileAsItStandsByThen()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        harness.WriteConfig(temp.Path, new HarnessConfig { Sync = new SyncConfig { NeverTransfer = ["build", "keep"] } });

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            // The host's own, which the tree never has.
            Directory.CreateDirectory(Path.Combine(copy, "keep"));
            await File.WriteAllTextAsync(Path.Combine(copy, "keep", "warm.bin"), "warm\n", cancellationToken);

            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);
            harness.WriteConfig(temp.Path, new HarnessConfig());

            Assert.True((await service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);
            Assert.True(File.Exists(Path.Combine(copy, "keep", "warm.bin")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A reading holds what a sync carries and nothing git ignores: what a build left in the tree is no part of it, so
    /// it is never carried to a host as the tree.
    /// </summary>
    [Fact]
    public async Task AReading_HoldsWhatASyncCarries_AndNothingTheTreeIgnores()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);

        await File.AppendAllTextAsync(Path.Combine(temp.Path, ".gitignore"), "out/\n", cancellationToken);
        Directory.CreateDirectory(Path.Combine(temp.Path, "out"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "out", "x.o"), "object\n", cancellationToken);

        var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);

        Assert.Contains("src/a.c", reading.Files.Entries.Keys);
        Assert.DoesNotContain("out/x.o", reading.Files.Entries.Keys);
    }

    /// <summary>
    /// A file listed in the tree and gone when it is opened, while the tree is read - itself, or with the directory it
    /// was in - is a tree that moved, said so: raised raw, it read as a defect in this tool.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileGoneBetweenBeingListedAndOpened_IsATreeThatMovedWhileItWasRead(bool withItsDirectory)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var service = SyncKit.Service(harness, fileSystem: new GoneWhenOpened(harness.FileSystem, Path.Combine(temp.Path, "src", "a.c"), withItsDirectory));

        var moved = await Assert.ThrowsAsync<HarnessException>(() => service.ReadSourceAsync(temp.Path, cancellationToken));

        Assert.Equal(LegExit.InputsMoved, moved.ExitCode);
        Assert.Contains("changed while it was read", moved.Message, StringComparison.Ordinal);
        Assert.Contains("a.c", moved.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory that is no tree of its own is read and carried as a tree's files are: by content, a file the copy
    /// holds as it was read never rewritten, one changed written, and one the reading has none of deleted with the
    /// directory it leaves empty - and never a repository's own .git. A directory named build is carried as any other:
    /// only a tree's configuration withholds one. The copy is given no marker and no repository of its own.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatIsNoTree_IsCarriedByContent_ButForARepositorysOwnGit()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("deps", "json-src");
        var copy = temp.Combine("worker", ".harness-config", "deps", "json");

        temp.WriteFile(Path.Combine("deps", "json-src", "CMakeLists.txt"), "project(json)\n");
        temp.WriteFile(Path.Combine("deps", "json-src", "build", "cmake", "config.cmake"), "set(X 1)\n");
        temp.WriteFile(Path.Combine("deps", "json-src", "include", "json.hpp"), "#pragma once\n");
        temp.WriteFile(Path.Combine("deps", "json-src", ".git", "HEAD"), "ref: refs/heads/main\n");

        var reading = await service.ReadDirectoryAsync(source, cancellationToken);

        Assert.Equal(source, reading.Root);
        Assert.Equal(["CMakeLists.txt", "build/cmake/config.cmake", "include/json.hpp"], reading.Paths);

        await service.SyncDirectoryAsync(reading, SyncKit.Transport(harness), copy, cancellationToken);

        Assert.Equal("project(json)\n", File.ReadAllText(Path.Combine(copy, "CMakeLists.txt")));
        Assert.Equal("set(X 1)\n", File.ReadAllText(Path.Combine(copy, "build", "cmake", "config.cmake")));
        Assert.Equal(["CMakeLists.txt", "build", "include"], Directory.EnumerateFileSystemEntries(copy).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // Synced again from a later reading.
        var kept = Path.Combine(copy, "CMakeLists.txt");
        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        File.SetLastWriteTimeUtc(kept, written);
        File.WriteAllText(Path.Combine(source, "include", "json.hpp"), "#pragma once\n#define JSON 2\n");
        Directory.Delete(Path.Combine(source, "build"), recursive: true);
        File.WriteAllText(Path.Combine(copy, "stray.txt"), "nobody's");

        await service.SyncDirectoryAsync(await service.ReadDirectoryAsync(source, cancellationToken), SyncKit.Transport(harness), copy, cancellationToken);

        Assert.Equal(written, File.GetLastWriteTimeUtc(kept));
        Assert.Equal("#pragma once\n#define JSON 2\n", File.ReadAllText(Path.Combine(copy, "include", "json.hpp")));
        Assert.Equal(["CMakeLists.txt", "include"], Directory.EnumerateFileSystemEntries(copy).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A file of such a directory that no longer holds what was read of it stops its sync, naming it, as a tree that
    /// moved stops a tree's; a file gone as the directory is read is a directory that moved; and a directory that is
    /// gone is never read as an empty one, which every copy made of it would be emptied to match.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatMovedSinceItWasRead_StopsItsSync_AndOneThatIsGoneIsNotReadAsEmpty()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("deps", "json-src");
        var copy = temp.Combine("worker", ".harness-config", "deps", "json");
        var file = temp.WriteFile(Path.Combine("deps", "json-src", "CMakeLists.txt"), "project(json)\n");

        var reading = await service.ReadDirectoryAsync(source, cancellationToken);

        // An edit of the same size: its size alone would not tell it.
        File.WriteAllText(file, "project(JSON)\n");

        var moved = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, SyncKit.Transport(harness), copy, cancellationToken));

        Assert.Equal(LegExit.InputsMoved, moved.ExitCode);
        Assert.Equal(
            $"{HostId.Local}: 'CMakeLists.txt' changed after '{source}' was read for this command, before it was carried to '{copy}', so "
            + "that copy cannot be made what was read. It is left part made, until it is synced again. Let it settle, then run again.",
            moved.Message);

        var opened = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness, fileSystem: new GoneWhenOpened(harness.FileSystem, file)).ReadDirectoryAsync(source, cancellationToken));

        Assert.Equal(LegExit.InputsMoved, opened.ExitCode);
        Assert.Contains("changed while it was read", opened.Message, StringComparison.Ordinal);

        Directory.Delete(source, recursive: true);

        var gone = await Assert.ThrowsAsync<HarnessException>(() => service.ReadDirectoryAsync(source, cancellationToken));

        Assert.Equal(LegExit.InputsMoved, gone.ExitCode);
        Assert.Equal($"'{source}' is no longer there to be read. Let it settle, then run again.", gone.Message);
    }

    /// <summary>
    /// A copy of such a directory that does not hold what was read, once its sync has written it, fails the sync, as
    /// a tree's copy does - saying the directory it was to be a copy of, which is no tree.
    /// </summary>
    [Fact]
    public async Task ACopyOfADirectoryThatDoesNotHoldWhatWasRead_FailsItsSync()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("deps", "json-src");
        var copy = temp.Combine("worker", ".harness-config", "deps", "json");

        temp.WriteFile(Path.Combine("deps", "json-src", "CMakeLists.txt"), "project(json)\n");
        temp.WriteFile(Path.Combine("deps", "json-src", "include", "json.hpp"), "#pragma once\n");

        var reading = await service.ReadDirectoryAsync(source, cancellationToken);

        // Everything the real transport does, except that the reading its verification compares comes back a file short.
        var transport = new RecordingTransport(SyncKit.Transport(harness), losesAFileWhenVerifying: true);

        var unmatched = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, transport, copy, cancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, unmatched.ExitCode);
        Assert.Equal(
            $"The copy at '{copy}' on {HostId.Local} does not match what was read of '{source}' after the sync: 1 file(s) still differ: "
            + "CMakeLists.txt. Nothing should be run against it.",
            unmatched.Message);
    }

    /// <summary>
    /// The sync command reads its tree once, for every host, so two hosts' copies are never two moments of a tree that
    /// moved in between: a file that changed once the first host's copy was made fails the second's sync, as the
    /// command's own failure, naming the host, the file and the copy, after what it did for the first.
    /// </summary>
    [Fact]
    public async Task TheSyncCommand_ReadsTheTreeOnceForEveryHost_AndFailsWhereItMovedBetweenThem()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pi"] = SyncKit.CopyPath(temp),
            ["pj"] = SyncKit.CopyPath(temp),
        };

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Ssh =
                {
                    ["pi"] = new SshHostConfig { RepositoryPath = copies["pi"] },
                    ["pj"] = new SshHostConfig { RepositoryPath = copies["pj"] },
                },
            },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64"), ["risc"] = HostDoubles.Leg("linux", "riscv64") },
        };

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport
            {
                Host = host,
                Os = "linux",
                Processor = host.Name == "pi" ? "arm64" : "riscv64",
                Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
            });

        // The file changes as the second host's sync begins, once the first host's copy is made.
        var reached = new List<HostId>();
        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call =>
        {
            var host = call.Arg<HostReport>().Host;
            reached.Add(host);

            if (reached.Count == 2)
            {
                File.WriteAllText(Path.Combine(temp.Path, "src", "a.c"), "A\n");
            }

            return new RecordingTransport(SyncKit.Transport(harness), reports: host);
        });

        var service = SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), inspector: inspector, transports: transports);

        try
        {
            var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

            Assert.Equal(2, reached.Count);
            Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
            Assert.Equal(SyncKit.Moved(reached[1], "src/a.c", "changed", copies[reached[1].Name]), outcome.Message);
            Assert.Contains($"{reached[0]}: {copies[reached[0].Name]}", outcome.Details ?? []);

            // What was packed of the tree's history for the first host's copy went with the command's reading of the tree.
            Assert.NotNull(await harness.GitClient.ResolveCommitAsync(copies[reached[0].Name], "HEAD", cancellationToken));
            Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(temp.Path, ".git"), "dssharness-history-*"));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// The sync command writes a host's copy where the host's item keeps this machine's copies - the REPOSITORY_PATH it
    /// sets - never where config.json's repositoryPath says, which the item was written to replace: a sync there would fill
    /// a directory its user keeps for something else. Where the item cannot be read, nothing is written anywhere.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSyncCommand_WritesWhereTheHostsItemKeepsItsCopies_NeverWhereConfigJsonSays(bool readable)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var mine = SyncKit.CopyPath(temp);
        var declared = SyncKit.CopyPath(temp);

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = declared } } },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64") },
        };

        var secrets = Substitute.For<Core.Secrets.IHostSecretsStore>();
        secrets.ReadFacts(Arg.Any<HarnessLayout>(), HostId.Ssh("pi")).Returns(readable
            ? new Core.Secrets.ItemFacts { File = ".harness-config/sshItems/pi/.env", Present = true, RepositoryPath = mine }
            : new Core.Secrets.ItemFacts { File = ".harness-config/sshItems/pi/.env", Present = true, Problem = "other users can change '.harness-config/sshItems/pi/.env'" });

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport
            {
                Host = host,
                Os = "linux",
                Processor = "arm64",
                Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
            });

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call => new RecordingTransport(SyncKit.Transport(harness), reports: call.Arg<HostReport>().Host));

        var service = SyncKit.Service(
            harness,
            loader: HostDoubles.Loader(config, temp.Path, temp.Path, items: Core.Secrets.HostItems.Reading(secrets, new HarnessLayout(temp.Path, temp.Path))),
            inspector: inspector,
            transports: transports);

        try
        {
            if (!readable)
            {
                var unknown = await Assert.ThrowsAsync<HarnessException>(() => service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken));

                Assert.Equal(HarnessExit.HostUnavailable, unknown.ExitCode);
                Assert.Equal(
                    "Where host ssh pi keeps its copies for this machine is not known, since its item cannot be read: "
                        + "other users can change '.harness-config/sshItems/pi/.env'.",
                    unknown.Message);
                Assert.False(Directory.Exists(mine), "the sync wrote a copy where nothing says the host keeps one");
            }
            else
            {
                var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

                Assert.Equal(HarnessExit.Success, outcome.ExitCode);
                Assert.Contains($"ssh pi: {mine}", outcome.Details ?? []);
                Assert.True(File.Exists(Path.Combine(mine, "src", "a.c")));
            }

            Assert.False(Directory.Exists(declared), "the sync wrote where config.json's repositoryPath says, past the host's item");
        }
        finally
        {
            SyncKit.DeleteIfPresent(mine);
            SyncKit.DeleteIfPresent(declared);
        }
    }

    /// <summary>
    /// The real file system, save that one file, listed as ever, is gone when it is opened - or, where
    /// <paramref name="withItsDirectory"/>, the directory it was in is, which is raised as no kind of the other.
    /// </summary>
    private sealed class GoneWhenOpened(Core.FileSystem.IFileSystem inner, string gone, bool withItsDirectory = false) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(gone), StringComparison.OrdinalIgnoreCase) ? base.OpenRead(path)
                : withItsDirectory ? throw new DirectoryNotFoundException($"Could not find a part of the path '{path}'.")
                : throw new FileNotFoundException($"Could not find file '{path}'.", path);
    }

    [Fact]
    public async Task ASecondSync_WritesOnlyWhatChanged_AndLeavesTheRestUntouched()
    {
        // An unchanged file that is rewritten gets a new modification time, and an incremental
        // build decides what is stale by ordering timestamps.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var untouched = Path.Combine(copy, "src", "b.c");
            var before = File.GetLastWriteTimeUtc(untouched);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "changed\n", cancellationToken);

            var second = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.Equal("src/a.c", Assert.Single(second.Plan.Writes).Path);
            Assert.Equal(before, File.GetLastWriteTimeUtc(untouched));
            Assert.Equal("changed\n", await File.ReadAllTextAsync(Path.Combine(copy, "src", "a.c"), cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    [Fact]
    public async Task AFileDeletedFromTheSource_IsDeletedFromTheCopy()
    {
        // A copy that only ever gains files is not a copy: a deleted source keeps compiling and a
        // deleted test keeps running, and the leg's verdict describes a tree that no longer exists.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
            Assert.True(File.Exists(Path.Combine(copy, "src", "b.c")));

            File.Delete(Path.Combine(temp.Path, "src", "b.c"));

            var second = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.Equal("src/b.c", Assert.Single(second.Plan.Deletes));
            Assert.False(File.Exists(Path.Combine(copy, "src", "b.c")));
            Assert.True(second.Verified);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    [Fact]
    public async Task ABuildDirectoryInTheCopy_SurvivesASync()
    {
        // The never-transfer floor is also a never-delete floor. Without it the first sync after a
        // build deletes the build, and no incremental build on a host is ever possible.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var artefact = Path.Combine(copy, "build", "x86_64-gcc-debug", "main.o");
            Directory.CreateDirectory(Path.GetDirectoryName(artefact)!);
            await File.WriteAllTextAsync(artefact, "object\n", cancellationToken);

            var second = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.Empty(second.Plan.Deletes);
            Assert.True(File.Exists(artefact), "The build directory was deleted from the copy.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The refusal has to answer the question its reader asks next, which is what taking the
    /// directory over would cost. Before, it could not: the refusal came before any manifest was
    /// built, so nothing had worked out what was in there.
    /// </summary>
    [Fact]
    public async Task ADirectoryTheHarnessDidNotCreate_IsRefused_NamingWhatAdoptingWouldCost()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            // A checkout somebody made by hand: one file the source never had, and one the source
            // has too, holding an edit nobody committed.
            Directory.CreateDirectory(Path.Combine(copy, "src"));
            await File.WriteAllTextAsync(Path.Combine(copy, "stray.txt"), "x\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "a.c"), "edited and never committed\n", cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);

            // The edit is named as an overwrite, which is the half that reads like an ordinary write
            // everywhere else, and the stray file as a deletion.
            Assert.Contains("overwrite src/a.c", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("delete    stray.txt", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("--adopt", refusal.Message, StringComparison.Ordinal);

            // Refused means refused: nothing there was touched.
            Assert.True(File.Exists(Path.Combine(copy, "stray.txt")));
            Assert.Equal(
                "edited and never committed\n",
                await File.ReadAllTextAsync(Path.Combine(copy, "src", "a.c"), cancellationToken),
                StringComparer.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Taking it over is one flag. What survives is what <c>sync.neverTransfer</c> names — <c>build</c>
    /// by default — and not, as this test once claimed, whatever git ignores on that host: the ignore
    /// list is read from this tree by listing the ignored files that exist <em>here</em>, so a
    /// directory only the host has is ignored by nothing this side can see.
    /// </summary>
    [Fact]
    public async Task ADirectoryTheHarnessDidNotCreate_IsTakenOverBy_Adopt_KeepingWhatNeverTransferNames()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            // A checkout of the same repository, as somebody would really have made it: the same
            // files, one of them stale, one stray file, and a warm build tree.
            Directory.CreateDirectory(Path.Combine(copy, "src"));
            Directory.CreateDirectory(Path.Combine(copy, "build"));
            await File.WriteAllTextAsync(Path.Combine(copy, ".gitignore"), "build/\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "a.c"), "stale\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "b.c"), "b\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "stray.txt"), "x\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "build", "warm.o"), "object\n", cancellationToken);

            var result = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken);

            Assert.True(result.Verified);

            Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(copy, "src", "a.c"), cancellationToken), StringComparer.Ordinal);
            Assert.False(File.Exists(Path.Combine(copy, "stray.txt")));

            // sync.neverTransfer names build, so the hours of output in it are still there.
            Assert.True(File.Exists(Path.Combine(copy, "build", "warm.o")));

            // Adopted for good: a second sync no longer has anything to refuse.
            var again = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(again.Plan.IsUpToDate);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// One sync reaches every host, so saying yes once must not say yes everywhere. A host nobody
    /// named is refused exactly as it would have been without the flag.
    /// </summary>
    [Theory]
    [InlineData("local", true)]
    [InlineData("LOCAL", true)]
    [InlineData("vps", false)]
    [InlineData("ssh vps", false)]
    public void Adopt_NamesTheHostsItTakesOver_AndNoOthers(string named, bool adopted)
        => Assert.Equal(adopted, new SyncOptions(Adopt: [named]).Adopts(HostId.Local));

    [Fact]
    public void Adopt_NamingNobody_TakesOverNothing()
        => Assert.False(new SyncOptions().Adopts(HostId.Local));

    /// <summary>
    /// hosts.wsl and hosts.ssh are separate maps and nothing stops the same key in both, so a bare
    /// name can answer to two machines. Taking over the one somebody did not mean deletes what it
    /// holds, and that is the blanket permission naming hosts exists to end — let back in through
    /// the convenience of a short name.
    /// </summary>
    [Fact]
    public void Adopt_RefusesABareNameTwoHostsAnswerTo_AndNamesBothSpellings()
    {
        var declared = new[] { HostId.Wsl("dev"), HostId.Ssh("dev") };

        var refusal = Assert.Throws<HarnessException>(
            () => new SyncOptions(Adopt: ["dev"]).RefuseWhenNamingNoOneHost(declared));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("wsl dev", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("ssh dev", refusal.Message, StringComparison.Ordinal);

        // Spelled in full it is never ambiguous, and takes only the one it names.
        var whole = new SyncOptions(Adopt: ["wsl dev"]);
        whole.RefuseWhenNamingNoOneHost(declared);

        Assert.True(whole.Adopts(HostId.Wsl("dev")));
        Assert.False(whole.Adopts(HostId.Ssh("dev")));
    }

    /// <summary>
    /// A name no host answers to is a typo, and a typo nobody is told about is learned when the host
    /// somebody meant to take over is refused instead — or never, if it was already a copy.
    /// </summary>
    [Fact]
    public void Adopt_RefusesANameNoHostAnswersTo_AndSaysWhichHostsThereAre()
    {
        var refusal = Assert.Throws<HarnessException>(
            () => new SyncOptions(Adopt: ["vsp"]).RefuseWhenNamingNoOneHost([HostId.Ssh("vps")]));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("'vsp'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("ssh vps", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host that was not named is still refused, and the refusal names the flag that would take
    /// that host in particular rather than a flag that would take every one of them.
    /// </summary>
    [Fact]
    public async Task ADirectoryOnAHostNobodyNamed_IsStillRefused_AndTheRefusalNamesThatHost()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(copy);
            await File.WriteAllTextAsync(Path.Combine(copy, "theirs.txt"), "x\n", cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["some-other-host"]), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("--adopt \"local\"", refusal.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(copy, "theirs.txt")));

            // Nothing was ever started on this directory, so there is nothing to finish. Told
            // otherwise, somebody goes looking for the run that began deleting it.
            Assert.Contains("Taking it over is", refusal.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Finishing it", refusal.Message, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A takeover that stopped part way is neither the checkout somebody had nor a copy of this
    /// tree. Marked complete it would be taken for this tool's own, and the next ordinary build or
    /// test — which never carries an adopt list — would delete the rest with nobody asked. So it
    /// still needs somebody to say go ahead, and the refusal says the earlier run already removed
    /// things the list below cannot show.
    /// </summary>
    [Fact]
    public async Task AnAdoptionThatStoppedPartWay_StillNeedsSayingSoAgain()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            // Exactly what a run leaves behind when it marks the takeover and then dies part way:
            // some of this tree already written, some of theirs still there.
            Directory.CreateDirectory(Path.Combine(copy, HarnessLayout.DirectoryName));
            Directory.CreateDirectory(Path.Combine(copy, "src"));
            await File.WriteAllTextAsync(Path.Combine(copy, ".gitignore"), "build/\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "a.c"), "a\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "b.c"), "b\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "theirs.txt"), "x\n", cancellationToken);
            await File.WriteAllTextAsync(
                Marker(copy),
                "{ \"CreatedUtc\": \"2026-01-01T00:00:00.0000000+00:00\", \"CreatedBy\": \"somewhere\", "
                + "\"Adopted\": true, \"Completed\": false }",
                cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("stopped before it finished", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("is not in the list below", refusal.Message, StringComparison.Ordinal);

            // Only something that was started can be finished, and only this state was.
            Assert.Contains("Finishing it is", refusal.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(copy, "theirs.txt")));

            // Said again, it finishes, and is a copy from then on.
            var finished = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken);

            Assert.True(finished.Verified);
            Assert.Contains("\"Completed\": true", await File.ReadAllTextAsync(Marker(copy), cancellationToken), StringComparison.Ordinal);
            Assert.Contains("\"Adopted\": true", await File.ReadAllTextAsync(Marker(copy), cancellationToken), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A link sits in no manifest — the walk refuses to follow one — so a file written at its name
    /// replaces it and reads as an ordinary write, and everything behind a linked directory is
    /// outside every list a plan can build. Somebody deciding whether to hand this tool a directory
    /// has no other way to see them.
    /// </summary>
    [Fact]
    public async Task ALinkInTheCopy_IsNamedInWhatAdoptingWouldCost_BecauseNoPlanCanSpeakForIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var elsewhere = Path.Combine(temp.Path, "..", "elsewhere-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            Directory.CreateDirectory(copy);
            Directory.CreateDirectory(elsewhere);
            await File.WriteAllTextAsync(Path.Combine(elsewhere, "theirs.txt"), "x\n", cancellationToken);

            if (!TryLink(Path.Combine(copy, "data"), elsewhere))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Contains("through   data", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("a link", refusal.Message, StringComparison.Ordinal);

            // And what it points at is untouched, because a refusal changed nothing.
            Assert.True(File.Exists(Path.Combine(elsewhere, "theirs.txt")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(elsewhere);
        }
    }

    /// <summary>
    /// The bound fires before anything is taken over, so its remedy has to be the one that applies:
    /// check the directory, not the source tree the reader never doubted.
    /// </summary>
    [Fact]
    public async Task TheDeletionBound_TellsAnAdopterToCheckTheDirectory_NotTheSource()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(Path.Combine(copy, "other-project"));

            for (var file = 0; file < 8; file++)
            {
                await File.WriteAllTextAsync(
                    Path.Combine(copy, "other-project", $"work-{file}.txt"),
                    "theirs\n",
                    cancellationToken);
            }

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken));

            Assert.Contains("directory you meant to take over", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("repositoryPath", refusal.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("source tree is the one", refusal.Message, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Afterwards a taken-over directory and one the tool made itself are the same directory, and
    /// only one of them deleted somebody's files. The marker is the only place that can still say so.
    /// </summary>
    [Fact]
    public async Task TheMarker_RecordsWhetherTheCopyWasTakenOver_OrMade()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var made = SyncKit.CopyPath(temp);
        var taken = SyncKit.CopyPath(temp);

        try
        {
            _ = await service.SyncAsync(temp.Path, SyncKit.Transport(harness), made, new SyncOptions(), cancellationToken);

            // A checkout of the same repository with one stray file, so the deletion bound — which
            // this test is not about — has nothing to say.
            Directory.CreateDirectory(Path.Combine(taken, "src"));
            await File.WriteAllTextAsync(Path.Combine(taken, ".gitignore"), "build/\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(taken, "src", "a.c"), "a\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(taken, "src", "b.c"), "b\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(taken, "theirs.txt"), "x\n", cancellationToken);

            _ = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), taken, new SyncOptions(Adopt: ["local"]), cancellationToken);

            var madeMarker = await File.ReadAllTextAsync(Marker(made), cancellationToken);
            var takenMarker = await File.ReadAllTextAsync(Marker(taken), cancellationToken);

            Assert.Contains("\"Adopted\": false", madeMarker, StringComparison.Ordinal);
            Assert.Contains("\"Adopted\": true", takenMarker, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(made);
            SyncKit.DeleteIfPresent(taken);
        }
    }

    private static string Marker(string root)
        => Path.Combine(root, HarnessLayout.DirectoryName, "synced-copy.json");

    /// <summary>
    /// The correction to what this feature once promised. Ignored paths are listed from the source by
    /// asking git which ignored files exist <em>there</em>, so a directory only the host has is
    /// protected by nothing and is deleted like any other file. It has to appear in the list a reader
    /// decides on, and the remedy — naming it in <c>sync.neverTransfer</c> — has to be in the refusal.
    /// </summary>
    [Fact]
    public async Task ADirectoryOnlyTheCopyHas_IsDeletedByAnAdoption_EvenWhenItsNameIsIgnoredHere()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            // 'packages/' is ignored by the source's .gitignore, and the source has no such directory,
            // so git lists nothing for it and nothing here knows to withhold it.
            await File.AppendAllTextAsync(Path.Combine(temp.Path, ".gitignore"), "packages/\n", cancellationToken);
            await harness.CommitAllAsync(temp.Path, "ignore packages", cancellationToken);

            Directory.CreateDirectory(Path.Combine(copy, "packages"));
            await File.WriteAllTextAsync(Path.Combine(copy, "packages", "warm.bin"), "hours\n", cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            // Named as a deletion rather than quietly promised as safe, and the remedy named with it.
            Assert.Contains("delete    packages/warm.bin", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("sync.neverTransfer", refusal.Message, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory that exists and carries no marker is what a mistyped <c>repositoryPath</c> produces,
    /// which is the case the deletion bound was written for. Adopting must not be a way around it.
    /// </summary>
    [Fact]
    public async Task AnAdoptionThatWouldEmptyTheDirectory_IsStillRefusedByTheDeletionBound()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            // What a home directory looks like when repositoryPath was meant to name a checkout
            // underneath it: nothing of the source, everything of somebody's.
            Directory.CreateDirectory(Path.Combine(copy, "other-project"));

            for (var file = 0; file < 8; file++)
            {
                await File.WriteAllTextAsync(
                    Path.Combine(copy, "other-project", $"work-{file}.txt"),
                    "theirs\n",
                    cancellationToken);
            }

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("maxDeleteFraction", refusal.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(copy, "other-project", "work-0.txt")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Somebody who reads <c>--adopt</c> in the help and types it straight away never sees a refusal,
    /// and everything naming what taking a directory over costs used to live inside one.
    /// </summary>
    [Fact]
    public async Task Adopting_SaysWhatItIsAboutToCost_EvenWhenNoRefusalEverRan()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(Path.Combine(copy, "src"));
            await File.WriteAllTextAsync(Path.Combine(copy, ".gitignore"), "build/\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "a.c"), "months of uncommitted work\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "b.c"), "b\n", cancellationToken);

            _ = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken);

            var said = harness.StandardError.ToString();

            Assert.Contains("adopting", said, StringComparison.Ordinal);
            Assert.Contains("overwrite src/a.c", said, StringComparison.Ordinal);
            Assert.Contains("config.json", said, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A preview of a directory the harness did not create shows the plan that taking it over would carry
    /// out, and the flag that would do it, and changes nothing: refusing to show it, it hid the list the
    /// refusal sends a reader to. Whether the sync would be refused is said by the code the command exits
    /// with, as a sync would exit.
    /// </summary>
    [Fact]
    public async Task ADryRun_ShowsWhatAdoptingWouldDo_RatherThanRefusingToSay()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(copy);
            await File.WriteAllTextAsync(Path.Combine(copy, "stray.txt"), "x\n", cancellationToken);

            var result = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(DryRun: true), cancellationToken);

            Assert.Contains("stray.txt", result.Plan.Deletes);
            Assert.Contains(result.Plan.Describe(SyncVerb.Planned), line => line.Contains("src/a.c", StringComparison.Ordinal));

            // Nothing was changed, and the reader is told which flag would do it.
            Assert.True(File.Exists(Path.Combine(copy, "stray.txt")));
            Assert.Contains("--adopt", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    [Fact]
    public async Task ADirectoryTheHarnessDidNotCreate_IsNeverAdopted()
    {
        // Sync deletes whatever the source does not have, so adopting a checkout somebody made by
        // hand would delete work nothing here knows about, on a machine nobody is watching.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(copy);
            await File.WriteAllTextAsync(Path.Combine(copy, "someone-elses-work.txt"), "x\n", cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("did not create it", refusal.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(copy, "someone-elses-work.txt")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    [Fact]
    public async Task ADryRun_ChangesNothing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            var result = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(DryRun: true), cancellationToken);

            Assert.False(Directory.Exists(copy), "A dry run created the copy.");
            Assert.NotEmpty(result.Plan.Writes);
            Assert.Contains(result.Plan.Describe(SyncVerb.Planned), line => line.StartsWith("would write", StringComparison.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    [Fact]
    public async Task AnArtefactBroughtHome_IsCheckedOnArrival()
    {
        // Evidence that a binary built there runs here is not evidence if nobody checked it
        // survived the journey.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var landing = Path.Combine(temp.Path, "artefacts");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var produced = Path.Combine(copy, "out", "report.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(produced)!);
            await File.WriteAllTextAsync(produced, "measured\n", cancellationToken);

            var brought = await service.PullAsync(
                SyncKit.Transport(harness), copy, landing, ["out/report.txt"], [], cancellationToken);

            Assert.Equal("out/report.txt", Assert.Single(brought.Files));
            Assert.Empty(brought.Links);
            Assert.Equal("measured\n", await File.ReadAllTextAsync(Path.Combine(landing, "out", "report.txt"), cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory a pull names - a path ending with a separator - brings back every file below it, each checked as a
    /// file named is, at the same place below where they land; a link below it is never followed and nothing is brought
    /// back for it, and it is named. A file named beside it comes too, and a file both name comes once.
    /// </summary>
    [Fact]
    public async Task ADirectoryThePullNames_BringsBackEveryFileBelowIt_AndNamesTheLinksItPassedOver()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var landing = Path.Combine(temp.Path, "artefacts");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
            Directory.CreateDirectory(Path.Combine(copy, "out", "deep"));
            await File.WriteAllTextAsync(Path.Combine(copy, "out", "report.txt"), "measured\n", cancellationToken);
            await File.WriteAllBytesAsync(Path.Combine(copy, "out", "deep", "tool.bin"), [0, 1, 2, 255], cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "beside.txt"), "beside\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(elsewhere.Path, "secret.txt"), "not the copy's\n", cancellationToken);
            TestLinks.DirectoryLink(Path.Combine(copy, "out", "linked"), elsewhere.Path);

            var brought = await service.PullAsync(
                SyncKit.Transport(harness), copy, landing, ["beside.txt", "out/", "out/report.txt"], [], cancellationToken);

            Assert.Equal(["beside.txt", "out/deep/tool.bin", "out/report.txt"], brought.Files);
            Assert.Equal(["out/linked/"], brought.Links);
            Assert.Equal("measured\n", await File.ReadAllTextAsync(Path.Combine(landing, "out", "report.txt"), cancellationToken));
            Assert.Equal([0, 1, 2, 255], await File.ReadAllBytesAsync(Path.Combine(landing, "out", "deep", "tool.bin"), cancellationToken));
            Assert.False(Directory.Exists(Path.Combine(landing, "out", "linked")), "What a link leads to was brought back.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory a pull names is weighed where it is, before any file crosses - a file named before it among them: one
    /// that is not there, one that is a file, one holding no file, and the whole copy, each said by name. Never a refusal,
    /// as for a file named that is not there.
    /// </summary>
    [Theory]
    [InlineData("absent/", HarnessExit.CommandFailed, "'absent/' is not in '", "nothing is at that path there.")]
    [InlineData("beside.txt/", HarnessExit.CommandFailed, "'beside.txt/' names a directory, and a file is at that path in '", "name it without the separator at its end.")]
    [InlineData("empty/", HarnessExit.CommandFailed, "'empty/' holds no file in '", ": nothing to bring back from it.")]
    [InlineData("./", HarnessExit.UsageError, "--pull './' names the whole copy, which a pull never brings back", "name a directory in it, or the files.")]
    public async Task ADirectoryThePullNamesThatItCannotBringBack_IsSaidByName_BeforeAnyFileCrosses(string path, int exit, string starts, string ends)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var landing = Path.Combine(temp.Path, "artefacts");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
            Directory.CreateDirectory(Path.Combine(copy, "empty", "deeper"));
            await File.WriteAllTextAsync(Path.Combine(copy, "beside.txt"), "beside\n", cancellationToken);

            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.PullAsync(
                SyncKit.Transport(harness), copy, landing, ["beside.txt", path], [], cancellationToken));

            Assert.Equal(exit, failure.ExitCode);
            Assert.StartsWith(starts, failure.Message, StringComparison.Ordinal);
            Assert.EndsWith(ends, failure.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(landing), "A file crossed before the directory was weighed.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory a deletion emptied that files the sync does not manage keep is answered for with every name it holds,
    /// in the answer a host's side gives as JSON, and the warning names those its line holds and says the directory has
    /// the rest. Cut at five, a cache of thirty files was answered for with five of them.
    /// </summary>
    [Fact]
    public async Task EveryNameAKeptDirectoryHolds_IsInItsAnswersJson()
    {
        const int Files = 30;
        using var copy = new TempDirectory();
        var names = Enumerable.Range(0, Files).Select(file => $"cache-{file:D2}.pyc").ToList();

        foreach (var name in names)
        {
            copy.WriteFile($"pkg/{name}", "bytecode");
        }

        var kept = Assert.Single(await SyncKit.Transport(new HarnessFactory()).RemoveEmptyDirectoriesAsync(copy.Path, ["pkg"], TestContext.Current.CancellationToken));
        var answer = SyncServe.Answer(new SyncPruneAnswer([kept]));

        Assert.False(kept.Removed);
        Assert.Equal(names, kept.Held);
        Assert.All(names, name => Assert.Contains($"\"{name}\"", answer, StringComparison.Ordinal));
    }

    /// <summary>
    /// A link a copy holds - one a leg's work could have put there, leading to a place hidden from that work - is never
    /// gone through: a file read through it, a directory listed through it, a file written or removed through it and a
    /// directory emptied through it are each refused or passed by, and what it leads to is neither carried back nor touched.
    /// </summary>
    [Fact]
    public async Task ALinkACopyHolds_IsNeverGoneThrough_ByARead_AListing_AWriteOrARemoval()
    {
        using var copy = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = SyncKit.Transport(new HarnessFactory());
        hidden.WriteFile("key.txt", "a credential");
        Directory.CreateDirectory(hidden.Combine("empty"));

        if (!TryLink(copy.Combine("out"), hidden.Path))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var read = await Assert.ThrowsAsync<HarnessException>(() => transport.ReadFileAsync(copy.Path, "out/key.txt", 0, transport.PieceBytes, cancellationToken));
        var listed = await Assert.ThrowsAsync<HarnessException>(() => transport.ListFilesAsync(copy.Path, "out", null, cancellationToken));
        var written = await Assert.ThrowsAsync<HarnessException>(() => transport.WriteFileAsync(copy.Path, "out/key.txt", "planted"u8.ToArray(), cancellationToken));
        var deleted = await Assert.ThrowsAsync<DssHarness.Core.FileSystem.LinkOnTheWayException>(() => transport.DeleteFileAsync(copy.Path, "out/key.txt", cancellationToken));

        Assert.Equal($"'{copy.Combine("out", "key.txt")}' is reached through the link '{copy.Combine("out")}', which the tool never follows in a place an isolated process writes", deleted.Message);
        var emptied = await transport.RemoveEmptyDirectoriesAsync(copy.Path, ["out/empty"], cancellationToken);

        Assert.Equal(
            $"'out/key.txt' could not be read in '{copy.Path}': '{copy.Combine("out", "key.txt")}' is reached through the link '{copy.Combine("out")}', which the tool never follows in a place an isolated process writes.",
            read.Message);
        Assert.Equal($"'out/' is reached through the link '{copy.Combine("out")}' in '{copy.Path}', which a pull never follows: a copy is a place a leg's work writes.", listed.Message);
        Assert.StartsWith($"'out/key.txt' could not be written to '{copy.Path}': '{copy.Combine("out", "key.txt")}' is reached through the link", written.Message, StringComparison.Ordinal);
        Assert.Empty(emptied);
        Assert.Equal("a credential", File.ReadAllText(hidden.Combine("key.txt")));
        Assert.True(Directory.Exists(hidden.Combine("empty")));
    }

    /// <summary>
    /// A directory of a thousand files holding three gigabytes together is listed whole, in the order of its paths, by
    /// their sizes alone with no file read, and a pull of it is weighed against the room where it lands: one with no room
    /// for it fails before any file crosses, naming both. Held to 256 files and a gigabyte, a step's directory of
    /// outputs that size was refused where it was. A file past what one request held whole is listed as any other: it
    /// crosses a piece at a time.
    /// </summary>
    [Fact]
    public async Task APullOfAThousandFilesAndThreeGigabytes_IsWhole()
    {
        const int Files = 1_000;
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        Directory.CreateDirectory(temp.Combine("out"));

        for (var index = 0; index < Files; index++)
        {
            await File.WriteAllTextAsync(temp.Combine("out", $"{index:0000}.txt"), "x", cancellationToken);
        }

        // Each file three megabytes and a little more, as the listing reads their sizes: three gigabytes together.
        var each = (3L * 1024 * 1024) + 1;
        var sized = new SizedFiles(harness.FileSystem, file: null, each);
        var listing = await SyncKit.Transport(harness, sized).ListFilesAsync(temp.Path, "out", null, cancellationToken);

        Assert.Equal(Files, listing.Files.Count);
        Assert.Equal(new SyncListedFile("out/0000.txt", each), listing.Files[0]);
        Assert.Equal(each * Files, listing.Files.Sum(file => file.Length));
        Assert.Equal(listing.Files.Select(file => file.Path).Order(StringComparer.Ordinal), listing.Files.Select(file => file.Path));

        // Where it lands has less room than that: refused before any file crosses.
        var landing = temp.Combine("landing");
        var cramped = new Cramped(harness.FileSystem, free: (each * Files) - 1);
        var service = SyncKit.Service(harness, fileSystem: cramped);
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.PullAsync(SyncKit.Transport(harness, sized), temp.Path, landing, ["out/"], [], cancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refusal.ExitCode);
        Assert.StartsWith($"the files a pull names hold {DiskSpace.Size(each * Files)}, and '{landing}' has ", refusal.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(landing), "A file crossed before the room was weighed.");

        // Past the 804,519,909 bytes one request held whole, the largest file that could cross before files crossed in pieces.
        const long PastOneRequest = 804_519_910;
        var huge = new SizedFiles(harness.FileSystem, temp.Combine("out", "0000.txt"), PastOneRequest);
        var large = await SyncKit.Transport(harness, huge).ListFilesAsync(temp.Path, "out", null, cancellationToken);

        Assert.Equal(new SyncListedFile("out/0000.txt", PastOneRequest), large.Files[0]);
        Assert.Equal(Files, large.Files.Count);
    }

    /// <summary>
    /// A host lists a directory as sync-serve, the command a remote sync's agent starts, answers every request, and the
    /// machine that asked reads the listing back as the host made it.
    /// </summary>
    [Fact]
    public async Task ADirectoryListedOnAHost_IsAnsweredBySyncServe_AndReadBackAsListed()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(temp.Combine("out", "deep"));
        await File.WriteAllTextAsync(temp.Combine("out", "report.txt"), "measured\n", cancellationToken);
        await File.WriteAllTextAsync(temp.Combine("out", "deep", "b.txt"), "b", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(elsewhere.Path, "secret.txt"), "not the copy's\n", cancellationToken);
        TestLinks.DirectoryLink(temp.Combine("out", "linked"), elsewhere.Path);

        var served = await CliRunner.RunAsync(["sync-serve", SyncServe.List, SyncServe.OperandsFollow, temp.Path, "out"], cancellationToken);
        var asked = await SyncKit.AgentHere(new HarnessFactory()).ListFilesAsync(temp.Path, "out", null, cancellationToken);

        Assert.Equal(0, served.ExitCode);
        Assert.Equal(
            [new SyncListedFile("out/deep/b.txt", 1), new SyncListedFile("out/report.txt", 9)],
            SyncServe.ReadAnswer<SyncDirectoryListing>(served.StandardOutput.Trim())!.Files);
        Assert.Equal([new SyncListedFile("out/deep/b.txt", 1), new SyncListedFile("out/report.txt", 9)], asked.Files);

        // The links it passed over cross with the listing: the machine that asked learns of them no other way.
        Assert.Equal(["out/linked/"], SyncServe.ReadAnswer<SyncDirectoryListing>(served.StandardOutput.Trim())!.Links);
        Assert.Equal(["out/linked/"], asked.Links);
    }

    /// <summary>
    /// A directory that cannot be read where it is - one this user may not enter, one that changed under the walk -
    /// fails the pull by name, as a transfer that failed. Left to the runtime it ended the host's command as a defect of
    /// this tool, exit 70, with the path only inside the system's own words.
    /// </summary>
    [Theory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(DirectoryNotFoundException))]
    public async Task ADirectoryThatCannotBeReadWhereItIs_FailsThePullByName_NotAsADefectOfThisTool(Type raised)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        Directory.CreateDirectory(temp.Combine("out"));

        var unreadable = new Unreadable(harness.FileSystem, (Exception)Activator.CreateInstance(raised, "Access to the path is denied.")!);
        var failure = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness, unreadable).ListFilesAsync(temp.Path, "out", null, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, failure.ExitCode);
        Assert.Equal($"'out/' could not be listed in '{temp.Path}': Access to the path is denied.", failure.Message);
    }

    /// <summary>The real file system, except that no directory's files can be walked.</summary>
    private sealed class Unreadable(IFileSystem inner, Exception raised) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<WrittenFile> EnumerateWrittenFiles(string path)
        {
            // Raised as the walk goes, as the system raises it: the listing is lazy.
            yield return raised is null ? default! : throw raised;
        }
    }

    /// <summary>
    /// A file below a directory a pull names that is a link is passed over and named, as a directory that is one is:
    /// what it leads to is not the copy's, and is never listed as a file to bring back - on a machine that lets this
    /// user make no link, as on any other.
    /// </summary>
    [Fact]
    public async Task AFileBelowAPulledDirectoryThatIsALink_IsPassedOverAndNamed_NeverListedAsAFile()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        Directory.CreateDirectory(temp.Combine("out"));
        await File.WriteAllTextAsync(temp.Combine("out", "report.txt"), "measured\n", cancellationToken);
        await File.WriteAllTextAsync(temp.Combine("out", "elsewhere.txt"), "not the copy's\n", cancellationToken);

        var listing = await SyncKit.Transport(harness, new LinkedFile(harness.FileSystem, temp.Combine("out", "elsewhere.txt")))
            .ListFilesAsync(temp.Path, "out", null, cancellationToken);

        Assert.Equal([new SyncListedFile("out/report.txt", 9)], listing.Files);
        Assert.Equal(["out/elsewhere.txt"], listing.Links);
    }

    /// <summary>
    /// A pull names a directory by the separator at its end, either one: a shell on Windows completes a directory's name
    /// with a backslash, and one read as a file would be refused for being a directory.
    /// </summary>
    [Theory]
    [InlineData("out/", true)]
    [InlineData("out\\", true)]
    [InlineData("out/deep/", true)]
    [InlineData("out", false)]
    [InlineData("out/report.txt", false)]
    public void APullNamesADirectory_ByTheSeparatorAtItsEnd_EitherOne(string path, bool directory)
        => Assert.Equal(directory, SyncPull.NamesADirectory(path));

    /// <summary>The real file system, except that <paramref name="file"/> is a link.</summary>
    private sealed class LinkedFile(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override bool IsLink(string path) => string.Equals(path, file, StringComparison.OrdinalIgnoreCase) || base.IsLink(path);
    }

    /// <summary>The real file system, except that every place on it has <paramref name="free"/> bytes free.</summary>
    private sealed class Cramped(IFileSystem inner, long free) : PassThroughFileSystem(inner)
    {
        public override DiskSpace SpaceAt(string path) => new(free, free * 2, "/cramped");
    }

    /// <summary>The real file system, except that <paramref name="file"/> - every file, where null - is listed as holding <paramref name="length"/> bytes.</summary>
    private sealed class SizedFiles(IFileSystem inner, string? file, long length) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<WrittenFile> EnumerateWrittenFiles(string path)
            => base.EnumerateWrittenFiles(path)
                .Select(written => file is null || string.Equals(written.Path, file, StringComparison.OrdinalIgnoreCase) ? written with { Length = length } : written);
    }

    /// <summary>
    /// A path --pull names that the copy does not hold fails the pull by name, as a write that fails does:
    /// nothing at it, nothing along it, or a directory. Read by the runtime alone, the first two ended the
    /// host's command as an unexpected DirectoryNotFoundException or FileNotFoundException - a defect in
    /// the tool, exit 70 - with the path only inside the runtime's own words. Never a refusal, which would
    /// end a whole run where the same read found a file a sync's plan listed removed since.
    /// </summary>
    [Theory]
    [InlineData("out/missing.txt", "nothing is at that path there")]
    [InlineData("absent/deeper/report.txt", "nothing is at that path there")]
    [InlineData("out", "is a directory in")]
    public async Task APathThePullNamesThatTheCopyDoesNotHold_IsRefusedByName(string path, string reason)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var landing = Path.Combine(temp.Path, "artefacts");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
            Directory.CreateDirectory(Path.Combine(copy, "out"));

            var pull = await service.PullAsync(SyncKit.Transport(harness), copy, landing, [path], [], cancellationToken);
            var refusal = Assert.IsType<SyncPullStop>(pull.Stopped);

            Assert.Equal(HarnessExit.CommandFailed, refusal.ExitCode);
            Assert.False(HarnessExit.RefusesTheRun(refusal.ExitCode));
            Assert.StartsWith($"'{path}' ", refusal.Why, StringComparison.Ordinal);
            Assert.Contains(reason, refusal.Why, StringComparison.Ordinal);
            Assert.Empty(pull.Files);
            Assert.Equal([path], pull.Left);
            Assert.False(Directory.Exists(landing), "Something landed for a path that was not there.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    [Fact]
    public async Task ALinkedFile_IsNeverTransferred_SoItsTargetsBytesNeverLeaveThisMachine()
    {
        // Opening a link reads whatever it points at. A link committed to the repository and aimed
        // outside it would have its target's bytes written to another machine under the link's own
        // name: the repository's content deciding what leaves this one.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var outside = Path.Combine(temp.Path, "..", "outside-" + Guid.NewGuid().ToString("N")[..8] + ".txt");

        try
        {
            await File.WriteAllTextAsync(outside, "a credential\n", cancellationToken);

            TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(temp.Path, "src", "linked.c"), outside));

            var result = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.DoesNotContain(result.Plan.Writes, entry => entry.Path.EndsWith("linked.c", StringComparison.Ordinal));
            Assert.False(File.Exists(Path.Combine(copy, "src", "linked.c")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            File.Delete(Path.Combine(temp.Path, "src", "linked.c"));
            File.Delete(outside);
        }
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("out/../../escape.txt")]
    public void APathLeavingTheTree_IsRefusedBeforeAnythingIsTouched(string path)
    {
        // The source of a path is a manifest the far side produced, and `..` is what turns a
        // deletion inside a copy into a deletion of whatever sits beside it.
        var harness = new HarnessFactory();

        var refusal = Assert.Throws<HarnessException>(
            () => ((LocalSyncTransport)SyncKit.Transport(harness)).Resolve("/host/repo", path));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
    }

    [Fact]
    public async Task TheAgentAnswersAManifestRequest_WithTheArgumentsARemoteSyncSends()
    {
        // The far side of every remote sync. Every non-created path reads the copy's manifest, and
        // the verification afterwards reads it again, so an agent that refuses this request is an
        // agent no host can be synced to — and nothing else in the suite goes through it.
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        temp.WriteFile("src/app.cs", "// code");

        var result = await CliRunner.RunAsync(
            ["sync-serve", SyncServe.Manifest, SyncServe.OperandsFollow, temp.Path, ".git", ".harness-config"],
            token);

        Assert.Equal(HarnessExit.Success, result.ExitCode);

        var answer = SyncServe.ReadAnswer<SyncManifestAnswer>(result.StandardOutput.Trim());

        Assert.NotNull(answer);
        Assert.Contains(answer.Entries, entry => entry.Path == "src/app.cs");
    }

    /// <summary>
    /// The copy holds a directory where this tree holds a file. The two shapes of that collision
    /// arrive as different exception types — a file where a directory is wanted fails the
    /// directory's creation, a directory where a file is wanted fails the replace — so catching
    /// only one leaves the other escaping as a defect in this tool, for an ordinary condition in
    /// somebody's own directory.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APathTheCopyHoldsAsTheOtherKindOfThing_IsNamedWithItsRemedy(bool directoryWhereAFileGoes)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            // A copy that resembles the source, so the deletion bound is not what stops this: it
            // measures deletions against what the directory holds, and a directory holding nothing
            // the source has is nothing but deletion.
            await MirrorAsync(temp.Path, copy, cancellationToken);

            if (directoryWhereAFileGoes)
            {
                // src/a.c is a file in the source tree and a directory here.
                File.Delete(Path.Combine(copy, "src", "a.c"));
                Directory.CreateDirectory(Path.Combine(copy, "src", "a.c"));
                await File.WriteAllTextAsync(Path.Combine(copy, "src", "a.c", "inside.txt"), "x\n", cancellationToken);
            }
            else
            {
                // src is a directory in the source tree and a file here.
                Directory.Delete(Path.Combine(copy, "src"), recursive: true);
                await File.WriteAllTextAsync(Path.Combine(copy, "src"), "not a directory\n", cancellationToken);
            }

            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken));

            Assert.Contains("the other kind of thing", failure.Message, StringComparison.Ordinal);
            Assert.Contains("remove it there", failure.Message, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A marker this build cannot read must never come back as a copy this tool made and finished.
    /// That answer is the most permissive one there is — it is what lets an ordinary build or test,
    /// which never carries an adopt list, delete a directory without asking — and a damaged file
    /// says nothing about who wrote it.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("{ not json at all")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{ \"CreatedUtc\": \"2026-01-01T00:00:00.0000000+00:00\", \"CreatedBy\": \"x\", \"Whatever\": 1 }")]
    public async Task AMarkerThisBuildCannotRead_IsRefused_NotTakenForACopyItMade(string content)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(Path.Combine(copy, HarnessLayout.DirectoryName));
            await File.WriteAllTextAsync(Path.Combine(copy, "theirs.txt"), "x\n", cancellationToken);
            await File.WriteAllTextAsync(Marker(copy), content, cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("cannot read it", refusal.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(copy, "theirs.txt")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The highest-consequence path in the whole marker change, and the one with no visible symptom
    /// until it is wrong: a marker written before takeovers existed carries neither flag, and has
    /// to keep meaning a finished copy. Read as anything else, every copy on every host demands
    /// '--adopt' on the next sync.
    /// </summary>
    [Fact]
    public async Task AMarkerFromBeforeTakeoversExisted_IsStillACopyThisToolMade()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(Path.Combine(copy, HarnessLayout.DirectoryName));
            await File.WriteAllTextAsync(
                Marker(copy),
                "{ \"CreatedUtc\": \"2026-01-01T00:00:00.0000000+00:00\", \"CreatedBy\": \"somewhere\" }",
                cancellationToken);

            // No adopt list, exactly as build, test and run always sync.
            var result = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(result.Verified);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A marker that is there and cannot be opened is the same question as one that cannot be
    /// parsed, and has to be refused in the same words rather than escaping as a file error with no
    /// exit code of its own. On Windows an indexer, a scanner or a second sync makes this ordinary.
    /// </summary>
    [Fact]
    public async Task AMarkerNothingCanOpen_IsRefusedLikeOneNothingCanParse()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only here does holding a file open stop another reader.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            using (new FileStream(Marker(copy), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                    temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

                Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
                Assert.Contains("cannot read it", refusal.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Links are named however much else the copy has to lose. Left among the rest a long list sends its reader to the
    /// dry run for, they would be the first thing unnamed — in exactly the directory that has the most hidden behind them.
    /// </summary>
    [Fact]
    public async Task ALinkIsNamed_EvenWhenTheRestOfTheLossIsTooLongToPrint()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var elsewhere = Path.Combine(temp.Path, "..", "elsewhere-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            Directory.CreateDirectory(elsewhere);
            await MirrorAsync(temp.Path, copy, cancellationToken);

            // More than the refusal's line holds, so the rest are counted and the dry run's list named for them.
            for (var file = 0; file < 400; file++)
            {
                await File.WriteAllTextAsync(Path.Combine(copy, $"theirs-{file}.txt"), "x\n", cancellationToken);
            }

            if (!TryLink(Path.Combine(copy, "data"), elsewhere))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Contains($" more (all in {SyncPlan.DryRunList})", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("through   data", refusal.Message, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(elsewhere);
        }
    }

    /// <summary>
    /// A link to a file is recorded by the other half of the walk, and is the case the refusal
    /// speaks about most directly: a file written at its name replaces the link and reads as an
    /// ordinary write.
    /// </summary>
    [Fact]
    public async Task ALinkToAFile_IsNamedToo_NotOnlyALinkedDirectory()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var elsewhere = Path.Combine(temp.Path, "..", "elsewhere-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            Directory.CreateDirectory(Path.Combine(copy, "src"));
            Directory.CreateDirectory(elsewhere);
            await File.WriteAllTextAsync(Path.Combine(elsewhere, "real.txt"), "x\n", cancellationToken);

            if (!TryLink(Path.Combine(copy, "src", "linked.txt"), Path.Combine(elsewhere, "real.txt"), file: true))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Contains("through   src/linked.txt", refusal.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(elsewhere, "real.txt")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(elsewhere);
        }
    }

    /// <summary>
    /// The agent computes the links and has to send them: every host a sync reaches is a far side,
    /// so a manifest answer that drops them leaves the list an adoption prints silent about exactly
    /// the paths no plan can speak for.
    /// </summary>
    [Fact]
    public async Task TheAgentSendsTheLinksItRefusedToFollow_BecauseTheAskingMachineCannotSeeThem()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        temp.WriteFile("src/app.cs", "// code");

        if (!TryLink(Path.Combine(temp.Path, "data"), Path.Combine(temp.Path, "src")))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var result = await CliRunner.RunAsync(
            ["sync-serve", SyncServe.Manifest, SyncServe.OperandsFollow, temp.Path, ".git", ".harness-config"],
            token);

        Assert.Equal(HarnessExit.Success, result.ExitCode);

        var answer = SyncServe.ReadAnswer<SyncManifestAnswer>(result.StandardOutput.Trim());

        Assert.NotNull(answer);
        Assert.Contains("data", answer.Links, StringComparer.Ordinal);
    }

    /// <summary>
    /// A sync that could reach none of the hosts its legs need copied nothing it was asked to, and fails
    /// naming them - a real run and a dry run alike, since a dry run answers for the real one. Counting
    /// the reachable hosts alone read this as no host needing a copy: inside a host's own copy, which
    /// reaches no other machine, every leg warned it could not run and the sync still concluded OK.
    /// Inside a copy the conclusion also says where the command belongs, once, whatever the host count.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ASyncThatCanReachNoHostItsLegsNeed_FailsNamingThem_RatherThanConcludingOk(bool syncedCopy, bool dryRun)
    {
        var factory = Substitute.For<ISyncTransportFactory>();
        var harness = new HarnessFactory();
        var here = TestHost.TemporaryRoot;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Ssh =
                {
                    ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" },
                    ["mac"] = new SshHostConfig { RepositoryPath = "/Users/harness/repo" },
                },
            },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64"), ["mac"] = new LegConfig { Os = "macos", Processor = "arm64", Config = "debug", Ssh = "mac" } },
        };

        var loader = HostDoubles.Loader(config, here, syncedCopy: syncedCopy);

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport { Host = host, Reason = "the host could not be reached" });

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector, transports: factory);

        var outcome = await service.SyncHostsAsync(
            here, null, new SyncOptions(DryRun: dryRun), [], TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, outcome.ExitCode);
        Assert.StartsWith("no host a leg is placed on could be reached, so nothing was copied", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("ssh pi", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("ssh mac", outcome.Message, StringComparison.Ordinal);

        // Said once as the command ends, never in its conclusion, where it once repeated each host's refusal.
        Assert.DoesNotContain(HostConnector.SyncedCopyNotice, outcome.Message, StringComparison.Ordinal);

        factory.DidNotReceive().For(Arg.Any<HostReport>());
    }

    /// <summary>
    /// A sync whose every leg runs on this machine needed no copy anywhere, and says so as the success it
    /// is - the conclusion the failure above must not be mistaken for, and must not replace.
    /// </summary>
    [Fact]
    public async Task ASyncWhoseLegsAllRunHere_SaysNoHostNeedsACopy()
    {
        var factory = Substitute.For<ISyncTransportFactory>();
        var harness = new HarnessFactory();
        var here = TestHost.TemporaryRoot;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } },
            Legs = { ["here"] = HostDoubles.Leg("linux", "x86_64") },
        };

        var loader = HostDoubles.Loader(config, here, syncedCopy: true);

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : throw new InvalidOperationException($"{host} was measured, though no leg needs it"));

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector, transports: factory);

        var outcome = await service.SyncHostsAsync(here, null, new SyncOptions(), [], TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("no host needs a copy: every runnable leg runs on this machine", outcome.Message);
    }

    /// <summary>
    /// A leg named with --legs that no host could take fails the sync, as it fails 'legs', though another
    /// host was reached and done: the leg was asked for, and its copy was not made. Such a sync said how
    /// many hosts it had done, and exited 0. A leg merely declared on a machine that is off is normal, and
    /// fails nothing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegNamedWithLegsThatNoHostCouldTake_FailsTheSync_ThoughAnotherHostWasReached(bool named)
    {
        var harness = new HarnessFactory();
        var here = TestHost.TemporaryRoot;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Ssh =
                {
                    ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" },
                    ["mac"] = new SshHostConfig { RepositoryPath = "/Users/harness/repo" },
                },
            },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64"), ["mac"] = new LegConfig { Os = "macos", Processor = "arm64", Config = "debug", Ssh = "mac" } },
        };

        var loader = HostDoubles.Loader(config, here);
        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : host == HostId.Ssh("pi")
                ? new HostReport { Host = host, Reason = "the host could not be reached" }
                : new HostReport { Host = host, Os = "macos", Processor = "arm64" });

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector);

        var outcome = await service.SyncHostsAsync(
            here, named ? ["arm", "mac"] : null, new SyncOptions(DryRun: true), ["build/report.txt"], TestContext.Current.CancellationToken);

        // The host that was reached is done either way.
        Assert.Equal(["ssh mac: would bring back 1 named file(s) from '/Users/harness/repo'"], outcome.Details);

        if (named)
        {
            Assert.Equal(LegsExit.Unavailable, outcome.ExitCode);
            Assert.Contains("1 leg(s) could not be placed on any host, so no copy was made for them: arm", outcome.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        }
    }

    /// <summary>
    /// A sync where no selected leg could be placed on any host, and no host was out of reach - no host
    /// runs the system its legs name - fails as 'legs' fails. It said that no host needed a copy, and that
    /// every runnable leg ran on this machine, when no leg could run anywhere.
    /// </summary>
    [Fact]
    public async Task ASyncWhereNoLegCouldBePlaced_Fails_RatherThanSayingNoHostNeedsACopy()
    {
        var harness = new HarnessFactory();
        var here = TestHost.TemporaryRoot;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["mac"] = new LegConfig { Os = "macos", Processor = "arm64", Config = "debug" } },
        };

        var loader = HostDoubles.Loader(config, here);
        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : throw new InvalidOperationException($"{host} was measured, though no host is declared"));

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector);

        var outcome = await service.SyncHostsAsync(here, null, new SyncOptions(), [], TestContext.Current.CancellationToken);

        Assert.Equal(LegsExit.Unavailable, outcome.ExitCode);
        Assert.Equal("no host was reached; 1 leg(s) could not be placed on any host, so no copy was made for them: mac", outcome.Message);
    }

    /// <summary>
    /// A name no host answers to is refused before a transport is made for any host, so a typo
    /// cannot be learned about after another host's directory has already been taken over.
    /// </summary>
    [Fact]
    public async Task AnAdoptNameNothingAnswersTo_IsRefusedBeforeAnyHostIsReached()
    {
        var factory = Substitute.For<ISyncTransportFactory>();
        var harness = new HarnessFactory();
        var here = TestHost.TemporaryRoot;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64") },
        };

        var loader = HostDoubles.Loader(config, here);

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport { Host = host, Os = "linux", Processor = "arm64" });

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector, transports: factory);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncHostsAsync(
            here, null, new SyncOptions(Adopt: ["p1"]), [], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("ssh pi", refusal.Message, StringComparison.Ordinal);

        // The ordering is the whole point: no transport was made, so nothing could have been
        // deleted anywhere before the typo was found.
        factory.DidNotReceive().For(Arg.Any<HostReport>());
    }

    /// <summary>
    /// A copy starts no program on a host, so a host is given one whatever it lacks: a host without a
    /// leg's test runner is still where a runner that runs something else goes, and where its
    /// artifacts are carried. Placed as a test would place it, the host was never reached.
    /// </summary>
    [Fact]
    public async Task AHostLackingALegsPrograms_IsStillSynced()
    {
        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(_ => throw new InvalidOperationException("reached"));

        var harness = new HarnessFactory();
        var here = TestHost.TemporaryRoot;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } },
            Legs =
            {
                ["arm"] = new LegConfig
                {
                    Os = "linux",
                    Processor = "arm64",
                    Config = "debug",
                    Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "passed" } },
                },
            },
        };

        var loader = HostDoubles.Loader(config, here);

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport
            {
                Host = host,
                Os = "linux",
                Processor = "arm64",
                Programs = new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
                {
                    ["ctest"] = new("ctest", ProgramFound.Nowhere),
                },
            });

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector, transports: transports);

        var reached = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SyncHostsAsync(
            here, null, new SyncOptions(), [], TestContext.Current.CancellationToken));

        Assert.Equal("reached", reached.Message);
        transports.Received(1).For(Arg.Is<HostReport>(report => report.Host.Equals(HostId.Ssh("pi"))));
    }

    /// <summary>
    /// A host's name is two words and --adopt takes several names, so the spelling a refusal tells
    /// somebody to type has to survive their shell and this tool's own parser. Unquoted it arrives
    /// as two names, and following the instruction lands on a usage error.
    /// </summary>
    [Fact]
    public void TheSpellingARefusalSuggests_IsOneNameAfterTheShellHasReadIt()
    {
        var declared = new[] { HostId.Ssh("vps") };

        // As the refusal prints it: --adopt "ssh vps". A shell hands that over as one argument.
        var quoted = new SyncOptions(Adopt: ["ssh vps"]);
        quoted.RefuseWhenNamingNoOneHost(declared);

        Assert.True(quoted.Adopts(HostId.Ssh("vps")));

        // Without the quotes the parser splits it, and the first half names nothing.
        var refusal = Assert.Throws<HarnessException>(
            () => new SyncOptions(Adopt: ["ssh", "vps"]).RefuseWhenNamingNoOneHost(declared));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("quote it", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host ssh never connected to is said as that, in ssh's words, whatever the sync asked it: nothing
    /// ran there, where a command that never said how it finished may have run in part.
    /// </summary>
    [Fact]
    public async Task AHostSshNeverConnectedTo_IsSaidAsThat_WhateverTheSyncAskedIt()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var commands = new ScriptedHostCommands((_, _) => HostResults.Failed(255, "banner exchange: Connection to UNKNOWN port -1: Connection refused\r\n"));

        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            commands,
            new ConsoleHarnessOutput(output, error, verbose: false));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => transport.ReadManifestAsync(
            "/home/dev/repo", [], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
        Assert.Equal("ssh vps: the host could not be reached: ssh said banner exchange: Connection to UNKNOWN port -1: Connection refused", refusal.Message);
    }

    /// <summary>
    /// A manifest answer that never arrived is refused, not read as a copy holding nothing. Empty is
    /// the most dangerous answer available here: the deletion bound measures against what the copy
    /// holds, so an empty one disables it, and the refusal then tells somebody that taking the
    /// directory over would remove nothing — advice they act on, after which the read succeeds and
    /// everything the host held goes.
    /// </summary>
    [Fact]
    public async Task AManifestTheHostNeverAnswered_IsRefused_NotReadAsAnEmptyCopy()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        // The agent runs, says it finished cleanly, and its answer line never arrives: a line
        // mangled on the way, or an earlier one that ended the read.
        var commands = new ScriptedHostCommands((_, command) => HostResults.Finished(command, HarnessExit.Success));

        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            commands,
            new ConsoleHarnessOutput(output, error, verbose: false));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => transport.ReadManifestAsync(
            "/home/dev/repo", [], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
        Assert.Contains("did not answer with what", refusal.Message, StringComparison.Ordinal);

        // The answer is one line, read whole, and a file's content follows it a piece to a line, each taken as it comes; of
        // either stream only its end is kept, and what the host says on standard error is shown as it comes.
        var (_, command) = Assert.Single(commands.Calls);
        Assert.Equal((StreamKept.TailOfWholeLines, StreamKept.Tail), (command.OutputKept, command.ErrorKept));
    }

    /// <summary>
    /// A takeover that could not be verified is left as one that stopped part way, so the next run
    /// asks again rather than treating a directory whose content nobody could confirm as this tool's
    /// own — which is the state from which an ordinary build or test deletes without asking.
    /// </summary>
    [Fact]
    public async Task ATakeoverThatFailedItsVerification_IsNotMarkedFinished()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await MirrorAsync(temp.Path, copy, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "theirs.txt"), "x\n", cancellationToken);

            // Everything the real transport does, except that the last manifest read — the one the
            // verification compares against — comes back missing a file.
            var transport = new RecordingTransport(SyncKit.Transport(harness), losesAFileWhenVerifying: true);

            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, transport, copy, new SyncOptions(Adopt: ["local"]), cancellationToken));

            Assert.Contains("does not match this tree", failure.Message, StringComparison.Ordinal);

            var marker = await File.ReadAllTextAsync(Marker(copy), cancellationToken);

            Assert.Contains("\"Adopted\": true", marker, StringComparison.Ordinal);
            Assert.Contains("\"Completed\": false", marker, StringComparison.Ordinal);

            // And the next ordinary sync, which carries no adopt list, still asks.
            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("stopped before it finished", refusal.Message, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy this tool made can gain a link afterwards — a build script pointing a directory at
    /// scratch space is the ordinary way, and a leg's work may put one there to lead anywhere — and a
    /// sync never writes through it: the write is refused naming the link, nothing lands where it
    /// leads, and the warning says why. The takeover list covers the first sync into somebody else's
    /// directory; this covers the rest.
    /// </summary>
    [Fact]
    public async Task AWriteThroughALink_IsRefusedOnAnOrdinarySyncToo_NotOnlyWhenTakingOver()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var elsewhere = Path.Combine(temp.Path, "..", "elsewhere-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            // A copy this tool made, so no takeover is involved anywhere below.
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Directory.CreateDirectory(elsewhere);
            Directory.Delete(Path.Combine(copy, "src"), recursive: true);

            if (!TryLink(Path.Combine(copy, "src"), elsewhere))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            // No write goes through the link: the first one is refused, naming it. The warning is what explains why.
            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Contains(
                $"is reached through the link '{Path.Combine(copy, "src")}', which the tool never follows in a place an isolated process writes",
                failure.Message,
                StringComparison.Ordinal);

            var said = harness.StandardError.ToString();

            Assert.Contains("'src' is a link, which a sync never writes through", said, StringComparison.Ordinal);
            Assert.Contains("is not in any list", said, StringComparison.Ordinal);

            // And nothing landed where the link points, outside the directory anybody named.
            Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(elsewhere);
        }
    }

    /// <summary>
    /// One sync reaches every host, and one <c>--adopt</c> list is put to each of them in turn. The
    /// list has to select: naming one host must take over that host's directory and leave every
    /// other refused, because a flag that meant "go ahead" would pre-authorise taking over whatever
    /// unexpected directory sits at another host's repositoryPath, a mistyped one included.
    /// </summary>
    [Fact]
    public async Task OneAdoptList_TakesOverTheHostItNames_AndRefusesTheOneItDoesNot()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var named = Path.Combine(temp.Path, "..", "named-" + Guid.NewGuid().ToString("N")[..8]);
        var other = Path.Combine(temp.Path, "..", "other-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            foreach (var copy in new[] { named, other })
            {
                await MirrorAsync(temp.Path, copy, cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(copy, "theirs.txt"), "x\n", cancellationToken);
            }

            // The one list a whole run carries, put to each host exactly as the loop does.
            var options = new SyncOptions(Adopt: ["ssh one"]);

            var taken = await service.SyncAsync(
                temp.Path,
                new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("one")),
                named,
                options,
                cancellationToken);

            Assert.True(taken.Verified);
            Assert.False(File.Exists(Path.Combine(named, "theirs.txt")), "the named host was not taken over");

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path,
                new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("two")),
                other,
                options,
                cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains("--adopt \"ssh two\"", refusal.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(other, "theirs.txt")), "a host nobody named lost files");
        }
        finally
        {
            SyncKit.DeleteIfPresent(named);
            SyncKit.DeleteIfPresent(other);
        }
    }

    /// <summary>
    /// A copy is created as a finished one or as a takeover that has begun, and never as unmarked.
    /// Unmarked means there is no marker at all; written down it becomes a marker claiming the copy
    /// was both taken over and finished, which is the most permissive thing the file can say about a
    /// directory nothing was ever taken over in.
    /// </summary>
    [Fact]
    public void ACopyIsNeverCreatedAsUnmarked_BecauseThereIsNoSuchMarker()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var copy = temp.Combine("copy");

        // Refused before it returns a task at all, because it is a caller's mistake rather than a
        // condition of the machine.
        var transport = SyncKit.Transport(harness);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = transport.CreateRootAsync(copy, CopyMark.None, TestContext.Current.CancellationToken);
        });

        // Refused before anything was made, so a caller that gets it wrong leaves nothing behind.
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>
    /// Whether the copy is there and what its marker says are one question. Asked as two they are
    /// two round trips over ssh for something the far side answers in one, and the directory can
    /// change between them — so the mark that decides whether a sync may delete could be describing
    /// a directory other than the one that was found to exist.
    /// </summary>
    [Fact]
    public async Task WhetherTheCopyIsThere_AndWhatItsMarkerSays_AreAskedAsOneQuestion()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var counting = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            // One sync that creates the copy and one that finds it already there: the two paths
            // through the question.
            await service.SyncAsync(temp.Path, counting, copy, new SyncOptions(), cancellationToken);
            await service.SyncAsync(temp.Path, counting, copy, new SyncOptions(), cancellationToken);

            Assert.Equal(2, counting.Inspections);
            Assert.Equal(0, counting.RootExistsAsked);
            Assert.Equal(0, counting.MarksAsked);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A manifest holds files, so a plan can delete every file a directory had and never mention
    /// the directory. Locally that is invisible — git rm takes the directory with the last file —
    /// and it shows up only on a host, where the husk stays and whatever reads the tree next finds
    /// a directory with nothing addressable in it. Measured on a consumer's host after a wave of
    /// twenty deletions: ten directories left behind, eight holding nothing at all.
    /// </summary>
    [Fact]
    public async Task ADirectoryTheDeletionEmptied_IsRemoved_AndSaidSo()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await MirrorAsync(temp.Path, copy, cancellationToken);

            // A directory the source does not have at all, holding only files.
            Directory.CreateDirectory(Path.Combine(copy, "scripts", "retired"));
            await File.WriteAllTextAsync(Path.Combine(copy, "scripts", "retired", "a.sh"), "x\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(copy, "scripts", "retired", "b.sh"), "y\n", cancellationToken);

            await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken);

            Assert.False(Directory.Exists(Path.Combine(copy, "scripts", "retired")));

            // And its parent, which emptied with it.
            Assert.False(Directory.Exists(Path.Combine(copy, "scripts")));
            Assert.Contains("removed scripts/retired/", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A deletion in a directory that still holds the source's own files empties nothing: the directory
    /// stays, as it must, and nothing says it held only files the sync does not manage. A consumer was
    /// told exactly that of a directory whose files it then found identical to the source's.
    /// </summary>
    [Fact]
    public async Task ADeletionBesideTheSourcesOwnFiles_EmptiesNothing_AndSaysNothingOfIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await MirrorAsync(temp.Path, copy, cancellationToken);

            // A file the source no longer has, beside two it has.
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "retired.c"), "r\n", cancellationToken);

            await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken);

            Assert.False(File.Exists(Path.Combine(copy, "src", "retired.c")));
            Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")));
            Assert.DoesNotContain("does not manage", harness.StandardError.ToString() + harness.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory kept alive by something the walk never lists stays, and is named with what kept
    /// it. A link is the sharp case: no manifest holds one, so deciding emptiness from the plan
    /// would delete a directory still holding the one thing no plan can speak for. The same path
    /// answers for content sync.neverTransfer protects, which is what a consumer measured: two such
    /// directories survived a deletion wave and their next structural check went red naming one.
    /// <para>
    /// Staying is deliberate — removing a directory because its only remaining content is protected
    /// is one bad generalisation away from deleting a warm build root — but a divergence nobody is
    /// told about arrives later with nothing connecting it to the sync that caused it.
    /// </para>
    /// </summary>
    [Fact]
    public async Task ADirectoryHeldOpenByWhatSyncDoesNotManage_Stays_AndIsNamedWithWhatHeldIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var elsewhere = Path.Combine(temp.Path, "..", "elsewhere-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            await MirrorAsync(temp.Path, copy, cancellationToken);
            Directory.CreateDirectory(elsewhere);

            Directory.CreateDirectory(Path.Combine(copy, "scripts", "retired"));
            await File.WriteAllTextAsync(Path.Combine(copy, "scripts", "retired", "a.py"), "x\n", cancellationToken);

            if (!TryLink(Path.Combine(copy, "scripts", "retired", "cache"), elsewhere))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken);

            // It stayed, because it is not empty — and what it holds is what no plan could list.
            Assert.True(Directory.Exists(Path.Combine(copy, "scripts", "retired")));
            Assert.True(Directory.Exists(elsewhere));

            var said = harness.StandardError.ToString();

            Assert.Contains("scripts/retired/", said, StringComparison.Ordinal);
            Assert.Contains("cache", said, StringComparison.Ordinal);
            Assert.Contains("differs from this tree", said, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(elsewhere);
        }
    }

    /// <summary>
    /// What a create request means when the two ends are not the same build. This is the only place
    /// the mark crosses as text, and reading it wrong writes down the wrong answer to the one
    /// question that decides whether a later sync asks before deleting.
    /// </summary>
    [Theory]
    [InlineData(new[] { "/host/repo" }, CopyMark.Complete)]
    [InlineData(new[] { "/host/repo", "" }, CopyMark.Complete)]
    [InlineData(new[] { "/host/repo", "Complete" }, CopyMark.Complete)]
    [InlineData(new[] { "/host/repo", "AdoptionStopped" }, CopyMark.AdoptionStopped)]
    [InlineData(new[] { "/host/repo", "Unfinished" }, CopyMark.Unfinished)]
    public void AMarkACreateRequestCarries_IsReadAsItWasSpelled(string[] arguments, CopyMark expected)
        => Assert.Equal(expected, SyncServe.MarkIn(arguments));

    /// <summary>
    /// A mark that is spelled and is not one a copy can carry is refused, not read as a finished
    /// copy. Enum.TryParse answers yes to any number, so "7" and "0" both parse — and "0" is None,
    /// which would be written down as a copy both taken over and finished. Lower case is refused
    /// too: the spelling is exact on purpose, so the two ends cannot drift.
    /// </summary>
    [Theory]
    [InlineData("None")]
    [InlineData("0")]
    [InlineData("7")]
    [InlineData("complete")]
    [InlineData("Whatever")]
    public void AMarkThisBuildCannotRecord_IsRefused_NotReadAsAFinishedCopy(string spelled)
    {
        var refusal = Assert.Throws<HarnessException>(() => SyncServe.MarkIn(["/host/repo", spelled]));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.Contains("different builds", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy marked unfinished, then complete, carries the mark only while it holds: a finished copy's marker never says
    /// it.
    /// </summary>
    [Fact]
    public async Task ACopysUnfinishedMark_IsWrittenOnlyWhileItHolds()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.Transport(harness);
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);

        try
        {
            await transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

            Assert.Equal(CopyMark.Unfinished, await transport.ReadMarkAsync(copy, cancellationToken));
            Assert.Contains("\"Unfinished\": true", await File.ReadAllTextAsync(marker, cancellationToken), StringComparison.OrdinalIgnoreCase);

            await transport.CreateRootAsync(copy, CopyMark.Complete, cancellationToken);

            Assert.Equal(CopyMark.Complete, await transport.ReadMarkAsync(copy, cancellationToken));
            Assert.DoesNotContain("unfinished", await File.ReadAllTextAsync(marker, cancellationToken), StringComparison.OrdinalIgnoreCase);

            // As a sync finishes one: marked with the reading it holds.
            await transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);
            await transport.MarkFinishedAsync(copy, new CopyReading(RunId.New().Value, null, 0), temp.Path, cancellationToken);

            Assert.Equal(CopyMark.Complete, await transport.ReadMarkAsync(copy, cancellationToken));
            Assert.DoesNotContain("unfinished", await File.ReadAllTextAsync(marker, cancellationToken), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Marking a copy again - a sync begun, or finished - keeps how it came to be: when it was made, by which machine, and
    /// whether somebody's directory was taken over to make it. Written afresh, every copy read as made by the last machine
    /// to sync it, at that sync.
    /// </summary>
    [Fact]
    public async Task MarkingACopyAgain_KeepsWhenAndByWhomItWasMade_AndWhetherItWasTakenOver()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.Transport(harness);
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            await File.WriteAllTextAsync(
                marker,
                "{ \"CreatedUtc\": \"2026-01-01T00:00:00.0000000+00:00\", \"CreatedBy\": \"somewhere\", \"Adopted\": true, \"Completed\": true }",
                cancellationToken);

            foreach (var mark in new[] { CopyMark.Unfinished, CopyMark.Complete })
            {
                await transport.CreateRootAsync(copy, mark, cancellationToken);

                using var written = JsonDocument.Parse(await File.ReadAllTextAsync(marker, cancellationToken));

                Assert.Equal(mark, await transport.ReadMarkAsync(copy, cancellationToken));
                Assert.Equal("2026-01-01T00:00:00.0000000+00:00", written.RootElement.GetProperty("CreatedUtc").GetString());
                Assert.Equal("somewhere", written.RootElement.GetProperty("CreatedBy").GetString());
                Assert.True(written.RootElement.GetProperty("Adopted").GetBoolean());
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A marker that cannot be written is named, with what it records, and fails as a command that failed: raised raw, a
    /// full disk on a host arrived as a defect in this tool.
    /// </summary>
    [Fact]
    public async Task AMarkerThatCannotBeWritten_IsNamed_WithWhatItRecords()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.Transport(harness, new MarkerUnwritable(harness.FileSystem));
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);

        try
        {
            var failure = await Assert.ThrowsAsync<HarnessException>(() => transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken));

            Assert.Equal(HarnessExit.CommandFailed, failure.ExitCode);
            Assert.Equal(
                $"'{marker}', which records how '{copy}' came to be and whether its last sync finished, could not be written: no space left on device",
                failure.Message);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy is marked unfinished before a sync changes anything of it - a file, or only the configuration placed beside
    /// its files, as much the tree as they are - and complete once it is verified. A sync that changes nothing leaves its
    /// marker as it was, and one finding a copy an earlier sync left unfinished finishes it, though it has nothing to
    /// write: what the copy holds is then shown to be the tree.
    /// </summary>
    [Fact]
    public async Task ACopyIsMarkedUnfinished_BeforeASyncChangesAnythingOfIt_AndCompleteOnceVerified()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        async Task<(SyncResult Result, List<CopyMark> Marked)> SyncAsync()
        {
            var transport = new RecordingTransport(SyncKit.Transport(harness));
            var result = await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), cancellationToken);

            return (result, transport.Marked);
        }

        try
        {
            Assert.Equal([CopyMark.Unfinished, CopyMark.Complete], (await SyncAsync()).Marked);
            Assert.Empty((await SyncAsync()).Marked);

            var configuration = Path.Combine(temp.Path, HarnessLayout.ConfigFileRelative);
            await File.AppendAllTextAsync(configuration, "\n", cancellationToken);

            var configured = await SyncAsync();

            Assert.True(configured.Result.Plan.IsUpToDate);
            Assert.Equal([CopyMark.Unfinished, CopyMark.Complete], configured.Marked);

            await SyncKit.Transport(harness).CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

            var finished = await SyncAsync();

            Assert.True(finished.Result.Plan.IsUpToDate);
            Assert.Equal([CopyMark.Complete], finished.Marked);
            Assert.Equal(CopyMark.Complete, await SyncKit.Transport(harness).ReadMarkAsync(copy, cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A sync whose copy could not be verified leaves it marked unfinished, as a takeover that failed its verification is
    /// left begun: what it holds is nothing anyone has shown to be the tree, and a run on what is staged must not test it.
    /// </summary>
    [Fact]
    public async Task ASyncThatFailedItsVerification_LeavesTheCopyMarkedUnfinished()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "changed\n", cancellationToken);

            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, new RecordingTransport(SyncKit.Transport(harness), losesAFileWhenVerifying: true), copy, new SyncOptions(), cancellationToken));

            Assert.Contains("does not match this tree", failure.Message, StringComparison.Ordinal);
            Assert.Equal(CopyMark.Unfinished, await SyncKit.Transport(harness).ReadMarkAsync(copy, cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>The real file system, save that no copy's marker can be written: the disk it is on is full.</summary>
    private sealed class MarkerUnwritable(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write)
        {
            if (path.EndsWith(HarnessLayout.SyncedCopyMarkerName, StringComparison.Ordinal))
            {
                throw new IOException("no space left on device");
            }

            base.WriteAtomic(path, write);
        }
    }

    /// <summary>
    /// The mark goes out as a name and has to come back as one. As a number its meaning would be
    /// the order the members happen to be declared in, so inserting one would silently change what
    /// every answer already in flight means.
    /// </summary>
    [Fact]
    public void AMarkCrossesTheWireAsItsName_InBothDirections()
    {
        var written = SyncServe.Answer(new SyncInspectAnswer(Exists: true, CopyMark.AdoptionStopped));

        Assert.Contains("\"AdoptionStopped\"", written, StringComparison.Ordinal);
        Assert.Equal(CopyMark.AdoptionStopped, SyncServe.ReadAnswer<SyncInspectAnswer>(written)!.Mark);
    }

    /// <summary>
    /// Inside the harness's own directory, the actions are carried by the rule the rest of the tree
    /// follows and nothing else is: an action crosses unless ignored, each action's build and
    /// artifacts never do, and the directory's state - connection data, secrets, locks - never
    /// does whatever any list says. The walk has to be able to open the way down to the actions.
    /// </summary>
    [Theory]
    [InlineData(".harness-config", false)]
    [InlineData(".harness-config/runner", false)]
    [InlineData(".harness-config/runner/actions", false)]
    [InlineData(".harness-config/runner/actions/corpus/corpus.yml", false)]
    [InlineData(".harness-config/runner/actions/real-examples/c/probe/fixture.sql", false)]
    [InlineData(".harness-config/runner/actions/corpus/build/run1/leg/x.o", true)]
    [InlineData(".harness-config/runner/actions/group/corpus/artifacts/run1/leg/pack/p.txt", true)]
    [InlineData(".harness-config/runner/actions/corpus/Build/x.o", true)]
    [InlineData(".harness-config/config.json", true)]
    [InlineData(".harness-config/sshItems/vps/item.env", true)]
    [InlineData(".harness-config/runner/.secrets/ci.env", true)]
    [InlineData(".harness-config/runner/.env/values.env", true)]
    [InlineData(".harness-config/lock.json", true)]
    [InlineData(".harness-config/sync-pieces/0a1b2c3d/0", true)]
    [InlineData("src/a.c", false)]
    public void TheHarnessDirectory_CarriesItsActions_AndNothingElse(string path, bool withheld)
    {
        var exclusions = new SyncExclusions(new SyncConfig { NeverTransfer = [] }, WorktreeSettings.DefaultRoot);

        Assert.Equal(withheld, exclusions.IsWithheldFromTransfer(path));

        // What is withheld is also never deleted: it is that machine's own.
        if (withheld)
        {
            Assert.True(exclusions.IsProtectedFromDeletion(path));
        }
    }

    /// <summary>
    /// An ignored file under an action stays home, as an ignored file anywhere else in the tree does:
    /// the actions are carried by the ordinary rule, and that rule includes git's ignore list.
    /// </summary>
    [Fact]
    public void AnIgnoredFileUnderAnAction_StaysHome()
    {
        var exclusions = new SyncExclusions(
            new SyncConfig(),
            WorktreeSettings.DefaultRoot,
            [".harness-config/runner/actions/corpus/local.env"]);

        Assert.True(exclusions.IsWithheldFromTransfer(".harness-config/runner/actions/corpus/local.env"));
        Assert.False(exclusions.IsWithheldFromTransfer(".harness-config/runner/actions/corpus/corpus.yml"));
    }

    /// <summary>
    /// A leg placed on a host runs its runner there, from the host's copy: an action that never
    /// crosses is a runner no remote leg can run. Measured before this: every file under the actions
    /// directory was withheld. A new action nobody has committed crosses too - it is the one a worktree
    /// most needs to try on a remote leg.
    /// </summary>
    [Fact]
    public async Task AnAction_CrossesToAHostsCopy_WhetherOrNotItIsCommitted()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        temp.WriteFile(".harness-config/runner/actions/committed/committed.yml", "steps: []\n");
        await harness.CommitAllAsync(temp.Path, "an action", cancellationToken);
        temp.WriteFile(".harness-config/runner/actions/fresh/fresh.yml", "steps: []\n");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(File.Exists(Path.Combine(copy, ".harness-config", "runner", "actions", "committed", "committed.yml")));
            Assert.True(File.Exists(Path.Combine(copy, ".harness-config", "runner", "actions", "fresh", "fresh.yml")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// An action the tree no longer has is removed from the host, or a stale one would sit above a
    /// new grouped action there and be refused as an action inside an action. What the host's own
    /// runs left under it - its build and artifacts - stays, because it is that machine's.
    /// </summary>
    [Fact]
    public async Task AnActionTheTreeNoLongerHas_IsRemovedFromAHost_AndTheHostsOwnRunStateStays()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        temp.WriteFile(".harness-config/runner/actions/old/old.yml", "steps: []\n");
        await harness.CommitAllAsync(temp.Path, "an action", cancellationToken);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var old = Path.Combine(copy, ".harness-config", "runner", "actions", "old");
            Directory.CreateDirectory(Path.Combine(old, "build", "r1", "leg"));
            Directory.CreateDirectory(Path.Combine(old, "artifacts", "r1", "leg", "pack"));
            await File.WriteAllTextAsync(Path.Combine(old, "build", "r1", "leg", "x.o"), "o", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(old, "artifacts", "r1", "leg", "pack", "p.txt"), "kept", cancellationToken);

            // Moved under a group, which the stale file would otherwise sit above.
            File.Delete(temp.Combine(".harness-config", "runner", "actions", "old", "old.yml"));
            temp.WriteFile(".harness-config/runner/actions/group/new/new.yml", "steps: []\n");
            await harness.CommitAllAsync(temp.Path, "moved", cancellationToken);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.False(File.Exists(Path.Combine(old, "old.yml")), "the tree no longer has this action");
            Assert.True(File.Exists(Path.Combine(copy, ".harness-config", "runner", "actions", "group", "new", "new.yml")));
            Assert.True(File.Exists(Path.Combine(old, "build", "r1", "leg", "x.o")), "a host's own working space is its own");
            Assert.True(File.Exists(Path.Combine(old, "artifacts", "r1", "leg", "pack", "p.txt")), "a host's kept output is its own");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The harness's state on either side stays where it is: this tree's connection data is not
    /// sent, and the host's own locks and run records are not touched.
    /// </summary>
    [Fact]
    public async Task TheHarnessState_OnEitherSide_StaysOnItsMachine()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        temp.WriteFile(".harness-config/sshItems/vps/item.env", "SECRET=1\n");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var hostLock = Path.Combine(copy, ".harness-config", "lock.json");
            await File.WriteAllTextAsync(hostLock, "{}", cancellationToken);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.False(File.Exists(Path.Combine(copy, ".harness-config", "sshItems", "vps", "item.env")));
            Assert.True(File.Exists(hostLock), "the host's own lock is its own");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// An ignored file whose name begins with a space stays on this machine. Its name was trimmed on
    /// the way in, withholding a file of the trimmed name that did not exist, and the ignored one
    /// itself was copied to the host.
    /// </summary>
    [Fact]
    public async Task AnIgnoredFileWhoseNameBeginsWithASpace_StaysOnThisMachine()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        await File.AppendAllTextAsync(Path.Combine(temp.Path, ".gitignore"), "*.env\n", cancellationToken);
        await harness.CommitAllAsync(temp.Path, "ignore env", cancellationToken);

        // At the root, where the space begins the whole path git lists.
        temp.WriteFile(" local.env", "SECRET=1\n");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")), "the tree itself was copied");
            Assert.False(File.Exists(Path.Combine(copy, " local.env")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A worktree's legs on a host run with the worktree's configuration. The configuration placed
    /// on a host was read from the main checkout whatever tree was synced, so a worktree's remote legs
    /// ran a configuration the worktree did not have - the defect already fixed for commands run here,
    /// surviving in the sync.
    /// </summary>
    [Fact]
    public async Task AWorktreeSync_PlacesTheWorktreesOwnConfiguration()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var copy = Path.GetFullPath(SyncKit.CopyPath(temp));

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);

            // A setting only the worktree has, written the way the tool writes its own file.
            harness.ConfigStore.Save(
                Path.Combine(worktree, ".harness-config", "config.json"),
                new HarnessConfig { Worktrees = new WorktreeSettings { MaxNameLength = 17 } });

            await service.SyncAsync(worktree, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var placed = harness.ConfigStore.Load(Path.Combine(copy, ".harness-config", "config.json"));
            Assert.Equal(17, placed.Worktrees.MaxNameLength);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(worktree);
        }
    }

    /// <summary>
    /// The command works on the host's copy of the tree it is typed in: the main checkout's at the host's
    /// repositoryPath, a worktree's in that worktree's own beside it - never the main checkout's, which another tree's
    /// legs may be building in.
    /// </summary>
    [Theory]
    [InlineData(false, "/home/pi/repo")]
    [InlineData(true, "/home/pi/repo.worktree-feature")]
    public async Task TheSync_GoesToTheHostsCopyOfTheTreeItIsTypedIn(bool inWorktree, string expected)
    {
        var harness = new HarnessFactory();
        var main = TestHost.TemporaryRoot;
        var here = inWorktree ? Path.Combine(main, ".harness-config", "worktrees", "feature") : main;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64") },
        };

        var loader = HostDoubles.Loader(config, here, main);
        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport { Host = host, Os = "linux", Processor = "arm64" });

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector);

        var outcome = await service.SyncHostsAsync(
            here, null, new SyncOptions(DryRun: true), ["build/report.txt"], TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([$"ssh pi: would bring back 1 named file(s) from '{expected}'"], outcome.Details);
    }

    /// <summary>
    /// A worktree's copy on a host is recorded before anything is written to it, so that deleting the worktree asks
    /// that host to remove it - a first sync that stops part way included, since it has made a copy all the same.
    /// The main checkout's copy, which deleting no worktree removes, is not recorded, and a dry run, which writes
    /// nothing, records nothing. A copy kept in the worktree's copy on a host records that copy, which holds it.
    /// </summary>
    [Fact]
    public async Task AWorktreesCopyOnAHost_IsRecordedBeforeAnythingIsWritten_AndTheMainCheckoutsIsNot()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var mainCopy = Path.GetFullPath(SyncKit.CopyPath(temp));
        var name = HostCopies.NameOf(temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
        var worktreeCopy = HostCopies.ForWorktree(mainCopy, name);
        var stoppedCopy = HostCopies.ForWorktree(mainCopy + "-stopped", name);
        var dryCopy = HostCopies.ForWorktree(mainCopy + "-dry", name);
        var keptCopy = HostCopies.ForWorktree(mainCopy + "-kept", name);
        var pi = HostId.Ssh("pi");
        var vps = HostId.Ssh("vps");

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);

            await service.SyncAsync(temp.Path, new RecordingTransport(SyncKit.Transport(harness), reports: pi), mainCopy, new SyncOptions(), cancellationToken);
            await service.SyncAsync(worktree, new RecordingTransport(SyncKit.Transport(harness), reports: pi), worktreeCopy, new SyncOptions(), cancellationToken);
            await service.SyncAsync(
                worktree,
                new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi-legs")),
                HarnessLayout.InSlot(keptCopy, HarnessLayout.LegsDirectoryName, "abc1234"),
                new SyncOptions { Adoptable = false, KeptIn = keptCopy },
                cancellationToken);
            await service.SyncAsync(worktree, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("mac")), dryCopy, new SyncOptions(DryRun: true), cancellationToken);
            var dropped = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                worktree, new RecordingTransport(SyncKit.Transport(harness), reports: vps) { FailsWrite = 1 }, stoppedCopy, new SyncOptions(), cancellationToken));
            Assert.StartsWith("the link dropped writing", dropped.Message, StringComparison.Ordinal);

            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            var record = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);
            var recorded = record.Of(context.Layout, name);

            Assert.True(Directory.Exists(stoppedCopy));
            Assert.Equal([("ssh pi", worktreeCopy), ("ssh pi-legs", keptCopy), ("ssh vps", stoppedCopy)], recorded.Select(entry => (entry.Host, entry.Path)));
            Assert.All(recorded, entry => Assert.True(record.SameTree(worktree, entry.Tree), entry.Tree));
            Assert.Empty(record.Of(context.Layout, HostCopies.NameOf(temp.Combine(".harness-config", "worktrees"), temp.Path, StringComparison.OrdinalIgnoreCase)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(mainCopy);
            SyncKit.DeleteIfPresent(worktreeCopy);
            SyncKit.DeleteIfPresent(stoppedCopy);
            SyncKit.DeleteIfPresent(dryCopy);
            SyncKit.DeleteIfPresent(keptCopy);
            SyncKit.DeleteIfPresent(worktree);
        }
    }

    /// <summary>
    /// A copy another worktree kept under the same name still holds is refused before anything is written to it:
    /// synced by both, each would replace the tree the other put there. The refusal names that worktree.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyAnotherWorktreeOfTheNameHolds_IsRefused_BeforeAnythingIsWritten(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var copy = HostCopies.ForWorktree(Path.GetFullPath(SyncKit.CopyPath(temp)), HostCopies.NameOf(temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase));
        var other = temp.Combine("elsewhere", Path.GetFileName(worktree));
        Directory.CreateDirectory(other);

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison)
                .Claim(context.Layout, new HostCopyEntry(HostCopies.NameOf(temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase), "ssh pi", copy, other));
            var recorded = Path.Combine(context.Layout.HostCopiesDirectory, HostCopyRecord.FileName);
            var before = await File.ReadAllBytesAsync(recorded, cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                worktree, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi")), copy, new SyncOptions(DryRun: dryRun), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Contains($"is the copy of the worktree at '{other}'", refusal.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(copy));
            Assert.Equal(before, await File.ReadAllBytesAsync(recorded, cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(worktree);
        }
    }

    /// <summary>
    /// A copy a worktree of the same name held, where that worktree is gone, holds nothing back: the sync takes it, and
    /// records it as this worktree's; a dry run says what the sync would do, refuses nothing, and records nothing.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyAWorktreeThatIsGoneHeld_IsTaken_AndADryRunRefusesNothing(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var name = HostCopies.NameOf(temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
        var copy = HostCopies.ForWorktree(Path.GetFullPath(SyncKit.CopyPath(temp)), name);

        // Never made, in a directory that is there to look in: the worktree that kept the copy under this name is seen gone.
        var gone = Path.Combine(Directory.CreateDirectory(temp.Combine("elsewhere")).FullName, Path.GetFileName(worktree));

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            var record = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);
            record.Claim(context.Layout, new HostCopyEntry(name, "ssh pi", copy, gone));
            var recorded = Path.Combine(context.Layout.HostCopiesDirectory, HostCopyRecord.FileName);
            var before = await File.ReadAllBytesAsync(recorded, cancellationToken);

            var result = await service.SyncAsync(
                worktree, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi")), copy, new SyncOptions(DryRun: dryRun), cancellationToken);

            Assert.Null(result.OverTheBound);
            Assert.Equal(!dryRun, Directory.Exists(copy));

            if (dryRun)
            {
                Assert.Equal(before, await File.ReadAllBytesAsync(recorded, cancellationToken));
            }
            else
            {
                Assert.True(record.SameTree(worktree, Assert.Single(record.Of(context.Layout, name)).Tree));
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(worktree);
        }
    }

    /// <summary>
    /// A copy a worktree of the same name holds whose tree cannot be looked at - the directory it was in is not there
    /// either, as on a drive that is not mounted - is never taken over: the sync, and its dry run alike, is refused, saying
    /// why, nothing made and the record as it was, since that tree may still be there, syncing into it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyAWorktreeThatCannotBeLookedAtHolds_IsNeverTaken(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var name = HostCopies.NameOf(temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
        var copy = HostCopies.ForWorktree(Path.GetFullPath(SyncKit.CopyPath(temp)), name);
        var unmounted = temp.Combine("unmounted");
        var unseen = Path.Combine(unmounted, Path.GetFileName(worktree));

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            var record = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);
            record.Claim(context.Layout, new HostCopyEntry(name, "ssh pi", copy, unseen));
            var recorded = Path.Combine(context.Layout.HostCopiesDirectory, HostCopyRecord.FileName);
            var before = await File.ReadAllBytesAsync(recorded, cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                worktree, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi")), copy, new SyncOptions(DryRun: dryRun), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Equal(
                $"ssh pi: '{copy}' is the copy of the worktree at '{unseen}', which is kept under the same name, '{name}', and whether it "
                + $"is gone cannot be told: '{unmounted}', which it was in, is not there either: a volume or a share it was on may not "
                + "be mounted. A copy is taken over only from a tree seen to be gone: synced by both, each would replace the tree the "
                + "other put there. Rename this worktree, or delete the other where it can be looked at. Nothing was changed.",
                refusal.Message);
            Assert.False(Directory.Exists(copy));
            Assert.Equal(before, await File.ReadAllBytesAsync(recorded, cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(worktree);
        }
    }

    /// <summary>
    /// A copy a worktree of the same name holds whose tree the record spells for another system is never taken over either,
    /// and the refusal says what that most often is - the copy last synced from that system, perhaps of this same worktree,
    /// one checkout used from Windows and from WSL - and names syncing from there, or the gone-copies clean run there once
    /// that tree is really gone, never deleting "the other", which there may be the worktree being synced. The sync and its
    /// dry run alike, nothing made and the record as it was.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyHeldByATreeSpeltForAnotherSystem_IsNeverTaken_AndTheRefusalNamesSyncingFromThere(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var name = HostCopies.NameOf(temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
        var copy = HostCopies.ForWorktree(Path.GetFullPath(SyncKit.CopyPath(temp)), name);
        var otherSystems = OperatingSystem.IsWindows() ? $"/mnt/d/src/repo/{Path.GetFileName(worktree)}" : $@"D:\src\repo\{Path.GetFileName(worktree)}";

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            var record = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);
            record.Claim(context.Layout, new HostCopyEntry(name, "ssh pi", copy, otherSystems));
            var recorded = Path.Combine(context.Layout.HostCopiesDirectory, HostCopyRecord.FileName);
            var before = await File.ReadAllBytesAsync(recorded, cancellationToken);

            var refusal = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                worktree, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi")), copy, new SyncOptions(DryRun: dryRun), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
            Assert.Equal(
                $"ssh pi: '{copy}' is the copy of the worktree at '{otherSystems}', which is kept under the same name, '{name}', and whether "
                + $"it is gone cannot be told: '{otherSystems}' is no whole path on this machine, so it may be another system's spelling of "
                + "a tree. The copy was last synced from that system, and the tree it names there may be this same worktree, as that "
                + "system spells it - one checkout used from Windows and from WSL. A copy is taken over only from a tree seen to be gone: "
                + "synced by both, each would replace the tree the other put there. Sync this worktree from that system, or, once the "
                + $"tree it names is really gone, run '{ToolPackage.Command} clean --gone-copies' there, which removes that copy and its "
                + "entry. Nothing was changed.",
                refusal.Message);
            Assert.False(Directory.Exists(copy));
            Assert.Equal(before, await File.ReadAllBytesAsync(recorded, cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(worktree);
        }
    }

    /// <summary>
    /// A tree written while it is read - a file rewritten after it was hashed, though to the same length; a file that
    /// appears; a file that goes - is refused by the reading's second look, naming the path, before any copy is made of
    /// it: a copy already warm from an earlier sync, which a reading of one pass would have made part one tree and part
    /// another, is left holding the tree it held.
    /// </summary>
    [Theory]
    [InlineData("was written", "src/a.c")]
    [InlineData("appeared", "src/c.c")]
    [InlineData("went", "src/a.c")]
    public async Task ATreeWrittenWhileItIsRead_IsRefusedByTheSecondLook_NamingThePath_AndAWarmCopyIsLeftAsItWas(string what, string path)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var file = temp.Combine(path.Split('/'));

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            // Once every file is hashed, as the second look begins.
            var moving = SyncKit.Service(harness, fileSystem: new MovesBeforeTheSecondLook(harness.FileSystem, temp.Path, () =>
            {
                switch (what)
                {
                    case "was written":
                        File.WriteAllText(file, "A\n");
                        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddSeconds(4));
                        break;
                    case "appeared":
                        File.WriteAllText(file, "c\n");
                        break;
                    default:
                        File.Delete(file);
                        break;
                }
            }));

            var moved = await Assert.ThrowsAsync<HarnessException>(() => moving.ReadSourceAsync(temp.Path, cancellationToken));

            Assert.Equal(LegExit.InputsMoved, moved.ExitCode);
            Assert.Equal($"'{temp.Path}' changed while it was read: '{path}' {what}. Let it settle, then run again.", moved.Message);
            Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(copy, "src", "a.c"), cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A tree nothing writes while it is read passes the second look on a file system that dates files coarsely: the
    /// second look compares how each file stands with how it stood, by equality alone, and equal times stay equal.
    /// </summary>
    [Fact]
    public async Task ATreeNothingWritesWhileItIsRead_PassesTheSecondLook_ThoughItsTimesAreCoarse()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var service = SyncKit.Service(harness, fileSystem: new CoarseTimes(harness.FileSystem));

        using var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);

        Assert.Contains("src/a.c", reading.Files.Entries.Keys);
        Assert.Contains("src/b.c", reading.Files.Entries.Keys);
    }

    /// <summary>
    /// A sync that finishes a copy marks it with the reading it now holds - the run that read it, the commit and how
    /// many of the carried paths git called changed - also where nothing else of the copy changed, so a later sync by
    /// another run, of a tree that had not moved, still leaves that run's reading there. A copy a sync begins writing
    /// holds no reading anybody can name, and its marker says none.
    /// </summary>
    [Fact]
    public async Task AFinishedSync_MarksTheCopyWithTheReadingItHolds_AndOneBegunHoldsNone()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var transport = SyncKit.Transport(harness);
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);
        var first = RunId.New();
        var second = RunId.New();

        try
        {
            var commit = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions { Run = first }, cancellationToken);

            Assert.Equal(new CopyReading(first.Value, commit, 0), (await transport.InspectAsync(copy, cancellationToken: cancellationToken)).Reading);
            Assert.Contains($"\"readBy\": \"{first.Value}\"", await File.ReadAllTextAsync(marker, cancellationToken), StringComparison.Ordinal);

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions { Run = second }, cancellationToken);

            Assert.Equal(new CopyReading(second.Value, commit, 0), (await transport.InspectAsync(copy, cancellationToken: cancellationToken)).Reading);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "new.c"), "n\n", cancellationToken);
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), cancellationToken);

            Assert.Equal(new CopyReading(null, commit, 1), (await transport.InspectAsync(copy, cancellationToken: cancellationToken)).Reading);

            await transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

            Assert.Null((await transport.InspectAsync(copy, cancellationToken: cancellationToken)).Reading);
            Assert.DoesNotContain("commit", await File.ReadAllTextAsync(marker, cancellationToken), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The reading a finished copy holds crosses to a host in the request that marks it, and back in the host's answer
    /// about the copy, as it was recorded: what the machine that dispatches a leg reads to know whose tree it holds.
    /// </summary>
    [Fact]
    public async Task AReading_CrossesToAHostInTheMarkThatRecordsIt_AndBackInItsAnswer()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.AgentHere(harness);
        var copy = SyncKit.CopyPath(temp);
        var reading = new CopyReading("20261012-150233-1a2b3c4d", "1a2b3c4d5e6f1a2b3c4d5e6f1a2b3c4d5e6f1a2b", 2);

        try
        {
            await transport.MarkFinishedAsync(copy, reading, temp.Path, cancellationToken);

            var found = await transport.InspectAsync(copy, cancellationToken: cancellationToken);

            Assert.Equal(CopyMark.Complete, found.Mark);
            Assert.Equal(reading, found.Reading);

            await transport.MarkFinishedAsync(copy, reading with { ReadBy = null, Commit = null }, temp.Path, cancellationToken);

            Assert.Equal(new CopyReading(null, null, 2), (await transport.InspectAsync(copy, cancellationToken: cancellationToken)).Reading);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The tree a finished copy was made from crosses to a host in the request that marks it, is kept in the copy's marker
    /// as it was spelt - through a sync begun after it, which names none, as well - and comes back in the host's listing
    /// of its copies, here as through its agent; a copy finished by a build that sends none names none.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTreeACopyWasMadeFrom_IsMarked_AndListedBack(bool throughAnAgent)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        ISyncTransport transport = throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
        var main = temp.Combine("repo");
        var copy = main + HostCopies.WorktreeSuffix + "feature";
        var reading = new CopyReading(null, null, 0);
        var tree = temp.Combine("work", ".worktrees", "feature");

        async Task<string?> ListedAsync() => Assert.Single(await transport.ListCopiesAsync(main, cancellationToken)).Tree;

        await transport.MarkFinishedAsync(copy, reading, tree, cancellationToken);

        Assert.Equal(tree, await ListedAsync());

        await transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

        Assert.Equal(tree, await ListedAsync());

        await transport.MarkFinishedAsync(copy, reading, tree: null, cancellationToken);

        Assert.Null(await ListedAsync());
    }

    /// <summary>
    /// A create request reads the reading it records as it was spelt after the mark, with the tree it was read from where
    /// it names one - and none where it does not, as a build from before the tree was carried sends it - and refuses one
    /// that arrived in part, with a count that is no number, beside a mark other than complete, or with more after the
    /// tree: the two ends are different builds.
    /// </summary>
    [Fact]
    public void AReadingACreateRequestRecords_IsReadAsSpelt_AndOneInAnotherShapeIsRefused()
    {
        var reading = new CopyReading("20261012-150233-1a2b3c4d", null, 3);
        string[] withTree = ["/copy", "Complete", .. SyncServe.Recording(reading, "/work/repo/.worktrees/feature")];
        string[] withoutTree = ["/copy", "Complete", .. SyncServe.Recording(reading, tree: null)];

        Assert.Null(SyncServe.ReadingIn(["/copy", "Complete"]));
        Assert.Equal(reading, SyncServe.ReadingIn(withTree));
        Assert.Equal("/work/repo/.worktrees/feature", SyncServe.TreeIn(withTree));
        Assert.Equal(reading, SyncServe.ReadingIn(withoutTree));
        Assert.Null(SyncServe.TreeIn(withoutTree));

        foreach (string[] arguments in new[]
        {
            new[] { "/copy", "Complete", "run", "commit" },
            ["/copy", "Complete", "run", "commit", "three"],
            ["/copy", "Unfinished", "run", "commit", "3"],
            ["/copy", "Complete", "run", "commit", "3", "/tree", "more"],
        })
        {
            var refused = Assert.Throws<HarnessException>(() => SyncServe.ReadingIn(arguments));

            Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
            Assert.Contains("The two ends are different builds.", refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A dry run whose plan would delete more of a host's copy than sync.maxDeleteFraction allows prints the plan, as
    /// the bound's refusal sends a reader to it for, and exits as the sync would: refused, in the bound's own words. With
    /// the bound raised past it, the same plan, and 0. A directory the harness did not make, over the bound as well, is
    /// said both ways.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ADryRunOverTheDeleteBound_PrintsThePlan_AndExitsAsTheSyncWould(bool raised, bool unclaimed)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Sync = new SyncConfig { MaxDeleteFraction = raised ? 1 : SyncConfig.DefaultMaxDeleteFraction },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = copy } } },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64") },
        };

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport
            {
                Host = host,
                Os = "linux",
                Processor = "arm64",
                Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
            });

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call => new RecordingTransport(SyncKit.Transport(harness), reports: call.Arg<HostReport>().Host));

        try
        {
            if (unclaimed)
            {
                await MirrorAsync(temp.Path, copy, cancellationToken);
            }
            else
            {
                await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
            }

            Directory.CreateDirectory(Path.Combine(copy, "extra"));

            for (var file = 0; file < 12; file++)
            {
                await File.WriteAllTextAsync(Path.Combine(copy, "extra", $"x{file:00}.txt"), "x\n", cancellationToken);
            }

            var dry = SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), inspector: inspector, transports: transports);
            var outcome = await dry.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: true), [], cancellationToken);

            Assert.Contains("would delete extra/x00.txt", outcome.Details ?? []);
            Assert.True(File.Exists(Path.Combine(copy, "extra", "x00.txt")));

            if (raised && !unclaimed)
            {
                Assert.Equal(HarnessExit.Success, outcome.ExitCode);
                return;
            }

            Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
            Assert.Contains("ssh pi: This sync would delete 12 of the ", outcome.Message, StringComparison.Ordinal);
            Assert.Contains("sync.maxDeleteFraction allows", outcome.Message, StringComparison.Ordinal);

            // The bound's own sentence closes the refusal, and the clause is not said twice: each refusal carries it
            // once, its own.
            Assert.EndsWith(
                unclaimed
                    ? "then run with --dry-run to see the list, or raise sync.maxDeleteFraction."
                    : "then raise sync.maxDeleteFraction or run with --dry-run to see the list.",
                outcome.Message,
                StringComparison.Ordinal);
            Assert.Equal(
                1 + (unclaimed ? 1 : 0),
                System.Text.RegularExpressions.Regex.Matches(outcome.Message, "Nothing was changed.").Count);
            Assert.Equal(unclaimed, outcome.Message.Contains("hold a directory the harness did not create", StringComparison.Ordinal));
            Assert.Equal(unclaimed, outcome.Message.Contains("directory you meant to take over", StringComparison.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The real file system, save that <paramref name="move"/> runs once, as the tree's root is listed again after its
    /// files began to be hashed: as the second look begins, every hash taken.
    /// </summary>
    private sealed class MovesBeforeTheSecondLook(Core.FileSystem.IFileSystem inner, string root, Action move) : PassThroughFileSystem(inner)
    {
        private bool _listed;
        private bool _hashing;
        private bool _moved;

        public override Stream OpenRead(string path)
        {
            // Read once the root was first listed: a file of the tree being hashed, never a setting read before the listing.
            _hashing |= _listed;
            return base.OpenRead(path);
        }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        {
            if (_hashing && !_moved && !recursive
                && string.Equals(Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                _moved = true;
                move();
            }

            _listed |= !recursive
                && string.Equals(Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

            return base.EnumerateFiles(path, recursive);
        }
    }

    /// <summary>The real file system, dating every file to the even second below its time, as a coarse one does.</summary>
    private sealed class CoarseTimes(Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Core.FileSystem.FileStanding? StandingOf(string path)
            => base.StandingOf(path) is { } standing
                ? standing with { Written = Coarse(standing.Written), Created = Coarse(standing.Created) }
                : null;

        private static DateTime? Coarse(DateTime? time)
            => time is { } at ? new DateTime(at.Ticks - (at.Ticks % (2 * TimeSpan.TicksPerSecond)), at.Kind) : null;
    }

    /// <summary>
    /// Writes the source tree's own files into <paramref name="copy"/>, so what a sync would change
    /// there is a delta rather than the whole directory. The deletion bound measures against what the
    /// copy holds, so a copy holding none of the source is over any bound before the case under test
    /// is ever reached.
    /// </summary>
    /// <param name="source">The tree being synced from.</param>
    /// <param name="copy">The directory to fill.</param>
    /// <param name="cancellationToken">Stops the copying.</param>
    private static async Task MirrorAsync(string source, string copy, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(copy);

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);

            if (relative.StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            var destination = Path.Combine(copy, relative);

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await File.WriteAllBytesAsync(destination, await File.ReadAllBytesAsync(file, cancellationToken), cancellationToken);
        }
    }

    /// <summary>
    /// Creates a link, answering whether this machine allowed it. Windows grants the privilege only
    /// under developer mode or elevation, and skipping wherever it is refused runs the test on every
    /// machine that can rather than only on the ones that are not Windows.
    /// </summary>
    private static bool TryLink(string path, string target, bool file = false)
    {
        try
        {
            if (file)
            {
                File.CreateSymbolicLink(path, target);
            }
            else
            {
                Directory.CreateSymbolicLink(path, target);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The far side makes a copy's index hold what it is told, through the real parser: what the asking
    /// machine's sync carried is what a build there fingerprints, each path an argument of its own. A list
    /// naming a blank path is refused and touches nothing: read as fewer, it would unstage what it left out.
    /// </summary>
    [Fact]
    public async Task TheAgentIndexesExactlyWhatItIsTold_AndRefusesAListItCannotRead()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: token);
        Assert.True(created.Succeeded, created.FailureMessage);

        temp.WriteFile(Path.Combine("src", "a.c"), "a\n");
        temp.WriteFile("notes.txt", "n\n");

        async Task<IReadOnlyList<string>> IndexedAsync()
            => [.. (await harness.GitClient.ListIndexAsync(temp.Path, token)).Select(entry => entry.Path)];

        var result = await CliRunner.RunAsync(
            ["sync-serve", SyncServe.Index, SyncServe.OperandsFollow, temp.Path, "src/a.c"],
            token);

        Assert.Equal(HarnessExit.Success, result.ExitCode);
        Assert.Equal(["src/a.c"], await IndexedAsync());

        var refused = await CliRunner.RunAsync(["sync-serve", SyncServe.Index, SyncServe.OperandsFollow, temp.Path, "src/a.c", " "], token);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Contains("The files to index arrived in a shape this build cannot read", refused.StandardError, StringComparison.Ordinal);
        Assert.Equal(["src/a.c"], await IndexedAsync());
    }

    /// <summary>
    /// The far side writes a batch through the real parser, each file its path then its content's base64. One that arrives
    /// a content short, or naming no file at all, is refused and writes nothing - read as fewer files, it would answer as
    /// though every file sent had crossed - and a content that is not base64 is refused naming its file, alone as in a batch.
    /// </summary>
    [Fact]
    public async Task TheAgentWritesTheBatchItIsSent_AndRefusesOneItCannotRead_NamingTheFile()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");

        Directory.CreateDirectory(root);

        string[] Write(string operation, params string[] operands) => ["sync-serve", operation, SyncServe.OperandsFollow, root, .. operands];

        var written = await CliRunner.RunAsync(
            Write(SyncServe.WriteMany, "src/a.c", Convert.ToBase64String("a\n"u8), "@b.txt", Convert.ToBase64String("b\n"u8)),
            token);

        Assert.Equal(HarnessExit.Success, written.ExitCode);
        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(root, "src", "a.c"), token));
        Assert.Equal("b\n", await File.ReadAllTextAsync(Path.Combine(root, "@b.txt"), token));

        foreach (var unreadable in new[] { Write(SyncServe.WriteMany, "c.txt", Convert.ToBase64String("c\n"u8), "d.txt"), Write(SyncServe.WriteMany) })
        {
            var refused = await CliRunner.RunAsync(unreadable, token);

            Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
            Assert.Contains("The files to write arrived in a shape this build cannot read", refused.StandardError, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(root, "c.txt")));

        foreach (var notBase64 in new[] { Write(SyncServe.Write, "e.txt", "not base64!"), Write(SyncServe.WriteMany, "e.txt", "not base64!") })
        {
            var refused = await CliRunner.RunAsync(notBase64, token);

            Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
            Assert.Contains("'e.txt' arrived in a shape this build cannot read", refused.StandardError, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(root, "e.txt")));
    }

    /// <summary>
    /// The far side of every real sync. A host removes its own husks, so the operation has to
    /// survive the wire: an answer that never arrives is the asking machine reporting that nothing
    /// was removed when a directory went.
    /// </summary>
    [Fact]
    public async Task TheAgentRemovesADirectoryTheDeletionEmptied_AndSaysWhatItDid()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        Directory.CreateDirectory(temp.Combine("gone"));
        Directory.CreateDirectory(temp.Combine("kept"));
        await File.WriteAllTextAsync(temp.Combine("kept", "still-here.txt"), "x\n", token);

        var result = await CliRunner.RunAsync(
            ["sync-serve", SyncServe.Prune, SyncServe.OperandsFollow, temp.Path, "gone", "kept"],
            token);

        Assert.Equal(HarnessExit.Success, result.ExitCode);

        var answer = SyncServe.ReadAnswer<SyncPruneAnswer>(result.StandardOutput.Trim());

        Assert.NotNull(answer);

        var went = Assert.Single(answer.Directories, entry => entry.Path == "gone");
        var stayed = Assert.Single(answer.Directories, entry => entry.Path == "kept");

        Assert.True(went.Removed);
        Assert.False(stayed.Removed);
        Assert.Contains("still-here.txt", stayed.Held, StringComparer.Ordinal);

        Assert.False(Directory.Exists(temp.Combine("gone")));
        Assert.True(Directory.Exists(temp.Combine("kept")));
    }

    /// <summary>
    /// An empty name in a manifest or a prune request names nothing: it withholds no path from the manifest, and a prune
    /// takes it for no directory - never for the copy's own root, which the last directory it removed left empty.
    /// </summary>
    [Fact]
    public async Task AnEmptyName_InAManifestOrAPruneRequest_NamesNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var listed = temp.Combine("listed");
        var pruned = temp.Combine("pruned");

        temp.WriteFile("listed/src/app.cs", "// code");
        Directory.CreateDirectory(Path.Combine(pruned, "gone"));

        var manifest = await CliRunner.RunAsync(["sync-serve", SyncServe.Manifest, SyncServe.OperandsFollow, listed, ""], token);
        var prune = await CliRunner.RunAsync(["sync-serve", SyncServe.Prune, SyncServe.OperandsFollow, pruned, "gone", ""], token);

        Assert.Equal((HarnessExit.Success, HarnessExit.Success), (manifest.ExitCode, prune.ExitCode));

        var entries = SyncServe.ReadAnswer<SyncManifestAnswer>(manifest.StandardOutput.Trim());
        var removed = SyncServe.ReadAnswer<SyncPruneAnswer>(prune.StandardOutput.Trim());

        Assert.NotNull(entries);
        Assert.NotNull(removed);
        Assert.Contains(entries.Entries, entry => entry.Path == "src/app.cs");
        Assert.Equal(["gone"], removed.Directories.Select(entry => entry.Path));
        Assert.True(Directory.Exists(pruned), "the prune removed the copy's own root");
    }

    /// <summary>
    /// A dry run exits as the run it previews would. Printing the cost and exiting zero makes
    /// "this checkout needs taking over" indistinguishable from "everything is in step" to anything
    /// reading the code, which is what a dry run is for reading. This changed silently between two
    /// releases and a consumer found it.
    /// </summary>
    [Fact]
    public async Task ADryRunOverAnUnclaimedCopy_SaysARunWouldRefuseIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Directory.CreateDirectory(copy);
            await File.WriteAllTextAsync(Path.Combine(copy, "theirs.txt"), "x\n", cancellationToken);

            var result = await service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(DryRun: true), cancellationToken);

            Assert.True(result.RequiresAdoption);

            // And a copy this tool made says the opposite, so the flag means something.
            var mine = Path.Combine(temp.Path, "..", "mine-" + Guid.NewGuid().ToString("N")[..8]);

            try
            {
                await service.SyncAsync(temp.Path, SyncKit.Transport(harness), mine, new SyncOptions(), cancellationToken);

                var again = await service.SyncAsync(
                    temp.Path, SyncKit.Transport(harness), mine, new SyncOptions(DryRun: true), cancellationToken);

                Assert.False(again.RequiresAdoption);
            }
            finally
            {
                SyncKit.DeleteIfPresent(mine);
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The side that is written reads its tree through the rule the sending side reads its own with:
    /// a host's connection data, lock and each action's scratch are never listed, so never offered
    /// for deletion nor described to the machine that asked, while its actions are - so one the tree
    /// no longer has can be removed there.
    /// </summary>
    [Fact]
    public async Task AHostsManifest_ListsItsActions_AndNeverItsOwnState()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("src", "a.c"), "int a;");
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "probe", "probe.yml"), "name: probe\n");
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "probe", "build", "run-1", "leg", "x.o"), "x");
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "probe", "artifacts", "run-1", "leg", "kept.txt"), "x");
        temp.WriteFile(Path.Combine(".harness-config", "sshItems", "vps", ".env"), "HOST=example.invalid\n");
        temp.WriteFile(Path.Combine(".harness-config", "lock.json"), "{}");

        var manifest = await SyncKit.Transport(harness).ReadManifestAsync(temp.Path, [], TestContext.Current.CancellationToken);

        Assert.Equal(
            [".harness-config/runner/actions/probe/probe.yml", "src/a.c"],
            manifest.Entries.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A sync that cannot ask git what it ignores in the tree is refused, as a failure, before anything is carried: read
    /// as a tree git ignores nothing in, every build directory and local file in it would be copied to a host.
    /// </summary>
    [Fact]
    public async Task ASyncWhereGitCannotSayWhatItIgnores_IsRefused_CarryingNothing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["ls-files", "--others", "--ignored", ..] ? new GitCommandResult(128, string.Empty, "fatal: the index is locked") : null,
        };

        try
        {
            var refusal = await Assert.ThrowsAsync<HarnessException>(
                () => SyncKit.Service(harness, git: git).SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(HarnessExit.CommandFailed, refusal.ExitCode);
            Assert.StartsWith("What git ignores in '", refusal.Message, StringComparison.Ordinal);
            Assert.EndsWith(
                "' could not be listed, so a sync cannot tell which files are local to this machine: fatal: the index is locked",
                refusal.Message,
                StringComparison.Ordinal);
            Assert.False(Directory.Exists(copy));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// What git ignores is asked of the tree being synced, never of the main checkout it is a worktree of: a worktree
    /// whose rules differ leaves behind what its own rules ignore, and carries what only the main checkout's would.
    /// </summary>
    [Fact]
    public async Task AWorktreeSync_LeavesBehindWhatTheWorktreesOwnRulesIgnore_NotTheMainCheckouts()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var copy = Path.GetFullPath(SyncKit.CopyPath(temp));

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);

            // The main checkout ignores a directory of drafts, which holds something there.
            temp.WriteFile(".gitignore", "build/\ndrafts/\n");
            temp.WriteFile(Path.Combine("drafts", "main.txt"), "the main checkout's\n");

            // The worktree's own rules say otherwise: its notes are local to it, and its drafts are not.
            File.WriteAllText(Path.Combine(worktree, ".gitignore"), "build/\n*.local\n");
            File.WriteAllText(Path.Combine(worktree, "notes.local"), "mine\n");
            Directory.CreateDirectory(Path.Combine(worktree, "drafts"));
            File.WriteAllText(Path.Combine(worktree, "drafts", "kept.txt"), "carried\n");

            await service.SyncAsync(worktree, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")));
            Assert.False(File.Exists(Path.Combine(copy, "notes.local")), "what the worktree's own rules ignore was carried");
            Assert.True(File.Exists(Path.Combine(copy, "drafts", "kept.txt")), "what only the main checkout's rules ignore was left behind");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(worktree);
        }
    }

    private static async Task<(HarnessFactory Harness, ISyncService Service)> PrepareAsync(
        TempDirectory temp,
        CancellationToken cancellationToken)
    {
        var harness = new HarnessFactory();

        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "a\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "b.c"), "b\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".gitignore"), "build/\n", cancellationToken);

        await harness.InitializeHarnessAsync(temp.Path, cancellationToken, new HarnessConfig());
        await harness.CommitAllAsync(temp.Path, "initial", cancellationToken);

        // The host-facing collaborators are substitutes: every test here syncs into a directory on
        // this machine, which is the same transport a host runs on its own side, so nothing in these
        // tests should be able to reach a host by accident.
        var service = SyncKit.Service(harness);

        return (harness, service);
    }
}
