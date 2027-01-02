using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;
using Microsoft.Win32.SafeHandles;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The copy of a commit the engine keeps in a run's directory - red tests are run again in one, an advisor reads one, a sweep
/// works on one - is a repository of its own that borrows the main checkout's objects, as an agent's tree is.
/// </summary>
public sealed class EngineCopiesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// After every kind of work the tool starts over the main checkout, whatever of its git directory it wrote, the copy red
    /// tests are run again in is made, its legs are decided, it is moved and taken away, a commit is made and its push reaches the remote - a server on
    /// this machine, which refuses it: git over an isolated work's tree is let reach none by a path - and an agent's leg is decided.
    /// Red for each that writes the main checkout's git directory where the copy is a linked worktree of git's, whose making git is refused there.
    /// </summary>
    /// <param name="work">The work.</param>
    /// <param name="writes">What it writes but the isolation's own places, below the repository's holder.</param>
    [Theory]
    [InlineData("the codebase graph's toolchain, its generators, and its readers of Node.js and Python", ".|.orchestrators/o1/graph/resolved/base")]
    [InlineData("a step's legs in the main checkout, before one is placed", ".|.git")]
    [InlineData("a leg of build or test in the main checkout: the baseline's, the gate's", ".|.git")]
    [InlineData("a leg of the main checkout with an action's build directory", ".|.git|.harness-config/build/r")]
    [InlineData("a sweep's leg, its workers in the state", ".|.git|.mutations/s")]
    [InlineData("a program an agent runs that writes the main checkout", ".|.git")]
    [InlineData("a side-task's launch", null)]
    [InlineData("a commit with its hooks", ".|.git")]
    [InlineData("a push with its hooks", ".|.git")]
    [InlineData("work with no isolation", null)]
    public async Task AfterAnyWorkOverTheMainCheckout_TheCopyIsMade_AndACommitAndAPushPass(string work, string? writes)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var remote = new TcpListener(IPAddress.Loopback, 0);
        remote.Start();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var agent = await kit.CreateAgentAsync("a1");
        var tool = Tool.Over(kit, home, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())));
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        var layout = new HarnessLayout(kit.Main, kit.Main);
        string In(params string[] below) => Path.Combine([kit.Main, .. below]);

        ExecutionGround? ground = work switch
        {
            "the codebase graph's toolchain, its generators, and its readers of Node.js and Python" => ExecutionGrounds.OfToolchain(config, kit.Main, kit.Main, [In(".orchestrators", "o1", "graph", "resolved", "base")], []),
            "a step's legs in the main checkout, before one is placed" => ExecutionGrounds.OfLegs(config, kit.Main, kit.Main),
            "a leg of build or test in the main checkout: the baseline's, the gate's" => ExecutionGrounds.OfLeg(config, kit.Main, kit.Main, kit.Main, []),
            "a leg of the main checkout with an action's build directory" => ExecutionGrounds.OfLeg(config, kit.Main, kit.Main, kit.Main, [In(".harness-config", "build", "r")]),
            "a sweep's leg, its workers in the state" => ExecutionGrounds.OfLeg(config, kit.Main, kit.Main, kit.Main, [In(".mutations", "s")]),
            "a program an agent runs that writes the main checkout" => ExecutionGrounds.OfProgram(config, kit.Main, kit.Main, [kit.Main], "dotnet"),
            "a commit with its hooks" => ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false),
            "a push with its hooks" => ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, sshAgent: false, pushesTo: "origin"),
            _ => null,
        };

        if (ground is not null)
        {
            using var held = await tool.Isolation.ForExecutionAsync(config, ground, kit.Main, Token);
            Assert.Null(held.Without);
        }
        else if (work == "work with no isolation")
        {
            tool.Records.Record([], null);
        }
        else
        {
            using var held = await tool.Isolation.ForLaunchAsync(config, SideTaskPolicy.Ground(layout, config, HiddenGround.None), kit.Main, SideTaskLayout.Of(layout, "one").Directory, Token);
            Assert.Null(held.Without);
        }

        if (writes is not null)
        {
            var root = kit.Harness.FileSystem.ResolveLinks(kit.Main);
            var said = Assert.Single(JsonStateFile.Read<GitWorkRecordFile>(kit.Harness.FileSystem, tool.File)!.Records);
            Assert.Equal(writes, string.Join('|', said.Writes!.Where(place => PathContainment.IsInsideOrSame(root, place, PathCase.Compared)).Select(place => Path.GetRelativePath(root, place).Replace('\\', '/')).Order(StringComparer.Ordinal)));
        }

        var first = await HeadAsync(kit);
        var copy = kit.Layout.RerunCopy("a1");
        await tool.StandAsync(kit, copy, first);
        Assert.Equal(first, (await tool.Worktrees.FindCopyAsync(kit.Main, copy, Token))?.Commit);

        using (var inCopy = await tool.Isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, copy), kit.Main, Token))
        {
            Assert.Null(inCopy.Without);
            Assert.True(inCopy.Profile!.Writable(Path.Combine(kit.Harness.FileSystem.ResolveLinks(copy), ".git", "index.lock")));
        }

        await File.WriteAllTextAsync(In("made.txt"), "made", Token);
        var publisher = new GitPublisher(tool.Git, new GhProcess(kit.Harness.ProcessRunner, kit.Harness.LocalVariables));
        await publisher.StageAsync(kit.Main, ["made.txt"], [], null, Token);
        await File.WriteAllTextAsync(temp.Combine("message.txt"), "made", Token);
        var second = await publisher.CommitAsync(kit.Main, temp.Combine("message.txt"), signOff: false, null, null, Token, hooksOff: true);
        var asked = AskedAsync(remote);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => publisher.PushAsync(kit.Main, $"http://127.0.0.1:{((IPEndPoint)remote.LocalEndpoint).Port}/r.git", second, "pushed", null, null, Token, hooksOff: true));
        Assert.Contains("403", refused.Message, StringComparison.Ordinal);
        Assert.Equal("GET /r.git/info/refs?service=git-receive-pack HTTP/1.1", await asked);

        await tool.StandAsync(kit, copy, second);
        Assert.True(File.Exists(Path.Combine(copy, "made.txt")));
        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True((await tool.Worktrees.RemoveCopyAsync(kit.Main, copy)).Succeeded);
        Assert.False(Directory.Exists(copy));
        Assert.Empty(await RefsAsync(kit));

        using var next = await tool.Isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, agent), kit.Main, Token);
        Assert.Null(next.Without);
    }

    /// <summary>
    /// Inside this machine's own isolation, in the order of a run: a test of the baseline's that commits in its own tree is run in the main checkout,
    /// the copy red tests are run again in is made after it, and the same test ends alike in a work item's tree, in the copy and in the main
    /// checkout again, the gate's: it passes in each, and in each fails on Windows, whose container lets git make no lock file in a git directory that
    /// holds a sealed place. The tool then commits in the main checkout. Red where the copy is a linked worktree of
    /// git's: it is not made after the baseline, and the test fails in one made before.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_ATestThatCommitsInItsTree_IsJudgedAlike_InTheMainCheckoutTheItemAndTheCopy()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var agent = await kit.CreateAgentAsync("a1");
        var tool = Tool.Over(kit, home, platform);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var head = await HeadAsync(kit);

        await EndsAlikeAsync(kit.Main);

        var copy = kit.Layout.RerunCopy("a1");
        await tool.StandAsync(kit, copy, head);
        await EndsAlikeAsync(agent);
        await EndsAlikeAsync(copy);

        // The main checkout keeps the tag the test left, as a person's own run of it there would.
        if (!OperatingSystem.IsWindows())
        {
            await kit.GitAsync(kit.Main, "tag", "--delete", "tested");
        }

        await EndsAlikeAsync(kit.Main);

        // Brought back to its commit in place, whatever the test committed in it, and the tag it left gone: it ends there as before.
        await tool.StandAsync(kit, copy, head);
        Assert.Equal(head, await tool.Git.ResolveCommitAsync(copy, "HEAD", Token));
        await EndsAlikeAsync(copy);
        await tool.StandAsync(kit, copy, head);
        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        await File.WriteAllTextAsync(Path.Combine(kit.Main, "made.txt"), "made", Token);
        var publisher = new GitPublisher(tool.Git, new GhProcess(kit.Harness.ProcessRunner, kit.Harness.LocalVariables));
        await publisher.StageAsync(kit.Main, ["made.txt"], [], null, Token);
        await File.WriteAllTextAsync(temp.Combine("message.txt"), "made", Token);
        Assert.Equal(await publisher.CommitAsync(kit.Main, temp.Combine("message.txt"), signOff: false, null, null, Token, hooksOff: true), await HeadAsync(kit));

        async Task EndsAlikeAsync(string tree)
        {
            using var work = await tool.Isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token);
            Assert.True(work.ForProcess is not null, work.Without);
            await File.WriteAllTextAsync(Path.Combine(tree, "tested.txt"), Guid.NewGuid().ToString(), Token);

            if (OperatingSystem.IsWindows())
            {
                var refused = await RealIsolation.InsideAsync(work.ForProcess!, tree, "git", "add", "tested.txt");
                Assert.True(refused.ExitCode != 0 && refused.StandardError.Contains(".git/index.lock': Permission denied", StringComparison.Ordinal), $"git add in '{tree}' ended with {refused.ExitCode}: {refused.StandardError}");

                // What GitVersion keeps for its next run is kept where its directory was made outside.
                Directory.CreateDirectory(Path.Combine(tree, ".git", "gitversion_cache"));
                using var again = await tool.Isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, tree), kit.Main, Token);
                var kept = await RealIsolation.InsideAsync(again.ForProcess!, tree, "cmd.exe", "/c", "mkdir", $@".git\gitversion_cache\{Guid.NewGuid():N}");
                Assert.True(kept.ExitCode == 0, $"a directory made in the cache in the git directory of '{tree}': {kept.StandardError}");
                return;
            }

            foreach (var words in new string[][] { ["add", "tested.txt"], ["-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "--quiet", "-m", "tested"], ["tag", "tested"] })
            {
                var ran = await RealIsolation.InsideAsync(work.ForProcess!, tree, "git", words);
                Assert.True(ran.ExitCode == 0, $"git {string.Join(' ', words)} in '{tree}': {ran.StandardError}");
            }

            // What GitVersion keeps for its next run.
            var cached = await RealIsolation.InsideAsync(work.ForProcess!, tree, "mkdir", "-p", ".git/gitversion_cache");
            Assert.True(cached.ExitCode == 0, $"a directory made in the git directory of '{tree}': {cached.StandardError}");
        }
    }

    /// <summary>
    /// The commit a copy stands on lives in the main checkout while the copy does, though nothing else there names it and the main checkout is
    /// pruned - the one it is moved to as the one it was made at - and is pruned once the copy is gone.
    /// </summary>
    [Fact]
    public async Task ThePruningOfTheMainCheckout_KeepsWhatACopyBorrows_WhileItLives()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktrees = kit.Harness.WorktreeService;
        var start = await HeadAsync(kit);
        var (first, second) = (await LooseAsync("one"), await LooseAsync("two"));
        var copy = kit.Layout.AdvisorCopy(1);

        Assert.True((await worktrees.CreateCopyAsync(kit.Main, copy, first, Token)).Succeeded);
        await PruneAsync();
        await kit.GitAsync(copy, "fsck", "--no-dangling");
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, second, Token));

        second = await LooseAsync("three");
        Assert.True((await worktrees.MoveCopyAsync(kit.Main, copy, second, Token)).Succeeded);
        await PruneAsync();
        await kit.GitAsync(copy, "fsck", "--no-dangling");
        Assert.Equal("three", (await File.ReadAllTextAsync(Path.Combine(copy, "loose.txt"), Token)).Trim());
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, first, Token));

        Assert.True((await worktrees.RemoveCopyAsync(kit.Main, copy)).Succeeded);
        await PruneAsync();
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, second, Token));

        async Task<string> LooseAsync(string text)
        {
            await File.WriteAllTextAsync(Path.Combine(kit.Main, "loose.txt"), text, Token);
            await kit.Harness.CommitAllAsync(kit.Main, text, Token);
            var made = await HeadAsync(kit);
            await kit.GitAsync(kit.Main, "reset", "--quiet", "--hard", start);
            return made;
        }

        async Task PruneAsync()
        {
            await kit.GitAsync(kit.Main, "reflog", "expire", "--expire=all", "--all");
            await kit.GitAsync(kit.Main, "gc", "--quiet", "--prune=now");
        }
    }

    /// <summary>
    /// A copy is made as an agent's tree is of a main checkout whose history is cut short, whose checkout is sparse, and whose large files are kept
    /// elsewhere: its history is cut in the same place, its files are the sparse ones, and its large files are read where the main checkout's are.
    /// </summary>
    [Fact]
    public async Task ACopyOfAShallowSparseMainCheckout_IsAsAnAgentsTreeIs()
    {
        using var temp = new TempDirectory();
        using var made = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("kept/a.txt", "a");
        temp.WriteFile("left/b.txt", "b");
        await harness.CommitAllAsync(temp.Path, "two directories", Token);
        temp.WriteFile("kept/a.txt", "more");
        await harness.CommitAllAsync(temp.Path, "a second", Token);
        var main = made.Combine("main");
        await harness.RunGitAsync(made.Path, ["clone", "--quiet", "--depth", "1", new Uri(temp.Path).AbsoluteUri, main], Token);
        await harness.RunGitAsync(main, ["sparse-checkout", "set", "kept"], Token);
        await harness.RunGitAsync(main, ["config", "lfs.storage", "large"], Token);
        var copy = made.Combine("copy");

        var outcome = await harness.WorktreeService.CreateCopyAsync(main, copy, "HEAD", Token);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal((true, false), (File.Exists(Path.Combine(copy, "kept", "a.txt")), File.Exists(Path.Combine(copy, "left", "b.txt"))));
        Assert.Equal("1", (await harness.RunGitAsync(copy, ["rev-list", "--count", "HEAD"], Token)).StandardOutput.Trim());
        PathAssert.Same(Path.Combine(main, ".git", "large"), (await harness.RunGitAsync(copy, ["config", "lfs.storage"], Token)).StandardOutput.Trim());
        Assert.Equal(string.Empty, (await harness.RunGitAsync(copy, ["status", "--porcelain"], Token)).StandardOutput);
        Assert.Single((await harness.GitClient.ListWorktreesAsync(main, Token)).Placed);
    }

    /// <summary>
    /// A copy an earlier version made, a linked worktree of git's, is made again where one is needed, saying why, git's record of it gone; one left in a
    /// run's directory is taken away with the run's copies, its directory there or gone, and so is what kept the commits of the new
    /// ones alive - and a person's own worktree, wherever else it is, and another run's copy stand as they did.
    /// </summary>
    [Fact]
    public async Task ACopyAnEarlierVersionMade_IsMadeAgain_AndTakenAwayWithItsRun_NeverAPersonsWorktree()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktrees = kit.Harness.WorktreeService;
        var head = await HeadAsync(kit);
        var persons = elsewhere.Combine("persons");
        var others = Path.Combine(Path.GetDirectoryName(kit.Layout.Directory)!, "o2", "temp", "rerun");
        var (again, there, gone, own, ownGone) = (kit.Layout.RerunCopy("a1"), kit.Layout.RerunCopy("a2"), kit.Layout.RerunCopy("a3"), kit.Layout.RerunCopy("a4"), kit.Layout.RerunCopy("a5"));

        foreach (var place in new[] { persons, again, there, gone })
        {
            await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", place);
        }

        foreach (var place in new[] { others, own, ownGone })
        {
            Assert.True((await worktrees.CreateCopyAsync(kit.Main, place, head, Token)).Succeeded);
        }

        await new KeptCopy(worktrees, kit.Harness.FileSystem, kit.Harness.Output, "rerun", "red tests are run again in", ", its builds cold").StandAsync(kit.Main, again, head, Token);

        Assert.True(Directory.Exists(Path.Combine(again, ".git")));
        Assert.Contains("the copy red tests are run again in is made again, its builds cold: it is one of git's linked worktrees, as an earlier version made it", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(await ListedAsync(), path => Path.GetFileName(path) == Path.GetFileName(again));

        kit.Harness.FileSystem.DeleteDirectory(gone);
        kit.Harness.FileSystem.DeleteDirectory(ownGone);
        var left = await worktrees.RemoveCopiesUnderAsync(kit.Main, kit.Layout.Directory);

        Assert.Empty(left.Lines);
        Assert.All(new[] { again, there, gone, own, ownGone }, place => Assert.False(Directory.Exists(place), place));
        Assert.True(File.Exists(Path.Combine(persons, "a.txt")) && File.Exists(Path.Combine(others, "a.txt")));
        Assert.Equal(["main", "persons"], (await ListedAsync()).Select((path, at) => at == 0 ? "main" : Path.GetFileName(path)));
        Assert.Equal(["refs/harness/worktree-base/o2/copy--rerun"], await RefsAsync(kit));

        async Task<IReadOnlyList<string>> ListedAsync() => [.. (await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed.Select(worktree => worktree.Path)];
    }

    /// <summary>
    /// A run's copies are taken away and what kept their commits alive is, though git's own list of worktrees is refused, as where a person has a worktree and work ran over
    /// the main checkout outside the isolation; that the list was is said, for it alone names those an earlier version made.
    /// </summary>
    [Fact]
    public async Task ARunsCopies_AreForgotten_ThoughGitsListOfWorktreesIsRefused()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", elsewhere.Combine("persons"));
        var harness = kit.Harness;
        var git = new InterceptingGitClient(harness.GitClient) { ListWorktreesFailure = new HarnessException(HarnessExit.CommandFailed, "'git worktree list --porcelain' is refused") };
        var worktrees = new WorktreeService(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);
        var head = await HeadAsync(kit);
        var (gone, there) = (kit.Layout.RerunCopy("a1"), kit.Layout.RerunCopy("a2"));

        foreach (var place in new[] { gone, there })
        {
            Assert.True((await worktrees.CreateCopyAsync(kit.Main, place, head, Token)).Succeeded);
        }

        harness.FileSystem.DeleteDirectory(gone);

        var left = await worktrees.RemoveCopiesUnderAsync(kit.Main, kit.Layout.Directory);

        Assert.StartsWith("the copies an earlier version made inside ", Assert.Single(left.Lines), StringComparison.Ordinal);
        Assert.False(Directory.Exists(there));
        Assert.Empty(await RefsAsync(kit));
        Assert.True(File.Exists(Path.Combine(elsewhere.Combine("persons"), "a.txt")));
    }

    /// <summary>
    /// A copy is taken up as its making laid its git directory - at the commit it stands on as at another - whatever ran in it left there: a branch HEAD is on, tags,
    /// a stash, a setting, a hook, an exclusion, a staged file, a lock. No file that is as the commit holds it is written again, so builds stay incremental, and what git ignores stays.
    /// </summary>
    /// <param name="moves">Whether it is taken up at another commit.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyTakenUp_HoldsNothingOfWhatRanInItsGitDirectory(bool moves)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await File.WriteAllTextAsync(Path.Combine(kit.Main, ".gitignore"), ".orchestrators/\n.worktrees/\nbuilt/\n", Token);
        await kit.Harness.CommitAllAsync(kit.Main, "ignores", Token);
        var copies = new KeptCopy(kit.Harness.WorktreeService, kit.Harness.FileSystem, kit.Harness.Output, "rerun", "red tests are run again in", string.Empty);
        var copy = kit.Layout.RerunCopy("a1");
        await copies.StandAsync(kit.Main, copy, await HeadAsync(kit), Token);
        string In(params string[] below) => Path.Combine([copy, .. below]);
        var laid = (Names(), await ConfigAsync());

        await kit.GitAsync(copy, "checkout", "--quiet", "-b", "tested");
        await kit.GitAsync(copy, "tag", "tested");
        await kit.GitAsync(copy, "config", "core.autocrlf", "input");
        await File.AppendAllTextAsync(In("a.txt"), "stashed", Token);
        await kit.GitAsync(copy, "stash");
        await File.WriteAllTextAsync(In("staged.txt"), "staged", Token);
        await kit.GitAsync(copy, "add", "staged.txt");
        Directory.CreateDirectory(In(".git", "hooks"));
        Directory.CreateDirectory(In(".git", "info"));
        Directory.CreateDirectory(In("built"));
        await File.WriteAllTextAsync(In(".git", "hooks", "pre-commit"), "#!/bin/sh\nexit 1\n", Token);
        await File.WriteAllTextAsync(In(".git", "info", "exclude"), "*.txt\n", Token);
        await File.WriteAllTextAsync(In(".git", "packed-refs.lock"), string.Empty, Token);
        await File.WriteAllTextAsync(In("built", "out"), "built", Token);
        var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(In("a.txt"), written);
        await kit.GitAsync(copy, "update-index", "--refresh");

        if (moves)
        {
            await File.WriteAllTextAsync(Path.Combine(kit.Main, "next.txt"), "next", Token);
            await kit.Harness.CommitAllAsync(kit.Main, "next", Token);
        }

        var head = await HeadAsync(kit);
        await copies.StandAsync(kit.Main, copy, head, Token);

        Assert.Equal(head, (await kit.Harness.RunGitAsync(copy, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim());
        Assert.Equal("HEAD", (await kit.Harness.RunGitAsync(copy, ["rev-parse", "--abbrev-ref", "HEAD"], Token)).StandardOutput.Trim());
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(copy, ["for-each-ref"], Token)).StandardOutput);
        Assert.Equal(laid, (Names(), await ConfigAsync()));
        Assert.Equal("?? staged.txt", (await kit.Harness.RunGitAsync(copy, ["status", "--porcelain"], Token)).StandardOutput.Trim());
        Assert.Equal((written, "built", moves), (File.GetLastWriteTimeUtc(In("a.txt")), await File.ReadAllTextAsync(In("built", "out"), Token), File.Exists(In("next.txt"))));
        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        // The fresh log of HEAD's making is the one entry a taking up may write or not.
        string Names() => string.Join('|', Directory.EnumerateFileSystemEntries(In(".git")).Select(Path.GetFileName).Where(name => name != "ORIG_HEAD").Order(StringComparer.Ordinal));
        Task<string> ConfigAsync() => File.ReadAllTextAsync(In(".git", "config"), Token);
    }

    /// <summary>
    /// A file a leg changed in a copy is seen at the copy's next use, at the commit it stands on as at another and in a submodule, whatever the leg had git's index say of it: that git need
    /// not look at it, or - its size and time as they were - that it is as the commit holds it. The files no leg changed are not written again.
    /// </summary>
    /// <param name="moves">Whether it is taken up at another commit.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileALegChanged_IsSeenAtTheNextUse_WhateverTheIndexItLeftSaysOfIt(bool moves)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        string[] names = ["assumed.txt", "skipped.txt", "told.txt", "left.txt"];
        await FilledAsync(elsewhere.Path, async at => await kit.Harness.InitializeGitRepositoryAsync(at, Token));
        await FilledAsync(kit.Main, at => kit.Harness.AddSubmoduleAsync(at, elsewhere.Path, "lib", Token));
        var copies = new KeptCopy(kit.Harness.WorktreeService, kit.Harness.FileSystem, kit.Harness.Output, "rerun", "red tests are run again in", string.Empty);
        var copy = kit.Layout.RerunCopy("a1");
        await copies.StandAsync(kit.Main, copy, await HeadAsync(kit), Token);
        var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        string[] trees = [copy, Path.Combine(copy, "lib")];

        foreach (var tree in trees)
        {
            foreach (var name in names)
            {
                File.SetLastWriteTimeUtc(Path.Combine(tree, name), old);
            }

            // As a leg that has git's index record how a file stood before it wrote it again, no longer than it was.
            await kit.GitAsync(tree, "config", "core.trustctime", "false");
            await kit.GitAsync(tree, "update-index", "--refresh");
            await kit.GitAsync(tree, "update-index", "--assume-unchanged", "assumed.txt");
            await kit.GitAsync(tree, "update-index", "--skip-worktree", "skipped.txt");

            foreach (var name in names[..3])
            {
                await File.WriteAllTextAsync(Path.Combine(tree, name), "legs\n", Token);
            }

            File.SetLastWriteTimeUtc(Path.Combine(tree, "told.txt"), old);
        }

        if (moves)
        {
            await File.WriteAllTextAsync(Path.Combine(kit.Main, "next.txt"), "next", Token);
            await kit.Harness.CommitAllAsync(kit.Main, "next", Token);
        }

        var head = await HeadAsync(kit);
        await copies.StandAsync(kit.Main, copy, head, Token);

        // At the commit it stands on its files are its caller's to put back, so each is named; at another they are put back, as a submodule's are at each.
        Assert.Equal(moves ? [] : names[..3], (await GitDiffering.NamesAsync(kit.Harness.GitClient, copy, head, Token)).Select(name => name.Text));
        Assert.All(names, name => Assert.Equal(moves || name == "left.txt" ? "main\n" : "legs\n", File.ReadAllText(Path.Combine(copy, name))));
        Assert.All(names, name => Assert.Equal("main\n", File.ReadAllText(Path.Combine(copy, "lib", name))));
        Assert.All(trees, tree => Assert.Equal(old, File.GetLastWriteTimeUtc(Path.Combine(tree, "left.txt"))));
        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        async Task FilledAsync(string at, Func<string, Task> before)
        {
            await before(at);
            await File.WriteAllTextAsync(Path.Combine(at, ".gitattributes"), "* -text\n", Token);

            foreach (var name in names)
            {
                await File.WriteAllTextAsync(Path.Combine(at, name), "main\n", Token);
            }

            await kit.Harness.CommitAllAsync(at, "files", Token);
        }
    }

    /// <summary>
    /// A new file a leg staged or committed in a submodule of a copy is gone at the copy's next use, at the commit it stands on as at another, marked or not, with the directory it made; one
    /// git was not told of, as a build leaves it, stays, and so does what a link the leg put on a file's way leads to.
    /// </summary>
    /// <param name="moves">Whether it is taken up at another commit.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileALegHadGitTrackInASubmodule_IsGoneAtTheNextUse(bool moves)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);
        elsewhere.WriteFile("lib.txt", "lib\n");
        await kit.Harness.CommitAllAsync(elsewhere.Path, "the library", Token);
        await kit.Harness.AddSubmoduleAsync(kit.Main, elsewhere.Path, "lib", Token);
        await kit.Harness.CommitAllAsync(kit.Main, "a submodule", Token);
        var copies = new KeptCopy(kit.Harness.WorktreeService, kit.Harness.FileSystem, kit.Harness.Output, "rerun", "red tests are run again in", string.Empty);
        var copy = kit.Layout.RerunCopy("a1");
        await copies.StandAsync(kit.Main, copy, await HeadAsync(kit), Token);
        var lib = Path.Combine(copy, "lib");

        await LegAsync();
        await File.WriteAllTextAsync(Path.Combine(lib, "left.txt"), "a build's\n", Token);

        if (moves)
        {
            await File.WriteAllTextAsync(Path.Combine(kit.Main, "next.txt"), "next", Token);
            await kit.Harness.CommitAllAsync(kit.Main, "next", Token);
        }

        await copies.StandAsync(kit.Main, copy, await HeadAsync(kit), Token);
        Assert.Equal([".git", "README.md", "left.txt", "lib.txt"], Held());

        // One whose way the leg made a link of is removed by no path through it.
        using var outside = new TempDirectory();
        outside.WriteFile("staged.txt", "a person's\n");
        await LegAsync();
        Directory.Delete(Path.Combine(lib, "made"), recursive: true);
        TestLinks.DirectoryLink(Path.Combine(lib, "made"), outside.Path);
        await copies.StandAsync(kit.Main, copy, await HeadAsync(kit), Token);
        Assert.Equal("a person's\n", await File.ReadAllTextAsync(outside.Combine("staged.txt"), Token));
        Assert.Equal([".git", "README.md", "lib.txt"], Held());
        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        string[] Held() => [.. Directory.EnumerateFileSystemEntries(lib).Select(entry => Path.GetFileName(entry)!).Order(StringComparer.Ordinal)];

        async Task LegAsync()
        {
            Directory.CreateDirectory(Path.Combine(lib, "made"));

            foreach (var name in new[] { "committed", "staged", "marked" })
            {
                await File.WriteAllTextAsync(Path.Combine(lib, "made", $"{name}.txt"), "a leg's\n", Token);
                await kit.GitAsync(lib, "add", $"made/{name}.txt");

                if (name == "committed")
                {
                    await kit.GitAsync(lib, "-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "--quiet", "-m", "a leg's");
                    await kit.GitAsync(lib, "rm", "--quiet", "--cached", $"made/{name}.txt");
                }
            }

            await kit.GitAsync(lib, "update-index", "--skip-worktree", "made/marked.txt");
        }
    }

    /// <summary>
    /// A copy a leg ran over is taken up in the same process - at the commit it stands on and at another - without being made again, git's index split or whole;
    /// and once it is taken away, one made at its place is taken up too, though the tool's git ran over a mirror of the one before.
    /// </summary>
    /// <param name="split">Whether the person has git split the index.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyALegRanOver_IsTakenUp_AndOneMadeAtItsPlaceAfterIt(bool split)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.GitAsync(kit.Main, "config", "core.splitIndex", split ? "true" : "false");
        await kit.GitAsync(kit.Main, "config", "splitIndex.maxPercentChange", "100");
        var tool = Tool.Over(kit, home, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())));
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        var copy = kit.Layout.RerunCopy("a1");
        var head = await HeadAsync(kit);

        await tool.StandAsync(kit, copy, head);
        Assert.Equal(split, Directory.EnumerateFiles(Path.Combine(copy, ".git"), "sharedindex.*").Any());
        await LegAsync();
        await tool.StandAsync(kit, copy, head);
        await LegAsync();
        await File.WriteAllTextAsync(Path.Combine(kit.Main, "next.txt"), "next", Token);
        await kit.Harness.CommitAllAsync(kit.Main, "next", Token);
        await tool.StandAsync(kit, copy, await HeadAsync(kit));
        await CleanAsync();
        await LegAsync();

        Assert.True((await tool.Worktrees.RemoveCopyAsync(kit.Main, copy)).Succeeded);
        await tool.StandAsync(kit, copy, head);
        await CleanAsync();
        await LegAsync();
        await tool.StandAsync(kit, copy, head);
        await CleanAsync();

        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        async Task LegAsync()
        {
            using var leg = await tool.Isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, copy), kit.Main, Token);
            Assert.Null(leg.Without);
            await CleanAsync();
            await kit.GitAsync(copy, "tag", "tested");
        }

        async Task CleanAsync() => Assert.Equal((0, string.Empty), await tool.Git.RunAsync(copy, ["status", "--porcelain"], cancellationToken: Token) is var said ? (said.ExitCode, said.StandardOutput) : default);
    }

    /// <summary>
    /// A copy's repository is git's own making of one, whatever way the main checkout's keeps its objects and its refs: made, and put back after a leg, its git directory holds
    /// what an agent's tree's does, git reads it as one of the main checkout's object format, and commits in it.
    /// </summary>
    /// <param name="objects">The main checkout's object format.</param>
    /// <param name="refs">How the main checkout keeps its refs.</param>
    [Theory]
    [InlineData("sha1", "files")]
    [InlineData("sha256", "files")]
    [InlineData("sha1", "reftable")]
    [InlineData("sha256", "reftable")]
    public async Task ACopysRepository_IsAsGitMakesOne_WhateverTheMainCheckoutsIs(string objects, string refs)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.Move(Path.Combine(kit.Main, ".git"), temp.Combine("git-before"));
        var made = await kit.Harness.GitClient.RunAsync(kit.Main, ["init", "--quiet", $"--object-format={objects}", .. refs == "files" ? (string[])[] : [$"--ref-format={refs}"], "-b", "main", "."], cancellationToken: Token);
        Assert.SkipUnless(made.Succeeded, $"this git keeps no refs so: {made.FailureMessage}");
        await NamedAsync(kit, kit.Main);
        await kit.Harness.CommitAllAsync(kit.Main, "made again", Token);
        await kit.CreateAgentAsync("a1");
        var agent = await LaidAsync(kit.Worktree("a1"));
        var tool = Tool.Over(kit, home, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())));
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings, AgentPolicy = new AgentPolicyConfig { Isolation = AgentIsolationMode.Preferred } };
        var copy = kit.Layout.RerunCopy("a1");
        var head = await HeadAsync(kit);

        await tool.StandAsync(kit, copy, head);
        Assert.Equal(agent, await LaidAsync(copy));

        using (var leg = await tool.Isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, copy), kit.Main, Token))
        {
            Assert.Null(leg.Without);
            Assert.Equal(0, (await tool.Git.RunAsync(copy, ["status", "--porcelain"], cancellationToken: Token)).ExitCode);
        }

        await tool.StandAsync(kit, copy, head);
        Assert.Equal(agent, await LaidAsync(copy));
        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(copy)!), TemporaryBeside.Is);

        await File.WriteAllTextAsync(Path.Combine(copy, "tested.txt"), "tested", Token);
        await kit.Harness.CommitAllAsync(copy, "tested", Token);
        await kit.GitAsync(copy, "fsck", "--no-dangling");

        // What git laid, but for what the isolation and the mirror put there: each entry, the format git reads, and every setting of its own but the one that names the tree.
        async Task<string> LaidAsync(string tree)
        {
            var git = Path.Combine(tree, ".git");
            var entries = Directory.EnumerateFileSystemEntries(git).Select(entry => Path.GetFileName(entry)!)
                .Concat(new[] { "objects", "refs" }.SelectMany(at => Directory.EnumerateDirectories(Path.Combine(git, at)).Select(entry => at + "/" + Path.GetFileName(entry))))
                .Where(name => name is "HEAD" or "config" or "index" or "objects" or "refs" || name.Contains('/'))
                .Order(StringComparer.Ordinal);
            var formats = (await kit.Harness.RunGitAsync(tree, ["rev-parse", "--show-object-format", "HEAD"], Token)).StandardOutput;
            var settings = (await kit.Harness.RunGitAsync(tree, ["config", "--local", "--no-includes", "--list"], Token)).StandardOutput
                .Split('\n').Where(line => !line.StartsWith("harness.", StringComparison.Ordinal));
            var borrowed = await File.ReadAllTextAsync(Path.Combine(git, "objects", "info", "alternates"), Token);

            return string.Join('\n', [.. entries, formats, .. settings, borrowed]);
        }
    }

    /// <summary>
    /// A program that looks at what git just made beside a copy, as a scanner does, and shares no deletion of it is waited for, said, and the copy is made: whether it has open a file
    /// that is moved in, one in a directory that is, or the directory the repository was made in, which is removed after.
    /// </summary>
    /// <param name="held">What it has open, below the directory the repository is made in; that directory where empty.</param>
    [Theory]
    [InlineData(".git/HEAD")]
    [InlineData(".git/objects/info/looked-at")]
    [InlineData("")]
    public async Task ACopyMadeWhileAnotherProgramLooksAtWhatGitMade_WaitsForIt(string held)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to move or remove what another program has open.");

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var copy = kit.Layout.RerunCopy("a1");
        var laid = RepositoryBeside.PlaceOf(copy);
        var told = new List<string>();
        SafeFileHandle? look = null;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            AfterRun = (arguments, result) =>
            {
                if (arguments.Contains("init"))
                {
                    look = held.Length == 0 ? DirectoryHeld(laid) : File.OpenHandle(Path.Combine(laid, held), FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
                }

                return result;
            },
        };

        try
        {
            using (Waits.TellingTo(wait =>
            {
                told.Add(wait.Line());
                look?.Dispose();
            }))
            {
                var made = await Worktrees(kit, git).CreateCopyAsync(kit.Main, copy, await HeadAsync(kit), Token);
                Assert.True(made.Succeeded, made.Outcome.Message);
            }
        }
        finally
        {
            look?.Dispose();
        }

        Assert.NotNull(look);
        Assert.Contains(told, line => line.Contains("another program holds", StringComparison.Ordinal) && line.Contains(laid, StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(laid));
        Assert.Equal(await HeadAsync(kit), await kit.Harness.GitClient.ResolveCommitAsync(copy, "HEAD", Token));
    }

    /// <summary>
    /// Questions of one run advised at once lay no copy at one place together: those at one commit read one copy, made once, and one at another commit has a place of its own.
    /// </summary>
    [Fact]
    public async Task QuestionsAdvisedAtOnce_NeverLayTheSamePlaceTogether()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var first = await HeadAsync(kit);
        await File.WriteAllTextAsync(Path.Combine(kit.Main, "next.txt"), "next", Token);
        await kit.Harness.CommitAllAsync(kit.Main, "next", Token);
        var next = await HeadAsync(kit);
        var (begun, go) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var made = 0;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            RunInstead = async (arguments, _) =>
            {
                if (arguments.Contains("init"))
                {
                    Interlocked.Increment(ref made);
                    begun.TrySetResult();
                    await go.Task;
                }

                return null;
            },
        };

        // Each question has a runner of its own, so what keeps them apart is the run's.
        Task<AdvisorCopies.Held> AskAsync(string commit) => new AdvisorCopies(Worktrees(kit, git), kit.Harness.FileSystem, kit.Harness.Output).TakeAsync(kit.Layout, kit.Main, commit, null, Token);

        var one = AskAsync(first);
        await begun.Task.WaitAsync(Token);
        var (same, other) = (AskAsync(first), AskAsync(next));
        Assert.Equal(1, Volatile.Read(ref made));
        go.SetResult();

        await using var oneRead = await one;
        await using var sameRead = await same;
        await using var otherRead = await other;

        Assert.Equal((kit.Layout.AdvisorCopy(1), kit.Layout.AdvisorCopy(1), kit.Layout.AdvisorCopy(2)), (oneRead.Path, sameRead.Path, otherRead.Path));
        Assert.Equal(2, made);
        Assert.Equal((first, next), (await kit.Harness.GitClient.ResolveCommitAsync(oneRead.Path, "HEAD", Token), await kit.Harness.GitClient.ResolveCommitAsync(otherRead.Path, "HEAD", Token)));
    }

    /// <summary>
    /// A copy taken up by a process that ran nothing in it is asked with this tool's own settings, whatever what ran there before left in its git directory or its
    /// submodule's: no program they name is started, and the copy stands on its commit with its submodule in it.
    /// </summary>
    /// <param name="repository">Whose git directory the settings are left in, below the copy's.</param>
    [Theory]
    [InlineData("")]
    [InlineData("modules/lib")]
    public async Task ACopyTakenUpByALaterProcess_IsAskedWithTheToolsOwnSettings(string repository)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var later = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.InitializeGitRepositoryAsync(elsewhere.Path, Token);
        await kit.Harness.AddSubmoduleAsync(kit.Main, elsewhere.Path, "lib", Token);
        await kit.Harness.CommitAllAsync(kit.Main, "a submodule", Token);
        var head = await HeadAsync(kit);
        var copy = kit.Layout.RerunCopy("a1");
        await Tool.Over(kit, home, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism()))).StandAsync(kit, copy, head);

        var ran = await SettingsLeftAsync(kit, elsewhere, repository.Length == 0 ? copy : Path.Combine(copy, "lib"), Path.Combine(copy, ".git", repository));
        await File.WriteAllTextAsync(Path.Combine(copy, ".git", repository, "HEAD"), new string('1', 40) + "\n", Token);

        await Tool.Over(kit, later, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism()))).StandAsync(kit, copy, head);

        Assert.False(File.Exists(ran), "a program the copy's settings name was started");
        Assert.Equal(head, await kit.Harness.GitClient.ResolveCommitAsync(copy, "HEAD", Token));
        Assert.True(File.Exists(Path.Combine(copy, "lib", "README.md")));
    }

    /// <summary>
    /// Every git asked in an agent's tree by a process that ran nothing there is asked with this tool's own settings, whatever the work left in its git directory: one that reads
    /// or writes what files hold, one that needs an object that is not there, and one that says where the tree is.
    /// </summary>
    /// <param name="asked">git's arguments.</param>
    /// <param name="answer">What it answers; null where that is not weighed.</param>
    [Theory]
    [InlineData("status --porcelain", "")]
    [InlineData("diff --name-only", "")]
    [InlineData("hash-object README.md", null)]
    [InlineData("add README.md", "")]
    [InlineData("checkout --force HEAD -- README.md", "")]
    [InlineData("cat-file -e 1111111111111111111111111111111111111111", null)]
    [InlineData("rev-parse --verify --quiet 1111111111111111111111111111111111111111^{commit}", null)]
    [InlineData("rev-parse --show-toplevel", "tree")]
    public async Task AnAgentsTreeMetByALaterProcess_IsAskedWithTheToolsOwnSettings(string asked, string? answer)
    {
        using var temp = new TempDirectory();
        using var later = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");
        var tree = kit.Worktree("a1");
        var ran = await SettingsLeftAsync(kit, elsewhere, tree, Path.Combine(tree, ".git"));

        if (answer == "tree")
        {
            await kit.GitAsync(tree, "config", "core.worktree", elsewhere.Path);
        }

        File.SetLastWriteTimeUtc(Path.Combine(tree, "README.md"), DateTime.UtcNow.AddMinutes(-7));

        var said = await Tool.Over(kit, later, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism()))).Git.RunAsync(tree, asked.Split(' '), cancellationToken: Token);

        Assert.False(File.Exists(ran), "a program the tree's settings name was started");

        if (answer is not null)
        {
            Assert.True(said.Succeeded, said.FailureMessage);
            Assert.Equal(answer == "tree" ? kit.Harness.FileSystem.ResolveLinks(tree).Replace('\\', '/') : answer, said.StandardOutput.Trim());
        }
    }

    /// <summary>
    /// A tree the tool made is told by the tool's own record, though the work took the mark out of its repository, or put another in its place: the next process's git there starts nothing, and is
    /// asked over the mirror.
    /// </summary>
    /// <param name="mark">What the work left of the mark's section: nothing, or another main checkout's.</param>
    [Theory]
    [InlineData("")]
    [InlineData("another")]
    public async Task ATreeWhoseMarkTheWorkTookAway_IsToldByTheToolsRecord(string mark)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var copy = kit.Layout.RerunCopy("a1");
        await Later().StandAsync(kit, copy, await HeadAsync(kit));
        var ran = await SettingsLeftAsync(kit, elsewhere, copy, Path.Combine(copy, ".git"));
        await kit.GitAsync(copy, "config", "--remove-section", "harness");

        if (mark.Length > 0)
        {
            await kit.GitAsync(copy, "config", "harness.maincheckout", elsewhere.Path);
        }

        File.SetLastWriteTimeUtc(Path.Combine(copy, "README.md"), DateTime.UtcNow.AddMinutes(-7));
        var later = Later();
        var said = await later.Git.RunAsync(copy, ["status", "--porcelain"], cancellationToken: Token);

        Assert.False(File.Exists(ran), "a program the tree's settings name was started");
        Assert.Equal((0, string.Empty, string.Empty), (said.ExitCode, said.StandardOutput, said.StandardError));
        Assert.True(Directory.Exists(Path.Combine(copy, ".git", GitMirrors.PlaceName)));

        Assert.True((await later.Worktrees.RemoveCopyAsync(kit.Main, copy)).Succeeded);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(later.File)!, "made-trees")));

        Tool Later() => Tool.Over(kit, home, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())));
    }

    /// <summary>
    /// Outside every isolation, a tree the tool cannot record is not made and one whose mirror it cannot lock is not asked, each refusal naming the place; a process inside one of the tool's, by the marks
    /// it was given and the system's word together, records none, saying so, and asks the tree as it stands; the marks alone, outside, change nothing.
    /// </summary>
    /// <param name="inside">Whether the process runs inside an isolation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlaceOfTheToolsThatIsDenied_IsARefusalOutsideAnIsolation_AndSaidInsideOne(bool inside)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");
        var tree = kit.Worktree("a1");
        var account = home.Combine("account");
        var records = new GitWorkRecords(new Denying(kit.Harness.FileSystem, account), new ProcessIdentity(new HostPlatform()), Path.Combine(account, GitWorkRecords.FileName));
        var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: new GitDirectoryPins(records, HeldTrees.Of("a-mark", inside)));

        if (inside)
        {
            git.Laid(kit.Main, Path.Combine(kit.Main, ".git"));
            Assert.True((await git.RunAsync(tree, ["status", "--porcelain"], cancellationToken: Token)).Succeeded);
            Assert.Contains($"the tree made at '{kit.Main}' is not recorded as the tool's, for this process runs inside an isolation", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Combine(tree, ".git", GitMirrors.PlaceName)));
            return;
        }

        var unrecorded = Assert.Throws<HarnessException>(() => git.Laid(kit.Main, Path.Combine(kit.Main, ".git")));
        var unlocked = await Assert.ThrowsAsync<HarnessException>(() => git.RunAsync(tree, ["status", "--porcelain"], cancellationToken: Token));

        Assert.Contains(Path.Combine(account, "made-trees"), unrecorded.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(account, GitWorkRecords.LocksName), unlocked.Message, StringComparison.Ordinal);
        Assert.Equal((HarnessExit.FileFailed, HarnessExit.FileFailed), (unrecorded.ExitCode, unlocked.ExitCode));
    }

    /// <summary>A file system that denies every directory made below a place.</summary>
    private sealed class Denying(IFileSystem inner, string below) : PassThroughFileSystem(inner)
    {
        public override void CreateDirectory(string path)
        {
            if (path.StartsWith(below, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("denied");
            }

            base.CreateDirectory(path);
        }
    }

    /// <summary>
    /// An agent's tree whose git directory lost what git takes one by is no repository to a later process: git would pass over it and answer for the one above, so none is
    /// started there, the answer is git's own of no repository, and no mirror is made. What git may still take is asked with the tool's own settings.
    /// </summary>
    /// <param name="lost">What the git directory lost, or its <c>HEAD</c> holds.</param>
    /// <param name="passed">Whether git passes over it.</param>
    [Theory]
    [InlineData("HEAD", true)]
    [InlineData("objects", true)]
    [InlineData("refs", true)]
    [InlineData("HEAD: junk", true)]
    [InlineData("HEAD: ref: elsewhere", true)]
    [InlineData("HEAD: ref:\trefs/heads/none", false)]
    public async Task AnAgentsTreeThatLostItsGit_IsNoRepositoryToALaterProcess(string lost, bool passed)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");
        var tree = kit.Worktree("a1");
        var git = Path.Combine(tree, ".git");

        if (lost.StartsWith("HEAD: ", StringComparison.Ordinal))
        {
            File.WriteAllText(Path.Combine(git, "HEAD"), lost["HEAD: ".Length..] + "\n");
        }
        else if (lost == "HEAD")
        {
            File.Delete(Path.Combine(git, lost));
        }
        else
        {
            Directory.Move(Path.Combine(git, lost), Path.Combine(git, "was-" + lost));
        }

        // The scene's own proof: what git itself takes it for.
        var plain = await kit.Harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["rev-parse", "--show-prefix"], WorkingDirectory = tree }, Token);
        Assert.Equal(!passed, plain.ExitCode == 0 && plain.StandardOutput.Trim().Length == 0);

        var later = Tool.Over(kit, home, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())));

        foreach (string[] asked in new string[][] { ["rev-parse", "--show-toplevel"], ["check-ignore", "--quiet", "README.md"] })
        {
            var said = await later.Git.RunAsync(tree, asked, cancellationToken: Token);
            Assert.Equal(passed, said is { NotAsked: true, ExitCode: 128 } && said.StandardError.Contains("not a git repository", StringComparison.Ordinal));
        }

        Assert.Equal(passed, !Directory.Exists(Path.Combine(git, GitMirrors.PlaceName)));
    }

    /// <summary>
    /// What an agent's git directory had lost at the look, and has again by the time a git would run, is read by none: the look decides, and no git is started on it.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseHeadIsBackOnceItWasLookedAt_IsReadByNoGit()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");
        var tree = kit.Worktree("a1");
        var ran = await SettingsLeftAsync(kit, elsewhere, tree, Path.Combine(tree, ".git"));
        File.SetLastWriteTimeUtc(Path.Combine(tree, "README.md"), DateTime.UtcNow.AddMinutes(-7));
        var records = new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), home.Combine("account", GitWorkRecords.FileName));
        var git = new GitClient(kit.Harness.ProcessRunner, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, fileSystem: new BackSince(kit.Harness.FileSystem), pins: new GitDirectoryPins(records));

        foreach (string[] asked in new string[][] { ["status", "--porcelain"], ["rev-parse", "--show-toplevel"], ["config", "--list"] })
        {
            Assert.True(await git.RunAsync(tree, asked, cancellationToken: Token) is { NotAsked: true, ExitCode: 128 }, string.Join(' ', asked));
        }

        // What the tool would not run is said as its refusal, which no other try changes, never as a git that did not answer.
        var refused = await Assert.ThrowsAsync<HarnessException>(() => git.ListWorktreesAsync(tree, Token));
        Assert.Equal((HarnessExit.FileFailed, true, true), (refused.ExitCode, refused.GitFailed, refused.GitNotAsked));
        Assert.Null(Unanswered.Ending(refused));

        Assert.False(File.Exists(ran), "a program the tree's settings name was started");
    }

    /// <summary>
    /// An agent's tree that loses its <c>HEAD</c> once it was looked at, as git starts, is answered as no repository, and the repository above it is neither asked nor written: git looks no further than
    /// the tree, reached by its own path, by a link to it, or below either.
    /// </summary>
    /// <param name="linked">Whether the tree is reached by a link.</param>
    /// <param name="below">Whether git is asked in a directory of the tree.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ATreeThatLosesItsHeadAsGitStarts_IsNoRepository_AndNoneAboveIsAskedOrWritten(bool linked, bool below)
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");

        // In a place no worktrees root is, which this process may hold as a ceiling of its own.
        var tree = Path.Combine(Directory.CreateDirectory(Path.Combine(kit.Main, "moved")).FullName, "a1");
        Directory.Move(kit.Worktree("a1"), tree);
        Directory.CreateDirectory(Path.Combine(tree, "src", "deep"));
        var start = tree;

        if (linked)
        {
            start = elsewhere.Combine("link");
            TestLinks.DirectoryLink(start, tree);
        }

        var head = Path.Combine(tree, ".git", "HEAD");
        var held = File.ReadAllBytes(head);
        var records = new GitWorkRecords(kit.Harness.FileSystem, new ProcessIdentity(new HostPlatform()), home.Combine("account", GitWorkRecords.FileName));
        var losing = new Losing(kit.Harness.ProcessRunner, head);
        var git = new GitClient(losing, kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables, pins: new GitDirectoryPins(records));
        var before = (await kit.Harness.RunGitAsync(kit.Main, ["for-each-ref"], Token)).StandardOutput;

        foreach (string[] asked in new string[][] { ["rev-parse", "--show-toplevel"], ["update-ref", "refs/heads/made-above", "HEAD"], ["config", "--local", "harness.written", "above"] })
        {
            File.WriteAllBytes(head, held);
            losing.Lost = 0;
            var said = await git.RunAsync(below ? Path.Combine(start, "src", "deep") : start, asked, cancellationToken: Token);

            Assert.Equal(1, losing.Lost);
            Assert.False(said.Succeeded, $"{string.Join(' ', asked)}: {said.StandardOutput}");
        }

        File.WriteAllBytes(head, held);
        losing.Lost = 0;
        Assert.Contains("not a git repository", (await git.RunAsync(start, ["rev-parse", "--show-toplevel"], cancellationToken: Token)).StandardError, StringComparison.Ordinal);
        Assert.Equal(before, (await kit.Harness.RunGitAsync(kit.Main, ["for-each-ref"], Token)).StandardOutput);
        Assert.DoesNotContain("written", File.ReadAllText(Path.Combine(kit.Main, ".git", "config")), StringComparison.Ordinal);
    }

    /// <summary>A runner that takes <paramref name="head"/> away as the first program after <see cref="Lost"/> was set to none starts.</summary>
    private sealed class Losing(IProcessRunner inner, string head) : IProcessRunner
    {
        public int Lost { get; set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (Lost == 0)
            {
                File.Delete(head);
                Lost++;
            }

            return inner.RunAsync(request, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>A file system that says no <c>HEAD</c> is there, which a later look or another program finds.</summary>
    private sealed class BackSince(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => Path.GetFileName(path) == "HEAD" ? PathKind.None : base.KindOf(path);
    }

    /// <summary>
    /// Where the system denies a look at either record the tool keeps in the account's folder - of the trees it made, of what live launches write - no git runs, and the refusal says to run the tool
    /// outside where this process runs inside an isolation that is not the tool's, and only there.
    /// </summary>
    /// <param name="record">Which record is denied.</param>
    /// <param name="anothers">Whether the process runs inside another's isolation.</param>
    [Theory]
    [InlineData("made-trees", true)]
    [InlineData("made-trees", false)]
    [InlineData(GitWorkRecords.FileName, true)]
    [InlineData(GitWorkRecords.FileName, false)]
    public async Task ARecordDeniedToTheTool_StartsNoGit_AndSaysToRunItOutside_InAnothersIsolationAlone(string record, bool anothers)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var place = temp.Combine("account", record);
        var files = new Unlooked(harness.FileSystem, place);
        var records = new GitWorkRecords(files, new ProcessIdentity(new HostPlatform()), temp.Combine("account", GitWorkRecords.FileName), () => anothers);
        var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: new GitDirectoryPins(records));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => git.RunAsync(temp.Path, ["status", "--porcelain"], cancellationToken: Token));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Contains(place, refused.Message, StringComparison.Ordinal);
        Assert.Equal(anothers, refused.Message.EndsWith("This process runs inside an isolation that is not this tool's, which closes the account's folder to it: run it outside that isolation.", StringComparison.Ordinal));
    }

    /// <summary>A file system that denies every look at a place and below it.</summary>
    private sealed class Unlooked(IFileSystem inner, string at) : PassThroughFileSystem(inner)
    {
        public override FileStanding? StandingOf(string path) => base.StandingOf(Looked(path));

        public override PathKind KindOf(string path) => base.KindOf(Looked(path));

        public override Stream OpenRead(string path) => base.OpenRead(Looked(path));

        private string Looked(string path) => path.StartsWith(at, StringComparison.Ordinal) ? throw new UnauthorizedAccessException("denied") : path;
    }

    /// <summary>
    /// The pass over the records of the trees takes out one whose tree is gone, by what stands where it was, and keeps every one whose tree may only be out of reach: on a drive that is not there, the
    /// tree's or that of the repository it borrows from.
    /// </summary>
    [Fact]
    public void TheRecordOfATree_IsTakenOutOnceItIsGone_AndStandsWhileItsDriveIsNotThere()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var made = new MadeTrees(files, temp.Combine("account", "made-trees"), inAnothers: () => false);
        var lender = Directory.CreateDirectory(temp.Combine("main", ".git")).FullName;
        var away = temp.Combine("away", "main", ".git");
        var held = Directory.CreateDirectory(temp.Combine("held")).FullName;
        string[] gone = [temp.Combine("main", ".worktrees", "o1", "a1"), Path.Combine(held, "copy")];
        string[] kept = [Directory.CreateDirectory(Path.Combine(held, "there")).FullName, temp.Combine("drive", "copies", "one")];
        var lent = Path.Combine(held, "lent");

        foreach (var tree in gone.Concat(kept))
        {
            made.Add(tree, lender);
        }

        made.Add(lent, away);
        made.Sweep();

        Assert.All(gone, tree => Assert.Null(made.LenderOf(tree)));
        Assert.All(kept, tree => Assert.Equal(lender, made.LenderOf(tree)));
        Assert.Equal(away, made.LenderOf(lent));
    }

    /// <summary>
    /// A list of the trees, asked by a process that launched nothing, makes no mirror of any, and starts nothing their settings name; the first git over one of them makes that one's alone.
    /// </summary>
    [Fact]
    public async Task AListOfTheTrees_MakesNoMirror()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var trees = new List<string>();
        var ran = string.Empty;

        foreach (var agent in new[] { "a1", "a2", "a3" })
        {
            await kit.CreateAgentAsync(agent);
            trees.Add(kit.Worktree(agent));
            ran = await SettingsLeftAsync(kit, elsewhere, trees[^1], Path.Combine(trees[^1], ".git"));
        }

        var later = Tool.Over(kit, home, new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())));
        var listed = await later.Worktrees.ListAsync(kit.Main, Token);

        Assert.Equal(3, listed.Count);
        Assert.Equal((0, false), (Mirrors(), File.Exists(ran)));

        _ = await later.Git.RunAsync(trees[0], ["status", "--porcelain"], cancellationToken: Token);
        Assert.Equal((1, false), (Mirrors(), File.Exists(ran)));

        int Mirrors() => trees.Count(tree => Directory.Exists(Path.Combine(tree, ".git", GitMirrors.PlaceName)));
    }

    /// <summary>Leaves in the repository at <paramref name="tree"/> settings that each name a program, as work that writes its git directory may; the file that program writes as it runs.</summary>
    private static async Task<string> SettingsLeftAsync(OrchestrationKit kit, TempDirectory elsewhere, string tree, string gitDirectory)
    {
        var ran = elsewhere.Combine("ran.txt");
        var program = $"sh '{elsewhere.WriteFile("run.sh", $"echo ran >> '{ran.Replace('\\', '/')}'\nexit 1\n").Replace('\\', '/')}'";

        foreach (var (name, value) in new[]
        {
            ("core.repositoryformatversion", "1"),
            ("extensions.partialclone", "origin"),
            ("remote.origin.url", "./none"),
            ("remote.origin.promisor", "true"),
            ("remote.origin.uploadpack", program),
            ("protocol.allow", "always"),
            ("core.fsmonitor", program),
            ("filter.left.clean", program),
            ("filter.left.smudge", program),
        })
        {
            await kit.GitAsync(tree, "config", name, value);
        }

        Directory.CreateDirectory(Path.Combine(gitDirectory, "info"));
        await File.WriteAllTextAsync(Path.Combine(gitDirectory, "info", "attributes"), "* filter=left\n", Token);
        File.Delete(ran);

        return ran;
    }

    private static WorktreeService Worktrees(OrchestrationKit kit, IGitClient git)
    {
        var harness = kit.Harness;
        return new(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);
    }

    /// <summary>A directory open as a program that shares no deletion of it has it, which .NET opens none as.</summary>
    private static SafeFileHandle DirectoryHeld(string path)
    {
        const uint ListDirectory = 1;
        const uint ShareReadWrite = 3;
        const uint OpenExisting = 3;
        const uint BackupSemantics = 0x02000000;
        var handle = CreateFileW(path, ListDirectory, ShareReadWrite, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        Assert.False(handle.IsInvalid);
        return handle;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    /// <summary>
    /// A copy that stands on its commit and could not be put back - as where another program holds a file of its git directory - names no commit by then, and is made again
    /// saying what kept it, never that it stands on no commit.
    /// </summary>
    [Fact]
    public async Task ACopyThatCouldNotBePutBack_IsMadeAgain_SayingWhatKeptIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var copy = temp.Combine("copy");
        Directory.CreateDirectory(Path.Combine(copy, ".git"));
        var commit = new string('a', 40);
        var worktrees = Substitute.For<IWorktreeService>();
        worktrees.FindCopyAsync(temp.Path, copy, Token).Returns(new GitWorktree(copy, commit, null, IsMain: false, IsBare: false), new GitWorktree(copy, null, null, IsMain: false, IsBare: false));
        worktrees.MoveCopyAsync(temp.Path, copy, commit, Arg.Any<CancellationToken>()).Returns(WorktreeOutcome.Failed(CommandOutcome.Failed(HarnessExit.CommandFailed, "'config.lock' is held.")));
        worktrees.CreateCopyAsync(temp.Path, copy, commit, Arg.Any<CancellationToken>()).Returns(new WorktreeOutcome(CommandOutcome.Ok("made"), "copy", copy));

        await new KeptCopy(worktrees, harness.FileSystem, harness.Output, "rerun", "red tests are run again in", string.Empty).StandAsync(temp.Path, copy, commit, Token);

        Assert.Contains("the copy red tests are run again in is made again: 'config.lock' is held" + Environment.NewLine, harness.StandardError.ToString(), StringComparison.Ordinal);
        await worktrees.Received(1).CreateCopyAsync(temp.Path, copy, commit, Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Where a fetch during the run cuts the main checkout's history at the commit a copy and an agent's tree are brought to, the history of each is cut
    /// there too, and git walks it.
    /// </summary>
    [Fact]
    public async Task AHistoryCutWhileTheRunGoesOn_IsCutInACopyMovedAndInAnAgentsTreeMovedToo()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");
        var agent = kit.Worktree("a1");
        var copies = new KeptCopy(kit.Harness.WorktreeService, kit.Harness.FileSystem, kit.Harness.Output, "rerun", "red tests are run again in", string.Empty);
        var copy = kit.Layout.RerunCopy("a1");
        await copies.StandAsync(kit.Main, copy, await HeadAsync(kit), Token);

        var origin = elsewhere.Combine("origin");
        await kit.GitAsync(elsewhere.Path, "clone", "--quiet", kit.Main, origin);
        await NamedAsync(kit, origin);

        foreach (var text in new[] { "one", "two" })
        {
            await File.WriteAllTextAsync(Path.Combine(origin, "fetched.txt"), text, Token);
            await kit.Harness.CommitAllAsync(origin, text, Token);
        }

        await kit.GitAsync(kit.Main, "fetch", "--quiet", "--depth", "1", new Uri(origin).AbsoluteUri, "HEAD");
        await kit.GitAsync(kit.Main, "reset", "--quiet", "--hard", "FETCH_HEAD");
        var head = await HeadAsync(kit);

        await copies.StandAsync(kit.Main, copy, head, Token);
        var moved = await kit.Harness.AgentService.RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "a1", new RebaseRequest(), apply: true, Token);
        Assert.True(moved.Succeeded, moved.Message);

        foreach (var tree in new[] { copy, agent })
        {
            Assert.Equal((head, "1"), (await HeadIn(tree), (await kit.Harness.RunGitAsync(tree, ["rev-list", "--count", "HEAD"], Token)).StandardOutput.Trim()));
        }

        Assert.DoesNotContain("made again", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        async Task<string> HeadIn(string tree) => (await kit.Harness.RunGitAsync(tree, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
    }

    /// <summary>
    /// A copy whose making was cut before its files were all written stands on no commit, so it is made again, whole, saying why; and one whose making
    /// a stop ends is taken back, nothing of it left.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseMakingWasCut_StandsOnNoCommit_AndIsMadeAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktrees = kit.Harness.WorktreeService;
        var head = await HeadAsync(kit);
        var copy = kit.Layout.AdvisorCopy(1);
        Assert.True((await worktrees.CreateCopyAsync(kit.Main, copy, head, Token)).Succeeded);

        // As git leaves a new repository until its first checkout has written every file.
        await File.WriteAllTextAsync(Path.Combine(copy, ".git", "HEAD"), "ref: refs/heads/main\n", Token);
        File.Delete(Path.Combine(copy, "a.txt"));
        Assert.Null((await worktrees.FindCopyAsync(kit.Main, copy, Token))!.Commit);

        await new KeptCopy(worktrees, kit.Harness.FileSystem, kit.Harness.Output, "advisor", "the advisor reads", string.Empty).StandAsync(kit.Main, copy, head, Token);

        Assert.True(File.Exists(Path.Combine(copy, "a.txt")));
        Assert.Contains("advisor: WARN - the copy the advisor reads is made again: it stands on no commit, as one whose files were not all written", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy is named by its run and its own directory, or by a digest of its place where that directory's name can be no part of a ref's or no run's directory
    /// holds it; its name is no address a person types and no agent's, whatever an agent of the run is called.
    /// </summary>
    [Fact]
    public void ACopysAddress_NamesItsRunAndItself_AndIsNoAgents()
    {
        var runs = Path.Combine(Path.GetTempPath(), "runs");
        string Name(params string[] below) => WorktreeAddress.OfCopy(runs, Path.Combine([runs, .. below]), PathCase.Compared).Name;

        Assert.Equal("r1/copy--advisor", Name("r1", "temp", "advisor"));
        Assert.Matches("^r1/copy--[0-9A-F]{64}$", Name("r1", "temp", "sweep-rounds#1.items@0"));
        Assert.Matches("^copy--[0-9A-F]{64}$", Name("..", "elsewhere"));
        Assert.False(WorktreeAddress.OfCopy(runs, Path.Combine(runs, "r1", "temp", "advisor"), PathCase.Compared).IsNested);
        Assert.False(WorktreeAddress.TryParse("r1/copy--advisor", out _, out _));
        Assert.Equal("r1/copy--", WorktreeAddress.CopiesOf(runs, Path.Combine(runs, "r1"), PathCase.Compared));
        Assert.Null(WorktreeAddress.CopiesOf(runs, runs, PathCase.Compared));
    }

    /// <summary>Has git know who commits in the repository at <paramref name="repository"/>.</summary>
    private static async Task NamedAsync(OrchestrationKit kit, string repository)
    {
        await kit.GitAsync(repository, "config", "user.name", "t");
        await kit.GitAsync(repository, "config", "user.email", "t@example.com");
    }

    /// <summary>What the first who asks <paramref name="remote"/> asks for; it is refused.</summary>
    private static async Task<string?> AskedAsync(TcpListener remote)
    {
        using var client = await remote.AcceptTcpClientAsync(Token);
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
        var first = await reader.ReadLineAsync(Token);

        while (await reader.ReadLineAsync(Token) is { Length: > 0 })
        {
        }

        await stream.WriteAsync("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), Token);
        return first;
    }

    private static async Task<string> HeadAsync(OrchestrationKit kit) => (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

    /// <summary>The refs that keep the commits of the engine's copies alive.</summary>
    private static async Task<IReadOnlyList<string>> RefsAsync(OrchestrationKit kit)
        => [.. (await kit.Harness.RunGitAsync(kit.Main, ["for-each-ref", "--format=%(refname)", "refs/harness"], Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(name => name.Contains("copy--", StringComparison.Ordinal))];

    /// <summary>The tool's own git, its isolation and its copies over one set of pins, as one process of it runs.</summary>
    private sealed record Tool(string File, GitWorkRecords Records, GitClient Git, AgentIsolation Isolation, WorktreeService Worktrees, KeptCopy Copies)
    {
        public static Tool Over(OrchestrationKit kit, TempDirectory home, IIsolationPlatform platform)
        {
            var harness = kit.Harness;
            var homed = new HomedPlatform(home.Path);
            var file = Path.Combine(UserState.AccountIsolationDirectory(homed)!, GitWorkRecords.FileName);
            var records = new GitWorkRecords(harness.FileSystem, new ProcessIdentity(new HostPlatform()), file);
            var pins = new GitDirectoryPins(records);
            var git = new GitClient(harness.ProcessRunner, harness.Output, WindowsDouble.Disks(), localVariables: harness.LocalVariables, pins: pins);
            var worktrees = new WorktreeService(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);

            return new(file, records, git, IsolationOver.Environment(platform, git, harness.FileSystem, homed, _ => null, pins), worktrees, new KeptCopy(worktrees, harness.FileSystem, harness.Output, "rerun", "red tests are run again in", ", its builds cold"));
        }

        public Task StandAsync(OrchestrationKit kit, string copy, string commit) => Copies.StandAsync(kit.Main, copy, commit, Token);
    }
}
