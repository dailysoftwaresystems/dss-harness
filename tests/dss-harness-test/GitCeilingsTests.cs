using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The ceiling every process started beneath a worktrees root is given (<see cref="GitCeilings"/>), over real repositories: a worktree that lost its
/// <c>.git</c> is never answered for, read or written, by the main checkout around it.
/// </summary>
public sealed class GitCeilingsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// In a worktree beneath the main checkout whose .git file is gone, or whose own repository's is left without its HEAD, git answers nothing and
    /// writes nothing: a listing, an add, a commit, a reset and a forced checkout each fail, by the tool's own git and by a program it starts there as
    /// a step's, and the main checkout keeps its HEAD, its index and the edit a person has in it - a root git cannot be told of, for its path holds the list's
    /// separator, among them. Red where git goes up to it.
    /// </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task AWorktreeThatLostItsGit_IsNeverReadNorWrittenAsTheMainCheckout(bool repository, bool asAStep, bool unsayable)
    {
        using var temp = new TempDirectory();
        var (harness, main, worktree) = await MadeAsync(temp, repository, unsayable);
        File.Delete(Path.Combine(worktree, ".git", repository ? "HEAD" : string.Empty).TrimEnd(Path.DirectorySeparatorChar));
        File.WriteAllText(Path.Combine(main, "a.txt"), "a person's edit\n");
        File.WriteAllText(Path.Combine(worktree, "b.txt"), "an agent's\n");
        var before = await StandsAsync(harness, main);

        foreach (var arguments in new string[][]
        {
            ["ls-files"],
            ["status", "--porcelain"],
            ["add", "-A", "--force"],
            ["commit", "--quiet", "--allow-empty", "-m", "an agent's"],
            ["reset", "--mixed", "--quiet", "HEAD~1"],
            ["checkout", "--quiet", "--force", "--detach", "HEAD~1"],
            ["clean", "--quiet", "--force", "-d", "-x"],
        })
        {
            Assert.True(await RunAsync(harness, worktree, arguments, asAStep) != 0, $"git {arguments[0]} answered in '{worktree}'");
        }

        // git's diff outside a repository warns and prints its usage: the tool's own says what is wrong with the directory, in one line, whichever form is asked.
        foreach (var form in new string[][] { ["diff", "--name-only", "HEAD", "--"], ["--no-optional-locks", "diff", "--name-only", "-z", "--"], ["diff", "--cached", "--name-only"] })
        {
            var compared = await harness.GitClient.RunAsync(worktree, form, cancellationToken: Token);
            Assert.Equal((false, $"'{worktree}' is not a git repository: its .git is gone, or holds nothing git can read"), (compared.Succeeded, compared.FailureMessage));
        }

        Assert.Equal(before, await StandsAsync(harness, main));
        Assert.Equal("a person's edit\n", File.ReadAllText(Path.Combine(main, "a.txt")));
        Assert.True(File.Exists(Path.Combine(worktree, "b.txt")));
    }

    /// <summary>
    /// The ceiling is the worktrees root, never a tree's parent: a copy kept inside a worktree still finds that worktree's git, and one inside the
    /// main checkout, beneath no worktrees root, the main checkout's. Red where either finds none, as a build that reads its version of git needs.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyInsideAWorktree_FindsThatWorktreesGit_AndOneInsideTheMainCheckoutItsOwn(bool unsayable)
    {
        using var temp = new TempDirectory();
        var (harness, main, worktree) = await MadeAsync(temp, repository: true, unsayable);

        foreach (var (tree, copy) in new[] { (worktree, ".m"), (worktree, ".legs"), (main, ".m"), (main, ".legs") })
        {
            var inside = Directory.CreateDirectory(Path.Combine(tree, copy, "one")).FullName;
            var answered = await StepAsync(inside, ["rev-parse", "--show-prefix"]);
            var top = await StepAsync(inside, ["rev-parse", "HEAD"]);

            Assert.Equal((0, $"{copy}/one/"), (answered.ExitCode, answered.StandardOutput.Trim()));
            Assert.Equal((await harness.RunGitAsync(tree, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim(), top.StandardOutput.Trim());
        }
    }

    /// <summary>
    /// A command typed in a worktree that lost its .git, the first process of its chain, holds no worktrees root as it asks git where it is: it is refused
    /// (13), naming the directory, from the directory itself or one below it, and the main checkout is neither built, tested nor written - by the built
    /// program, which each run starts anew. Red where the
    /// main checkout's pass is given as the worktree's, or init writes into it.
    /// </summary>
    [Fact]
    public async Task ACommandTypedInAWorktreeThatLostItsGit_IsRefused_AndNeverWorksOnTheMainCheckout()
    {
        using var temp = new TempDirectory();
        var (harness, worktree) = await WithARunnerAsync(temp, "[[git, branch, made-by-the-step]]");
        File.Delete(Path.Combine(worktree, ".git"));
        var below = Directory.CreateDirectory(Path.Combine(worktree, "src", "deep")).FullName;
        var before = await StandsAsync(harness, temp.Path);

        foreach (var start in new[] { worktree, below })
        {
            foreach (var command in new string[][] { ["run", "probe", "--legs", "native"], ["legs"], ["list-worktree"], ["list-orchestrator"] })
            {
                await RefusedAsync(start, command);
            }

            var git = await CliRunner.RunAsync(["verify-git"], Token, workingDirectory: start);
            Assert.Equal(2, git.ExitCode);
            Assert.Contains($"'{start}' is where a worktree should be", git.StandardError, StringComparison.Ordinal);
        }

        Assert.Equal(before, await StandsAsync(harness, temp.Path));
        Assert.Empty((await harness.RunGitAsync(temp.Path, ["branch", "--list", "made-by-the-step"], Token)).StandardOutput);

        // What init writes again, of a file the main checkout lacks: nothing.
        File.WriteAllText(temp.Combine(".gitignore"), "/.worktrees/\n");
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-a", "-m", "what init would write again"], Token);
        before = await StandsAsync(harness, temp.Path);
        await RefusedAsync(worktree, "init");
        await RefusedAsync(below, "init");
        Assert.Equal(before, await StandsAsync(harness, temp.Path));
    }

    /// <summary>
    /// The worktrees root holds worktrees and is none, and so does an orchestrator's own directory beneath it: a command typed in either works on the main checkout, as one typed
    /// anywhere else in it does, a leg's run - which finds its repository more than once - among them. What stands beneath an orchestrator's directory is where an agent's worktree should be, and
    /// so is where an agent's record says its worktree is, under a root the configuration names no more. Red where the first is refused, or the main checkout is taken for either of the others.
    /// </summary>
    [Fact]
    public async Task ACommandTypedInAnOrchestratorsOwnDirectory_WorksOnTheMainCheckout_AndWhereAnAgentsWorktreeShouldBe_IsRefused()
    {
        using var temp = new TempDirectory();
        var (harness, worktree) = await WithARunnerAsync(temp, "[[git, branch, made-by-the-step]]");
        Assert.Equal(0, (await CliRunner.RunAsync(["create-orchestrator", "o1", "--model", "m", "-C", temp.Path], Token)).ExitCode);
        var root = Path.GetDirectoryName(worktree)!;
        var own = Directory.CreateDirectory(Path.Combine(root, "o1")).FullName;
        var agents = Directory.CreateDirectory(Path.Combine(own, "a1")).FullName;
        var older = Directory.CreateDirectory(temp.Combine("older", "o1", "a2", "src")).FullName;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        harness.OrchestrationStore.WriteAgent(OrchestratorLayout.Of(layout, "o1"), new AgentRecord
        {
            Kind = AgentRecord.KindName,
            Name = "a2",
            Orchestrator = "o1",
            Model = "m",
            CreatedAt = DateTimeOffset.UnixEpoch,
            State = AgentStates.Live,
            Base = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim(),
            Worktree = "o1/a2",
            Tree = AgentRecord.TreeRepository,
            WorktreesRoot = "older",
        });

        foreach (var start in new[] { root, own, temp.Combine(".harness-config"), temp.Combine("older", "o1") })
        {
            foreach (var command in new string[][] { ["run", "probe", "--legs", "native"], ["legs"], ["list-orchestrator", "o1"], ["verify-git"] })
            {
                var worked = await CliRunner.RunAsync(command, Token, workingDirectory: start);
                Assert.True(worked.ExitCode == 0, $"{command[0]} in '{start}' ended {worked.ExitCode}: {worked.StandardOutput}{worked.StandardError}");
            }

            // The step ran in the main checkout, and only there.
            await harness.RunGitAsync(temp.Path, ["branch", "-D", "made-by-the-step"], Token);
        }

        await RefusedAsync(agents, "legs");
        await RefusedAsync(older, "legs");
    }

    /// <summary>
    /// A worktree that lost its .git is refused wherever it is: beneath a root that is a link to another place in the main checkout, typed by the link or by the place; under a root the
    /// configuration names no more; and where a person put one by git alone - an agent's own repository, which git lists nowhere, beneath the linked root among them. A directory of the main
    /// checkout beside them still works on it. Red where a place is compared as it is spelt, or git's own list is not asked.
    /// </summary>
    [Theory]
    [InlineData("linked")]
    [InlineData("older")]
    [InlineData("by hand")]
    [InlineData("an agent's, linked")]
    public async Task AWorktreeThatLostItsGit_IsRefused_WhereverItIs(string how)
    {
        using var temp = new TempDirectory();
        var linked = how.EndsWith("linked", StringComparison.Ordinal);
        var (harness, _) = await WithARunnerAsync(temp, "[[git, branch, made-by-the-step]]", linked ? null : how == "older" ? "one" : Path.Combine("..", "mine", "here"));
        var root = temp.Combine(WorktreeSettings.SeededRoot);
        var tree = how == "by hand" ? temp.Combine("mine", "here") : Path.Combine(root, "one");
        var starts = new List<string> { tree };

        if (linked)
        {
            Directory.CreateDirectory(root);
            var place = Path.Combine(Directory.CreateDirectory(temp.Combine("big")).FullName, "wt");

            // An agent's is made while the root is a directory, for none is made through a link; a person moves the root elsewhere afterwards.
            if (how != "linked")
            {
                Assert.Equal(0, (await CliRunner.RunAsync(["create-orchestrator", "o1", "--model", "m", "-C", temp.Path], Token)).ExitCode);
                var made = await CliRunner.RunAsync(["create-agent", "o1", "a1", "--model", "m", "-C", temp.Path], Token);
                Assert.True(made.ExitCode == 0, made.StandardOutput + made.StandardError);
                tree = Path.Combine(root, "o1", "a1");
            }

            Directory.Move(root, place);
            TestLinks.DirectoryLink(root, place);

            if (how == "linked")
            {
                await harness.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "--detach", tree], Token);
            }

            starts = [tree, Path.Combine(place, Path.GetRelativePath(root, tree))];
        }
        else if (how == "older")
        {
            var config = temp.Combine(".harness-config", "config.json");
            var said = File.ReadAllText(config);
            var renamed = said.Replace($"\"{WorktreeSettings.SeededRoot}\"", "\"trees\"", StringComparison.Ordinal);
            Assert.NotEqual(said, renamed);
            File.WriteAllText(config, renamed);
        }

        // Whole, it is worked on as itself.
        var whole = await CliRunner.RunAsync(["verify-git"], Token, workingDirectory: tree);
        Assert.True(whole.ExitCode == 0, whole.StandardError);

        File.Delete(File.Exists(Path.Combine(tree, ".git")) ? Path.Combine(tree, ".git") : Path.Combine(tree, ".git", "HEAD"));
        starts.Add(Directory.CreateDirectory(Path.Combine(tree, "src", "deep")).FullName);
        var before = await StandsAsync(harness, temp.Path);

        foreach (var start in starts)
        {
            await RefusedAsync(start, "run", "probe", "--legs", "native");
            await RefusedAsync(start, "init");
            Assert.Equal(2, (await CliRunner.RunAsync(["verify-git"], Token, workingDirectory: start)).ExitCode);
        }

        Assert.False(Directory.Exists(Path.Combine(tree, ".git", GitMirrors.PlaceName)), "a mirror was made in a tree that is no repository");
        Assert.Equal(before, await StandsAsync(harness, temp.Path));
        Assert.Empty((await harness.RunGitAsync(temp.Path, ["branch", "--list", "made-by-the-step"], Token)).StandardOutput);

        var beside = Directory.CreateDirectory(temp.Combine("mine", "beside")).FullName;
        var worked = await CliRunner.RunAsync(["legs"], Token, workingDirectory: beside);
        Assert.True(worked.ExitCode == 0, worked.StandardError);
    }

    /// <summary>
    /// A worktree the git of another system of this machine made, which git lists by that system's spelling, is refused once its .git is gone, and one directory beside it still works on the
    /// main checkout: a spelling this system reads, and one it has no place for, told by its last names from the main checkout's own on. Red where a worktree with no place here is passed over.
    /// </summary>
    /// <param name="read">Whether this system reads the spelling: Windows its drive's by WSL's default mount; no other does outside a distribution.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWorktreeListedByAnotherSystemsSpelling_IsRefusedOnceItsGitIsGone(bool read)
    {
        using var temp = new TempDirectory();
        var (harness, tree) = await WithARunnerAsync(temp, "[[git, branch, made-by-the-step]]", Path.Combine("..", "mine", "here"));
        var forward = tree.Replace('\\', '/');
        var spelt = !OperatingSystem.IsWindows() ? read ? $"C:{forward}" : $"Z:/elsewhere/{Path.GetFileName(temp.Path)}/mine/here"
            : read ? $"/mnt/{char.ToLowerInvariant(forward[0])}{forward[2..]}" : $"/media/elsewhere/{Path.GetFileName(temp.Path)}/mine/here";
        File.WriteAllText(temp.Combine(".git", "worktrees", "here", "gitdir"), $"{spelt}/.git\n");
        File.Delete(Path.Combine(tree, ".git"));
        Assert.Contains(spelt, (await harness.RunGitAsync(temp.Path, ["worktree", "list", "--porcelain"], Token)).StandardOutput, StringComparison.Ordinal);

        await RefusedAsync(tree, "run", "probe", "--legs", "native");
        await RefusedAsync(Directory.CreateDirectory(Path.Combine(tree, "src")).FullName, "init");
        Assert.Empty((await harness.RunGitAsync(temp.Path, ["branch", "--list", "made-by-the-step"], Token)).StandardOutput);

        foreach (var beside in new[] { temp.Combine("mine"), temp.Combine("mine", "beside"), temp.Combine("here") })
        {
            var worked = await CliRunner.RunAsync(["legs"], Token, workingDirectory: Directory.CreateDirectory(beside).FullName);
            Assert.True(worked.ExitCode == 0, $"in '{beside}': {worked.StandardError}");
        }
    }

    /// <summary>
    /// Each spelling of another system is read by this one's owner of it, and one read is compared as a place, never by its last names: a worktree of another place with the same names
    /// refuses nothing. One with no place is told by its last names, the main checkout's own and the start's or the first of them: never by the start's alone, nor where the main checkout has no name.
    /// </summary>
    [Theory]
    [InlineData(true, @"D:\work\repo", "/mnt/d/work/repo/mine/w", "mine/w/src", true)]
    [InlineData(true, @"D:\work\repo", "/mnt/d/Work/Repo/mine", "mine/w", true)]
    [InlineData(true, @"D:\work\repo", "/mnt/d/other/mine/w", "mine/w", false)]
    [InlineData(true, @"D:\work\repo", "/mnt/d/work/repo", "mine/w", false)]
    [InlineData(true, @"D:\work\repo", "/mnt/d/work/repo/mine/w", "mine", false)]
    [InlineData(true, @"\\wsl.localhost\Ubuntu\home\u\repo", "/home/u/repo/mine/w", "mine/w", true)]
    [InlineData(true, @"\\wsl.localhost\Ubuntu\home\u\repo", "/home/u/other/mine/w", "mine/w", false)]
    [InlineData(true, @"D:\work\repo", "/drives/d/work/repo/mine/w", "mine/w/src", true)]
    [InlineData(true, @"D:\work\repo", "/drives/d/work/repo/mine/w", "w", false)]
    [InlineData(true, @"D:\work\repo", "/drives/d/work/repo/repo/b/c", "b/c", true)]
    [InlineData(true, @"D:\work\repo", "/drives/d/work/repo/a/b/a/b/c", "a/b/c", false)]
    [InlineData(true, @"D:\work\repo", "/drives/d/work/repo", "mine", false)]
    [InlineData(true, @"D:\work\repo", "/drives/d/work/repo/mine", "mine/w", true)]
    [InlineData(true, @"D:\", "/drives/d/mine/w", "mine/w", false)]
    [InlineData(true, @"D:\", "/mnt/d/mine/w", "mine/w", true)]
    [InlineData(false, "/mnt/d/work/repo", "D:/work/repo/mine/w", "mine/w/src", true)]
    [InlineData(false, "/mnt/d/work/repo", "D:/other/mine/w", "mine/w", false)]
    [InlineData(false, "/home/u/repo", "//wsl.localhost/Ubuntu/home/u/repo/mine/w", "mine/w", true)]
    [InlineData(false, "/home/u/repo", "//wsl$/Ubuntu/home/u/other/mine/w", "mine/w", false)]
    [InlineData(false, "/mnt/d/work/repo", "E:/work/repo/mine/w", "mine/w", true)]
    [InlineData(false, "/mnt/d/work/repo", "E:/work/repo/mine/w", "mine/x", false)]
    public void AnotherSystemsSpelling_IsReadAsThisOneReachesIt(bool windows, string main, string spelt, string start, bool stands)
        => Assert.Equal(
            stands,
            WorktreeStart.StandsInOneSpeltByAnother(
                spelt,
                start.Split('/'),
                main,
                windows,
                () => WindowsMountTable.Read("50 25 0:50 / /mnt/d rw,noatime - 9p D:\\134 rw,aname=drvfs;path=D:\\;uid=1000\n"),
                path => path));

    /// <summary>A drive's path git on Linux lists beneath its own record of the worktree is read as the drive's, and a distribution's by its share; every other is a place here, and on Windows each is.</summary>
    [Theory]
    [InlineData("/mnt/d/repo/.git/worktrees/w/D:/repo/mine/w", false, "D:/repo/mine/w")]
    [InlineData("//wsl.localhost/Ubuntu/home/u/repo/w", false, "//wsl.localhost/Ubuntu/home/u/repo/w")]
    [InlineData("/home/u/repo/w", false, null)]
    [InlineData("/home/u/D:/repo/w", false, null)]
    [InlineData("D:/repo/mine/w", true, null)]
    public void AWorktreeGitPlacesHere_IsReadAsTheOtherSystemSpeltIt(string listed, bool windows, string? spelt)
        => Assert.Equal(spelt, WorktreeStart.SpeltByAnother(listed, windows));

    /// <summary>
    /// A root that is a link is a ceiling by the place it leads to as well: git started in a worktree by that place, which is how git names it, finds no main checkout once the
    /// worktree's .git is gone. Red where the root is held as it is spelt alone.
    /// </summary>
    [Fact]
    public async Task ALinkedRoot_IsACeilingByThePlaceItLeadsTo()
    {
        using var temp = new TempDirectory();
        var (harness, _) = await WithARunnerAsync(temp, "[[git, --version]]", null);
        var root = temp.Combine(WorktreeSettings.SeededRoot);

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var place = Directory.CreateDirectory(temp.Combine("big", "wt")).FullName;
        TestLinks.DirectoryLink(root, place);
        WorktreeStart.HoldRoot(harness.FileSystem, new HarnessLayout(temp.Path, temp.Path), WorktreeSettings.SeededRoot);
        var tree = Directory.CreateDirectory(Path.Combine(harness.FileSystem.ResolveLinks(place), "run", "a")).FullName;

        Assert.NotEqual(0, (await StepAsync(tree, ["rev-parse", "HEAD"])).ExitCode);
        Assert.Equal(0, (await StepAsync(temp.Combine("big"), ["rev-parse", "HEAD"])).ExitCode);
    }

    /// <summary>
    /// An agent's repository is made beneath a root git cannot be told of, for its path holds the list's separator: the git that makes it looks for none. Red where it is asked first
    /// where it finds one, which is the main checkout - or where, in a process an agent started, whose gits run no filter, the question of which filters there are is.
    /// </summary>
    /// <param name="underAnAgent">Whether the process that makes it carries an agent's mark.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAgentsRepository_IsMadeBeneathARootGitCannotBeToldOf(bool underAnAgent)
    {
        using var temp = new TempDirectory();
        var main = Directory.CreateDirectory(temp.Combine($"ma{Path.PathSeparator}in")).FullName;
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(main, Token);

        foreach (var command in new string[][] { ["init"], ["create-orchestrator", "o1", "--model", "m"], ["create-agent", "o1", "a1", "--model", "m"] })
        {
            var mark = new Dictionary<string, string?>(StringComparer.Ordinal) { [AgentChildEnvironment.AgentMarker] = underAnAgent && command[0] == "create-agent" ? "1" : null };
            var made = await CliRunner.RunAsync(command, Token, workingDirectory: main, environment: mark);
            Assert.True(made.ExitCode == 0, $"{command[0]} ended {made.ExitCode}: {made.StandardOutput}{made.StandardError}");
        }

        var tree = Path.Combine(main, WorktreeSettings.SeededRoot, "o1", "a1");
        Assert.Equal(string.Empty, (await harness.RunGitAsync(tree, ["rev-parse", "--show-prefix"], Token)).StandardOutput.Trim());
    }

    /// <summary>
    /// Whether a directory's repository is its own could not be told, for a record or the configuration did not read: verify-git keeps git's own answer, and init stops on the cause
    /// with nothing written. Red where init goes on into the main checkout, or verify-git ends in the file's failure.
    /// </summary>
    [Fact]
    public async Task WhereItCannotBeTold_VerifyGitKeepsGitsAnswer_AndInitStopsOnTheCause()
    {
        using var temp = new TempDirectory();
        var (harness, _) = await WithARunnerAsync(temp, "[[git, --version]]", null);
        Assert.Equal(0, (await CliRunner.RunAsync(["create-orchestrator", "o1", "--model", "m", "-C", temp.Path], Token)).ExitCode);
        var record = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "o1").AgentRecordFile("a2");
        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "{ no record");
        var older = Directory.CreateDirectory(temp.Combine("older", "o1", "a2")).FullName;

        // What init writes again, of a file the main checkout lacks: nothing.
        File.WriteAllText(temp.Combine(".gitignore"), $"/{WorktreeSettings.SeededRoot}/\n");
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-a", "-m", "what init would write again"], Token);
        var before = await StandsAsync(harness, temp.Path);

        await UndecidedAsync(older, record);
        Assert.Equal(before, await StandsAsync(harness, temp.Path));

        var config = temp.Combine(".harness-config", "config.json");

        // Held open alone on Windows; elsewhere a hold keeps no reader out, and the file's mode does.
        if (OperatingSystem.IsWindows())
        {
            using var held = new FileStream(config, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            await UndecidedAsync(temp.Path, config);
        }
        else
        {
            var mode = File.GetUnixFileMode(config);
            File.SetUnixFileMode(config, UnixFileMode.None);

            try
            {
                Assert.SkipWhen(Reads(config), "This user reads past a file's permissions.");
                await UndecidedAsync(temp.Path, config);
            }
            finally
            {
                File.SetUnixFileMode(config, mode);
            }
        }

        Assert.Equal(before, await StandsAsync(harness, temp.Path));

        static bool Reads(string path)
        {
            try
            {
                return File.ReadAllText(path).Length > 0;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        static async Task UndecidedAsync(string start, string cause)
        {
            var git = await CliRunner.RunAsync(["verify-git"], Token, workingDirectory: start);
            Assert.True(git.ExitCode == 0, git.StandardError);
            var init = await CliRunner.RunAsync(["init"], Token, workingDirectory: start);
            Assert.NotEqual(0, init.ExitCode);
            Assert.Contains(Path.GetFileName(cause), init.StandardError, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The built program, started in <paramref name="start"/>, refuses the command and names the directory: as it was started in on Windows, and with every link followed elsewhere, where the
    /// system tells a program its own current directory so.
    /// </summary>
    private static async Task RefusedAsync(string start, params string[] command)
    {
        var refused = await CliRunner.RunAsync(command, Token, workingDirectory: start);

        Assert.True(refused.ExitCode == HarnessExit.Refused, $"{command[0]} in '{start}' ended {refused.ExitCode}: {refused.StandardOutput}{refused.StandardError}");
        var named = OperatingSystem.IsWindows() ? start : LinkPaths.Resolve(start);
        Assert.Contains($"'{named}' is where a worktree should be", refused.StandardError, StringComparison.Ordinal);
    }

    /// <summary>
    /// A git repository handed to the tool in its own environment - as a hook, an alias or a shell that exports GIT_DIR hands one - outranks where git starts and
    /// any ceiling: a step's git in a whole worktree works on that worktree all the same, never on the one named. Red where it commits to the main checkout.
    /// </summary>
    [Fact]
    public async Task AStepInAWorktree_IsNotHandedTheRepositoryThisProcessWas()
    {
        using var temp = new TempDirectory();
        var (harness, worktree) = await WithARunnerAsync(temp, "[[git, commit, --quiet, --allow-empty, -m, by the step]]");
        var before = await StandsAsync(harness, temp.Path);
        var handed = new Dictionary<string, string?>(StringComparer.Ordinal) { ["GIT_DIR"] = temp.Combine(".git"), ["GIT_WORK_TREE"] = temp.Path, ["GIT_INDEX_FILE"] = temp.Combine(".git", "index") };

        var ran = await CliRunner.RunAsync(["run", "probe", "--legs", "native", "-C", worktree], Token, environment: handed);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Equal(before, await StandsAsync(harness, temp.Path));
        Assert.Equal("by the step", (await harness.RunGitAsync(worktree, ["log", "-1", "--format=%s"], Token)).StandardOutput.Trim());
    }

    /// <summary>
    /// The settings a person or a CI machine hands git by its environment - a trusted directory, a proxy, a feed's credential - reach a step's git in a worktree, as they do in the
    /// main checkout, whatever repository was named beside them. Red where they are taken off with the variables that name a repository, and the step finds none.
    /// </summary>
    [Fact]
    public async Task AStepInAWorktree_IsHandedTheSettingsGivenToGitByTheEnvironment()
    {
        using var temp = new TempDirectory();
        var (_, worktree) = await WithARunnerAsync(temp, "[[git, config, --get, demo.counted], [git, config, --get, demo.given]]");
        var handed = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["GIT_DIR"] = temp.Combine(".git"),
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "demo.counted",
            ["GIT_CONFIG_VALUE_0"] = "yes",
            ["GIT_CONFIG_PARAMETERS"] = "'demo.given=yes'",
        };

        foreach (var tree in new[] { worktree, temp.Path })
        {
            var ran = await CliRunner.RunAsync(["run", "probe", "--legs", "native", "-C", tree], Token, environment: handed);
            Assert.True(ran.ExitCode == 0, $"in '{tree}': {ran.StandardOutput}{ran.StandardError}");
        }
    }

    /// <summary>An initialised repository whose runner 'probe' runs <paramref name="run"/> in the tree its leg is of, and one of its worktrees, <paramref name="name"/> in the root init seeds, made by git alone; none where that is null.</summary>
    private static async Task<(HarnessFactory Harness, string Worktree)> WithARunnerAsync(TempDirectory temp, string run, string? name = "one")
    {
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Worktrees = new WorktreeSettings { Root = WorktreeSettings.SeededRoot, PathBudgetReserve = 60 },
            Tools = { new ToolConfig { Name = "git" } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug" } },
            PredefinedRunners = { ["probe"] = new RunnerConfig { Action = "probe/probe.yml" } },
        });
        temp.WriteFile(Path.Combine(".harness-config", "runner", "actions", "probe", "probe.yml"), $"name: probe\nsteps:\n  - name: git\n    run: {run}\n");
        await harness.RunGitAsync(temp.Path, ["add", "-A"], Token);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "--allow-empty", "-m", "the harness"], Token);
        var worktree = Path.GetFullPath(temp.Combine(WorktreeSettings.SeededRoot, name ?? string.Empty));

        if (name is not null)
        {
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "--detach", worktree], Token);
        }

        return (harness, worktree);
    }

    /// <summary>What the person's own variable says is kept, first, the root after it - but before an empty entry, past which git resolves no link.</summary>
    [Fact]
    public void ThePersonsOwnCeilings_AreKeptFirst()
    {
        var by = Path.PathSeparator;

        Assert.Equal("/r", GitCeilings.Beside(null, "/r"));
        Assert.Equal("/r", GitCeilings.Beside(string.Empty, "/r"));
        Assert.Equal($"/a{by}/b{by}/r", GitCeilings.Beside($"/a{by}/b", "/r"));
        Assert.Equal($"/a{by}/r{by}{by}/b", GitCeilings.Beside($"/a{by}{by}/b", "/r"));
        Assert.Equal($"/r{by}/a", GitCeilings.Beside($"/r{by}/a", "/r"));
    }

    /// <summary>
    /// A root that holds the list's separator is said to no process, and making a worktree beneath it says once that
    /// it could not be. Red where it is held as one that can be, or nothing is said.
    /// </summary>
    [Fact]
    public async Task ARootThatHoldsTheListsSeparator_IsNotSaidToGit_AndMakingAWorktreeSaysSo()
    {
        using var temp = new TempDirectory();
        var main = temp.Combine($"a{Path.PathSeparator}b");
        Directory.CreateDirectory(main);
        var root = new HarnessLayout(main, main).WorktreesDirectoryUnder("trees");
        Assert.Equal((root, 2, false), GitCeilings.Over(() => Path.Combine(root, "run", "a")));

        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(main, Token);
        Assert.True((await harness.InitService.InitializeAsync(main, Token)).Succeeded);
        var made = await harness.WorktreeService.CreateAsync(main, "one", useRandomName: false, Token);
        var told = harness.StandardError.ToString() + harness.StandardOutput;

        Assert.True(made.Succeeded, made.Outcome.Message);
        Assert.Equal(2, told.Split("git cannot be told to look for no repository above it").Length);
    }

    /// <summary>A main checkout of two commits, its worktrees root as its layout resolves it, and a worktree beneath it: one of git's, or a repository of its own.</summary>
    private static async Task<(HarnessFactory Harness, string Main, string Worktree)> MadeAsync(TempDirectory temp, bool repository, bool unsayable = false)
    {
        var harness = new HarnessFactory();
        var main = temp.Combine(unsayable ? $"ma{Path.PathSeparator}in" : "main");
        Directory.CreateDirectory(main);
        File.WriteAllText(Path.Combine(main, ".gitignore"), "trees/\n.m/\n.legs/\n");
        File.WriteAllText(Path.Combine(main, "a.txt"), "one\n");
        await harness.InitializeGitRepositoryAsync(main, Token);
        File.WriteAllText(Path.Combine(main, "a.txt"), "two\n");
        await harness.RunGitAsync(main, ["commit", "--quiet", "-a", "-m", "two"], Token);
        var worktree = Path.Combine(new HarnessLayout(main, main).WorktreesDirectoryUnder("trees"), "run", "a");
        await harness.RunGitAsync(main, repository ? ["clone", "--quiet", main, worktree] : ["worktree", "add", "--quiet", "--detach", worktree], Token);
        return (harness, main, worktree);
    }

    /// <summary>
    /// A process started in a tree the tool takes away again - beneath a worktrees root, or in an orchestrator's records - has Node keep no compiled code, which would
    /// stay in the machine's temporary folder by that tree's paths; one in the main checkout, and one whose request names the cache's folder or the
    /// variable itself, is given nothing.
    /// </summary>
    [Fact]
    public async Task AProcessInATreeTakenAwayAgain_HasNodeKeepNoCompiledCode()
    {
        using var temp = new TempDirectory();
        var (harness, main, worktree) = await MadeAsync(temp, repository: true);
        var below = Path.Combine(worktree, "web");
        var copy = Path.Combine(main, ".orchestrators", "o1", "temp", "sweep-1", "web");
        Directory.CreateDirectory(below);
        Directory.CreateDirectory(copy);

        Assert.Equal("1", await SaidAsync(worktree));
        Assert.Equal("1", await SaidAsync(below));
        Assert.Equal("1", await SaidAsync(copy));
        Assert.Equal(string.Empty, await SaidAsync(main));
        Assert.Equal(string.Empty, await SaidAsync(below, ("NODE_COMPILE_CACHE", "kept")));
        Assert.Equal("0", await SaidAsync(below, ("NODE_DISABLE_COMPILE_CACHE", "0")));

        async Task<string> SaidAsync(string directory, params (string Name, string Value)[] given)
        {
            var environment = given.ToDictionary(one => one.Name, one => (string?)one.Value, StringComparer.Ordinal);
            var said = await harness.ProcessRunner.RunAsync(
                new ProcessRequest { FileName = "git", Arguments = ["-c", "alias.said=!echo \"[$NODE_DISABLE_COMPILE_CACHE]\"", "said"], WorkingDirectory = directory, Environment = environment },
                Token);

            Assert.True(said.ExitCode == 0, said.StandardError);
            return said.StandardOutput.Trim().Trim('[', ']');
        }
    }

    /// <summary>The main checkout's HEAD, what its index holds and what a person changed in it.</summary>
    private static async Task<string> StandsAsync(HarnessFactory harness, string main)
        => string.Join(
            '|',
            (await harness.RunGitAsync(main, ["rev-parse", "--symbolic-full-name", "HEAD"], Token)).StandardOutput,
            (await harness.RunGitAsync(main, ["rev-parse", "HEAD"], Token)).StandardOutput,
            (await harness.RunGitAsync(main, ["ls-files", "--stage"], Token)).StandardOutput,
            (await harness.RunGitAsync(main, ["status", "--porcelain"], Token)).StandardOutput);

    /// <summary>The code git ended in, or the tool's own where it started nothing.</summary>
    private static async Task<int> RunAsync(HarnessFactory harness, string directory, string[] arguments, bool asAStep)
    {
        try
        {
            return asAStep ? (await StepAsync(directory, arguments)).ExitCode : (await harness.GitClient.RunAsync(directory, arguments, cancellationToken: Token)).ExitCode;
        }
        catch (HarnessException refused)
        {
            Assert.Equal((true, HarnessExit.Refused), (asAStep, refused.ExitCode));
            Assert.Contains($"'{directory}'", refused.Message, StringComparison.Ordinal);
            return refused.ExitCode;
        }
    }

    /// <summary>git as a step's own command line runs it: started by the tool's one runner of processes, with nothing the tool gives its own git.</summary>
    private static Task<ProcessResult> StepAsync(string directory, string[] arguments)
        => new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()).RunAsync(new ProcessRequest { FileName = "git", Arguments = arguments, WorkingDirectory = directory }, Token);
}
