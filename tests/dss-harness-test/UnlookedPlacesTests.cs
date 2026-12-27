using DssHarness.Core.Agents;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Commands;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Secrets;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What each reader that answered "none" for a place it could not look at answers now: what kept the look, in its own code
/// and words (<see cref="LookedFiles"/>) - never that nothing is there, and never what is read where nothing is.
/// </summary>
public sealed class UnlookedPlacesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A tree's configuration that cannot be looked at is a file failure, the cause said - never a tree init is yet to be run
    /// in, for the main checkout, nor the main checkout's configuration read in place of the worktree's; and nor is a synced
    /// copy's, nor the marker that says a tree is one, which would have the copy taken for the repository.
    /// </summary>
    [Fact]
    public async Task ATreesConfiguration_IsNeverReadAsAnotherTrees_NorSaidToBeNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token);
        var made = await harness.WorktreeService.CreateAsync(temp.Path, "branch", useRandomName: false, Token);
        Assert.True(made.Succeeded, made.Outcome.Message);
        var worktree = made.Path;

        var main = await harness.ContextLoader.LoadAsync(temp.Path, Token);
        var branch = await harness.ContextLoader.LoadAsync(worktree, Token);
        var copy = temp.Combine("copy");

        IsDenied(await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Over(main.Layout.ConfigFile).LoadAsync(temp.Path, Token)));
        IsDenied(await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Over(branch.Layout.ConfigFile).LoadAsync(worktree, Token)));
        IsDenied(await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Over(main.Layout.SyncedCopyMarkerFile).LoadAsync(temp.Path, Token)));
        IsDenied(Assert.Throws<UnauthorizedAccessException>(() => Over((main.Layout with { RepositoryRoot = copy }).ConfigFile).ForCopy(main, copy)));

        HarnessContextLoader Over(string unlooked)
        {
            var files = new UnlookedAt(harness.FileSystem, unlooked);

            return new HarnessContextLoader(
                harness.RepositoryLocator,
                new JsonConfigStore(files),
                harness.GitClient,
                files,
                harness.Platform,
                harness.Output,
                new SyncedCopyToolCheck(harness.PublishedVersions, harness.RunningTool, CommandOrigin.Typed, harness.Output),
                new HostSecretsStore(harness.FileSystem, harness.FilePermissions, harness.Platform),
                CommandOrigin.Typed);
        }
    }

    /// <summary>
    /// A worktree whose lock cannot be looked at is not one nobody locked: what is found of it raises what kept the look, in
    /// the code of a file failure (16) and naming the lock's file, before anything of it is deleted.
    /// </summary>
    [Fact]
    public async Task AWorktreesLock_IsNeverTakenForNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token);
        var made = await harness.WorktreeService.CreateAsync(temp.Path, "locked", useRandomName: false, Token);
        Assert.True(made.Succeeded, made.Outcome.Message);
        var path = made.Path;
        var identity = await Inspector(harness.FileSystem).IdentifyAsync(temp.Path, WorktreeAddress.Plain("locked"), path, Token);
        var file = Path.Combine(identity.AdministrativeDirectory!, "locked");
        var blind = Inspector(new UnlookedAt(harness.FileSystem, file));

        Assert.Null((await Inspector(harness.FileSystem).FindAsync(temp.Path, path, identity, [], Token)).LockReason);

        var unread = await Assert.ThrowsAsync<HarnessException>(() => blind.FindAsync(temp.Path, path, identity, [], Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"Could not read whether the worktree is locked, from '{file}': {UnlookedAt.Why}."),
            (unread.ExitCode, unread.Message));

        WorktreeInspector Inspector(IFileSystem files) => new(harness.GitClient, files, harness.Platform, harness.Output);
    }

    /// <summary>
    /// A run's record of what it measured that cannot be looked at is not a run with nothing measured, whose whole suite
    /// would be run again over it; and a record of a measure call is not a call that left none.
    /// </summary>
    [Fact]
    public void ARunsRecords_AreNeverTakenForNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var segments = new RunSegments(new UnlookedAt(harness.FileSystem, RunSegments.RecordPath(temp.Path, "native")), harness.Output);
        var measured = new UnlookedAt(harness.FileSystem, AgentMeasureSupport.RecordFileOf(temp.Path, "call_1"));

        Assert.Empty(new RunSegments(harness.FileSystem, harness.Output).Load(temp.Path, "run-1", "native").Segments);

        var unread = Assert.Throws<HarnessException>(() => segments.Load(temp.Path, "run-1", "native"));

        Assert.Equal((HarnessExit.FileFailed, $"'{RunSegments.RecordPath(temp.Path, "native")}' could not be read: {UnlookedAt.Why}."), (unread.ExitCode, unread.Message));
        Assert.Null(AgentMeasureSupport.RecordOf(harness.FileSystem, temp.Path, "call_1"));
        IsDenied(Assert.Throws<UnauthorizedAccessException>(() => AgentMeasureSupport.RecordOf(measured, temp.Path, "call_1")));
    }

    /// <summary>
    /// A tree whose root cannot be looked at is not one that holds nothing, which every copy made of it would be emptied to
    /// match: each reading of it - at once, or settled - is one nobody can take, saying why.
    /// </summary>
    [Fact]
    public async Task ATreesRoot_IsNeverReadAsHoldingNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = temp.Combine("tree");
        var blind = new ManifestBuilder(new UnlookedAt(harness.FileSystem, root), harness.Platform);

        foreach (var read in new Func<Task<SyncManifest>>[]
        {
            () => blind.BuildAsync(root, _ => false, cancellationToken: Token),
            () => blind.BuildSettledAsync(root, _ => false, cancellationToken: Token),

            // A directory that is no tree of its own, as a fetched dependency's sources are read: never one that is gone.
            () => SyncKit.Service(harness, fileSystem: new UnlookedAt(harness.FileSystem, root)).ReadDirectoryAsync(root, Token),
        })
        {
            var unread = await Assert.ThrowsAsync<HarnessException>(read);

            Assert.Equal((LegExit.InputsMoved, true, $"'{root}' could not be read: {UnlookedAt.Why}. Run again once it can be read."), (unread.ExitCode, unread.Unmeasured, unread.Message));
        }

        Assert.Empty((await new ManifestBuilder(harness.FileSystem, harness.Platform).BuildAsync(root, _ => false, cancellationToken: Token)).Entries);
    }

    /// <summary>
    /// A build directory, its ninja file or its records that cannot be looked at is not a directory that is not there, one
    /// ninja did not make, nor one it recorded nothing in: the check raises what kept the look, ninja never run.
    /// </summary>
    [Fact]
    public async Task ABuildsNinjaFiles_AreNeverTakenForNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runner = Substitute.For<IProcessRunner>();

        IsDenied(await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Over(temp.Path).CheckAsync(temp.Path, ProgramDirectories.None, _ => { }, cancellationToken: Token)));
        IsDenied(await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Over(temp.Combine(NinjaDependencyCheck.ManifestFileName)).CheckAsync(temp.Path, ProgramDirectories.None, _ => { }, cancellationToken: Token)));
        IsDenied(await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => Over(temp.Combine(NinjaDependencyCheck.RecordsFileName))
                .CompilesAsync(temp.Path, ProgramDirectories.None, _ => { }, program: null, new Dictionary<string, string?>(), cancellationToken: Token)));
        Assert.Empty(runner.ReceivedCalls());

        NinjaDependencyCheck Over(string unlooked) => new(runner, new UnlookedAt(harness.FileSystem, unlooked), harness.Platform);
    }

    /// <summary>
    /// What an answer says of a place it was to find that could not be looked at: that it could not, and why, named as the
    /// answer names it - never that it is missing, is not there or does not exist, which would have the reader make again what
    /// may be there. Red where the look that failed is read as a look that found none.
    /// </summary>
    /// <param name="asked">Who asks for the place.</param>
    [Theory]
    [InlineData("an emulator's requirement")]
    [InlineData("an instance's vcvarsall.bat")]
    [InlineData("an item's directory")]
    [InlineData("an item's file")]
    [InlineData("a mark's main checkout")]
    [InlineData("a build's source")]
    public async Task APlaceAnAnswerIsToFind_IsSaidNotToBeLookedAt_NeverMissing(string asked)
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var item = temp.Combine(".harness-config", "wslDistros", "lin");
        var place = asked switch
        {
            "an instance's vcvarsall.bat" => temp.Combine("VC", "Auxiliary", "Build", "vcvarsall.bat"),
            "an item's directory" => item,
            "an item's file" => Path.Combine(item, HarnessLayout.ItemEnvFileName),
            "a build's source" => temp.Combine("App", "Shop.cs"),
            _ => temp.Combine("place"),
        };
        var files = new UnlookedAt(harness.FileSystem, place);
        Directory.CreateDirectory(item);

        var (said, expected) = asked switch
        {
            "an emulator's requirement" => (await RequirementAsync(), $"{place} could not be looked at: {UnlookedAt.Why}"),
            "an instance's vcvarsall.bat" => (
                (await visualStudio.Provider(fileSystem: files).SetUpAsync("vs", DeveloperEnvironmentCheck.Installed(temp.Path, null), "x86_64", new Dictionary<string, string>(), Token)).Failure,
                $"developer environment 'vs' found Visual Studio at '{temp.Path}', whose '{place}' could not be looked at: {UnlookedAt.Why}"),
            "an item's directory" => (Item(), $"'.harness-config/wslDistros/lin' could not be looked at: {UnlookedAt.Why}"),
            "an item's file" => (Item(), $"'.harness-config/wslDistros/lin/{HarnessLayout.ItemEnvFileName}' could not be looked at: {UnlookedAt.Why}; it declares "),
            "a mark's main checkout" => (
                await new AgentRepositoryMark(place, "o1/a1").NotLentAsync(harness.GitClient, files, temp.Path, _ => false, Token),
                $"could not be looked at: {UnlookedAt.Why}"),
            _ => (Source(), $"its source 'App/Shop.cs' could not be looked at: {UnlookedAt.Why}"),
        };

        // An item's file says after it what the file is to declare; every other answer is whole.
        Assert.Equal(expected, asked == "an item's file" ? said?[..Math.Min(expected.Length, said.Length)] : said);

        string? Item() => new HostSecretsStore(files, harness.FilePermissions, harness.Platform).ReadWslItem(layout, "lin").Problem;

        async Task<string?> RequirementAsync()
        {
            var emulator = new EmulatorConfig
            {
                HostOs = "linux",
                HostProcessor = "x86_64",
                Processor = "arm64",
                Requires = [place],
                Witness = new EmulatorWitness { Command = [TestHost.DotnetExecutable], Pattern = "x" },
            };
            var found = new LocalProgramResolver(harness.Platform, harness.FilePermissions).Resolve(EmulatorProbe.ProgramsOf(emulator), []);

            return (await new EmulatorProbe(HostDoubles.Platform(PlatformId.Linux, "x86_64"), Substitute.For<IProcessRunner>(), files).CheckAsync(emulator, found, Token)).Reason;
        }

        string? Source()
        {
            var read = new CSharpProjectRead(temp.Combine("App", "App.csproj"), [new CSharpBuild("net10.0", ["/target:library", "Shop.cs"], [])], null);

            return Assert.Single(new CSharpCompilations(files, PathCase.In(harness.FileSystem, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path)).Plan([new CSharpProjectSources(read, [new CSharpGenerated([], null)])])).Why;
        }
    }

    /// <summary>
    /// A tree's configuration that cannot be looked at is not one init is yet to write: init ends in the failure the look met,
    /// the file as it was - never one seeded in its place. Red where the look that failed is read as no file there.
    /// </summary>
    [Fact]
    public async Task AConfigurationThatCannotBeLookedAt_IsNeverWrittenAnewByInit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token);
        var file = new HarnessLayout(temp.Path, temp.Path).ConfigFile;
        var written = await File.ReadAllBytesAsync(file, Token);
        var init = new InitService(
            new UnlookedAt(harness.FileSystem, file),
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

        IsDenied(await Assert.ThrowsAsync<UnauthorizedAccessException>(() => init.InitializeAsync(temp.Path, Token)));
        Assert.Equal(written, await File.ReadAllBytesAsync(file, Token));
    }

    /// <summary>
    /// A worktrees root that cannot be looked at is not one that holds none: a listing of the worktrees, and of the agents'
    /// repositories below it, each ends in the code of a file failure the harness met (16), naming the root and why.
    /// </summary>
    [Fact]
    public async Task AWorktreesRoot_IsNeverListedAsHoldingNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, Token);
        var root = context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);
        var blind = new UnlookedAt(harness.FileSystem, root);
        var worktrees = new WorktreeService(
            harness.ContextLoader, harness.GitClient, blind, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(blind), harness.RunLock, harness.ProcessContext);

        var unlisted = await Assert.ThrowsAsync<HarnessException>(() => worktrees.ListAsync(temp.Path, Token));
        var unfound = await Assert.ThrowsAsync<HarnessException>(
            () => new AgentRepositories(harness.GitClient, blind).ListUnderAsync(context.Layout.MainCheckoutRoot, root, Token));

        Assert.Equal((HarnessExit.FileFailed, $"the worktrees root, '{root}', could not be looked in: {UnlookedAt.Why}"), (unlisted.ExitCode, unlisted.Message));
        Assert.Equal((HarnessExit.FileFailed, $"'{root}' could not be looked in: {UnlookedAt.Why}"), (unfound.ExitCode, unfound.Message));
    }

    /// <summary>
    /// An orchestrator's directory whose own .git cannot be looked at is neither a worktree nor one holding none: the
    /// listing of the agents' repositories below the root ends in the code of a file failure (16) naming it, and the
    /// repository's trees say so beside the trees they found, never passing it by; an orchestrator is not refused its name as
    /// a worktree's, but ends 16; and a deletion of the directory, forced or not, deletes nothing, since what is below it
    /// could not be told. Red where the failed look is read as a .git that is there.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorsDirectory_IsNeverSaidToHoldAGitThatCouldNotBeLookedAt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var harness = kit.Harness;
        var context = await harness.ContextLoader.LoadAsync(kit.Main, Token);
        var root = context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);
        var group = Path.Combine(root, OrchestrationKit.Orchestrator);
        var blind = new UnlookedAt(harness.FileSystem, Path.Combine(group, ".git"));
        var said = $"'{group}' could not be looked in: {UnlookedAt.Why}";

        var unlisted = await Assert.ThrowsAsync<HarnessException>(
            () => new AgentRepositories(harness.GitClient, blind).ListUnderAsync(context.Layout.MainCheckoutRoot, root, Token));
        var trees = await new RepositoryTrees(harness.GitClient, harness.Local(blind), blind, harness.Platform).HereAsync(context, here: null, Token);

        Assert.Equal((HarnessExit.FileFailed, said), (unlisted.ExitCode, unlisted.Message));
        Assert.Equal(said, trees.Unlisted);

        var other = Directory.CreateDirectory(Path.Combine(root, "o2")).FullName;
        var blindOther = new UnlookedAt(harness.FileSystem, Path.Combine(other, ".git"));
        var orchestrators = new OrchestratorService(
            harness.ContextLoader, harness.GitClient, blindOther, harness.Platform, harness.Output, harness.WorktreeService, harness.HostCopies, harness.OrchestrationStore,
            harness.OrchestrationLog, harness.ChildSessions, harness.Identity, TimeProvider.System);

        var unmade = await Assert.ThrowsAsync<HarnessException>(() => orchestrators.CreateAsync(kit.Main, "o2", "model-a", null, null, Token));

        Assert.Equal((HarnessExit.FileFailed, $"'{other}' could not be looked in: {UnlookedAt.Why}"), (unmade.ExitCode, unmade.Message));

        foreach (var force in new[] { false, true })
        {
            var kept = await harness.Worktrees(blind).DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, force, deleteEvidence: false, cancellationToken: Token);

            Assert.Equal(
                (HarnessExit.FileFailed, $"{said}. Nothing was deleted: whether '{group}' holds worktrees below it could not be told."),
                (kept.Outcome.ExitCode, kept.Outcome.Message));
        }

        Assert.True(Directory.Exists(Path.Combine(kit.Worktree("ag"), ".git")));
        Assert.Contains(
            Prose.Words(
                "the `.git` a directory holds of its own (`WorktreeInspector.HoldsOwnGit`), which ends as a directory that could not be looked in "
                + "(`16`, naming it) wherever the answer decides alone: never as a worktree there, nor as one whose worktrees below are passed by."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A .git that is a link to nothing is one the directory holds of its own: an orchestrator's directory holding a child
    /// with one is never deleted, forced or not, since what the child is could not be told. Red where the .git is asked by
    /// where it leads, and the directory goes with the child.
    /// </summary>
    [Fact]
    public async Task AGitThatIsALinkToNothing_IsOneTheDirectoryHolds()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var group = Path.Combine(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), OrchestrationKit.Orchestrator);
        var left = Directory.CreateDirectory(Path.Combine(group, "left")).FullName;
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(left, ".git"), Directory.CreateDirectory(outside.Combine("gone")).FullName));
        Directory.Delete(outside.Combine("gone"));

        var refused = await kit.Harness.WorktreeService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, force: true, deleteEvidence: false, cancellationToken: Token);

        Assert.Equal(HarnessExit.FileFailed, refused.Outcome.ExitCode);
        Assert.StartsWith($"The configuration of the repository at '{left}' could not be read: ", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith($" Nothing was deleted: whether '{group}' holds worktrees below it could not be told.", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(left));
    }

    /// <summary>
    /// The actions' directory that cannot be looked at is not one whose runs kept nothing: a sync asked to carry a run's
    /// artifacts ends as a file this machine could not read does (3), naming the directory and what kept the look, never the
    /// usage error (10) of a run that kept none.
    /// </summary>
    [Fact]
    public async Task TheActionsDirectory_IsNeverReadAsARunThatKeptNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(temp.Path, Token);
        var actions = (await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.RunnerActionsDirectory;
        var sync = SyncKit.Service(harness, fileSystem: new UnlookedAt(harness.FileSystem, actions));

        const string Run = "20260917-100000-0a1b2c3d";
        var outcome = await sync.SyncHostsAsync(temp.Path, null, new SyncOptions { Artifact = Run }, [], Token);

        Assert.Equal(
            (LegExit.InputsMoved,
                $"'{PathPatterns.Normalize(Path.GetRelativePath(temp.Path, actions))}' could not be listed for what run '{Run}' kept: {UnlookedAt.Why}. "
                    + "Run again once it can be read."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>What kept the look, as it came: a file failure the harness met, ending in its own code.</summary>
    private static void IsDenied(UnauthorizedAccessException raised)
        => Assert.Equal((HarnessExit.FileFailed, $"{UnlookedAt.Why}."), (KnownCauses.Meaning(raised).ExitCode, raised.Message));
}
