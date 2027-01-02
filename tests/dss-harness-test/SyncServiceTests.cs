using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration;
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
            await using var agent = SyncKit.AgentHere(harness);
            var result = await service.SyncAsync(temp.Path, agent, copy, new SyncOptions(), cancellationToken);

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
        await using ISyncTransport reached = throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
        ISyncTransport Transport() => reached;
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

        await using var transport = new RecordingTransport(SyncKit.AgentHere(harness, pieceBytes: 4))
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
    /// A file to be carried that a link took the place of since the tree was read is a file the tree no longer holds as it
    /// was read - its reading reads through no link - so the sync stops as for a tree that moved, saying it was removed,
    /// and what the link leads to is never read. Red where a link there was said a file that could not be read.
    /// </summary>
    [Fact]
    public async Task AFileALinkTookThePlaceOfSinceItWasRead_IsSaidRemoved()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var b = Path.Combine(temp.Path, "src", "b.c");

        try
        {
            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);

            File.Move(b, elsewhere.Combine("b.c"));

            if (!TryLink(b, elsewhere.Combine("b.c"), file: true))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            var moved = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal((LegExit.InputsMoved, SyncKit.Moved(HostId.Local, "src/b.c", "was removed", copy)), (moved.ExitCode, moved.Message));
            Assert.False(File.Exists(Path.Combine(copy, "src", "b.c")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A file to be carried that is there and cannot be read - another program holds it, this account may not read it, the
    /// system aborted the read - stops the sync with the one refusal of a file a sync could not read, which gives its legs
    /// <c>unmeasured</c>, naming it with why and what to wait for, and is never said removed: nothing says the tree moved, so
    /// the same run again, once it can be read, makes the copy whole.
    /// </summary>
    [Theory]
    [InlineData("held", "another program holds it (The file is in use).", "Run again once that program has let it go.")]
    [InlineData("denied", "Access to the path is denied.", "Run again once it can be read.")]
    [InlineData("aborted", "the system ended the call.", "Run again once it can be read.")]
    public async Task AFileThatCannotBeRead_StopsTheSync_SayingWhy_AndIsNeverSaidRemoved(string how, string why, string again)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        var unread = SyncKit.Service(harness, local: SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new Unopened("a.c", UnreadAs(how)))));

        try
        {
            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);
            var stopped = await Assert.ThrowsAsync<HarnessException>(() => unread.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(
                (LegExit.InputsMoved, true, $"{HostId.Local}: 'src/a.c' could not be read to be carried to '{copy}', so that copy cannot be made the tree that was read: "
                    + $"{why} It is left part made, and marked so: nothing runs against it until a sync finishes it. {again}"),
                (stopped.ExitCode, stopped.Unmeasured, stopped.Message));
            Assert.True((await service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A file or a directory of the tree that is there and cannot be read as the tree is read stops its sync with the very
    /// refusal a file that could not be read to be carried does: named, with why and what to wait for, and unmeasured -
    /// whichever of the reading's two looks met it, and a listing the system ends part way said of the directory, never of
    /// the file listed before it. Raised as it came, it read as a defect in this tool, and its legs were <c>poisoned</c>.
    /// </summary>
    [Theory]
    [InlineData("held", "src/a.c", 1, "'src/a.c' could not be read in '{0}': another program holds it (The file is in use). Run again once that program has let it go.")]
    [InlineData("denied", "src/a.c", 1, "'src/a.c' could not be read in '{0}': Access to the path is denied. Run again once it can be read.")]
    [InlineData("aborted", "src/a.c", 1, "'src/a.c' could not be read in '{0}': the system ended the call. Run again once it can be read.")]
    [InlineData("failed", "src", 1, "'src' could not be read in '{0}': The device is not ready. Run again once it can be read.")]
    [InlineData("denied", "src", 2, "'src' could not be read in '{0}': Access to the path is denied. Run again once it can be read.")]
    [InlineData("denied", "", 1, "'{0}' could not be read: Access to the path is denied. Run again once it can be read.")]
    public async Task AFileOfTheTreeThatCannotBeRead_IsTheSameRefusal_AsTheTreeIsRead(string how, string path, int time, string said)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var service = SyncKit.Service(harness, fileSystem: new UnreadAt(harness.FileSystem, Path.Combine([temp.Path, .. path.Split('/')]), UnreadAs(how), time));

        var unread = await Assert.ThrowsAsync<HarnessException>(() => service.ReadSourceAsync(temp.Path, cancellationToken));

        Assert.Equal((LegExit.InputsMoved, true, string.Format(CultureInfo.InvariantCulture, said, temp.Path)), (unread.ExitCode, unread.Unmeasured, unread.Message));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, unread.Message), Verdicts.ForFailure(unread));
    }

    /// <summary>
    /// The tree's configuration, whose bytes are read once it is parsed, is a file of the tree as any other: one that cannot
    /// be read then is the same refusal, one that went by then - nothing there, or a directory in its place - or ended short
    /// as it was read, a tree that moved.
    /// </summary>
    [Theory]
    [InlineData("denied", "'.harness-config/config.json' could not be read in '{0}': Access to the path is denied. Run again once it can be read.")]
    [InlineData("gone", "'{0}' changed while it was read: '.harness-config/config.json' went. Let it settle, then run again.")]
    [InlineData("directory", "'{0}' changed while it was read: '.harness-config/config.json' went. Let it settle, then run again.")]
    [InlineData("cut", "'{0}' changed while it was read: '.harness-config/config.json' was written. Let it settle, then run again.")]
    public async Task TheConfigurationOfATree_IsReadAsItsOtherFilesAre(string how, string said)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var service = SyncKit.Service(harness, local: how == "denied"
            ? SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new Unopened("config.json", UnreadAs(how))))
            : Answering(SyncKit.Transport(harness), HarnessLayout.ConfigFileRelative, how));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.ReadSourceAsync(temp.Path, cancellationToken));

        Assert.Equal(
            (LegExit.InputsMoved, how == "denied", string.Format(CultureInfo.InvariantCulture, said, temp.Path)),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
    }

    /// <summary>
    /// A configuration reached through a link - the file itself one, or its directory - which the loading followed and the
    /// sync never reads through, is no tree that moved and no failure of the machine: the same run meets it again, so the
    /// copy is refused (13), naming the link. Red where the reader's one flag took a link for a file that went, and every run
    /// said the tree moved while it was read.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConfigurationReachedThroughALink_RefusesTheCopyNamingTheLink_NeverATreeThatMoved(bool directory)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, service) = await PrepareAsync(temp, cancellationToken);
        var configuration = Path.Combine(temp.Path, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var link = directory ? temp.Combine(HarnessLayout.DirectoryName) : configuration;

        if (directory)
        {
            Directory.Move(link, elsewhere.Combine(HarnessLayout.DirectoryName));
        }
        else
        {
            File.Move(configuration, elsewhere.Combine(HarnessLayout.ConfigFileName));
        }

        if (!TryLink(link, directory ? elsewhere.Combine(HarnessLayout.DirectoryName) : elsewhere.Combine(HarnessLayout.ConfigFileName), file: !directory))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.ReadSourceAsync(temp.Path, cancellationToken));
        var said = $"'{HarnessLayout.ConfigFileRelative}' could not be read in '{temp.Path}': '{configuration}' is reached through the link '{link}', "
            + "which the tool never follows in a place an isolated process writes.";

        Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
        Assert.True(
            File.Exists(directory ? elsewhere.Combine(HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName) : elsewhere.Combine(HarnessLayout.ConfigFileName)),
            "What the link leads to was touched.");
    }

    /// <summary>
    /// A file that ended short as it was read to be carried was written since the tree was read, as one whose bytes hash to
    /// something else was: a tree that moved, never a file that could not be read, which is there as the tree's reading
    /// has it.
    /// </summary>
    [Fact]
    public async Task AFileCutShortAsItIsCarried_IsATreeThatMoved_NeverOneNotToBeRead()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var service = SyncKit.Service(harness, local: Answering(SyncKit.Transport(harness), "src/a.c", "cut"));

        try
        {
            var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);
            var moved = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(reading, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(
                (LegExit.InputsMoved, false, $"{HostId.Local}: 'src/a.c' changed after the tree was read for this command, before it was carried to '{copy}', so that copy "
                    + "cannot be made the tree that was read. It is left part made, and marked so: nothing runs against it until a sync finishes it. Let the tree settle, then run again."),
                (moved.ExitCode, moved.Unmeasured, moved.Message));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A file of a copy that cannot be read, or that went, as what the copy holds is read is a copy nobody can compare: the
    /// same refusal, naming the copy - its reading answers for no tree having stood still - and the same from a host, whose
    /// agent answers it by its exit code. A copy's other failures on a host are no such refusal.
    /// </summary>
    [Theory]
    [InlineData("denied", "Access to the path is denied.")]
    [InlineData("gone", "It is not there.")]
    public async Task AFileOfACopyThatCannotBeRead_IsTheSameRefusal_HereAndFromAHost(string how, string why)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("src", "a.c"), "a\n");

        var unread = await Assert.ThrowsAsync<HarnessException>(() => SyncKit
            .Transport(harness, new UnreadAt(harness.FileSystem, temp.Combine("src", "a.c"), UnreadAs(how), 1))
            .ReadManifestAsync(temp.Path, [], cancellationToken));

        Assert.Equal(
            (LegExit.InputsMoved, true, $"'src/a.c' could not be read in '{temp.Path}': {why} Run again once it can be read."),
            (unread.ExitCode, unread.Unmeasured, unread.Message));

        foreach (var exit in new[] { unread.ExitCode, HarnessExit.CommandFailed })
        {
            var host = new RemoteSyncTransport(
                HostId.Ssh("vps"),
                new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
                new ScriptedHostCommands((_, command) => HostResults.Finished(command, exit, unread.Message + "\n")),
                harness.Output);
            var answered = await Assert.ThrowsAsync<HarnessException>(() => host.ReadManifestAsync("/home/dev/repo", [], cancellationToken));

            Assert.Equal((exit, exit == LegExit.InputsMoved), (answered.ExitCode, answered.Unmeasured));
            Assert.Contains(unread.Message, answered.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// What <paramref name="how"/> says the reading of a file ends by: <c>held</c> as each system says another open's hold -
    /// Windows' sharing violation, and the lock .NET asks for elsewhere - <c>gone</c> as it says one that is not there, and
    /// any other as <see cref="RaisingStream.Raised"/> does.
    /// </summary>
    private static Exception UnreadAs(string how) => how switch
    {
        "held" => new IOException("The file is in use.", OperatingSystem.IsWindows() ? unchecked((int)0x80070020) : OperatingSystem.IsMacOS() ? 35 : 11),
        "gone" => new FileNotFoundException("It is not there."),
        _ => RaisingStream.Raised(how),
    };

    /// <summary>
    /// <paramref name="local"/>, but that its read of <paramref name="path"/> answers as the local transport does of a file
    /// that went (<c>gone</c>), or of one that ended short as it was read (<c>cut</c>).
    /// </summary>
    private static ISyncTransport Answering(LocalSyncTransport local, string path, string how)
    {
        var answering = Substitute.For<ISyncTransport>();

        answering.Host.Returns(local.Host);
        answering.PieceBytes.Returns(local.PieceBytes);
        answering.ReadFileAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<string>(1) == path
                ? Task.FromException<SyncFilePiece>(new HarnessException(HarnessExit.CommandFailed, $"'{path}' is {how}.") { NoFile = how switch { "gone" => NoFileReason.Nothing, "directory" => NoFileReason.Directory, _ => NoFileReason.None }, Changed = how == "cut" })
                : local.ReadFileAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<long>(2), call.ArgAt<int>(3), call.ArgAt<CancellationToken>(4)));

        return answering;
    }

    /// <summary>
    /// The file system, but that it ends the opening of the file at <paramref name="at"/>, or the listing of the directory
    /// there once it has listed what it holds, as <paramref name="raised"/> says: the <paramref name="time"/>th it is asked.
    /// </summary>
    private sealed class UnreadAt(IFileSystem inner, string at, Exception raised, int time) : HeldThrough(inner, new Native(at, raised, time))
    {
        private sealed class Native(string at, Exception raised, int time) : PassThroughNative
        {
            private int _asked;

            public override Microsoft.Win32.SafeHandles.SafeFileHandle OpenFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path)
                => Asked(path) ? throw raised : base.OpenFile(parent, name, path);

            public override IReadOnlyList<HeldName> Entries(Microsoft.Win32.SafeHandles.SafeFileHandle directory, string path)
            {
                var held = base.Entries(directory, path);

                return Asked(path) ? throw raised : held;
            }

            private bool Asked(string path) => SamePlace(path, at) && ++_asked == time;
        }
    }

    /// <summary>Whether two paths spell one place, whatever the letter case and a separator at the end.</summary>
    private static bool SamePlace(string path, string other)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(other)), StringComparison.OrdinalIgnoreCase);

    /// <summary>This system's way of acting on held directories, but that it ends the opening of <paramref name="file"/> as <paramref name="raised"/> says.</summary>
    private sealed class Unopened(string file, Exception raised) : PassThroughNative
    {
        public override Microsoft.Win32.SafeHandles.SafeFileHandle OpenFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path)
            => name == file ? throw raised : base.OpenFile(parent, name, path);
    }

    /// <summary>
    /// A copy that cannot be written into - another program holds what is there, the disk is full - refuses the write
    /// wherever the sync writes: its root made, its marker, a piece of the history kept in its repository, a whole file, a
    /// piece of one and one put in place from its pieces, each with the one refusal of a copy that could not be written: its
    /// legs <c>unmeasured</c>, never <c>failed</c> nor <c>poisoned</c>, naming the file, the copy and why, and what to wait
    /// for; a host's agent answers it by the same code. Red at each site that decided it alone: a root that could not be made
    /// was a configuration's refusal, a marker or a history piece a finding about the code.
    /// </summary>
    [Theory]
    [InlineData("held", "file")]
    [InlineData("full", "file")]
    [InlineData("held", "piece")]
    [InlineData("full", "piece")]
    [InlineData("held", "place")]
    [InlineData("full", "place")]
    [InlineData("held", "root")]
    [InlineData("full", "root")]
    [InlineData("held", "marker")]
    [InlineData("full", "marker")]
    [InlineData("held", "history")]
    [InlineData("full", "history")]
    public async Task ACopyThatCannotBeWrittenInto_IsUnmeasured_WhereverTheSyncWritesIt(string how, string site)
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var raised = how == "held"
            ? new IOException("The file is in use.", OperatingSystem.IsWindows() ? unchecked((int)0x80070020) : OperatingSystem.IsMacOS() ? 35 : 11)
            : new IOException("There is not enough space on the disk.", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
        var why = how == "held"
            ? "another program holds it (The file is in use). Run again once that program has let it go."
            : "There is not enough space on the disk. Run again once it can be written.";
        var unwritable = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new Uncreated(raised)));
        var pack = new string('a', 40);

        if (site == "place")
        {
            await SyncKit.Transport(harness).WritePieceAsync(copy.Path, "out/a.txt", FileContentHash.Of("a"u8), 0, "a"u8.ToArray(), cancellationToken);
        }
        else if (site == "history")
        {
            await harness.RunGitAsync(copy.Path, ["init", "--quiet", "."], cancellationToken);
        }

        Func<Task> write = site switch
        {
            "file" => () => unwritable.WriteFileAsync(copy.Path, "out/a.txt", "a"u8.ToArray(), cancellationToken),
            "piece" => () => unwritable.WritePieceAsync(copy.Path, "out/a.txt", SyncKit.AnyContent, 0, "a"u8.ToArray(), cancellationToken),
            "place" => () => unwritable.PlacePiecesAsync(copy.Path, "out/a.txt", new FileContent(1, FileContentHash.Of("a"u8)), cancellationToken),
            "root" => () => SyncKit.Transport(harness, new Unmade(harness.FileSystem, raised)).CreateRootAsync(copy.Combine("copy"), CopyMark.Unfinished, cancellationToken),
            "marker" => () => unwritable.CreateRootAsync(copy.Path, CopyMark.Unfinished, cancellationToken),
            _ => () => new GitClient(harness.ProcessRunner, harness.Output, harness.Windows, localVariables: harness.LocalVariables, fileSystem: new HeldThrough(harness.FileSystem, new Uncreated(raised)))
                .ReceiveHistoryAsync(copy.Path, pack, 0, [1], cancellationToken),
        };
        var said = site switch
        {
            "file" => $"'out/a.txt' could not be written to '{copy.Path}': {why}",
            "piece" => $"A piece of 'out/a.txt' could not be kept in '{copy.Path}' until the rest of it arrives: {why}",
            "place" => $"'out/a.txt' could not be put in place in '{copy.Path}' from its pieces: {why}",
            "root" => $"'{copy.Combine("copy")}' could not be created: {why}",
            "marker" => $"'{Path.Combine(copy.Path, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName)}', which records how '{copy.Path}' came to be "
                + $"and whether its last sync finished, could not be written: {why}",
            _ => $"A piece of the history sent to '{copy.Path}' could not be kept at '{Path.Combine(copy.Path, ".git", "dssharness-incoming", pack)}': {why}",
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(write);

        Assert.Equal((LegExit.InputsMoved, true, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, said), Verdicts.ForFailure(refused));
    }

    /// <summary>
    /// A link a copy holds on the way to where a write lands - a whole file, a piece kept aside, one put in place from its
    /// pieces - is no failure of the machine: the same run meets it again, so the copy is refused (13), the write refused
    /// naming the link, and nothing is written through it. Red where a site decided it alone: a piece's write took the link for a
    /// full disk, and its legs were run again for ever.
    /// </summary>
    [Theory]
    [InlineData("file")]
    [InlineData("piece")]
    [InlineData("place")]
    public async Task ALinkOnTheWayOfAWriteIntoACopy_RefusesTheCopy_NeverUnmeasured(string site)
    {
        using var copy = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = SyncKit.Transport(new HarnessFactory());
        var file = copy.Combine("out", "a.txt");
        var pieces = Path.Combine(copy.Path, HarnessLayout.SyncPiecesDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), FileContentHash.OfText("out/a.txt"), SyncKit.AnyContent);

        if (site == "place")
        {
            await transport.WritePieceAsync(copy.Path, "out/a.txt", FileContentHash.Of("a"u8), 0, "a"u8.ToArray(), cancellationToken);
        }

        var link = site == "piece" ? copy.Combine(HarnessLayout.DirectoryName) : copy.Combine("out");

        if (!TryLink(link, hidden.Path))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => site switch
        {
            "file" => transport.WriteFileAsync(copy.Path, "out/a.txt", "a"u8.ToArray(), cancellationToken),
            "piece" => transport.WritePieceAsync(copy.Path, "out/a.txt", SyncKit.AnyContent, 0, "a"u8.ToArray(), cancellationToken),
            _ => transport.PlacePiecesAsync(copy.Path, "out/a.txt", new FileContent(1, FileContentHash.Of("a"u8)), cancellationToken),
        });
        var through = $"'{(site == "piece" ? pieces : file)}' is reached through the link '{link}', which the tool never follows in a place an isolated process writes.";
        var said = site switch
        {
            "file" => $"'out/a.txt' could not be written to '{copy.Path}': {through}",
            "piece" => $"A piece of 'out/a.txt' could not be kept in '{copy.Path}' until the rest of it arrives: {through}",
            _ => $"'out/a.txt' could not be put in place in '{copy.Path}' from its pieces: {through}",
        };

        Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
        Assert.Empty(Directory.EnumerateFileSystemEntries(hidden.Path));
    }

    /// <summary>
    /// What stands on the way of a copy's own writes - its root, its marker, the history kept in its repository, the pieces
    /// a file is put in place from - is told as what it is, as it is below them: a file where a directory is to be refuses
    /// the copy (13) with its remedy, a link at '.git' refuses it naming the link, nothing written through it - nor where a
    /// '.git' file has git keep the history outside the copy. Running again meets
    /// either again, so neither is the machine's failure. Red where the root and the marker were made through a writer
    /// that told no kind - a full disk's refusal, its legs run again for ever - where the history followed the link, and
    /// where the pieces' file was read as nothing arrived.
    /// </summary>
    [Theory]
    [InlineData("root")]
    [InlineData("piece-root")]
    [InlineData("file-root")]
    [InlineData("marker")]
    [InlineData("history")]
    [InlineData("history-later")]
    [InlineData("history-elsewhere")]
    [InlineData("pieces")]
    public async Task WhatStandsOnTheWayOfACopysOwnWrites_IsToldAsWhatItIs_TheCopyRefused(string site)
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.Transport(harness);
        var copy = site is "root" or "piece-root" or "file-root" ? temp.Combine("notes", "copy") : temp.Path;
        var harnessDirectory = temp.Combine(HarnessLayout.DirectoryName);
        var marker = Path.Combine(harnessDirectory, LocalSyncTransport.MarkerFileName);
        var pieces = Path.Combine(temp.Path, HarnessLayout.SyncPiecesDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), FileContentHash.OfText("out/a.txt"), FileContentHash.Of("a"u8));
        var pack = new string('a', 40);
        var kept = Path.Combine(temp.Path, ".git", "dssharness-incoming");
        var elsewhere = Path.Combine(hidden.Path, ".git", "dssharness-incoming", pack);

        switch (site)
        {
            case "root" or "piece-root" or "file-root":
                temp.WriteFile("notes", "a file, not a directory\n");
                break;
            case "marker" or "pieces":
                temp.WriteFile(HarnessLayout.DirectoryName, "a file, not a directory\n");
                break;
            case "history-elsewhere":
                // '.git' a file naming another repository's, which git itself reads.
                await harness.RunGitAsync(hidden.Path, ["init", "--quiet", "."], cancellationToken);
                temp.WriteFile(".git", $"gitdir: {Path.Combine(hidden.Path, ".git").Replace('\\', '/')}\n");
                break;
            default:
                // '.git' a link to another repository's, which git itself follows.
                await harness.RunGitAsync(hidden.Path, ["init", "--quiet", "."], cancellationToken);

                if (!TryLink(temp.Combine(".git"), Path.Combine(hidden.Path, ".git")))
                {
                    Assert.Skip("Creating a link needs a privilege this machine did not grant.");
                }

                break;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => site switch
        {
            "root" or "marker" => transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken),
            "piece-root" => transport.WritePieceAsync(copy, "out/a.txt", SyncKit.AnyContent, 0, "a"u8.ToArray(), cancellationToken),
            "file-root" => transport.WriteFileAsync(copy, "out/a.txt", "a"u8.ToArray(), cancellationToken),
            "pieces" => transport.PlacePiecesAsync(copy, "out/a.txt", new FileContent(1, FileContentHash.Of("a"u8)), cancellationToken),
            _ => new GitClient(harness.ProcessRunner, harness.Output, harness.Windows, localVariables: harness.LocalVariables, fileSystem: harness.FileSystem)
                .ReceiveHistoryAsync(copy, pack, site == "history-later" ? 1 : 0, [1], cancellationToken),
        });
        var remedy = "Remove what is there, then run again.";
        var said = site switch
        {
            "root" => $"'{copy}' could not be created: Could not find a part of the path '{copy}': '{temp.Combine("notes")}' is no directory. {remedy}",
            "piece-root" => $"A piece of 'out/a.txt' could not be kept in '{copy}' until the rest of it arrives: Could not find a part of the path "
                + $"'{copy}': '{temp.Combine("notes")}' is no directory. {remedy}",
            "file-root" => $"'out/a.txt' could not be written to '{copy}': Could not find a part of the path '{copy}': '{temp.Combine("notes")}' is no directory. {remedy}",
            "marker" => $"'{marker}', which records how '{copy}' came to be and whether its last sync finished, could not be written: "
                + $"Could not find a part of the path '{marker}': '{harnessDirectory}' is no directory. {remedy}",
            "pieces" => $"'out/a.txt' could not be put in place in '{copy}' from its pieces: Could not find a part of the path '{pieces}': "
                + $"'{harnessDirectory}' is no directory. {remedy}",
            "history-later" => $"A piece of the history sent to '{copy}' could not be kept at '{Path.Combine(kept, pack)}': '{Path.Combine(kept, pack)}' is "
                + $"reached through the link '{temp.Combine(".git")}', which the tool never follows in a place an isolated process writes.",
            "history-elsewhere" => $"A piece of the history sent to '{copy}' could not be kept at '{elsewhere}': Could not find a part of the "
                + $"path '{elsewhere}': '{temp.Combine(".git")}' is no directory. {remedy}",
            _ => $"'{kept}', where an earlier pack sent to '{copy}' was kept, could not be cleared for this one: '{kept}' is reached "
                + $"through the link '{temp.Combine(".git")}', which the tool never follows in a place an isolated process writes.",
        };

        Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
        Assert.False(Directory.Exists(Path.Combine(hidden.Path, ".git", "dssharness-incoming")));
    }

    /// <summary>
    /// A copy whose '.git' is a link is refused before any git command the sync runs on it - reading what it holds, making
    /// it a repository, a piece of the history sent to it, its HEAD moved, its index written - at the copy's one door to git:
    /// the copy is refused (13) naming the link, and nothing of the repository it leads to is read for it or written. Red where a
    /// command was run there, through the link, and the other repository's index, HEAD or packs became the copy's.
    /// </summary>
    [Theory]
    [InlineData("inspect")]
    [InlineData("init")]
    [InlineData("history")]
    [InlineData("take")]
    [InlineData("index")]
    public async Task ACopyWhoseGitDirectoryIsALink_IsRunNoGitCommand_TheCopyRefused(string site)
    {
        using var copy = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.Transport(harness);
        var git = copy.Combine(".git");
        var wanted = new GitHistoryWanted(new string('c', 40), Whole: false, "sha1", []);

        await harness.RunGitAsync(hidden.Path, ["init", "--quiet", "."], cancellationToken);
        copy.WriteFile("a.txt", "a");

        if (!TryLink(git, Path.Combine(hidden.Path, ".git")))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => site switch
        {
            "inspect" => transport.InspectAsync(copy.Path, wanted, cancellationToken),
            "init" => transport.InitialiseRepositoryAsync(copy.Path, GitHistoryWanted.DefaultObjectFormat, cancellationToken),
            "history" => transport.SendHistoryAsync(copy.Path, new string('a', 40), 0, [1], cancellationToken),
            "take" => transport.TakeHistoryAsync(copy.Path, new GitHistoryTaken(wanted, null, null), cancellationToken),
            _ => transport.IndexAsync(copy.Path, ["a.txt"], cancellationToken),
        });
        var said = $"git was not run in '{copy.Path}', whose repository is its '.git': '{git}' is reached through the link '{git}', "
            + "which the tool never follows in a place an isolated process writes.";

        Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
        Assert.False(File.Exists(Path.Combine(hidden.Path, ".git", "index")));
        Assert.False(Directory.Exists(Path.Combine(hidden.Path, ".git", "dssharness-incoming")));
    }

    /// <summary>
    /// A copy git could not make a repository of - with the format the tree's own names its objects by, and again without it -
    /// is refused (13) in git's own words, naming the copy: what kept git from it stands in the copy's way, no command the copy
    /// was for failed, and the same run meets it again - a refusal of the run, never a leg's failure (20), which is a wrapped
    /// command's alone. Red where the refusal kept git's failure's code.
    /// </summary>
    [Fact]
    public async Task ACopyGitCouldNotMakeARepositoryOf_IsRefusedInGitsWords_NeverALegsFailure()
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var inits = 0;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments =>
            {
                if (arguments is not ["init", ..])
                {
                    return null;
                }

                inits++;
                return new GitCommandResult(128, string.Empty, "fatal: cannot mkdir .git: Permission denied");
            },
        };

        copy.WriteFile("a.txt", "a");

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness, git: git).InitialiseRepositoryAsync(copy.Path, GitHistoryWanted.DefaultObjectFormat, cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, false, $"'{copy.Path}' could not be made a git repository, which the harness there needs to find anything: fatal: cannot mkdir .git: Permission denied. "
                + $"The copy at '{copy.Path}' cannot be made until git answers there."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));

        // Asked with the tree's format, then without it, as a git that knows only one way to name objects is: twice, no more.
        Assert.Equal(2, inits);
        Assert.False(Directory.Exists(copy.Combine(".git")));
    }

    /// <summary>
    /// Git failing run on a copy, past its door - its index, asked of a copy git finds no repository of its own, the history
    /// it was sent, which git will not index as a pack, where the copy's repository is, what its history holds, or a piece
    /// of a pack kept there - is what stands in the copy's way: refused (13) naming the copy with git's
    /// words, through the one owner of every git run on a copy (SyncRefusals.RunOnTheCopyAsync), a refusal of the run - never
    /// a leg's failure (20), which is a wrapped command's alone. Red where any kept git's failure's code.
    /// </summary>
    /// <param name="run">What git was run for on the copy: its index, taking the history sent, or the question git fails at.</param>
    [Theory]
    [InlineData("index")]
    [InlineData("pack")]
    [InlineData(nameof(IGitClient.GetLocationAsync))]
    [InlineData(nameof(IGitClient.ReadHistoryAsync))]
    [InlineData(nameof(IGitClient.ReceiveHistoryAsync))]
    public async Task GitFailingOnACopy_IsRefusedNamingTheCopy_NeverALegsFailure(string run)
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.Transport(harness);

        copy.WriteFile("a.txt", "a");

        Task Failing()
        {
            if (run == "index")
            {
                // No repository of its own: git finds the copy in none, so nothing could be staged there.
                return transport.IndexAsync(copy.Path, ["a.txt"], cancellationToken);
            }

            return run == "pack" ? SendThenTakeAsync() : AskedAsync();
        }

        async Task AskedAsync()
        {
            var failing = SyncKit.Transport(harness, git: new InterceptingGitClient(harness.GitClient)
            {
                CopyFailure = asked => asked == run ? DssHarness.Core.Git.GitFailure.Of("fatal: the repository is corrupt") : null,
            });

            await transport.InitialiseRepositoryAsync(copy.Path, GitHistoryWanted.DefaultObjectFormat, cancellationToken);

            await (run == nameof(IGitClient.ReceiveHistoryAsync)
                ? failing.SendHistoryAsync(copy.Path, new string('a', 40), 0, "a piece"u8.ToArray(), cancellationToken)
                : failing.InspectAsync(copy.Path, cancellationToken: cancellationToken));
        }

        async Task SendThenTakeAsync()
        {
            var pack = new string('a', 40);

            await transport.InitialiseRepositoryAsync(copy.Path, GitHistoryWanted.DefaultObjectFormat, cancellationToken);

            await transport.SendHistoryAsync(copy.Path, pack, 0, "no pack at all"u8.ToArray(), cancellationToken);
            await transport.TakeHistoryAsync(
                copy.Path,
                new GitHistoryTaken(new GitHistoryWanted(new string('c', 40), Whole: false, GitHistoryWanted.DefaultObjectFormat, []), pack, null),
                cancellationToken);
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(Failing);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.EndsWith($". The copy at '{copy.Path}' cannot be made until git answers there.", refused.Message, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.FileFailed, Assert.IsType<HarnessException>(refused.InnerException).ExitCode);
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
    }

    /// <summary>
    /// On a copy whose file system finds names in any case, a directory the copy spells otherwise than the tree in case alone
    /// - one, or one inside another - is renamed by the sync to the tree's spelling before anything is written, said, and what
    /// the tree changed below it written there: the copy matches the tree, what it held unchanged never written again, and the
    /// next sync has nothing to do. Red where the copy kept its own spelling: the writes landed under it, and the copy
    /// differed from the tree on every run - failed by the verification where the file system folds case, the tree's
    /// spelling made beside the copy's where it does not.
    /// </summary>
    /// <param name="spelt">The copy's spelling of the tree's 'src/sub'.</param>
    [Theory]
    [InlineData("Src/sub")]
    [InlineData("SRC/Sub")]
    public async Task ADirectoryTheCopySpellsOtherwiseInCaseAlone_IsRenamedByTheSync_AndTheNextSyncHasNothingToDo(string spelt)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        Directory.CreateDirectory(Path.Combine(temp.Path, "src", "sub"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "sub", "c.c"), "c\n", cancellationToken);
        await harness.CommitAllAsync(temp.Path, "sub", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            // The copy spelt otherwise, inside first, each through a name of its own so a file system that folds case renames it.
            var names = spelt.Split('/');

            Respell(Path.Combine(copy, "src", "sub"), Path.Combine(copy, "src", names[1]));
            Respell(Path.Combine(copy, "src"), Path.Combine(copy, names[0]));

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "sub", "c.c"), "changed\n", cancellationToken);
            await harness.CommitAllAsync(temp.Path, "changed", cancellationToken);

            var folding = SyncKit.Transport(harness, new CaseOf(harness.FileSystem, copy, folds: true));
            var said = harness.StandardOutput.ToString().Length;
            var synced = await service.SyncAsync(temp.Path, folding, copy, new SyncOptions(), cancellationToken);
            var lines = harness.StandardOutput.ToString()[said..];

            // Each walk names its way once, as the copy spells it then: 'src/a.c' renames SRC first, so 'src/sub/c.c' walks
            // the settled src to its Sub (SyncPlan.Spellings.Walk).
            RespeltDirectory[] ways = spelt == "Src/sub"
                ? [new("Src", "src")]
                : [new("SRC", "src"), new("src/Sub", "src/sub")];

            Assert.True(synced.Verified);
            Assert.Equal(ways, synced.Plan.Respelt);
            Assert.Equal(["src/sub/c.c"], synced.Plan.Writes.Select(write => write.Path));
            Assert.Empty(synced.Plan.Deletes);

            foreach (var way in ways)
            {
                Assert.Contains($": renamed {way.Path}/ to {way.To}/, as this tree spells it", lines, StringComparison.Ordinal);
            }

            Assert.Equal(["src"], Directory.GetDirectories(copy).Select(Path.GetFileName).Where(name => string.Equals(name, "src", StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(["sub"], Directory.GetDirectories(Path.Combine(copy, "src")).Select(Path.GetFileName));
            Assert.Equal("changed\n", await File.ReadAllTextAsync(Path.Combine(copy, "src", "sub", "c.c"), cancellationToken));

            var again = await service.SyncAsync(temp.Path, folding, copy, new SyncOptions(), cancellationToken);

            Assert.True(again.Verified);
            Assert.True(again.Plan.IsUpToDate);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }

        static void Respell(string from, string to)
        {
            Directory.Move(from, from + ".respelt");
            Directory.Move(from + ".respelt", to);
        }
    }

    /// <summary>
    /// A sync says each way it renamed as the transport hands it on: a stop that comes after the first of two ways is renamed
    /// leaves that one's line said and the second not begun, so the copy never changes with no line saying how. Red where
    /// the sync said the renames only once the transport returned: the stop left the first renamed with nothing said.
    /// </summary>
    [Fact]
    public async Task AStopAfterTheFirstOfTwoWaysIsRenamed_LeavesItsLineSaid_AndTheSecondNotBegun()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        temp.WriteFile(Path.Combine("docs", "d.c"), "d\n");
        temp.WriteFile(Path.Combine("src", "c.c"), "c\n");
        await harness.CommitAllAsync(temp.Path, "two directories", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            // Each spelt otherwise through a name of its own, so a file system that folds case renames it.
            foreach (var (from, to) in new[] { ("docs", "Docs"), ("src", "Src") })
            {
                Directory.Move(Path.Combine(copy, from), Path.Combine(copy, from + ".respelt"));
                Directory.Move(Path.Combine(copy, from + ".respelt"), Path.Combine(copy, to));
            }

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "changed\n", cancellationToken);
            await harness.CommitAllAsync(temp.Path, "changed", cancellationToken);

            var folding = new RecordingTransport(SyncKit.Transport(harness, new CaseOf(harness.FileSystem, copy, folds: true))) { AfterSaid = _ => stop.Cancel() };
            var said = harness.StandardOutput.ToString().Length;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SyncAsync(temp.Path, folding, copy, new SyncOptions(), stop.Token));

            var lines = harness.StandardOutput.ToString()[said..];

            Assert.Contains(": renamed Docs/ to docs/, as this tree spells it", lines, StringComparison.Ordinal);
            Assert.DoesNotContain("renamed Src/", lines, StringComparison.Ordinal);
            Assert.Equal(["Src", "docs"], Directory.GetDirectories(copy).Select(Path.GetFileName).Where(name => name is "Src" or "docs").Order(StringComparer.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A tree that spells one directory two ways in case alone - which a checkout whose file system heeds case holds - synced
    /// to a copy whose file system finds names in any case is refused (13) before anything of it is written there, naming
    /// both spellings and the remedy - a refusal of the run, never a leg's failure (20), which is a wrapped command's alone -
    /// since such a copy holds the two as one directory and could never read back as the tree. Red where the sync went on:
    /// the directory was written into as the other spelling, and the copy failed its verification on every run naming
    /// files, never the cause; and where the refusal was a failure's code.
    /// </summary>
    [Fact]
    public async Task ATreeSpellingOneDirectoryTwoWays_IsRefusedOnACopyThatFindsNamesInAnyCase_NamingBoth()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);

        Assert.SkipWhen(await harness.GitClient.IgnoresCaseAsync(temp.Path, cancellationToken), "Only a tree whose file system heeds case holds one directory in two spellings.");

        var copy = SyncKit.CopyPath(temp);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            temp.WriteFile(Path.Combine("Src", "c.c"), "c\n");
            temp.WriteFile(Path.Combine("src", "a.c"), "changed\n");
            await harness.CommitAllAsync(temp.Path, "two spellings", cancellationToken);

            var before = Held();

            var folding = SyncKit.Transport(harness, new CaseOf(harness.FileSystem, copy, folds: true));
            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, folding, copy, new SyncOptions(), cancellationToken));

            Assert.Equal(
                (HarnessExit.Refused, $"{HostId.Local}: this tree spells one directory two ways, 'Src/' and 'src/', and the file system of '{copy}' "
                    + "finds names in any case, so the copy holds them as one directory and can never read back as the tree. Keep one spelling "
                    + "of it in the tree, then run again."),
                (refused.ExitCode, refused.Message));

            // Nothing of the tree's was written: the copy holds what it held, byte for byte.
            Assert.Contains((Path.Combine("src", "a.c"), "a\n"), before);
            Assert.Equal(before, Held());

            IReadOnlyList<(string, string)> Held()
                => [.. Directory.GetFiles(copy, "*", SearchOption.AllDirectories)
                    .Select(file => (Path.GetRelativePath(copy, file), File.ReadAllText(file)))
                    .Where(file => !file.Item1.StartsWith('.'))
                    .OrderBy(file => file.Item1, StringComparer.Ordinal)];
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A tree holding the two Unicode forms of one name, synced to a copy whose file system takes them for one, as macOS' does,
    /// is refused before the copy is made, its dry run alike, naming both and the characters they differ in; one that keeps
    /// them apart is given both. Red where the names were compared by case alone: one file was written over the other, and the
    /// copy failed its verification on every run, never saying why.
    /// </summary>
    [Fact]
    public async Task ATreeHoldingBothFormsOfAName_IsRefusedByACopyThatTakesThemForOne_AndGivenWholeToOneThatKeepsThemApart()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);

        temp.WriteFile(Path.Combine("src", FormsOf.Composed), "1\n");

        Assert.SkipWhen(File.Exists(temp.Combine(Path.Combine("src", FormsOf.Decomposed))), "Only a tree whose file system keeps the two forms apart holds both.");

        temp.WriteFile(Path.Combine("src", FormsOf.Decomposed), "2\n");
        await harness.CommitAllAsync(temp.Path, "two forms", cancellationToken);

        using var place = new TempDirectory();
        var copy = place.Combine("copy");

        try
        {
            var taking = SyncKit.Transport(harness, new FormsOf(harness.FileSystem, takes: true));

            foreach (var dryRun in new[] { true, false })
            {
                var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, taking, copy, new SyncOptions(DryRun: dryRun), cancellationToken));

                Assert.Equal(
                    (HarnessExit.Refused, $"{HostId.Local}: this tree spells one name two ways, 'src/{FormsOf.Decomposed}' and 'src/{FormsOf.Composed}' - U+0065 U+0301 in "
                        + $"the first, U+00E9 in the second - and the file system of '{copy}' takes the two for one, so the copy holds them as one and can never read "
                        + "back as the tree. Keep one spelling of it in the tree, then run again."),
                    (refused.ExitCode, refused.Message));
                Assert.Empty(Directory.GetFileSystemEntries(place.Path));
            }

            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);
            Assert.Equal(("1\n", "2\n"), (File.ReadAllText(Path.Combine(copy, "src", FormsOf.Composed)), File.ReadAllText(Path.Combine(copy, "src", FormsOf.Decomposed))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory standing at the copy's root that the harness did not create, and is not told to adopt, is never looked into
    /// for which names it takes for one - by a sync, which refuses it, nor by a dry run, which lists what it would do - though
    /// the tree holds a name in two forms: nothing is made in it. Red where the look went before whose directory it is.
    /// </summary>
    /// <param name="dryRun">Whether it is a dry run.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADirectoryTheHarnessDidNotCreate_IsNeverAskedWhichNamesItTakesForOne(bool dryRun)
    {
        using var temp = new TempDirectory();
        using var theirs = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);

        temp.WriteFile(Path.Combine("src", FormsOf.Composed), "1\n");

        Assert.SkipWhen(File.Exists(temp.Combine(Path.Combine("src", FormsOf.Decomposed))), "Only a tree whose file system keeps the two forms apart holds both.");

        temp.WriteFile(Path.Combine("src", FormsOf.Decomposed), "2\n");
        await harness.CommitAllAsync(temp.Path, "two forms", cancellationToken);
        theirs.WriteFile("someone-elses-work.txt", "x\n");

        var transport = new RecordingTransport(SyncKit.Transport(harness));

        Task SyncAsync() => service.SyncAsync(temp.Path, transport, theirs.Path, new SyncOptions(DryRun: dryRun), cancellationToken);

        if (dryRun)
        {
            await SyncAsync();
        }
        else
        {
            Assert.Equal(HarnessExit.Refused, (await Assert.ThrowsAsync<HarnessException>(SyncAsync)).ExitCode);
        }

        Assert.Empty(transport.NamesAsked);
        Assert.Equal([theirs.Combine("someone-elses-work.txt")], Directory.GetFileSystemEntries(theirs.Path));
    }

    /// <summary>
    /// A tree that spells one directory two ways in case alone, synced for the first time to a copy that is not there yet on
    /// a file system that finds names in any case, is refused before the copy is made: its plan is made against how names
    /// compare where the copy is to be made (<see cref="SyncInspectAnswer.NamesIgnoreCase"/>), and passes the one gate every
    /// plan carried passes - and its dry run exits as that run, with the same refusal. Red where the copy was made and the
    /// tree written into it as one that heeds case, refused only by the verification once every write had landed, where
    /// the dry run of it passed, and where the dry run said the copy would be created before its refusal, which its run
    /// never says.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATreeSpellingOneDirectoryTwoWays_IsRefusedBeforeACopyItsSyncWouldMakeIsMade_ItsDryRunAlike(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);

        Assert.SkipWhen(await harness.GitClient.IgnoresCaseAsync(temp.Path, cancellationToken), "Only a tree whose file system heeds case holds one directory in two spellings.");

        using var place = new TempDirectory();
        var copy = place.Combine("copy");

        try
        {
            temp.WriteFile(Path.Combine("Src", "b.c"), "b\n");
            temp.WriteFile(Path.Combine("src", "a.c"), "a\n");
            await harness.CommitAllAsync(temp.Path, "two spellings", cancellationToken);

            // The directory the copy is to be made in finds names in any case.
            var folding = SyncKit.Transport(harness, new CaseOf(harness.FileSystem, place.Path, folds: true));
            var said = harness.StandardOutput.ToString().Length;
            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, folding, copy, new SyncOptions(DryRun: dryRun), cancellationToken));
            var lines = harness.StandardOutput.ToString()[said..];

            Assert.Equal(
                (HarnessExit.Refused, $"{HostId.Local}: this tree spells one directory two ways, 'Src/' and 'src/', and the file system of '{copy}' "
                    + "finds names in any case, so the copy holds them as one directory and can never read back as the tree. Keep one spelling "
                    + "of it in the tree, then run again."),
                (refused.ExitCode, refused.Message));
            Assert.False(Directory.Exists(copy), "the copy was made before its plan was refused");

            // The dry run says what its run does: a copy the gate refuses is said made, or to be made, by neither.
            Assert.DoesNotContain($"create '{copy}'", lines, StringComparison.Ordinal);
            Assert.DoesNotContain($"creating '{copy}'", lines, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A first sync's copy is said made once its plan passes the gate, by one owner for the run and its dry run: the run says
    /// it is creating the copy and makes it, the dry run says it would create it, once, and makes nothing. Red where either
    /// line went, or where the dry run said it twice.
    /// </summary>
    /// <param name="dryRun">Whether the sync is a dry run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFirstSyncsCopy_IsSaidCreatedOnce_ItsDryRunSayingItWouldBe(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        using var place = new TempDirectory();
        var copy = place.Combine("copy");

        try
        {
            var said = harness.StandardOutput.ToString().Length;

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(DryRun: dryRun), cancellationToken);

            var lines = harness.StandardOutput.ToString()[said..].Split('\n').Select(line => line.TrimEnd('\r')).ToList();
            var (line, other) = dryRun
                ? ($"{HostId.Local}: would create '{copy}'", $"{HostId.Local}: creating '{copy}'")
                : ($"{HostId.Local}: creating '{copy}'", $"{HostId.Local}: would create '{copy}'");

            Assert.Equal(
                (1, 0, !dryRun),
                (lines.Count(text => text.EndsWith(line, StringComparison.Ordinal)), lines.Count(text => text.EndsWith(other, StringComparison.Ordinal)), Directory.Exists(copy)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A fetched directory that spells one place two ways in case alone - a directory on the way to its files, or a file's own
    /// name, as a volume that heeds case holds it - carried into a worker's copy that finds names in any case is refused (13)
    /// by the one gate every plan carried passes, before anything of it is written there, naming both, a directory's way
    /// ending in '/': a refusal, never a failure's code, for a file spelt twice as for a directory, and for a file beside a
    /// directory whose name is one with it in case alone, said so. Red where the '/' a directory's way ends in was read as a
    /// character the two names differ in, and the cause said to be another than case; where the directory's
    /// sync went straight to its writes: both spellings were written into the one directory, and only the verification said
    /// why; and where the refusal carried a failure's code (20).
    /// </summary>
    /// <param name="second">The second file the reading holds, beside 'include/json.hpp'.</param>
    /// <param name="said">How the refusal names the one place: what the tree spells two ways, then both spellings.</param>
    /// <param name="held">What the refusal says the copy holds the two as: one directory, or one.</param>
    [Theory]
    [InlineData("Include/other.hpp", "one directory two ways, 'Include/' and 'include/'", " directory")]
    [InlineData("include/JSON.hpp", "one name two ways, 'include/JSON.hpp' and 'include/json.hpp'", "")]
    [InlineData("Include", "one name two ways, 'Include' and 'include/'", "")]
    public async Task AFetchedDirectorySpellingOnePlaceTwoWays_IsRefusedBeforeAnythingOfItIsWrittenIntoAWorker(string second, string said, string held)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("deps", "json-src");
        var copy = temp.Combine("worker", ".harness-config", "deps", "json");

        temp.WriteFile(Path.Combine("deps", "json-src", "include", "json.hpp"), "#pragma once\n");
        Directory.CreateDirectory(copy);

        // The reading a volume that heeds case gives of it, the directory spelt a second way: made here by hand, so the row
        // runs on every system.
        var read = await service.ReadDirectoryAsync(source, cancellationToken);
        var one = read.Entries["include/json.hpp"];
        var reading = new SyncManifest(source, new Dictionary<string, SyncEntry>(StringComparer.Ordinal)
        {
            [one.Path] = one,
            [second] = one with { Path = second },
        });

        var folding = SyncKit.Transport(harness, new CaseOf(harness.FileSystem, copy, folds: true));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, folding, copy, cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"{HostId.Local}: this tree spells {said}, and the file system of '{copy}' "
                + $"finds names in any case, so the copy holds them as one{held} and can never read back as the tree. Keep one spelling "
                + "of it in the tree, then run again."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(Directory.GetFileSystemEntries(copy));
    }

    /// <summary>
    /// A plan naming a path the copy's machine refuses - on Windows a directory 'z ' it would hold as 'z' - is refused by the
    /// one gate every plan carried passes, naming it, before the first of the plan is written or deleted: 'good.c', larger
    /// than a piece and so carried alone ahead of it, is not written, the deletion the copy's reading asks for is not made,
    /// and the copy is left as it was. The machine is asked once for every path of the plan, in the order the carrying acts
    /// on them - the writes before the rest of the deletions, so the write is the one refused. Red where the refusal came
    /// only as each write asked its own path - 'good.c' crossed whole before it - and where the deletions were admitted ahead
    /// of the writes, 'y /x.c' refused first.
    /// </summary>
    [Fact]
    public async Task APlanNamingAPathTheCopysMachineRefuses_IsRefusedBeforeAnythingOfItIsWritten()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes a name ending in a space for another.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("tree");
        var copy = temp.Combine("copy");

        temp.WriteFile(Path.Combine("tree", "good.c"), new string('g', (int)SyncServe.LargestBatch + 1));
        Directory.CreateDirectory(copy);

        // The reading a tree on Linux gives of a directory named 'z ', made here by hand beside a file Windows holds.
        var read = await service.ReadDirectoryAsync(source, cancellationToken);
        var good = read.Entries["good.c"];
        var reading = new SyncManifest(source, new Dictionary<string, SyncEntry>(StringComparer.Ordinal)
        {
            [good.Path] = good,
            ["z /f.c"] = good with { Path = "z /f.c" },
        });

        // The copy's reading names a file 'y /x.c' the tree does not hold, as a copy on Linux may: a deletion after the writes.
        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            PlannedFrom = held => new SyncManifest(held.Root, new Dictionary<string, SyncEntry>(held.Entries, StringComparer.Ordinal)
            {
                ["y /x.c"] = good with { Path = "y /x.c" },
            }),
        };
        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, transport, copy, cancellationToken));

        Assert.Equal((HarnessExit.Refused, TakenForAnother("z /f.c", "z ")), (refused.ExitCode, refused.Message));
        Assert.Equal(["good.c", "z /f.c", "y /x.c", "y "], Assert.Single(transport.Admitted));
        Assert.Empty(transport.Written);
        Assert.Empty(transport.DeleteAsked);
        Assert.Empty(Directory.GetFileSystemEntries(copy));
    }

    /// <summary>
    /// A tree on Linux or macOS holds a '\' as a character of a name, so its 'a\b/f.c' is the file 'f.c' in a directory
    /// named 'a\b'; a copy on Windows reads a '\' as a separator, and would write it as 'a/b/f.c'. So a plan naming one is
    /// refused by the one gate every plan carried passes, naming that name as one the copy's machine takes for another,
    /// and nothing of the plan is written - the copy is left as it was. A name starting with one, '\b', is refused so too,
    /// never as an absolute path: a way of names starts with a name, and is walked by them before it is read as a path.
    /// A way naming a name taken for another before the one holding a '\' - 'z /a\b/f.c' - is refused naming the first,
    /// the name the carrying would meet first. A name Windows reads otherwise - holding a ':', read as a drive's root or a
    /// stream of a file ('C:', 'a:b', 'ab:c'), or a character it holds in no name ('a*b', 'a|b.c') - is refused so too,
    /// naming it. Red where the gate read a plan's way as a path given as written, parted at either separator: the file was
    /// written at 'a/b/f.c'; where it asked whether the way is rooted first: '\b/f.c' and 'C:/f.c' were refused as absolute;
    /// where the names kept before the one parted were not asked first: 'a\b' was named; and where a ':' or a character
    /// Windows holds in no name was taken as one: 'ab:c' was written as a stream of 'ab', 'a:b/f.c' refused as absolute,
    /// and 'a*b' failed mid-write.
    /// </summary>
    /// <param name="path">The path the tree's reading names.</param>
    /// <param name="name">The name of it the copy's machine takes for another.</param>
    [Theory]
    [InlineData(@"a\b/f.c", @"a\b")]
    [InlineData(@"\b/f.c", @"\b")]
    [InlineData(@"z /a\b/f.c", "z ")]
    [InlineData("C:/f.c", "C:")]
    [InlineData("a:b/f.c", "a:b")]
    [InlineData("ab:c", "ab:c")]
    [InlineData("a*b/f.c", "a*b")]
    [InlineData("out/a|b.c", "a|b.c")]
    public async Task OnWindows_APlanNamingANameHoldingABackslash_IsRefusedAtTheGate_NothingWritten(string path, string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a '\\' in a name as a separator.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("tree");
        var copy = temp.Combine("copy");

        temp.WriteFile(Path.Combine("tree", "good.c"), "good");
        Directory.CreateDirectory(copy);

        // The reading a tree on Linux gives of a file in a directory whose name holds a '\', made here by hand.
        var read = await service.ReadDirectoryAsync(source, cancellationToken);
        var good = read.Entries["good.c"];
        var reading = new SyncManifest(source, new Dictionary<string, SyncEntry>(StringComparer.Ordinal)
        {
            [path] = good with { Path = path },
        });

        var transport = new RecordingTransport(SyncKit.Transport(harness));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, transport, copy, cancellationToken));

        Assert.Equal((HarnessExit.Refused, TakenForAnother(path, name)), (refused.ExitCode, refused.Message));
        Assert.Empty(transport.Written);
        Assert.Empty(Directory.GetFileSystemEntries(copy));
    }

    /// <summary>
    /// On Windows a tree whose reading names a path the copy's machine refuses - a directory 'z ' it would hold as 'z', as a
    /// tree on Linux may hold one - synced for the first time to a copy not made yet is refused by the one gate every plan
    /// carried passes, naming it, before the copy is made; and its dry run exits as that run, with the same refusal, saying
    /// no copy would be created. Red where the admission was asked only as the carrying began - the copy made and marked
    /// before it, and the dry run passing.
    /// </summary>
    /// <param name="dryRun">Whether the sync is a dry run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnWindows_ATreeNamingAPathTheCopysMachineRefuses_IsRefusedBeforeItsCopyIsMade_ItsDryRunAlike(bool dryRun)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes a name ending in a space for another.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        using var place = new TempDirectory();
        var copy = place.Combine("copy");

        try
        {
            using var reading = await service.ReadSourceAsync(temp.Path, cancellationToken);
            var held = reading.Files.Entries["src/a.c"];
            using var named = new SyncSource(
                reading.Context,
                reading.Exclusions,
                new SyncManifest(reading.Files.Root, new Dictionary<string, SyncEntry>(reading.Files.Entries, StringComparer.Ordinal) { ["z /f.c"] = held with { Path = "z /f.c" } }),
                reading.Configuration,
                history: null);
            var said = harness.StandardOutput.ToString().Length;
            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(named, SyncKit.Transport(harness), copy, new SyncOptions(DryRun: dryRun), cancellationToken));
            var lines = harness.StandardOutput.ToString()[said..];

            Assert.Equal((HarnessExit.Refused, TakenForAnother("z /f.c", "z ")), (refused.ExitCode, refused.Message));
            Assert.False(Directory.Exists(copy), "the copy was made before its plan was refused");

            // The dry run says what its run does: a copy the gate refuses is said made, or to be made, by neither.
            Assert.DoesNotContain($"create '{copy}'", lines, StringComparison.Ordinal);
            Assert.DoesNotContain($"creating '{copy}'", lines, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A guard behind the gate: a verification that reads the copy as finding names in any case where the reading the plan
    /// was made from did not - the copy's directory re-flagged or another volume mounted at it between the two, staged here
    /// by the reading the verification is handed - and finds the tree spelling one directory two ways says that cause,
    /// naming both spellings, as the gate before the writes says it - the one refusal, in its code (13) - never the files
    /// that then differ. Red where the verification's own refusal of it was taken out.
    /// </summary>
    [Fact]
    public async Task AVerificationReadingTheCopyAsFindingNamesInAnyCase_RefusesATreeSpellingOneDirectoryTwoWays_NamingBoth()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("deps", "json-src");
        var copy = temp.Combine("worker", ".harness-config", "deps", "json");

        temp.WriteFile(Path.Combine("deps", "json-src", "include", "json.hpp"), "#pragma once\n");
        temp.WriteFile(Path.Combine("deps", "json-src", "Include", "other.hpp"), "#pragma once\n");
        Directory.CreateDirectory(copy);

        var read = await service.ReadDirectoryAsync(source, cancellationToken);
        var one = read.Entries["include/json.hpp"];
        var reading = new SyncManifest(source, new Dictionary<string, SyncEntry>(StringComparer.Ordinal)
        {
            [one.Path] = one,
            ["Include/other.hpp"] = one with { Path = "Include/other.hpp" },
        });

        // The plan's reading of the copy heeds case; the verification's finds names in any case.
        var transport = new RecordingTransport(SyncKit.Transport(harness, new CaseOf(harness.FileSystem, copy, folds: false)))
        {
            VerifiedAs = after => after with { NamesIgnoreCase = true },
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, transport, copy, cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"{HostId.Local}: this tree spells one directory two ways, 'Include/' and 'include/', and the file system of '{copy}' "
                + "finds names in any case, so the copy holds them as one directory and can never read back as the tree. Keep one spelling "
                + "of it in the tree, then run again."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>A file system on which no directory can be made: each make raises <paramref name="raised"/>.</summary>
    private sealed class Unmade(IFileSystem inner, Exception raised) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path) => throw raised;
    }

    /// <summary>A system on which no file can be made: each make raises <paramref name="raised"/>.</summary>
    private sealed class Uncreated(Exception raised) : PassThroughNative
    {
        public override Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path, bool ownersAlone)
            => throw raised;
    }

    /// <summary>
    /// What a sync no longer needs in a copy and could not remove from it - a file the tree no longer has, a directory a
    /// deletion emptied, the pieces of a file once it is put in place or once its carrying stopped, an earlier pack of its
    /// history kept aside - for another program's hold on it or the system's refusal, is the machine's failure as a write's
    /// is: the one refusal of a removal, its legs <c>unmeasured</c>, never <c>failed</c>, naming what, the copy and why, and
    /// what to wait for; a host's agent answers it by the same code. Red at each site that decided it alone: the pieces' and
    /// the pack's removals failed as findings about the code, and a deletion's and an emptied directory's were raised raw, a
    /// defect in this tool.
    /// </summary>
    [Theory]
    [InlineData("held", "delete")]
    [InlineData("denied", "delete")]
    [InlineData("held", "emptied")]
    [InlineData("denied", "emptied")]
    [InlineData("held", "hollow")]
    [InlineData("held", "drop")]
    [InlineData("denied", "drop")]
    [InlineData("held", "history")]
    [InlineData("denied", "history")]
    public async Task WhatACopyNoLongerNeeds_ThatCannotBeRemoved_IsUnmeasured_WhereverTheSyncRemovesIt(string how, string site)
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        Exception raised = how == "held"
            ? new IOException("The file is in use.", OperatingSystem.IsWindows() ? unchecked((int)0x80070020) : OperatingSystem.IsMacOS() ? 35 : 11)
            : new UnauthorizedAccessException("Access to the path is denied.");
        var why = how == "held"
            ? "another program holds it (The file is in use). Run again once that program has let it go."
            : "Access to the path is denied. Run again once it can be removed.";
        var unremoving = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new Unremoving(raised)));
        var pack = new string('a', 40);
        var kept = Path.Combine(copy.Path, ".git", "dssharness-incoming");

        // What there is to remove, made as the sync makes it.
        switch (site)
        {
            case "delete":
                copy.WriteFile(Path.Combine("out", "a.txt"), "a");
                break;
            case "emptied" or "hollow":
                Directory.CreateDirectory(copy.Combine("gone"));
                break;
            case "drop":
                await SyncKit.Transport(harness).WritePieceAsync(copy.Path, "out/a.txt", SyncKit.AnyContent, 0, "a"u8.ToArray(), cancellationToken);
                break;
            default:
                await harness.RunGitAsync(copy.Path, ["init", "--quiet", "."], cancellationToken);
                copy.WriteFile(Path.Combine(".git", "dssharness-incoming", "earlier.pack"), "e");
                break;
        }

        Func<Task> removal = site switch
        {
            "delete" => () => unremoving.DeleteFileAsync(copy.Path, "out/a.txt", cancellationToken),
            "emptied" or "hollow" => () => unremoving.RemoveEmptyDirectoriesAsync(copy.Path, [new PrunedDirectory("gone", Hollow: site == "hollow")], answered: null, cancellationToken),
            "drop" => () => unremoving.DropPiecesAsync(copy.Path, "out/a.txt", cancellationToken),
            _ => () => new GitClient(harness.ProcessRunner, harness.Output, harness.Windows, localVariables: harness.LocalVariables, fileSystem: new HeldThrough(harness.FileSystem, new Unremoving(raised)))
                .ReceiveHistoryAsync(copy.Path, pack, 0, [1], cancellationToken),
        };
        var said = site switch
        {
            "delete" => $"'out/a.txt' could not be removed from '{copy.Path}': {why}",
            "emptied" => $"'gone', which the deletion emptied, could not be removed from '{copy.Path}': {why}",
            "hollow" => $"'gone', which held nothing, could not be removed from '{copy.Path}': {why}",
            "drop" => $"The pieces of 'out/a.txt' kept in '{copy.Path}' could not be removed: {why}",
            _ => $"'{kept}', where an earlier pack sent to '{copy.Path}' was kept, could not be cleared for this one: {why}",
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(removal);

        Assert.Equal((LegExit.InputsMoved, true, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, said), Verdicts.ForFailure(refused));
    }

    /// <summary>
    /// A link a copy holds on the way to what a sync removes from it - a file the tree no longer has, the pieces of one whose
    /// carrying stopped - is no failure of the machine: the same run meets it again, so the copy is refused (13), the removal
    /// refused naming the link, and nothing is removed through it. Red where a removal decided it alone: a deletion's link
    /// was raised raw, a defect in this tool, and a drop's failed with no remedy of its own.
    /// </summary>
    [Theory]
    [InlineData("delete")]
    [InlineData("drop")]
    public async Task ALinkOnTheWayOfARemovalFromACopy_RefusesTheCopy_NeverUnmeasured(string site)
    {
        using var copy = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = SyncKit.Transport(new HarnessFactory());
        var file = copy.Combine("out", "a.txt");
        var pieces = Path.Combine(copy.Path, HarnessLayout.SyncPiecesDirectoryRelative.Replace('/', Path.DirectorySeparatorChar), FileContentHash.OfText("out/a.txt"));
        var link = site == "drop" ? copy.Combine(HarnessLayout.DirectoryName) : copy.Combine("out");

        // What the link leads to holds what the removal would take, were it followed.
        var behind = site == "drop"
            ? Path.Combine(hidden.Path, Path.GetRelativePath(link, pieces), "0000000000000000001")
            : Path.Combine(hidden.Path, "a.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(behind)!);
        File.WriteAllText(behind, "a");

        if (!TryLink(link, hidden.Path))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => site == "drop"
            ? transport.DropPiecesAsync(copy.Path, "out/a.txt", cancellationToken)
            : transport.DeleteFileAsync(copy.Path, "out/a.txt", cancellationToken));
        var through = $"'{(site == "drop" ? pieces : file)}' is reached through the link '{link}', which the tool never follows in a place an isolated process writes.";
        var said = site == "drop"
            ? $"The pieces of 'out/a.txt' kept in '{copy.Path}' could not be removed: {through}"
            : $"'out/a.txt' could not be removed from '{copy.Path}': {through}";

        Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
        Assert.Equal([behind], Directory.EnumerateFiles(hidden.Path, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// A directory a removal takes above the one asked, which the plan names not, is "which held nothing" only where nothing
    /// removed below it in the same request was emptied by the deletion: a walk from a hollow directory up through one the
    /// deletion emptied says the one above emptied too (nested), and a walk taking a parent that an earlier walk's emptied
    /// directory was in says it emptied (two walks). Each walk is answered as one chain - the one asked, then a word for each
    /// directory it took above it, no path carried for them - and each path is made as the chain is said. Red where a
    /// parent took the word of the one asked below it, or where each directory of a chain was answered with its path.
    /// </summary>
    /// <param name="shape">Which input: <c>nested</c> or <c>two-walks</c>.</param>
    [Theory]
    [InlineData("nested")]
    [InlineData("two-walks")]
    public async Task ADirectoryAboveOneTheDeletionEmptied_IsSaidEmptied_WhicheverWalkTakesIt(string shape)
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = SyncKit.Transport(new HarnessFactory());
        PrunedDirectory[] asked = shape == "nested"
            ? [new PrunedDirectory("a/b", Hollow: false), new PrunedDirectory("a/b/c", Hollow: true)]
            : [new PrunedDirectory("a/x/y", Hollow: false), new PrunedDirectory("a/z/w", Hollow: true)];

        foreach (var pruned in asked)
        {
            Directory.CreateDirectory(copy.Combine(pruned.Path.Split('/')));
        }

        var answered = await transport.RemoveEmptyDirectoriesAsync(copy.Path, asked, answered: null, cancellationToken);

        (string, bool)[] expected = shape == "nested"
            ? [("a/b/c", true), ("a/b", false), ("a", false)]
            : [("a/x/y", false), ("a/x", false), ("a/z/w", true), ("a/z", true), ("a", false)];
        (string, int)[] chains = shape == "nested" ? [("a/b/c", 2)] : [("a/x/y", 1), ("a/z/w", 2)];
        Assert.Equal(chains, answered.Select(gone => (gone.Path, gone.Above.Count)));
        Assert.Equal(expected, answered.SelectMany(gone => gone.Chain()));
        Assert.All(answered, gone => Assert.True(gone.Removed));
        Assert.Empty(Directory.EnumerateFileSystemEntries(copy.Path));
    }

    /// <summary>
    /// A walk up that fails on a directory above the one asked - the system refusing its removal - says that directory, not
    /// the one asked, and each removed before it, every one with its word: unmeasured, so the copy never loses a directory
    /// with no line saying so. Red where the refusal named the directory asked, which was gone.
    /// </summary>
    [Fact]
    public async Task AWalkFailingOnADirectoryAbove_SaysItAndEachRemovedBeforeIt()
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        Directory.CreateDirectory(copy.Combine("a", "b", "c"));
        var transport = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new UnremovingOne("a", new UnauthorizedAccessException("Access to the path is denied."))));

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.RemoveEmptyDirectoriesAsync(copy.Path, [new PrunedDirectory("a/b/c", Hollow: true)], answered: null, cancellationToken));

        Assert.Equal(
            (LegExit.InputsMoved, true, $"'a', which held nothing, could not be removed from '{copy.Path}': Access to the path is denied. "
                + "Removed before it: 'a/b/c', which held nothing; 'a/b', which held nothing. Run again once it can be removed."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(["a"], Directory.GetDirectories(copy.Path).Select(Path.GetFileName));
        Assert.Empty(Directory.EnumerateFileSystemEntries(copy.Combine("a")));
    }

    /// <summary>
    /// A refused walk says every directory the request removed before it, each with its word: an earlier walk's (earlier),
    /// and a parent above a directory the deletion emptied, said emptied by the deletion - the one it fails on and the one
    /// removed below it - though the walk began at one that held nothing (nested). So the copy never loses a directory with
    /// no line saying so. Where what asks says each walk as it is removed (said), the refusal says only the walk it failed
    /// in, the earlier walk said already as it went, never twice. Red where the earlier walks' directories went unsaid, where
    /// a parent took the word of the one asked below it, or where an earlier walk was said both as it went and again in the
    /// refusal.
    /// </summary>
    /// <param name="shape">Which input: <c>earlier</c>, <c>nested</c>, or <c>said</c> (the earlier input, each walk said as it went).</param>
    [Theory]
    [InlineData("earlier")]
    [InlineData("nested")]
    [InlineData("said")]
    public async Task ARefusedWalk_SaysEveryDirectoryTheRequestRemovedBeforeIt_EachWithItsWord(string shape)
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var nested = shape == "nested";
        List<(string Path, bool Hollow)> said = [];
        PrunedDirectory[] asked = !nested
            ? [new PrunedDirectory("a/x", Hollow: false), new PrunedDirectory("b/y", Hollow: true)]
            : [new PrunedDirectory("a/b", Hollow: false), new PrunedDirectory("a/b/c", Hollow: true)];

        foreach (var pruned in asked)
        {
            Directory.CreateDirectory(copy.Combine(pruned.Path.Split('/')));
        }

        var transport = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new UnremovingOne(nested ? "a" : "y", new UnauthorizedAccessException("Access to the path is denied."))));

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.RemoveEmptyDirectoriesAsync(copy.Path, asked, shape == "said" ? directory => said.AddRange(directory.Chain()) : null, cancellationToken));

        Assert.Equal(
            shape switch
            {
                "earlier" => $"'b/y', which held nothing, could not be removed from '{copy.Path}': Access to the path is denied. "
                    + "Removed before it: 'a/x', which the deletion emptied; 'a', which the deletion emptied. Run again once it can be removed.",
                "said" => $"'b/y', which held nothing, could not be removed from '{copy.Path}': Access to the path is denied. Run again once it can be removed.",
                _ => $"'a', which the deletion emptied, could not be removed from '{copy.Path}': Access to the path is denied. "
                    + "Removed before it: 'a/b/c', which held nothing; 'a/b', which the deletion emptied. Run again once it can be removed.",
            },
            refused.Message);
        List<(string Path, bool Hollow)> sayingAsItWent = shape == "said" ? [("a/x", false), ("a", false)] : [];

        Assert.Equal(sayingAsItWent, said);
        Assert.Equal(nested ? ["a"] : ["b"], Directory.GetDirectories(copy.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// Each walk of a removal is said as it is removed, before a stop is asked again: a stop that comes after the first of
    /// two walks leaves that walk's chain said - the one asked and the parent it emptied, each with its word - and the second
    /// not begun, so the copy never loses a directory with no line saying it. Red where the walks were said only once all of
    /// them were removed: the stop dropped the first walk's directories, removed with nothing said.
    /// </summary>
    [Fact]
    public async Task AStopAfterTheFirstOfTwoRemovalWalks_LeavesTheFirstSaid_AndTheSecondNotBegun()
    {
        using var copy = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        List<(string Path, bool Hollow)> said = [];

        Directory.CreateDirectory(copy.Combine("a", "x"));
        Directory.CreateDirectory(copy.Combine("b"));

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => SyncKit.Transport(new HarnessFactory()).RemoveEmptyDirectoriesAsync(
                copy.Path,
                [new PrunedDirectory("a/x", Hollow: false), new PrunedDirectory("b", Hollow: true)],
                directory =>
                {
                    said.AddRange(directory.Chain());
                    stop.Cancel();
                },
                stop.Token));

        Assert.Equal<(string Path, bool Hollow)>([("a/x", false), ("a", false)], said);
        Assert.Equal(["b"], Directory.GetDirectories(copy.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// A sync says each removal walk's directories as the transport hands the walk on: a stop that comes after the first of
    /// two walks leaves that walk's lines said - the one asked and the parent it emptied - and the second not begun, so the
    /// copy never loses a directory with no line saying it. Red where the sync said the removals only once the transport
    /// returned: the stop left the first walk's directories removed with nothing said.
    /// </summary>
    [Fact]
    public async Task TheSyncsStopAfterTheFirstOfTwoRemovalWalks_LeavesItsLinesSaid_AndTheSecondNotBegun()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        temp.WriteFile(Path.Combine("a", "x", "f.c"), "f\n");
        temp.WriteFile(Path.Combine("b", "g.c"), "g\n");
        await harness.CommitAllAsync(temp.Path, "two directories", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            Directory.Delete(Path.Combine(temp.Path, "a"), recursive: true);
            Directory.Delete(Path.Combine(temp.Path, "b"), recursive: true);
            await harness.CommitAllAsync(temp.Path, "dropped", cancellationToken);

            var stopping = new RecordingTransport(SyncKit.Transport(harness)) { AfterAnswered = _ => stop.Cancel() };
            var said = harness.StandardOutput.ToString().Length;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SyncAsync(temp.Path, stopping, copy, new SyncOptions(), stop.Token));

            var lines = harness.StandardOutput.ToString()[said..];

            Assert.Contains(": removed a/x/, which the deletion emptied", lines, StringComparison.Ordinal);
            Assert.Contains(": removed a/, which the deletion emptied", lines, StringComparison.Ordinal);
            Assert.DoesNotContain("removed b/", lines, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Combine(copy, "a")));
            Assert.True(Directory.Exists(Path.Combine(copy, "b")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The architecture's account of the one owner behind the sync's refusals of a read, a write and a removal names every
    /// cause it refuses the copy for (13), as the code reads them (SyncRefusals): a reader going by the list never takes one
    /// for the machine's failure. Red where a cause the owner reads - what a rename took in a held directory's place - was
    /// left out.
    /// </summary>
    [Fact]
    public void TheArchitecture_NamesEveryCauseTheSyncsOneRefusalRefusesTheCopyFor()
    {
        Assert.Contains(
            Prose.Words(
                $"from what the system raised (`{nameof(LinkOnTheWayException)}`, `{nameof(NoDirectoryOnTheWayException)}`, "
                + $"`{nameof(HeldIsADirectoryException)}`, `{nameof(NotTheHeldDirectoryException)}`, `{nameof(HistoryElsewhereException)}`, `{nameof(WorkTreeElsewhereException)}`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A walk's line that cannot be said - what says it raising a file failure of its own, as a write to an output on a full
    /// disk does - escapes as it was raised, once the walk's removal is behind it: never read as a directory that could not be
    /// removed (unmeasured, 3), nor as a chain one longer than went (a defect, 70, where the walk reached the copy's root),
    /// and every walk's directories are gone as they were removed. Red where a walk handed its directory on inside its
    /// removal's catch.
    /// </summary>
    [Fact]
    public async Task AWalksLineThatCannotBeSaid_EscapesAsItWasRaised_NeverReadAsADirectoryUnremoved()
    {
        using var copy = new TempDirectory();
        var raised = new IOException("There is not enough space on the disk.");
        List<(string Path, bool Hollow)> said = [];

        Directory.CreateDirectory(copy.Combine("a", "x"));
        Directory.CreateDirectory(copy.Combine("b"));

        var escaped = await Assert.ThrowsAsync<IOException>(
            () => SyncKit.Transport(new HarnessFactory()).RemoveEmptyDirectoriesAsync(
                copy.Path,
                [new PrunedDirectory("a/x", Hollow: false), new PrunedDirectory("b", Hollow: true)],
                directory =>
                {
                    said.AddRange(directory.Chain());

                    if (string.Equals(directory.Path, "b", StringComparison.Ordinal))
                    {
                        throw raised;
                    }
                },
                TestContext.Current.CancellationToken));

        Assert.Same(raised, escaped);
        Assert.Equal<(string Path, bool Hollow)>([("a/x", false), ("a", false), ("b", true)], said);
        Assert.Empty(Directory.EnumerateFileSystemEntries(copy.Path));
    }

    /// <summary>
    /// A kept directory's line that cannot be said escapes as it was raised too, once the walk's look at it is behind it: the
    /// directory, which still holds what the sync does not manage, stays, and is never said as one that could not be removed
    /// (unmeasured, 3) - a directory the walk never tried to remove. Red where a kept directory was handed on inside the
    /// walk's removal catch.
    /// </summary>
    [Fact]
    public async Task AKeptDirectorysLineThatCannotBeSaid_EscapesAsItWasRaised_TheDirectoryStays()
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var raised = new IOException("There is not enough space on the disk.");
        List<string> said = [];

        copy.WriteFile(Path.Combine("k", "cache.pyc"), "kept\n");

        var escaped = await Assert.ThrowsAsync<IOException>(
            () => SyncKit.Transport(new HarnessFactory()).RemoveEmptyDirectoriesAsync(
                copy.Path,
                [new PrunedDirectory("k", Hollow: false)],
                directory =>
                {
                    said.Add(directory.Path);

                    throw raised;
                },
                cancellationToken));

        Assert.Same(raised, escaped);
        Assert.Equal(["k"], said);
        Assert.Equal("kept\n", await File.ReadAllTextAsync(copy.Combine("k", "cache.pyc"), cancellationToken));
    }

    /// <summary>
    /// On Linux and macOS a copy's directory named by white space alone is a name as any other: its removal walks it and
    /// answers it removed - never refused as no path, which ended the sync as a defect (70). Windows takes a name's
    /// trailing white space off, so no copy there holds such a name.
    /// </summary>
    [Fact]
    public async Task ACopysDirectoryNamedByWhiteSpaceAlone_IsRemovedAsAnyOther()
    {
        Assert.SkipWhen(PathContainment.IsSeparator('\\'), "Windows takes a name's trailing white space off, so no directory there is named by it alone.");

        using var temp = new TempDirectory();
        var copy = temp.Combine("copy");

        Directory.CreateDirectory(Path.Combine(copy, " "));

        var gone = Assert.Single(await SyncKit.Transport(new HarnessFactory()).RemoveEmptyDirectoriesAsync(
            copy, [new PrunedDirectory(" ", Hollow: true)], answered: null, TestContext.Current.CancellationToken));

        Assert.Equal((" ", true), (gone.Path, gone.Removed));
        Assert.False(Directory.Exists(Path.Combine(copy, " ")));
    }

    /// <summary>
    /// On Linux and macOS a tree's directory named <c>a\b</c> is one name, as their file systems hold it: read and keyed as
    /// one (ManifestBuilder.Relative, through the one owner of a path's separators, PathContainment.Forward), written into the
    /// copy as one, and once the tree drops its file, deleted, its directory removed and said as one - never <c>a</c> and
    /// <c>b</c>. Red where a backslash was turned to '/' on every system: the copy got 'a/b' and never matched the tree.
    /// Windows reads a backslash as a separator, so no tree there holds such a name.
    /// </summary>
    [Fact]
    public async Task ATreesDirectoryNamedWithABackslash_IsSyncedPlannedRemovedAndSaidAsOneName()
    {
        Assert.SkipWhen(PathContainment.IsSeparator('\\'), "Only a system whose separator is '/' alone holds a backslash in a name.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        temp.WriteFile(Path.Combine("a\\b", "f.c"), "f\n");
        await harness.CommitAllAsync(temp.Path, "a name holding a backslash", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);
            Assert.Equal("f\n", await File.ReadAllTextAsync(Path.Combine(copy, "a\\b", "f.c"), cancellationToken));
            Assert.False(Directory.Exists(Path.Combine(copy, "a")), "A backslash was read as a separator.");

            File.Delete(Path.Combine(temp.Path, "a\\b", "f.c"));
            await harness.CommitAllAsync(temp.Path, "dropped", cancellationToken);

            var said = harness.StandardOutput.ToString().Length;

            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            var lines = harness.StandardOutput.ToString()[said..];

            Assert.Contains(": deleted a\\b/f.c", lines, StringComparison.Ordinal);
            Assert.Contains(": removed a\\b/, which the deletion emptied", lines, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Combine(copy, "a\\b")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy's removal of one emptied chain is linear in its depth, nothing said: the look for a link on the way, by handles
    /// held down it a step a level (UnfollowedFiles.LinkOnTheWay), the walk, and the answer it gives - the one asked and
    /// a word for each directory it took above it, each read along the asked path's names a name a step (EmptiedPlace) - make
    /// no level's path to look it up or to say it. Red where each level's path was made and looked up by its text, the look's
    /// or the walk's: the work grew with the square of the depth.
    /// </summary>
    [Fact]
    public async Task ACopysRemovalOfOneEmptiedChain_IsLinearInItsDepth_NothingSaid()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = SyncKit.Transport(new HarnessFactory());

        await LinearWork.HoldsAsync(
            depth =>
            {
                var copy = temp.Combine($"copy{depth}");
                var chain = string.Join('/', Enumerable.Repeat("d", depth));
                Directory.CreateDirectory(Path.Combine([copy, .. Enumerable.Repeat("d", depth)]));

                return async () =>
                {
                    var gone = Assert.Single(await transport.RemoveEmptyDirectoriesAsync(copy, [new PrunedDirectory(chain, Hollow: false)], answered: null, cancellationToken));

                    Assert.Equal((true, depth - 1), (gone.Removed, gone.Above.Count));
                };
            },
            10);
    }

    /// <summary>
    /// A directory a pull names deep in a copy is listed in work linear in how deep it goes: the look for a link on the way
    /// to it, which a pull never follows, is one walk down, a step a level. Red where each level is asked by its whole path
    /// again.
    /// </summary>
    [Fact]
    public async Task ADirectoryAPullNamesDeepInACopy_IsListedInWorkLinearInHowDeepItGoes()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = SyncKit.Transport(new HarnessFactory());

        await LinearWork.HoldsAsync(
            depth =>
            {
                var copy = temp.Combine($"copy{depth}");
                var names = Enumerable.Repeat("d", depth).ToList();
                var directory = Path.Combine([copy, .. names]);

                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "f.txt"), "f");

                return async () => Assert.Single((await transport.ListFilesAsync(copy, string.Join('/', names), hidden: null, cancellationToken)).Files);
            },
            10);
    }

    /// <summary>A system on which the directory <paramref name="refused"/> alone cannot be removed.</summary>
    internal sealed class UnremovingOne(string refused, Exception raised) : PassThroughNative
    {
        public override void Remove(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, bool directory, string path)
        {
            if (directory && string.Equals(name, refused, StringComparison.Ordinal))
            {
                throw raised;
            }

            base.Remove(parent, name, directory, path);
        }
    }

    /// <summary>A system on which nothing can be removed: each removal, by name or by bytes, raises <paramref name="raised"/>.</summary>
    private sealed class Unremoving(Exception raised) : PassThroughNative
    {
        public override void Remove(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, bool directory, string path) => throw raised;

        public override void Remove(Microsoft.Win32.SafeHandles.SafeFileHandle parent, byte[] name, bool directory, string path) => throw raised;
    }

    /// <summary>
    /// Two hundred files gone from the tree leave a host's copy in one request, whatever their number: over ssh each request
    /// is a connection and a start of its own. Every one is said deleted, once each, in the plan's order, and none is there
    /// after. Red where each file was asked deleted by a request of its own: two hundred of them.
    /// </summary>
    [Fact]
    public async Task TwoHundredFilesGoneFromTheTree_LeaveAHostsCopyInOneRequest_EachSaid()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));
        string[] gone = [.. Enumerable.Range(0, 200).Select(index => $"src/gone{index.ToString("D3", CultureInfo.InvariantCulture)}.c")];

        // Most of the copy goes, which the bound on deletions would refuse.
        harness.WriteConfig(temp.Path, new HarnessConfig { Sync = new SyncConfig { MaxDeleteFraction = 0 } });
        Array.ForEach(gone, path => temp.WriteFile(path, "x\n"));

        try
        {
            await using var agent = SyncKit.AgentHere(harness, hosts: asked);
            Assert.True((await service.SyncAsync(temp.Path, agent, copy, new SyncOptions(), cancellationToken)).Verified);

            Array.ForEach(gone, path => File.Delete(temp.Combine(path)));
            asked.Operations.Clear();

            var before = harness.StandardOutput.ToString().Length;

            Assert.True((await service.SyncAsync(temp.Path, agent, copy, new SyncOptions(), cancellationToken)).Verified);

            Assert.Equal([$"{SyncServe.Delete} {gone[0]} {gone[1]}"], asked.Operations.Where(operation => operation.StartsWith(SyncServe.Delete + " ", StringComparison.Ordinal)));
            Assert.Equal(gone.Select(path => $"ssh vps: deleted {path}"), Deletions(harness, before));
            Assert.Equal([], gone.Where(path => File.Exists(Path.Combine(copy, path))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A host lost part way through a sync's deletions leaves none half told: each it had answered is said deleted, each it
    /// had not is named as one that may be there still - the one it had deleted before it was lost among them - one it had
    /// refused is said with why, and the next
    /// sync deletes what is left, and says only that. Red where the files not answered, or the one refused, were left unsaid.
    /// </summary>
    [Fact]
    public async Task AHostLostPartWayThroughTheDeletions_NamesEachFileItHadNotAnswered_AndTheNextSyncFinishes()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await SyncedWithFourGoneAsync(temp, harness, service, copy, cancellationToken);

            var lost = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("vps"))
            {
                RefusesDeletion = [2],
                EndsDeletion = asked => asked != 3 ? null
                    : HostOutages.Unreported("ssh vps: the connection ended.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false)),
            };
            var before = harness.StandardOutput.ToString().Length;

            var raised = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, lost, copy, new SyncOptions(), cancellationToken));

            Assert.Equal((HarnessExit.HostUnavailable, "ssh vps: the connection ended."), (raised.ExitCode, raised.Message));
            Assert.Equal(["ssh vps: deleted src/g0.c"], Deletions(harness, before));
            Assert.Contains(
                "ssh vps: 2 file(s) asked deleted may or may not be there still, as the request ended before the host answered for them; "
                    + "the next sync deletes what is left: src/g2.c, src/g3.c",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);
            Assert.Contains("'src/g1.c' could not be removed: it is in use there. Run again once it can be removed.", harness.StandardError.ToString(), StringComparison.Ordinal);

            before = harness.StandardOutput.ToString().Length;

            Assert.True((await service.SyncAsync(temp.Path, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("vps")), copy, new SyncOptions(), cancellationToken)).Verified);
            Assert.Equal(["ssh vps: deleted src/g1.c", "ssh vps: deleted src/g3.c"], Deletions(harness, before));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A sync whose copy refuses some of its deletions makes the others, says each file it deleted and names each it could
    /// not, and ends as the first of those: no count or line says more was deleted than was. Red where the first refusal
    /// ended the deletions, the files after it neither deleted nor named.
    /// </summary>
    [Fact]
    public async Task ASyncWhoseCopyRefusesSomeOfItsDeletions_MakesTheOthers_AndNamesEachRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await SyncedWithFourGoneAsync(temp, harness, service, copy, cancellationToken);

            var refusing = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("vps")) { RefusesDeletion = [1, 3] };
            var before = harness.StandardOutput.ToString().Length;

            var raised = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, refusing, copy, new SyncOptions(), cancellationToken));

            Assert.Equal(
                (LegExit.InputsMoved, "'src/g0.c' could not be removed: it is in use there. Run again once it can be removed."),
                (raised.ExitCode, raised.Message));
            Assert.Equal(["ssh vps: deleted src/g1.c", "ssh vps: deleted src/g3.c"], Deletions(harness, before));
            Assert.Contains("'src/g2.c' could not be removed: it is in use there. Run again once it can be removed.", harness.StandardError.ToString(), StringComparison.Ordinal);
            Assert.Equal([4], refusing.DeletionRequests);
            Assert.Equal((true, false, true), (File.Exists(Path.Combine(copy, "src", "g0.c")), File.Exists(Path.Combine(copy, "src", "g1.c")), File.Exists(Path.Combine(copy, "src", "g2.c"))));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A sync whose deletions fill more than one request asks each file once, in order, a refusal in the first request ending
    /// none of the next: all the others are deleted and said, and the sync then ends as that refusal. Red where a file fell
    /// between two requests, or the first refusal kept the next from being asked.
    /// </summary>
    [Fact]
    public async Task ASyncsDeletionsThatFillTwoRequests_AreAllAskedOnce_ARefusalInTheFirstEndingItOnlyAfterTheLast()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await SyncedWithFourGoneAsync(temp, harness, service, copy, cancellationToken);

            // Two paths of eight bytes to a request, and no third.
            var twice = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("vps")) { Pieces = 20, RefusesDeletion = [1] };
            var before = harness.StandardOutput.ToString().Length;

            var raised = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, twice, copy, new SyncOptions(), cancellationToken));

            Assert.Equal("'src/g0.c' could not be removed: it is in use there. Run again once it can be removed.", raised.Message);
            Assert.Equal([2, 2], twice.DeletionRequests);
            Assert.Equal(["src/g0.c", "src/g1.c", "src/g2.c", "src/g3.c"], twice.DeleteAsked.Select(asked => asked.Path));
            Assert.Equal(["ssh vps: deleted src/g1.c", "ssh vps: deleted src/g2.c", "ssh vps: deleted src/g3.c"], Deletions(harness, before));
            Assert.Equal(["g0.c"], Directory.EnumerateFiles(Path.Combine(copy, "src"), "g*").Select(Path.GetFileName));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A stop that comes as one file of a request is answered ends the deletions there: the files after it stay, unanswered.
    /// Red where the stop was looked at only before the first of them.
    /// </summary>
    [Fact]
    public async Task AStopBetweenTwoDeletions_LeavesTheFilesAfterItWhereTheyAre()
    {
        using var copy = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var answered = new List<string>();

        copy.WriteFile("a.txt", "a");
        copy.WriteFile("b.txt", "b");
        copy.WriteFile("c.txt", "c");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SyncKit.Transport(new HarnessFactory()).DeleteFilesAsync(
            copy.Path,
            ["a.txt", "b.txt", "c.txt"],
            file =>
            {
                answered.Add(file.Path);
                stop.Cancel();
            },
            stop.Token));

        Assert.Equal(["a.txt"], answered);
        Assert.Equal((false, true, true), (File.Exists(copy.Combine("a.txt")), File.Exists(copy.Combine("b.txt")), File.Exists(copy.Combine("c.txt"))));
    }

    /// <summary>A copy in step with the tree, which has since lost four of its files: src/g0.c to src/g3.c.</summary>
    private static async Task SyncedWithFourGoneAsync(TempDirectory temp, HarnessFactory harness, ISyncService service, string copy, CancellationToken cancellationToken)
    {
        // Enough stay for the deletions to be well inside the bound.
        for (var index = 0; index < 20; index++)
        {
            temp.WriteFile(Path.Combine("src", $"k{index}.c"), "k\n");
        }

        string[] gone = ["g0.c", "g1.c", "g2.c", "g3.c"];

        Array.ForEach(gone, name => temp.WriteFile(Path.Combine("src", name), "g\n"));
        await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
        Array.ForEach(gone, name => File.Delete(temp.Combine("src", name)));
    }

    /// <summary>What the output has said deleted since it held <paramref name="before"/> characters, in order.</summary>
    private static IEnumerable<string> Deletions(HarnessFactory harness, int before)
        => harness.StandardOutput.ToString()[before..].Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Contains(": deleted ", StringComparison.Ordinal))
            .Select(line => line[line.IndexOf("ssh vps", StringComparison.Ordinal)..]);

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

        Assert.Equal(
            (LegExit.InputsMoved, false, $"'{temp.Path}' changed while it was read: 'src/a.c' went. Let it settle, then run again."),
            (moved.ExitCode, moved.Unmeasured, moved.Message));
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

        Assert.Equal(
            (LegExit.InputsMoved, $"'{source}' changed while it was read: 'CMakeLists.txt' went. Let it settle, then run again."),
            (opened.ExitCode, opened.Message));

        Directory.Delete(source, recursive: true);

        var gone = await Assert.ThrowsAsync<HarnessException>(() => service.ReadDirectoryAsync(source, cancellationToken));

        Assert.Equal(LegExit.InputsMoved, gone.ExitCode);
        Assert.Equal($"'{source}' is no longer there to be read. Let it settle, then run again.", gone.Message);
    }

    /// <summary>
    /// A copy of such a directory that does not hold what was read, once its sync has written it, is refused (13), as
    /// a tree's copy is - saying the directory it was to be a copy of, which is no tree: what stood in the copy's way, no
    /// command's failure. Red where it failed the sync (20).
    /// </summary>
    [Fact]
    public async Task ACopyOfADirectoryThatDoesNotHoldWhatWasRead_IsRefused()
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

        Assert.Equal(HarnessExit.Refused, unmatched.ExitCode);
        Assert.Equal(
            $"The copy at '{copy}' on {HostId.Local} does not match what was read of '{source}' after the sync: 1 file(s) still differ: "
            + "CMakeLists.txt. Nothing should be run against it.",
            unmatched.Message);
    }

    /// <summary>
    /// A verification that finds only a directory the copy still spells otherwise than the tree in case alone names it, as
    /// the copy spells it and as the tree does - never "0 file(s) still differ:" naming nothing. Red where only the files
    /// still differing were named.
    /// </summary>
    [Fact]
    public async Task AVerificationThatFindsADirectorySpeltOtherwise_NamesIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        var source = temp.Combine("deps", "json-src");
        var copy = temp.Combine("worker", ".harness-config", "deps", "json");

        temp.WriteFile(Path.Combine("deps", "json-src", "include", "json.hpp"), "#pragma once\n");

        var reading = await service.ReadDirectoryAsync(source, cancellationToken);

        // Everything the real transport does, except that the verification reads the copy as one that finds names in any case
        // and still spells the directory otherwise.
        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            VerifiedAs = read => new SyncManifest(
                read.Root,
                read.Entries.Values.Select(entry => entry.Path.StartsWith("include/", StringComparison.Ordinal) ? entry with { Path = "Include/" + entry.Path["include/".Length..] } : entry).ToDictionary(entry => entry.Path, StringComparer.Ordinal))
            {
                NamesIgnoreCase = true,
            },
        };

        var unmatched = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, transport, copy, cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"The copy at '{copy}' on {HostId.Local} does not match what was read of '{source}' after the sync: "
                + "1 directory(ies) still spelt otherwise than the tree: Include/ as include/. Nothing should be run against it."),
            (unmatched.ExitCode, unmatched.Message));
    }

    /// <summary>
    /// A verification that finds both kinds - a file still differing and a directory the copy still spells otherwise than the
    /// tree in case alone - names both, files first, in one sentence. Red where only the first kind found was named.
    /// </summary>
    [Fact]
    public async Task AVerificationThatFindsAFileAndADirectory_NamesBoth()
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

        // Everything the real transport does, except that the verification reads the copy as one that finds names in any case,
        // still spells the directory otherwise, and lacks the file.
        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            VerifiedAs = read => new SyncManifest(
                read.Root,
                read.Entries.Values
                    .Where(entry => entry.Path != "CMakeLists.txt")
                    .Select(entry => entry.Path.StartsWith("include/", StringComparison.Ordinal) ? entry with { Path = "Include/" + entry.Path["include/".Length..] } : entry)
                    .ToDictionary(entry => entry.Path, StringComparer.Ordinal))
            {
                NamesIgnoreCase = true,
            },
        };

        var unmatched = await Assert.ThrowsAsync<HarnessException>(() => service.SyncDirectoryAsync(reading, transport, copy, cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"The copy at '{copy}' on {HostId.Local} does not match what was read of '{source}' after the sync: "
                + "1 file(s) still differ: CMakeLists.txt; 1 directory(ies) still spelt otherwise than the tree: Include/ as include/. "
                + "Nothing should be run against it."),
            (unmatched.ExitCode, unmatched.Message));
    }

    /// <summary>
    /// The sync command ended by the machine's failure at a copy - its marker could not be written for a full disk, here or
    /// at a host's agent alike (HarnessException.Unmeasured) - ends with that failure's own code, 3, as a leg's command does,
    /// never as a command that failed. Red where every 3 the sync met was turned into a command that failed.
    /// </summary>
    [Fact]
    public async Task TheSyncCommand_EndedByTheMachinesFailureAtACopy_EndsWithItsOwnCode()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);
        var raised = new IOException("There is not enough space on the disk.", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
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
        transports.For(Arg.Any<HostReport>()).Returns(call => new RecordingTransport(
            SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new Uncreated(raised))),
            reports: call.Arg<HostReport>().Host));

        var service = SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), inspector: inspector, transports: transports);

        try
        {
            var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

            Assert.Equal(
                (LegExit.InputsMoved, $"'{marker}', which records how '{copy}' came to be and whether its last sync finished, could not be written: "
                    + "There is not enough space on the disk. Run again once it can be written."),
                (outcome.ExitCode, outcome.Message));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The sync command whose second host's agent ended on a file of its own the disk or the system refused - its 16, the
    /// machine's failure there as its 3 is (<see cref="LegExit.UnmeasuredAtAHost"/>) - ends with that failure's code, 3, as
    /// a host's 3 ends it, its message the agent's, and keeps the line of the host it synced before. Red where the command
    /// read only the code 3 as the machine's failure: the 16 escaped it, the command ended 16, and the first host's line was
    /// lost.
    /// </summary>
    [Fact]
    public Task TheSyncCommand_WhoseSecondHostsAgentEndsOnAFileOfItsOwn_EndsWithTheMachinesCode_KeepingTheFirstHostsLine()
    {
        const string said = "ssh pj: 'inspect' exited 16: There is not enough space on the disk.";

        return SecondHostEndingAsync(
            new HarnessException(HarnessExit.FileFailed, said) { Unmeasured = LegExit.UnmeasuredAtAHost(HarnessExit.FileFailed) },
            LegExit.InputsMoved,
            said);
    }

    /// <summary>
    /// The sync command whose second host meets a file of the harness's own that failed - 16 with no mark of the machine's
    /// failure at the copy (<see cref="HarnessException.Unmeasured"/>), as a pack of the tree's history the disk cannot hold
    /// is - ends in that failure's own code, 16, its message the failure's, and keeps the line of the host it synced before.
    /// Red where every 16 was read as a copy that could not be read or written (3), or kept no line.
    /// </summary>
    [Fact]
    public Task TheSyncCommand_WhoseSecondHostMeetsAFileOfTheHarnesssOwn_EndsInThatCode_KeepingTheFirstHostsLine()
    {
        const string said = "'/tmp/history.pack.writing' could not be written: There is not enough space on the disk.";

        return SecondHostEndingAsync(new HarnessException(HarnessExit.FileFailed, said), HarnessExit.FileFailed, said);
    }

    /// <summary>
    /// The sync command whose second host's copy is refused for what stood in its way (<see cref="SyncRefusals.Unmade"/>,
    /// 13), here or at its agent, ends in that refusal's code, its message the refusal's, and keeps the line of the host it
    /// synced before - the copy written and what was written there - the hosts after it left as they are. Red where only the
    /// machine's failure and a tree that moved kept the lines before: the refusal escaped the command whole, and what was
    /// written for the first host went unsaid.
    /// </summary>
    [Fact]
    public Task TheSyncCommand_WhoseSecondHostsCopyIsRefused_EndsInTheRefusalsCode_KeepingTheFirstHostsLine()
    {
        const string said = "ssh pj: 'inspect' exited 13: '/srv/copy/.git' is a link, which a sync never goes through.";

        return SecondHostEndingAsync(SyncRefusals.Unmade(said), HarnessExit.Refused, said);
    }

    /// <summary>
    /// The sync command whose second host is lost under its sync - unavailable (15), or work begun there not finished (21) -
    /// ends in that code, its message the host's, and keeps the line of the host it synced before - the copy written and what
    /// was written there - the hosts after it left as they are. Red where only the machine's failure, a tree that moved and a
    /// refusal kept the lines before: the lost host's ending escaped the command whole, and what was written for the first
    /// host went unsaid.
    /// </summary>
    /// <param name="code">The code the second host's sync ends in.</param>
    [Theory]
    [InlineData(HarnessExit.HostUnavailable)]
    [InlineData(HarnessExit.Incomplete)]
    public Task TheSyncCommand_WhoseSecondHostIsLost_EndsInThatCode_KeepingTheFirstHostsLine(int code)
    {
        var said = $"ssh pj: the connection ended before the host said how its work finished (exit {code.ToString(CultureInfo.InvariantCulture)}).";

        return SecondHostEndingAsync(new HarnessException(code, said), code, said);
    }

    /// <summary>
    /// The sync command whose second host ends it - lost (15), or its copy refused (13) - and whose holds on both copies then
    /// leave a claim keeps its own end: the host's code and words and the first host's line, the claim said after them. Red
    /// where the claim is raised over the answer: the command ended 16 saying the claim alone, and what was written for the
    /// first host, and why the second ended it, went unsaid.
    /// </summary>
    /// <param name="code">The code the second host's sync ends in.</param>
    [Theory]
    [InlineData(HarnessExit.HostUnavailable)]
    [InlineData(HarnessExit.Refused)]
    public Task TheSyncCommand_WhoseSecondHostEndsIt_AndWhoseHoldsLeaveAClaim_KeepsItsOwnEnd_TheClaimSaidBesideIt(int code)
    {
        const string Said = "ssh pj: the copy could not be read.";

        return SecondHostEndingAsync(code == HarnessExit.Refused ? SyncRefusals.Unmade(Said) : new HarnessException(code, Said), code, Said, claimLeft: true);
    }

    /// <summary>
    /// A dry run whose first host the sync would refuse - a directory the harness did not create, or deletions over the
    /// bound - and whose second host is lost, exits as the sync would, refused (13) with the first's refusal, what ended it at
    /// the second said after: the sync ends at the first host and never reaches the second. Red where the second's end
    /// answered in its place, in its own code, the first's refusal dropped.
    /// </summary>
    /// <param name="unclaimed">Whether the first host holds a directory the harness did not create, rather than too much to delete.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADryRunLosingAHostAfterOneItWouldBeRefused_ExitsWithThatRefusal_TheLostHostSaidAfter(bool unclaimed)
    {
        const string lost = "ssh pj: the connection ended before the host said how its work finished.";

        await SecondHostEndingAsync(
            new HarnessException(HarnessExit.HostUnavailable, lost),
            HarnessExit.Refused,
            said: null,
            dryRun: true,
            firstCopy: async (tree, copy, sync) =>
            {
                if (unclaimed)
                {
                    Directory.CreateDirectory(copy);
                    await File.WriteAllTextAsync(Path.Combine(copy, "mine.txt"), "mine\n", TestContext.Current.CancellationToken);
                    return;
                }

                await sync.SyncAsync(tree, SyncKit.Transport(new HarnessFactory()), copy, new SyncOptions(), TestContext.Current.CancellationToken);
                Directory.CreateDirectory(Path.Combine(copy, "extra"));

                for (var file = 0; file < 12; file++)
                {
                    await File.WriteAllTextAsync(Path.Combine(copy, "extra", $"x{file:00}.txt"), "x\n", TestContext.Current.CancellationToken);
                }
            },
            check: (outcome, first) =>
            {
                Assert.StartsWith(
                    unclaimed ? $"1 host(s) hold a directory the harness did not create, so a run would refuse them: {first}." : $"{first}: This sync would delete 12 of the ",
                    outcome.Message,
                    StringComparison.Ordinal);
                Assert.EndsWith($" Then the dry run went no further: {lost}", outcome.Message, StringComparison.Ordinal);
            });
    }

    /// <summary>
    /// The sync command of two hosts, the second's look at its copy ending in <paramref name="failure"/>: the command ends in
    /// <paramref name="code"/> with <paramref name="said"/>, the first host's line kept and the second's copy never written -
    /// where <paramref name="claimLeft"/> says so, its holds on the copies given back leaving a claim, said after that.
    /// </summary>
    /// <param name="failure">What the second host's look ends in.</param>
    /// <param name="code">The code the command ends in.</param>
    /// <param name="said">Its message, or null where <paramref name="check"/> reads it.</param>
    /// <param name="dryRun">Whether it is a dry run.</param>
    /// <param name="firstCopy">Makes each host's directory before the command, given the tree, the directory and a sync of it; none where left out.</param>
    /// <param name="check">What else is asked of the answer, given the first host.</param>
    /// <param name="claimLeft">Whether giving the holds on the copies back leaves a claim.</param>
    private async Task SecondHostEndingAsync(
        HarnessException failure,
        int code,
        string? said,
        bool dryRun = false,
        Func<string, string, SyncService, Task>? firstCopy = null,
        Action<CommandOutcome, HostId>? check = null,
        bool claimLeft = false)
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

        // The second host's agent ends its look at the copy, as RemoteSyncTransport raises a host's code.
        var reached = new List<HostId>();
        var claims = new SystemsClaimTests.Unremoved(harness.FileSystem) { LeavesFrom = int.MaxValue, LeavesAt = SystemsClaim.Of(new HarnessLayout(temp.Path, temp.Path).LockFile) };
        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call =>
        {
            var host = call.Arg<HostReport>().Host;
            reached.Add(host);

            // Both copies are held by now: the lock file's next claim is their give-back's.
            if (claimLeft && reached.Count == 2)
            {
                claims.LeavesFrom = 1;
            }

            return new RecordingTransport(SyncKit.Transport(harness), reports: host)
            {
                FailsInspecting = reached.Count == 2 ? failure : null,
            };
        });

        var service = SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), inspector: inspector, transports: transports, runLock: new RunLock(claims, harness.Output, harness.Identity, harness.HostCopyRecord));

        try
        {
            if (firstCopy is not null)
            {
                // Whichever host the command reaches first holds it: both do, and the second's is never looked at.
                await firstCopy(temp.Path, copies["pi"], service);
                await firstCopy(temp.Path, copies["pj"], service);
            }

            var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun), [], cancellationToken);

            Assert.Equal(2, reached.Count);
            Assert.Equal(
                (code, claimLeft ? $"{said} Then, met beside it: {SystemsClaimTests.LeftSaid(new HarnessLayout(temp.Path, temp.Path).LockFile)}" : said ?? outcome.Message),
                (outcome.ExitCode, outcome.Message));
            check?.Invoke(outcome, reached[0]);
            Assert.Equal($"{reached[0]}: {copies[reached[0].Name]}", (outcome.Details ?? [])[0]);
            Assert.DoesNotContain(outcome.Details ?? [], line => line.StartsWith($"{reached[1]}:", StringComparison.Ordinal));
            Assert.True(firstCopy is not null || !Directory.Exists(copies[reached[1].Name]), "the sync wrote the copy of a host whose agent ended on its own file");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// The sync command reads its tree once, for every host, so two hosts' copies are never two moments of a tree that
    /// moved in between: a file that changed once the first host's copy was made refuses the second's copy (13), naming the
    /// host, the file and the copy, after what it did for the first - no command failed, so never 20. Red where the moved
    /// tree ended the command as one that failed (SyncService.SyncHostsAsync).
    /// </summary>
    [Fact]
    public async Task TheSyncCommand_ReadsTheTreeOnceForEveryHost_AndIsRefusedWhereItMovedBetweenThem()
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
            Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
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
                var unknown = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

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
    private sealed class GoneWhenOpened(Core.FileSystem.IFileSystem inner, string gone, bool withItsDirectory = false)
        : HeldThrough(inner, new Native(gone, withItsDirectory))
    {
        private sealed class Native(string gone, bool withItsDirectory) : PassThroughNative
        {
            public override Microsoft.Win32.SafeHandles.SafeFileHandle OpenFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path)
                => !SamePlace(path, gone) ? base.OpenFile(parent, name, path)
                    : withItsDirectory ? throw new DirectoryNotFoundException($"Could not find a part of the path '{path}'.")
                    : throw new FileNotFoundException($"Could not find file '{path}'.", path);
        }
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
    public async Task ACopyThatHoldsTheTreeAlready_IsReadOnce_AndOneCarriedIntoIsReadBack()
    {
        // The reading a sync's plan is made from says every byte of the copy: where nothing is carried after it, a second one
        // says nothing more, and costs a whole tree's bytes on every unchanged build. What was carried is read back.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Assert.Equal((1, 1), await ReadsAsync());
            Assert.Equal((1, 0), await ReadsAsync());

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "changed\n", cancellationToken);
            Assert.Equal((2, 1), await ReadsAsync());

            // Written in the copy itself since: the one reading sees it, and it is put right and read back.
            await File.WriteAllTextAsync(Path.Combine(copy, "src", "b.c"), "another's\n", cancellationToken);
            Assert.Equal((2, 1), await ReadsAsync());
            Assert.Equal((1, 0), await ReadsAsync());
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }

        // How often the copy's files were read, and whether anything was carried into it.
        async Task<(int Reads, int Carried)> ReadsAsync()
        {
            var transport = new RecordingTransport(SyncKit.Transport(harness));
            var synced = await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), cancellationToken);

            Assert.True(synced.Verified);

            return (transport.ManifestsRead, synced.Plan.IsUpToDate ? 0 : 1);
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
    /// that is not there, one that is a file, one holding no file, and the whole copy, each said by name. The first three
    /// are what stands in the pull's way, refused (13) as a file named that is not there is - no command failed, and pulling
    /// again meets them again - and the whole copy a usage error (10). Red where any kept a leg's failure's code (20).
    /// </summary>
    [Theory]
    [InlineData("absent/", HarnessExit.Refused, "'absent/' is not in '", "nothing is at that path there.")]
    [InlineData("beside.txt/", HarnessExit.Refused, "'beside.txt/' names a directory, and a file is at that path in '", "name it without the separator at its end.")]
    [InlineData("empty/", HarnessExit.Refused, "'empty/' holds no file in '", ": nothing to bring back from it.")]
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
    /// On Linux and macOS a directory a pull names holding a backslash is refused by the name it was given where it cannot be
    /// brought back - 'out\deep/' not there, or a file there, said as 'out\deep/', the one name it is there - never as
    /// 'out/deep/', another place. Red where the listing named it with every backslash turned to '/'. Windows reads a
    /// backslash as a separator (ADirectoryThePullNamesThatItCannotBringBack_IsSaidByName_BeforeAnyFileCrosses).
    /// </summary>
    /// <param name="file">Whether a file is at that path.</param>
    /// <param name="starts">How the refusal starts.</param>
    /// <param name="ends">How it ends.</param>
    [Theory]
    [InlineData(false, "'out\\deep/' is not in '", "nothing is at that path there.")]
    [InlineData(true, "'out\\deep/' names a directory, and a file is at that path in '", "name it without the separator at its end.")]
    public async Task ADirectoryThePullNamesHoldingABackslash_IsRefusedByTheNameItWasGiven(bool file, string starts, string ends)
    {
        Assert.SkipWhen(PathContainment.IsSeparator('\\'), "Only a system whose separator is '/' alone holds a backslash in a name.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var landing = Path.Combine(temp.Path, "artefacts");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            if (file)
            {
                await File.WriteAllTextAsync(Path.Combine(copy, "out\\deep"), "a file\n", cancellationToken);
            }

            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.PullAsync(
                SyncKit.Transport(harness), copy, landing, ["out\\deep/"], [], cancellationToken));

            Assert.Equal(HarnessExit.Refused, failure.ExitCode);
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

        var kept = Assert.Single(await SyncKit.Transport(new HarnessFactory()).RemoveEmptyDirectoriesAsync(copy.Path, [new PrunedDirectory("pkg", Hollow: false)], answered: null, TestContext.Current.CancellationToken));
        var answer = SyncServe.Answer(new SyncPruneAnswer([kept]));

        Assert.False(kept.Removed);
        Assert.Equal(names, kept.Held);
        Assert.All(names, name => Assert.Contains($"\"{name}\"", answer, StringComparison.Ordinal));
    }

    /// <summary>
    /// A link a copy holds - one a leg's work could have put there, leading to a place hidden from that work - is never
    /// gone through: a file read through it, a directory listed through it, a file written or removed through it and a
    /// directory emptied through it are each refused or passed by, and what it leads to is neither carried back nor touched.
    /// A read and a listing refused for it, as a pull reads the copy, are what stands in their way, never a file failure the
    /// harness met nor a leg's failure: each is refused (<see cref="HarnessExit.Refused"/>, <see cref="SyncRefusals.Unmade"/>),
    /// the read saying it found no file for a link; a write and a removal, as a copy is made, refuse the copy alike, the
    /// removal by the one refusal of every removal from a copy (<see cref="SyncRefusals.Unremoved"/>); and architecture says
    /// so. Red where any of them ends as a leg's failure or a file failure, or architecture says another end.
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
        var deleted = await Assert.ThrowsAsync<HarnessException>(() => transport.DeleteFileAsync(copy.Path, "out/key.txt", cancellationToken));

        Assert.Equal(
            $"'out/key.txt' could not be removed from '{copy.Path}': '{copy.Combine("out", "key.txt")}' is reached through the link '{copy.Combine("out")}', which the tool never follows in a place an isolated process writes.",
            deleted.Message);
        Assert.IsType<DssHarness.Core.FileSystem.LinkOnTheWayException>(deleted.InnerException);
        var emptied = await transport.RemoveEmptyDirectoriesAsync(copy.Path, [new PrunedDirectory("out/empty", Hollow: false)], answered: null, cancellationToken);

        Assert.Equal(
            $"'out/key.txt' could not be read in '{copy.Path}': '{copy.Combine("out", "key.txt")}' is reached through the link '{copy.Combine("out")}', which the tool never follows in a place an isolated process writes.",
            read.Message);
        Assert.Equal($"'out/' is reached through the link '{copy.Combine("out")}' in '{copy.Path}', which a pull never follows: a copy is a place a leg's work writes.", listed.Message);
        Assert.StartsWith($"'out/key.txt' could not be written to '{copy.Path}': '{copy.Combine("out", "key.txt")}' is reached through the link", written.Message, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.Refused, NoFileReason.Link, HarnessExit.Refused, HarnessExit.Refused, HarnessExit.Refused),
            (read.ExitCode, read.NoFile, listed.ExitCode, written.ExitCode, deleted.ExitCode));
        Assert.Empty(emptied);
        Assert.Equal("a credential", File.ReadAllText(hidden.Combine("key.txt")));
        Assert.True(Directory.Exists(hidden.Combine("empty")));
        Assert.Contains(
            Prose.Words(
                "so no read, write, removal or listing of a sync goes through one below the copy's root (`UnfollowedFiles`): each is "
                + $"refused naming the link, what stands in the copy's way (`13`, `{nameof(SyncRefusals)}.{nameof(SyncRefusals.Unmade)}`), never "
                + "a leg's failure, and a directory reached through one is never emptied."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the place a pull lands leads cannot be told past a place, its room is never weighed as room that could not be
    /// read - warned of and gone on past - but raised as the walk raised it, naming the place, before any file crosses.
    /// </summary>
    [Fact]
    public async Task APullsLandingUntoldPastAPlace_IsRaisedAsItsRoomIsWeighed_NeverGoneOnPastUnweighed()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        temp.WriteFile(Path.Combine("out", "one.txt"), "x");
        var landing = temp.Combine("landing");
        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.SpaceAt), landing);
        var service = SyncKit.Service(harness, fileSystem: untold);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => service.PullAsync(SyncKit.Transport(harness), temp.Path, landing, ["out/"], [], cancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.False(Directory.Exists(landing), "A file crossed before the room was weighed.");
    }

    /// <summary>
    /// A directory of a thousand files holding three gigabytes together is listed whole, in the order of its paths, by
    /// their sizes alone with no file read, and a pull of it is weighed against the room where it lands: one with no room
    /// for it is refused (13) before any file crosses, naming both and that nothing was brought back or changed - red where it
    /// is said as a failure of what was written (20). Held to 256 files and a gigabyte, a step's directory of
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

        Assert.Equal(
            (HarnessExit.Refused, $"the files a pull names hold {DiskSpace.Size(each * Files)}, and '{landing}' has {cramped.SpaceAt(landing).Describe()}: "
                + "nothing was brought back, and nothing there was changed; make room there, or name less."),
            (refusal.ExitCode, refusal.Message));
        Assert.False(Directory.Exists(landing), "A file crossed before the room was weighed.");

        // Past the 804,519,909 bytes one request held whole, the largest file that could cross before files crossed in pieces.
        const long PastOneRequest = 804_519_910;
        var huge = new SizedFiles(harness.FileSystem, temp.Combine("out", "0000.txt"), PastOneRequest);
        var large = await SyncKit.Transport(harness, huge).ListFilesAsync(temp.Path, "out", null, cancellationToken);

        Assert.Equal(new SyncListedFile("out/0000.txt", PastOneRequest), large.Files[0]);
        Assert.Equal(Files, large.Files.Count);
    }

    /// <summary>
    /// A pull whose listing answers files holding more bytes together than a count of bytes holds - which no copy holds - is
    /// refused as an answer this build cannot read (15), before anything is weighed or crosses. Red where the sum was the
    /// runtime's checked one: it raised its overflow, and the pull ended as a defect of the tool (70).
    /// </summary>
    [Fact]
    public async Task APullListingMoreBytesThanACountHolds_IsRefusedAsAnAnswerThisBuildCannotRead()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        Directory.CreateDirectory(temp.Combine("out"));
        await File.WriteAllTextAsync(temp.Combine("out", "a.bin"), "a", cancellationToken);
        await File.WriteAllTextAsync(temp.Combine("out", "b.bin"), "b", cancellationToken);

        // Each file past half of what a count of bytes holds, as the listing reads their sizes.
        var sized = new SizedFiles(harness.FileSystem, file: null, (long.MaxValue / 2) + 1);
        var landing = temp.Combine("landing");
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness).PullAsync(SyncKit.Transport(harness, sized), temp.Path, landing, ["out/"], [], cancellationToken));

        Assert.Equal((HarnessExit.HostUnavailable, PastACount()), (refusal.ExitCode, refusal.Message));
        Assert.False(Directory.Exists(landing), "A file crossed before the pull was weighed.");
    }

    /// <summary>
    /// On Windows a Linux host's listing of 'out/' may name 'out/a\b.bin' - the file 'a\b.bin', a '\' a character of its name
    /// there - beside 'out/a/b.bin'; landed as paths given as written, both would land at 'out\a\b.bin', one over the other
    /// and over what was there. The names a copy lists are its own, a way of names, so the pull refuses one this machine
    /// would take for another, naming it, before any file crosses: what was there is as it was. A path the user wrote keeps
    /// its own reading (<see cref="OnWindows_APathGivenAsWrittenWithABackslash_ResolvesToTheFileItNames"/>). A listed name
    /// Windows reads otherwise - 'a:b.bin', a stream of 'a', or 'a&lt;b.bin', which it holds in no name - is refused so
    /// too, naming it, before any file crosses. Red where the files a copy lists were landed as paths given as written:
    /// 'out/a/b.bin' was written over; and where a ':' or a character Windows holds in no name was taken as one: 'a:b.bin'
    /// landed as a stream of 'out/a', and 'a&lt;b.bin' failed as it was written, the pull cut part way.
    /// </summary>
    /// <param name="listed">The file the host lists beside what its copy holds.</param>
    /// <param name="name">The name of it this machine takes for another.</param>
    [Theory]
    [InlineData(@"out/a\b.bin", @"a\b.bin")]
    [InlineData("out/a:b.bin", "a:b.bin")]
    [InlineData("out/a<b.bin", "a<b.bin")]
    public async Task OnWindows_APullListingANameHoldingABackslash_IsRefusedNamingIt_NothingOverwritten(string listed, string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a '\\' in a name as a separator.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        temp.WriteFile(Path.Combine("copy", "out", "a", "b.bin"), "theirs");
        temp.WriteFile(Path.Combine("landing", "out", "a", "b.bin"), "mine");

        // The listing a Linux host gives of its 'out/' holding both, made here by hand.
        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            ListedAs = listing => listing with { Files = [new SyncListedFile(listed, 6), .. listing.Files] },
        };
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness).PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), ["out/"], [], cancellationToken));

        Assert.Equal((HarnessExit.Refused, TakenForAnother(listed, name)), (refusal.ExitCode, refusal.Message));
        Assert.Empty(transport.PulledHidden);
        Assert.Equal("mine", await File.ReadAllTextAsync(temp.Combine("landing", "out", "a", "b.bin"), cancellationToken));
    }

    /// <summary>
    /// On Windows a file the user names for a pull - written as it is, a Linux host's file whose name holds a ':', a '*' or a
    /// '?' - is one Windows holds in no name: refused naming the name (13) as the pull's files are admitted where they land,
    /// before any file crosses - the file named before it never landed - and never left to fail as it is written, which ended
    /// the pull as a defect (70) after the files before it crossed. Red where a file named was admitted by no reading of its
    /// own: the first file crossed, and the second ended the pull as a defect.
    /// </summary>
    /// <param name="named">The file named, as written.</param>
    /// <param name="name">The name of it Windows holds in no name.</param>
    [Theory]
    [InlineData("out/a:b.bin", "a:b.bin")]
    [InlineData("out/a*b.bin", "a*b.bin")]
    [InlineData(@"out\a?.bin", "a?.bin")]
    public async Task OnWindows_APullNamingAFileWindowsHoldsInNoName_IsRefusedNamingIt_BeforeAnyFileCrosses(string named, string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows holds no ':', '*' or '?' in a name.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        temp.WriteFile(Path.Combine("copy", "out", "ok.bin"), "theirs");
        Directory.CreateDirectory(temp.Combine("landing"));

        var transport = new RecordingTransport(SyncKit.Transport(harness));
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness).PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), ["out/ok.bin", named], [], cancellationToken));

        Assert.Equal((HarnessExit.Refused, TakenForAnother(PathContainment.Forward(named), name)), (refusal.ExitCode, refusal.Message));
        Assert.Empty(transport.PulledHidden);
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("landing")));
    }

    /// <summary>
    /// On Windows a path given as written whose name Windows holds in no name - 'a:b.bin', 'a*b.bin', 'a?.bin' - is refused
    /// naming that name (13) as it is resolved, as one a tree carries is: every write of a pull asks its own path again as it
    /// acts. Red where the reading as written asked only for names Windows trims or takes for a device: the path resolved,
    /// and its write ended the pull as a defect.
    /// </summary>
    /// <param name="written">The path, as written.</param>
    /// <param name="name">The name of it Windows holds in no name.</param>
    [Theory]
    [InlineData("out/a:b.bin", "a:b.bin")]
    [InlineData(@"out\a*b.bin", "a*b.bin")]
    [InlineData("a?.bin", "a?.bin")]
    public void OnWindows_APathGivenAsWrittenNamingANameWindowsHoldsInNoName_IsRefusedNamingIt(string written, string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows holds no ':', '*' or '?' in a name.");

        using var temp = new TempDirectory();
        var transport = (LocalSyncTransport)SyncKit.Transport(new HarnessFactory());

        var refusal = Assert.Throws<HarnessException>(() => transport.Resolve(temp.Path, written));

        Assert.Equal((HarnessExit.Refused, TakenForAnother(written, name)), (refusal.ExitCode, refusal.Message));
    }

    /// <summary>
    /// A held directory asked for an entry by a name this system holds in no name - on Windows one holding a ':', a '*' or a
    /// '?' - raises what this system's own calls raise for a name no entry can have, which every held caller reads as the
    /// system's refusal of such a name (<see cref="HeldDirectory.NoEntryNamed"/>), naming the entry's path as the system does,
    /// and writes nothing. An entry given such a name as it is renamed in place, or renamed, linked or copied into another held
    /// directory, is named where it was to go. Red where it raised an argument's error, which no caller reads, so the command
    /// ended as a defect, and where the path named was in the directory the entry came from, or below the entry itself.
    /// </summary>
    /// <param name="name">The name.</param>
    [Theory]
    [InlineData("a:b.bin")]
    [InlineData("a*b.bin")]
    [InlineData("a?.bin")]
    public void OnWindows_AHeldDirectoryAskedForANameWindowsHoldsInNoName_RaisesWhatNoEntryNamedReads(string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows holds no ':', '*' or '?' in a name.");

        using var temp = new TempDirectory();
        using var held = HeldDirectory.Hold(temp.Path, temp.Path, make: false);

        var raised = Assert.Throws<NoPathException>(() => held.Write(name, stream => stream.WriteByte(1)));

        Assert.Equal((true, $"'{name}' is no name this system holds an entry by : '{Path.Join(held.Path, name)}'"), (HeldDirectory.NoEntryNamed(raised), raised.Message));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));

        using var elsewhere = new TempDirectory();
        using var into = HeldDirectory.Hold(elsewhere.Path, elsewhere.Path, make: false);
        temp.WriteFile("file.bin", "held");
        Directory.CreateDirectory(temp.Combine("folder"));

        Assert.Equal(
            [.. Enumerable.Repeat($"'{name}' is no name this system holds an entry by : '{Path.Join(into.Path, name)}'", 3), $"'{name}' is no name this system holds an entry by : '{Path.Join(held.Path, name)}'"],
            new Action[]
            {
                () => held.Move("file.bin", into, name, replace: false),
                () => held.Link("file.bin", into, name),
                () => held.CopyLink("file.bin", into, name),
                () => held.Renamed("folder", name, replace: false).Dispose(),
            }.Select(given => Assert.Throws<NoPathException>(given).Message));
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere.Path));
        Assert.Equal(["file.bin", "folder"], Directory.GetFileSystemEntries(temp.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Where the files a pull brings back land on a file system that finds names in any case, as Windows' and macOS' do, a
    /// copy's listing naming one file two ways in case alone - a Linux host's 'out/A.bin' beside 'out/a.bin', or 'out/X/a.bin'
    /// beside 'out/x/a.bin' - is refused naming both spellings, before any file crosses: the two would land as one, one over
    /// the other, and the pull said both brought back. Red where the listing was not walked as the landing finds names: both
    /// crossed, one lost; and where the last name of each file was not walked: the file case crossed.
    /// </summary>
    /// <param name="listed">The file the copy lists beside what it holds.</param>
    /// <param name="held">The file the copy holds, by its path below the copy's root.</param>
    /// <param name="first">The spelling met first.</param>
    /// <param name="second">The other.</param>
    [Theory]
    [InlineData("out/A.bin", "out/a.bin", "out/A.bin", "out/a.bin")]
    [InlineData("out/X/a.bin", "out/x/a.bin", "out/X/a.bin", "out/x/a.bin")]
    public async Task APullListingOneNameTwoWaysInCase_IsRefusedNamingBoth_WhereTheyLandAsOne(string listed, string held, string first, string second)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        Assert.SkipUnless(
            PathCase.ComparisonOf(PathCase.Nearest(harness.FileSystem, temp.Path)) == StringComparison.OrdinalIgnoreCase,
            "Only a file system that finds names in any case holds two spellings of a name as one.");

        temp.WriteFile(Path.Combine(["copy", .. held.Split('/')]), "theirs");
        Directory.CreateDirectory(temp.Combine("landing"));

        // The listing a Linux host gives of its 'out/' holding both spellings, made here by hand.
        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            ListedAs = listing => listing with { Files = [new SyncListedFile(listed, 6), .. listing.Files] },
        };
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness).PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), ["out/"], [], cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused,
                $"local gives '{first}' and '{second}', one name spelt two ways in case alone, and the file system of '{temp.Combine("landing")}' "
                + "finds names in any case, so the two would land as one, one over the other: nothing was brought back, and nothing there "
                + "was changed; keep one spelling of it on local, or pull into a tree whose file system heeds case."),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(transport.PulledHidden);
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("landing")));
    }

    /// <summary>
    /// A copy that lists different files below two spellings of one directory, 'out/X/c.bin' and 'out/x/b.bin', has both
    /// brought back, each by its own name, wherever they land: where names are found in any case, both are in the one directory
    /// there, no file over another. Red, where names are found so, when the pull was refused for the directory alone.
    /// </summary>
    [Fact]
    public async Task APullOfDifferentFilesBelowTwoSpellingsOfADirectory_BringsBackBoth()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("copy", "out", "X", "c.bin"), "see");
        temp.WriteFile(Path.Combine("copy", "out", "x", "b.bin"), "bee");
        Directory.CreateDirectory(temp.Combine("landing"));

        // The listing a Linux host gives of the two, made here by hand: this machine's copy may hold both in one directory.
        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            ListedAs = listing => listing with { Files = [new SyncListedFile("out/X/c.bin", 3), new SyncListedFile("out/x/b.bin", 3)] },
        };
        var pulled = await SyncKit.Service(harness).PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), ["out/"], [], cancellationToken);

        Assert.Equal((null, "out/X/c.bin|out/x/b.bin"), (pulled.Stopped, string.Join('|', pulled.Files)));
        Assert.Equal("see", await File.ReadAllTextAsync(temp.Combine("landing", "out", "X", "c.bin"), cancellationToken));
        Assert.Equal("bee", await File.ReadAllTextAsync(temp.Combine("landing", "out", "x", "b.bin"), cancellationToken));
    }

    /// <summary>
    /// Where the files a pull brings back land on a file system that takes the two Unicode forms of a name for one, a copy's
    /// listing holding both - as a Linux host's may - is refused naming both, and the characters they differ in, before any
    /// file crosses; where it keeps them apart, both cross. Red where the landing's names were compared by case alone: both
    /// crossed, one over the other.
    /// </summary>
    /// <param name="takes">Whether the file system they land on takes the two forms for one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APullListingOneNameInTwoForms_IsRefusedNamingBoth_OnlyWhereTheyLandAsOne(bool takes)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("copy", "out", FormsOf.Composed), "theirs");
        temp.WriteFile(Path.Combine("copy", "out", FormsOf.Decomposed), "theirs");
        Directory.CreateDirectory(temp.Combine("landing"));

        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            ListedAs = listing => listing with { Files = [new SyncListedFile("out/" + FormsOf.Decomposed, 6), new SyncListedFile("out/" + FormsOf.Composed, 6)] },
        };

        Task PullAsync() => SyncKit.Service(harness, fileSystem: new FormsOf(harness.FileSystem, takes))
            .PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), ["out/"], [], cancellationToken);

        if (!takes)
        {
            await PullAsync();

            Assert.Equal(2, transport.PulledHidden.Count);
            return;
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(PullAsync);

        Assert.Equal(
            (HarnessExit.Refused,
                $"local gives 'out/{FormsOf.Decomposed}' and 'out/{FormsOf.Composed}', one name spelt two ways - U+0065 U+0301 in the first, U+00E9 in the "
                + $"second - and the file system of '{temp.Combine("landing")}' takes the two for one, so the two would land as one, one over the other: "
                + "nothing was brought back, and nothing there was changed; keep one spelling of it on local, or pull into a tree whose file system "
                + "keeps the two apart."),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(transport.PulledHidden);
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("landing")));
    }

    /// <summary>
    /// A file beside a directory in two spellings of one name - both listed by the copy, or one or both named by --pull - is
    /// refused, where the landing takes the two for one, as the two that can never both land, the directory's spelling ending
    /// in '/' after the whole path --pull names below it, the characters of each said in the order the two are, with a way out
    /// that is not what --pull names already and that a pull following it is not refused over: followed - the host keeping one
    /// of the two, or --pull naming what it says - it brings back the one file the copy then holds. Red where they were said to
    /// land one over the other, where the way out was to name the file as the host spells the directory, and where the
    /// characters of the host's spelling, said second, were given as the first's.
    /// </summary>
    /// <param name="held">The file the copy lists below '@', its 'out/', beside what else it lists.</param>
    /// <param name="besides">Another it lists there, or none.</param>
    /// <param name="pulled">What --pull names, parted by ','.</param>
    /// <param name="said">Who spelt the two, as the refusal says it.</param>
    /// <param name="first">The characters of the first of the two the other does not hold.</param>
    /// <param name="second">The characters of the second.</param>
    /// <param name="file">The place, as the file spells it.</param>
    /// <param name="way">The way out it names.</param>
    /// <param name="again">What a pull following the way out names, parted by ','.</param>
    /// <param name="brought">The one file the copy holds and lists then - where the way out is the host's, it keeps this alone - which that pull brings back.</param>
    [Theory]
    [InlineData(
        "out/" + FormsOf.Composed, "out/" + FormsOf.Decomposed + "/x.bin", "out/", "local gives 'out/" + FormsOf.Composed + "' and 'out/" + FormsOf.Decomposed + "/'",
        "U+00E9", "U+0065 U+0301", "out/" + FormsOf.Composed, "keep one of them on local, or pull into a tree whose file system keeps the two apart.",
        "out/", "out/" + FormsOf.Composed)]
    [InlineData(
        "out/" + FormsOf.Decomposed + "/x.bin", null, "out/,out/" + FormsOf.Composed,
        "--pull names 'out/" + FormsOf.Composed + "' where local lists 'out/" + FormsOf.Decomposed + "/'",
        "U+00E9", "U+0065 U+0301", "out/" + FormsOf.Composed,
        "name the directory as local spells it, with a '/' at its end, or one of them alone, or pull into a tree whose file system keeps the two apart.",
        "out/" + FormsOf.Decomposed + "/", "out/" + FormsOf.Decomposed + "/x.bin")]
    [InlineData(
        "out/" + FormsOf.Decomposed + "/x.bin", null, "out/" + FormsOf.Decomposed + "/,out/" + FormsOf.Composed,
        "--pull names 'out/" + FormsOf.Composed + "' where local lists 'out/" + FormsOf.Decomposed + "/'",
        "U+00E9", "U+0065 U+0301", "out/" + FormsOf.Composed,
        "name one of them alone, or pull into a tree whose file system keeps the two apart.",
        "out/" + FormsOf.Decomposed + "/", "out/" + FormsOf.Decomposed + "/x.bin")]
    [InlineData(
        "out/" + FormsOf.Composed, null, "out/,out/" + FormsOf.Decomposed + "/x.bin",
        "--pull names 'out/" + FormsOf.Decomposed + "/x.bin', below 'out/" + FormsOf.Decomposed + "/', where local lists 'out/" + FormsOf.Composed + "'",
        "U+0065 U+0301", "U+00E9", "out/" + FormsOf.Composed, "name only what local holds, or one of them alone, or pull into a tree whose file system keeps the two apart.",
        "out/", "out/" + FormsOf.Composed)]
    [InlineData(
        "out/x.bin", null, "out/" + FormsOf.Composed + ",out/" + FormsOf.Decomposed + "/x.bin",
        "--pull names 'out/" + FormsOf.Composed + "' and 'out/" + FormsOf.Decomposed + "/x.bin', below 'out/" + FormsOf.Decomposed + "/'",
        "U+00E9", "U+0065 U+0301", "out/" + FormsOf.Composed, "name one of them, or pull into a tree whose file system keeps the two apart.",
        "out/" + FormsOf.Composed, "out/" + FormsOf.Composed)]
    [InlineData(
        "out/x.bin", null, "out/" + FormsOf.Decomposed + "/x.bin,out/" + FormsOf.Composed,
        "--pull names 'out/" + FormsOf.Decomposed + "/x.bin', below 'out/" + FormsOf.Decomposed + "/', and 'out/" + FormsOf.Composed + "'",
        "U+0065 U+0301", "U+00E9", "out/" + FormsOf.Composed, "name one of them, or pull into a tree whose file system keeps the two apart.",
        "out/" + FormsOf.Decomposed + "/x.bin", "out/" + FormsOf.Decomposed + "/x.bin")]
    public async Task APullOfAFileBesideADirectoryOfItsNameInAnotherForm_IsRefusedAsTwoThatCanNeverBothLand(
        string held, string? besides, string pulled, string said, string first, string second, string file, string way, string again, string brought)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        foreach (var directory in pulled.Split(',').Where(named => named.EndsWith('/')))
        {
            temp.WriteFile(Path.Combine("copy", directory, "x.bin"), "theirs");
        }

        Directory.CreateDirectory(temp.Combine("copy"));
        Directory.CreateDirectory(temp.Combine("landing"));

        // The listing a Linux host gives of its 'out/', made here by hand: this machine's copy may hold the two as one.
        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            ListedAs = listing => listing with
            {
                Files = besides is null ? [new SyncListedFile(held, 6)] : [new SyncListedFile(held, 6), new SyncListedFile(besides, 6)],
            },
        };
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness, fileSystem: new FormsOf(harness.FileSystem, takes: true))
                .PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), pulled.Split(','), [], cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused,
                $"{said}, one name spelt two ways - {first} in the first, {second} in the second - and the file system of '{temp.Combine("landing")}' takes the two "
                + $"for one, so '{file}' would be a file of one and a directory of the other, which can never both land: nothing was brought back, and nothing "
                + $"there was changed; {way}"),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(transport.PulledHidden);
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("landing")));

        // The way out, followed: the copy holds and lists the one file then, which the pull brings back.
        temp.WriteFile(Path.Combine(["copy", .. brought.Split('/')]), "theirs");
        Directory.CreateDirectory(temp.Combine("again"));

        var followed = await SyncKit.Service(harness, fileSystem: new FormsOf(harness.FileSystem, takes: true)).PullAsync(
            new RecordingTransport(SyncKit.Transport(harness)) { ListedAs = listing => listing with { Files = [new SyncListedFile(brought, 6)] } },
            temp.Combine("copy"),
            temp.Combine("again"),
            again.Split(','),
            [],
            cancellationToken);

        Assert.Equal([brought], followed.Files);
    }

    /// <summary>
    /// A file --pull names beside the directory it names as the host spells it, in the other form of one name, where the
    /// landing takes the two for one and the host holds both, is refused with a way out that is not what --pull names already
    /// - one of them alone - and a pull following it brings back each. Red where the way out was to name the directory as the
    /// host spells it, which --pull did.
    /// </summary>
    [Fact]
    public async Task APullOfAFileBesideTheDirectoryItNamesInAnotherForm_BothOnTheHost_IsRefusedWithAWayOutThatPulls()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        string[] pulled = ["out/" + FormsOf.Decomposed + "/", "out/" + FormsOf.Composed];

        temp.WriteFile(Path.Combine("copy", "out", FormsOf.Decomposed, "x.bin"), "theirs");

        Assert.SkipWhen(
            Directory.Exists(temp.Combine(Path.Combine("copy", "out", FormsOf.Composed))),
            "Only a file system that keeps the two forms of a name apart holds a file beside a directory in the other form.");

        temp.WriteFile(Path.Combine("copy", "out", FormsOf.Composed), "typed");

        var service = SyncKit.Service(harness, fileSystem: new FormsOf(harness.FileSystem, takes: true));

        Task<SyncPull> PullAsync(string landing, IReadOnlyList<string> paths)
        {
            Directory.CreateDirectory(temp.Combine(landing));

            return service.PullAsync(new RecordingTransport(SyncKit.Transport(harness)), temp.Combine("copy"), temp.Combine(landing), paths, [], cancellationToken);
        }

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => PullAsync("landing", pulled));

        Assert.Equal(
            (HarnessExit.Refused,
                $"--pull names 'out/{FormsOf.Composed}' where local lists 'out/{FormsOf.Decomposed}/', one name spelt two ways - U+00E9 in the first, U+0065 "
                + $"U+0301 in the second - and the file system of '{temp.Combine("landing")}' takes the two for one, so 'out/{FormsOf.Composed}' would be a file "
                + "of one and a directory of the other, which can never both land: nothing was brought back, and nothing there was changed; name one of them "
                + "alone, or pull into a tree whose file system keeps the two apart."),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("landing")));

        // The way out, followed: each of the two alone is brought back.
        Assert.Equal([$"out/{FormsOf.Decomposed}/x.bin"], (await PullAsync("directory", [pulled[0]])).Files);
        Assert.Equal([pulled[1]], (await PullAsync("file", [pulled[1]])).Files);
    }

    /// <summary>
    /// A file --pull names in another form than its host lists it, where the landing takes the two for one, is refused as one
    /// file over the other, --pull's spelling said first and its own characters first with it. Red where the characters were
    /// given in the order the two were walked: the host's as the first's.
    /// </summary>
    [Fact]
    public async Task APullNamingAFileItListsInAnotherForm_IsRefusedGivingEachItsOwnCharacters()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("copy", "out", FormsOf.Decomposed), "theirs");
        Directory.CreateDirectory(temp.Combine("landing"));

        var transport = new RecordingTransport(SyncKit.Transport(harness))
        {
            ListedAs = listing => listing with { Files = [new SyncListedFile("out/" + FormsOf.Decomposed, 6)] },
        };
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness, fileSystem: new FormsOf(harness.FileSystem, takes: true))
                .PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), ["out/", "out/" + FormsOf.Composed], [], TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.Refused,
                $"--pull names 'out/{FormsOf.Composed}' where local lists 'out/{FormsOf.Decomposed}', one name spelt two ways - U+00E9 in the first, U+0065 U+0301 in "
                + $"the second - and the file system of '{temp.Combine("landing")}' takes the two for one, so the two would land as one, one over the other: "
                + "nothing was brought back, and nothing there was changed; name it as local spells it, or one of them alone, or pull into a tree whose file system "
                + "keeps the two apart."),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(transport.PulledHidden);
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("landing")));
    }

    /// <summary>
    /// The files a user names for a pull are walked over where they land with every file a copy lists: on a file system that
    /// finds names in any case, 'out/A.bin' and 'out/a.bin' named together, or 'out/A.bin' named beside the 'out/a.bin' a
    /// listing of 'out/' gives, land as one - refused naming both spellings and who spelt each (13) before any file
    /// crosses: --pull, or the host that lists it, the way out naming what to change. Red where the files named were not
    /// walked: both crossed, one over the other, and the pull said both brought back; and where a spelling --pull named was
    /// said as the host's.
    /// </summary>
    /// <param name="said">Who spelt the two, as the refusal says it.</param>
    /// <param name="way">The way out it names.</param>
    /// <param name="pulled">What the pull names.</param>
    /// <param name="again">What a pull following the way out names, which brings back the one file the copy holds.</param>
    [Theory]
    [InlineData("--pull names 'out/A.bin' and 'out/a.bin'", "name it one way", new[] { "out/A.bin", "out/a.bin" }, new[] { "out/a.bin" })]
    [InlineData("--pull names 'out/A.bin' where local lists 'out/a.bin'", "name it as local spells it, or one of them alone", new[] { "out/", "out/A.bin" }, new[] { "out/", "out/a.bin" })]
    public async Task APullNamingAFileItAlsoNamesOrListsInAnotherCase_IsRefusedNamingBoth_WhereTheyLandAsOne(string said, string way, string[] pulled, string[] again)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        Assert.SkipUnless(
            PathCase.ComparisonOf(PathCase.Nearest(harness.FileSystem, temp.Path)) == StringComparison.OrdinalIgnoreCase,
            "Only a file system that finds names in any case holds two spellings of a name as one.");

        temp.WriteFile(Path.Combine("copy", "out", "a.bin"), "theirs");
        Directory.CreateDirectory(temp.Combine("landing"));

        var transport = new RecordingTransport(SyncKit.Transport(harness));
        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Service(harness).PullAsync(transport, temp.Combine("copy"), temp.Combine("landing"), pulled, [], cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused,
                $"{said}, one name spelt two ways in case alone, and the file system of '{temp.Combine("landing")}' "
                + "finds names in any case, so the two would land as one, one over the other: nothing was brought back, and nothing there "
                + $"was changed; {way}, or pull into a tree whose file system heeds case."),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(transport.PulledHidden);
        Assert.Empty(Directory.GetFileSystemEntries(temp.Combine("landing")));

        // The way out, followed, is not refused.
        Directory.CreateDirectory(temp.Combine("again"));

        var followed = await SyncKit.Service(harness).PullAsync(new RecordingTransport(SyncKit.Transport(harness)), temp.Combine("copy"), temp.Combine("again"), again, [], cancellationToken);

        Assert.Equal(["out/a.bin"], followed.Files);
    }

    /// <summary>
    /// A pull from two hosts whose files would land on one place - the same path from each, on every system, or one name
    /// spelt two ways in case alone where they land on a file system that finds names in any case - is refused naming the
    /// place and both hosts (13) before any file of either crosses, and so is its dry run, one naming only files too, which
    /// asks no host: every file of the pull, every host's, is walked in one walk over where they land. Red where each host's
    /// files were walked alone: both hosts' crossed, the second over the first, and the pull said both brought back.
    /// </summary>
    /// <param name="pi">The file the first host's copy holds.</param>
    /// <param name="pj">The file the second host's copy holds.</param>
    /// <param name="pulled">What the pull names.</param>
    /// <param name="dryRun">Whether it is a dry run.</param>
    /// <param name="first">The place as the first host gives it.</param>
    /// <param name="second">The place as the second host gives it: the first, where they give it alike.</param>
    [Theory]
    [InlineData("out/x.bin", "out/x.bin", "out/", false, "out/x.bin", "out/x.bin")]
    [InlineData("out/x.bin", "out/x.bin", "out/", true, "out/x.bin", "out/x.bin")]
    [InlineData("out/x.bin", "out/x.bin", "out/x.bin", true, "out/x.bin", "out/x.bin")]
    [InlineData("out/A.bin", "out/a.bin", "out/", false, "out/A.bin", "out/a.bin")]
    [InlineData("out/X/a.bin", "out/x/a.bin", "out/", true, "out/X/a.bin", "out/x/a.bin")]
    public async Task APullFromTwoHostsWhoseFilesLandOnOnePlace_IsRefusedNamingThePlaceAndTheHosts_BeforeAnyFileCrosses(
        string pi, string pj, string pulled, bool dryRun, string first, string second)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var alike = string.Equals(first, second, StringComparison.Ordinal);

        Assert.SkipWhen(
            !alike && PathCase.ComparisonOf(PathCase.Nearest(harness.FileSystem, temp.Path)) == StringComparison.Ordinal,
            "Only a file system that finds names in any case holds two spellings of a name as one.");

        var copies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pi"] = SyncKit.CopyPath(temp),
            ["pj"] = SyncKit.CopyPath(temp),
        };
        var service = TwoHostsPulling(harness, temp, copies);

        try
        {
            foreach (var (name, held) in new[] { ("pi", pi), ("pj", pj) })
            {
                await SyncKit.Transport(harness).CreateRootAsync(copies[name], CopyMark.Complete, cancellationToken);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine([copies[name], .. held.Split('/')]))!);
                await File.WriteAllTextAsync(Path.Combine([copies[name], .. held.Split('/')]), name, cancellationToken);
            }

            var refusal = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun), [pulled], cancellationToken);

            var (hostOne, hostTwo) = (HostId.Ssh("pi"), HostId.Ssh("pj"));
            const string Lost = "one over the other: nothing was brought back, and nothing there was changed; ";
            const string ByHost = "pull with --pull-by-host, which lands each host's files under its kind and name";

            Assert.Equal(
                (HarnessExit.Refused,
                    alike
                        ? $"{hostOne} and {hostTwo} each give '{first}', so the two would land as one, {Lost}{ByHost}."
                        : $"{hostOne} gives '{first}' and {hostTwo} '{second}', one name spelt two ways in case alone, and the file system of "
                            + $"'{temp.Path}' finds names in any case, so the two would land as one, {Lost}{ByHost}, "
                            + "or into a tree whose file system heeds case."),
                (refusal.ExitCode, refusal.Message));
            Assert.False(Directory.Exists(temp.Combine("out")), "A host's file crossed before every file of the pull was walked.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// Two hosts' files that are one name in its two Unicode forms, each host giving one, are refused naming both hosts, both
    /// spellings and the characters they differ in, before any file crosses, where the file system they land on takes the two
    /// for one; where it keeps them apart, the pull brings back both. Red where every host's files were walked together by
    /// case alone: both crossed, one over the other.
    /// </summary>
    /// <param name="takes">Whether the file system they land on takes the two forms for one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APullFromTwoHostsGivingOneNameInTwoForms_IsRefusedNamingBoth_OnlyWhereTheyLandAsOne(bool takes)
    {
        using var temp = new TempDirectory();
        using var held = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var (pi, pj) = (HostId.Ssh("pi"), HostId.Ssh("pj"));
        var copies = new Dictionary<HostId, string> { [pi] = held.Combine("pi"), [pj] = held.Combine("pj") };
        var service = HostsPulling(harness, temp, copies, out _, fileSystem: new FormsOf(harness.FileSystem, takes));

        foreach (var (host, name) in new[] { (pi, FormsOf.Composed), (pj, FormsOf.Decomposed) })
        {
            await SyncKit.Transport(harness).CreateRootAsync(copies[host], CopyMark.Complete, cancellationToken);
            held.WriteFile(Path.Combine(host.Name, "out", name), host.Name);
        }

        var pulled = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);

        if (!takes)
        {
            Assert.Equal(HarnessExit.Success, pulled.ExitCode);
            Assert.True(File.Exists(temp.Combine(Path.Combine("out", FormsOf.Composed))) && File.Exists(temp.Combine(Path.Combine("out", FormsOf.Decomposed))));
            return;
        }

        Assert.Equal(
            (HarnessExit.Refused,
                $"{pi} gives 'out/{FormsOf.Composed}' and {pj} 'out/{FormsOf.Decomposed}', one name spelt two ways - U+00E9 in the first, U+0065 U+0301 in the "
                + $"second - and the file system of '{temp.Path}' takes the two for one, so the two would land as one, one over the other: nothing was brought back, "
                + "and nothing there was changed; pull with --pull-by-host, which lands each host's files under its kind and name, or into a tree whose file system "
                + "keeps the two apart."),
            (pulled.ExitCode, pulled.Message));
        Assert.False(Directory.Exists(temp.Combine("out")), "A host's file crossed before every file of the pull was walked.");
    }

    /// <summary>
    /// One host's file beside another's directory, in the two forms of one name, is refused where they land as one, naming both
    /// hosts, as two that can never both land, the directory's spelling ending in '/', before any file crosses - whichever host
    /// gives the file. Red where they were said to land one over the other.
    /// </summary>
    /// <param name="fileFirst">Whether the first host gives the file.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APullFromTwoHostsOfAFileAndADirectoryOfItsNameInAnotherForm_IsRefusedAsTwoThatCanNeverBothLand(bool fileFirst)
    {
        using var temp = new TempDirectory();
        using var held = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var (pi, pj) = (HostId.Ssh("pi"), HostId.Ssh("pj"));
        var copies = new Dictionary<HostId, string> { [pi] = held.Combine("pi"), [pj] = held.Combine("pj") };
        var service = HostsPulling(harness, temp, copies, out _, fileSystem: new FormsOf(harness.FileSystem, takes: true));
        var (file, directory) = fileFirst ? (pi, pj) : (pj, pi);

        await SyncKit.Transport(harness).CreateRootAsync(copies[file], CopyMark.Complete, cancellationToken);
        await SyncKit.Transport(harness).CreateRootAsync(copies[directory], CopyMark.Complete, cancellationToken);
        held.WriteFile(Path.Combine(file.Name, "out", FormsOf.Composed), file.Name);
        held.WriteFile(Path.Combine(directory.Name, "out", FormsOf.Decomposed, "x.bin"), directory.Name);

        var pulled = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);

        const string Composed = $"out/{FormsOf.Composed}";
        const string Decomposed = $"out/{FormsOf.Decomposed}/";
        var said = fileFirst
            ? $"{pi} gives '{Composed}' and {pj} '{Decomposed}', one name spelt two ways - U+00E9 in the first, U+0065 U+0301 in the second"
            : $"{pi} gives '{Decomposed}' and {pj} '{Composed}', one name spelt two ways - U+0065 U+0301 in the first, U+00E9 in the second";

        Assert.Equal(
            (HarnessExit.Refused,
                $"{said} - and the file system of '{temp.Path}' takes the two for one, so '{Composed}' would be a file of one and a directory of the other, which can "
                + "never both land: nothing was brought back, and nothing there was changed; pull with --pull-by-host, which lands each host's files under its kind "
                + "and name, or into a tree whose file system keeps the two apart."),
            (pulled.ExitCode, pulled.Message));
        Assert.False(Directory.Exists(temp.Combine("out")), "A host's file crossed before every file of the pull was walked.");
    }

    /// <summary>
    /// Two hosts' different files below two spellings of one directory, 'out/X/c.bin' and 'out/x/b.bin', are both brought
    /// back, nothing of one host's put over the other's, wherever they land. Red, where names are found in any case, when the
    /// pull was refused for the directory alone.
    /// </summary>
    [Fact]
    public async Task APullFromTwoHostsOfDifferentFilesBelowTwoSpellingsOfADirectory_BringsBackBoth()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pi"] = SyncKit.CopyPath(temp),
            ["pj"] = SyncKit.CopyPath(temp),
        };
        var service = TwoHostsPulling(harness, temp, copies);

        try
        {
            foreach (var (name, directory, file) in new[] { ("pi", "X", "c.bin"), ("pj", "x", "b.bin") })
            {
                await SyncKit.Transport(harness).CreateRootAsync(copies[name], CopyMark.Complete, cancellationToken);
                Directory.CreateDirectory(Path.Combine(copies[name], "out", directory));
                await File.WriteAllTextAsync(Path.Combine(copies[name], "out", directory, file), name, cancellationToken);
            }

            var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);

            Assert.True(outcome.ExitCode == HarnessExit.Success, outcome.Message);
            Assert.Equal("pi", await File.ReadAllTextAsync(temp.Combine("out", "X", "c.bin"), cancellationToken));
            Assert.Equal("pj", await File.ReadAllTextAsync(temp.Combine("out", "x", "b.bin"), cancellationToken));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// A pull from two hosts one of which gives a file at the place where the other's file is below a directory of that name -
    /// 'out/a' and 'out/a/b.bin', whichever host gives the file - is refused naming both files, the place and both hosts (13)
    /// before any file of either crosses, and so is its dry run: the two can never both land, the second always meeting the
    /// first in its way. Red where only a file met a file at one place: the file host's 'out/a' landed, and the other's
    /// 'out/a/b.bin' failed below it, after the first had crossed; and red each way round where the walk checked only the
    /// file that came first, or only the directory that did.
    /// </summary>
    /// <param name="pi">The file the first host's copy holds.</param>
    /// <param name="pj">The file the second host's copy holds.</param>
    /// <param name="dryRun">Whether it is a dry run.</param>
    [Theory]
    [InlineData("out/a", "out/a/b.bin", false)]
    [InlineData("out/a/b.bin", "out/a", false)]
    [InlineData("out/a", "out/a/b.bin", true)]
    public async Task APullFromTwoHostsOneGivingAFileWhereTheOthersIsBelowADirectory_IsRefusedNamingBoth_BeforeAnyFileCrosses(string pi, string pj, bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pi"] = SyncKit.CopyPath(temp),
            ["pj"] = SyncKit.CopyPath(temp),
        };
        var service = TwoHostsPulling(harness, temp, copies);

        try
        {
            foreach (var (name, held) in new[] { ("pi", pi), ("pj", pj) })
            {
                await SyncKit.Transport(harness).CreateRootAsync(copies[name], CopyMark.Complete, cancellationToken);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine([copies[name], .. held.Split('/')]))!);
                await File.WriteAllTextAsync(Path.Combine([copies[name], .. held.Split('/')]), name, cancellationToken);
            }

            var refusal = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun), ["out/"], cancellationToken);

            Assert.Equal(
                (HarnessExit.Refused,
                    $"{HostId.Ssh("pi")} gives '{pi}' and {HostId.Ssh("pj")} '{pj}', so 'out/a' would be a file of one and a directory of the "
                    + "other, which can never both land: nothing was brought back, and nothing there was changed; pull with --pull-by-host, "
                    + "which lands each host's files under its kind and name."),
                (refusal.ExitCode, refusal.Message));
            Assert.False(Directory.Exists(temp.Combine("out")), "A host's file crossed before every file of the pull was walked.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// A pull from two hosts, one of whose own files land on one place - a path --pull names as a file where the host lists
    /// files below it, a path named below a file the host lists, two named one below the other, a path named in another case
    /// than the host lists it, or the host's own two spellings - is refused (13) as that host's own, before any file of either
    /// crosses, each of the two said by whoever spelt it, --pull or the host, and the way out naming what to change - never
    /// as two hosts' clash with --pull-by-host, which lifts nothing of one host's own. Red where the arm was picked by the
    /// first two paths of any hosts to meet: a path --pull named for every host was said as one host's file, a host's own
    /// two spellings as a path --pull named, and --pull-by-host offered where it lands both again. A path --pull names both as
    /// a file and as a directory, one spelling but its '/', is no earlier check's: the walk refuses it, its way out never the
    /// directory --pull names already. A pull following the way out, each host's landing apart, is not refused.
    /// </summary>
    /// <param name="pi">The files the first host's copy holds, parted by ','.</param>
    /// <param name="pj">The files the second host's copy holds, parted by ','.</param>
    /// <param name="pjListsBothSpellings">Whether the second host lists 'out/A.bin' beside its 'out/a.bin', as a Linux host may.</param>
    /// <param name="pulled">What the pull names, parted by ','.</param>
    /// <param name="said">The refusal, '@pi' and '@pj' the hosts, '@way' what a file where a directory is would be, '@case' what two spellings in case alone are.</param>
    /// <param name="again">What a pull following the way out names, parted by ','; none where the way out is to change a host.</param>
    [Theory]
    [InlineData("out/a/b.bin", "out/a/c.bin", false, "out/a,out/", "--pull names 'out/a' where @pi lists 'out/a/b.bin', @wayname the directory as @pi spells it, with a '/' at its end.", "out/a/,out/")]
    [InlineData("out/a/b.bin", "out/a/c.bin", false, "out/a,out/a/", "--pull names 'out/a' where @pi lists 'out/a/b.bin', @wayname only what @pi holds.", "out/a/")]
    [InlineData("out/a", "out/b.bin", false, "out/,out/a/x.bin", "--pull names 'out/a/x.bin' where @pi lists 'out/a', @wayname only what @pi holds.", "out/")]
    [InlineData("out/a/b.bin", "out/a/b.bin", false, "out/a,out/a/b.bin", "--pull names 'out/a' and 'out/a/b.bin', @wayname one of them.", "out/a/b.bin")]
    [InlineData("out/b.bin", "out/a.bin", false, "out/,out/A.bin", "--pull names 'out/A.bin' where @pj lists 'out/a.bin', @casename it as @pj spells it, or one of them alone, @heeds", "out/")]
    [InlineData("out/b.bin", "out/a.bin", true, "out/,out/a.bin", "@pj gives 'out/A.bin' and 'out/a.bin', @casekeep one spelling of it on @pj, @heeds", null)]
    public async Task APullFromTwoHostsWhereOneHostsOwnFilesLandAsOne_IsRefusedAsThatHostsOwn_SayingWhoSpeltEach(
        string pi, string pj, bool pjListsBothSpellings, string pulled, string said, string? again)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);

        Assert.SkipWhen(
            said.Contains("@case", StringComparison.Ordinal)
                && PathCase.ComparisonOf(PathCase.Nearest(harness.FileSystem, temp.Path)) != StringComparison.OrdinalIgnoreCase,
            "Only a file system that finds names in any case holds two spellings of a name as one.");

        var copies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pi"] = SyncKit.CopyPath(temp),
            ["pj"] = SyncKit.CopyPath(temp),
        };

        // The listing a Linux host gives of its 'out/' holding both spellings, made here by hand for the host holding 'out/a.bin'.
        var service = HostsPulling(
            harness,
            temp,
            copies.ToDictionary(pair => HostId.Ssh(pair.Key), pair => pair.Value),
            listing => pjListsBothSpellings && listing.Files.Any(file => file.Path == "out/a.bin")
                ? listing with { Files = [new SyncListedFile("out/A.bin", 2), .. listing.Files] }
                : listing);

        try
        {
            foreach (var (name, held) in new[] { ("pi", pi), ("pj", pj) })
            {
                await SyncKit.Transport(harness).CreateRootAsync(copies[name], CopyMark.Complete, cancellationToken);

                foreach (var file in held.Split(','))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine([copies[name], .. file.Split('/')]))!);
                    await File.WriteAllTextAsync(Path.Combine([copies[name], .. file.Split('/')]), name, cancellationToken);
                }
            }

            var refusal = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), pulled.Split(','), cancellationToken);

            const string Lost = "nothing was brought back, and nothing there was changed; ";

            Assert.Equal(
                (HarnessExit.Refused,
                    said.Replace("@pi", HostId.Ssh("pi").ToString(), StringComparison.Ordinal)
                        .Replace("@pj", HostId.Ssh("pj").ToString(), StringComparison.Ordinal)
                        .Replace("@way", $"so 'out/a' would be a file of one and a directory of the other, which can never both land: {Lost}", StringComparison.Ordinal)
                        .Replace(
                            "@case",
                            $"one name spelt two ways in case alone, and the file system of '{temp.Path}' finds names in any case, so the two would "
                                + $"land as one, one over the other: {Lost}",
                            StringComparison.Ordinal)
                        .Replace("@heeds", "or pull into a tree whose file system heeds case.", StringComparison.Ordinal)),
                (refusal.ExitCode, refusal.Message));
            Assert.False(Directory.Exists(temp.Combine("out")), "A host's file crossed before every file of the pull was walked.");

            if (again is not null)
            {
                var followed = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { PullByHost = true }, again.Split(','), cancellationToken);

                Assert.Equal(HarnessExit.Success, followed.ExitCode);
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// With --pull-by-host a wsl and an ssh host of one name - 'pi' each, and on Windows 'Ubuntu' and 'ubuntu', one name in
    /// any case - land apart, each under its kind and name ('wsl/pi/', 'ssh/pi/'), each named in the report where it would
    /// land, a dry run naming a file, which asks no host. Red where the files landed under the name alone: both hosts' under
    /// one 'pi', and the walk refused them as landing on one place, naming the very option given as the way out.
    /// </summary>
    /// <param name="wsl">The wsl host's name.</param>
    /// <param name="ssh">The ssh host's name.</param>
    [Theory]
    [InlineData("pi", "pi")]
    [InlineData("Ubuntu", "ubuntu")]
    public async Task APullByHostFromAWslAndAnSshHostOfOneName_LandsEachUnderItsKindAndName(string wsl, string ssh)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var (first, second) = (HostId.Wsl(wsl), HostId.Ssh(ssh));
        var copies = new Dictionary<HostId, string> { [first] = SyncKit.CopyPath(temp), [second] = SyncKit.CopyPath(temp) };
        var service = HostsPulling(harness, temp, copies);

        var outcome = await service.SyncHostsAsync(
            temp.Path, null, new SyncOptions(DryRun: true) { PullByHost = true }, ["out/x.bin"], cancellationToken);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            [
                $"{first}: would bring back 1 named file(s) from '{copies[first]}'", $"  wsl/{wsl}/out/x.bin",
                $"{second}: would bring back 1 named file(s) from '{copies[second]}'", $"  ssh/{ssh}/out/x.bin",
            ],
            outcome.Details);
        Assert.DoesNotContain(Directory.GetFileSystemEntries(temp.Path), entry => Path.GetFileName(entry) is "wsl" or "ssh" or "out");
    }

    /// <summary>
    /// On Windows a file named twice, once with each separator - 'out\x.bin' and 'out/x.bin' - is one file, as this machine
    /// parts a path: asked for and brought back once, by its names parted so. Red where the two spellings were kept apart: the
    /// file was brought back twice and counted two.
    /// </summary>
    [Fact]
    public async Task OnWindows_AFileNamedWithEitherSeparator_IsBroughtBackOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows parts a path at a '\\'.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("copy", "out", "x.bin"), "theirs");
        Directory.CreateDirectory(temp.Combine("landing"));

        var pulled = await SyncKit.Service(harness).PullAsync(
            new RecordingTransport(SyncKit.Transport(harness)), temp.Combine("copy"), temp.Combine("landing"), ["out\\x.bin", "out/x.bin"], [], cancellationToken);

        Assert.Equal(["out/x.bin"], pulled.Files);
    }

    /// <summary>
    /// On Windows a path a pull is given is judged plain as this machine parts it, at either separator: 'out\..\x.bin' holds a
    /// '..' name, '.\out\x.bin' a '.' name, 'out\\x.bin' an empty name, and '\' alone names the whole copy - each a usage error
    /// (10) naming it, before any host is asked. Red where the '\' forms were judged at '/' alone: each passed as one plain
    /// name, to be parted by whatever read it next.
    /// </summary>
    /// <param name="path">The path the pull is given.</param>
    /// <param name="named">The name refused - empty for an empty name - or <see langword="null"/> where the path names the whole copy.</param>
    [Theory]
    [InlineData("out\\..\\x.bin", "..")]
    [InlineData(".\\out\\x.bin", ".")]
    [InlineData("out\\\\x.bin", "")]
    [InlineData("\\", null)]
    public async Task OnWindows_APullPathSpeltWithBackslashes_IsJudgedPlainAsThisMachinePartsIt(string path, string? named)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows parts a path at a '\\'.");

        await APullPathNotSpeltPlainlyBelowTheCopysRoot_IsAUsageErrorNamingIt_BeforeAnyHostIsAsked(path, named, dryRun: false);
    }

    /// <summary>
    /// On Linux and macOS a '\' is a character of a name, so a path a pull is given holding one - 'out\..\x.bin' - is one plain
    /// name, read so on the side that holds the copy too, and the file of that name is brought back. Red where a '\' was read
    /// there as a separator: the path was refused as holding a '..', or read as the copy's 'x.bin'.
    /// </summary>
    [Fact]
    public async Task OffWindows_APullPathHoldingABackslash_IsOneName_AndItsFileIsBroughtBack()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows parts a path at a '\\'.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("copy", "out\\..\\x.bin"), "theirs");
        temp.WriteFile(Path.Combine("copy", "x.bin"), "the root's");
        Directory.CreateDirectory(temp.Combine("landing"));

        var pulled = await SyncKit.Service(harness).PullAsync(
            new RecordingTransport(SyncKit.Transport(harness)), temp.Combine("copy"), temp.Combine("landing"), ["out\\..\\x.bin"], [], cancellationToken);

        Assert.Equal(["out\\..\\x.bin"], pulled.Files);
        Assert.Equal(["out\\..\\x.bin"], Directory.GetFileSystemEntries(temp.Combine("landing")).Select(Path.GetFileName));
        Assert.Equal("theirs", await File.ReadAllTextAsync(Path.Combine(temp.Path, "landing", "out\\..\\x.bin"), cancellationToken));
    }

    /// <summary>
    /// On Windows the side that holds a copy reads a pull's path as the machine that asked parted it, at '/' alone: a Linux or
    /// macOS machine's 'out\..\x.bin' - one name there - is refused (13) as a name this machine cannot hold as one, naming it,
    /// and so is a directory to list, 'out\deep', never parted again into names the asker never wrote. Red where the host
    /// parted it at its own separators: the copy's 'x.bin' was read for 'out\..\x.bin', and 'out/deep' listed for 'out\deep'.
    /// </summary>
    /// <param name="directory">Whether the path is a directory to list; a file to read otherwise.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnWindows_APullsPathHoldingABackslash_IsRefusedByTheHost_NeverPartedAgain(bool directory)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows holds no '\\' in a name.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = SyncKit.Transport(new HarnessFactory());
        var path = directory ? "out\\deep" : "out\\..\\x.bin";

        temp.WriteFile("x.bin", "the root's");
        temp.WriteFile(Path.Combine("out", "deep", "y.bin"), "deep");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => directory
            ? transport.ListFilesAsync(temp.Path, path, [], cancellationToken)
            : transport.PullFileAsync(temp.Path, path, 0, 1024, [], cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused,
                $"'{path}' names '{path}', which this machine would take for another name - Windows drops the spaces and dots a name "
                + "ends with, takes a device's name for the device, reads a '\\' in a name as a separator and a ':' as a drive or a "
                + "stream, and holds no '*', '?', '\"', '<', '>', '|' or control character in a name - so a sync will not touch it."),
            (refusal.ExitCode, refusal.Message));
    }

    /// <summary>
    /// A pull naming one file twice - 'out/x.bin' given twice - brings it back once and says so: the host's line and the
    /// command's closing line count the one file that crossed, and a dry run's line the one file it would bring, never the
    /// paths given. Red where the closing line counted the paths --pull named, "2 named file(s) brought back", and where a
    /// dry run's line did, "would bring back 2 named file(s)".
    /// </summary>
    /// <param name="dryRun">Whether it is a dry run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APullNamingOneFileTwice_CountsTheOneFile_InEveryLine(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var pi = HostId.Ssh("pi");
        var copies = new Dictionary<HostId, string> { [pi] = SyncKit.CopyPath(temp) };
        var service = HostsPulling(harness, temp, copies);

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(copies[pi], CopyMark.Complete, cancellationToken);
            Directory.CreateDirectory(Path.Combine(copies[pi], "out"));
            await File.WriteAllTextAsync(Path.Combine(copies[pi], "out", "x.bin"), "pi", cancellationToken);

            var outcome = await service.SyncHostsAsync(
                temp.Path, null, new SyncOptions(DryRun: dryRun), ["out/x.bin", "out/x.bin"], cancellationToken);

            Assert.Equal(
                (HarnessExit.Success, dryRun ? "1 host(s) inspected; nothing was changed" : "1 named file(s) brought back from 1 host(s)"),
                (outcome.ExitCode, outcome.Message));
            string[] lines = dryRun ? [$"{pi}: would bring back 1 named file(s) from '{copies[pi]}'"] : [$"{pi}: brought back 1 file(s)"];

            Assert.Equal(lines, outcome.Details);
            Assert.Equal(dryRun ? null : "pi", File.Exists(temp.Combine("out", "x.bin")) ? await File.ReadAllTextAsync(temp.Combine("out", "x.bin"), cancellationToken) : null);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies[pi]);
        }
    }

    /// <summary>
    /// One copy's file a pull reaches twice - named, and below a directory it names, 'out/' and 'out/x.bin' - is one file of
    /// one copy, brought back once, never refused as two files landing on one place. Red where the walk took one copy's
    /// file reached twice for two copies' files on one place.
    /// </summary>
    [Fact]
    public async Task APullReachingOneFileOfACopyTwice_BringsItBackOnce()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("copy", "out", "x.bin"), "theirs");
        Directory.CreateDirectory(temp.Combine("landing"));

        var pulled = await SyncKit.Service(harness).PullAsync(
            new RecordingTransport(SyncKit.Transport(harness)), temp.Combine("copy"), temp.Combine("landing"), ["out/", "out/x.bin"], [], cancellationToken);

        Assert.Equal(["out/x.bin"], pulled.Files);
        Assert.Equal("theirs", await File.ReadAllTextAsync(Path.Combine(temp.Path, "landing", "out", "x.bin"), cancellationToken));
    }

    /// <summary>
    /// With --pull-by-host a host's own two spellings of a name in case alone - a Linux host's 'out/A.bin' beside
    /// 'out/a.bin' - stay refused (13) where the files land on a file system that finds names in any case, before any file
    /// crosses, each said as the host spells it, never as where it would land. Red where the landing's 'ssh/pi/' was said as
    /// part of the host's path.
    /// </summary>
    [Fact]
    public async Task APullByHostOfOneHostsTwoSpellingsInCaseAlone_IsRefusedNamingThemAsTheHostSpellsThem()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);

        Assert.SkipUnless(
            PathCase.ComparisonOf(PathCase.Nearest(harness.FileSystem, temp.Path)) == StringComparison.OrdinalIgnoreCase,
            "Only a file system that finds names in any case holds two spellings of a name as one.");

        var pi = HostId.Ssh("pi");
        var copies = new Dictionary<HostId, string> { [pi] = SyncKit.CopyPath(temp) };

        // The listing a Linux host gives of its 'out/' holding both spellings, made here by hand.
        var service = HostsPulling(harness, temp, copies, listing => listing with { Files = [new SyncListedFile("out/A.bin", 2), .. listing.Files] });

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(copies[pi], CopyMark.Complete, cancellationToken);
            Directory.CreateDirectory(Path.Combine(copies[pi], "out"));
            await File.WriteAllTextAsync(Path.Combine(copies[pi], "out", "a.bin"), "pi", cancellationToken);

            var refusal = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { PullByHost = true }, ["out/"], cancellationToken);

            Assert.Equal(
                (HarnessExit.Refused,
                    $"{pi} gives 'out/A.bin' and 'out/a.bin', one name spelt two ways in case alone, and the file system of '{temp.Path}' "
                    + "finds names in any case, so the two would land as one, one over the other: nothing was brought back, and nothing "
                    + $"there was changed; keep one spelling of it on {pi}, or pull into a tree whose file system heeds case."),
                (refusal.ExitCode, refusal.Message));
            Assert.False(Directory.Exists(temp.Combine("ssh")), "A file crossed before the pull was refused.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies[pi]);
        }
    }

    /// <summary>
    /// A sync of the tree at <paramref name="temp"/> that pulls from the ssh hosts <paramref name="copies"/> names - one leg
    /// each, the first host's listed first - whose copies are its values, each reached through the copy's own transport.
    /// </summary>
    private static SyncService TwoHostsPulling(HarnessFactory harness, TempDirectory temp, Dictionary<string, string> copies)
        => HostsPulling(harness, temp, copies.ToDictionary(pair => HostId.Ssh(pair.Key), pair => pair.Value));

    /// <summary>
    /// A sync of the tree at <paramref name="temp"/> that pulls from the hosts <paramref name="copies"/> names, wsl or ssh -
    /// one leg each, the first host's listed first - whose copies are its values, each reached through the copy's own
    /// transport, each listing a directory as <paramref name="listedAs"/> makes it where given.
    /// </summary>
    private static SyncService HostsPulling(
        HarnessFactory harness,
        TempDirectory temp,
        Dictionary<HostId, string> copies,
        Func<SyncDirectoryListing, SyncDirectoryListing>? listedAs = null)
        => HostsPulling(harness, temp, copies, out _, listedAs);

    /// <summary>
    /// The sync the overload without it makes, handing back the <paramref name="inspector"/> that answers for its hosts, which
    /// records each host asked; <paramref name="beforePulling"/> is what a host does as a file of it is about to be read, where
    /// given, and <paramref name="fileSystem"/> what this machine lands the files through, the real file system where left out.
    /// </summary>
    private static SyncService HostsPulling(
        HarnessFactory harness,
        TempDirectory temp,
        Dictionary<HostId, string> copies,
        out RecordingInspector inspector,
        Func<SyncDirectoryListing, SyncDirectoryListing>? listedAs = null,
        Func<HostId, Action?>? beforePulling = null,
        IFileSystem? fileSystem = null)
    {
        var hosts = copies.Keys.ToList();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64") },
        };

        foreach (var (host, copy) in copies)
        {
            if (host.Kind == HostKind.Wsl)
            {
                config.Hosts.Wsl[host.Name] = new WslHostConfig { RepositoryPath = copy };
            }
            else
            {
                config.Hosts.Ssh[host.Name] = new SshHostConfig { RepositoryPath = copy };
            }
        }

        if (hosts.Count > 1)
        {
            config.Legs["risc"] = HostDoubles.Leg("linux", "riscv64");
        }

        inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport
            {
                Host = host,
                Os = "linux",
                Processor = host == hosts[0] ? "arm64" : "riscv64",
                Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
            });

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call => new RecordingTransport(SyncKit.Transport(harness), reports: call.Arg<HostReport>().Host)
        {
            ListedAs = listedAs,
            BeforePulling = beforePulling?.Invoke(call.Arg<HostReport>().Host),
        });

        return SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), inspector: inspector, transports: transports, fileSystem: fileSystem);
    }

    /// <summary>
    /// With --pull-by-host a pull from two hosts lands each host's files under the host's kind and name in the tree
    /// ('ssh/pi/') - two hosts' 'out/x.bin', or 'out/A.bin' and 'out/a.bin', land apart, each with what its host holds - and
    /// names each file in the report where it landed; its dry run names them so and lands nothing. Red where the option was
    /// not read: the pull was refused as landing two files on one place; where the files landed at their own paths: one over
    /// the other; and where they landed under the host's name alone.
    /// </summary>
    /// <param name="pi">The file the first host's copy holds.</param>
    /// <param name="pj">The file the second host's copy holds.</param>
    /// <param name="pulled">What the pull names.</param>
    /// <param name="dryRun">Whether it is a dry run.</param>
    [Theory]
    [InlineData("out/x.bin", "out/x.bin", "out/", false)]
    [InlineData("out/A.bin", "out/a.bin", "out/", false)]
    [InlineData("out/x.bin", "out/x.bin", "out/x.bin", false)]
    [InlineData("out/x.bin", "out/x.bin", "out/", true)]
    [InlineData("out/x.bin", "out/x.bin", "out/x.bin", true)]
    public async Task APullByHostFromTwoHosts_LandsEachHostsFilesUnderItsName_NamingEachWhereItLanded(string pi, string pj, string pulled, bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pi"] = SyncKit.CopyPath(temp),
            ["pj"] = SyncKit.CopyPath(temp),
        };
        var service = TwoHostsPulling(harness, temp, copies);
        var held = new[] { ("pi", pi), ("pj", pj) };

        try
        {
            foreach (var (name, file) in held)
            {
                await SyncKit.Transport(harness).CreateRootAsync(copies[name], CopyMark.Complete, cancellationToken);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine([copies[name], .. file.Split('/')]))!);
                await File.WriteAllTextAsync(Path.Combine([copies[name], .. file.Split('/')]), name, cancellationToken);
            }

            var outcome = await service.SyncHostsAsync(
                temp.Path, null, new SyncOptions(DryRun: dryRun) { PullByHost = true }, [pulled], cancellationToken);

            var told = dryRun && !SyncPull.NamesADirectory(pulled)
                ? held.Select(host => (Line: $"{HostId.Ssh(host.Item1)}: would bring back 1 named file(s) from '{copies[host.Item1]}'", Landed: $"  ssh/{host.Item1}/{pulled}"))
                : held.Select(host => (
                    Line: dryRun ? $"{HostId.Ssh(host.Item1)}: would bring back 1 file(s) from '{copies[host.Item1]}'" : $"{HostId.Ssh(host.Item1)}: brought back 1 file(s)",
                    Landed: $"  ssh/{host.Item1}/{host.Item2}"));

            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal([.. told.SelectMany(host => new[] { host.Line, host.Landed })], outcome.Details);
            Assert.False(Directory.Exists(temp.Combine("out")), "A host's file landed at its own path.");

            Assert.False(Directory.Exists(temp.Combine("pi")), "A host's file landed under its name alone.");

            foreach (var (name, file) in held)
            {
                var landed = Path.Combine([temp.Path, "ssh", name, .. file.Split('/')]);

                Assert.Equal(dryRun ? null : name, File.Exists(landed) ? await File.ReadAllTextAsync(landed, cancellationToken) : null);
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// A pull from two hosts stopped once the first host's files crossed and before the second's first has ends stopped
    /// (130), keeping what it said of the first - how many files it brought back, and each where it landed - which stay where
    /// they were written; nothing of the second's lands. Red where a stop left the first host's lines unsaid
    /// (SyncService.SyncHostsAsync).
    /// </summary>
    [Fact]
    public async Task APullByHostStoppedBeforeTheSecondHostsFirstFile_EndsStopped_KeepingWhatTheFirstBrought()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copies = new Dictionary<HostId, string>
        {
            [HostId.Ssh("pi")] = SyncKit.CopyPath(temp),
            [HostId.Ssh("pj")] = SyncKit.CopyPath(temp),
        };
        var service = HostsPulling(harness, temp, copies, out _, beforePulling: host => host == HostId.Ssh("pj") ? stop.Cancel : null);

        try
        {
            foreach (var (host, copy) in copies)
            {
                await SyncKit.Transport(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
                Directory.CreateDirectory(Path.Combine(copy, "out"));
                await File.WriteAllTextAsync(Path.Combine(copy, "out", "x.bin"), host.Name, cancellationToken);
            }

            var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { PullByHost = true }, ["out/"], stop.Token);

            Assert.Equal((HarnessExit.Cancelled, "Interrupted before completion."), (outcome.ExitCode, outcome.Message));
            Assert.Equal(["ssh pi: brought back 1 file(s)", "  ssh/pi/out/x.bin"], outcome.Details ?? []);
            Assert.Equal("pi", await File.ReadAllTextAsync(temp.Combine("ssh", "pi", "out", "x.bin"), cancellationToken));
            Assert.False(Directory.Exists(temp.Combine("ssh", "pj")), "A file of the host the pull stopped at landed.");
        }
        finally
        {
            foreach (var copy in copies.Values)
            {
                SyncKit.DeleteIfPresent(copy);
            }
        }
    }

    /// <summary>
    /// On Windows a host whose name Windows takes for another - 'pi.', which it trims to 'pi' as it makes a path whole - is
    /// refused naming it (13) with --pull-by-host, before any file crosses, as a name the landing cannot hold as one name:
    /// its files would land under another host's name. Red where the host's name was not admitted: its files landed in
    /// 'ssh/pi'.
    /// </summary>
    [Fact]
    public async Task OnWindows_APullByHostFromAHostWhoseNameWindowsTakesForAnother_IsRefusedNamingIt_BeforeAnyFileCrosses()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows trims the dots a name ends with.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copies = new Dictionary<string, string>(StringComparer.Ordinal) { ["pi."] = SyncKit.CopyPath(temp) };
        var service = TwoHostsPulling(harness, temp, copies);

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(copies["pi."], CopyMark.Complete, cancellationToken);
            temp.WriteFile(Path.Combine(copies["pi."], "out", "x.bin"), "pi.");

            var refusal = await service.SyncHostsAsync(temp.Path, null, new SyncOptions { PullByHost = true }, ["out/"], cancellationToken);

            Assert.Equal((HarnessExit.Refused, TakenForAnother("ssh/pi.", "pi.")), (refusal.ExitCode, refusal.Message));
            Assert.False(Directory.Exists(temp.Combine("ssh")), "A host's file crossed before its name was admitted.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi."]);
        }
    }

    /// <summary>
    /// --pull-by-host says where a pull's files land, so given with nothing pulled it is refused as a usage error, naming
    /// --pull, before anything is read: red where it was taken and nothing said.
    /// </summary>
    [Fact]
    public void PullByHostWithNothingPulled_IsAUsageError()
    {
        var refusal = Assert.Throws<HarnessException>(() => new SyncOptions { PullByHost = true }.RefuseWhenPullingAndCarrying([]));

        Assert.Equal(
            (HarnessExit.UsageError, "--pull-by-host says where a pull's files land, and nothing is pulled: name the paths with --pull, or leave it out."),
            (refusal.ExitCode, refusal.Message));
    }

    /// <summary>
    /// A path a pull is given is spelt plainly below the copy's root, name by name: one holding a '.', a '..' or an empty
    /// name - a file's or a directory's, where it stands - is a usage error (10) naming it, and one naming the whole copy -
    /// nothing, separators alone, '.' alone - too, before any host is asked, a dry run's alike. Red where such a path reached
    /// a host: 'out/../x.bin' was read there as 'x.bin', and landed where the path never said; where "" passed as a file to
    /// bring; where 'out//x.bin' passed every check, its empty name dropped by one reader and kept by another; and where the
    /// rule was asked once the hosts had been: no host may be asked for a pull a usage error ends.
    /// </summary>
    /// <param name="path">The path the pull is given.</param>
    /// <param name="named">The name refused - empty for an empty name - or <see langword="null"/> where the path names the whole copy.</param>
    /// <param name="dryRun">Whether it is a dry run.</param>
    [Theory]
    [InlineData("./out/x.bin", ".", false)]
    [InlineData("out/./x.bin", ".", false)]
    [InlineData("out/../x.bin", "..", false)]
    [InlineData("../x.bin", "..", true)]
    [InlineData("out/../", "..", false)]
    [InlineData("out/./deep/", ".", true)]
    [InlineData("", null, false)]
    [InlineData("/", null, false)]
    [InlineData("//", null, true)]
    [InlineData(".", null, false)]
    [InlineData("./", null, false)]
    [InlineData("out//x.bin", "", false)]
    [InlineData("out//x.bin", "", true)]
    [InlineData("/out/x.bin", "", false)]
    [InlineData("out//deep/", "", true)]
    public async Task APullPathNotSpeltPlainlyBelowTheCopysRoot_IsAUsageErrorNamingIt_BeforeAnyHostIsAsked(string path, string? named, bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var service = HostsPulling(harness, temp, new Dictionary<HostId, string> { [HostId.Ssh("pi")] = SyncKit.CopyPath(temp) }, out var inspector);

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun), [path], cancellationToken));

        Assert.Equal(
            (HarnessExit.UsageError,
                named is null
                    ? $"--pull '{path}' names the whole copy, which a pull never brings back: name a directory in it, or the files."
                    : $"--pull '{path}' holds {(named.Length == 0 ? "an empty name" : $"'{named}'")}, and a pull names a path below the "
                        + "copy's root plainly, name by name: spell it without '.', '..' or an empty name. Nothing was brought back."),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(inspector.Inspected);
    }

    /// <summary>What a pull whose files are answered holding more bytes together than a count of bytes holds is refused with.</summary>
    private static string PastACount()
        => "The far side answered in a shape this build cannot read: the files a pull names were answered holding more than "
            + $"{long.MaxValue.ToString(CultureInfo.InvariantCulture)} bytes together, which no copy holds.";

    /// <summary>
    /// A pull from several hosts lists every host's pull, and weighs what they hold together against the room where they
    /// all land, before any host's file crosses: two hosts whose files each fit the room and together do not are refused
    /// (<see cref="HarnessExit.Refused"/>) with nothing brought back from either - the first host's files never landed, so
    /// the refusal's "nothing was brought back" is true of the command. Red where each host's pull was weighed alone, as it
    /// came round: each fitted, and both landed. Two hosts whose files each hold a count of bytes and together more are
    /// refused as an answer this build cannot read (15), nothing brought back either: red where the hosts' sum was the
    /// runtime's checked one, which ended the pull as a defect (70).
    /// </summary>
    /// <param name="pastACount">Whether each host's file holds past half of what a count of bytes holds.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APullFromTwoHosts_IsWeighedTogether_BeforeAnyHostsFileCrosses(bool pastACount)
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

        var transports = Substitute.For<ISyncTransportFactory>();
        // Past half of what a count of bytes holds on each host, as each listing reads it, where asked.
        IFileSystem hosts = pastACount ? new SizedFiles(harness.FileSystem, file: null, (long.MaxValue / 2) + 1) : harness.FileSystem;
        transports.For(Arg.Any<HostReport>()).Returns(call => new RecordingTransport(SyncKit.Transport(harness, hosts), reports: call.Arg<HostReport>().Host));

        // Ten bytes on each host, fifteen free where they land: each host's alone fits, the two together do not.
        var cramped = new Cramped(harness.FileSystem, free: 15);
        var service = SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), inspector: inspector, transports: transports, fileSystem: cramped);

        try
        {
            foreach (var (name, copy) in copies)
            {
                await SyncKit.Transport(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
                Directory.CreateDirectory(Path.Combine(copy, "out"));
                await File.WriteAllTextAsync(Path.Combine(copy, "out", $"{name}.txt"), "0123456789", cancellationToken);
            }

            var refusal = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), ["out/"], cancellationToken);

            Assert.Equal(
                pastACount
                    ? (HarnessExit.HostUnavailable, PastACount())
                    : (HarnessExit.Refused, $"the files a pull names hold {DiskSpace.Size(20)}, and '{temp.Path}' has {cramped.SpaceAt(temp.Path).Describe()}: "
                        + "nothing was brought back, and nothing there was changed; make room there, or name less."),
                (refusal.ExitCode, refusal.Message));
            Assert.False(Directory.Exists(temp.Combine("out")), "A host's file crossed before every host's pull was weighed.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
    }

    /// <summary>
    /// A pull from two hosts on Windows, the second of which - a Linux host - lists a file named <c>out/a\b.bin</c>, is
    /// refused naming that name (<see cref="HarnessExit.Refused"/>) as the second host's listing is admitted where it lands,
    /// before any host's file crosses - the first host's files never landed - and so is a dry run of it, which says what the
    /// real pull would refuse rather than what it would bring back. Red where the admission was left to the real run (the
    /// dry run said what it would bring back and passed), or to each host's bring-back (the first host's files crossed before
    /// the refusal).
    /// </summary>
    /// <param name="dryRun">Whether the pull is a dry run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnWindows_APullFromTwoHostsTheSecondListingANameHoldingABackslash_IsRefusedBeforeAnyHostsFileCrosses(bool dryRun)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a '\\' in a name as a separator.");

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

        // The host listed second answers as a Linux host whose 'out/' holds 'a\b.bin' too, made here by hand; the first as
        // its copy holds.
        var listedFrom = new List<HostId>();
        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call =>
        {
            var host = call.Arg<HostReport>().Host;

            return new RecordingTransport(SyncKit.Transport(harness), reports: host)
            {
                ListedAs = listing =>
                {
                    if (!listedFrom.Contains(host))
                    {
                        listedFrom.Add(host);
                    }

                    return listedFrom.IndexOf(host) == 1
                        ? listing with { Files = [new SyncListedFile(@"out/a\b.bin", 6), .. listing.Files] }
                        : listing;
                },
            };
        });

        var service = SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), inspector: inspector, transports: transports);

        try
        {
            foreach (var (name, copy) in copies)
            {
                await SyncKit.Transport(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
                Directory.CreateDirectory(Path.Combine(copy, "out"));
                await File.WriteAllTextAsync(Path.Combine(copy, "out", $"{name}.txt"), "0123456789", cancellationToken);
            }

            var refusal = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun), ["out/"], cancellationToken);

            Assert.Equal((HarnessExit.Refused, TakenForAnother(@"out/a\b.bin", @"a\b.bin")), (refusal.ExitCode, refusal.Message));
            Assert.Equal(2, listedFrom.Count);
            Assert.False(Directory.Exists(temp.Combine("out")), "A host's file crossed before every host's listing was admitted.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies["pi"]);
            SyncKit.DeleteIfPresent(copies["pj"]);
        }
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
        await using var agent = SyncKit.AgentHere(new HarnessFactory());
        var asked = await agent.ListFilesAsync(temp.Path, "out", null, cancellationToken);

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

        Assert.Equal(HarnessExit.FileFailed, failure.ExitCode);
        Assert.Equal($"'out/' could not be listed in '{temp.Path}': Access to the path is denied.", failure.Message);
    }

    /// <summary>
    /// A pull spells each place it hides once for all its reads: n files read through the one list a pull hands each of them
    /// cost one spelling of each place, however many files there are; a list handed afresh is spelt afresh.
    /// </summary>
    [Fact]
    public async Task APullOfManyFiles_SpellsEachHiddenPlaceOnce_ForAllItsReads()
    {
        const int Files = 5;
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        Directory.CreateDirectory(temp.Combine("out"));

        for (var index = 0; index < Files; index++)
        {
            await File.WriteAllTextAsync(temp.Combine("out", $"{index}.txt"), "x", cancellationToken);
        }

        var counted = new OpenedCounted(harness.FileSystem, hidden.Path);
        var transport = SyncKit.Transport(harness, counted);
        IReadOnlyList<IsolatedPath> places = [new IsolatedPath(hidden.Path, Directory: true)];

        for (var index = 0; index < Files; index++)
        {
            await transport.PullFileAsync(temp.Path, $"out/{index}.txt", 0, 1, places, cancellationToken);
        }

        var once = counted.TimesOpened;
        await transport.PullFileAsync(temp.Path, "out/0.txt", 0, 1, [.. places], cancellationToken);

        Assert.Equal((1, 2), (once, counted.TimesOpened));
    }

    /// <summary>
    /// This machine's files, counting how often the system is asked what <paramref name="place"/> opens: once each time it is
    /// spelt (<see cref="DssHarness.Core.Agents.Isolation.PlaceSpellings"/>) where it is there.
    /// </summary>
    internal sealed class OpenedCounted(IFileSystem inner, string place) : PassThroughFileSystem(inner)
    {
        /// <summary>How often the system was asked what the place opens.</summary>
        public int TimesOpened { get; private set; }

        public override string FinalPathAt(string directory)
        {
            if (string.Equals(directory, place, StringComparison.Ordinal))
            {
                TimesOpened++;
            }

            return base.FinalPathAt(directory);
        }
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
    /// A pull names a directory by a separator of this machine's at its end: '/' on every system, and '\' where it parts
    /// names - on Windows, whose shells complete a directory's name with one, and where one read as a file would be refused
    /// for being a directory. On Linux and macOS a '\' is a character of a name, so 'out\' names a file there
    /// (ArtifactCarryTests.ADirectoryThePullNamesHoldingABackslash_IsOneNameWhereTheSystemReadsItSo).
    /// </summary>
    /// <param name="path">The path the pull names.</param>
    /// <param name="directory">Whether it names a directory; null where that is whether '\' parts names on this system.</param>
    [Theory]
    [InlineData("out/", true)]
    [InlineData("out\\", null)]
    [InlineData("out/deep/", true)]
    [InlineData("out", false)]
    [InlineData("out/report.txt", false)]
    public void APullNamesADirectory_ByThisMachinesSeparatorAtItsEnd(string path, bool? directory)
        => Assert.Equal(directory ?? PathContainment.IsSeparator('\\'), SyncPull.NamesADirectory(path));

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
    /// A path --pull names that the copy does not hold stops the pull by name: nothing at it, nothing along it, or a
    /// directory - what stands in the pull's way, no command's failure, refused (13) as running again meets it again. Read by
    /// the runtime alone, the first two ended the host's command as an unexpected DirectoryNotFoundException or
    /// FileNotFoundException - a defect in the tool, exit 70 - with the path only inside the runtime's own words. A sync's own
    /// plan answers the same read by what it found there, as a tree that moved, never by this code. Red where the pull
    /// stopped as a leg's failure (20).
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
            var refusal = Assert.IsType<KnownCauses.PartWayOf>(pull.Stopped);

            Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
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

    /// <summary>
    /// The source of a path is a manifest the far side produced, and <c>..</c> is what turns a deletion inside a copy into
    /// a deletion of whatever sits beside it: a path leaving the tree is refused as leaving it, in its whole words, before
    /// anything is touched - one that names a name Windows would take for another once it has left too (<c>../b./c</c>),
    /// for what is outside the tree is none of the copy's names. Red, on Windows, where the names were asked on past a
    /// <c>..</c> that left the root: <c>b.</c> was then refused as a name of the copy's. And a path whose <c>..</c> climbs
    /// above the root is refused there, the names after it never asked, even where they come back in by the root's own
    /// name (<c>../repo/f.c</c>): red where only the path made whole was asked, which lands below the root.
    /// </summary>
    /// <param name="path">The path, as a plan carries it.</param>
    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("out/../../escape.txt")]
    [InlineData("../b./c")]
    [InlineData("../repo/f.c")]
    [InlineData("out/../../repo/f.c")]
    public void APathLeavingTheTree_IsRefusedBeforeAnythingIsTouched(string path)
    {
        var harness = new HarnessFactory();

        var refusal = Assert.Throws<HarnessException>(
            () => ((LocalSyncTransport)SyncKit.Transport(harness)).Resolve("/host/repo", path));

        Assert.Equal(
            (HarnessExit.Refused, $"'{path}' resolves outside '/host/repo', so a sync will not touch it."),
            (refusal.ExitCode, refusal.Message));
    }

    /// <summary>
    /// On Windows a name it drops a trailing space or dot from where it stands last - a file's 'a ', a directory's 'dir.', a
    /// name of spaces alone - is not one a copy can hold as given wherever it stands in the path: Windows keeps 'a ' in the
    /// middle of 'a /f.c' as it makes the path whole, and the walk would make the directory 'a ' as given, each name opened
    /// from the directory before it; but no path reaches that directory where it stands last - Windows trims a name only as
    /// it makes a path whole, so git and every tool reading the copy by path reach 'a' for it. So a path naming one is
    /// refused naming it, before anything is read, written or deleted by it, and the copy never holds a name it could not
    /// read back as the tree. Red where a name was asked only as the whole path keeps it (the middle cases). (Linux and macOS
    /// hold every such name: <see cref="AFileNamedByWhiteSpaceAlone_IsIndexedAtAHostAsAnyOther"/>.)
    /// </summary>
    /// <param name="path">The path, as a plan carries it.</param>
    /// <param name="name">The name refused.</param>
    [Theory]
    [InlineData("dir./f.c", "dir.")]
    [InlineData("src/a ", "a ")]
    [InlineData(" ", " ")]
    [InlineData("a/../b./c", "b.")]
    [InlineData(" /x.c", " ")]
    [InlineData("a /f.c", "a ")]
    [InlineData("x/.../f.c", "...")]
    public void OnWindows_APathNamingANameWindowsTakesForAnotherWhereItStandsLast_IsRefusedNamingIt(string path, string name)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows drops the spaces and dots a name ends with.");

        using var temp = new TempDirectory();

        var refusal = Assert.Throws<HarnessException>(() => ((LocalSyncTransport)SyncKit.Transport(new HarnessFactory())).Resolve(temp.Path, path));

        Assert.Equal((HarnessExit.Refused, TakenForAnother(path, name)), (refusal.ExitCode, refusal.Message));
    }

    /// <summary>
    /// A device's name in the middle of a path is asked as it stands last too: refused naming it exactly where this system
    /// takes it for the device there - a Windows before 11, which reads 'CON' in a directory as the device - and resolved
    /// below the root as given where it does not, as on Windows 11 and on Linux and macOS. Red, on a Windows that takes it
    /// for the device, where a name was asked only as the whole path keeps it.
    /// </summary>
    [Fact]
    public void ADeviceNameInTheMiddleOfAPath_IsRefusedWhereThisSystemTakesItForTheDevice_AsItWouldStandingLast()
    {
        using var temp = new TempDirectory();
        var transport = (LocalSyncTransport)SyncKit.Transport(new HarnessFactory());
        var standingLast = Path.Combine(Path.GetPathRoot(Path.GetFullPath(temp.Path))!, "CON");

        if (OperatingSystem.IsWindows() && !string.Equals(Path.GetFullPath(standingLast), standingLast, StringComparison.Ordinal))
        {
            var refusal = Assert.Throws<HarnessException>(() => transport.Resolve(temp.Path, "x/CON/f.c"));

            Assert.Equal((HarnessExit.Refused, TakenForAnother("x/CON/f.c", "CON")), (refusal.ExitCode, refusal.Message));
            return;
        }

        Assert.Equal(temp.Combine("x", "CON", "f.c"), transport.Resolve(temp.Path, "x/CON/f.c"));
    }

    /// <summary>The refusal of <paramref name="path"/>, which names <paramref name="name"/> a copy's machine takes for another.</summary>
    internal static string TakenForAnother(string path, string name)
        => $"'{path}' names '{name}', which this machine would take for another name - Windows drops the spaces and dots a name "
            + "ends with, takes a device's name for the device, reads a '\\' in a name as a separator and a ':' as a drive or a stream, "
            + "and holds no '*', '?', '\"', '<', '>', '|' or control character in a name - so a sync will not touch it.";

    /// <summary>
    /// A path whose every name is kept resolves below the root as given, however its <c>.</c> and <c>..</c> are spelt - a
    /// name a <c>..</c> takes back never asked, as the path made whole never reaches it. Red where a kept name was refused,
    /// and on Windows where the name a <c>..</c> takes back ('a ', 'dir.') was asked.
    /// </summary>
    [Fact]
    public void APathKeepingEveryName_ResolvesBelowTheRoot()
    {
        using var temp = new TempDirectory();
        var transport = (LocalSyncTransport)SyncKit.Transport(new HarnessFactory());

        Assert.Equal(
            (temp.Combine("a", "b.c"), temp.Combine("b.c"), temp.Combine("b.c")),
            (transport.Resolve(temp.Path, "a/./x/../b.c"), transport.Resolve(temp.Path, "a /../b.c"), transport.Resolve(temp.Path, "dir./../b.c")));
    }

    /// <summary>
    /// On Windows a path given as written - a user's own <c>--pull out\a.txt</c> - is read as this machine parts a path, at
    /// either separator, so it resolves to the file it names, 'a.txt' in 'out'; only a way of names a plan carries is parted
    /// at '/' alone (<see cref="OnWindows_APlanNamingANameHoldingABackslash_IsRefusedAtTheGate_NothingWritten"/>). Red where
    /// a path given as written was read as a carried way: its 'out\a.txt' was refused as a name this machine takes for
    /// another.
    /// </summary>
    [Fact]
    public void OnWindows_APathGivenAsWrittenWithABackslash_ResolvesToTheFileItNames()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a '\\' in a path as a separator.");

        using var temp = new TempDirectory();
        var transport = (LocalSyncTransport)SyncKit.Transport(new HarnessFactory());

        Assert.Equal(temp.Combine("out", "a.txt"), transport.Resolve(temp.Path, @"out\a.txt"));
    }

    /// <summary>
    /// On Linux and macOS a name ending in a space or a dot is one a copy holds as given: a path naming one resolves to it.
    /// Red where such a name was refused on every system.
    /// </summary>
    [Fact]
    public void OnLinuxAndMacOs_ANameEndingInASpaceOrADot_IsKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows drops the spaces and dots a name ends with.");

        using var temp = new TempDirectory();

        Assert.Equal(temp.Combine("dir.", "a "), ((LocalSyncTransport)SyncKit.Transport(new HarnessFactory())).Resolve(temp.Path, "dir./a "));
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
    /// The copy holds a directory where this tree holds a file, and nothing in it that the copy's manifest names but what
    /// sync.neverTransfer keeps there, so the sync does not manage it and does not remove it. The write that meets it is
    /// told as what it is, on every system, and refuses the copy (13) with its remedy, what is there left as it was: running
    /// again meets it again, so it is no failure of the machine to wait out. Red where the sync removed what it does not
    /// manage, or took it for the machine's. One holding nothing at all is the sync's to remove
    /// (<see cref="ADirectoryOfACopyHoldingNothing_IsRemovedByTheSync_WhereverItWasLeft"/>).
    /// </summary>
    [Fact]
    public async Task ADirectoryTheSyncDoesNotManage_WhereTheTreeHasAFile_IsNamedWithItsRemedy()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var directory = Path.Combine(copy, "src", "a.c");

        harness.WriteConfig(temp.Path, new HarnessConfig { Sync = new SyncConfig { NeverTransfer = ["src/a.c/kept.bin"] } });

        try
        {
            // A copy that resembles the source, so the deletion bound is not what stops this: it
            // measures deletions against what the directory holds, and a directory holding nothing
            // the source has is nothing but deletion.
            await MirrorAsync(temp.Path, copy, cancellationToken);

            // src/a.c is a file in the source tree and a directory here, holding nothing the copy's manifest names.
            File.Delete(directory);
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "kept.bin"), "x\n", cancellationToken);

            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), cancellationToken));

            // No failure of the machine: the sync removes before its writes only what the copy's manifest names, so the same
            // run meets this again - the copy is refused (13), never run again as unmeasured.
            var said = $"'src/a.c' could not be written to '{copy}': '{directory}' is a directory. Remove what is there, then run again.";

            Assert.Equal((HarnessExit.Refused, false, said), (failure.ExitCode, failure.Unmeasured, failure.Message));
            Assert.Same(failure, KnownCauses.RefusalOfTheRun(failure));
            Assert.Equal([Path.Combine(directory, "kept.bin")], Directory.EnumerateFileSystemEntries(directory));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory a removal takes above the one the plan asked for is said by the plan's own word for it where the plan names
    /// it: beside a directory that held nothing, one this sync's deletion emptied - after the writes, or before a write where
    /// the tree now has a file - is said to be emptied by the deletion, and one the plan names not, above one that held
    /// nothing, held nothing too. Red where every directory the walk took up took the word of the one it started from, and
    /// a directory that held a file until this sync deleted it was said to have held nothing.
    /// </summary>
    /// <param name="how">Whether the deletion emptied the directory after the writes, or cleared it before one.</param>
    [Theory]
    [InlineData("emptied")]
    [InlineData("cleared")]
    public async Task ADirectoryARemovalTakesAboveTheOneAsked_IsSaidByThePlansOwnWordForIt(string how)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var place = how == "emptied" ? "pkg" : "spot";

        // Enough besides that the deletion is well inside the bound.
        foreach (var name in new[] { "README.md", "one.md", "two.md", "three.md", "four.md" })
        {
            await File.WriteAllTextAsync(Path.Combine(temp.Path, name), name + "\n", cancellationToken);
        }

        Directory.CreateDirectory(Path.Combine(temp.Path, place));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, place, "x.c"), "x\n", cancellationToken);
        await harness.CommitAllAsync(temp.Path, "before", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            // A directory holding nothing below the one the deletion empties, as a leg's work leaves one.
            Directory.CreateDirectory(how == "emptied" ? Path.Combine(copy, place, "cache") : Path.Combine(copy, place, "sub", "empty"));
            Directory.Delete(Path.Combine(temp.Path, place), recursive: true);

            if (how == "cleared")
            {
                await File.WriteAllTextAsync(Path.Combine(temp.Path, place), "now a file\n", cancellationToken);
            }

            await harness.CommitAllAsync(temp.Path, "after", cancellationToken);

            var said = harness.StandardOutput.ToString().Length;

            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            var lines = harness.StandardOutput.ToString()[said..];
            string[] held = how == "emptied" ? ["pkg/cache/"] : ["spot/sub/empty/", "spot/sub/"];

            Assert.All(held, directory => Assert.Contains($": removed {directory}, which held nothing", lines, StringComparison.Ordinal));
            Assert.Contains($": removed {place}/, which the deletion emptied", lines, StringComparison.Ordinal);
            Assert.DoesNotContain($": removed {place}/, which held nothing", lines, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory where the tree now has a file, holding a file the copy's manifest names and one sync.neverTransfer keeps:
    /// the sync removes what the manifest names before the write, and the directory stays, never removed with what it
    /// still holds; the write that meets it refuses the copy (13) with its remedy, the kept file there as it was, and no
    /// warning of a directory the deletions emptied is given - the failure says it. Red where the clearing removed the
    /// directory whole, or warned of what it kept.
    /// </summary>
    [Fact]
    public async Task ADirectoryWhereTheTreeHasAFile_HoldingAFileTheSyncKeeps_Stays_AndTheWriteFailsWithItsRemedy()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var sub = Path.Combine(temp.Path, "src", "sub");
        var there = Path.Combine(copy, "src", "sub");

        harness.WriteConfig(temp.Path, new HarnessConfig { Sync = new SyncConfig { NeverTransfer = ["src/sub/kept.bin"] } });

        // Enough besides that the one deletion is well inside the bound.
        foreach (var name in new[] { "README.md", "one.md", "two.md" })
        {
            await File.WriteAllTextAsync(Path.Combine(temp.Path, name), name + "\n", cancellationToken);
        }

        Directory.CreateDirectory(sub);
        await File.WriteAllTextAsync(Path.Combine(sub, "x.c"), "x\n", cancellationToken);
        await harness.CommitAllAsync(temp.Path, "before", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);
            await File.WriteAllTextAsync(Path.Combine(there, "kept.bin"), "kept\n", cancellationToken);

            Directory.Delete(sub, recursive: true);
            await File.WriteAllTextAsync(sub, "now a file\n", cancellationToken);
            await harness.CommitAllAsync(temp.Path, "after", cancellationToken);

            var (said0, warned) = (harness.StandardOutput.ToString().Length, harness.StandardError.ToString().Length);
            var failure = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));
            var said = $"'src/sub' could not be written to '{copy}': '{there}' is a directory. Remove what is there, then run again.";

            Assert.Equal((HarnessExit.Refused, false, said), (failure.ExitCode, failure.Unmeasured, failure.Message));
            Assert.Same(failure, KnownCauses.RefusalOfTheRun(failure));
            Assert.Equal([Path.Combine(there, "kept.bin")], Directory.EnumerateFileSystemEntries(there));
            Assert.Equal("kept\n", await File.ReadAllTextAsync(Path.Combine(there, "kept.bin"), cancellationToken));
            Assert.DoesNotContain(
                "held only files this sync does not manage",
                harness.StandardOutput.ToString()[said0..] + harness.StandardError.ToString()[warned..],
                StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory of a copy that holds nothing at all is the sync's to remove, wherever it was left: by a kind change whose
    /// removals were refused for another program's hold, or stopped, between the deletions and the write; by a removal of a
    /// directory the deletions emptied that was refused; or put where the tree has a file. The copy's reading reports each
    /// (<see cref="SyncManifest.Hollow"/>), so the next sync removes it from the bottom up - before the write where the
    /// tree has a file there, after the deletions where it keeps nothing there - and is verified, the directory gone, through
    /// a host's agent as here. Red
    /// where the copy's reading listed files alone: what was left met the tree's file and failed the copy's legs on every
    /// run - "run again" a remedy that never worked - or stayed with nothing naming it.
    /// </summary>
    [Theory]
    [InlineData("held")]
    [InlineData("stopped")]
    [InlineData("emptied")]
    [InlineData("made")]
    public async Task ADirectoryOfACopyHoldingNothing_IsRemovedByTheSync_WhereverItWasLeft(string how)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var sub = Path.Combine(temp.Path, "src", "sub");
        var left = how == "emptied" ? Path.Combine(copy, "retired") : Path.Combine(copy, "src", "sub");

        // Enough besides that the deletions are well inside the bound.
        foreach (var name in new[] { "README.md", "one.md", "two.md", "three.md", "four.md" })
        {
            await File.WriteAllTextAsync(Path.Combine(temp.Path, name), name + "\n", cancellationToken);
        }

        switch (how)
        {
            case "held" or "stopped":
                Directory.CreateDirectory(Path.Combine(sub, "a"));
                Directory.CreateDirectory(Path.Combine(sub, "b"));
                await File.WriteAllTextAsync(Path.Combine(sub, "a", "x.c"), "x\n", cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(sub, "b", "y.c"), "y\n", cancellationToken);
                break;
            case "emptied":
                Directory.CreateDirectory(Path.Combine(temp.Path, "retired"));
                await File.WriteAllTextAsync(Path.Combine(temp.Path, "retired", "one.c"), "1\n", cancellationToken);
                break;
            default:
                await File.WriteAllTextAsync(sub, "a file\n", cancellationToken);
                break;
        }

        await harness.CommitAllAsync(temp.Path, "before", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            if (how == "emptied")
            {
                Directory.Delete(Path.Combine(temp.Path, "retired"), recursive: true);
            }
            else if (how != "made")
            {
                Directory.Delete(sub, recursive: true);
                await File.WriteAllTextAsync(sub, "now a file\n", cancellationToken);
            }

            await harness.CommitAllAsync(temp.Path, "after", cancellationToken);

            switch (how)
            {
                case "held" or "emptied":
                    // Refused at the directory's removal, after the files in it went: the machine's failure, to run again.
                    var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(
                        temp.Path,
                        SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new RefusingRemoval(how == "held" ? "a" : "retired"))),
                        copy,
                        new SyncOptions(),
                        cancellationToken));

                    Assert.Equal((LegExit.InputsMoved, true), (refused.ExitCode, refused.Unmeasured));
                    break;
                case "stopped":
                    await Assert.ThrowsAsync<StoppedException>(() => service.SyncAsync(
                        temp.Path, SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new StoppedAtRemoval("a"))), copy, new SyncOptions(), cancellationToken));
                    break;
                default:
                    // Put where the tree has a file: the file the copy held there gone, a directory holding nothing in its place.
                    File.Delete(left);
                    Directory.CreateDirectory(Path.Combine(left, "empty"));
                    break;
            }

            // What the cut-off removal left holds nothing, at any depth.
            Assert.Empty(Directory.EnumerateFiles(left, "*", SearchOption.AllDirectories));

            // Through a host's agent too, whose answer carries what the reading names.
            await using ISyncTransport next = how == "made" ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
            var (said, warned) = (harness.StandardOutput.ToString().Length, harness.StandardError.ToString().Length);

            Assert.True((await service.SyncAsync(temp.Path, next, copy, new SyncOptions(), cancellationToken)).Verified);

            // Each said to have held nothing, as the plan read it: none emptied by a deletion of this sync, which deleted
            // nothing there.
            var lines = harness.StandardOutput.ToString()[said..] + harness.StandardError.ToString()[warned..];
            string[] removed = how switch
            {
                "emptied" => ["retired/"],
                "made" => ["src/sub/empty/", "src/sub/"],
                _ => ["src/sub/a/", "src/sub/b/", "src/sub/"],
            };

            Assert.All(removed, directory => Assert.Contains($": removed {directory}, which held nothing", lines, StringComparison.Ordinal));
            Assert.DoesNotContain("which the deletion emptied", lines, StringComparison.Ordinal);

            if (how == "emptied")
            {
                Assert.False(Directory.Exists(left));
            }
            else
            {
                Assert.Equal(how == "made" ? "a file\n" : "now a file\n", await File.ReadAllTextAsync(left, cancellationToken));
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, stopped where it stands as a killed process would be at the removal
    /// of the entry named <paramref name="at"/>: nothing of the removal catches it.
    /// </summary>
    private sealed class StoppedAtRemoval(string at) : PassThroughNative
    {
        public override void Remove(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, bool directory, string path)
        {
            if (string.Equals(name, at, StringComparison.Ordinal))
            {
                throw new StoppedException();
            }

            base.Remove(parent, name, directory, path);
        }
    }

    /// <summary>
    /// A file of a copy on the way to where a write lands, where a directory is to be, that no plan named - one a leg's work
    /// put there since the copy was read - is told apart from nothing there, as what it is, and refuses the copy (13) with
    /// its remedy, left as it was: running again meets it again, so it is no failure of the machine to wait out.
    /// </summary>
    [Fact]
    public async Task AFileOnTheWayOfAWriteIntoACopy_IsNamedWithItsRemedy()
    {
        using var copy = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var file = copy.WriteFile("src", "not a directory\n");

        var failure = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(new HarnessFactory()).WriteFileAsync(copy.Path, "src/a.c", "a"u8.ToArray(), cancellationToken));
        var said = $"'src/a.c' could not be written to '{copy.Path}': Could not find a part of the path '{copy.Combine("src", "a.c")}': "
            + $"'{file}' is no directory. Remove what is there, then run again.";

        Assert.Equal((HarnessExit.Refused, false, said), (failure.ExitCode, failure.Unmeasured, failure.Message));
        Assert.Same(failure, KnownCauses.RefusalOfTheRun(failure));
        Assert.Equal("not a directory\n", await File.ReadAllTextAsync(file, cancellationToken));
    }

    /// <summary>
    /// A path whose kind the tree changed syncs: a file the copy holds where the tree now has a directory, and a directory -
    /// a directory in it among them - where it now has a file, go before the tree's are written: the copy's own manifest
    /// names them, so the sync would delete them all the same once its writes were done. The copy is then the tree, verified,
    /// through a host's agent as here. Red where the writes came first: the tree's file or directory met the copy's, and
    /// every run failed the copy's legs on it again.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task APathWhoseKindTheTreeChanged_Syncs_WhatTheCopysManifestNamesThereRemovedBeforeTheWrite(bool directoryBecameAFile, bool throughAnAgent)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var sub = Path.Combine(temp.Path, "src", "sub");
        var there = Path.Combine(copy, "src", "sub");
        await using ISyncTransport reached = throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
        ISyncTransport Transport() => reached;

        // Enough besides that the one deletion is well inside the bound.
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "README.md"), "r\n", cancellationToken);

        if (directoryBecameAFile)
        {
            Directory.CreateDirectory(Path.Combine(sub, "deep"));
            await File.WriteAllTextAsync(Path.Combine(sub, "deep", "more.c"), "m\n", cancellationToken);
        }
        else
        {
            await File.WriteAllTextAsync(sub, "a file\n", cancellationToken);
        }

        await harness.CommitAllAsync(temp.Path, "before", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, Transport(), copy, new SyncOptions(), cancellationToken)).Verified);

            if (directoryBecameAFile)
            {
                Directory.Delete(sub, recursive: true);
                await File.WriteAllTextAsync(sub, "now a file\n", cancellationToken);
            }
            else
            {
                File.Delete(sub);
                Directory.CreateDirectory(sub);
                await File.WriteAllTextAsync(Path.Combine(sub, "inner.c"), "now in a directory\n", cancellationToken);
            }

            await harness.CommitAllAsync(temp.Path, "after", cancellationToken);

            Assert.True((await service.SyncAsync(temp.Path, Transport(), copy, new SyncOptions(), cancellationToken)).Verified);

            if (directoryBecameAFile)
            {
                Assert.Equal("now a file\n", await File.ReadAllTextAsync(there, cancellationToken));
            }
            else
            {
                Assert.Equal("now in a directory\n", await File.ReadAllTextAsync(Path.Combine(there, "inner.c"), cancellationToken));
                Assert.Equal([Path.Combine(there, "inner.c")], Directory.EnumerateFileSystemEntries(there));
            }

            Assert.Equal(
                ["a.c", "b.c", "sub"],
                Directory.EnumerateFileSystemEntries(Path.Combine(copy, "src")).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal));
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
    /// A marker that is there and cannot be opened - another program holds it - is a file failure the harness met, never
    /// a marker that does not hold what the harness writes: the sync ends in that code (16), naming the marker, rather
    /// than escaping as a file error with no exit code of its own, or being refused (13) as one that cannot be parsed.
    /// On Windows an indexer, a scanner or a second sync makes this ordinary.
    /// </summary>
    [Fact]
    public async Task AMarkerNothingCanOpen_EndsInTheCodeOfAFileFailure_NamingIt()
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

                Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
                Assert.Contains($"'{Marker(copy)}' records how '{copy}' came to be, and another program holds it: ", refusal.Message, StringComparison.Ordinal);
                Assert.EndsWith(
                    " Nothing was changed; run this again once that program lets it go. Keep the file: nothing says it is damaged, and it is what "
                        + "tells a copy this tool made from a checkout it would be deleting into.",
                    refusal.Message,
                    StringComparison.Ordinal);
                Assert.DoesNotContain("Delete that file", refusal.Message, StringComparison.Ordinal);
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
    /// fails nothing. Where the leg's host was left lost as it was asked, whether it takes the leg is not known, and the sync is
    /// incomplete, as every command that places legs is.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ALegNamedWithLegsThatNoHostCouldTake_FailsTheSync_ThoughAnotherHostWasReached(bool named, bool lost)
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
                ? new HostReport
                {
                    Host = host,
                    Reason = "the host could not be reached",
                    Outages = lost ? [new HostOutage(HostOutageStage.Ask, 1, null, "the connection ended", HostOutageCame.Lost)] : [],
                }
                : new HostReport { Host = host, Os = "macos", Processor = "arm64" });

        var service = SyncKit.Service(harness, loader: loader, inspector: inspector);

        var outcome = await service.SyncHostsAsync(
            here, named ? ["arm", "mac"] : null, new SyncOptions(DryRun: true), ["build/report.txt"], TestContext.Current.CancellationToken);

        // The host that was reached is done either way.
        Assert.Equal(["ssh mac: would bring back 1 named file(s) from '/Users/harness/repo'"], outcome.Details);

        if (named)
        {
            Assert.Equal(lost ? HarnessExit.Incomplete : LegsExit.Unavailable, outcome.ExitCode);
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
    /// A directory left holding only what the sync does not manage stays, warned of in the one wording of how it came to
    /// hold nothing (EmptiedDirectory.Why): one this sync's deletion emptied "stayed although the deletion emptied it of
    /// everything else", and one that held nothing as the copy was read, which something wrote into before its removal,
    /// "stayed, though it held nothing as the copy was read" - each naming what kept it. Red where either said the other's
    /// words, or a warning worded them apart from the removal's owner.
    /// </summary>
    /// <param name="hollow">Whether the directory held nothing as the copy was read, rather than being emptied by the deletion.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADirectoryThatStayedHoldingWhatTheSyncDoesNotManage_IsWarnedOfInTheOneWordingOfHowItCameToHoldNothing(bool hollow)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var stays = hollow ? "pkg/cache" : "pkg";

        harness.WriteConfig(temp.Path, new HarnessConfig { Sync = new SyncConfig { NeverTransfer = [$"{stays}/kept.bin"] } });

        // Enough besides that the one deletion is well inside the bound.
        foreach (var name in new[] { "README.md", "one.md", "two.md", "three.md" })
        {
            await File.WriteAllTextAsync(Path.Combine(temp.Path, name), name + "\n", cancellationToken);
        }

        Directory.CreateDirectory(Path.Combine(temp.Path, "pkg"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "pkg", "x.c"), "x\n", cancellationToken);
        await harness.CommitAllAsync(temp.Path, "before", cancellationToken);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken)).Verified);

            var kept = Path.Combine(copy, stays, "kept.bin");

            if (hollow)
            {
                // Held nothing as the copy was read; written into before its removal.
                Directory.CreateDirectory(Path.Combine(copy, stays));
                File.Delete(Path.Combine(temp.Path, "one.md"));
            }
            else
            {
                await File.WriteAllTextAsync(kept, "kept\n", cancellationToken);
                File.Delete(Path.Combine(temp.Path, "pkg", "x.c"));
            }

            await harness.CommitAllAsync(temp.Path, "after", cancellationToken);

            var transport = new RecordingTransport(SyncKit.Transport(harness))
            {
                BeforeRemovingEmptied = () => File.WriteAllText(kept, "kept\n"),
            };
            var (said, warned) = (harness.StandardOutput.ToString().Length, harness.StandardError.ToString().Length);

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), cancellationToken);

            var lines = harness.StandardOutput.ToString()[said..] + harness.StandardError.ToString()[warned..];
            var how = hollow ? "stayed, though it held nothing as the copy was read" : "stayed although the deletion emptied it of everything else";

            Assert.Contains($": {stays}/ held only files this sync does not manage, so it {how}: ", lines, StringComparison.Ordinal);
            Assert.Contains("kept.bin", lines, StringComparison.Ordinal);
            Assert.True(File.Exists(kept));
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

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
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
            await transport.MarkFinishedAsync(copy, new CopyReading(RunId.New().Value, null, 0), new CopiedFrom(temp.Path, harness.Identity.CurrentSystem), cancellationToken);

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
    /// A marker that cannot be written is named, with what it records, and is the machine's failure as every write of a copy
    /// is (<see cref="SyncRefusals.Unwritten"/>): unmeasured, its own code (<see cref="LegExit.InputsMoved"/>), and what to
    /// wait for - never raised raw, where a full disk on a host arrived as a defect in this tool. The full disk is met where
    /// the marker is written, held from the copy's root (<see cref="UnfollowedFiles"/>), as the write goes. Red where the
    /// marker's write raised raw, or was answered as a command that failed.
    /// </summary>
    [Fact]
    public async Task AMarkerThatCannotBeWritten_IsNamed_WithWhatItRecords()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var full = new IOException("no space left on device", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
        var transport = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new MarkerUncreated(full)));
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);

        try
        {
            var failure = await Assert.ThrowsAsync<HarnessException>(() => transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken));

            Assert.Equal(
                (LegExit.InputsMoved, true, $"'{marker}', which records how '{copy}' came to be and whether its last sync finished, could not be written: "
                    + "no space left on device. Run again once it can be written."),
                (failure.ExitCode, failure.Unmeasured, failure.Message));
            Assert.Same(full, failure.InnerException);
            Assert.False(File.Exists(marker), "A marker was written whole though its write could not be made.");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A marker that cannot be written leaves nothing beside it where none stands there: its origin, written first, is taken
    /// back held from the copy's root, and the marker's own refusal is raised. Where a marker stands, the origin stays. And
    /// where the origin cannot be taken back, which file and why is said after the marker's own failure, told as what it is
    /// still: another program's hold on the marker is said as one. Red where the origin of a marker never written is left,
    /// and where what was left beside it makes the hold a failure of the disk.
    /// </summary>
    /// <param name="stands">Whether a marker of an earlier sync stands there.</param>
    /// <param name="removable">Whether the origin can be removed.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task AMarkerThatCannotBeWritten_LeavesNoOriginBesideIt_UnlessOneStandsThere(bool stands, bool removable)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);
        var origin = BesideRecord.FileOf(marker, LocalSyncTransport.OriginKind);
        var transport = SyncKit.Transport(harness, new HeldThrough(
            harness.FileSystem,
            new MarkerAlone(HeldReads.Refusal(), removable ? null : Path.GetFileName(origin))));
        var reading = new CopyReading("20261219-101500-1a2b3c4d", null, 0);

        try
        {
            if (stands)
            {
                await SyncKit.Transport(harness).MarkFinishedAsync(copy, reading, null, cancellationToken);
            }

            var failure = await Assert.ThrowsAsync<HarnessException>(() => transport.MarkFinishedAsync(
                copy, reading, new CopiedFrom("/mnt/d/work/repo", "a-machine", null), cancellationToken));

            Assert.Equal(
                (LegExit.InputsMoved, true, $"'{marker}', which records how '{copy}' came to be and whether its last sync finished, could not be written: another program holds it ({HeldReads.Why})."
                    + (removable ? string.Empty : $" Then, met beside it: '{origin}', written to stand beside '{marker}', could not be removed: {MarkerAlone.Kept}.")
                    + " Run again once that program has let it go."),
                (failure.ExitCode, failure.Unmeasured, failure.Message));
            Assert.Equal((stands, stands || !removable), (File.Exists(marker), File.Exists(origin)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy's marker and the file beside it are on the disk before either is in its place: a marker a power cut left as
    /// zeros refuses every sync of the copy until a person judges whose it is. The copy's own files are not, for a sync makes
    /// them again. Red where either is left to the system.
    /// </summary>
    [Fact]
    public async Task ACopysMarkerAndItsOrigin_AreOnTheDiskBeforeTheyAreInTheirPlace()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);
        var origin = BesideRecord.FileOf(marker, LocalSyncTransport.OriginKind);
        var files = new LandedSizes(harness.FileSystem);
        var transport = SyncKit.Transport(harness, files);

        try
        {
            await transport.MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), new CopiedFrom("/mnt/d/work/repo", "a-machine", null), TestContext.Current.CancellationToken);

            Assert.Equal([new FileInfo(origin).Length, new FileInfo(marker).Length], files.Landed);

            await transport.WriteFileAsync(copy, "a.txt", "a file of the tree"u8.ToArray(), executable: false, TestContext.Current.CancellationToken);
            Assert.Equal(2, files.Landed.Count);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>The real file system, noting how many bytes each file put on the disk held as it was.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    private sealed class LandedSizes(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<long> Landed { get; } = [];

        public override void PutOnDisk(Stream written)
        {
            base.PutOnDisk(written);
            Landed.Add(written.Length);
        }
    }

    /// <summary>
    /// A first marker that names neither a machine nor a place, and cannot be written, is refused for that alone: nothing was
    /// written beside it, so nothing there is taken back - an earlier marker's file, whose marker somebody removed, is left as it
    /// is. Red where what stands beside it is taken back whatever was written (LocalSyncTransport.MarkAsync): the refusal
    /// named a file written to stand beside the marker, which none was.
    /// </summary>
    [Fact]
    public async Task AMarkerThatCannotBeWritten_AndHasNothingBesideIt_NamesNoFileThatWasNeverWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var copy = SyncKit.CopyPath(temp);
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName);
        var origin = BesideRecord.FileOf(marker, LocalSyncTransport.OriginKind);
        var transport = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new MarkerAlone(HeldReads.Refusal(), Path.GetFileName(origin))));

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(origin)!);
            await File.WriteAllTextAsync(origin, "[]", TestContext.Current.CancellationToken);

            var failure = await Assert.ThrowsAsync<HarnessException>(() => transport.MarkFinishedAsync(
                copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), null, TestContext.Current.CancellationToken));

            Assert.Equal(
                (LegExit.InputsMoved, true, $"'{marker}', which records how '{copy}' came to be and whether its last sync finished, could not be written: another program holds it ({HeldReads.Why})."
                    + " Run again once that program has let it go."),
                (failure.ExitCode, failure.Unmeasured, failure.Message));
            Assert.Equal((false, "[]"), (File.Exists(marker), await File.ReadAllTextAsync(origin, TestContext.Current.CancellationToken)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A marker written over another machine's that names where its tree lies never loses that machine: what the standing one
    /// is told by is kept until the new one stands, so a write that fails, and one a killed process cut off just before it,
    /// each leave the copy that machine's, and this machine's sync of a tree at the very same path is refused (13), nothing
    /// changed. Red where the new marker's origin is written in place of the standing one's
    /// (LocalSyncTransport.WriteOrigin), or that one is removed before the new marker stands
    /// (LocalSyncTransport.MarkAsync): the copy read as this machine's own tree's, and was replaced.
    /// </summary>
    /// <param name="named">Whether the new marker names a machine, or neither a machine nor a place.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMarkerThatCannotBeWrittenOverAnothers_LeavesTheCopyThatMachines(bool named)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var host = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi"));
        var origin = BesideRecord.FileOf(Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName), LocalSyncTransport.OriginKind);
        CopiedFrom? cutOff = null;

        async Task<CopiedFrom?> FromAsync() => (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From;

        try
        {
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            var root = (await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken)).Layout.RepositoryRoot;
            var theirs = new CopiedFrom(root, "another-machine");
            var next = new CopyReading("20261219-101600-2b3c4d5e", null, 0);
            var from = named ? theirs : null;
            await SyncKit.Transport(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), theirs, cancellationToken);

            // What stands as the marker's write begins is what a process killed there leaves.
            var failing = SyncKit.Transport(harness, new HeldThrough(
                harness.FileSystem,
                new MarkerAlone(HeldReads.Refusal(), kept: null) { Met = () => cutOff = FromAsync().GetAwaiter().GetResult() }));
            await Assert.ThrowsAsync<HarnessException>(() => failing.MarkFinishedAsync(copy, next, from, cancellationToken));

            Assert.Equal((theirs, theirs), (cutOff, await FromAsync()));

            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken));

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.StartsWith($"ssh pi: '{copy}' is the copy of the tree at '{root}' on another machine, as its marker says, ", refused.Message, StringComparison.Ordinal);
            Assert.Equal(theirs, await FromAsync());

            await SyncKit.Transport(harness).MarkFinishedAsync(copy, next, from, cancellationToken);

            Assert.Equal((from, named), (await FromAsync(), File.Exists(origin)));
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

    /// <summary>
    /// This system's way of acting on held directories, except that the temporary a copy's marker itself is written to first -
    /// never what stands beside it, whose name begins with the marker's - cannot be made, for <paramref name="raised"/>; and
    /// the file named <paramref name="kept"/>, where one is given, cannot be removed.
    /// </summary>
    private sealed class MarkerAlone(Exception raised, string? kept) : PassThroughNative
    {
        /// <summary>Why the file kept cannot be removed.</summary>
        public const string Kept = "the directory is read only";

        /// <summary>Run as the marker's temporary is asked for, before it is refused.</summary>
        public Action? Met { get; init; }

        public override Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path, bool ownersAlone)
        {
            if (!name.StartsWith(HarnessLayout.SyncedCopyMarkerName, StringComparison.Ordinal)
                || name.StartsWith($"{HarnessLayout.SyncedCopyMarkerName}.{LocalSyncTransport.OriginKind}", StringComparison.Ordinal))
            {
                return base.CreateFile(parent, name, path, ownersAlone);
            }

            Met?.Invoke();
            throw raised;
        }

        public override void Remove(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, bool directory, string path)
        {
            if (string.Equals(name, kept, StringComparison.Ordinal))
            {
                throw new IOException(Kept + ".");
            }

            base.Remove(parent, name, directory, path);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, except that the file a copy's marker is written to first - its
    /// temporary beside it, which is then put in its place - cannot be made, for <paramref name="raised"/>.
    /// </summary>
    private sealed class MarkerUncreated(Exception raised) : PassThroughNative
    {
        public override Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path, bool ownersAlone)
            => name.StartsWith(HarnessLayout.SyncedCopyMarkerName, StringComparison.Ordinal) ? throw raised : base.CreateFile(parent, name, path, ownersAlone);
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
    [InlineData(".Harness-Config/sshItems/vps/item.env", true)]
    [InlineData(".harne\u017f\u017f-config/sshItems/vps/item.env", true)]
    [InlineData(".Harness-Config", false)]
    [InlineData(".Harness-Config/Runner/Actions/corpus/corpus.yml", false)]
    [InlineData(".Harness-Config/Runner/Actions/corpus/build/x.o", true)]
    [InlineData(".harness-configs/sshItems/vps/item.env", false)]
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
    /// A credential slot under the harness's directory spelt otherwise, as a file system may take it for the directory, stays
    /// on its machine too, whatever git ignores: this tree's is not sent, and the host's own is not taken away.
    /// </summary>
    /// <param name="directory">The harness's directory, spelt otherwise.</param>
    [Theory]
    [InlineData(".Harness-Config")]
    [InlineData(".harne\u017f\u017f-config")]
    public async Task ASlotUnderTheHarnessDirectorySpeltOtherwise_OnEitherSide_StaysOnItsMachine(string directory)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);

        temp.WriteFile($"{directory}/sshItems/vps/item.env", "HOST=example.invalid\n");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            var own = Path.Combine(copy, directory, "sshItems", "own", "item.env");
            Directory.CreateDirectory(Path.GetDirectoryName(own)!);
            await File.WriteAllTextAsync(own, "HOST=own.invalid\n", cancellationToken);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);

            Assert.False(File.Exists(Path.Combine(copy, directory, "sshItems", "vps", "item.env")));
            Assert.True(File.Exists(own), "the host's own slot is its own");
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
        var name = HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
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
            Assert.Empty(record.Of(context.Layout, HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), temp.Path, StringComparison.OrdinalIgnoreCase)));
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
        var copy = HostCopies.ForWorktree(Path.GetFullPath(SyncKit.CopyPath(temp)), HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase));
        var other = temp.Combine("elsewhere", Path.GetFileName(worktree));
        Directory.CreateDirectory(other);

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison)
                .Claim(context.Layout, new HostCopyEntry(HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase), "ssh pi", copy, other));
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
    /// Two runs under way, each with the copy its red tests are run again in - named alike in each - sync it to one host, and
    /// neither is refused: each has a copy of its own there, holding its own tree.
    /// </summary>
    [Fact]
    public async Task TheRerunCopiesOfTwoRuns_AreSyncedToOneHost_EachToACopyOfItsOwn()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var main = Path.GetFullPath(SyncKit.CopyPath(temp));
        var made = new List<string>();

        try
        {
            foreach (var run in new[] { "o1", "o2" })
            {
                var tree = OrchestratorLayout.Of(context.Layout, run).RerunCopy(null);
                await harness.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "--detach", tree], cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(tree, "whose.txt"), run, cancellationToken);

                var copy = HostCopies.For(main, context.Layout, tree, context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), harness.Platform.PathComparison);
                made.Add(copy);
                await service.SyncAsync(tree, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi")), copy, new SyncOptions(), cancellationToken);
            }

            Assert.Equal(["o1", "o2"], made.Select(copy => File.ReadAllText(Path.Combine(copy, "whose.txt"))));
        }
        finally
        {
            made.ForEach(SyncKit.DeleteIfPresent);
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
        var name = HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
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
        var name = HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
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
        var name = HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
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
    /// A worktree's copy the record holds as the other system of this machine synced it - from WSL, its tree spelt there and
    /// its place on Windows beside it; from Windows, its tree as Windows spells it, which WSL's mount of the drive reaches -
    /// is this very worktree's, compared by which tree it is as a host's copy's marker is, never by its spelling: the sync
    /// goes on, and the record holds the copy as this system spells the worktree, with its place on Windows where it has one.
    /// </summary>
    [Fact]
    public async Task AWorktreesCopyRecordedFromTheOtherSystemOfThisMachine_IsThatWorktrees_AndItsSyncGoesOn()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var worktree = Path.GetFullPath(Path.Combine(temp.Path, "..", "wt-" + Guid.NewGuid().ToString("N")[..8]));
        var name = HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), temp.Combine(".harness-config", "worktrees"), worktree, StringComparison.OrdinalIgnoreCase);
        var copy = HostCopies.ForWorktree(Path.GetFullPath(SyncKit.CopyPath(temp)), name);

        try
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], cancellationToken);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            var record = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);
            var tree = Path.GetFullPath((await harness.ContextLoader.LoadAsync(worktree, cancellationToken)).Layout.RepositoryRoot);
            var onWindows = tree.StartsWith('/') ? $@"D:\work\{Path.GetFileName(tree)}" : null;
            var service = SyncKit.Service(harness, fileSystem: onWindows is null ? null : DriveHolding(harness.FileSystem, tree));

            record.Claim(
                context.Layout,
                onWindows is null
                    ? new HostCopyEntry(name, "ssh pi", copy, $"/mnt/d/work/{Path.GetFileName(tree)}") { Place = tree }
                    : new HostCopyEntry(name, "ssh pi", copy, onWindows));

            await service.SyncAsync(worktree, new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi")), copy, new SyncOptions(), cancellationToken);

            Assert.True(Directory.Exists(copy));
            Assert.Equal([new HostCopyEntry(name, "ssh pi", copy, tree) { Place = onWindows }], record.All(context.Layout));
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
        await using var transport = SyncKit.AgentHere(harness);
        var copy = SyncKit.CopyPath(temp);
        var reading = new CopyReading("20261012-150233-1a2b3c4d", "1a2b3c4d5e6f1a2b3c4d5e6f1a2b3c4d5e6f1a2b", 2);

        try
        {
            await transport.MarkFinishedAsync(copy, reading, new CopiedFrom(temp.Path, harness.Identity.CurrentSystem), cancellationToken);

            var found = await transport.InspectAsync(copy, cancellationToken: cancellationToken);

            Assert.Equal(CopyMark.Complete, found.Mark);
            Assert.Equal(reading, found.Reading);

            await transport.MarkFinishedAsync(copy, reading with { ReadBy = null, Commit = null }, new CopiedFrom(temp.Path, harness.Identity.CurrentSystem), cancellationToken);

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
        await using ISyncTransport transport = throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
        var main = temp.Combine("repo");
        var copy = main + HostCopies.WorktreeSuffix + "feature";
        var reading = new CopyReading(null, null, 0);
        var tree = temp.Combine("work", ".worktrees", "feature");

        async Task<string?> ListedAsync() => Assert.Single(await transport.ListCopiesAsync(main, cancellationToken)).Tree;

        await transport.MarkFinishedAsync(copy, reading, new CopiedFrom(tree, "a-machine"), cancellationToken);

        Assert.Equal(tree, await ListedAsync());

        await transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

        Assert.Equal(tree, await ListedAsync());

        await transport.MarkFinishedAsync(copy, reading, from: null, cancellationToken);

        Assert.Null(await ListedAsync());
    }

    /// <summary>
    /// A create request reads the reading it records as it was spelt after the mark, with the tree it was read from, the
    /// machine whose tree it is and its place on Windows where it names them - the tree and the machine with no place, as a
    /// build from before the place was carried sends them, the tree alone, as one from before the machine was, and none
    /// where it names none, as one from before the tree was - and refuses one that arrived in part, with a count that is no
    /// number, beside a mark other than complete, or with more after the place: the two ends are different builds.
    /// </summary>
    [Fact]
    public void AReadingACreateRequestRecords_IsReadAsSpelt_AndOneInAnotherShapeIsRefused()
    {
        var reading = new CopyReading("20261012-150233-1a2b3c4d", null, 3);
        var copied = new CopiedFrom("/mnt/d/work/repo/.worktrees/feature", "a-machine", @"D:\work\repo\.worktrees\feature");
        string[] withTree = ["/copy", "Complete", .. SyncServe.Recording(reading, copied)];
        string[] noPlace = ["/copy", "Complete", .. SyncServe.Recording(reading, from: null), "/mnt/d/work/repo/.worktrees/feature", "a-machine"];
        string[] treeAlone = ["/copy", "Complete", .. SyncServe.Recording(reading, from: null), "/mnt/d/work/repo/.worktrees/feature"];
        string[] withoutTree = ["/copy", "Complete", .. SyncServe.Recording(reading, from: null)];

        Assert.Null(SyncServe.ReadingIn(["/copy", "Complete"]));
        Assert.Equal(reading, SyncServe.ReadingIn(withTree));
        Assert.Equal(copied, SyncServe.FromIn(withTree));
        Assert.Equal(reading, SyncServe.ReadingIn(noPlace));
        Assert.Equal(copied with { Place = null }, SyncServe.FromIn(noPlace));
        Assert.Equal(copied with { Place = null }, SyncServe.FromIn(["/copy", "Complete", .. SyncServe.Recording(reading, copied with { Place = null })]));
        Assert.Equal(reading, SyncServe.ReadingIn(treeAlone));
        Assert.Equal(copied with { Machine = null, Place = null }, SyncServe.FromIn(treeAlone));
        Assert.Equal(reading, SyncServe.ReadingIn(withoutTree));
        Assert.Null(SyncServe.FromIn(withoutTree));

        foreach (string[] arguments in new[]
        {
            new[] { "/copy", "Complete", "run", "commit" },
            ["/copy", "Complete", "run", "commit", "three"],
            ["/copy", "Unfinished", "run", "commit", "3"],
            ["/copy", "Complete", "run", "commit", "3", "/tree", "a-machine", @"D:\tree", "more"],
        })
        {
            var refused = Assert.Throws<HarnessException>(() => SyncServe.ReadingIn(arguments));

            Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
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

    /// <summary>The real file system, dating every file to the even second below its time, as a coarse one does.</summary>
    private sealed class CoarseTimes(Core.FileSystem.IFileSystem inner) : HeldThrough(inner, new Native())
    {
        private sealed class Native : PassThroughNative
        {
            public override HeldStanding? StandingAt(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path)
                => base.StandingAt(parent, name, path) is { } standing ? Coarse(standing) : null;

            public override HeldStanding StandingOf(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string path) => Coarse(base.StandingOf(handle, path));

            private static HeldStanding Coarse(HeldStanding standing)
                => standing with { Written = Coarse(standing.Written), Created = Coarse(standing.Created), Changed = Coarse(standing.Changed) };

            private static DateTime Coarse(DateTime at) => new(at.Ticks - (at.Ticks % (2 * TimeSpan.TicksPerSecond)), at.Kind);
        }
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
    /// naming a path that is no way of names - an empty one, or one climbing out - is refused and touches nothing: read as
    /// fewer, it would unstage what it left out.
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
            ["sync-serve", SyncServe.Index, SyncServe.OperandsFollow, temp.Path, SyncServe.RunsNot, "src/a.c"],
            token);

        Assert.Equal(HarnessExit.Success, result.ExitCode);
        Assert.Equal(["src/a.c"], await IndexedAsync());

        foreach (var unread in new[] { string.Empty, "../a.c" })
        {
            var refused = await CliRunner.RunAsync(["sync-serve", SyncServe.Index, SyncServe.OperandsFollow, temp.Path, SyncServe.RunsNot, "src/a.c", SyncServe.RunsNot, unread], token);

            Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
            Assert.Contains(
                $"The files to index arrived in a shape this build cannot read: '{unread}' is no way of names below a copy's root. The two ends are different builds.",
                refused.StandardError,
                StringComparison.Ordinal);
            Assert.Equal(["src/a.c"], await IndexedAsync());
        }
    }

    /// <summary>
    /// The far side admits a plan's paths through the real parser, asking each as its own copy's machine joins it to the
    /// root, and touches nothing: every path kept is answered with nothing, one that machine takes for another - on Windows
    /// 'a ' in 'a /f.c' - is refused naming it, and a list it cannot read is refused as another build's. Red where the far
    /// side served no admission (another build's refusal for every one).
    /// </summary>
    [Fact]
    public async Task TheAgentAdmitsAPlansPaths_RefusingOneItsMachineTakesForAnother_AndTouchesNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        temp.WriteFile(Path.Combine("src", "a.c"), "a\n");

        var kept = await CliRunner.RunAsync(["sync-serve", SyncServe.Admit, SyncServe.OperandsFollow, temp.Path, "src/a.c", "src/new.c"], token);
        var named = await CliRunner.RunAsync(["sync-serve", SyncServe.Admit, SyncServe.OperandsFollow, temp.Path, "src/a.c", "a /f.c"], token);
        var unread = await CliRunner.RunAsync(["sync-serve", SyncServe.Admit, SyncServe.OperandsFollow, temp.Path, "src/a.c", string.Empty], token);

        Assert.Equal((HarnessExit.Success, string.Empty), (kept.ExitCode, kept.StandardError));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(HarnessExit.Refused, named.ExitCode);
            Assert.Contains(TakenForAnother("a /f.c", "a "), named.StandardError, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal((HarnessExit.Success, string.Empty), (named.ExitCode, named.StandardError));
        }

        Assert.Equal(HarnessExit.HostUnavailable, unread.ExitCode);
        Assert.Contains(
            "The paths a plan acts on arrived in a shape this build cannot read: '' is no way of names below a copy's root. The two ends are different builds.",
            unread.StandardError,
            StringComparison.Ordinal);
        Assert.Equal([Path.Combine("src", "a.c")], Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(temp.Path, file)));
    }

    /// <summary>
    /// On Linux and macOS a file at a copy's root named by white space alone is a name the copy was written with: the far
    /// side indexes it as any other, as a local copy's index does, never refusing the request as one from another build.
    /// Red where a blank-looking path was refused. (Windows holds no such name.)
    /// </summary>
    [Fact]
    public async Task AFileNamedByWhiteSpaceAlone_IsIndexedAtAHostAsAnyOther()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows drops a name's trailing spaces, so holds no name of spaces alone.");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        var created = await harness.GitClient.RunAsync(temp.Path, ["init", "--quiet", "."], cancellationToken: token);
        Assert.True(created.Succeeded, created.FailureMessage);

        temp.WriteFile(Path.Combine("src", "a.c"), "a\n");
        temp.WriteFile(" ", "spaces\n");

        var result = await CliRunner.RunAsync(["sync-serve", SyncServe.Index, SyncServe.OperandsFollow, temp.Path, SyncServe.RunsNot, "src/a.c", SyncServe.RunsNot, " "], token);

        Assert.Equal((HarnessExit.Success, string.Empty), (result.ExitCode, result.StandardError));
        Assert.Equal([" ", "src/a.c"], (await harness.GitClient.ListIndexAsync(temp.Path, token)).Select(entry => entry.Path));
    }

    /// <summary>
    /// The far side writes a batch through the real parser, each file its path, its hash, then its content's base64. One that
    /// arrives a content short, or naming no file at all, is refused and writes nothing - read as fewer files, it would answer
    /// as though every file sent had crossed - and a content that is not base64 is refused naming its file, alone as in a batch.
    /// A file sent alone, or a piece of one, in the shape of a build that sent no hash is refused as the two ends being
    /// different builds (15), never read by what is missing.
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
            Write(
                SyncServe.WriteMany,
                "src/a.c",
                FileContentHash.Of("a\n"u8),
                SyncServe.RunsNot,
                Convert.ToBase64String("a\n"u8),
                "@b.txt",
                FileContentHash.Of("b\n"u8),
                SyncServe.RunsNot,
                Convert.ToBase64String("b\n"u8)),
            token);

        Assert.Equal(HarnessExit.Success, written.ExitCode);
        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(root, "src", "a.c"), token));
        Assert.Equal("b\n", await File.ReadAllTextAsync(Path.Combine(root, "@b.txt"), token));

        foreach (var unreadable in new[]
                 {
                     Write(SyncServe.WriteMany, "c.txt", FileContentHash.Of("c\n"u8), SyncServe.RunsNot, Convert.ToBase64String("c\n"u8), "d.txt", FileContentHash.Of("d\n"u8)),
                     Write(SyncServe.WriteMany),
                 })
        {
            var refused = await CliRunner.RunAsync(unreadable, token);

            Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
            Assert.Contains("The files to write arrived in a shape this build cannot read", refused.StandardError, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(root, "c.txt")));

        foreach (var notBase64 in new[] { Write(SyncServe.Write, "e.txt", FileContentHash.Of("e\n"u8), SyncServe.RunsNot, "not base64!"), Write(SyncServe.WriteMany, "e.txt", FileContentHash.Of("e\n"u8), SyncServe.RunsNot, "not base64!") })
        {
            var refused = await CliRunner.RunAsync(notBase64, token);

            Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
            Assert.Contains("'e.txt' arrived in a shape this build cannot read", refused.StandardError, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(root, "e.txt")));

        // One file, and one piece of a file, sent as a build before their hashes were carried sends them: its content alone.
        foreach (var (older, said) in new[]
                 {
                     (Write(SyncServe.Write, "f.txt", Convert.ToBase64String("f\n"u8)), "The file to write arrived in a shape this build cannot read: 2 argument(s) after the copy's root"),
                     (Write(SyncServe.WritePiece, "f.txt", "0", Convert.ToBase64String("f\n"u8)), "The piece of a file to write arrived in a shape this build cannot read: 3 argument(s) after the copy's root"),
                 })
        {
            var refused = await CliRunner.RunAsync(older, token);

            Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
            Assert.Contains(said, refused.StandardError, StringComparison.Ordinal);
        }

        Assert.False(File.Exists(Path.Combine(root, "f.txt")));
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
            ["sync-serve", SyncServe.Prune, SyncServe.OperandsFollow, temp.Path, .. SyncServe.Pruning([new PrunedDirectory("gone", Hollow: false), new PrunedDirectory("kept", Hollow: false)])],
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
    /// takes it for no directory - never for the copy's own root, which the last directory it removed left empty: a prune
    /// request that carries one is in a shape no build makes (SyncServe.Pruned), refused whole as from another build
    /// (<see cref="SyncServe.DifferentBuilds"/>, 15), the root and the directory it names both kept.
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
        var prune = await CliRunner.RunAsync(["sync-serve", SyncServe.Prune, SyncServe.OperandsFollow, pruned, SyncServe.PruneEmptied, "gone", SyncServe.PruneEmptied, ""], token);

        Assert.Equal((HarnessExit.Success, HarnessExit.HostUnavailable), (manifest.ExitCode, prune.ExitCode));
        Assert.Contains(
            $"sync operation '{SyncServe.Prune}' was given the directories it removes in a shape this build cannot read: 4 argument(s) after the copy's root",
            prune.StandardError,
            StringComparison.Ordinal);

        var entries = SyncServe.ReadAnswer<SyncManifestAnswer>(manifest.StandardOutput.Trim());

        Assert.NotNull(entries);
        Assert.Contains(entries.Entries, entry => entry.Path == "src/app.cs");
        Assert.True(Directory.Exists(Path.Combine(pruned, "gone")), "a request no build makes removed a directory");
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
    /// A sync where git cannot answer in the tree as it is read for its copy - its status, a pack of its history the copy
    /// lacks, or whether the tree holds the commit the copy's HEAD names - is refused (13) with git's words and what it keeps
    /// from being made, a refusal of the run: no command the copy was for failed, so it is never a leg's failure (20). Every
    /// such ask goes through the one owner of git asked in the tree (SyncRefusals.AskedOfTheTreeAsync). Red where git's
    /// failure there was the command's (20), as the commit's look was before.
    /// </summary>
    /// <param name="asked">What git was asked: the tree's status, a pack of its history, or whether it holds a commit.</param>
    [Theory]
    [InlineData("status")]
    [InlineData("pack")]
    [InlineData("resolve")]
    public async Task ASyncWhereGitCannotAnswerInTheTree_IsRefusedAsWhatStandsInTheCopysWay(string asked)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var said = asked switch
        {
            "status" => "Could not read the status: fatal: bad index",
            "pack" => "Could not pack HEAD for a copy: fatal: bad object",
            _ => null,
        };
        var unanswered = said is null ? null : DssHarness.Core.Git.GitFailure.Of(said);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeReadStatus = asked == "status" ? _ => throw unanswered! : null,
            PackFailure = asked == "pack" ? unanswered : null,
            ResolveCommitFails = asked == "resolve" ? (directory, reference) => reference != "HEAD" && string.Equals(
                Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(temp.Path).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase) : null,
        };

        try
        {
            if (asked == "resolve")
            {
                // The copy holds a HEAD, and the tree moves on: what the copy's HEAD gives is asked of the tree.
                await SyncKit.Service(harness).SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken);
                await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "--allow-empty", "-m", "moved on"], cancellationToken);

                var held = (await harness.GitClient.ResolveCommitAsync(copy, "HEAD", cancellationToken))!;
                var unresolved = await Assert.ThrowsAsync<HarnessException>(
                    () => SyncKit.Service(harness, git: git).SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

                Assert.Equal(
                    (HarnessExit.Refused,
                        $"git could not resolve '{held}': fatal: unable to read index. No copy of '{temp.Path}' can be made until git answers there."),
                    (unresolved.ExitCode, unresolved.Message));
                Assert.Same(unresolved, KnownCauses.RefusalOfTheRun(unresolved));
                return;
            }

            var refusal = await Assert.ThrowsAsync<HarnessException>(
                () => SyncKit.Service(harness, git: git).SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(
                (HarnessExit.Refused, $"{said}. No copy of '{temp.Path}' can be made until git answers there."),
                (refusal.ExitCode, refusal.Message));
            Assert.Same(unanswered, refusal.InnerException);
            Assert.Same(refusal, KnownCauses.RefusalOfTheRun(refusal));

            // Read before anything is written: the status is asked as the tree is read, so no copy was begun.
            if (asked == "status")
            {
                Assert.False(Directory.Exists(copy));
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The pack of a copy's history is written by the harness as git writes it, through the file system: a pack file the
    /// disk cannot hold - a full disk where the tree keeps its packs - is the harness's own file failure (16), naming the
    /// file, never git not answering in the tree (13) nor a leg's failure (20). Red where git writes the pack into a file of
    /// its own, or the file's failure is read as git's (GitClient.PackHistoryAsync).
    /// </summary>
    /// <param name="buffered">
    /// Whether the file holds bytes back, as a real one does: the disk refuses them at the last flush, and refuses them again
    /// as the file closes, which is never raised over the refusal already made.
    /// </param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APackTheDiskCannotHold_IsTheHarnesssOwnFileFailure_NeverGitNotAnswering(bool buffered)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var full = new PackDiskFull(harness.FileSystem, buffered);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: full, localVariables: harness.LocalVariables);
        var commit = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", cancellationToken))!;

        try
        {
            var failed = await Assert.ThrowsAsync<HarnessException>(
                () => SyncKit.Service(harness, git: git).SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), cancellationToken));

            Assert.Equal(
                (HarnessExit.FileFailed, $"{commit} could not be packed for a copy of '{temp.Path}': '{full.Refused}' could not be written: {ProcessRunnerTests.DiskFull.Said}"),
                (failed.ExitCode, failed.Message));
            Assert.Equal("history.pack.writing", Path.GetFileName(full.Refused));
            Assert.IsType<IOException>(failed.InnerException);

            // Refused once; and where the file held it back, once more as it closed.
            Assert.Equal(buffered ? 2 : 1, full.Handed!.Writes);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>A file system that does what the one it wraps does, but writes a pack for a copy's history onto a full disk.</summary>
    private sealed class PackDiskFull(IFileSystem inner, bool buffered) : PassThroughFileSystem(inner)
    {
        /// <summary>The pack's file it would not write, as it was opened.</summary>
        public string? Refused { get; private set; }

        /// <summary>What it handed the pack's writer.</summary>
        public ProcessRunnerTests.DiskFull? Handed { get; private set; }

        public override Stream OpenToWrite(string path)
        {
            if (!path.EndsWith(".pack.writing", StringComparison.Ordinal))
            {
                return base.OpenToWrite(path);
            }

            Refused = path;

            Handed = new ProcessRunnerTests.DiskFull();

            return buffered ? new BufferedStream(Handed, 1 << 20) : Handed;
        }
    }

    /// <summary>
    /// A sync that cannot ask git what it ignores in the tree is refused, as what stands in the copy's way (13), before
    /// anything is carried: read as a tree git ignores nothing in, every build directory and local file in it would be
    /// copied to a host.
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

            Assert.Equal(
                (HarnessExit.Refused,
                    $"What git ignores in '{temp.Path}' could not be listed, so a sync cannot tell which files are local to this machine: "
                    + $"fatal: the index is locked. No copy of '{temp.Path}' can be made until git answers there."),
                (refusal.ExitCode, refusal.Message));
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

    /// <summary>
    /// A sync into a host's copy whose marker says it is another tree's - a separate clone of the repository, which is its
    /// own main checkout and names the same copy, here a tree of this machine that is there, or another machine's - is
    /// refused, naming that tree and the setting that keeps this tree a copy of its own, and nothing of the copy changes:
    /// synced by both, each would replace the tree the other put there.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASyncIntoAnotherTreesHostCopy_IsRefused_NamingThatTree(bool anotherMachine)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var other = temp.Combine("clone");
        var host = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi"));

        Directory.CreateDirectory(other);

        try
        {
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);
            await SyncKit.Transport(harness).MarkFinishedAsync(
                copy,
                new CopyReading(null, null, 0),
                new CopiedFrom(other, anotherMachine ? "another-machine" : harness.Identity.CurrentSystem),
                cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", cancellationToken);

            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken));
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            var item = context.HostItems.Of(HostId.Ssh("pi")).File;

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Equal(
                $"ssh pi: '{copy}' is the copy of the tree at '{other}'{(anotherMachine ? " on another machine" : string.Empty)}, as its marker says, "
                + $"and this sync is of '{context.Layout.RepositoryRoot}': synced from both, each would replace the tree the other put there. REPOSITORY_PATH in "
                + $"this tree's item for ssh pi{(item is null ? string.Empty : $", '{item}',")} keeps a copy of its own for it. Nothing was changed.",
                refused.Message);

            // Refused before anything was written: the file the tree gained never reached the copy, and its marker still
            // names the other tree.
            Assert.False(File.Exists(Path.Combine(copy, "src", "c.c")));
            Assert.Equal(other, (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From?.Tree);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A host's copy whose marker names no tree - as a release before trees were recorded left it - or a tree of this machine
    /// seen to be gone is made the syncing tree's by its first sync, which says so, and its marker then names that tree and
    /// this machine: the next sync from another tree is refused it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostCopyNamingNoTreeOrAGoneOne_IsMadeTheSyncingTrees_AndSaysSo(bool gone)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var left = temp.Combine("left");
        var host = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi"));

        try
        {
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            // Marked again holding the reading it holds, so the next sync, which changes nothing else of it, has only whose
            // copy it is to record.
            var held = (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).Reading!;

            await SyncKit.Transport(harness).MarkFinishedAsync(
                copy,
                held,
                gone ? new CopiedFrom(left, harness.Identity.CurrentSystem) : null,
                cancellationToken);

            var said = harness.StandardOutput.ToString().Length;

            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            var lines = harness.StandardOutput.ToString()[said..];
            var root = (await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken)).Layout.RepositoryRoot;

            Assert.Contains(
                gone
                    ? $"ssh pi: '{copy}' is the copy of the tree at '{left}', which is gone, so this sync makes it the copy of '{root}'"
                    : $"ssh pi: '{copy}' names no tree it is a copy of, as a release before trees were recorded left it, so this sync makes it the copy of '{root}'",
                lines,
                StringComparison.Ordinal);
            Assert.Equal(
                new CopiedFrom(root, harness.Identity.CurrentSystem),
                (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// One checkout synced into a host's copy from Windows and from its WSL is one tree, whichever spelt the copy's marker:
    /// a marker its other system wrote - here WSL's, naming the tree by its place on Windows, which is this tree as this
    /// system spells it; or Windows', naming the tree as Windows spells it, which this WSL distribution's mount of the
    /// drive reads this tree as - lets the sync go on, and the marker then names the tree as this system spells it, with its
    /// place where it has one, though nothing else of the copy changed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneCheckoutSyncedFromWindowsAndFromItsWsl_IsOneTree_AndItsSyncGoesOn(bool askedFromWsl)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var root = (await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken)).Layout.RepositoryRoot;

        Assert.SkipWhen(askedFromWsl && !root.StartsWith('/'), "A WSL distribution spells its trees from '/', as this system does not.");

        // As WSL lists its mount of a drive whose folder holds the tree: the drive's folder mounted at the tree's parent.
        var parent = Path.GetDirectoryName(root)!;
        var place = $@"D:\work\{Path.GetFileName(root)}";
        var files = askedFromWsl
            ? new MountsListing(harness.FileSystem, $"70 25 0:70 / {parent.Replace(" ", "\\040", StringComparison.Ordinal)} rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\work;uid=1000\n")
            : harness.FileSystem;
        var service = SyncKit.Service(harness, fileSystem: files);
        var copy = SyncKit.CopyPath(temp);
        var host = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi"));
        // Windows' identifier, as the mount's tree is that machine's; this system's own identity for a tree on its own files.
        var machine = askedFromWsl ? harness.Platform.MachineId.Id : harness.Identity.CurrentSystem;

        try
        {
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            var held = (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).Reading!;

            await SyncKit.Transport(harness).MarkFinishedAsync(
                copy,
                held,
                askedFromWsl ? new CopiedFrom(place, machine) : new CopiedFrom($"/mnt/d/work/{Path.GetFileName(root)}", machine, root),
                cancellationToken);

            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            Assert.Equal(
                new CopiedFrom(root, machine, askedFromWsl ? place : null),
                (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A host's copy whose marker names another tree by its place on Windows - another checkout, synced from WSL - is refused
    /// as one naming it by its spelling is, naming the tree as its marker spells it: a tree is told by which it is, and the
    /// place is which it is.
    /// </summary>
    [Fact]
    public async Task AHostCopyMarkedWithAnotherTreesPlace_IsRefused_NamingThatTree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var other = temp.Combine("clone");
        var spelt = "/mnt/d/work/clone";
        var host = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi"));

        Directory.CreateDirectory(other);

        try
        {
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);
            await SyncKit.Transport(harness).MarkFinishedAsync(
                copy,
                new CopyReading(null, null, 0),
                new CopiedFrom(spelt, harness.Identity.CurrentSystem, other),
                cancellationToken);

            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken));
            var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
            var item = context.HostItems.Of(HostId.Ssh("pi")).File;

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Equal(
                $"ssh pi: '{copy}' is the copy of the tree at '{spelt}', as its marker says, and this sync is of '{context.Layout.RepositoryRoot}': "
                + "synced from both, each would replace the tree the other put there. REPOSITORY_PATH in this tree's item for ssh pi"
                + $"{(item is null ? string.Empty : $", '{item}',")} keeps a copy of its own for it. Nothing was changed.",
                refused.Message);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A WSL distribution whose configuration names it otherwise than its Windows machine is named is still that machine: a
    /// copy the Windows machine marked - naming the checkout as Windows spells it, and itself by its MachineGuid - is this
    /// checkout's own to a sync from the distribution, which goes on and marks it as this system spells the tree, the machine
    /// told by the Windows machine's own identifier, never by any name.
    /// </summary>
    [Fact]
    public async Task AWslDistributionNamedOtherwiseThanItsWindows_IsThatMachine_AndItsSyncGoesOn()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var root = (await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken)).Layout.RepositoryRoot;

        Assert.SkipUnless(root.StartsWith('/'), "A WSL distribution spells its trees from '/', as this system does not.");

        var place = $@"D:\work\{Path.GetFileName(root)}";
        var service = SyncKit.Service(
            harness,
            fileSystem: DriveHolding(harness.FileSystem, root),
            identity: new NamedOtherwise(harness.Identity, "wsl-own-name"),
            windowsHost: new SyncKit.WindowsHostSaying(new WindowsHostTold("windows-machine-guid", null, null)));
        var copy = SyncKit.CopyPath(temp);
        var host = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi"));

        try
        {
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            var held = (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).Reading!;

            await SyncKit.Transport(harness).MarkFinishedAsync(copy, held, new CopiedFrom(place, "windows-machine-guid"), cancellationToken);
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            Assert.Equal(
                new CopiedFrom(root, "windows-machine-guid", place),
                (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A WSL distribution whose Windows machine cannot tell it its identifier - WSL's interop off, or PowerShell not found -
    /// records its tree as its own system's, and a copy the Windows machine marked is refused it (13), saying why that
    /// machine cannot be told to be this one, rather than read as this tree's: what cannot be told is never taken as the same.
    /// </summary>
    [Fact]
    public async Task AWslTreeWhoseWindowsMachineCannotBeTold_IsRefusedACopyThatMachineMarked_SayingWhy()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var root = (await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken)).Layout.RepositoryRoot;

        Assert.SkipUnless(root.StartsWith('/'), "A WSL distribution spells its trees from '/', as this system does not.");

        const string Why = "WSL's interop could not start powershell.exe: not found";
        var place = $@"D:\work\{Path.GetFileName(root)}";
        var distribution = DriveHolding(harness.FileSystem, root);
        var service = SyncKit.Service(harness, fileSystem: distribution, windowsHost: new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, Why)));
        var copy = SyncKit.CopyPath(temp);
        var host = new RecordingTransport(SyncKit.Transport(harness), reports: HostId.Ssh("pi"));

        try
        {
            await service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken);

            // Its own system's, as the mounts this sync reads tell it: a distribution is told from another of one image by the
            // identifier its root file system gives itself, which a system mounting no drive of Windows is told without.
            Assert.Equal(
                new CopiedFrom(root, SystemIdentity.Of(harness.Platform, distribution), place),
                (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From);

            await SyncKit.Transport(harness).MarkFinishedAsync(copy, new CopyReading(null, null, 0), new CopiedFrom(place, "windows-machine-guid"), cancellationToken);

            var refused = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, host, copy, new SyncOptions(), cancellationToken));
            var item = (await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken)).HostItems.Of(HostId.Ssh("pi")).File;

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Equal(
                $"ssh pi: '{copy}' is the copy of the tree at '{place}', as its marker says, and this sync is of '{root}': "
                + $"which machine this tree lies on cannot be told here: {Why}. So that tree is not told to be this one, and synced from both, "
                + "each would replace the tree the other put there. REPOSITORY_PATH in this tree's item for ssh pi"
                + $"{(item is null ? string.Empty : $", '{item}',")} keeps a copy of its own for it. Nothing was changed.",
                refused.Message);
            Assert.Equal(new CopiedFrom(place, "windows-machine-guid"), (await SyncKit.Transport(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// <paramref name="inner"/>, its table of mounts listing a drive's folder mounted at <paramref name="tree"/>'s parent as WSL 2
    /// mounts one - <c>D:\work</c> - so the Windows machine names the tree <c>D:\work</c> and the tree's own name below it.
    /// </summary>
    private static MountsListing DriveHolding(IFileSystem inner, string tree)
        => new(inner, $"70 25 0:70 / {Path.GetDirectoryName(tree)!.Replace(" ", "\\040", StringComparison.Ordinal)} rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\work;uid=1000\n");

    /// <summary>This process, named otherwise than the machine it runs on is: as a WSL distribution its configuration names.</summary>
    private sealed class NamedOtherwise(IProcessIdentity real, string name) : IProcessIdentity
    {
        public int CurrentId => real.CurrentId;

        public string CurrentMachine => name;

        public string CurrentSystem => real.CurrentSystem;

        public string? Current => real.Current;

        public bool IsAlive(int processId, string? stamp) => real.IsAlive(processId, stamp);

        public string? StampOf(int processId) => real.StampOf(processId);

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => real.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => real.IsSame(processId, stamp);
    }

    /// <summary>
    /// The real file system, except that what is mounted reads as <paramref name="mounts"/> - denied where it is
    /// <see langword="null"/> - with no interop entry of WSL's, and WSL's state directory there only where
    /// <paramref name="stateDirectory"/> says: a WSL distribution's, as it lists its drives, or any other system's.
    /// </summary>
    private sealed class MountsListing(IFileSystem inner, string? mounts, bool stateDirectory = false) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => path == WindowsDriveMounts.MountsFile ? Reading(mounts ?? throw new UnauthorizedAccessException("Access to the path is denied."))
                : base.OpenRead(path);

        public override bool FileExists(string path)
            => path is not (WslKernel.InteropMarker or WslKernel.LateInteropMarker) && base.FileExists(path);

        public override bool DirectoryExists(string path)
            => path == WslKernel.StateDirectory ? stateDirectory : base.DirectoryExists(path);
    }

    /// <summary>
    /// The sync command, while a run works in a host's copy it would write - its legs building there, the tree held shared -
    /// is refused at once, as that run's own legs would be (13), naming the run that holds it, and writes nothing: no copy
    /// is made; its dry run alike, as the sync would exit. Once the run lets the copy go, the same sync writes it, and gives
    /// its own hold back as it ends, so the next one writes it too.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSyncCommand_WhileARunWorksInTheCopy_IsRefusedNamingTheRun_AndWritesNothing(bool dryRun)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var (service, loader) = OneHostSync(harness, temp, copy);
        var context = await loader.LoadAsync(temp.Path, cancellationToken);
        var hostCopy = HostCopies.Of(context, HostId.Ssh("pi"), context.Layout.RepositoryRoot, harness.Platform.PathComparison);

        try
        {
            var run = await harness.RunLock.TryAcquireAsync(
                context.Layout,
                DssHarness.Core.Runs.PlacedLeg.BuildLock(HostId.Ssh("pi"), hostCopy, "debug", RunId.New(), "test"),
                cancellationToken);
            var holder = harness.RunLock.HeldBy(context.Layout, LegCopies.Whole(hostCopy, SyncService.CommandName, HostId.Ssh("pi")));

            Assert.NotNull(run.Handle);

            await using (HeldLock.Of(run))
            {
                var refused = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(DryRun: dryRun), [], cancellationToken);

                Assert.NotNull(holder);
                Assert.Equal(
                    (HarnessExit.Refused, $"A sync writes a host's copy only while no run works in it and no other sync writes it: {holder} Nothing was changed."),
                    (refused.ExitCode, refused.Message));
                Assert.False(Directory.Exists(copy));
            }

            Assert.Equal(HarnessExit.Success, (await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken)).ExitCode);
            Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")));
            Assert.Equal(HarnessExit.Success, (await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken)).ExitCode);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The sync command of two hosts, a run working in one's copy, whose take of the copies leaves the claim it was decided
    /// under, is still refused (13) naming that run, the claim said beside it, gone since: nothing is written, and the copy it
    /// did take is given back, which removed it. Red where what is met once the lock file is let go is raised over a take a run refused (RunLock.Take), or
    /// where each host's copy is asked in a take of its own (SyncService.HoldCopiesAsync), the second's claim then raised over
    /// the first's refusal: the command ended 16 for the claim alone.
    /// </summary>
    /// <param name="first">Whether the copy the run works in is the first of the two.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSyncCommand_WhileARunWorksInOneOfItsCopies_WhoseTakeLeavesItsClaim_IsStillRefusedNamingTheRun(bool first)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copies = new[] { SyncKit.CopyPath(temp), SyncKit.CopyPath(temp) };
        var claims = 0;

        // The take that is refused leaves the first claim let go, the repository's lock file's; what it took is given back under
        // the next, which goes. A hold on a host's copy is kept in this machine's record of them too, under a claim of its own,
        // so the take and the give-back make two each.
        var files = new SystemsClaimTests.Unremoved(harness.FileSystem) { Leaves = () => ++claims == 1 };
        var (service, loader) = OneHostSync(harness, temp, copies[0], second: copies[1], runLock: new RunLock(files, harness.Output, harness.Identity, harness.HostCopyRecord));
        var context = await loader.LoadAsync(temp.Path, cancellationToken);
        var host = HostId.Ssh(first ? "pi" : "pj");
        var hostCopy = HostCopies.Of(context, host, context.Layout.RepositoryRoot, harness.Platform.PathComparison);

        try
        {
            await using var run = HeldLock.Of(await harness.RunLock.TryAcquireAsync(
                context.Layout,
                DssHarness.Core.Runs.PlacedLeg.BuildLock(host, hostCopy, "debug", RunId.New(), "test"),
                cancellationToken));
            var holder = harness.RunLock.HeldBy(context.Layout, LegCopies.Whole(hostCopy, SyncService.CommandName, host));

            var refused = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

            Assert.NotNull(holder);
            Assert.Equal(
                (HarnessExit.Refused,
                    $"A sync writes a host's copy only while no run works in it and no other sync writes it: {holder} Nothing was changed. "
                        + $"Then, met beside it: {SystemsClaimTests.GoneSinceSaid(context.Layout.LockFile)}"),
                (refused.ExitCode, refused.Message));
            Assert.Equal((4, false, false), (claims, Directory.Exists(copies[0]), Directory.Exists(copies[1])));
            Assert.Equal(run.Entry.Holder.RunId, Assert.Single(harness.RunLock.Read(context.Layout)).Holder.RunId);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copies[0]);
            SyncKit.DeleteIfPresent(copies[1]);
        }
    }

    /// <summary>
    /// A run of the other system of this machine - a WSL distribution's, its holder named as Windows is named, its process
    /// none this system's table holds - holding a host's copy refuses a sync of that copy from this system (13), naming the
    /// run and that its system cannot be asked from here, and nothing is written: a holder is told by the system it runs
    /// on, never by the machine's name, so it is never read as a process of this system that has ended.
    /// </summary>
    [Fact]
    public async Task ARunOfTheOtherSystemHoldingACopy_RefusesASyncNamingIt_ThoughNoProcessOfThisSystemIsIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        var (service, loader) = OneHostSync(harness, temp, copy);
        var context = await loader.LoadAsync(temp.Path, cancellationToken);
        var hostCopy = HostCopies.Of(context, HostId.Ssh("pi"), context.Layout.RepositoryRoot, harness.Platform.PathComparison);
        var otherSystem = new RunLock(harness.FileSystem, harness.Output, new OtherSystem(harness.Identity, "the-other-systems-machine-id"), harness.HostCopyRecord);

        try
        {
            var run = await otherSystem.TryAcquireAsync(
                context.Layout,
                DssHarness.Core.Runs.PlacedLeg.BuildLock(HostId.Ssh("pi"), hostCopy, "debug", RunId.New(), "test"),
                cancellationToken);

            Assert.NotNull(run.Handle);

            await using (HeldLock.Of(run))
            {
                var holder = harness.RunLock.HeldBy(context.Layout, LegCopies.Whole(hostCopy, SyncService.CommandName, HostId.Ssh("pi")));
                var refused = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

                Assert.NotNull(holder);
                // A sync has no --force-lock: told each file the hold is kept in, to remove once that run has ended, never an option
                // it lacks - this machine's record of the holds on hosts' copies and the lock file, as removing one leaves it held.
                const string Removing = "may be removed: removing it forgets every hold it records, so remove it only once no run of either system is using it";
                Assert.EndsWith(
                    " (that system - Windows, or a WSL distribution of it - cannot be asked from this one whether it still runs; once it has "
                        + $"ended, '{Path.GetFullPath(harness.HostCopyRecord())}' {Removing}, and '{Path.GetFullPath(context.Layout.LockFile)}' {Removing}).",
                    holder,
                    StringComparison.Ordinal);
                Assert.Equal(
                    (HarnessExit.Refused, $"A sync writes a host's copy only while no run works in it and no other sync writes it: {holder} Nothing was changed."),
                    (refused.ExitCode, refused.Message));
                Assert.False(Directory.Exists(copy));
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The holds on hosts' copies, asked for from a WSL distribution, are the record the Windows machine it runs on keeps -
    /// in that user's own directory there, named by that machine's identifier - reached through the distribution's mount of
    /// its drive: one file for Windows and its WSL. A Windows machine that cannot be asked, or keeps that directory on no
    /// drive the distribution mounts, leaves it nowhere to be kept, saying why, never a record of the distribution's alone.
    /// A distribution is told WSL's by WSL's own marks: one mounting its Windows machine's drives by virtiofs alone, whose
    /// places the table never says, is refused so too, as is one whose mounts cannot be read where WSL's state directory
    /// tells it; a system with no such mark - a container on WSL's kernel among them - keeps its own record, whatever share
    /// of a Windows machine it mounts.
    /// </summary>
    [Fact]
    public void TheHoldsOnHostsCopies_FromWsl_AreTheRecordItsWindowsMachineKeeps_ThroughTheMountOfItsDrive()
    {
        var harness = new HarnessFactory();
        var mounts = new MountsListing(harness.FileSystem, "70 25 0:70 / /mnt/c rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\;uid=1000\n");

        // Only Linux runs in a distribution, so this system is said to be one, whatever runs the row.
        var linux = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
        linux.Current.Returns(DssHarness.Core.Platform.PlatformId.Linux);
        linux.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity("a-linux-machine", null));

        TreeMachines Machines(WindowsHostTold told) => new(linux, mounts, new SyncKit.WindowsHostSaying(told), new SyncKit.WslSaying(), WindowsDouble.Disks());

        Assert.Equal(
            "/mnt/c/Users/José/AppData/Local/dssharness/host-copy-locks-4c4c4544-0042.json",
            Machines(new WindowsHostTold("4c4c4544-0042", @"C:\Users\José\AppData\Local\dssharness", null)).HostCopyHolds(harness.Output));
        Assert.Equal(
            "the Windows machine this WSL distribution runs on keeps it, and WSL's interop could not start powershell.exe: not found",
            Assert.Throws<DirectoryNotFoundException>(() => Machines(new WindowsHostTold(null, null, "WSL's interop could not start powershell.exe: not found")).HostCopyHolds(harness.Output)).Message);
        Assert.Equal(
            @"the Windows machine this WSL distribution runs on keeps it at 'D:\state\host-copy-locks-4c4c4544-0042.json', on no drive the distribution mounts",
            Assert.Throws<DirectoryNotFoundException>(() => Machines(new WindowsHostTold("4c4c4544-0042", @"D:\state", null)).HostCopyHolds(harness.Output)).Message);

        var told = new SyncKit.WindowsHostSaying(new WindowsHostTold("4c4c4544-0042", @"C:\Users\José\AppData\Local\dssharness", null));

        Assert.Equal(
            @"the Windows machine this WSL distribution runs on keeps it at 'C:\Users\José\AppData\Local\dssharness\host-copy-locks-4c4c4544-0042.json', on no drive the distribution mounts",
            Assert.Throws<DirectoryNotFoundException>(
                () => new TreeMachines(linux, new MountsListing(harness.FileSystem, "80 25 0:80 / /mnt/c rw,relatime - virtiofs drvfsC rw\n"), told, new SyncKit.WslSaying(), WindowsDouble.Disks())
                    .HostCopyHolds(harness.Output)).Message);
        Assert.Equal(
            "the Windows machine this WSL distribution runs on keeps it, and what is mounted here could not be read from '/proc/self/mountinfo': Access to the path is denied",
            Assert.Throws<DirectoryNotFoundException>(
                () => new TreeMachines(linux, new MountsListing(harness.FileSystem, null, stateDirectory: true), told, new SyncKit.WslSaying(), WindowsDouble.Disks()).HostCopyHolds(harness.Output)).Message);

        var own = Path.Combine(DssHarness.Core.Platform.UserState.Directory, "host-copy-locks-a-linux-machine.json");

        Assert.Equal(
            (own, own),
            (new TreeMachines(linux, new MountsListing(harness.FileSystem, "90 25 0:90 / /mnt/nas rw,relatime - cifs //nas/share rw\n"), told, new SyncKit.WslSaying(), WindowsDouble.Disks())
                    .HostCopyHolds(harness.Output),
                new TreeMachines(linux, new MountsListing(harness.FileSystem, null), told, new SyncKit.WslSaying(), WindowsDouble.Disks()).HostCopyHolds(harness.Output)));
    }

    /// <summary>
    /// A Windows machine whose MachineGuid cannot be read is refused its record of holds on hosts' copies (13), saying why,
    /// as its WSL is where it cannot ask that machine - never given a record named by the machine's name, which its WSL, naming
    /// it by the identifier, would never find - and its trees are recorded as its own with why, so a copy another machine
    /// marked is refused them saying it. A system no other reads keeps its records by whatever told it, its name among them.
    /// </summary>
    [Fact]
    public async Task AWindowsWhoseMachineGuidCannotBeRead_IsRefusedItsRecordOfHolds_AndItsTreesMachineIsUntold()
    {
        var harness = new HarnessFactory();
        const string byName = @"the registry holds no MachineGuid under HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography";
        TreeMachines Machines(DssHarness.Core.Platform.PlatformId system)
        {
            var platform = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
            platform.Current.Returns(system);
            platform.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity("THE-PC", byName));
            return new TreeMachines(platform, new MountsListing(harness.FileSystem, string.Empty), new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), new SyncKit.WslSaying(), WindowsDouble.Disks());
        }

        var windows = Machines(DssHarness.Core.Platform.PlatformId.Windows);
        const string why = $"its MachineGuid cannot be read: {byName}";

        Assert.Equal(
            $"it is named by this Windows machine's identifier, as its WSL names it, and {why}",
            Assert.Throws<DirectoryNotFoundException>(() => windows.HostCopyHolds(harness.Output)).Message);

        using var temp = new TempDirectory();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, () => windows.HostCopyHolds(harness.Output));
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryAcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" },
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Equal(
            $"This machine's record of the holds on hosts' copies has nowhere to be kept: it is named by this Windows machine's identifier, as its WSL names it, and {why}. "
                + "Until it can be, one run cannot be told from another.",
            refusal.Message);
        Assert.Equal(
            new TreeOfMachine(new CopiedFrom(@"D:\work\repo", "THE-PC", null), why),
            await windows.OfAsync(@"D:\work\repo", TestContext.Current.CancellationToken));

        // Read by no other system, a Linux system keeps them by its name, said so.
        var linux = Machines(DssHarness.Core.Platform.PlatformId.Linux);

        Assert.Equal(
            Path.Combine(DssHarness.Core.Platform.UserState.Directory, "host-copy-locks-THE-PC.json"),
            linux.HostCopyHolds(harness.Output));
        Assert.Equal(
            new TreeOfMachine(new CopiedFrom("/work/repo", "THE-PC", null), null),
            await linux.OfAsync("/work/repo", TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// This system's own record of holds on hosts' copies is named once for the process, by every arm that keeps a hold there -
    /// the record of holds off WSL, and the own record a place of a copy on a distribution's own files is held in - so a
    /// machine told only by its name says so once, however many holds and asks name the record. Red where each hold or ask
    /// names it again (TreeMachines.HostCopyHolds, TreeMachines.PlaceOf), saying the machine's name once a write.
    /// </summary>
    /// <param name="wsl">Whether this system is a WSL distribution.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThisSystemsOwnRecordOfHolds_IsNamedOnce_SoAMachineToldByItsNameIsSaidOnce(bool wsl)
    {
        Assert.SkipWhen(wsl && OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        var harness = new HarnessFactory();
        var linux = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
        linux.Current.Returns(DssHarness.Core.Platform.PlatformId.Linux);
        linux.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity("build-box", "neither /etc/machine-id nor /var/lib/dbus/machine-id holds one"));
        var mounts = new MountsListing(harness.FileSystem, wsl ? "70 25 0:70 / /mnt/c rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\;uid=1000\n" : string.Empty);
        var machines = new TreeMachines(linux, mounts, new SyncKit.WindowsHostSaying(new WindowsHostTold("4c4c4544-0042", @"C:\Users\u\AppData\Local\dssharness", null)), new SyncKit.WslSaying(), WindowsDouble.Disks());
        var own = Path.Combine(DssHarness.Core.Platform.UserState.Directory, "host-copy-locks-build-box.json");

        var named = Enumerable.Range(0, 3).Select(_ => machines.PlaceOf("/home/u/app-copy", harness.Output).Record).ToList();

        if (!wsl)
        {
            named.Add(machines.HostCopyHolds(harness.Output));
        }

        Assert.All(named, record => Assert.Equal(own, record));
        Assert.Single(
            harness.StandardOutput.ToString().Split('\n'),
            line => line.Contains("This machine's holds on hosts' copies are recorded under its name, 'build-box'", StringComparison.Ordinal));
    }

    /// <summary>
    /// The place of a host's copy kept on this machine, asked for from a WSL distribution, is held in the record of the system
    /// whose files the copy lies on, spelt as that system spells it: a copy in the mount of a Windows drive in the record its
    /// Windows machine keeps, as <c>C:\work\app-copy</c>, so Windows's own hold of it meets the distribution's; a copy on the
    /// distribution's own files in the distribution's own record. A distribution whose mounts cannot be read, or do not say what
    /// the one holding the copy mounts, cannot tell which system's files a copy lies on, and says so. Red as well where one reached through a link is recorded as asked.
    /// </summary>
    [Fact]
    public void ThePlaceOfAHostsCopy_FromWsl_IsHeldInTheRecordOfTheSystemWhoseFilesItLiesOn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        var harness = new HarnessFactory();
        var linux = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
        linux.Current.Returns(DssHarness.Core.Platform.PlatformId.Linux);
        linux.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity("a-linux-machine", null));
        var told = new SyncKit.WindowsHostSaying(new WindowsHostTold("4c4c4544-0042", @"C:\Users\u\AppData\Local\dssharness", null));
        var machines = new TreeMachines(
            linux,
            new LeadsTo(
                new MountsListing(harness.FileSystem, "70 25 0:70 / /mnt/c rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\;uid=1000\n"),
                "/home/u/link/app-copy",
                "/home/u/work/app-copy"),
            told,
            new SyncKit.WslSaying(), WindowsDouble.Disks());

        var windows = machines.PlaceOf("/mnt/c/work/app-copy", harness.Output);
        var own = machines.PlaceOf("/home/u/app-copy", harness.Output);

        // A copy reached through a link there is recorded where it leads, as Windows, asking the distribution, names it.
        Assert.Equal("/home/u/work/app-copy", machines.PlaceOf("/home/u/link/app-copy", harness.Output).There("/home/u/link/app-copy"));

        Assert.Equal(
            ("/mnt/c/Users/u/AppData/Local/dssharness/host-copy-locks-4c4c4544-0042.json", @"C:\work\app-copy", "/mnt/c/work/app-copy"),
            (windows.Record, windows.There("/mnt/c/work/app-copy"), windows.Here(@"C:\work\app-copy")));
        Assert.Equal(
            (Path.Combine(DssHarness.Core.Platform.UserState.Directory, "host-copy-locks-a-linux-machine.json"), "/home/u/app-copy", "/home/u/app-copy"),
            (own.Record, own.There("/home/u/app-copy"), own.Here("/home/u/app-copy")));
        Assert.Equal(
            "which system's files it lies on cannot be told: what is mounted here could not be read from '/proc/self/mountinfo': Access to the path is denied",
            Assert.Throws<DirectoryNotFoundException>(
                () => new TreeMachines(linux, new MountsListing(harness.FileSystem, null, stateDirectory: true), told, new SyncKit.WslSaying(), WindowsDouble.Disks())
                    .PlaceOf("/home/u/app-copy", harness.Output)).Message);

        // A mount of that machine's whose place the table does not say: a copy in it, named there or through a link into it, is
        // untold, and one beside it is the distribution's own still.
        var virtio = new TreeMachines(
            linux,
            new LeadsTo(
                new MountsListing(harness.FileSystem, "20 1 8:32 / / rw - ext4 /dev/sdc rw\n80 25 0:80 / /mnt/d rw - virtiofs drvfsD rw\n"),
                "/home/u/drive/app-copy",
                "/mnt/d/work/app-copy"),
            told,
            new SyncKit.WslSaying(), WindowsDouble.Disks());

        Assert.All(
            ["/mnt/d/work/app-copy", "/home/u/drive/app-copy"],
            copy => Assert.Equal(
                "which system's files it lies on cannot be told: '/mnt/d' mounts that machine's files as virtiofs from 'drvfsD', and the table does not say which place of that machine it mounts",
                Assert.Throws<DirectoryNotFoundException>(() => virtio.PlaceOf(copy, harness.Output)).Message));
        Assert.Equal(own.Record, virtio.PlaceOf("/home/u/app-copy", harness.Output).Record);
    }

    /// <summary>
    /// The place of a host's copy kept on this machine, asked for from Windows where the copy lies in a WSL distribution's
    /// files (<c>\\wsl$</c>, <c>\\wsl.localhost</c>), is held in the record that distribution keeps - asked through
    /// <c>wsl.exe</c> where its user's records live and which machine it is - spelt as the distribution spells it, so the
    /// distribution's own hold of it meets Windows's, both ways; a copy on Windows's own files in Windows's own record.
    /// </summary>
    [Fact]
    public async Task ThePlaceOfAHostsCopy_FromWindows_InAWslDistributionsFiles_IsHeldInTheDistributionsRecord_AsItSpellsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
        platform.Current.Returns(DssHarness.Core.Platform.PlatformId.Windows);
        platform.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity("4c4c4544-0042", null));
        var wsl = new SyncKit.WslSaying(("Ubuntu", new WslHostTold("0f1e2d3c4b5a69788796a5b4c3d2e1f0", "/home/u/.local/share/dssharness", null)));
        var machines = new TreeMachines(platform, new FollowsNoLink(new MountsListing(harness.FileSystem, string.Empty)), new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), wsl, WindowsDouble.Disks());
        const string copy = @"\\wsl.localhost\Ubuntu\home\u\app-copy";

        var distribution = machines.PlaceOf(copy, harness.Output);
        var own = machines.PlaceOf(@"D:\work\app-copy", harness.Output);

        Assert.Equal(
            (@"\\wsl.localhost\Ubuntu\home\u\.local\share\dssharness\host-copy-locks-0f1e2d3c4b5a69788796a5b4c3d2e1f0.json", "/home/u/app-copy", copy),
            (distribution.Record, distribution.There(copy), distribution.Here("/home/u/app-copy")));
        Assert.Equal(
            (Path.Combine(DssHarness.Core.Platform.UserState.Directory, "host-copy-locks-4c4c4544-0042.json"), @"D:\work\app-copy"),
            (own.Record, own.There(@"D:\work\app-copy")));
        Assert.Equal(new[] { "Ubuntu" }, wsl.Asked);

        // Both systems' locks over the one record the distribution keeps, here a file of the test's own.
        var record = temp.Combine("host-copy-locks-0f1e2d3c4b5a69788796a5b4c3d2e1f0.json");
        var fromWindows = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, _ => distribution with { Record = record });
        var fromWsl = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, _ => PlaceRecord.Own(record));
        var token = TestContext.Current.CancellationToken;

        await using (var held = HeldLock.Of(await fromWindows.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, token)))
        {
            Assert.Equal("/home/u/app-copy", held.Entry.Tree);
            Assert.NotNull(fromWsl.PlaceHeldBy(Core.Legs.LegCopies.Whole("/home/u/app-copy", RunLock.RemovalCommand)));
        }

        await using (var held = HeldLock.Of(await fromWsl.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole("/home/u/app-copy", RunLock.RemovalCommand), static said => said, token)))
        {
            var met = await fromWindows.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, token);

            Assert.Equal((false, copy), (met.Taken, met.Holder?.Tree));
            Assert.Contains(copy, met.HeldBy, StringComparison.Ordinal);
            Assert.Equal(
                new[] { fromWindows.PlaceHeldBy(Core.Legs.LegCopies.Whole(copy, "sync")), null },
                fromWindows.PlacesHeldBy([Core.Legs.LegCopies.Whole(copy, "sync"), Core.Legs.LegCopies.Whole(@"\\wsl.localhost\Ubuntu\home\u\other-copy", "sync")])
                    .Select(held => held?.Said));
        }
    }

    /// <summary>
    /// The place of a host's copy reached through a link - a junction on Windows - is recorded where it leads, never as asked:
    /// the machine's other system, which reads the record and cannot follow this one's links, asks for the copy where it is,
    /// whatever case it spells it in, and meets the hold; and this one asking through the link meets the other's, said by the
    /// name it asked by. The hold stands on the copy it was taken on though the link is led elsewhere meanwhile, and is given
    /// back from there. Red where a place is recorded as asked (TreeMachines.PlaceOf).
    /// </summary>
    [Fact]
    public async Task ThePlaceOfAHostsCopyReachedThroughALink_IsHeldWhereItLeads_SoTheOtherSystemMeetsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var machines = new TreeMachines(harness.Platform, new MountsListing(harness.FileSystem, string.Empty), new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), new SyncKit.WslSaying(), WindowsDouble.Disks());
        var work = Directory.CreateDirectory(temp.Combine("work")).FullName;
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var link = temp.Combine("link");
        TestLinks.DirectoryLink(link, work);

        var asked = Path.Combine(link, "app-copy");
        var real = Core.FileSystem.PathContainment.PlaceOf(harness.FileSystem, Path.Combine(work, "app-copy"));
        var record = temp.Combine("host-copy-locks.json");
        var here = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, tree => machines.PlaceOf(tree, harness.Output) with { Record = record });
        var other = new RunLock(new FollowsNoLink(harness.FileSystem), harness.Output, harness.Identity, harness.HostCopyRecord, _ => PlaceRecord.Own(record));

        await using (var held = HeldLock.Of(await here.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(asked, "sync"), static said => said, token)))
        {
            Assert.Equal(real, held.Entry.Tree);

            // As the other system asks: the copy where it is, the drive's letter in the other case.
            var otherwise = char.IsLower(real[0]) ? char.ToUpperInvariant(real[0]) + real[1..] : char.ToLowerInvariant(real[0]) + real[1..];

            Assert.NotNull(other.PlaceHeldBy(Core.Legs.LegCopies.Whole(otherwise, RunLock.RemovalCommand)));
            Assert.Contains($"'{asked}'", here.PlaceHeldBy(Core.Legs.LegCopies.Whole(asked, RunLock.RemovalCommand)), StringComparison.Ordinal);

            Directory.Delete(link);
            TestLinks.DirectoryLink(link, elsewhere);

            Assert.NotNull(other.PlaceHeldBy(Core.Legs.LegCopies.Whole(real, RunLock.RemovalCommand)));
            Assert.Null(here.PlaceHeldBy(Core.Legs.LegCopies.Whole(asked, RunLock.RemovalCommand)));
        }

        Assert.Null(other.PlaceHeldBy(Core.Legs.LegCopies.Whole(real, RunLock.RemovalCommand)));
        Directory.Delete(link);
        TestLinks.DirectoryLink(link, work);

        await using (HeldLock.Of(await other.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(real, RunLock.RemovalCommand), static said => said, token)))
        {
            var met = await here.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(asked, "sync"), static said => said, token);

            Assert.Equal((false, asked), (met.Taken, met.Holder?.Tree));
        }
    }

    /// <summary>
    /// The place of a host's copy Windows reaches in a WSL distribution's files through a link of the distribution is held where
    /// the distribution says it leads, so the distribution's own hold of it, recorded there, meets Windows's; one a link of the
    /// distribution leads back to a Windows drive is held in Windows's own record, as the distribution holds it. Red where
    /// Windows spells it as the share does (TreeMachines.PlaceOf).
    /// </summary>
    [Fact]
    public async Task ThePlaceOfAHostsCopy_FromWindows_ThroughALinkInAWslDistribution_IsHeldWhereTheDistributionSaysItLeads()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var wsl = new SyncKit.WslSaying(("Ubuntu", new WslHostTold("0f1e2d3c4b5a69788796a5b4c3d2e1f0", "/home/u/.local/share/dssharness", null)))
        {
            Led =
            {
                ["/home/u/link/app-copy"] = new WslPlaceTold("/home/u/work/app-copy", null, null),
                ["/home/u/drive/app-copy"] = new WslPlaceTold("/mnt/q/work/app-copy", @"Q:\work\app-copy", null),
            },
        };
        var machines = new TreeMachines(WindowsNamed("4c4c4544-0042"), new FollowsNoLink(new MountsListing(harness.FileSystem, string.Empty)), new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), wsl, WindowsDouble.Disks());
        const string copy = @"\\wsl$\Ubuntu\home\u\link\app-copy";
        const string onDrive = @"\\wsl$\Ubuntu\home\u\drive\app-copy";

        var linked = machines.PlaceOf(copy, harness.Output);
        var drive = machines.PlaceOf(onDrive, harness.Output);

        Assert.Equal(
            (@"\\wsl$\Ubuntu\home\u\.local\share\dssharness\host-copy-locks-0f1e2d3c4b5a69788796a5b4c3d2e1f0.json", "/home/u/work/app-copy", @"\\wsl$\Ubuntu\home\u\work\app-copy"),
            (linked.Record, linked.There(copy), linked.Here("/home/u/work/app-copy")));
        Assert.Equal(
            (Path.Combine(DssHarness.Core.Platform.UserState.Directory, "host-copy-locks-4c4c4544-0042.json"), @"Q:\work\app-copy"),
            (drive.Record, drive.There(onDrive)));

        var record = temp.Combine("host-copy-locks.json");
        var fromWindows = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, _ => linked with { Record = record });
        var fromWsl = new RunLock(new FollowsNoLink(harness.FileSystem), harness.Output, harness.Identity, harness.HostCopyRecord, _ => PlaceRecord.Own(record));

        await using (HeldLock.Of(await fromWsl.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole("/home/u/work/app-copy", RunLock.RemovalCommand), static said => said, token)))
        {
            var met = await fromWindows.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, token);

            Assert.Equal((false, copy), (met.Taken, met.Holder?.Tree));
        }
    }

    /// <summary>
    /// A copy Windows reaches through a link of its own into a WSL distribution's files lies on the distribution's files, so its
    /// place is held in the record that distribution keeps, as one named through the share is. Red where whose files a copy lies
    /// on is told by its spelling alone (TreeMachines.PlaceOf).
    /// </summary>
    [Fact]
    public void ThePlaceOfAHostsCopy_ThroughAWindowsLinkIntoAWslDistribution_IsHeldInTheDistributionsRecord()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a whole path from a drive's letter.");
        var harness = new HarnessFactory();
        const string copy = @"Q:\link\app-copy";
        const string share = @"\\wsl$\Ubuntu\home\u\app-copy";
        var wsl = new SyncKit.WslSaying(("Ubuntu", new WslHostTold("0f1e2d3c4b5a69788796a5b4c3d2e1f0", "/home/u/.local/share/dssharness", null)));
        var machines = new TreeMachines(WindowsNamed("4c4c4544-0042"), new LeadsTo(new MountsListing(harness.FileSystem, string.Empty), copy, share), new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), wsl, WindowsDouble.Disks());

        var placed = machines.PlaceOf(copy, harness.Output);

        Assert.Equal(
            (@"\\wsl$\Ubuntu\home\u\.local\share\dssharness\host-copy-locks-0f1e2d3c4b5a69788796a5b4c3d2e1f0.json", "/home/u/app-copy", share),
            (placed.Record, placed.There(copy), placed.Here("/home/u/app-copy")));
    }

    /// <summary>
    /// Where a place of a WSL distribution leads is asked of the distribution with argument lists and no shell: the nearest
    /// place on its way that <c>readlink -f</c> answers, and the names after it that are not there yet as they are spelt; whether
    /// that is on a Windows drive by the distribution's table of mounts, read once for the process. One that answers for no
    /// place, or whose mounts cannot be read or do not say what the one holding the place mounts, tells why instead.
    /// </summary>
    [Fact]
    public async Task AWslDistribution_TellsWhereAPlaceLeads_OnItsOwnFilesOrOnWindows_OrWhyNot()
    {
        var token = TestContext.Current.CancellationToken;
        var commands = new ScriptedHostCommands((_, command) => (command.Program, string.Join(' ', command.Arguments)) switch
        {
            ("readlink", "-f -- /home/u/link") => HostResults.Ok("/home/u/work\n"),
            ("readlink", "-f -- /home/u/drive/app") => HostResults.Ok("/mnt/c/work/app\n"),
            ("readlink", "-f -- /") => HostResults.Ok("/\n"),
            ("readlink", "-f -- /home/u/virtio/app") => HostResults.Ok("/mnt/d/work/app\n"),
            ("cat", "-- /proc/self/mountinfo") => HostResults.Ok(
                "70 25 0:70 / /mnt/c rw,noatime - 9p drvfs rw,aname=drvfs;path=C:\\;uid=1000\n80 25 0:80 / /mnt/d rw - virtiofs drvfsD rw\n"),
            ("test", "-x /home/u/work" or "! -L /home/u/work/new" or "! -e /home/u/work/new") => HostResults.Ok(string.Empty),
            ("test", "-x /" or "! -L /srv" or "! -e /srv") => HostResults.Ok(string.Empty),
            _ => HostResults.Failed(1, string.Empty),
        });
        var host = new WslHost(commands);

        Assert.Equal(new WslPlaceTold("/home/u/work/new/app copy", null, null), await host.PlaceAsync("Ubuntu", "/home/u/link/new/app copy", token));
        Assert.Equal(
            new[]
            {
                "readlink -f -- /home/u/link/new/app copy", "readlink -f -- /home/u/link/new", "readlink -f -- /home/u/link",
                "test -x /home/u/work", "test ! -L /home/u/work/new", "test ! -e /home/u/work/new", "cat -- /proc/self/mountinfo",
            },
            commands.Calls.Select(call => $"{call.Command.Program} {string.Join(' ', call.Command.Arguments)}"));
        Assert.Equal(new WslPlaceTold("/mnt/c/work/app", @"C:\work\app", null), await host.PlaceAsync("ubuntu", "/home/u/drive/app", token));
        Assert.Equal(new WslPlaceTold("/srv/app", null, null), await host.PlaceAsync("Ubuntu", "/srv/app", token));
        Assert.Equal(new WslPlaceTold("/", null, null), await host.PlaceAsync("Ubuntu", "/", token));
        Assert.Equal(
            new WslPlaceTold(
                null,
                null,
                "the WSL distribution 'Ubuntu', asked through wsl.exe, told nothing of whether '/mnt/d/work/app' is on Windows' own files: "
                + "'/mnt/d' mounts that machine's files as virtiofs from 'drvfsD', and the table does not say which place of that machine it mounts"),
            await host.PlaceAsync("Ubuntu", "/home/u/virtio/app", token));
        Assert.Single(commands.Calls, call => call.Command.Program == "cat");

        var gone = await new WslHost(new ScriptedHostCommands((_, _) => HostResults.Failed(1, "There is no distribution with the supplied name."))).PlaceAsync("Ubuntu", "/srv/app", token);
        var unlisted = await new WslHost(new ScriptedHostCommands((_, command) => command.Program == "readlink" ? HostResults.Ok("/srv/app\n") : HostResults.Failed(1, "denied")))
            .PlaceAsync("Ubuntu", "/srv/app", token);

        Assert.Equal((null, null), (gone.Place, unlisted.Place));
        Assert.StartsWith("the WSL distribution 'Ubuntu', asked through wsl.exe, told nothing of where '/srv/app' leads", gone.Why, StringComparison.Ordinal);
        Assert.StartsWith(
            "the WSL distribution 'Ubuntu', asked through wsl.exe, told nothing of what is mounted there, so not whether '/srv/app' is on Windows' own files",
            unlisted.Why,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A place of a WSL distribution <c>readlink -f</c> does not answer is told by its spelling only where the first name it
    /// was not answered with is shown missing - in a directory that can be passed, or below one not there itself. A link that
    /// leads round or into nothing, a directory that cannot be passed, a name that is there after all and a <c>wsl.exe</c> that
    /// failed leave it untold, naming what is on the way: never held as it is spelt. Red where a failure of <c>readlink</c> is
    /// read as nothing there (WslHost.PlaceAsync).
    /// </summary>
    /// <param name="holds">The conditions <c>test</c> answers for, comma-separated; it answers for no other.</param>
    /// <param name="why">Why the place is untold; null where it is told as spelt.</param>
    [Theory]
    [InlineData("-x /home/u,! -L /home/u/way,! -e /home/u/way", null)]
    [InlineData("! -e /home/u", null)]
    [InlineData("-x /home/u,! -e /home/u/way", "'/home/u/way', on its way, could not be followed, and is not shown to be missing")]
    [InlineData("-x /home/u,! -L /home/u/way", "'/home/u/way', on its way, could not be followed, and is not shown to be missing")]
    [InlineData("! -L /home/u/way,! -e /home/u/way", "'/home/u', on its way, is not shown to be a directory that can be passed")]
    [InlineData("", "'/home/u', on its way, is not shown to be a directory that can be passed")]
    public async Task APlaceAWslDistributionDoesNotAnswer_IsSpeltOnlyWhereItIsShownMissing(string holds, string? why)
    {
        var shown = holds.Split(',');
        var host = new WslHost(new ScriptedHostCommands((_, command) => (command.Program, string.Join(' ', command.Arguments)) switch
        {
            ("readlink", "-f -- /home/u") => HostResults.Ok("/home/u\n"),
            ("cat", _) => HostResults.Ok("20 1 8:32 / / rw - ext4 /dev/sdc rw\n"),
            ("test", var condition) when shown.Contains(condition) => HostResults.Ok(string.Empty),
            _ => HostResults.Failed(1, string.Empty),
        }));

        Assert.Equal(
            why is null
                ? new WslPlaceTold("/home/u/way/app-copy", null, null)
                : new WslPlaceTold(null, null, $"the WSL distribution 'Ubuntu', asked through wsl.exe, told nothing of where '/home/u/way/app-copy' leads: {why}"),
            await host.PlaceAsync("Ubuntu", "/home/u/way/app-copy", TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A WSL distribution that does not answer in time where a place leads, or whether a name on its way is there, leaves the
    /// place untold: it is never told by the shorter place the distribution would answer for. Red where a timed-out ask is read
    /// as nothing there (WslHost.PlaceAsync).
    /// </summary>
    /// <param name="silent">The program and arguments that time out.</param>
    /// <param name="asked">How many programs are asked before it is told.</param>
    [Theory]
    [InlineData("readlink -f -- /home/u/way", 1)]
    [InlineData("test -x /home/u", 4)]
    [InlineData("test ! -L /home/u/way", 4)]
    [InlineData("test ! -e /home/u/way", 5)]
    public async Task APlaceAWslDistributionDoesNotAnswerForInTime_IsUntold_NeverTheShorterOne(string silent, int asked)
    {
        var commands = new ScriptedHostCommands((_, command) => $"{command.Program} {string.Join(' ', command.Arguments)}" switch
        {
            var line when line == silent => new ProcessResult(0, "/home/u\n", string.Empty, TimeSpan.FromSeconds(30), TimedOut: true),
            "readlink -f -- /home/u" => HostResults.Ok("/home/u\n"),
            "cat -- /proc/self/mountinfo" => HostResults.Ok("20 1 8:32 / / rw - ext4 /dev/sdc rw\n"),
            var line when line.StartsWith("test ", StringComparison.Ordinal) && line != "test ! -e /home/u" => HostResults.Ok(string.Empty),
            _ => HostResults.Failed(1, string.Empty),
        });

        var told = await new WslHost(commands).PlaceAsync("Ubuntu", "/home/u/way", TestContext.Current.CancellationToken);

        Assert.Equal((null, null), (told.Place, told.OnWindows));
        Assert.StartsWith("the WSL distribution 'Ubuntu', asked through wsl.exe, told nothing of where '/home/u/way' leads", told.Why, StringComparison.Ordinal);
        Assert.Equal(asked, commands.Calls.Count);
    }

    /// <summary>
    /// The place of a host's copy whose way passes a place the walk cannot see past, or leads round to itself, is refused (13)
    /// naming the copy, with nothing recorded - never held as it is spelt, which the machine's other system, holding the copy
    /// where it is, would not meet - by the hold and the question alike; the place it could not see past is carried on. Red
    /// where such a place is taken as spelt (TreeMachines.PlaceOf).
    /// </summary>
    /// <param name="round">Whether the way leads round, rather than past a place that cannot be seen.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePlaceOfAHostsCopyWhoseWayCannotBeWalked_IsRefusedNamingTheCopy_NeverHeldAsSpelt(bool round)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var copy = temp.Combine("way", "app-copy");
        var past = temp.Combine("way");
        Exception met = round ? new Core.FileSystem.NoPathException("its links lead round.") : new Core.FileSystem.UntoldPathException(copy, past, "cannot be looked in");
        var machines = new TreeMachines(
            harness.Platform, new CannotWalk(new MountsListing(harness.FileSystem, string.Empty), copy, met), new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), new SyncKit.WslSaying(), WindowsDouble.Disks());
        var record = temp.Combine("host-copy-locks.json");
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, tree => machines.PlaceOf(tree, harness.Output) with { Record = record });

        var refused = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, token));
        var asked = Assert.Throws<HarnessException>(() => runLock.PlaceHeldBy(Core.Legs.LegCopies.Whole(copy, "sync")));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith(
            $"The place of '{copy}' is held in the record of the system whose files it lies on, and which that is cannot be told: ",
            refused.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(" Nothing was changed; it can be held, and asked of, once that record can be named.", refused.Message, StringComparison.Ordinal);
        Assert.Equal((refused.ExitCode, refused.Message), (asked.ExitCode, asked.Message));
        Assert.Equal(round ? null : past, refused.Untold?.Place);
        Assert.False(File.Exists(record));
    }

    /// <summary>The disk where the way of one place cannot be walked.</summary>
    private sealed class CannotWalk(IFileSystem inner, string at, Exception met) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => path == at ? throw met : base.ResolveLinks(path);
    }

    /// <summary>A Windows machine told by <paramref name="machineId"/>.</summary>
    private static DssHarness.Core.Platform.IHostPlatform WindowsNamed(string machineId)
    {
        var platform = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
        platform.Current.Returns(DssHarness.Core.Platform.PlatformId.Windows);
        platform.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity(machineId, null));
        return platform;
    }

    /// <summary>The disk as the machine's other system sees a place recorded by this one: no link of it followed.</summary>
    private sealed class FollowsNoLink(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => path;
    }

    /// <summary>
    /// The disk where one place leads, through a link, to another, and every other where it is spelt: never walked on the
    /// disk of the machine the row runs on, whose own <c>/home</c> may be a link - macOS's is, to <c>/System/Volumes/Data/home</c>.
    /// </summary>
    private sealed class LeadsTo(IFileSystem inner, string from, string to) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => path == from ? to : path;
    }

    /// <summary>
    /// A copy and a tree spelt by a Windows drive letter that stands for another place are held and keyed as that place - a
    /// folder <c>subst</c> put the letter over, through another such letter among them, or a share it is mapped to, a WSL
    /// distribution's own files' - so what holds the place by either spelling meets the other's; a letter that is a disk, or a
    /// device of its own, or nothing, as it is spelt. One standing for what cannot be told is refused (13) by both, naming the
    /// letter, nothing recorded. Red where a letter is taken as spelt (TreeMachines.Led).
    /// </summary>
    [Fact]
    public async Task APlaceSpeltByADriveLetterStandingForAnother_IsHeldAndKeyedAsThatPlace_OrRefusedWhereItIsUntold()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a whole path from a drive's letter.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var letters = new WindowsDouble
        {
            Devices = new(StringComparer.OrdinalIgnoreCase)
            {
                ["D:"] = @"\Device\HarddiskVolume4",
                ["S:"] = @"\??\D:\work",
                ["T:"] = @"\??\S:\deep",
                ["U:"] = @"\Device\P9Rdr\;U:0000000000012345\wsl$\Ubuntu",
                ["R:"] = @"\Device\ImDisk0",
                ["V:"] = @"\??\Volume{6c8b3b2a-1111-4222-8333-944455556666}",
                ["X:"] = @"\??\Y:\a",
                ["Y:"] = @"\??\X:\b",
            },
        };
        var wsl = new SyncKit.WslSaying(("Ubuntu", new WslHostTold("0f1e2d3c4b5a69788796a5b4c3d2e1f0", "/home/u/.local/share/dssharness", null)));
        var disk = new FollowsNoLink(new MountsListing(harness.FileSystem, string.Empty));
        var machines = new TreeMachines(WindowsNamed("4c4c4544-0042"), disk, new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), wsl, letters);
        var record = temp.Combine("host-copy-locks.json");
        var runLock = new RunLock(
            harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, tree => machines.PlaceOf(tree, harness.Output) with { Record = record }, machines.Led);

        Assert.All(
            [(@"S:\app-copy", @"D:\work\app-copy"), (@"t:\app-copy", @"D:\work\deep\app-copy"), (@"D:\app-copy", @"D:\app-copy"), (@"R:\app-copy", @"R:\app-copy"), (@"Q:\app-copy", @"Q:\app-copy")],
            one => Assert.Equal((one.Item2, one.Item2), (machines.PlaceOf(one.Item1, harness.Output).There(one.Item1), runLock.Key("local", one.Item1))));
        Assert.Equal(
            (@"\\wsl$\Ubuntu\home\u\.local\share\dssharness\host-copy-locks-0f1e2d3c4b5a69788796a5b4c3d2e1f0.json", "/home/u/app-copy"),
            machines.PlaceOf(@"U:\home\u\app-copy", harness.Output) is var distribution ? (distribution.Record, distribution.There(@"U:\home\u\app-copy")) : default);

        await using (HeldLock.Of(await runLock.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(@"S:\app-copy", "sync"), static said => said, token)))
        {
            Assert.NotNull(runLock.PlaceHeldBy(Core.Legs.LegCopies.Whole(@"D:\work\app-copy", RunLock.RemovalCommand)));
        }

        File.Delete(record);

        foreach (var (letter, why) in new[]
        {
            ("V:", @"stands for '\??\Volume{6c8b3b2a-1111-4222-8333-944455556666}', which names no drive and no share"),
            ("X:", "stands for a drive letter that stands for it in turn"),
        })
        {
            var copy = letter + @"\app-copy";
            var refused = await Assert.ThrowsAsync<HarnessException>(() => runLock.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, token));
            var unkeyed = Assert.Throws<Core.FileSystem.UntoldPathException>(() => runLock.Key("local", copy));

            Assert.Equal((HarnessExit.Refused, letter), (refused.ExitCode, refused.Untold?.Place));
            Assert.Contains($"past '{letter}', which {why}", refused.Message, StringComparison.Ordinal);
            Assert.Equal((letter, why), (unkeyed.Place, unkeyed.Why));
        }

        Assert.False(File.Exists(record));
    }

    /// <summary>What the drive letters of one machine stand for, as its Windows reads them and tells them its WSL.</summary>
    private static WindowsDouble SharedLetters()
        => new()
        {
            Devices = new(StringComparer.OrdinalIgnoreCase)
            {
                ["C:"] = @"\Device\HarddiskVolume3",
                ["D:"] = @"\Device\HarddiskVolume4",
                ["E:"] = @"\Device\HarddiskVolume5",
                ["S:"] = @"\??\D:\work",
                ["T:"] = @"\??\S:\deep",
                ["Z:"] = @"\Device\LanmanRedirector\;Z:0000000000012345\server\share\team",
                ["N:"] = @"\??\D:\locked\mine",
                ["G:"] = @"\??\E:\work",
                ["M:"] = @"\??\D:\round",
                ["X:"] = @"\??\Y:\a",
                ["Y:"] = @"\??\X:\b",
            },
        };

    /// <summary>The disk as <paramref name="walked"/> says each place leads, any other as it is spelt; what it raises, raised.</summary>
    private sealed class Walks(IFileSystem inner, Func<string, string?> walked) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => walked(path) ?? path;
    }

    /// <summary>
    /// A copy a WSL distribution reaches under a mount of a drive letter that stands for another place on Windows is held as
    /// that place, as Windows holds it (APlaceSpeltByADriveLetterStandingForAnother_*, over the same letters), so either system's
    /// hold meets the other's: a folder <c>subst</c> put the letter over, through another such letter among them, its way walked
    /// through the mount of its drive, and a share it is mapped to; a disk's letter is its own place, and a folder this user may
    /// not walk down to is the one the letter was told to stand for. Red where a mount's letter is taken as the table spells it
    /// (TreeMachines.OnWindowsFrom).
    /// </summary>
    [Fact]
    public async Task ACopyUnderAMountOfADriveLetterStandingForAnotherPlace_FromWsl_IsHeldAsThatPlace_AsWindowsHoldsIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var machines = MountingLetters(
            harness,
            path => path == "/mnt/d/work/linked/app-copy" ? "/mnt/d/real/app-copy"
                : path == "/mnt/d/WORKFO~1/app-copy" ? "/mnt/d/work/app-copy"
                : path.StartsWith("/mnt/d/locked", StringComparison.Ordinal) ? throw new Core.FileSystem.UntoldPathException(path, "/mnt/d/locked", "is a directory this process may not pass through")
                : null,
            new WindowsHostTold("4c4c4544-0042", @"C:\Users\u\AppData\Local\dssharness", null) { Letters = SharedLetters() });

        Assert.All(
            [
                ("/mnt/s/app-copy", @"D:\work\app-copy", "/mnt/d/work/app-copy"),
                ("/mnt/t/app-copy", @"D:\work\deep\app-copy", "/mnt/d/work/deep/app-copy"),
                ("/mnt/s/linked/app-copy", @"D:\real\app-copy", "/mnt/d/real/app-copy"),
                ("/mnt/n/app-copy", @"D:\locked\mine\app-copy", "/mnt/d/locked/mine/app-copy"),
                ("/mnt/z/app-copy", @"\\server\share\team\app-copy", @"\\server\share\team\app-copy"),
                ("/mnt/d/app-copy", @"D:\app-copy", "/mnt/d/app-copy"),
                ("/mnt/w/app-copy", @"D:\work\app-copy", "/mnt/d/work/app-copy"),
            ],
            one =>
            {
                var placed = machines.PlaceOf(one.Item1, harness.Output);

                Assert.Equal(
                    ("/mnt/c/Users/u/AppData/Local/dssharness/host-copy-locks-4c4c4544-0042.json", one.Item2, one.Item3),
                    (placed.Record, placed.There(one.Item1), placed.Here(one.Item2)));
            });

        var record = temp.Combine("host-copy-locks.json");
        var fromWsl = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, tree => machines.PlaceOf(tree, harness.Output) with { Record = record });
        var fromWindows = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, _ => PlaceRecord.Own(record));
        const string copy = "/mnt/s/app-copy";

        await using (HeldLock.Of(await fromWindows.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(@"D:\work\app-copy", RunLock.RemovalCommand), static said => said, token)))
        {
            var met = await fromWsl.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, token);

            Assert.Equal((false, copy), (met.Taken, met.Holder?.Tree));
        }

        await using (HeldLock.Of(await fromWsl.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, token)))
        {
            Assert.NotNull(fromWindows.PlaceHeldBy(Core.Legs.LegCopies.Whole(@"D:\work\app-copy", RunLock.RemovalCommand)));
        }
    }

    /// <summary>
    /// A copy under a mount of a drive letter whose place on Windows cannot be told from WSL is refused (13) naming the copy and
    /// why, nothing recorded, never held as the mount table spells it: a letter Windows names nothing for, letters that stand for
    /// each other or lead back to themselves, a folder on a drive the distribution does not mount, whose links it cannot follow,
    /// a place below the letter's that cannot be seen past, and a Windows that does not tell its letters. Red where such a letter
    /// is taken as spelt (TreeMachines.OnWindowsFrom).
    /// </summary>
    /// <param name="copy">The copy.</param>
    /// <param name="told">Whether Windows tells its letters.</param>
    /// <param name="why">What the refusal says of it.</param>
    [Theory]
    [InlineData("/mnt/q/app-copy", true, @"has nowhere to be kept: which place of the Windows machine it is cannot be told: it is 'Q:\app-copy' there, and that machine names nothing the drive letter Q: stands for. ")]
    [InlineData("/mnt/g/app-copy", true, @"has nowhere to be kept: which place of the Windows machine it is cannot be told: a drive letter stands for 'E:\work\app-copy' there, on no drive this distribution mounts, so no link on its way can be followed. ")]
    [InlineData("/mnt/x/app-copy", true, "cannot be told past 'X:', which stands for a drive letter that stands for it in turn")]
    [InlineData("/mnt/m/app-copy", true, "cannot be told past 'M:', which stands for a place whose way leads back to it")]
    [InlineData("/mnt/s/shut/app-copy", true, "cannot be told past '/mnt/d/work/shut', which may not be looked in")]
    [InlineData("/mnt/v/app-copy", true, @"has nowhere to be kept: which place of the Windows machine it is cannot be told: it is 'E:\WORKFO~1\app-copy' there, a name of which may be a short one, and no mount of its drive here tells its long name. ")]
    [InlineData("/mnt/d/app-copy", false, "has nowhere to be kept: which place of the Windows machine it is cannot be told: the letters were not told. ")]
    public async Task ACopyUnderAMountOfADriveLetterWhosePlaceIsUntold_FromWsl_IsRefusedNamingItAndWhy(string copy, bool told, string why)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var machines = MountingLetters(
            harness,
            path => path == "/mnt/d/round/app-copy" ? "/mnt/m/in/app-copy"
                : path == "/mnt/d/work/shut/app-copy" ? throw new Core.FileSystem.UntoldPathException(path, "/mnt/d/work/shut", "may not be looked in")
                : null,
            new WindowsHostTold("4c4c4544-0042", @"C:\Users\u\AppData\Local\dssharness", null) { Letters = told ? SharedLetters() : null, LettersWhy = told ? null : "the letters were not told" });
        var record = temp.Combine("host-copy-locks.json");
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, tree => machines.PlaceOf(tree, harness.Output) with { Record = record });

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => runLock.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"The place of '{copy}' is held in the record of the system whose files it lies on, and ", refused.Message, StringComparison.Ordinal);
        Assert.Contains(why, refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(" Nothing was changed; it can be held, and asked of, once that record can be named.", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(record));
    }

    /// <summary>
    /// One checkout spelt by a drive letter that stands for another place and by that place is one tree to the record of hosts'
    /// copies, on Windows - links on the way to what the letter stands for followed too - so a worktree's copy synced by one
    /// spelling is its own to a sync by the other; a letter that cannot be told leaves its place as spelt, apart from any other,
    /// and never ends the reading. The record the tool itself builds reads letters so. Red where a tree is keyed by its letter
    /// (HostCopyRecord.KeyOf).
    /// </summary>
    [Fact]
    public void OneCheckoutSpeltByTwoDriveLetters_IsOneTreeOfTheRecordOfCopies_OnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a whole path from a drive's letter; its WSL has a row of its own.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var disk = new Walks(harness.FileSystem, path => path.StartsWith(@"D:\work\linked", StringComparison.Ordinal) ? path.Replace(@"\work\linked", @"\real", StringComparison.Ordinal) : null);
        using var provider = TestRegistrations.Of(new SessionOptions { Command = "test" }, OperationId.New())
            .Replace(ServiceDescriptor.Singleton<Core.Platform.IWindowsPlaces>(SharedLetters()))
            .Replace(ServiceDescriptor.Singleton<IFileSystem>(disk))
            .BuildServiceProvider();
        var record = provider.GetRequiredService<HostCopyRecord>();
        var layout = new HarnessLayout(temp.Path, temp.Path);

        Assert.Equal(
            (true, true, true, false, false, true),
            (record.SameTree(@"S:\repo", @"D:\work\repo"), record.SameTree(@"t:\repo", @"S:\deep\repo"), record.SameTree(@"S:\linked\repo", @"D:\real\repo"),
                record.SameTree(@"S:\repo", @"D:\repo"), record.SameTree(@"X:\repo", @"Y:\repo"), record.SameTree(@"X:\repo", @"X:\repo")));

        Assert.Null(record.Claim(layout, new HostCopyEntry("wt", "ssh pi", "~/app@wt", @"S:\repo")));
        Assert.Null(record.Holder(layout, new HostCopyEntry("wt", "ssh pi", "~/app@wt", @"D:\work\repo")));

        // As the release before wrote it: the tree as its sync spelt it, its place never named beside it.
        Assert.Equal([(@"S:\repo", null)], record.All(layout).Select(entry => (entry.Tree, entry.Place)));
    }

    /// <summary>
    /// The same on a WSL distribution, of the letters its Windows machine tells: a checkout under the mount of such a letter,
    /// under the mount of what it stands for, and as Windows recorded it by either, is one tree. Where that machine tells no
    /// letters, each is told by what its mount names, as before, and nothing is refused for it. Red where a tree is keyed by the
    /// letter its mount names (HostCopyRecord.KeyOf).
    /// </summary>
    [Fact]
    public void OneCheckoutUnderMountsOfTwoDriveLetters_IsOneTreeOfTheRecordOfCopies_OnWsl()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        var harness = new HarnessFactory();
        var host = new WindowsHostTold("4c4c4544-0042", @"C:\Users\u\AppData\Local\dssharness", null) { Letters = SharedLetters() };
        var record = Record(host);

        Assert.All(
            ["/mnt/s/repo", "/mnt/w/repo", "/mnt/d/work/repo", @"S:\repo", @"d:\Work\repo"],
            tree => Assert.Equal((true, false), (record.SameTree(tree, @"D:\work\repo"), record.SameTree(tree, "/mnt/d/repo"))));

        var untold = Record(host with { Letters = null, LettersWhy = "the letters were not told" });

        Assert.Equal((true, false), (untold.SameTree("/mnt/s/repo", @"S:\repo"), untold.SameTree("/mnt/s/repo", "/mnt/d/work/repo")));

        HostCopyRecord Record(WindowsHostTold told)
            => new(MountedLetters(harness, _ => null), harness.Platform.PathComparison, MountingLetters(harness, path => path == "/mnt/d/WORKFO~1/repo" ? "/mnt/d/work/repo" : null, told).ByItsLetter);
    }

    /// <summary>
    /// A letter <c>subst</c> put over a folder by a short name of it - <c>D:\WORKFO~1</c>, which Windows walks as
    /// <c>D:\work-folder</c> - is told WSL by its long names in the one ask of Windows, so a copy under a mount of the letter is
    /// held where Windows holds it; where Windows tells no long name of it, the copy is refused (13), nothing recorded. Red where
    /// the letter's folder is taken as <c>subst</c> was given it (ToldLetters.DosDevice).
    /// </summary>
    [Fact]
    public async Task ACopyUnderAMountOfALetterOverAFolderByItsShortName_FromWsl_IsHeldByItsLongName_OrRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        const string copy = "/mnt/s/app-copy";
        const string disks = "C:=\\Device\\HarddiskVolume3\nD:=\\Device\\HarddiskVolume4\nS:=\\??\\D:\\WORKFO~1";

        Assert.Equal(@"D:\work-folder\app-copy", Told(disks + "\nS:>\\??\\D:\\work-folder").PlaceOf(copy, harness.Output).There(copy));

        var record = temp.Combine("host-copy-locks.json");
        var untold = Told(disks);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, tree => untold.PlaceOf(tree, harness.Output) with { Record = record });
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => runLock.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.Refused,
                $"The place of '{copy}' is held in the record of the system whose files it lies on, and that record has nowhere to be kept: "
                + @"which place of the Windows machine it is cannot be told: the drive letter S: stands for '\??\D:\WORKFO~1' there, a name of which may be a short one, and that machine told no long name of it. "
                + "Nothing was changed; it can be held, and asked of, once that record can be named."),
            (refused.ExitCode, refused.Message));
        Assert.False(File.Exists(record));

        TreeMachines Told(string letters) => MountingLetters(
            harness,
            _ => null,
            WindowsHost.Read($"machine={Base64("4c4c4544-0042")}\nlocal={Base64(@"C:\Users\u\AppData\Local")}\nletters={Base64(letters)}\n"));

        static string Base64(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
    }

    /// <summary>A WSL distribution mounting drives of its Windows machine by letters, some standing for another place there.</summary>
    private static TreeMachines MountingLetters(HarnessFactory harness, Func<string, string?> walked, WindowsHostTold told)
    {
        var linux = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
        linux.Current.Returns(DssHarness.Core.Platform.PlatformId.Linux);
        linux.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity("a-linux-machine", null));

        return new TreeMachines(linux, MountedLetters(harness, walked), new SyncKit.WindowsHostSaying(told), new SyncKit.WslSaying(), WindowsDouble.Disks());
    }

    /// <summary>The disk of <see cref="MountingLetters"/>: its table of mounts, and where each place leads.</summary>
    private static Walks MountedLetters(HarnessFactory harness, Func<string, string?> walked)
    {
        // Two mounts of a folder by a short name of it, the second on a drive mounted nowhere.
        var mounts = "90 25 0:90 / /mnt/w rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\WORKFO~1;uid=1000\n91 25 0:91 / /mnt/v rw,noatime - 9p drvfs rw,aname=drvfs;path=E:\\WORKFO~1;uid=1000\n"
            + string.Concat("cdstznqgxm".Select((letter, at) => $"{70 + at} 25 0:{70 + at} / /mnt/{letter} rw,noatime - 9p drvfs rw,aname=drvfs;path={char.ToUpperInvariant(letter)}:\\;uid=1000\n"));

        return new Walks(new MountsListing(harness.FileSystem, mounts), walked);
    }

    /// <summary>
    /// A tree or a copy by a drive letter over a folder whose way this user may not walk - a directory above it, or the share a
    /// mapping goes below, not theirs to open - is that folder all the same, for the letter opens it and says which it is, the
    /// names below it as they were walked through the letter; a place below the letter's that cannot be seen past is refused, and
    /// so is a letter whose place leads back to it. Red where the way above is walked or refused (TreeMachines.ByWhatLettersStandFor).
    /// </summary>
    [Fact]
    public void APlaceByALetterOverAFolderBelowOneThisUserMayNotOpen_IsThatFolder_RefusedOnlyWhereItIsUntold()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a whole path from a drive's letter.");
        var harness = new HarnessFactory();
        var disk = new Walks(
            new MountsListing(harness.FileSystem, string.Empty),
            path => path == @"N:\linked\repo" ? @"N:\real\repo"
                : path.StartsWith(@"D:\locked", StringComparison.Ordinal) ? throw new Core.FileSystem.UntoldPathException(path, @"D:\locked", "is a directory this process may not pass through")
                : path.StartsWith(@"\\server", StringComparison.Ordinal) ? throw new Core.FileSystem.UntoldPathException(path, @"\\server\share\", "is a directory this process may not pass through")
                : path == @"D:\work\shut\repo" ? throw new Core.FileSystem.UntoldPathException(path, @"D:\work\shut", "may not be looked in")
                : path == @"D:\round\repo" ? @"M:\in\repo"
                : null);
        var machines = new TreeMachines(WindowsNamed("4c4c4544-0042"), disk, new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), new SyncKit.WslSaying(), SharedLetters());

        Assert.Equal(
            [@"D:\locked\mine\repo", @"D:\locked\mine\real\repo", @"\\server\share\team\repo"],
            new[] { @"N:\repo", @"N:\linked\repo", @"Z:\repo" }.Select(machines.Led));
        Assert.Equal(@"D:\locked\mine\repo", machines.PlaceOf(@"N:\repo", harness.Output).There(@"N:\repo"));

        // Named by its own way, the folder's is walked, and cannot be.
        Assert.Equal(@"D:\locked", Assert.Throws<Core.FileSystem.UntoldPathException>(() => machines.Led(@"D:\locked\mine\repo")).Place);
        Assert.Equal(@"D:\work\shut", Assert.Throws<Core.FileSystem.UntoldPathException>(() => machines.Led(@"S:\shut\repo")).Place);
        Assert.Equal(
            ("M:", "stands for a place whose way leads back to it"),
            Assert.Throws<Core.FileSystem.UntoldPathException>(() => machines.Led(@"M:\repo")) is var round ? (round.Place, round.Why) : default);
    }

    /// <summary>
    /// A copy by a drive letter mapped to a WSL distribution's share is that distribution's to walk, as one named by the share
    /// is: the distribution says where it leads, a link of its own on the way, and nothing of it is walked through the share.
    /// Red where the letter is walked first (TreeMachines.LiesFromWindows).
    /// </summary>
    [Fact]
    public void ThePlaceOfAHostsCopy_ByALetterMappedToAWslDistribution_IsAskedOfTheDistribution_NeverWalkedThroughTheShare()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a whole path from a drive's letter.");
        var harness = new HarnessFactory();
        var wsl = new SyncKit.WslSaying(("Ubuntu", new WslHostTold("0f1e2d3c4b5a69788796a5b4c3d2e1f0", "/home/u/.local/share/dssharness", null)))
        {
            Led = { ["/home/u/link/app-copy"] = new WslPlaceTold("/home/u/work/app-copy", null, null) },
        };
        var letters = new WindowsDouble { Devices = new(StringComparer.OrdinalIgnoreCase) { ["U:"] = @"\Device\P9Rdr\;U:0000000000012345\wsl$\Ubuntu" } };
        var disk = new Walks(new MountsListing(harness.FileSystem, string.Empty), path => throw new InvalidOperationException($"'{path}' was walked through the share."));
        var machines = new TreeMachines(WindowsNamed("4c4c4544-0042"), disk, new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), wsl, letters);
        const string copy = @"U:\home\u\link\app-copy";

        var placed = machines.PlaceOf(copy, harness.Output);

        Assert.Equal(
            (@"\\wsl$\Ubuntu\home\u\.local\share\dssharness\host-copy-locks-0f1e2d3c4b5a69788796a5b4c3d2e1f0.json", "/home/u/work/app-copy", @"\\wsl$\Ubuntu\home\u\work\app-copy"),
            (placed.Record, placed.There(copy), placed.Here("/home/u/work/app-copy")));
    }

    /// <summary>
    /// A letter this system's own <c>subst</c> puts over a folder is told by this system as that folder, so a tree by either
    /// spelling is keyed as one: the letter is this session's alone, asked with no right, and taken away again. On a machine of
    /// GitHub Actions alone, thrown away after its run: ended before it took the letter away, it would leave a person's session
    /// one. The rule itself is held everywhere through a double (SpeltPathTests.APathByALetter*). Red where a letter is taken as
    /// spelt (TreeMachines.Led).
    /// </summary>
    [Fact]
    public async Task ATreeByALetterSubstPutOverItsFolder_IsKeyedAsTheTree()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows puts a drive letter over a folder.");
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true",
            "It puts a real drive letter up, which a run ended part way would leave to a person's session: run on GitHub Actions' own machines alone.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var windows = new Core.Platform.WindowsPlaces();
        var work = Directory.CreateDirectory(temp.Combine("work", "repo")).Parent!.FullName;
        var letter = Enumerable.Range(0, 20).Select(back => $"{(char)('Z' - back)}:").FirstOrDefault(free => windows.DosDevice(free) is null);

        Assert.SkipWhen(letter is null, "Every drive letter is taken.");

        if (await SubstAsync(letter!, work) != 0)
        {
            Assert.Skip($"'{letter}' was taken meanwhile.");
        }

        try
        {
            var machines = new TreeMachines(harness.Platform, harness.FileSystem, new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")), new SyncKit.WslSaying(), windows);

            Assert.Equal(machines.Led(Path.Combine(work, "repo")), machines.Led(letter + @"\repo"), ignoreCase: true);
        }
        finally
        {
            Assert.Equal(0, await SubstAsync(letter!, "/D"));
        }

        static async Task<int> SubstAsync(params string[] arguments)
        {
            using var subst = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "subst.exe"), arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;

            await subst.WaitForExitAsync(TestContext.Current.CancellationToken);
            return subst.ExitCode;
        }
    }

    /// <summary>
    /// A WSL distribution that cannot be asked where it keeps the record of the place of a copy in its files leaves that place
    /// nowhere to be held: what would take or ask of it is refused (13), naming the copy and why, with nothing changed - a hold
    /// kept in Windows's own record would not hold off the distribution's - in words true of both, the question holding nothing.
    /// Red where it says a take's remedy alone (RunLock.PlaceOf).
    /// </summary>
    [Fact]
    public async Task APlaceInAWslDistributionThatCannotBeAsked_IsRefusedNamingTheCopyAndWhy()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = Substitute.For<DssHarness.Core.Platform.IHostPlatform>();
        platform.Current.Returns(DssHarness.Core.Platform.PlatformId.Windows);
        platform.MachineId.Returns(new DssHarness.Core.Platform.MachineIdentity("4c4c4544-0042", null));
        const string why = "the WSL distribution 'Ubuntu', asked through wsl.exe, told nothing of its user's environment: exit 1";
        var machines = new TreeMachines(
            platform,
            new MountsListing(harness.FileSystem, string.Empty),
            new SyncKit.WindowsHostSaying(new WindowsHostTold(null, null, "never asked")),
            new SyncKit.WslSaying(("Ubuntu", new WslHostTold(null, null, why))), WindowsDouble.Disks());
        var own = temp.Combine("host-copy-locks-own.json");
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, () => own, tree => machines.PlaceOf(tree, harness.Output));
        const string copy = @"\\wsl$\Ubuntu\home\u\app-copy";

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => runLock.TryHoldPlaceAsync(Core.Legs.LegCopies.Whole(copy, "sync"), static said => said, TestContext.Current.CancellationToken));
        var asked = Assert.Throws<HarnessException>(() => runLock.PlaceHeldBy(Core.Legs.LegCopies.Whole(copy, "sync")));

        Assert.Equal(
            (HarnessExit.Refused,
                $"The place of '{copy}' is held in the record of the system whose files it lies on, and that record has nowhere to be kept: {why}. "
                + "Nothing was changed; it can be held, and asked of, once that record can be named."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(refused.Message, asked.Message);
        Assert.False(File.Exists(own));
    }

    /// <summary>
    /// What a WSL distribution tells of itself, asked through <c>wsl.exe</c> with argument lists and no shell: its user's
    /// directory for this tool by the rule the harness keeps there - <c>DSSHARNESS_USER_STATE</c> where it names one whole,
    /// else <c>XDG_DATA_HOME</c>, else the home's <c>.local/share</c> - and its machine-id from the first file there holding
    /// one; asked once for the process. A distribution that cannot be reached, keeps no machine-id, or names no directory
    /// tells why instead.
    /// </summary>
    [Fact]
    public async Task AWslDistribution_TellsItsRecordsDirectoryAndMachineId_OrWhyNot()
    {
        var token = TestContext.Current.CancellationToken;
        var commands = new ScriptedHostCommands((_, command) => (command.Program, string.Join(' ', command.Arguments)) switch
        {
            ("env", "") => HostResults.Ok("PATH=/usr/bin\nHOME=/home/u\nXDG_DATA_HOME=\nWSL_DISTRO_NAME=Ubuntu\n"),
            ("cat", "-- /etc/machine-id") => HostResults.Ok(string.Empty),
            ("cat", "-- /var/lib/dbus/machine-id") => HostResults.Ok("0f1e2d3c4b5a69788796a5b4c3d2e1f0\n"),
            _ => HostResults.Failed(1, "unexpected"),
        });
        var host = new WslHost(commands);

        Assert.Equal(new WslHostTold("0f1e2d3c4b5a69788796a5b4c3d2e1f0", "/home/u/.local/share/dssharness", null), await host.TellAsync("Ubuntu", token));
        Assert.Equal(new WslHostTold("0f1e2d3c4b5a69788796a5b4c3d2e1f0", "/home/u/.local/share/dssharness", null), await host.TellAsync("ubuntu", token));
        Assert.Equal(3, commands.Calls.Count);
        Assert.All(commands.Calls, call => Assert.Equal("Ubuntu", call.Connection.Distribution));

        Assert.Equal(
            new (string? Directory, string? Why)[]
            {
                ("/state", null), (null, "DSSHARNESS_USER_STATE names 'state' there, which is no fully qualified path"), ("/data/dssharness", null),
                ("/home/u/.local/share/dssharness", null), (null, "no home of that user is named there"),
            },
            new (string? Directory, string? Why)[]
            {
                WslHost.Read("DSSHARNESS_USER_STATE=/state\nHOME=/home/u\n"),
                WslHost.Read("DSSHARNESS_USER_STATE=state\n"),
                WslHost.Read("XDG_DATA_HOME=/data\nHOME=/home/u\n"),
                WslHost.Read("DSSHARNESS_USER_STATE=\nXDG_DATA_HOME=data\nHOME=/home/u/\n"),
                WslHost.Read("HOME=\n"),
            });

        var none = new WslHost(new ScriptedHostCommands((_, command) => command.Program switch
        {
            "env" => HostResults.Ok("HOME=/home/u\n"),
            "cat" => HostResults.Failed(1, "cat: No such file or directory"),
            _ => HostResults.Failed(1, string.Empty),
        }));

        Assert.Equal(
            new WslHostTold(null, "/home/u/.local/share/dssharness", "the WSL distribution 'Ubuntu', asked through wsl.exe, keeps no machine-id: neither /etc/machine-id nor /var/lib/dbus/machine-id holds one"),
            await none.TellAsync("Ubuntu", token));

        var gone = await new WslHost(new ScriptedHostCommands((_, _) => HostResults.Failed(1, "There is no distribution with the supplied name.")))
            .TellAsync("Ubuntu", token);

        Assert.Equal((null, null), (gone.MachineId, gone.StateDirectory));
        Assert.StartsWith("the WSL distribution 'Ubuntu', asked through wsl.exe, ", gone.Why, StringComparison.Ordinal);
    }

    /// <summary>This process as the other system of its machine would record it: the same name, another system, and a process id no process of this system carries.</summary>
    private sealed class OtherSystem(IProcessIdentity real, string system) : IProcessIdentity
    {
        public int CurrentId => int.MaxValue - 7;

        public string CurrentMachine => real.CurrentMachine;

        public string CurrentSystem => system;

        public string? Current => real.Current;

        public bool IsAlive(int processId, string? stamp) => real.IsAlive(processId, stamp);

        public string? StampOf(int processId) => real.StampOf(processId);

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids) => real.SeesInside(system, processId, out ids);

        public bool IsSame(int processId, string stamp) => real.IsSame(processId, stamp);
    }

    /// <summary>
    /// Two sync commands of one host's copy: the second, started while the first writes the copy, is refused (13), naming
    /// the first as the holder of the copy, and the first finishes the copy as its own.
    /// </summary>
    [Fact]
    public async Task TwoSyncCommandsOfOneCopy_TheSecondWhileTheFirstWrites_IsRefusedNamingTheFirst()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, cancellationToken);
        var copy = SyncKit.CopyPath(temp);
        CommandOutcome? second = null;
        string? holder = null;
        SyncService? service = null;
        IHarnessContextLoader? loader = null;
        var started = false;

        (service, loader) = OneHostSync(harness, temp, copy, whileWriting: async () =>
        {
            if (started)
            {
                return;
            }

            started = true;

            var context = await loader!.LoadAsync(temp.Path, cancellationToken);
            var hostCopy = HostCopies.Of(context, HostId.Ssh("pi"), context.Layout.RepositoryRoot, harness.Platform.PathComparison);

            holder = harness.RunLock.HeldBy(context.Layout, LegCopies.Whole(hostCopy, SyncService.CommandName, HostId.Ssh("pi")));
            second = await service!.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);
        });

        try
        {
            var outcome = await service.SyncHostsAsync(temp.Path, null, new SyncOptions(), [], cancellationToken);

            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.NotNull(holder);
            Assert.Contains($", running '{SyncService.CommandName}'", holder, StringComparison.Ordinal);
            Assert.NotNull(second);
            Assert.Equal(
                (HarnessExit.Refused, $"A sync writes a host's copy only while no run works in it and no other sync writes it: {holder} Nothing was changed."),
                (second.ExitCode, second.Message));
            Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A sync service whose one leg runs on ssh host pi, keeping its copy at <paramref name="copy"/>, reached through this
    /// machine's own transport, <paramref name="whileWriting"/> done as each file is about to be written; and its loader.
    /// Where <paramref name="second"/> is given, another leg runs on ssh host pj after it, keeping its copy there; and its
    /// copies are held by <paramref name="runLock"/> where that is.
    /// </summary>
    private static (SyncService Service, IHarnessContextLoader Loader) OneHostSync(
        HarnessFactory harness,
        TempDirectory temp,
        string copy,
        Func<Task>? whileWriting = null,
        string? second = null,
        RunLock? runLock = null)
    {
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = copy } } },
            Legs = { ["arm"] = HostDoubles.Leg("linux", "arm64") },
        };

        if (second is not null)
        {
            config.Hosts.Ssh["pj"] = new SshHostConfig { RepositoryPath = second };
            config.Legs["risc"] = HostDoubles.Leg("linux", "riscv64");
        }

        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "linux", Processor = "x86_64" }
            : new HostReport
            {
                Host = host,
                Os = "linux",
                Processor = host.Name == "pi" ? "arm64" : "riscv64",
                Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
            });

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call => new RecordingTransport(SyncKit.Transport(harness), reports: call.Arg<HostReport>().Host)
        {
            WhileWriting = whileWriting,
        });

        var loader = HostDoubles.Loader(config, temp.Path, temp.Path);

        return (SyncKit.Service(harness, loader: loader, inspector: inspector, transports: transports, runLock: runLock), loader);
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
