using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Ci;
using DssHarness.Core.Commands;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What one finding of a look at a repository's readiness means for a run.</summary>
public enum ReadinessKind
{
    /// <summary>A run would not start, or would stop where it needs this.</summary>
    Fault,

    /// <summary>It could not be told, so neither can whether a run would stop at it.</summary>
    Unknown,

    /// <summary>The run's start does it, or asks for it: nothing is wrong.</summary>
    Due,

    /// <summary>A run starts and goes on with it, and a person would want to know.</summary>
    Warning,
}

/// <summary>One thing a look at a repository's readiness found.</summary>
/// <param name="Check">The check that found it (<see cref="ReadinessChecks"/>).</param>
/// <param name="Kind">What it means for a run.</param>
/// <param name="Code">The code a start refused by it exits with; 0 where it refuses none.</param>
/// <param name="What">What is so, as a sentence with no full stop, which a refusal of a start says word for word.</param>
public sealed record ReadinessFinding(string Check, ReadinessKind Kind, int Code, string What)
{
    /// <summary>The command that mends it, where one does.</summary>
    public string? Command { get; init; }

    /// <summary>The workflow it is of; null where it is the repository's or the machine's.</summary>
    public string? Workflow { get; init; }

    /// <summary>The steps that need it, by their paths; none where it is no step's.</summary>
    public IReadOnlyList<string> Steps { get; init; } = [];

    /// <summary>The file it is about, relative to the repository's root; null where it is about none.</summary>
    public string? File { get; init; }

    /// <summary>The finding on one line, as every command that says it writes it.</summary>
    public string Line => LineOf(Workflow is null ? string.Empty : $"workflow '{Workflow}': ");

    /// <summary>The finding on one line, of what <paramref name="of"/> says, a colon and a space after it.</summary>
    internal string LineOf(string of) => $"{KindSaid(Kind)}: {of}{What}{(Command is null ? string.Empty : $". Mend: {Command}")}";

    /// <summary>How a kind is written, on a line and in the document.</summary>
    internal static string KindSaid(ReadinessKind kind) => kind switch
    {
        ReadinessKind.Fault => "fault",
        ReadinessKind.Unknown => "not known",
        ReadinessKind.Due => "due",
        _ => "warning",
    };
}

/// <summary>The names of the checks a look at a repository's readiness makes, as its document says them.</summary>
public static class ReadinessChecks
{
    /// <summary>The configuration, and git holding the repository.</summary>
    public const string Repository = "repository";

    /// <summary>What <c>init</c> makes: its directories, its ignore rules, the shipped workflows' files.</summary>
    public const string SetUp = "set-up";

    /// <summary>The workflow's definition and the files it names.</summary>
    public const string Workflow = "workflow";

    /// <summary>What a run is started with.</summary>
    public const string Inputs = "inputs";

    /// <summary>Another run, and the name of the new one.</summary>
    public const string Run = "run";

    /// <summary>What the main checkout stands on and holds.</summary>
    public const string Checkout = "checkout";

    /// <summary>How long the paths of a run's worktrees are.</summary>
    public const string Paths = "paths";

    /// <summary>The keys of the agents' models.</summary>
    public const string Keys = "keys";

    /// <summary>The program an agent's client starts, and whether any agent may start.</summary>
    public const string Agents = "agents";

    /// <summary>What a push and a pull request need.</summary>
    public const string Publish = "publish";

    /// <summary>The submodules the run's agents work on.</summary>
    public const string Submodules = "submodules";

    /// <summary>The sources the agents' web search asks.</summary>
    public const string WebSearch = "web-search";
}

/// <summary>
/// The one look at whether a repository is ready to start or go on with a run: it gathers what each owner of a question
/// answers and holds no rule of its own. <c>check</c> says it; a run's start and every session over a run ask the same before
/// anything is made or paid, and refuse in its words. It starts nothing paid, and writes, installs and changes nothing.
/// </summary>
/// <param name="git">Asks git.</param>
/// <param name="fileSystem">Looks at the tree.</param>
/// <param name="platform">This machine.</param>
/// <param name="pathBudget">Reckons a path against this machine's limit.</param>
/// <param name="sessions">Says what a start would be refused by over the repository's other runs.</param>
/// <param name="isolation">Says every place kept from an agent, and which cannot be told.</param>
/// <param name="publisher">Asks a remote whether it would take a push.</param>
/// <param name="gh">Says whether the forge's tool is on this machine.</param>
/// <param name="sshHosts">Names the forge a remote's address reaches over ssh.</param>
/// <param name="webKeys">Reads the keys of the web search's sources, of which only whether each is there is said.</param>
/// <param name="claudeCode">Finds Claude Code; null where nothing starts it.</param>
public sealed class RunReadiness(
    IGitClient git,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IPathBudget pathBudget,
    FlowSessions sessions,
    IAgentIsolation isolation,
    IGitPublisher publisher,
    GhProcess gh,
    SshHostNames sshHosts,
    Web.Search.WebSearchKeys webKeys,
    ClaudeCodeUpdateService? claudeCode = null)
{
    /// <summary>Each problem of a workflow that does not hold, as its check says it; none where it holds.</summary>
    /// <param name="check">The workflow, as its check read it.</param>
    public static IReadOnlyList<ReadinessFinding> OfWorkflow(WorkflowCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);

        return check is { Holds: true, Definition: not null }
            ? []
            : [.. check.Lines.Select(line => new ReadinessFinding(ReadinessChecks.Workflow, ReadinessKind.Fault, HarnessExit.ConfigInvalid, line.TrimEnd('.')) { Workflow = check.Name })];
    }

    /// <summary>What a repository lacks of what <c>init</c> makes: its key slots' ignore rules a fault, for a key could be committed, all else a warning.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    public async Task<IReadOnlyList<ReadinessFinding>> OfSetUpAsync(HarnessContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        const string Init = $"{Hosts.ToolPackage.Command} {InitService.CommandName}";
        var root = context.Layout.RepositoryRoot;
        var findings = new List<ReadinessFinding>();
        var asked = InitService.BuildIgnoreRules(context.Config.Worktrees, context.Config.Legs.Values)
            .Where(rule => rule.Ignores)
            .SelectMany(rule => rule.Probes)
            .ToList();

        IReadOnlyList<IgnoreDecision> decided;

        try
        {
            decided = await git.ExplainIgnoredAsync(root, asked, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            findings.Add(new(ReadinessChecks.SetUp, ReadinessKind.Unknown, HarnessExit.Incomplete, $"which paths git ignores could not be asked: {ReportText.Clause(unread.Message)}"));
            decided = [];
        }

        var open = asked.Zip(decided).Where(pair => pair.Second is { Ignored: false, Unanswered: null }).Select(pair => pair.First).ToList();
        var keys = open.Where(probe => HarnessLayout.InASecretSlot(Path.Combine(root, probe))).ToList();
        var other = open.Except(keys).ToList();

        if (keys.Count > 0)
        {
            findings.Add(new(ReadinessChecks.SetUp, ReadinessKind.Fault, HarnessExit.Refused, $"git does not ignore {Named(keys)}, where keys are kept, so a commit could hold one") { Command = Init, File = ".gitignore" });
        }

        if (other.Count > 0)
        {
            findings.Add(new(ReadinessChecks.SetUp, ReadinessKind.Warning, 0, $"git does not ignore {Named(other)}, which the tool writes") { Command = Init, File = ".gitignore" });
        }

        var absent = HarnessLayout.PlaceholderDirectories.Select(directory => $"{HarnessLayout.DirectoryName}/{PathContainment.Forward(directory)}")
            .Concat(HarnessLayout.RootSlots(context.Config.Worktrees.Root))
            .Where(directory => fileSystem.KindOf(Path.Combine(root, directory)) == PathKind.None)
            .ToList();

        if (absent.Count > 0)
        {
            findings.Add(new(ReadinessChecks.SetUp, ReadinessKind.Warning, 0, $"{ReportText.Listed(absent.Select(one => $"'{one}'"), "and")} {(absent.Count == 1 ? "is" : "are")} not there") { Command = Init });
        }

        return findings;

        static string Named(IEnumerable<string> probes) => ReportText.Listed(probes.Select(probe => $"'{ManagedIgnoreRule.Shown(probe)}'").Distinct(StringComparer.Ordinal), "and");
    }

    /// <summary>
    /// Everything that would keep a run of a workflow that holds from starting, or would stop it later for something that can
    /// be known now: each finding at once, in the order the start weighs them.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="check">The workflow, as its check read it.</param>
    /// <param name="given">The inputs the run is given; null where none is known yet, so that each it must be given is said as due.</param>
    /// <param name="run">The name the run is to have; null for the next.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    public async Task<StartReadiness> OfStartAsync(HarnessContext context, WorkflowCheck check, IReadOnlyDictionary<string, string>? given, string? run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(check);

        var workflow = check.Definition ?? throw new ArgumentException("the workflow does not hold", nameof(check));
        var main = context.Layout.MainCheckoutRoot;
        var findings = new List<ReadinessFinding>();

        void Found(string of, ReadinessKind kind, int code, string what, string? command = null) => findings.Add(new(of, kind, code, what) { Command = command, Workflow = workflow.Name });

        var wanted = given is null ? workflow.Inputs.Where(input => input.Required && input.Default is null).Select(input => input.Name).ToList() : [];

        if (wanted.Count > 0)
        {
            Found(ReadinessChecks.Inputs, ReadinessKind.Due, 0, $"its start asks for {ReportText.Listed(wanted.Select(name => $"input '{name}'"), "and")}");
        }

        // What nothing gives yet stands empty here, so that the rest of the inputs can still be read.
        var inputs = FlowInputs.Resolve(workflow, given ?? wanted.ToDictionary(name => name, _ => string.Empty, StringComparer.Ordinal));
        var (name, refusals) = await sessions.LookAsync(context.Layout, run, cancellationToken).ConfigureAwait(false);

        foreach (var refused in refusals)
        {
            Found(ReadinessChecks.Run, ReadinessKind.Fault, refused.ExitCode, refused.Message.TrimEnd('.'));
        }

        var checkout = await FlowCheckout.ReadAsync(git, main, workflow, platform, cancellationToken).ConfigureAwait(false);
        var pullRequestBase = FlowTemplate.PullRequestBase(workflow, FlowInputs.AsRead(workflow, inputs, OrchestratorLayout.Of(context.Layout, name)), name, out var unfilled);

        if (unfilled is not null && wanted.Count == 0)
        {
            Found(ReadinessChecks.Inputs, ReadinessKind.Fault, HarnessExit.Refused, $"its pull request's base cannot be filled: {unfilled}");
        }

        foreach (var why in checkout.StartRefusals(pullRequestBase))
        {
            Found(ReadinessChecks.Checkout, ReadinessKind.Fault, HarnessExit.Refused, why);
        }

        if (checkout.Head is null)
        {
            Found(ReadinessChecks.Checkout, ReadinessKind.Fault, HarnessExit.Refused, "the main checkout has no commit yet, and every agent's worktree is made from one: commit what is there");
        }
        else if (pathBudget.Bounds(context.Config.Worktrees.PathLimit))
        {
            var files = await WorktreeRoom.ForFilesAsync(git, fileSystem, main, checkout.Head, cancellationToken).ConfigureAwait(false);

            var reserves = await PathReserves.ReadAsync(
                context, git, fileSystem, platform, line => Found(ReadinessChecks.Paths, ReadinessKind.Unknown, 0, line.TrimEnd('.')), cancellationToken).ConfigureAwait(false);

            if (FlowRunPaths.TooLongAtStart(pathBudget, context, name, workflow, platform.PlatformKey, reserves, files.Longest, files.Submodule) is { } over)
            {
                Found(ReadinessChecks.Paths, ReadinessKind.Fault, HarnessExit.Refused, $"it would work in paths too long for this machine - {over.What}: {over.Why.TrimEnd('.')}");
            }

            foreach (var line in FlowRunPaths.WarningsAtStart(pathBudget, context, name, workflow, platform.PlatformKey, reserves, files.Longest))
            {
                Found(ReadinessChecks.Paths, ReadinessKind.Warning, 0, line.TrimEnd('.'));
            }
        }

        if (checkout.BaseUnknown(pullRequestBase) is { } unknown)
        {
            Found(ReadinessChecks.Checkout, ReadinessKind.Warning, 0, unknown);
        }

        if (checkout.Head is { } commit)
        {
            // One the main checkout lends nothing of is an empty directory in every agent's worktree, which no agent can mend.
            foreach (var empty in (await new AgentSubmodules(git, fileSystem).RecordedAsync(main, commit, cancellationToken, listsUnread: true).ConfigureAwait(false)).Where(one => one.Missing is not null))
            {
                Found(ReadinessChecks.Submodules, ReadinessKind.Warning, 0, $"submodule '{ReportText.Printable(empty.Path)}' would be empty in every agent's worktree: {empty.Missing!.TrimEnd('.')}");
            }
        }

        findings.AddRange(await OfStepsAsync(context, workflow, check.Needs, checkout, pullRequestBase, new StepsToCome(workflow, _ => false, inputs, wanted, checkout, context.Config.Legs.Count, []), cancellationToken).ConfigureAwait(false));

        // The refusal names every one of the checkout's reasons, so the paths it names part of are whole in the document wherever they are one.
        return new StartReadiness(name, findings, checkout.Staged.Count == 0
            ? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            : new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [FlowCheckout.StagedList] = checkout.Staged });
    }

    /// <summary>
    /// What would stop a run already made at a step it has still to run, where that can be known now: what its done steps
    /// needed is asked no more, nor is what only a start is held to.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="check">The workflow the run began of, as its check read it now.</param>
    /// <param name="layout">The run.</param>
    /// <param name="flow">The run's state.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    internal async Task<IReadOnlyList<ReadinessFinding>> OfResumeAsync(HarnessContext context, WorkflowCheck check, OrchestratorLayout layout, FlowFile flow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(flow);

        var workflow = check.Definition ?? throw new ArgumentException("the workflow does not hold", nameof(check));
        var over = Over(FlowScope.Of(workflow), flow.Steps);
        var checkout = await FlowCheckout.ReadAsync(git, context.Layout.MainCheckoutRoot, workflow, platform, cancellationToken).ConfigureAwait(false);
        var pullRequestBase = FlowTemplate.PullRequestBase(workflow, FlowInputs.AsRead(workflow, flow.Inputs, layout), layout.Name, out _);

        return await OfStepsAsync(context, workflow, check.Needs, checkout, pullRequestBase, new StepsToCome(workflow, over.Contains, flow.Inputs, [], checkout, context.Config.Legs.Count, flow.Steps), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The paths of the steps nothing of is to run again: each whose records all ended, and each in a group whose own did - but
    /// a step in a group that opens an item or a round after another is over only with that group. A recovery is raised by a
    /// step that fails, so it is to come while any other step is.
    /// </summary>
    private static HashSet<string> Over(FlowScope.Tree scope, IReadOnlyList<FlowStepRecord> records)
    {
        var ended = records
            .Where(record => record.Place is not null)
            .GroupBy(record => record.Place!.Value)
            .Where(of => of.All(record => record.State is nameof(FlowInstanceState.Done) or nameof(FlowInstanceState.Skipped)))
            .Select(of => of.Key)
            .ToHashSet();

        // Whether a place is over, and whether one of its kind may open again, each read of its group's, which the walk met before it.
        var places = new Dictionary<FlowScope.Placed, (bool Over, bool Again)>(ReferenceEqualityComparer.Instance);

        foreach (var placed in scope.All)
        {
            var (around, again) = placed.Parent is { } parent ? places[parent] : (false, false);
            var itself = ended.Contains(placed.Index) && !again;

            places[placed] = (around || itself, again || (!itself && (placed.Step.ForEach is not null || placed.Step.Repeat is not null)));
        }

        var done = scope.All.Where(placed => placed is { Parent: null, IsRecovery: false }).All(placed => places[placed].Over);

        return [.. scope.All.Where(placed => done || places[placed].Over).Select(placed => placed.Path)];
    }

    /// <summary>What the steps still to come need of this machine, its sign-ins and the remote.</summary>
    private async Task<IReadOnlyList<ReadinessFinding>> OfStepsAsync(
        HarnessContext context,
        WorkflowDefinition workflow,
        IReadOnlyList<WorkflowValidator.AgentNeed> needs,
        FlowCheckout checkout,
        string? pullRequestBase,
        StepsToCome toCome,
        CancellationToken cancellationToken)
    {
        // An advisor and the reporter are no step's: they are asked while any step that reasons is still to come.
        var steps = needs.Where(need => need.Step is { } step && toCome.Of(step) != StepComing.Never).ToList();
        IReadOnlyList<WorkflowValidator.AgentNeed> agents = steps.Count > 0 ? [.. needs.Where(need => need.Step is null || toCome.Of(need.Step) != StepComing.Never)] : [];
        var ofAgents = OfAgentsAsync(context, workflow.Name, agents, toCome, cancellationToken);
        var ofPublish = OfPublishAsync(context, workflow, checkout, pullRequestBase, toCome, cancellationToken);
        var ofSearch = OfWebSearchAsync(context, workflow.Name, agents, cancellationToken);

        await Task.WhenAll(ofAgents, ofPublish, ofSearch).ConfigureAwait(false);

        return [.. OfKeys(workflow.Name, agents, toCome), .. await ofAgents.ConfigureAwait(false), .. await ofPublish.ConfigureAwait(false), .. await ofSearch.ConfigureAwait(false)];
    }

    /// <summary>The sources the steps' web search asks without the key each names, which answer fewer requests so, or none: no step is refused for one.</summary>
    private async Task<IReadOnlyList<ReadinessFinding>> OfWebSearchAsync(HarnessContext context, string workflow, IReadOnlyList<WorkflowValidator.AgentNeed> agents, CancellationToken cancellationToken)
    {
        var sources = Web.Search.WebSearchSources.Of(context.Config, Web.Search.WebSearchKinds.OfThisBuild);
        var asked = agents.Where(need => need.Step is not null).SelectMany(need => sources.Chosen(need.Search)).Distinct().ToList();

        if (asked.Count == 0 || AgentProviders.Resolve(context.Config).Providers is not { } providers)
        {
            return [];
        }

        var read = await webKeys.ReadAsync(context.Layout, providers.Appointed(), asked, cancellationToken).ConfigureAwait(false);
        var without = asked.Where(source => read.TryGetValue(source.Name, out var key) && key.Value is not { Length: > 0 }).Select(source => $"'{source.Name}'").ToList();

        return without.Count == 0
            ? []
            : [new(ReadinessChecks.WebSearch, ReadinessKind.Warning, 0, $"the agents' web search asks {ReportText.Listed(without, "and")} without the key {(without.Count == 1 ? "it names" : "each names")}, which is not here") { Workflow = workflow }];
    }

    /// <summary>The keys the agents' models read, by the rule each agent's first launch is decided by. Only whether a name is there and usable is asked, never whether its key works.</summary>
    private static IEnumerable<ReadinessFinding> OfKeys(string workflow, IReadOnlyList<WorkflowValidator.AgentNeed> agents, StepsToCome toCome)
    {
        const string Slot = $"{HarnessLayout.WorkflowsEnvSlotRelative}/";

        foreach (var lacking in agents.Where(need => need.Lacks.Count > 0).GroupBy(need => (Keys: string.Join(", ", need.Lacks), Surely: Surely(need, toCome))))
        {
            var (kind, code) = Weighed(lacking.Key.Surely);

            yield return new(ReadinessChecks.Keys, kind, code, $"none of the keys of the first model of {Some(lacking.Select(need => need.Where))} can be used ({lacking.Key.Keys}), so {(lacking.Count() == 1 ? "it" : "each")} never starts: put one in {Slot}{OnlyWhen(lacking.Select(need => need.Step).OfType<string>(), toCome)}")
            {
                Workflow = workflow,
                File = Slot,
                Steps = [.. lacking.Select(need => need.Step).OfType<string>()],
            };
        }

        foreach (var later in agents.SelectMany(need => need.Later.Select(model => (need.Where, need.Step, model.Model, Keys: string.Join(", ", model.Keys)))).GroupBy(entry => (entry.Model, entry.Keys)))
        {
            yield return new(ReadinessChecks.Keys, ReadinessKind.Warning, 0, $"model '{later.Key.Model}' can never take over for {Some(later.Select(entry => entry.Where))}: {Slot} gives none of its keys ({later.Key.Keys})")
            {
                Workflow = workflow,
                File = Slot,
                Steps = [.. later.Select(entry => entry.Step).OfType<string>()],
            };
        }

        // A workflow has a hundred agents, and most share a model: a line names a few, and the finding holds every step.
        static string Some(IEnumerable<string> agents)
        {
            const int Said = 3;
            var all = agents.ToList();

            return all.Count <= Said + 1
                ? ReportText.Listed(all, "and")
                : $"{string.Join(", ", all.Take(Said))} and {(all.Count - Said).ToString(System.Globalization.CultureInfo.InvariantCulture)} more agents (every step: {Hosts.ToolPackage.Command} {CheckService.CommandName} --json)";
        }
    }

    /// <summary>Whether an agent surely starts: one of a step that surely comes. An advisor and the reporter are asked where something calls for them, and a run goes on without either.</summary>
    private static bool Surely(WorkflowValidator.AgentNeed need, StepsToCome toCome) => need.Step is { } step && toCome.Of(step) == StepComing.Surely;

    /// <summary>What keeps a step from its work, by whether it surely comes: a fault then, and else a warning.</summary>
    private static (ReadinessKind Kind, int Code) Weighed(bool surely, int code = HarnessExit.Refused) => surely ? (ReadinessKind.Fault, code) : (ReadinessKind.Warning, 0);

    /// <summary>What decides whether each of <paramref name="steps"/> comes, after what it lacks; empty where nothing open does. A few are named: the finding holds every step.</summary>
    private static string OnlyWhen(IEnumerable<string> steps, StepsToCome toCome)
    {
        const int Said = 3;
        var open = steps.Select(step => (Step: step, Condition: toCome.Condition(step))).Where(step => step.Condition is not null).ToList();

        return open.Count == 0
            ? string.Empty
            : $" ({string.Join("; ", open.Take(Said).Select(step => $"step '{step.Step}' comes {step.Condition}"))}{(open.Count > Said ? $"; {ReportText.Counted(open.Count - Said, "more step")} of the kind" : string.Empty)})";
    }

    /// <summary>What keeps every agent of the run from starting on this machine.</summary>
    private async Task<IReadOnlyList<ReadinessFinding>> OfAgentsAsync(HarnessContext context, string workflow, IReadOnlyList<WorkflowValidator.AgentNeed> agents, StepsToCome toCome, CancellationToken cancellationToken)
    {
        if (agents.Count == 0)
        {
            return [];
        }

        var findings = new List<ReadinessFinding>();
        var (kind, code) = Weighed(agents.Any(need => Surely(need, toCome)));

        if (platform.IsPrivilegedProcess)
        {
            findings.Add(new(ReadinessChecks.Agents, kind, code, ((AgentPolicyAnswer.Denied)AgentPolicy.RefusedWhileElevated()).Reason) { Workflow = workflow });
        }

        var hidden = await isolation.GroundReader.OfAsync(context.Config, context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        if (hidden.Refusing is { } unplaced)
        {
            findings.Add(new(ReadinessChecks.Agents, kind, code, $"no agent starts: {unplaced.Said()}") { Workflow = workflow });
        }

        var ofClaude = agents.Where(need => LaunchIsolation.StartsAProcess(need.Client)).ToList();

        if (claudeCode is not null && ofClaude.Count > 0 && AgentProviders.Resolve(context.Config).Providers is { } providers)
        {
            var found = await claudeCode.FoundAsync(context.Layout, providers.Appointed(), providers.ClientOf(ClaudeCodeClient.ClientName), ClaudeCodeAsker.Run(), cancellationToken).ConfigureAwait(false);

            if (!found.Ready)
            {
                var (weighs, with) = Weighed(ofClaude.Any(need => Surely(need, toCome)), found.ExitCode);

                findings.Add(new(ReadinessChecks.Agents, found.Brought ? ReadinessKind.Due : weighs, found.Brought ? 0 : with, found.Brought ? "the run's first step that needs Claude Code installs it, or brings it up to date" : found.Message.TrimEnd('.'))
                {
                    Workflow = workflow,
                    Steps = [.. ofClaude.Select(need => need.Step).OfType<string>()],
                });
            }
        }

        return findings;
    }

    /// <summary>
    /// What the run's push and its pull request need, which it would otherwise find out once everything is paid for: a fault of
    /// a step that surely comes, and a warning of one something open decides (<see cref="StepsToCome"/>).
    /// </summary>
    private async Task<IReadOnlyList<ReadinessFinding>> OfPublishAsync(HarnessContext context, WorkflowDefinition workflow, FlowCheckout checkout, string? pullRequestBase, StepsToCome toCome, CancellationToken cancellationToken)
    {
        var scope = FlowScope.Of(workflow);
        var pushes = scope.OfType("push").Where(placed => toCome.Of(placed.Path) != StepComing.Never).ToList();
        var requests = scope.OfType("pull-request").Where(placed => toCome.Of(placed.Path) != StepComing.Never).ToList();
        var findings = new List<ReadinessFinding>();

        // A fault of the steps that surely come, and a warning of those that may.
        void Lacks(int code, Func<IReadOnlyList<FlowScope.Placed>, string> what, IReadOnlyList<FlowScope.Placed> steps, string? command = null)
        {
            foreach (var alike in steps.GroupBy(step => toCome.Of(step.Path) == StepComing.Surely).OrderByDescending(alike => alike.Key))
            {
                var (kind, with) = Weighed(alike.Key, code);

                Found(kind, with, $"{what([.. alike])}{OnlyWhen(alike.Select(step => step.Path), toCome)}", alike, command);
            }
        }

        void Found(ReadinessKind kind, int code, string what, IEnumerable<FlowScope.Placed> steps, string? command = null)
            => findings.Add(new(ReadinessChecks.Publish, kind, code, what) { Workflow = workflow.Name, Steps = [.. steps.Select(step => step.Path)], Command = command });

        foreach (var pushed in pushes.GroupBy(placed => placed.Step.Remote ?? checkout.Remote, StringComparer.Ordinal))
        {
            if (pushed.Key is not { } remote || checkout.NotARemote(remote) is not null)
            {
                var why = pushed.Key is { } named ? checkout.NotARemote(named) : checkout.NoRemote;

                Lacks(HarnessExit.Refused, steps => $"{Steps(steps)} cannot push: {why}", [.. pushed]);
                continue;
            }

            if (checkout is { Head: { } head, Branch: { } branch })
            {
                await AskAsync(remote, head, branch, [.. pushed]).ConfigureAwait(false);
            }
        }

        if (requests.Count == 0)
        {
            return findings;
        }

        if (checkout.Forge is not { } forge)
        {
            Lacks(HarnessExit.Refused, steps => $"{Steps(steps)} cannot open a pull request: {checkout.NotOnForge}", requests);
            return findings;
        }

        if (checkout.BaseBranch(pullRequestBase) is null)
        {
            Lacks(HarnessExit.Refused, steps => $"{Steps(steps)} cannot tell the branch the pull request goes to: no step names a base, and remote '{checkout.Remote}' names no default branch here", requests, $"git remote set-head {checkout.Remote} --auto");
        }

        if (!gh.IsThere())
        {
            Lacks(HarnessExit.ToolMissing, steps => $"{Steps(steps)} cannot open a pull request: gh, which opens it, is not on this machine's PATH. Install it from https://cli.github.com", requests);
        }
        else if (checkout.Branch is { } from && checkout.BaseBranch(pullRequestBase) is { } to)
        {
            var at = await sshHosts.DialedAsync(forge, context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);

            try
            {
                // The very question the step asks first: it takes gh there, signed in to that host, and let into that repository.
                _ = await publisher.FindPullRequestAsync(context.Layout.MainHarnessDirectory, new GitPullRequestTarget(at.Repository, to, from), limit: null, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                if (GhProcess.Unreached(unread))
                {
                    Found(ReadinessKind.Unknown, HarnessExit.Incomplete, $"whether {Steps(requests)} can open a pull request could not be asked of {at.Host}: {Said(unread.Message)}", requests);
                }
                else
                {
                    Lacks(HarnessExit.Refused, steps => $"{Steps(steps)} cannot open a pull request: gh, asked for those of {at.Repository}, was refused: {Said(unread.Message)}", requests, $"gh auth login --hostname {at.Host}");
                }
            }
        }

        return findings;

        // What git or gh said, over however many lines, as one clause.
        static string Said(string words) => ReportText.Clause(string.Join(' ', words.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));

        static string Steps(IReadOnlyList<FlowScope.Placed> steps) => ReportText.Listed(steps.Select(step => $"step '{step.Path}'"), "and");

        // The remote is read first: one that cannot even be read says nothing of the right to push, for the network may be away.
        async Task AskAsync(string remote, string head, string branch, IReadOnlyList<FlowScope.Placed> steps)
        {
            var tree = context.Layout.MainCheckoutRoot;

            try
            {
                _ = await publisher.HeadsAsync(tree, remote, cancellationToken).ConfigureAwait(false);

                if (await publisher.PushRefusedAsync(tree, remote, head, branch, cancellationToken).ConfigureAwait(false) is { } refused)
                {
                    Lacks(HarnessExit.Refused, those => $"{Steps(those)} cannot push: remote '{remote}' answered, when asked, that it would not take the branch '{branch}': {Said(refused)}", steps);
                }
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                Found(ReadinessKind.Unknown, HarnessExit.Incomplete, $"whether {Steps(steps)} can push could not be asked of remote '{remote}': {Said(unread.Message)}", steps);
            }
        }
    }
}

/// <summary>What a look before a start found.</summary>
/// <param name="Run">The name the run would have.</param>
/// <param name="Findings">Every finding, in the order the start weighs them.</param>
/// <param name="Named">The lists a finding names part of, each whole, by its name in a run's document.</param>
public sealed record StartReadiness(string Run, IReadOnlyList<ReadinessFinding> Findings, IReadOnlyDictionary<string, IReadOnlyList<string>> Named);
