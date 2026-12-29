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

    /// <summary>A file system that keeps each path asked of it that holds <paramref name="name"/>.</summary>
    private sealed class Looks(IFileSystem inner, string name) : PassThroughFileSystem(inner)
    {
        public List<string> Seen { get; } = [];

        public override bool FileExists(string path) => base.FileExists(Asked(path));

        public override bool DirectoryExists(string path) => base.DirectoryExists(Asked(path));

        public override PathKind KindOf(string path) => base.KindOf(Asked(path));

        public override PathKind KindOf(string path, bool linkKind) => base.KindOf(Asked(path), linkKind);

        private string Asked(string path)
        {
            if (path.Contains(name, StringComparison.Ordinal))
            {
                Seen.Add(path);
            }

            return path;
        }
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
