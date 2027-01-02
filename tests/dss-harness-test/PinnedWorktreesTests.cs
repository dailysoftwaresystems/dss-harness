using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A repository with linked worktrees works on while an isolated agent's work writes its git directory, whose worktrees no git
/// lists then: its main checkout is told by what git named before the work began, and what the records say since is weighed as
/// places alone, which only ever add one to hold.
/// </summary>
public sealed class PinnedWorktreesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A command is located in the pinned main checkout, at its top and below it, whatever else the repository holds: a
    /// submodule, a stash, a history cut short, objects left with its origin - and with each worktree git lists there where
    /// nothing is pinned: one made, one removed, one locked and one whose directory was deleted by hand while the work ran.
    /// </summary>
    /// <param name="kind">What else the repository holds.</param>
    [Theory]
    [InlineData("plain")]
    [InlineData("submodule")]
    [InlineData("stash")]
    [InlineData("shallow")]
    [InlineData("partial")]
    public async Task APinnedMainCheckoutWithLinkedWorktrees_IsLocated_WithEachWorktreeGitListsNow(string kind)
    {
        using var scene = await SceneAsync(kind);
        await scene.LocatedAsync(worktrees: 2);

        await scene.Harness.RunGitAsync(scene.Main, ["worktree", "add", "--quiet", "-b", "second", scene.Beside("second")], Token);
        await scene.LocatedAsync(worktrees: 3);

        await scene.Harness.RunGitAsync(scene.Main, ["worktree", "lock", "--reason", "kept", scene.Beside("second")], Token);
        await scene.Harness.RunGitAsync(scene.Main, ["worktree", "remove", scene.Beside("first")], Token);
        await scene.LocatedAsync(worktrees: 2);

        scene.Harness.FileSystem.DeleteDirectory(scene.Beside("second"));
        await scene.LocatedAsync(worktrees: 2);
    }

    /// <summary>
    /// A command started in a worktree inside the main checkout that lost its <c>.git</c> is refused while the work runs, as it
    /// is without it: git finds the main checkout around it, on which it would work.
    /// </summary>
    [Fact]
    public async Task AStartInAWorktreeThatLostItsGit_IsStillRefused()
    {
        using var scene = await SceneAsync("plain");
        var lost = Path.Combine(scene.Main, "inside", "lost");
        await scene.Harness.RunGitAsync(scene.Main, ["worktree", "add", "--quiet", "-b", "lost", lost], Token);
        File.SetAttributes(Path.Combine(lost, ".git"), FileAttributes.Normal);
        File.Delete(Path.Combine(lost, ".git"));

        var layout = await scene.Locator.LocateAsync(lost, Token);

        Assert.Equal((scene.Main, scene.Main), (layout?.RepositoryRoot, layout?.MainCheckoutRoot));
        Assert.True(Assert.Throws<HarnessException>(() => WorktreeStart.RequireItsOwnTree(scene.Harness.FileSystem, scene.Harness.Output, layout!, lost, WorktreeSettings.DefaultRoot)).NoTreeOfItsOwn);
    }

    /// <summary>
    /// A linked worktree inside the main checkout, at a place git does not ignore, is one entry of what git finds there while the
    /// work writes the git directory, as where nothing is pinned, and none of its files is: so an agent made then is handed the
    /// checkout's own uncommitted work and nothing of that worktree - whether it is this repository's or another's, and whether
    /// the work writes the git directory or the isolation seals it. A tracked file under a <c>.git</c> file that names the
    /// worktree's record is changed all the same.
    /// </summary>
    /// <param name="another">Whether it is the worktree of another repository.</param>
    /// <param name="writesGit">Whether the work writes the git directory.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task AWorktreeInsideTheTree_IsNoUncommittedWorkOfIt_WhileTheWorkRuns(bool another, bool writesGit)
    {
        using var elsewhere = new TempDirectory();
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var main = (await kit.Harness.GitClient.GetRepositoryRootAsync(kit.Main, Token))!;
        var git = Path.Combine(main, ".git");

        if (another)
        {
            await kit.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);
            await File.WriteAllTextAsync(elsewhere.Combine("theirs.txt"), "theirs\n", Token);
            await kit.Harness.CommitAllAsync(elsewhere.Path, "theirs", Token);
        }

        await kit.GitAsync(another ? elsewhere.Path : main, "worktree", "add", "--quiet", "--detach", Path.Combine(main, "seen", "inside"));
        await File.WriteAllTextAsync(Path.Combine(main, "made.txt"), "made\n", Token);
        await File.WriteAllTextAsync(Path.Combine(main, "a.txt"), "changed\n", Token);
        await File.WriteAllTextAsync(Path.Combine(main, "docs", "x.md"), "changed\n", Token);

        var pins = new GitDirectoryPins();
        pins.Pin(main, git, git, written: [main], writesGitDirectory: writesGit);
        var pinned = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: pins);

        async Task<IReadOnlyList<string>> ChangedAsync(IGitClient asked) => [.. (await asked.ReadStatusAsync(main, Token)).SelectMany(entry => entry.Paths).Select(name => name.Text).Order(StringComparer.Ordinal)];
        async Task<IReadOnlyList<string>> ListedAsync(IGitClient asked) => [.. (await asked.ListTreeFilesAsync(main, cancellationToken: Token)).Select(name => name.Text).Order(StringComparer.Ordinal)];

        Assert.Equal(["a.txt", "docs/x.md", "made.txt", "seen/inside/"], await ChangedAsync(kit.Harness.GitClient));

        for (var time = 0; time < 2; time++)
        {
            Assert.Equal(await ChangedAsync(kit.Harness.GitClient), await ChangedAsync(pinned));
            Assert.Equal(await ListedAsync(kit.Harness.GitClient), await ListedAsync(pinned));
        }

        var made = await kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, pinned).CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", "model-b", false, null, Token);

        Assert.True(made.Succeeded, made.Message);
        Assert.Equal("changed\n", await File.ReadAllTextAsync(Path.Combine(kit.Worktree("a1"), "a.txt"), Token));
        Assert.True(File.Exists(Path.Combine(kit.Worktree("a1"), "made.txt")));
        Assert.False(Directory.Exists(Path.Combine(kit.Worktree("a1"), "seen")));

        if (another)
        {
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(main, "docs", ".git"), $"gitdir: {Path.Combine(git, "worktrees", "inside")}\n", Token);
        await File.WriteAllTextAsync(Path.Combine(git, "worktrees", "inside", "gitdir"), Path.Combine(main, "docs", ".git") + "\n", Token);

        Assert.Contains("docs/x.md", await ChangedAsync(pinned));
    }

    /// <summary>
    /// A git of the tool's that stages, commits or cleans while the work runs leaves a linked worktree inside the tree as it
    /// stands: its <c>.git</c> file byte for byte, its files there and none of them committed - but a file the index tracks
    /// below it, whose change is committed as any other's; and one the index holds as a submodule stays that.
    /// </summary>
    /// <param name="holds">What the index holds at the worktree or below it.</param>
    [Theory]
    [InlineData("nothing")]
    [InlineData("a file")]
    [InlineData("a submodule")]
    public async Task AWorktreeInsideTheTree_StandsAsItWas_AfterEachWriterOverTheTree(string holds)
    {
        using var scene = await SceneAsync("plain", pins: false);
        var inside = Path.Combine(scene.Main, "seen", "inside");
        var own = Path.Combine(inside, "a.c");
        Task<GitCommandResult> PlainAsync(params string[] arguments) => scene.Harness.GitClient.RunAsync(scene.Main, arguments, cancellationToken: Token);
        async Task DoneAsync(params string[] arguments)
        {
            var done = await scene.Pinned.RunAsync(scene.Main, arguments, cancellationToken: Token);
            Assert.True(done.Succeeded, $"git {string.Join(' ', arguments)}: {done.FailureSentence}");
        }

        if (holds == "a file")
        {
            Directory.CreateDirectory(inside);
            await File.WriteAllTextAsync(own, "a\n", Token);
            await scene.Harness.CommitAllAsync(scene.Main, "tracked", Token);
            File.Delete(own);
        }

        await scene.Harness.RunGitAsync(scene.Main, ["worktree", "add", "--quiet", "--force", "--detach", inside], Token);

        if (holds == "a submodule")
        {
            Assert.True((await PlainAsync("-c", "advice.addEmbeddedRepo=false", "add", "seen/inside")).Succeeded);
            Assert.True((await PlainAsync("commit", "--quiet", "-m", "embedded")).Succeeded);
        }

        await File.WriteAllTextAsync(own, "new\n", Token);
        await File.WriteAllTextAsync(Path.Combine(inside, "extra.txt"), "extra\n", Token);
        await File.WriteAllTextAsync(Path.Combine(scene.Main, "a.c"), "changed\n", Token);
        var file = await File.ReadAllBytesAsync(Path.Combine(inside, ".git"), Token);
        scene.Pins.Pin(scene.Main, Path.Combine(scene.Main, ".git"), Path.Combine(scene.Main, ".git"), written: [scene.Main], writesGitDirectory: true);

        await DoneAsync("status", "--porcelain");
        await DoneAsync("diff", "--stat");
        await DoneAsync("clean", "-fd");
        await DoneAsync("commit", "--quiet", "-a", "-m", "made");

        Assert.Equal(file, await File.ReadAllBytesAsync(Path.Combine(inside, ".git"), Token));
        Assert.Equal("new\n", await File.ReadAllTextAsync(own, Token));
        Assert.Equal(holds != "a file", File.Exists(Path.Combine(inside, "extra.txt")));
        Assert.Equal("changed\n", (await PlainAsync("show", "HEAD:a.c")).StandardOutput.ReplaceLineEndings("\n"));

        var committed = (await PlainAsync("ls-tree", "-r", "--name-only", "HEAD", "seen")).OutputLines;
        Assert.Equal(holds switch { "a file" => ["seen/inside/a.c"], "a submodule" => ["seen/inside"], _ => Array.Empty<string>() }, committed);

        if (holds == "a file")
        {
            Assert.Equal("new\n", (await PlainAsync("show", "HEAD:seen/inside/a.c")).StandardOutput.ReplaceLineEndings("\n"));
            await File.WriteAllTextAsync(own, "newer\n", Token);
        }

        await File.WriteAllTextAsync(Path.Combine(scene.Main, "made.txt"), "made\n", Token);
        await DoneAsync("add", "-A");

        Assert.Equal(
            holds == "a file" ? ["made.txt", "seen/inside/a.c"] : ["made.txt"],
            (await PlainAsync("diff", "--cached", "--name-only")).OutputLines);
        Assert.Equal(file, await File.ReadAllBytesAsync(Path.Combine(inside, ".git"), Token));
    }

    /// <summary>
    /// The worktrees under the worktrees root are listed while the work runs, as each agent made then counts them, however often
    /// they are. One whose record is gone is said to be left alone, for the work may have taken the record: never to be deleted.
    /// </summary>
    [Fact]
    public async Task TheWorktreesAreListed_AndNoneIsSaidToBeDeleted_WhileTheWorkRuns()
    {
        using var scene = await SceneAsync("plain");
        var harness = scene.Harness;
        harness.WriteConfig(scene.Main, new HarnessConfig { Worktrees = new WorktreeSettings { Root = WorktreeSettings.DefaultRoot } });
        var root = new HarnessLayout(scene.Main, scene.Main).WorktreesDirectoryUnder(WorktreeSettings.DefaultRoot);
        var service = new Core.Worktrees.WorktreeService(
            harness.ContextLoader, scene.Pinned, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);

        foreach (var name in new[] { "one", "two" })
        {
            await harness.RunGitAsync(scene.Main, ["worktree", "add", "--quiet", "--detach", Path.Combine(root, name)], Token);
        }

        Assert.Equal(["one", "two"], (await service.ListAsync(scene.Main, Token)).Select(tree => tree.Name).Order(StringComparer.Ordinal));

        harness.FileSystem.DeleteDirectory(Path.Combine(scene.Main, ".git", "worktrees", "two"));

        Assert.Equal(["one"], (await service.ListAsync(scene.Main, Token)).Select(tree => tree.Name));

        var said = harness.StandardOutput + harness.StandardError.ToString();
        Assert.Contains("Leave it, and list them again once no work runs here", said, StringComparison.Ordinal);
        Assert.DoesNotContain("then delete", said, StringComparison.Ordinal);
    }

    /// <summary>Records that cannot be read as git makes them end the command, which names the one, never as no worktree.</summary>
    [Fact]
    public async Task ARecordGitDidNotMake_IsNamedAndRefused()
    {
        using var scene = await SceneAsync("plain");
        var record = Path.Combine(scene.Main, ".git", "worktrees", "first", "gitdir");
        File.Delete(record);
        Directory.CreateDirectory(record);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => scene.Locator.LocateAsync(scene.Main, Token));

        Assert.Contains($"'{record}'", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each isolation decided over the main checkout holds the <c>.git</c> file of every worktree inside it that git listed
    /// before the first, though its record is gone since, and of one a person made meanwhile. A record that names a place
    /// elsewhere, one by way of a link, or a <c>.git</c> file that names no such record adds none, and the first is not so much as
    /// looked at: a share's name would have the system sign in there.
    /// </summary>
    [Fact]
    public async Task EachLaterIsolation_HoldsWhatGitListedBeforeTheFirst_AndWhatTheRecordsAdd()
    {
        using var scene = await SceneAsync("plain", pins: false);
        using var home = new TempDirectory();
        var git = Path.Combine(scene.Main, ".git");
        string Inside(string name) => Path.Combine(scene.Main, "inside", name);
        Task AddAsync(string name) => scene.Harness.RunGitAsync(scene.Main, ["worktree", "add", "--quiet", "--detach", Inside(name)], Token);

        await AddAsync("before");

        var elsewhere = OperatingSystem.IsWindows() ? @"\\nowhere.invalid\share\x\.git" : "/net/nowhere.invalid/x/.git";
        var looks = new Looks(scene.Harness.FileSystem, "nowhere.invalid");
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())), scene.Pinned, looks, new HomedPlatform(home.Path), _ => null, scene.Pins);
        var config = new HarnessConfig();

        async Task<IReadOnlyList<string>> HeldAsync()
        {
            using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, scene.Main, scene.Main), scene.Main, Token);

            Assert.Equal((null, true), (held.Without, held.Profile is not null));

            return [.. held.Profile!.Writes.Where(write => !write.Writable && Path.GetFileName(write.Path) == ".git" && write.Path != git).Select(write => write.Path)
                .Where(path => PathContainment.IsBelow(Path.Combine(scene.Main, "inside"), path, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)];
        }

        Assert.Equal([Path.Combine(Inside("before"), ".git")], await HeldAsync());

        await AddAsync("made");
        await AddAsync("moved");
        await AddAsync("linked");
        await AddAsync("other");
        void Says(string record, string file) => File.WriteAllText(Path.Combine(git, "worktrees", record, "gitdir"), file + "\n");

        scene.Harness.FileSystem.DeleteDirectory(Path.Combine(git, "worktrees", "before"));
        Says("moved", elsewhere);
        TestLinks.DirectoryLink(Path.Combine(scene.Main, "way"), Inside("linked"));
        Says("linked", Path.Combine(scene.Main, "way", ".git"));
        Says("other", Path.Combine(Inside("made"), ".git"));

        Assert.Equal([Path.Combine(Inside("before"), ".git"), Path.Combine(Inside("made"), ".git")], await HeldAsync());
        Assert.Empty(looks.Seen);
    }

    private static async Task<Scene> SceneAsync(string kind, bool pins = true)
    {
        var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var origin = temp.Combine("origin");
        var at = temp.Combine("main");

        Directory.CreateDirectory(origin);
        await harness.InitializeGitRepositoryAsync(origin, Token);
        await harness.RunGitAsync(origin, ["config", "uploadpack.allowFilter", "true"], Token);
        await File.WriteAllTextAsync(Path.Combine(origin, "a.c"), "a\n", Token);
        await harness.CommitAllAsync(origin, "a", Token);

        string[] cut = kind switch { "shallow" => ["--depth=1"], "partial" => ["--filter=blob:none"], _ => [] };
        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", "--no-local", .. cut, new Uri(origin).AbsoluteUri, at], Token);
        await harness.RunGitAsync(at, ["config", "user.name", "Harness Tests"], Token);
        await harness.RunGitAsync(at, ["config", "user.email", "tests@example.invalid"], Token);
        var main = (await harness.GitClient.GetRepositoryRootAsync(at, Token))!;

        if (kind == "submodule")
        {
            await harness.RunGitAsync(main, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", origin, "tool"], Token);
            await harness.CommitAllAsync(main, "tool", Token);
        }

        if (kind == "stash")
        {
            await File.WriteAllTextAsync(Path.Combine(main, "a.c"), "stashed\n", Token);
            await harness.RunGitAsync(main, ["stash", "--quiet"], Token);
        }

        var scene = new Scene(temp, harness, main);
        await harness.RunGitAsync(main, ["worktree", "add", "--quiet", "-b", "first", scene.Beside("first")], Token);

        if (pins)
        {
            scene.Pins.Pin(main, Path.Combine(main, ".git"), Path.Combine(main, ".git"), written: [main], writesGitDirectory: true);
        }

        return scene;
    }

    private sealed class Scene(TempDirectory temp, HarnessFactory harness, string main) : IDisposable
    {
        private GitClient? _pinned;

        public HarnessFactory Harness { get; } = harness;

        public string Main { get; } = main;

        public GitDirectoryPins Pins { get; } = new();

        /// <summary>The git of a process whose isolated work writes the trees pinned.</summary>
        public GitClient Pinned => _pinned ??= new GitClient(Harness.ProcessRunner, Harness.Output, WindowsDouble.Disks(), localVariables: Harness.LocalVariables, pins: Pins);

        public RepositoryLocator Locator => new(Pinned, Harness.FileSystem, Pins);

        /// <summary>A place beside the main checkout, spelt as git spells the checkout.</summary>
        public string Beside(string name) => Path.Combine(Path.GetDirectoryName(Main)!, name);

        /// <summary>A command is located at the top and below it, with the worktrees git lists of the repository where nothing is pinned.</summary>
        public async Task LocatedAsync(int worktrees)
        {
            var listed = (await Harness.GitClient.ListWorktreesAsync(Main, Token)).Placed.Select(tree => (tree.Path, tree.IsMain)).ToList();
            var below = Directory.CreateDirectory(Path.Combine(Main, "below")).FullName;

            Assert.Equal(worktrees, listed.Count);
            Assert.Equal(new HarnessLayout(Main, Main), await Locator.LocateAsync(Main, Token));

            var start = (await Locator.LocateAsync(below, Token))?.Start;

            Assert.Equal(["below"], start?.Names ?? []);
            Assert.Equal(listed.Order(), start!.Trees.Placed.Select(tree => (tree.Path, tree.IsMain)).Order());
            Assert.Empty(start.Trees.Unplaced);
        }

        public void Dispose() => temp.Dispose();
    }
}
