using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// A copy per tree on each host: the main checkout's at the host's repositoryPath, each worktree's beside it, and a
/// worktree's copies removed from their hosts when it is deleted, where the harness made them.
/// </summary>
public sealed class HostCopiesTests
{
    private static readonly HostId Pi = HostId.Ssh("pi");

    private static readonly HostId Mac = HostId.Ssh("mac");

    /// <summary>
    /// The record of which hosts hold a copy of which worktree is waited for while another process's change of it lasts,
    /// however long - a change held up behind a disk that crawls, a machine paging hard - and read once it is let go: no
    /// window of the code's own refuses it. Held to thirty seconds, a sync beside a long change of the record was refused
    /// as one that could not take it, though the holder lived and let go a moment later.
    /// </summary>
    [Fact(Timeout = 120_000)]
    public async Task HostCopies_WaitsWhileTheHolderLives()
    {
        using var temp = new TempDirectory();
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var record = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);

        // A record that stands: where none does, nothing is asked for and nothing waited on (HostCopyRecord.All).
        var entry = Entry(temp.Combine("copy"), temp.Combine("feature"));
        Assert.Null(record.Claim(layout, entry));

        // Another change of the record, on a thread of its own as another process's would be, holding it until let go.
        var holder = Task.Factory.StartNew(
            () => MachineWideFile.Update(
                TestFiles.Here,
                Path.GetFullPath(HostCopyRecord.PathOf(layout)),
                Timeout.InfiniteTimeSpan,
                () =>
                {
                    held.Set();
                    release.Wait(cancellationToken);
                    return 0;
                }),
            cancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        held.Wait(cancellationToken);

        var reading = Task.Factory.StartNew(() => record.All(layout), cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        // Past the thirty seconds a change of the record was once given, it is still waited for.
        await Task.Delay(TimeSpan.FromSeconds(31), cancellationToken);
        Assert.False(reading.IsCompleted, $"the record was not waited for while its holder lived: {reading.Exception?.InnerException?.Message}");

        release.Set();

        Assert.Equal(entry.Path, Assert.Single(await reading.WaitAsync(TestBound.Hang, cancellationToken)).Path);
        await holder.WaitAsync(TestBound.Hang, cancellationToken);
    }

    /// <summary>
    /// A size is said by one sayer (WorktreeReports.Held over a CopyHolding): how much, nothing at all, or why it is not
    /// known - and a directory nothing of was asked is said so, never as one holding nothing, as a copy found and a copy
    /// weighed are. Red where an unknown size is turned back into a size of nothing.
    /// </summary>
    [Fact]
    public void ASizeNotKnown_IsNeverSaidAsNothing_WhereverItIsSaid()
    {
        var why = new CopyUnmeasured(HarnessExit.FileFailed, "it could not be read.");

        Assert.Equal("a size not weighed", WorktreeReports.Held((CopyHolding?)null));
        Assert.Equal("an unmeasured size (it could not be read)", WorktreeReports.Held(new CopyHolding(Unmeasured: why)));
        Assert.Equal("an unmeasured size (it could not be read)", WorktreeReports.Held(new CopyHolding(Unlooked: why)));
        Assert.Equal(DiskSpace.Size(0), WorktreeReports.Held(new CopyHolding(Nothing: true)));
        Assert.Equal(DiskSpace.Size(2048), WorktreeReports.Held(new CopyHolding(Bytes: 2048)));
        Assert.Equal(
            "an unmeasured size (it could not be read)",
            WorktreeReports.Held(new HostCopyFound("wt", "/copies/wt", CopyOrigin.Made, Unmeasured: why)));
    }

    /// <summary>
    /// A directory a stop left part way is left by one maker (WorkerLeft.PartWay), a copy and what was aside of one alike:
    /// not removed, said as a removal asking again finishes, in the code of what stopped it. Red where the maker says
    /// another reason or keeps another code.
    /// </summary>
    [Fact]
    public void ADirectoryAStopLeftPartWay_IsLeftNotRemoved_InTheStopsCode_SayingAskingAgainFinishesIt()
    {
        var left = WorkerLeft.PartWay("/copies/wt", new OperationCanceledException(new CancellationToken(canceled: true)));

        Assert.Equal(("/copies/wt", LocalSyncTransport.StoppedPartWay, WorkerLeftAs.NotRemoved, (int?)HarnessExit.Cancelled), (left.Path, left.Why, left.As, left.Code));
    }

    /// <summary>
    /// A stopped run's result has one maker (LegRunResult.Ended), a build's, a test's, a sweep's and a clean's alike: the
    /// ledger so far in the end's code and words, cancelled at a stop's code alone, the details said beneath it. Red where the
    /// maker marks another code cancelled, or drops what it is given.
    /// </summary>
    [Fact]
    public void AStoppedRunsResult_IsCancelledAtAStopsCodeAlone_ItsDetailsKept()
    {
        var reached = LedgerReport.From([], 1.0);
        var stopped = LegRunResult.Ended("clean", run: null, runDirectory: null, reached, HarnessExit.Cancelled, "stopped", unfinished: ["a"], ["beneath"]);
        var refused = LegRunResult.Ended("clean", run: null, runDirectory: null, reached, HarnessExit.Refused, "refused", unfinished: [], ["beneath"]);

        Assert.Equal((true, true, HarnessExit.Cancelled, "stopped"), (stopped.Cancelled, stopped.Stopped, stopped.ExitCode, stopped.Message));
        Assert.Equal(["a"], stopped.Unfinished);
        Assert.Equal(["beneath"], stopped.Details);
        Assert.Equal((false, true, HarnessExit.Refused), (refused.Cancelled, refused.Stopped, refused.ExitCode));
    }

    /// <summary>
    /// A worktree's copy is kept beside the main checkout's copy, so that copy is the one it is of; any other copy - the
    /// main checkout's, or one named as no worktree's copy is - is its own.
    /// </summary>
    [Fact]
    public void TheMainCopyOfAWorktreesCopy_IsTheCopyBesideIt_AndOfAnyOtherCopy_ItsOwn()
    {
        var main = Path.Combine(TestHost.TemporaryRoot, "host", "repo");

        Assert.Equal(main, HostCopies.MainCopyOf(main + ".worktree-o1--xa"));
        Assert.Equal(main, HostCopies.MainCopyOf(main + ".worktree-feature" + Path.DirectorySeparatorChar));
        Assert.Equal(main, HostCopies.MainCopyOf(main));
        Assert.Equal(main + ".worktree-My_Feature", HostCopies.MainCopyOf(main + ".worktree-My_Feature"));
        Assert.Equal(main + ".worktree-", HostCopies.MainCopyOf(main + ".worktree-"));
    }

    /// <summary>
    /// A leg's own copy kept in a tree's .legs is held by that tree, the slot's name compared as the machine compares
    /// paths - one that folds case holds a '.LEGS' copy as its own '.legs' one - and a host's tree is of the main copy its
    /// holder, or the tree itself, is kept beside: the one rule a host finds its main copy by and a tree's repository is
    /// told by.
    /// </summary>
    [Fact]
    public void ALegsCopyInATreesLegs_IsHeldByThatTree_ItsSlotComparedAsTheMachineComparesPaths()
    {
        var main = Path.Combine(TestHost.TemporaryRoot, "host", "repo");
        var worktree = main + ".worktree-o1--xa";
        var inSlot = Path.Combine(worktree, HarnessLayout.LegsDirectoryName, "357e24c");
        var folded = Path.Combine(worktree, ".LEGS", "357e24c");

        Assert.Equal(worktree, HostCopies.HolderOf(inSlot, StringComparison.Ordinal));
        Assert.Equal(worktree, HostCopies.HolderOf(folded + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.Null(HostCopies.HolderOf(folded, StringComparison.Ordinal));
        Assert.Null(HostCopies.HolderOf(worktree, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(main, HostCopies.MainCopyOfTree(inSlot, StringComparison.Ordinal));
        Assert.Equal(main, HostCopies.MainCopyOfTree(folded, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(folded, HostCopies.MainCopyOfTree(folded, StringComparison.Ordinal));
        Assert.Equal(main, HostCopies.MainCopyOfTree(worktree + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    /// <summary>
    /// The main checkout keeps the host's repositoryPath, and a worktree a copy of its own beside it, named for its
    /// directory as a worktree's name is spelt, whatever form the repositoryPath takes.
    /// </summary>
    [Theory]
    [InlineData("/home/dev/repo", "feature", "/home/dev/repo.worktree-feature")]
    [InlineData("/home/dev/repo/", "feature", "/home/dev/repo.worktree-feature")]
    [InlineData("~/src/repo", "fix-42", "~/src/repo.worktree-fix-42")]
    [InlineData(@"C:\build\repo\", "feature", @"C:\build\repo.worktree-feature")]
    [InlineData("/home/dev/repo", "My Feature_X", "/home/dev/repo.worktree-my-feature-x")]
    [InlineData("/home/dev/repo", "__", "/home/dev/repo.worktree-worktree")]
    public void AWorktreesCopy_IsBesideTheMainCheckouts_UnderItsDirectorysName(string repositoryPath, string directory, string expected)
    {
        using var temp = new TempDirectory();
        var layout = new HarnessLayout(temp.Path, temp.Path);

        var root = temp.Combine(".harness-config", "worktrees");

        Assert.Equal(repositoryPath, HostCopies.For(repositoryPath, layout, temp.Path + Path.DirectorySeparatorChar, root, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expected, HostCopies.For(repositoryPath, layout, temp.Combine(".harness-config", "worktrees", directory), root, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Two orchestrators' agents of one name keep copies apart, each under its orchestrator's name and its own joined
    /// by two hyphens, which no worktree's own name can hold; a plain worktree keeps its name.
    /// </summary>
    [Fact]
    public void AnAgentsCopy_IsNamedForItsOrchestratorAndItself()
    {
        using var temp = new TempDirectory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var root = temp.Combine(".worktrees");

        Assert.Equal("o1--api", HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, Path.Combine(root, "o1", "api"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("o2--api", HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, Path.Combine(root, "o2", "api"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("api", HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, Path.Combine(root, "api"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("/home/dev/repo.worktree-o1--api", HostCopies.For("/home/dev/repo", layout, Path.Combine(root, "o1", "api"), root, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The trees two runs make in their own temps - the copies red tests are run again in, a sweep's - keep copies apart on a
    /// host, though every run names them alike: each under its run's name, the temp's and its own. And one of an agent's tree
    /// is never the worktree's of an agent that bears its name.
    /// </summary>
    [Fact]
    public void ATreeInARunsTemp_KeepsItsCopyUnderTheRunsName_NeverUnderAnothersOrAnAgents()
    {
        using var temp = new TempDirectory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var root = temp.Combine(".worktrees");
        string NameOf(string tree) => HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, tree, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("o1--temp--rerun", NameOf(OrchestratorLayout.Of(layout, "o1").RerunCopy(null)));
        Assert.Equal("o2--temp--rerun", NameOf(OrchestratorLayout.Of(layout, "o2").RerunCopy(null) + Path.DirectorySeparatorChar));
        Assert.Equal("o1--temp--rerun-xa", NameOf(OrchestratorLayout.Of(layout, "o1").RerunCopy("xa")));
        Assert.Equal("o1--rerun-xa", NameOf(Path.Combine(root, "o1", "rerun-xa")));
        Assert.Equal("o1--temp--sweep-0a1b", NameOf(Path.Combine(OrchestratorLayout.Of(layout, "o1").TempDirectory, "sweep-0a1b")));
        Assert.True(HostCopies.IsCopyName("o1--temp--rerun-xa"));

        // A directory of the name outside the runs' is no run's.
        Assert.Equal("rerun", NameOf(temp.Combine("elsewhere", "o1", "temp", "rerun")));
    }

    /// <summary>
    /// A runs' directory kept on another disk through a link names a run's trees alike, whether spelt through the link, as the
    /// run spells them, or where it leads, as git names them and their copies are recorded - and what hosts keep of them is
    /// found by either.
    /// </summary>
    [Fact]
    public async Task ATreeInARunsTemp_IsNamedAndFoundAlike_ThroughALinkedRunsDirectoryAndWhereItLeads()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        using var disk = new TempDirectory();
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
        var runs = context.Layout.OrchestratorsDirectory;
        var target = disk.Combine("runs");

        // What init wrote there goes with it.
        Directory.Move(runs, target);
        Directory.CreateDirectory(Path.Combine(target, "o1", "temp"));
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(runs, target));

        var spelt = OrchestratorLayout.Of(context.Layout, "o1").RerunCopy(null);
        var root = temp.Combine(".worktrees");
        var recorded = harness.FileSystem.ResolveLinks(spelt);
        var record = Record(harness);
        var copy = hosts.Combine("pi", "repo") + ".worktree-o1--temp--rerun";

        Assert.Equal("o1--temp--rerun", HostCopies.NameOf(context.Layout, root, spelt, harness.Platform.PathComparison));
        Assert.Equal("o1--temp--rerun", HostCopies.NameOf(context.Layout, root, recorded, harness.Platform.PathComparison));

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, token);
        record.Claim(context.Layout, new HostCopyEntry("o1--temp--rerun", Pi.ToString(), copy, recorded));

        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);
        _ = Assert.Single((await remover.RemoveUnderAsync(context, spelt, new RemovalRecords(), token)).Lines);

        Assert.Empty(record.All(context.Layout));
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>
    /// What hosts keep of the trees that were in a directory - or at it - is removed by those trees, and forgotten; a copy of
    /// a tree beside it stays, and so does one of a tree still there, said; and where none is recorded of one there, no host
    /// is asked.
    /// </summary>
    [Fact]
    public async Task TheCopiesOfTreesThatWereInADirectory_AreRemoved_AndNoOthers()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo");
        var run = OrchestratorLayout.Of(context.Layout, "o1");
        var beside = OrchestratorLayout.Of(context.Layout, "o10").RerunCopy(null);
        var standing = Directory.CreateDirectory(run.RerunCopy("there")).FullName;

        Directory.CreateDirectory(Path.GetDirectoryName(beside)!);

        foreach (var (name, tree) in new[] { ("rerun", run.RerunCopy(null)), ("xa", run.RerunCopy("xa")), ("there", standing), ("beside", beside) })
        {
            var entry = new HostCopyEntry(name, Pi.ToString(), onPi + HostCopies.WorktreeSuffix + name, tree);
            await Local(harness).CreateRootAsync(entry.Path, CopyMark.Complete, token);
            record.Claim(context.Layout, entry);
        }

        var inspector = new RecordingInspector(Answering);
        var remover = new HostCopyRemover(inspector, new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);

        Assert.Empty((await remover.RemoveUnderAsync(context, OrchestratorLayout.Of(context.Layout, "o2").Directory, new RemovalRecords(), token)).Lines);
        Assert.Empty(inspector.Inspected);

        // One tree by its own place, as what made it takes it away.
        Assert.Single((await remover.RemoveUnderAsync(context, run.RerunCopy("xa"), new RemovalRecords(), token)).Lines);
        Assert.Equal(["beside", "rerun", "there"], record.All(context.Layout).Select(entry => entry.Worktree).Order(StringComparer.Ordinal));

        // Interrupted before any was asked about, how many are left is said, and what removes them; each stays recorded.
        Assert.Equal(
            ["the interruption came before 2 copy(ies) on hosts could be asked about, still recorded: 'dssharness clean --gone-copies' removes what is left"],
            await Service(harness, new HashSet<HostId> { Pi }).RemoveCopiesOnHostsAsync(context, run.Directory, new RemovalRecords(), new CancellationToken(canceled: true)));
        Assert.Equal(["beside", "rerun", "there"], record.All(context.Layout).Select(entry => entry.Worktree).Order(StringComparer.Ordinal));

        var removed = await remover.RemoveUnderAsync(context, run.Directory, new RemovalRecords(), token);

        Assert.Equal(HarnessExit.Success, removed.ExitCode);
        Assert.Contains($"ssh pi: left '{onPi}.worktree-there' in place: the worktree at '{standing}' is there again", removed.Lines);
        Assert.Equal(["beside", "there"], record.All(context.Layout).Select(entry => entry.Worktree).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(onPi + ".worktree-rerun"));
        Assert.True(Directory.Exists(onPi + ".worktree-beside"));
    }

    /// <summary>
    /// A worktrees root kept on another disk through a link names an agent's copy alike whether the tree is spelt
    /// through the link, as a leg is configured, or where it leads, as git names the tree a command runs in.
    /// </summary>
    [Fact]
    public void AnAgentsCopy_IsNamedAlike_ThroughALinkedRootAndWhereItLeads()
    {
        using var temp = new TempDirectory();
        var target = Directory.CreateDirectory(temp.Combine("elsewhere", "trees", "o1", "api")).Parent!.Parent!.FullName;
        var root = temp.Combine(".worktrees");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(root, target));

        Assert.Equal("o1--api", HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, Path.Combine(root, "o1", "api"), StringComparison.OrdinalIgnoreCase));
        Assert.Equal("o1--api", HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, Path.Combine(target, "o1", "api"), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A root reached through a link above it - not itself one - names an agent's copies by the agent's address all the same.</summary>
    [Fact]
    public void AnAgentsCopy_IsNamedForItsAddress_ThroughALinkAboveTheRoot()
    {
        using var temp = new TempDirectory();
        var target = Directory.CreateDirectory(temp.Combine("real-out", "wt", "o1", "api")).Parent!.Parent!.Parent!.FullName;
        var linked = temp.Combine("out");

        TestLinks.OrSkip(() => TestLinks.DirectoryLink(linked, target));

        var root = Path.Combine(linked, "wt");
        Assert.Equal("o1--api", HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, Path.Combine(target, "wt", "o1", "api"), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A worktrees root whose walk meets a place it cannot see past - a link in a directory this user may not look in - is
    /// raised as a tree's copy is named, naming the place: never named as though the tree were under no root of the
    /// configuration's. Linux and macOS, where a directory's mode keeps this user out; one who looks past it, as root does,
    /// skips the test.
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void AWorktreesRootUntoldPastAPlace_IsRaisedAsACopyIsNamed_NeverNamedAsUnderNoRoot()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user out on Linux and macOS alone.");

        using var temp = new TempDirectory();
        var real = LinkPaths.Resolve(temp.Path);
        var locked = temp.Combine("locked");
        var root = Path.Combine(locked, "trees");
        var tree = Directory.CreateDirectory(temp.Combine("target", "o1", "api")).FullName;

        Directory.CreateSymbolicLink(Path.Combine(Directory.CreateDirectory(locked).FullName, "trees"), temp.Combine("target"));
        File.SetUnixFileMode(locked, UnixFileMode.UserRead);

        try
        {
            Assert.SkipWhen(Directory.Exists(root), "This user reads past a directory's permissions.");
            Assert.Equal(
                $"Where '{root}' leads cannot be told past '{Path.Combine(real, "locked")}', which is a directory this process may not look up 'trees' in, so whether a link is there cannot be told.",
                Assert.Throws<UntoldPathException>(() => HostCopies.NameOf(new HarnessLayout(temp.Path, temp.Path), root, tree, StringComparison.Ordinal)).Message);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void AHostDeclaringNoRepositoryPath_HasNowhereToKeepACopy()
    {
        var refusal = Assert.Throws<HarnessException>(() => HostCopies.RepositoryPathOf(new HarnessContext(new HarnessLayout("/repo", "/repo"), new HarnessConfig()), Pi));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.Contains("ssh pi declares no repositoryPath", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where a host keeps this machine's copies is one answer: the REPOSITORY_PATH its item's .env sets, over config.json's
    /// repositoryPath, said as written with what set it; config.json's where the item sets none; and, where the item cannot
    /// be read, not known - the host unavailable, never config.json's in its place, where a sync would write and a clean or
    /// a removal delete what that item's user keeps there. A worktree's copy is beside whichever it is.
    /// </summary>
    [Theory]
    [InlineData("item", "~/mine/repo", "REPOSITORY_PATH in '.harness-config/sshItems/pi/.env'")]
    [InlineData("none", "/home/pi/repo", "repositoryPath in '.harness-config/config.json'")]
    [InlineData("unread", null, null)]
    public void WhereAHostKeepsItsCopies_IsTheItemsOverConfigJsons_AndNotKnownWhereTheItemCannotBeRead(string @case, string? path, string? from)
    {
        var secrets = Substitute.For<DssHarness.Core.Secrets.IHostSecretsStore>();
        secrets.ReadFacts(Arg.Any<HarnessLayout>(), Pi).Returns(@case switch
        {
            "item" => new DssHarness.Core.Secrets.ItemFacts { File = ".harness-config/sshItems/pi/.env", Present = true, RepositoryPath = "~/mine/repo" },
            "none" => new DssHarness.Core.Secrets.ItemFacts { File = ".harness-config/sshItems/pi/.env", Present = true },
            _ => new DssHarness.Core.Secrets.ItemFacts { File = ".harness-config/sshItems/pi/.env", Present = true, Problem = "other users can change '.harness-config/sshItems/pi/.env'" },
        });
        var root = Path.GetFullPath("/repo");
        var layout = new HarnessLayout(root, root);
        var context = new HarnessContext(
            layout,
            new HarnessConfig { Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } } })
        {
            HostItems = DssHarness.Core.Secrets.HostItems.Reading(secrets, layout),
        };

        if (path is null)
        {
            var unknown = Assert.Throws<HarnessException>(() => HostCopies.RepositoryOf(context, Pi));

            Assert.Equal(HarnessExit.HostUnavailable, unknown.ExitCode);
            Assert.Equal(
                "Where host ssh pi keeps its copies for this machine is not known, since its item cannot be read: "
                    + "other users can change '.harness-config/sshItems/pi/.env'.",
                unknown.Message);
            return;
        }

        var worktree = Path.Combine(layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), "feature");
        var place = HostCopyPlace.Of(context, Pi, worktree, StringComparison.Ordinal);

        Assert.Equal(new HostRepositoryPath(path, from!), HostCopies.RepositoryOf(context, Pi));
        Assert.Equal(path + ".worktree-feature", place.Copy);
        Assert.Equal($"keeps this tree's copy at '{path}.worktree-feature', beside '{path}', as {from} sets", place.Describe());
        Assert.Equal($"keeps this tree's copy at '{path}', as {from} sets", HostCopyPlace.Of(context, Pi, root, StringComparison.Ordinal).Describe());
    }

    /// <summary>
    /// The record keeps each copy once, answers for one name at a time, and forgets a copy once; it is kept in the main
    /// checkout in a directory that keeps itself out of git; and it is refused where it cannot be read, as the run
    /// lock is, rather than read as empty, which would forget every copy it held.
    /// </summary>
    [Fact]
    public async Task TheRecord_KeepsEachCopyOnce_InADirectoryGitNeverSees_AndIsRefusedWhereItCannotBeRead()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var feature = Entry("/home/dev/repo.worktree-feature", Tree(temp, "feature"));
        var other = new HostCopyEntry("other", "wsl Example-Linux", "~/repo.worktree-other", Tree(temp, "other"));

        Assert.Null(record.Claim(layout, feature));
        Assert.Null(record.Claim(layout, feature));
        Assert.Null(record.Claim(layout, other));

        Assert.Equal([feature], record.Of(layout, "feature"));
        Assert.Equal(HarnessLayout.SelfIgnoreRule, File.ReadAllText(layout.HostCopiesIgnoreFile));
        Assert.Equal(temp.Combine(".harness-config", "host-copies", HostCopyRecord.FileName), HostCopyRecord.PathOf(layout));

        record.Forget(layout, [feature]);

        Assert.Empty(record.Of(layout, "feature"));
        Assert.Equal([other], record.Of(layout, "other"));

        File.WriteAllText(HostCopyRecord.PathOf(layout), "not json");

        var refusal = Assert.Throws<HarnessException>(() => record.Of(layout, "other"));
        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains("Delete it to forget the copies it records", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy is claimed for one tree: while another worktree kept under the same name still exists, a claim for the
    /// same copy is answered with that worktree and records nothing, as the two would sync over each other; once it
    /// is seen to be gone, its entry is taken over. One whose tree cannot be looked at - the directory it was in is not
    /// there either, as on a drive not mounted - is never taken over: the claim is answered with it, and why.
    /// </summary>
    [Fact]
    public async Task AClaim_IsRefusedWhileAnotherWorktreeOfTheNameExists_AndTakesOverOneThatIsGone()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var first = Tree(temp, "one", "feature");
        var second = Tree(temp, "two", "feature");
        var unseen = temp.Combine("unmounted", "feature");
        var theFirsts = Entry("/home/dev/repo.worktree-feature", first);
        var theSeconds = Entry("/home/dev/repo.worktree-feature", second);

        Assert.Null(record.Claim(layout, theFirsts));
        Assert.Equal(new RecordedHolder(first, TreeLook.There), record.Claim(layout, theSeconds));
        Assert.Equal([theFirsts], record.Of(layout, "feature"));

        Directory.Delete(first);

        Assert.Null(record.Claim(layout, theSeconds));
        Assert.Equal([theSeconds], record.Of(layout, "feature"));

        // Written by a claim from a tree on a drive that is now gone from this machine, as a record shared by two sides is.
        File.WriteAllText(
            HostCopyRecord.PathOf(layout),
            JsonSerializer.Serialize(new { copies = new[] { Entry("/home/dev/repo.worktree-feature", unseen) } }, JsonStateFile.Options));

        Assert.Equal(
            new RecordedHolder(unseen, TreeLook.Untold($"'{temp.Combine("unmounted")}', which it was in, is not there either: a volume or a share it was on may not be mounted")),
            record.Claim(layout, theSeconds));
        Assert.Equal(unseen, Assert.Single(record.Of(layout, "feature")).Tree);
    }

    /// <summary>
    /// Legs of one worktree synced to several hosts at once record their copies at once, and none is lost: each
    /// change is made under the record's machine-wide lock, on what the one before it wrote.
    /// </summary>
    [Fact]
    public async Task CopiesRecordedAtOnce_AreAllKept()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var tree = Tree(temp, "feature");
        var entries = Enumerable.Range(0, 8)
            .Select(index => new HostCopyEntry("feature", $"ssh host{index}", "/home/dev/repo.worktree-feature", tree))
            .ToList();

        await Task.WhenAll(entries.Select(entry => Task.Run(() => record.Claim(layout, entry), TestContext.Current.CancellationToken)));

        Assert.Equal(entries.ToHashSet(), record.Of(layout, "feature").ToHashSet());
    }

    /// <summary>
    /// The far side removes a whole copy only where the harness made it: one it took over was somebody's directory
    /// first, and one with no mark of the harness's is nothing it knows it may remove - unless it holds nothing at
    /// all, as a removal whose last step failed leaves it, when there is nothing in it anybody could lose.
    /// </summary>
    [Theory]
    [InlineData("made", CopyRemoval.Removed, false)]
    [InlineData("taken over", CopyRemoval.Adopted, true)]
    [InlineData("taken over, and finished", CopyRemoval.Adopted, true)]
    [InlineData("unmarked", CopyRemoval.NotACopy, true)]
    [InlineData("left empty", CopyRemoval.Removed, false)]
    [InlineData("absent", CopyRemoval.Absent, false)]
    public async Task TheFarSide_RemovesACopyOnlyWhereTheHarnessMadeIt(string what, CopyRemoval expected, bool stays)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var transport = Local(harness);
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");

        switch (what)
        {
            case "made":
                await transport.CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
                break;
            case "taken over":
                await transport.CreateRootAsync(copy, CopyMark.AdoptionStopped, cancellationToken);
                break;
            case "taken over, and finished":
                await transport.CreateRootAsync(copy, CopyMark.AdoptionStopped, cancellationToken);
                await transport.CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
                break;
            case "unmarked":
                Directory.CreateDirectory(copy);
                File.WriteAllText(Path.Combine(copy, "work.txt"), "somebody's");
                break;
            case "left empty":
                Directory.CreateDirectory(Path.Combine(copy, HarnessLayout.DirectoryName));
                break;
        }

        Assert.Equal(expected, (await transport.RemoveCopyAsync(copy, cancellationToken)).As);
        Assert.Equal(stays, Directory.Exists(copy));
    }

    /// <summary>
    /// A host's removal of a tree's copy asks the copy's own lock and that of every leg copy kept in it in one question, which
    /// reads this machine's record of the places of hosts' copies once, however many leg copies there are - never once for each,
    /// which grows the work as the copies times the record's entries. Red where each copy's lock is asked apart, each with its
    /// own reading of the record (LocalSyncTransport.HeldByRuns through LegCopies.HeldInIt).
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ATreesCopyGoing_ReadsTheRecordOfPlacesOnce_HoweverManyLegCopiesItKeeps(int legs)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var tree = temp.Combine("hosts", "repo");
        await Local(harness).CreateRootAsync(tree, CopyMark.Complete, cancellationToken);

        foreach (var key in new[] { "357e24c", "357e24d", "357e24e" }.Take(legs))
        {
            await Local(harness).CreateRootAsync(HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, key), CopyMark.Complete, cancellationToken);
        }

        var record = harness.HostCopyRecord();
        var disk = new RunLockTests.KindsAsked(harness.FileSystem, [Path.GetFullPath(record)]);
        var transport = new LocalSyncTransport(
            disk,
            new ManifestBuilder(disk, harness.Platform),
            harness.GitClient,
            harness.Platform,
            harness.Windows,
            new Claims(),
            new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord));

        Assert.Equal(CopyRemoval.Removed, (await transport.RemoveCopyAsync(tree, cancellationToken)).As);
        Assert.Equal((false, 1), (Directory.Exists(tree), disk.Count(record)));
    }

    /// <summary>
    /// A removal that stops part way - here, a directory the disk will not let go of - fails by name, and leaves what
    /// is left still marked as the harness's, because the marker goes last: asking again, once nothing holds it,
    /// removes the rest, where a remainder left unmarked would have to be left in place as somebody's. However the
    /// host's configuration spells the copy: a listing spells what it holds as the root was spelt, where a path built
    /// from the root is spelt as the machine spells one.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyWhoseRemovalStopsPartWay_StaysMarked_AndAskingAgainRemovesTheRest(bool speltOtherwise)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(Path.Combine(copy, "build"));
        File.WriteAllText(Path.Combine(copy, "build", "held.o"), "held open");
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");

        var root = !speltOtherwise ? copy
            : OperatingSystem.IsWindows() ? copy.Replace('\\', '/')
            : copy.Insert(copy.LastIndexOf('/'), "/");

        var failed = await Assert.ThrowsAsync<HarnessException>(
            () => Local(harness, new HoldsOpen(harness.FileSystem, "build")).RemoveCopyAsync(root, cancellationToken));

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Contains($"'{root}' could not be removed whole", failed.Message, StringComparison.Ordinal);

        var aside = RemovalAside.Of(copy);

        Assert.Contains($"what is left of it, at '{aside}', is still marked as the harness's copy", failed.Message, StringComparison.Ordinal);
        Assert.Equal((false, true), (Directory.Exists(copy), File.Exists(Path.Combine(aside, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName))));

        // What its dry run finds, the copy itself gone: what is left of it, as a copy the harness made.
        var read = await Local(harness).ReadMarkerAsync(root, weigh: true, cancellationToken);

        Assert.Equal(LeftAside(aside, CopyOrigin.Made, new CopyHolding(Bytes: harness.FileSystem.DirectorySize(aside))), read);

        // What it frees is added up as it goes, by no measure before it.
        var held = harness.FileSystem.DirectorySize(aside);
        var weighs = new Weighs(harness.FileSystem);

        Assert.Equal(new CopyRemoved(CopyRemoval.Removed, held), await Local(harness, weighs).RemoveCopyAsync(root, cancellationToken));
        Assert.Empty(weighs.Weighed);
        Assert.Equal((false, false), (Directory.Exists(copy), Directory.Exists(aside)));
    }

    /// <summary>
    /// What an earlier removal of a copy left aside, whose files cannot be counted, is said so with why where the copy is
    /// weighed alone - beside a copy made again since, whose own size is no answer for both, and where the aside is all there
    /// is. Red where the aside's count that failed is left out of the answer, or read as nothing.
    /// </summary>
    /// <param name="besideACopy">Whether a copy stands at the name again, beside what was left of the former.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatARemovalLeftAside_ThatCannotBeCounted_IsSaidWithWhy_BesideACopyAndAlone(bool besideACopy)
    {
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var copy = hosts.Combine("srv", "repo") + ".worktree-alpha";
        var aside = RemovalAside.Of(copy);

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        Directory.Move(copy, aside);

        if (besideACopy)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        var read = await Local(harness, new CannotWeigh(harness.FileSystem, aside, denied: true)).ReadMarkerAsync(copy, weigh: true, cancellationToken);

        var why = new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say.");
        var left = LeftAside(aside, CopyOrigin.Made, new CopyHolding(Unmeasured: why));

        Assert.Equal(
            besideACopy ? new CopyMarkerRead(CopyOrigin.Made) { Holds = new CopyHolding(Bytes: harness.FileSystem.DirectorySize(copy)), Aside = left.Aside } : left,
            read);

        // Its own size is no answer for both.
        Assert.Equal(((long?)null, why), read.Together);
    }

    /// <summary>
    /// A copy whose runs directory and sync pieces directory - where the file of its tree's origin is kept, which goes last
    /// with the marker - are links to directories outside it is removed with nothing past either link deleted: each link is
    /// removed as itself, never gone into for what is kept below it, so a shared log disk's runs and whatever the other link
    /// leads to stay whole.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseRunsAndSyncPiecesAreLinks_IsRemoved_LeavingWhatEachLeadsToWhole()
    {
        using var hosts = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        await Local(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), null, cancellationToken);
        var logs = outside.Combine("logs");
        var shared = outside.Combine("shared");
        Directory.CreateDirectory(logs);
        Directory.CreateDirectory(shared);
        File.WriteAllText(Path.Combine(logs, "another-checkouts-run.log"), "kept");
        File.WriteAllText(Path.Combine(shared, "another-checkouts-piece"), "kept");
        TestLinks.DirectoryLink(Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.RunsDirectoryName), logs);
        TestLinks.DirectoryLink(Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName), shared);

        Assert.Equal(CopyRemoval.Removed, (await Local(harness).RemoveCopyAsync(copy, cancellationToken)).As);

        Assert.False(Directory.Exists(copy));
        Assert.Equal(
            [Path.Combine(logs, "another-checkouts-run.log"), Path.Combine(shared, "another-checkouts-piece")],
            [.. Directory.GetFiles(logs), .. Directory.GetFiles(shared)]);
    }

    /// <summary>
    /// A copy whose sync pieces directory - where the file of its tree's origin is kept, so the removal goes into it - is
    /// swapped for a link to a directory outside it once it was looked at and before it is listed is removed with nothing
    /// past the link deleted: the removal goes down through the directory it holds, never by its path looked up again, so the
    /// link is removed as itself. Red where the removal lists a directory by its path after it looked at it.
    /// </summary>
    [Fact]
    public async Task ACopysDirectorySwappedForALinkAsItIsRemoved_IsNeverFollowed()
    {
        using var hosts = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        await Local(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), null, cancellationToken);
        Directory.CreateDirectory(Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName));
        File.WriteAllText(Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName, "a-piece"), "removed");
        File.WriteAllText(outside.Combine("another-checkouts-piece"), "kept");

        // Where it is as its removal lists it: in the copy's aside.
        var pieces = Path.Combine(RemovalAside.Of(copy), HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName);
        var swap = new SwappedForALink(pieces, outside.Path);

        Assert.Equal(CopyRemoval.Removed, (await Local(harness, new SwappedAsListed(harness.FileSystem, swap, pieces)).RemoveCopyAsync(copy, cancellationToken)).As);

        Assert.True(swap.Swapped);
        Assert.False(Directory.Exists(copy));
        Assert.Equal([outside.Combine("another-checkouts-piece")], Directory.GetFiles(outside.Path));
    }

    /// <summary>
    /// A copy whose sync pieces directory - on the way to the file of its tree's origin, which the removal keeps to last, so it
    /// goes into it - has a volume mounted on it is refused there, naming it, with nothing on the volume removed and the marker
    /// still standing: the removal goes into a directory on that way as every removal goes into one
    /// (<see cref="HeldDirectory.BelowToEmpty(HeldName)"/>), never into a volume mounted there. Gone into by its name alone, the volume
    /// was emptied of all but the origin. No test may mount a volume, so the system's answer is stood in for, for that one
    /// ordinary directory of the copy.
    /// </summary>
    [Fact]
    public async Task ACopyWithAVolumeMountedOnTheWayToItsMarker_IsRefusedThere_NothingOnTheVolumeRemoved()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        await Local(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), null, cancellationToken);
        var made = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName);
        Directory.CreateDirectory(made);
        File.WriteAllText(Path.Combine(made, "the-volumes"), "kept");

        // Where each is as its removal goes: in the copy's aside.
        var aside = RemovalAside.Of(copy);
        var pieces = Path.Combine(aside, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName);
        var precious = Path.Combine(pieces, "the-volumes");
        var marker = Path.Combine(aside, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Local(harness, new MountedAt(harness.FileSystem, pieces)).RemoveCopyAsync(copy, cancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, $"'{copy}' could not be removed whole: '{pieces}' is never gone into: {HeldDirectory.MountedThere}. "
                + $"Its marker goes last, so what is left of it, at '{aside}', is still marked as the harness's copy, or holds nothing at all, and asking "
                + "again removes it once nothing holds it."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(("kept", true), (File.ReadAllText(precious), File.Exists(marker)));
    }

    /// <summary>
    /// The real file system, whose held directories say a volume is mounted on <paramref name="mounted"/>, an ordinary
    /// directory: what a removal would destroy, going into it, is a test's own scratch files.
    /// </summary>
    private sealed class MountedAt(IFileSystem inner, string mounted) : PassThroughFileSystem(inner)
    {
        private readonly Native _native = new(mounted);

        public override HeldDirectory Hold(string anchor, string held, bool make, string? asked = null)
            => HeldDirectory.Hold(_native, anchor, held, make, asked);

        private sealed class Native(string mounted) : PassThroughNative
        {
            public override bool IsMountedOn(Microsoft.Win32.SafeHandles.SafeFileHandle parent, Microsoft.Win32.SafeHandles.SafeFileHandle child, string path)
                => string.Equals(Path.GetFullPath(path), Path.GetFullPath(mounted), StringComparison.Ordinal) || base.IsMountedOn(parent, child, path);
        }
    }

    /// <summary>Makes <paramref name="directory"/> a link to <paramref name="target"/> once, the directory moved aside to its name with <c>-was</c> after it.</summary>
    /// <param name="directory">The directory, absolute.</param>
    /// <param name="target">Where the link leads, absolute.</param>
    private sealed class SwappedForALink(string directory, string target)
    {
        public bool Swapped { get; private set; }

        public void Swap()
        {
            if (!Swapped)
            {
                Swapped = true;
                Directory.Move(directory, directory + "-was");
                TestLinks.DirectoryLink(directory, target);
            }
        }
    }

    /// <summary>
    /// The real file system, whose <paramref name="directory"/> is swapped for a link (<paramref name="swap"/>) once it was looked
    /// at and before it is listed: as the directory it is in is listed through its handle, or as it is listed by its path.
    /// </summary>
    private sealed class SwappedAsListed(IFileSystem inner, SwappedForALink swap, string directory) : PassThroughFileSystem(inner)
    {
        private readonly Native _native = new(swap, Path.GetDirectoryName(directory)!);

        public override HeldDirectory Hold(string anchor, string held, bool make, string? asked = null)
            => HeldDirectory.Hold(_native, anchor, held, make, asked);

        public override IEnumerable<string> EnumerateDirectories(string path)
        {
            if (string.Equals(path, directory, StringComparison.Ordinal))
            {
                swap.Swap();
            }

            return base.EnumerateDirectories(path);
        }

        private sealed class Native(SwappedForALink swap, string above) : PassThroughNative
        {
            public override IReadOnlyList<HeldName> Entries(Microsoft.Win32.SafeHandles.SafeFileHandle directory, string path)
            {
                var entries = base.Entries(directory, path);

                if (string.Equals(path, above, StringComparison.Ordinal))
                {
                    swap.Swap();
                }

                return entries;
            }
        }
    }

    /// <summary>
    /// A sync that finishes a copy whose sync pieces directory is a link - where the file of its tree's origin is kept, and
    /// the ignore file written before it, which no write into a copy reaches through a link - is refused once, naming the
    /// first file asked for there and the link, and leaves the copy's marker as it was: never the marker named, whose place
    /// is not what was refused.
    /// </summary>
    [Fact]
    public async Task AnOriginWhoseDirectoryIsALink_IsRefused_NamingItAndTheLink()
    {
        using var hosts = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        await Local(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), null, cancellationToken);
        var link = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName);
        TestLinks.DirectoryLink(link, outside.Path);
        var ignore = Path.Combine(link, ".gitignore");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Local(harness).MarkFinishedAsync(
            copy,
            new CopyReading("20261219-101600-2b3c4d5e", null, 0),
            new CopiedFrom("/mnt/d/work/repo", "a-machine", @"D:\work\repo"),
            cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"'{ignore}', which keeps the sync pieces of the copy '{copy}' out of its git, could not be written: "
                + $"'{ignore}' is reached through the link '{link}', which the tool never follows in a place an isolated process writes."),
            (refused.ExitCode, refused.Message));
        Assert.Null((await Local(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From);
        Assert.Empty(Directory.GetFiles(outside.Path));
    }

    /// <summary>
    /// A sync whose copy's sync pieces ignore file cannot be written - a directory in its place - is refused naming that file,
    /// never the file of its tree's origin, which it never reached: the origin is left as it was, still naming the marker it
    /// was written for, so the copy's tree is still told by its machine and place.
    /// </summary>
    [Fact]
    public async Task AnIgnoreFileThatCannotBeWritten_IsRefusedNamingIt_AndLeavesTheOriginAsItWas()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        var first = new CopiedFrom("/mnt/d/work/repo", "a-machine", @"D:\work\repo");
        await Local(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), first, cancellationToken);
        var ignore = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName, ".gitignore");
        File.Delete(ignore);
        Directory.CreateDirectory(ignore);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Local(harness).MarkFinishedAsync(
            copy,
            new CopyReading("20261219-101600-2b3c4d5e", null, 0),
            new CopiedFrom("/mnt/e/other/repo", "another-machine", @"E:\other\repo"),
            cancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{ignore}', which keeps the sync pieces of the copy '{copy}' out of its git, could not be written: ", refused.Message, StringComparison.Ordinal);
        Assert.Equal(first, (await Local(harness).InspectAsync(copy, cancellationToken: cancellationToken)).From);
    }

    /// <summary>
    /// A sync finishing a copy named from this machine's home, as a host's repositoryPath is, writes the file of its tree's
    /// origin and the ignore file before it where this machine keeps the copy - each spelt through the one place a copy's
    /// marker lives - so the copy reads back as the same tree's and its sync pieces stay out of its git. Red where the ignore
    /// file is spelt from the path as configured, which names a directory called <c>~</c>.
    /// </summary>
    [Fact]
    public async Task ACopyNamedFromHome_HasItsOriginAndItsIgnoreFileWrittenWhereThisMachineKeepsIt()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.SkipWhen(home.Length == 0, "this account has no home, so no path is read from one");

        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var hosts = InHome(home, harness.Platform.PathComparison);

        Assert.SkipWhen(hosts is null, $"nothing can be kept in this account's home, '{home}', so no path is read from one");
        var copy = hosts.Combine("repo.worktree-feature");
        var spelt = "~" + copy[home.Length..].Replace('\\', '/');
        var from = new CopiedFrom("/mnt/d/work/repo", "a-machine", @"D:\work\repo");

        await Local(harness).MarkFinishedAsync(spelt, new CopyReading("20261219-101500-1a2b3c4d", null, 0), from, cancellationToken);

        var pieces = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName);

        Assert.StartsWith("~/", spelt, StringComparison.Ordinal);
        Assert.Equal(HarnessLayout.SelfIgnoreRule, File.ReadAllText(Path.Combine(pieces, ".gitignore")));
        Assert.True(File.Exists(Path.Combine(pieces, LocalSyncTransport.MarkerFileName + "." + LocalSyncTransport.OriginKind)));
        Assert.Equal(from, (await Local(harness).InspectAsync(spelt, cancellationToken: cancellationToken)).From);
    }

    /// <summary>
    /// A marker naming neither a machine nor a place has the file of its origin removed, and a link on that file's way is
    /// refused as a removal is, naming the file and the link: the file may not be there, and nothing was being written - it
    /// was refused as one that could not be written.
    /// </summary>
    [Fact]
    public async Task AnOriginRemovedThroughALink_IsRefusedAsARemoval_NamingItAndTheLink()
    {
        using var hosts = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        await Local(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), null, cancellationToken);
        var link = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName);
        TestLinks.DirectoryLink(link, outside.Path);
        var origin = Path.Combine(link, LocalSyncTransport.MarkerFileName + "." + LocalSyncTransport.OriginKind);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Local(harness).MarkFinishedAsync(
            copy,
            new CopyReading("20261219-101600-2b3c4d5e", null, 0),
            null,
            cancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"'{origin}', which records the machine of the tree '{copy}' is a copy of and its place on Windows, could not be removed: "
                + $"'{origin}' is reached through the link '{link}', which the tool never follows in a place an isolated process writes."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(Directory.GetFiles(outside.Path));
    }

    /// <summary>
    /// The file of a copy's tree's origin, kept for its marker in the copy's sync pieces directory, goes last with the marker:
    /// a removal that stops part way in that very directory - a piece of a file a sync was bringing in held there - leaves
    /// both, so what is left still reads as the copy of the same tree of the same machine, and asking again removes the rest.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseRemovalStopsInItsSyncPiecesDirectory_KeepsItsMarkersOrigin_AndAskingAgainRemovesTheRest()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        var copied = new CopiedFrom("/mnt/d/work/repo", "a-machine", @"D:\work\repo");
        await Local(harness).MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), copied, cancellationToken);
        var piece = Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncPiecesDirectoryName, "piece-1");
        Directory.CreateDirectory(piece);
        File.WriteAllText(Path.Combine(piece, "part"), "held open");

        var failed = await Assert.ThrowsAsync<HarnessException>(
            () => Local(harness, new HoldsOpen(harness.FileSystem, Path.GetFileName(piece))).RemoveCopyAsync(copy, cancellationToken));

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Equal(copied, (await Local(harness).InspectAsync(RemovalAside.Of(copy), cancellationToken: cancellationToken)).From);

        Assert.Equal(CopyRemoval.Removed, (await Local(harness).RemoveCopyAsync(copy, cancellationToken)).As);
        Assert.Equal((false, false), (Directory.Exists(copy), Directory.Exists(RemovalAside.Of(copy))));
    }

    /// <summary>
    /// Two whole paths of this system are one tree where each leads to one directory - the same path, one with a separator
    /// at its end, one through a link to the other, a junction on Windows - and two where they lead to two: compared by where
    /// each leads, by the one rule (<see cref="PathContainment.LeadToOnePlace"/>), never by asking again which tree each is,
    /// which named each as it was and asked again without end, nor on Windows by the spelling of each place, which took a
    /// tree reached through a junction for another tree.
    /// </summary>
    [Fact]
    public void TwoWholePathsOfThisSystem_AreOneTree_WhereEachLeadsToOneDirectory()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = Record(harness);
        var tree = temp.Combine("repo");
        var other = temp.Combine("other");
        var link = temp.Combine("through");
        Directory.CreateDirectory(tree);
        Directory.CreateDirectory(other);
        TestLinks.DirectoryLink(link, tree);

        Assert.Equal(
            (true, true, true, false, false),
            (record.SameTree(tree, tree), record.SameTree(tree, tree + "/"), record.SameTree(link, tree), record.SameTree(tree, other), record.SameTree(link, other)));
    }

    /// <summary>
    /// A whole path whose way cannot be walked for a reason that names no place - its links lead round - is never a failure
    /// of the record: it is keyed by its spelling, saying why, one tree with that spelling alone and with no walked tree.
    /// </summary>
    [Fact]
    public void ATreeWhoseWayCannotBeWalked_IsToldByItsSpellingAlone_SayingWhy()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = Record(harness);
        var round = temp.Combine("round");
        var back = temp.Combine("back");
        var tree = temp.Combine("repo");
        Directory.CreateDirectory(tree);
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(round, back));
        Directory.CreateSymbolicLink(back, round);
        var unwalkable = Path.Combine(round, "feature");

        Assert.Equal(
            (true, false, false),
            (record.SameTree(unwalkable, unwalkable), record.SameTree(unwalkable, Path.Combine(back, "feature")), record.SameTree(unwalkable, tree)));
        Assert.False(string.IsNullOrWhiteSpace(record.KeyOf(unwalkable)?.Unwalkable));
        Assert.Null(record.KeyOf(tree)?.Unwalkable);
    }

    /// <summary>
    /// A listing tells each tree once - each listed worktree's and each recorded entry's walked once - and matches them by
    /// which tree each is, looked up: the walks it takes grow alike for each ten worktrees and entries more, never by one for
    /// each pair of them, which walked both trees of every pair and made a listing of many copies of many worktrees slow
    /// as their product - and so for entries that share one name, each another tree's.
    /// </summary>
    [Fact]
    public async Task AListingOfManyCopies_WalksEachTreeOnce()
    {
        var token = TestContext.Current.CancellationToken;

        async Task<int> WalksFor(int count, bool oneName = false)
        {
            using var temp = new TempDirectory();
            using var hosts = new TempDirectory();
            var harness = await PrepareAsync(temp, hosts.Path);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
            var record = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);
            var worktrees = new List<WorktreeListing>();

            // The directory the gone trees were made in stands, so each is seen gone, never untold.
            Directory.CreateDirectory(temp.Combine("gone"));

            for (var at = 0; at < count; at++)
            {
                worktrees.Add(new WorktreeListing($"w{at}", null) { Path = Directory.CreateDirectory(temp.Combine("trees", $"w{at}")).FullName });
                record.Claim(context.Layout, new HostCopyEntry(oneName ? "e" : $"e{at}", Pi.ToString(), hosts.Combine($"copy-{at}"), temp.Combine("gone", $"e{at}")));
            }

            var disk = new CountingWalks(harness.FileSystem);
            var lister = new HostCopyLister(harness.ContextLoader, new RecordingInspector(Answering), new LocalHosts(harness, disk), disk, harness.Platform);
            var listing = await lister.ListAsync(temp.Path, worktrees, askHosts: false, token);

            Assert.Equal(count, listing.Gone.Count);
            return disk.Walks;
        }

        // From ten on: with none there is no record, whose own place is walked once to take its mutex wherever one stands.
        var ten = await WalksFor(10);
        var twenty = await WalksFor(20);

        Assert.Equal(twenty - ten, await WalksFor(30) - twenty);

        // Entries sharing one name, each another tree's, are gathered by lookup too, never compared pairwise.
        var shared = await WalksFor(10, oneName: true);
        var sharedTwenty = await WalksFor(20, oneName: true);

        Assert.Equal(sharedTwenty - shared, await WalksFor(30, oneName: true) - sharedTwenty);
    }

    /// <summary>
    /// A removal of many copies reads the record again once, when it holds every copy it removes, and forgets every one gone
    /// in one write: the record is read alike for ten copies and for twenty, never once more and written once more for each
    /// copy, which made a clean of many gone copies slow as the square of the record.
    /// </summary>
    [Fact]
    public async Task ARemovalOfManyCopies_ReadsTheRecordAgainOnce_AndForgetsThemInOneWrite()
    {
        var token = TestContext.Current.CancellationToken;

        async Task<int> ReadsFor(int count)
        {
            using var temp = new TempDirectory();
            using var hosts = new TempDirectory();
            var harness = await PrepareAsync(temp, hosts.Path);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
            var record = Record(harness);
            var onPi = hosts.Combine("pi", "repo");

            for (var at = 0; at < count; at++)
            {
                var entry = new HostCopyEntry($"e{at}", Pi.ToString(), onPi + $".worktree-e{at}", GoneTree(temp, $"e{at}"));
                await Local(harness).CreateRootAsync(entry.Path, CopyMark.Complete, token);
                record.Claim(context.Layout, entry);
            }

            var disk = new CountingRecordReads(harness.FileSystem);
            var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), Lock(harness), disk, harness.Platform);
            var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, token);

            Assert.Equal(count, removed.Lines.Count(line => line.StartsWith("ssh pi: removed its copy at ", StringComparison.Ordinal)));
            Assert.Empty(record.All(context.Layout));
            return disk.Reads;
        }

        Assert.Equal(await ReadsFor(10), await ReadsFor(20));
    }

    /// <summary>
    /// A removal of many copies takes every lock in one change of each lock file - the repository's own and this machine's
    /// record of the holds on hosts' copies - and gives them all back in one change of each: each lock file is read and
    /// written alike for ten copies and for twenty. Taken and given back one copy at a time, each file was read and written
    /// whole once more for each copy, judging every entry the removal had taken before it, slow as the square of the copies.
    /// </summary>
    [Fact]
    public async Task ARemovalOfManyCopies_ChangesEachLockFileOnceToTakeThemAll_AndOnceToGiveThemBack()
    {
        var token = TestContext.Current.CancellationToken;

        async Task<(int Reads, int Writes)> ChangesFor(int count)
        {
            using var temp = new TempDirectory();
            using var hosts = new TempDirectory();
            using var state = new TempDirectory();
            var harness = await PrepareAsync(temp, hosts.Path);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
            var record = Record(harness);
            var onPi = hosts.Combine("pi", "repo");

            for (var at = 0; at < count; at++)
            {
                var entry = new HostCopyEntry($"e{at}", Pi.ToString(), onPi + $".worktree-e{at}", GoneTree(temp, $"e{at}"));
                await Local(harness).CreateRootAsync(entry.Path, CopyMark.Complete, token);
                record.Claim(context.Layout, entry);
            }

            var disk = new CountingLockFiles(harness.FileSystem, context.Layout.LockFile);
            var runLock = new RunLock(disk, harness.Output, harness.Identity, () => state.Combine(RunLock.HostCopiesPrefix + ".json"));
            var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), runLock, disk, harness.Platform);
            var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, token);

            Assert.Equal(count, removed.Lines.Count(line => line.StartsWith("ssh pi: removed its copy at ", StringComparison.Ordinal)));
            Assert.Empty(runLock.Read(context.Layout));
            return (disk.Reads, disk.Writes);
        }

        Assert.Equal(await ChangesFor(10), await ChangesFor(20));
    }

    /// <summary>
    /// The dry run of a removal of many copies asks the lock who holds every copy it would take in one reading of each lock
    /// file - the repository's own and this machine's record of the holds on hosts' copies - and writes neither: each is
    /// read alike for ten copies and for twenty, and the copies held by nobody are measured. Asked one copy at a time, each
    /// file was read whole once more for each copy.
    /// </summary>
    [Fact]
    public async Task ADryRunOfManyCopies_ReadsEachLockFileOnceToAskWhoHoldsThemAll()
    {
        var token = TestContext.Current.CancellationToken;

        async Task<(int Reads, int Writes)> ChangesFor(int count)
        {
            using var temp = new TempDirectory();
            using var hosts = new TempDirectory();
            using var state = new TempDirectory();
            var harness = await PrepareAsync(temp, hosts.Path);
            var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
            var record = Record(harness);
            var onPi = hosts.Combine("pi", "repo");

            for (var at = 0; at < count; at++)
            {
                var entry = new HostCopyEntry($"e{at}", Pi.ToString(), onPi + $".worktree-e{at}", GoneTree(temp, $"e{at}"));
                await Local(harness).CreateRootAsync(entry.Path, CopyMark.Complete, token);
                record.Claim(context.Layout, entry);
            }

            var disk = new CountingLockFiles(harness.FileSystem, context.Layout.LockFile);
            var runLock = new RunLock(disk, harness.Output, harness.Identity, () => state.Combine(RunLock.HostCopiesPrefix + ".json"));
            var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), runLock, disk, harness.Platform);
            var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, token);

            Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (measured.Verdict, measured.ExitCode));
            Assert.Equal(count, record.All(context.Layout).Count);
            return (disk.Reads, disk.Writes);
        }

        var ten = await ChangesFor(10);

        Assert.Equal(0, ten.Writes);
        Assert.Equal(ten, await ChangesFor(20));
    }

    /// <summary>
    /// The dry run of a removal of many copies names, on its own line, the run holding the one copy among them another run
    /// holds - it stays, still recorded, held, as the removal would leave it - and measures each of the others, every line
    /// in the order the copies are recorded: the one reading of the lock that asks who holds them all answers each copy
    /// with its own holder, or none.
    /// </summary>
    [Fact]
    public async Task ADryRunOfManyCopies_NamesTheRunHoldingTheOneHeld_AndMeasuresEachOther()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo");
        var copies = new[] { 0, 1, 2 }.Select(at => new HostCopyEntry($"e{at}", Pi.ToString(), onPi + $".worktree-e{at}", GoneTree(temp, $"e{at}"))).ToList();

        foreach (var copy in copies)
        {
            await Local(harness).CreateRootAsync(copy.Path, CopyMark.Complete, token);
            record.Claim(context.Layout, copy);
        }

        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), harness.RunLock, harness.FileSystem, harness.Platform);

        await using var held = await harness.RunLock.AcquireAsync(context.Layout, HostCopyRemover.RemovalLock(Pi, copies[1].Path, RunId.New()), token);

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, token);

        Assert.Equal(3, measured.Lines.Count);
        Assert.StartsWith($"ssh pi: would remove its copy at '{copies[0].Path}', of the worktree that was at '{copies[0].Tree}', ", measured.Lines[0], StringComparison.Ordinal);
        Assert.StartsWith(
            $"ssh pi: its copy at '{copies[1].Path}' stays, and is still recorded: '{copies[1].Path}' on ssh pi is held by pid ",
            measured.Lines[1],
            StringComparison.Ordinal);
        Assert.StartsWith($"ssh pi: would remove its copy at '{copies[2].Path}', of the worktree that was at '{copies[2].Tree}', ", measured.Lines[2], StringComparison.Ordinal);
        Assert.Equal([CopyLeft.Held], measured.Unfinished);
        Assert.Equal((LegVerdict.RefusedLocked, HarnessExit.Refused), (measured.Verdict, measured.ExitCode));
        Assert.Equal(copies, record.All(context.Layout));
        Assert.All(copies, copy => Assert.True(Directory.Exists(copy.Path)));
    }

    /// <summary>
    /// The dry run of a removal of many copies whose lock cannot be read - a lock file that does not read as one - leaves
    /// each copy it would ask the lock about not yet dealt with, in the failure's code (13), still recorded and still there;
    /// and an entry it would forget before them is still said to be. Raised out of the dry run, the clean's measure ended on
    /// the lock file and the forgotten entry's line was never said.
    /// </summary>
    [Fact]
    public async Task ADryRunOfManyCopiesWhoseLockCannotBeRead_LeavesEachNotYetDealtWith_AndTheOneItWouldForgetSaid()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo");
        var unkept = new HostCopyEntry("e0", Pi.ToString(), onPi, GoneTree(temp, "e0"));
        var copies = new[] { 1, 2 }.Select(at => new HostCopyEntry($"e{at}", Pi.ToString(), onPi + $".worktree-e{at}", GoneTree(temp, $"e{at}"))).ToList();

        foreach (var entry in new[] { unkept }.Concat(copies))
        {
            record.Claim(context.Layout, entry);
        }

        foreach (var copy in copies)
        {
            await Local(harness).CreateRootAsync(copy.Path, CopyMark.Complete, token);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(context.Layout.LockFile)!);
        await File.WriteAllTextAsync(context.Layout.LockFile, "{ this is not the lock file }", token);

        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), harness.RunLock, harness.FileSystem, harness.Platform);
        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, token);

        Assert.Equal(
            [
                $"ssh pi: '{onPi}' is not where a worktree's copy is kept, so nothing would be asked to remove it, and it would be forgotten",
                .. copies.Select(copy => $"ssh pi: its copy at '{copy.Path}' is not yet dealt with: "),
            ],
            measured.Lines.Select((line, at) => at == 0 ? line : line[..(line.IndexOf("dealt with: ", StringComparison.Ordinal) + "dealt with: ".Length)]));
        Assert.All(measured.Lines.Skip(1), line => Assert.Contains($"'{Path.GetFullPath(context.Layout.LockFile)}'", line, StringComparison.Ordinal));
        Assert.Equal(HarnessExit.Refused, measured.ExitCode);
        Assert.Equal([unkept, .. copies], record.All(context.Layout));
        Assert.All(copies, copy => Assert.True(Directory.Exists(copy.Path)));
    }

    /// <summary>The real file system, counting each read and each whole write of a lock file: the repository's own, and the record of holds on hosts' copies.</summary>
    private sealed class CountingLockFiles(IFileSystem inner, string lockFile) : PassThroughFileSystem(inner)
    {
        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public override Stream OpenRead(string path)
        {
            Reads += LockFile(path) ? 1 : 0;
            return base.OpenRead(path);
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Writes += LockFile(path) ? 1 : 0;
            base.WriteAtomic(path, write, cancellationToken);
        }

        private bool LockFile(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(lockFile), StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetFileName(path), RunLock.HostCopiesPrefix + ".json", StringComparison.Ordinal);
    }

    /// <summary>
    /// A record read once looks each copy up by the one rule of which entries record the same copy, the rule
    /// <see cref="HostCopyEntry.SameCopy"/> asks: the same path on the same host, the host's name in any case - so another
    /// worktree's claim of that copy is found - and a path spelled in another case is another copy, found by neither.
    /// </summary>
    [Fact]
    public void ARecordReadOnce_LooksACopyUp_AsSameCopyTellsIt()
    {
        var recorded = new HostCopyEntry("a", "ssh pi", "/copies/repo.worktree-a", "/trees/a");
        var copies = new RecordedCopies([recorded]);
        var claimed = new HostCopyEntry("b", "ssh PI", "/copies/repo.worktree-a", "/trees/b");
        var another = new HostCopyEntry("a", "ssh pi", "/copies/REPO.worktree-a", "/trees/a");

        Assert.Equal((true, recorded), (claimed.SameCopy(recorded), copies.Holding(claimed)));
        Assert.Equal((false, (HostCopyEntry?)null), (another.SameCopy(recorded), copies.Holding(another)));
    }

    /// <summary>The real file system, counting each read of a record of hosts' copies.</summary>
    private sealed class CountingRecordReads(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public int Reads { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (string.Equals(Path.GetFileName(path), HostCopyRecord.FileName, StringComparison.Ordinal))
            {
                Reads++;
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>The real file system, counting each walk of a path's links.</summary>
    private sealed class CountingWalks(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public int Walks { get; private set; }

        public override string ResolveLinks(string path)
        {
            Walks++;
            return base.ResolveLinks(path);
        }

        public override string ResolveLinks(string path, Action<string, string> followed)
        {
            Walks++;
            return base.ResolveLinks(path, followed);
        }
    }

    /// <summary>
    /// A WSL distribution's tree reached through a link into its mount of a Windows drive - <c>/home/u/repo</c> leading to
    /// <c>/mnt/d/work/repo</c> - is that drive's place, <c>D:\work\repo</c>: the place is told of where the tree leads, every
    /// link on its way followed first, so Windows' entry for that tree and the distribution's are one tree, never two.
    /// </summary>
    [Fact]
    public void ATreeReachedThroughALinkIntoTheMountOfAWindowsDrive_IsThatDrivesPlace()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "mnt", "d", "work", "repo"));

        // The drive's mount as the system names it, a temporary directory reached through a link of its own (macOS' /var) aside.
        var drive = PathContainment.PlaceOf(harness.FileSystem, Path.Combine(temp.Path, "mnt", "d"));
        var tree = Path.Combine(drive, "work", "repo");
        var link = Path.Combine(temp.Path, "home-repo");
        TestLinks.DirectoryLink(link, tree);
        var mounts = new WindowsDriveMountsTests.Listing(
            harness.FileSystem,
            () => $"70 25 0:70 / {drive} rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n");
        var record = new HostCopyRecord(mounts, harness.Platform.PathComparison);

        Assert.Equal((@"D:\work\repo", @"D:\work\repo"), (record.IdentityOf(tree), record.IdentityOf(link)));
        Assert.True(record.SameTree(link, tree));
    }

    /// <summary>
    /// A tree Windows recorded through a junction - <c>D:\work\link</c>, leading to <c>D:\real\repo</c> - is, read from its WSL,
    /// the tree it leads to, as Windows itself tells it: the place is reached through the distribution's mount of the drive,
    /// walked there - WSL shows the junction as a link - and read back, so the entry Windows made and the one WSL makes of
    /// <c>/mnt/d/real/repo</c> are one tree, never two, the one refused its own copy for the other.
    /// </summary>
    [Fact]
    public void ATreeWindowsRecordedThroughAJunction_IsReadFromWsl_AsTheTreeItLeadsTo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "mnt", "d", "real", "repo"));
        Directory.CreateDirectory(Path.Combine(temp.Path, "mnt", "d", "work"));
        var drive = PathContainment.PlaceOf(harness.FileSystem, Path.Combine(temp.Path, "mnt", "d"));
        TestLinks.DirectoryLink(Path.Combine(drive, "work", "link"), Path.Combine(drive, "real", "repo"));
        var record = new HostCopyRecord(
            new WindowsDriveMountsTests.Listing(harness.FileSystem, () => $"70 25 0:70 / {drive} rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n"),
            harness.Platform.PathComparison);

        Assert.Equal(
            (true, true, false),
            (record.SameTree(@"D:\work\link", @"D:\real\repo"), record.SameTree(@"D:\work\link", Path.Combine(drive, "real", "repo")), record.SameTree(@"D:\work\link", @"D:\work\other")));
    }

    /// <summary>
    /// A place Windows recorded in one letter case - <c>D:\Work\Repo</c> - and the path its WSL reaches it by in another -
    /// <c>/mnt/d/work/repo</c> - are one tree: a tree on a mount of a Windows drive is keyed by its place there, compared as
    /// Windows compares places, whatever the case (<see cref="HostCopyRecord.KeyOf"/>), as the drive finds a name in any
    /// case and keeps the case it was asked in. Keyed by its path here, the two were two trees, and a sync from either was
    /// refused the other's copy or took it as another tree's.
    /// </summary>
    [Fact]
    public void AWindowsPlaceAndItsMountPath_InAnotherLetterCase_AreOneTree()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "mnt", "d", "work", "repo"));
        var drive = PathContainment.PlaceOf(harness.FileSystem, Path.Combine(temp.Path, "mnt", "d"));
        var record = new HostCopyRecord(
            new WindowsDriveMountsTests.Listing(harness.FileSystem, () => $"70 25 0:70 / {drive} rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n"),
            harness.Platform.PathComparison);

        Assert.Equal(
            (true, true, false),
            (record.SameTree(@"D:\Work\Repo", $"{drive}/work/repo"), record.SameTree(@"d:\WORK\REPO", @"D:\work\repo"), record.SameTree(@"D:\Work\Repo", $"{drive}/work/other")));
    }

    /// <summary>
    /// A tree reached through a link into the mount of a Windows drive is that drive's place to a host's copy's marker as it is
    /// to the record - one rule of a tree's place, <see cref="HostCopyRecord.WindowsPlaceOf"/> - so a copy Windows marked as
    /// <c>D:\work\repo</c> is the own copy of a sync from the distribution's <c>/home/u/repo</c> linked to it, never another
    /// machine's: the marker named the tree unwalked, which took it for a tree of the distribution's own machine.
    /// </summary>
    [Fact]
    public async Task ATreeReachedThroughALinkIntoTheMount_IsItsPlaceToTheMarker_AndItsCopyItsOwn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' mounts a Windows drive as a WSL distribution does.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "mnt", "d", "work", "repo"));
        var drive = PathContainment.PlaceOf(harness.FileSystem, Path.Combine(temp.Path, "mnt", "d"));
        var link = Path.Combine(temp.Path, "home-repo");
        TestLinks.DirectoryLink(link, Path.Combine(drive, "work", "repo"));
        var mounts = new WindowsDriveMountsTests.Listing(harness.FileSystem, () => $"70 25 0:70 / {drive} rw,noatime - 9p drvfs rw,aname=drvfs;path=D:\\;uid=1000\n");
        const string windows = "windows-machine";

        var asking = await new TreeMachines(harness.Platform, mounts, new SyncKit.WindowsHostSaying(new WindowsHostTold(windows, null, null)), new SyncKit.WslSaying(), WindowsDouble.Disks())
            .OfAsync(link, TestContext.Current.CancellationToken);

        Assert.Equal(new TreeOfMachine(new CopiedFrom(link, windows, @"D:\work\repo"), null), asking);
        Assert.Equal(
            new MarkedCopy(MarkedStanding.Own, null),
            new HostCopyRecord(mounts, harness.Platform.PathComparison).Marked(new CopiedFrom(@"D:\work\repo", windows), asking.Tree));
    }

    /// <summary>
    /// A tree on a WSL distribution's own files is of that distribution's system, as its holders are
    /// (<see cref="SystemIdentity"/>): a clone imported from the same export shares its <c>machine-id</c>, so a copy the other
    /// marked for a tree spelt alike is another machine's to it, never its own - told by the <c>machine-id</c> alone, it was
    /// its own, and a sync from the clone took the other's copy.
    /// </summary>
    [Fact]
    public async Task ATreeOfACloneDistribution_IsItsOwnSystems_SoTheOthersMarkedCopyIsAnotherMachines()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' reads a WSL distribution's table of mounts.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var linux = Substitute.For<IHostPlatform>();
        linux.Current.Returns(PlatformId.Linux);
        linux.MachineId.Returns(new MachineIdentity("0f1e2d3c4b5a69788796a5b4c3d2e1f0", null));
        var clone = new WindowsDriveMountsTests.Kernel(
            harness.FileSystem, "25 1 8:48 / / rw,relatime - ext4 /dev/sdc rw\n", WslKernel.InteropMarker, stateDirectory: false, rootId: () => "a5e7c3b1d9f20846");

        var asking = await new TreeMachines(linux, clone, new SyncKit.WindowsHostSaying(new WindowsHostTold("windows-machine", null, null)), new SyncKit.WslSaying(), WindowsDouble.Disks())
            .OfAsync(temp.Path, TestContext.Current.CancellationToken);
        var marked = new HostCopyRecord(clone, harness.Platform.PathComparison)
            .Marked(new CopiedFrom(temp.Path, "0f1e2d3c4b5a69788796a5b4c3d2e1f0/3d1f0a7c9e2b4d68"), asking.Tree);

        Assert.Equal(new TreeOfMachine(new CopiedFrom(temp.Path, "0f1e2d3c4b5a69788796a5b4c3d2e1f0/a5e7c3b1d9f20846", null), null), asking);
        Assert.Equal((MarkedStanding.Held, true), (marked.Standing, marked.Other?.Look.OfAnotherMachine));
    }

    /// <summary>
    /// A copy a WSL distribution marked for a tree of its own files stays its own once WSL started again and attached the
    /// distribution's root as another device - WSL 2 names its disks by the order the distributions start in - for the
    /// distribution is told by its root file system's own identifier (<see cref="SystemIdentity"/>): told by the device, the
    /// copy was another machine's to it, and held off from the very tree that made it.
    /// </summary>
    [Fact]
    public async Task ACopyADistributionMarked_StaysItsOwn_AfterWslAttachesItsRootAsAnotherDevice()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only a system whose whole paths begin with '/' reads a WSL distribution's table of mounts.");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var linux = Substitute.For<IHostPlatform>();
        linux.Current.Returns(PlatformId.Linux);
        linux.MachineId.Returns(new MachineIdentity("0f1e2d3c4b5a69788796a5b4c3d2e1f0", null));
        WindowsDriveMountsTests.Kernel Started(string device)
            => new(harness.FileSystem, $"25 1 8:48 / / rw,relatime - ext4 {device} rw\n", WslKernel.InteropMarker, stateDirectory: false, rootId: () => "3d1f0a7c9e2b4d68");
        var windows = new SyncKit.WindowsHostSaying(new WindowsHostTold("windows-machine", null, null));
        var first = Started("/dev/sdc");
        var again = Started("/dev/sdd");

        var marking = await new TreeMachines(linux, first, windows, new SyncKit.WslSaying(), WindowsDouble.Disks()).OfAsync(temp.Path, TestContext.Current.CancellationToken);
        var asking = await new TreeMachines(linux, again, windows, new SyncKit.WslSaying(), WindowsDouble.Disks()).OfAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.Equal(marking, asking);
        Assert.Equal(
            new MarkedCopy(MarkedStanding.Own, null),
            new HostCopyRecord(again, harness.Platform.PathComparison).Marked(marking.Tree, asking.Tree));
    }

    /// <summary>
    /// A recorded tree on a place the walk cannot see past - a share or a drive that does not answer - is listed untold, saying
    /// why, and never ends the listing: keyed by its spelling (<see cref="PathContainment.PlaceOrSpelling"/>), it is looked at
    /// next, and that look says why it cannot be told; raised from its key, it ended the whole listing with 13.
    /// </summary>
    [Fact]
    public async Task ARecordedTreeOnAPlaceTheWalkCannotSeePast_IsListedUntold_SayingWhy()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
        var share = temp.Combine("share");
        new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison)
            .Claim(context.Layout, new HostCopyEntry("feature", Pi.ToString(), hosts.Combine("copy"), Path.Combine(share, "feature")));
        var disk = new UnansweringShare(harness.FileSystem, share);
        var lister = new HostCopyLister(harness.ContextLoader, new RecordingInspector(Answering), new LocalHosts(harness, disk), disk, harness.Platform);

        var listing = await lister.ListAsync(temp.Path, [], askHosts: false, token);

        Assert.Equal(
            [("feature", Path.Combine(share, "feature"), $"'{share}', which it was in, is not there either: a volume or a share it was on may not be mounted")],
            listing.Untold.Select(tree => (tree.Name, tree.Tree, tree.Why)));
        Assert.Equal((0, 0), (listing.Gone.Count, listing.Elsewhere.Count));
        Assert.Equal(1, disk.Walks);
    }

    /// <summary>The real file system, a walk of whose links into <c>share</c> cannot see past it, as one into a share that does not answer.</summary>
    private sealed class UnansweringShare(IFileSystem inner, string share) : PassThroughFileSystem(inner)
    {
        public int Walks { get; private set; }

        public override string ResolveLinks(string path)
        {
            if (path.StartsWith(share, StringComparison.Ordinal))
            {
                Walks++;
                throw new UntoldPathException(path, share, "the share does not answer");
            }

            return base.ResolveLinks(path);
        }
    }

    /// <summary>
    /// A removal is asked of the harness on the host by the copy's own path, from the home directory - which is there
    /// when the directory the copy was kept in is gone, so the host can answer that the copy is not there either - and
    /// one the host never answered is that host being unavailable, so the copy stays recorded: never read as removed,
    /// or as not there.
    /// </summary>
    [Fact]
    public async Task ARemovalRequest_NamesTheCopy_AndOneNeverAnswered_IsTheHostUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string copy = "/home/dev/repo.worktree-feature";
        HostAgentRequest? asked = null;

        var answering = new ScriptedHostCommands((_, command) =>
        {
            asked = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions);
            command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncRemoveAnswer(CopyRemoval.Removed, Bytes: 4096)));
            return HostResults.Finished(command, HarnessExit.Success);
        });

        Assert.Equal(new CopyRemoved(CopyRemoval.Removed, 4096), await Remote(answering).RemoveCopyAsync(copy, cancellationToken));
        Assert.Equal([SyncServe.CommandName, SyncServe.RemoveCopy, SyncServe.OperandsFollow, copy], asked?.Arguments);
        Assert.Equal("~", asked?.Directory);

        var silent = new ScriptedHostCommands((_, command) => HostResults.Finished(command, HarnessExit.Success));
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Remote(silent).RemoveCopyAsync(copy, cancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
        Assert.Contains($"did not answer whether it removed '{copy}'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host that answers it left a copy for a marker it could not read is raised as the removal there raised it - its code,
    /// why in the host's words as the cause, the host named in the message - marked as that
    /// (<see cref="HarnessException.MarkerUnread"/>), so whoever weighs the copy weighs it as a listing finds it, never by a
    /// code other refusals share. Red where the answer's why is dropped, or read as a removal.
    /// </summary>
    [Fact]
    public async Task ARemovalAHostAnswersItLeftForAMarkerItCouldNotRead_IsRaisedAsThat()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string copy = "/home/dev/repo.worktree-feature";
        const string why = "'/home/dev/repo.worktree-feature/.harness-config/synced-copy.json' records how '/home/dev/repo.worktree-feature' came to be, and the disk would not give it.";

        var answering = new ScriptedHostCommands((_, command) =>
        {
            command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncRemoveAnswer(Removal: null, HarnessExit.FileFailed, why)));
            return HostResults.Finished(command, HarnessExit.Success);
        });
        var transport = Remote(answering);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => transport.RemoveCopyAsync(copy, cancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, true, why, $"{transport.Host}: {why}"),
            (refusal.ExitCode, refusal.MarkerUnread, refusal.Cause, refusal.Message));
    }

    /// <summary>
    /// A host that answers that a run keeps a copy is raised as the removal there raised it - what keeps it carried whole
    /// (<see cref="HarnessException.KeptBy"/>), the host and the copy named, in the code that leaves a command in: held, 13,
    /// and where the copy's own lock could not be read, that failure's, 16. Red where the answer is read as a marker that could
    /// not be read: it carries no code of one, and the command ends as a defect.
    /// </summary>
    /// <param name="held">Whether a run holds the copy, rather than its lock not having been read.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARemovalAHostAnswersARunKeeps_IsRaisedAsThat(bool held)
    {
        const string copy = "/home/dev/repo.worktree-feature";
        const string why = "the disk would not give its lock.";
        var kept = (held ? new WorkerLeft(copy, "run 7 of 'build' holds it", WorkerLeftAs.Held) : WorkerLeft.Untold(copy, new IOException(why))) with { Copy = KeptCopy.Tree };
        var transport = Remote(new ScriptedHostCommands((_, command) =>
        {
            command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncRemoveAnswer(Removal: null, Kept: kept)));
            return HostResults.Finished(command, HarnessExit.Success);
        }));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => transport.RemoveCopyAsync(copy, TestContext.Current.CancellationToken));

        Assert.Equal(
            (held ? HarnessExit.Refused : HarnessExit.FileFailed, false, $"{transport.Host}: '{copy}' was left whole: '{copy}': {(held ? "run 7 of 'build' holds it" : why)}"),
            (refusal.ExitCode, refusal.MarkerUnread, refusal.Message));
        Assert.Equal(kept, refusal.KeptBy);
    }

    /// <summary>The far side's removal answers as sync-serve, the command a remote sync's agent starts, answers every request.</summary>
    [Fact]
    public async Task SyncServe_AnswersARemovalRequest()
    {
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        await Local(new HarnessFactory()).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);

        var result = await CliRunner.RunAsync(["sync-serve", SyncServe.RemoveCopy, SyncServe.OperandsFollow, copy], cancellationToken);

        Assert.Equal(HarnessExit.Success, result.ExitCode);
        Assert.Equal(CopyRemoval.Removed, SyncServe.ReadAnswer<SyncRemoveAnswer>(result.StandardOutput.Trim())?.Removal);
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>
    /// A deletion whose copies' locks, as they are given back, leave the claim their change was made under still says each
    /// copy removed, no longer recorded, and ends naming the claim left (16): each copy was dealt with, so none is counted
    /// as not yet. Red where the claim left is raised past the removal's answer: the deletion said none of the copies was
    /// removed.
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseLocksLeaveAClaim_SaysEachCopyRemoved_AndEndsNamingTheClaim()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        // A hold on a host's copy is kept in this machine's record of them and in the repository's lock file, each changed under
        // a claim of its own: the take makes the first two, and the give-back's of the lock file, made after them, stays.
        var service = Service(harness, new HashSet<HostId> { Pi }, locks: new SystemsClaimTests.Unremoved(harness.FileSystem) { LeavesFrom = 3, LeavesAt = SystemsClaim.Of(layout.LockFile) });
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(
            (HarnessExit.FileFailed, $"Worktree 'feature' was deleted, and each copy of it left on a host is dealt with, but giving back their locks met this: {SystemsClaimTests.LeftSaid(layout.LockFile)}"),
            (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        Assert.Equal([created.Path, $"ssh pi: removed its copy at '{onPi}'"], deleted.Outcome.Details);
        Assert.False(Directory.Exists(onPi));
        Assert.Empty(record.Of(layout, "feature"));
        Assert.Empty(harness.RunLock.Read(layout));

        // Done all the same: whoever deletes the worktree as part of its own work reads it so, and says the claim beside that.
        Assert.Equal(SystemsClaimTests.LeftSaid(layout.LockFile), deleted.MetOnceDone?.Message);
    }

    /// <summary>
    /// A deletion whose copies' locks cannot be given back - the lock file not written - and whose line saying so cannot be
    /// told says each copy removed, and ends naming what kept the line from being told, in that failure's code: a failure of a
    /// file 16, a place the walk could not see past 13. Red where the removal's answer takes only a claim left
    /// (HostCopyRemover.Beside): the deletion ended in success, and the locks still recorded were said by nothing.
    /// </summary>
    /// <param name="place">Whether telling the line meets a place the walk could not see past, rather than a closed pipe.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeletionWhoseLocksCannotBeGivenBack_AndWhoseLineSayingSoCannotBeTold_EndsInWhatKeptIt(bool place)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        var untold = new UntoldPathException("/mnt/log", "/mnt", "is on a volume that does not answer");
        var told = new UntellableOutput(
            harness.Output,
            line => line.Contains(" could not be released: ", StringComparison.Ordinal),
            place ? untold : new IOException("The pipe is being closed."));

        // The lock file is written by the take, and never by the give-back after it.
        var locks = new RunLock(new SystemsClaimTests.UnwrittenAt(harness.FileSystem, layout.LockFile) { From = 2 }, told, harness.Identity, harness.HostCopyRecord);
        var service = Service(harness, new RecordingInspector(Answering), runLock: locks);
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var why = place ? KnownCauses.Refusal(untold).Message : "The pipe is being closed.";

        Assert.Equal(
            (place ? HarnessExit.Refused : HarnessExit.FileFailed,
                $"Worktree 'feature' was deleted, and each copy of it left on a host is dealt with, but giving back their locks met this: {ReportText.Sentence(why)}"),
            (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        Assert.Equal([created.Path, $"ssh pi: removed its copy at '{onPi}'"], deleted.Outcome.Details);
        Assert.Single(told.Untold);
        Assert.Empty(record.Of(layout, "feature"));
    }

    /// <summary>
    /// A deletion of two copies, a run holding one, whose take of their locks leaves the claim it was decided under says that
    /// copy held, naming the run, and the other not yet dealt with, its lock given back for the claim, which it names after
    /// them, gone since that give-back removed it: neither copy is removed, and both stay recorded. Red where what is met once the lock file is let go is raised over
    /// a take a run refused (RunLock.Take): both copies were said not yet dealt with for the claim, and nothing named the run.
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseCopyARunHolds_WhoseTakeLeavesItsClaim_SaysThatCopyHeld_AndTheOtherNotYetDealtWith()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, cancellationToken);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));
        record.Claim(layout, Entry(onMac, created.Path, Mac));

        await using var run = await harness.RunLock.AcquireAsync(
            layout, DssHarness.Core.Runs.PlacedLeg.BuildLock(Pi, onPi, "debug", RunId.New(), "test"), cancellationToken);
        var holder = harness.RunLock.HeldBy(layout, HostCopyRemover.RemovalLock(Pi, onPi, RunId.New()));
        Assert.NotNull(holder);

        // The first claim let go, the take's of the repository's lock file, alone stays; what the take took is given back under
        // the next, which goes. A hold on a host's copy is kept in this machine's record of them too, under a claim of its own,
        // so the take and the give-back make two each.
        var claims = 0;
        var files = new SystemsClaimTests.Unremoved(harness.FileSystem) { Leaves = () => ++claims == 1 };
        var service = Service(harness, new HashSet<HostId> { Pi, Mac }, locks: files);
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var left = SystemsClaimTests.GoneSinceSaid(layout.LockFile);

        Assert.Equal(
            (HarnessExit.FileFailed, "Worktree 'feature' was deleted, and 2 of its copies on hosts are not yet dealt with: run 'dssharness delete-worktree feature' "
                + "once what keeps each is gone."),
            (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        Assert.Equal(
            [
                created.Path,
                $"ssh pi: its copy at '{onPi}' stays, and is still recorded: {holder.TrimEnd('.')}",
                $"ssh mac: its copy at '{onMac}' is not yet dealt with: {left.TrimEnd('.')}",
                left,
            ],
            deleted.Outcome.Details);
        Assert.Equal((4, true, true), (claims, Directory.Exists(onPi), Directory.Exists(onMac)));
        Assert.Equal([Entry(onPi, created.Path), Entry(onMac, created.Path, Mac)], record.Of(layout, "feature"));
        Assert.Equal(run.Entry.Holder.RunId, Assert.Single(harness.RunLock.Read(layout)).Holder.RunId);
    }

    /// <summary>
    /// A deletion whose only copy a run holds, whose take of its lock leaves the claim it was decided under ends in the claim's
    /// code, 16, and never as one to ask again once the run ends (<see cref="OutcomeCause.LockHeld"/>): a file failure ended it
    /// beside the run. Each claim is said left, that of the repository's lock file and that of this machine's record of the holds
    /// on hosts' copies, the take being decided under both: nothing was taken, so nothing given back removed either. Red where the
    /// cause is told by the copies alone (WorktreeService), or where a claim left by a change made inside another's is said by nothing (MachineWideFile.Update).
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseOnlyCopyARunHolds_WhoseTakeLeavesItsClaim_IsNeverOneToWaitFor()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        await using var run = await harness.RunLock.AcquireAsync(
            layout, DssHarness.Core.Runs.PlacedLeg.BuildLock(Pi, onPi, "debug", RunId.New(), "test"), cancellationToken);
        var holder = harness.RunLock.HeldBy(layout, HostCopyRemover.RemovalLock(Pi, onPi, RunId.New()));
        Assert.NotNull(holder);

        var service = Service(harness, new HashSet<HostId> { Pi }, locks: new SystemsClaimTests.Unremoved(harness.FileSystem));
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal((HarnessExit.FileFailed, OutcomeCause.None), (deleted.Outcome.ExitCode, deleted.Outcome.Cause));
        Assert.Equal(
            [
                created.Path,
                $"ssh pi: its copy at '{onPi}' stays, and is still recorded: {holder.TrimEnd('.')}",
                KnownCauses.Then(SystemsClaimTests.LeftSaid(layout.LockFile), SystemsClaimTests.LeftSaid(Path.GetFullPath(harness.HostCopyRecord()))),
            ],
            deleted.Outcome.Details);
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));
        Assert.True(Directory.Exists(onPi), "the copy a run holds stands");
    }

    /// <summary>
    /// A deletion that ends otherwise - interrupted, or with a copy a host kept - whose copies' locks then left a claim names
    /// the claim after its copies' lines, whole: interrupted in its own code and words, and beside a copy left in the claim's
    /// code, 16, since a claim weighs as a copy left with it and a file failure ranks before a host out of reach. Red where
    /// either end is said without the claim (WorktreeService): it was left, and nothing named it.
    /// </summary>
    /// <param name="interrupted">Whether the deletion is stopped as it asks the second host, or that host cannot be reached.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeletionThatEndsOtherwise_WhoseLocksLeaveAClaim_NamesItAfterItsCopies(bool interrupted)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, interruption.Token);
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, interruption.Token);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, interruption.Token);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));
        record.Claim(layout, Entry(onMac, created.Path, Mac));

        var inspector = new RecordingInspector(host =>
        {
            if (host == Mac && interrupted)
            {
                interruption.Cancel();
            }

            return host == Mac && !interrupted ? new HostReport { Host = host, Reason = "the host could not be reached" } : Answering(host);
        });

        // Both copies' locks are taken under the first two claims, one of each file they are kept in, and given back under the
        // next two, of which the repository's lock file's stays.
        var service = Service(harness, inspector, locks: new SystemsClaimTests.Unremoved(harness.FileSystem) { LeavesFrom = 3, LeavesAt = SystemsClaim.Of(layout.LockFile) });
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.Equal(
            interrupted
                ? (HarnessExit.Cancelled, "Worktree 'feature' was deleted, and the interruption came before every host holding a copy of it had been asked to remove it: "
                    + "run 'dssharness delete-worktree feature' to ask the rest.")
                : (HarnessExit.FileFailed, "Worktree 'feature' was deleted, and 1 of its copies on hosts are not yet dealt with: run 'dssharness delete-worktree feature' "
                    + "once what keeps each is gone."),
            (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        Assert.Equal(
            [
                created.Path,
                $"ssh pi: removed its copy at '{onPi}'",
                .. interrupted ? Array.Empty<string>() : [$"ssh mac: its copy at '{onMac}' stays, and is still recorded: the host could not be reached"],
                SystemsClaimTests.LeftSaid(layout.LockFile),
            ],
            deleted.Outcome.Details);
        Assert.Equal([Entry(onMac, created.Path, Mac)], record.Of(layout, "feature"));
        Assert.Empty(harness.RunLock.Read(layout));
        Assert.Null(deleted.MetOnceDone);
    }

    /// <summary>
    /// Deleting a worktree removes its copies from the hosts recorded as holding one, and says so; a copy that is not
    /// the harness's to remove is left, and forgotten; and a host that cannot be asked keeps its copy recorded, and the
    /// deletion fails, naming it, though the worktree is gone - so deleting it again, once the host answers, finishes
    /// the job.
    /// </summary>
    [Fact]
    public async Task DeletingAWorktree_RemovesItsCopiesFromItsHosts_AndAgainFinishesWhatAHostLeft()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var answering = new HashSet<HostId> { Pi };

        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        var theirs = hosts.Combine("pi-before", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(theirs);
        File.WriteAllText(Path.Combine(theirs, "work.txt"), "somebody's");

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));
        record.Claim(layout, Entry(onMac, created.Path, Mac));
        record.Claim(layout, Entry(theirs, created.Path));

        var service = Service(harness, answering);
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, deleted.Outcome.ExitCode);
        Assert.Equal(
            "Worktree 'feature' was deleted, and 1 of its copies on hosts are not yet dealt with: run 'dssharness delete-worktree feature' "
            + "once what keeps each is gone.",
            deleted.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.Equal(
            [
                created.Path,
                $"ssh pi: removed its copy at '{onPi}'",
                $"ssh mac: its copy at '{onMac}' stays, and is still recorded: the host could not be reached: ssh said ssh: connect to host 192.0.2.10 port 22: Connection timed out",
                $"ssh pi: left '{theirs}' in place: nothing there says the harness made it",
            ],
            deleted.Outcome.Details);
        Assert.False(Directory.Exists(onPi));
        Assert.True(Directory.Exists(theirs));
        Assert.Equal([Entry(onMac, created.Path, Mac)], record.Of(layout, "feature"));

        var again = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, again.Outcome.ExitCode);
        Assert.StartsWith("Worktree 'feature' is gone already, and 1 of its copies on hosts are not yet dealt with", again.Outcome.Message, StringComparison.Ordinal);

        answering.Add(Mac);
        var finished = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(finished.Succeeded, finished.Outcome.Message);
        Assert.Equal("Worktree 'feature' is gone already; each copy of it left on a host is dealt with.", finished.Outcome.Message);
        Assert.Equal([$"ssh mac: removed its copy at '{onMac}'"], finished.Outcome.Details);
        Assert.False(Directory.Exists(onMac));
        Assert.Empty(record.Of(layout, "feature"));

        var nothing = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, nothing.Outcome.ExitCode);
        Assert.Equal("No worktree named 'feature'.", nothing.Outcome.Message);
    }

    /// <summary>
    /// Deleting a worktree, and with it its copy on a host, leaves the record of verdicts as it was: it is in the main
    /// checkout, whichever tree swept, so a worktree's verdicts outlive it.
    /// </summary>
    [Fact]
    public async Task ADeletedWorktree_AndARemovedHostCopy_LeaveTheRecordAsItWas()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Record(harness).Claim(layout, Entry(onPi, created.Path));

        var recorded = ArmVerdictRecordTests.Recorded(harness.FileSystem, new HarnessLayout(created.Path, temp.Path));
        var deleted = await Service(harness, new HashSet<HostId> { Pi }).DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(onPi));
        Assert.Equal(recorded, ArmVerdictRecordTests.Snapshot(layout));
    }

    /// <summary>
    /// The mutation workers a host keeps in a worktree's copy go with the copy, and its line says so - a directory under
    /// a worker's name that nothing says the harness made went with it as the rest of the copy; while a sweep still
    /// running there holds one, the copy stays and is still recorded, with nothing in it removed - they are asked about
    /// before any goes, as in the worktree itself - so deleting the worktree again removes all of it once the sweep has
    /// ended. A copy named on from a copy's name, or from the worktree's, is none of the worktree's: it is never
    /// removed, or said.
    /// </summary>
    [Fact]
    public async Task DeletingAWorktree_RemovesTheWorkersInItsHostCopy_AndKeepsACopyASweepStillHolds()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);

        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var free = Worker(onPi, "357e24cw-1");
        var held = Worker(onPi, "357e24cw-2");
        var somebodys = Worker(onPi, "357e24cw-3");

        foreach (var made in new[] { onPi, free, held })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        Directory.CreateDirectory(somebodys);
        File.WriteAllText(Path.Combine(somebodys, "notes.txt"), "somebody's");

        // A copy that is gone itself, with one named on from its name beside where it was.
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        var oldOnMac = onMac + ".other-357e24cw-1";

        await Local(harness).CreateRootAsync(oldOnMac, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));
        record.Claim(layout, Entry(onMac, created.Path, Mac));

        var oldHere = created.Path + ".other-357e24cw-1";

        await Local(harness).CreateRootAsync(oldHere, CopyMark.Complete, cancellationToken);

        var claims = new Claims { Held = { [held] = "pid 4242, run 20261007-101500-abcd" } };
        var service = Service(harness, new HashSet<HostId> { Pi, Mac }, claims: claims);
        var size = harness.FileSystem.DirectorySize(held) + harness.FileSystem.DirectorySize(free);

        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, deleted.Outcome.ExitCode);
        Assert.False(Directory.Exists(created.Path));
        Assert.Equal(
            [
                created.Path,
                $"ssh pi: its copy at '{onPi}' stays, and is still recorded: a mutation worker kept in it is in use - '{held}': "
                + "a sweep still running holds it: pid 4242, run 20261007-101500-abcd",
                $"ssh mac: found nothing at '{onMac}' to remove",
            ],
            deleted.Outcome.Details);
        Assert.True(Directory.Exists(onPi));
        Assert.True(Directory.Exists(held));
        Assert.True(Directory.Exists(free), "a copy kept for a worker in use has lost nothing, a worker no sweep holds included");
        Assert.True(Directory.Exists(somebodys));
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));

        claims.Held.Clear();

        var again = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(again.Succeeded, again.Outcome.Message);
        Assert.Equal("Worktree 'feature' is gone already; each copy of it left on a host is dealt with.", again.Outcome.Message);
        Assert.Equal(
            [
                $"ssh pi: removed its copy at '{onPi}', with the 2 mutation worker(s) kept in it, {DiskSpace.Size(size)}; "
                + $"'{somebodys}', named as a mutation worker though nothing says the harness made it, went with it",
            ],
            again.Outcome.Details);
        Assert.False(Directory.Exists(onPi));
        Assert.Empty(record.Of(layout, "feature"));
        Assert.True(Directory.Exists(oldOnMac), "a copy named on from the worktree's copy went with it");
        Assert.True(Directory.Exists(oldHere), "a copy named on from the worktree went with it");
    }

    /// <summary>
    /// A host's copy kept once its workers had begun to go - a sweep took one between the asking and the removal, one
    /// could not be removed, or the copy's own removal failed - says which workers went before that, since nothing else
    /// would, and says nothing of that where none had; and one whose worker cannot be told, its marker unreadable, is
    /// kept with nothing removed. Each stays recorded, so deleting the worktree again asks again, in the code of what kept
    /// it: a worker the system would not let go as the copy itself is for the same failure (16), a worker whose marker does
    /// not hold what the harness writes refused (13), as a copy whose own marker is so is. The sweep that took one is named to
    /// whoever asks who holds the worktree, as one found there before any went is: red where only what the asking found is
    /// (HostCopyRemover.KeptBy).
    /// </summary>
    [Theory]
    [InlineData("a sweep took one meanwhile", HarnessExit.Refused)]
    [InlineData("a sweep took the only one meanwhile", HarnessExit.Refused)]
    [InlineData("a worker could not be removed", HarnessExit.FileFailed)]
    [InlineData("the copy could not be removed", HarnessExit.FileFailed)]
    [InlineData("a worker cannot be told", HarnessExit.Refused)]
    public async Task AHostsCopyKeptOnceItsWorkersHadBegunToGo_SaysWhichWent(string keptBy, int code)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var free = Worker(onPi, "357e24cw-1");
        var other = Worker(onPi, "357e24cw-2");

        var alone = keptBy == "a sweep took the only one meanwhile";

        foreach (var made in alone ? [onPi, other] : new[] { onPi, free, other })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        var went = harness.FileSystem.DirectorySize(free);
        var asked = 0;
        Claims claims = null!;
        IFileSystem disk = harness.FileSystem;

        claims = new Claims
        {
            Asked = copy =>
            {
                // Taken by a sweep the second time it is asked about: between the asking and the removal.
                if (keptBy.StartsWith("a sweep took ", StringComparison.Ordinal) && Path.GetFullPath(copy) == other && ++asked == 2)
                {
                    claims.Held[other] = "pid 7, run 20261007-101500-abcd";
                }
            },
        };

        switch (keptBy)
        {
            case "a worker could not be removed":
                Directory.CreateDirectory(Path.Combine(other, "held-build"));
                disk = new HoldsOpen(harness.FileSystem, "held-build");
                break;

            case "the copy could not be removed":
                Directory.CreateDirectory(Path.Combine(onPi, "held-build"));
                disk = new HoldsOpen(harness.FileSystem, "held-build");
                went += harness.FileSystem.DirectorySize(other);
                break;

            case "a worker cannot be told":
                File.WriteAllText(Path.Combine(other, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");
                break;
        }

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        var deleted = await Service(harness, new HashSet<HostId> { Pi }, hostDisk: disk, claims: claims)
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        var line = Assert.Single(deleted.Outcome.Details ?? [], said => said.StartsWith("ssh pi: ", StringComparison.Ordinal));
        var stays = $"ssh pi: its copy at '{onPi}' stays, and is still recorded: ";
        var held = "a sweep still running holds it: pid 7, run 20261007-101500-abcd";
        var before = keptBy == "a worker cannot be told" || alone
            ? string.Empty
            : $"; {(keptBy == "the copy could not be removed" ? 2 : 1)} mutation worker(s) kept in it were removed before that, {DiskSpace.Size(went)}";

        Assert.Equal(code, deleted.Outcome.ExitCode);
        Assert.Equal(
            keptBy.StartsWith("a sweep took ", StringComparison.Ordinal) ? [("ssh pi", other, $"{stays}a mutation worker kept in it is in use - '{other}': {held}")] : Array.Empty<(string, string, string)>(),
            deleted.HeldOnHosts.Select(holder => (holder.Host, holder.Path, holder.Said)));
        Assert.StartsWith(
            stays + keptBy switch
            {
                "a sweep took one meanwhile" or "a sweep took the only one meanwhile" => $"a mutation worker kept in it is in use - '{other}': {held}",
                "a worker could not be removed" => $"a mutation worker kept in it could not be removed - '{other}' could not be removed whole: ",
                "the copy could not be removed" => $"'{onPi}' could not be removed whole: ",
                _ => "a mutation worker kept in it could not be removed - its marker cannot be read: ",
            },
            line,
            StringComparison.Ordinal);
        Assert.EndsWith(before.Length > 0 ? before : alone ? held : "which '--adopt' can then take over after listing what it would cost", line, StringComparison.Ordinal);
        Assert.True(Directory.Exists(keptBy == "the copy could not be removed" ? RemovalAside.Of(onPi) : onPi));
        Assert.Equal(keptBy != "the copy could not be removed", Directory.Exists(other));
        Assert.Equal(keptBy == "a worker cannot be told", Directory.Exists(free));
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// An interruption as the workers kept in a host's copy go is the command's interruption, and says which went
    /// first: the copy stays, still recorded, with the workers not yet reached, for asking again - and the one it was
    /// stopped in is named, by its path, as one whose removal asking again finishes.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInterruptionAsAHostsWorkersGo_SaysWhichWent_AndLeavesTheCopyRecorded(bool partWay)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var free = Worker(onPi, "357e24cw-1");
        var other = Worker(onPi, "357e24cw-2");

        foreach (var made in new[] { onPi, free, other })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        // Stopped once the first is gone, between the two - or part way through the second, once anything of it is.
        Directory.CreateDirectory(Path.Combine(other, "obj"));

        var went = harness.FileSystem.DirectorySize(free);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        var deleted = await Service(harness, new HashSet<HostId> { Pi }, hostDisk: new InterruptsOnceRemoved(harness.FileSystem, partWay ? other : free, interruption, partWay))
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Ended(HarnessExit.Cancelled, deleted);
        Assert.Equal(
            "Worktree 'feature' was deleted, and the interruption came before every host holding a copy of it had been asked to remove it: "
            + "run 'dssharness delete-worktree feature' to ask the rest.",
            deleted.Outcome.Message);
        Assert.Contains(
            $"ssh pi: its copy at '{onPi}' stays, and is still recorded: "
            + (partWay
                ? $"a mutation worker kept in it could not be removed - '{other}': its removal was stopped part way, and asking again finishes it"
                : "the removal of the mutation workers kept in it was stopped before each had been dealt with")
            + $"; 1 mutation worker(s) kept in it were removed before that, {DiskSpace.Size(went)}",
            deleted.Outcome.Details ?? []);
        Assert.False(Directory.Exists(free));
        Assert.True(Directory.Exists(other));
        Assert.True(Directory.Exists(onPi));
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// An interruption as a host's copy itself goes, its workers gone by then, is the command's interruption, and the copy's
    /// line says the removal was stopped part way and which workers went: still recorded, asking again finishes what was
    /// moved aside. Red where the stop leaves that copy no line.
    /// </summary>
    [Fact]
    public async Task AnInterruptionAsAHostsCopyGoes_SaysItsWorkersWent_AndThatAskingAgainFinishesIt()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var aside = RemovalAside.Of(onPi);
        var worker = Worker(onPi, "357e24cw-1");

        foreach (var made in new[] { onPi, worker })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        Directory.CreateDirectory(Path.Combine(onPi, "obj"));

        var went = harness.FileSystem.DirectorySize(worker);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        var deleted = await Service(harness, new HashSet<HostId> { Pi }, hostDisk: new InterruptsOnceRemoved(harness.FileSystem, aside, interruption, partWay: true))
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Ended(HarnessExit.Cancelled, deleted);
        Assert.Contains(
            $"ssh pi: its copy at '{onPi}' stays, and is still recorded: its removal was stopped part way, and asking again finishes it"
            + $"; 1 mutation worker(s) kept in it were removed before that, {DiskSpace.Size(went)}",
            deleted.Outcome.Details ?? []);
        Assert.Equal((false, true), (Directory.Exists(onPi), Directory.Exists(aside)));
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));

        var again = await Service(harness, new HashSet<HostId> { Pi }).DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(again.Succeeded, again.Outcome.Message);
        Assert.False(Directory.Exists(aside));
        Assert.Empty(record.Of(layout, "feature"));
    }

    /// <summary>
    /// An interruption that ends a host's answer as the workers kept in its copy go - the connection stopped with the command -
    /// leaves that copy recorded, its line saying the workers' removal was stopped and that how far it got is not known here,
    /// and asking again finishes it. Red where the copy has no line: what went there is said by nothing.
    /// </summary>
    [Fact]
    public async Task AnInterruptionThatEndsAHostsAnswerAsItsWorkersGo_SaysHowFarIsNotKnownHere_AndLeavesTheCopyRecorded()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var worker = Worker(copy, "357e24cw-1");

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        HostCopyRemover Remover(Action? onceWorkersWent = null)
            => new(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem, onceWorkersWent: onceWorkersWent), Lock(harness), harness.FileSystem, harness.Platform);

        var stopped = await Remover(() =>
        {
            interruption.Cancel();
            throw new OperationCanceledException(interruption.Token);
        }).RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, interruption.Token);

        Assert.Equal(
            [$"ssh pi: its copy at '{copy}' stays, and is still recorded: the removal of the mutation workers kept in it was stopped, and how far it got there is not known here; asking again finishes it"],
            stopped.Lines);
        Assert.Equal((true, LegVerdict.Stopped), (stopped.Interrupted, Assert.Single(stopped.Unfinished).Verdict));
        Assert.Equal((true, false), (Directory.Exists(copy), Directory.Exists(worker)));
        Assert.Single(Record(harness).All(context.Layout));

        var again = await Remover().RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal((false, HarnessExit.Success), (again.Interrupted, again.ExitCode));
        Assert.False(Directory.Exists(copy));
        Assert.Empty(Record(harness).All(context.Layout));
    }

    /// <summary>
    /// Where more than one lock keeps a host's copy as it goes, the one that keeps it is the one the rule of a removal that
    /// leaves copies ranks first (Verdicts.OfARemoval), whichever was asked about first - the copy's own lock is: a leg copy a
    /// run holds keeps it as held, refused-locked, which waiting ends, beside the copy whose own lock is no lock file, failed,
    /// which the verdicts rank after it; and of two locks that do not read, one the disk would not give (16) beside one that
    /// is no lock file (13), the file failure does. Red where the first asked about is said.
    /// </summary>
    /// <param name="held">Whether a run holds the leg copy, rather than its lock not reading.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhichLockKeepsAHostsCopyAsItGoes_IsChosenByTheRuleOfARemoval_NeverTheFirstAsked(bool held)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        var leg = HarnessLayout.InSlot(copy, HarnessLayout.LegsDirectoryName, "357e24c");
        string LockOf(string one) => new HarnessLayout(one, one).LockFile;

        foreach (var made in new[] { copy, leg })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            Directory.CreateDirectory(Path.GetDirectoryName(LockOf(made))!);
        }

        await using var run = held ? await Lock(harness).AcquireAsync(new HarnessLayout(leg, leg), LegCopies.Whole(leg, "build"), cancellationToken) : null;

        await File.WriteAllTextAsync(LockOf(copy), "not a lock", cancellationToken);

        if (!held)
        {
            await File.WriteAllTextAsync(LockOf(leg), "[]", cancellationToken);
        }

        IFileSystem disk = held ? harness.FileSystem : new Held(harness.FileSystem, LockOf(leg), denied: true);
        var transport = new LocalSyncTransport(
            disk,
            new ManifestBuilder(disk, harness.Platform),
            harness.GitClient,
            harness.Platform,
            harness.Windows,
            new Claims(),
            new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.RemoveCopyAsync(copy, cancellationToken));

        Assert.Equal(
            (leg, held ? HarnessExit.Refused : HarnessExit.FileFailed, held ? WorkerLeftAs.Held : WorkerLeftAs.NotRemoved),
            (refused.KeptBy?.Path, refused.ExitCode, refused.KeptBy?.As));
        Assert.StartsWith($"'{copy}' was left whole: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains(held ? $"{LegCopies.SaidHeld(string.Empty)}" : $"'{LockOf(leg)}'", refused.Message, StringComparison.Ordinal);
        Assert.True(!held || refused.Message.Contains(run!.Entry.Holder.RunId, StringComparison.Ordinal), "the run that holds the leg copy is named");
        Assert.Equal((true, true), (Directory.Exists(copy), Directory.Exists(leg)));
    }

    /// <summary>
    /// A place the walk could not see past on the host, met once a worker kept in its copy had gone, leaves the copy there,
    /// refused, its line naming the place and saying which went - never the place alone, the worker gone unsaid.
    /// </summary>
    [Fact]
    public async Task APlaceAHostCouldNotTell_MetOnceAWorkerOfItsCopyHadGone_KeepsTheCopy_SayingWhichWent()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var free = Worker(onPi, "357e24cw-1");
        var other = Worker(onPi, "357e24cw-2");

        foreach (var made in new[] { onPi, free, other })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        var went = harness.FileSystem.DirectorySize(free);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.DeleteDirectory), other);
        var deleted = await Service(harness, new HashSet<HostId> { Pi }, hostDisk: untold)
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, deleted.Outcome.ExitCode);
        Assert.Contains(
            $"ssh pi: its copy at '{onPi}' stays, and is still recorded: {KnownCauses.Refusal(Assert.Single(untold.Raised)).Message.TrimEnd('.')}"
            + $"; 1 mutation worker(s) kept in it were removed before that, {DiskSpace.Size(went)}",
            deleted.Outcome.Details ?? []);
        Assert.Equal((false, true, true), (Directory.Exists(free), Directory.Exists(other), Directory.Exists(onPi)));
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// Copies are kept under a worktree's name, and a worktree made by hand, or by another tool, outside the worktrees
    /// root can be kept under the same one. While it still exists its copies are left for it - deleting a name with no
    /// worktree in the root takes nothing of it - and once it is gone, deleting the name removes what it left.
    /// </summary>
    [Fact]
    public async Task AWorktreeOfTheNameElsewhere_KeepsItsCopiesWhileItExists()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var elsewhere = Tree(temp, "elsewhere", "feature");
        var onPi = hosts.Combine("repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        Record(harness).Claim(layout, Entry(onPi, elsewhere));
        var service = Service(harness, new HashSet<HostId> { Pi });

        var kept = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, kept.Outcome.ExitCode);
        Assert.Equal(
            $"No worktree named 'feature' is here or in git's record. The copies kept under that name on hosts are the worktree's at '{elsewhere}', "
            + "which still exists, so they were left for it.",
            kept.Outcome.Message);
        Assert.True(Directory.Exists(onPi));

        Directory.Delete(elsewhere);
        var removed = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(removed.Succeeded, removed.Outcome.Message);
        Assert.Equal([$"ssh pi: removed its copy at '{onPi}', of the worktree that was at '{elsewhere}'"], removed.Outcome.Details);
        Assert.False(Directory.Exists(onPi));
        Assert.Empty(Record(harness).Of(layout, "feature"));
    }

    /// <summary>
    /// A copy a run is building in is never removed from under it: the removal takes the lock a leg takes, and a copy
    /// held stays, recorded, with the run that holds it named - and the deletion ends with the lock's own code. Once
    /// the run lets go, deleting the worktree again removes it.
    /// </summary>
    [Fact]
    public async Task ACopyARunIsUsing_Stays_UntilTheRunLetsGo()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var onPi = hosts.Combine("repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Record(harness).Claim(layout, Entry(onPi, created.Path));

        var building = await Lock(harness).TryAcquireAsync(
            layout,
            new LockRequest { Host = Pi.ToString(), Tree = onPi, Variant = "linux-x86_64-debug", Scope = LockScope.TreeShared, RunId = RunId.New(), Command = "test" },
            cancellationToken);
        Assert.NotNull(building.Handle);

        var service = Service(harness, new HashSet<HostId> { Pi });
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, deleted.Outcome.ExitCode);
        Assert.Contains(deleted.Outcome.Details ?? [], line => line.StartsWith($"ssh pi: its copy at '{onPi}' stays, and is still recorded: ", StringComparison.Ordinal)
            && line.Contains("running 'test'", StringComparison.Ordinal));
        Assert.True(Directory.Exists(onPi));

        HeldLock.Of(building).Release();
        var again = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(again.Succeeded, again.Outcome.Message);
        Assert.Equal([$"ssh pi: removed its copy at '{onPi}'"], again.Outcome.Details);
        Assert.False(Directory.Exists(onPi));
    }

    /// <summary>
    /// The keys a leg's copy is recorded, locked and removed under are the ones the leg itself uses: its tree's name
    /// as a worktree's is spelt, its host as the command line names it, and the copy LegRunPlan placed it in. A leg
    /// naming a worktree is synced as a run syncs it, a run's lock held as a run holds it, and deleting the worktree
    /// is refused that copy until the run lets go - then removes it, and forgets it.
    /// </summary>
    [Fact]
    public async Task ALegsCopy_IsRecordedLockedAndRemoved_UnderTheKeysTheLegItselfUses()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var layout = context.Layout;
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);

        var placing = new HarnessContext(layout, new HarnessConfig
        {
            Worktrees = context.Config.Worktrees,
            SshItems = { "pi" },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = hosts.Combine("repo") } } },
        });
        var selected = new SelectedLeg("remote", new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Worktree = "feature" });
        var report = new HostReport { Host = Pi, Os = "linux", Processor = "x86_64" };
        var leg = Assert.Single(LegRunPlan.From(
            placing, new LegsReport([new LegPlacement(selected, report, null)], [report], Named: false), harness.Platform, out _));

        await Sync(harness).SyncAsync(
            leg.TreeRoot, new RecordingTransport(Local(harness), reports: leg.Host.Host), leg.HostTreeRoot, new SyncOptions(), cancellationToken);

        var recorded = Assert.Single(Record(harness).Of(layout, "feature"));
        Assert.Equal((Pi.ToString(), leg.HostTreeRoot), (recorded.Host, recorded.Path));
        Assert.True(Record(harness).SameTree(leg.TreeRoot, recorded.Tree));

        var building = await Lock(harness).TryAcquireAsync(
            layout,
            new LockRequest
            {
                Host = leg.Host.Host.ToString(),
                Tree = leg.HostTreeRoot,
                Variant = leg.Variant.DirectoryName,
                Scope = LockScope.TreeShared,
                RunId = RunId.New(),
                Command = "test",
            },
            cancellationToken);
        Assert.NotNull(building.Handle);

        var service = Service(harness, new HashSet<HostId> { Pi });
        var refused = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.True(Directory.Exists(leg.HostTreeRoot));

        HeldLock.Of(building).Release();
        var removed = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(removed.Succeeded, removed.Outcome.Message);
        Assert.False(Directory.Exists(leg.HostTreeRoot));
        Assert.Empty(Record(harness).Of(layout, "feature"));
    }

    /// <summary>
    /// A host that fails to remove its copy keeps it recorded, and the deletion ends with the highest code a copy was
    /// left with: here a file failure met there (16), over a host that could not be asked (15).
    /// </summary>
    [Fact]
    public async Task AHostThatFailsToRemoveItsCopy_KeepsItRecorded_AndTheDeletionEndsWithTheHighestCode()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(Path.Combine(onPi, "build"));

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(hosts.Combine("mac", "repo.worktree-feature"), created.Path, Mac));
        record.Claim(layout, Entry(onPi, created.Path));

        var service = Service(harness, new HashSet<HostId> { Pi }, new HoldsOpen(harness.FileSystem, "build"));
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.Contains("2 of its copies on hosts are not yet dealt with", deleted.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains(deleted.Outcome.Details ?? [], line => line.StartsWith($"ssh pi: its copy at '{onPi}' stays, and is still recorded: '{onPi}' could not be removed whole", StringComparison.Ordinal));
        Assert.Equal(2, record.Of(layout, "feature").Count);
        Assert.True(Directory.Exists(RemovalAside.Of(onPi)));
    }

    /// <summary>
    /// A record that cannot be written as each copy goes loses nothing that was done: every copy removed is said to
    /// be, and to be still recorded, and the deletion ends in the code of the record's file failure (16), never a
    /// refusal; asked again, each host finds nothing to remove, and the record is brought in step.
    /// </summary>
    [Fact]
    public async Task ARecordThatCannotBeWritten_LosesNoLineOfWhatWasDone()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Record(harness).Claim(layout, Entry(onPi, created.Path));
        Record(harness).Claim(layout, Entry(onMac, created.Path, Mac));

        var both = new HashSet<HostId> { Pi, Mac };
        var deleted = await Service(harness, both, record: new WritesNoRecord(harness.FileSystem)).DeleteAsync(
            temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.Contains("2 of its copies on hosts are not yet dealt with", deleted.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains(deleted.Outcome.Details ?? [], line => line.StartsWith($"ssh pi: removed its copy at '{onPi}', and it could not be forgotten here", StringComparison.Ordinal));
        Assert.Contains(deleted.Outcome.Details ?? [], line => line.StartsWith($"ssh mac: removed its copy at '{onMac}', and it could not be forgotten here", StringComparison.Ordinal));
        Assert.False(Directory.Exists(onPi));
        Assert.False(Directory.Exists(onMac));

        var again = await Service(harness, both).DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(again.Succeeded, again.Outcome.Message);
        Assert.Equal([$"ssh pi: found nothing at '{onPi}' to remove", $"ssh mac: found nothing at '{onMac}' to remove"], again.Outcome.Details);
        Assert.Empty(Record(harness).Of(layout, "feature"));
    }

    /// <summary>
    /// A record that cannot be written where nothing is asked to remove a copy - a host nothing declares any more,
    /// whose entry is forgotten before any host is reached - leaves the copies after it dealt with all the same: the
    /// refusal is said as that one copy not yet dealt with, and counted among them, rather than ending the deletion
    /// over the copies it still had to ask about.
    /// </summary>
    [Fact]
    public async Task AFailureForOneCopy_LeavesTheRestDealtWith_AndIsSaidAsThatCopy()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var gone = HostId.Ssh("retired");
        const string onRetired = "/home/dev/repo.worktree-feature";
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);

        // The one that fails is recorded first, so the copy still to be asked about is the one lost if its refusal ends the asking.
        Record(harness).Claim(layout, Entry(onRetired, created.Path, gone));
        Record(harness).Claim(layout, Entry(onPi, created.Path));

        var deleted = await Service(harness, new HashSet<HostId> { Pi }, record: new WritesNoRecord(harness.FileSystem)).DeleteAsync(
            temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        // Both copies are left for the record's file failure, so the deletion ends in its code (16), never a refusal.
        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.Contains("2 of its copies on hosts are not yet dealt with", deleted.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains(
            deleted.Outcome.Details ?? [],
            line => line.StartsWith($"ssh retired: its copy at '{onRetired}' is not yet dealt with: ", StringComparison.Ordinal));
        Assert.Contains(
            deleted.Outcome.Details ?? [],
            line => line.StartsWith($"ssh pi: removed its copy at '{onPi}', and it could not be forgotten here", StringComparison.Ordinal));
        Assert.False(Directory.Exists(onPi));
    }

    /// <summary>
    /// An interruption while the hosts are asked stops the asking, says what was done before it - a copy removed then
    /// is no longer recorded, and nothing else would say it went - and leaves the rest recorded for the next request.
    /// </summary>
    [Fact]
    public async Task AnInterruptionWhileHostsAreAsked_SaysWhatWasDone_AndLeavesTheRestRecorded()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, interruption.Token);
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, interruption.Token);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, interruption.Token);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));
        record.Claim(layout, Entry(onMac, created.Path, Mac));

        var inspector = new RecordingInspector(host =>
        {
            if (host == Mac)
            {
                interruption.Cancel();
            }

            return Answering(host);
        });

        var deleted = await Service(harness, inspector).DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Ended(HarnessExit.Cancelled, deleted);
        Assert.Equal(
            "Worktree 'feature' was deleted, and the interruption came before every host holding a copy of it had been asked to remove it: "
            + "run 'dssharness delete-worktree feature' to ask the rest.",
            deleted.Outcome.Message);
        Assert.Equal([created.Path, $"ssh pi: removed its copy at '{onPi}'"], deleted.Outcome.Details);
        Assert.Equal([Entry(onMac, created.Path, Mac)], record.Of(layout, "feature"));
        Assert.True(Directory.Exists(onMac));
    }

    /// <summary>
    /// A record is read, not trusted: a path that is not where a worktree's copy is kept - here the main checkout's
    /// own copy - is never asked to be removed, and is forgotten, said as that.
    /// </summary>
    [Fact]
    public async Task ARecordedPathThatIsNoWorktreesCopy_IsNeverRemoved()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var mainCopy = hosts.Combine("repo");
        await Local(harness).CreateRootAsync(mainCopy, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Record(harness).Claim(layout, Entry(mainCopy, created.Path));

        var deleted = await Service(harness, new HashSet<HostId> { Pi }).DeleteAsync(
            temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Contains(
            $"ssh pi: '{mainCopy}' is not where a worktree's copy is kept, so nothing was asked to remove it, and it is no longer recorded",
            deleted.Outcome.Details ?? []);
        Assert.True(Directory.Exists(mainCopy));
        Assert.Empty(Record(harness).Of(layout, "feature"));
    }

    /// <summary>
    /// A host neither the worktree's own configuration nor the one the command runs in declares cannot be reached, now
    /// or later, so its copy is not asked about: it is forgotten, and named as left there, rather than failing every
    /// deletion of the name for good.
    /// </summary>
    [Fact]
    public async Task AHostNoLongerDeclared_HasItsCopyForgotten_AndNamed()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var gone = HostId.Ssh("retired");
        const string copy = "/home/dev/repo.worktree-feature";

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Record(harness).Claim(layout, Entry(copy, created.Path, gone));

        var inspector = new RecordingInspector(Answering);
        var deleted = await Service(harness, inspector).DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Contains(
            $"ssh retired: no configuration here declares it any more, so nothing was asked to remove its copy at '{copy}', which "
            + "stays there for you to remove, and is no longer recorded",
            deleted.Outcome.Details ?? []);
        Assert.Empty(inspector.Inspected);
        Assert.Empty(Record(harness).Of(layout, "feature"));
    }

    /// <summary>
    /// A host only the worktree's own branch declares is reached through the worktree's configuration, read before the
    /// worktree goes: the configuration the command runs in need not declare it, and its copy there is not forgotten
    /// as a host nothing declares.
    /// </summary>
    [Fact]
    public async Task AHostOnlyTheWorktreesOwnConfigurationDeclares_IsAskedThroughIt()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var gpu = HostId.Ssh("gpu");
        var onGpu = hosts.Combine("repo.worktree-feature");
        await Local(harness).CreateRootAsync(onGpu, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        harness.WriteConfig(created.Path, new HarnessConfig
        {
            Worktrees = new WorktreeSettings { Root = ".wt", PathBudgetReserve = 5, PathBudgetMargin = 2 },
            SshItems = { "pi", "mac", "gpu" },
            Hosts = new HostsConfig
            {
                Ssh =
                {
                    ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" },
                    ["mac"] = new SshHostConfig { RepositoryPath = "/Users/dev/repo" },
                    ["gpu"] = new SshHostConfig { RepositoryPath = "/srv/repo" },
                },
            },
        });
        Record(harness).Claim(layout, Entry(onGpu, created.Path, gpu));

        var inspector = new RecordingInspector(Answering);
        var deleted = await Service(harness, inspector).DeleteAsync(temp.Path, "feature", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Contains($"ssh gpu: removed its copy at '{onGpu}'", deleted.Outcome.Details ?? []);
        Assert.Equal([gpu], inspector.Inspected);
        Assert.False(Directory.Exists(onGpu));
    }

    /// <summary>
    /// The record is read again once the removal holds every copy it takes: a worktree of the same name elsewhere can
    /// claim a copy after the removal first read the record and before it holds the copy - as its own sync may, once the
    /// deleted worktree is gone, and only then, since a sync claims a copy holding the lock the removal takes - and a copy
    /// it holds then is left for it, recorded as its own, and never removed from under it.
    /// </summary>
    [Fact]
    public async Task ACopyAnotherWorktreeClaimsBeforeTheRemovalHoldsIt_IsLeftForIt()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onMac, created.Path, Mac));
        record.Claim(layout, Entry(onPi, created.Path));
        var elsewhere = Tree(temp, "elsewhere", "feature");
        var claimed = new ClaimedOnceRead(harness.FileSystem, () => Assert.Null(Record(harness).Claim(layout, Entry(onPi, elsewhere))));

        var deleted = await Service(harness, new RecordingInspector(Answering), record: claimed).DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Contains($"ssh mac: removed its copy at '{onMac}'", deleted.Outcome.Details ?? []);
        Assert.Contains($"ssh pi: left '{onPi}' in place: the worktree at '{elsewhere}' has claimed it since", deleted.Outcome.Details ?? []);
        Assert.True(Directory.Exists(onPi));
        Assert.Equal([Entry(onPi, elsewhere)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// A copy re-claimed before the removal holds it by a tree whose way cannot be walked - its links lead round - is told by
    /// its spelling alone, so whether that is the deleted worktree cannot be told: the copy stays, recorded and refused, and
    /// the line says the walk failure - never that another worktree claimed it since, which nothing showed.
    /// </summary>
    [Fact]
    public async Task ACopyReclaimedByATreeWhoseWayCannotBeWalked_Stays_SayingSo_NeverClaimedSince()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onMac, created.Path, Mac));
        record.Claim(layout, Entry(onPi, created.Path));
        var round = hosts.Combine("round");
        var back = hosts.Combine("back");
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(round, back));
        Directory.CreateSymbolicLink(back, round);
        var unwalkable = Path.Combine(round, "feature");
        var claimed = new ClaimedOnceRead(harness.FileSystem, () => Assert.Null(Record(harness).Claim(layout, Entry(onPi, unwalkable))));

        var deleted = await Service(harness, new RecordingInspector(Answering), record: claimed).DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var said = Assert.Single(deleted.Outcome.Details ?? [], line => line.StartsWith("ssh pi:", StringComparison.Ordinal));

        Assert.StartsWith(
            $"ssh pi: its copy at '{onPi}' stays, and is still recorded: whether the worktree at '{unwalkable}' that holds it now is the one at '{created.Path}' cannot be told - ",
            said,
            StringComparison.Ordinal);
        Assert.DoesNotContain("claimed it since", said, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, deleted.Outcome.ExitCode);
        Assert.True(Directory.Exists(onPi));
        Assert.Equal([Entry(onPi, unwalkable)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// A copy re-claimed before the removal holds it by a tree whose way the system fails to walk - a fault that says
    /// nothing of where it leads - met once a copy before it was removed, is said as that one copy not yet dealt with, in
    /// the failure's own words and code, still recorded and still there; and the copy removed before it is still said to
    /// be, and forgotten. Raised out of the removal, the deletion ended on the fault and the removed copy's line was never
    /// said.
    /// </summary>
    [Fact]
    public async Task ACopyReclaimedByATreeWhoseWalkFails_AfterAnotherWasRemoved_IsNotYetDealtWith_AndTheRemovedOneSaid()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onMac, created.Path, Mac));
        record.Claim(layout, Entry(onPi, created.Path));
        var failing = hosts.Combine("failing", "feature");
        var claimed = new ClaimedOnceRead(new WalkFails(harness.FileSystem, failing), () => Assert.Null(Record(harness).Claim(layout, Entry(onPi, failing))));

        var deleted = await Service(harness, new RecordingInspector(Answering), record: claimed)
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(
            [$"ssh mac: removed its copy at '{onMac}'", $"ssh pi: its copy at '{onPi}' is not yet dealt with: '{failing}' could not be walked: Input/output error"],
            (deleted.Outcome.Details ?? []).Where(line => line.StartsWith("ssh ", StringComparison.Ordinal)));
        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.Equal((false, true), (Directory.Exists(onMac), Directory.Exists(onPi)));
        Assert.Equal([Entry(onPi, failing)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// A removal of many copies whose take of their locks - every one in one change of the lock file - fails leaves each copy
    /// it asked not yet dealt with, in the failure's code (16), still recorded and still there; and an entry forgotten
    /// before it is still said to be, and forgotten. Raised out of the removal, the clean ended on the lock file's failure
    /// and the forgotten entry's line was never said.
    /// </summary>
    [Fact]
    public async Task ATakeOfManyCopiesWhoseLockFileCannotBeWritten_LeavesEachNotYetDealtWith_AndTheForgottenOneSaid()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo");
        var unkept = new HostCopyEntry("e0", Pi.ToString(), onPi, GoneTree(temp, "e0"));
        var copies = new[] { 1, 2 }.Select(at => new HostCopyEntry($"e{at}", Pi.ToString(), onPi + $".worktree-e{at}", GoneTree(temp, $"e{at}"))).ToList();

        foreach (var entry in new[] { unkept }.Concat(copies))
        {
            record.Claim(context.Layout, entry);
        }

        foreach (var copy in copies)
        {
            await Local(harness).CreateRootAsync(copy.Path, CopyMark.Complete, token);
        }

        var runLock = new RunLock(new LockFileUnwritable(harness.FileSystem, context.Layout.LockFile), harness.Output, harness.Identity, harness.HostCopyRecord);
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), runLock, harness.FileSystem, harness.Platform);
        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, token);

        Assert.Equal(
            [
                $"ssh pi: '{onPi}' is not where a worktree's copy is kept, so nothing was asked to remove it, and it is no longer recorded",
                .. copies.Select(copy => $"ssh pi: its copy at '{copy.Path}' is not yet dealt with: "),
            ],
            removed.Lines.Select((line, at) => at == 0 ? line : line[..line.IndexOf("dealt with: ", StringComparison.Ordinal)] + "dealt with: "));
        Assert.All(removed.Lines.Skip(1), line => Assert.Contains($" could not be written: {LockFileUnwritable.Why} ", line, StringComparison.Ordinal));
        Assert.Equal(HarnessExit.FileFailed, removed.ExitCode);
        Assert.Equal(copies, record.All(context.Layout));
        Assert.All(copies, copy => Assert.True(Directory.Exists(copy.Path)));
        Assert.Empty(runLock.Read(context.Layout));
    }

    /// <summary>The real file system, but that a whole write of the repository's lock file fails, as a full disk refuses it.</summary>
    private sealed class LockFileUnwritable(IFileSystem inner, string lockFile) : PassThroughFileSystem(inner)
    {
        /// <summary>What the write fails with.</summary>
        public const string Why = "There is not enough space on the disk.";

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(lockFile), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException(Why);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A deletion whose first look at a recorded copy of another tree fails to walk that tree's way - a fault that says
    /// nothing of where it leads - after an entry it forgets says that copy not yet dealt with, in the failure's own words
    /// and code (16), still recorded; and the forgotten entry is still said to be, and forgotten. Raised out of the
    /// removal, the deletion ended on the fault and the forgotten entry's line was never said.
    /// </summary>
    [Fact]
    public async Task ACopyOfATreeWhoseWalkFailsAtTheFirstLook_AfterAForgottenOne_IsNotYetDealtWith_AndTheForgottenOneSaid()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        const string onRetired = "/home/dev/repo.worktree-feature";
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var failing = hosts.Combine("failing", "feature");

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onRetired, created.Path, HostId.Ssh("retired")));
        record.Claim(layout, Entry(onPi, failing));

        var deleted = await Service(harness, new RecordingInspector(Answering), record: new WalkFails(harness.FileSystem, failing))
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(
            [
                $"ssh retired: no configuration here declares it any more, so nothing was asked to remove its copy at '{onRetired}', which stays there for you to remove, and is no longer recorded",
                $"ssh pi: its copy at '{onPi}' is not yet dealt with: '{failing}' could not be walked: Input/output error",
            ],
            (deleted.Outcome.Details ?? []).Where(line => line.StartsWith("ssh ", StringComparison.Ordinal)));
        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.Equal([Entry(onPi, failing)], record.Of(layout, "feature"));
        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A deletion whose own worktree's way the system fails to walk, once the worktree is gone, tells no copy its own or
    /// another's: each is not yet dealt with, in the failure's own words and code (16), still recorded and still there,
    /// and the deletion is still said, the worktree gone. Raised out of the removal, the deletion ended on a bare file
    /// failure and said neither that the worktree was deleted nor what became of its copies.
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseOwnTreesWalkFails_LeavesEachCopyNotYetDealtWith_AndIsStillSaid()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        const string onRetired = "/home/dev/repo.worktree-feature";
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onRetired, created.Path, HostId.Ssh("retired")));
        record.Claim(layout, Entry(onPi, created.Path));

        var deleted = await Service(harness, new RecordingInspector(Answering), record: new WalkFails(harness.FileSystem, created.Path))
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(
            [
                $"ssh retired: its copy at '{onRetired}' is not yet dealt with: '{created.Path}' could not be walked: Input/output error",
                $"ssh pi: its copy at '{onPi}' is not yet dealt with: '{created.Path}' could not be walked: Input/output error",
            ],
            (deleted.Outcome.Details ?? []).Where(line => line.StartsWith("ssh ", StringComparison.Ordinal)));
        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.Contains("2 of its copies on hosts are not yet dealt with", deleted.Outcome.Message, StringComparison.Ordinal);
        Assert.StartsWith("Worktree 'feature' was deleted", deleted.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal([Entry(onRetired, created.Path, HostId.Ssh("retired")), Entry(onPi, created.Path)], record.Of(layout, "feature"));
        Assert.Equal((false, true), (Directory.Exists(created.Path), Directory.Exists(onPi)));
    }

    /// <summary>
    /// The disk a removal reads the record of hosts' copies from, on which <paramref name="claim"/> - another worktree's
    /// claim of a copy - lands once: at the first walk of a tree's links after the removal first read the record, before
    /// it takes any copy's lock - the one window a sync's claim has, which takes the copy's lock as the removal does.
    /// </summary>
    private sealed class ClaimedOnceRead(IFileSystem inner, Action claim) : PassThroughFileSystem(inner)
    {
        private bool _read;
        private bool _claimed;

        public override Stream OpenRead(string path)
        {
            _read |= string.Equals(Path.GetFileName(path), HostCopyRecord.FileName, StringComparison.Ordinal);
            return base.OpenRead(path);
        }

        public override string ResolveLinks(string path)
        {
            Claimed();
            return base.ResolveLinks(path);
        }

        public override string ResolveLinks(string path, Action<string, string> followed)
        {
            Claimed();
            return base.ResolveLinks(path, followed);
        }

        private void Claimed()
        {
            if (_read && !_claimed)
            {
                _claimed = true;
                claim();
            }
        }
    }

    /// <summary>The real file system, but that a walk of <paramref name="failing"/>'s links fails, as a fault of the system's says nothing of where it leads.</summary>
    private sealed class WalkFails(IFileSystem inner, string failing) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => string.Equals(path, failing, StringComparison.Ordinal) ? throw new IOException($"'{path}' could not be walked: Input/output error") : base.ResolveLinks(path);

        public override string ResolveLinks(string path, Action<string, string> followed)
            => string.Equals(path, failing, StringComparison.Ordinal) ? throw new IOException($"'{path}' could not be walked: Input/output error") : base.ResolveLinks(path, followed);
    }

    /// <summary>
    /// A worktree whose directory was removed by hand, which git still records, has its copies removed when its
    /// record is cleared: the deletion's last part runs on that path as on the ordinary one.
    /// </summary>
    [Fact]
    public async Task AWorktreeRemovedByHand_HasItsCopiesRemoved_WithGitsRecordOfIt()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var onPi = hosts.Combine("repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Record(harness).Claim(layout, Entry(onPi, created.Path));
        harness.FileSystem.DeleteDirectory(created.Path);

        var deleted = await Service(harness, new HashSet<HostId> { Pi }).DeleteAsync(
            temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Contains($"ssh pi: removed its copy at '{onPi}'", deleted.Outcome.Details ?? []);
        Assert.False(Directory.Exists(onPi));
        Assert.Empty(Record(harness).Of(layout, "feature"));
    }

    /// <summary>
    /// A worktree's copy its WSL recorded - the tree spelt as WSL spells it, its place on Windows beside it - is that very
    /// worktree's to its deletion on Windows, told by which tree it is and never by its spelling: removed as its own, never
    /// said to be another worktree's.
    /// </summary>
    [Fact]
    public async Task AWorktreesCopyItsWslRecorded_IsRemovedAsItsOwn_WhenItIsDeletedOnWindows()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var onPi = hosts.Combine("repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Assert.SkipWhen(created.Path.StartsWith('/'), "Only Windows names a worktree by a place its WSL records beside its own spelling.");
        Record(harness).Claim(layout, new HostCopyEntry("feature", Pi.ToString(), onPi, "/mnt/d/src/repo-feature") { Place = created.Path });

        var deleted = await Service(harness, new HashSet<HostId> { Pi }).DeleteAsync(
            temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal([created.Path, $"ssh pi: removed its copy at '{onPi}'"], deleted.Outcome.Details);
        Assert.False(Directory.Exists(onPi));
        Assert.Empty(Record(harness).Of(layout, "feature"));
    }

    /// <summary>
    /// A record that cannot be read removes nothing, and says so: the worktree is still deleted, the command fails,
    /// and the record is left as it was. A name with nothing here or in git's record is then not said to be no
    /// worktree, since whether a host holds a copy of one cannot be told.
    /// </summary>
    [Fact]
    public async Task AnUnreadableRecord_RemovesNothing_AndSaysSo()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        var path = HostCopyRecord.PathOf(layout);
        Directory.CreateDirectory(layout.HostCopiesDirectory);
        File.WriteAllText(path, "not json");
        var service = Service(harness, new HashSet<HostId> { Pi });

        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, deleted.Outcome.ExitCode);
        Assert.StartsWith("Worktree 'feature' was deleted, and none of its copies on hosts was removed: ", deleted.Outcome.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(created.Path));

        var unknown = await service.DeleteAsync(temp.Path, "nothing", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, unknown.Outcome.ExitCode);
        Assert.StartsWith(
            "No worktree named 'nothing' is here or in git's record, and whether a host holds a copy of one cannot be told: ",
            unknown.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Equal("not json", File.ReadAllText(path));
    }

    /// <summary>A name with no worktree, nothing in git's record and no copy recorded is no worktree at all.</summary>
    [Fact]
    public async Task ANameWithNothingRecordedAnywhere_IsNoWorktree()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var deleted = await Service(harness, new HashSet<HostId>()).DeleteAsync(
            temp.Path, "nothing", force: false, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, deleted.Outcome.ExitCode);
        Assert.Equal("No worktree named 'nothing'.", deleted.Outcome.Message);
    }

    /// <summary>
    /// The far side lists the worktree copies it keeps beside the main copy - each directory named for the main copy
    /// and a worktree's name - with what each one's marker says and how much its files hold, spelt from the
    /// repositoryPath it was asked about, as a sync records a copy, and nothing else that directory holds.
    /// </summary>
    [Fact]
    public async Task TheFarSide_ListsTheCopiesBesideItsMainCopy_WithWhatEachMarkerSays_AndHowMuchEachHolds()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var transport = Local(harness);
        var cancellationToken = TestContext.Current.CancellationToken;
        var main = hosts.Combine("src", "repo");

        await transport.CreateRootAsync(main + ".worktree-alpha", CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(main + ".worktree-alpha", "main.c"), "int main;");
        await transport.CreateRootAsync(main + ".worktree-beta", CopyMark.AdoptionStopped, cancellationToken);
        Directory.CreateDirectory(main + ".worktree-gamma");
        File.WriteAllText(Path.Combine(main + ".worktree-gamma", "work.txt"), "somebody's");
        Directory.CreateDirectory(Path.Combine(main + ".worktree-delta", HarnessLayout.DirectoryName));
        File.WriteAllText(Path.Combine(main + ".worktree-delta", HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");
        Directory.CreateDirectory(main);
        Directory.CreateDirectory(main + ".worktree-");
        Directory.CreateDirectory(hosts.Combine("src", "other.worktree-alpha"));
        File.WriteAllText(main + ".worktree-file", "a file, not a copy");

        var repositoryPath = OperatingSystem.IsWindows() ? main.Replace('\\', '/') : main;
        var found = await transport.ListCopiesAsync(repositoryPath, cancellationToken);

        Assert.Equal(["alpha", "beta", "delta", "gamma"], found.Select(copy => copy.Name));
        Assert.Equal([.. found.Select(copy => HostCopies.ForWorktree(repositoryPath, copy.Name))], found.Select(copy => copy.Path));
        Assert.Equal([CopyOrigin.Made, CopyOrigin.TakenOver, CopyOrigin.Unreadable, CopyOrigin.Unmarked], found.Select(copy => copy.Origin));
        Assert.Equal([.. found.Select(copy => harness.FileSystem.DirectorySize(hosts.Combine("src", "repo" + HostCopies.WorktreeSuffix + copy.Name)))], found.Select(copy => copy.Bytes));
        Assert.True(found[0].Bytes > "int main;".Length);
        Assert.Equal(Environment.MachineName, found[0].CreatedBy);
        Assert.NotNull(found[0].CreatedUtc);
        Assert.Contains("this build cannot read it", found[2].Problem, StringComparison.Ordinal);
        Assert.Null(found[3].CreatedBy);

        Assert.Empty(await transport.ListCopiesAsync(hosts.Combine("nowhere", "repo"), cancellationToken));
    }

    /// <summary>
    /// Mutation workers are kept in the tree they copy, in its slot for them: listed from there, by the names they are
    /// kept under, and never among the worktree copies - nor a worktree copy among them, nor a copy
    /// named on from the tree's name.
    /// </summary>
    [Fact]
    public async Task MutationWorkers_AreKeptInTheirTreesSlot_ListedApartFromWorktreeCopies()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var transport = Local(harness);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("src", "repo");

        await transport.CreateRootAsync(Worker(tree, "357e24cw-1"), CopyMark.Complete, cancellationToken);
        await transport.CreateRootAsync(Worker(tree, "357e24cw-2"), CopyMark.Complete, cancellationToken);
        await transport.CreateRootAsync(HostCopies.ForWorktree(tree, "alpha"), CopyMark.Complete, cancellationToken);
        await transport.CreateRootAsync(tree + ".other-357e24cw-3", CopyMark.Complete, cancellationToken);

        var workers = await transport.ListInSlotAsync(tree, HarnessLayout.MutationsDirectoryName, _ => true, cancellationToken);
        var worktrees = await transport.ListCopiesAsync(tree, cancellationToken);

        Assert.Equal(["357e24cw-1", "357e24cw-2"], workers.Select(copy => copy.Name));
        Assert.Equal([Path.Combine(tree, ".m", "357e24cw-1"), Path.Combine(tree, ".m", "357e24cw-2")], workers.Select(copy => copy.Path));
        Assert.All(workers, copy => Assert.Equal(CopyOrigin.Made, copy.Origin));
        Assert.Equal(["alpha"], worktrees.Select(copy => copy.Name));
        Assert.Empty(await transport.ListInSlotAsync(hosts.Combine("src", "other"), HarnessLayout.MutationsDirectoryName, _ => true, cancellationToken));
    }

    /// <summary>
    /// A copy beside a worktree's copy that is named on from that copy's
    /// name is no worktree's copy: the listing of the copies beside the main one never holds it - nor weighs it,
    /// which a build directory of gigabytes makes slow - nor anything else spelt as no copy's name is.
    /// </summary>
    [Fact]
    public async Task ACopyNamedOnFromAWorktreesCopy_IsNeverListedAsAWorktreesCopy_NorWeighed()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var main = hosts.Combine("src", "repo");

        await Local(harness).CreateRootAsync(main + ".worktree-alpha", CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(main + ".worktree-alpha.other-357e24cw-1", CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(main + ".worktree-lead--a1", CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(main + ".worktree-lead--a1.other-357e24cs-2", CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(main + ".worktree-Mine");
        Directory.CreateDirectory(main + ".worktree-a_b");

        var weighed = new Weighs(harness.FileSystem);
        var found = await Local(harness, weighed).ListCopiesAsync(main, cancellationToken);

        Assert.Equal(["alpha", "lead--a1"], found.Select(copy => copy.Name));
        Assert.Equal(["repo.worktree-alpha", "repo.worktree-lead--a1"], weighed.Weighed.Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// One copy's marker costs what that marker costs to read, however many copies are kept beside it: asked of a copy with
    /// another beside it, nothing is weighed, no directory is listed - the one both are in among them - and no file of the
    /// other is opened, its marker among them. Red where one copy's marker is read by listing the copies beside it.
    /// </summary>
    [Fact]
    public async Task OneCopysMarker_IsReadWithNothingWeighedOrListed_AndNoFileOfTheCopyBesideItOpened()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var main = hosts.Combine("src", "repo");
        var alpha = main + ".worktree-alpha";
        var beta = main + ".worktree-beta";

        await Local(harness).CreateRootAsync(alpha, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(beta, CopyMark.Complete, cancellationToken);

        var disk = new Weighs(harness.FileSystem);

        Assert.Equal(new CopyMarkerRead(CopyOrigin.Made), await Local(harness, disk).ReadMarkerAsync(alpha, cancellationToken: cancellationToken));
        Assert.Empty(disk.Weighed);
        Assert.Empty(disk.Listed);
        Assert.Contains(Path.Combine(alpha, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), disk.Given);
        Assert.All(disk.Given, file => Assert.StartsWith(alpha + Path.DirectorySeparatorChar, file, StringComparison.Ordinal));

        Assert.Equal(
            new CopyMarkerRead(CopyOrigin.Made) { Holds = new CopyHolding(Bytes: harness.FileSystem.DirectorySize(alpha)) },
            await Local(harness, disk).ReadMarkerAsync(alpha, weigh: true, cancellationToken));
        Assert.Equal([alpha], disk.Weighed);
        Assert.Empty(disk.Listed);
    }

    /// <summary>A copy's name is lower-case letters and digits joined by hyphens, as a worktree's and an agent's are spelt, and nothing else.</summary>
    [Theory]
    [InlineData("alpha", true)]
    [InlineData("a1", true)]
    [InlineData("my-tree-2", true)]
    [InlineData("lead--a1", true)]
    [InlineData("", false)]
    [InlineData("Alpha", false)]
    [InlineData("a_b", false)]
    [InlineData("a b", false)]
    [InlineData("-alpha", false)]
    [InlineData("alpha-", false)]
    [InlineData("alpha.other-357e24cw-1", false)]
    [InlineData("alpha.beta", false)]
    [InlineData("alpha\n", false)]
    public void ACopysName_IsSpeltAsAWorktreesIs(string name, bool expected)
        => Assert.Equal(expected, HostCopies.IsCopyName(name));

    /// <summary>
    /// The mutation workers kept in a tree go with it, of whichever variant, a self-test's among them, with what an
    /// unfinished removal of one left aside: each a sync made is removed and its claim forgotten; one a sweep still
    /// running holds is left, as held; a directory under a worker's name that nothing says the harness made is left, as
    /// somebody's - as is one the harness took over, which was somebody's first; one whose marker cannot be read is left
    /// as not removed, since what it is cannot be told; and what in the slot is named as no worker, another tree's
    /// workers, what is named as the aside of no worker, and a copy named on from the
    /// tree's name are never touched, nor said. Asked only to measure, it says the same and removes nothing.
    /// </summary>
    [Fact]
    public async Task TheWorkersInATree_AreRemoved_ButForOneInUse_AndOneNobodyMade()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("src", "repo.worktree-alpha");
        var other = hosts.Combine("src", "repo");
        var swept = Worker(tree, "357e24cw-1");
        var selfTest = Worker(tree, "357e24cs-1");
        var held = Worker(tree, "c41a8a5w-1");
        var somebodys = Worker(tree, "357e24cw-5");
        var notes = Worker(tree, "notes");
        var takenOver = Worker(tree, "357e24cw-3");
        var damaged = Worker(tree, "357e24cw-4");
        var aside = RemovalAside.Of(Worker(tree, "357e24cw-2"));
        var anothers = Worker(other, "357e24cw-1");
        var anothersAside = RemovalAside.Of(Worker(other, "357e24cw-2"));
        var nobodys = Path.Combine(tree, HarnessLayout.MutationsDirectoryName, "." + RemovalAside.Suffix);
        var strangers = RemovalAside.Of(Worker(tree, "notes"));
        var beside = tree + ".other-357e24cw-6";

        foreach (var made in new[] { swept, selfTest, held, anothers, beside })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        foreach (var whose in new[] { somebodys, notes })
        {
            Directory.CreateDirectory(whose);
            File.WriteAllText(Path.Combine(whose, "notes.txt"), "somebody's");
        }

        await Local(harness).CreateRootAsync(takenOver, CopyMark.AdoptionStopped, cancellationToken);
        File.WriteAllText(Path.Combine(takenOver, "work.txt"), "somebody's, before it was a copy");
        Directory.CreateDirectory(Path.Combine(damaged, HarnessLayout.DirectoryName));
        File.WriteAllText(Path.Combine(damaged, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");

        foreach (var left in new[] { aside, anothersAside, nobodys, strangers })
        {
            Directory.CreateDirectory(left);
            File.WriteAllText(Path.Combine(left, "part.o"), "what a removal left");
        }

        var claims = new Claims { Held = { [held] = "run 20261007-101500-abcd, process 4242 on this machine" } };
        var transport = Local(harness, claims: claims);
        var sizes = new[] { selfTest, swept, aside }.Select(harness.FileSystem.DirectorySize).ToList();

        var expected = new[] { selfTest, swept, aside }.Zip(sizes, (path, bytes) => new WorkerRemoved(path, bytes)).ToList();
        var unreadable = Assert.Single(
            await transport.ListInSlotAsync(tree, HarnessLayout.MutationsDirectoryName, _ => true, cancellationToken),
            copy => copy.Origin == CopyOrigin.Unreadable);
        var left_ = new[]
        {
            new WorkerLeft(takenOver, "the harness took over a directory that was there, which is yours to remove", WorkerLeftAs.Somebodys),
            new WorkerLeft(damaged, $"its marker cannot be read: {unreadable.Problem!.TrimEnd('.')}", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused),
            new WorkerLeft(somebodys, "nothing there says the harness made it, so it is yours to remove", WorkerLeftAs.Somebodys),
            new WorkerLeft(held, "a sweep still running holds it: run 20261007-101500-abcd, process 4242 on this machine", WorkerLeftAs.Held),
        };

        var measured = await transport.RemoveWorkersAsync(tree, measureOnly: true, cancellationToken);

        Assert.Equal(expected, measured.Removed);

        // Asked only to measure, what each left holds is said too: it is there still.
        Assert.Equal(left_.Select(left => left with { Holds = new CopyHolding(harness.FileSystem.DirectorySize(left.Path)) }), measured.Left);
        Assert.True(measured.Measured, "what it names as removed only would go, and stands");
        Assert.All(new[] { swept, selfTest, held, somebodys, takenOver, damaged, aside }, path => Assert.True(Directory.Exists(path), path));
        Assert.Empty(claims.Forgotten);

        var removed = await transport.RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Equal(expected, removed.Removed);
        Assert.Equal(left_, removed.Left);
        Assert.Equal(sizes.Sum(), removed.Bytes);
        Assert.Equal(left_[3], removed.Kept);
        Assert.False(removed.Measured);
        Assert.Equal(LegVerdict.RefusedLocked, removed.Verdict);
        Assert.False(removed.Interrupted);
        Assert.All(new[] { swept, selfTest, aside }, path => Assert.False(Directory.Exists(path), path));
        Assert.All(
            new[] { held, somebodys, notes, takenOver, damaged, anothers, anothersAside, nobodys, strangers, beside },
            path => Assert.True(Directory.Exists(path), path));
        Assert.Equal([selfTest, swept], claims.Forgotten);

        // No slot in a tree, or no tree: nothing to remove, and nothing said.
        Assert.Equal((0, 0), Counted(await transport.RemoveWorkersAsync(hosts.Combine("src", "another"), cancellationToken: cancellationToken)));
        Assert.Equal((0, 0), Counted(await transport.RemoveWorkersAsync(hosts.Combine("nowhere", "repo"), cancellationToken: cancellationToken)));

        static (int, int) Counted(WorkersRemoval removal) => (removal.Removed.Count, removal.Left.Count);
    }

    /// <summary>
    /// A volume mounted on the slot a tree keeps its mutation workers in refuses their removal and their measuring alike,
    /// before any goes, naming the slot as the mounted volume it is, in the code of a file failure the harness met: nothing
    /// on that volume is removed, its workers included. Gone into by its path, as before, every worker on it was removed.
    /// </summary>
    [Fact]
    public async Task TheWorkersOnAVolumeMountedOnTheirSlot_AreNeitherRemovedNorMeasured_AndTheMountedVolumeSaid()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("src", "repo.worktree-alpha");
        var worker = Worker(tree, "357e24cw-1");
        var slot = Path.Combine(tree, HarnessLayout.MutationsDirectoryName);

        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");

        var transport = Local(harness, new MountedAt(harness.FileSystem, slot));

        foreach (var measureOnly in new[] { true, false })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.RemoveWorkersAsync(tree, measureOnly, cancellationToken));

            Assert.Equal(
                (HarnessExit.FileFailed, $"'{slot}' could not be looked in: '{slot}' is never gone into: {HeldDirectory.MountedThere}"),
                (refused.ExitCode, refused.Message));
        }

        Assert.Equal("int main;", File.ReadAllText(Path.Combine(worker, "main.c")));
    }

    /// <summary>
    /// A worker whose marker says somebody's by the time it is removed - taken over since it was listed, or its marker
    /// gone - is left where it is and said as which: never said removed, nor its claim forgotten, for a directory that
    /// is still there.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWorkerNoLongerTheHarnesssByTheTimeItIsRemoved_IsLeft_AndNeverSaidRemoved(bool takenOver)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var worker = Worker(tree, "357e24cw-1");
        var marker = Path.Combine(worker, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");

        // Asked about between its listing and its removal, which is when its marker changes hands, or goes.
        var claims = new Claims
        {
            Asked = _ =>
            {
                if (takenOver)
                {
                    File.WriteAllText(marker, """{"CreatedUtc":"2026-10-07T12:00:00Z","CreatedBy":"builder","Adopted":true,"Completed":true}""");
                }
                else
                {
                    File.Delete(marker);
                }
            },
        };

        var removal = await Local(harness, claims: claims).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Empty(removal.Removed);
        Assert.Equal(
            [
                new WorkerLeft(
                    worker,
                    takenOver ? "the harness took over a directory that was there, which is yours to remove" : "nothing there says the harness made it, so it is yours to remove",
                    WorkerLeftAs.Somebodys),
            ],
            removal.Left);
        Assert.True(File.Exists(Path.Combine(worker, "main.c")));
        Assert.Empty(claims.Forgotten);
    }

    /// <summary>
    /// What an unfinished removal left aside goes as a copy does, its marker last: a removal of it that a held file ends, or a
    /// stop part way, leaves it marked as the harness's still, said as why, and asking again removes it. Red where it is
    /// deleted whole at once: its marker goes with whatever goes first, or the stop is asked of nothing within it.
    /// </summary>
    /// <param name="stopped">Whether a stop comes once its first file has gone, rather than a file of it held open.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatARemovalLeftAside_GoesMarkerLast_SoOneThatStopsLeavesItMarked(bool stopped)
    {
        using var hosts = new TempDirectory();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var aside = RemovalAside.Of(Worker(tree, "357e24cw-2"));
        var held = Path.Combine(aside, "held.o");

        await Local(harness).CreateRootAsync(aside, CopyMark.Complete, cancellationToken);
        File.WriteAllText(held, "held open");
        File.WriteAllText(Path.Combine(aside, "part.o"), "what a removal left");

        IFileSystem disk = stopped ? new InterruptsOnceRemoved(harness.FileSystem, aside, stopping, partWay: true) : new HoldsOpen(harness.FileSystem, "held.o");
        var removal = await Local(harness, disk).RemoveWorkersAsync(tree, cancellationToken: stopping.Token);

        Assert.Equal(
            [
                stopped
                    ? new WorkerLeft(aside, "its removal was stopped part way, and asking again finishes it", WorkerLeftAs.NotRemoved, Code: HarnessExit.Cancelled)
                    : new WorkerLeft(
                        aside,
                        $"what a removal left aside could not be removed: The process cannot access '{held}' because it is being used by another process.",
                        WorkerLeftAs.NotRemoved,
                        Code: HarnessExit.FileFailed),
            ],
            removal.Left);
        Assert.Equal((stopped, 0), (removal.Interrupted, removal.Removed.Count));
        Assert.True(File.Exists(HarnessLayout.SyncedCopyMarkerIn(aside)));

        Assert.Equal([aside], (await Local(harness).RemoveWorkersAsync(tree, cancellationToken: cancellationToken)).Removed.Select(worker => worker.Path));
        Assert.False(Directory.Exists(aside));
    }

    /// <summary>
    /// What an unfinished removal left aside that still cannot be removed - something holds it, or it is not this
    /// user's to remove - is left as not removed, saying why, in the code of what left it so - a file failure the harness
    /// met (16) - and never as held by a sweep, which none holds it; it keeps no worker from going, and asking again
    /// removes it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatARemovalLeftAside_AndStillCannotRemove_IsLeftAsNotRemoved_AndTheWorkersGo(bool denied)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var free = Worker(tree, "357e24cw-1");
        var aside = RemovalAside.Of(Worker(tree, "357e24cw-2"));

        await Local(harness).CreateRootAsync(free, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(aside);
        File.WriteAllText(Path.Combine(aside, "part.o"), "what a removal left");

        var removal = await Local(harness, new HoldsOpen(harness.FileSystem, Path.GetFileName(aside), denied)).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Equal([free], removal.Removed.Select(worker => worker.Path));

        var left = Assert.Single(removal.Left);

        Assert.Equal((aside, WorkerLeftAs.NotRemoved), (left.Path, left.As));
        Assert.Equal($"what a removal left aside could not be removed: The process cannot access '{aside}' because it is being used by another process.", left.Why);
        Assert.Equal(left, removal.Kept);
        Assert.Equal((LegVerdict.FileFailed, (int?)HarnessExit.FileFailed), (removal.Verdict, removal.ExitCode));
        Assert.True(Directory.Exists(aside));

        Assert.Equal([aside], (await Local(harness).RemoveWorkersAsync(tree, cancellationToken: cancellationToken)).Removed.Select(worker => worker.Path));
        Assert.False(Directory.Exists(aside));
    }

    /// <summary>
    /// A tree named from this machine's home, as a host's repositoryPath is, has its workers' claims asked about where
    /// this machine keeps them, which is where a sweep claimed them: one a sweep still running holds is left, and one
    /// removed has its claim forgotten there - each still answered for as the caller spelt its tree.
    /// </summary>
    [Fact]
    public async Task AWorkerOfATreeNamedFromHome_IsAskedAboutWhereThisMachineKeepsIt()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.SkipWhen(home.Length == 0, "this account has no home, so no path is read from one");

        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        // Kept in the account's home, which is where a path from home is read from: the suite's temporary root is there
        // on most machines - told as this platform compares paths, since what is spelt from home below is cut from the
        // path by its length - and where it is not, a directory of this test's own is, removed with it. A home that
        // cannot be written to has nowhere to keep it, which is the machine's and nothing this test is about.
        using var hosts = InHome(home, harness.Platform.PathComparison);

        Assert.SkipWhen(hosts is null, $"nothing can be kept in this account's home, '{home}', so no path is read from one");
        var tree = hosts.Combine("src", "repo");
        var spelt = "~" + tree[home.Length..].Replace('\\', '/');
        var held = Worker(tree, "357e24cw-1");
        var free = Worker(tree, "357e24cw-2");

        foreach (var made in new[] { held, free })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        var bytes = harness.FileSystem.DirectorySize(free);
        var claims = new Claims { Held = { [held] = "run 20261007-101500-abcd, process 4242 on this machine" } };

        var removal = await Local(harness, claims: claims).RemoveWorkersAsync(spelt, cancellationToken: cancellationToken);

        Assert.StartsWith("~/", spelt, StringComparison.Ordinal);
        Assert.Equal([new WorkerRemoved(Worker(spelt, "357e24cw-2"), bytes)], removal.Removed);
        Assert.Equal(
            [new WorkerLeft(Worker(spelt, "357e24cw-1"), "a sweep still running holds it: run 20261007-101500-abcd, process 4242 on this machine", WorkerLeftAs.Held)],
            removal.Left);
        Assert.True(Directory.Exists(held), held);
        Assert.False(Directory.Exists(free), free);
        Assert.Equal([free], claims.Forgotten);
    }

    /// <summary>
    /// A copy beside a repositoryPath named from this machine's home whose marker does not read is named in the one spelling
    /// the configuration gives it, <c>~</c> kept, by the listing a dry run reads, by the reading of that one copy's marker a
    /// removal asks first, in the listing's very code and words, and by the removal alike - its marker read where this machine
    /// keeps it. Red where the listing names the copy as this machine spells it, or the one marker is looked for where the
    /// configuration spells the copy.
    /// </summary>
    [Fact]
    public async Task ACopyOfARepositoryNamedFromHome_WhoseMarkerDoesNotRead_IsNamedAlikeByTheListingAndTheRemoval()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.SkipWhen(home.Length == 0, "this account has no home, so no path is read from one");

        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var hosts = InHome(home, harness.Platform.PathComparison);

        Assert.SkipWhen(hosts is null, $"nothing can be kept in this account's home, '{home}', so no path is read from one");
        var main = hosts.Combine("src", "repo");
        var spelt = "~" + main[home.Length..].Replace('\\', '/');
        var copy = main + HostCopies.WorktreeSuffix + "delta";

        Directory.CreateDirectory(main);
        Directory.CreateDirectory(Path.Combine(copy, HarnessLayout.DirectoryName));
        File.WriteAllText(Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");

        var found = Assert.Single(await Local(harness).ListCopiesAsync(spelt, cancellationToken));
        var read = await Local(harness).ReadMarkerAsync(found.Path, cancellationToken: cancellationToken);
        var removal = await Assert.ThrowsAsync<HarnessException>(() => Local(harness).RemoveCopyAsync(found.Path, cancellationToken));
        var named = $" records how '{spelt}{HostCopies.WorktreeSuffix}delta' came to be, and this build cannot read it: it does not hold what this tool writes there. ";

        Assert.StartsWith("~/", spelt, StringComparison.Ordinal);
        Assert.Equal((CopyOrigin.Unreadable, HarnessExit.Refused), (found.Origin, found.ProblemCode));
        Assert.Equal(new CopyMarkerRead(CopyOrigin.Unreadable, found.ProblemCode, found.Problem), read);
        Assert.Contains(named, found.Problem, StringComparison.Ordinal);
        Assert.Contains(named, removal.Message, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, removal.ExitCode);
        Assert.True(Directory.Exists(copy));
    }

    /// <summary>
    /// A directory of a test's own within <paramref name="home"/> - under the suite's temporary root where that is in
    /// it, as <paramref name="comparison"/> tells, and directly in it otherwise - or <see langword="null"/> where
    /// nothing can be made there.
    /// </summary>
    private static TempDirectory? InHome(string home, StringComparison comparison)
    {
        try
        {
            return PathContainment.IsStrictlyInside(home, TestHost.TemporaryRoot, comparison)
                ? new TempDirectory()
                : new TempDirectory(home, ".dssharness-test-");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The transport this machine is reached through as a host knows the claims sweeps hold too: asked to remove a
    /// tree's workers, it leaves one a sweep still running holds.
    /// </summary>
    [Fact]
    public async Task ThisMachineReachedAsAHost_LeavesAWorkerASweepHolds()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var held = Worker(tree, "357e24cw-1");

        await Local(harness).CreateRootAsync(held, CopyMark.Complete, cancellationToken);

        var factory = new SyncTransportFactory(
            harness.FileSystem,
            new ManifestBuilder(harness.FileSystem, harness.Platform),
            harness.GitClient,
            Substitute.For<IHostCommandRunner>(),
            harness.Platform,
            harness.Windows,
            harness.Output,
            new Claims { Held = { [held] = "pid 1, run r" } },
            Lock(harness));

        var removal = await factory.For(new HostReport { Host = HostId.Local }).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Empty(removal.Removed);
        Assert.Equal([new WorkerLeft(held, "a sweep still running holds it: pid 1, run r", WorkerLeftAs.Held)], removal.Left);
        Assert.True(Directory.Exists(held));
    }

    /// <summary>
    /// The removal of the copies kept in a tree is one, for whichever slot it is given: it takes the slot and the
    /// family's own claims, removes each copy in that slot a sync made with what an earlier removal of one left aside,
    /// leaves one a run holds in the claims' own words and a directory nothing says a sync made as somebody's, and
    /// touches no copy in another slot - a mutation worker in the same tree stays, whatever the claims the transport was
    /// built with say - nor what was left aside under a name the family's claims do not take.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRemovalOfASlotsCopies_TakesTheSlotAndItsClaims_AndNoOtherSlotsCopy(bool measureOnly)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        string Spare(string name) => HarnessLayout.InSlot(tree, ".spares", name);
        var (free, held, worker, somebodys) = (Spare("1"), Spare("2"), Worker(tree, "357e24cw-1"), Spare("3"));
        var (aside, notOnes, workers) = (RemovalAside.Of(Spare("4")), RemovalAside.Of(Spare("notes")), RemovalAside.Of(Worker(tree, "357e24cw-2")));
        var ofWorkers = new Claims { Held = { [free] = "pid 9, run w" } };
        var spares = new SpareClaims { Held = { [held] = "pid 1, run r" } };
        var local = Local(harness, claims: ofWorkers);

        foreach (var copy in new[] { free, held, worker })
        {
            await local.CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        foreach (var directory in new[] { somebodys, aside, notOnes, workers })
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "left.txt"), "seven-7");
        }

        var removal = await local.RemoveInSlotAsync(tree, ".spares", spares, measureOnly, cancellationToken);

        Assert.Equal([free, aside], removal.Removed.Select(copy => copy.Path));
        Assert.Equal(7, removal.Removed[1].Bytes);
        Assert.Equal(
            [(held, "a run still running holds it: pid 1, run r", WorkerLeftAs.Held), (somebodys, removal.Left[^1].Why, WorkerLeftAs.Somebodys)],
            removal.Left.Select(left => (left.Path, left.Why, left.As)));
        Assert.All(removal.Left, left => Assert.Equal(KeptCopy.Leg, left.Copy));
        Assert.False(removal.Interrupted);

        // Measured, nothing goes; removed, the family's own go, and its claims alone are told so.
        Assert.Equal(measureOnly, Directory.Exists(free));
        Assert.Equal(measureOnly, Directory.Exists(aside));
        Assert.Equal(measureOnly ? [] : [Path.GetFullPath(free)], spares.Forgotten);
        Assert.Empty(ofWorkers.Forgotten);

        // The copy a run holds, somebody's directory, the worker of the other family and what a removal of one left
        // aside, and an aside spelt as no copy of this family, all stay.
        Assert.All(new[] { held, somebodys, worker, workers, notOnes }, kept => Assert.True(Directory.Exists(kept)));
    }

    /// <summary>
    /// A copy of a slot whether a run holds cannot be told - its lock does not read, a refusal (13) - met after a copy before it
    /// went is answered for alone: left as not removed in that refusal's code, its words said, so the copy that went before it
    /// is still said removed and forgotten, and the one after it still goes - measured, the same is said and nothing goes. Red
    /// where the refusal ends the removal, the copies gone before it said nowhere.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyWhetherARunHoldsCannotBeTold_IsLeftInItsRefusalsCode_TheCopiesThatWentStillSaid(bool measureOnly)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        string Spare(string name) => HarnessLayout.InSlot(tree, ".spares", name);
        var (before, untold, after) = (Spare("1"), Spare("2"), Spare("3"));
        var spares = new SpareClaims { Untellable = { [Path.GetFullPath(untold)] = new HarnessException(HarnessExit.Refused, "The lock of the copy does not read.") } };
        var local = Local(harness);

        foreach (var copy in new[] { before, untold, after })
        {
            await local.CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        var removal = await local.RemoveInSlotAsync(tree, ".spares", spares, measureOnly, cancellationToken);

        Assert.Equal([before, after], removal.Removed.Select(copy => copy.Path));
        Assert.Equal(
            [
                new WorkerLeft(untold, "The lock of the copy does not read.", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused)
                {
                    Copy = KeptCopy.Leg,
                    Holds = measureOnly ? new CopyHolding(harness.FileSystem.DirectorySize(untold)) : null,
                },
            ],
            removal.Left);
        Assert.Equal((LegVerdict.Failed, (int?)HarnessExit.Refused, false), (removal.Verdict, removal.ExitCode, removal.Interrupted));
        Assert.Equal(measureOnly ? [] : [Path.GetFullPath(before), Path.GetFullPath(after)], spares.Forgotten);
        Assert.Equal(measureOnly, Directory.Exists(before));
        Assert.Equal(measureOnly, Directory.Exists(after));
        Assert.True(Directory.Exists(untold));
    }

    /// <summary>
    /// A copy whose files cannot be counted is its own problem, never its listing's nor its slot's: listed, it is found with
    /// why, its marker still said, the others beside it weighed (<see cref="HostCopyFound.Unmeasured"/>); removed, it is
    /// left as not removed in the code of what kept it, a file failure the harness met (16), and the others go - measured,
    /// the same is said, with what it holds told as not counted (<see cref="CopyHolding.Unmeasured"/>), and nothing goes. Red
    /// where one copy that cannot be counted ends the listing or the removal.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyWhoseFilesCannotBeCounted_IsFoundWithWhy_AndLeftByARemoval_TheOthersStillDealtWith(bool measureOnly)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        string Spare(string name) => HarnessLayout.InSlot(tree, ".spares", name);
        var (before, uncounted, after) = (Spare("1"), Spare("2"), Spare("3"));
        var local = Local(harness, new CannotWeigh(harness.FileSystem, uncounted, denied: true));

        foreach (var copy in new[] { before, uncounted, after })
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        var why = new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say.");
        var found = await local.ListInSlotAsync(tree, ".spares", _ => true, cancellationToken);

        Assert.Equal([before, uncounted, after], found.Select(copy => copy.Path));
        Assert.Equal([null, why, null], found.Select(copy => copy.Unmeasured));
        Assert.All(found, copy => Assert.Equal((CopyOrigin.Made, copy.Unmeasured is null), (copy.Origin, copy.Bytes > 0)));

        var spares = new SpareClaims();
        var removal = await local.RemoveInSlotAsync(tree, ".spares", spares, measureOnly, cancellationToken);

        Assert.Equal([before, after], removal.Removed.Select(copy => copy.Path));
        Assert.Equal(
            [new WorkerLeft(uncounted, "what it holds could not be measured: the disk would not say.", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed)
            {
                Copy = spares.Copy,
                Holds = measureOnly ? new CopyHolding(Unmeasured: why) : null,
            }],
            removal.Left);
        Assert.Equal((LegVerdict.FileFailed, (int?)HarnessExit.FileFailed, false), (removal.Verdict, removal.ExitCode, removal.Interrupted));
        Assert.True(Directory.Exists(uncounted));
        Assert.Equal((measureOnly, measureOnly), (Directory.Exists(before), Directory.Exists(after)));
    }

    /// <summary>
    /// A host's copy whose files could not be counted there is listed with why in place of its size, in text and in
    /// <c>--json</c> - whose <c>bytes</c> is null beside <c>unmeasured</c> - and the size of them all says how many it is
    /// beside: never a copy of nothing. Red where it is listed as holding 0 bytes.
    /// </summary>
    [Fact]
    public void ACopyThatCouldNotBeMeasured_IsListedWithWhy_NeverAsHoldingNothing()
    {
        const string main = "/home/pi/repo";
        var unmeasured = new HostCopyFound("beta", main + ".worktree-beta", CopyOrigin.Made, Unmeasured: new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say."));
        var listing = new HostCopyListing
        {
            Hosts =
            [
                new HostCopiesAnswer(Pi, main)
                {
                    Copies =
                    [
                        new HostCopySeen(new HostCopyFound("alpha", main + ".worktree-alpha", CopyOrigin.Made, 1024), CopyStanding.Gone, "/gone/alpha"),
                        new HostCopySeen(unmeasured, CopyStanding.Gone, "/gone/beta"),
                    ],
                },
            ],
        };

        Assert.Equal(
            [
                $"ssh pi keeps 2 worktree copies beside '{main}', 1 KiB in all beside 1 that could not be measured",
                $"  {main}.worktree-alpha  1 KiB  gone from '/gone/alpha': 'dssharness clean --gone-copies' removes it",
                $"  {main}.worktree-beta  an unmeasured size (the disk would not say)  gone from '/gone/beta': 'dssharness clean --gone-copies' removes it",
            ],
            WorktreeReports.List([], listing, json: false).Details);

        using var document = JsonDocument.Parse(Assert.Single(WorktreeReports.List([], listing, json: true).Data!));
        var copies = document.RootElement.GetProperty("hosts")[0].GetProperty("copies");

        Assert.Equal((1024, JsonValueKind.Null), (copies[0].GetProperty("bytes").GetInt64(), copies[0].GetProperty("unmeasured").ValueKind));
        Assert.Equal((JsonValueKind.Null, "the disk would not say."), (copies[1].GetProperty("bytes").ValueKind, copies[1].GetProperty("unmeasured").GetString()));

        // As a host answers it: the code and the words together, checked as it is read.
        var answer = SyncServe.Answer(new SyncCopiesAnswer([unmeasured]));

        Assert.Equal([unmeasured], SyncServe.ReadAnswer<SyncCopiesAnswer>(answer)!.Copies);
        Assert.StartsWith(
            "The far side answered in a shape this build cannot read: Why what a copy holds could not be counted is given in words, never empty.",
            Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncCopiesAnswer>(answer.Replace("\"the disk would not say.\"", "\" \"", StringComparison.Ordinal))).Message,
            StringComparison.Ordinal);
        Assert.Equal(
            "Why what a copy holds could not be counted is given in the code of what kept it, never success.",
            Assert.Throws<ArgumentException>(() => new CopyUnmeasured(HarnessExit.Success, "the disk would not say.")).Message);

        // What it holds is one value, a count or why there is none: both, or neither, is no copy found, as made and as answered.
        const string one = $"What '{main}.worktree-beta' holds is given as how many bytes, or as why they could not be counted: one of the two, never both nor neither.";

        Assert.Equal(one, Assert.Throws<ArgumentException>(() => new HostCopyFound("beta", main + ".worktree-beta", CopyOrigin.Made, 0, Unmeasured: unmeasured.Unmeasured)).Message);
        Assert.Equal(one, Assert.Throws<ArgumentException>(() => new HostCopyFound("beta", main + ".worktree-beta", CopyOrigin.Made)).Message);
        Assert.StartsWith(
            $"The far side answered in a shape this build cannot read: {one}",
            Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncCopiesAnswer>(SyncServe.Answer(new SyncCopiesAnswer([listing.Hosts[0].Copies[0].Found]))
                .Replace("1024", "null", StringComparison.Ordinal)
                .Replace("worktree-alpha", "worktree-beta", StringComparison.Ordinal))).Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A worker whose removal stops at something held is left as not removed, saying what stopped it, in that failure's
    /// code (16), and keeps no other worker from going; asking again, once nothing holds it, removes the rest of it.
    /// </summary>
    [Fact]
    public async Task AWorkerWhoseRemovalStopsPartWay_IsLeftAsNotRemoved_AndTheOthersGo()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var stuck = Worker(tree, "357e24cw-1");
        var free = Worker(tree, "357e24cw-2");

        await Local(harness).CreateRootAsync(stuck, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(Path.Combine(stuck, "build"));
        File.WriteAllText(Path.Combine(stuck, "build", "held.o"), "held open");
        await Local(harness).CreateRootAsync(free, CopyMark.Complete, cancellationToken);

        var claims = new Claims();
        var removal = await Local(harness, new HoldsOpen(harness.FileSystem, "build"), claims).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Equal([free], removal.Removed.Select(worker => worker.Path));

        var left = Assert.Single(removal.Left);

        Assert.Equal((stuck, WorkerLeftAs.NotRemoved), (left.Path, left.As));
        Assert.Contains($"'{stuck}' could not be removed whole", left.Why, StringComparison.Ordinal);
        Assert.Equal((LegVerdict.FileFailed, (int?)HarnessExit.FileFailed), (removal.Verdict, removal.ExitCode));
        Assert.Equal([free], claims.Forgotten);
        Assert.True(Directory.Exists(stuck));

        Assert.Equal([stuck], (await Local(harness, claims: claims).RemoveWorkersAsync(tree, cancellationToken: cancellationToken)).Removed.Select(worker => worker.Path));
        Assert.False(Directory.Exists(stuck));
    }

    /// <summary>
    /// A worker gone by the time it is removed - another command took it meanwhile - is neither said removed nor
    /// counted: this removal took nothing of it. The claim on a copy that is gone is forgotten, as with one removed.
    /// </summary>
    [Fact]
    public async Task AWorkerGoneByTheTimeItIsRemoved_IsNeitherRemovedNorCounted()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var taken = Worker(tree, "357e24cw-1");
        var free = Worker(tree, "357e24cw-2");

        foreach (var worker in new[] { taken, free })
        {
            await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");
        }

        var claims = new Claims { Asked = copy => { if (Path.GetFullPath(copy) == taken) { Directory.Delete(taken, recursive: true); } } };
        var removal = await Local(harness, claims: claims).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Equal([free], removal.Removed.Select(worker => worker.Path));
        Assert.Empty(removal.Left);
        Assert.False(removal.Interrupted);
        Assert.Equal([taken, free], claims.Forgotten);
    }

    /// <summary>
    /// A worker whose marker cannot be read by the time it is removed is that worker's alone to answer for: it is left
    /// as not removed, saying why, whole, with its claim, and the others go - never the end of the removal, which would
    /// lose what had gone by then.
    /// </summary>
    [Fact]
    public async Task AWorkerWhoseMarkerCannotBeReadAsItIsRemoved_IsLeftAsNotRemoved_AndTheOthersGo()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var first = Worker(tree, "357e24cw-1");
        var damaged = Worker(tree, "357e24cw-2");
        var last = Worker(tree, "357e24cw-3");
        var marker = Path.Combine(damaged, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        foreach (var worker in new[] { first, damaged, last })
        {
            await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");
        }

        var claims = new Claims { Asked = copy => { if (Path.GetFullPath(copy) == damaged) { File.WriteAllText(marker, "{}"); } } };
        var removal = await Local(harness, claims: claims).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Equal([first, last], removal.Removed.Select(worker => worker.Path));

        var left = Assert.Single(removal.Left);

        // A marker that does not hold what the harness writes is refused, as a copy whose own marker is so is.
        Assert.Equal((damaged, WorkerLeftAs.NotRemoved, (int?)HarnessExit.Refused), (left.Path, left.As, left.Code));
        Assert.Contains("this build cannot read it", left.Why, StringComparison.Ordinal);
        Assert.False(removal.Interrupted);
        Assert.True(File.Exists(Path.Combine(damaged, "main.c")));
        Assert.Equal([first, last], claims.Forgotten);
    }

    /// <summary>
    /// Each file kept beside a record that does not read is refused naming itself, saying what removing it does - from the
    /// one owner of those words (<see cref="BesideRecord.Removing"/>) - never the record's remedy, which is not its own: the
    /// places beside the record of copies forget no copy, the origin beside a copy's marker leaves the marker, and the
    /// systems beside the run lock leave the lock, its holders judged by their machine's name.
    /// </summary>
    [Fact]
    public async Task EachFileBesideARecord_ThatDoesNotRead_IsRefusedSayingWhatRemovingItDoes()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var layout = new HarnessLayout(temp.Path, temp.Path);

        // The places beside the record of copies.
        var record = Record(harness);
        record.Claim(layout, new HostCopyEntry("feature", Pi.ToString(), "/home/dev/repo.worktree-feature", temp.Combine("feature")));
        var places = BesideRecord.FileOf(HostCopyRecord.PathOf(layout), HostCopyRecord.PlacesKind);
        File.WriteAllText(places, "not json");

        var placesRefused = Assert.Throws<HarnessException>(() => record.Of(layout, "feature"));

        Assert.Equal(HarnessExit.Refused, placesRefused.ExitCode);
        Assert.StartsWith($"'{places}' keeps the places on Windows of the copies '{HostCopyRecord.PathOf(layout)}' records", placesRefused.Message, StringComparison.Ordinal);
        Assert.EndsWith(BesideRecord.Removing(HostCopyRecord.PlacesKind), placesRefused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("forget the copies it records", placesRefused.Message, StringComparison.Ordinal);

        // The origin beside a copy's marker.
        var tree = hosts.Combine("repo");
        var worker = Worker(tree, "357e24cw-1");
        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        var origin = BesideRecord.FileOf(Path.Combine(worker, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), LocalSyncTransport.OriginKind);
        Directory.CreateDirectory(Path.GetDirectoryName(origin)!);
        File.WriteAllText(origin, "not json");

        var left = Assert.Single((await Local(harness).RemoveWorkersAsync(tree, cancellationToken: cancellationToken)).Left);

        Assert.Contains($"'{origin}', beside the marker of '{worker}', records the machine of the tree it is a copy of and its place on Windows, and this build cannot read it", left.Why, StringComparison.Ordinal);
        Assert.Contains(BesideRecord.Removing(LocalSyncTransport.OriginKind).TrimEnd('.'), left.Why, StringComparison.Ordinal);
        Assert.DoesNotContain("treated as one this tool did not make", left.Why, StringComparison.Ordinal);
        Assert.True(Directory.Exists(worker));

        // The systems beside the run lock.
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        await using (await runLock.AcquireAsync(layout, new LockRequest { Host = "local", Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" }, cancellationToken))
        {
            File.WriteAllText(RecordedSystems.FileOf(layout.LockFile), "not json");

            var systemsRefused = Assert.Throws<HarnessException>(() => runLock.Read(layout));

            Assert.StartsWith(
                $"The file beside the run lock '{layout.LockFile}' that tells the systems of the processes it names, '{RecordedSystems.FileOf(layout.LockFile)}' is not readable as JSON",
                systemsRefused.Message,
                StringComparison.Ordinal);
            Assert.EndsWith(BesideRecord.Removing(RecordedSystems.Kind), systemsRefused.Message, StringComparison.Ordinal);

            File.Delete(RecordedSystems.FileOf(layout.LockFile));
        }
    }

    /// <summary>
    /// A worker whose marker the disk would not give - this user denied it - is not told from one a sync made, and is kept
    /// as not removed in the code of a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), the system's words
    /// said: never refused as a marker that does not hold what the harness writes (13), nor the failure (20) its verdict
    /// alone would give; and the removal of the workers ends a command in that code. Its words say the disk would not give
    /// it and to run again once it can be read, never to delete it as a marker that does not read is told. Red where the
    /// marker's read answers every failure as a damaged marker, or the worker left drops the code its marker's read gave.
    /// </summary>
    [Fact]
    public async Task AWorkerWhoseMarkerTheDiskWouldNotGive_IsKeptInTheCodeOfAFileFailure()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var worker = Worker(tree, "357e24cw-1");
        var marker = Path.Combine(worker, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);

        var removal = await Local(harness, new DeniesReading(harness.FileSystem, marker)).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);
        var left = Assert.Single(removal.Left);

        Assert.Empty(removal.Removed);
        Assert.Equal(
            (worker, WorkerLeftAs.NotRemoved, (int?)HarnessExit.FileFailed, (int?)HarnessExit.FileFailed),
            (left.Path, left.As, left.Code, removal.ExitCode));
        Assert.Equal(
            $"its marker cannot be read: '{marker}' records how '{worker}' came to be, and the disk would not give it: Access to the path '{marker}' is denied. "
                + "Nothing was changed; run this again once it can be read. Keep the file: nothing says it is damaged, and it is what tells a copy this "
                + "tool made from a checkout it would be deleting into",
            left.Why);
        Assert.True(Directory.Exists(worker));
    }

    /// <summary>
    /// A dry run of the removal of a gone tree's copy whose marker the disk would not give - this user denied it - says the
    /// copy stays, still recorded, and ends in the code the copy was found with, a file failure the harness met (16), as the
    /// removal itself would: never refused (13) as a marker that does not hold what the harness writes. Red where the dry run
    /// answers every copy whose marker cannot be read in one code of its own.
    /// </summary>
    [Fact]
    public async Task ADryRunOverACopyWhoseMarkerTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var former = GoneTree(temp, "alpha");
        var copy = repository + ".worktree-alpha";
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, former));

        var remover = new HostCopyRemover(
            new RecordingInspector(Answering), new LocalHosts(harness, new DeniesReading(harness.FileSystem, marker)), Lock(harness), harness.FileSystem, harness.Platform);
        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);
        var line = Assert.Single(measured.Lines);

        Assert.Equal(HarnessExit.FileFailed, measured.ExitCode);
        Assert.StartsWith($"ssh pi: its copy at '{copy}' stays, and is still recorded: ", line, StringComparison.Ordinal);
        Assert.Contains($"Access to the path '{marker}' is denied.", line, StringComparison.Ordinal);
        Assert.True(Directory.Exists(copy));
        Assert.Single(Record(harness).All(context.Layout));
    }

    /// <summary>
    /// The removal of a gone tree's copy whose marker cannot be read there - one the disk would not give (16), one that does
    /// not hold what the harness writes (13) - reading that copy's marker alone, says and weighs it as its dry run, reading
    /// the same, does: the same line, the copy
    /// left in the code of why its marker could not be read (<see cref="CopyLeft.Unreadable"/>), still recorded and still
    /// there - the removal's refusal carrying its cause (<see cref="HarnessException.MarkerUnread"/>), never weighed or said
    /// by its code alone. The marker is weighed before any worker goes, as the dry run weighs it, so the mutation worker kept
    /// in the copy stays with it. Red where the removal says the refusal bare, as any other, or removes the workers first.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARemovalOverACopyWhoseMarkerCannotBeRead_SaysAndWeighsItAsItsDryRun(bool denied)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        var worker = Worker(copy, "357e24cw-1");

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        if (!denied)
        {
            File.WriteAllText(marker, "not json");
        }

        var disk = denied ? new DeniesReading(harness.FileSystem, marker) : harness.FileSystem;
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, disk), Lock(harness), harness.FileSystem, harness.Platform);
        var code = denied ? HarnessExit.FileFailed : HarnessExit.Refused;

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);
        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal([new CopyLeft(denied ? LegVerdict.FileFailed : LegVerdict.Failed, code)], measured.Unfinished);
        Assert.Equal(measured.Unfinished, removed.Unfinished);
        Assert.Equal(code, removed.ExitCode);
        Assert.StartsWith(
            $"ssh pi: its copy at '{copy}' stays, and is still recorded: its marker cannot be read: '{marker}' records how '{copy}' came to be, and ",
            Assert.Single(removed.Lines),
            StringComparison.Ordinal);
        Assert.Equal(measured.Lines, removed.Lines);
        Assert.True(File.Exists(marker));
        Assert.True(File.Exists(Path.Combine(worker, "main.c")));
        Assert.Single(Record(harness).All(context.Layout));
    }

    /// <summary>
    /// A gone tree's copy its host cannot look at - the directory it is kept in closed to the host's user - or whose marker's
    /// place it cannot look at is never taken for a copy that is gone, nor for one nothing marks: the removal leaves it
    /// file-failed, 16, still recorded, every file of it and of the worker kept in it there, in the very line its dry run
    /// says. Red where a look that failed is read as nothing there: the copy is forgotten, and the clean passes.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyItsHostCannotLookAt_OrWhoseMarkersPlaceItCannot_StaysRecorded_InTheCodeOfAFileFailure(bool whole)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var worker = Worker(copy, "357e24cw-1");
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var disk = new ClosedTo(harness.FileSystem, whole ? Path.GetDirectoryName(copy)! : Path.GetDirectoryName(marker)!);
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, disk), Lock(harness), harness.FileSystem, harness.Platform);

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);
        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal([new CopyLeft(LegVerdict.FileFailed, HarnessExit.FileFailed)], measured.Unfinished);
        Assert.Equal(measured.Unfinished, removed.Unfinished);
        Assert.Equal(HarnessExit.FileFailed, removed.ExitCode);
        Assert.Equal(
            $"ssh pi: its copy at '{copy}' stays, and is still recorded: " + (whole
                ? $"'{Path.Combine(copy, HarnessLayout.LegsDirectoryName)}' could not be looked in: {ClosedTo.Why(Path.Combine(copy, HarnessLayout.LegsDirectoryName)).TrimEnd('.')}"
                : $"its marker cannot be read: '{marker}' could not be looked at, so how '{copy}' came to be cannot be told: {ClosedTo.Why(marker)} "
                    + "Nothing was changed; run this again once it can be looked at"),
            Assert.Single(removed.Lines));
        Assert.Equal(measured.Lines, removed.Lines);
        Assert.True(File.Exists(Path.Combine(worker, "main.c")));
        Assert.True(File.Exists(marker));
        Assert.Single(Record(harness).All(context.Layout));
    }

    /// <summary>
    /// Every question asked of the one copy a host cannot look at is ended as a file failure the harness met, 16, naming the
    /// copy - whether it is there, what its marker says, its removal - and never answered as nothing there; and the copies
    /// beside a repository in such a place are listed as none only where the disk looked and found none. Red where any of
    /// them asks whether the directory exists alone.
    /// </summary>
    [Fact]
    public async Task ACopyThatCannotBeLookedAt_IsNeverAnsweredAsNotThere()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var main = hosts.Combine("srv", "repo");
        var copy = main + ".worktree-alpha";

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);

        var closed = Local(harness, new ClosedTo(harness.FileSystem, Path.GetDirectoryName(copy)!));
        Func<Task>[] questions =
        [
            () => closed.RootExistsAsync(copy, cancellationToken),
            () => closed.ReadMarkerAsync(copy, cancellationToken: cancellationToken),
            () => closed.ReadMarkerAsync(copy, weigh: true, cancellationToken),
            () => closed.RemoveCopyAsync(copy, cancellationToken),
        ];

        foreach (var question in questions)
        {
            var refusal = await Assert.ThrowsAsync<HarnessException>(question);

            Assert.Equal(
                (HarnessExit.FileFailed,
                    $"'{copy}' could not be looked at, so whether a copy is there cannot be told: {ClosedTo.Why(copy)} Nothing was changed; run this again once it can be looked at."),
                (refusal.ExitCode, refusal.Message));
            Assert.False(refusal.MarkerUnread);
        }

        // Its place below a closed directory itself cannot be looked at, so its listing raises what kept it.
        var above = Local(harness, new ClosedTo(harness.FileSystem, hosts.Path));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await above.ListCopiesAsync(main, cancellationToken));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            async () => await above.ListInSlotAsync(copy, HarnessLayout.LegsDirectoryName, _ => true, cancellationToken));
        Assert.Empty(await Local(harness).ListCopiesAsync(hosts.Combine("nothing", "repo"), cancellationToken));
        Assert.Empty(await Local(harness).ListInSlotAsync(copy, HarnessLayout.LegsDirectoryName, _ => true, cancellationToken));
        Assert.True(Directory.Exists(copy));
    }

    /// <summary>
    /// A copy whose marker read as its removal first read it, but not as the removal of the copy itself meets it - the disk
    /// would not give it by then - is still said and weighed as a listing finds such a copy: its marker cannot be read,
    /// file-failed in 16, still
    /// recorded and still there - the removal's refusal carrying its cause (<see cref="HarnessException.MarkerUnread"/>),
    /// never said bare, as any other refusal. Red where the removal says that refusal by its message alone.
    /// </summary>
    [Fact]
    public async Task ARemovalWhoseCopysMarkerStopsReadingAfterItWasRead_SaysItAsAListingWould()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var disk = new DeniesReadingAfter(harness.FileSystem, marker, allowed: 1);
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, disk), Lock(harness), harness.FileSystem, harness.Platform);

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal([new CopyLeft(LegVerdict.FileFailed, HarnessExit.FileFailed)], removed.Unfinished);
        Assert.Equal(1, disk.Given);
        Assert.StartsWith(
            $"ssh pi: its copy at '{copy}' stays, and is still recorded: its marker cannot be read: '{marker}' records how '{copy}' came to be, and ",
            Assert.Single(removed.Lines),
            StringComparison.Ordinal);
        Assert.True(File.Exists(marker));
        Assert.Single(Record(harness).All(context.Layout));
    }

    /// <summary>
    /// One copy weighed alone for a dry run whose files cannot be counted is said as a listing says it - its marker told, why
    /// it has no size in place of one (<see cref="CopyHolding.Unmeasured"/>) - as its host reads it, as the answer crosses
    /// and in the dry run's line, which ends as the removal, that counts nothing, would. Red where its count ends the dry run
    /// or is said as nothing.
    /// </summary>
    [Fact]
    public async Task ACopyWeighedAloneWhoseFilesCannotBeCounted_IsSaidWithWhy_AsItsRemovalWouldDealWithIt()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var copy = hosts.Combine("srv", "repo") + ".worktree-alpha";

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);

        var read = await Local(harness, new CannotWeigh(harness.FileSystem, copy, denied: true)).ReadMarkerAsync(copy, weigh: true, cancellationToken);

        Assert.Equal(new CopyMarkerRead(CopyOrigin.Made) { Holds = new CopyHolding(Unmeasured: new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say.")) }, read);
        Assert.Equal(read, SyncServe.ReadAnswer<CopyMarkerRead>(SyncServe.Answer(read)));

        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RemoveWorkersAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
        transport.ReadMarkerAsync(copy, true, Arg.Any<CancellationToken>()).Returns(read);
        transports.For(Arg.Any<HostReport>()).Returns(transport);
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var measured = await new HostCopyRemover(new RecordingInspector(Answering), transports, Lock(harness), harness.FileSystem, harness.Platform)
            .RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (measured.Verdict, measured.ExitCode));
        Assert.Equal(
            [$"ssh pi: would remove its copy at '{copy}', of the worktree that was at '{GoneTree(temp, "alpha")}', an unmeasured size (the disk would not say)"],
            measured.Lines);
    }

    /// <summary>
    /// The removal of copies of gone trees, and its dry run, each read each copy's own marker alone
    /// (<see cref="ISyncTransport.ReadMarkerAsync"/>), once, the dry run weighing that copy with it, and list nothing beside it
    /// - so one copy costs what it costs itself, however many copies its host keeps beside it. Counted: two copies recorded
    /// beside one place on one host. Red where either lists a place, or the removal weighs a copy.
    /// </summary>
    [Fact]
    public async Task ARemovalAndItsDryRun_ReadEachCopysMarkerAlone_AndListNothingBesideIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var record = Record(harness);
        const string place = "/home/pi/repo";
        const string alpha = place + ".worktree-alpha";
        const string beta = place + ".worktree-beta";
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RemoveWorkersAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
        transport.ReadMarkerAsync(Arg.Any<string>(), false, Arg.Any<CancellationToken>()).Returns(new CopyMarkerRead(CopyOrigin.Made));
        transport.ReadMarkerAsync(alpha, true, Arg.Any<CancellationToken>()).Returns(new CopyMarkerRead(CopyOrigin.Made) { Holds = new CopyHolding(Bytes: 4096) });
        transport.ReadMarkerAsync(beta, true, Arg.Any<CancellationToken>()).Returns(new CopyMarkerRead(CopyOrigin.TakenOver) { Holds = new CopyHolding(Bytes: 8192) });
        transport.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new CopyRemoved(CopyRemoval.Removed, 4096));
        transports.For(Arg.Any<HostReport>()).Returns(transport);
        record.Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), alpha, GoneTree(temp, "alpha")));
        record.Claim(context.Layout, new HostCopyEntry("beta", Pi.ToString(), beta, GoneTree(temp, "beta")));
        var remover = new HostCopyRemover(new RecordingInspector(Answering), transports, Lock(harness), harness.FileSystem, harness.Platform);

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (measured.Verdict, measured.ExitCode));
        Assert.Equal(
            [
                $"ssh pi: would remove its copy at '{alpha}', of the worktree that was at '{GoneTree(temp, "alpha")}', 4 KiB",
                $"ssh pi: would leave '{beta}' in place, 8 KiB, and forget it, as the harness took over a directory that was there, which is yours to remove",
            ],
            measured.Lines);
        await transport.DidNotReceive().ListCopiesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await transport.Received(2).ReadMarkerAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await transport.Received(1).ReadMarkerAsync(alpha, true, Arg.Any<CancellationToken>());
        await transport.Received(1).ReadMarkerAsync(beta, true, Arg.Any<CancellationToken>());

        transport.ClearReceivedCalls();
        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (removed.Verdict, removed.ExitCode));
        await transport.DidNotReceive().ListCopiesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await transport.Received(2).ReadMarkerAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await transport.Received(1).ReadMarkerAsync(alpha, false, Arg.Any<CancellationToken>());
        await transport.Received(1).ReadMarkerAsync(beta, false, Arg.Any<CancellationToken>());
        await transport.Received(2).RemoveCopyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal([(alpha, 4096L), (beta, 4096L)], removed.Removed.Select(went => (went.Copy.Path, went.Bytes)).OrderBy(went => went.Path, StringComparer.Ordinal));
        Assert.Empty(record.All(context.Layout));
    }

    /// <summary>
    /// A copy kept for one of its workers, another of which nothing holds, loses nothing: they are measured before any goes, and
    /// the measure names the free one as what would go, so the line of a dry run and of a removal alike says what keeps the copy
    /// and never that a worker was removed, and no removal of them is asked. Red where what a measure would take is said as
    /// gone (WorkersRemoval.Measured).
    /// </summary>
    /// <param name="measureOnly">Whether the removal is only measured.</param>
    /// <param name="held">Whether a sweep holds the worker that keeps it; else it could not be removed.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ACopyKeptForOneWorker_BesideAFreeOne_IsNeverSaidToHaveLostThatOne(bool measureOnly, bool held)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        const string copy = "/home/pi/repo.worktree-alpha";
        var (free, keeping) = (copy + "/.m/w1", copy + "/.m/w2");
        var why = held ? "a sweep still running holds it: run r1" : "its marker does not hold what the harness writes";
        var left = new WorkerLeft(keeping, why, held ? WorkerLeftAs.Held : WorkerLeftAs.NotRemoved, Code: held ? null : HarnessExit.Refused);
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RemoveWorkersAsync(copy, true, Arg.Any<CancellationToken>()).Returns(new WorkersRemoval([new WorkerRemoved(free, 2048)], [left]) { Measured = true });
        transports.For(Arg.Any<HostReport>()).Returns(transport);
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));
        var remover = new HostCopyRemover(new RecordingInspector(Answering), transports, Lock(harness), harness.FileSystem, harness.Platform);

        var kept = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly, cancellationToken);

        Assert.Equal([$"ssh pi: its copy at '{copy}' stays, and is still recorded: {KeptCopyLine.Keeping(left).TrimEnd('.')}"], kept.Lines);
        await transport.DidNotReceive().RemoveWorkersAsync(Arg.Any<string>(), false, Arg.Any<CancellationToken>());
        await transport.DidNotReceive().RemoveCopyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Single(Record(harness).All(context.Layout));
    }

    /// <summary>
    /// A gone tree's copy a run still works in there - one its host was sent and still keeps going once the command here that
    /// sent it was killed, holding the copy, or a leg copy kept in it, in that copy's own lock and in no lock of this machine's
    /// - is kept whole by its removal and by its dry run alike, held (13), saying which copy the run holds and who holds it; once
    /// the run has ended the copy goes. A lock there that does not read keeps it too, failed in the code of why (13): whether a
    /// run works there cannot be told. Red where the host asks no lock of the copy's own, or not a leg copy's.
    /// </summary>
    /// <param name="inALeg">Whether the run holds a leg copy kept in the copy, rather than the copy itself.</param>
    /// <param name="reads">Whether the lock reads, and names the run.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ACopyARunStillWorksInOnItsHost_IsKeptWhole_AndSaysWhoHoldsIt(bool inALeg, bool reads)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var leg = HarnessLayout.InSlot(copy, HarnessLayout.LegsDirectoryName, "357e24c");
        var worker = Worker(copy, "357e24cw-1");

        foreach (var made in new[] { copy, leg, worker })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
        }

        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var held = inALeg ? leg : copy;
        var own = new HarnessLayout(held, held);
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);

        if (reads)
        {
            await using var run = await Lock(harness).AcquireAsync(own, LegCopies.Whole(held, "build"), cancellationToken);

            await KeptAsync(
                LegVerdict.RefusedLocked,
                (inALeg ? $"a leg copy kept in it is in use - '{leg}': " : string.Empty) + $"a run still running holds it: {LegCopies.HeldInIt(Lock(harness), held)!.TrimEnd('.')}");
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(own.LockFile)!);
            await File.WriteAllTextAsync(own.LockFile, "not a lock", cancellationToken);

            var damaged = Assert.Throws<HarnessException>(() => LegCopies.HeldInIt(Lock(harness), held));

            Assert.Equal(HarnessExit.Refused, damaged.ExitCode);
            await KeptAsync(
                LegVerdict.Failed,
                (inALeg ? $"a leg copy kept in it could not be removed - {WorkerLeft.Untold(leg, damaged).Told()}" : damaged.Message).TrimEnd('.'));
            File.Delete(own.LockFile);
        }

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (removed.Verdict, removed.ExitCode));
        Assert.False(Directory.Exists(copy));

        async Task KeptAsync(LegVerdict verdict, string why)
        {
            foreach (var measureOnly in new[] { true, false })
            {
                var kept = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly, cancellationToken);

                Assert.Equal([$"ssh pi: its copy at '{copy}' stays, and is still recorded: {why}"], kept.Lines);
                Assert.Equal((verdict, HarnessExit.Refused), (kept.Verdict, kept.ExitCode));
                Assert.True(Directory.Exists(worker));
                Assert.True(Directory.Exists(leg));
                Assert.Single(Record(harness).All(context.Layout));
            }
        }
    }

    /// <summary>
    /// A gone tree's copy a run took there once its workers had been asked about and had gone, and before the copy itself
    /// did - itself, or a leg copy kept in it - is left whole and said held, with the workers that went before it: the host
    /// asks those locks again as the copy goes. What an earlier removal left aside of it has gone by then too, and is said so
    /// on that line, as no other would say it. Red where the request that removes the copy asks none of them, or the aside's
    /// going is left unsaid.
    /// </summary>
    /// <param name="inALeg">Whether the run takes a leg copy kept in the copy, rather than the copy itself.</param>
    /// <param name="aside">Whether an earlier removal of the copy had left something aside.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ACopyARunTakesOnItsHostOnceItsWorkersWent_IsLeftWhole_AndSaysWhoHoldsIt(bool inALeg, bool aside)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var leg = HarnessLayout.InSlot(copy, HarnessLayout.LegsDirectoryName, "357e24c");
        var worker = Worker(copy, "357e24cw-1");

        foreach (var made in new[] { copy, leg, worker })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
        }

        if (aside)
        {
            await Local(harness).CreateRootAsync(RemovalAside.Of(copy), CopyMark.Complete, cancellationToken);
        }

        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var held = inALeg ? leg : copy;
        var weighed = harness.FileSystem.DirectorySize(worker);
        var asked = 0;
        Task<HeldLock>? run = null;
        var claims = new Claims
        {
            // The worker asked about the second time, as it goes: every lock there has been asked by then.
            Asked = _ =>
            {
                if (++asked == 2)
                {
                    run = Lock(harness).AcquireAsync(new HarnessLayout(held, held), LegCopies.Whole(held, "build"), cancellationToken);
                }
            },
        };
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem, claims), Lock(harness), harness.FileSystem, harness.Platform);

        var kept = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        await using (await run!)
        {
            Assert.Equal(
                [
                    $"ssh pi: its copy at '{copy}' stays, and is still recorded: "
                        + (inALeg ? $"a leg copy kept in it is in use - '{leg}': " : string.Empty)
                        + $"a run still running holds it: {LegCopies.HeldInIt(Lock(harness), held)!.TrimEnd('.')}"
                        + (aside ? "; what an earlier removal of it left aside was removed before that" : string.Empty)
                        + $"; 1 mutation worker(s) kept in it were removed before that, {DiskSpace.Size(weighed)}",
                ],
                kept.Lines);
        }

        Assert.Equal((LegVerdict.RefusedLocked, HarnessExit.Refused), (kept.Verdict, kept.ExitCode));
        Assert.Equal((true, true, false), (File.Exists(Path.Combine(copy, "main.c")), Directory.Exists(leg), Directory.Exists(RemovalAside.Of(copy))));
        Assert.Single(Record(harness).All(context.Layout));

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (removed.Verdict, removed.ExitCode));
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>
    /// A gone tree's copy its host cannot rename out of a run's way - a program there works in it - is left whole and still
    /// recorded, file-failed, 16, its line saying why, that nothing of it went and that asking again removes it - and once
    /// nothing holds it, it does. Red where the failed rename leaves the removal as it came, and where it is said as a lock of
    /// the copy's that could not be told.
    /// </summary>
    [Fact]
    public async Task ACopyItsHostCannotRename_IsLeftWhole_SaysSo_AndGoesOnceAskedAgain()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var disk = new AsItIsRenamed(harness.FileSystem, () => throw new IOException("the disk would not let go."));
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, disk), Lock(harness), harness.FileSystem, harness.Platform);

        var kept = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal(
            [
                $"ssh pi: its copy at '{copy}' stays, and is still recorded: '{copy}' could not be removed: the disk would not let go. "
                    + "Nothing of it was, and asking again removes it once nothing holds it",
            ],
            kept.Lines);
        Assert.Equal((LegVerdict.FileFailed, HarnessExit.FileFailed), (kept.Verdict, kept.ExitCode));
        Assert.True(File.Exists(Path.Combine(copy, "main.c")));
        Assert.Single(Record(harness).All(context.Layout));

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (removed.Verdict, removed.ExitCode));
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>
    /// A copy is renamed out of a run's way while every lock in it is held off every run: one asking for the copy, or for a leg
    /// copy kept in it, as it is renamed waits for the rename to end. Red where it is renamed once the locks were asked and let go.
    /// </summary>
    /// <param name="inALeg">Whether the run asks for a leg copy kept in the copy, rather than the copy itself.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyBeingRemoved_IsMovedAsideWhileNoRunCanTakeIt(bool inALeg)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        var leg = HarnessLayout.InSlot(copy, HarnessLayout.LegsDirectoryName, "357e24c");

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(leg, CopyMark.Complete, cancellationToken);

        var asked = inALeg ? leg : copy;
        Task<string?>? asking = null;
        var disk = new AsItIsRenamed(harness.FileSystem, () =>
        {
            asking = Task.Run(() => LegCopies.HeldInIt(Lock(harness), asked), CancellationToken.None);

            // Held off for as long as the rename runs.
            Assert.False(asking.Wait(TimeSpan.FromMilliseconds(500), CancellationToken.None), "a lock of the copy was answered as the copy was renamed");
        });

        Assert.Equal(CopyRemoval.Removed, (await Local(harness, disk).RemoveCopyAsync(copy, cancellationToken)).As);
        Assert.Null(await asking!);
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>
    /// A leg copy a worktree's deletion removes is moved aside while the copy's own lock is held off every run, and removed
    /// there: a run another machine sends into it waits for the rename to end, and what it then makes at the copy's place
    /// stays whole. Red where the copy is removed where it stands once its locks were asked and let go, the run's files with it.
    /// </summary>
    [Fact]
    public async Task ALegCopyADeletionRemoves_IsMovedAsideWhileNoRunCanTakeIt_WhatARunThenMakesThereStaying()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var leg = HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "357e24c");
        var sent = Path.Combine(leg, "sent.c");

        await Local(harness).CreateRootAsync(tree, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(leg, CopyMark.Complete, cancellationToken);

        Task<HeldLock>? run = null;
        Task? working = null;
        var disk = new AsItIsRenamed(harness.FileSystem, () =>
        {
            run = Task.Run(() => Lock(harness).AcquireAsync(new HarnessLayout(leg, leg), LegCopies.Whole(leg, "build"), CancellationToken.None), CancellationToken.None);

            // Held off for as long as the rename runs; then it makes its own file at the copy's place.
            Assert.False(run.Wait(TimeSpan.FromMilliseconds(500), CancellationToken.None), "a run took the copy as it was renamed");
            working = run.ContinueWith(_ => File.WriteAllText(sent, "sent"), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        });

        var removal = await Local(harness, disk).RemoveInSlotAsync(
            tree,
            HarnessLayout.LegsDirectoryName,
            LegCopies.Claims(Lock(harness), new HarnessLayout(tree, tree), WorktreeService.DeleteCommand),
            cancellationToken: cancellationToken);

        Assert.NotNull(run);
        await using var held = await run!;
        await working!;

        Assert.Equal([leg], removal.Removed.Select(copy => copy.Path));
        Assert.Empty(removal.Left);
        Assert.Equal((true, false), (File.Exists(sent), Directory.Exists(RemovalAside.Of(leg))));
    }

    /// <summary>
    /// The removal of a tree's leg copies, and its dry run alike, reads the record of the places of hosts' copies once however
    /// many copies there are: every lock asked in one question, each free copy moved in its one window. Red where each copy is
    /// asked in a question of its own (LocalSyncTransport.RemoveInSlotAsync, LegCopies.Asked): the record is read once for each.
    /// </summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    public async Task ATreesLegCopies_AreAskedInOneReadingOfTheRecordOfPlaces_HoweverManyThereAre(int legs, bool measureOnly)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var copies = new[] { "357e24c", "357e24d", "357e24e" }.Take(legs).Select(key => HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, key)).ToList();

        foreach (var copy in copies)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        var record = harness.HostCopyRecord();
        var disk = new RunLockTests.KindsAsked(harness.FileSystem, [Path.GetFullPath(record)]);

        var removal = await Local(harness).RemoveInSlotAsync(
            tree,
            HarnessLayout.LegsDirectoryName,
            LegCopies.Claims(new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), new HarnessLayout(tree, tree), WorktreeService.DeleteCommand),
            measureOnly,
            cancellationToken);

        Assert.Equal(copies, removal.Removed.Select(copy => copy.Path));
        Assert.Empty(removal.Left);
        Assert.Equal(1, disk.Count(record));
        Assert.All(copies, copy => Assert.Equal(measureOnly, Directory.Exists(copy)));
    }

    /// <summary>
    /// A place the walk cannot see past, met by a removal of two leg copies, leaves each in its place or said. Met weighing the
    /// second's own lock it is raised with nothing moved; met moving the second, or removing the first, it is answered beside each
    /// copy moved aside by then, left part way for the next removal. Red where a copy is moved before every one is weighed
    /// (LegCopies.Asked), or where one moved aside is no copy gone (LocalSyncTransport.EndedPartWay): it is gone from its place,
    /// and nothing says so.
    /// </summary>
    /// <param name="met">Where the place is met.</param>
    [Theory]
    [InlineData("the second's own lock")]
    [InlineData("the second's move")]
    [InlineData("the first's removal")]
    public async Task APlaceThatCannotBeTold_MetByARemovalOfLegCopies_LeavesEachInItsPlace_OrSaid(string met)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var copies = new[] { "357e24c", "357e24d" }.Select(key => HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, key)).ToList();

        foreach (var copy in copies)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        var beyond = hosts.Combine("beyond");
        await using var held = met == "the second's own lock"
            ? await Lock(harness).AcquireAsync(
                new HarnessLayout(copies[1], copies[1]),
                new LockRequest { Host = "local", Tree = Path.Combine(beyond, "tree"), Variant = "debug", Scope = LockScope.TreeShared, RunId = RunId.New(), Command = "test" },
                cancellationToken)
            : null;
        IFileSystem disk = met switch
        {
            "the second's move" => new CannotSeePastAsItMoves(harness.FileSystem, copies[1]),
            "the first's removal" => new UntoldOn(harness.FileSystem, nameof(IFileSystem.DeleteDirectory), RemovalAside.Of(copies[0])),
            _ => harness.FileSystem,
        };
        var runLock = new RunLock(new UntoldPast(harness.FileSystem, beyond), harness.Output, harness.Identity, harness.HostCopyRecord);

        Task<WorkersRemoval> RemoveAsync(IFileSystem files, RunLock asked) => Local(harness, files).RemoveInSlotAsync(
            tree,
            HarnessLayout.LegsDirectoryName,
            LegCopies.Claims(asked, new HarnessLayout(tree, tree), WorktreeService.DeleteCommand),
            cancellationToken: cancellationToken);

        if (held is not null)
        {
            var raised = await Xunit.Record.ExceptionAsync(() => RemoveAsync(disk, runLock));

            Assert.NotNull(KnownCauses.MeaningAmong(Assert.IsType<Exception>(raised, exactMatch: false)).Untold);
            Assert.All(copies, copy => Assert.True(Directory.Exists(copy)));

            return;
        }

        var removal = await RemoveAsync(disk, runLock);
        var moved = met == "the second's move" ? 1 : 2;

        Assert.NotNull(removal.Untold);
        Assert.Empty(removal.Removed);
        Assert.Equal(
            copies.Take(moved).Select(copy => (copy, LocalSyncTransport.StoppedPartWay, (int?)HarnessExit.Refused)),
            removal.Left.Select(copy => (copy.Path, copy.Why, copy.Code)));
        Assert.Equal(copies.Select((_, at) => at >= moved), copies.Select(Directory.Exists));
        Assert.All(copies.Take(moved), copy => Assert.True(Directory.Exists(RemovalAside.Of(copy))));

        await RemoveAsync(harness.FileSystem, Lock(harness));

        Assert.All(copies, copy => Assert.False(Directory.Exists(copy) || Directory.Exists(RemovalAside.Of(copy))));
    }

    /// <summary>The real file system, save that where the directory <paramref name="copy"/> leads cannot be told as it is held to be moved.</summary>
    private sealed class CannotSeePastAsItMoves(IFileSystem inner, string copy) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => string.Equals(asked, copy, StringComparison.Ordinal)
                ? throw new UntoldPathException(copy, Path.GetDirectoryName(copy)!, UntoldPast.Why)
                : base.Hold(anchor, directory, make, asked);
    }

    /// <summary>
    /// The repository's lock file that stops reading once what an earlier removal left aside of a tree's leg copies had gone keeps
    /// every copy, and is said once, on the first, beside what went. Red where it is raised alone (LocalSyncTransport.RemoveInAsync):
    /// nothing says what an earlier removal left is gone.
    /// </summary>
    [Fact]
    public async Task TheRepositorysLock_UnreadOnceWhatWasLeftAsideHadGone_IsSaidOnce_BesideWhatWent()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var layout = new HarnessLayout(tree, tree);
        var copies = new[] { "357e24c", "357e24d" }.Select(key => HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, key)).ToList();
        var aside = RemovalAside.Of(HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "357e24e"));

        foreach (var copy in copies)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        Directory.CreateDirectory(aside);
        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        var disk = new DoesOnceRemoved(harness.FileSystem, aside, () => File.WriteAllText(layout.LockFile, "not the lock"));

        var removal = await Local(harness, disk).RemoveInSlotAsync(
            tree,
            HarnessLayout.LegsDirectoryName,
            LegCopies.Claims(Lock(harness), layout, WorktreeService.DeleteCommand),
            cancellationToken: cancellationToken);

        Assert.Equal([aside], removal.Removed.Select(copy => copy.Path));
        var left = Assert.Single(removal.Left);
        Assert.Equal((copies[0], (int?)HarnessExit.Refused), (left.Path, left.Code));
        Assert.Contains(layout.LockFile, left.Why, StringComparison.Ordinal);
        Assert.All(copies, copy => Assert.True(Directory.Exists(copy)));
    }

    /// <summary>
    /// A removal of leg copies stopped once the first had gone says each of the others, moved aside already in the one window all
    /// were asked in, as left part way, and leaves what is left of each beside its place with its marker, for the next removal to
    /// take. Red where only the copy at work as the stop came is said (LocalSyncTransport.RemoveInAsync): the others are gone
    /// from their places, and nothing says so.
    /// </summary>
    [Fact]
    public async Task ARemovalOfLegCopiesStoppedOnceOneHadGone_SaysTheOthersLeftPartWay_TheNextTakingThem()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var tree = hosts.Combine("repo");
        var copies = new[] { "357e24c", "357e24d", "357e24e" }.Select(key => HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, key)).ToList();

        foreach (var copy in copies)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        Task<WorkersRemoval> RemoveAsync(IFileSystem disk, CancellationToken token) => Local(harness, disk).RemoveInSlotAsync(
            tree,
            HarnessLayout.LegsDirectoryName,
            LegCopies.Claims(Lock(harness), new HarnessLayout(tree, tree), WorktreeService.DeleteCommand),
            cancellationToken: token);

        var stopped = await RemoveAsync(new InterruptsOnceRemoved(harness.FileSystem, RemovalAside.Of(copies[0]), stop), stop.Token);

        Assert.True(stopped.Interrupted);
        Assert.Equal([copies[0]], stopped.Removed.Select(copy => copy.Path));
        Assert.Equal(
            copies.Skip(1).Select(copy => (copy, LocalSyncTransport.StoppedPartWay, KeptCopy.Leg)),
            stopped.Left.Select(copy => (copy.Path, copy.Why, copy.Copy)));
        Assert.All(copies, copy => Assert.False(Directory.Exists(copy)));

        var again = await RemoveAsync(harness.FileSystem, cancellationToken);

        Assert.Equal(copies.Skip(1).Select(copy => RemovalAside.Of(copy)), again.Removed.Select(copy => copy.Path));
        Assert.Empty(again.Left);
    }

    /// <summary>
    /// A leg copy that stands beside its own aside, which a removal that stopped part way left, goes with it in one deletion:
    /// the aside first, so the copy can be moved to its place. Red where the asides go after the copies: the rename meets the
    /// one still there, and the copy is left until asked again.
    /// </summary>
    [Fact]
    public async Task ALegCopyBesideItsOwnAside_GoesWithItInOneDeletion()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var leg = HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "357e24c");
        var aside = RemovalAside.Of(leg);

        await Local(harness).CreateRootAsync(tree, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(leg, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(aside, CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(aside, "held.o"), "what the removal before it left");

        var removal = await Local(harness).RemoveInSlotAsync(
            tree,
            HarnessLayout.LegsDirectoryName,
            LegCopies.Claims(Lock(harness), new HarnessLayout(tree, tree), WorktreeService.DeleteCommand),
            cancellationToken: cancellationToken);

        Assert.Equal([aside, leg], removal.Removed.Select(copy => copy.Path));
        Assert.Empty(removal.Left);
        Assert.Equal((false, false), (Directory.Exists(leg), Directory.Exists(aside)));
    }

    /// <summary>
    /// A leg copy kept in a tree whose place a removal holds in the record of the places of hosts' copies, asked of by that
    /// removal within its own hold, goes: the copy's own lock is asked within that hold, as the repository's is, so the hold -
    /// which every question of who holds the copy's own lock weighs, as its take does - keeps nothing from the one holding it.
    /// Red where the copy's own lock is asked outside that hold (LegCopies.Asked): the removal is held off by itself, and the
    /// copy is left.
    /// </summary>
    [Fact]
    public async Task ALegCopyInATreeWhosePlaceARemovalHolds_AskedWithinThatHold_Goes()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var leg = HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "357e24c");
        var removing = RunId.New();

        await Local(harness).CreateRootAsync(tree, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(leg, CopyMark.Complete, cancellationToken);
        await using var held = await Lock(harness).HoldPlaceAsync(LegCopies.Whole(tree, RunLock.RemovalCommand) with { RunId = removing }, cancellationToken);

        var removal = await Local(harness).RemoveInSlotAsync(
            tree,
            HarnessLayout.LegsDirectoryName,
            LegCopies.Claims(Lock(harness), new HarnessLayout(tree, tree), WorktreeService.DeleteCommand, removing),
            cancellationToken: cancellationToken);

        Assert.Equal([leg], removal.Removed.Select(copy => copy.Path));
        Assert.Empty(removal.Left);
        Assert.False(Directory.Exists(leg));
    }

    /// <summary>
    /// The dry run of the removal of a gone tree's copy kept where its host's user may look a name up and not list what is
    /// there - a directory of mode 0711 that is another's, as this user's own without the right to read it - says the copy it
    /// would remove and what it holds, as the removal would take it: the copy's own marker is read, never the directory above.
    /// Red where the dry run finds the copy in a listing of that directory.
    /// </summary>
    /// <param name="real">Whether the directory itself is closed so, off Windows, or a file system that says so stands for it.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADryRunOverACopyWhosePlaceItsHostMayNotList_SaysTheCopyItWouldRemove(bool real)
    {
        Assert.SkipWhen(real && OperatingSystem.IsWindows(), "A directory's mode is a Linux and macOS one.");

        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var place = Path.GetDirectoryName(copy)!;

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var size = harness.FileSystem.DirectorySize(copy);
        var disk = real ? harness.FileSystem : new CannotList(harness.FileSystem, place, denied: true);
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, disk), Lock(harness), harness.FileSystem, harness.Platform);

        if (real && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(place, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        try
        {
            Assert.SkipWhen(real && Lists(place), "This user reads past a directory's permissions.");

            var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

            Assert.Equal([$"ssh pi: would remove its copy at '{copy}', of the worktree that was at '{GoneTree(temp, "alpha")}', {DiskSpace.Size(size)}"], measured.Lines);
            Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (measured.Verdict, measured.ExitCode));
        }
        finally
        {
            if (real && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(place, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        static bool Lists(string directory)
        {
            try
            {
                return Directory.GetFileSystemEntries(directory).Length > 0;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// A copy no marker is in that cannot be looked in - itself, or a directory in it - the copy there, only what an earlier
    /// removal of it left aside, or that aside beside a copy the harness made - stays, recorded, in the code of what kept it
    /// from being looked in: said so by the dry run and by the removal in one line and one code, and by a listing of what its
    /// host keeps, the workers kept in it left with it, over a disk that counts past a directory it may not read and fails the
    /// look alone - the copy beside the aside listed with its own size, which is known, and why the aside has none at the
    /// aside's own place. Red where the dry run says it as uncounted, or as counted to nothing, says it would go or be
    /// forgotten, passes the aside over, or the removal takes a worker first.
    /// </summary>
    /// <param name="copied">Whether the copy itself is there, made by the harness, beside the aside.</param>
    /// <param name="aside">Whether what cannot be looked in lies where an earlier removal of the copy left it.</param>
    /// <param name="below">Whether it lists, and a directory in it does not, no file of it seen.</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task ACopyNoMarkerIsInThatCannotBeLookedIn_StaysInThatFailuresCode_AsItsDryRunSays(bool copied, bool aside, bool below)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var at = aside ? RemovalAside.Of(copy) : copy;
        var worker = Worker(copy, "357e24cw-1");

        if (copied)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
            await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
        }

        Directory.CreateDirectory(Path.Combine(at, "src"));
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var disk = new CannotLookIn(harness.FileSystem, below ? Path.Combine(at, "src") : at);
        var unlooked = new CopyHolding(Unlooked: new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say."));
        var read = !aside ? new CopyMarkerRead(CopyOrigin.Unmarked) { Holds = unlooked }
            : new CopyMarkerRead(copied ? CopyOrigin.Made : null) { Aside = LeftAside(at, CopyOrigin.Unmarked, unlooked).Aside };

        Assert.Equal(read, await Local(harness, disk).ReadMarkerAsync(copy, weigh: true, cancellationToken));
        Assert.Equal(read, await Local(harness, disk).ReadMarkerAsync(copy, cancellationToken: cancellationToken));
        Assert.Equal(read, SyncServe.ReadAnswer<CopyMarkerRead>(SyncServe.Answer(read)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Local(harness, disk).RemoveCopyAsync(copy, cancellationToken));

        var listed = Assert.Single(await Local(harness, disk).ListCopiesAsync(repository, cancellationToken));

        Assert.Equal((copied ? CopyOrigin.Made : CopyOrigin.Unmarked, copied ? null : unlooked.Unlooked), (listed.Origin, listed.Unmeasured));
        Assert.Equal(copied ? harness.FileSystem.DirectorySize(copy) : (long?)null, listed.Bytes);
        Assert.Equal(unlooked, (aside ? listed.Read!.Aside!.Read : listed.Read)!.Holds);
        Assert.EndsWith(
            "'dssharness clean --gone-copies' leaves it recorded, as no marker says the harness made it, and whether it holds anything cannot be told: the disk would not say",
            Listed(repository, listed),
            StringComparison.Ordinal);

        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, disk), Lock(harness), harness.FileSystem, harness.Platform);

        foreach (var measureOnly in new[] { true, false })
        {
            var ended = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly, cancellationToken);

            Assert.Equal(
                [$"ssh pi: its copy at '{copy}' stays, and is still recorded: no marker says the harness made it, and whether it holds anything cannot be told: the disk would not say"],
                ended.Lines);
            Assert.Equal((LegVerdict.FileFailed, HarnessExit.FileFailed), (ended.Verdict, ended.ExitCode));
            Assert.Equal((true, copied, copied), (Directory.Exists(at), Directory.Exists(worker), File.Exists(HarnessLayout.SyncedCopyMarkerIn(copy))));
            Assert.Single(Record(harness).All(context.Layout));
        }
    }

    /// <summary>
    /// A disk that will not say which files one directory holds, asked of it or of one above it whole, and counts past what it
    /// may not read of it, as a real one does.
    /// </summary>
    private sealed class CannotLookIn(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        {
            var asked = Path.GetFullPath(path);
            var denied = Path.GetFullPath(directory);

            return string.Equals(asked, denied, StringComparison.Ordinal) || (recursive && denied.StartsWith(asked + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                ? throw new UnauthorizedAccessException("the disk would not say.")
                : base.EnumerateFiles(path, recursive);
        }
    }

    /// <summary>What is read of a copy that is gone, of which a removal left <paramref name="aside"/>, come to be as <paramref name="origin"/> says.</summary>
    private static CopyMarkerRead LeftAside(string aside, CopyOrigin origin, CopyHolding? holds = null)
        => new(Origin: null) { Aside = new CopyAside(aside, new CopyMarkerRead(origin) { Holds = holds }) };

    /// <summary>The line <c>list-worktree --hosts</c> says <paramref name="found"/> on, kept beside <paramref name="repository"/> on pi, its tree gone.</summary>
    private static string Listed(string repository, HostCopyFound found)
        => Assert.Single(
            WorktreeReports.List([], Keeping(repository, found), json: false).Details ?? [],
            line => line.StartsWith($"  {found.Path}  ", StringComparison.Ordinal));

    /// <summary>What <c>list-worktree --hosts --json</c> says of <paramref name="found"/>, as <see cref="Listed"/> says it in text.</summary>
    private static JsonElement ListedAsData(string repository, HostCopyFound found)
    {
        using var document = JsonDocument.Parse(Assert.Single(WorktreeReports.List([], Keeping(repository, found), json: true).Data!));

        return document.RootElement.GetProperty("hosts")[0].GetProperty("copies")[0].Clone();
    }

    /// <summary>What was asked of the hosts, where pi alone keeps <paramref name="found"/>, of a tree that is gone.</summary>
    private static HostCopyListing Keeping(string repository, HostCopyFound found)
        => new() { Hosts = [new HostCopiesAnswer(Pi, repository) { Copies = [new HostCopySeen(found, CopyStanding.Gone, "/gone/alpha")] }] };

    /// <summary>
    /// A directory where a copy's removal moves the copy first, that nothing says is the harness's, refuses that removal
    /// before any mutation worker in the copy goes, 13, naming the directory and what to do with it - and the dry run and the
    /// listing say the same. Once it is moved, the copy goes whole. Red where the workers go first, where the dry run says the
    /// copy would go, or where it is met as the rename fails, a file failure naming nothing to put right.
    /// </summary>
    /// <param name="takenOver">Whether a marker says the harness took that directory over, rather than none being in it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASomebodysDirectoryWhereACopyIsMovedToGo_RefusesItsRemovalBeforeAnyWorkerGoes_AsItsDryRunSays(bool takenOver)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var aside = RemovalAside.Of(copy);
        var worker = Worker(copy, "357e24cw-1");

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);

        if (takenOver)
        {
            await Local(harness).CreateRootAsync(aside, CopyMark.AdoptionStopped, cancellationToken);
        }

        Directory.CreateDirectory(aside);
        File.WriteAllText(Path.Combine(aside, "mine.txt"), "mine");
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var why = $"'{aside}', where its removal moves it first, is in the way: "
            + (takenOver ? "the harness took over a directory that was there, which is yours to remove" : "nothing there says the harness made it, so it is yours to remove")
            + "; move or remove that directory, then ask again";
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);

        foreach (var measureOnly in new[] { true, false })
        {
            var kept = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly, cancellationToken);

            Assert.Equal([$"ssh pi: its copy at '{copy}' stays, and is still recorded: {why}"], kept.Lines);
            Assert.Equal((LegVerdict.Failed, HarnessExit.Refused), (kept.Verdict, kept.ExitCode));
            Assert.Equal((true, true), (Directory.Exists(worker), File.Exists(Path.Combine(aside, "mine.txt"))));
            Assert.Single(Record(harness).All(context.Layout));
        }

        // Put there once the copy was read: the removal of the copy itself refuses it in the same words, the copy whole.
        var refused = await Assert.ThrowsAsync<HarnessException>(() => Local(harness).RemoveCopyAsync(copy, cancellationToken));

        Assert.Equal((HarnessExit.Refused, $"'{copy}' was left whole: {why}"), (refused.ExitCode, refused.Message));
        Assert.True(File.Exists(HarnessLayout.SyncedCopyMarkerIn(copy)));
        Assert.EndsWith(
            $"'dssharness clean --gone-copies' leaves it recorded, as {why}",
            Listed(repository, Assert.Single(await Local(harness).ListCopiesAsync(repository, cancellationToken))),
            StringComparison.Ordinal);

        Directory.Move(aside, hosts.Combine("elsewhere"));

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), (removed.Verdict, removed.ExitCode));
        Assert.Equal((false, true), (Directory.Exists(copy), File.Exists(hosts.Combine("elsewhere", "mine.txt"))));
    }

    /// <summary>
    /// A removal killed as the last of a copy goes leaves its marker, which says the harness made it: the file of its tree's
    /// origin beside the marker has gone before it, never after. The tree's next sync makes the copy again beside what is
    /// left, and the next removal takes both. Red where the marker goes first, as what is left would then be a directory
    /// nothing says is the harness's, which every later removal of the copy refuses.
    /// </summary>
    [Fact]
    public async Task ARemovalKilledAsTheMarkerGoes_LeavesWhatTheNextRemovalTakes_AlsoOnceTheCopyIsMadeAgain()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var copy = hosts.Combine("repo.worktree-feature");
        var aside = RemovalAside.Of(copy);
        var reading = new CopyReading("20261219-101500-1a2b3c4d", null, 0);
        var from = new CopiedFrom("/mnt/d/work/repo", "a-machine", @"D:\work\repo");

        await Local(harness).MarkFinishedAsync(copy, reading, from, cancellationToken);
        Assert.True(File.Exists(OriginIn(copy)));

        // Ended as the directory itself goes, once all but the marker has.
        await Assert.ThrowsAsync<HarnessException>(() => Local(harness, new HoldsOpen(harness.FileSystem, Path.GetFileName(aside))).RemoveCopyAsync(copy, cancellationToken));

        Assert.Equal((true, false), (File.Exists(HarnessLayout.SyncedCopyMarkerIn(aside)), File.Exists(OriginIn(aside))));

        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        await Local(harness).MarkFinishedAsync(copy, reading, from, cancellationToken);

        Assert.Equal(CopyRemoval.Removed, (await Local(harness).RemoveCopyAsync(copy, cancellationToken)).As);
        Assert.Equal((false, false), (Directory.Exists(copy), Directory.Exists(aside)));

        static string OriginIn(string root) => BesideRecord.FileOf(HarnessLayout.SyncedCopyMarkerIn(root), LocalSyncTransport.OriginKind);
    }

    /// <summary>
    /// A copy whose removal stopped part way is listed by <c>list-worktree --hosts</c> as what that removal left aside, with its
    /// size and that the clean removes it, as the clean's dry run says it - never as recorded and not there; and a directory
    /// nothing marks that holds nothing at all is listed as one the clean removes, as it does. Both in <c>--json</c> too. Red
    /// where the listing looks at the copy's own place alone, or goes by the missing marker alone.
    /// </summary>
    /// <param name="stopped">Whether a removal stopped part way in the copy, rather than it being a directory that holds nothing.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyLeftAside_OrThatHoldsNothing_IsListedAsTheCleanRemovesIt(bool stopped)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var aside = RemovalAside.Of(copy);
        var tree = GoneTree(temp, "alpha");

        if (stopped)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
            Directory.CreateDirectory(Path.Combine(copy, "build"));
            File.WriteAllText(Path.Combine(copy, "build", "held.o"), "held open");
            await Assert.ThrowsAsync<HarnessException>(() => Local(harness, new HoldsOpen(harness.FileSystem, "build")).RemoveCopyAsync(copy, cancellationToken));
            Assert.Equal((false, true), (Directory.Exists(copy), Directory.Exists(aside)));
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(copy, "src"));
        }

        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, tree));

        var bytes = stopped ? harness.FileSystem.DirectorySize(aside) : 0;
        var left = stopped ? ", left aside by a removal that did not finish" : string.Empty;
        var listing = await Lister(harness, new RecordingInspector(Answering)).ListAsync(temp.Path, [], askHosts: true, cancellationToken);
        var host = Assert.Single(listing.Hosts!, host => host.Host == Pi);
        var found = Assert.Single(host.Copies).Found;

        Assert.Empty(host.Missing);
        Assert.Equal((copy, bytes), (found.Path, found.Bytes));
        Assert.Contains(
            $"  {copy}  {DiskSpace.Size(bytes)}{left}  gone from '{tree}': 'dssharness clean --gone-copies' removes it{(stopped ? string.Empty : ", as it holds nothing at all")}",
            WorktreeReports.List([], listing, json: false).Details ?? [],
            StringComparer.Ordinal);

        var said = ListedAsData(repository, found);

        Assert.Equal(bytes, said.GetProperty("bytes").GetInt64());
        Assert.Equal(
            stopped ? (aside, bytes, true) : (null, 0, false),
            said.GetProperty("leftAside") is { ValueKind: JsonValueKind.Object } asided
                ? (asided.GetProperty("path").GetString(), asided.GetProperty("bytes").GetInt64(), asided.GetProperty("copyGone").GetBoolean())
                : ((string?)null, 0L, false));

        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);

        Assert.Equal(
            [$"ssh pi: would remove its copy at '{copy}', of the worktree that was at '{tree}', {DiskSpace.Size(bytes)}{left}"],
            (await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken)).Lines);
        Assert.Equal((LegVerdict.Passed, HarnessExit.Success), ((await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken)) is var removed ? (removed.Verdict, removed.ExitCode) : default));
        Assert.Equal((false, false), (Directory.Exists(copy), Directory.Exists(aside)));
    }

    /// <summary>
    /// What an earlier removal left aside beside a copy that is there is dealt with as what it is, the copy as what it is, and
    /// each said: beside one the harness made, both go, the dry run saying what they hold together and how much of it is aside;
    /// beside somebody's, the aside goes and the copy stays, weighed apart; and one whose marker cannot be read keeps the copy,
    /// and the workers in it, for that - and a listing weighs them so too. Red where the aside is unsaid, its bytes are said as
    /// the copy's own, by the dry run or by the listing, or its marker is not read first.
    /// </summary>
    /// <param name="marked">Whether the copy at its place is one the harness made, rather than somebody's.</param>
    /// <param name="reads">Whether the aside's marker reads, as one the harness made.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task WhatIsAsideBesideACopyThere_IsSaidAndDealtWithApart_AsItsDryRunSays(bool marked, bool reads)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var aside = RemovalAside.Of(copy);
        var tree = GoneTree(temp, "alpha");

        if (marked)
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "main.c"), new string('m', 3000));
        await Local(harness).CreateRootAsync(aside, CopyMark.Complete, cancellationToken);
        File.WriteAllText(Path.Combine(aside, "part.o"), new string('p', 5000));

        if (!reads)
        {
            File.WriteAllText(HarnessLayout.SyncedCopyMarkerIn(aside), "not json");
        }

        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, tree));

        var (held, left) = (harness.FileSystem.DirectorySize(copy), harness.FileSystem.DirectorySize(aside));
        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);
        var unread = (await Local(harness).ReadMarkerAsync(copy, cancellationToken: cancellationToken)).Aside!.Read.Problem;
        var stays = $"ssh pi: its copy at '{copy}' stays, and is still recorded: its marker cannot be read: {unread?.TrimEnd('.')}";
        var listed = Assert.Single(await Local(harness).ListCopiesAsync(repository, cancellationToken));
        var asData = ListedAsData(repository, listed);

        Assert.Equal(marked && reads ? held + left : held, listed.Bytes);
        Assert.Equal((listed.Bytes, left), (asData.GetProperty("bytes").GetInt64(), asData.GetProperty("leftAside").GetProperty("bytes").GetInt64()));
        Assert.Equal(
            $"  {copy}  "
                + (!reads ? $"{DiskSpace.Size(held)}  gone from '/gone/alpha': 'dssharness clean --gone-copies' leaves it recorded, as its marker cannot be read: {unread?.TrimEnd('.')}"
                    : marked ? $"{DiskSpace.Size(held + left)}, {DiskSpace.Size(left)} of it left aside by a removal that did not finish  gone from '/gone/alpha': 'dssharness clean --gone-copies' removes it"
                    : $"{DiskSpace.Size(held)}  gone from '/gone/alpha': 'dssharness clean --gone-copies' forgets it and leaves it in place, as nothing there says the harness made it, so it is yours to remove; "
                        + $"it removes what a removal that did not finish left aside, {DiskSpace.Size(left)}"),
            Listed(repository, listed));

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal(
            [
                !reads ? stays
                    : marked ? $"ssh pi: would remove its copy at '{copy}', of the worktree that was at '{tree}', {DiskSpace.Size(held + left)}, {DiskSpace.Size(left)} of it left aside by a removal that did not finish"
                    : $"ssh pi: would leave '{copy}' in place, {DiskSpace.Size(held)}, and forget it, as nothing there says the harness made it, so it is yours to remove; "
                        + $"would remove what an earlier removal of it left aside, {DiskSpace.Size(left)}",
            ],
            measured.Lines);

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal(
            [
                !reads ? stays
                    : marked ? $"ssh pi: removed its copy at '{copy}', of the worktree that was at '{tree}'"
                    : $"ssh pi: left '{copy}' in place: nothing there says the harness made it; what an earlier removal of it left aside was removed",
            ],
            removed.Lines);
        Assert.Equal((measured.Verdict, measured.ExitCode), (removed.Verdict, removed.ExitCode));
        Assert.Equal(reads ? (LegVerdict.Passed, HarnessExit.Success) : (LegVerdict.Failed, HarnessExit.Refused), (removed.Verdict, removed.ExitCode));
        Assert.Equal((!marked || !reads, !reads), (Directory.Exists(copy), Directory.Exists(aside)));
    }

    /// <summary>
    /// The dry run of the removal of a gone tree's copy says what the removal does with a directory no marker is in: one that
    /// holds nothing at all, at the copy's own place or where an earlier removal left it aside, would be removed, and is; one
    /// holding a file would be left as somebody's, and is. Red where the dry run goes by the missing marker alone, or finds
    /// nothing where an empty aside lies.
    /// </summary>
    /// <param name="aside">Whether it lies where an earlier removal of the copy left it, the copy itself gone.</param>
    /// <param name="holds">Whether a file is in it.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ADryRunOverACopyNoMarkerIsIn_SaysItWouldGoOnlyWhereItHoldsNothing_AsItsRemovalDoes(bool aside, bool holds)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var at = aside ? RemovalAside.Of(copy) : copy;
        var tree = GoneTree(temp, "alpha");

        Directory.CreateDirectory(Path.Combine(at, "src"));

        if (holds)
        {
            File.WriteAllText(Path.Combine(at, "src", "mine.txt"), "mine");
        }

        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, tree));

        var remover = new HostCopyRemover(new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal(
            [
                holds
                    ? $"ssh pi: would leave '{copy}' in place, {DiskSpace.Size(4)}, and forget it, as nothing there says the harness made it, so it is yours to remove"
                    : $"ssh pi: would remove its copy at '{copy}', of the worktree that was at '{tree}', {DiskSpace.Size(0)}{(aside ? ", left aside by a removal that did not finish" : string.Empty)}",
            ],
            measured.Lines);
        Assert.True(Directory.Exists(at));

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal(
            [
                holds
                    ? $"ssh pi: left '{copy}' in place: nothing there says the harness made it"
                    : $"ssh pi: removed its copy at '{copy}', of the worktree that was at '{tree}'",
            ],
            removed.Lines);
        Assert.Equal((LegVerdict.Passed, HarnessExit.Success, holds), (removed.Verdict, removed.ExitCode, Directory.Exists(at)));
    }

    /// <summary>
    /// One copy's marker is asked of the harness on the host by the copy's path, and answered as the host read it - how the
    /// copy came to be, or the code and the words of why its marker cannot be read - and one the host never answered is that
    /// host being unavailable, never read as a marker that reads.
    /// </summary>
    [Fact]
    public async Task AMarkerRequest_NamesTheCopy_AndOneNeverAnswered_IsTheHostUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string copy = "/home/dev/repo.worktree-feature";
        HostAgentRequest? asked = null;
        var unread = new CopyMarkerRead(CopyOrigin.Unreadable, HarnessExit.Refused, "it is damaged.");
        var answer = unread;

        var answering = new ScriptedHostCommands((_, command) =>
        {
            asked = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions);
            command.OnOutputLine?.Invoke(SyncServe.Answer(answer));
            return HostResults.Finished(command, HarnessExit.Success);
        });

        Assert.Equal(unread, await Remote(answering).ReadMarkerAsync(copy, cancellationToken: cancellationToken));
        Assert.Equal([SyncServe.CommandName, SyncServe.ReadMarker, SyncServe.OperandsFollow, copy], asked?.Arguments);

        answer = new CopyMarkerRead(CopyOrigin.Made)
        {
            Holds = new CopyHolding(Bytes: 4096),
            Aside = new CopyAside("/home/dev/.repo.worktree-feature.removing", new CopyMarkerRead(CopyOrigin.Unmarked) { Holds = new CopyHolding(Nothing: true) }),
        };
        Assert.Equal(answer, await Remote(answering).ReadMarkerAsync(copy, weigh: true, cancellationToken));
        Assert.Equal([SyncServe.CommandName, SyncServe.ReadMarker, SyncServe.OperandsFollow, copy, SyncServe.Weigh], asked?.Arguments);

        var silent = new ScriptedHostCommands((_, command) => HostResults.Finished(command, HarnessExit.Success));
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Remote(silent).ReadMarkerAsync(copy, cancellationToken: cancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
        Assert.Contains($"did not answer what the marker of '{copy}' says", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A dry run of the removal of gone trees' copies weighs a copy whose marker does not hold what the harness writes as its
    /// host found it (<see cref="CopyLeft.Unreadable"/>), and one a refusal there left - a lock that does not read
    /// (<see cref="CopyLeft.Refused"/>) - each failed, 13, by the one map of the code a copy was left with
    /// (<see cref="Verdicts.OfACopyLeft"/>) - no run holds either, so waiting never ends it - so beside a copy left for a
    /// program that failed there (failed, 20) the dry run ends 20, the highest code of the kind ranked first, never 13 as a
    /// copy a run holds, nor as a code nobody gave a meaning. Red where a refusal's 13 is read as a hold or a defect.
    /// </summary>
    [Fact]
    public async Task ADryRunOverCopiesWhoseMarkerOrLockDoesNotRead_BesideOneAProgramFailedFor_EndsInTheProgramsCode()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var record = Record(harness);
        const string damaged = "/home/pi/repo.worktree-alpha";
        const string failing = "/home/pi/repo.worktree-beta";
        const string locked = "/home/pi/repo.worktree-gamma";
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RemoveWorkersAsync(damaged, true, Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
        transport.RemoveWorkersAsync(failing, true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<WorkersRemoval>(new HarnessException(HarnessExit.CommandFailed, "the program there failed.")));
        transport.RemoveWorkersAsync(locked, true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<WorkersRemoval>(new HarnessException(HarnessExit.Refused, "The lock of the copy does not read.")));
        transport.ReadMarkerAsync(damaged, true, Arg.Any<CancellationToken>())
            .Returns(new CopyMarkerRead(CopyOrigin.Unreadable, HarnessExit.Refused, "it is damaged."));
        transports.For(Arg.Any<HostReport>()).Returns(transport);
        record.Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), damaged, GoneTree(temp, "alpha")));
        record.Claim(context.Layout, new HostCopyEntry("beta", Pi.ToString(), failing, GoneTree(temp, "beta")));
        record.Claim(context.Layout, new HostCopyEntry("gamma", Pi.ToString(), locked, GoneTree(temp, "gamma")));
        var remover = new HostCopyRemover(new RecordingInspector(Answering), transports, Lock(harness), harness.FileSystem, harness.Platform);

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal(
            [new CopyLeft(LegVerdict.Failed, HarnessExit.Refused), new CopyLeft(LegVerdict.Failed, HarnessExit.CommandFailed), new CopyLeft(LegVerdict.Failed, HarnessExit.Refused)],
            measured.Unfinished);
        Assert.Equal((LegVerdict.Failed, HarnessExit.CommandFailed), (measured.Verdict, measured.ExitCode));
        Assert.Equal(
            [
                $"ssh pi: its copy at '{damaged}' stays, and is still recorded: its marker cannot be read: it is damaged",
                $"ssh pi: its copy at '{failing}' stays, and is still recorded: the program there failed",
                $"ssh pi: its copy at '{locked}' stays, and is still recorded: The lock of the copy does not read",
            ],
            measured.Lines);
        await transport.DidNotReceive().RemoveCopyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal(3, record.All(context.Layout).Count);
    }

    /// <summary>
    /// A removal stopped before every worker was dealt with answers, and never throws what it had done away: the workers
    /// gone by then are said removed, one it was stopped in is left as not removed - still marked, so asking again
    /// finishes it - and it says it was stopped, so the one not reached is not taken for dealt with.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARemovalStoppedBeforeEveryWorkerWasDealtWith_AnswersWhatWent_AndThatItWasStopped(bool partWay)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var tree = hosts.Combine("repo");
        var first = Worker(tree, "357e24cw-1");
        var second = Worker(tree, "357e24cw-2");

        foreach (var worker in new[] { first, second })
        {
            await Local(harness).CreateRootAsync(worker, CopyMark.Complete, TestContext.Current.CancellationToken);
            File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");
        }

        // Stopped as the second is asked about, which is once the first is gone and before anything of the second is - or
        // as the first is gone, between the two.
        var claims = new Claims { Asked = copy => { if (partWay && Path.GetFullPath(copy) == second) { stopping.Cancel(); } } };
        var disk = partWay ? harness.FileSystem : new InterruptsOnceRemoved(harness.FileSystem, first, stopping);

        var removal = await Local(harness, disk, claims).RemoveWorkersAsync(tree, cancellationToken: stopping.Token);

        Assert.True(removal.Interrupted);
        Assert.Equal([first], removal.Removed.Select(worker => worker.Path));
        Assert.Equal(partWay ? [(second, WorkerLeftAs.NotRemoved)] : [], removal.Left.Select(worker => (worker.Path, worker.As)));
        Assert.All(removal.Left, worker => Assert.Equal("its removal was stopped part way, and asking again finishes it", worker.Why));
        Assert.True(File.Exists(Path.Combine(second, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName)));
        Assert.Equal([first], claims.Forgotten);
    }

    /// <summary>
    /// A worker the disk will not list as it is removed - its marker gone by then, so what it holds has to be looked
    /// through - is that worker's alone to answer for, as one the harness refuses is: left as not removed, saying what
    /// the disk said, with its claim, and the others go.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWorkerTheDiskWillNotListAsItIsRemoved_IsLeftAsNotRemoved_AndTheOthersGo(bool denied)
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = hosts.Combine("repo");
        var first = Worker(tree, "357e24cw-1");
        var unlisted = Worker(tree, "357e24cw-2");
        var last = Worker(tree, "357e24cw-3");
        var marker = Path.Combine(unlisted, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        foreach (var worker in new[] { first, unlisted, last })
        {
            await Local(harness).CreateRootAsync(worker, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");
        }

        var claims = new Claims { Asked = copy => { if (Path.GetFullPath(copy) == unlisted) { File.Delete(marker); } } };
        var removal = await Local(harness, new WillNotListFiles(harness.FileSystem, unlisted, denied), claims).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Equal([first, last], removal.Removed.Select(worker => worker.Path));

        var left = Assert.Single(removal.Left);

        Assert.Equal((unlisted, WorkerLeftAs.NotRemoved, "the disk would not say."), (left.Path, left.As, left.Why));
        Assert.False(removal.Interrupted);
        Assert.True(File.Exists(Path.Combine(unlisted, "main.c")));
        Assert.Equal([first, last], claims.Forgotten);
    }

    /// <summary>A disk that will not say which files one directory holds, at any depth.</summary>
    private sealed class WillNotListFiles(IFileSystem inner, string directory, bool denied) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => !recursive || !string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) ? base.EnumerateFiles(path, recursive)
                : denied ? throw new UnauthorizedAccessException("the disk would not say.")
                : throw new IOException("the disk would not say.");
    }

    /// <summary>
    /// Everything is listed before anything goes: a removal that cannot list what an earlier one left aside has removed
    /// no worker by then, and fails naming the directory that could not be looked in - as a failure of the harness's,
    /// which is all that comes back from a host.
    /// </summary>
    [Fact]
    public async Task ARemovalThatCannotListWhatWasLeftAside_HasRemovedNothing_AndNamesWhereItLooked()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        var tree = hosts.Combine("repo");
        var worker = Worker(tree, "357e24cw-1");

        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, TestContext.Current.CancellationToken);

        // The workers are listed, and the slot will not be read again for what was left aside.
        var slot = Path.Combine(tree, HarnessLayout.MutationsDirectoryName);
        var disk = new ListsOnce(harness.FileSystem, slot);

        var failure = await Assert.ThrowsAsync<HarnessException>(
            () => Local(harness, disk).RemoveWorkersAsync(tree, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.FileFailed, failure.ExitCode);
        Assert.Equal($"'{slot}' could not be looked in: the disk would not say", failure.Message);
        Assert.True(Directory.Exists(worker));
    }

    /// <summary>
    /// Everything is listed before anything goes in the copies kept in the tree's .legs too: where the slot of such a copy
    /// will not be read, the removal fails naming it, and the tree's own worker is still there - a host answers a failure
    /// alone, so a worker that went before it would be one nothing said went.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARemovalThatCannotListTheSlotOfACopyInTheTreesLegs_HasRemovedNothing_AndNamesWhereItLooked(bool denied)
    {
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var tree = hosts.Combine("repo");
        var copy = HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "357e24c");
        var own = Worker(tree, "357e24cw-1");
        var slot = Path.Combine(copy, HarnessLayout.MutationsDirectoryName);

        await Local(harness).CreateRootAsync(tree, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(own, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(slot);

        var failure = await Assert.ThrowsAsync<HarnessException>(
            () => Local(harness, new CannotList(harness.FileSystem, slot, denied)).RemoveWorkersAsync(tree, cancellationToken: cancellationToken));

        Assert.Equal((HarnessExit.FileFailed, $"'{slot}' could not be looked in: the disk would not say"), (failure.ExitCode, failure.Message));
        Assert.True(Directory.Exists(own), "a worker went before every place was listed");
    }

    /// <summary>
    /// A host whose workers cannot be listed - the slot of its copy they are kept in will not be read - keeps its copy,
    /// still recorded, saying why, as any other failure there does: the deletion still says what it did.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostWhoseWorkersCannotBeListed_KeepsItsCopy_SayingWhy(bool denied)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var slot = Path.Combine(onPi, HarnessLayout.MutationsDirectoryName);

        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(Worker(onPi, "357e24cw-1"), CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        var deleted = await Service(harness, new HashSet<HostId> { Pi }, hostDisk: new CannotList(harness.FileSystem, slot, denied))
            .DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, deleted.Outcome.ExitCode);
        Assert.Equal(
            $"ssh pi: its copy at '{onPi}' stays, and is still recorded: '{slot}' could not be looked in: the disk would not say",
            Assert.Single(deleted.Outcome.Details ?? [], said => said.StartsWith("ssh pi: ", StringComparison.Ordinal)));
        Assert.False(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(onPi));
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// A removal stopped once its workers are gone, and before what an earlier one left aside is reached, leaves that
    /// aside for asking again, and answers that it was stopped.
    /// </summary>
    [Fact]
    public async Task ARemovalStoppedOnceItsWorkersAreGone_LeavesWhatAnEarlierOneLeftAside()
    {
        using var hosts = new TempDirectory();
        var harness = new HarnessFactory();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var tree = hosts.Combine("repo");
        var worker = Worker(tree, "357e24cw-1");
        var aside = RemovalAside.Of(Worker(tree, "357e24cw-2"));

        await Local(harness).CreateRootAsync(worker, CopyMark.Complete, TestContext.Current.CancellationToken);
        Directory.CreateDirectory(aside);
        File.WriteAllText(Path.Combine(aside, "part.o"), "what a removal left");

        var removal = await Local(harness, new InterruptsOnceRemoved(harness.FileSystem, worker, stopping)).RemoveWorkersAsync(tree, cancellationToken: stopping.Token);

        Assert.True(removal.Interrupted);
        Assert.Equal([worker], removal.Removed.Select(removed => removed.Path));
        Assert.Empty(removal.Left);
        Assert.True(Directory.Exists(aside));
        Assert.Equal(LegVerdict.Stopped, removal.Verdict);
    }

    /// <summary>
    /// A transport is never built without the claims its workers' removal asks about, nor without the lock that removal asks
    /// of the copy they are kept in: built without, it would remove a worker from under the sweep mutating it, or a copy
    /// from under the run working in it.
    /// </summary>
    [Fact]
    public void ATransport_IsNeverBuiltWithoutTheClaimsOnItsWorkers()
    {
        var harness = new HarnessFactory();

        Assert.Throws<ArgumentNullException>(() => new LocalSyncTransport(
            harness.FileSystem,
            new ManifestBuilder(harness.FileSystem, harness.Platform),
            harness.GitClient,
            harness.Platform,
            WindowsDouble.Disks(),
            null!,
            Lock(harness)));
        Assert.Throws<ArgumentNullException>(() => new LocalSyncTransport(
            harness.FileSystem,
            new ManifestBuilder(harness.FileSystem, harness.Platform),
            harness.GitClient,
            harness.Platform,
            WindowsDouble.Disks(),
            new Claims(),
            null!));
    }

    /// <summary>
    /// A host whose removal of a copy's workers was stopped there - by nothing this command did - keeps its copy, still
    /// recorded, saying which went: it is no interruption of this command, which ends as a copy not yet dealt with does - the
    /// copy left stopped, in the stopped verdict's code (<see cref="CopyLeft.KeptBy"/>), never poisoned.
    /// </summary>
    [Fact]
    public async Task AHostWhoseRemovalOfWorkersWasStoppedThere_KeepsItsCopy_AndIsNoInterruptionOfThisCommand()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        const string onPi = "/home/dev/repo.worktree-feature";
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RemoveWorkersAsync(onPi, true, Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
        transport.RemoveWorkersAsync(onPi, false, Arg.Any<CancellationToken>())
            .Returns(new WorkersRemoval([new WorkerRemoved(Worker(onPi, "357e24cw-1"), 2048)], []) { Interrupted = true });
        transport.ReadMarkerAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new CopyMarkerRead(CopyOrigin.Made));
        transports.For(Arg.Any<HostReport>()).Returns(transport);
        var remover = new AnswerKept(new HostCopyRemover(new RecordingInspector(Answering), transports, Lock(harness), harness.FileSystem, harness.Platform));

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));

        var service = new WorktreeService(
            harness.ContextLoader,
            harness.GitClient,
            harness.FileSystem,
            harness.PathBudget,
            harness.Platform,
            harness.Output,
            remover,
            harness.LocalTransport,
            harness.RunLock,
            harness.ProcessContext);

        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.Stopped), deleted.Outcome.ExitCode);
        Assert.Equal([new CopyLeft(LegVerdict.Stopped, Verdicts.ExitCodeFor(LegVerdict.Stopped))], remover.Answered!.Unfinished);
        Assert.Equal(LegVerdict.Stopped, remover.Answered.Verdict);
        Assert.Equal(
            "Worktree 'feature' was deleted, and 1 of its copies on hosts are not yet dealt with: run 'dssharness delete-worktree feature' once "
            + "what keeps each is gone.",
            deleted.Outcome.Message);
        Assert.Contains(
            $"ssh pi: its copy at '{onPi}' stays, and is still recorded: the removal of the mutation workers kept in it was stopped "
            + $"before each had been dealt with; 1 mutation worker(s) kept in it were removed before that, {DiskSpace.Size(2048)}",
            deleted.Outcome.Details ?? []);
        await transport.DidNotReceive().RemoveCopyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));
    }

    /// <summary>
    /// A deletion that leaves copies on two hosts ends in the copy of the kind the verdicts rank first, each copy weighed by
    /// the verdict it was left with where that is known (<see cref="CopyLeft"/>), never one guessed back from its code: a
    /// copy whose workers' removal was stopped on its host (stopped, 21) beside one whose removal failed there for a file the
    /// harness met (16) ends it 16, never 21 as a stop read poisoned; a copy kept by a worker whose marker does not hold what
    /// the harness writes (failed, 13) beside one whose removal failed there for a program (20) ends it 20, never 13 as a
    /// held one. Red where a copy's verdict is read back from its code.
    /// </summary>
    /// <param name="stoppedThere">Whether the first copy's workers' removal was stopped there, or a damaged marker keeps it.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletionLeavingCopiesOnTwoHosts_EndsInTheCopyOfTheKindRankedFirst_ByWhatEachWasLeftAs(bool stoppedThere)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        const string onPi = "/home/pi/repo.worktree-feature";
        const string onMac = "/Users/dev/repo.worktree-feature";
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();
        var damaged = new WorkersRemoval([], [new WorkerLeft(Worker(onPi, "357e24cw-1"), "its marker does not hold what the harness writes", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused)]);
        var macFailure = stoppedThere ? HarnessExit.FileFailed : HarnessExit.CommandFailed;

        transport.RemoveWorkersAsync(onPi, true, Arg.Any<CancellationToken>()).Returns(stoppedThere ? WorkersRemoval.None : damaged);
        transport.RemoveWorkersAsync(onPi, false, Arg.Any<CancellationToken>()).Returns(new WorkersRemoval([], []) { Interrupted = true });
        transport.RemoveWorkersAsync(onMac, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
        transport.RemoveCopyAsync(onMac, Arg.Any<CancellationToken>()).Returns(Task.FromException<CopyRemoved>(new HarnessException(macFailure, "The copy could not be removed there.")));
        transport.ReadMarkerAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new CopyMarkerRead(CopyOrigin.Made));
        transports.For(Arg.Any<HostReport>()).Returns(transport);
        var remover = new AnswerKept(new HostCopyRemover(new RecordingInspector(Answering), transports, Lock(harness), harness.FileSystem, harness.Platform));

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));
        record.Claim(layout, Entry(onMac, created.Path, Mac));

        var service = new WorktreeService(
            harness.ContextLoader,
            harness.GitClient,
            harness.FileSystem,
            harness.PathBudget,
            harness.Platform,
            harness.Output,
            remover,
            harness.LocalTransport,
            harness.RunLock,
            harness.ProcessContext);

        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(macFailure, deleted.Outcome.ExitCode);
        Assert.Equal(
            stoppedThere
                ? [new CopyLeft(LegVerdict.Stopped, Verdicts.ExitCodeFor(LegVerdict.Stopped)), new CopyLeft(LegVerdict.FileFailed, HarnessExit.FileFailed)]
                : [new CopyLeft(LegVerdict.Failed, HarnessExit.Refused), new CopyLeft(LegVerdict.Failed, HarnessExit.CommandFailed)],
            remover.Answered!.Unfinished);
        Assert.Equal(
            "Worktree 'feature' was deleted, and 2 of its copies on hosts are not yet dealt with: run 'dssharness delete-worktree feature' once "
            + "what keeps each is gone.",
            deleted.Outcome.Message);
        Assert.Equal([Entry(onPi, created.Path), Entry(onMac, created.Path, Mac)], record.Of(layout, "feature"));
    }

    /// <summary>A removal of a worktree's copies on hosts that keeps what the one it stands before answered.</summary>
    private sealed class AnswerKept(IHostCopyRemover inner) : IHostCopyRemover
    {
        /// <summary>What the last removal of a worktree's copies answered, or <see langword="null"/> before any.</summary>
        public HostCopyRemoval? Answered { get; private set; }

        public async Task<HostCopyRemoval> RemoveAsync(HarnessContext context, string worktree, string tree, HarnessConfig? treeConfig, RemovalRecords records, CancellationToken cancellationToken = default)
            => Answered = await inner.RemoveAsync(context, worktree, tree, treeConfig, records, cancellationToken);

        public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records)
            => inner.RemovalLocks(context, worktree, tree, runId, records);

        public IReadOnlyList<string> HostsHoldingGone(HarnessContext context) => inner.HostsHoldingGone(context);

        public Task<HostCopyRemoval> RemoveGoneAsync(HarnessContext context, string host, bool measureOnly, CancellationToken cancellationToken = default)
            => inner.RemoveGoneAsync(context, host, measureOnly, cancellationToken);

        public Task<HostCopyRemoval> RemoveGoneCopyAsync(HarnessContext context, HostCopyEntry copy, CancellationToken cancellationToken = default)
            => inner.RemoveGoneCopyAsync(context, copy, cancellationToken);

        public Task<HostCopyRemoval> RemoveUnderAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default)
            => inner.RemoveUnderAsync(context, directory, records, cancellationToken);
    }

    /// <summary>
    /// The removal of a tree's workers is asked of the harness on the host by the tree's own path, from the home
    /// directory - there when the tree and the directory it was kept in are gone - saying where it is only to measure;
    /// and one the host never answered is that host being unavailable, never read as no worker there.
    /// </summary>
    [Fact]
    public async Task ARemovalOfWorkers_NamesTheirTree_AndOneNeverAnswered_IsTheHostUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string tree = "/home/dev/repo.worktree-feature";
        var asked = new List<HostAgentRequest?>();
        var answer = new WorkersRemoval(
            [new WorkerRemoved(Worker(tree, "357e24cw-1"), 42)],
            [
                new WorkerLeft(Worker(tree, "357e24cw-2"), "a sweep still running holds it: run r", WorkerLeftAs.Held),
                new WorkerLeft(HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "357e24c"), "a run still running holds it: run s", WorkerLeftAs.Held) { Copy = KeptCopy.Leg },
                new WorkerLeft(tree, "a run still running holds it: run t", WorkerLeftAs.Held) { Copy = KeptCopy.Tree },
            ])
        {
            Untold = new UntoldPlace(Worker(tree, "357e24cw-3"), tree, UntoldPast.Why),
        };

        var answering = new ScriptedHostCommands((_, command) =>
        {
            asked.Add(JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions));
            command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncWorkersAnswer(answer)));
            return HostResults.Finished(command, HarnessExit.Success);
        });

        var removed = await Remote(answering).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);
        var measured = await Remote(answering).RemoveWorkersAsync(tree, measureOnly: true, cancellationToken);

        Assert.All(new[] { removed, measured }, told =>
        {
            Assert.Equal(answer.Removed, told.Removed);
            Assert.Equal(answer.Left, told.Left);
            Assert.Equal(answer.Untold, told.Untold);
        });
        Assert.Equal((false, true), (removed.Measured, measured.Measured));
        Assert.DoesNotContain(nameof(WorkersRemoval.Measured), SyncServe.Answer(new SyncWorkersAnswer(measured)), StringComparison.OrdinalIgnoreCase);
        Assert.Equal([SyncServe.CommandName, SyncServe.RemoveWorkers, SyncServe.OperandsFollow, tree], asked[0]?.Arguments);
        Assert.Equal([SyncServe.CommandName, SyncServe.RemoveWorkers, SyncServe.OperandsFollow, tree, SyncServe.MeasureOnly], asked[1]?.Arguments);
        Assert.All(asked, request => Assert.Equal("~", request?.Directory));

        var silent = new ScriptedHostCommands((_, command) => HostResults.Finished(command, HarnessExit.Success));
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Remote(silent).RemoveWorkersAsync(tree, cancellationToken: cancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
        Assert.Contains($"did not answer which mutation workers in '{tree}' it removed", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The far side's removal of a tree's workers answers as sync-serve answers every request: it removes them, leaving
    /// one a sweep still running on that machine holds; measures where asked only to; and refuses what it does not know as
    /// another build's (15, SyncServe.DifferentBuilds), never a usage error of a command line nobody typed.
    /// </summary>
    [Fact]
    public async Task SyncServe_AnswersARemovalOfWorkers_LeavingOneASweepHolds()
    {
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var tree = hosts.Combine("repo.worktree-feature");
        var free = Worker(tree, "357e24cw-1");
        var held = Worker(tree, "357e24cw-2");

        await Local(harness).CreateRootAsync(free, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(held, CopyMark.Complete, cancellationToken);

        // Claimed by this very process, which the command line run within it finds still running.
        var sweep = RunId.New();
        var copies = new WorkerCopies(Sync(harness), Local(harness), harness.FileSystem, harness.Output, harness.Identity, "check-mutations");

        Assert.True(copies.Claim(held, sweep).Taken);

        var measured = await CliRunner.RunAsync(["sync-serve", SyncServe.RemoveWorkers, SyncServe.OperandsFollow, tree, SyncServe.MeasureOnly], cancellationToken);

        Assert.Equal(HarnessExit.Success, measured.ExitCode);
        Assert.Equal([free], SyncServe.ReadAnswer<SyncWorkersAnswer>(measured.StandardOutput.Trim())?.Workers.Removed.Select(worker => worker.Path));
        Assert.True(Directory.Exists(free));

        var result = await CliRunner.RunAsync(["sync-serve", SyncServe.RemoveWorkers, SyncServe.OperandsFollow, tree], cancellationToken);
        var answer = SyncServe.ReadAnswer<SyncWorkersAnswer>(result.StandardOutput.Trim())?.Workers;

        Assert.Equal(HarnessExit.Success, result.ExitCode);
        Assert.Equal([free], answer?.Removed.Select(worker => worker.Path));

        var left = Assert.Single(answer!.Left);

        Assert.Equal((held, WorkerLeftAs.Held), (left.Path, left.As));
        Assert.StartsWith("a sweep still running holds it: ", left.Why, StringComparison.Ordinal);
        Assert.Contains($"run {sweep.Value}", left.Why, StringComparison.Ordinal);
        Assert.False(Directory.Exists(free));
        Assert.True(Directory.Exists(held));

        copies.Release(held, sweep);

        var unknown = await CliRunner.RunAsync(["sync-serve", SyncServe.RemoveWorkers, SyncServe.OperandsFollow, tree, "everything"], cancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, unknown.ExitCode);
        Assert.Contains(
            $"sync operation '{SyncServe.RemoveWorkers}' takes '{SyncServe.MeasureOnly}' after its root, or nothing; it was given 'everything'. The two ends are different builds.",
            unknown.StandardError,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(held));
    }

    /// <summary>
    /// A listing is asked of the harness on the host by the main copy's path, from the home directory, which is there
    /// when the directory the copies are kept in is not; and one the host never answered is that host being
    /// unavailable, never read as a host keeping nothing.
    /// </summary>
    [Fact]
    public async Task AListingRequest_NamesTheMainCopy_AndOneNeverAnswered_IsTheHostUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string main = "/home/dev/repo";
        HostAgentRequest? asked = null;
        var kept = new HostCopyFound("feature", main + ".worktree-feature", CopyOrigin.Made, 42) { CreatedBy = "laptop", CreatedUtc = "2026-09-28T10:00:00Z" };

        var answering = new ScriptedHostCommands((_, command) =>
        {
            asked = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions);
            command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncCopiesAnswer([kept])));
            return HostResults.Finished(command, HarnessExit.Success);
        });

        Assert.Equal([kept], await Remote(answering).ListCopiesAsync(main, cancellationToken));
        Assert.Equal([SyncServe.CommandName, SyncServe.ListCopies, SyncServe.OperandsFollow, main], asked?.Arguments);
        Assert.Equal("~", asked?.Directory);

        var silent = new ScriptedHostCommands((_, command) => HostResults.Finished(command, HarnessExit.Success));
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Remote(silent).ListCopiesAsync(main, cancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refusal.ExitCode);
        Assert.Contains($"did not answer which copies it keeps beside '{main}'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>The far side's listing answers as sync-serve, the command a remote sync's agent starts, answers every request.</summary>
    [Fact]
    public async Task SyncServe_AnswersAListingRequest()
    {
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var main = hosts.Combine("repo");
        await Local(new HarnessFactory()).CreateRootAsync(main + ".worktree-feature", CopyMark.Complete, cancellationToken);

        var result = await CliRunner.RunAsync(["sync-serve", SyncServe.ListCopies, SyncServe.OperandsFollow, main], cancellationToken);

        Assert.Equal(HarnessExit.Success, result.ExitCode);

        var copy = Assert.Single(SyncServe.ReadAnswer<SyncCopiesAnswer>(result.StandardOutput.Trim())!.Copies);
        Assert.Equal(("feature", main + ".worktree-feature", CopyOrigin.Made), (copy.Name, copy.Path, copy.Origin));
    }

    /// <summary>
    /// A copy no record here holds, which the other system of this machine synced - its marker naming the tree as WSL spells
    /// it, its place on Windows beside it - is listed with that tree's standing told by that place, as a recorded copy's is:
    /// here, never said to be one that cannot be looked at for a spelling of the other system.
    /// </summary>
    [Fact]
    public async Task AnUnrecordedCopyItsWslMarked_IsListedWithItsTreeHere_ByThePlaceItsMarkerRecords()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var eta = Tree(temp, "elsewhere", "eta");
        Assert.SkipWhen(eta.StartsWith('/'), "Only Windows reaches a tree its WSL marked by the place recorded beside WSL's spelling.");

        await Local(harness).MarkFinishedAsync(
            hosts.Combine("pi", "repo") + ".worktree-eta",
            new CopyReading(null, null, 0),
            new CopiedFrom("/mnt/d/elsewhere/eta", null, eta),
            cancellationToken);

        var worktrees = await harness.WorktreeService.ListAsync(temp.Path, cancellationToken);
        var listing = await Lister(harness, new RecordingInspector(Answering)).ListAsync(temp.Path, worktrees, askHosts: true, cancellationToken);
        var copy = Assert.Single(listing.Hosts!.SelectMany(host => host.Copies));

        Assert.Equal(
            ("eta", CopyStanding.Unrecorded, "/mnt/d/elsewhere/eta", eta, true, string.Empty),
            (copy.Found.Name, copy.Standing, copy.Tree, copy.Found.Place, copy.TreeHere, copy.Why));
    }

    /// <summary>
    /// Listing the worktrees sets the copies this machine records against the worktrees there are - a worktree's, a
    /// tree's still here outside the worktrees root, and those a worktree that is gone left, with the clean that removes
    /// them by their tree, and, where a worktree here bears the gone one's name now, that deleting it would take them too
    /// - and, asked, what each declared host keeps: a copy recorded, one the record does not hold, which nothing here
    /// reaches, said with the tree its marker names and whether that tree is here, and one recorded that is not there,
    /// with what forgets it by where its tree stands. A host that cannot be asked, and a copy on a host no configuration
    /// here declares, are named, and the listing fails with the highest code a host was left with.
    /// </summary>
    [Fact]
    public async Task TheListing_SetsWhatEachHostKeeps_AgainstTheRecord()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo");
        var onMac = hosts.Combine("mac", "repo");

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "alpha", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);

        var alpha = harness.FileSystem.ResolveLinks(created.Path);
        var beta = Tree(temp, "elsewhere", "beta");
        var lfprobe = GoneTree(temp, "lfprobe");
        var gamma = GoneTree(temp, "gamma");
        var old = GoneTree(temp, "old");
        var formerAlpha = GoneTree(temp, "alpha");
        var zetaTree = GoneTree(temp, "zeta");
        var delta = Tree(temp, "elsewhere", "delta");

        foreach (var name in new[] { "alpha", "beta", "lfprobe" })
        {
            await Local(harness).CreateRootAsync(onPi + HostCopies.WorktreeSuffix + name, CopyMark.Complete, cancellationToken);
        }

        // Two copies no record here holds, each finished by a sync that named its tree: one gone, one here.
        await Local(harness).MarkFinishedAsync(onPi + ".worktree-zeta", new CopyReading(null, null, 0), new CopiedFrom(zetaTree, null), cancellationToken);
        await Local(harness).MarkFinishedAsync(onPi + ".worktree-eta", new CopyReading(null, null, 0), new CopiedFrom(beta, null), cancellationToken);

        record.Claim(layout, new HostCopyEntry("alpha", Pi.ToString(), onPi + ".worktree-alpha", alpha));

        // A gone tree that bore the name the worktree here bears now.
        record.Claim(layout, new HostCopyEntry("alpha", Mac.ToString(), onMac + ".worktree-alpha", formerAlpha));
        record.Claim(layout, new HostCopyEntry("beta", Pi.ToString(), onPi + ".worktree-beta", beta));
        record.Claim(layout, new HostCopyEntry("lfprobe", Pi.ToString(), onPi + ".worktree-lfprobe", lfprobe));
        record.Claim(layout, new HostCopyEntry("lfprobe", Mac.ToString(), onMac + ".worktree-lfprobe", lfprobe + Path.DirectorySeparatorChar));
        record.Claim(layout, new HostCopyEntry("gamma", Pi.ToString(), onPi + ".worktree-gamma", gamma));
        record.Claim(layout, new HostCopyEntry("old", "ssh old", "/home/old/repo.worktree-old", old));
        record.Claim(layout, new HostCopyEntry("delta", Pi.ToString(), onPi + ".worktree-delta", delta));

        var inspector = new RecordingInspector(host => host == Pi
            ? Answering(host)
            : new HostReport { Host = host, Reason = "the host could not be reached: ssh said ssh: connect to host 192.0.2.10 port 22: Connection timed out" });

        var worktrees = await harness.WorktreeService.ListAsync(temp.Path, cancellationToken);
        var listing = await Lister(harness, inspector).ListAsync(temp.Path, worktrees, askHosts: true, cancellationToken);

        Assert.Equal(["alpha"], worktrees.Select(worktree => worktree.Name));
        Assert.Equal([Mac, Pi], inspector.Inspected);
        Assert.Equal(["alpha"], listing.OfListed.Keys);
        Assert.Equal([(Pi.ToString(), onPi + ".worktree-alpha")], listing.OfListed["alpha"].Select(copy => (copy.Host, copy.Path)));
        Assert.Equal([("beta", beta), ("delta", delta)], listing.Elsewhere.Select(tree => (tree.Name, tree.Tree)));
        Assert.Equal(
            [("alpha", formerAlpha, 1, worktrees[0].Path), ("gamma", gamma, 1, null), ("lfprobe", lfprobe, 2, null), ("old", old, 1, null)],
            listing.Gone.Select(tree => (tree.Name, tree.Tree, tree.Copies.Count, tree.NameNowAt)));

        var mac = listing.Hosts![0];
        var pi = listing.Hosts[1];

        Assert.Equal(HarnessExit.HostUnavailable, mac.ExitCode);
        Assert.Empty(mac.Copies);
        Assert.Equal(HarnessExit.Success, pi.ExitCode);
        Assert.Equal(
            [
                ("alpha", CopyStanding.Listed, alpha, false),
                ("beta", CopyStanding.Elsewhere, beta, false),
                ("eta", CopyStanding.Unrecorded, beta, true),
                ("lfprobe", CopyStanding.Gone, lfprobe, false),
                ("zeta", CopyStanding.Unrecorded, zetaTree, false),
            ],
            pi.Copies.Select(copy => (copy.Found.Name, copy.Standing, copy.Tree, copy.TreeHere)));
        Assert.Equal([("gamma", CopyStanding.Gone), ("delta", CopyStanding.Elsewhere)], pi.Missing.Select(copy => (copy.Entry.Worktree, copy.Standing)));
        Assert.Equal(["ssh old"], listing.Undeclared.Select(copy => copy.Host));
        Assert.Equal(HarnessExit.HostUnavailable, listing.ExitCode);

        var report = WorktreeReports.List(worktrees, listing, json: false);
        string Size(string name) => DiskSpace.Size(pi.Copies.Single(copy => copy.Found.Name == name).Found.Bytes!.Value);
        string Made(string name) => pi.Copies.Single(copy => copy.Found.Name == name).Found.CreatedUtc!;

        Assert.Equal(HarnessExit.HostUnavailable, report.ExitCode);
        Assert.Equal(
            "1 worktree(s); 4 worktree(s) that are gone left copies on hosts, which 'dssharness clean --gone-copies' removes; "
            + "1 of 2 host(s) could not be asked",
            report.Message);
        Assert.Equal(
            [
                worktrees[0].ToString(),
                $"  ssh pi: {onPi}.worktree-alpha",
                $"beta, the worktree at '{beta}', outside the worktrees root",
                $"  ssh pi: {onPi}.worktree-beta",
                $"delta, the worktree at '{delta}', outside the worktrees root",
                $"  ssh pi: {onPi}.worktree-delta",
                $"alpha, gone from '{formerAlpha}': 'dssharness clean --gone-copies' removes the copies it left; 'alpha' is now the worktree at "
                    + $"'{worktrees[0].Path}', whose deletion would take them with it - the clean never reaches it",
                $"  ssh mac: {onMac}.worktree-alpha",
                $"gamma, gone from '{gamma}': 'dssharness clean --gone-copies' removes the copies it left",
                $"  ssh pi: {onPi}.worktree-gamma",
                $"lfprobe, gone from '{lfprobe}': 'dssharness clean --gone-copies' removes the copies it left",
                $"  ssh pi: {onPi}.worktree-lfprobe",
                $"  ssh mac: {onMac}.worktree-lfprobe",
                $"old, gone from '{old}': 'dssharness clean --gone-copies' removes the copies it left",
                "  ssh old: /home/old/repo.worktree-old",
                $"ssh mac: could not be asked about the copies beside '{onMac}': the host could not be reached: ssh said ssh: connect to host 192.0.2.10 port 22: Connection timed out",
                $"ssh pi keeps 5 worktree copies beside '{onPi}', {DiskSpace.Size(pi.Copies.Sum(copy => copy.Found.Bytes!.Value))} in all",
                $"  {onPi}.worktree-alpha  {Size("alpha")}  worktree 'alpha'",
                $"  {onPi}.worktree-beta  {Size("beta")}  the worktree at '{beta}'",
                $"  {onPi}.worktree-eta  {Size("eta")}  not recorded here, so nothing here reaches it; made by the harness at {Made("eta")}; made from "
                    + $"'{beta}', a tree on this machine",
                $"  {onPi}.worktree-lfprobe  {Size("lfprobe")}  gone from '{lfprobe}': 'dssharness clean --gone-copies' removes it",
                $"  {onPi}.worktree-zeta  {Size("zeta")}  not recorded here, so nothing here reaches it; made by the harness at {Made("zeta")}; made from "
                    + $"'{zetaTree}', which is not here: gone from this machine, or another machine's",
                $"  {onPi}.worktree-gamma  recorded here, and not there: gone from '{gamma}': 'dssharness clean --gone-copies' forgets it",
                $"  {onPi}.worktree-delta  recorded here, and not there: the next sync of the worktree at '{delta}' there makes it again",
                "ssh old: recorded as keeping '/home/old/repo.worktree-old', and no configuration here declares it, so it was not asked",
            ],
            report.Details);

        // As data: the clean that removes a gone tree's copies, where its name is a worktree's now, and what each copy
        // the record does not hold was made from.
        using var document = JsonDocument.Parse(Assert.Single(WorktreeReports.List(worktrees, listing, json: true).Data!));
        var formerly = document.RootElement.GetProperty("gone")[0];
        var copies = document.RootElement.GetProperty("hosts")[1].GetProperty("copies");

        Assert.Equal(("dssharness clean --gone-copies", worktrees[0].Path), (formerly.GetProperty("deletedBy").GetString(), formerly.GetProperty("nameNowAt").GetString()));
        Assert.Equal((beta, true), (copies[2].GetProperty("tree").GetString(), copies[2].GetProperty("treeHere").GetBoolean()));
        Assert.Equal((zetaTree, false), (copies[4].GetProperty("tree").GetString(), copies[4].GetProperty("treeHere").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, copies[0].GetProperty("treeHere").ValueKind);
        Assert.Equal(
            ["gone", "elsewhere"],
            document.RootElement.GetProperty("hosts")[1].GetProperty("missing").EnumerateArray().Select(missing => missing.GetProperty("standing").GetString()));
    }

    /// <summary>
    /// A host whose agent ends in a defect's code (70) as its copies are listed - those beside the main checkout's, or those
    /// beside an earlier place the record names - is listed as that host's answer, in its code and words, and the host after
    /// it is still asked and its copies listed, the listing ending in that code. Red where a host's 70 is read as a defect of
    /// this process's own: the listing ended there, every other host's answer lost.
    /// </summary>
    /// <param name="earlier">Whether the agent answers for the copies beside the main checkout's, and meets the defect at the earlier place.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostWhoseAgentMeetsADefectAsItIsListed_IsThatHostsAnswer_AndTheNextHostIsStillListed(bool earlier)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var former = hosts.Combine("mac", "former");
        var onPi = hosts.Combine("pi", "repo") + HostCopies.WorktreeSuffix + "beta";
        var beta = Tree(temp, "elsewhere", "beta");
        var said = OneHostsAgentMeetsADefect.Said(Mac, SyncServe.ListCopies);

        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        record.Claim(layout, new HostCopyEntry("beta", Mac.ToString(), former + HostCopies.WorktreeSuffix + "beta", beta));
        record.Claim(layout, new HostCopyEntry("beta", Pi.ToString(), onPi, beta));

        // Every place of the Mac's is asked of the agent that meets the defect, or the earlier one alone.
        var agent = OneHostsAgentMeetsADefect.To(Mac);
        var mac = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();
        var others = new LocalHosts(harness, harness.FileSystem);

        mac.ListCopiesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => earlier && call.ArgAt<string>(0) != former
                ? Task.FromResult<IReadOnlyList<HostCopyFound>>([])
                : agent.ListCopiesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)));
        transports.For(Arg.Any<HostReport>()).Returns(call => call.Arg<HostReport>().Host == Mac ? mac : others.For(call.Arg<HostReport>()));

        var inspector = new RecordingInspector(Answering);
        var listing = await new HostCopyLister(harness.ContextLoader, inspector, transports, harness.FileSystem, harness.Platform)
            .ListAsync(temp.Path, [], askHosts: true, cancellationToken);
        var (first, second) = (listing.Hosts![0], listing.Hosts[1]);

        Assert.Equal([Mac, Pi], inspector.Inspected);
        Assert.Equal((Mac, HarnessExit.InternalError, earlier ? null : said), (first.Host, first.ExitCode, first.Unasked));
        Assert.Equal(earlier ? [(former, said)] : [], first.Earlier.Select(place => (place.RepositoryPath, place.Unasked!)));
        Assert.Equal((Pi, HarnessExit.Success), (second.Host, second.ExitCode));
        Assert.Equal([onPi], second.Copies.Select(copy => copy.Found.Path));
        Assert.Equal(HarnessExit.InternalError, listing.ExitCode);
        Assert.Equal(HarnessExit.InternalError, WorktreeReports.List([], listing, json: true).ExitCode);
    }

    /// <summary>
    /// A copy a gone worktree left that the harness took over, or that nothing marks as the harness's, is one deleting
    /// the name forgets and leaves in place; and one whose marker cannot be read, one it leaves recorded. Said as that,
    /// so nobody deletes a name expecting a copy to go that will not.
    /// </summary>
    [Theory]
    [InlineData(CopyOrigin.TakenOver, "forgets it and leaves it in place, as the harness took over a directory that was there, which is yours to remove")]
    [InlineData(CopyOrigin.Unmarked, "forgets it and leaves it in place, as nothing there says the harness made it, so it is yours to remove")]
    [InlineData(CopyOrigin.Unreadable, "leaves it recorded, as its marker cannot be read: it is damaged")]
    public void ACopyAGoneWorktreeLeft_IsSaidAsWhatDeletingItsNameDoesWithIt(CopyOrigin origin, string expected)
    {
        var found = origin == CopyOrigin.Unreadable
            ? new HostCopyFound("lfprobe", "/home/pi/repo.worktree-lfprobe", origin, 1024, HarnessExit.Refused, "it is damaged.")
            : new HostCopyFound("lfprobe", "/home/pi/repo.worktree-lfprobe", origin, 1024);
        var listing = new HostCopyListing
        {
            Hosts = [new HostCopiesAnswer(Pi, "/home/pi/repo") { Copies = [new HostCopySeen(found, CopyStanding.Gone, "/gone/lfprobe")] }],
        };

        var report = WorktreeReports.List([], listing, json: false);

        Assert.Equal("no worktrees; asked 1 host(s)", report.Message);
        Assert.Contains("ssh pi keeps 1 worktree copy beside '/home/pi/repo', 1 KiB in all", report.Details ?? [], StringComparer.Ordinal);
        Assert.Contains(
            $"  /home/pi/repo.worktree-lfprobe  1 KiB  gone from '/gone/lfprobe': 'dssharness clean --gone-copies' {expected}",
            report.Details ?? [],
            StringComparer.Ordinal);
    }

    /// <summary>
    /// A host is asked about the copies it keeps where its item keeps this machine's - beside the REPOSITORY_PATH the item
    /// sets, never config.json's repositoryPath, whose copies are another machine's - and one whose item cannot be read is
    /// asked nothing and named with no path, in text and in --json: where it keeps its copies is not known, and config.json's
    /// path, which its item was written to replace, would send its reader to another directory.
    /// </summary>
    [Fact]
    public async Task AHostIsListedWhereItsItemKeepsItsCopies_AndOneWhoseItemCannotBeRead_WithNoPath()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var mine = hosts.Combine("pi", "mine", "repo");

        foreach (var (item, env) in new[]
        {
            ("pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={mine}\n"),
            ("mac", "ADDRESS=mac.invalid\nUSER=dev\nREPOSITORY_PAHT=/Users/dev/mine/repo\n"),
        })
        {
            WriteSshItem(temp, harness, item, env);
        }

        // A copy beside each place config.json names, and one beside the item's: only the item's is this machine's.
        foreach (var copy in new[] { mine + ".worktree-alpha", hosts.Combine("pi", "repo") + ".worktree-beta", hosts.Combine("mac", "repo") + ".worktree-gamma" })
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
        }

        var inspector = new RecordingInspector(Answering);
        var worktrees = await harness.WorktreeService.ListAsync(temp.Path, cancellationToken);
        var listing = await Lister(harness, inspector).ListAsync(temp.Path, worktrees, askHosts: true, cancellationToken);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var unknown = Assert.Throws<HarnessException>(() => HostCopies.RepositoryOf(context, Mac)).Message;

        var mac = listing.Hosts![0];
        var pi = listing.Hosts[1];

        Assert.True(pi.Unasked is null, pi.Unasked);
        Assert.Equal([Pi], inspector.Inspected);
        Assert.Equal((Mac, null, unknown, HarnessExit.HostUnavailable), (mac.Host, mac.RepositoryPath, mac.Unasked, mac.ExitCode));
        Assert.Empty(mac.Copies);
        Assert.Equal((Pi, mine, HarnessExit.Success), (pi.Host, pi.RepositoryPath, pi.ExitCode));
        Assert.Equal([mine + ".worktree-alpha"], pi.Copies.Select(copy => copy.Found.Path));
        Assert.StartsWith(
            "Where host ssh mac keeps its copies for this machine is not known, since its item cannot be read: ",
            unknown,
            StringComparison.Ordinal);

        var report = WorktreeReports.List(worktrees, listing, json: false);
        var size = DiskSpace.Size(pi.Copies[0].Found.Bytes!.Value);

        // Its copy's own line says what the record makes of it, which is not this test's.
        Assert.Equal(3, report.Details!.Count);
        Assert.Equal(
            [$"ssh mac: could not be asked about its copies: {unknown.TrimEnd('.')}", $"ssh pi keeps 1 worktree copy beside '{mine}', {size} in all"],
            report.Details.Take(2));
        Assert.StartsWith($"  {mine}.worktree-alpha  {size}  ", report.Details[2], StringComparison.Ordinal);

        using var document = JsonDocument.Parse(Assert.Single(WorktreeReports.List(worktrees, listing, json: true).Data!));
        var asked = document.RootElement.GetProperty("hosts");

        Assert.Equal(JsonValueKind.Null, asked[0].GetProperty("repositoryPath").ValueKind);
        Assert.Equal(unknown, asked[0].GetProperty("unasked").GetString());
        Assert.Equal(mine, asked[1].GetProperty("repositoryPath").GetString());
    }

    /// <summary>
    /// A gone tree's copy is measured where the record says it is, as its removal removes it: at its own path, beside the
    /// repositoryPath it was kept beside - a copy recorded before the host's item set REPOSITORY_PATH elsewhere is measured
    /// beside config.json's, where it still is, and one kept beside the item's beside that - never only beside where the
    /// host keeps this machine's copies now, where the dry run found nothing and said the copy would only be forgotten
    /// while the clean it measured removed gigabytes. The listing finds each where it is, as the clean would remove it.
    /// </summary>
    [Fact]
    public async Task AGoneTreesCopy_IsMeasuredWhereItIsRecorded_AsItsRemovalRemovesIt()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var declared = hosts.Combine("pi", "repo");
        var mine = hosts.Combine("pi", "mine", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={mine}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var record = Record(harness);
        var formerAlpha = GoneTree(temp, "alpha");
        var formerBeta = GoneTree(temp, "beta");
        var older = declared + ".worktree-alpha";
        var newer = mine + ".worktree-beta";

        foreach (var copy in new[] { older, newer })
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(copy, "built.o"), "made by a build");
        }

        // Recorded when config.json's repositoryPath was where the host kept this machine's copies, then the item's.
        record.Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), older, formerAlpha));
        record.Claim(context.Layout, new HostCopyEntry("beta", Pi.ToString(), newer, formerBeta));

        var inspector = new RecordingInspector(Answering);
        var worktrees = await harness.WorktreeService.ListAsync(temp.Path, cancellationToken);
        var listing = await Lister(harness, inspector).ListAsync(temp.Path, worktrees, askHosts: true, cancellationToken);
        var pi = listing.Hosts!.Single(host => host.Host == Pi);

        Assert.True(pi.Unasked is null, pi.Unasked);
        Assert.Equal(mine, pi.RepositoryPath);
        Assert.Equal([("beta", CopyStanding.Gone)], pi.Copies.Select(copy => (copy.Found.Name, copy.Standing)));
        Assert.Equal([declared], pi.Earlier.Select(place => place.RepositoryPath));
        Assert.Equal([("alpha", CopyStanding.Gone)], pi.Earlier[0].Copies.Select(copy => (copy.Found.Name, copy.Standing)));
        Assert.Empty(pi.Missing);
        Assert.Contains(
            $"ssh pi keeps 1 worktree copy beside '{declared}', where this machine's record says it kept copies before, "
                + $"{DiskSpace.Size(pi.Earlier[0].Copies[0].Found.Bytes!.Value)} in all",
            WorktreeReports.List(worktrees, listing, json: false).Details ?? [],
            StringComparer.Ordinal);

        var remover = new HostCopyRemover(inspector, new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);
        var olderSize = DiskSpace.Size(harness.FileSystem.DirectorySize(older));
        var newerSize = DiskSpace.Size(harness.FileSystem.DirectorySize(newer));

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal(
            [
                $"ssh pi: would remove its copy at '{older}', of the worktree that was at '{formerAlpha}', {olderSize}",
                $"ssh pi: would remove its copy at '{newer}', of the worktree that was at '{formerBeta}', {newerSize}",
            ],
            measured.Lines);
        Assert.Equal(HarnessExit.Success, measured.ExitCode);
        Assert.True(Directory.Exists(older));
        Assert.True(Directory.Exists(newer));
        Assert.Equal(2, record.All(context.Layout).Count);

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        // What the dry run promised is what the removal did, copy for copy.
        Assert.Equal(
            [
                $"ssh pi: removed its copy at '{older}', of the worktree that was at '{formerAlpha}'",
                $"ssh pi: removed its copy at '{newer}', of the worktree that was at '{formerBeta}'",
            ],
            removed.Lines);
        Assert.Equal(HarnessExit.Success, removed.ExitCode);
        Assert.False(Directory.Exists(older));
        Assert.False(Directory.Exists(newer));
        Assert.Empty(record.All(context.Layout));
    }

    /// <summary>
    /// A tree that cannot be looked at is never read as gone, so no copy of it is ever removed: one whose directory is not
    /// there either - a drive or a share not mounted - one spelt for the other system, as a checkout used from Windows and
    /// from WSL records, and one this user may not look at, each stays recorded on the host, refused (13) and weighed failed -
    /// no run holds it, so waiting never ends it - its line saying why,
    /// by the clean's dry run and the clean alike, and by a deletion of a worktree of its name; the listing says each with
    /// why and never names the clean for it. A tree seen to be gone is still removed, an orchestrator's agent's among them
    /// once its orchestrator's directory is gone too, the worktrees root there to look in.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseTreeCannotBeLookedAt_IsNeverRemoved()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var onPi = hosts.Combine("pi", "repo");
        var unmounted = temp.Combine("unmounted");
        var unseen = Path.Combine(unmounted, "alpha");
        var otherSystems = OperatingSystem.IsWindows() ? "/mnt/d/Source/repo/.wt/beta" : @"D:\Source\repo\.wt\beta";
        var forbidden = GoneTree(temp, "gamma");
        var agent = Path.Combine(Directory.CreateDirectory(temp.Combine(".wt")).FullName, "o1", "xa");
        var disk = new UnlookableAt(harness.FileSystem, forbidden);
        var record = new HostCopyRecord(disk, harness.Platform.PathComparison);
        var entries = new[]
        {
            new HostCopyEntry("alpha", Pi.ToString(), onPi + ".worktree-alpha", unseen),
            new HostCopyEntry("beta", Pi.ToString(), onPi + ".worktree-beta", otherSystems),
            new HostCopyEntry("gamma", Pi.ToString(), onPi + ".worktree-gamma", forbidden),
            new HostCopyEntry("o1--xa", Pi.ToString(), onPi + ".worktree-o1--xa", agent),
        };

        foreach (var entry in entries)
        {
            await Local(harness).CreateRootAsync(entry.Path, CopyMark.Complete, cancellationToken);
            record.Claim(context.Layout, entry);
        }

        string Untold(HostCopyEntry entry, string why)
            => $"ssh pi: its copy at '{entry.Path}' stays, and is still recorded: whether the worktree at '{entry.Tree}' is gone cannot be told - "
                + $"{why} - and a copy is removed only for a tree seen to be gone";

        var whys = new[]
        {
            $"'{unmounted}', which it was in, is not there either: a volume or a share it was on may not be mounted",
            $"'{otherSystems}' is no whole path on this machine, so it may be another system's spelling of a tree",
            $"'{forbidden}' cannot be looked at: Access to the path '{forbidden}' is denied",
        };
        var kept = entries[..3].Zip(whys, Untold).ToList();
        var inspector = new RecordingInspector(Answering);
        var lister = new HostCopyLister(harness.ContextLoader, inspector, new LocalHosts(harness, harness.FileSystem), disk, harness.Platform);
        var worktrees = await harness.WorktreeService.ListAsync(temp.Path, cancellationToken);
        var listing = await lister.ListAsync(temp.Path, worktrees, askHosts: true, cancellationToken);
        var report = WorktreeReports.List(worktrees, listing, json: false);

        Assert.Equal([("alpha", whys[0]), ("beta", whys[1]), ("gamma", whys[2])], listing.Untold.Select(tree => (tree.Name, tree.Why)));
        Assert.Equal(["o1--xa"], listing.Gone.Select(tree => tree.Name));
        Assert.Equal(
            [("alpha", CopyStanding.Untold), ("beta", CopyStanding.Untold), ("gamma", CopyStanding.Untold), ("o1--xa", CopyStanding.Gone)],
            listing.Hosts!.Single(host => host.Host == Pi).Copies.Select(copy => (copy.Found.Name, copy.Standing)));
        Assert.Equal(
            "no worktrees; 1 worktree(s) that are gone left copies on hosts, which 'dssharness clean --gone-copies' removes; 3 worktree(s) "
            + "with copies on hosts cannot be looked at here, so nothing here removes their copies; asked 2 host(s)",
            report.Message);
        Assert.Contains(
            $"alpha, the worktree at '{unseen}', which cannot be looked at here: {whys[0]}; nothing here removes or forgets its copies while that "
                + "is so, since it may still be there, using them",
            report.Details ?? [],
            StringComparer.Ordinal);

        var remover = new HostCopyRemover(inspector, new LocalHosts(harness, harness.FileSystem), Lock(harness), disk, harness.Platform);

        Assert.Equal(["ssh pi"], remover.HostsHoldingGone(context));

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal(
            [.. kept, $"ssh pi: would remove its copy at '{entries[3].Path}', of the worktree that was at '{agent}', {DiskSpace.Size(harness.FileSystem.DirectorySize(entries[3].Path))}"],
            measured.Lines);
        Assert.Equal(HarnessExit.Refused, measured.ExitCode);

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal([.. kept, $"ssh pi: removed its copy at '{entries[3].Path}', of the worktree that was at '{agent}'"], removed.Lines);
        Assert.Equal((LegVerdict.Failed, HarnessExit.Refused), (removed.Verdict, removed.ExitCode));
        Assert.Equal(entries[..3], record.All(context.Layout));
        Assert.All(entries[..3], entry => Assert.True(Directory.Exists(entry.Path), $"'{entry.Path}' was removed"));
        Assert.False(Directory.Exists(entries[3].Path));

        // A deletion of a worktree of the name leaves it too: it is another tree's, and may still be there.
        var deleting = await remover.RemoveAsync(context, "alpha", Tree(temp, "live", "alpha"), treeConfig: null, new RemovalRecords(), cancellationToken);

        Assert.Equal([kept[0]], deleting.Lines);
        Assert.Equal([CopyLeft.Untold], deleting.Unfinished);
        Assert.Empty(deleting.LeftFor);
        Assert.True(Directory.Exists(entries[0].Path));
        Assert.Equal(entries[..3], record.All(context.Layout));
    }

    /// <summary>
    /// The copies of gone trees a host keeps are removed by the tree this machine's record names, never by name: a gone
    /// tree's copy goes though a worktree here bears its name now - that worktree, not synced there, untouched - one of a
    /// tree still here stays, one the host no longer keeps is forgotten, and another host's are not asked about. Measured
    /// first, each is said with what removing it would do, and nothing is removed or forgotten. Every host the record names
    /// such a copy on is named, one no configuration here declares included, whose copy - which no clean could ever reach
    /// - is forgotten as deleting a worktree forgets it, left on the host and said.
    /// </summary>
    [Fact]
    public async Task TheCopiesOfGoneTrees_AreRemovedByTheirTree_NeverByTheirName()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo");
        var onMac = hosts.Combine("mac", "repo");

        // A live worktree of the name a gone tree's copy is kept under, never synced to the host.
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "alpha", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);

        var formerAlpha = GoneTree(temp, "alpha");
        var beta = Tree(temp, "elsewhere", "beta");
        var gamma = GoneTree(temp, "gamma");
        var delta = GoneTree(temp, "delta");

        foreach (var copy in new[] { onPi + ".worktree-alpha", onPi + ".worktree-beta", onMac + ".worktree-delta" })
        {
            await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(copy, "built.o"), "made by a build");
        }

        record.Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), onPi + ".worktree-alpha", formerAlpha));
        record.Claim(context.Layout, new HostCopyEntry("beta", Pi.ToString(), onPi + ".worktree-beta", beta));
        record.Claim(context.Layout, new HostCopyEntry("gamma", Pi.ToString(), onPi + ".worktree-gamma", gamma));
        record.Claim(context.Layout, new HostCopyEntry("delta", Mac.ToString(), onMac + ".worktree-delta", delta));

        // On a host no configuration here declares any more: the record still names it, and nothing can ask it.
        record.Claim(context.Layout, new HostCopyEntry("old", "ssh retired", "/srv/repo.worktree-old", GoneTree(temp, "old")));

        var inspector = new RecordingInspector(Answering);
        var remover = new HostCopyRemover(inspector, new LocalHosts(harness, harness.FileSystem), Lock(harness), harness.FileSystem, harness.Platform);
        var size = DiskSpace.Size(harness.FileSystem.DirectorySize(onPi + ".worktree-alpha"));

        Assert.Equal(["ssh pi", "ssh mac", "ssh retired"], remover.HostsHoldingGone(context));

        var measured = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: true, cancellationToken);

        Assert.Equal(HarnessExit.Success, measured.ExitCode);
        Assert.Equal(
            [
                $"ssh pi: would remove its copy at '{onPi}.worktree-alpha', of the worktree that was at '{formerAlpha}', {size}",
                $"ssh pi: would find nothing at '{onPi}.worktree-gamma' to remove, and forget it",
            ],
            measured.Lines);
        Assert.True(Directory.Exists(onPi + ".worktree-alpha"));
        Assert.Equal(5, record.All(context.Layout).Count);

        var removed = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly: false, cancellationToken);

        Assert.Equal(HarnessExit.Success, removed.ExitCode);
        Assert.Equal(
            [
                $"ssh pi: removed its copy at '{onPi}.worktree-alpha', of the worktree that was at '{formerAlpha}'",
                $"ssh pi: found nothing at '{onPi}.worktree-gamma' to remove",
            ],
            removed.Lines);
        Assert.False(Directory.Exists(onPi + ".worktree-alpha"));
        Assert.True(Directory.Exists(onPi + ".worktree-beta"));
        Assert.True(Directory.Exists(onMac + ".worktree-delta"));
        Assert.True(Directory.Exists(created.Path));
        Assert.Equal(["beta", "delta", "old"], record.All(context.Layout).Select(entry => entry.Worktree));
        Assert.DoesNotContain(Mac, inspector.Inspected);

        // A host nothing here declares cannot be asked, now or later: its copy is forgotten, and left on it for you.
        var retired = await remover.RemoveGoneAsync(context, "ssh retired", measureOnly: false, cancellationToken);

        Assert.Equal(
            ["ssh retired: no configuration here declares it any more, so nothing was asked to remove its copy at '/srv/repo.worktree-old', which stays "
                + "there for you to remove, and is no longer recorded"],
            retired.Lines);
        Assert.Equal(["ssh mac"], remover.HostsHoldingGone(context));
    }

    /// <summary>
    /// Listing without the hosts reads the record alone and asks no host; and a record that cannot be read is said, and
    /// refuses the listing of copies, rather than being read as one holding none - which would list every copy a host
    /// keeps as one nothing here made - while the worktrees are still listed.
    /// </summary>
    [Fact]
    public async Task TheListing_WithoutTheHosts_AsksNone_AndAnUnreadableRecordIsSaid()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var inspector = new RecordingInspector(Answering);
        var gone = GoneTree(temp, "feature");

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "alpha", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        Record(harness).Claim(layout, Entry("/home/pi/repo.worktree-feature", gone));

        var worktrees = await harness.WorktreeService.ListAsync(temp.Path, cancellationToken);
        var listing = await Lister(harness, inspector).ListAsync(temp.Path, worktrees, askHosts: false, cancellationToken);

        Assert.Null(listing.Hosts);
        Assert.Empty(inspector.Inspected);
        Assert.Equal([("feature", gone)], listing.Gone.Select(tree => (tree.Name, tree.Tree)));
        Assert.Equal(HarnessExit.Success, listing.ExitCode);

        File.WriteAllText(HostCopyRecord.PathOf(layout), "not json");

        var unreadable = await Lister(harness, inspector).ListAsync(temp.Path, worktrees, askHosts: true, cancellationToken);
        var report = WorktreeReports.List(worktrees, unreadable, json: false);

        Assert.Empty(inspector.Inspected);
        Assert.Equal(HarnessExit.Refused, report.ExitCode);
        Assert.StartsWith("1 worktree(s); the copies hosts keep of them cannot be listed: ", report.Message, StringComparison.Ordinal);
        Assert.Contains("Delete it to forget the copies it records", report.Message, StringComparison.Ordinal);
        Assert.Equal([worktrees[0].ToString()], report.Details);
    }

    /// <summary>
    /// Through the command line, list-worktree lists the copies a gone worktree left, with the deletion that deals with
    /// them, as lines and as one JSON document a program can read.
    /// </summary>
    [Fact]
    public async Task ListWorktree_ListsTheCopiesAGoneWorktreeLeft_AsLinesAndAsJson()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var gone = GoneTree(temp, "feature");
        Record(harness).Claim(layout, Entry("/home/pi/repo.worktree-feature", gone));

        var lines = await CliRunner.RunAsync(["list-worktree", "-C", temp.Path], cancellationToken);

        Assert.Equal(HarnessExit.Success, lines.ExitCode);
        Assert.Contains($"feature, gone from '{gone}': 'dssharness clean --gone-copies' removes the copies it left", lines.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("  ssh pi: /home/pi/repo.worktree-feature", lines.StandardOutput, StringComparison.Ordinal);

        var json = await CliRunner.RunAsync(["list-worktree", "--json", "-C", temp.Path], cancellationToken);

        Assert.Equal(HarnessExit.Success, json.ExitCode);

        using var document = JsonDocument.Parse(json.StandardOutput);
        var root = document.RootElement;
        var feature = Assert.Single(root.GetProperty("gone").EnumerateArray());

        Assert.Empty(root.GetProperty("worktrees").EnumerateArray());
        Assert.False(root.TryGetProperty("hosts", out _));
        Assert.Equal("feature", feature.GetProperty("name").GetString());
        Assert.Equal(gone, feature.GetProperty("tree").GetString());
        Assert.Equal("dssharness clean --gone-copies", feature.GetProperty("deletedBy").GetString());
        Assert.Equal("ssh pi", Assert.Single(feature.GetProperty("copies").EnumerateArray()).GetProperty("host").GetString());
    }

    /// <summary>
    /// Through the command line, --hosts asks every host the configuration declares, and a configuration declaring none
    /// is said to have had none asked, rather than listed as though every host kept nothing.
    /// </summary>
    [Fact]
    public async Task ListWorktree_WithHosts_SaysWhenNoHostIsDeclared()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await new HarnessFactory().InitializeHarnessAsync(temp.Path, cancellationToken, new HarnessConfig());

        var lines = await CliRunner.RunAsync(["list-worktree", "--hosts", "-C", temp.Path], cancellationToken);

        Assert.Equal(HarnessExit.Success, lines.ExitCode);
        Assert.Contains("no worktrees; no host is declared, so none was asked", lines.StandardOutput + lines.StandardError, StringComparison.Ordinal);

        var json = await CliRunner.RunAsync(["list-worktree", "--hosts", "--json", "-C", temp.Path], cancellationToken);

        using var document = JsonDocument.Parse(json.StandardOutput);
        Assert.Empty(document.RootElement.GetProperty("hosts").EnumerateArray());
    }

    /// <summary>
    /// A deletion whose first host's agent ends in a defect's code (70) says that host's copy stays, in the host's words, still
    /// recorded; the next host is still asked and its copy removed and forgotten; and the deletion says the worktree went and
    /// ends in the host's code. Red where a host's 70 is read as a defect of this process's own: it ended the deletion, and
    /// nothing said the worktree was deleted, or which copy went and which stays.
    /// </summary>
    [Fact]
    public async Task ADeletionAHostsAgentMeetsADefectIn_KeepsThatHostsCopy_AndTheNextHostsStillGoes()
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var record = Record(harness);
        var onPi = hosts.Combine("pi", "repo.worktree-feature");
        var onMac = hosts.Combine("mac", "repo.worktree-feature");
        await Local(harness).CreateRootAsync(onPi, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(onMac, CopyMark.Complete, cancellationToken);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "feature", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);
        record.Claim(layout, Entry(onPi, created.Path));
        record.Claim(layout, Entry(onMac, created.Path, Mac));

        var service = Service(
            harness,
            new RecordingInspector(Answering),
            transports: new OneHostsAgentMeetsADefect(Pi, new LocalHosts(harness, harness.FileSystem)));
        var deleted = await service.DeleteAsync(temp.Path, "feature", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.InternalError, deleted.Outcome.ExitCode);
        Assert.Equal(
            "Worktree 'feature' was deleted, and 1 of its copies on hosts are not yet dealt with: run 'dssharness delete-worktree feature' "
            + "once what keeps each is gone.",
            deleted.Outcome.Message);
        Assert.Equal(
            [
                created.Path,
                $"ssh pi: its copy at '{onPi}' stays, and is still recorded: {OneHostsAgentMeetsADefect.Said(Pi, SyncServe.RemoveWorkers).TrimEnd('.')}",
                $"ssh mac: removed its copy at '{onMac}'",
            ],
            deleted.Outcome.Details);
        Assert.Equal((false, true, false), (Directory.Exists(created.Path), Directory.Exists(onPi), Directory.Exists(onMac)));
        Assert.Equal([Entry(onPi, created.Path)], record.Of(layout, "feature"));
    }

    private static HostCopyEntry Entry(string path, string tree, HostId? host = null)
        => new("feature", (host ?? Pi).ToString(), path, tree);

    /// <summary>A directory standing for a worktree on this machine, made so that it exists.</summary>
    private static string Tree(TempDirectory temp, params string[] parts)
        => Directory.CreateDirectory(temp.Combine(["trees", .. parts])).FullName;

    /// <summary>
    /// Where a worktree on this machine was that is seen to be gone: nothing at it, in a directory that is there to look in.
    /// </summary>
    private static string GoneTree(TempDirectory temp, string name)
        => Path.Combine(Directory.CreateDirectory(temp.Combine("trees", "gone")).FullName, name);

    private static HostCopyRecord Record(HarnessFactory harness) => new(harness.FileSystem, harness.Platform.PathComparison);

    private static HostReport Answering(HostId host)
        => new() { Host = host, Os = "linux", Processor = "x86_64", Session = new HostSession(new HostConnection { Host = host }, "dssharness") };

    private static WorktreeService Service(HarnessFactory harness, ISet<HostId> answering, IFileSystem? hostDisk = null, IFileSystem? record = null, ICopyClaims? claims = null, IFileSystem? locks = null)
        => Service(
            harness,
            new RecordingInspector(host => answering.Contains(host)
                ? Answering(host)
                : new HostReport { Host = host, Reason = "the host could not be reached: ssh said ssh: connect to host 192.0.2.10 port 22: Connection timed out" }),
            hostDisk,
            record,
            claims,
            locks);

    private static WorktreeService Service(
        HarnessFactory harness,
        IHostInspector inspector,
        IFileSystem? hostDisk = null,
        IFileSystem? record = null,
        ICopyClaims? claims = null,
        IFileSystem? locks = null,
        RunLock? runLock = null,
        ISyncTransportFactory? transports = null)
        => new(
            harness.ContextLoader,
            harness.GitClient,
            new WaitsForHolds(harness.FileSystem),
            harness.PathBudget,
            harness.Platform,
            harness.Output,
            new HostCopyRemover(
                inspector,
                transports ?? new LocalHosts(harness, hostDisk ?? harness.FileSystem, claims),
                runLock ?? new RunLock(locks ?? harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord),
                record ?? harness.FileSystem,
                harness.Platform),
            harness.LocalTransport,
            harness.RunLock,
            harness.ProcessContext);

    /// <summary>Expects the deletion to end in <paramref name="exit"/>, showing what it said where it does not.</summary>
    private static void Ended(int exit, WorktreeOutcome deleted)
        => Assert.True(exit == deleted.Outcome.ExitCode, $"expected {exit}, and it ended {deleted.Outcome.ExitCode} ({deleted.Outcome.Cause}): {deleted.Outcome.Message}\n{string.Join('\n', deleted.Outcome.Details ?? [])}");

    /// <summary>
    /// This machine's disk, but that what another program holds of a worktree is let go of before the deletion is told of it. A deletion is refused, rightly, while a program holds a file of the
    /// worktree; these rows make a worktree and delete it at once, and what Windows opens of a file just written - its indexer, its scanner - would refuse one before any host is asked. No row here holds a
    /// file of a worktree itself.
    /// </summary>
    private sealed class WaitsForHolds(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        {
            var told = string.Empty;

            while (base.FindHeld(path, cancellationToken) is { Count: > 0 } held)
            {
                var waits = $"waits for {string.Join(", ", held.Select(entry => $"'{entry.Path}'"))} to be let go of, which another program holds: {held[0].Reason}";

                if (waits != told)
                {
                    TestContext.Current.SendDiagnosticMessage(told = waits);
                    TestContext.Current.TestOutputHelper?.WriteLine(waits);
                }

                if (cancellationToken.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(20)))
                {
                    throw new OperationCanceledException($"The row was stopped as it {waits}", cancellationToken);
                }
            }

            return [];
        }
    }

    private static RunLock Lock(HarnessFactory harness) => new(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

    /// <summary>
    /// A listing whose record of host copies cannot be read says why in place of every copy and ends in the code its reading
    /// gave: refused (13) where the record does not read as this build writes it, and a file failure the harness met (16)
    /// where the disk would not give it - never coded again as a refusal.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AListingWhoseRecordCannotBeRead_EndsInTheCodeItsReadingGave(bool held)
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var layout = await LayoutAsync(harness, temp);
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = HostCopyRecord.PathOf(layout);

        Assert.Null(Record(harness).Claim(layout, Entry("/home/dev/repo.worktree-feature", Tree(temp, "feature"))));

        if (!held)
        {
            File.WriteAllText(path, "not json");
        }

        IFileSystem files = held ? new Held(harness.FileSystem, path) : harness.FileSystem;
        var lister = new HostCopyLister(harness.ContextLoader, new RecordingInspector(Answering), new LocalHosts(harness, harness.FileSystem), files, harness.Platform);
        var worktrees = await harness.WorktreeService.ListAsync(temp.Path, cancellationToken);
        var listing = await lister.ListAsync(temp.Path, worktrees, askHosts: true, cancellationToken);
        var report = WorktreeReports.List(worktrees, listing, json: false);

        Assert.Equal((held ? HarnessExit.FileFailed : HarnessExit.Refused, held ? HarnessExit.FileFailed : HarnessExit.Refused), (listing.ExitCode, report.ExitCode));
        Assert.Contains(held ? Held.Why : "Delete it to forget the copies it records", listing.Unreadable!.Message, StringComparison.Ordinal);
        Assert.Null(listing.Hosts);
    }

    private static HostCopyLister Lister(HarnessFactory harness, IHostInspector inspector)
        => new(harness.ContextLoader, inspector, new LocalHosts(harness, harness.FileSystem), harness.FileSystem, harness.Platform);

    private static SyncService Sync(HarnessFactory harness)
        => new(
            harness.ContextLoader,
            new ManifestBuilder(harness.FileSystem, harness.Platform),
            Local(harness),
            Substitute.For<ISyncTransportFactory>(),
            new LegsService(harness.ContextLoader, Substitute.For<IHostInspector>(), new KnownTrees(), harness.Platform, harness.Output, harness.FileSystem),
            harness.GitClient,
            harness.FileSystem,
            harness.Platform,
            harness.Identity,
            harness.Output,
            new TestIsolation(),
            new WindowsDouble(),
            harness.RunLock,
            new TreeMachines(harness.Platform, harness.FileSystem, new SyncKit.WindowsHostSaying(new WindowsHostTold(harness.Platform.MachineId.Id, null, null)), new SyncKit.WslSaying(), WindowsDouble.Disks()));

    private static RemoteSyncTransport Remote(IHostCommandRunner commands)
        => new(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            commands,
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

    /// <summary>
    /// Writes the ssh item <paramref name="item"/> of the tree at <paramref name="temp"/> as a person keeps one - its settings,
    /// its key and the host keys it accepts - each made private through the file system's own call: where the system keeps
    /// permissions, a key other users can read, or host keys or settings they can change, leave the item unread, and with it
    /// where the host keeps its copies - as a temporary directory that lets other users in, a Windows arm64 runner's, leaves
    /// what is written in it, and as Linux and macOS leave a written file readable by others.
    /// </summary>
    /// <param name="temp">The repository.</param>
    /// <param name="harness">The harness whose file system makes each file private.</param>
    /// <param name="item">The item's name.</param>
    /// <param name="environment">What its .env holds.</param>
    private static void WriteSshItem(TempDirectory temp, HarnessFactory harness, string item, string environment)
    {
        foreach (var (file, text) in new[] { (".env", environment), (".key", "not a real key\n"), ("known_hosts", $"{item}.invalid ssh-ed25519 AAAA\n") })
        {
            temp.WriteFile(Path.Combine(".harness-config", "sshItems", item, file), text);
            harness.FileSystem.ProtectSecretFile(temp.Combine(".harness-config", "sshItems", item, file));
        }
    }

    /// <summary>
    /// A repository whose worktrees fit this machine's path budget however deep its temporary directory is, and which
    /// declares the hosts its tests keep copies on.
    /// </summary>
    /// <param name="temp">The repository.</param>
    /// <param name="keptUnder">
    /// Where the hosts keep their copies on this machine's disk, for a test that asks the hosts what they keep; left
    /// out, each keeps them where a real host would.
    /// </param>
    private static async Task<HarnessFactory> PrepareAsync(TempDirectory temp, string? keptUnder = null)
    {
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(
            temp.Path,
            TestContext.Current.CancellationToken,
            new HarnessConfig
            {
                Worktrees = new WorktreeSettings { Root = ".wt", PathBudgetReserve = 5, PathBudgetMargin = 2 },
                SshItems = { "pi", "mac" },
                Hosts = new HostsConfig
                {
                    Ssh =
                    {
                        ["pi"] = new SshHostConfig { RepositoryPath = keptUnder is null ? "/home/pi/repo" : Path.Combine(keptUnder, "pi", "repo") },
                        ["mac"] = new SshHostConfig { RepositoryPath = keptUnder is null ? "/Users/dev/repo" : Path.Combine(keptUnder, "mac", "repo") },
                    },
                },
            });
        return harness;
    }

    private static async Task<HarnessLayout> LayoutAsync(HarnessFactory harness, TempDirectory temp)
        => (await harness.ContextLoader.LoadAsync(temp.Path, TestContext.Current.CancellationToken)).Layout;

    /// <summary>
    /// A sweep another machine sent here works in a copy of its own kept in the tree's .legs, its workers in that copy: a
    /// removal of the tree's workers meets them as the tree's own - a free one removed, one a live sweep claims left, which
    /// keeps the tree - and so it does those of a copy there no sync made, each told by its own marker.
    /// </summary>
    [Fact]
    public async Task TheWorkersOfACopyKeptInTheTreesLegs_AreRemovedAsTheTreesOwn()
    {
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var tree = hosts.Combine("repo");
        var copy = HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "357e24c");
        var somebodys = HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, "1234567");
        var free = Worker(copy, "357e24cw-1");
        var held = Worker(copy, "357e24cw-2");
        var inSomebodys = Worker(somebodys, "1234567w-1");

        await Local(harness).CreateRootAsync(tree, CopyMark.Complete, cancellationToken);
        await Local(harness).CreateRootAsync(copy, CopyMark.Complete, cancellationToken);

        foreach (var made in new[] { free, held, inSomebodys })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(made, "main.c"), "int main;");
        }

        var claims = new Claims { Held = { [held] = "run 20261007-101500-abcd, process 4242 on this machine" } };
        var removed = await Local(harness, claims: claims).RemoveWorkersAsync(tree, cancellationToken: cancellationToken);

        Assert.Equal([inSomebodys, free], removed.Removed.Select(worker => worker.Path));
        Assert.Equal(held, removed.Kept?.Path);
        Assert.Equal(LegVerdict.RefusedLocked, removed.Verdict);
        Assert.False(Directory.Exists(free));
        Assert.False(Directory.Exists(inSomebodys));
        Assert.True(Directory.Exists(held));
        Assert.True(Directory.Exists(somebodys));
    }

    /// <summary>
    /// A worker a live sweep holds in a leg copy whose own marker cannot be read - one that does not read, or one the disk
    /// would not give - keeps the host's copy of a gone tree as one in any other leg copy does: refused-locked, naming the
    /// worker and the sweep, the copy still recorded and every file there, in the removal as in its dry run; and nothing of
    /// the leg copy is weighed to find it. Red where only the workers of a leg copy whose marker says a sync made it are
    /// asked about: the copy goes whole, the sweep's worker from under it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWorkerALiveSweepHolds_InALegCopyWhoseMarkerCannotBeRead_KeepsTheHostsCopy(bool denied)
    {
        using var temp = new TempDirectory();
        using var hosts = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, hosts.Path);
        var repository = hosts.Combine("pi", "repo");
        WriteSshItem(temp, harness, "pi", $"ADDRESS=pi.invalid\nUSER=dev\nREPOSITORY_PATH={repository}\n");
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var copy = repository + ".worktree-alpha";
        var leg = HarnessLayout.InSlot(copy, HarnessLayout.LegsDirectoryName, "357e24c");
        var worker = Worker(leg, "357e24cw-1");
        var marker = HarnessLayout.SyncedCopyMarkerIn(leg);

        foreach (var made in new[] { copy, leg, worker })
        {
            await Local(harness).CreateRootAsync(made, CopyMark.Complete, cancellationToken);
        }

        File.WriteAllText(Path.Combine(worker, "main.c"), "int main;");

        if (!denied)
        {
            File.WriteAllText(marker, "{}");
        }

        var weighed = new Weighs(denied ? new DeniesReading(harness.FileSystem, marker) : harness.FileSystem);
        var claims = new Claims { Held = { [worker] = "run 20261007-101500-abcd, process 4242 on this machine" } };
        Record(harness).Claim(context.Layout, new HostCopyEntry("alpha", Pi.ToString(), copy, GoneTree(temp, "alpha")));

        var remover = new HostCopyRemover(
            new RecordingInspector(Answering), new LocalHosts(harness, weighed, claims), Lock(harness), harness.FileSystem, harness.Platform);

        foreach (var measureOnly in new[] { true, false })
        {
            var removal = await remover.RemoveGoneAsync(context, Pi.ToString(), measureOnly, cancellationToken);

            Assert.Equal([new CopyLeft(LegVerdict.RefusedLocked, HarnessExit.Refused)], removal.Unfinished);
            Assert.Contains(worker, Assert.Single(removal.Lines), StringComparison.Ordinal);
            Assert.Contains("run 20261007-101500-abcd", Assert.Single(removal.Lines), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(leg, weighed.Weighed);
        Assert.True(File.Exists(Path.Combine(worker, "main.c")));
        Assert.Single(Record(harness).All(context.Layout));
    }

    /// <summary>Where the mutation worker kept under <paramref name="name"/> in <paramref name="tree"/> is.</summary>
    private static string Worker(string tree, string name) => HarnessLayout.InSlot(tree, HarnessLayout.MutationsDirectoryName, name);

    private static LocalSyncTransport Local(HarnessFactory harness, IFileSystem? disk = null, ICopyClaims? claims = null)
        => new(disk ?? harness.FileSystem, new ManifestBuilder(harness.FileSystem, harness.Platform), harness.GitClient, harness.Platform, harness.Windows, claims ?? new Claims(), Lock(harness));

    /// <summary>The real file system, except that the file at <paramref name="denied"/> cannot be opened to read, as one this user may not read.</summary>
    private sealed class DeniesReading(IFileSystem inner, string denied) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(denied), StringComparison.Ordinal)
                ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.")
                : base.OpenRead(path);
    }

    /// <summary>
    /// The real file system, except that the file at <paramref name="denied"/> is read <paramref name="allowed"/> times and
    /// then cannot be opened to read, as one this user may no longer read.
    /// </summary>
    private sealed class DeniesReadingAfter(IFileSystem inner, string denied, int allowed) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the file was given.</summary>
        public int Given { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(denied), StringComparison.Ordinal))
            {
                return base.OpenRead(path);
            }

            return Given < allowed
                ? Opened(base.OpenRead(path))
                : throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }

        private Stream Opened(Stream stream)
        {
            Given++;
            return stream;
        }
    }

    /// <summary>
    /// The real file system, except that the directory <paramref name="closed"/> may be neither listed nor entered, as one
    /// another user keeps to itself: what is below it is answered as not there by every look that cannot raise, as the
    /// system answers one, and raised by every other.
    /// </summary>
    private sealed class ClosedTo(IFileSystem inner, string closed) : PassThroughFileSystem(inner)
    {
        /// <summary>What the system says of <paramref name="path"/>, below the directory closed.</summary>
        public static string Why(string path) => $"Access to the path '{path}' is denied.";

        public override bool FileExists(string path) => !Below(path) && base.FileExists(path);

        public override bool DirectoryExists(string path) => !Below(path) && base.DirectoryExists(path);

        public override PathKind KindOf(string path) => base.KindOf(Entered(path));

        public override PathKind KindOf(string path, bool linkKind) => base.KindOf(Entered(path), linkKind);

        public override IEnumerable<string> EnumerateDirectories(string path) => base.EnumerateDirectories(Listed(path));

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => base.EnumerateFiles(Listed(path), recursive);

        public override Stream OpenRead(string path) => base.OpenRead(Entered(path));

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => base.Hold(anchor, Entered(directory), make, asked);

        private bool Below(string path) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(closed) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

        private string Entered(string path) => Below(path) ? throw new UnauthorizedAccessException(Why(path)) : path;

        private string Listed(string path)
            => Below(path) || string.Equals(Path.GetFullPath(path), Path.GetFullPath(closed), StringComparison.Ordinal)
                ? throw new UnauthorizedAccessException(Why(path))
                : path;
    }

    /// <summary>The real file system, except that what is at <paramref name="denied"/> cannot be asked, as a directory this user may not look in.</summary>
    private sealed class UnlookableAt(IFileSystem inner, string denied) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(denied), StringComparison.Ordinal)
                ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.")
                : base.KindOf(path);
    }

    /// <summary>Every host's copies kept on this machine's disk, reached as the host they stand for.</summary>
    private sealed class LocalHosts(HarnessFactory harness, IFileSystem disk, ICopyClaims? claims = null, Action? onceWorkersWent = null) : ISyncTransportFactory
    {
        public ISyncTransport For(HostReport host) => new RecordingTransport(Local(harness, disk, claims), reports: host.Host) { OnceWorkersWent = onceWorkersWent };
    }

    /// <summary>
    /// The claims on copies a test says stand, and those forgotten, in the order they were - each asked about by the
    /// copy's full path on this machine, as a sweep's claims are kept: a path spelt any other way names another file.
    /// </summary>
    private sealed class Claims : ICopyClaims
    {
        public Dictionary<string, string> Held { get; } = new(StringComparer.Ordinal);

        public List<string> Forgotten { get; } = [];

        /// <summary>What happens as a copy is asked about, where a test says: between its listing and its removal.</summary>
        public Action<string>? Asked { get; init; }

        public WorkerLeft? Keeping(HostCopyFound copy)
        {
            Asked?.Invoke(copy.Path);

            return WorkerLeft.Keeping(copy, () => Held.GetValueOrDefault(Path.GetFullPath(copy.Path)) is { } said ? new CopyHolder(said, Claim: null) : null);
        }

        public void Forget(string copy) => Forgotten.Add(Path.GetFullPath(copy));

        public bool Names(string name) => MutationWorkers.Named(name) is not null;

        public KeptCopy Copy => KeptCopy.Worker;

        public string SaidHeld(string holder) => MutationWorkers.SaidHeld(holder);
    }

    /// <summary>
    /// The claims of another family of copies kept in a slot of a tree - each named by a number alone, said to be a leg copy, and
    /// held by a run - so what the one removal takes from the family it is given is told from what it takes for workers.
    /// </summary>
    private sealed class SpareClaims : ICopyClaims
    {
        public Dictionary<string, string> Held { get; } = new(StringComparer.Ordinal);

        public List<string> Forgotten { get; } = [];

        /// <summary>The copies whether a run holds cannot be told, each with the refusal asking it meets.</summary>
        public Dictionary<string, HarnessException> Untellable { get; } = new(StringComparer.Ordinal);

        public WorkerLeft? Keeping(HostCopyFound copy)
            => WorkerLeft.Keeping(copy, () => Untellable.GetValueOrDefault(Path.GetFullPath(copy.Path)) is { } refusal ? throw refusal
                : Held.GetValueOrDefault(Path.GetFullPath(copy.Path)) is { } said ? new CopyHolder(said, Claim: null)
                : null);

        public void Forget(string copy) => Forgotten.Add(Path.GetFullPath(copy));

        public bool Names(string name) => name.Length > 0 && name.All(char.IsAsciiDigit);

        public KeptCopy Copy => KeptCopy.Leg;

        public string SaidHeld(string holder) => $"a run still running holds it: {holder}";
    }

    /// <summary>
    /// What became of a tree's workers is one verdict, read by every command that removes them: refused-locked where a
    /// sweep still running holds one; where one was left not removed, the verdict of the code it was left with
    /// (Verdicts.OfACopyLeft) - file-failed for a file the harness met (16), failed for a refusal (13) or a program it ran
    /// (20), stopped for a stop part way (130); stopped where the removal was stopped; and the most fundamental of them
    /// where several hold - with the worker that keeps the tree the first of that kind with the highest code, and none
    /// where only somebody's directories were left, or the removal was stopped with none kept. Red where a worker left is
    /// one verdict whatever left it so.
    /// </summary>
    [Theory]
    [InlineData("", false, "passed", null)]
    [InlineData("somebodys", false, "passed", null)]
    [InlineData("held", false, "refused-locked", "w0")]
    [InlineData("16", false, "file-failed", "w0")]
    [InlineData("13", false, "failed", "w0")]
    [InlineData("20", false, "failed", "w0")]
    [InlineData("130", false, "stopped", "w0")]
    [InlineData("", true, "stopped", null)]
    [InlineData("somebodys", true, "stopped", null)]
    [InlineData("16,held,held", false, "file-failed", "w0")]
    [InlineData("13,held,held", false, "refused-locked", "w1")]
    [InlineData("13,20,16", false, "file-failed", "w2")]
    [InlineData("somebodys,16,16", true, "file-failed", "w1")]
    [InlineData("somebodys,13,20", true, "failed", "w2")]
    [InlineData("held", true, "refused-locked", "w0")]
    public void WhatBecameOfATreesWorkers_IsOneVerdict_NamingTheWorkerThatKeepsTheTree(string left, bool interrupted, string verdict, string? kept)
    {
        var workers = new WorkersRemoval(
            [],
            [.. left.Split(',', StringSplitOptions.RemoveEmptyEntries).Select((kind, index) => new WorkerLeft(
                $"w{index}",
                kind,
                kind switch { "held" => WorkerLeftAs.Held, "somebodys" => WorkerLeftAs.Somebodys, _ => WorkerLeftAs.NotRemoved },
                Code: int.TryParse(kind, out var code) ? code : null))])
        {
            Interrupted = interrupted,
        };

        Assert.Equal(verdict, Verdicts.Display(workers.Verdict));
        Assert.Equal(kept, workers.Kept?.Path);
    }

    /// <summary>
    /// A removal a place that could not be told ended is weighed as the refusal it is, beside what it left, by the one ranking
    /// of both: failed in 13 where nothing left ranks before it, no worker named as what kept the tree; one held, or left for
    /// a file failure, still ranks first; and the copy the workers were kept in stays for it. Red where such a removal reads
    /// as passed, so whoever forgets to ask for the place removes the tree.
    /// </summary>
    [Theory]
    [InlineData("", false, LegVerdict.Failed, HarnessExit.Refused, null)]
    [InlineData("", true, LegVerdict.Failed, HarnessExit.Refused, null)]
    [InlineData("somebodys", false, LegVerdict.Failed, HarnessExit.Refused, null)]
    [InlineData("held", false, LegVerdict.RefusedLocked, HarnessExit.Refused, "w0")]
    [InlineData("16", false, LegVerdict.FileFailed, HarnessExit.FileFailed, "w0")]
    public void ARemovalAPlaceEnded_IsWeighedAsTheRefusalItIs_BesideWhatItLeft(string left, bool interrupted, LegVerdict verdict, int code, string? kept)
    {
        var workers = new WorkersRemoval(
            [new WorkerRemoved("w1", 42)],
            left switch
            {
                "" => [],
                "held" => [new WorkerLeft("w0", "held", WorkerLeftAs.Held)],
                "somebodys" => [new WorkerLeft("w0", "yours", WorkerLeftAs.Somebodys)],
                _ => [new WorkerLeft("w0", "the disk would not let go", WorkerLeftAs.NotRemoved, Code: HarnessExit.FileFailed)],
            })
        {
            Interrupted = interrupted,
            Untold = new UntoldPlace("w2", "/data", UntoldPast.Why),
        };

        Assert.Equal((verdict, (int?)code, kept), (workers.Verdict, workers.ExitCode, workers.Kept?.Path));
        Assert.Equal((verdict, code), CopyLeft.KeptBy(workers) is { } keeps ? (keeps.Verdict, keeps.ExitCode) : default);
    }

    /// <summary>A disk that keeps which directories were weighed, which were listed, and which files were opened to read.</summary>
    private sealed class Weighs(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Weighed { get; } = [];

        public List<string> Listed { get; } = [];

        public List<string> Given { get; } = [];

        public override IEnumerable<string> EnumerateDirectories(string path)
        {
            Listed.Add(path);
            return base.EnumerateDirectories(path);
        }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
        {
            Listed.Add(path);
            return base.EnumerateFiles(path, recursive);
        }

        public override Stream OpenRead(string path)
        {
            Given.Add(path);
            return base.OpenRead(path);
        }

        public override long DirectorySize(string path)
        {
            Weighed.Add(path);
            return base.DirectorySize(path);
        }
    }

    /// <summary>
    /// A disk on which a directory of one name is held open, so it cannot be deleted - or, where
    /// <paramref name="denied"/>, is not this user's to delete, which is raised as no kind of the other - whichever way its
    /// removal is asked: by its path, or by its name through the directory held that it is in, as a copy and a worker are
    /// removed, so the system refuses it.
    /// </summary>
    internal sealed class HoldsOpen(IFileSystem inner, string held, bool denied = false) : PassThroughFileSystem(inner)
    {
        public override void DeleteDirectory(string path)
        {
            if (string.Equals(Path.GetFileName(path), held, StringComparison.Ordinal))
            {
                throw Refusal(path);
            }

            base.DeleteDirectory(path);
        }

        /// <summary>
        /// Held through this system's way of acting on held directories, the removal of the entry held open refused there as
        /// it is by its path: the way a whole copy is removed, through the directories it holds.
        /// </summary>
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => HeldDirectory.Hold(new Refusing(this), anchor, directory, make, asked);

        private bool Holds(string name) => string.Equals(name, held, StringComparison.Ordinal);

        private Exception Refusal(string path)
        {
            var why = $"The process cannot access '{path}' because it is being used by another process.";

            return denied ? new UnauthorizedAccessException(why) : new IOException(why);
        }

        private sealed class Refusing(HoldsOpen disk) : PassThroughNative
        {
            public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
            {
                if (disk.Holds(name))
                {
                    throw disk.Refusal(path);
                }

                base.Remove(parent, name, directory, path);
            }
        }
    }

    /// <summary>A disk on which the record of host copies can be read, and not written: a full disk, say.</summary>
    private sealed class WritesNoRecord(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(Path.GetFileName(path), HostCopyRecord.FileName, StringComparison.Ordinal))
            {
                throw new IOException("There is not enough space on the disk.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }
}
