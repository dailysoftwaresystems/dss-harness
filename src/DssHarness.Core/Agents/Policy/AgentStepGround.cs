using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The policy's ground of one reason step, built as the engine hands the step its agent to run: where the agent works
/// and what it may write, the places no action of any agent reaches, and every restriction that applies to it - the
/// configuration's, its definition's and its step's, all applied together. The one builder of a step's own ground,
/// beside the policy that decides by one.
/// </summary>
public static class AgentStepGround
{
    /// <summary>
    /// The ground of a reason step working in <paramref name="workspace"/>: its agent's worktree, where it starts and which
    /// it writes below, unless its definition says <c>writes: false</c> or the run only reads, its work directory always.
    /// An agent that only reads (<see cref="AgentWorkspace.OnlyReads"/>) writes its tree whatever its definition says - the
    /// tree is its own scratch, the main checkout's HEAD as its step started, where it builds and tests, and nothing of it is
    /// ever folded - and reads the main checkout besides, whose run records and logs it is pointed at - of which one whose step
    /// names the <c>commit</c> it works at reads the run's records and the legs' logs alone: it holds nothing of the main tree
    /// (<see cref="FlowClaims.Of"/>), whose files a fold moves under it; one whose record an
    /// older tool wrote with no tree reads the main checkout alone. Every agent reads the run's inputs
    /// (<see cref="OrchestratorLayout.InputsDirectoryOf"/>), the copies of the files the run's own file inputs named as it
    /// started, which its steps read for those inputs, wherever its own tree was cut from - and what the run's agents
    /// downloaded (<see cref="RunDownloads"/>), which the tool alone writes. The tool's own state under each
    /// tree it touches - its worktree, and always the main checkout, whose run records and other worktrees a write reaches
    /// from the worktree - git's own files beneath both, and every credential slot of both
    /// (<see cref="HarnessLayout.SecretSlotDirectoriesUnder"/>), every Claude Code directory and every place the
    /// user keeps credentials in, no action of the agent's reaches.
    /// </summary>
    /// <param name="config">The configuration, whose <c>agentPolicy</c> restricts and whose state paths are guarded.</param>
    /// <param name="definition">The agent definition the step works by, where there is one; null where it names none.</param>
    /// <param name="step">The step, whose <c>restrictions</c> add and whose <c>writes</c> narrow.</param>
    /// <param name="workspace">Where the run works, as the step's agent answers it.</param>
    /// <param name="webSearchGiven">Whether the run is given a web search, which without it the agent has not.</param>
    /// <param name="hidden">Every Claude Code directory and every place the user keeps credentials in on this machine, read once for the launch (<see cref="ReasonLaunch.HiddenAsync"/>).</param>
    /// <param name="readsOnly">
    /// Whether the run only reads whatever its definition gives it - the run's advisor, which works where the asking step
    /// works and writes nothing there, and its reporter: its own work directory is all it writes.
    /// </param>
    /// <param name="handed">
    /// Where the step's agent is handed what it reads - its skills, its continuation record's copies
    /// (<see cref="OrchestratorLayout.HandedDirectory"/>) - a root it reads and never writes; null where it is handed none.
    /// </param>
    /// <param name="earlierVisits">
    /// Where the earlier visits of the work the step goes on with are kept as the run goes, which its continuation record
    /// names (<see cref="AgentContinuedVisits"/>) - in the first visit's own <c>handed/</c>, a root it reads and never
    /// writes; null where its work has none.
    /// </param>
    public static AgentPolicyGround Of(
        HarnessConfig config,
        AgentDefinition? definition,
        WorkflowStep step,
        AgentWorkspace workspace,
        bool webSearchGiven,
        Isolation.HiddenGround hidden,
        bool readsOnly = false,
        string? handed = null,
        string? earlierVisits = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(hidden);

        var policy = config.AgentPolicy ?? new AgentPolicyConfig();

        // Every tree the agent touches: its worktree where it has one, and always the main checkout it was made from, whose
        // state - the run's records among it - and whose git's own files a file tool's write reaches from the worktree.
        IReadOnlyList<string> trees = workspace.Worktree is { Length: > 0 } worktree ? Distinct([worktree, workspace.MainCheckout]) : [workspace.MainCheckout];

        // The capabilities its definition names - all four where it names none - less the web where this run is given
        // none: without it every web request is refused, and no client offers the agent another way.
        var may = definition?.May ?? AgentDefinition.AllCapabilities;
        var capabilities = may
            .Where(one => one != "web" || webSearchGiven)
            .Select(one => one switch
            {
                "read" => AgentCapability.Read,
                "write" => AgentCapability.Write,
                "run" => AgentCapability.Run,
                "web" => AgentCapability.Web,
                _ => (AgentCapability?)null,
            })
            .OfType<AgentCapability>()
            .ToList();

        var restrictions = policy.Restrictions.Select(one => new AgentRestriction(one, AgentPolicySource.Config))
            .Concat((definition?.AddedRules ?? []).Select(one => new AgentRestriction(one, AgentPolicySource.Agent)))
            .Concat(step.Restrictions.Select(one => new AgentRestriction(one, AgentPolicySource.Agent)))
            .ToList();

        // An agent that only reads reads the main checkout beside its own tree - the run's records and logs are there - and
        // so does a run with no tree; one whose work is folded works in its worktree alone, its view of the main tree coming
        // by the engine.
        var reads = new List<string> { workspace.WorkingDirectory, workspace.WorkDirectory };

        // One whose step names its commit holds nothing of the main tree, whose files a fold writes beside it: of the main
        // checkout it reads what the run and its legs recorded, and no file of the repository's - the advisor given no copy
        // of that commit, for none could be made, among them.
        var committed = (workspace.Worktree is null || workspace.OnlyReads) && step.Commit is not null;

        if (committed)
        {
            reads.Add(workspace.RunDirectory);
            reads.Add(new HarnessLayout(workspace.MainCheckout, workspace.MainCheckout).RunsDirectory);
        }
        else if (workspace.Worktree is null || workspace.OnlyReads)
        {
            reads.Add(workspace.MainCheckout);
        }

        if (handed is not null)
        {
            reads.Add(handed);
        }

        if (earlierVisits is not null)
        {
            reads.Add(earlierVisits);
        }

        // The files the run's own file inputs named, copied as the run started: every agent of the run reads them, one whose
        // work is folded as well as one that only reads, whichever commit its tree was cut from - a root it reads and never
        // writes, in the run's directory beside what it is handed.
        reads.Add(OrchestratorLayout.InputsDirectoryOf(workspace.RunDirectory));

        // What the run's agents downloaded, kept in the main checkout, where it outlives the worktree of the one that asked:
        // that run's directory alone, a root each of them reads and none writes.
        if (workspace is { Downloads: { } downloads, DownloadsUnread: false })
        {
            reads.Add(downloads.Directory);
        }

        // A worktree is written only where the agent writes: a definition's `writes: false`, and a run that only reads,
        // leave it to be read, and the work directory is all the agent writes. The tree of an agent that only reads is its
        // own scratch, written whatever its definition says, since nothing of it is ever folded: only a run that only reads
        // whatever its definition gives it - the advisor in that tree - leaves it to be read.
        var writable = workspace.Worktree is { Length: > 0 } && (definition?.Writes != false || workspace.OnlyReads) && !readsOnly
            ? Distinct([workspace.Worktree, workspace.WorkDirectory])
            : [workspace.WorkDirectory];

        return new AgentPolicyGround(
            workspace.WorkingDirectory,
            Distinct(reads),
            writable,
            HarnessLayout.SecretSlotDirectoriesUnder(workspace.MainCheckout),
            hidden,
            restrictions,
            capabilities,
            policy.WebDomains is { Count: > 0 } domains ? [.. domains] : null,
            WritesOf(step),
            ReporterRoot: null,
            WorktreeRules: policy.WorktreeRules ?? true,
            ProtectedPaths: policy.ProtectedPaths ?? true,
            [.. trees.SelectMany(tree => HarnessLayout.StatePathsUnder(tree, config.Worktrees?.Root ?? WorktreeSettings.DefaultRoot)).Distinct(PathCase.Comparer)])
        {
            Trees = trees,
            TreeSlots = [.. trees.Where(tree => !PathCase.Comparer.Equals(tree, workspace.MainCheckout)).SelectMany(HarnessLayout.SecretSlotDirectoriesUnder)],
            Child = AgentChildSettings.Of(policy),
            RunDirectory = workspace.RunDirectory,
            RuleRoots = committed ? [workspace.MainCheckout] : [],
        };
    }

    /// <summary>
    /// The ground a run's own file input is decided on (<see cref="FlowInputs.OpenFiles"/>): an agent's read of the main
    /// checkout, for every agent of the run reads the copy - the ground of a run of no tree, definition or step of its own
    /// over the main checkout (<see cref="Of"/>), so every place no agent's read reaches is unreached here as it is there:
    /// every credential slot of the main checkout, every Claude Code directory, every place the user keeps credentials in -
    /// <c>agentPolicy.hiddenPlaces</c> among them, inside the repository or not - and every read the configuration's
    /// <c>agentPolicy.restrictions</c> refuse. Its one root is the main checkout, for a file input names a file inside the
    /// repository - every root an agent's own of the run's directory lies inside it - and nothing is written on it.
    /// </summary>
    /// <param name="config">The configuration the run starts under.</param>
    /// <param name="mainCheckout">The main checkout's root, which each file input is read from.</param>
    /// <param name="hidden">Every Claude Code directory and every place the user keeps credentials in on this machine (<see cref="ReasonLaunch.HiddenAsync"/>).</param>
    public static AgentPolicyGround OfFileInputs(HarnessConfig config, string mainCheckout, Isolation.HiddenGround hidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var read = Of(
            config,
            definition: null,
            new WorkflowStep { Name = "inputs", Type = "reason" },
            new AgentWorkspace(Worktree: null, WorkDirectory: mainCheckout, MainCheckout: mainCheckout, ExtraRoots: [], WorkingDirectory: mainCheckout, RunDirectory: mainCheckout),
            webSearchGiven: false,
            hidden,
            readsOnly: true);

        // A decision and no run: no run's directory, and nothing held of it.
        return read with { ReadRoots = [], WritableRoots = [], RunDirectory = null };
    }

    /// <summary>
    /// The ground a value a workflow's <c>run</c> step reads from what an agent produced is decided on
    /// (<see cref="Runtime.AgentValuePlaces"/>): an agent's read or write of <paramref name="tree"/>, the tree the step's legs
    /// run in - the ground of an agent of no definition, restriction or writes of its own working there (<see cref="Of"/>) -
    /// so the place tables an agent's own <c>run_runner</c> call is held to hold here too: every credential slot of the main
    /// checkout, every Claude Code directory and every place the user keeps credentials in - <c>agentPolicy.hiddenPlaces</c>
    /// among them - git's own files and the tool's own state beneath the tree and the main checkout, the tool's policy and
    /// the protected paths as the configuration's switches say, and every read and write
    /// <c>agentPolicy.restrictions</c> refuse. Inside the tree is not enough. Its one root is the tree, read and written.
    /// </summary>
    /// <param name="config">The configuration the run's legs run under.</param>
    /// <param name="tree">The tree the step's legs run in: the agent's worktree its <c>in</c> names, else the main checkout.</param>
    /// <param name="mainCheckout">The main checkout's root.</param>
    /// <param name="hidden">Every Claude Code directory and every place the user keeps credentials in on this machine (<see cref="ReasonLaunch.HiddenAsync"/>).</param>
    public static AgentPolicyGround OfAgentValues(HarnessConfig config, string tree, string mainCheckout, Isolation.HiddenGround hidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckout);

        var ground = Of(
            config,
            definition: null,
            new WorkflowStep { Name = "values", Type = "reason" },
            new AgentWorkspace(Worktree: tree, WorkDirectory: tree, MainCheckout: mainCheckout, ExtraRoots: [], WorkingDirectory: tree, RunDirectory: tree),
            webSearchGiven: false,
            hidden);

        // A decision and no run: the tree its one root, and nothing held of a run's directory.
        return ground with { ReadRoots = [], WritableRoots = [tree], RunDirectory = null };
    }

    /// <summary>The paths a writing step may write, as its <c>writes</c> name them; null where it narrows nothing.</summary>
    /// <param name="step">The step.</param>
    private static IReadOnlyList<string>? WritesOf(WorkflowStep step)
        => step.Writes is { Written: { Count: > 0 } written } ? written : null;

    /// <summary>The paths, each once, in the order they were given.</summary>
    private static IReadOnlyList<string> Distinct(IReadOnlyList<string> paths)
        => [.. paths.Distinct(PathCase.Comparer)];
}
