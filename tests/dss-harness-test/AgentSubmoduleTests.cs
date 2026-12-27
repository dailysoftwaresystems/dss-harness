using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>A submodule in the tree of an agent.</summary>
public sealed class AgentSubmoduleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A project that compiles a submodule's code builds in the tree of an agent whose work is folded as it does in the main
    /// checkout, by a real build. Red where the submodule is an empty directory in the agent's tree.
    /// </summary>
    [Fact]
    public async Task AProjectThatCompilesASubmodulesCode_BuildsInABuildersTree_AsInTheMainCheckout()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        BuildTools.Need(kit.Harness.ProcessRunner, "a real .NET build", "dotnet");

        var library = Path.Combine(kit.Main, "lib");
        Directory.CreateDirectory(library);
        await kit.Harness.InitializeGitRepositoryAsync(library, Token);
        OrchestrationKit.Write(library, "Shared.cs", "namespace Lib;\n\npublic static class Shared\n{\n    public static int One => 1;\n}\n");
        await kit.Harness.CommitAllAsync(library, "the library", Token);

        OrchestrationKit.Write(kit.Main, ".gitmodules", "[submodule \"lib\"]\n\tpath = lib\n\turl = ../lib.git\n");
        OrchestrationKit.Write(kit.Main, "app/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="../lib/**/*.cs" />
              </ItemGroup>
            </Project>
            """);
        OrchestrationKit.Write(kit.Main, "app/Uses.cs", "namespace App;\n\npublic static class Uses\n{\n    public static int Two => Lib.Shared.One + 1;\n}\n");
        await kit.GitAsync(kit.Main, "add", ".gitmodules", "lib");
        await kit.Harness.CommitAllAsync(kit.Main, "an app of the library's", Token);
        await kit.GitAsync(kit.Main, "submodule", "absorbgitdirs");

        async Task<string> BuiltAsync(string tree)
        {
            var built = await kit.Harness.ProcessRunner.RunAsync(
                new ProcessRequest { FileName = "dotnet", Arguments = ["build", "App.csproj", "-nologo", "-v:q", "-nodeReuse:false"], WorkingDirectory = Path.Combine(tree, "app") },
                Token);

            return built.Succeeded ? "built" : $"{built.StandardOutput}{built.StandardError}";
        }

        foreach (var (whose, tree) in new[] { ("the main checkout", kit.Main), ("a builder", await kit.CreateAgentAsync("builder")) })
        {
            var built = await BuiltAsync(tree);

            Assert.True(built == "built", $"in the tree of {whose}: {built}");
        }
    }

    /// <summary>
    /// A C project whose CMake adds a submodule's directory is configured, compiled and linked in the tree of an agent whose
    /// work is folded as in the main checkout, by the CMake, Ninja and compiler of this machine: the program answers what the
    /// submodule's code says, and names the commit its CMake asked the submodule's own git for. Red where the submodule is an
    /// empty directory in the agent's tree, and where git finds the superproject there.
    /// </summary>
    [Fact]
    public async Task ACMakeProjectThatLinksASubmodulesLibrary_BuildsAndRunsInABuildersTree_AsInTheMainCheckout()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        BuildTools.Need(kit.Harness.ProcessRunner, "a real build of a submodule's C", "cmake", "ninja", CCompiler);
        var recorded = await AddCProjectAsync(kit, elsewhere);

        foreach (var (whose, tree) in new[] { ("the main checkout", kit.Main), ("a builder", await kit.CreateAgentAsync("builder")) })
        {
            await BuildsInCAsync(whose, tree, recorded, async (program, arguments) => await kit.Harness.ProcessRunner.RunAsync(
                new ProcessRequest { FileName = program, Arguments = arguments, WorkingDirectory = tree },
                Token));
        }
    }

    /// <summary>
    /// The same build inside this machine's own isolation, for real, as a leg's work over a builder's tree runs: what it writes
    /// is in the tree, and nothing it does reaches the submodule's repository, which is sealed there.
    /// </summary>
    [Fact]
    public async Task InsideThisMachinesIsolation_ACMakeProjectBuildsWithASubmodulesLibrary()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        using var elsewhere = new TempDirectory();
        var platform = RealIsolation.Platform();
        BuildTools.Need(RealIsolation.Runner(), "a real build of a submodule's C", "cmake", "ninja", CCompiler);
        _ = await RealIsolation.ProvedAsync(platform, temp.Path, system: true, "every system has one", "isolation");
        var recorded = string.Empty;
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform, before: async kit => recorded = await AddCProjectAsync(kit, elsewhere));

        await BuildsInCAsync("a builder, isolated", launch.Worktree, recorded, (program, arguments) => RealIsolation.InsideAsync(launch.Work, launch.Worktree, program, arguments));

        Assert.Equal(recorded, await HeadAsync(launch.Kit, Path.Combine(launch.Worktree, "lib")));
        Assert.Equal(string.Empty, (await launch.Kit.Harness.RunGitAsync(Path.Combine(launch.Worktree, "lib"), ["status", "--porcelain"], Token)).StandardOutput);
    }

    /// <summary>
    /// Inside this machine's own isolation, for real, an agent's program finds a submodule of its tree whole: its files, its
    /// history by objects the main checkout lends. Its git writes nothing there: a commit in the submodule fails and leaves its
    /// HEAD, and so does a ref written into the main checkout's repository of it, which holds no more objects than before.
    /// </summary>
    [Fact]
    public async Task InsideThisMachinesIsolation_AProgramReadsASubmoduleAndItsHistory_AndNoGitWritesThere()
    {
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        using var elsewhere = new TempDirectory();
        var platform = RealIsolation.Platform();
        _ = await RealIsolation.ProvedAsync(platform, temp.Path, system: true, "every system has one", "isolation");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform, before: async kit => await AddAsync(kit, kit.Main, await RepositoryAsync(kit, elsewhere, "lib")));
        var lib = Path.Combine(launch.Worktree, "lib");
        var lender = Path.Combine(launch.Kit.Main, ".git", "modules", "lib");
        var recorded = await HeadAsync(launch.Kit, lib);
        var lent = Directory.GetFiles(Path.Combine(lender, "objects"), "*", SearchOption.AllDirectories).Length;

        async Task<ProcessResult> GitAsync(string at, params string[] arguments) => await RealIsolation.InsideAsync(launch.Work, at, "git", arguments);

        var status = await GitAsync(lib, "status", "--porcelain");
        Assert.True(status is { ExitCode: 0, StandardOutput: "" }, $"{status.StandardOutput}{status.StandardError}");
        var log = await GitAsync(lib, "log", "-1", "--format=%s", "--", "lib.txt");
        Assert.True(log.StandardOutput.Trim() == "its files", $"{log.StandardOutput}{log.StandardError}");

        var committed = await GitAsync(lib, "-c", "user.name=a", "-c", "user.email=a@example.invalid", "commit", "--quiet", "--allow-empty", "-m", "inside");
        Assert.NotEqual(0, committed.ExitCode);
        Assert.Equal(recorded, await HeadAsync(launch.Kit, lib));

        var planted = await GitAsync(lib, $"--git-dir={lender}", "update-ref", "refs/heads/planted", recorded);
        Assert.NotEqual(0, planted.ExitCode);
        Assert.False(File.Exists(Path.Combine(lender, "refs", "heads", "planted")));
        Assert.Equal(lent, Directory.GetFiles(Path.Combine(lender, "objects"), "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>
    /// Each submodule the commit of an agent's tree records, one inside another too, stands there at the commit recorded -
    /// not at the one the main checkout has out - a repository of its own that holds no object and no ref but its HEAD: git
    /// finds it clean and in its place, asks no fetch to bring it, and one the main checkout never fetched is left empty and
    /// said with what brings it. In the main checkout's repository of each stands the one ref that keeps the commit alive,
    /// and nothing else of it changes.
    /// </summary>
    [Fact]
    public async Task AnAgentsTree_HoldsEachSubmoduleAtItsRecordedCommit_BorrowingItsObjects_AndSaysOneNeverFetched()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var deep = await RepositoryAsync(kit, elsewhere, "deep");
        var lib = await RepositoryAsync(kit, elsewhere, "lib", deep);
        var gone = await RepositoryAsync(kit, elsewhere, "gone");
        await AddAsync(kit, kit.Main, lib, gone);
        await UpdateAsync(kit, kit.Main);
        await kit.GitAsync(kit.Main, "submodule", "deinit", "--force", "gone");
        kit.Harness.FileSystem.DeleteDirectory(Path.Combine(kit.Main, ".git", "modules", "gone"));

        var recorded = await HeadAsync(kit, Path.Combine(kit.Main, "lib"));

        // The main checkout has another commit of it out than the one its own commit records.
        await kit.GitAsync(Path.Combine(kit.Main, "lib"), "-c", "user.name=T", "-c", "user.email=t@test.invalid", "commit", "--quiet", "--allow-empty", "-m", "a later one");
        var later = await HeadAsync(kit, Path.Combine(kit.Main, "lib"));

        var created = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "builder", "model-b", empty: true, session: null, Token);

        Assert.True(created.Succeeded, OrchestrationKit.Describe(created));
        var tree = created.Details![0];

        Assert.Contains($"submodule 'lib' at {ReportText.Commit(recorded)}", created.Details!);
        Assert.Contains($"submodule 'lib/deep' at {ReportText.Commit(await HeadAsync(kit, deep))}", created.Details!);
        Assert.Contains(
            "submodule 'gone' is empty there: the main checkout never fetched it: 'git submodule update --init --recursive -- gone' there brings it, for the trees made after",
            created.Details!);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(tree, "gone")));

        foreach (var (path, at) in new[] { ("lib", recorded), ("lib/deep", await HeadAsync(kit, deep)) })
        {
            var one = Path.Combine(tree, path);
            var its = (await kit.Harness.RunGitAsync(one, ["rev-parse", "--path-format=absolute", "--git-dir"], Token)).StandardOutput.Trim();
            var lender = (await kit.Harness.RunGitAsync(Path.Combine(kit.Main, path), ["rev-parse", "--path-format=absolute", "--git-dir"], Token)).StandardOutput.Trim();

            Assert.Equal(at, await HeadAsync(kit, one));
            Assert.Equal("deep.txt lib.txt".Split(' ').Single(name => path.EndsWith(name[..^4], StringComparison.Ordinal)), Path.GetFileName(Directory.EnumerateFiles(one, "*.txt").Single()));
            Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(one, ["status", "--porcelain"], Token)).StandardOutput);
            Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(one, ["for-each-ref"], Token)).StandardOutput);
            Assert.Equal(["alternates"], Directory.EnumerateFiles(Path.Combine(its, "objects"), "*", SearchOption.AllDirectories).Select(Path.GetFileName));
            Assert.Equal(at, (await kit.Harness.RunGitAsync(lender, ["for-each-ref", "--format=%(objectname)", "refs/harness"], Token)).StandardOutput.Trim());
        }

        // The build's own command for them finds nothing to fetch and nothing to write; its remotes are at no address.
        var before = File.ReadAllText(Path.Combine(tree, ".git", "config"));
        await kit.GitAsync(tree, "submodule", "update", "--init", "--recursive", "--", "lib");
        Assert.Equal(before, File.ReadAllText(Path.Combine(tree, ".git", "config")));
        Assert.Equal(recorded, await HeadAsync(kit, Path.Combine(tree, "lib")));
        Assert.Equal(later, await HeadAsync(kit, Path.Combine(kit.Main, "lib")));
    }

    /// <summary>
    /// A submodule the main checkout has as a partial clone, whose files at the commit recorded it never read, is left empty and
    /// said with what brings it, nothing fetched and the agent made all the same; once they are there it is placed.
    /// </summary>
    [Fact]
    public async Task ASubmoduleThatIsAPartialClone_IsLeftEmptyAndSaid_WhereItLacksTheFilesOfTheCommitRecorded()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var lib = await RepositoryAsync(kit, elsewhere, "lib");
        var recorded = await HeadAsync(kit, lib);
        OrchestrationKit.Write(lib, "lib.txt", "another text\n");
        await kit.Harness.CommitAllAsync(lib, "a later one", Token);
        await kit.GitAsync(lib, "config", "uploadpack.allowFilter", "true");
        await kit.GitAsync(lib, "config", "uploadpack.allowAnySHA1InWant", "true");

        var address = new Uri(lib).AbsoluteUri;
        await kit.GitAsync(kit.Main, "clone", "--quiet", "--filter=blob:none", address, "lib");
        OrchestrationKit.Write(kit.Main, ".gitmodules", $"[submodule \"lib\"]\n\tpath = lib\n\turl = {address}\n");
        await kit.GitAsync(kit.Main, "add", ".gitmodules", "lib");
        await kit.GitAsync(kit.Main, "submodule", "absorbgitdirs");
        await kit.GitAsync(kit.Main, "update-index", "--cacheinfo", $"160000,{recorded},lib");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "the library, at its first commit");

        var created = await kit.Harness.AgentService.CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "first", "model-b", empty: true, session: null, Token);

        Assert.True(created.Succeeded, OrchestrationKit.Describe(created));
        Assert.Contains(
            $"submodule 'lib' is empty there: the main checkout's repository of it, a partial clone, lacks files of commit {ReportText.Commit(recorded)}: "
                + "'git submodule update --init --recursive -- lib' there brings it, for the trees made after",
            created.Details!);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(created.Details![0], "lib")));

        await UpdateAsync(kit, kit.Main);
        Assert.Equal("lib", File.ReadAllText(Path.Combine(await kit.CreateAgentAsync("second"), "lib", "lib.txt")).Trim());
    }

    /// <summary>
    /// The submodules of an agent's worktree move with its base: one the new base records at another commit is brought to it, one
    /// it adds is placed, one it records no more is gone with its git directory, a file written where one stood and files of
    /// the tree's own, one of the same name, where another did, and one that stands at its commit keeps what the agent's builds left in it.
    /// </summary>
    [Fact]
    public async Task ARebase_BringsTheSubmodulesToWhatTheNewBaseRecords_AndTakesOutOneItRecordsNoMore()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var turns = await RepositoryAsync(kit, elsewhere, "turns");
        var (still, moves, goes, comes) = (await RepositoryAsync(kit, elsewhere, "still"), await RepositoryAsync(kit, elsewhere, "moves"), await RepositoryAsync(kit, elsewhere, "goes"), await RepositoryAsync(kit, elsewhere, "comes"));
        await AddAsync(kit, kit.Main, still, moves, goes, turns);
        var tree = await kit.CreateAgentAsync("builder");
        Assert.All(["still", "moves", "goes", "turns"], name => Assert.True(File.Exists(Path.Combine(tree, name, $"{name}.txt")), name));
        OrchestrationKit.Write(tree, "still/obj/left.txt", "a build's\n");
        OrchestrationKit.Write(tree, "goes/made.txt", "an agent's\n");
        OrchestrationKit.Write(tree, "moves/moves.txt", "an agent's\n");

        OrchestrationKit.Write(moves, "later.txt", "later\n");
        await kit.Harness.CommitAllAsync(moves, "a later one", Token);
        await kit.GitAsync(Path.Combine(kit.Main, "moves"), "-c", "protocol.file.allow=always", "pull", "--quiet", "--ff-only");
        await kit.GitAsync(kit.Main, "rm", "-q", "-f", "goes", "turns");
        await kit.Harness.CommitAllAsync(kit.Main, "one gone", Token);
        OrchestrationKit.Write(kit.Main, "goes", "a file now\n");
        OrchestrationKit.Write(kit.Main, "turns/turns.txt", "the tree's own now\n");
        await AddAsync(kit, kit.Main, comes);

        const string Goes = "submodule 'goes' goes, and what no fold takes there with it: made.txt";
        const string Moves = "submodule 'moves' moves, and what no fold takes there is discarded, but a file git does not track where its next commit has none: moves.txt";
        var dry = await kit.Harness.AgentService.RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "builder", new RebaseRequest(), apply: false, Token);
        Assert.Contains(Goes, dry.Details!);
        Assert.Contains(Moves, dry.Details!);

        // Stopped once one was taken out, it names what went: the run that finishes it no longer finds the one that is gone.
        var git = new InterceptingGitClient(kit.Harness.GitClient) { ResetFailure = new HarnessException(HarnessExit.CommandFailed, "fatal: a disk full") };
        var stopped = await kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git).RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "builder", new RebaseRequest(), apply: true, Token);
        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Contains(Goes, stopped.Details!);
        Assert.Contains(Moves, stopped.Details!);

        var rebased = await kit.Harness.AgentService.RebaseAsync(kit.Main, OrchestrationKit.Orchestrator, "builder", new RebaseRequest(), apply: true, Token);

        Assert.True(rebased.Succeeded, OrchestrationKit.Describe(rebased));
        Assert.Contains($"submodule 'moves' at {ReportText.Commit(await HeadAsync(kit, moves))}", rebased.Details!);
        Assert.Contains(Moves, rebased.Details!);
        Assert.Equal("a file now", File.ReadAllText(Path.Combine(tree, "goes")).Trim());
        Assert.Equal("the tree's own now", File.ReadAllText(Path.Combine(tree, "turns", "turns.txt")).Trim());
        Assert.All(["goes", "turns"], name => Assert.False(Directory.Exists(Path.Combine(tree, ".git", "modules", name)), name));
        Assert.Equal("later", File.ReadAllText(Path.Combine(tree, "moves", "later.txt")).Trim());
        Assert.True(File.Exists(Path.Combine(tree, "comes", "comes.txt")));
        Assert.True(File.Exists(Path.Combine(tree, "still", "obj", "left.txt")));
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(tree, ["status", "--porcelain"], Token)).StandardOutput);
    }

    /// <summary>
    /// Where a limit holds every path, an agent's worktree is refused for the paths of the submodules it would hold, and a
    /// person's of the same depth, which holds none, is made.
    /// </summary>
    [Fact]
    public async Task ASubmodulesPaths_AreWeighedForAnAgentsWorktree_NeverForAPersons()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var lib = await RepositoryAsync(kit, elsewhere, "lib");
        OrchestrationKit.Write(lib, new string('n', 90), "long\n");
        await kit.Harness.CommitAllAsync(lib, "a long name", Token);
        await AddAsync(kit, kit.Main, lib);
        var head = await HeadAsync(kit, kit.Main);

        var agents = await WorktreeRoom.ForFilesAsync(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Main, head, Token);
        var persons = await WorktreeRoom.ForFilesAsync(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Main, head, Token, agents: false);
        Assert.Equal("lib/".Length + 90, agents);
        Assert.True(persons < agents, $"{persons}");

        var nested = WorktreeAddress.Nested("o9", "a9");
        var root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root);
        var limit = Path.Combine(root, "o9", "a9").Length + 1 + agents;
        kit.Harness.WriteConfig(kit.Main, new HarnessConfig { Worktrees = new WorktreeSettings { Root = OrchestrationKit.Settings.Root, PathLimit = limit, PathBudgetMargin = 1, PathBudgetReserve = 0 } });

        var agentsTree = await kit.Harness.WorktreeService.CreateAtAsync(kit.Main, nested, Token);
        var personsTree = await kit.Harness.WorktreeService.CreateAtAsync(kit.Main, WorktreeAddress.Plain("o9-a9"), Token);

        Assert.False(agentsTree.Succeeded);
        Assert.True(personsTree.Succeeded, personsTree.Outcome.Message);
    }

    /// <summary>A submodule the tree has no directory for, as a sparse checkout leaves one out, is not said to stand there at its commit; the other is.</summary>
    [Fact]
    public async Task ASubmoduleTheTreeHasNoDirectoryFor_IsNotSaidToBeAtItsCommit()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        await AddAsync(kit, kit.Main, await RepositoryAsync(kit, elsewhere, "held"), await RepositoryAsync(kit, elsewhere, "absent"));
        var tree = await kit.CreateAgentAsync("builder");
        var submodules = new AgentSubmodules(kit.Harness.GitClient, kit.Harness.FileSystem);
        var listed = await submodules.ListAsync(kit.Main, Path.Combine(kit.Main, ".git"), "HEAD", Token);
        Assert.Equal(2, submodules.SaidIn(tree, listed).Count());

        kit.Harness.FileSystem.DeleteDirectory(Path.Combine(tree, "absent"));

        Assert.StartsWith("submodule 'held' at ", Assert.Single(submodules.SaidIn(tree, listed)));
    }

    /// <summary>
    /// What an agent's programs changed in a submodule is named by its fold, its dry run too, and stays behind: the main
    /// checkout's submodule holds none of it, and the fold brings the rest.
    /// </summary>
    [Fact]
    public async Task AFold_NamesWhatWasChangedInASubmodule_AndLeavesItThere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        await AddAsync(kit, kit.Main, await RepositoryAsync(kit, elsewhere, "lib"));
        var tree = await kit.CreateAgentAsync("builder");
        OrchestrationKit.Write(tree, "lib/lib.txt", "an agent's\n");
        OrchestrationKit.Write(tree, "own.txt", "the item's\n");
        const string Named = "submodule 'lib' holds what no fold takes, as it is a repository of its own: lib.txt";

        foreach (var apply in new[] { false, true })
        {
            var folded = await kit.Harness.AgentService.FoldAsync(kit.Main, OrchestrationKit.Orchestrator, "builder", new FoldAllowances(), apply, Token);

            Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
            Assert.Contains(Named, folded.Details!);
        }

        Assert.Equal("the item's", File.ReadAllText(Path.Combine(kit.Main, "own.txt")).Trim());
        Assert.Equal("lib", File.ReadAllText(Path.Combine(kit.Main, "lib", "lib.txt")).Trim());
    }

    /// <summary>
    /// An agent's worktree is deleted with its submodules where nothing in one is found nowhere else, and the refs that kept
    /// their commits alive in the main checkout's go with it; a commit made in one stops the deletion, which names it. What
    /// they take on the disk and in a path's length is weighed with the tree.
    /// </summary>
    [Fact]
    public async Task AnAgentsWorktree_IsDeletedWithItsSubmodules_UnlessOneHoldsACommitFoundNowhereElse()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var lib = await RepositoryAsync(kit, elsewhere, "lib", await RepositoryAsync(kit, elsewhere, "deep"));
        await AddAsync(kit, kit.Main, lib);
        await UpdateAsync(kit, kit.Main);
        var head = await HeadAsync(kit, kit.Main);

        var (bytes, longest) = await new DssHarness.Core.Worktrees.AgentSubmodules(kit.Harness.GitClient, kit.Harness.FileSystem).MeasureAsync(kit.Main, head, Token);
        Assert.Equal(await FilesAsync("lib") + await FilesAsync("lib/deep"), bytes);
        Assert.Equal(".git/modules/lib/modules/deep/objects/info/alternates.lock".Length, longest);

        var tree = await kit.CreateAgentAsync("builder");
        await kit.GitAsync(Path.Combine(tree, "lib"), "-c", "user.name=T", "-c", "user.email=t@test.invalid", "commit", "--quiet", "--allow-empty", "-m", "made here");

        var address = $"{OrchestrationKit.Orchestrator}/builder";
        var kept = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, address, force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token);

        Assert.False(kept.Succeeded);
        Assert.Contains("'lib' holds 1 commit", OrchestrationKit.Describe(kept.Outcome), StringComparison.Ordinal);

        await kit.GitAsync(tree, "submodule", "--quiet", "update", "lib");
        var deleted = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, address, force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted.Outcome));
        Assert.False(Directory.Exists(tree));

        foreach (var path in new[] { "lib", "lib/deep" })
        {
            Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(Path.Combine(kit.Main, path), ["for-each-ref", "refs/harness"], Token)).StandardOutput);
        }

        async Task<long> FilesAsync(string path)
        {
            var at = Path.Combine(kit.Main, path);
            var total = 0L;

            foreach (var file in (await kit.Harness.RunGitAsync(at, ["ls-files", "--stage"], Token)).OutputLines.Where(line => line.StartsWith("100", StringComparison.Ordinal)))
            {
                total += long.Parse((await kit.Harness.RunGitAsync(at, ["cat-file", "-s", file.Split(' ')[1]], Token)).StandardOutput.Trim(), System.Globalization.CultureInfo.InvariantCulture);
            }

            return total;
        }
    }

    /// <summary>
    /// The copy of a commit the engine builds in - the one a red test is proved in, the one a mutation check with a base runs on -
    /// is one of git's linked worktrees, and holds the submodules that commit records too: at its making, once it is moved to
    /// another commit, and none is left of it in the main checkout once it is taken away.
    /// </summary>
    [Fact]
    public async Task ACopyOfACommit_HoldsItsSubmodules_AsItIsMadeAndAsItIsMoved_AndIsTakenAwayWhole()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var (lib, goes) = (await RepositoryAsync(kit, elsewhere, "lib"), await RepositoryAsync(kit, elsewhere, "goes"));
        await AddAsync(kit, kit.Main, lib, goes);
        var first = await HeadAsync(kit, kit.Main);
        OrchestrationKit.Write(lib, "later.txt", "later\n");
        await kit.Harness.CommitAllAsync(lib, "a later one", Token);
        await kit.GitAsync(Path.Combine(kit.Main, "lib"), "-c", "protocol.file.allow=always", "pull", "--quiet", "--ff-only");
        await kit.GitAsync(kit.Main, "rm", "-q", "-f", "goes");
        await kit.Harness.CommitAllAsync(kit.Main, "moved on", Token);

        var copy = elsewhere.Combine("copy");
        var made = await kit.Harness.WorktreeService.CreateCopyAsync(kit.Main, copy, first, Token);

        Assert.True(made.Succeeded, OrchestrationKit.Describe(made.Outcome));
        Assert.True(File.Exists(Path.Combine(copy, "lib", "lib.txt")) && !File.Exists(Path.Combine(copy, "lib", "later.txt")));
        Assert.True(File.Exists(Path.Combine(copy, "goes", "goes.txt")));

        OrchestrationKit.Write(copy, "lib/left.txt", "a build's\n");
        var moved = await kit.Harness.WorktreeService.MoveCopyAsync(kit.Main, copy, "HEAD", Token);

        Assert.True(moved.Succeeded, OrchestrationKit.Describe(moved.Outcome));
        Assert.Equal("later", File.ReadAllText(Path.Combine(copy, "lib", "later.txt")).Trim());
        Assert.True(File.Exists(Path.Combine(copy, "lib", "left.txt")), "what a build left in it was taken away");
        Assert.False(File.Exists(Path.Combine(copy, "goes", "goes.txt")));

        var removed = await kit.Harness.WorktreeService.RemoveCopyAsync(kit.Main, copy);

        Assert.True(removed.Succeeded, OrchestrationKit.Describe(removed.Outcome));
        Assert.False(Directory.Exists(copy));
        Assert.False(Directory.Exists(Path.Combine(kit.Main, ".git", "worktrees", "copy")));
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(Path.Combine(kit.Main, "lib"), ["for-each-ref", "refs/harness"], Token)).StandardOutput);
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(kit.Main, ["status", "--porcelain"], Token)).StandardOutput);
    }

    private static string CCompiler => OperatingSystem.IsWindows() ? "gcc" : "cc";

    /// <summary>Gives the main checkout a C program that links the library of its submodule <c>lib</c>; the commit recorded of that.</summary>
    private static async Task<string> AddCProjectAsync(OrchestrationKit kit, TempDirectory elsewhere)
    {
        var library = await RepositoryAsync(kit, elsewhere, "lib");
        OrchestrationKit.Write(library, "lib.c", "int lib(void) { return 7; }\n");
        OrchestrationKit.Write(
            library,
            "CMakeLists.txt",
            "execute_process(COMMAND git rev-parse HEAD WORKING_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR} OUTPUT_VARIABLE at OUTPUT_STRIP_TRAILING_WHITESPACE COMMAND_ERROR_IS_FATAL ANY)\n"
            + "add_library(lib STATIC lib.c)\ntarget_compile_definitions(lib INTERFACE LIB_COMMIT=\"${at}\")\n");
        await kit.Harness.CommitAllAsync(library, "the library", Token);

        OrchestrationKit.Write(kit.Main, "CMakeLists.txt", "cmake_minimum_required(VERSION 3.20)\nproject(app C)\nadd_subdirectory(lib)\nadd_executable(app app.c)\ntarget_link_libraries(app PRIVATE lib)\n");
        OrchestrationKit.Write(kit.Main, "app.c", "#include <stdio.h>\nint lib(void);\nint main(void) { printf(\"%d %s\\n\", lib(), LIB_COMMIT); return 0; }\n");
        await AddAsync(kit, kit.Main, library);

        return await HeadAsync(kit, library);
    }

    /// <summary>Configures, builds and runs that program in <paramref name="tree"/>, each step by <paramref name="runAsync"/>.</summary>
    private static async Task BuildsInCAsync(string whose, string tree, string recorded, Func<string, string[], Task<ProcessResult>> runAsync)
    {
        foreach (var (program, arguments) in new (string, string[])[]
        {
            ("cmake", ["-S", ".", "-B", "build", "-G", "Ninja", $"-DCMAKE_C_COMPILER={CCompiler}"]),
            ("cmake", ["--build", "build"]),
        })
        {
            var done = await runAsync(program, arguments);
            Assert.True(done.Succeeded, $"{whose}: {program} {string.Join(' ', arguments)}: {done.StandardOutput}{done.StandardError}");
        }

        var ran = await runAsync(Path.Combine(tree, "build", OperatingSystem.IsWindows() ? "app.exe" : "app"), []);
        Assert.True(ran.StandardOutput.Trim() == $"7 {recorded}", $"{whose}: {ran.ExitCode}: {ran.StandardOutput}{ran.StandardError}");
    }

    /// <summary>A repository named <paramref name="name"/> with one file of its name, and <paramref name="within"/> as its submodules.</summary>
    private static async Task<string> RepositoryAsync(OrchestrationKit kit, TempDirectory temp, string name, params string[] within)
    {
        var at = Directory.CreateDirectory(temp.Combine(name)).FullName;
        await kit.Harness.InitializeGitRepositoryAsync(at, Token);
        await kit.GitAsync(at, "rm", "-r", "-q", "--ignore-unmatch", ".");
        OrchestrationKit.Write(at, $"{name}.txt", name + "\n");
        await AddAsync(kit, at, within);

        return at;
    }

    private static async Task AddAsync(OrchestrationKit kit, string at, params string[] submodules)
    {
        foreach (var one in submodules)
        {
            await kit.GitAsync(at, "-c", "protocol.file.allow=always", "submodule", "--quiet", "add", one, Path.GetFileName(one));
        }

        await kit.Harness.CommitAllAsync(at, "its files", Token);
    }

    private static Task UpdateAsync(OrchestrationKit kit, string at) => kit.GitAsync(at, "-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init", "--recursive");

    private static async Task<string> HeadAsync(OrchestrationKit kit, string at) => (await kit.Harness.RunGitAsync(at, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
}
