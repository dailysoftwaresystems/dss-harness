using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A reason step's serving of the run's codebase graph: the view of the tree its agent reads - its worktree, the tree of an
/// agent that only reads as well, synced at the step's start or once that tree was readied - read whole, every call of the
/// graph service made through a request of that
/// view (<see cref="FlowGraphSyncs.RequestOf"/>); its context pack - made at its start where it is pushed, else as the
/// tool is first asked for a page of it, of the view the step began with - and the run's repository map of its
/// ground of reads - made once for each ground the run's steps share, from the base as it stands when the first step
/// of that ground is pushed it or asks for it, and read as it is by every one after. Pull, not push: a step at
/// <c>tools</c> is pushed neither - the one tool <c>graph</c>, offered with the operations and the narrowing of reads its
/// step says, serves the map's and the pack's pages from page 1 when asked - unless its <c>graphPromptTokens</c> says a
/// size, which pushes page 1 of its pack; a step at <c>map</c>, which has no tool, is pushed both, the map ahead of the
/// pack, as the <c>&lt;repository-map&gt;</c> and <c>&lt;codebase&gt;</c> parts of the first message of each launch
/// that begins a conversation of its own (<see cref="WorkflowStep.GraphPromptTokensOf"/>). The changes of the codebase are
/// told to a conversation gone on with; each launch's first message, each call and each escape of the narrowing recorded
/// in its <c>graph.jsonl</c>; and its working set written and its figures gathered when it ends. Where the run's graph was
/// never built - every graphify step upstream failed, was skipped or was passed over - a pushed pack is the sentence for
/// a step that left no output, and the tool answers the same; where its records are there and do not read, the sentence
/// that says so, with why (<see cref="UnreadOf"/>). A graph never fails its step, save by memory that ran out
/// (<see cref="KnownCauses.EndsTheWork"/>): one that cannot be served is said, and the step goes on without it.
/// </summary>
public sealed class FlowStepGraph : IDisposable
{
    /// <summary>
    /// How the run's repository maps are made and kept, as every help text that names them says it: one for each ground of
    /// reads, from the base as it stands when the first step of that ground is pushed it or asks for it (<see cref="MapOfAsync"/>,
    /// <see cref="OrchestrationStore.MapOnce"/>), at the files <see cref="OrchestratorLayout.GraphMapFileOf"/> and
    /// <see cref="OrchestratorLayout.GraphMapPagesFileOf"/> name.
    /// </summary>
    public const string MapsKept = "made once for each ground of reads the run's steps share - steps whose read rules are the same share one, and no map lists a declaration of a file its steps may not read - from the base as it stands when the first step of that ground is pushed it or asks the graph tool for a page of it, and never at the start of a step that is pushed none, kept whole in pages, the first in "
        + OrchestratorLayout.GraphMapFileName + " and those after it in " + OrchestratorLayout.GraphMapPagesFileName + ", where each begins and then a page a line (map-<a digest of the read rules>.md and map-<the digest>.pages.jsonl for steps whose read rules narrow them)";

    /// <summary>What waits for a graphify-codebase step of each tree of placed steps, found the first time one asks and kept while the tree is (<see cref="Graphified"/>).</summary>
    private static readonly ConditionalWeakTable<FlowScope.Tree, FlowGraph.Waited> GraphifiedBy = new();

    /// <summary>Why a launch was given no pack, where its step asked for none.</summary>
    public const string NoPackAsked = "the step asked for no pack: its graphPromptTokens is 0";

    /// <summary>
    /// Why a launch was given no pack, where its step has the graph tool and says no size to push: its pack is asked of the
    /// tool's <c>pack</c>, from page 1.
    /// </summary>
    public const string NoPackPushed = "the step's graph is tools and its graphPromptTokens pushes no pack: it asks the graph tool's pack for its pages";

    /// <summary>Why a launch was given no pack, where the pack its step asked for held nothing.</summary>
    public const string NoPackHeld = "the step's pack held nothing its view could give";

    /// <summary>Why a launch was given no pack, where it began from the engine's compaction of the conversation.</summary>
    public const string NoPackCompacted = "the launch began from the engine's compaction record, which holds no map and no pack";

    /// <summary>
    /// Why a launch of a step whose pack pages are <paramref name="tokens"/> - <paramref name="pushed"/> of them pushed - is
    /// given no pack, the one place it is decided: <see cref="NoPackAsked"/> where no pack is made; <see cref="NoPackHeld"/>
    /// where the pack made held nothing, said before anything else, for its step is offered no <c>pack</c> to ask either; and
    /// <see cref="NoPackPushed"/> where the pack holds pages and the step pushes none, which it asks of the tool. Null where
    /// page 1 of a pack that holds something is pushed.
    /// </summary>
    /// <param name="tokens">The size of a page of the step's pack; 0 where none is made.</param>
    /// <param name="pushed">The size of page 1 pushed into the first message; 0 where none is.</param>
    /// <param name="held">Whether the pack made holds a page.</param>
    internal static string? NoPackOf(int tokens, int pushed, bool held)
        => tokens == 0 ? NoPackAsked : !held ? NoPackHeld : pushed == 0 ? NoPackPushed : null;

    /// <summary>
    /// Whether <paramref name="ex"/> is a record of the step's graph the disk would not keep or give back - a write or a
    /// read it refused, a record that would not read back - which the step's graph says and never fails its step over. A
    /// place the harness cannot look into is none of them: it ends the command 13, naming the place
    /// (<see cref="KnownCauses.FileFailure"/>).
    /// </summary>
    private static bool Unkept(Exception ex) => KnownCauses.FileFailure(ex) || ex is InvalidOperationException;

    private readonly OrchestrationStore store;
    private readonly IHarnessOutput output;
    private readonly string lines;
    private readonly string instance;
    private readonly string? noPack;
    private readonly ContextPack? made;

    /// <summary>The step's pack where none of it is pushed, made as its first page is asked of the tool; null where one is pushed, or none is made.</summary>
    private ContextPackAsked? askedPack;
    private AgentGraphSupport? support;
    private CodebaseGraphQueries? view;

    /// <summary>The read only's answer the step's view was made from, holding the graph until the step ends (<see cref="Dispose"/>).</summary>
    private CodebaseGraphRead? reading;

    /// <summary>What says the step's tree may hold agents' work, as each request of it says.</summary>
    private GraphAgentsWork? agentsWork;

    /// <summary>
    /// The view the step's tool answers from in place of the one it was given - a check's, a sync's after a write - held while
    /// it is the one, until the step ends (<see cref="Dispose"/>).
    /// </summary>
    private readonly CodebaseGraphViewHeld views = new();

    private string section = string.Empty;
    private string? changes;
    private GraphTextPages? told;
    private AgentCodebaseGiven? given;

    private FlowStepGraph(string mode, string from, string viewName, int tokens, bool pushes, string? map, ContextPack? made, string? missing, string? noPack, OrchestrationStore store, IHarnessOutput output, string lines, string instance)
    {
        Mode = mode;
        From = from;
        View = viewName;
        Tokens = tokens;
        Pushes = pushes;

        Map = map;
        this.made = made;
        Pack = made is { Text.Length: > 0 } ? made : null;
        Missing = missing;
        this.noPack = noPack;
        this.store = store;
        this.output = output;
        this.lines = lines;
        this.instance = instance;
    }

    /// <summary>
    /// Makes the serving of the step <paramref name="run"/>: its mode resolved by the graph key of the step its chain of
    /// work began with and the graphify steps of the run, the view the engine syncs at its start read whole, the map of its
    /// ground of reads made or read, the pack made from its filled prompt and what its step says of its work, and the tool
    /// offered with the operations and the narrowing of reads its step says. Null where the step's mode is <c>off</c>, or
    /// where its graph could not be served - said, and the step goes on without it.
    /// </summary>
    /// <param name="graph">The one graph service every graph is read and written by.</param>
    /// <param name="itemChanges">What the step's work item changed itself, where its pack starts from its changes.</param>
    /// <param name="store">Reads the run's records and keeps the step's graph lines, its working set, the run's maps and the line of a sync after a write that failed.</param>
    /// <param name="fileSystem">The file system the graph's records are read on.</param>
    /// <param name="platform">This machine.</param>
    /// <param name="git">Answers a search's files, as the tool reads them.</param>
    /// <param name="clock">Times the tool's searches, and dates the line of a sync after a write that failed.</param>
    /// <param name="output">Hears a graph that could not be served, or a line of it that could not be written.</param>
    /// <param name="run">The step, its instance, its declaration and its scope.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="definition">The agent definition the step's chain of work works by; null where its root names none.</param>
    /// <param name="root">
    /// The step at the root of the step's chain of work (<see cref="ResumeChain.Root"/>): its <c>graph</c> decides the mode
    /// and its <c>graphReads</c> the narrowing, for a step that goes on with another asks the graph that step's
    /// conversation holds; its <c>graphFrom</c> and <c>graphPromptTokens</c> stand where the step says none of its own.
    /// </param>
    /// <param name="agent">The agent the step works as.</param>
    /// <param name="record">The agent's record, whose worktree names its view.</param>
    /// <param name="ground">The step's ground, whose capabilities name what the tool may do and whose rules every answer, the map's included, is held to.</param>
    /// <param name="prompt">The task text the pack is seeded from: what the run handed the step's prompt - its filled values, with a handoff - or the words an answer sends (<see cref="FlowStepRun.PromptValues"/>), never the template's own words.</param>
    /// <param name="mask">The secrets the run holds, as the step's records and answers are masked by: what the step's graph tool keeps of an answer holds none.</param>
    /// <param name="cancellationToken">Stops the reading of the view.</param>
    public static async Task<FlowStepGraph?> OfAsync(
        ICodebaseGraphService graph,
        ItemChanges itemChanges,
        OrchestrationStore store,
        IFileSystem fileSystem,
        IHostPlatform platform,
        IGitClient? git,
        TimeProvider clock,
        IHarnessOutput output,
        FlowStepRun run,
        FlowRunPlace place,
        HarnessContext context,
        AgentDefinition? definition,
        WorkflowStep root,
        string agent,
        AgentRecord record,
        AgentPolicyGround ground,
        string prompt,
        Execution.ILineMask? mask,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(itemChanges);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(ground);

        try
        {
            var layout = OrchestratorLayout.Of(context.Layout, place.Run);
            var mode = WorkflowStep.GraphOf(root, definition, GraphifyUpstream(run.Held, place.Definition, run.DeclaredIn(place.Definition)));

            return mode == "off"
                ? null
                : await ServedAsync(graph, itemChanges, store, fileSystem, platform, git, clock, output, run, place, context, layout, mode, root, agent, record, ground, prompt, mask, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            // The graph is a map: one that cannot be served - its records, its map, a line of it - is said, and the step
            // goes on without it, as the engine's own syncs of it go on.
            output.Warn("reason", $"the codebase graph of run '{place.Run}' was not served to '{run.Spelling}': {ReportText.Sentence(HarnessException.CauseOf(ex))} The step goes on without it.");
            return null;
        }
    }

    /// <summary>The serving of a step whose mode is <c>map</c> or <c>tools</c>.</summary>
    private static async Task<FlowStepGraph> ServedAsync(
        ICodebaseGraphService graph,
        ItemChanges itemChanges,
        OrchestrationStore store,
        IFileSystem fileSystem,
        IHostPlatform platform,
        IGitClient? git,
        TimeProvider clock,
        IHarnessOutput output,
        FlowStepRun run,
        FlowRunPlace place,
        HarnessContext context,
        OrchestratorLayout layout,
        string mode,
        WorkflowStep root,
        string agent,
        AgentRecord record,
        AgentPolicyGround ground,
        string prompt,
        Execution.ILineMask? mask,
        CancellationToken cancellationToken)
    {
        // The view the step is served: its agent's own tree's - its worktree, or the tree of an agent that only reads
        // (FlowGraphSyncs.ViewsOwnTree), at the main checkout's HEAD or the commit the step names - the base where its record
        // places no tree. The engine syncs it at the step's start (FlowGraphSyncs.AtStartAsync), or once a reader's tree was
        // readied or found as the attempt an answer goes on with left it (FlowGraphSyncs.ReadiedAsync); what is read here is
        // what that left, and every call made of the
        // service for the step - its changes, a check of a file the tool makes again - acts on the tree that view is of.
        // The run's one shape, the same its syncs are made under (FlowUse.GraphOf).
        var worktree = FlowGraphSyncs.WorktreeOf(fileSystem, agent, record, context.Layout, run.Step);
        var request = FlowGraphSyncs.RequestOf(context, place, $"{run.Spelling}:graph", worktree);
        var directory = layout.InstanceDirectory(fileSystem, run.Instance, agent);

        // A graph whose records do not read is no graph: the step is served the sentence that says so, with why, where a
        // graph never built is served the sentence for a step that left no output, and the run goes on from it as from any
        // missing output. A graph that cannot be read for the step at all - a record the disk would not give, this process
        // that cannot be named among the graph's syncs under way (OrchestrationStore.BeginGraphSyncs), a lock of its
        // journal another user on this machine holds - is raised to the serving's own catch (OfAsync), which says it in
        // its refusal's words, and the step goes on without a graph.
        var (read, unread) = await CodebaseGraphService.ReadOnlyOrUnreadAsync(graph, layout, worktree?.Agent, request.AgentsWork, cancellationToken).ConfigureAwait(false);

        // The pack's own keys are the step's, its chain's root's where it says none: a step that goes on with another's
        // work shapes its own pack (V53), while the mode and the narrowing of reads are its conversation's, begun where
        // the chain began. Pushed is page 1's size in the first message, by the mode where neither says one; a step at
        // tools that pushes none still has a pack to ask - the tool's pack serves it from page 1, made as it is asked - at the size a pushed pack has where nothing says one.
        var from = run.Step.GraphFrom ?? root.GraphFrom ?? WorkflowStep.GraphFromTask;
        var pushed = WorkflowStep.GraphPromptTokensOf(mode, run.Step.GraphPromptTokens ?? root.GraphPromptTokens);
        var asking = mode == "tools" ? git : null;
        var serves = asking is not null;
        var tokens = pushed > 0 ? pushed : serves ? WorkflowStep.DefaultGraphPromptTokens : 0;
        var narrowed = (root.GraphReads ?? WorkflowStep.GraphReadsNarrow) == WorkflowStep.GraphReadsNarrow;

        if (read is null)
        {
            var missing = unread is null ? MissingOutputOf(run.Held, place.Definition) : UnreadOf(unread);

            // The sentence stands where the pack would: pushed where the pack is, and the tool's answer to every call.
            return new FlowStepGraph(mode, from, worktree?.Agent ?? CodebaseGraphService.BaseView, tokens, pushed > 0, map: null, made: null, missing, noPack: null, store, output, directory, run.Spelling)
            {
                section = pushed > 0 ? missing : string.Empty,
                agentsWork = request.AgentsWork,
                support = mode == "tools" ? new AgentGraphSupport(Tool: null) { Gone = missing } : null,
            };
        }

        // The read holds the graph for the step's view - its pack, its tool - until the step ends (Dispose), and is let
        // go here where the step is not served.
        try
        {
            var queries = new CodebaseGraphQueries(read);
            var tree = read.Tree;
            var policy = new AgentPolicy(fileSystem, platform, ground);

            bool Readable(string relative) => policy.Read(Path.Combine(tree, relative.Replace('/', Path.DirectorySeparatorChar))).Refusal() is null;

            var reads = ReadsOf(ground);

            Task<(string? Map, int Pages, string? Why)> MapAsync(CancellationToken stop) => MapOfAsync(graph, store, fileSystem, output, layout, GraphAgentsWork.OfTheRun(context, null), place, run, request.Shape.MapTokens, reads, Readable, stop);

            async Task<GraphMapPage> MapPageAsync(int page, CancellationToken stop)
            {
                var (_, pages, why) = await MapAsync(stop).ConfigureAwait(false);
                return why is null ? store.MapPage(layout, reads, pages, page) : new GraphMapPage(0, null, why);
            }

            // The map is pushed to a step at map alone, and made for it here: one at tools has it made where it asks the
            // tool's map for a page, for most never do.
            var map = mode == "map" ? (await MapAsync(cancellationToken).ConfigureAwait(false)).Map : null;

            // The pack's seeds: the working sets of the work the run holds - or, where the step names one, that step's in
            // their place - and what the work changed, under graphFrom: changes, leading the pack. That is what its work item
            // changed itself where the step is of one, folded or not, and never what the item's agent was handed; a step of
            // none works over every item's, so it is told its whole tree's difference from its base.
            var worked = WorkedOf(store, layout, place.Definition, run, from);
            CodebaseGraphChanges? changed = null;
            string? changesUnread = null;

            if (tokens > 0)
            {
                var leads = from == WorkflowStep.GraphFromChanges;

                try
                {
                    if (leads && await itemChanges.OfAsync(place, context, run.Instance, run.Items, reach: false, sides: false, cancellationToken).ConfigureAwait(false) is { } own)
                    {
                        // Whether what a fold took out is gone, or was put back since, only the main tree says: its view is asked where a worktree's holds one still.
                        using var main = worktree is not null && HoldsOneAFoldTookOut(own, queries, worktree.Agent)
                            ? (await CodebaseGraphService.ReadOnlyOrUnreadAsync(graph, layout, agent: null, GraphAgentsWork.OfTheRun(context, null), cancellationToken).ConfigureAwait(false)).Read
                            : null;

                        changed = ChangedBy(own, queries, worktree?.Agent, main is null ? null : new CodebaseGraphQueries(main));
                    }
                    else if (FlowGraphSyncs.ChangesBase(record, place.StartCommit) is { } against)
                    {
                        changed = leads
                            ? await graph.ChangesAsync(request, read, against, cancellationToken).ConfigureAwait(false)
                            : new CodebaseGraphChanges(against, await graph.DifferingAsync(request, against, cancellationToken).ConfigureAwait(false), []);
                    }
                    else if (leads)
                    {
                        changesUnread = "the tree's base is not recorded";
                    }
                }
                catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is InvalidOperationException)
                {
                    changesUnread = leads ? HarnessException.CauseOf(ex) : null;
                }
            }

            var work = new ContextPackRequest(prompt, Readable)
            {
                From = from == WorkflowStep.GraphFromChanges ? ContextPackFrom.Changes : ContextPackFrom.Task,
                Tokens = tokens,
                Asks = serves,
                Writes = policy.StepWrites,
                Worked = worked,
                Closure = ClosureOf(run),
                Changes = changed,
                ChangesUnread = changesUnread,
            };

            // A pack is made here where its page 1 is pushed. One that is not is made as the tool's pack is first asked for a
            // page, from this same view, which the step holds to its end: most steps never ask.
            var pack = pushed > 0 ? CodebaseContextPack.Make(queries, work) : null;
            var askedPack = pushed == 0 && tokens > 0 ? new ContextPackAsked(() => CodebaseContextPack.Make(queries, work)) : null;
            var noPack = NoPackOf(tokens, pushed, held: askedPack is not null || pack is { Text.Length: > 0 });
            var served = new FlowStepGraph(mode, from, read.View, tokens, pushed > 0, map, pack, missing: null, noPack, store, output, directory, run.Spelling)
            {
                view = queries,
                reading = read,
                askedPack = askedPack,
                agentsWork = request.AgentsWork,
            };

            served.section = served.Pushes ? served.Pack?.Text ?? string.Empty : string.Empty;

            if (asking is not null)
            {
                // pack and map wherever there is a page of them the first message does not hold - every page of a pack not
                // pushed, from page 1, and every page of the map, which is pushed to no step with the tool; changes once the
                // step is told changes that go on past its message's (ChangesSince).
                var operations = CodebaseGraphTool.Operations(ground.Capabilities.Contains(AgentCapability.Write), narrowed, pack: askedPack is not null || served.Pack is { More: true }, map: request.Shape.MapTokens > 0);
                var near = CodebaseContextPack.NearOf(queries, work);
                var tool = new CodebaseGraphTool(
                    queries,
                    new AgentFiles(asking, fileSystem),
                    fileSystem,
                    CodebaseGraphService.PlacesOf(fileSystem, platform, tree, request.WorktreesRoot, new PlacePolicy(policy.Read, policy.Write)),
                    new CodebaseGraphCheckAgain(async (paths, token) => new CodebaseGraphQueries((await graph.CheckAsync(request, paths, token).ConfigureAwait(false)).Read), served.views) { Alone = (paths, token) => graph.ReadAloneAsync(request, paths, token) },
                    near: () => near,
                    pages: PagesOf(fileSystem, layout, run, directory, ground),
                    mask: mask,
                    pack: () => askedPack is null ? served.Pack?.Paged : askedPack.Pages,
                    changes: () => served.told,
                    map: MapPageAsync,
                    charsetsOf: () => graph.CharsetsOf(request));

                served.support = new AgentGraphSupport(
                    tool,
                    line => store.AppendGraphStepLine(directory, line),
                    new GraphBehindWrites((written, token) => AfterWriteAsync(graph, store, clock, request, run.Spelling, platform.PathComparison, tool, written, token), clock),
                    operations,
                    Narrow: narrowed);
            }

            return served;
        }
        catch
        {
            read.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Takes into the graph what the step's agent wrote last, as its run ends (<see cref="GraphBehindWrites.UpToDateAsync"/>): whoever reads the view
    /// after the step - its own working set, the next step's pack, the tests its changes reach - finds it as the step left the tree. What a sync
    /// that failed is to say is said, and what one met that is no failure of its own is raised.
    /// </summary>
    /// <param name="cancellationToken">Stops the wait: the next step of the tree compares all of it as it begins.</param>
    public async Task UpToDateAsync(CancellationToken cancellationToken)
    {
        if (support?.Behind is not { } behind)
        {
            return;
        }

        await behind.UpToDateAsync(cancellationToken).ConfigureAwait(false);

        foreach (var unsynced in behind.TakeSaid())
        {
            output.Warn("reason", $"'{instance}': {unsynced}");
        }

        if (behind.TakeMet() is { } met)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(met);
        }
    }

    /// <summary>
    /// Lets go of the read the step's view was made from, and of the view its tool answers from in its place, as the step
    /// ends: a sweep may take out again what no record names.
    /// </summary>
    public void Dispose()
    {
        support?.Behind?.Dispose();
        askedPack?.End();
        views.Dispose();
        reading?.Dispose();
    }

    /// <summary>
    /// What a step's work item changed itself, as the step's pack starts from it in <paramref name="view"/>, the view it is
    /// served: each declaration once for each file. One the view holds there is told as the view holds it - added where
    /// any change of the item's added it there, else changed - whatever another item did to it since - but for one the item took
    /// out where the view is of a tree that has it still: no fold has taken that yet, or the view is of a worktree older than
    /// the fold, and the main tree has it no more - it is told taken out, as it was. The item's newest change of a declaration
    /// is, in a worktree's view, what its own agent did there and no fold took, whatever another agent did in its own
    /// (<see cref="NewestIn"/>). One the view does not hold is
    /// taken out where the item's newest change of it took it out, and is left out otherwise: another took it out, or the
    /// view is of a tree that holds none of it yet. Where a declaration's lines differ is told only where its one change
    /// is the worktree's this view is of: a folded change's lines have moved since, and a registry's rows tell none, for
    /// their lines are of the main tree's file (<see cref="ItemDeclaration.Lines"/>). A doubt of one file is a file that
    /// could not be compared, with why, and every other doubt is of no one file.
    /// </summary>
    /// <param name="own">What the item changed itself.</param>
    /// <param name="view">The view the step is served.</param>
    /// <param name="worktree">The agent whose worktree the view is of; null where it is of the base.</param>
    /// <param name="main">The main tree's view, where <paramref name="view"/> is of a worktree that holds one a fold took out (<see cref="HoldsOneAFoldTookOut"/>); null where it is not, or was not read, and then such a one is told taken out.</param>
    internal static CodebaseGraphChanges ChangedBy(ItemOwnChanges own, CodebaseGraphQueries view, string? worktree, CodebaseGraphQueries? main)
    {
        var nodes = new List<CodeChangedNode>();

        foreach (var changes in own.Declarations.GroupBy(change => (change.Id, change.Path)))
        {
            var newest = NewestIn(changes, worktree);

            // One a fold took out is there again only where the main tree has it: another put it back.
            var gone = newest.Change == CodeChanges.Removed
                && (newest.Fold is null || (worktree is not null && main?.Part(newest.Id, newest.Path) is null));

            if (!gone && view.Part(newest.Id, newest.Path) is { } card)
            {
                var change = changes.Any(one => one.Change == CodeChanges.Added) ? CodeChanges.Added : CodeChanges.Changed;
                var lines = changes.All(one => one.Fold is null && one.Agent == worktree) ? newest.Lines : [];

                nodes.Add(new CodeChangedNode(newest.Id, newest.Kind, newest.Name, newest.Path, card.Start, card.End, change, lines, newest.Parent));
            }
            else if (newest.Change == CodeChanges.Removed)
            {
                nodes.Add(new CodeChangedNode(newest.Id, newest.Kind, newest.Name, newest.Path, 0, 0, CodeChanges.Removed, [], newest.Parent));
            }
        }

        var doubted = own.Doubts.Where(doubt => doubt.Path is not null)
            .GroupBy(doubt => doubt.Path!, StringComparer.Ordinal)
            .OrderBy(doubts => doubts.Key, StringComparer.Ordinal)
            .Select(doubts => new CodeUncomparedFile(doubts.Key, ReportText.Apart(doubts.Select(doubt => doubt.Why).Distinct(StringComparer.Ordinal))))
            .ToList();

        return new CodebaseGraphChanges(
            Base: null,
            [
                .. own.Declarations.Select(change => change.Path)
                    .Concat(own.Files.Select(file => file.Path))
                    .Concat(doubted.Select(file => file.Path))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ],
            nodes)
        {
            Uncompared = doubted,
            Doubts = [.. own.Doubts.Where(doubt => doubt.Path is null).Select(doubt => doubt.Why).Distinct(StringComparer.Ordinal)],
        };
    }

    /// <summary>
    /// The newest of an item's <paramref name="changes"/> of one declaration, oldest first and what is not folded last, agent by
    /// agent: what the agent of the <paramref name="worktree"/> a view is of did there and no fold took, where it did, for
    /// that tree holds its own work and none of another's; else the last.
    /// </summary>
    private static ItemDeclaration NewestIn(IEnumerable<ItemDeclaration> changes, string? worktree)
        => changes.LastOrDefault(change => change.Fold is null && change.Agent == worktree) ?? changes.Last();

    /// <summary>
    /// Whether <paramref name="view"/>, of the worktree of <paramref name="worktree"/>, holds a declaration a fold of the item's
    /// took out: the tree is older than that fold, or another put the declaration back since, which only the main tree says.
    /// </summary>
    internal static bool HoldsOneAFoldTookOut(ItemOwnChanges own, CodebaseGraphQueries view, string worktree)
        => own.Declarations.GroupBy(change => (change.Id, change.Path))
            .Select(changes => NewestIn(changes, worktree))
            .Any(newest => newest is { Change: CodeChanges.Removed, Fold: not null } && view.Part(newest.Id, newest.Path) is not null);

    /// <summary>
    /// Where the step's graph tool keeps the results its answers' pages read from: its own directory's
    /// <c>graph-pages</c> (<see cref="OrchestratorLayout.StepPagesDirectoryName"/>), which every attempt of the step and a
    /// resumed conversation read; and, where its own holds nothing for an ask under the graph's digest, those of the work
    /// its conversation goes on with (<see cref="FlowStepRun.GoesOnWith"/>) and no other - not a step it only depends on,
    /// whose conversation it never held - the newest first, the order that work went read back: a continuation record
    /// carries the newest's last iterations word for word, its pages among them. Each is read under the step's own read
    /// rules alone (<see cref="ReadsOf"/>), so no page gives a line of a file this step may not read. The step's own
    /// earlier visits among that work are read once for the thread of them, each visit's directory as it is first handed
    /// on (<see cref="FlowStepRun.Earlier"/>, <see cref="GraphPageStore.Nearer"/>), so an ask they keep nothing for reads
    /// none of them, however many rounds the step went over.
    /// </summary>
    private static GraphPageStore PagesOf(IFileSystem fileSystem, OrchestratorLayout layout, FlowStepRun run, string directory, AgentPolicyGround ground)
    {
        var reads = ReadsOf(ground);
        string PagesIn(FlowWorkedFrom source) => Path.Combine(layout.InstanceDirectory(fileSystem, source.Instance, source.Agent), OrchestratorLayout.StepPagesDirectoryName);

        if (run.Earlier.Visits.Count == 0 || run.Earlier.EndOf(run.GoesOnWith, newestLast: true) is not { } visits)
        {
            return new(Path.Combine(directory, OrchestratorLayout.StepPagesDirectoryName), fileSystem, reads, [.. run.GoesOnWith.Reverse().Select(PagesIn)]);
        }

        // Read under the step's read rules, so a part read under others is never handed to it.
        var thread = run.Earlier.Read(
            $"{nameof(PagesOf)} {reads}",
            KeptEarlier<GraphPageKept>.None,
            (before, added) => added.Aggregate(before, (kept, visit) => GraphPageStore.Nearer(kept, PagesIn(visit), fileSystem, reads)));

        return new(
            Path.Combine(directory, OrchestratorLayout.StepPagesDirectoryName),
            fileSystem,
            reads,
            [.. run.GoesOnWith.Take(run.GoesOnWith.Count - visits).Reverse().Select(PagesIn)],
            thread);
    }

    /// <summary>
    /// Puts away the answers the conversation of the step whose records are in <paramref name="directory"/> kept - the pages
    /// its graph answers read from, and the pages of its calls' whole results (<see cref="Agents.Runtime.KeptResults"/>) -
    /// its directory whole (<see cref="KeptAnswers.PutAway"/>): what a step leaves once it is
    /// done and no later step's conversation goes on with
    /// its work (<see cref="ResumeChain.GoneOnWith"/>), so no page of them is asked again. One that cannot be removed is
    /// said, and the step's ending stands.
    /// </summary>
    /// <param name="fileSystem">The file system the pages are removed through.</param>
    /// <param name="output">Hears pages that could not be put away.</param>
    /// <param name="directory">The step instance's own directory.</param>
    /// <param name="instance">
    /// The step instance as the warning names it, by its whole spelling (<see cref="FlowInstanceTree.Spelt"/>): asked only
    /// where the warning is said, for a spelling is made in work linear in the step's depth.
    /// </param>
    public static void PutAwayPages(IFileSystem fileSystem, IHarnessOutput output, string directory, Func<string> instance)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(instance);

        if (KeptAnswers.PutAway(Path.Combine(directory, OrchestratorLayout.StepPagesDirectoryName), fileSystem) is { } why)
        {
            output.Warn("reason", $"the pages '{instance()}' kept were not put away: {why}. The step's ending stands, and they stay in its records.");
        }
    }

    /// <summary>
    /// Puts away the pages every step of the run <paramref name="flow"/> records kept, where the run is done: no step's
    /// conversation goes on any more, so the last of them - those a step that is done kept for a later step to go on from -
    /// are asked again by none. A run that is not done - paused, failed, stopped - keeps them, for a step of it may go on.
    /// Whether a step behind a link on the way to its agent's place kept any is not looked at, and said so once for the link in
    /// its refusal, its steps named, nothing done through it
    /// (<see cref="OrchestratorLayout.InstanceNamed"/>), and the session's end - its report among it - stands.
    /// </summary>
    /// <param name="fileSystem">The file system the pages are removed through.</param>
    /// <param name="output">Hears pages that could not be put away.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="flow">The run's record as its session left it.</param>
    public static void PutAwayRunPages(IFileSystem fileSystem, IHarnessOutput output, OrchestratorLayout layout, FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(flow);

        if (!string.Equals(flow.Status, nameof(FlowRunStatus.Done), StringComparison.Ordinal))
        {
            return;
        }

        var ids = FlowInstanceTree.Of(flow);
        var behind = new List<(string Instance, string Why)>();

        foreach (var step in flow.Steps)
        {
            var named = layout.InstanceNamed(fileSystem, step.Instance, step.Agent);

            if (named.Directory is { } directory)
            {
                PutAwayPages(fileSystem, output, directory, () => ids.Spelt(step.Instance));
            }
            else
            {
                behind.Add((step.Instance, named.Behind!));
            }
        }

        // Once for each link, the steps behind it named: whether one kept pages was not looked at, and is never said to be.
        foreach (var steps in behind.GroupBy(step => step.Why, StringComparer.Ordinal))
        {
            output.Warn("reason", $"whether {string.Join(", ", steps.Select(step => $"'{ids.Spelt(step.Instance)}'"))} kept pages was not looked at: {steps.Key} Any kept there stay in the records.");
        }
    }

    /// <summary>The step's use of the graph, its default resolved: <c>off</c>, <c>map</c> or <c>tools</c>.</summary>
    public string Mode { get; }

    /// <summary>Where the pack starts from: <c>task</c>, <c>changes</c>, or the step whose working set seeds it.</summary>
    public string From { get; }

    /// <summary>The view the step is served: <c>base</c>, or the agent's name.</summary>
    public string View { get; }

    /// <summary>The size of a page of the pack, in estimated tokens - and of the changes a conversation gone on with is told; 0 where no pack is made.</summary>
    public int Tokens { get; }

    /// <summary>
    /// Whether page 1 of the step's pack - or, where the run's graph was never built or its records do not read, the
    /// sentence in its place (<see cref="Missing"/>) - is pushed into the first message of each launch that begins a
    /// conversation of its own: its <c>graphPromptTokens</c> with its default resolved by its mode
    /// (<see cref="WorkflowStep.GraphPromptTokensOf"/>) above 0.
    /// </summary>
    public bool Pushes { get; }

    /// <summary>
    /// The run's repository map of the step's ground of reads, pushed as the <c>&lt;repository-map&gt;</c> part ahead of
    /// the <c>&lt;codebase&gt;</c> part of the first message of each launch that begins a conversation of its own, where
    /// the step's graph is <c>map</c>: made once from the base as it stood when the first step of that
    /// ground was pushed it or asked for it, holding no declaration of a file the step may not read, and read as it is by every
    /// step of that ground after - its first page, whole as the map's pages are kept with it; null where the step's graph
    /// is <c>tools</c> - its tool's <c>map</c> serves every page, from page 1, the map made where none was yet - the workflow's
    /// <c>mapTokens</c> is 0, the run's graph was never built or its records do not read, or the map could not be made or
    /// read.
    /// </summary>
    public string? Map { get; }

    /// <summary>The pushed map's estimated tokens; 0 where none is pushed.</summary>
    public int MapTokens => Map is null ? 0 : EstimatedTokens.Of(Map);

    /// <summary>
    /// The step's pack where it is pushed (<see cref="Pushes"/>): its page 1 in the first message of a conversation of its
    /// own, the pages after it served by the tool's <c>pack</c>; null where none is pushed - every page is then the tool's,
    /// the pack made as the first is asked (<see cref="ContextPackAsked"/>) - or the pack made held nothing - its first line
    /// past its cap.
    /// </summary>
    public ContextPack? Pack { get; }

    /// <summary>
    /// Why no pack was given, where the run's graph was never built - the sentence for a step that left no output - or is
    /// there and its records do not read - the sentence that says so, with why (<see cref="UnreadOf"/>); null where it was
    /// read.
    /// </summary>
    public string? Missing { get; }

    /// <summary>The tool, the narrowing and the recording of the step's graph lines, offered where its mode is <c>tools</c>; null otherwise.</summary>
    public AgentGraphSupport? Support => support;

    /// <summary>
    /// The step's codebase section, the <c>&lt;codebase&gt;</c> part's text (<see cref="AgentPromptParts"/> writes its
    /// tags): its context pack, or the sentence for a graph the run never built or whose records do not read, where the step pushes its pack; empty
    /// where it pushes none, or was given no pack.
    /// </summary>
    public string Section => section;

    /// <summary>
    /// The changes the conversation the step goes on with is told of the codebase: the declarations its view changed
    /// since what that conversation was told of them - its pack and every delta after it - and, where the step pushes its
    /// pack, the nodes of its own pack the conversation was not given - in the one new user message, never a map or a pack
    /// again whole: their page 1, every one told, page by page, the graph tool's <c>changes</c> given where they go on
    /// past it. Made against the pack as it was made, so a pack that held nothing still tells the conversation what moved
    /// of what it was told; null where the step has no pack, its view was not read, or the step pushes no pack and the
    /// conversation holds no declaration of the codebase (<see cref="CodebaseConversationChanges.HoldsAny"/>) - nothing it
    /// was told can have moved, and nothing is pushed of its own. Kept, so
    /// the line of the launch told them says what they cost.
    /// </summary>
    /// <param name="told">The codebase parts the conversation holds, in the order it was given them: its pack, then each delta after it.</param>
    public string? ChangesSince(IReadOnlyList<string> told)
    {
        ArgumentNullException.ThrowIfNull(told);

        var asks = support?.Tool is not null;
        var pages = view is null || Tokens == 0 || (!Pushes && !CodebaseConversationChanges.HoldsAny(told)) ? null : CodebaseConversationChanges.Pages(view, Pushes ? made : null, told, Tokens, asks);

        changes = pages?.Page(1)!.Text;
        this.told = pages?.Page(1) is { Last: false } ? pages : null;

        if (this.told is not null && support is { Tool: not null, Operations: { } operations })
        {
            support = support with { Operations = new HashSet<GraphOp>(operations) { GraphOp.Changes } };
        }

        return changes;
    }

    /// <summary>
    /// A launch of the step was given its first message, holding <paramref name="given"/> of the graph: its line is written
    /// to the step's <c>graph.jsonl</c> before any line of its calls, and its figures are the step's (<see cref="Ended"/>)
    /// - the last launch's standing. A line that cannot be written is said, and the launch goes on.
    /// </summary>
    /// <param name="given">What of the graph the launch's first message holds, as <see cref="AgentPromptParts.CodebaseOf(AgentRun, bool)"/> decided it.</param>
    public void Given(AgentCodebaseGiven given)
    {
        ArgumentNullException.ThrowIfNull(given);

        this.given = given;

        try
        {
            store.AppendGraphStepLine(lines, PromptLineOf(given));
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || Unkept(ex))
        {
            output.Warn("reason", $"the graph line of '{instance}'s launch was not written: {ReportText.Sentence(HarnessException.CauseOf(ex))} The launch goes on.");
        }
    }

    /// <summary>
    /// The line of a launch's first message that held <paramref name="given"/> of the graph: what the map and the pack it
    /// was pushed cost, or the changes it was told in their place, or why it was given no pack - the graph never built, or
    /// its records that do not read (<see cref="Missing"/>), a step that asked for none, one at tools that pushes none
    /// and asks the tool for its pages, one whose pack held nothing, a compaction's record.
    /// </summary>
    /// <param name="given">What of the graph the launch's first message holds.</param>
    public GraphPromptLine PromptLineOf(AgentCodebaseGiven given)
    {
        ArgumentNullException.ThrowIfNull(given);

        var mapTokens = given.Map ? MapTokens : 0;

        if (given.Changes && changes is { Length: > 0 } told)
        {
            return new GraphPromptLine(0, 0, 0, 0, 0, ChangesTokens: EstimatedTokens.Of(told));
        }

        if (given.Codebase && Pack is { } pack)
        {
            // Nothing of the pack is left out: what page 1 does not hold is on the pages after it.
            return new GraphPromptLine(mapTokens, pack.Seeds.Count, pack.Nodes.Count, pack.Tokens, 0);
        }

        return new GraphPromptLine(mapTokens, 0, 0, 0, 0, Missing ?? noPack ?? NoPackCompacted);
    }

    /// <summary>
    /// What the step's graph gave and what it saved, said as its <c>step.json</c> holds it: its mode, its view, what the map
    /// and the pack - or the changes in their place - its last launch was pushed cost, how many of the pushed pack's nodes
    /// the step then used, what the tool served - the pages of the map and the pack it was asked for among it, counted
    /// apart under <c>pulled</c>, the pack's with the nodes its pages listed and how many of them the step then used, by
    /// the one rule the pushed pack's are counted by (<see cref="CodebaseWorkingSet.Used"/>) - what the agent still read
    /// whole, and the whole reads the narrowing answered with an outline - how many, what reading them whole would have
    /// cost and what the outlines cost (<c>outlinedReads</c>) -
    /// counted from its <c>graph.jsonl</c> and its stored stream. A pack made and not pushed counts 0 under <c>pack</c>,
    /// for its first message held none of it. Its working set is written beside its output first
    /// (<c>working-set.json</c>), the seeds of the packs of the steps after it. Where either record was not read, the
    /// figures say they are partial (<c>partial</c>: each record not read, as <see cref="Gathered"/> says it). Nothing stops
    /// it: the step's records are made whole whatever ended its agent's run, the run's own stop among the ways.
    /// </summary>
    /// <param name="graph">The one graph service every graph is read and written by, for the view as it stands at the step's end.</param>
    /// <param name="fileSystem">The file system the files the step wrote are read on, as it left them.</param>
    /// <param name="pathComparison">How the platform compares paths.</param>
    /// <param name="layout">The run's own paths.</param>
    public JsonObject? Ended(ICodebaseGraphService graph, IFileSystem fileSystem, StringComparison pathComparison, OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(layout);

        var unread = new List<string>();
        var stream = Gathered("stored stream", () => store.ReadStepStream(lines), unread);
        var held = Gathered(OrchestratorLayout.StepGraphFileName, () => store.ReadGraphStepLines(lines), unread);

        // The view as it stands at the step's end, for the working set's nodes; where it does not read, cannot be read - which
        // is said - or was never built, the working set is made of no view, and every node it holds is gone. Its read holds
        // the graph until the working set is made of it.
        CodebaseGraphRead? ending = null;
        CodebaseGraphQueries? end = null;
        CodebaseWorkingSet working;

        try
        {
            try
            {
                // A view whose records do not read at the step's end is no view (CodebaseGraphService.ReadOnlyOrUnreadAsync
                // answers none): the working set is made of none.
                (ending, _) = CodebaseGraphService.ReadOnlyOrUnreadAsync(graph, layout, View == CodebaseGraphService.BaseView ? null : View, agentsWork, CancellationToken.None).ConfigureAwait(false).GetAwaiter().GetResult();
                end = ending is null ? null : new CodebaseGraphQueries(ending);
            }
            catch (Exception ex) when (KnownCauses.Answerable(ex) || Unkept(ex))
            {
                // One that cannot be read at all - a record the disk would not give, this process that cannot be named among
                // the graph's syncs under way, a lock of its journal another user holds - is said in its refusal's words;
                // the working set is made of no view.
                output.Warn("reason", $"the view of the codebase graph of '{instance}' was not read at its end: {ReportText.Sentence(HarnessException.CauseOf(ex))} Its working set is made of no view: every node it holds is gone.");
            }

            working = end is null ? new CodebaseWorkingSet([]) : CodebaseWorkingSet.Make(end, stream, held, fileSystem, pathComparison);
        }
        finally
        {
            ending?.Dispose();
        }

        try
        {
            store.WriteWorkingSet(lines, working);
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || Unkept(ex))
        {
            // A working set that cannot be written says nothing of the step's ending: it is said, and the pack of the
            // steps after it is seeded from what is there.
            output.Warn("reason", $"the working set of '{instance}' was not written: {ReportText.Sentence(HarnessException.CauseOf(ex))} The step's ending stands, and the packs of the steps after it are seeded from what is there.");
        }

        var calls = held.OfType<GraphCallLine>().ToList();
        var escapes = held.OfType<GraphEscapeLine>().ToList();
        var outlined = held.OfType<GraphOutlinedLine>().ToList();
        var whole = CodebaseWorkingSet.WholeFileReads(stream);
        var prompted = PromptLineOf(given ?? AgentCodebaseGiven.None);
        var used = prompted.Nodes == 0 || Pack is null ? 0 : working.Used(Pack.Nodes);

        // The pages of the map and the pack the tool was asked for and gave: a call each, its answer's tokens - among the
        // served tokens, as every call's are - and, of the pack's, the nodes they listed, each once, and how many of them
        // the step then used, by the rule the pushed pack's are counted by.
        List<GraphCallLine> Answered(GraphOp op) => [.. calls.Where(line => line.Op == CodebaseGraphTool.NameOf(op) && line.Outcome == GraphToolOutcome.Answered)];

        var mapPages = Answered(GraphOp.Map);
        var packPages = Answered(GraphOp.Pack);
        var listed = packPages.SelectMany(line => line.Listed ?? []).ToHashSet(StringComparer.Ordinal);

        var figures = new JsonObject
        {
            ["mode"] = Mode,
            ["from"] = From,
            ["view"] = View,
            ["mapTokens"] = prompted.MapTokens,
            ["pack"] = new JsonObject
            {
                ["seeds"] = prompted.Seeds,
                ["nodes"] = prompted.Nodes,
                ["tokens"] = prompted.Tokens,
                ["used"] = used,
            },
            ["changesTokens"] = prompted.ChangesTokens,
            ["pulled"] = new JsonObject
            {
                ["map"] = new JsonObject { ["pages"] = mapPages.Count, ["tokens"] = mapPages.Sum(line => line.Tokens) },
                ["pack"] = new JsonObject
                {
                    ["pages"] = packPages.Count,
                    ["tokens"] = packPages.Sum(line => line.Tokens),
                    ["nodes"] = listed.Count,
                    ["used"] = working.Used(listed),
                },
            },
            ["calls"] = calls.Count,
            ["servedTokens"] = calls.Sum(line => line.Tokens),
            ["bodies"] = calls.Count(line => line.Op == CodebaseGraphTool.NameOf(GraphOp.Body) && line.Served.Count > 0),
            ["textHits"] = calls.Sum(line => line.Hits),
            ["edits"] = new JsonObject
            {
                ["made"] = calls.Count(line => line.Outcome == GraphToolOutcome.Wrote),
                ["refused"] = calls.Count(line => line.Op == CodebaseGraphTool.NameOf(GraphOp.Edit) && line.Outcome == GraphToolOutcome.Refused),
            },
            ["wholeFileReads"] = new JsonObject
            {
                ["count"] = whole.Count,
                ["tokens"] = whole.Tokens,
            },
            ["outlinedReads"] = new JsonObject
            {
                ["count"] = outlined.Count,
                ["tokens"] = outlined.Sum(line => line.Tokens),
                ["outlineTokens"] = outlined.Sum(line => line.OutlineTokens),
            },
            ["escapes"] = new JsonObject
            {
                ["count"] = escapes.Count,
                ["tokens"] = escapes.Sum(line => line.Tokens),
                ["lowConfidence"] = escapes.Count(line => line.Escape == GraphEscapeLine.LowConfidence),
                ["stated"] = escapes.Count(line => line.Escape == GraphEscapeLine.Stated),
            },
        };

        // Figures gathered from records not all read say so, and which.
        if (unread.Count > 0)
        {
            figures["partial"] = new JsonArray([.. unread.Select(said => (JsonNode)JsonValue.Create(said))]);
        }

        return figures;
    }

    /// <summary>
    /// What <paramref name="read"/> reads of the step's <paramref name="record"/>, one its figures are gathered from
    /// (<see cref="Ended"/>), each on its own, so one not read takes nothing of the other: one that is not read - that does
    /// not read as one, or this process could not read at all, as its refusal tells (<see cref="OrchestrationStore.HowUnread(Exception)"/>)
    /// - is gathered as none, and said both in the step's output and to <paramref name="unread"/>, which the figures say
    /// they are partial by: no other reader reads the step's records at its end, so this is where it is said.
    /// </summary>
    private IReadOnlyList<T> Gathered<T>(string record, Func<IReadOnlyList<T>> read, List<string> unread)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || Unkept(ex))
        {
            var said = $"its {record} {OrchestrationStore.HowUnread(ex)}: {ReportText.Sentence(HarnessException.CauseOf(ex))}";
            unread.Add(said);
            output.Warn("reason", $"the graph records of '{instance}' were not all read: {said} Its figures are partial, gathered from what was.");
            return [];
        }
    }

    /// <summary>
    /// Every site and home of the classes of the work item <paramref name="run"/> is an instance of, where the engine
    /// read them for it under <c>classes</c> because its prompt shows them (<c>{input.item.classes}</c>): each class's
    /// one home and every site of its list, as the pack's closure seed source takes them. Empty for a step that is shown
    /// no classes, holds no work item, or whose item declares none - a member the shape does not hold reads nothing.
    /// </summary>
    private static IReadOnlyList<ContextPackClosure> ClosureOf(FlowStepRun run)
    {
        if (run.Read is not { } read || !read.TryGetValue("classes", out var classes) || classes.ToNode() is not JsonArray declared)
        {
            return [];
        }

        List<ContextPackClosure> sites = [];

        foreach (var item in declared.OfType<JsonObject>())
        {
            if (item["home"] is JsonObject home)
            {
                sites.Add(new(Text(home["path"]), Text(home["symbol"]), Home: true));
            }

            if (item["sites"] is JsonArray list)
            {
                sites.AddRange(list.OfType<JsonObject>().Select(site => new ContextPackClosure(Text(site["path"]), Text(site["symbol"]), Home: false)));
            }
        }

        return sites;

        static string Text(JsonNode? node)
            => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
    }

    /// <summary>
    /// The working sets the step's pack is seeded from, by its <c>graphFrom</c>: those of the work the run holds for it,
    /// or - where it names a step - that step's instance in the step's own work item and iteration, in their place.
    /// </summary>
    private static IReadOnlyList<ContextPackWorked> WorkedOf(OrchestrationStore store, OrchestratorLayout layout, WorkflowDefinition definition, FlowStepRun run, string from)
    {
        if (!WorkflowStep.GraphFromWords.Contains(from, StringComparer.Ordinal))
        {
            // The step names a reason step its scope sees - its own or one around it, found as the definition's check
            // finds it - and its instance in the step's own: the working set of that instance's newest visit that began.
            var tree = FlowScope.Of(definition);
            var reader = run.DeclaredIn(definition);

            if (tree.Resolve(from, reader?.Parent) is { Step.Type: "reason" } named
                && SeedOf(run, reader, named) is { } seeded)
            {
                List<CodebaseWorkingSet> sets = [.. new[] { store.ReadWorkingSet(layout.InstanceDirectory(store.FileSystem, seeded.Instance, seeded.Agent)) }.OfType<CodebaseWorkingSet>()];
                return CodebaseWorkingSet.Seeds(sets);
            }

            return [];
        }

        return run.WorkedFrom is [_, ..] worked ? FlowWorkingSets.SeedsOf(store, layout, worked, run.Earlier) : [];
    }

    /// <summary>
    /// The instance of the step <paramref name="named"/> whose working set seeds <paramref name="run"/>'s pack:
    /// one in the scope instance <paramref name="run"/> itself stands in - its own work item and iteration, never another's
    /// beside it - its newest visit that began, ended first among those that ended; null where the run holds none.
    /// </summary>
    /// <param name="run">The run of the step whose pack is seeded.</param>
    /// <param name="reader">The step whose pack is seeded, as it is declared; null for one of no place in the definition.</param>
    /// <param name="named">The step its <c>graphFrom</c> names, in the reader's scope or one around it.</param>
    private static (string Instance, string? Agent)? SeedOf(FlowStepRun run, FlowScope.Placed? reader, FlowScope.Placed named)
    {
        // The scope the named step is declared in is the nearest the instance stands in that is an instance of it, as each
        // one's own record names its step (FlowRunHeld.PlaceOf) - and the flow's top level is none. How deep the reader is declared never says how
        // far out it is: a visit of a recovery stands in the scope of the failure it took, under every group, item and
        // iteration between that one and the group the recovery is declared in.
        var ids = run.Ids;
        var within = string.Empty;

        if (named.Parent is { } scope)
        {
            within = ids.MemberOf(run.Instance).Scope;

            for (var at = reader?.Parent?.Same.Index; within.Length > 0 && at != scope.Same.Index;)
            {
                Work.Step();
                within = ids.MemberOf(within).Scope;
                at = run.Held.PlaceOf(within);
            }
        }

        return run.Held.NewestBegun(named, within);
    }

    /// <summary>
    /// The sentence for a step that left no output (<see cref="FlowNoOutput"/>), as a prompt's placeholder is filled with
    /// it: the graphify step that was to make the run's graph, and why it left nothing, by the state its newest visit's
    /// record stands in.
    /// </summary>
    private static string MissingOutputOf(FlowRunHeld held, WorkflowDefinition definition)
        => held.NewestGraphing is var (place, record)
            ? FlowNoOutput.Sentence(place.Path, FlowNoOutput.Why(record))
            : FlowNoOutput.Sentence(GraphifyStepOf(definition)?.Name ?? "graphify-codebase", FlowNoOutput.Why((FlowStepRecord?)null));

    /// <summary>
    /// The first <c>graphify-codebase</c> step <paramref name="definition"/> declares, in walk order, where it declares one:
    /// found among the steps of that type (<see cref="FlowScope.Tree.OfType"/>), so a step's start that says no graph was
    /// made looks at the graphify steps alone, never a walk of the definition.
    /// </summary>
    /// <param name="definition">The run's definition.</param>
    internal static FlowScope.Placed? GraphifyStepOf(WorkflowDefinition definition)
        => FlowScope.Of(definition).OfType("graphify-codebase").FirstOrDefault();

    /// <summary>
    /// The sentence a step is served in its pack's place, and its tool answers, where the run's graph is there and its
    /// records do not read (<see cref="CodebaseGraphService.ReadOnlyOrUnreadAsync"/>): what holds, in the refusal's own
    /// words - never the sentence for a step that left no output, which would say the graphify step that made the records
    /// ended done and wrote none.
    /// </summary>
    /// <param name="unread">The refusal of the records that do not read.</param>
    internal static string UnreadOf(HarnessException unread)
        => $"(the run's codebase graph does not read: {ReportText.Sentence(HarnessException.CauseOf(unread))})";

    /// <summary>
    /// Whether the step <paramref name="placed"/> has a graph to be given: a <c>graphify-codebase</c> step upstream of it
    /// - one its waits reach, through its own dependencies and those of every group around it (<see cref="Graphified"/>)
    /// - or, where the step runs wherever the run takes it (<see cref="RunsWherever(FlowScope.Tree, FlowScope.Placed)"/>) - the recovery's own, taken wherever
    /// a failure is, and a step raised by what another reports, never scheduled - a graphify step of the run that has ended
    /// done, as the run holds it now. The definition's check (V53) approximates the second by a graphify step being
    /// declared, for it has no run.
    /// </summary>
    private static bool GraphifyUpstream(FlowRunHeld held, WorkflowDefinition definition, FlowScope.Placed? placed)
    {
        if (placed is null)
        {
            return false;
        }

        var tree = FlowScope.Of(definition);

        if (RunsWherever(tree, placed))
        {
            return held.Graphed;
        }

        var graphified = Graphified(tree);

        return graphified.Any && graphified.By(placed).Any;
    }

    /// <summary>
    /// What waits for a <c>graphify-codebase</c> step of the definition whose steps <paramref name="tree"/> places - the
    /// steps it is upstream of, through their own dependencies and those of every group around them - found once for each
    /// definition (<see cref="FlowGraph.WaitedFor(FlowScope.Tree, IEnumerable{FlowScope.Placed})"/>): the one reading of "a graph is made upstream of the step" that the
    /// graph a step is given and the definition's check (V53) both ask, of every step at any depth for the walk's work once.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    internal static FlowGraph.Waited Graphified(FlowScope.Tree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        return GraphifiedBy.GetValue(tree, static placed => FlowGraph.WaitedFor(placed, placed.OfType("graphify-codebase")));
    }

    /// <summary>
    /// Whether the step <paramref name="placed"/> runs wherever the run takes it, upstream of nothing it waits on: a step
    /// of the recovery, taken wherever a failure is, or one raised by what another step reports (<c>raised</c>), never
    /// scheduled. The one rule the graph a step is given and the definition's check (V53) read alike: read of its path -
    /// what is under the recovery's, and what the step the path names is raised by.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="placed">The step.</param>
    internal static bool RunsWherever(FlowScope.Tree tree, FlowScope.Placed placed)
        => (tree.FirstUnder(group: null, FlowScope.Recovery) is { } recovery && recovery.Owns(placed))
            || (placed.Named && placed.Same.Step.Raised is not null);

    /// <summary>
    /// What a step's reads are decided by beyond what every step of the run shares - the read rules of its ground, from the
    /// configuration, its definition and its step - named by a digest of them, sorted and once each: steps whose read rules
    /// are the same share one map, and read the pages one another's graph tool kept; null where no read rule narrows the
    /// step's reads. A side-task's ground is named by it too. The whole digest, never a part of it: two sets of rules
    /// whose digests begin alike are two keys, so no step reads a map or a page made under another's reads.
    /// </summary>
    /// <param name="ground">The step's ground, or a side-task's.</param>
    internal static string? ReadsOf(AgentPolicyGround ground)
    {
        var rules = ground.Restrictions
            .Select(restriction => restriction.Text)
            .Where(text => AgentRule.Problem(text) is null && AgentRule.Parse(text).Verb == AgentRuleVerb.Read)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        return rules.Count == 0 ? null : FileContentHash.OfText(string.Join('\n', rules));
    }

    /// <summary>
    /// The run's repository map of the step's ground of reads: kept where it is there and read as it is, made from the base
    /// as it stands where it is not - once, whatever the steps after find, for the base moves as folds land and the map
    /// does not - whole, in pages, no line dropped, holding no declaration of a file the step may not read, and with it how
    /// many pages it holds; null where the workflow asks for no map, the base does not read, or the map could not be made or
    /// read, which is said - the step goes on without one.
    /// </summary>
    /// <param name="graph">The one graph service every graph is read and written by, for the base as it stands.</param>
    /// <param name="store">Keeps the run's maps, and reads its records for its task terms.</param>
    /// <param name="fileSystem">The file system the map is kept on.</param>
    /// <param name="output">Hears a map that could not be made or read.</param>
    /// <param name="layout">The run's own paths.</param>
    /// <param name="agentsWork">What says the base, the main checkout, may hold agents' work.</param>
    /// <param name="place">The run's place, whose inputs say what its work is about.</param>
    /// <param name="run">The step, whose issue names terms where it triages one.</param>
    /// <param name="mapTokens">The workflow's <c>codebaseGraph.mapTokens</c>; 0 asks for no map.</param>
    /// <param name="reads">The digest of the step's read rules (<see cref="ReadsOf"/>), which names its map.</param>
    /// <param name="readable">Whether the step may read a file, by its path relative to the tree.</param>
    /// <param name="cancellationToken">Stops the reading of the base.</param>
    private static async Task<(string? Map, int Pages, string? Why)> MapOfAsync(
        ICodebaseGraphService graph,
        OrchestrationStore store,
        IFileSystem fileSystem,
        IHarnessOutput output,
        OrchestratorLayout layout,
        GraphAgentsWork agentsWork,
        FlowRunPlace place,
        FlowStepRun run,
        int mapTokens,
        string? reads,
        Func<string, bool> readable,
        CancellationToken cancellationToken)
    {
        if (mapTokens <= 0)
        {
            return (null, 0, null);
        }

        try
        {
            CodebaseGraphRead? @base = null;
            HarnessException? unread = null;

            if (!fileSystem.FileExists(layout.GraphMapFileOf(reads)))
            {
                // A base whose records do not read beside a view that does gives this step no map
                // (CodebaseGraphService.ReadOnlyOrUnreadAsync answers none): the pack and the tool say what the tree is, and
                // the step after this one makes the map where the base reads again. One that cannot be read at all - a lock
                // of the graph's journal another user holds among it - is raised, and said below in its refusal's words.
                (@base, unread) = await CodebaseGraphService.ReadOnlyOrUnreadAsync(graph, layout, null, agentsWork, cancellationToken).ConfigureAwait(false);
            }

            // The base read holds the graph until the map is made of it, or read as another step made it.
            using var making = @base;

            // Made or read under the map's own section, so steps that start together keep one map and are given one map's
            // bytes; another step that made it first is read as it made it. What only a map's making needs - the run's task
            // terms - is read only where it is made: a map already made is read whatever the run's state.
            var (first, pages) = store.MapOnce(layout, reads, () => @base is null ? null : CodebaseRepositoryMap.Make(new CodebaseGraphQueries(@base), TermsOf(place, run), mapTokens, readable), cancellationToken);
            return (first, pages, first is null ? unread is null ? "the run's graph holds no view of the main checkout" : HarnessException.CauseOf(unread).TrimEnd('.') : null);
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
        {
            output.Warn("reason", $"the repository map of run '{layout.Name}' was not made or read for '{run.Spelling}': {ReportText.Sentence(HarnessException.CauseOf(ex))} The step goes on without it; it is made where it is next pushed or asked for.");
            return (null, 0, HarnessException.CauseOf(ex).TrimEnd('.'));
        }
    }

    /// <summary>
    /// The run's task terms a map is made by: the words of its inputs - the request, a plan it was given - as the run's place
    /// holds them, and of the issue the step triages, split as a name is inside the maker.
    /// </summary>
    private static string TermsOf(FlowRunPlace place, FlowStepRun run)
        => string.Join("\n", place.Inputs.Values.Append(run.Issue is { } issue ? $"{issue.Title}\n{issue.Description}" : string.Empty).Where(text => text.Length > 0));

    /// <summary>
    /// Syncs the step's view by what a write or a command of its agent wrote (<see cref="AfterWrites.SyncGraphAsync"/>) - its
    /// tree the request's, the agent's worktree where it names one - its sync's record naming the step's instance and the
    /// tool, and makes the step's graph tool answer from the view it leaves; a sync that failed is kept in the run's sync
    /// log, which the next answer of the tests the changes affect over that view reads (<see cref="ItemAffected"/>), and
    /// answered for the step to be told.
    /// </summary>
    private static async Task<string?> AfterWriteAsync(ICodebaseGraphService graph, OrchestrationStore store, TimeProvider clock, CodebaseGraphSync request, string instance, StringComparison comparison, CodebaseGraphTool tool, AgentGraphWrite written, CancellationToken cancellationToken)
        => await AfterWrites.SyncGraphAsync(graph, store, clock, request with { Why = $"{instance}:{written.Tool}" }, written, comparison, tool, cancellationToken).ConfigureAwait(false);
}
