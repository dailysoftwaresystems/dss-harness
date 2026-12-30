using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// A sync from a tree an isolated agent works over gives the copy the tree's history as from any other: what the sync asks
/// git of the tree's own repository names no git a place the agent's work writes, whichever kind of tree it is.
/// </summary>
public sealed class SyncPinnedTreeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The copy is at the tree's commit, with that commit's history packed for it: from the main checkout, from an agent's own
    /// repository, pinned or met below the main checkout's pin, and from a linked worktree. Nothing of the packing stays in the
    /// tree's git directory.
    /// </summary>
    /// <param name="kind">Which tree is synced.</param>
    [Theory]
    [InlineData("main")]
    [InlineData("agent")]
    [InlineData("agent below")]
    [InlineData("linked")]
    public async Task ACopy_IsGivenThePinnedTreesHistory(string kind)
    {
        using var scene = await SceneAsync();
        var (tree, gitDirectory) = await scene.TreeAsync(kind);
        var transport = new RecordingTransport(SyncKit.Transport(scene.Harness));

        await scene.SyncAsync(tree, transport, scene.Copy);

        Assert.Single(transport.HistoryTaken);
        Assert.NotEmpty(transport.HistorySent);
        Assert.Equal(await scene.HeadAsync(tree), await scene.HeadAsync(scene.Copy));
        Assert.Empty(Directory.EnumerateFileSystemEntries(gitDirectory, "*history*"));
    }

    /// <summary>A submodule of the pinned main checkout is a repository of its own in the copy, at the commit it is at here.</summary>
    [Fact]
    public async Task ASubmoduleOfAPinnedTree_IsGivenItsHistoryToo()
    {
        using var scene = await SceneAsync(submodule: true);
        var (tree, _) = await scene.TreeAsync("main");

        await scene.SyncAsync(tree, SyncKit.Transport(scene.Harness), scene.Copy);

        Assert.True(Directory.Exists(Path.Combine(scene.Copy, "tool", ".git")) || File.Exists(Path.Combine(scene.Copy, "tool", ".git")));
        Assert.Equal(await scene.HeadAsync(Path.Combine(tree, "tool")), await scene.HeadAsync(Path.Combine(scene.Copy, "tool")));
    }

    /// <summary>A copy kept inside the pinned main checkout, whose git is met as the agent's own work too, takes the history sent to it.</summary>
    [Fact]
    public async Task ACopyInsideThePinnedTree_TakesTheHistorySentToIt()
    {
        using var scene = await SceneAsync();
        var (tree, _) = await scene.TreeAsync("main");
        var copy = Path.Combine(tree, HarnessLayoutLegs, "x");

        await scene.SyncAsync(tree, SyncKit.Transport(scene.Harness, git: scene.Pinned), copy);

        Assert.Equal(await scene.HeadAsync(tree), await scene.HeadAsync(copy));
        Assert.Equal("a\n", (await scene.Harness.RunGitAsync(copy, ["show", "HEAD:src/a.c"], Token)).StandardOutput);
        Assert.False(Directory.Exists(Path.Combine(copy, ".git", "dssharness-incoming")));
    }

    /// <summary>
    /// A copy kept inside the pinned main checkout holds each submodule as a repository of its own at the tree's commit, one in another among
    /// them, by its first sync and by the next, which brings what is new; and one whose making was cut off - the copy's own, a submodule's beside its
    /// record alone, with part of what git made in place, or whole with the directory it was made in still there - is made whole by the next sync, with nothing left beside it.
    /// </summary>
    [Fact]
    public async Task ACopyInsideThePinnedTree_HoldsEachSubmoduleAsARepositoryOfItsOwn_AndOneCutOffIsFinished()
    {
        using var scene = await SceneAsync(submodule: true, inner: true);
        var (tree, _) = await scene.TreeAsync("main");
        var copy = Path.Combine(tree, HarnessLayoutLegs, "x");
        string[] repositories = ["", "tool", Path.Combine("tool", "inner")];

        await SyncedAsync();

        await File.WriteAllTextAsync(Path.Combine(tree, "tool", "new.c"), "new\n", Token);
        await scene.Harness.RunGitAsync(Path.Combine(tree, "tool"), ["add", "new.c"], Token);
        await scene.Harness.RunGitAsync(Path.Combine(tree, "tool"), ["-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "--quiet", "-m", "new"], Token);
        await SyncedAsync();
        Assert.Equal("new\n", (await scene.Harness.RunGitAsync(Path.Combine(copy, "tool"), ["show", "HEAD:new.c"], Token)).StandardOutput);

        foreach (var repository in repositories)
        {
            foreach (var kept in new string[][] { [], ["config", "objects"] })
            {
                var git = Path.Combine(copy, repository, ".git");

                foreach (var entry in Directory.GetFileSystemEntries(git).Where(entry => Path.GetFileName(entry) is var name && name != LocalSyncTransport.SubmoduleMadeFile && !kept.Contains(name)))
                {
                    if (Directory.Exists(entry))
                    {
                        scene.Harness.FileSystem.DeleteDirectory(entry);
                    }
                    else
                    {
                        File.Delete(entry);
                    }
                }

                await SyncedAsync();
            }

            // As one ended once the repository was whole leaves what it was made in.
            await scene.Harness.RunGitAsync(Directory.CreateDirectory(RepositoryBeside.PlaceOf(Path.Combine(copy, repository))).FullName, ["init", "--quiet", "."], Token);
            await SyncedAsync();
        }

        async Task SyncedAsync()
        {
            // A person may write a copy's place with a separator at its end.
            await scene.SyncAsync(tree, SyncKit.Transport(scene.Harness, git: scene.Pinned), copy + Path.DirectorySeparatorChar);

            foreach (var repository in repositories)
            {
                var at = Path.Combine(copy, repository);

                Assert.True(File.Exists(Path.Combine(at, ".git", "HEAD")), repository);
                Assert.Equal(await scene.HeadAsync(Path.Combine(tree, repository)), await scene.HeadAsync(at));
                Assert.DoesNotContain(Directory.GetFileSystemEntries(Path.GetDirectoryName(at)!), Core.FileSystem.TemporaryBeside.Is);
            }
        }
    }

    /// <summary>
    /// An agent's tree whose <c>.git</c> its work put another in place of - a file that names a repository elsewhere - gives a
    /// copy nothing: the sync is refused, and no repository is made there.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseGitTheWorkReplaced_IsStillRefused()
    {
        using var scene = await SceneAsync();
        var (tree, _) = await scene.TreeAsync("agent below");
        using var elsewhere = new TempDirectory();
        await scene.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);

        scene.Harness.FileSystem.DeleteDirectory(Path.Combine(tree, ".git"));
        await File.WriteAllTextAsync(Path.Combine(tree, ".git"), $"gitdir: {Path.Combine(elsewhere.Path, ".git")}\n", Token);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.Pinned.ResolveGitDirectoryAsync(tree, Path.Combine(tree, ".git"), Token));

        Assert.Contains("the tool neither made nor pinned", refused.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<HarnessException>(() => scene.SyncAsync(tree, SyncKit.Transport(scene.Harness), scene.Copy));
        Assert.False(Directory.Exists(Path.Combine(scene.Copy, ".git")));
    }

    /// <summary>
    /// A pinned tree is asked of the git directory it was pinned to, whatever its <c>.git</c> names since: never of the
    /// repository the work made it name.
    /// </summary>
    [Fact]
    public async Task APinnedTreeWhoseGitFileNamesAnother_IsAskedOfItsOwn()
    {
        using var scene = await SceneAsync();
        var (tree, gitDirectory) = await scene.TreeAsync("linked");
        using var elsewhere = new TempDirectory();
        await scene.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);

        // git hides the file on Windows, where none that is hidden is written over in place.
        File.Delete(Path.Combine(tree, ".git"));
        await File.WriteAllTextAsync(Path.Combine(tree, ".git"), $"gitdir: {Path.Combine(elsewhere.Path, ".git")}\n", Token);

        Assert.Equal(gitDirectory, await scene.Pinned.ResolveGitDirectoryAsync(tree, Path.Combine(tree, ".git"), Token));
    }

    /// <summary>A submodule's directory whose <c>.git</c> is an empty directory is no repository of its own, below a pinned tree as anywhere.</summary>
    [Fact]
    public async Task AnEmptyGitDirectoryBelowAPinnedTree_IsNoRepository()
    {
        using var scene = await SceneAsync();
        var (tree, _) = await scene.TreeAsync("main");
        var git = Directory.CreateDirectory(Path.Combine(tree, "tool", ".git")).FullName;

        Assert.Null(await scene.Harness.GitClient.ResolveGitDirectoryAsync(tree, git, Token));
        Assert.Null(await scene.Pinned.ResolveGitDirectoryAsync(tree, git, Token));
    }

    /// <summary>A linked worktree the work writes tells which main checkout it is of, as any other does.</summary>
    [Fact]
    public async Task TheMainCheckoutOfAPinnedLinkedWorktree_IsTold()
    {
        using var scene = await SceneAsync();
        var (tree, _) = await scene.TreeAsync("linked");

        Assert.Equal(scene.Main, (await scene.Pinned.GetMainWorktreeAsync(tree, Token))?.Path);
    }

    /// <summary>
    /// A main checkout whose git directory is kept apart from it is told as the main checkout, from itself and from a linked
    /// worktree of it, where an isolated agent works over them: never its git directory, in which the tool's state would be kept.
    /// </summary>
    /// <param name="linked">Whether it is asked from the linked worktree.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMainCheckoutWhoseGitDirectoryIsApart_IsStillTheMainCheckoutWherePinned(bool linked)
    {
        using var scene = await SceneAsync();
        var (checkout, tree) = await scene.ApartAsync();
        var asked = linked ? tree : checkout;

        Assert.Equal(checkout, (await scene.Pinned.GetMainWorktreeAsync(asked, Token))?.Path);
        Assert.Equal(
            new Core.Repository.HarnessLayout(asked, checkout),
            await scene.Locator.LocateAsync(asked, Token));
    }

    /// <summary>
    /// Where the pins do not say which checkout such a git directory is of, and git was not let near it, no main checkout is
    /// made up: the question is refused.
    /// </summary>
    [Fact]
    public async Task AGitDirectoryNoPinSaysTheCheckoutOf_IsNeverTakenForTheMainCheckout()
    {
        using var scene = await SceneAsync();
        var (_, tree) = await scene.ApartAsync(pinsCheckout: false);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.Pinned.GetMainWorktreeAsync(tree, Token));

        Assert.Contains("git could not tell whether", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A submodule's git directory, asked itself, answers below a pinned main checkout as below any other; the checkout's own,
    /// named by git's own option, is refused.
    /// </summary>
    [Fact]
    public async Task ASubmodulesGitDirectoryBelowAPinnedTree_AskedItself_Answers_AndTheTreesOwnIsRefused()
    {
        using var scene = await SceneAsync(submodule: true);
        var (tree, gitDirectory) = await scene.TreeAsync("main");

        var answered = await scene.Pinned.RunInRepositoryAsync(Path.Combine(gitDirectory, "modules", "tool"), ["rev-parse", "--verify", "HEAD"], Token);

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(await scene.HeadAsync(Path.Combine(tree, "tool")), answered.StandardOutput.Trim());

        var refused = await scene.Pinned.RunInRepositoryAsync(gitDirectory, ["rev-parse", "--verify", "HEAD"], Token);

        Assert.False(refused.Succeeded);
        Assert.Contains($"its own option '--git-dir' names '{gitDirectory}'", refused.StandardError, StringComparison.Ordinal);
    }

    /// <summary>
    /// A linked worktree inside the main checkout, at a place git does not ignore, is another tree of the same repository: a
    /// copy is made without it, a line names it, and the rest crosses, whether or not an isolated agent works over the checkout.
    /// </summary>
    /// <param name="pinned">Whether one does.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALinkedWorktreeInsideTheTree_IsLeftBehind_AndNamed(bool pinned)
    {
        using var scene = await SceneAsync();
        await scene.Harness.RunGitAsync(scene.Main, ["worktree", "add", "--quiet", "--detach", Path.Combine(scene.Main, "seen", "inside")], Token);

        if (pinned)
        {
            await scene.TreeAsync("main");
        }

        for (var time = 0; time < 2; time++)
        {
            await scene.SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy);

            Assert.Equal(await scene.HeadAsync(scene.Main), await scene.HeadAsync(scene.Copy));
            Assert.True(File.Exists(Path.Combine(scene.Copy, "src", "a.c")));
            Assert.False(Directory.Exists(Path.Combine(scene.Copy, "seen", "inside")));
        }

        Assert.Contains("'seen/inside' left behind", scene.Harness.StandardOutput + scene.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Files the tree tracks cross though a <c>.git</c> file that names a linked worktree's record stands over them, as any work
    /// that writes in the tree can leave one: where no such record stands, where it is another worktree's, and where it names
    /// that very place back. A copy of an earlier sync is given what they hold now.
    /// </summary>
    /// <param name="record">Which record the file names.</param>
    [Theory]
    [InlineData("none")]
    [InlineData("another's")]
    [InlineData("its own")]
    public async Task TrackedFilesUnderAGitFileNamingAWorktree_StillCross(string record)
    {
        using var scene = await SceneAsync();
        var git = Path.Combine(scene.Main, "src", ".git");
        var records = Path.Combine(scene.Main, ".git", "worktrees");
        await scene.Harness.RunGitAsync(scene.Main, ["worktree", "add", "--quiet", "--detach", Path.Combine(scene.Main, "trees", "x")], Token);
        await scene.SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy);

        await File.WriteAllTextAsync(git, $"gitdir: {Path.Combine(records, record == "none" ? "gone" : "x")}\n", Token);
        await File.WriteAllTextAsync(Path.Combine(scene.Main, "src", "a.c"), "new\n", Token);

        if (record == "its own")
        {
            await File.WriteAllTextAsync(Path.Combine(records, "x", "gitdir"), git + "\n", Token);
        }

        await scene.SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy);

        Assert.Equal("new\n", await File.ReadAllTextAsync(Path.Combine(scene.Copy, "src", "a.c"), Token));
    }

    private const string HarnessLayoutLegs = Core.Repository.HarnessLayout.LegsDirectoryName;

    private static async Task<Scene> SceneAsync(bool submodule = false, bool inner = false)
    {
        var (temp, library) = (new TempDirectory(), new TempDirectory());
        var harness = new HarnessFactory();

        temp.WriteFile(Path.Combine("src", "a.c"), "a\n");
        temp.WriteFile(".gitignore", $"/{HarnessLayoutLegs}/\n/trees/\n");
        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig());

        if (submodule)
        {
            var (tool, part) = (Directory.CreateDirectory(library.Combine("tool")).FullName, Directory.CreateDirectory(library.Combine("inner")).FullName);
            await harness.InitializeGitRepositoryAsync(tool, Token);

            if (inner)
            {
                await harness.InitializeGitRepositoryAsync(part, Token);
                await harness.RunGitAsync(tool, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", part, "inner"], Token);
                await harness.CommitAllAsync(tool, "inner", Token);
            }

            await harness.RunGitAsync(temp.Path, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", tool, "tool"], Token);
            await harness.RunGitAsync(temp.Path, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init", "--recursive"], Token);
        }

        await harness.CommitAllAsync(temp.Path, "the tree", Token);

        return new Scene(temp, library, harness, (await harness.GitClient.GetMainWorktreeAsync(temp.Path, Token))!.Path);
    }

    private sealed class Scene : IDisposable
    {
        private readonly TempDirectory _temp;
        private readonly TempDirectory _library;
        private readonly GitDirectoryPins _pins = new();

        public Scene(TempDirectory temp, TempDirectory library, HarnessFactory harness, string main)
        {
            (_temp, _library, Harness, Main) = (temp, library, harness, main);
            Copy = SyncKit.CopyPath(temp);
            Pinned = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: _pins);
        }

        public HarnessFactory Harness { get; }

        public string Main { get; }

        public string Copy { get; }

        /// <summary>The git of a process whose isolated work writes the trees pinned.</summary>
        public GitClient Pinned { get; }

        /// <summary>Finds a repository as a command of that process does.</summary>
        public Core.Repository.RepositoryLocator Locator => new(Pinned, Harness.FileSystem, _pins);

        /// <summary>Makes the tree of <paramref name="kind"/> and pins it as an isolated launch over it does; and its own git directory.</summary>
        public async Task<(string Tree, string GitDirectory)> TreeAsync(string kind)
        {
            var git = Path.Combine(Main, ".git");
            var tree = Path.Combine(Main, "trees", "o1", "a");

            switch (kind)
            {
                case "main":
                    _pins.Pin(Main, git, git, written: [Main], writesGitDirectory: true);
                    return (Main, git);

                case "linked":
                    await Harness.RunGitAsync(Main, ["worktree", "add", "--quiet", "--detach", tree], Token);
                    var own = Path.Combine(git, "worktrees", "a");
                    _pins.Pin(Main, git, git, written: [tree]);
                    _pins.Pin(tree, own, git, written: [tree]);
                    return (tree, own);

                default:
                    Directory.CreateDirectory(Path.GetDirectoryName(tree)!);
                    Assert.Null((await new AgentRepositories(Harness.GitClient, Harness.FileSystem).MakeAsync(Main, WorktreeAddress.Nested("o1", "a"), tree, Token)).Failure);
                    var its = Path.Combine(tree, ".git");
                    _pins.Pin(Main, git, git, written: [tree]);

                    if (kind == "agent")
                    {
                        _pins.Pin(tree, its, its, written: [tree], writesGitDirectory: true);
                    }

                    return (tree, its);
            }
        }

        /// <summary>
        /// A checkout with its git directory apart and a linked worktree of it, both as git spells them, pinned as an isolated
        /// launch over them pins them - or the worktree alone.
        /// </summary>
        public async Task<(string Checkout, string Linked)> ApartAsync(bool pinsCheckout = true)
        {
            var (store, at, beside) = (Path.Combine(Main, "trees", "store.git"), Path.Combine(Main, "trees", "apart"), Path.Combine(Main, "trees", "beside"));

            await Harness.RunGitAsync(Main, ["clone", "--quiet", "--separate-git-dir", store, Main, at], Token);
            await Harness.RunGitAsync(at, ["worktree", "add", "--quiet", "--detach", beside], Token);

            if (pinsCheckout)
            {
                _pins.Pin(at, store, store, written: [at], writesGitDirectory: true);
            }

            _pins.Pin(beside, Path.Combine(store, "worktrees", "beside"), store, written: [beside]);

            return ((await Harness.GitClient.GetRepositoryRootAsync(at, Token))!, (await Harness.GitClient.GetRepositoryRootAsync(beside, Token))!);
        }

        public Task<SyncResult> SyncAsync(string tree, ISyncTransport transport, string copy)
            => SyncKit.Service(Harness, git: Pinned).SyncAsync(tree, transport, copy, new SyncOptions(), Token);

        public async Task<string?> HeadAsync(string directory) => await Harness.GitClient.ResolveCommitAsync(directory, "HEAD", Token);

        public void Dispose()
        {
            SyncKit.DeleteIfPresent(Copy);
            _temp.Dispose();
            _library.Dispose();
        }
    }
}
