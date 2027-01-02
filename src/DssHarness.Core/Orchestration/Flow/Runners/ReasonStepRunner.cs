using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Secrets;

using DssHarness.Core.Worktrees;
namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The <c>reason</c> step: the agent a reason step is given, made where the step names none (a read-only agent, its tree
/// made by the one making of every agent's - <see cref="CreateAgentRunner.MakeAsync"/> over the one verb that makes agents -
/// and brought to the main checkout's HEAD, or to the commit the step names, as each step that works as it starts,
/// <see cref="CreateAgentRunner.ReadyAsync"/>), and its step worked
/// through <see cref="IAgentRunner"/> - the definition it works by read where the chain of work it goes on with began
/// (<see cref="ResumeChain.Root"/>), the step's model resolved with that definition below its own, its order, workspace,
/// ground and mask built as every launch builds them (<see cref="ReasonLaunch"/>), its prompt as the engine filled it
/// with its skills handed over, the work it goes on with rendered as its continuation record, and its going on by the
/// client's kind (the stored conversation handed, or a rendered launch: <see cref="AgentRunner"/> owns which).
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record, and guards the repository's key-spend record across runs.</param>
/// <param name="create">Makes the read-only agent a step that names none is given, and brings its tree to the main checkout's HEAD, or to the commit the step names, as each step that works as it starts.</param>
/// <param name="runner">Works the step, whatever the client is.</param>
/// <param name="fileSystem">The file system the step's files are read on.</param>
/// <param name="keys">The slot the entry's keys are read from.</param>
/// <param name="gh">Runs <c>gh</c>, for a web-search source the machine's login reads.</param>
/// <param name="harnessOutput">Writes output the copies of a continuation record name.</param>
/// <param name="clock">Tells the week a balanced key's spend is counted for, and when the machine's gh login's expiry has come.</param>
/// <param name="isolation">Decides the operating system's isolation the step's agent runs under.</param>
/// <param name="gitClient">
/// Asks git, for the paths an agent's worktree holds that no fold has taken, and for what it holds untracked as a step whose
/// writes narrow it first starts (<see cref="AgentStepStart"/>).
/// </param>
/// <param name="local">Finds the copies hosts keep in an agent's worktree, which are none of the paths it changed.</param>
/// <param name="slices">Tells a step that stands in a work item of the other slices at work.</param>
/// <param name="notes">Sends the notes of a step that writes its work item's code to the other slices.</param>
/// <param name="sshHosts">Says where ssh takes the push of a submodule a person is asked of.</param>
/// <param name="updates">Makes the Claude Code a run needs ready, where the step's order holds the client that starts one.</param>
/// <param name="graphService">
/// The one graph service every graph is read and written by, for the step's serving of the run's graph; null where none is
/// given, and no step is served, as where no <paramref name="itemChanges"/> is.
/// </param>
/// <param name="graphClock">Times the graph tool's searches; the machine's clock where none is given.</param>
/// <param name="graphSyncs">
/// The engine's own syncs of a run's graph, for the view of a reader's own tree once it is brought to the main checkout's
/// HEAD or the commit its step names, or found as the attempt an answer goes on with left it
/// (<see cref="FlowGraphSyncs.ReadiedAsync"/>); null where none is given, and no such view is synced.
/// </param>
/// <param name="itemChanges">What the step's work item changed itself, for a pack that starts from it; given with <paramref name="graphService"/>.</param>
/// <param name="issues">Gives a step that files issues those the repository keeps for later; null where none is given, and no step is.</param>
/// <param name="legTools">Builds the leg tools the step's agent is given where the repository declares legs and the agent runs.</param>
public sealed class ReasonStepRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    OrchestrationStore store,
    CreateAgentRunner create,
    IAgentRunner runner,
    IFileSystem fileSystem,
    AgentKeyStore keys,
    GhProcess gh,
    Output.IHarnessOutput harnessOutput,
    TimeProvider clock,
    Agents.Isolation.IAgentIsolation isolation,
    FlowLegTools legTools,
    Git.IGitClient gitClient,
    Sync.LocalSyncTransport local,
    FlowSliceLook slices,
    FlowNoteSender notes,
    Git.SshHostNames sshHosts,
    ClaudeCodeUpdateService? updates = null,
    Codebase.ICodebaseGraphService? graphService = null,
    TimeProvider? graphClock = null,
    FlowGraphSyncs? graphSyncs = null,
    ItemChanges? itemChanges = null,
    FlowIssues? issues = null) : IFlowStepTypeRunner, IFlowHandoffRunner
{
    /// <inheritdoc/>
    public string Type => "reason";

    /// <summary>What <paramref name="work"/> makes, the run told that the step waits <paramref name="on"/> while it is made, however it ends.</summary>
    private static async Task<T> ToldAsync<T>(FlowStepRun run, string on, Func<Task<T>> work)
    {
        run.Events.Held([on], []);

        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            run.Events.Held([], []);
        }
    }

    /// <summary>
    /// The red legs of <paramref name="agent"/>'s newest red build or test (<see cref="FlowRunHeld.NewestRedLegsOf"/>), each
    /// as the step's conversation is handed it (<see cref="RedHands.Legs"/>), what its record says is not read of one
    /// (<see cref="AgentRedLeg.Unread"/>) said on the step too, as its warning: for the record of the attempt's
    /// <paramref name="own"/> work, or of the work it goes on with.
    /// </summary>
    private IReadOnlyList<AgentRedLeg> RedLegsOf(FlowStepRun run, OrchestratorLayout layout, string agent, AgentPolicyGround ground, bool own)
    {
        if (run.Held.NewestRedLegsOf(agent) is not { Count: > 0 } red)
        {
            return [];
        }

        var legs = HandsOf(run, layout, agent, ground).Legs(red, agent, own);

        foreach (var leg in legs)
        {
            if (leg.Unread is { } unread)
            {
                harnessOutput.Warn("reason", $"'{run.Spelling}', of the red leg '{leg.Leg}' it goes on with: {unread}.");
            }
        }

        return legs;
    }

    /// <summary>
    /// The step's look at issues: the run's own (<paramref name="held"/>), then those the repository keeps for later where
    /// the step files them (<paramref name="kept"/>); null where it has neither.
    /// </summary>
    private static Func<string?, CancellationToken, Task<IReadOnlyList<string>>>? SearchOf(Func<string?, CancellationToken, Task<IReadOnlyList<string>>>? held, IAgentIssues? kept)
        => kept is null
            ? held
            : async (text, cancellationToken) =>
            [
                .. held is null ? [] : await held(text, cancellationToken).ConfigureAwait(false),
                .. await kept.LinesAsync(text, cancellationToken).ConfigureAwait(false),
            ];

    /// <summary>
    /// What is found wrong with the step's answer for its agent to put right in its own conversation: what the checks that read
    /// it find (<paramref name="found"/>), why the run could not act on it (<see cref="FlowStepRun.AnswerRefused"/>), and, of a triage that asks a person about its issue, why the issue could not be filed
    /// were the person to answer so (<see cref="FlowStepRun.MayFile"/>), by the registries' own door - the last two of an answer that reads alone. Null where nothing judges it.
    /// </summary>
    private static Func<AgentOutputJudged, Task<IReadOnlyList<string>>>? CorrectionsOf(
        FlowStepRun run,
        Func<AgentOutputJudged, Task<IReadOnlyList<string>>>? found,
        IAgentIssues? registries,
        CancellationToken cancellationToken)
    {
        var mayFile = registries is null ? null : run.MayFile;
        var refused = run.AnswerRefused;

        return mayFile is null && refused is null
            ? found
            : async answer =>
            [
                .. found is null ? [] : await found(answer).ConfigureAwait(false),
                .. refused is null || answer.Unread.Count > 0 ? [] : await refused(answer.Output, cancellationToken).ConfigureAwait(false),
                .. mayFile is null || answer.Unread.Count > 0 ? [] : await RefusedOf(mayFile(answer.Output), registries!, cancellationToken).ConfigureAwait(false),
            ];
    }

    /// <summary>Why each of <paramref name="issues"/> could not be filed, naming the member of the answer it stands under where that answers for several.</summary>
    private static async Task<IReadOnlyList<string>> RefusedOf(IReadOnlyList<(string? Member, FlowIssueToFile Issue)> issues, IAgentIssues registries, CancellationToken cancellationToken)
    {
        List<string> found = [];

        foreach (var (member, issue) in issues)
        {
            found.AddRange((await registries.RefusalsAsync(issue.Filed, cancellationToken).ConfigureAwait(false))
                .Select(refused => $"{(member is null ? string.Empty : $"$.output.{member}: ")}the issue could not be filed as you word it, were the person to answer file - its problem is your description, and what remains your solution: {refused}"));
        }

        return found;
    }

    /// <summary>How the conversation of the step working as <paramref name="agent"/> is handed red entries.</summary>
    private RedHands HandsOf(FlowStepRun run, OrchestratorLayout layout, string agent, AgentPolicyGround ground)
        => new(fileSystem, platform, layout, layout.InstanceDirectory(fileSystem, run.Instance, agent), ground);

    /// <summary>
    /// Works the step: the agent made where the step names none, the request resolved - the definition read, the model
    /// resolved, the order built, the prompt filled and its skills handed over - and the run's answer mapped to the
    /// step's own ending.
    /// </summary>
    /// <param name="run">The step, the instance, the run it belongs to and what the engine read for it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <remarks>
    /// What the machine does not answer before a launch of the attempt begins - git, or a program it has no room to start -
    /// is tried again by the engine, which waits as the retry table says and keeps the wait in the run's records: a runner
    /// waits nowhere. Where no launch of the attempt ever began it is a new attempt (<see cref="FlowStepResult.NothingBegan"/>).
    /// An attempt that goes on with an answer has its conversation, which a new attempt would begin again and pay again: the
    /// engine runs the same one (<see cref="FlowStepResult.GoesOn"/>). One that fails there by anything but that conversation's
    /// own records keeps the answer too, for the attempt that runs it again (<see cref="FlowStepResult.KeepsItsAnswer"/>): whatever
    /// was raised, a file's failure and a defect of this tool's among them, for the answer is paid for whoever is at fault.
    /// </remarks>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var launched = new Launched();
        var goesOn = run.Answers.Any(run.Holds);
        FlowStepResult result;

        try
        {
            result = await RunAskedAsync(run, launched, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception raised) when (!launched.Began && (goesOn
            ? !cancellationToken.IsCancellationRequested && !KnownCauses.Stopped(raised)
            : (KnownCauses.Answerable(raised) || raised is ProgramStartException) && EndingOf(raised) is not null))
        {
            result = EndingOf(raised) is { } ending ? FlowStepResult.Refused(ending) : FlowStepResult.Raised(raised);
        }

        return launched.Began || result.Passed ? result
            : result.HeldBy is not null ? result with { NothingBegan = true, KeepsItsAnswer = goesOn }
            : result.NotAnswered ? goesOn ? result with { GoesOn = true } : result with { NothingBegan = true }
            : goesOn && !launched.ReadsItsConversation ? result with { KeepsItsAnswer = true }
            : result;
    }

    /// <summary>What <paramref name="raised"/> ends the step with where the machine did not answer, or another process's launch keeps a git of it from running; null for any other.</summary>
    private static HarnessException? EndingOf(Exception raised)
        => Unanswered.Ending(raised) ?? (Git.LaunchHold.Of(raised) is null ? null : raised as HarnessException);

    /// <summary>
    /// Names this attempt in the record of <paramref name="agent"/> as the one its tree stands for, once a launch began on the
    /// message that says it was brought there again. Where the record cannot be read or written the work it answered stands,
    /// and what comes of it is said here.
    /// </summary>
    private void Told(OrchestratorLayout layout, string agent, FlowStepRun run)
    {
        try
        {
            store.UpdateAgent(layout, agent, current => current with { ReadiedFor = CreateAgentRunner.ReadiedFor(run) });
        }
        catch (Exception unwritten) when (KnownCauses.Unplaced(unwritten))
        {
            harnessOutput.Warn(Type, $"'{run.Spelling}': that the tree of its agent '{agent}' stands for this attempt could not be written, so another answer in it brings the tree there again: {ReportText.Sentence(unwritten.Message)}");
        }
    }

    /// <summary>Has the agents that share a task begin after the first of them on a model.</summary>
    private readonly SharedTasks _sharedTasks = new(clock);

    /// <summary>Whether a launch of the attempt began in one run of it.</summary>
    private sealed class Launched
    {
        /// <summary>One began: its client was asked, and what the run ends in is its own.</summary>
        public bool Began { get; set; }

        /// <summary>The records of the conversation it goes on with are read: what fails then fails each attempt that goes on with them.</summary>
        public bool ReadsItsConversation { get; set; }
    }

    /// <summary>The step's work, once (<see cref="RunAsync"/>).</summary>
    private async Task<FlowStepResult> RunAskedAsync(FlowStepRun run, Launched launched, CancellationToken cancellationToken)
    {
        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var files = WorkflowNamedFiles.OfRun(fileSystem, platform.PathComparison, layout);
        var launch = new ReasonLaunch(fileSystem, keys, updates, isolation);

        var promptFile = run.Step.Prompt;

        if (promptFile is null || run.Prompts?.TryGetValue("prompt", out var readPrompt) is not true)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' is a reason step whose prompt file '{promptFile ?? "none"}' the engine did not read for it");
        }

        // The agent the step works as: the one its `in` names or the work it goes on with - or the engine's own
        // read-only one, made here where the step names none. The engine names that one for the step before it runs and
        // stores it as the agent it works in, so its name on the run says which agent is to be made - and an agent
        // already live (an earlier attempt of this visit made it, or a visit before it) is never made again, the making
        // answering it as already made.
        if (run.Made is { } own && string.Equals(run.WorksAs, own.Name, StringComparison.Ordinal))
        {
            var making = await create.MakeAsync(run, readsOnly: true, cancellationToken).ConfigureAwait(false);

            if (!making.Passed)
            {
                return making;
            }
        }

        if (run.WorksAs is not { } agent)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' is a reason step that names no agent, and the engine named none for it");
        }

        if (store.ReadAgent(layout, agent) is not { State: AgentStates.Live } agentRecord)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"agent '{agent}' of '{place.Run}' is not live, and the step cannot work as it");
        }

        // An agent that only reads works in a tree of its own that is exactly what the main checkout committed as the step
        // starts - or the commit the step's commit names - each attempt of its first step and of every one that goes on with
        // its work: brought to the main checkout's HEAD, or to that commit, now, whatever it wrote there before discarded,
        // and made where it is not there, before anything of the step reads it. An attempt that goes on with an answer in
        // its own conversation - a person's, a limit's more or compact - is the same start going on, and finds the tree as
        // its attempt left it: save where the agent's record names another attempt as the one its tree was last brought
        // for - another step working as the agent started while this one waited, for a step that waits on its answer holds
        // no tree - or names none, as a record an older tool wrote does. Then the tree is brought there again, as the start
        // brings it, and the agent is told so in the message it goes on with: what it wrote there is gone. A start whose
        // record names this very attempt finds its tree made for it a moment ago, where its step reads, by the making
        // above (CreateAgentRunner.MakeAsync) - an attempt starts once - and brings it nowhere again.
        var goingOn = GoingOnOf(run);
        string? broughtAgain = null;
        string? movedTo = null;

        if (agentRecord.Reads && agentRecord.ReadiedFor != CreateAgentRunner.ReadiedFor(run))
        {
            var stoodAt = agentRecord.Base;

            if (await create.ReadyAsync(run, agent, named: goingOn is null, cancellationToken).ConfigureAwait(false) is { } unready)
            {
                return unready;
            }

            agentRecord = store.ReadAgent(layout, agent)!;

            // Whether the files are still those the work before read: an attempt after the first is never sure of it, for the
            // one before it may have been cut off once it had moved them.
            movedTo = goingOn is not null || run.Attempt > 1 || !string.Equals(stoodAt, agentRecord.Base, StringComparison.Ordinal) ? agentRecord.Base : null;

            if (goingOn is not null)
            {
                // Its record names nobody until a launch began on the message that says so (Told): a try the machine did not
                // answer before that, in whichever session, brings the tree again and says it again.
                broughtAgain = TreeBroughtAgain(run.Step.Commit, agentRecord.Base!);
            }
        }

        // A reader's tree holds what the commit it was brought to holds, not what the main checkout does - and, for an attempt
        // an answer goes on with, what that attempt wrote there since: its own view is the one the step is served, synced now
        // that the tree stands where the step reads it - the step's start came before.
        if (graphSyncs is not null && FlowGraphSyncs.ViewsOwnTree(agentRecord, run.Step))
        {
            await graphSyncs.ReadiedAsync(run, agent, cancellationToken).ConfigureAwait(false);
        }

        if (AgentProviders.Resolve(context.Config) is not { Providers: { } providers })
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "the configuration's agent providers do not resolve, and the step has no model to run on");
        }

        // The step the work it goes on with began with - itself, where it begins its own - whose agent definition, client,
        // tier, model, writes and web search it works with: a step that goes on with another's work is the same agent
        // going on, and names none of them. The definition, read as the definition's check reads it, is the one the step
        // works by everywhere: its system prompt sent as written, its capabilities, restrictions and writes on the
        // ground, its limits, and the level below the step's own for the model, the effort and the client.
        var root = ResumeChain.Root(place.Definition, run.DeclaredIn(place.Definition), run.Step);
        var definition = DefinitionOf(files, context.Layout, root.WorkflowOf ?? place.Definition.Name, root.Agent);
        var step = ReferenceEquals(root, run.Step) ? run.Step : run.Step with { Writes = root.Writes };

        var resolution = AgentResolution.Of(providers, root.Tier, root.Model, run.Step.Effort, run.Step.EffortByModel, root.Client, definition);

        if (resolution is null)
        {
            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.ConfigInvalid,
                $"'{run.Spelling}' has no model to run on: name a tier or a model on the step, or a tier under defaults.agentTier");
        }

        // The running order: the resolution's entries with their credentials, and - where the configuration balances
        // a provider's keys by what each spent - each model's keys in the order of least spent in the last seven days,
        // whatever tier, model, step, run or side-task spent it, ties in the list's order. The key is chosen when the
        // step starts and kept for it; what each entry spends is recorded for the next step's choice.
        var spend = new AgentKeySpend(fileSystem, store, clock);
        var spent = context.Config.BalanceKeyUsage == true ? spend.Spent(context.Layout) : null;

        // A key a provider refused to an earlier step of this session of the run is passed over, never asked again.
        var refusedKeys = new FlowRefusedKeys(fileSystem, store, clock);
        var holder = store.ReadOwner(layout);
        var order = launch.Order(providers, resolution, context.Layout, spent, refusedKeys.Of(layout, holder));

        // Where the order holds the client that starts a program, the program is found ready here - installed and
        // brought up to date where it must be - and the run starts what was found, never a launcher of its own: a
        // program not ready refuses the step where the entry that would serve first needs it, and where only a
        // fallback does, the order the step runs by passes that fallback over, the finder's words as why.
        var program = await launch.ProgramAsync(context.Layout, providers, order, ClaudeCodeAsker.Run($" (step '{run.Spelling}')"), change: true, cancellationToken).ConfigureAwait(false);

        if (program.Refusal is { } notReady)
        {
            return FlowStepResult.Ended(passed: false, notReady.ExitCode, notReady.Message);
        }

        order = program.Order;

        var workspace = launch.Workspace(agentRecord, context.Layout, layout.AgentPlaceAt(fileSystem, agent).WorkDirectory, layout, store.MadeAt(layout));

        // An older issue an agent reported whose evidence cites red tests is asked of no model before the engine has run those
        // tests on the run's base commit, which the triage's tree is: none red there, and the issue is none.
        ReportedReds? reported = null;

        if (goingOn is null && run.Issue is { Cited: { Count: > 0 } cited } told && workspace.Worktree is { } atBase && place.StartCommit is { } baseCommit && agentRecord is { Reads: true } && string.Equals(agentRecord.Base, baseCommit, StringComparison.Ordinal))
        {
            var directory = layout.InstanceDirectory(fileSystem, run.Instance, agent);

            reported = await ReportedReds.FindAsync(
                fileSystem,
                directory,
                baseCommit,
                cited,
                (records, asks, skipBuild, token) => legTools.AgainAsync(
                    new FlowStepLegsRequest(context.Config, context.Layout.MainCheckoutRoot, atBase, directory, records, RedLogs: false, $"'{run.Spelling}'", Type),
                    FlowUse.PriorityOf(place.Definition, run.DeclaredIn(place.Definition)),
                    asks,
                    skipBuild,
                    new LegStepRunner.StepWatch(run.Events, letsTheTreeGo: false, tellsPlaces: false), token),
                cancellationToken).ConfigureAwait(false);

            if (reported.FallsAway)
            {
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: reported.Answer(told));
            }
        }

        // Its tree holds the submodules its commit records, but for one the main checkout has nothing to lend of.
        var (submodules, empty) = workspace.Worktree is { } itsTree && agentRecord.Base is { } itsCommit
            ? await new AgentSubmodules(gitClient, fileSystem).InTreeAsync(workspace.MainCheckout, itsTree, itsCommit, cancellationToken).ConfigureAwait(false)
            : ([], []);

        var sources = Web.Search.WebSearchSources.Of(context.Config, Web.Search.WebSearchKinds.OfThisBuild);

        // The step's search names what it asks: an edit of the configuration that takes a source it names away refuses
        // the step's start with V55's words, as a configuration that no longer reads does - the step does not start on
        // it, and the run goes on once the configuration names the source again or the step's search names what reads.
        if (sources.ListProblems(root.Search, new Said(() => $"the search of '{run.Spelling}'"), new Said(() => $"'{run.Spelling}' searches")) is [_, ..] noLongerReads)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, string.Join("; ", noLongerReads));
        }

        var (webSearch, webMask, logins) = await WebSearchOf(context, providers, sources, root, cancellationToken).ConfigureAwait(false);

        // What the step's agent is handed to read - its skills, its continuation record's copies - the tool writes in the
        // launch's own directory, which no command of the agent's writes, and the agent reads as a root of its own.
        var handed = OrchestratorLayout.HandedDirectory(layout.InstanceDirectory(fileSystem, run.Instance, agent));
        var ground = AgentStepGround.Of(
            context.Config,
            definition,
            step,
            workspace,
            webSearch is not null,
            await launch.HiddenAsync(context.Config, context.Layout, cancellationToken).ConfigureAwait(false),
            handed: handed,
            earlierVisits: VisitsFolderOf(run, place.Definition, layout, agent));

        // What an agent whose work is folded wrote in one would be lost, for no fold takes it: refused as it is asked. The tree of
        // an agent that only reads is its scratch, folded by nobody.
        // But one the paths the step may write name is changed by its work, as the plan said: the agent's record is told before
        // the agent starts, so whatever weighs or folds what it wrote there takes it (AgentRecord.Mends).
        if (!workspace.OnlyReads && submodules.Count > 0)
        {
            // One that is empty there holds nothing to change: its directory is git's own placeholder.
            var before = agentRecord.Mends ?? [];
            var named = SubmoduleMends.Of(ground.Writes ?? [], submodules).Where(submodule => SubmoduleMends.May(context.Config.Submodules, submodule) && fileSystem.StandsAtNameOrUnlooked(Path.Combine(workspace.Worktree!, submodule, DssHarness.Core.Git.GitFile.Name)));
            IReadOnlyList<string> mends = [.. before.Union(named, StringComparer.Ordinal).Order(StringComparer.Ordinal)];

            if (mends.Count > before.Count)
            {
                // Asked of a person before anything is written there, where none approved it: a later round's work, the recovery's or a plan update's may name a submodule
                // the approved plan did not.
                var asks = await SubmoduleBranches.UnapprovedAsync(run.Approved, gitClient, workspace.MainCheckout, SubmoduleMends.WithThoseAround([.. mends.Except(before, StringComparer.Ordinal)], submodules), platform, sshHosts, cancellationToken).ConfigureAwait(false);

                if (asks.Count > 0)
                {
                    var many = new List<string>();

                    foreach (var asked in asks)
                    {
                        var at = Path.Combine(workspace.MainCheckout, asked.Path);

                        if (await SubmoduleBranches.NotOneRepositoryAsync(gitClient, at, await SubmoduleBranches.CheckoutAsync(gitClient, at, platform, cancellationToken).ConfigureAwait(false), platform, sshHosts, cancellationToken).ConfigureAwait(false) is { } why)
                        {
                            many.Add($" Put this right before you answer {FlowQuestions.Yes}, for nothing is committed or pushed in '{asked.Path}' before: {why}.");
                        }
                    }

                    return new()
                    {
                        Asked = new FlowQuestion(
                            FlowQuestions.Submodule,
                            FlowQuestions.Submodule,
                            run.Instance,
                            $"'{run.Spelling}' is to change {(asks.Count == 1 ? "a submodule" : "submodules")} no person approved that this run changes: {string.Join("; ", asks.Select(one => one.Said))}. "
                                + $"With yes, each gets a branch and a pull request of its own there. {PlanSubmodules.Written}{string.Concat(many)}",
                            FlowQuestions.OptionsOf(FlowQuestions.Submodule, run.Step)) { Approves = new([FlowQuestions.Yes], asks) },
                        Passed = false,
                        Exit = HarnessExit.Refused,
                    };
                }

                agentRecord = store.UpdateAgent(layout, agentRecord.Name, current => current with { Mends = mends });
            }

            string Whole(string submodule) => Path.GetFullPath(Path.Combine(workspace.Worktree!, submodule));
            ground = ground with { Submodules = [.. submodules.Except(mends, StringComparer.Ordinal).Select(Whole)], MendedSubmodules = [.. mends.Select(Whole)] };
        }

        // A step's writes are read against the run's start tree, as the plan's check, the holds and the folds read theirs:
        // never the worktree, which the run's own folds rewrite.
        if (ground.Writes is not null)
        {
            ground = ground with { WritesTree = place.Directories };
        }

        // What the step's worktree held untracked as the step first started, where its writes narrow what it writes there:
        // read from the step's directory where its first start wrote it, else taken now, before its agent is started - so a
        // path its own commands made since, and only such a path, is one it may take back whatever its writes say.
        try
        {
            ground = ground with
            {
                StepStart = await AgentStepStart.OfAsync(
                    fileSystem,
                    gitClient,
                    ground,
                    workspace.Worktree,
                    layout.InstanceDirectory(fileSystem, run.Instance, agent),
                    platform.PathComparison,
                    cancellationToken).ConfigureAwait(false),
            };
        }
        catch (HarnessException untold) when (KnownCauses.Answerable(untold))
        {
            return FlowStepResult.Refused(Unanswered.Ending(untold) ?? untold, $"'{run.Spelling}' does not start: what its worktree held untracked as the step began cannot be told, so nothing the step makes could be told apart: {ReportText.Sentence(untold.Message)}");
        }

        // What a program of an attempt a kill cut off changed outside the step's paths is put back before anything goes on there.
        var beyond = ground.StepStart is { } stood
            ? new WritesOutside(fileSystem, gitClient, clock, layout.InstanceDirectory(fileSystem, run.Instance, agent), stood, new AgentPolicy(fileSystem, platform, ground))
            : null;
        await PutBackAsync(ends: false).ConfigureAwait(false);

        async Task PutBackAsync(bool ends)
        {
            if (beyond is null)
            {
                return;
            }

            try
            {
                if (await (ends ? beyond.EndAsync() : beyond.AgainAsync(agent is null ? null : store.ReadSeed(layout, agent))).ConfigureAwait(false) is { } left)
                {
                    harnessOutput.Warn(Type, $"'{run.Spelling}': {left}.");
                }
            }
            catch (Exception untold) when (KnownCauses.Unplaced(untold))
            {
                harnessOutput.Warn(Type, $"'{run.Spelling}': what a program of its agent's changed outside the paths it writes could not be put back now: {ReportText.Sentence(untold.Message)}");
            }
        }

        // The operating system's isolation the launch runs under, decided before anything of the step is handed over: a
        // launch that starts Claude Code's process starts it inside the mechanism, or with none where this machine has
        // none - said as the launch starts, under either mode, for nothing it writes is built, tested or run without one
        // under required; one on an API client starts none, and nothing is probed.
        using var isolated = await launch.IsolationAsync(context.Config, ground, context.Layout, layout.InstanceDirectory(fileSystem, run.Instance, agent), order, cancellationToken).ConfigureAwait(false);

        // The policy the step runs under, kept in its records as the configuration stood when it started: the agents'
        // configuration is read when each step starts, as its prompts are, so an edit of config.json - a side-task's
        // among them - reaches the steps that start after it and never one under way.
        KeptPolicy(fileSystem, layout, run.Instance, agent, ground, webSearch, order);

        // A compaction reduces the attempt's whole conversation, which its stream is read whole for, its own work: the first
        // message of the new conversation is its record, and the prompt is sent only where it comes to none.
        AgentCompacted? compaction = null;

        if (goingOn is { Compact: true })
        {
            IReadOnlyList<AgentEvent> stream;
            launched.ReadsItsConversation = true;

            try
            {
                stream = StreamOf(layout, agent, run.Instance);
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                return FlowStepResult.Refused(unread);
            }

            compaction = CompactedFrom(
                stream,
                run.GoesOnFrom ?? run.Attempt,
                run.Attempt,
                context,
                ground,
                Agents.Runtime.KeptResults.Of(fileSystem, layout.InstanceDirectory(fileSystem, run.Instance, agent)),
                workspace is { Worktree: not null, OnlyReads: false } ? await ChangedPathsOfAsync(layout, agent, context, cancellationToken).ConfigureAwait(false) : null);
            launched.ReadsItsConversation = false;
        }

        // The red entries the prompt hands, told as this step may be told them - which its policy, read here, decides: each log
        // named as the step reaches it, or by nothing and its text with it - and the digest of each whole under the id the prompt
        // names it by, before an agent that may ask for one is launched. An attempt that goes on in its own conversation, or
        // in one begun from its compaction, is sent no prompt, and is handed nothing again: what it holds is what its prompt
        // handed it, whatever became since of the records that was read from.
        IReadOnlyList<string> unreadReds = [];

        if (goingOn is null or { Prompt: null })
        {
            var hands = HandsOf(run, layout, agent, ground);
            run = hands.Told(run);
            readPrompt = run.Prompts!["prompt"];
            unreadReds = compaction is null ? hands.Keep(run.RedReads) : [];
        }

        // The prompt with each skill it names handed over: the folder copied into what the step's agent is handed, the
        // block put in the prompt's place, and what cannot be handed refused here - the step-start half of the skill's
        // failing loud twice, held to the capabilities the agent's own ground gives it. The resume prompt, where the
        // step goes on with earlier work and names one, in its place. An attempt that goes on with an answer - a
        // person's answer to what its agent asked, a limit's `more` or `compact` - sends the answer as its message in
        // the attempt's own conversation instead, and no skill is handed again.

        // The prompt the attempt sends: an answer that goes on with this attempt sends its own message - the person's
        // words, or what a granted bound tells the agent - in the attempt's own conversation; a compaction sends the
        // engine's record as the run's first message and the filled prompt stands for the files that read it; every
        // other start fills the step's prompt, the resume prompt - what a step that goes on with earlier work is asked
        // with when it runs again - only where earlier work there is: its own attempt before this one, the work its
        // conversation goes on with (FlowStepRun.GoesOnWith), or a handoff. A step that resumes its own work is asked with
        // its prompt the first time it runs, whatever steps it depends on.
        IReadOnlyList<FlowTemplate.Piece>? resume = null;

        if (goingOn is null && run.Step.ResumePrompt is not null && (run.Attempt > 1 || run.Handoff is not null || run.GoesOnWith is [_, ..])
            && run.Prompts.TryGetValue("resumePrompt", out var readResume))
        {
            resume = readResume;
        }

        // A run that begins a conversation of its own - a start, or a compaction's new conversation - is given the id
        // its first session begins as here, before the prompt is written, so a skill's ${CLAUDE_SESSION_ID} is that
        // session's; an answer that goes on with the attempt's own conversation keeps that conversation's.
        string filled;
        int? ownFrom = null;
        string? session = null;
        IReadOnlyList<AgentSkill> skills = [];
        var prompted = goingOn is { Compact: true } || resume is null ? "prompt" : "resumePrompt";

        if (goingOn is { Prompt: { } message })
        {
            filled = message;
        }
        else
        {
            session = Guid.NewGuid().ToString("D");

            var given = SkillBlocks(resume is null || prompted == "prompt" ? readPrompt : resume, run, root.Agent ?? agent, ground.Capabilities, workspace, handed, resolution, session);

            if (given.Refused is { } refusedSkill)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, refusedSkill);
            }

            (filled, skills, ownFrom) = (given.Prompt!, given.Skills, given.OwnFrom);

            // The prompt gives an id for each red entry's items, and reads what the step is told of the run: an id that gives
            // none, and a value told as null for what the step is not told (FlowStepRun.PromptUntold), are each said once, after
            // its words, and as the step's warning.
            filled = RedHands.Said(
                filled,
                [.. unreadReds, .. compaction is null ? run.PromptUntold.GetValueOrDefault(prompted) ?? [] : []],
                why => harnessOutput.Warn("reason", $"'{run.Spelling}': {why}"));
        }

        // A task is shared with other agents as it was filled alone: not where what this attempt goes on with stands before it.
        var asFilled = filled;

        // An attempt that goes on in a tree brought there again since it waited is told so first, before what it goes on
        // with: whatever it remembers writing there is gone.
        if (reported is not null)
        {
            filled = $"{filled}\n\n{reported.Said()}";
        }

        if (broughtAgain is not null)
        {
            filled = $"{broughtAgain}\n\n{filled}";
        }

        // The handoff the attempt is given - a stop wrote it, or a limit the attempt before this one reached - stands
        // at the head of its prompt, and is spent once a launch was begun on the prompt that holds it.
        // One a failure ended left none, and is told here, as is what a person answered this step's earlier attempts: neither is
        // in anything else the attempt is given.
        filled = WithHandoff(goingOn is null ? HandoffOf(run, movedTo) : run.Handoff, filled);

        // The step's serving of the run's codebase graph: its pack made from what the run handed the prompt, the graph tool
        // offered where its step says tools - which asks the tool's map and pack for their pages, pushed neither unless its
        // graphPromptTokens says a size for its pack - and a step at map, which has no tool, pushed the map and the pack as
        // the <repository-map> and <codebase> parts of the first message of each launch that begins a conversation of its
        // own; its view the one the engine syncs at the step's start - or, for a reader's tree brought to the commit its
        // step names, the one synced above once it stood there. A step whose mode is off is served nothing, and one
        // whose graph cannot be served goes on without it. The pack is seeded from the
        // values the prompt was filled with - the request, the work item, the upstream outputs it reads - with the
        // handoff, or from the words an answer sends, never from the template's own words: every run of the workflow is
        // given those alike, and a graph of a repository that holds a workflow's text would match them first.
        var seeds = goingOn is { Prompt: { } answered }
            ? answered
            : string.Join("\n\n", (run.Handoff is { Length: > 0 } handoff ? [handoff] : Array.Empty<string>()).Concat(run.PromptValues?.GetValueOrDefault(prompted) ?? []));
        var began = launch.Mask(context.Layout, providers, webMask);
        Execution.ILineMask? mask = began;

        // A step whose search sends the machine's gh login keeps its mask open to the login read again while it runs: a
        // token read for a host that refused the one the step began with, or for an expiry that came, is held by the mask
        // every record of the step is kept through before it is sent.
        if (webSearch is not null && logins is not null)
        {
            (webSearch, mask) = webSearch.Renewing(began, logins, context.Layout);
        }

        // The step's graph holds the read its view was made from until the step ends. What its making takes is told as the wait it is.
        using var stepGraph = graphService is null || itemChanges is null
            ? null
            : await ToldAsync(run, FlowWaits.CodebaseGraph, () => FlowStepGraph.OfAsync(
                graphService,
                itemChanges,
                store,
                fileSystem,
                platform,
                gitClient,
                graphClock ?? clock,
                harnessOutput,
                run,
                place,
                context,
                definition,
                root,
                agent,
                agentRecord,
                ground,
                seeds,
                mask,
                cancellationToken)).ConfigureAwait(false);

        // The conversation this attempt goes on with, where its answers gave it one to go on with: the session the
        // step's own stream names last, there for the handing only where the engine stored one. A client that renders
        // its conversations - Claude Code - is handed none, and the attempt's own continuation record stands in its
        // place. A compaction is the engine's reduction of the conversation so far, which every client begins a NEW
        // conversation from - the old one stays whole and is never sent again.
        // What the stream holds is read from where the answer before read it to, for the thread of the step's visits
        // (StepStreamSeen): never again whole for each answer.
        StepStreamSeen seen;
        launched.ReadsItsConversation = true;

        try
        {
            seen = goingOn is null ? StepStreamSeen.None : SeenOf(layout, agent, run);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return FlowStepResult.Refused(unread);
        }

        var conversation = goingOn is null or { Compact: true } ? null : SessionIn(seen.Session, layout, agent);
        launched.ReadsItsConversation = false;

        // An attempt that begins where the one before it was cut between an answer sent back and the next is told of both in its
        // continuation, so what that answer may leave out is kept for it too; a stream that does not read keeps nothing.
        var sentBack = seen.Given;

        if (goingOn is null && run.Attempt > 1)
        {
            try
            {
                sentBack = SeenOf(layout, agent, run).Given;
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                sentBack = null;
            }
        }

        // The calls a step's answer may cite, counted on from those of every step before it of the same agent's work, and the
        // output its citations are filled in in. A step that answers nothing cites none, and its calls carry no number.
        var output = OutputOf(files, context.Layout, run.Step.WorkflowOf ?? place.Definition.Name, run.Step, run);
        var calls = output is null
            ? null
            : NumbersOf(layout, agent, layout.InstanceDirectory(fileSystem, run.Instance, agent));

        // An answer that goes on with the step's own work is handed the record of that work, whatever conversation is
        // stored: a launch that begins a conversation of its own - the stored one cannot be handed to its client or provider,
        // a fallback among them - sends it. The continuation is made where a launch's first message sends it alone
        // (AgentPromptParts.ContinuationSent): a launch that goes on in a stored conversation, which sends none of it, writes
        // no record, copies no stream and appends no part of the step's own. A record it reads that does not read - a step's
        // before it, a line of the log of the paths changed - raises its refusal out of the agent runner, which makes it
        // before the run begins where its first launch sends it - no event, no stream and no result of the attempt - and the
        // step is refused in its words as what its run raised is (FlowStepResult.Raised), as its stream's is. A compaction is
        // the first message in its place, which the same gate keeps from making it; a step that goes on with no work is
        // handed none.
        var ownWork = goingOn is not null;
        var task = filled;
        var continuation = !ownWork && run.GoesOnWith is not [_, ..] ? null : AgentContinuationText.WhenRead(async made => ownWork
            ? await OwnWorkAsync(made).ConfigureAwait(false)
            : await ContinuationOfAsync(run, place.Definition, layout, agent, task, calls, movedTo, handed, context, ground, made).ConfigureAwait(false));

        async Task<string> OwnWorkAsync(CancellationToken made)
        {
            launched.ReadsItsConversation = true;
            var own = await OwnContinuationOfAsync(place.Definition, layout, agent, run, handed, context, ground, made).ConfigureAwait(false);
            launched.ReadsItsConversation = false;
            return own;
        }

        // The changes of the codebase the conversation this attempt goes on with is told: what its view changed since
        // what that conversation was told of it - its pack and every delta after it - and the nodes of its own pack it
        // was not given - in the one new user message, never a map or a pack again whole, for the conversation's prefix
        // is never changed.
        var codebaseChanges = conversation is null ? null : stepGraph?.ChangesSince(seen.Told);

        // The issues the repository keeps for later, given where the step the work began with files them.
        var kept = root.FilesIssues is true && workspace.Worktree is { } filesFrom ? issues?.Of(context, layout, agent, filesFrom) : null;

        // What the tree holds as a conversation begins: what that conversation's progress is measured from, once its context ends it.
        var mark = goingOn is null || compaction is not null ? await TreeMarkAsync(workspace, layout, agent, context, cancellationToken).ConfigureAwait(false) : null;

        var request = new AgentStepRequest(
            place.Run,
            agent,
            run.Instance,
            run.Attempt,
            root.Agent,
            Provider: null,
            resolution.Serving.Client,
            run.Step.Tier,
            resolution.Serving.Model,
            run.Step.Effort,
            Fallback: null,
            definition?.Prompt ?? string.Empty,
            filled,
            ResumeTemplate: null,
            workspace,
            output is null ? null : output with { Corrections = CorrectionsOf(run, output.Corrections, workspace.Worktree is { } reads ? issues?.Of(context, layout, agent, reads) : null, cancellationToken), Calls = calls, Given = new AgentAnswerGiven((System.Text.Json.Nodes.JsonObject?)DssHarness.Core.Json.JsonWalk.Copy(sentBack)) },
            Conversation: conversation,
            new AgentLimits(
                definition?.MaxTurns,
                definition?.MaxBudgetUsd,
                definition?.MaxMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
                definition?.StallSeconds,
                place.Definition.HandoffSeconds) { RunsDollars = place.Definition.Budget?.Usd is not null },
            Mask: mask)
        {
            RecordDirectory = layout.InstanceDirectory(fileSystem, run.Instance, agent),
            Ground = ground,
            OwnFrom = goingOn is null && continuation is null && definition is not null && prompted == "prompt" && ReferenceEquals(filled, asFilled) && (ownFrom is not null || SharedTasks.Shares(run.DeclaredIn(place.Definition)))
                ? ownFrom ?? filled.Length
                : null,

            // What the shipped prompts call the step's run context: whether it may ask, the legs, the anchor registry.
            RunContext = StepRunContext.Of(context.Config, output, place.Definition, empty),
            Isolation = isolated,
            Credential = order.FirstOrDefault(entry => entry.Usable)?.Credential,
            Withheld = [.. providers.Appointed().Select(appointed => appointed.Name)],
            Order = order,
            Continuation = continuation,
            WebSearch = webSearch,
            Spend = spend.RecordingIn(context.Layout),
            RefusedKeys = refusedKeys.RecordingIn(layout, holder),
            Compaction = compaction,

            // What the step falls back to where it says neither: the governing use's where one declares the key, else
            // the run's - the one rule the engine's retry table reads too.
            Retries = FlowUse.RetriesOf(place.Definition, run.DeclaredIn(place.Definition), run.Step),
            BackoffSeconds = FlowUse.BackoffSecondsOf(place.Definition, run.DeclaredIn(place.Definition), run.Step),
            Program = program.Program,
            ProgramVersion = program.Version,
            Skills = skills,
            SessionId = conversation is null ? session : null,

            // The step's codebase graph, all of it carried: whether a launch's conversation is handed is decided entry by
            // entry, so a launch that goes on with the stored conversation is told what changed and one that begins its own
            // - another client's, another provider's - is pushed what its step pushes, the map ahead of the pack
            // (AgentPromptParts.CodebaseOf), each launch's line written as it is given its first message; the graph tool
            // offered with the operations and the narrowing of reads its step says.
            Codebase = stepGraph?.Section,
            CodebaseChanges = codebaseChanges,
            Map = stepGraph?.Map,
            Graph = stepGraph?.Support,
            CodebaseGiven = stepGraph is null ? null : stepGraph.Given,

            // The run's look at the issues it holds, where the engine gives the step one - a reason step that reports
            // issues, and a triage - its agent's search_issues.
            Issues = SearchOf(run.Issues, kept),
            KeptIssues = kept,

            // The other slices at work, for a step of one: its agent's list_slices, read as it asks.
            Slices = ItemChanges.HasOwn(run.Items.Ids, run.Instance) ? token => slices.LinesAsync(place, context, run.Instance, token) : null,

            // The notes to them, for a step that writes its own slice's code: a reviewer sends none, and is given none.
            Notes = run.WritesItsItem && workspace.Worktree is { } sendsFrom ? notes.Of(place, context, run.Instance, sendsFrom) : null,
            KeepsStanding = true,
            WaitsFor = why => run.Events.Held(why is null ? [] : [FlowWaits.Launch(why)], []),
            TreeMark = mark,
            HandsOffFull = true,
            Calls = calls,

            // The leg tools, where the repository declares legs and the step's agent runs: measure, list_tests, build_leg and run_runner,
            // served on every client and each run where the agent works as a leg step's legs are - in its own tree, a
            // reader's among them; for an agent with no tree of its own, in a local copy of the main checkout, so no fold
            // in flight changes what it builds.
            Legs = await legTools.OfAsync(
                new FlowLegToolsGround(
                    context,
                    workspace.Worktree ?? place.Repository,
                    LocalCopy: workspace.Worktree is null,
                    ground,
                    layout.InstanceDirectory(fileSystem, run.Instance, agent),
                    layout.CommittedDirectory,
                    $"'{run.Spelling}'",
                    Type,
                    RedLogs: workspace.Worktree is not null)
                {
                    Scratch = workspace is { Worktree: not null, OnlyReads: true },
                    Listings = layout.ListedDirectory,
                    Priority = FlowUse.PriorityOf(place.Definition, run.DeclaredIn(place.Definition)),
                },
                cancellationToken).ConfigureAwait(false),

            // What the engine tells the attempt's agent while it works - a plan update's message into the
            // conversation, its handoff where one ends the step in order - and what a plan update that told this
            // work said, in the part of its own the attempt's first message holds.
            Handoff = run.Telling?.Handoff,
            Messages = run.Telling?.Messages,
            PlanUpdates = run.PlanTold,

            // The notes this work was given before: an answer goes on with the attempt's own record, which holds each it was sent.
            NotesBefore = goingOn is null ? run.NotesBefore : null,
        };

        // What the attempt spends is charged into its measure and the run's budget turn by turn, as its agent works,
        // at the prices of the model serving it then: the run's reserve is reached while a long attempt runs, not only
        // once it ends. The count also keeps the run's own account - what served it, the turns, the tools, the
        // compactions - which the engine adds to the attempt's entry when this run of it ends.
        var counter = new AgentRunSpend(providers, resolution.Serving.Model, run.Events, resolution.Serving.Effort);
        AgentRunResult? result = null;
        Exception? raised = null;
        var stored = false;

        try
        {
            await using var start = await _sharedTasks.StartAsync(place.Run, run.Spelling, request, counter, told => harnessOutput.Info("reason", $"'{run.Spelling}' {told.Line()}"), cancellationToken).ConfigureAwait(false);
            result = await runner.RunAsync(request, start.Events, cancellationToken).ConfigureAwait(false);

            stored = await ReadItsEndAsync(result, run, layout, agent, workspace, context, counter, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A stop, the step's time limit, a handoff past its bound, a refusal, a defect: what the run raised is answered
            // here, as the engine answers what a runner raises, for what its attempt made before it to go with it.
            raised = counter.Began ? ex : Unanswered.Ending(ex) ?? ex;
        }

        await PutBackAsync(ends: true).ConfigureAwait(false);
        launched.Began = counter.Began;

        if (run.Handoff is not null && counter.Began)
        {
            // A launch began, so the prompt that holds the handoff is on the disk and was given: the handoff is spent,
            // whether its run answered or raised - the attempt after it is told what this one did, never the same handoff
            // again in its place. A run no launch of which began, however it ended, leaves it standing for that attempt.
            run.Events.HandoffTaken();
        }

        if (run.PlanTold is not null && counter.Began)
        {
            // A launch began on the prompt whose first message holds what plan updates told this work: the engine records
            // them told the step in a prompt, on its loop - never where no launch began, for no prompt was sent then.
            run.Events.PlanToldTaken();
        }

        if (counter.Began && broughtAgain is not null)
        {
            Told(layout, agent, run);
        }

        // The step's graph, where it was given one, ends with the step, whatever its run came to: its working set written
        // beside its output, the seeds of the packs of the steps after it, and its figures gathered for its record. A place
        // met there hides nothing of how the run ended - what it raised, or the result it answered.
        JsonObject? graphUse = null;
        Exception? met = null;

        try
        {
            // A run that was stopped takes in nothing more: the next step of its tree compares all of it as it begins.
            if (stepGraph is not null && !cancellationToken.IsCancellationRequested)
            {
                await stepGraph.UpToDateAsync(cancellationToken).ConfigureAwait(false);
            }

            graphUse = stepGraph?.Ended(graphService!, fileSystem, platform.PathComparison, layout);
        }
        catch (Exception ex)
        {
            met = ex;
        }

        var ended = (raised, met) switch
        {
            ({ } ending, { } beside) => FlowStepResult.Raised(KnownCauses.BesideFailure(ending, beside)),
            ({ } ending, null) => FlowStepResult.Raised(ending),
            (null, { } after) => MetAfter(Answered(), after),
            _ => Answered(),
        };

        FlowStepResult Answered()
            => Ended(
                result!,
                run.Spelling,
                stored,
                evidence => ReportedReds.CitedIn(fileSystem, evidence, NumbersOf(layout, agent, layout.InstanceDirectory(fileSystem, run.Instance, agent)).Of, Path.GetDirectoryName(layout.InstanceDirectory(fileSystem, run.Instance, agent))!),
                evidence => ReportedReds.RestsOnARefusal(fileSystem, evidence, NumbersOf(layout, agent, layout.InstanceDirectory(fileSystem, run.Instance, agent)).Of, Path.GetDirectoryName(layout.InstanceDirectory(fileSystem, run.Instance, agent))!)) with
            {
                LimitHandoff = result is { Status: AgentRunStatus.ContextHandedOff, Handoff.Answer: { } left } ? WithCalls(left, layout, agent, layout.InstanceDirectory(fileSystem, run.Instance, agent)) : null,
            };

        // A step done whose work no later step's conversation goes on with puts away the pages its conversation kept - its
        // graph answers' and its call results': none is asked again.
        if (ended is { Passed: true, Asked: null } && !ResumeChain.GoneOnWith(place.Definition, run.DeclaredIn(place.Definition), run.Step))
        {
            FlowStepGraph.PutAwayPages(fileSystem, harnessOutput, layout.InstanceDirectory(fileSystem, run.Instance, agent), () => run.Spelling);
        }

        // What the attempt made is the step's record's, however the attempt ended - the skills its agent was given, its graph's
        // figures, its account - but for an agent that never started, which was given nothing and made nothing: the stream says
        // whether any launch of it began, never how the last one ended.
        return counter.Began
            ? ended with { Skills = skills, Graph = graphUse, Attempt = counter.Account() }
            : ended;
    }

    /// <summary>
    /// The handoff turn's answer of a step a pause stopped: what the agent answered where it answered, read of the
    /// step's own record - the engine raised the handoff in the attempt's own conversation and waited for the runner,
    /// whose run, ended by the turn, holds it - and null where it gave none, for the engine to write the handoff itself.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    /// <param name="cancellationToken">Cancels the turn.</param>
    public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var agent = run.WorksIn ?? run.Made?.Name;

        if (run.Place is not { } place || agent is null)
        {
            return Task.FromResult<string?>(null);
        }

        var layout = OrchestratorLayout.Of(new HarnessLayout(place.Repository, place.Repository), place.Run);
        var directory = layout.InstanceDirectory(fileSystem, run.Instance, agent);
        var resultFile = Path.Combine(directory, AgentRunner.ResultFileName);

        if (!fileSystem.IsFileOrUnlooked(resultFile))
        {
            return Task.FromResult<string?>(null);
        }

        var result = JsonStateFile.Read<AgentRunResult>(fileSystem, resultFile);

        return Task.FromResult(result?.Handoff is { Answered: true, Answer: { } answered } ? WithCalls(answered, layout, agent, directory) : null);
    }

    /// <summary>
    /// A step's handoff as whoever goes on with its work is given it: the agent says where its work stands, and what its calls
    /// came to that it does not name the engine adds, said as its own.
    /// </summary>
    /// <param name="handoff">What the agent answered.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="directory">The step's own directory.</param>
    private string WithCalls(string handoff, OrchestratorLayout layout, string agent, string directory)
    {
        try
        {
            var calls = AgentWorkCalls.Of(store.ReadStepStream(directory), NumbersOf(layout, agent, directory));
            var untold = calls.Untold(told: null, handoff);
            AgentWorkCalls.Keep(untold, KeptResults.Of(fileSystem, directory));

            var added = new[] { AgentWorkCalls.Said(untold, kept: true, calls.Wrote), calls.BegunSaid(handoff) }.OfType<string>().ToList();

            return added.Count > 0 ? $"{handoff.TrimEnd()}\n\nAdded by the engine:\n{string.Join("\n", added)}" : handoff;
        }
        catch (Exception unread) when (KnownCauses.Unplaced(unread))
        {
            // The agent's own words stand alone where its records could not be read, or its answers not kept.
            return handoff;
        }
    }

    /// <summary>The numbers the calls of <paramref name="agent"/>'s work were answered with, as the step kept at <paramref name="directory"/> reads and counts them.</summary>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="directory">The step's own directory.</param>
    private AgentCallLog NumbersOf(OrchestratorLayout layout, string agent, string directory)
        => new(fileSystem, layout.AgentPlaceAt(fileSystem, agent).Directory, Path.GetFileName(directory), clock);

    /// <summary>
    /// The engine's account of the step's stored stream - the body of the handoff it writes where the agent gave none:
    /// what the events show of the newest attempt and of each before it since the work was last told whole
    /// (<see cref="AgentAttempt.SinceTold"/>) - the files written, what each call that ran or read something came to, what was cut
    /// off before it answered, the last messages word for word - beside the steps before it that left notes, named by step and not by path. The answer of each
    /// call it tells and each attempt's conversation are kept among the step's own results, where the next attempt's
    /// <c>read_result</c> reads them; where they could not be, the account names none to read. Null where the stream holds nothing to say, or a whole line of
    /// it does not read; where this process could not read it at all, or the records of the steps before it could not be read
    /// or do not read, a line that says so in the account's place, in the refusal's own words - never taken for a stream that
    /// holds nothing to say, and never raised out of the account.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    string? IFlowHandoffRunner.Account(FlowStepRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var agent = run.WorksIn ?? run.Made?.Name;

        if (run.Place is not { } place || agent is null)
        {
            return null;
        }

        var layout = OrchestratorLayout.Of(new HarnessLayout(place.Repository, place.Repository), place.Run);
        IReadOnlyList<AgentEvent> stream;

        try
        {
            stream = StreamOf(layout, agent, run.Instance);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread) && unread.Unreadable)
        {
            // A stream whose whole lines do not all read gives no account: one written from part of it would say less
            // than the attempt did as though it were all, and the handoff stands on its first line alone.
            return null;
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            // One this process could not read at all is said where the account would stand: the handoff never reads as one
            // of an attempt whose stream held nothing to say.
            return $"Its stored stream {OrchestrationStore.HowUnread(refused)}, so the engine gives no account of it: {ReportText.Sentence(HarnessException.CauseOf(refused))}";
        }

        if (stream.Count == 0)
        {
            return null;
        }

        // The steps before it that left notes: each step of the work its conversation goes on with whose directory holds
        // them, named by step and never by path, for the next attempt has their notes in its continuation record - read,
        // never written: the record's own render alone writes the file of the earlier visits.
        List<string> before;

        try
        {
            var (head, visits) = StepsOf(run, layout);
            before = [.. head.Concat(visits).Where(step => step.LeftNotes).Select(step => step.Spelling)];
        }
        catch (Exception unread) when (KnownCauses.Unplaced(unread))
        {
            // Records of the steps before it this process could not read, or that do not read, are said where the account
            // would stand, as its stream's are.
            return $"A record of a step before it {OrchestrationStore.HowUnread(unread)}, so the engine gives no account of it: {ReportText.Sentence(HarnessException.CauseOf(unread))}";
        }

        // Its last messages word for word, as many as the compaction keeps of its last iterations.
        var directory = layout.InstanceDirectory(fileSystem, run.Instance, agent);
        var work = AgentAttempt.SinceTold(stream);
        IReadOnlyList<string>? conversations = null;
        var calls = AgentWorkCalls.Of(work.Events, numbers: null);

        try
        {
            calls = AgentWorkCalls.Of(work.Events, NumbersOf(layout, agent, directory));
            AgentWorkCalls.Keep(calls.Calls, KeptResults.Of(fileSystem, directory));
            var keeper = new AgentContinuation(fileSystem, harnessOutput, clock);
            conversations = [.. work.Conversed.Select(attempt => keeper.KeepConversation(attempt.Attempt, attempt.Events, run.Spelling, directory))];
        }
        catch (Exception unkept) when (KnownCauses.Unplaced(unkept))
        {
            // What could not be kept is not said to be there: the account names no answer and no conversation to read.
        }

        return AgentStreamAccount.Of(work, calls, before, AgentCompactionBounds.LastIterations, conversations);
    }

    /// <summary>
    /// The handoff an attempt that begins is given: the one it was handed - or, where the attempt before it failed and left
    /// none, the engine's account of it, where that attempt did anything - then that the tree was moved since, where it was, and
    /// what a person answered this step's earlier attempts, whatever became of them. Null where there is none of it.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="movedTo">The commit the tree was brought to for this attempt; null where it stands as it stood.</param>
    private string? HandoffOf(FlowStepRun run, string? movedTo)
    {
        if (run.Attempt <= 1 || run.Place is not { } place || (run.WorksIn ?? run.Made?.Name) is not { } agent)
        {
            return run.Handoff;
        }

        var said = new List<string>();

        if (run.Handoff is { Length: > 0 } handoff)
        {
            said.Add(handoff.TrimEnd());
        }
        else if (Acted() && ((IFlowHandoffRunner)this).Account(run) is { } account)
        {
            said.Add(FlowHandoff.ByEngine("the attempt before this one failed", account).Text);
        }

        if (said.Count > 0 && movedTo is not null)
        {
            said.Add($"Your tree was brought to {movedTo} since: what is said here of the files is as they stood before.");
        }

        var decided = run.Held.DecidedIn(new HashSet<string>([run.Ids.MemberOf(run.Instance).Scope], StringComparer.Ordinal)).Where(one => one.Instance == run.Instance).ToList();

        if (decided.Count > 0)
        {
            said.Add($"{FlowDecided.Heading}\n{string.Join('\n', decided.Select(one => one.Said(run.Spelling)))}");
        }

        return said.Count == 0 ? null : string.Join("\n\n", said);

        // A stream that does not read is said by nobody here: a retry goes on without the account, as an engine's handoff stands on its first line.
        bool Acted()
        {
            try
            {
                return StreamOf(OrchestratorLayout.Of(new HarnessLayout(place.Repository, place.Repository), place.Run), agent, run.Instance)
                    .Any(@event => @event is ToolCallStarted or AssistantMessage { Text.Length: > 0 } or AssistantMessage { Calls.Count: > 0 });
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The account of the attempt the step's record says it was on (<see cref="FlowStepRun.Attempt"/>), where a crash cut
    /// it off before the engine read its answer: that attempt's events - every run of it the stream holds, to the end the
    /// crash left (<see cref="AgentAttempt.Of"/>) - replayed through the engine's own count of what a run spends
    /// (<see cref="AgentRunSpend"/>), which prices each turn as it is reported, copies the price and tracks what served
    /// it. Every turn is handed back with its spend: the engine charges only those past what its record holds charged.
    /// Null where the step made no agent, or its stream holds no run of that attempt - a crash before the attempt's first
    /// event, with nothing more spent than its record holds; the account says why where the stream cannot be read whole,
    /// or priced, for then what it spent past its record is not known.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    /// <param name="cancellationToken">Cancels the reading of the repository.</param>
    async Task<FlowCutAttempt?> IFlowHandoffRunner.AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var agent = run.WorksIn ?? run.Made?.Name;

        if (agent is null)
        {
            return null;
        }

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(new HarnessLayout(place.Repository, place.Repository), place.Run);
        IReadOnlyList<AgentEvent> stream;

        try
        {
            stream = StreamOf(layout, agent, run.Instance);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return FlowCutAttempt.NotRead($"its stream {OrchestrationStore.HowUnread(refused)} whole, so what it spent past its record is not known: {HarnessException.CauseOf(refused).TrimEnd('.')}");
        }

        var window = AgentAttempt.Of(stream, run.Attempt);

        if (window is not [RunStarted { Attempt: var attempt }, ..] || attempt != run.Attempt)
        {
            return null;
        }

        if (AgentProviders.Resolve(context.Config) is not { Providers: { } providers })
        {
            return FlowCutAttempt.NotRead("the configuration's agent providers do not resolve, so what it spent past its record cannot be priced");
        }

        var spend = new AgentRunSpend(providers, serving: null);

        foreach (var happened in window)
        {
            _ = spend.EmitAsync(happened);
        }

        spend.LeftWithItsProcess();

        return new FlowCutAttempt(spend.Account(), spend.Turns, window[^1].At) { LaunchBeganAt = spend.BeganAt, MessagesRead = MessagesReadIn(window) };
    }

    /// <summary>
    /// The ids of the messages posted to an agent that <paramref name="window"/>, the events of its attempt, says reached it
    /// (<see cref="MessageTaken"/>): one only written - Claude Code's line, while an answer begun before it was under way - did
    /// not, nor one written again since.
    /// </summary>
    private static HashSet<string> MessagesReadIn(IReadOnlyList<AgentEvent> window)
    {
        var read = new HashSet<string>(StringComparer.Ordinal);

        foreach (var happened in window)
        {
            _ = happened switch
            {
                MessageSent { Id: { } id } => read.Remove(id),
                MessageTaken taken => read.Add(taken.Id),
                _ => false,
            };
        }

        return read;
    }

    /// <summary>
    /// The step's ending as its run's maps it: an answer that read against its schema is the step's output, with the
    /// issues it reports that were there before the run (<see cref="FlowPreExistingReport.In"/>); a stop is
    /// incomplete, whatever it ended, and the stop's own answer (<see cref="FlowStepResult.AnswersTheStop"/>) - what it left
    /// carried apart (<see cref="FlowStepResult.StopLeft"/>), so an end that replaces it says the stop once, never its words
    /// again as something met beside it; the person asked is the step's question; a limit of the step's own asks, saying
    /// whether a stored conversation of the attempt can be handed, which is where the answer <c>more</c> is offered; every account at its limit, or the provider's service failing past the client's own tries, pauses the run
    /// safely and resumes this very step; and a failure or a refusal ends the step with its own words.
    /// </summary>
    /// <param name="result">How the agent's run ended.</param>
    /// <param name="instance">The step instance's name, for the words that name it.</param>
    /// <param name="storedConversation">Whether a stored conversation of the attempt exists for a client to be handed.</param>
    /// <param name="cited">The red tests the evidence of an issue it reports cites.</param>
    /// <param name="refused">Whether the evidence of an issue it reports rests on refused calls alone.</param>
    private static FlowStepResult Ended(AgentRunResult result, string instance, bool storedConversation, Func<JsonNode?, IReadOnlyList<FlowCitedRed>> cited, Func<JsonNode?, bool> refused)
    {
        if (result.Problem() is { } wrong)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{instance}' answered a result that does not hold together: {wrong}");
        }

        // The output an answer read against its schema, and the issues it reports there that were before the run - each
        // raising the triage the step's onPreExisting names.
        var output = result.Status == AgentRunStatus.Completed && result.StructuredOutput is { Length: > 0 } json ? JsonDepth.ParseNode(json) : null;

        return result.Status switch
        {
            AgentRunStatus.Completed => FlowStepResult.Ended(
                passed: true,
                HarnessExit.Success,
                output: output,
                preExisting: FlowPreExistingReport.In(output, cited, refused))
                with { Assumptions = result.Assumptions },
            AgentRunStatus.Asked => FlowStepResult.Asking(
                new FlowQuestion(FlowQuestions.RunsOwn, "ask", instance, AskedProblemOf(result, instance), FlowQuestions.OptionsOf("ask", step: null))
                {
                    AgentQuestions = result.Questions,
                    RaisedBy = new FlowQuestionRaisedBy("step", instance),
                    Recommendation = new FlowRecommendation("given", Why: "each of its questions names the answer the agent recommends", By: "agent"),
                })
                with { Assumptions = result.Assumptions },
            AgentRunStatus.Cancelled or AgentRunStatus.HandedOff => FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, result.Error ?? "the step was stopped before it ended") with
            {
                Assumptions = result.Assumptions,
                AnswersTheStop = true,
                StopLeft = result.StopLeft,
            },
            AgentRunStatus.NotStarted => FlowStepResult.Ended(passed: false, HarnessExit.Refused, result.Error ?? "the step's agent was not started"),
            AgentRunStatus.RateLimited => FlowStepResult.SafelyPausing(result.Error ?? $"'{instance}'s every account is at its limit"),
            AgentRunStatus.Failed or AgentRunStatus.Stalled when result.ServiceFailed
                => FlowStepResult.SafelyPausing(result.Error ?? $"'{instance}'s provider's service failed"),
            AgentRunStatus.Stalled or AgentRunStatus.TimedOut or AgentRunStatus.Truncated
                => FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, result.Error ?? "the step's agent ended incomplete"),
            AgentRunStatus.MaxTurns => AtLimit(result, "turns", instance, storedConversation),
            AgentRunStatus.BudgetSpent => AtLimit(result, "budget", instance, storedConversation),
            AgentRunStatus.ContextExhausted or AgentRunStatus.ContextHandedOff => AtLimit(result, "context", instance, storedConversation),
            _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, result.Error ?? $"'{instance}'s agent failed") with { Assumptions = result.Assumptions },
        };

        static FlowStepResult AtLimit(AgentRunResult result, string limit, string instance, bool stored)
            => FlowStepResult.AtLimit(limit, result.Error) with { StoredConversation = stored };
    }

    /// <summary>
    /// The step's ending where its agent's run had ended as <paramref name="ended"/> says and <paramref name="met"/> was met on
    /// the way out, as its graph's records were written: neither hides the other, by the rule an end in order and what was met
    /// after it are said by (<see cref="KnownCauses.AfterTheEnd"/>). A step that passed ends as what was met does; every other
    /// ending stands, its code and all it carries - a failure, a limit's question or its agent's, a pause of the run's, the
    /// stop's own answer with what the stop left - what was met said after its words, and kept apart for an end that replaces
    /// the answer to say (<see cref="FlowStepResult.BesideTheStop"/>). A defect met is never an end in order: the step ends as
    /// the defect does, the run's words first.
    /// </summary>
    /// <param name="ended">The step's ending as its agent's run gave it.</param>
    /// <param name="met">What was met after it: a place the walk could not see past, or a defect.</param>
    private static FlowStepResult MetAfter(FlowStepResult ended, Exception met)
    {
        // What was met as the step would end with it, had nothing ended it before: its code, its words, its record.
        var alone = FlowStepResult.Raised(met);
        var answer = ended.Passed || KnownCauses.MeaningAmong(met).Defect
            ? alone with
            {
                Error = After(ended.EndedIn),
                Assumptions = ended.Assumptions,
                StopLeft = ended.StopLeft,
            }
            : ended switch
            {
                { Asked: { } asked } => ended with
                {
                    Asked = new FlowQuestion(asked.Id, asked.Kind, asked.Instance, After(asked.Problem), asked.Options)
                    {
                        AgentQuestions = asked.AgentQuestions,
                        RaisedBy = asked.RaisedBy,
                        Recommendation = asked.Recommendation,
                    },
                },
                { Pauses: { } why } => ended with { Pauses = After(why) },
                { Limit: not null } => ended with { LimitDetail = After(ended.LimitDetail) },
                _ => ended with { Error = After(ended.Error) },
            };

        return answer with { BesideTheStop = After(ended.BesideTheStop) };

        string After(string? words) => words is null ? alone.Error! : KnownCauses.Then(words, alone.Error!);
    }

    /// <summary>
    /// What the step's asking says, written from its records: that its agent asked the person, and each question it
    /// asked, each with its own problem and the answer its agent recommends.
    /// </summary>
    /// <param name="result">How the agent's run ended: asking.</param>
    /// <param name="instance">The step instance's name, for the words that name it.</param>
    private static string AskedProblemOf(AgentRunResult result, string instance)
        => $"'{instance}'s agent asked the person {result.Questions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)} question{(result.Questions.Count == 1 ? string.Empty : "s")}: "
            + string.Join(" ", result.Questions.Select(asked => $"'{asked.Question}' (it recommends '{asked.Recommended}')"));

    /// <summary>
    /// The handoff the attempt is given, at the head of its prompt: a part of its own, so what goes on with the prompt
    /// reads the agent's account first and the task after it - its lines ended as every part of a prompt's are, by a
    /// line feed alone, so a prompt is the same bytes on every system.
    /// </summary>
    /// <param name="handoff">The handoff's text; null where the attempt is given none.</param>
    /// <param name="prompt">The filled prompt.</param>
    private static string WithHandoff(string? handoff, string prompt)
        => handoff is { Length: > 0 } ? $"<{HandoffTag}>\n{handoff.TrimEnd()}\n</{HandoffTag}>\n\n{prompt}" : prompt;

    /// <summary>The tag the handoff's part of a prompt is wrapped in, as the first user message wraps its own parts.</summary>
    public const string HandoffTag = "handoff";

    /// <summary>
    /// What an agent that only reads is told as its attempt goes on after an answer in a tree brought there again - another
    /// step worked as the agent while the attempt waited, or nothing told who the tree was last brought for: where the tree
    /// now stands, and that what the agent wrote there is gone.
    /// </summary>
    /// <param name="named">The commit the step's <c>commit</c> names, as the engine filled it; null where it names none, and the tree stands on the main checkout's HEAD.</param>
    /// <param name="commit">The commit the tree was brought to, exactly as committed.</param>
    public static string TreeBroughtAgain(string? named, string commit)
        => $"While this step waited for its answer, your tree was brought to {(named is null ? "the main checkout's HEAD" : "the commit your step names")} "
            + $"({commit}) again, for another step may have worked in it meanwhile: whatever you wrote there is gone, and the tree holds exactly what that commit holds.";

    /// <summary>
    /// What this attempt goes on with, where its answers gave it something to: the last answer of this attempt's
    /// questions - a person's answer to what its agent asked, read as the attempt's next message; a limit answered
    /// <c>more</c>, which hands the attempt its own conversation and grants the bound once again; a full context
    /// answered <c>compact</c>, which hands it the engine's reduction of the conversation so far, its last iterations
    /// word for word. Null where the answers gave it nothing, and the attempt is a start like any other; an earlier
    /// attempt's answers are never served, for each attempt is its own.
    /// </summary>
    /// <param name="run">The step, with the answers its questions were given.</param>
    private GoingOn? GoingOnOf(FlowStepRun run)
    {
        foreach (var given in run.Answers.Reverse().Where(run.Holds))
        {
            switch (given.Kind, given.Answer)
            {
                case ("ask", "answer"):
                    return new(given.Text is { Length: > 0 } ? $"The person answered:\n{given.Text}" : "The person answered with nothing: decide for yourself and finish the task.", Compact: false);
                case ("ask", "decide"):
                    return new("The person leaves the questions to you: go on with what you recommended for each, record each under your assumptions, and finish the task.", Compact: false);
                default:
                    if (given.Answer == "more" && IsLimit(given.Kind))
                    {
                        return new($"The run's person allowed the step's {WordOf(given.Kind)} once again. Go on with the task.", Compact: false);
                    }

                    if (given.Answer == "compact" && given.Kind == "contextLimit")
                    {
                        return new(Prompt: null, Compact: true);
                    }

                    break;
            }
        }

        return null;

        static bool IsLimit(string? kind)
            => kind is "turnLimit" or "stepBudget" or "truncated" or "contextLimit";

        static string WordOf(string? kind)
            => kind switch
            {
                "turnLimit" => "turn bound",
                "stepBudget" => "budget",
                "truncated" => "answer",
                "contextLimit" => "context",
                _ => "bound",
            };
    }

    /// <summary>What one attempt goes on with from its answers: the message it sends instead of its prompt, and whether it begins from the engine's compaction of the conversation so far.</summary>
    /// <param name="Prompt">The attempt's message; null where it sends its own filled prompt.</param>
    /// <param name="Compact">Whether the answer was <c>compact</c>, and the attempt begins from the engine's reduction of the conversation so far.</param>
    private sealed record GoingOn(string? Prompt, bool Compact);

    /// <summary>
    /// The agent definition <paramref name="agent"/> names, read whole; null where none is named. The file that does
    /// read and holds problems, or is not there, is refused - the definition's check said its problems when the run
    /// began, and this says where they are again. A remote workflow's is read from the run's own copy.
    /// </summary>
    /// <param name="files">Reads the files the workflow names.</param>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="workflow">The workflow's name.</param>
    /// <param name="agent">The agent definition's name; null where the step names none.</param>
    internal static AgentDefinition? DefinitionOf(WorkflowNamedFiles files, HarnessLayout layout, string workflow, string? agent)
    {
        if (agent is null)
        {
            return null;
        }

        var (definition, problems) = AgentDefinitionParser.Parse(files.ReadText(layout, workflow, $"agents/{agent}.md", "an agent definition"), agent);

        if (problems.Count > 0 || definition is null)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"agents/{agent}.md does not read: {string.Join("; ", problems)}");
        }

        return definition;
    }

    /// <summary>
    /// The output the step's answer is held to, where it names one: its schema file read whole - the definitions its
    /// references share with the schema files beside it taken in (<see cref="Schemas.JsonSchemaSubset.Shared"/>), so
    /// the schema the client is sent and the schema the answer is held to are one and hold - the step's own name the
    /// name its output is read by, and - where the step may ask - the rounds it may ask in one attempt, less what its
    /// answers already spent: after the last the agent is offered no questions and told so; what a step of the flow
    /// that reads its answer holds it to beyond the schema (<see cref="FlowStepRun.AnswerHolds"/>); and what the checks that
    /// read its answer find wrong with it, for the agent to put right in its own conversation
    /// (<see cref="FlowStepRun.AnswerCorrections"/>). A schema no answer could be held to is refused (13) naming why: the
    /// definition's check said its problems when the run began, and this says where they are again.
    /// </summary>
    /// <param name="files">Reads the files the workflow names.</param>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="workflow">The workflow's name.</param>
    /// <param name="step">The step, whose name its output is read by and whose ask rounds are counted here.</param>
    /// <param name="run">The step run, whose answers spent the rounds it was given.</param>
    private static AgentOutput? OutputOf(WorkflowNamedFiles files, HarnessLayout layout, string workflow, WorkflowStep step, FlowStepRun run)
        => step.Outputs is { } named
            ? new AgentOutput(
                step.Name,
                run.Checks.Count > 0 ? FlowIssueGroup.SchemaOf(SchemaWholeOf(files, layout, workflow, step, named), run.Checks)
                    : run.SmallMends.Count > 0 ? FlowMendAnswers.SchemaOf(SchemaWholeOf(files, layout, workflow, step, named), run.SmallMends)
                    : SchemaWholeOf(files, layout, workflow, step, named),
                AskRounds: step.Ask == true ? Math.Max(0, (step.AskRounds ?? 2) - run.Answers.Count(given => given.Kind == "ask" && run.Holds(given))) : null)
            {
                Holds = run.Checks.Count > 0 ? answer => FlowIssueGroup.Problems(answer, run.Checks, run.AnswerHolds) : run.AnswerHolds,
                Corrections = run.AnswerCorrections,
                JudgedAfter = run.AnswerJudgedAfter,
            }
            : null;

    /// <summary>
    /// The step's output schema read whole, by the one reading of a schema's text
    /// (<see cref="Schemas.JsonSchemaSubset.Whole"/>): where its references name definitions the schema files beside it
    /// share, they are taken in - so the schema the client is sent and the schema the answer is held to are one, and
    /// hold - and where nothing is taken in, the schema stands as its file wrote it, judged by the check every client is
    /// held to before it is taken (<see cref="AgentOutput.SchemaProblems"/>), not here. Text that is no schema at all, and
    /// a whole made here that the subset does not read, are refused (13) naming why: the definition's check said it when
    /// the run began, and this says where it is again.
    /// </summary>
    /// <param name="files">Reads the files the workflow names, beside the schema among them.</param>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="workflow">The workflow's name.</param>
    /// <param name="step">The step the schema is the output of.</param>
    /// <param name="named">The schema, as the step names it.</param>
    private static string SchemaWholeOf(WorkflowNamedFiles files, HarnessLayout layout, string workflow, WorkflowStep step, string named)
    {
        var text = files.ReadText(layout, workflow, named, "a schema");
        var read = Schemas.JsonSchemaSubset.Whole(
            text,
            beside => WorkflowFiles.RootOf(files.ReadTextIfThere(layout, workflow, WorkflowFiles.Beside(named, beside), "a schema beside it")));

        if (read.Schema is not null && !read.TookIn)
        {
            return text;
        }

        return read.Schema is not { } whole || read.Problems.Count > 0
            ? throw new HarnessException(HarnessExit.ConfigInvalid, $"'{named}', the output schema of step '{step.Name}', is not a schema the engine reads: {string.Join("; ", read.Problems)}")
            : whole.ToText(AgentEnvelope.Written);
    }

    /// <summary>
    /// The web search the step's agent is given, where its configuration names sources and the slot answers their keys;
    /// null where the agent searches none.
    /// </summary>
    /// <param name="context">The repository's context, whose configuration names the sources.</param>
    /// <param name="providers">The configuration's providers and tiers, resolved, whose appointed names the slot holds.</param>
    /// <param name="sources">The configuration's web search, already read and held to V55's names by the caller.</param>
    /// <param name="step">The step at the root of the step's chain of work (<see cref="ResumeChain.Root"/>), whose <c>search</c> picks its sources.</param>
    /// <param name="cancellationToken">Stops the reading of keys.</param>
    private async Task<(AgentWebSearch? Search, Runners.ActionValues? Mask, Ci.GhLogins? Logins)> WebSearchOf(HarnessContext context, AgentProviders providers, Web.Search.WebSearchSources sources, WorkflowStep step, CancellationToken cancellationToken)
    {
        if (sources.Chosen(step.Search) is not [_, ..] chosen)
        {
            return (null, null, null);
        }

        // The machine's gh logins as the session holds them, read once in it: the keys are read of them, and the step's
        // search renews by them.
        var reader = new Web.Search.WebSearchKeys(keys, gh, clock);
        var logins = reader.Logins();
        var read = await reader.ReadAsync(context.Layout, providers.Appointed(), chosen, cancellationToken, logins).ConfigureAwait(false);

        return (AgentWebSearch.Of(sources, step.Search, read), Web.Search.WebSearchKeys.Mask(chosen, read), logins);
    }

    /// <summary>
    /// The step's policy kept in its records (<see cref="OrchestratorLayout.PolicyFileName"/>), as the configuration stood
    /// when the step started under it: the ground's restrictions from every source at once, each with where it stands,
    /// and whether the worktree rules and the protected paths are on; the web search's sources and its results per
    /// source; and what it runs on, each entry of its order with the key's name alone - never a key's value.
    /// </summary>
    /// <param name="fileSystem">The file system the records are written with.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="agent">The agent the step works as.</param>
    /// <param name="ground">The ground the step's agent is decided against.</param>
    /// <param name="webSearch">The web search the step's agent is given; null where it searches none.</param>
    /// <param name="order">The running order the step starts on.</param>
    private static void KeptPolicy(IFileSystem fileSystem, OrchestratorLayout layout, string instance, string agent, Agents.Policy.AgentPolicyGround ground, AgentWebSearch? webSearch, IReadOnlyList<AgentRunEntry> order)
    {
        var policy = new JsonObject
        {
            ["agentPolicy"] = new JsonObject
            {
                ["restrictions"] = new JsonArray([.. ground.Restrictions.Select(one => (JsonNode?)$"{one.Text} ({one.Source.ToString().ToLowerInvariant()})")]),
                ["worktreeRules"] = ground.WorktreeRules,
                ["protectedPaths"] = ground.ProtectedPaths,
            },
            ["agentWebSearch"] = webSearch is null ? null : new JsonObject
            {
                ["sources"] = new JsonArray([.. webSearch.Sources.Select(source => (JsonNode?)source.Name)]),
                ["maxPerStep"] = webSearch.MaxPerStep,
            },
            ["runsOn"] = new JsonArray([.. order.Select(entry => (JsonNode?)new JsonObject
            {
                ["provider"] = entry.Provider,
                ["model"] = entry.Model,
                ["client"] = entry.Client,
                ["key"] = entry.Key,
                ["effort"] = entry.Effort,
            })]),
        };

        fileSystem.WriteAllTextAtomic(Path.Combine(layout.InstanceDirectory(fileSystem, instance, agent), OrchestratorLayout.PolicyFileName), policy.ToText(JsonStateFile.Options), CancellationToken.None);
    }

    /// <summary>
    /// What the step is given of the work its conversation goes on with (<see cref="FlowStepRun.GoesOnWith"/>, <see cref="AgentContinuation.RenderOnAsync"/>),
    /// where it goes on with any: that work's instances, oldest first - each as its own record says it ended, the step its
    /// resume names said whole, the earlier visits named by the file the run keeps them in, each written there once for the
    /// thread of them (<see cref="StepsOf"/>, <see cref="VisitsWrittenOf"/>), the newest's notes and answer whole - the paths this agent's folds wrote and its worktree holds
    /// unfolded - where the visits are kept, by the log of their changes beside them, kept for the thread of them, which
    /// gains each change once (<see cref="AgentChangedPaths"/>) - and the red legs of its newest red build or test, their
    /// copies put in what the step's agent is handed.
    /// The work is the agent's whole one, as the run did it in order (<see cref="FlowAgentWork"/>): the steps between those the
    /// engine names - a mend, an unblock - are among it, whatever wrote in the tree since takes back what was read before, and
    /// what a person decided of the scopes those steps stand in is told (<see cref="FlowAgentWork.Told"/>).
    /// Null where the step begins its own work, whatever steps it depends on.
    /// </summary>
    /// <param name="run">The step, with the work its conversation goes on with.</param>
    /// <param name="definition">The run's workflow.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as.</param>
    /// <param name="task">The task the step is given after it.</param>
    /// <param name="calls">The numbers the agent's calls were answered with; null where the step's calls carry none.</param>
    /// <param name="movedTo">The commit the tree was brought to for this attempt; null where it stands as it stood.</param>
    /// <param name="handed">Where the step's agent is handed what it reads, the copies put under it.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="ground">The step's ground: how the step is told where each kept thing is (<see cref="Agents.Runtime.HandedPlaces"/>).</param>
    /// <param name="cancellationToken">Stops the reading of the worktree.</param>
    private async Task<string?> ContinuationOfAsync(FlowStepRun run, WorkflowDefinition definition, OrchestratorLayout layout, string agent, string task, AgentCallLog? calls, string? movedTo, string handed, HarnessContext context, AgentPolicyGround ground, CancellationToken cancellationToken)
    {
        if (run.GoesOnWith is not [_, ..] worked)
        {
            return null;
        }

        var changed = await ChangedPathsOfAsync(layout, agent, context, cancellationToken).ConfigureAwait(false);
        var folder = VisitsFolderOf(run, definition, layout, agent);
        AgentContinuedVisits? visits;
        IReadOnlyList<AgentContinuedStep> steps;
        AgentContinuedStep? answered = null;
        AgentWorkSince since;

        if (run.Held.WorkOf(agent)?.Told(run, ReaderOf(run, definition, layout), calls, movedTo, cancellationToken) is { } told)
        {
            (visits, steps, answered, since) = (told.Ended.Steps.Count > 0 ? told.Ended : null, told.Open, told.Answered, told.Since);
        }
        else
        {
            // A run made outside the engine, which said none of its steps: the work is those it names.
            (steps, var read) = StepsOf(run, layout);
            visits = read.Count == 0 || folder is null ? null : VisitsWrittenOf(run, folder, read, cancellationToken);
            since = movedTo is null ? AgentWorkSince.None : AgentWorkSince.None with { Changed = ["your tree was brought to the commit it stands at"], OthersWrote = DateTimeOffset.MaxValue };
        }

        var work = new AgentContinuationWork(
            visits?.Steps[0].Spelling ?? steps[0].Spelling,
            steps,
            changed,
            RedLegsOf(run, layout, agent, ground, own: false),
            CutOff: run.Handoff is not null,
            visits,
            folder is null ? null : ChangesOf(run, definition, layout, agent, folder, changed, cancellationToken))
        {
            Answered = answered,
        };

        return await new AgentContinuation(fileSystem, harnessOutput, clock).RenderOnAsync(
            work,
            since,
            task,
            calls,
            handed,
            layout.InstanceDirectory(fileSystem, run.Instance, agent),
            ground,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The continuation record of the step's own work, for an answer that goes on with it, sent where its launch begins a
    /// conversation of its own (a client no conversation can be handed to, or a fallback to another client or provider): what the step's own records hold - its iterations last, the agent's questions among them word
    /// for word - with the paths this agent's folds wrote and its worktree holds unfolded, named by the log of their
    /// changes the work keeps (<see cref="ChangesOf"/>) - the one beside the earlier visits it goes on with, where it goes on
    /// with them, else the one in the step's own <c>handed/</c>, made by the first change written - which gains each change once,
    /// so an answer's record says what changed since the answer before alone, and the red legs of its newest red build or
    /// test - written whole at its first answer, as a continuation record renders a step, and each answer after it appending
    /// its own part alone, the step's stream copied from where the copy before ended and read from there alone (<see cref="AgentContinuation.RenderOwnAsync"/>).
    /// </summary>
    /// <param name="definition">The run's workflow.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as.</param>
    /// <param name="run">The step.</param>
    /// <param name="handed">Where the step's agent is handed what it reads, the copies put under it.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="ground">The step's ground: how the step is told where each kept thing is (<see cref="Agents.Runtime.HandedPlaces"/>).</param>
    /// <param name="cancellationToken">Stops the reading of the worktree.</param>
    private async Task<string> OwnContinuationOfAsync(WorkflowDefinition definition, OrchestratorLayout layout, string agent, FlowStepRun run, string handed, HarnessContext context, AgentPolicyGround ground, CancellationToken cancellationToken)
    {
        var directory = layout.InstanceDirectory(fileSystem, run.Instance, agent);
        var changed = await ChangedPathsOfAsync(layout, agent, context, cancellationToken).ConfigureAwait(false);
        var work = new AgentContinuationWork(
            run.Spelling,
            [AgentContinuedStep.Read(fileSystem, run.Instance, run.Spelling, "done", directory)],
            changed,
            RedLegsOf(run, layout, agent, ground, own: true),
            CutOff: false,
            Changes: ChangesOf(run, definition, layout, agent, VisitsFolderOf(run, definition, layout, agent) ?? AgentContinuedVisits.FolderOf(directory), changed, cancellationToken));

        return await new AgentContinuation(fileSystem, harnessOutput, clock).RenderOwnAsync(
            work,
            next => run.Earlier.Kept(nameof(AgentOwnRecord), AgentOwnRecord.None, next),
            handed,
            directory,
            ground,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The log of the changes of the paths this agent changed that a work keeps as it goes, with <paramref name="changed"/>
    /// in it (<see cref="AgentChangedPaths.With"/>): kept for the thread of the step's visits (<see cref="FlowStepRun.Earlier"/>)
    /// - one part for the records of the visits and the records of each visit's own answers alike, so each change is
    /// appended once whichever record meets it first, and the log is read back only where nothing of it is kept in this
    /// session, or what is kept is of another folder or another length.
    /// </summary>
    /// <param name="run">The step, whose work keeps the log.</param>
    /// <param name="definition">The run's workflow.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as.</param>
    /// <param name="folder">The folder the log is kept in (<see cref="AgentContinuedVisits.FolderOf"/>).</param>
    /// <param name="changed">The paths the agent has changed now, each once.</param>
    /// <param name="cancellationToken">The stop of the work: it ends a wait for a holder of the log.</param>
    private AgentChangedPaths ChangesOf(FlowStepRun run, WorkflowDefinition definition, OrchestratorLayout layout, string agent, string folder, IReadOnlyList<string> changed, CancellationToken cancellationToken)
    {
        return run.Held.WorkOf(agent)?.Changed(run, ReaderOf(run, definition, layout), With) ?? run.Earlier.Kept(nameof(AgentChangedPaths), AgentChangedPaths.None, With);

        AgentChangedPaths With(AgentChangedPaths kept) => kept.With(fileSystem, folder, changed, clock, cancellationToken);
    }

    /// <summary>What the agent's work is read with for <paramref name="run"/> (<see cref="FlowAgentWork"/>).</summary>
    private FlowAgentWorkReader ReaderOf(FlowStepRun run, WorkflowDefinition definition, OrchestratorLayout layout)
        => new(store, fileSystem, layout, definition, step => ContinuedStepOf(run, layout, step), clock);

    /// <summary>One source's own record, where its directory holds one; null where none was written.</summary>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="source">The source, as the engine named it.</param>
    private FlowStepRecord? RecordOf(OrchestratorLayout layout, FlowWorkedFrom source)
    {
        var record = Path.Combine(layout.InstanceDirectory(fileSystem, source.Instance, source.Agent), OrchestratorLayout.StepRecordFileName);

        return fileSystem.KindOf(record) == PathKind.File ? store.ReadStepRecord(record) : null;
    }

    /// <summary>
    /// The steps of the work the step's conversation goes on with (<see cref="FlowStepRun.GoesOnWith"/>), oldest first, each
    /// read once (<see cref="AgentContinuedStep.Read"/>) and nothing written: the step its resume names read now, which the
    /// record says itself, and its own earlier visits, as read for the
    /// thread of them (<see cref="FlowStepRun.Earlier"/>) - how each one's own record says it ended, its notes and its
    /// output, the newest after the ones before it - so a step that goes on over many rounds reads each visit at the first
    /// round after it alone, never again for each round after that. Every step of the work is read now, and said by the
    /// record itself, where the work does not end with the visits. What the record's render writes of the visits is
    /// <see cref="VisitsWrittenOf"/>'s; the engine's account of a stream reads them here alone.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="layout">The run's own paths.</param>
    private (IReadOnlyList<AgentContinuedStep> Head, IReadOnlyList<AgentContinuedStep> Visits) StepsOf(FlowStepRun run, OrchestratorLayout layout)
    {
        IReadOnlyList<AgentContinuedStep> visits = run.Earlier.EndOf(run.GoesOnWith, newestLast: true) is not > 0
            ? []
            : run.Earlier.Read(nameof(AgentContinuedStep), ImmutableList<AgentContinuedStep>.Empty, (kept, added) => kept.AddRange(added.Select(visit => ContinuedStepOf(run, layout, visit))));

        return ([.. run.GoesOnWith.Take(run.GoesOnWith.Count - visits.Count).Select(source => ContinuedStepOf(run, layout, source))], visits);
    }

    /// <summary>
    /// The earlier visits <paramref name="read"/> as the continuation record's render writes them, kept for the thread of
    /// them (<see cref="AgentContinuedVisits.With"/>): each visit's part appended to the file in the first visit's
    /// <c>handed/</c> and its copies written beside it once, the newest after the ones before it - nothing opened where every
    /// visit read is written already - so a step that goes on over many rounds writes each visit at the first round after it
    /// alone. The one writer of the file: the engine's account of a stream only reads them (<see cref="StepsOf"/>).
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="folder">Where the visits are kept (<see cref="VisitsFolderOf"/>).</param>
    /// <param name="read">The visits as read, oldest first (<see cref="StepsOf"/>).</param>
    /// <param name="cancellationToken">The stop of the work: it ends a wait for a holder of the file.</param>
    private AgentContinuedVisits VisitsWrittenOf(FlowStepRun run, string folder, IReadOnlyList<AgentContinuedStep> read, CancellationToken cancellationToken)
        => run.Earlier.Kept(
            nameof(AgentContinuedVisits),
            AgentContinuedVisits.None,
            kept =>
            {
                if (!ReferenceEquals(kept, AgentContinuedVisits.None) && kept.Steps.Count == read.Count)
                {
                    return kept;
                }

                // What is kept is of the visits read, the first of them: the rest are appended after it.
                var from = kept.Steps.Count < read.Count ? kept : AgentContinuedVisits.None;
                return from.With(fileSystem, folder, [.. read.Skip(from.Steps.Count)], clock, cancellationToken);
            });

    /// <summary>
    /// Where the steps of the work the step's conversation goes on with are kept (<see cref="AgentContinuedVisits.FolderOf"/>):
    /// in the first one's own <c>handed/</c>, which the step's agent reads as a root of its own - the agent's whole work
    /// (<see cref="FlowAgentWork.FolderOf"/>), or, of a run made outside the engine, its own earlier visits. Null where there are
    /// none to keep.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="definition">The run's workflow.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as.</param>
    private string? VisitsFolderOf(FlowStepRun run, WorkflowDefinition definition, OrchestratorLayout layout, string agent)
        => run.GoesOnWith is not [_, ..] ? null
            : run.Held.WorkOf(agent)?.FolderOf(run, ReaderOf(run, definition, layout)) is { } kept ? kept
            : run.Earlier.EndOf(run.GoesOnWith, newestLast: true) is > 0 && run.Earlier.Visits[0] is var first
                ? AgentContinuedVisits.FolderOf(layout.InstanceDirectory(fileSystem, first.Instance, first.Agent))
                : null;

    /// <summary>One step of the work the step's conversation goes on with, read: how its own record says it ended, its notes and its output.</summary>
    /// <param name="run">The step, whose run spells the instance.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="source">The step of the work, as the engine named it.</param>
    private AgentContinuedStep ContinuedStepOf(FlowStepRun run, OrchestratorLayout layout, FlowWorkedFrom source)
        => AgentContinuedStep.Read(fileSystem, source.Instance, run.Ids.Spelt(source.Instance), EndedOf(RecordOf(layout, source)?.State), layout.InstanceDirectory(fileSystem, source.Instance, source.Agent));

    /// <summary>How a step's own record says it ended, in the record's own words; <c>done</c> where no record was written.</summary>
    /// <param name="state">The state the step's own record says; null where none was written.</param>
    private static string EndedOf(string? state)
        => state switch
        {
            nameof(FlowInstanceState.Done) => "done",
            nameof(FlowInstanceState.Stopped) => "stopped by a pause",
            nameof(FlowInstanceState.Running) => "cut off",
            nameof(FlowInstanceState.Paused) => "stopped on a question",
            nameof(FlowInstanceState.Failed) => "failed",
            null => "done",
            _ => "ended",
        };

    /// <summary>
    /// The paths this agent changed, as the continuation record lists them: the paths its folds wrote into the main
    /// tree (the run's ledger of its folds) and the paths its worktree holds that no fold has taken - what a fold of
    /// the agent would weigh, by the fold's own rule - an agent that only reads having changed none: nothing of its tree
    /// is ever folded, and what it wrote there is discarded as each of its steps starts.
    /// </summary>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as.</param>
    /// <param name="context">The repository's context, whose configuration names the worktrees root.</param>
    /// <param name="cancellationToken">Stops the reading of the worktree.</param>
    private async Task<IReadOnlyList<string>> ChangedPathsOfAsync(OrchestratorLayout layout, string agent, HarnessContext context, CancellationToken cancellationToken)
    {
        var folded = FoldLedger.Changed(store.ReadFolds(layout)?.FoldsOfAgent(agent) ?? []);

        // The worktree as the repository holds it, resolved from the record's path under the worktrees root: the paths
        // it holds that no fold has taken are what a fold of the agent would weigh.
        if (store.ReadAgent(layout, agent) is not { Reads: false } record || AgentWorktrees.WorkedIn(fileSystem, record, context.Layout) is not { } worktree)
        {
            return folded;
        }

        var held = await new AgentFold(gitClient, fileSystem, FilePermissionsFactory.Create(), platform, local, record.Mends)
            .OwnWorkAsync(worktree, store.ReadSeed(layout, agent), TreeFloor.OfAgentMoves(context.Config.Worktrees.Root), "what the agent holds cannot be recorded", cancellationToken)
            .ConfigureAwait(false);

        return [.. folded.Concat(held).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Reads what the question of a limit a run ended at goes on by: whether a stored conversation of the attempt can be handed,
    /// which is where the answer <c>more</c> is offered, and, of a conversation its context ended, what it came to
    /// (<see cref="StepProgress"/>), told to <paramref name="counter"/>. The run ended with what its agent left, and a read that
    /// fails - git that does not start, a file held, a stop - takes none of that from it: said, and nothing goes on by what was
    /// not read, so the question is a person's.
    /// </summary>
    /// <param name="ended">How the run ended.</param>
    /// <param name="run">The step.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as.</param>
    /// <param name="workspace">Where it works.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="counter">The attempt's account.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<bool> ReadItsEndAsync(AgentRunResult ended, FlowStepRun run, OrchestratorLayout layout, string agent, AgentWorkspace workspace, HarnessContext context, AgentRunSpend counter, CancellationToken cancellationToken)
    {
        var full = ended.Status is AgentRunStatus.ContextExhausted or AgentRunStatus.ContextHandedOff;

        if (!full && ended.Status is not (AgentRunStatus.MaxTurns or AgentRunStatus.BudgetSpent))
        {
            return false;
        }

        var stored = false;

        try
        {
            stored = SessionIn(SeenOf(layout, agent, run).Session, layout, agent) is not null;

            if (full)
            {
                counter.CameTo(StepProgress.Of(
                    AgentAttempt.OfConversation(StreamOf(layout, agent, run.Instance), run.GoesOnFrom ?? run.Attempt, run.Attempt),
                    await TreeMarkAsync(workspace, layout, agent, context, cancellationToken).ConfigureAwait(false)));
            }
        }
        catch (Exception unread) when (!KnownCauses.EndsTheWork(unread))
        {
            harnessOutput.Warn(Type, $"'{run.Spelling}': what its records say of the conversation that ended could not be read, so nothing goes on by it: {KnownCauses.Words(unread)}");
        }

        return stored;
    }

    /// <summary>One mark of what the step's agent changed holds now (<see cref="StepProgress.MarkOf"/>); null for a step that writes in no tree.</summary>
    private async Task<string?> TreeMarkAsync(AgentWorkspace workspace, OrchestratorLayout layout, string agent, HarnessContext context, CancellationToken cancellationToken)
        => workspace is { Worktree: { } worktree, OnlyReads: false }
            ? await StepProgress.MarkOf(fileSystem, worktree, await ChangedPathsOfAsync(layout, agent, context, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>
    /// The events the step's own stream holds, masked as it holds them, read by the store's one reader of it: the step's
    /// transcript, from which the engine reads what no agent can say any more - the session a conversation goes on as,
    /// and the conversation a compaction reduces. A torn last line a killed writer left is set aside; a whole line that
    /// does not read refuses (<see cref="OrchestrationStore.ReadStepStream"/>). Empty where the step streamed nothing yet.
    /// </summary>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as, whose directory keeps the step's records.</param>
    /// <param name="instance">The step instance's name.</param>
    private IReadOnlyList<AgentEvent> StreamOf(OrchestratorLayout layout, string agent, string instance)
        => store.ReadStepStream(layout.InstanceDirectory(fileSystem, instance, agent));

    /// <summary>
    /// What the step's own stream holds of the session it names last and of the codebase its conversation was told, read
    /// from where the reading kept for the thread of the step's visits reached (<see cref="StepStreamSeen.Read"/>), the
    /// reading after it kept in its place: each answer reads what its stream gained since the answer before alone.
    /// </summary>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as, whose directory keeps the step's records.</param>
    /// <param name="run">The step, whose thread keeps the reading.</param>
    /// <exception cref="HarnessException">A whole line of the stream does not read as an event (<see cref="HarnessExit.Refused"/>).</exception>
    private StepStreamSeen SeenOf(OrchestratorLayout layout, string agent, FlowStepRun run)
    {
        var directory = layout.InstanceDirectory(fileSystem, run.Instance, agent);

        return run.Earlier.Kept(nameof(StepStreamSeen), StepStreamSeen.None, before => before.Read(store, directory));
    }

    /// <summary>
    /// The stored conversation the step's own stream names last, where the engine holds one it can hand: the session's
    /// id with the client and provider that began it, and only where its <c>conversation.jsonl</c> is there - a client
    /// that renders its conversations, Claude Code among them, names a session of its own that no conversation can be
    /// handed to. Null where none is.
    /// </summary>
    /// <param name="last">The session the step's own stream names last (<see cref="StepStreamSeen.Session"/>); null where it names none.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agent">The agent the step works as, whose sessions directory keeps its conversations.</param>
    private AgentSessionRef? SessionIn(SessionStarted? last, OrchestratorLayout layout, string agent)
    {
        if (last?.SessionId is not { } id)
        {
            return null;
        }

        return fileSystem.IsFileOrUnlooked(Path.Combine(OrchestratorLayout.SessionDirectoryIn(layout.AgentPlaceAt(fileSystem, agent).SessionsDirectory, id), "conversation.jsonl"))
            ? new AgentSessionRef(last.Client, last.Provider ?? string.Empty, id)
            : null;
    }

    /// <summary>
    /// The engine's compaction of the conversation the step's own stream holds, its last iterations word for word -
    /// what the answer <c>compact</c> goes on from, a new conversation that begins with it - with what it kept and
    /// reduced and the conversation it leaves, which the run says and counts. The window is the
    /// attempt's whole conversation (<see cref="AgentAttempt.OfConversation"/>): every engine run of this attempt, from its first
    /// message - the task - to its last, for the conversation one attempt goes on with spans every answer it was given.
    /// </summary>
    /// <param name="stream">The step's own events.</param>
    /// <param name="from">The attempt the conversation began in: an earlier one where the attempt took its answer over (<see cref="FlowStepRun.GoesOnFrom"/>).</param>
    /// <param name="attempt">The attempt the compaction answers.</param>
    /// <param name="context">The repository's context, whose configuration bounds the record and the reduction.</param>
    /// <param name="ground">The step's ground: how the step is told where each kept thing is (<see cref="Agents.Runtime.KeptPlaces"/>).</param>
    /// <param name="kept">The results of the step's conversation, where each message the record gives by reference is kept.</param>
    /// <param name="changed">The files the agent's work has changed so far; null for one that only reads.</param>
    private static AgentCompacted? CompactedFrom(IReadOnlyList<AgentEvent> stream, int from, int attempt, HarnessContext context, AgentPolicyGround ground, Agents.Runtime.KeptResults kept, IReadOnlyList<string>? changed)
    {
        var window = AgentAttempt.OfConversation(stream, from, attempt);

        return window.Count == 0 ? null : AgentCompaction.Reduce(window, AgentCompactionBounds.Of(context.Config.AgentContext?.Compaction), ground, kept, changed);
    }

    /// <summary>
    /// The prompt with each skill it names handed over, from the pieces the engine filled around them - its own text
    /// joined as the engine filled it, never read as a template again, so a value's braces stay as the value holds
    /// them: every <c>{skill.&lt;name&gt;}</c> read again where the step starts - its name by the one rule of a skill's
    /// name, the first place that has the folder deciding, one that is there and cannot be used refused, never fallen
    /// past - the folder copied whole into <c>skills/&lt;name&gt;/</c> of what the step's agent is handed, in place of an earlier copy, and the
    /// block put where the placeholder stood, its tools held to the capabilities the agent's own ground gives it and
    /// its <c>${CLAUDE_SESSION_ID}</c> the session the run begins as. Every skill that could not be handed is the
    /// prompt's refusal, said whole; the skills handed are what the step's stream records.
    /// </summary>
    /// <param name="pieces">The prompt as the engine filled it around its skills.</param>
    /// <param name="run">The step, whose instance names the skills.</param>
    /// <param name="agent">The agent a refusal names: the definition the step works by, else the agent it works as.</param>
    /// <param name="capabilities">The capabilities the agent's own ground gives it, its tools held to them.</param>
    /// <param name="workspace">Where the run works.</param>
    /// <param name="handed">Where the step's agent is handed what it reads, the skills copied under it.</param>
    /// <param name="resolution">The step's resolution, whose effort the blocks are given.</param>
    /// <param name="session">The id the run's first session begins as.</param>
    private HandedSkills SkillBlocks(
        IReadOnlyList<FlowTemplate.Piece> pieces,
        FlowStepRun run,
        string agent,
        IReadOnlyList<AgentCapability> capabilities,
        AgentWorkspace workspace,
        string handed,
        AgentResolution resolution,
        string session)
    {
        var skills = new AgentSkills(fileSystem, platform, workspace.MainCheckout);
        var may = capabilities.Select(one => one.ToString().ToLowerInvariant()).ToList();
        var filled = new StringBuilder();
        var given = new List<AgentSkill>();
        int? ownFrom = null;

        foreach (var piece in pieces)
        {
            ownFrom = piece.Own ? filled.Length : ownFrom;

            if (piece.Kind != FlowTemplate.PieceKind.Placeholder)
            {
                filled.Append(piece.Text);
                continue;
            }

            if (AgentSkills.NameIn(piece.Name, out var unnamed) is not { } name)
            {
                return HandedSkills.RefusedFor($"'{run.Spelling}' prompt names {unnamed}");
            }

            if (skills.Find(name) is not { } found)
            {
                return HandedSkills.RefusedFor($"'{run.Spelling}' prompt names {{{piece.Name}}}, and {skills.Missing(name)}");
            }

            if (found.ProblemsFor(new Said(() => run.Spelling), agent, may) is [_, ..] refused)
            {
                return HandedSkills.RefusedFor(string.Join(" ", refused));
            }

            var directory = skills.Copy(found, handed);

            if (found.Block(directory, workspace.Worktree ?? workspace.MainCheckout, session, resolution.Serving.Effort ?? string.Empty, out var unread) is not { } block)
            {
                return HandedSkills.RefusedFor(unread ?? $"skill '{name}' ('{found.File}') cannot be used");
            }

            filled.Append(block);
            given.Add(new AgentSkill(found.Name, found.From, found.File, found.Digest!, found.FolderDigest!, directory));
        }

        return new HandedSkills(filled.ToString(), given, Refused: null) { OwnFrom = ownFrom };
    }

    /// <summary>The prompt with its skills handed over, or why one could not be.</summary>
    /// <param name="Prompt">The prompt the run sends; null where a skill was refused.</param>
    /// <param name="Skills">Each skill handed over, as the step's stream records it.</param>
    /// <param name="Refused">Why a skill could not be handed, said whole; null where every one was.</param>
    private sealed record HandedSkills(string? Prompt, IReadOnlyList<AgentSkill> Skills, string? Refused)
    {
        /// <summary>The answer of a prompt one of whose skills could not be handed.</summary>
        /// <param name="why">Why, said whole.</param>
        public static HandedSkills RefusedFor(string why) => new(Prompt: null, [], why);

        /// <summary>Where in the prompt its agent's own part begins, by the template's own words (<see cref="FlowTemplate.Piece.Own"/>); null where it has none.</summary>
        public int? OwnFrom { get; init; }
    }
}

/// <summary>The runner of a step type that can answer a stopped step's handoff turn; every other type's runner cannot, and the engine writes the handoff itself.</summary>
public interface IFlowHandoffRunner
{
    /// <summary>
    /// The handoff turn's answer of a step a pause stopped, where the agent gave one; null where it gave none, for the
    /// engine to write the handoff itself.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    /// <param name="cancellationToken">Cancels the turn.</param>
    Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken);

    /// <summary>
    /// The engine's account of the step's stored stream - the body of the handoff it writes where the agent gave none
    /// - or null where the stream holds nothing to say, for the handoff to stand on its first line alone; where the stream
    /// could not be read at all, or the records of the steps before it could not be read or do not read, a line that says
    /// so in the account's place. It
    /// reads, and writes nothing.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    string? Account(FlowStepRun run);

    /// <summary>
    /// The account of the attempt the step's record says it was on, where a crash cut it off before the engine read its
    /// answer: what served it and what it called, and every turn of its stored stream with its spend, counted at the
    /// configuration's prices as they stand now, and when its last event was written (<see cref="FlowCutAttempt"/>).
    /// Null where its stream holds no run of that attempt; why, where the stream cannot be read whole or priced.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    /// <param name="cancellationToken">Cancels the reading of the repository.</param>
    Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken);
}

/// <summary>
/// Reads the engine's account of a stopped or cut-off step's stored stream: the body of the handoff it writes where
/// the agent gave none. The coordinator asks it through the run's one runner, which hands the step to the runner of
/// its type; null where that runner's type keeps no stream.
/// </summary>
public interface IFlowStreamAccount
{
    /// <summary>
    /// The engine's account of the step's stored stream, or null where it holds nothing to say: the files the newest
    /// attempt wrote, what its calls came to, its last messages word for word, and the steps
    /// before it that left notes - or, where the stream could not be read at all, or the records of those steps could not be
    /// read or do not read, a line that says so in its place. It writes nothing but
    /// what the step's next attempt reads of it, among the step's own results.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    string? Account(FlowStepRun run);

    /// <summary>
    /// The account of the attempt the step's record says it was on, where a crash cut it off before the engine read its
    /// answer (<see cref="IFlowHandoffRunner.AttemptOf"/>); null where the runner's type keeps no stream.
    /// </summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    /// <param name="cancellationToken">Cancels the reading of the repository.</param>
    Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken);
}
