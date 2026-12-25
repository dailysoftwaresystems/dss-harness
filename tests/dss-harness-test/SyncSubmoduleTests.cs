using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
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
        var transport = agent ? (ISyncTransport)SyncKit.AgentHere(scene.Harness) : SyncKit.Transport(scene.Harness);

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
            $"local: removed tool/.git, the repository a sync made for a submodule this tree has none of there",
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
    /// A repository in the tree that no index records crosses as its files, without its <c>.git</c>: the machine's own, as
    /// the tree's is.
    /// </summary>
    [Fact]
    public async Task ARepositoryOfTheTreeNoIndexRecords_CrossesAsItsFiles_WithoutItsGit()
    {
        using var scene = await SceneAsync(submodule: false);
        var clone = Path.Combine(scene.Tree, "clone");

        Directory.CreateDirectory(clone);
        await scene.Harness.InitializeGitRepositoryAsync(clone, Token);

        var synced = await scene.SyncAsync();

        Assert.True(synced.Verified);
        Assert.Equal(["README.md"], Directory.EnumerateFileSystemEntries(Path.Combine(scene.Copy, "clone")).Select(Path.GetFileName));
        Assert.Equal("clone/README.md", await scene.CopyGitAsync("ls-files", "--", "clone"));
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

        // All of it but its record goes, and then the machine will not let the record go.
        var git = Path.Combine(scene.Copy, "tool", ".git");
        var held = SyncKit.Transport(scene.Harness, new UnemptiableAtLast(scene.Harness.FileSystem, git));
        var stopped = await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync(held));

        Assert.Equal(LegExit.InputsMoved, stopped.ExitCode);
        Assert.Equal([LocalSyncTransport.SubmoduleMadeFile], Directory.EnumerateFileSystemEntries(git).Select(Path.GetFileName));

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

        Assert.Contains("local: would remove 'tool/.git', the repository a sync made for a submodule this tree has none of there", scene.Harness.StandardOutput.ToString(), StringComparison.Ordinal);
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
        var wanted = new GitHistoryWanted(commit, true, "sha1", [other]);
        IReadOnlyList<SubmoduleAsked> asked = [new("tool", wanted), new("gone", null)];
        var read = SubmoduleWords.Asked(["root", .. SubmoduleWords.Asking(asked)]);

        Assert.Equal(["tool", "gone"], read.Select(each => each.Path));
        Assert.Equal((commit, true, "sha1", other), (read[0].Wanted!.Commit, read[0].Wanted!.Whole, read[0].Wanted!.ObjectFormat, read[0].Wanted!.Boundary.Single()));
        Assert.Null(read[1].Wanted);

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

    /// <summary>A disk on which a git directory's own removal is refused once all but one file of it is gone.</summary>
    private sealed class UnemptiableAtLast(IFileSystem inner, string git) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => Directory.Exists(git)
                && Directory.EnumerateFileSystemEntries(git).Count() == 1
                && string.Equals(Path.GetFullPath(directory), Path.GetDirectoryName(git), StringComparison.OrdinalIgnoreCase)
                    ? throw new UnauthorizedAccessException("Access to the path is denied.")
                    : base.Hold(anchor, directory, make, asked);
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
            => harness.RunGitAsync(into, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", from, at], Token);
    }
}
