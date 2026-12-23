using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// What an engine's session holds of where its trees are (<see cref="DssHarness.Core.Repository.SessionTrees"/>): each tree
/// located from its root once in the session and at every load outside one, a directory inside a tree never kept, a
/// tree made again found anew, a tree whose .git is taken away asked anew, and an agent's tree made, told and deleted
/// starting only the git its work needs - each git untranslated.
/// </summary>
public sealed class SessionTreesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A repository with one orchestrator, every program its services start counted.</summary>
    private static async Task<(OrchestrationKit Kit, CountingProcesses Counted)> PrepareAsync(TempDirectory temp)
    {
        CountingProcesses? counted = null;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => counted = new CountingProcesses(inner));

        return (kit, counted!);
    }

    /// <summary>The subcommand of each git <paramref name="work"/> starts, in order.</summary>
    private static async Task<IReadOnlyList<string>> GitsOfAsync(CountingProcesses counted, Func<Task> work)
    {
        var from = counted.Started.Count;
        await work();

        return [.. counted.Started.Skip(from).Select(CountingProcesses.Named)];
    }

    /// <summary>What locating a main checkout from its root asks of git.</summary>
    private static readonly string[] Located = ["git rev-parse", "git worktree"];

    /// <summary>What locating a linked worktree from its root asks of git: whether the first of its repository's worktrees is a git directory is asked only of one that is not the tree itself.</summary>
    private static readonly string[] LocatedLinked = [.. Located, "git rev-parse"];

    /// <summary>What locating an agent's tree from its root asks of git, with its main checkout located and its objects known.</summary>
    private static readonly string[] LocatedAgent = ["git rev-parse", "git worktree", "git count-objects"];

    /// <summary>
    /// What the making of an agent's tree asks of git: the main checkout's HEAD; the files of its commit - where
    /// <paramref name="listed"/>, for the room they take is measured where this machine holds a path to a limit, once for
    /// each commit; where the main checkout keeps its objects, with their format; the settings it would carry wrong; the
    /// keepalive; the repository made and checked out; and its HEAD and its borrowing checked.
    /// </summary>
    internal static IReadOnlyList<string> Made(bool listed)
        => ["git rev-parse", .. listed ? ["git ls-tree"] : Array.Empty<string>(), "git rev-parse", "git config", "git update-ref", "git init", "git checkout", "git rev-parse", "git count-objects"];

    /// <summary>
    /// Inside an engine's session, a tree loaded from its root is located once - every later load of it answered from the
    /// session, starting no git - and outside one at every load; a directory inside a tree is located at every load in a
    /// session too, for it may become a tree of its own.
    /// </summary>
    [Fact]
    public async Task ATreeIsLocatedOnceInASessionFromItsRoot_AndAtEveryLoadOutsideOne_OrFromADirectoryInsideIt()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var docs = Path.Combine(kit.Main, "docs");

        Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));
        Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));

        using (EngineSession.Begin())
        {
            Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));
            Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));
            Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(docs, Token)));
            Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(docs, Token)));
            Assert.Equal(kit.Main, (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot, StringComparer.OrdinalIgnoreCase);
        }

        // The session's end takes what it held with it.
        Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));
    }

    /// <summary>
    /// Outside an engine's session a command locates a tree once for as long as it runs, and another command anew; one that
    /// runs within it holds its own. A tree a session within the command makes again is found anew by the command too, and
    /// nothing is held once the command has ended.
    /// </summary>
    [Fact]
    public async Task ATreeIsLocatedOnceInACommand_AndAnewByTheNext_AndOnceASessionWithinItForgotIt()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        Task<IReadOnlyList<string>> LoadedAsync() => GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token));
        var command = SessionTrees.BeginCommand();

        Assert.Equal(Located, await LoadedAsync());
        Assert.Empty(await LoadedAsync());

        await WithinAsync();

        async Task WithinAsync()
        {
            using var within = SessionTrees.BeginCommand();
            Assert.Equal(Located, await LoadedAsync());
        }

        Assert.Empty(await LoadedAsync());

        using (EngineSession.Begin())
        {
            SessionTrees.Forget(kit.Main);
        }

        Assert.Equal(Located, await LoadedAsync());
        Assert.Empty(await LoadedAsync());

        command.Dispose();

        Assert.Equal(Located, await LoadedAsync());
    }

    /// <summary>
    /// Where the system takes one letter case for another, a tree's root spelt in another case is the root the session
    /// located, by the one rule of whether two paths are one place (<see cref="Core.FileSystem.PathCase.Compared"/>):
    /// a load of it is answered from the session, starting no git, and a forgetting of it forgets the tree.
    /// </summary>
    [Fact]
    public async Task ATreesRootSpeltInAnotherCase_IsTheRootTheSessionLocated_WhereTheSystemTakesOneCaseForAnother()
    {
        Assert.SkipUnless(Core.FileSystem.PathCase.Compared == StringComparison.OrdinalIgnoreCase, "Only a system that takes one letter case for another holds one place spelt in two cases.");

        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var respelt = kit.Main.ToUpperInvariant();

        using (EngineSession.Begin())
        {
            Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));
            Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(respelt, Token)));

            Core.Repository.SessionTrees.Forget(respelt);

            Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));
        }
    }

    /// <summary>
    /// A worktree the session located is answered from the session until it is deleted: made again under the same name, at
    /// the same path, it is located anew, as the tree it now is.
    /// </summary>
    [Fact]
    public async Task ATreeDeletedAndMadeAgainInASession_IsLocatedAnew()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);

        using var session = EngineSession.Begin();
        _ = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var made = await kit.Harness.WorktreeService.CreateAsync(kit.Main, "wt", useRandomName: false, Token);
        Assert.True(made.Succeeded, made.Outcome.Message);
        var tree = made.Path;

        Assert.Equal(LocatedLinked, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));
        Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));

        var deleted = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "wt", force: false, deleteEvidence: false, cancellationToken: Token);
        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        var again = await kit.Harness.WorktreeService.CreateAsync(kit.Main, "wt", useRandomName: false, Token);
        Assert.True(again.Succeeded, again.Outcome.Message);
        PathAssert.Same(tree, again.Path);

        Assert.Equal(LocatedLinked, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));

        var layout = (await kit.Harness.ContextLoader.LoadAsync(tree, Token)).Layout;

        PathAssert.Same(tree, layout.RepositoryRoot);
        PathAssert.Same(kit.Main, layout.MainCheckoutRoot);
    }

    /// <summary>
    /// What a session kept of a worktree is served only while the tree still holds its own .git: one whose .git file a
    /// person took away is no worktree - and git, told to look no further than the worktrees root, finds none there - and is asked of
    /// anew at every load, each refused, never answered with the main checkout around it; with the file put back it is located anew once
    /// more, what was kept before dropped, and kept again.
    /// </summary>
    [Fact]
    public async Task AWorktreeWhoseGitIsTakenAwayInASession_IsNoWorktree_AndIsLocatedAnew()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var inspector = new WorktreeInspector(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output);

        using var session = EngineSession.Begin();
        _ = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var made = await kit.Harness.WorktreeService.CreateAsync(kit.Main, "wt", useRandomName: false, Token);
        Assert.True(made.Succeeded, made.Outcome.Message);
        var tree = made.Path;
        var main = (await kit.Harness.GitClient.GetMainWorktreeAsync(kit.Main, Token))!.Path;

        Assert.Equal(WorktreeMembership.OfThisRepository, (await inspector.IdentifyAsync(main, WorktreeAddress.Plain("wt"), tree, Token)).Membership);
        Assert.Equal(LocatedLinked, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));
        Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));

        var dotGit = Path.Combine(tree, ".git");
        var held = File.ReadAllBytes(dotGit);
        File.Delete(dotGit);

        Assert.Equal(WorktreeMembership.NotAWorktree, (await inspector.IdentifyAsync(main, WorktreeAddress.Plain("wt"), tree, Token)).Membership);
        Assert.Equal(["git rev-parse"], await GitsOfAsync(counted, RefusedAsync));
        Assert.Equal(["git rev-parse"], await GitsOfAsync(counted, RefusedAsync));

        async Task RefusedAsync()
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.Harness.ContextLoader.LoadAsync(tree, Token));
            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Contains($"'{tree}' is where a worktree should be", refused.Message, StringComparison.Ordinal);
        }

        File.WriteAllBytes(dotGit, held);

        Assert.Equal(LocatedLinked, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));
        Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));
        PathAssert.Same(tree, (await kit.Harness.ContextLoader.LoadAsync(tree, Token)).Layout.RepositoryRoot);
        Assert.Equal(WorktreeMembership.OfThisRepository, (await inspector.IdentifyAsync(main, WorktreeAddress.Plain("wt"), tree, Token)).Membership);
    }

    /// <summary>
    /// An agent's tree the session found marked and lent its objects is told as the agent's from the session, starting no
    /// git, only while it holds its .git: with its .git taken away it is none, and with it put back it is asked of anew.
    /// </summary>
    [Fact]
    public async Task AnAgentsTreeWhoseGitIsTakenAwayInASession_IsNoAgentsRepository_AndIsAskedOfAnew()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var repositories = new AgentRepositories(kit.Harness.GitClient, kit.Harness.FileSystem);
        var address = WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag");

        using var session = EngineSession.Begin();
        _ = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        await kit.CreateReadingAgentAsync("ag");
        var tree = kit.Worktree("ag");
        var main = (await kit.Harness.GitClient.GetMainWorktreeAsync(kit.Main, Token))!.Path;
        var told = false;

        Assert.Equal(LocatedAgent, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));
        Assert.Empty(await GitsOfAsync(counted, async () => told = await repositories.IsAtAsync(main, address, tree, Token)));
        Assert.True(told);

        var dotGit = Path.Combine(tree, ".git");
        var away = Path.Combine(tree, "git-away");
        Directory.Move(dotGit, away);

        Assert.False(await repositories.IsAtAsync(main, address, tree, Token));

        Directory.Move(away, dotGit);

        Assert.Equal(["git count-objects"], await GitsOfAsync(counted, async () => told = await repositories.IsAtAsync(main, address, tree, Token)));
        Assert.True(told);
        Assert.Empty(await GitsOfAsync(counted, async () => told = await repositories.IsAtAsync(main, address, tree, Token)));
        Assert.True(told);
    }

    /// <summary>
    /// In an engine's session that located its main checkout, an agent's tree made, deleted, made and told, and deleted
    /// again starts only the git its work needs: the main checkout's HEAD read once for the making and the room its files
    /// take, those files listed once for every tree made at the commit, where the main checkout keeps its objects kept
    /// from the making's own asking, the main checkout's git directory asked once, and an agent's repository's mark and
    /// borrowing asked once of each tree, whichever of its telling and its locating asks first. Every git runs untranslated.
    /// </summary>
    [Fact]
    public async Task InASession_AnAgentsTreeMadeToldAndDeleted_StartsOnlyTheGitItsWorkNeeds_EachUntranslated()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var bounded = kit.Harness.PathBudget.Bounds();
        var from = counted.Started.Count;

        using (EngineSession.Begin())
        {
            Assert.Equal(Located, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)));
            Assert.Equal(Made(listed: bounded), await GitsOfAsync(counted, () => kit.CreateReadingAgentAsync("ag")));

            // Deleted unlocated: the main checkout's git directory and the tree's, the tree told as the agent's by its mark
            // and its borrowing, its findings, the look again before its files go, and its keepalives - its own configuration's
            // tree located by what the telling asked of it, git asked nothing more.
            Assert.Equal(
                [
                    "git rev-parse", "git rev-parse", "git count-objects",
                    "git status", "git ls-files", "git rev-parse", "git rev-list",
                    "git status", "git rev-parse", "git rev-list",
                    "git update-ref", "git update-ref",
                ],
                await GitsOfAsync(counted, () => DeletedAsync(kit, "ag")));

            // Made again at the same commit: its files are not listed again.
            Assert.Equal(Made(listed: false), await GitsOfAsync(counted, () => kit.CreateReadingAgentAsync("ag2")));

            // Located, its main checkout's objects known from the making.
            Assert.Equal(LocatedAgent, await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Worktree("ag2"), Token)));

            // Deleted once located: neither its mark nor its borrowing is asked again, nor the main checkout's git directory.
            Assert.Equal(
                [
                    "git rev-parse",
                    "git status", "git ls-files", "git rev-parse", "git rev-list",
                    "git status", "git rev-parse", "git rev-list",
                    "git update-ref", "git update-ref",
                ],
                await GitsOfAsync(counted, () => DeletedAsync(kit, "ag2")));
        }

        var gits = counted.Started.Skip(from).Where(started => started.FileName == "git").ToList();

        // Untranslated, but the checkout an agent's tree is made with, which git runs hooks for: it keeps the person's locale.
        Assert.Contains(gits, git => CountingProcesses.Named(git) == "git checkout");
        Assert.All(gits, git => Assert.Equal(CountingProcesses.Named(git) == "git checkout" ? null : GitOwnSettings.Locale, git.Environment.GetValueOrDefault(GitOwnSettings.LocaleVariable)));
    }

    private static async Task DeletedAsync(OrchestrationKit kit, string agent)
        => Assert.True((await kit.DeleteAsync(agent, apply: true, discard: true)).Succeeded);
}
