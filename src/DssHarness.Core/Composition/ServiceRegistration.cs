using DssHarness.Core.Anchors;
using DssHarness.Core.Agents;
using DssHarness.Core.Application;
using DssHarness.Core.Application.Dispatch;
using DssHarness.Core.Application.Hosting;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Ci;
using DssHarness.Core.Commands;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.LineEndings;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Packages;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Secrets;
using DssHarness.Core.SetUps;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing;
using DssHarness.Core.Tools;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;
using Microsoft.Extensions.DependencyInjection;

namespace DssHarness.Core.Composition;

/// <summary>
/// The tool's own registrations: every dependency assembled in one place, so that no service constructs its own
/// collaborators and every one of them stays substitutable.
/// </summary>
/// <remarks>
/// The front end that begins a session supplies who it may ask; the registrations are the same
/// whatever front end it is, which is what makes a graphical one possible without a second composition root drifting
/// beside this one.
/// </remarks>
public static class ServiceRegistration
{
    /// <summary>
    /// The host of a front end that supplies the one thing the core cannot do for itself - ask for a superuser password
    /// at its own terminal - and nothing else: each operation it begins is given services of its own, built here from
    /// this tool's registrations, written through the console and stamped with that operation's id and its parent's.
    /// </summary>
    /// <param name="prompt">
    /// How a superuser password is asked, given the operation's output and options; <see langword="null"/> for nobody
    /// to ask (<see cref="NobodyToAsk"/>).
    /// </param>
    /// <returns>The host, one per process.</returns>
    /// <remarks>
    /// The one place a provider is built for an operation, so a front end - the command line among them - builds none of
    /// its own and needs no container to begin one.
    /// </remarks>
    public static DssHarnessHost Host(Func<IHarnessOutput, SessionOptions, ISuperuserPrompt>? prompt = null)
        => new((options, operation) => new ServiceCollection()
            .AddDssHarness(
                options,
                operation,
                prompt: prompt is null ? null : provider => prompt(provider.GetRequiredService<IHarnessOutput>(), options))
            .BuildServiceProvider());

    /// <summary>
    /// Registers every service of this tool for one operation, as the options of that operation ask for them.
    /// </summary>
    /// <param name="services">The collection to register them in.</param>
    /// <param name="options">What the operation is asked and how it runs.</param>
    /// <param name="operation">
    /// The operation's id, which the console output stamps every event with, beside its parent
    /// (<see cref="SessionOptions.Parent"/>); an output supplied stamps its own.
    /// </param>
    /// <param name="output">
    /// Where the operation writes; <see langword="null"/> for the console, which <see cref="Host"/> leaves it - a front
    /// end of its own supplies its own.
    /// </param>
    /// <param name="prompt">
    /// How a superuser password is asked of whoever is there; <see langword="null"/> for nobody to ask
    /// (<see cref="NobodyToAsk"/>), which refuses whatever a superuser must grant as a run with no credential always
    /// was. Reading a terminal without echoing what is typed is the one thing the core cannot do for itself, so the
    /// front end supplies it.
    /// </param>
    /// <returns>The collection, registered.</returns>
    public static IServiceCollection AddDssHarness(
        this IServiceCollection services,
        SessionOptions options,
        OperationId operation,
        Func<IServiceProvider, IHarnessOutput>? output = null,
        Func<IServiceProvider, ISuperuserPrompt>? prompt = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        var verbose = options.Verbose;
        var origin = options.Origin;

        services.AddSingleton(origin);

        // The only registrations that observe the operating system: which system this is, how it
        // expresses a file's permissions, how it publishes its process table, and how macOS's sandbox
        // and Windows' container stand on it. Everything registered after them depends on these
        // abstractions, never on the platform.
        services.AddSingleton<IHostPlatform, HostPlatform>();
        services.AddSingleton<IWindowsPlaces, WindowsPlaces>();
        services.AddSingleton(_ => FilePermissionsFactory.Create());
        services.AddSingleton(MacSandboxHost.ThisMachine);
        services.AddSingleton(WindowsContainerHost.ThisMachine);
        services.AddSingleton(provider => ProcessTableFactory.Create(
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IProcessRunner>(),
            provider.GetRequiredService<IHarnessOutput>()));

        services.AddSingleton<IProcessIdentity, ProcessIdentity>();

        // A host answering another machine writes its home as ~ in what it tells that machine; a command
        // typed here writes its own paths as they are. The machine is asked through the overload that survives one
        // this build does not support: the output is what says so, in the failure line the machine that asked reads,
        // and an output that could not be built would take the reason with it. A home whose links lead where cannot be told
        // is written as the machine names it, for the same reason (HomeShorthand.Of).
        services.AddSingleton(provider => origin.ServesAnotherMachine
            ? HomeShorthand.Of(provider.GetRequiredService<IHostPlatform>, provider.GetRequiredService<IFileSystem>())
            : HomeShorthand.None);
        var written = output ?? (provider => new ConsoleHarnessOutput(verbose, provider.GetRequiredService<HomeShorthand>(), operation, options.Parent));

        // Asked for its output logs, the operation's every line is kept as its console writes it, for the zip to hold.
        if (options.OutputLogs is not null)
        {
            services.AddSingleton(provider => new OutputCapture(verbose, provider.GetRequiredService<HomeShorthand>()));
            services.AddSingleton<IHarnessOutput>(provider => new CapturedHarnessOutput(written(provider), provider.GetRequiredService<OutputCapture>()));
        }
        else
        {
            services.AddSingleton<IHarnessOutput>(written);
        }

        // A wait a rename makes on a file another program holds is told to the running operation's teller, looked up as
        // each wait tells: the output itself reads the file system (its home shorthand), so the file system never asks
        // for the output.
        services.AddSingleton<IFileSystem>(provider => new Agents.Isolation.IsolatedFiles(new PhysicalFileSystem(
            provider.GetRequiredService<IFilePermissions>(),
            static told => Waits.Told(told))));
        services.AddSingleton<IProcessContext, ProcessContext>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();

        // One answer per command to which variables git reads a repository from, shared by every child
        // that runs git: the git client's and the forge's command line's.
        services.AddSingleton<GitLocalVariables>();

        // The git directories of each tree an isolated agent works over, as git named them before its launch: every later
        // git of this tool's own in that tree is given them; and what every process's launches seal and let their work write,
        // which says whether a pinned git directory is the work's - kept, with every place's lock, by the account's home as
        // the system keeps it, so every process of the account meets the same records and locks whatever its environment.
        services.AddSingleton(provider =>
        {
            var records = new GitWorkRecords(
                provider.GetRequiredService<IFileSystem>(),
                provider.GetRequiredService<IProcessIdentity>(),
                GitWorkRecords.FileIn(provider.GetRequiredService<IHostPlatform>(), UserState.Own),
                account: UserState.AccountIsolationDirectory(provider.GetRequiredService<IHostPlatform>()),
                clock: provider.GetService<TimeProvider>());

            // The command's name alone, which another process waiting for this one says of it: its values are the person's.
            if (Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(static word => !word.StartsWith('-')) is { Length: > 0 } command)
            {
                records.Works($"'dssharness {command}'");
            }

            return new GitDirectoryPins(records);
        });

        // The mirrors of the pinned trees, one set for the process, whichever client asks over them.
        services.AddSingleton(provider => new GitMirrors(provider.GetRequiredService<IFileSystem>(), provider.GetRequiredService<IWindowsPlaces>(), platform: provider.GetRequiredService<IHostPlatform>()));

        // Every git of the tool's runs the filters the configuration names where a repository's attributes name them, but
        // in a process an agent's tool started - which carries the agent's mark (AgentChildEnvironment.AgentMarker), as
        // every child of an agent's does - whose gits run none (GitOwnSettings.NoFilters): the attributes are a file of the
        // tree, which the agent writes, and choose what runs.
        services.AddSingleton<IGitClient>(provider => GitClientOf(provider, filtersRun: Environment.GetEnvironmentVariable(AgentChildEnvironment.AgentMarker) is null));
        services.AddSingleton<IRepositoryLocator, RepositoryLocator>();
        services.AddSingleton<IConfigStore, JsonConfigStore>();
        services.AddSingleton<IGitIgnoreManager, GitIgnoreManager>();
        services.AddSingleton<ManagedIgnoreCheck>();
        services.AddSingleton<IProjectDetector, ProjectDetector>();
        services.AddSingleton<IPathBudget, PathBudget>();
        services.AddSingleton<IPublishedToolVersions, NuGetPublishedToolVersions>();
        services.AddSingleton<SyncedCopyToolCheck>();

        // How a command this machine's host agent runs for another machine tells that machine something while it runs:
        // notes on its standard error, read by the machine that asked and relayed by nobody; and asks it something, which
        // that machine answers on the standard input it holds open.
        services.AddSingleton<HostNotes>();
        services.AddSingleton<HostAsks>();
        services.AddSingleton<IHarnessContextLoader, HarnessContextLoader>();
        services.AddSingleton<IWorktreeService, WorktreeService>();
        services.AddSingleton<IAnchorRegistryLocator, AnchorRegistryLocator>();
        services.AddSingleton<IAnchorRegistryLock>(provider => new NamedMutexAnchorRegistryLock(
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IAnchorRegistryService, AnchorRegistryService>();
        services.AddSingleton<IAnchorBalanceService, AnchorBalanceService>();
    services.AddSingleton<IAnchorArmsService, AnchorArmsService>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IRecordSections, MachineWideSections>();
        services.AddSingleton<OrchestrationStore>();
        services.AddSingleton<OrchestrationLog>();

        // The sessions and groups a killed tool left its contained children and its legs' work running in, recorded where
        // their steps are and ended by the next command over the orchestrator.
        services.AddSingleton<LeftSessions>();
        services.AddSingleton<EndedChildSessions>();
        services.AddSingleton<IDocumentFacts>(provider => provider.GetRequiredService<EndedChildSessions>());
        services.AddSingleton<ChildSessions>();
        services.AddSingleton<ClaudeTranscripts>();
        services.AddSingleton<IOrchestratorService, OrchestratorService>();
        services.AddSingleton<IAgentService, AgentService>();

        // The commands of a run: one unfinished run at a time (15b) and the session driver over it (15c). Each step is
        // given to the runner of its type, registered here as its slice lands; a step of a type none serves yet is
        // refused, saying so: a run that says what it cannot do, never one that passes a step over.
        services.AddSingleton<FlowSessions>();
        services.AddSingleton(_ => new FlowRunReached { LeavesLogs = options.OutputLogs is not null });
        services.AddSingleton<RunReadiness>();
        services.AddSingleton<CheckService>();
        services.AddSingleton<IFlowService, FlowService>();
        services.AddSingleton<FlowStepStates>();
        services.AddSingleton<IOrchestratorStateService, OrchestratorStateService>();
        services.AddSingleton<IOrchestratorItemService, OrchestratorItemService>();

        // A run command's output logs, where its front end asked for them: the zip is named in every document it answers with.
        services.AddSingleton(provider => new FlowOutputLogs(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IRepositoryLocator>(),
            provider.GetRequiredService<IGitClient>(),
            provider.GetRequiredService<OrchestrationStore>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IProcessContext>(),
            provider.GetRequiredService<IToolIdentityProvider>(),
            provider.GetRequiredService<FlowRunReached>(),
            provider.GetService<OutputCapture>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<GitDirectoryPins>()));
        services.AddSingleton<IEndWrites>(provider => provider.GetRequiredService<FlowOutputLogs>());

        if (options.OutputLogs is not null)
        {
            services.AddSingleton<IDocumentFacts>(provider => provider.GetRequiredService<FlowOutputLogs>());
        }

        services.AddSingleton<PlanValidator>();
        services.AddSingleton<PlanSubmodules>();
        services.AddSingleton<IFollowSubmodulesService, FollowSubmodulesService>();
        services.AddSingleton<AgentTreeRooms>();
        services.AddSingleton<CreateAgentRunner>();
        services.AddSingleton<FlowLegTools>();
        services.AddSingleton<FlowIssues>();
        services.AddSingleton<ReasonStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, OrientRunner>();
        services.AddSingleton<IFlowStepTypeRunner, GraphifyCodebaseRunner>();
        services.AddSingleton<IFlowStepTypeRunner, PlanCheckRunner>();
        services.AddSingleton<IFlowStepTypeRunner>(provider => provider.GetRequiredService<CreateAgentRunner>());
        services.AddSingleton<IFlowStepTypeRunner>(provider => provider.GetRequiredService<ReasonStepRunner>());
        services.AddSingleton<IBuildOutputsReader, BuildOutputsReader>();
        services.AddSingleton<BuildOutputsFill>();
        services.AddSingleton<IFlowStepTypeRunner, BuildStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, TestStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, RunStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, SweepStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, ShardFormStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, AnchorBalanceStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, AnchorCitationsStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, ClassClosureStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, RouteFindingsStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, ReviewDeltaStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, CiReadStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, CiWaitStepRunner>();
        services.AddSingleton<FoldLedger>();
        services.AddSingleton<ItemChanges>();
        services.AddSingleton<FlowSliceLook>();
        services.AddSingleton<FlowNoteSender>();
        services.AddSingleton<IItemAffected, ItemAffected>();
        services.AddSingleton<Testing.Affected.ICheckoutAffected, Testing.Affected.CheckoutAffected>();
        services.AddSingleton<OwnTakeOut>();
        services.AddSingleton<RerunTree>();
        services.AddSingleton<RedProof>();
        services.AddSingleton<FlowGraphSyncs>();
        services.AddSingleton<IFlowStepTypeRunner, FoldStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, DeleteAgentStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, RefreshStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, RebaseStepRunner>();
        services.AddSingleton<IGitPublisher, GitPublisher>();
        services.AddSingleton<SshHostNames>();
        services.AddSingleton<IFlowStepTypeRunner, CommitStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, PushStepRunner>();
        services.AddSingleton<IFlowStepTypeRunner, PullRequestStepRunner>();
        services.AddSingleton<IFlowStepRunner, FlowStepRunners>();

        // The codebase graph: every reader of its contract the core holds, found by the one scan, so a new language's reader
        // is registered by being written; the registry built from them refuses two that would claim one file by order. A
        // language's resolver, which binds it by its own toolchain, is added in the one list of them (CodeGraphResolvers'
        // Registered) and built here from it.
        services.AddSingleton(_ => new Codebase.CodeGraphExtractors(CoreImplementations<Codebase.ICodeGraphExtractor>.Made()));
        services.AddSingleton(provider => Codebase.CodeGraphResolvers.OfThisBuild(provider.GetRequiredService<IProcessRunner>(), provider.GetRequiredService<IFileSystem>(), provider.GetRequiredService<OrchestrationStore>(), provider.GetRequiredService<IHostPlatform>().Current, provider.GetRequiredService<Codebase.CodeGraphHeavyWork>()));
        services.AddSingleton(provider => new Codebase.CodeGraphHeavyWork(
            (tree, asked, token) => provider.GetRequiredService<CommandSlots>().TakeAsync(RunId.New().Value, "graph", asked.Unit, tree, tree, asked.Waits, asked.Why, line => provider.GetRequiredService<IHarnessOutput>().Info("graph", line), token),
            line => provider.GetRequiredService<IHarnessOutput>().Info("graph", line)));
        services.AddSingleton<Orchestration.AgentsWork>();
        services.AddSingleton<Codebase.GraphToolchains>();
        services.AddSingleton<Codebase.ICodebaseGraphService, Codebase.CodebaseGraphService>();

        // The one way an agent's step is worked, whatever the client is: each client built in is registered here as its
        // slice lands - claude-code, then claude-api over the one connection the API clients share - and a test registers
        // its fake the same way. The lanes a run's requests go through are one registry for the whole process, one per
        // provider and key, paced by the clock.
        services.AddSingleton<ClientGates>(provider => new ClientGates(
            provider.GetRequiredService<TimeProvider>(),
            (wait, token) => Task.Delay(wait, provider.GetRequiredService<TimeProvider>(), token)));
        services.AddSingleton<IAgentClient>(provider => new Agents.ClaudeCode.ClaudeCodeClient(
            provider.GetRequiredService<IProcessRunner>(),
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<ChildSessions>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Agents.Runtime.AgentToolHost>()));
        services.AddSingleton(provider => new Agents.Http.ApiConnection(provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IAgentClient>(provider => new Agents.ClaudeApi.ClaudeApiClient(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<Agents.Runtime.AgentToolHost>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Agents.Http.ApiConnection>()));
        services.AddSingleton<IAgentClient>(provider => new Agents.ZaiApi.ZaiApiClient(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<Agents.Runtime.AgentToolHost>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Agents.Http.ApiConnection>()));
        services.AddSingleton<IAgentRunner, AgentRunner>();

        // The operating system's isolation of the agents' work: this machine's mechanism, proved once per process by its
        // probe, and the owner that builds each launch's profiles from its ground and decides by agentPolicy.isolation.
        services.AddSingleton<IIsolationPlatform>(provider => new IsolationPlatform(
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IProcessRunner>(),
            mac: provider.GetRequiredService<MacSandboxHost>(),
            windows: provider.GetRequiredService<WindowsContainerHost>(),
            told: static told => Waits.Told(told),
            clock: provider.GetRequiredService<TimeProvider>(),
            output: provider.GetRequiredService<IHarnessOutput>(),
            isExecutable: provider.GetRequiredService<IFilePermissions>().IsExecutable));
        services.AddSingleton(provider => new Agents.Isolation.KeptSignIns(provider.GetRequiredService<IFileSystem>(), provider.GetRequiredService<IHostPlatform>()));
        services.AddSingleton<Agents.Isolation.IAgentIsolation>(provider => new Agents.Isolation.AgentIsolation(
            provider.GetRequiredService<IIsolationPlatform>(),
            provider.GetRequiredService<Git.IGitClient>(),
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IWindowsPlaces>(),
            pins: provider.GetRequiredService<GitDirectoryPins>(),
            hidden: new Agents.Isolation.HiddenGroundReader(
                provider.GetRequiredService<IFileSystem>(),
                provider.GetRequiredService<IHostPlatform>(),
                provider.GetRequiredService<DssHarness.Core.Secrets.AgentKeyStore>(),
                windowsUser: new Agents.Isolation.WindowsUserPlaces(
                    provider.GetRequiredService<IFileSystem>(),
                    provider.GetRequiredService<IHostPlatform>(),
                    provider.GetRequiredService<IWindowsHost>(),
                    provider.GetRequiredService<Agents.Isolation.KeptSignIns>()),
                signIns: provider.GetRequiredService<Agents.Isolation.KeptSignIns>(),
                logins: new Agents.Isolation.KeptLogins(
                    provider.GetRequiredService<IFileSystem>(),
                    provider.GetRequiredService<IHostPlatform>(),
                    () => Agents.Isolation.KeptLogins.PathFor(provider.GetRequiredService<IHostPlatform>(), provider.GetRequiredService<IHarnessOutput>()))),
            clock: provider.GetRequiredService<TimeProvider>(),
            dotnet: new DotnetFirstCommand(
                provider.GetRequiredService<IProcessRunner>(),
                provider.GetRequiredService<IFileSystem>(),
                provider.GetRequiredService<IHostPlatform>())));

        // The one rule a command tells it runs under an agent by - the agent's mark, or a process of this tool's above it
        // in the process tree - which run-side-task refuses itself by and the fetch of a remote workflow reads the cache
        // alone by.
        services.AddSingleton(provider => new AgentAncestry(
            provider.GetRequiredService<IProcessTable>(),
            provider.GetRequiredService<IProcessIdentity>(),
            provider.GetRequiredService<IOwnProgram>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IFileSystem>()));

        // A side-task: an agent outside every workflow, a conversation between a person and one agent over the main tree,
        // through the same runner every step is worked by. Its chat is the person's, on this machine, so no host serves
        // its verbs (HostAgentProtocol.NotForwardable).
        services.AddSingleton<Agents.SideTasks.ISideTaskService>(provider => new Agents.SideTasks.SideTaskService(
            provider.GetRequiredService<IHarnessContextLoader>(),
            provider.GetRequiredService<IAgentRunner>(),
            provider.GetRequiredService<IEnumerable<IAgentClient>>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IProcessIdentity>(),
            provider.GetRequiredService<OrchestrationStore>(),
            provider.GetRequiredService<DssHarness.Core.Secrets.AgentKeyStore>(),
            provider.GetRequiredService<Web.Search.WebSearchKeys>(),
            provider.GetRequiredService<DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService>(),
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<Git.IGitClient>(),
            provider.GetRequiredService<AgentAncestry>(),
            provider.GetRequiredService<Agents.Isolation.IAgentIsolation>(),
            provider.GetRequiredService<Codebase.ICodebaseGraphService>(),
            provider.GetRequiredService<FlowLegTools>(),
            provider.GetRequiredService<ChildSessions>(),
            provider.GetRequiredService<TimeProvider>()));

        // The harness's own tools, built for the API clients to give their agents and served to Claude Code's through the
        // engine's tool server: the one fetch of the process, the system's own lookup of a name, and the host a runtime is
        // opened from for each run.
        services.AddSingleton<Web.IWebNames, Web.SystemWebNames>();
        services.AddSingleton(provider => new Web.HarnessFetch(provider.GetRequiredService<IToolIdentityProvider>(), provider.GetRequiredService<Web.IWebNames>()));

        // The harness's web search: every kind of source the core holds, found by the one scan, so a new kind is registered
        // by being written, and the registry built from them refuses two of one name; and the indexes of the sites a
        // sitemap source searches, each filled in the background through the harness's fetch at the site's pace.
        services.AddSingleton(_ => new Web.Search.WebSearchKinds(CoreImplementations<Web.Search.IWebSearchKind>.Made()));
        services.AddSingleton(provider =>
        {
            var clock = provider.GetRequiredService<TimeProvider>();
            return new Web.Index.SitemapFill(provider.GetRequiredService<IFileSystem>(), provider.GetRequiredService<Web.HarnessFetch>(), clock, (wait, cancellationToken) => Task.Delay(wait, clock, cancellationToken));
        });
        services.AddSingleton<Web.Index.WebIndexes>();

        // Every query an agent's web_search makes, through the harness's own search: each source's pace held on the
        // machine by one record beside admission's, and each source's key read from the slot or the machine's gh login.
        services.AddSingleton(provider =>
        {
            var clock = provider.GetRequiredService<TimeProvider>();
            var platform = provider.GetRequiredService<IHostPlatform>();
            return new Web.Search.WebSearchPace(provider.GetRequiredService<IFileSystem>(), () => Web.Search.WebSearchPace.PathFor(platform, provider.GetRequiredService<IHarnessOutput>()), clock, (wait, cancellationToken) => Task.Delay(wait, clock, cancellationToken), provider.GetRequiredService<IProcessIdentity>());
        });
        services.AddSingleton<Web.Search.HarnessWebSearch>();
        services.AddSingleton<Web.Search.WebSearchKeys>();
        // The agent's tools ask git through a client that runs no filter the configuration names (GitOwnSettings.NoFilters):
        // the attributes that choose one are a file of the tree, which the agent writes, and its tools' gits run outside
        // every isolation.
        services.AddSingleton(provider => new Agents.Runtime.AgentToolHost(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHostPlatform>(),
            GitClientOf(provider, filtersRun: false),
            provider.GetRequiredService<PhaseRunner>(),
            provider.GetRequiredService<ChildSessions>(),
            provider.GetRequiredService<Web.HarnessFetch>(),
            provider.GetRequiredService<IToolIdentityProvider>(),
            provider.GetRequiredService<TimeProvider>(),
            search: provider.GetRequiredService<Web.Search.HarnessWebSearch>()));
        services.AddSingleton<IWorkflowValidationService, WorkflowValidationService>();
        services.AddSingleton<IWorkflowExportService, WorkflowExportService>();
        services.AddSingleton<IWorkflowCacheService, WorkflowCacheService>();

        // The hash cache of remote workflows, in this user's own directory for this tool - named the first time the cache
        // is used, so a process with no home of its own still checks and runs every workflow that names nothing remote -
        // and the one fetcher that fills it, read by the workflow check, the runs and the export alike.
        services.AddSingleton(provider => new WorkflowCache(provider.GetRequiredService<IFileSystem>(), WorkflowCache.DefaultDirectory));
        services.AddSingleton(provider => new WorkflowRemoteFetcher(
            provider.GetRequiredService<IGitClient>(),
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<WorkflowCache>(),
            provider.GetRequiredService<AgentAncestry>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<TimeProvider>()));

        services.AddSingleton<IToolIdentityProvider, EntryAssemblyToolIdentityProvider>();
        services.AddSingleton<IRunningPackage>(provider => new RunningPackageReader(provider.GetRequiredService<IFileSystem>(), provider.GetRequiredService<IToolIdentityProvider>()));
        services.AddSingleton(provider => new OwnBuildUses(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IProcessIdentity>(),
            () => UserState.File(UserState.MachineFileName(OwnBuildUses.FileName, provider.GetRequiredService<IHostPlatform>().MachineId.Id)),
            directory => FlowSessions.GoesOn(provider.GetRequiredService<OrchestrationStore>(), provider.GetRequiredService<IFileSystem>(), directory)));
        services.AddSingleton<IHostCommandRunner, HostCommandRunner>();
        services.AddSingleton<EmulatorProbe>();
        services.AddSingleton<IHostAgentLastResort>(provider => new HostAgentLastResort(provider.GetRequiredService<IProcessTable>(), provider.GetRequiredService<IHostPlatform>()));
        services.AddSingleton<IOwnProgram, OwnProgram>();
        services.AddSingleton<IDotnetCopies, DotnetCopies>();
        services.AddSingleton(provider => new ToolUpdateService(
            provider.GetRequiredService<IProcessTable>(),
            provider.GetRequiredService<IProcessRunner>(),
            provider.GetRequiredService<IPublishedToolVersions>(),
            provider.GetRequiredService<IToolIdentityProvider>(),
            provider.GetRequiredService<IProcessIdentity>(),
            provider.GetRequiredService<IOwnProgram>(),
            provider.GetRequiredService<IDotnetCopies>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<HoldAwakeStore>()));

        // A held run's journal, the keeper that serves it apart from its connection, the boot that tells a host
        // restarted under it from one whose keeper alone was stopped, and the room a run's build is in.
        services.AddSingleton(provider => new HostRunJournal(provider.GetRequiredService<IFileSystem>(), HostRunJournal.DefaultRoot));
        services.AddSingleton<IMachineBoot, MachineBoot>();
        services.AddSingleton<HostPlaces>();
        services.AddSingleton<HostHeldRuns>();
        services.AddSingleton<HostAgentService>();

        // Reaching a host: its own directory under .harness-config says where it is, a name is
        // resolved with a retry before ssh is started, and where each program is on it is measured
        // per connection rather than assumed from a login shell's PATH.
        services.AddSingleton<IHostSecretsStore, HostSecretsStore>();
        services.AddSingleton<DssHarness.Core.Secrets.AgentKeyStore>();
        services.AddSingleton<DssHarness.Core.Agents.IAgentProviders, DssHarness.Core.Agents.AgentProvidersService>();
        services.AddSingleton<DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService>();
        services.AddSingleton<INameLookup, DnsNameLookup>();
        services.AddSingleton<IHostAddressResolver>(provider => new HostAddressResolver(
            provider.GetRequiredService<INameLookup>(),
            TimeProvider.System,
            HostAddressResolver.DefaultRetryDelay));
        services.AddSingleton(provider => new HoldAwakeStore(provider.GetRequiredService<IFileSystem>(), HoldAwakeStore.DefaultPath));
        services.AddSingleton<IDetachedProcessLauncher, DetachedProcessLauncher>();
        services.AddSingleton<HoldAwakeRegistry>();
        services.AddSingleton<SyncedCopyRefusals>();
        services.AddSingleton<IWslDiskImages, WslDiskImages>();
        services.AddSingleton<CommandEnd>();
        services.AddSingleton(provider => new HoldAwakeService(
            provider.GetRequiredService<HoldAwakeStore>(),
            provider.GetRequiredService<KeepAwake>(),
            TimeProvider.System,
            HoldAwakeService.PollInterval));
        services.AddSingleton(provider => new SshWakeWindow(
            provider.GetRequiredService<INameLookup>(),
            TimeProvider.System,
            SshWakeWindow.DefaultPollDelay,
            provider.GetRequiredService<IHarnessOutput>()));
        services.AddSingleton<LocalProgramResolver>();
        services.AddSingleton<ProgramFloors>();
        services.AddSingleton<IHostProgramResolver, HostProgramResolver>();
        services.AddSingleton<IHostConnector, HostConnector>();

        services.AddSingleton<IHostInspector, HostInspector>();

        // The front end's own way of asking for a password, where it has one: whether anybody is there to
        // ask is the front end's fact, measured by its implementation; this only carries the refusal to ask. A front
        // end that supplies none runs with nobody to ask, refused as a run with no credential always was.
        services.AddSingleton<ISuperuserPrompt>(prompt ?? (_ => new NobodyToAsk()));

        services.AddSingleton<IToolProvisionService, ToolProvisionService>();
        services.AddSingleton<IPackageLook, PackageLook>();
        services.AddSingleton<IRepositoryTrees, RepositoryTrees>();
        services.AddSingleton(provider => new LegMachines(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHarnessOutput>(),
            () => LegMachines.PathFor(MachineDispatchQueue.PathFor(provider.GetRequiredService<IHostPlatform>(), provider.GetRequiredService<IHarnessOutput>()))));
        services.AddSingleton<LegsService>();
        services.AddSingleton<HostExecService>();
        services.AddSingleton<IBuildLegs, BuildLegs>();
        services.AddSingleton<AffectedByLeg>();
        services.AddSingleton<ITestLegs, TestLegs>();
        services.AddSingleton<IRunnerLegs, RunnerLegs>();
        services.AddSingleton<IMutationLegs, MutationLegs>();
        services.AddSingleton<IAffectedProofLegs, AffectedProofLegs>();
        services.AddSingleton<IShowLegs, ShowLegs>();

        // Leg machinery. Shared by build, test, run and check-mutations, so the isolation rules cannot hold for one
        // command and not another.
        services.AddSingleton<PhaseRunner>();
        services.AddSingleton<LegExecutor>();
        // The holds on hosts' copies kept in this machine's own record of them, whichever tree asks: a separate clone of the
        // repository is its own main checkout, and names the copy the main checkout syncs into. The holds on the places of the
        // copies hosts keep here, in the record of the system whose files each lies on.
        services.AddSingleton(provider => new RunLock(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<IProcessIdentity>(),
            () => provider.GetRequiredService<TreeMachines>().HostCopyHolds(provider.GetRequiredService<IHarnessOutput>()),
            tree => provider.GetRequiredService<TreeMachines>().PlaceOf(tree, provider.GetRequiredService<IHarnessOutput>()),
            tree => provider.GetRequiredService<TreeMachines>().Led(tree))
        {
            Asks = (place, token) => provider.GetRequiredService<TreeMachines>().AskedAsync(place, token),
        });
        services.AddSingleton<LogOwnership>();
        services.AddSingleton<InputFingerprint>();
        services.AddSingleton<ProcessSampler>();
        services.AddSingleton<RemoteLegRunner>();
        services.AddSingleton<KeepAwake>();

        // Heavy legs are admitted onto a machine across every command this user runs there, so their slots are kept
        // among this user's own state rather than in any one tree.
        services.AddSingleton<IMemoryGauge, MemoryGauge>();

        // What the machine declares of itself - the heavy legs it holds among it - read beside those records, whichever
        // tree a command runs in: every tree's config.json is the copy of its last commit.
        services.AddSingleton(provider => new MachineSettingsFile(
            provider.GetRequiredService<IFileSystem>(),
            () => MachineSettingsFile.PathFor(provider.GetRequiredService<IHostPlatform>(), provider.GetRequiredService<IHarnessOutput>())));
        services.AddSingleton(provider => new MachineDispatchQueue(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<IProcessIdentity>(),
            () => MachineDispatchQueue.PathFor(provider.GetRequiredService<IHostPlatform>(), provider.GetRequiredService<IHarnessOutput>()),
            () => provider.GetRequiredService<MachineSettingsFile>().Read().Admission?.HeavyLegs,
            provider.GetRequiredService<IHostPlatform>().PathComparer(),
            machineProcesses: () => provider.GetRequiredService<MachineSettingsFile>().Read().Admission?.Processes));
        services.AddSingleton<TreeAdmission>();
        services.AddSingleton(provider => CommandSlots.Of(
            provider.GetRequiredService<LegAdmission>(),
            provider.GetRequiredService<TreeAdmission>(),
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHostPlatform>()));
        services.AddSingleton<IShowQueue, ShowQueue>();
        services.AddSingleton(provider => new TreeHolders(
            provider.GetRequiredService<RunLock>(),
            provider.GetRequiredService<MachineDispatchQueue>(),
            provider.GetRequiredService<IProcessIdentity>()));
        services.AddSingleton(provider => new LegAdmission(
            provider.GetRequiredService<MachineDispatchQueue>(),
            provider.GetRequiredService<IMemoryGauge>()));
        services.AddSingleton<IWslPageCache, WslPageCache>();
        services.AddSingleton<RunStops>();
        services.AddSingleton<RunStopService>();
        services.AddSingleton(provider => new RunStates(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<LogOwnership>(),
            provider.GetRequiredService<IProcessIdentity>(),
            TimeProvider.System));
        services.AddSingleton<HostRunStates>();
        services.AddSingleton(provider => new LeftOnHosts(
            provider.GetRequiredService<HostRunStates>(),
            provider.GetRequiredService<ISyncTransportFactory>(),
            provider.GetRequiredService<ISyncService>(),
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHarnessOutput>(),
            TimeProvider.System));
        services.AddSingleton<RunStateService>();
        services.AddSingleton<Codebase.CodebaseGraphQueryService>();
        services.AddSingleton<Codebase.CodebaseGraphServer>();
        services.AddSingleton<LegRunService>();
        services.AddSingleton<CleanService>();
        services.AddSingleton(provider => new MachineRepositories(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<TimeProvider>(),
            () => MachineRepositories.PathFor(provider.GetRequiredService<IHostPlatform>(), provider.GetRequiredService<IHarnessOutput>())));
        services.AddSingleton<RunRecordsSpace>();
        services.AddSingleton<BuildsSpace>();
        services.AddSingleton<KeptCopiesSpace>();
        services.AddSingleton<SyncedCopiesSpace>();
        services.AddSingleton<RepositoryLoss>();
        services.AddSingleton<CheckoutsSpace>();
        services.AddSingleton<WorktreesSpace>();
        services.AddSingleton<OrchestratorsSpace>();
        services.AddSingleton<BuildOutputsSpace>();
        services.AddSingleton<SharedSpace>();
        services.AddSingleton<SpaceMachines>();
        services.AddSingleton<UnusedVariants>();
        services.AddSingleton<RunLeftovers>();
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<FreeDiskService>(
            provider,
            (Func<string>)(() => FreeDiskService.ListingsFor(provider.GetRequiredService<IHostPlatform>()))));
        services.AddSingleton<IFreeDiskService>(provider => provider.GetRequiredService<FreeDiskService>());
        services.AddSingleton(provider => new FreeDiskTools(
            provider.GetRequiredService<FreeDiskService>(),
            provider.GetRequiredService<AgentAncestry>(),
            Environment.GetEnvironmentVariable));
        services.AddSingleton(provider => new FreeDiskCommand(
            provider.GetRequiredService<FreeDiskService>(),
            provider.GetRequiredService<MachineRepositories>(),
            provider.GetRequiredService<SpaceMachines>(),
            provider.GetRequiredService<UnusedVariants>(),
            provider.GetRequiredService<AgentAncestry>(),
            provider.GetRequiredService<CommandOrigin>(),
            provider.GetRequiredService<IHarnessOutput>(),
            Environment.GetEnvironmentVariable));

        services.AddSingleton<BuildDirectoryGuard>();
        services.AddSingleton<CMakeToolchainReader>();
        services.AddSingleton<CompilerVersionProbe>();
        services.AddSingleton<DeveloperEnvironmentProbe>();
        services.AddSingleton<DeveloperEnvironmentProvider>();
        services.AddSingleton<NinjaDependencyCheck>();
        services.AddSingleton<NinjaDeadOutputCheck>();
        services.AddSingleton<CMakeGlobCheck>();
        services.AddSingleton<IBuildService, BuildService>();

        // Sync. The local transport is registered as the interface because it is also what a host
        // runs on its own side, where `sync-serve` resolves exactly this one.
        services.AddSingleton<IManifestBuilder, ManifestBuilder>();

        // What keeps a mutation worker's copy from being removed from under the sweep mutating it, wherever the workers
        // kept in a tree are removed with it: here, or on the host serving a removal.
        services.AddSingleton(provider => MutationWorkers.CopyClaims(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<IProcessIdentity>()));
        services.AddSingleton<LocalSyncTransport>();
        services.AddSingleton<ISyncTransport>(provider => provider.GetRequiredService<LocalSyncTransport>());
        services.AddSingleton<SyncServeHandler>();
        services.AddSingleton<ISyncTransportFactory, SyncTransportFactory>();
        // Which machine a tree lies on, by what tells it from every other: from a WSL distribution, the Windows machine it
        // runs on is asked through WSL's interop, once.
        services.AddSingleton<IWindowsHost, WindowsHost>();
        services.AddSingleton<IWslHost, WslHost>();
        services.AddSingleton<TreeMachines>();
        services.AddSingleton(provider => new HostCopyRecord(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHostPlatform>().PathComparison,
            provider.GetRequiredService<TreeMachines>().ByItsLetter));
        services.AddSingleton<HostVariantRecord>();
        services.AddSingleton<ISyncService, SyncService>();
        services.AddSingleton<IHostCopyRemover, HostCopyRemover>();
        services.AddSingleton<IHostCopyLister, HostCopyLister>();

        // Predefined runners and their action files.
        services.AddSingleton<IActionFileParser, ActionFileParser>();
        services.AddSingleton<ActionToolPolicy>();
        services.AddSingleton<ActionValuesReader>();
        services.AddSingleton<ExpectedExceptionMatcher>();
        services.AddSingleton<RunCheckGate>();
        services.AddSingleton<RunSegments>();
        services.AddSingleton<IPredefinedActionRunner, PredefinedActionRunner>();
        services.AddSingleton<IRunnerRunService, RunnerRunService>();
        services.AddSingleton<ITestService, TestService>();

        // Mutation testing: a sweep of each leg's arms, in worker copies of its own, through the leg machinery above. A
        // self-test's fixture is kept among this user's own data, as the slots are, whichever tree the command is typed in.
        services.AddSingleton(provider => new MutationFixtureStore(provider.GetRequiredService<IFileSystem>(), MutationFixtureStore.DefaultDirectory));
        services.AddSingleton<MutationService>();
        services.AddSingleton<ArmListingReader>();

        // The proof of affected tests: each arm of the registry made in each leg's own copy, asked of as a work item's
        // changes are, and run selected and whole, through the same leg machinery.
        services.AddSingleton<AffectedProof>();

        // Guards that became commands.
        services.AddSingleton<IRootLitterService, RootLitterService>();
        services.AddSingleton(provider => new SetUpHolds(
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<IProcessIdentity>(),
            provider.GetRequiredService<IHostPlatform>(),
            () => SetUpHolds.PathFor(provider.GetRequiredService<IHostPlatform>(), provider.GetRequiredService<IHarnessOutput>())));
        services.AddSingleton<ISetUpService, SetUpService>();
        services.AddSingleton<LegSetUps>();
        services.AddSingleton<IAnchorCitationService, AnchorCitationService>();
        services.AddSingleton<ILineEndingService, LineEndingService>();
        services.AddSingleton<GhProcess>();
        services.AddSingleton<ICiJobSource, GhCiJobSource>();
        services.AddSingleton<ICiLegsService, CiLegsService>();
        services.AddSingleton<ICiChecksService, CiChecksService>();
        services.AddSingleton<CiFailuresService>();

        services.AddSingleton<VerifyGitService>();
        services.AddSingleton<ShippedCopiesUpdate>();
        services.AddSingleton<InitService>();

        return services;
    }

    /// <summary>
    /// A git client over what <paramref name="provider"/> registers - its process runner, its output, its pins and the
    /// process's one set of mirrors among them - that runs the filters the configuration names where
    /// <paramref name="filtersRun"/> says so.
    /// </summary>
    private static GitClient GitClientOf(IServiceProvider provider, bool filtersRun)
        => new(
            provider.GetRequiredService<IProcessRunner>(),
            provider.GetRequiredService<IHarnessOutput>(),
            provider.GetRequiredService<IWindowsPlaces>(),
            provider.GetRequiredService<IFilePermissions>(),
            provider.GetRequiredService<GitLocalVariables>(),
            provider.GetRequiredService<IFileSystem>(),
            provider.GetRequiredService<IHostPlatform>(),
            provider.GetRequiredService<GitDirectoryPins>(),
            provider.GetRequiredService<GitMirrors>(),
            filtersRun);
}
