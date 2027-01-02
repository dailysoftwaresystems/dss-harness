using NSubstitute;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Commands;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Secrets;
using DssHarness.Core.Sync;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// Assembles real services for tests that exercise behaviour end to end. Using the
/// real collaborators is deliberate: these services exist to manipulate git and the
/// file system, and a substitute for both would only prove the substitute works.
/// </summary>
public sealed class HarnessFactory
{
    /// <summary>Assembles the services.</summary>
    /// <param name="verbose">Whether the output shows detail.</param>
    /// <param name="home">
    /// How the output writes this machine's home: as a host answering another machine writes it, or as it is
    /// where this is left out.
    /// </param>
    /// <param name="processes">
    /// What every program the services start passes through, over the real runner - a test's counting of what git is
    /// started for; the real runner alone where this is left out.
    /// </param>
    /// <param name="files">What every file the services read passes through, over the real file system; the real one alone where this is left out.</param>
    /// <param name="pins">The trees isolated work writes, which its git is run by; none where not given.</param>
    public HarnessFactory(bool verbose = false, HomeShorthand? home = null, Func<IProcessRunner, IProcessRunner>? processes = null, Func<IFileSystem, IFileSystem>? files = null, GitDirectoryPins? pins = null)
    {
        // This machine as a user's process on it, whatever account runs the suite - an administrator's on a hosted Windows
        // runner, where every agent the real answer reaches would be refused as elevated; a test of that refusal asks for
        // an elevated platform of its own.
        Platform = Elevation.User;
        FilePermissions = FilePermissionsFactory.Create();

        // The real console output, writing to buffers: a hand-written recorder would test
        // that the recorder behaves, not that the output does.
        Output = new ConsoleHarnessOutput(StandardOutput, StandardError, verbose, home);

        var physical = new IsolatedFiles(new PhysicalFileSystem(FilePermissions));
        FileSystem = files is null ? physical : files(physical);
        var runner = new ProcessRunner(Platform, FilePermissions, CliRunner.CliProgram);
        ProcessRunner = processes is null ? runner : processes(runner);
        _heard = processes is not null;
        ProcessTable = ProcessTableFactory.Create(Platform, ProcessRunner);
        GitClient = new GitClient(ProcessRunner, Output, Windows, localVariables: LocalVariables, pins: pins);
        RepositoryLocator = new RepositoryLocator(GitClient, FileSystem);
        ConfigStore = new JsonConfigStore(FileSystem);
        GitIgnoreManager = new GitIgnoreManager(FileSystem);
        ProjectDetector = new ProjectDetector(FileSystem);
        VerifyGitService = new VerifyGitService(GitClient, RepositoryLocator, ConfigStore, FileSystem, Output);

        PathBudget = new PathBudget(Platform);
        ProcessContext = new FixedProcessContext();
        ContextLoader = new HarnessContextLoader(
            RepositoryLocator,
            ConfigStore,
            GitClient,
            FileSystem,
            Platform,
            Output,
            new SyncedCopyToolCheck(PublishedVersions, RunningTool, CommandOrigin.Typed, Output),
            new HostSecretsStore(FileSystem, FilePermissions, Platform),
            CommandOrigin.Typed);
        LocalTransport = Local(FileSystem);
        RunLock = new RunLock(FileSystem, Output, Identity, HostCopyRecord);
        Slots = new MachineDispatchQueue(FileSystem, Output, Identity, ScratchSlotsRecord());
        WorktreeService = new WorktreeService(ContextLoader, GitClient, FileSystem, PathBudget, Platform, Output, HostCopies, LocalTransport, RunLock, ProcessContext);

        AnchorRegistryLocator = new AnchorRegistryLocator(GitClient);
        AnchorRegistryLock = new NamedMutexAnchorRegistryLock(Platform, Output, TimeProvider.System);
        AnchorRegistryService = new AnchorRegistryService(ContextLoader, AnchorRegistryLocator, AnchorRegistryLock, FileSystem);
        AnchorBalanceService = new AnchorBalanceService(ContextLoader, AnchorRegistryLocator, AnchorRegistryLock, GitClient, FileSystem);

        // A double rather than the real service: init --install-tools calls it for every declared leg,
        // and the real one reaches hosts. A test that declared a leg would otherwise try to install a
        // .NET SDK somewhere, which is not what any of these tests are about.
        ToolProvisionService = Substitute.For<IToolProvisionService>();
        ToolProvisionService
            .ProvisionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ToolProvisionReport([])));

        OrchestrationStore = new OrchestrationStore(FileSystem, Output);
        ShippedCopiesUpdate = new ShippedCopiesUpdate(
            FileSystem,
            Platform,
            new WorkflowValidationService(ContextLoader, FileSystem, Platform, new AgentKeyStore(FileSystem, FilePermissions, Platform), DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild),
            OrchestrationStore,
            RunningTool);
        InitService = new InitService(
            FileSystem,
            RepositoryLocator,
            ConfigStore,
            GitIgnoreManager,
            ProjectDetector,
            VerifyGitService,
            AnchorRegistryLocator,
            ToolProvisionService,
            GitClient,
            new ManagedIgnoreCheck(GitClient, FileSystem, Platform, Output),
            Platform,
            PathBudget,
            ShippedCopiesUpdate,
            new DssHarness.Core.Codebase.CodeGraphResolvers([], ProcessRunner));

        OrchestrationLog = new OrchestrationLog(FileSystem, TimeProvider.System, Output, OrchestrationStore);
        Transcripts = TranscriptsOver(FileSystem);
        ChildSessions = SessionsOver(FileSystem);
        OrchestratorService = new OrchestratorService(ContextLoader, GitClient, FileSystem, Platform, Output, WorktreeService, HostCopies, OrchestrationStore, OrchestrationLog, ChildSessions, Identity, TimeProvider.System);
        AgentService = Agents(FileSystem, AnchorRegistryService);
    }

    /// <summary>
    /// Writes the record of <paramref name="run"/>, so it stands: what a command hands to a run, asks of it or logs of it is
    /// written to one that stands alone (<see cref="OrchestrationStore.IntoStanding{T}"/>).
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="made">When it was made; the epoch where a test says nothing of it.</param>
    public void RunStands(OrchestratorLayout run, DateTimeOffset? made = null)
        => OrchestrationStore.WriteOrchestrator(run, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = run.Name, Model = "model-a", Parallel = 1, CreatedAt = made ?? DateTimeOffset.UnixEpoch });

    /// <summary>
    /// The agent service over <paramref name="fileSystem"/>, <paramref name="anchors"/> and <paramref name="gitClient"/>, for a
    /// test that changes what one of them does.
    /// </summary>
    /// <param name="fileSystem">
    /// Reads and writes everything the service keeps on disk: both trees, the run lock, the orchestrator's records and
    /// log, and the transcripts it keeps.
    /// </param>
    /// <param name="anchors">Applies an agent's rows.</param>
    /// <param name="gitClient">Asks git, for the service and the worktrees it makes and removes; the real one where null.</param>
    /// <param name="hostCopies">
    /// Removes the copies hosts keep of a worktree; the one that reaches no host where null, for a deletion whose
    /// questions never leave this machine.
    /// </param>
    /// <param name="runLock">
    /// The lock the service, its worktrees and who holds are asked of; one over <paramref name="fileSystem"/> and this harness's
    /// record of the holds on hosts' copies where null.
    /// </param>
    public AgentService Agents(IFileSystem fileSystem, IAnchorRegistryService anchors, IGitClient? gitClient = null, IHostCopyRemover? hostCopies = null, RunLock? runLock = null)
    {
        runLock ??= new RunLock(fileSystem, Output, Identity, HostCopyRecord);
        var copies = hostCopies ?? HostCopies;

        return new(
            ContextLoader,
            gitClient ?? GitClient,
            fileSystem,
            Platform,
            Output,
            FilePermissions,
            Worktrees(fileSystem, gitClient, copies, runLock),
            copies,
            runLock,
            new TreeHolders(runLock, Slots, Identity),
            AnchorRegistryLocator,
            anchors,
            SyncKit.Service(this, fileSystem: fileSystem, git: gitClient),
            TranscriptsOver(fileSystem),
            new OrchestrationStore(fileSystem, Output),
            new OrchestrationLog(fileSystem, TimeProvider.System, Output, new OrchestrationStore(fileSystem, Output)),
            SessionsOver(fileSystem),
            TimeProvider.System,
            ProcessContext,
            new DssHarness.Core.Mutations.ArmListingReader(SyncKit.Service(this, fileSystem: fileSystem, git: gitClient), fileSystem, Platform),
            Local(fileSystem),
            new DssHarness.Core.Sync.HostCopyRecord(fileSystem, Platform.PathComparison),
            Identity,
            CodebaseGraph);
    }

    /// <summary>The worktree service over <paramref name="fileSystem"/>, as <see cref="Agents"/> makes the one its agents' worktrees are made and removed by.</summary>
    /// <param name="fileSystem">Reads, writes and removes the worktrees.</param>
    /// <param name="gitClient">Asks git; the real one where null.</param>
    /// <param name="hostCopies">Removes the copies hosts keep of a worktree; the one that reaches no host where null.</param>
    /// <param name="runLock">The lock; one over <paramref name="fileSystem"/> where null.</param>
    public WorktreeService Worktrees(IFileSystem fileSystem, IGitClient? gitClient = null, IHostCopyRemover? hostCopies = null, RunLock? runLock = null)
        => new(
            ContextLoader,
            gitClient ?? GitClient,
            fileSystem,
            PathBudget,
            Platform,
            Output,
            hostCopies ?? HostCopies,
            Local(fileSystem),
            runLock ?? new RunLock(fileSystem, Output, Identity, HostCopyRecord),
            ProcessContext);

    /// <summary>
    /// The records of what orchestrators' steps leave running over <paramref name="fileSystem"/>, ending what a gone process
    /// left as the real command ends it, and saying so on this factory's output.
    /// </summary>
    /// <param name="fileSystem">Reads, writes and removes the records.</param>
    public ChildSessions SessionsOver(IFileSystem fileSystem)
        => new(fileSystem, Identity, new LeftSessions(Platform, ProcessTable), Output, new EndedChildSessions());

    /// <summary>The records of what orchestrators' steps leave running over the real disk.</summary>
    public ChildSessions ChildSessions { get; }

    /// <summary>
    /// The record of heavy legs a test's agents read, kept under a scratch directory of its own so no test ever reads
    /// the machine's real record: a dry run only reads it, and what it holds is the test's to say.
    /// </summary>
    public MachineDispatchQueue Slots { get; }

    private static string ScratchSlotsRecord()
        => Path.Combine(TestHost.TemporaryRoot, "h-" + Guid.NewGuid().ToString("N"), MachineDispatchQueue.FileNameFor("tests"));

    /// <summary>
    /// This harness's record of the holds on hosts' copies and on their places, as production keeps one for the user
    /// (<see cref="RunLock.HostCopiesPathFor"/>): kept under a scratch directory of its own, so every run lock a test builds
    /// over this harness - its own and each a test makes beside it - reads and writes the one file, the very file production
    /// does, and no test ever reads the machine's real record or another harness's.
    /// </summary>
    public Func<string> HostCopyRecord { get; } = HostCopyRecordIn(Path.Combine(TestHost.TemporaryRoot, "h-" + Guid.NewGuid().ToString("N"), RunLock.HostCopiesPrefix + ".json"));

    /// <summary>The record at <paramref name="path"/>, as a run lock asks for it.</summary>
    private static Func<string> HostCopyRecordIn(string path) => () => path;

    /// <summary>Claude Code's transcripts over <paramref name="fileSystem"/>, in <see cref="ClaudeConfigDirectory"/> where a test sets it.</summary>
    private ClaudeTranscripts TranscriptsOver(IFileSystem fileSystem)
        => new(fileSystem, Platform, name => name == ClaudeTranscripts.ConfigDirectoryVariable ? ClaudeConfigDirectory : Environment.GetEnvironmentVariable(name));

    public StringWriter StandardOutput { get; } = SaidKeys.Writer("the standard output");

    public StringWriter StandardError { get; } = SaidKeys.Writer("the standard error");

    public IHostPlatform Platform { get; }

    /// <summary>What Windows says of where a place is: every drive letter a disk of this machine's, and nothing else told (<see cref="WindowsDouble.Disks"/>).</summary>
    internal WindowsDouble Windows { get; } = WindowsDouble.Disks();

    public IFilePermissions FilePermissions { get; }

    public IHarnessOutput Output { get; }

    public IFileSystem FileSystem { get; }

    public IProcessRunner ProcessRunner { get; }

    /// <summary>Whether a test hears every program this harness starts, so each is started.</summary>
    private readonly bool _heard;

    /// <summary>How this machine publishes its process table, which contention sampling reads.</summary>
    public IProcessTable ProcessTable { get; }

    public IGitClient GitClient { get; }

    /// <summary>The git and gh writes a step publishes with, over this harness's git and its gh.</summary>
    public GitPublisher GitPublisher => new(GitClient, new GhProcess(ProcessRunner, LocalVariables));

    /// <summary>
    /// Which variables git reads a repository from, asked of git once for the whole test run, as a command
    /// asks once: a factory is made per test, and asking per factory would start a git process for each.
    /// </summary>
    public GitLocalVariables LocalVariables => SharedLocalVariables;

    private static readonly GitLocalVariables SharedLocalVariables = new(
        new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram));

    public IRepositoryLocator RepositoryLocator { get; }

    public IConfigStore ConfigStore { get; }

    /// <summary>The reader of a run's records, over this factory's files and process.</summary>
    /// <param name="fileSystem">The files it reads; the factory's own where none is given.</param>
    public Core.Runs.RunStates RunStates(IFileSystem? fileSystem = null)
        => new(fileSystem ?? FileSystem, new LogOwnership(fileSystem ?? FileSystem, Output, Identity), Identity, TimeProvider.System);

    /// <summary>How a process is told from the next holder of its id; the real one, so tests measure this process.</summary>
    public IProcessIdentity Identity { get; } = new ProcessIdentity(new HostPlatform());

    public IGitIgnoreManager GitIgnoreManager { get; }

    public IProjectDetector ProjectDetector { get; }

    public IPathBudget PathBudget { get; }

    /// <summary>What deleting a worktree does on hosts: nothing, since no host is reached from these tests.</summary>
    public IHostCopyRemover HostCopies { get; } = new NoHostCopies();

    /// <summary>This machine's own transport over the real disk, which knows the claims sweeps hold on their workers.</summary>
    public LocalSyncTransport LocalTransport { get; }

    /// <summary>
    /// This machine's own transport over <paramref name="fileSystem"/>, which knows the claims sweeps hold on their workers,
    /// asking <paramref name="runLock"/>, or one of its own over that file system.
    /// </summary>
    public LocalSyncTransport Local(IFileSystem fileSystem, RunLock? runLock = null)
        => new(fileSystem, new ManifestBuilder(fileSystem, Platform), GitClient, Platform, Windows, MutationWorkers.CopyClaims(fileSystem, Output, Identity), runLock ?? new RunLock(fileSystem, Output, Identity, HostCopyRecord));

    public IHarnessContextLoader ContextLoader { get; }

    /// <summary>
    /// What nuget.org is taken to publish: nothing, until a test says, so no command typed in a synced
    /// copy warns unless the test is about that.
    /// </summary>
    public PublishedVersionsDouble PublishedVersions { get; } = new();

    /// <summary>The build taken to be running.</summary>
    /// <summary>What brings a repository's copies of the shipped workflows to this version's.</summary>
    public ShippedCopiesUpdate ShippedCopiesUpdate { get; }

    public RunningToolDouble RunningTool { get; } = new();

    public IWorktreeService WorktreeService { get; }

    public IAnchorRegistryLocator AnchorRegistryLocator { get; }

    public NamedMutexAnchorRegistryLock AnchorRegistryLock { get; }

    public IAnchorRegistryService AnchorRegistryService { get; }

    public IAnchorBalanceService AnchorBalanceService { get; }

    public VerifyGitService VerifyGitService { get; }

    public InitService InitService { get; }

    /// <summary>The tool provisioning init calls, a double so no test reaches a host.</summary>
    public IToolProvisionService ToolProvisionService { get; }

    /// <summary>The run lock, in the main checkout of whichever repository a test makes.</summary>
    public RunLock RunLock { get; }

    /// <summary>Orchestrators' and agents' records.</summary>
    public OrchestrationStore OrchestrationStore { get; }

    /// <summary>Orchestrators' logs.</summary>
    public OrchestrationLog OrchestrationLog { get; }

    /// <summary>
    /// Where Claude Code's configuration is taken to be: a directory no test makes unless it says, so no test ever reads
    /// this machine's own transcripts.
    /// </summary>
    public string ClaudeConfigDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "dss-harness-no-claude-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// This process's working directory as the services here read it: the process's own until a test fixes one, which a
    /// test does to say where a command was typed from.
    /// </summary>
    public FixedProcessContext ProcessContext { get; }

    /// <summary>Finds and keeps agents' Claude transcripts, under <see cref="ClaudeConfigDirectory"/>.</summary>
    public ClaudeTranscripts Transcripts { get; }

    public IOrchestratorService OrchestratorService { get; }

    public AgentService AgentService { get; }

    /// <summary>The sync of a run's codebase graph over this build's implementations, as the tool registers it: one for the factory, as one for the process.</summary>
    public DssHarness.Core.Codebase.CodebaseGraphService CodebaseGraph
        => _codebaseGraph ??= new(GitClient, FileSystem, OrchestrationStore, DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild, Platform, RunningTool, Output, TimeProvider.System, DssHarness.Core.Codebase.CodeGraphResolvers.OfThisBuild(ProcessRunner, FileSystem, OrchestrationStore, TestHost.System), GraphToolchains(FileSystem));

    /// <summary>What holds the toolchain of a tree of agents' work a sync starts, over <paramref name="files"/>, as the tool registers it: under no isolation, unless <paramref name="isolation"/> decides one.</summary>
    internal DssHarness.Core.Codebase.GraphToolchains GraphToolchains(IFileSystem files, IAgentIsolation? isolation = null) => new(isolation ?? new TestIsolation(), files, Windows, Platform, Output, new DssHarness.Core.Orchestration.AgentsWork(files, GitClient, OrchestrationStore, Identity));

    /// <summary>The run's ledger of its folds, as the tool registers it.</summary>
    public DssHarness.Core.Orchestration.Flow.FoldLedger FoldLedger => new(OrchestrationStore, FileSystem, TimeProvider.System);

    /// <summary>What a run's work items changed themselves, as the tool registers it.</summary>
    public DssHarness.Core.Orchestration.Flow.ItemChanges ItemChanges
        => new(OrchestrationStore, AgentService, CodebaseGraph, GitClient, FileSystem, FilePermissions, Output);

    /// <summary>What a work item's own changes affect, asked as a test step asks it, as the tool registers it.</summary>
    public DssHarness.Core.Orchestration.Flow.ItemAffected ItemAffected => new(ItemChanges, CodebaseGraph, FileSystem, OrchestrationStore, RerunTree);

    /// <summary>What takes a work item's change of one file out of a tree, as the tool registers it.</summary>
    public DssHarness.Core.Orchestration.Flow.OwnTakeOut OwnTakeOut => new(GitClient, FileSystem, FilePermissions);

    /// <summary>The copies a run's red tests are run again in without one item's changes, as the tool registers them.</summary>
    public DssHarness.Core.Orchestration.Flow.RerunTree RerunTree
        => new(WorktreeService, GitClient, FileSystem, FilePermissions, Platform, Output, OwnTakeOut);

    /// <summary>Who broke a red test, proved, as the tool registers it.</summary>
    public DssHarness.Core.Orchestration.Flow.RedProof RedProof => new(ItemChanges, RerunTree, GitClient, OrchestrationStore, FileSystem);

    /// <summary>The engine's own syncs of a run's codebase graph, over <see cref="CodebaseGraph"/>.</summary>
    public DssHarness.Core.Orchestration.Flow.FlowGraphSyncs GraphSyncs
        => _graphSyncs ??= new(CodebaseGraph, OrchestrationStore, FoldLedger, ContextLoader, Platform, FileSystem, Output, TimeProvider.System);

    private DssHarness.Core.Codebase.CodebaseGraphService? _codebaseGraph;
    private DssHarness.Core.Orchestration.Flow.FlowGraphSyncs? _graphSyncs;

    /// <summary>
    /// Gives the repository whose work tree is <paramref name="path"/>, its git directory <c>.git</c> beneath it, the
    /// identity its commits are made under and a fixture that holds still - every repository a test commits in, never the
    /// machine's own identity, which the test host leaves out of git's configuration and a machine may have none of. Still:
    /// git's own background maintenance, run after a commit (git 2.55's), would race the tests that read the repository's
    /// object directory while it rewrites its own book-keeping there. Written into the repository's config file at once
    /// rather than by a <c>git config</c> each: this runs for thousands of tests, and four programs started apiece are
    /// minutes of the slowest runner's suite.
    /// </summary>
    public static void HoldStill(string path)
        => File.AppendAllText(
            Path.Combine(path, ".git", "config"),
            "[user]\n\temail = harness@test.invalid\n\tname = Harness Test\n" +
            "[gc]\n\tauto = 0\n" +
            "[maintenance]\n\tauto = false\n");

    /// <summary>
    /// Creates a git repository with one commit, so worktrees can be added: a copy of the one made once
    /// (<see cref="RepositoryMadeOnce"/>), or, where the test hears each program started or the directory holds something,
    /// one made there.
    /// </summary>
    public async Task InitializeGitRepositoryAsync(string path, CancellationToken cancellationToken)
    {
        if (_heard || !await RepositoryMadeOnce.CopyAsync(this, path, "committed", static (harness, made) => harness.MakeGitRepositoryAsync(made, CancellationToken.None), cancellationToken))
        {
            await MakeGitRepositoryAsync(path, cancellationToken);
        }
    }

    /// <summary>Makes the repository <see cref="InitializeGitRepositoryAsync"/> gives, at <paramref name="path"/>.</summary>
    internal async Task MakeGitRepositoryAsync(string path, CancellationToken cancellationToken)
    {
        await RunGitAsync(path, ["init", "--quiet", "."], cancellationToken);
        HoldStill(path);

        File.WriteAllText(Path.Combine(path, "README.md"), "test repository");

        await RunGitAsync(path, ["add", "-A"], cancellationToken);
        await RunGitAsync(path, ["commit", "--quiet", "-m", "initial"], cancellationToken);
    }

    /// <summary>
    /// Creates a repository, runs init in it, and replaces the seeded configuration with
    /// <paramref name="config"/> when one is given.
    /// </summary>
    /// <remarks>
    /// The ignore rules and placeholders init wrote are then made again for <paramref name="config"/>, as init
    /// makes them for the configuration it finds: its worktrees root, not the one init seeds, is where the tests'
    /// worktrees go. Written after init rather than before it, so a test can hand over a configuration the
    /// validator refuses, to see a later command refuse it.
    /// </remarks>
    public async Task InitializeHarnessAsync(
        string path,
        CancellationToken cancellationToken,
        HarnessConfig? config = null)
    {
        // Init writes which version of the tool ran it: one a test gave its own is no copy's.
        if (_heard || RunningTool.Version != new RunningToolDouble().Version || !await RepositoryMadeOnce.CopyAsync(this, path, "initialised", static (harness, made) => harness.MakeHarnessAsync(made, CancellationToken.None), cancellationToken))
        {
            await MakeHarnessAsync(path, cancellationToken);
        }

        if (config is not null)
        {
            WriteConfig(path, config);

            var seeded = Path.Combine(path, WorktreeSettings.SeededRoot);

            if (!HarnessLayout.RootSlots(config.Worktrees.Root).Contains(WorktreeSettings.SeededRoot, StringComparer.Ordinal))
            {
                FileSystem.DeleteDirectory(seeded);
            }

            GitIgnoreManager.Update(
                Path.Combine(path, ".gitignore"),
                [.. InitService.BuildIgnoreRules(config.Worktrees, config.Legs.Values).Select(rule => rule.Rule)]);

            foreach (var slot in HarnessLayout.RootSlots(config.Worktrees.Root))
            {
                var directory = Path.Combine(path, slot);
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, HarnessLayout.GitKeepFileName), string.Empty);
            }
        }
    }

    /// <summary>Makes a repository with one commit at <paramref name="path"/> and runs init in it.</summary>
    internal async Task MakeHarnessAsync(string path, CancellationToken cancellationToken)
    {
        await MakeGitRepositoryAsync(path, cancellationToken);

        var outcome = await InitService.InitializeAsync(path, cancellationToken);
        Assert.True(outcome.Succeeded, outcome.Message);
    }

    /// <summary>Commits everything in the working tree.</summary>
    public async Task CommitAllAsync(string path, string message, CancellationToken cancellationToken)
    {
        await RunGitAsync(path, ["add", "-A"], cancellationToken);
        await RunGitAsync(path, ["commit", "--quiet", "--allow-empty", "-m", message], cancellationToken);
    }

    /// <summary>
    /// The directories of the tree of HEAD of the repository at <paramref name="path"/>, as a run started there reads its
    /// lists of paths against them (<see cref="TreeDirectories"/>).
    /// </summary>
    public async Task<TreeDirectories> StartTreeAsync(string path, CancellationToken cancellationToken)
        => await TreeDirectories.AtAsync(GitClient, path, await GitClient.ResolveCommitAsync(path, "HEAD", cancellationToken), Platform.PathComparison, cancellationToken);

    /// <summary>Replaces the configuration of the repository at <paramref name="repositoryRoot"/>.</summary>
    public void WriteConfig(string repositoryRoot, HarnessConfig config)
        => ConfigStore.Save(ConfigPath(repositoryRoot), config);

    /// <summary>A configuration whose anchor registries hold each row's Trigger to its verdict (anchors.triggerCarriesVerdict).</summary>
    public static HarnessConfig TriggerCarriesVerdict()
        => new() { Anchors = new AnchorSettings { TriggerCarriesVerdict = true } };

    /// <summary>Where the configuration of <paramref name="repositoryRoot"/> lives.</summary>
    public static string ConfigPath(string repositoryRoot)
        => Path.Combine(repositoryRoot, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);

    /// <summary>Where a worktree of <paramref name="repositoryRoot"/> lives.</summary>
    public static string WorktreePath(string repositoryRoot, string name)
        => Path.Combine(
            repositoryRoot,
            HarnessLayout.DirectoryName,
            HarnessLayout.WorktreesDirectoryName,
            name);

    /// <summary>Runs git, failing the test when git itself fails.</summary>
    public async Task<GitCommandResult> RunGitAsync(
        string directory,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        var result = await GitClient.RunAsync(directory, arguments, cancellationToken: cancellationToken);

        Assert.True(
            result.Succeeded,
            $"git {string.Join(' ', arguments)} failed ({result.ExitCode}): {result.FailureMessage}");

        return result;
    }

    /// <summary>
    /// Adds the repository <paramref name="from"/> to <paramref name="superproject"/> as the submodule <paramref name="name"/>,
    /// checked out and staged, as <c>git submodule add</c> leaves one: its git directory below the superproject's, its
    /// <c>.gitmodules</c> entry, its url in the superproject's configuration.
    /// </summary>
    /// <remarks>
    /// Made without that command, which is a shell script, and without the fetch of a clone, which git starts through a shell:
    /// inside Windows' process container Git for Windows' shell does not start, and git's own program does. So the commits come
    /// by a bundle, which git reads itself.
    /// </remarks>
    /// <param name="superproject">The superproject's checkout.</param>
    /// <param name="from">The repository it is made of, whole, which its url names.</param>
    /// <param name="name">Its name and its path in the superproject.</param>
    /// <param name="cancellationToken">Cancels git.</param>
    public async Task AddSubmoduleAsync(string superproject, string from, string name, CancellationToken cancellationToken)
    {
        var url = from.Replace('\\', '/');
        var checkout = Path.Combine(superproject, name);
        var gitDirectory = (await RunGitAsync(superproject, ["rev-parse", "--path-format=absolute", "--git-path", $"modules/{name}"], cancellationToken)).StandardOutput.Trim();
        var bundle = gitDirectory + ".bundle";
        Directory.CreateDirectory(Path.GetDirectoryName(bundle)!);

        await RunGitAsync(from, ["bundle", "create", "--quiet", bundle, "--all", "HEAD"], cancellationToken);
        await RunGitAsync(superproject, ["clone", "--quiet", "--separate-git-dir", gitDirectory, bundle, checkout], cancellationToken);
        File.Delete(bundle);

        await RunGitAsync(checkout, ["remote", "set-url", "origin", url], cancellationToken);
        await RunGitAsync(checkout, ["config", "core.worktree", Path.GetRelativePath(gitDirectory, checkout).Replace('\\', '/')], cancellationToken);

        // Hidden on Windows, where a hidden file is not written over; hidden again, as git leaves it.
        var link = Path.Combine(checkout, ".git");
        var attributes = File.GetAttributes(link);
        File.Delete(link);
        File.WriteAllText(link, $"gitdir: {Path.GetRelativePath(checkout, gitDirectory).Replace('\\', '/')}\n");
        File.SetAttributes(link, attributes);

        await RunGitAsync(superproject, ["config", "--file", ".gitmodules", $"submodule.{name}.path", name], cancellationToken);
        await RunGitAsync(superproject, ["config", "--file", ".gitmodules", $"submodule.{name}.url", url], cancellationToken);
        await RunGitAsync(superproject, ["config", $"submodule.{name}.url", url], cancellationToken);
        await RunGitAsync(superproject, ["config", $"submodule.{name}.active", "true"], cancellationToken);
        await RunGitAsync(superproject, ["-c", "advice.addEmbeddedRepo=false", "add", ".gitmodules", name], cancellationToken);
    }

    /// <summary>
    /// Deletes the object <paramref name="revision"/> names from the repository's store, as a damaged
    /// repository - or a partial clone that cannot fetch it - lacks one: git still lists the file, and
    /// cannot read it.
    /// </summary>
    public async Task LoseObjectAsync(string repository, string revision, CancellationToken cancellationToken)
    {
        var objectId = (await RunGitAsync(repository, ["rev-parse", revision], cancellationToken)).StandardOutput.Trim();
        var loose = Path.Combine(repository, ".git", "objects", objectId[..2], objectId[2..]);

        // git writes its objects read-only.
        File.SetAttributes(loose, FileAttributes.Normal);
        File.Delete(loose);
    }

    /// <summary>
    /// Stores <paramref name="content"/> and stages it under <paramref name="quotedName"/>, a name as
    /// git's C-style quoting spells it: so a test can hold a name no file system here can, such as
    /// bytes that are not UTF-8 (<c>"caf\351.md"</c>) or a line break.
    /// </summary>
    /// <param name="repository">The repository's root.</param>
    /// <param name="quotedName">The name, in double quotes, with git's escapes.</param>
    /// <param name="content">What the file holds.</param>
    /// <param name="cancellationToken">Cancels git.</param>
    public async Task StageAsync(string repository, string quotedName, string content, CancellationToken cancellationToken)
    {
        var stored = await RunGitWithInputAsync(repository, ["hash-object", "-w", "--stdin"], content, cancellationToken);

        await RunGitWithInputAsync(
            repository,
            ["update-index", "--index-info"],
            $"100644 {stored.Trim()} 0\t{quotedName}\n",
            cancellationToken);
    }

    /// <summary>
    /// Marks <paramref name="quotedName"/>, as <see cref="StageAsync"/> spells it, as one git takes for what its index holds
    /// though no file is there, as a sparse checkout does: so a name no file system here can hold can be committed and sit
    /// in a clean tree.
    /// </summary>
    /// <param name="repository">The repository's root.</param>
    /// <param name="quotedName">The name, in double quotes, with git's escapes.</param>
    /// <param name="cancellationToken">Cancels git.</param>
    public Task SkipWorktreeAsync(string repository, string quotedName, CancellationToken cancellationToken)
        => RunGitWithInputAsync(repository, ["update-index", "--skip-worktree", "--stdin"], quotedName + "\n", cancellationToken);

    /// <summary>Runs git with <paramref name="input"/> on its standard input, failing the test when git fails.</summary>
    private async Task<string> RunGitWithInputAsync(
        string directory,
        string[] arguments,
        string input,
        CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunAsync(
            new ProcessRequest { FileName = "git", Arguments = arguments, WorkingDirectory = directory, StandardInput = input },
            cancellationToken);

        Assert.True(
            result.ExitCode == 0,
            $"git {string.Join(' ', arguments)} failed ({result.ExitCode}): {result.StandardError}");

        return result.StandardOutput;
    }
}
