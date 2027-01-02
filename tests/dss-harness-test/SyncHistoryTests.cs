using NSubstitute;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// A copy's git HEAD names the commit its tree was at, so what a step asks git about HEAD is answered in the copy as
/// it is in the tree: the commit goes with every sync, as a pack of git's own, and the history behind it where the
/// configuration asks for it.
/// </summary>
public sealed class SyncHistoryTests
{
    /// <summary>
    /// A copy this tool makes names the tree's commit as its HEAD, and holds what that commit holds: a step asking git
    /// which commit it is at, or what a file held there, is answered as it is in the tree. Named no commit, as every
    /// copy this tool made was, both questions failed there and passed here, over files byte for byte the same.
    /// </summary>
    [Fact]
    public async Task ACopysHead_NamesTheCommitItsTreeIsAt_AndGitAnswersThereAsItDoesInTheTree()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal("a\n", await GitAsync(harness, copy, token, "show", "HEAD:src/a.c"));

            // The commit alone, where nothing asks for more: what is behind it is not there, and git says so itself.
            Assert.Equal("1", (await GitAsync(harness, copy, token, "rev-list", "--count", "HEAD")).Trim());
            Assert.False((await harness.GitClient.RunAsync(copy, ["rev-parse", "--verify", "--quiet", "HEAD~1"], cancellationToken: token)).Succeeded);

            // Detached: the copy is on no branch of anybody's.
            Assert.False((await harness.GitClient.RunAsync(copy, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken: token)).Succeeded);

            // And nothing the commit holds reads as changed, where the tree changed nothing since.
            Assert.Equal(string.Empty, await GitAsync(harness, copy, token, "diff", "--cached", "--name-only", "HEAD", "--", "src"));
            Assert.Contains($"the HEAD of '{copy}' is this tree's", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// What the tree changed and has not committed reads in the copy as it does in the tree: a change since HEAD. The
    /// copy holds the tree as it stands, and its HEAD the commit the tree is at.
    /// </summary>
    [Fact]
    public async Task AnEditNotCommitted_ReadsInTheCopyAsAChangeSinceHead()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "edited\n", token);
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal("a\n", await GitAsync(harness, copy, token, "show", "HEAD:src/a.c"));
            Assert.Equal("src/a.c", (await GitAsync(harness, copy, token, "diff", "--cached", "--name-only", "HEAD", "--", "src")).Trim());
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A commit made since the last sync goes with the next, and what the copy's own HEAD already gives it is left out:
    /// only what the new commit adds crosses. A sync that finds the copy's HEAD where the tree's is sends nothing and
    /// moves nothing, and says nothing of it.
    /// </summary>
    [Fact]
    public async Task ACommitMadeSinceTheLastSync_IsCarriedWithTheNext_LessWhatTheCopyHolds_AndOneThatFindsHeadInPlaceSendsNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            var first = await HeadAsync(harness, temp.Path, token);
            var whole = transport.HistorySent.Sum(piece => piece.Bytes);

            Assert.Null(Assert.Single(transport.HistoryTaken).LeftOut);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);
            transport.HistorySent.Clear();

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal("c\n", await GitAsync(harness, copy, token, "show", "HEAD:src/c.c"));
            Assert.Equal(first, transport.HistoryTaken[^1].LeftOut);
            Assert.InRange(transport.HistorySent.Sum(piece => piece.Bytes), 1, whole - 1);

            // The commit before is one the copy holds, so the new one's history reaches it, and stops there.
            Assert.Equal("2", (await GitAsync(harness, copy, token, "rev-list", "--count", "HEAD")).Trim());

            transport.HistorySent.Clear();
            transport.HistoryTaken.Clear();
            harness.StandardOutput.GetStringBuilder().Clear();

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Empty(transport.HistorySent);
            Assert.Empty(transport.HistoryTaken);
            Assert.DoesNotContain("HEAD", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// With <c>sync.history: full</c> a copy holds every commit behind the tree's: what git lists of the history is
    /// the same in both, and nothing records the copy's as cut short. A later commit crosses alone.
    /// </summary>
    [Fact]
    public async Task WithTheWholeHistoryAskedFor_ACopyHoldsEveryCommitBehindHead_AndALaterCommitCrossesAlone()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token, new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));
            Assert.False(await harness.GitClient.IsShallowAsync(copy, token));

            var whole = transport.HistorySent.Sum(piece => piece.Bytes);
            var first = await HeadAsync(harness, temp.Path, token);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);
            transport.HistorySent.Clear();

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));
            Assert.Equal(first, transport.HistoryTaken[^1].LeftOut);
            Assert.InRange(transport.HistorySent.Sum(piece => piece.Bytes), 1, whole - 1);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A tree put back at a commit its copy still holds moves the copy's HEAD there and sends nothing, whichever is asked
    /// for, the commit alone or all behind it: holding the commit is not having HEAD name it, and a copy left at the
    /// later commit answered for that one.
    /// </summary>
    [Theory]
    [InlineData(GitHistoryWanted.HeadOnly)]
    [InlineData(GitHistoryWanted.Full)]
    public async Task ATreePutBackAtACommitItsCopyHolds_MovesTheCopysHeadThere_AndSendsNothing(string history)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token, new HarnessConfig { Sync = new SyncConfig { History = history } });
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            var earlier = await HeadAsync(harness, temp.Path, token);

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            await harness.RunGitAsync(temp.Path, ["reset", "--quiet", "--hard", earlier!], token);
            transport.HistorySent.Clear();

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(earlier, await HeadAsync(harness, copy, token));
            Assert.Empty(transport.HistorySent);
            Assert.Null(transport.HistoryTaken[^1].Pack);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy given the commit alone is given what is behind it once the whole history is asked for, though its HEAD
    /// already names the tree's commit: nothing of its own is left out of what it is sent, as it holds none of what is
    /// behind, and it no longer records its history as cut short. The sync after sends nothing.
    /// </summary>
    [Fact]
    public async Task ACopyGivenTheCommitAlone_IsGivenWhatIsBehindIt_OnceTheWholeHistoryIsAskedFor()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);
            Assert.True(await harness.GitClient.IsShallowAsync(copy, token));

            // Asked for by a configuration nobody committed: the copy's HEAD is where the tree's is, and what is behind it is not.
            harness.WriteConfig(temp.Path, new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Null(transport.HistoryTaken[^1].LeftOut);
            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));
            Assert.False(await harness.GitClient.IsShallowAsync(copy, token));
            Assert.False(File.Exists(Path.Combine(copy, ".git", "shallow")));
            Assert.False(File.Exists(Path.Combine(copy, ".git", "shallow.lock")));

            // Its HEAD named the commit before and after, and the sync says what it did instead of moving it.
            Assert.Contains($"the HEAD of '{copy}' was this tree's already", harness.StandardOutput.ToString(), StringComparison.Ordinal);

            transport.HistorySent.Clear();
            transport.HistoryTaken.Clear();

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Empty(transport.HistorySent);
            Assert.Empty(transport.HistoryTaken);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A tree whose own repository is a shallow clone - what a pipeline checks out - gives a copy all it holds and no
    /// more, the copy's history stopping where the tree's does; and the sync after sends nothing. Read as a copy still
    /// short of the whole, it was sent the whole of it again with every sync.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseOwnHistoryIsCutShort_GivesACopyAllItHolds_AndTheNextSyncSendsNothing()
    {
        using var origin = new TempDirectory();
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(origin, token, new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });

        await File.WriteAllTextAsync(Path.Combine(origin.Path, "src", "c.c"), "c\n", token);
        await harness.CommitAllAsync(origin.Path, "add c", token);
        await File.WriteAllTextAsync(Path.Combine(origin.Path, "src", "d.c"), "d\n", token);
        await harness.CommitAllAsync(origin.Path, "add d", token);

        // Two commits deep, of a history longer than that.
        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", "--depth", "2", new Uri(origin.Path).AbsoluteUri, "."], token);

        var service = SyncKit.Service(harness);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal("2", (await GitAsync(harness, temp.Path, token, "rev-list", "--count", "HEAD")).Trim());
            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));
            Assert.True(await harness.GitClient.IsShallowAsync(copy, token));

            transport.HistorySent.Clear();
            transport.HistoryTaken.Clear();

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Empty(transport.HistorySent);
            Assert.Empty(transport.HistoryTaken);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A clone a sync takes over has its HEAD moved, detached, to the tree's commit, as any copy's is, and nothing else
    /// of its repository changes: the branch it was on names the commit it named, and a commit of its own is still
    /// there. The takeover says beforehand that HEAD will move, and the sync says the once it does where it was - not
    /// again on the sync after, when it moves a HEAD that is on no branch.
    /// </summary>
    [Fact]
    public async Task ACloneTakenOver_HasItsHeadMovedDetached_ItsBranchAndCommitsAsTheyWere_AndIsToldSoOnce()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            // Somebody's clone, with a commit of their own on the branch they left it on.
            await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, copy], token);
            await harness.RunGitAsync(copy, ["config", "user.email", "somebody@test.invalid"], token);
            await harness.RunGitAsync(copy, ["config", "user.name", "Somebody"], token);
            await File.WriteAllTextAsync(Path.Combine(copy, "theirs.txt"), "theirs\n", token);
            await harness.CommitAllAsync(copy, "theirs", token);

            var branch = (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim();
            var theirs = await HeadAsync(harness, copy, token);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), token);

            var mine = await HeadAsync(harness, temp.Path, token);

            Assert.Equal(mine, await HeadAsync(harness, copy, token));
            Assert.False((await harness.GitClient.RunAsync(copy, ["symbolic-ref", "--quiet", "HEAD"], cancellationToken: token)).Succeeded);
            Assert.Equal(theirs, await harness.GitClient.ResolveCommitAsync(copy, branch, token));
            Assert.Equal("theirs\n", await GitAsync(harness, copy, token, "show", $"{branch}:theirs.txt"));

            // A clone holds what is behind the commit before, so the tree's own history is whole there too.
            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));

            var said = harness.StandardError.ToString();

            Assert.Contains($"move     its git HEAD, detached, to this tree's commit {ReportText.Commit(mine!)}; its branches, tags and commits stay", said, StringComparison.Ordinal);
            Assert.Contains(
                $"the HEAD of '{copy}' was on the branch '{branch}', at {ReportText.Commit(theirs!)}, and is now detached at {ReportText.Commit(mine!)}.",
                said,
                StringComparison.Ordinal);

            // And the copy's own record of where its HEAD has been says who moved it.
            Assert.Equal(
                "dssharness sync: moved to the commit of the tree synced",
                (await GitAsync(harness, copy, token, "reflog", "-1", "--format=%gs")).Trim());

            // It held the commit before the one it was given, so it is as whole as it was, and nothing says otherwise.
            Assert.False(await harness.GitClient.IsShallowAsync(copy, token));
            Assert.DoesNotContain("shallow repository from here on", said, StringComparison.Ordinal);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "d.c"), "d\n", token);
            await harness.CommitAllAsync(temp.Path, "add d", token);
            harness.StandardError.GetStringBuilder().Clear();

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal(theirs, await harness.GitClient.ResolveCommitAsync(copy, branch, token));
            Assert.DoesNotContain("was on the branch", harness.StandardError.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A tree with no commit yet gives a copy none: the copy is made, its HEAD names nothing, and nothing is said of it.
    /// Where the copy is a clone with a commit of its own, the two then differ, and the sync says so: nothing else would.
    /// </summary>
    [Fact]
    public async Task ATreeWithNoCommitYet_GivesACopyNone_AndSaysWhereACopysHeadThenNamesOne()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var made = SyncKit.CopyPath(temp);
        var clone = SyncKit.CopyPath(temp);

        try
        {
            await harness.RunGitAsync(temp.Path, ["init", "--quiet", "."], token);

            var seeded = await harness.InitService.InitializeAsync(temp.Path, token);
            Assert.True(seeded.Succeeded, seeded.Message);
            string[] shared = ["a.c", "b.c", "c.c", "d.c"];

            foreach (var file in shared)
            {
                await File.WriteAllTextAsync(Path.Combine(temp.Path, file), "same\n", token);
            }

            var service = SyncKit.Service(harness);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), made, new SyncOptions(), token);

            Assert.True(File.Exists(Path.Combine(made, "a.c")));
            Assert.Null(await harness.GitClient.ResolveCommitAsync(made, "HEAD", token));
            Assert.DoesNotContain("HEAD", harness.StandardOutput.ToString() + harness.StandardError, StringComparison.Ordinal);

            // Somebody's clone of something else, holding enough of what the tree does that taking it over deletes little.
            foreach (var file in shared)
            {
                await File.WriteAllTextAsync(Path.Combine(other.Path, file), "same\n", token);
            }

            await harness.InitializeGitRepositoryAsync(other.Path, token);
            await harness.RunGitAsync(other.Path, ["clone", "--quiet", other.Path, clone], token);

            var theirs = await HeadAsync(harness, clone, token);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), clone, new SyncOptions(Adopt: ["local"]), token);

            Assert.Equal(theirs, await HeadAsync(harness, clone, token));
            Assert.Contains(
                $"this tree's HEAD names no commit yet, and the HEAD of '{clone}' names {ReportText.Commit(theirs!)}",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(made);
            SyncKit.DeleteIfPresent(clone);
        }
    }

    /// <summary>
    /// A copy on a host is asked, sent and moved through the host's own agent, each request parsed there as any is: its
    /// HEAD names the tree's commit after a first sync, and after a commit made since, which crosses less what the copy
    /// holds; and a sync that finds its HEAD in place sends it nothing.
    /// </summary>
    [Fact]
    public async Task ACopyOnAHost_IsGivenTheTreesCommit_ThroughTheHostsAgent()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        await using var transport = new RecordingTransport(SyncKit.AgentHere(harness));

        try
        {
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            var first = await HeadAsync(harness, temp.Path, token);

            Assert.Equal(first, await HeadAsync(harness, copy, token));
            Assert.Equal("a\n", await GitAsync(harness, copy, token, "show", "HEAD:src/a.c"));

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal("c\n", await GitAsync(harness, copy, token, "show", "HEAD:src/c.c"));
            Assert.Equal(first, transport.HistoryTaken[^1].LeftOut);

            transport.HistorySent.Clear();
            transport.HistoryTaken.Clear();

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Empty(transport.HistorySent);
            Assert.Empty(transport.HistoryTaken);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A pack larger than one request holds crosses a piece to a request, each following the last, and is taken whole.
    /// </summary>
    [Fact]
    public async Task APackLargerThanARequestHolds_CrossesInPieces_EachFollowingTheLast()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            // Nothing a pack makes smaller.
            var noise = new byte[SyncServe.LargestBatch + (1024 * 1024)];
            new Random(7).NextBytes(noise);
            await File.WriteAllBytesAsync(Path.Combine(temp.Path, "src", "noise.bin"), noise, token);
            await harness.CommitAllAsync(temp.Path, "noise", token);

            // Whatever size the repository's own configuration holds a pack to: split, it would be several, and none the copy takes.
            await harness.RunGitAsync(temp.Path, ["config", "pack.packSizeLimit", "1m"], token);

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(2, transport.HistorySent.Count);
            Assert.Equal((0L, (int)SyncServe.LargestBatch), (transport.HistorySent[0].Offset, transport.HistorySent[0].Bytes));
            Assert.Equal(SyncServe.LargestBatch, transport.HistorySent[1].Offset);
            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.True((await harness.GitClient.RunAsync(copy, ["cat-file", "-e", "HEAD:src/noise.bin"], cancellationToken: token)).Succeeded);

            // Nothing of the pack is left aside once it is taken.
            Assert.False(Directory.Exists(Path.Combine(copy, ".git", "dssharness-incoming")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A pack whose carrying ended between two pieces goes on, at the next sync, at the first the copy does not hold as it was
    /// sent. Red where it was sent again from its start.
    /// </summary>
    [Fact]
    public async Task APackThatStoppedBetweenItsPieces_GoesOnFromTheFirstNotHeld()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness)) { FailsPiece = 2 };

        try
        {
            var noise = new byte[SyncServe.LargestBatch + (1024 * 1024)];
            new Random(7).NextBytes(noise);
            await File.WriteAllBytesAsync(Path.Combine(temp.Path, "src", "noise.bin"), noise, token);
            await harness.CommitAllAsync(temp.Path, "noise", token);

            await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token));

            transport.FailsPiece = 0;
            transport.HistorySent.Clear();
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal([SyncServe.LargestBatch], transport.HistorySent.Select(sent => sent.Offset));
            Assert.Equal(2, transport.HistoryBegun);
            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal(noise, await File.ReadAllBytesAsync(Path.Combine(copy, "src", "noise.bin"), token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy whose repository names its objects another way than the tree's can hold no commit of the tree's, and the
    /// sync says so and fails, naming both: left to run, git there would go on answering about HEAD for another tree. A
    /// copy made for such a tree names its objects as the tree does.
    /// </summary>
    [Fact]
    public async Task ACopyNamingItsObjectsAnotherWay_IsRefused_AndOneMadeForATreeNamesThemAsTheTreeDoes()
    {
        using var temp = new TempDirectory();
        using var longer = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var made = SyncKit.CopyPath(longer);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            // As a copy of some other tree would be: its repository made anew, naming objects the long way.
            harness.FileSystem.DeleteDirectory(Path.Combine(copy, ".git"));
            await harness.RunGitAsync(copy, ["init", "--quiet", "--object-format=sha256", "."], token);

            // Before anything is written there: what the tree changed since is not in the copy when the sync is refused.
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "changed\n", token);

            var refused = await Assert.ThrowsAsync<HarnessException>(
                () => service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token));

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Contains($"the git repository at '{copy}' names its objects by sha256, and this tree's by sha1", refused.Message, StringComparison.Ordinal);
            Assert.Contains("Nothing was changed.", refused.Message, StringComparison.Ordinal);
            Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(copy, "src", "a.c"), token));

            await harness.RunGitAsync(longer.Path, ["init", "--quiet", "--object-format=sha256", "."], token);
            await harness.InitializeHarnessAsync(longer.Path, token, new HarnessConfig());
            await harness.CommitAllAsync(longer.Path, "initial", token);

            await service.SyncAsync(longer.Path, SyncKit.Transport(harness), made, new SyncOptions(), token);

            var head = await HeadAsync(harness, longer.Path, token);

            Assert.Equal(64, head!.Length);
            Assert.Equal(head, await HeadAsync(harness, made, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            SyncKit.DeleteIfPresent(made);
        }
    }

    /// <summary>
    /// A piece of a pack that does not follow what arrived before it is refused, and nothing of it kept: a pack with a
    /// piece lost, or twice over, is no pack. Each piece is kept as a file of its own in the pack's directory of pieces,
    /// named by where it ends, as a file's pieces are (ArrivingPieces). A piece at the start begins again, whatever an
    /// earlier pack left aside: what is kept is its own pieces alone.
    /// </summary>
    [Fact]
    public async Task APieceThatDoesNotFollowWhatArrived_IsRefused_AndOneAtTheStartBeginsAgain()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var first = new string('a', 40);
        var second = new string('b', 40);
        var kept = Path.Combine(temp.Path, ".git", "dssharness-incoming");

        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "."], token);

        await harness.GitClient.ReceiveHistoryAsync(temp.Path, first, 0, [1, 2, 3], token);
        await harness.GitClient.ReceiveHistoryAsync(temp.Path, first, 3, [4, 5], token);

        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(Path.Combine(kept, first, "0000000000000000003"), token));
        Assert.Equal([4, 5], await File.ReadAllBytesAsync(Path.Combine(kept, first, "0000000000000000005"), token));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ReceiveHistoryAsync(temp.Path, first, 9, [6], token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"A piece of the history sent to '{temp.Path}' did not follow what arrived before it: it starts at byte 9, and 5 byte(s) had arrived. Nothing of it was kept.", true),
            (refused.ExitCode, refused.Message, refused.ArrivedOtherwise));
        Assert.Equal(["0000000000000000003", "0000000000000000005"], Directory.GetFileSystemEntries(Path.Combine(kept, first)).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        await harness.GitClient.ReceiveHistoryAsync(temp.Path, second, 0, [7], token);

        Assert.Equal([second], Directory.GetFileSystemEntries(kept).Select(Path.GetFileName));
        Assert.Equal(["0000000000000000001"], Directory.GetFileSystemEntries(Path.Combine(kept, second)).Select(Path.GetFileName));
    }

    /// <summary>
    /// A piece that holds nothing - of a pack of history, or of a file - is refused as another build's, naming what it was
    /// a piece of and where it was sent, and nothing of it is kept: no directory of pieces is made for it. Named by where
    /// it ends, a piece of nothing would take the name of the one before it, and stand for it. Red where it was kept.
    /// </summary>
    /// <param name="of">What the piece is of: a pack of history, or a file of the tree.</param>
    [Theory]
    [InlineData("history")]
    [InlineData("file")]
    public async Task APieceThatHoldsNothing_IsRefusedAsAnotherBuilds_AndNothingOfItIsKept(string of)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var pack = new string('a', 40);
        var copy = temp.Combine("copy");

        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "."], token);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => of == "history"
            ? harness.GitClient.ReceiveHistoryAsync(temp.Path, pack, 0, [], token)
            : SyncKit.Transport(harness).WritePieceAsync(copy, "big.bin", SyncKit.AnyContent, 0, ReadOnlyMemory<byte>.Empty, token));
        var said = of == "history"
            ? $"A piece of the history sent to '{temp.Path}' holds nothing, and every piece of a pack holds some of it. The two ends are different builds."
            : $"A piece of 'big.bin' sent to '{copy}' holds nothing, and every piece of a file holds some of it. The two ends are different builds.";

        Assert.Equal((HarnessExit.HostUnavailable, said), (refused.ExitCode, refused.Message));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, ".git", "dssharness-incoming")));
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>
    /// What stands at a pack's pieces, or on the way to them, between one piece and the next leads nothing outside the copy:
    /// each piece is kept held from the copy's root (ArrivingPieces), so a '.git' swapped for a link to another repository's,
    /// or the pack's directory of pieces swapped for a link to a directory outside, refuses the piece naming the link, and
    /// nothing lands where it leads; a link put where the pieces are joined at the take is replaced, never written through,
    /// and the take goes on. Red where a piece was appended to a file opened by its path, or the pack joined through one.
    /// </summary>
    [Theory]
    [InlineData("git")]
    [InlineData("pieces")]
    [InlineData("joined")]
    public async Task WhatIsSwappedInBetweenAPacksPieces_LeadsNothingOutsideTheCopy(string site)
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        using var bare = new TempDirectory();
        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);
        await harness.RunGitAsync(hidden.Path, ["init", "--quiet", "."], token);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, temp.Combine("out"), token);
        var bytes = await File.ReadAllBytesAsync(pack.File, token);
        var git = bare.Combine(".git");
        var kept = Path.Combine(git, "dssharness-incoming", pack.Name);
        var outside = hidden.WriteFile("outside.pack", "the user's own file");

        await harness.GitClient.ReceiveHistoryAsync(bare.Path, pack.Name, 0, bytes[..1], token);

        if (site == "joined")
        {
            await harness.GitClient.ReceiveHistoryAsync(bare.Path, pack.Name, 1, bytes[1..], token);

            if (!UnfollowedFilesTests.TryLink(kept + ".pack", outside, file: true))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            var moved = await harness.GitClient.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token);

            Assert.True(moved.Moved);
            Assert.Equal(["outside.pack"], Directory.GetFiles(hidden.Path).Select(Path.GetFileName));
            Assert.Equal("the user's own file", await File.ReadAllTextAsync(outside, token));

            return;
        }

        var (swapped, to) = site == "git" ? (git, hidden.Combine(".git")) : (kept, hidden.Path);
        Directory.Move(swapped, swapped + "-real");

        if (!UnfollowedFilesTests.TryLink(swapped, to))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ReceiveHistoryAsync(bare.Path, pack.Name, 1, bytes[1..], token));

        Assert.Equal(
            (HarnessExit.Refused, false, $"A piece of the history sent to '{bare.Path}' could not be kept at '{kept}': '{kept}' is reached through the link "
                + $"'{swapped}', which the tool never follows in a place an isolated process writes."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(["outside.pack"], Directory.GetFiles(hidden.Path).Select(Path.GetFileName));
        Assert.False(Directory.Exists(hidden.Combine(".git", "dssharness-incoming")));
    }

    /// <summary>
    /// What a take kept aside is removed held from the copy's root, as its clearing for a pack's first piece is: a copy whose
    /// '.git' is a link to another repository's, given only a HEAD to move, removes nothing through it - what that
    /// repository holds where packs on their way are kept stays, and the take says what it could not remove and why. Red
    /// where the take removed it by its path, following the link.
    /// </summary>
    [Fact]
    public async Task WhatATakeKeptAside_IsRemovedHeldFromTheCopysRoot_NeverThroughALinkAtItsGitDirectory()
    {
        using var temp = new TempDirectory();
        using var copy = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        var theirs = temp.WriteFile(Path.Combine(".git", "dssharness-incoming", "earlier.pack"), "theirs");
        var git = copy.Combine(".git");
        var kept = Path.Combine(git, "dssharness-incoming");

        if (!UnfollowedFilesTests.TryLink(git, temp.Combine(".git")))
        {
            Assert.Skip("Creating a link needs a privilege this machine did not grant.");
        }

        var moved = await harness.GitClient.TakeHistoryAsync(copy.Path, new GitHistoryTaken(wanted, null, null), token);

        Assert.Equal(
            (false, $"'{kept}', where the pack sent was kept until it was taken, could not be removed: '{kept}' is reached through the link '{git}', "
                + "which the tool never follows in a place an isolated process writes. The next pack sent there clears it, or says why it cannot."),
            (moved.Moved, moved.LeftAside));
        Assert.Equal("theirs", await File.ReadAllTextAsync(theirs, token));
    }

    /// <summary>
    /// A copy whose '.git' is a directory holding a <c>commondir</c> naming another repository's - which git reads first of any
    /// repository, and which has it keep the objects, refs and packs in the repository it names, as a linked worktree's - is
    /// refused at the copy's door
    /// to git as one whose '.git' is a file: the copy is refused (13), a refusal of the run, naming it, with the remedy of
    /// removing it, and nothing is written
    /// or moved in the repository it names. Red where the door looked only at what the '.git' itself is: git ran there,
    /// and the history sent landed in the other repository.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseGitDirectoryNamesACommonDirectory_IsRefusedAsACopy_NothingWrittenWhereItLeads()
    {
        using var temp = new TempDirectory();
        using var theirs = new TempDirectory();
        using var place = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = place.Combine("copy");
        var common = Path.Combine(copy, ".git", "commondir");
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);

        await harness.RunGitAsync(theirs.Path, ["init", "--quiet", "."], token);
        Directory.CreateDirectory(copy);
        await harness.RunGitAsync(copy, ["init", "--quiet", "."], token);
        await File.WriteAllTextAsync(common, Path.Combine(theirs.Path, ".git") + "\n", token);
        var objects = Directory.GetFileSystemEntries(Path.Combine(theirs.Path, ".git", "objects"), "*", SearchOption.AllDirectories).Length;

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness).TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token));
        var said = $"git was not run in '{copy}', whose repository is its '.git': '{common}' has git keep the copy's history in the "
            + "repository it names, outside the copy. Remove what is there, then run again.";

        Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
        Assert.Equal(objects, Directory.GetFileSystemEntries(Path.Combine(theirs.Path, ".git", "objects"), "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>
    /// A copy whose '.git' directory leads git out of it - by a link at any depth, or by a configuration naming another work tree, in either of its two files - is refused at the
    /// copy's door to git (13), naming what does, and nothing is written where it leads. One whose hooks are linked, its own or those of a submodule it keeps, which git only reads, and one whose configuration names the
    /// copy itself pass. Red where the door looked only at what the '.git' itself is and at its <c>commondir</c>.
    /// </summary>
    [Theory]
    [InlineData("objects")]
    [InlineData("logs")]
    [InlineData("refs/heads")]
    [InlineData("hooks/sample")]
    [InlineData("hooks")]
    [InlineData("modules/one/hooks/sample")]
    [InlineData("config")]
    [InlineData("config.worktree")]
    [InlineData("itself")]
    public async Task ACopyWhoseGitDirectoryLeadsOutOfIt_IsRefusedAtItsDoorToGit_AndNothingIsWrittenThere(string way)
    {
        using var temp = new TempDirectory();
        using var theirs = new TempDirectory();
        using var place = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = Directory.CreateDirectory(place.Combine("copy")).FullName;
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        await harness.RunGitAsync(copy, ["init", "--quiet", "."], token);
        var at = Path.Combine(copy, ".git", way.StartsWith("config", StringComparison.Ordinal) ? way : way == "itself" ? "config" : way);
        var elsewhere = theirs.Path.Replace('\\', '/');
        string? why = null;

        if (way.StartsWith("config", StringComparison.Ordinal) || way == "itself")
        {
            await File.AppendAllTextAsync(at, $"\n[core]\n\tworktree = {(way == "itself" ? ".." : elsewhere)}\n", token);
            why = way == "itself" ? null : $"'{at}' names '{elsewhere}' as the work tree (core.worktree), outside the copy. Take that setting out, then run again.";
        }
        else
        {
            if (Directory.Exists(at))
            {
                Directory.Delete(at, recursive: true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(at)!);

            if (!UnfollowedFilesTests.TryLink(at, theirs.Path))
            {
                Assert.Skip("Creating a link needs a privilege this machine did not grant.");
            }

            why = way.Contains("hooks", StringComparison.Ordinal) ? null : $"'{at}' is reached through the link '{at}', which the tool never follows in a place an isolated process writes.";
        }

        // git's own HEAD there names no commit yet: a history of nothing sent ends as a take does, past the door.
        var raised = await Record.ExceptionAsync(() => SyncKit.Transport(harness).TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token));

        if (why is null)
        {
            Assert.DoesNotContain("git was not run in", raised?.Message ?? string.Empty, StringComparison.Ordinal);
        }
        else
        {
            var refused = Assert.IsType<HarnessException>(raised);
            Assert.Equal(
                (HarnessExit.Refused, false, $"git was not run in '{copy}', whose repository is its '.git': {why}"),
                (refused.ExitCode, refused.Unmeasured, refused.Message.Replace(at.Replace('/', Path.DirectorySeparatorChar), at, StringComparison.Ordinal)));
            Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
        }

        Assert.Empty(Directory.GetFileSystemEntries(theirs.Path));
    }

    /// <summary>
    /// A copy in whose git directory this tool's own mirror stands, as an isolated leg leaves it - with the mirror's own <c>.git</c>, a link on Linux and macOS, a link the tree tracks and the mirrors of
    /// a repository of its own below it and of a linked worktree of it -, passes its door to git, again and again. A link put there in the place of one of them, leading elsewhere, or anywhere else in the mirror's
    /// place, or the place itself a link, is refused as one beside it is - and so is one that stays there by its letters alone, through another link - and nothing is written where it leads. Red where the door took every link there for one that leads out.
    /// </summary>
    /// <param name="planted">The link put there, from the mirror's place; empty for none, "." for the place itself.</param>
    /// <param name="says">What it says; null for a folder elsewhere.</param>
    [Theory]
    [InlineData("", null)]
    [InlineData("tree/.git", null)]
    [InlineData("tree/.git", "../../objects")]
    [InlineData("tree/away", null)]
    [InlineData("tree/away", "../git")]
    [InlineData("tree/away", ".git/objects")]
    [InlineData("tree/sub/.git", "../dir")]
    [InlineData("git/objects/away", null)]
    [InlineData("git", null)]
    [InlineData("below/own/tree/.git", null)]
    [InlineData("tree/out", "dir/deep/far/l/../../../../out")]
    [InlineData("tree/a", "dir/deep/far/l/../../../../out")]
    [InlineData("away", null)]
    [InlineData(".", null)]
    public async Task ACopyThatHoldsThisToolsOwnMirror_PassesItsDoorToGit_AndALinkPutIntoIt_DoesNot(string planted, string? says)
    {
        using var temp = new TempDirectory();
        using var theirs = new TempDirectory();
        using var place = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = Directory.CreateDirectory(place.Combine("copy")).FullName;
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        await harness.RunGitAsync(copy, ["init", "--quiet", "."], token);
        Directory.CreateDirectory(Path.Combine(copy, "dir", "deep", "far"));
        Directory.CreateDirectory(Path.Combine(copy, "sub"));
        await File.WriteAllTextAsync(Path.Combine(copy, "dir", "a.txt"), "a\n", token);

        // No mirror on Windows holds a link of the tree.
        var tracked = !OperatingSystem.IsWindows();

        if (tracked)
        {
            Assert.True(UnfollowedFilesTests.TryLink(Path.Combine(copy, "dir", "tracked"), "a.txt", file: true));
            Assert.True(UnfollowedFilesTests.TryLink(Path.Combine(copy, "dir", "deep", "up"), ".."));
        }

        var git = harness.FileSystem.ResolveLinks(Path.Combine(copy, ".git"));
        var mirrored = Path.Combine(git, GitMirrors.PlaceName);

        // Each stands for as long as the process that made it keeps it: let go, it clears its place. None is made below where the whole place gives way to a link, which takes that one's place from under it.
        using var ofTheTree = Mirrored(mirrored);
        using var ofOneBelow = planted == "." ? null : Mirrored(Path.Combine(mirrored, "below", "own"));
        using var ofAWorktree = Mirrored(Path.Combine(git, "worktrees", "one", GitMirrors.PlaceName));

        Assert.Equal(tracked, new FileInfo(Path.Combine(mirrored, "tree", "dir", "tracked")).LinkTarget is not null);
        Assert.Equal(!OperatingSystem.IsWindows(), new DirectoryInfo(Path.Combine(mirrored, "tree", ".git")).LinkTarget is not null);

        var spelt = Path.Combine(copy, ".git", GitMirrors.PlaceName);
        string? through = null;
        var link = planted switch { "" => null, "." => spelt, _ => Path.Combine(spelt, planted.Replace('/', Path.DirectorySeparatorChar)) };

        if (link is not null)
        {
            if (new FileInfo(link).LinkTarget is not null)
            {
                File.Delete(link);
            }
            else if (Directory.Exists(link))
            {
                Directory.Delete(link, recursive: true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(link)!);

            // The one the other leads through stays in the mirror by itself, to the mirror's tree: made before it or after it, it is the other that leads out.
            through = says?.Contains("/l/", StringComparison.Ordinal) == true ? Path.Combine(spelt, "tree", "dir", "deep", "far", "l") : null;

            if (through is not null && planted == "tree/out")
            {
                Assert.True(UnfollowedFilesTests.TryLink(through, "../../.."));
            }

            Assert.True(UnfollowedFilesTests.TryLink(link, says ?? theirs.Path));

            if (through is not null && planted != "tree/out")
            {
                Assert.True(UnfollowedFilesTests.TryLink(through, "../../.."));
            }
        }

        for (var time = 0; time < 2; time++)
        {
            var raised = await Record.ExceptionAsync(() => SyncKit.Transport(harness).TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token));

            if (link is null)
            {
                Assert.DoesNotContain("git was not run in", raised?.Message ?? string.Empty, StringComparison.Ordinal);
            }
            else
            {
                var refused = Assert.IsType<HarnessException>(raised);
                Assert.Equal(HarnessExit.Refused, refused.ExitCode);

                // A junction says a whole path, so on Windows the one led through is refused itself, where it is met first.
                Assert.Contains(
                    new[] { link, OperatingSystem.IsWindows() ? through ?? link : link },
                    met => refused.Message.Contains($"'{met}' is reached through the link '{met}'", StringComparison.Ordinal));
            }
        }

        Assert.Empty(Directory.GetFileSystemEntries(theirs.Path));

        TreeMirror Mirrored(string at)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            var mirror = TreeMirror.Hold(HeldDirectory.SystemNative, new HiddenPlaces(harness.FileSystem, WindowsDouble.Disks(), []), Path.GetDirectoryName(git)!, git, at);
            mirror.Sync(token);
            return mirror;
        }
    }

    /// <summary>
    /// On Windows, whose mirrors hold no link, a symbolic link in the mirror's place is refused whatever it says: one that says a path in Windows' own separator, out of the copy, is no
    /// name of one part. Red where what it says was judged as Linux and macOS say a path.
    /// </summary>
    [Fact]
    public async Task OnWindows_ASymbolicLinkInTheMirrorsPlace_IsRefused_InItsOwnSeparatorToo()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Another system's link says a path with no such separator.");
        using var temp = new TempDirectory();
        using var place = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = Directory.CreateDirectory(place.Combine("copy")).FullName;
        var outside = Directory.CreateDirectory(place.Combine("outside")).FullName;
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        await harness.RunGitAsync(copy, ["init", "--quiet", "."], token);
        var link = Path.Combine(Directory.CreateDirectory(Path.Combine(copy, ".git", GitMirrors.PlaceName, "tree")).FullName, "away");

        try
        {
            Directory.CreateSymbolicLink(link, @"..\..\..\..\outside");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"Not run: this machine makes no symbolic link for this user ({ex.Message}).");
        }

        await File.WriteAllTextAsync(Path.Combine(link, "through"), "x", token);
        Assert.True(File.Exists(Path.Combine(outside, "through")));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => SyncKit.Transport(harness).TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains($"'{link}' is reached through the link '{link}'", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A command started in a checkout whose own configuration names another place as its work tree is refused, naming the file: git tells that place as the top, and all the
    /// command builds and cleans would be there. Red where the place git told was taken.
    /// </summary>
    /// <param name="above">Whether the place is a directory above the checkout, which holds the start as the checkout does.</param>
    /// <param name="linked">Whether the configuration is a link, which git reads through.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ACommandStartedInACheckoutWhoseWorkTreeIsElsewhere_IsRefused(bool above, bool linked)
    {
        using var temp = new TempDirectory();
        using var theirs = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var below = Directory.CreateDirectory(temp.Combine("below")).FullName;
        Assert.NotNull(await harness.RepositoryLocator.LocateAsync(below, token));
        await File.AppendAllTextAsync(temp.Combine(".git", "config"), $"\n[core]\n\tworktree = {(above ? "../.." : theirs.Path.Replace('\\', '/'))}\n", token);

        if (linked)
        {
            File.Move(temp.Combine(".git", "config"), temp.Combine(".git", "config.own"));
            TestLinks.FileLink(temp.Combine(".git", "config"), temp.Combine(".git", "config.own"));
        }

        foreach (var start in new[] { temp.Path, below })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.RepositoryLocator.LocateAsync(start, token));

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Contains($"'{temp.Combine(".git", "config")}' names", refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A copy whose '.git' directory holds a <c>commondir</c> leading nowhere but to that directory itself - naming it as a
    /// leg's isolated run leaves it there (<see cref="AgentIsolation.ItsOwnDirectory"/>, made where the isolation holds the
    /// place), or by its whole path - keeps its history where every sync makes it, so it passes the door to git, by the one
    /// reading of where the file leads (<see cref="AgentIsolation.LeadsToItself(IFileSystem, string)"/>): the next sync
    /// carries the tree's new commit into it and leaves the file as it was. Red where the door refused any file at that name,
    /// as it once did: a copy a leg ran in isolated was refused at every later sync, its legs failed with a sentence that
    /// was false.
    /// </summary>
    [Theory]
    [InlineData("itself")]
    [InlineData("whole")]
    public async Task ACopyWhoseCommonDirectoryLeadsToItsOwnGitDirectory_AsAnIsolatedLegRunLeavesIt_IsSyncedAgain(string named)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var common = Path.Combine(copy, ".git", AgentIsolation.CommonDirectoryFile);
        var holds = named == "itself" ? AgentIsolation.ItsOwnDirectory : Path.Combine(copy, ".git");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);
            await File.WriteAllTextAsync(common, holds, token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal("c\n", await GitAsync(harness, copy, token, "show", "HEAD:src/c.c"));
            Assert.Equal(holds, await File.ReadAllTextAsync(common, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A copy whose '.git' directory holds a <c>commondir</c> that leads nowhere it can be told - naming a link cycle, or a
    /// path that leads nowhere for any process, or itself a link or a directory - leads elsewhere than the copy's own git
    /// directory: it is refused at the door to git as one naming another repository, the copy refused (13) naming it with the
    /// remedy of removing it, as the isolation reads the same file (<see cref="AgentIsolation.LeadsToItself(IFileSystem, string)"/>).
    /// Red where a path leading nowhere escaped the reading as a file failure: the copy was unread, its legs unmeasured at
    /// every later sync, and the remedy never said.
    /// </summary>
    /// <param name="how">What the file is or names: a link cycle, a path that leads nowhere, a link, a directory.</param>
    [Theory]
    [InlineData("cycle")]
    [InlineData("nowhere")]
    [InlineData("link")]
    [InlineData("directory")]
    public async Task ACopyWhoseCommonDirectoryLeadsNowhereItCanBeTold_IsRefusedAtTheDoorToGit_TheCopyRefusedWithTheRemedy(string how)
    {
        using var temp = new TempDirectory();
        using var place = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = place.Combine("copy");
        var common = Path.Combine(copy, ".git", AgentIsolation.CommonDirectoryFile);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);

        Directory.CreateDirectory(copy);
        await harness.RunGitAsync(copy, ["init", "--quiet", "."], token);

        switch (how)
        {
            case "link":
                Directory.CreateDirectory(place.Combine("elsewhere"));
                TestLinks.DirectoryLink(common, place.Combine("elsewhere"));
                break;
            case "directory":
                Directory.CreateDirectory(common);
                break;
            default:
                await File.WriteAllTextAsync(common, "loop\n", token);
                break;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness, new CommonDirectoryLooks(harness.FileSystem, how)).TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token));
        var said = $"git was not run in '{copy}', whose repository is its '.git': '{common}' has git keep the copy's history in the "
            + "repository it names, outside the copy. Remove what is there, then run again.";

        Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
    }

    /// <summary>
    /// A copy whose '.git' <c>commondir</c> could not be looked at - the device not ready - is the machine's failure, never
    /// the copy's: the copy unread, its legs unmeasured, naming why and what to wait for. Red where the door read a look it
    /// could not make as a file leading elsewhere: the legs failed, and the remedy of removing a file that may be sound.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseCommonDirectoryCouldNotBeLookedAt_IsUnread_ItsLegsUnmeasured()
    {
        using var temp = new TempDirectory();
        using var place = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = place.Combine("copy");
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);

        Directory.CreateDirectory(copy);
        await harness.RunGitAsync(copy, ["init", "--quiet", "."], token);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness, new CommonDirectoryLooks(harness.FileSystem, "unread")).TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token));

        Assert.Equal(
            (LegExit.InputsMoved, true, $"git was not run in '{copy}': what its '.git' is could not be looked at: The device is not ready. Run again once it can be read."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(LegVerdict.Unmeasured, Verdicts.ForFailure(refused)?.Verdict);
    }

    /// <summary>
    /// The machine's file system, but that a look at a '.git' directory's <c>commondir</c> fails where <paramref name="how"/> is
    /// <c>unread</c> (the device not ready), and following the links to what it names - a path ending at <c>loop</c> -
    /// meets a link cycle (<c>cycle</c>) or a path leading nowhere for any process (<c>nowhere</c>).
    /// </summary>
    private sealed class CommonDirectoryLooks(IFileSystem inner, string how) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path)
            => how == "unread" && path.EndsWith(Path.Combine(".git", AgentIsolation.CommonDirectoryFile), StringComparison.Ordinal) ? throw new IOException("The device is not ready.") : base.KindOf(path);

        public override string ResolveLinks(string path)
            => string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), "loop", StringComparison.Ordinal)
                ? how switch
                {
                    "cycle" => throw new LinkCycleException(path, path),
                    "nowhere" => throw new NoPathException($"'{path}' leads nowhere a process can reach"),
                    _ => base.ResolveLinks(path),
                }
                : base.ResolveLinks(path);
    }

    /// <summary>
    /// A linked worktree, git keeping its own outside it, given only a HEAD to move: as a copy, it is refused at its door to
    /// git - its HEAD left where it was, the copy refused (13), a refusal of the run, naming its '.git' with the remedy - and
    /// through the git client alone,
    /// which is given a repository, its HEAD is moved; either way nothing is removed where git keeps it: nothing of this
    /// tool's is kept outside a copy, so nothing there is its to remove. Red where the copy's HEAD was moved in a repository
    /// that is not the copy's, and where the take asked to remove what git keeps outside, held from the copy's root, which it
    /// is not below.
    /// </summary>
    [Theory]
    [InlineData("copy")]
    [InlineData("repository")]
    public async Task ALinkedWorktreeGivenOnlyAHeadToMove_IsRefusedAsACopy_AndNothingRemovedWhereGitKeepsItOutside(string given)
    {
        using var temp = new TempDirectory();
        using var theirs = new TempDirectory();
        using var place = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = place.Combine("copy");
        var git = Path.Combine(copy, ".git");
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);

        await harness.RunGitAsync(theirs.Path, ["clone", "--quiet", temp.Path, "."], token);
        await harness.RunGitAsync(theirs.Path, ["worktree", "add", "--quiet", "-b", "linked", copy, "HEAD~1"], token);

        var before = await HeadAsync(harness, copy, token);
        var kept = Path.GetFullPath(Path.Combine(copy, (await GitAsync(harness, copy, token, "rev-parse", "--git-path", "dssharness-incoming")).Trim()));
        var earlier = Path.Combine(kept, "earlier.pack");
        Directory.CreateDirectory(kept);
        await File.WriteAllTextAsync(earlier, "earlier", token);

        if (given == "copy")
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(
                () => SyncKit.Transport(harness).TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token));
            var said = $"git was not run in '{copy}', whose repository is its '.git': Could not find a part of the path '{git}': '{git}' is "
                + "no directory. Remove what is there, then run again.";

            Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
            Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
            Assert.Equal(before, await HeadAsync(harness, copy, token));
        }
        else
        {
            var moved = await harness.GitClient.TakeHistoryAsync(copy, new GitHistoryTaken(wanted, null, null), token);

            Assert.Equal((true, (string?)null), (moved.Moved, moved.LeftAside));
            Assert.Equal(wanted.Commit, await HeadAsync(harness, copy, token));
        }

        Assert.Equal("earlier", await File.ReadAllTextAsync(earlier, token));
    }

    /// <summary>
    /// What is sent as a pack and is none is not taken: the copy's HEAD stays where it was, nothing of it is left aside,
    /// and the failure says, in git's own words, why.
    /// </summary>
    [Fact]
    public async Task WhatIsSentAsAPackAndIsNone_IsNotTaken_AndHeadStaysWhereItWas()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var before = await HeadAsync(harness, temp.Path, token);
        var wanted = new GitHistoryWanted(new string('c', 40), Whole: false, "sha1", []);
        var name = new string('d', 40);

        await harness.GitClient.ReceiveHistoryAsync(temp.Path, name, 0, "not a pack"u8.ToArray(), token);

        var failed = await Assert.ThrowsAsync<HarnessException>(
            () => harness.GitClient.TakeHistoryAsync(temp.Path, new GitHistoryTaken(wanted, name, null), token));

        Assert.StartsWith($"Could not take the history sent to '{temp.Path}': ", failed.Message, StringComparison.Ordinal);
        Assert.Equal(before, await HeadAsync(harness, temp.Path, token));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, ".git", "dssharness-incoming")));
    }

    /// <summary>
    /// A pack that leaves out what the repository taking it does not hold is taken and found short: every object the
    /// commit names is walked before HEAD names it, so HEAD stays where it was, and the repository records its history
    /// as stopping nowhere it did not before.
    /// </summary>
    [Fact]
    public async Task APackThatLeavesOutWhatTheCopyDoesNotHold_IsFoundShort_BeforeHeadIsMoved()
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);

        var earlier = await HeadAsync(harness, temp.Path, token);

        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
        await harness.CommitAllAsync(temp.Path, "add c", token);

        // Packed as for a repository that holds the commit before, and handed to one that holds nothing.
        var wanted = (await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token))!;
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, earlier, scratch.Path, token);

        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);
        await harness.GitClient.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);

        var failed = await Assert.ThrowsAsync<HarnessException>(
            () => harness.GitClient.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, earlier), token));

        Assert.Contains($"does not hold all that {wanted.Commit} names after taking what it was sent, so its HEAD was left where it was", failed.Message, StringComparison.Ordinal);
        Assert.Null(await harness.GitClient.ResolveCommitAsync(bare.Path, "HEAD", token));

        // What it took stays, recorded as what it is - a commit with no parent here - so nothing later reads it as damage;
        // and it is not read as held, since what the commit names is not all there.
        Assert.Equal([wanted.Commit], await File.ReadAllLinesAsync(Path.Combine(bare.Path, ".git", "shallow"), token));
        Assert.False((await harness.GitClient.ReadHistoryAsync(bare.Path, wanted, token)).Holds);

        // Sent again with nothing left out, it is taken.
        var whole = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, scratch.Combine("whole"), token);

        await harness.GitClient.ReceiveHistoryAsync(bare.Path, whole.Name, 0, await File.ReadAllBytesAsync(whole.File, token), token);

        var moved = await harness.GitClient.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, whole.Name, null), token);

        Assert.True(moved.Moved);
        Assert.Null(moved.LeftAside);
        Assert.Equal(wanted.Commit, await HeadAsync(harness, bare.Path, token));
        Assert.Equal("1", (await GitAsync(harness, bare.Path, token, "rev-list", "--count", "HEAD")).Trim());

        // And a take naming a pack that was never sent says that, not that git found one cut short.
        var missing = await Assert.ThrowsAsync<HarnessException>(
            () => harness.GitClient.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, new string('f', 40), null), token));

        Assert.Contains("is not where it was kept", missing.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What arrives from another machine as the name of a git object is one - whole, and nothing else - before it
    /// reaches a command line or a file's name, or is refused.
    /// </summary>
    [Theory]
    [InlineData("HEAD")]
    [InlineData("--upload-pack=x")]
    [InlineData("abc123")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("../../aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("")]
    public async Task WhatIsNotTheWholeNameOfAnObject_IsRefusedBeforeItReachesGit(string name)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var whole = new string('a', 40);

        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "."], token);

        Assert.False(GitObjectId.IsWhole(name));
        Assert.True(GitObjectId.IsWhole(whole));
        Assert.True(GitObjectId.IsWhole(new string('0', 64)));

        async Task RefusedAsync(Func<Task> asked)
            => Assert.Equal(HarnessExit.HostUnavailable, (await Assert.ThrowsAsync<HarnessException>(asked)).ExitCode);

        await RefusedAsync(() => harness.GitClient.ReceiveHistoryAsync(temp.Path, name, 0, [1], token));
        await RefusedAsync(() => harness.GitClient.ReadHistoryAsync(temp.Path, new GitHistoryWanted(name, false, "sha1", []), token));
        await RefusedAsync(() => harness.GitClient.ReadHistoryAsync(temp.Path, new GitHistoryWanted(whole, false, "sha1", [name]), token));
        await RefusedAsync(() => harness.GitClient.TakeHistoryAsync(temp.Path, new GitHistoryTaken(new GitHistoryWanted(name, false, "sha1", []), null, null), token));
        await RefusedAsync(() => harness.GitClient.TakeHistoryAsync(temp.Path, new GitHistoryTaken(new GitHistoryWanted(whole, false, "sha1", []), name, null), token));
        await RefusedAsync(() => harness.GitClient.TakeHistoryAsync(temp.Path, new GitHistoryTaken(new GitHistoryWanted(whole, false, "sha1", []), null, name), token));
        await RefusedAsync(() => harness.GitClient.TakeHistoryAsync(temp.Path, new GitHistoryTaken(new GitHistoryWanted(whole, false, "sha1", [name]), null, null), token));
        await RefusedAsync(() => harness.GitClient.PackHistoryAsync(temp.Path, new GitHistoryWanted(name, false, "sha1", []), null, temp.Combine("out"), token));
        await RefusedAsync(() => harness.GitClient.PackHistoryAsync(temp.Path, new GitHistoryWanted(whole, false, "sha1", []), name, temp.Combine("out"), token));

        Assert.False(Directory.Exists(Path.Combine(temp.Path, ".git", "dssharness-incoming")));
    }

    /// <summary>
    /// A request for a copy's history that arrives in part, or says how much is asked in a word this build does not
    /// know, is refused by the far side and changes nothing: read as less, the copy's HEAD would be left where the
    /// sync then says it is not.
    /// </summary>
    [Fact]
    public async Task ARequestForHistoryTheFarSideCannotRead_IsRefused_AndChangesNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var head = await HeadAsync(harness, temp.Path, token);
        var other = new string('e', 40);

        string[] Ask(string operation, params string[] operands) => ["sync-serve", operation, SyncServe.OperandsFollow, temp.Path, .. operands];

        var short_ = await CliRunner.RunAsync(Ask(SyncServe.Inspect, other, GitHistoryWanted.HeadOnly), token);
        var unknown = await CliRunner.RunAsync(Ask(SyncServe.Inspect, other, "everything", "sha1", "0"), token);
        var noCommit = await CliRunner.RunAsync(Ask(SyncServe.TakeHistory, SyncServe.Nothing, SyncServe.Nothing), token);
        var noName = await CliRunner.RunAsync(Ask(SyncServe.TakeHistory, SyncServe.Nothing, SyncServe.Nothing, "HEAD", GitHistoryWanted.HeadOnly, "sha1", "0"), token);
        var noTag = await CliRunner.RunAsync(Ask(SyncServe.Inspect, other, GitHistoryWanted.Full, "sha1", "0", "v1"), token);
        var noStops = await CliRunner.RunAsync(Ask(SyncServe.Inspect, other, GitHistoryWanted.Full, "sha1", "2", other), token);
        var noNameOfATag = await CliRunner.RunAsync(Ask(SyncServe.Inspect, other, GitHistoryWanted.Full, "sha1", "0", "../../config", other), token);
        var noOffset = await CliRunner.RunAsync(Ask(SyncServe.HistoryPiece, other, "start", FileContentHash.Of([1]), Convert.ToBase64String([1])), token);
        var noHash = await CliRunner.RunAsync(Ask(SyncServe.HistoryPiece, other, "0", Convert.ToBase64String([1])), token);
        var noFormat = await CliRunner.RunAsync(Ask(SyncServe.InitRepository, "--template=/elsewhere"), token);

        foreach (var refused in new[] { short_, unknown, noCommit, noName, noTag, noStops, noNameOfATag, noOffset, noHash, noFormat })
        {
            Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
            Assert.Contains("The two ends are different builds.", refused.StandardError, StringComparison.Ordinal);
        }

        Assert.Contains("The history asked of the copy arrived in a shape this build cannot read", unknown.StandardError, StringComparison.Ordinal);
        Assert.Contains("'../../config' is no name of a tag", noNameOfATag.StandardError, StringComparison.Ordinal);
        Assert.Contains("was given no commit to take", noCommit.StandardError, StringComparison.Ordinal);
        Assert.Contains("'HEAD' is not the whole name of a git object", noName.StandardError, StringComparison.Ordinal);
        Assert.Contains("'start' is not how many bytes of a pack came before a piece of it", noOffset.StandardError, StringComparison.Ordinal);
        Assert.Contains(
            "The piece of a pack of history to keep arrived in a shape this build cannot read: 3 argument(s) after the copy's root, where a piece is "
                + "its pack's name, the bytes before it, its hash and its content.",
            noHash.StandardError,
            StringComparison.Ordinal);
        Assert.Contains("'--template=/elsewhere' is not how a git repository names its objects", noFormat.StandardError, StringComparison.Ordinal);
        Assert.Equal(head, await HeadAsync(harness, temp.Path, token));

        static SyncInspectAnswer Answered(DssHarness.Core.Processes.ProcessResult result)
            => SyncServe.ReadAnswer<SyncInspectAnswer>(
                result.StandardOutput.Split('\n').Single(line => line.StartsWith(SyncServe.AnswerPrefix, StringComparison.Ordinal)).TrimEnd('\r'))!;

        // One it can read is answered: where HEAD stands, and that it holds nothing of a commit it has never seen.
        var asked = await CliRunner.RunAsync(Ask(SyncServe.Inspect, other, GitHistoryWanted.HeadOnly, "sha1", "0"), token);
        var held = Answered(asked).Repository;

        Assert.Equal(HarnessExit.Success, asked.ExitCode);
        Assert.Equal(head, held!.Head);
        Assert.False(held.Holds);
        Assert.NotNull(held.Branch);

        // Asked of the commit its HEAD names, it holds it; asked with no commit at all - a tree that has none yet - it
        // says where its own HEAD stands and nothing more; and a directory that is no repository has none to speak of.
        Assert.True(Answered(await CliRunner.RunAsync(Ask(SyncServe.Inspect, head!, GitHistoryWanted.HeadOnly, "sha1", "0"), token)).Repository!.Holds);

        var none = Answered(await CliRunner.RunAsync(Ask(SyncServe.Inspect, SyncServe.Nothing, GitHistoryWanted.HeadOnly, "sha1", "0"), token)).Repository!;

        Assert.Equal((head, false), (none.Head, none.Holds));

        Directory.CreateDirectory(temp.Combine("build", "plain"));

        Assert.Null(Answered(await CliRunner.RunAsync(
            ["sync-serve", SyncServe.Inspect, SyncServe.OperandsFollow, temp.Combine("build", "plain"), other, GitHistoryWanted.HeadOnly, "sha1", "0"],
            token)).Repository);
    }

    /// <summary>How much history a copy is given is one of two words; any other is refused, saying both.</summary>
    [Theory]
    [InlineData(GitHistoryWanted.HeadOnly, true)]
    [InlineData(GitHistoryWanted.Full, true)]
    [InlineData("none", false)]
    [InlineData("Full", false)]
    [InlineData("", false)]
    public void HowMuchHistoryACopyIsGiven_IsOneOfTwoWords(string history, bool allowed)
    {
        var problems = HarnessConfigValidator.Validate(new HarnessConfig { Sync = new SyncConfig { History = history } });

        if (allowed)
        {
            Assert.DoesNotContain(problems, problem => problem.Contains("sync.history", StringComparison.Ordinal));
            return;
        }

        Assert.Contains(
            $"sync.history must be 'head' (a copy is given the commit HEAD names) or 'full' (and every commit behind it), found '{history}'",
            problems);
    }

    /// <summary>
    /// A clone a sync takes over that is already at the tree's commit keeps its HEAD on the branch it is on: there is
    /// nothing to move, the takeover's list says nothing of HEAD, and nothing says it was detached.
    /// </summary>
    [Fact]
    public async Task ACloneAlreadyAtTheTreesCommit_KeepsItsHeadOnItsBranch_AndNothingIsSaidOfIt()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, copy], token);

            var branch = (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim();

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), token);

            Assert.Equal(branch, (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim());
            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.DoesNotContain("HEAD", harness.StandardError.ToString() + harness.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A clone given a commit no parent of which it holds has that commit recorded as where its history stops, and its
    /// own history reads as whole as it was: every commit of the branch it was on is still listed.
    /// </summary>
    [Fact]
    public async Task ACloneGivenACommitItHoldsNoParentOf_ReadsItsOwnHistoryAsWholeAsItWas()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, copy], token);

            var branch = (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim();
            var theirs = await GitAsync(harness, copy, token, "rev-list", branch);

            // Two commits on: the copy is given the second alone, and holds nothing of the first.
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "d.c"), "d\n", token);
            await harness.CommitAllAsync(temp.Path, "add d", token);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal("1", (await GitAsync(harness, copy, token, "rev-list", "--count", "HEAD")).Trim());
            Assert.Equal(theirs, await GitAsync(harness, copy, token, "rev-list", branch));
            Assert.True((await harness.GitClient.RunAsync(copy, ["fsck", "--connectivity-only"], cancellationToken: token)).Succeeded);

            // Which makes a shallow repository of one that was whole, as git reads it: said in the list of what taking it
            // over does, and again once it has happened, with what undoes it.
            var said = harness.StandardError.ToString();
            var mine = await HeadAsync(harness, temp.Path, token);

            Assert.True(await harness.GitClient.IsShallowAsync(copy, token));
            Assert.Contains(
                "its branches, tags and commits stay, and where it lacks the commit before that one, git reads it as a shallow "
                + "repository from then on, which 'git fetch --unshallow' there undoes",
                said,
                StringComparison.Ordinal);
            Assert.Contains(
                $"'{copy}' held every commit behind those it holds, and was given {mine} without the commits behind it: git reads it "
                + "as a shallow repository from here on, and a fetch there brings nothing from behind that commit until "
                + "'git fetch --unshallow' is run there.",
                said,
                StringComparison.Ordinal);

            // Said the once: it is a shallow repository already the next time.
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "e.c"), "e\n", token);
            await harness.CommitAllAsync(temp.Path, "add e", token);
            harness.StandardError.GetStringBuilder().Clear();

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.DoesNotContain("shallow repository", harness.StandardError.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A take found short in a repository that held every commit behind its own says, with what it lacked, that git reads
    /// the repository as a shallow one from here on: what it took stays, recorded as where its history stops, and the
    /// take that failed is the only one that could say so.
    /// </summary>
    [Fact]
    public async Task ATakeFoundShortInARepositoryThatWasWhole_SaysGitReadsItAsShallowFromHereOn()
    {
        using var temp = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, copy], token);

            var held = await HeadAsync(harness, copy, token);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "y.c"), "y\n", token);
            await harness.CommitAllAsync(temp.Path, "add y", token);

            var between = await HeadAsync(harness, temp.Path, token);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "z.c"), "z\n", token);
            await harness.CommitAllAsync(temp.Path, "add z", token);

            var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
            var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, between, scratch.Path, token);

            await harness.GitClient.ReceiveHistoryAsync(copy, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);

            var failed = await Assert.ThrowsAsync<HarnessException>(
                () => harness.GitClient.TakeHistoryAsync(copy, new GitHistoryTaken(wanted, pack.Name, between), token));

            Assert.Contains($"does not hold all that {wanted.Commit} names after taking what it was sent", failed.Message, StringComparison.Ordinal);
            Assert.Contains(
                $"'{copy}' held every commit behind those it holds, and was given {wanted.Commit} without the commits behind it: git reads it as a shallow repository from here on",
                failed.Message,
                StringComparison.Ordinal);
            Assert.Equal(held, await HeadAsync(harness, copy, token));
            Assert.True(await harness.GitClient.IsShallowAsync(copy, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Every copy made from one reading that lacks the same of its history is sent one pack, made once: a sweep's workers
    /// were each packed the same commit. It is kept in the tree's own git directory - on the volume that holds the
    /// repository, never a temporary directory a system may keep in memory - recorded as this process's, and removed
    /// with the reading; and what a new copy keeps of it is counted from that same pack.
    /// </summary>
    [Fact]
    public async Task EveryCopyOfOneReading_IsSentOnePack_MadeOnceInTheTreesGitDirectory_AndRemovedWithTheReading()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var git = new InterceptingGitClient(harness.GitClient);
        var service = SyncKit.Service(harness, git: git);
        var first = SyncKit.CopyPath(temp);
        var second = SyncKit.CopyPath(temp);
        var own = Path.Combine(temp.Path, ".git");

        try
        {
            using (var reading = await service.ReadSourceAsync(temp.Path, token))
            {
                // Read, nothing is packed: only a copy that lacks something of the commit has it packed.
                Assert.Empty(Directory.GetFileSystemEntries(own, "dssharness-history-*"));

                var counted = await reading.NewCopyHistoryBytesAsync(token);

                await service.SyncAsync(reading, SyncKit.Transport(harness), first, new SyncOptions(), token);
                await service.SyncAsync(reading, SyncKit.Transport(harness), second, new SyncOptions(), token);

                Assert.Equal(new string?[] { null }, git.Packed);

                var kept = Assert.Single(Directory.GetDirectories(own, "dssharness-history-*"));
                var pack = Assert.Single(Directory.GetFiles(kept, "*.pack"));

                Assert.Equal(new FileInfo(pack).Length, counted);
                Assert.True(File.Exists(kept + ".owner.json"));
                Assert.Contains($"\"processId\": {Environment.ProcessId}", await File.ReadAllTextAsync(kept + ".owner.json", token), StringComparison.Ordinal);

                // Read as the release before this one reads it, strictly; the system of its process kept beside it.
                var owner = ReleasedRecordsTests.ReadBy072<HistoryOwnerOf072>(kept + ".owner.json");
                Assert.Equal(
                    harness.Identity.CurrentSystem,
                    RecordedSystems.Read(harness.FileSystem, kept + ".owner.json").Of(new DssHarness.Core.Sync.HistoryPacks.Owner(owner.Machine, owner.ProcessId, owner.ProcessStamp)));
                Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, first, token));
                Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, second, token));

                // A copy this tool made was never a whole repository, so nothing is said of it being a shallow one.
                Assert.DoesNotContain("shallow repository", harness.StandardError.ToString(), StringComparison.Ordinal);
            }

            Assert.Empty(Directory.GetFileSystemEntries(own, "dssharness-history-*"));

            // And the tree is as clean as it was: nothing kept there shows to git.
            Assert.Equal(string.Empty, (await GitAsync(harness, temp.Path, token, "status", "--porcelain")).Trim());
        }
        finally
        {
            SyncKit.DeleteIfPresent(first);
            SyncKit.DeleteIfPresent(second);
        }
    }

    /// <summary>
    /// Copies of one reading that lack different things of its history are each sent their own pack: one made for a
    /// copy that holds an earlier commit leaves out what that commit gives it, and is no pack for a copy that holds
    /// nothing.
    /// </summary>
    [Fact]
    public async Task CopiesOfOneReadingThatLackDifferentThings_AreEachSentTheirOwnPack()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var git = new InterceptingGitClient(harness.GitClient);
        var service = SyncKit.Service(harness, git: git);
        var behind = SyncKit.CopyPath(temp);
        var made = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), behind, new SyncOptions(), token);

            var earlier = await HeadAsync(harness, temp.Path, token);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);
            git.Packed.Clear();

            using var reading = await service.ReadSourceAsync(temp.Path, token);

            // The one that holds the earlier commit first: its pack is the smaller, and a new copy given it would be short.
            await service.SyncAsync(reading, SyncKit.Transport(harness), behind, new SyncOptions(), token);
            await service.SyncAsync(reading, SyncKit.Transport(harness), made, new SyncOptions(), token);

            Assert.Equal(new[] { earlier, null }, git.Packed);

            foreach (var copy in new[] { behind, made })
            {
                Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
                Assert.Equal("c\n", await GitAsync(harness, copy, token, "show", "HEAD:src/c.c"));
                Assert.Equal("a\n", await GitAsync(harness, copy, token, "show", "HEAD:src/a.c"));
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(behind);
            SyncKit.DeleteIfPresent(made);
        }
    }

    /// <summary>
    /// A clone taken over under <c>sync.history: full</c> is given every commit behind the tree's, so nothing says it
    /// may become a shallow repository - not the refusal, not the list of what taking it over does - and it does not.
    /// </summary>
    [Fact]
    public async Task ACloneTakenOverWithTheWholeHistoryAsked_IsToldNothingOfBecomingShallow_AndDoesNot()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token, new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, copy], token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "d.c"), "d\n", token);
            await harness.CommitAllAsync(temp.Path, "add d", token);

            var refused = await Assert.ThrowsAsync<HarnessException>(
                () => service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token));

            Assert.Contains("no branch, tag or commit of it is changed.", refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("shallow", refused.Message, StringComparison.Ordinal);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), token);

            Assert.DoesNotContain("shallow", harness.StandardError.ToString(), StringComparison.Ordinal);
            Assert.False(await harness.GitClient.IsShallowAsync(copy, token));
            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// What a sync that was killed left packed in the tree's git directory is removed by the next reading that packs,
    /// with the record that it was that process's: nothing else ever would. What a process still running holds is left,
    /// as is what another machine recorded, which cannot be asked, and what a record that cannot be read names, which is
    /// said - and what a record names whose systems file beside it does not read, said naming that file.
    /// </summary>
    [Fact]
    public async Task WhatAKilledSyncLeftPacked_IsRemovedByTheNextReadingThatPacks_AndALiveProcesssIsLeft()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var identity = Substitute.For<IProcessIdentity>();

        identity.CurrentMachine.Returns("here");
        identity.CurrentId.Returns(11);
        identity.Current.Returns("eleven");
        identity.IsAlive(7, Arg.Any<string?>()).Returns(false);
        identity.IsAlive(8, Arg.Any<string?>()).Returns(true);

        var service = SyncKit.Service(harness, identity: identity);
        var copy = SyncKit.CopyPath(temp);
        var own = Path.Combine(temp.Path, ".git");

        string Left(string name, string record)
        {
            var directory = Path.Combine(own, $"dssharness-history-{name}");

            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "history-left.pack"), "left");
            File.WriteAllText(directory + ".owner.json", record);

            return directory;
        }

        var dead = Left("dead", "{ \"machine\": \"here\", \"processId\": 7, \"processStamp\": \"seven\" }");
        var live = Left("live", "{ \"machine\": \"here\", \"processId\": 8 }");
        var away = Left("away", "{ \"machine\": \"elsewhere\", \"processId\": 7 }");
        var torn = Left("torn", "{ \"machine\": ");
        var sided = Left("sided", "{ \"machine\": \"here\", \"processId\": 7, \"processStamp\": \"seven\" }");
        File.WriteAllText(sided + ".owner.json.systems", "not json");

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.False(Directory.Exists(dead));
            Assert.False(File.Exists(dead + ".owner.json"));

            foreach (var kept in new[] { live, away, torn, sided })
            {
                Assert.True(File.Exists(Path.Combine(kept, "history-left.pack")), kept);
                Assert.True(File.Exists(kept + ".owner.json"), kept);
            }

            Assert.Contains(
                $"The packs '{torn}.owner.json' records, which an earlier sync left in '{own}', could not be cleared:",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);

            // The systems file beside a record that reads is named itself, with what removing it does, never as the record.
            Assert.Contains(
                $"'{sided}.owner.json.systems', beside '{sided}.owner.json', does not read as this build writes it:",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);
            Assert.Contains(
                $"{BesideRecord.Removing(RecordedSystems.Kind)} The packs '{sided}.owner.json' records, which an earlier sync left in '{own}', were left.",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);

            // Its own is gone with its reading, and the record of it named this process.
            Assert.Equal(4, Directory.GetDirectories(own, "dssharness-history-*").Length);
            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// What a take puts among a repository's own packs is the pack and its index, under the name git gives it, and
    /// nothing of git's temporary: read where it was kept, a take stopped part way leaves nothing there for nothing to
    /// clear. The same pack sent again is the repository's own as it stands, and an index a stopped take left with no
    /// pack - which git passes over - is replaced by the take that follows.
    /// </summary>
    [Fact]
    public async Task WhatATakePutsAmongARepositorysOwn_IsThePackAndItsIndex_AndAnIndexLeftWithNoPackIsReplaced()
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, scratch.Path, token);
        var among = Path.Combine(bare.Path, ".git", "objects", "pack");

        async Task<GitHeadMoved> TakeAsync()
        {
            await harness.GitClient.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);

            return await harness.GitClient.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token);
        }

        List<string> Own() => [.. Directory.GetFiles(among).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);

        Assert.True((await TakeAsync()).Moved);

        var own = Own();

        Assert.Contains($"pack-{pack.Name}.pack", own);
        Assert.Contains($"pack-{pack.Name}.idx", own);
        Assert.All(own, name => Assert.StartsWith($"pack-{pack.Name}.", name, StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(bare.Path, ".git", "dssharness-incoming")));

        // Sent and taken again, it is the repository's own as it stands, and its HEAD where it was.
        var again = await TakeAsync();

        Assert.False(again.Moved);
        Assert.Null(again.LeftAside);
        Assert.Equal(own, Own());

        // As a take stopped between the index and the pack left it: git reads the repository as holding nothing of it.
        var stopped = Path.Combine(among, $"pack-{pack.Name}.pack");

        File.SetAttributes(stopped, FileAttributes.Normal);
        File.Delete(stopped);
        Assert.False((await harness.GitClient.RunAsync(bare.Path, ["cat-file", "-e", wanted.Commit!], cancellationToken: token)).Succeeded);

        await TakeAsync();

        Assert.Equal(own, Own());
        Assert.Equal(wanted.Commit, await HeadAsync(harness, bare.Path, token));
        Assert.True((await harness.GitClient.RunAsync(bare.Path, ["fsck", "--connectivity-only"], cancellationToken: token)).Succeeded);
    }

    /// <summary>
    /// Every file the git client acts on itself in carrying a history is acted on through the file system, never around
    /// it: the directory a pack is made in, the file git's pack is written into as git writes it, and that file named by
    /// what it holds; the place its pieces are kept cleared for the first,
    /// held from the copy's root, and each piece kept in its directory of pieces held so; those pieces held again and joined
    /// into the pack through its directory held, the pack looked for before git is started to take it, then the place
    /// among the repository's own made, each part looked for, what an earlier take left
    /// in its place removed and the part put there, in that order; and the record of where history stops written through
    /// its directory held by the file system. Red where any of them goes around it (GitClient.PackHistoryAsync,
    /// ReceiveHistoryAsync, PlaceAsync - its first look and its parts' alike - PutAmongAsync, WriteShallow).
    /// </summary>
    [Fact]
    public async Task EveryFileTheGitClientActsOnInCarryingAHistory_IsActedOnThroughTheFileSystem()
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var packed = new GitClientTests.RecordsScratch(harness.FileSystem, scratch.Path);
        var taken = new GitClientTests.RecordsScratch(harness.FileSystem, bare.Path);
        var packing = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: packed, localVariables: harness.LocalVariables);
        var taking = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: taken, localVariables: harness.LocalVariables);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);

        var pack = await packing.PackHistoryAsync(temp.Path, wanted, null, scratch.Combine("out"), token);
        var bytes = await File.ReadAllBytesAsync(pack.File, token);
        var incoming = ".git/dssharness-incoming";
        var kept = $"{incoming}/{pack.Name}";
        var own = $".git/objects/pack/pack-{pack.Name}";

        Assert.Equal(new FileInfo(pack.File).Length, pack.Bytes);
        Assert.Superset(
            new HashSet<(string, string)> { ("CreateDirectory", "out"), ("OpenToWrite", "out/history.pack.writing"), ("ReplaceFileAsync", $"out/history-{pack.Name}.pack") },
            packed.Done);

        await taking.ReceiveHistoryAsync(bare.Path, pack.Name, 0, bytes[..1], token);
        await taking.ReceiveHistoryAsync(bare.Path, pack.Name, 1, bytes[1..], token);

        Assert.Superset(new HashSet<(string, string)> { ("Hold", ".git"), ("Hold", kept) }, taken.Done);
        Assert.DoesNotContain(taken.Done, done => done.Done is "OpenForAppend" or "CreateDirectory" or "FileExists");

        taken.Done.Clear();
        taken.InOrder.Clear();
        var moved = await taking.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token);

        Assert.True(moved.Moved);

        // The pack looked for where it was kept before git is started, then the place among the repository's own made and
        // each part looked for as it is put there - the pack among them: two looks at the pack, told apart by their order.
        (string, string)[] placing =
        [
            ("FileExists", kept + ".pack"),
            ("CreateDirectory", ".git/objects/pack"),
            ("FileExists", kept + ".idx"),
            ("FileExists", kept + ".rev"),
            ("FileExists", kept + ".pack"),
        ];
        Assert.Equal(placing, taken.InOrder.Where(done => placing.Contains(done)));
        Assert.Superset(
            new HashSet<(string, string)>
            {
                ("FileExists", kept + ".pack"),
                ("CreateDirectory", ".git/objects/pack"),
                ("FileExists", own + ".idx"),
                ("FileExists", kept + ".idx"),
                ("DeleteFile", own + ".idx"),
                ("ReplaceFileAsync", own + ".idx"),
                ("DeleteFile", own + ".pack"),
                ("ReplaceFileAsync", own + ".pack"),
                ("Hold", ".git"),
                ("Hold", kept),
                ("Hold", incoming),
            },
            taken.Done);
        Assert.DoesNotContain(("DeleteDirectory", incoming), taken.Done);

        // The whole history taken after, nothing records where it stops: the record removed.
        var whole = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: true, token);
        var all = await harness.GitClient.PackHistoryAsync(temp.Path, whole, null, scratch.Combine("all"), token);
        await taking.ReceiveHistoryAsync(bare.Path, all.Name, 0, await File.ReadAllBytesAsync(all.File, token), token);
        await taking.TakeHistoryAsync(bare.Path, new GitHistoryTaken(whole, all.Name, null), token);

        Assert.False(File.Exists(Path.Combine(bare.Path, ".git", "shallow")));
    }

    /// <summary>
    /// The record of where history stops is written as every file git guards with a lock whose bytes the tool made is, by
    /// git's own protocol through its directory held (GitLockFile): its staging written beside it and renamed to its lock,
    /// the lock renamed over it - and, once nothing records where history stops, the record removed under the lock and the
    /// lock let go - each through the directory the file system holds, and nothing of the write's own left beside it. Red
    /// where the record is written by its path, past git's lock, around the held directory, or its staging, lock or record
    /// is left (GitClient.WriteShallow, GitLockFile.Put).
    /// </summary>
    [Fact]
    public async Task WhereHistoryStops_IsWrittenByGitsLockProtocol_ThroughItsDirectoryHeld()
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var acts = new ActsOn("shallow");
        var taking = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: new HeldThrough(harness.FileSystem, acts), localVariables: harness.LocalVariables);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, scratch.Combine("one"), token);
        var git = Path.Combine(bare.Path, ".git");
        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);

        await taking.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);
        await taking.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token);

        Assert.Equal(
            [
                "rename shallow.harness-sync shallow.lock replace:False",
                "rename shallow.lock shallow replace:True",
                "remove shallow.harness-sync.taken",
            ],
            acts.Done);
        Assert.Equal(wanted.Commit + "\n", await File.ReadAllTextAsync(Path.Combine(git, "shallow"), token));
        Assert.Equal(["shallow"], Directory.EnumerateFiles(git, "shallow*").Select(Path.GetFileName));

        acts.Done.Clear();
        var whole = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: true, token);
        var all = await harness.GitClient.PackHistoryAsync(temp.Path, whole, null, scratch.Combine("all"), token);
        await taking.ReceiveHistoryAsync(bare.Path, all.Name, 0, await File.ReadAllBytesAsync(all.File, token), token);
        await taking.TakeHistoryAsync(bare.Path, new GitHistoryTaken(whole, all.Name, null), token);

        Assert.Equal(
            [
                "rename shallow.harness-sync shallow.lock replace:False",
                "remove shallow",
                "remove shallow.lock",
                "remove shallow.harness-sync.taken",
            ],
            acts.Done);
        Assert.Empty(Directory.EnumerateFiles(git, "shallow*"));
    }

    /// <summary>
    /// A take ended where it stood between renaming the staging of where history stops to its lock and the lock over it - its
    /// process killed, as a dropped connection kills a host's tool - stops no take after it: the lock it left is proved its
    /// own by the record it wrote first, and the next take lets it go and writes the record; left, every sync after was
    /// refused, taking it for a git's at work there, until somebody removed it by hand. Red where the record is not written,
    /// or the next take does not read it (GitLockFile.Put, GitLockFile.LetGoOwnLeft).
    /// </summary>
    [Fact]
    public async Task ATakeEndedBetweenTheRenamesOfWhereHistoryStops_LeavesALockTheNextTakeLetsGo()
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, scratch.Path, token);
        var shallow = Path.Combine(bare.Path, ".git", "shallow");
        var ended = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: new HeldThrough(harness.FileSystem, new FailingRename("shallow.lock", () => new StoppedException())), localVariables: harness.LocalVariables);
        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);
        await ended.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);

        await Assert.ThrowsAsync<StoppedException>(() => ended.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token));

        Assert.True(File.Exists(shallow + ".lock"));
        Assert.True(File.Exists(shallow + ".harness-sync.taken"));

        await harness.GitClient.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);
        await harness.GitClient.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token);

        Assert.Equal(wanted.Commit + "\n", await File.ReadAllTextAsync(shallow, token));
        Assert.Equal(["shallow"], Directory.EnumerateFiles(Path.GetDirectoryName(shallow)!, "shallow*").Select(Path.GetFileName));
    }

    /// <summary>
    /// A rename of the lock over where history stops the system refuses fails the take in its words, and lets go the lock it
    /// took and its record, so no git meets a lock nothing holds; one that cannot be let go either is said beside why the
    /// take failed, never in its place - the lock and its record left, the next take's to let go. Red where a removal's
    /// failure takes the place of the first, or the lock is left unsaid (GitLockFile.Put).
    /// </summary>
    /// <param name="lockRemovable">Whether the lock the take took can be removed.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARenameOverWhereHistoryStopsRefused_SaysWhy_AndLetsGoTheLockItTook_OrSaysItLeftIt(bool lockRemovable)
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var wanted = await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token);
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, scratch.Path, token);
        var shallow = Path.Combine(bare.Path, ".git", "shallow");
        var native = new FailingRename("shallow.lock", () => new IOException("the system refused the rename"), lockRemovable ? null : "shallow.lock");
        var taking = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: new HeldThrough(harness.FileSystem, native), localVariables: harness.LocalVariables);
        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);
        await taking.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);

        var failed = await Assert.ThrowsAsync<HarnessException>(() => taking.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token));

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Equal(
            $"Could not write '{shallow}', where git records where history stops: the system refused the rename."
            + (lockRemovable
                ? string.Empty
                : $" '{shallow}.lock', which this write took, could not be let go either (the lock is held); its record beside it proves it "
                    + "this tool's, and the next write there lets it go."),
            failed.Message);
        string[] left = lockRemovable ? [] : ["shallow.harness-sync.taken", "shallow.lock"];

        Assert.Equal(
            left,
            Directory.EnumerateFiles(Path.GetDirectoryName(shallow)!, "shallow*").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Null(await harness.GitClient.ResolveCommitAsync(bare.Path, "HEAD", token));
    }

    /// <summary>
    /// A merge one parent of which the copy holds, and the other not, is where the copy's history stops: read as a
    /// commit with its parents there because one is, git would find the other missing and call the repository damaged.
    /// </summary>
    [Fact]
    public async Task AMergeOneParentOfWhichTheCopyHolds_IsWhereItsHistoryStops()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            var held = await HeadAsync(harness, temp.Path, token);

            await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "-b", "side"], token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "s.c"), "s\n", token);
            await harness.CommitAllAsync(temp.Path, "side", token);
            await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "--detach", held!], token);
            await harness.RunGitAsync(temp.Path, ["merge", "--quiet", "--no-ff", "-m", "merge side", "side"], token);

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            var merge = await HeadAsync(harness, temp.Path, token);

            Assert.Equal(merge, await HeadAsync(harness, copy, token));
            Assert.Equal("s\n", await GitAsync(harness, copy, token, "show", "HEAD:src/s.c"));
            Assert.Contains(merge!, await File.ReadAllLinesAsync(Path.Combine(copy, ".git", "shallow"), token));
            Assert.Equal("1", (await GitAsync(harness, copy, token, "rev-list", "--count", "HEAD")).Trim());
            Assert.True((await harness.GitClient.RunAsync(copy, ["fsck", "--connectivity-only"], cancellationToken: token)).Succeeded);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A merge already recorded as where a copy's history stops stays recorded so once one of its parents arrives and
    /// the other has not: left out because a parent is now there, git would walk on into the one that is not, and read
    /// the repository as damaged - from the record of where HEAD has been, though HEAD itself has moved on.
    /// </summary>
    [Fact]
    public async Task AMergeRecordedAsWhereHistoryStops_StaysRecorded_OnceOneOfItsParentsArrivesAndTheOtherHasNot()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            var root = await HeadAsync(harness, temp.Path, token);

            await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "-b", "side"], token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "s.c"), "s\n", token);
            await harness.CommitAllAsync(temp.Path, "side", token);
            await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "--detach", root!], token);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "p.c"), "p\n", token);
            await harness.CommitAllAsync(temp.Path, "first parent", token);

            var first = await HeadAsync(harness, temp.Path, token);

            await harness.RunGitAsync(temp.Path, ["merge", "--quiet", "--no-ff", "-m", "merge side", "side"], token);

            var merge = await HeadAsync(harness, temp.Path, token);

            // A copy made at the merge holds neither parent; put back at the first, it holds that one alone.
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);
            await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "--detach", first!], token);
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(first, await HeadAsync(harness, copy, token));
            Assert.Equal(
                new[] { first!, merge! }.Order(StringComparer.Ordinal),
                await File.ReadAllLinesAsync(Path.Combine(copy, ".git", "shallow"), token));
            Assert.True((await harness.GitClient.RunAsync(copy, ["fsck", "--connectivity-only"], cancellationToken: token)).Succeeded);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A clone on a branch that already names the tree's commit, given the commits behind it that it lacked, stays on
    /// its branch, and is not said to have left it: nothing of HEAD was moved, and what it was sent is what is said.
    /// </summary>
    [Fact]
    public async Task ACloneOnABranchAtTheTreesCommit_GivenWhatIsBehindIt_StaysOnItsBranch_AndIsNotSaidToHaveLeftIt()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token, new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);
            await harness.RunGitAsync(temp.Path, ["clone", "--quiet", "--depth", "1", new Uri(temp.Path).AbsoluteUri, copy], token);

            var branch = (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim();

            Assert.Equal("1", (await GitAsync(harness, copy, token, "rev-list", "--count", "HEAD")).Trim());

            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), token);

            Assert.Equal(branch, (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim());
            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));
            Assert.False(await harness.GitClient.IsShallowAsync(copy, token));
            Assert.Contains($"the HEAD of '{copy}' was this tree's already", harness.StandardOutput.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("is now detached", harness.StandardError.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("move     its git HEAD", harness.StandardError.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A commit the repository holds without its parents, recorded nowhere - what a take stopped part way leaves - does
    /// not break the history of one taken after it: where the history behind the commit taken cannot be walked, that
    /// commit is where history stops, and git reads the repository as whole.
    /// </summary>
    [Fact]
    public async Task ACommitHeldWithoutItsParentsAndRecordedNowhere_DoesNotBreakTheHistoryOfOneTakenAfterIt()
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);

        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
        await harness.CommitAllAsync(temp.Path, "add c", token);

        var left = (await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token))!;
        var stopped = await harness.GitClient.PackHistoryAsync(temp.Path, left, null, scratch.Combine("stopped"), token);

        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "d.c"), "d\n", token);
        await harness.CommitAllAsync(temp.Path, "add d", token);

        // As a take stopped after its pack was put among the repository's own, and before anything recorded it.
        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);

        var planted = Path.Combine(bare.Path, ".git", "objects", "pack", $"pack-{stopped.Name}.pack");

        Directory.CreateDirectory(Path.GetDirectoryName(planted)!);
        File.Copy(stopped.File, planted);
        await harness.RunGitAsync(bare.Path, ["index-pack", planted], token);

        var wanted = (await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token))!;
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, scratch.Combine("after"), token);

        await harness.GitClient.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);
        await harness.GitClient.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token);

        Assert.Equal(wanted.Commit, await HeadAsync(harness, bare.Path, token));
        Assert.Equal("1", (await GitAsync(harness, bare.Path, token, "rev-list", "--count", "HEAD")).Trim());
        Assert.Contains(wanted.Commit!, await File.ReadAllLinesAsync(Path.Combine(bare.Path, ".git", "shallow"), token));
    }

    /// <summary>
    /// A take found short from a copy that already stopped somewhere leaves the copy's HEAD and what it could read as
    /// they were: the commit it stopped at is still recorded, the one it took is recorded too, as a commit with no
    /// parent here, and its own history still reads.
    /// </summary>
    [Fact]
    public async Task ATakeFoundShort_LeavesACopyThatStoppedSomewhere_ReadingAsItDid()
    {
        using var temp = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            var held = await HeadAsync(harness, copy, token);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "y.c"), "y\n", token);
            await harness.CommitAllAsync(temp.Path, "add y", token);

            var between = await HeadAsync(harness, temp.Path, token);

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "z.c"), "z\n", token);
            await harness.CommitAllAsync(temp.Path, "add z", token);

            // Packed as for a copy that holds the commit between, which this one never saw.
            var wanted = (await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token))!;
            var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, between, scratch.Path, token);

            await harness.GitClient.ReceiveHistoryAsync(copy, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);
            await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.TakeHistoryAsync(copy, new GitHistoryTaken(wanted, pack.Name, between), token));

            Assert.Equal(held, await HeadAsync(harness, copy, token));
            Assert.Equal("1", (await GitAsync(harness, copy, token, "rev-list", "--count", "HEAD")).Trim());
            Assert.Equal(
                new[] { held!, wanted.Commit! }.Order(StringComparer.Ordinal),
                await File.ReadAllLinesAsync(Path.Combine(copy, ".git", "shallow"), token));

            // The sync after sends it whole, and it lands.
            await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(wanted.Commit, await HeadAsync(harness, copy, token));
            Assert.Equal("z\n", await GitAsync(harness, copy, token, "show", "HEAD:src/z.c"));
            Assert.Equal("y\n", await GitAsync(harness, copy, token, "show", "HEAD:src/y.c"));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A lock on the record of where history stops that some git holds, or left, is not written past: the take fails
    /// naming it and what to do, the lock is as it was, nothing of the take's own write is left, and HEAD stays where it
    /// was; the lock is looked for through the directory the file system holds (GitClient.WriteShallow, GitLockFile.Put).
    /// </summary>
    [Fact]
    public async Task ALockOnWhereHistoryStops_IsNeverWrittenPast_AndThisToolsOwnIsNeverLeftBehind()
    {
        using var temp = new TempDirectory();
        using var bare = new TempDirectory();
        using var scratch = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var wanted = (await harness.GitClient.DescribeHistoryAsync(temp.Path, whole: false, token))!;
        var pack = await harness.GitClient.PackHistoryAsync(temp.Path, wanted, null, scratch.Path, token);
        var shallow = Path.Combine(bare.Path, ".git", "shallow");
        var looked = new GitClientTests.RecordsScratch(harness.FileSystem, bare.Path);
        var taking = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), fileSystem: looked, localVariables: harness.LocalVariables);

        async Task<HarnessException> TakeFailsAsync()
        {
            await taking.ReceiveHistoryAsync(bare.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, token), token);

            return await Assert.ThrowsAsync<HarnessException>(
                () => taking.TakeHistoryAsync(bare.Path, new GitHistoryTaken(wanted, pack.Name, null), token));
        }

        await harness.RunGitAsync(bare.Path, ["init", "--quiet", "."], token);
        await File.WriteAllTextAsync(shallow + ".lock", "another git's", token);

        var locked = await TakeFailsAsync();

        Assert.Equal(HarnessExit.FileFailed, locked.ExitCode);
        Assert.Equal(
            $"Could not write '{shallow}', where git records where history stops: '{shallow}.lock' is there - a git that may still run "
            + $"there holds the record's lock - and git's own protocol writes nothing past it. Once no git runs in '{bare.Path}', remove "
            + $"'{shallow}.lock' and run again.",
            locked.Message);
        Assert.Equal("another git's", await File.ReadAllTextAsync(shallow + ".lock", token));
        Assert.Equal(["shallow.lock"], Directory.EnumerateFiles(Path.GetDirectoryName(shallow)!, "shallow*").Select(Path.GetFileName));
        Assert.Null(await harness.GitClient.ResolveCommitAsync(bare.Path, "HEAD", token));
        Assert.Contains(("Hold", ".git"), looked.Done);
    }

    /// <summary>
    /// A tree that is a linked worktree of a shallow clone gives a copy all its repository holds, and the sync after
    /// sends nothing: where its history stops is read from where git keeps it for that worktree, not from a '.git'
    /// directory the worktree does not have.
    /// </summary>
    [Fact]
    public async Task ATreeThatIsALinkedWorktreeOfAShallowClone_GivesACopyAllItHolds_AndTheNextSyncSendsNothing()
    {
        using var origin = new TempDirectory();
        using var clone = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(origin, token, new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });

        await File.WriteAllTextAsync(Path.Combine(origin.Path, "src", "c.c"), "c\n", token);
        await harness.CommitAllAsync(origin.Path, "add c", token);
        await File.WriteAllTextAsync(Path.Combine(origin.Path, "src", "d.c"), "d\n", token);
        await harness.CommitAllAsync(origin.Path, "add d", token);
        await harness.RunGitAsync(clone.Path, ["clone", "--quiet", "--depth", "2", new Uri(origin.Path).AbsoluteUri, "."], token);

        var tree = SyncKit.CopyPath(clone);
        var copy = SyncKit.CopyPath(clone);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            await harness.RunGitAsync(clone.Path, ["worktree", "add", "--quiet", "--detach", tree, "HEAD"], token);

            var service = SyncKit.Service(harness);

            await service.SyncAsync(tree, transport, copy, new SyncOptions(), token);

            Assert.Equal("2", (await GitAsync(harness, copy, token, "rev-list", "--count", "HEAD")).Trim());
            Assert.Equal(await GitAsync(harness, tree, token, "rev-list", "HEAD"), await GitAsync(harness, copy, token, "rev-list", "HEAD"));

            transport.HistorySent.Clear();
            transport.HistoryTaken.Clear();

            await service.SyncAsync(tree, transport, copy, new SyncOptions(), token);

            Assert.Empty(transport.HistorySent);
            Assert.Empty(transport.HistoryTaken);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
            await harness.GitClient.RunAsync(clone.Path, ["worktree", "remove", "--force", tree], cancellationToken: token);
            SyncKit.DeleteIfPresent(tree);
        }
    }

    /// <summary>
    /// A copy that is a linked worktree of somebody's repository - its '.git' a file naming where git keeps its history,
    /// outside it - is refused at its door to git, before the sync writes anything: the copy refused (13), a refusal of the
    /// run, naming its '.git' with the
    /// remedy, and nothing of it, or of the repository it belongs to, moves - its files and HEAD, the main worktree's HEAD
    /// and the branch the linked one is on name what they named, and nothing is kept where git keeps that worktree's own.
    /// Red where the sync took it and moved its HEAD, its index and its packs in that other repository.
    /// </summary>
    [Fact]
    public async Task ACopyThatIsALinkedWorktree_IsRefusedBeforeAnythingIsWritten_AndNothingOfItOrTheRepositoryItBelongsToMoves()
    {
        using var temp = new TempDirectory();
        using var theirs = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await harness.RunGitAsync(theirs.Path, ["clone", "--quiet", temp.Path, "."], token);
            await harness.RunGitAsync(theirs.Path, ["worktree", "add", "--quiet", "-b", "linked", copy], token);

            var main = await HeadAsync(harness, theirs.Path, token);
            var on = (await GitAsync(harness, theirs.Path, token, "symbolic-ref", "--short", "HEAD")).Trim();
            var git = Path.Combine(copy, ".git");

            await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "c.c"), "c\n", token);
            await harness.CommitAllAsync(temp.Path, "add c", token);

            var refused = await Assert.ThrowsAsync<HarnessException>(
                () => service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(Adopt: ["local"]), token));
            var said = $"git was not run in '{copy}', whose repository is its '.git': Could not find a part of the path '{git}': '{git}' is "
                + "no directory. Remove what is there, then run again.";

            Assert.Equal((HarnessExit.Refused, false, said), (refused.ExitCode, refused.Unmeasured, refused.Message));
            Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
            Assert.Equal(main, await HeadAsync(harness, copy, token));
            Assert.False(File.Exists(Path.Combine(copy, "src", "c.c")));
            Assert.False(File.Exists(Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName)));
            Assert.Equal(main, await HeadAsync(harness, theirs.Path, token));
            Assert.Equal(on, (await GitAsync(harness, theirs.Path, token, "symbolic-ref", "--short", "HEAD")).Trim());
            Assert.Equal(main, await harness.GitClient.ResolveCommitAsync(theirs.Path, "linked", token));

            // Nothing was kept aside for it where git keeps that worktree's own.
            var kept = (await GitAsync(harness, copy, token, "rev-parse", "--git-path", "dssharness-incoming")).Trim();

            Assert.False(Directory.Exists(Path.GetFullPath(Path.Combine(copy, kept))));
        }
        finally
        {
            await harness.GitClient.RunAsync(theirs.Path, ["worktree", "remove", "--force", copy], cancellationToken: token);
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The commit a copy's HEAD is given is the one the tree was at when it was read, whatever is committed between
    /// the reading and the sync: every copy of one reading names one commit, as each holds one set of files.
    /// </summary>
    [Fact]
    public async Task ACommitMadeAfterTheTreeWasRead_IsNotTheCopysHead()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            var read = await service.ReadSourceAsync(temp.Path, token);
            var then = await HeadAsync(harness, temp.Path, token);

            await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "--allow-empty", "-m", "made meanwhile"], token);
            await service.SyncAsync(read, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(then, await HeadAsync(harness, copy, token));
            Assert.NotEqual(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A sync that has only a HEAD to move marks the copy unfinished until it has, as one that has files to write does:
    /// a copy whose HEAD names another commit than its files' is no tree a run began with, and one a sync left so is
    /// not then taken for a copy it finished. A dry run says what it would do, and does none of it.
    /// </summary>
    [Fact]
    public async Task ASyncWithOnlyAHeadToMove_MarksTheCopyUnfinishedUntilItHas_AndADryRunSaysWhatItWouldDo()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            var before = await HeadAsync(harness, copy, token);

            await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "--allow-empty", "-m", "nothing but a commit"], token);

            var after = await HeadAsync(harness, temp.Path, token);

            transport.Marked.Clear();
            transport.HistorySent.Clear();
            harness.StandardOutput.GetStringBuilder().Clear();

            var planned = await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(DryRun: true), token);

            Assert.True(planned.Plan.IsUpToDate);
            Assert.Contains(
                $"would make the HEAD of '{copy}' name this tree's commit, {ReportText.Commit(after!)}, where it names {ReportText.Commit(before!)}, sending what it lacks of it",
                harness.StandardOutput.ToString(),
                StringComparison.Ordinal);
            Assert.Equal(before, await HeadAsync(harness, copy, token));
            Assert.Empty(transport.Marked);
            Assert.Empty(transport.HistorySent);
            Assert.False(Directory.Exists(Path.Combine(copy, ".git", "dssharness-incoming")));

            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(after, await HeadAsync(harness, copy, token));
            Assert.Equal([CopyMark.Unfinished, CopyMark.Complete], transport.Marked);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// What a sync packs for a copy is removed from this machine once it has crossed, and once it has failed to: a pack
    /// is the size of what it carries, and nothing clears the temporary directory of every system. A pack whose sending
    /// stopped part way is sent again from its start by the sync after, and lands.
    /// </summary>
    [Fact]
    public async Task WhatIsPackedForACopy_IsRemovedOnceItCrossed_AndOnceItFailedTo_AndASendThatStoppedBeginsAgain()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var files = new RemovalsSeen(harness.FileSystem);
        var service = SyncKit.Service(harness, fileSystem: files);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness)) { FailsPiece = 1 };

        try
        {
            var dropped = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token));

            Assert.Contains("the link dropped sending the piece at 0", dropped.Message, StringComparison.Ordinal);

            var packed = Assert.Single(files.Removed, path => Path.GetFileName(path).StartsWith("dssharness-history-", StringComparison.Ordinal));

            Assert.False(Directory.Exists(packed));
            Assert.Null(await harness.GitClient.ResolveCommitAsync(copy, "HEAD", token));

            transport.FailsPiece = 0;
            await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            Assert.Equal(await HeadAsync(harness, temp.Path, token), await HeadAsync(harness, copy, token));
            Assert.Equal(0L, transport.HistorySent[^1].Offset);
            Assert.Equal(2, files.Removed.Count(path => Path.GetFileName(path).StartsWith("dssharness-history-", StringComparison.Ordinal)));
            Assert.All(files.Removed, path => Assert.False(Directory.Exists(path)));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// The history packed for a copy is read back through the file system the sync is given, as every file it reads is:
    /// where it cannot be read back there, the sync stops saying from where, as any file it could not read stops it, and
    /// nothing of it is sent.
    /// </summary>
    [Fact]
    public async Task APackThatCannotBeReadBack_IsReadThroughTheFileSystemTheSyncIsGiven_AndStopsItSayingFromWhere()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(temp, token);
        var files = new PackUnread(harness.FileSystem);
        var service = SyncKit.Service(harness, fileSystem: files);
        var copy = SyncKit.CopyPath(temp);
        var transport = new RecordingTransport(SyncKit.Transport(harness));

        try
        {
            var failed = await Assert.ThrowsAsync<HarnessException>(() => service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token));

            Assert.Equal((LegExit.InputsMoved, true), (failed.ExitCode, failed.Unmeasured));
            Assert.Equal(
                $"{transport.Host}: the history packed for '{copy}' could not be read back from '{files.Refused}': {PackUnread.Why} Run again once it can be read.",
                failed.Message);
            Assert.Empty(transport.HistorySent);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A directory a sync has not been told to take over is refused saying, with what else taking it over replaces,
    /// that its git HEAD is moved to this tree's commit - in the short form too, where nothing would be deleted - and a
    /// dry run of it moves nothing.
    /// </summary>
    [Fact]
    public async Task ADirectoryNotYetTakenOver_IsRefusedSayingItsHeadWouldMove_AndADryRunMovesNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, copy], token);

            var theirs = await HeadAsync(harness, copy, token);
            var branch = (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim();
            var said = $"Where it is a git repository, its HEAD is moved, detached, to this tree's commit, {ReportText.Commit(theirs!)}";

            var refused = await Assert.ThrowsAsync<HarnessException>(
                () => service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token));

            Assert.Contains(said, refused.Message, StringComparison.Ordinal);

            var planned = await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(DryRun: true), token);

            Assert.True(planned.RequiresAdoption);
            Assert.Contains(said, harness.StandardOutput.ToString(), StringComparison.Ordinal);
            Assert.Equal(theirs, await HeadAsync(harness, copy, token));
            Assert.Equal(branch, (await GitAsync(harness, copy, token, "symbolic-ref", "--short", "HEAD")).Trim());
            Assert.False(Directory.Exists(Path.Combine(copy, ".git", "dssharness-incoming")));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Through a host's agent, every commit behind the tree's crosses where the whole history is asked for, a copy's
    /// history stops where a shallow tree's does and the sync after sends nothing, and a copy made for a tree that
    /// names its objects the long way names them so: each of those rides on a request the agent parses.
    /// </summary>
    [Fact]
    public async Task ThroughAHostsAgent_TheWholeHistoryCrosses_AShallowTreesStopsWhereItDoes_AndObjectsAreNamedAsTheTreeNamesThem()
    {
        using var origin = new TempDirectory();
        using var temp = new TempDirectory();
        using var longer = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, _) = await PrepareAsync(origin, token, new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });

        await File.WriteAllTextAsync(Path.Combine(origin.Path, "src", "c.c"), "c\n", token);
        await harness.CommitAllAsync(origin.Path, "add c", token);
        await File.WriteAllTextAsync(Path.Combine(origin.Path, "src", "d.c"), "d\n", token);
        await harness.CommitAllAsync(origin.Path, "add d", token);
        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", "--depth", "2", new Uri(origin.Path).AbsoluteUri, "."], token);

        var service = SyncKit.Service(harness);
        var whole = SyncKit.CopyPath(origin);
        var shallow = SyncKit.CopyPath(temp);
        var made = SyncKit.CopyPath(longer);
        await using var transport = new RecordingTransport(SyncKit.AgentHere(harness));

        try
        {
            await service.SyncAsync(origin.Path, transport, whole, new SyncOptions(), token);

            Assert.Equal(await GitAsync(harness, origin.Path, token, "rev-list", "HEAD"), await GitAsync(harness, whole, token, "rev-list", "HEAD"));
            Assert.False(await harness.GitClient.IsShallowAsync(whole, token));

            await service.SyncAsync(temp.Path, transport, shallow, new SyncOptions(), token);

            Assert.Equal(await GitAsync(harness, temp.Path, token, "rev-list", "HEAD"), await GitAsync(harness, shallow, token, "rev-list", "HEAD"));
            Assert.True(await harness.GitClient.IsShallowAsync(shallow, token));

            transport.HistorySent.Clear();
            transport.HistoryTaken.Clear();

            await service.SyncAsync(temp.Path, transport, shallow, new SyncOptions(), token);

            Assert.Empty(transport.HistorySent);
            Assert.Empty(transport.HistoryTaken);

            await harness.RunGitAsync(longer.Path, ["init", "--quiet", "--object-format=sha256", "."], token);
            await harness.InitializeHarnessAsync(longer.Path, token, new HarnessConfig());
            await harness.CommitAllAsync(longer.Path, "initial", token);

            await service.SyncAsync(longer.Path, transport, made, new SyncOptions(), token);

            var head = await HeadAsync(harness, longer.Path, token);

            Assert.Equal(64, head!.Length);
            Assert.Equal(head, await HeadAsync(harness, made, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(whole);
            SyncKit.DeleteIfPresent(shallow);
            SyncKit.DeleteIfPresent(made);
        }
    }


    /// <summary>A file system that does what the one it wraps does, and holds every directory it was asked to remove.</summary>
    private sealed class RemovalsSeen(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Removed { get; } = [];

        public override void DeleteDirectory(string path)
        {
            Removed.Add(path);
            base.DeleteDirectory(path);
        }
    }

    /// <summary>A file system that does what the one it wraps does, but read back a pack packed for a copy.</summary>
    private sealed class PackUnread(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>What it says of a pack it is asked to read back, whole.</summary>
        public const string Why = "the disk went away.";

        /// <summary>The pack it would not read back, as it was asked for.</summary>
        public string? Refused { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (!path.EndsWith(".pack", StringComparison.Ordinal)
                || !(Path.GetFileName(Path.GetDirectoryName(path)) ?? string.Empty).StartsWith("dssharness-history-", StringComparison.Ordinal))
            {
                return base.OpenRead(path);
            }

            Refused = path;
            throw new IOException(Why);
        }
    }

    private static async Task<string?> HeadAsync(HarnessFactory harness, string directory, CancellationToken cancellationToken)
        => await harness.GitClient.ResolveCommitAsync(directory, "HEAD", cancellationToken);

    /// <summary>
    /// A copy whose '.git' the machine could not look at - a stale handle on a mounted copy, a denied look - is the
    /// machine's failure at the copy's door to git, whichever git command was to run: named with the copy, the work
    /// unmeasured (3), and no git command run. Red where the look's failure escaped raw, read as a defect in this tool
    /// (70) and the leg poisoned.
    /// </summary>
    /// <param name="asked">What was asked of the copy: to index, to take a history, or to say what it holds.</param>
    [Theory]
    [InlineData("index")]
    [InlineData("take")]
    [InlineData("inspect")]
    public async Task ACopyWhoseGitCouldNotBeLookedAt_IsTheMachinesFailure_NamedAndUnmeasured(string asked)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        try
        {
            Assert.True((await service.SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token)).Verified);

            var git = Path.Combine(copy, ".git");
            var transport = SyncKit.Transport(harness, new LookRaising(harness.FileSystem, git, new IOException("The handle is stale.")));
            var head = await HeadAsync(harness, copy, token);

            var refused = await Assert.ThrowsAsync<HarnessException>(() => asked switch
            {
                "index" => transport.IndexAsync(copy, ["src/a.c"], token),
                "take" => transport.TakeHistoryAsync(copy, new GitHistoryTaken(new GitHistoryWanted(head, Whole: false, GitHistoryWanted.DefaultObjectFormat, []), null, null), token),
                _ => transport.InspectAsync(copy, null, token),
            });

            Assert.Equal(
                (LegExit.InputsMoved, true, $"git was not run in '{copy}': what its '.git' is could not be looked at: The handle is stale. Run again once it can be read."),
                (refused.ExitCode, refused.Unmeasured, refused.Message));
            Assert.Equal(head, await HeadAsync(harness, copy, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>A file system whose look at what stands at <paramref name="at"/> raises <paramref name="raised"/>.</summary>
    private sealed class LookRaising(IFileSystem inner, string at, Exception raised) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => string.Equals(path, at, StringComparison.Ordinal) ? throw raised : base.KindOf(path);

        public override PathKind KindOf(string path, bool linkKind) => string.Equals(path, at, StringComparison.Ordinal) ? throw raised : base.KindOf(path, linkKind);
    }

    private static async Task<string> GitAsync(HarnessFactory harness, string directory, CancellationToken cancellationToken, params string[] arguments)
        => (await harness.RunGitAsync(directory, arguments, cancellationToken)).StandardOutput;

    private static async Task<(HarnessFactory Harness, ISyncService Service)> PrepareAsync(
        TempDirectory temp,
        CancellationToken cancellationToken,
        HarnessConfig? config = null)
    {
        var harness = new HarnessFactory();

        Directory.CreateDirectory(Path.Combine(temp.Path, "src"));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "a.c"), "a\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "src", "b.c"), "b\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, ".gitignore"), "build/\n", cancellationToken);

        // Two commits, so the tree's has one behind it.
        await harness.InitializeHarnessAsync(temp.Path, cancellationToken, config ?? new HarnessConfig());
        await harness.CommitAllAsync(temp.Path, "the harness", cancellationToken);

        return (harness, SyncKit.Service(harness));
    }

    /// <summary>The owner of a directory of history packs as 0.7.2 reads it.</summary>
    private sealed record HistoryOwnerOf072(string Machine, int ProcessId, string? ProcessStamp = null);
}
