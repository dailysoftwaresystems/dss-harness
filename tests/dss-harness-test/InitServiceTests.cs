using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Codebase;
using DssHarness.Core.Commands;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Tools;

namespace DssHarness.Tests;

public sealed class VerifyGitServiceTests
{
    [Fact]
    public async Task VerifyAsync_ReportsNotARepository_OutsideOne()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var status = (await harness.VerifyGitService.VerifyAsync(
            temp.Path,
            TestContext.Current.CancellationToken)).Status;

        Assert.Equal(VerifyGitStatus.NotAGitRepository, status);
        Assert.Equal(2, (int)status);
    }

    [Fact]
    public async Task VerifyAsync_ReportsSuccess_InsideARepository()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);

        var status = (await harness.VerifyGitService.VerifyAsync(
            temp.Path,
            TestContext.Current.CancellationToken)).Status;

        Assert.Equal(VerifyGitStatus.Success, status);
        Assert.Equal(0, (int)status);
    }

    /// <summary>
    /// git its client's start found none of is not installed in verify-git's own contract - its exit 1, never a code
    /// outside it - in the words that client said it in, from what it kept: where no look could establish its place, with
    /// whether it was there could not be established said beside and the start's words; where a look found it nowhere,
    /// alone. Another program its owner said missing is let through as it came. Red where the client's saying leaves
    /// verify-git as it came (VerifyGitService.VerifyAsync, UnplacedStarts.OrSaidMissingAsync).
    /// </summary>
    [Fact]
    public async Task VerifyAsync_SaysGitNotInstalled_WhereOnlyItsStartFoundItMissing()
    {
        const string Why = "Executable 'git' was not found on PATH";
        var git = Substitute.For<IGitClient>();
        git.IsInstalled().Returns(true);
        git.IsRepositoryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new ProgramMissingException(GitClient.GitExecutable, Why, GitClient.Missing(Why))));
        var service = VerifyingGit.Of(git);

        var verified = await service.VerifyAsync("/repo", TestContext.Current.CancellationToken);
        var outcome = service.Outcome("/repo", verified);

        git.IsRepositoryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new ProgramMissingException(GitClient.GitExecutable, null, GitClient.Missing(null))));

        var nowhere = await service.VerifyAsync("/repo", TestContext.Current.CancellationToken);

        Assert.Equal(
            (VerifyGitStatus.GitNotInstalled, 1, "git is not installed or not on PATH: whether it is there could not be established before it started, and its "
                + "start found none (Executable 'git' was not found on PATH)."),
            (verified.Status, outcome.ExitCode, outcome.Message));
        Assert.Equal(
            (VerifyGitStatus.GitNotInstalled, 1, "git is not installed or not on PATH."),
            (nowhere.Status, service.Outcome("/repo", nowhere).ExitCode, service.Outcome("/repo", nowhere).Message));

        git.IsRepositoryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new ProgramMissingException("ssh", Why, "ssh was not found on this machine.")));
        Assert.Equal("ssh", (await Assert.ThrowsAsync<ProgramMissingException>(() => service.VerifyAsync("/repo", TestContext.Current.CancellationToken))).FileName);
    }

    /// <summary>
    /// Every git this tool's client starts that a look could not place and that its start then finds none of is missing in
    /// git's own words, the start's kept beside (GitClient.Missing, ProgramMissingException) - 14, as the context's - the
    /// first among them, the question of git's local variables every run of the client asks before its own start
    /// (GitLocalVariables) - and verify-git over that client answers its own 1 in those words, as over the start itself.
    /// Red where the client, or the question it asks first, lets the start's failure through in its own words, or
    /// verify-git over it ends outside its contract.
    /// </summary>
    [Fact]
    public async Task AGitTheClientStartsFindingNone_IsMissingInGitsWords_AndVerifyGitStillAnswers1()
    {
        using var temp = new TempDirectory();
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate(GitClient.GitExecutable).Returns(HostDoubles.Unplaced(GitClient.GitExecutable));
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ProcessResult>(new ExecutableNotFoundException(GitClient.GitExecutable)));
        var client = new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: new GitLocalVariables(runner));
        const string Said = "git is not installed or not on PATH: whether it is there could not be established before it started, and its start found "
            + "none (Executable 'git' was not found on PATH).";

        var missing = await Assert.ThrowsAsync<ProgramMissingException>(() => client.IsRepositoryAsync(temp.Path, TestContext.Current.CancellationToken));
        var service = VerifyingGit.Of(client);
        var verified = await service.VerifyAsync(temp.Path, TestContext.Current.CancellationToken);
        var outcome = service.Outcome(temp.Path, verified);

        Assert.Equal(
            (GitClient.GitExecutable, "Executable 'git' was not found on PATH", Said, (int?)HarnessExit.ToolMissing),
            (missing.FileName, missing.Why, missing.Message, KnownCauses.ExitCodeFor(missing)));
        Assert.Equal((VerifyGitStatus.GitNotInstalled, 1, Said), (verified.Status, outcome.ExitCode, outcome.Message));

        // Each run's first start is the question of the local variables, asked again since none was answered.
        Assert.Equal(
            [[.. GitLocalVariables.QueryArguments], [.. GitLocalVariables.QueryArguments]],
            requests.Select(request => request.Arguments.ToArray()).ToArray());
    }

    /// <summary>
    /// A git start that finds none says whether it was there could not be established only where a look asked as it
    /// failed cannot establish its place either; where that look finds it nowhere - or there, as for a git taken away since
    /// a look before found it - git is missing as one a look found nowhere is, nothing beside, its kept why none - so a
    /// git said not established is one no look could place, whether or not the caller looked before its start. Red where
    /// the start's owner says it not established without asking the look (UnplacedStarts.OrMissingAsync).
    /// </summary>
    [Fact]
    public async Task AGitItsStartFindsNone_IsSaidNotEstablished_OnlyWhereALookAsItFailedSaysSo()
    {
        using var temp = new TempDirectory();
        var runner = Substitute.For<IProcessRunner>();
        runner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ProcessResult>(new ExecutableNotFoundException(GitClient.GitExecutable)));
        var client = new GitClient(runner, Substitute.For<IHarnessOutput>(), WindowsDouble.Disks(), localVariables: GitLocalVariables.Fixed([]));

        async Task<(string? Why, string Message)> Said(ProgramLocation look)
        {
            runner.Locate(GitClient.GitExecutable).Returns(look);
            var missing = await Assert.ThrowsAsync<ProgramMissingException>(() => client.IsRepositoryAsync(temp.Path, TestContext.Current.CancellationToken));
            return (missing.Why, missing.Message);
        }

        var said = new[]
        {
            await Said(HostDoubles.Missing(GitClient.GitExecutable)),
            await Said(HostDoubles.Found(GitClient.GitExecutable)),
            await Said(HostDoubles.Unplaced(GitClient.GitExecutable)),
        };

        Assert.Equal<(string? Why, string Message)>(
            [
                (null, "git is not installed or not on PATH."),
                (null, "git is not installed or not on PATH."),
                ("Executable 'git' was not found on PATH", "git is not installed or not on PATH: whether it is there could not be established before it started, "
                    + "and its start found none (Executable 'git' was not found on PATH)."),
            ],
            said);
    }

    [Fact]
    public void StatusValues_MatchTheDocumentedExitCodes()
    {
        // The command's entire contract is these three numbers.
        Assert.Equal(0, (int)VerifyGitStatus.Success);
        Assert.Equal(1, (int)VerifyGitStatus.GitNotInstalled);
        Assert.Equal(2, (int)VerifyGitStatus.NotAGitRepository);
    }
}

public sealed class InitServiceTests
{
    /// <summary>
    /// init's managed block is, rule for rule and in order: the lock and a host copy's marker (the layout's list of the files
    /// the tool keeps in its directory), the runs, the pieces of a file a sync is bringing in,
    /// each root slot's contents ignored with its
    /// placeholder kept, the same for each credential slot -
    /// made from the layout's lists of them, so a slot it gains is ignored the day it is added - what an action's steps write, and
    /// every whole write's temporary. Its placeholders under the harness directory
    /// are the credential slots and the actions directory, in the order init creates them.
    /// </summary>
    [Fact]
    public void TheManagedBlock_IsTheLockTheRunsAndEachSlot_InOrder()
    {
        Assert.Equal(
            [
                "/.harness-config/lock.json",
                "/.harness-config/synced-copy.json",
                "/.harness-config/runs",
                "/.harness-config/sync-pieces",
                "/.worktrees/*", "!/.worktrees/.gitkeep",
                "/.orchestrators/*", "!/.orchestrators/.gitkeep",
                "/.m/*", "!/.m/.gitkeep",
                "/.legs/*", "!/.legs/.gitkeep",
                "/.side-tasks/*", "!/.side-tasks/.gitkeep",
                "/.downloads/*", "!/.downloads/.gitkeep",
                "/.packages/*", "!/.packages/.gitkeep",
                "/.harness-config/sshItems/*", "!/.harness-config/sshItems/.gitkeep",
                "/.harness-config/wslDistros/*", "!/.harness-config/wslDistros/.gitkeep",
                "/.harness-config/runner/.env/*", "!/.harness-config/runner/.env/.gitkeep",
                "/.harness-config/runner/.secrets/*", "!/.harness-config/runner/.secrets/.gitkeep",
                "/.harness-config/workflows/.env/*", "!/.harness-config/workflows/.env/.gitkeep",
                "/.harness-config/runner/actions/**/build/",
                "/.harness-config/runner/actions/**/artifacts/",
                "?*.tmp-[0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]",
            ],
            InitService.BuildIgnoreRules(new WorktreeSettings { Root = WorktreeSettings.SeededRoot }).Select(rule => rule.Rule));

        Assert.Equal(
            [
                ".harness-config/sshItems",
                ".harness-config/wslDistros",
                ".harness-config/runner/actions",
                ".harness-config/runner/.env",
                ".harness-config/runner/.secrets",
                ".harness-config/workflows/.env",
            ],
            HarnessLayout.PlaceholderDirectories.Select(directory => $".harness-config/{directory.Replace('\\', '/')}"));
    }

    /// <summary>
    /// The block's rule of a whole write's temporary and the name such a one is given are one: git ignores, under the block
    /// alone, exactly the paths the name's owner tells as a temporary's, at the root and below it - a new one's, one named by
    /// what its put is, and no name that is near one. Red where either is spelt otherwise than the other.
    /// </summary>
    [Fact]
    public async Task TheRuleOfAWholeWritesTemporary_TakesTheNamesItsOwnerMakes_AndNoOther()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        Assert.True((await harness.InitService.InitializeAsync(temp.Path, token)).Succeeded);

        string[] paths =
        [
            TemporaryBeside.For(".gitignore"),
            TemporaryBeside.For(".plans/_deferred-anchor-registry.md"),
            TemporaryBeside.For("a/b/c.txt", "a put"u8),
            "a/b/c.txt.tmp-0a1b2c3d",
            "a/b/c.txt.tmp-0a1b2c3",
            "a/b/c.txt.tmp-0a1b2c3d4",
            "a/b/c.txt.tmp-0a1b2c3g",
            "a/b/c.txt.tmp-0a1b2c3d.txt",
            "a/b/c.txt.tmp",
            "c.txt.tmp_0a1b2c3d",
            ".tmp-0a1b2c3d",
        ];

        foreach (var path in paths)
        {
            temp.WriteFile(path, "x");
        }

        await harness.GitClient.RunAsync(temp.Path, ["add", "--all"], cancellationToken: token);
        var listed = (await harness.GitClient.GetStatusAsync(temp.Path, token)).Select(entry => entry.Path.Text).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(paths.Where(path => !TemporaryBeside.Is(path)), paths.Where(listed.Contains));
        Assert.Equal(4, paths.Count(TemporaryBeside.Is));
    }

    /// <summary>
    /// The managed block holds where each declared leg builds, by the processor its name begins with - once for legs of one
    /// processor, between the slots of the tree and the credential slots - and nothing of it where no leg is declared.
    /// </summary>
    [Fact]
    public void TheManagedBlock_HoldsWhereTheDeclaredLegsBuild_ByTheirProcessors()
    {
        LegConfig Leg(string processor, string config) => new() { Os = "linux", Processor = processor, Config = config };
        var seeded = new WorktreeSettings { Root = WorktreeSettings.SeededRoot };
        var rules = InitService.BuildIgnoreRules(seeded, [Leg("x86_64", "debug"), Leg("arm64", "debug"), Leg("x86_64", "release")]).Select(rule => rule.Rule).ToList();
        string[] builds = ["/build/arm64-*", "/build/.arm64-*", "/build/x86_64-*", "/build/.x86_64-*"];

        Assert.Equal(["!/.packages/.gitkeep", .. builds, "/.harness-config/sshItems/*"], rules.SkipWhile(rule => rule != "!/.packages/.gitkeep").Take(6));
        Assert.Equal(InitService.BuildIgnoreRules(seeded).Select(rule => rule.Rule), rules.Except(builds, StringComparer.Ordinal));
    }

    /// <summary>
    /// What a build of a seeded leg makes is out of git from the first init: its build directory, a leg's of another toolchain
    /// declared since, and what the tool keeps beside one - while a file of the repository's own under build/ stays in reach.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_IgnoresWhereItsLegsBuild_AndNothingElseUnderBuild()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile("CMakeLists.txt", "project(app)\n");

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);

        var config = harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path));
        var built = config.Legs.Values.Select(leg => DssHarness.Core.Build.VariantKey.For(config, leg, leg.Os).DirectoryName).ToList();
        var processor = harness.Platform.Processor;
        string[] ignored =
        [
            .. built.Select(name => $"build/{name}/CMakeCache.txt"),
            $"build/{processor}-other-debug-asan/app.o",
            Path.GetRelativePath(temp.Path, DssHarness.Core.Build.ReclaimedBuildNote.PathOf(temp.Combine("build", built[0]))).Replace('\\', '/'),
            $"build/.{built[0]}.removing-1-2/app.o",
        ];

        Assert.Equal(2, built.Count);

        foreach (var path in ignored)
        {
            Assert.True(await IsIgnoredAsync(harness, temp.Path, path, token), path);
        }

        foreach (var path in new[] { "build/cmake/toolchain.cmake", "build/version.txt", $"src/build/{built[0]}/app.o" })
        {
            Assert.False(await IsIgnoredAsync(harness, temp.Path, path, token), path);
        }
    }

    /// <summary>
    /// init says where the repository's path leaves too little room for a run of the workflow it declares, in the words the
    /// run's start is refused with and with the reserve it would fit with; for a worktree where no workflow is declared; and
    /// nothing where there is room, a reserve as long as the one it named among them.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SaysWhereTheRepositorysPathLeavesTooLittleRoom_NamingTheReserveThatFits()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var os = harness.Platform.PlatformKey;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        HarnessConfig Config(int limit, int reserve, params string[] workflows) => new()
        {
            Worktrees = new WorktreeSettings { Root = WorktreeSettings.SeededRoot, PathLimit = limit, PathBudgetReserve = reserve, PathBudgetMargin = 1 },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Toolchains = { ["gcc"] = new ToolchainConfig { Env = { ["CC"] = "gcc" } } },
            Legs = { ["native"] = new LegConfig { Os = os, Processor = "x86_64", Toolchain = "gcc", Config = "debug" } },
            Workflows = [.. workflows],
        };

        async Task<List<string>> NotesAsync(HarnessConfig config)
        {
            harness.WriteConfig(temp.Path, config);
            var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

            Assert.True(outcome.Succeeded, outcome.Message);

            return [.. outcome.Details!.Where(line => line.StartsWith("note    the repository's path", StringComparison.Ordinal))];
        }

        var root = (await harness.RepositoryLocator.LocateAsync(temp.Path, token))!.MainCheckoutRoot;
        var shortest = Path.Combine(root, ".worktrees", "a").Length + "/build/x86_64-gcc-debug/".Length + 1;

        // One character short of a reserve of 100: the longest path is one under the limit.
        var worktree = Assert.Single(await NotesAsync(Config(shortest + 100, 100)));

        Assert.StartsWith(
            "note    the repository's path leaves a worktree too little room on this machine, whatever its name, and create-worktree refuses: '",
            worktree,
            StringComparison.Ordinal);
        Assert.EndsWith(
            $"needs {shortest + 100} characters but must stay under {shortest + 100}, 1 too many. No name fits here; move the repository to a shorter path. "
            + "100 of those characters are worktrees.pathBudgetReserve, the longest path a build makes below its build directory: where no build "
            + "of yours makes one longer than 99, set it to 99 in config.json, and this fits.",
            worktree,
            StringComparison.Ordinal);
        Assert.Empty(await NotesAsync(Config(shortest + 100, 99)));

        var run = Assert.Single(await NotesAsync(Config(shortest + 101, 100, WorkflowTemplates.ShippedWorkflowName)));

        Assert.StartsWith(
            $"note    the repository's path leaves a run of '{WorkflowTemplates.ShippedWorkflowName}' too little room on this machine, and its start is refused: '",
            run,
            StringComparison.Ordinal);
        Assert.Contains(" 100 of those characters are worktrees.pathBudgetReserve, ", run, StringComparison.Ordinal);
        Assert.Empty(await NotesAsync(Config(4000, 100, WorkflowTemplates.ShippedWorkflowName)));
    }

    [Fact]
    public async Task InitializeAsync_Refuses_OutsideAGitRepository()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var outcome = await harness.InitService.InitializeAsync(
            temp.Path,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.False(Directory.Exists(temp.Combine(HarnessLayout.DirectoryName)));
    }

    [Fact]
    public async Task InitializeAsync_CreatesTheFullLayout()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);

        var outcome = await harness.InitService.InitializeAsync(
            temp.Path,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.True(File.Exists(temp.Combine(".harness-config", "config.json")));
        Assert.True(File.Exists(temp.Combine(".worktrees", ".gitkeep")));
        Assert.True(File.Exists(temp.Combine(".orchestrators", ".gitkeep")));
        Assert.True(File.Exists(temp.Combine(".m", ".gitkeep")));
        Assert.True(File.Exists(temp.Combine(".legs", ".gitkeep")));
        Assert.Equal(".worktrees", harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)).Worktrees.Root);
        Assert.True(File.Exists(temp.Combine(".harness-config", "sshItems", ".gitkeep")));
        Assert.True(File.Exists(temp.Combine(".harness-config", "wslDistros", ".gitkeep")));
        Assert.True(Directory.Exists(temp.Combine(".harness-config", "runner", "actions")));
        Assert.True(File.Exists(temp.Combine(".harness-config", "runner", ".env", ".gitkeep")));
        Assert.True(File.Exists(temp.Combine(".harness-config", "runner", ".secrets", ".gitkeep")));
        Assert.True(File.Exists(temp.Combine(".harness-config", "workflows", ".env", ".gitkeep")));
        Assert.True(File.Exists(temp.Combine(".gitignore")));

        // A first init declares no leg, so there is nothing to install for and nothing to say about it.
        Assert.DoesNotContain(outcome.Details!, line => line.StartsWith("tools", StringComparison.Ordinal));
    }

    /// <summary>
    /// init writes the implementation workflow - its definition and every file that definition names - where the configuration
    /// declares it, as the one init creates does, naming each file as it is created; a second init writes none of them
    /// and says it kept them all.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_WritesTheImplementationWorkflow_WhereTheConfigurationDeclaresIt_AndKeepsItAfter()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var name = WorkflowTemplates.ShippedWorkflowName;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal([name], harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)).Workflows);
        Assert.Equal([.. WorkflowTemplates.Files.Select(file => $"created .harness-config/workflows/{name}/{file}")], WorkflowLines(outcome.Details!));
        Assert.All(WorkflowTemplates.Files, file => Assert.Equal(WorkflowTemplates.TextOf(file), File.ReadAllText(WorkflowFile(temp, file))));

        var again = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(again.Succeeded, again.Message);
        Assert.Equal(
            [$"kept    .harness-config/workflows/{name}/ ({WorkflowTemplates.Files.Count} file(s) already present)"],
            WorkflowLines(again.Details!));
    }

    /// <summary>
    /// Init writes each workflow this tool ships that the configuration declares, and no other: the one that builds a way
    /// to run a leg's tests in shards, declared alone, is written whole, each file this build's own, and kept after.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_WritesEachShippedWorkflowTheConfigurationDeclares()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var name = WorkflowTemplates.ShippedWorkflows[1];
        var files = WorkflowTemplates.FilesOf(name);
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        Directory.CreateDirectory(temp.Combine(".harness-config"));
        harness.WriteConfig(temp.Path, new HarnessConfig { Workflows = [name] });

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);
        var again = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.True(again.Succeeded, again.Message);
        Assert.Equal([.. files.Select(file => $"created .harness-config/workflows/{name}/{file}")], WorkflowLines(outcome.Details!));
        Assert.All(files, file => Assert.Equal(WorkflowTemplates.TextOf(file, name), File.ReadAllText(temp.Combine([".harness-config", "workflows", name, .. file.Split('/')]))));
        Assert.Equal([$"kept    .harness-config/workflows/{name}/ ({files.Count} file(s) already present)"], WorkflowLines(again.Details!));
        Assert.False(Directory.Exists(temp.Combine(".harness-config", "workflows", WorkflowTemplates.ShippedWorkflowName)));
    }

    /// <summary>
    /// An implementation workflow left half written - an init stopped part way, a file deleted - is finished by the next init,
    /// file by file: each one missing is written and each one there is kept, an edited one as it was edited, so a
    /// repository's own changes to the shipped files are never written over.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_FinishesAHalfWrittenImplementationWorkflow_KeepingEveryFileThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var name = WorkflowTemplates.ShippedWorkflowName;
        var definition = $"{name}.yml";
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);

        File.Delete(WorkflowFile(temp, definition));
        File.Delete(WorkflowFile(temp, "agents/planner.md"));
        await File.WriteAllTextAsync(WorkflowFile(temp, "prompts/plan.md"), "the repository's own\n", token);

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(
            [
                $"created .harness-config/workflows/{name}/agents/planner.md",
                $"created .harness-config/workflows/{name}/{definition}",
                $"kept    .harness-config/workflows/{name}/ ({WorkflowTemplates.Files.Count - 2} file(s) already present)",
            ],
            WorkflowLines(outcome.Details!));
        Assert.Equal(WorkflowTemplates.TextOf(definition), File.ReadAllText(WorkflowFile(temp, definition)));
        Assert.Equal(WorkflowTemplates.TextOf("agents/planner.md"), File.ReadAllText(WorkflowFile(temp, "agents/planner.md")));
        Assert.Equal("the repository's own\n", File.ReadAllText(WorkflowFile(temp, "prompts/plan.md")));
    }

    /// <summary>
    /// A repository on the layout before the item pipeline was a workflow of its own, whose definition names a file this
    /// tool ships elsewhere now, is told why init does not bring it back - one note for each such file not there - and
    /// nothing is written at that path, for this build's copy is written for the new layout.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SaysWhyAFileTheOldLayoutNames_IsNotBroughtBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var name = WorkflowTemplates.ShippedWorkflowName;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);

        Directory.Delete(WorkflowFile(temp, "item-pipeline"), recursive: true);
        await File.WriteAllTextAsync(
            WorkflowFile(temp, $"{name}.yml"),
            $"name: {name}\nsteps:\n  - name: implement\n    type: reason\n    agent: implementer\n    prompt: prompts/implement.md\n    outputs: schemas/implement.schema.json\n",
            token);

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(
            [
                .. new[] { "agents/implementer.md", "prompts/implement.md", "schemas/implement.schema.json" }.Select(file => $"note    {WorkflowTemplates.MovedNote(file)}"),
                $"kept    .harness-config/workflows/{name}/ ({WorkflowTemplates.Files.Count - WorkflowTemplates.Files.Count(file => file.StartsWith("item-pipeline/", StringComparison.Ordinal))} file(s) already present)",
            ],
            WorkflowLines(outcome.Details!));
        Assert.Equal(
            $".harness-config/workflows/{name}/prompts/implement.md is named by the repository's own definition of the {name} workflow and is not there, and init brings it "
                + $"back no more: this tool ships it as .harness-config/workflows/{name}/item-pipeline/prompts/implement.md since the item pipeline became a workflow of its own, "
                + $"written for that layout; 'dssharness export-workflow {name} --shipped --to <dir>' gives the whole of it to compare with",
            WorkflowTemplates.MovedNote("prompts/implement.md"));
        Assert.False(File.Exists(WorkflowFile(temp, "prompts/implement.md")));
    }

    /// <summary>
    /// A file of the old layout still there - a prompt the repository wrote its own before the item pipeline became a
    /// workflow of its own - that the definition reads no more is said by init, naming the file read now, and left as it
    /// is: a change made to it reaches no step, and is carried over rather than lost unseen.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SaysAFileOfTheOldLayoutTheDefinitionReadsNoMore()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var name = WorkflowTemplates.ShippedWorkflowName;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);

        Directory.CreateDirectory(Path.GetDirectoryName(WorkflowFile(temp, "prompts/implement.md"))!);
        await File.WriteAllTextAsync(WorkflowFile(temp, "prompts/implement.md"), "the repository's own words\n", token);

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(
            [
                $"note    {WorkflowTemplates.LeftNote("prompts/implement.md")}",
                $"kept    .harness-config/workflows/{name}/ ({WorkflowTemplates.Files.Count} file(s) already present)",
            ],
            WorkflowLines(outcome.Details!));
        Assert.Equal(
            $".harness-config/workflows/{name}/prompts/implement.md is of the layout before the item pipeline became a workflow of its own, and the repository's own "
                + $"definition of the {name} workflow reads it no more - it reads .harness-config/workflows/{name}/item-pipeline/prompts/implement.md - so a change "
                + "made to it reaches no step: carry what it says over to the file read now, then take it out",
            WorkflowTemplates.LeftNote("prompts/implement.md"));
        Assert.Equal("the repository's own words\n", await File.ReadAllTextAsync(WorkflowFile(temp, "prompts/implement.md"), token));
    }

    /// <summary>
    /// A repository's own definition that does not read, where a shipped file is missing, refuses init as configuration
    /// that does not hold (12), naming the definition and every problem in it: which files it names cannot be told, so
    /// the missing file is not written in its place. With every shipped file there, nothing is asked of the definition.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_RefusesARepositorysOwnDefinitionThatDoesNotRead_WhereAFileIsMissing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var name = WorkflowTemplates.ShippedWorkflowName;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);
        await File.WriteAllTextAsync(WorkflowFile(temp, $"{name}.yml"), "name: [unclosed\n", token);

        var everyFileThere = await harness.InitService.InitializeAsync(temp.Path, token);

        File.Delete(WorkflowFile(temp, "agents/planner.md"));
        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(everyFileThere.Succeeded, everyFileThere.Message);
        Assert.Equal(HarnessExit.ConfigInvalid, outcome.ExitCode);
        Assert.StartsWith(
            $".harness-config/workflows/{name}/{name}.yml is the repository's own definition of the {name} workflow, and does not read, "
                + "so which shipped files it names cannot be told, and none was written; run 'dssharness init' again once it reads "
                + $"('dssharness validate-workflow {name}' says the same):{Environment.NewLine}'{WorkflowFile(temp, $"{name}.yml")}' has 1 problem(s):",
            outcome.Message,
            StringComparison.Ordinal);
        Assert.False(File.Exists(WorkflowFile(temp, "agents/planner.md")));
    }

    /// <summary>
    /// A configuration that does not declare the implementation workflow - a repository's own arrangement, or one written before
    /// workflows were - gets none of it: init writes nothing under the workflows directory but the placeholder of the agent
    /// clients' key slot, which every init keeps, and says nothing of the workflow.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_WritesNoImplementationWorkflow_WhereTheConfigurationDoesNotDeclareIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        Directory.CreateDirectory(temp.Combine(".harness-config"));
        harness.WriteConfig(temp.Path, new HarnessConfig { Workflows = ["release"] });
        temp.WriteFile(Path.Combine(".harness-config", "workflows", "release", "release.yml"), "name: release\n");

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Empty(WorkflowLines(outcome.Details!));
        Assert.Equal(
            [temp.Combine(".harness-config", "workflows", ".env", ".gitkeep"), temp.Combine(".harness-config", "workflows", "release", "release.yml")],
            Directory.GetFiles(temp.Combine(".harness-config", "workflows"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
        Assert.Equal("name: release\n", File.ReadAllText(temp.Combine(".harness-config", "workflows", "release", "release.yml")));
    }

    /// <summary>
    /// git a look could not place, whose start then finds none, refuses init as git not installed (14), saying beside it
    /// that whether it was there could not be established before it started, in verify-git's own words - and init writes
    /// nothing. Red where init says git missing in words of its own (InitService.InitializeAsync, GitClient.Missing).
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SaysGitNotInstalled_WhereOnlyItsStartFoundItMissing_WritingNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        const string Why = "Executable 'git' was not found on PATH";
        var git = Substitute.For<IGitClient>();
        git.IsInstalled().Returns(true);
        git.IsRepositoryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new ProgramMissingException(GitClient.GitExecutable, Why, GitClient.Missing(Why))));

        var init = new InitService(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            harness.ProjectDetector,
            VerifyingGit.Of(git),
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            harness.GitClient,
            new ManagedIgnoreCheck(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            harness.ShippedCopiesUpdate,
            new([], harness.ProcessRunner));

        var refused = await init.InitializeAsync(temp.Path, token);

        Assert.Equal(
            (HarnessExit.ToolMissing, "git is not installed or not on PATH: whether it is there could not be established before it started, and its start "
                + "found none (Executable 'git' was not found on PATH)."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// init names what this machine lacks for the codebase graph to bind a language the tree holds code of, and what to do about
    /// it, told of the files git lists, a new one among them - and is no failure for it; a language it lacks nothing for is not named.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_NamesTheToolALanguageOfTheTreeIsBoundBy_WhereItIsNotHere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile("lib/a.toy", "class A\n");
        var here = Substitute.For<ICodeGraphResolver>();
        here.Language.Returns("other");
        here.Languages.Returns(["other"]);
        here.LackingAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns([]);
        var toy = Substitute.For<ICodeGraphResolver>();
        toy.Language.Returns("toy");
        toy.Languages.Returns(["toy"]);
        toy.LackingAsync(Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(files => files.Contains("lib/a.toy")), Arg.Any<CancellationToken>())
            .Returns([new ExtractLack("toy", "the toy SDK is not installed here: install it")]);

        var init = new InitService(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            harness.ProjectDetector,
            harness.VerifyGitService,
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            harness.GitClient,
            new ManagedIgnoreCheck(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            harness.ShippedCopiesUpdate,
            new([here, toy], harness.ProcessRunner));

        var outcome = await init.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(
            ["note    toy is bound to nothing here: the toy SDK is not installed here: install it; the codebase graph follows none of its code: in a run's test step a change that comes to a project of it runs every test of that project, and of each built on it, and a change of a file of it that no project builds runs whole each leg whose project builds the language, or, where the project's type names none, whose project's folder holds the file"],
            outcome.Details!.Where(line => line.Contains("is bound to nothing here", StringComparison.Ordinal)));
    }

    /// <summary>Looking whether a language is bound here may load a library that does not answer: init waits to its end, and says every five minutes what it waits for.</summary>
    [Fact]
    public async Task InitializeAsync_SaysWhatItWaitsFor_WhileALanguagesToolIsLookedAt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        var ends = new TaskCompletionSource<IReadOnlyList<ExtractLack>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var toy = Substitute.For<ICodeGraphResolver>();
        toy.Language.Returns("toy");
        toy.Languages.Returns(["toy"]);
        toy.LackingAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(ends.Task);
        var clock = new TimerClock();
        var init = new InitService(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            harness.ProjectDetector,
            harness.VerifyGitService,
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            harness.GitClient,
            new ManagedIgnoreCheck(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            harness.ShippedCopiesUpdate,
            new([toy], harness.ProcessRunner),
            harness.Output,
            clock);

        var going = init.InitializeAsync(temp.Path, token);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, token);
        clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, token);

        Assert.False(going.IsCompleted);
        Assert.Contains("has waited 5m00s for what binds toy on this machine to be looked at", $"{harness.StandardOutput}{harness.StandardError}", StringComparison.Ordinal);

        ends.SetResult([]);
        Assert.True((await going.WaitAsync(ClockDrive.Within, token)).Succeeded);
    }

    /// <summary>
    /// A file of the implementation workflow the disk will not write ends init in the code of a file failure the harness met
    /// (16), never a refusal of what was asked (13) nor the tool's own failure (70): the end names the file and those written
    /// before it, which stay, with every line of what init had done by then; and the next init, the disk willing, writes the
    /// rest and keeps those.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_EndsOnAFileOfTheImplementationWorkflowTheDiskWillNotWrite_NamingWhatWasWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var name = WorkflowTemplates.ShippedWorkflowName;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        var init = new InitService(
            new WillNotWrite(harness.FileSystem, WorkflowFile(temp, "agents/planner.md")),
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            harness.ProjectDetector,
            harness.VerifyGitService,
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            harness.GitClient,
            new ManagedIgnoreCheck(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            harness.ShippedCopiesUpdate,
            new([], harness.ProcessRunner));

        var refused = await init.InitializeAsync(temp.Path, token);

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            $"'.harness-config/workflows/{name}/agents/planner.md' could not be written: {WillNotWrite.Why.TrimEnd('.')}. 3 of the implementation "
                + $"workflow's {WorkflowTemplates.Files.Count} missing file(s) were written before it, and stay: "
                + $".harness-config/workflows/{name}/agents/prioritizer.md, .harness-config/workflows/{name}/agents/triage.md, .harness-config/workflows/{name}/agents/place-finder.md; run "
                + "'dssharness init' again once it can be, which writes what is still missing and keeps every file there.",
            refused.Message);
        Assert.Contains("created .harness-config/config.json (no legs: none of CMakeLists.txt, pubspec.yaml, a .NET solution or a .csproj is at the tree's root, so no project was detected; declare one under \"projects\" and what builds it under \"legs\")", refused.Details!);
        Assert.Empty(WorkflowLines(refused.Details!));
        Assert.Equal(
            [temp.Combine(".harness-config", "workflows", ".env", ".gitkeep"), WorkflowFile(temp, "agents/place-finder.md"), WorkflowFile(temp, "agents/prioritizer.md"), WorkflowFile(temp, "agents/triage.md")],
            Directory.GetFiles(temp.Combine(".harness-config", "workflows"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));

        var finished = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(finished.Succeeded, finished.Message);
        Assert.Equal(
            [
                .. WorkflowTemplates.Files.Skip(3).Select(file => $"created .harness-config/workflows/{name}/{file}"),
                $"kept    .harness-config/workflows/{name}/ (3 file(s) already present)",
            ],
            WorkflowLines(finished.Details!));
    }

    /// <summary>
    /// A disk that will not write the first missing file of the implementation workflow ends init in the code of a file
    /// failure the harness met, naming that nothing of it was written, and nothing is: the end says what stays, and here
    /// nothing does.
    /// </summary>
    [Fact]
    public void AImplementationWorkflowWhoseFirstFileTheDiskWillNotWrite_EndsInTheCodeOfAFileFailure_SayingNoneWasWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var name = WorkflowTemplates.ShippedWorkflowName;
        var first = WorkflowTemplates.Files[0];
        var workflows = temp.Combine(".harness-config", "workflows");

        var refusal = Assert.Throws<HarnessException>(
            () => WorkflowTemplates.EnsureShipped(workflows, new WillNotWrite(harness.FileSystem, WorkflowFile(temp, first)), harness.Platform.PathComparison));

        Assert.Equal(HarnessExit.FileFailed, refusal.ExitCode);
        Assert.Equal(
            $"'.harness-config/workflows/{name}/{first}' could not be written: {WillNotWrite.Why.TrimEnd('.')}. None of the implementation "
                + $"workflow's {WorkflowTemplates.Files.Count} missing file(s) was written; run 'dssharness init' again once it can be, "
                + "which writes what is still missing and keeps every file there.",
            refusal.Message);
        Assert.Empty(Directory.GetFiles(workflows, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// The README and the architecture say what init writes of the implementation workflow - each missing file where config.json
    /// declares it, every file there kept, none where it is not declared - and the code the refusal of a file the disk will
    /// not write answers with, as the tests above hold the code to.
    /// </summary>
    [Fact]
    public void TheReadmeAndTheArchitecture_SayWhatInitWritesOfTheImplementationWorkflow()
    {
        var name = WorkflowTemplates.ShippedWorkflowName;

        Assert.Contains(
            $"Where `config.json` declares `{name}`, `init` writes each of its files that is missing - the whole set where the repository "
                + "has no definition of it yet, and where it has one only the shipped files that definition names, the workflows it uses "
                + "among them - a shipped one taken out whole read from the copy `init` writes, so it comes back whole in one run - so a "
                + "file taken out with its step stays out - and keeps each one that is there, "
                + "whatever it holds, so an `init` that stopped part way is finished by the next - where a file is missing and the definition "
                + "there does not read, or uses a workflow of the repository's that does not resolve, init refuses (12, naming each problem; "
                + "16 where it cannot be read), since which files it names cannot be told; nothing that "
                + "exists is overwritten unless `--update-workflows` asks for it, "
                + $"and a config that does not declare it gets none of it. A config written before workflows declares none: add `\"workflows\": [\"{name}\"]` "
                + "and run `init` to have it.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"Where the configuration declares `{name}`, init writes each of its files that is missing - the whole set where the "
                + "repository has no definition of it yet, and where it has one only the shipped files that definition names, so a file "
                + "taken out with its step stays out - and keeps each one that is there, "
                + "whatever it holds, saying how many it kept: an init that stopped part way is finished by the next, and a file a repository "
                + "edited is never written over. A configuration that does not declare it gets none of it. The files a definition names are "
                + $"those of the tree it runs, its uses resolved as a run resolves them (`{nameof(WorkflowResolver)}`, a remote use left as "
                + "written, for it names no file of the repository's), and a shipped used workflow's yml the repository has not got is read "
                + "from the embedded copy init is about to write, so a pipeline taken out whole comes back whole in one run. A file the disk "
                + $"will not write ends init in the code of a file failure the harness met ({HarnessExit.FileFailed}), naming the files written before it, which stay; and where a file is "
                + "missing and the repository's own definition does not read, or uses a workflow of the repository's that does not resolve, "
                + $"init refuses ({HarnessExit.ConfigInvalid}, naming each problem; {HarnessExit.FileFailed} where it cannot be "
                + "read) and writes none, since which files it names cannot be told.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // A file the old layout names that this tool ships elsewhere now is said, never brought back.
        Assert.Contains(
            "A file a repository's own definition names that this tool ships elsewhere now - one of the item pipeline's, moved into its own folder, which an "
                + "older release shipped beside the definition - is not brought back, for this build's copy is written for the new layout, and `init` says so in a note, "
                + "naming where it ships it now. A file of that older layout still there that the definition reads no more - a prompt the repository "
                + "made its own before the move - is read by nothing, so a change made to it reaches no step, and `init` says so in a note, naming the "
                + "file read now.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            $"A file the repository's own definition names that this tool ships elsewhere now (`{nameof(WorkflowTemplates)}.{nameof(WorkflowTemplates.Moved)}`, the item "
                + "pipeline's files an older release shipped beside the definition, read forever and never written) is not brought back, for this build's copy is written "
                + "for the new layout, and init says so in a note naming where it ships it now; and a file of the old layout still there that the "
                + $"definition names no more (`{nameof(ShippedWorkflowFiles)}.{nameof(ShippedWorkflowFiles.Left)}`) is read by nothing, so a change a "
                + "repository made to it reaches no step, and init says so in a note naming the file read now.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The lines of what init did that are about the workflows' own files, in the order it said them: every line about
    /// the workflows directory but the agent clients' key slot beside them, whose placeholder every init keeps.
    /// </summary>
    private static IReadOnlyList<string> WorkflowLines(IReadOnlyList<string> details)
        => [.. details.Where(line => line.Contains(".harness-config/workflows/", StringComparison.Ordinal)
            && !line.Contains(ShippedCopies.RecordName, StringComparison.Ordinal)
            && !line.Contains("is behind what this version ships", StringComparison.Ordinal)
            && !line.Contains($"{HarnessLayout.WorkflowsEnvSlotRelative}/", StringComparison.Ordinal))];

    /// <summary>
    /// init detects the tree's projects for the system the legs it seeds run on - this machine's, its PlatformKey - and says
    /// each file it found whose name is a solution's only in another letter case there, a note after the configuration's
    /// line, seeding what MSBuild there builds instead (SolutionFile.Misread). The detector answers for Linux here, whatever
    /// this test runs on, so the note is there on every system.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SaysASolutionInAnotherLetterCase_AsTheDetectorFoundIt_ForTheLegsItSeeds()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile("App.SLN");
        temp.WriteFile("Tool.csproj");
        var detector = new OnLinux(harness.ProjectDetector);

        var init = new InitService(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            detector,
            harness.VerifyGitService,
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            harness.GitClient,
            new ManagedIgnoreCheck(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            harness.ShippedCopiesUpdate,
            new([], harness.ProcessRunner));

        var outcome = await init.InitializeAsync(temp.Path, token);
        var lines = outcome.Details!.SkipWhile(line => !line.StartsWith("created .harness-config/config.json", StringComparison.Ordinal)).Take(2).ToList();

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal([harness.Platform.PlatformKey], detector.Asked);
        Assert.Equal(
            [
                $"created .harness-config/config.json (detected dotnet; legs for {harness.Platform.PlatformKey} {harness.Platform.Processor})",
                "note    'App.SLN' is a solution's name only in another letter case, and MSBuild on linux, where the legs init seeds "
                + "run, compares a path's letters exactly: it reads the file as a project's and never builds it; rename it 'App.sln'",
            ],
            lines);
        Assert.Equal("Tool.csproj", Assert.Single(harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path)).Projects).Path);
    }

    /// <summary>A detector that answers for legs on Linux, whatever it is asked for, keeping what it was asked for.</summary>
    private sealed class OnLinux(IProjectDetector inner) : IProjectDetector
    {
        /// <summary>The system it was asked for, at each detection.</summary>
        public List<string> Asked { get; } = [];

        public ProjectDetection Detect(string treeRoot, string os)
        {
            Asked.Add(os);

            return inner.Detect(treeRoot, DssHarness.Core.Platform.PlatformNames.Linux);
        }
    }

    /// <summary>Where <paramref name="file"/> of the implementation workflow is, in the tree at <paramref name="temp"/>.</summary>
    private static string WorkflowFile(TempDirectory temp, string file)
        => temp.Combine([".harness-config", "workflows", WorkflowTemplates.ShippedWorkflowName, .. file.Split('/')]);

    /// <summary>A disk that will not write one file, saying why as a disk would.</summary>
    private sealed class WillNotWrite(IFileSystem inner, string refused) : PassThroughFileSystem(inner)
    {
        /// <summary>Why it will not.</summary>
        public const string Why = "the device is not ready.";

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(refused), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException(Why);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A .gitignore whose managed block a build from before the rename wrote, under the former markers, is rewritten in
    /// place under the current ones and said so: one block where the former stood, every other line as it was, and none of
    /// its lines read as the repository's own rules.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_RewritesABlockUnderTheFormerMarkers_AsOneBlockWhereItStood()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        Assert.True((await harness.InitService.InitializeAsync(temp.Path, token)).Succeeded);
        var current = File.ReadAllText(temp.Combine(".gitignore"));
        var former = current
            .Replace(GitIgnoreManager.BeginMarker, GitIgnoreManager.RetiredBeginMarker, StringComparison.Ordinal)
            .Replace(GitIgnoreManager.EndMarker, GitIgnoreManager.RetiredEndMarker, StringComparison.Ordinal);
        File.WriteAllText(temp.Combine(".gitignore"), "mine/\n" + former + "after/\n");

        var again = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(again.Succeeded, again.Message);
        Assert.Contains("updated .gitignore (its managed block moved from the markers of the tool's former name)", again.Details!);
        Assert.DoesNotContain(again.Details!, line => line.StartsWith("note    .gitignore line", StringComparison.Ordinal));
        Assert.Equal("mine/\n" + current + "after/\n", File.ReadAllText(temp.Combine(".gitignore")));
    }

    [Fact]
    public async Task InitializeAsync_CreatesBothAnchorRegistries_FromTheSkeleton()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);

        var outcome = await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);

        var settings = new AnchorSettings();
        Assert.Equal(
            AnchorRegistrySkeleton.Render(AnchorRegistryKind.Pending, settings),
            File.ReadAllText(temp.Combine(".plans", "_deferred-anchor-registry.md")));
        Assert.Equal(
            AnchorRegistrySkeleton.Render(AnchorRegistryKind.Done, settings),
            File.ReadAllText(temp.Combine(".plans", "_deferred-anchor-registry-done.md")));
        Assert.Contains($"created {AnchorSettings.DefaultPendingAnchorsPath}", outcome.Details!);
    }

    [Fact]
    public async Task InitializeAsync_NeverTouchesAnExistingRegistry_AndCreatesOnlyTheMissingOne()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        var pending = temp.WriteFile(Path.Combine(".plans", "_deferred-anchor-registry.md"), "somebody's record\n");

        var outcome = await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.Equal("somebody's record\n", File.ReadAllText(pending));
        Assert.True(File.Exists(temp.Combine(".plans", "_deferred-anchor-registry-done.md")));
        Assert.Contains($"kept    {AnchorSettings.DefaultPendingAnchorsPath} (already present)", outcome.Details!);
        Assert.Contains($"created {AnchorSettings.DefaultDoneAnchorsPath}", outcome.Details!);
    }

    [Fact]
    public async Task InitializeAsync_CreatesTheRegistriesTheConfigurationNames()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        harness.WriteConfig(temp.Path, new HarnessConfig
        {
            Anchors = new AnchorSettings { PendingAnchorsPath = "docs/work.md", DoneAnchorsPath = "docs/work-done.md" },
        });

        await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.True(File.Exists(temp.Combine("docs", "work.md")));
        Assert.True(File.Exists(temp.Combine("docs", "work-done.md")));
        Assert.False(Directory.Exists(temp.Combine(".plans")));
    }

    /// <summary>
    /// Provisioning is the last thing init does, and it can now stop there to ask for a superuser
    /// password. Ctrl+C is how somebody without one answers, so what init had already written stays
    /// written and is still listed; only the exit code reports that the last step was stopped - and
    /// what the stop left of the check's making is said after its line, never dropped with the stop.
    /// </summary>
    [Theory]
    [InlineData(null, "tools   could not be checked: interrupted before finishing")]
    [InlineData("'tools.part-1', the temporary copy made for 'tools', could not be removed: it is held", "tools   could not be checked: interrupted before finishing. Then, met beside it: 'tools.part-1', the temporary copy made for 'tools', could not be removed: it is held.")]
    public async Task InitializeAsync_ReportsAnInterruptedToolCheck_WithoutLosingWhatItCreated(string? left, string said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        harness.WriteConfig(temp.Path, OneLeg());

        // Ctrl+C: the run's own token is cancelled, and the cancellation surfaces from provisioning.
        using var interrupted = new CancellationTokenSource();

        harness.ToolProvisionService
            .ProvisionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns<Task<ToolProvisionReport>>(_ =>
            {
                interrupted.Cancel();
                throw left is null ? new OperationCanceledException(interrupted.Token) : new StoppedLeavingException(left, interrupted.Token);
            });

        var outcome = await harness.InitService.InitializeAsync(temp.Path, new InitRequest(InstallTools: true), interrupted.Token);

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Contains(said, outcome.Details!);

        // The repository is initialised either way, and the list says so: the exit code is about the
        // one step that stopped, not about the ones that finished.
        Assert.True(File.Exists(temp.Combine(".harness-config", "config.json")));
        Assert.Contains(outcome.Details!, line => line.Contains(".gitignore", StringComparison.Ordinal));
    }

    /// <summary>
    /// Tolerating an interruption must not become tolerating everything: a fault in provisioning is
    /// still a fault, and is still reported rather than swallowed into a green init.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_StillFails_WhenTheToolCheckThrowsSomethingUnexpected()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        harness.WriteConfig(temp.Path, OneLeg());

        harness.ToolProvisionService
            .ProvisionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("something nobody expected"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.InitService.InitializeAsync(temp.Path, new InitRequest(InstallTools: true), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A budget inside provisioning cancels its own work and is a failure like any other. Excusing it
    /// as an interruption would report a green init for a host that stopped answering, because both
    /// arrive as the same exception type and only the run's own token tells them apart.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_StillFails_WhenTheToolCheckCancelsItsOwnWork()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        harness.WriteConfig(temp.Path, OneLeg());

        // Nobody pressed anything: the run's token is untouched.
        harness.ToolProvisionService
            .ProvisionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Throws(new OperationCanceledException(new CancellationToken(canceled: true)));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => harness.InitService.InitializeAsync(temp.Path, new InitRequest(InstallTools: true), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Adopting the harness's files changes one tree, and an install changes machines, so init
    /// installs nothing unless asked - and says how, where there is a leg to install for.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InitializeAsync_InstallsTools_OnlyWhenAskedTo(bool installTools)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        harness.WriteConfig(temp.Path, OneLeg());

        var outcome = await harness.InitService.InitializeAsync(temp.Path, new InitRequest(installTools), token);

        Assert.True(outcome.Succeeded, outcome.Message);
        await harness.ToolProvisionService
            .Received(installTools ? 1 : 0)
            .ProvisionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());

        var pointer = outcome.Details!.Where(line => line.StartsWith("tools   not checked", StringComparison.Ordinal)).ToList();

        if (installTools)
        {
            Assert.Empty(pointer);
            return;
        }

        Assert.Equal(
            "tools   not checked; 'dssharness install-missing-tools --dry-run' lists what each leg's host is missing, "
            + "and 'dssharness install-missing-tools' or 'dssharness init --install-tools' installs it",
            Assert.Single(pointer));
    }

    /// <summary>
    /// Where git cannot say which rules decide the managed paths, init says so and finishes: the
    /// tree is initialised either way, and a note that was never checked is not passed off as none.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SaysSo_WhenGitCannotBeAskedAboutTheRules()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        var git = new InterceptingGitClient(harness.GitClient)
        {
            AfterExplainIgnored = (_, _) => throw DssHarness.Core.Git.GitFailure.Of("git could not answer"),
        };

        var init = new InitService(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            harness.ProjectDetector,
            harness.VerifyGitService,
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            git,
            new ManagedIgnoreCheck(git, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            harness.ShippedCopiesUpdate,
            new([], harness.ProcessRunner));

        var outcome = await init.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Contains(
            "note    could not ask git which rules decide the paths the managed block keeps: git could not answer",
            outcome.Details!);
    }

    /// <summary>A configuration with one leg, which is what makes init check tools at all.</summary>
    private static HarnessConfig OneLeg() => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Legs = { ["here"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" } },
    };

    [Fact]
    public async Task InitializeAsync_IsIdempotent()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);

        await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);
        var configBefore = File.ReadAllText(temp.Combine(".harness-config", "config.json"));
        var ignoreBefore = File.ReadAllText(temp.Combine(".gitignore"));

        var second = await harness.InitService.InitializeAsync(
            temp.Path,
            TestContext.Current.CancellationToken);

        Assert.True(second.Succeeded);
        Assert.Equal(configBefore, File.ReadAllText(temp.Combine(".harness-config", "config.json")));
        Assert.Equal(ignoreBefore, File.ReadAllText(temp.Combine(".gitignore")));
    }

    /// <summary>
    /// init writes the agent sections - defaults.agentTier, providers and tierConfig - whole into the config it creates,
    /// as the one template holds them; and in a repository that has a config already it changes nothing of it, its
    /// agent sections or the lack of them included: a config without providers stays without, and one with its own keeps
    /// them, byte for byte.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_WritesTheAgentSectionsIntoANewConfig_AndChangesNothingInAnExistingOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();

        using (var fresh = new TempDirectory())
        {
            await harness.InitializeGitRepositoryAsync(fresh.Path, cancellationToken);
            await harness.InitService.InitializeAsync(fresh.Path, cancellationToken);

            var written = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(fresh.Combine(".harness-config", "config.json")))!;
            var (agentTier, providers, tierConfig) = DssHarness.Core.Agents.AgentProviderTemplates.Read();

            Assert.Equal(agentTier, (string?)written["defaults"]!["agentTier"]);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(providers, JsonConfigOptions.Default), written["providers"]!.ToJsonString(JsonConfigOptions.Default));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(tierConfig, JsonConfigOptions.Default), written["tierConfig"]!.ToJsonString(JsonConfigOptions.Default));
        }

        foreach (var existing in new[]
        {
            "{\n  \"workflows\": [\"implementation\"]\n}\n",
            "{\n  \"defaults\": { \"agentTier\": \"mine\" },\n  \"providers\": [\n    { \"name\": \"zai\", \"type\": \"zai\", \"api\": \"https://api.z.ai/api/paas/v4\", \"apiKeyNames\": [\"ZAI_KEY_OF_MINE\"], \"client\": \"glm\",\n      \"models\": [{ \"code\": \"glm-5.3\", \"name\": \"GLM 5.3\", \"tiers\": [\"mine\"], \"efforts\": [\"low\"], \"contextTokens\": 1000, \"maxOutputTokens\": 100 }] }\n  ],\n  \"tierConfig\": { \"mine\": [\"glm-5.3\"] }\n}\n",
        })
        {
            using var temp = new TempDirectory();
            await harness.InitializeGitRepositoryAsync(temp.Path, cancellationToken);
            var file = temp.WriteFile(Path.Combine(".harness-config", "config.json"), existing);

            var result = await harness.InitService.InitializeAsync(temp.Path, cancellationToken);

            Assert.True(result.Succeeded);
            Assert.Equal(existing, File.ReadAllText(file));
        }
    }

    [Fact]
    public async Task InitializeAsync_SeedsConfigurationFromTheDetectedProject()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        temp.WriteFile("CMakeLists.txt");

        await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);

        var config = harness.ConfigStore.Load(temp.Combine(".harness-config", "config.json"));

        Assert.Equal("cmake", Assert.Single(config.Projects).Type);
        Assert.Contains("msvc", config.Toolchains.Keys);
        Assert.Contains("debug", config.BuildConfigs.Keys);

        // The seeded legs are for the machine init ran on, as measured, not for a guess.
        Assert.NotEmpty(config.Legs);
        Assert.All(config.Legs.Values, leg =>
        {
            Assert.Equal(harness.Platform.PlatformKey, leg.Os);
            Assert.Equal(harness.Platform.Processor, leg.Processor);
        });
    }

    [Fact]
    public async Task InitializeAsync_SeedsDotnetTest_InTheFormItsTestPlatformReads()
    {
        // A tree whose global.json puts dotnet test on Microsoft.Testing.Platform: seeded VSTest's --logger trx, every test
        // step of the tree failed before a test ran, the platform refusing the argument (exit 5).
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        temp.WriteFile("App.slnx");
        temp.WriteFile("global.json", """{ "sdk": { "version": "10.0.100" }, "test": { "runner": "Microsoft.Testing.Platform" } }""");

        await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);

        var invocation = Assert.Single(harness.ConfigStore.Load(temp.Combine(".harness-config", "config.json")).Projects).Test?.All;
        Assert.Equal((IEnumerable<string>?)["test", "--solution", "{buildProject}", "--no-build", "{buildArgs}", "--no-launch-profile", "--results-directory", "{resultsDir}"], invocation?.Args);
        Assert.Null(invocation?.Results);
    }

    /// <summary>
    /// A global.json above the repository chooses the platform dotnet test runs on, as one at its root does: the test is seeded
    /// for it, and init says which file decided and that another machine may have another there. Red where only the root's is
    /// read: every test step failed before a test ran.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SeedsDotnetTest_ByTheGlobalJsonAboveTheRepository_SayingSo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = temp.Combine("tree");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        temp.WriteFile("tree/App.slnx");
        await harness.InitializeGitRepositoryAsync(root, TestContext.Current.CancellationToken);

        var outcome = await harness.InitService.InitializeAsync(root, TestContext.Current.CancellationToken);

        Assert.Contains("--solution", Assert.Single(harness.ConfigStore.Load(Path.Combine(root, ".harness-config", "config.json")).Projects).Test!.All!.Args!);

        var said = Assert.Single(outcome.Details!, line => line.StartsWith("note    dotnet test is seeded for ", StringComparison.Ordinal));

        Assert.Contains("Microsoft.Testing.Platform, which '", said, StringComparison.Ordinal);
        Assert.EndsWith(
            "global.json' names as test.runner; that file is above the tree, so another machine may read another: a global.json at the tree's root decides for every one",
            said,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A global.json at the tree's root that could not be looked at ends init by what kept it, before a configuration is written:
    /// taken for one that is there, the note that the deciding file is above the tree was left out.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_WhereTheTreesGlobalJsonCannotBeLookedAt_EndsByIt_AndWritesNoConfiguration()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = temp.Combine("tree");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        temp.WriteFile("tree/App.slnx");
        await harness.InitializeGitRepositoryAsync(root, TestContext.Current.CancellationToken);

        var init = new InitService(
            new UnlookedAt(harness.FileSystem, Path.Combine(root, "global.json")),
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            harness.ProjectDetector,
            harness.VerifyGitService,
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            harness.GitClient,
            new ManagedIgnoreCheck(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            harness.ShippedCopiesUpdate,
            new([], harness.ProcessRunner));

        var failure = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => init.InitializeAsync(root, TestContext.Current.CancellationToken));

        Assert.StartsWith(UnlookedAt.Why, failure.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(root, ".harness-config", "config.json")));
    }

    [Fact]
    public async Task InitializeAsync_PreservesExistingGitIgnoreRules()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        File.WriteAllText(temp.Combine(".gitignore"), "# mine\nbuild-output/\n");

        await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);

        var ignore = File.ReadAllText(temp.Combine(".gitignore"));
        Assert.Contains("build-output/", ignore, StringComparison.Ordinal);
        Assert.Contains("/.harness-config/lock.json", ignore, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every file this build keeps beside a record a released build reads lies where the managed block 0.7.2 wrote keeps it out
    /// of git: the run lock's holders' systems and a copy's marker's origin in the sync pieces directory, which that block ignores
    /// whole where it ignores the lock by its name alone, and every other in a place it ignores everything in - so a run
    /// leaves a tree whose block that release wrote with no file of this build's git lists, init run again or not: the marker
    /// itself listed there as 0.7.2 left it, and nothing at all once init rewrote the block.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryFileKeptBesideARecord_IsOutOfGit_UnderTheBlockTheReleaseBeforeWrote(bool initAgain)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        // The managed block 0.7.2's init wrote for a tree it seeded, rule for rule.
        string[] released =
        [
            "/.harness-config/lock.json",
            "/.harness-config/runs",
            "/.harness-config/sync-pieces",
            "/.worktrees/*", "!/.worktrees/.gitkeep",
            "/.orchestrators/*", "!/.orchestrators/.gitkeep",
            "/.m/*", "!/.m/.gitkeep",
            "/.legs/*", "!/.legs/.gitkeep",
            "/.side-tasks/*", "!/.side-tasks/.gitkeep",
            "/.downloads/*", "!/.downloads/.gitkeep",
            "/.harness-config/sshItems/*", "!/.harness-config/sshItems/.gitkeep",
            "/.harness-config/wslDistros/*", "!/.harness-config/wslDistros/.gitkeep",
            "/.harness-config/runner/.env/*", "!/.harness-config/runner/.env/.gitkeep",
            "/.harness-config/runner/.secrets/*", "!/.harness-config/runner/.secrets/.gitkeep",
            "/.harness-config/workflows/.env/*", "!/.harness-config/workflows/.env/.gitkeep",
            "/.harness-config/runner/actions/**/build/",
            "/.harness-config/runner/actions/**/artifacts/",
        ];
        File.WriteAllText(temp.Combine(".gitignore"), $"{GitIgnoreManager.BeginMarker}\n{string.Join('\n', released)}\n{GitIgnoreManager.EndMarker}\n");

        if (initAgain)
        {
            Assert.True((await harness.InitService.InitializeAsync(temp.Path, token)).Succeeded);
        }

        await harness.CommitAllAsync(temp.Path, "the tree", token);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var runLock = new DssHarness.Core.Execution.RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var attempt = await runLock.TryAcquireAsync(
            layout,
            new DssHarness.Core.Execution.LockRequest
            {
                Host = "local",
                Tree = temp.Path,
                Scope = DssHarness.Core.Execution.LockScope.TreeExclusive,
                RunId = DssHarness.Core.Execution.RunId.New(),
                Command = "build",
            },
            token);

        await using (HeldLock.Of(attempt))
        {
            var orchestrator = Path.Combine(layout.OrchestratorsDirectory, "o1");
            var agent = Path.Combine(orchestrator, DssHarness.Core.Orchestration.OrchestratorLayout.AgentsDirectoryName, "a1");
            var agentRecord = Path.Combine(agent, DssHarness.Core.Orchestration.OrchestratorLayout.RecordFileName);
            var owner = orchestrator + DssHarness.Core.Orchestration.OrchestratorLayout.OwnerFileName;
            var child = Path.Combine(orchestrator, "s1", "session.json");
            var sideTask = new DssHarness.Core.Agents.SideTasks.SideTaskLayout(layout.SideTasksDirectory, "t1").OwnerFile;
            var run = layout.RunDirectory(DssHarness.Core.Execution.RunId.New().Value);
            var logOwner = DssHarness.Core.Execution.LogOwnership.OwnerFile(run);
            var stop = DssHarness.Core.Runs.RunStops.FileOf(run);
            var worker = Path.Combine(temp.Path, HarnessLayout.MutationsDirectoryName, "k1-1" + MutationWorkers.ClaimSuffix);
            var copies = Path.Combine(layout.HostCopiesDirectory, "copies.json");
            var marker = layout.SyncedCopyMarkerFile;
            string[] written =
            [
                marker,
                DssHarness.Core.Execution.BesideRecord.FileOf(marker, DssHarness.Core.Sync.LocalSyncTransport.OriginKind),
                Path.Combine(orchestrator, DssHarness.Core.Orchestration.OrchestratorLayout.RecordFileName),
                Path.Combine(orchestrator, DssHarness.Core.Orchestration.OrchestratorLayout.DeletionMarkFileName),
                agentRecord,
                DssHarness.Core.Execution.BesideRecord.FileOf(agentRecord, DssHarness.Core.Orchestration.OrchestrationStore.ChangesKeptKind),
                Path.Combine(orchestrator, "s1", DssHarness.Core.Agents.StoredStream.LogIdFileName),
                .. new[] { owner, child, sideTask, logOwner, stop, worker }.SelectMany(record => new[] { record, DssHarness.Core.Execution.RecordedSystems.FileOf(record) }),
                copies,
                DssHarness.Core.Execution.BesideRecord.FileOf(copies, DssHarness.Core.Sync.HostCopyRecord.PlacesKind),
            ];

            foreach (var file in written)
            {
                temp.WriteFile(Path.GetRelativePath(temp.Path, file), "{}");
            }

            // The copies' record ignores itself, as its owner writes it there before the record.
            File.WriteAllText(layout.HostCopiesIgnoreFile, HarnessLayout.SelfIgnoreRule);

            // The run's own lock wrote the file of its holders' systems, in the sync pieces directory, where 0.7.2's block reaches it.
            Assert.Equal(Path.Combine(layout.HarnessDirectory, HarnessLayout.SyncPiecesDirectoryName, HarnessLayout.LockFileName + ".systems"), DssHarness.Core.Execution.RecordedSystems.FileOf(layout.LockFile));
            Assert.True(File.Exists(DssHarness.Core.Execution.RecordedSystems.FileOf(layout.LockFile)));
            string[] listed = initAgain ? [] : [$"?? {HarnessLayout.DirectoryName}/{HarnessLayout.SyncedCopyMarkerName}"];
            Assert.Equal(
                listed,
                (await harness.RunGitAsync(temp.Path, ["status", "--porcelain", "--untracked-files=all", "--ignored=no"], token)).OutputLines);
        }
    }

    /// <summary>
    /// A run in a tree whose managed block a release before 0.6.22 wrote - naming the run lock and the runs directory, and
    /// the sync pieces directory nowhere - leaves no file git lists: that directory ignores itself as the run makes it, so
    /// the lock's holders' systems and its claim kept there are never listed, whatever block a release wrote, and init need
    /// not run again first; nor is the file of a copy's tree's origin beside its marker, which that block lists alone.
    /// </summary>
    [Fact]
    public async Task ARunsFilesBesideTheLockAndTheMarker_AreOutOfGit_UnderTheBlockARelease0621Wrote()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        // The rules 0.6.21's init wrote for the harness directory: the lock by its name and the runs directory, and nothing more there.
        string[] released = ["/.harness-config/lock.json", "/.harness-config/runs"];
        File.WriteAllText(temp.Combine(".gitignore"), $"{GitIgnoreManager.BeginMarker}\n{string.Join('\n', released)}\n{GitIgnoreManager.EndMarker}\n");
        await harness.CommitAllAsync(temp.Path, "the tree", token);

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var runLock = new DssHarness.Core.Execution.RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var attempt = await runLock.TryAcquireAsync(
            layout,
            new DssHarness.Core.Execution.LockRequest
            {
                Host = "local",
                Tree = temp.Path,
                Scope = DssHarness.Core.Execution.LockScope.TreeExclusive,
                RunId = DssHarness.Core.Execution.RunId.New(),
                Command = "build",
            },
            token);

        await using (HeldLock.Of(attempt))
        {
            Assert.True(File.Exists(DssHarness.Core.Execution.RecordedSystems.FileOf(layout.LockFile)));
            Assert.Equal(HarnessLayout.SelfIgnoreRule, File.ReadAllText(DssHarness.Core.Execution.BesideRecord.IgnoreFileOf(layout.LockFile)));
            Assert.Empty((await harness.RunGitAsync(temp.Path, ["status", "--porcelain", "--untracked-files=all", "--ignored=no"], token)).OutputLines);
        }

        // A copy a sync finished, in a tree of that block no run has locked: its origin beside the marker, listed by none.
        using var copy = new TempDirectory();
        await harness.InitializeGitRepositoryAsync(copy.Path, token);
        File.WriteAllText(copy.Combine(".gitignore"), $"{GitIgnoreManager.BeginMarker}\n{string.Join('\n', released)}\n{GitIgnoreManager.EndMarker}\n");
        await harness.CommitAllAsync(copy.Path, "the copy", token);
        var copyLayout = new HarnessLayout(copy.Path, copy.Path);

        await SyncKit.Transport(harness).MarkFinishedAsync(
            copy.Path,
            new DssHarness.Core.Sync.CopyReading("20261219-101500-1a2b3c4d", null, 0),
            new DssHarness.Core.Sync.CopiedFrom("/mnt/d/work/repo", "a-machine", @"D:\work\repo"),
            token);

        Assert.True(File.Exists(DssHarness.Core.Execution.BesideRecord.FileOf(copyLayout.SyncedCopyMarkerFile, DssHarness.Core.Sync.LocalSyncTransport.OriginKind)));
        Assert.Equal(
            [$"?? {HarnessLayout.DirectoryName}/{HarnessLayout.SyncedCopyMarkerName}"],
            (await harness.RunGitAsync(copy.Path, ["status", "--porcelain", "--untracked-files=all", "--ignored=no"], token)).OutputLines);
    }

    /// <summary>
    /// The worktrees root, wherever it is configured, the orchestrators directory, and the slots a tree keeps its
    /// mutation workers and its legs' copies in are each kept in git by a placeholder while everything made in them is
    /// ignored: a worktree's files, an orchestrator's records, a worker - a repository of its own - and a leg's copy.
    /// The directory itself then reads as not ignored, as any directory holding a tracked file does - the cost accepted
    /// with keeping it, pinned here so it is never mistaken for a rule gone missing.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(".harness-config/worktrees")]
    [InlineData("build/trees")]
    public async Task TheWorktreesRootTheOrchestratorsDirectoryAndEachSlot_AreKeptInGit_AndEverythingMadeInThemIsIgnored(string? configuredRoot)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        if (configuredRoot is not null)
        {
            harness.WriteConfig(temp.Path, new HarnessConfig { Worktrees = new WorktreeSettings { Root = configuredRoot } });
        }

        await harness.InitService.InitializeAsync(temp.Path, token);
        await harness.CommitAllAsync(temp.Path, "harness", token);

        var root = configuredRoot ?? WorktreeSettings.SeededRoot;
        var tracked = (await harness.RunGitAsync(temp.Path, ["ls-files"], token)).OutputLines;
        var ignore = File.ReadAllText(temp.Combine(".gitignore"));

        foreach (var (slot, made) in new[]
        {
            (root, "wt-a/src/main.c"),
            (HarnessLayout.OrchestratorsDirectoryName, "o1/agents/a1/agent.json"),
            (HarnessLayout.MutationsDirectoryName, "357e24cw-1/src/main.c"),
            (HarnessLayout.LegsDirectoryName, "357e24c/src/main.c"),
            (HarnessLayout.PackagesDirectoryName, "nuget/a.package/1.0.0/a.package.nuspec"),
        })
        {
            Assert.Contains($"{slot}/.gitkeep", tracked);
            Assert.Contains($"/{slot}/*\n!/{slot}/.gitkeep\n", ignore, StringComparison.Ordinal);

            temp.WriteFile(Path.Combine(slot, made), "made there");

            Assert.True(await IsIgnoredAsync(harness, temp.Path, $"{slot}/{made}", token), $"{slot}/{made} is not ignored");
            Assert.True(await IsIgnoredAsync(harness, temp.Path, $"{slot}/{made.Split('/')[0]}/", token), $"{slot}'s entry is not ignored");
            Assert.False(await IsIgnoredAsync(harness, temp.Path, slot, token), $"{slot} itself read as ignored though it holds a tracked file");
        }

        var status = await harness.RunGitAsync(temp.Path, ["status", "--porcelain", "--untracked-files=all"], token);
        Assert.Equal(string.Empty, status.StandardOutput.Trim());
    }

    [Fact]
    public async Task AFreshlyInitialisedRepository_IsNotRefusedBySync_BeforeItsPlaceholdersAreCommitted()
    {
        // The placeholder shape showed an uncommitted worktrees/.gitkeep as untracked, and a path sync
        // withholds holding an untracked file is exactly what its no-longer-ignored guard refuses.
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);

        var config = harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path));
        var exclusions = new Core.Sync.SyncExclusions(config.Sync, config.Worktrees.Root);

        Assert.True(File.Exists(Path.Combine(temp.Path, config.Worktrees.Root, HarnessLayout.GitKeepFileName)));
        await exclusions.RefuseWhenNoLongerIgnoredAsync(harness.GitClient, temp.Path, await harness.GitClient.ReadStatusAsync(temp.Path, token), token);
    }

    /// <summary>
    /// The placeholder is the only untracked file the guard lets pass in the worktrees root: anything else there
    /// that git neither ignores nor tracks still refuses, now named as the worktrees root it is rather than as a
    /// sync.neverTransfer entry that is not in the file.
    /// </summary>
    [Fact]
    public async Task AnUntrackedFileInTheWorktreesRoot_BesideItsPlaceholder_IsStillRefusedBySync()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);
        File.AppendAllText(temp.Combine(".gitignore"), $"!/{WorktreeSettings.SeededRoot}/notes.txt\n");
        temp.WriteFile(Path.Combine(WorktreeSettings.SeededRoot, "notes.txt"), "not a worktree");

        var config = harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path));
        var exclusions = new Core.Sync.SyncExclusions(config.Sync, config.Worktrees.Root);

        var refused = await Assert.ThrowsAsync<HarnessException>(async () => await exclusions.RefuseWhenNoLongerIgnoredAsync(harness.GitClient, temp.Path, await harness.GitClient.ReadStatusAsync(temp.Path, token), token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"the worktrees root '{WorktreeSettings.SeededRoot}' now holds files git neither ignores nor tracks.", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file in the orchestrators' directory, or in a slot a tree keeps its copies in, that git no longer ignores - a
    /// branch whose rules predate init's - is refused by sync like any other: records, transcripts and copies would go
    /// into the next commit, and sync never passes that silently.
    /// </summary>
    [Theory]
    [InlineData(HarnessLayout.OrchestratorsDirectoryName)]
    [InlineData(HarnessLayout.MutationsDirectoryName)]
    [InlineData(HarnessLayout.LegsDirectoryName)]
    [InlineData(HarnessLayout.PackagesDirectoryName)]
    public async Task AFileInASlot_GitNoLongerIgnores_IsRefusedBySync(string slot)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);
        File.AppendAllText(temp.Combine(".gitignore"), $"!/{slot}/notes.txt\n");
        temp.WriteFile(Path.Combine(slot, "notes.txt"), "a transcript's line");

        var config = harness.ConfigStore.Load(HarnessFactory.ConfigPath(temp.Path));
        var exclusions = new Core.Sync.SyncExclusions(config.Sync, config.Worktrees.Root);

        var refused = await Assert.ThrowsAsync<HarnessException>(async () => await exclusions.RefuseWhenNoLongerIgnoredAsync(harness.GitClient, temp.Path, await harness.GitClient.ReadStatusAsync(temp.Path, token), token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"init's '{slot}' now holds files git neither ignores nor tracks.", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A repository set up before the packages' slot was there is given it by the next init, by its two lines and its placeholder,
    /// and what a person wrote in the .gitignore stays as it was.
    /// </summary>
    [Fact]
    public async Task ARepositorySetUpBefore_IsGivenThePackagesSlot_ByTheNextInit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        const string Lines = "/.packages/*\n!/.packages/.gitkeep\n";

        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        await harness.InitService.InitializeAsync(temp.Path, token);

        var ignore = temp.Combine(".gitignore");
        var now = File.ReadAllText(ignore);
        Assert.Contains(Lines, now, StringComparison.Ordinal);

        File.WriteAllText(ignore, "# mine\n*.tmp\n" + now.Replace(Lines, string.Empty, StringComparison.Ordinal));
        Directory.Delete(temp.Combine(".packages"), recursive: true);

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal("# mine\n*.tmp\n" + now, File.ReadAllText(ignore));
        Assert.Equal(string.Empty, File.ReadAllText(temp.Combine(".packages", ".gitkeep")));
        Assert.DoesNotContain(outcome.Details ?? [], line => line.Contains("'.packages' holds", StringComparison.Ordinal));
    }

    /// <summary>
    /// A .packages a build of the repository's own restores into, which git ignores, is said once, for no agent writes there; what it
    /// holds stays, and an init after it, whose placeholder stands, says nothing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APackagesDirectoryThatHeldFiles_IsSaidOnce_AndLeftAsItWas(bool held)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        const string Said = "note    '.packages' held files before: left as they are, but the tool keeps the packages a project needs there now, and "
            + "no agent writes there, so a build of this repository's own that restores into it is refused in an agent's worktree; have it restore into another directory";

        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", ".packages/\n");
        Directory.CreateDirectory(temp.Combine(".packages"));

        if (held)
        {
            temp.WriteFile(Path.Combine(".packages", "a.package", "1.0.0", "a.dll"), "restored");
        }

        var first = await harness.InitService.InitializeAsync(temp.Path, token);
        var second = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(first.Succeeded, first.Message);
        Assert.Equal(held ? 1 : 0, (first.Details ?? []).Count(line => line == Said));
        Assert.DoesNotContain(second.Details ?? [], line => line.Contains("held files before", StringComparison.Ordinal));
        Assert.Equal(held, File.Exists(temp.Combine(".packages", "a.package", "1.0.0", "a.dll")));
    }

    /// <summary>
    /// A slot that held files of the repository's own before the tool took its name is said, for no sync carries them and no agent's
    /// change to them is folded; each file stays as it was, in git and on the disk.
    /// </summary>
    [Theory]
    [InlineData(".packages", 1)]
    [InlineData(".packages", 2)]
    [InlineData(".legs", 2)]
    public async Task ASlotThatHeldFilesOfTheRepositorysOwn_IsNamed_AndNoneOfThemIsChanged(string slot, int files)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        string[] own = [.. new[] { $"{slot}/a/own.txt", $"{slot}/b.txt" }.Take(files)];

        await harness.InitializeGitRepositoryAsync(temp.Path, token);

        foreach (var file in own)
        {
            temp.WriteFile(file.Replace('/', Path.DirectorySeparatorChar), "the repository's own");
        }

        await harness.CommitAllAsync(temp.Path, "own", token);

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Contains(
            $"note    '{slot}' holds {files} file(s) git keeps, '{slot}/a/own.txt' the first: left as {(files == 1 ? "it is" : "they are")}, "
            + "but the tool keeps its own there, so no sync carries what it holds to a host and no change an agent makes there is folded; "
            + "move what a build reads to another directory",
            outcome.Details ?? []);
        Assert.All(own, file => Assert.Equal("the repository's own", File.ReadAllText(temp.Combine(file.Split('/')))));
        Assert.Equal(own, (await harness.RunGitAsync(temp.Path, ["ls-files", slot], token)).OutputLines);
    }

    /// <summary>
    /// A hand-written rule ignoring the worktrees root whole, as repositories wrote before init kept it in git, takes
    /// the placeholder the block keeps: init names it as the rule git follows, and leaves it where it is.
    /// </summary>
    [Fact]
    public async Task AHandWrittenRuleIgnoringTheWorktreesRootWhole_IsNamedAsTakingItsPlaceholder()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", $"/{WorktreeSettings.SeededRoot}/\n");

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Contains(
            $"note    .gitignore line 1 ('/{WorktreeSettings.SeededRoot}/') ignores '{WorktreeSettings.SeededRoot}/.gitkeep', "
            + "which the managed block keeps in git; git follows that rule",
            outcome.Details ?? []);
        Assert.StartsWith($"/{WorktreeSettings.SeededRoot}/\n", File.ReadAllText(temp.Combine(".gitignore")), StringComparison.Ordinal);
    }

    /// <summary>
    /// A repository that already ignored a managed path by hand keeps its rule. One that says what the
    /// block says changes nothing and is not named; one the block overrules is named as doing
    /// nothing there, so whoever wrote it knows it no longer counts.
    /// </summary>
    [Fact]
    public async Task AHandWrittenRuleForAManagedPath_IsReportedOnlyWhereItTurnsIt_AndLeftWhereItIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeGitRepositoryAsync(temp.Path, token);
        temp.WriteFile(".gitignore", "bin/\n.harness-config/runs/\n!/.harness-config/sshItems/*\n");

        var outcome = await harness.InitService.InitializeAsync(temp.Path, token);

        Assert.True(outcome.Succeeded, outcome.Message);

        var note = Assert.Single(outcome.Details!, line => line.StartsWith("note", StringComparison.Ordinal));

        Assert.Equal(
            "note    .gitignore line 3 ('!/.harness-config/sshItems/*') re-includes '.harness-config/sshItems/<any>', "
            + "'.harness-config/sshItems/<any>/<any>', which the managed block ignores; another rule decides them, so this "
            + "one does nothing there",
            note);

        // Reported, never removed: hand-written rules are the repository's own.
        var ignore = File.ReadAllText(temp.Combine(".gitignore"));
        Assert.StartsWith("bin/\n.harness-config/runs/\n!/.harness-config/sshItems/*\n", ignore, StringComparison.Ordinal);
    }

    private static async Task<bool> IsIgnoredAsync(HarnessFactory harness, string root, string path, CancellationToken token)
    {
        // check-ignore exits 0 for an ignored path and 1 for one that is not; anything else is git
        // unable to answer, which must fail the test rather than read as either.
        var result = await harness.GitClient.RunAsync(root, ["check-ignore", "-q", "--", path], cancellationToken: token);

        Assert.True(result.ExitCode is 0 or 1, $"git check-ignore could not answer for '{path}': {result.FailureMessage}");

        return result.ExitCode == 0;
    }

    [Fact]
    public async Task InitializedRepository_TracksOnlyThePlaceholders_AndIgnoresTheRest()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        await harness.InitService.InitializeAsync(temp.Path, TestContext.Current.CancellationToken);

        // Write the kinds of files that must never reach the repository: a lock, a run's logs, a
        // worktree's contents, a host's connection data, and a value a runner reads.
        File.WriteAllText(temp.Combine(".harness-config", "lock.json"), "{}");
        Directory.CreateDirectory(temp.Combine(".harness-config", "runs", "20260916-101500-abcdef12", "leg"));
        File.WriteAllText(temp.Combine(".harness-config", "runs", "20260916-101500-abcdef12", "leg", "build.log"), "x");
        Directory.CreateDirectory(temp.Combine(WorktreeSettings.SeededRoot, "wt-a", "nested"));
        File.WriteAllText(temp.Combine(WorktreeSettings.SeededRoot, "wt-a", "nested", "file.txt"), "x");
        temp.WriteFile(Path.Combine(HarnessLayout.OrchestratorsDirectoryName, "o1", "agents", "a1", "agent.json"), "{}");
        temp.WriteFile(Path.Combine(HarnessLayout.MutationsDirectoryName, "357e24cw-1", "src", "main.c"), "int main;");
        temp.WriteFile(Path.Combine(HarnessLayout.LegsDirectoryName, "357e24c", "src", "main.c"), "int main;");
        Directory.CreateDirectory(temp.Combine(".harness-config", "sshItems", "probe-host"));
        File.WriteAllText(temp.Combine(".harness-config", "sshItems", "probe-host", ".key"), "secret");
        Directory.CreateDirectory(temp.Combine(".harness-config", "wslDistros", "probe-distro"));
        File.WriteAllText(temp.Combine(".harness-config", "wslDistros", "probe-distro", ".env"), "secret");
        File.WriteAllText(temp.Combine(".harness-config", "runner", ".secrets", "token.env"), "secret");
        File.WriteAllText(temp.Combine(".harness-config", "workflows", ".env", "keys.env"), "ANTHROPIC_API_KEY=secret");

        await harness.RunGitAsync(temp.Path, ["add", "-A"], TestContext.Current.CancellationToken);
        var tracked = await harness.RunGitAsync(
            temp.Path,
            ["ls-files"],
            TestContext.Current.CancellationToken);

        var files = tracked.OutputLines;

        Assert.Contains(".harness-config/config.json", files);
        Assert.Contains($"{WorktreeSettings.SeededRoot}/.gitkeep", files);
        Assert.Contains(".orchestrators/.gitkeep", files);
        Assert.DoesNotContain(files, file => file.StartsWith(".orchestrators/o1", StringComparison.Ordinal));
        Assert.Contains(".m/.gitkeep", files);
        Assert.DoesNotContain(files, file => file.StartsWith(".m/357e24cw-1", StringComparison.Ordinal));
        Assert.Contains(".legs/.gitkeep", files);
        Assert.DoesNotContain(files, file => file.StartsWith(".legs/357e24c", StringComparison.Ordinal));
        Assert.Contains(".harness-config/sshItems/.gitkeep", files);
        Assert.Contains(".harness-config/wslDistros/.gitkeep", files);
        Assert.Contains(".harness-config/runner/.env/.gitkeep", files);
        Assert.Contains(".harness-config/runner/.secrets/.gitkeep", files);
        Assert.Contains(".harness-config/workflows/.env/.gitkeep", files);

        Assert.DoesNotContain(".harness-config/lock.json", files);
        Assert.DoesNotContain(files, file => file.Contains("wt-a", StringComparison.Ordinal));
        Assert.DoesNotContain(files, file => file.Contains("/runs/", StringComparison.Ordinal));
        Assert.DoesNotContain(files, file => file.Contains("probe-host", StringComparison.Ordinal));
        Assert.DoesNotContain(files, file => file.Contains("probe-distro", StringComparison.Ordinal));
        Assert.DoesNotContain(files, file => file.EndsWith("token.env", StringComparison.Ordinal));
        Assert.DoesNotContain(files, file => file.EndsWith("keys.env", StringComparison.Ordinal));
    }

    /// <summary>
    /// A worktree adopting the harness adopts it on its own branch: its configuration - the main
    /// checkout's, which it was running with - its .gitignore and its placeholders are written in the
    /// worktree, and the main checkout is left exactly as it was. Written there instead, the worktree's
    /// .gitignore never changed and main's did.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_FromAWorktree_WritesThatTree_AndLeavesTheMainCheckoutAsItIs()
    {
        using var repository = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeGitRepositoryAsync(repository.Path, token);

        // The worktree's branch predates the harness; main adopts it afterwards.
        var worktree = elsewhere.Combine("feature");
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--detach", worktree], token);
        await harness.InitService.InitializeAsync(repository.Path, token);
        harness.WriteConfig(repository.Path, new HarnessConfig { Legs = { ["feature-leg"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" } }, BuildConfigs = { ["debug"] = new BuildConfiguration() } });
        await harness.CommitAllAsync(repository.Path, "harness", token);

        var mainIgnore = File.ReadAllText(repository.Combine(".gitignore"));
        var mainConfig = File.ReadAllText(repository.Combine(".harness-config", "config.json"));

        var outcome = await harness.InitService.InitializeAsync(worktree, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Contains(worktree, outcome.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(mainConfig, File.ReadAllText(Path.Combine(worktree, ".harness-config", "config.json")));
        Assert.Contains(
            outcome.Details!,
            line => line == "created .harness-config/config.json (copied from the main checkout's, which this worktree was running with)");
        Assert.Contains(GitIgnoreManager.BeginMarker, File.ReadAllText(Path.Combine(worktree, ".gitignore")), StringComparison.Ordinal);

        foreach (var directory in HarnessLayout.PlaceholderDirectories)
        {
            Assert.True(File.Exists(Path.Combine(worktree, ".harness-config", directory, ".gitkeep")), directory);
        }

        Assert.Contains(
            outcome.Details!,
            line => line.StartsWith("note    this is a worktree", StringComparison.Ordinal)
                && line.Contains(repository.Combine(".harness-config"), StringComparison.OrdinalIgnoreCase));

        // Nothing written in the main checkout: its files are as they were, and git sees no change.
        Assert.Equal(mainIgnore, File.ReadAllText(repository.Combine(".gitignore")));
        Assert.Empty((await harness.RunGitAsync(repository.Path, ["status", "--porcelain"], token)).OutputLines);
    }

    /// <summary>
    /// init in a submodule initialises the submodule's own checkout as a main checkout - never as a
    /// worktree of the git directory its superproject keeps it in, which git names as its main worktree,
    /// and where its connection data and runs would otherwise be looked for.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_InASubmodule_TakesItsOwnCheckoutForTheMainOne()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var submodule = await GitClientTests.AddSubmoduleAsync(harness, temp, token);

        var outcome = await harness.InitService.InitializeAsync(submodule, token);
        var layout = await harness.RepositoryLocator.LocateAsync(submodule, token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.DoesNotContain(outcome.Details!, line => line.Contains("this is a worktree", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(submodule, ".harness-config", "config.json")));
        Assert.NotNull(layout);
        PathAssert.Same(submodule, layout.MainCheckoutRoot);
    }

    [Fact]
    public async Task InitializeAsync_FromAWorktreeWhoseBranchHasNoRegistries_CreatesThemInThatWorktree()
    {
        // A registry git tracks belongs to the branch, and every anchor command run in the worktree
        // looks for it there. Created in the main checkout instead, it would be found by none of them,
        // and running init again would only report it as already present.
        using var repository = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(repository.Path, cancellationToken);

        var worktree = elsewhere.Combine("wt");
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--detach", worktree], cancellationToken);

        var outcome = await harness.InitService.InitializeAsync(worktree, cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.False(Directory.Exists(repository.Combine(".plans")));
        Assert.False(Directory.Exists(repository.Combine(".harness-config")));
        Assert.True(File.Exists(Path.Combine(worktree, ".harness-config", "config.json")));
        Assert.True(File.Exists(Path.Combine(worktree, ".plans", "_deferred-anchor-registry-done.md")));

        await harness.AnchorRegistryService.WriteAsync(
            worktree, new AnchorWriteRequest("D-AREA-TOPIC-ONE", "P1", "t"), dryRun: false, cancellationToken);

        Assert.Contains(
            "D-AREA-TOPIC-ONE",
            File.ReadAllText(Path.Combine(worktree, ".plans", "_deferred-anchor-registry.md")),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InitializeAsync_FromAWorktree_CreatesAnIgnoredRegistryInTheMainCheckout()
    {
        using var repository = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.InitializeGitRepositoryAsync(repository.Path, cancellationToken);
        repository.WriteFile(".gitignore", "local/\n");
        await harness.CommitAllAsync(repository.Path, "ignore local", cancellationToken);

        var worktree = elsewhere.Combine("wt");
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--detach", worktree], cancellationToken);
        harness.WriteConfig(repository.Path, new HarnessConfig
        {
            Anchors = new AnchorSettings { PendingAnchorsPath = "local/pending.md", DoneAnchorsPath = "local/done.md" },
        });

        var outcome = await harness.InitService.InitializeAsync(worktree, cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.True(File.Exists(repository.Combine("local", "pending.md")));
        Assert.True(File.Exists(repository.Combine("local", "done.md")));
        Assert.False(Directory.Exists(Path.Combine(worktree, "local")));
    }

    /// <summary>
    /// A repository whose rules ignore the place its registries are named at is told so, with a place git keeps - each only where
    /// git would keep one there; one whose registries git keeps is told nothing of them.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_SaysWhereGitIgnoresTheRegistries_AndWhereItWouldKeepThem()
    {
        const string Unkept = "so the deferred work recorded there is in no commit and no clone: it stands on this machine alone, in the main checkout.";
        const string Both = "note    git ignores '.plans/_deferred-anchor-registry.md' and '.plans/_deferred-anchor-registry-done.md', " + Unkept;

        Assert.Empty(await NotesAsync("bin/\n"));
        Assert.Equal(
            [Both + " To keep it in git, set in config.json anchors.pendingAnchorsPath '.harness-config/_deferred-anchor-registry.md' and "
                + "anchors.doneAnchorsPath '.harness-config/_deferred-anchor-registry-done.md', and move there what is recorded"],
            await NotesAsync("/.plans/\n"));
        Assert.Equal(
            [Both + " To keep it in git, name in config.json's anchors a place git does not ignore"],
            await NotesAsync("_deferred*\n"));

        static async Task<IReadOnlyList<string>> NotesAsync(string rules)
        {
            using var repository = new TempDirectory();
            var harness = new HarnessFactory();
            await harness.InitializeGitRepositoryAsync(repository.Path, TestContext.Current.CancellationToken);
            repository.WriteFile(".gitignore", rules);
            await harness.CommitAllAsync(repository.Path, "rules", TestContext.Current.CancellationToken);

            var outcome = await harness.InitService.InitializeAsync(repository.Path, TestContext.Current.CancellationToken);

            Assert.True(outcome.Succeeded, outcome.Message);

            return [.. outcome.Details!.Where(line => line.Contains("deferred work", StringComparison.Ordinal))];
        }
    }
}

/// <summary>verify-git over a git a row stands in.</summary>
internal static class VerifyingGit
{
    /// <summary>verify-git over <paramref name="git"/>, whose answer of a repository is all a row of it reads.</summary>
    public static VerifyGitService Of(IGitClient git)
    {
        var harness = new HarnessFactory();
        return new VerifyGitService(git, harness.RepositoryLocator, harness.ConfigStore, harness.FileSystem, harness.Output);
    }
}
