using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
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
    /// The checkout of a repository that stands elsewhere, at a place git does not ignore - a linked worktree of another one, or a
    /// clone whose git directory is kept apart - is no part of the tree: a copy is made without it, a line names it, and the rest
    /// crosses, before and after isolated work began. What a <c>.git</c> file made since names without a word back is believed of
    /// nobody: its files cross as the tree's, and the copy is made all the same.
    /// </summary>
    /// <param name="kind">What stands there.</param>
    /// <param name="when">Whether isolated work writes the tree: not at all, since it was put there, or before.</param>
    [Theory]
    [InlineData("worktree", "never")]
    [InlineData("worktree", "since")]
    [InlineData("worktree", "before")]
    [InlineData("apart", "never")]
    [InlineData("apart", "since")]
    [InlineData("apart", "before")]
    public async Task TheCheckoutOfAnotherRepository_IsLeftBehind_AndNamed(string kind, string when)
    {
        using var scene = await SceneAsync();
        using var elsewhere = new TempDirectory();
        var inside = Path.Combine(scene.Main, "seen", "inside");

        if (when == "before")
        {
            await scene.LaunchedAsync();
        }

        await scene.OtherAsync(kind, elsewhere, inside);

        if (when == "since")
        {
            await scene.LaunchedAsync();
        }

        for (var time = 0; time < 2; time++)
        {
            await scene.SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy);

            Assert.Equal(await scene.HeadAsync(scene.Main), await scene.HeadAsync(scene.Copy));
            Assert.True(File.Exists(Path.Combine(scene.Copy, "src", "a.c")));
            Assert.Equal((kind, when) == ("apart", "before"), File.Exists(Path.Combine(scene.Copy, "seen", "inside", "b.c")));
            Assert.False(Path.Exists(Path.Combine(scene.Copy, "seen", "inside", ".git")));
        }

        Assert.Contains(
            (kind, when) == ("apart", "before") ? "'seen/inside' crosses as plain files" : "'seen/inside' left behind: the checkout of a repository that stands elsewhere",
            scene.Harness.StandardOutput + scene.Harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A <c>.git</c> file isolated work put over its own files, to have them taken for another repository's, hides none of them:
    /// neither one that names a repository elsewhere, nor one that names a worktree's record of it, nor one that names a record the
    /// work made in the tree. They cross as files, and the copy is made.
    /// </summary>
    /// <param name="names">What it names.</param>
    [Theory]
    [InlineData("a repository")]
    [InlineData("a worktree's record")]
    [InlineData("its own making")]
    public async Task AGitFileTheWorkMade_HidesNothingOfIt(string names)
    {
        using var scene = await SceneAsync();
        using var elsewhere = new TempDirectory();
        await scene.OtherAsync("worktree", elsewhere, elsewhere.Combine("beside"));
        await scene.LaunchedAsync();
        var hidden = Path.Combine(scene.Main, "made");
        var git = Path.Combine(hidden, ".git");
        var other = Path.Combine(elsewhere.Path, "other", ".git");
        var made = Path.Combine(scene.Main, "store", "worktrees", "x");

        Directory.CreateDirectory(hidden);
        Directory.CreateDirectory(made);
        await File.WriteAllTextAsync(Path.Combine(hidden, "new.c"), "new\n", Token);
        await File.WriteAllTextAsync(Path.Combine(made, "HEAD"), "ref: refs/heads/x\n", Token);
        await File.WriteAllTextAsync(Path.Combine(made, "commondir"), "../..\n", Token);
        await File.WriteAllTextAsync(Path.Combine(made, "gitdir"), git + "\n", Token);
        await File.WriteAllTextAsync(git, $"gitdir: {names switch { "a repository" => other, "its own making" => made, _ => Path.Combine(other, "worktrees", "beside") }}\n", Token);

        await scene.SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy);

        Assert.Equal("new\n", await File.ReadAllTextAsync(Path.Combine(scene.Copy, "made", "new.c"), Token));
    }

    /// <summary>
    /// A clone inside the tree, its git directory its own, is carried as a repository of its own while isolated work writes the tree,
    /// as it is without.
    /// </summary>
    /// <param name="launched">Whether it does.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACloneInsideTheTree_IsCarriedWithItsHistory(bool launched)
    {
        using var scene = await SceneAsync();
        using var elsewhere = new TempDirectory();
        var inside = Path.Combine(scene.Main, "seen", "inside");
        await scene.OtherAsync("clone", elsewhere, inside);

        if (launched)
        {
            await scene.LaunchedAsync();
        }

        await scene.SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy);

        Assert.Equal(await scene.HeadAsync(inside), await scene.HeadAsync(Path.Combine(scene.Copy, "seen", "inside")));
        Assert.True(File.Exists(Path.Combine(scene.Copy, "seen", "inside", "b.c")));
    }

    /// <summary>
    /// What the tree's index holds is the tree's, though the checkout of another repository stands over it: a file below it crosses,
    /// and a submodule whose git directory is kept elsewhere is given to the copy as one.
    /// </summary>
    /// <param name="held">What the index holds.</param>
    /// <param name="launched">Whether isolated work writes the tree.</param>
    [Theory]
    [InlineData("a file", false)]
    [InlineData("a file", true)]
    [InlineData("a submodule", false)]
    [InlineData("a submodule", true)]
    public async Task WhatTheIndexHoldsAtACheckoutOfAnother_StillCrosses(string held, bool launched)
    {
        using var scene = await SceneAsync();
        using var elsewhere = new TempDirectory();
        var inside = Path.Combine(scene.Main, "seen", "inside");
        await scene.OtherAsync("apart", elsewhere, inside);

        if (held == "a submodule")
        {
            await scene.Harness.RunGitAsync(scene.Main, ["-c", "advice.addEmbeddedRepo=false", "add", "seen/inside"], Token);
        }
        else
        {
            var id = (await scene.Harness.RunGitAsync(scene.Main, ["hash-object", "-w", "--", "seen/inside/b.c"], Token)).StandardOutput.Trim();
            await scene.Harness.RunGitAsync(scene.Main, ["update-index", "--add", "--cacheinfo", $"100644,{id},seen/inside/b.c"], Token);
        }

        await scene.Harness.RunGitAsync(scene.Main, ["commit", "--quiet", "-m", "held"], Token);

        if (launched)
        {
            await scene.LaunchedAsync();
        }

        await File.WriteAllTextAsync(Path.Combine(inside, "b.c"), "newer\n", Token);
        await scene.SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy);

        Assert.Equal("newer\n", await File.ReadAllTextAsync(Path.Combine(scene.Copy, "seen", "inside", "b.c"), Token));
    }

    /// <summary>
    /// A <c>.git</c> file that names a git directory on another machine's share, which work may have written, has nobody look there,
    /// for Windows would sign the user in at a machine the work chose: neither a sync of the tree, nor any question of what stands
    /// in it that a build's inputs or a sync ask. Its files cross.
    /// </summary>
    /// <param name="named">What it names: a repository, or a worktree's record in one, there or by way of a link in the tree that leads there.</param>
    /// <param name="recorded">Whether the index records a submodule there.</param>
    [Theory]
    [InlineData("//localhost/pipe", false)]
    [InlineData("//localhost/pipe/worktrees/a", false)]
    [InlineData("//localhost/pipe", true)]
    [InlineData("../led", false)]
    [InlineData("../led/worktrees/a", false)]
    [InlineData("../led", true)]
    public async Task AGitFileNamingAShare_HasNobodyLookThere(string named, bool recorded)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes such a name for a share.");

        using var scene = await SceneAsync();
        var made = Path.Combine(scene.Main, "made");
        Directory.CreateDirectory(made);
        await File.WriteAllTextAsync(Path.Combine(made, "new.c"), "new\n", Token);

        if (recorded)
        {
            await scene.Harness.RunGitAsync(scene.Main, ["update-index", "--add", "--cacheinfo", $"160000,{await scene.HeadAsync(scene.Main)},made"], Token);
            await scene.Harness.RunGitAsync(scene.Main, ["commit", "--quiet", "-m", "recorded"], Token);
        }

        await scene.TreeAsync("main");
        await File.WriteAllTextAsync(Path.Combine(made, ".git"), $"gitdir: {named}\n", Token);

        if (named.StartsWith("..", StringComparison.Ordinal))
        {
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(Path.Combine(scene.Main, "led"), @"\\localhost\pipe"));
        }

        using var share = await ShareListener.StartAsync(Token);
        var looks = new Looks(scene.Harness.FileSystem, "localhost");
        var git = scene.PinnedOver(looks);
        var nested = await NestedRepository.AtAsync(looks, made, Token);

        Assert.False(nested.IsLinkedWorktreeOf(looks, git.Pins, Path.Combine(scene.Main, ".git")));
        Assert.False(await NestedRepository.IsAtAsync(git, looks, made, Token));
        Assert.Contains("new.c", (await new NestedRepositoryFiles(git, looks, scene.Main, _ => { }).ListAsync(nested, Token)).Listed.Select(name => name.Text));

        await SyncKit.Service(scene.Harness, fileSystem: looks, git: git).SyncAsync(scene.Main, SyncKit.Transport(scene.Harness), scene.Copy, new SyncOptions(), Token);

        Assert.Equal("new\n", await File.ReadAllTextAsync(Path.Combine(scene.Copy, "made", "new.c"), Token));
        Assert.Empty(looks.Seen);
        Assert.Empty(await share.HeardAsync(Token));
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

        /// <summary>That git, which looks at the disk by <paramref name="files"/>.</summary>
        public IGitClient PinnedOver(IFileSystem files) => new GitClient(Harness.ProcessRunner, Harness.Output, WindowsDouble.Disks(), localVariables: Harness.LocalVariables, pins: _pins, fileSystem: files);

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

        /// <summary>Puts at <paramref name="inside"/> a checkout of the repository made as <c>other</c> in <paramref name="elsewhere"/>, which holds <c>b.c</c>.</summary>
        public async Task OtherAsync(string kind, TempDirectory elsewhere, string inside)
        {
            var other = elsewhere.Combine("other");

            Directory.CreateDirectory(other);
            await Harness.InitializeGitRepositoryAsync(other, Token);
            await File.WriteAllTextAsync(Path.Combine(other, "b.c"), "b\n", Token);
            await Harness.CommitAllAsync(other, "b", Token);

            await Harness.RunGitAsync(
                other,
                kind switch
                {
                    "worktree" => ["worktree", "add", "--quiet", "--detach", inside],
                    "apart" => ["clone", "--quiet", "--separate-git-dir", elsewhere.Combine("store.git"), other, inside],
                    _ => ["clone", "--quiet", other, inside],
                },
                Token);
        }

        /// <summary>
        /// Decides an isolated execution over the main checkout as a process's first launch does - what it keeps of the tree is kept
        /// by its own look - and pins the tree as one whose git directory its work writes.
        /// </summary>
        public async Task LaunchedAsync()
        {
            using var home = new TempDirectory();
            var config = new HarnessConfig();
            var isolation = IsolationOver.Environment(
                new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), Pinned, Harness.FileSystem, new HomedPlatform(home.Path), _ => null, _pins);

            using (var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, Main, Main), Main, Token))
            {
                Assert.Null(held.Without);
            }

            await TreeAsync("main");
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
