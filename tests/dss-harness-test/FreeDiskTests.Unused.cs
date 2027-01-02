using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>What variants no leg names any more left in copies of the tool's goes by itself, here and on hosts; what a leg names, what stands in a person's tree, and what is of doubt, stays.</summary>
public sealed partial class FreeDiskTests
{
    /// <summary>
    /// A build of a variant no leg names, in a tree of a person's, is told and left: a file of theirs in it, older than the build, stands, and its line says what it holds and how it is removed. One a leg names is not
    /// told, nor is a folder no build of the tool recorded. Red where the directory goes whole, the person's file with it.
    /// </summary>
    [Fact]
    public async Task ABuildOfAVariantNoLegNames_InAPersonsTree_IsTold_AndLeftWithTheirFileInIt()
    {
        using var scene = await Scene.MadeAsync(kept: null);
        var (unnamed, named) = (scene.OldBuild(), scene.OldBuild());
        var other = scene.OldFolder("build/of-somebody");
        var mine = Path.Combine(unnamed, "notes.txt");
        File.WriteAllText(mine, "mine\n");
        File.SetLastWriteTimeUtc(mine, Old.AddDays(-30));
        scene.Names(named);

        var left = Assert.Single(await scene.TakenAsync());

        Assert.Equal((unnamed, false), (left.Item.Path, left.Gone));
        Assert.Equal("no leg names its variant any more, and a file of yours may lie in it: it goes only where you choose it in 'dssharness free-disk'", left.Why);
        Assert.Equal("1 build(s) no leg uses any more, not counted; 'dssharness free-disk' shows them", Assert.Single(LeftoversTaken.Lines([left])));
        Assert.Equal("mine\n", File.ReadAllText(mine));
        Assert.All([unnamed, named, other], place => Assert.True(Directory.Exists(place)));
        Assert.False(File.Exists(ReclaimedBuildNote.PathOf(unnamed)));
    }

    /// <summary>
    /// Nobody looks at what goes by itself, so a build, and a leg's copy, that holds a repository with work found nowhere else stays, said
    /// with why; one that only fetched it goes, though what it fetched is a tag's commit no branch of the remote names, one asked for by its hash, or one
    /// the remote's branch left since. Once a commit was made in it, whose a tag
    /// is, is told by nothing: the tag's commit is counted with it, where a log is left that tells of it. Red where a commit only the reflog names is passed over, or one a checkout came to is taken for fetched;
    /// and where one the person whose git this is committed is, though every log reads as a fetch's does.
    /// </summary>
    /// <param name="holds">What the fetched repository holds.</param>
    /// <param name="copy">Whether the build is in a leg's copy of the tree.</param>
    /// <param name="why">What is said of it; null where it goes.</param>
    [Theory]
    [InlineData("nothing", false, null)]
    [InlineData("nothing", true, null)]
    [InlineData("a tag's commit alone", false, null)]
    [InlineData("an edit", false, "which holds 1 changed file not committed")]
    [InlineData("an edit", true, "which holds 1 changed file not committed")]
    [InlineData("a commit", false, "which holds 2 commits on no remote")]
    [InlineData("a commit over a tag's", false, "which holds 2 commits on no remote")]
    [InlineData("a commit made on no branch, left again", false, "which holds 1 commit on no remote")]
    [InlineData("a branch's commit made in a worktree that is gone", false, "which holds 2 commits on no remote")]
    [InlineData("such a commit, its branch gone too", false, "which holds 1 commit on no remote")]
    [InlineData("such a commit, a branch made of it after", false, "which holds 1 commit on no remote")]
    [InlineData("the person's own commit, checked out by its hash alone", false, "which holds 1 commit on no remote")]
    [InlineData("the person's own commit, tagged alone", false, "which holds 1 commit on no remote")]
    [InlineData("a commit asked for by its hash", false, null)]
    [InlineData("what the remote's branch was before it was moved", false, null)]
    public async Task ABuildWithWorkInARepositoryItFetched_StaysByItself(string holds, bool copy, string? why)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        using var sources = new TempDirectory();
        var named = scene.OldBuild();
        var variant = Path.GetFileName(scene.OldBuild());
        scene.Names(named);
        var build = Path.Combine(scene.Root, VariantKey.BuildRootName, variant);
        var place = build;

        if (copy)
        {
            place = Path.Combine(scene.Root, HarnessLayout.LegsDirectoryName, VariantKey.CopyKeyOf(variant));
            Directory.CreateDirectory(Path.Combine(place, HarnessLayout.DirectoryName));
            File.WriteAllText(HarnessLayout.SyncedCopyMarkerIn(place), """{"CreatedUtc":"2026-08-01T12:00:00Z","CreatedBy":"builder","Adopted":false,"Completed":true}""");
            Directory.CreateDirectory(Path.Combine(place, VariantKey.BuildRootName));
            Directory.Move(build, Path.Combine(place, VariantKey.BuildRootName, "of-the-leg"));
            build = Path.Combine(place, VariantKey.BuildRootName, "of-the-leg");
        }

        var source = sources.Combine("lib");
        await GitAsync(sources.Path, "init", "-q", source);
        File.WriteAllText(Path.Combine(source, "lib.txt"), "lib\n");
        await GitAsync(source, "add", "-A");
        await GitAsync(source, "commit", "-q", "-m", "lib");
        await GitAsync(source, "checkout", "-q", "--detach");
        await GitAsync(source, "commit", "-q", "--allow-empty", "-m", "released");
        await GitAsync(source, "tag", "v1");
        await GitAsync(source, "checkout", "-q", "-");

        var fetched = Path.Combine(build, "_deps", "lib-src");
        await GitAsync(sources.Path, "clone", "-q", source, fetched);

        // Whose git this is: another than whoever made what is fetched.
        await GitAsync(fetched, "config", "user.name", "P");
        await GitAsync(fetched, "config", "user.email", "P@example.invalid");

        if (holds.Contains("tag's", StringComparison.Ordinal))
        {
            await GitAsync(fetched, "checkout", "-q", "v1");
        }

        if (holds.EndsWith("left again", StringComparison.Ordinal))
        {
            await GitAsync(fetched, "checkout", "-q", "--detach");
        }

        if (holds is "a commit" or "a commit over a tag's" or "a commit made on no branch, left again")
        {
            await GitAsync(fetched, "commit", "-q", "--allow-empty", "-m", "here alone");
        }

        if (holds.EndsWith("left again", StringComparison.Ordinal))
        {
            await GitAsync(fetched, "checkout", "-q", "-");
            await GitAsync(fetched, "tag", "-d", "v1");
        }

        if (holds.Contains("worktree", StringComparison.Ordinal) || holds.StartsWith("such a commit", StringComparison.Ordinal))
        {
            var (aside, onABranch) = (sources.Combine("aside"), !holds.EndsWith("after", StringComparison.Ordinal));
            await GitAsync(fetched, ["worktree", "add", "-q", .. onABranch ? ["-b", "fix"] : new[] { "--detach" }, aside]);
            await GitAsync(aside, "commit", "-q", "--allow-empty", "-m", "made aside");

            if (!onABranch)
            {
                await GitAsync(aside, "branch", "fix");
            }

            await GitAsync(fetched, "worktree", "remove", aside);
            await GitAsync(fetched, "checkout", "-q", "fix");

            if (holds.EndsWith("gone too", StringComparison.Ordinal))
            {
                await GitAsync(fetched, "checkout", "-q", "-");
                await GitAsync(fetched, "branch", "-q", "-D", "fix");
            }
        }

        if (holds.StartsWith("the person's own commit", StringComparison.Ordinal))
        {
            var aside = sources.Combine("aside");
            await GitAsync(fetched, "worktree", "add", "-q", "--detach", aside);
            await GitAsync(aside, "-c", "user.email=p@example.invalid", "commit", "-q", "--allow-empty", "-m", "made aside");
            var hash = await GitAsync(aside, "rev-parse", "HEAD");
            await GitAsync(fetched, holds.EndsWith("tagged alone", StringComparison.Ordinal) ? ["tag", "mine", hash] : ["checkout", "-q", hash]);
            await GitAsync(fetched, "worktree", "remove", aside);
        }

        if (holds == "a commit asked for by its hash")
        {
            await GitAsync(source, "config", "uploadpack.allowAnySHA1InWant", "true");
            await GitAsync(source, "checkout", "-q", "--detach");
            await GitAsync(source, "commit", "-q", "--allow-empty", "-m", "on no branch");
            var hash = await GitAsync(source, "rev-parse", "HEAD");
            await GitAsync(fetched, "fetch", "-q", "origin", hash);
            await GitAsync(fetched, "checkout", "-q", hash);
        }

        if (holds == "what the remote's branch was before it was moved")
        {
            await GitAsync(source, "commit", "-q", "--amend", "-m", "lib again");
            await GitAsync(fetched, "fetch", "-q");
        }

        if (holds == "an edit")
        {
            File.AppendAllText(Path.Combine(fetched, "lib.txt"), "mine\n");
        }

        foreach (var file in Directory.EnumerateFiles(place, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.SetLastWriteTimeUtc(file, Old);
        }

        Directory.SetLastWriteTimeUtc(place, Old);

        var taken = Assert.Single(await scene.TakenAsync());

        // In the tree itself a build is left whatever it holds.
        Assert.Equal((place, why is null && copy), (taken.Item.Path, taken.Gone));
        Assert.Equal(why is not null || !copy, Directory.Exists(fetched));

        if (why is not null && copy)
        {
            Assert.Contains($"it holds the repository '{Path.GetRelativePath(place, fetched)}', {why}", taken.Why, StringComparison.Ordinal);
        }
        else if (!copy)
        {
            Assert.Equal(UnusedVariants.InAPersonsTree, taken.Why);
        }
    }

    /// <summary>A build in an agent's tree is not even told, whatever variant it is of: its run may be gone on with, and it goes with the agent. One in a person's worktree is told and left.</summary>
    [Fact]
    public async Task ABuildInAnAgentsTree_IsNotTold_AndOneInAPersonsWorktreeIsLeft()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var named = scene.OldBuild();
        scene.Names(named);
        await scene.CommitAsync();
        var context = await scene.Harness.ContextLoader.LoadAsync(scene.Root, Token);
        var worktrees = context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);
        var trees = new[] { Path.Combine(worktrees, "of-a-person"), Path.Combine(worktrees, "r1", "agent") };

        foreach (var tree in trees)
        {
            Assert.True((await scene.GitAsync("worktree", "add", "-q", "--detach", tree)).Succeeded);
            var build = Directory.CreateDirectory(Path.Combine(tree, VariantKey.BuildRootName, $"{Variant}7")).FullName;
            File.WriteAllText(Path.Combine(build, BuildRecord.FileName), $"clean\n{Variant}7\n");
            File.SetLastWriteTimeUtc(Path.Combine(build, BuildRecord.FileName), Old);
        }

        var taken = Assert.Single(await scene.Unused.TakeHereAsync(context, [.. trees.Select(tree => new RepositoryTree(tree, "a tree"))], Token));

        Assert.Equal((Path.Combine(trees[0], VariantKey.BuildRootName, $"{Variant}7"), false), (taken.Item.Path, taken.Gone));
        Assert.Equal([true, true], trees.Select(tree => Directory.Exists(Path.Combine(tree, VariantKey.BuildRootName, $"{Variant}7"))));
    }

    /// <summary>One built within a day is not told: the settings may be of a branch the person leaves again. In a copy a sync made it stays, said.</summary>
    [Fact]
    public async Task ABuildUsedWithinADay_Stays_ThoughNoLegNamesIt()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var (late, named) = (scene.OldBuild(), scene.OldBuild());
        scene.Names(named);
        File.SetLastWriteTimeUtc(Path.Combine(late, BuildRecord.FileName), scene.Clock.GetUtcNow().UtcDateTime.AddHours(-23));

        Assert.Empty(await scene.TakenAsync());

        scene.MadeByASync(adopted: false);
        var taken = Assert.Single(await scene.Unused.TakeAskedAsync([new UnusedInCopy(scene.Root, [Path.GetFileName(late)])], Token));

        Assert.Equal((late, false, "used within the last 1 day(s)"), (taken.Item.Path, taken.Gone, taken.Why));
        Assert.True(Directory.Exists(late));
    }

    /// <summary>In a copy a sync made on a host, one a run holds stays, saying so, and goes once it is let go.</summary>
    [Fact]
    public async Task ABuildARunHolds_Stays_AndGoesAfter()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        scene.MadeByASync(adopted: false);
        var unnamed = scene.OldBuild();
        var asked = new UnusedInCopy(scene.Root, [Path.GetFileName(unnamed)]);
        var layout = new HarnessLayout(scene.Root, scene.Root);
        var held = await scene.Harness.RunLock.TryAcquireAsync(layout, PlacedLeg.BuildLock(HostId.Local, scene.Root, Path.GetFileName(unnamed), RunId.New(), "build"), cancellationToken: Token);

        await RunLockHandle.WhileHeldAsync([Assert.IsType<RunLockHandle>(held.Handle)], async () =>
        {
            Assert.False(Assert.Single(await scene.Unused.TakeAskedAsync([asked], Token)).Gone);
            Assert.True(Directory.Exists(unnamed));
        });

        Assert.True(Assert.Single(await scene.Unused.TakeAskedAsync([asked], Token)).Gone);
        Assert.False(Directory.Exists(unnamed));
        Assert.EndsWith("for no leg named its variant any more\n", File.ReadAllText(ReclaimedBuildNote.PathOf(unnamed)), StringComparison.Ordinal);
    }

    /// <summary>On a host a build goes only from a copy a sync made: a folder with no marker of one, and one a sync took over from somebody, keep it, told, with a person's file in it.</summary>
    /// <param name="adopted">Whether a sync took the folder over; null where no marker stands in it.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public async Task OnAHost_ABuildInAFolderNoSyncMade_IsLeft(bool? adopted)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var build = scene.OldBuild();
        var mine = Path.Combine(build, "notes.txt");
        File.WriteAllText(mine, "mine\n");
        File.SetLastWriteTimeUtc(mine, Old);

        if (adopted is { } over)
        {
            scene.MadeByASync(over);
        }

        var left = Assert.Single(await scene.Unused.TakeAskedAsync([new UnusedInCopy(scene.Root, [Path.GetFileName(build)])], Token));

        Assert.Equal((build, false), (left.Item.Path, left.Gone));
        Assert.Equal((true, UnusedVariants.InAPersonsTree), (left.ToBeChosen, left.Why));
        Assert.Equal("mine\n", File.ReadAllText(mine));
    }

    /// <summary>Where the settings name no leg at all, or do not read, nothing is known to be unused, and nothing goes.</summary>
    /// <param name="settings">The settings; null for those of a repository just set up, which name no leg.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("""{"noSuchKey":1}""")]
    public async Task WhereNoLegIsKnown_NothingGoes(string? settings)
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var build = scene.OldBuild();
        var context = await scene.Harness.ContextLoader.LoadAsync(scene.Root, Token);

        if (settings is not null)
        {
            scene.Write(HarnessLayout.ConfigFileRelative, settings);
        }

        Assert.Empty(await scene.Unused.TakeHereAsync(context, only: null, Token));
        Assert.True(Directory.Exists(build));
    }

    /// <summary>What a removal that was cut off left aside is finished, of a variant a leg names too.</summary>
    [Fact]
    public async Task WhatARemovalCutOffLeft_IsFinished()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var named = scene.OldBuild();
        scene.Names(named);
        var aside = DssHarness.Core.FileSystem.RemovalAside.Of(named);
        Directory.Move(scene.OldFolder("build/moved"), aside);

        var taken = Assert.Single(await scene.TakenAsync());

        Assert.Equal((aside, true), (taken.Item.Path, taken.Gone));
        Assert.Equal([false, true], new[] { aside, named }.Select(Directory.Exists));
    }

    /// <summary>
    /// On a host the variants this machine recorded there and no leg names any more go, asked once; every other build there stays, which
    /// may be another repository's, and nothing is asked again after.
    /// </summary>
    [Fact]
    public async Task OnAHost_OnlyWhatThisMachineRecordedThere_Goes_AndIsAskedOnce()
    {
        using var here = await Scene.MadeAsync(kept: false);
        using var there = await Scene.MadeAsync(kept: false, machine: "another");
        here.Hosts["vps"] = there;
        there.MadeByASync(adopted: false);
        var (gone, named, others) = (there.OldBuild(), there.OldBuild(), there.OldBuild());
        here.Names(named);
        here.Declare(("vps", there.Root));
        here.Builds("ssh vps", there.Root, gone, named);

        var taken = Assert.Single(await here.TakenOnHostsAsync());

        Assert.Equal((gone, true, "ssh vps"), (taken.Item.Path, taken.Gone, taken.Host));
        Assert.True(taken.Item.Bytes > 3000);
        Assert.Equal([false, true, true], new[] { gone, named, others }.Select(Directory.Exists));
        Assert.Single(there.Asked);
        Assert.Empty(await here.TakenOnHostsAsync());
        Assert.Single(there.Asked);
    }

    /// <summary>
    /// What only a person may choose is one line for each machine, by number and whole size, however many there are, and however often a run ends: each by its place stands in the documents. A
    /// size that no finished build recorded is said as not counted. What a host left so is told so here too.
    /// </summary>
    [Fact]
    public async Task WhatOnlyAPersonMayChoose_IsOneLineForEachMachine()
    {
        using var here = await Scene.MadeAsync(kept: false);
        using var there = await Scene.MadeAsync(kept: false, machine: "another");
        here.Hosts["vps"] = there;
        var (first, second, third, named, gone) = (here.OldBuild(), here.OldBuild(), here.OldBuild(), here.OldBuild(), there.OldBuild());
        here.Names(named);
        here.Declare(("vps", there.Root));
        here.Builds("ssh vps", there.Root, gone);

        foreach (var (build, bytes) in new[] { (first, 3L << 20), (second, 1L << 20) })
        {
            File.AppendAllText(Path.Combine(build, BuildRecord.FileName), $"size {bytes}\n");
            File.SetLastWriteTimeUtc(Path.Combine(build, BuildRecord.FileName), Old);
        }

        IReadOnlyList<SpaceRemoval> left = [.. await here.TakenAsync(), .. await here.TakenOnHostsAsync()];

        Assert.Equal([first, second, third, gone], left.Select(removal => removal.Item.Path));
        Assert.Equal(
            [
                $"3 build(s) no leg uses any more, {DiskSpace.Size(4L << 20)} and 1 not counted; 'dssharness free-disk' shows them",
                "1 build(s) no leg uses any more on ssh vps, not counted; 'dssharness free-disk --machines all' shows them",
            ],
            LeftoversTaken.Lines(left));
        Assert.Equal([first, second, third, gone], new LeftoversTaken(left, [], CutOff: false).ToJson()["left"]!.AsArray().Select(entry => (string?)entry!["path"]));
    }

    /// <summary>A host that does not answer is said, and asked again the next time.</summary>
    [Fact]
    public async Task AHostThatDoesNotAnswer_IsSaid_AndAskedTheNextTime()
    {
        using var here = await Scene.MadeAsync(kept: false);
        using var there = await Scene.MadeAsync(kept: false, machine: "another");
        there.MadeByASync(adopted: false);
        var (gone, named) = (there.OldBuild(), there.OldBuild());
        here.Names(named);
        here.Declare(("vps", there.Root));
        here.Builds("ssh vps", there.Root, gone);

        var left = Assert.Single(await here.TakenOnHostsAsync());

        Assert.Equal((false, "ssh vps", "ssh vps cannot be asked: no route to it"), (left.Gone, left.Host, left.Why));

        here.Hosts["vps"] = there;

        Assert.True(Assert.Single(await here.TakenOnHostsAsync()).Gone);
        Assert.False(Directory.Exists(gone));
    }

    /// <summary>What a host is asked by is another machine's to ask, and no person's or agent's to type.</summary>
    [Fact]
    public async Task WhatAHostIsAskedBy_IsRefusedWhereItIsTyped()
    {
        using var scene = await Scene.MadeAsync(kept: false);
        var build = scene.OldBuild();

        var refused = await scene.Command.RunAsync(new FreeDiskCall([], 14, [], [], null, [], Json: true, Typed: null) { Unused = UnusedInCopy.Written([new UnusedInCopy(scene.Root, [Path.GetFileName(build)])]) }, Token);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.True(Directory.Exists(build));
    }

    private sealed partial class Scene
    {
        /// <summary>Has the settings name a leg of the variant <paramref name="build"/> is a build of.</summary>
        public void Names(string build)
        {
            var config = Harness.ConfigStore.Load(Path.Combine(Root, HarnessLayout.ConfigFileRelative));
            var parts = Path.GetFileName(build).Split('-');

            config.Toolchains[parts[1]] = new ToolchainConfig();
            config.BuildConfigs[parts[2]] = new BuildConfiguration();
            config.Legs["named"] = new LegConfig { Os = Harness.Platform.PlatformKey, Processor = parts[0], Toolchain = parts[1], Config = parts[2] };
            Harness.WriteConfig(Root, config);
        }

        /// <summary>Has the repository's folder say a sync made it, or took it over from somebody.</summary>
        public void MadeByASync(bool adopted)
            => File.WriteAllText(HarnessLayout.SyncedCopyMarkerIn(Root), $$"""{"CreatedUtc":"2026-08-01T12:00:00Z","CreatedBy":"builder","Adopted":{{(adopted ? "true" : "false")}},"Completed":true}""");

        /// <summary>Records that <paramref name="builds"/> were built for this machine in <paramref name="copy"/> on <paramref name="host"/>, two days ago.</summary>
        public void Builds(string host, string copy, params string[] builds)
        {
            var layout = new HarnessLayout(Root, Root);

            Sent.Used(layout, builds.Select(build => new HostVariant(host, copy, Root, Path.GetFileName(build))));

            foreach (var file in Directory.EnumerateFiles(Path.Combine(layout.HostCopiesDirectory, "variants")))
            {
                File.SetLastWriteTimeUtc(file, Clock.GetUtcNow().UtcDateTime.AddDays(-2));
            }
        }

        public async Task<IReadOnlyList<SpaceRemoval>> TakenAsync() => await Unused.TakeHereAsync(await Harness.ContextLoader.LoadAsync(Root, Token), only: null, Token);

        public async Task<IReadOnlyList<SpaceRemoval>> TakenOnHostsAsync() => await Unused.TakeOnHostsAsync(await Harness.ContextLoader.LoadAsync(Root, Token), only: null, Token);
    }
}
