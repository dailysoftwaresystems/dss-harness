using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// A side-task's own codebase graph, under its records as a run's is under its own: seeded from
/// the newest graph of the repository's runs, side-tasks or main checkout at its opening, then incremental, synced again behind
/// its agent's writes and the runners of its that write the tree, on either client (<see cref="GraphBehindWrites"/>). Its agent is given the <c>graph</c> tool
/// with every operation its client serves and no narrowing, held to the side-task's own policy, and is pushed nothing of
/// the graph - pull, not push, as a step at <c>tools</c> is: each message reaches it as the person typed it, and the
/// repository map made at its opening and the context pack made from each message the person types are the pages the
/// tool's <c>map</c> and <c>pack</c> give, from page 1.
/// </summary>
public sealed class SideTaskGraph : IDisposable
{
    private readonly ICodebaseGraphService graph;
    private readonly IFileSystem files;
    private readonly IHostPlatform platform;
    private readonly IGitClient git;
    private readonly OrchestrationStore store;
    private readonly TimeProvider clock;
    private readonly CodebaseGraphSync request;
    private readonly SideTaskLayout layout;
    private readonly Execution.ILineMask? mask;

    /// <summary>The graph tool the side-task's agent was given last: the one a sync's view is handed to, which every later one is made from.</summary>
    private CodebaseGraphTool? tool;

    /// <summary>The syncs behind the agent's writes, of the whole side-task: one a turn leaves owed is made between the turns.</summary>
    private readonly GraphBehindWrites behind;

    /// <summary>
    /// The view the side-task answers from - the one read at the opening, then the one each check or sync of its tools'
    /// left in its place (<see cref="CodebaseGraphCheckAgain.Held"/>) - held while it is the one, the one before let go,
    /// until the side-task ends (<see cref="Dispose"/>): the one owner of every view of the side-task's, so each turn's
    /// tool and each message's pack is made from the last one, whichever tool's check or sync left it.
    /// </summary>
    private readonly CodebaseGraphViewHeld views = new();

    /// <summary>The side-task's graph over its records, not yet opened.</summary>
    /// <param name="graph">The one graph service every graph is read and written by.</param>
    /// <param name="files">The file system its records are written with.</param>
    /// <param name="platform">This machine.</param>
    /// <param name="git">Answers a body's file, as the tool reads it fresh.</param>
    /// <param name="store">Keeps the graph's lines beside the side-task's records.</param>
    /// <param name="clock">The clock its reads and writes are timed by.</param>
    /// <param name="repository">The repository whose main checkout is the graph's base.</param>
    /// <param name="layout">The side-task's own layout.</param>
    /// <param name="config">The configuration: its worktrees root, which the tool's state paths name, and what isolates the toolchain of a tree its turns write.</param>
    /// <param name="mask">The secrets the side-task holds, as its records and answers are masked by: what its graph tool keeps of an answer holds none.</param>
    public SideTaskGraph(
        ICodebaseGraphService graph,
        IFileSystem files,
        IHostPlatform platform,
        IGitClient git,
        OrchestrationStore store,
        TimeProvider clock,
        HarnessLayout repository,
        SideTaskLayout layout,
        HarnessConfig config,
        Execution.ILineMask? mask = null)
    {
        this.graph = graph;
        this.files = files;
        this.platform = platform;
        this.git = git;
        this.store = store;
        this.clock = clock;
        this.layout = layout;
        this.mask = mask;
        behind = new GraphBehindWrites((written, cancellationToken) => AfterWriteAsync(tool!, written, cancellationToken), clock);
        request = new CodebaseGraphSync(repository, layout.AsGraph, CodebaseGraphShape.Default, config.Worktrees?.Root ?? WorktreeSettings.DefaultRoot, Rebuild: false, $"the side-task '{layout.Name}' opened")
        {
            // Its turns write the tree it is opened in, those of the chat before this one among them.
            AgentsWork = new GraphAgentsWork(config, repository),
        };
    }

    /// <summary>
    /// Opens the graph: the whole first sync, seeded from the newest of the repository, and the view it leaves. The
    /// repository map is made once, from the base as it stands when the tool's <c>map</c> is first asked for a page
    /// (<see cref="MapPageAsync"/>), and served as it is for the rest of the side-task, a cache, while the pack and the tool's
    /// other operations say what the tree is now - whole, in pages, kept by the one owner of a map's files as a run's is
    /// (<see cref="OrchestrationStore.MapOnce"/>).
    /// </summary>
    /// <param name="cancellationToken">Stops the sync.</param>
    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        await graph.SyncAsync(request, cancellationToken).ConfigureAwait(false);

        _ = await ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Page <paramref name="page"/> of the side-task's one repository map, made from the base as it stands the first time a
    /// page is asked and kept, and read as it is after: a chat that asks for none waits for none.
    /// </summary>
    private async Task<GraphMapPage> MapPageAsync(int page, CancellationToken cancellationToken)
    {
        using var read = files.FileExists(layout.AsGraph.GraphMapFile) ? null : await graph.ReadOnlyAsync(layout.AsGraph, null, request.AgentsWork, cancellationToken).ConfigureAwait(false);
        var pages = store.MapOnce(layout.AsGraph, reads: null, () => read is null ? null : CodebaseRepositoryMap.Make(new CodebaseGraphQueries(read), terms: string.Empty, CodebaseGraphShape.Default.MapTokens), cancellationToken).Pages;

        return store.MapPage(layout.AsGraph, reads: null, pages, page);
    }

    /// <summary>
    /// What the side-task's agent is given its graph as, where the graph holds a view: the tool offered by the runtime
    /// among the harness's own, every operation its client serves and no narrowing, what it reads and an edit writes
    /// asked of the side-task's own policy - each refusal recorded as every denial is - each of its calls recorded in the
    /// side-task's graph lines, and the graph synced behind the agent's writes and writing runners, the tool answering
    /// from the view each sync leaves. Null where the side-task's graph holds nothing yet, and nothing is served.
    /// </summary>
    /// <param name="ground">The side-task's ground, as its turn is run under it: its policy is the tool's.</param>
    public AgentGraphSupport? Support(AgentPolicyGround ground)
    {
        ArgumentNullException.ThrowIfNull(ground);

        if (views.Current is not { } queries)
        {
            return null;
        }

        tool = Tool(queries, new AgentPolicy(files, platform, ground), Orchestration.Flow.FlowStepGraph.ReadsOf(ground));

        // Every operation its client serves, pack and map among them, each from page 1, for nothing of either is pushed:
        // the tool held for the whole chat pages the last message's pack, and the one map the side-task keeps wherever it
        // has one, by the rule a step's tool is offered it by.
        return new AgentGraphSupport(
            tool,
            line => store.AppendGraphStepLine(layout.Directory, line),
            behind,
            CodebaseGraphTool.Operations(write: true, narrow: false, pack: true, map: true));
    }

    /// <summary>
    /// Takes the person's message - each, whichever shape its client takes it in - as the work the tool answers for from now
    /// on, with a hold of the view it found: the tool's <c>pack</c> gives the context pack of it, from page 1, made as the
    /// first page is asked, and its <c>find</c> breaks its ties by how near each node is to it, found as the first tie asks,
    /// so the tool follows the last message and a message that asks for neither waits for neither. Nothing of it is pushed:
    /// the message reaches the agent as the person typed it. Nothing is taken where the side-task's graph holds nothing yet.
    /// </summary>
    /// <param name="message">The person's message, whole, as typed.</param>
    public void Follow(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        while (views.Current is { } view)
        {
            // A view a later one took the place of between the two is asked for again: the later one is held by then.
            if (view.Hold() is not { } hold)
            {
                continue;
            }

            var request = new ContextPackRequest(message, _ => true);
            Interlocked.Exchange(ref followed, new Followed(new ContextPackAsked(() => CodebaseContextPack.Make(view, request)), CodebaseContextPack.NearOf(view, request), hold))?.LetGo();
            return;
        }
    }

    /// <summary>The person's last message as the tool follows it, with its hold of the view it found (<see cref="CodebaseGraphRead.Hold"/>).</summary>
    /// <param name="Pack">Its context pack, whose pages the tool's <c>pack</c> gives.</param>
    /// <param name="Near">How near each node is to its work, which the tool's <c>find</c> breaks a tie by.</param>
    /// <param name="Hold">The hold of the view both are read from.</param>
    private sealed record Followed(ContextPackAsked Pack, GraphNearness Near, IDisposable Hold)
    {
        /// <summary>Ends the making of its pack, then lets go of the view.</summary>
        public void LetGo()
        {
            Pack.End();
            Hold.Dispose();
        }
    }

    /// <summary>
    /// The pages of the last message's pack; null before any message, and once the side-task ended. A message that comes as a page
    /// of the one before it is asked ends that one's pack, and the newer one's is given: it is what the agent now answers.
    /// </summary>
    private GraphTextPages? PackPages()
    {
        while (Volatile.Read(ref followed) is { } asked)
        {
            if (asked.Pack.TryPages(out var pages))
            {
                return pages;
            }

            Work.Step();
        }

        return null;
    }

    /// <summary>The last message, read by the tool at each <c>pack</c> and <c>find</c> - so a tool held for the whole chat, as Claude Code's one launch holds it, follows it as a tool made for each turn does; null before any, and once the side-task ended.</summary>
    private Followed? followed;

    /// <summary>
    /// Syncs the graph by what a write or a writing runner of the side-task's agent wrote (<see cref="AfterWrites.SyncGraphAsync"/>),
    /// its sync's record naming the write, and makes <paramref name="tool"/> and the context pack of the next message answer
    /// from the view it leaves; a sync that failed is kept in the side-task's sync log, and answered for the chat to be told. It holds the main
    /// tree's write lock while it runs, as the side-task's own writes do, so it never reads the tree once a fold has begun to write it; a lock that
    /// cannot be taken is a sync that failed.
    /// </summary>
    /// <param name="tool">The graph tool the side-task's agent is given.</param>
    /// <param name="written">What the agent wrote.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <returns>What the chat is told of a sync that failed; null where none did.</returns>
    /// <exception cref="UntoldPathException">Where a file the sync looked at leads cannot be told past a place, which is named.</exception>
    public async Task<string?> AfterWriteAsync(CodebaseGraphTool tool, AgentGraphWrite written, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(written);

        var synced = request with { Why = $"the side-task '{layout.Name}': {written.Tool}" };
        MachineWideHold tree;

        try
        {
            tree = await MainTreeWriteLock.HoldAsync(request.Repository.MainCheckoutRoot, cancellationToken).ConfigureAwait(false) ?? throw new OperationCanceledException(cancellationToken);
        }
        catch (Results.HarnessException ex) when (Results.KnownCauses.Answerable(ex))
        {
            return AfterWrites.Unsynced(store, clock, synced, written, written.Paths is null ? null : AfterWrites.BeneathOf(synced, written, platform.PathComparison), ex);
        }

        // The view the sync leaves is the tool's, taken by the side-task's holder: the next turn's tool and pack are made from it.
        using (tree)
        {
            return await AfterWrites.SyncGraphAsync(graph, store, clock, synced, written, platform.PathComparison, tool, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The view as it stands on disk, read only, held by the side-task's holder until a check's or a sync's view takes its
    /// place or the side-task ends; null where the side-task has no graph yet.
    /// </summary>
    private async Task<CodebaseGraphQueries?> ReadAsync(CancellationToken cancellationToken)
        => await graph.ReadOnlyAsync(layout.AsGraph, null, request.AgentsWork, cancellationToken).ConfigureAwait(false) is { } read
            ? views.Take(new CodebaseGraphQueries(read))
            : null;

    /// <summary>
    /// Lets go of the view the side-task answers from - the opening's read, or the view a check or a sync left in its place -
    /// and of the one its last message found.
    /// </summary>
    public void Dispose()
    {
        Interlocked.Exchange(ref followed, null)?.LetGo();
        behind.Dispose();
        views.Dispose();

        // A place a sync met that no call was left to raise ends the side-task in its own words, once the rest is let go.
        if (behind.TakeMet() is { } met)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(met);
        }
    }

    /// <summary>
    /// The tool over <paramref name="view"/>: every operation, no narrowing, a file re-extracted where an edit moved it -
    /// what it reads and what an edit writes asked of <paramref name="policy"/>, the side-task's own, as the run's graph tool
    /// asks its step's, and never what no graph lists - its answers' pages kept in the side-task's own
    /// <c>graph-pages</c> for the whole chat, read back under the read rules <paramref name="reads"/> names alone.
    /// </summary>
    private CodebaseGraphTool Tool(CodebaseGraphQueries view, AgentPolicy policy, string? reads)
        => new(
            view,
            new AgentFiles(git, files),
            files,
            CodebaseGraphService.PlacesOf(files, platform, view.Tree, request.WorktreesRoot, new PlacePolicy(policy.Read, policy.Write)),
            new CodebaseGraphCheckAgain(async (paths, cancellationToken) => new CodebaseGraphQueries((await graph.CheckAsync(request, paths, cancellationToken).ConfigureAwait(false)).Read), views) { Alone = (paths, cancellationToken) => graph.ReadAloneAsync(request, paths, cancellationToken) },
            () => followed?.Near,
            pages: new GraphPageStore(Path.Combine(layout.Directory, OrchestratorLayout.StepPagesDirectoryName), files, reads),
            mask: mask,
            pack: PackPages,
            map: MapPageAsync);
}
