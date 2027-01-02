using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

public sealed class WorktreeServiceTests
{
    /// <summary>
    /// A budget any temporary directory fits. The default reserve assumes a real build tree
    /// below the worktree, which a directory under the system temp path cannot always
    /// satisfy on Windows; the tests of the budget itself set their own.
    /// </summary>
    private static readonly WorktreeSettings Relaxed = new() { PathBudgetReserve = 5, PathBudgetMargin = 2 };

    /// <summary>
    /// A worktree git lists that no reader can tell - no whole path on every system, and on Windows one whose last name
    /// ends in a space, which Windows reads as another place - is said or refused by every reader of git's list, naming it
    /// as git printed it, why and the remedy that fits, in one sentence, never trimmed into another place: listing the
    /// worktrees and looking below the worktrees root refuse; finding a copy at a path git records none at finds none, beside
    /// it as without it; taking away the copies in a directory weighs it
    /// under every reading - its names as spelt and as Windows reads them whole - saying and leaving one inside under each,
    /// or of which no reading can be told, while one outside under each is no copy there, and still takes away the copy
    /// inside that every reader can tell; the trees of the repository say it - and every other worktree is still among them,
    /// one no reader can tell never hiding the rest. Driven by git's own lines through the one parser.
    /// </summary>
    [Fact]
    public async Task AWorktreeGitListsThatNoReaderCanTell_IsSaidOrRefusedByEveryReaderOfTheList()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        ListingAlso? listing = null;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => listing = new ListingAlso(inner));
        var harness = kit.Harness;
        var below = Directory.CreateDirectory(kit.Worktrees).FullName;
        var context = new HarnessContext(new HarnessLayout(kit.Main, kit.Main), new HarnessConfig { Worktrees = OrchestrationKit.Settings });
        var root = context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);
        var inspector = new WorktreeInspector(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output);
        var kept = Path.Combine(temp.Path, "kept");
        await harness.RunGitAsync(kit.Main, ["worktree", "add", "--detach", kept], token);
        var keptWhole = (await harness.GitClient.GetRepositoryRootAsync(kept, token))!;
        const string Untold = "cannot be told";
        List<(string Printed, string Why, string Remedy, string? Kind)> rows = [("elsewhere", "which is no whole path, read from wherever each program reading it starts", "run a git that answers it as a whole path", Untold)];

        if (OperatingSystem.IsWindows())
        {
            // Spelt as git joins its names and read whole as Windows reads it: one outside under both readings is no copy of
            // the directory's, and one inside under both is.
            const string Another = "which Windows reads as another place wherever it is read whole";
            const string Moved = "move that worktree, by git worktree move, to a directory on a drive or a share whose names Windows keeps as they are spelt";
            rows.Add(($"{temp.Path.Replace('\\', '/')}/feat ", Another, Moved, null));
            rows.Add(($"{below.Replace('\\', '/')}/feat ", Another, Moved, "inside"));
        }

        foreach (var (at, (printed, why, remedy, kind)) in rows.Index())
        {
            listing!.Also = $"worktree {printed}\nHEAD {new string('a', 40)}\ndetached\n\n";
            var said = $"git lists the worktree '{printed}' of '{kit.Main}', {why}, so no place of it can be told; {remedy}.";

            var trees = await new RepositoryTrees(harness.GitClient, harness.LocalTransport, harness.FileSystem, harness.Platform).HereAsync(context, here: null, token);

            Assert.Equal(said, (await Assert.ThrowsAsync<HarnessException>(() => harness.WorktreeService.ListAsync(kit.Main, token))).Message);
            Assert.Null(await harness.WorktreeService.FindCopyAsync(kit.Main, below, token));
            Assert.Equal(keptWhole, (await harness.WorktreeService.FindCopyAsync(kit.Main, kept, token))?.Path);
            Assert.Equal(said, (await Assert.ThrowsAsync<HarnessException>(() => inspector.FindWorktreesBelowAsync(kit.Main, root, below, orchestrators: true, token))).Message);
            // A copy inside that every reader can tell is taken away beside the one no reader can tell.
            var copy = Path.Combine(below, $"x{at}");
            await harness.RunGitAsync(kit.Main, ["worktree", "add", "--detach", copy], token);

            IReadOnlyList<string> left = kind switch
            {
                null => [],
                Untold => [$"whether the copy git records as '{printed}' is inside '{below}' cannot be told, and it is left: {said.TrimEnd('.')}"],
                _ => [$"the copy git records as '{printed}' is inside '{below}', and it is left: {said.TrimEnd('.')}"],
            };

            var copies = await harness.WorktreeService.RemoveCopiesUnderAsync(kit.Main, below);
            Assert.Equal(left, copies.Lines);
            Assert.Null(copies.Untold);
            Assert.False(Directory.Exists(copy), $"'{copy}' is taken away");
            Assert.DoesNotContain((await harness.GitClient.ListWorktreesAsync(kit.Main, token)).Placed, worktree => Path.GetFileName(worktree.Path) == $"x{at}");
            Assert.Equal(
                [new RepositoryTree(kit.Main, RepositoryTree.MainCheckout), new RepositoryTree(keptWhole, RepositoryTree.WorktreeAt(new HarnessLayout(kit.Main, kit.Main), root, keptWhole, harness.Platform.PathComparison))],
                trees.Trees);
            Assert.Equal(said.TrimEnd('.'), trees.Unlisted);
        }
    }

    [Fact]
    public async Task CreateAsync_CreatesADetachedWorktreeGitKnowsAbout()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var expected = HarnessFactory.WorktreePath(temp.Path, "fix-auth");

        var outcome = await harness.WorktreeService.CreateAsync(temp.Path, "fix-auth", useRandomName: false, cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal("fix-auth", outcome.Name);
        PathAssert.Same(expected, outcome.Path);
        Assert.True(Directory.Exists(expected));

        var worktrees = (await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed;
        var created = Assert.Single(worktrees, worktree => PathAssert.AreSame(expected, worktree.Path));
        Assert.Null(created.Branch);
    }

    [Fact]
    public async Task CreateAsync_RefusesADuplicate()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var first = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);
        var second = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(first.Succeeded, first.Outcome.Message);
        Assert.Equal(HarnessExit.Refused, second.Outcome.ExitCode);
    }

    [Fact]
    public async Task CreateAsync_RejectsAMalformedName_AsAUsageError()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, "Not_Valid", useRandomName: false, TestContext.Current.CancellationToken);

        // A malformed name is the caller's mistake, which is a different class of
        // failure from a precondition refusing an otherwise valid request.
        Assert.Equal(HarnessExit.UsageError, outcome.Outcome.ExitCode);
    }

    [Theory]
    [InlineData("Not_Valid", false)]
    [InlineData("fix-auth", true)]
    public async Task CreateAsync_ReportsAUsageMistake_BeforeLookingForARepository(string name, bool random)
    {
        // Checked the other way round, the caller's mistake would be reported as a missing
        // repository or configuration, sending them after the wrong problem.
        using var temp = new TempDirectory();

        var outcome = await new HarnessFactory().WorktreeService.CreateAsync(
            temp.Path, name, useRandomName: random, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, outcome.Outcome.ExitCode);
    }

    [Fact]
    public async Task CreateAsync_WithRandom_ReportsTheGeneratedName()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, name: null, useRandomName: true, TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal(WorktreeName.RandomLength, outcome.Name.Length);

        // A generated name must be one the validator would also accept; asserting
        // only its length would pass for a name create-worktree would reject.
        Assert.True(WorktreeName.Validate(outcome.Name).IsValid, outcome.Name);
        PathAssert.Same(HarnessFactory.WorktreePath(temp.Path, outcome.Name), outcome.Path);
    }

    [Fact]
    public async Task CreateAsync_WithRandom_RespectsAShorterConfiguredLimit()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp, WithRelaxedBudget(maxNameLength: 6));

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, name: null, useRandomName: true, TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal(6, outcome.Name.Length);
    }

    [Fact]
    public async Task CreateAsync_AppliesTheConfiguredNameLimit()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, WithRelaxedBudget(maxNameLength: 4));

        var tooLong = await harness.WorktreeService.CreateAsync(temp.Path, "abcde", useRandomName: false, cancellationToken);
        var fits = await harness.WorktreeService.CreateAsync(temp.Path, "abcd", useRandomName: false, cancellationToken);

        Assert.Equal(HarnessExit.UsageError, tooLong.Outcome.ExitCode);
        Assert.Contains("the limit is 4", tooLong.Outcome.Message, StringComparison.Ordinal);
        Assert.True(fits.Succeeded, fits.Outcome.Message);
    }

    [Fact]
    public async Task CreateAsync_RefusesWhenThePathLimitCannotBeMet_OnEveryPlatform()
    {
        // A configured limit replaces the platform's, so this refusal is exercised on every
        // operating system rather than only where Windows imposes one.
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp, new WorktreeSettings { PathBudgetReserve = 5, PathBudgetMargin = 2, PathLimit = 20 });

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, "wt", useRandomName: false, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("must stay under 20", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(HarnessFactory.WorktreePath(temp.Path, "wt")));
    }

    /// <summary>
    /// The reserve is what the build system generates below build/&lt;variant&gt;, and the budget adds
    /// that directory itself, sized to the longest variant this machine builds. Folded into the
    /// reserve, it went stale the day build directories were keyed by variant: a consumer's check
    /// believed it had twenty characters to spare where it had four. A leg of another operating
    /// system, and one naming a host of its own, never builds here and adds nothing, however long.
    /// </summary>
    [Fact]
    public async Task CreateAsync_AddsTheLongestBuildDirectoryThisMachineBuilds_ToTheBudget()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var other = platform.PlatformKey == DssHarness.Core.Platform.PlatformNames.Linux
            ? DssHarness.Core.Platform.PlatformNames.MacOs
            : DssHarness.Core.Platform.PlatformNames.Linux;

        var path = HarnessFactory.WorktreePath(temp.Path, "wt");
        const int Reserve = 5;
        const int Margin = 2;

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, new HarnessConfig
        {
            // Exactly enough for the worktree and the reserve, and nothing for a build directory.
            Worktrees = new WorktreeSettings { PathBudgetReserve = Reserve, PathBudgetMargin = Margin, PathLimit = path.Length + Reserve + Margin },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            Hosts = new HostsConfig { Ssh = { ["box"] = new SshHostConfig { RepositoryPath = "/srv/repo" } } },
            SshItems = { "box" },
            Legs =
            {
                ["short"] = new LegConfig { Os = platform.PlatformKey, Processor = "arm64", Toolchain = "gcc", Config = "debug" },
                ["long"] = new LegConfig { Os = platform.PlatformKey, Processor = "x86_64", Toolchain = "gcc", Config = "debug" },
                ["elsewhere"] = new LegConfig { Os = other, Processor = "loongarch64", Config = "debug" },
                ["remote"] = new LegConfig { Os = platform.PlatformKey, Processor = "loongarch64", Config = "debug", Ssh = "box" },
            },
        });

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, "wt", useRandomName: false, TestContext.Current.CancellationToken);

        // '/build/x86_64-gcc-debug/': the long leg's, not the remote or the foreign one's. The first
        // separator is the budget's own, joining the worktree to whatever lies below it.
        var added = "build".Length + "x86_64-gcc-debug".Length + 3;

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains($"needs {path.Length + added + Reserve + Margin} characters", outcome.Outcome.Message, StringComparison.Ordinal);

        // What the build directory itself adds is more than the whole reserve, so none is named as fitting.
        Assert.DoesNotContain("pathBudgetReserve", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A machine that builds no leg grows no build directory, and neither the directory nor the
    /// reserve that guesses at what builds below it is added: what lies below the worktree is the
    /// files the repository tracks, the test repository's README.md the longest of them. The
    /// worktree fits one character under the limit, and not at it: the limit counts the NUL that
    /// ends a path.
    /// </summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public async Task CreateAsync_AddsNoBuildDirectory_WhenNoLegBuildsOnThisMachine(int slack, bool fits)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var other = harness.Platform.PlatformKey == DssHarness.Core.Platform.PlatformNames.Linux
            ? DssHarness.Core.Platform.PlatformNames.MacOs
            : DssHarness.Core.Platform.PlatformNames.Linux;

        var path = HarnessFactory.WorktreePath(temp.Path, "wt");

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, new HarnessConfig
        {
            // The worktree, one separator, its longest tracked file and a margin of 2 - the reserve of 5 names what
            // builds below, and nothing does.
            Worktrees = new WorktreeSettings { PathBudgetReserve = 5, PathBudgetMargin = 2, PathLimit = path.Length + 1 + "README.md".Length + 2 + slack },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["elsewhere"] = new LegConfig { Os = other, Processor = "x86_64", Config = "debug" } },
        });

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, "wt", useRandomName: false, TestContext.Current.CancellationToken);

        Assert.Equal(fits, outcome.Succeeded);
    }

    /// <summary>
    /// The files the repository tracks lie below a worktree from the moment it is made, and a tracked
    /// path deeper than the build's room is what the worktree needs: git could not check it out past
    /// the limit, and a worktree whose files do not fit is refused before git is asked.
    /// </summary>
    [Fact]
    public async Task CreateAsync_CountsTheLongestTrackedFile_WhereItIsDeeperThanTheBuild()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var path = HarnessFactory.WorktreePath(temp.Path, "wt");
        // Deeper than anything init writes, and than the build's room.
        var tracked = "src/" + string.Join('/', Enumerable.Repeat("deeper", 20)) + "/file.txt";
        const int Margin = 2;

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, new HarnessConfig
        {
            Worktrees = new WorktreeSettings { PathBudgetReserve = 1, PathBudgetMargin = Margin, PathLimit = path.Length + 1 + tracked.Length + Margin },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            Legs = { ["here"] = new LegConfig { Os = platform.PlatformKey, Processor = "x86_64", Toolchain = "gcc", Config = "debug" } },
        });
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(temp.Path, tracked))!);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, tracked), "deep", TestContext.Current.CancellationToken);
        await harness.CommitAllAsync(temp.Path, "a deep file", TestContext.Current.CancellationToken);
        var listed = await harness.RunGitAsync(temp.Path, ["ls-files"], TestContext.Current.CancellationToken);
        Assert.Equal(tracked, listed.OutputLines.MaxBy(line => line.Length));

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, "wt", useRandomName: false, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains($"needs {path.Length + 1 + tracked.Length + Margin} characters", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// The worktree an agent of a run is made in fits wherever the run passed its start check, the
    /// start counting below each worktree what the worktree's own check counts: with no leg, with a
    /// leg of another operating system, with one this machine builds in its tree and with one it
    /// builds in a copy alike. A start that counted less than the worktree's check passed, and the
    /// run then failed on the worktree it needed.
    /// </summary>
    [Theory]
    [InlineData("none")]
    [InlineData("elsewhere")]
    [InlineData("in-tree")]
    [InlineData("in-copy")]
    public async Task AnAgentsWorktree_FitsWhereverItsRunsStartCheckPassed(string placement)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var other = platform.PlatformKey == DssHarness.Core.Platform.PlatformNames.Linux
            ? DssHarness.Core.Platform.PlatformNames.MacOs
            : DssHarness.Core.Platform.PlatformNames.Linux;

        HarnessConfig Configured(int? limit)
        {
            var config = new HarnessConfig
            {
                Worktrees = new WorktreeSettings { PathBudgetReserve = 40, PathBudgetMargin = 2, PathLimit = limit },
                BuildConfigs = { ["debug"] = new BuildConfiguration() },
                Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            };

            if (placement != "none")
            {
                config.Legs["leg"] = new LegConfig
                {
                    Os = placement == "elsewhere" ? other : platform.PlatformKey,
                    Processor = "x86_64",
                    Toolchain = "gcc",
                    Config = "debug",
                    LocalCopy = placement == "in-copy",
                };
            }

            return config;
        }

        await harness.InitializeHarnessAsync(temp.Path, token, Configured(100_000));
        var definition = DssHarness.Core.Orchestration.Flow.WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: build
                type: build
                in: make
            """);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, token);
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", token);
        var files = await WorktreeRoom.ForFilesAsync(harness.GitClient, harness.FileSystem, temp.Path, head!, token);
        var reserves = await PathReserves.ReadAsync(context, harness.GitClient, harness.FileSystem, platform, _ => { }, token);
        var (start, tree, _, _) = DssHarness.Core.Orchestration.Flow.FlowRunPaths.AtStart(harness.PathBudget, context, "r1", definition, platform.PlatformKey, reserves, files.Longest)!;

        // A limit one over what the start needs: the start passes, and the worktree it reckoned from must too.
        harness.WriteConfig(temp.Path, Configured(start.RequiredLength + 1));
        var made = await harness.WorktreeService.CreateAtAsync(temp.Path, WorktreeAddress.Nested("r1", Path.GetFileName(tree)), token);

        Assert.True(made.Succeeded, made.Outcome.Message);
        PathAssert.Same(tree, made.Path);
    }

    /// <summary>
    /// A worktree is what git records as one. Every directory under the root was counted, so a data
    /// directory a script keeps there read as a sixth worktree beside git's five.
    /// </summary>
    [Fact]
    public async Task ListAsync_CountsWhatGitRecords_NotEveryDirectoryUnderTheRoot()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var token = TestContext.Current.CancellationToken;

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, token);
        Assert.True(created.Succeeded, created.Outcome.Message);

        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(created.Path)!, ".manifests"));

        var listed = await harness.WorktreeService.ListAsync(temp.Path, token);

        Assert.Equal(["wt"], listed.Select(listing => listing.Name));

        // A data directory is passed over without a word unless asked: it was never a worktree.
        Assert.DoesNotContain(".manifests", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory holding a .git entry that git no longer records is what a removal leaves when git's
    /// record went and a file in use did not. It is not listed - git does not count it - and it is
    /// said, without being asked: its name is still taken, and dropped from the listing silently it
    /// looks free.
    /// </summary>
    [Fact]
    public async Task ListAsync_WarnsOfALeftoverThatStillHoldsAGitEntry()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var token = TestContext.Current.CancellationToken;

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, token);
        Assert.True(created.Succeeded, created.Outcome.Message);

        var leftover = Path.Combine(Path.GetDirectoryName(created.Path)!, "gone");
        Directory.CreateDirectory(leftover);
        File.WriteAllText(Path.Combine(leftover, ".git"), "gitdir: /nowhere/.git/worktrees/gone\n");

        var listed = await harness.WorktreeService.ListAsync(temp.Path, token);

        Assert.Equal(["wt"], listed.Select(listing => listing.Name));
        Assert.Contains(
            "list-worktree: WARN - 'gone' holds a .git entry, and git records no worktree there",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.Contains($"then delete '{leftover}'", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A checkout moved by hand with its worktrees in it leaves each worktree's .git file and git's record of it naming
    /// where they were, and git cannot open the worktree, though all its work is in it. The listing says it is a worktree
    /// git's own repair points back here - never a directory to look in and delete - delete-worktree refuses it naming the
    /// same repair, and once repaired it is listed again, its work as it was.
    /// </summary>
    [Fact]
    public async Task AWorktreeOfACheckoutMovedByHand_IsOneToRepair_NeverOneToDelete()
    {
        using var outer = new TempDirectory();
        using var temp = new TempDirectory(outer.Path, "before-");
        var harness = await PrepareAsync(temp);
        var token = TestContext.Current.CancellationToken;

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, token);
        Assert.True(created.Succeeded, created.Outcome.Message);
        File.WriteAllText(Path.Combine(created.Path, "work.txt"), "a week of work\n");

        var main = Path.Combine(outer.Path, "after");
        Directory.Move(temp.Path, main);
        var worktree = Path.Combine(main, Path.GetRelativePath(temp.Path, created.Path));

        var listed = await harness.WorktreeService.ListAsync(main, token);
        var said = harness.StandardError.ToString();

        Assert.Empty(listed);
        Assert.Contains(
            $"list-worktree: WARN - 'wt' is not listed: '{worktree}' is a worktree git records at '{created.Path}', as after the checkout or its worktrees were "
            + "moved by hand, and git cannot be relied on to open it until that record points here; everything in it is still there. "
            + $"Run 'git -C {main} worktree repair {worktree}', which points git's record and its .git file back at each other.",
            said,
            StringComparison.Ordinal);
        Assert.DoesNotContain("then delete", said, StringComparison.Ordinal);

        var refused = await harness.WorktreeService.DeleteAsync(main, "wt", force: false, deleteEvidence: false, cancellationToken: token);

        Assert.False(refused.Succeeded);
        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains($"Run 'git -C {main} worktree repair {worktree}'", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Look at what it holds", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal("a week of work\n", File.ReadAllText(Path.Combine(worktree, "work.txt")));

        var repaired = await harness.RunGitAsync(main, ["worktree", "repair", worktree], token);
        Assert.Equal(0, repaired.ExitCode);

        Assert.Equal(["wt"], (await harness.WorktreeService.ListAsync(main, token)).Select(listing => listing.Name));
        Assert.Equal("a week of work\n", File.ReadAllText(Path.Combine(worktree, "work.txt")));
    }

    /// <summary>
    /// A link to nothing at a new worktree's place - on Windows a junction whose target is gone - refuses the making (13) and
    /// is left as it stands, nothing made through it. Red where the place is asked by where the link leads.
    /// </summary>
    [Fact]
    public async Task ALinkToNothingAtANewWorktreesPlace_RefusesTheMaking()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "wt");
        var target = Directory.CreateDirectory(outside.Combine("gone")).FullName;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        TestLinks.DirectoryLink(path, target);
        Directory.Delete(target);

        var refused = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, TestContext.Current.CancellationToken);

        Assert.Equal(
            (HarnessExit.Refused, $"A worktree named 'wt' cannot be made: '{path}' is a link that leads to no directory. Remove the link, or choose another name."),
            (refused.Outcome.ExitCode, refused.Outcome.Message));
        Assert.Equal(PathKind.Link, harness.FileSystem.KindOf(path));
        Assert.False(Directory.Exists(target));
    }

    /// <summary>
    /// A copy is made where a link to nothing stands at its place: the link goes as itself first, as anything an earlier
    /// attempt left there does, and what it led to is not made. Red where the place is asked by where a link leads, which
    /// says nothing is there, and git then refuses the place.
    /// </summary>
    [Fact]
    public async Task ACopyMadeWhereALinkToNothingStands_TakesTheLinkAwayFirst()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var commit = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", token))!;
        var gone = Directory.CreateDirectory(temp.Combine("gone")).FullName;
        var copy = Path.Combine(Directory.CreateDirectory(temp.Combine("copies")).FullName, "at");
        TestLinks.DirectoryLink(copy, gone);
        Directory.Delete(gone);

        var made = await harness.WorktreeService.CreateCopyAsync(temp.Path, copy, commit, token);

        Assert.True(made.Succeeded, made.Outcome.Message);
        Assert.Equal(PathKind.Directory, harness.FileSystem.KindAtName(copy));
        Assert.Equal(commit, await harness.GitClient.ResolveCommitAsync(copy, "HEAD", token));
        Assert.False(Directory.Exists(gone));
    }

    /// <summary>
    /// A copy whose mirror's git directory would stand at the longest path git on Windows takes one at is made, and one of a character more is refused there before
    /// anything is made, naming it: git over its mirror would end saying the directory is too big, or its commit bad. No other system refuses it. Red where the making asks
    /// nothing of its place, which is no agent's tree and passes no path budget.
    /// </summary>
    [Fact]
    public async Task ACopyGitCouldNotFollowTheObjectsOf_IsRefusedBeforeItIsMade()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var commit = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", token))!;
        var copies = Directory.CreateDirectory(temp.Combine(".orchestrators", "o1", "temp")).FullName;
        var least = GitMirrors.LongestGitDirectoryIn(Path.Combine(copies, "x", ".git"), nested: false).Length - 1;
        var (fits, over) = (Path.Combine(copies, new string('f', 220 - least)), Path.Combine(copies, new string('o', 221 - least)));

        var made = await harness.WorktreeService.CreateCopyAsync(temp.Path, fits, commit, token);
        var refused = await harness.WorktreeService.CreateCopyAsync(temp.Path, over, commit, token);

        Assert.True(made.Succeeded, made.Outcome.Message);
        Assert.Equal(!OperatingSystem.IsWindows(), refused.Succeeded);
        Assert.Equal(refused.Succeeded, Directory.Exists(over));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
            Assert.Contains($"'{GitMirrors.LongestGitDirectoryIn(Path.Combine(over, ".git"), nested: false)}' would be 221: ", refused.Outcome.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A worktree of a checkout moved by hand whose record names a place that cannot be told past another is said as one not
    /// listed, with the place, and the rest are listed: one worktree's untold place never ends the listing. So is one where
    /// the look at the place its record or its .git file names fails, or the record's place leads round to itself or bears a
    /// name the system takes for none: the place is the directory's own, named. git's own record of it unread is no
    /// directory's, and ends the listing (16). Red where any of those places ends the listing.
    /// </summary>
    [Fact]
    public async Task AMovedWorktreeWhoseRecordLeadsPastAPlace_IsSaid_AndTheRestListed()
    {
        using var outer = new TempDirectory();
        using var temp = new TempDirectory(outer.Path, "before-");
        var harness = await PrepareAsync(temp);
        var token = TestContext.Current.CancellationToken;

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, token);
        Assert.True(created.Succeeded, created.Outcome.Message);

        var main = Path.Combine(outer.Path, "after");
        Directory.Move(temp.Path, main);
        var other = await harness.WorktreeService.CreateAsync(main, "ok", useRandomName: false, token);
        Assert.True(other.Succeeded, other.Outcome.Message);

        var past = new LinkToUntold(harness.FileSystem, created.Path, outer.Combine("closed"));

        Assert.Equal(["ok"], (await harness.Worktrees(past).ListAsync(main, token)).Select(worktree => worktree.Name));
        Assert.Contains(
            $"list-worktree: WARN - 'wt' is not listed, nor any worktree below it: {KnownCauses.Refusal(past.Raised(created.Path)).Message}",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);

        // The place the record names, and the one the directory's .git file does, which could not be looked at: the
        // directory's own, each named, and the rest listed.
        var gone = Path.Combine(created.Path, ".git");
        var named = (await GitFile.NamedAsync(harness.FileSystem, Path.Combine(Path.GetDirectoryName(other.Path)!, "wt"), token))!;

        foreach (var place in new[] { gone, named })
        {
            Assert.Equal(["ok"], (await harness.Worktrees(new UnlookedAt(harness.FileSystem, place)).ListAsync(main, token)).Select(worktree => worktree.Name));
            Assert.Contains(
                $"list-worktree: WARN - 'wt' is not listed, nor any worktree below it: '{place}' could not be looked at: {UnlookedAt.Why}.",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);
        }

        // The place the record names leading round to itself, or bearing a name no system takes, is the directory's own too.
        foreach (var nowhere in new Exception[] { new LinkCycleException(created.Path, created.Path), new NoPathException("no system takes the name.") })
        {
            Assert.Equal(["ok"], (await harness.Worktrees(new WalkRaises(harness.FileSystem, created.Path, _ => nowhere)).ListAsync(main, token)).Select(worktree => worktree.Name));
            Assert.Contains(
                $"list-worktree: WARN - 'wt' is not listed, nor any worktree below it: '{created.Path}' could not be looked at: {ReportText.Sentence(nowhere.Message)}",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);
        }

        // git's own record of it is no directory's: unread, it ends the listing.
        var record = Path.Combine((await harness.GitClient.GetLocationAsync(main, token))!.GitDirectory, "worktrees", "wt");
        var failed = await Assert.ThrowsAsync<HarnessException>(() => harness.Worktrees(new UnlookedAt(harness.FileSystem, record)).ListAsync(main, token));

        Assert.Equal((HarnessExit.FileFailed, $"Could not read git's worktree record '{record}': {UnlookedAt.Why}."), (failed.ExitCode, failed.Message));
    }

    /// <summary>
    /// A directory under the worktrees root whose own links cannot be followed - they lead round to itself, or it bears a name
    /// the system takes for none - is said as one not listed, naming it and why, and the rest are listed: following a listed
    /// directory's links is its own look, and one directory is never the end of every other's listing. Red where the listing
    /// follows them bare (WorktreeService.ListAsync, its Followed), which ends it.
    /// </summary>
    [Fact]
    public async Task AListedDirectoryWhoseLinksCannotBeFollowed_IsSaidAsItsOwn_AndTheRestListed()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var token = TestContext.Current.CancellationToken;
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, token);
        Assert.True(created.Succeeded, created.Outcome.Message);
        var other = await harness.WorktreeService.CreateAsync(temp.Path, "ok", useRandomName: false, token);
        Assert.True(other.Succeeded, other.Outcome.Message);

        foreach (var nowhere in new Exception[] { new LinkCycleException(created.Path, created.Path), new NoPathException("no system takes the name.") })
        {
            var walk = new WalkRaises(harness.FileSystem, created.Path, _ => nowhere);

            Assert.Equal(["ok"], (await harness.Worktrees(walk).ListAsync(temp.Path, token)).Select(worktree => worktree.Name));
            Assert.Contains(
                $"list-worktree: WARN - 'wt' is not listed, nor any worktree below it: '{created.Path}' could not be followed: {ReportText.Sentence(nowhere.Message)}",
                harness.StandardError.ToString(),
                StringComparison.Ordinal);
            Assert.Equal([Path.TrimEndingDirectorySeparator(Path.GetFullPath(created.Path))], walk.Failed);
        }
    }

    /// <summary>
    /// A leftover whose .git file names a record of the same name as a live worktree's is no moved worktree: git's record
    /// is that worktree's, still where it says, and is never offered to be pointed at the leftover.
    /// </summary>
    [Fact]
    public async Task ALeftoverNamingALiveWorktreesRecord_IsStillOneToDelete_AndTheLiveOneIsNeverOfferedToIt()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var token = TestContext.Current.CancellationToken;

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, token);
        Assert.True(created.Succeeded, created.Outcome.Message);

        var leftover = Path.Combine(Path.GetDirectoryName(created.Path)!, "copy");
        Directory.CreateDirectory(leftover);
        File.Copy(Path.Combine(created.Path, ".git"), Path.Combine(leftover, ".git"));

        var listed = await harness.WorktreeService.ListAsync(temp.Path, token);
        var said = harness.StandardError.ToString();

        Assert.Equal(["wt"], listed.Select(listing => listing.Name));
        Assert.Contains($"list-worktree: WARN - 'copy' holds a .git entry, and git records no worktree there", said, StringComparison.Ordinal);
        Assert.DoesNotContain("worktree repair", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// A mutation worker kept in a worktree is a copy with a repository of its own, which git records nowhere, inside
    /// the worktree: the listing never looks in a worktree, so it is not listed and nothing is said of it. One an earlier
    /// version of this tool kept beside a worktree is known to nothing here: it is said as any directory under the root
    /// holding a .git entry git records no worktree at is - a person's to look in and delete - and never as a worker.
    /// </summary>
    [Fact]
    public async Task ListAsync_SaysNothingOfTheWorkersInAWorktree_AndOneAnEarlierVersionKeptBesideItAsAnyUnrecordedDirectory()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory(verbose: true);
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig { Worktrees = Relaxed });

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, token);
        Assert.True(created.Succeeded, created.Outcome.Message);

        await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), token);

        // What the listing itself says, with the detail it gives when asked for it: of a worker in its worktree, nothing.
        var before = (Out: harness.StandardOutput.ToString().Length, Error: harness.StandardError.ToString().Length);
        var listed = await harness.WorktreeService.ListAsync(temp.Path, token);
        var said = harness.StandardOutput.ToString()[before.Out..] + harness.StandardError.ToString()[before.Error..];

        Assert.Equal(["wt"], listed.Select(listing => listing.Name));
        Assert.DoesNotContain("357e24cw", said, StringComparison.Ordinal);
        Assert.DoesNotContain("holds a .git entry", said, StringComparison.Ordinal);

        var old = await WorkerAsync(harness, created.Path + ".other", token);

        before = (Out: harness.StandardOutput.ToString().Length, Error: harness.StandardError.ToString().Length);
        listed = await harness.WorktreeService.ListAsync(temp.Path, token);
        said = harness.StandardOutput.ToString()[before.Out..] + harness.StandardError.ToString()[before.Error..];

        Assert.Equal(["wt"], listed.Select(listing => listing.Name));
        Assert.Contains(
            $"list-worktree: WARN - 'wt.other' holds a .git entry, and git records no worktree there: {WorktreeInspector.UnrecordedWhy}. "
            + $"It is not listed, and no worktree can be made at its path until it is gone; look inside for anything wanted, then delete '{old}'.",
            said,
            StringComparison.Ordinal);
        Assert.DoesNotContain("mutation worker", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// Deleting a worktree removes the mutation workers kept in it, of whichever variant and its self-test's among
    /// them, and says so; another worktree's are never touched. A
    /// directory in its slot under a worker's name that nothing says the harness made goes with the worktree, as
    /// everything else the worktree holds, and is said.
    /// </summary>
    [Fact]
    public async Task DeleteAsync_RemovesTheMutationWorkersKeptInTheWorktree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);
        var other = await harness.WorktreeService.CreateAsync(temp.Path, "wt2", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded && other.Succeeded, created.Outcome.Message + other.Outcome.Message);

        var selfTest = await WorkerAsync(harness, Slot(created.Path, "357e24cs-1"), cancellationToken);
        var swept = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var anothers = await WorkerAsync(harness, Slot(other.Path, "357e24cw-1"), cancellationToken);
        var held = harness.FileSystem.DirectorySize(selfTest) + harness.FileSystem.DirectorySize(swept);

        // A directory under a worker's name that no sync made; and a claim a sweep died holding, which holds nothing.
        var somebodys = Slot(created.Path, "357e24cw-3");

        Directory.CreateDirectory(somebodys);
        File.WriteAllText(Path.Combine(somebodys, "notes.txt"), "mine");
        File.WriteAllText(
            swept + MutationWorkers.ClaimSuffix,
            "{ \"machine\": \"" + Environment.MachineName + "\", \"processId\": " + (int.MaxValue - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", \"processStamp\": \"gone\", \"runId\": \"20250101-120000-deadbeef\", \"takenUtc\": \"2025-01-01T12:00:00Z\" }");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(selfTest));
        Assert.False(Directory.Exists(swept));
        Assert.False(File.Exists(swept + MutationWorkers.ClaimSuffix), "a dead sweep's claim goes with the worker it claimed");
        Assert.False(Directory.Exists(somebodys));
        Assert.True(Directory.Exists(anothers));
        Assert.Equal(
            [
                $"removed 2 mutation worker(s) kept in it, {DiskSpace.Size(held)}: '{selfTest}', '{swept}'",
                $"'{somebodys}', named as a mutation worker though nothing says the harness made it, went with it",
            ],
            (outcome.Outcome.Details ?? []).Where(line => line.Contains("mutation worker", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A worker a sweep still running holds keeps its worktree: deleting it is refused, and nothing removed - of the
    /// worktree, or of the workers in it no sweep holds, which are asked about before any goes. Forced, the worktree goes
    /// with every worker in it, the held one among them, which is said - after which nothing of that name is left to
    /// delete.
    /// </summary>
    [Fact]
    public async Task DeleteAsync_IsRefusedWhileASweepHoldsAWorker_AndForcedDeletesItWithTheWorktree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var free = await WorkerAsync(harness, Slot(created.Path, "357e24cs-1"), cancellationToken);
        var copies = new WorkerCopies(SyncKit.Service(harness), harness.LocalTransport, harness.FileSystem, harness.Output, harness.Identity, MutationService.CommandName);
        var sweep = RunId.New();

        Assert.True(copies.Claim(worker, sweep).Taken);

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'wt' was not deleted: a mutation worker kept in it is in use - '{worker}': a sweep still running holds it: ",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Contains($"run {sweep.Value}", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            "Wait for it to end, or pass --force to delete the worktree with that copy in it. Nothing was removed.",
            refused.Outcome.Message,
            StringComparison.Ordinal);

        // A run holding a copy is waited out, not put right: a caller that can wait is told so beside the line.
        Assert.Equal(OutcomeCause.LockHeld, refused.Outcome.Cause);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(worker));
        Assert.True(Directory.Exists(free), "a refusal removes nothing, a worker no sweep holds included");
        Assert.DoesNotContain(refused.Outcome.Details ?? [], line => line.StartsWith("removed ", StringComparison.Ordinal));

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(worker));
        Assert.False(Directory.Exists(free));
        Assert.Single(forced.Outcome.Details ?? [], line => line.StartsWith("removed 1 mutation worker(s) kept in it, ", StringComparison.Ordinal) && line.EndsWith($": '{free}'", StringComparison.Ordinal));
        Assert.Contains(
            forced.Outcome.Details ?? [],
            line => line.StartsWith($"the mutation worker '{worker}' kept in it went with it, forced: a sweep still running holds it: ", StringComparison.Ordinal)
                && line.Contains($"run {sweep.Value}", StringComparison.Ordinal));
        Assert.DoesNotContain(forced.Outcome.Details ?? [], line => line.StartsWith("left ", StringComparison.Ordinal));

        var nothing = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, nothing.Outcome.ExitCode);
        Assert.Equal("No worktree named 'wt'.", nothing.Outcome.Message);
    }

    /// <summary>
    /// A sweep that takes a worker between the asking and the removal keeps the worktree as one holding it before does:
    /// the deletion is refused, the worktree whole, saying which workers went meanwhile.
    /// </summary>
    [Fact]
    public async Task ASweepTakingAWorkerBetweenTheAskingAndTheRemoval_KeepsTheWorktree_SayingWhatWent()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var free = await WorkerAsync(harness, Slot(created.Path, "357e24cs-1"), cancellationToken);
        var taken = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var local = new LocalSyncTransport(
            harness.FileSystem,
            new ManifestBuilder(harness.FileSystem, harness.Platform),
            harness.GitClient,
            harness.Platform,
            WindowsDouble.Disks(),
            new TakenOnceAsked(taken, "run r, process 7 on this machine"),
            harness.RunLock);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, local, new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var refused = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'wt' was not deleted: a mutation worker kept in it is in use - '{taken}': a sweep still running holds it: run r, process 7 on this machine. "
            + "Wait for it to end, or pass --force to delete the worktree with that copy in it. Nothing of the worktree was removed.",
            refused.Outcome.Message);
        Assert.Equal(OutcomeCause.LockHeld, refused.Outcome.Cause);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(taken));
        Assert.False(Directory.Exists(free));
        Assert.Single(refused.Outcome.Details ?? [], line => line.StartsWith("removed 1 mutation worker(s) kept in it, ", StringComparison.Ordinal) && line.EndsWith($": '{free}'", StringComparison.Ordinal));
    }

    /// <summary>
    /// An interruption as the workers are only asked about is the command's own: nothing has gone, so there is nothing
    /// to say first, and what was seen by then - a worker a sweep holds - is no refusal of a deletion nobody finished
    /// asking about.
    /// </summary>
    [Fact]
    public async Task AnInterruptionAsTheWorkersAreAskedAbout_IsTheCommandsOwn_WithNothingRemoved()
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var held = await WorkerAsync(harness, Slot(created.Path, "357e24cs-1"), cancellationToken);
        var other = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var local = new LocalSyncTransport(
            harness.FileSystem,
            new ManifestBuilder(harness.FileSystem, harness.Platform),
            harness.GitClient,
            harness.Platform,
            WindowsDouble.Disks(),
            new HeldAndInterrupting(held, interruption),
            harness.RunLock);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, local, new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: interruption.Token));

        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(held));
        Assert.True(Directory.Exists(other));
    }

    /// <summary>The claims on a tree's workers, one of which a sweep holds - and asking about it interrupts the command.</summary>
    private sealed class HeldAndInterrupting(string worker, CancellationTokenSource interruption) : ICopyClaims
    {
        public WorkerLeft? Keeping(HostCopyFound copy) => WorkerLeft.Keeping(copy, () =>
        {
            if (!string.Equals(Path.GetFullPath(copy.Path), Path.GetFullPath(worker), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            interruption.Cancel();
            return new CopyHolder("run r, process 7 on this machine", Claim: null);
        });

        public void Forget(string copy)
        {
        }

        public KeptCopy Copy => KeptCopy.Worker;

        public string SaidHeld(string holder) => MutationWorkers.SaidHeld(holder);

        public bool Names(string name) => MutationWorkers.Named(name) is not null;
    }

    /// <summary>
    /// A worker that could not be removed keeps its worktree as one a sweep holds does, and is said as what it is: a
    /// failure, with why - never something in use that waiting would end - which says the workers that went. Forced, the
    /// worktree goes with that worker in it, which is said.
    /// </summary>
    [Fact]
    public async Task AWorkerThatCouldNotBeRemoved_KeepsItsWorktree_AsAFailure_SayingWhichWent()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var free = await WorkerAsync(harness, Slot(created.Path, "357e24cs-1"), cancellationToken);
        var stuck = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var size = harness.FileSystem.DirectorySize(free);

        Directory.CreateDirectory(Path.Combine(stuck, "held-build"));

        // What is in a worker is removed through the directories held: the one something holds is refused there.
        var disk = new HeldThrough(harness.FileSystem, new RefusingRemoval(name => name == "held-build", "the disk would not let go."));
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var failed = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        // A file the system would not let go is a file failure the harness met, in the code the worker carries: never the
        // failure (20) its verdict alone would give.
        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'wt' was not deleted: a mutation worker kept in it could not be removed - '{stuck}' could not be removed whole: the disk would not let go.",
            failed.Outcome.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(
            " Put that right and try again, or pass --force to delete the worktree with that copy in it. Nothing of the worktree was removed.",
            failed.Outcome.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("is in use", failed.Outcome.Message, StringComparison.Ordinal);

        // A copy that could not be removed is put right, never waited out: no caller is told to wait for it.
        Assert.Equal(OutcomeCause.None, failed.Outcome.Cause);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(stuck));
        Assert.False(Directory.Exists(free));
        Assert.Contains($"removed 1 mutation worker(s) kept in it, {DiskSpace.Size(size)}: '{free}'", failed.Outcome.Details ?? []);
        Assert.Contains(
            failed.Outcome.Details ?? [],
            line => line.StartsWith($"left the mutation worker '{stuck}' kept in it: '{stuck}' could not be removed whole: ", StringComparison.Ordinal)
                && line.EndsWith("; 'dssharness delete-worktree wt' removes it once nothing stops it", StringComparison.Ordinal));

        var forced = await service.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(stuck));
        Assert.Contains(
            forced.Outcome.Details ?? [],
            line => line.StartsWith($"the mutation worker '{stuck}' kept in it went with it, forced: '{stuck}' could not be removed whole: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A deletion interrupted as the workers kept in its worktree go - between two of them, or part way through one
    /// - says which went and which it was stopped in, and that the worktree is whole: a worker gone is gone whoever is
    /// told, and an interruption that said nothing of it would leave nobody knowing.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeletionInterruptedAsItsWorkersGo_SaysWhichWent_AndThatTheWorktreeIsWhole(bool partWay)
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var first = await WorkerAsync(harness, Slot(created.Path, "357e24cs-1"), cancellationToken);
        var second = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var size = harness.FileSystem.DirectorySize(first);

        // Interrupted as the first worker is gone, or as something within the second has gone.
        var disk = new InterruptsOnceRemoved(harness.FileSystem, partWay ? second : first, interruption, partWay);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var stopped = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.Equal(HarnessExit.Cancelled, stopped.Outcome.ExitCode);
        Assert.Equal(
            "Deleting worktree 'wt' was interrupted as the copies kept in it were being removed. Nothing else of the worktree was removed: "
            + "run 'dssharness delete-worktree wt' again to delete it.",
            stopped.Outcome.Message);
        Assert.True(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(first));
        Assert.True(Directory.Exists(second));
        Assert.Equal(
            [
                $"removed 1 mutation worker(s) kept in it, {DiskSpace.Size(size)}: '{first}'",
                .. partWay
                    ? new[]
                    {
                        $"left the mutation worker '{second}' kept in it: its removal was stopped part way, and asking again finishes it; "
                        + "'dssharness delete-worktree wt' removes it once nothing stops it",
                    }
                    : [],
            ],
            stopped.Outcome.Details ?? []);
    }

    /// <summary>
    /// A deletion a place the walk could not see past ended once a worker kept in its worktree had gone - met at the next
    /// worker, at the leg copies after them, or at the second of those once the first had gone too - says which went, names
    /// the place and ends refused, forced or not, the worktree whole, the leg copy it was met at, moved aside by then, said as left
    /// part way: raised alone, it would leave nobody knowing that the
    /// worker is gone; dropped where the two families' removals are joined, the worktree itself would go.
    /// </summary>
    /// <param name="met">What the place is met at as it goes: the second worker, the first leg copy, or the second.</param>
    /// <param name="force">Whether the deletion is forced.</param>
    [Theory]
    [InlineData("worker", false)]
    [InlineData("worker", true)]
    [InlineData("copy", false)]
    [InlineData("second copy", false)]
    [InlineData("second copy", true)]
    public async Task ADeletionAPlaceThatCouldNotBeToldEnded_OnceAWorkerHadGone_SaysWhichWent_AndNamesThePlace(string met, bool force)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var first = await WorkerAsync(harness, Slot(created.Path, "357e24cs-1"), cancellationToken);
        var before = met == "second copy" ? await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "257e24c"), cancellationToken) : null;
        var next = met == "worker"
            ? await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken)
            : await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        var size = harness.FileSystem.DirectorySize(first);
        var copySize = before is null ? 0 : harness.FileSystem.DirectorySize(before);
        // A leg copy is removed where it was moved aside, out of a run's way.
        var going = met == "worker" ? next : RemovalAside.Of(next);
        var disk = new UntoldOn(harness.FileSystem, nameof(IFileSystem.DeleteDirectory), going);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var ended = await service.DeleteAsync(temp.Path, "wt", force, deleteEvidence: false, cancellationToken: cancellationToken);
        var place = Assert.Single(disk.Raised);

        Assert.Equal((HarnessExit.Refused, place.Place), (ended.Outcome.ExitCode, ended.Outcome.Untold?.Place));
        Assert.Equal(
            $"Worktree 'wt' was not deleted: the removal of the copies kept in it stopped part way. {KnownCauses.Refusal(place).Message} "
            + "Nothing else of the worktree was removed: once that is put right, run 'dssharness delete-worktree wt' again to delete it.",
            ended.Outcome.Message);
        Assert.Equal(
            [
                $"removed 1 mutation worker(s) kept in it, {DiskSpace.Size(size)}: '{first}'",
                .. before is null ? Array.Empty<string>() : [$"removed 1 leg copy(ies) kept in it, {DiskSpace.Size(copySize)}: '{before}'"],
                .. met == "worker"
                    ? Array.Empty<string>()
                    : [$"left the leg copy '{next}' kept in it: {LocalSyncTransport.StoppedPartWay}; 'dssharness delete-worktree wt' removes it once nothing stops it"],
            ],
            ended.Outcome.Details ?? []);
        Assert.Equal((true, false, true), (Directory.Exists(created.Path), Directory.Exists(first), Directory.Exists(going)));
        Assert.False(before is not null && Directory.Exists(before));
    }

    /// <summary>
    /// An interruption that came as the last worker went - which the removal, with none left to reach, never saw - is
    /// still the last moment the deletion can stop cleanly: it says the worker that went, and the worktree is whole.
    /// </summary>
    [Fact]
    public async Task AnInterruptionAsTheLastWorkerGoes_StopsTheDeletionThere_SayingWhichWent()
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var only = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var size = harness.FileSystem.DirectorySize(only);
        var disk = new InterruptsOnceRemoved(harness.FileSystem, only, interruption);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var stopped = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.Equal(HarnessExit.Cancelled, stopped.Outcome.ExitCode);
        Assert.Equal(
            "Deleting worktree 'wt' was interrupted as the copies kept in it were being removed. Nothing else of the worktree was removed: "
            + "run 'dssharness delete-worktree wt' again to delete it.",
            stopped.Outcome.Message);
        Assert.Equal([$"removed 1 mutation worker(s) kept in it, {DiskSpace.Size(size)}: '{only}'"], stopped.Outcome.Details ?? []);
        Assert.True(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(only));
    }

    /// <summary>
    /// An interruption that came once the workers had been asked about and before any had gone is the command's own, as
    /// one that came while they were asked about is: nothing went, so there is nothing to say first.
    /// </summary>
    [Fact]
    public async Task AnInterruptionBeforeAnyWorkerHasGone_IsTheCommandsOwn_WithNothingRemoved()
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);

        // Weighed once as the workers are asked about, and again as they are listed to be removed.
        var disk = new InterruptsOnceWeighedAgain(harness.FileSystem, worker, interruption);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: interruption.Token));

        Assert.True(interruption.IsCancellationRequested);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(worker));
    }

    /// <summary>
    /// A worktree whose directory is gone and whose record git still holds has what it was made from forgotten with the
    /// record: left behind, it would answer for a later worktree of the same name.
    /// </summary>
    [Fact]
    public async Task DeleteAsync_ClearingARecordWhoseDirectoryIsGone_ForgetsWhatTheWorktreeWasMadeFrom()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);
        Assert.False(string.IsNullOrWhiteSpace((await BaseCommitAsync()).StandardOutput), "the worktree's base commit was never recorded");

        harness.FileSystem.DeleteDirectory(created.Path);

        var cleared = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(cleared.Succeeded, cleared.Outcome.Message);
        Assert.True(string.IsNullOrWhiteSpace((await BaseCommitAsync()).StandardOutput), "The base commit record outlived its worktree.");

        Task<DssHarness.Core.Git.GitCommandResult> BaseCommitAsync()
            => harness.GitClient.RunAsync(temp.Path, ["rev-parse", "--verify", "--quiet", WorktreeKeepalive.BasePrefix + "wt"], cancellationToken: cancellationToken);
    }

    /// <summary>
    /// A deletion its own checks refuse - evidence in the worktree, a directory that is no worktree, uncommitted work,
    /// an entry another program holds - has removed nothing: the workers kept in it go only once nothing refuses.
    /// </summary>
    [Theory]
    [InlineData("evidence", "--delete-evidence")]
    [InlineData("not a worktree", "is not a worktree")]
    [InlineData("uncommitted work", "README.md")]
    [InlineData("held", "something holds")]
    public async Task DeleteAsync_RefusedByItsOwnChecks_RemovesNoWorker(string refusedFor, string says)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(
            temp,
            new WorktreeSettings { PathBudgetReserve = Relaxed.PathBudgetReserve, PathBudgetMargin = Relaxed.PathBudgetMargin, EvidenceRoots = ["evidence"] });
        var path = HarnessFactory.WorktreePath(temp.Path, "wt");
        IFileSystem disk = harness.FileSystem;

        if (refusedFor == "not a worktree")
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "notes.txt"), "mine");
        }
        else
        {
            var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

            Assert.True(created.Succeeded, created.Outcome.Message);
        }

        switch (refusedFor)
        {
            case "evidence":
                Directory.CreateDirectory(Path.Combine(path, "evidence"));
                File.WriteAllText(Path.Combine(path, "evidence", "run.log"), "what a run left");
                break;

            case "uncommitted work":
                File.WriteAllText(Path.Combine(path, "README.md"), "modified");
                break;

            case "held":
                disk = new HoldsAFile(harness.FileSystem, Path.Combine(path, "README.md"));
                break;
        }

        var worker = await WorkerAsync(harness, Slot(path, "357e24cw-1"), cancellationToken);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var refused = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains(says, refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
        Assert.True(Directory.Exists(worker), "a deletion that was refused removed a worker kept in the worktree");
    }

    /// <summary>A disk on which another program holds one file, as Windows says of one it will not delete.</summary>
    private sealed class HoldsAFile(IFileSystem inner, string held) : PassThroughFileSystem(inner)
    {
        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
            => [new HeldEntry(held, "The process cannot access the file because it is being used by another process.")];
    }

    /// <summary>
    /// A worktree whose own removal fails once its workers are gone still says which went: they go first, and a failure
    /// that named none of them would leave nobody knowing those copies are gone.
    /// </summary>
    [Fact]
    public async Task ARemovalThatFailsOnceTheWorkersAreGone_StillSaysWhichWent()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var size = harness.FileSystem.DirectorySize(worker);
        var blind = new JunctionsUnread(harness.FileSystem);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, blind, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(blind), new RunLock(blind, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var failed = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.StartsWith("Worktree 'wt' was not deleted: ", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(worker));
        Assert.Equal([$"removed 1 mutation worker(s) kept in it, {DiskSpace.Size(size)}: '{worker}'"], failed.Outcome.Details ?? []);
    }

    /// <summary>A disk that will not say which directory junctions a worktree holds.</summary>
    private sealed class JunctionsUnread(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override IReadOnlyList<string> RemoveJunctions(string path) => throw new IOException("the disk would not say.");
    }

    /// <summary>
    /// What a deletion says of the workers that went is said beside whatever else it says, never in its place: the
    /// changes it discarded first, and the workers after them.
    /// </summary>
    [Fact]
    public async Task DeleteAsync_SaysTheWorkersThatWent_BesideWhatElseItSays()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        File.WriteAllText(Path.Combine(created.Path, "c.txt"), "never committed");

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var size = harness.FileSystem.DirectorySize(worker);

        var outcome = await harness.WorktreeService.DeleteAsync(
            temp.Path, "wt", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);

        var details = (outcome.Outcome.Details ?? []).ToList();
        var discarded = details.IndexOf("discarded 1 uncommitted change(s): c.txt");
        var went = details.IndexOf($"removed 1 mutation worker(s) kept in it, {DiskSpace.Size(size)}: '{worker}'");

        Assert.True(discarded >= 0 && went > discarded, string.Join(" | ", details));
    }

    /// <summary>
    /// Work past its point of no return finishes: an interruption that arrives as the worktree's own removal starts is said
    /// at once, as the deletion going on to its end, and the removal - git still at work a second later, past any grace an
    /// interruption once gave it - runs to its end, never stopped part way, git given no token the interruption cancels.
    /// The worktree is gone, and its workers are said as gone before it. Red with the interruption's grace put back.
    /// </summary>
    [Fact]
    public async Task WorkPastItsPointOfNoReturn_Finishes()
    {
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var size = harness.FileSystem.DirectorySize(worker);

        // A git slow over the worktree's own removal, interrupted as that removal starts.
        var cancellable = new List<bool>();
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeRun = arguments =>
            {
                if (arguments is ["worktree", "remove", ..])
                {
                    interruption.Cancel();
                }
            },
            RunInstead = async (arguments, token) =>
            {
                if (arguments is ["worktree", "remove", ..])
                {
                    cancellable.Add(token.CanBeCanceled);
                    await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
                }

                return null;
            },
        };
        var service = new WorktreeService(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);

        var deleted = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal([false], cancellable);
        Assert.False(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(worker));
        Assert.Contains($"removed 1 mutation worker(s) kept in it, {DiskSpace.Size(size)}: '{worker}'", deleted.Outcome.Details ?? []);
        Assert.Contains(
            "delete-worktree: WARN - Deleting worktree 'wt' is past its point of no return and goes on to its end; a second interruption "
            + "ends it at once and may leave it half done",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Mutation workers that cannot be looked for keep their worktree, nothing of it removed, whatever kept them from
    /// being: the disk or this user's rights, said naming the slot that could not be looked in, or a refusal of the
    /// transport's own. Forced, the worktree goes with them in it, which is said.
    /// </summary>
    [Theory]
    [InlineData("the disk")]
    [InlineData("denied")]
    [InlineData("refused")]
    public async Task WorkersThatCannotBeLookedFor_KeepTheirWorktree_UnlessForced(string keptBy)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        IFileSystem blind = keptBy == "refused"
            ? new CannotWeigh(harness.FileSystem, worker, new HarnessException(HarnessExit.CommandFailed, "the disk would not say."))
            : new CannotList(harness.FileSystem, Path.Combine(created.Path, HarnessLayout.MutationsDirectoryName), denied: keptBy == "denied");
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, blind, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(blind), new RunLock(blind, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);
        var why = keptBy == "refused" ? "the disk would not say" : $"'{Path.Combine(created.Path, HarnessLayout.MutationsDirectoryName)}' could not be looked in: the disk would not say";

        var failed = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        // A file failure the harness met is said in its own code, a refusal of the transport's own in its: never 20 for both.
        Assert.Equal(keptBy == "refused" ? HarnessExit.CommandFailed : HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.Equal(
            $"The copies kept in worktree 'wt' could not be removed: {why}. Nothing of the worktree "
            + "was removed: put that right and try again, or pass --force to delete the worktree with them in it.",
            failed.Outcome.Message);
        Assert.True(Directory.Exists(created.Path));

        var forced = await service.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.False(Directory.Exists(worker));
        Assert.Contains($"the mutation workers kept in it could not be looked for, and went with it: {why}", forced.Outcome.Details ?? []);
    }

    /// <summary>
    /// A deletion of a worktree gone already, of which git holds no record either - its directory and git's record both
    /// removed by hand - still writes: it forgets the commit the tree stood on. What its caller decides at the deletion (its
    /// taking, delete-agent's sweep) comes once, right before that write, even though the deletion then answers that no
    /// worktree goes by the name - never a write made with the caller never asked. Red where the gone-already branch takes
    /// its first write without asking it (WorktreeService.DeleteAsync).
    /// </summary>
    [Fact]
    public async Task AWorktreeGoneWithNoRecordOfGits_AsksItsCallersTakingOnce_RightBeforeItForgetsTheCommitItStoodOn()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        harness.FileSystem.DeleteDirectory(created.Path);
        _ = await harness.RunGitAsync(temp.Path, ["worktree", "prune"], cancellationToken);
        var kept = Path.Combine(temp.Path, ".git", WorktreeKeepalive.BaseRef("wt"));
        var keptAtEachTaking = new List<bool>();

        Assert.True(File.Exists(kept), "the commit the tree stood on is kept alive before the deletion");

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, taking: () => keptAtEachTaking.Add(File.Exists(kept)), cancellationToken: cancellationToken);

        Assert.Equal((HarnessExit.Refused, "No worktree named 'wt'."), (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        Assert.Equal([true], keptAtEachTaking);
        Assert.Null(await harness.GitClient.ResolveCommitAsync(temp.Path, WorktreeKeepalive.BaseRef("wt"), cancellationToken));
    }

    /// <summary>
    /// A deletion of a worktree whose directory was removed by hand while git still records it clears git's record, so the
    /// name can be used again, and asks what its caller decides at the deletion (its taking, delete-agent's sweep) once,
    /// right before that clearing - git's record still there as it is asked - never a write made with the caller never
    /// asked, and never asked again once the record is cleared. Red where the clearing of git's record takes its first write
    /// without asking it (WorktreeService.ClearRecordAsync).
    /// </summary>
    [Fact]
    public async Task AWorktreeGoneWhoseRecordGitStillKeeps_AsksItsCallersTakingOnce_RightBeforeGitClearsIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        harness.FileSystem.DeleteDirectory(created.Path);
        var records = Path.Combine(temp.Path, ".git", "worktrees");
        bool Recorded() => Directory.Exists(records) && Directory.EnumerateDirectories(records).Any();
        var recordedAtEachTaking = new List<bool>();

        Assert.True(Recorded(), "git still records the worktree before the deletion");

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, taking: () => recordedAtEachTaking.Add(Recorded()), cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal("removed worktree 'wt'", deleted.Outcome.Message);
        Assert.Equal([true], recordedAtEachTaking);
        Assert.False(Recorded(), "git still records the worktree after its deletion");
        Assert.Null(await harness.GitClient.ResolveCommitAsync(temp.Path, WorktreeKeepalive.BaseRef("wt"), cancellationToken));
    }

    /// <summary>Claims in which a sweep holds <paramref name="worker"/> from the second time it is asked about: one that took it meanwhile.</summary>
    private sealed class TakenOnceAsked(string worker, string holder) : ICopyClaims
    {
        private int _asked;

        public WorkerLeft? Keeping(HostCopyFound copy) => WorkerLeft.Keeping(copy, ()
            => string.Equals(Path.GetFullPath(copy.Path), Path.GetFullPath(worker), StringComparison.OrdinalIgnoreCase) && _asked++ > 0 ? new CopyHolder(holder, Claim: null) : null);

        public void Forget(string copy)
        {
        }

        public KeptCopy Copy => KeptCopy.Worker;

        public string SaidHeld(string holder) => MutationWorkers.SaidHeld(holder);

        public bool Names(string name) => MutationWorkers.Named(name) is not null;
    }

    /// <summary>A disk that will not say what one directory holds, raising <paramref name="raised"/> where it is asked.</summary>
    private sealed class CannotWeigh(IFileSystem inner, string directory, Exception raised) : PassThroughFileSystem(inner)
    {
        public override long DirectorySize(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase)
                ? throw raised
                : base.DirectorySize(path);
    }

    /// <summary>Where the mutation worker <paramref name="name"/> of <paramref name="tree"/> is kept: in the tree's slot for them.</summary>
    private static string Slot(string tree, string name) => HarnessLayout.InSlot(tree, HarnessLayout.MutationsDirectoryName, name);

    /// <summary>
    /// The copies of a worktree its legs work in go with it, removed before anything of the worktree is looked through: a
    /// copy a run holds keeps the worktree, saying who, as a worker a sweep holds does, and a refusal removes nothing -
    /// a copy no run holds included. Forced, they go with the worktree, the held one said.
    /// </summary>
    [Fact]
    public async Task TheLegCopiesKeptInAWorktree_GoWithIt_AndOneARunHoldsKeepsIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var free = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        var held = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24d"), cancellationToken);
        var run = RunId.New();

        await using var taken = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            new LockRequest { Host = HostId.Local.ToString(), Tree = held, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" },
            cancellationToken);

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'wt' was not deleted: a leg copy kept in it is in use - '{held}': a run still running holds it: ",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Contains($"run {run.Value}", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(held));
        Assert.True(Directory.Exists(free), "a refusal removes nothing, a copy no run holds included");

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.Contains(
            forced.Outcome.Details ?? [],
            line => line.StartsWith($"the leg copy '{held}' kept in it went with it, forced: a run still running holds it: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A run at work in the worktree itself - not in a copy kept in it - keeps it: refused (13) naming the run and the tree,
    /// nothing removed, what the caller decides right before the first removal never decided, and the measure of the deletion
    /// and the question of what is held say the same. So does a sweep of it that has made no worker yet, whose key is kept
    /// inside it. Forced, it goes, the run said. Red where the deletion asks nothing of the worktree's own run lock, or asks it
    /// as a build would, which meets nothing kept inside (WorktreeService.OwnTree).
    /// </summary>
    /// <param name="sweeps">Whether a sweep of the worktree holds its workers' key, rather than a test the worktree.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunAtWorkInTheWorktree_KeepsIt_NamingTheRunAndTheTree_AndForcedItGoesWithTheRunSaid(bool sweeps)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var free = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        var run = RunId.New();
        var holds = sweeps
            ? MutationWorkers.SweepLock(HostId.Local, created.Path, new VariantKey("x86_64", "gcc", "debug", null), run, "check-mutations")
            : Testing(created.Path, run);

        await using var held = await harness.RunLock.AcquireAsync(layout, holds, cancellationToken);

        var said = harness.RunLock.HeldBy(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0])!;
        var decided = false;

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, taking: () => decided = true, cancellationToken: cancellationToken);
        var measured = await harness.WorktreeService.MeasureDeletionAsync(temp.Path, "wt", deleteEvidence: false, discardUncommitted: false, asItsAgent: false, cancellationToken);
        var line = Assert.Single((await harness.WorktreeService.CopiesHeldAsync("wt", layout, created.Path, cancellationToken: cancellationToken)).Lines);

        Assert.Contains($"run {run.Value}", said, StringComparison.Ordinal);
        Assert.Contains($"'{created.Path}' on local is held by ", said, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.Refused, OutcomeCause.LockHeld, $"Worktree 'wt' was not deleted: {said} Wait for it to end, or pass --force to delete the worktree under it. Nothing was removed."),
            (refused.Outcome.ExitCode, refused.Outcome.Cause, refused.Outcome.Message));
        Assert.Equal([$"a run or a sweep is at work in the worktree: {said.TrimEnd('.')}"], refused.Outcome.Details);
        Assert.Equal((refused.Outcome.ExitCode, refused.Outcome.Cause, refused.Outcome.Message), (measured!.ExitCode, measured.Cause, measured.Message));
        Assert.Equal((refused.Outcome.Details![0], created.Path), (line.Line, line.HeldPath));
        Assert.False(decided);
        Assert.True(Directory.Exists(free), "a deletion refused at the worktree's own lock has removed nothing, its free copies included");

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.Contains($"{line.Line}; --force deletes it all the same", forced.Outcome.Details ?? []);
        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A run that takes the worktree once its deletion has asked for one and before anything goes keeps it as one met at the
    /// asking does: refused (13) in the same words, nothing removed. Red where the deletion only asks who holds the worktree and
    /// never takes it.
    /// </summary>
    [Fact]
    public async Task ARunThatTakesTheWorktreeOnceItWasAskedFor_KeepsIt_NothingRemoved()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = RunId.New();
        HeldLock? held = null;
        var disk = new OnceAskedWhatHoldsIt(harness.FileSystem, () => held = harness.RunLock.AcquireAsync(layout, Testing(created.Path, run), cancellationToken).GetAwaiter().GetResult());

        var refused = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        await using var taken = held!;
        var said = harness.RunLock.HeldBy(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0])!;

        Assert.Contains($"run {run.Value}", said, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.Refused, OutcomeCause.LockHeld, $"Worktree 'wt' was not deleted: {said} Wait for it to end, or pass --force to delete the worktree under it. Nothing was removed."),
            (refused.Outcome.ExitCode, refused.Outcome.Cause, refused.Outcome.Message));
        Assert.True(File.Exists(Path.Combine(created.Path, ".git")));
    }

    /// <summary>
    /// What letting the lock file go meets as a deletion asks for a worktree a run holds - the claim of its take left at its
    /// place - is said beside whatever the deletion comes to: its refusal (13, the run named, nothing removed) and, forced,
    /// the deletion done over that run, which then ends in that failure's code (16), never 0 with the claim unsaid. Red where
    /// the forced answer of the take drops what it met (WorktreeService.TakenAsync).
    /// </summary>
    /// <param name="force">Whether the deletion is forced: a run holds the worktree before it starts; not forced, one takes it once every check has passed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AClaimLeftAsTheLockOfAHeldWorktreeIsLetGo_IsSaidBesideWhatTheDeletionCameTo_ForcedOrNot(bool force)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = RunId.New();
        var held = force ? await harness.RunLock.AcquireAsync(layout, Testing(created.Path, run), cancellationToken) : null;

        // The take of the lock file is the deletion's first claim: that one alone stays as it is let go. Not forced, the run
        // takes the worktree at the last check, so the take meets it.
        var claims = 0;
        var disk = new OnceAskedWhatHoldsIt(
            new SystemsClaimTests.Unremoved(harness.FileSystem) { Leaves = () => ++claims == 1 },
            () => held = harness.RunLock.AcquireAsync(layout, Testing(created.Path, run), cancellationToken).GetAwaiter().GetResult());

        var answered = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: force, deleteEvidence: false, cancellationToken: cancellationToken);

        await using var taken = held!;
        var said = harness.RunLock.HeldBy(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0])!;
        var left = SystemsClaimTests.LeftSaid(layout.LockFile);

        Assert.Contains($"run {run.Value}", said, StringComparison.Ordinal);

        if (force)
        {
            Assert.Equal((HarnessExit.FileFailed, KnownCauses.Then("removed worktree 'wt'", left)), (answered.Outcome.ExitCode, answered.Outcome.Message));
            Assert.Contains($"a run or a sweep is at work in the worktree: {said.TrimEnd('.')}; --force deletes it all the same", answered.Outcome.Details ?? []);
            Assert.False(Directory.Exists(created.Path));

            // Done all the same: whoever deletes the worktree as part of its own work reads it so, and says the claim beside that.
            Assert.Equal(left, answered.MetOnceDone?.Message);
        }
        else
        {
            Assert.Equal(
                (HarnessExit.Refused, OutcomeCause.LockHeld, KnownCauses.Then($"Worktree 'wt' was not deleted: {said} Wait for it to end, or pass --force to delete the worktree under it. Nothing was removed.", left)),
                (answered.Outcome.ExitCode, answered.Outcome.Cause, answered.Outcome.Message));
            Assert.True(File.Exists(Path.Combine(created.Path, ".git")));
            Assert.Null(answered.MetOnceDone);
        }
    }

    /// <summary>
    /// What letting the lock file go meets as a forced deletion takes a worktree a run holds - the claim of its take left at its
    /// place - is raised beside whatever then ends the deletion with no answer, by the one way out of work done under a lock
    /// (RunLockHandle.WhileHeldAsync): an interruption before any copy went, and a place that could not be told, each kept
    /// whole with the claim met beside it, never lost to it. Red where only an answer is said with what the take met
    /// (WorktreeService.DeletionAsync).
    /// </summary>
    /// <param name="interrupted">Whether the deletion is interrupted, or ends at a place that could not be told.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AClaimLeftAsAForcedDeletionTakesAHeldWorktree_IsRaisedBesideWhatEndsIt_InterruptedOrUntold(bool interrupted)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        await using var held = await harness.RunLock.AcquireAsync(layout, Testing(created.Path, RunId.New()), cancellationToken);

        // The take of the lock file is the deletion's first claim: that one alone stays as it is let go.
        var claims = 0;
        var disk = new SystemsClaimTests.Unremoved(harness.FileSystem) { Leaves = () => ++claims == 1 };
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var untold = new UntoldPathException(created.Path, temp.Path, UntoldPast.Why);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => Over(harness, disk).DeleteAsync(
            temp.Path,
            "wt",
            force: true,
            deleteEvidence: false,
            taking: interrupted ? stop.Cancel : () => throw untold,
            cancellationToken: stop.Token));

        var kept = KnownCauses.KeptBeside(raised);

        Assert.NotNull(kept);
        Assert.Equal(SystemsClaimTests.LeftSaid(layout.LockFile), kept.Met.Message);

        if (interrupted)
        {
            Assert.Equal((typeof(OperationCanceledException), stop.Token), (kept.End.GetType(), ((OperationCanceledException)kept.End).CancellationToken));
        }
        else
        {
            Assert.Same(untold, kept.End);
        }

        Assert.True(File.Exists(Path.Combine(created.Path, ".git")), "nothing of the worktree was removed");
    }

    /// <summary>
    /// The deletion holds the worktree as the removal it is for as long as it goes: from before what the caller decides, a run
    /// asking for the worktree, or for anything kept in it, is refused naming the deletion - whose own hold keeps none of the
    /// leg copies it removes - and it is given up once the worktree has gone. Red where nothing is taken, or the deletion's own
    /// hold keeps a copy of its own from it (LockRequest.Within).
    /// </summary>
    [Fact]
    public async Task ADeletionHoldsTheWorktreeWhileItGoes_RemovesItsCopiesUnderThatHold_AndGivesItUp()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var copy = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        LockRequest[] asked = [Testing(created.Path, RunId.New()), Testing(copy, RunId.New())];
        IReadOnlyList<string?> whileItGoes = [];

        var deleted = await harness.WorktreeService.DeleteAsync(
            temp.Path,
            "wt",
            force: false,
            deleteEvidence: false,
            taking: () => whileItGoes = harness.RunLock.HeldByEach(layout, asked),
            cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal(2, whileItGoes.Count);
        Assert.All(whileItGoes, said => Assert.Contains($"running '{WorktreeService.DeleteCommand}'", said, StringComparison.Ordinal));
        Assert.Equal([null, null], harness.RunLock.HeldByEach(layout, asked));
        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A leg of this machine's that works in a copy kept in the worktree's leg slot takes that copy in the repository's run
    /// lock, as every run of this machine does (LegRunPlan.BuildLock), so one sent there while the worktree is being deleted -
    /// once its checks have passed, its leg copies gone or going - is refused (refused-locked, 13) naming the deletion, and
    /// makes nothing there the deletion's removal of the worktree could take from under it. Red where the deletion holds the
    /// worktree as a build would, which meets nothing kept inside it (WorktreeService.OwnTree), or holds it not at all.
    /// </summary>
    [Fact]
    public async Task ALegSentIntoACopyKeptInAWorktreeBeingDeleted_IsRefusedNamingTheDeletion()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var copy = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        var leg = PlacedLeg.BuildLock(HostId.Local, copy, new VariantKey("x86_64", "gcc", "debug", null), RunId.New(), "build");
        LoneLockAttempt? sent = null;

        var deleted = await harness.WorktreeService.DeleteAsync(
            temp.Path,
            "wt",
            force: false,
            deleteEvidence: false,
            taking: () => sent = harness.RunLock.TryAcquireAsync(layout, leg, cancellationToken).GetAwaiter().GetResult(),
            cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.NotNull(sent);
        Assert.Null(sent.Handle);
        Assert.Contains($"running '{WorktreeService.DeleteCommand}'", sent.HeldBy, StringComparison.Ordinal);
        Assert.False(Directory.Exists(created.Path));
        Assert.Null(harness.RunLock.HeldBy(layout, leg));
    }

    /// <summary>
    /// Each arm of what becomes of a copy a host keeps in a worktree as the worktree is deleted, asked of the dry run and of
    /// the --apply alike, its exit code and its line said whole. What the dry run reads of the copy - a marker that does not
    /// read, what is aside of it in the way, files that cannot be counted, a leg copy kept in it that a run holds, a record of
    /// the places of hosts' copies that does not read - keeps the worktree in the dry run as in the --apply, with the same
    /// words and code. What changes only once the checks have passed - its marker damaged, gone or unreadable as the removal
    /// reads it again, the record of the places unreadable as the removal comes to hold the tree, its move aside refused, the
    /// removal stopped part way - passes the dry run and is said by the --apply alone, a place that cannot be asked in the
    /// words the dry run says it in (WorkerLeft.Untold, the one maker of that line); a copy the harness took over, or one
    /// whose marker went, is somebody's and goes with the worktree, said so. Each arm is red where its branch of the removal
    /// is taken out (LocalSyncTransport.RemoveHostCopiesInTreeAsync).
    /// </summary>
    /// <param name="arm">How the copy stands.</param>
    /// <param name="measureOnly">Whether it is the dry run, or the --apply.</param>
    [Theory]
    [MemberData(nameof(HostCopyArms))]
    public async Task EachArmOfAHostCopyKeptInAWorktree_IsSaidAlikeByTheDeletionsDryRunAndItsApply(string arm, bool measureOnly)
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = Path.Combine(created.Path, "hosts", "repo");
        var marker = HarnessLayout.SyncedCopyMarkerIn(copy);

        if (arm == "taken over")
        {
            await harness.LocalTransport.CreateRootAsync(copy, CopyMark.AdoptionStopped, cancellationToken);
            File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        }
        else
        {
            await HostCopyAsync(harness, copy, cancellationToken);
        }

        IFileSystem disk = harness.FileSystem;
        HeldLock? hold = null;
        var leg = HarnessLayout.InSlot(copy, HarnessLayout.LegsDirectoryName, "357e24c");
        var late = new MarkerAfterChecks(harness.FileSystem, marker, arm);
        var places = new PlacesUnread(harness.FileSystem, harness.HostCopyRecord());

        switch (arm)
        {
            case "marker unread":
                File.WriteAllText(marker, "{ not a marker");
                break;
            case "aside in the way":
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(RemovalAside.Of(copy)).FullName, "note.txt"), "somebody's");
                break;
            case "uncounted":
                disk = new CannotWeigh(harness.FileSystem, copy, new IOException("the disk would not say."));
                break;
            case "leg copy held":
                await harness.LocalTransport.CreateRootAsync(leg, CopyMark.Complete, cancellationToken);
                hold = await harness.RunLock.AcquireAsync(new HarnessLayout(leg, leg), LegCopies.Whole(leg, "build"), cancellationToken);
                break;
            case "move refused":
                disk = new RefusesToMoveAside(harness.FileSystem, Path.GetFileName(RemovalAside.Of(copy)));
                break;
            case "stopped":
                disk = new InterruptsOnceRemoved(harness.FileSystem, RemovalAside.Of(copy), interruption, partWay: true);
                break;
            case "marker damaged at removal" or "marker gone at removal" or "marker unreadable at removal":
                disk = late;
                break;
            case "places record unread":
                places.Armed = true;
                disk = places;
                break;
            case "places record unread at removal":
                disk = places;
                break;
        }

        var service = Over(harness, disk);
        var again = "'dssharness delete-worktree wt'";
        var fix = "Put that right and try again, or pass --force to delete the worktree with that copy in it.";

        // Who holds a place in it told by nothing: the force offered says what it would go past.
        var unruled = $"{fix.TrimEnd('.')}, though a sync writing there could not be ruled out.";
        var unreadWhy = arm == "marker unread"
            ? WorktreeReports.LeftFor(await harness.LocalTransport.ReadMarkerAsync(copy, cancellationToken: cancellationToken))!.Value.Why
            : null;
        var holder = hold is null ? null : harness.RunLock.HeldBy(new HarnessLayout(leg, leg), LegCopies.Whole(leg, "build"));
        CommandOutcome? outcome = measureOnly
            ? await service.MeasureDeletionAsync(temp.Path, "wt", deleteEvidence: false, discardUncommitted: false, asItsAgent: false, cancellationToken)
            : (await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, taking: () => late.Armed = places.Armed = true, cancellationToken: interruption.Token)).Outcome;

        if (hold is not null)
        {
            await hold.DisposeAsync();
        }

        // What the removal said of the marker it read again, as its marker reads now.
        var damagedWhy = arm == "marker damaged at removal" && !measureOnly
            ? WorktreeReports.LeftFor(await harness.LocalTransport.ReadMarkerAsync(copy, cancellationToken: cancellationToken))!.Value.Why
            : null;
        var unreadableWhy = $"its marker cannot be read: '{marker}' records how '{copy}' came to be, and the disk would not give it: the disk would not "
            + "read it. Nothing was changed; run this again once it can be read. Keep the file: nothing says it is damaged, and it is what tells a "
            + "copy this tool made from a checkout it would be deleting into";
        var asideWhy = $"'{RemovalAside.Of(copy)}', where its removal moves it first, is in the way: nothing there says the harness made it, so it is yours "
            + "to remove; move or remove that directory, then ask again";
        var movedWhy = $"'{copy}' could not be removed: the disk would not move it. Nothing of it was, and asking again removes it once nothing holds it";
        var legWhy = $"a leg copy kept in it is in use - '{leg}': a run still running holds it: {holder?.TrimEnd('.')}";
        var placesWhy = $"The record of the holds on hosts' copies '{Path.GetFullPath(harness.HostCopyRecord())}' could not be read: the disk "
            + "would not read it. Until it can be, one run cannot be told from another";

        // Kept, in the code, the words of why and the line of the copy left, alike in the dry run and the --apply; or nothing.
        (int Code, string Message, string[] Details)? expected = (arm, measureOnly) switch
        {
            ("marker unread", _) => Kept(HarnessExit.Refused, unreadWhy!, $"{unreadWhy}. {fix} Nothing was removed."),
            ("aside in the way", _) => Kept(HarnessExit.Refused, asideWhy, $"'{copy}': {asideWhy}. {fix} Nothing was removed."),
            ("uncounted", _) => Kept(HarnessExit.FileFailed, "what it holds could not be measured: the disk would not say", $"'{copy}': what it holds could not be measured: the disk would not say. {fix} Nothing was removed."),
            ("leg copy held", _) => (
                HarnessExit.Refused,
                $"Worktree 'wt' was not deleted: a host copy kept in it is in use - '{copy}': {legWhy}. Wait for it to end, or pass --force to delete the worktree with that copy in it. Nothing was removed.",
                [$"left the host copy '{copy}' kept in it: {legWhy}; {again} removes it once nothing holds it"]),
            ("places record unread", _) => Kept(HarnessExit.FileFailed, placesWhy, $"'{copy}': {placesWhy}. {unruled} Nothing was removed."),
            (_, true) => null,
            ("places record unread at removal", _) => Kept(HarnessExit.FileFailed, placesWhy, $"'{copy}': {placesWhy}. {unruled} Nothing of the worktree was removed."),
            ("marker damaged at removal", _) => Kept(HarnessExit.Refused, damagedWhy!, $"{damagedWhy}. {fix} Nothing of the worktree was removed."),
            ("marker unreadable at removal", _) => Kept(HarnessExit.FileFailed, unreadableWhy, $"{unreadableWhy}. {fix} Nothing of the worktree was removed."),
            ("move refused", _) => Kept(HarnessExit.FileFailed, movedWhy, $"{movedWhy}. {fix} Nothing of the worktree was removed."),
            ("stopped", _) => (
                HarnessExit.Cancelled,
                "Deleting worktree 'wt' was interrupted as the copies kept in it were being removed. Nothing else of the worktree was removed: run "
                + $"{again} again to delete it.",
                [$"left the host copy '{copy}' kept in it: its removal was stopped part way, and asking again finishes it; {again} removes it once nothing stops it"]),
            _ => (HarnessExit.Success, "removed worktree 'wt'", [created.Path, $"'{copy}', named as a host copy though nothing says the harness made it, went with it"]),
        };

        Assert.Equal(expected, outcome is null ? null : (outcome.ExitCode, outcome.Message, (outcome.Details ?? []).ToArray()));
        Assert.Equal(expected is not { Code: HarnessExit.Success }, Directory.Exists(created.Path));

        if (Directory.Exists(created.Path) && arm != "stopped")
        {
            Assert.True(File.Exists(Path.Combine(copy, "main.c")), "a copy kept is left whole");
        }

        // A copy left by its removal: the refusal that names it, and its line.
        (int, string, string[]) Kept(int code, string why, string said)
            => (code, $"Worktree 'wt' was not deleted: a host copy kept in it could not be removed - {said}", [$"left the host copy '{copy}' kept in it: {why}; {again} removes it once nothing stops it"]);
    }

    /// <summary>The arms of <see cref="EachArmOfAHostCopyKeptInAWorktree_IsSaidAlikeByTheDeletionsDryRunAndItsApply"/>, each asked of the dry run and the --apply.</summary>
    public static TheoryData<string, bool> HostCopyArms()
    {
        var arms = new TheoryData<string, bool>();

        foreach (var arm in new[] { "marker unread", "aside in the way", "uncounted", "taken over", "leg copy held", "move refused", "stopped", "marker damaged at removal", "marker gone at removal", "marker unreadable at removal", "places record unread", "places record unread at removal" })
        {
            arms.Add(arm, true);
            arms.Add(arm, false);
        }

        return arms;
    }

    /// <summary>
    /// A copy a host keeps that lies in the worktree - a host's repositoryPath naming a directory of it, as nothing refuses - is
    /// held by a run another machine sent through the copy's own lock alone, which no lock of the repository's names: such a
    /// run keeps the worktree (13), the copy and the run named, nothing removed, and the question of what is held says the
    /// same; one that takes it once the checks have passed keeps it as well, the copy left; once nothing holds it, it goes
    /// before the worktree, as a host removes one, and is said. Red where the deletion asks only its mutation workers and its
    /// leg copies (WorktreeService.RemoveCopiesAsync), and the worktree goes from under the run, or where the copy goes with
    /// the worktree rather than as a host removes one (LocalSyncTransport.RemoveCopyAsync).
    /// </summary>
    [Fact]
    public async Task AHostCopyKeptInAWorktree_ARunHolds_KeepsIt_AndOnceFreeGoesBeforeIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = RunId.New();
        var hold = await harness.RunLock.AcquireAsync(new HarnessLayout(copy, copy), LegCopies.Whole(copy, "build") with { RunId = run }, cancellationToken);

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var asked = await harness.WorktreeService.CopiesHeldAsync("wt", layout, created.Path, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'wt' was not deleted: a host copy kept in it is in use - '{copy}': a run still running holds it: ",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Contains($"run {run.Value}", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "a refusal removes nothing");

        var line = Assert.Single(asked.Lines);

        Assert.Equal((copy, true), (line.HeldPath, line.Line.StartsWith($"left the host copy '{copy}' kept in it: a run still running holds it: ", StringComparison.Ordinal)));
        Assert.Contains($"run {run.Value}", line.Line, StringComparison.Ordinal);

        await hold.DisposeAsync();

        // A run that takes it once the checks have passed keeps it as well: the copy goes only as a host removes one.
        var meanwhile = RunId.New();
        var taken = await harness.WorktreeService.DeleteAsync(
            temp.Path,
            "wt",
            force: false,
            deleteEvidence: false,
            taking: () => hold = harness.RunLock.AcquireAsync(new HarnessLayout(copy, copy), LegCopies.Whole(copy, "build") with { RunId = meanwhile }, cancellationToken).GetAwaiter().GetResult(),
            cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, taken.Outcome.ExitCode);
        Assert.Contains($"run {meanwhile.Value}", taken.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "a copy a run took meanwhile is left");

        await hold.DisposeAsync();

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var said = Assert.Single(deleted.Outcome.Details ?? [], detail => detail.StartsWith("removed ", StringComparison.Ordinal));

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal((true, true), (said.StartsWith("removed 1 host copy(ies) kept in it, ", StringComparison.Ordinal), said.EndsWith($": '{copy}'", StringComparison.Ordinal)));
        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A run that takes a host copy kept in the worktree once the deletion's checks have passed - one the harness took over,
    /// which goes with the worktree and is never moved - keeps the worktree (13) with nothing of the copy removed: the removal
    /// asks the copy's own lock for it again as it comes to the copy. Red where a taken-over copy is not asked so
    /// (LocalSyncTransport.RemoveHostCopiesInTreeAsync), which lets the worktree, and the run's files with it, go.
    /// </summary>
    [Fact]
    public async Task ARunTakingATakenOverHostCopyInAWorktreeAfterItsChecks_KeepsTheWorktree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);
        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.AdoptionStopped, cancellationToken);

        var meanwhile = RunId.New();
        IAsyncDisposable? hold = null;
        var taken = await harness.WorktreeService.DeleteAsync(
            temp.Path,
            "wt",
            force: false,
            deleteEvidence: false,
            taking: () => hold = harness.RunLock.AcquireAsync(new HarnessLayout(copy, copy), LegCopies.Whole(copy, "build") with { RunId = meanwhile }, cancellationToken).GetAwaiter().GetResult(),
            cancellationToken: cancellationToken);

        await hold!.DisposeAsync();

        Assert.Equal(HarnessExit.Refused, taken.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'wt' was not deleted: a host copy kept in it is in use - '{copy}': a run still running holds it: ",
            taken.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Contains($"run {meanwhile.Value}", taken.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "a copy a run took meanwhile is left");
        Assert.Null(harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName)));
    }

    /// <summary>
    /// A run that would take a host copy kept in a worktree once the worktree's deletion has passed the copies - one the
    /// harness took over, which goes with the worktree - is refused, naming the deletion: the deletion holds the worktree
    /// itself in the record of the places of hosts' copies until it has gone, and a take of a host copy's own lock
    /// reads that record, so no run another machine sends starts in a copy that is going - one given --force-lock neither, as a
    /// removal under way is no lock its holder left. Red where a take of a host copy's own lock reads no removal of its place
    /// (RunLock.RemovalsRead), forces one away, or the deletion holds no place of the worktree (LocalSyncTransport.TreeHeldAsync):
    /// the run then takes the copy, and the worktree's removal deletes its files under it.
    /// </summary>
    [Fact]
    public async Task ARunTakingAHostCopyInAWorktreeOnceItsDeletionPassedTheCopies_IsRefusedNamingTheDeletion()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);
        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.AdoptionStopped, cancellationToken);

        var run = RunId.New();
        var met = new List<LoneLockAttempt>();

        // Asked as a run with no --force-lock asks, and as one given it: a removal under way is no lock its holder left.
        var disk = new AsTheTreeGoes(harness.FileSystem, created.Path, () =>
        {
            foreach (var force in new[] { LockForce.Unoffered, LockForce.Given })
            {
                met.Add(harness.RunLock.TryAcquireAsync(new HarnessLayout(copy, copy), LegCopies.Whole(copy, "build") with { RunId = run }, force, cancellationToken).GetAwaiter().GetResult());
            }
        });

        var deleted = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal(2, met.Count);

        foreach (var taken in met)
        {
            Assert.Equal((false, true), (taken.Asked.Taken, taken.Asked.HeldBy!.StartsWith($"'{copy}' on local is held by ", StringComparison.Ordinal)));
            Assert.Contains($"running '{RunLock.RemovalCommand}'", taken.Asked.HeldBy, StringComparison.Ordinal);
        }

        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A sync's first write of a host copy anywhere in a worktree once its deletion has walked the worktree for the copies kept
    /// in it - a copy the walk could not find - is refused (13), naming the deletion, with nothing written: the deletion holds
    /// the worktree itself in the record of the places of hosts' copies, from before that walk until the worktree
    /// has gone. Red where it holds only the places of the copies the walk found (LocalSyncTransport.TreeHeldAsync): the sync
    /// then makes the copy, and the worktree's removal deletes it under the sync.
    /// </summary>
    [Fact]
    public async Task ASyncsFirstWriteOfAHostCopyInAWorktreeOnceItsDeletionWalkedIt_IsRefusedNamingTheDeletion()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = Path.Combine(created.Path, "hosts", "late");
        var met = new List<(string? Holder, int Code, string Message, bool Made)>();
        var disk = new AsTheTreeGoes(harness.FileSystem, created.Path, () =>
        {
            var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName));
            var refused = Assert.Throws<HarnessException>(() => harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken).GetAwaiter().GetResult());

            met.Add((holder, refused.ExitCode, refused.Message, Directory.Exists(copy)));
        });

        var deleted = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var (said, code, message, made) = Assert.Single(met);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.NotNull(said);
        Assert.Contains($"running '{RunLock.RemovalCommand}'", said, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.Refused, $"'{copy}' is being removed, so the repository copy is not made there again: {said} Nothing was written; sync again once that removal has ended.", false),
            (code, message, made));
        Assert.Null(harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName)));
    }

    /// <summary>
    /// A sync's first write of a host copy in a worktree made while its deletion's walk for the copies kept in it is under way
    /// is refused (13), naming the deletion, with nothing written: the deletion holds the worktree before that walk begins, so
    /// no copy is made in it unseen between the walk and the hold. Red where the walk comes before the hold
    /// (WorktreeService.RemovedAsync): the sync then makes the copy as the walk goes, and the worktree's
    /// removal deletes it under the sync.
    /// </summary>
    [Fact]
    public async Task ASyncsFirstWriteOfAHostCopyInAWorktreeAsItsDeletionWalksIt_IsRefusedNamingTheDeletion()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = Path.Combine(created.Path, "hosts", "late");
        var met = new List<(string? Holder, int Code, string Message, bool Made)>();
        var disk = new AsTheWalkBegins(harness.FileSystem, created.Path, () =>
        {
            var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName));
            var refused = Assert.Throws<HarnessException>(() => harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken).GetAwaiter().GetResult());

            met.Add((holder, refused.ExitCode, refused.Message, Directory.Exists(copy)));
        });

        var deleted = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, taking: () => disk.Armed = true, cancellationToken: cancellationToken);
        var (said, code, message, made) = Assert.Single(met);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.NotNull(said);
        Assert.Equal(
            (HarnessExit.Refused, $"'{copy}' is being removed, so the repository copy is not made there again: {said} Nothing was written; sync again once that removal has ended.", false),
            (code, message, made));
    }

    /// <summary>
    /// A disk on which, once <see cref="Armed"/> - as the deletion's checks have passed - the first hold of
    /// <paramref name="tree"/>'s directory does <paramref name="then"/> first: whatever looks into the tree for copies holds it
    /// as itself to, the walk for the host copies among them, so this comes before any copy is looked for.
    /// </summary>
    private sealed class AsTheWalkBegins(IFileSystem inner, string tree, Action then) : PassThroughFileSystem(inner)
    {
        private bool _done;

        public bool Armed { get; set; }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (Armed && !_done && string.Equals(Path.GetFullPath(directory).TrimEnd('\\', '/'), Path.GetFullPath(tree).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                _done = true;
                then();
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// A sync writing into a place in a worktree that holds no copy's marker yet - a copy's first write - as the worktree's
    /// deletion comes to hold the worktree keeps the worktree (13), named by what holds that place, with nothing of it removed:
    /// the walk finds no copy there, so the deletion says what held the worktree off. Red where what held it off is said only
    /// where a copy found names it (LocalSyncTransport.RemoveHostCopiesInTreeAsync): the deletion then removes the worktree,
    /// and the place the sync is writing with it. Forced, it is kept all the same, and no force is offered either way.
    /// </summary>
    /// <param name="force">Whether the deletion is forced.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASyncWritingAnUnmarkedPlaceInAWorktreeAsItsDeletionComesToHoldIt_KeepsTheWorktree(bool force)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        // Ignored, so only the deletion's hold of the worktree can keep it.
        File.AppendAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(temp.Path, ".git", "info")).FullName, "exclude"), "\n/hosts/\n");

        var place = Path.Combine(created.Path, "hosts", "repo");
        Directory.CreateDirectory(Path.Combine(place, "empty"));
        (WorktreeOutcome Deleted, string? Holder)? met = null;

        await harness.LocalTransport.RemoveEmptyDirectoriesAsync(
            place,
            [new PrunedDirectory("empty", Hollow: true)],
            _ => met ??= (
                harness.WorktreeService.DeleteAsync(temp.Path, "wt", force, deleteEvidence: false, cancellationToken: cancellationToken).GetAwaiter().GetResult(),
                harness.RunLock.PlaceHeldBy(LegCopies.Whole(created.Path, RunLock.RemovalCommand))),
            cancellationToken);

        Assert.NotNull(met);

        var (deleted, holder) = met.Value;

        Assert.NotNull(holder);
        Assert.Contains($"running '{SyncService.CommandName}'", holder, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.Refused,
                $"Worktree 'wt' was not deleted: a host copy kept in it is in use - '{place}': {LegCopies.SaidHeld(holder).TrimEnd('.')}. Wait for it to end; --force does "
                + "not delete it either, as what holds a place in it holds the removal of its host copies off. Nothing of the worktree was removed."),
            (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        Assert.True(Directory.Exists(place), "the place a sync is writing is left");
    }

    /// <summary>
    /// A worktree's deletion stopped part way through the removal of a host copy kept in it, which git does not ignore, leaves
    /// the copy aside, as the stop says; run again as it says, the deletion goes - what is aside of the copy is its family's
    /// to remove, never the worktree's work, and its dry run says so alike. Red where the walk claims the copy alone, not what
    /// is aside of it (LocalSyncTransport.HostCopiesIn): git's status then lists the aside, and the deletion is refused (13)
    /// as work it would lose.
    /// </summary>
    [Fact]
    public async Task AWorktreesDeletionStoppedAsAHostCopyInItWasRemoved_GoesWhenRunAgain()
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);
        var stopped = await Over(harness, new InterruptsOnceRemoved(harness.FileSystem, RemovalAside.Of(copy), interruption, partWay: true))
            .DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.Equal(HarnessExit.Cancelled, stopped.Outcome.ExitCode);
        Assert.Equal((false, true), (Directory.Exists(copy), File.Exists(HarnessLayout.SyncedCopyMarkerIn(RemovalAside.Of(copy)))));

        var measured = await harness.WorktreeService.MeasureDeletionAsync(temp.Path, "wt", deleteEvidence: false, discardUncommitted: false, asItsAgent: false, cancellationToken);

        Assert.Null(measured);

        var again = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(again.Succeeded, again.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A deletion holds the worktree itself, with every host copy kept in it, until the worktree has gone, in this machine's
    /// record of the places of hosts' copies - never in a copy, so the hold stays as a copy is moved aside and goes, and nothing
    /// is written in one - so a sync that would make the copy there again is refused (13), naming the removal, as the deletion
    /// goes; and the hold is given up with the worktree. Red where a sync asks no removal's hold (LocalSyncTransport.WrittenAsync),
    /// and where the hold is kept in a copy, which goes aside with it (LocalSyncTransport.TreeHeldAsync).
    /// </summary>
    [Fact]
    public async Task ASyncMakingAgainAHostCopyAWorktreesDeletionMovedAside_IsRefused_UntilTheWorktreeHasGone()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);
        var aside = RemovalAside.Of(copy);
        var met = new List<(string? Holder, string Refused, bool LockInAside)>();
        var disk = new AsItGoes(harness.FileSystem, aside, () =>
        {
            var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName));
            var refused = Assert.Throws<HarnessException>(() => harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken).GetAwaiter().GetResult());

            met.Add((holder, $"{refused.ExitCode} {refused.Message}", File.Exists(new HarnessLayout(aside, aside).LockFile)));
        });

        var deleted = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);

        var (said, refusal, lockInAside) = Assert.Single(met);

        Assert.NotNull(said);
        Assert.Equal(
            $"{HarnessExit.Refused} '{copy}' is being removed, so the repository copy is not made there again: {said} Nothing was written; sync again once that removal has ended.",
            refusal);
        Assert.False(lockInAside, "the hold of the place is never kept in the copy");
        Assert.False(Directory.Exists(created.Path));
        Assert.Null(harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName)));
    }

    /// <summary>
    /// Each write a sync makes into a host copy holds the copy's place for as long as it writes, in the record of the places of
    /// hosts' copies, never in the copy: a
    /// worktree's deletion meeting it there keeps the worktree (13), the copy named in use, nothing of it removed - and once
    /// the write has ended, its hold is given up. Red where a write takes no hold (LocalSyncTransport.WrittenAsync).
    /// </summary>
    [Fact]
    public async Task AWriteASyncMakesIntoAHostCopy_HoldsItsPlace_SoADeletionMeetingItKeepsTheWorktree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);
        Directory.CreateDirectory(Path.Combine(copy, "empty"));
        WorktreeOutcome? met = null;

        await harness.LocalTransport.RemoveEmptyDirectoriesAsync(
            copy,
            [new PrunedDirectory("empty", Hollow: true)],
            _ => met ??= harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken).GetAwaiter().GetResult(),
            cancellationToken);

        Assert.NotNull(met);
        Assert.Equal(HarnessExit.Refused, met.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'wt' was not deleted: a host copy kept in it is in use - '{copy}': a run still running holds it: ",
            met.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Contains($"running '{SyncService.CommandName}'", met.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "a copy a write holds is left whole");
        Assert.False(Directory.Exists(Path.Combine(copy, "empty")));
        Assert.Null(harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, RunLock.RemovalCommand)));
        Assert.False(File.Exists(new HarnessLayout(copy, copy).LockFile), "a write holds the place outside the copy");
    }

    /// <summary>
    /// A worktree's deletion that a sync's write into one host copy kept in it holds off removes no host copy at all, forced or
    /// not: the copy written is left held by the write, every other left whole, unreached, held by what holds the removal off,
    /// and the worktree is kept (13), with no force offered - nothing would hold the other copies' places as they went, so a
    /// sync's write into one of them would go on beside its removal. A write into another copy meanwhile goes on, into the
    /// copy as it was. Red where the removal held off goes on to the copies whose places are free
    /// (LocalSyncTransport.RemoveHostCopiesInTreeAsync), and, forced, where the force goes past the hold
    /// (WorktreeService.RemovedAsync, WorkersRemoval.HeldOff).
    /// </summary>
    /// <param name="force">Whether the deletion is forced.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeletionASyncsWriteIntoOneHostCopyHoldsOff_RemovesNoHostCopy_AndKeepsTheWorktreeForcedOrNot(bool force)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var written = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "a"), cancellationToken);
        var other = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "b"), cancellationToken);
        Directory.CreateDirectory(Path.Combine(written, "empty"));
        (WorktreeOutcome Deleted, string? Holder, string? TreeHolder)? met = null;

        await harness.LocalTransport.RemoveEmptyDirectoriesAsync(
            written,
            [new PrunedDirectory("empty", Hollow: true)],
            _ =>
            {
                if (met is not null)
                {
                    return;
                }

                var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(written, RunLock.RemovalCommand));
                var treeHolder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(created.Path, RunLock.RemovalCommand));
                var deleted = harness.WorktreeService.DeleteAsync(temp.Path, "wt", force, deleteEvidence: false, cancellationToken: cancellationToken).GetAwaiter().GetResult();

                // The other copy's place is free once the deletion has ended: a write into it goes on.
                harness.LocalTransport.WriteFileAsync(other, "new.c", "int added;"u8.ToArray(), cancellationToken).GetAwaiter().GetResult();
                met = (deleted, holder, treeHolder);
            },
            cancellationToken);

        Assert.NotNull(met);

        var (outcome, said, treeSaid) = met.Value;
        var again = "'dssharness delete-worktree wt'";

        Assert.NotNull(said);
        Assert.NotNull(treeSaid);

        var heldWhy = LegCopies.SaidHeld(said).TrimEnd('.');
        var unreachedWhy = $"it was not reached, as what holds a place in '{created.Path}' holds the removal of the copies hosts keep in it off - {(force ? treeSaid : said).TrimEnd('.')}";

        Assert.Equal(
            (HarnessExit.Refused,
                $"Worktree 'wt' was not deleted: a host copy kept in it is in use - '{written}': {heldWhy}. Wait for it to end; --force does not delete it either, "
                + $"as what holds a place in it holds the removal of its host copies off. {(force ? "Nothing of the worktree was removed" : "Nothing was removed")}."),
            (outcome.Outcome.ExitCode, outcome.Outcome.Message));
        Assert.Equal(
            [
                $"left the host copy '{written}' kept in it: {heldWhy}; {again} removes it once nothing holds it",
                $"left the host copy '{other}' kept in it: {unreachedWhy}; {again} removes it once nothing holds it",
            ],
            outcome.Outcome.Details ?? []);
        Assert.Equal(
            (true, true, true, "int added;", false),
            (Directory.Exists(created.Path), File.Exists(Path.Combine(written, "main.c")), File.Exists(Path.Combine(other, "main.c")),
                File.ReadAllText(Path.Combine(other, "new.c")), Directory.Exists(RemovalAside.Of(other))));
    }

    /// <summary>
    /// A forced deletion of a worktree a sync writes a host copy in keeps the worktree (13), naming the sync, whatever keeps a
    /// family of the copies kept in it from being looked for - a directory of the worktree that cannot be looked in, met by the
    /// walk for the host copies, or the slot of the mutation workers, which is not asked at all - and removes no copy of any
    /// family; and what the worktree's own run lock answered, a run at work in it, is said first, never that --force deleted
    /// it all the same. Red where the hold is asked only as the host copies are reached, or lost with the walk that failed
    /// (WorktreeService.RemovedAsync, LocalSyncTransport.RemoveHostCopiesInTreeAsync), where the deletion held off
    /// drops what its lock answered (WorktreeService.RemovedAsync), and where the place is asked for again once held off - by a
    /// distribution that has stopped answering - to say what its take was answered (LocalSyncTransport.TreeHeldAsync).
    /// </summary>
    /// <param name="unlisted">The directory of the worktree that cannot be looked in.</param>
    /// <param name="toldOnce">Whether the record of the worktree's place can be named for its take alone, and never again.</param>
    [Theory]
    [InlineData("shut", false)]
    [InlineData("shut", true)]
    [InlineData(HarnessLayout.MutationsDirectoryName, false)]
    public async Task AForcedDeletionASyncsWriteHoldsOff_KeepsTheWorktree_WhateverKeepsItsCopiesFromBeingLookedFor(string unlisted, bool toldOnce)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var written = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "a"), cancellationToken);
        var shut = Directory.CreateDirectory(Path.Combine(created.Path, unlisted)).FullName;
        Directory.CreateDirectory(Path.Combine(written, "empty"));

        var layout = new HarnessLayout(temp.Path, temp.Path);
        await using var working = await harness.RunLock.AcquireAsync(layout, Testing(created.Path, RunId.New()), cancellationToken);
        var atWork = harness.RunLock.HeldBy(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0])!;
        var disk = new CannotList(new WalkCannotLookIn(harness.FileSystem, shut), shut, denied: false);
        var asked = 0;
        var service = Over(
            harness,
            disk,
            harness.Local(disk, new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord, _ => asked++ > 0 && toldOnce
                ? throw new DirectoryNotFoundException("the distribution stopped answering")
                : PlaceRecord.Own(harness.HostCopyRecord()))));
        (WorktreeOutcome Deleted, string? Holder)? met = null;

        await harness.LocalTransport.RemoveEmptyDirectoriesAsync(
            written,
            [new PrunedDirectory("empty", Hollow: true)],
            _ => met ??= (
                service.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken).GetAwaiter().GetResult(),
                harness.RunLock.PlaceHeldBy(LegCopies.Whole(created.Path, RunLock.RemovalCommand))),
            cancellationToken);

        Assert.NotNull(met);

        var (outcome, holder) = met.Value;

        Assert.NotNull(holder);

        var held = LegCopies.SaidHeld(holder).TrimEnd('.');
        var details = outcome.Outcome.Details ?? [];

        Assert.Equal((HarnessExit.Refused, 2), (outcome.Outcome.ExitCode, details.Count));
        Assert.StartsWith($"Worktree 'wt' was not deleted: a host copy kept in it is in use - '{written}': {held}", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            " Wait for it to end; --force does not delete it either, as what holds a place in it holds the removal of its host copies off. Nothing of the worktree was removed.",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Contains($"'{shut}' could not be looked in", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal($"a run or a sweep is at work in the worktree: {atWork.TrimEnd('.')}", details[0]);
        Assert.StartsWith($"left the host copy '{written}' kept in it: {held}", details[1], StringComparison.Ordinal);
        Assert.Equal((true, true), (File.Exists(Path.Combine(written, "main.c")), Directory.Exists(worker)));
    }

    /// <summary>
    /// A sync's write into a host copy whose place a removal holds - between two of its writes, a worktree's deletion took it -
    /// is refused (13), naming that removal, with nothing written; the sync's earlier write stands as it was made, and once the
    /// removal has let the place go, the next write is made. Red where a write other than the marker's asks no removal
    /// (LocalSyncTransport.WrittenAsync).
    /// </summary>
    [Fact]
    public async Task ASyncsNextWriteIntoAHostCopyARemovalTookMeanwhile_IsRefusedNamingIt_NothingWritten()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var copy = temp.Combine("hosts", "repo");

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

        var removal = RunId.New();

        await using (await harness.RunLock.HoldPlaceAsync(LegCopies.Whole(copy, RunLock.RemovalCommand) with { RunId = removal }, cancellationToken))
        {
            var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName));
            var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.LocalTransport.WriteFileAsync(copy, "main.c", "int main;"u8.ToArray(), cancellationToken));

            Assert.NotNull(holder);
            Assert.Contains($"run {removal.Value}", holder, StringComparison.Ordinal);
            Assert.Equal(
                (HarnessExit.Refused, $"'{copy}' is being removed, so the repository copy is not made there again: {holder} Nothing was written; sync again once that removal has ended."),
                (refused.ExitCode, refused.Message));
            Assert.False(File.Exists(Path.Combine(copy, "main.c")));
            Assert.Equal(CopyMark.Unfinished, await harness.LocalTransport.ReadMarkAsync(copy, cancellationToken));
        }

        await harness.LocalTransport.WriteFileAsync(copy, "main.c", "int main;"u8.ToArray(), cancellationToken);

        Assert.Equal("int main;", File.ReadAllText(Path.Combine(copy, "main.c")));
    }

    /// <summary>
    /// Every write a sync makes into a host copy - each door of the transport a host's request or a call here reaches - goes
    /// through the one door that holds the copy's place (LocalSyncTransport.WrittenAsync): whichever it is, made while a
    /// removal holds that place, it is refused (13) naming the removal, with nothing of the copy written - its files, its
    /// directories and its marker as they were. Each arm is red where its write goes around that door, to its unheld body.
    /// </summary>
    /// <param name="door">The write.</param>
    [Theory]
    [MemberData(nameof(SyncWriteDoors))]
    public async Task EachWriteASyncMakesIntoAHostCopyWhosePlaceARemovalHolds_IsRefusedNamingIt_NothingWritten(string door)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var copy = temp.Combine("hosts", "repo");
        var transport = harness.LocalTransport;

        await transport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        Directory.CreateDirectory(Path.Combine(copy, "Src"));
        Directory.CreateDirectory(Path.Combine(copy, "empty"));

        var before = TreeOf(copy);
        var written = "int written;"u8.ToArray();
        Func<Task> write = door switch
        {
            "create" => () => transport.CreateRootAsync(copy, CopyMark.Complete, cancellationToken),
            "mark finished" => () => transport.MarkFinishedAsync(copy, new CopyReading("sync", Commit: null, UncommittedChanges: 0), from: null, cancellationToken),
            "initialise repository" => () => transport.InitialiseRepositoryAsync(copy, objectFormat: null, cancellationToken),
            "send history" => () => transport.SendHistoryAsync(copy, "pack", 0, written, cancellationToken),
            "take history" => () => transport.TakeHistoryAsync(
                copy,
                new GitHistoryTaken(new GitHistoryWanted(new string('c', 40), Whole: false, GitHistoryWanted.DefaultObjectFormat, []), "pack", LeftOut: null),
                cancellationToken),
            "index" => () => transport.IndexAsync(copy, ["main.c"], cancellationToken),
            "taken for one" => () => transport.TakenForOneAsync(copy, ["main.c"], cancellationToken),
            "write file" => () => transport.WriteFileAsync(copy, "new.c", written, cancellationToken),
            "write files" => () => transport.WriteFilesAsync(copy, [new SyncFileContent("new.c", written)], cancellationToken),
            "write piece" => () => transport.WritePieceAsync(copy, "new.c", SyncKit.AnyContent, 0, written, cancellationToken),
            "place pieces" => () => transport.PlacePiecesAsync(copy, "new.c", FileContent.Of(written), cancellationToken),
            "drop pieces" => () => transport.DropPiecesAsync(copy, "new.c", cancellationToken),
            "delete file" => () => transport.DeleteFileAsync(copy, "main.c", cancellationToken),
            "respell" => () => transport.RespellAsync(copy, [new RespeltDirectory("Src", "src")], said: null, cancellationToken),
            "remove empty directories" => () => transport.RemoveEmptyDirectoriesAsync(copy, [new PrunedDirectory("empty", Hollow: true)], answered: null, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(door), door, "No such write."),
        };

        await using (await harness.RunLock.HoldPlaceAsync(LegCopies.Whole(copy, RunLock.RemovalCommand) with { RunId = RunId.New() }, cancellationToken))
        {
            var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName));
            var refused = await Assert.ThrowsAsync<HarnessException>(write);

            Assert.NotNull(holder);
            Assert.Equal(
                (HarnessExit.Refused, $"'{copy}' is being removed, so the repository copy is not made there again: {holder} Nothing was written; sync again once that removal has ended."),
                (refused.ExitCode, refused.Message));
        }

        Assert.Equal(before, TreeOf(copy));

        // Every entry under the copy, in order, each file with what it holds.
        static string[] TreeOf(string root)
            => [.. Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Select(entry => File.Exists(entry) ? $"{Path.GetRelativePath(root, entry)}: {Convert.ToHexString(File.ReadAllBytes(entry))}" : Path.GetRelativePath(root, entry))
                .Order(StringComparer.Ordinal)];
    }

    /// <summary>The writes of <see cref="EachWriteASyncMakesIntoAHostCopyWhosePlaceARemovalHolds_IsRefusedNamingIt_NothingWritten"/>: every door a sync writes a copy through.</summary>
    public static TheoryData<string> SyncWriteDoors()
        => [
            "create", "mark finished", "initialise repository", "send history", "take history", "index", "taken for one", "write file", "write files",
            "write piece", "place pieces", "drop pieces", "delete file", "respell", "remove empty directories",
        ];

    /// <summary>
    /// Two syncs' writes into one host copy exclude each other as they exclude a removal: the second, made while the first
    /// holds the copy's place, is refused (13) naming the write that holds it, never as a removal, with nothing written. Red
    /// where a write's hold is said as a removal's (RunLock.Removes).
    /// </summary>
    [Fact]
    public async Task ASyncsWriteIntoAHostCopyAnotherSyncIsWriting_IsRefusedNamingThatWrite_NeverAsARemoval()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var copy = temp.Combine("hosts", "repo");
        var other = harness.Local(harness.FileSystem);

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);
        Directory.CreateDirectory(Path.Combine(copy, "empty"));

        var met = new List<(string? Holder, int Code, string Message)>();

        await harness.LocalTransport.RemoveEmptyDirectoriesAsync(
            copy,
            [new PrunedDirectory("empty", Hollow: true)],
            _ =>
            {
                var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, RunLock.RemovalCommand));
                var refused = Assert.Throws<HarnessException>(() => other.WriteFileAsync(copy, "main.c", "int main;"u8.ToArray(), cancellationToken).GetAwaiter().GetResult());

                met.Add((holder, refused.ExitCode, refused.Message));
            },
            cancellationToken);

        var (holder, code, message) = Assert.Single(met);

        Assert.NotNull(holder);
        Assert.Contains($"running '{SyncService.CommandName}'", holder, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, code);
        Assert.StartsWith($"'{copy}' is being written by another sync, so this one does not write into it: ", message, StringComparison.Ordinal);
        Assert.EndsWith(" Nothing was written; sync again once it has ended.", message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(copy, "main.c")));
    }

    /// <summary>
    /// A sync's write into a host copy whose place a removal holds, whose take of the place leaves the claim on the record of
    /// the places as the record is let go, is still refused (13) naming that removal, with the claim left said beside the
    /// refusal, never in its place. Red where what letting the record go met is raised alone (LocalSyncTransport.WrittenAsync):
    /// the write then ends in 16 for the claim, and the removal that holds the place goes unnamed.
    /// </summary>
    [Fact]
    public async Task ASyncsWriteARemovalHolds_WhoseTakeLeavesTheRecordsClaim_IsRefusedNamingTheRemoval_TheClaimSaidBeside()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var copy = temp.Combine("hosts", "repo");
        var made = 0;
        var files = new SystemsClaimTests.Unremoved(harness.FileSystem) { Leaves = () => ++made == 1, LeavesFrom = int.MaxValue };
        var transport = harness.Local(files);

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

        await using (await harness.RunLock.HoldPlaceAsync(LegCopies.Whole(copy, RunLock.RemovalCommand) with { RunId = RunId.New() }, cancellationToken))
        {
            var holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName));

            // Only the claim the write's take makes on the record is left as the record is let go.
            files.LeavesFrom = 1;

            var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.WriteFileAsync(copy, "main.c", "int main;"u8.ToArray(), cancellationToken));

            Assert.NotNull(holder);
            Assert.Equal(
                (HarnessExit.Refused, $"'{copy}' is being removed, so the repository copy is not made there again: {holder} Nothing was written; sync again once that removal has ended. Then, met beside it: {SystemsClaimTests.LeftSaid(harness.HostCopyRecord())}"),
                (refused.ExitCode, refused.Message));
            Assert.False(File.Exists(Path.Combine(copy, "main.c")));
        }
    }

    /// <summary>
    /// A removal of the host copies kept in a tree whose hold of the tree a sync's write into a copy holds off, and whose take
    /// leaves the claim on the record of the places as the record is let go, leaves that copy held (13) by the write, the claim
    /// left said beside the holder on its line, never in its place. Red where what letting the record go met is raised alone
    /// (LocalSyncTransport.TreeHeldAsync): the removal then ends in 16 for the claim, and the write that holds the copy goes
    /// unnamed.
    /// </summary>
    [Fact]
    public async Task ARemovalOfTheHostCopiesInATreeAWriteHoldsOff_WhoseTakeLeavesTheRecordsClaim_LeavesTheCopyHeld_TheClaimSaidBeside()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var tree = temp.Combine("wt");
        var copy = Path.Combine(tree, "hosts", "repo");
        var made = 0;
        var files = new SystemsClaimTests.Unremoved(harness.FileSystem) { Leaves = () => ++made == 1, LeavesFrom = int.MaxValue };
        var transport = harness.Local(files);
        var holding = new List<RunLockHandle>();

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

        WorkersRemoval removal;
        string? holder;

        await using (await harness.RunLock.HoldPlaceAsync(LegCopies.Whole(copy, SyncService.CommandName), cancellationToken))
        {
            holder = harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, RunLock.RemovalCommand));

            // Only the claim the removal's take of the tree makes on the record is left as the record is let go.
            files.LeavesFrom = 1;
            var run = RunId.New();
            removal = await transport.RemoveHostCopiesInTreeAsync(tree, run, await transport.TreeHeldAsync(tree, run, holding, cancellationToken), cancellationToken);
        }

        var left = Assert.Single(removal.Left);

        Assert.NotNull(holder);
        Assert.Empty(removal.Removed);
        Assert.Empty(holding);
        Assert.Equal(
            (copy, WorkerLeftAs.Held, $"{ReportText.Sentence(LegCopies.SaidHeld(holder))} Then, met beside it: {SystemsClaimTests.LeftSaid(harness.HostCopyRecord())}"),
            (left.Path, left.As, left.Why));
        Assert.True(Directory.Exists(copy), "the copy a write holds is left");
    }

    /// <summary>
    /// The removal of the host copies kept in a tree changes the record of the places of hosts' copies twice, however
    /// many copies it removes - its one hold of the tree, taken and given back - never once for each copy: each change of the
    /// record reads and writes it whole, so a change for each copy, the record holding every place taken before it, would grow
    /// as the square of the copies. Counted, never timed. Red where each copy's place is held apart, or each copy's own lock
    /// is kept in the record as well (LocalSyncTransport.TreeHeldAsync, RunLock.KeptFor).
    /// </summary>
    /// <param name="copies">How many copies the tree holds.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task TheRemovalOfTheHostCopiesInATree_ChangesTheRecordOfPlacesOnceEachWay_HoweverManyCopies(int copies)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var tree = temp.Combine("wt");

        for (var at = 0; at < copies; at++)
        {
            await HostCopyAsync(harness, Path.Combine(tree, "hosts", $"repo{at}"), cancellationToken);
        }

        var files = new WritesCounted(harness.FileSystem, harness.HostCopyRecord());
        var holding = new List<RunLockHandle>();
        var transport = harness.Local(files);
        var run = RunId.New();
        var removal = await transport.RemoveHostCopiesInTreeAsync(tree, run, await transport.TreeHeldAsync(tree, run, holding, cancellationToken), cancellationToken);

        RunLockHandle.ReleaseTogether(holding);

        Assert.Equal(copies, removal.Removed.Count);
        Assert.Empty(removal.Left);
        Assert.Equal(2, files.Written);
    }

    /// <summary>
    /// A sync's writes into a host copy kept in a worktree, and the deletion of that worktree, write nothing inside the copy to
    /// hold its place: no lock file, and nothing beside one, is left in it by either. Red where a place is held in the copy's
    /// own lock (RunLock.TryHoldPlaceAsync).
    /// </summary>
    [Fact]
    public async Task ASyncsWritesAndAWorktreesDeletion_LeaveNothingInsideAHostCopyToHoldItsPlace()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = Path.Combine(created.Path, "hosts", "repo");

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);
        await harness.LocalTransport.WriteFileAsync(copy, "main.c", "int main;"u8.ToArray(), cancellationToken);
        await harness.LocalTransport.MarkFinishedAsync(copy, new CopyReading("test", null, 0), from: null, cancellationToken);

        Assert.Equal((false, false), (File.Exists(new HarnessLayout(copy, copy).LockFile), File.Exists(SystemsClaim.Of(new HarnessLayout(copy, copy).LockFile))));

        var aside = RemovalAside.Of(copy);
        var inAside = new List<bool>();
        var disk = new AsItGoes(harness.FileSystem, aside, () => inAside.Add(File.Exists(new HarnessLayout(aside, aside).LockFile)));
        var deleted = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal([false], inAside);
    }

    /// <summary>
    /// The place of the worktree a deletion held, and with it each host copy's in it, is given back with the deletion's other
    /// holds whatever ends it: here a change made in the worktree as the copy goes keeps the worktree, and a sync then makes the
    /// copy there again. Red where the hold is kept apart from the deletion's holds, never given up
    /// (LocalSyncTransport.TreeHeldAsync).
    /// </summary>
    [Fact]
    public async Task AHostCopysPlaceADeletionHeld_IsGivenUpWithIt_ThatAChangeMadeMeanwhileKeepsTheWorktree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);
        var disk = new AsItGoes(harness.FileSystem, RemovalAside.Of(copy), () => File.WriteAllText(Path.Combine(created.Path, "late.txt"), "late"));

        var deleted = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.False(deleted.Succeeded, "a change made meanwhile keeps the worktree");
        Assert.True(File.Exists(Path.Combine(created.Path, "late.txt")));
        Assert.Null(harness.RunLock.PlaceHeldBy(LegCopies.Whole(copy, SyncService.CommandName)));

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);

        Assert.True(Directory.Exists(copy));
    }

    /// <summary>
    /// A disk on which the record of the places of hosts' copies at <paramref name="record"/> is there and cannot be read, once
    /// <see cref="Armed"/>: from the start, or as the deletion's checks have passed.
    /// </summary>
    private sealed class PlacesUnread(IFileSystem inner, string record) : PassThroughFileSystem(inner)
    {
        public bool Armed { get; set; }

        public override PathKind KindOf(string path) => Is(path) ? PathKind.File : base.KindOf(path);

        public override Stream OpenRead(string path) => Is(path) ? throw new IOException("the disk would not read it.") : base.OpenRead(path);

        private bool Is(string path) => Armed && string.Equals(Path.GetFullPath(path), Path.GetFullPath(record), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A disk on which, once <see cref="Armed"/> - as the deletion's checks have passed - the marker of a copy changes under
    /// its removal: its second read since finds it damaged, its first read since leaves it gone, or its second read since
    /// cannot be made, as <paramref name="arm"/> says.
    /// </summary>
    private sealed class MarkerAfterChecks(IFileSystem inner, string marker, string arm) : PassThroughFileSystem(inner)
    {
        private int _reads;

        public bool Armed { get; set; }

        public override Stream OpenRead(string path)
        {
            if (!Armed || !string.Equals(Path.GetFullPath(path), Path.GetFullPath(marker), StringComparison.OrdinalIgnoreCase))
            {
                return base.OpenRead(path);
            }

            _reads++;

            switch (arm)
            {
                case "marker damaged at removal" when _reads == 2:
                    File.WriteAllText(marker, "{ not a marker");
                    break;
                case "marker unreadable at removal" when _reads == 2:
                    throw new IOException("the disk would not read it.");
                case "marker gone at removal" when _reads == 1:
                    var read = new MemoryStream(File.ReadAllBytes(marker));
                    File.Delete(marker);
                    return read;
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>A disk that will not move anything to the name <paramref name="aside"/>, as a system refusing the move of a copy aside for its removal.</summary>
    private sealed class RefusesToMoveAside(IFileSystem inner, string aside) : PassThroughFileSystem(inner)
    {
        private readonly Native _native = new(aside);

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => HeldDirectory.Hold(_native, anchor, directory, make, asked);

        private sealed class Native(string aside) : PassThroughNative
        {
            public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
            {
                if (string.Equals(toName, aside, StringComparison.Ordinal))
                {
                    throw new IOException("the disk would not move it.");
                }

                base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
            }

            public override void RenameHeld(SafeFileHandle parent, string name, SafeFileHandle held, string newName, bool replace, WalkedPath from, WalkedPath to)
            {
                if (string.Equals(newName, aside, StringComparison.Ordinal))
                {
                    throw new IOException("the disk would not move it.");
                }

                base.RenameHeld(parent, name, held, newName, replace, from, to);
            }
        }
    }

    /// <summary>A disk on which <paramref name="then"/> is done as <paramref name="directory"/> is about to be removed.</summary>
    private sealed class AsItGoes(IFileSystem inner, string directory, Action then) : PassThroughFileSystem(inner)
    {
        public override void DeleteDirectory(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))
            {
                then();
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// A disk on which <paramref name="then"/> is done once, as the files of the tree at <paramref name="tree"/> are about to go
    /// - its links taken out, or the tree emptied, whichever comes first: past the removal of the copies kept in it.
    /// </summary>
    private sealed class AsTheTreeGoes(IFileSystem inner, string tree, Action then) : PassThroughFileSystem(inner)
    {
        private bool _done;

        public override IReadOnlyList<string> RemoveJunctions(string path)
        {
            Once(path);
            return base.RemoveJunctions(path);
        }

        public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        {
            Once(path);
            base.EmptyDirectory(path, keeping, cancellationToken);
        }

        private void Once(string path)
        {
            if (!_done && string.Equals(Path.GetFullPath(path).TrimEnd('\\', '/'), Path.GetFullPath(tree).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                _done = true;
                then();
            }
        }
    }

    /// <summary>
    /// A host copy kept in a worktree that git does not ignore is a copy its family deals with, never work of the worktree's:
    /// the deletion's checks, its dry run and the second look its removal takes leave out what lies under each copy the walk
    /// found, so the worktree goes with the copy removed as a host removes one - while what else lies beside it, untracked,
    /// is still work the deletion refuses to lose (13), named as git names it. Red where the checks ask git of the whole tree
    /// (WorktreeInspector.FindAsync); by the second look its copy has gone, so what that look leaves out is held where a copy
    /// stays to meet it - one the harness took over (EachArmOfAHostCopyKeptInAWorktree_IsSaidAlikeByTheDeletionsDryRunAndItsApply).
    /// </summary>
    /// <param name="beside">Whether a file of the worktree's own lies beside the copy.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostCopyInAWorktreeGitDoesNotIgnore_IsLeftToItsFamily_NeverRefusedAsLostWork(bool beside)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copy = await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);

        if (beside)
        {
            File.WriteAllText(Path.Combine(created.Path, "hosts", "note.txt"), "mine");
        }

        var measured = await harness.WorktreeService.MeasureDeletionAsync(temp.Path, "wt", deleteEvidence: false, discardUncommitted: false, asItsAgent: false, cancellationToken);
        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        if (beside)
        {
            Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (measured!.ExitCode, deleted.Outcome.ExitCode));
            Assert.Equal(
                "Worktree 'wt' was not deleted, because it has 1 uncommitted change(s) that would be lost: hosts/ (commit them to a branch, run 'git stash -u', "
                + "or pass --discard-uncommitted to delete them with the worktree); fix that, or pass --force to delete it anyway.",
                deleted.Outcome.Message);
            Assert.True(File.Exists(Path.Combine(copy, "main.c")), "a refusal removes nothing");
            return;
        }

        Assert.True(measured is null || measured.ExitCode == HarnessExit.Success, measured?.Message);
        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Contains(deleted.Outcome.Details ?? [], line => line.StartsWith("removed 1 host copy(ies) kept in it, ", StringComparison.Ordinal));
        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// The copies hosts keep in a tree are found by one walk of it held as itself, each directory outside them looked in once,
    /// the walk never going into a copy - nor into what a slot's family claims, a mutation worker in .m or a leg
    /// copy in .legs, removed apart, nor its .git, nor through a link: a directory link (a junction on Windows) leading to
    /// another tree's copy is met as the link it is - so it is linear in the directories of the tree outside its copies, and
    /// the copy beyond the link is neither found nor touched. Every other entry of a slot is walked as the tree is, so a host's
    /// copy kept in a slot under a name no family there claims is found and removed as every other is. Red where the walk goes
    /// into a copy, what a slot's family claims, the .git, a link, or a directory twice, or leaves a slot unwalked
    /// (LocalSyncTransport.RemoveHostCopiesInTreeAsync).
    /// </summary>
    [Fact]
    public async Task TheHostCopiesInATree_AreFoundByOneWalk_ThatLooksInEachDirectoryOnce_AndIntoNoClaimedCopyOrLink()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var tree = Directory.CreateDirectory(Path.Combine(temp.Path, "tree")).FullName;
        var deep = Directory.CreateDirectory(Path.Combine(tree, "x", "y", "z")).FullName;
        var copy = await HostCopyAsync(harness, Path.Combine(tree, "hosts", "repo"), cancellationToken);
        var inCopy = Directory.CreateDirectory(Path.Combine(copy, "sub", "deeper")).FullName;
        var variant = new VariantKey("x86_64", "gcc", "debug", null);
        var worker = Path.GetFileName(MutationWorkers.PathOf(tree, variant, 1));
        var claimed = new[]
        {
            Path.Combine(tree, HarnessLayout.MutationsDirectoryName, worker),
            RemovalAside.Of(Path.Combine(tree, HarnessLayout.MutationsDirectoryName, worker)),
            Path.Combine(tree, HarnessLayout.LegsDirectoryName, variant.CopyKey),
        };

        foreach (var directory in claimed)
        {
            Directory.CreateDirectory(Path.Combine(directory, "inside"));
        }

        var unclaimed = Directory.CreateDirectory(Path.Combine(tree, HarnessLayout.MutationsDirectoryName, "not-a-worker")).FullName;
        var inSlot = await HostCopyAsync(harness, Path.Combine(tree, HarnessLayout.LegsDirectoryName, "hosts", "repo"), cancellationToken);
        var git = Directory.CreateDirectory(Path.Combine(tree, ".git", "objects")).FullName;
        var elsewhere = await HostCopyAsync(harness, Path.Combine(temp.Path, "elsewhere", "repo"), cancellationToken);
        var link = Path.Combine(tree, "linked");

        TestLinks.DirectoryLink(link, Path.GetDirectoryName(elsewhere)!);

        var disk = new ListingCounter(harness.FileSystem);
        var measured = await harness.Local(disk).RemoveHostCopiesInTreeAsync(tree, measureOnly: true, cancellationToken);

        Assert.Equal([inSlot, copy], measured.Removed.Select(removed => removed.Path));
        Assert.Empty(measured.Left);
        Assert.Equal(
            new[]
            {
                tree,
                Path.Combine(tree, HarnessLayout.LegsDirectoryName),
                Path.Combine(tree, HarnessLayout.LegsDirectoryName, "hosts"),
                Path.Combine(tree, HarnessLayout.MutationsDirectoryName),
                unclaimed,
                Path.Combine(tree, "hosts"),
                Path.Combine(tree, "x"),
                Path.Combine(tree, "x", "y"),
                deep,
            }.Order(StringComparer.Ordinal),
            disk.Listed.Where(listed => !listed.StartsWith(copy, StringComparison.Ordinal) && !listed.StartsWith(inSlot, StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            disk.Listed,
            listed => listed.StartsWith(Path.Combine(copy, "sub"), StringComparison.Ordinal)
                || listed.StartsWith(Path.GetDirectoryName(git)!, StringComparison.Ordinal)
                || listed.StartsWith(link, StringComparison.Ordinal)
                || claimed.Any(directory => listed.StartsWith(directory, StringComparison.Ordinal)));
        Assert.True(Directory.Exists(inCopy), "measured only, nothing is removed");

        // Removed, the copies in the tree go - the one in a slot too - and the one past the link, and what the slots' families
        // claim, are never touched.
        var removal = await harness.Local(harness.FileSystem).RemoveHostCopiesInTreeAsync(tree, measureOnly: false, cancellationToken);

        Assert.Equal([inSlot, copy], removal.Removed.Select(removed => removed.Path));
        Assert.Equal((false, false), (Directory.Exists(copy), Directory.Exists(inSlot)));
        Assert.True(File.Exists(Path.Combine(elsewhere, "main.c")), "a copy past a link is not the tree's");
        Assert.True(Directory.Exists(git), "a .git holds no copy, and is not walked");
        Assert.All(claimed, directory => Assert.True(Directory.Exists(Path.Combine(directory, "inside")), directory));
    }

    /// <summary>
    /// A stop during the walk that finds the copies hosts keep in a tree ends it at once, between two directories: nothing
    /// after it is looked in, nothing is removed, and the removal answers as an interruption. Red where the walk is not
    /// given the stop (LocalSyncTransport.HostCopiesIn), and looks through the whole tree before the stop is heard.
    /// </summary>
    [Fact]
    public async Task AStopDuringTheWalkForTheHostCopiesInATree_EndsItThere_NothingRemoved()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareCommittedAsync(temp);
        var tree = Directory.CreateDirectory(Path.Combine(temp.Path, "tree")).FullName;

        foreach (var name in new[] { "a", "b", "c" })
        {
            Directory.CreateDirectory(Path.Combine(tree, name, "below"));
        }

        var copy = await HostCopyAsync(harness, Path.Combine(tree, "hosts", "repo"), TestContext.Current.CancellationToken);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var disk = new ListingCounter(harness.FileSystem, stopAfter: 2, stop);

        var removal = await harness.Local(disk).RemoveHostCopiesInTreeAsync(tree, measureOnly: false, stop.Token);

        Assert.Equal((true, 0, 0), (removal.Interrupted, removal.Removed.Count, removal.Left.Count));
        Assert.Equal(2, disk.Listed.Count);
        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "a walk stopped removes nothing");
    }

    /// <summary>
    /// A volume mounted on a directory of a tree is never gone into by the walk that finds the copies hosts keep in it: the
    /// walk is refused there, naming it as the mounted volume it is, in the code of a file failure the harness met, before
    /// any copy goes - a copy on that volume and one elsewhere in the tree alike untouched - measured or removed alike, as a
    /// slot a volume is mounted on is. Red where the walk goes into a mount (LocalSyncTransport.HostCopiesIn), and the copy
    /// on the volume is removed before the deletion meets the mount.
    /// </summary>
    [Fact]
    public async Task AVolumeMountedInATree_RefusesTheWalkForItsHostCopies_BeforeAnyGoes()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var tree = Directory.CreateDirectory(Path.Combine(temp.Path, "tree")).FullName;
        var mounted = Path.Combine(tree, "disk");
        var onIt = await HostCopyAsync(harness, Path.Combine(mounted, "repo"), cancellationToken);
        var beside = await HostCopyAsync(harness, Path.Combine(tree, "hosts", "repo"), cancellationToken);
        var transport = harness.Local(new MountedAt(harness.FileSystem, mounted));

        foreach (var measureOnly in new[] { true, false })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.RemoveHostCopiesInTreeAsync(tree, measureOnly, cancellationToken));

            Assert.Equal(
                (HarnessExit.FileFailed, $"'{mounted}' could not be looked in: '{mounted}' is never gone into: {HeldDirectory.MountedThere}"),
                (refused.ExitCode, refused.Message));
        }

        Assert.True(File.Exists(Path.Combine(onIt, "main.c")), "nothing on a mounted volume is removed");
        Assert.True(File.Exists(Path.Combine(beside, "main.c")), "the walk is refused before any copy goes");
    }

    /// <summary>
    /// A directory another process removes while the walk for hosts' copies is below it holds none, and never ends the walk: a
    /// copy elsewhere in the tree is found all the same. Red where the walk ends at a directory gone
    /// (LocalSyncTransport.HostCopiesWalked): the tree could not be looked in.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatGoesWhileTheWalkForHostCopiesIsBelowIt_IsPassedOver()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareCommittedAsync(temp);
        var tree = Directory.CreateDirectory(Path.Combine(temp.Path, "walked")).FullName;
        var going = Path.Combine(tree, "a", "b");
        Directory.CreateDirectory(Path.Combine(going, "c"));
        Directory.CreateDirectory(Path.Combine(tree, "z"));
        var native = new GoneWhileBelowNative(going, () => Directory.Delete(going, recursive: true));

        Assert.Empty(harness.Local(new TreeMirrorTests.HeldBy(harness.FileSystem, native)).HostCopiesIn(tree, TestContext.Current.CancellationToken));

        Assert.Equal(1, native.Done);
        Assert.Single(native.Listed, path => path == Path.Combine(tree, "z"));
        Assert.Single(native.Listed, path => path == Path.Combine(tree, "a"));
    }

    /// <summary>
    /// A tree that is not there - a worktree gone already, whose deletion still asks what is kept in it - holds no host's copy:
    /// the walk for them finds none, measured or removed alike, as a slot that is not there keeps none; while a file at the
    /// tree's place, which is no tree, is refused naming it, in the code of a file failure the harness met. Red where the walk
    /// of a tree gone is a failure (LocalSyncTransport.HostCopiesWalked): the deletion of an agent whose tree is gone then
    /// ended 16 over nothing, and never finished.
    /// </summary>
    [Fact]
    public async Task ATreeThatIsNotThere_HoldsNoHostCopy_AndAFileAtItsPlaceIsRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var gone = Path.Combine(temp.Path, "worktrees", "gone");
        var file = temp.WriteFile("file", "no tree");

        Assert.Empty(harness.LocalTransport.HostCopiesIn(gone, cancellationToken));

        foreach (var measureOnly in new[] { true, false })
        {
            var removal = await harness.LocalTransport.RemoveHostCopiesInTreeAsync(gone, measureOnly, cancellationToken);
            var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.LocalTransport.RemoveHostCopiesInTreeAsync(file, measureOnly, cancellationToken));

            Assert.Equal((0, 0, false), (removal.Removed.Count, removal.Left.Count, removal.Interrupted));
            Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
            Assert.StartsWith($"'{file}' could not be looked in: ", refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal("no tree", File.ReadAllText(file));
        Assert.Contains(
            "a worktree gone already, whose deletion still asks what is kept in it, holds none;",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy a host keeps in a tree whose way cannot be walked to tell which system's files it lies on - so which record holds
    /// its place cannot be named - is left untold by the removal of the copies in the tree, its dry run and the removal alike:
    /// not removed, in the code of a file failure the harness met (16), naming the copy and saying nothing was changed - never
    /// the bare failure let out of the removal, which then ends unsaid with nothing of its lines. Red where the lock's naming of
    /// a place's record lets such a failure out as it came (RunLock.PlaceOf).
    /// </summary>
    [Fact]
    public async Task AHostCopyInATreeWhoseRecordOfPlacesCannotBeNamed_IsLeftUntold_SayingSoInItsCode()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var tree = Directory.CreateDirectory(Path.Combine(temp.Path, "tree")).FullName;
        var copy = await HostCopyAsync(harness, Path.Combine(tree, "hosts", "repo"), cancellationToken);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord, place => throw new IOException("the way to it could not be walked."));
        var transport = new LocalSyncTransport(
            harness.FileSystem,
            new ManifestBuilder(harness.FileSystem, harness.Platform),
            harness.GitClient,
            harness.Platform,
            harness.Windows,
            MutationWorkers.CopyClaims(harness.FileSystem, harness.Output, harness.Identity),
            runLock);

        foreach (var measureOnly in new[] { true, false })
        {
            var removal = await transport.RemoveHostCopiesInTreeAsync(tree, measureOnly, cancellationToken);
            var left = Assert.Single(removal.Left);

            Assert.Empty(removal.Removed);
            Assert.Equal(
                (copy, HarnessExit.FileFailed, $"The place of '{copy}' is held in the record of the system whose files it lies on, and which that is cannot be told: "
                    + "the way to it could not be walked. Nothing was changed; it can be held, and asked of, once that record can be named."),
                (left.Path, left.Code, left.Why));
        }

        Assert.True(File.Exists(Path.Combine(copy, "main.c")), "nothing of the copy is removed");
    }

    /// <summary>
    /// What keeps a copy a host keeps in a tree is asked in the one order every removal of copies kept in a tree asks it - a
    /// run in it first, then what its marker says, unweighed, and only then whether its files can be counted - by the dry run
    /// and the removal alike: a copy a run holds whose files cannot be counted is held (13), one the caller may wait on, never
    /// a file failure (16); one whose marker does not read and whose files cannot be counted is left for its marker (13). Red
    /// where the copy is weighed before it is asked (LocalSyncTransport.RemoveHostCopiesInTreeAsync).
    /// </summary>
    /// <param name="measureOnly">Whether it is the dry run, or the removal.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHostCopyInATreeWhoseFilesCannotBeCounted_IsKeptForARunOrItsMarkerFirst_AsItsDryRunSays(bool measureOnly)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var tree = Directory.CreateDirectory(Path.Combine(temp.Path, "tree")).FullName;
        var held = await HostCopyAsync(harness, Path.Combine(tree, "held", "repo"), cancellationToken);
        var unread = await HostCopyAsync(harness, Path.Combine(tree, "unread", "repo"), cancellationToken);
        var run = RunId.New();
        await using var hold = await harness.RunLock.AcquireAsync(new HarnessLayout(held, held), LegCopies.Whole(held, "build") with { RunId = run }, cancellationToken);

        File.WriteAllText(HarnessLayout.SyncedCopyMarkerIn(unread), "{ not a marker");

        var markerWhy = WorktreeReports.LeftFor(await harness.LocalTransport.ReadMarkerAsync(unread, cancellationToken: cancellationToken))!.Value;
        var disk = new CannotWeigh(new CannotWeigh(harness.FileSystem, held, new IOException("the disk would not say.")), unread, new IOException("the disk would not say."));

        var removal = await harness.Local(disk).RemoveHostCopiesInTreeAsync(tree, measureOnly, cancellationToken);

        Assert.Empty(removal.Removed);
        Assert.Equal(
            [(held, WorkerLeftAs.Held, (int?)null), (unread, WorkerLeftAs.NotRemoved, (int?)markerWhy.Code)],
            removal.Left.Select(left => (left.Path, left.As, left.Code)));
        Assert.Equal(HarnessExit.Refused, removal.ExitCode);
        Assert.Contains($"run {run.Value}", removal.Left[0].Why, StringComparison.Ordinal);
        Assert.Equal(markerWhy.Why, removal.Left[1].Why);
        Assert.All([held, unread], copy => Assert.True(File.Exists(Path.Combine(copy, "main.c")), $"'{copy}' is left"));
    }

    /// <summary>
    /// A copy a host keeps in a tree that is gone, what an unfinished removal of it left aside carrying a marker the harness
    /// did not make, is said alike by the dry run and the removal - by the one reading of the copy and what is aside of it
    /// that a host's dry run says them by - and what is aside is never removed: never "would remove" in the one, and nothing
    /// in the other. Red where the dry run judges such a copy by its own reading (LocalSyncTransport.RemoveHostCopiesInTreeAsync).
    /// </summary>
    [Fact]
    public async Task AGoneHostCopyInATree_WithSomebodysAside_IsSaidAlikeByItsDryRunAndItsRemoval()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var tree = Directory.CreateDirectory(Path.Combine(temp.Path, "tree")).FullName;
        var copy = Path.Combine(tree, "hosts", "repo");
        var aside = RemovalAside.Of(copy);

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.AdoptionStopped, cancellationToken);
        File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        Directory.Move(copy, aside);

        var measured = await harness.LocalTransport.RemoveHostCopiesInTreeAsync(tree, measureOnly: true, cancellationToken);
        var removed = await harness.LocalTransport.RemoveHostCopiesInTreeAsync(tree, measureOnly: false, cancellationToken);

        Assert.Empty(measured.Removed);
        Assert.Equal(
            measured.Left.Select(left => (left.Path, left.Why, left.As, left.Code)),
            removed.Left.Select(left => (left.Path, left.Why, left.As, left.Code)));
        Assert.Empty(removed.Removed);
        Assert.True(File.Exists(Path.Combine(aside, "main.c")), "what is aside, and nobody's the harness made, is never removed");
    }

    /// <summary>
    /// A worktree holding links that lead out of it - a directory link (a junction on Windows) to another tree whose .legs and
    /// .m keep copies marked as the harness's, and one to a directory above the worktree - is deleted with each link removed as
    /// the link it is: nothing past either is looked for, read or removed. Red on Windows where the walk for the copies hosts
    /// keep in it takes a junction for a directory (LocalSyncTransport.HostCopiesIn), and removes the other tree's copies, or
    /// descends through the one above it until the system refuses the path.
    /// </summary>
    [Fact]
    public async Task AWorktreesLinksLeadingOutOfIt_AreRemovedAsLinks_NothingPastThemLookedForOrRemoved()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var other = Directory.CreateDirectory(Path.Combine(temp.Path, "other")).FullName;
        string[] kept = [Path.Combine(other, HarnessLayout.LegsDirectoryName, "357e24c"), Path.Combine(other, HarnessLayout.MutationsDirectoryName, "357e24cw-1")];

        foreach (var copy in kept)
        {
            await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Complete, cancellationToken);
            File.WriteAllText(Path.Combine(copy, "main.c"), "int main;");
        }

        TestLinks.DirectoryLink(Path.Combine(created.Path, "deps"), other);
        TestLinks.DirectoryLink(Path.Combine(created.Path, "up"), temp.Path);
        Directory.CreateDirectory(Path.Combine(temp.Path, ".git", "info"));
        File.AppendAllText(Path.Combine(temp.Path, ".git", "info", "exclude"), "/deps\n/up\n");

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.All(kept, copy => Assert.True(File.Exists(Path.Combine(copy, "main.c")), $"'{copy}' is past a link, never the worktree's"));
    }

    /// <summary>
    /// Counts each directory whose entries a held walk lists, in the order they are; asked to, it stops the work once it has
    /// listed <c>stopAfter</c> of them.
    /// </summary>
    private sealed class ListingCounter(IFileSystem inner, int? stopAfter = null, CancellationTokenSource? stop = null) : PassThroughFileSystem(inner)
    {
        private readonly Native _native = new(stopAfter, stop);

        public IReadOnlyList<string> Listed => _native.Listed;

        public override HeldDirectory Hold(string anchor, string held, bool make, string? asked = null)
            => HeldDirectory.Hold(_native, anchor, held, make, asked);

        private sealed class Native(int? stopAfter, CancellationTokenSource? stop) : PassThroughNative
        {
            public List<string> Listed { get; } = [];

            public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
            {
                Listed.Add(path);

                if (Listed.Count == stopAfter)
                {
                    stop!.Cancel();
                }

                return base.Entries(directory, path);
            }
        }
    }

    /// <summary>The real file system, but that a volume is mounted on <paramref name="mounted"/>, as the system says of one.</summary>
    private sealed class MountedAt(IFileSystem inner, string mounted) : PassThroughFileSystem(inner)
    {
        private readonly Native _native = new(mounted);

        public override HeldDirectory Hold(string anchor, string held, bool make, string? asked = null)
            => HeldDirectory.Hold(_native, anchor, held, make, asked);

        private sealed class Native(string mounted) : PassThroughNative
        {
            public override bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path)
                => string.Equals(Path.GetFullPath(path), Path.GetFullPath(mounted), StringComparison.Ordinal) || base.IsMountedOn(parent, child, path);
        }
    }

    /// <summary>
    /// A copy a host keeps, as a sync makes one, at <paramref name="path"/>: marked as the harness's, a repository of its own,
    /// holding a file. Nothing keeps it out of the status of the repository it lies in: the walk for such copies does.
    /// </summary>
    private static async Task<string> HostCopyAsync(HarnessFactory harness, string path, CancellationToken cancellationToken)
    {
        await harness.LocalTransport.CreateRootAsync(path, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "main.c"), "int main;");

        return path;
    }

    /// <summary>
    /// Deleting a worktree is how a full disk is freed, so a lock file there is no room to write does not keep it: who holds the
    /// worktree is read then - a run that took it since refuses it (13) as ever, with nothing removed; nobody, and it goes on,
    /// warned that it did so unheld and why. Red where the write that failed ends the deletion, or the run in the way is not
    /// asked after again: the run here takes the worktree as the deletion's write fails, so only that asking finds it.
    /// </summary>
    /// <param name="holds">Whether a run takes the worktree as the deletion's write of the lock file fails.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWorktreeDeletedFromAFullDisk_GoesOnUnheldWarned_SaveWhereARunHoldsIt(bool holds)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var run = RunId.New();
        HeldLock? held = null;
        var disk = new LockFileUnwritten(
            harness.FileSystem,
            layout.LockFile,
            FullDisks.Raised(),
            () => held = holds ? harness.RunLock.AcquireAsync(layout, Testing(created.Path, run), cancellationToken).GetAwaiter().GetResult() : null);

        var answered = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var warned = harness.StandardError.ToString();
        const string Unheld = "worktree 'wt' is deleted without its run lock, which no run holds and the disk has no room to record: The run lock '";

        if (holds)
        {
            await using var taken = held!;
            var said = harness.RunLock.HeldBy(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0])!;

            Assert.Contains($"run {run.Value}", said, StringComparison.Ordinal);
            Assert.Equal(
                (HarnessExit.Refused, OutcomeCause.LockHeld, $"Worktree 'wt' was not deleted: {said} Wait for it to end, or pass --force to delete the worktree under it. Nothing was removed."),
                (answered.Outcome.ExitCode, answered.Outcome.Cause, answered.Outcome.Message));
            Assert.True(File.Exists(Path.Combine(created.Path, ".git")));
            Assert.DoesNotContain(Unheld, warned, StringComparison.Ordinal);
        }
        else
        {
            Assert.True(answered.Succeeded, answered.Outcome.Message);
            Assert.False(Directory.Exists(created.Path));
            Assert.Contains(Unheld, warned, StringComparison.Ordinal);
            Assert.Contains(FullDisks.Why, warned, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A worktree's deletion on a disk with no room to record its hold of the worktree in the record of the places of hosts'
    /// copies goes on as one with no room for its run lock does: nothing holds a place in it, so it goes with the host copy
    /// kept in it, warned that the copies were removed unheld and why. Red where the hold that failed leaves each copy untold
    /// (16) and keeps the worktree whose removal would free the disk (LocalSyncTransport.TreeHeldAsync, RunLock.TakenOrAskedAsync).
    /// </summary>
    [Fact]
    public async Task AWorktreeWithAHostCopyDeletedFromADiskWithNoRoomForTheRecordOfPlaces_GoesOnUnheldWarned()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);

        var disk = new LockFileUnwritten(harness.FileSystem, harness.HostCopyRecord(), FullDisks.Raised());
        var answered = await Over(harness, disk).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var warned = harness.StandardError.ToString();

        Assert.True(answered.Succeeded, answered.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.Contains(
            $"the copies hosts keep in '{created.Path}' are removed without holding it, which nothing holds and the disk has no room to record: ",
            warned,
            StringComparison.Ordinal);
        Assert.Contains(FullDisks.Why, warned, StringComparison.Ordinal);
    }

    /// <summary>
    /// A worktree holding no host copy, whose deletion's hold of it in the record of the places of hosts' copies cannot be
    /// taken - the record does not read as the deletion comes to hold it - is deleted, warned that it went without that hold
    /// and why: nothing is kept in it whose holder is unknown, as a copy found would be, left untold. Red where the failed hold
    /// is dropped unsaid where no copy is found (WorktreeService.RemovedAsync).
    /// </summary>
    [Fact]
    public async Task AWorktreeWithNoHostCopyWhoseHoldInTheRecordOfPlacesCannotBeTaken_IsDeletedWarned()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var places = new PlacesUnread(harness.FileSystem, harness.HostCopyRecord());
        var answered = await Over(harness, places).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, taking: () => places.Armed = true, cancellationToken: cancellationToken);
        var placesWhy = $"The record of the holds on hosts' copies '{Path.GetFullPath(harness.HostCopyRecord())}' could not be read: the disk "
            + "would not read it. Until it can be, one run cannot be told from another.";

        Assert.True(answered.Succeeded, answered.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.Contains(
            $"'{created.Path}' goes without its hold in the record of the places of hosts' copies, which could not be taken: {placesWhy} Whether a "
            + "sync is writing in it could not be ruled out, and one that writes there meanwhile is not held off.",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A forced deletion of a worktree holding a host copy, past a record of the places of hosts' copies that does not read, goes
    /// on: the worktree is gone with the copy, and the warning says whole that a sync writing there could not be ruled out. Red
    /// where it goes silent, and where it is refused as one a sync holds off is (WorktreeService.RemovedAsync).
    /// </summary>
    [Fact]
    public async Task AForcedDeletionOverAHostCopy_PastARecordOfPlacesThatDoesNotRead_GoesOnWarned()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        await HostCopyAsync(harness, Path.Combine(created.Path, "hosts", "repo"), cancellationToken);

        var places = new PlacesUnread(harness.FileSystem, harness.HostCopyRecord()) { Armed = true };
        var answered = await Over(harness, places).DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(answered.Succeeded, answered.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.Contains(
            $"'{created.Path}' goes without its hold in the record of the places of hosts' copies, which could not be taken: The record of the holds on hosts' "
            + $"copies '{Path.GetFullPath(harness.HostCopyRecord())}' could not be read: the disk would not read it. Until it can be, one run cannot be told "
            + "from another. Whether a sync is writing in it could not be ruled out, and one that writes there meanwhile is not held off.",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A deletion kept by something else - a worker a sweep took after the checks, or a directory the walk for the host copies
    /// cannot look in by then - whose hold of the worktree in the record of the places of hosts' copies cannot be taken offers
    /// <c>--force</c> saying that a sync writing there could not be ruled out, no host copy found or none looked for. Red where
    /// the take that failed is not told to what offers the force (WorktreeService.RemovedAsync).
    /// </summary>
    /// <param name="walked">Whether the host copies are looked for, and a sweep's worker keeps the worktree; else the walk fails.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletionKeptByAnotherFamily_WhoseHoldInTheRecordOfPlacesCannotBeTaken_SaysASyncIsNotRuledOut(bool walked)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = walked ? await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken) : temp.Combine("none");
        var shut = Directory.CreateDirectory(Path.Combine(created.Path, "shut")).FullName;
        var places = new PlacesUnread(harness.FileSystem, harness.HostCopyRecord());
        var disk = new WalkCannotLookIn(places, shut) { Armed = false };
        var local = new LocalSyncTransport(
            disk,
            new ManifestBuilder(disk, harness.Platform),
            harness.GitClient,
            harness.Platform,
            WindowsDouble.Disks(),
            new TakenOnceAsked(worker, "run r, process 7 on this machine"),
            new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord));

        void Taking()
        {
            places.Armed = true;
            disk.Armed = !walked;
        }

        var kept = await Over(harness, disk, local).DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, taking: Taking, cancellationToken: cancellationToken);

        if (walked)
        {
            Assert.Equal(
                (HarnessExit.Refused, $"Worktree 'wt' was not deleted: a mutation worker kept in it is in use - '{worker}': a sweep still running holds it: run r, process 7 on this machine. "
                    + "Wait for it to end, or pass --force to delete the worktree with that copy in it, though a sync writing there could not be ruled out. Nothing of the worktree was removed."),
                (kept.Outcome.ExitCode, kept.Outcome.Message));
        }
        else
        {
            Assert.Equal(HarnessExit.FileFailed, kept.Outcome.ExitCode);
            Assert.StartsWith($"The copies kept in worktree 'wt' could not be removed: '{shut}' could not be looked in", kept.Outcome.Message, StringComparison.Ordinal);
            Assert.EndsWith(
                "pass --force to delete the worktree with them in it, though a sync writing there could not be ruled out.",
                kept.Outcome.Message,
                StringComparison.Ordinal);
        }

        Assert.True(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A sync's delete in a host copy on a disk with no room to record its hold of the copy's place goes on unheld, warned,
    /// where nothing holds the place: a sync's deletes are what free such a disk. Red where the hold that failed refuses the
    /// write (LocalSyncTransport.WrittenAsync, RunLock.TakenOrAskedAsync).
    /// </summary>
    [Fact]
    public async Task ASyncsDeleteOnADiskWithNoRoomForTheRecordOfPlaces_GoesOnUnheldWarned()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var copy = temp.Combine("hosts", "repo");

        await harness.LocalTransport.CreateRootAsync(copy, CopyMark.Unfinished, cancellationToken);
        File.WriteAllText(Path.Combine(copy, "gone.c"), "int gone;");

        var transport = harness.Local(new LockFileUnwritten(harness.FileSystem, harness.HostCopyRecord(), FullDisks.Raised()));

        await transport.DeleteFileAsync(copy, "gone.c", cancellationToken);

        var warned = harness.StandardError.ToString();

        Assert.False(File.Exists(Path.Combine(copy, "gone.c")));
        Assert.Contains(
            $"'{copy}' is written without holding its place, which nothing holds and the disk has no room to record: ",
            warned,
            StringComparison.Ordinal);
        Assert.Contains(FullDisks.Why, warned, StringComparison.Ordinal);
    }

    /// <summary>
    /// A lock file that cannot be written for anything but want of room - a denial - ends the deletion in a file failure's code
    /// (16) with nothing removed, naming --force, which deletes the worktree all the same and says why the run lock was not
    /// taken. Red where any failed write lets the deletion go on unheld.
    /// </summary>
    [Fact]
    public async Task ALockFileThisUserMayNotWrite_KeepsTheWorktree_NamingForce_WhichDeletesIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        const string Denied = "Access to the path is denied.";
        var service = Over(harness, new LockFileUnwritten(harness.FileSystem, layout.LockFile, new UnauthorizedAccessException(Denied)));
        var untaken = (await Assert.ThrowsAsync<HarnessException>(() => new RunLock(new LockFileUnwritten(harness.FileSystem, layout.LockFile, new UnauthorizedAccessException(Denied)), harness.Output, harness.Identity, harness.HostCopyRecord)
            .TryAcquireAsync(layout, Testing(created.Path, RunId.New()), cancellationToken))).Message;

        var kept = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.StartsWith($"The run lock '{layout.LockFile}' could not be written: {Denied}", untaken, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.FileFailed, OutcomeCause.None, $"Worktree 'wt' was not deleted: its run lock could not be taken: {ReportText.Sentence(untaken)} Put that right and try again, or pass --force to delete it all the same. Nothing was removed."),
            (kept.Outcome.ExitCode, kept.Outcome.Cause, kept.Outcome.Message));
        Assert.True(File.Exists(Path.Combine(created.Path, ".git")));

        var forced = await service.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(created.Path));
        Assert.Contains($"its run lock could not be taken: {untaken.TrimEnd('.')}; --force deletes it all the same", forced.Outcome.Details ?? []);
    }

    /// <summary>
    /// A run lock that cannot be read - damaged (13), or denied to reads (16) - keeps the worktree, in that code, with nothing
    /// removed: the deletion, its dry run and the question of what holds it (delete-agent's) each say whether a run is at work
    /// in it cannot be told, and why. Red where an unread lock is taken for one nobody holds, or its arm is dropped from any.
    /// </summary>
    /// <param name="damaged">Whether the lock is damaged rather than denied to reads.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunLockThatCannotBeRead_KeepsTheWorktree_InItsCode_InTheDeletionItsDryRunAndWhatHoldsIt(bool damaged)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        IFileSystem disk = damaged ? harness.FileSystem : new LockFileUnread(harness.FileSystem, layout.LockFile);
        var service = Over(harness, disk);

        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        File.WriteAllText(layout.LockFile, "{ not a lock");

        var unread = Assert.Throws<HarnessException>(
            () => new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord).HeldBy(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0]));
        var kept = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var measured = await service.MeasureDeletionAsync(temp.Path, "wt", deleteEvidence: false, discardUncommitted: false, asItsAgent: false, cancellationToken);
        var asked = await service.CopiesHeldAsync("wt", layout, created.Path, cancellationToken: cancellationToken);

        Assert.Equal(damaged ? HarnessExit.Refused : HarnessExit.FileFailed, unread.ExitCode);
        Assert.Equal(
            (unread.ExitCode, $"Worktree 'wt' was not deleted: whether a run is at work in it cannot be told. {ReportText.Sentence(unread.Message)} Put that right and try again, or pass --force to delete it all the same. Nothing was removed."),
            (kept.Outcome.ExitCode, kept.Outcome.Message));
        Assert.Equal((kept.Outcome.ExitCode, kept.Outcome.Message), (measured!.ExitCode, measured.Message));
        Assert.Equal($"whether a run is at work in the worktree cannot be told: {unread.Message.TrimEnd('.')}", Assert.Single(asked.Lines).Line);
        Assert.Equal(unread.ExitCode, asked.Stop?.ExitCode);
        Assert.True(File.Exists(Path.Combine(created.Path, ".git")));
    }

    /// <summary>
    /// Forced, a worktree whose place its run lock cannot tell - where it leads cannot be walked to, so the lock cannot key
    /// it - is deleted all the same, the line saying why whether a run is at work in it could not be told (the
    /// UntoldPathException arm of WorktreeService.TakenAsync). Red where that place ends a forced deletion, or goes unsaid.
    /// </summary>
    [Fact]
    public async Task AWorktreeItsRunLockCannotPlace_IsDeletedForced_SayingWhyNoRunCouldBeToldAtWork()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(new TreeUnplaced(harness.FileSystem, created.Path), harness.Output, harness.Identity, harness.HostCopyRecord);
        var service = new WorktreeService(
            harness.ContextLoader, harness.GitClient, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(harness.FileSystem), runLock, harness.ProcessContext);
        var place = await Assert.ThrowsAsync<UntoldPathException>(
            () => runLock.TryAcquireAsync(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0], cancellationToken));

        var forced = await service.DeleteAsync(temp.Path, "wt", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.Contains(
            $"whether a run is at work in the worktree could not be told: {KnownCauses.Refusal(place).Message.TrimEnd('.')}; --force deletes it all the same",
            forced.Outcome.Details ?? []);
        Assert.False(Directory.Exists(created.Path));
    }

    /// <summary>
    /// Who holds a worktree whose place its run lock cannot tell - where it leads cannot be walked to, so the lock cannot key it -
    /// is answered by the measure of its deletion as why that cannot be told, never raised: a line in the words of the refusal
    /// the place comes to, the removal ending at that place, as the one reader of who holds answers what its reading met beside
    /// a lock file that does not read. Red where only a lock file that does not read is answered there and the place is raised
    /// (WorktreeService.HolderOf, RunLock.Unread).
    /// </summary>
    [Fact]
    public async Task WhoHoldsAWorktreeItsRunLockCannotPlace_IsAnsweredByTheMeasure_TheRemovalEndingAtThatPlace()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(new TreeUnplaced(harness.FileSystem, created.Path), harness.Output, harness.Identity, harness.HostCopyRecord);
        var service = new WorktreeService(
            harness.ContextLoader, harness.GitClient, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(harness.FileSystem), runLock, harness.ProcessContext);
        var place = await Assert.ThrowsAsync<UntoldPathException>(
            () => runLock.TryAcquireAsync(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0], cancellationToken));
        var refused = KnownCauses.Refusal(place);

        var asked = await service.CopiesHeldAsync("wt", layout, created.Path, cancellationToken: cancellationToken);

        Assert.Contains($"whether a run is at work in the worktree cannot be told: {refused.Message.TrimEnd('.')}", asked.Lines.Select(line => line.Line));
        Assert.Equal(refused.ExitCode, asked.Stop?.ExitCode);
        Assert.NotNull(asked.Stop?.Place);
        Assert.True(Directory.Exists(created.Path));
    }

    /// <summary>
    /// An entry of the run lock naming a tree past a place the walk cannot see past is met by both readings of who holds a
    /// worktree's deletion asks - the worktree's own lock (WorktreeService.HolderOf) and the reading of who holds what the
    /// --apply takes (TreeHolders.Read) - and each says it in the one wording of it: the refusal the place comes to, its remedy
    /// with it (13), the place carried on; so what could not be told names it once. Red where the reading keeps the place's
    /// bare words, which name it a second time beside the worktree's own lock and drop its remedy (HeldFailure.Worded).
    /// </summary>
    [Fact]
    public async Task AnEntryPastAPlace_IsSaidInTheOneWordingOfIt_ByTheWorktreesOwnLockAndTheReadingOfWhoHolds_AndNamedOnce()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;

        await using var after = await harness.RunLock.AcquireAsync(layout, Testing(elsewhere, RunId.New()), cancellationToken);

        var unplaced = new TreeUnplaced(harness.FileSystem, elsewhere);
        var runLock = new RunLock(unplaced, harness.Output, harness.Identity, harness.HostCopyRecord);
        var service = new WorktreeService(
            harness.ContextLoader, harness.GitClient, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(harness.FileSystem), runLock, harness.ProcessContext);
        var refused = KnownCauses.Refusal(Assert.Throws<UntoldPathException>(() => unplaced.ResolveLinks(elsewhere)));
        var words = refused.Message.TrimEnd('.');

        var asked = await service.CopiesHeldAsync("wt", layout, created.Path, cancellationToken: cancellationToken);
        var read = new TreeHolders(runLock, harness.Slots, harness.Identity).Read(
            layout,
            harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path),
            [],
            asked);

        Assert.Contains($"whether a run is at work in the worktree cannot be told: {words}", asked.Lines.Select(line => line.Line));
        Assert.Equal((HarnessExit.Refused, refused.Message), (read.FirstFailed?.Failure.ExitCode, read.FirstFailed?.Failure.Message));
        Assert.Equal(Path.GetFullPath(elsewhere), Path.GetFullPath(read.FirstFailed!.Failure.Untold!.Path));
        Assert.Equal((HeldFailureMet.Hold, $"who holds what --apply needs cannot be told: {words}"), (read.FirstFailed.Met, read.FirstFailed.Said));
        Assert.Equal([words], read.Untold.Select(untold => untold.Why));
        Assert.True(Directory.Exists(created.Path));
    }

    /// <summary>
    /// A worktree a run holds, in a run lock whose next entry names a tree whose walk the disk would not give, keeps the worktree
    /// alike in its deletion and in that deletion's measure: who holds it cannot be told, in the code and words of what kept it
    /// from being told (16), the lock keying every entry before it weighs any - never the run held by its measure (13) where
    /// its --apply's take ends in the lock that could not be taken. Red where who holds the worktree keys only as far as its
    /// first holder (RunLock.HeldIn, through WorktreeService.HolderOf).
    /// </summary>
    [Fact]
    public async Task AWorktreeARunHolds_BeforeAnEntryWhoseTreeCannotBeKeyed_IsKeptAlike_ByItsDeletionAndItsMeasure()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;

        await using var holder = await harness.RunLock.AcquireAsync(layout, Testing(created.Path, RunId.New()), cancellationToken);
        await using var after = await harness.RunLock.AcquireAsync(layout, Testing(elsewhere, RunId.New()), cancellationToken);

        var runLock = new RunLock(new RunLockTests.WalkFails(harness.FileSystem, elsewhere), harness.Output, harness.Identity, harness.HostCopyRecord);
        var service = new WorktreeService(
            harness.ContextLoader, harness.GitClient, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(harness.FileSystem), runLock, harness.ProcessContext);
        var untold = Assert.Throws<HarnessException>(() => runLock.HeldBy(layout, harness.RunLock.LocalTreesWhole(RunLock.RemovalCommand, RunId.New(), created.Path)[0]));

        var kept = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var measured = await service.MeasureDeletionAsync(temp.Path, "wt", deleteEvidence: false, discardUncommitted: false, asItsAgent: false, cancellationToken);

        Assert.Equal(
            (HarnessExit.FileFailed, $"Worktree 'wt' was not deleted: whether a run is at work in it cannot be told. {ReportText.Sentence(untold.Message)} Put that right and try again, or pass --force to delete it all the same. Nothing was removed."),
            (kept.Outcome.ExitCode, kept.Outcome.Message));
        Assert.Equal((kept.Outcome.ExitCode, kept.Outcome.Message), (measured!.ExitCode, measured.Message));
        Assert.Equal(OutcomeCause.None, kept.Outcome.Cause);
        Assert.True(File.Exists(Path.Combine(created.Path, ".git")));
    }

    /// <summary>A disk on which where <paramref name="tree"/> leads cannot be walked to, as under a directory this user may not look in.</summary>
    private sealed class TreeUnplaced(IFileSystem inner, string tree) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(tree), StringComparison.OrdinalIgnoreCase)
                ? throw new UntoldPathException(path, Path.GetDirectoryName(tree)!, "is a directory this process may not look in")
                : base.ResolveLinks(path);
    }

    /// <summary>A disk that will not read the run lock's file, as one whose permissions forbid it, and reads every other.</summary>
    private sealed class LockFileUnread(IFileSystem inner, string lockFile) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(lockFile), StringComparison.OrdinalIgnoreCase)
                ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.")
                : base.OpenRead(path);
    }

    /// <summary>What a test of <paramref name="tree"/>'s debug variant holds of it, under <paramref name="run"/>.</summary>
    private static LockRequest Testing(string tree, RunId run)
        => new() { Host = HostId.Local.ToString(), Tree = tree, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" };

    /// <summary>The worktree service over <paramref name="disk"/>, its run lock written through it as well.</summary>
    private static WorktreeService Over(HarnessFactory harness, IFileSystem disk, LocalSyncTransport? local = null)
        => new(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, local ?? harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

    /// <summary>A disk on which <paramref name="then"/> is done once what another program holds in the worktree is asked: the last check of its deletion.</summary>
    private sealed class OnceAskedWhatHoldsIt(IFileSystem inner, Action then) : PassThroughFileSystem(inner)
    {
        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        {
            var held = base.FindHeld(path, cancellationToken);

            then();
            return held;
        }
    }

    /// <summary>The real file system, counting each whole write of <paramref name="file"/>.</summary>
    private sealed class WritesCounted(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the file was written whole.</summary>
        public int Written { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Count(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Count(path);
            base.WriteAtomicIntoExisting(path, write, cancellationToken);
        }

        private void Count(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            {
                Written++;
            }
        }
    }

    /// <summary>
    /// A disk that will not write the run lock's file, raising <paramref name="why"/>, and writes every other; <paramref name="first"/>,
    /// where given, is done as the first such write fails, before it raises.
    /// </summary>
    private sealed class LockFileUnwritten(IFileSystem inner, string lockFile, Exception why, Action? first = null) : PassThroughFileSystem(inner)
    {
        private Action? _first = first;

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(lockFile), StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Exchange(ref _first, null)?.Invoke();
                throw why;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// The repository's own lock file that does not read ends the removal of a worktree's leg copies once, naming the file, in
    /// the dry run and in the deletion alike - never said as each of them's, as it is no copy's own fact - and nothing is
    /// removed. Red where each copy is asked about and left for it.
    /// </summary>
    /// <param name="measured">Whether only what the deletion would leave is asked.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRepositorysUnreadLock_EndsTheRemovalOfAWorktreesLegCopiesOnce_NeverSaidAsEachOnes(bool measured)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copies = new[] { "357e24c", "357e24d" }.Select(key => Path.Combine(created.Path, ".legs", key)).ToList();

        foreach (var copy in copies)
        {
            await LegCopyAsync(harness, copy, cancellationToken);
        }

        var layout = new HarnessLayout(temp.Path, temp.Path);

        File.WriteAllText(layout.LockFile, "not a lock");

        IReadOnlyList<string> said;

        if (measured)
        {
            said = [.. (await harness.WorktreeService.CopiesHeldAsync("wt", layout, created.Path, cancellationToken: cancellationToken)).Lines.Select(line => line.Line)];
            Assert.StartsWith($"the leg copies kept in it could not be removed: The run lock '{layout.LockFile}'", Assert.Single(said), StringComparison.Ordinal);
        }
        else
        {
            var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

            Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
            Assert.Contains($"The run lock '{layout.LockFile}'", refused.Outcome.Message, StringComparison.Ordinal);
            said = [refused.Outcome.Message, .. refused.Outcome.Details ?? []];
        }

        Assert.DoesNotContain(said, line => copies.Exists(copy => line.Contains(copy, StringComparison.Ordinal)));
        Assert.All(copies, copy => Assert.True(Directory.Exists(copy)));
    }

    /// <summary>
    /// Who holds the copies kept in a worktree is measured by its removal's own measure, the one owner of the families' order and
    /// of where the asking ends: the mutation workers first, the first family that cannot be looked for ending it - in its own
    /// code where their slot would not be listed (16), the place the look at the leg copies met past it deciding nothing; naming
    /// the place (13) where the look at the workers could not see past one, the leg copies' slot that would not be listed past it
    /// deciding nothing - and the family past that end asked all the same, its line kept apart, for who holds its copies alone.
    /// Red where the measure stops at its end without asking the later family, or where what comes past the end decides it
    /// (WorktreeService.RemoveCopiesAsync).
    /// </summary>
    /// <param name="placeFirst">Whether the look at the workers meets the place, and the leg copies' slot would not be listed; else the other way round.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhoHoldsTheCopiesKeptInAWorktree_EndsWhereItsRemovalEnds_AndAsksPastThatForHoldersAlone(bool placeFirst)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var workers = Directory.CreateDirectory(Path.Combine(created.Path, HarnessLayout.MutationsDirectoryName)).FullName;
        var legs = Directory.CreateDirectory(Path.Combine(created.Path, HarnessLayout.LegsDirectoryName)).FullName;
        var untold = new UntoldOn(new CannotList(harness.FileSystem, placeFirst ? legs : workers, denied: false), nameof(IFileSystem.EnumerateDirectories), placeFirst ? workers : legs);

        var asked = await harness.Worktrees(untold).CopiesHeldAsync("wt", new HarnessLayout(temp.Path, temp.Path), created.Path, cancellationToken: cancellationToken);
        var place = untold.Raised[0];
        var pastSeeing = $"which copies kept in it a run or a sweep holds cannot be told: {KnownCauses.Refusal(place).Message.TrimEnd('.')}";
        var workersUnlooked = $"the mutation workers kept in it could not be removed: '{workers}' could not be looked in: the disk would not say; '{ToolPackage.Command} {WorktreeService.DeleteCommand} wt' removes them once that is put right";
        var legsUnlooked = $"the leg copies kept in it could not be removed: '{legs}' could not be looked in: the disk would not say";

        Assert.Equal(placeFirst ? [pastSeeing] : [workersUnlooked], asked.Lines.Select(line => line.Line));
        Assert.Equal(placeFirst ? [legsUnlooked] : [pastSeeing], asked.Past.Select(line => line.Line));
        Assert.Equal(placeFirst ? KeptCopiesEnd.At(place) : KeptCopiesEnd.Coded(HarnessExit.FileFailed), asked.Stop);
    }

    /// <summary>
    /// The repository's lock file that stops reading once a worktree's first leg copy has gone keeps no other: every copy was
    /// asked about in one question and moved out of a run's way in its window, so each goes, and all are said. Red where each copy
    /// is asked in a question of its own (LocalSyncTransport.RemoveInSlotAsync): the second meets the lock, and is left.
    /// </summary>
    [Fact]
    public async Task TheRepositorysLock_UnreadOnceALegCopyHadGone_KeepsNoOther_AllAskedInOneQuestion()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var copies = new[] { "357e24c", "357e24d", "357e24e" }.Select(key => Path.Combine(created.Path, ".legs", key)).ToList();

        foreach (var copy in copies)
        {
            await LegCopyAsync(harness, copy, cancellationToken);
        }

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var size = copies.Sum(harness.FileSystem.DirectorySize);
        var disk = new DoesOnceRemoved(harness.FileSystem, RemovalAside.Of(copies[0]), () => File.WriteAllText(layout.LockFile, "not a lock"));
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var kept = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(
            $"removed 3 leg copy(ies) kept in it, {DiskSpace.Size(size)}: {string.Join(", ", copies.Select(copy => $"'{copy}'"))}",
            Assert.Single(kept.Outcome.Details ?? [], line => line.Contains("leg cop", StringComparison.Ordinal)));
        Assert.Equal([false, false, false], copies.Select(Directory.Exists));
    }

    /// <summary>
    /// Which copy keeps a worktree - a mutation worker or a leg copy - and the code its deletion ends in are decided across
    /// both families by the one rule inside one removal (<see cref="WorkersRemoval.Kept"/>, <see cref="WorkersRemoval.ExitCode"/>):
    /// the kind the verdict ranks first, the highest code among those, whichever family holds it - never the workers first
    /// because they are asked first. A copy whose marker the disk would not give (16, file-failed) keeps it, in 16, beside
    /// one whose marker does not hold what the harness writes (13, failed) and beside one held (refused-locked), whichever
    /// family either is in; a copy held beside one whose marker does not hold what the harness writes keeps it 13, said as
    /// held, and never a wait: the other is there once its holder has ended, so the caller is told to wait and to put that right
    /// (WorkersGone.Waits). Red where the workers' copy keeps the worktree whenever one does, a copy not removed for a file
    /// the harness met is weighed as failed, or a held copy ranked first is a wait whatever stands beside it.
    /// </summary>
    [Theory]
    [InlineData("damaged", "ungiven", false, HarnessExit.FileFailed)]
    [InlineData("ungiven", "damaged", true, HarnessExit.FileFailed)]
    [InlineData("ungiven", "held", true, HarnessExit.FileFailed)]
    [InlineData("held", "ungiven", false, HarnessExit.FileFailed)]
    [InlineData("damaged", "held", false, HarnessExit.Refused)]
    [InlineData("held", "damaged", true, HarnessExit.Refused)]
    public async Task TheCopyThatKeepsAWorktree_IsDecidedAcrossBothFamilies_ByTheOneRuleOfARemoval(string workerIs, string copyIs, bool workerKeeps, int code)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var copy = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        string MarkerOf(string kept) => Path.Combine(kept, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);
        string? Is(string state) => workerIs == state ? MarkerOf(worker) : copyIs == state ? MarkerOf(copy) : null;
        var ungiven = Is("ungiven");

        if (Is("damaged") is { } damaged)
        {
            File.WriteAllText(damaged, "{}");
        }

        if (workerIs == "held")
        {
            var copies = new WorkerCopies(SyncKit.Service(harness), harness.LocalTransport, harness.FileSystem, harness.Output, harness.Identity, MutationService.CommandName);

            Assert.True(copies.Claim(worker, RunId.New()).Taken);
        }

        await using var taken = copyIs == "held"
            ? await new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord).AcquireAsync(
                new HarnessLayout(temp.Path, temp.Path),
                new LockRequest { Host = HostId.Local.ToString(), Tree = copy, Variant = "debug", Scope = LockScope.TreeShared, RunId = RunId.New(), Command = "test" },
                cancellationToken)
            : null;

        IFileSystem disk = ungiven is null ? harness.FileSystem : new Held(harness.FileSystem, ungiven, denied: true);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var refused = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var (kept, member) = workerKeeps ? (worker, MutationWorkers.Member) : (copy, DssHarness.Core.Legs.LegCopies.Member);
        var heldKeeps = code == HarnessExit.Refused;
        var keeping = heldKeeps
            ? $"Worktree 'wt' was not deleted: a {member} kept in it is in use - '{kept}': "
            : $"Worktree 'wt' was not deleted: a {member} kept in it could not be removed - its marker cannot be read: '{ungiven}' records how '{kept}' came to be, and the disk would not give it: ";

        Assert.Equal((code, OutcomeCause.None), (refused.Outcome.ExitCode, refused.Outcome.Cause));
        Assert.StartsWith(keeping, refused.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            (heldKeeps ? ". Wait for it to end, and put right what else keeps it, said above" : ". Put that right and try again")
                + ", or pass --force to delete the worktree with that copy in it. Nothing was removed.",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(worker));
        Assert.True(Directory.Exists(copy));
    }

    /// <summary>
    /// A mutation worker whose claim cannot be read keeps its worktree in the code of what kept it from being told whether a
    /// sweep holds it (<see cref="WorkerLeft.Untold"/>): 13, failed, where the claim does not read as one; 16, file-failed,
    /// where the disk would not give it - never a hold, so never a wait, since nothing waiting ends is known to keep it, and
    /// nothing removed. Red where a claim that cannot be read is read as a hold: refused-locked, a caller told to wait.
    /// </summary>
    /// <param name="denied">Whether the disk would not give the claim, rather than the claim not reading as one.</param>
    /// <param name="code">The code the deletion ends in.</param>
    [Theory]
    [InlineData(false, HarnessExit.Refused)]
    [InlineData(true, HarnessExit.FileFailed)]
    public async Task AWorkerWhoseClaimCannotBeRead_KeepsItsWorktreeInThatCode_NeverAWait(bool denied, int code)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var claim = DirectoryClaims.OwnerFile(worker, MutationWorkers.ClaimSuffix);

        File.WriteAllText(claim, "{ this is no claim");

        IFileSystem disk = denied ? new Held(harness.FileSystem, claim, denied: true) : harness.FileSystem;
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var refused = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal((code, OutcomeCause.None), (refused.Outcome.ExitCode, refused.Outcome.Cause));
        Assert.StartsWith(
            $"Worktree 'wt' was not deleted: a {MutationWorkers.Member} kept in it could not be removed - The mutation worker's claim file '{claim}' could not be read: ",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(" Nothing was removed.", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Wait for it to end", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(worker));
    }

    /// <summary>
    /// A mutation worker alone whose marker does not hold what the harness writes keeps its worktree in the code of what left
    /// it so, 13 (<see cref="WorkerLeft.ExitCode"/>), weighed failed, which waiting never ends: never the code its verdict
    /// alone gives (20), and never a wait. Red where a deletion kept by a worker ends in its removal's verdict's code.
    /// </summary>
    [Fact]
    public async Task AWorkerAloneWhoseMarkerDoesNotHoldWhatTheHarnessWrites_KeepsItsWorktreeIn13_NeverAWait()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        File.WriteAllText(Path.Combine(worker, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (refused.Outcome.ExitCode, refused.Outcome.Cause));
        Assert.StartsWith($"Worktree 'wt' was not deleted: a {MutationWorkers.Member} kept in it could not be removed - ", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            "Put that right and try again, or pass --force to delete the worktree with that copy in it. Nothing was removed.",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(worker));
    }

    /// <summary>
    /// A mutation worker a running sweep holds, beside leg copies that cannot be looked for, ends the deletion by the one
    /// ranking of a removal that leaves copies, which its message, its cause and its code all read: leg copies a full disk
    /// kept from being looked for (file-failed, 16) rank before the held worker, so the deletion says that failure, never
    /// a wait, in 16; leg copies a failure of a program kept from it (failed, 20) rank after the held worker, so the
    /// deletion says the worker is in use, to be waited for and what else keeps it put right, in 13 - no wait alone, so no
    /// caller is told to wait. Either way every line of what became of the
    /// copies is said with it, the held worker's and the failure's. Red where the message and the cause read the held
    /// worker first while the code reads the failure first, or where a deletion the failure ends says none of the lines.
    /// </summary>
    /// <param name="full">Whether a full disk kept the leg copies from being looked for, rather than a program's failure.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHeldWorkerBesideLegCopiesThatCannotBeLookedFor_EndsTheDeletionByOneRanking(bool full)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var copy = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        var copies = new WorkerCopies(SyncKit.Service(harness), harness.LocalTransport, harness.FileSystem, harness.Output, harness.Identity, MutationService.CommandName);

        Assert.True(copies.Claim(worker, RunId.New()).Taken);

        IFileSystem blind = full
            ? new CannotList(harness.FileSystem, Path.Combine(created.Path, HarnessLayout.LegsDirectoryName), denied: false)
            : new CannotWeigh(harness.FileSystem, copy, new HarnessException(HarnessExit.CommandFailed, "the disk would not say."));
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, blind, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(blind), new RunLock(blind, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var refused = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(
            (full ? HarnessExit.FileFailed : HarnessExit.Refused, OutcomeCause.None),
            (refused.Outcome.ExitCode, refused.Outcome.Cause));

        if (full)
        {
            Assert.Equal(
                $"The copies kept in worktree 'wt' could not be removed: '{Path.Combine(created.Path, HarnessLayout.LegsDirectoryName)}' could not be looked in: "
                + "the disk would not say. Nothing of the worktree was removed: put that right and try again, or pass --force to delete the "
                + "worktree with them in it.",
                refused.Outcome.Message);
        }
        else
        {
            Assert.StartsWith($"Worktree 'wt' was not deleted: a {MutationWorkers.Member} kept in it is in use - '{worker}': ", refused.Outcome.Message, StringComparison.Ordinal);
            Assert.EndsWith(
                ". Wait for it to end, and put right what else keeps it, said above, or pass --force to delete the worktree with that copy in it. Nothing was removed.",
                refused.Outcome.Message,
                StringComparison.Ordinal);
        }

        // Every line of what became of the copies is said with the outcome, whichever ranks first: the held worker beside
        // the failure that kept the leg copies from being looked for.
        var details = refused.Outcome.Details ?? [];

        Assert.Equal(2, details.Count);
        Assert.StartsWith($"left the {MutationWorkers.Member} '{worker}' kept in it: ", details[0], StringComparison.Ordinal);
        Assert.EndsWith("; 'dssharness delete-worktree wt' removes it once nothing holds it", details[0], StringComparison.Ordinal);
        Assert.StartsWith("the leg copies kept in it could not be removed: ", details[1], StringComparison.Ordinal);
        Assert.EndsWith("the disk would not say", details[1], StringComparison.Ordinal);

        if (full)
        {
            Assert.Equal(
                $"the leg copies kept in it could not be removed: '{Path.Combine(created.Path, HarnessLayout.LegsDirectoryName)}' could not be looked in: "
                    + "the disk would not say",
                details[1]);
        }

        Assert.True(Directory.Exists(created.Path));
        Assert.True(Directory.Exists(worker));
        Assert.True(Directory.Exists(copy));
    }

    /// <summary>
    /// A mutation worker whose marker does not hold what the harness writes (failed, 13), beside leg copies whose place the
    /// listing could not look in (<see cref="WorktreeInspector.CouldNotBeLookedIn"/>, file-failed, 16), ends the deletion in
    /// 16, said as the listing's failure: the family is weighed by the one map of the code copies were left with
    /// (<see cref="Verdicts.OfACopyLeft"/>), its file failure ranked before the worker's refusal - and the worker's refusal is
    /// failed, never poisoned, ranked before everything. Red where a copy left for a refusal is read as a defect, or where the
    /// worker, asked first, ends the deletion.
    /// </summary>
    [Fact]
    public async Task AWorkerLeftForARefusalBesideLegCopiesTheListingCouldNotLookIn_EndsTheDeletionIn16_SayingTheListingsFailure()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareCommittedAsync(temp);
        var created = await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        Assert.True(created.Succeeded, created.Outcome.Message);

        var worker = await WorkerAsync(harness, Slot(created.Path, "357e24cw-1"), cancellationToken);
        var copy = await LegCopyAsync(harness, Path.Combine(created.Path, ".legs", "357e24c"), cancellationToken);
        File.WriteAllText(Path.Combine(worker, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");

        var disk = new CannotList(harness.FileSystem, Path.Combine(created.Path, HarnessLayout.LegsDirectoryName), denied: false);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, disk, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(disk), new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), harness.ProcessContext);

        var refused = await service.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal((HarnessExit.FileFailed, OutcomeCause.None), (refused.Outcome.ExitCode, refused.Outcome.Cause));
        Assert.Equal(
            $"The copies kept in worktree 'wt' could not be removed: '{Path.Combine(created.Path, HarnessLayout.LegsDirectoryName)}' could not be looked in: "
            + "the disk would not say. Nothing of the worktree was removed: put that right and try again, or pass --force to delete the "
            + "worktree with them in it.",
            refused.Outcome.Message);
        Assert.True(Directory.Exists(worker));
        Assert.True(Directory.Exists(copy));
    }

    /// <summary>A leg's copy as a sync makes one: marked as the harness's, a repository of its own, holding a file.</summary>
    private static async Task<string> LegCopyAsync(HarnessFactory harness, string path, CancellationToken cancellationToken)
    {
        await harness.LocalTransport.CreateRootAsync(path, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "main.c"), "int main;");

        return path;
    }

    /// <summary>A mutation worker as a sync makes one: marked as the harness's, a repository of its own, holding a file.</summary>
    private static async Task<string> WorkerAsync(HarnessFactory harness, string path, CancellationToken cancellationToken)
    {
        await harness.LocalTransport.CreateRootAsync(path, CopyMark.Complete, cancellationToken);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "main.c"), "int main;");

        return path;
    }

    [Fact]
    public async Task CreateAsync_AcceptsTheDefaultReserve_WhenThePathLimitIsRaised()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp, new WorktreeSettings { PathLimit = 4096 });

        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, "wt", useRandomName: false, TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
    }

    [Fact]
    public async Task DeleteAsync_RemovesTheWorktree_AndItsRegistration()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "wt");
        await harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));

        var worktrees = (await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed;
        Assert.DoesNotContain(worktrees, worktree => PathAssert.AreSame(path, worktree.Path));
    }

    [Fact]
    public async Task DeleteAsync_RefusesAWorktreeWithAModifiedFile()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "modified");
        await harness.WorktreeService.CreateAsync(temp.Path, "modified", useRandomName: false, cancellationToken);
        File.WriteAllText(Path.Combine(path, "README.md"), "modified");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "modified", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        await AssertRefusedOverUncommittedWorkAsync(harness, outcome, path, "README.md");
    }

    [Fact]
    public async Task DeleteAsync_RefusesAWorktreeWithAStagedChange()
    {
        // Once staged, the work tree matches the index, and only the index differs from the
        // commit: a check that compared the work tree with the index would find nothing.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "staged");
        await harness.WorktreeService.CreateAsync(temp.Path, "staged", useRandomName: false, cancellationToken);
        File.WriteAllText(Path.Combine(path, "README.md"), "staged");
        await harness.RunGitAsync(path, ["add", "README.md"], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "staged", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        await AssertRefusedOverUncommittedWorkAsync(harness, outcome, path, "README.md");
    }

    [Fact]
    public async Task DeleteAsync_RefusesAWorktreeWithAnUntrackedFile()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "untracked");
        await harness.WorktreeService.CreateAsync(temp.Path, "untracked", useRandomName: false, cancellationToken);
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "untracked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        await AssertRefusedOverUncommittedWorkAsync(harness, outcome, path, "notes.txt");
    }

    [Fact]
    public async Task DeleteAsync_Refusal_NamesAFewChanges_AndCountsTheRest()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "many");
        await harness.WorktreeService.CreateAsync(temp.Path, "many", useRandomName: false, cancellationToken);

        foreach (var file in new[] { "a.txt", "b.txt", "c.txt", "d.txt", "e.txt" })
        {
            File.WriteAllText(Path.Combine(path, file), "never committed");
        }

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "many", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(
            "Worktree 'many' was not deleted, because it has 5 uncommitted change(s) that would be lost: a.txt, b.txt, c.txt, d.txt, e.txt (commit them to a branch, run 'git stash -u', or pass --discard-uncommitted to delete them with the worktree); fix that, or pass --force to delete it anyway.",
            outcome.Outcome.Message);
    }

    [Fact]
    public async Task DeleteAsync_RemovesAWorktreeHoldingOnlyIgnoredFiles()
    {
        // Build output is ignored, and a build makes it again. Counting it would refuse every
        // worktree that has ever been built.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        File.AppendAllText(temp.Combine(".gitignore"), "\nbuild/\n*.log\n");
        await harness.CommitAllAsync(temp.Path, "ignore build output", cancellationToken);
        var path = HarnessFactory.WorktreePath(temp.Path, "built");
        await harness.WorktreeService.CreateAsync(temp.Path, "built", useRandomName: false, cancellationToken);
        Directory.CreateDirectory(Path.Combine(path, "build"));
        File.WriteAllText(Path.Combine(path, "build", "app.dll"), "binary");
        File.WriteAllText(Path.Combine(path, "test.log"), "log");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "built", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task DeleteAsync_WithForce_RemovesAWorktreeWithUncommittedWork()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "dirty");
        await harness.WorktreeService.CreateAsync(temp.Path, "dirty", useRandomName: false, cancellationToken);
        File.WriteAllText(Path.Combine(path, "scratch.txt"), "uncommitted");
        File.WriteAllText(Path.Combine(path, "README.md"), "modified");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "dirty", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task DeleteAsync_WithDiscardUncommitted_DeletesUncommittedWork_SayingHowMuchItDiscarded()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "landed");
        await harness.WorktreeService.CreateAsync(temp.Path, "landed", useRandomName: false, cancellationToken);
        File.WriteAllText(Path.Combine(path, "README.md"), "modified");
        File.WriteAllText(Path.Combine(path, "b.txt"), "staged");
        await harness.RunGitAsync(path, ["add", "b.txt"], cancellationToken);
        File.WriteAllText(Path.Combine(path, "c.txt"), "never committed");
        Directory.CreateDirectory(Path.Combine(path, "d"));
        File.WriteAllText(Path.Combine(path, "d", "e.txt"), "never committed either");

        var outcome = await harness.WorktreeService.DeleteAsync(
            temp.Path, "landed", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Contains(
            outcome.Outcome.Details ?? [],
            line => line.StartsWith("discarded 4 uncommitted change(s): README.md, b.txt, c.txt, d", StringComparison.Ordinal) && !line.Contains(" more", StringComparison.Ordinal));

        var worktrees = (await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed;
        Assert.DoesNotContain(worktrees, worktree => PathAssert.AreSame(path, worktree.Path));
    }

    [Fact]
    public async Task DeleteAsync_WithDiscardUncommitted_SaysNothingOfDiscarding_WhenNothingWasUncommitted()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.WorktreeService.CreateAsync(temp.Path, "clean", useRandomName: false, cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(
            temp.Path, "clean", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.DoesNotContain(outcome.Outcome.Details ?? [], detail => detail.Contains("discarded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeleteAsync_FailsForAWorktreeWhoseStatusGitCannotRead_DeletingNothing_UntilForced()
    {
        // git cannot read this worktree's index, so nothing is known about what it holds. That is
        // git failing to answer rather than a precondition, and --force must still get past it, or
        // the worktree could never be deleted.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "broken");
        await harness.WorktreeService.CreateAsync(temp.Path, "broken", useRandomName: false, cancellationToken);
        var gitDirectory = await harness.RunGitAsync(path, ["rev-parse", "--absolute-git-dir"], cancellationToken);
        File.WriteAllText(Path.Combine(gitDirectory.StandardOutput.Trim(), "index"), "not an index");

        var failed = await harness.WorktreeService.DeleteAsync(temp.Path, "broken", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.StartsWith("Could not read the repository status", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was deleted", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "broken", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task DeleteAsync_RefusesADirectoryThatIsNotAWorktreeOfItsOwn_UntilForced()
    {
        // Without its .git file, git answers for the main checkout around the directory, which
        // ignores everything under the worktrees directory. With that checkout committed and
        // clean, the answer would pass off the untracked file here as nothing at all.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.CommitAllAsync(temp.Path, "harness", cancellationToken);
        var path = HarnessFactory.WorktreePath(temp.Path, "orphan");
        await harness.WorktreeService.CreateAsync(temp.Path, "orphan", useRandomName: false, cancellationToken);
        File.Delete(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "orphan", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains("is not a worktree git can find", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("'git -C ", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains(" worktree repair'", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith("or pass --force to delete it anyway.", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(path, "notes.txt")), "The refused delete removed uncommitted work.");

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "orphan", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// A directory whose .git file and git's record are both gone - what a removal that stopped part way leaves - is
    /// refused naming --force for once its contents are looked at, and never git worktree repair, which has no record
    /// left to rebuild from.
    /// </summary>
    [Fact]
    public async Task DeleteAsync_RefusesADirectoryWithNoGitAndNoRecord_NamingForce_NeverRepair()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.CommitAllAsync(temp.Path, "harness", cancellationToken);
        var path = HarnessFactory.WorktreePath(temp.Path, "husk");
        await harness.WorktreeService.CreateAsync(temp.Path, "husk", useRandomName: false, cancellationToken);
        var gitDirectory = (await harness.RunGitAsync(path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        File.Delete(Path.Combine(path, ".git"));
        harness.FileSystem.DeleteDirectory(gitDirectory);

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "husk", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Equal(
            $"'{path}' is not a worktree, so what it holds cannot be checked: it holds no .git of its own, and git records no worktree there. "
            + "That is what a removal that stopped part way leaves, and what a directory made there by hand looks like, and git worktree repair "
            + $"has no record to rebuild it from. Look at what it holds, and once nothing in it is needed, run '{ToolPackage.Command} delete-worktree husk --force' to delete it.",
            refused.Outcome.Message);
        Assert.True(Directory.Exists(path));
    }

    /// <summary>A directory whose .git file names a record git no longer has is told apart from one with no .git at all.</summary>
    [Fact]
    public async Task DeleteAsync_RefusesADirectoryWhoseGitNamesNoRecord_NamingForce_NeverRepair()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.CommitAllAsync(temp.Path, "harness", cancellationToken);
        var path = HarnessFactory.WorktreePath(temp.Path, "stale");
        await harness.WorktreeService.CreateAsync(temp.Path, "stale", useRandomName: false, cancellationToken);
        var gitDirectory = (await harness.RunGitAsync(path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        harness.FileSystem.DeleteDirectory(gitDirectory);

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "stale", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.StartsWith(
            $"'{path}' is not a worktree, so what it holds cannot be checked: its .git names no worktree git records. ",
            refused.Outcome.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("worktree repair'", refused.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteAsync_StillRefusesADirectoryThatIsNotAWorktreeOfItsOwn_WhenUncommittedChangesAreToBeDiscarded()
    {
        // What such a directory holds was never checked, so there is nothing known to discard.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.CommitAllAsync(temp.Path, "harness", cancellationToken);
        var path = HarnessFactory.WorktreePath(temp.Path, "orphan");
        await harness.WorktreeService.CreateAsync(temp.Path, "orphan", useRandomName: false, cancellationToken);
        File.Delete(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");

        var refused = await harness.WorktreeService.DeleteAsync(
            temp.Path, "orphan", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains("is not a worktree git can find", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(path, "notes.txt")), "The refused delete removed uncommitted work.");
    }

    [Fact]
    public async Task DeleteAsync_ThenCreateAsync_CanReuseTheName()
    {
        // A registration left behind by the delete makes git refuse the name forever.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        await harness.WorktreeService.CreateAsync(temp.Path, "again", useRandomName: false, cancellationToken);
        await harness.WorktreeService.DeleteAsync(temp.Path, "again", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var recreated = await harness.WorktreeService.CreateAsync(temp.Path, "again", useRandomName: false, cancellationToken);

        Assert.True(recreated.Succeeded, recreated.Outcome.Message);
    }

    [Fact]
    public async Task DeleteAsync_RemovesAWorktreeNamedUnderAHigherLimit_AfterTheLimitIsLowered()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, WithRelaxedBudget(maxNameLength: 20));
        await harness.WorktreeService.CreateAsync(temp.Path, "a-longer-name", useRandomName: false, cancellationToken);

        harness.WriteConfig(temp.Path, new HarnessConfig { Worktrees = WithRelaxedBudget(maxNameLength: 10) });
        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "a-longer-name", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
    }

    [Fact]
    public async Task DeleteAsync_RefusesWhenTheWorktreeDoesNotExist()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "missing", force: false, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../..")]
    [InlineData("wt/../../..")]
    public async Task DeleteAsync_RejectsANameThatCouldReachOutsideTheWorktreesDirectory(string name)
    {
        // Forced, so no check of uncommitted work stands between the name and the delete.
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, name, force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, outcome.Outcome.ExitCode);
        Assert.True(File.Exists(HarnessFactory.ConfigPath(temp.Path)), "Something outside the worktrees directory was deleted.");
    }

    [Fact]
    public async Task ListAsync_ReportsNamesInOrder_AndIgnoresThePlaceholder()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        await harness.WorktreeService.CreateAsync(temp.Path, "beta", useRandomName: false, cancellationToken);
        await harness.WorktreeService.CreateAsync(temp.Path, "alpha", useRandomName: false, cancellationToken);

        Assert.Equal(["alpha", "beta"], (await harness.WorktreeService.ListAsync(temp.Path, cancellationToken)).Select(worktree => worktree.Name));
    }

    [Fact]
    public async Task ListAsync_IsEmpty_BeforeAnyWorktreeExists()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        Assert.Empty(await harness.WorktreeService.ListAsync(temp.Path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Worktrees_BelongToTheMainCheckout_WhenManagedFromInsideAWorktree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        await harness.WorktreeService.CreateAsync(temp.Path, "outer", useRandomName: false, cancellationToken);
        var outer = HarnessFactory.WorktreePath(temp.Path, "outer");

        // Creating from inside a worktree must add a sibling, never nest one, or the
        // worktrees directory becomes a tree rather than a flat list.
        var inner = await harness.WorktreeService.CreateAsync(outer, "inner", useRandomName: false, cancellationToken);

        Assert.True(inner.Succeeded, inner.Outcome.Message);
        PathAssert.Same(HarnessFactory.WorktreePath(temp.Path, "inner"), inner.Path);
        Assert.False(Directory.Exists(HarnessFactory.WorktreePath(outer, "inner")));
        Assert.Equal(["inner", "outer"], (await harness.WorktreeService.ListAsync(outer, cancellationToken)).Select(worktree => worktree.Name));

        var deleted = await harness.WorktreeService.DeleteAsync(outer, "inner", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
    }

    [Fact]
    public async Task EveryOperation_ReportsNotInitialised_BeforeInit()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);

        var create = await Assert.ThrowsAsync<HarnessException>(() =>
            harness.WorktreeService.CreateAsync(temp.Path, "wt", useRandomName: false, cancellationToken));
        var list = await Assert.ThrowsAsync<HarnessException>(() =>
            harness.WorktreeService.ListAsync(temp.Path, cancellationToken));

        Assert.Equal(HarnessExit.NotInitialized, create.ExitCode);
        Assert.Equal(HarnessExit.NotInitialized, list.ExitCode);
    }

    private static async Task<HarnessFactory> PrepareAsync(TempDirectory temp, WorktreeSettings? settings = null)
    {
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(
            temp.Path,
            TestContext.Current.CancellationToken,
            new HarnessConfig { Worktrees = settings ?? Relaxed });

        return harness;
    }

    /// <summary>
    /// A repository prepared as <see cref="PrepareAsync"/> prepares one, with what init wrote committed: every worktree
    /// made from it ignores what is made in its slots, as one made in a repository whose init is committed does.
    /// </summary>
    private static async Task<HarnessFactory> PrepareCommittedAsync(TempDirectory temp, WorktreeSettings? settings = null)
    {
        var harness = await PrepareAsync(temp, settings);

        await harness.CommitAllAsync(temp.Path, "init", TestContext.Current.CancellationToken);
        return harness;
    }

    private static WorktreeSettings WithRelaxedBudget(int maxNameLength) => new()
    {
        MaxNameLength = maxNameLength,
        PathBudgetReserve = Relaxed.PathBudgetReserve,
        PathBudgetMargin = Relaxed.PathBudgetMargin,
    };

    /// <summary>
    /// Asserts a delete was refused over uncommitted work, naming the changed file and the way
    /// past, and left the worktree as it was: the change still on disk, and git still tracking it.
    /// </summary>
    private static async Task AssertRefusedOverUncommittedWorkAsync(
        HarnessFactory harness,
        WorktreeOutcome outcome,
        string path,
        string changedFile)
    {
        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(changedFile, outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("--force", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(path, changedFile)), "The refused delete removed uncommitted work.");

        var worktrees = (await harness.GitClient.ListWorktreesAsync(path, TestContext.Current.CancellationToken)).Placed;
        Assert.Contains(worktrees, worktree => PathAssert.AreSame(path, worktree.Path));
    }
}

/// <summary>A disk that does <paramref name="then"/> once the directory <paramref name="gone"/> has been removed by its path.</summary>
internal sealed class DoesOnceRemoved(IFileSystem inner, string gone, Action then) : PassThroughFileSystem(inner)
{
    public override void DeleteDirectory(string path)
    {
        base.DeleteDirectory(path);

        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(gone), StringComparison.OrdinalIgnoreCase))
        {
            then();
        }
    }
}

/// <summary>
/// A disk on which the command is interrupted once the directory <paramref name="gone"/> has been removed, whichever way its
/// removal is asked: by its path, or by its name through the directory held that it is in, as what is in a copy is. Or, where
/// <paramref name="partWay"/>, once the first entry within it has been, whichever the system lists first: part way through
/// the removal of a directory that holds more than one.
/// </summary>
internal sealed class InterruptsOnceRemoved(IFileSystem inner, string gone, CancellationTokenSource interruption, bool partWay = false) : PassThroughFileSystem(inner)
{
    public override void DeleteDirectory(string path)
    {
        base.DeleteDirectory(path);
        Removed(path);
    }

    public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        => HeldDirectory.Hold(new Removals(this), anchor, directory, make, asked);

    private void Removed(string path)
    {
        var removed = Path.GetFullPath(path);
        var awaited = Path.GetFullPath(gone);

        if (partWay
            ? removed.StartsWith(awaited + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            : string.Equals(removed, awaited, StringComparison.OrdinalIgnoreCase))
        {
            interruption.Cancel();
        }
    }

    private sealed class Removals(InterruptsOnceRemoved disk) : PassThroughNative
    {
        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            base.Remove(parent, name, directory, path);
            disk.Removed(path);
        }
    }
}
