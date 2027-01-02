using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Codebase;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// What an agent wrote, as what follows its writes reads it: the paths a tool of its wrote, moved or deleted, or a runner
/// it ran that writes the tree, which may have written anything in it.
/// </summary>
public sealed record AgentGraphWrite
{
    private AgentGraphWrite(string tool, IReadOnlyList<string>? paths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);

        Tool = tool;
        Paths = paths;
    }

    /// <summary>The tool that wrote or ran, as the agent called it: <c>create_file</c>, <c>graph</c>, <c>run_runner</c>.</summary>
    public string Tool { get; }

    /// <summary>
    /// The paths it wrote, absolute - a file written, moved or deleted, or a directory moved or deleted whole, at both ends of
    /// a move; null for a runner that writes the tree, which may have written anything in it.
    /// </summary>
    public IReadOnlyList<string>? Paths { get; }

    /// <summary>A write of <paramref name="paths"/> by <paramref name="tool"/>.</summary>
    /// <param name="tool">The tool, as the agent called it.</param>
    /// <param name="paths">The paths it wrote, absolute.</param>
    public static AgentGraphWrite Of(string tool, params IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return new(tool, paths);
    }

    /// <summary>A runner <paramref name="tool"/> ran that writes the tree, which may have written anything in it.</summary>
    /// <param name="tool">The tool, as the agent called it.</param>
    public static AgentGraphWrite Command(string tool) => new(tool, null);

    /// <summary>What <paramref name="writes"/> wrote, as one: every path of theirs, each once, or anything where one of them may have written anything, by each of their tools.</summary>
    /// <param name="writes">The writes, at least one.</param>
    public static AgentGraphWrite Together(IReadOnlyList<AgentGraphWrite> writes)
    {
        ArgumentNullException.ThrowIfNull(writes);

        return new(
            string.Join(", ", writes.Select(write => write.Tool).Distinct(StringComparer.Ordinal)),
            writes.Any(write => write.Paths is null) ? null : [.. writes.SelectMany(write => write.Paths!).Distinct(StringComparer.Ordinal)]);
    }
}

/// <summary>
/// What follows each write of an agent's run, on every client alike - the runtime's own file tools, the graph's edit and
/// a runner <c>run_runner</c> ran that writes the tree: the run's codebase graph told of it, whose sync goes on behind the write
/// (<see cref="GraphBehindWrites"/>), and a side-task's edit of the configuration said where a run is working over the tree.
/// </summary>
public static class AfterWrites
{
    /// <summary>
    /// Follows <paramref name="write"/>, a write or a writing runner of <paramref name="run"/>'s that ran: the run's graph told of
    /// it where the run is given one, which makes no write wait for a sync (<see cref="GraphBehindWrites.Wrote"/>) - and, for a side-task's
    /// write of <c>config.json</c> while a run is working over the tree, the chat told where the edit reaches.
    /// </summary>
    /// <param name="run">The run that wrote.</param>
    /// <param name="write">What it wrote.</param>
    /// <param name="events">Where the notices are emitted.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static async Task FollowAsync(AgentRun run, AgentGraphWrite write, IAgentEventSink events, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(events);

        if (write.Paths is { } paths)
        {
            run.Graph?.Tool?.WrittenOver(paths);
        }

        run.Graph?.Behind?.Wrote(write);

        if (ConfigurationNotice(run, write, comparison) is { } notice)
        {
            await events.EmitAsync(new Notice(notice)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What a side-task's chat is told where <paramref name="write"/> wrote the repository's <c>config.json</c> while a run is
    /// working over the tree: the edit reaches the run's steps that start after it, and never one under way, for the agents'
    /// configuration is read when each step starts, as its prompts are. Null where the run is no side-task's, no run is
    /// live, or the write is of another file - and for a command, whose writes are not named.
    /// </summary>
    /// <param name="run">The run that wrote.</param>
    /// <param name="write">What it wrote.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    internal static string? ConfigurationNotice(AgentRun run, AgentGraphWrite write, StringComparison comparison)
    {
        if (run.Ground is not { SideTask: true, LiveRun: { } liveRun } || write.Paths is not { Count: > 0 } paths)
        {
            return null;
        }

        var config = new Repository.HarnessLayout(run.Workspace.MainCheckout, run.Workspace.MainCheckout).ConfigFile;

        return paths.Any(path => FileSystem.PathContainment.AreSame(path, config, comparison)) && liveRun() is { } live
            ? $"run '{live}' is working over this tree: the edit of config.json reaches its steps that start after it, and never one under way"
            : null;
    }

    /// <summary>
    /// The one sync of a graph after an agent's write or a runner of its that writes the tree: the tree of <paramref name="request"/> - the agent's
    /// worktree where the request names one, else the main checkout - synced by the paths <paramref name="write"/> wrote
    /// beneath it (a directory naming every file beneath it, <see cref="ICodebaseGraphService.SyncPathsAsync"/>), or whole for
    /// such a runner; then <paramref name="tool"/>, which answers from that view, made to answer from the view the sync left -
    /// held by its owner's holder (<see cref="CodebaseGraphCheckAgain.Held"/>) in place of the one the holder held before,
    /// which lets go: a view an earlier check or sync left, or a side-task's opening read; a step's opening read is held
    /// by the step itself until it ends, never by the holder, so no check or sync of the step lets it go, and the first
    /// view the step's holder takes - a check's or a sync's, whichever comes first - lets go of none.
    /// A write outside the tree syncs nothing. A sync that cannot be made - a record that does not read, git that fails, a
    /// disk that refuses - stops nothing, the agent's write standing as written and the graph's records as they were (the tool
    /// reads a body fresh against its hash either way), and is said: a line of the graph's sync log that says why and what
    /// the view owes - each path it was given, or its whole tree - which every answer of the tests changes affect over that
    /// view takes as changed until a sync of it takes it: a path by a sync by paths that took it, or whole, or by a check that
    /// looked at the file there (<see cref="CodeGraphSyncLine.TakesAPlace"/>), and the whole tree by a whole sync
    /// (<see cref="CodeGraphSyncLine.OwedOf"/>); and what the run
    /// is told, naming each place, with that line where it could not be written. A file whose walk meets a place it could
    /// not see past is raised, naming the place, never a sync that failed.
    /// </summary>
    /// <param name="graph">The one graph service every graph is read and written by.</param>
    /// <param name="store">Keeps the line of a sync that failed in the graph's sync log.</param>
    /// <param name="clock">Dates that line.</param>
    /// <param name="request">The tree's sync, its <see cref="CodebaseGraphSync.Why"/> naming the write.</param>
    /// <param name="write">What the agent wrote.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <param name="tool">The graph tool answering from the tree's view.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <returns>What the run is told of a sync that failed; null where none did - the view the sync left is the tool's.</returns>
    /// <exception cref="FileSystem.UntoldPathException">Where a file the sync looked at leads cannot be told past a place, which is named.</exception>
    public static async Task<string?> SyncGraphAsync(
        ICodebaseGraphService graph,
        Orchestration.OrchestrationStore store,
        TimeProvider clock,
        CodebaseGraphSync request,
        AgentGraphWrite write,
        StringComparison comparison,
        CodebaseGraphTool tool,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(tool);

        IReadOnlyList<string>? paths = null;

        if (write.Paths is not null)
        {
            paths = BeneathOf(request, write, comparison);

            if (paths.Count == 0)
            {
                return null;
            }
        }

        // What the tool was told written by now is on the disk before the sync lists it.
        var through = tool.Writes;

        try
        {
            if (paths is null)
            {
                await graph.SyncAsync(request, cancellationToken).ConfigureAwait(false);
            }
            else if (await graph.SyncPathsAsync(request, paths, cancellationToken).ConfigureAwait(false) is null)
            {
                return null;
            }

            // The view as this process now holds it, no file named: what the sync just made, read with no git asked again.
            async Task<CodebaseGraphQueries> SyncedAsync(CancellationToken token)
                => new((await graph.CheckAsync(request, [], token).ConfigureAwait(false)).Read);

            // Once the sync is made its view is the tool's, whatever stops the next: one that gave way here would leave the tool behind its own records.
            await tool.RefreshAsync(SyncedAsync, through, CancellationToken.None).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return Unsynced(store, clock, request, write, paths, ex);
        }
    }

    /// <summary>The paths of <paramref name="write"/> beneath the tree of <paramref name="request"/>, relative to it, each once.</summary>
    internal static IReadOnlyList<string> BeneathOf(CodebaseGraphSync request, AgentGraphWrite write, StringComparison comparison)
        => [.. (write.Paths ?? []).Select(path => AgentPolicy.Beneath(request.Tree, path, comparison)).OfType<string>().Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// What a sync after <paramref name="write"/> that failed with <paramref name="failure"/> leaves: a line of the graph's
    /// sync log that says why and what the view owes - <paramref name="paths"/>, or its whole tree where they are null - and
    /// what the run is told of it, naming each place, with that line where it could not be written.
    /// </summary>
    /// <param name="store">Keeps the line.</param>
    /// <param name="clock">Dates it.</param>
    /// <param name="request">The sync that failed.</param>
    /// <param name="write">What it was to take in.</param>
    /// <param name="paths">The paths it was given, relative to the tree; null for the whole tree.</param>
    /// <param name="failure">Why it failed.</param>
    internal static string Unsynced(Orchestration.OrchestrationStore store, TimeProvider clock, CodebaseGraphSync request, AgentGraphWrite write, IReadOnlyList<string>? paths, Exception failure)
    {
        var view = request.Agent ?? CodebaseGraphService.BaseView;
        var wrote = paths is null ? $"{write.Tool} may have written anywhere in the tree" : $"{write.Tool} wrote {string.Join(", ", paths.Select(path => $"'{path}'"))}";
        var failed = $"{wrote}, and the view was not synced after it: {HarnessException.CauseOf(failure).TrimEnd('.')}";

        try
        {
            store.AppendGraphSync(request.Run, new CodeGraphSyncLine(clock.GetUtcNow(), view, request.Why, 0, 0, 0, 0, 0, 0) { Failed = failed, Owed = paths ?? [] });
        }
        catch (Exception unwritten) when (KnownCauses.FileFailure(unwritten) || unwritten is InvalidOperationException)
        {
            return $"the codebase graph's view '{view}' owes a sync: {failed}. The write stands; the line of the graph's sync log that says so was not written, so no answer of the tests changes affect takes it as changed: {HarnessException.CauseOf(unwritten).TrimEnd('.')}.";
        }

        return $"the codebase graph's view '{view}' owes a sync: {failed}. The write stands; every answer of the tests changes affect over the view takes {(paths is null ? "every test to be run until a whole sync of it goes through" : $"each of those places as changed until {CodeGraphSyncLine.TakesAPlace}")}.";
    }
}
