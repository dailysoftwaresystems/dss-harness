using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// How a git question meets the tree of an isolated agent (<see cref="GitMirrors"/>): never over the tree, whose files the
/// agents' work writes, or over its git directories, but over the mirror of them - synced before the question, the
/// mirror of the git directories given git by name, the mirror's copy of the tree's index named for git, refreshed once
/// where it was made now, <c>--no-optional-locks</c> given - so that a pipe planted where git would read holds nothing. Asked through a runner that answers as asked and keeps each request, so that no break can hang:
/// what is asserted is where git would run and with what. Linux and macOS, where an open can wait; on Windows a question is
/// asked over the tree itself (<see cref="OnWindows_AQuestion_IsAskedOverTheTreeItself"/>).
/// </summary>
public sealed class GitMirrorTests
{
    private const string Why = "An open of a pipe waits for ever on Linux and macOS alone; on Windows see OnWindows_AQuestion_IsAskedOverTheTreeItself.";

    /// <summary>
    /// A question over a pinned tree is asked over the mirror: in the mirror's work tree, <c>GIT_WORK_TREE</c> the mirror's,
    /// <c>GIT_DIR</c> and <c>GIT_COMMON_DIR</c> the mirror of the tree's git directory and <c>GIT_INDEX_FILE</c> the copy of
    /// the tree's index, after one refresh of the copy over the mirror. The refresh is given where it works as the question
    /// is, by the one owner (<see cref="GitOver.Given"/>): the mirror of the git directories and the mirror's work tree by
    /// <c>GIT_WORK_TREE</c> alone, which git ranks above a discovery through the mirror's <c>.git</c> link and above a
    /// <c>core.worktree</c> the tree's configuration names, so neither leads it to the tree.
    /// The mirror holds the tree's files by their inode and the copy, and no pipe: the <c>.gitignore</c> the agent planted
    /// holds nothing git would ever open.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestion_OverAPinnedTree_IsAskedOverTheMirror_WithTheCopiedIndex()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        TestLinks.Fifo(Path.Combine(tree, ".gitignore"));
        var (git, requests) = Scripted(pins);

        await git.RunAsync(tree, ["status", "--porcelain"], cancellationToken: TestContext.Current.CancellationToken);

        var mirror = Path.Combine(gitDirectory, GitMirrors.PlaceName);
        var work = Path.Combine(mirror, "tree");
        var copy = Path.Combine(mirror, "index");
        var mirroredGit = Path.Combine(mirror, "git");

        // The copy's entries listed, to mark what the mirror leaves out - the pipe - as unexamined (GitMirrors.Unmet: this
        // runner's git lists none, so none is marked); then the refresh, once, over the mirror's work tree, with the copy
        // named and given where it works as the question is; not a question, it may write.
        Assert.Equal(3, requests.Count);
        Assert.Equal(["-c", "core.ignoreStat=false", "ls-files", "-z", "-t"], requests[0].Arguments);
        Assert.Equal(copy, requests[0].Environment!["GIT_INDEX_FILE"]);
        Assert.Equal(work, requests[1].WorkingDirectory);
        Assert.Equal(["-c", "core.ignoreStat=false", "update-index", "--no-split-index", "-q", "--refresh"], requests[1].Arguments);
        Assert.Equal(copy, requests[1].Environment!["GIT_INDEX_FILE"]);
        Assert.Equal(work, requests[1].Environment!["GIT_WORK_TREE"]);
        Assert.Equal(mirroredGit, requests[1].Environment!["GIT_DIR"]);
        Assert.Equal(mirroredGit, requests[1].Environment!["GIT_COMMON_DIR"]);

        // The question: over the mirror, the copy named - an index of the tool's own, which every question naming one gives
        // git core.ignoreStat=false for, as RunCoreAsync always has - the tree's own index not, the tree's pinned git
        // directories' mirror given, and no optional lock taken.
        Assert.Equal(work, requests[2].WorkingDirectory);
        Assert.Equal(["-c", "core.ignoreStat=false", "--no-optional-locks", "status", GitOwnSettings.SubmoduleCommits, "--porcelain"], requests[2].Arguments);
        Assert.Equal(copy, requests[2].Environment!["GIT_INDEX_FILE"]);
        Assert.Equal(work, requests[2].Environment!["GIT_WORK_TREE"]);
        Assert.Equal(mirroredGit, requests[2].Environment!["GIT_DIR"]);
        Assert.Equal(mirroredGit, requests[2].Environment!["GIT_COMMON_DIR"]);

        // No housekeeping over a mirror, after the tool's own settings, whatever a configuration says; an object is fetched as
        // it is read where the configuration is the person's.
        Assert.Equal(
            $"'{GitOwnSettings.NoMonitor}' '{GitOwnSettings.NoBareDiscovery}' '{GitOwnSettings.NoRecursion}' 'core.hooksPath=/dev/null' 'gc.auto=0' 'gc.autoDetach=false' 'maintenance.auto=false'",
            requests[2].Environment![GitOwnSettings.ParametersVariable]);
        Assert.False(requests[2].Environment!.ContainsKey(GitOwnSettings.NoLazyFetchVariable));

        // What the mirror holds: the tree's files and its git directory's by their inodes, the mirror's own .git leading to the
        // mirror of the git directory.
        Assert.Equal("a", File.ReadAllText(Path.Combine(work, "a.txt")));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(copy));
        Assert.False(File.Exists(Path.Combine(work, ".gitignore")));
        Assert.Equal(mirroredGit, new FileInfo(Path.Combine(work, GitFile.Name)).LinkTarget);

        using var real = HeldDirectory.Hold(HeldDirectory.SystemNative, gitDirectory, gitDirectory, make: false);
        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, mirroredGit, mirroredGit, make: false);
        Assert.Equal(real.IdentityOf("index"), held.IdentityOf("index"));
    }

    /// <summary>
    /// The copy of the index is refreshed once, where it was made: a question asked again over the tree refreshes nothing
    /// while the tree's index stands as it did, refreshes again where the tree's index changed by its bytes, and not where
    /// git rewrote it with the same bytes.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ACopy_IsRefreshedOnce_AndAgainOnlyWhereTheTreeIndexChanged()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var index = Path.Combine(gitDirectory, "index");
        var (git, requests) = Scripted(pins);
        var token = TestContext.Current.CancellationToken;

        await git.RunAsync(tree, ["status"], cancellationToken: token);
        await git.RunAsync(tree, ["status"], cancellationToken: token);

        Assert.Equal(["update-index", "status", "status"], Verbs(requests));

        // Changed by its bytes: taken again, refreshed again.
        Replaced(index, [9, 9]);
        requests.Clear();
        await git.RunAsync(tree, ["status"], cancellationToken: token);

        Assert.Equal(["update-index", "status"], Verbs(requests));
        Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(Path.Combine(gitDirectory, GitMirrors.PlaceName, "index")));

        // Rewritten with the same bytes: not taken again.
        Replaced(index, [9, 9]);
        requests.Clear();
        await git.RunAsync(tree, ["status"], cancellationToken: token);

        Assert.Equal(["status"], Verbs(requests));
    }

    /// <summary>
    /// A question asked in a directory below a pinned tree is asked in that directory of the mirror, with the mirror of the
    /// tree's git directories given: the pin stands over the whole tree.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestion_BelowAPinnedTree_IsAskedInThatDirectoryOfTheMirror()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        Directory.CreateDirectory(Path.Combine(tree, "src"));
        var (git, requests) = Scripted(pins);

        await git.RunAsync(Path.Combine(tree, "src"), ["status"], cancellationToken: TestContext.Current.CancellationToken);

        var asked = requests[^1];
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree", "src"), asked.WorkingDirectory);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "git"), asked.Environment!["GIT_DIR"]);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree"), asked.Environment!["GIT_WORK_TREE"]);
    }

    /// <summary>
    /// A question asked in a submodule's directory of a pinned tree is asked over the submodule's own mirror: its
    /// <c>.git</c> file, read by the tool through handles, names a git directory strictly inside the tree's pinned modules
    /// directory, which the isolation seals with it, so git is given the mirror of that git directory and of the submodule's
    /// work tree, made in it, and a copy of its index - and the pipe the agent planted as the submodule's <c>.gitignore</c> holds nothing
    /// git opens. Without it git, asked there, finds the submodule by its <c>.git</c> file and reads its work tree itself.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestion_InASubmodulesDirectory_IsAskedOverTheSubmodulesOwnMirror()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var sub = Path.Combine(tree, "sub");
        var modules = Path.Combine(gitDirectory, "modules", "sub");
        Directory.CreateDirectory(sub);
        Directory.CreateDirectory(modules);
        File.WriteAllBytes(Path.Combine(modules, "index"), [4, 5]);
        File.WriteAllText(Path.Combine(sub, ".git"), "gitdir: ../../git/modules/sub\n");
        File.WriteAllText(Path.Combine(sub, "s.txt"), "s");
        TestLinks.Fifo(Path.Combine(sub, ".gitignore"));
        var (git, requests) = Scripted(pins);

        await git.RunAsync(sub, ["status"], cancellationToken: TestContext.Current.CancellationToken);

        var work = Path.Combine(modules, GitMirrors.PlaceName, "tree");
        var copy = Path.Combine(modules, GitMirrors.PlaceName, "index");

        Assert.Equal(["ls-files", "update-index", "status"], Verbs(requests));
        Assert.All(requests, request =>
        {
            Assert.Equal(work, request.WorkingDirectory);
            Assert.Equal(Path.Combine(modules, GitMirrors.PlaceName, "git"), request.Environment!["GIT_DIR"]);
            Assert.Equal(Path.Combine(modules, GitMirrors.PlaceName, "git"), request.Environment!["GIT_COMMON_DIR"]);
            Assert.Equal(work, request.Environment!["GIT_WORK_TREE"]);
            Assert.Equal(copy, request.Environment!["GIT_INDEX_FILE"]);
        });
        Assert.Equal("s", File.ReadAllText(Path.Combine(work, "s.txt")));
        Assert.Equal(new byte[] { 4, 5 }, File.ReadAllBytes(copy));
        Assert.False(File.Exists(Path.Combine(work, ".gitignore")));
    }

    /// <summary>
    /// A question in a directory where a <c>.git</c> the tool neither made nor pinned stands between it and the pinned tree -
    /// a file naming a git directory that is no submodule's or linked worktree's of the tree's, by any spelling that leads
    /// there, a <c>.git</c> that is a link - is refused, said under git, and runs nowhere: it is the work's, and so is where
    /// it leads, its configuration among it. A question in a repository of its own - a git directory of its own, as the
    /// tool makes an orchestrator's agent's below the main checkout - is asked over a mirror of its own, in the place of the
    /// tree's mirror, which the isolation seals: its git directory mirrored there beside the mirror's work tree, whose own
    /// <c>.git</c> leads to it, never the one the work writes; and one in the tree itself over its mirror all the while.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestion_WhereADotGitTheToolNeitherMadeNorPinnedStandsBetween_IsRefused_Said_AndRunNowhere()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        Directory.CreateDirectory(Path.Combine(tree, "own", ".git"));
        Directory.CreateDirectory(Path.Combine(tree, "elsewhere"));
        File.WriteAllText(Path.Combine(tree, "elsewhere", ".git"), $"gitdir: {temp.Combine("other")}\n");
        Directory.CreateDirectory(Path.Combine(tree, "climbing"));
        File.WriteAllText(Path.Combine(tree, "climbing", ".git"), "gitdir: ../../git/modules/../../other\n");
        Directory.CreateDirectory(Path.Combine(tree, "linked"));
        File.CreateSymbolicLink(Path.Combine(tree, "linked", ".git"), Path.Combine(gitDirectory, "modules", "sub"));
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);
        var token = TestContext.Current.CancellationToken;

        foreach (var (directory, why) in new[]
        {
            ("elsewhere", $"a .git file that names '{temp.Combine("other")}', no submodule's or linked worktree's git directory of the tree's"),
            ("climbing", $"a .git file that names '{temp.Combine("other")}', no submodule's or linked worktree's git directory of the tree's"),
            ("linked", "a .git that is a link"),
        })
        {
            var at = Path.Combine(tree, directory);
            var said = $"a .git stands at '{at}' that the tool neither made nor pinned ({why}): it is the work's, and no git of the tool's runs where it leads";

            var answered = await git.RunAsync(at, ["status"], cancellationToken: token);

            Assert.Equal(128, answered.ExitCode);
            Assert.Equal(said, answered.StandardError);
            output.Received(1).Warn("git", said);
        }

        Assert.Empty(requests);

        await git.RunAsync(Path.Combine(tree, "own"), ["status"], cancellationToken: token);

        // Its git directory empty, nothing of it is left out and no index is copied: the question alone, over its mirror.
        var own = NestedPlace(gitDirectory, Path.Combine(tree, "own"));
        var ownWork = Path.Combine(own, "tree");
        var asked = Assert.Single(requests);
        Assert.Equal(ownWork, asked.WorkingDirectory);
        Assert.Equal(["-c", "core.ignoreStat=false", "--no-optional-locks", "status", GitOwnSettings.SubmoduleCommits], asked.Arguments);
        Assert.Equal(Path.Combine(own, "git"), asked.Environment!["GIT_DIR"]);
        Assert.Equal(Path.Combine(own, "git"), asked.Environment!["GIT_COMMON_DIR"]);
        Assert.Equal(ownWork, asked.Environment!["GIT_WORK_TREE"]);
        Assert.Equal(Path.Combine(own, "index"), asked.Environment!["GIT_INDEX_FILE"]);
        Assert.Equal("1", asked.Environment![GitOwnSettings.NoLazyFetchVariable]);
        Assert.True(Directory.Exists(Path.Combine(own, "git")));
        Assert.Equal(Path.Combine(own, "git"), new FileInfo(Path.Combine(ownWork, GitFile.Name)).LinkTarget);

        requests.Clear();
        await git.RunAsync(tree, ["status"], cancellationToken: token);

        Assert.Equal(["ls-files", "update-index", "status"], Verbs(requests));
    }

    /// <summary>
    /// A git directory pinned for two trees - a submodule's named by the <c>.git</c> file of a copy of its directory too - is
    /// mirrored for the first tree asked about alone, in its one place: a question over the second is refused, said, and
    /// runs nowhere, never asked over the first one's files.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AGitDirectoryPinnedForTwoTrees_IsMirroredForTheFirst_AndAQuestionOverTheSecondIsRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var second = temp.Combine("second");
        Directory.CreateDirectory(second);
        pins.Pin(second, gitDirectory, gitDirectory);
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);
        var token = TestContext.Current.CancellationToken;

        await git.RunAsync(tree, ["status"], cancellationToken: token);
        requests.Clear();

        var said = $"'{gitDirectory}' is the git directory of '{tree}' as well as of '{second}', and its mirror is the first's: "
            + $"no git of the tool's is run over '{second}'";
        var answered = await git.RunAsync(second, ["status"], cancellationToken: token);

        Assert.Equal(128, answered.ExitCode);
        Assert.Equal(said, answered.StandardError);
        output.Received(1).Warn("git", said);
        Assert.Empty(requests);
    }

    /// <summary>
    /// A live launch whose work runs without the isolation, this process's or another's, refuses no git of the tool's a place
    /// to start in (<see cref="GitMirrors.InTheWorks"/>): one in the main checkout, one in the agent's own tree and one in a
    /// repository of neither each run as they stand, nothing said - though its work is taken to write every place where
    /// what is sealed is weighed (<see cref="GitDirectoryPins.WorkWrites"/>).
    /// </summary>
    /// <param name="own">Whether the launch is this process's.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGitBesideALaunchWithoutTheIsolation_RunsWhereverItStarts(bool own)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var directories = new[] { temp.Combine("main"), temp.Combine("wt", "agent"), temp.Combine("elsewhere") };

        foreach (var directory in directories)
        {
            Directory.CreateDirectory(directory);
        }

        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        var mine = new GitWorkRecords(harness.FileSystem, new Launching(202, running), file);
        (own ? mine : new GitWorkRecords(harness.FileSystem, new Launching(101, running), file)).Record([], writes: null);
        var pins = new GitDirectoryPins(mine);
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);

        foreach (var directory in directories)
        {
            Assert.Equal(0, (await git.RunAsync(directory, ["status"], cancellationToken: TestContext.Current.CancellationToken)).ExitCode);
            Assert.Equal((WrittenAnswer.Written, true), (pins.Writing(directory), pins.WorkWrites(directory)));
        }

        Assert.Equal(directories, requests.Select(request => request.WorkingDirectory));
        output.DidNotReceiveWithAnyArgs().Warn(null!, null!);
    }

    /// <summary>
    /// Beside a launch whose work runs without the isolation, an isolated one is met as it is alone, where both are one
    /// process's as where each is its own's: no git of the tool's starts in a place its work writes that no pinned tree covers
    /// (<see cref="GitMirrors.InTheWorks"/>), and one in the main checkout, in the agent's own tree and in a repository of
    /// neither is refused by it nowhere.
    /// </summary>
    /// <param name="together">Whether both launches are one process's.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIsolatedLaunchBesideOneWithoutTheIsolation_RefusesWhatItDoesAlone(bool together)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        // Each place as a launch names it: whole, every link on the way followed.
        string Real(string directory) => Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Directory.CreateDirectory(directory).FullName));

        var main = Real(temp.Combine("main"));
        var common = Real(temp.Combine("main", ".git"));
        var tree = Real(temp.Combine("wt", "agent"));
        var gitDirectory = Real(temp.Combine("main", ".git", "worktrees", "agent"));
        var work = Real(temp.Combine("work"));
        var elsewhere = Real(temp.Combine("elsewhere"));
        var made = Path.Combine(work, "made");
        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202, 303 };
        var isolated = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var beside = together ? isolated : new GitWorkRecords(harness.FileSystem, new Launching(303, running), file);
        var pins = new GitDirectoryPins(new GitWorkRecords(harness.FileSystem, new Launching(202, running), file));

        isolated.Record([common], [tree, work], [new GitWorkPin(tree, gitDirectory, common, WritesGit: false, [], [tree, work])]);

        string?[] Met() => [.. new[] { main, tree, elsewhere, made }.Select(directory => GitMirrors.InTheWorks(pins, directory, ["status"]))];

        string?[] alone =
        [
            null,
            null,
            null,
            $"'git status' is refused in '{made}': '{made}' is at or below '{work}', a place an isolated agent's work writes that no pinned tree "
                + "covers - a repository git finds or is named there is the work's own, which it may make at any time, its configuration and hooks "
                + "the work's to write, and no git of the tool's runs in one",
        ];

        Assert.Equal(alone, Met());
        Assert.False(pins.WorkWrites(elsewhere));

        beside.Record([], writes: null);

        Assert.True(pins.WorkWrites(elsewhere));
        Assert.Equal(alone, Met());
    }

    /// <summary>
    /// A git of the tool's that starts in a place a launch's work writes that no pinned tree covers, or whose own options name
    /// one, is refused, said, and runs nowhere - one that runs the repository's hooks too (<see cref="GitMirrors.InTheWorks"/>,
    /// <see cref="GitDirectoryPins.Writing"/>): a repository there is the work's own - one it may make at any time,
    /// its configuration and hooks its to write. One in a place no launch writes runs as it stands.
    /// </summary>
    [Fact]
    public async Task AGitInAPlaceTheWorkWritesThatNoPinnedTreeCovers_IsRefused_AndRunsNowhere()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var gitDirectory = temp.Combine("git");
        var work = temp.Combine("work");
        var made = Path.Combine(work, "made");
        var free = temp.Combine("free");

        foreach (var directory in new[] { tree, gitDirectory, made, free })
        {
            Directory.CreateDirectory(directory);
        }

        var pins = new GitDirectoryPins();
        pins.Pin(tree, gitDirectory, gitDirectory, written: [tree, work]);
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);
        var token = TestContext.Current.CancellationToken;

        foreach (var (directory, arguments, place) in new (string, string[], string)[]
        {
            (made, ["status"], made),
            (work, ["rev-parse", "--git-dir"], work),
            (free, ["--git-dir=" + Path.Combine(made, ".git"), "log"], Path.Combine(made, ".git")),
            (free, ["-C", made, "status"], made),
        })
        {
            var said = $"'git {string.Join(' ', arguments)}' is refused in '{directory}': '{place}' is at or below '{work}', a place an "
                + "isolated agent's work writes that no pinned tree covers - a repository git finds or is named there is the work's "
                + "own, which it may make at any time, its configuration and hooks the work's to write, and no git of the tool's runs "
                + "in one";

            var answered = await git.RunAsync(directory, arguments, cancellationToken: token);

            Assert.Equal(128, answered.ExitCode);
            Assert.Equal(said, answered.StandardError);
            output.Received(1).Warn("git", said);
        }

        var hooked = await git.RunWithHooksAsync(made, ["commit", "-m", "x"], TimeSpan.FromMinutes(1), isolation: null, values: null, token);

        Assert.Equal(
            (128, $"'git commit -m x' is refused in '{made}': '{made}' is at or below '{work}', a place an isolated agent's work writes "
                + "that no pinned tree covers - a repository git finds or is named there is the work's own, which it may make at any time, "
                + "its configuration and hooks the work's to write, and no git of the tool's runs in one"),
            (hooked.ExitCode, hooked.StandardError));
        Assert.Empty(requests);

        await git.RunAsync(free, ["status"], cancellationToken: token);

        Assert.Equal([free], requests.Select(request => request.WorkingDirectory).ToArray());
    }

    /// <summary>
    /// A git of the tool's whose own options name where it works - <c>--git-dir</c>, <c>--work-tree</c>, <c>-C</c>, in each
    /// form - which outrank what the mirror gives git, is refused, said, and runs nowhere where it starts in a pinned tree or
    /// names a pinned tree or git directory, however it spells it; one that names a submodule's repository strictly inside the
    /// pinned modules directory - which the isolation seals - runs as it stands, as one that names only places no pin reaches
    /// does; and the tool's question of a repository's commits and stash, which names it so, is refused of a repository of
    /// its own below the tree, whose git directory the work writes, before any git runs.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AGitThatNamesWhereItWorks_IsRefusedWhereItMeetsAPinnedTree_ButOfASealedSubmodulesRepository()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var module = Path.Combine(gitDirectory, "modules", "m");
        var outside = temp.Combine("outside");
        var own = Path.Combine(tree, "own", ".git");
        Directory.CreateDirectory(module);
        Directory.CreateDirectory(outside);
        Directory.CreateDirectory(own);
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);
        var token = TestContext.Current.CancellationToken;

        foreach (var (directory, arguments, option, place) in new (string, string[], string, string)[]
        {
            (tree, ["--git-dir=" + gitDirectory, "ls-files"], "--git-dir", gitDirectory),
            (outside, ["--git-dir", gitDirectory, "unpack-file", "abc"], "--git-dir", gitDirectory),
            (outside, ["-c", "a.b=c", "--work-tree=../tree/src", "--git-dir=" + module, "ls-files"], "--work-tree", Path.Combine(tree, "src")),
            (outside, ["-C", "../tree", "ls-files"], "-C", tree),
            (outside, ["-C..", "-C", "", "--git-dir=x.git", "-C", "git", "rev-parse"], "-C", gitDirectory),
            (outside, ["-C", "..", "--git-dir=git", "rev-parse"], "--git-dir", gitDirectory),
            (tree, ["--git-dir=" + Path.Combine(outside, "r.git"), "rev-parse", "HEAD"], "--git-dir", Path.Combine(outside, "r.git")),
            (outside, ["--git-dir=" + Path.Combine(gitDirectory, "modules"), "rev-parse"], "--git-dir", Path.Combine(gitDirectory, "modules")),
        })
        {
            var said = $"'git {string.Join(' ', arguments)}' is refused in '{directory}': its own option '{option}' names '{place}', and a git so "
                + "told opens a tree an isolated agent works over, or a git directory of one, as it stands, never over the mirror the tool asks "
                + "git over there - a git of the tool's names no repository, work tree or directory of such a tree itself, but a submodule's "
                + "repository the isolation seals";

            var answered = await git.RunAsync(directory, arguments, cancellationToken: token);

            Assert.Equal(128, answered.ExitCode);
            Assert.Equal(said, answered.StandardError);
            output.Received(1).Warn("git", said);
        }

        Assert.Empty(requests);

        await git.RunAsync(module, ["--git-dir=" + module, "--work-tree=" + module, "rev-parse", "--verify", "--quiet", "refs/stash"], cancellationToken: token);
        await git.RunAsync(outside, ["--git-dir=" + Path.Combine(outside, "r.git"), "-C", ".", "rev-parse"], cancellationToken: token);

        Assert.Equal([module, outside], requests.Select(request => request.WorkingDirectory).ToArray());

        var stash = await Assert.ThrowsAsync<HarnessException>(() => git.HasStashAsync(own, token));
        var commits = await Assert.ThrowsAsync<HarnessException>(() => git.CountRepositoryCommitsAsync(own, ["HEAD"], token));

        Assert.Contains($"its own option '--git-dir' names '{own}'", stash.Message, StringComparison.Ordinal);
        Assert.Contains($"its own option '--git-dir' names '{own}'", commits.Message, StringComparison.Ordinal);
        Assert.Equal(2, requests.Count);
    }

    /// <summary>
    /// A git of the tool's that runs the repository's hooks, which runs over the tree itself, runs where trees are pinned only
    /// as a commit or a push in the root of a tree a launch pinned, naming no place by its own options - refused, said, and
    /// run nowhere below that root, as any other verb, or naming a place, on every system - and as it always did where no
    /// pinned tree is met.
    /// </summary>
    [Fact]
    public async Task AHookedGit_RunsAsACommitOrAPushInAPinnedTreesRoot_AndIsRefusedAnywhereElseItMeetsOne()
    {
        using var temp = new TempDirectory();
        var (tree, _, pins) = Pinned(temp);
        var below = Path.Combine(tree, "own");
        var outside = temp.Combine("outside");
        Directory.CreateDirectory(Path.Combine(below, ".git"));
        Directory.CreateDirectory(outside);
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);
        var token = TestContext.Current.CancellationToken;
        var limit = TimeSpan.FromMinutes(1);

        foreach (var (directory, arguments) in new (string, string[])[]
        {
            (below, ["commit", "-m", "x"]),
            (tree, ["merge", "x"]),
            (tree, ["-C", "own", "push"]),
            (outside, ["--git-dir=" + Path.Combine(tree, ".git"), "commit"]),
        })
        {
            var said = $"'git {string.Join(' ', arguments)}' is refused in '{directory}': a git of the tool's that runs the repository's hooks "
                + "runs over the tree itself, never over a mirror, and so only as a commit or a push in the root of a tree a launch "
                + "pinned, naming no place by its own options - never below one, in a submodule's, a linked worktree's or a "
                + "repository of its own's directory, whose configuration and hooks may be the work's";

            var answered = await git.RunWithHooksAsync(directory, arguments, limit, isolation: null, values: null, token);

            Assert.Equal(128, answered.ExitCode);
            Assert.Equal(said, answered.StandardError);
            output.Received(1).Warn("git", said);
        }

        Assert.Empty(requests);

        await git.RunWithHooksAsync(tree, ["commit", "-m", "x"], limit, isolation: null, values: null, token);
        await git.RunWithHooksAsync(tree, ["push", "origin"], limit, isolation: null, values: null, token);
        await git.RunWithHooksAsync(outside, ["merge", "x"], limit, isolation: null, values: null, token);

        Assert.Equal(["commit", "push", "merge"], Verbs(requests));
    }

    /// <summary>
    /// A git of the tool's whose verb is in none of the three classes its owner lists (<see cref="AgentPolicy"/>) is refused
    /// over a pinned tree - in its root and in a directory below it - said under git, and runs nowhere; a verb that reads the
    /// git directory alone runs over the mirror, as a writer does, and one of no class as it always did where no tree is
    /// pinned.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AVerbOfNoClass_OverAPinnedTree_IsRefused_Said_AndRunNowhere()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var elsewhere = temp.Combine("elsewhere");
        Directory.CreateDirectory(Path.Combine(tree, "src"));
        Directory.CreateDirectory(elsewhere);
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);
        var token = TestContext.Current.CancellationToken;

        foreach (var directory in new[] { tree, Path.Combine(tree, "src") })
        {
            var said = $"'git -c x.y=z whatchanged -p' is refused in '{directory}', a tree an isolated agent works over: its verb is "
                + "none that the tool has classed by what it opens - a question, one that opens no name of the work tree, or one "
                + "that writes it - and a git of the tool's meets such a tree by a classed verb alone";

            var answered = await git.RunAsync(directory, ["-c", "x.y=z", "whatchanged", "-p"], cancellationToken: token);

            Assert.Equal(128, answered.ExitCode);
            Assert.Equal(said, answered.StandardError);
            output.Received(1).Warn("git", said);
        }

        Assert.Empty(requests);

        await git.RunAsync(tree, ["rev-parse", "HEAD"], cancellationToken: token);
        await git.RunAsync(tree, ["checkout", "--detach"], cancellationToken: token);
        await git.RunAsync(elsewhere, ["whatchanged"], cancellationToken: token);

        Assert.Equal(["rev-parse", "checkout", "whatchanged"], Verbs(requests));
        Assert.Contains("--no-optional-locks", requests[0].Arguments);
        Assert.DoesNotContain("--no-optional-locks", requests[1].Arguments);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree"), requests[0].WorkingDirectory);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "git"), requests[0].Environment!["GIT_DIR"]);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree"), requests[1].WorkingDirectory);
        Assert.Equal(elsewhere, requests[2].WorkingDirectory);
    }

    /// <summary>
    /// An init below a pinned tree never runs in the tree, which the work could write: it runs in the mirror, which the
    /// isolation seals, with no git directory given - which it would take for the one it makes - and the repository it made
    /// is carried into the tree by the way back, its git directory's files by git's own lock protocol, so one whose lock a git
    /// of the work's took meanwhile is not carried, its lock left as it was, and said; over the real git, the repository made
    /// is the tree's own there. Where the repository it makes would be anywhere but below the tree's root - the root, whose
    /// git directory it would make again; a place outside the tree, or named from the root of the file system; a place at or
    /// below a git directory, which the way back would carry a repository into; a git directory made elsewhere; a template, read from a place the work could have written; a word of none of these - it is refused,
    /// naming the place, and runs nowhere. So on every system: where no open waits, as on Windows, the mirror's work tree is
    /// made anew for the init, holding the directories on the way to it, and an init where a repository stands already - one
    /// that mirror does not hold - is refused; where the work tree is mirrored, it makes that one again.
    /// </summary>
    [Fact]
    public async Task AnInit_BelowAPinnedTree_IsMadeInTheMirror_AndCarriedIntoTheTreeByGitsLocks_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var made = Directory.CreateDirectory(Path.Combine(tree, "made")).FullName;
        var held = Directory.CreateDirectory(Path.Combine(tree, "held")).FullName;
        var free = Directory.CreateDirectory(Path.Combine(tree, "free")).FullName;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Gated(harness.ProcessRunner, "init", entered, gate.Task);
        var output = Substitute.For<IHarnessOutput>();
        var client = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        // Under way in the mirror, the init waits while a git of the work's takes the lock of the HEAD it writes, in the tree.
        var holding = client.RunAsync(held, ["init", "--quiet", "--template="], cancellationToken: token);

        Assert.Same(entered.Task, await Task.WhenAny(entered.Task, holding));

        Directory.CreateDirectory(Path.Combine(held, ".git"));
        File.WriteAllText(Path.Combine(held, ".git", "HEAD.lock"), "the work's\n");
        gate.SetResult();

        Assert.Equal(0, (await holding).ExitCode);
        Assert.Equal((false, true, "the work's\n"), (File.Exists(Path.Combine(held, ".git", "HEAD")), File.Exists(Path.Combine(held, ".git", "config")), File.ReadAllText(Path.Combine(held, ".git", "HEAD.lock"))));
        output.Received(1).Warn(
            "git",
            $"'held/.git/HEAD' of '{tree}' is left as it is, not as git left it over the mirror: 'HEAD.lock' is there: a git of the "
                + "work's holds the lock, or the work put something in its place, and git's own protocol carries nothing over it");

        var answered = await client.RunAsync(made, ["init", "--quiet"], cancellationToken: token);
        var asked = runner.Asked.Last();
        var own = await harness.GitClient.RunAsync(made, ["rev-parse", "--absolute-git-dir"], cancellationToken: token);

        Assert.Equal(0, answered.ExitCode);
        Assert.Equal((Path.Combine(git, GitMirrors.PlaceName, "tree", "made"), (string?)null, (string?)null), (asked.Directory, asked.GitDirectory, asked.WorkTree));
        Assert.Equal(Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Path.Combine(made, ".git"))), harness.FileSystem.ResolveLinks(Path.GetFullPath(own.StandardOutput.Trim())));

        foreach (var (arguments, why) in new (string[], string)[]
        {
            (["init"], $"'{tree}' is the tree's root, whose git directory it would make again"),
            (["init", "../.."], $"'{Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(free, "../..")))}' is outside the tree"),
            (["init", "/elsewhere"], "'/elsewhere' names it from the root of the file system, where no mirror stands in for the tree"),
            (["init", "--separate-git-dir=elsewhere"], "--separate-git-dir would make its git directory outside the mirror"),
            (["init", "--template", "t"], "--template names 't', a place the work could have written, whose files it would copy"),
            (["init", "--bogus"], "'--bogus' is no option of git init the tool knows"),
            (["init", "a", "b"], "'b' is a second place to make it"),
            (["init", "--bare", "../.git/modules/m"], $"'{Path.Combine(tree, ".git", "modules", "m")}' is inside the git directory '{Path.Combine(tree, ".git")}', which it would make a repository in"),
        })
        {
            var at = arguments.Length == 1 ? tree : free;
            var said = $"'git {string.Join(' ', arguments)}' is refused in '{at}', a tree an isolated agent works over: a repository is "
                + $"made there in the tree's mirror, which the isolation seals, and carried into the tree, and {why}";

            var refused = await client.RunAsync(at, arguments, cancellationToken: token);

            Assert.Equal((128, said), (refused.ExitCode, refused.StandardError));
            output.Received(1).Warn("git", said);
        }

        Assert.Equal(2, runner.Verbs.Count(verb => verb == "init"));
        Assert.False(Directory.Exists(Path.Combine(free, ".git")), free);

        // Where a repository stands already: made again over the mirror of the work tree, which holds it; refused where no
        // work tree is mirrored, as the mirror holds none to make again.
        var again = await client.RunAsync(free, ["init", "--quiet", "../made"], cancellationToken: token);

        if (HeldDirectory.SystemNative.WaitsOnOpens)
        {
            Assert.Equal(0, again.ExitCode);
            Assert.Equal(3, runner.Verbs.Count(verb => verb == "init"));
        }
        else
        {
            var said = $"'git init --quiet ../made' is refused in '{free}', a tree an isolated agent works over: a repository is made there in "
                + $"the tree's mirror, which the isolation seals, and carried into the tree, and '{made}' holds a repository already, which no "
                + "mirror holds where no open waits, so none is made there again";

            Assert.Equal((128, said), (again.ExitCode, again.StandardError));
            Assert.Equal(2, runner.Verbs.Count(verb => verb == "init"));
        }

        // What an earlier init made is no part of the next: the repository moved aside in the tree, an init there makes it
        // whole again, never over what the mirror held of the first.
        Directory.Move(Path.Combine(made, ".git"), Path.Combine(made, "moved"));

        Assert.Equal(0, (await client.RunAsync(made, ["init", "--quiet"], cancellationToken: token)).ExitCode);
        Assert.True(File.Exists(Path.Combine(made, ".git", "HEAD")));
    }

    /// <summary>
    /// An init whose way from the tree's root to where it makes the repository holds a link - one the work made, leading
    /// into the tree's git directory - is refused, said, and runs nowhere, on every system: the way is walked by handles
    /// held from the root as the system has it, never by its names alone, so no link sends an init into a git directory or
    /// out of the tree; one asked through the link from where it leads, by names that say nothing of it, among them.
    /// </summary>
    [Fact]
    public async Task AnInit_WhoseWayHoldsALink_IsRefused_AndRunsNowhere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var modules = Directory.CreateDirectory(Path.Combine(git, "modules")).FullName;
        var linked = Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree)), "agents");
        TestLinks.DirectoryLink(linked, modules);
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var output = Substitute.For<IHarnessOutput>();
        var client = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        foreach (var (at, arguments, target) in new (string, string[], string)[]
        {
            (tree, ["init", "--quiet", "agents/m"], Path.Combine(linked, "m")),
            (tree, ["init", "--quiet", "agents"], linked),
        })
        {
            var said = $"'git {string.Join(' ', arguments)}' is refused in '{at}', a tree an isolated agent works over: a repository is made there "
                + $"in the tree's mirror, which the isolation seals, and carried into the tree, and '{linked}', on the way to '{target}', is a link, "
                + "which git would follow wherever it leads - into a git directory, or out of the tree";

            var refused = await client.RunAsync(at, arguments, cancellationToken: token);

            Assert.Equal((128, said), (refused.ExitCode, refused.StandardError));
            output.Received(1).Warn("git", said);
        }

        Assert.DoesNotContain("init", runner.Verbs);
        Assert.Empty(Directory.EnumerateFileSystemEntries(modules));
    }

    /// <summary>
    /// An init whose way from the tree's root the harness could not hold - the root itself refused by the disk - is no
    /// refusal of git's over the mirror (128): a file failure the harness met, ending the question in its own code, naming
    /// where the repository would be made, and git never run.
    /// </summary>
    [Fact]
    public async Task AnInit_WhoseWayTheHarnessCouldNotHold_EndsInTheCodeOfAFileFailure_AndRunsNowhere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var client = new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(new RootUnheld(harness.FileSystem, tree), WindowsDouble.Disks()));
        var target = Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree)), "agents", "m");

        var raised = await Assert.ThrowsAsync<HarnessException>(() => client.RunAsync(tree, ["init", "--quiet", "agents/m"], cancellationToken: token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"the way to '{target}', where git would make a repository in the tree's mirror, could not be held from the tree's root: the device is not ready."),
            (raised.ExitCode, raised.Message));
        Assert.DoesNotContain("init", runner.Verbs);
        Assert.False(Directory.Exists(Path.Combine(tree, "agents")));
    }

    /// <summary>
    /// Where no open waits, as on Windows, an init is made in the mirror's work tree made anew for it, holding the directories
    /// on the way to where it is asked that the tree holds as directories of its own outside every hidden place: one asked in
    /// a hidden place is refused, said, and runs nowhere, as the mirror holds no way to it.
    /// </summary>
    [Fact]
    public async Task AnInit_WhereNoOpenWaits_IsRefusedWhereTheWayToItHoldsAHiddenPlace_OverTheRealGit()
    {
        Assert.SkipUnless(!HeldDirectory.SystemNative.WaitsOnOpens, "Where an open can wait the work tree is mirrored whole, a hidden place left out of it.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var secret = Directory.CreateDirectory(Path.Combine(tree, "secret")).FullName;
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, hidden: [new IsolatedPath(secret, Directory: true)]);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var output = Substitute.For<IHarnessOutput>();
        var client = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var said = $"'git init --quiet x' is refused in '{secret}', a tree an isolated agent works over: a repository is made there in the "
            + "tree's mirror, and the way to it holds a link, a hidden place or what is no directory, which the mirror holds none of";

        var refused = await client.RunAsync(secret, ["init", "--quiet", "x"], cancellationToken: token);

        Assert.Equal((128, said), (refused.ExitCode, refused.StandardError));
        output.Received(1).Warn("git", said);
        Assert.Empty(runner.Verbs);
        Assert.False(Directory.Exists(Path.Combine(secret, "x")));
    }

    /// <summary>
    /// The person's configuration of a git directory the isolation seals, its conditional includes on the git directory of
    /// every shape, reads over the mirror as it reads where it stands, over the real git: every key of the repository's own
    /// scope that <c>git config --list --show-origin --show-scope</c> lists, its value and the file it is read from the same
    /// - an include's own key aside, which the tool writes naming its copy, with no condition where the condition matches,
    /// and leaves out where it does not - each file a condition lets in read, an exact git directory, a directory above it, a
    /// name at any depth and one folded among them, and none it keeps out, the configuration's own directory and one that
    /// names no git directory; the includes on the branch and on a remote's address, which git weighs over the mirror as it
    /// does where it stands, read alike; and a file included that includes on an exact git directory in turn, read alike -
    /// the tool's copy of it weighs its condition against the git directory itself, where the file as it stands would be
    /// weighed against the mirror's.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AConfigurationsConditionsOnTheGitDirectory_ReadOverTheMirrorAsWhereItStands_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var branch = (await harness.GitClient.RunAsync(tree, ["branch", "--show-current"], cancellationToken: token)).StandardOutput.Trim();
        await harness.RunGitAsync(tree, ["remote", "add", "origin", "https://example.com/r.git"], token);
        var conditions = new (string Condition, string Name)[]
        {
            ($"gitdir:{git}", "exact"), ($"gitdir:{tree}/", "above"), ("gitdir:.git", "anydepth"), ($"gitdir/i:{git.ToUpperInvariant()}", "folded"),
            ("gitdir:./", "own"), ($"gitdir:{git}x", "never"), ($"onbranch:{branch}", "branch"), ("hasconfig:remote.*.url:https://example.com/**", "remote"),
        };
        var text = new StringBuilder();

        foreach (var (condition, name) in conditions)
        {
            var file = Path.Combine(elsewhere.Path, name + ".inc");
            File.WriteAllText(file, $"[test]\n\t{name} = 1\n");
            text.Append($"[includeIf \"{condition}\"]\n\tpath = {file}\n");
        }

        // A file included whole that includes on the exact git directory in turn, from its own directory.
        File.WriteAllText(Path.Combine(elsewhere.Path, "nest.inc"), $"[test]\n\tnest = 1\n[includeIf \"gitdir:{git}\"]\n\tpath = nested.inc\n");
        File.WriteAllText(Path.Combine(elsewhere.Path, "nested.inc"), "[test]\n\tnested = 1\n");
        text.Append($"[include]\n\tpath = {Path.Combine(elsewhere.Path, "nest.inc")}\n");
        File.AppendAllText(Path.Combine(git, "config"), text.ToString());
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [tree]);
        var client = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        string[] arguments = ["config", "--list", "--show-origin", "--show-scope"];

        var real = Local((await harness.GitClient.RunAsync(tree, arguments, cancellationToken: token)).StandardOutput);
        var mirrored = Local((await client.RunAsync(tree, arguments, cancellationToken: token)).StandardOutput);

        Assert.Equal(real, mirrored);
        Assert.Equal(
            [
                $"file:{Path.Combine(elsewhere.Path, "above.inc")}\ttest.above=1", $"file:{Path.Combine(elsewhere.Path, "anydepth.inc")}\ttest.anydepth=1",
                $"file:{Path.Combine(elsewhere.Path, "branch.inc")}\ttest.branch=1", $"file:{Path.Combine(elsewhere.Path, "exact.inc")}\ttest.exact=1",
                $"file:{Path.Combine(elsewhere.Path, "folded.inc")}\ttest.folded=1", $"file:{Path.Combine(elsewhere.Path, "nest.inc")}\ttest.nest=1",
                $"file:{Path.Combine(elsewhere.Path, "nested.inc")}\ttest.nested=1", $"file:{Path.Combine(elsewhere.Path, "remote.inc")}\ttest.remote=1",
            ],
            real.Where(line => line.Contains("\ttest.", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray());

        // Each key of the repository's own scope, the file it is read from - whole from the tree where git names it from
        // there - and its value, as listed, and no include's own.
        string[] Local(string listing)
            =>
            [
                .. listing.Split('\n')
                    .Select(line => line.Split('\t'))
                    .Where(parts => parts.Length == 3 && parts[0] == "local" && parts[1].StartsWith("file:", StringComparison.Ordinal))
                    .Where(parts => !parts[2].StartsWith("include.", StringComparison.Ordinal) && !parts[2].StartsWith("includeif.", StringComparison.Ordinal))
                    .Select(parts => $"file:{Path.GetFullPath(parts[1]["file:".Length..], tree)}\t{parts[2]}"),
            ];
    }

    /// <summary>
    /// The includes of the person's configuration of a git directory the isolation seals are followed over the mirror as
    /// deep as git follows them where it stands, over the real git: a chain of ten read alike; where the eleventh is there,
    /// git refuses the configuration over the mirror as where it stands, naming the same file - the tool leaves the tenth's
    /// include of it naming it, having read nothing of it, and adds no bound of its own; and where the eleventh is not there,
    /// git passes it in silence in both, and every key reads alike.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AConfigurationsIncludes_AreFollowedOverTheMirrorAsDeepAsGitFollowsThem_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");

        for (var at = 1; at <= 10; at++)
        {
            File.WriteAllText(Path.Combine(elsewhere.Path, $"{at}.inc"), $"[test]\n\tat{at} = 1\n[include]\n\tpath = {at + 1}.inc\n");
        }

        File.AppendAllText(Path.Combine(git, "config"), $"[include]\n\tpath = {Path.Combine(elsewhere.Path, "1.inc")}\n");
        File.WriteAllText(Path.Combine(elsewhere.Path, "11.inc"), "[test]\n\tat11 = 1\n");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [tree]);
        var client = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        string[] arguments = ["config", "--list", "--show-scope"];

        var real = await harness.GitClient.RunAsync(tree, arguments, cancellationToken: token);
        var mirrored = await client.RunAsync(tree, arguments, cancellationToken: token);

        Assert.Equal(
            (128, $"fatal: exceeded maximum include depth (10) while including\n\t{Path.Combine(elsewhere.Path, "11.inc")}"),
            (real.ExitCode, string.Join('\n', real.StandardError.Split('\n').Take(2))));
        Assert.Equal((real.ExitCode, string.Join('\n', real.StandardError.Split('\n').Take(2))), (mirrored.ExitCode, string.Join('\n', mirrored.StandardError.Split('\n').Take(2))));

        File.Delete(Path.Combine(elsewhere.Path, "11.inc"));

        real = await harness.GitClient.RunAsync(tree, arguments, cancellationToken: token);
        mirrored = await client.RunAsync(tree, arguments, cancellationToken: token);

        Assert.True(real.Succeeded, real.StandardError);
        Assert.Equal(
            [.. Enumerable.Range(1, 10).Select(at => $"local\ttest.at{at}=1")],
            real.OutputLines.Where(line => line.StartsWith("local\ttest.", StringComparison.Ordinal)).ToArray());
        Assert.Equal(Local(real), Local(mirrored));

        // Each key of the repository's own scope and its value, as listed, and no include's own.
        static string[] Local(GitCommandResult listed)
            => [.. listed.OutputLines.Where(line => line.StartsWith("local\t", StringComparison.Ordinal) && !line.StartsWith("local\tinclude", StringComparison.Ordinal))];
    }

    /// <summary>
    /// A question that names its own index - a listing of what the tree holds as at a commit, which builds one of the
    /// tool's - answers a tracked entry the mirror leaves out as that index holds it, never as changed, over the real git:
    /// what the mirror leaves out is marked in the index git reads, not only in the mirror's copy, so the pipe the work put at
    /// a tracked file is answered held as at the commit, and said left out.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestionThatNamesItsOwnIndex_AnswersAnEntryTheMirrorLeavesOutAsThatIndexHoldsIt_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "b");
        await harness.RunGitAsync(tree, ["add", "-A"], token);
        await harness.RunGitAsync(tree, ["commit", "-q", "-m", "b"], token);
        var head = Assert.Single((await harness.RunGitAsync(tree, ["rev-parse", "HEAD"], token)).OutputLines);
        File.Delete(Path.Combine(tree, "b.txt"));
        TestLinks.Fifo(Path.Combine(tree, "b.txt"));
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var client = new GitClient(harness.ProcessRunner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        var held = await client.ListHeldAsAtAsync(tree, head, ["a.txt", "b.txt"], token);

        Assert.Equal(["a.txt", "b.txt"], held.Order(StringComparer.Ordinal).ToArray());
        output.Received(1).Warn(
            "git",
            $"git's answers over the mirror of '{tree}' say nothing of what stands at the 1 entry(ies) the mirror leaves out: git answers each as the "
            + "tree's index holds it, never as gone, and one the index does not hold not at all - 'b.txt' (a pipe, a socket or a device, which an "
            + "open would wait on or that would act as it is opened)");
    }

    /// <summary>
    /// A merge of a file of a pinned tree never hands git the file's own path, over the real git: the tool reads it into the
    /// question's scratch as itself, so a pipe the work put there is refused before anything opens it - the merge answered as
    /// one git could not store - told by what opens nothing of it; the file a regular one again, it merges, and the merged
    /// blob git wrote over the mirror is carried into the repository, where it is read.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AMergeOfAFileOfAPinnedTree_ReadsItAsItself_NeverOpeningAPipeThere_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [tree]);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var client = new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var names = new GitMergeNames("ours", "both", "theirs");
        var file = Path.Combine(tree, "m.txt");
        var witness = TestLinks.Witnessed(file);
        GitTextMerge merged;
        int opened;

        try
        {
            merged = await client.MergeAsync(tree, "m.txt", [new GitContent.Bytes("a\n"u8.ToArray()), new GitContent.File(file), new GitContent.Bytes("a\nb\n"u8.ToArray())], names, token);
        }
        finally
        {
            opened = witness.Release();
        }

        // Opened by nothing: the tool tells the pipe by what opens nothing of it, and git, handed its path, would have opened it.
        Assert.Equal(0, opened);
        Assert.False(merged.IsClean);
        Assert.StartsWith($"Could not read 'm.txt' as git would store it: '{file}' could not be read as a regular file - ", merged.NotStored, StringComparison.Ordinal);

        File.Delete(file);
        File.WriteAllText(file, "a\n");

        var clean = await client.MergeAsync(tree, "m.txt", [new GitContent.Bytes("a\n"u8.ToArray()), new GitContent.File(file), new GitContent.Bytes("a\nb\n"u8.ToArray())], names, token);

        Assert.True(clean.IsClean);
        Assert.Equal("a\nb\n", Encoding.UTF8.GetString(Assert.Single(await client.ReadBlobsAsync(tree, [clean.Blob!], token))!));

        // Each version hashed into the question's own store is asked as a question, which writes nothing of the repository's;
        // the merged blob alone, written into the repository, as a writer, its object carried back.
        var hashed = runner.Commands.Where(one => one.Arguments.Contains("hash-object", StringComparer.Ordinal)).ToArray();
        Assert.Contains(hashed, one => one.OwnObjects);
        Assert.All(hashed, one => Assert.Equal(one.OwnObjects, one.Arguments.Contains("--no-optional-locks", StringComparer.Ordinal)));
        Assert.Single(hashed, one => !one.OwnObjects);
    }

    /// <summary>
    /// A nested repository's index listed by the tree's git over the mirror lists an entry the mirror leaves out as that
    /// index holds it, over the real git - a listing reads the index's entries, never the work tree for them - and the
    /// index, the repository's own (a submodule's is read so), is never written: nothing is marked in it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ANestedRepositorysIndex_ListedOverTheMirror_ListsAnEntryTheMirrorLeavesOut_AndIsNeverWritten_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var inner = Path.Combine(tree, "inner");
        Directory.CreateDirectory(inner);
        await harness.InitializeGitRepositoryAsync(inner, token);
        File.WriteAllText(Path.Combine(inner, "n.txt"), "n");
        File.WriteAllText(Path.Combine(inner, "o.txt"), "o");
        await harness.RunGitAsync(inner, ["add", "-A"], token);
        await harness.RunGitAsync(inner, ["commit", "-q", "-m", "n"], token);
        File.Delete(Path.Combine(inner, "n.txt"));
        TestLinks.Fifo(Path.Combine(inner, "n.txt"));
        var own = Path.Combine(inner, ".git", "index");
        var before = File.ReadAllBytes(own);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var client = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        var listed = await client.ListIndexAsync(tree, token, new NestedRepository(inner, Path.Combine(inner, ".git")));

        Assert.Equal([('H', "README.md"), ('H', "n.txt"), ('H', "o.txt")], listed.Select(entry => (entry.Tag, entry.Name.Text)).ToArray());
        Assert.Equal(before, File.ReadAllBytes(own));
    }

    /// <summary>
    /// The copy of a split index a question reads is refreshed and marked whole, over the real git: where the tree's index
    /// is split, the refresh of the copy - every entry's change time moved by the mirror's links - and the marks of a tracked
    /// entry the mirror leaves out write the copy as one file, never a shared index beside the git directory a question is
    /// given, so the mirror of the git directory holds the tree's one shared index alone, and the question answers - the
    /// refresh alone writing the copy where the mirror leaves nothing out.
    /// </summary>
    /// <param name="leftOut">Whether the mirror leaves an entry out, which is marked before the refresh.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [UnsupportedOSPlatform("windows")]
    public async Task ACopyOfASplitIndex_IsRefreshedAndMarkedWhole_WritingNoSharedIndex_OverTheRealGit(bool leftOut)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");

        for (var at = 0; at < 10; at++)
        {
            File.WriteAllText(Path.Combine(tree, $"f{at}.txt"), $"{at}");
        }

        await harness.RunGitAsync(tree, ["add", "-A"], token);
        await harness.RunGitAsync(tree, ["commit", "-q", "-m", "f"], token);

        // Every write of the index split, and a new shared index at each: what any write of the copy not kept whole shows.
        await harness.RunGitAsync(tree, ["config", "core.splitIndex", "true"], token);
        await harness.RunGitAsync(tree, ["config", "splitIndex.maxPercentChange", "0"], token);
        await harness.RunGitAsync(tree, ["update-index", "--split-index"], token);
        var shared = Assert.Single(Directory.GetFiles(git, "sharedindex.*"));

        // Every file written long before the index: no entry is racily clean, so the refresh updates each entry and writes
        // the copy whatever second the test runs in - a write git makes a split one of, with a new shared index beside
        // GIT_DIR, where --no-split-index is not given (measured, git 2.43: with the files written in the second the index
        // was, the refresh wrote no new shared index either way).
        foreach (var file in Directory.GetFiles(tree))
        {
            File.SetLastWriteTimeUtc(file, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        }

        if (leftOut)
        {
            File.Delete(Path.Combine(tree, "f0.txt"));
            TestLinks.Fifo(Path.Combine(tree, "f0.txt"));
        }

        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var client = new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        var status = await client.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(status.Succeeded, status.StandardError);
        Assert.Empty(status.OutputLines);
        string[] verbs = leftOut ? ["ls-files", "update-index", "update-index", "status"] : ["update-index", "status"];
        Assert.Equal(verbs, runner.Verbs);
        Assert.Equal([Path.GetFileName(shared)], Directory.GetFiles(Path.Combine(git, GitMirrors.PlaceName, "git"), "sharedindex.*").Select(file => Path.GetFileName(file)).ToArray());
        Assert.Equal([shared], Directory.GetFiles(git, "sharedindex.*"));
    }

    /// <summary>
    /// The files of a repository nested in a pinned tree, listed by the tree's git over a copy of its index
    /// (<see cref="NestedRepository"/>), are listed over the mirror: its work tree as the mirror holds it, the copy named,
    /// the mirror of the tree's own git directories - so the pipe the agent planted as its <c>.gitignore</c> holds nothing git
    /// opens.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ANestedRepositorysFiles_ListedInAPinnedTree_AreListedOverTheMirror()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var inner = Path.Combine(tree, "inner");
        Directory.CreateDirectory(Path.Combine(inner, ".git"));
        File.WriteAllText(Path.Combine(inner, "i.txt"), "i");
        TestLinks.Fifo(Path.Combine(inner, ".gitignore"));
        var index = temp.Combine("nested-index");
        File.WriteAllBytes(index, [7]);
        var (git, requests) = Scripted(pins);

        await git.ListTreeFilesAsync(tree, cancellationToken: TestContext.Current.CancellationToken, nested: new NestedRepository(inner, Path.Combine(inner, ".git")) { Index = index });

        var work = Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree");
        var asked = requests[^1];

        Assert.Equal("ls-files", Verbs(requests)[^1]);
        Assert.Equal(work, asked.WorkingDirectory);
        Assert.Equal(Path.Combine(work, "inner"), asked.Environment!["GIT_WORK_TREE"]);
        Assert.Equal(index, asked.Environment!["GIT_INDEX_FILE"]);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "git"), asked.Environment!["GIT_DIR"]);
        Assert.DoesNotContain(asked.Arguments, word => word.StartsWith("core.worktree", StringComparison.Ordinal));
        Assert.Equal("i", File.ReadAllText(Path.Combine(work, "inner", "i.txt")));
        Assert.False(File.Exists(Path.Combine(work, "inner", ".gitignore")));
    }

    /// <summary>
    /// A command that writes the tree runs over the mirror too, synced before it: in the mirror's work tree, given where it
    /// works as every git over a mirror is, with the index of the mirror of the git directory named - the tree's own by its
    /// inode, no copy, so what it stages is the tree's, and what it writes carried back by git's own lock protocol - and no
    /// optional lock refused; and what it wrote in the mirror is carried back to the tree once it has run
    /// (<see cref="TreeMirror.SyncBack"/>): a file it wrote anew is in the tree, one it removed is not.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AWriter_OverAPinnedTree_RunsOverTheMirror_WithTheTreesOwnIndex_AndWhatItWroteIsCarriedBack()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        File.WriteAllText(Path.Combine(tree, "old.txt"), "o");
        var work = Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree");

        // As a checkout writes, in the mirror git is run over.
        var (git, requests) = Scripted(pins, act: request =>
        {
            File.WriteAllText(Path.Combine(request.WorkingDirectory!, "new.txt"), "n");
            File.Delete(Path.Combine(request.WorkingDirectory!, "old.txt"));
        });

        var answered = await git.RunAsync(tree, ["checkout", "--quiet", "--force", "--detach", "abc"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(answered.Succeeded);
        var asked = Assert.Single(requests);
        Assert.Equal(work, asked.WorkingDirectory);
        Assert.Equal(["-c", "core.ignoreStat=false", "checkout", "--quiet", "--force", "--detach", "abc"], asked.Arguments);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "git", "index"), asked.Environment!["GIT_INDEX_FILE"]);
        Assert.Equal(work, asked.Environment!["GIT_WORK_TREE"]);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "git"), asked.Environment!["GIT_DIR"]);
        Assert.Equal("n", File.ReadAllText(Path.Combine(tree, "new.txt")));
        Assert.False(File.Exists(Path.Combine(tree, "old.txt")));
        Assert.Equal("a", File.ReadAllText(Path.Combine(tree, "a.txt")));
    }

    /// <summary>
    /// What a writer did over the mirror that the harness could not carry back - the sync back's journal could not be
    /// written, a directory standing at its name - is no refusal of git's (128): a file failure the harness met in its own
    /// mirror, ending the question in its own code once git ran, naming the tree, and nothing of it carried.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AWritersWorkTheHarnessCouldNotCarryBack_EndsInTheCodeOfAFileFailure_NeverAsGitsRefusal()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var place = Path.Combine(gitDirectory, GitMirrors.PlaceName);

        // As a checkout writes, in the mirror git is run over; and a directory where the journal of its sync back is written.
        var (git, _) = Scripted(pins, act: request =>
        {
            File.WriteAllText(Path.Combine(request.WorkingDirectory!, "new.txt"), "n");
            Directory.CreateDirectory(Path.Combine(place, TreeMirror.Journal));
        });

        var raised = await Assert.ThrowsAsync<HarnessException>(() => git.RunAsync(tree, ["checkout", "--quiet", "--force", "--detach", "abc"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, raised.ExitCode);
        Assert.Equal($"what git wrote over the mirror of '{tree}' could not be carried to it: {ReportText.Sentence(Assert.IsAssignableFrom<IOException>(raised.InnerException).Message)}", raised.Message);
        Assert.False(File.Exists(Path.Combine(tree, "new.txt")));
    }

    /// <summary>
    /// Over a mirror that leaves an entry out - a pipe at a tracked name, which git over the mirror would read as gone -
    /// <c>commit -a</c> runs as <c>add -u</c> given every path of the tree but that one (<see cref="GitMirrors.Staged"/>),
    /// then <c>commit</c> without its <c>-a</c>; the entry is said to stay as it is; and a writer that names the entry is
    /// refused, said, and runs nowhere.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task OverAMirrorThatLeavesOutAnEntry_CommitDashA_RunsAsAddDashUWithoutIt_AndAWriterNamingItIsRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        TestLinks.Fifo(Path.Combine(tree, "p"));
        var place = Path.Combine(gitDirectory, GitMirrors.PlaceName);
        var work = Path.Combine(place, "tree");
        var output = Substitute.For<IHarnessOutput>();
        var mirrors = new GitMirrors(new HarnessFactory().FileSystem, WindowsDouble.Disks());
        var (git, requests) = Scripted(pins, output, mirrors: mirrors);
        var token = TestContext.Current.CancellationToken;

        await git.RunAsync(tree, ["--literal-pathspecs", "commit", "-am", "x"], cancellationToken: token);

        // Let go once its sync back was done, counted: a writer that kept the mirror would fail here at once - the next git
        // would wait on it for ever.
        Assert.Equal(1, mirrors.LetGo(tree));

        Assert.Equal(
            [
                ["-c", "core.ignoreStat=false", "add", "-u", $"--pathspec-from-file={Path.Combine(place, "pathspecs")}", "--pathspec-file-nul"],
                ["-c", "core.ignoreStat=false", "--literal-pathspecs", "commit", "-m", "x"],
            ],
            requests.Select(request => request.Arguments.ToArray()).ToArray());
        Assert.Equal(Encoding.UTF8.GetBytes(":(top)\0:(top,literal,exclude)p\0"), File.ReadAllBytes(Path.Combine(place, "pathspecs")));
        output.Received(1).Warn("git", $"git met none of the 1 entries of '{tree}' its mirror leaves out, which stay as they are: 'p' (a pipe, a socket or a device, which an open would wait on or that would act as it is opened)");

        // Both halves over a copy of the index beside it, gone once the commit is made.
        var staged = Path.Combine(place, "git", "index.dssharness-all");
        Assert.Equal([staged, staged], requests.Select(request => request.Environment!["GIT_INDEX_FILE"]).ToArray());
        Assert.False(File.Exists(staged));

        // Said once for what is left out, however many writers meet it.
        await git.RunAsync(tree, ["--literal-pathspecs", "commit", "-am", "x"], cancellationToken: token);
        Assert.Equal(2, mirrors.LetGo(tree));
        output.Received(1).Warn("git", Arg.Is<string>(line => line.Contains("its mirror leaves out, which stay as they are", StringComparison.Ordinal)));

        requests.Clear();
        var said = "'p', which 'git --literal-pathspecs add -- p' names, is or may hold an entry the mirror of the tree leaves out, which git over it would stage as removed: it is refused";

        var answered = await git.RunAsync(tree, ["--literal-pathspecs", "add", "--", "p"], cancellationToken: token);

        Assert.Equal(128, answered.ExitCode);
        Assert.Equal(said, answered.StandardError);
        output.Received(1).Warn("git", said);
        Assert.Empty(requests);
        Assert.Equal(3, mirrors.LetGo(tree));
    }

    /// <summary>
    /// <c>commit -a</c> over a mirror that leaves an entry out, split in two, stages and commits over a copy of the index, over
    /// the real git: a commit that fails - an empty message - leaves the tree's index as it was, nothing staged, as git's own
    /// <c>commit -a</c> does; one that is made leaves the index as the commit holds it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task CommitDashA_OverAMirrorThatLeavesOut_ThatFails_LeavesTheIndexAsItWas_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "2");
        TestLinks.Fifo(Path.Combine(tree, "p"));
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var staged = new GitClientTests.RecordsScratch(harness.FileSystem, git);
        var client = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, fileSystem: staged, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        var failed = await client.RunAsync(tree, ["commit", "-a", "-m", ""], cancellationToken: token);

        Assert.Equal(1, failed.ExitCode);
        Assert.Empty((await harness.RunGitAsync(tree, ["diff", "--cached", "--name-only"], token)).OutputLines);
        Assert.Equal(["a.txt"], (await harness.RunGitAsync(tree, ["diff", "--name-only"], token)).OutputLines);

        var made = await client.RunAsync(tree, ["commit", "-a", "-m", "x"], cancellationToken: token);

        Assert.True(made.Succeeded, made.StandardError);
        Assert.Equal(["x"], (await harness.RunGitAsync(tree, ["log", "-1", "--format=%s"], token)).OutputLines);
        Assert.Empty((await harness.RunGitAsync(tree, ["diff", "HEAD", "--name-only"], token)).OutputLines);
        // The copy is of the index of the mirror's own git directory, which git over the mirror stages into.
        var mirrored = $"{GitMirrors.PlaceName}/git/";

        Assert.False(File.Exists(Path.Combine(git, GitMirrors.PlaceName, "git", "index.dssharness-all")));

        // The copy made, put in the index's place and removed through the file system, never around it.
        Assert.Superset(
            new HashSet<(string, string)>
            {
                ("DeleteFile", mirrored + "index.dssharness-all"),
                ("FileExists", mirrored + "index"),
                ("CopyFile", mirrored + "index.dssharness-all"),
                ("ReplaceFileAsync", mirrored + "index"),
            },
            staged.Done);
    }

    /// <summary>
    /// <c>commit -a</c> over a mirror that leaves an entry out, its commit made, finishes the commit's index in place whatever
    /// the stop - its put in place handed no stop to end its wait - and one the system refuses, which no wait changes, is
    /// answered in git's place, said, in the tree's names: the commit made, its index not, and how to put it right - which
    /// puts it right. The copy staged into is taken away either way. Red where the put in place can be stopped, or a refused
    /// one passes unsaid, the commit answered as made with the index from before it (GitClient.RunCoreAsync).
    /// </summary>
    /// <param name="refused">Whether the system refuses the put of the commit's index in place.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UnsupportedOSPlatform("windows")]
    public async Task CommitDashA_OverAMirrorThatLeavesOut_FinishesTheCommitsIndexWhateverTheStop_AndSaysOneRefused_OverTheRealGit(bool refused)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "2");
        TestLinks.Fifo(Path.Combine(tree, "p"));
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var putting = new StagedIndexPut(harness.FileSystem, refused);
        var client = new GitClient(harness.ProcessRunner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, fileSystem: putting, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        var made = await client.RunAsync(tree, ["commit", "-a", "-m", "x"], cancellationToken: token);

        Assert.Equal(["x"], (await harness.RunGitAsync(tree, ["log", "-1", "--format=%s"], token)).OutputLines);
        Assert.False(Assert.Single(putting.PutWith).CanBeCanceled);
        Assert.False(File.Exists(Path.Combine(git, "index.dssharness-all")));

        if (!refused)
        {
            Assert.True(made.Succeeded, made.StandardError);
            Assert.Empty((await harness.RunGitAsync(tree, ["diff", "HEAD", "--cached", "--name-only"], token)).OutputLines);

            return;
        }

        var said = $"the commit was made, but its index could not be put in place of '{Path.Combine(git, "index")}': the index is held by a program "
            + $"that keeps it; that index is still the one from before the commit - 'git reset --mixed' in '{tree}' sets it to the commit's, the "
            + "work tree left as it is";
        Assert.Equal((128, said), (made.ExitCode, made.StandardError));
        output.Received(1).Warn("git", said);
        Assert.Equal(["a.txt"], (await harness.RunGitAsync(tree, ["diff", "HEAD", "--cached", "--name-only"], token)).OutputLines);

        // What it says to do puts it right: the index the commit's, the work tree as it was.
        await harness.RunGitAsync(tree, ["reset", "-q", "--mixed"], token);

        Assert.Empty((await harness.RunGitAsync(tree, ["diff", "HEAD", "--cached", "--name-only"], token)).OutputLines);
        Assert.Equal("2", File.ReadAllText(Path.Combine(tree, "a.txt")));
    }

    /// <summary>
    /// <c>commit -a</c> over a mirror that leaves an entry out, the copy of the index it staged into held so it cannot be taken
    /// away: stopped while it runs, it ends as the stop it is - of the caller's own token - carrying the copy it left, in the
    /// tree's names, said after the interruption, and no commit made; not stopped, git refusing the commit - its message
    /// empty - it is answered as git refused it, the copy, never put in place, left said in the tree's names, and the index
    /// as it was. A commit git makes leaves no copy to say: its copy is put in the index's place. Never a failure of the
    /// copy's removal raised in the place of how git ended. Red where the removal's failure takes the stop's or the answer's
    /// place, or what was left is not carried or said (GitClient.RunCoreAsync, StoppedLeavingException).
    /// </summary>
    /// <param name="stopped">Whether the command is stopped while it runs.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [UnsupportedOSPlatform("windows")]
    public async Task CommitDashA_OverAMirror_ItsStagedCopyHeld_EndsAsGitOrTheStopEnded_TheCopyLeftSaid_OverTheRealGit(bool stopped)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        StoppingOnceArmed? stopping = null;
        var harness = new HarnessFactory(processes: runner => stopping = new StoppingOnceArmed(runner, stop));
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "2");
        TestLinks.Fifo(Path.Combine(tree, "p"));
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var held = new StagedCopyHeld(harness.FileSystem, () =>
        {
            if (stopped)
            {
                stopping!.Arm();
            }
        });
        var client = new GitClient(harness.ProcessRunner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, fileSystem: held, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var left = $"'{Path.Combine(git, "index.dssharness-all")}', the copy of the index the commit staged into, could not be removed: the copy is held";

        if (!stopped)
        {
            var refused = await client.RunAsync(tree, ["commit", "-a", "-m", ""], cancellationToken: stop.Token);

            // Git's own refusal answered, never the removal's failure in its place.
            Assert.Equal(1, refused.ExitCode);
            Assert.Contains("Aborting commit due to empty commit message.", refused.StandardError, StringComparison.Ordinal);
            Assert.DoesNotContain("could not be removed", refused.StandardError, StringComparison.Ordinal);
            output.Received(1).Warn("git", left);
            Assert.Equal(["a"], (await harness.RunGitAsync(tree, ["log", "-1", "--format=%s"], token)).OutputLines);
            Assert.Empty((await harness.RunGitAsync(tree, ["diff", "HEAD", "--cached", "--name-only"], token)).OutputLines);
            Assert.Equal("2", File.ReadAllText(Path.Combine(tree, "a.txt")));

            return;
        }

        var leaving = await Assert.ThrowsAsync<StoppedLeavingException>(() => client.RunAsync(tree, ["commit", "-a", "-m", "x"], cancellationToken: stop.Token));

        Assert.Equal(left, leaving.Left);
        Assert.Equal(stop.Token, leaving.CancellationToken);
        Assert.Equal($"Interrupted before completion. Then, met beside it: {left}.", KnownCauses.Meaning(leaving).Message);
        Assert.Equal(["a"], (await harness.RunGitAsync(tree, ["log", "-1", "--format=%s"], token)).OutputLines);
    }

    /// <summary>
    /// One git over a mirror at a time with its sync, over the real git, the order forced by the test's own seams and never
    /// by a time: a writer holds the mirror from its sync to its sync back, so a question that arrives meanwhile waits - told
    /// by the mirror's own seam (<see cref="GitMirrors.Waiting"/>) before it waits - and neither syncs nor runs git until the
    /// writer let it go, counted (<see cref="GitMirrors.LetGo"/>); then it is asked over the copy of the index the writer
    /// wrote, and answers what the writer staged. Every wait of the test is on a task that ends whatever the code does: the
    /// question's blocking take of the lock, counted by the native (<see cref="LockWaitReached"/>), or its end.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestion_ThatArrivesWhileAWriterHoldsTheMirror_WaitsForItsSyncBack_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "2");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Gated(harness.ProcessRunner, "add", entered, gate.Task);
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Waiting = _ => waiting.TrySetResult(), Native = new LockWaitReached(blocking) };
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);

        var writer = pinned.RunAsync(tree, ["add", "-A"], cancellationToken: token);

        // The writer's git is under way over the mirror, which it holds; were it refused, it would end instead.
        Assert.Same(entered.Task, await Task.WhenAny(entered.Task, writer));

        var question = pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        // The question meets the held mirror and waits, told first: it ran no git, the writer's alone has.
        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, question));
        Assert.True(waiting.Task.IsCompleted);
        Assert.False(question.IsCompleted);
        Assert.Equal(["add"], runner.Verbs);
        Assert.Equal(0, mirrors.LetGo(tree));

        gate.SetResult();
        var wrote = await writer;

        Assert.True(wrote.Succeeded, wrote.StandardError);

        // Let go by its sync back, counted: one never let go fails here at once, and the question below is never waited on.
        Assert.True(mirrors.LetGo(tree) >= 1);

        var answered = await question;

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["A  b.txt"], answered.OutputLines);
        Assert.Equal(["add", "update-index", "status"], runner.Verbs);
    }

    /// <summary>
    /// What a command line names is weighed where git works once its sync is done (<see cref="GitMirrors.Naming"/>), never by
    /// the tree as it stood at a check before the sync, over the real git, the order forced by the test's own seams and never
    /// by a time: a merge of files that arrives while a writer holds the mirror is weighed in the tree, where 'here' is
    /// nothing, and waits; a link 'here' to the tree's top, made meanwhile, is synced into the mirror's work tree, where the
    /// name leads to the mirror of the git directories - refused, said as the tree's, and run nowhere. Every wait of the test
    /// is on a task that ends whatever the code does: the merge's blocking take of the lock, counted by the native
    /// (<see cref="LockWaitReached"/>), or its end.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ANameOfACommandLine_IsWeighedWhereGitWorksOnceItsSyncIsDone_NeverByTheTreeBeforeIt_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "2");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Gated(harness.ProcessRunner, "add", entered, gate.Task);
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Waiting = _ => waiting.TrySetResult(), Native = new LockWaitReached(blocking) };
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);
        const string Named = "here/../git/config";

        var writer = pinned.RunAsync(tree, ["add", "-A"], cancellationToken: token);

        Assert.Same(entered.Task, await Task.WhenAny(entered.Task, writer));

        var merge = pinned.RunAsync(tree, ["merge-file", Named, "a.txt", "b.txt"], cancellationToken: token);

        // The merge was weighed, and meets the held mirror and waits: the link is made after its check, before its sync.
        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, merge));
        Assert.True(waiting.Task.IsCompleted);

        Directory.CreateSymbolicLink(Path.Combine(tree, "here"), ".");
        gate.SetResult();
        var wrote = await writer;

        Assert.True(wrote.Succeeded, wrote.StandardError);

        var merged = await merge;

        Assert.Equal(
            (128, $"'git merge-file {Named} a.txt b.txt' is refused in '{tree}', a tree an isolated agent works over: it names '{Named}', which leads to "
                + $"'{Path.Combine(git, "config")}' where git works, as it stands now, out of its work tree from where it is asked - a name out of the tree is given whole"),
            (merged.ExitCode, merged.StandardError));
        Assert.Equal(["add"], runner.Verbs);
    }

    /// <summary>
    /// What a command line names is weighed again where git works once a git that reads holds the place beside others
    /// (<see cref="GitMirrors.Naming"/>), never by the mirror as its own sync left it, over the real git: here a listing of
    /// 'here/../git' whose sync found no 'here', and a question of the same tool's that synced between
    /// (<see cref="GitMirrors.Between"/>, a counted step, never a time) a link 'here' to the tree's top made meanwhile - by
    /// way of which, in the mirror's work tree, the path leads to the mirror of the git directories: refused, said as the
    /// tree's.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ANameOfACommandLine_IsWeighedAgainOnceItsGitHoldsThePlace_AnotherSyncBetween_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        GitClient? other = null;
        var between = 0;
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks())
        {
            Between = async _ =>
            {
                if (++between == 1)
                {
                    Directory.CreateSymbolicLink(Path.Combine(tree, "here"), ".");
                    var synced = await other!.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

                    Assert.True(synced.Succeeded, synced.StandardError);
                }
            },
        };
        other = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);
        const string Named = "here/../git";

        var answered = await asker.RunAsync(tree, ["ls-remote", Named], cancellationToken: token);

        Assert.Equal(
            (128, $"'git ls-remote {Named}' is refused in '{tree}', a tree an isolated agent works over: it names '{Named}', which leads to '{git}' where git "
                + "works, as it stands now, out of its work tree from its top, where git reads a path it reaches - a path out of the tree is given whole"),
            (answered.ExitCode, answered.StandardError));
        Assert.Equal(2, between);
    }

    /// <summary>
    /// A mirror's place is held by one lock (<see cref="MirrorLock"/>), within a process as across processes - each holder here
    /// a tool of its own over the one place, as another process's is: a git that reads the mirror holds it beside others until
    /// it has run, so a writer arriving meanwhile waits for it; a writer holds it alone from its sync to its sync back - its
    /// mirror made by its first hold, which clears the place but the lock's file - so a question arriving meanwhile waits for
    /// it. Every wait of the test is on a task that ends whatever the code does: a holder's blocking take of the lock, counted
    /// by its native (<see cref="LockWaitReached"/>), or its end - never the wait's own telling, which a break could skip.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AMirrorsPlace_IsHeldByOneLock_AReadingGitBesideOthers_AWriterAlone_AcrossHolders_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "2");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var (reader, readerEntered, readerGate, _, _, _) = Holder("status");
        var (writer, writerEntered, writerGate, writerWaiting, writerBlocking, writerRunner) = Holder("add");
        var (asker, _, _, askerWaiting, askerBlocking, askerRunner) = Holder(null);

        var read = reader.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.Same(readerEntered.Task, await Task.WhenAny(readerEntered.Task, read));

        // The writer meets the place a reading git holds, and waits, having run no git: one that did not wait would end, or
        // reach its own git, held at its start.
        var write = writer.RunAsync(tree, ["add", "-A"], cancellationToken: token);

        Assert.Same(writerBlocking.Task, await Task.WhenAny(writerBlocking.Task, write, writerEntered.Task));
        Assert.True(writerWaiting.Task.IsCompleted);
        Assert.Empty(writerRunner.Verbs);

        readerGate.SetResult();
        var answered = await read;

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["?? b.txt"], answered.OutputLines);

        // The writer's git under way, the place held alone and cleared by its first hold; a question meets it, and waits.
        Assert.Same(writerEntered.Task, await Task.WhenAny(writerEntered.Task, write));

        var asked = asker.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.Same(askerBlocking.Task, await Task.WhenAny(askerBlocking.Task, asked));
        Assert.True(askerWaiting.Task.IsCompleted);
        Assert.Empty(askerRunner.Verbs);

        writerGate.SetResult();
        var wrote = await write;
        var after = await asked;

        Assert.True(wrote.Succeeded, wrote.StandardError);
        Assert.True(after.Succeeded, after.StandardError);
        Assert.Equal(["A  b.txt"], after.OutputLines);

        // A tool of its own: its git held at the start of the verb named, its waits for the place told, and its blocking take
        // of the lock counted.
        (GitClient Client, TaskCompletionSource Entered, TaskCompletionSource Gate, TaskCompletionSource Waiting, TaskCompletionSource Blocking, Gated Runner) Holder(string? verb)
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var runner = new Gated(harness.ProcessRunner, verb, entered, gate.Task);
            var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Waiting = _ => waiting.TrySetResult(), Native = new LockWaitReached(blocking) };

            return (new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors), entered, gate, waiting, blocking, runner);
        }
    }

    /// <summary>
    /// A holder that finds its place written by another since it last held it makes its mirrors again
    /// (<see cref="MirrorLock.Stamp"/>): here a repository of its own's, kept below the launch's place, which another
    /// holder's first hold of the place cleared - asked over again, it is made again and answers as the first time, never
    /// failed for a mirror that is no more.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AMirrorAnotherHolderClearedSince_IsMadeAgainBeforeItIsAsked_ANestedOne_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var own = Path.Combine(tree, "trees", "a");
        Directory.CreateDirectory(own);
        await harness.InitializeGitRepositoryAsync(own, token);
        File.WriteAllText(Path.Combine(own, "n.txt"), "n");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var first = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        var second = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        var before = await first.RunAsync(own, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(before.Succeeded, before.StandardError);
        Assert.Equal(["?? n.txt"], before.OutputLines);
        Assert.True(Directory.Exists(Path.Combine(NestedPlace(git, own), "git")));

        // Another holder's first hold of the launch's place clears it, the nested mirror's with it.
        var other = await second.RunAsync(tree, ["rev-parse", "HEAD"], cancellationToken: token);

        Assert.True(other.Succeeded, other.StandardError);
        Assert.False(Directory.Exists(NestedPlace(git, own)));

        var again = await first.RunAsync(own, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(again.Succeeded, again.StandardError);
        Assert.Equal(["?? n.txt"], again.OutputLines);
    }

    /// <summary>
    /// A question's sync and its git are one hold of its place: where another holder - here a tool of its own over the one
    /// place, as another process's is - makes the place anew, clearing it, between the question's exclusive hold and its
    /// shared one (<see cref="GitMirrors.Between"/>, a counted step, never a time), the question reads a stamp that counts a
    /// write since its own, meets the place again - holding that round's exclusive hold through its git, so no holder comes
    /// between again: one step between, two holds let go - and answers as the tree stands, never over the mirror the other
    /// cleared.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestion_WhosePlaceAnotherHolderWroteBetweenItsSyncAndItsGit_MeetsItAgain_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "2");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var other = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        var between = 0;
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks())
        {
            Between = async _ =>
            {
                if (++between == 1)
                {
                    var made = await other.RunAsync(tree, ["rev-parse", "HEAD"], cancellationToken: token);

                    Assert.True(made.Succeeded, made.StandardError);
                }
            },
        };
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);

        var answered = await asker.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["?? b.txt"], answered.OutputLines);
        Assert.Equal(1, between);
        Assert.Equal(2, mirrors.LetGo(tree));
    }

    /// <summary>
    /// What a git that reads reaches by its remotes is asked again where it meets its place a second time, under the hold
    /// its git then runs in (<see cref="GitMirrors.MeetAsync"/>): here the work pointed origin at a path on this machine, a
    /// place it writes, and another holder - a tool of its own over the one place - wrote the place, between the question's
    /// sync and its read (<see cref="GitMirrors.Between"/>, a counted step, never a time). Where the isolation seals the git
    /// directory, the mirror holds the person's configuration whole, so git over it reads 'origin' as that place: refused
    /// as one the work writes, which git would open as it stands. Where the work writes the git directory, the configuration
    /// the tool makes carries no remote whose transport reaches this machine, so git over the mirror the second round synced
    /// reads 'origin' as the path it spells, of the tree, which none was when the sync was chosen: refused, said. Git is
    /// never run.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task WhatAReadingGitReaches_IsAskedAgainInItsSecondRound_AnotherHolderWroteBetween_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        var token = TestContext.Current.CancellationToken;

        foreach (var writesGitDirectory in new[] { false, true })
        {
            using var temp = new TempDirectory();
            using var elsewhere = new TempDirectory();
            var harness = new HarnessFactory();
            var tree = await CommittedAsync(harness, temp, token);
            await harness.RunGitAsync(tree, ["remote", "add", "origin", "https://example.invalid/r.git"], token);
            var git = Path.Combine(tree, ".git");
            var written = elsewhere.Combine("written");
            Directory.CreateDirectory(written);
            var pins = new GitDirectoryPins();
            pins.Pin(tree, git, git, written: [written], writesGitDirectory: writesGitDirectory);
            var other = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
            var between = 0;
            var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks())
            {
                Between = async _ =>
                {
                    if (++between == 1)
                    {
                        await harness.RunGitAsync(tree, ["config", "remote.origin.url", written], token);
                        var made = await other.RunAsync(tree, ["rev-parse", "HEAD"], cancellationToken: token);

                        Assert.True(made.Succeeded, made.StandardError);
                    }
                },
            };
            var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);

            var answered = await asker.RunAsync(tree, ["ls-remote", "origin"], cancellationToken: token);

            Assert.Equal(
                (128, $"'git ls-remote origin' is refused in '{tree}', a tree an isolated agent works over: " + (writesGitDirectory
                    ? "the repositories it reaches, asked again once the tree's mirror was synced, are now of the tree, which none was when the tool chose how to sync that mirror for it"
                    : Opened($"it names 'origin', a remote whose address is '{written}'"))),
                (answered.ExitCode, answered.StandardError));
            Assert.Equal(1, between);
        }
    }

    /// <summary>
    /// A question stopped while what its git reaches is asked again - under the shared hold its git would read in, no holder
    /// having written between (<see cref="GitMirrors.Between"/>, a counted step, never a time) - lets that hold go as it
    /// stops: a writer over the same place then takes the place at once, never waiting on a hold no one will let go (its
    /// wait, were there one, stops it). The remote is a path on this machine, so nothing reaches the network.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AQuestionStoppedWhileItsReachIsAskedAgain_LetsItsSharedHoldGo_AndAWriterTakesThePlaceAtOnce_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var writer = CancellationTokenSource.CreateLinkedTokenSource(token);
        StoppingOnceArmed? stopping = null;
        var harness = new HarnessFactory(processes: runner => stopping = new StoppingOnceArmed(runner, stop));
        var tree = await CommittedAsync(harness, temp, token);
        await harness.RunGitAsync(tree, ["remote", "add", "origin", elsewhere.Combine("absent.git")], token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "2");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [tree]);
        var between = 0;
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks())
        {
            Between = _ =>
            {
                between++;
                stopping!.Arm();
                return Task.CompletedTask;
            },
            Waiting = _ => writer.Cancel(),
        };
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asker.RunAsync(tree, ["ls-remote", "origin"], cancellationToken: stop.Token));
        var answered = await asker.RunAsync(tree, ["status", "--porcelain"], cancellationToken: writer.Token);

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["?? b.txt"], answered.OutputLines);
        Assert.Equal(2, between);
        Assert.False(writer.IsCancellationRequested);
    }

    /// <summary>
    /// A file system that keeps the stop each put of the copy of the index a split <c>commit -a</c> staged into in the index's
    /// place is handed, and, where <paramref name="refused"/>, refuses it as a holder that keeps the index would.
    /// </summary>
    private sealed class StagedIndexPut(IFileSystem inner, bool refused) : PassThroughFileSystem(inner)
    {
        /// <summary>The stop each put was handed, in order.</summary>
        public List<CancellationToken> PutWith { get; } = [];

        public override Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        {
            if (!string.Equals(Path.GetFileName(source), "index.dssharness-all", StringComparison.Ordinal))
            {
                return base.ReplaceFileAsync(source, destination, cancellationToken);
            }

            PutWith.Add(cancellationToken);

            return refused ? Task.FromException(new IOException("the index is held by a program that keeps it.")) : base.ReplaceFileAsync(source, destination, cancellationToken);
        }
    }

    /// <summary>
    /// A file system on which the copy of the index a split <c>commit -a</c> stages into, once made - <paramref name="made"/>
    /// told then - cannot be removed, as a holder of it on Windows refuses.
    /// </summary>
    private sealed class StagedCopyHeld(IFileSystem inner, Action made) : PassThroughFileSystem(inner)
    {
        public override void CopyFile(string source, string destination, bool overwrite = false)
        {
            base.CopyFile(source, destination, overwrite);

            if (Staged(destination))
            {
                made();
            }
        }

        public override void DeleteFile(string path)
        {
            if (Staged(path) && File.Exists(path))
            {
                throw new IOException("the copy is held.");
            }

            base.DeleteFile(path);
        }

        private static bool Staged(string path) => string.Equals(Path.GetFileName(path), "index.dssharness-all", StringComparison.Ordinal);
    }

    /// <summary>
    /// The real runner, save that the first run asked once <see cref="Arm"/> is called finds <paramref name="stop"/> stopped
    /// first: the run its caller asks with that token is given up before it begins, as a stop then gives it up.
    /// </summary>
    private sealed class StoppingOnceArmed(IProcessRunner inner, CancellationTokenSource stop) : IProcessRunner
    {
        private int _armed;

        /// <summary>Stops the next run asked.</summary>
        public void Arm() => Volatile.Write(ref _armed, 1);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                stop.Cancel();
            }

            return inner.RunAsync(request, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// Questions asked together over one place sync once each: each lets its sync's exclusive hold go and waits at the step
    /// between (<see cref="GitMirrors.Between"/>, counted, never a time) until every one has synced, so all but the last find
    /// a stamp another wrote after their own - a sync alone, which counts no write (<see cref="MirrorLock.Writes"/>) - and
    /// read, none meeting the place again: as many steps between, and as many holds let go, as questions. A writer of the
    /// same process's that comes between a question's sync and its read counts a write: the question meets the place again
    /// once, holding that round's hold through its git - no step between it - and answers what the writer left.
    /// </summary>
    [Fact]
    public async Task QuestionsAskedTogether_SyncOnceEach_AndOneAWriterCameBetween_MeetsThePlaceAgainOnce_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, writesGitDirectory: true);
        const int Questions = 4;
        var arrived = 0;
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<Task>? writing = null;
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks())
        {
            Between = async _ =>
            {
                if (Interlocked.Exchange(ref writing, null) is { } write)
                {
                    await write();
                    return;
                }

                // Every question waits here until all have synced - or one has ended, so a question that never comes here
                // leaves none waiting.
                if (Interlocked.Increment(ref arrived) == Questions)
                {
                    all.TrySetResult();
                }

                await Task.WhenAny(all.Task, ended.Task);
            },
        };
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);
        var asked = Enumerable.Range(0, Questions).Select(_ => asker.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token)).ToArray();
        var ending = EndedAsync();

        foreach (var answered in await Task.WhenAll(asked))
        {
            Assert.True(answered.Succeeded, answered.StandardError);
            Assert.Empty(answered.OutputLines);
        }

        await ending;

        Assert.Equal(Questions, arrived);
        Assert.Equal(Questions, mirrors.LetGo(tree));

        // A writer of this process's between a question's sync and its read.
        File.WriteAllText(Path.Combine(tree, "b.txt"), "2");
        var writer = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);
        writing = async () => Assert.True((await writer.RunAsync(tree, ["add", "b.txt"], cancellationToken: token)).Succeeded);

        var after = await asker.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(after.Succeeded, after.StandardError);
        Assert.Equal(["A  b.txt"], after.OutputLines);
        Assert.Null(writing);
        Assert.Equal(Questions, arrived);
        Assert.Equal(Questions + 3, mirrors.LetGo(tree));

        // Tells the questions waiting between that one has ended.
        async Task EndedAsync()
        {
            await Task.WhenAny(asked);
            ended.TrySetResult();
        }
    }

    /// <summary>
    /// A place's lock is kept in the directory of locks the pins name (<see cref="GitDirectoryPins.LocksIn"/>), which every
    /// launch's isolation hides, never in the place - where the work of a launch whose ground does not hold the tree could
    /// open it - and a git of the tool's that finds it held waits for it, nothing said of a wait that has not lasted: here held by an open of the file alone, as any program's would hold it, and let go.
    /// The question meets the place once (<see cref="GitMirrors.Between"/>, a counted step): a second round, where its hold
    /// read a stamp not its own though no other holder wrote the place, stops it at once, never going round for ever.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AMirrorsLock_IsKeptWhereEveryLaunchHidesIt_AndItsHolderIsWaitedFor_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var place = Path.Combine(git, GitMirrors.PlaceName);
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var rounds = 0;
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks())
        {
            Native = new LockWaitReached(blocking),
            Between = _ =>
            {
                if (Interlocked.Increment(ref rounds) > 1)
                {
                    stop.Cancel();
                }

                return Task.CompletedTask;
            },
        };
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);
        var locked = GitMirrors.LockOf(HeldDirectory.SystemNative, git);
        var file = MirrorLock.PathOf(pins.LocksIn(harness.FileSystem), locked);
        Directory.CreateDirectory(pins.LocksIn(harness.FileSystem));
        File.WriteAllBytes(file, []);
        var said = new System.Collections.Concurrent.ConcurrentQueue<string>();
        Task<GitCommandResult> asked;

        using (var holder = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.True(HeldDirectory.SystemNative.Lock(holder, shared: true, wait: false, file));

            using (DssHarness.Core.Waiting.Waits.TellingTo(told => said.Enqueue(told.Line())))
            {
                asked = asker.RunAsync(tree, ["status", "--porcelain"], cancellationToken: stop.Token);
            }

            Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, asked));
            Assert.Empty(said);
        }

        var answered = await asked;

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Empty(answered.OutputLines);
        Assert.Equal(1, rounds);
        Assert.DoesNotContain("lock", Directory.GetFileSystemEntries(place).Select(Path.GetFileName));
    }

    /// <summary>
    /// One place, one lock, whatever pin leads there: a linked worktree's place, held by a writer of a tool that pinned the
    /// worktree as a launch's tree, is waited for by a question of another tool - as another process's is - that pinned the
    /// main checkout alone and meets the worktree below it, never locked by the main checkout's place.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ALinkedWorktreesPlace_IsHeldByItsOwnLock_WhicheverPinLedThere_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var main = await CommittedAsync(harness, temp, token);
        var worktree = Path.Combine(main, "wt");
        var git = Path.Combine(main, ".git");

        Assert.True((await harness.RunGitAsync(main, ["worktree", "add", "-q", "--detach", worktree], token)).Succeeded);

        File.WriteAllText(Path.Combine(worktree, "b.txt"), "2");
        var asLaunch = new GitDirectoryPins();
        asLaunch.Pin(worktree, Path.Combine(git, "worktrees", "wt"), git);
        var below = new GitDirectoryPins();
        below.Pin(main, git, git);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new GitClient(new Gated(harness.ProcessRunner, "add", entered, gate.Task), harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: asLaunch, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: below, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Native = new LockWaitReached(blocking) });

        var write = writer.RunAsync(worktree, ["add", "-A"], cancellationToken: token);

        Assert.Same(entered.Task, await Task.WhenAny(entered.Task, write));

        // The question met below the main checkout waits for the writer's hold of the worktree's place: one that took the
        // main checkout's lock would not wait, and end.
        var asked = asker.RunAsync(worktree, ["status", "--porcelain"], cancellationToken: token);

        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, asked));

        gate.SetResult();
        var wrote = await write;
        var after = await asked;

        Assert.True(wrote.Succeeded, wrote.StandardError);
        Assert.True(after.Succeeded, after.StandardError);
        Assert.Equal(["A  b.txt"], after.OutputLines);
    }

    /// <summary>
    /// One tree, one lock, whatever pin leads there: a repository of its own below a launch's tree, held by a writer of a
    /// tool that pinned it as a launch's tree of its own, is waited for by a question of another tool - as another process's
    /// is - that pinned the launch's tree alone and meets the repository below it, its mirror kept in the launch's place
    /// under that place's lock and held under the repository's own lock beside it: one that took the launch's place's lock
    /// alone would not wait, and end.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ARepositoryOfItsOwn_MetBelowALaunchsTree_IsHeldUnderItsOwnTreesLockToo_WhicheverPinLedThere_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var main = await CommittedAsync(harness, temp, token);
        var own = Path.Combine(main, "trees", "a");
        Directory.CreateDirectory(own);
        await harness.InitializeGitRepositoryAsync(own, token);
        File.WriteAllText(Path.Combine(own, "b.txt"), "2");
        var ownGit = Path.Combine(own, ".git");
        var asLaunch = new GitDirectoryPins();
        asLaunch.Pin(own, ownGit, ownGit, writesGitDirectory: true);
        var below = new GitDirectoryPins();
        below.Pin(main, Path.Combine(main, ".git"), Path.Combine(main, ".git"));

        Assert.True(below.Above(own, harness.FileSystem).Pin is { GitMirrored: true, From: not null });

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new GitClient(new Gated(harness.ProcessRunner, "add", entered, gate.Task), harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: asLaunch, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: below, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Native = new LockWaitReached(blocking) });

        var write = writer.RunAsync(own, ["add", "-A"], cancellationToken: token);

        Assert.Same(entered.Task, await Task.WhenAny(entered.Task, write));

        var asked = asker.RunAsync(own, ["status", "--porcelain"], cancellationToken: token);

        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, asked));

        gate.SetResult();
        var wrote = await write;
        var after = await asked;

        Assert.True(wrote.Succeeded, wrote.StandardError);
        Assert.True(after.Succeeded, after.StandardError);
        Assert.Equal(["A  b.txt"], after.OutputLines);
        Assert.True(Directory.Exists(NestedPlace(Path.Combine(main, ".git"), own)));
    }

    /// <summary>
    /// One tree, one lock, however a pin spells it: a question of a tool that pinned a tree through a link to it waits for
    /// the writer of another that pinned the tree itself - as another process's is - the lock named by the tree's git
    /// directory as the system names it, the link followed (<see cref="GitMirrors.LockOf"/>): one named by the spelling
    /// would not wait, and end, its mirror made over the one the writer's git is under way in.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ATreePinnedThroughALink_IsHeldByTheTreesOwnLock_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "2");
        var link = Path.Combine(elsewhere.Path, "link");
        Directory.CreateSymbolicLink(link, tree);
        var itself = new GitDirectoryPins();
        itself.Pin(tree, Path.Combine(tree, ".git"), Path.Combine(tree, ".git"));
        var throughLink = new GitDirectoryPins();
        throughLink.Pin(link, Path.Combine(link, ".git"), Path.Combine(link, ".git"));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new GitClient(new Gated(harness.ProcessRunner, "add", entered, gate.Task), harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: itself, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var asker = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: throughLink, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Native = new LockWaitReached(blocking) });

        var write = writer.RunAsync(tree, ["add", "-A"], cancellationToken: token);

        Assert.Same(entered.Task, await Task.WhenAny(entered.Task, write));

        var asked = asker.RunAsync(link, ["status", "--porcelain"], cancellationToken: token);

        Assert.Same(blocking.Task, await Task.WhenAny(blocking.Task, asked));

        gate.SetResult();
        var wrote = await write;
        var after = await asked;

        Assert.True(wrote.Succeeded, wrote.StandardError);
        Assert.True(after.Succeeded, after.StandardError);
        Assert.Equal(["A  b.txt"], after.OutputLines);
    }

    /// <summary>
    /// A verb that opens no name of the work tree - a reading of the configuration, of the treeless verbs, and a hash of a
    /// file of the caller's own outside the tree, read unfiltered, into the repository's store - meets the mirror of the git
    /// directories alone: no directory or file of the work tree is asked of, by a sync or by a listing, counted by the native
    /// (<see cref="Asking"/>); the object the hash wrote is carried into the repository; and a question after them syncs the
    /// work tree as ever.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AVerbThatOpensNoNameOfTheWorkTree_MeetsTheGitDirectoriesMirrorAlone_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        using var scratch = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        Directory.CreateDirectory(Path.Combine(tree, "deep", "er"));
        File.WriteAllText(Path.Combine(tree, "deep", "er", "c.txt"), "c");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var native = new Asking();
        var pinned = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Native = native });
        var file = scratch.Combine("merged");
        File.WriteAllText(file, "merged\n");
        string[] treeNames = ["deep", "er", "c.txt", "a.txt"];

        var hashed = await pinned.RunAsync(tree, ["hash-object", "-w", "--no-filters", "--", file], cancellationToken: token);
        var read = await pinned.RunAsync(tree, ["config", "--get", "core.bare"], cancellationToken: token);

        Assert.True(hashed.Succeeded, hashed.StandardError);
        Assert.True(read.Succeeded, read.StandardError);
        Assert.Equal(["false"], read.OutputLines);
        Assert.DoesNotContain(native.ByName, asked => treeNames.Contains(asked.Name));

        // Nor is the mirror's work tree listed, before git or after it: what such a git writes is in the git directories.
        Assert.DoesNotContain(Path.Combine(git, GitMirrors.PlaceName, "tree"), native.Listed);
        Assert.Equal(["blob"], (await harness.RunGitAsync(tree, ["cat-file", "-t", hashed.StandardOutput.Trim()], token)).OutputLines);

        var status = await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(status.Succeeded, status.StandardError);
        Assert.Equal(["?? deep/"], status.OutputLines);
        Assert.Contains(native.ByName, asked => asked.Name == "deep");
    }

    /// <summary>
    /// Which hashes open no name of the work tree (<see cref="GitMirrors.HashesNoTreeFile"/>): read unfiltered, each file named
    /// whole outside the tree, or the bytes read from the input; never one filtered, one that names its rules' path, one that
    /// reads its paths from the input, one of a path inside the tree or not named whole, nor one with an option not known.
    /// </summary>
    [Fact]
    public void AHashOfFilesOutsideTheTree_ReadUnfiltered_OpensNoNameOfTheWorkTree()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var outside = temp.Combine("scratch", "merged");
        var inside = Path.Combine(tree, "a.txt");

        foreach (var (arguments, opensNone) in new (string[], bool)[]
        {
            (["hash-object", "-w", "--no-filters", "--", outside], true),
            (["hash-object", "-w", "--no-filters", outside], true),
            (["hash-object", "-t", "blob", "--no-filters", "--stdin"], true),
            (["hash-object", "-w", "--", outside], false),
            (["hash-object", "-w", "--no-filters", "--stdin-paths"], false),
            (["hash-object", "-w", "--no-filters", "--path=a.txt", "--", outside], false),
            (["hash-object", "-w", "--no-filters", "--", inside], false),
            (["hash-object", "-w", "--no-filters", "--", "a.txt"], false),
            (["hash-object", "-w", "--no-filters", "--", tree], false),
            (["hash-object", "-w", "--no-filters"], false),
            (["cat-file", "--no-filters", "--", outside], false),
        })
        {
            Assert.True(opensNone == GitMirrors.HashesNoTreeFile(arguments, tree, tree), string.Join(' ', arguments));
        }
    }

    /// <summary>
    /// What the names the command line of a verb that opens no name of the work tree of its own gives it to open need
    /// (<see cref="GitMirrors.Naming"/>), each spelling git reads weighed - an option's value as the next word, after a
    /// <c>=</c>, glued, in a cluster, a long option by a start of its name, an operand, a word after <c>--</c>: a name that
    /// leads into the tree from where git is asked meets the tree; the input, an address git reaches by another transport, a
    /// name given whole of a place no work writes - the file alone, never the places a repository's opening tries - and a
    /// form that names nothing need nothing; a verb whose every form opens
    /// the tree meets it; and a name that leads out of the tree from where it is asked, one given whole of a place the work
    /// writes, and a form whose input names what it opens are refused, said - each name weighed whatever one before it said,
    /// the first refused said. Which words name a repository is git's own
    /// grammar - a refspec, a pattern, a subcommand's word and a value an option takes name none - and which repositories
    /// they reach is git's own answer (<see cref="GitRemotes"/>): a remote's addresses, a name with a slash among them, a
    /// group's remotes, every remote for --all, the remote a push goes to by default, and the path a word spells only where
    /// git has no remote by it - none of the tree for a fetch, a listing or a reading of origin's. As it stands, a file it
    /// names and a repository it reaches in a place the work writes - the tree among them - are refused wherever each is read
    /// from, a repository's said as over a mirror; and a form whose input names what it opens and a command whose
    /// repositories are not known are refused both ways. A repository's path is placed as git places it: read
    /// from the tree's top, wherever git is asked; a file:// URL's escapes decoded and its host passed over - on Windows a
    /// share, which cannot be placed; a '~' as git's home, and a user's home by name refused; each place git's opening of a
    /// repository tries, its .git file followed. On Windows a name by a device's prefix - by either separator - is placed as
    /// the place on the drive or the share it names, its way through a junction of the tree's weighed, a name read from a
    /// directory so spelt read from that place - a whole one read from none, so placed from a directory by a device that is
    /// no drive and no share all the same - and one by a device
    /// that is no drive and no share, or from a root its text cannot place, is not. A file's name is read from where git's
    /// own source reads it: from the tree's top for a verb set up there - notes, pack-objects, maintenance, repack, gc -
    /// from where git is asked for the rest, from either for rev-parse's, and fast-import's marks from its git directory's
    /// info/fast-import where --relative-marks, the last of it and its negation, says so - from both where neither is
    /// given, as its input may say it; a pair's name after its colon, none where it has none; a file's name past
    /// ':(optional)'; and an option git reads whole as itself names nothing.
    /// </summary>
    [Fact]
    public void TheNamesAVerbsCommandLineGives_AreWeighed_ThoseInTheTreeMet_ThoseItCannotMeetRefused()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var below = Path.Combine(tree, "sub");
        var outside = temp.Combine("scratch", "notes.md");
        var written = temp.Combine("written");
        var team = Path.Combine(written, "team");
        var inTree = Path.Combine(tree, "x.cfg");
        var idx = Path.Combine(written, "p.idx");
        var bare = temp.Combine("bare");
        var linked = temp.Combine("linked");
        var git = Path.Combine(tree, ".git");
        var fastImport = Path.Combine(git, "info", "fast-import");
        Directory.CreateDirectory(below);
        Directory.CreateDirectory(linked);
        Directory.CreateDirectory(fastImport);
        File.WriteAllText(Path.Combine(linked, ".git"), $"gitdir: {Path.Combine(written, "g")}\n");
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());
        var writes = new WorkWritten([[written, tree, bare + ".git"]]);
        var listed = ConfigListed(
            ("remote.origin.url", "https://example.invalid/r.git"),
            ("remote.inside.url", "sub/r"),
            ("remote.up.url", "../up"),
            ("remote.up.url", "https://example.invalid/up.git"),
            ("remote.team/up.url", team),
            ("remote.team/in.url", "sub/team"),
            ("remotes.g", "origin up"),
            ("remote.pushdefault", "up"),
            ("branch.main.remote", "origin"));
        string OutOf(string named, string whole) => $"{named}, which leads to '{whole}', out of the tree from where it is asked, and git runs over the tree's mirror, where that name leads elsewhere - a name out of the tree is given whole";
        string OutOfTop(string named, string whole) => $"{named}, which leads to '{whole}', out of the tree from its top, where git reads that name, and git runs over the tree's mirror, where that name leads elsewhere - a name out of the tree is given whole";
        string OutOfGit(string named, string whole) => $"{named}, which leads to '{whole}', out of '{fastImport}' from there, where git reads that name, and git runs over the tree's mirror, where that name leads elsewhere - a name out of the tree is given whole";
        string WrittenBy(string named) => $"{named}, a place an isolated agent's work writes, which git would open as it stands - a file of the tree is named from where git is asked, so git opens it over the tree's mirror";
        string Stands(string named) => $"{named}, a place an isolated agent's work writes, which git would open as it stands";
        const string Unweighed = "its option '--allow-unsafe-features' lets its input name the files it opens, which the tool cannot weigh";
        string Out(string named, string whole) => $"{named}, which leads to '{whole}', out of the tree from its top, where git reads a path it reaches, and git runs over the tree's mirror, where that path leads elsewhere - a path out of the tree is given whole";
        string Unplaced(string address, string why) => $"it names '{address}', which git opens at a place the tool cannot work out: {why}";
        var other = Out("it names '../other'", temp.Combine("other"));
        var up = Out("it names 'up', a remote whose address is '../up'", temp.Combine("up"));
        var upOfG = Out("it names 'g', a group that holds 'up', a remote whose address is '../up'", temp.Combine("up"));
        var teamUp = Opened($"it names 'team/up', a remote whose address is '{team}'");
        var writtenAddress = Opened($"it names 'file://{written}'");
        var escaped = $"file://{written[..^"written".Length]}%77ritten";
        var slashed = "file:///" + written.Replace('\\', '/');
        var user = Unplaced("~nobody/x", "git reads '~nobody' as that user's home, which the tool does not look up");

        // A share on a host, where the system reads one (Windows): placed nowhere, refused; elsewhere a host git passes over.
        // On Windows a name by a device's prefix is the place on the drive or the share it names, as Win32 hands it on - one
        // the work writes refused as by its own spelling, one no work writes git's to open, a share's refused - and one by a
        // device that is no drive and no share, or from a root its text cannot place, is placed nowhere, refused.
        const string Share = @"\\localhost\share\x";
        const string DevicedShare = @"\??\UNC\localhost\share\x";
        const string Volume = @"\\?\Volume{00000000-0000-0000-0000-000000000000}\x";
        const string Pipe = @"\\.\pipe\x";
        var devicedIdx = @"\??\" + idx;
        var slashDevicedIdx = "/??/" + idx.Replace('\\', '/');
        var devicedTree = "/??/" + tree.Replace(Path.DirectorySeparatorChar, '/');
        var devicedOutside = @"\\?\" + outside;

        // A junction of the tree's, which the work writes, to a place no work writes: by either spelling of the device's
        // prefix, the way passes through the tree.
        var secret = Path.Combine(tree, "j", "secret");
        var junctioned = @"\??\" + secret;
        var slashJunctioned = "/??/" + secret.Replace('\\', '/');
        string Way(string named) => $"{named}, whose way passes through '{tree}', a place an isolated agent's work writes, so where git would open it as it stands is the work's to choose";

        if (OperatingSystem.IsWindows())
        {
            TestLinks.Junction(Path.Combine(tree, "j"), Directory.CreateDirectory(temp.Combine("elsewhere")).FullName);
        }

        var hosted = written.StartsWith('/') ? "file://localhost" + written : null;
        var shared = $"it names a share on a host, '{Share}', which the tool cannot tell from a place on this machine";
        var volume = $"'{Volume}' names by a device's prefix no drive and no share, whose place its text cannot tell";
        var pipe = $"'{Pipe}' is from a root its text cannot place";
        string NamedBy(string name, string why) => $"its option '-F' names '{name}', which git opens at a place the tool cannot work out: {why}";
        (string[], string, bool, string?, string?)[] onWindows =
        [
            (["ls-remote", Share], tree, false, Unplaced(Share, shared), Unplaced(Share, shared)),
            (["tag", "-F", devicedIdx, "v1"], tree, false, WrittenBy($"its option '-F' names '{devicedIdx}'"), Stands($"its option '-F' names '{devicedIdx}'")),
            (["tag", "-F", slashDevicedIdx, "v1"], tree, false, WrittenBy($"its option '-F' names '{slashDevicedIdx}'"), Stands($"its option '-F' names '{slashDevicedIdx}'")),
            (["tag", "-F", junctioned, "v1"], tree, false, Way($"its option '-F' names '{junctioned}'") + " - a file of the tree is named from where git is asked, so git opens it over the tree's mirror", Way($"its option '-F' names '{junctioned}'")),
            (["tag", "-F", slashJunctioned, "v1"], tree, false, Way($"its option '-F' names '{slashJunctioned}'") + " - a file of the tree is named from where git is asked, so git opens it over the tree's mirror", Way($"its option '-F' names '{slashJunctioned}'")),
            (["tag", "-F", devicedOutside, "v1"], tree, false, null, null),
            (["tag", "-F", "NOTES.md", "v1"], devicedTree, true, null, Stands("its option '-F' names 'NOTES.md'")),
            (["tag", "-F", idx, "v1"], Volume, false, WrittenBy($"its option '-F' names '{idx}'"), Stands($"its option '-F' names '{idx}'")),
            (["tag", "-F", DevicedShare, "v1"], tree, false, NamedBy(DevicedShare, shared), NamedBy(DevicedShare, shared)),
            (["tag", "-F", Volume, "v1"], tree, false, NamedBy(Volume, volume), NamedBy(Volume, volume)),
            (["tag", "-F", Pipe, "v1"], tree, false, NamedBy(Pipe, pipe), NamedBy(Pipe, pipe)),
        ];
        (string[], string, bool, string?, string?)[] systems = hosted is null
            ? onWindows
            : [(["ls-remote", hosted], tree, false, Opened($"it names '{hosted}'"), Opened($"it names '{hosted}'"))];

        foreach (var (arguments, directory, meets, refused, standing) in systems.Concat(new (string[], string, bool, string?, string?)[]
        {
            (["fetch", "--", "../other"], below, false, other, null),
            (["fetch", "-"], tree, true, null, Opened("it names '-'")),
            (["ls-remote", escaped], tree, false, Opened($"it names '{escaped}'"), Opened($"it names '{escaped}'")),
            (["ls-remote", slashed], tree, false, Opened($"it names '{slashed}'"), Opened($"it names '{slashed}'")),
            (["ls-remote", "~/written"], tree, false, Opened("it names '~/written'"), Opened("it names '~/written'")),
            (["ls-remote", "~nobody/x"], tree, false, user, user),
            (["ls-remote", bare], tree, false, Opened($"it names '{bare}'"), Opened($"it names '{bare}'")),
            (["ls-remote", linked], tree, false, Opened($"it names '{linked}'"), Opened($"it names '{linked}'")),
            (["tag", "-F", "NOTES.md", "v1"], tree, true, null, Stands("its option '-F' names 'NOTES.md'")),
            (["tag", "-FNOTES.md", "v1"], tree, true, null, Stands("its option '-F' names 'NOTES.md'")),
            (["tag", "-aF", "NOTES.md", "v1"], tree, true, null, Stands("its option '-F' names 'NOTES.md'")),
            (["tag", "--file=NOTES.md", "v1"], tree, true, null, Stands("its option '--file' names 'NOTES.md'")),
            (["tag", "--fi", "NOTES.md", "v1"], tree, true, null, Stands("its option '--file' names 'NOTES.md'")),
            (["-c", "a.b=c", "notes", "add", "-F", "../NOTES.md"], below, false, OutOfTop("its option '-F' names '../NOTES.md'", temp.Combine("NOTES.md")), null),
            (["notes", "add", "-F", "NOTES.md"], below, true, null, Stands("its option '-F' names 'NOTES.md'")),
            (["pack-objects", "out"], tree, true, null, Stands("it names 'out'")),
            (["pack-objects", "../p"], below, false, OutOfTop("it names '../p'", temp.Combine("p")), null),
            (["repack", "--expire-to=../p"], below, false, OutOfTop("its option '--expire-to' names '../p'", temp.Combine("p")), null),
            (["repack", "--filter=blob:none", "--filter-to", "../p"], below, false, OutOfTop("its option '--filter-to' names '../p'", temp.Combine("p")), null),
            (["repack", "--filter=blob:none"], tree, false, null, null),
            (["gc", "--expire-to", "../p"], below, false, OutOfTop("its option '--expire-to' names '../p'", temp.Combine("p")), null),
            (["rev-parse", "--resolve-git-dir", "../x"], below, true, OutOfTop("its option '--resolve-git-dir' names '../x'", temp.Combine("x")), Stands("its option '--resolve-git-dir' names '../x'")),
            (["fast-import", "--export-marks=marks"], tree, true, null, Stands("its option '--export-marks' names 'marks'")),
            (["fast-import", "--export-marks=../x"], below, true, OutOfGit("its option '--export-marks' names '../x'", Path.Combine(git, "info", "x")), Stands("its option '--export-marks' names '../x'")),
            (["fast-import", "--relative-marks", "--export-marks=../../config"], tree, false, OutOfGit("its option '--export-marks' names '../../config'", Path.Combine(git, "config")), Stands("its option '--export-marks' names '../../config'")),
            (["fast-import", "--relative-marks", "--no-relative-marks", "--import-marks=marks"], below, true, null, Stands("its option '--import-marks' names 'marks'")),
            (["fast-import", "--no-relative-marks", "--relative-marks", "--import-marks=marks"], below, false, null, Stands("its option '--import-marks' names 'marks'")),
            (["fast-import", "--rewrite-submodules-from=s:../../x"], tree, false, OutOf("its option '--rewrite-submodules-from' names '../../x'", Path.GetFullPath(Path.Combine(temp.Path, "..", "x"))), null),
            (["fast-import", "--rewrite-submodules-to", "s:-"], below, true, null, Stands("its option '--rewrite-submodules-to' names './-'")),
            (["fast-import", "--rewrite-submodules-from=nocolon"], tree, false, null, null),
            (["tag", "-F", ":(optional)../x", "v1"], tree, false, OutOf("its option '-F' names '../x'", temp.Combine("x")), null),
            (["merge-file", "a.txt", "b.txt", "c.txt"], tree, true, null, Stands("it names 'a.txt'")),
            (["merge-file", "../x", "a.txt", "b.txt"], tree, true, OutOf("it names '../x'", temp.Combine("x")), Stands("it names 'a.txt'")),
            (["unpack-file", "abc"], tree, true, null, null),
            (["fetch", "inside"], tree, true, null, Opened("it names 'inside', a remote whose address is 'sub/r'")),
            (["fetch", "unknown", "main:refs/heads/x"], tree, true, null, Opened("it names 'unknown'")),
            (["fetch", "."], tree, true, null, Opened("it names '.'")),
            (["fetch", "sub/dir"], tree, true, null, Opened("it names 'sub/dir'")),
            (["fetch", "team/in"], tree, true, null, Opened("it names 'team/in', a remote whose address is 'sub/team'")),
            (["remote", "add", "-t", "main", "x", "sub/r"], tree, true, null, Opened("it names 'sub/r'")),
            (["fetch", "origin", "main:refs/heads/x"], tree, false, null, null),
            (["fetch", "origin", "+refs/heads/*:refs/remotes/origin/*"], tree, false, null, null),
            (["fetch"], tree, false, null, null),
            (["remote", "get-url", "origin"], tree, false, null, null),
            (["remote", "set-url", "origin", "../x"], tree, false, null, null),
            (["ls-remote", "origin"], tree, false, null, null),
            (["ls-remote", "origin", "refs/heads/sub"], tree, false, null, null),
            (["push", "origin", "main"], tree, false, null, null),
            (["fetch", "--multiple", "../other", "origin"], tree, false, null, null),
            (["tag", "-F", "-", "v1"], tree, false, null, null),
            (["tag", "-m", "x", "v1"], tree, false, null, null),
            (["tag", "-F", outside, "v1"], tree, false, null, null),
            (["tag", "-F", linked, "v1"], tree, false, null, null),
            (["pack-objects", "--stdout"], tree, false, null, null),
            (["fetch", "https://example.invalid/r.git", "main:refs/heads/x"], tree, false, null, null),
            (["ls-remote", "file://" + outside], tree, false, null, null),
            (["rev-parse", "--resolve-git-dir", outside], tree, false, null, null),
            (["rev-parse", "HEAD"], tree, false, null, null),
            (["status", "--", "../x"], tree, false, null, null),
            (["config", "--file", "../x.cfg", "--list"], tree, false, OutOf("its option '--file' names '../x.cfg'", temp.Combine("x.cfg")), null),
            (["push", "--repo=../other", "main"], tree, true, Out("its option '--repo' names '../other'", temp.Combine("other")), Opened("it names 'main'")),
            (["fetch", "--", "../other"], tree, false, other, null),
            (["fetch", "--depth", "1", "../other"], tree, false, other, null),
            (["fetch", "--fil", "blob:none", "../other"], tree, false, other, null),
            (["fetch", "up"], tree, false, up, null),
            (["remote", "show", "-n", "up"], tree, false, up, null),
            (["remote", "add", "-t", "main", "up2", "../up2"], tree, false, Out("it names '../up2'", temp.Combine("up2")), null),
            (["push"], tree, false, Out("it names no repository, and git pushes to 'up', a remote whose address is '../up'", temp.Combine("up")), null),
            (["fetch", "--multiple", "g"], tree, false, upOfG, null),
            (["fetch", "--multiple", "--no-multiple", written], tree, false, Opened($"it names '{written}'"), Opened($"it names '{written}'")),
            (["fetch", "g"], tree, true, upOfG, Opened("it names 'g'")),
            (["fetch", "--all"], tree, true, Out("its option '--all' reaches 'up', a remote whose address is '../up'", temp.Combine("up")), Opened("its option '--all' reaches 'inside', a remote whose address is 'sub/r'")),
            (["fetch", "team/up"], tree, false, teamUp, teamUp),
            (["maintenance", "register", "--config-file", "../c"], below, false, OutOfTop("its option '--config-file' names '../c'", temp.Combine("c")), null),
            (["config", "-f", inTree, "--list"], tree, false, WrittenBy($"its option '-f' names '{inTree}'"), Stands($"its option '-f' names '{inTree}'")),
            (["index-pack", "-o", idx, outside], tree, false, WrittenBy($"its option '-o' names '{idx}'"), Stands($"its option '-o' names '{idx}'")),
            (["ls-remote", "file://" + written], tree, false, writtenAddress, writtenAddress),
            (["fast-import", "--allow-unsafe-features"], tree, false, Unweighed, Unweighed),
            (["fast-import", $"--export-marks={idx}", "--allow-unsafe-features"], tree, false, WrittenBy($"its option '--export-marks' names '{idx}'"), Stands($"its option '--export-marks' names '{idx}'")),
        }))
        {
            Assert.Equal((meets, refused, standing), GitMirrors.Naming(arguments, directory, tree, writes, ReachOf(arguments, listed), placing, git));
        }

        // No word, and one remote, not origin: git reaches it, so it is weighed. A remote of an empty name is one too, named
        // as git's make_remote names it - remote..url a remote '.url' - and reached by its name, and by --all.
        var alone = ConfigListed(("remote.up.url", written));
        var unnamed = ConfigListed(("remote..url", written));

        foreach (var (verb, goes) in new[] { ("push", "pushes to"), ("fetch", "reaches"), ("ls-remote", "reaches") })
        {
            var opened = Opened($"it names no repository, and git {goes} 'up', its one remote, a remote whose address is '{written}'");
            var openedUnnamed = Opened($"it names no repository, and git {goes} '.url', its one remote, a remote whose address is '{written}'");

            Assert.Equal((false, opened, opened), GitMirrors.Naming([verb], tree, tree, writes, ReachOf([verb], alone), placing, git));
            Assert.Equal((false, openedUnnamed, openedUnnamed), GitMirrors.Naming([verb], tree, tree, writes, ReachOf([verb], unnamed), placing, git));
        }

        var allUnnamed = Opened($"its option '--all' reaches '.url', a remote whose address is '{written}'");
        var namedUnnamed = Opened($"it names '.url', a remote whose address is '{written}'");

        Assert.Equal((false, allUnnamed, allUnnamed), GitMirrors.Naming(["fetch", "--all"], tree, tree, writes, ReachOf(["fetch", "--all"], unnamed), placing, git));
        Assert.Equal((false, namedUnnamed, namedUnnamed), GitMirrors.Naming(["push", ".url"], tree, tree, writes, ReachOf(["push", ".url"], unnamed), placing, git));

        const string Unlisted = "git could not list its configuration (fatal: bad config line 1 in file x)";

        Assert.Equal((false, $"which repositories it reaches is not known: {Unlisted}", $"which repositories it reaches is not known: {Unlisted}"), GitMirrors.Naming(["fetch", "origin"], tree, tree, writes, GitRemoteReach.NotKnown(Unlisted), placing, git));
        Assert.Equal((false, "which repositories it reaches is not known: git was not asked", "which repositories it reaches is not known: git was not asked"), GitMirrors.Naming(["push"], tree, tree, writes, null, placing, git));
        Assert.Equal((false, null, null), GitMirrors.Naming(["remote", "get-url", "origin"], tree, tree, writes, null, placing, git));
    }

    /// <summary>
    /// A repository's path is placed where the system opens it as git hands it (<see cref="GitLocalPlace"/>): on Linux and
    /// macOS a <c>..</c> after a link taken after the link is followed - so a path whose text leaves the places the work
    /// writes but which the system follows back into them is weighed there, and one read from the tree's top whose text
    /// stays in the tree but which a link leads out of is out of it - and on Windows off the name before it, as Win32 makes
    /// a path whole; a path whose way passes through a directory the work writes, a link of it or a <c>..</c> after it, is
    /// the work's, refused both ways; a file a command line names is placed so too, and as it stands weighed there wherever
    /// it is read from - the tree's mirror meeting a command line one of whose names, read from where git is asked, stays in
    /// the tree, wherever another leads, and none whose names all lead out of it; a tree spelt through a link holds what
    /// lies in it; and a <c>.git</c> file's relative path is read from the directory the file is in.
    /// </summary>
    [Fact]
    public void APathGitOpens_IsPlacedWhereTheSystemOpensIt()
    {
        using var temp = new TempDirectory();
        var trees = temp.Combine("w", "trees");
        var tree = Path.Combine(trees, "a");
        var written = temp.Combine("written");
        var alias = temp.Combine("alias");
        var relative = temp.Combine("relative");
        var deep = temp.Combine("deep");
        var plain = temp.WriteFile(Path.Combine("p1", "p2", "plain"), "gitdir: ../../written/g\n");
        Directory.CreateDirectory(Path.Combine(tree, "d1", "d2", "d3"));
        Directory.CreateDirectory(Path.Combine(tree, "sub"));
        Directory.CreateDirectory(Path.Combine(deep, "d1", "d2", "d3"));
        Directory.CreateDirectory(relative);
        File.WriteAllText(Path.Combine(relative, ".git"), "gitdir: ../written/g\n");
        File.WriteAllText(Path.Combine(deep, "d1", "d2", "d3", ".git"), "gitdir: ../../written/g\n");
        TestLinks.DirectoryLink(Path.Combine(tree, "l"), Path.Combine(tree, "d1", "d2", "d3"));
        TestLinks.DirectoryLink(Path.Combine(deep, "l"), Path.Combine(deep, "d1", "d2", "d3"));
        TestLinks.DirectoryLink(Path.Combine(tree, "here"), tree);
        TestLinks.DirectoryLink(alias, trees);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());
        var writes = new WorkWritten([[written, tree]]);
        (bool, string?, string?) Named(string[] arguments, string at) => GitMirrors.Naming(arguments, at, at, writes, ReachOf(arguments, ConfigListed()), placing, Path.Combine(at, ".git"));
        var back = string.Join('/', tree, "l", "..", "..", "..", "x");
        var outward = string.Join('/', "here", "..", "x");
        var real = Opened($"it names '{back}'");
        var outOf = $"it names '{outward}', which leads to '{Path.Combine(trees, "x")}', out of the tree from its top, where git reads a path it reaches, "
            + "and git runs over the tree's mirror, where that path leads elsewhere - a path out of the tree is given whole";
        string Way(string said) => $"{said}, whose way passes through '{tree}', a place an isolated agent's work writes, so where git would open it as it stands is the work's to choose, under that repository's configuration and, for a push, its hooks";

        // Windows makes each path whole by its text before it opens it: the '..' takes the link off with it. On Linux and
        // macOS the tree, which the work writes, looks 'here' up: where it leads is the work's to choose.
        Assert.Equal(OperatingSystem.IsWindows() ? (false, null, null) : (false, real, real), Named(["ls-remote", back], tree));
        Assert.Equal(OperatingSystem.IsWindows() ? (true, null, Opened($"it names '{outward}'")) : (false, outOf, Way($"it names '{outward}'")), Named(["ls-remote", outward], tree));

        // A directory the work writes on the way decides where git opens a path, wherever it leads now: a link of the tree's
        // to a place no work writes, and a '..' after a plain directory of it - taken after the directory on Linux and
        // macOS, off the text on Windows.
        var elsewhere = temp.Combine("elsewhere");
        Directory.CreateDirectory(elsewhere);
        TestLinks.DirectoryLink(Path.Combine(tree, "out"), elsewhere);
        var through = Path.Combine(tree, "out", "r");
        var past = string.Join('/', tree, "d1", "..", "..", "x");

        Assert.Equal((false, Way($"it names '{through}'"), Way($"it names '{through}'")), Named(["ls-remote", through], tree));
        Assert.Equal(OperatingSystem.IsWindows() ? (false, null, null) : (false, Way($"it names '{past}'"), Way($"it names '{past}'")), Named(["ls-remote", past], tree));

        // A file a command line names is placed so too: read from where git is asked by way of a link back to the tree, out
        // of it; named whole by way of a link and back, in the tree, which the work writes.
        var config = string.Join('/', "here", "..", "git", "config");
        var file = string.Join('/', tree, "l", "..", "..", "..", "f");
        string ConfigOut(string said) => $"{said}, which leads to '{Path.Combine(trees, "git", "config")}', out of the tree from where it is asked, and git runs "
            + "over the tree's mirror, where that name leads elsewhere - a name out of the tree is given whole";
        var fileWritten = $"it names '{file}', a place an isolated agent's work writes, which git would open as it stands - a file of the tree is named "
            + "from where git is asked, so git opens it over the tree's mirror";
        string Stands(string said) => $"{said}, a place an isolated agent's work writes, which git would open as it stands";

        // As it stands, over the tree itself, each is opened where the system opens it, wherever it is read from.
        string ConfigStands(string said) => OperatingSystem.IsWindows()
            ? Stands(said)
            : $"{said}, whose way passes through '{tree}', a place an isolated agent's work writes, so where git would open it as it stands is the work's to choose";
        var named = $"it names '{config}'";
        var marks = $"its option '--export-marks' names '{config}'";

        // The tree's mirror meets a command line that names a file in the tree from where git is asked - 'b' and 'c' - wherever
        // another it names leads; one whose names all lead out of the tree, by a link on Linux and macOS, meets none.
        Assert.Equal((true, OperatingSystem.IsWindows() ? null : ConfigOut(named), ConfigStands(named)), Named(["merge-file", config, "b", "c"], tree));
        Assert.Equal(OperatingSystem.IsWindows() ? (true, null, Stands("it names 'b'")) : (true, fileWritten, Stands($"it names '{file}'")), Named(["merge-file", file, "b", "c"], tree));
        Assert.Equal((OperatingSystem.IsWindows(), OperatingSystem.IsWindows() ? null : ConfigOut(marks), ConfigStands(marks)), Named(["fast-import", $"--export-marks={config}"], tree));
        Assert.Equal((true, null, Opened("it names 'sub'")), Named(["ls-remote", "sub"], Path.Combine(alias, "a")));
        Assert.Equal((false, Opened($"it names '{relative}'"), Opened($"it names '{relative}'")), Named(["ls-remote", relative], tree));

        // A .git file's relative path joined to the path git tried, and the whole opened: its '..' after a link taken off the
        // text on Windows, after the link elsewhere. A path tried with no '/' - a file itself, spelt by Windows' own
        // separators - has it read from the tree's top.
        var linked = Path.Combine(deep, "l");
        var joined = Opened($"it names '{linked}'");
        var spelt = Opened($"it names '{plain}'");
        Assert.Equal(OperatingSystem.IsWindows() ? (false, joined, joined) : (false, null, null), Named(["ls-remote", linked], tree));
        Assert.Equal(OperatingSystem.IsWindows() ? (false, null, null) : (false, spelt, spelt), Named(["ls-remote", plain], tree));
    }

    /// <summary>
    /// A <c>.git</c> file's relative path is read from the directory git names the file in, as git spells it, and not from
    /// where a link to the file leads (<c>read_gitfile</c>).
    /// </summary>
    [Fact]
    public void AGitFilesRelativePath_IsReadFromTheDirectoryGitNamesItIn_NotWhereALinkToItLeads()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var written = temp.Combine("written");
        var linked = temp.Combine("linked");
        var file = temp.WriteFile(Path.Combine("deep", "er", "gitfile"), "gitdir: ../written/g\n");
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(linked);
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(linked, ".git"), file));
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());
        var writes = new WorkWritten([[written]]);
        string[] arguments = ["ls-remote", linked];

        Assert.Equal(
            (false, Opened($"it names '{linked}'"), Opened($"it names '{linked}'")),
            GitMirrors.Naming(arguments, tree, tree, writes, ReachOf(arguments, ConfigListed()), placing, Path.Combine(tree, ".git")));
    }

    /// <summary>
    /// A path git would open as it stands where whether the work writes a place it may open cannot be told - where it leads
    /// cannot be - is refused both ways, saying so with why, never as a place the work writes (<see cref="WrittenAnswer.CannotBeTold"/>).
    /// </summary>
    [Fact]
    public void APathGitOpensWhereWhetherTheWorkWritesItCannotBeTold_IsRefusedBothWays_SayingSo()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var plain = temp.Combine("plain");
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(plain);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());
        string? asked = null;
        var writes = new WorkWritten([[temp.Combine("written")]], place => throw new IOException($"'{asked ??= place}' leads nowhere the tool can tell."));
        string[] arguments = ["ls-remote", plain];

        var naming = GitMirrors.Naming(arguments, tree, tree, writes, ReachOf(arguments, ConfigListed()), placing, Path.Combine(tree, ".git"));

        var refused = $"it names '{plain}', and whether an isolated agent's work writes '{asked}' cannot be told ('{asked}' leads nowhere the tool can tell), "
            + "so where git would open it as it stands may be the work's to choose, under that repository's configuration and, for a push, its hooks";
        Assert.NotNull(asked);
        Assert.Equal((false, refused, refused), naming);
    }

    /// <summary>
    /// A path git opens here, or a file:// address's host, is unplaced where git's host_end reads a host in brackets in it -
    /// at its start, or after its first @[, closed by a ] - and read as it stands where no ] closes it, as git reads it
    /// whole, by the one reading of a bracketed host (HostedOperands.Bracketed); one whose escapes spell no UTF-8 is
    /// unplaced saying so (HostedOperands.GitDecoded). Red where a [ alone is read as a bracketed host (GitLocalPlace).
    /// </summary>
    [Theory]
    [InlineData("[h]x", "git reads a bracketed host in it")]
    [InlineData("me@[h]x", "git reads a bracketed host in it")]
    [InlineData("file://[h]/x", "git reads a bracketed host in it")]
    [InlineData("[h", null)]
    [InlineData("me@[h", null)]
    [InlineData("file:///x%FF", "its %-escapes spell no UTF-8 name")]
    public void APathGitReadsABracketedHostIn_IsUnplaced_OneNoBracketCloses_ReadAsItStands(string address, string? unplaced)
    {
        using var temp = new TempDirectory();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());

        Assert.Equal(unplaced, GitLocalPlace.Of(address, temp.Path, placing).Unplaced);
    }

    /// <summary>
    /// A path whose place the tool cannot work out is refused both ways with why (<see cref="GitLocalPlace"/>): one that
    /// cannot be made whole, a NUL in it; one along which links lead round to each other - a file's a command line names, as
    /// a repository's; one where a <c>.git</c> file cannot be read, the path it names no UTF-8; and one whose way, or the way
    /// of a <c>.git</c> file there, leads past a place the walk of links cannot see past (<see cref="UntoldPathException"/>),
    /// naming the place, never raised past the git it is asked of.
    /// </summary>
    [Fact]
    public void APathWhosePlaceCannotBeWorkedOut_IsRefusedBothWays_WithWhy()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var unread = temp.Combine("unread");
        var looped = temp.Combine("loop0", "r");
        const string Nul = "nul\0r";
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(unread);
        File.WriteAllBytes(Path.Combine(unread, ".git"), [.. "gitdir: "u8, 0xFF, 10]);

        // The loop's first link is made a directory until the second can lead to it, then a link to the second.
        Directory.CreateDirectory(temp.Combine("loop0"));
        TestLinks.DirectoryLink(temp.Combine("loop1"), temp.Combine("loop0"));
        Directory.Delete(temp.Combine("loop0"));
        TestLinks.DirectoryLink(temp.Combine("loop0"), temp.Combine("loop1"));

        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());
        (bool, string?, string?) Named(string address) => GitMirrors.Naming(["ls-remote", address], tree, tree, WorkWritten.None, ReachOf(["ls-remote", address], ConfigListed()), placing, Path.Combine(tree, ".git"));
        string Unplaced(string address, string why) => $"it names '{address}', which git opens at a place the tool cannot work out: {why}";
        var unwhole = Unplaced(Nul, $"its path cannot be made whole ({Assert.Throws<ArgumentException>(() => Path.GetFullPath(Nul, tree)).Message})");
        var cycle = Unplaced(looped, $"where the system opens its path cannot be told ({Assert.Throws<LinkCycleException>(() => files.Opened(looped, tree)).Message})");
        var unreadable = Unplaced(unread, $"a .git file there could not be read ({Assert.Throws<IOException>(() => GitMirrors.FollowedOn(files)(Path.Combine(unread, ".git"))).Message})");

        Assert.Equal((false, unwhole, unwhole), Named(Nul));
        Assert.Equal((false, cycle, cycle), Named(looped));
        Assert.Equal((false, unreadable, unreadable), Named(unread));
        Assert.Equal((true, cycle, cycle), GitMirrors.Naming(["merge-file", looped, "a", "b"], tree, tree, WorkWritten.None, null, placing, Path.Combine(tree, ".git")));

        var past = temp.Combine("past", "r");
        var place = new UntoldPathException(past, temp.Combine("past"), "is a link whose target could not be read");
        (bool, string?, string?) Past(GitPlacing placed) => GitMirrors.Naming(["ls-remote", past], tree, tree, WorkWritten.None, ReachOf(["ls-remote", past], ConfigListed()), placed, Path.Combine(tree, ".git"));
        var unseen = Unplaced(past, $"where the system opens its path cannot be told ({place.Message})");
        var unseenFile = Unplaced(past, $"a .git file there could not be read ({place.Message})");

        Assert.Equal((false, unseen, unseen), Past(placing with { Opened = (path, from) => path.StartsWith(past, StringComparison.Ordinal) ? throw place : placing.Opened(path, from) }));
        Assert.Equal((false, unseenFile, unseenFile), Past(placing with { Followed = path => path.StartsWith(past, StringComparison.Ordinal) ? throw place : placing.Followed(path) }));
    }

    /// <summary>
    /// A repository of the tree a git of the tool's reaches by a path is met over the tree's mirror only where git's opening
    /// of it (<c>enter_repo</c>) takes what the mirror holds by its rules of a git directory - the mirror's own git, a
    /// <c>.git</c> directory, a <c>.git</c> file it judged - before the sync and once it is done: a directory not named
    /// <c>.git</c> that holds a <c>HEAD</c>, a bare repository's, and a file at a place it tries, which git takes for a
    /// <c>.git</c> file and follows, are the work's own inodes in the mirror, and are refused, said, as is a link at a place
    /// it tries that the walk did not see - put there since - which git would follow; a place git takes ends the tries, as it
    /// ends git's: the top's own <c>.git</c>, a linked worktree's file among them, and over the mirror the mirror of the git
    /// directories its top's <c>.git</c> leads to.
    /// </summary>
    [Fact]
    public void ARepositoryOfTheTreeTheMirrorHoldsAsTheWorksOwnFiles_IsRefusedOverTheMirror()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var bare = Path.Combine(tree, "sub", "r");
        var gitFile = Path.Combine(tree, "sub", "s.git");
        Directory.CreateDirectory(Path.Combine(bare, "objects"));
        Directory.CreateDirectory(Path.Combine(bare, "refs"));
        File.WriteAllText(Path.Combine(bare, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(gitFile, "gitdir: t/.git\n");
        Directory.CreateDirectory(Path.Combine(tree, "sub", "t", ".git", "refs"));
        File.WriteAllText(Path.Combine(tree, "sub", "t", ".git", "HEAD"), "ref: refs/heads/main\n");
        Directory.CreateDirectory(Path.Combine(tree, "sub", "u"));
        File.WriteAllText(Path.Combine(tree, "sub", "u", ".git"), "gitdir: ../t/.git\n");
        Directory.CreateDirectory(Path.Combine(tree, "sub", "v", ".git"));
        File.WriteAllText(Path.Combine(tree, "sub", "v", ".git", "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(tree, "sub", "v", "HEAD"), "ref: refs/heads/main\n");
        Directory.CreateDirectory(Path.Combine(tree, ".git"));
        File.WriteAllText(Path.Combine(tree, ".git", "HEAD"), "ref: refs/heads/main\n");
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());
        var common = Path.Combine(tree, ".git");
        (bool, string?, string?) Named(string address, bool synced)
            => GitMirrors.Naming(["push", address], tree, tree, WorkWritten.None, ReachOf(["push", address], ConfigListed()), placing, common, synced);

        foreach (var synced in new[] { false, true })
        {
            Assert.Equal(
                (true, $"it names 'sub/r', and git's opening of a repository may take '{bare}' for one - a directory that holds a HEAD, not named .git - which the "
                    + "tree's mirror holds as the work's own files, its configuration and hooks among them", null),
                Named("sub/r", synced));
            Assert.Equal(
                (true, $"it names 'sub/s', and git's opening of a repository takes '{gitFile}', a file, for a .git file and follows it, and over the tree's mirror "
                    + "that file is the work's own", null),
                Named("sub/s", synced));
            Assert.Equal((true, null, null), Named("sub/t", synced));
            Assert.Equal((true, null, null), Named("sub/u", synced));
            Assert.Equal((true, null, null), Named("sub/v", synced));
            Assert.Equal((true, null, null), Named(".", synced));
        }

        // A linked worktree's top: its .git a file, which git takes first, whatever else the top holds.
        var worktree = temp.Combine("worktree");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: g\n");
        File.WriteAllText(Path.Combine(worktree, "HEAD"), "ref: refs/heads/main\n");

        Assert.Equal((true, null, null), GitMirrors.Naming(["push", "."], worktree, worktree, WorkWritten.None, ReachOf(["push", "."], ConfigListed()), placing, common));

        // Over the mirror, whose top's .git leads to the mirror of the git directories, which git enters as its own.
        var mirrored = temp.Combine("mirror");
        var mirroredGit = temp.Combine("git");
        Directory.CreateDirectory(mirrored);
        Directory.CreateDirectory(Path.Combine(mirroredGit, "refs"));
        File.WriteAllText(Path.Combine(mirroredGit, "HEAD"), "ref: refs/heads/main\n");
        TestLinks.DirectoryLink(Path.Combine(mirrored, ".git"), mirroredGit);

        Assert.Equal(
            (true, null, null),
            GitMirrors.Naming(["push", "."], mirrored, mirrored, WorkWritten.None, ReachOf(["push", "."], ConfigListed()), placing, mirroredGit, synced: true));

        // A link at a place git tries that the walk did not see, put there since.
        var raced = Path.Combine(tree, "sub", "w");
        var racing = new GitPlacing(
            null,
            _ => null,
            (spelt, from) => new OpenedPath(Path.GetFullPath(spelt, from), []),
            place => place == raced ? PathKind.Link : PathKind.None,
            _ => false, OperatingSystem.IsWindows());

        Assert.Equal(
            (true, $"it names 'sub/w', and '{raced}' is a link the tool did not follow, which git's opening of a repository would", null),
            GitMirrors.Naming(["push", "sub/w"], tree, tree, WorkWritten.None, ReachOf(["push", "sub/w"], ConfigListed()), racing, common));
    }

    /// <summary>
    /// A file a command line names that is a FIFO, a device or a socket where git would open it is refused both ways, said -
    /// told by one look at what it is, never by an open, which would wait for ever: one given whole, a device among them, and
    /// one of the tree.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFileNamedThatIsAFifoOrADevice_IsRefusedBothWays_NeverOpened()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var pipe = temp.Combine("pipe");
        var inTree = Path.Combine(tree, "p");
        Directory.CreateDirectory(tree);
        TestLinks.Fifo(pipe);
        TestLinks.Fifo(inTree);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows());
        (bool, string?, string?) Named(string[] arguments) => GitMirrors.Naming(arguments, tree, tree, WorkWritten.None, null, placing, Path.Combine(tree, ".git"));
        string Special(string named, string place) => $"{named}, which leads to '{place}', a FIFO, a device or a socket, which git would wait on or read what no file holds";
        var whole = Special($"its option '-F' names '{pipe}'", pipe);
        var device = Special("its option '-F' names '/dev/zero'", "/dev/zero");
        var ofTree = Special("its option '--rewrite-submodules-from' names 'p'", inTree);

        Assert.Equal((false, whole, whole), Named(["tag", "-F", pipe, "v1"]));
        Assert.Equal((false, device, device), Named(["tag", "-F", "/dev/zero", "v1"]));
        Assert.Equal((true, ofTree, ofTree), Named(["fast-import", "--rewrite-submodules-from=s:p"]));
    }

    /// <summary>
    /// A place a name of a command line leads to that the harness could not tell from a FIFO, a device or a socket is no
    /// refusal of git's over the mirror (128): a file failure the harness met, raised in its own code naming the name, on
    /// every system.
    /// </summary>
    [Fact]
    public void ANamedPlaceThatCouldNotBeToldFromAFifo_EndsInTheCodeOfAFileFailure()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        Directory.CreateDirectory(tree);
        var message = temp.WriteFile("message.txt", "v1\n");
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var placing = new GitPlacing(temp.Path, GitMirrors.FollowedOn(files), files.Opened, files.KindOf, _ => throw new IOException("the device is not ready"), OperatingSystem.IsWindows());

        var raised = Assert.Throws<HarnessException>(() => GitMirrors.Naming(["tag", "-F", message, "v1"], tree, tree, WorkWritten.None, null, placing, Path.Combine(tree, ".git")));

        Assert.Equal(
            (HarnessExit.FileFailed, $"its option '-F' names '{message}': whether the place git opens it at is a FIFO, a device or a socket could not be told: the device is not ready."),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// The directories a name's walk looks in on its way are each weighed as the walk reached it
    /// (<see cref="GitPlaced.Ways"/>), a name at a time from where the one above it stands (<see cref="WorkWritten"/>): what
    /// is weighed of a name grows as its length does, never as the paths of its directories together - one down n
    /// directories, and one that goes on down and back up by <c>..</c> n times below them, looking in each again - counted by
    /// the steps each character read or made takes (<see cref="LinearWork"/>), never by a clock; and each directory told is
    /// kept, in order, each time it is told, as the very place the walk reached (<see cref="OpenedPath.Walked"/>).
    /// </summary>
    [Fact]
    public void TheWaysANamesWalkLooksIn_AreWeighedLinearlyInItsLength()
    {
        var tree = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "linear", "tree"));

        // A walk that looks each name up in turn in the directory the names before it lead to, telling each, as the system's:
        // each a name below the one before it, as a walk makes them, and a '..' the one above it.
        static string Walk(string spelt, string from, Action<WalkedPath> tell)
        {
            var at = WalkedPath.Whole(from);

            foreach (var name in spelt.Split('/'))
            {
                tell(at);
                at = name == ".." ? at.Above! : at.Then(name);
            }

            return at.Text;
        }

        var placing = new GitPlacing(
            null,
            _ => null,
            (spelt, from) => OpenedPath.Walked(tell => Path.IsPathFullyQualified(spelt) ? spelt : Walk(spelt, from, tell)),
            _ => PathKind.None,
            _ => false, OperatingSystem.IsWindows());

        // A place the work writes beside the tree, which no way passes through: every run weighed. Made anew for each size,
        // as each git of the tool's reads it anew (GitDirectoryPins.Written): the walk it keeps of where each directory stands
        // keeps the tree's root, whole, once stood, so one made for every size would stand it in the first size's count alone.
        static WorkWritten Written(string tree) => new([[Path.Join(Path.GetDirectoryName(tree), "written")]]);

        _ = LinearWork.Holds(
            size =>
            {
                var down = string.Join('/', Enumerable.Repeat("d", size)) + "/f";
                var runs = string.Join('/', [.. Enumerable.Repeat("d", size), .. Enumerable.Repeat("x/..", size), "f"]);
                var written = Written(tree);

                return () =>
                {
                    _ = GitMirrors.Naming(["merge-file", down, "b", "c"], tree, tree, written, null, placing, Path.Join(tree, ".git"));
                    _ = GitMirrors.Naming(["merge-file", runs, "b", "c"], tree, tree, written, null, placing, Path.Join(tree, ".git"));
                };
            },
            30,
            "the steps of the places a name's way is weighed by");

        // Each directory told is kept, in order, each time it is told: the very place the walk reached, nothing of it made.
        var top = WalkedPath.Whole(tree);
        var below = top.Then("b");
        var besideIt = top.Then("bc");
        var opened = OpenedPath.Walked(tell =>
        {
            tell(top);
            tell(below);
            tell(besideIt);
            tell(top);

            return tree;
        });

        Assert.Equal(tree, opened.Path);
        Assert.Equal(4, opened.LookedIn.Count);
        Assert.Same(top, opened.LookedIn[0]);
        Assert.Same(below, opened.LookedIn[1]);
        Assert.Same(besideIt, opened.LookedIn[2]);
        Assert.Same(top, opened.LookedIn[3]);
    }

    /// <summary>
    /// What a git of the tool's reaches by its remotes is asked again where what it names is weighed last, under the hold
    /// git runs in, over the mirror git then reads (<see cref="GitMirrors.MeetAsync"/>), on every system: a configuration
    /// the work changed after the first question, carried by the sync, is what is weighed - a remote's address now in a
    /// place a launch's work writes refused, said, git never run; and where the tree's mirror is git's work tree - where an
    /// open can wait - one now of the tree, which none was when the sync was chosen, refused, as no sync of the tree was
    /// chosen for it; where the tree itself is git's, run. The legacy files a remote is looked up in then are the mirror's
    /// git reads, never the git directory's: one there naming a place the work writes is not what git reads.
    /// </summary>
    [Fact]
    public async Task WhatAGitReaches_IsAskedAgainOnceTheMirrorIsSynced_AsGitThenReadsIt()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var tree = temp.Combine("tree");
        var gitDirectory = temp.Combine("git");
        var written = other.Combine("written");
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(gitDirectory);
        Directory.CreateDirectory(written);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "a");
        File.WriteAllBytes(Path.Combine(gitDirectory, "index"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(gitDirectory, "config"), "[remote \"origin\"]\n\turl = https://example.invalid/r.git\n");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, gitDirectory, gitDirectory, written: [written], writesGitDirectory: true);
        var token = TestContext.Current.CancellationToken;

        // git answers the first question of its configuration with origin's address elsewhere, and each after it with 'later'.
        (GitClient Git, List<ProcessRequest> Requests) Answering(string later)
        {
            var asked = 0;

            return Scripted(
                pins,
                mirrors: new GitMirrors(new HarnessFactory().FileSystem, WindowsDouble.Disks()),
                answer: request => RemotesAnswered(ConfigListed((
                    "remote.origin.url",
                    request.Arguments.Skip(GitGlobalOptions.SubcommandAt(request.Arguments)).SequenceEqual(GitRemotes.ConfigurationAsked) && Interlocked.Increment(ref asked) > 1
                        ? later
                        : "https://example.invalid/r.git")))(request));
        }

        var (toWritten, writtenRequests) = Answering(written);
        var refused = await toWritten.RunAsync(tree, ["fetch", "origin"], cancellationToken: token);

        Assert.Equal(
            (128, $"'git fetch origin' is refused in '{tree}', a tree an isolated agent works over: {Opened($"it names 'origin', a remote whose address is '{written}'")}"),
            (refused.ExitCode, refused.StandardError));
        Assert.Equal(["config", "remote", "config", "remote"], Verbs(writtenRequests));

        var (toTree, treeRequests) = Answering("sub");
        var ofTree = await toTree.RunAsync(tree, ["fetch", "origin"], cancellationToken: token);

        if (HeldDirectory.SystemNative.WaitsOnOpens)
        {
            Assert.Equal(
                (128, $"'git fetch origin' is refused in '{tree}', a tree an isolated agent works over: the repositories it reaches, asked again once the tree's "
                    + "mirror was synced, are now of the tree, which none was when the tool chose how to sync that mirror for it"),
                (ofTree.ExitCode, ofTree.StandardError));
            Assert.Equal(["config", "remote", "config", "remote"], Verbs(treeRequests));
        }
        else
        {
            Assert.True(ofTree.Succeeded, ofTree.StandardError);
            Assert.Equal(["config", "remote", "config", "remote", "fetch"], Verbs(treeRequests));
        }

        // A word the configuration git lists over the mirror names no remote by is looked up in the legacy files git there
        // reads - the mirror's, which leaves out every one the git directory keeps - never the git directory's own: one there
        // naming a place the work writes is not what git reads, and 'origin' is the path it spells, of the tree.
        Directory.CreateDirectory(Path.Combine(gitDirectory, "remotes"));
        File.WriteAllText(Path.Combine(gitDirectory, "remotes", "origin"), $"URL: {written}\n");
        var legacyAsked = 0;
        var (byLegacy, legacyRequests) = Scripted(
            pins,
            mirrors: new GitMirrors(new HarnessFactory().FileSystem, WindowsDouble.Disks()),
            answer: request => RemotesAnswered(
                request.Arguments.Skip(GitGlobalOptions.SubcommandAt(request.Arguments)).SequenceEqual(GitRemotes.ConfigurationAsked) && Interlocked.Increment(ref legacyAsked) > 1
                    ? ConfigListed()
                    : ConfigListed(("remote.origin.url", "https://example.invalid/r.git")))(request));
        var legacy = await byLegacy.RunAsync(tree, ["fetch", "origin"], cancellationToken: token);

        Assert.Equal(2, legacyAsked);

        if (HeldDirectory.SystemNative.WaitsOnOpens)
        {
            Assert.Equal(
                (128, $"'git fetch origin' is refused in '{tree}', a tree an isolated agent works over: the repositories it reaches, asked again once the tree's "
                    + "mirror was synced, are now of the tree, which none was when the tool chose how to sync that mirror for it"),
                (legacy.ExitCode, legacy.StandardError));
            Assert.Equal(["config", "remote", "config", "remote"], Verbs(legacyRequests));
        }
        else
        {
            Assert.True(legacy.Succeeded, legacy.StandardError);
            Assert.Equal(["config", "remote", "config", "remote", "fetch"], Verbs(legacyRequests));
        }
    }

    /// <summary>
    /// Which addresses a command line reaches by git's remotes is chosen as git chooses them (<see cref="GitRemotes.Chosen"/>),
    /// over git's own list of its configuration (<see cref="GitRemoteSettings"/>), each with what leads there: a word is a
    /// remote where the configuration names one - a name with a slash among them, a subsection's case kept, never one that
    /// starts with a slash - or where a legacy file keeps one, never by a dot or a slash, and else the address it spells; an
    /// empty address clears those before it for a newer git, which then reads the name, and an older git keeps them, so both
    /// are weighed; a remote with no address to fetch from reads a legacy file, then its name; a push reaches those it pushes
    /// to besides; a group's remotes are each looked up in turn, every group once, a cycle among them; --multiple reaches
    /// configured remotes, a legacy file's among them, and groups alone, the last of it and --no-multiple winning, by a whole
    /// name or a start; --all and a remote update every remote the skip settings of any git leave, skipDefaultUpdate alone
    /// among them, the last of --all and --no-all winning; no word, the branch's remote, else the sole remote where git
    /// has one alone, as a newer git picks it, and origin, as an older git does, fetch.all's remotes too, and for a push
    /// its push remote, remote.pushDefault, its remote, else so, a group's remotes as a word's - a name of no length, a word's
    /// or a branch's, given all the same, the address it spells; a remote update with no word the group default where one is set, and with a last word
    /// default where none is, every remote; a remote added, its address, a remote's name among them; a pull as a fetch, an
    /// option whose value one git takes from the next word and another only glued (its -j) weighing every word after it;
    /// and a fetch's newer options' values never taken for its repository. A legacy file that
    /// could not be read leaves what it reaches unknown; git's own options before the verb are every question's; the branch
    /// is asked only where it chooses, and read from below refs/heads/ alone; and no remote the tool gives git is named as
    /// one of git's own.
    /// </summary>
    [Fact]
    public void TheAddressesACommandLineReaches_AreChosenAsGitChoosesThem()
    {
        GitLegacyRemote? Legacy(string name) => name switch
        {
            "old" => new GitLegacyRemote(true, ["../old1", "../old2"]),
            "nl" => new GitLegacyRemote(true, ["../legacy"]),
            "lost" => null,
            ".." or "sub/x" => new GitLegacyRemote(true, ["../never"]),
            _ => new GitLegacyRemote(false, []),
        };
        string Of(string lead, string address) => $"{lead}, a remote whose address is '{address}'";
        var cleared = ConfigListed(("remote.c.url", "../c1"), ("remote.c.url", string.Empty));
        var skips = ConfigListed(
            ("remote.a.url", "../a"),
            ("remote.s.url", "../s"),
            ("remote.s.skipfetchall", "true"),
            ("remote.s.skipdefaultupdate", "yes"),
            ("remote.h.url", "../h"),
            ("remote.h.skipfetchall", "1"),
            ("remote.t.url", "../t"),
            ("remote.t.skipdefaultupdate", "true"),
            ("remote.t.skipfetchall", "false"),
            ("remote.u.url", "../u"),
            ("remote.u.skipdefaultupdate", "true"));
        var defaults = ConfigListed(("remote.origin.url", "../o"), ("branch.main.remote", "up"), ("remote.up.url", "../u"));
        var pushes = ConfigListed(
            ("remote.pushdefault", "pd"),
            ("branch.main.pushremote", "pr"),
            ("branch.main.remote", "br"),
            ("remote.pd.url", "../pd"),
            ("remote.pr.url", "../pr"),
            ("remote.br.url", "../br"));
        var a = ConfigListed(("remote.a.url", "../a"));
        var update = ConfigListed(("remotes.default", "a"), ("remote.a.url", "../a"), ("remote.b.url", "../b"));
        var pushed = ConfigListed(("remote.p.url", "../pf"), ("remote.p.pushurl", "../pp"));

        foreach (var (listed, arguments, branch, reached) in new (string, string[], string?, (string, string)[])[]
        {
            (ConfigListed(("remote.team/up.url", "../team")), ["fetch", "team/up"], "main", [("../team", Of("it names 'team/up'", "../team"))]),
            (ConfigListed(("remote./abs.url", "../abs")), ["fetch", "/abs"], "main", [("/abs", "it names '/abs'")]),
            (ConfigListed(("remote.Up.url", "../U")), ["fetch", "Up"], "main", [("../U", Of("it names 'Up'", "../U"))]),
            (ConfigListed(("remote.Up.url", "../U")), ["fetch", "up"], "main", [("up", "it names 'up'")]),
            (cleared, ["fetch", "c"], "main", [("../c1", Of("it names 'c'", "../c1")), ("c", "it names 'c'")]),
            (cleared + ConfigListed(("remote.c.url", "../c2")), ["fetch", "c"], "main", [("../c1", Of("it names 'c'", "../c1")), ("../c2", Of("it names 'c'", "../c2"))]),
            (ConfigListed(("remote.n.fetch", "+refs/heads/*:refs/remotes/n/*")), ["fetch", "n"], "main", [("n", "it names 'n'")]),
            (ConfigListed(("remote.nl.fetch", "+refs/heads/*:refs/remotes/nl/*")), ["fetch", "nl"], "main", [("../legacy", Of("it names 'nl'", "../legacy"))]),
            (ConfigListed(), ["fetch", "old"], "main", [("../old1", Of("it names 'old'", "../old1")), ("../old2", Of("it names 'old'", "../old2"))]),
            (ConfigListed(), ["fetch", "--multiple", "old"], "main", [("../old1", Of("it names 'old'", "../old1")), ("../old2", Of("it names 'old'", "../old2"))]),
            (ConfigListed(), ["fetch", ".."], "main", [("..", "it names '..'")]),
            (ConfigListed(), ["fetch", "sub/x"], "main", [("sub/x", "it names 'sub/x'")]),
            (pushed, ["push", "p"], "main", [("../pf", Of("it names 'p'", "../pf")), ("../pp", Of("it names 'p'", "../pp"))]),
            (pushed, ["fetch", "p"], "main", [("../pf", Of("it names 'p'", "../pf"))]),
            (ConfigListed(("remote.q.pushurl", "../qp")), ["push", "q"], "main", [("../qp", Of("it names 'q'", "../qp")), ("q", "it names 'q'")]),
            (ConfigListed(("remotes.g", "a b"), ("remotes.g", "c\td"), ("remote.a.url", "../a")), ["fetch", "g"], "main",
                [("../a", Of("it names 'g', a group that holds 'a'", "../a")), ("b", "it names 'g', a group that holds 'b'"), ("c", "it names 'g', a group that holds 'c'"), ("d", "it names 'g', a group that holds 'd'"), ("g", "it names 'g'")]),
            (ConfigListed(("remotes.g", "g h"), ("remotes.h", "g")), ["fetch", "--multiple", "g"], "main",
                [("g", "it names 'g', a group that holds 'g'"), ("g", "it names 'g', a group that holds 'h', a group that holds 'g'"), ("h", "it names 'g', a group that holds 'h'")]),
            (a, ["fetch", "--multiple", "x", "a"], "main", [("../a", Of("it names 'a'", "../a"))]),
            (a, ["fetch", "-m", "x"], "main", []),
            (a, ["fetch", "x", "a", "--multiple"], "main", [("../a", Of("it names 'a'", "../a"))]),
            (a, ["fetch", "--multiple", "--no-multiple", "../w"], "main", [("../w", "it names '../w'")]),
            (a, ["fetch", "-m", "--no-mul", "../w"], "main", [("../w", "it names '../w'")]),
            (a, ["fetch", "--no-multiple", "--multiple", "x", "a"], "main", [("../a", Of("it names 'a'", "../a"))]),
            (skips, ["fetch", "--all", "--no-al"], "main", []),
            (skips, ["fetch", "--no-all", "--all"], "main", [("../a", Of("its option '--all' reaches 'a'", "../a")), ("../h", Of("its option '--all' reaches 'h'", "../h")), ("../t", Of("its option '--all' reaches 't'", "../t"))]),
            (skips, ["fetch", "--all"], "main", [("../a", Of("its option '--all' reaches 'a'", "../a")), ("../h", Of("its option '--all' reaches 'h'", "../h")), ("../t", Of("its option '--all' reaches 't'", "../t"))]),
            (skips, ["remote", "update"], "main", [("../a", Of("it names no remote, and git reaches 'a'", "../a")), ("../h", Of("it names no remote, and git reaches 'h'", "../h")), ("../t", Of("it names no remote, and git reaches 't'", "../t"))]),
            (defaults, ["fetch"], "main", [("../u", Of("it names no repository, and git reaches 'up'", "../u"))]),
            (defaults, ["fetch"], null, [("../o", Of("it names no repository, and git reaches 'origin'", "../o"))]),
            (a, ["fetch"], "main", [("../a", Of("it names no repository, and git reaches 'a', its one remote", "../a"))]),
            (a, ["push"], "main", [("../a", Of("it names no repository, and git pushes to 'a', its one remote", "../a"))]),
            (ConfigListed(("remote.origin.url", "../o")), ["fetch"], "main", [("../o", Of("it names no repository, and git reaches 'origin'", "../o"))]),
            (ConfigListed(("branch.main.remote", "nowhere")), ["ls-remote"], "main", [("nowhere", "it names no repository, and git reaches 'nowhere'")]),

            // A name of no length is given all the same, as git takes one: the address it spells, which only a rewrite reaches.
            (ConfigListed(("remote.origin.url", "../o")), ["fetch", ""], "main", [(string.Empty, "it names ''")]),
            (ConfigListed(("remote.origin.url", "../o"), ("branch.main.remote", string.Empty)), ["fetch"], "main", [(string.Empty, "it names no repository, and git reaches ''")]),
            (ConfigListed(("remote.origin.url", "../o"), ("branch.main.pushremote", string.Empty)), ["push"], "main", [(string.Empty, "it names no repository, and git pushes to ''")]),
            (a + ConfigListed(("fetch.all", "true")), ["fetch"], "main", [("../a", Of("it names no repository, and git reaches 'a', its one remote", "../a")), ("../a", Of("it names no repository, and git's fetch.all reaches 'a'", "../a"))]),
            (a + ConfigListed(("fetch.all", "maybe")), ["fetch"], "main", [("../a", Of("it names no repository, and git reaches 'a', its one remote", "../a")), ("../a", Of("it names no repository, and git's fetch.all reaches 'a'", "../a"))]),
            (a + ConfigListed(("fetch.all", "false")), ["fetch"], "main", [("../a", Of("it names no repository, and git reaches 'a', its one remote", "../a"))]),
            (a + ConfigListed(("fetch.all", "true")), ["fetch", "a"], "main", [("../a", Of("it names 'a'", "../a"))]),
            (a + ConfigListed(("fetch.all", "true")), ["ls-remote"], "main", [("../a", Of("it names no repository, and git reaches 'a', its one remote", "../a"))]),
            (pushes, ["push"], "main", [("../pr", Of("it names no repository, and git pushes to 'pr'", "../pr"))]),
            (pushes, ["push"], "other", [("../pd", Of("it names no repository, and git pushes to 'pd'", "../pd"))]),
            (ConfigListed(("branch.main.remote", "br"), ("remote.br.url", "../br")), ["push"], "main", [("../br", Of("it names no repository, and git pushes to 'br'", "../br"))]),
            (ConfigListed(("remote.pushdefault", "pg"), ("remotes.pg", "a"), ("remote.a.url", "../a")), ["push"], "main",
                [("../a", Of("it names no repository, and git pushes to 'pg', a group that holds 'a'", "../a")), ("pg", "it names no repository, and git pushes to 'pg'")]),
            (ConfigListed(("remotes.both", "a b"), ("remote.a.url", "../a"), ("remote.b.url", "../b")), ["push", "both", "main"], "main",
                [("../a", Of("it names 'both', a group that holds 'a'", "../a")), ("../b", Of("it names 'both', a group that holds 'b'", "../b")), ("both", "it names 'both'")]),
            (update, ["remote", "update"], "main", [("../a", Of("it names no remote, and git reaches 'default', a group that holds 'a'", "../a"))]),
            (update, ["remote", "update", "-p", "b"], "main", [("../b", Of("it names 'b'", "../b"))]),
            (a, ["remote", "update", "default"], "main", [("../a", Of("it names 'default', which no group is, and git reaches 'a'", "../a"))]),
            (a, ["remote", "add", "x", "../x"], "main", [("../x", "it names '../x'")]),
            (a, ["remote", "add", "x", "a"], "main", [("a", "it names 'a'")]),
            (defaults, ["pull", "--rebase"], "main", [("../u", Of("it names no repository, and git reaches 'up'", "../u"))]),
            (a, ["pull", "--ff-only", "a", "main"], "main", [("../a", Of("it names 'a'", "../a"))]),
            (a, ["pull", "-j", "4", "a"], "main", [("4", "it names '4'"), ("../a", Of("it names 'a'", "../a"))]),
            (a, ["pull", "--jobs", "4", "a"], "main", [("4", "it names '4'"), ("../a", Of("it names 'a'", "../a"))]),
            (a, ["pull", "-j4", "a", "main"], "main", [("../a", Of("it names 'a'", "../a"))]),
            (skips, ["pull", "--all"], "main", [("../a", Of("its option '--all' reaches 'a'", "../a")), ("../h", Of("its option '--all' reaches 'h'", "../h")), ("../t", Of("its option '--all' reaches 't'", "../t"))]),
            (a, ["fetch", "--negotiation-restrict", "main", "a"], "main", [("../a", Of("it names 'a'", "../a"))]),
            (a, ["remote", "show", "a", "b"], "main", [("../a", Of("it names 'a'", "../a")), ("b", "it names 'b'")]),
        })
        {
            var reach = ReachOf(arguments, listed, branch, Legacy)!;

            Assert.Equal(reached, reach.Addresses);
            Assert.Null(reach.Unknown);
        }

        var lost = ReachOf(["fetch", "lost"], ConfigListed(), "main", Legacy)!;

        Assert.Empty(lost.Addresses);
        Assert.Equal("a legacy file git keeps the remote 'lost' in could not be read", lost.Unknown);

        // The sole remote a newer git picks and the origin git 2.30 picks, each weighed: here a legacy file keeps origin.
        var both = ReachOf(["fetch"], a, "main", name => name == "origin" ? new GitLegacyRemote(true, ["../lo"]) : new GitLegacyRemote(false, []))!;

        Assert.Equal(
            [("../a", Of("it names no repository, and git reaches 'a', its one remote", "../a")), ("../lo", Of("it names no repository, and git reaches 'origin'", "../lo"))],
            both.Addresses);
        Assert.Null(both.Unknown);

        // git's own options before the verb, every question's; no question where the command line asks none of git's remotes.
        Assert.Equal(["-c", "remote.x.url=../x", "--no-pager"], GitMirrors.RemotesAsked(["-c", "remote.x.url=../x", "--no-pager", "fetch", "x"])!.Global);
        Assert.Null(GitMirrors.RemotesAsked(["remote", "get-url", "x"]));
        Assert.Null(GitMirrors.RemotesAsked([.. GitRemotes.AddressesAsked]));
        Assert.Null(GitMirrors.RemotesAsked(["remote", "show"]));
        Assert.Null(GitMirrors.RemotesAsked([.. GitRemotes.ConfigurationAsked]));

        // The branch HEAD names is asked where a default is and a branch's remote is set, alone, and read from below refs/heads/.
        Assert.Equal(["main", "a/b", null, null, null], new[] { "refs/heads/main\n", "refs/heads/a/b\r\n", "refs/heads/", "refs/remotes/x\n", string.Empty }.Select(GitRemotes.BranchOf));

        var tracked = GitRemoteSettings.Of(defaults);
        var pushedTo = GitRemoteSettings.Of(ConfigListed(("branch.main.pushremote", "pr")));

        Assert.Equal(
            [false, true, false, false, true],
            new (string[], GitRemoteSettings)[] { (["fetch"], GitRemoteSettings.Of(a)), (["fetch"], tracked), (["fetch", "a"], tracked), (["fetch"], pushedTo), (["push"], pushedTo) }
                .Select(one => GitRemotes.AsksBranch(GitMirrors.RemotesAsked(one.Item1)!, one.Item2)));

        // The tool's own remotes are named past every one of git's that starts as theirs do.
        var taken = ConfigListed(("remote.dssharness-reach-0.url", "../z"), ("remote.dssharness-reach-xy.url", "../y"));
        var choice = GitRemotes.Chosen(GitMirrors.RemotesAsked(["fetch", "dssharness-reach-0"])!, GitRemoteSettings.Of(taken), "main", Legacy);

        Assert.Equal([("remote.dssharness-reach----0.url", "../z")], choice.Settings);
        Assert.Equal(
            [("../z", Of("it names 'dssharness-reach-0'", "../z"))],
            GitRemotes.Reached(choice, RemotesListed(choice, "dssharness-reach-0\t../z (fetch)\ndssharness-reach-0\t../z (push)\n")).Addresses);
    }

    /// <summary>
    /// A remote git's legacy files keep (<see cref="GitRemotes.Legacy"/>) is read as git reads them: each address after a
    /// <c>URL:</c> of <c>remotes/&lt;name&gt;</c>, the spaces around it trimmed; where that gives none, the first line of
    /// <c>branches/&lt;name&gt;</c>, trimmed, up to a <c>#</c>; kept where either file makes it a remote, though it gives no
    /// address - a remotes file at all, or a branches file whose first line is not blank.
    /// </summary>
    [Fact]
    public void ALegacyRemote_IsReadAsGitReadsItsFiles()
    {
        foreach (var (remotes, branches, kept, addresses) in new (string?, string?, bool, string[])[]
        {
            ("URL: ../a\nPull: refs/heads/*:refs/remotes/a/*\nURL:\t ../b \n", "../ignored\n", true, ["../a", "../b"]),
            ("Pull: x\n", "  ../c#main  \nmore\n", true, ["../c"]),
            ("Pull: x\n", null, true, []),
            (null, "#main\n", true, []),
            (null, " \n../d\n", false, []),
            (null, null, false, []),
        })
        {
            var remote = GitRemotes.Legacy(directory => (directory switch { "remotes" => remotes, "branches" => branches, _ => null }) is { } text ? Encoding.UTF8.GetBytes(text) : null);

            Assert.Equal(kept, remote.Kept);
            Assert.Equal(addresses, remote.Addresses);
        }
    }

    /// <summary>
    /// What git reaches is read from its own list of its remotes (<see cref="GitRemotes.Reached"/>), given the tool's own
    /// remotes for the addresses chosen: each as git reaches it, its rewrites made - a remote's said with its address, a word
    /// git rewrote with where git reaches it - those it pushes to beside it for a push, every remote of git's own read past;
    /// and not known, said, where the list says no address one of the tool's own fetches from, says one twice, or says one
    /// it was not given or in no shape git writes - a line a carriage return ends among them, for git's lines are cut at a
    /// line feed alone and a carriage return is the line's own (<see cref="GitLines.Of"/>).
    /// </summary>
    [Fact]
    public void WhatGitReaches_IsReadFromItsOwnListOfItsRemotes_ItsRewritesMade()
    {
        GitRemoteChoice Choice(string[] arguments, string listed) => GitRemotes.Chosen(GitMirrors.RemotesAsked(arguments)!, GitRemoteSettings.Of(listed), "main", _ => new GitLegacyRemote(false, []));
        var rewritten = ConfigListed(("remote.w.url", "team:"));
        var fetched = Choice(["fetch", "w"], rewritten);
        var pushed = Choice(["push", "w"], rewritten);
        var alias = Choice(["fetch", "team:x"], ConfigListed());
        var ours = fetched.Prefix;
        var answered = $"origin\thttps://example.invalid/o (fetch)\norigin\thttps://example.invalid/o (push)\n{ours}0\t/rewritten/w (fetch)\n{ours}0\t/pushed/w (push)\n";

        Assert.Equal([("remote.dssharness-reach-0.url", "team:")], fetched.Settings);
        Assert.Equal([("/rewritten/w", "it names 'w', a remote whose address is '/rewritten/w'")], GitRemotes.Reached(fetched, answered).Addresses);
        Assert.Equal(
            [("/rewritten/w", "it names 'w', a remote whose address is '/rewritten/w'"), ("/pushed/w", "it names 'w', a remote whose address is '/pushed/w'")],
            GitRemotes.Reached(pushed, answered).Addresses);
        Assert.Equal([("/r/x", "it names 'team:x', which git reaches at '/r/x'")], GitRemotes.Reached(alias, $"{ours}0\t/r/x (fetch)\n").Addresses);

        foreach (var (listed, unknown) in new (string, string)[]
        {
            (string.Empty, "git's list of its remotes says no address it reaches for 'team:x'"),
            ($"{ours}0\t/r/x (push)\n", "git's list of its remotes says no address it reaches for 'team:x'"),
            ($"{ours}1\t/r/x (fetch)\n", $"git's list of its remotes says '{ours}1\t/r/x (fetch)', which is none it was given"),
            ($"{ours}0\t/a (fetch)\n{ours}0\t/b (fetch)\n", $"git's list of its remotes says '{ours}0\t/b (fetch)', which is none it was given"),
            ($"{ours}0 /a (fetch)\n", $"git's list of its remotes says '{ours}0 /a (fetch)', which is none it was given"),
            ($"{ours}x\t/a (fetch)\n", $"git's list of its remotes says '{ours}x\t/a (fetch)', which is none it was given"),
            ($"{ours}0\t/a\n", $"git's list of its remotes says '{ours}0\t/a', which is none it was given"),
            ($"{ours}0\t/a (fetch)\r\n", $"git's list of its remotes says '{ours}0\t/a (fetch)\r', which is none it was given"),
        })
        {
            var reach = GitRemotes.Reached(alias, listed);

            Assert.Empty(reach.Addresses);
            Assert.Equal(unknown, reach.Unknown);
        }
    }

    /// <summary>
    /// A git of the tool's that names a remote whose address git gives as none of the tree's - a fetch of origin, a reading
    /// of its address, a listing of its refs - opens no name of the work tree, and meets the mirror of the git directories
    /// alone, on every system: asked k times over, git asked what it reaches - its configuration listed and its remotes, two
    /// questions for each that reaches one before the sync and two again where it is weighed last, under the hold git runs
    /// in, none for a reading of an address - and no name of the work tree asked of, by a
    /// sync or by a listing, counted by the native (<see cref="Asking"/>); the command line's own options before its verb
    /// given each question; a push of no repository asks which branch HEAD names, where a branch's push remote is set, and
    /// git's answer that it names none (its 1) is no failure; and a verb that names a file of the tree after them meets the
    /// tree's sync as ever, counted by the same native.
    /// </summary>
    [Fact]
    public async Task AGitThatNamesAConfiguredRemote_NeverSyncsTheWorkTree_HoweverManyTimesItIsAsked()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");
        var gitDirectory = temp.Combine("git");
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(gitDirectory);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "a");
        File.WriteAllText(Path.Combine(tree, "NOTES.md"), "notes");
        File.WriteAllBytes(Path.Combine(gitDirectory, "index"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(gitDirectory, "config"), "[remote \"origin\"]\n\turl = https://example.invalid/r.git\n");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, gitDirectory, gitDirectory, written: [tree], writesGitDirectory: true);
        var native = new Asking();
        var (git, requests) = Scripted(
            pins,
            mirrors: new GitMirrors(new HarnessFactory().FileSystem, WindowsDouble.Disks()) { Native = native },
            answer: request => request.Arguments.Skip(GitGlobalOptions.SubcommandAt(request.Arguments)).SequenceEqual(GitRemotes.BranchAsked)
                ? new ProcessResult(1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false)
                : RemotesAnswered(ConfigListed(("remote.origin.url", "https://example.invalid/r.git"), ("branch.main.pushremote", "origin")))(request));
        var token = TestContext.Current.CancellationToken;
        string[][] asked = [["fetch", "origin"], ["remote", "get-url", "origin"], ["ls-remote", "origin"]];
        const int Times = 4;

        for (var time = 0; time < Times; time++)
        {
            foreach (var arguments in asked)
            {
                Assert.True((await git.RunAsync(tree, arguments, cancellationToken: token)).Succeeded, string.Join(' ', arguments));
            }
        }

        string[] verbs = [.. Enumerable.Range(0, Times).SelectMany(_ => new[] { "config", "remote", "config", "remote", "fetch", "remote", "config", "remote", "config", "remote", "ls-remote" })];

        Assert.Equal(verbs, Verbs(requests));
        Assert.DoesNotContain(native.ByName, one => one.Name is "a.txt" or "NOTES.md");
        Assert.DoesNotContain(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree"), native.Listed);

        requests.Clear();

        Assert.True((await git.RunAsync(tree, ["-c", "a.b=c", "fetch", "origin"], cancellationToken: token)).Succeeded);
        Assert.Equal(["config", "remote", "config", "remote", "fetch"], Verbs(requests));
        Assert.All(requests, request => Assert.Contains("a.b=c", request.Arguments));

        requests.Clear();

        Assert.True((await git.RunAsync(tree, ["push"], cancellationToken: token)).Succeeded);
        Assert.Equal(["config", "symbolic-ref", "remote", "config", "symbolic-ref", "remote", "push"], Verbs(requests));

        await git.RunAsync(tree, ["tag", "-F", "NOTES.md", "v1"], cancellationToken: token);

        Assert.Contains(native.ByName, one => one.Name == "NOTES.md");
    }

    /// <summary>
    /// Where git cannot list its configuration - an include it cannot read among it - which repositories a git of the tool's
    /// reaches is not known: it is refused, said in git's own words, and runs nowhere, on every system - never taken for one
    /// that reaches none.
    /// </summary>
    [Fact]
    public async Task AGitWhoseRepositoriesGitCannotSay_IsRefused_Said()
    {
        using var temp = new TempDirectory();
        var (tree, _, pins) = Pinned(temp);
        const string Unreadable = "fatal: bad config line 1 in file /elsewhere/included.gitconfig";
        var (git, requests) = Scripted(
            pins,
            answer: request => request.Arguments.Skip(GitGlobalOptions.SubcommandAt(request.Arguments)).SequenceEqual(GitRemotes.ConfigurationAsked)
                ? new ProcessResult(128, string.Empty, Unreadable, TimeSpan.Zero, TimedOut: false)
                : null);

        var answered = await git.RunAsync(tree, ["fetch", "origin"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            (128, $"'git fetch origin' is refused in '{tree}', a tree an isolated agent works over: which repositories it reaches is not known: git could not list its configuration ({Unreadable})"),
            (answered.ExitCode, answered.StandardError));
        Assert.Equal(["config"], Verbs(requests));
    }

    /// <summary>
    /// A git of the tool's in a pinned tree that would reach a repository another live launch's work writes is refused, said,
    /// before it runs, on every system, however git chooses that repository (<see cref="GitRemotes"/>, over the real git):
    /// a remote's name with a slash, one an include of its configuration names, one the user's configuration alone names, one
    /// a legacy file keeps, an address git rewrites - by the repository's configuration or by the command line's own setting -
    /// the remote a push goes to by default, every remote for --all, and a group's for --multiple and for a fetch of one
    /// word - and a pull's, whose own fetch reaches it, though it writes the tree. A remote whose address leads into the tree, and one elsewhere that no work writes, are let through; one that
    /// leads out of the tree from where it is asked is refused where git runs over the tree's mirror, and let through where
    /// git meets the tree as it stands. Each git that would reach a repository is answered unrun (<see cref="Reaching"/>).
    /// </summary>
    [Fact]
    public async Task AGitThatReachesARepositoryAnotherLaunchsWorkWrites_IsRefused_HoweverGitChoosesIt()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var written = other.Combine("written");
        var elsewhere = other.Combine("elsewhere");
        var neighbour = other.Combine("neighbour");
        var included = other.Combine("included.gitconfig");
        var global = other.Combine("global.gitconfig");
        Directory.CreateDirectory(written);
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(Path.Combine(neighbour, ".git"));
        Directory.CreateDirectory(Path.Combine(git, "remotes"));
        File.WriteAllText(Path.Combine(git, "remotes", "leg"), $"URL: {written}\n");
        File.WriteAllText(included, $"[remote \"inc\"]\n\turl = {Quoted(written)}\n");
        File.WriteAllText(global, $"[remote \"glob\"]\n\turl = {Quoted(written)}\n");
        File.AppendAllText(
            Path.Combine(git, "config"),
            $"[include]\n\tpath = {Quoted(included)}\n[remote \"team/up\"]\n\turl = {Quoted(written)}\n[remote \"team/in\"]\n\turl = sub\n"
            + $"[remote \"safe\"]\n\turl = {Quoted(elsewhere)}\n[remote \"rel\"]\n\turl = ../rel\n[url {Quoted(written)}]\n\tinsteadOf = team:\n"
            + "[remote \"rw\"]\n\turl = team:\n[remote]\n\tpushDefault = team/up\n[remotes]\n\tboth = safe team/up\n");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: []);
        pins.Pin(neighbour, Path.Combine(neighbour, ".git"), Path.Combine(neighbour, ".git"), written: [written]);
        var runner = new Reaching(harness.ProcessRunner, global);
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        string Remote(string lead) => $"{lead}, a remote whose address is '{written}'";

        foreach (var (arguments, said) in new (string[], string)[]
        {
            (["fetch", "team/up"], Remote("it names 'team/up'")),
            (["fetch", "inc"], Remote("it names 'inc'")),
            (["fetch", "glob"], Remote("it names 'glob'")),
            (["ls-remote", "leg"], Remote("it names 'leg'")),
            (["fetch", "rw"], Remote("it names 'rw'")),
            (["-c", $"url.{written}.insteadOf=other:", "fetch", "other:"], $"it names 'other:', which git reaches at '{written}'"),
            (["push"], Remote("it names no repository, and git pushes to 'team/up'")),
            (["fetch", "--all"], Remote("its option '--all' reaches 'glob'")),
            (["fetch", "--multiple", "both"], Remote("it names 'both', a group that holds 'team/up'")),
            (["fetch", "both"], Remote("it names 'both', a group that holds 'team/up'")),
            (["pull", "team/up"], Remote("it names 'team/up'")),
        })
        {
            var answered = await pinned.RunAsync(tree, arguments, cancellationToken: token);

            Assert.Equal(
                (128, $"'git {string.Join(' ', arguments)}' is refused in '{tree}', a tree an isolated agent works over: {Opened(said)}"),
                (answered.ExitCode, answered.StandardError));
        }

        Assert.Empty(runner.Reached);

        foreach (var arguments in new string[][] { ["fetch", "team/in"], ["fetch", "safe"] })
        {
            var answered = await pinned.RunAsync(tree, arguments, cancellationToken: token);

            Assert.True(answered.Succeeded, answered.StandardError);
        }

        var outOfTheTree = await pinned.RunAsync(tree, ["fetch", "rel"], cancellationToken: token);

        if (OperatingSystem.IsWindows())
        {
            Assert.True(outOfTheTree.Succeeded, outOfTheTree.StandardError);
            Assert.Equal([["fetch", "team/in"], ["fetch", "safe"], ["fetch", "rel"]], runner.Reached);
        }
        else
        {
            Assert.Equal(
                (128, $"'git fetch rel' is refused in '{tree}', a tree an isolated agent works over: it names 'rel', a remote whose address is '../rel', which leads "
                    + $"to '{Path.GetFullPath("../rel", tree)}', out of the tree from its top, where git reads a path it reaches, and git runs over the tree's "
                    + "mirror, where that path leads elsewhere - a path out of the tree is given whole"),
                (outOfTheTree.ExitCode, outOfTheTree.StandardError));
            Assert.Equal([["fetch", "team/in"], ["fetch", "safe"]], runner.Reached);
        }
    }

    /// <summary>
    /// An agent's repository, whose configuration opens with an include of the main checkout's, reaches the main checkout's
    /// origin by its name, read through that include as git reads it: a fetch of origin, a listing of its refs and a showing
    /// of it run over the mirror of its git directories alone, on every system - no name of its work tree asked of, by a sync
    /// or by a listing, counted by the native (<see cref="Asking"/>) - the questions git is asked real, and the gits that
    /// would reach origin answered unrun (<see cref="Reaching"/>).
    /// </summary>
    [Fact]
    public async Task AnAgentRepositorysOrigin_ReadThroughItsInclude_IsReachedOverItsGitDirectoriesAlone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, token))!.Path;
        await harness.RunGitAsync(main, ["remote", "add", "origin", "ssh://example.invalid/r.git"], token);
        var path = Path.Combine(main, "trees", "o1", "a");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var made = await new DssHarness.Core.Worktrees.AgentRepositories(harness.GitClient, harness.FileSystem).MakeAsync(main, DssHarness.Core.Worktrees.WorktreeAddress.Nested("o1", "a"), path, token);
        Assert.Null(made.Failure);
        var git = Path.Combine(path, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(path, git, git, written: [path], writesGitDirectory: true);
        var native = new Asking();
        var runner = new Reaching(harness.ProcessRunner, global: null);
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Native = native });
        string[][] asked = [["fetch", "origin"], ["ls-remote", "origin"], ["remote", "show", "origin"]];

        foreach (var arguments in asked)
        {
            var answered = await pinned.RunAsync(path, arguments, cancellationToken: token);

            Assert.True(answered.Succeeded, answered.StandardError);
        }

        Assert.Equal(asked, runner.Reached);
        Assert.DoesNotContain(native.ByName, one => one.Name == "README.md");
        Assert.DoesNotContain(Path.Combine(git, GitMirrors.PlaceName, "tree"), native.Listed);
    }

    /// <summary>
    /// A verb that opens no name of the work tree of its own meets the sync the names its command line gives need
    /// (<see cref="GitMirrors.Naming"/>), on every system, over the real git: a tag whose message is a file of the tree written
    /// since the mirror's last sync reads it as it stands - git's work tree the mirror's, synced first, where no open waits as
    /// where one can; the packs a pack-objects writes at a name of the tree come back to the tree; a git directory of the
    /// tree's made since, named to a verb that reads the git directory alone, is read as the mirror's work tree holds it; and
    /// a name that leads out of the tree from where it is asked is refused, said, no git started for it - over the mirror as
    /// out of the tree, and on Windows, where git meets the tree itself for a verb that names nothing of the tree, as the
    /// place the work writes it is as it stands.
    /// </summary>
    [Fact]
    public async Task AVerbsNamesOfTheTree_MeetTheTreesSync_WhatItWritesThereComesBack_AndANameOutOfTheTreeIsRefused_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, writesGitDirectory: true);
        var output = Substitute.For<IHarnessOutput>();
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        // The mirror made before the message's file is written.
        var first = await pinned.RunAsync(tree, ["tag", "-m", "zero", "v0"], cancellationToken: token);

        Assert.True(first.Succeeded, first.StandardError);

        File.WriteAllText(Path.Combine(tree, "NOTES.md"), "fresh\n");
        var tagged = await pinned.RunAsync(tree, ["tag", "-F", "NOTES.md", "v1"], cancellationToken: token);

        Assert.True(tagged.Succeeded, tagged.StandardError);
        Assert.Equal(Path.Combine(git, GitMirrors.PlaceName, "tree"), runner.Asked[^1].WorkTree);
        Assert.Equal(["fresh"], (await harness.RunGitAsync(tree, ["for-each-ref", "--format=%(contents:subject)", "refs/tags/v1"], token)).OutputLines);

        var packed = await pinned.RunAsync(tree, ["pack-objects", "out"], cancellationToken: token);
        var pack = packed.StandardOutput.Trim();

        Assert.True(packed.Succeeded, packed.StandardError);
        Assert.True(File.Exists(Path.Combine(tree, $"out-{pack}.pack")), packed.StandardOutput);
        Assert.True(File.Exists(Path.Combine(tree, $"out-{pack}.idx")), packed.StandardOutput);

        // A verb that reads the git directory alone meets the sync its names need too: a git directory of the tree's made
        // since the mirror's last sync, read where it stands in the mirror's work tree.
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(tree, "g")).FullName, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(tree, "g", "objects")).FullName, "k"), string.Empty);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(tree, "g", "refs")).FullName, "k"), string.Empty);
        var resolved = await pinned.RunAsync(tree, ["rev-parse", "--resolve-git-dir", "g"], cancellationToken: token);

        Assert.True(resolved.Succeeded, resolved.StandardError);
        Assert.Equal(["g"], resolved.OutputLines);
        Assert.Equal(Path.Combine(git, GitMirrors.PlaceName, "tree"), runner.Asked[^1].WorkTree);

        // Where no open waits, a verb that names nothing of the tree meets the tree itself, where the name is read as it
        // stands - a place the work writes, every place for a launch that names none.
        var started = runner.Verbs.Length;
        var said = $"'git tag -F ../NOTES.md v2' is refused in '{tree}', a tree an isolated agent works over: its option '-F' names '../NOTES.md', "
            + (OperatingSystem.IsWindows()
                ? "a place an isolated agent's work writes, which git would open as it stands"
                : $"which leads to '{Path.GetFullPath(Path.Combine(tree, "..", "NOTES.md"))}', out of the tree from where it is asked, and git runs "
                    + "over the tree's mirror, where that name leads elsewhere - a name out of the tree is given whole");

        var refused = await pinned.RunAsync(tree, ["tag", "-F", "../NOTES.md", "v2"], cancellationToken: token);

        Assert.Equal(128, refused.ExitCode);
        Assert.Equal(said, refused.StandardError);
        output.Received(1).Warn("git", said);
        Assert.Equal(started, runner.Verbs.Length);
    }

    /// <summary>
    /// The records every process keeps are read once for each change, however many times a pin is answered from them: asked
    /// ten times, the file is read once; changed by a launch's record, once more - each answer the file's as it stands.
    /// </summary>
    [Fact]
    public void TheRecords_AreReadOnceForEachChange_HoweverManyTimesAPinIsAnswered()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new ReadCounting(harness.FileSystem);
        var file = temp.Combine("records", GitWorkRecords.FileName);
        var records = new GitWorkRecords(files, new ProcessIdentity(new HostPlatform()), file);
        var git = harness.FileSystem.ResolveLinks(Directory.CreateDirectory(temp.Combine("r", ".git")).FullName);

        records.Record([git], [temp.Combine("w")]);
        var before = files.Read(file);

        Assert.All(Enumerable.Range(0, 10), _ => Assert.True(records.Seals(git)));
        Assert.Equal(before + 1, files.Read(file));

        records.Record([], [git]);
        var changed = files.Read(file);

        Assert.All(Enumerable.Range(0, 10), _ => Assert.False(records.Seals(git)));
        Assert.Equal(changed + 1, files.Read(file));
    }

    /// <summary>
    /// A git directory a launch seals below the tree its work writes, as a toolchain's is, stays sealed, by the work of others in what
    /// it holds of theirs too - a linked worktree's git directory, a submodule's. Every other launch over that tree still
    /// unseals it: one without the isolation, one that names the directory, or anything of git's own in it, one that writes the
    /// tree and seals nothing, of this process before or after or of another, and one recorded by a version that did not say
    /// which it names.
    /// </summary>
    [Theory]
    [InlineData("toolchain", true)]
    [InlineData("linked worktree", true)]
    [InlineData("submodule", true)]
    [InlineData("no isolation", false)]
    [InlineData("itself", false)]
    [InlineData("objects", false)]
    [InlineData("hooks", false)]
    [InlineData("config", false)]
    [InlineData("refs", false)]
    [InlineData("the tree, no seal, after", false)]
    [InlineData("the tree, no seal, before", false)]
    [InlineData("above the tree, no seal, after", false)]
    [InlineData("the tree, no seal, another process", false)]
    [InlineData("an older version", false)]
    public void ASealBelowAPlaceTheSameLaunchWrites_Holds_AndNoOtherLaunchIsSpokenForByIt(string beside, bool seals)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var file = temp.Combine("records", GitWorkRecords.FileName);
        var running = new HashSet<int> { 41, 42 };
        var records = new GitWorkRecords(harness.FileSystem, new Launching(41, running), file);
        var other = new GitWorkRecords(harness.FileSystem, new Launching(42, running), file);
        var git = harness.FileSystem.ResolveLinks(Directory.CreateDirectory(temp.Combine("r", "main", ".git")).FullName);
        var tree = Path.GetDirectoryName(git)!;

        if (beside == "the tree, no seal, before")
        {
            records.Record([], [tree]);
        }

        records.Record([git], [tree, temp.Combine("cache")]);

        switch (beside)
        {
            case "linked worktree":
                records.Record([git], [Path.Combine(tree, "linked"), Path.Combine(git, "worktrees", "linked")]);
                break;
            case "submodule":
                records.Record([git], [Path.Combine(tree, "lib"), Path.Combine(git, "modules", "lib")]);
                break;
            case "no isolation":
                records.Record([], writes: null);
                break;
            case "itself":
                records.Record([], [tree, git]);
                break;
            case "objects" or "hooks" or "config" or "refs":
                records.Record([git], [Path.Combine(git, beside, "of")]);
                break;
            case "the tree, no seal, after":
                records.Record([], [tree]);
                break;
            case "above the tree, no seal, after":
                records.Record([], [Path.GetDirectoryName(tree)!]);
                break;
            case "the tree, no seal, another process":
                other.Record([], [tree]);
                break;
            case "an older version":
                var read = JsonStateFile.Read<GitWorkRecordFile>(harness.FileSystem, file)!;
                JsonStateFile.Write(harness.FileSystem, file, new GitWorkRecordFile([.. read.Records.Select(record => record with { NamesGit = false })]), TestContext.Current.CancellationToken);
                break;
        }

        Assert.Equal((seals, seals), (records.Seals(git), other.Seals(git)));

        // A launch that seals it later speaks for itself alone, of the git directories it holds of others' too.
        records.Record([git], [tree]);
        Assert.Equal(seals, records.Seals(git));

        if (beside is "itself" or "no isolation")
        {
            Assert.Equal((false, false), (records.Seals(Path.Combine(git, "modules", "lib")), records.Seals(Path.Combine(git, "worktrees", "x"))));
        }
    }

    /// <summary>
    /// A git directory whose walk meets a place it cannot see past is raised as the records are asked whether every launch
    /// seals it, naming the place: never weighed as it is spelt, which a link past that place may lead away from.
    /// </summary>
    [Fact]
    public void AGitDirectoryUntoldPastAPlace_IsRaisedAsItIsAskedOf_NeverWeighedAsSpelt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var git = Directory.CreateDirectory(temp.Combine("r", ".git")).FullName;
        var untold = new UntoldPast(harness.FileSystem, git);
        var records = new GitWorkRecords(untold, new ProcessIdentity(new HostPlatform()), temp.Combine("records", GitWorkRecords.FileName));

        var raised = Assert.Throws<UntoldPathException>(() => records.Seals(git));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(git), raised.Message);
    }

    /// <summary>
    /// A file of the client's own hashed unfiltered is named to git whole on its command line, never read from its input, so a
    /// git over a pinned tree knows it opens no name of the work tree (<see cref="GitMirrors.HashesNoTreeFile"/>): here the
    /// bytes a checkout of a path would write, stored first as they stand.
    /// </summary>
    [Fact]
    public async Task AFileOfTheClientsOwn_HashedUnfiltered_IsNamedWholeOnTheCommandLine_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var client = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables);

        var read = await client.ReadCheckedOutAsync(tree, "a.txt", Encoding.UTF8.GetBytes("staged\n"), token);

        Assert.Equal("staged\n", Encoding.UTF8.GetString(read).Replace("\r\n", "\n", StringComparison.Ordinal));

        var hashed = Assert.Single(runner.Commands, command => command.Arguments.Contains("hash-object", StringComparer.Ordinal)).Arguments;

        var at = Array.IndexOf(hashed, "hash-object");

        Assert.Equal(["hash-object", "-w", "--no-filters", "--"], hashed[at..(at + 4)]);
        Assert.True(Path.IsPathFullyQualified(Assert.Single(hashed[(at + 4)..])), string.Join(' ', hashed));
        Assert.True(GitMirrors.HashesNoTreeFile(hashed, tree, tree), string.Join(' ', hashed));
    }

    /// <summary>
    /// A git of the tool's below a pinned root never finds its repository itself: a <c>.git</c> the work makes there after the
    /// tool judged the directory - made here at the git's start, held by the test's gate, never a race - is not read, and git
    /// reads the pinned repository's configuration, on every system: over the mirror where an open can wait, and where none
    /// can, the sealed git directories given by name.
    /// </summary>
    [Fact]
    public async Task AGitBelowAPinnedRoot_IsGivenItsRepository_ADotGitTheWorkMadeSinceNeverRead_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var sub = Path.Combine(tree, "sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "s.txt"), "s");
        await harness.RunGitAsync(tree, ["config", "test.where", "pinned"], token);
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pinned = new GitClient(new Gated(harness.ProcessRunner, "config", entered, gate.Task), harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        var asked = pinned.RunAsync(sub, ["config", "--get", "test.where"], cancellationToken: token);

        Assert.Same(entered.Task, await Task.WhenAny(entered.Task, asked));

        // The work's repository, made after the judgement and before git runs.
        var made = Path.Combine(sub, ".git");
        Directory.CreateDirectory(Path.Combine(made, "objects"));
        Directory.CreateDirectory(Path.Combine(made, "refs"));
        File.WriteAllText(Path.Combine(made, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(made, "config"), "[core]\n\trepositoryformatversion = 0\n\tbare = false\n[test]\n\twhere = work\n");
        gate.SetResult();
        var answered = await asked;

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["pinned"], answered.OutputLines);
    }

    /// <summary>
    /// An index the caller names at or below a pinned git directory is given git under the same name in that directory's
    /// mirror, never as it stands: the staging of an exact index over a pinned tree builds in the mirror, the way back
    /// carries it in, and the tool puts it in place by git's own lock protocol through the git directory held - the index
    /// then holding exactly the files named, no git ever given a name of the pinned git directory; a git that holds the
    /// index's lock is never written past.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AnIndexTheCallerNamesInAPinnedGitDirectory_IsGivenGitInItsMirror_AndPutInPlaceByGitsLocks_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "b.txt"), "b");
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        await pinned.IndexExactlyAsync(tree, ["b.txt"], token);

        Assert.Equal(["b.txt"], (await harness.RunGitAsync(tree, ["ls-files"], token)).OutputLines);
        Assert.DoesNotContain(runner.Indexes, index => index is not null && index.StartsWith(git + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !index.StartsWith(Path.Combine(git, GitMirrors.PlaceName), StringComparison.Ordinal));
        Assert.Contains(Path.Combine(git, GitMirrors.PlaceName, "git", "index.harness-sync"), runner.Indexes);
        Assert.False(File.Exists(Path.Combine(git, "index.harness-sync")) || File.Exists(Path.Combine(git, "index.lock")));

        // A git that holds the index's lock is never written past: refused, said, the lock and the index as they were.
        var index = Path.Combine(git, "index");
        File.WriteAllText(index + ".lock", "held");
        var before = File.ReadAllBytes(index);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => pinned.IndexExactlyAsync(tree, ["a.txt"], token));

        Assert.Equal(
            $"The index built for '{tree}' could not replace '{index}': '{index}.lock' is there - a git that may still run there holds the "
            + $"index's lock - and git's own protocol writes nothing past it. Once no git runs in '{tree}', remove '{index}.lock' and run again.",
            refused.Message);
        Assert.Equal("held", File.ReadAllText(index + ".lock"));
        Assert.Equal(before, File.ReadAllBytes(index));
        Assert.False(File.Exists(Path.Combine(git, "index.harness-sync")));
    }

    /// <summary>
    /// A store of a question's own reads the objects of a pinned repository beside its own over the mirror of its git
    /// directories, never the pinned git directory itself: a blob unpacked as git stores it - by a git apart, in the
    /// question's scratch with a repository of its own - is read with the mirror's objects its alternate, the mirror held
    /// until it has run, and answers the blob's bytes; and a git whose store would read objects of a pinned tree no mirror
    /// stands in for is refused, said, nothing run - whether it starts in the tree or apart from every pinned tree.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AStoreOfAQuestionsOwn_ReadsAPinnedRepositorysObjectsOverItsMirror_NeverTheGitDirectory_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var blob = (await harness.RunGitAsync(tree, ["rev-parse", "HEAD:a.txt"], token)).OutputLines[0];
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [tree]);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var betweens = 0;
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Between = _ => { Interlocked.Increment(ref betweens); return Task.CompletedTask; } };
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);

        Assert.Equal("1", await pinned.UnpackedAsync(tree, blob, file => Task.FromResult(File.ReadAllText(file)), token));

        Assert.Equal([$"\"{Path.Combine(git, GitMirrors.PlaceName, "git", "objects")}\""], runner.Alternates.OfType<string>().Distinct().ToArray());
        Assert.Contains("unpack-file", runner.Verbs);

        // Each git, the one apart among them, read the mirror under its place's shared hold, taken once its sync's exclusive
        // one was let go - counted - and let go once it had run: an exclusive hold of the place's lock is had at once.
        Assert.Equal(runner.Verbs.Length, betweens);
        var place = Path.Combine(git, GitMirrors.PlaceName);

        using (var held = File.OpenHandle(MirrorLock.PathOf(pins.LocksIn(harness.FileSystem), GitMirrors.LockOf(HeldDirectory.SystemNative, git)), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.True(HeldDirectory.SystemNative.Lock(held, shared: false, wait: false, place));
        }

        // Whether the git starts in the tree or apart from every pinned tree, as a question's scratch is.
        var within = temp.Combine("within");
        Directory.CreateDirectory(within);
        using var apart = new TempDirectory();
        var named = Path.Combine(tree, "objects");

        foreach (var startedIn in new[] { within, apart.Path })
        {
            var met = await mirrors.MeetAsync(pins, startedIn, ["cat-file", "blob", blob], nested: null, index: null, named, token, _ => Task.CompletedTask, (_, _, marked) => Task.FromResult(marked), (_, _) => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>()), (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>()), (_, _, _) => Task.FromResult(GitRemoteReach.NotKnown("not asked")), _ => { });

            Assert.Null(met.Over);
            Assert.Equal(
                $"'git cat-file blob {blob}' is refused in '{startedIn}': the objects its store of the question's own would read beside its own are "
                + $"'{named}', a place of a tree an isolated agent works over that no mirror of the repository it is met for stands in for, which "
                + "git would open as the work left it",
                met.Refused);
        }
    }

    /// <summary>
    /// A file of a git directory the tool reads itself by a name git answered is read through its directory held, a pipe the
    /// work put there refused unopened - counted by the witness (<see cref="TestLinks.Witnessed(string)"/>), never a time:
    /// a merge's heads at a <c>MERGE_HEAD</c> that is a pipe are refused, said, and nothing waited on; and where history stops
    /// at a <c>shallow</c> that is one, refused and said the same - whatever git opened of it itself as it read a commit,
    /// which the witness lets through.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AFileOfAGitDirectoryTheToolReads_ThatIsAPipe_IsRefusedUnopened_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var heads = Path.Combine(tree, ".git", "MERGE_HEAD");
        var witness = TestLinks.Witnessed(heads);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.ListMergeHeadsAsync(tree, token));

        Assert.Equal(0, witness.Release());
        Assert.Equal($"Could not read '{heads}', where git records the merge in progress: '{heads}' is a pipe, which is no file to read.", refused.Message);

        var shallow = Path.Combine(tree, ".git", "shallow");
        var stops = TestLinks.Witnessed(shallow);

        var unread = await Assert.ThrowsAsync<HarnessException>(() => harness.GitClient.DescribeHistoryAsync(tree, whole: false, token));

        _ = stops.Release();
        Assert.Equal($"Could not read '{shallow}', where git records where history stops: '{shallow}' is a pipe, which is no file to read.", unread.Message);
    }

    /// <summary>
    /// The configuration the tool makes of a repository of its own carries an include of a configuration the isolation seals
    /// - the person's own, the launch's tree's - whole, as git reads it where it stands: a key no made configuration takes,
    /// and a filter, read over the mirror as from the repository itself; and a condition on the git directory in it weighed
    /// against the repository's own, as git weighs it there, never against the mirror's.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AnIncludeOfASealedConfiguration_IsCarriedWholeByAMadeOne_ItsConditionsWeighedWhereItStands_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var own = Path.Combine(tree, "trees", "a");
        Directory.CreateDirectory(own);
        await harness.InitializeGitRepositoryAsync(own, token);
        var git = Path.Combine(tree, ".git");
        var condition = temp.Combine("own.inc");
        File.WriteAllText(condition, "[test]\n\town = 1\n");
        File.AppendAllText(Path.Combine(git, "config"), $"[test]\n\tmain = 1\n[filter \"x\"]\n\tclean = cat\n[includeIf \"gitdir:{Path.Combine(own, ".git")}\"]\n\tpath = {condition}\n");
        File.AppendAllText(Path.Combine(own, ".git", "config"), $"[include]\n\tpath = {Path.Combine(git, "config")}\n");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [own]);
        var pinned = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        string[] keys = ["test.main", "filter.x.clean", "test.own"];

        var real = new List<string>();
        var mirrored = new List<string>();

        foreach (var key in keys)
        {
            real.Add((await harness.GitClient.RunAsync(own, ["config", "--get", key], cancellationToken: token)).StandardOutput.Trim());
            mirrored.Add((await pinned.RunAsync(own, ["config", "--get", key], cancellationToken: token)).StandardOutput.Trim());
        }

        Assert.Equal(["1", "cat", "1"], real);
        Assert.Equal(real, mirrored);
    }

    /// <summary>
    /// Fault 4 over the real git: the refresh of the copy of the index, and the question after it, are given the mirror's
    /// work tree by the one owner (<see cref="GitOver.Given"/>) - by <c>GIT_WORK_TREE</c> alone, which git ranks above the
    /// setting - so a <c>core.worktree</c> the tree's configuration names - the tree itself - leads neither to the tree.
    /// Told without a wait: the work's <c>.gitattributes</c> is a socket, which the mirror leaves out and which git, opening
    /// it, warns of at once; the link moved the file's change time, so the refresh reads its content, and with it the
    /// attributes of the work tree it was given. Asked over the tree itself, git
    /// warns of the socket, which shows the test can tell; asked by the tool, no git says a word of it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task TheRefreshAndTheQuestion_AreGivenTheMirrorsWorkTree_ThoughTheTreesConfigurationNamesTheTree_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        await harness.RunGitAsync(tree, ["config", "core.worktree", tree], token);
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);
        socket.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(Path.Combine(tree, ".gitattributes")));

        // Over the tree itself, a file whose times moved is read, and the socket with it: git says so.
        File.SetLastWriteTimeUtc(Path.Combine(tree, "a.txt"), new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var direct = await harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = "git", Arguments = ["status", "--porcelain"], WorkingDirectory = tree },
            token);
        Assert.Contains("'.gitattributes'", direct.StandardError, StringComparison.Ordinal);

        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        var answered = await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["ls-files", "update-index", "status"], runner.Verbs);
        Assert.All(runner.Errors, error => Assert.DoesNotContain(".gitattributes", error, StringComparison.Ordinal));
    }

    /// <summary>
    /// How a command that stages from the work tree runs over a mirror that leaves entries out (<see cref="GitMirrors.Staged"/>):
    /// a whole tree's staging given every path but those, its <c>--literal-pathspecs</c> taken off; <c>commit -a</c>, its
    /// <c>-a</c> in a cluster or as <c>--all</c>, split in two, the cluster kept but for it; a path that is an entry left out,
    /// a directory above one - its directory asked in counted - or a pattern that may match one, refused; a path of its own
    /// file refused; and anything else, or anything over a mirror that leaves nothing out, as asked.
    /// </summary>
    [Fact]
    public void ACommandThatStagesFromTheWorkTree_OverAMirrorThatLeavesOut_LeavesThoseOut_OrIsRefused()
    {
        LeftOutOf[] leftOut = [new("d/p", "a pipe")];
        string[] given = ["--pathspec-from-file=/m/pathspecs", "--pathspec-file-nul"];
        static string Written() => "/m/pathspecs";

        Same(new Staging(["add", .. given, "-A"], null, null), GitMirrors.Staged(["--literal-pathspecs", "add", "-A"], leftOut, "", Written));
        Same(new Staging(["-c", "a=b", "add", .. given, "--update"], null, null), GitMirrors.Staged(["-c", "a=b", "add", "--update"], leftOut, "", Written));
        Same(new Staging(["commit", "-m", "x"], ["add", "-u", .. given], null), GitMirrors.Staged(["commit", "-am", "x"], leftOut, "", Written));
        Same(new Staging(["commit", "-vm", "x"], ["add", "-u", .. given], null), GitMirrors.Staged(["commit", "-avm", "x"], leftOut, "", Written));
        Same(new Staging(["commit", "-ma"], null, null), GitMirrors.Staged(["commit", "-ma"], leftOut, "", Written));
        Same(new Staging(["commit", "--author", "-a", "-m", "x"], ["add", "-u", .. given], null), GitMirrors.Staged(["commit", "--all", "--author", "-a", "-m", "x"], leftOut, "", Written));
        Same(new Staging(["-c", "a=b", "--literal-pathspecs", "commit", "-m", "x"], ["add", "-u", .. given], null), GitMirrors.Staged(["-c", "a=b", "--literal-pathspecs", "commit", "-am", "x"], leftOut, "", Written));

        foreach (var (arguments, below, named) in new (string[], string, string)[]
        {
            (["--literal-pathspecs", "add", "--", "d/p"], "", "d/p"),
            (["--literal-pathspecs", "add", "--", "d"], "", "d"),
            (["--literal-pathspecs", "add", "--", "p"], "d", "p"),
            (["--literal-pathspecs", "add", "--", "."], "", "."),
            (["add", "--", "*.txt"], "", "*.txt"),
            (["add", "d/./x/../p"], "", "d/./x/../p"),
            (["commit", "-m", "x", "--", "../d"], "e", "../d"),
        })
        {
            Same(
                new Staging(arguments, null, $"'{named}', which 'git {string.Join(' ', arguments)}' names, is or may hold an entry the mirror of the tree leaves out, which git over it would stage as removed: it is refused"),
                GitMirrors.Staged(arguments, leftOut, below, Written));
        }

        string[] fromFile = ["add", "--pathspec-from-file=f"];
        Same(
            new Staging(fromFile, null, "'git add --pathspec-from-file=f' reads its paths from a file of its own, and the mirror of the tree leaves entries out, which git over it would stage as removed: it is refused"),
            GitMirrors.Staged(fromFile, leftOut, "", Written));

        // A path below a directory left out, by every verb that stages what it names.
        LeftOutOf[] hidden = [new("h", "a hidden place, which the work is shown nothing of")];

        foreach (var arguments in new[]
        {
            new[] { "--literal-pathspecs", "add", "--", "h/x" },
            ["update-index", "--remove", "--", "h/x"],
            ["rm", "--cached", "h/x"],
            ["mv", "h/x", "y"],
        })
        {
            Same(
                new Staging(arguments, null, $"'h/x', which 'git {string.Join(' ', arguments)}' names, is or may hold an entry the mirror of the tree leaves out, which git over it would stage as removed: it is refused"),
                GitMirrors.Staged(arguments, hidden, "", Written));
        }

        // A stash saves every change, and the forms that stage what they do not name, refused.
        foreach (var arguments in new[] { new[] { "stash" }, ["stash", "push", "-m", "x"], ["stash", "save"], ["stash", "create"], ["stash", "-u"] })
        {
            Same(
                new Staging(arguments, null, $"'git {string.Join(' ', arguments)}' saves every change of the work tree, and the mirror of the tree leaves entries out, which git over it would save as removed: it is refused"),
                GitMirrors.Staged(arguments, leftOut, "", Written));
        }

        // Paths read from the input are named nowhere: refused but where each has a flag alone set or cleared, staging nothing.
        foreach (var arguments in new[]
        {
            new[] { "update-index", "--again" }, ["update-index", "-g"], ["update-index", "--stdin"], ["update-index", "-z", "--stdin"],
            ["update-index", "--add", "--no-skip-worktree", "--stdin"], ["update-index", "--assume-unchanged", "--chmod=+x", "--stdin"],
            ["rm", "--stdin"], ["rm", "--pathspec-from-file=f"], ["add", "-p"], ["add", "--interactive"], ["commit", "-p"],
        })
        {
            Same(
                new Staging(arguments, null, $"'git {string.Join(' ', arguments)}' stages from the work tree paths it does not name, and the mirror of the tree leaves entries out, which git over it would stage as removed: it is refused"),
                GitMirrors.Staged(arguments, leftOut, "", Written));
        }

        foreach (var asked in new[]
        {
            new[] { "--literal-pathspecs", "add", "--", "e" }, ["commit", "-m", "x"], ["checkout", "--", "d/p"], ["stash", "list"], ["stash", "pop"],
            ["rm", "--", "e"], ["update-index", "--refresh"],
            ["update-index", "--no-split-index", "--no-assume-unchanged", "-z", "--stdin"], ["update-index", "--no-skip-worktree", "-z", "--stdin"],
        })
        {
            Same(new Staging(asked, null, null), GitMirrors.Staged(asked, leftOut, "", Written));
        }

        // Among many entries left out, each path is looked up by its own names: one at, above or below an entry is met,
        // one beside them is not, whatever the order the entries come in.
        LeftOutOf[] many = [.. Enumerable.Range(0, 64).Select(i => new LeftOutOf($"many/{i:D2}/deep/p", "a pipe")), new("z", "a pipe")];

        foreach (var (path, met) in new[] { ("many/07/deep/p", true), ("many/07", true), ("many", true), ("many/63/deep/p/below", true), ("z/below", true), ("many/07/deep/q", false), ("many/7/deep/p", false), ("y", false), ("many/07/deeper", false) })
        {
            Same(
                met ? new Staging(["rm", "--", path], null, $"'{path}', which 'git rm -- {path}' names, is or may hold an entry the mirror of the tree leaves out, which git over it would stage as removed: it is refused") : new Staging(["rm", "--", path], null, null),
                GitMirrors.Staged(["rm", "--", path], many, "", Written));
        }

        Same(new Staging(["add", "-A"], null, null), GitMirrors.Staged(["add", "-A"], [], "", Written));
    }

    /// <summary>
    /// A mirror that could not be made is made again at the next git over its tree: the failure is never kept for the
    /// process's life, which would refuse the tree every git of the tool's until it ended. Here the pinned git directory is
    /// not there at the first question - the mirror's place cannot be made in it - and is at the second.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AMirrorThatCouldNotBeMade_IsMadeAgainAtTheNextGit_NeverAFailureKeptForTheProcess()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var tree = temp.Combine("late");
        var gitDirectory = temp.Combine("late-git");
        Directory.CreateDirectory(tree);
        var pins = new GitDirectoryPins();
        pins.Pin(tree, gitDirectory, gitDirectory);
        var (git, requests) = Scripted(pins);
        var token = TestContext.Current.CancellationToken;

        await Assert.ThrowsAnyAsync<IOException>(() => git.RunAsync(tree, ["status"], cancellationToken: token));
        Assert.Empty(requests);

        Directory.CreateDirectory(gitDirectory);
        await git.RunAsync(tree, ["status"], cancellationToken: token);

        // No index of the tree's, so none copied or refreshed: the question alone, over the mirror made now.
        Assert.Equal(["status"], Verbs(requests));
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree"), requests[0].WorkingDirectory);
    }

    /// <summary>
    /// In a repository of its own below a pinned tree, a write of the configuration is refused, said, and runs nowhere - git
    /// there reads the configuration the tool made of the work's, which no write reaches and no sync back carries - and so is
    /// one in a tree whose sealed configuration the tool made whole, as it includes a file from its own directory; a reading
    /// runs over its mirror; each form of <c>git config</c> told by the one reading of its words
    /// (<see cref="GitMirrors.WritesConfiguration"/>), a form not known taken as one that writes.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AConfigurationWrite_InARepositoryOfItsOwn_IsRefused_AndAReadingRunsOverItsMirror()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var own = Path.Combine(tree, "own");
        Directory.CreateDirectory(Path.Combine(own, ".git"));
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output);
        var token = TestContext.Current.CancellationToken;

        foreach (var arguments in new[] { new[] { "config", "user.name", "x" }, ["config", "--unset", "user.name"], ["config", "set", "user.name", "x"], ["config", "--file", "f", "k", "v"] })
        {
            var said = $"'git {string.Join(' ', arguments)}' is refused in '{own}', a tree an isolated agent works over: it writes a "
                + "configuration, and git there reads the one the tool made of the repository's, which no write reaches";

            var answered = await git.RunAsync(own, arguments, cancellationToken: token);

            Assert.Equal(128, answered.ExitCode);
            Assert.Equal(said, answered.StandardError);
            output.Received(1).Warn("git", said);
        }

        File.WriteAllText(Path.Combine(gitDirectory, "config"), "[include]\n\tpath = more.inc\n");
        var sealedSaid = $"'git config user.name x' is refused in '{tree}', a tree an isolated agent works over: it writes a "
            + "configuration, and git there reads the one the tool made of the repository's, which no write reaches";

        var sealedAnswer = await git.RunAsync(tree, ["config", "user.name", "x"], cancellationToken: token);

        Assert.Equal(128, sealedAnswer.ExitCode);
        Assert.Equal(sealedSaid, sealedAnswer.StandardError);
        output.Received(1).Warn("git", sealedSaid);
        Assert.Empty(requests);

        foreach (var arguments in new[] { new[] { "config", "--get", "user.name" }, ["config", "user.name"], ["config", "get", "user.name"], ["config", "-l"], ["config", "--file", "f", "--list"], ["status"] })
        {
            Assert.False(GitMirrors.WritesConfiguration(arguments));
        }

        foreach (var arguments in new[] { new[] { "config" }, ["config", "--add", "a.b", "c"], ["config", "edit"], ["-c", "x.y=z", "config", "a.b", "c"] })
        {
            Assert.True(GitMirrors.WritesConfiguration(arguments));
        }

        await git.RunAsync(own, ["config", "--get", "user.name"], cancellationToken: token);

        Assert.Equal(["config"], Verbs(requests));
        Assert.Equal(Path.Combine(NestedPlace(gitDirectory, own), "git"), requests[0].Environment!["GIT_DIR"]);
    }

    /// <summary>
    /// Q3 over the real git: <c>add -A</c> over the mirror of a tree whose tracked names read as patterns - <c>a?b</c>,
    /// <c>a*</c> - which the work made pipes, stages none of them as removed, and stages the edit of <c>axb</c>, which
    /// <c>a?b</c> matches as a glob: each left-out name excluded as a name (<c>:(top,literal,exclude)</c>), from a directory
    /// below the root as from the root. Linux and macOS, which take <c>?</c> and <c>*</c> in a name.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AddDashA_OverAMirror_StagesNoEntryItLeavesOut_ThoughItsNameReadsAsAPattern()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        var tree = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, token))!.Path;
        Directory.CreateDirectory(Path.Combine(tree, "sub"));

        foreach (var name in new[] { "a?b", "a*", "axb", "aZ", "sub/s" })
        {
            File.WriteAllText(Path.Combine(tree, name), "1");
        }

        await harness.RunGitAsync(tree, ["add", "-A"], token);
        await harness.RunGitAsync(tree, ["commit", "-q", "-m", "names"], token);

        File.WriteAllText(Path.Combine(tree, "axb"), "2");

        foreach (var name in new[] { "a?b", "a*" })
        {
            File.Delete(Path.Combine(tree, name));
            TestLinks.Fifo(Path.Combine(tree, name));
        }

        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var pinned = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        var staged = await pinned.RunAsync(Path.Combine(tree, "sub"), ["add", "-A"], cancellationToken: token);

        Assert.True(staged.Succeeded, staged.StandardError);
        Assert.Equal(["M\taxb"], (await harness.RunGitAsync(tree, ["diff", "--cached", "--name-status"], token)).OutputLines);
    }

    /// <summary>
    /// On Windows no open waits on a file, so no mirror is made: a question over a pinned tree is asked over the tree itself,
    /// as it always was, with no copy of the index named.
    /// </summary>
    [Fact]
    public async Task OnWindows_AQuestion_IsAskedOverTheTreeItself()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps no file an open waits on; see the tests of the mirror, which skip here.");

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var (git, requests) = Scripted(pins);

        await git.RunAsync(tree, ["status"], cancellationToken: TestContext.Current.CancellationToken);

        var asked = Assert.Single(requests);
        Assert.Equal(tree, asked.WorkingDirectory);
        Assert.Null(asked.Environment!["GIT_INDEX_FILE"]);
        Assert.False(Directory.Exists(Path.Combine(gitDirectory, GitMirrors.PlaceName)));
    }

    /// <summary>
    /// A pin is given in its tree's root alone (<see cref="GitDirectoryPins.Of"/>): in a directory below the tree git finds
    /// the repository as it would, the tree's own or another made there - an agent's trees are made below a main checkout.
    /// The tree a question below it asks about (<see cref="GitDirectoryPins.Above"/>) is the deepest pinned tree above, unless
    /// a <c>.git</c> stands between, in the directory itself or in any directory below the tree on the way to it, each held
    /// by its handle from the tree's root and the deepest judged: a <c>.git</c> file naming a git directory strictly inside
    /// the pinned modules directory is a submodule's tree, and one naming a linked worktree's git directory of the pinned
    /// repository a linked worktree's, each pinned to it with the tree's hidden places; one naming anything else is refused,
    /// said. A git directory of its own is a repository of its own, the work's to write: a tree of its own, pinned with its git
    /// directory mirrored and the tree's hidden places, the launch's tree it is met below kept with it - a directory below it
    /// is in it, a repository of its own deeper still is met below the launch's tree too, and a <c>.git</c> file below it,
    /// a submodule's or a linked worktree's, is refused. A name that merely starts like the tree's is no directory of it, and
    /// covered by no pin (<see cref="GitDirectoryPins.Covers"/>).
    /// </summary>
    [Fact]
    public void APin_IsGivenInTheTreeSRoot_Alone_AndStandsOverABelowDirectory_ForAQuestion_UnlessARepositoryOfItsOwnStandsBetween()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var main = temp.Combine("main");
        var own = Path.Combine(main, "trees", "o1", "a");
        var src = Path.Combine(main, "src", "x");
        var sub = Path.Combine(main, "sub");
        var nested = Path.Combine(main, "wt", "nested");
        Directory.CreateDirectory(own);
        Directory.CreateDirectory(Path.Combine(own, "src"));
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(Path.Combine(sub, "deeper"));
        Directory.CreateDirectory(Path.Combine(nested, "src"));
        Directory.CreateDirectory(Path.Combine(own, ".git"));
        var inner = Path.Combine(own, "deep", "inner");
        Directory.CreateDirectory(Path.Combine(inner, ".git"));
        var lib = Path.Combine(own, "lib");
        Directory.CreateDirectory(lib);
        File.WriteAllText(Path.Combine(lib, ".git"), "gitdir: ../.git/modules/lib\n");
        File.WriteAllText(Path.Combine(sub, ".git"), "gitdir: ../.git/modules/sub\n");
        var git = Path.Combine(main, ".git");
        var linked = Path.Combine(main, "wts", "two");
        var deeper = Path.Combine(main, "wts", "deeper");
        Directory.CreateDirectory(linked);
        Directory.CreateDirectory(deeper);
        File.WriteAllText(Path.Combine(linked, ".git"), $"gitdir: {Path.Combine(git, "worktrees", "two")}\n");
        File.WriteAllText(Path.Combine(deeper, ".git"), $"gitdir: {Path.Combine(git, "worktrees", "two", "modules", "x")}\n");
        var pins = new GitDirectoryPins();
        pins.Pin(main, git, git, [new IsolatedPath("/home/me/.ssh", Directory: true)]);
        pins.Pin(nested, Path.Combine(git, "worktrees", "nested"), git);
        pins.Pin("/r/wt/a", "/r/.git/worktrees/a", "/r/.git");

        // The root alone is given the pin.
        Assert.Equal("/r/.git/worktrees/a", pins.Of("/r/wt/a")?.GitDirectory);
        Assert.Null(pins.Of("/r/wt/a/src/x"));
        Assert.Null(pins.Of("/r/wt/ab"));
        Assert.Null(pins.Of("/r"));

        // Covered by the paths alone.
        Assert.True(pins.Covers("/r/wt/a"));
        Assert.True(pins.Covers("/r/wt/a/src/x"));
        Assert.False(pins.Covers("/r/wt/ab"));
        Assert.False(pins.Covers("/r"));

        // A question below the tree asks about the deepest tree above, a submodule's own, or nothing where a repository of its
        // own stands between.
        Assert.Equal(new GitPinnedAt(pins.Of("/r/wt/a"), null), pins.Above("/r/wt/a", files));
        Assert.Equal(git, pins.Above(src, files).Pin?.GitDirectory);
        Assert.Equal(Path.Combine(git, "worktrees", "nested"), pins.Above(Path.Combine(nested, "src"), files).Pin?.GitDirectory);

        var modules = Path.Combine(git, "modules", "sub");
        Assert.Equal(new GitDirectoryPin(sub, modules, modules) { Hidden = [new IsolatedPath("/home/me/.ssh", Directory: true)] }, pins.Above(sub, files).Pin);
        Assert.Equal(sub, pins.Above(Path.Combine(sub, "deeper"), files).Pin?.Tree);

        Assert.Equal(new GitDirectoryPin(linked, Path.Combine(git, "worktrees", "two"), git) { Hidden = [new IsolatedPath("/home/me/.ssh", Directory: true)] }, pins.Above(linked, files).Pin);

        var refused = $"a .git stands at '{deeper}' that the tool neither made nor pinned (a .git file that names '{Path.Combine(git, "worktrees", "two", "modules", "x")}', "
            + "no submodule's or linked worktree's git directory of the tree's): it is the work's, and no git of the tool's runs where it leads";
        Assert.Equal(new GitPinnedAt(null, refused), pins.Above(deeper, files));

        // A repository of its own: a tree of its own, its git directory mirrored, met below the launch's tree.
        var ssh = new IsolatedPath("/home/me/.ssh", Directory: true);
        var ownGit = Path.Combine(own, ".git");
        var ownPin = new GitDirectoryPin(own, ownGit, ownGit) { Hidden = [ssh], GitMirrored = true };
        Assert.Equal(new GitPinnedAt(ownPin, null), pins.Above(own, files));
        Assert.Equal(new GitPinnedAt(ownPin, null), pins.Above(Path.Combine(own, "src"), files));
        Assert.Same(pins.Of(main), pins.Above(own, files).Pin!.From);
        Assert.NotEqual(ownPin, ownPin with { GitMirrored = false });

        var innerGit = Path.Combine(inner, ".git");
        Assert.Equal(new GitPinnedAt(new GitDirectoryPin(inner, innerGit, innerGit) { Hidden = [ssh], GitMirrored = true }, null), pins.Above(inner, files));
        Assert.Same(pins.Of(main), pins.Above(inner, files).Pin!.From);

        // A submodule's of a repository of its own: mirrored as that one's git directory is; a linked worktree's of it, refused.
        var libGit = Path.Combine(ownGit, "modules", "lib");
        Assert.Equal(new GitPinnedAt(new GitDirectoryPin(lib, libGit, libGit) { Hidden = [ssh], GitMirrored = true }, null), pins.Above(lib, files));
        Assert.Same(pins.Of(main), pins.Above(lib, files).Pin!.From);

        File.WriteAllText(Path.Combine(lib, ".git"), "gitdir: ../.git/worktrees/lib\n");
        var below = $"a .git stands at '{lib}' that the tool neither made nor pinned (a .git file below a repository of its own that names no submodule's git "
            + "directory of that one's, whose linked worktrees the tool mirrors none of): it is the work's, and no git of the tool's runs where it leads";
        Assert.Equal(new GitPinnedAt(null, below), pins.Above(lib, files));

        Assert.Equal(default(GitPinnedAt), pins.Above("/r/wt/ab", files));
        Assert.Equal(default(GitPinnedAt), pins.Above("/r", files));

        Assert.Equal(["/home/me/.ssh"], pins.Above(src, files).Pin!.Hidden.Select(place => place.Path).ToArray());
        Assert.Empty(pins.Above(Path.Combine(nested, "src"), files).Pin!.Hidden);
    }

    /// <summary>
    /// Two pins are equal whose three paths are and whose hidden places are the same sequence, whatever concrete type
    /// each collection has: a record compares a collection member by what it refers to, and two collections that hold the
    /// same - an empty array and an empty read-only list, as the launch and a pin's own default make them - refer to two
    /// things; on Linux the launch hides nothing, and a pin with no hidden places would not equal another with none. Held
    /// with a collection of the test's own (<see cref="Listed"/>), a type no compiler makes of a collection expression, so the
    /// two are of two types on every compiler and the test runs everywhere.
    /// </summary>
    [Fact]
    public void APin_IsComparedByWhatItHolds_ItsHiddenPlacesAsASequence()
    {
        var none = new GitDirectoryPin("/r/wt/a", "/r/.git/worktrees/a", "/r/.git");
        var noneByList = none with { Hidden = new Listed([]) };

        // Two concrete types by construction, whatever a compiler makes of the pin's own empty collection.
        Assert.NotEqual(none.Hidden.GetType(), noneByList.Hidden.GetType());

        Assert.Equal(none, noneByList);
        Assert.Equal(none.GetHashCode(), noneByList.GetHashCode());

        var key = new IsolatedPath("/home/me/.ssh", Directory: true);
        var one = none with { Hidden = [key] };
        var oneByList = none with { Hidden = new Listed([key]) };

        Assert.Equal(one, oneByList);
        Assert.Equal(one.GetHashCode(), oneByList.GetHashCode());
        Assert.NotEqual(none, one);
        Assert.NotEqual(one, none with { Hidden = [new IsolatedPath("/home/me/.aws", Directory: true)] });

        // What the work writes, as a sequence too: none known and a list of none are two answers.
        var written = none with { Written = ["/r/wt/a"] };

        Assert.Equal(written, none with { Written = new List<string> { "/r/wt/a" } });
        Assert.Equal(written.GetHashCode(), (none with { Written = new List<string> { "/r/wt/a" } }).GetHashCode());
        Assert.NotEqual(none, written);
        Assert.NotEqual(none, none with { Written = [] });
        Assert.NotEqual(written, none with { Written = ["/r/wt/b"] });
    }

    /// <summary>
    /// The place a launch's work writes that a path is in is the innermost of them, as a refusal names it
    /// (<see cref="GitMirrors.InTheWorks"/>): a place one launch writes inside another it writes, and another live launch's
    /// inside that, each holds what is below it, and the outer one the rest.
    /// </summary>
    [Fact]
    public void ThePlaceTheWorkWritesAPathIsIn_IsTheInnermostItWrites()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        // Each place as a launch names it: whole, every link on the way followed.
        string Real(string directory) => Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Directory.CreateDirectory(directory).FullName));

        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var git = Path.Combine(tree, ".git");
        var sealedGit = Real(git);
        var outer = Real(temp.Combine("w"));
        var inner = Real(Path.Combine(outer, "inner"));
        var deeper = Real(Path.Combine(inner, "deeper"));
        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        var other = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var own = new GitWorkRecords(harness.FileSystem, new Launching(202, running), file);
        var pins = new GitDirectoryPins(own);
        own.Record([sealedGit], [inner, outer]);
        pins.Pin(tree, git, git, written: [inner, outer]);
        other.Record([], [deeper]);

        Assert.Equal(
            [outer, inner, deeper, inner, outer],
            new[]
            {
                pins.Writing(Path.Combine(outer, "x")).Holding,
                pins.Writing(Path.Combine(inner, "x")).Holding,
                pins.Writing(Path.Combine(deeper, "x", "y")).Holding,
                pins.Writing(inner).Holding,
                pins.Writing(outer).Holding,
            });
    }

    /// <summary>
    /// Whether the work writes a place has one answer (<see cref="GitDirectoryPins.WorkWrites"/>, <see cref="GitDirectoryPins.Writing"/>),
    /// every live launch's of every process's: this process's pin of a tree, another process's pin of the same tree - whose
    /// places written are kept though this process's pin is the one met - and another's record alike; a place each holds,
    /// itself or below it, by whole names; every place where a launch names none of what its work writes. A process that
    /// has ended adds nothing. A place reached through a link is the place it leads to, as each launch names the places its
    /// work writes, and a pinned repository's objects such a place holds are said written (<see cref="GitDirectoryPins.ObjectStores"/>).
    /// A place spelt in another letter case or Unicode form - decomposed, or folded in full, which the runtime's ignore-case
    /// comparison tells apart - is the place on every system, and so is a pinned tree or git directory a git's own option
    /// names so: a directory may find names so where its system does not - macOS's in either form, Linux's folded ones by
    /// Unicode's full folding - and a check that refuses compares by a key alike for every such spelling
    /// (<see cref="PathCase.Refusing"/>).
    /// </summary>
    [Fact]
    public void WhetherTheWorkWritesAPlace_IsOneAnswer_EveryLiveLaunchsOfEveryProcesss()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        // Each place as a launch names it: whole, every link on the way followed.
        string Real(string directory) => Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Directory.CreateDirectory(directory).FullName));

        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var git = Path.Combine(tree, ".git");
        var sealedGit = Real(git);
        var mine = Real(temp.Combine("mine"));
        var theirs = Real(temp.Combine("theirs"));
        var recorded = Real(temp.Combine("recorded"));
        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        var other = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var own = new GitWorkRecords(harness.FileSystem, new Launching(202, running), file);
        var pins = new GitDirectoryPins(own);
        own.Record([sealedGit], [mine]);
        pins.Pin(tree, git, git, written: [mine]);
        other.Record([], [recorded], [new GitWorkPin(tree, git, git, WritesGit: false, [], [theirs])]);

        Assert.Equal([mine], pins.Of(tree)!.Written!.ToArray());
        Assert.Equal(
            (true, true, true, true, false, false),
            (pins.WorkWrites(mine), pins.WorkWrites(Path.Combine(theirs, "x")), pins.WorkWrites(Path.Combine(recorded, "x", "y")), pins.WorkWrites(theirs + Path.DirectorySeparatorChar), pins.WorkWrites(temp.Combine("sealed")), pins.WorkWrites(temp.Combine("theirsx"))));
        Assert.Equal(theirs, pins.Writing(Path.Combine(theirs, "repo")).Holding);
        Assert.Equal(recorded, pins.Writing(recorded).Holding);
        Assert.Null(pins.Writing(temp.Combine("sealed")).Holding);

        // Spelt in another letter case, on every system.
        var otherCase = Path.Combine(Path.GetDirectoryName(theirs)!, Path.GetFileName(theirs).ToUpperInvariant(), "x");

        Assert.Equal((true, theirs), (pins.WorkWrites(otherCase), pins.Writing(otherCase).Holding));

        // In another Unicode form - decomposed, as macOS may give a name back - and folded in full, where the runtime's
        // ignore-case comparison tells ß from ss, on every system.
        var composed = Real(temp.Combine("Straße-Café"));
        var unicode = new GitDirectoryPins();
        unicode.Pin(tree, git, git, written: [composed]);
        var decomposed = Path.Combine(Path.GetDirectoryName(composed)!, "STRASSE-CAFÉ", "x");

        Assert.Equal((true, composed), (unicode.WorkWrites(decomposed), unicode.Writing(decomposed).Holding));

        // A place reached through a link is the place it leads to.
        var linked = temp.Combine("linked");
        TestLinks.DirectoryLink(linked, recorded);

        Assert.True(pins.WorkWrites(Path.Combine(linked, "x")));
        Assert.Equal(recorded, pins.Writing(Path.Combine(linked, "x")).Holding);

        // A pinned repository's objects a written place holds are said written, held from the tree the work writes.
        other.Record([], [recorded, Real(tree)], [new GitWorkPin(tree, git, git, WritesGit: false, [], [theirs])]);

        Assert.Equal([new GitObjectStore(Path.Combine(git, "objects"), tree, Written: true)], pins.ObjectStores);

        // That process has ended: what its launches wrote is written no more, and the objects are held from themselves.
        running.Remove(101);

        Assert.Equal((true, false, false), (pins.WorkWrites(mine), pins.WorkWrites(theirs), pins.WorkWrites(recorded)));
        Assert.Equal([new GitObjectStore(Path.Combine(git, "objects"), Path.Combine(git, "objects"), Written: false)], pins.ObjectStores);

        // A launch that names none of what its work writes writes every place, as one without the isolation does - and its
        // places add none a git is refused in by name.
        running.Add(101);
        other.Record([], writes: null);

        Assert.True(pins.WorkWrites(temp.Combine("sealed")));
        Assert.Null(pins.Writing(temp.Combine("sealed")).Holding);

        // A pinned git directory apart from its tree, and the tree, named in another letter case, are reached, on every system.
        var apartTree = Directory.CreateDirectory(temp.Combine("apart")).FullName;
        var apartGit = Directory.CreateDirectory(temp.Combine("apartgit")).FullName;
        pins.Pin(apartTree, apartGit, apartGit);

        Assert.Equal((true, true), (pins.Reaches(temp.Combine("APARTGIT")), pins.Reaches(temp.Combine("APART", "x"))));

        // And named in another Unicode form and case: the angstrom sign and a decomposed o with its diaeresis.
        var named = Directory.CreateDirectory(temp.Combine("Ångström")).FullName;
        unicode.Pin(named, Path.Combine(named, ".git"), Path.Combine(named, ".git"), written: []);

        Assert.Equal((true, true, false), (unicode.Reaches(temp.Combine("ÅNGSTRÖM", "x")), unicode.Reaches(temp.Combine("ÅNGSTRÖM", ".GIT")), unicode.Reaches(temp.Combine("Angstrom"))));
    }

    /// <summary>
    /// A place the work writes on macOS's data volume is that place by the volume's name and without it, as what is in the
    /// volume is named both ways - weighed as a hidden place is (<see cref="RefusingPlaces"/>): a place asked of whole, and a
    /// directory a walk looked a name up in, a name at a time (<see cref="WorkWritten"/>), by either name; one whose names
    /// only begin as the volume's does is neither. A place at or above the volume's name holds every path from the root, and
    /// a pinned tree is reached by either name. Off Windows, which makes a path from the root <c>/</c> whole on a drive.
    /// </summary>
    [Fact]
    public void APlaceTheWorkWritesOnMacOsDataVolume_IsThatPlaceByEitherName()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a path from the root / whole on a drive, which no volume's name begins.");

        using var temp = new TempDirectory();
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: ["/Users/someone/work", "/System/Volumes/Data/private/written"]);

        Assert.Equal(
            (true, "/Users/someone/work", true, "/System/Volumes/Data/private/written", false, null),
            (pins.WorkWrites("/System/Volumes/Data/Users/someone/work/x"), pins.Writing("/System/Volumes/Data/Users/someone/work/x").Holding,
                pins.WorkWrites("/private/written/y"), pins.Writing("/private/written/y").Holding,
                pins.WorkWrites("/System/Volumes/Database/Users/someone/work"), pins.Writing("/System/Volumes/Database/Users/someone/work").Holding));

        var written = pins.Written();
        var data = WalkedPath.Whole("/").Then("System").Then("Volumes").Then("Data");

        Assert.Equal(
            (true, true, false),
            (written.Holds(data.Then("Users").Then("someone").Then("work").Then("x")), written.Holds(WalkedPath.Whole("/private").Then("written")),
                written.Holds(WalkedPath.Whole("/System/Volumes/Database").Then("Users").Then("someone").Then("work"))));

        // A place at or above the volume's name holds every path from the root, as each is named below that name too; and
        // a git's own option reaches a pinned tree by either name.
        foreach (var holder in new[] { "/System/Volumes/Data", "/System/Volumes", "/System" })
        {
            var above = new GitDirectoryPins();
            above.Pin(tree, git, git, written: [holder]);

            Assert.Equal(
                (holder, holder, true),
                (above.Writing("/Users/someone/work").Holding, above.Writing("/System/Volumes/Data/Users/someone").Holding,
                    above.Written().Holds(WalkedPath.Whole("/Users").Then("someone"))));
        }

        Assert.Equal((true, true), (pins.Reaches("/System/Volumes/Data" + tree), pins.Reaches("/System/Volumes/Data" + Path.Combine(git, "objects"))));
    }

    /// <summary>
    /// Whether an isolated agent's work writes a place where where it leads cannot be told - a place on the way that moved
    /// while it was judged, a name the system will not give - is never answered "not written": it is written, the answer that
    /// refuses (<see cref="GitDirectoryPins.WorkWrites"/>), a git of the tool's is refused there, saying why
    /// (<see cref="GitMirrors.InTheWorks"/>), and a git directory there is sealed by no launch (<see cref="GitWorkRecords.Seals"/>).
    /// Links on the way that lead round to each other lead nowhere, as the system finds too: such a place is weighed as spelt.
    /// Beside a launch whose work runs without the isolation, taken to write every place, it is refused as it is without one.
    /// </summary>
    [Fact]
    public void APlaceWhereItLeadsCannotBeTold_IsWritten_NoGitRunsThere_AndNoneSealsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var untold = temp.Combine("untold");
        var round = temp.Combine("round");
        var written = Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Directory.CreateDirectory(temp.Combine("written")).FullName));
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var git = Path.Combine(tree, ".git");
        var records = new GitWorkRecords(new Unresolved(harness.FileSystem, untold, round), new Launching(101, new HashSet<int> { 101 }), temp.Combine("isolation", GitWorkRecords.FileName));
        var pins = new GitDirectoryPins(records);
        records.Record([Path.Combine(untold, ".git"), Path.Combine(round, ".git")], [written]);
        pins.Pin(tree, git, git, written: [written]);

        var repository = Path.Combine(untold, "repo");

        Assert.Equal(
            (true, false, false),
            (pins.WorkWrites(repository), pins.WorkWrites(Path.Combine(round, "repo")), pins.WorkWrites(temp.Combine("elsewhere"))));
        Assert.Equal(
            $"whether an isolated agent's work writes '{repository}' cannot be told ({Unresolved.Untold.TrimEnd('.')})",
            pins.Writing(repository).Untold);
        Assert.Null(pins.Writing(Path.Combine(round, "repo")).Untold);
        Assert.Null(pins.Writing(written).Untold);
        var refused = $"'git status' is refused in '{repository}': whether an isolated agent's work writes '{repository}' cannot be told "
            + $"({Unresolved.Untold.TrimEnd('.')}), and no git of the tool's runs where the work may make a repository of its own";

        Assert.Equal(refused, GitMirrors.InTheWorks(pins, repository, ["status"]));
        Assert.Null(GitMirrors.InTheWorks(pins, Path.Combine(round, "repo"), ["status"]));
        Assert.Equal((false, true), (records.Seals(Path.Combine(untold, ".git")), records.Seals(Path.Combine(round, ".git"))));

        records.Record([], writes: null);

        Assert.True(pins.WorkWrites(temp.Combine("elsewhere")));
        Assert.Equal(refused, GitMirrors.InTheWorks(pins, repository, ["status"]));
        Assert.Null(GitMirrors.InTheWorks(pins, temp.Combine("elsewhere"), ["status"]));
    }

    /// <summary>
    /// A repository's objects are one store however many pins name them, judged of the store alone: written where any pin
    /// says its git directory is the work's (<see cref="GitDirectoryPin.GitMirrored"/>), though no place the work writes holds
    /// them and the other pin, a linked worktree's, says none; and held from that git directory, the nearest place to them
    /// whose own entry the work cannot replace where it writes none of the tree (<see cref="GitObjectStore.Anchor"/>).
    /// </summary>
    [Fact]
    public void ARepositorysObjects_WhoseGitDirectoryTheWorkWrites_AreWrittenWhicheverPinNamesThem_AndHeldFromThatGitDirectory()
    {
        using var temp = new TempDirectory();
        var main = temp.Combine("main");
        var git = Path.Combine(main, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(temp.Combine("linked"), Path.Combine(git, "worktrees", "linked"), git, written: [temp.Combine("elsewhere")]);
        pins.Pin(main, git, git, written: [temp.Combine("elsewhere")], writesGitDirectory: true);

        Assert.Equal([new GitObjectStore(Path.Combine(git, "objects"), git, Written: true)], pins.ObjectStores);
    }

    /// <summary>
    /// A git directory the work's is so by both names macOS gives what is on its data volume: a repository's objects one pin
    /// names without the volume's name, where the pin that says its git directory is the work's names it through that name,
    /// are written and held from that git directory as the store by the volume's name is - each store by its own spelling.
    /// Off Windows, which makes a path from the root <c>/</c> whole on a drive.
    /// </summary>
    [Fact]
    public void AGitDirectoryTheWorkWrites_IsSoByEitherNameOfMacOsDataVolume()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a path from the root / whole on a drive, which no volume's name begins.");

        using var temp = new TempDirectory();
        var main = temp.Combine("main");
        var git = Path.Combine(main, ".git");
        var onIt = "/System/Volumes/Data" + git;
        var pins = new GitDirectoryPins();
        pins.Pin(temp.Combine("linked"), Path.Combine(git, "worktrees", "linked"), git, written: [temp.Combine("elsewhere")]);
        pins.Pin("/System/Volumes/Data" + main, onIt, onIt, written: [temp.Combine("elsewhere")], writesGitDirectory: true);

        Assert.Equal(
            new[] { new GitObjectStore(Path.Combine(git, "objects"), git, Written: true), new GitObjectStore(Path.Combine(onIt, "objects"), onIt, Written: true) }
                .OrderBy(store => store.Objects, StringComparer.Ordinal),
            pins.ObjectStores);
    }

    /// <summary>
    /// A repository the isolation seals that borrows its objects from a pinned one a live launch's work writes - an agent's
    /// repository lending from the main checkout a side-task's work writes - reads those objects over the mirror of them its
    /// own mirror keeps, on every system - where no open waits too, which meets such a tree over its mirror for that alone:
    /// its alternates there name that mirror, never the lender's object directory, and an object of the lender's is read
    /// through it. Once no live launch's work writes the lender, its alternates name the lender's objects as they stand.
    /// </summary>
    [Fact]
    public async Task ARepositoryBorrowingObjectsTheWorkMayWrite_ReadsThemOverTheMirrorOfThem_OnEverySystem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        string Real(string directory) => Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Directory.CreateDirectory(directory).FullName));

        var main = Directory.CreateDirectory(temp.Combine("main")).FullName;
        await harness.InitializeGitRepositoryAsync(main, token);
        File.WriteAllText(Path.Combine(main, "a.txt"), "lent");
        await harness.RunGitAsync(main, ["add", "-A"], token);
        await harness.RunGitAsync(main, ["commit", "-q", "-m", "a"], token);
        var blob = (await harness.RunGitAsync(main, ["rev-parse", "HEAD:a.txt"], token)).StandardOutput.Trim();
        var agent = Directory.CreateDirectory(temp.Combine("agent")).FullName;
        await harness.InitializeGitRepositoryAsync(agent, token);
        var mainGit = Path.Combine(main, ".git");
        var agentGit = Path.Combine(agent, ".git");
        var objects = Path.Combine(mainGit, "objects");
        File.WriteAllText(Path.Combine(agentGit, "objects", "info", "alternates"), objects + "\n");

        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        var side = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var own = new GitWorkRecords(harness.FileSystem, new Launching(202, running), file);
        var pins = new GitDirectoryPins(own);
        var work = Real(temp.Combine("work"));
        own.Record([Real(agentGit), Real(mainGit)], [work]);
        pins.Pin(agent, agentGit, agentGit, written: [work]);
        pins.Pin(main, mainGit, mainGit, written: [work]);
        side.Record([], [Real(main)]);

        var client = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var answered = await client.RunAsync(agent, ["cat-file", "-p", blob], cancellationToken: token);
        var made = Path.Combine(agentGit, GitMirrors.PlaceName, "git", "objects", "info", "alternates");
        var borrowed = Path.Combine(agentGit, GitMirrors.PlaceName, "borrowed", HeldDirectory.ShortKeyOf(objects));

        Assert.Equal((0, "lent"), (answered.ExitCode, answered.StandardOutput));
        Assert.Equal(borrowed + "\n", File.ReadAllText(made));
        Assert.True(Directory.Exists(borrowed));

        // The side-task has ended: the lender's objects are named as they stand.
        running.Remove(101);
        answered = await client.RunAsync(agent, ["cat-file", "-p", blob], cancellationToken: token);

        Assert.Equal((0, "lent"), (answered.ExitCode, answered.StandardOutput));
        Assert.Equal(OperatingSystem.IsWindows() ? borrowed + "\n" : objects + "\n", File.ReadAllText(made));
    }

    /// <summary>
    /// A clone made with <c>--shared</c>, of one made so itself, is read by the tool's git where an agent's work writes its git directory but the file that names
    /// the store it borrows from, and so is an agent's repository that borrows from it: each object read, the one of the store's own store among them. The same
    /// line is left out where the work may write that file, and where it may write the store it names.
    /// </summary>
    /// <param name="sealedFile">Whether the launch keeps its work from the file.</param>
    /// <param name="written">Whether the work writes the store.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ASharedClonesObjects_AreReadFromTheStoreItsPersonNamed_WhereNoWorkWritesTheFileOrTheStore(bool sealedFile, bool written)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var root = Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(temp.Path));
        var (first, second, main, agent) = (Path.Combine(root, "first"), Path.Combine(root, "second"), Path.Combine(root, "main"), Path.Combine(root, "agent"));
        await harness.InitializeGitRepositoryAsync(Directory.CreateDirectory(first).FullName, token);
        File.WriteAllText(Path.Combine(first, "a.txt"), "lent");
        await harness.RunGitAsync(first, ["add", "-A"], token);
        await harness.RunGitAsync(first, ["commit", "-q", "-m", "a"], token);
        await harness.RunGitAsync(root, ["clone", "--quiet", "--shared", first, second], token);
        await harness.RunGitAsync(root, ["clone", "--quiet", "--shared", second, main], token);
        await harness.RunGitAsync(root, ["clone", "--quiet", "--shared", main, agent], token);
        var pins = new GitDirectoryPins();

        foreach (var tree in new[] { main, agent })
        {
            var git = Path.Combine(tree, ".git");
            pins.Pin(tree, git, git, written: written ? [main, agent, second] : [main, agent], writesGitDirectory: true, sealsAlternates: sealedFile);
        }

        var client = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));

        foreach (var tree in new[] { main, agent })
        {
            var answered = await client.RunAsync(tree, ["cat-file", "-p", "HEAD:a.txt"], cancellationToken: token);
            Assert.Equal(sealedFile && !written ? (0, "lent") : (128, string.Empty), (answered.ExitCode, answered.StandardOutput));
        }
    }

    /// <summary>
    /// On Windows a tree met over the mirror of its git directories alone - a sealed repository that borrows objects the work
    /// may write - is not mirrored: git reads what its command line names in the tree itself, as it stands, so each is weighed
    /// so (<see cref="GitMirrors.Naming"/>), before the sync and after it. A name out of the tree, of a place no work writes
    /// by no way the work writes, is git's to open; one in the tree, in a place a side-task's work writes below the tree's
    /// root, is the work's: refused, run nowhere.
    /// </summary>
    [Fact]
    public async Task OnWindows_ANameOfATreeNotMirrored_IsWeighedAsTheTreeStands()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps no file an open waits on; elsewhere every tree git meets so is mirrored.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        string Real(string directory) => Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Directory.CreateDirectory(directory).FullName));

        var main = Directory.CreateDirectory(temp.Combine("main")).FullName;
        await harness.InitializeGitRepositoryAsync(main, token);
        var agent = Directory.CreateDirectory(temp.Combine("agent")).FullName;
        await harness.InitializeGitRepositoryAsync(agent, token);
        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "--bare", "outside.git"], token);
        var mainGit = Path.Combine(main, ".git");
        var agentGit = Path.Combine(agent, ".git");
        File.WriteAllText(Path.Combine(agentGit, "objects", "info", "alternates"), Path.Combine(mainGit, "objects") + "\n");

        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        var side = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var own = new GitWorkRecords(harness.FileSystem, new Launching(202, running), file);
        var pins = new GitDirectoryPins(own);
        var work = Real(temp.Combine("work"));
        own.Record([Real(agentGit), Real(mainGit)], [work]);
        pins.Pin(agent, agentGit, agentGit, written: [work]);
        pins.Pin(main, mainGit, mainGit, written: [work]);
        side.Record([], [Real(main), Real(Path.Combine(agent, "inner"))]);

        var client = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var outside = await client.RunAsync(agent, ["rev-parse", "--resolve-git-dir", "../outside.git"], cancellationToken: token);
        var inner = await client.RunAsync(agent, ["rev-parse", "--resolve-git-dir", "inner/x"], cancellationToken: token);

        Assert.Equal(0, outside.ExitCode);
        Assert.Equal(["../outside.git"], outside.OutputLines);
        Assert.Equal(
            (128, $"'git rev-parse --resolve-git-dir inner/x' is refused in '{agent}', a tree an isolated agent works over: its option '--resolve-git-dir' "
                + "names 'inner/x', a place an isolated agent's work writes, which git would open as it stands"),
            (inner.ExitCode, inner.StandardError));
    }

    /// <summary>
    /// On Windows an alternates line rooted on no drive names no single place, for git reads it on the reading process's
    /// current drive, and nor does one on a drive from no root of it (<c>C:x\objects</c>), which git reads from that drive's
    /// current directory of the reading process (<see cref="GitAlternates.Named"/>): the pinned tree is taken to borrow what the work may write - the
    /// safe answer, which meets every question of git's over the tree's mirror - never read on any one drive.
    /// </summary>
    /// <param name="line">The alternates line.</param>
    [Theory]
    [InlineData("/x/objects")]
    [InlineData(@"\x\objects")]
    [InlineData(@"C:x\objects")]
    public void AnAlternatesLineRootedOnNoDrive_IsTakenToBorrowWhatTheWorkWrites_OnWindows(string line)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a path rooted on no drive, or on a drive from no root of it, from where the reading process is.");

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(gitDirectory, "objects", "info")).FullName, "alternates"), line + "\n");

        Assert.True(pins.BorrowsWritten(pins.Of(tree)!, new HarnessFactory().FileSystem));
    }

    /// <summary>
    /// An alternates line that is no UTF-8 names no place any reader can tell, on every system (<see cref="GitAlternates.Named"/>):
    /// the pinned tree is taken to borrow what the work may write - the safe answer, which meets every question of git's over
    /// the tree's mirror - never taken to borrow nothing.
    /// </summary>
    [Fact]
    public void AnAlternatesLineThatIsNoUtf8_IsTakenToBorrowWhatTheWorkWrites_OnEverySystem()
    {
        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(gitDirectory, "objects", "info")).FullName, "alternates"), [(byte)'x', 0xFF, (byte)'\n']);

        Assert.True(pins.BorrowsWritten(pins.Of(tree)!, new HarnessFactory().FileSystem));
    }

    /// <summary>
    /// A pinned git directory with no <c>objects/info</c> - none made yet, or a file in its stead - borrows nothing, as git
    /// finds no alternates there (<see cref="GitDirectoryFiles.Read(IFileSystem, string, string, Func{string, bool})"/>), on
    /// every system: what is not there is never taken for what could not be read, which would meet every question over the
    /// tree's mirror.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APinnedGitDirectoryWithNoObjectInformation_BorrowsNothing_OnEverySystem(bool fileInItsStead)
    {
        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);

        if (fileInItsStead)
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(gitDirectory, "objects")).FullName, "info"), "a file");
        }

        Assert.False(pins.BorrowsWritten(pins.Of(tree)!, new HarnessFactory().FileSystem));
    }

    /// <summary>
    /// Whether a pinned tree borrows objects the work may write is judged along the whole chain of alternates git reads
    /// (<see cref="GitAlternatesWalk"/>), on every system: a store the tree's alternates name, whose own alternates name
    /// another, and on, as deep as the chain goes - past the five git itself reads, which errs safe - each store's alternates
    /// held once however many name it, and a chain that comes back to a store ending there; a line git wrote in its C quoting
    /// read back as git reads it (<see cref="GitName.Unquoted"/>), and a line that is not whole made so from where its store
    /// stands as the system names it, a link on the way to the store followed, as git resolves one. A store the work may
    /// write is reached and never read: its alternates are the work's, a pipe it put there never held nor opened, witnessed
    /// where the system makes one. A chain that reaches one borrows written objects; one that reaches none borrows nothing.
    /// </summary>
    [Theory]
    [InlineData("plain", true)]
    [InlineData("quoted", true)]
    [InlineData("relative", true)]
    [InlineData("deep", true)]
    [InlineData("shared", true)]
    [InlineData("cycle", false)]
    public void AChainOfAlternates_IsJudgedWhole_EachStoreHeldOnce_OnEverySystem(string shape, bool borrows)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var git = temp.Combine("git");
        var written = Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(Directory.CreateDirectory(temp.Combine("written")).FullName));
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [written]);

        // The stores reached through a link, where a line names one from where it stands: three up from the real one is the
        // test's directory, from the link its parent.
        if (shape == "relative")
        {
            TestLinks.DirectoryLink(temp.Combine("linked"), Directory.CreateDirectory(temp.Combine("real", "stores")).FullName);
        }

        // What each store's alternates name, by the chain's shape; "t" the store the work writes.
        (string From, string[] To)[] chain = shape switch
        {
            "deep" => [.. Enumerable.Range(1, 7).Select(at => ($"s{at}", new[] { at == 7 ? "t" : $"s{at + 1}" }))],
            "shared" => [("u", ["w"]), ("v", ["w"]), ("w", ["t"])],
            "cycle" => [("u", ["v"]), ("v", ["u"])],
            _ => [("u", ["t"])],
        };
        string[] first = shape switch { "deep" => ["s1"], "shared" => ["u", "v"], _ => ["u"] };
        string Store(string name) => name == "t"
            ? Path.Combine(written, "objects")
            : shape switch
            {
                "quoted" => temp.Combine("stores", name + "é"),
                "relative" => temp.Combine("linked", name),
                _ => temp.Combine("stores", name),
            };
        string Line(string name) => shape switch
        {
            "quoted" => CQuoted(Store(name)),
            "relative" when name == "t" => Path.Combine("..", "..", "..", "written", "objects"),
            _ => Store(name),
        };
        string Lines(string[] names) => string.Concat(names.Select(name => Line(name) + "\n"));

        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(git, "objects", "info")).FullName, "alternates"), Lines(first));

        foreach (var (from, to) in chain)
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Store(from), "info")).FullName, "alternates"), Lines(to));
        }

        var release = PipeWhereMade(Path.Combine(Directory.CreateDirectory(Path.Combine(Store("t"), "info")).FullName, "alternates"), Lines(first));
        var counted = new HoldsKept(harness.FileSystem);
        bool answered;
        int opened;

        try
        {
            answered = pins.BorrowsWritten(pins.Of(tree)!, counted);
        }
        finally
        {
            opened = release();
        }

        // The tree's own alternates held first, then each other store's once, the written one's never.
        string[] each = [Path.Combine(git, "objects", "info"), .. chain.Select(one => Path.Combine(Store(one.From), "info")).Order(StringComparer.Ordinal)];
        string[] held = [.. counted.Held.Take(1), .. counted.Held.Skip(1).Order(StringComparer.Ordinal)];

        Assert.Equal((borrows, 0), (answered, opened));
        Assert.Equal(each, held);
    }

    /// <summary>
    /// A pin made again for the same tree and git directories keeps what it held and learns more: once a launch says the work
    /// writes the git directory, it is mirrored as one the work writes for the life of the process, whatever a later pin
    /// says - as the work may have written it before - and what the work writes is the union of what each said, none known
    /// where one said none.
    /// </summary>
    [Fact]
    public void APinMadeAgain_KeepsItsGitDirectoryMirrored_AndUnitesWhatTheWorkWrites()
    {
        var pins = new GitDirectoryPins();
        pins.Pin("/r", "/r/.git", "/r/.git", written: ["/r"]);

        Assert.False(pins.Of("/r")!.GitMirrored);

        pins.Pin("/r", "/r/.git", "/r/.git", written: ["/tmp/a"], writesGitDirectory: true);
        pins.Pin("/r", "/r/.git", "/r/.git", written: ["/tmp/b"]);

        Assert.True(pins.Of("/r")!.GitMirrored);
        Assert.Equal(["/r", "/tmp/a", "/tmp/b"], pins.Of("/r")!.Written!.ToArray());

        pins.Pin("/r", "/r/.git", "/r/.git");

        Assert.True(pins.Of("/r")!.GitMirrored);
        Assert.Null(pins.Of("/r")!.Written);
    }

    /// <summary>
    /// A tree a live launch of another process of the tool's pinned is pinned in this one too, as that process's record names
    /// it: a git of a process that launches nothing meets it as the launching process's gits do - a verb that writes the
    /// records of worktrees, in a repository whose git directory the work writes, refused, said, on every system - and as it
    /// stands once that process has ended, its record read no more.
    /// </summary>
    [Fact]
    public async Task ATreeALiveLaunchOfAnotherProcessPinned_IsPinnedInThisOneToo_AsItsRecordNamesIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var file = Path.Combine(temp.Path, "isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        var launching = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var pins = new GitDirectoryPins(new GitWorkRecords(harness.FileSystem, new Launching(202, running), file));
        IReadOnlyList<string> written = [Path.Combine(temp.Path, "work"), tree];
        launching.Record([], written, [new GitWorkPin(tree, git, git, WritesGit: true, [], written)]);

        Assert.True(pins.Covers(tree));
        Assert.True(pins.Of(tree) is { GitMirrored: true });

        var output = Substitute.For<IHarnessOutput>();
        var client = new GitClient(harness.ProcessRunner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var said = $"'git worktree prune' is refused in '{tree}', in a repository whose git directory the work writes, which an isolated "
            + "agent works over: the tool mirrors no linked worktree of it, and the records of its linked worktrees are the work's, which "
            + "its mirror leaves out - so while the work of a dssharness command (pid 101), since ";

        var answered = await client.RunAsync(tree, ["worktree", "prune"], cancellationToken: token);

        Assert.Equal(128, answered.ExitCode);
        Assert.StartsWith(said, answered.StandardError, StringComparison.Ordinal);
        Assert.EndsWith("Z may write there, and no longer than it runs", answered.StandardError, StringComparison.Ordinal);
        output.Received(1).Warn("git", answered.StandardError);

        running.Remove(101);

        Assert.False(pins.Covers(tree));
        Assert.Equal(0, (await client.RunAsync(tree, ["worktree", "prune"], cancellationToken: token)).ExitCode);
    }

    /// <summary>
    /// Where the system takes one letter case for another, one place spelt in two cases is one place to the pins, the mirrors
    /// and the lock alike (<see cref="PathCase.Compared"/>): a tree another process's live launch pinned as it spells
    /// it is this process's pin under the other spelling, and once this process pins it too, its own pin is the one met under
    /// either; a git over it under the second spelling meets the mirror the first made - the same place, never a second one -
    /// with the stamp it wrote, so nothing is made again (a file left in the place stays); and the place has one lock.
    /// Held so where the final path of a held directory names the spelling the disk keeps, as Windows' does, which makes
    /// one place one name before any rule of the tool's is met - and where it keeps the spelling the directory was reached
    /// by (<see cref="SpellingKept"/>), which brings the place to the mirrors in both spellings: the rule alone holds it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnePlaceSpeltInTwoCases_IsOnePin_OneMirror_OneStamp_AndOneLock_WhereTheSystemTakesOneCaseForAnother(bool spellingKept)
    {
        Assert.SkipUnless(PathCase.Compared == StringComparison.OrdinalIgnoreCase, "Only where the system takes one letter case for another is one place spelt in two.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var turned = new string([.. tree.Select(letter => char.IsUpper(letter) ? char.ToLowerInvariant(letter) : char.ToUpperInvariant(letter))]);
        var git = Path.Combine(tree, ".git");
        var file = Path.Combine(temp.Path, "isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        var launching = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var pins = new GitDirectoryPins(new GitWorkRecords(harness.FileSystem, new Launching(202, running), file));
        launching.Record([], [turned], [new GitWorkPin(turned, Path.Combine(turned, ".git"), Path.Combine(turned, ".git"), WritesGit: true, [], [turned])]);

        Assert.NotEqual(tree, turned);
        Assert.Equal(turned, pins.Of(tree)?.Tree);
        Assert.True(pins.Covers(Path.Combine(tree, "sub")));

        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        IHeldNative native = spellingKept ? new SpellingKept() : HeldDirectory.SystemNative;
        var mirrors = new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Native = native };
        var client = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: mirrors);

        var first = await client.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(first.Succeeded, first.StandardError);

        // A file of the test's in the place: a mirror made again clears the place, and it with it.
        var kept = Path.Combine(git, GitMirrors.PlaceName, "kept");
        File.WriteAllText(kept, "kept");
        pins.Pin(tree, git, git, writesGitDirectory: true);

        Assert.Equal(tree, pins.Of(turned)?.Tree);

        // Pins of this process's alone, no record among them: the same rule - a tree pinned again under the other spelling one
        // pin, its git directory the work's as the first said.
        var own = new GitDirectoryPins();
        own.Pin(tree, git, git, writesGitDirectory: true);

        Assert.Equal(tree, own.Of(turned)?.Tree);

        own.Pin(turned, Path.Combine(turned, ".git"), Path.Combine(turned, ".git"));

        Assert.True(own.Of(tree) is { GitMirrored: true });
        Assert.Equal(turned, own.TreeHolding(Path.Combine(tree, ".git", "objects")));

        var second = await client.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(second.Succeeded, second.StandardError);
        Assert.Equal(first.OutputLines, second.OutputLines);
        Assert.Equal((runner.Asked[0].Directory, runner.Asked[0].GitDirectory), (runner.Asked[1].Directory, runner.Asked[1].GitDirectory));
        Assert.True(File.Exists(kept), "the mirror was made again under the second spelling");
        Assert.Equal(2, mirrors.LetGo(tree));
        Assert.Equal(MirrorLock.PathOf(pins.LocksIn(harness.FileSystem), GitMirrors.LockOf(HeldDirectory.SystemNative, Path.Combine(turned, ".git"))), Assert.Single(Directory.GetFiles(pins.LocksIn(harness.FileSystem))));

        // Another holder of the place - mirrors of another tool's over the same pins, as another process's are - writes it, and
        // this process's next git, under either spelling, makes its mirror again: what it knew of the place is no more.
        var other = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()) { Native = native });
        var written = await other.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(written.Succeeded, written.StandardError);

        File.WriteAllText(kept, "kept");
        var third = await client.RunAsync(turned, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(third.Succeeded, third.StandardError);
        Assert.False(File.Exists(kept), "the mirror another holder wrote was not made again");

        // A launch's record of this process's names the tree again under the other spelling: one pin, as it later named it.
        launching.Record([], [tree], [new GitWorkPin(tree, git, git, WritesGit: true, [], [tree])]);

        Assert.Equal(tree, Assert.Single(new GitWorkRecords(harness.FileSystem, new Launching(202, running), file).Pinned()).Tree);
    }

    /// <summary>
    /// Whether the work writes a pinned git directory is every launch's fact, of every process's: launches in three processes
    /// record what each seals and lets its work write in the one file every process reads. The first's pin is answered with
    /// its git directory mirrored as one the work writes while no live record seals it - the first's own launch recorded
    /// nothing yet - and sealed once that record seals it and none writes it; a submodule's met below the tree, its git
    /// directory in the sealed one, sealed with it, and mirrored while the second process's launch writes that git directory
    /// alone; the tree's mirrored while that launch writes the tree and the git directory within it - where mirrors are made,
    /// a verb that writes the records of worktrees refused there over the real git - and while the third's, run without the
    /// isolation and so writing every place, runs; sealed again once each process has ended, its record read no more and swept
    /// at the first's next record, which unites with what the first recorded before. A file that cannot be read seals nothing,
    /// and a launch cannot record into it - no change writes over what it may hold - refused whole; and where no live record
    /// names the git directory - the first's own gone with the file - it is the work's. Nor is a pin answered while it cannot be read.
    /// </summary>
    [Fact]
    public async Task AGitDirectory_IsSealedOnlyWhereEveryLiveLaunchOfEveryProcessSealsIt_TwoLaunchesInTwoProcesses()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var file = Path.Combine(temp.Path, "isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202, 303 };
        var first = new GitWorkRecords(harness.FileSystem, new Launching(101, running), file);
        var second = new GitWorkRecords(harness.FileSystem, new Launching(202, running), file);
        var third = new GitWorkRecords(harness.FileSystem, new Launching(303, running), file);
        var pins = new GitDirectoryPins(first);
        var work = Path.Combine(temp.Path, "work");
        var submodule = Path.Combine(tree, "s");
        var modules = Directory.CreateDirectory(Path.Combine(git, "modules", "s")).FullName;
        Directory.CreateDirectory(submodule);
        File.WriteAllText(Path.Combine(submodule, ".git"), "gitdir: ../.git/modules/s\n");
        pins.Pin(tree, git, git, written: [work]);
        third.Record([], [Path.Combine(temp.Path, "elsewhere")]);

        Assert.True(pins.Of(tree)!.GitMirrored);

        first.Record([Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(git))], [work]);

        Assert.Equal((false, false), (pins.Of(tree)!.GitMirrored, pins.Above(submodule, harness.FileSystem).Pin!.GitMirrored));

        second.Record([], [Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(modules))]);

        Assert.Equal((false, true), (pins.Of(tree)!.GitMirrored, pins.Above(submodule, harness.FileSystem).Pin!.GitMirrored));

        second.Record([], [Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(tree))]);

        Assert.True(pins.Of(tree)!.GitMirrored);
        Assert.True(pins.Above(tree, harness.FileSystem).Pin!.GitMirrored);

        // On every system: a repository whose git directory the work writes is met over its mirror everywhere.
        var output = Substitute.For<IHarnessOutput>();
        var client = new GitClient(harness.ProcessRunner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var said = $"'git worktree prune' is refused in '{tree}', in a repository whose git directory the work writes, which an isolated "
            + "agent works over: the tool mirrors no linked worktree of it, and the records of its linked worktrees are the work's, which "
            + "its mirror leaves out - so while the work of a dssharness command (pid 202), since ";

        var answered = await client.RunAsync(tree, ["worktree", "prune"], cancellationToken: token);

        Assert.Equal(128, answered.ExitCode);
        Assert.StartsWith(said, answered.StandardError, StringComparison.Ordinal);
        Assert.EndsWith("Z may write there, and no longer than it runs", answered.StandardError, StringComparison.Ordinal);
        output.Received(1).Warn("git", answered.StandardError);

        running.Remove(202);

        Assert.False(pins.Of(tree)!.GitMirrored);

        third.Record([], writes: null);

        Assert.True(pins.Of(tree)!.GitMirrored);

        running.Remove(303);
        first.Record([], [Path.Combine(temp.Path, "more")]);
        var records = JsonStateFile.Read<GitWorkRecordFile>(harness.FileSystem, file)!.Records;

        Assert.False(pins.Of(tree)!.GitMirrored);
        Assert.Equal((1, 101, "stamp-101"), (records.Count, records[0].ProcessId, records[0].ProcessStamp));
        Assert.Equal([Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(git))], records[0].Sealed.ToArray());
        Assert.Equal([work, Path.Combine(temp.Path, "more")], records[0].Writes!.ToArray());

        File.WriteAllText(file, "{");
        var unread = Assert.Throws<HarnessException>(() => first.Record([], [work]));

        Assert.Equal(MachineWideFile.Damaged(GitWorkRecords.Unread(file, unread.InnerException!), GitWorkRecords.Remove), unread.Message);
        var untold = Assert.Throws<HarnessException>(() => pins.Of(tree));
        Assert.Equal((HarnessExit.Refused, MachineWideFile.Damaged(GitWorkRecords.UnreadByAGit(file, untold.InnerException!), GitWorkRecords.Remove)), (untold.ExitCode, untold.Message));
        Assert.Equal("{", File.ReadAllText(file));

        File.Delete(file);

        Assert.True(pins.Of(tree)!.GitMirrored);
    }

    /// <summary>
    /// Whether the process of a record still runs is asked of the machine, through the process identity the tool reads: a
    /// second process - this test program, started as a child - records in the one file that its launch's work writes a
    /// git directory the first's launch seals, and stays; while it runs the git directory is the work's; once it has
    /// ended, its record is read no more and the git directory is sealed - its record still in the file until the first's
    /// next change sweeps it.
    /// </summary>
    [Fact]
    public async Task ARecordOfAProcessThatHasEnded_IsReadNoMore_AsTheMachineTellsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var git = Directory.CreateDirectory(temp.Combine("r", ".git")).FullName;
        var whole = Path.TrimEndingDirectorySeparator(harness.FileSystem.ResolveLinks(git));
        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var identity = new ProcessIdentity(new HostPlatform());
        var records = new GitWorkRecords(harness.FileSystem, identity, file);
        records.Record([whole], [temp.Combine("work")]);

        Assert.True(records.Seals(git));

        var start = TestHost.StartOf(TestHost.ChildRequest("record-git-work", file, whole));
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        using var child = System.Diagnostics.Process.Start(start)!;
        bool whileItRuns;
        string? said;

        try
        {
            said = await child.StandardOutput.ReadLineAsync(token);
            whileItRuns = records.Seals(git);
        }
        finally
        {
            // Its input ended however the test went, which is what ends it.
            child.StandardInput.Close();
            await child.WaitForExitAsync(token);
        }

        Assert.Equal($"recorded {child.Id}", said);
        Assert.False(whileItRuns);
        Assert.Equal(0, child.ExitCode);
        Assert.Equal([Environment.ProcessId, child.Id], JsonStateFile.Read<GitWorkRecordFile>(harness.FileSystem, file)!.Records.Select(record => record.ProcessId).ToArray());
        Assert.True(records.Seals(git));

        records.Record([whole], [temp.Combine("work")]);

        Assert.Equal([Environment.ProcessId], JsonStateFile.Read<GitWorkRecordFile>(harness.FileSystem, file)!.Records.Select(record => record.ProcessId).ToArray());
    }

    /// <summary>
    /// The child of <see cref="ARecordOfAProcessThatHasEnded_IsReadNoMore_AsTheMachineTellsIt"/>: records, in the file
    /// <c>arguments[0]</c>, that its launch's work writes <c>arguments[1]</c>, through the machine's own process identity, says
    /// so with its id, and ends once its input does.
    /// </summary>
    internal static int RecordGitWork(TextWriter output, string[] arguments)
    {
        new GitWorkRecords(new PhysicalFileSystem(FilePermissionsFactory.Create()), new ProcessIdentity(new HostPlatform()), arguments[0]).Record([], [arguments[1]]);
        output.Write($"recorded {Environment.ProcessId}\n");
        Console.OpenStandardInput().CopyTo(Stream.Null);

        return 0;
    }

    /// <summary>A process of the test's own, by its id, running while <paramref name="running"/> holds it, on this machine.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="running">The ids of the processes that run.</param>
    internal sealed class Launching(int id, HashSet<int> running) : IProcessIdentity
    {
        public int CurrentId => id;

        public string CurrentMachine => Environment.MachineName;

        public string CurrentSystem => CurrentMachine;

        public string? Current => Stamp(id);

        public bool IsAlive(int processId, string? stamp) => running.Contains(processId) && string.Equals(stamp, Stamp(processId), StringComparison.Ordinal);

        public string? StampOf(int processId) => running.Contains(processId) ? Stamp(processId) : null;

        public bool SeesInside(string system, int processId, out IReadOnlyList<int> ids)
        {
            ids = [];

            return false;
        }

        public bool IsSame(int processId, string stamp) => IsAlive(processId, stamp);

        private static string Stamp(int processId) => "stamp-" + processId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// <paramref name="inner"/>, but that where a path at or below <paramref name="untold"/> leads cannot be told - its walk
    /// raised as one through a place that moved while it was judged is - and that the links on the way of one at or below
    /// <paramref name="round"/> lead round to each other.
    /// </summary>
    /// <param name="inner">The file system asked of every other path.</param>
    /// <param name="untold">The place, whole, where nothing at or below leads can be told.</param>
    /// <param name="round">The place, whole, whose links lead round.</param>
    private sealed class Unresolved(IFileSystem inner, string untold, string round) : PassThroughFileSystem(inner)
    {
        /// <summary>What a walk to a path at or below the untold place raises.</summary>
        public const string Untold = "Where it leads cannot be told: a place on the way moved while it was judged.";

        public override string ResolveLinks(string path)
            => At(untold, path) ? throw new IOException(Untold) : At(round, path) ? throw new LinkCycleException(path, round) : base.ResolveLinks(path);

        private static bool At(string place, string path)
            => string.Equals(path, place, StringComparison.Ordinal) || path.StartsWith(place + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>A list of hidden places of the test's own type, which no collection expression ever makes: so a pin holding one holds a collection of another type than any a compiler gives.</summary>
    /// <param name="places">What it holds.</param>
    private sealed class Listed(IsolatedPath[] places) : IReadOnlyList<IsolatedPath>
    {
        public IsolatedPath this[int index] => places[index];

        public int Count => places.Length;

        public IEnumerator<IsolatedPath> GetEnumerator() => ((IEnumerable<IsolatedPath>)places).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// A file changed to one of the same size in the very moment the index was written is answered changed over the mirror as over the tree, over the real git: its time says nothing, so git
    /// reads it by content for its time is no earlier than the index's, which the mirror's copy of the index keeps. The times are set, and the change time, which no program sets, is left
    /// out by the repository's own setting.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AFileChangedInTheIndexsOwnMoment_IsAnsweredChangedOverTheMirror_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var file = Path.Combine(tree, "a.txt");
        var moment = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var before = File.ReadAllText(file);

        await harness.RunGitAsync(tree, ["config", "core.trustctime", "false"], token);
        File.SetLastWriteTimeUtc(file, moment);
        await harness.RunGitAsync(tree, ["update-index", "--refresh"], token);
        File.WriteAllText(file, new string('x', before.Length));
        File.SetLastWriteTimeUtc(file, moment);
        File.SetLastWriteTimeUtc(Path.Combine(git, "index"), moment);

        // The scene's own proof: git over the tree reads it by content, and does not where the index is younger.
        Assert.Equal([" M a.txt"], (await harness.RunGitAsync(tree, ["--no-optional-locks", "status", "--porcelain"], token)).OutputLines);
        File.SetLastWriteTimeUtc(Path.Combine(git, "index"), moment.AddMinutes(1));
        Assert.Empty((await harness.RunGitAsync(tree, ["--no-optional-locks", "status", "--porcelain"], token)).OutputLines);
        File.SetLastWriteTimeUtc(Path.Combine(git, "index"), moment);

        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var pinned = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        Assert.Equal([" M a.txt"], (await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token)).OutputLines);
        Assert.True(File.Exists(Path.Combine(git, GitMirrors.PlaceName, "index")), "the question read no copy of the index: the scene proves nothing");
    }

    /// <summary>
    /// A question over a mirror that leaves out a tracked entry - the work made it a pipe - never answers it gone, over the
    /// real git: the entry is marked in the mirror's copy of the index as one git leaves unexamined, so the status says
    /// nothing of it and a caller that stages from it stages no removal; what is left out is said once, by its path and why,
    /// the doubt the answer carries; the tree's own index is not touched; and once the mirror holds the entry again, the mark
    /// is taken off and the status answers what the work wrote there.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ATrackedEntryTheMirrorLeavesOut_IsNeverAnsweredGone_AndIsSaid_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        File.WriteAllText(Path.Combine(tree, "p.txt"), "p");
        await harness.RunGitAsync(tree, ["add", "-A"], token);
        await harness.RunGitAsync(tree, ["commit", "-q", "-m", "p"], token);
        File.Delete(Path.Combine(tree, "p.txt"));
        TestLinks.Fifo(Path.Combine(tree, "p.txt"));
        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        var answered = await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Empty(answered.OutputLines);
        Assert.Equal(["ls-files", "update-index", "update-index", "status"], runner.Verbs);

        var said = $"git's answers over the mirror of '{tree}' say nothing of what stands at the 1 entry(ies) the mirror leaves out: git "
            + "answers each as the tree's index holds it, never as gone, and one the index does not hold not at all - 'p.txt' (a pipe, "
            + "a socket or a device, which an open would wait on or that would act as it is opened)";
        output.Received(1).Warn("git", said);

        // Asked again, the same left out: neither marked nor said again.
        Assert.Empty((await pinned.RunAsync(tree, ["diff", "--name-status"], cancellationToken: token)).OutputLines);
        Assert.Equal(["ls-files", "update-index", "update-index", "status", "diff"], runner.Verbs);
        output.Received(1).Warn("git", said);

        // The tree's own index marks nothing.
        Assert.Equal(["H README.md", "H a.txt", "H p.txt"], (await harness.RunGitAsync(tree, ["ls-files", "-t"], token)).OutputLines);

        // The work makes it a file again: the mark is taken off, and the status answers what the work wrote.
        File.Delete(Path.Combine(tree, "p.txt"));
        File.WriteAllText(Path.Combine(tree, "p.txt"), "changed");

        Assert.Equal([" M p.txt"], (await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token)).OutputLines);
        Assert.Equal(["ls-files", "update-index", "update-index", "status", "diff", "ls-files", "update-index", "status"], runner.Verbs);
    }

    /// <summary>
    /// Where no open waits, as on Windows, a repository of its own below a pinned tree - whose configuration is the work's - is
    /// asked over a mirror of its git directory alone, over the real git: the tree itself git's work tree, the mirror's work
    /// tree holding nothing, not even a <c>.git</c>; its configuration the one the tool made of the keys that run nothing - a
    /// filter dropped, an include followed - so a question that reads a file the index cannot vouch for runs no program the
    /// work configured, where git over the repository itself runs it; the question reads the index of the mirror of the git
    /// directory, the repository's own, refreshing no copy; and a writer runs over the same mirror with its work tree mirrored
    /// too - git's work tree the mirror's, so no write of it follows what the work swapped into the tree - what it did carried
    /// back to the repository's own git directory and its tree, the identity from the made configuration, the configuration
    /// the tool made never.
    /// </summary>
    [Fact]
    public async Task ARepositoryOfItsOwn_WhereNoOpenWaits_IsAskedOverAMirrorOfItsGitDirectory_TheTreeItsWorkTree_OverTheRealGit()
    {
        Assert.SkipUnless(!HeldDirectory.SystemNative.WaitsOnOpens, "Where an open can wait the work tree is mirrored too: see ARepositoryOfItsOwn_BelowAPinnedTree_IsAskedOverAMirrorOfItsOwn_*.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var own = Path.Combine(tree, "trees", "a");
        Directory.CreateDirectory(own);
        await harness.InitializeGitRepositoryAsync(own, token);

        // The work's configuration: a filter that leaves a mark wherever git runs it, and an include from outside the tree.
        var marker = temp.Combine("marker").Replace('\\', '/');
        var included = temp.Combine("outside.inc");
        var configuration = Path.Combine(own, ".git", "config");
        var written = $"[core]\n\trepositoryformatversion = 0\n\tfilemode = false\n\tbare = false\n[include]\n\tpath = {included.Replace('\\', '/')}\n"
            + $"[filter \"x\"]\n\tclean = touch '{marker}' && cat\n[gc]\n\tauto = 0\n[maintenance]\n\tauto = false\n";
        File.WriteAllText(configuration, written);
        File.WriteAllText(included, "[user]\n\tname = Included\n\temail = included@test.invalid\n");
        File.WriteAllText(Path.Combine(own, ".gitattributes"), "* filter=x\n");
        Directory.CreateDirectory(Path.Combine(own, ".git", "remotes"));
        File.WriteAllText(Path.Combine(own, ".git", "remotes", "origin"), "URL: /elsewhere\n");

        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        var work = Path.Combine(NestedPlace(git, own), "tree");
        var mirroredGit = Path.Combine(NestedPlace(git, own), "git");

        // A file the index cannot vouch for, which a status reads through the filter git is configured with.
        File.SetLastWriteTimeUtc(Path.Combine(own, "README.md"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var answered = await pinned.RunAsync(own, ["status", "--porcelain"], cancellationToken: token);

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["?? .gitattributes"], answered.OutputLines);
        Assert.Equal(["status"], runner.Verbs);
        Assert.Equal((own, mirroredGit, own), runner.Asked[^1]);
        output.Received(1).Warn(
            "git",
            $"git's answers over the mirror of '{own}' say nothing of what stands at the 1 entry(ies) the mirror leaves out: git answers each as the "
            + $"tree's index holds it, never as gone, and one the index does not hold not at all - '.git/remotes/origin' (a "
            + "git directory's remote recorded the old way (in remotes or branches), which names a place, and git over the mirror is given none)");
        Assert.False(File.Exists(marker), "the question over the mirror ran the filter the work configured");
        Assert.Empty(Directory.EnumerateFileSystemEntries(work));
        Assert.Equal(
            "[core]\n\trepositoryformatversion = \"0\"\n[core]\n\tfilemode = \"false\"\n[core]\n\tbare = \"false\"\n[user]\n\tname = \"Included\"\n"
            + "[user]\n\temail = \"included@test.invalid\"\n",
            File.ReadAllText(Path.Combine(mirroredGit, "config")));

        // A writer: over the mirror too, and what it did carried back to the repository's own git directory - the configuration
        // the tool made never.
        File.WriteAllText(Path.Combine(own, "b.txt"), "b");
        var added = await pinned.RunAsync(own, ["add", "."], cancellationToken: token);
        Assert.True(added.Succeeded, added.StandardError);
        Assert.True((await pinned.RunAsync(own, ["commit", "-q", "-m", "c"], cancellationToken: token)).Succeeded);

        Assert.Equal(["status", "add", "commit"], runner.Verbs);
        Assert.Equal([(work, mirroredGit, work), (work, mirroredGit, work)], runner.Asked[1..]);
        Assert.Equal("b", File.ReadAllText(Path.Combine(own, "b.txt")));
        Assert.Equal(["c Included", "initial Harness Test"], (await harness.RunGitAsync(own, ["log", "--format=%s %an"], token)).OutputLines);
        Assert.Equal(written, File.ReadAllText(configuration));
        Assert.False(File.Exists(marker), "the writer over the mirror ran the filter the work configured");

        // The scene's own proof: git over the repository itself, a file's time moved, runs the filter the work configured.
        File.SetLastWriteTimeUtc(Path.Combine(own, "README.md"), new DateTime(2019, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await harness.RunGitAsync(own, ["status", "--porcelain"], token);
        Assert.True(File.Exists(marker), "git over the repository itself ran no filter: the scene proves nothing");
    }

    /// <summary>
    /// Where no open waits, as on Windows, one of git's linked worktrees the work writes - its git directories sealed, its
    /// work tree the work's to write - meets a git of the tool's that writes its tree over the mirror's work tree, as a
    /// repository of its own does, over the real git: git's work tree the mirror's, and its git directory the mirror of the
    /// worktree's own, so no write of it follows what the work swapped in; what it did carried back to the worktree's own
    /// index; a question reads the tree itself; and where no launch's work writes the tree, a writer meets it as it stands.
    /// </summary>
    [Fact]
    public async Task ALinkedWorktreeTheWorkWrites_WhereNoOpenWaits_MeetsAWriterOverTheMirrorsWorkTree_OverTheRealGit()
    {
        Assert.SkipUnless(!HeldDirectory.SystemNative.WaitsOnOpens, "Where an open can wait every git meets a pinned tree over its mirror: see ALinkedWorktreesPlace_IsHeldByItsOwnLock_*.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var main = await CommittedAsync(harness, temp, token);
        var linked = temp.Combine("linked");
        Assert.True((await harness.RunGitAsync(main, ["worktree", "add", "-q", "--detach", linked], token)).Succeeded);
        var common = Path.Combine(main, ".git");
        var own = Path.Combine(common, "worktrees", "linked");
        var pins = new GitDirectoryPins();
        pins.Pin(linked, own, common, written: [linked]);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var work = Path.Combine(own, GitMirrors.PlaceName, "tree");
        var mirroredGit = Path.Combine(own, GitMirrors.PlaceName, "git", "worktrees", "linked");
        File.WriteAllText(Path.Combine(linked, "b.txt"), "b");

        var asked = await pinned.RunAsync(linked, ["status", "--porcelain"], cancellationToken: token);
        var added = await pinned.RunAsync(linked, ["add", "b.txt"], cancellationToken: token);

        Assert.True(asked.Succeeded, asked.StandardError);
        Assert.Equal(["?? b.txt"], asked.OutputLines);
        Assert.True(added.Succeeded, added.StandardError);
        Assert.Equal(["status", "add"], runner.Verbs);
        Assert.Equal(linked, runner.Asked[0].Directory);
        Assert.Equal((work, mirroredGit, work), runner.Asked[1]);
        Assert.Equal(["A  b.txt"], (await harness.RunGitAsync(linked, ["status", "--porcelain"], token)).OutputLines);

        // Where no launch's work writes the tree, nothing the work did lies on git's way: a writer meets it as it stands.
        var sealedAlone = new GitDirectoryPins();
        sealedAlone.Pin(linked, own, common, written: []);
        var standing = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var asItStands = new GitClient(standing, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: sealedAlone, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        File.WriteAllText(Path.Combine(linked, "c.txt"), "c");

        var stood = await asItStands.RunAsync(linked, ["add", "c.txt"], cancellationToken: token);

        Assert.True(stood.Succeeded, stood.StandardError);
        Assert.Equal(["add"], standing.Verbs);
        Assert.Equal(linked, standing.Asked[0].Directory);
        Assert.Equal(["A  b.txt", "A  c.txt"], (await harness.RunGitAsync(linked, ["status", "--porcelain"], token)).OutputLines);
    }

    /// <summary>
    /// Where the work writes a submodule of a sealed repository alone - its work tree and its git directory, no place that holds the
    /// repository's own tree - no git of the tool's in that repository runs what the work wrote in the submodule's configuration, an
    /// fsmonitor, a filter's clean or a filter's process: not a status, a diff or a merge that moves the submodule, neither staging it
    /// nor staging its removal, not a commit of it, one with nothing staged, nor one of an index built whole, as a fold's is. One that
    /// moved is staged at its commit. The person's own status, asked first, runs all three: the scene bites.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASubmoduleTheWorkWrites_OfARepositoryItDoesNot_RunsNothingAsThatRepositoryIsStagedAndCommitted_OverTheRealGit(bool moved)
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        using var marks = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(library.Path, token);
        library.WriteFile("c.txt", "one\n");
        library.WriteFile("p.txt", "one\n");
        library.WriteFile(".gitattributes", "c.txt filter=c\np.txt filter=p\n");
        await harness.CommitAllAsync(library.Path, "library", token);
        var main = await CommittedAsync(harness, temp, token);
        await harness.AddSubmoduleAsync(main, library.Path, "lib", token);
        await harness.CommitAllAsync(main, "submodule", token);
        var git = Path.Combine(main, ".git");
        var lib = Path.Combine(main, "lib");
        var modules = Path.Combine(git, "modules", "lib");
        string[] texts = [Path.Combine(lib, "c.txt"), Path.Combine(lib, "p.txt")];

        async Task<string> AtAsync(string directory, string reference = "HEAD") => (await harness.RunGitAsync(directory, ["rev-parse", reference], token)).StandardOutput.Trim();

        // Another commit of the library, checked out where it moved, and a branch of the repository that records it.
        await harness.RunGitAsync(lib, ["config", "user.name", "Harness Test"], token);
        await harness.RunGitAsync(lib, ["config", "user.email", "harness@test.invalid"], token);
        var first = await AtAsync(lib);
        Array.ForEach(texts, text => File.WriteAllText(text, "two\n"));
        await harness.CommitAllAsync(lib, "moved", token);
        var second = await AtAsync(lib);
        await harness.RunGitAsync(main, ["branch", "recorded"], token);
        await harness.RunGitAsync(main, ["add", "lib"], token);
        var records = (await harness.RunGitAsync(main, ["commit-tree", (await harness.RunGitAsync(main, ["write-tree"], token)).StandardOutput.Trim(), "-p", "HEAD", "-m", "records"], token)).StandardOutput.Trim();
        await harness.RunGitAsync(main, ["branch", "-f", "recorded", records], token);
        await harness.RunGitAsync(main, ["reset", "-q"], token);

        if (!moved)
        {
            await harness.RunGitAsync(lib, ["checkout", "-q", first], token);
        }

        var at = moved ? second : first;

        // Changed at the same length, so only the content, through the filter, tells it changed.
        Array.ForEach(texts, text => File.WriteAllText(text, "six\n"));

        foreach (var (name, mark, then) in new[] { ("core.fsmonitor", "fsmonitor", ":"), ("filter.c.clean", "clean", "cat"), ("filter.p.process", "process", ":") })
        {
            await harness.RunGitAsync(main, ["config", "--file", Path.Combine(modules, "config"), name, $"touch '{marks.Combine(mark).Replace('\\', '/')}'; {then}"], token);
        }

        string[] Left() => [.. Directory.EnumerateFiles(marks.Path).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        _ = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["status", "--porcelain"], WorkingDirectory = main }, token);
        Assert.Equal(["clean", "fsmonitor", "process"], Left());
        Array.ForEach(Left(), mark => File.Delete(marks.Combine(mark)));

        using var outside = new TempDirectory();
        var message = outside.Combine("message.txt");
        File.WriteAllText(message, "subject\n");
        var pins = new GitDirectoryPins();
        pins.Pin(main, git, git, written: [lib, modules]);
        var pinned = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins, mirrors: new GitMirrors(harness.FileSystem, WindowsDouble.Disks()));
        var publisher = new GitPublisher(pinned, new DssHarness.Core.Ci.GhProcess(harness.ProcessRunner, harness.LocalVariables));

        async Task Asked(params string[] arguments)
        {
            var answered = await pinned.RunAsync(main, arguments, cancellationToken: token);
            Assert.True(answered.Succeeded, $"git {string.Join(' ', arguments)}: {answered.StandardError}");
            NothingRan($"git {string.Join(' ', arguments)}");
        }

        void NothingRan(string what) => Assert.True(Left() is [], $"{what} ran the submodule's {string.Join(", ", Left())}");

        Task<string> CommitAsync() => publisher.CommitAsync(main, message, signOff: false, null, null, token, hooksOff: true);
        async Task<string> RecordedAsync() => (await harness.RunGitAsync(main, ["ls-tree", "HEAD", "lib"], token)).StandardOutput.Trim();

        var before = await AtAsync(main);
        await Asked("status", "--porcelain");
        await Asked("diff", "--name-only");
        await Asked("diff", "HEAD");
        await publisher.StageAsync(main, ["lib"], [], null, token);
        NothingRan("staging the submodule");

        if (moved)
        {
            await CommitAsync();
            NothingRan("the commit of the submodule moved");
        }

        Assert.StartsWith("git did not commit: ", (await Assert.ThrowsAsync<HarnessException>(CommitAsync)).Message, StringComparison.Ordinal);
        NothingRan("a commit with nothing staged");
        Assert.Equal($"160000 commit {at}\tlib", await RecordedAsync());
        Assert.Equal(moved, before != await AtAsync(main));

        // An index built whole, as a fold's is, that records the submodule at its other commit.
        var other = moved ? first : second;
        await pinned.IndexExactlyAsync(main, ["a.txt", ".gitmodules"], new HashSet<string>(), token, new Dictionary<string, string> { ["lib"] = other });
        NothingRan("an index built whole");
        await CommitAsync();
        NothingRan("the commit of an index built whole");
        Assert.Equal($"160000 commit {other}\tlib", await RecordedAsync());

        // A merge that moves it, and its removal: staged while it stands on Windows, where git runs over the tree itself, and elsewhere
        // refused so, for the mirror git runs over leaves it out, and staged once it is gone.
        await harness.RunGitAsync(main, ["reset", "-q", before], token);
        await Asked("merge", "--quiet", "--no-ff", "-m", "merged", "recorded");
        Assert.Equal($"160000 commit {second}\tlib", await RecordedAsync());

        if (!OperatingSystem.IsWindows())
        {
            Assert.Contains("the mirror of the tree leaves out", (await Assert.ThrowsAsync<HarnessException>(() => publisher.StageAsync(main, [], ["lib"], null, token))).Message, StringComparison.Ordinal);
            NothingRan("the refused removal of the submodule");
            Directory.Delete(lib, recursive: true);
        }

        await publisher.StageAsync(main, [], ["lib"], null, token);
        NothingRan("staging the submodule's removal");
        await CommitAsync();
        NothingRan("the commit of the submodule's removal");
        Assert.Equal(string.Empty, await RecordedAsync());
    }

    /// <summary>
    /// A repository of its own below a pinned tree - as an orchestrator's agent's is below the main checkout - is asked over a
    /// mirror of its own, over the real git: in the place of the tree's mirror, its git directory mirrored there beside the
    /// mirror's work tree, whose own <c>.git</c> leads to it, never read as it stands. Its configuration is made by the tool of the keys that run nothing and name no place - an
    /// include followed, a filter dropped - so the refresh of the copy runs no program the work configured, where git over
    /// the repository itself runs it; a remote the git directory records the old way is left out and said, and is no path
    /// a writer is weighed against, so <c>add .</c> stages; a writer runs over that mirror too, and what it did is carried
    /// back to the repository's own git directory, the identity from the made configuration, the configuration the tool
    /// made never; and an include that is a pipe holds nothing: the configuration cannot be read as git reads it, so it is
    /// left out and said with the rest, in the order of their paths.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ARepositoryOfItsOwn_BelowAPinnedTree_IsAskedOverAMirrorOfItsOwn_ItsConfigurationMadeByTheTool_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var own = Path.Combine(tree, "trees", "a");
        Directory.CreateDirectory(own);
        await harness.InitializeGitRepositoryAsync(own, token);

        // The work's configuration: a filter that leaves a mark wherever git runs it, and an include from outside the tree.
        var marker = temp.Combine("marker");
        var included = temp.Combine("outside.inc");
        var configuration = Path.Combine(own, ".git", "config");
        var written = $"[core]\n\trepositoryformatversion = 0\n\tfilemode = true\n\tbare = false\n[include]\n\tpath = {included}\n"
            + $"[filter \"x\"]\n\tclean = touch {marker} && cat\n[gc]\n\tauto = 0\n[maintenance]\n\tauto = false\n";
        File.WriteAllText(configuration, written);
        File.WriteAllText(included, "[user]\n\tname = Included\n\temail = included@test.invalid\n");
        File.WriteAllText(Path.Combine(own, ".gitattributes"), "* filter=x\n");
        Directory.CreateDirectory(Path.Combine(own, ".git", "remotes"));
        File.WriteAllText(Path.Combine(own, ".git", "remotes", "origin"), "URL: /elsewhere\n");
        const string Remote = "'.git/remotes/origin' (a git directory's remote recorded the old way (in remotes or branches), which names a place, "
            + "and git over the mirror is given none)";

        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        var work = Path.Combine(NestedPlace(git, own), "tree");
        var mirroredGit = Path.Combine(NestedPlace(git, own), "git");

        var answered = await pinned.RunAsync(own, ["status", "--porcelain"], cancellationToken: token);

        // Its index copied and refreshed once - every file's change time moved by the links - and the filter never run; the
        // remote left out and said, though no path git marks; the configuration made of the keys taken alone, the include's
        // in its place.
        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal(["?? .gitattributes"], answered.OutputLines);
        Assert.Equal(["update-index", "status"], runner.Verbs);
        output.Received(1).Warn(
            "git",
            $"git's answers over the mirror of '{own}' say nothing of what stands at the 1 entry(ies) the mirror leaves out: git answers each as the "
            + $"tree's index holds it, never as gone, and one the index does not hold not at all - {Remote}");
        Assert.False(File.Exists(marker), "the refresh over the mirror ran the filter the work configured");
        Assert.Equal(mirroredGit, new FileInfo(Path.Combine(work, ".git")).LinkTarget);
        Assert.Equal(
            "[core]\n\trepositoryformatversion = \"0\"\n[core]\n\tfilemode = \"true\"\n[core]\n\tbare = \"false\"\n[user]\n\tname = \"Included\"\n"
            + "[user]\n\temail = \"included@test.invalid\"\n",
            File.ReadAllText(Path.Combine(mirroredGit, "config")));

        // A writer: over the mirror too, and what it did carried back to the repository's own git directory - the configuration
        // the tool made never.
        File.WriteAllText(Path.Combine(own, "b.txt"), "b");
        var added = await pinned.RunAsync(own, ["add", "."], cancellationToken: token);
        Assert.True(added.Succeeded, added.StandardError);
        Assert.True((await pinned.RunAsync(own, ["commit", "-q", "-m", "c"], cancellationToken: token)).Succeeded);

        Assert.Equal(["update-index", "status", "add", "commit"], runner.Verbs);
        Assert.Equal(["c Included", "initial Harness Test"], (await harness.RunGitAsync(own, ["log", "--format=%s %an"], token)).OutputLines);
        Assert.Equal(written, File.ReadAllText(configuration));
        Assert.False(File.Exists(marker), "the writer over the mirror ran the filter the work configured");

        // The scene's own proof: git over the repository itself, a file's time moved, runs the filter the work configured.
        File.SetLastWriteTimeUtc(Path.Combine(own, "README.md"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await harness.RunGitAsync(own, ["status", "--porcelain"], token);
        Assert.True(File.Exists(marker), "git over the repository itself ran no filter: the scene proves nothing");
        File.Delete(marker);

        // An include that is a pipe: told by what opens nothing of it, never opened by the tool or by git - the configuration
        // left out, said once, and the question answered over no configuration at all.
        File.Delete(included);
        var witness = TestLinks.Witnessed(included);
        GitCommandResult piped;
        int opened;

        // Witnessed: a reader that opens the include is let through and counted, never held, and no wait is on a time.
        try
        {
            piped = await pinned.RunAsync(own, ["status", "--porcelain"], cancellationToken: token);
        }
        finally
        {
            opened = witness.Release();
        }

        Assert.Equal(0, opened);
        Assert.True(piped.Succeeded, piped.StandardError);
        Assert.Empty(piped.OutputLines);
        // Nothing in a git directory is a path git marks: no listing of the copy for it.
        Assert.Equal(["update-index", "status", "add", "commit", "update-index", "status"], runner.Verbs);
        Assert.False(File.Exists(marker));
        Assert.False(File.Exists(Path.Combine(mirroredGit, "config")));
        output.Received(1).Warn(
            "git",
            $"git's answers over the mirror of '{own}' say nothing of what stands at the 2 entry(ies) the mirror leaves out: git answers each as the "
            + "tree's index holds it, never as gone, and one the index does not hold not at all - '.git/config' (a git directory's configuration the "
            + $"tool could not read as git does: '{included}' is a pipe, which is no file to read), {Remote}");
    }

    /// <summary>
    /// A submodule of a repository whose git directory the work writes - as an agent's own is - is asked, moved to another
    /// commit and asked again over a mirror of its own, on every system, and so is one inside it: its answers its own, its
    /// files brought to the commit, and nothing a program could have written into its configuration run, which git over the
    /// submodule itself runs. It holds none of the objects: each is read of the main checkout's submodule of the same name,
    /// as it stands or, where the work may write that too, over a mirror.
    /// </summary>
    /// <param name="mainWritten">Whether a live launch's work writes the main checkout, whose submodules lend theirs their objects.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASubmoduleOfARepositoryTheWorkWrites_IsAskedAndMoved_OverAMirrorOfItsOwn_AsOneInsideIt_OverTheRealGit(bool mainWritten)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        // deep in lib in the main checkout, each with two commits, the later one checked out; and a tree of its own of the same.
        var deep = await TwiceCommittedAsync(harness, temp, "deep", null, token);
        var lib = await TwiceCommittedAsync(harness, temp, "lib", deep, token);
        var main = await TwiceCommittedAsync(harness, temp, "main", lib, token);
        var tree = temp.Combine("tree");
        await harness.RunGitAsync(temp.Path, ["clone", "-q", main, tree], token);

        foreach (var one in new[] { main, tree })
        {
            await harness.RunGitAsync(one, ["-c", "protocol.file.allow=always", "submodule", "update", "-q", "--init", "--recursive"], token);
        }

        var git = Path.Combine(tree, ".git");

        // Each borrows every object of the main checkout's of the same name, and holds none.
        foreach (var name in new[] { Path.Combine("modules", "lib"), Path.Combine("modules", "lib", "modules", "deep") })
        {
            var objects = Path.Combine(git, name, "objects");
            harness.FileSystem.DeleteDirectory(objects);
            Directory.CreateDirectory(Path.Combine(objects, "info"));
            File.WriteAllText(Path.Combine(objects, "info", "alternates"), Path.Combine(main, ".git", name, "objects") + "\n");
        }

        var pins = new GitDirectoryPins();
        pins.Pin(main, Path.Combine(main, ".git"), Path.Combine(main, ".git"), written: mainWritten ? [main] : [tree], writesGitDirectory: mainWritten);
        pins.Pin(tree, git, git, written: [tree], writesGitDirectory: true);
        var pinned = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        foreach (var (at, modules) in new[] { (Path.Combine(tree, "lib"), Path.Combine(git, "modules", "lib")), (Path.Combine(tree, "lib", "deep"), Path.Combine(git, "modules", "lib", "modules", "deep")) })
        {
            // What a program could write where no launch sealed it: a filter that leaves a mark wherever git runs it, as it
            // does for a file changed to one of the same size.
            var marker = temp.Combine("marker").Replace('\\', '/');
            await harness.RunGitAsync(at, ["config", "filter.x.clean", $"touch '{marker}' && cat"], token);
            Directory.CreateDirectory(Path.Combine(modules, "info"));
            File.WriteAllText(Path.Combine(modules, "info", "attributes"), "a.txt filter=x\n");
            File.WriteAllText(Path.Combine(at, "a.txt"), "3\n");

            var status = await pinned.RunAsync(at, ["status", "--porcelain", "--ignore-submodules=all"], cancellationToken: token);
            Assert.True(status.Succeeded, status.StandardError);
            Assert.Equal([" M a.txt"], status.OutputLines);

            var moved = await pinned.RunAsync(at, ["checkout", "--quiet", "--force", "--detach", "HEAD~1"], cancellationToken: token);
            Assert.True(moved.Succeeded, moved.StandardError);
            Assert.Equal("1", File.ReadAllText(Path.Combine(at, "a.txt")).Trim());
            Assert.Equal(["first"], (await pinned.RunAsync(at, ["log", "-1", "--format=%s"], cancellationToken: token)).OutputLines);
            Assert.NotNull(await pinned.ResolveCommitAsync(at, "HEAD", token));

            // Asked of its git directory alone, as a deletion asks what is nowhere else: over its mirror too, and what the main
            // checkout's reaches is somewhere.
            Assert.Equal((false, true), (pins.Seals(modules), pins.Mirrors(modules, harness.FileSystem)));
            Assert.Equal(2, await pinned.CountRepositoryCommitsAsync(modules, ["HEAD"], token));
            Assert.Equal(0, await pinned.CountRepositoryCommitsAsync(modules, ["HEAD", "--not", "--tags"], token, await RefCommits.OfRepositoryAsync(pinned, Path.Combine(main, Path.GetRelativePath(tree, modules)), token)));
            Assert.False(File.Exists(marker), $"a git of the tool's in '{at}' ran the filter its configuration names");

            // The scene's own proof: git over the submodule itself runs it.
            File.WriteAllText(Path.Combine(at, "a.txt"), "4\n");
            await harness.RunGitAsync(at, ["status", "--porcelain"], token);
            Assert.True(File.Exists(marker), "git over the submodule itself ran no filter: the scene proves nothing");
            File.Delete(marker);

            // No ref of its own says another repository holds its commits: the main checkout's alone does.
            await harness.RunGitAsync(at, ["remote", "remove", "origin"], token);
        }

        // The deletion's own look finds nothing in the tree or its submodules that the main checkout does not hold.
        await harness.RunGitAsync(tree, ["remote", "remove", "origin"], token);
        harness.FileSystem.DeleteDirectory(Path.Combine(git, "objects"));
        Directory.CreateDirectory(Path.Combine(git, "objects", "info"));
        File.WriteAllText(Path.Combine(git, "objects", "info", "alternates"), Path.Combine(main, ".git", "objects") + "\n");
        var found = await new WorktreeInspector(pinned, harness.FileSystem, harness.Platform, harness.Output)
            .FindAsync(main, tree, new WorktreeIdentity(WorktreeMembership.AgentRepository, git), [], token);
        Assert.Equal(0, found.Commits);
        Assert.Empty(found.Submodules);
    }

    /// <summary>
    /// A submodule's submodule, once a launch wrote the first one's git directory in the main checkout - as a commit made there does - is
    /// asked of its repository as any other: over a mirror, and never refused for the name the tool itself gives it. So is one a launch sealed, as it stands.
    /// A linked worktree of the main checkout's pinned beside them, whose record has a longer path than the submodule's git directory, does not judge it.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ARepositoryInsideAPinnedSubmodulesOwn_IsAskedOf_WhateverWroteThatSubmodules(bool written, bool beside)
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var deep = await TwiceCommittedAsync(harness, temp, "deep", null, token);
        var lib = await TwiceCommittedAsync(harness, temp, "lib", deep, token);
        var main = await TwiceCommittedAsync(harness, temp, "main", lib, token);
        await harness.RunGitAsync(main, ["-c", "protocol.file.allow=always", "submodule", "update", "-q", "--init", "--recursive"], token);
        var (git, libs) = (Path.Combine(main, ".git"), Path.Combine(main, ".git", "modules", "lib"));
        var (holds, commit) = (Path.Combine(libs, "modules", "deep"), (await harness.GitClient.RunAsync(Path.Combine(main, "lib", "deep"), ["rev-parse", "HEAD"], cancellationToken: token)).OutputLines[0]);
        var pins = new GitDirectoryPins();
        pins.Pin(main, git, git, written: [temp.Combine("tree")]);
        pins.Pin(Path.Combine(main, "lib"), libs, libs, written: written ? [libs] : [temp.Combine("tree")], writesGitDirectory: written);
        var pinned = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        if (beside)
        {
            pins.Pin(temp.Combine("tree"), Path.Combine(git, "worktrees", "a-worktree-whose-name-is-longer-than-the-submodules"), git, written: [temp.Combine("tree")]);
        }

        var asked = await pinned.RunInRepositoryAsync(holds, ["rev-parse", "--is-shallow-repository", $"{commit}^{{commit}}"], token);

        Assert.True(asked.Succeeded, asked.FailureSentence);
        Assert.Equal(["false", commit], asked.OutputLines);
        Assert.Equal((!written, written), (pins.Seals(holds), pins.Mirrors(holds, harness.FileSystem)));
        Assert.Equal((true, false), (pins.Seals(libs), pins.Mirrors(libs, harness.FileSystem)));
    }

    /// <summary>
    /// A submodule in a repository of its own so far down the user's folder that the mirror of what it borrows stands at 258 characters, and that mirror's git directory at 220, is asked what changed
    /// there, on Windows too, where git follows no store named by 260 or more and takes no git directory named by more than 220, whatever <c>core.longpaths</c> says. Red on Windows where the two names made of a
    /// place in that path are digests whole: 64 characters longer, git ended saying that the git directory is too big, or that the store's path could not be normalized and HEAD was bad.
    /// </summary>
    [Fact]
    public async Task ASubmoduleFarDownTheUsersFolder_IsAskedOverAMirrorGitCanFollow()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var lib = await TwiceCommittedAsync(harness, temp, "lib", null, token);
        var main = await TwiceCommittedAsync(harness, temp, "main", lib, token);
        var inTree = Path.Combine(".git", GitMirrors.PlaceName, "below", new string('0', 32), "borrowed", new string('0', 32));
        var tree = temp.Combine(new string('d', 258 - inTree.Length - 2 - temp.Path.Length));
        await harness.RunGitAsync(temp.Path, ["clone", "-q", main, tree], token);

        foreach (var one in new[] { main, tree })
        {
            await harness.RunGitAsync(one, ["-c", "protocol.file.allow=always", "submodule", "update", "-q", "--init"], token);
        }

        var git = Path.Combine(tree, ".git");
        var objects = Path.Combine(git, "modules", "lib", "objects");
        var lent = Path.Combine(main, ".git", "modules", "lib", "objects");
        harness.FileSystem.DeleteDirectory(objects);
        Directory.CreateDirectory(Path.Combine(objects, "info"));
        File.WriteAllText(Path.Combine(objects, "info", "alternates"), lent + "\n");
        File.WriteAllText(Path.Combine(tree, "lib", "a.txt"), "3\n");

        var pins = new GitDirectoryPins();
        pins.Pin(main, Path.Combine(main, ".git"), Path.Combine(main, ".git"), written: [main], writesGitDirectory: true);
        pins.Pin(tree, git, git, written: [tree], writesGitDirectory: true);
        var pinned = new GitClient(harness.ProcessRunner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
        var status = await pinned.RunAsync(Path.Combine(tree, "lib"), ["status", "--porcelain"], cancellationToken: token);

        Assert.True(status.Succeeded, status.StandardError);
        Assert.Equal([" M a.txt"], status.OutputLines);

        var borrowed = Assert.Single(Directory.GetDirectories(Path.Combine(tree, ".git", GitMirrors.PlaceName, "below", HeldDirectory.ShortKeyOf(Path.Combine(tree, "lib")), "borrowed")));
        Assert.Equal((258, HeldDirectory.ShortKeyOf(lent)), (borrowed.Length, Path.GetFileName(borrowed)));
    }

    /// <summary>A repository named <paramref name="name"/> with <c>a.txt</c> committed twice, "1" then "2", and <paramref name="submodule"/> in it from its first commit where one is given.</summary>
    private static async Task<string> TwiceCommittedAsync(HarnessFactory harness, TempDirectory temp, string name, string? submodule, CancellationToken token)
    {
        var at = Directory.CreateDirectory(temp.Combine(name)).FullName;
        await harness.InitializeGitRepositoryAsync(at, token);

        if (submodule is not null)
        {
            await harness.AddSubmoduleAsync(at, submodule, Path.GetFileName(submodule), token);
        }

        foreach (var (text, said) in new[] { ("1\n", "first"), ("2\n", "second") })
        {
            File.WriteAllText(Path.Combine(at, "a.txt"), text);
            await harness.RunGitAsync(at, ["add", "a.txt"], token);
            await harness.RunGitAsync(at, ["commit", "-q", "-m", said], token);
        }

        return at;
    }

    /// <summary>
    /// The files the isolation itself puts in a git directory the work writes - an empty <c>config.worktree</c>, a <c>commondir</c> that names its own
    /// directory - are left out of the mirror and no news to anyone, asked or written; what a person or an agent put in the same names is said, though it was
    /// written in the file already there, which changes nothing the directory shows. Red where the names alone are judged, and where what the last sync
    /// knew is.
    /// </summary>
    [Fact]
    public async Task WhatTheIsolationPutInAGitDirectory_IsNoNews_AndWhatAnotherPutThereIsSaid_OverTheRealGit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var (common, configured) = (Path.Combine(git, AgentIsolation.CommonDirectoryFile), Path.Combine(git, "config.worktree"));
        File.WriteAllText(common, AgentIsolation.ItsOwnDirectory);
        File.WriteAllText(configured, string.Empty);
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git, written: [tree], writesGitDirectory: true);
        var said = new List<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(told => told.Warn("git", Arg.Any<string>())).Do(call => said.Add(call.ArgAt<string>(1)));
        var pinned = new GitClient(harness.ProcessRunner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        async Task AskAndWriteAsync()
        {
            var asked = await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);
            Assert.True(asked.Succeeded, asked.StandardError);
            var wrote = await pinned.RunAsync(tree, ["commit", "-q", "--allow-empty", "-m", "x"], cancellationToken: token);
            Assert.True(wrote.Succeeded, wrote.StandardError);
        }

        await AskAndWriteAsync();

        Assert.Empty(said);

        File.WriteAllText(configured, "[core]\n\tfsmonitor = run-me\n");
        await AskAndWriteAsync();

        Assert.Equal(2, said.Count);
        Assert.All(said, line => Assert.Contains("'.git/config.worktree' (", line, StringComparison.Ordinal));
        Assert.All(said, line => Assert.DoesNotContain("'.git/commondir'", line, StringComparison.Ordinal));

        File.WriteAllText(common, "elsewhere");
        await AskAndWriteAsync();

        Assert.Equal(4, said.Count);
        Assert.All(said[2..], line => Assert.Contains("'.git/commondir' (", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// A verb that opens no name of the work tree of its own and may write the git directory runs over the mirror as a writer
    /// does: in the pinned tree, the mirror of its git directory given, whose configuration is the person's, kept whole, and
    /// git given every transport the person's configuration allows; in a repository of its own below it - whose git directory
    /// the work writes - over that repository's mirror, the mirror's git directory and index given, the configuration the
    /// tool made there, its remote carried and the work's ssh command not, and git given the transports it counts safe
    /// alone; a listing of its worktrees runs over the mirror while it records none, and is refused, said, and runs nowhere
    /// once it does, as the mirror leaves those records out - and any other verb of worktrees always; and where a
    /// <c>.git</c> the tool neither made nor pinned stands between, it is refused as a question is.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ATreelessVerb_RunsOverTheMirrorAsAWriter_AndWhereNoGitOfTheToolsRuns_IsRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var own = Path.Combine(tree, "own");
        Directory.CreateDirectory(Path.Combine(own, ".git"));
        File.WriteAllText(Path.Combine(own, ".git", "config"), "[core]\n\tsshCommand = run-me\n[remote \"origin\"]\n\turl = https://example.invalid/r\n");
        Directory.CreateDirectory(Path.Combine(tree, "elsewhere"));
        File.WriteAllText(Path.Combine(tree, "elsewhere", ".git"), $"gitdir: {temp.Combine("other")}\n");
        var output = Substitute.For<IHarnessOutput>();
        var (git, requests) = Scripted(pins, output, answer: RemotesAnswered(ConfigListed(("remote.origin.url", "https://example.invalid/r"))));
        var token = TestContext.Current.CancellationToken;

        await git.RunAsync(tree, ["fetch", "origin"], cancellationToken: token);
        await git.RunAsync(own, ["fetch", "origin"], cancellationToken: token);

        var ownWork = Path.Combine(NestedPlace(gitDirectory, own), "tree");
        var ownGit = Path.Combine(NestedPlace(gitDirectory, own), "git");
        Assert.Equal(["config", "remote", "config", "remote", "fetch", "config", "remote", "config", "remote", "fetch"], Verbs(requests));

        // What each reaches asked again over the mirror, as the git that reaches it is given it.
        foreach (var at in new[] { 2, 3, 4 })
        {
            Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree"), requests[at].WorkingDirectory);
            Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "git"), requests[at].Environment!["GIT_DIR"]);
        }

        Assert.False(requests[4].Environment!.ContainsKey(GitOwnSettings.ProtocolsVariable));
        Assert.Equal(ownWork, requests[9].WorkingDirectory);
        Assert.Equal(ownGit, requests[9].Environment!["GIT_DIR"]);
        Assert.Equal(ownGit, requests[9].Environment!["GIT_COMMON_DIR"]);
        Assert.Equal(Path.Combine(ownGit, "index"), requests[9].Environment!["GIT_INDEX_FILE"]);
        Assert.Equal("http:https:ssh:git", requests[9].Environment![GitOwnSettings.ProtocolsVariable]);
        Assert.Equal("[remote \"origin\"]\n\turl = \"https://example.invalid/r\"\n", File.ReadAllText(Path.Combine(ownGit, "config")));

        requests.Clear();
        await git.RunAsync(own, ["worktree", "list", "--porcelain"], cancellationToken: token);

        Assert.Equal(["worktree"], Verbs(requests));
        Assert.Equal(ownWork, requests[0].WorkingDirectory);

        // An empty worktrees/, which the isolation makes to seal it, records none.
        requests.Clear();
        Directory.CreateDirectory(Path.Combine(own, ".git", "worktrees"));
        await git.RunAsync(own, ["worktree", "list", "--porcelain"], cancellationToken: token);

        Assert.Equal(["worktree"], Verbs(requests));
        Assert.Equal(ownWork, requests[0].WorkingDirectory);

        requests.Clear();
        const string NoWorktree = "in a repository whose git directory the work writes, which an isolated agent works over: the tool mirrors no "
            + "linked worktree of it, and the records of its linked worktrees are the work's, which its mirror leaves out";

        // A worktree made while it records none, then a listing once it records one.
        foreach (var (directory, arguments, records, said) in new (string, string[], bool, string)[]
        {
            (own, ["worktree", "add", "x"], false, $"'git worktree add x' is refused in '{own}', {NoWorktree}"),
            (own, ["worktree", "list"], true, $"'git worktree list' is refused in '{own}', {NoWorktree}"),
            (Path.Combine(tree, "elsewhere"), ["fetch"], true, $"a .git stands at '{Path.Combine(tree, "elsewhere")}' that the tool neither made nor pinned (a "
                + $".git file that names '{temp.Combine("other")}', no submodule's or linked worktree's git directory of the tree's): it is the work's, and no "
                + "git of the tool's runs where it leads"),
        })
        {
            if (records)
            {
                Directory.CreateDirectory(Path.Combine(own, ".git", "worktrees", "w"));
            }

            var answered = await git.RunAsync(directory, arguments, cancellationToken: token);

            Assert.Equal(128, answered.ExitCode);
            Assert.Equal(said, answered.StandardError);
            output.Received(1).Warn("git", said);
        }

        Assert.Empty(requests);
    }

    /// <summary>
    /// In a repository of its own below a pinned tree, over the real git, the verbs that open no name of the work tree - a
    /// listing of the remotes, an address, the remote a branch tracks, a reading of the configuration and of a credential, a
    /// fetch, the repository's own places - run over its mirror: the remotes found as the work configured them, as data, an
    /// address as written and never as a rewrite of the work's makes it; no ssh command and no credential helper of the
    /// work's run, where git over the repository itself runs the helper; a remote whose address runs a command, and a
    /// conditional include, not carried and said once; no transport but the safe ones, so a fetch from a path in the tree
    /// is refused by git, and one from a place the work writes named whole by the tool, said, before the fetch starts - git
    /// asked first what it reaches (<see cref="GitMirrors.Naming"/>, <see cref="GitRemotes"/>); and every answer naming the
    /// repository, never its mirror.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ARepositoryOfItsOwn_NetworkAndConfigurationVerbs_RunOverItsMirror_TheRemotesFound_NoProgramOfTheWorksRun_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var own = Path.Combine(tree, "trees", "a");
        Directory.CreateDirectory(own);
        await harness.InitializeGitRepositoryAsync(own, token);

        // The work's configuration: an ssh command and a credential helper that leave a mark wherever git runs them, a rewrite
        // of the remote's address, a remote whose address runs a command, and a conditional include.
        var marker = temp.Combine("marker");
        File.WriteAllText(
            Path.Combine(own, ".git", "config"),
            "[core]\n\trepositoryformatversion = 0\n\tfilemode = true\n\tbare = false\n"
            + $"\tsshCommand = touch {marker}\n[credential]\n\thelper = \"!f() {{ touch '{marker}'; }}; f\"\n"
            + "[url \"https://rewritten.invalid/\"]\n\tinsteadOf = https://example.invalid/\n"
            + "[remote \"origin\"]\n\turl = https://example.invalid/r.git\n\tfetch = +refs/heads/*:refs/remotes/origin/*\n"
            + "[remote \"evil\"]\n\turl = ext::sh -c run-me\n[branch \"main\"]\n\tremote = origin\n\tmerge = refs/heads/main\n"
            + "[includeIf \"gitdir:/nowhere/\"]\n\tpath = x.inc\n");

        var git = Path.Combine(tree, ".git");
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        Assert.Equal(["origin"], (await pinned.RunAsync(own, ["remote"], cancellationToken: token)).OutputLines);
        Assert.Equal(["https://example.invalid/r.git"], (await pinned.RunAsync(own, ["remote", "get-url", "origin"], cancellationToken: token)).OutputLines);
        Assert.Equal("origin", (await pinned.RemotesAsync(own, token)).Tracked["main"]);
        Assert.Equal(1, (await pinned.RunAsync(own, ["config", "--local", "--get", "core.sshCommand"], cancellationToken: token)).ExitCode);
        await pinned.CredentialAsync(own, "https://example.invalid/r.git", token);
        Assert.False(File.Exists(marker), "a credential helper the work configured ran over the mirror");
        Assert.Equal([own], (await pinned.RunAsync(own, ["rev-parse", "--show-toplevel"], cancellationToken: token)).OutputLines);
        Assert.Equal([Path.Combine(own, ".git")], (await pinned.RunAsync(own, ["rev-parse", "--absolute-git-dir"], cancellationToken: token)).OutputLines);

        var unnamed = await pinned.RunAsync(own, ["fetch", tree], cancellationToken: token);
        var said = $"'git fetch {tree}' is refused in '{own}', a tree an isolated agent works over: {Opened($"it names '{tree}'")}";

        Assert.Equal(128, unnamed.ExitCode);
        Assert.Equal(said, unnamed.StandardError);
        output.Received(1).Warn("git", said);

        var fetched = await pinned.RunAsync(own, ["fetch", "."], cancellationToken: token);

        Assert.False(fetched.Succeeded);
        Assert.Contains("transport 'file' not allowed", fetched.StandardError, StringComparison.Ordinal);
        Assert.Equal(["remote", "remote", "config", "config", "credential", "rev-parse", "rev-parse", "config", "remote", "config", "remote", "config", "remote", "fetch"], runner.Verbs);
        output.Received(1).Warn(
            "git",
            $"git over the mirror of '{own}' reads the configuration the tool made of each git directory there, which runs no program the work "
            + "configured, and leaves out what a reader of the repository would miss - '.git/config': remote 'evil' (url 'ext::sh -c run-me': its "
            + "transport 'ext' is none of the 4 git counts safe (http, https, ssh, git): it runs the command the address names); "
            + "includeIf.gitdir:/nowhere/.path 'x.inc' (a conditional include, which the tool follows none of)");

        // The scene's own proof: git over the repository itself answers the rewritten address, and runs the work's helper.
        Assert.Equal(["https://rewritten.invalid/r.git"], (await harness.RunGitAsync(own, ["remote", "get-url", "origin"], token)).OutputLines);
        await harness.GitClient.CredentialAsync(own, "https://example.invalid/r.git", token);
        Assert.True(File.Exists(marker), "git over the repository itself ran no credential helper: the scene proves nothing");
    }

    /// <summary>
    /// An answer over a mirror names the tree and its git directories, never the mirror: each mention of the mirror's work
    /// tree or of the mirror of a git directory, by either spelling, that ends there or goes on below it, as what it stands
    /// for - the longest spelling first, so a linked worktree's record in the mirror of the common directory is its own git
    /// directory, and a longer spelling holding a shorter one is taken whole - and no name that merely starts or ends the
    /// same; a spelling given twice taken once; in an answer read one byte a character, each spelling as its bytes read so.
    /// </summary>
    [Fact]
    public void AnAnswerOverAMirror_NamesTheTreeAndItsGitDirectories_NeverTheMirror()
    {
        var answered = new GitAnswered(
        [
            new("/g/m/tree", "/w/t"), new("/real/g/m/tree", "/w/t"), new("/g/m/tree", "/w/t"),
            new("/g/m/git", "/r/.git"), new("/g/m/git/worktrees/t", "/r/.git/worktrees/t"),
        ]);

        Assert.Equal(
            "top /w/t\n/w/t/.git\n/g/m/trees\n/x/g/m/tree\n'/w/t'\n/r/.git/worktrees/t\n/r/.git\n/r/.git/objects\n/g/m/gits\n",
            answered.Of("top /g/m/tree\n/real/g/m/tree/.git\n/g/m/trees\n/x/g/m/tree\n'/g/m/tree'\n/g/m/git/worktrees/t\n/g/m/git\n/g/m/git/objects\n/g/m/gits\n", null));
        Assert.Equal(
            Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("/w/\u00e9/x")),
            new GitAnswered([new("/g/\u00e9", "/w/\u00e9")]).Of(Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("/g/\u00e9/x")), Encoding.Latin1));
    }

    /// <summary>
    /// An answer over a mirror names what the mirror stands for in git's own spelling too: where the system's separator is no
    /// slash, git prints an alternate and a git directory with slashes, and each such mention of a mirror - the mirror of an
    /// object directory a made alternates names, here - is the directory it stands for, spelt as git spells it; a name that
    /// merely starts the same is left.
    /// </summary>
    [Fact]
    public void AnAnswerOverAMirror_SpeltAsGitSpellsAPath_NamesWhatTheMirrorStandsFor()
    {
        var separator = Path.DirectorySeparatorChar;
        var mirror = $"{separator}g{separator}m{separator}borrowed{separator}AB";
        var objects = $"{separator}r{separator}.git{separator}objects";
        var answered = new GitAnswered([new(mirror, objects)]);

        Assert.Equal(
            "alternate: /r/.git/objects\nalternate: /g/m/borrowed/ABC\n",
            answered.Of("alternate: /g/m/borrowed/AB\nalternate: /g/m/borrowed/ABC\n", null));
    }

    /// <summary>
    /// No git of the tool's opens a name of a pinned tree's git directory, over the real git: a pipe the work put where git
    /// reads - a branch's ref, the packed refs, <c>ORIG_HEAD</c> - is left out of the mirror of the git directory and said,
    /// and a question, a reading of the git directory alone and a commit, each over the mirror, answer without opening it -
    /// told by a witness of each pipe (<see cref="TestLinks.Witness"/>), which lets any reader that opens it through at once
    /// and counts it, released by the test's own open, which waits on nothing: no wait of the test is on a time, and none can
    /// last for ever. The commit lands in the git directory by git's own lock protocol, the work tree's new file with it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task APipeAtANameOfTheGitDirectory_IsOpenedByNoGitOfTheTools_AndACommitLandsByItsLocks_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        await harness.RunGitAsync(tree, ["branch", "other"], token);
        var branch = Assert.Single((await harness.RunGitAsync(tree, ["symbolic-ref", "--short", "HEAD"], token)).OutputLines);
        var head = Assert.Single((await harness.RunGitAsync(tree, ["rev-parse", "HEAD"], token)).OutputLines);
        var git = Path.Combine(tree, ".git");
        File.Delete(Path.Combine(git, "refs", "heads", "other"));
        TestLinks.Witness[] witnesses = [.. new[] { "refs/heads/other", "packed-refs", "ORIG_HEAD" }.Select(name => TestLinks.Witnessed(Path.Combine(git, name)))];
        var pins = new GitDirectoryPins();
        pins.Pin(tree, git, git);
        var output = Substitute.For<IHarnessOutput>();
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        GitCommandResult status, parsed, listed, added, committed, last, now;
        int[] opened;

        try
        {
            status = await pinned.RunAsync(tree, ["status", "--porcelain"], cancellationToken: token);
            parsed = await pinned.RunAsync(tree, ["rev-parse", "HEAD"], cancellationToken: token);
            listed = await pinned.RunAsync(tree, ["for-each-ref", "--format=%(refname)"], cancellationToken: token);
            File.WriteAllText(Path.Combine(tree, "b.txt"), "b");
            added = await pinned.RunAsync(tree, ["add", "b.txt"], cancellationToken: token);
            committed = await pinned.RunAsync(tree, ["commit", "-q", "-m", "b"], cancellationToken: token);
            last = await pinned.RunAsync(tree, ["log", "-1", "--format=%s"], cancellationToken: token);
            now = await pinned.RunAsync(tree, ["rev-parse", "HEAD"], cancellationToken: token);
        }
        finally
        {
            // Released however the gits ended, so no failure leaves a thread waiting.
            opened = [.. witnesses.Select(witness => witness.Release())];
        }

        // No reader opened any pipe.
        Assert.Equal([0, 0, 0], opened);

        Assert.True(status.Succeeded, status.StandardError);
        Assert.Empty(status.OutputLines);
        Assert.Equal([head], parsed.OutputLines);
        Assert.Equal([$"refs/heads/{branch}"], listed.OutputLines);
        Assert.True(added.Succeeded, added.StandardError);
        Assert.True(committed.Succeeded, committed.StandardError);
        Assert.Equal(["b"], last.OutputLines);
        var commit = Assert.Single(now.OutputLines);
        Assert.NotEqual(head, commit);
        Assert.Equal(commit + "\n", File.ReadAllText(Path.Combine(git, "refs", "heads", branch)));
        // The copy of the index refreshed where it was taken anew - first, and after the commit - and nothing in a git
        // directory marked in it, as git names none of it.
        Assert.Equal(["update-index", "status", "rev-parse", "for-each-ref", "add", "commit", "update-index", "log", "rev-parse"], runner.Verbs);
        output.Received(1).Warn(
            "git",
            $"git's answers over the mirror of '{tree}' say nothing of what stands at the 3 entry(ies) the mirror leaves out: git answers each as the "
            + "tree's index holds it, never as gone, and one the index does not hold not at all - '.git/ORIG_HEAD' (a pipe, a socket or a device, which "
            + "an open would wait on or that would act as it is opened), '.git/packed-refs' (a pipe, a socket or a device, which an open would wait on "
            + "or that would act as it is opened), '.git/refs/heads/other' (a pipe, a socket or a device, which an open would wait on or that would act "
            + "as it is opened)");
    }

    /// <summary>
    /// A linked worktree's git directories, asked of over the mirror, are answered as its own, over the real git: its git
    /// directory - its record in the common one - and the common one, each as git names them in the mirror, the record of
    /// the mirror of the common directory taken whole as the worktree's own git directory, the longest spelling first; and
    /// its work tree as its own, never the mirror's.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ALinkedWorktreesGitDirectories_AreAnsweredAsItsOwn_NeverTheMirrors_OverTheRealGit()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var main = await CommittedAsync(harness, temp, token);
        var linked = temp.Combine("linked");
        await harness.RunGitAsync(main, ["worktree", "add", "-q", "-b", "w", linked], token);
        var common = Assert.Single((await harness.RunGitAsync(main, ["rev-parse", "--path-format=absolute", "--git-common-dir"], token)).OutputLines);
        var own = Assert.Single((await harness.RunGitAsync(linked, ["rev-parse", "--absolute-git-dir"], token)).OutputLines);
        var top = Assert.Single((await harness.RunGitAsync(linked, ["rev-parse", "--show-toplevel"], token)).OutputLines);
        var pins = new GitDirectoryPins();
        pins.Pin(top, own, common);
        var runner = new Gated(harness.ProcessRunner, verb: null, entered: null, gate: Task.CompletedTask);
        var pinned = new GitClient(runner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);

        var answered = await pinned.RunAsync(top, ["rev-parse", "--absolute-git-dir", "--path-format=absolute", "--git-common-dir", "--show-toplevel"], cancellationToken: token);

        Assert.True(answered.Succeeded, answered.StandardError);
        Assert.Equal([own, common, top], answered.OutputLines);
        Assert.Equal(["rev-parse"], runner.Verbs);
        Assert.True(Directory.Exists(Path.Combine(own, GitMirrors.PlaceName, "git", "worktrees", Path.GetFileName(own))));

        // The main checkout, which git names by the common directory it was given, the mirror's: the checkout, never its .git.
        Assert.Equal([Path.GetDirectoryName(common), top], (await pinned.ListWorktreesAsync(top, token)).Placed.Select(worktree => worktree.Path));
    }

    /// <summary>The place of the mirror of a repository of its own at <paramref name="tree"/>, in the place of the mirror of the pinned tree whose git directory is <paramref name="gitDirectory"/>.</summary>
    private static string NestedPlace(string gitDirectory, string tree)
        => Path.Combine(gitDirectory, GitMirrors.PlaceName, "below", HeldDirectory.ShortKeyOf(tree));

    /// <summary>A repository of the real git's in <paramref name="temp"/>, its <c>a.txt</c> committed; its tree's root.</summary>
    private static async Task<string> CommittedAsync(HarnessFactory harness, TempDirectory temp, CancellationToken token)
    {
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        var tree = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, token))!.Path;
        File.WriteAllText(Path.Combine(tree, "a.txt"), "1");
        await harness.RunGitAsync(tree, ["add", "-A"], token);
        await harness.RunGitAsync(tree, ["commit", "-q", "-m", "a"], token);

        return tree;
    }

    /// <summary>
    /// This system's way of acting on held directories, but the final path of one held the spelling it was reached by, as a
    /// system answers that keeps the spelling a lookup used where Windows' names the one the disk keeps: a place spelt in
    /// two cases is brought to the mirrors in both.
    /// </summary>
    private sealed class SpellingKept : PassThroughNative
    {
        public override string FinalPathOf(Microsoft.Win32.SafeHandles.SafeFileHandle handle, WalkedPath path) => path.Text;
    }

    /// <summary>This system's file system, each directory it is asked to hold kept, in the order asked.</summary>
    private sealed class HoldsKept(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Held { get; } = [];

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            Held.Add(directory);
            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// <paramref name="path"/> as git's C quoting writes it (<c>quote_c_style</c>): in double quotes, a backslash and a double
    /// quote escaped, and each byte of its UTF-8 past ASCII as three octal digits.
    /// </summary>
    private static string CQuoted(string path)
        => "\"" + string.Concat(Encoding.UTF8.GetBytes(path).Select(one => one switch
        {
            (byte)'\\' => "\\\\",
            (byte)'"' => "\\\"",
            >= 0x80 => "\\" + Convert.ToString(one, 8),
            _ => new string((char)one, 1),
        })) + "\"";

    /// <summary>
    /// A pipe at <paramref name="path"/> with a witness of its opens where the system makes one
    /// (<see cref="TestLinks.Witnessed(string)"/>), else a file of <paramref name="text"/>: what releases the witness, telling
    /// how many times it was opened - none where it is a file.
    /// </summary>
    private static Func<int> PipeWhereMade(string path, string text)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(path, text);
            return () => 0;
        }

        return TestLinks.Witnessed(path).Release;
    }

    /// <summary>
    /// The real runner, each git's subcommand kept in the order it started and each answer's error kept, and the git whose
    /// subcommand is <paramref name="verb"/> held at its start until <paramref name="gate"/> ends - <paramref name="entered"/>
    /// told first: the order of two gits forced by the test, never by a time.
    /// </summary>
    private sealed class Gated(IProcessRunner real, string? verb, TaskCompletionSource? entered, Task gate) : IProcessRunner
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _verbs = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _errors = new();

        public string[] Verbs => [.. _verbs];

        public string[] Errors => [.. _errors];

        /// <summary>Where each git ran, and the git directory and work tree it was given: null where none.</summary>
        public (string? Directory, string? GitDirectory, string? WorkTree)[] Asked => [.. _asked];

        /// <summary>Each git's arguments, and whether it was given an object store of its own (<c>GIT_OBJECT_DIRECTORY</c> set, not cleared).</summary>
        public (string[] Arguments, bool OwnObjects)[] Commands => [.. _commands];

        private readonly System.Collections.Concurrent.ConcurrentQueue<(string?, string?, string?)> _asked = new();

        private readonly System.Collections.Concurrent.ConcurrentQueue<(string[], bool)> _commands = new();

        private readonly System.Collections.Concurrent.ConcurrentQueue<string?> _indexes = new();

        private readonly System.Collections.Concurrent.ConcurrentQueue<string?> _alternates = new();

        /// <summary>The index each git was given by name (<c>GIT_INDEX_FILE</c>), in order; null where none.</summary>
        public string?[] Indexes => [.. _indexes];

        /// <summary>The objects each git was given beside its own (<c>GIT_ALTERNATE_OBJECT_DIRECTORIES</c>), in order; null where none.</summary>
        public string?[] Alternates => [.. _alternates];

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var at = GitGlobalOptions.SubcommandAt(request.Arguments);
            var asked = at >= 0 && at < request.Arguments.Count ? request.Arguments[at] : string.Empty;
            _verbs.Enqueue(asked);
            _asked.Enqueue((request.WorkingDirectory, request.Environment.GetValueOrDefault("GIT_DIR"), request.Environment.GetValueOrDefault("GIT_WORK_TREE")));
            _commands.Enqueue(([.. request.Arguments], request.Environment.GetValueOrDefault("GIT_OBJECT_DIRECTORY") is not null));
            _indexes.Enqueue(request.Environment.GetValueOrDefault("GIT_INDEX_FILE"));
            _alternates.Enqueue(request.Environment.GetValueOrDefault("GIT_ALTERNATE_OBJECT_DIRECTORIES"));

            if (asked == verb)
            {
                entered?.TrySetResult();
                await gate.ConfigureAwait(false);
            }

            var result = await real.RunAsync(request, cancellationToken).ConfigureAwait(false);
            _errors.Enqueue(result.StandardError);

            return result;
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => real.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => real.Locate(command, startsIn);
    }

    /// <summary>
    /// The real runner, each git given <paramref name="global"/> for its user's configuration where one is given; and each git
    /// that would reach a repository - a fetch, a push, a pull, a listing of a remote's refs, a remote shown - answered at once,
    /// unrun, and kept: no test reaches a repository or the network, and what was kept says which gits were let through.
    /// </summary>
    private sealed class Reaching(IProcessRunner real, string? global) : IProcessRunner
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string[]> _reached = new();

        /// <summary>Each git that would reach a repository, from its verb on, in the order it was let through.</summary>
        public string[][] Reached => [.. _reached];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            string[] asked = [.. request.Arguments.Skip(GitGlobalOptions.SubcommandAt(request.Arguments))];

            if (asked is ["fetch" or "push" or "ls-remote" or "pull", ..] or ["remote", "show", ..])
            {
                _reached.Enqueue(asked);

                return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
            }

            return real.RunAsync(
                global is null ? request : request with { Environment = new Dictionary<string, string?>(request.Environment, StringComparer.Ordinal) { ["GIT_CONFIG_GLOBAL"] = global } },
                cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => real.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => real.Locate(command, startsIn);
    }

    /// <summary>
    /// A tree of its own with a git directory beside it, an index and a file, pinned as an isolated agent's tree is: naming
    /// what its work writes, the tree - as every launch's pin does - so a place beside it, its git directory and the mirror
    /// kept there among them, is one no launch writes.
    /// </summary>
    private static (string Tree, string GitDirectory, GitDirectoryPins Pins) Pinned(TempDirectory temp)
    {
        var tree = temp.Combine("tree");
        var gitDirectory = temp.Combine("git");
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(gitDirectory);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "a");
        File.WriteAllBytes(Path.Combine(gitDirectory, "index"), [1, 2, 3]);
        var pins = new GitDirectoryPins();
        pins.Pin(tree, gitDirectory, gitDirectory, written: [tree]);

        return (tree, gitDirectory, pins);
    }

    /// <summary>
    /// A client over a runner that answers each request as <paramref name="answer"/> does, and with exit 0 where it gives
    /// none, and keeps each request, doing to each what <paramref name="act"/> does, as git would; the local variables fixed,
    /// as git would name them; what it says to <paramref name="output"/>, a substitute where none is given.
    /// </summary>
    private static (GitClient Git, List<ProcessRequest> Requests) Scripted(
        GitDirectoryPins pins,
        IHarnessOutput? output = null,
        Action<ProcessRequest>? act = null,
        GitMirrors? mirrors = null,
        Func<ProcessRequest, ProcessResult?>? answer = null)
    {
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Do<ProcessRequest>(request => { requests.Add(request); act?.Invoke(request); }), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(answer?.Invoke(call.Arg<ProcessRequest>()) ?? new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false)));
        runner.Locate("git").Returns(HostDoubles.Found("git"));

        return (new GitClient(runner, output ?? Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: GitLocalVariables.Fixed(LocalNames), platform: new SaidPlatform(PlatformId.Linux), pins: pins, mirrors: mirrors), requests);
    }

    /// <summary>
    /// A record of every process's launches that cannot be read - cut short, written by a version whose shape this one does not know, one the
    /// system denies - never counts as one that names no tree: no git of the tool's starts, in the tree another process's launch pinned or in any other, each
    /// refused naming the file and what to do; and once it reads, each runs, though the file stands as it stood. Red where it is read as none: both start.
    /// </summary>
    [Theory]
    [InlineData("{", HarnessExit.Refused)]
    [InlineData("""{ "records": [], "later": true }""", HarnessExit.Refused)]
    [InlineData(null, HarnessExit.FileFailed)]
    public async Task ARecordOfTheLaunches_ThatCannotBeRead_StartsNoGit(string? holds, int exit)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var tree = await CommittedAsync(harness, temp, token);
        var git = Path.Combine(tree, ".git");
        var other = Directory.CreateDirectory(temp.Combine("other")).FullName;
        var file = temp.Combine("isolation", GitWorkRecords.FileName);
        var running = new HashSet<int> { 101, 202 };
        new GitWorkRecords(harness.FileSystem, new Launching(101, running), file).Record([git], [tree], [new GitWorkPin(tree, git, git, false, [])]);
        var written = File.ReadAllText(file);
        var files = new DeniedFile(harness.FileSystem, file) { Denied = holds is null };
        var pins = new GitDirectoryPins(new GitWorkRecords(files, new Launching(202, running), file));
        var (client, requests) = Scripted(pins);

        if (holds is not null)
        {
            File.WriteAllText(file, holds);
        }

        foreach (var directory in new[] { tree, other })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => client.RunAsync(directory, ["status"], cancellationToken: token));

            Assert.Equal(exit, refused.ExitCode);
            Assert.StartsWith(GitWorkRecords.UnreadByAGit(file, refused.InnerException!), refused.Message, StringComparison.Ordinal);
            Assert.Equal(holds is not null, refused.Message.EndsWith(GitWorkRecords.Remove, StringComparison.Ordinal));
        }

        Assert.Empty(requests);

        files.Denied = false;
        File.WriteAllText(file, written);

        Assert.Equal(tree, pins.Of(tree)?.Tree);
        Assert.Equal(0, (await client.RunAsync(other, ["status"], cancellationToken: token)).ExitCode);
    }

    /// <summary>
    /// A record a power cut left with nothing in it names nobody who still runs where this machine started since it was written: no tree is pinned, that is said once,
    /// and a launch records into it anew. One written since the start is refused, as is a text that stops half way, whenever it was written.
    /// </summary>
    /// <param name="length">How many zeros the cut left.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(700)]
    public void ARecordAPowerCutLeft_NamesNobody_OnlyWhereThisMachineStartedSinceItWasWritten(int length)
    {
        // On the disk the suite was built on: a temporary directory a system keeps in its memory is no disk a cut leaves zeros on.
        using var temp = new TempDirectory(AppContext.BaseDirectory, "power-cut-");
        var harness = new HarnessFactory();
        var file = temp.Combine("records.json");
        var records = new GitWorkRecords(harness.FileSystem, new Launching(202, [202]), file);
        var before = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var told = new List<string>();
        using var telling = PowerCuts.TellingTo(told.Add, PowerCutsTests.WindowsStarted);

        File.WriteAllBytes(file, new byte[length]);
        Assert.Throws<HarnessException>(() => records.Pinned());
        File.WriteAllText(file, """{ "records": [""");
        File.SetLastWriteTimeUtc(file, before);
        Assert.Throws<HarnessException>(() => records.Writes());
        Assert.Empty(told);

        File.WriteAllBytes(file, new byte[length]);
        File.SetLastWriteTimeUtc(file, before);

        Assert.Empty(records.Pinned());
        Assert.Empty(records.Writes());
        records.Record([], [temp.Path]);

        Assert.Equal([PowerCuts.Said(file, length == 0)], told);
        Assert.Equal([temp.Path], Assert.Single(records.Writes())!);
    }

    /// <summary>The child that says how many trees the record its argument names has pinned to a process of the tool's (<see cref="ReadGitWork"/>).</summary>
    internal const string ReadsTheRecord = "read-git-work";

    /// <summary>
    /// The record as a process of the tool's inside this machine's own isolation reads it, which is as one outside does: the tree a launch outside pinned, though on Linux and
    /// Windows nothing inside can ask after that launch, and the refusal of one that does not read. And a record made inside, told from outside for as long as its process runs there
    /// and no longer. Red where a process that cannot be seen is taken for ended: none is pinned inside.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_ALaunchOutsideStands_AndOneInsideIsToldFromOutside()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, temp.Path, system: true, string.Empty, "isolation");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);
        var file = GitWorkRecords.FileIn(new HomedPlatform(home.Path))!;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var git = Path.Combine(launch.Worktree, ".git");
        new GitWorkRecords(new HarnessFactory().FileSystem, new ProcessIdentity(new HostPlatform()), file).Record([], [launch.Worktree], [new GitWorkPin(launch.Worktree, git, git, false, [])]);
        var child = TestHost.ChildRequest(ReadsTheRecord, file);

        Assert.Equal("1 pinned", await InsideAsync());
        File.WriteAllText(file, "{");
        Assert.Equal($"refused {HarnessExit.Refused}", await InsideAsync());

        var made = Path.Combine(launch.Worktree, "session-records.json");
        var recording = TestHost.ChildRequest(RecordsUntilTold, made, launch.Worktree);
        var records = new GitWorkRecords(new HarnessFactory().FileSystem, new ProcessIdentity(new HostPlatform()), made);
        var ran = RealIsolation.InsideAsync(launch.Work, launch.Worktree, recording.Environment, recording.FileName, [.. recording.Arguments]);

        await TestWaits.UntilAsync(() => File.Exists(made + ".done") || ran.IsCompleted, TestContext.Current.CancellationToken);

        Assert.False(ran.IsCompleted, ran.IsCompleted ? $"{(await ran).StandardOutput}{(await ran).StandardError}" : string.Empty);
        Assert.Equal(launch.Worktree, Assert.Single(records.Pinned()).Tree);
        File.WriteAllText(made + ".end", string.Empty);
        Assert.Equal(0, (await ran).ExitCode);
        Assert.Empty(records.Pinned());

        async Task<string> InsideAsync()
        {
            var ran = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, child.Environment, child.FileName, [.. child.Arguments]);

            return $"{ran.StandardOutput}{ran.StandardError}".Trim();
        }
    }

    /// <summary>
    /// Nothing inside this machine's own isolation writes this user's state, where the records of the heavy legs admitted and of the set-ups held lie: they name no system, so a process
    /// inside judges their holders by its own table, where each outside is as if it had ended, and must have nobody to give what it reads so to. Neither a record there is changed nor one made.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_NoRecordOfTheUsersStateIsWritten()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, temp.Path, system: true, string.Empty, "isolation");
        var state = home.Combine(OperatingSystem.IsWindows() ? Path.Combine("AppData", "Local", "dssharness") : OperatingSystem.IsMacOS() ? Path.Combine("Library", "Application Support", "dssharness") : Path.Combine(".local", "share", "dssharness"));
        var kept = Path.Combine(Directory.CreateDirectory(state).FullName, "heavy-legs.json");
        File.WriteAllText(kept, "[]");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform);

        foreach (var file in new[] { kept, Path.Combine(state, "set-ups.json") })
        {
            var child = TestHost.ChildRequest(WritesOrSaysWhy, file);
            var ran = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, child.Environment, child.FileName, [.. child.Arguments]);

            Assert.Equal((0, "refused"), (ran.ExitCode, $"{ran.StandardOutput}{ran.StandardError}".Trim()));
        }

        Assert.Equal([kept], Directory.GetFileSystemEntries(state));
        Assert.Equal("[]", File.ReadAllText(kept));
    }

    /// <summary>
    /// A git of the tool's inside this machine's own isolation answers over the tree its launch pinned as it stands, as the work's own git does there, and can do no more than that one:
    /// it writes in the tree and nowhere outside. A tree another launch pins stays pinned to it: refused in words, for the mirror it would be met over is hidden there.
    /// Red where the launch's own tree is met over that mirror, and where every pinned tree is met as it stands.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_AGitOfTheToolsAnswers_OverItsLaunchsTreeAlone()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, temp.Path, system: true, string.Empty, "isolation");
        var file = GitWorkRecords.FileIn(new HomedPlatform(home.Path))!;
        var pins = new GitDirectoryPins(new GitWorkRecords(new HarnessFactory().FileSystem, new ProcessIdentity(new HostPlatform()), file));
        var another = string.Empty;
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform, before: async kit => another = await kit.CreateAgentAsync("a2"), pins: pins);
        var git = Path.Combine(another, ".git");
        pins.Records!.Record([], [another], [new GitWorkPin(another, git, git, true, [], Mark: HeldTrees.NewMark())]);
        File.WriteAllText(Path.Combine(launch.Worktree, "made.txt"), "made");
        var outside = Path.Combine(launch.Kit.Main, "archive.tar");

        Assert.Equal("made.txt", await InsideAsync(launch.Worktree));
        Assert.Matches("^refused .*'git .*status.* is refused in .* Run it outside the isolation", await InsideAsync(another));
        Assert.Equal("archived", await InsideAsync(launch.Worktree, Path.Combine(launch.Worktree, "archive.tar")));
        Assert.StartsWith("not archived", await InsideAsync(launch.Worktree, outside), StringComparison.Ordinal);
        Assert.False(File.Exists(outside));

        async Task<string> InsideAsync(params string[] asked)
        {
            var child = TestHost.ChildRequest(AsksGit, [file, .. asked]);
            var ran = await RealIsolation.InsideAsync(launch.Work, launch.Worktree, child.Environment, child.FileName, [.. child.Arguments]);

            return $"{ran.StandardOutput}{ran.StandardError}".Trim();
        }
    }

    /// <summary>
    /// A tree is held here by the mark its launch recorded with it, whoever else pins it, and none but that: not one its record gives no mark, nor another's below it. A mark counts only
    /// where the system says this process is isolated.
    /// </summary>
    [Fact]
    public void ATreeOfThisIsolationsLaunch_IsMetAsItStands_AndNoOther()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var file = temp.Combine("records.json");
        var (tree, below, beside) = (temp.Combine("tree"), temp.Combine("tree", "below"), temp.Combine("beside"));
        GitWorkPin Pin(string at, string? mark) => new(at, Path.Combine(at, ".git"), Path.Combine(at, ".git"), true, [], [at], mark);
        new GitWorkRecords(harness.FileSystem, new Launching(101, [101, 202]), file).Record([], [tree], [Pin(tree, null)]);
        new GitWorkRecords(harness.FileSystem, new Launching(202, [101, 202]), file).Record([], [tree, below, beside], [Pin(tree, "one"), Pin(below, "two"), Pin(beside, null)]);
        GitDirectoryPins Of(string said, bool isolated) => new(new GitWorkRecords(harness.FileSystem, new Launching(303, [101, 202, 303]), file), HeldTrees.Of(said, isolated));

        var inside = Of("one", isolated: true);

        Assert.Equal((true, true, false, false), (inside.Holds(tree), inside.Holds(Path.Combine(tree, ".git")), inside.Holds(below), inside.Holds(beside)));
        Assert.Equal((false, true, true), (inside.Covers(tree), inside.Covers(below), inside.Covers(beside)));
        Assert.Equal((false, false, true), (inside.Reaches(tree), inside.Reaches(Path.Combine(tree, ".git")), inside.Reaches(beside)));
        Assert.Null(inside.Of(tree));
        Assert.Equal(default, inside.Above(Path.Combine(tree, "src"), harness.FileSystem));
        Assert.Null(GitMirrors.InTheWorks(inside, tree, ["status"]));
        Assert.NotNull(inside.Of(beside));

        // A linked worktree of the held repository's which another launch pins is that one's, though its git directory is in the held one's.
        var linked = Path.Combine(tree, ".git", "worktrees", "x");
        new GitWorkRecords(harness.FileSystem, new Launching(101, [101, 202]), file).Record([], [], [new GitWorkPin(temp.Combine("x"), linked, Path.Combine(tree, ".git"), true, [], [linked])]);
        Assert.Equal((false, true), (Of("one", isolated: true).Holds(linked), Of("one", isolated: true).Holds(Path.Combine(tree, ".git", "worktrees"))));

        foreach (var outside in new[] { Of("one", isolated: false), Of("three", isolated: true), Of(string.Empty, isolated: true) })
        {
            Assert.Equal((false, true, tree), (outside.Holds(tree), outside.Covers(tree), outside.Of(tree)?.Tree));
        }
    }

    /// <summary>The child that asks git's status of the tree its second argument names, over the record its first names; or has it write the archive its third names.</summary>
    internal const string AsksGit = "ask-git-status";

    /// <summary>What <see cref="AsksGit"/> runs.</summary>
    internal static int AskGitStatus(TextWriter output, string[] arguments)
    {
        // It starts git alone, so no build of the CLI is laid for it to contain a start with: laying one would write where the isolation lets nothing be written.
        var platform = new HostPlatform();
        var permissions = FilePermissionsFactory.Create();
        var files = new IsolatedFiles(new PhysicalFileSystem(permissions));
        var pins = new GitDirectoryPins(new GitWorkRecords(files, new ProcessIdentity(platform), arguments[0]));
        var client = new GitClient(new ProcessRunner(platform, permissions), new ConsoleHarnessOutput(TextWriter.Null, TextWriter.Null, verbose: false), WindowsDouble.Disks(), pins: pins, mirrors: new GitMirrors(files, WindowsDouble.Disks()));

        try
        {
            if (arguments.Length > 2)
            {
                var archived = client.RunAsync(arguments[1], ["archive", "-o", arguments[2], "HEAD"]).GetAwaiter().GetResult();
                output.WriteLine(archived.Succeeded ? "archived" : $"not archived: {archived.FailureMessage}");

                return 0;
            }

            output.WriteLine(string.Join(",", client.GetStatusAsync(arguments[1]).GetAwaiter().GetResult().Select(entry => entry.Path.Text)));
        }
        catch (HarnessException ex)
        {
            output.WriteLine($"refused {ex.ExitCode}: {ex.Message.ReplaceLineEndings(" ")}");
        }

        return 0;
    }

    /// <summary>The child that writes the file its argument names, or says it was refused.</summary>
    internal const string WritesOrSaysWhy = "write-or-say-refused";

    /// <summary>What <see cref="WritesOrSaysWhy"/> runs.</summary>
    internal static int WriteOrSayRefused(TextWriter output, string[] arguments)
    {
        try
        {
            File.WriteAllText(arguments[0], "written inside");
            output.WriteLine("written");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            output.WriteLine("refused");
        }

        return 0;
    }

    /// <summary>The child that records a tree pinned, in the file its first argument names, and runs until a file beside it says to end (<see cref="RecordUntilTold"/>).</summary>
    internal const string RecordsUntilTold = "record-git-work-until-told";

    /// <summary>What <see cref="RecordsUntilTold"/> runs.</summary>
    internal static int RecordUntilTold(string[] arguments)
    {
        var git = Path.Combine(arguments[1], ".git");
        new GitWorkRecords(new PhysicalFileSystem(FilePermissionsFactory.Create()), new ProcessIdentity(new HostPlatform()), arguments[0])
            .Record([], [arguments[1]], [new GitWorkPin(arguments[1], git, git, false, [])]);
        File.WriteAllText(arguments[0] + ".done", string.Empty);

        TestWaits.Until(() => File.Exists(arguments[0] + ".end"));

        return 0;
    }

    /// <summary>What <see cref="ReadsTheRecord"/> runs.</summary>
    internal static int ReadGitWork(TextWriter output, string[] arguments)
    {
        var records = new GitWorkRecords(
            new PhysicalFileSystem(FilePermissionsFactory.Create()),
            new ProcessIdentity(new HostPlatform()),
            arguments[0]);

        try
        {
            output.WriteLine($"{records.Pinned().Count} pinned");
        }
        catch (HarnessException ex)
        {
            output.WriteLine($"refused {ex.ExitCode}");
        }

        return 0;
    }

    /// <summary>A file the system denies this process every look at, while it says so.</summary>
    private sealed class DeniedFile(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public bool Denied { get; set; }

        public override FileStanding? StandingOf(string path) => Asked(path, base.StandingOf);

        public override PathKind KindOf(string path) => Asked(path, base.KindOf);

        public override Stream OpenRead(string path) => Asked(path, base.OpenRead);

        private T Asked<T>(string path, Func<string, T> ask) => Denied && path == file ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.") : ask(path);
    }

    /// <summary>
    /// git's answers to what a git of the tool's asks of its remotes (<see cref="GitRemotes"/>), where git lists its
    /// configuration as <paramref name="listed"/> and rewrites no address: that list, and its list of its remotes, each
    /// remote the request gives it (<c>GIT_CONFIG_KEY_&lt;n&gt;</c>) by the address it is given; null for every other request.
    /// </summary>
    private static Func<ProcessRequest, ProcessResult?> RemotesAnswered(string listed)
        => request =>
        {
            var asked = request.Arguments.Skip(GitGlobalOptions.SubcommandAt(request.Arguments)).ToArray();

            if (asked.SequenceEqual(GitRemotes.ConfigurationAsked))
            {
                return new ProcessResult(0, listed, string.Empty, TimeSpan.Zero, TimedOut: false);
            }

            if (!asked.SequenceEqual(GitRemotes.AddressesAsked))
            {
                return null;
            }

            var count = int.Parse(request.Environment.GetValueOrDefault("GIT_CONFIG_COUNT") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            var remotes = Enumerable.Range(0, count)
                .Select(at => (Key: request.Environment[FormattableString.Invariant($"GIT_CONFIG_KEY_{at}")]!, Value: request.Environment[FormattableString.Invariant($"GIT_CONFIG_VALUE_{at}")]!))
                .Where(setting => setting.Key.StartsWith("remote.", StringComparison.Ordinal) && setting.Key.EndsWith(".url", StringComparison.Ordinal))
                .Select(setting => $"{setting.Key[7..^4]}\t{setting.Value} (fetch)\n{setting.Key[7..^4]}\t{setting.Value} (push)\n");

            return new ProcessResult(0, string.Concat(remotes), string.Empty, TimeSpan.Zero, TimedOut: false);
        };

    /// <summary>
    /// What git reaches by <paramref name="arguments"/> where it lists its configuration as <paramref name="listed"/>, HEAD
    /// names <paramref name="branch"/> and it rewrites no address, as a git of the tool's asks it
    /// (<see cref="GitMirrors.RemotesAsked"/>, <see cref="GitRemotes"/>): each legacy file as <paramref name="legacy"/> reads
    /// it, none where null; null where the command line asks nothing of git's remotes.
    /// </summary>
    private static GitRemoteReach? ReachOf(string[] arguments, string listed, string? branch = "main", Func<string, GitLegacyRemote?>? legacy = null)
    {
        if (GitMirrors.RemotesAsked(arguments) is not { } asked)
        {
            return null;
        }

        var choice = GitRemotes.Chosen(asked, GitRemoteSettings.Of(listed), branch, legacy ?? (_ => new GitLegacyRemote(false, [])));

        return GitRemotes.Reached(choice, RemotesListed(choice));
    }

    /// <summary>
    /// git's list of its remotes (<see cref="GitRemotes.AddressesAsked"/>) given the remotes of the tool's own
    /// <paramref name="choice"/> makes, where git rewrites no address: <paramref name="others"/> first, then each of the
    /// tool's by the address it was given, to fetch from and to push to.
    /// </summary>
    private static string RemotesListed(GitRemoteChoice choice, string others = "")
        => others + string.Concat(choice.Raws.Select((raw, at) => FormattableString.Invariant($"{choice.Prefix}{at}\t{raw} (fetch)\n{choice.Prefix}{at}\t{raw} (push)\n")));

    /// <summary>git's list of its configuration (<see cref="GitRemotes.ConfigurationAsked"/>) setting <paramref name="entries"/> in order: each name, a line feed and its value, ended by a NUL - a name alone where its value is null.</summary>
    private static string ConfigListed(params (string Name, string? Value)[] entries)
        => string.Concat(entries.Select(entry => entry.Value is null ? entry.Name + "\0" : $"{entry.Name}\n{entry.Value}\0"));

    /// <summary>What says that a repository git reaches, led to as <paramref name="said"/> says, is in a place a launch's work writes.</summary>
    private static string Opened(string said)
        => $"{said}, a place an isolated agent's work writes, which git would open as it stands, under that repository's configuration and, for a push, its hooks";

    /// <summary><paramref name="value"/> as a git configuration file spells it in double quotes: each backslash and double quote escaped.</summary>
    private static string Quoted(string value)
        => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>Asserts two stagings the same by what each holds: a record compares its lists by what they refer to.</summary>
    private static void Same(Staging expected, Staging actual)
    {
        Assert.Equal(expected.Arguments, actual.Arguments);
        Assert.Equal(expected.Before, actual.Before);
        Assert.Equal(expected.Refused, actual.Refused);
    }

    /// <summary>Each request's subcommand, in order: the first word past git's own options and each setting a <c>-c</c> gives.</summary>
    private static string[] Verbs(List<ProcessRequest> requests)
        => [.. requests.Select(request => request.Arguments[GitGlobalOptions.SubcommandAt(request.Arguments)])];

    /// <summary>Puts other bytes at <paramref name="path"/> under a new inode: written beside it, then renamed over it.</summary>
    private static void Replaced(string path, byte[] bytes)
    {
        File.WriteAllBytes(path + ".new", bytes);
        new HarnessFactory().FileSystem.ReplaceFileAsync(path + ".new", path, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>The names git gives its local variables, handed to the client so that it asks no git for them.</summary>
    private static readonly string[] LocalNames =
    [
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_CONFIG", "GIT_CONFIG_PARAMETERS", "GIT_CONFIG_COUNT", "GIT_OBJECT_DIRECTORY",
        "GIT_DIR", "GIT_WORK_TREE", "GIT_IMPLICIT_WORK_TREE", "GIT_GRAFT_FILE", "GIT_INDEX_FILE", "GIT_NO_REPLACE_OBJECTS",
        "GIT_REPLACE_REF_BASE", "GIT_PREFIX", "GIT_SHALLOW_FILE", "GIT_COMMON_DIR",
    ];

    /// <summary>A file system that may not hold the root of one tree, as the way from it is walked.</summary>
    private sealed class RootUnheld(IFileSystem inner, string root) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => !make && asked is null && Same(anchor, root) && Same(directory, root)
                ? throw new IOException("the device is not ready")
                : base.Hold(anchor, directory, make, asked);

        private static bool Same(string one, string other)
            => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(one)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(other)), StringComparison.Ordinal);
    }
}
