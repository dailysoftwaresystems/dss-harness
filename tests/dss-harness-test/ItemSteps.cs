using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The work items of run <c>o1</c> over a kit, as the engine records and runs them: the run's record of which item's
/// steps made or worked in each agent, and each item's fold, refresh, rebase and deletion run as steps of it - through
/// the run's ledger of its folds, over the real verbs and the real repository.
/// </summary>
internal sealed class ItemSteps(OrchestrationKit kit)
{
    /// <summary>The first work item of the run's first round.</summary>
    public const string One = "rounds#1.items[0]";

    /// <summary>The second.</summary>
    public const string Two = "rounds#1.items[1]";

    /// <summary>A workflow whose steps make an agent and fold it: what a run's place names.</summary>
    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: made
            type: create-agent
            agent: worker.md
          - name: fold
            type: fold
            of: made
        """);

    private readonly List<FlowStepRecord> _steps = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The run's ledger of its folds, as it stands: one of none where it holds none yet.</summary>
    public FlowFoldLedgerFile Ledger => kit.Harness.OrchestrationStore.ReadFolds(kit.Layout) ?? FlowFoldLedgerFile.Begun(OrchestrationKit.Orchestrator);

    /// <summary>
    /// The run's place with the commit <paramref name="start"/> it started from.
    /// </summary>
    public FlowRunPlace Place(string? start = null) => new(kit.Main, OrchestrationKit.Orchestrator, start, Definition)
    {
        StartTree = DssHarness.Core.Repository.TreeDirectories.Of("start", []),
    };

    /// <summary>The run's work items as its record says them now, as the engine that wrote it hands them to a step.</summary>
    public FlowItems Items => Held.Items;

    /// <summary>What the run holds of its steps, as its records say it now.</summary>
    public FlowRunHeld Held => SpeltRun.HeldOf(Place());

    /// <summary>The instance of an item of its group, named <paramref name="name"/>, as the group's own record holds it.</summary>
    public static FlowStepRecord Group(string item, string name, string? pieceOf = null, string? againOf = null, string? carriesOn = null)
        => new(
            item,
            "items",
            Group: true,
            nameof(FlowInstanceState.Running),
            1,
            1,
            [],
            [],
            Item: new JsonObject { ["name"] = name },
            Index: 0,
            PieceOf: pieceOf,
            AgainOf: againOf,
            CarriesOn: carriesOn);

    /// <summary>The step <paramref name="instance"/> that made the agent <paramref name="agent"/>.</summary>
    public static FlowStepRecord Making(string instance, string agent)
        => new(instance, "agent", Group: false, nameof(FlowInstanceState.Done), 1, 1, [], [], Type: "create-agent", Made: agent);

    /// <summary>The step <paramref name="instance"/> that works in the agent <paramref name="agent"/>.</summary>
    public static FlowStepRecord Working(string instance, string agent)
        => new(instance, "implement", Group: false, nameof(FlowInstanceState.Done), 1, 1, [], [], Type: "reason", Agent: agent);

    /// <summary>Adds <paramref name="steps"/> to the run's record, in the order the run made them.</summary>
    public void Record(params FlowStepRecord[] steps)
    {
        _steps.AddRange(steps);
        Stand(FlowRunStatus.Running);
    }

    /// <summary>Records that the run stands <paramref name="status"/>, its steps as they are.</summary>
    public void Stand(FlowRunStatus status)
        => kit.Harness.OrchestrationStore.WriteFlow(
            kit.Layout,
            new FlowFile(
                2,
                OrchestrationKit.Orchestrator,
                "flow",
                "digest",
                new Dictionary<string, string>(),
                status.ToString(),
                new FlowBudgetRecord(0, 0, 0),
                0,
                [.. _steps],
                [],
                DateTimeOffset.UtcNow));

    /// <summary>
    /// Creates agent <paramref name="agent"/>, handed the main tree's uncommitted work as every agent is, as the step of
    /// <paramref name="item"/> that makes its agent, and returns its worktree.
    /// </summary>
    /// <param name="item">The work item.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="mends">The step whose failure it is made to put right, which hands it part of that step's fold cut off as well; null for none.</param>
    public async Task<string> AgentAsync(string item, string agent, string? mends = null)
    {
        var worktree = kit.Worktree(agent);

        if (mends is null)
        {
            worktree = await kit.CreateAgentAsync(agent);
        }
        else
        {
            var made = await kit.Harness.AgentService.CreateAsync(
                new AgentCreateRequest(kit.Main, OrchestrationKit.Orchestrator, agent, "model-b", Empty: false, Session: null, ReadsOnly: false) { ByRun = true, Mends = [mends] },
                Token);
            Assert.True(made.Outcome.Succeeded, OrchestrationKit.Describe(made.Outcome));
        }

        Record(Making($"{item}.agent", agent));
        return worktree;
    }

    /// <summary>Folds <paramref name="agent"/> as the step <paramref name="instance"/>, failing the test where it does not pass.</summary>
    public async Task FoldAsync(string instance, string agent, FlowAllow? allow = null)
    {
        var folded = await Folding().RunAsync(Run(instance, agent, new WorkflowStep { Name = "fold", Type = "fold", Of = "made", Allow = allow }), Token);
        Assert.True(folded.Passed, Describe(folded));
    }

    /// <summary>Deletes <paramref name="agent"/>, folding it, as the step <paramref name="instance"/>, failing the test where it does not pass.</summary>
    public async Task DeleteAsync(string instance, string agent)
    {
        var deleted = await Deleting().RunAsync(Run(instance, agent, new WorkflowStep { Name = "delete", Type = "delete-agent", Of = "made" }), Token);

        Assert.True(deleted.Passed, Describe(deleted));
    }

    /// <summary>What runs a <c>delete-agent</c> step.</summary>
    public DeleteAgentStepRunner Deleting() => new(
        kit.Harness.ContextLoader,
        kit.Harness.Platform,
        kit.Harness.OrchestrationStore,
        kit.Harness.AgentService,
        kit.Harness.FoldLedger,
        kit.Harness.GraphSyncs,
        kit.Harness.ItemChanges,
        kit.Harness.RerunTree);

    /// <summary>
    /// Refreshes <paramref name="agent"/> with everything the main tree moved as the step <paramref name="instance"/>,
    /// the paths of <paramref name="merge"/> merged, and answers how the step ended.
    /// </summary>
    public Task<FlowStepResult> RefreshAsync(string instance, string agent, params string[] merge) => RefreshAsync(kit.Harness.AgentService, instance, agent, merge);

    /// <summary>The same, weighed and refreshed through <paramref name="agents"/>.</summary>
    public Task<FlowStepResult> RefreshAsync(IAgentService agents, string instance, string agent, params string[] merge)
        => new RefreshStepRunner(
                kit.Harness.ContextLoader,
                kit.Harness.Platform,
                kit.Harness.OrchestrationStore,
                agents,
                kit.Harness.GraphSyncs,
                ChangesOver(agents))
            .RunAsync(Run(instance, agent, new WorkflowStep { Name = "refresh", Type = "refresh", Of = "made", All = true, Merge = merge.Length == 0 ? null : new FlowList(merge, null) }), Token);

    /// <summary>Moves the base of <paramref name="agent"/> to the main checkout's HEAD as the step <paramref name="instance"/>, failing the test where it does not pass.</summary>
    public Task RebaseAsync(string instance, string agent) => RebaseAsync(kit.Harness.AgentService, instance, agent);

    /// <summary>The same, weighed and moved through <paramref name="agents"/>, with a clean merge of each of <paramref name="merge"/> taken.</summary>
    public async Task RebaseAsync(IAgentService agents, string instance, string agent, params string[] merge)
    {
        var rebased = await new RebaseStepRunner(
                kit.Harness.ContextLoader,
                kit.Harness.Platform,
                kit.Harness.OrchestrationStore,
                agents,
                kit.Harness.GraphSyncs,
                ChangesOver(agents))
            .RunAsync(Run(instance, agent, new WorkflowStep { Name = "rebase", Type = "rebase", Of = "made", Merge = merge.Length == 0 ? null : new FlowList(merge, null) }), Token);

        Assert.True(rebased.Passed, Describe(rebased));
    }

    /// <summary>
    /// The store an item's changes are told through, the kit's unless a test gives its own: what it reads of the run's
    /// records - its record of its steps, its ledger of its folds, a fold's record, an agent's - and nothing a step runs.
    /// </summary>
    public OrchestrationStore? Reading { get; set; }

    /// <summary>What tells an item's changes over the kit, its agents weighed through <paramref name="agents"/>.</summary>
    private ItemChanges ChangesOver(IAgentService agents)
        => new(Reading ?? kit.Harness.OrchestrationStore, agents, kit.Harness.CodebaseGraph, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Output);

    /// <summary>The fold step's runner over the kit, its verbs <paramref name="agents"/> where given.</summary>
    public FoldStepRunner Folding(IAgentService? agents = null)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            agents ?? kit.Harness.AgentService,
            kit.Harness.FoldLedger,
            kit.Harness.GraphSyncs,
            kit.Harness.ItemChanges);

    /// <summary>One run of <paramref name="step"/> as the instance <paramref name="instance"/>, on the agent <paramref name="agent"/>.</summary>
    public FlowStepRun Run(string instance, string agent, WorkflowStep step, int attempt = 1)
        => new(
            step,
            instance,
            attempt,
            FlowValue.Missing,
            null,
            null,
            [],
            new NoEvents(),
            Place: Place(),
            Read: new Dictionary<string, FlowValue>(),
            WorksIn: agent)
        {
            Held = SpeltRun.HeldOf(Place()),
        };

    /// <summary>
    /// What the item of <paramref name="instance"/> changed, its reach read too where <paramref name="reach"/> says so, and
    /// both sides of each file where <paramref name="sides"/> does, its agents weighed through <paramref name="agents"/>
    /// where given, of the run's work items as <paramref name="told"/> holds them - as the record says them now, where none
    /// is given; failing the test where the instance is of no item.
    /// </summary>
    public async Task<ItemOwnChanges> ChangesAsync(string instance, bool reach = false, bool sides = false, IAgentService? agents = null, FlowItems? told = null)
    {
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var changes = await ChangesOver(agents ?? kit.Harness.AgentService).OfAsync(Place(), context, instance, told ?? Items, reach, sides, Token);

        Assert.NotNull(changes);
        return changes;
    }

    /// <summary>
    /// What the item of <paramref name="instance"/> changed, told from the records alone and as it stands: each
    /// declaration as <c>change name | path</c> and each file as <c>change kind | path</c>, once each and in order, with
    /// each doubt as <c>doubt path: why</c> after them.
    /// </summary>
    public async Task<IReadOnlyList<string>> SaidAsync(string instance)
    {
        var changes = await ChangesAsync(instance);

        return
        [
            .. changes.Declarations.Select(node => $"{node.Change} {node.Name} | {node.Path}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            .. changes.Files.Select(file => $"{file.Change} {file.Kind} | {file.Path}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            .. changes.Doubts.Select(doubt => $"doubt {doubt.Path}: {doubt.Why}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
        ];
    }

    private static string Describe(FlowStepResult ended)
        => ended.DryRun is { } dry ? string.Join(Environment.NewLine, [$"{ended.Exit}: {ended.Error}", .. dry.Lines]) : $"{ended.Exit}: {ended.Error}";

    /// <summary>No events of a run, for no test of an item hears one.</summary>
    private sealed class NoEvents : IFlowRunEvents
    {
        public void LegPlaced(string leg, bool inACopy) { }

        public void EveryLegPlaced() { }

        public void LegCopyMade(string leg) { }

        public void LegEnded(string leg) { }

        public void Used(FlowTurnSpend turn) { }

        public void Held(IReadOnlyList<string> on, IReadOnlyList<DssHarness.Core.Execution.QueueAhead> ahead) { }

        public void HandoffTaken() { }

        public void PlanToldTaken() { }
    }
}
