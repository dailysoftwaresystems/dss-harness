using System.Runtime.Versioning;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// How a git question meets the tree of an isolated agent (<see cref="GitMirrors"/>): never over the tree, whose files the
/// agent's commands write, but over the mirror of it - synced before the question, the mirror's copy of the tree's index
/// named for git, refreshed once where it was made now, <c>--no-optional-locks</c> given - so that a pipe planted where git
/// would read holds nothing. Asked through a runner that answers as asked and keeps each request, so that no break can hang:
/// what is asserted is where git would run and with what. Linux and macOS, where an open can wait; on Windows a question is
/// asked over the tree itself (<see cref="OnWindows_AQuestion_IsAskedOverTheTreeItself"/>).
/// </summary>
public sealed class GitMirrorTests
{
    private const string Why = "An open of a pipe waits for ever on Linux and macOS alone; on Windows see OnWindows_AQuestion_IsAskedOverTheTreeItself.";

    /// <summary>
    /// A question over a pinned tree is asked over the mirror: in the mirror's work tree, <c>GIT_WORK_TREE</c> the mirror's
    /// and <c>GIT_INDEX_FILE</c> the copy of the tree's index, after one refresh of the copy over the mirror. The mirror holds
    /// the tree's files by their inode and the copy, and no pipe: the <c>.gitignore</c> the agent planted holds nothing git
    /// would ever open.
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

        // The refresh, once, over the mirror's work tree, with the copy named; not a question, it may write.
        Assert.Equal(2, requests.Count);
        Assert.Equal(work, requests[0].WorkingDirectory);
        Assert.Equal(["update-index", "-q", "--refresh"], requests[0].Arguments.Where(argument => argument is not ("-c" or "core.ignoreStat=false")).ToArray());
        Assert.Equal(copy, requests[0].Environment!["GIT_INDEX_FILE"]);
        Assert.DoesNotContain(requests[0].Arguments, argument => argument == "--no-optional-locks");

        // The question: over the mirror, the copy named - an index of the tool's own, which every question naming one gives
        // git core.ignoreStat=false for, as RunCoreAsync always has - the tree's own index not, the tree's pinned git
        // directories given, and no optional lock taken.
        Assert.Equal(work, requests[1].WorkingDirectory);
        Assert.Equal(["-c", "core.ignoreStat=false", "--no-optional-locks", "status", GitOwnSettings.SubmoduleCommits, "--porcelain"], requests[1].Arguments);
        Assert.Equal(copy, requests[1].Environment!["GIT_INDEX_FILE"]);
        Assert.Equal(work, requests[1].Environment!["GIT_WORK_TREE"]);
        Assert.Equal(gitDirectory, requests[1].Environment!["GIT_DIR"]);

        // What the mirror holds.
        Assert.Equal("a", File.ReadAllText(Path.Combine(work, "a.txt")));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(copy));
        Assert.False(File.Exists(Path.Combine(work, ".gitignore")));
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
    /// A question asked in a directory below a pinned tree is asked in that directory of the mirror, with the tree's pinned
    /// git directories given: the pin stands over the whole tree.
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
        Assert.Equal(gitDirectory, asked.Environment!["GIT_DIR"]);
        Assert.Equal(Path.Combine(gitDirectory, GitMirrors.PlaceName, "tree"), asked.Environment!["GIT_WORK_TREE"]);
    }

    /// <summary>
    /// A command that is no question - one that writes the index or the tree - meets the tree as it always did: over the tree
    /// itself, no copy of the index named, no mirror made for it by this command.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task ACommandThatIsNoQuestion_MeetsTheTreeItself()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        var (tree, gitDirectory, pins) = Pinned(temp);
        var (git, requests) = Scripted(pins);

        await git.RunAsync(tree, ["add", "-A"], cancellationToken: TestContext.Current.CancellationToken);

        var asked = Assert.Single(requests);
        Assert.Equal(tree, asked.WorkingDirectory);
        Assert.Null(asked.Environment!["GIT_INDEX_FILE"]);
        Assert.Equal(tree, asked.Environment!["GIT_WORK_TREE"]);
        Assert.False(Directory.Exists(Path.Combine(gitDirectory, GitMirrors.PlaceName)));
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
    /// a repository of its own stands between: a <c>.git</c> in the directory itself or in any directory below the tree on
    /// the way up ends the tree. A name that merely starts like the tree's is no directory of it.
    /// </summary>
    [Fact]
    public void APin_IsGivenInTheTreeSRoot_Alone_AndStandsOverABelowDirectory_ForAQuestion_UnlessARepositoryOfItsOwnStandsBetween()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var main = temp.Combine("main");
        var own = Path.Combine(main, "trees", "o1", "a");
        var src = Path.Combine(main, "src");
        Directory.CreateDirectory(own);
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(Path.Combine(own, ".git"));
        var pins = new GitDirectoryPins();
        pins.Pin(main, Path.Combine(main, ".git"), Path.Combine(main, ".git"), [new IsolatedPath("/home/me/.ssh", Directory: true)]);
        pins.Pin("/r/wt/a", "/r/.git/worktrees/a", "/r/.git");
        pins.Pin("/r/wt/a/nested", "/r/.git/worktrees/nested", "/r/.git");

        // The root alone is given the pin.
        Assert.Equal("/r/.git/worktrees/a", pins.Of("/r/wt/a")?.GitDirectory);
        Assert.Null(pins.Of("/r/wt/a/src/x"));
        Assert.Null(pins.Of("/r/wt/ab"));
        Assert.Null(pins.Of("/r"));

        // A question below the tree asks about the deepest tree above, until a repository of its own ends the tree.
        Assert.Equal("/r/.git/worktrees/a", pins.Above("/r/wt/a", files)?.GitDirectory);
        Assert.Equal("/r/.git/worktrees/a", pins.Above("/r/wt/a/src/x", files)?.GitDirectory);
        Assert.Equal("/r/.git/worktrees/a", pins.Above("/r/wt/a/nested-other", files)?.GitDirectory);
        Assert.Equal("/r/.git/worktrees/nested", pins.Above("/r/wt/a/nested/src", files)?.GitDirectory);
        Assert.Equal(Path.Combine(main, ".git"), pins.Above(src, files)?.GitDirectory);
        Assert.Null(pins.Above(own, files));
        Assert.Null(pins.Above(Path.Combine(own, "src"), files));
        Assert.Null(pins.Above("/r/wt/ab", files));
        Assert.Null(pins.Above("/r", files));

        Assert.Equal(["/home/me/.ssh"], pins.Above(src, files)!.Hidden.Select(place => place.Path).ToArray());
        Assert.Empty(pins.Above("/r/wt/a/nested/src", files)!.Hidden);
    }

    /// <summary>A tree of its own with a git directory beside it, an index and a file, pinned as an isolated agent's tree is.</summary>
    private static (string Tree, string GitDirectory, GitDirectoryPins Pins) Pinned(TempDirectory temp)
    {
        var tree = temp.Combine("tree");
        var gitDirectory = temp.Combine("git");
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(gitDirectory);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "a");
        File.WriteAllBytes(Path.Combine(gitDirectory, "index"), [1, 2, 3]);
        var pins = new GitDirectoryPins();
        pins.Pin(tree, gitDirectory, gitDirectory);

        return (tree, gitDirectory, pins);
    }

    /// <summary>A client over a runner that answers every request with exit 0 and keeps each request; the local variables fixed, as git would name them.</summary>
    private static (GitClient Git, List<ProcessRequest> Requests) Scripted(GitDirectoryPins pins)
    {
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        runner.FindExecutable("git").Returns("git");

        return (new GitClient(runner, Substitute.For<IHarnessOutput>(), localVariables: GitLocalVariables.Fixed(LocalNames), platform: new SaidPlatform(PlatformId.Linux), pins: pins), requests);
    }

    /// <summary>Each request's subcommand, in order.</summary>
    private static string[] Verbs(List<ProcessRequest> requests)
        => [.. requests.Select(request => request.Arguments.First(argument => argument is not ("-c" or "core.ignoreStat=false") && !argument.StartsWith('-')))];

    /// <summary>Puts other bytes at <paramref name="path"/> under a new inode: written beside it, then renamed over it.</summary>
    private static void Replaced(string path, byte[] bytes)
    {
        File.WriteAllBytes(path + ".new", bytes);
        File.Move(path + ".new", path, overwrite: true);
    }

    /// <summary>The names git gives its local variables, handed to the client so that it asks no git for them.</summary>
    private static readonly string[] LocalNames =
    [
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_CONFIG", "GIT_CONFIG_PARAMETERS", "GIT_CONFIG_COUNT", "GIT_OBJECT_DIRECTORY",
        "GIT_DIR", "GIT_WORK_TREE", "GIT_IMPLICIT_WORK_TREE", "GIT_GRAFT_FILE", "GIT_INDEX_FILE", "GIT_NO_REPLACE_OBJECTS",
        "GIT_REPLACE_REF_BASE", "GIT_PREFIX", "GIT_SHALLOW_FILE", "GIT_COMMON_DIR",
    ];
}
