using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// A submodule of a tree is a repository of its own in a copy of it, as it is in the tree: its HEAD at the commit it is at
/// here, its index holding its files, and the copy's own index recording it as git records one - so git answers of it there
/// as it does here, and what watches a build's inputs still sees a file of it change.
/// </summary>
public sealed class SyncSubmoduleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A copy's git shows a submodule as the tree's does - nothing changed, its HEAD at the commit the tree records, that
    /// commit alone behind it - and a file of it changed there shows as the submodule changed, which an entry with no
    /// repository behind it never would. Through the transport here, and through a host's agent.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASubmodule_IsARepositoryOfItsOwnInACopy_AndGitThereAnswersOfItAsHere(bool agent)
    {
        using var scene = await SceneAsync();
        await using var transport = agent ? (ISyncTransport)SyncKit.AgentHere(scene.Harness) : SyncKit.Transport(scene.Harness);

        await scene.SyncAsync(transport);

        Assert.Equal(string.Empty, await scene.CopyGitAsync("status", "--porcelain", "--", "tool", ".gitmodules"));
        Assert.Equal(string.Empty, await scene.CopyGitAsync("-C", "tool", "status", "--porcelain"));
        Assert.Equal(await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD"));
        Assert.Equal("1", await scene.CopyGitAsync("-C", "tool", "rev-list", "--count", "HEAD"));
        Assert.Equal(await scene.TreeGitAsync("ls-files", "--stage", "--", "tool"), await scene.CopyGitAsync("ls-files", "--stage", "--", "tool"));
        Assert.True((await scene.Harness.GitClient.RunAsync(Path.Combine(scene.Copy, "tool"), ["fsck", "--connectivity-only"], cancellationToken: Token)).Succeeded);

        await File.WriteAllTextAsync(Path.Combine(scene.Copy, "tool", "tool.sh"), "changed there\n", Token);

        Assert.Equal(" M tool", await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
    }

    /// <summary>
    /// What a build's fingerprint and every guard of a leg's inputs watch in a copy is what they watch here: each file of a
    /// submodule by its path from the tree's root, one in another among them.
    /// </summary>
    [Fact]
    public async Task TheFilesWatchedInACopy_AreTheTrees_ThoseOfEachSubmoduleAmongThem()
    {
        using var scene = await SceneAsync(nested: true);

        await scene.SyncAsync();

        IReadOnlyList<string> expected = [".gitmodules", "src/a.c", "tool/.gitmodules", "tool/README.md", "tool/inner/README.md", "tool/inner/deep.c", "tool/tool.sh"];

        foreach (var root in new[] { scene.Tree, scene.Copy })
        {
            var warned = new List<string>();
            var tracked = await scene.Harness.GitClient.ListTrackedFilesAsync(scene.Harness.FileSystem, root, warned.Add, Token);

            Assert.Equal(expected, tracked.Where(expected.Contains).Order(StringComparer.Ordinal));
            Assert.Equal(tracked.Count, tracked.Distinct(StringComparer.Ordinal).Count());
            Assert.DoesNotContain("tool", tracked);
            Assert.Empty(warned);
        }
    }

    /// <summary>A submodule in a submodule is a repository in that one's, which records it, and git shows neither changed.</summary>
    [Fact]
    public async Task ASubmoduleInASubmodule_IsARepositoryInThatOnes()
    {
        using var scene = await SceneAsync(nested: true);

        await scene.SyncAsync();

        Assert.Equal(string.Empty, await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
        Assert.Equal(await scene.TreeGitAsync("-C", "tool/inner", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "tool/inner", "rev-parse", "HEAD"));
        Assert.Equal(
            await scene.TreeGitAsync("-C", "tool", "ls-files", "--stage", "--", "inner"),
            await scene.CopyGitAsync("-C", "tool", "ls-files", "--stage", "--", "inner"));

        await File.WriteAllTextAsync(Path.Combine(scene.Copy, "tool", "inner", "deep.c"), "changed there\n", Token);

        Assert.Equal(" M tool", await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
    }

    /// <summary>
    /// A submodule moved to another commit here, not yet committed, is at that commit in the copy, and shows there as moved.
    /// </summary>
    [Fact]
    public async Task ASubmoduleMovedHere_IsMovedInTheCopy_AndShowsAsMoved()
    {
        using var scene = await SceneAsync();

        await scene.SyncAsync();
        await scene.CommitInToolAsync("more.sh");
        await scene.SyncAsync();

        Assert.Equal(await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD"));
        Assert.Equal("M  tool", await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
        Assert.Equal(string.Empty, await scene.CopyGitAsync("-C", "tool", "status", "--porcelain"));
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", "more.sh")));
    }

    /// <summary>
    /// <c>sync.history</c> says how much of a submodule's history a copy is given as it says it of the tree's: its HEAD's
    /// commit alone, or every commit behind it.
    /// </summary>
    [Theory]
    [InlineData(null, "1")]
    [InlineData(GitHistoryWanted.Full, "3")]
    public async Task ASubmodulesHistory_CrossesAsMuchAsTheTreesDoes(string? history, string commits)
    {
        using var scene = await SceneAsync(config: history is null ? null : new HarnessConfig { Sync = new SyncConfig { History = history } });

        // On the commit InitializeGitRepositoryAsync makes and the scene's own.
        await scene.CommitInToolAsync("more.sh");
        await scene.SyncAsync();

        Assert.Equal(commits, await scene.CopyGitAsync("-C", "tool", "rev-list", "--count", "HEAD"));
    }

    /// <summary>
    /// A submodule the tree no longer has goes from the copy whole, its files and the repository the sync made for it, and
    /// the directory with them: a repository left would keep the directory there for good.
    /// </summary>
    [Fact]
    public async Task ASubmoduleGoneFromTheTree_GoesFromTheCopy_ItsRepositoryWithItsFiles()
    {
        using var scene = await SceneAsync(nested: true);

        await scene.SyncAsync();
        await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");
        await scene.SyncAsync();

        Assert.False(Directory.Exists(Path.Combine(scene.Copy, "tool")));
        Assert.Contains(
            $"local: removed tool/.git, the repository a sync made there, where this tree has none now",
            scene.Harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain("does not manage", scene.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Equal("D  tool", await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
    }

    /// <summary>
    /// A repository no sync made, where the copy's index records a submodule the tree no longer has, may hold what is nowhere
    /// else: the sync is refused naming it, and nothing of the copy is deleted or written.
    /// </summary>
    [Fact]
    public async Task ARepositoryNoSyncMade_WhereTheTreeHasNoSubmoduleNow_IsRefusedByName_AndNothingIsDeleted()
    {
        using var scene = await SceneAsync();

        await scene.SyncAsync();
        File.Delete(Path.Combine(scene.Copy, "tool", ".git", LocalSyncTransport.SubmoduleMadeFile));
        await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");
        File.Delete(Path.Combine(scene.Tree, "src", "a.c"));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync());

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"local: 'tool/.git' in '{scene.Copy}' is the repository of a submodule this tree no longer has there, and no sync made it: what it holds may be "
            + "nowhere else. Nothing was deleted. Move it away there, or remove it, and sync again.",
            refused.Message);
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", ".git", "HEAD")));
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", "tool.sh")));
        Assert.True(File.Exists(Path.Combine(scene.Copy, "src", "a.c")));

        // The copy's side holds to the same, whoever asks.
        var again = await Assert.ThrowsAsync<HarnessException>(() => SyncKit.Transport(scene.Harness).RemoveSubmodulesAsync(scene.Copy, ["tool"], Token));

        Assert.Equal((HarnessExit.Refused, LocalSyncTransport.NotMadeByASync(scene.Copy, "tool")), (again.ExitCode, again.Message));
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", ".git", "HEAD")));
    }

    /// <summary>
    /// A repository a leg's work left in the copy, which no index records as a submodule, is none of this: the sync goes on,
    /// and it stays.
    /// </summary>
    [Fact]
    public async Task ARepositoryNoIndexRecords_IsLeftToStand()
    {
        using var scene = await SceneAsync();

        await scene.SyncAsync();

        var made = Path.Combine(scene.Copy, "work");

        Directory.CreateDirectory(made);
        await scene.Harness.RunGitAsync(made, ["init", "--quiet", "."], Token);

        Assert.True((await scene.SyncAsync()).Verified);
        Assert.True(File.Exists(Path.Combine(made, ".git", "HEAD")));
    }

    /// <summary>
    /// A repository in the tree that no index records - a clone somebody keeps there, and one in that - is one of its own in
    /// a copy: git there answers for it, not for the tree around it, and finds it untracked, as here. It moves with the
    /// tree's, and goes with it, as a submodule's does.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARepositoryNoIndexRecords_IsOneOfItsOwnInACopy_AndGitThereAnswersForItAsHere(bool agent)
    {
        using var scene = await SceneAsync(submodule: false);
        await using var transport = agent ? (ISyncTransport)SyncKit.AgentHere(scene.Harness) : SyncKit.Transport(scene.Harness);

        await scene.MakeRepositoryAsync("vendor/x");
        await scene.MakeRepositoryAsync("vendor/x/in");
        Assert.True((await scene.SyncAsync(transport)).Verified);

        foreach (var at in new[] { "vendor/x", "vendor/x/in" })
        {
            Assert.Equal(await scene.TreeGitAsync("-C", at, "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", at, "rev-parse", "HEAD"));
            Assert.Equal(await scene.TreeGitAsync("-C", at, "status", "--porcelain"), await scene.CopyGitAsync("-C", at, "status", "--porcelain"));
            Assert.Equal(await scene.TreeGitAsync("-C", at, "ls-files", "--stage"), await scene.CopyGitAsync("-C", at, "ls-files", "--stage"));
        }

        Assert.Equal("?? vendor/", await scene.CopyGitAsync("status", "--porcelain", "--", "vendor"));
        Assert.Equal(string.Empty, await scene.CopyGitAsync("ls-files", "--", "vendor"));

        await File.WriteAllTextAsync(Path.Combine(scene.Tree, "vendor", "x", "more.c"), "more\n", Token);
        await scene.TreeGitAsync("-C", "vendor/x", "add", "more.c");
        await scene.TreeGitAsync("-C", "vendor/x", "commit", "--quiet", "-m", "more");
        await scene.SyncAsync(transport);
        Assert.Equal(await scene.TreeGitAsync("-C", "vendor/x", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "vendor/x", "rev-parse", "HEAD"));

        scene.Harness.FileSystem.DeleteDirectory(Path.Combine(scene.Tree, "vendor"));
        await scene.SyncAsync(transport);
        Assert.False(Directory.Exists(Path.Combine(scene.Copy, "vendor")));
    }

    /// <summary>
    /// The whole <c>.git</c> 0.7.2, 0.7.3 and 0.8.0 carried of such a repository named the commit it was at then: the next sync has
    /// it name the tree's. No sync recorded it as its own, so it is left to stand once the tree has none there.
    /// </summary>
    [Fact]
    public async Task ARepositoryAnEarlierReleaseCarried_IsBroughtToTheTreesCommit_AndIsNeverRemoved()
    {
        using var scene = await SceneAsync(submodule: false);

        await scene.MakeRepositoryAsync("vendor/x");
        await scene.SyncAsync();
        File.Delete(Path.Combine(scene.Copy, "vendor", "x", ".git", LocalSyncTransport.SubmoduleMadeFile));
        await scene.TreeGitAsync("-C", "vendor/x", "commit", "--quiet", "--allow-empty", "-m", "on");
        await scene.SyncAsync();

        Assert.Equal(await scene.TreeGitAsync("-C", "vendor/x", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "vendor/x", "rev-parse", "HEAD"));

        scene.Harness.FileSystem.DeleteDirectory(Path.Combine(scene.Tree, "vendor"));
        await scene.SyncAsync();
        Assert.True(File.Exists(Path.Combine(scene.Copy, "vendor", "x", ".git", "HEAD")));
    }

    /// <summary>
    /// A <c>.git</c> that is no repository - a directory holding nothing, a file naming one that is not there, a file naming
    /// none - has git answer for the tree around it: its directory's files are the tree's, in the copy's own index.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("gitdir: ../nowhere\n")]
    [InlineData("nothing git reads\n")]
    public async Task ADirectoryWhoseGitIsNoRepository_CrossesAsItsFiles(string? file)
    {
        using var scene = await SceneAsync(submodule: false);
        var git = Path.Combine(scene.Tree, "plain", ".git");

        Directory.CreateDirectory(Path.Combine(scene.Tree, "plain"));
        await File.WriteAllTextAsync(Path.Combine(scene.Tree, "plain", "a.txt"), "a\n", Token);

        if (file is null)
        {
            Directory.CreateDirectory(git);
        }
        else
        {
            await File.WriteAllTextAsync(git, file, Token);
        }

        Assert.True((await scene.SyncAsync()).Verified);
        Assert.Equal("plain/a.txt", await scene.CopyGitAsync("ls-files", "--", "plain"));
        Assert.False(Path.Exists(Path.Combine(scene.Copy, "plain", ".git")));
    }

    /// <summary>
    /// A making cut off before the record is in place, and a removal cut off after it has gone, leave a <c>.git</c> holding
    /// nothing, or the record begun: nobody's, so the next sync removes it where the tree has none there, and records it as
    /// its own where it has.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AGitDirectoryCutOffBesideItsRecord_IsStillASyncs(bool gone, bool begun)
    {
        using var scene = await SceneAsync();
        var git = Path.Combine(scene.Copy, "tool", ".git");

        await scene.SyncAsync();
        scene.Harness.FileSystem.DeleteDirectory(git);
        Directory.CreateDirectory(git);

        if (begun)
        {
            await File.WriteAllTextAsync(TemporaryBeside.For(Path.Combine(git, LocalSyncTransport.SubmoduleMadeFile)), "part", Token);
        }

        if (gone)
        {
            await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");
        }

        await scene.SyncAsync();

        Assert.Equal(!gone, Directory.Exists(Path.Combine(scene.Copy, "tool")));
        Assert.Equal(!gone, File.Exists(Path.Combine(git, LocalSyncTransport.SubmoduleMadeFile)));
        Assert.Equal(gone ? "D  tool" : string.Empty, await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
    }

    /// <summary>
    /// What stands at a submodule's place as its repository is removed is what is removed, or nothing is: a link put there
    /// since it was looked at is not followed into the checkout it leads to, and a repository put there is known for none of a
    /// sync's by what it holds.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatIsPutWhereARepositoryIsRemoved_IsNeverEmptied(bool link)
    {
        using var scene = await SceneAsync();
        using var theirs = new TempDirectory();
        var tool = Path.Combine(scene.Copy, "tool");

        await scene.SyncAsync();
        await scene.Harness.InitializeGitRepositoryAsync(theirs.Path, Token);

        var swapping = new Swapping(scene.Harness.FileSystem, tool, () =>
        {
            Directory.Move(tool, tool + "-was");

            if (link)
            {
                TestLinks.DirectoryLink(tool, theirs.Path);
            }
            else
            {
                Directory.CreateDirectory(tool);
                Directory.Move(Path.Combine(theirs.Path, ".git"), Path.Combine(tool, ".git"));
            }
        });
        var refused = await Assert.ThrowsAsync<HarnessException>(() => SyncKit.Transport(scene.Harness, swapping).RemoveSubmodulesAsync(scene.Copy, ["tool"], Token));

        Assert.True(swapping.Swapped);
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("tool/.git", refused.Message, StringComparison.Ordinal);
        Assert.True((await scene.Harness.GitClient.RunAsync(link ? theirs.Path : tool, ["fsck"], cancellationToken: Token)).Succeeded);
        Assert.True(File.Exists(Path.Combine(link ? theirs.Path : tool, ".git", "index")));
    }

    /// <summary>
    /// A <c>.git</c> file that names a git directory that is not there now is somebody's, but where a submodule's was
    /// carried: a linked worktree whose repository is on a volume not mounted, or was named by another system. It stays, and
    /// one where the copy's index records a submodule is refused naming it.
    /// </summary>
    [Theory]
    [InlineData("work", "gitdir: /not/mounted/.git/worktrees/work\n", false)]
    [InlineData("work", "gitdir: ../elsewhere/.git\n", false)]
    [InlineData("tool", "gitdir: /not/mounted/.git/worktrees/tool\n", true)]
    public async Task AFileNamingARepositoryNotThereNow_IsNeverTakenForASyncs(string at, string file, bool refused)
    {
        using var scene = await SceneAsync();
        var git = Path.Combine(scene.Copy, at, ".git");

        await scene.SyncAsync();
        Directory.CreateDirectory(Path.Combine(scene.Copy, at));

        if (Directory.Exists(git))
        {
            scene.Harness.FileSystem.DeleteDirectory(git);
        }

        await File.WriteAllTextAsync(git, file, Token);
        await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");

        if (refused)
        {
            var said = await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync());

            Assert.Equal((HarnessExit.Refused, $"local: {LocalSyncTransport.NotMadeByASync(scene.Copy, at)}"), (said.ExitCode, said.Message));
        }
        else
        {
            await scene.SyncAsync();
        }

        Assert.Equal(file, await File.ReadAllTextAsync(git, Token));
    }

    /// <summary>
    /// A repository no index records crosses with every commit behind its HEAD and every tag, as nothing says where git there
    /// could fetch them: a build that names an older commit of it, or describes it by a tag, is answered as here. A sync after
    /// a commit sends what is new alone, and the tags are as here again: one gone, one moved, one made.
    /// </summary>
    [Fact]
    public async Task ARepositoryNoIndexRecords_CrossesWithItsHistoryAndItsTags_AndThenWhatIsNewAlone()
    {
        using var scene = await SceneAsync(submodule: false);
        var random = new Random(17);

        await scene.MakeRepositoryAsync("vendor/x");

        // Of a branch HEAD is not on, whose commits only its tag reaches.
        await scene.TreeGitAsync("-C", "vendor/x", "checkout", "--quiet", "-b", "side");
        await scene.CommitAsync("vendor/x", "side.txt", "side\n");
        await scene.TreeGitAsync("-C", "vendor/x", "tag", "side-1");
        await scene.TreeGitAsync("-C", "vendor/x", "checkout", "--quiet", "-");
        await scene.CommitAsync("vendor/x", "versions/baseline.json", "one\n");
        await scene.TreeGitAsync("-C", "vendor/x", "tag", "-a", "-m", "the first", "v1");
        await scene.TreeGitAsync("-C", "vendor/x", "tag", "gone");

        var old = await scene.TreeGitAsync("-C", "vendor/x", "rev-parse", "HEAD");

        await scene.CommitAsync("vendor/x", "versions/baseline.json", "two\n");
        await scene.CommitAsync("vendor/x", "big.txt", string.Concat(Enumerable.Range(0, 40_000).Select(_ => (char)random.Next('a', 'z'))));

        var recording = new RecordingTransport(SyncKit.Transport(scene.Harness));

        await scene.SyncAsync(recording);
        await AsHereAsync();
        Assert.Equal("one", await scene.CopyGitAsync("-C", "vendor/x", "show", $"{old}:versions/baseline.json"));
        Assert.Equal("side", await scene.CopyGitAsync("-C", "vendor/x", "show", "side-1:side.txt"));
        Assert.StartsWith("v1-2-g", await scene.CopyGitAsync("-C", "vendor/x", "describe", "--tags"), StringComparison.Ordinal);

        var first = Sent();

        Assert.InRange(first, 20_000, long.MaxValue);

        // In place: nothing is sent, and nothing of it changes.
        recording.Submodules.Clear();
        await scene.SyncAsync(recording);
        Assert.Equal(["inspect", "place"], recording.Submodules.Select(asked => asked.Asked));

        await scene.CommitAsync("vendor/x", "versions/baseline.json", "three\n");
        await scene.TreeGitAsync("-C", "vendor/x", "tag", "--delete", "gone");
        await scene.TreeGitAsync("-C", "vendor/x", "tag", "--force", "v1", "HEAD~1");
        await scene.TreeGitAsync("-C", "vendor/x", "tag", "gone/now");
        await scene.SyncAsync(recording);
        await AsHereAsync();
        Assert.InRange(Sent(), 1, 1_500);

        // A tag alone made since: its name crosses, and no object.
        await scene.TreeGitAsync("-C", "vendor/x", "tag", "later", "HEAD~1");
        recording.Submodules.Clear();
        await scene.SyncAsync(recording);
        await AsHereAsync();
        Assert.Equal(["inspect", "place"], recording.Submodules.Select(asked => asked.Asked));

        async Task AsHereAsync()
        {
            string[] refs = ["-C", "vendor/x", "for-each-ref", "--format=%(objectname) %(refname)", "refs/tags"];

            Assert.Equal(await scene.TreeGitAsync("-C", "vendor/x", "rev-list", "HEAD"), await scene.CopyGitAsync("-C", "vendor/x", "rev-list", "HEAD"));
            Assert.Equal(await scene.TreeGitAsync(refs), await scene.CopyGitAsync(refs));
            Assert.Equal(await scene.TreeGitAsync("-C", "vendor/x", "status", "--porcelain"), await scene.CopyGitAsync("-C", "vendor/x", "status", "--porcelain"));
            await scene.CopyGitAsync("-C", "vendor/x", "fsck", "--full", "--strict");
        }

        long Sent()
        {
            var line = scene.Harness.StandardOutput.ToString().Split('\n').Last(said => said.Contains("vendor/x' is this tree's", StringComparison.Ordinal));

            var said = line[..line.IndexOf(" byte", StringComparison.Ordinal)];

            return long.Parse(said[(said.LastIndexOf('(') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>With every commit asked for, the tree's own tags cross, and in a clone a sync took over each it lacks is added and none of its own is touched.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTreesTags_CrossWithItsWholeHistory_AndNoneOfAClonesOwnIsTouched(bool adopted)
    {
        using var scene = await SceneAsync(submodule: false, config: new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });

        await scene.TreeGitAsync("tag", "v1");

        if (adopted)
        {
            await scene.TreeGitAsync("clone", "--quiet", scene.Tree, scene.Copy);
            await scene.CopyGitAsync("tag", "theirs");
        }

        await scene.SyncAsync(options: new SyncOptions(Adopt: adopted ? ["local"] : []));
        await scene.TreeGitAsync("commit", "--quiet", "--allow-empty", "-m", "on");

        var was = await scene.CopyGitAsync("rev-parse", "v1");

        await scene.TreeGitAsync("tag", "--force", "v1");
        await scene.TreeGitAsync("tag", "v2");
        await scene.SyncAsync();

        Assert.Equal(adopted ? "theirs\nv1\nv2" : "v1\nv2", await scene.CopyGitAsync("tag", "--list"));
        Assert.Equal(adopted ? was : await scene.TreeGitAsync("rev-parse", "v1"), await scene.CopyGitAsync("rev-parse", "v1"));
        Assert.Equal(await scene.TreeGitAsync("rev-parse", "v2"), await scene.CopyGitAsync("rev-parse", "v2"));
    }

    /// <summary>A tag whose name the copy's disk takes for another's is left out and named, and is no change to every sync after.</summary>
    [Fact]
    public async Task ATagTheCopysDiskTakesForAnothers_IsLeftOutAndNamed()
    {
        using var scene = await SceneAsync(submodule: false);

        Assert.SkipUnless(Directory.Exists(scene.Tree.ToUpperInvariant()), "This disk holds the two spellings apart.");

        var git = scene.Harness.GitClient;
        var head = await scene.TreeGitAsync("rev-parse", "HEAD");
        var wanted = await git.DescribeHistoryAsync(scene.Tree, whole: true, Token) with { Tags = [new("a", head), new("A/x", head), new("v1", head), new("V1", head)] };
        var moved = await git.TakeHistoryAsync(scene.Tree, new GitHistoryTaken(wanted, null, null), Token, ours: true);

        Assert.Equal(["A/x", "V1"], moved.TagsLeftOut);
        Assert.Equal("a\nv1", await scene.TreeGitAsync("tag", "--list"));
        Assert.True((await git.ReadHistoryAsync(scene.Tree, wanted, Token, ours: true)).TagsStand);
    }

    /// <summary>
    /// A clone made with a filter, shallow besides or not, lacks what its history names, and no sync has git fetch it by that
    /// clone's own configuration: it crosses with its HEAD's commit alone, complete, whichever commit that is at, and the sync
    /// says so and how to have the rest. Fetched whole here, all of it crosses.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACloneMadeWithAFilter_CrossesWithItsHeadAlone_AndWhollyOnceItHoldsAll(bool shallow)
    {
        using var scene = await SceneAsync(submodule: false);
        using var from = await scene.MakeOriginAsync();

        await scene.TreeGitAsync(["clone", "--quiet", "--filter=blob:none", .. shallow ? (string[])["--depth=3"] : [], new Uri(from.Path).AbsoluteUri, Path.Combine(scene.Tree, "clone")]);
        await scene.TreeGitAsync("-C", "clone", "tag", "v1");
        Assert.True((await scene.SyncAsync()).Verified);
        await HeadAloneAsync("two");
        Assert.Contains(
            "clone' has that commit alone, and no history or tag: the clone here was made with a filter and lacks objects its history names. "
                + "'git fetch --refetch --no-filter' in it here, or a clone without a filter, gives the next sync all of it.",
            scene.Harness.StandardOutput.ToString(),
            StringComparison.Ordinal);

        // Its files are fetched here as it is checked out, by its own git; those of the commit before are lacking still.
        await scene.TreeGitAsync("-C", "clone", "checkout", "--quiet", "HEAD~1");
        await scene.SyncAsync();
        await HeadAloneAsync("one");

        if (shallow)
        {
            await scene.TreeGitAsync("-C", "clone", "fetch", "--quiet", "--unshallow");
        }

        // As the sync says to, and by itself: together with --unshallow git fetches only what it is behind.
        await scene.TreeGitAsync("-C", "clone", "fetch", "--quiet", "--refetch", "--no-filter");
        await scene.SyncAsync();
        Assert.Equal("3", await scene.CopyGitAsync("-C", "clone", "rev-list", "--count", "HEAD"));
        Assert.Equal("zero", await scene.CopyGitAsync("-C", "clone", "show", "HEAD~1:a.c"));
        Assert.Equal("two", await scene.CopyGitAsync("-C", "clone", "show", "v1:a.c"));
        await scene.CopyGitAsync("-C", "clone", "fsck", "--full");

        async Task HeadAloneAsync(string content)
        {
            Assert.Equal(await scene.TreeGitAsync("-C", "clone", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "clone", "rev-parse", "HEAD"));
            Assert.Equal("1", await scene.CopyGitAsync("-C", "clone", "rev-list", "--count", "HEAD"));
            Assert.Equal(content, await scene.CopyGitAsync("-C", "clone", "show", "HEAD:a.c"));
            Assert.Equal(string.Empty, await scene.CopyGitAsync("-C", "clone", "status", "--porcelain"));
            Assert.Equal(string.Empty, await scene.CopyGitAsync("-C", "clone", "tag", "--list"));
            await scene.CopyGitAsync("-C", "clone", "fsck", "--full");
        }
    }

    /// <summary>
    /// A take ended once its pack stands, before HEAD moves or before the tags do, leaves the copy naming only what it holds,
    /// and read as not holding what is asked: the next take finishes it.
    /// </summary>
    [Theory]
    [InlineData("HEAD")]
    [InlineData("--stdin")]
    public async Task ATakeEndedBetweenThePackAndTheRefs_LeavesTheCopyTellingTheTruth_AndTheNextFinishesIt(string at)
    {
        using var scene = await SceneAsync(submodule: false);
        using var copy = new TempDirectory();
        using var scratch = new TempDirectory();
        var git = scene.Harness.GitClient;

        await scene.Harness.RunGitAsync(copy.Path, ["init", "--quiet", "."], Token);
        await scene.TreeGitAsync("tag", "v1");

        var (first, _) = await SendAsync(git);

        await scene.CommitAsync(".", "more.txt", "more\n");
        await scene.TreeGitAsync("tag", "v2");

        var ending = new GitClient(new EndingAt(scene.Harness.ProcessRunner, at), scene.Harness.Output, WindowsDouble.Disks(), fileSystem: scene.Harness.FileSystem, localVariables: scene.Harness.LocalVariables);

        await Assert.ThrowsAsync<StoppedException>(() => SendAsync(ending));

        var wanted = await git.DescribeHistoryAsync(scene.Tree, whole: true, Token);
        var stands = await git.ReadHistoryAsync(copy.Path, wanted, Token, ours: true);

        Assert.Equal(at == "HEAD" ? first.Commit : wanted.Commit, stands.Head);
        Assert.False(stands.TagsStand);
        Assert.Equal("v1", await TagsAsync());
        await scene.Harness.RunGitAsync(copy.Path, ["fsck", "--full"], Token);

        await SendAsync(git);

        var finished = await git.ReadHistoryAsync(copy.Path, wanted, Token, ours: true);

        Assert.Equal((wanted.Commit, true, true), (finished.Head, finished.Holds, finished.TagsStand));
        Assert.Equal("v1\nv2", await TagsAsync());

        async Task<string> TagsAsync() => (await git.RunAsync(copy.Path, ["tag", "--list"], cancellationToken: Token)).StandardOutput.Trim().ReplaceLineEndings("\n");

        async Task<(GitHistoryWanted Wanted, GitHeadMoved Moved)> SendAsync(IGitClient by)
        {
            var asked = await git.DescribeHistoryAsync(scene.Tree, whole: true, Token);
            var pack = await git.PackHistoryAsync(scene.Tree, asked, null, scratch.Path, Token);

            await by.ReceiveHistoryAsync(copy.Path, pack.Name, 0, await File.ReadAllBytesAsync(pack.File, Token), Token);

            return (asked, await by.TakeHistoryAsync(copy.Path, new GitHistoryTaken(asked, pack.Name, null), Token, ours: true));
        }
    }

    /// <summary>Runs every program through <paramref name="inner"/>, and ends as a process killed does at the ref update that names <paramref name="at"/>.</summary>
    private sealed class EndingAt(IProcessRunner inner, string at) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => request.Arguments.Contains("update-ref") && request.Arguments.Contains(at) ? throw new StoppedException() : inner.RunAsync(request, cancellationToken);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// A tag's name crosses as its bytes and is read by git as no more than a name, whatever it begins with; one the system
    /// there cannot hold is named, and keeps no other from its place.
    /// </summary>
    [Fact]
    public async Task ATagNamedInBytesThatAreNoText_IsHeldOrNamed_AndKeepsNoOtherFromItsPlace()
    {
        using var scene = await SceneAsync(submodule: false);

        var git = scene.Harness.GitClient;
        var head = await scene.TreeGitAsync("rev-parse", "HEAD");
        var wanted = await git.DescribeHistoryAsync(scene.Tree, whole: true, Token) with { Tags = [new("\"quoted", head), new("caf\u00e9", head), new("caf\u00e8", head), new("v1", head)] };
        var moved = await git.TakeHistoryAsync(scene.Tree, new GitHistoryTaken(wanted, null, null), Token, ours: true);
        var held = (await git.DescribeHistoryAsync(scene.Tree, whole: true, Token)).Tags;

        Assert.Contains(new GitTag("v1", head), held);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(["\"quoted", "caf\\351", "caf\\350"], moved.TagsLeftOut);
            Assert.Single(held);
        }
        else
        {
            // Linux holds a name of any bytes; the disk of a Mac holds none that is no UTF-8.
            Assert.Contains(new GitTag("\"quoted", head), held);
            Assert.Equal(wanted.Tags.Count, held.Count + moved.TagsLeftOut.Count);
            Assert.Equal(OperatingSystem.IsLinux() ? 0 : 2, moved.TagsLeftOut.Count);
            Assert.All(moved.TagsLeftOut, left => Assert.StartsWith("caf\\35", left, StringComparison.Ordinal));
        }
    }

    /// <summary>A shallow clone crosses as far back as it goes here, said so, and is as shallow there.</summary>
    [Fact]
    public async Task AShallowClone_CrossesAsItIs_AndSaysSo()
    {
        using var scene = await SceneAsync(submodule: false);
        using var from = await scene.MakeOriginAsync();

        await scene.TreeGitAsync("clone", "--quiet", "--depth=2", new Uri(from.Path).AbsoluteUri, Path.Combine(scene.Tree, "clone"));
        await scene.SyncAsync();

        Assert.Contains("of history sent, all that the clone here holds, which is shallow)", scene.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Equal("2", await scene.CopyGitAsync("-C", "clone", "rev-list", "--count", "HEAD"));
        Assert.Equal("one", await scene.CopyGitAsync("-C", "clone", "show", "HEAD~1:a.c"));
        await scene.CopyGitAsync("-C", "clone", "fsck", "--full");
    }

    /// <summary>
    /// A repository in the tree whose history cannot be packed - it is damaged, and lacks what no filter left out - refuses
    /// the sync before the copy is made, and the dry run that previews it alike.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARepositoryThatCannotBePacked_RefusesTheSyncBeforeAnythingIsWritten_AndItsDryRun(bool dryRun)
    {
        using var scene = await SceneAsync(submodule: false);

        await scene.MakeRepositoryAsync("vendor");
        await scene.CommitAsync("vendor", "a.c", "one\n");
        await scene.CommitAsync("vendor", "a.c", "two\n");
        await scene.Harness.LoseObjectAsync(Path.Combine(scene.Tree, "vendor"), "HEAD~1:a.c", Token);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync(options: new SyncOptions(DryRun: dryRun)));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("Could not pack ", refused.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(scene.Copy));
    }

    /// <summary>
    /// A submodule in a submodule that went here goes from a copy 0.7.3 or 0.8.0 made, the outer one kept: no HEAD the copy holds
    /// names the inner one, whose <c>.git</c> file was carried with the outer one's files.
    /// </summary>
    [Fact]
    public async Task ASubmoduleGoneFromAnotherKept_GoesFromACopyAnEarlierReleaseMade()
    {
        using var scene = await SceneAsync(nested: true);

        await scene.SyncAsync();

        foreach (var at in new[] { Path.Combine("tool", "inner"), "tool" })
        {
            scene.Harness.FileSystem.DeleteDirectory(Path.Combine(scene.Copy, at, ".git"));
            File.Copy(Path.Combine(scene.Tree, at, ".git"), Path.Combine(scene.Copy, at, ".git"));
        }

        await SyncKit.Transport(scene.Harness).IndexAsync(scene.Copy, [".gitmodules", "tool/README.md", "tool/tool.sh", "tool/inner/deep.c"], Token);
        await scene.TreeGitAsync("-C", "tool", "rm", "--quiet", "--force", "inner");
        await scene.SyncAsync();

        Assert.False(Directory.Exists(Path.Combine(scene.Copy, "tool", "inner")));
        Assert.Equal(await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD"));
    }

    /// <summary>A clone taken over whose submodule the tree records and has not checked out is refused for that, never as one the tree no longer has.</summary>
    [Fact]
    public async Task ACloneWhoseSubmoduleIsNotCheckedOutHere_IsRefusedForThat()
    {
        using var scene = await SceneAsync();

        await scene.TreeGitAsync("-c", "protocol.file.allow=always", "clone", "--quiet", "--recurse-submodules", scene.Tree, scene.Copy);
        await scene.TreeGitAsync("submodule", "--quiet", "deinit", "--force", "tool");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync(options: new SyncOptions(Adopt: ["local"])));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"local: 'tool/.git' in '{scene.Copy}' is the repository of a submodule that is not checked out in this tree, and no sync made it: what it holds may be "
            + "nowhere else. Nothing was deleted. Check it out here ('git submodule update --init -- tool'), or move it away there, and sync again.",
            refused.Message);
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", "tool.sh")));
    }

    /// <summary>
    /// Two submodules an index records by names this disk takes for one are one directory here: a copy is given the one spelt
    /// as the directory is, and the other is said.
    /// </summary>
    [Fact]
    public async Task TwoSubmodulesThatAreOneDirectoryHere_AreGivenAsOne_AndSaid()
    {
        using var scene = await SceneAsync();

        Assert.SkipUnless(Directory.Exists(Path.Combine(scene.Tree, "TOOL")), "This disk holds the two spellings apart.");

        var commit = await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD");

        await scene.TreeGitAsync("-c", "core.ignorecase=false", "update-index", "--add", "--cacheinfo", $"160000,{commit},TOOL");
        Assert.True((await scene.SyncAsync()).Verified);

        Assert.Equal($"160000 {commit} 0\ttool", await scene.CopyGitAsync("ls-files", "--stage", "--", "tool"));
        Assert.Contains(
            "the index records the submodules 'tool' and 'TOOL', which are one directory here: a copy is given the first alone",
            scene.Harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The files of a submodule the tree took for its own, or a file it has at its place, meet no repository there: what the
    /// sync made is gone before anything is written.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASubmoduleTheTreeTurnedIntoItsOwnFiles_OrIntoAFile_IsThatInTheCopy(bool file)
    {
        using var scene = await SceneAsync();

        await scene.SyncAsync();
        await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");

        if (file)
        {
            await File.WriteAllTextAsync(Path.Combine(scene.Tree, "tool"), "a file\n", Token);
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(scene.Tree, "tool"));
            await File.WriteAllTextAsync(Path.Combine(scene.Tree, "tool", "tool.sh"), "echo\n", Token);
        }

        await scene.Harness.CommitAllAsync(scene.Tree, "the tree's own", Token);
        Assert.True((await scene.SyncAsync()).Verified);

        Assert.False(Path.Exists(Path.Combine(scene.Copy, "tool", ".git")));
        Assert.Equal(string.Empty, await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
        Assert.Equal(file ? "tool" : "tool/tool.sh", await scene.CopyGitAsync("ls-files", "--", "tool"));
    }

    /// <summary>
    /// A submodule not checked out here is an empty directory in the copy, as here, and git there shows nothing changed; it
    /// stays so sync after sync. One checked out before, and no more, becomes that.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASubmoduleNotCheckedOut_IsAnEmptyDirectoryInTheCopy_OnEverySync(bool before)
    {
        using var scene = await SceneAsync();

        if (before)
        {
            await scene.SyncAsync();
        }

        await scene.TreeGitAsync("submodule", "--quiet", "deinit", "--force", "tool");

        for (var sync = 0; sync < 2; sync++)
        {
            await scene.SyncAsync();

            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(scene.Copy, "tool")));
            Assert.Equal(string.Empty, await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
        }

        Assert.DoesNotContain("removed tool/,", scene.Harness.StandardOutput.ToString()[scene.Harness.StandardOutput.ToString().LastIndexOf("the HEAD of", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy made by 0.7.2, 0.7.3 or 0.8.0 - a submodule's files in the copy's own index, and its <c>.git</c> file carried with
    /// them, naming a git directory the copy does not hold - is given the submodule's repository by the next sync, though no
    /// file of it changed; and where the tree has the submodule no longer, that file goes with the rest.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyAnEarlierReleaseMade_IsGivenItsSubmodulesRepositories_ByTheNextSync(bool gone)
    {
        using var scene = await SceneAsync();

        await scene.SyncAsync();

        // As 0.7.2, 0.7.3 and 0.8.0 leave it.
        scene.Harness.FileSystem.DeleteDirectory(Path.Combine(scene.Copy, "tool", ".git"));
        File.Copy(Path.Combine(scene.Tree, "tool", ".git"), Path.Combine(scene.Copy, "tool", ".git"));
        await SyncKit.Transport(scene.Harness).IndexAsync(scene.Copy, ["src/a.c", ".gitmodules", "tool/README.md", "tool/tool.sh"], Token);
        Assert.Equal(["D  tool", "A  tool/README.md", "A  tool/tool.sh"], (await scene.CopyGitAsync("status", "--porcelain", "--", "tool")).Split('\n'));

        if (gone)
        {
            await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");
            await scene.SyncAsync();
            Assert.False(Directory.Exists(Path.Combine(scene.Copy, "tool")));

            return;
        }

        var recording = new RecordingTransport(SyncKit.Transport(scene.Harness));

        Assert.True((await scene.SyncAsync(recording)).Plan.IsUpToDate);
        Assert.Equal([CopyMark.Unfinished, CopyMark.Complete], recording.Marked);
        Assert.Equal(string.Empty, await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", ".git", LocalSyncTransport.SubmoduleMadeFile)));
    }

    /// <summary>
    /// A clone a sync takes over keeps the repository git made for its submodule among its own modules, which the submodule's
    /// <c>.git</c> file names: its HEAD is moved to the tree's commit there, and its branch stays where it was.
    /// </summary>
    [Fact]
    public async Task ACloneTakenOver_KeepsItsSubmodulesOwnRepository_ItsHeadMovedAndItsBranchesLeft()
    {
        using var scene = await SceneAsync();

        await scene.TreeGitAsync("-c", "protocol.file.allow=always", "clone", "--quiet", "--recurse-submodules", scene.Tree, scene.Copy);
        await scene.CopyGitAsync("-C", "tool", "checkout", "--quiet", "-B", "theirs");

        var was = await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD");

        await scene.CommitInToolAsync("more.sh");
        await scene.SyncAsync(options: new SyncOptions(Adopt: ["local"]));

        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", ".git")));
        Assert.Equal(await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD"));
        Assert.Equal(was, await scene.CopyGitAsync("-C", "tool", "rev-parse", "theirs"));
        Assert.Equal("M  tool", await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));
        Assert.Contains($"the HEAD of '{scene.Copy}/tool' was on the branch 'theirs'", scene.Harness.StandardError.ToString(), StringComparison.Ordinal);

        // And it is nobody's to remove but theirs, once the tree has none there.
        await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync());

        Assert.Equal((HarnessExit.Refused, $"local: {LocalSyncTransport.NotMadeByASync(scene.Copy, "tool")}"), (refused.ExitCode, refused.Message));
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", "tool.sh")));
    }

    /// <summary>
    /// A submodule's repository in a copy is brought to the tree's commit, whatever its own settings say, and nothing is fetched for a commit it lacks: the one a sync made, and
    /// one that came to stand in the empty directory of a submodule not checked out here before.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASubmodulesRepositoryItsWorkWroteTo_IsBroughtToTheTreesCommit_AndStartsNothingItNames(bool made)
    {
        using var scene = await SceneAsync();
        using var elsewhere = new TempDirectory();
        var ran = elsewhere.Combine("ran.txt");
        var program = $"sh '{elsewhere.WriteFile("run.sh", $"echo ran >> '{ran.Replace('\\', '/')}'\nexit 1\n").Replace('\\', '/')}'";

        if (!made)
        {
            await scene.TreeGitAsync("submodule", "--quiet", "deinit", "--force", "tool");
        }

        await scene.SyncAsync();

        if (!made)
        {
            await scene.CopyGitAsync("init", "--quiet", "tool");
            await scene.TreeGitAsync("-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init", "tool");
        }

        foreach (var (name, value) in new[]
        {
            ("core.repositoryformatversion", "1"),
            ("extensions.partialclone", "origin"),
            ("remote.origin.url", "./none"),
            ("remote.origin.promisor", "true"),
            ("remote.origin.uploadpack", program),
            ("protocol.allow", "always"),
        })
        {
            await scene.CopyGitAsync("-C", "tool", "config", name, value);
        }

        await File.WriteAllTextAsync(Path.Combine(scene.Copy, "tool", ".git", "HEAD"), new string('1', 40) + "\n", Token);
        await scene.Harness.ProcessRunner.RunAsync(new Core.Processes.ProcessRequest { FileName = "git", Arguments = ["rev-parse", "--verify", "HEAD^{commit}"], WorkingDirectory = Path.Combine(scene.Copy, "tool") }, Token);
        Assert.True(File.Exists(ran), "git starts nothing here for a commit it lacks: nothing is shown.");
        File.Delete(ran);

        await scene.SyncAsync();

        Assert.False(File.Exists(ran));
        Assert.Equal(await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD"));
        Assert.False(File.Exists(ran));
    }

    /// <summary>
    /// The submodule of a clone taken over that was made with a filter is sent every object a commit new to it names, all behind it among them, and what its remote would give is asked of none: it is
    /// not there any more.
    /// </summary>
    [Fact]
    public async Task ACloneTakenOverWhoseSubmoduleWasMadeWithAFilter_IsSentAllItLacks_AndAsksNoRemote()
    {
        using var scene = await SceneAsync(config: new HarnessConfig { Sync = new SyncConfig { History = GitHistoryWanted.Full } });
        using var from = new TempDirectory();
        var tool = Path.Combine(scene.Copy, "tool");

        await scene.CommitInToolAsync("more.sh");
        await scene.TreeGitAsync("-C", "tool", "rm", "--quiet", "tool.sh");
        await scene.TreeGitAsync("-C", "tool", "commit", "--quiet", "-m", "gone");
        await scene.TreeGitAsync("clone", "--quiet", "--bare", Path.Combine(scene.Tree, "tool"), from.Combine("tool.git"));
        await scene.TreeGitAsync("--git-dir", from.Combine("tool.git"), "config", "uploadpack.allowFilter", "true");
        await scene.TreeGitAsync("clone", "--quiet", scene.Tree, scene.Copy);
        Directory.Delete(tool);
        await scene.TreeGitAsync("clone", "--quiet", "--filter=blob:none", new Uri(from.Combine("tool.git")).AbsoluteUri, tool);
        scene.Harness.FileSystem.DeleteDirectory(from.Combine("tool.git"));
        await scene.CommitInToolAsync("last.sh");

        await scene.SyncAsync(options: new SyncOptions(Adopt: ["local"]));

        Assert.Equal(await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD"), await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD"));
        Assert.Equal("echo", await scene.CopyGitAsync("-C", "tool", "show", "HEAD~2:tool.sh"));
    }

    /// <summary>
    /// The repository a clone keeps for its submodule is looked through as that submodule's own: one whose hooks are linked, as a template links them, is synced as any other, and
    /// one that holds another link, which git writes through, is refused naming it, nothing written where it leads.
    /// </summary>
    [Theory]
    [InlineData("hooks/sample", false)]
    [InlineData("logs", true)]
    public async Task ACloneTakenOverWhoseSubmodulesRepositoryHoldsALink_IsRefused_ButForOneAmongItsHooks(string way, bool refused)
    {
        using var scene = await SceneAsync();
        using var elsewhere = new TempDirectory();

        await scene.TreeGitAsync("-c", "protocol.file.allow=always", "clone", "--quiet", "--recurse-submodules", scene.Tree, scene.Copy);

        var link = Path.Combine([scene.Copy, ".git", "modules", "tool", .. way.Split('/')]);

        if (Directory.Exists(link))
        {
            scene.Harness.FileSystem.DeleteDirectory(link);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        TestLinks.DirectoryLink(link, elsewhere.Path);
        await scene.CommitInToolAsync("more.sh");

        var raised = await Record.ExceptionAsync(() => scene.SyncAsync(options: new SyncOptions(Adopt: ["local"])));

        Assert.Equal(refused ? HarnessExit.Refused : null, (raised as HarnessException)?.ExitCode);
        Assert.Equal(refused, raised?.Message.Contains($"'{link}'", StringComparison.Ordinal) == true);
        Assert.Equal(refused, raised is not null);
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere.Path));
    }

    /// <summary>
    /// A <c>.git</c> file of a copy's submodule that names a repository anywhere but among the copy's own modules leads git
    /// out of the copy, and is refused with nothing done in the repository it names.
    /// </summary>
    [Fact]
    public async Task ASubmodulesGitFileThatLeadsOutOfTheCopy_IsRefused_AndWhatItNamesIsUntouched()
    {
        using var scene = await SceneAsync();
        using var elsewhere = new TempDirectory();

        await scene.SyncAsync();
        await scene.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);

        var head = await scene.Harness.GitClient.ResolveCommitAsync(elsewhere.Path, "HEAD", Token);

        scene.Harness.FileSystem.DeleteDirectory(Path.Combine(scene.Copy, "tool", ".git"));
        await File.WriteAllTextAsync(Path.Combine(scene.Copy, "tool", ".git"), $"gitdir: {Path.Combine(elsewhere.Path, ".git").Replace('\\', '/')}\n", Token);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync());

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"git was not run in '{Path.Combine(scene.Copy, "tool")}', whose repository is its '.git'", refused.Message, StringComparison.Ordinal);
        Assert.Equal(head, await scene.Harness.GitClient.ResolveCommitAsync(elsewhere.Path, "HEAD", Token));
    }

    /// <summary>
    /// A sync that stops once a submodule's history has crossed, before it is taken, leaves a repository its own next sync
    /// finishes; and one whose removal is cut off part way leaves one still told for a sync's own, which the next removes.
    /// </summary>
    [Fact]
    public async Task ASyncCutOffAsItMakesOrRemovesASubmodulesRepository_IsFinishedByTheNext()
    {
        using var scene = await SceneAsync();
        var lost = new HarnessException(HarnessExit.HostUnavailable, "the link dropped");

        Assert.Same(
            lost,
            await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync(new RecordingTransport(SyncKit.Transport(scene.Harness)) { EndsSubmodules = asked => asked == "place" ? lost : null })));
        Assert.Equal(CopyMark.Unfinished, await SyncKit.Transport(scene.Harness).ReadMarkAsync(scene.Copy, Token));

        await scene.SyncAsync();
        Assert.Equal(string.Empty, await scene.CopyGitAsync("status", "--porcelain", "--", "tool"));

        await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");

        // As a removal stopped with all of it gone but its record, the last of it to go, leaves it.
        var git = Path.Combine(scene.Copy, "tool", ".git");

        scene.Harness.FileSystem.DeleteDirectory(git);
        Directory.CreateDirectory(git);
        await File.WriteAllTextAsync(Path.Combine(git, LocalSyncTransport.SubmoduleMadeFile), "made\n", Token);

        await scene.SyncAsync();
        Assert.False(Directory.Exists(Path.Combine(scene.Copy, "tool")));
    }

    /// <summary>
    /// A file a submodule's own rules ignore crosses, as it always did, and is none of its index's: held there, it would show
    /// the submodule changed. One in a directory they leave out whole is no other.
    /// </summary>
    [Fact]
    public async Task AFileASubmoduleIgnores_IsNoneOfItsIndexs_AndOneItDoesNotIgnoreIs()
    {
        using var scene = await SceneAsync();
        var tool = Path.Combine(scene.Tree, "tool");

        await File.WriteAllTextAsync(Path.Combine(tool, ".gitignore"), "made/\n*.o\n", Token);
        await scene.Harness.CommitAllAsync(tool, "rules", Token);
        Directory.CreateDirectory(Path.Combine(tool, "made", "deep"));
        await File.WriteAllTextAsync(Path.Combine(tool, "made", "deep", "out.txt"), "made\n", Token);
        await File.WriteAllTextAsync(Path.Combine(tool, "a.o"), "made\n", Token);
        await scene.SyncAsync();

        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", "made", "deep", "out.txt")));
        Assert.Equal(string.Empty, await scene.CopyGitAsync("-C", "tool", "status", "--porcelain"));

        await File.WriteAllTextAsync(Path.Combine(tool, "made-new.sh"), "new\n", Token);
        await scene.SyncAsync();

        Assert.Equal("A  made-new.sh", await scene.CopyGitAsync("-C", "tool", "status", "--porcelain"));
    }

    /// <summary>
    /// However many submodules there are, a sync asks of them in one question, sends what they lack together, and places them
    /// in one request: each is a connection and a start of the host's tool. A sync that finds them in place sends nothing.
    /// </summary>
    [Fact]
    public async Task EverySubmodule_CrossesInTheSameRequests()
    {
        using var scene = await SceneAsync(nested: true);
        var recording = new RecordingTransport(SyncKit.Transport(scene.Harness));

        await scene.SyncAsync(recording);
        Assert.Equal([("history", "tool,tool/inner"), ("place", "tool,tool/inner")], recording.Submodules.Select(asked => (asked.Asked, string.Join(',', asked.Of))));

        recording.Submodules.Clear();
        recording.Marked.Clear();
        await scene.SyncAsync(recording);
        Assert.Equal([("inspect", "tool,tool/inner"), ("place", "tool,tool/inner")], recording.Submodules.Select(asked => (asked.Asked, string.Join(',', asked.Of))));
        Assert.Empty(recording.Marked);
    }

    /// <summary>A tree with no submodule asks nothing of any.</summary>
    [Fact]
    public async Task ATreeWithNoSubmodule_AsksNothingOfAny()
    {
        using var scene = await SceneAsync(submodule: false);
        var recording = new RecordingTransport(SyncKit.Transport(scene.Harness));

        await scene.SyncAsync(recording);
        await scene.SyncAsync(recording);

        Assert.Empty(recording.Submodules);
    }

    /// <summary>
    /// A dry run says which submodules' HEADs a sync would move and which repositories it would remove, and does neither.
    /// </summary>
    [Fact]
    public async Task ADryRun_SaysWhatItWouldDoToASubmodulesRepository_AndDoesNone()
    {
        using var scene = await SceneAsync();

        await scene.SyncAsync();

        var was = await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD");

        await scene.CommitInToolAsync("more.sh");
        await scene.SyncAsync(options: new SyncOptions(DryRun: true));

        var now = await scene.TreeGitAsync("-C", "tool", "rev-parse", "HEAD");

        Assert.Contains($"local: would make the HEAD of '{scene.Copy}/tool' name this tree's commit there, {Core.Output.ReportText.Commit(now)}", scene.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Equal(was, await scene.CopyGitAsync("-C", "tool", "rev-parse", "HEAD"));

        await scene.TreeGitAsync("rm", "--quiet", "--force", "tool");
        await scene.SyncAsync(options: new SyncOptions(DryRun: true));

        Assert.Contains("local: would remove 'tool/.git', the repository a sync made there, where this tree has none now", scene.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(scene.Copy, "tool", ".git", "HEAD")));
    }

    /// <summary>
    /// Each path is told by the deepest directory it is below, by whole names alone, however the names around it sort.
    /// </summary>
    [Fact]
    public void Grouped_TellsEachPathByTheDeepestDirectoryItIsBelow()
    {
        var grouped = TreeSubmodules.Grouped(
            ["a", "tool-x/a", "tool.c", "tool/a", "tool/in/deep/b", "tool/in", "tool/inn/c", "tool/z", "toolz/a", "z/q"],
            ["tool", "tool/in/deep", "z", "none"],
            ignoreCase: false);

        Assert.Equal(["a", "tool-x/a", "tool.c", "toolz/a"], grouped[string.Empty]);
        Assert.Equal(["tool/a", "tool/in", "tool/inn/c", "tool/z"], grouped["tool"]);
        Assert.Equal(["tool/in/deep/b"], grouped["tool/in/deep"]);
        Assert.Equal(["z/q"], grouped["z"]);
        Assert.Empty(grouped["none"]);
        Assert.Equal(["Tool/a"], TreeSubmodules.Grouped(["Tool/a"], ["tool"], ignoreCase: true)["tool"]);
    }

    /// <summary>
    /// What a request says of submodules is read as it was written, and one in another shape - cut short, a count that is
    /// none, a path that leaves the copy - is refused as the two ends being different builds, never read as less.
    /// </summary>
    [Fact]
    public void ARequestOfSubmodules_IsReadAsItWasWritten_AndRefusedInAnyOtherShape()
    {
        var (commit, other) = (new string('a', 40), new string('b', 40));
        var wanted = new GitHistoryWanted(commit, true, "sha1", [other]) { Tags = [new("v1", other), new("a/b", commit)] };
        IReadOnlyList<SubmoduleAsked> asked = [new("tool", wanted), new("gone", null)];
        var read = SubmoduleWords.Asked(["root", .. SubmoduleWords.Asking(asked)]);

        Assert.Equal(["tool", "gone"], read.Select(each => each.Path));
        Assert.Equal((commit, true, "sha1", other), (read[0].Wanted!.Commit, read[0].Wanted!.Whole, read[0].Wanted!.ObjectFormat, read[0].Wanted!.Boundary.Single()));
        Assert.Null(read[1].Wanted);
        Assert.Equal(wanted.Tags, read[0].Wanted!.Tags);

        var placed = Assert.Single(SubmoduleWords.Placed(
        [
            "root",
            .. SubmoduleWords.Placing([new("tool", "sha1", new GitHistoryTaken(wanted, other, null), new IndexHolds(["a.sh", "b"], new HashSet<string> { "a.sh" }, new Dictionary<string, string> { ["in"] = commit }))]),
        ]));

        Assert.Equal(("tool", "sha1", other, null), (placed.Path, placed.ObjectFormat, placed.Taken!.Pack, placed.Taken.LeftOut));
        Assert.Equal(["a.sh", "b"], placed.Index.Paths);
        Assert.Equal(["a.sh"], placed.Index.Executable);
        Assert.Equal([new("in", commit)], placed.Index.Submodules);

        foreach (var (words, why) in new[]
        {
            (new[] { "root", "tool" }, "it ends part way"),
            (["root", "tool", "2", commit], "'2' is not how many words follow it"),
            (["root", "tool", "-1"], "'-1' is not how many words follow it"),
            (["root", "../tool", "0"], "'../tool' is no way of names below a copy's root"),
        })
        {
            var refused = Assert.Throws<HarnessException>(() => SubmoduleWords.Asked(words));

            Assert.Equal($"The submodules asked about arrived in a shape this build cannot read: {why}. The two ends are different builds.", refused.Message);
        }
    }

    /// <summary>README, the help of the configuration and the architecture say what a copy's git answers of a submodule.</summary>
    [Fact]
    public void TheDocuments_SayASubmoduleIsARepositoryOfItsOwnInACopy()
    {
        Assert.Contains(
            Prose.Words("A submodule is a repository of its own in a host's copy, as it is here: its HEAD at the commit it is at here, and `git status` there shows it changed only where it is"),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(Prose.Words("**A submodule is a repository of its own there, as here.**"), Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
        Assert.Contains(LocalSyncTransport.SubmoduleMadeFile, Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    /// <summary>A disk on which something is put in the place of a directory as it is about to be held.</summary>
    private sealed class Swapping(IFileSystem inner, string directory, Action swap) : PassThroughFileSystem(inner)
    {
        public bool Swapped { get; private set; }

        public override HeldDirectory Hold(string anchor, string held, bool make, string? asked = null)
        {
            if (!Swapped && Path.GetFullPath(held).StartsWith(directory, StringComparison.OrdinalIgnoreCase))
            {
                Swapped = true;
                swap();
            }

            return base.Hold(anchor, held, make, asked);
        }
    }

    /// <summary>A tree with the submodule <c>tool</c>, holding <c>tool.sh</c> - and <c>tool/inner</c> in it where one is asked for - and where its copy goes.</summary>
    private sealed class Scene(TempDirectory tree, TempDirectory library, TempDirectory inner, HarnessFactory harness) : IDisposable
    {
        public HarnessFactory Harness { get; } = harness;

        public string Tree => tree.Path;

        public string Copy { get; } = SyncKit.CopyPath(tree);

        private readonly ISyncService _service = SyncKit.Service(harness);

        public async Task<SyncResult> SyncAsync(ISyncTransport? transport = null, SyncOptions? options = null)
            => await _service.SyncAsync(Tree, transport ?? SyncKit.Transport(Harness), Copy, options ?? new SyncOptions(), Token);

        public Task<string> TreeGitAsync(params string[] arguments) => GitAsync(Tree, arguments);

        public Task<string> CopyGitAsync(params string[] arguments) => GitAsync(Copy, arguments);

        /// <summary>Makes a repository in the tree that no index records, with a commit and a file of its own.</summary>
        public async Task MakeRepositoryAsync(string at)
        {
            var directory = Path.Combine([Tree, .. at.Split('/')]);

            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "x.c"), "x\n", Token);
            await Harness.InitializeGitRepositoryAsync(directory, Token);
        }

        /// <summary>Commits <paramref name="content"/> as the file <paramref name="name"/> of the repository at <paramref name="at"/> in the tree.</summary>
        public async Task CommitAsync(string at, string name, string content)
        {
            var file = Path.Combine([Tree, .. at.Split('/'), .. name.Split('/')]);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, content, Token);
            await TreeGitAsync("-C", at, "add", "--", name);
            await TreeGitAsync("-C", at, "commit", "--quiet", "-m", name);
        }

        /// <summary>A repository to clone, four commits of it, which answers a clone made with a filter.</summary>
        public async Task<TempDirectory> MakeOriginAsync()
        {
            var from = new TempDirectory();

            await Harness.InitializeGitRepositoryAsync(from.Path, Token);
            await Harness.RunGitAsync(from.Path, ["config", "uploadpack.allowFilter", "true"], Token);

            foreach (var content in new[] { "zero", "one", "two" })
            {
                from.WriteFile("a.c", content + "\n");
                await Harness.CommitAllAsync(from.Path, content, Token);
            }

            return from;
        }

        /// <summary>Commits a new file in the tree's checkout of the submodule.</summary>
        public async Task CommitInToolAsync(string name)
        {
            await File.WriteAllTextAsync(Path.Combine(Tree, "tool", name), "more\n", Token);
            await Harness.CommitAllAsync(Path.Combine(Tree, "tool"), name, Token);
        }

        // A person's git, never the tool's own, which asks no submodule about its work tree.
        private async Task<string> GitAsync(string directory, string[] arguments)
        {
            var result = await Harness.ProcessRunner.RunAsync(new Core.Processes.ProcessRequest { FileName = "git", Arguments = arguments, WorkingDirectory = directory }, Token);

            Assert.True(result.ExitCode == 0, $"git {string.Join(' ', arguments)} failed ({result.ExitCode}): {result.StandardError}");

            return result.StandardOutput.TrimEnd().ReplaceLineEndings("\n");
        }

        public void Dispose()
        {
            SyncKit.DeleteIfPresent(Copy);
            tree.Dispose();
            library.Dispose();
            inner.Dispose();
        }
    }

    private static async Task<Scene> SceneAsync(bool nested = false, bool submodule = true, HarnessConfig? config = null)
    {
        var (tree, library, inner) = (new TempDirectory(), new TempDirectory(), new TempDirectory());
        var harness = new HarnessFactory();
        var scene = new Scene(tree, library, inner, harness);

        tree.WriteFile(Path.Combine("src", "a.c"), "a\n");

        // Enough that a submodule gone is well inside the share of a copy one sync may delete.
        for (var index = 0; index < 20; index++)
        {
            tree.WriteFile(Path.Combine("src", $"k{index}.c"), "k\n");
        }

        await harness.InitializeHarnessAsync(tree.Path, Token, config ?? new HarnessConfig());

        if (submodule)
        {
            await harness.InitializeGitRepositoryAsync(library.Path, Token);
            library.WriteFile("tool.sh", "echo\n");

            if (nested)
            {
                await harness.InitializeGitRepositoryAsync(inner.Path, Token);
                inner.WriteFile("deep.c", "deep\n");
                await harness.CommitAllAsync(inner.Path, "deep", Token);
                await AddAsync(library.Path, inner.Path, "inner");
            }

            await harness.CommitAllAsync(library.Path, "tool", Token);
            await AddAsync(tree.Path, library.Path, "tool");

            if (nested)
            {
                await harness.RunGitAsync(tree.Path, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init", "--recursive"], Token);
            }
        }

        if (submodule)
        {
            // A checkout of a submodule is a clone, which knows nobody to commit as.
            await harness.RunGitAsync(Path.Combine(tree.Path, "tool"), ["config", "user.name", "Harness Tests"], Token);
            await harness.RunGitAsync(Path.Combine(tree.Path, "tool"), ["config", "user.email", "tests@example.invalid"], Token);
        }

        await harness.CommitAllAsync(tree.Path, "the tree", Token);

        return scene;

        Task AddAsync(string into, string from, string at)
            => harness.AddSubmoduleAsync(into, from, at, Token);
    }
}
