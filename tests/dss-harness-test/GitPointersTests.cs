using System.Security.AccessControl;
using System.Security.Principal;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>
/// A <c>.git</c> the work writes that names another machine's share has nobody look there: no git of the tool's over the tree, while the
/// work goes on or after it - heard by a listener that git itself is shown to ask (<see cref="ShareListener"/>).
/// </summary>
public sealed class GitPointersTests
{
    private const string Why = "Only Windows takes such a name for a share, and signs the user in there.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each question of the tool's that git answers from the tree is answered with nothing asked of the share: a folder's <c>.git</c>
    /// names it in its <c>commondir</c>, or is a file that names such a folder in the tree, or the share itself. The same question of
    /// git's own over the same tree is heard there in the first two, so the listener listens. What stands in the folder is still told.
    /// </summary>
    /// <param name="form">How the share is named.</param>
    /// <param name="sealedGit">Whether the isolation seals the tree's git directory, or the work writes it.</param>
    [Theory]
    [InlineData("commondir", false)]
    [InlineData("commondir", true)]
    [InlineData("a file to one", false)]
    [InlineData("a file to one", true)]
    [InlineData("a file", false)]
    [InlineData("a file", true)]
    public async Task ANestedGitNamingAShare_HasNoGitLookThere(string form, bool sealedGit)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Why);

        using var scene = await SceneAsync();
        scene.Pins.Pin(scene.Tree, scene.Git, scene.Git, written: [scene.Tree], writesGitDirectory: !sealedGit);
        scene.Names(form);

        using (var plain = await ShareListener.StartAsync(Token))
        {
            await scene.Harness.GitClient.RunAsync(scene.Tree, ["status", "--porcelain"], cancellationToken: Token);

            if (form != "a file")
            {
                Assert.NotEmpty(await plain.HeardAsync(Token));
            }
        }

        using var share = await ShareListener.StartAsync(Token);

        foreach (var arguments in new string[][] { ["status", "--porcelain"], ["ls-files", "-z", "--others"], ["ls-files", "-z", "--others", "--ignored", "--exclude-standard", "--directory"], ["diff", "--stat"] })
        {
            var asked = await scene.Pinned.RunAsync(scene.Tree, arguments, cancellationToken: Token);
            Assert.True(asked.Succeeded, $"git {string.Join(' ', arguments)}: {asked.FailureSentence}");
        }

        Assert.Contains((await scene.Pinned.ReadStatusAsync(scene.Tree, Token)).SelectMany(entry => entry.Paths), path => path.Text.StartsWith("made/", StringComparison.Ordinal));
        Assert.Contains((await scene.Pinned.ReadStatusAsync(scene.Tree, Token)).SelectMany(entry => entry.Paths), path => path.Text == "a.c");
        Assert.Empty(await share.HeardAsync(Token));
    }

    /// <summary>
    /// The tree is read again once work began or ended since, and each time while some goes on: a share named by a later work is
    /// not asked though the tree was found to name none before. While nothing works there it is read once.
    /// </summary>
    [Fact]
    public async Task ATree_IsReadAgain_OnlyOnceWorkCanHaveWrittenIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Why);

        using var scene = await SceneAsync();
        scene.Pins.Pin(scene.Tree, scene.Git, scene.Git, written: [scene.Tree]);
        var elsewhere = scene.Pins.Working([Path.Combine(Path.GetDirectoryName(scene.Tree)!, "other")]);

        async Task<int> ReadAsync()
        {
            scene.Files.Listed.Clear();
            await scene.Pinned.RunAsync(scene.Tree, ["status", "--porcelain"], cancellationToken: Token);
            return scene.Files.Listed.Count(path => path == scene.Tree);
        }

        Assert.Equal((1, 0), (await ReadAsync(), await ReadAsync()));

        var ended = scene.Pins.Working([scene.Tree]);
        Assert.Equal((1, 1), (await ReadAsync(), await ReadAsync()));
        scene.Names("commondir");

        using var share = await ShareListener.StartAsync(Token);
        Assert.Equal(1, await ReadAsync());
        ended();
        Assert.Equal((1, 0), (await ReadAsync(), await ReadAsync()));

        // Work that writes elsewhere alone, begun and ended since, has the tree read no more.
        elsewhere();
        Assert.Equal(0, await ReadAsync());

        Assert.Empty(await share.HeardAsync(Token));
    }

    /// <summary>
    /// A tree in which each <c>.git</c> leads to this machine alone is asked of as it stands, no mirror of its work tree made:
    /// repositories, worktrees and submodules of its own among them, and one that names nothing there.
    /// </summary>
    [Fact]
    public async Task ATreeThatLeadsNowhereElse_IsAskedOfAsItStands()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Why);

        using var scene = await SceneAsync();
        await scene.Harness.RunGitAsync(scene.Tree, ["worktree", "add", "--quiet", "--detach", Path.Combine(scene.Tree, "linked")], Token);
        await scene.Harness.RunGitAsync(scene.Tree, ["clone", "--quiet", scene.Tree, Path.Combine(scene.Tree, "clone")], Token);
        Directory.CreateDirectory(Path.Combine(scene.Tree, "none"));
        await File.WriteAllTextAsync(Path.Combine(scene.Tree, "none", ".git"), "gitdir: ../nowhere\n", Token);

        Assert.Null(await GitPointers.LeadingAwayAsync(scene.Files, scene.Tree, new HashSet<string>(), _ => WrittenAnswer.Unwritten, null, null, Token));
        Assert.Null(await GitPointers.LeadingAwayAsync(scene.Files, scene.Tree, new HashSet<string>([Path.Combine(scene.Tree, "linked")]), _ => WrittenAnswer.Unwritten, null, null, Token));
    }

    /// <summary>
    /// A listing or a status that keeps to git's ignore rules enters no ignored directory, so none below one is listed for it, however many
    /// there are - but a share named by one the index holds something in is found, and by one ignored itself, as git looks there; and a
    /// listing of the ignored files too enters them all. git itself says, by the listener, where each of them looks.
    /// </summary>
    /// <param name="at">Where the folder that names the share is.</param>
    /// <param name="keepsToRules">Whether git is to look there though it keeps to its ignore rules.</param>
    [Theory]
    [InlineData("out", true)]
    [InlineData("out/a/b", false)]
    [InlineData("out/held/b", true)]
    public async Task AnIgnoredDirectory_IsEnteredOnlyWhereGitEntersIt(string at, bool keepsToRules)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Why);

        using var scene = await SceneAsync();
        await File.WriteAllTextAsync(Path.Combine(scene.Tree, ".gitignore"), "out/\n", Token);
        Directory.CreateDirectory(Path.Combine(scene.Tree, "out", "held", "b"));
        await File.WriteAllTextAsync(Path.Combine(scene.Tree, "out", "held", "kept.c"), "kept\n", Token);
        await scene.Harness.RunGitAsync(scene.Tree, ["add", "--force", "out/held/kept.c", ".gitignore"], Token);

        foreach (var many in Enumerable.Range(0, 1200))
        {
            Directory.CreateDirectory(Path.Combine(scene.Tree, "out", "a", $"d{many % 30}", $"e{many}"));
        }

        var made = Directory.CreateDirectory(Path.Combine(scene.Tree, at, "made"));
        await File.WriteAllTextAsync(Path.Combine(made.FullName, "new.c"), "new\n", Token);
        scene.NamesAt(at == "out" ? Path.Combine(scene.Tree, "out") : made.FullName, "commondir");
        scene.Pins.Pin(scene.Tree, scene.Git, scene.Git, written: [scene.Tree]);

        foreach (var (arguments, enters) in new (string[], bool)[]
        {
            (["status", "--porcelain=v2", "-z", "--untracked-files=all"], false),
            (["ls-files", "-z", "--others", "--exclude-standard"], false),
            (["ls-files", "-z", "--others", "--ignored", "--exclude-standard", "--directory"], false),
            (["status", "--porcelain=v1", "--untracked-files=normal", "--ignored=matching", "-z"], false),
            (["check-ignore", "--no-index", "out/a", "out/a/b/made/new.c"], false),
            (["ls-files", "-z", "--others"], true),
            (["status", "--porcelain=v1", "-z", "--ignored", "--untracked-files=all"], true),
        })
        {
            bool heard;

            using (var plain = await ShareListener.StartAsync(Token))
            {
                await scene.Harness.GitClient.RunAsync(scene.Tree, arguments, cancellationToken: Token);
                heard = (await plain.HeardAsync(Token)).Count > 0;
            }

            scene.Files.Listed.Clear();

            using var share = await ShareListener.StartAsync(Token);
            Assert.True((await scene.Pinned.RunAsync(scene.Tree, arguments, cancellationToken: Token)).ExitCode is 0 or 1);
            Assert.Empty(await share.HeardAsync(Token));
            TestContext.Current.TestOutputHelper?.WriteLine($"{at}: git {string.Join(' ', arguments)}: git looks {heard}, listed {scene.Files.Listed.Count}");

            Assert.False(heard && !enters && !keepsToRules, $"git {string.Join(' ', arguments)} looks at {at}");

            if (!enters)
            {
                Assert.InRange(scene.Files.Listed.Count, 0, 600);
            }
        }
    }

    /// <summary>
    /// What git answered of the directories it ignores is kept from one walk to the next, so it is asked once while its rules stand - and again once a file
    /// they come from holds something else though its date and size are the same, as work can leave it: a directory no longer ignored is entered.
    /// </summary>
    [Fact]
    public async Task GitIsAskedAgainWhichDirectoriesItIgnores_OnlyOnceItsRulesChanged()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (tree, git) = (temp.Combine("tree"), temp.Combine("tree", ".git"));
        var rules = Path.Combine(tree, ".gitignore");
        Directory.CreateDirectory(git);
        await File.WriteAllTextAsync(rules, "/out\n", Token);

        foreach (var many in Enumerable.Range(0, 600))
        {
            Directory.CreateDirectory(Path.Combine(tree, "out", "a", $"d{many}"));
        }

        var files = new Counting(harness.FileSystem);
        var kept = new UnenteredDirectories(files, tree, git, git, _ => true);
        var asked = 0;

        async Task<(int Asked, bool Entered)> WalkAsync()
        {
            (asked, var ignored) = (0, await File.ReadAllTextAsync(rules, Token) == "/out\n");
            files.Listed.Clear();
            Assert.Null(await GitPointers.LeadingAwayAsync(
                files,
                tree,
                new HashSet<string>(),
                _ => WrittenAnswer.Unwritten,
                directories =>
                {
                    asked++;
                    return Task.FromResult<IReadOnlyDictionary<string, string>>(directories.Where(directory => ignored && (directory == "out" || directory.StartsWith("out/", StringComparison.Ordinal))).ToDictionary(directory => directory, _ => rules));
                },
                kept,
                Token));

            return (asked, files.Listed.Contains(Path.Combine(tree, "out", "a", "d5")));
        }

        Assert.Equal((1, false), await WalkAsync());
        Assert.Equal((0, false), await WalkAsync());

        var written = File.GetLastWriteTimeUtc(rules);
        await File.WriteAllTextAsync(rules, "/oot\n", Token);
        File.SetLastWriteTimeUtc(rules, written);

        var (again, entered) = await WalkAsync();
        Assert.True(again > 0 && entered);
        Assert.Equal((0, true), await WalkAsync());
    }

    /// <summary>
    /// An answer stands by what its own files held as it was given: a walk that began before the rules changed, and asks of more once another walk took up
    /// the new ones, keeps nothing of what it began with beside them. One by a rule of a file that is none of those read, in a place work writes, is kept by nobody.
    /// </summary>
    [Fact]
    public async Task AnAnswerAnEarlierWalkBeganWith_NeverStandsByRulesThatCameSince()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var rules = temp.Combine(".gitignore");
        Directory.CreateDirectory(temp.Combine(".git"));
        await File.WriteAllTextAsync(rules, "/out\n", Token);
        var kept = new UnenteredDirectories(harness.FileSystem, temp.Path, temp.Combine(".git"), temp.Combine(".git"), _ => true);

        static Func<IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>> By(string file, params string[] ignored)
            => directories => Task.FromResult<IReadOnlyDictionary<string, string>>(directories.Where(ignored.Contains).ToDictionary(directory => directory, _ => file));

        await kept.AskAsync(["out"], kept.Standing(), By(rules, "out"));
        var early = kept.Standing();
        Assert.True(early.Left["out"]);

        await File.WriteAllTextAsync(rules, "/oot\n", Token);
        await kept.AskAsync(["out"], kept.Standing(), By(rules));
        Assert.False(kept.Standing().Left["out"]);

        var later = await kept.AskAsync(["more"], early, By(rules));
        Assert.True(later.Left["out"]);
        Assert.False(kept.Standing().Left.GetValueOrDefault("out"));

        await kept.AskAsync(["by another"], kept.Standing(), By(temp.Combine("excludes"), "by another"));
        Assert.False(kept.Standing().Left.ContainsKey("by another"));
    }

    /// <summary>
    /// A directory the index records a submodule at has git read more of its repository than what tells one: a link to the share at any of it has the
    /// question asked of nobody there, as does an object directory it borrows from. git itself, over the same tree, is heard there, but at a store, which
    /// it opens for an object alone, and at what the configuration names, which no comparison of the tool's reads (<see cref="GitOwnSettings.SubmoduleCommits"/>).
    /// </summary>
    /// <param name="at">Where in its git directory the link is.</param>
    /// <param name="target">What it leads to, below the share; the share itself where empty.</param>
    [Theory]
    [InlineData("config", "config")]
    [InlineData("packed-refs", "packed-refs")]
    [InlineData("refs/heads", "")]
    [InlineData("refs/heads/x", "x")]
    [InlineData("a directory of the work's", "x")]
    [InlineData("a store's own store", "")]
    [InlineData("a directory not listed", "x")]
    [InlineData("what its configuration names", "x")]
    public async Task ASubmodulesGitThatLeadsToAShareAnywhere_HasNoGitLookThere(string at, string target)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Why);

        using var scene = await SceneAsync();
        var made = Path.Combine(scene.Tree, "made");
        await scene.Harness.InitializeGitRepositoryAsync(made, Token);
        await scene.Harness.RunGitAsync(made, ["checkout", "--quiet", "-b", "x"], Token);
        await scene.Harness.CommitAllAsync(made, "made", Token);
        await scene.Harness.RunGitAsync(scene.Tree, ["-c", "advice.addEmbeddedRepo=false", "add", "made"], Token);

        var link = Path.Combine(made, ".git", at.Replace('/', Path.DirectorySeparatorChar));

        if (at == "packed-refs")
        {
            await scene.Harness.RunGitAsync(made, ["pack-refs", "--all"], Token);
        }

        var heads = Path.Combine(made, ".git", "refs", "heads");

        if (at == "a directory of the work's")
        {
            var led = Path.Combine(scene.Tree, "led");
            Directory.Move(heads, led);
            File.Delete(Path.Combine(led, "x"));
            TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(led, "x"), @"\\localhost\pipe\x"));
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(heads, led));
        }
        else if (at == "a store's own store")
        {
            var store = Directory.CreateDirectory(Path.Combine(scene.Tree, "store", "info")).Parent!.FullName;
            await File.WriteAllTextAsync(Path.Combine(store, "info", "alternates"), "//localhost/pipe\n", Token);
            await File.WriteAllTextAsync(Path.Combine(made, ".git", "objects", "info", "alternates"), store.Replace('\\', '/') + "\n", Token);
        }
        else if (at == "a directory not listed")
        {
            File.Delete(Path.Combine(heads, "x"));
            TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(heads, "x"), @"\\localhost\pipe\x"));
            Listed(heads, denied: true);
        }
        else if (at == "what its configuration names")
        {
            await File.AppendAllTextAsync(Path.Combine(made, ".git", "config"), "[include]\n\tpath = //localhost/pipe/x\n[core]\n\texcludesFile = //localhost/pipe/x\n\tattributesFile = //localhost/pipe/x\n", Token);
        }
        else if (Directory.Exists(link))
        {
            Directory.Move(link, link + ".was");
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, @"\\localhost\pipe"));
        }
        else
        {
            File.Move(link, link + ".was");
            TestLinks.OrSkip(() => File.CreateSymbolicLink(link, @"\\localhost\pipe\" + target));
        }

        scene.Pins.Pin(scene.Tree, scene.Git, scene.Git, written: [scene.Tree]);

        try
        {
            using var share = await ShareListener.StartAsync(Token);
            Assert.Equal(
                at != "what its configuration names",
                GitPointers.LeadsAway(new IsolatedFiles(scene.Files), scene.Tree, Path.Combine(made, ".git"), _ => WrittenAnswer.Unwritten));
            Assert.True((await scene.Pinned.RunAsync(scene.Tree, ["status", "--porcelain"], cancellationToken: Token)).Succeeded);
            await scene.Pinned.ReadStatusAsync(scene.Tree, Token);
            Assert.Empty(await share.HeardAsync(Token));
        }
        finally
        {
            if (at == "a directory not listed")
            {
                Listed(heads, denied: false);
            }
        }

        static void Listed(string directory, bool denied)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            var (of, rule) = (new DirectoryInfo(directory), new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny));
            var access = of.GetAccessControl();

            if (denied)
            {
                access.AddAccessRule(rule);
            }
            else
            {
                access.RemoveAccessRule(rule);
            }

            of.SetAccessControl(access);
        }
    }

    /// <summary>
    /// A main checkout that an agent's repository names on a share, or by a link that leads there, and an object directory it says it borrows from there, has
    /// nobody look there: its mark names none, and the repository is told as one of its own.
    /// </summary>
    /// <param name="named">How the main checkout is named.</param>
    [Theory]
    [InlineData("the share")]
    [InlineData("a link")]
    [InlineData("a link by a link")]
    public async Task AMarkOrAnAlternateThatNamesAShare_HasNobodyLookThere(string named)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Why);

        using var scene = await SceneAsync();
        var (led, by) = (Path.Combine(scene.Tree, "led"), Path.Combine(scene.Tree, "by"));
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(led, @"\\localhost\pipe"));
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(by, "led"));
        var main = (named switch { "the share" => ShareListener.Name, "a link" => led, _ => by }).Replace('\\', '/');
        await File.AppendAllTextAsync(Path.Combine(scene.Git, "config"), $"[harness]\n\tmainCheckout = \"{main}\"\n\tagent = o1/a1\n", Token);
        Directory.CreateDirectory(Path.Combine(scene.Git, "objects", "info"));
        await File.WriteAllTextAsync(Path.Combine(scene.Git, "objects", "info", "alternates"), main + "/objects\n", Token);

        using var share = await ShareListener.StartAsync(Token);
        var mark = Core.Repository.AgentRepositoryMark.OfMet(scene.Files, scene.Tree)!;
        Assert.Equal(("", "o1/a1"), (mark.MainCheckout, mark.Agent));
        Assert.NotNull(await mark.NotLentAsync(scene.Pinned, scene.Files, scene.Tree, _ => true, Token));
        await Core.Codebase.CodeGraphCheckouts.OfAsync(scene.Files, scene.Tree, Token);
        Assert.Empty(await share.HeardAsync(Token));

        // Where no work can have written it, it is the person's own.
        Assert.NotEqual("", Core.Repository.AgentRepositoryMark.Read(scene.Files, scene.Tree, _ => false)!.MainCheckout);
    }

    /// <summary>Work of another process that began and ended between two questions is told: what was read of the tree before it does not stand.</summary>
    [Fact]
    public void WorkOfAnotherProcessThatCameAndWent_UnsettlesATree()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var running = new HashSet<int> { 41, 42 };
        GitWorkRecords Of(int id) => new(harness.FileSystem, new GitMirrorTests.Launching(id, running), temp.Combine(GitWorkRecords.FileName));
        var pins = new GitDirectoryPins(Of(41));
        var tree = temp.Combine("tree");
        var none = new HashSet<string>();
        var before = pins.Settled(tree, none);

        Assert.NotNull(before);
        Assert.Equal(before, pins.Settled(tree, none));

        Of(42).Record([], [tree], [new GitWorkPin(tree, Path.Combine(tree, ".git"), Path.Combine(tree, ".git"), false, [], [tree])]);
        Assert.Null(pins.Settled(tree, none));

        running.Remove(42);
        var after = pins.Settled(tree, none);
        Assert.NotNull(after);
        Assert.NotEqual(before, after);
    }

    /// <summary>A listing tells a link and a directory by itself, through the isolation's own files too: no file is looked at one by one, of which a git directory holds one for each object.</summary>
    [Fact]
    public void AListingForLinks_LooksAtNoEntryByItself()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("one"));
        File.WriteAllText(temp.Combine("file"), "");
        var files = new Looked(new HarnessFactory().FileSystem);
        var isolated = new IsolatedFiles(files);

        Assert.Equal([(temp.Combine("one"), false)], isolated.LinksAndDirectories(temp.Path));
        Assert.Equal([temp.Combine("one")], isolated.GitEntriesAndDirectories(temp.Path));
        Assert.Empty(isolated.LinksAndDirectories(temp.Combine("gone")));
        Assert.Empty(isolated.GitEntriesAndDirectories(temp.Combine("gone")));
        Assert.Equal(0, files.Looks);
    }

    /// <summary>Counts the looks at what one path is.</summary>
    private sealed class Looked(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public int Looks { get; private set; }

        public override PathKind KindOf(string path)
        {
            Looks++;

            return base.KindOf(path);
        }
    }

    private static async Task<Scene> SceneAsync()
    {
        var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var at = temp.Combine("tree");
        Directory.CreateDirectory(Path.Combine(at, "made"));
        await harness.InitializeGitRepositoryAsync(at, Token);
        await File.WriteAllTextAsync(Path.Combine(at, "a.c"), "a\n", Token);
        await harness.CommitAllAsync(at, "a", Token);
        await File.WriteAllTextAsync(Path.Combine(at, "a.c"), "changed\n", Token);
        await File.WriteAllTextAsync(Path.Combine(at, "made", "new.c"), "new\n", Token);

        return new Scene(temp, harness, (await harness.GitClient.GetRepositoryRootAsync(at, Token))!);
    }

    private sealed class Scene : IDisposable
    {
        private readonly TempDirectory _temp;

        public Scene(TempDirectory temp, HarnessFactory harness, string tree)
        {
            (_temp, Harness, Tree) = (temp, harness, tree);
            Files = new Counting(harness.FileSystem);
            Pinned = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, fileSystem: Files, pins: Pins);
        }

        public HarnessFactory Harness { get; }

        public string Tree { get; }

        public string Git => Path.Combine(Tree, ".git");

        public GitDirectoryPins Pins { get; } = new();

        public Counting Files { get; }

        public IGitClient Pinned { get; }

        /// <summary>Has the folder <c>made</c> name the share, as work in the tree can.</summary>
        public void Names(string form) => NamesAt(Path.Combine(Tree, "made"), form);

        /// <summary>Has the folder <paramref name="folder"/> name the share.</summary>
        public void NamesAt(string folder, string form)
        {
            var git = Path.Combine(folder, ".git");

            if (form == "a file")
            {
                File.WriteAllText(git, "gitdir: " + ShareListener.Name + "\n");
                return;
            }

            var at = form == "commondir" ? git : Path.Combine(folder, "kept");
            Directory.CreateDirectory(Path.Combine(at, "objects"));
            Directory.CreateDirectory(Path.Combine(at, "refs"));
            File.WriteAllText(Path.Combine(at, "HEAD"), "ref: refs/heads/x\n");
            File.WriteAllText(Path.Combine(at, "commondir"), ShareListener.Name + "\n");

            if (at != git)
            {
                File.WriteAllText(git, "gitdir: kept\n");
            }
        }

        public void Dispose() => _temp.Dispose();
    }

    /// <summary>Keeps each directory listed for what is named <c>.git</c>.</summary>
    private sealed class Counting(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public System.Collections.Concurrent.ConcurrentBag<string> Listed { get; } = [];

        public override IReadOnlyList<string> GitEntriesAndDirectories(string path)
        {
            Listed.Add(path);
            return base.GitEntriesAndDirectories(path);
        }
    }
}
