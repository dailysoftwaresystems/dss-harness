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

    /// <summary>
    /// What the making of an agent's tree asks of git: the main checkout's HEAD, with where it keeps its objects and in what
    /// format; the files of its commit - where <paramref name="listed"/>, for the room they take is measured where this
    /// machine holds a path to a limit, once for each commit; the settings it would carry wrong; the keepalive; the
    /// repository made and checked out; and its HEAD, with where it is, and its borrowing checked.
    /// </summary>
    internal static IReadOnlyList<string> Made(bool listed)
        => ["git rev-parse", .. listed ? ["git ls-tree"] : Array.Empty<string>(), "git config", "git update-ref", "git init", "git checkout", "git rev-parse", "git count-objects"];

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

        // What its making proved of it is not asked again.
        Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));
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
    /// from the making's own asking, the main checkout's git directory asked once, and an agent's repository's mark, its
    /// borrowing and where it is never asked again of a tree whose making proved them. Every git runs untranslated.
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

            // Deleted: the main checkout's git directory; its findings, its HEAD told with its status, no commit counted in one that
            // stands as it was made; the look again before its files go, told so too; and its keepalives, both at once - the tree told as the agent's, and located, by what
            // its making proved of it, git asked nothing more.
            Assert.Equal(
                [
                    "git rev-parse",
                    "git status", "git ls-files",
                    "git status",
                    "git update-ref",
                ],
                await GitsOfAsync(counted, () => DeletedAsync(kit, "ag")));

            // Made again at the same commit: its files are not listed again.
            Assert.Equal(Made(listed: false), await GitsOfAsync(counted, () => kit.CreateReadingAgentAsync("ag2")));

            // Located by what its making proved of it.
            Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(kit.Worktree("ag2"), Token)));

            // Deleted: the main checkout's git directory is not asked again.
            Assert.Equal(
                [
                    "git status", "git ls-files",
                    "git status",
                    "git update-ref",
                ],
                await GitsOfAsync(counted, () => DeletedAsync(kit, "ag2")));
        }

        var gits = counted.Started.Skip(from).Where(started => started.FileName == "git").ToList();

        // Untranslated, but the checkout an agent's tree is made with, which git runs hooks for: it keeps the person's locale.
        Assert.Contains(gits, git => CountingProcesses.Named(git) == "git checkout");
        Assert.All(gits, git => Assert.Equal(CountingProcesses.Named(git) == "git checkout" ? null : GitOwnSettings.Locale, git.Environment.GetValueOrDefault(GitOwnSettings.LocaleVariable)));
    }

    /// <summary>
    /// git counts the commits of an agent's repository wherever its files do not say that it stands as it was made: once it has a
    /// commit, a branch, packed refs or a worktree of its own, and once the main checkout's record of its base is gone or names
    /// another commit. The commits counted are what git says either way: none where only a ref was made. Red where one of
    /// those is passed over, for a commit deleted with its store would be told as none.
    /// </summary>
    [Theory]
    [InlineData("as made", false, 0)]
    [InlineData("a commit", true, 1)]
    [InlineData("a commit on a branch, HEAD back on its base", true, 1)]
    [InlineData("a branch", true, 0)]
    [InlineData("a branch below another name", true, 0)]
    [InlineData("packed refs", true, 0)]
    [InlineData("a worktree", true, 0)]
    [InlineData("no record of its base", true, 0)]
    [InlineData("another record of its base", true, 0)]
    public async Task TheCommitsOfAnAgentsRepository_AreCountedByGit_UnlessItStandsAsItWasMade(string stands, bool counts, int commits)
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var git = kit.Harness.GitClient;
        var inspector = new WorktreeInspector(git, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output);
        var address = WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag");

        using var session = EngineSession.Begin();
        _ = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        await kit.CreateReadingAgentAsync("ag");
        var tree = kit.Worktree("ag");
        var main = (await git.GetMainWorktreeAsync(kit.Main, Token))!.Path;
        var record = WorktreeKeepalive.BaseRef(address.Name);

        async Task GitAsync(string directory, params string[] arguments) => Assert.True((await git.RunAsync(directory, ["-c", "user.name=a", "-c", "user.email=a@b.c", .. arguments], cancellationToken: Token)).Succeeded, string.Join(' ', arguments));

        switch (stands)
        {
            case "a commit":
                await GitAsync(tree, "commit", "--allow-empty", "-m", "work");
                break;
            case "a commit on a branch, HEAD back on its base":
                await GitAsync(tree, "checkout", "-b", "aside");
                await GitAsync(tree, "commit", "--allow-empty", "-m", "work");
                await GitAsync(tree, "checkout", "--detach", "HEAD~1");
                break;
            case "a branch":
                await GitAsync(tree, "branch", "aside");
                break;
            case "a branch below another name":
                await GitAsync(tree, "branch", "aside/of/it");
                break;
            case "packed refs":
                await GitAsync(tree, "branch", "aside");
                await GitAsync(tree, "pack-refs", "--all");
                await GitAsync(tree, "branch", "-D", "aside");
                break;
            case "a worktree":
                await GitAsync(tree, "worktree", "add", "--detach", Path.Combine(temp.Path, "beside"));
                break;
            case "no record of its base":
                await GitAsync(kit.Main, "update-ref", "-d", record);
                break;
            case "another record of its base":
                await kit.Harness.CommitAllAsync(kit.Main, "more", Token);
                await GitAsync(kit.Main, "commit", "--allow-empty", "-m", "more");
                await GitAsync(kit.Main, "update-ref", record, "HEAD");
                break;
        }

        var identity = await inspector.IdentifyAsync(main, address, tree, Token);
        WorktreeFindings? found = null;
        var asked = await GitsOfAsync(counted, async () => found = await inspector.LookAgainAsync(main, tree, identity, [], Token));

        Assert.Equal(counts, asked.Contains("git rev-list"));
        Assert.Equal(commits, found!.Commits);
    }

    /// <summary>
    /// Whether git ignores case is asked once of a tree in a session while its own configuration says it: a change of that file, or of one
    /// it includes by its whole path, has it asked anew and answered as they say now; and where the file includes one by a relative
    /// path or on a condition, or leaves it to the person's own, it is asked each time. An agent's repository, which includes the main checkout's, is asked once
    /// too. Asked each time outside a session.
    /// </summary>
    [Fact]
    public async Task WhetherATreeIgnoresCase_IsAskedOnceInASession_WhileItsOwnConfigurationSaysIt()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var configuration = Path.Combine(kit.Main, ".git", "config");
        var ignores = false;
        Task<IReadOnlyList<string>> AskedAsync() => GitsOfAsync(counted, async () => ignores = await kit.Harness.GitClient.IgnoresCaseAsync(kit.Main, Token));
        var held = string.Join('\n', File.ReadAllLines(configuration).Where(line => !line.Contains("ignorecase", StringComparison.OrdinalIgnoreCase))) + "\n";

        File.WriteAllText(configuration, held + "[core]\n\tignoreCase = true\n");
        Assert.Equal(["git config"], await AskedAsync());
        Assert.Equal(["git config"], await AskedAsync());

        using var session = EngineSession.Begin();
        Assert.Equal(["git config"], await AskedAsync());
        Assert.Empty(await AskedAsync());
        Assert.True(ignores);

        File.WriteAllText(configuration, held + "[core]\n\tignorecase = false\n");
        Assert.Equal(["git config"], await AskedAsync());
        Assert.False(ignores);
        Assert.Empty(await AskedAsync());

        var other = Path.Combine(kit.Main, ".git", "other");
        File.WriteAllText(other, "[core]\n\tignorecase = true\n");
        File.WriteAllText(configuration, held + $"[core]\n\tignorecase = false\n[include]\n\tpath = {other.Replace('\\', '/')}\n");
        Assert.Equal(["git config"], await AskedAsync());
        Assert.Empty(await AskedAsync());
        Assert.True(ignores);

        File.WriteAllText(other, "[core]\n\tignorecase = false\n");
        Assert.Equal(["git config"], await AskedAsync());
        Assert.False(ignores);

        foreach (var include in new[] { "[include]\n\tpath = other\n", "[includeIf \"gitdir:/\"]\n\tpath = other\n" })
        {
            File.WriteAllText(configuration, held + "[core]\n\tignorecase = false\n" + include);
            Assert.Equal(["git config"], await AskedAsync());
            Assert.Equal(["git config"], await AskedAsync());
        }

        File.WriteAllText(configuration, held);
        Assert.Equal(["git config"], await AskedAsync());
        Assert.Equal(["git config"], await AskedAsync());
        Assert.False(ignores);

        File.WriteAllText(configuration, held + "[core]\n\tignorecase = true\n");
        await kit.CreateReadingAgentAsync("ag");
        Task<IReadOnlyList<string>> OfTheAgentsAsync() => GitsOfAsync(counted, async () => ignores = await kit.Harness.GitClient.IgnoresCaseAsync(kit.Worktree("ag"), Token));
        Assert.Equal(["git config"], await OfTheAgentsAsync());
        Assert.Empty(await OfTheAgentsAsync());
    }

    /// <summary>
    /// A tree's index is listed once in a session for as long as its file is the same: an entry staged, an entry marked and an
    /// entry taken out each have it listed anew, as git lists it then, and the index put back as it was is listed anew too, once. A
    /// listing of some paths alone, and one outside a session, is git's each time.
    /// </summary>
    [Fact]
    public async Task ATreesIndex_IsListedOnceInASession_WhileItsFileIsTheSame()
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var git = kit.Harness.GitClient;
        IReadOnlyList<GitIndexEntry> listed = [];
        Task<IReadOnlyList<string>> ListedAsync() => GitsOfAsync(counted, async () => listed = await git.ListIndexAsync(kit.Main, Token));
        var name = $"n\u00e9w {'x'}.txt";
        File.WriteAllText(Path.Combine(kit.Main, name), "new\n");

        Assert.Equal(["git ls-files"], await ListedAsync());
        Assert.Equal(["git ls-files"], await ListedAsync());

        using var session = EngineSession.Begin();
        Assert.Equal(["git ls-files"], await ListedAsync());
        var first = listed;
        Assert.Empty(await ListedAsync());
        Assert.Equal(first, listed);

        Assert.True((await git.RunAsync(kit.Main, ["add", "--", name], cancellationToken: Token)).Succeeded);
        Assert.Equal(["git ls-files"], await ListedAsync());
        Assert.Equal(first.Count + 1, listed.Count);
        Assert.Contains(name, listed.Select(entry => entry.Path));
        Assert.Empty(await ListedAsync());
        Assert.Contains(name, listed.Select(entry => entry.Path));

        Assert.True((await git.RunAsync(kit.Main, ["update-index", "--assume-unchanged", "--", name], cancellationToken: Token)).Succeeded);
        var before = listed;
        Assert.Equal(["git ls-files"], await ListedAsync());
        Assert.NotEqual(before, listed);

        Assert.True((await git.RunAsync(kit.Main, ["rm", "--cached", "--", name], cancellationToken: Token)).Succeeded);
        Assert.Equal(["git ls-files"], await ListedAsync());
        Assert.Equal(first, listed);

        Assert.Equal(["git ls-files"], await GitsOfAsync(counted, () => git.ListIndexAsync(kit.Main, [name], Token)));
        Assert.Equal(["git ls-files"], await GitsOfAsync(counted, () => git.ListIndexAsync(kit.Main, [name], Token)));
    }

    /// <summary>
    /// The index of a sparse checkout is listed each time, split or whole: git lists the mark of a file left out only while none stands at its path, so
    /// the same index has another answer once one is written there. Red where the first listing is kept, for a file that
    /// stands there would go on being told as left out.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheIndexOfASparseCheckout_IsListedEachTime_AsItsFilesStand(bool split)
    {
        using var temp = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        var git = kit.Harness.GitClient;
        IReadOnlyList<GitIndexEntry> listed = [];
        Task<IReadOnlyList<string>> ListedAsync() => GitsOfAsync(counted, async () => listed = await git.ListIndexAsync(kit.Main, Token));
        async Task GitAsync(params string[] arguments) => Assert.True((await git.RunAsync(kit.Main, arguments, cancellationToken: Token)).Succeeded, string.Join(' ', arguments));
        var index = Path.Combine(kit.Main, ".git", "index");
        var aside = Path.Combine(kit.Main, "aside", "left.txt");

        _ = Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
        File.WriteAllText(aside, "left\n");
        await kit.Harness.CommitAllAsync(kit.Main, "aside", Token);
        await GitAsync("sparse-checkout", "set", "kept");
        Assert.False(File.Exists(aside));

        if (split)
        {
            await GitAsync("update-index", "--split-index");
        }

        using var session = EngineSession.Begin();
        Assert.Equal(["git ls-files"], await ListedAsync());
        var left = listed;
        var held = File.ReadAllBytes(index);

        _ = Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
        File.WriteAllText(aside, "left\n");
        Assert.Equal(["git ls-files"], await ListedAsync());
        Assert.Equal(held, File.ReadAllBytes(index));
        Assert.Equal(left.Select(entry => entry.Path), listed.Select(entry => entry.Path));
        Assert.NotEqual(left.Single(entry => entry.Path == "aside/left.txt"), listed.Single(entry => entry.Path == "aside/left.txt"));
    }

    /// <summary>
    /// What a session kept of an agent's repository is served only while the two files it was found in hold what they held:
    /// its configuration changed by its agent's work, a hook or another command - in a key that says nothing of it, in its
    /// mark - or the file naming the objects it borrows, git is asked anew, and what the files say now is answered; what is
    /// found then is kept as they stand then.
    /// </summary>
    [Fact]
    public async Task AnAgentsTreeWhoseOwnFilesChangeInASession_IsAskedOfAnew_AndToldAsTheySayNow()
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
        var configuration = Path.Combine(tree, ".git", "config");
        var alternates = Path.Combine(tree, ".git", "objects", "info", "alternates");
        var told = false;
        Task<IReadOnlyList<string>> AskedAsync() => GitsOfAsync(counted, async () => told = await repositories.IsAtAsync(main, address, tree, Token));

        Assert.Empty(await AskedAsync());
        Assert.True(told);

        // A key that says nothing of what is kept: asked anew, answered the same, and kept again.
        var held = File.ReadAllText(configuration);
        File.WriteAllText(configuration, held + "[user]\n\tname = another\n");
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.True(told);
        Assert.Empty(await AskedAsync());

        // Where it is was dropped with it: located anew, by the mark kept as the file stands now.
        Assert.Equal(["git rev-parse", "git worktree"], await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));
        Assert.Empty(await GitsOfAsync(counted, () => kit.Harness.ContextLoader.LoadAsync(tree, Token)));

        // Its mark another agent's: none of this one's.
        File.WriteAllText(configuration, held.Replace($"{OrchestrationKit.Orchestrator}/ag", $"{OrchestrationKit.Orchestrator}/other", StringComparison.Ordinal));
        Assert.Empty(await AskedAsync());
        Assert.False(told);

        File.WriteAllText(configuration, held);
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.True(told);

        // It borrows the main checkout's objects no more.
        var borrowed = File.ReadAllText(alternates);
        File.WriteAllText(alternates, string.Empty);
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.False(told);

        File.WriteAllText(alternates, borrowed);
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.True(told);
        Assert.Empty(await AskedAsync());
    }

    /// <summary>
    /// Every file git finds an agent's repository by is one of those a kept answer is held to: a <c>commondir</c>, read first,
    /// that leads to another repository, a <c>config.worktree</c>, a <c>HEAD</c> that makes it none - each asks git anew, and
    /// a commondir naming the directory itself, as an isolated launch leaves one, keeps what is found as none does.
    /// </summary>
    [Fact]
    public async Task EveryFileGitFindsAnAgentsRepositoryBy_ChangedInASession_HasItAskedOfAnew()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var (kit, counted) = await PrepareAsync(temp);
        await kit.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);
        var repositories = new AgentRepositories(kit.Harness.GitClient, kit.Harness.FileSystem);
        var address = WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag");

        using var session = EngineSession.Begin();
        _ = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        await kit.CreateReadingAgentAsync("ag");
        var tree = kit.Worktree("ag");
        var main = (await kit.Harness.GitClient.GetMainWorktreeAsync(kit.Main, Token))!.Path;
        var told = false;
        string Own(params string[] file) => Path.Combine([tree, ".git", .. file]);
        Task<IReadOnlyList<string>> AskedAsync() => GitsOfAsync(counted, async () => told = await repositories.IsAtAsync(main, address, tree, Token));

        // Another repository's refs and objects: it borrows nothing there, and nothing is kept of it while it leads there.
        File.WriteAllText(Own("commondir"), Path.Combine(elsewhere.Path, ".git") + "\n");
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.False(told);

        File.Delete(Own("commondir"));
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.True(told);

        // The directory itself: git reads the same files as with none.
        File.WriteAllText(Own("commondir"), ".\n");
        Assert.Empty(await AskedAsync());
        Assert.True(told);

        File.WriteAllText(Own("config.worktree"), "[core]\n\tbare = false\n");
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.True(told);
        Assert.Empty(await AskedAsync());

        // Its objects borrowed through another repository's file, which may change with nothing of the tree's: never kept.
        var alternates = Own("objects", "info", "alternates");
        var borrowed = File.ReadAllText(alternates);
        File.WriteAllText(Path.Combine(elsewhere.Path, ".git", "objects", "info", "alternates"), borrowed);
        File.WriteAllText(alternates, Path.Combine(elsewhere.Path, ".git", "objects") + "\n");
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.True(told);
        Assert.Equal(["git count-objects"], await AskedAsync());
        File.WriteAllText(alternates, borrowed);
        Assert.Equal(["git count-objects"], await AskedAsync());

        // A HEAD that names nothing: the directory is no repository, and what was kept of it answers for it no more.
        var head = File.ReadAllText(Own("HEAD"));
        File.WriteAllText(Own("HEAD"), "nothing\n");
        _ = await Assert.ThrowsAsync<HarnessException>(AskedAsync);
        File.WriteAllText(Own("HEAD"), head);
        Assert.Equal(["git count-objects"], await AskedAsync());
        Assert.True(told);
    }

    /// <summary>
    /// Where a tree is, asked before it was told as an agent's, is held to its files as they stood before that asking: a work
    /// tree named between the two is never answered by what was found before it.
    /// </summary>
    [Fact]
    public async Task WhereATreeIs_KeptBeforeItWasToldAsAnAgents_IsHeldToItsFilesAsTheyStoodThen()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await PrepareAsync(temp);
        var git = kit.Harness.GitClient;
        await kit.CreateReadingAgentAsync("ag");
        var tree = kit.Worktree("ag");
        var main = (await git.GetMainWorktreeAsync(kit.Main, Token))!.Path;
        var asked = 0;
        Task<GitLocation?> WhereAsync() => SessionTrees.LocationAsync(tree, kit.Harness.FileSystem, () => { asked++; return git.GetLocationAsync(tree, Token); });

        using var session = EngineSession.Begin();
        Assert.Equal(string.Empty, (await WhereAsync())!.Prefix);
        _ = await WhereAsync();
        Assert.Equal(1, asked);

        Directory.CreateDirectory(Path.Combine(tree, "elsewhere"));
        await kit.GitAsync(tree, "config", "core.worktree", Path.Combine(tree, "elsewhere"));
        Assert.True(await new AgentRepositories(git, kit.Harness.FileSystem).IsAtAsync(main, WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag"), tree, Token));

        Assert.Equal(await git.GetLocationAsync(tree, Token), await WhereAsync());
        Assert.Equal(2, asked);
    }

    /// <summary>
    /// A file the configuration includes says nothing of where a repository is: a work tree it names moves nothing git
    /// answers, so what is kept is held to none of them.
    /// </summary>
    [Fact]
    public async Task AWorkTreeNamedByAnIncludedFile_MovesNothingGitAnswersOfWhereATreeIs()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await PrepareAsync(temp);
        var git = kit.Harness.GitClient;
        await kit.CreateReadingAgentAsync("ag");
        var tree = kit.Worktree("ag");
        var included = Path.Combine(tree, ".git", "included");
        File.WriteAllText(included, string.Empty);
        File.AppendAllText(Path.Combine(tree, ".git", "config"), "[include]\n\tpath = included\n");
        var before = await git.GetLocationAsync(tree, Token);
        var root = await git.GetRepositoryRootAsync(tree, Token);

        Directory.CreateDirectory(Path.Combine(tree, "elsewhere"));
        File.WriteAllText(included, "[core]\n\tworktree = ../elsewhere\n");

        Assert.Equal("../elsewhere", (await kit.Harness.RunGitAsync(tree, ["config", "core.worktree"], Token)).StandardOutput.Trim());
        Assert.Equal(before, await git.GetLocationAsync(tree, Token));
        Assert.Equal(root, await git.GetRepositoryRootAsync(tree, Token));
    }

    /// <summary>
    /// Nothing a session keeps answers for what an agent's tree holds: a commit made in it once it was made, by a git that is
    /// not the tool's, is counted by the next look, and keeps the tree from a deletion that discards nothing it was not asked to.
    /// </summary>
    [Fact]
    public async Task ACommitMadeInAnAgentsTreeInASession_IsSeenByTheNextLook()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await PrepareAsync(temp);
        var inspector = new WorktreeInspector(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output);

        using var session = EngineSession.Begin();
        _ = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        await kit.CreateReadingAgentAsync("ag");
        var tree = kit.Worktree("ag");
        var main = (await kit.Harness.GitClient.GetMainWorktreeAsync(kit.Main, Token))!.Path;
        var identity = await inspector.IdentifyAsync(main, WorktreeAddress.Nested(OrchestrationKit.Orchestrator, "ag"), tree, Token);
        var based = await kit.Harness.GitClient.ResolveCommitAsync(main, "HEAD", Token);
        var found = await inspector.FindAsync(main, tree, identity, [], Token);

        Assert.Equal(WorktreeMembership.AgentRepository, identity.Membership);
        Assert.Equal((based, 0, 0), (found.Head, found.Commits, found.Changes.Count));

        await kit.GitAsync(tree, "-c", "user.name=a", "-c", "user.email=a@example.com", "commit", "--quiet", "--allow-empty", "-m", "made inside");
        File.WriteAllText(Path.Combine(tree, "new.txt"), "new\n");
        var at = await kit.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token);
        var again = await inspector.LookAgainAsync(main, tree, identity, [], Token);
        var whole = await inspector.FindAsync(main, tree, identity, [], Token);

        Assert.NotEqual(based, at);
        Assert.Equal((at, 1), (again.Head, again.Commits));
        Assert.Equal("new.txt", Assert.Single(again.Changes).Path);
        Assert.Equal((at, 1), (whole.Head, whole.Commits));
        Assert.Equal("new.txt", Assert.Single(whole.Changes).Path);
    }

    private static async Task DeletedAsync(OrchestrationKit kit, string agent)
        => Assert.True((await kit.DeleteAsync(agent, apply: true, discard: true)).Succeeded);
}
