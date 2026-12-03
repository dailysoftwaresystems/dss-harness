using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>Syncs a run's one codebase graph with its trees: the main checkout, its base, and each agent's worktree, its view.</summary>
public interface ICodebaseGraphService
{
    /// <summary>
    /// Brings the run's graph of one tree up to date by a whole listing of it - the main checkout's, the base, or with an
    /// agent an agent's worktree's, its view, made against the base (the base first, where the run has none yet): reads
    /// only the files whose blob, claimant, claimant's version, or what <c>languages</c> decides of them changed since that tree was last synced - or since the newest earlier run's graph, where the run has none -
    /// those whose extract is gone, and those it could not read; a view reads none whose extract the base or an earlier
    /// sync of it made. Links again only what a change could have changed, where this process linked the tree before, and
    /// writes its records. Syncs of one tree wait for each other; syncs of different trees run side by side, a view's on
    /// one snapshot of the base.
    /// </summary>
    /// <param name="request">What to sync, how the workflow shapes it, and why.</param>
    /// <param name="cancellationToken">Stops the sync; what it wrote is the last whole manifest and the extracts before it.</param>
    /// <exception cref="HarnessException">
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or failed to list the tree
    /// (<see cref="HarnessExit.CommandFailed"/>); a record could not be read or written, by its cause.
    /// </exception>
    Task<CodebaseGraphSynced> SyncAsync(CodebaseGraphSync request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Brings the graph of one tree up to date by <paramref name="paths"/> alone, with no listing of the rest, after its
    /// reads either: git is asked what it holds of those paths, as a listing would say it, and each is kept, read again or
    /// taken out - the paths a fold wrote and deleted, as its verb reports them. Where the tree's HEAD moved since its last
    /// sync, every path git names changed between the commit that sync recorded and the one HEAD names now is taken too,
    /// so a commit made meanwhile that touched no path given leaves nothing as the older commit held it; where git cannot
    /// name them - that commit no longer held, or either naming none - the tree is synced whole.
    /// <see langword="null"/> where that tree has no graph yet: there is nothing to bring up to date.
    /// </summary>
    /// <param name="request">What to sync, how the workflow shapes it, and why; never a rebuild.</param>
    /// <param name="paths">The paths, relative to the tree with forward separators.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <exception cref="HarnessException">
    /// The tree's record does not read (<see cref="HarnessExit.Refused"/>), saying why: only a whole sync builds it again;
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or failed to list the paths
    /// (<see cref="HarnessExit.CommandFailed"/>); a record could not be read or written, by its cause.
    /// </exception>
    Task<CodebaseGraphSynced?> SyncPathsAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// The check every answer makes of the files it names, before it is given: each file's size and time against what the
    /// tree's graph recorded - trusted only where that time is older than the tree's last whole sync, as git trusts an
    /// entry older than its index - a file either of them moved, whose time is not older, or that could not be read listed
    /// again by its path, as a sync by paths lists it, and one whose blob moved or that could not be read read again, its
    /// view updated and linked again, on the spot, where any changed - its head as its last sync recorded it, and dirty
    /// where a file moved or went, since a check cannot tell a change committed since from one not - so what the answer is
    /// made from is each file as it is, and each extract it names is read before the check returns. A tree with no graph
    /// yet, or one this process holds neither a link nor a link result of, is synced whole first; a link or a submodule
    /// stands as it was listed.
    /// </summary>
    /// <param name="request">The tree, how the workflow shapes it, and why; never a rebuild.</param>
    /// <param name="paths">The files the answer names, relative to the tree with forward separators.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <exception cref="HarnessException">
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or failed to list or hash the tree
    /// (<see cref="HarnessExit.CommandFailed"/>); a record could not be read or written, by its cause.
    /// </exception>
    Task<CodebaseGraphChecked> CheckAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>Removes the view of <paramref name="agent"/>'s worktree from the run's graph, where it has one: the agent is gone.</summary>
    /// <param name="run">The run whose graph it is.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Cancels the wait for a sync of that view.</param>
    Task DropViewAsync(OrchestratorLayout run, string agent, CancellationToken cancellationToken = default);

    /// <summary>
    /// The run's graph as it stands on disk, read only: no gate taken, no sync, nothing written. The base, or the view of
    /// <paramref name="agent"/>'s worktree where one is asked - the overlay of what the worktree holds otherwise over the
    /// base as it stands, linked in memory from the extracts on disk. For the <c>query-codebase-graph</c> verb, where an
    /// answer is read by hand with no run under way, so what was served can be checked. <see langword="null"/> where the run
    /// has no graph, or the named view was not made yet; the file at a node's span is not read, so a body is read from the
    /// tree against this.
    /// </summary>
    /// <param name="run">The run whose graph it is.</param>
    /// <param name="agent">The agent whose view to read; <see langword="null"/> for the base.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// The base's manifest or the view's record is there and does not read, or the view stands on a base the graph no
    /// longer keeps (<see cref="HarnessExit.Refused"/>, saying why); a record could not be read at all, by its cause.
    /// </exception>
    Task<CodebaseGraphRead?> ReadOnlyAsync(OrchestratorLayout run, string? agent, CancellationToken cancellationToken = default);

    /// <summary>
    /// The paths the tree of <paramref name="request"/> - the main checkout, or the agent's worktree - holds otherwise than
    /// <paramref name="baseCommit"/>: every path git's diff against it and the untracked list name that a graph lists, by
    /// path - what a pack's first line counts and a step's <c>find</c> holds near, but for a step of a work item that starts
    /// from its changes: those are the item's own files.
    /// Nothing is read but git's lists.
    /// </summary>
    /// <param name="request">The tree, and how the workflow shapes its graph.</param>
    /// <param name="baseCommit">The commit the tree's work started from.</param>
    /// <param name="cancellationToken">Stops the lists.</param>
    /// <exception cref="HarnessException">
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or could not compare the tree with the commit - one
    /// the repository does not hold, for one (<see cref="HarnessExit.CommandFailed"/>).
    /// </exception>
    Task<IReadOnlyList<string>> DifferingAsync(CodebaseGraphSync request, string baseCommit, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the tree of <paramref name="request"/> holds otherwise than <paramref name="baseCommit"/>, change-first's ground
    /// for a step of no work item (value 371), an item's being <see cref="CompareAsync"/>'s: the paths
    /// <see cref="DifferingAsync"/> names, and each declaration added, changed or taken out
    /// (<see cref="CodebaseGraphChanges.Compared"/>) - each such file's blob at the base read as a sync reads a file, its size
    /// first, in memory and nothing written, beside its extract in <paramref name="read"/>, the view as the step's start
    /// synced it, and its lines now. A file the view keeps out as generated code, or one not read on a side, tells no
    /// declaration, and is said not compared, with why (<see cref="CodebaseGraphChanges.Uncompared"/>). No gate, no sync.
    /// </summary>
    /// <param name="request">The tree, and how the workflow shapes its graph.</param>
    /// <param name="read">The view of that tree, synced.</param>
    /// <param name="baseCommit">The commit the tree's work started from.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <exception cref="HarnessException">
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or could not compare the tree with the commit - one
    /// the repository does not hold, for one (<see cref="HarnessExit.CommandFailed"/>).
    /// </exception>
    Task<CodebaseGraphChanges> ChangesAsync(CodebaseGraphSync request, CodebaseGraphRead read, string baseCommit, CancellationToken cancellationToken = default);

    /// <summary>
    /// What each of <paramref name="files"/>' changes is, told by the sides given - what a file was and what it was made,
    /// wherever each is kept, and no commit compared: each declaration added, changed or taken out, as
    /// <see cref="ChangesAsync"/> tells them (<see cref="CodebaseGraphChanges.Compared"/>); what of the file no declaration
    /// tells, so each change of a file is told by one or by the other; and, where the file says what another made of it,
    /// which of it is not proved to stand apart from that and may be either's. A side is read as a sync reads a file, and
    /// one that cannot be read, that holds other bytes than were weighed, or that is kept out as generated code makes the
    /// file one that was not compared, with why.
    /// </summary>
    /// <remarks>
    /// Where <paramref name="reach"/> asks and a file a graph lists was compared, what the changes changed was before them
    /// is told too, of all of them together (<see cref="CodebaseGraphCompared.Before"/>, <see cref="CodebaseAffected.Before"/>):
    /// the request's tree's view is synced whole, then linked again in memory with every file compared at its side after
    /// the changes, and again with each at its side before them - so the two views differ by just what was compared,
    /// whatever way a change came and whatever the tree holds of it since - and the two are held to each other; nothing of
    /// those links is written. Where the run has no graph, or its view
    /// cannot be synced, that is said (<see cref="CodebaseGraphCompared.Unheld"/>) and the changes stand; no graph is ever
    /// made for it. Where it does not ask, no gate is taken and nothing is synced.
    /// </remarks>
    /// <param name="request">The tree the changes were made in, and how the workflow shapes its graph.</param>
    /// <param name="files">Each file's sides, each path once.</param>
    /// <param name="reach">Whether what the changes changed was before them is told: what reached what they took out, and all else no later view says.</param>
    /// <param name="cancellationToken">Stops the reads, and the sync.</param>
    /// <exception cref="HarnessException">
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or could not read the blobs
    /// (<see cref="HarnessExit.CommandFailed"/>).
    /// </exception>
    Task<CodebaseGraphCompared> CompareAsync(CodebaseGraphSync request, IReadOnlyList<CodeFileSides> files, bool reach, CancellationToken cancellationToken = default);
}

/// <summary>One sync asked of a run's graph.</summary>
/// <param name="Repository">The repository whose main checkout is the graph's base, and whose other runs a first sync seeds from.</param>
/// <param name="Run">The run whose graph it is.</param>
/// <param name="Shape">What the workflow's <c>codebaseGraph</c> says.</param>
/// <param name="WorktreesRoot">The configured worktrees root, which the tool's state paths name.</param>
/// <param name="Rebuild">Whether every file of the tree is extracted again, no extract reused.</param>
/// <param name="Why">What asked for it: a step, by its instance; a fold; a step's start; an answer's check.</param>
public sealed record CodebaseGraphSync(HarnessLayout Repository, OrchestratorLayout Run, CodebaseGraphShape Shape, string WorktreesRoot, bool Rebuild, string Why)
{
    /// <summary>The agent's worktree whose view is synced; <see langword="null"/> for the base.</summary>
    public CodebaseGraphWorktree? Worktree { get; init; }

    /// <summary>The agent whose worktree's view is synced; <see langword="null"/> for the base.</summary>
    public string? Agent => Worktree?.Agent;
}

/// <summary>An agent's worktree, whose view of a run's graph is synced: the two named together, or neither.</summary>
public sealed record CodebaseGraphWorktree
{
    /// <summary>Names <paramref name="agent"/>'s worktree at <paramref name="path"/>.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="path">Its worktree, absolute.</param>
    public CodebaseGraphWorktree(string agent, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Agent = agent;
        Path = path;
    }

    /// <summary>The agent.</summary>
    public string Agent { get; }

    /// <summary>Its worktree, absolute.</summary>
    public string Path { get; }
}

/// <summary>What one sync of a graph did and left.</summary>
/// <param name="Graph">The graph's directory.</param>
/// <param name="View">The view synced: <c>base</c>, or the agent's name.</param>
/// <param name="Commit">The commit the tree's HEAD named, as its view records it (<see cref="CodeGraphManifest.Head"/>); <see langword="null"/> where it named none yet.</param>
/// <param name="Dirty">Whether the tree held anything its HEAD does not, as its view records it (<see cref="CodeGraphManifest.Dirty"/>).</param>
/// <param name="Files">How many files the view keeps.</param>
/// <param name="Listed">How many files the tree listed that the view keeps, every one looked at; a sync by paths, how many it was given and found changed by what moved HEAD since the tree's last sync.</param>
/// <param name="Hashed">How many files git was asked the blob of to know what changed; the listing of each file read, once the reads are done, is not counted.</param>
/// <param name="Extracted">How many files an implementation read.</param>
/// <param name="Reused">How many files kept an extract already made, or a state already found.</param>
/// <param name="Removed">How many paths left the view.</param>
/// <param name="Nodes">How many nodes the view holds.</param>
/// <param name="Edges">How many edges.</param>
/// <param name="Languages">For each implementation that read a file, how many it read and the nodes they hold.</param>
/// <param name="Skipped">Every file the view lists and holds no declaration of, with its state and why.</param>
/// <param name="Seconds">How long the sync took.</param>
public sealed record CodebaseGraphSynced(
    string Graph,
    string View,
    string? Commit,
    bool Dirty,
    int Files,
    int Listed,
    int Hashed,
    int Extracted,
    int Reused,
    int Removed,
    int Nodes,
    int Edges,
    IReadOnlyList<CodebaseGraphLanguage> Languages,
    IReadOnlyList<CodebaseGraphSkipped> Skipped,
    double Seconds)
{
    /// <summary>Why the graph was built again whole, where it was.</summary>
    public string? Rebuilt { get; init; }

    /// <summary>The run whose graph the sync started from, where the run had none.</summary>
    public string? SeededFrom { get; init; }

    /// <summary>How many references linking found, where the sync linked: every one where it linked whole, those a change could have changed otherwise.</summary>
    public int? Resolved { get; init; }

    /// <summary>The digest of the base's manifest the view stands on: the base's own for the base, the one a view was made against for a view.</summary>
    public string Base { get; init; } = string.Empty;

    /// <summary>
    /// The files the graph could not read - their state <see cref="CodeFileStates.Unreadable"/>, each with why: what makes it
    /// incomplete, an implementation's defect among them.
    /// </summary>
    public IReadOnlyList<CodebaseGraphSkipped> Unreadable => [.. Skipped.Where(file => file.State == CodeFileStates.Unreadable)];
}

/// <summary>What one check of the files an answer names found, and the view the answer is made from.</summary>
/// <param name="Read">The view as it is once the check is made: each file it names as it is.</param>
/// <param name="Checked">How many of the files named the view holds, each looked at.</param>
/// <param name="Hashed">
/// How many git was asked of again, as a sync by their paths lists them: those whose size or time moved, were never recorded,
/// are not older than the tree's last whole sync, or could not be read.
/// </param>
/// <param name="Extracted">How many an implementation read again: those whose blob moved, or that could not be read.</param>
/// <param name="Removed">How many were gone, and left the view.</param>
public sealed record CodebaseGraphChecked(CodebaseGraphRead Read, int Checked, int Hashed, int Extracted, int Removed);

/// <summary>
/// One view of a run's graph as a sync or a check left it in this process, which an answer is made from: each file it keeps
/// with its entry and extract, and its nodes and edges.
/// </summary>
public sealed class CodebaseGraphRead
{
    private readonly IReadOnlyDictionary<string, CodeGraphFile>? _files;
    private readonly IReadOnlyDictionary<string, FileExtract> _checked;
    private readonly Func<string, CodeGraphFileEntry, FileExtract?> _stored;
    private readonly Lazy<CodeGraphSymbolsFile> _symbols;

    internal CodebaseGraphRead(string view, string tree, string? head, IReadOnlyDictionary<string, CodeGraphFileEntry> files, IReadOnlyDictionary<string, CodeGraphFile>? linked, IReadOnlyDictionary<string, FileExtract> checkedExtracts, Func<CodeGraphSymbolsFile> symbols, Func<string, CodeGraphFileEntry, FileExtract?> stored, CodeFileJoin? join = null)
    {
        View = view;
        Tree = tree;
        Head = head;
        Files = files;
        _files = linked;
        _checked = checkedExtracts;
        _stored = stored;
        _symbols = new Lazy<CodeGraphSymbolsFile>(symbols);
        Join = join;
    }

    /// <summary>
    /// The join of the tree's files its link made, where the view is of a tree linked in this run
    /// (<see cref="CodeGraphLinked.Join"/>): what a file the tree keeps out of its links reads is read against it, and the
    /// tree is not joined again; <see langword="null"/> for a view read back from the store.
    /// </summary>
    internal CodeFileJoin? Join { get; }

    /// <summary>The view: <c>base</c>, or the agent's name.</summary>
    public string View { get; }

    /// <summary>The tree it is of, absolute.</summary>
    public string Tree { get; }

    /// <summary>The commit the tree's HEAD named when it was last listed; <see langword="null"/> where it named none.</summary>
    public string? Head { get; }

    /// <summary>Every file the view keeps, by its path, with its entry.</summary>
    public IReadOnlyDictionary<string, CodeGraphFileEntry> Files { get; }

    /// <summary>Its nodes, each with its handle in the view, and its edges.</summary>
    public CodeGraphSymbolsFile Symbols => _symbols.Value;

    /// <summary>
    /// The extract of the file at <paramref name="path"/> as the view holds it - every node with its lines and digest; null
    /// where it keeps none. Each file the check named was read before the check returned, and is answered as it was; any
    /// other the process does not hold is read from the graph when asked, and is null where a sync since took it out.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    public FileExtract? Extract(string path)
        => !Files.TryGetValue(path, out var entry) || entry.Extract is null ? null
            : _files is not null && _files.TryGetValue(path, out var file) && file.Extract is { } held ? held
            : _checked.TryGetValue(path, out var read) ? read
            : _stored(path, entry);
}

/// <summary>One implementation's part of a graph.</summary>
/// <param name="Language">Its name.</param>
/// <param name="Files">How many files it read.</param>
/// <param name="Nodes">How many nodes they hold, their files' own among them.</param>
public sealed record CodebaseGraphLanguage(string Language, int Files, int Nodes);

/// <summary>A file a graph lists and holds no declaration of.</summary>
/// <param name="Path">Its path, relative to the tree.</param>
/// <param name="State">Its state.</param>
/// <param name="Why">Why.</param>
public sealed record CodebaseGraphSkipped(string Path, string State, string? Why);

/// <summary>A sync of a run's codebase graph ended: what it listed, read, reused and removed.</summary>
/// <param name="Graph">The graph's directory.</param>
/// <param name="View">The view synced.</param>
/// <param name="Why">What asked for it.</param>
/// <param name="Listed">How many files the tree listed that the graph keeps.</param>
/// <param name="Extracted">How many files an implementation read.</param>
/// <param name="Reused">How many kept what was found before.</param>
/// <param name="Removed">How many paths left the graph.</param>
/// <param name="Seconds">How long it took.</param>
public sealed record GraphSynced(string Graph, string View, string Why, int Listed, int Extracted, int Reused, int Removed, double Seconds) : RunEvent;

/// <inheritdoc cref="ICodebaseGraphService"/>
/// <param name="gitClient">Lists the trees.</param>
/// <param name="fileSystem">Reads their files, and the graph's records.</param>
/// <param name="store">Reads and writes the graph's records, strictly.</param>
/// <param name="extractors">Every implementation of the contract.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="identity">The tool's version, which the manifest names.</param>
/// <param name="output">Hears each sync.</param>
/// <param name="time">The clock.</param>
public sealed class CodebaseGraphService(
    IGitClient gitClient,
    IFileSystem fileSystem,
    OrchestrationStore store,
    CodeGraphExtractors extractors,
    IHostPlatform platform,
    IToolIdentityProvider identity,
    IHarnessOutput output,
    TimeProvider time) : ICodebaseGraphService
{
    /// <summary>The view a sync of the main checkout is.</summary>
    public const string BaseView = "base";

    /// <summary>
    /// The share of the machine's processors a sync reads files on: one of every this many, so a build beside it is not
    /// starved - and at least one.
    /// </summary>
    public const int ReadShare = 2;

    /// <summary>
    /// What no graph lists, and so never serves - the credential slots, the tool's own state, and the workflows' own files
    /// (<see cref="HarnessLayout.WorkflowsDirectoryRelative"/>): their prompts and agents are the text every step is
    /// given, so a pack seeded from a step's task would find them first and the repository's map would be theirs - as
    /// patterns relative to a tree's root: the one list a sync leaves out and a read of the graph by hand refuses.
    /// </summary>
    /// <param name="worktreesRoot">The configured worktrees root, which the tool's state paths name.</param>
    public static IReadOnlyList<string> NeverListed(string worktreesRoot) => [.. HarnessLayout.SecretSlots, .. HarnessLayout.StatePaths(worktreesRoot), HarnessLayout.WorkflowsDirectoryRelative];

    /// <summary>What this process holds of each graph, by its directory.</summary>
    private readonly ConcurrentDictionary<string, Graph> _graphs = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public Task<CodebaseGraphSynced> SyncAsync(CodebaseGraphSync request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var graph = GraphOf(request.Run);
        return graph.RunningAsync(() => SyncHeldAsync(graph, request, cancellationToken), this, request.Run, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<CodebaseGraphSynced?> SyncPathsAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(paths);

        var graph = GraphOf(request.Run);

        return graph.RunningAsync(
            async () =>
            {
                var gate = graph.GateOf(request.Agent);
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                Tree? made;
                CodeGraphManifest? before = null;

                try
                {
                    var sync = new Sync(this, graph, request, cancellationToken);

                    if (sync.Current() is not { } current)
                    {
                        // A record that does not read is said with why: only a whole sync builds it again.
                        if (sync.Unread is { } unread)
                        {
                            throw unread;
                        }

                        return null;
                    }

                    before = request.Agent is null ? current.Manifest : null;
                    made = await sync.PathsAsync(current, paths).ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }

                if (before is not null && made.Manifest is { } after && before.Digest != after.Digest)
                {
                    await RebaseViewsAsync(graph, request.Run, before, after, request.Why, cancellationToken).ConfigureAwait(false);
                }

                return made.Synced;
            },
            this,
            request.Run,
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<CodebaseGraphChecked> CheckAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(paths);

        var graph = GraphOf(request.Run);

        return graph.RunningAsync(
            async () =>
            {
                var gate = graph.GateOf(request.Agent);
                (Tree Tree, CodebaseGraphChecked Checked) checkedOut;
                CodeGraphManifest? before;

                // A tree this process holds neither a link nor a link result of - none yet, one held as its records say,
                // or one a sync that failed left it holding nothing of - is synced first, and looked at again under its
                // gate, so the check answers from its own link: a view restored from its record is never answered from the
                // base's.
                for (; ; )
                {
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

                    try
                    {
                        var sync = new Sync(this, graph, request, cancellationToken);

                        if (sync.Current() is { } current && current is { Linked: not null } or { Symbols: not null })
                        {
                            before = request.Agent is null ? current.Manifest : null;
                            checkedOut = await sync.CheckAsync(current, paths).ConfigureAwait(false);
                            break;
                        }
                    }
                    finally
                    {
                        gate.Release();
                    }

                    _ = await SyncHeldAsync(graph, request, cancellationToken).ConfigureAwait(false);
                }

                if (before is not null && checkedOut.Tree.Manifest is { } after && before.Digest != after.Digest)
                {
                    await RebaseViewsAsync(graph, request.Run, before, after, request.Why, cancellationToken).ConfigureAwait(false);
                }

                return checkedOut.Checked;
            },
            this,
            request.Run,
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task DropViewAsync(OrchestratorLayout run, string agent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);

        var graph = GraphOf(run);

        await graph.RunningAsync<object?>(
            async () =>
            {
                var gate = graph.GateOf(agent);
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

                try
                {
                    _store.DeleteGraphView(run, agent);
                    graph.Views.TryRemove(agent, out _);
                    graph.Standings.TryRemove(agent, out _);
                    graph.Unswept();
                }
                finally
                {
                    gate.Release();
                }

                return null;
            },
            this,
            run,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task<CodebaseGraphRead?> ReadOnlyAsync(OrchestratorLayout run, string? agent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Task.FromResult(ReadOnly(run, agent));
    }

    /// <inheritdoc cref="ReadOnlyAsync"/>
    private CodebaseGraphRead? ReadOnly(OrchestratorLayout run, string? agent)
    {
        // A record that is there and does not read is said with why, never taken for none.
        if (ManifestOrNull(run, out var unread) is not { } manifest)
        {
            return unread is null ? null : throw unread;
        }

        if (agent is null)
        {
            // Where the link result on disk is this manifest's and this build's linker's, it is read; else it is made again in memory.
            var baseTree = ReadSymbolsOrNull(run, manifest.Digest) is { } symbols
                ? new Tree(BaseView, manifest.Tree, manifest.Files, manifest.Files.Keys.ToHashSet(StringComparer.Ordinal), null, null, manifest.Digest) { Manifest = manifest, Symbols = symbols }
                : LinkedTree(run, BaseView, manifest.Tree, manifest.Files, manifest.Digest, keyNaming: manifest.KeyNaming, manifest: manifest);

            return ReadOf(run, baseTree, EmptyExtracts);
        }

        if (ViewOrNull(run, agent, out var refused) is not { } record)
        {
            return refused is null ? null : throw refused;
        }

        // A view held against a base no longer kept does not read until its next whole sync, as a sync finds it.
        if (record.Base != manifest.Digest)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"the codebase graph's view '{agent}' of run '{run.Name}' stands on a base the graph no longer keeps; its next whole sync makes it again against the base as it stands");
        }

        // A view is the overlay of its worktree over the base it stands on, linked in memory: its link result is on no disk.
        var files = Whole(manifest.Files, record);
        var viewTree = LinkedTree(run, agent, record.Tree, files, record.Base, keyNaming: manifest.KeyNaming, record: record);

        return ReadOf(run, viewTree, EmptyExtracts);
    }

    /// <summary>The view <paramref name="view"/> of <paramref name="files"/>, linked in memory from the extracts on disk, nothing written. The keys are joined under <paramref name="keyNaming"/>, the base manifest's where it named one.</summary>
    private Tree LinkedTree(OrchestratorLayout run, string view, string treePath, IReadOnlyDictionary<string, CodeGraphFileEntry> files, string @base, IReadOnlyList<string>? keyNaming = null, CodeGraphManifest? manifest = null, CodeGraphView? record = null)
    {
        var sorted = new SortedDictionary<string, CodeGraphFileEntry>(files.ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        var linked = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal);

        foreach (var (path, entry) in sorted)
        {
            linked[path] = Linked(path, entry, entry.Extract is { } name ? ExtractOrNull(run, name, path)?.Extract : null);
        }

        return new Tree(view, treePath, files, files.Keys.ToHashSet(StringComparer.Ordinal), linked, CodeGraphLinker.Link([.. sorted.Keys.Select(path => linked[path])], keyNaming), @base)
        {
            Manifest = manifest,
            View = record,
        };
    }

    /// <summary>
    /// The run's link result, where it reads and was made from the manifest of <paramref name="digest"/> by this build's
    /// linker; null where it is to be made again - none, one that does not read, or one of another manifest or linker.
    /// One that could not be read at all is no record that does not read, and fails the read.
    /// </summary>
    private CodeGraphSymbolsFile? ReadSymbolsOrNull(OrchestratorLayout run, string digest)
    {
        try
        {
            return _store.ReadGraphSymbols(run) is { } symbols && symbols.Graph == digest && symbols.Linker == CodeGraphLinker.Revision ? symbols : null;
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
        {
            return null;
        }
    }

    private static readonly IReadOnlyDictionary<string, FileExtract> EmptyExtracts = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

    /// <summary>The file <paramref name="path"/> as the linker is given it: a generated file under <c>generated: exclude</c> is listed and its extract kept, its declarations left out of the link.</summary>
    private static CodeGraphFile Linked(string path, CodeGraphFileEntry entry, FileExtract? extract)
        => new(path, entry.Language, entry.State == CodeFileStates.Generated ? null : extract);

    private Graph GraphOf(OrchestratorLayout run) => _graphs.GetOrAdd(run.GraphDirectory, _ => new Graph());

    /// <summary>
    /// A whole sync of the request's tree, under its gate - the base's own first sync before it, where a view is asked and
    /// the run has no base - and, where the base moved, every view held against its new manifest after. No gate is held
    /// while another is waited for but a view's by the base's own sync of it alone, so no two syncs wait on each other.
    /// </summary>
    /// <param name="graph">What this process holds of the run's graph.</param>
    /// <param name="request">The sync.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    private async Task<CodebaseGraphSynced> SyncHeldAsync(Graph graph, CodebaseGraphSync request, CancellationToken cancellationToken)
        => (await WholeHeldAsync(graph, request, cancellationToken).ConfigureAwait(false)).Synced;

    /// <inheritdoc cref="SyncHeldAsync"/>
    /// <returns>The tree as the sync left it.</returns>
    private async Task<Tree> WholeHeldAsync(Graph graph, CodebaseGraphSync request, CancellationToken cancellationToken)
    {
        if (request.Agent is { } agent)
        {
            // A view is made against the base: the run's first is made before the view's gate is taken, so no view's gate
            // is held while the base's sync holds every other view against what it made.
            var baseRequest = request with { Worktree = null, Rebuild = false };

            if (new Sync(this, graph, baseRequest, cancellationToken).Current() is null)
            {
                _ = await SyncBaseAsync(graph, baseRequest, firstOnly: true, cancellationToken).ConfigureAwait(false);
            }

            var gate = graph.GateOf(agent);
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                return await new Sync(this, graph, request, cancellationToken).WholeAsync().ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        }

        return await SyncBaseAsync(graph, request, firstOnly: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A whole sync of the base under its gate - or, where it is asked for a view's sake, none where another made the base
    /// while this one waited for the gate - and, where the base moved, every view held against its new manifest after.
    /// </summary>
    /// <param name="graph">What this process holds of the run's graph.</param>
    /// <param name="request">The sync of the base.</param>
    /// <param name="firstOnly">Whether the base is synced only where the run has none: a view's first sync needs one, not a newer one.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    private async Task<Tree> SyncBaseAsync(Graph graph, CodebaseGraphSync request, bool firstOnly, CancellationToken cancellationToken)
    {
        Tree made;
        CodeGraphManifest? before;

        await graph.BaseGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var sync = new Sync(this, graph, request, cancellationToken);

            if (firstOnly && sync.Current() is { } current)
            {
                return current;
            }

            before = graph.Base?.Manifest ?? ManifestOrNull(request.Run);
            made = await sync.WholeAsync().ConfigureAwait(false);
        }
        finally
        {
            graph.BaseGate.Release();
        }

        if (before is not null && made.Manifest is { } after && before.Digest != after.Digest)
        {
            await RebaseViewsAsync(graph, request.Run, before, after, request.Why, cancellationToken).ConfigureAwait(false);
        }

        return made;
    }

    /// <summary>
    /// Holds every view of the run against the base's new manifest, one at a time under its gate: a view's worktree did not
    /// change because the base moved, so its files are what they were, and its overlay is what of them the new base does not
    /// hold - the base's earlier entries among them, their extracts kept. A view made against a base this process no longer
    /// knows is left to its next sync, which lists its worktree; so is every view once a newer sync of the base holds them
    /// all, so none is put back on an older base. A view whose first sync is under way is among them: its gate is waited
    /// for, and its record held against the new base once written. A view that could not be held - its record not read or
    /// not written, or the views not listed - is said, a line of <c>sync.jsonl</c> and a warning, and left to its next
    /// sync: the base's sync stands as it went, and nothing it holds is let go but what it held of that view.
    /// </summary>
    private async Task RebaseViewsAsync(Graph graph, OrchestratorLayout run, CodeGraphManifest before, CodeGraphManifest after, string why, CancellationToken cancellationToken)
    {
        graph.Bases[before.Digest] = before;
        graph.Bases[after.Digest] = after;

        // The base each view stands on once held, as this rebase found it; where one is not known, every base is kept.
        var stand = new HashSet<string>(StringComparer.Ordinal);
        var known = true;
        IReadOnlyList<string> recorded;

        try
        {
            recorded = _store.GraphViews(run);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HarnessException)
        {
            // Each view this process knows is still held; one only its record names is left to its next sync.
            recorded = [];
            known = false;
            Unheld(run, null, why, ex);
        }

        foreach (var agent in recorded.Union(graph.ViewGates.Keys, StringComparer.Ordinal).ToList())
        {
            var gate = graph.GateOf(agent);
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                // A newer sync of the base holds every view against what it made, and keeps what they stand on: this
                // one's is no longer the base.
                if (graph.Base?.Base != after.Digest)
                {
                    return;
                }

                var view = ViewOrNull(run, agent);

                // A view with no record that reads stands on no base this rebase keeps: what this process held of it is
                // let go, and its next sync makes it again whole, as its record would have it.
                if (view is null)
                {
                    graph.Views.TryRemove(agent, out _);
                    continue;
                }

                if (view.Base == after.Digest || !graph.Bases.TryGetValue(view.Base, out var stood))
                {
                    stand.Add(view.Base);
                    continue;
                }

                var files = Whole(stood.Files, view);
                var (overlay, deleted) = Overlay(files, after.Files);
                var rebased = view with { Base = after.Digest, Files = overlay, Deleted = deleted };

                _store.WriteGraphView(run, rebased);

                if (graph.Views.TryGetValue(agent, out var tree))
                {
                    graph.Views[agent] = tree with { Base = after.Digest, View = rebased };
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // What this process held of it is let go: its next sync takes it as its record says, and lists its worktree.
                graph.Views.TryRemove(agent, out _);
                known = false;
                Unheld(run, agent, why, ex);
            }
            finally
            {
                gate.Release();
            }
        }

        // A manifest no view stands on is kept no longer.
        foreach (var digest in known ? graph.Bases.Keys.Where(digest => digest != after.Digest && digest != graph.Base?.Base && !stand.Contains(digest)).ToList() : [])
        {
            graph.Bases.TryRemove(digest, out _);
        }
    }

    /// <summary>
    /// Says that <paramref name="agent"/>'s view was not held against the base's new manifest by the base's sync that
    /// <paramref name="why"/> asked for, and why: a line of <c>sync.jsonl</c> for the view, and a warning. Where no agent
    /// is named, the views were not listed, and those only their records name are said in a warning alone.
    /// </summary>
    private void Unheld(OrchestratorLayout run, string? agent, string why, Exception ex)
    {
        if (agent is null)
        {
            _output.Warn("graph", $"the codebase graph's views of run '{run.Name}' that this process does not hold stand as they were ({why}): they could not be listed to be held against the base's new manifest: {ex.Message.TrimEnd('.')}. The base's sync went through; each view's next whole sync makes it again against the base as it stands.");
            return;
        }

        var failed = $"it was not held against the base's new manifest: {ex.Message.TrimEnd('.')}";

        try
        {
            _store.AppendGraphSync(run, new CodeGraphSyncLine(_time.GetUtcNow(), agent, why, 0, 0, 0, 0, 0, 0) { Failed = failed });
        }
        catch (Exception unwritten) when (unwritten is not OperationCanceledException)
        {
            failed += $"; and its line of the sync log was not written: {unwritten.Message.TrimEnd('.')}";
        }

        _output.Warn("graph", $"the codebase graph's view '{agent}' of run '{run.Name}' stands as it was ({why}): {failed}. The base's sync went through; the view's next whole sync makes it again against the base as it stands.");
    }

    /// <summary>Every file a view holds: the base's of <paramref name="baseFiles"/>, less what it deleted, its overlay over them.</summary>
    private static Dictionary<string, CodeGraphFileEntry> Whole(IReadOnlyDictionary<string, CodeGraphFileEntry> baseFiles, CodeGraphView view)
    {
        var deleted = view.Deleted.ToHashSet(StringComparer.Ordinal);
        var files = baseFiles.Where(file => !deleted.Contains(file.Key)).ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);

        foreach (var (path, entry) in view.Files)
        {
            files[path] = entry;
        }

        return files;
    }

    /// <summary>What of <paramref name="files"/>, a view's every file, <paramref name="baseFiles"/> does not hold alike, and what of the base it does not hold.</summary>
    private static (IReadOnlyDictionary<string, CodeGraphFileEntry> Overlay, IReadOnlyList<string> Deleted) Overlay(IReadOnlyDictionary<string, CodeGraphFileEntry> files, IReadOnlyDictionary<string, CodeGraphFileEntry> baseFiles)
        => (new SortedDictionary<string, CodeGraphFileEntry>(
                files.Where(file => !baseFiles.TryGetValue(file.Key, out var held) || !Alike(held, file.Value)).ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal),
                StringComparer.Ordinal),
            [.. baseFiles.Keys.Where(path => !files.ContainsKey(path)).Order(StringComparer.Ordinal)]);

    /// <summary>Whether two entries say one thing of a file: its blob and all that was found of it - when either was looked at aside.</summary>
    private static bool Alike(CodeGraphFileEntry one, CodeGraphFileEntry other) => one == other with { Mtime = one.Mtime };

    /// <summary>Whether two entries give the linker one file: the same extract, read by the same implementation, left out alike.</summary>
    private static bool SameFile(CodeGraphFileEntry one, CodeGraphFileEntry other)
        => one.Extract == other.Extract && one.Language == other.Language && (one.State == CodeFileStates.Generated) == (other.State == CodeFileStates.Generated);

    /// <summary>
    /// The view of <paramref name="agent"/>'s worktree, where the run has one that reads; null where it has none, or one that
    /// does not read - which its next sync makes again. One that could not be read at all is no record that does not read,
    /// and fails the sync.
    /// </summary>
    private CodeGraphView? ViewOrNull(OrchestratorLayout run, string agent) => ViewOrNull(run, agent, out _);

    /// <inheritdoc cref="ViewOrNull(OrchestratorLayout, string)"/>
    /// <param name="run">The run.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="unread">Why it does not read, where it is there and does not; null otherwise.</param>
    private CodeGraphView? ViewOrNull(OrchestratorLayout run, string agent, out HarnessException? unread)
    {
        unread = null;

        try
        {
            return _store.ReadGraphView(run, agent);
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
        {
            unread = ex;
            return null;
        }
    }

    /// <summary>
    /// The run's manifest, where it has one that reads; null where it has none, or one that does not read - which a whole
    /// sync builds again, saying why. One that could not be read at all is no record that does not read, and fails the sync.
    /// </summary>
    private CodeGraphManifest? ManifestOrNull(OrchestratorLayout run) => ManifestOrNull(run, out _);

    /// <inheritdoc cref="ManifestOrNull(OrchestratorLayout)"/>
    /// <param name="run">The run.</param>
    /// <param name="unread">Why it does not read, where it is there and does not; null otherwise.</param>
    private CodeGraphManifest? ManifestOrNull(OrchestratorLayout run, out HarnessException? unread)
    {
        unread = null;

        try
        {
            return _store.ReadGraphManifest(run);
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
        {
            unread = ex;
            return null;
        }
    }

    /// <summary>Removes every extract neither the base's manifest nor a view names: what a crash, an earlier state or a view gone left.</summary>
    private void RemoveUnnamed(OrchestratorLayout run)
    {
        if (!_fileSystem.DirectoryExists(run.GraphExtractsDirectory))
        {
            return;
        }

        var comparer = StringComparer.FromComparison(_platform.PathComparison);
        var named = new HashSet<string>(comparer);

        void Name(IEnumerable<CodeGraphFileEntry> entries)
        {
            foreach (var entry in entries.Where(entry => entry.Extract is not null))
            {
                named.Add(run.GraphExtractFile(entry.Extract!));
            }
        }

        // A record that does not read names nothing it can be trusted for: nothing is removed rather than something it needs.
        try
        {
            Name(_store.ReadGraphManifest(run)?.Files.Values ?? []);

            foreach (var agent in _store.GraphViews(run))
            {
                Name(_store.ReadGraphView(run, agent)?.Files.Values ?? []);
            }
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
        {
            return;
        }

        foreach (var file in _fileSystem.EnumerateFiles(run.GraphExtractsDirectory, recursive: true).Where(file => !named.Contains(file)).ToList())
        {
            _fileSystem.DeleteFile(file);
        }
    }

    /// <summary>What this process holds of one run's graph: the gate of each tree, the trees as their last syncs left them, and the syncs under way.</summary>
    private sealed class Graph
    {
        private readonly SemaphoreSlim _starting = new(1, 1);
        private int _running;

        /// <summary>
        /// Whether an extract may have been left that no record names: so at first, after a record was written in place of
        /// one that named an extract it does not, after a sync that did not end, and after a view was dropped.
        /// </summary>
        private int _unswept = 1;

        /// <summary>The base's gate: two syncs of it wait for each other.</summary>
        public SemaphoreSlim BaseGate { get; } = new(1, 1);

        /// <summary>Each view's gate, by its agent.</summary>
        public ConcurrentDictionary<string, SemaphoreSlim> ViewGates { get; } = new(StringComparer.Ordinal);

        private Tree? _base;

        /// <summary>The base as its last sync in this process left it; a view takes it whole, as one snapshot.</summary>
        public Tree? Base
        {
            get => Volatile.Read(ref _base);
            set => Volatile.Write(ref _base, value);
        }

        /// <summary>
        /// <paramref name="read"/>, the base as its records say, held as the base where this process holds none yet - else
        /// the one it holds: a view reads the base without its gate, and never puts back one older than a sync left.
        /// </summary>
        public Tree Adopt(Tree read) => Interlocked.CompareExchange(ref _base, read, null) ?? read;

        /// <summary>Each view as its last sync in this process left it, by its agent.</summary>
        public ConcurrentDictionary<string, Tree> Views { get; } = new(StringComparer.Ordinal);

        /// <summary>Each base manifest a view may stand on, by its digest: what a view is held against the next one from.</summary>
        public ConcurrentDictionary<string, CodeGraphManifest> Bases { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// For each tree, by its view, the size and time of each file a check found moved and its blob not: what the next
        /// check holds it to, so its file is hashed once.
        /// </summary>
        public ConcurrentDictionary<string, ConcurrentDictionary<string, (long Bytes, DateTime? Written, string? Blob)>> Standings { get; } = new(StringComparer.Ordinal);

        public SemaphoreSlim GateOf(string? agent) => agent is null ? BaseGate : ViewGates.GetOrAdd(agent, _ => new SemaphoreSlim(1, 1));

        /// <summary>Says that an extract a record named may be named by none now: the next sweep looks.</summary>
        public void Unswept() => Volatile.Write(ref _unswept, 1);

        /// <summary>
        /// Runs <paramref name="work"/> as one sync under way; the last to end, with none begun since, removes every
        /// extract no record names, where one may have been left - a sweep that fails is said, never fails the sync that
        /// ended, and is tried again by the next.
        /// </summary>
        public async Task<T> RunningAsync<T>(Func<Task<T>> work, CodebaseGraphService service, OrchestratorLayout run, CancellationToken cancellationToken)
        {
            await _starting.WaitAsync(cancellationToken).ConfigureAwait(false);
            Interlocked.Increment(ref _running);
            _starting.Release();

            try
            {
                return await work().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // What it read before it stopped is on disk, and no record may name it. A record that failed after
                // another was written may leave the records ahead of what this process holds, so the next sync takes each
                // tree as its records say; a stop never comes between a record and what the process holds of it.
                Unswept();

                if (ex is not OperationCanceledException)
                {
                    Volatile.Write(ref _base, null);
                    Views.Clear();
                }

                throw;
            }
            finally
            {
                if (Interlocked.Decrement(ref _running) == 0 && _starting.Wait(0))
                {
                    try
                    {
                        if (Volatile.Read(ref _running) == 0 && Interlocked.Exchange(ref _unswept, 0) == 1)
                        {
                            service.RemoveUnnamed(run);
                        }
                    }
                    catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
                    {
                        Unswept();
                        service._output.Warn("graph", $"the codebase graph of '{run.Name}' keeps extracts no record names, which were not removed: {ex.Message.TrimEnd('.')}. The next sync tries again.");
                    }
                    finally
                    {
                        _starting.Release();
                    }
                }
            }
        }
    }

    /// <summary>One tree's graph as a sync left it: its every file, the linker's files and link where it was linked in this process, and its record.</summary>
    /// <param name="Name">Its view: <c>base</c>, or the agent's name.</param>
    /// <param name="Path">The tree, absolute.</param>
    /// <param name="Entries">Every file it keeps.</param>
    /// <param name="Here">The paths whose entry was read in this tree: the ones whose size and time a check holds a file to.</param>
    /// <param name="Files">The linker's files, each with its extract; null where the tree was not linked in this process.</param>
    /// <param name="Linked">Its link, with what one made again from it needs; null where it was not linked in this process.</param>
    /// <param name="Base">The digest of the base's manifest it stands on.</param>
    private sealed record Tree(string Name, string Path, IReadOnlyDictionary<string, CodeGraphFileEntry> Entries, IReadOnlySet<string> Here, IReadOnlyDictionary<string, CodeGraphFile>? Files, CodeGraphLinked? Linked, string Base)
    {
        /// <summary>The base's manifest; null for a view.</summary>
        public CodeGraphManifest? Manifest { get; init; }

        /// <summary>A view's record; null for the base.</summary>
        public CodeGraphView? View { get; init; }

        /// <summary>The link result on disk, where it was read or written; null where neither.</summary>
        public CodeGraphSymbolsFile? Symbols { get; init; }

        /// <summary>
        /// The settings its configurations give its files (<see cref="CodeGraphSettings"/>), where it was linked in this process:
        /// what the next sync of it reads a file with first. Null where it was not.
        /// </summary>
        public CodeGraphSettings? Settings { get; init; }

        /// <summary>
        /// When its record was written by its last whole sync in this process, as the file system stamped it: a check
        /// trusts a file's recorded size and time only where that time is older, as git trusts an entry older than its
        /// index - a file written in the same tick as its look, or after it, may have changed again with neither moving.
        /// Null where no whole sync of it wrote its record in this process.
        /// </summary>
        public DateTime? Written { get; init; }

        /// <summary>The commit the tree's HEAD named.</summary>
        public string? Head => Manifest?.Head ?? View?.Head;

        /// <summary>What the sync that left it answered.</summary>
        public CodebaseGraphSynced Synced { get; init; } = null!;
    }

    /// <summary>One sync of one tree, holding what it read so no fact is read twice.</summary>
    private sealed class Sync
    {
        private readonly CodebaseGraphService _service;
        private readonly Graph _graph;
        private readonly CodebaseGraphSync _request;
        private readonly CancellationToken _cancellationToken;
        private readonly long _started;
        private readonly string _tree;
        private readonly string _view;
        private readonly OrchestratorLayout _run;
        private readonly CodebaseGraphShape _shape;
        private readonly List<CodeGraphExtractorVersion> _versions;

        /// <summary>Each file the sync could not name or found gone before it was hashed, once, by the name it is said by.</summary>
        private readonly SortedDictionary<string, CodebaseGraphSkipped> _unnamed = new(StringComparer.Ordinal);

        /// <summary>The paths whose entry was kept, unread: one made again while linking is then counted extracted alone.</summary>
        private readonly HashSet<string> _reusedPaths = new(StringComparer.Ordinal);

        /// <summary>The extract of each file this sync read, by its path: linked from memory, never read back from disk.</summary>
        private readonly ConcurrentDictionary<string, FileExtract> _read = new(StringComparer.Ordinal);

        /// <summary>The settings this sync reads a file with (<see cref="Settings"/>), once known.</summary>
        private CodeGraphSettings? _settings;

        /// <summary>The credential slots and the tool's own state under the run's worktrees root: what the graph never lists.</summary>
        private readonly IReadOnlyList<string> _never;
        private int _extracted;
        private int _reused;
        private int _hashed;

        /// <summary>How many files an earlier build listed <c>tooLarge</c> this sync reads again whole, said once it is done.</summary>
        private int _retired;

        /// <summary>
        /// Whether this sync listed the tree whole: only then may the listing after its reads list the tree whole, so a sync
        /// by paths, or a check, never has git hash a file it was not given.
        /// </summary>
        private bool _listedWhole;

        /// <summary>Where the tree's root itself leads, once a path was asked whether a link lies along it.</summary>
        private string? _reached;

        public Sync(CodebaseGraphService service, Graph graph, CodebaseGraphSync request, CancellationToken cancellationToken)
        {
            _service = service;
            _graph = graph;
            _request = request;
            _cancellationToken = cancellationToken;
            _started = service._time.GetTimestamp();
            _tree = request.Worktree?.Path ?? request.Repository.MainCheckoutRoot;
            _view = request.Agent ?? BaseView;
            _run = request.Run;
            _shape = request.Shape;
            _versions = [.. service._extractors.All.Select(extractor => new CodeGraphExtractorVersion(extractor.Language, extractor.Version))];
            _never = NeverListed(request.WorktreesRoot);
        }

        /// <summary>Why the tree's record does not read, where <see cref="Current"/> found it there and not reading; null otherwise.</summary>
        public HarnessException? Unread { get; private set; }

        /// <summary>
        /// The tree as it stands in the graph: as this process last left it, else as its records say - the base's manifest,
        /// or a view's record over the base it stands on - and null where it has none, or one that does not read
        /// (<see cref="Unread"/> says why).
        /// </summary>
        public Tree? Current()
        {
            if (_request.Agent is not { } agent)
            {
                // This process is the one that writes the run's graph: what it holds is the graph as it stands.
                if (_graph.Base is { } held)
                {
                    return held;
                }

                var read = _service.ManifestOrNull(_run, out var unread);
                Unread = unread;

                return read is { } manifest
                    ? _graph.Adopt(new Tree(BaseView, _tree, manifest.Files, manifest.Files.Keys.ToHashSet(StringComparer.Ordinal), null, null, manifest.Digest) { Manifest = manifest })
                    : null;
            }

            if (_graph.Views.TryGetValue(agent, out var view) && view.Path == _tree)
            {
                return view;
            }

            var record = _service.ViewOrNull(_run, agent, out var refused);
            Unread = refused;

            if (record is null || record.Tree != _tree || BaseOf(record.Base) is not { } stood)
            {
                return null;
            }

            return new Tree(agent, _tree, Whole(stood.Files, record), record.Files.Keys.ToHashSet(StringComparer.Ordinal), null, null, record.Base) { View = record };
        }

        /// <summary>The base's manifest of <paramref name="digest"/>, where this process or the disk still holds it.</summary>
        private CodeGraphManifest? BaseOf(string digest)
            => _graph.Bases.TryGetValue(digest, out var known) ? known
                : (_graph.Base?.Manifest ?? _service.ManifestOrNull(_run)) is { } current && current.Digest == digest ? current
                : null;

        /// <summary>
        /// A whole sync: the tree listed, each file kept or read, linked again from what this process linked of it - or of the
        /// base, for a view it has not made yet - and its records written.
        /// </summary>
        public async Task<Tree> WholeAsync()
        {
            if (_request.Agent is null)
            {
                return await BaseAsync().ConfigureAwait(false);
            }

            var baseTree = new Sync(_service, _graph, _request with { Worktree = null }, _cancellationToken).Current()
                ?? throw new InvalidOperationException("a view is synced after its base");
            var before = _request.Rebuild ? null : Current();
            var (listed, head, dirty) = await ListAsync(paths: null).ConfigureAwait(false);
            var sameReading = SameReading(baseTree.Manifest!);
            var entries = new SortedDictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);
            var here = new HashSet<string>(StringComparer.Ordinal);
            var toRead = new List<(string Path, string Blob)>();

            foreach (var (path, file) in listed)
            {
                var was = before?.Entries.GetValueOrDefault(path);
                var held = baseTree.Entries.GetValueOrDefault(path);

                // What the view held of the file, else what the base holds: a file whose extract either made is not read.
                if ((Kept(path, file, was, sameReading) ?? Kept(path, file, held, sameReading)) is { } kept)
                {
                    entries[path] = kept;

                    if (before?.Here.Contains(path) == true && Alike(was!, kept))
                    {
                        here.Add(path);
                    }
                }
                else
                {
                    toRead.Add((path, file.Blob!));
                }
            }

            foreach (var (path, entry) in await ReadAsync(toRead).ConfigureAwait(false))
            {
                entries[path] = entry;
                here.Add(path);
            }

            var from = before?.Linked is not null ? before : baseTree.Linked is not null ? baseTree : null;
            var linked = await LinkAsync(entries, from).ConfigureAwait(false);
            var (overlay, deleted) = Overlay(entries, baseTree.Entries);
            var view = new CodeGraphView(CodeGraphManifest.CurrentSchema, _request.Agent, _tree, baseTree.Base, head, dirty, _service._time.GetUtcNow(), overlay, deleted);

            _service._store.WriteGraphView(_run, view);
            _graph.Bases[baseTree.Base] = baseTree.Manifest!;
            Replaced(before?.Entries, entries);

            var removed = before is null ? 0 : before.Entries.Keys.Count(path => !entries.ContainsKey(path));
            var tree = new Tree(_view, _tree, entries, here.Where(overlay.ContainsKey).ToHashSet(StringComparer.Ordinal), linked.Files, linked.Linked, baseTree.Base)
            {
                View = view,
                Settings = linked.Settings,
                Written = Stamped(_run.GraphViewFile(_view)),
            };

            _graph.Views[_view] = tree;

            return tree with { Synced = Said(tree, entries, entries.Count, removed, linked.Linked, rebuilt: _request.Rebuild ? Rebuilding : null, seededFrom: null) };
        }

        /// <summary>
        /// A whole sync of the base: the main checkout listed against the run's manifest - or the newest earlier run's,
        /// where it has none - linked again from what this process linked of it where that is the manifest's, and its
        /// manifest and link result written.
        /// </summary>
        private async Task<Tree> BaseAsync()
        {
            var (previous, from, rebuilt, seededFrom) = Previous();
            var (listed, head, dirty) = await ListAsync(paths: null).ConfigureAwait(false);
            var sameReading = previous is not null && SameReading(previous);
            var entries = new SortedDictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);
            var toRead = new List<(string Path, string Blob)>();

            foreach (var (path, file) in listed)
            {
                var before = _request.Rebuild ? null : previous?.Files.GetValueOrDefault(path);

                if (Settled(path, file, before, sameReading, from) is { } kept)
                {
                    entries[path] = kept;

                    // A link or a submodule is listed without a read, and always kept: it counts as reused only where the
                    // graph had it, of that blob.
                    if (before is not null && before.Blob == kept.Blob)
                    {
                        _reusedPaths.Add(path);
                        _reused++;
                    }
                }
                else
                {
                    toRead.Add((path, file.Blob!));
                }
            }

            foreach (var (path, entry) in await ReadAsync(toRead).ConfigureAwait(false))
            {
                entries[path] = entry;
            }

            // A first sync seeded from another run's graph removed nothing from this run's: it had none.
            var removed = from is null ? previous?.Files.Keys.Count(path => !entries.ContainsKey(path)) ?? 0 : 0;

            return await WriteBaseAsync(previous, from is null && !_request.Rebuild, entries, head, dirty, entries.Count, removed, rebuilt, seededFrom, whole: true, written: null).ConfigureAwait(false);
        }

        /// <summary>
        /// The base linked - kept as it is where the manifest's digest did not change and its link result reads, linked again
        /// from what this process linked of the manifest it was otherwise - and its manifest and link result written.
        /// </summary>
        /// <param name="previous">The manifest the sync started from.</param>
        /// <param name="ownPrevious">Whether that is the run's own manifest, as this sync found it.</param>
        /// <param name="entries">Every file the base keeps now.</param>
        /// <param name="head">The commit the main checkout's HEAD named.</param>
        /// <param name="dirty">Whether it held anything its HEAD does not.</param>
        /// <param name="listed">How many files the sync listed, or was given.</param>
        /// <param name="removed">How many paths left the base.</param>
        /// <param name="rebuilt">Why it was built again whole, where it was.</param>
        /// <param name="seededFrom">The run it was seeded from, where it was.</param>
        /// <param name="whole">Whether the sync listed the whole tree, so its record's time is what a check holds a file's to.</param>
        /// <param name="written">For a sync that did not list the whole tree, the time its last whole sync's record was written.</param>
        private async Task<Tree> WriteBaseAsync(CodeGraphManifest? previous, bool ownPrevious, SortedDictionary<string, CodeGraphFileEntry> entries, string? head, bool dirty, int listed, int removed, string? rebuilt, string? seededFrom, bool whole, DateTime? written)
        {
            var files = new Dictionary<string, CodeGraphFileEntry>(entries, StringComparer.Ordinal);
            var digest = CodeGraphManifest.DigestOf(_versions, files);
            var held = _graph.Base is { } known && previous is not null && known.Base == previous.Digest && ownPrevious ? known : null;
            CodeGraphSymbolsFile? symbols = null;
            (IReadOnlyDictionary<string, CodeGraphFile>? Files, CodeGraphLinked? Linked, CodeGraphSettings? Settings) linked = (null, null, null);

            // A link made under other naming policies joined its keys otherwise: the files read alike, the link is made again.
            if (previous is not null && ownPrevious && previous.Digest == digest && SameNaming(previous))
            {
                linked = held?.Linked is not null && held.Base == digest ? (held.Files, held.Linked, held.Settings) : (null, null, null);

                // What this process wrote of the manifest as it stands is what the disk holds: it is not read back.
                symbols = held?.Symbols is { } kept && kept.Graph == digest ? kept : Symbols(digest);
            }

            var made = false;

            if (symbols is null)
            {
                made = true;
                linked = await LinkAsync(entries, held?.Linked is not null ? held : null).ConfigureAwait(false);

                // An extract that did not read was made again while linking: the manifest names what was made.
                files = new Dictionary<string, CodeGraphFileEntry>(entries, StringComparer.Ordinal);
                digest = CodeGraphManifest.DigestOf(_versions, files);
                symbols = SymbolsOf(linked.Linked!, digest);
            }

            var manifest = new CodeGraphManifest(CodeGraphManifest.CurrentSchema, _service._identity.Current.Version, _versions, _tree, head, dirty, _service._time.GetUtcNow(), files, digest)
            {
                Languages = _shape.Languages,
                KeyNaming = _shape.KeyNaming is null ? null : [.. _shape.KeyNaming],
                Claims = CodebaseGraphShape.ClaimsOf(_shape.Claims),
            };

            _service._store.WriteGraphManifest(_run, manifest);
            Replaced(ownPrevious ? previous?.Files : null, files);

            // A link result made from the manifest as it stands is kept as it is; one made again is written after it.
            if (made)
            {
                _service._store.WriteGraphSymbols(_run, symbols);
            }

            var tree = new Tree(BaseView, _tree, files, files.Keys.ToHashSet(StringComparer.Ordinal), linked.Files, linked.Linked, digest)
            {
                Manifest = manifest,
                Symbols = symbols,
                Settings = linked.Settings,
                Written = whole ? Stamped(_run.GraphManifestFile) : written,
            };

            _graph.Base = tree;

            return tree with { Synced = Said(tree, files, listed, removed, linked.Linked, rebuilt, seededFrom) };
        }

        /// <summary>
        /// A sync of <paramref name="paths"/> alone - and, where the tree's HEAD moved since its last sync, of every path git
        /// names changed between the commit that sync recorded and the one HEAD names now: git asked what it holds of them, as
        /// a listing would say it, and each kept, read again or taken out of the tree's graph; then linked again and its
        /// records written. Where git cannot name them - that commit no longer held, or either naming none - the tree is
        /// synced whole.
        /// </summary>
        public async Task<Tree> PathsAsync(Tree current, IReadOnlyList<string> paths)
        {
            // HEAD is asked before anything is listed, so the head recorded is never newer than what was taken.
            var head = await HeadAsync().ConfigureAwait(false);
            var asked = new List<string>();

            foreach (var path in paths.Distinct(StringComparer.Ordinal))
            {
                // A path the graph's records cannot name is said, as a listing says it, and never asked of git.
                if (Unnameable(path))
                {
                    _ = Kept(new GitName(path, IsUtf8: true), _unnamed);
                    continue;
                }

                asked.Add(path);
            }

            // What moved HEAD may have changed files no path given names - a commit made in the tree meanwhile - and the
            // graph holds each as the commit it recorded does: each is taken too.
            if (!string.Equals(head, current.Head, StringComparison.Ordinal))
            {
                if (await CommittedBetweenAsync(current.Head, head).ConfigureAwait(false) is not { } committed)
                {
                    return await WholeAsync().ConfigureAwait(false);
                }

                var given = asked.ToHashSet(StringComparer.Ordinal);

                foreach (var name in committed)
                {
                    if (Kept(name, _unnamed) && given.Add(name.Text))
                    {
                        asked.Add(name.Text);
                    }
                }
            }

            var (listed, _, _) = await ListAsync(asked, withHead: false).ConfigureAwait(false);

            // A path that names a directory - one moved or deleted whole - names every file beneath it: each git lists there
            // now, and each the tree's graph holds there, gone where git lists none. A file is never taken for one.
            asked = Beneath(asked, listed, current.Entries);

            var changed = asked.Count(path => listed.TryGetValue(path, out var file) ? current.Entries.GetValueOrDefault(path)?.Blob != file.Blob : current.Entries.ContainsKey(path));

            return await ApplyAsync(current, asked.ToDictionary(path => path, path => listed.GetValueOrDefault(path), StringComparer.Ordinal), head, changed > 0, asked.Count).ConfigureAwait(false);
        }

        /// <summary>
        /// <paramref name="asked"/>, each path that names neither a file git lists nor one the tree keeps taken as every file
        /// beneath it - those of <paramref name="listed"/> and those of <paramref name="kept"/> - in its place: a directory
        /// moved or deleted whole, whose files are what the sync takes. One that names nothing beneath it either stays, as a
        /// file gone.
        /// </summary>
        private static List<string> Beneath(List<string> asked, IReadOnlyDictionary<string, Listed> listed, IReadOnlyDictionary<string, CodeGraphFileEntry> kept)
        {
            var taken = new List<string>();
            var given = new HashSet<string>(StringComparer.Ordinal);

            foreach (var path in asked)
            {
                List<string> under = listed.ContainsKey(path) || kept.ContainsKey(path)
                    ? []
                    : [.. listed.Keys.Concat(kept.Keys).Where(file => file.StartsWith(path + "/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

                taken.AddRange((under.Count > 0 ? under : [path]).Where(given.Add));
            }

            return taken;
        }

        /// <summary>
        /// The check of <paramref name="paths"/>: each one the tree keeps looked at, and a file whose size or time moved - or
        /// was never recorded, is not older than the tree's last whole sync (<see cref="Tree.Written"/>), or could not be read
        /// - listed again as a sync by its path lists it; one whose blob moved read again, one that is a link now kept as one,
        /// one gone taken out - but one a link lies along, kept as a link - and one that could not be read read again, taken
        /// where it reads now and changing nothing where
        /// it still does not; the tree linked again and written where any changed - its head as its last sync recorded it, and
        /// dirty where a file moved or went; then each extract the files name read, before any sync can take it out.
        /// </summary>
        public async Task<(Tree Tree, CodebaseGraphChecked Checked)> CheckAsync(Tree current, IReadOnlyList<string> paths)
        {
            var standings = _graph.Standings.GetOrAdd(_view, _ => new(StringComparer.Ordinal));

            // A link or a submodule the graph does not read stands as it was listed: there is no file of it to look at.
            var named = paths.Distinct(StringComparer.Ordinal)
                .Where(path => current.Entries.TryGetValue(path, out var entry) && entry.State is not (CodeFileStates.Link or CodeFileStates.Submodule))
                .ToList();
            var moved = new Dictionary<string, Listed?>(StringComparer.Ordinal);
            var toList = new List<(string Path, FileStanding Standing)>();

            foreach (var path in named)
            {
                var entry = current.Entries[path];
                var standing = _service._fileSystem.StandingOf(Absolute(path));

                // A file not there is gone, but where a link lies along it - its directory replaced by one leading where no
                // such file is - which makes it a link, as a listing lists it: git is asked of neither.
                if (standing is null)
                {
                    moved[path] = ThroughLink(path) ? new Listed(null, Link: true, Submodule: false) : null;
                    continue;
                }

                // A file the tree could not read is read again by every check, as by every sync, whatever its blob.
                if (entry.State == CodeFileStates.Unreadable)
                {
                    toList.Add((path, standing));
                    continue;
                }

                // What was recorded of the file of this blob: by a check that found it moved and its blob not, else by its read.
                var recorded = standings.TryGetValue(path, out var seen) && seen.Blob == entry.Blob ? (seen.Bytes, seen.Written)
                    : current.Here.Contains(path) ? (entry.Bytes, entry.Mtime)
                    : default((long Bytes, DateTime? Written)?);

                // Trusted only where its time is older than the tree's last whole sync, as git trusts an entry older than
                // its index: one written in the tick it was looked at, or after, may have been written again since with
                // neither its size nor its time moving. The order only ever asks git again: what is trusted is equal.
                if (recorded is not { Written: { } at } stood || current.Written is not { } synced || at >= synced
                    || stood.Bytes != standing.Length || at != standing.Written)
                {
                    toList.Add((path, standing));
                }
            }

            // The one question every listing asks, asked of these paths alone: the index's blob where git finds a file clean -
            // which is no hash of what it holds where git would clean it otherwise - the one git gives its working file where
            // it changed, a link where one lies along it, and none where it went.
            var (listed, _, _) = await ListAsync([.. toList.Select(file => file.Path)], withHead: false).ConfigureAwait(false);
            var unread = new List<(string Path, string Blob)>();

            foreach (var (path, standing) in toList)
            {
                var entry = current.Entries[path];

                if (listed.GetValueOrDefault(path) is not { } file)
                {
                    moved[path] = null;
                }
                else if (file is not { Link: false, Submodule: false } || file.Blob != entry.Blob)
                {
                    moved[path] = file;
                }
                else if (entry.State == CodeFileStates.Unreadable)
                {
                    unread.Add((path, file.Blob!));
                }
                else
                {
                    standings[path] = (standing.Length, standing.Written, file.Blob);
                }
            }

            // A file the tree could not read, its blob as it was, is read again: the tree takes what reads now, and one that
            // still does not changes nothing and writes nothing.
            var reread = (await ReadAsync(unread).ConfigureAwait(false))
                .Where(file => file.Entry.State != CodeFileStates.Unreadable)
                .ToDictionary(file => file.Path, file => file.Entry, StringComparer.Ordinal);
            var tree = current;

            // The tree keeps the head its last sync recorded, which a check does not ask: a file that moved or went may hold
            // what that head does not - committed since or not, the check cannot tell - so the tree is recorded dirty, as a
            // sync by paths records it. A file read again, its blob as it was, is no change of it.
            if (moved.Count > 0 || reread.Count > 0)
            {
                tree = await ApplyAsync(current, moved, current.Head, dirty: moved.Count > 0, moved.Count + reread.Count, reread).ConfigureAwait(false);
            }

            // The extracts the answer is made from are read while this check is a sync under way, which no sweep comes
            // between: one read after it returned could be gone. The read holds them once they are.
            var extracts = new Dictionary<string, FileExtract>(StringComparer.Ordinal);
            var read = _service.ReadOf(_run, tree, extracts);

            foreach (var path in named)
            {
                if (read.Extract(path) is { } extract)
                {
                    extracts[path] = extract;
                }
            }

            return (tree, new CodebaseGraphChecked(read, named.Count, toList.Count, _extracted, moved.Values.Count(file => file is null)));
        }

        /// <summary>
        /// The tree's graph with each of <paramref name="asked"/> made what git says of it - kept where its blob and reading
        /// did not change, read again where they did, taken out where git holds none - and each of <paramref name="read"/>
        /// taken as it was read already, linked again and written.
        /// </summary>
        private async Task<Tree> ApplyAsync(Tree current, IReadOnlyDictionary<string, Listed?> asked, string? head, bool dirty, int listed, IReadOnlyDictionary<string, CodeGraphFileEntry>? read = null)
        {
            var entries = new SortedDictionary<string, CodeGraphFileEntry>(current.Entries.ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal), StringComparer.Ordinal);
            var here = current.Here.ToHashSet(StringComparer.Ordinal);
            var toRead = new List<(string Path, string Blob)>();
            var removed = 0;
            var sameReading = current.Manifest is { } manifest ? SameReading(manifest) : BaseOf(current.Base) is { } stood && SameReading(stood);

            foreach (var (path, file) in asked)
            {
                if (file is null)
                {
                    removed += entries.Remove(path) ? 1 : 0;
                    here.Remove(path);
                    continue;
                }

                var baseEntry = current.View is not null ? BaseOf(current.Base)?.Files.GetValueOrDefault(path) : null;

                if ((Kept(path, file, entries.GetValueOrDefault(path), sameReading) ?? Kept(path, file, baseEntry, sameReading)) is { } kept)
                {
                    entries[path] = kept;
                }
                else
                {
                    toRead.Add((path, file.Blob!));
                }
            }

            var made = await ReadAsync(toRead).ConfigureAwait(false);

            foreach (var (path, entry) in made.Concat(read?.Select(file => (file.Key, file.Value)) ?? []))
            {
                entries[path] = entry;
                here.Add(path);
            }

            if (current.Manifest is { } before)
            {
                return await WriteBaseAsync(before, ownPrevious: true, entries, head ?? before.Head, before.Dirty || dirty, listed, removed, rebuilt: null, seededFrom: null, whole: false, current.Written).ConfigureAwait(false);
            }

            var baseTree = BaseOf(current.Base) ?? throw new InvalidOperationException("a view stands on a base this process holds");
            var linked = await LinkAsync(entries, current.Linked is not null ? current : null).ConfigureAwait(false);
            var (overlay, deleted) = Overlay(entries, baseTree.Files);
            var view = current.View! with { Head = head ?? current.View!.Head, Dirty = current.View!.Dirty || dirty, SyncedAt = _service._time.GetUtcNow(), Files = overlay, Deleted = deleted };

            _service._store.WriteGraphView(_run, view);
            Replaced(current.Entries, entries);

            var tree = new Tree(_view, _tree, entries, here.Where(overlay.ContainsKey).ToHashSet(StringComparer.Ordinal), linked.Files, linked.Linked, current.Base) { View = view, Written = current.Written, Settings = linked.Settings };
            _graph.Views[_view] = tree;

            return tree with { Synced = Said(tree, entries, listed, removed, linked.Linked, rebuilt: null, seededFrom: null) };
        }

        /// <summary>What this sync answers and records - a line of <c>sync.jsonl</c> and a <see cref="GraphSynced"/> event - for <paramref name="tree"/>.</summary>
        private CodebaseGraphSynced Said(Tree tree, IReadOnlyDictionary<string, CodeGraphFileEntry> files, int listed, int removed, CodeGraphLinked? linked, string? rebuilt, string? seededFrom)
        {
            var symbols = tree.Symbols ?? (linked is not null ? SymbolsOf(linked, tree.Base) : null) ?? Symbols(tree.Base);
            var seconds = Math.Round(_service._time.GetElapsedTime(_started).TotalSeconds, 3);
            List<CodebaseGraphSkipped> skipped = [.. _unnamed.Values.Concat(files.Where(file => !Declares(file.Value)).Select(file => new CodebaseGraphSkipped(file.Key, file.Value.State, file.Value.Why)))];

            _service._store.AppendGraphSync(_run, new CodeGraphSyncLine(_service._time.GetUtcNow(), _view, _request.Why, listed, _hashed, _extracted, _reused, removed, seconds)
            {
                Rebuilt = rebuilt,
                SeededFrom = seededFrom,
                Resolved = linked?.References,
                Unreadable = skipped.Count(file => file.State == CodeFileStates.Unreadable),
            });
            _service._output.Publish(new GraphSynced(_run.GraphDirectory, _view, _request.Why, listed, _extracted, _reused, removed, seconds));

            // The retired state is said by the sync that leaves it behind, once: the next finds none of it.
            if (Interlocked.Exchange(ref _retired, 0) is var retired and > 0)
            {
                _service._output.Info("graph", $"the codebase graph of run '{_run.Name}' read {ReportText.Counted(retired, "file")} an earlier build of this tool listed {CodeFileStates.TooLarge}, when the graph left a file past a size unread: every file it claims is read whole now, whatever its size.");
            }

            return new CodebaseGraphSynced(
                _run.GraphDirectory,
                _view,
                tree.Head,
                tree.Manifest?.Dirty ?? tree.View?.Dirty ?? false,
                files.Count,
                listed,
                _hashed,
                _extracted,
                _reused,
                removed,
                symbols?.Nodes.Count ?? 0,
                symbols?.Edges.Count ?? 0,
                Languages(files, symbols),
                skipped,
                seconds)
            {
                Rebuilt = rebuilt,
                SeededFrom = seededFrom,
                Resolved = linked?.References,
                Base = tree.Base,
            };
        }

        /// <summary>
        /// Says to the next sweep that a record now holding <paramref name="after"/> was written in place of one holding
        /// <paramref name="before"/> that named an extract it does not - read again, removed, or no longer read - or in place
        /// of one this sync did not hold.
        /// </summary>
        private void Replaced(IReadOnlyDictionary<string, CodeGraphFileEntry>? before, IReadOnlyDictionary<string, CodeGraphFileEntry> after)
        {
            if (before is null || before.Any(file => file.Value.Extract is { } extract && after.GetValueOrDefault(file.Key)?.Extract != extract))
            {
                _graph.Unswept();
            }
        }

        /// <summary>
        /// Whether the tree is read as <paramref name="manifest"/>'s files were: by the same implementations at the same
        /// versions, under the same languages and the same mapped claims (<see cref="CodebaseGraphShape.SameClaims"/>). The
        /// naming policies join no file's reading, so they are not asked here: the join is derived whole at every link, and
        /// a link made under others is made again (<see cref="SameNaming"/>).
        /// </summary>
        private bool SameReading(CodeGraphManifest manifest)
            => manifest.Extractors.SequenceEqual(_versions)
                && (manifest.Languages ?? []).SequenceEqual(_shape.Languages ?? [], StringComparer.Ordinal)
                && (manifest.Languages is null) == (_shape.Languages is null)
                && CodebaseGraphShape.SameClaims(manifest.Claims, _shape.Claims);

        /// <summary>Whether <paramref name="manifest"/>'s link joined its keys under the naming policies the shape names: one link made under others is made again.</summary>
        private bool SameNaming(CodeGraphManifest manifest)
            => CodebaseGraphShape.NamingOf(manifest.KeyNaming).SequenceEqual(CodebaseGraphShape.NamingOf(_shape.KeyNaming), StringComparer.Ordinal);

        /// <summary>The entry of <paramref name="file"/> kept from <paramref name="before"/>, where it is of that blob and nothing else that decides it changed; null otherwise.</summary>
        private CodeGraphFileEntry? Kept(string path, Listed file, CodeGraphFileEntry? before, bool sameReading)
        {
            before = _request.Rebuild ? null : before;

            if (Settled(path, file, before, sameReading, null) is not { } kept)
            {
                return null;
            }

            if (before is not null && before.Blob == kept.Blob)
            {
                _reusedPaths.Add(path);
                _reused++;
            }

            return kept;
        }

        /// <summary>
        /// What the sync starts from: the run's own manifest; where it has none, the newest manifest that reads of the
        /// repository's other runs and side-tasks, whose extracts are copied as they are reused; and why the graph is
        /// built again whole, where it is.
        /// </summary>
        private (CodeGraphManifest? Manifest, OrchestratorLayout? From, string? Rebuilt, string? SeededFrom) Previous()
        {
            CodeGraphManifest? own;

            try
            {
                own = _service._store.ReadGraphManifest(_run);
            }
            catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
            {
                return (null, null, _request.Rebuild ? Rebuilding : $"its manifest did not read, and a graph is never guessed at: {ex.Message}", null);
            }

            // Asked to rebuild, the graph keeps nothing it read, and counts what left it all the same.
            if (_request.Rebuild || own is not null)
            {
                return (own, null, _request.Rebuild ? Rebuilding : null, null);
            }

            // The newest graph of the repository's runs or side-tasks: whichever was synced last seeds the first sync,
            // its extracts reused as they are reached. A side-task's graph is held in the one shape every graph's
            // records take, so the same read answers for it.
            var seed = _service._store.Orchestrators(_request.Repository)
                .Concat(SideTaskGraphs())
                .Where(other => !string.Equals(other.Name, _run.Name, StringComparison.Ordinal))
                .Select(other => (Run: other, Manifest: ReadOrNull(other)))
                .Where(other => other.Manifest is not null)
                .OrderByDescending(other => other.Manifest!.SyncedAt)
                .ThenBy(other => other.Run.Name, StringComparer.Ordinal)
                .FirstOrDefault();

            return seed.Manifest is { } seeded ? (seeded, seed.Run, null, seed.Run.Name) : (null, null, null, null);
        }

        /// <summary>Every side-task of the repository that holds a graph, in the one layout shape the graph reads.</summary>
        private IEnumerable<Orchestration.OrchestratorLayout> SideTaskGraphs()
        {
            var root = _request.Repository.SideTasksDirectory;

            if (!_service._fileSystem.DirectoryExists(root))
            {
                return [];
            }

            return _service._fileSystem.EnumerateDirectories(root)
                .Select(directory => new Orchestration.OrchestratorLayout(
                    System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(directory)),
                    directory));
        }

        /// <summary>Why a graph a step said to rebuild was built again whole.</summary>
        private const string Rebuilding = "the step said rebuild: every file is extracted again";

        /// <summary>
        /// Another run's manifest, where it has one that reads with this build's schema; null where it has none or one that
        /// does not, which seeds nothing. One that could not be read at all is no record that does not read, and fails the sync.
        /// </summary>
        private CodeGraphManifest? ReadOrNull(OrchestratorLayout other) => _service.ManifestOrNull(other);

        /// <summary>
        /// Every file of the tree the graph keeps - or of <paramref name="paths"/> alone - with its blob and what git records
        /// it as: the index's paths and objects, less what is gone - but a link where one lies along a path git finds gone -
        /// the changed and untracked ones with the blobs git gives their working files - less what no implementation is ever
        /// given, and what the workflow's patterns leave out. A
        /// name that is not UTF-8 names no file this tool opens, and is said as unreadable. A path whose file git does not look
        /// at - kept out of the checkout, as a sparse checkout or skip-worktree keeps it, or marked assume-unchanged - is in the
        /// graph where its file is there, hashed and read as it stands, and nowhere else; a repository inside the tree that git
        /// lists whole as untracked is not entered, as a submodule is not. What it could not name is said by this sync, and
        /// what it hashed counted.
        /// </summary>
        /// <param name="paths">The paths to list; null for the whole tree.</param>
        /// <param name="withHead">Whether the tree's HEAD is asked too: a check of files has no use for it.</param>
        private async Task<(SortedDictionary<string, Listed> Files, string? Head, bool Dirty)> ListAsync(IReadOnlyList<string>? paths, bool withHead = true)
        {
            var listing = await ListingOf(paths, withHead).ConfigureAwait(false);

            foreach (var (name, skipped) in listing.Unnamed)
            {
                _unnamed.TryAdd(name, skipped);
            }

            _hashed += listing.Hashed;
            _listedWhole |= paths is null;
            return (listing.Files, listing.Head, listing.Dirty);
        }

        /// <summary>
        /// The listing <see cref="ListAsync"/> takes, and nothing said or counted of it: what a check after a read asks again.
        /// </summary>
        /// <param name="paths">The paths to list; null for the whole tree.</param>
        /// <param name="withHead">Whether the tree's HEAD is asked too: the listing's head is null where it is not.</param>
        private async Task<Listing> ListingOf(IReadOnlyList<string>? paths, bool withHead)
        {
            IReadOnlyList<GitIndexEntry> indexed;
            IReadOnlyList<GitWorkingFile> working;
            var unnamed = new SortedDictionary<string, CodebaseGraphSkipped>(StringComparer.Ordinal);

            // No path is no listing: an empty list of paths names the whole tree to git.
            if (paths is { Count: 0 })
            {
                return new Listing(new SortedDictionary<string, Listed>(StringComparer.Ordinal), null, false, unnamed, 0);
            }

            // HEAD is asked before the tree is listed, so the head recorded is never newer than what the listing took: a
            // HEAD that moves while it is listed leaves an older head, whose next sync by paths takes again what moved.
            var head = withHead ? await HeadAsync().ConfigureAwait(false) : null;

            try
            {
                var git = _service._gitClient;
                indexed = paths is null ? await git.ListIndexAsync(_tree, _cancellationToken).ConfigureAwait(false) : await git.ListIndexAsync(_tree, paths, _cancellationToken).ConfigureAwait(false);
                working = paths is null ? await git.ListWorkingFilesAsync(_tree, _cancellationToken).ConfigureAwait(false) : await git.ListWorkingFilesAsync(_tree, paths, _cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HarnessException or ProgramStartException)
            {
                throw Unlisted(ex);
            }

            var files = new SortedDictionary<string, Listed>(StringComparer.Ordinal);
            var toHash = new List<string>();

            // Whether each directory a path git does not look at lies in stands, asked once a directory: a sparse checkout
            // leaves out whole directories, and their paths are looked at no further.
            var standing = new Dictionary<string, bool>(StringComparer.Ordinal);

            // A conflicted path is listed once for each of its stages, and taken once; by its bytes, since two names that
            // are no UTF-8 can decode to one text.
            foreach (var file in indexed.DistinctBy(entry => entry.Name.Quoted, StringComparer.Ordinal))
            {
                if (!Kept(file.Name, unnamed))
                {
                    continue;
                }

                // git does not look at the file of a path marked skip-worktree or assume-unchanged, so its index object says
                // nothing of what is there: an edit of it is in no listing. Where its directory does not stand, no file is
                // there, nor any link left there, and nothing more is asked of it; where it does, its file is, or a link
                // left there leading nowhere.
                if ((file.IsSkipWorktree || file.IsAssumedUnchanged) && !file.IsSubmodule && !file.IsLink)
                {
                    if (DirectoryStands(file.Name.Text, standing) && (_service._fileSystem.FileExists(Absolute(file.Name.Text)) || ThroughLink(file.Name.Text)))
                    {
                        files[file.Name.Text] = new Listed(null, Link: false, Submodule: false);
                        toHash.Add(file.Name.Text);
                    }

                    continue;
                }

                files[file.Name.Text] = new Listed(file.ObjectId, file.IsLink, file.IsSubmodule);
            }

            var present = working.Where(file => !file.Gone).Select(file => file.Name.Text).ToHashSet(StringComparer.Ordinal);
            var linkedAlong = new Dictionary<string, bool>(StringComparer.Ordinal);

            // git takes a file below a symbolic link to a directory for gone, where it walks into a junction and lists what
            // is there: either way a link lies along the path, which leads to no file git names, and the file is a link -
            // never gone, and never read through.
            foreach (var deleted in working.Where(file => file.Gone && !present.Contains(file.Name.Text)))
            {
                if (files.ContainsKey(deleted.Name.Text) && DirectoryLinked(deleted.Name.Text, linkedAlong))
                {
                    files[deleted.Name.Text] = new Listed(null, Link: true, Submodule: false);
                    continue;
                }

                files.Remove(deleted.Name.Text);
            }

            // An untracked repository inside the tree is listed whole, by its directory's name.
            foreach (var file in working.Where(file => !file.Gone && file.Differs && !file.Name.Text.EndsWith('/') && Kept(file.Name, unnamed)))
            {
                var path = file.Name.Text;
                var known = files.GetValueOrDefault(path);

                if (known is { Submodule: true } or { Blob: null, Link: false })
                {
                    continue;
                }

                if (file.Mode == GitEntry.LinkMode)
                {
                    files[path] = new Listed(known?.Blob, Link: true, Submodule: false);
                    continue;
                }

                files[path] = new Listed(null, Link: false, Submodule: false);
                toHash.Add(path);
            }

            var (there, linked, gone) = Looked(toHash);

            foreach (var path in linked)
            {
                files[path] = new Listed(null, Link: true, Submodule: false);
            }

            var blobs = await HashAsync(there).ConfigureAwait(false);

            // A file gone since git listed it is not given to git to hash, nor one gone while git hashed it: it is listed
            // unreadable, as one gone before its read is.
            foreach (var path in gone.Concat(there.Where((_, at) => blobs[at] is null)))
            {
                files.Remove(path);
                unnamed.TryAdd(path, new CodebaseGraphSkipped(path, CodeFileStates.Unreadable, "it was gone when it was read"));
            }

            for (var at = 0; at < there.Count; at++)
            {
                if (blobs[at] is { } blob)
                {
                    files[there[at]] = files[there[at]] with { Blob = blob };
                }
            }

            // The tool's own state and the credential slots are no change of the tree, though git lists them where they are not ignored.
            return new Listing(files, head, working.Any(file => !Never(file.Name.Text)), unnamed, blobs.Count(blob => blob is not null));
        }

        /// <summary>The commit the tree's HEAD names; null where it names none yet.</summary>
        private async Task<string?> HeadAsync()
        {
            try
            {
                return await _service._gitClient.ResolveCommitAsync(_tree, "HEAD", _cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HarnessException or ProgramStartException)
            {
                throw Unlisted(ex);
            }
        }

        /// <summary>
        /// The name of every path whose entry differs between <paramref name="from"/>, the commit the tree's last sync
        /// recorded, and <paramref name="to"/>, the one its HEAD names now; null where git cannot say: either names none, or
        /// the first is no longer held - let go by a clone, or amended and pruned.
        /// </summary>
        private async Task<IReadOnlyList<GitName>?> CommittedBetweenAsync(string? from, string? to)
        {
            if (from is null || to is null)
            {
                return null;
            }

            try
            {
                var git = _service._gitClient;

                return await git.ResolveCommitAsync(_tree, from, _cancellationToken).ConfigureAwait(false) is null
                    ? null
                    : await git.ListNamesChangedBetweenAsync(_tree, from, to, _cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HarnessException or ProgramStartException)
            {
                throw Unlisted(ex);
            }
        }

        /// <summary>The blob git gives each of <paramref name="paths"/>' working files; null for each that was gone when git looked.</summary>
        private async Task<IReadOnlyList<string?>> HashAsync(IReadOnlyList<string> paths)
        {
            try
            {
                return await _service._gitClient.HashWorkingFilesAsync(_tree, paths, _cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HarnessException or ProgramStartException)
            {
                throw Unlisted(ex);
            }
        }

        /// <summary>
        /// Whether the graph keeps the file git names <paramref name="name"/>: never one of the credential slots or the tool's
        /// own state - what the graph never extracts it never serves - only one the workflow's patterns graph, and only one
        /// this tool can open and its records can name; one of those it cannot is said in <paramref name="unnamed"/>.
        /// </summary>
        private bool Kept(GitName name, IDictionary<string, CodebaseGraphSkipped> unnamed)
        {
            if (!Lists(name.Text, _never, _shape, _service._platform.PathComparison))
            {
                return false;
            }

            var why = !name.IsUtf8 ? "its name is not UTF-8, and this tool opens a file only by a UTF-8 name"
                : Unnameable(name.Text) ? NoRecordedName
                : null;

            if (why is null)
            {
                return true;
            }

            // Listed by the index and by status alike where it changed: said once.
            unnamed.TryAdd(name.Quoted, new CodebaseGraphSkipped(name.Quoted, CodeFileStates.Unreadable, why));
            return false;
        }

        /// <summary>
        /// How many files read past which the listing after the reads lists the tree whole, where the sync listed it whole:
        /// by their paths, git reads the whole index once for each command line of them - one holds at most
        /// <see cref="GitClient.CommandLineBatchSize"/> paths, fewer where they are long - so past this many it reads it at
        /// least three times, and one listing of the tree costs less. A sync that listed the tree whole had git hash every file
        /// that listing hashes already; one that did not lists its reads by their paths, however many.
        /// </summary>
        private const int ListedWholePast = 2 * GitClient.CommandLineBatchSize;

        /// <summary>
        /// Whether the file at <paramref name="path"/> stands now as <paramref name="seen"/> says it stood when it was read:
        /// there, its size and its time as they were. One that cannot be looked at stands as nothing it was.
        /// </summary>
        private bool StandsAsSeen(string path, FileStanding seen)
        {
            try
            {
                return _service._fileSystem.StandingOf(Absolute(path)) is { } now && now.Length == seen.Length && now.Written == seen.Written;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>Why a file whose name its records cannot hold is not in the graph.</summary>
        private const string NoRecordedName = "its name is no path relative to the tree that every machine reads alike - a drive, a leading "
            + "slash or backslash, or a part empty, '.' or '..', by either slash - and the graph's records name a file only by one";

        /// <summary>
        /// Whether <paramref name="path"/> is a name the graph's records cannot hold (<see cref="OrchestrationRules.RelativePathProblem"/>):
        /// a file git holds by such a name on a machine that allows it is said, never written into a record that would not read back.
        /// </summary>
        internal static bool Unnameable(string path) => OrchestrationRules.RelativePathProblem(path, "a file's path") is not null;

        /// <summary>
        /// Whether a link lies along the directory <paramref name="path"/> lies in (<see cref="ThroughLink"/>), asked once a
        /// directory and kept in <paramref name="linked"/>: the tree's root never is one.
        /// </summary>
        private bool DirectoryLinked(string path, Dictionary<string, bool> linked)
        {
            var slash = path.LastIndexOf('/');

            if (slash < 0)
            {
                return false;
            }

            var directory = path[..slash];

            if (!linked.TryGetValue(directory, out var along))
            {
                along = ThroughLink(directory);
                linked[directory] = along;
            }

            return along;
        }

        /// <summary>
        /// Whether the directory <paramref name="path"/> lies in stands, asked of the file system once a directory and kept in
        /// <paramref name="standing"/>: the tree's root always does.
        /// </summary>
        private bool DirectoryStands(string path, Dictionary<string, bool> standing)
        {
            var slash = path.LastIndexOf('/');

            if (slash < 0)
            {
                return true;
            }

            var directory = path[..slash];

            if (!standing.TryGetValue(directory, out var stands))
            {
                stands = _service._fileSystem.DirectoryExists(Absolute(directory));
                standing[directory] = stands;
            }

            return stands;
        }

        /// <summary>Whether <paramref name="path"/> is in a credential slot or the tool's own state.</summary>
        private bool Never(string path)
            => PathPatterns.Matches(_never, path, _service._platform.PathComparison);

        /// <summary>
        /// Each of <paramref name="paths"/> as it stands before git is asked to hash it: a file there; one that leads out of
        /// what git names - a link, or a path a link lies along, a directory junction git walks into as a directory among
        /// them - which is listed a link and neither hashed nor read; or one gone. The look every listing - a check's among
        /// them - takes of a file it is to hash, so nothing is ever read through a link.
        /// </summary>
        private (List<string> There, List<string> Linked, List<string> Gone) Looked(IEnumerable<string> paths)
        {
            var there = new List<string>();
            var linked = new List<string>();
            var gone = new List<string>();

            foreach (var path in paths)
            {
                (ThroughLink(path) ? linked : _service._fileSystem.FileExists(Absolute(path)) ? there : gone).Add(path);
            }

            return (there, linked, gone);
        }

        /// <summary>
        /// Whether <paramref name="path"/> is a link, or is reached through one along it below the tree: what it leads to is
        /// not the file git names. One that cannot be followed is taken for one.
        /// </summary>
        private bool ThroughLink(string path)
        {
            try
            {
                _reached ??= _service._fileSystem.ResolveLinks(_tree);
                return LinkPaths.LeadsElsewhere(_service._fileSystem, _tree, _reached, path, _service._platform.PathComparison) is not null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>
        /// The entry of a file whose blob has not changed, kept as it was - its extract copied from the run it was seeded from
        /// - where nothing else that decides it changed: the implementation that claims it and its version; null where the
        /// file is to be read again. A file an earlier build listed <c>tooLarge</c>, when the graph left a file past a size
        /// unread, is read again: the graph reads every file whole now, and the sync says once how many it read so.
        /// </summary>
        private CodeGraphFileEntry? Settled(string path, Listed file, CodeGraphFileEntry? before, bool sameReading, OrchestratorLayout? from)
        {
            if (file.Submodule)
            {
                return new CodeGraphFileEntry(file.Blob, CodeFileStates.Submodule, 0) { Why = "a submodule, which the graph does not enter" };
            }

            if (file.Link)
            {
                return new CodeGraphFileEntry(file.Blob, CodeFileStates.Link, 0) { Why = "a link, or a path one lies along, which the graph does not follow" };
            }

            if (before is null || before.Blob != file.Blob)
            {
                return null;
            }

            switch (before.State)
            {
                case CodeFileStates.Binary:
                    return before;

                case CodeFileStates.TooLarge:
                    Interlocked.Increment(ref _retired);
                    return null;

                case CodeFileStates.Ambiguous:
                    return sameReading ? before : null;

                case CodeFileStates.Parsed or CodeFileStates.Outlined or CodeFileStates.Listed or CodeFileStates.Generated:
                    // The same blob read by the same implementations under the same languages goes to the one it went to;
                    // otherwise its claimant is found again, where that needs no read of it.
                    var claimant = sameReading ? _service._extractors.Find(before.Language!) : Claimant(path);

                    if (claimant is null || claimant.Language != before.Language)
                    {
                        return null;
                    }

                    // Read with the settings it was read with before: whether those are still the ones the tree's configurations
                    // give it is told once every file is known, as the tree is linked (LinkAsync).
                    var name = CodeGraphIds.ExtractName(file.Blob!, path, claimant.Language, claimant.Version, before.Settings);

                    if (name != before.Extract || !Present(name, from))
                    {
                        return null;
                    }

                    // A file read before keeps its generated mark in its why; whether it is left out is the shape's now.
                    return before with { State = StateOf(claimant, generated: before.Why is not null, _shape) };

                default:
                    return null;
            }
        }

        /// <summary>
        /// The implementation that reads <paramref name="path"/> where that is known without reading it - the fallback, or
        /// the one claimant of its exact name, a mapped ending or its extension that asks no content test - and used; null
        /// where its content must be read to know.
        /// </summary>
        private ICodeGraphExtractor? Claimant(string path)
        {
            var claimants = _service._extractors.ClaimantsOf(path, _shape.Claims);

            var claimant = claimants.Count switch
            {
                0 => _service._extractors.Fallback,
                1 when claimants[0].Claim.ContentTest is null => claimants[0].Extractor,
                _ => null,
            };

            return claimant is null ? null : _shape.Uses(claimant.Language) ? claimant : _service._extractors.Fallback;
        }

        /// <summary>Whether the extract <paramref name="name"/> is in this run's graph - copied there from the run it was seeded from, where it is there.</summary>
        private bool Present(string name, OrchestratorLayout? from)
        {
            var own = _run.GraphExtractFile(name);

            if (_service._fileSystem.FileExists(own))
            {
                return true;
            }

            if (from is null || !_service._fileSystem.FileExists(from.GraphExtractFile(name)))
            {
                return false;
            }

            _service._fileSystem.CreateDirectory(Path.GetDirectoryName(own)!);
            _service._fileSystem.CopyFile(from.GraphExtractFile(name), own, overwrite: true);
            return true;
        }

        /// <summary>
        /// Reads each of <paramref name="files"/> and gives it to its implementation, in parallel on one of every
        /// <see cref="ReadShare"/> of the machine's processors; then lists every file whose bytes decided its entry once more,
        /// as a sync would - by their paths, or past <see cref="ListedWholePast"/> of them the tree whole where this sync listed
        /// it whole - and keeps what was made of each only where the listing still gives it the blob it was read under,
        /// and the file, after that listing, still stands as its read saw it - an extract is never stored under a blob its
        /// bytes were not. A file whose size or time moved while it was read or after, or whose blob moved or that went by the
        /// listing after, is listed unreadable, which the next sync reads again.
        /// </summary>
        /// <remarks>
        /// The listing, not a hash of the file, is asked again because the blob a file is read under is the listing's: the
        /// index's where git finds the file clean - which, for one git would clean otherwise than the index holds it, is no hash
        /// of what it holds - and the one git gives its working file where it changed. Asking the one question twice compares
        /// like with like, and runs no clean filter over a file git found clean. A file truncated and written again whole, or
        /// grown and shrunk back, reads clean to git again though what was read of it was none of what git lists: its size or
        /// time after the listing is what tells. An unreadable one keeps nothing.
        /// </remarks>
        private async Task<IReadOnlyList<(string Path, CodeGraphFileEntry Entry)>> ReadAsync(IReadOnlyList<(string Path, string Blob)> files)
        {
            var read = new ConcurrentBag<(string Path, string Blob, CodeGraphFileEntry Entry, CodeGraphStoredExtract? Stored, FileStanding? Seen)>();
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / ReadShare), CancellationToken = _cancellationToken };

            await Parallel.ForEachAsync(files, options, async (file, token) =>
            {
                var (entry, stored, seen) = await ReadOneAsync(file.Path, file.Blob, token).ConfigureAwait(false);
                read.Add((file.Path, file.Blob, entry, stored, seen));
            }).ConfigureAwait(false);

            var looked = read.Where(file => file.Entry.State is not CodeFileStates.Unreadable).ToList();
            var moved = new HashSet<string>(StringComparer.Ordinal);

            if (looked.Count > 0)
            {
                // By their paths, every command line of them has git read the whole index once: past a few, a sync that listed
                // the tree whole lists it once more, whole, and looks each up in it; any other asks git of nothing it was not given.
                var again = (await ListingOf(_listedWhole && looked.Count > ListedWholePast ? null : [.. looked.Select(file => file.Path)], withHead: false).ConfigureAwait(false)).Files;
                moved.UnionWith(looked.Where(file => !again.TryGetValue(file.Path, out var now) || now.Link || now.Submodule || now.Blob != file.Blob).Select(file => file.Path));
            }

            moved.UnionWith(read.Where(file => file.Seen is { } seen && !moved.Contains(file.Path) && !StandsAsSeen(file.Path, seen)).Select(file => file.Path));

            var entries = new List<(string Path, CodeGraphFileEntry Entry)>(read.Count);

            foreach (var file in read)
            {
                if (moved.Contains(file.Path))
                {
                    entries.Add((file.Path, new CodeGraphFileEntry(file.Blob, CodeFileStates.Unreadable, 0) { Why = CodeFileDecoding.ChangedWhileRead.Why }));
                    continue;
                }

                if (file.Stored is { } stored)
                {
                    var extract = _run.GraphExtractFile(file.Entry.Extract!);
                    _service._fileSystem.CreateDirectory(Path.GetDirectoryName(extract)!);
                    _service._store.WriteGraphExtract(extract, stored);
                    _read[file.Path] = stored.Extract;
                    _extracted++;
                }

                entries.Add((file.Path, file.Entry));
            }

            return entries;
        }

        /// <summary>
        /// The settings a file is read with (<see cref="CodeGraphSettings"/>): those the tree's configurations gave as this process
        /// last linked it - a view's, else the base's - until this sync links it and knows them as they stand now, when every
        /// file read with others is read again (<see cref="LinkAsync"/>); none where the process linked neither.
        /// </summary>
        private CodeGraphSettings Settings
            => _settings ??= ((_request.Agent is null ? null : _graph.Views.GetValueOrDefault(_view)) ?? _graph.Base)?.Settings ?? CodeGraphSettings.None;

        /// <summary>
        /// One file read, whatever its size, by the core's rules first - its bytes streamed into its text, binary or
        /// undecodable, gone since it was listed - and then by the implementation that claims it, whose extract is completed
        /// with every node's digest: its entry, the extract to store once its blob is confirmed, and how the file stood when
        /// it was read, where its bytes decided its entry.
        /// </summary>
        private async Task<(CodeGraphFileEntry Entry, CodeGraphStoredExtract? Stored, FileStanding? Seen)> ReadOneAsync(string path, string blob, CancellationToken token)
        {
            var absolute = Absolute(path);
            FileStanding? standing;
            CodeFileDecoding decoded;

            try
            {
                standing = _service._fileSystem.StandingOf(absolute);

                if (standing is null)
                {
                    return (new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, 0) { Why = "it was gone when it was read" }, null, null);
                }

                decoded = await CodeFileText.DecodeAsync(_service._fileSystem, absolute, standing.Length, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return (new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, 0) { Why = "it was gone when it was read" }, null, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, 0) { Why = $"it could not be read: {ex.Message.TrimEnd('.')}" }, null, null);
            }

            // A write while it was read leaves bytes of no one content, though it may leave the file's blob as it was: its
            // size or time moved, or a block of its text no longer decodes as its reading through found it. Nothing is
            // made of such bytes.
            if (!StandsAsSeen(path, standing))
            {
                return (new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, 0) { Why = CodeFileDecoding.ChangedWhileRead.Why }, null, null);
            }

            // The decoding is let go once the read is made, for its text holds the file open while it lives: what the read
            // keeps of the file is what its implementation keeps.
            using (decoded)
            {
                var read = _service.Read(path, blob, decoded, standing.Length, _shape, standing.Written, Settings);
                return (read.Entry, read.Stored, read.Settled ? standing : null);
            }
        }

        /// <summary>
        /// Links every file of <paramref name="entries"/> - from what <paramref name="from"/> linked, a file it held alike
        /// given as the very file it was, where it was linked in this process; whole otherwise - each other extract taken
        /// from this sync's reads or read back, one that does not read made again from its file, and a generated file's left
        /// out under <c>exclude</c>. Once every extract is at hand, the settings the tree's configurations give its files are
        /// known as they stand (<see cref="CodeGraphSettings"/>), and each file read with other settings than those - a file
        /// kept whose configuration changed, one read before they were known - is read again with them.
        /// </summary>
        private async Task<(IReadOnlyDictionary<string, CodeGraphFile> Files, CodeGraphLinked Linked, CodeGraphSettings Settings)> LinkAsync(SortedDictionary<string, CodeGraphFileEntry> entries, Tree? from)
        {
            var files = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal);
            var toMake = new List<(string Path, string Blob)>();

            foreach (var (path, entry) in entries)
            {
                if (from?.Files is { } known && known.TryGetValue(path, out var held) && from.Entries.TryGetValue(path, out var was) && SameFile(was, entry))
                {
                    files[path] = held;
                    continue;
                }

                if (entry.Extract is not { } name)
                {
                    files[path] = new CodeGraphFile(path, entry.Language, null);
                    continue;
                }

                if ((_read.TryGetValue(path, out var read) ? read : ExtractOrNull(name, path)?.Extract) is not { } extract)
                {
                    toMake.Add((path, entry.Blob!));
                    continue;
                }

                files[path] = Linked(path, entry, extract);
            }

            await MadeAsync(toMake).ConfigureAwait(false);

            var settings = CodeGraphSettings.Of(files.Values.Select(file => (file.Path, file.Extract)));
            var unsettled = new List<(string Path, string Blob)>();
            _settings = settings;

            foreach (var (path, entry) in entries)
            {
                if (entry.Extract is not null && entry.Language is { } language && _service._extractors.Find(language) is { } reader && reader.Takes.Count > 0
                    && CodeGraphSettings.Digest(settings.For(path, reader.Takes)) != entry.Settings)
                {
                    unsettled.Add((path, entry.Blob!));
                }
            }

            await MadeAsync(unsettled).ConfigureAwait(false);

            List<CodeGraphFile> list = [.. entries.Keys.Select(path => files[path])];
            return (files, from?.Linked is { } linked ? CodeGraphLinker.Relink(linked, list, _shape.KeyNaming) : CodeGraphLinker.Link(list, _shape.KeyNaming), settings);

            // Each file read while linking: counted as read, and no longer as kept.
            async Task MadeAsync(IReadOnlyList<(string Path, string Blob)> toRead)
            {
                foreach (var (path, made) in await ReadAsync(toRead).ConfigureAwait(false))
                {
                    entries[path] = made;

                    if (_reusedPaths.Remove(path))
                    {
                        _reused--;
                    }

                    files[path] = Linked(path, made, _read.GetValueOrDefault(path));
                }
            }
        }

        /// <summary>The extract <paramref name="name"/> of <paramref name="path"/>, where it reads as one made for it; null where it does not.</summary>
        private CodeGraphStoredExtract? ExtractOrNull(string name, string path) => _service.ExtractOrNull(_run, name, path);

        /// <summary>The run's link result, where it reads and was made from the manifest of <paramref name="digest"/> by this build's linker.</summary>
        private CodeGraphSymbolsFile? Symbols(string digest) => _service.ReadSymbolsOrNull(_run, digest);

        /// <summary>For each implementation that read a file, how many it read and the nodes they hold.</summary>
        private static IReadOnlyList<CodebaseGraphLanguage> Languages(IReadOnlyDictionary<string, CodeGraphFileEntry> files, CodeGraphSymbolsFile? symbols)
        {
            var byPath = files.Where(file => file.Value.Language is not null).ToDictionary(file => file.Key, file => file.Value.Language!, StringComparer.Ordinal);

            return [.. byPath.Values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(language => new CodebaseGraphLanguage(
                language,
                byPath.Count(file => file.Value == language),
                symbols?.Nodes.Count(node => node.Id.StartsWith(language + ":", StringComparison.Ordinal)
                    || (node.Kind == CodeNodeKinds.File && byPath.GetValueOrDefault(node.Paths[0]) == language)) ?? 0))];
        }

        /// <summary>Whether the graph holds declarations of a file in <paramref name="entry"/>'s state.</summary>
        private static bool Declares(CodeGraphFileEntry entry) => entry.State is CodeFileStates.Parsed or CodeFileStates.Outlined or CodeFileStates.Listed;

        private string Absolute(string path) => Path.Combine(_tree, path.Replace('/', Path.DirectorySeparatorChar));

        /// <summary>
        /// The time the file system stamped <paramref name="record"/> with, just written; null where it cannot be read, so
        /// a check trusts no file's size and time by it.
        /// </summary>
        private DateTime? Stamped(string record)
        {
            try
            {
                return _service._fileSystem.StandingOf(record)?.Written;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// What a listing that failed is said as: git that could not be started did not answer
        /// (<see cref="HarnessExit.ToolMissing"/>); git that ran and failed - refused, timed out, or answered what this build
        /// cannot read - keeps its own code and its words.
        /// </summary>
        private HarnessException Unlisted(Exception ex)
            => ex is HarnessException { ExitCode: not HarnessExit.ToolMissing } failed
                ? new(failed.ExitCode, $"git could not list '{_tree}' for the codebase graph: {failed.Message}", failed)
                : new(HarnessExit.ToolMissing, $"git did not answer while the codebase graph listed '{_tree}': {ex.Message}", ex);
    }

    /// <summary>The view <paramref name="tree"/> as an answer reads it, holding <paramref name="checkedExtracts"/> as the extracts of the files a check named.</summary>
    private CodebaseGraphRead ReadOf(OrchestratorLayout run, Tree tree, IReadOnlyDictionary<string, FileExtract> checkedExtracts)
        => new(
            tree.Name,
            tree.Path,
            tree.Head,
            tree.Entries,
            tree.Files,
            checkedExtracts,
            () => tree.Symbols ?? SymbolsOf(tree.Linked ?? throw new InvalidOperationException("a tree is answered from once it is linked, or holds its link result"), tree.Base),
            (path, entry) => ExtractOrNull(run, entry.Extract!, path)?.Extract,
            tree.Linked?.Join);

    /// <summary>The link result of <paramref name="linked"/>, made from the manifest or the view of <paramref name="digest"/>, each node with its handle.</summary>
    private static CodeGraphSymbolsFile SymbolsOf(CodeGraphLinked linked, string digest)
    {
        var handles = CodeGraphIds.Handles(linked.Symbols.Select(symbol => symbol.Id));

        return new CodeGraphSymbolsFile(
            CodeGraphManifest.CurrentSchema,
            digest,
            CodeGraphLinker.Revision,
            [.. linked.Symbols.Select(symbol => new CodeGraphSymbolEntry(symbol.Id, handles[symbol.Id], symbol.Kind, symbol.Paths) { Names = symbol.Names, Set = symbol.Set })],
            linked.Edges,
            linked.External)
        {
            Signs = linked.Signs,
        };
    }

    /// <summary>
    /// Whether a graph lists <paramref name="path"/>: not a credential slot nor the tool's own state, and taken by the
    /// workflow's <c>include</c> and <c>exclude</c>, as <paramref name="comparison"/> compares names. The one rule a sync
    /// keeps a path by and the files a tree differs in are told by; a name its records cannot hold is kept out apart.
    /// </summary>
    /// <param name="path">A path relative to the tree, with forward separators.</param>
    /// <param name="never">What no graph lists (<see cref="NeverListed"/>).</param>
    /// <param name="shape">What the workflow's <c>codebaseGraph</c> says.</param>
    /// <param name="comparison">How this machine's file system compares names.</param>
    private static bool Lists(string path, IReadOnlyList<string> never, CodebaseGraphShape shape, StringComparison comparison)
        => !PathPatterns.Matches(never, path, comparison) && shape.Graphs(path, comparison);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> DifferingAsync(CodebaseGraphSync request, string baseCommit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseCommit);

        var tree = request.Worktree?.Path ?? request.Repository.MainCheckoutRoot;
        var never = NeverListed(request.WorktreesRoot);
        var differing = await _gitClient.ListChangedSinceAsync(tree, baseCommit, cancellationToken).ConfigureAwait(false);
        var untracked = (await _gitClient.ListWorkingFilesAsync(tree, cancellationToken).ConfigureAwait(false))
            .Where(file => file.Untracked && file.Name.IsUtf8)
            .Select(file => file.Name.Text);

        return [.. differing.Concat(untracked)
            .Distinct(StringComparer.Ordinal)
            .Where(path => Lists(path, never, request.Shape, _platform.PathComparison) && !Sync.Unnameable(path))
            .Order(StringComparer.Ordinal)];
    }

    /// <inheritdoc/>
    public async Task<CodebaseGraphChanges> ChangesAsync(CodebaseGraphSync request, CodebaseGraphRead read, string baseCommit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(read);

        var paths = await DifferingAsync(request, baseCommit, cancellationToken).ConfigureAwait(false);

        if (paths.Count == 0)
        {
            return new CodebaseGraphChanges(baseCommit, [], []);
        }

        var tree = request.Worktree?.Path ?? request.Repository.MainCheckoutRoot;
        var held = await _gitClient.HeldAtAsync(tree, baseCommit, paths, cancellationToken).ConfigureAwait(false);
        var bases = await BlobSidesAsync(
            tree,
            [.. paths.Where(path => held.TryGetValue(path, out var at) && at.Blob is not null).Select(path => (path, held[path].Blob!))],
            request.Shape,
            SettingsOf(request),
            cancellationToken).ConfigureAwait(false);
        var nodes = new List<CodeChangedNode>();
        var uncompared = new List<CodeUncomparedFile>();

        foreach (var path in paths)
        {
            // Each side is no file, or a file an implementation read: a file kept out as generated code, or one not read on
            // a side - too large, not text, gone or locked while it was read - tells no declaration, for what that side held
            // is not known: nothing is said changed or gone by it, and it is said not compared, with why.
            var after = CodeFileRead.None;

            if (read.Files.TryGetValue(path, out var entry))
            {
                var now = string.Equals(entry.State, CodeFileStates.Generated, StringComparison.Ordinal) ? null : read.Extract(path);
                var lines = now is null ? null : await LinesNowAsync(Path.Combine(tree, path.Replace('/', Path.DirectorySeparatorChar)), path, cancellationToken).ConfigureAwait(false);

                if (now is null || lines is null)
                {
                    uncompared.Add(new CodeUncomparedFile(path, now is not null ? "it could not be read now" : Unextracted(entry.State, entry.Why)));
                    continue;
                }

                after = new CodeFileRead(now, lines);
            }

            var before = CodeFileRead.None;

            if (held.TryGetValue(path, out var at) && at.Blob is { } blob)
            {
                var then = bases[(path, blob)];

                if (then.Text is null)
                {
                    uncompared.Add(new CodeUncomparedFile(path, $"{then.Why} at the base"));
                    continue;
                }

                before = then.Text;
            }

            nodes.AddRange(CodebaseGraphChanges.Compared(path, before.Extract, before.Lines, after.Extract, after.Lines));
        }

        return new CodebaseGraphChanges(baseCommit, paths, nodes) { Uncompared = uncompared };
    }

    /// <inheritdoc/>
    public async Task<CodebaseGraphCompared> CompareAsync(CodebaseGraphSync request, IReadOnlyList<CodeFileSides> files, bool reach, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(files);

        var never = NeverListed(request.WorktreesRoot);
        var listed = files.Select(file => file.Path).Where(path => Lists(path, never, request.Shape, _platform.PathComparison) && !Sync.Unnameable(path)).ToHashSet(StringComparer.Ordinal);

        // A commit's sides are read of the main checkout's repository, which holds every agent's base; each with the settings the
        // tree's files were read with, so the views made of them are the tree's own.
        var settings = SettingsOf(request);
        var blobs = await BlobSidesAsync(
            request.Repository.MainCheckoutRoot,
            [.. files.Where(file => listed.Contains(file.Path)).SelectMany(file => new[] { file.Before, file.After, file.Other }.OfType<CodeFileSide.Blob>().Distinct().Select(blob => (file.Path, blob.Id)))],
            request.Shape,
            settings,
            cancellationToken).ConfigureAwait(false);

        // A file no graph lists is not read - whether each side holds one, and the same bytes, tells it - but where
        // another changed it too, as both did: then only its text says whose the change is.
        bool ReadAsText(CodeFileSides file)
            => !listed.Contains(file.Path) && file is { Before: not CodeFileSide.None, After: not CodeFileSide.None, Other: not (null or CodeFileSide.None) };

        var texts = await BlobTextsAsync(
            request.Repository.MainCheckoutRoot,
            [.. files.Where(ReadAsText).SelectMany(file => new[] { file.Before, file.After, file.Other }.OfType<CodeFileSide.Blob>()).Select(blob => blob.Id).Distinct(StringComparer.Ordinal)],
            cancellationToken).ConfigureAwait(false);

        static SideRead Unread(CodeFileSide side) => side switch
        {
            CodeFileSide.None => SideRead.None,
            CodeFileSide.Unread unread => new SideRead(Held: true) { Why = unread.Why },
            CodeFileSide.Blob => new SideRead(Held: true),
            CodeFileSide.Bytes bytes => new SideRead(Held: true) { Digest = bytes.Digest },
            CodeFileSide.Copied copied => new SideRead(Held: true) { Digest = copied.Digest },
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Not a side of a file's change."),
        };

        async Task<SideRead> SideAsync(string path, CodeFileSide side) => side switch
        {
            _ when !listed.Contains(path) => Unread(side),
            CodeFileSide.Blob blob => blobs[(path, blob.Id)],
            CodeFileSide.Bytes or CodeFileSide.Copied => await FileSideAsync(side, (decoded, length, digest) => Extracted(path, decoded, length, digest), cancellationToken).ConfigureAwait(false),
            _ => Unread(side),
        };

        SideRead Extracted(string path, CodeFileDecoding decoded, long length, string digest)
        {
            var read = Read(path, digest, decoded, length, request.Shape, written: null, settings);

            // The lines are kept past the text, which lets go of what it reads once it is disposed.
            return SideOf(read with { Lines = read.Lines is { } lines ? [.. lines] : null }, digest);
        }

        async Task<SideRead> TextAsync(CodeFileSide side) => side switch
        {
            CodeFileSide.Blob blob => texts[blob.Id],
            CodeFileSide.Bytes or CodeFileSide.Copied => await FileSideAsync(side, (decoded, _, _) => TextOf(decoded), cancellationToken).ConfigureAwait(false),
            _ => Unread(side),
        };

        var compared = new List<CodeComparedFile>(files.Count);

        // Each file a graph lists that was compared, as it was before the changes and as they made it.
        var (were, are) = (new Dictionary<string, SideRead>(StringComparer.Ordinal), new Dictionary<string, SideRead>(StringComparer.Ordinal));

        foreach (var file in files)
        {
            var (before, after) = (await SideAsync(file.Path, file.Before).ConfigureAwait(false), await SideAsync(file.Path, file.After).ConfigureAwait(false));
            var (told, hunks) = Told(file.Path, listed.Contains(file.Path), before, after);

            if (told.Uncompared is null && listed.Contains(file.Path))
            {
                (were[file.Path], are[file.Path]) = (before, after);
            }

            if (file.Other is { } side && (told.Nodes.Count > 0 || told.Own is not null))
            {
                var other = await SideAsync(file.Path, side).ConfigureAwait(false);

                if (ReadAsText(file) && !other.Holds(before) && !other.Holds(after))
                {
                    // One after another, and no more of them once one is no text: nothing is then proved.
                    before = await TextAsync(file.Before).ConfigureAwait(false);
                    after = before.Text is null ? after : await TextAsync(file.After).ConfigureAwait(false);
                    other = after.Text is null ? other : await TextAsync(side).ConfigureAwait(false);
                }

                told = Marked(told, hunks, before, after, other);
            }

            compared.Add(told);
        }

        // Every change of them in the graph's words: each file a graph lists that was compared - so a change no side's bytes
        // tell, such as whether it can be run, is named too - and each declaration it tells. None of a file that was not
        // compared, whose change is not known.
        List<GraphAffecting> changes =
        [
            .. compared
                .Where(file => were.ContainsKey(file.Path))
                .SelectMany(file => file.Nodes.Select(node => new GraphAffecting(node.Path) { Id = node.Id }).Prepend(new GraphAffecting(file.Path))),
        ];

        if (!reach || changes.Count == 0)
        {
            return new CodebaseGraphCompared(compared);
        }

        var (was, why) = await BeforeAsync(request, were, are, changes, cancellationToken).ConfigureAwait(false);

        return new CodebaseGraphCompared(compared) { Before = was, Unheld = why };
    }

    /// <summary>
    /// What <paramref name="before"/> made <paramref name="after"/> changed, with where its lines differ: the declarations
    /// the two sides tell, and what of the file they do not; nothing where neither holds a file, or both hold the same
    /// bytes; not compared where a side that holds one was not read.
    /// </summary>
    private static (CodeComparedFile File, IReadOnlyList<CodeLineHunk> Hunks) Told(string path, bool listed, SideRead before, SideRead after)
    {
        if ((!before.Held && !after.Held) || before.Holds(after))
        {
            return (new CodeComparedFile(path), []);
        }

        var change = !before.Held ? CodeChanges.Added : !after.Held ? CodeChanges.Removed : CodeChanges.Changed;

        if (!listed)
        {
            return (new CodeComparedFile(path) { Own = (change, CodeFileChanges.Unlisted) }, []);
        }

        // A file that is not text on each side that holds one: where one side is text, what it declared is not known gone.
        if ((!before.Held || before.Binary) && (!after.Held || after.Binary))
        {
            return (new CodeComparedFile(path) { Own = (change, CodeFileChanges.Binary) }, []);
        }

        if (before.Text is not { } then)
        {
            return (new CodeComparedFile(path) { Uncompared = CodeFileSides.BeforeUnread(before.Why!) }, []);
        }

        if (after.Text is not { } now)
        {
            return (new CodeComparedFile(path) { Uncompared = CodeFileSides.AfterUnread(after.Why!) }, []);
        }

        var (declaredThen, declaredNow) = (CodebaseGraphChanges.Declared(then.Extract), CodebaseGraphChanges.Declared(now.Extract));
        var hunks = CodeLineDiff.Hunks(then.Lines, now.Lines);
        var nodes = CodebaseGraphChanges.ComparedIn(path, then.Extract, now.Extract, hunks);

        var kind = change != CodeChanges.Changed ? CodeFileChanges.Whole
            : hunks.Count == 0 ? CodeFileChanges.Layout
            : declaredThen.Count + declaredNow.Count == 0 ? CodeFileChanges.Undeclared
            : CodeUntoldLines.Any(declaredThen, then.Lines, declaredNow, now.Lines, hunks, nodes) ? CodeFileChanges.Outside
            : nodes.Count == 0 ? CodeFileChanges.Layout
            : null;

        return (new CodeComparedFile(path) { Nodes = nodes, Own = kind is null ? null : (change, kind) }, hunks);
    }

    /// <summary>
    /// <paramref name="told"/> with what of it may be all another's too, who made <paramref name="other"/> of
    /// <paramref name="before"/>: nothing where that holds the same bytes; otherwise each declaration, and the file's own
    /// change, that is not proved to stand apart (<see cref="CodeChangesApart"/>) - all of them where a side was not read
    /// as text. A file added is another's too where the other holds one there, and one taken out where it holds none.
    /// </summary>
    private static CodeComparedFile Marked(CodeComparedFile told, IReadOnlyList<CodeLineHunk> hunks, SideRead before, SideRead after, SideRead other)
    {
        if (other.Holds(before))
        {
            return told;
        }

        var apart = before.Text is { } was && after.Text is { } made && other.Text is { } others
            ? CodeChangesApart.Of(told, hunks, was, made, others)
            : (Nodes: new HashSet<string>(StringComparer.Ordinal), Own: false);

        return told with
        {
            MayBeOthers = told.Nodes.Select(node => node.Id).Where(id => !apart.Nodes.Contains(id)).ToHashSet(StringComparer.Ordinal),
            OwnMayBeOthers = told.Own switch
            {
                null => false,
                (CodeChanges.Added, _) => other.Held,
                (CodeChanges.Removed, _) => !other.Held,
                _ => !apart.Own,
            },
        };
    }

    /// <summary>
    /// What <paramref name="changes"/> changed was before them (<see cref="CodebaseAffected.Before"/>), told by the request's
    /// tree's view with the files they were compared in as the changes made them and as they were before them - or why it
    /// could not be. The view is synced whole, as at a step's start, for every other file, and linked again from what this
    /// process holds of its link, or from its extracts, with each compared file at its side after the changes
    /// (<paramref name="are"/>), then at its side before them (<paramref name="were"/>): in memory alone. So the two views
    /// differ by just what was compared, whatever way a change came - a registry's rows, which no worktree holds - and
    /// whatever the tree holds of a compared file since its sides were read.
    /// </summary>
    /// <param name="request">The tree.</param>
    /// <param name="were">Each file the changes were compared in, as it was before them.</param>
    /// <param name="are">Each of those files as the changes made it.</param>
    /// <param name="changes">The changes, in the graph's words.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    private async Task<(GraphBefore? Before, string? Why)> BeforeAsync(
        CodebaseGraphSync request,
        IReadOnlyDictionary<string, SideRead> were,
        IReadOnlyDictionary<string, SideRead> are,
        IReadOnlyList<GraphAffecting> changes,
        CancellationToken cancellationToken)
    {
        if (!_fileSystem.FileExists(request.Run.GraphManifestFile))
        {
            return (null, "the run has no codebase graph");
        }

        var graph = GraphOf(request.Run);

        try
        {
            return await graph.RunningAsync(
                async () =>
                {
                    var tree = await WholeHeldAsync(graph, request, cancellationToken).ConfigureAwait(false);
                    var held = tree is { Files: not null, Linked: not null } ? tree : LinkedTree(request.Run, tree.Name, tree.Path, tree.Entries, tree.Base, request.Shape.KeyNaming);
                    var now = With(held, are, request.Shape.KeyNaming);
                    var then = With(now, were, request.Shape.KeyNaming);

                    return (
                        (GraphBefore?)CodebaseAffected.Before(new CodebaseGraphQueries(ReadOf(request.Run, then, EmptyExtracts)), new CodebaseGraphQueries(ReadOf(request.Run, now, EmptyExtracts)), changes),
                        (string?)null);
                },
                this,
                request.Run,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return (null, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// <paramref name="tree"/> with each file of <paramref name="sides"/> as that side holds it - one where it holds none
    /// left out - linked again in memory from what <paramref name="tree"/>'s link holds (<see cref="CodeGraphLinker.Relink"/>).
    /// Each of the tree's files is taken once and each of <paramref name="sides"/> once, in no order: the linker puts them
    /// in its own.
    /// </summary>
    private static Tree With(Tree tree, IReadOnlyDictionary<string, SideRead> sides, IReadOnlyList<string>? keyNaming)
    {
        var files = new Dictionary<string, CodeGraphFile>(tree.Files!, StringComparer.Ordinal);
        var entries = new Dictionary<string, CodeGraphFileEntry>(tree.Entries, StringComparer.Ordinal);

        foreach (var (path, side) in sides)
        {
            if (side.Held)
            {
                files[path] = new CodeGraphFile(path, side.Language, side.Text?.Extract);
                entries[path] = side.Entry ?? throw new System.Diagnostics.UnreachableException($"'{path}' was compared, and its side holds no entry.");
            }
            else
            {
                files.Remove(path);
                entries.Remove(path);
            }
        }

        return tree with { Entries = entries, Files = files, Linked = CodeGraphLinker.Relink(tree.Linked!, [.. files.Values], keyNaming), Symbols = null };
    }

    /// <summary>
    /// The settings the files of <paramref name="request"/>'s tree were read with (<see cref="CodeGraphSettings"/>): as this process
    /// last linked it - a view's, else the base's - else as the records say, of each file an implementation that gives settings
    /// read (<see cref="ICodeGraphExtractor.Gives"/>), the few a tree holds, alone looked at; none where the run has no graph.
    /// </summary>
    private CodeGraphSettings SettingsOf(CodebaseGraphSync request)
    {
        var graph = GraphOf(request.Run);
        var held = (request.Agent is { } agent ? graph.Views.GetValueOrDefault(agent) : null) ?? graph.Base;

        if (held?.Settings is { } settings)
        {
            return settings;
        }

        return (held?.Entries ?? ManifestOrNull(request.Run)?.Files) is { } entries
            ? CodeGraphSettings.Of(entries
                .Where(file => file.Value is { Language: { } language, Extract: not null } && _extractors.Find(language) is { } extractor && extractor.Gives.Count > 0)
                .Select(file => (file.Key, ExtractOrNull(request.Run, file.Value.Extract!, file.Key)?.Extract)))
            : CodeGraphSettings.None;
    }

    /// <summary>
    /// Each blob of <paramref name="held"/> read as a sync reads a file, as the file at the path that names it: an
    /// implementation's answer may read the path. Every blob is read, whatever its size, its bytes let go once its extracts
    /// are made (<see cref="EachBlobAsync"/>); with the settings the tree's own files were read with (<see cref="SettingsOf"/>),
    /// so what is made of a side is what the tree's graph makes of its file.
    /// </summary>
    /// <param name="tree">A tree of the repository that holds them.</param>
    /// <param name="held">Each path with its blob.</param>
    /// <param name="shape">How the workflow shapes the graph.</param>
    /// <param name="settings">The settings the tree's configurations give its files (<see cref="CodeGraphSettings"/>).</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    private async Task<IReadOnlyDictionary<(string Path, string Blob), SideRead>> BlobSidesAsync(string tree, IReadOnlyList<(string Path, string Blob)> held, CodebaseGraphShape shape, CodeGraphSettings settings, CancellationToken cancellationToken)
    {
        List<string> blobs = [.. held.Select(one => one.Blob).Distinct(StringComparer.Ordinal)];
        IReadOnlyList<long?> sizes = blobs.Count == 0 ? [] : await _gitClient.ReadBlobSizesAsync(tree, blobs, cancellationToken).ConfigureAwait(false);
        var pathsOf = held.ToLookup(one => one.Blob, one => one.Path, StringComparer.Ordinal);
        var sides = new Dictionary<(string Path, string Blob), SideRead>();

        await EachBlobAsync(
            tree,
            blobs,
            sizes,
            (blob, contents) =>
            {
                foreach (var path in pathsOf[blob])
                {
                    sides[(path, blob)] = contents is { } bytes
                        ? SideOf(Read(path, blob, CodeFileText.Decode(bytes), bytes.Length, shape, written: null, settings), FileContentHash.Of(bytes))
                        : SideRead.NoBlob;
                }
            },
            cancellationToken).ConfigureAwait(false);

        return sides;
    }

    /// <summary>
    /// Each of <paramref name="blobs"/> read as text alone, whatever it is of. Every one is, whatever its size: one of
    /// <see cref="BaseBlobsTogether"/> bytes or more from a file git writes it to, so it is never held whole, and the rest
    /// together (<see cref="EachBlobAsync"/>).
    /// </summary>
    /// <param name="tree">A tree of the repository that holds them.</param>
    /// <param name="blobs">Their ids, each once.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    private async Task<IReadOnlyDictionary<string, SideRead>> BlobTextsAsync(string tree, IReadOnlyList<string> blobs, CancellationToken cancellationToken)
    {
        IReadOnlyList<long?> sizes = blobs.Count == 0 ? [] : await _gitClient.ReadBlobSizesAsync(tree, blobs, cancellationToken).ConfigureAwait(false);
        var sized = blobs.Zip(sizes).ToLookup(one => one.Second >= BaseBlobsTogether);
        var texts = new Dictionary<string, SideRead>(StringComparer.Ordinal);

        foreach (var (blob, _) in sized[true])
        {
            try
            {
                texts[blob] = await _gitClient.UnpackedAsync(tree, blob, file => DecodedAsync(file, digest: null, (decoded, _) => TextOf(decoded), cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HarnessException ex)
            {
                // That of its own file alone: no other's is any less told.
                texts[blob] = new SideRead(Held: true) { Why = $"its blob could not be read: {ex.Message.TrimEnd('.')}" };
            }
        }

        await EachBlobAsync(
            tree,
            [.. sized[false].Select(one => one.First)],
            [.. sized[false].Select(one => one.Second)],
            (blob, contents) => texts[blob] = contents is { } bytes ? TextOf(CodeFileText.Decode(bytes)) : SideRead.NoBlob,
            cancellationToken).ConfigureAwait(false);

        return texts;
    }

    /// <summary>
    /// Gives <paramref name="read"/> each of <paramref name="blobs"/> with its bytes, or none where git holds no such blob:
    /// they are read together in parts of about <see cref="BaseBlobsTogether"/> bytes - a part that loses nothing, whatever
    /// a blob's size - each part's bytes let go before the next is read.
    /// </summary>
    private async Task EachBlobAsync(string tree, IReadOnlyList<string> blobs, IReadOnlyList<long?> sizes, Action<string, byte[]?> read, CancellationToken cancellationToken)
    {
        foreach (var part in Parts(blobs, sizes))
        {
            var contents = await _gitClient.ReadBlobsAsync(tree, part, cancellationToken).ConfigureAwait(false);

            for (var at = 0; at < part.Count; at++)
            {
                read(part[at], contents[at]);
            }
        }
    }

    /// <summary>
    /// The file that holds <paramref name="side"/>, one held by a file, as <paramref name="read"/> reads it once decoded,
    /// given its size and its digest too; not read where there is none (<see cref="DecodedAsync"/>).
    /// </summary>
    private async Task<SideRead> FileSideAsync(CodeFileSide side, Func<CodeFileDecoding, long, string, SideRead> read, CancellationToken cancellationToken)
    {
        var (digest, (file, why)) = side switch
        {
            CodeFileSide.Bytes bytes => (bytes.Digest, (bytes.At, (string?)null)),
            CodeFileSide.Copied copied => (copied.Digest, await copied.CopyAsync(cancellationToken).ConfigureAwait(false)),
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Not a side held by a file."),
        };

        return file is null
            ? new SideRead(Held: true) { Why = why }
            : await DecodedAsync(file, digest, (decoded, length) => read(decoded, length, digest), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The file at <paramref name="file"/> as <paramref name="read"/> reads it once decoded, given its size too - not read
    /// where it is gone, cannot be read, or no longer holds the content <paramref name="digest"/> names where that is given,
    /// which is asked once it was read, so what was read is that content.
    /// </summary>
    private async Task<SideRead> DecodedAsync(string file, string? digest, Func<CodeFileDecoding, long, SideRead> read, CancellationToken cancellationToken)
    {
        try
        {
            if (_fileSystem.StandingOf(file) is not { } standing)
            {
                return new SideRead(Held: true) { Why = "it is no longer there" };
            }

            SideRead side;

            using (var decoded = await CodeFileText.DecodeAsync(_fileSystem, file, standing.Length, cancellationToken).ConfigureAwait(false))
            {
                side = read(decoded, standing.Length);
            }

            return digest is null || (await FileContentHash.OfAsync(_fileSystem, file, cancellationToken).ConfigureAwait(false)).Content == digest
                ? side with { Digest = digest }
                : new SideRead(Held: true) { Why = "it holds other content now than when it was weighed" };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SideRead(Held: true) { Why = $"it could not be read: {ex.Message.TrimEnd('.')}" };
        }
    }

    /// <summary>What <paramref name="decoded"/> holds read as text alone, its lines kept past it; not read where it is no text.</summary>
    private static SideRead TextOf(CodeFileDecoding decoded)
        => decoded.IsRead
            ? new SideRead(Held: true) { Text = new CodeFileRead(null, [.. decoded.Text.Lines]) }
            : new SideRead(Held: true) { Why = decoded.Why };

    /// <summary>
    /// The bytes a change-first comparison reads its base's blobs together in, about: a part, never a bound - every blob is
    /// read, and one larger than it alone - so the base's side of a change holds one part's bytes at a time.
    /// </summary>
    internal const long BaseBlobsTogether = 64L * 1024 * 1024;

    /// <summary>
    /// <paramref name="blobs"/> in their order, in parts whose sizes together come to about <see cref="BaseBlobsTogether"/>:
    /// each part closed by the blob that brings it to that, a blob of no known size a part's like any other.
    /// </summary>
    private static IEnumerable<List<string>> Parts(IReadOnlyList<string> blobs, IReadOnlyList<long?> sizes)
    {
        var part = new List<string>();
        long bytes = 0;

        for (var at = 0; at < blobs.Count; at++)
        {
            part.Add(blobs[at]);
            bytes += sizes[at] ?? 0;

            if (bytes >= BaseBlobsTogether)
            {
                yield return part;
                (part, bytes) = ([], 0);
            }
        }

        if (part.Count > 0)
        {
            yield return part;
        }
    }

    /// <summary>
    /// A side whose bytes, of <paramref name="digest"/>, were read as a sync reads a file - its extract and its lines - or,
    /// where no implementation read it or it is kept out as generated code, none and why.
    /// </summary>
    private static SideRead SideOf(FileRead read, string digest)
        => read is { Stored: { } stored, Lines: { } lines } && !string.Equals(read.Entry.State, CodeFileStates.Generated, StringComparison.Ordinal)
            ? new SideRead(Held: true) { Digest = digest, Text = new CodeFileRead(stored.Extract, lines), Language = read.Entry.Language, Entry = read.Entry }
            : new SideRead(Held: true)
            {
                Digest = digest,
                Why = Unextracted(read.Entry.State, read.Entry.Why),
                Binary = string.Equals(read.Entry.State, CodeFileStates.Binary, StringComparison.Ordinal),
                Entry = read.Entry,
            };

    /// <summary>Why a file in <paramref name="state"/> tells no declaration a change-first comparison can read: kept out as generated code, or what its entry says kept it unread.</summary>
    private static string Unextracted(string state, string? why)
        => string.Equals(state, CodeFileStates.Generated, StringComparison.Ordinal) ? "kept out as generated code" : why ?? state;

    /// <summary>One side of a file's change as it was read, or was not.</summary>
    /// <param name="Held">Whether it holds a file.</param>
    private sealed record SideRead(bool Held)
    {
        /// <summary>No file there.</summary>
        public static SideRead None { get; } = new(Held: false) { Text = CodeFileRead.None };

        /// <summary>A blob git holds none of.</summary>
        public static SideRead NoBlob { get; } = new(Held: true) { Why = "its blob could not be read" };

        /// <summary>The SHA-256 of its content; null where it holds no file, or one whose content is not known.</summary>
        public string? Digest { get; init; }

        /// <summary>
        /// Its lines, with its extract where it was read for one, and nothing of no file; null where it holds a file that
        /// is no text, or that no implementation read where one was to.
        /// </summary>
        public CodeFileRead? Text { get; init; }

        /// <summary>The implementation that read it; null where none did.</summary>
        public string? Language { get; init; }

        /// <summary>Its entry as a sync of it would keep it, where its bytes were read for one; null otherwise.</summary>
        public CodeGraphFileEntry? Entry { get; init; }

        /// <summary>Why it was not read; null where it was, or holds no file.</summary>
        public string? Why { get; init; }

        /// <summary>Whether it is not text.</summary>
        public bool Binary { get; init; }

        /// <summary>Whether it is known to hold the very bytes <paramref name="other"/> does.</summary>
        public bool Holds(SideRead other) => Digest is { } digest && digest == other.Digest;
    }

    /// <summary>The lines of the file at <paramref name="absolute"/> as an extract numbers them, read streamed; null where it is gone, cannot be read now, or does not decode.</summary>
    private async Task<IReadOnlyList<string>?> LinesNowAsync(string absolute, string path, CancellationToken cancellationToken)
    {
        try
        {
            if (_fileSystem.StandingOf(absolute) is not { } standing)
            {
                return null;
            }

            // The lines are kept past the text, which lets go of what it reads once it is disposed: the comparison holds them.
            using var decoded = await CodeFileText.DecodeAsync(_fileSystem, absolute, standing.Length, cancellationToken).ConfigureAwait(false);
            return decoded.IsRead ? [.. decoded.Text.Lines] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the bytes of the file at <paramref name="path"/> are, whatever their size, by the core's rules - binary or
    /// undecodable, as <paramref name="decoded"/> found them - and then by the implementation that claims them, whose extract
    /// is completed with every node's digest: its entry, the extract to store once its blob is confirmed, whether the bytes
    /// decided the entry - a state a later sync may keep while the file stands as it did - rather than a failure to read
    /// them, which is tried again, and its lines where it decoded. The one reading of a file's text into an extract: a
    /// sync's of the file, and the change-first base's of its blob.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="blob">The id git gives the bytes.</param>
    /// <param name="decoded">What the bytes are to the graph (<see cref="CodeFileText.Decode"/>, <see cref="CodeFileText.DecodeAsync"/>).</param>
    /// <param name="length">How many bytes they are.</param>
    /// <param name="shape">What the workflow's <c>codebaseGraph</c> says: the languages it uses, and whether generated code is kept out.</param>
    /// <param name="written">When the file was written, which its entry records; null for a blob.</param>
    /// <param name="settings">The settings the tree's configurations give its files (<see cref="CodeGraphSettings"/>).</param>
    private FileRead Read(string path, string blob, CodeFileDecoding decoded, long length, CodebaseGraphShape shape, DateTime? written, CodeGraphSettings settings)
    {
        if (!decoded.IsRead)
        {
            return new FileRead(new CodeGraphFileEntry(blob, decoded.State, length) { Why = decoded.Why, Mtime = written }, null, true, null);
        }

        try
        {
            return Read(path, blob, decoded.Text, length, shape, written, settings);
        }
        catch (CodeTextChangedException)
        {
            // A block of a text read over its file that no longer decodes as it did: nothing is made of what was read, and the
            // file is read again by the next sync.
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = CodeFileDecoding.ChangedWhileRead.Why, Mtime = written }, null, false, null);
        }
    }

    /// <summary>
    /// What <paramref name="text"/>, the decoded text of the file at <paramref name="path"/>, is by the implementation that
    /// claims it (<see cref="Read(string, string, CodeFileDecoding, long, CodebaseGraphShape, DateTime?, CodeGraphSettings)"/>),
    /// read by position - its lines are the text's, made strings only as they are read - with the settings of each kind it
    /// takes that <paramref name="settings"/> give the file, whose digest its extract's name and its entry hold.
    /// </summary>
    private FileRead Read(string path, string blob, CodeText text, long length, CodebaseGraphShape shape, DateTime? written, CodeGraphSettings settings)
    {
        var route = _extractors.Route(path, text, shape.Claims);
        var lines = text.Lines;

        if (route.Failed is { } failed)
        {
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = failed, Mtime = written }, null, false, lines);
        }

        if (route.Extractor is not { } claimant)
        {
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Ambiguous, length) { Why = route.Ambiguous, Mtime = written }, null, true, lines);
        }

        var extractor = shape.Uses(claimant.Language) ? claimant : _extractors.Fallback;
        var given = settings.For(path, extractor.Takes);
        var digest = CodeGraphSettings.Digest(given);
        FileExtract extract;

        try
        {
            extract = extractor.Extract(new CodeFileInput(path, text) { Settings = given }).WithDigests(text);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or CodeTextChangedException))
        {
            // The contract's kit holds every implementation to answering for any text; one that throws is a defect of
            // it, said for the one file and never the end of the sync.
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = $"its implementation '{extractor.Language}' failed on it: {ex.Message.TrimEnd('.')}", Mtime = written }, null, false, lines);
        }

        var stored = new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, extractor.Language, extractor.Version, blob, path, lines.Count, extract) { Settings = digest };

        // A file gives settings only of a kind its implementation says it gives: those alone a graph read from its records looks
        // at to know what its files were read with (SettingsOf).
        if ((stored.Problem() ?? (extract.Gives is { } gives && !extractor.Gives.Contains(gives.Kind, StringComparer.Ordinal) ? $"it gives settings of '{gives.Kind}', which '{extractor.Language}' does not say it gives" : null)) is { } wrong)
        {
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = $"its implementation '{extractor.Language}' answered what is no extract: {wrong}", Mtime = written }, null, false, lines);
        }

        // A file read keeps why it is generated, where its implementation said, in its why: the mark a later sync keeps.
        var entry = new CodeGraphFileEntry(blob, StateOf(extractor, extract.Generated is not null, shape), length)
        {
            Language = extractor.Language,
            Why = extract.Generated,
            Lines = lines.Count,
            Mtime = written,
            Extract = CodeGraphIds.ExtractName(blob, path, extractor.Language, extractor.Version, digest),
            Settings = digest,
        };

        return new FileRead(entry, stored, true, lines);
    }

    /// <summary>What reading a file's bytes made: its entry, its extract where one was made, whether the bytes decided the entry, and its lines where it decoded.</summary>
    private sealed record FileRead(CodeGraphFileEntry Entry, CodeGraphStoredExtract? Stored, bool Settled, IReadOnlyList<string>? Lines);

    /// <summary>The state a file read by <paramref name="extractor"/> is in.</summary>
    private static string StateOf(ICodeGraphExtractor extractor, bool generated, CodebaseGraphShape shape)
        => generated && shape.ExcludeGenerated ? CodeFileStates.Generated
            : extractor.Claims.Fallback ? CodeFileStates.Listed
            : extractor.Outlines ? CodeFileStates.Outlined
            : CodeFileStates.Parsed;

    /// <summary>
    /// The extract <paramref name="name"/> of <paramref name="path"/> in <paramref name="run"/>'s graph, where it reads as the
    /// one that name is made of - its path, and the blob, the implementation and the version its name says - and null where
    /// it is none or does not, which is made again from its file. One that could not be read at all is no extract that does
    /// not read, and fails the sync.
    /// </summary>
    private CodeGraphStoredExtract? ExtractOrNull(OrchestratorLayout run, string name, string path)
    {
        try
        {
            return _store.ReadGraphExtract(run.GraphExtractFile(name)) is { } stored
                && stored.Path == path
                && CodeGraphIds.ExtractName(stored.Blob, stored.Path, stored.Language, stored.Version, stored.Settings) == name
                ? stored
                : null;
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
        {
            return null;
        }
    }

    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly OrchestrationStore _store = store;
    private readonly CodeGraphExtractors _extractors = extractors;
    private readonly IHostPlatform _platform = platform;
    private readonly IToolIdentityProvider _identity = identity;
    private readonly IHarnessOutput _output = output;
    private readonly TimeProvider _time = time;

    /// <summary>One file of the tree as it was listed.</summary>
    /// <param name="Blob">The blob git gives its content, or the submodule's commit; null for a link it does not hold.</param>
    /// <param name="Link">Whether it is a link - git records it as one, or a link lies along its path on disk.</param>
    /// <param name="Submodule">Whether it is a submodule.</param>
    private sealed record Listed(string? Blob, bool Link, bool Submodule);

    /// <summary>What one listing of a tree found.</summary>
    /// <param name="Files">Each file the graph keeps, as it was listed.</param>
    /// <param name="Head">The tree's HEAD; null where it has no commit.</param>
    /// <param name="Dirty">Whether git listed anything that is not the tree's HEAD.</param>
    /// <param name="Unnamed">Each file it could not name, or found gone before git hashed it, by the name it is said by.</param>
    /// <param name="Hashed">How many working files git hashed.</param>
    private sealed record Listing(SortedDictionary<string, Listed> Files, string? Head, bool Dirty, IReadOnlyDictionary<string, CodebaseGraphSkipped> Unnamed, int Hashed);
}
