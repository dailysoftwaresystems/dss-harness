using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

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
    /// (<see cref="GitFailure.Exit"/>);
    /// a lock of the graph's journal another user on this machine holds (<see cref="HarnessExit.Refused"/>, unmarked: no
    /// record that does not read);
    /// a record could not be read or written, by its cause.
    /// </exception>
    /// <exception cref="UntoldPathException">Where a file the tree holds leads cannot be told past a place, which is named; no record lists the file.</exception>
    Task<CodebaseGraphSynced> SyncAsync(CodebaseGraphSync request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Brings the graph of one tree up to date by <paramref name="paths"/> alone, with no listing of the rest, after its
    /// reads either: git is asked what it holds of those paths, as a listing would say it, and each is kept, read again or
    /// taken out - the paths a fold wrote and deleted, as its verb reports them - each whole, with every file beneath it
    /// git lists or the graph kept, and the sync's line names each path it took (<see cref="CodeGraphSyncLine.Took"/>): a
    /// place it took the tree's view owes no more. Where the tree's HEAD moved since its last
    /// sync, every path git names changed between the commit that sync recorded and the one HEAD names now is taken too,
    /// so a commit made meanwhile that touched no path given leaves nothing as the older commit held it; where git cannot
    /// name them - that commit no longer held, or either naming none - the tree is synced whole.
    /// <see langword="null"/> where that tree has no graph yet: there is nothing to bring up to date.
    /// </summary>
    /// <param name="request">What to sync, how the workflow shapes it, and why; never a rebuild.</param>
    /// <param name="paths">The paths, relative to the tree with forward separators.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <exception cref="HarnessException">
    /// The tree's record does not read (<see cref="HarnessExit.Refused"/>, marked <see cref="HarnessException.Unreadable"/>),
    /// saying why: only a whole sync builds it again;
    /// a lock of the graph's journal another user on this machine holds (<see cref="HarnessExit.Refused"/>, unmarked: no
    /// record that does not read);
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or failed to list the paths
    /// (<see cref="GitFailure.Exit"/>); a record could not be read or written, by its cause.
    /// </exception>
    /// <exception cref="UntoldPathException">Where a file the tree holds leads cannot be told past a place, which is named; no record lists the file.</exception>
    Task<CodebaseGraphSynced?> SyncPathsAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// The check every answer makes of the files it names, before it is given: each file's size and time against what the
    /// tree's graph recorded - trusted only where that time is older than the tree's last whole sync, as git trusts an
    /// entry older than its index - a file either of them moved, whose time is not older, or that could not be read listed
    /// again by its path, as a sync by paths lists it, and one whose blob moved or that could not be read read again, its
    /// view updated and linked again, on the spot, where any changed - its head as its last sync recorded it, and dirty
    /// where a file moved or went, since a check cannot tell a change committed since from one not - so what the answer is
    /// made from is each file as it is, and each extract it names is read before the check returns. A check that goes
    /// through writes a line of the sync log naming each file it looked at, whether or not any moved, so the view owes
    /// none of them any more (<see cref="CodeGraphSyncLine.Checked"/>). A tree with no graph yet, or one this process holds
    /// neither a link nor the lookups of, is synced whole first; a link or a submodule stands as it was listed. The
    /// answer's read holds the graph as a sync under way does from its making until it is disposed - used long after the
    /// check ended, it reads no extract a sweep took out meanwhile - so its taker disposes it once done with it.
    /// </summary>
    /// <param name="request">The tree, how the workflow shapes it, and why; never a rebuild.</param>
    /// <param name="paths">The files the answer names, relative to the tree with forward separators.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <exception cref="HarnessException">
    /// A file the answer names whose extract is not there or does not read, its view's records reading else
    /// (<see cref="HarnessExit.Refused"/>, unmarked: what it holds is untold, never nothing), saying why and what becomes of
    /// it;
    /// a lock of the graph's journal another user on this machine holds (<see cref="HarnessExit.Refused"/>, unmarked: no
    /// record that does not read);
    /// git could not be started (<see cref="HarnessExit.ToolMissing"/>), or failed to list or hash the tree
    /// (<see cref="GitFailure.Exit"/>); a record could not be read or written, by its cause.
    /// </exception>
    /// <exception cref="UntoldPathException">Where a file the tree holds leads cannot be told past a place, which is named; no record lists the file.</exception>
    Task<CodebaseGraphChecked> CheckAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// What each file of <paramref name="paths"/> declares as it stands on the disk now, read alone: by its language's implementation, with the
    /// settings and under the build units the request's view holds, so each declaration is named as the graph names it - and bound to nothing,
    /// linked into nothing and recorded nowhere. It waits for no sync of the tree and makes none wait: what an answer that names one file just
    /// written tells of it, while the sync that takes the file in is still to come.
    /// </summary>
    /// <param name="request">The tree and how the workflow shapes it.</param>
    /// <param name="paths">The files, relative to the tree with forward separators.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>Each file's extract, by its path; none of one the graph lists none of, that is not there, or that does not read as its language now.</returns>
    Task<IReadOnlyDictionary<string, FileExtract>> ReadAloneAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// What says the character set of each file of the request's tree, by its path relative to the tree with forward separators, there or not, where its bytes do not say it themselves: what the tree's builds name for its language
    /// (<see cref="ICodeGraphResolver.CharsetOf"/>), as they stand when the first is asked - the one rule a sync reads such a file by, for one who reads or writes the file beside the graph. What is given serves one call, whose builds are read once
    /// whatever files it asks of; null of a file where no build says one of its language. It starts no toolchain and writes nothing.
    /// </summary>
    /// <param name="request">The tree.</param>
    Func<string, Func<CharacterSet?>?> CharsetsOf(CodebaseGraphSync request);

    /// <summary>
    /// Removes the view of <paramref name="agent"/>'s worktree from the run's graph, where it has one: the agent is gone. What
    /// each resolver keeps of the view is taken out while its place is held across the machine's processes, as a bind of it
    /// holds it (<see cref="Orchestration.OrchestrationStore.HoldGraphResolvedAsync"/>): another process's bind of a place of
    /// the view is waited for, never written beside the delete.
    /// </summary>
    /// <param name="run">The run whose graph it is.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Cancels the wait for a sync of that view, or for another process's bind of a place of it.</param>
    Task DropViewAsync(OrchestratorLayout run, string agent, CancellationToken cancellationToken = default);

    /// <summary>
    /// The run's graph as it stands on disk, read only: no gate taken, no sync - but of a view left standing on a base that is gone, which this
    /// process synced before, made again as it is read -, nothing written but an extract found that
    /// does not read taken out, and said, which the next sync makes again - or said with why it could not be taken out,
    /// failing no read - and the process's name among the graph's syncs under way. The base, or the view of <paramref name="agent"/>'s worktree where one is asked - the overlay of what the
    /// worktree holds otherwise over the base as it stands, linked in memory from the extracts on disk. A base whose link
    /// result on disk is its manifest's and this build's linker's reads each extract as it is asked; a view, and a base
    /// linked again in memory, read every extract its records name once, as it is linked. The answer holds the graph as a sync under way does until it is disposed, so no sweep takes out an
    /// extract its records name while it reads them: its taker disposes it once done with it. For the
    /// <c>query-codebase-graph</c> verb, where an
    /// answer is read by hand with no run under way, so what was served can be checked. <see langword="null"/> where the run
    /// has no graph, or the named view was not made yet; the file at a node's span is not read, so a body is read from the
    /// tree against this.
    /// </summary>
    /// <param name="run">The run whose graph it is.</param>
    /// <param name="agent">The agent whose view to read; <see langword="null"/> for the base.</param>
    /// <param name="agentsWork">What says the tree may hold agents' work, as a sync of it says (<see cref="CodebaseGraphSync.AgentsWork"/>): a view linked again asks its toolchain which generators its build runs.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// The base's manifest or the view's record is there and does not read, or the view stands on a base the graph no
    /// longer keeps and this process never synced it, or it was left so again (<see cref="HarnessExit.Refused"/>, saying why, marked <see cref="HarnessException.Unreadable"/>, and <see cref="HarnessException.OffItsBase"/> where such a view is it: what a
    /// taker serving such a graph as none asks, through <see cref="CodebaseGraphService.ReadOnlyOrUnreadAsync"/>); a lock of
    /// the graph's journal another user on this machine holds (<see cref="HarnessExit.Refused"/>, unmarked); a record could
    /// not be read at all, by its cause.
    /// </exception>
    Task<CodebaseGraphRead?> ReadOnlyAsync(OrchestratorLayout run, string? agent, GraphAgentsWork? agentsWork, CancellationToken cancellationToken = default);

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
    /// the repository does not hold, for one (<see cref="GitFailure.Exit"/>).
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
    /// the repository does not hold, for one (<see cref="GitFailure.Exit"/>).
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
    /// the request's tree's view is synced whole, then, for each side that is not the tree as it stands, linked again in memory
    /// with every file compared at that side - after the changes, before them -, each a resolver binds bound as the side holds it
    /// (<see cref="CodeGraphResolvers.BindVersionAsync"/>) - so the two views differ by just what was compared,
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
    /// (<see cref="GitFailure.Exit"/>).
    /// </exception>
    Task<CodebaseGraphCompared> CompareAsync(CodebaseGraphSync request, IReadOnlyList<CodeFileSides> files, bool reach, CancellationToken cancellationToken = default);
}

/// <summary>One sync asked of a run's graph.</summary>
/// <param name="Repository">The repository whose main checkout is the graph's base, and whose other runs a first sync seeds from.</param>
/// <param name="Run">The run whose graph it is.</param>
/// <param name="Shape">What the workflow's <c>codebaseGraph</c> says.</param>
/// <param name="WorktreesRoot">The configured worktrees root, which the tool's state paths name.</param>
/// <param name="Rebuild">Whether every file of the tree is extracted again, no extract reused, and nothing gone by that a resolver or a program of its kept of it - of the main checkout, nor of any agent's tree: a person's way out of a record that is wrong.</param>
/// <param name="Why">What asked for it: a step, by its instance; a fold; a step's start; an answer's check.</param>
public sealed record CodebaseGraphSync(HarnessLayout Repository, OrchestratorLayout Run, CodebaseGraphShape Shape, string WorktreesRoot, bool Rebuild, string Why)
{
    /// <summary>The agent's worktree whose view is synced; <see langword="null"/> for the base.</summary>
    public CodebaseGraphWorktree? Worktree { get; init; }

    /// <summary>The agent whose worktree's view is synced; <see langword="null"/> for the base.</summary>
    public string? Agent => Worktree?.Agent;

    /// <summary>
    /// The checkout whose own graph this is (<see cref="CheckoutGraph"/>), the main one or a linked worktree, which the
    /// graph's base is of; <see langword="null"/> for a run's and a side-task's, whose base is the main checkout's.
    /// </summary>
    public string? Checkout { get; init; }

    /// <summary>
    /// What says the tree may hold agents' work, whose toolchain the sync then holds inside the operating system's isolation
    /// (<see cref="GraphToolchain"/>); <see langword="null"/> of a tree that is a person's own, whose toolchain runs as their
    /// build of it does.
    /// </summary>
    public GraphAgentsWork? AgentsWork { get; init; }

    /// <summary>The tree synced, absolute: the agent's worktree, else the checkout the base is of.</summary>
    public string Tree => Worktree?.Path ?? Checkout ?? Repository.MainCheckoutRoot;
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

    /// <summary>How many of the view's <see cref="Edges"/> are of each kind (<see cref="CodebaseGraphEdgeKind.Of"/>): each kind one holds, in the order of the kinds' names.</summary>
    public IReadOnlyList<CodebaseGraphEdgeKind> EdgeKinds { get; init; } = [];

    /// <summary>The digest of the base's manifest the view stands on: the base's own for the base, the one a view was made against for a view.</summary>
    public string Base { get; init; } = string.Empty;

    /// <summary>
    /// Each whole fallback the sync made, with why, in the order it said them in its text: a resolver's, though a sync by
    /// paths told it its change - it judged or bound the tree, or told the generators of its projects, whole
    /// (<see cref="CodebaseGraphService.ResolvedWhole"/>) - and a record kept with a journal written whole, though the sync
    /// made a line of its change, the line not following the one on disk (<see cref="CodebaseGraphService.RecordWhole"/>);
    /// and, of any sync, what a program of a resolver's made from nothing (<see cref="CodebaseGraphService.ResolvedAnew"/>);
    /// none where it made none.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// The files the graph could not read - their state <see cref="CodeFileStates.Unreadable"/>, each with why: what makes it
    /// incomplete, an implementation's defect among them.
    /// </summary>
    public IReadOnlyList<CodebaseGraphSkipped> Unreadable => [.. Skipped.Where(file => file.State == CodeFileStates.Unreadable)];
}

/// <summary>What one check of the files an answer names found, and the view the answer is made from.</summary>
/// <param name="Read">The view as it is once the check is made: each file it names as it is; it holds the graph until it is disposed.</param>
/// <param name="Checked">How many of the files named the view holds, each looked at.</param>
/// <param name="Hashed">
/// How many git was asked of again, as a sync by their paths lists them: those whose size or time moved, were never recorded,
/// are not older than the tree's last whole sync, or could not be read.
/// </param>
/// <param name="Extracted">How many an implementation read again: those whose blob moved, or that could not be read.</param>
/// <param name="Removed">How many were gone, and left the view.</param>
public sealed record CodebaseGraphChecked(CodebaseGraphRead Read, int Checked, int Hashed, int Extracted, int Removed);

/// <summary>
/// One view of a run's graph as a sync or a check left it in this process, or as a read only read it from disk, which an
/// answer is made from: each file it keeps with its entry and extract, and its nodes and edges. It holds the graph from
/// its making until it is disposed - a read only's, a check's and a sync's alike, used after its sync ended or not - so
/// no sweep takes out an extract its records name while it may read one as asked: its taker disposes it once done.
/// </summary>
public sealed class CodebaseGraphRead : IDisposable
{
    /// <summary>
    /// What the answer holds of the graph from its making until it is disposed (the service's <c>Graph.Reading</c>), so no
    /// sweep takes out an extract its records name while it reads them as asked; null for a view of no run's graph, made
    /// in memory alone.
    /// </summary>
    private readonly IDisposable? _reading;

    /// <summary>How many hold the view's read: its taker until it is disposed, and each that goes on reading it after (<see cref="Hold"/>).</summary>
    private int _holds = 1;

    private int _disposed;

    /// <summary>
    /// The stop of the call a view is asked by now, where that call named one (<see cref="AskedBy"/>). A view is made by one
    /// call and asked by many after it - a step's by each of its agent's tool calls, one a check or a sync took in a call's
    /// place by each call after that one, a side-task's by each message of its chat - and what a read of it as asked waits on
    /// (a take-out's move, while another program holds the file) is the asking call's to stop: the call that made the view
    /// has ended by then, its stop let go, or left stopped by that call's own end (a turn cut after its check answered).
    /// </summary>
    private static readonly AsyncLocal<CancellationToken?> Asker = new();

    private readonly IReadOnlyDictionary<string, CodeGraphFile>? _files;
    private readonly IReadOnlyDictionary<string, FileExtract> _checked;
    private readonly Func<string, CodeGraphFileEntry, FileExtract?> _stored;
    private readonly Lazy<CodeGraphSymbolsFile> _symbols;

    /// <summary>
    /// A view, reading the extract the graph's records hold of a file by <paramref name="stored"/>, given the stop that read
    /// waits on: the asking call's (<see cref="AskedBy"/>), else <paramref name="made"/>, the stop of the call that makes it.
    /// </summary>
    internal CodebaseGraphRead(string view, CodeGraphTreeRoot root, string? head, IReadOnlyDictionary<string, CodeGraphFileEntry> files, IReadOnlyDictionary<string, CodeGraphFile>? linked, IReadOnlyDictionary<string, FileExtract> checkedExtracts, Func<CodeGraphSymbolsFile> symbols, Func<string, CodeGraphFileEntry, CancellationToken, FileExtract?> stored, CodeFileJoin? join = null, IDisposable? holding = null, CancellationToken made = default)
    {
        _reading = holding;
        View = view;
        Root = root;
        Head = head;
        Files = files;
        _files = linked;
        _checked = checkedExtracts;
        _stored = (path, entry) => stored(path, entry, Asking ?? made);
        _symbols = new Lazy<CodeGraphSymbolsFile>(symbols);
        Join = join;
    }

    /// <summary>
    /// Makes <paramref name="cancellationToken"/> the stop every read of a view waits on (<see cref="Extract(string)"/>) for
    /// the call under way, until the answer is disposed, which puts back the one before: what each call that asks a view it
    /// may not have made names as it begins - each tool call of an agent (<c>AgentToolRuntime</c>), one that has a context
    /// pack made among them - so that call's stop, the first Ctrl+C, a safe pause or the turn's cut, ends such a wait. A read no
    /// asking call named a stop for waits on the stop the view was made under.
    /// </summary>
    /// <param name="cancellationToken">The asking call's stop.</param>
    public static IDisposable AskedBy(CancellationToken cancellationToken)
    {
        var before = Asker.Value;
        Asker.Value = cancellationToken;

        return new AskerRestored(before);
    }

    /// <summary>The stop the call under way named for every read of a view it makes (<see cref="AskedBy"/>); null where it named none.</summary>
    internal static CancellationToken? Asking => Asker.Value;

    /// <summary>Puts back the asking call's stop that stood before one was named (<see cref="AskedBy"/>), once.</summary>
    private sealed class AskerRestored(CancellationToken? before) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                Asker.Value = before;
            }
        }
    }

    /// <summary>
    /// The join of the tree's files its link made, where the view is of a tree linked in this run
    /// (<see cref="CodeGraphLinked.Join"/>): what a file the tree keeps out of its links reads is read against it, and the
    /// tree is not joined again; <see langword="null"/> for a view read back from the store.
    /// </summary>
    internal CodeFileJoin? Join { get; }

    /// <summary>
    /// Whether an implementation the run's graph uses claims the file at a path (<see cref="CodeGraphExtractors.MayRead"/>):
    /// what a file there the view holds as given to none (<see cref="CodeFileStates.Untold"/>) holds is then untold
    /// (<see cref="CodebaseGraphQueries.Untold"/>). Every path is where the view was made with no record of what the graph
    /// uses to say.
    /// </summary>
    internal Func<string, bool> MayRead { get; init; } = _ => true;

    /// <summary>The view: <c>base</c>, or the agent's name.</summary>
    public string View { get; }

    /// <summary>The tree it is of, absolute.</summary>
    public string Tree => Root.Directory;

    /// <summary>
    /// Where the tree it is of stands (<see cref="CodeGraphTreeRoot"/>): what a path of the machine a file of it writes - a
    /// folder a test runner's configuration names by one - is read against.
    /// </summary>
    internal CodeGraphTreeRoot Root { get; }

    /// <summary>The commit the tree's HEAD named when it was last listed; <see langword="null"/> where it named none.</summary>
    public string? Head { get; }

    /// <summary>Every file the view keeps, by its path, with its entry.</summary>
    public IReadOnlyDictionary<string, CodeGraphFileEntry> Files { get; }

    /// <summary>
    /// Which of <see cref="Files"/> each resolver binds (<see cref="CodeGraphLinkedFiles"/>), as the tree the view is of holds
    /// it, so no question of a resolver looks at every file; null for a view made of no tree of the service's.
    /// </summary>
    internal Func<CodeGraphLinkedFiles>? LinkedFiles { get; init; }

    /// <summary>The view's lookups on the disk (<see cref="GraphLookupsFile"/>), which it is answered from; null where it has none, and they are made in this process.</summary>
    internal GraphLookupsKept? Kept { get; init; }

    /// <summary>Told why its lookups on the disk do not read, once a part of it is met that does not.</summary>
    internal Action<GraphLookupsKept, string> KeptUnread { get; init; } = (_, _) => { };

    /// <summary>Its nodes, each with its handle in the view, and its edges.</summary>
    public CodeGraphSymbolsFile Symbols => _symbols.Value;

    /// <summary>
    /// The extract of the file at <paramref name="path"/> as the view holds it - every node with its lines and digest; null
    /// where it keeps none. Each file the check named was read before the check returned, and is answered as it was; any
    /// other the process does not hold is read from the graph when asked, and is null where a sync since took it out, or
    /// where it does not read - taken out, and said, or said with why it could not be taken out and marked for the graph's
    /// next sync to make again where the mark could be written: what such a file holds is untold to the answer
    /// (<see cref="CodebaseGraphQueries.Unheld"/>), never nothing. A take-out's move waits while another program holds the
    /// file, until the asking call's stop ends it (<see cref="AskedBy"/>), else the stop the view was made under.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    public FileExtract? Extract(string path) => Extract(path, _stored);

    /// <summary>Ends the taker's use of the view, once however often it is disposed: what it holds of the graph is let go once no other holds it (<see cref="Hold"/>).</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            LetGo();
        }
    }

    /// <summary>
    /// One more hold of the view's read, for what goes on reading it after its taker may have ended - a side-task's context
    /// pack, whose later pages are laid from the view its message was packed from though a sync's took its place since -
    /// until the answer is disposed; null where every hold was let go already.
    /// </summary>
    internal IDisposable? Hold()
    {
        for (var holds = Volatile.Read(ref _holds); holds > 0;)
        {
            var was = Interlocked.CompareExchange(ref _holds, holds + 1, holds);

            if (was == holds)
            {
                return new Held(this);
            }

            holds = was;
        }

        return null;
    }

    private void LetGo()
    {
        if (Interlocked.Decrement(ref _holds) == 0)
        {
            _reading?.Dispose();
        }
    }

    /// <summary>One hold of a view's read (<see cref="Hold"/>), let go once however often it is disposed.</summary>
    private sealed class Held(CodebaseGraphRead read) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                read.LetGo();
            }
        }
    }

    /// <summary>
    /// The extract of the file at <paramref name="path"/> as <see cref="Extract(string)"/> finds it - the one place its order
    /// is kept: none where the view keeps none, else the process's own (its link's, then the check's), else the one the
    /// graph's records hold, read by <paramref name="stored"/>: a check of the files an answer names reads it so, to refuse
    /// one there that does not read rather than say it.
    /// </summary>
    internal FileExtract? Extract(string path, Func<string, CodeGraphFileEntry, FileExtract?> stored)
        => !Files.TryGetValue(path, out var entry) || entry.Extract is null ? null
            : Linked(path) is { } held ? held
            : _checked.TryGetValue(path, out var read) ? read
            : stored(path, entry);

    /// <summary>The extract of the file at <paramref name="path"/> as the view was linked with it; null where it was linked with none, or it is let go and what the graph keeps of it reads no more, which the graph's own read of it says.</summary>
    private FileExtract? Linked(string path)
    {
        try
        {
            return _files?.GetValueOrDefault(path)?.Extract;
        }
        catch (CodeGraphExtractUnreadException)
        {
            return null;
        }
    }
}

/// <summary>One implementation's part of a graph.</summary>
/// <param name="Language">Its name.</param>
/// <param name="Files">How many files it read.</param>
/// <param name="Nodes">How many nodes they hold, their files' own among them.</param>
public sealed record CodebaseGraphLanguage(string Language, int Files, int Nodes);

/// <summary>How many edges of one kind a graph holds.</summary>
/// <param name="Kind">The kind: one of <see cref="CodeEdgeKinds.All"/>.</param>
/// <param name="Count">How many edges of it the graph holds: one or more.</param>
public sealed record CodebaseGraphEdgeKind(string Kind, int Count)
{
    /// <summary>How many of <paramref name="edges"/> are of each kind: each kind one is of, in the order of the kinds' names - one pass over them.</summary>
    public static IReadOnlyList<CodebaseGraphEdgeKind> Of(IEnumerable<CodeEdge> edges)
        => [.. edges.CountBy(edge => edge.Kind, StringComparer.Ordinal).OrderBy(kind => kind.Key, StringComparer.Ordinal).Select(kind => new CodebaseGraphEdgeKind(kind.Key, kind.Value))];

    /// <summary>What is wrong with <paramref name="kinds"/> as a record of a graph's edges; <see langword="null"/> where nothing is.</summary>
    public static string? Problem(IReadOnlyList<CodebaseGraphEdgeKind> kinds)
        => kinds.Any(kind => string.IsNullOrWhiteSpace(kind.Kind)) ? "it counts edges of no kind"
            : kinds.Any(kind => kind.Count < 1) ? "it counts a kind of edge it holds none of"
            : kinds.DistinctBy(kind => kind.Kind, StringComparer.Ordinal).Count() != kinds.Count ? "it counts a kind of edge twice"
            : null;
}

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
/// <param name="resolvers">Each language's resolver, which binds its files by its toolchain.</param>
/// <param name="toolchains">What holds that toolchain where a tree holds agents' work.</param>
public sealed class CodebaseGraphService(
    IGitClient gitClient,
    IFileSystem fileSystem,
    OrchestrationStore store,
    CodeGraphExtractors extractors,
    IHostPlatform platform,
    IToolIdentityProvider identity,
    IHarnessOutput output,
    TimeProvider time,
    CodeGraphResolvers resolvers,
    GraphToolchains toolchains) : ICodebaseGraphService
{
    /// <summary>The view a sync of the main checkout is.</summary>
    public const string BaseView = "base";

    /// <summary>
    /// The share of the machine's processors a sync works on: one of every this many, so a build beside it is not starved
    /// (<see cref="ReadTogether"/>).
    /// </summary>
    public const int ReadShare = 2;

    /// <summary>How many files a sync reads, parses or binds at once: one of every <see cref="ReadShare"/> of the machine's processors, rounded up, so one at the least.</summary>
    public static int ReadTogether { get; } = TogetherOf(Environment.ProcessorCount);

    /// <summary>One of every <see cref="ReadShare"/> of <paramref name="processors"/>, rounded up.</summary>
    internal static int TogetherOf(int processors) => (processors + ReadShare - 1) / ReadShare;

    /// <summary>
    /// What no graph lists, and so never serves - the credential slots, the tool's own state, and the workflows' own files
    /// (<see cref="HarnessLayout.WorkflowsDirectoryRelative"/>): their prompts and agents are the text every step is
    /// given, so a pack seeded from a step's task would find them first and the repository's map would be theirs - as
    /// patterns relative to a tree's root: the one list a sync leaves out and a read of the graph by hand refuses.
    /// </summary>
    /// <param name="worktreesRoot">The configured worktrees root, which the tool's state paths name.</param>
    public static IReadOnlyList<string> NeverListed(string worktreesRoot) => [.. HarnessLayout.SecretSlots, .. HarnessLayout.StatePaths(worktreesRoot), HarnessLayout.WorkflowsDirectoryRelative];

    /// <summary>
    /// The places the graph tool over <paramref name="tree"/> reads and writes, decided as every place an agent's tool reaches
    /// is (<see cref="Agents.Runtime.DecidedPlaces"/>): held to the tree alone, asked of <paramref name="policy"/> where an agent
    /// asks, and never what no graph lists (<see cref="NeverListed"/>), by the path it is asked by and by the place an open file
    /// stands at alike - which a text search passes over with no word of it, for the policy may let the agent read it by another tool.
    /// </summary>
    /// <param name="fileSystem">Resolves the links, and says how the tree compares names.</param>
    /// <param name="platform">The platform, whose spellings are refused.</param>
    /// <param name="tree">The tree the view is of, absolute.</param>
    /// <param name="worktreesRoot">The worktrees root, as the configuration says it.</param>
    /// <param name="policy">The policy of the agent the tool serves; null where it serves a person's own view.</param>
    public static Agents.Runtime.DecidedPlaces PlacesOf(IFileSystem fileSystem, IHostPlatform platform, string tree, string worktreesRoot, Agents.Runtime.PlacePolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(platform);

        var never = NeverListed(worktreesRoot);
        string[] roots = [tree, fileSystem.ResolveLinks(tree)];

        Agents.Policy.AgentPolicyAnswer Listed(string place)
            => roots.Where(root => PathContainment.IsInsideOrSame(root, place, platform.PathComparison))
                .Any(root => PathPatterns.Matches(never, PathContainment.Forward(Path.GetRelativePath(root, place)), platform.PathComparison))
                    ? new Agents.Policy.AgentPolicyAnswer.Denied("graph", Agents.Policy.AgentPolicySource.Builtin, $"'{place}' is a place no graph lists: a credential slot or the tool's own state")
                    : Agents.Policy.AgentPolicyAnswer.Allow;

        Func<string, Agents.Policy.AgentPolicyAnswer> And(Func<string, Agents.Policy.AgentPolicyAnswer>? asked)
            => place => asked?.Invoke(place) is { } answer && answer.Refusal() is not null ? answer : Listed(place);

        return new(Agents.Runtime.ConfinedPaths.Within(fileSystem, platform, tree), new Agents.Runtime.PlacePolicy(And(policy?.Read), And(policy?.Write))) { PassedOver = place => Listed(place).Refusal() is not null };
    }

    /// <summary>What is said of a sync of <paramref name="run"/>'s graph that memory ran out in, beside the end it gives the command (<see cref="KnownCauses.OutOfMemory(Exception)"/>).</summary>
    /// <param name="run">The run.</param>
    internal static string MemoryRanOut(OrchestratorLayout run)
        => $"a sync of the codebase graph of run '{run.Name}' ended as the harness ran out of memory: no file is said to have failed for it, the graph's records stand as they were last written, and the next sync goes on from them.";

    /// <summary>What a sync a read asks of a view whose base is gone is said to be for.</summary>
    internal const string MadeByItsRead = "the read of a view whose base is gone";

    /// <summary>
    /// What <paramref name="work"/> answers of <paramref name="request"/>'s tree, its toolchain held as its tree is
    /// (<see cref="GraphToolchain"/>): inside the isolation where it holds agents' work, as a person's own build of it runs where not.
    /// </summary>
    private Task<T> HoldingAsync<T>(CodebaseGraphSync request, Func<Task<T>> work, CancellationToken cancellationToken)
        => HeldAsync(request.Run, request.Agent ?? BaseView, request.Tree, request.AgentsWork, work, cancellationToken);

    /// <summary>What <paramref name="work"/> answers of the view <paramref name="view"/> of <paramref name="tree"/>, a read's, its toolchain held as a sync's is, by the sync that holds it already where it is one's.</summary>
    private Task<T> HoldingAsync<T>(OrchestratorLayout run, string view, string tree, GraphAgentsWork? agentsWork, Func<Task<T>> work, CancellationToken cancellationToken)
        => GraphToolchain.IsDecided ? work() : HeldAsync(run, view, tree, agentsWork, work, cancellationToken);

    private async Task<T> HeldAsync<T>(OrchestratorLayout run, string view, string tree, GraphAgentsWork? agentsWork, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        var held = await toolchains.OfAsync(
            agentsWork,
            run,
            tree,
            run.GraphResolvedDirectory(view),
            [.. _resolvers.All.SelectMany(resolver => resolver.ChildrenWrite.Select(folder => Path.Combine(ResolvedPlace(run, view, resolver), folder)))],
            cancellationToken).ConfigureAwait(false);

        using (GraphToolchain.Enter(held))
        {
            return await work().ConfigureAwait(false);
        }
    }

    /// <summary>What this process holds of each graph, by its directory.</summary>
    private readonly ConcurrentDictionary<string, Graph> _graphs = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public Task<CodebaseGraphSynced> SyncAsync(CodebaseGraphSync request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var graph = GraphOf(request.Run);
        return graph.RunningAsync(() => HoldingAsync(request, () => SyncHeldAsync(graph, request, cancellationToken), cancellationToken), this, request.Run, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<CodebaseGraphSynced?> SyncPathsAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(paths);

        var graph = GraphOf(request.Run);

        return graph.RunningAsync(
            () => HoldingAsync<CodebaseGraphSynced?>(request, async () =>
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
                        // A record that does not read, of a tree this process holds none of, is said with why: only a whole
                        // sync builds it again.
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
                    await RebaseViewsAsync(graph, request.Run, before, after, made.Moved, request.Why, cancellationToken).ConfigureAwait(false);
                }

                return made.Synced;
            }, cancellationToken),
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
            () => HoldingAsync(request, async () =>
            {
                var gate = graph.GateOf(request.Agent);
                CheckFound found;
                CodeGraphManifest? before;

                // A tree this process holds neither a link nor the lookups of - none yet, one held as its records say,
                // or one a sync that failed left it holding nothing of - is synced first, and looked at again under its
                // gate, so the check answers from its own link: a view restored from its record is never answered from the
                // base's.
                for (; ; )
                {
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

                    try
                    {
                        var sync = new Sync(this, graph, request, cancellationToken);

                        if (sync.Readable() is { } held && await StandingAsync(graph, request, held, cancellationToken).ConfigureAwait(false) is { } current)
                        {
                            before = request.Agent is null ? current.Manifest : null;
                            found = await sync.CheckAsync(current, paths).ConfigureAwait(false);
                            break;
                        }
                    }
                    finally
                    {
                        gate.Release();
                    }

                    _ = await SyncHeldAsync(graph, request, cancellationToken).ConfigureAwait(false);
                }

                // A file named whose extract is untold is refused once the gate is let go: the take-out of one there that does
                // not read waits while another program holds its file, each wait told, and no request of the view waits
                // behind it meanwhile. The check gave no answer then, and holds nothing of the graph.
                var answer = found.AnswerOr(untold => UntoldRefusal(request.Run, request.Agent ?? BaseView, untold, cancellationToken));

                try
                {
                    if (before is not null && found.Tree.Manifest is { } after && before.Digest != after.Digest)
                    {
                        await RebaseViewsAsync(graph, request.Run, before, after, found.Tree.Moved, request.Why, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch
                {
                    // No answer is given: what it holds of the graph is let go.
                    answer.Read.Dispose();
                    throw;
                }

                return answer;
            }, cancellationToken),
            this,
            request.Run,
            cancellationToken);
    }

    /// <summary>
    /// <paramref name="tree"/> as a check answers from it: with its link, or its lookups while the files they are read from stand. Where one is gone - the base's lookups were written again since, by this
    /// process or another, and those before them swept - the base is held with those on the disk now, and a view with what it holds otherwise laid over those; null where that cannot be, or it had neither: it is
    /// synced first.
    /// </summary>
    private async Task<Tree?> StandingAsync(Graph graph, CodebaseGraphSync request, Tree tree, CancellationToken cancellationToken)
    {
        if (tree.Linked is not null)
        {
            return tree;
        }

        if (tree.Lookups is not { Unread: false } lookups)
        {
            return null;
        }

        if (Stand(request.Run, lookups))
        {
            return tree;
        }

        if (request.Agent is not { } agent)
        {
            return Followed(request.Run, tree, request.Shape.KeyNaming) is { } followed ? graph.Replace(tree, followed) : null;
        }

        if (tree.View is not { } view || graph.Base?.Manifest is not { } manifest || manifest.Digest != tree.Base
            || await OverBaseAsync(request.Run, agent, view, tree.Entries, manifest, request.AgentsWork, cancellationToken).ConfigureAwait(false) is not { } over)
        {
            return null;
        }

        return graph.Views[agent] = tree with { Files = over.Files, Lookups = over.Lookups, Generated = over.Generated ?? tree.Generated };
    }

    /// <summary>Whether each file <paramref name="lookups"/> are read from is still there: none is once a record of the same graph, or of another, named others and a sweep came.</summary>
    private bool Stand(OrchestratorLayout run, GraphLookupsKept lookups)
        => lookups.Layers.All(layer => layer.Name is not { } name || _fileSystem.IsFileOrUnlooked(Path.Combine(run.GraphLookupsDirectory, name)));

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
                    // What this process holds of the view goes first, so no sync follows a telling of a place its resolver has
                    // dropped, even where the rest of the drop fails. What each resolver holds of the view's place goes with its
                    // records there, and the view's own record last: it alone names the view as one to drop, so a drop that
                    // stops or fails before it is asked again.
                    graph.Views.TryRemove(agent, out _);
                    graph.Standings.TryRemove(agent, out _);
                    graph.Asked.TryRemove(agent, out _);
                    graph.Moved.TryRemove(agent, out _);

                    foreach (var resolver in _resolvers.All)
                    {
                        resolver.Dropped(ResolvedPlace(run, agent, resolver));
                    }

                    toolchains.Drop(run.GraphResolvedDirectory(agent));

                    // Each resolver's place of the view is held for the delete, in the resolvers' order, as a bind of it holds it:
                    // another process's bind of one is waited for, so none writes a place as it is taken out, nor leaves part of
                    // one behind it; a bind that waited for the delete finds what its judgement read gone, and binds anew.
                    var places = new List<IDisposable>();

                    try
                    {
                        foreach (var resolver in _resolvers.All)
                        {
                            places.Add(await _store.HoldGraphResolvedAsync(ResolvedPlace(run, agent, resolver), cancellationToken).ConfigureAwait(false));
                        }

                        if (_fileSystem.StandsAtNameOrUnlooked(run.GraphResolvedDirectory(agent)))
                        {
                            _fileSystem.DeleteDirectory(run.GraphResolvedDirectory(agent));
                        }
                    }
                    finally
                    {
                        foreach (var place in places)
                        {
                            place.Dispose();
                        }
                    }

                    _store.DeleteGraphView(run, agent);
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
    public Task<CodebaseGraphRead?> ReadOnlyAsync(OrchestratorLayout run, string? agent, GraphAgentsWork? agentsWork, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        return ReadOnlyHeldAsync(run, agent, agentsWork, cancellationToken);
    }

    /// <summary>
    /// The run's graph as <paramref name="graph"/>'s read only reads it (<see cref="ICodebaseGraphService.ReadOnlyAsync"/>), or
    /// none - with why where it is there and its records do not read (<see cref="HarnessException.Unreadable"/>: a base's
    /// manifest or a view's record that does not read, a view that stands on a base the graph no longer keeps): the one
    /// reading of a read only that takes such a graph for none, beside the store's readers of a record that does not read
    /// (<see cref="OrchestrationStore.ReadGraphManifestOrNull"/>, <see cref="OrchestrationStore.ReadGraphViewOrNull"/>), its
    /// taker saying what holds by that why. Every other failure - a lock of the graph's journal another user on this machine
    /// holds, which refuses with the same exit code; a record the disk would not give - is raised as it came, for its taker
    /// to say in its own words.
    /// </summary>
    /// <param name="graph">The graph service.</param>
    /// <param name="run">The run whose graph it is.</param>
    /// <param name="agent">The agent whose view to read; <see langword="null"/> for the base.</param>
    /// <param name="agentsWork">What says the tree may hold agents' work.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The read, which its taker disposes; or none, and why where its records do not read (null where the run has no graph, or the view was not made yet).</returns>
    internal static async Task<(CodebaseGraphRead? Read, HarnessException? Unread)> ReadOnlyOrUnreadAsync(ICodebaseGraphService graph, OrchestratorLayout run, string? agent, GraphAgentsWork? agentsWork, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);

        try
        {
            return (await graph.ReadOnlyAsync(run, agent, agentsWork, cancellationToken).ConfigureAwait(false), null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Unreadable)
        {
            return (null, ex);
        }
    }

    /// <inheritdoc cref="ReadOnlyAsync"/>
    private async Task<CodebaseGraphRead?> ReadOnlyHeldAsync(OrchestratorLayout run, string? agent, GraphAgentsWork? agentsWork, CancellationToken cancellationToken)
    {
        // A run whose graph has no directory has nothing to read, and nothing is made for it.
        if (!_fileSystem.IsDirectoryOrUnlooked(run.GraphDirectory))
        {
            return null;
        }

        // The graph is held as a sync under way holds it from before the records are read (Graph.Reading), and the answer
        // takes its own hold as it is made (ReadOf), which it keeps until its taker lets it go: no sweep - this process's
        // or another's - takes out an extract its records name while it reads them as they are asked, and a hold whose
        // process ended without letting go is taken out as such a sync's is.
        using var reading = GraphOf(run).Reading(this, run, cancellationToken);
        return await ReadOnlyOfAsync(run, agent, agentsWork, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The read only's answer from the records as they stand (<see cref="ReadOnlyHeldAsync"/>): over the base this process holds linked
    /// as they say it, that very link and its files; over a base whose lookups read, those, each extract read as it is asked; a
    /// view, and a base linked again (<see cref="LinkedTreeAsync"/>), read every extract once.
    /// </summary>
    private async Task<CodebaseGraphRead?> ReadOnlyOfAsync(OrchestratorLayout run, string? agent, GraphAgentsWork? agentsWork, CancellationToken cancellationToken, bool madeAgain = false)
    {
        // A record that is there and does not read is said with why, never taken for none.
        if (ManifestOrNull(run, out var unread) is not { } manifest)
        {
            return unread is null ? null : throw unread;
        }

        if (agent is null)
        {
            // The base this process holds linked, where it is this manifest's (Tree.Of) and its lookups are the ones on disk
            // (OrchestrationStore.GraphLookupsStand), so no other process linked it since - is the
            // very graph a read of the disk would give: it is answered from, never a second copy of each extract read beside
            // it. Else, where the lookups on disk are this manifest's and this build's linker's, they are read; else the graph is
            // linked again in memory.
            var held = Tree.Of(manifest.Tree, manifest, GraphOf(run).Base);
            var baseTree = held.Stands && _store.GraphLookupsStand(run, held.Lookups!.Record) ? held
                : LookupsOrNull(run, manifest.Digest, manifest.Tree, manifest.KeyNaming) is { } lookups
                ? Tree.Of(manifest.Tree, manifest) with { Lookups = lookups }
                : await LinkedTreeAsync(run, BaseView, manifest.Tree, manifest.Files, manifest.Digest, agentsWork, cancellationToken, keyNaming: manifest.KeyNaming, manifest: manifest).ConfigureAwait(false);

            return ReadOf(run, baseTree, EmptyExtracts, manifest.Languages, manifest.Claims, agentsWork, cancellationToken);
        }

        if (ViewOrNull(run, agent, out var refused) is not { } record)
        {
            return refused is null ? null : throw refused;
        }

        // The manifest and the view's record are one reading: where a sync of the base came between the two reads, both are read
        // again where no process writes either, for a manifest is written with the views it moves in one section
        // (OrchestrationStore.ReadGraphViewOnItsBase). A view that then stands on another base was left so - its process ended
        // between the two, or its record could not be written - and is made again by its read where this process synced it.
        if (record.Base != manifest.Digest)
        {
            var (now, then, wrong) = _store.ReadGraphViewOnItsBase(run, agent, cancellationToken);

            if (now is null || then is null)
            {
                return wrong is null ? null : throw wrong;
            }

            if (then.Base != now.Digest)
            {
                if (GraphOf(run).Asked.TryGetValue(agent, out var asked) && asked.Tree == then.Tree && !madeAgain)
                {
                    _ = await SyncAsync(asked with { Rebuild = false, Why = MadeByItsRead }, cancellationToken).ConfigureAwait(false);
                    return await ReadOnlyOfAsync(run, agent, agentsWork, cancellationToken, madeAgain: true).ConfigureAwait(false);
                }

                throw new HarnessException(
                    HarnessExit.Refused,
                    $"the codebase graph's view '{agent}' of run '{run.Name}' stands on a base the graph no longer keeps; its next whole sync makes it again against the base as it stands")
                {
                    Unreadable = true,
                    OffItsBase = true,
                };
            }

            (manifest, record) = (now, then);
        }

        // A view is the overlay of its worktree over the base it stands on: what it holds otherwise is linked from the base's lookups, else all of it, in memory.
        var files = record.Whole(manifest.Files);
        var viewTree = await OverBaseAsync(run, agent, record, files, manifest, agentsWork, cancellationToken).ConfigureAwait(false)
            ?? await LinkedTreeAsync(run, agent, record.Tree, files, record.Base, agentsWork, cancellationToken, keyNaming: manifest.KeyNaming, record: record).ConfigureAwait(false);

        return ReadOf(run, viewTree, EmptyExtracts, manifest.Languages, manifest.Claims, agentsWork, cancellationToken);
    }

    /// <summary>
    /// The view <paramref name="view"/> of <paramref name="files"/>, as its <paramref name="record"/> says it, by the lookups of the base of <paramref name="manifest"/> it stands on
    /// with what it holds otherwise over them, in this process alone - or of the base this process holds, where that manifest's are not written yet; null where there are none that read, or an extract it is linked from does not.
    /// </summary>
    private async Task<Tree?> OverBaseAsync(OrchestratorLayout run, string view, CodeGraphView record, IReadOnlyDictionary<string, CodeGraphFileEntry> files, CodeGraphManifest manifest, GraphAgentsWork? agentsWork, CancellationToken cancellationToken)
    {
        // Between a manifest and its lookups the base has none that read: the view is linked from the base this process holds still, by what they
        // hold otherwise alone, never the tree whole.
        var held = GraphOf(run).Base;

        if ((Followed(run, Tree.Of(manifest.Tree, manifest, held), manifest.KeyNaming) ?? Followed(run, held, manifest.KeyNaming)) is not { Linked: null } from)
        {
            return null;
        }

        var linked = new ChangedMap<CodeGraphFile>(from.Files!, ReferenceEqualityComparer.Instance);
        var otherwise = Sync.Differing(from.Entries, files);

        foreach (var path in otherwise)
        {
            if (files.TryGetValue(path, out var entry))
            {
                linked[path] = Linked(path, entry, GraphOf(run).Extracts);
            }
            else
            {
                linked.Remove(path);
            }
        }

        try
        {
            // The base's projects are linked with what they were told to run: told again, from the files that tell of generators, only where a file the view holds otherwise may say it.
            var tells = otherwise.SelectMany(path => new[] { from.Files!.GetValueOrDefault(path), linked.GetValueOrDefault(path) }).OfType<CodeGraphFile>()
                .Any(TellsOfGenerators);
            var generated = tells
                ? await HoldingAsync(run, view, record.Tree, agentsWork, () => GeneratingAsync(linked, files, told: null, changed: [], unbound: NoneUnbound, record.Tree, run, view, cancellationToken, beneath: from.Lookups), cancellationToken).ConfigureAwait(false)
                : null;

            return MovingFrom(run, from, linked, path => linked.GetValueOrDefault(path), linked.Changed, RootOf(record.Tree), manifest.KeyNaming, cancellationToken) is { } moving
                ? LayeredOrNull(run, new Tree(view, record.Tree, files, null, linked.ToImmutable(), null, record.Base) { View = record, Generated = generated }, moving with { Moved = [.. moving.Moved.Union(otherwise, StringComparer.Ordinal)] })
                : null;
        }
        catch (CodeGraphExtractUnreadException)
        {
            return null;
        }
    }

    /// <summary>
    /// The view <paramref name="view"/> of <paramref name="files"/>, linked in memory from the extracts on disk, nothing written
    /// but an extract that does not read taken out, and said - or said with why it could not be, and marked for the graph's
    /// next sync to make again where the mark could be written (<see cref="ReadExtract"/>), each project with the generators its
    /// build runs that no table names as they stand now, told whole (<see cref="GeneratingAsync"/>). The keys are joined under <paramref name="keyNaming"/>, the base
    /// manifest's where it named one. A read only's: a sync links through its own link (<see cref="Sync"/>), which makes such an
    /// extract again. The base, given its <paramref name="manifest"/>, is held from it the one way a base is
    /// (<see cref="Tree.Of"/>); a view is its <paramref name="record"/>'s. <paramref name="cancellationToken"/> ends a take-out's wait.
    /// </summary>
    private async Task<Tree> LinkedTreeAsync(OrchestratorLayout run, string view, string treePath, IReadOnlyDictionary<string, CodeGraphFileEntry> files, string @base, GraphAgentsWork? agentsWork, CancellationToken cancellationToken, IReadOnlyList<string>? keyNaming = null, CodeGraphManifest? manifest = null, CodeGraphView? record = null)
    {
        var linked = new ChangedMap<CodeGraphFile>(NoFiles, ReferenceEqualityComparer.Instance);

        foreach (var (path, entry) in files)
        {
            linked[path] = new CodeGraphFile(path, entry.Language, entry is { Extract: { } name, State: not CodeFileStates.Generated } ? ReadExtract(run, name, path, cancellationToken)?.Extract : null);
        }

        var generated = await HoldingAsync(run, view, treePath, agentsWork, () => GeneratingAsync(linked, files, told: null, changed: [], unbound: NoneUnbound, treePath, run, view, cancellationToken), cancellationToken).ConfigureAwait(false);
        var link = CodeGraphLinker.Link([.. linked.Values], RootOf(treePath), keyNaming);

        return manifest is not null
            ? Tree.Of(treePath, manifest) with { Files = linked.ToImmutable(), Linked = link, Generated = generated }
            : new Tree(view, treePath, files, null, linked.ToImmutable(), link, @base) { View = record, Generated = generated };
    }

    private static readonly IReadOnlyDictionary<string, FileExtract> EmptyExtracts = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

    /// <summary>No file linked: what a link that follows none starts from.</summary>
    private static readonly ImmutableSortedDictionary<string, CodeGraphFile> NoFiles = ImmutableSortedDictionary.Create<string, CodeGraphFile>(StringComparer.Ordinal);

    /// <summary>
    /// Where the tree at <paramref name="tree"/> stands, as a link of it is told (<see cref="CodeGraphTreeRoot"/>): how paths
    /// compare there asked of the file system where a link reads a path of the machine, once.
    /// </summary>
    private CodeGraphTreeRoot RootOf(string tree) => CodeGraphTreeRoot.Of(_fileSystem, tree);

    /// <summary>The file <paramref name="path"/> as the linker is given it: a generated file under <c>generated: exclude</c> is listed and its extract kept, its declarations left out of the link.</summary>
    /// <param name="path">Its path.</param>
    /// <param name="entry">What the graph keeps of it.</param>
    /// <param name="extracts">The graph's extracts, by the names the entries give them.</param>
    /// <param name="extract">Its extract, where it is at hand: read from the disk where it is asked otherwise.</param>
    /// <param name="make">Makes its extract where it is asked, and keeps it; null where it is at hand or on the disk.</param>
    private static CodeGraphFile Linked(string path, CodeGraphFileEntry entry, CodeGraphKeptExtracts extracts, FileExtract? extract = null, Func<FileExtract>? make = null)
        => entry.Extract is not { } name || entry.State == CodeFileStates.Generated ? new(path, entry.Language, null) : CodeGraphFile.Kept(path, entry.Language, extracts.Of(path, name, extract, make));

    /// <summary>
    /// <paramref name="tree"/> as a link of it, or of a tree like it, follows it: with its link, where this process holds one; else with its lookups, which a change is
    /// linked from (<see cref="LinkPatcher"/>), and its files, each extract read from the disk where it is asked. Null where it has neither, its lookups' files are gone, or
    /// they were not linked under <paramref name="keyNaming"/>: the tree is then linked whole.
    /// </summary>
    private Tree? Followed(OrchestratorLayout run, Tree? tree, IReadOnlyList<string>? keyNaming)
    {
        if (tree is null || tree.Linked is not null)
        {
            return tree;
        }

        var lookups = tree.Lookups is { Unread: false } held && Stand(run, held) ? held
            : tree.Manifest is { } manifest ? LookupsOrNull(run, tree.Base, manifest.Tree, manifest.KeyNaming)
            : null;

        if (lookups is not { Made.Schemes: not null } || !CodebaseGraphShape.SameNaming(lookups.Made.KeyNaming, keyNaming))
        {
            return null;
        }

        return tree with { Lookups = lookups, Files = tree.Files ?? FilesOf(tree.Entries, GraphOf(run).Extracts, lookups.Made.Generators) };
    }

    /// <summary>Each file of <paramref name="entries"/> as the linker was given it, its extract read where it is asked: a project file with the generators it was linked with (<paramref name="generators"/>).</summary>
    private static ImmutableSortedDictionary<string, CodeGraphFile> FilesOf(IReadOnlyDictionary<string, CodeGraphFileEntry> entries, CodeGraphKeptExtracts extracts, IReadOnlyDictionary<string, IReadOnlyList<string>>? generators)
    {
        var files = NoFiles.ToBuilder();

        foreach (var (path, entry) in Work.Each(entries))
        {
            files[path] = Linked(path, entry, extracts) with { Generators = generators?.GetValueOrDefault(path) };
        }

        return files.ToImmutable();
    }

    /// <summary>Told, as a tree is linked by what moved of it alone, each file taken for moved and how many references were found again: what a sync, or a side of a comparison, costs by its change.</summary>
    internal Action<IReadOnlyCollection<string>, int>? LinkedByMoved { get; set; }

    /// <summary>
    /// What <paramref name="files"/>, a tree standing at <paramref name="root"/>, is linked otherwise than <paramref name="from"/>, whose lookups are followed: by the files
    /// <paramref name="changed"/> alone and what they reach, never a link of either tree. Null where only a whole link tells, or is less work
    /// (<see cref="LinkPatcher"/>), and where a part of the lookups does not read, which is said. One of <paramref name="changed"/> that says what it said (<see cref="LinkedAlike"/>) is none of them:
    /// a file bound again since what it names moved is most often bound as it was.
    /// </summary>
    private LinkMoving? MovingFrom(OrchestratorLayout run, Tree from, IEnumerable<KeyValuePair<string, CodeGraphFile>> files, Func<string, CodeGraphFile?> file, IReadOnlyCollection<string> changed, CodeGraphTreeRoot root, IReadOnlyList<string>? keyNaming, CancellationToken cancellationToken)
    {
        var beneath = LinkKeptFile.Open(from.Lookups!);

        try
        {
            string[] asked = [.. changed];
            var alike = SideBySide.Each(asked, path => LinkedAlike(run, from, path, file(path)), cancellationToken);
            string[] moved = [.. asked.Where((_, at) => !alike[at])];

            var patch = LinkPatcher.Make(
                new LinkKeptFile(beneath),
                new LinkPatchTree(from.Files!.Select(PathOf), path => from.Files!.GetValueOrDefault(path), RootOf(from.Lookups!.Made.Tree ?? from.Path)),
                new LinkPatchTree(files.Select(PathOf), file, root),
                moved,
                keyNaming,
                cancellationToken,
                from.Lookups!.Made.References);

            if (patch is null)
            {
                return null;
            }

            LinkedByMoved?.Invoke(moved, patch.Resolved);
            return new(patch, beneath, moved, from);
        }
        catch (InvalidDataException ex)
        {
            LookupsUnread(run, from, from.Lookups!, ex.Message);
            return null;
        }

        static KeyValuePair<string, string?> PathOf(KeyValuePair<string, CodeGraphFile> file) => KeyValuePair.Create(file.Key, file.Value.Language);
    }

    /// <summary>
    /// Whether <paramref name="now"/>, the file at <paramref name="path"/> of a tree made from <paramref name="from"/>, gives a link what the file there gives that one's: read by the same implementation, given the same
    /// generators, its extract word for word the one kept on the disk for it (<see cref="OrchestrationStore.HoldsGraphExtract"/>). So neither is walked twice, whatever language it is of.
    /// </summary>
    private bool LinkedAlike(OrchestratorLayout run, Tree from, string path, CodeGraphFile? now)
        => now?.Extract is { } extract
            && from.Files!.TryGetValue(path, out var was) && was.Language == now.Language && (was.Generators ?? []).SequenceEqual(now.Generators ?? [], StringComparer.Ordinal)
            && from.Entries.TryGetValue(path, out var entry) && entry is { Extract: { } name, Blob: { } blob, Language: { } language } && entry.State != CodeFileStates.Generated
            && _extractors.Find(language) is { } reader
            && _store.HoldsGraphExtract(run.GraphExtractFile(name), new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, language, reader.Version, blob, path, entry.Lines ?? 1, extract) { Settings = entry.Settings });

    /// <summary>The files <paramref name="lookups"/>, those of <paramref name="tree"/>, hold under one of <paramref name="keys"/> (<see cref="ILinkKept.Holding"/>); null where a part of them does not read, which is said.</summary>
    private HashSet<string>? SayingOf(OrchestratorLayout run, Tree tree, GraphLookupsKept lookups, IReadOnlyCollection<uint> keys)
    {
        try
        {
            var kept = new LinkKeptFile(LinkKeptFile.Open(lookups));
            return Work.Each(keys).SelectMany(kept.Holding).ToHashSet(StringComparer.Ordinal);
        }
        catch (InvalidDataException ex)
        {
            LookupsUnread(run, tree, lookups, ex.Message);
            return null;
        }
    }

    /// <summary>What a change moved of the link a tree's lookups are of.</summary>
    /// <param name="Patch">What it moved.</param>
    /// <param name="Beneath">Those lookups.</param>
    /// <param name="Moved">Each file whose entry, or what it is linked with, is otherwise than theirs, those gone among them.</param>
    /// <param name="From">The tree they are of.</param>
    private sealed record LinkMoving(LinkPatch Patch, GraphLookupsFile Beneath, IReadOnlyCollection<string> Moved, Tree From);

    /// <exception cref="HarnessException">
    /// A part of the core could not be loaded (<see cref="CodeGraphExtractors.Unloaded"/>): its languages' files would be read by
    /// none of their implementations, so the graph is neither read nor written, refused naming the part's file and why
    /// (<see cref="HarnessExit.ToolMissing"/>).
    /// </exception>
    private Graph GraphOf(OrchestratorLayout run)
        => _extractors.Unloaded is [var unloaded, ..]
            ? throw new HarnessException(HarnessExit.ToolMissing, PartUnloaded(unloaded))
            : _graphs.GetOrAdd(run.GraphDirectory, _ => new Graph(new CodeGraphKeptExtracts((path, name) => ExtractOrNull(run, name, path, out var _)?.Extract ?? throw new CodeGraphExtractUnreadException(path, name))));

    /// <summary>Why the graph is refused where <paramref name="unloaded"/>, a part of the core, could not be loaded (<see cref="GraphOf"/>).</summary>
    /// <param name="unloaded">The part.</param>
    internal static string PartUnloaded(CorePartUnloaded unloaded)
        => $"The codebase graph cannot be read or synced: the tool's part '{unloaded.File}' could not be loaded: {unloaded.Why}. Nothing of the graph was read or written; install the tool again.";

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
    /// <param name="graph">What this process holds of the run's graph.</param>
    /// <param name="request">The sync.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <returns>The tree as the sync left it.</returns>
    private async Task<Tree> WholeHeldAsync(Graph graph, CodebaseGraphSync request, CancellationToken cancellationToken)
    {
        if (request.Agent is { } agent)
        {
            // A view is made against the base: the run's first is made before the view's gate is taken, so no view's gate
            // is held while the base's sync holds every other view against what it made.
            graph.Asked[agent] = request;
            var baseRequest = request with { Worktree = null, Rebuild = false };

            if (new Sync(this, graph, baseRequest, cancellationToken).Readable() is null)
            {
                _ = await SyncBaseAsync(graph, baseRequest, firstOnly: true, cancellationToken).ConfigureAwait(false);
            }

            var gate = graph.GateOf(agent);
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                if (request.Rebuild)
                {
                    await ForgetResolvedAsync(graph, request.Run, agent, cancellationToken).ConfigureAwait(false);
                }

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

            if (firstOnly && sync.Readable() is { } current)
            {
                return current;
            }

            before = graph.Base?.Manifest ?? ManifestOrNull(request.Run);

            if (request.Rebuild)
            {
                await ForgetResolvedAsync(graph, request.Run, BaseView, cancellationToken).ConfigureAwait(false);

                // What each agent's tree keeps was copied out of the base's, or made over it: none of it is left to be gone by.
                foreach (var agent in _store.GraphViews(request.Run))
                {
                    var gate = graph.GateOf(agent);
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

                    try
                    {
                        await ForgetResolvedAsync(graph, request.Run, agent, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }
            }

            made = await sync.WholeAsync().ConfigureAwait(false);
        }
        finally
        {
            graph.BaseGate.Release();
        }

        if (before is not null && made.Manifest is { } after && before.Digest != after.Digest)
        {
            await RebaseViewsAsync(graph, request.Run, before, after, made.Moved, request.Why, cancellationToken).ConfigureAwait(false);
        }

        return made;
    }

    /// <summary>
    /// Takes out all each resolver keeps of the view <paramref name="view"/>, in memory and on the disk, what its programs keep there among it: what a person who asks for the graph
    /// to be made again has a wrong record go by. The folders its children write stay, empty, as an isolation decided for the tree names them.
    /// Under the view's gate, and each place held as a bind holds it.
    /// </summary>
    private async Task ForgetResolvedAsync(Graph graph, OrchestratorLayout run, string view, CancellationToken cancellationToken)
    {
        if (view != BaseView)
        {
            // No sync follows, in this process, a link whose resolvers no longer hold what it was made of.
            graph.Views.TryRemove(view, out _);
            graph.Standings.TryRemove(view, out _);
            graph.Moved.TryRemove(view, out _);
        }

        foreach (var resolver in _resolvers.All)
        {
            var place = ResolvedPlace(run, view, resolver);
            resolver.Dropped(place);

            using var held = await _store.HoldGraphResolvedAsync(place, cancellationToken).ConfigureAwait(false);
            new ToolFolder(_fileSystem, run.GraphDirectory, place).Keep(resolver.ChildrenWrite.ToHashSet(StringComparer.Ordinal));

            foreach (var written in resolver.ChildrenWrite)
            {
                new ToolFolder(_fileSystem, place, Path.Combine(place, written)).Keep(new HashSet<string>());
            }
        }
    }

    /// <summary>
    /// Moves each view of the run that stands on one of <paramref name="stood"/>, or on another manifest this process holds, onto <paramref name="after"/>,
    /// the manifest being written, inside the section that writes it: its record alone, in no gate - the overlay of the same files over the new base,
    /// no file read - so whoever reads the two finds them of one base whenever it does. A sync of a view under way meanwhile writes its record over
    /// the base on disk (<see cref="OrchestrationStore.WriteGraphView"/>); what this process holds of a view follows under its gate, once the sync
    /// is done (<see cref="RebaseViewsAsync"/>), which tries again, and says, one that could not be moved here.
    /// </summary>
    /// <param name="graph">What this process holds of the run's graph.</param>
    /// <param name="run">The run.</param>
    /// <param name="after">The manifest written.</param>
    /// <param name="stood">The manifests before it, where they are known.</param>
    /// <param name="changed">The manifest the sync followed and the paths it changed of it, where the one written is what it made; null otherwise.</param>
    private void MoveViews(Graph graph, OrchestratorLayout run, CodeGraphManifest after, IReadOnlyList<CodeGraphManifest?> stood, (string From, IReadOnlyCollection<string> Paths)? changed)
    {
        CodeGraphManifest? Known(string digest) => stood.FirstOrDefault(manifest => manifest?.Digest == digest) ?? graph.Bases.GetValueOrDefault(digest) ?? (graph.Base?.Manifest is { } held && held.Digest == digest ? held : null);

        IReadOnlyList<string> agents;

        try
        {
            agents = _store.GraphViews(run);
        }
        catch (Exception ex) when (ex is not UntoldPathException && (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || KnownCauses.OutOfMemory(ex)))
        {
            // The manifest is written: the views are listed again once the sync is done, and said there where they cannot be.
            return;
        }

        foreach (var agent in agents)
        {
            string? from = null;

            try
            {
                var (_, moved, _) = _store.RebaseGraphView(run, agent, view =>
                {
                    if (view.Base == after.Digest || Known(view.Base) is not { } on)
                    {
                        return null;
                    }

                    // What a sync of the view under way stands on, and what it stands on after, are found by it still.
                    (graph.Bases[on.Digest], graph.Bases[after.Digest]) = (on, after);
                    from = view.Writing;
                    return Onto(view, on, after, changed, graph);
                });

                if (moved is not null)
                {
                    // Moved twice before its gate was held, it is still told from the writing this process holds the view by.
                    graph.Moved[agent] = (graph.Moved.TryGetValue(agent, out var earlier) && earlier.View.Writing == from ? earlier.From : from, moved);
                }
            }
            catch (Exception ex) when (ex is not UntoldPathException && (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || KnownCauses.OutOfMemory(ex)))
            {
                // The manifest is written, and its lookups are written next whatever this view meets, memory that ran out too: the view is tried
                // again under its gate, where what it could not be moved for is said, and memory that ran out ends the sync.
            }
        }
    }

    /// <summary>
    /// <paramref name="view"/>, which stands on <paramref name="stood"/>, as it stands on <paramref name="after"/>, and on any base on disk in its place: the overlay of the same
    /// files, by the paths <paramref name="changed"/> names alone where it stood on the manifest they changed.
    /// </summary>
    private static (CodeGraphView View, Func<CodeGraphManifest, CodeGraphView> Rebased) Onto(CodeGraphView view, CodeGraphManifest stood, CodeGraphManifest after, (string From, IReadOnlyCollection<string> Paths)? changed, Graph graph)
    {
        // A view on the manifest the base's sync followed differs from the new base at the paths it changed alone.
        var files = view.Whole(stood.Files);
        var overlay = changed is { } change && change.From == view.Base ? view.OverlayAt(files, after.Files, change.Paths) : CodeGraphView.OverlayOf(files, after.Files);
        return (view.Onto(after.Digest, overlay), onto => view.Over(files, onto, graph.Bases));
    }

    /// <summary>
    /// Holds every view of the run against the base's new manifest, one at a time under its gate: a view's worktree did not
    /// change because the base moved, so its files are what they were, and its overlay is what of them the new base does not
    /// hold - the base's earlier entries among them, their extracts kept. A view made against a base this process no longer
    /// knows is left to its next sync, which lists its worktree; so is every view once a newer sync of the base holds them
    /// all, so none is put back on an older base. A view whose first sync is under way is among them: its gate is waited
    /// for, and its record held against the new base once written. A view that could not be held - its record not read,
    /// not reading or not written, or the views not listed - is said, a line of <c>sync.jsonl</c> and a warning, and left to
    /// its next sync, save where memory ran out, which ends the sync there, the base's new graph standing: the base's sync stands as it went, and nothing it holds is let go but what it held of that view. A view that
    /// stands on the manifest the base's sync followed is held against the new base by the paths that sync changed alone
    /// (<paramref name="moved"/>: that manifest's digest and those paths, null where it followed none;
    /// <see cref="CodeGraphView.OverlayAt"/>): its overlay is what it was but at those paths. Each record is read where it is
    /// written, inside the journal's section (<see cref="OrchestrationStore.RebaseGraphView"/>), so one another process's
    /// sync wrote meanwhile is the one held; and no base a record or a view this process holds stands on is let go.
    /// </summary>
    private async Task RebaseViewsAsync(Graph graph, OrchestratorLayout run, CodeGraphManifest before, CodeGraphManifest after, (string From, IReadOnlyCollection<string> Paths)? moved, string why, CancellationToken cancellationToken)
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
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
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

                // The record is read where it is written, inside the journal's section: one another process's sync wrote since
                // is the one held against the new base, never written over with an older overlay.
                var (record, rebased, unread) = _store.RebaseGraphView(run, agent, view =>
                {
                    if (view.Base == after.Digest || !graph.Bases.TryGetValue(view.Base, out var stood))
                    {
                        return null;
                    }

                    return Onto(view, stood, after, moved, graph);
                });

                // A view with no record that reads stands on no base this rebase keeps: what this process held of it is
                // let go, and its next sync makes it again whole, as its record would have it; one whose record is there
                // and does not read is said, with why.
                if (record is null)
                {
                    graph.Views.TryRemove(agent, out _);

                    if (unread is not null)
                    {
                        Unheld(run, agent, why, unread);
                    }

                    continue;
                }

                // One moved as the manifest was written stands on it already; what this process holds of the view follows it now.
                rebased ??= graph.Moved.TryRemove(agent, out var moving) && moving.View.Writing == record.Writing && graph.Views.TryGetValue(agent, out var stale) && stale.View?.Writing == moving.From ? record : null;

                if (rebased is null)
                {
                    stand.Add(record.Base);
                    continue;
                }

                if (graph.Views.TryGetValue(agent, out var tree))
                {
                    graph.Views[agent] = tree with { Base = rebased.Base, View = rebased };
                }
            }
            catch (Exception ex) when (KnownCauses.OutOfMemory(ex))
            {
                // The machine's failure, never this view's: it ends the sync, the base's own graph standing whole and written
                // before any view was looked at. What this process held of the view is let go, as below; every base stays.
                graph.Views.TryRemove(agent, out _);
                throw;
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex) && ex is not UntoldPathException)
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

        // A manifest no view stands on is kept no longer: neither a record as this rebase found it nor a view this process
        // holds - one held on a base its record no longer names, which another process rebased, or on the base on disk a
        // record was written over here - so the next sync of each finds the base it stands on.
        stand.UnionWith(graph.Views.Values.Select(tree => tree.Base));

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
            _output.Warn("graph", $"the codebase graph's views of run '{run.Name}' that this process does not hold stand as they were ({why}): they could not be listed to be held against the base's new manifest: {ReportText.Sentence(HarnessException.CauseOf(ex))} The base's sync went through; each view's next whole sync makes it again against the base as it stands.");
            return;
        }

        var failed = $"it was not held against the base's new manifest: {HarnessException.CauseOf(ex).TrimEnd('.')}";

        try
        {
            _store.AppendGraphSync(run, new CodeGraphSyncLine(_time.GetUtcNow(), agent, why, 0, 0, 0, 0, 0, 0) { Failed = failed });
        }
        catch (Exception unwritten) when (!KnownCauses.Stop(unwritten) && !KnownCauses.OutOfMemory(unwritten) && unwritten is not UntoldPathException)
        {
            failed = ReportText.Clauses([failed, $"its line of the sync log was not written: {HarnessException.CauseOf(unwritten).TrimEnd('.')}"]);
        }

        _output.Warn("graph", $"the codebase graph's view '{agent}' of run '{run.Name}' stands as it was ({why}): {failed}. The base's sync went through; the view's next whole sync makes it again against the base as it stands.");
    }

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
    private CodeGraphView? ViewOrNull(OrchestratorLayout run, string agent, out HarnessException? unread) => _store.ReadGraphViewOrNull(run, agent, out unread);

    /// <summary>
    /// The run's manifest, where it has one that reads; null where it has none, or one that does not read - which a whole
    /// sync builds again, saying why. One that could not be read at all is no record that does not read, and fails the sync.
    /// </summary>
    private CodeGraphManifest? ManifestOrNull(OrchestratorLayout run) => ManifestOrNull(run, out _);

    /// <inheritdoc cref="ManifestOrNull(OrchestratorLayout)"/>
    /// <param name="run">The run.</param>
    /// <param name="unread">Why it does not read, where it is there and does not; null otherwise.</param>
    private CodeGraphManifest? ManifestOrNull(OrchestratorLayout run, out HarnessException? unread) => _store.ReadGraphManifestOrNull(run, out unread);

    /// <summary>
    /// Removes every extract neither the base's manifest nor a view names - what a crash, an earlier state, a take-out's file
    /// moved aside or a view gone left - and the mark of each such found not to read - inside the journal's section, where no other process has a sync or a read of the run's graph under way: a sync
    /// that has wrote, or took, extracts its record does not name yet, and a read reads the extracts its records name as it
    /// is asked, which are left alone (<see cref="OrchestrationStore.WhileNoOtherGraphSyncs"/>). Answers whether it looked.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="own">This process's syncs and reads under way.</param>
    /// <param name="held">The base's manifest as this process holds it; null where it holds none.</param>
    /// <param name="dropped">
    /// Each extract a record this process wrote stopped naming since the last sweep, with the path it was named at, which
    /// alone are looked at (<see cref="RemoveDroppedHeld"/>); null where every extract is.
    /// </param>
    private bool RemoveUnnamed(OrchestratorLayout run, OrchestrationStore.GraphSyncsUnderWay own, CodeGraphManifest? held, IReadOnlyCollection<(string Path, string Extract)>? dropped)
        => _store.WhileNoOtherGraphSyncs(run, own, () =>
        {
            if (dropped is null)
            {
                RemoveUnnamedHeld(run);
            }
            else
            {
                RemoveDroppedHeld(run, held, dropped);
            }
        });

    /// <summary>
    /// The sweep of <see cref="RemoveUnnamed"/> by change, inside the journal's section: each extract a record this process
    /// wrote stopped naming, or a sync's entries named and wrote over before its record was written (<paramref name="dropped"/>),
    /// removed where neither the base's manifest nor a view's record names it at the path it was named at - the one path its
    /// name is of (<see cref="CodeGraphIds.ExtractName"/>), so no other entry names it - and its mark with it, where a read
    /// left one (<see cref="OrchestrationStore.GraphExtractsUnread"/>), as the whole sweep takes out the mark of each extract
    /// no record names: the marks are listed once, never an extract's. The manifest is the one this process holds where those very writings are the last on disk
    /// (<see cref="OrchestrationStore.GraphManifestStands"/>), else read; what the views name is asked of the index of the
    /// views, by those paths alone, never of every view's record - each view's record the index does not name, which an
    /// earlier release's process wrote, read, taken into it and said (<see cref="OrchestrationStore.GraphViewsNamingListedHeld"/>),
    /// never taken as naming nothing. So a sync by paths sweeps what it changed, never the graph's every extract or every
    /// view's record.
    /// </summary>
    private void RemoveDroppedHeld(OrchestratorLayout run, CodeGraphManifest? held, IReadOnlyCollection<(string Path, string Extract)> dropped)
    {
        // A record that does not read - the manifest, or a view's - names nothing it can be trusted for: it is raised, so
        // nothing is removed rather than something it needs, and the sweep is said to have failed with why, what it was to
        // look at left to the next (Graph.Ended) - never given up in silence. Each view's record taken into the index before
        // one did not read is said all the same: the list is the one the index's reading fills as it goes.
        var manifest = held is not null && _store.GraphManifestStands(run, held) ? held : _store.ReadGraphManifest(run);
        IReadOnlyList<(string Agent, bool Earlier, string? Untaken)> unnamed = [];
        CodeGraphViewsNaming views;

        try
        {
            views = _store.GraphViewsNamingListedHeld(run, out unnamed);
        }
        finally
        {
            SayUnnamed(run, unnamed);
        }

        RemoveLookupsHeld(run, manifest?.Digest);
        var marks = _store.GraphExtractsUnread(run);

        foreach (var (path, extract) in Work.Each(dropped))
        {
            if (manifest?.Files.GetValueOrDefault(path)?.Extract == extract || views.Names(path, extract))
            {
                continue;
            }

            if (_fileSystem.StandsAtNameOrUnlooked(run.GraphExtractFile(extract)))
            {
                _fileSystem.DeleteFile(run.GraphExtractFile(extract));
            }

            // A mark of an extract no record names is of none the graph holds: taken out with it.
            if (marks.ContainsKey(extract))
            {
                _store.ClearGraphExtractUnread(run, extract);
            }
        }
    }

    /// <summary>What a resolver's judgement made whole though its change was told did, as a sync says it (<see cref="ResolvedWhole"/>).</summary>
    internal const string WholeJudged = "judged the tree";

    /// <summary>What a resolver's bind made whole though its change was told did, as a sync says it (<see cref="ResolvedWhole"/>).</summary>
    internal const string WholeBound = "bound the tree";

    /// <summary>What a resolver's telling of the generators made whole though its change was told did, as a sync says it (<see cref="ResolvedWhole"/>).</summary>
    internal const string WholeTold = "told the generators of the tree's projects";

    /// <summary>Why the generators are told whole where the resolver failed this sync (<see cref="CodeGraphBinding.Failed"/>).</summary>
    internal const string WholeToldFailed = "its resolver failed this sync, so what the projects' builds read outside the tree was not read again";

    /// <summary>Why the generators are told whole where the telling the sync follows failed (<see cref="CodeGraphGenerated.Failed"/>).</summary>
    internal const string WholeToldUntold = "its last telling of them failed, so there is none to follow";

    /// <summary>
    /// What is said where the <paramref name="language"/> resolver of <paramref name="run"/>'s view <paramref name="view"/>
    /// failed as it told the generators its projects run (<see cref="CodeGraphResolvers.GeneratingAsync"/>): the one wording.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">The view linked.</param>
    /// <param name="language">The resolver's language.</param>
    /// <param name="failed">What its failure said (<see cref="CodeGraphGenerated.Failed"/>).</param>
    internal static string GeneratorsUntold(OrchestratorLayout run, string view, string language, string failed)
        => $"the codebase graph's view '{view}' of run '{run.Name}': the generators its {language} projects run could not be told: {failed}. Each of those projects is taken to run one no table names, so what one may write is named by nothing, until a link of the tree tells them.";

    /// <summary>
    /// What a sync of <paramref name="run"/>'s view <paramref name="view"/> says of a whole fallback its
    /// <paramref name="language"/> resolver made though the sync told it its change: it <paramref name="what"/> whole, for
    /// <paramref name="why"/> - the one wording, said once in the sync's text and kept among its notes
    /// (<see cref="CodebaseGraphSynced.Notes"/>).
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">The view synced.</param>
    /// <param name="language">The resolver's language.</param>
    /// <param name="what">What it did whole (<see cref="WholeJudged"/>, <see cref="WholeBound"/>, <see cref="WholeTold"/>).</param>
    /// <param name="why">Why.</param>
    internal static string ResolvedWhole(OrchestratorLayout run, string view, string language, string what, string why)
        => $"the codebase graph's view '{view}' of run '{run.Name}': its {language} resolver {what} whole, though the sync told it its change - {why}.";

    /// <summary>
    /// What a sync of <paramref name="run"/>'s view <paramref name="view"/> says of what a resolver's program made from nothing
    /// (<see cref="CodeGraphBinding.Anew"/>): the one wording, said once in the sync's text and kept among its notes.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">The view bound.</param>
    /// <param name="anew">What the resolver told: which program, of what, and why.</param>
    internal static string ResolvedAnew(OrchestratorLayout run, string view, string anew) => $"the codebase graph's view '{view}' of run '{run.Name}': {anew}.";

    /// <summary>
    /// What a sync of <paramref name="run"/>'s view <paramref name="view"/> says of a record kept with a journal that the store
    /// wrote whole though the sync made a line of its change, for the line did not follow the record on disk
    /// (<paramref name="why"/>, the record's follow rule as <see cref="OrchestrationStore.WriteGraphManifest"/>
    /// answers it) - said
    /// once in the sync's text and kept among its notes (<see cref="CodebaseGraphSynced.Notes"/>).
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">The view synced.</param>
    /// <param name="record">What the record is (<see cref="OrchestrationStore.GraphManifestKind"/>).</param>
    /// <param name="why">Why the line did not follow the record on disk.</param>
    internal static string RecordWhole(OrchestratorLayout run, string view, string record, string why)
        => $"the codebase graph's view '{view}' of run '{run.Name}': {record} was written whole, though the sync made a line of its change - {why}.";

    /// <summary>
    /// Says, once each, each view of <paramref name="run"/>'s graph whose record the index of the views did not name, as the
    /// index took it in - the sweep of a sync by paths (<see cref="OrchestrationStore.GraphViewsNamingListedHeld"/>) or a
    /// whole sync's making of the index whole (<see cref="OrchestrationStore.MakeGraphViewsIndexWhole"/>): the one place such
    /// a record is told.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="unnamed">Each agent whose view's record was taken in, with whether an earlier release's process wrote it, and why the index on disk did not take it on, null where it did.</param>
    private void SayUnnamed(OrchestratorLayout run, IEnumerable<(string Agent, bool Earlier, string? Untaken)> unnamed)
    {
        foreach (var (agent, earlier, untaken) in unnamed)
        {
            if (untaken is null)
            {
                _output.Info("graph", ViewUnnamed(run, agent, earlier));
            }
            else
            {
                _output.Warn("graph", ViewUnnamed(run, agent, earlier, untaken));
            }
        }
    }

    /// <summary>
    /// Says what a whole sync's making of the index of the views whole found (<see cref="OrchestrationStore.MakeGraphViewsIndexWhole"/>):
    /// each view's record it took in (<see cref="SayUnnamed"/>); and, where it could not be made whole, so the index was
    /// taken out, that and why, warned (<see cref="OrchestrationStore.ViewsIndexUnkept"/>) - by the sync that took it out,
    /// which went through without it, never left to a sweep, which runs only as the last sync under way ends, where one is
    /// owed and no other process keeps it from looking.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="made">What the making found: each view's record taken in, and why the index was not made whole where it was not.</param>
    private void SayViewsIndexMade(OrchestratorLayout run, (IReadOnlyList<(string Agent, bool Earlier, string? Untaken)> Unnamed, GraphViewsIndexUnkept? Unkept) made)
    {
        SayUnnamed(run, made.Unnamed);

        if (made.Unkept is { } unkept)
        {
            _output.Warn("graph", OrchestrationStore.ViewsIndexUnkept(run, unkept));
        }
    }

    /// <summary>
    /// What is said of <paramref name="agent"/>'s view of <paramref name="run"/>'s graph, whose record the index of the views
    /// did not name, as the index took it in (<see cref="SayUnnamed"/>): read whole and taken in - one an earlier release's
    /// process wrote, which names no writing, written again under one of its own, so it is said once - or, where the index on
    /// disk could not take it on, that and why, the one sentence said of it: never that it was taken into the index.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="agent">The agent whose view it is.</param>
    /// <param name="earlier">Whether an earlier release's process wrote the record, which names no writing; else a writing of this build's that stopped, or failed, before the index took it on did.</param>
    /// <param name="untaken">Why the index on disk did not take it on; null where it did.</param>
    internal static string ViewUnnamed(OrchestratorLayout run, string agent, bool earlier, string? untaken = null)
        => $"the codebase graph's view '{agent}' of run '{run.Name}' holds a record the index of its views does not name - "
            + (earlier
                ? "an earlier release's process wrote it, naming no writing and keeping no index - so it was read whole, written again as it stands under a writing of its own"
                : "its writing stopped, or failed, before the index took it on - so it was read whole")
            + (untaken is null
                ? " and taken into the index, never taken as naming nothing."
                : $", and the index could not take it on: {ReportText.Sentence(untaken)} No sweep takes out an extract the view names for that: the next sync by paths reads it whole again and takes it in.");

    /// <summary>
    /// The sweep of <see cref="RemoveUnnamed"/>, inside the journal's section: every extract neither the manifest nor a view's
    /// record names removed, and its mark with it. A record that does not read is raised, nothing removed.
    /// </summary>
    /// <exception cref="HarnessException">A record does not read (<see cref="HarnessException.Unreadable"/>), or could not be read.</exception>
    private void RemoveUnnamedHeld(OrchestratorLayout run)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(run.GraphExtractsDirectory))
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

        // A record that does not read names nothing it can be trusted for: it is raised, so nothing is removed rather than
        // something it needs, and the sweep is said to have failed with why, left to the next (Graph.Ended).
        var manifest = _store.ReadGraphManifest(run);
        Name(manifest?.Files.Values ?? []);

        foreach (var agent in _store.GraphViews(run))
        {
            Name(_store.ReadGraphView(run, agent)?.Files.Values ?? []);
        }

        foreach (var file in _fileSystem.EnumerateFiles(run.GraphExtractsDirectory, recursive: true).Where(file => !named.Contains(file)).ToList())
        {
            _fileSystem.DeleteFile(file);
        }

        RemoveLookupsHeld(run, manifest?.Digest);

        // A mark of an extract no record names is of none the graph holds: taken out with it.
        _store.ForgetGraphExtractsUnread(run, mark => named.Contains(run.GraphExtractFile(mark)));
    }

    /// <summary>An answer's hold of a run's graph (<see cref="Graph.Reading"/>), let go once however often it is disposed.</summary>
    /// <param name="end">What letting go does.</param>
    private sealed class ReadHold(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }

    /// <summary>What this process holds of one run's graph: the gate of each tree, the trees as their last syncs left them, and the syncs under way.</summary>
    /// <param name="extracts">The extracts the graph keeps on the disk.</param>
    private sealed class Graph(CodeGraphKeptExtracts extracts)
    {
        private readonly AsyncLocal<bool> _readsEvery = new();

        /// <summary>The extracts the graph keeps on the disk: each held from where it is first asked until nothing is under way.</summary>
        public CodeGraphKeptExtracts Extracts => extracts;

        /// <summary>
        /// Whether a link reads the extract of every file, and makes again each that does not read: so once one was met that does not
        /// (<see cref="CodeGraphExtractUnreadException"/>), for nothing says which others do not, until what met it is done again. It is that work's alone: of two begun again side by side,
        /// the first to end leaves the other reading every one.
        /// </summary>
        public bool ReadsEvery => _readsEvery.Value;

        private readonly SemaphoreSlim _starting = new(1, 1);
        private int _running;

        /// <summary>
        /// Whether an extract may have been left that no record names: so at first, after a record was written in place of
        /// one that named an extract it does not, after a sync that did not end, and after a view was dropped.
        /// </summary>
        private int _unswept = 1;

        /// <summary>
        /// Each extract a record this process wrote stopped naming since the last sweep, with the path it was named at: what
        /// a sweep looks at where no whole one is owed (<see cref="_unswept"/>), so a sync by paths sweeps its change alone.
        /// </summary>
        private ConcurrentDictionary<(string Path, string Extract), byte> _dropped = new();

        /// <summary>Whether lookups were written since the last sweep: the files of those before them, which no record names now, are looked for by the next, whichever it is.</summary>
        private int _lookups;

        /// <summary>
        /// Whether a sync began since the last of those under way ended: what a sweep at the last end is owed to - a read
        /// only that ends last with none begun sweeps nothing, so a process that only reads never sweeps.
        /// </summary>
        private int _synced;

        /// <summary>
        /// This process named as one with syncs of the run's graph under way, while a sync or an answer's hold is
        /// (<see cref="OrchestrationStore.BeginGraphSyncs"/>).
        /// </summary>
        private OrchestrationStore.GraphSyncsUnderWay? _syncs;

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

        /// <summary>
        /// <paramref name="read"/>, the base as its records say now, held in place of <paramref name="held"/>, which they no
        /// longer are, where this process still holds that one - else the one a sync of its left since.
        /// </summary>
        public Tree? Replace(Tree held, Tree? read)
        {
            var now = Interlocked.CompareExchange(ref _base, read, held);
            return ReferenceEquals(now, held) ? read : now;
        }

        /// <summary>Each view as its last sync in this process left it, by its agent.</summary>
        public ConcurrentDictionary<string, Tree> Views { get; } = new(StringComparer.Ordinal);

        /// <summary>The last whole sync this process was asked of each view, by its agent: what a read of one whose base is gone asks again.</summary>
        public ConcurrentDictionary<string, CodebaseGraphSync> Asked { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Each view this process moved onto a manifest as it wrote it, by its agent, with the writing it was moved from: what the view as this
        /// process holds it is told by once its gate is held (<see cref="RebaseViewsAsync"/>).
        /// </summary>
        public ConcurrentDictionary<string, (string? From, CodeGraphView View)> Moved { get; } = new(StringComparer.Ordinal);

        /// <summary>Each base manifest a view may stand on, by its digest: what a view is held against the next one from.</summary>
        public ConcurrentDictionary<string, CodeGraphManifest> Bases { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// For each tree, by its view, the size and time of each file a check found moved and its blob not: what the next
        /// check holds it to, so its file is hashed once.
        /// </summary>
        public ConcurrentDictionary<string, ConcurrentDictionary<string, (long Bytes, DateTime? Written, string? Blob)>> Standings { get; } = new(StringComparer.Ordinal);

        public SemaphoreSlim GateOf(string? agent) => agent is null ? BaseGate : ViewGates.GetOrAdd(agent, _ => new SemaphoreSlim(1, 1));

        /// <summary>Says that an extract a record named may be named by none now: the next sweep looks at every extract.</summary>
        public void Unswept() => Volatile.Write(ref _unswept, 1);

        /// <summary>Says that a record no longer names <paramref name="extract"/>, which it named at <paramref name="path"/>: the next sweep looks at it.</summary>
        public void Dropped(string path, string extract) => _dropped.TryAdd((path, extract), 0);

        /// <summary>Says that the graph's lookups are written again: the next sweep takes out the files no record of them names.</summary>
        public void LookupsWritten() => Volatile.Write(ref _lookups, 1);

        /// <summary>
        /// Leaves to the next sweep what one that did not end owed (<paramref name="owed"/>): the whole of it, and each extract
        /// it was to look at; every extract where it is not known what it owed.
        /// </summary>
        private void Swept((bool Whole, ConcurrentDictionary<(string Path, string Extract), byte> Dropped)? owed)
        {
            if (owed is not { } left || left.Whole)
            {
                Unswept();
            }

            LookupsWritten();

            foreach (var (path, extract) in Work.Each(owed?.Dropped.Keys ?? []))
            {
                Dropped(path, extract);
            }
        }

        /// <summary>
        /// Runs <paramref name="work"/> as one sync under way, this process named as one with syncs of the run's graph under
        /// way from the first sync or answer's hold to begin to the last to end (<see cref="OrchestrationStore.BeginGraphSyncs"/>,
        /// <see cref="Reading"/>); the last to end, with none begun since and a sync among them, removes every extract no
        /// record names, where one may have been left and no other process has a sync or a read under way - only those the
        /// records stopped naming where no whole sweep is owed (<see cref="Dropped"/>) - a sweep that
        /// fails, or that another's leave for later, is tried again by the next sync to end; one that fails is said, never
        /// failing the sync that ended.
        /// </summary>
        public async Task<T> RunningAsync<T>(Func<Task<T>> work, CodebaseGraphService service, OrchestratorLayout run, CancellationToken cancellationToken)
        {
            await _starting.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                Begun(service, run);
                Volatile.Write(ref _synced, 1);
            }
            finally
            {
                _starting.Release();
            }

            try
            {
                try
                {
                    return await work().UnwoundAsync().ConfigureAwait(false);
                }
                catch (CodeGraphExtractUnreadException)
                {
                    // Begun again from the records, each extract read, and made again from its file where it does not read.
                    Forgotten();
                    _readsEvery.Value = true;

                    try
                    {
                        return await work().UnwoundAsync().ConfigureAwait(false);
                    }
                    finally
                    {
                        _readsEvery.Value = false;
                    }
                }
            }
            catch (Exception ex)
            {
                // What it read before it stopped is on disk, and no record may name it. A record that failed after
                // another was written may leave the records ahead of what this process holds, so the next sync takes each
                // tree as its records say; a stop never comes between a record and what the process holds of it.
                if (KnownCauses.Stop(ex))
                {
                    Unswept();
                }
                else
                {
                    Forgotten();
                }

                // What the command ends with says that memory ran out, not what was under way: the sync is named here.
                if (KnownCauses.OutOfMemory(ex))
                {
                    service._output.Warn("graph", MemoryRanOut(run));
                }

                throw;
            }
            finally
            {
                Ended(service, run);
            }
        }

        /// <summary>Lets go of every tree this process holds, for the next sync to take each as its records say, and has every extract looked at by the next sweep.</summary>
        private void Forgotten()
        {
            Unswept();
            Volatile.Write(ref _base, null);
            Views.Clear();
        }

        /// <summary>
        /// Lets go of what was read of the graph's extracts and of its lookups: a process that holds the graph between two calls holds where each is, never what it says.
        /// </summary>
        private void LetGo()
        {
            extracts.LetGo();

            foreach (var layer in Views.Values.Append(Base).SelectMany(tree => tree?.Lookups?.Layers ?? []))
            {
                layer.Tables.LetGo();
            }
        }

        /// <summary>
        /// An answer's hold of the graph - a read only's, a check's, the view a sync leaves a tool, each taken at its making
        /// (<see cref="ReadOf"/>), a read only's from before its records are read (<see cref="ReadOnlyHeldAsync"/>) - until its taker
        /// lets it go: one more under way, as a sync is from its start to its end (<see cref="RunningAsync"/>) - this process
        /// named as one with the graph's syncs under way, which every sweep honours, and a name whose process ended without
        /// letting go taken out as a sync's is - so no sweep takes out an extract its records name while it reads them as
        /// asked.
        /// </summary>
        /// <param name="service">The service whose store names this process.</param>
        /// <param name="run">The run whose graph it is.</param>
        /// <param name="cancellationToken">Stops the wait for a sync's start or end in this process.</param>
        public IDisposable Reading(CodebaseGraphService service, OrchestratorLayout run, CancellationToken cancellationToken)
        {
            _starting.Wait(cancellationToken);

            try
            {
                Begun(service, run);
            }
            finally
            {
                _starting.Release();
            }

            return new ReadHold(() => Ended(service, run));
        }

        /// <summary>One more under way, under <see cref="_starting"/>: the first names this process as one with the graph's syncs under way.</summary>
        private void Begun(CodebaseGraphService service, OrchestratorLayout run)
        {
            _syncs ??= service._store.BeginGraphSyncs(run);
            Interlocked.Increment(ref _running);
        }

        /// <summary>
        /// One fewer under way: the last, with none begun since and a sync among them, sweeps out every extract no record
        /// names where one may have been left and no other process has a sync or a read under way, then lets go of this
        /// process's name. The one whose end leaves none under way always looks, once a start or another end under way is
        /// through: one that gave up where another held the section - an end that found one still under way a moment
        /// before - would leave the process named with nothing under way, so its name lives exactly as long as its holders.
        /// </summary>
        private void Ended(CodebaseGraphService service, OrchestratorLayout run)
        {
            if (Interlocked.Decrement(ref _running) != 0)
            {
                return;
            }

            _starting.Wait();

            try
            {
                if (Volatile.Read(ref _running) == 0 && _syncs is { } syncs)
                {
                    (bool Whole, ConcurrentDictionary<(string Path, string Extract), byte> Dropped)? unswept = null;

                    try
                    {
                        if (Interlocked.Exchange(ref _synced, 0) == 1 && (Interlocked.Exchange(ref _unswept, 0), Interlocked.Exchange(ref _lookups, 0)) is var (whole, lookups) && (whole == 1 || lookups == 1 || !_dropped.IsEmpty))
                        {
                            unswept = (whole == 1, Interlocked.Exchange(ref _dropped, new()));

                            if (!service.RemoveUnnamed(run, syncs, Base?.Manifest, unswept.Value.Whole ? null : [.. Work.Each(unswept.Value.Dropped.Keys)]))
                            {
                                Swept(unswept.Value);
                            }
                        }
                    }
                    catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailureOrUntoldPlace(ex))
                    {
                        Swept(unswept);
                        service._output.Warn("graph", $"the codebase graph of '{run.Name}' keeps extracts no record names, which were not removed: {ReportText.Sentence(HarnessException.CauseOf(ex))} The next sync tries again.");
                    }
                    finally
                    {
                        LetGo();
                        _syncs = null;

                        // The name's lock is let go whether or not its file is taken out: a name whose lock no one holds is
                        // taken out by the next sweep, so one left is said as what it is, never as extracts left.
                        try
                        {
                            syncs.Dispose();
                        }
                        catch (Exception gone) when (KnownCauses.Answerable(gone) || KnownCauses.FileFailureOrUntoldPlace(gone))
                        {
                            service._output.Warn("graph", $"the codebase graph of '{run.Name}' still names this process among its syncs under way by '{syncs.File}', which could not be taken out: {ReportText.Sentence(gone.Message)} Its lock was let go, so the next sweep takes it out.");
                        }
                    }
                }
            }
            finally
            {
                _starting.Release();
            }
        }
    }

    /// <summary>One tree's graph as a sync left it: its every file, the linker's files and link where it was linked in this process, and its record.</summary>
    /// <param name="Name">Its view: <c>base</c>, or the agent's name.</param>
    /// <param name="Path">The tree, absolute.</param>
    /// <param name="Entries">
    /// Every file it keeps: for the base, the manifest's own map (<see cref="CodeGraphManifest.Sorted"/>), which a sync by
    /// paths changes at the paths it took alone (<see cref="EntryMap"/>).
    /// </param>
    /// <param name="Here">
    /// The paths whose entry was read in this tree: the ones whose size and time a check holds a file to (<see cref="IsHere"/>);
    /// null where that is every entry, as it is of the base - no set of every path made for it.
    /// </param>
    /// <param name="Files">
    /// The linker's files, each with its extract, in ordinal order of their paths: the very files <paramref name="Linked"/> was
    /// given, so the next link follows it by the paths its sync changed alone; null where the tree was not linked in this process.
    /// </param>
    /// <param name="Linked">Its link, with what one made again from it needs; null where it was not linked in this process.</param>
    /// <param name="Base">The digest of the base's manifest it stands on.</param>
    private sealed record Tree(string Name, string Path, IReadOnlyDictionary<string, CodeGraphFileEntry> Entries, IReadOnlySet<string>? Here, ImmutableSortedDictionary<string, CodeGraphFile>? Files, CodeGraphLinked? Linked, string Base)
    {
        /// <summary>Whether the entry of <paramref name="path"/> was read in this tree (<see cref="Here"/>).</summary>
        public bool IsHere(string path) => Here?.Contains(path) ?? Entries.ContainsKey(path);

        /// <summary>
        /// The base of the tree <paramref name="path"/> as <paramref name="manifest"/> says it - the one way a base is held
        /// from a manifest: its entries the manifest's own map, so the next sync by paths, or a check, follows that very
        /// manifest (<see cref="Sync.WriteBaseAsync"/>). Where <paramref name="held"/>, the base this process holds of that
        /// tree, stands on the manifest's digest - another process's sync that changed nothing wrote it since - its files
        /// are those, so its link and all it holds of them are kept, its entries and manifest the ones read.
        /// </summary>
        public static Tree Of(string path, CodeGraphManifest manifest, Tree? held = null)
            => held is not null && held.Base == manifest.Digest && held.Path == path
                ? held with { Entries = manifest.Files, Manifest = manifest }
                : new(BaseView, path, manifest.Files, null, null, null, manifest.Digest) { Manifest = manifest, Readings = manifest.Readings };

        /// <summary>The base's manifest; null for a view.</summary>
        public CodeGraphManifest? Manifest { get; init; }

        /// <summary>
        /// Of the base a sync made from the manifest it followed, that manifest's digest and each path whose entry it changed
        /// - what the views standing on that manifest are held against the new one by (<see cref="RebaseViewsAsync"/>); null
        /// where the sync followed none.
        /// </summary>
        public (string From, IReadOnlyCollection<string> Paths)? Moved { get; init; }

        /// <summary>A view's record; null for the base.</summary>
        public CodeGraphView? View { get; init; }

        /// <summary>The lookups of this tree's link, where this process wrote or read them: the base's, on the disk; a view's, those of the base it was linked from with what it holds otherwise over them, in this process alone. Null where there are none: the tree's link is held then (<see cref="Linked"/>), or it is linked again.</summary>
        public GraphLookupsKept? Lookups { get; init; }

        /// <summary>Whether it is a tree as one side of a change holds it (<see cref="WithAsync"/>), whose files are its own: no extract of a side's is kept on the disk.</summary>
        public bool Compared { get; init; }

        /// <summary>Of one side of a change, what a language's resolver lacked to bind its files as it holds them, with those files; none where each was bound.</summary>
        public IReadOnlyList<GraphLacking> Lacking { get; init; } = [];

        /// <summary>
        /// Of one side of a change, each node whose edges it was linked otherwise for than the tree both sides are made of; null where its link says not which,
        /// and of a tree that is none.
        /// </summary>
        public IReadOnlyCollection<string>? Relinked { get; init; }

        /// <summary>Whether its link stands on the disk, in its lookups: a sync that keeps the manifest as it is links nothing again. No more once a part of them was found not to read.</summary>
        public bool Stands => Lookups is { Unread: false, Recorded: true };

        /// <summary>
        /// The settings its configurations give its files (<see cref="CodeGraphSettings"/>), where it was linked in this process:
        /// those of its files as they stand, each of its files read with them - what the next sync of it reads a file with
        /// first, and changes by the paths it changes alone. Null where it was not, or where a file's settings moved after the
        /// files were read with them, so the next sync makes them of every file and looks at each.
        /// </summary>
        public CodeGraphSettings? Settings { get; init; }

        /// <summary>
        /// The key of each reading its files of a resolver's languages were read with (<see cref="CodeGraphReadings.Keys"/>), by
        /// the resolver's language: the next sync looks at every file again where one of them is no longer the reading of the
        /// tree, so a tree whose toolchain changed is read again though no file of it did. A base's are those its manifest
        /// records (<see cref="CodeGraphManifest.Readings"/>), so one taken on from it is judged as one this process linked;
        /// null where the build that wrote it recorded none.
        /// </summary>
        public IReadOnlyDictionary<string, string>? Readings { get; init; }

        /// <summary>
        /// What each resolver's last telling of the generators its projects run answered (<see cref="ICodeGraphResolver.GeneratingAsync"/>),
        /// by the resolver's language, where it was linked in this process: what the next telling of it tells per change from.
        /// Null where it was not, which tells every project.
        /// </summary>
        public IReadOnlyDictionary<string, CodeGraphGenerated>? Generated { get; init; }

        /// <summary>
        /// Whether a resolver failed as it told the generators this tree's link was given (<see cref="CodeGraphGenerated.Failed"/>):
        /// the next sync of the tree links it again, though nothing of it changed.
        /// </summary>
        public bool GeneratorsUntold => Untold(Generated);

        /// <summary>Whether a telling of <paramref name="generated"/> failed: a step a resolver.</summary>
        public static bool Untold(IReadOnlyDictionary<string, CodeGraphGenerated>? generated) => generated?.Values.Any(told => told.Failed is not null) == true;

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

        /// <summary>
        /// Every path <see cref="Entries"/> keeps, in ordinal order: where a sync by paths finds what lies beneath a path it
        /// was given (<see cref="SortedPaths.Taken"/>), a range of it, never a look at the rest. Made from the entries once,
        /// the first time a sync by paths of the tree asks, and carried from then on: each sync by paths, and each check,
        /// changes in it only the paths it took out or put in. Held with the entries it is of: a tree made with other
        /// entries - by <see langword="with"/> too - makes them again where it is not given them after its entries.
        /// </summary>
        public ImmutableSortedSet<string> Names
        {
            get => _names is { } names && ReferenceEquals(names.Entries, Entries) ? names.Value : (_names = new(Entries, SortedPaths.Of(Entries.Keys))).Value;
            init => _names = new(Entries, value);
        }

        /// <summary>
        /// How many files the listing of the sync that left it could not name, or found gone before it hashed them - none
        /// of them an entry (<see cref="Sync.Unnamed"/>): set by each sync that lists, its own; carried by a check, which
        /// lists only files the tree keeps. None for a tree read back from its records, which keep no such name.
        /// </summary>
        public int Unnamed { get; init; }

        /// <summary>
        /// How many of its files could not be read: those its listing could not name (<see cref="Unnamed"/>) with the
        /// entries that could not be read (<see cref="CodeFileStates.Unreadable"/>) - the one count of them, which the line
        /// of the sync that left it says (<see cref="Sync.Said"/>) and a check's line says of the tree as it was, so the two
        /// never differ where nothing changed (<see cref="Tally"/>).
        /// </summary>
        public int Unreadable => Unnamed + Tally.Unreadable;

        /// <summary>
        /// What its entries count for the line and the answer of the sync that left it (<see cref="EntryTally"/>): carried by a
        /// sync that changed some of them from a tree that held them, by the paths it changed alone (<see cref="EntryMap.Tally"/>);
        /// else counted once, the first time it is asked, and held with the entries they are of - a tree made with other
        /// entries, by <see langword="with"/> too, counts them again.
        /// </summary>
        public EntryTally Tally
        {
            get => _tally is { } tally && ReferenceEquals(tally.Entries, Entries) ? tally.Value : (_tally = new(Entries, EntryTally.Of(Entries))).Value;
            init => _tally = new(Entries, value);
        }

        /// <summary>
        /// Which of its files each resolver binds (<see cref="CodeGraphLinkedFiles"/>): carried by a sync that changed some of
        /// them from a tree that held them, by the paths it changed alone (<see cref="EntryMap.LinkedFiles"/>); else made once,
        /// the first time it is asked, and held with the entries they are of - a tree made with other entries, by
        /// <see langword="with"/> too, makes them again.
        /// </summary>
        public CodeGraphLinkedFiles LinkedFiles
        {
            get => _linkedFiles is { } linked && ReferenceEquals(linked.Entries, Entries) ? linked.Value : (_linkedFiles = new(Entries, CodeGraphLinkedFiles.Of(Entries))).Value;
            init => _linkedFiles = new(Entries, value);
        }

        /// <summary>What <see cref="Names"/> holds, once made or carried, with the entries it is of.</summary>
        private Of<ImmutableSortedSet<string>>? _names;

        /// <summary>What <see cref="Tally"/> holds, once counted or carried, with the entries it is of.</summary>
        private Of<EntryTally>? _tally;

        /// <summary>What <see cref="LinkedFiles"/> holds, once made or carried, with the entries it is of.</summary>
        private Of<CodeGraphLinkedFiles>? _linkedFiles;
    }

    /// <summary>
    /// What a tree's entries count for its sync's line and answer: how many could not be read
    /// (<see cref="CodeFileStates.Unreadable"/>), how many each implementation read, and each that holds no declaration
    /// (<see cref="CodeFileStates.Declares"/>), in their paths' order. Counted once by a look at every entry
    /// (<see cref="Of"/>); a sync that changed some entries of a tree that held its count changes it by the paths it changed
    /// alone (<see cref="With"/>) - a step each, in the depth of the maps - never by a look at the rest.
    /// </summary>
    /// <param name="Unreadable">How many entries could not be read.</param>
    /// <param name="Languages">How many entries each implementation read, by its language in ordinal order.</param>
    /// <param name="Skipped">Each entry that holds no declaration, in ordinal order of the paths.</param>
    private sealed record EntryTally(int Unreadable, ImmutableSortedDictionary<string, int> Languages, ImmutableList<CodebaseGraphSkipped> Skipped)
    {
        /// <summary>The order the skipped files are in: their paths', ordinal.</summary>
        private static readonly IComparer<CodebaseGraphSkipped> ByPath = Comparer<CodebaseGraphSkipped>.Create(static (one, other) => string.CompareOrdinal(one.Path, other.Path));

        /// <summary>What <paramref name="entries"/> count: a step each.</summary>
        public static EntryTally Of(IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
        {
            var (unreadable, languages, skipped) = (0, KeptCounts.None.ToBuilder(), new List<CodebaseGraphSkipped>());

            foreach (var (path, entry) in Work.Each(entries))
            {
                unreadable += entry.State == CodeFileStates.Unreadable ? 1 : 0;

                if (entry.Language is { } language)
                {
                    KeptCounts.Add(languages, language, 1);
                }

                if (!CodeFileStates.Declares(entry.State))
                {
                    skipped.Add(new(path, entry.State, entry.Why));
                }
            }

            skipped.Sort(ByPath);
            return new(unreadable, languages.ToImmutable(), [.. skipped]);
        }

        /// <summary>What the entries count once each path of <paramref name="changes"/> holds what it holds now in place of what it held.</summary>
        /// <param name="changes">Each path whose entry changed, with what it held before and what it holds now - none where there is none.</param>
        public EntryTally With(IEnumerable<(string Path, CodeGraphFileEntry? Before, CodeGraphFileEntry? After)> changes)
        {
            var (unreadable, languages, skipped) = (Unreadable, Languages.ToBuilder(), Skipped);

            foreach (var (path, before, after) in changes)
            {
                foreach (var (entry, by) in new[] { (before, -1), (after, 1) })
                {
                    if (entry is null)
                    {
                        continue;
                    }

                    unreadable += entry.State == CodeFileStates.Unreadable ? by : 0;

                    if (entry.Language is { } language)
                    {
                        KeptCounts.Add(languages, language, by);
                    }

                    if (!CodeFileStates.Declares(entry.State))
                    {
                        var one = new CodebaseGraphSkipped(path, entry.State, entry.Why);
                        var at = skipped.BinarySearch(one, ByPath);
                        skipped = by > 0 ? skipped.Insert(~at, one) : skipped.RemoveAt(at);
                    }
                }
            }

            return new(unreadable, languages.ToImmutable(), skipped);
        }
    }

    /// <summary>A value made of a tree's <paramref name="Entries"/>, which a tree of other entries does not hold.</summary>
    /// <typeparam name="T">What the value is.</typeparam>
    /// <param name="Entries">The entries it is of.</param>
    /// <param name="Value">The value.</param>
    private sealed record Of<T>(IReadOnlyDictionary<string, CodeGraphFileEntry> Entries, T Value);

    /// <summary>
    /// A tree's map by path as a sync makes it: the map it started from (<see cref="From"/>), each path put in or taken out as
    /// the sync makes it - a step each, in the depth of the map, never a copy of the rest - with what each path it changed held
    /// before, so what the sync changed is known by those paths alone (<see cref="Changes"/>): the one way a sync knows what it
    /// changed of a map - its entries (<see cref="EntryMap"/>), whose manifest's digest, journal's line and extracts no longer
    /// named are made of them, and the files its link is given (<see cref="Sync"/>'s <c>LinkAsync</c>), whose link is made
    /// again of them - never of every path.
    /// </summary>
    /// <typeparam name="TValue">What it holds of a path.</typeparam>
    private class ChangedMap<TValue> : IReadOnlyDictionary<string, TValue>
        where TValue : class
    {
        private readonly ImmutableSortedDictionary<string, TValue>.Builder _map;

        /// <summary>Each path the sync put in or took out, with what it held before - null where it held none.</summary>
        private readonly Dictionary<string, TValue?> _before = new(StringComparer.Ordinal);

        /// <summary>Whether what a path holds now is what it held: the one test of a change.</summary>
        private readonly IEqualityComparer<TValue?> _same;

        /// <summary>The map of <paramref name="from"/>, each change of it held, a path changed where <paramref name="same"/> says it holds another value.</summary>
        /// <param name="from">The map the sync starts from, which is not copied.</param>
        /// <param name="same">Whether what a path holds now is what it held.</param>
        public ChangedMap(ImmutableSortedDictionary<string, TValue> from, IEqualityComparer<TValue?> same)
            : this(from, from, same)
        {
        }

        /// <summary>The map of <paramref name="from"/>, held as <paramref name="sorted"/>, each change of it held.</summary>
        /// <param name="from">The map the sync starts from, as given.</param>
        /// <param name="sorted">The same map in ordinal order of its paths: <paramref name="from"/> itself where it is one, which is not copied.</param>
        /// <param name="same">Whether what a path holds now is what it held.</param>
        protected ChangedMap(IReadOnlyDictionary<string, TValue> from, ImmutableSortedDictionary<string, TValue> sorted, IEqualityComparer<TValue?> same)
            => (From, _map, _same) = (from, sorted.ToBuilder(), same);

        /// <summary>The map it started from, as given.</summary>
        public IReadOnlyDictionary<string, TValue> From { get; }

        /// <summary>Each path whose value is not what it was, with what it was and what it is - null where there is none: a step each path put in or taken out.</summary>
        public IEnumerable<(string Path, TValue? Before, TValue? After)> Changes
            => Work.Each(_before)
                .Select(change => (change.Key, change.Value, _map.GetValueOrDefault(change.Key)))
                .Where(change => !_same.Equals(change.Value, change.Item3));

        /// <summary>Each path whose value is not what it was (<see cref="Changes"/>).</summary>
        public IReadOnlyCollection<string> Changed => [.. Changes.Select(change => change.Path)];

        /// <summary>Each path the sync put in or took out, whether or not it holds another value now: a step each.</summary>
        public IReadOnlyCollection<string> Written => [.. Work.Each(_before.Keys)];

        /// <inheritdoc/>
        public int Count => _map.Count;

        /// <inheritdoc/>
        public IEnumerable<string> Keys => _map.Keys;

        /// <inheritdoc/>
        public IEnumerable<TValue> Values => _map.Values;

        /// <summary>
        /// Its value of <paramref name="key"/>; one put in is a step, and its value before it held - one it held that is not
        /// alike handed to <see cref="Overwrote"/>.
        /// </summary>
        public TValue this[string key]
        {
            get => _map[key];
            set
            {
                Work.Step();
                var held = _map.TryGetValue(key, out var was);
                _before.TryAdd(key, was);
                _map[key] = value;

                if (held && !_same.Equals(was, value))
                {
                    Overwrote(key, was!, value);
                }
            }
        }

        /// <summary>Takes <paramref name="path"/> out, where it holds it - what it held handed to <see cref="Overwrote"/>.</summary>
        public bool Remove(string path)
        {
            Work.Step();

            if (!_map.TryGetValue(path, out var was))
            {
                return false;
            }

            _before.TryAdd(path, was);
            _map.Remove(path);
            Overwrote(path, was, null);
            return true;
        }

        /// <summary>
        /// What a write does with <paramref name="was"/>, the value <paramref name="key"/> held, written over by
        /// <paramref name="now"/> - none where it was taken out: whatever wrote it, the sync's every write passes here, so a
        /// map that must let go of what it stops holding does so in this one place. Nothing, of itself.
        /// </summary>
        protected virtual void Overwrote(string key, TValue was, TValue? now)
        {
        }

        /// <summary>The map as it stands: what is not changed after it shared with the map, never copied.</summary>
        public ImmutableSortedDictionary<string, TValue> ToImmutable() => _map.ToImmutable();

        /// <inheritdoc/>
        public bool ContainsKey(string key) => _map.ContainsKey(key);

        /// <inheritdoc/>
        public bool TryGetValue(string key, [MaybeNullWhen(false)] out TValue value) => _map.TryGetValue(key, out value);

        /// <inheritdoc/>
        public IEnumerator<KeyValuePair<string, TValue>> GetEnumerator() => _map.GetEnumerator();

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// A tree's entries as a sync makes them (<see cref="ChangedMap{TValue}"/>): a path changed where its entry is not one
    /// alike, and what the entries count (<see cref="Tally"/>) and which files each resolver binds (<see cref="LinkedFiles"/>)
    /// carried from those it started from by the paths it changed alone. The one owner of what its entries stop naming: each
    /// extract an entry named that a write over it - the sync's read, a read again under the settings the tree gives now, a
    /// resolver's bind, any writer - or its taking out names no more is handed to the graph's sweep as it is written
    /// (<see cref="Graph.Dropped"/>), the one the tree held and each this very sync wrote and wrote over alike, so the sweep
    /// of a sync by paths leaves on disk what its records name, as a whole sweep does.
    /// </summary>
    private sealed class EntryMap : ChangedMap<CodeGraphFileEntry>
    {
        /// <summary>A map of no entry: that of a sync that follows no tree.</summary>
        /// <param name="dropped">What is told each extract an entry stops naming, with its path (<see cref="Graph.Dropped"/>).</param>
        public EntryMap(Action<string, string> dropped)
            : this(ImmutableSortedDictionary.Create<string, CodeGraphFileEntry>(StringComparer.Ordinal), dropped, linked: CodeGraphLinkedFiles.None)
        {
        }

        /// <summary>The map of <paramref name="from"/>'s entries, each change of it held.</summary>
        /// <param name="from">The entries the sync starts from: the tree's own map, which is not copied.</param>
        /// <param name="dropped">What is told each extract an entry stops naming, with its path (<see cref="Graph.Dropped"/>).</param>
        /// <param name="tally">What <paramref name="from"/> counts, where the tree it is of holds it (<see cref="Tree.Tally"/>).</param>
        /// <param name="linked">Which of <paramref name="from"/> each resolver binds, where the tree it is of holds it (<see cref="Tree.LinkedFiles"/>).</param>
        public EntryMap(IReadOnlyDictionary<string, CodeGraphFileEntry> from, Action<string, string> dropped, EntryTally? tally = null, CodeGraphLinkedFiles? linked = null)
            : base(from, CodeGraphManifest.Sorted(from), EqualityComparer<CodeGraphFileEntry?>.Default)
            => (_dropped, _tally, _linked) = (dropped ?? throw new ArgumentNullException(nameof(dropped)), tally, linked);

        /// <summary>What is told each extract an entry stops naming, with its path.</summary>
        private readonly Action<string, string> _dropped;

        /// <inheritdoc/>
        /// <remarks>The extract <paramref name="was"/> named, where <paramref name="now"/> names another or none, is dropped.</remarks>
        protected override void Overwrote(string key, CodeGraphFileEntry was, CodeGraphFileEntry? now)
        {
            if (was.Extract is { } extract && !string.Equals(now?.Extract, extract, StringComparison.Ordinal))
            {
                _dropped(key, extract);
            }
        }

        /// <summary>Holds <paramref name="entry"/> as <paramref name="path"/>'s, no write where it holds one alike: a listing of the whole tree goes through every path, and writes those that are not what they were.</summary>
        public void Keep(string path, CodeGraphFileEntry entry)
        {
            if (!TryGetValue(path, out var held) || !held.Equals(entry))
            {
                this[path] = entry;
            }
        }

        /// <summary>Takes out each path <paramref name="listed"/> does not hold.</summary>
        public void Without(Func<string, bool> listed)
        {
            foreach (var path in Work.Each(Keys).Where(path => !listed(path)).ToList())
            {
                Remove(path);
            }
        }

        /// <summary>What the entries it started from count, where it was given it.</summary>
        private readonly EntryTally? _tally;

        /// <summary>Which of the entries it started from each resolver binds, where it was given it.</summary>
        private readonly CodeGraphLinkedFiles? _linked;

        /// <summary>
        /// What its entries count (<see cref="EntryTally"/>): what those it started from counted, changed by the paths it
        /// changed alone (<see cref="ChangedMap{TValue}.Changes"/>); none where it was given no count of them.
        /// </summary>
        public EntryTally? Tally => _tally?.With(Changes);

        /// <summary>
        /// Which of its entries each resolver binds (<see cref="CodeGraphLinkedFiles"/>): those of the entries it started from,
        /// changed by the paths it changed alone; none where it was given none of them.
        /// </summary>
        public CodeGraphLinkedFiles? LinkedFiles => _linked?.With(Changes);

        /// <summary>Which of the entries it started from each resolver binds (<see cref="CodeGraphLinkedFiles"/>); none where it was given none of them.</summary>
        public CodeGraphLinkedFiles? LinkedSince => _linked;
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

        /// <summary>
        /// Each file whose extract is not made yet, by its path: its language's resolver reads it itself (<see cref="ICodeGraphResolver.ReadsEach"/>), and
        /// what that gives takes the extract's place: every file of a resolver's language is bound by it, or to nothing with what the graph holds of it. Its entry
        /// names the extract as if it were there; whatever asks for it has it made and kept then (<see cref="Owed"/>), and a resolver that failed has each made
        /// (<see cref="TakeOwed"/>), so the graph holds what it would.
        /// </summary>
        private readonly ConcurrentDictionary<string, (string Blob, string Name, FileStanding Seen)> _owed = new(StringComparer.Ordinal);

        /// <summary>Held while an extract that was owed is made and kept.</summary>
        private readonly Lock _making = new();

        /// <summary>The settings this sync reads a file with (<see cref="Settings"/>), once known.</summary>
        private CodeGraphSettings? _settings;

        /// <summary>What the tree's files are read with (<see cref="CodeGraphReadings"/>): each resolver's reading asked once, where a file it governs is read.</summary>
        private readonly CodeGraphReadings _readings;

        /// <summary>The readings the tree was linked by this sync (<see cref="Tree.Readings"/>); null until it is linked.</summary>
        private IReadOnlyDictionary<string, string>? _linkedReadings;

        /// <summary>How many references this sync's last link found (<see cref="CodebaseGraphSynced.Resolved"/>); null until it links, and for good where it keeps the link there was.</summary>
        private int? _found;

        /// <summary>
        /// Each file this sync read last as one whose settings were untold (<see cref="CodeGraphSettings.UntoldFor"/>), by its path:
        /// its blob and why, the kinds its implementation takes, and the file that governed it - read again once the settings are
        /// known as they stand, where those leave it otherwise (<see cref="LinkAsync"/>).
        /// </summary>
        private readonly ConcurrentDictionary<string, (string Blob, string? Why, IReadOnlyList<string> Takes, UntoldSettings By)> _untoldRead = new(StringComparer.Ordinal);

        /// <summary>The credential slots and the tool's own state under the run's worktrees root: what the graph never lists.</summary>
        private readonly IReadOnlyList<string> _never;

        /// <summary>
        /// The extracts a read found not to read and could not take out (<see cref="OrchestrationStore.GraphExtractsUnread"/>),
        /// each with the path it is of, listed once as the sync first weighs one: what it takes for none there, and makes again.
        /// </summary>
        private IReadOnlyDictionary<string, string>? _marked;
        private int _extracted;
        private int _reused;
        private int _hashed;

        /// <summary>Why the base's manifest on disk was written again whole by this sync, where it did not read (<see cref="CodeGraphSyncLine.Rewritten"/>).</summary>
        private string? _rewritten;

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
            _tree = request.Tree;
            _view = request.Agent ?? BaseView;
            _run = request.Run;
            _shape = request.Shape;
            _versions = [.. service._extractors.All.Select(extractor => new CodeGraphExtractorVersion(extractor.Language, extractor.Version))];
            _never = NeverListed(request.WorktreesRoot);
            _readings = new CodeGraphReadings(service._resolvers.All, _tree, resolver => ResolvedPlace(_run, _view, resolver), service.MainOf(_tree, request.Repository));
        }

        /// <summary>Why the tree's record does not read, where <see cref="Current"/> found it there and not reading; null otherwise.</summary>
        public HarnessException? Unread { get; private set; }

        /// <summary>
        /// The tree as it stands in the graph: as this process last left it, else as its records say - the base's manifest,
        /// or a view's record over the base it stands on - and null where it has none, or one that does not read
        /// (<see cref="Unread"/> says why). A base this process holds whose manifest on disk does not read is held still,
        /// <see cref="Unread"/> saying why: a sync by paths writes the manifest again whole from what it makes of it, and
        /// says why (<see cref="WriteBaseAsync"/>) - never refused where this process holds what it last left.
        /// </summary>
        public Tree? Current()
        {
            if (_request.Agent is not { } agent)
            {
                // What this process holds is the graph as it stands where the manifest on disk is the one it last wrote or read
                // - the names those writings put in its record's head and its journal's end. Another process that wrote it
                // since is followed: its record and journal read again, and the base held as they say (Tree.Of) - the link it
                // holds kept where they say what it holds.
                var held = _graph.Base;

                if (held is not null && (held.Manifest is not { } holding || _service._store.GraphManifestStands(_run, holding)))
                {
                    return held;
                }

                var read = _service.ManifestOrNull(_run, out var unread);
                Unread = unread;

                // A manifest on disk that does not read is never guessed at, and is built again whole: where this process holds
                // the base, from what it holds, by the write that follows; where it holds none, by a whole sync.
                if (held is not null && unread is not null)
                {
                    return held;
                }

                var tree = read is null ? null : Tree.Of(_tree, read, held);

                return held is not null ? _graph.Replace(held, tree) : tree is null ? null : _graph.Adopt(tree);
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

            return new Tree(agent, _tree, record.Whole(stood.Files), record.Files.Keys.ToHashSet(StringComparer.Ordinal), null, null, record.Base) { View = record };
        }

        /// <summary>
        /// The tree as it stands where its records read (<see cref="Current"/>); null where it has none, or where they do not
        /// read though this process holds the tree (<see cref="Unread"/> says why) - what a check, and a view's sync over the
        /// base, start from, so a manifest that does not read is built again whole by a whole sync first, saying why.
        /// </summary>
        public Tree? Readable() => Current() is { } current && Unread is null ? current : null;

        /// <summary>The base's manifest of <paramref name="digest"/>, where this process or the disk still holds it.</summary>
        private CodeGraphManifest? BaseOf(string digest)
            => _graph.Bases.TryGetValue(digest, out var known) ? known
                : (_graph.Base?.Manifest ?? _service.ManifestOrNull(_run)) is { } current && current.Digest == digest ? current
                : null;

        /// <summary>
        /// A whole sync: the tree listed, each file kept or read, linked again from what this process linked of it - or of the
        /// base, for a view it has not made yet - and its records written. A view is always linked; the base, where it changed
        /// nothing and its lookups read, is not.
        /// </summary>
        public async Task<Tree> WholeAsync()
        {
            if (_request.Agent is null)
            {
                return await BaseAsync().ConfigureAwait(false);
            }

            var baseSync = new Sync(_service, _graph, _request with { Worktree = null }, _cancellationToken);
            var baseTree = baseSync.Readable()
                ?? throw (Exception?)baseSync.Unread ?? new InvalidOperationException("a view is synced after its base");
            var before = _request.Rebuild ? null : Current() is { } stood && !Outlived(stood) ? stood : null;
            _bound = (_request.Rebuild ? null : before?.Entries ?? baseTree.Entries, _run);
            var (listed, head, dirty) = await ListAsync(paths: null).ConfigureAwait(false);
            var sameReading = SameReading(baseTree.Manifest!);

            // Made from the entries of the tree its link follows: what this one holds otherwise is known by those paths.
            var follows = _service.Followed(_run, before, _shape.KeyNaming) ?? _service.Followed(_run, baseTree, _shape.KeyNaming);
            var entries = follows is null || _request.Rebuild ? new EntryMap(_graph.Dropped) : new EntryMap(follows.Entries, _graph.Dropped, linked: follows.LinkedFiles);
            var here = new HashSet<string>(StringComparer.Ordinal);
            var toRead = new List<(string Path, string Blob)>();

            foreach (var (path, file) in listed)
            {
                var was = before?.Entries.GetValueOrDefault(path);
                var held = baseTree.Entries.GetValueOrDefault(path);

                // What the view held of the file, else what the base holds: a file whose extract either made is not read.
                if ((Kept(path, file, was, sameReading) ?? Kept(path, file, held, sameReading)) is { } kept)
                {
                    entries.Keep(path, kept);

                    if (before?.IsHere(path) == true && was!.Alike(kept))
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

            entries.Without(listed.ContainsKey);
            var linked = await LinkAsync(entries, follows).ConfigureAwait(false);

            // Made to stand on the base the one way a view is (CodeGraphView.Onto), its overlay made over that very base.
            var made = new CodeGraphView(CodeGraphManifest.CurrentSchema, _request.Agent, _tree, baseTree.Base, head, dirty, _service._time.GetUtcNow(), ImmutableSortedDictionary<string, CodeGraphFileEntry>.Empty, []) { MadeAgain = baseTree.Manifest!.MadeAgain }
                .Onto(baseTree.Base, CodeGraphView.OverlayOf(entries, baseTree.Entries));

            _graph.Bases[baseTree.Base] = baseTree.Manifest!;
            var view = _service._store.WriteGraphView(_run, made, onto => made.Over(entries, onto, _graph.Bases));
            Replaced(before?.Entries, entries, whole: true);

            var removed = before is null ? 0 : before.Entries.Keys.Count(path => !entries.ContainsKey(path));
            var tree = new Tree(_view, _tree, entries.ToImmutable(), here.Where(view.Files.ContainsKey).ToHashSet(StringComparer.Ordinal), linked.Files, linked.Linked, view.Base)
            {
                View = view,
                Settings = linked.Settings,
                Readings = _linkedReadings,
                Generated = linked.Generated,
                Written = Stamped(_run.GraphViewFile(_view)),
                LinkedFiles = entries.LinkedFiles!,
                Unnamed = Unnamed(null),
            };

            tree = Over(tree, linked, entries);
            _graph.Views[_view] = tree;

            // A whole sync makes the index of the views whole of their records: a view an earlier release's process wrote
            // while it stood is in it again, and said; an index that could not be made whole is said too.
            _service.SayViewsIndexMade(_run, _service._store.MakeGraphViewsIndexWhole(_run));

            return tree with { Synced = Said(tree, tree.Entries, entries.Count, removed, rebuilt: _request.Rebuild ? Rebuilding : null, seededFrom: null, whole: true, took: null, looked: null) };
        }

        /// <summary>
        /// A whole sync of the base: the main checkout listed against the run's manifest - or the newest earlier run's,
        /// where it has none - linked again from what this process linked of it where that is the manifest's, and its
        /// manifest and lookups written.
        /// </summary>
        private async Task<Tree> BaseAsync()
        {
            var (previous, from, rebuilt, seededFrom) = Previous();
            _bound = (_request.Rebuild ? null : previous?.Files, from ?? _run);
            var (listed, head, dirty) = await ListAsync(paths: null).ConfigureAwait(false);

            // An include that takes nothing leaves its part of the tree out of every answer: said by each sync that lists the
            // tree whole, never found out from a graph that knows nothing of it.
            foreach (var pattern in _shape.Include.Where(pattern => !listed.Keys.Any(path => pattern.Matches(path, _service._platform.PathComparison))))
            {
                Note($"codebaseGraph.include names '{pattern}', which takes no file of the tree the graph keeps: nothing of the graph is there by it.");
            }

            var sameReading = previous is not null && SameReading(previous);

            // Made from the run's own manifest, where it follows one: what the tree changed of it is known by those paths.
            var entries = previous is not null && from is null && !_request.Rebuild
                ? new EntryMap(previous.Files, _graph.Dropped, linked: _graph.Base is { } known && known.Base == previous.Digest ? known.LinkedFiles : CodeGraphLinkedFiles.Of(previous.Files))
                : new EntryMap(_graph.Dropped);
            var toRead = new List<(string Path, string Blob)>();

            foreach (var (path, file) in listed)
            {
                var before = _request.Rebuild ? null : previous?.Files.GetValueOrDefault(path);

                if (Settled(path, file, before, sameReading, from) is { } kept)
                {
                    entries.Keep(path, kept);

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

            entries.Without(listed.ContainsKey);

            // A first sync seeded from another run's graph removed nothing from this run's: it had none.
            var removed = from is null ? previous?.Files.Keys.Count(path => !entries.ContainsKey(path)) ?? 0 : 0;

            return await WriteBaseAsync(previous, from is null && !_request.Rebuild, entries, head, dirty, entries.Count, removed, rebuilt, seededFrom, whole: true, written: null, took: null, names: null, looked: null, Unnamed(null)).ConfigureAwait(false);
        }

        /// <summary>
        /// The base linked - kept as it is where the manifest's digest did not change, the tree stands where it stood under the
        /// same naming policies (<see cref="CodeGraphManifest.LinksAs"/>), no telling of its generators is owed, and its
        /// lookups read, of them all (<see cref="GraphLookupsMade.IsOf"/>); linked again from what this process linked of the
        /// manifest it was otherwise - and its manifest and lookups written: where
        /// its changes were made again over a manifest another process's sync wrote since, linked again over the manifest
        /// written, so the lookups written are of that manifest, and only over it (<see cref="OrchestrationStore.WriteGraphLookups"/>).
        /// </summary>
        /// <param name="previous">The manifest the sync started from.</param>
        /// <param name="ownPrevious">
        /// Whether the base is built on that manifest as the run's own, as this sync found it: false where it is another run's
        /// the sync was seeded from, and for a rebuild, which takes none of the run's own manifest it found.
        /// </param>
        /// <param name="entries">
        /// Every file the base keeps now: made from the previous manifest's own map where the sync took some paths of it, so
        /// what changed is known by those alone - the digest, the journal's line and the extracts no longer named made of them.
        /// </param>
        /// <param name="head">The commit the main checkout's HEAD named.</param>
        /// <param name="dirty">Whether it held anything its HEAD does not.</param>
        /// <param name="listed">How many files the sync listed, or was given.</param>
        /// <param name="removed">How many paths left the base.</param>
        /// <param name="rebuilt">Why it was built again whole, where it was.</param>
        /// <param name="seededFrom">The run it was seeded from, where it was.</param>
        /// <param name="whole">Whether the sync listed the whole tree, so its record's time is what a check holds a file's to.</param>
        /// <param name="written">For a sync that did not list the whole tree, the time its last whole sync's record was written.</param>
        /// <param name="took">The paths a sync by paths took (<see cref="CodeGraphSyncLine.Took"/>); null for any other sync.</param>
        /// <param name="names">
        /// The paths of <paramref name="entries"/> in order, as a sync by paths or a check carried them (<see cref="Tree.Names"/>);
        /// null for a whole sync, whose tree makes them once a sync by paths first asks.
        /// </param>
        /// <param name="looked">The files a check looked at (<see cref="CodeGraphSyncLine.Checked"/>); null for any sync.</param>
        /// <param name="unnamed">How many files the base holds that a listing could not name (<see cref="Unnamed"/>).</param>
        private async Task<Tree> WriteBaseAsync(CodeGraphManifest? previous, bool ownPrevious, EntryMap entries, string? head, bool dirty, int listed, int removed, string? rebuilt, string? seededFrom, bool whole, DateTime? written, IReadOnlyList<string>? took, ImmutableSortedSet<string>? names, IReadOnlyList<string>? looked, int unnamed)
        {
            // The run's own manifest the entries were made from, where they were: what changed of it is known by its paths alone.
            // Only a listing of the whole tree writes the manifest whole from what this process holds: every other sync follows
            // the manifest it was made from, so its write looks at the manifest on disk and keeps what another process wrote.
            var followed = !whole && ownPrevious && previous is not null && ReferenceEquals(entries.From, previous.Files) ? previous : null;

            if (!whole && followed is null)
            {
                throw new InvalidOperationException("a sync that did not list the tree whole follows the run's manifest it was made from");
            }

            // What the entries make of the manifest: its files, each path whose entry is not the followed manifest's, and its
            // digest, taken from that manifest's sum by those paths alone.
            (ImmutableSortedDictionary<string, CodeGraphFileEntry> Files, IReadOnlyCollection<string>? Changed, string Digest) Made()
            {
                var map = entries.ToImmutable();
                var paths = followed is null ? null : entries.Changed;
                return (map, paths, CodeGraphManifest.DigestOf(_versions, CodeGraphManifest.SumOf(map, followed, paths)));
            }

            // Each view compares it at its own next sync, so nothing is taken from under one that is read meanwhile.
            var madeAgain = _request.Rebuild ? JournalLines.MadeName() : ownPrevious ? previous?.MadeAgain : null;
            var (files, changed, digest) = Made();
            var held = _graph.Base is { } known && previous is not null && known.Base == previous.Digest && ownPrevious
                ? ReferenceEquals(known.Entries, previous.Files) ? known : known with { Entries = previous.Files, Manifest = previous }
                : null;

            // What the files it stands on were read by: as the base this process holds says, else as the manifest records.
            var readBy = held is null ? previous?.Readings : held.Readings;

            // The lookups on disk where they are of the manifest the sync makes: read, or held as this process left or read them.
            GraphLookupsKept? lookups = null;
            LinkMade? linked = null;

            // What a link of it follows: the base as this process linked it, or as the lookups of the manifest say.
            var from = previous is null || !ownPrevious || _graph.ReadsEvery ? null : _service.Followed(_run, held ?? Tree.Of(_tree, previous), _shape.KeyNaming);

            // What a resolver's judgement whether its reading moved said where it failed, by its language: that language's files
            // are bound to nothing with it in the link that follows.
            var failed = new Dictionary<string, string>(StringComparer.Ordinal);

            // The sync's preparation, which keeps each resolver's judgement of the tree: the judgement whether its reading moved
            // is the one the link's bind takes, each project's staleness and command lines worked out once.
            var preparation = _service._resolvers.Preparation();

            // A link of a tree that stood elsewhere read the machine's absolute paths its files name otherwise, and one made
            // under other naming policies joined its keys otherwise: the files read alike, the link is made again - as is one
            // given what a resolver could not tell of the projects' generators, and one read by a reading that is no longer the
            // tree's, though none of its files changed (SameReadingsAsync).
            if (previous is not null && ownPrevious && !_graph.ReadsEvery && previous.Digest == digest && held?.GeneratorsUntold != true && previous.LinksAs(_tree, _shape.KeyNaming) && await SameReadingsAsync(readBy).ConfigureAwait(false) && !await ResolvedMovedAsync(entries, from, failed, preparation).ConfigureAwait(false))
            {
                // What this process wrote of the manifest as it stands is what the disk holds: it is not read back.
                lookups = from is { Stands: true } ? from.Lookups : null;
            }

            var stands = lookups is not null;

            // The manifest as it stood, linked again though no file of it changed - a rebuild's among them, which reads none of
            // what the run kept: what its resolvers keep of its projects may be written again by the link, so the lookups linked
            // from what they kept are out before it - a process that stops before they are written again leaves none, and
            // one that reads the graph then links the tree itself. Whether the run's manifest on disk is the one linked again is
            // the store's to judge, inside its journal's section (OrchestrationStore.TakeGraphLookupsOut), never this sync's
            // reading of where it started: a graph seeded from another run's has none of its own the digest names. A rebuild's
            // entries hold no extract of what the run kept until its link makes them, so the digest they give before it is never
            // the manifest's: the manifest it links again is the one it was made from, whatever its digest reads before the link.
            var again = !stands && previous is not null && (previous.Digest == digest || _request.Rebuild);

            if (again)
            {
                _service._store.TakeGraphLookupsOut(_run, previous!.Digest);
            }

            if (!stands)
            {
                linked = await LinkAsync(entries, from, failed, preparation).ConfigureAwait(false);

                // An extract that did not read was made again while linking: the manifest names what was made.
                (files, changed, digest) = Made();
            }

            // Kept as a line of the journal where it follows the run's own manifest by the paths it changed, else written whole;
            // made again over the manifest on disk where another process's sync wrote it since (OrchestrationStore.WriteGraphManifest).
            // The record of the lookups of the graph it names goes out with that writing but where this sync keeps them.
            var manifest = WriteManifest(files, digest, dirty, ownPrevious ? previous : null, changed, lookupsKept: stands);
            var moved = followed is not null && changed is not null ? changed : null;
            var over = manifest.Digest != digest;

            // Made again over a manifest another process's sync wrote since, the manifest holds otherwise what this sync linked
            // at each path either changed: the base is linked over it, from this sync's own link - each file it holds alike
            // given as it was, each other's extract read by the name the manifest gives it, one that does not read made again -
            // and where that made an entry again, the manifest is written again after it, by those paths. The lookups are
            // then always of the manifest written, never one behind it; it ends once no other process wrote between.
            while (manifest.Digest != digest)
            {
                var differ = Differing(files, manifest.Files);

                // What this sync read of a path the manifest holds another extract of is not that extract.
                foreach (var path in differ)
                {
                    if (files.GetValueOrDefault(path)?.Extract != manifest.Files.GetValueOrDefault(path)?.Extract)
                    {
                        _read.TryRemove(path, out _);
                    }
                }

                // Which files each resolver binds made of the manifest's entries once, a step each, as a whole sync makes them: so
                // the tree each resolver binds names the entries it stands for (CodeGraphTree.DigestFor).
                var relinked = new EntryMap(manifest.Files, _graph.Dropped, linked: CodeGraphLinkedFiles.Of(manifest.Files));
                linked = await LinkAsync(
                    relinked,
                    linked is { Moving: null } ? new Tree(BaseView, _tree, files, null, linked.Files, linked.Linked, digest) { Generated = linked.Generated } : from,
                    failed,
                    preparation).ConfigureAwait(false);

                // The lookups of the manifest the sync began from are not this one's.
                lookups = null;

                var remade = relinked.Changed;
                files = relinked.ToImmutable();
                moved = moved is null ? null : [.. moved.Union(differ, StringComparer.Ordinal).Union(remade, StringComparer.Ordinal)];
                digest = remade.Count == 0 ? manifest.Digest : CodeGraphManifest.DigestOf(_versions, CodeGraphManifest.SumOf(files, manifest, remade));
                manifest = remade.Count == 0 ? manifest : WriteManifest(files, digest, manifest.Dirty, manifest, remade, lookupsKept: false);
            }

            // An extract a record named that the manifest made over another's names no more is looked for by the next sweep.
            if (over)
            {
                _graph.Unswept();
            }
            else
            {
                Replaced(ownPrevious ? previous?.Files : null, entries, whole);
            }

            // The base holds the manifest's own files - this sync's, or the manifest's made over another process's - held from
            // it the one way a base is (Tree.Of), so the next sync by paths follows it, knowing what it changed of it by those paths.
            var tree = Tree.Of(_tree, manifest) with
            {
                Files = linked?.Files ?? from?.Files,
                Linked = linked?.Linked,
                Moved = moved is not null ? (followed!.Digest, moved) : null,
                Lookups = lookups,
                Settings = linked is null ? held?.Settings : linked.Settings,
                Generated = linked is null ? held?.Generated : linked.Generated,
                Written = whole ? Stamped(_run.GraphManifestFile) : written,
                Unnamed = unnamed,
            };

            tree = names is null || over ? tree : tree with { Names = names };

            // What the entries count, carried from the tree they were made from by the paths this sync changed alone; counted
            // again where the base was made over another process's manifest, which it did not hold.
            tree = over || entries.Tally is not { } tally ? tree : tree with { Tally = tally };
            tree = over || entries.LinkedFiles is not { } linkedFiles ? tree : tree with { LinkedFiles = linkedFiles };

            // Lookups made from the manifest as it stands are kept as they are; those of a link made again are written after it, over that
            // manifest alone - as what its link and its entries changed of the ones it was made again from, else
            // whole: where another process's sync wrote a newer manifest since, that sync writes its own, and this base is held
            // as one of none on disk. Nor are any written of a link given what a resolver could not tell of the projects' generators,
            // which no file of the manifest shows: those there before went out as the manifest was written, so a process that reads the
            // graph finds none, and links the tree itself.
            if (linked is not null)
            {
                var moving = linked.Moving is { } change ? change with { Moved = [.. change.Moved.Union(Differing(linked.From!.Entries, entries, files), StringComparer.Ordinal)] } : null;
                tree = !Tree.Untold(linked.Generated) ? _service.WriteLookups(_run, tree, moving, _shape.KeyNaming, _cancellationToken)
                    : moving is not null ? _service.Layered(_run, tree, moving, _shape.KeyNaming)
                    : tree.Linked is null ? _service.LinkedWhole(tree, _shape.KeyNaming)
                    : tree;
                _found ??= tree.Linked?.References ?? tree.Lookups!.Made.References;
            }

            _graph.Base = tree;

            // A whole sync makes the index of the views whole of their records: a view an earlier release's process wrote
            // while it stood is in it again, and said; an index that could not be made whole is said too.
            if (whole)
            {
                _service.SayViewsIndexMade(_run, _service._store.MakeGraphViewsIndexWhole(_run));
            }

            return tree with { Synced = Said(tree, tree.Entries, listed, removed, rebuilt, seededFrom, whole, took, looked) };

            // The manifest the sync made of the entries, written after the manifest it follows; one on disk that did not read
            // written over whole from what this sync made: said, never in silence.
            CodeGraphManifest WriteManifest(ImmutableSortedDictionary<string, CodeGraphFileEntry> kept, string keptDigest, bool keptDirty, CodeGraphManifest? after, IReadOnlyCollection<string>? paths, bool lookupsKept)
            {
                var manifestWritten = _service._store.WriteGraphManifest(
                    _run,
                    new CodeGraphManifest(CodeGraphManifest.CurrentSchema, _service._identity.Current.Version, _versions, _tree, head, keptDirty, _service._time.GetUtcNow(), kept, keptDigest)
                    {
                        Languages = _shape.Languages,
                        KeyNaming = _shape.KeyNaming is null ? null : [.. _shape.KeyNaming],
                        Claims = CodebaseGraphShape.ClaimsOf(_shape.Claims),

                        // A base kept as it stood was read by the readings it stands on, each of them the tree's still.
                        Readings = _linkedReadings ?? readBy,
                        MadeAgain = madeAgain,
                    },
                    after,
                    paths,
                    path => _service._fileSystem.StandingOf(Absolute(path)),
                    written,
                    out var unread,
                    out var unfollowed,
                    lookupsKept,
                    (now, onDisk) => _service.MoveViews(_graph, _run, now, [after, onDisk], now.Digest == keptDigest && after is not null && paths is not null ? (after.Digest, paths) : null));

                if (unfollowed is not null)
                {
                    Note(RecordWhole(_run, _view, OrchestrationStore.GraphManifestKind, unfollowed));
                }

                if (unread is not null)
                {
                    _rewritten = unread;
                    _service._output.Warn("graph", $"the codebase graph's manifest of run '{_run.Name}' on disk did not read, and this sync wrote it again whole from what it made: {ReportText.Sentence(unread)} A change another process's sync wrote in it since is taken again by the next sync of its file, or check that looks at it.");
                }

                return manifestWritten;
            }
        }

        /// <summary>
        /// Each path whose entry <paramref name="files"/> holds otherwise than <paramref name="other"/> does - or holds where the
        /// other holds none, or the other holds where it holds none - in ordinal order, made by a look at every file of both:
        /// of a base made again over a manifest another process wrote, whose paths that process's sync changed this one does
        /// not know.
        /// </summary>
        internal static IReadOnlyList<string> Differing(IReadOnlyDictionary<string, CodeGraphFileEntry> files, IReadOnlyDictionary<string, CodeGraphFileEntry> other)
            => [.. Work.Each(files).Where(file => other.GetValueOrDefault(file.Key) != file.Value).Select(file => file.Key)
                .Concat(Work.Each(other.Keys).Where(path => !files.ContainsKey(path)))
                .Order(StringComparer.Ordinal)];

        /// <summary>
        /// A sync of <paramref name="paths"/> alone - and, where the tree's HEAD moved since its last sync, of every path git
        /// names changed between the commit that sync recorded and the one HEAD names now, and each path whose extract the
        /// tree names a read found not to read and could not take out (<see cref="Marked"/>), as a whole sync makes it again,
        /// a step each mark: git asked what it holds of them, as
        /// a listing would say it, and each kept, read again or taken out of the tree's graph, with every file beneath it
        /// (<see cref="SortedPaths.Taken"/>, found from the paths alone); then linked again and its records written, its line naming each path it took
        /// (<see cref="CodeGraphSyncLine.Took"/>). Where git cannot name them - that commit no longer held, or either naming
        /// none - the tree is synced whole, as a view is that the base was made again since (<see cref="Outlived"/>).
        /// </summary>
        public async Task<Tree> PathsAsync(Tree current, IReadOnlyList<string> paths)
        {
            if (Outlived(current))
            {
                return await WholeAsync().ConfigureAwait(false);
            }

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

            var given = asked.ToHashSet(StringComparer.Ordinal);

            // What moved HEAD may have changed files no path given names - a commit made in the tree meanwhile - and the
            // graph holds each as the commit it recorded does: each is taken too.
            if (!string.Equals(head, current.Head, StringComparison.Ordinal))
            {
                if (await CommittedBetweenAsync(current.Head, head).ConfigureAwait(false) is not { } committed)
                {
                    return await WholeAsync().ConfigureAwait(false);
                }

                foreach (var name in committed)
                {
                    if (Kept(name, _unnamed) && given.Add(name.Text))
                    {
                        asked.Add(name.Text);
                    }
                }
            }

            // An extract the tree names that a read found not to read and could not take out is made again by this sync, as a
            // whole sync makes it, though no path given names its file: the file is taken too. A mark of an extract the tree
            // names at no path - another tree's, or one its path no longer names - asks nothing of this one.
            foreach (var (name, path) in Work.Each(Marked))
            {
                if (current.Entries.GetValueOrDefault(path)?.Extract == name && given.Add(path))
                {
                    asked.Add(path);
                }
            }

            var (listed, _, _) = await ListAsync(asked, withHead: false).ConfigureAwait(false);

            // Each path takes every file beneath it - a directory moved or deleted whole, or one a file replaced - so the sync
            // took each path whole, as its line says: what a view owes of a place it took is owed no more. What lies beneath
            // each is found from the path, a range of what git listed and of what the tree keeps.
            var took = asked;
            asked = SortedPaths.Taken(asked, SortedPaths.Of(listed.Keys), current.Names);

            var changed = asked.Count(path => listed.TryGetValue(path, out var file) ? current.Entries.GetValueOrDefault(path)?.Blob != file.Blob : current.Entries.ContainsKey(path));

            return await ApplyAsync(current, asked.ToDictionary(path => path, path => listed.GetValueOrDefault(path), StringComparer.Ordinal), head, changed > 0, asked.Count, took, looked: null).ConfigureAwait(false);
        }

        /// <summary>
        /// The check of <paramref name="paths"/>: each one the tree keeps looked at, and a file whose size or time moved - or
        /// was never recorded, is not older than the tree's last whole sync (<see cref="Tree.Written"/>), or could not be read
        /// - listed again as a sync by its path lists it; one whose blob moved read again, one that is a link now kept as one,
        /// one gone taken out - but one a link lies along, kept as a link - and one that could not be read read again, taken
        /// where it reads now and changing nothing where
        /// it still does not; one this process may not look at kept as unreadable, with why, as a sync's own read keeps it; the tree linked again and written where any changed - its head as its last sync recorded it, and
        /// dirty where a file moved or went; its line naming each file it looked at (<see cref="CodeGraphSyncLine.Checked"/>) -
        /// the sync's where any changed, one of its own otherwise; then each extract the files name read, before any sync can
        /// take it out - answered, its read holding them; or, where any is not there or does not read, each such answered
        /// untold, for the check to refuse once its view's gate is let go (<see cref="UntoldRefusal"/>), its read let go once
        /// the refusal is made: never both (<see cref="CheckFound"/>).
        /// </summary>
        public async Task<CheckFound> CheckAsync(Tree current, IReadOnlyList<string> paths)
        {
            var standings = _graph.Standings.GetOrAdd(_view, _ => new(StringComparer.Ordinal));

            // A link or a submodule the graph does not read stands as it was listed: there is no file of it to look at.
            var named = paths.Distinct(StringComparer.Ordinal)
                .Where(path => current.Entries.TryGetValue(path, out var entry) && entry.State is not (CodeFileStates.Link or CodeFileStates.Submodule))
                .ToList();
            var moved = new Dictionary<string, Listed?>(StringComparer.Ordinal);
            var toList = new List<(string Path, FileStanding Standing)>();
            var unlooked = new HashSet<string>(StringComparer.Ordinal);

            foreach (var path in named)
            {
                var entry = current.Entries[path];
                FileStanding? standing;

                try
                {
                    standing = _service._fileSystem.StandingOf(Absolute(path));
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    // Neither gone nor as it was: read below, which says of it what a sync's own read says, and ends no question over it.
                    unlooked.Add(path);
                    continue;
                }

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
                    : current.IsHere(path) ? (entry.Bytes, entry.Mtime)
                    : default((long Bytes, DateTime? Written)?);

                // Trusted only where the file stands as recorded and its time is older than the tree's last whole sync, as
                // git trusts an entry older than its index - the one rule (CodeGraphFileEntry.StandsAs).
                if (recorded is not { } stood || !CodeGraphFileEntry.StandsAs(stood.Bytes, stood.Written, standing, current.Written))
                {
                    toList.Add((path, standing));
                }
            }

            // The one question every listing asks, asked of these paths alone: the index's blob where git finds a file clean -
            // which is no hash of what it holds where git would clean it otherwise - the one git gives its working file where
            // it changed, a link where one lies along it, and none where it went.
            var (listed, _, _) = await ListAsync([.. toList.Select(file => file.Path)], withHead: false).ConfigureAwait(false);
            var unread = unlooked.Select(path => (Path: path, Blob: current.Entries[path].Blob!)).ToList();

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
            // still does not changes nothing of the tree - the check's own line names it, counted unread. One the tree read
            // before and this process may not look at now is taken as unreadable: what was read of it is not known to be the file.
            var reread = (await ReadAsync(unread).ConfigureAwait(false))
                .Where(file => file.Entry.State != CodeFileStates.Unreadable || (unlooked.Contains(file.Path) && current.Entries[file.Path].State != CodeFileStates.Unreadable))
                .ToDictionary(file => file.Path, file => file.Entry, StringComparer.Ordinal);
            var tree = current;

            // The tree keeps the head its last sync recorded, which a check does not ask: a file that moved or went may hold
            // what that head does not - committed since or not, the check cannot tell - so the tree is recorded dirty, as a
            // sync by paths records it. A file read again, its blob as it was, is no change of it.
            // A check that goes through says each file it looked at, which the view owes no more
            // (CodeGraphSyncLine.Checked) - in its sync's line where any moved, else in a line of its own, the tree as it was.
            if (moved.Count > 0 || reread.Count > 0)
            {
                tree = await ApplyAsync(current, moved, current.Head, dirty: moved.Count > 0, moved.Count + reread.Count, took: null, looked: named, reread).ConfigureAwait(false);
            }
            else if (named.Count > 0)
            {
                Log(Line(listed: 0, removed: 0, current.Unreadable, Seconds()) with { Checked = named }, changed: false);
            }

            // The extracts the answer is made from are read while this check is a sync under way, which no sweep comes
            // between: one read after it returned could be gone. The read holds them once they are. A file named the tree
            // holds as read whose extract is not there or does not read is untold, answered with why and how its file stood
            // as it was read: the check refuses it, naming it, rather than answer it as holding nothing. It follows no write:
            // a check that wrote linked the tree again, which holds each file's extract, made again from its file where it did
            // not read.
            var extracts = new Dictionary<string, FileExtract>(StringComparer.Ordinal);
            var read = _service.ReadOf(_run, tree, extracts, _shape.Languages, _shape.Claims, _request.AgentsWork, _cancellationToken);
            var untold = new List<UntoldExtract>();

            try
            {
                foreach (var path in named.Where(tree.Entries.ContainsKey))
                {
                    if (tree.Entries[path].Extract is not { } name)
                    {
                        continue;
                    }

                    string? why = null;
                    FileStanding? standing = null;

                    if (read.Extract(path, (at, _) => _service.ExtractOrNull(_run, name, at, out why, out standing)?.Extract) is { } extract)
                    {
                        extracts[path] = extract;
                    }
                    else
                    {
                        untold.Add(new UntoldExtract(path, name, why, standing));
                    }
                }
            }
            catch
            {
                // No answer is given: what it holds of the graph is let go.
                read.Dispose();
                throw;
            }

            if (untold.Count > 0)
            {
                return new CheckFound.Untold(tree, untold, read);
            }

            return new CheckFound.Answered(tree, new CodebaseGraphChecked(read, named.Count, toList.Count, _extracted, moved.Values.Count(file => file is null)));
        }

        /// <summary>
        /// The tree's graph with each of <paramref name="asked"/> made what git says of it - kept where its blob and reading
        /// did not change, read again where they did, taken out where git holds none - and each of <paramref name="read"/>
        /// taken as it was read already, linked again and written, its line naming <paramref name="took"/>: the paths a sync by
        /// paths took, each whole (<see cref="CodeGraphSyncLine.Took"/>) - or <paramref name="looked"/>: the files a check
        /// looked at, each alone (<see cref="CodeGraphSyncLine.Checked"/>).
        /// </summary>
        private async Task<Tree> ApplyAsync(Tree current, IReadOnlyDictionary<string, Listed?> asked, string? head, bool dirty, int listed, IReadOnlyList<string>? took, IReadOnlyList<string>? looked, IReadOnlyDictionary<string, CodeGraphFileEntry>? read = null)
        {
            _bound = (current.Entries, _run);
            _told = current.Generated is not null;
            _untold = current.GeneratorsUntold ? current.Generated!.Where(told => told.Value.Failed is not null).ToDictionary(StringComparer.Ordinal) : null;

            // The tree's own map, changed at the paths taken alone; the paths a view read in its tree, where it is one.
            var entries = new EntryMap(current.Entries, _graph.Dropped, current.Tally, current.LinkedFiles);
            var here = current.Here?.ToHashSet(StringComparer.Ordinal);
            var toRead = new List<(string Path, string Blob)>();
            var removed = 0;
            var sameReading = current.Manifest is { } manifest ? SameReading(manifest) : BaseOf(current.Base) is { } stood && SameReading(stood);

            // The tree's paths in order, each taken out or put in as its entry is: carried, never made again.
            var names = current.Names;

            foreach (var (path, file) in asked)
            {
                if (file is null)
                {
                    if (entries.Remove(path))
                    {
                        removed++;
                        names = names.Remove(path);
                    }

                    here?.Remove(path);
                    continue;
                }

                var baseEntry = current.View is not null ? BaseOf(current.Base)?.Files.GetValueOrDefault(path) : null;

                if ((Kept(path, file, entries.GetValueOrDefault(path), sameReading) ?? Kept(path, file, baseEntry, sameReading)) is { } kept)
                {
                    entries[path] = kept;
                    names = names.Add(path);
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
                names = names.Add(path);
                here?.Add(path);
            }

            if (current.Manifest is { } before)
            {
                return await WriteBaseAsync(before, ownPrevious: true, entries, head ?? before.Head, before.Dirty || dirty, listed, removed, rebuilt: null, seededFrom: null, whole: false, current.Written, took, names, looked, Unnamed(looked is null ? null : current)).ConfigureAwait(false);
            }

            var baseTree = BaseOf(current.Base) ?? throw new InvalidOperationException("a view stands on a base this process holds");
            var linked = await LinkAsync(entries, _service.Followed(_run, current, _shape.KeyNaming) ?? _service.Followed(_run, Tree.Of(baseTree.Tree, baseTree, _graph.Base), _shape.KeyNaming)).ConfigureAwait(false);

            // The view's record said what it held otherwise over this very base: it changes at the paths this sync changed alone.
            var overlay = current.View!.Base == current.Base ? current.View!.OverlayAt(entries, baseTree.Files, entries.Changed) : CodeGraphView.OverlayOf(entries, baseTree.Files);
            var synced = (current.View! with { Head = head ?? current.View!.Head, Dirty = current.View!.Dirty || dirty, SyncedAt = _service._time.GetUtcNow() }).Onto(current.Base, overlay);

            // Written over the base on disk: one another process's sync moved since holds it rebased.
            var view = _service._store.WriteGraphView(_run, synced, onto => synced.Over(entries, onto, _graph.Bases));
            Replaced(current.Entries, entries, whole: false);

            var tree = new Tree(_view, _tree, entries.ToImmutable(), here?.Where(view.Files.ContainsKey).ToHashSet(StringComparer.Ordinal), linked.Files, linked.Linked, view.Base)
            {
                View = view,
                Written = current.Written,
                Settings = linked.Settings,
                Readings = _linkedReadings,
                Generated = linked.Generated,
                Names = names,
                Tally = entries.Tally!,
                LinkedFiles = entries.LinkedFiles!,
                Unnamed = Unnamed(looked is null ? null : current),
            };
            tree = Over(tree, linked, entries);
            _graph.Views[_view] = tree;

            return tree with { Synced = Said(tree, tree.Entries, listed, removed, rebuilt: null, seededFrom: null, whole: false, took, looked) };
        }

        /// <summary><paramref name="tree"/>, a view as this sync leaves it, with what <paramref name="made"/>, its link, moved of the lookups it follows over them; as it is where it was linked whole.</summary>
        private Tree Over(Tree tree, LinkMade made, EntryMap entries)
            => made.Moving is { } moving
                ? _service.Layered(_run, tree, moving with { Moved = [.. moving.Moved.Union(Differing(made.From!.Entries, entries, tree.Entries), StringComparer.Ordinal)] }, _shape.KeyNaming)
                : tree;

        /// <summary>
        /// Each path whose entry <paramref name="now"/>, what <paramref name="entries"/> came to, holds otherwise than <paramref name="from"/> does: those this sync changed, where they were made
        /// from those very entries; else by a look at every one.
        /// </summary>
        private static IEnumerable<string> Differing(IReadOnlyDictionary<string, CodeGraphFileEntry> from, EntryMap entries, IReadOnlyDictionary<string, CodeGraphFileEntry> now)
            => ReferenceEquals(entries.From, from) ? entries.Changed : Differing(from, now);

        /// <summary>How long this sync has taken, in seconds to the millisecond.</summary>
        private double Seconds() => Math.Round(_service._time.GetElapsedTime(_started).TotalSeconds, 3);

        /// <summary>
        /// How many files the tree this sync leaves holds that a listing could not name, or found gone before it hashed
        /// them (<see cref="Tree.Unnamed"/>): those of this sync's own listing, with those of <paramref name="checkedFrom"/>,
        /// the tree a check started from - which lists only files the tree keeps, so what the listing of the sync that left
        /// the tree could not name is still there.
        /// </summary>
        /// <param name="checkedFrom">The tree a check started from; null for a sync, which says what its own listing met.</param>
        private int Unnamed(Tree? checkedFrom) => (checkedFrom?.Unnamed ?? 0) + _unnamed.Count;

        /// <summary>
        /// The line of <c>sync.jsonl</c> this sync writes - its view, why it was asked, and what it hashed, read and reused
        /// - with <paramref name="listed"/>, <paramref name="removed"/>, <paramref name="unreadable"/> and
        /// <paramref name="seconds"/>: a sync's (<see cref="Said"/>) and a check's that changed nothing alike.
        /// </summary>
        /// <param name="listed">How many files it listed, or was given.</param>
        /// <param name="removed">How many paths left the tree.</param>
        /// <param name="unreadable">How many files of the tree it left could not be read.</param>
        /// <param name="seconds">How long it took.</param>
        private CodeGraphSyncLine Line(int listed, int removed, int unreadable, double seconds)
            => new(_service._time.GetUtcNow(), _view, _request.Why, listed, _hashed, _extracted, _reused, removed, seconds) { Unreadable = unreadable, Rewritten = _rewritten };

        /// <summary>
        /// Records <paramref name="line"/>: after the lines before it, where the graph is a run's or a side-task's, whose log
        /// says what each view owes; in their place, and only where the sync <paramref name="changed"/> something, where it is
        /// a checkout's own, which is synced whole before each answer and owes nothing. So that log is one line, however many
        /// asks were made: the last sync that changed the graph.
        /// </summary>
        private void Log(CodeGraphSyncLine line, bool changed)
        {
            if (_request.Checkout is null)
            {
                _service._store.AppendGraphSync(_run, line);
            }
            else if (changed)
            {
                _service._store.WriteGraphSync(_run, line);
            }
        }

        /// <summary>
        /// What this sync answers and records - a line of <c>sync.jsonl</c>, which says a sync that listed its tree whole
        /// (<paramref name="whole"/>) is one, which paths a sync by paths took (<paramref name="took"/>) and which files a
        /// check looked at (<paramref name="looked"/>), and a <see cref="GraphSynced"/> event - for <paramref name="tree"/>.
        /// </summary>
        private CodebaseGraphSynced Said(Tree tree, IReadOnlyDictionary<string, CodeGraphFileEntry> files, int listed, int removed, string? rebuilt, string? seededFrom, bool whole, IReadOnlyList<string>? took, IReadOnlyList<string>? looked)
        {
            // What the link and the entries count, each kept from sync to sync and changed by what changed; a graph read
            // back from the store, of no link this process holds, is counted as its lookups say.
            var counted = tree.Tally;
            var held = tree.Linked;
            var made = held is null ? tree.Lookups?.Made : null;
            IReadOnlyList<CodebaseGraphEdgeKind> edgeKinds = held?.Kinds is { } kinds ? [.. kinds.Select(kind => new CodebaseGraphEdgeKind(kind.Key, kind.Value))] : made?.EdgeKinds ?? [];
            var seconds = Seconds();
            IReadOnlyList<CodebaseGraphSkipped> skipped = _unnamed.Count == 0 ? counted.Skipped : [.. _unnamed.Values, .. counted.Skipped];

            var line = Line(listed, removed, tree.Unreadable, seconds) with
            {
                Rebuilt = rebuilt,
                SeededFrom = seededFrom,
                Resolved = _found,
                EdgeKinds = edgeKinds,
                Whole = whole ? true : null,
                Took = took is [_, ..] ? took : null,
                Checked = looked is [_, ..] ? looked : null,
                Lent = AnyOf(_lending.Where(language => language.Value.Lent).Select(language => language.Key)),
                NotLent = AnyOf(_lending.Where(language => language.Value.NotLent is not null).Select(language => $"{language.Key}: {language.Value.NotLent}")),
            };
            Log(line, changed: line is { Extracted: > 0 } or { Removed: > 0 } or { Resolved: not null } or { Rebuilt: not null } or { SeededFrom: not null } or { Rewritten: not null });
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
                held?.Symbols.Count ?? made?.Nodes ?? 0,
                held?.Edges.Count ?? made?.Edges ?? 0,
                held is not null ? Languages(counted, held.Schemes!) : made?.Languages ?? [],
                skipped,
                seconds)
            {
                Rebuilt = rebuilt,
                SeededFrom = seededFrom,
                Resolved = _found,
                EdgeKinds = edgeKinds,
                Base = tree.Base,
                Notes = [.. _notes],
            };
        }

        /// <summary>
        /// Each whole fallback this sync made though its change was told - a resolver's (<see cref="Whole"/>), a record written
        /// whole whose line did not follow the one on disk (<see cref="RecordWhole"/>) - as said (<see cref="Note"/>), in order.
        /// </summary>
        private readonly List<string> _notes = [];

        /// <summary>Says <paramref name="note"/>, once, and keeps it among the sync's notes (<see cref="CodebaseGraphSynced.Notes"/>): the one place a whole fallback of a sync told its change is told.</summary>
        private void Note(string note)
        {
            _service._output.Info("graph", note);
            _notes.Add(note);
        }

        /// <summary>
        /// Says, once, a whole fallback <paramref name="language"/>'s resolver made this sync though the sync told it its change -
        /// it <paramref name="what"/> whole, for <paramref name="why"/> (<see cref="ResolvedWhole"/>) - and keeps it among the
        /// sync's notes (<see cref="CodebaseGraphSynced.Notes"/>): the one place such a fallback is told, never in silence.
        /// </summary>
        private void Whole(string language, string what, string why)
        {
            if (_told)
            {
                Note(ResolvedWhole(_run, _view, language, what, why));
            }
        }

        /// <summary>
        /// Whether this is a sync of paths of a tree this process bound, which a resolver is told to follow by its change: one
        /// that listed the whole tree, or that takes on what another process left, may meet any change, and one bound whole there is no fallback to say.
        /// </summary>
        private bool _told;

        /// <summary>Each resolver's telling of the generators of the tree this sync of paths is of that failed, by its language: the link made without it left no lookups to follow, so it is told whole, and said; null where none failed.</summary>
        private IReadOnlyDictionary<string, CodeGraphGenerated>? _untold;

        /// <summary>Says each judgement <paramref name="preparation"/> made whole this sync, not said yet (<see cref="ResolverPreparation.TakeWholes"/>).</summary>
        private void SayJudged(ResolverPreparation preparation)
        {
            foreach (var (language, why) in preparation.TakeWholes())
            {
                Whole(language, WholeJudged, why);
            }

            foreach (var (language, judged) in preparation.Lending)
            {
                _lending[language] = judged;
            }
        }

        /// <summary>What the last judgement of this sync said of lending each language the main checkout's binding (<see cref="ResolverPreparation.Lending"/>).</summary>
        private readonly SortedDictionary<string, (bool Lent, string? NotLent)> _lending = new(StringComparer.Ordinal);

        /// <summary>What <paramref name="said"/> holds, as a line of <c>sync.jsonl</c> says it: null of nothing.</summary>
        private static IReadOnlyList<string>? AnyOf(IEnumerable<string> said) => said.ToList() is { Count: > 0 } any ? any : null;

        /// <summary>
        /// Says to the next sweep that a record now holding <paramref name="after"/> was written in place of one holding
        /// <paramref name="before"/> that named an extract it does not - read again, removed, or no longer read - or in place
        /// of one this sync did not hold: where the entries were made from <paramref name="before"/>, nothing more - each
        /// extract they stopped naming was dropped as it was written over (<see cref="EntryMap"/>), which alone the sweep
        /// looks at; else, and at a sync that listed the <paramref name="whole"/> tree, every extract, where an entry of it named one its path no longer does.
        /// </summary>
        private void Replaced(IReadOnlyDictionary<string, CodeGraphFileEntry>? before, EntryMap after, bool whole)
        {
            if (!whole && before is not null && ReferenceEquals(after.From, before))
            {
                return;
            }

            if (before is null || Work.Each(before).Any(file => file.Value.Extract is { } extract && after.GetValueOrDefault(file.Key)?.Extract != extract))
            {
                _graph.Unswept();
            }
        }

        /// <summary>
        /// Whether the tree is read as <paramref name="manifest"/>'s files were: by the same implementations at the same
        /// versions, under the same languages and the same mapped claims (<see cref="CodebaseGraphShape.SameClaims"/>). The
        /// naming policies join no file's reading, so they are not asked here: a link made under others is made again, and
        /// whole, as its keys were joined under those (<see cref="CodeGraphManifest.LinksAs"/>, <see cref="CodeGraphLinker.Relink"/>).
        /// </summary>
        private bool SameReading(CodeGraphManifest manifest) => manifest.ReadsFilesAs(_versions, _shape.Languages, _shape.Claims);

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
        /// repository's other runs, its side-tasks and its main checkout's own graph, whose extracts are copied as they are reused; and why the graph is
        /// built again whole, where it is.
        /// </summary>
        private (CodeGraphManifest? Manifest, OrchestratorLayout? From, string? Rebuilt, string? SeededFrom) Previous()
        {
            // Read from the disk, whatever this process holds: one that does not read is met by the sync that lists the whole tree.
            var own = _service.ManifestOrNull(_run, out var unread);

            if (unread is not null)
            {
                return (null, null, _request.Rebuild ? Rebuilding : $"its manifest did not read, and a graph is never guessed at: {unread.Cause}", null);
            }

            // Asked to rebuild, the graph keeps nothing it read, and counts what left it all the same.
            if (_request.Rebuild || own is not null)
            {
                return (own, null, _request.Rebuild ? Rebuilding : null, null);
            }

            // The newest graph of the repository's runs, its side-tasks or its main checkout's own: whichever was synced last
            // seeds the first sync, its extracts reused as they are reached. A side-task's graph and a checkout's are held in
            // the one shape every graph's records take, so the same read answers for them. A run whose deletion has begun reads as gone, by the one owner of
            // that (OrchestrationStore.Gone): what its removal under way leaves of its graph seeds nothing. Nor does a run that
            // look, or the read of its graph, cannot tell of: it is never read as one that stands, and never ends this sync - save a place the look could not see past, raised as it came.
            var seed = _service._store.Orchestrators(_request.Repository)
                .Where(Stands)
                .Concat(SideTaskGraphs())
                .Append(CheckoutGraph.LayoutOf(_request.Repository.MainCheckoutRoot))
                .Where(other => !string.Equals(other.GraphDirectory, _run.GraphDirectory, StringComparison.Ordinal))
                .Select(other => (Run: other, Manifest: ReadOrNull(other)))
                .Where(other => other.Manifest is not null)
                .OrderByDescending(other => other.Manifest!.SyncedAt)
                .ThenBy(other => other.Run.Name, StringComparer.Ordinal)
                .FirstOrDefault();

            return seed.Manifest is { } seeded ? (seeded, seed.Run, null, seed.Run.Name) : (null, null, null, null);

            bool Stands(OrchestratorLayout other)
            {
                try
                {
                    return _service._store.Gone(other) is null;
                }
                catch (Exception met) when (KnownCauses.Unplaced(met))
                {
                    return false;
                }
            }
        }

        /// <summary>Every side-task of the repository that holds a graph, in the one layout shape the graph reads.</summary>
        private IEnumerable<Orchestration.OrchestratorLayout> SideTaskGraphs()
        {
            var root = _request.Repository.SideTasksDirectory;

            if (!_service._fileSystem.IsDirectoryOrUnlooked(root))
            {
                return [];
            }

            return _service._fileSystem.EnumerateDirectories(root)
                .Select(directory => Orchestration.OrchestratorLayout.RecordLessGraph(
                    System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(directory)),
                    directory));
        }

        /// <summary>Whether <paramref name="view"/>, an agent's, holds what was bound before a person had the base made again whole (<see cref="CodeGraphManifest.MadeAgain"/>).</summary>
        private bool Outlived(Tree view) => view.View is { } record && (_graph.Base?.Manifest ?? _service.ManifestOrNull(_run)) is { } current && record.MadeAgain != current.MadeAgain;

        /// <summary>Why a graph a step said to rebuild was built again whole.</summary>
        private const string Rebuilding = "the step said rebuild: every file is extracted again";

        /// <summary>
        /// Another run's manifest, where it has one that reads with this build's schema; null where it has none, one that
        /// does not, or one that could not be read at all, which seeds nothing: another run's record never ends this sync.
        /// </summary>
        private CodeGraphManifest? ReadOrNull(OrchestratorLayout other)
        {
            try
            {
                return _service.ManifestOrNull(other);
            }
            catch (Exception met) when (KnownCauses.Unplaced(met))
            {
                return null;
            }
        }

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
            // Of the whole tree one git tells HEAD and what the working files change, in that order, and the index is listed
            // after: a file staged between the two is told as differing, and so is hashed, whatever the index holds by then.
            var head = withHead && paths is not null ? await HeadAsync().ConfigureAwait(false) : null;

            try
            {
                var git = _service._gitClient;
                IReadOnlyList<GitWorkingFile>? atHead = null;

                if (withHead && paths is null)
                {
                    (atHead, head) = await git.ListWorkingFilesAtHeadAsync(_tree, _cancellationToken).ConfigureAwait(false);
                }

                indexed = paths is null ? await git.ListIndexAsync(_tree, _cancellationToken).ConfigureAwait(false) : await git.ListIndexAsync(_tree, paths, _cancellationToken).ConfigureAwait(false);
                working = atHead ?? (paths is null ? await git.ListWorkingFilesAsync(_tree, _cancellationToken).ConfigureAwait(false) : await git.ListWorkingFilesAsync(_tree, paths, _cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ProgramStartException)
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
                    if (DirectoryStands(file.Name.Text, standing) && (_service._fileSystem.IsFileOrUnlooked(Absolute(file.Name.Text)) || ThroughLink(file.Name.Text)))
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
            catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ProgramStartException)
            {
                throw Unlisted(ex);
            }
        }

        /// <summary>
        /// The name of every path whose entry differs between <paramref name="from"/>, the commit the tree's last sync
        /// recorded, and <paramref name="to"/>, the one its HEAD names now; null where git cannot say: either names none, or
        /// the first is no longer held - let go by a clone, or amended and pruned. Whether it is held is asked only of a git
        /// that failed to compare them: one that compared them held both.
        /// </summary>
        private async Task<IReadOnlyList<GitName>?> CommittedBetweenAsync(string? from, string? to)
        {
            if (from is null || to is null)
            {
                return null;
            }

            var git = _service._gitClient;
            Exception uncompared;

            try
            {
                return await git.ListNamesChangedBetweenAsync(_tree, from, to, _cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ProgramStartException)
            {
                uncompared = ex;
            }

            try
            {
                if (await git.ResolveCommitAsync(_tree, from, _cancellationToken).ConfigureAwait(false) is null)
                {
                    return null;
                }
            }
            catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ProgramStartException)
            {
                // A git that cannot say this either is said by what it was first asked.
            }

            throw Unlisted(uncompared);
        }

        /// <summary>The blob git gives each of <paramref name="paths"/>' working files; null for each that was gone when git looked.</summary>
        private async Task<IReadOnlyList<string?>> HashAsync(IReadOnlyList<string> paths)
        {
            try
            {
                return await _service._gitClient.HashWorkingFilesAsync(_tree, paths, _cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is ProgramStartException)
            {
                throw Unlisted(ex);
            }
        }

        /// <summary>
        /// Whether the graph keeps the file git names <paramref name="name"/>: never one of the credential slots or the tool's
        /// own state - what the graph never extracts it never serves - only one the workflow's patterns graph, and only one
        /// this tool can open and keeps (<see cref="Unkept"/>); one of those it cannot is said in <paramref name="unnamed"/>,
        /// and the listing goes on.
        /// </summary>
        private bool Kept(GitName name, IDictionary<string, CodebaseGraphSkipped> unnamed)
        {
            if (!Lists(name.Text, _never, _shape, _service._platform.PathComparison))
            {
                return false;
            }

            var why = !name.IsUtf8 ? "its name is not UTF-8, and this tool opens a file only by a UTF-8 name" : Unkept(name.Text);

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
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
        /// Why the graph keeps no file by the name <paramref name="path"/>, which its patterns may list, or null where it may:
        /// a name its records cannot hold (<see cref="Unnameable"/>), or one no pattern reads (<see cref="GlobPattern.Unread"/>
        /// - a name of white space alone in it), whose being taken by the workflow's <c>include</c> and <c>exclude</c> cannot
        /// be asked. Said of the one file, never a failure of the listing.
        /// </summary>
        internal static string? Unkept(string path)
            => Unnameable(path) ? NoRecordedName
                : GlobPattern.Unread(path) is { } unread
                    ? $"its name is no path a pattern reads ({GlobPattern.Cause(unread)}), so whether the workflow's include and exclude take it cannot be asked"
                    : null;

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
                stands = _service._fileSystem.IsDirectoryOrUnlooked(Absolute(directory));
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
                (ThroughLink(path) ? linked : _service._fileSystem.IsFileOrUnlooked(Absolute(path)) ? there : gone).Add(path);
            }

            return (there, linked, gone);
        }

        /// <summary>
        /// Whether <paramref name="path"/> is a link, or is reached through one along it below the tree: what it leads to is
        /// not the file git names. One whose links lead round to themselves is taken for one - but never one whose walk met a
        /// place it could not see past, a link it could not follow among them, which is raised, naming the place (<see cref="UntoldPathException"/>).
        /// </summary>
        private bool ThroughLink(string path)
        {
            try
            {
                _reached ??= _service._fileSystem.ResolveLinks(_tree);
                return LinkPaths.LeadsElsewhere(_service._fileSystem, _tree, _reached, path, _service._platform.PathComparison) is not null;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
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

                case var extracted when CodeFileStates.Extracted.Contains(extracted, StringComparer.Ordinal):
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

                    // A file read before keeps its generated mark in its why; whether it is left out is the shape's now. One the
                    // graph linked that it now keeps out holds what its resolver bound of it - or bound to nothing, where that
                    // failed - never what its implementation read, which a file kept out holds (CodeGraphTree.Linked): it is
                    // read again.
                    var state = StateOf(claimant, generated: before.Why is not null, _shape);

                    if (state == CodeFileStates.Generated && CodeFileStates.Declares(before.State) && _service._resolvers.Of(claimant.Language) is not null)
                    {
                        return null;
                    }

                    return before with { State = state };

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

        /// <summary>
        /// Whether the extract <paramref name="name"/> is in this run's graph - the one owner of that - copied there from the
        /// run it was seeded from, where it is there and reads: written as every extract is
        /// (<see cref="OrchestrationStore.WriteGraphExtract"/>), whole or not at all, so a reader never finds part of one; one
        /// of that run's that does not read is none, and its file is read again. One a read found not to read and could not
        /// take out (<see cref="Marked"/>) is none, whatever is there: its file is read again, and its extract made again.
        /// </summary>
        private bool Present(string name, OrchestratorLayout? from)
        {
            var own = _run.GraphExtractFile(name);

            if (!Marked.ContainsKey(name) && _service._fileSystem.IsFileOrUnlooked(own))
            {
                return true;
            }

            if (from is null || _service._store.ReadGraphExtract(from.GraphExtractFile(name), out _, out _) is not { } seeded)
            {
                return false;
            }

            Keep(name, seeded);
            return true;
        }

        /// <summary>The extracts a read found not to read and could not take out (<see cref="_marked"/>), listed as first asked.</summary>
        private IReadOnlyDictionary<string, string> Marked => _marked ??= _service._store.GraphExtractsUnread(_run);

        /// <summary>
        /// Writes the extract <paramref name="name"/> into the run's graph - every extract a sync writes, written here - and
        /// takes out its mark where a read left one (<see cref="Marked"/>): it is made again.
        /// </summary>
        private void Keep(string name, CodeGraphStoredExtract stored) => Keep([(name, stored)]);

        /// <summary>
        /// Writes each of <paramref name="extracts"/> as <see cref="Keep(string, CodeGraphStoredExtract)"/> does one, no two of one name, side by side: making the text of one, and packing it, is all the work, and it is of that one alone.
        /// </summary>
        private void Keep(IReadOnlyList<(string Name, CodeGraphStoredExtract Stored)> extracts)
        {
            _ = SideBySide.Each(extracts, extract =>
            {
                var file = _run.GraphExtractFile(extract.Name);
                _service._fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
                _service._store.WriteGraphExtract(file, extract.Stored);
                return true;
            }, _cancellationToken);

            foreach (var (name, _) in extracts)
            {
                Work.Step();

                if (Marked.ContainsKey(name))
                {
                    _service._store.ClearGraphExtractUnread(_run, name);
                }
            }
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
        /// <param name="files">The files, each with its blob.</param>
        /// <param name="now">Whether each extract is made now; false where one a resolver makes itself is left to it (<see cref="_owed"/>).</param>
        private async Task<IReadOnlyList<(string Path, CodeGraphFileEntry Entry)>> ReadAsync(IReadOnlyList<(string Path, string Blob)> files, bool now = false)
        {
            now |= _graph.ReadsEvery;
            var read = new ConcurrentBag<(string Path, string Blob, CodeGraphFileEntry Entry, CodeGraphStoredExtract? Stored, FileStanding? Seen)>();
            var options = new ParallelOptions { MaxDegreeOfParallelism = ReadTogether, CancellationToken = _cancellationToken };

            // One file is no progress to show.
            using (var progress = files.Count > 1 ? CallProgress.Current?.Begin(new WorkUnderWay("reading the codebase", Unit: "file", Done: 0, Total: files.Count)) : null)
            {
                await Parallel.ForEachAsync(files, options, async (file, token) =>
                {
                    var (entry, stored, seen) = await ReadOneAsync(file.Path, file.Blob, now, token).ConfigureAwait(false);
                    read.Add((file.Path, file.Blob, entry, stored, seen));
                    progress?.One();
                }).ConfigureAwait(false);
            }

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
                _owed.TryRemove(file.Path, out _);

                // A file read again that keeps nothing - read before the settings were known as one they now leave untold, or
                // written while read - holds no extract of an earlier read of this sync's: it is linked as holding none.
                if (moved.Contains(file.Path))
                {
                    _read.TryRemove(file.Path, out _);
                    entries.Add((file.Path, new CodeGraphFileEntry(file.Blob, CodeFileStates.Unreadable, 0) { Why = CodeFileDecoding.ChangedWhileRead.Why }));
                    continue;
                }

                if (file.Stored is { } stored)
                {
                    Keep(file.Entry.Extract!, stored);
                    _read[file.Path] = stored.Extract;
                    _extracted++;
                }
                else if (file.Entry.Extract is { } owed)
                {
                    _read.TryRemove(file.Path, out _);
                    _owed[file.Path] = (file.Blob, owed, file.Seen!);
                    _extracted++;
                }
                else
                {
                    _read.TryRemove(file.Path, out _);
                }

                entries.Add((file.Path, file.Entry));
            }

            return entries;
        }

        /// <summary>
        /// Whether the tree lists each of <paramref name="files"/>, by their full paths, by the blob <paramref name="entries"/> hold
        /// still, and each stands after that listing as it was seen: what holds this sync's own reads (<see cref="ReadAsync"/>),
        /// of those a resolver's toolchain made.
        /// </summary>
        private async Task<bool> ListedStillAsync(EntryMap entries, IReadOnlyList<(string Path, FileStanding? Seen)> files)
        {
            var read = files.Select(file => (Path: PathContainment.Forward(Path.GetRelativePath(_tree, file.Path)), file.Seen)).ToList();

            if (read.Any(file => file.Seen is null))
            {
                return false;
            }

            var now = (await ListingOf(_listedWhole && read.Count > ListedWholePast ? null : [.. read.Select(file => file.Path)], withHead: false).ConfigureAwait(false)).Files;
            return read.All(file => now.GetValueOrDefault(file.Path) is { Link: false, Submodule: false } listed && entries.TryGetValue(file.Path, out var entry) && listed.Blob == entry.Blob && StandsAsSeen(file.Path, file.Seen!));
        }

        /// <summary>
        /// The settings a file is read with (<see cref="CodeGraphSettings"/>): those the tree's configurations gave the view the
        /// sync's request reads (<see cref="ViewOf"/>) as this process last linked it, until this sync links it and knows them as
        /// they stand now, when every file read with others is read again (<see cref="LinkAsync"/>); none where the process
        /// linked it not - a sync reads no extract of the records but through its link, which tells them.
        /// </summary>
        private CodeGraphSettings Settings => _settings ??= _service.ViewOf(_run, _request.Agent, _cancellationToken)?.Held?.Settings ?? CodeGraphSettings.None;

        /// <summary>
        /// Whether the file at <paramref name="path"/>, which <paramref name="entry"/> holds an extract of, was read otherwise
        /// than the tree reads it now (<see cref="LinkAsync"/>'s look at it): with other settings than <paramref name="settings"/> give it - one a
        /// configuration that is untold now governs among them -, or by another reading than the tree's now. A file a resolver
        /// binds this sync (<paramref name="resolved"/>) holds its binding's extract, whose key names what bound it
        /// (<see cref="ICodeGraphResolver.BindAsync"/>), never the reading's: it is read again where the tree's reading cannot be
        /// had alone, so it is unreadable with why as every other file of the reading's languages is - one bound before and one
        /// bound to nothing alike -, never left holding what it was bound to. Every other - generated code the graph keeps out
        /// among them - is read again where the reading's key is not the one its extract holds.
        /// </summary>
        /// <param name="path">The file's path.</param>
        /// <param name="entry">Its entry.</param>
        /// <param name="reader">The implementation of its language.</param>
        /// <param name="resolved">Whether a resolver binds it this sync.</param>
        /// <param name="settings">The settings the tree gives its files now.</param>
        private bool ReadElse(string path, CodeGraphFileEntry entry, ICodeGraphExtractor reader, bool resolved, CodeGraphSettings settings)
        {
            var (_, read, untold, _) = _readings.Of(reader, path);

            if (resolved && untold is not null)
            {
                return true;
            }

            // Of a file read in a character set, the one its builds name now: every other is what its bytes alone say.
            if (entry.Charset is { } charset && _readings.CharsetOf([reader.Language])?.Invoke()?.Name != charset)
            {
                return true;
            }

            var key = resolved ? null : CodeGraphReadings.KeyIn(read, entry.Charset);
            return (reader.Takes.Count > 0 || key is not null)
                && (settings.UntoldFor(path, reader.Takes) is not null || CodeGraphReadings.Digest(settings.For(path, reader.Takes).Digest, [], key) != CodeGraphReadings.Read(entry.Settings));
        }

        /// <summary>
        /// Whether every reading of <paramref name="readings"/>, the key of each a tree's files were read by
        /// (<see cref="Tree.Readings"/>, <see cref="CodeGraphManifest.Readings"/>), is the tree's still, each asked of its
        /// resolver once this sync; not where they are not known, as of a manifest of a build that recorded none.
        /// </summary>
        private async Task<bool> SameReadingsAsync(IReadOnlyDictionary<string, string>? readings)
        {
            if (readings is not { } before)
            {
                return false;
            }

            foreach (var (language, key) in before)
            {
                if (await _readings.KeyAsync(language, _cancellationToken).ConfigureAwait(false) != key)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// One file read, whatever its size, by the core's rules first - its bytes streamed into its text, binary or
        /// undecodable, gone since it was listed - and then by the implementation that claims it, whose extract is completed
        /// with every node's digest: its entry, the extract to store once its blob is confirmed, and how the file stood when
        /// it was read, where its bytes decided its entry.
        /// </summary>
        /// <param name="path">The file's path.</param>
        /// <param name="blob">Its blob.</param>
        /// <param name="now">Whether its extract is made now, though a resolver makes one itself (<see cref="_owed"/>).</param>
        /// <param name="token">Stops the read.</param>
        private async Task<(CodeGraphFileEntry Entry, CodeGraphStoredExtract? Stored, FileStanding? Seen)> ReadOneAsync(string path, string blob, bool now, CancellationToken token)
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

                decoded = await CodeFileText.DecodeAsync(_service._fileSystem, absolute, standing.Length, token, _service.CharsetOf(_readings, path, _shape)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return (new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, 0) { Why = "it was gone when it was read" }, null, null);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
                await _service.ReadyAsync(_readings, [path], _shape, token).ConfigureAwait(false);
                var read = _service.Read(path, blob, decoded, standing.Length, _shape, standing.Written, Settings, _readings, leave: !now);

                if (read.Untold is { } untold)
                {
                    _untoldRead[path] = (blob, read.Entry.Why, untold.Takes, untold.By);
                }
                else
                {
                    _untoldRead.TryRemove(path, out _);
                }

                return (read.Entry, read.Stored, read.Settled ? standing : null);
            }
        }

        /// <summary>
        /// Links every file of <paramref name="entries"/>. Where they were made from the very entries <paramref name="from"/>
        /// linked, from what it linked by the paths the sync changed alone (<see cref="ChangedMap{TValue}"/>) - each other file
        /// the very one its link was given, never looked at; else each file looked at, one <paramref name="from"/> held alike
        /// given as the very file it was. Each other extract is taken from this sync's reads or read back, one that does not
        /// read made again from its file - said only where that gives none either - and a generated file's left out under
        /// <c>exclude</c>. Once every extract is at hand, the settings the tree's configurations give its files are known as
        /// they stand (<see cref="CodeGraphSettings"/>) - <paramref name="from"/>'s changed by the paths whose file or entry
        /// the sync wrote alone (<see cref="CodeGraphSettings.With"/>) where it follows them, else made of every file; what a
        /// file that may give them the graph could not give to an implementation gives untold (<see cref="UntoldGiver"/>) -
        /// and each file read with other settings than those - a file kept whose configuration changed, one read before they
        /// were known, one a configuration that is untold governs, one read as one whose settings were untold that they leave
        /// otherwise - is read again with them: where they are the very settings <paramref name="from"/>'s files were read
        /// with, each file whose entry the sync wrote is looked at alone, the rest read with them already; every file
        /// otherwise, for a configuration that moved moves what every file of its kind is read with, wherever it stands
        /// (<see cref="FileSettings.Anywhere"/>). The generators each project runs are told per change from what
        /// <paramref name="from"/>'s telling answered where it is this tree's (<see cref="GeneratingAsync"/>): each file not the very
        /// one it held, and each project whose record moved since that telling, as its resolver finds it
        /// (<see cref="CodeGraphGenerating.Told"/>) - every project of a resolver that failed this sync, or where no telling of
        /// this tree is followed. The link is made again from <paramref name="from"/>'s by the files not
        /// the very ones it was given alone (<see cref="CodeGraphLinker.RelinkChange"/>) where it follows them; from every file
        /// otherwise. The settings it answers are those of its files as they stand - none where a file's moved after the
        /// files were read with them, so the next sync makes them of every file and looks at each.
        /// </summary>
        private async Task<LinkMade> LinkAsync(EntryMap entries, Tree? from, IReadOnlyDictionary<string, string>? failed = null, ResolverPreparation? preparation = null)
        {
            // Once an extract was met that does not read, every one is read, and nothing is followed: which others do not is not known.
            var every = _graph.ReadsEvery;
            from = every ? null : from;

            // What from linked, where these entries were made from its very entries: its files changed at the paths the sync
            // changed alone, each other the very file its link was given.
            var follows = Follows(entries, from);
            var files = new ChangedMap<CodeGraphFile>(from?.Files ?? NoFiles, ReferenceEqualityComparer.Instance);
            var toMake = new List<(string Path, string Blob)>();

            // Each extract there that does not read, with why: made again from its file, and said only where that gives none.
            var unread = new List<(string Path, string Name, string Why)>();

            IEnumerable<(string Path, CodeGraphFileEntry? Entry)> taken = follows
                ? [.. entries.Changes.Select(change => (change.Path, change.After))]
                : Work.Each(entries).Select(entry => (entry.Key, (CodeGraphFileEntry?)entry.Value));

            foreach (var (path, entry) in taken)
            {
                if (entry is null)
                {
                    files.Remove(path);
                    continue;
                }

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

                // Read from the disk where it is first asked, but the one this sync read of the file.
                if (_read.TryGetValue(path, out var read) || !every)
                {
                    files[path] = Linked(path, entry, _graph.Extracts, read, Making(path, entry));
                    continue;
                }

                string? why = null;

                if (ExtractOrNull(name, path, out why)?.Extract is not { } extract)
                {
                    toMake.Add((path, entry.Blob!));

                    if (why is not null)
                    {
                        unread.Add((path, name, why));
                    }

                    continue;
                }

                files[path] = Linked(path, entry, _graph.Extracts, extract);
            }

            // Each file of a link it does not follow the entries do not hold is taken out: each of that link's looked at.
            if (!follows && from?.Files is { } linkedBefore)
            {
                foreach (var path in Work.Each(linkedBefore.Keys))
                {
                    if (!entries.ContainsKey(path))
                    {
                        files.Remove(path);
                    }
                }
            }

            await MadeAsync(toMake).ConfigureAwait(false);

            // An extract that did not read is a defect said - but where its file, made again, gave one, nothing of it is left
            // to say: it is said where its file gives none either, with both whys.
            foreach (var (path, name, why) in unread.Where(file => !_read.ContainsKey(file.Path)))
            {
                var made = entries[path];
                _service._output.Warn("graph", $"'{_run.GraphExtractFile(name)}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {why}. It was made again from '{path}', which gives none either: {made.Why ?? made.State}.");
            }

            // A file that may give settings the graph could not give to an implementation gives what is untold, never none.
            var settings = follows && from!.Settings is { } given
                ? Settled(given)
                : CodeGraphSettings.Of(
                    Work.Each(files).Where(file => GivesSettings(file.Value.Language)).Select(file => (file.Key, file.Value.Extract)),
                    [.. Work.Each(entries).Select(entry => _service.UntoldGiver(entry.Key, entry.Value, _shape)).OfType<UntoldSettings>()]);
            var unsettled = new List<(string Path, string Blob)>();
            _settings = settings;

            // Each file read with other settings than those the tree gives it now - one a configuration that is untold now governs
            // among them - or by another reading than the tree's now, and each read before as one whose settings were untold,
            // where that is not what it is now: where they are the very settings the files it follows were read with, and each
            // reading it was read by is the tree's still, each file whose entry this sync wrote alone.
            var readSame = follows && ReferenceEquals(settings, from!.Settings) && await SameReadingsAsync(from.Readings).ConfigureAwait(false);
            var looked = readSame
                ? entries.Written.Union(_untoldRead.Keys, StringComparer.Ordinal).ToList()
                : [.. Work.Each(entries.Keys)];

            // The readings of the languages of the files looked at, each asked once.
            await _readings.ReadyAsync(
                looked.Select(path => (Extractor: entries.TryGetValue(path, out var entry) && entry.Language is { } language ? _service._extractors.Find(language) : null, Path: path))
                    .Where(file => file.Extractor is not null).Select(file => (file.Extractor!, file.Path)),
                _cancellationToken).ConfigureAwait(false);

            foreach (var path in looked)
            {
                if (!entries.TryGetValue(path, out var entry))
                {
                    continue;
                }

                if (entry.Extract is not null && entry.Language is { } language && _service._extractors.Find(language) is { } reader
                    && ReadElse(path, entry, reader, _service._resolvers.Of(language) is not null && CodeGraphTree.LinkedBy(entry) is not null, settings))
                {
                    unsettled.Add((path, entry.Blob!));
                }
                else if (_untoldRead.TryGetValue(path, out var was) && was.Blob == entry.Blob && was.Why == entry.Why
                    && settings.UntoldFor(path, was.Takes) is var now && (now?.Path, now?.Why) != (was.By.Path, was.By.Why))
                {
                    unsettled.Add((path, entry.Blob!));
                }
            }

            await MadeAsync(unsettled).ConfigureAwait(false);
            _linkedReadings = readSame && from!.Readings is { } before
                ? before.Concat(_readings.Keys()).GroupBy(reading => reading.Key, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.Ordinal)
                : _readings.Keys();

            // A resolver is told the change of the tree the link follows, whichever process bound that: what the resolver keeps
            // of a tree says which it stands for.
            var unbound = await BindAsync(entries, files, follows, Before(from), failed, preparation, OwedAsync).ConfigureAwait(false);

            // What changed since the telling it follows - this tree's own, never another's, whose projects' builds read their own
            // restores: each file not the very one it held, and each it held that is gone. A resolver that failed this sync tells
            // every project (unbound): what its projects read outside the tree was not read again.
            // Where the link follows the tree's own last, linked in this process, which holds each resolver's telling
            // (Tree.Generated) - never where a view's first sync follows the base's link, or a process the lookups another left - a telling of every project, a failed resolver's, one after a telling that
            // failed or one its resolver cannot follow, is a whole fallback, said with why.
            var told = from is { Files: not null } && from.Path == _tree ? from.Generated : _untold;
            var generated = await _service.GeneratingAsync(
                files,
                entries.ToImmutable(),
                told,
                told is null ? [] : files.Changed,
                unbound,
                _tree,
                _run,
                _view,
                _cancellationToken,
                entries.LinkedFiles,
                beneath: from is { Linked: null } ? from.Lookups : null,
                whole: told is not null && (follows || ReferenceEquals(told, _untold)) ? (language, why) => Whole(language, WholeTold, why) : null).ConfigureAwait(false);

            // Made again from the link it follows, or the lookups of one, by the files not the very ones that was given alone - each come or
            // changed, each gone - or from every file.
            var changes = files.Changes.ToList();
            var root = _service.RootOf(_tree);
            var settled = ReferenceEquals(Settled(settings), settings) ? settings : null;

            if (from is { Linked: null, Lookups: not null })
            {
                if (_service.MovingFrom(_run, from, files, path => files.GetValueOrDefault(path), files.Changed, root, _shape.KeyNaming, _cancellationToken) is { } moving)
                {
                    _found = moving.Patch.Resolved;
                    return new(files.ToImmutable(), null, moving, from, settled, generated);
                }

                from = null;
                follows = false;
            }

            // The base's is made as its lookups are written (WriteLookups), once the manifest they are of stands: none of it is held for a link made from it in this process.
            if (_view == BaseView && from?.Linked is null)
            {
                // Told as it is made: what a link let go of before it found is not this one's.
                _found = null;
                return new(files.ToImmutable(), null, null, from, settled, generated);
            }

            var linked = follows && from!.Linked is { Memory: not null } previous
                ? CodeGraphLinker.RelinkChange(previous, [.. changes.Where(change => change.After is not null).Select(change => change.After!)], [.. changes.Where(change => change.After is null).Select(change => change.Path)], root, _shape.KeyNaming)
                : from?.Linked is { } other ? CodeGraphLinker.Relink(other, [.. files.Values], root, _shape.KeyNaming)
                : CodeGraphLinker.Whole([.. files.Values], root, _shape.KeyNaming, indexed: false);
            _found = linked.References;

            // The settings of the files as they stand: those they were read with, where no file's moved since.
            return new(files.ToImmutable(), linked, null, from, settled, generated);

            // Each file read while linking: counted as read, and no longer as kept.
            async Task MadeAsync(IReadOnlyList<(string Path, string Blob)> toRead, bool now = false)
            {
                foreach (var (path, made) in await ReadAsync(toRead, now).ConfigureAwait(false))
                {
                    entries[path] = made;

                    if (_reusedPaths.Remove(path))
                    {
                        _reused--;
                    }

                    files[path] = Linked(path, made, _graph.Extracts, _read.GetValueOrDefault(path), Making(path, made));
                }
            }

            // Each extract still owed, made now as any other is.
            async Task OwedAsync()
            {
                await MadeAsync(TakeOwed(entries), now: true).ConfigureAwait(false);
            }

            // The settings of the files as they stand, from those of the files as they stood before this sync wrote any: changed
            // by each path whose file or entry it wrote, alone. The extract of one whose language gives none is not asked for: a resolver may not have made it yet.
            CodeGraphSettings Settled(CodeGraphSettings basis)
                => basis.With([.. files.Written.Union(entries.Written, StringComparer.Ordinal).Select(path => (
                    path,
                    files.TryGetValue(path, out var file) && GivesSettings(file.Language) ? file.Extract : null,
                    entries.TryGetValue(path, out var entry) ? _service.UntoldGiver(path, entry, _shape) : null))]);
        }

        /// <summary>Each file of <paramref name="entries"/> whose extract is owed still (<see cref="_owed"/>), in order, none owed after: read again, and counted then.</summary>
        private List<(string Path, string Blob)> TakeOwed(EntryMap entries)
        {
            List<(string Path, string Blob)> owed = [.. Work.Each(_owed).Where(file => entries.TryGetValue(file.Key, out var entry) && entry.Extract == file.Value.Name)
                .Select(file => (file.Key, file.Value.Blob)).OrderBy(file => file.Key, StringComparer.Ordinal)];
            _extracted -= owed.Count;
            _owed.Clear();
            return owed;
        }

        /// <summary>What makes the extract <paramref name="entry"/> names of the file at <paramref name="path"/> where it is owed (<see cref="_owed"/>); null where it is not.</summary>
        private Func<FileExtract>? Making(string path, CodeGraphFileEntry entry)
            => _owed.TryGetValue(path, out var owed) && owed.Name == entry.Extract ? () => Owed(path, owed.Name, owed.Blob, owed.Seen) : null;

        /// <summary>
        /// The extract <paramref name="name"/> of the file at <paramref name="path"/>, asked for before a resolver gave its own: made as the sync's
        /// reading of the file would have made it, and kept. One of a file that no longer stands as it was read is there no more, as one taken off the disk is.
        /// </summary>
        /// <exception cref="CodeGraphExtractUnreadException">The file moved since, or gives none.</exception>
        private FileExtract Owed(string path, string name, string blob, FileStanding seen)
        {
            lock (_making)
            {
                if (!_owed.ContainsKey(path))
                {
                    return ExtractOrNull(name, path, out _)?.Extract ?? throw new CodeGraphExtractUnreadException(path, name);
                }

                try
                {
                    var bytes = _service._fileSystem.ReadAllBytes(Absolute(path));

                    if (StandsAsSeen(path, seen)
                        && _service.Read(path, blob, CodeFileText.Decode(bytes, _service.CharsetOf(_readings, path, _shape)), bytes.LongLength, _shape, seen.Written, Settings, _readings).Stored is { } stored)
                    {
                        Keep(name, stored);
                        _owed.TryRemove(path, out _);
                        return stored.Extract;
                    }
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    // It is gone, or is held: what asked begins again with every extract read.
                }

                throw new CodeGraphExtractUnreadException(path, name);
            }
        }

        /// <summary>Whether the implementation of <paramref name="language"/> gives settings (<see cref="ICodeGraphExtractor.Gives"/>): the extracts of its files alone are read to know them.</summary>
        private bool GivesSettings(string? language) => language is not null && _service._extractors.Find(language) is { Gives.Count: > 0 };

        /// <summary>What a sync's link made (<see cref="LinkAsync"/>).</summary>
        /// <param name="Files">Each file as it was linked.</param>
        /// <param name="Linked">The link, where every file was linked, or one this process holds was made again; null where a change of a tree's lookups was, and of the base where it is linked as its lookups are written.</param>
        /// <param name="Moving">What the change moved of those lookups; null where none did.</param>
        /// <param name="From">The tree it follows; null where it follows none.</param>
        /// <param name="Settings">The settings its files' configurations give, where each was read with them.</param>
        /// <param name="Generated">What each resolver's telling of the generators answered.</param>
        private sealed record LinkMade(ImmutableSortedDictionary<string, CodeGraphFile> Files, CodeGraphLinked? Linked, LinkMoving? Moving, Tree? From, CodeGraphSettings? Settings, IReadOnlyDictionary<string, CodeGraphGenerated> Generated);

        /// <summary>
        /// Binds the tree's files by each language's resolver, through the one way a tree is bound (<see cref="CodeGraphResolvers.BindAsync"/>):
        /// the projects each reads prepared once in this sync (<see cref="ResolverPreparation"/>), and each file of its language
        /// whose bound extract is not the one its entry names given it - written once under the extracts, named by the tag the
        /// resolver gives it - and linked by it; a file it could not bind is bound to nothing with why, never linked by a name.
        /// The very extract a file holds handed back keeps the very file, so the link it follows finds no change of it. A
        /// resolver whose judgement whether its reading moved failed (<paramref name="failed"/>) is not asked: each file of its
        /// language is bound to nothing with what it said (<see cref="CodeGraphResolvers.Unbound"/>), and what each project's own
        /// code reaches let go and tagged so, bound again at the next sync (<see cref="CodeGraphResolvers.Failing"/>). Which files each binds is
        /// read off what the entries carry (<see cref="EntryMap.LinkedFiles"/>), never by a look at every entry. Where the link
        /// follows the tree's last one, each resolver is told the change (<see cref="CodeGraphTree.Changed"/>) - each path whose
        /// entry or file the sync wrote, those an earlier resolver's binding wrote among them - and each file it does not answer
        /// keeps the binding that link holds, so the work is the change's and what its keys moved, never a look at every file.
        /// </summary>
        /// <param name="entries">Every file the tree keeps now.</param>
        /// <param name="files">Each file as it is linked, by its path.</param>
        /// <param name="follows">Whether the link follows the tree's last one, whose files <paramref name="files"/> began as.</param>
        /// <param name="before">How the tree was when it was last bound (<see cref="CodeGraphTree.Before"/>); null where none is known.</param>
        /// <param name="failed">What a resolver's judgement whether its reading moved said where it failed, by its language.</param>
        /// <param name="preparation">The sync's preparation, holding the judgement whether each resolver's reading moved where the sync asked it; a new one where none is given.</param>
        /// <param name="owedAsync">Makes each extract left to a resolver (<see cref="_owed"/>), many at once, where that failed: its files are bound to nothing with what each holds.</param>
        /// <returns>The languages whose resolver failed as it judged or bound the tree (<see cref="CodeGraphBinding.Failed"/>), whose projects' generators are told whole.</returns>
        private async Task<IReadOnlySet<string>> BindAsync(EntryMap entries, ChangedMap<CodeGraphFile> files, bool follows, CodeGraphBefore? before, IReadOnlyDictionary<string, string>? failed, ResolverPreparation? preparation, Func<Task> owedAsync)
        {
            preparation ??= _service._resolvers.Preparation();
            var unbound = new HashSet<string>(StringComparer.Ordinal);

            foreach (var resolver in _service._resolvers.All)
            {
                var tree = TreeOf(resolver, entries, follows ? entries.Written.Union(files.Written, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal) : null) with { Before = before, HeldAsync = owedAsync, IsLeft = _owed.ContainsKey };
                Func<string, FileExtract?> held = path => files.TryGetValue(path, out var file) ? file.Extract : null;
                var why = failed?.GetValueOrDefault(resolver.Language);

                // The name of each extract kept as the resolver was done with its file, while it bound the others.
                var taken = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

                // Listed before the threads that bind ask it.
                _ = Marked;

                if (why is not null)
                {
                    await owedAsync().ConfigureAwait(false);
                }

                using var progress = CallProgress.Current?.Begin(new WorkUnderWay("references being bound", resolver.Language));

                var binding = why is not null
                    ? CodeGraphResolvers.Failing(resolver, tree, held, why)
                    : await _service._resolvers.BindAsync(resolver, tree, held, preparation, _cancellationToken, Taken).UnwoundAsync().ConfigureAwait(false);

                if (binding.Failed is not null)
                {
                    unbound.Add(resolver.Language);
                }

                SayJudged(preparation);

                if (binding.Whole is { } whole)
                {
                    Whole(resolver.Language, WholeBound, whole);
                }

                // Said as every tree says a reason: no note names where this one stands, by whichever path a program told it.
                var spelt = binding.Anew.Count == 0 ? null : CodeGraphTreeRoot.Spelling(_service._fileSystem, _tree, tree.Place);

                foreach (var anew in binding.Anew)
                {
                    Note(ResolvedAnew(_run, _view, PathsInText.FromRoot(spelt?.Invoke(anew) ?? anew, _tree, tree.Place, PathCase.Nearest(_service._fileSystem, _tree))));
                }

                // Each file bound to another thing than it was, with the name its extract is kept by now: written all together, then taken by the entries.
                var bound = new List<(string Path, CodeGraphFileEntry Entry, FileExtract? Extract)>(binding.Files.Count);
                var written = new List<(string Name, CodeGraphStoredExtract Stored)>();

                foreach (var (path, file) in binding.Files)
                {
                    Work.Step();

                    var entry = entries[path];

                    // One written while the resolver failed, found so as its extract was made after all, is read by the next sync.
                    if (entry.Extract is null)
                    {
                        continue;
                    }

                    // A file a resolver binds is of a language it binds, each of which an implementation reads: the service refuses a resolver of one none does (Readable).
                    var (name, tag) = NameOf(path, entry, file);

                    if (name != entry.Extract)
                    {
                        if (file.Kept?.Name != name)
                        {
                            written.Add((name, StoredOf(path, entry, file, tag)));
                        }

                        entry = entry with { Extract = name, Settings = tag };
                    }

                    // One kept as it was bound is read back where it is asked, never held from here.
                    bound.Add((path, entry, file.Kept is null ? file.Extract : null));
                    file.Kept?.LetGo();
                }

                Keep(written);

                foreach (var (path, entry, extract) in bound)
                {
                    Work.Step();

                    // The extract the entry named until now - one this sync's read wrote among them, which no record
                    // names - is dropped by the entry's write over it (EntryMap).
                    if (entries[path].Extract != entry.Extract)
                    {
                        entries[path] = entry;

                        if (extract is null)
                        {
                            _read.TryRemove(path, out _);
                        }
                        else
                        {
                            _read[path] = extract;
                        }
                    }

                    if (extract is null)
                    {
                        files[path] = Linked(path, entry, _graph.Extracts);
                        _owed.TryRemove(path, out _);
                        continue;
                    }

                    // The very extract it holds handed back keeps the very file, so nothing it is linked by moves: never one left to the resolver.
                    if (_owed.ContainsKey(path) || !files.TryGetValue(path, out var had) || !ReferenceEquals(had.Extract, extract))
                    {
                        files[path] = Linked(path, entry, _graph.Extracts, extract);
                    }

                    // Its extract is at hand from here on: a link made again in this sync, over another process's manifest, tells it as it stands.
                    _owed.TryRemove(path, out _);
                }

                // One kept that no entry came to name - its resolver failed after, or answered the file otherwise - is dropped.
                foreach (var (path, name) in taken)
                {
                    Work.Step();

                    if (entries.GetValueOrDefault(path)?.Extract != name)
                    {
                        _graph.Dropped(path, name);
                    }
                }

                // Each project whose own code it bound: the extract its implementation read, with what that code reaches, named by
                // what it was read with and the resolver's tag of it alike (CodeGraphReadings.WithBuilt).
                foreach (var (path, project) in binding.Projects)
                {
                    Work.Step();

                    var entry = entries[path];

                    if (entry.Extract is null || entry.Language is not { } language || _service._extractors.Find(language) is not { } reader)
                    {
                        continue;
                    }

                    var settings = CodeGraphReadings.WithBuilt(entry.Settings, project.Tag);
                    var name = CodeGraphIds.ExtractName(entry.Blob!, path, language, reader.Version, settings);

                    if (name != entry.Extract)
                    {
                        Keep(name, new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, language, reader.Version, entry.Blob!, path, entry.Lines ?? 1, project.Extract) { Settings = settings });
                        entries[path] = entry = entry with { Extract = name, Settings = settings };
                        _read[path] = project.Extract;
                    }

                    if (!files.TryGetValue(path, out var had) || !ReferenceEquals(had.Extract, project.Extract))
                    {
                        files[path] = Linked(path, entry, _graph.Extracts, project.Extract);
                    }
                }

                // Keeps the extract of a file the resolver is done with by the name its entry comes to give it.
                CodeGraphBoundFile Taken(string path, CodeGraphBoundFile file)
                {
                    if (tree.Entries[path] is not { Extract: not null } entry)
                    {
                        return file;
                    }

                    var (name, tag) = NameOf(path, entry, file);

                    if (name != entry.Extract)
                    {
                        taken[path] = name;
                        Keep(name, StoredOf(path, entry, file, tag));
                    }

                    return file.KeptAs(_graph.Extracts.Of(path, name));
                }
            }

            return unbound;

            // The name and the settings of what a resolver bound the file at path to. A file a resolver binds is of a language it binds, each of which an
            // implementation reads: the service refuses a resolver of one none does (Readable).
            (string Name, string? Tag) NameOf(string path, CodeGraphFileEntry entry, CodeGraphBoundFile file)
            {
                var extractor = _service._extractors.Find(entry.Language!)!;
                var tag = CodeGraphReadings.WithBound(entry.Settings, file.Tag, extractor.Takes.Count > 0);
                return (CodeGraphIds.ExtractName(entry.Blob!, path, extractor.Language, extractor.Version, tag), tag);
            }

            CodeGraphStoredExtract StoredOf(string path, CodeGraphFileEntry entry, CodeGraphBoundFile file, string? tag)
            {
                var extractor = _service._extractors.Find(entry.Language!)!;
                return new(CodeGraphManifest.CurrentSchema, extractor.Language, extractor.Version, entry.Blob!, path, entry.Lines ?? 1, file.Extract) { Settings = tag };
            }
        }

        /// <summary>
        /// Whether what a resolver's toolchain read for the tree moved where no file's entry shows it, or a file holds a binding a
        /// failure gave (<see cref="CodeGraphResolvers.MovedAsync"/>): a resolver whose judgement failed is moved, what it said put in
        /// <paramref name="failed"/> by its language.
        /// </summary>
        /// <param name="entries">Every file the tree keeps now.</param>
        /// <param name="from">The tree whose link the sync's would follow, where this process holds one: where the entries were made from its very entries, each resolver is told the change (<see cref="CodeGraphTree.Changed"/>) - each path the sync wrote - as its bind is (<see cref="TreeOf"/>).</param>
        /// <param name="failed">Where what a judgement that failed said is put, by the resolver's language.</param>
        /// <param name="preparation">The sync's preparation, which keeps each judgement for the link's bind.</param>
        private async Task<bool> ResolvedMovedAsync(EntryMap entries, Tree? from, Dictionary<string, string> failed, ResolverPreparation preparation)
        {
            var changed = Follows(entries, from) ? entries.Written.ToHashSet(StringComparer.Ordinal) : null;

            foreach (var resolver in _service._resolvers.All)
            {
                var (moved, why) = await CodeGraphResolvers.MovedAsync(resolver, TreeOf(resolver, entries, changed), preparation, _cancellationToken).ConfigureAwait(false);
                SayJudged(preparation);

                if (moved)
                {
                    if (why is not null)
                    {
                        failed[resolver.Language] = why;
                    }

                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// How the tree was when it was last bound: as <paramref name="from"/>, a tree this process linked, holds it; else as
        /// the records the sync started from do (<see cref="_bound"/>), each extract read as it is asked of. A view's link may
        /// follow the main checkout's tree, as its first sync in a process does, while its records were bound since: it is held
        /// to its records then. Null where it started from none.
        /// </summary>
        private CodeGraphBefore? Before(Tree? from)
            => from is { Files: { } held } && (_view == BaseView || _bound.Entries is null || ReferenceEquals(from.Entries, _bound.Entries)) ? new CodeGraphBefore(from.Entries, path => held.GetValueOrDefault(path)?.Extract)
                : _bound is var (entries, run) && entries is not null
                    ? new CodeGraphBefore(entries, path => entries.GetValueOrDefault(path)?.Extract is { } name ? _service.ExtractOrNull(run, name, path, out _)?.Extract : null)
                    : null;

        /// <summary>The entries of the records the sync started from, and the run whose they are: a manifest's or a view's, whose files were bound together; none for a rebuild, or where it started from none.</summary>
        private (IReadOnlyDictionary<string, CodeGraphFileEntry>? Entries, OrchestratorLayout Run) _bound;

        /// <summary>Whether a link of <paramref name="entries"/> follows <paramref name="from"/>'s: they were made from its very entries, and it holds the files its link was given.</summary>
        private static bool Follows(EntryMap entries, Tree? from) => from is { Files: not null } && ReferenceEquals(entries.From, from.Entries);

        /// <summary>
        /// The tree <paramref name="resolver"/> judges and binds of <paramref name="entries"/>: the entries as they stand, one map
        /// that shares what is not changed after it with the sync's - never a copy - told <paramref name="changed"/> as its change
        /// since the entries they were made from (<see cref="CodeGraphTree.Since"/>), with the digest of those
        /// (<see cref="CodeGraphTree.SinceDigest"/>), where the link follows those - what a failure of the resolver left unbound
        /// put in it (<see cref="CodeGraphTree.Following"/>), so it is bound again.
        /// </summary>
        private CodeGraphTree TreeOf(ICodeGraphResolver resolver, EntryMap entries, IReadOnlySet<string>? changed)
        {
            var tree = new CodeGraphTree(_tree, ResolvedPlace(_run, _view, resolver), entries.ToImmutable())
            {
                LinkedFiles = entries.LinkedFiles,
                ListedStillAsync = (files, _) => ListedStillAsync(entries, files),
                MadeFrom = _request.Rebuild ? null
                    : _view != BaseView ? FromBase(_run, resolver)
                    : _bound is { Entries: not null, Run: { } from } && !ReferenceEquals(from, _run) ? new(ResolvedPlace(from, BaseView, resolver), Stays: false)
                    : null,
                Main = _service.MainOf(_tree, _request.Repository),
            };

            return changed is null ? tree : tree.Following(resolver.Languages, changed, entries.From, entries.LinkedSince?.DigestFor(resolver.Languages));
        }

        /// <summary>
        /// The extract <paramref name="name"/> of <paramref name="path"/>, where it reads as one made for it; null where it does
        /// not - with why (<paramref name="unread"/>) where one is there that does not read as one.
        /// </summary>
        private CodeGraphStoredExtract? ExtractOrNull(string name, string path, out string? unread) => _service.ExtractOrNull(_run, name, path, out unread);

        /// <summary>
        /// For each implementation that read a file, how many it read and the nodes they hold, from what the entries count
        /// (<paramref name="counted"/>) and the link holds of each scheme (<paramref name="schemes"/>): a language's nodes its
        /// files' own - the link holds one of each file - with each other of its scheme (<see cref="CodeGraphIds.Scheme"/>).
        /// A step each language.
        /// </summary>
        internal static IReadOnlyList<CodebaseGraphLanguage> Languages(EntryTally counted, IReadOnlyDictionary<string, int> schemes)
            => [.. Work.Each(counted.Languages).Select(language => new CodebaseGraphLanguage(language.Key, language.Value, language.Value + schemes.GetValueOrDefault(language.Key)))];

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
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
            => KnownCauses.Answerable(ex) && ex is HarnessException { ExitCode: not HarnessExit.ToolMissing } failed
                ? new(failed.ExitCode, $"git could not list '{_tree}' for the codebase graph: {ReportText.Sentence(failed.Message)}", failed)
                : new(HarnessExit.ToolMissing, $"git did not answer while the codebase graph listed '{_tree}': {ReportText.Sentence(ex.Message)}", ex);
    }

    /// <summary>
    /// The view <paramref name="tree"/> as an answer reads it, holding <paramref name="checkedExtracts"/> as the extracts of the
    /// files a check named, and which files an implementation the run's graph uses - of <paramref name="languages"/>, by
    /// <paramref name="claims"/> too - may read (<see cref="CodebaseGraphRead.MayRead"/>): the one maker of an answer, which
    /// holds the run's graph from its making until its taker disposes it (<see cref="Graph.Reading"/>) - a read only's, a
    /// check's and a sync's alike, so one used after its sync ended reads no extract a sweep took out meanwhile; the stop
    /// given ends the wait for a sync's start or end in this process, and a take-out's wait of an extract read as asked
    /// where no asking call named its own stop (<see cref="CodebaseGraphRead.AskedBy"/>).
    /// </summary>
    private CodebaseGraphRead ReadOf(OrchestratorLayout run, Tree tree, IReadOnlyDictionary<string, FileExtract> checkedExtracts, IReadOnlyList<string>? languages, IReadOnlyDictionary<string, IReadOnlyList<string>>? claims, GraphAgentsWork? agentsWork, CancellationToken cancellationToken)
        => new(
            tree.Name,
            RootOf(tree.Path),
            tree.Head,
            tree.Entries,
            tree.Compared || tree.Linked is not null ? tree.Files : null,
            checkedExtracts,
            () => CodeGraphSymbolsFile.Of(tree.Linked ?? LinkedAgain(run, tree, agentsWork, cancellationToken), tree.Base),
            (path, entry, stop) => ReadExtract(run, entry.Extract!, path, stop)?.Extract,
            tree.Linked?.Join,
            GraphOf(run).Reading(this, run, cancellationToken),
            cancellationToken)
        {
            MayRead = path => _extractors.MayRead(path, languages, claims),
            LinkedFiles = () => tree.LinkedFiles,
            Kept = tree.Lookups is { Unread: false } kept ? kept : null,
            KeptUnread = (kept, why) => LookupsUnread(run, tree, kept, why),
        };

    /// <summary>
    /// The link of <paramref name="tree"/>, which is held by its lookups alone: made again in memory from its files' extracts, where
    /// a part of the lookups is found not to read as they answer.
    /// </summary>
    private CodeGraphLinked LinkedAgain(OrchestratorLayout run, Tree tree, GraphAgentsWork? agentsWork, CancellationToken cancellationToken)
        => tree is not { Lookups: { } lookups } ? throw new InvalidOperationException("a tree is answered from once it is linked, or has its lookups")
            : tree.Compared ? CodeGraphLinker.Link([.. tree.Files!.Values], RootOf(tree.Path), lookups.Made.KeyNaming)
            : LinkedTreeAsync(run, tree.Name, tree.Path, tree.Entries, tree.Base, agentsWork, cancellationToken, lookups.Made.KeyNaming, tree.Manifest, tree.View).GetAwaiter().GetResult().Linked!;

    /// <summary>
    /// The lookups on disk of the graph of the manifest of <paramref name="digest"/>, of a tree standing at <paramref name="tree"/>
    /// under <paramref name="keyNaming"/>; null where there are none, or they were made of anything else. A file that does not read
    /// as one is said and taken out, never read in part.
    /// </summary>
    private GraphLookupsKept? LookupsOrNull(OrchestratorLayout run, string digest, string tree, IReadOnlyList<string>? keyNaming)
    {
        var file = run.GraphLookupsFile(digest);

        if (!_fileSystem.IsFileOrUnlooked(file))
        {
            return null;
        }

        string why;

        try
        {
            var record = JsonStateFile.Read<GraphLookupsRecord>(_fileSystem, file) ?? throw new InvalidDataException("it holds nothing");

            if (record.Problem() is { } problem)
            {
                throw new InvalidDataException(problem);
            }

            if (!record.Made.IsOf(digest, tree, keyNaming))
            {
                return null;
            }

            var layers = new List<GraphLookupsLayer>();

            foreach (var (name, held) in record.Files)
            {
                var tables = new GraphTables(_fileSystem, Path.Combine(run.GraphLookupsDirectory, name));
                layers.Add(tables.Digest == held ? new(name, tables) : throw new InvalidDataException($"'{name}' is not the file it names"));
            }

            return new GraphLookupsKept(layers, record.Made);
        }
        catch (JsonException ex)
        {
            why = ex.Message;
        }
        catch (InvalidDataException ex)
        {
            why = ex.Message;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            why = ex.Message;
        }

        LookupsUnread(run, digest, why);
        return null;
    }

    /// <summary>
    /// Has the lookups <paramref name="kept"/> of <paramref name="tree"/> read no more, and says it (<see cref="LookupsUnread(OrchestratorLayout, string, string)"/>). The base's, held here or recorded on
    /// the disk, stand where they are read from other files than the one that does not read: the graph's were written again since those were opened.
    /// </summary>
    private void LookupsUnread(OrchestratorLayout run, Tree tree, GraphLookupsKept kept, string why)
    {
        kept.Unread = true;

        // Where each file reads, and what they say together does not hold, it may be any of them.
        var unread = kept.Layers.Where(layer => layer.Tables.DidNotRead).ToList();
        var files = (unread.Count > 0 ? unread : kept.Layers).Select(layer => layer.Name).OfType<string>().ToHashSet(StringComparer.Ordinal);

        // A view's lie over the base's files: one of those that does not read is the base's too.
        if (GraphOf(run).Base?.Lookups is { } held && held.Layers.Any(layer => layer.Name is { } name && files.Contains(name)))
        {
            held.Unread = true;
        }

        if (_store.TakeGraphLookupsOut(run, tree.Base, files))
        {
            _output.Warn("graph", $"what the codebase graph's '{tree.Name}' view was read from did not read, so the view is linked again from its files' extracts; the graph's lookups '{run.GraphLookupsFile(tree.Base)}' are of other files, and stand: {ReportText.Sentence(why)}");
            return;
        }

        SayLookupsUnread(run, tree.Base, why);
    }

    /// <summary>Says that the lookups of the graph of <paramref name="digest"/> do not read, for <paramref name="why"/>, and takes them out: the graph is linked again from its files' extracts, by this sync, or by the next where it is an answer that met it.</summary>
    private void LookupsUnread(OrchestratorLayout run, string digest, string why)
    {
        SayLookupsUnread(run, digest, why);
        _ = _store.TakeGraphLookupsOut(run, digest);
    }

    private void SayLookupsUnread(OrchestratorLayout run, string digest, string why)
        => _output.Warn("graph", $"the codebase graph's lookups '{run.GraphLookupsFile(digest)}' did not read, so the graph is linked again from its files' extracts, and they are written again: {ReportText.Sentence(why)}");

    /// <summary>
    /// Writes the lookups of <paramref name="tree"/>, the base as it was linked just now, and answers it with them, its link let go: over those it was linked from
    /// what the change <paramref name="moving"/> moved, else whole. Their files are put in place first and the record that names them last, over the manifest
    /// they are of alone (<see cref="OrchestrationStore.WriteGraphLookups"/>). A base with neither a link nor <paramref name="moving"/> is linked here, as it is written
    /// (<see cref="CodeGraphLinker.Written"/>). Where that manifest is no longer the one on disk, a tree that holds a link keeps it, and has
    /// no lookups; any other keeps what it was written, named by no record. Where a part of those it was linked from is met here first that does not read, it is linked whole
    /// under <paramref name="keyNaming"/>, and they are written whole.
    /// </summary>
    private Tree WriteLookups(OrchestratorLayout run, Tree tree, LinkMoving? moving, IReadOnlyList<string>? keyNaming, CancellationToken cancellationToken)
    {
        // The files of the lookups as they stood before are no record's once these are, nor is one a writing that stops leaves.
        GraphOf(run).LookupsWritten();

        if (moving is not null)
        {
            if (OverOrNull(run, moving, () => new GraphLookupsWriter(SourceOf(tree, moving), moving.Beneath).Write(_fileSystem, run.GraphLookupsDirectory, counted => MadeOf(tree, moving, counted), cancellationToken)) is { } over)
            {
                return tree with { Lookups = over with { Recorded = _store.WriteGraphLookups(run, over.Record) } };
            }

            tree = tree with { Lookups = null };
        }

        var linked = tree.Linked;
        var (source, whole) = linked is null ? Whole(CodeGraphLinker.Written([.. tree.Files!.Values], RootOf(tree.Path), keyNaming), tree) : Whole(linked, tree);
        var kept = new GraphLookupsWriter(source, beneath: null).Write(
            _fileSystem,
            run.GraphLookupsDirectory,
            counted => new(
                tree.Base,
                CodeGraphLinker.Revision,
                whole.Root,
                whole.KeyNaming,
                counted.Nodes,
                whole.Edges,
                [.. whole.Kinds.Select(kind => new CodebaseGraphEdgeKind(kind.Key, kind.Value))],
                Sync.Languages(tree.Tally, whole.Schemes),
                counted.Names,
                counted.NextNode,
                counted.NextFile)
            {
                Schemes = whole.Schemes,

                // Those of its files, not those this link found: it may have been made again from another.
                References = Work.Each(tree.Files!.Values).Sum(file => file.Extract?.References.Count ?? 0),
                Generators = GeneratorsOf(Work.Each(tree.Files!).Select(file => KeyValuePair.Create(file.Key, (CodeGraphFile?)file.Value)), null),
            },
            cancellationToken);

        if (kept is null)
        {
            return linked is null ? LinkedWhole(tree, keyNaming) : tree;
        }

        return _store.WriteGraphLookups(run, kept.Record) ? tree with { Lookups = kept, Linked = null }
            : linked is null ? tree with { Lookups = kept with { Recorded = false } }
            : tree;
    }

    /// <summary>
    /// What the lookups of <paramref name="tree"/> are written from whole, <paramref name="linked"/> its link, and the directory and the key naming that was made with.
    /// What the link was made with is in the source then, and is let go of (<see cref="CodeGraphLinked.Forget"/>), so it is not held beside what is written. A method
    /// of its own: one compiled without optimizing holds what it read of a link, in no local of it, until it returns.
    /// </summary>
    private (GraphLookupsSource Source, LinkedWholly Whole) Whole(CodeGraphLinked linked, Tree tree)
    {
        var whole = new LinkedWholly(linked.Memory?.Root.Directory, linked.Memory?.KeyNaming, linked.Edges.Count, linked.Kinds!, linked.Schemes!);
        var source = GraphLookupsSource.Of(linked, tree.Entries, tree.Files!, TellsOfGenerators);
        linked.Forget();
        return (source, whole);
    }

    /// <summary>What the lookups of <paramref name="tree"/> are written from, <paramref name="linked"/> its link as it is written.</summary>
    private (GraphLookupsSource Source, LinkedWholly Whole) Whole(LinkWritten linked, Tree tree)
        => (GraphLookupsSource.Of(linked, tree.Entries, tree.Files!, TellsOfGenerators), new(linked.Root.Directory, linked.KeyNaming, linked.Output.Edges.Count, linked.Output.Kinds, linked.Schemes));

    /// <summary>What the lookups of a whole link say of it beside their tables.</summary>
    /// <param name="Root">The directory the tree stood at.</param>
    /// <param name="KeyNaming">The naming policies its keys were joined by.</param>
    /// <param name="Edges">How many edges it holds.</param>
    /// <param name="Kinds">How many of each kind.</param>
    /// <param name="Schemes">How many nodes of each scheme.</param>
    private sealed record LinkedWholly(string? Root, IReadOnlyList<string>? KeyNaming, int Edges, IReadOnlyDictionary<string, int> Kinds, IReadOnlyDictionary<string, int> Schemes);

    /// <summary>
    /// <paramref name="tree"/> with the lookups it was linked from, what the change <paramref name="moving"/> moved over them in this process alone; linked whole under <paramref name="keyNaming"/>
    /// where a part of those is met here first that does not read.
    /// </summary>
    private Tree Layered(OrchestratorLayout run, Tree tree, LinkMoving moving, IReadOnlyList<string>? keyNaming) => LayeredOrNull(run, tree, moving) ?? LinkedWhole(tree, keyNaming);

    /// <summary><paramref name="tree"/> with those lookups (<see cref="Layered"/>); null where a part of the ones it was linked from does not read.</summary>
    private Tree? LayeredOrNull(OrchestratorLayout run, Tree tree, LinkMoving moving)
        => OverOrNull(run, moving, () => new GraphLookupsWriter(SourceOf(tree, moving), moving.Beneath).Layer(counted => MadeOf(tree, moving, counted))) is { } over ? tree with { Lookups = over } : null;

    /// <summary>
    /// What <paramref name="write"/> makes over the lookups <paramref name="moving"/> was linked from; null where a part of them, which the change's link did not ask, does not read: said, as one that link
    /// meets is (<see cref="MovingFrom"/>). What fails of the writing itself passes on.
    /// </summary>
    private GraphLookupsKept? OverOrNull(OrchestratorLayout run, LinkMoving moving, Func<GraphLookupsKept?> write)
    {
        try
        {
            return write() ?? throw new System.Diagnostics.UnreachableException("each file a change is linked from is held");
        }
        catch (InvalidDataException ex)
        {
            LookupsUnread(run, moving.From, moving.From.Lookups!, ex.Message);
            return null;
        }
    }

    /// <summary><paramref name="tree"/> linked from every file of it, holding that link and no lookups.</summary>
    private Tree LinkedWhole(Tree tree, IReadOnlyList<string>? keyNaming) => tree with { Lookups = null, Linked = CodeGraphLinker.Link([.. tree.Files!.Values], RootOf(tree.Path), keyNaming) };

    /// <summary>Whether a telling of the generators of a tree's projects reads <paramref name="file"/>, by any resolver.</summary>
    private bool TellsOfGenerators(CodeGraphFile file) => _resolvers.All.Any(resolver => resolver.TellsOfGenerators(file));

    /// <summary>What lookups over those a change was linked from are written from: what it moved, and each file whose entry <paramref name="tree"/> holds otherwise.</summary>
    private GraphLookupsSource SourceOf(Tree tree, LinkMoving moving)
        => GraphLookupsSource.Of(moving.Patch, moving.Beneath, tree.Entries, path => tree.Files!.GetValueOrDefault(path)?.Extract, moving.Moved, TellsOfGenerators);

    private static GraphLookupsMade MadeOf(Tree tree, LinkMoving moving, (int Nodes, int Names, int NextNode, int NextFile) counted)
    {
        var (patch, made) = (moving.Patch, moving.Beneath.Made);
        var schemes = Counted(made.Schemes!, patch.Schemes);

        return made with
        {
            Graph = tree.Base,
            Tree = tree.Path,
            Nodes = counted.Nodes,
            Edges = made.Edges + patch.Kinds.Values.Sum(),
            EdgeKinds = [.. Counted(made.EdgeKinds.ToDictionary(kind => kind.Kind, kind => kind.Count, StringComparer.Ordinal), patch.Kinds).Select(kind => new CodebaseGraphEdgeKind(kind.Key, kind.Value))],
            Languages = Sync.Languages(tree.Tally, schemes),
            Names = counted.Names,
            NextNode = counted.NextNode,
            NextFile = counted.NextFile,
            Schemes = schemes,
            Generators = GeneratorsOf(moving.Moved.Select(path => KeyValuePair.Create(path, tree.Files!.GetValueOrDefault(path))), made.Generators),
        };

        static SortedDictionary<string, int> Counted(IReadOnlyDictionary<string, int> were, Dictionary<string, int> moved)
        {
            var counts = new SortedDictionary<string, int>(were.ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);

            foreach (var (what, by) in moved)
            {
                if ((counts[what] = counts.GetValueOrDefault(what) + by) == 0)
                {
                    counts.Remove(what);
                }
            }

            return counts;
        }
    }

    /// <summary><paramref name="were"/>, what each project file was linked with (<see cref="GraphLookupsMade.Generators"/>), as <paramref name="files"/> stand now; null where none is.</summary>
    private static SortedDictionary<string, IReadOnlyList<string>>? GeneratorsOf(IEnumerable<KeyValuePair<string, CodeGraphFile?>> files, IReadOnlyDictionary<string, IReadOnlyList<string>>? were)
    {
        var generators = new SortedDictionary<string, IReadOnlyList<string>>((were ?? new Dictionary<string, IReadOnlyList<string>>()).ToDictionary(StringComparer.Ordinal), StringComparer.Ordinal);

        foreach (var (path, file) in files)
        {
            if (file?.Generators is { } runs)
            {
                generators[path] = runs;
            }
            else
            {
                generators.Remove(path);
            }
        }

        return generators.Count > 0 ? generators : null;
    }

    /// <summary>
    /// Removes every file of the graph's lookups but those of the manifest of <paramref name="digest"/>: inside a sweep, which no reader of one is under way beside.
    /// </summary>
    private void RemoveLookupsHeld(OrchestratorLayout run, string? digest)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(run.GraphLookupsDirectory))
        {
            return;
        }

        var kept = new HashSet<string>(StringComparer.FromComparison(_platform.PathComparison));

        if (digest is not null && _fileSystem.IsFileOrUnlooked(run.GraphLookupsFile(digest)))
        {
            // A record that does not read names no file it can be trusted for: it is out with them, and the next ask makes both.
            try
            {
                if (JsonStateFile.Read<GraphLookupsRecord>(_fileSystem, run.GraphLookupsFile(digest)) is { } record)
                {
                    kept.UnionWith(record.Files.Select(file => file.Name).Append(Path.GetFileName(run.GraphLookupsFile(digest))));
                }
            }
            catch (JsonException)
            {
                kept.Clear();
            }
        }

        foreach (var file in _fileSystem.EnumerateFiles(run.GraphLookupsDirectory, recursive: false).Where(file => !kept.Contains(Path.GetFileName(file))).ToList())
        {
            _fileSystem.DeleteFile(file);
        }
    }

    /// <summary>
    /// Whether a graph lists <paramref name="path"/>: not a credential slot nor the tool's own state, and taken by the
    /// workflow's <c>include</c> and <c>exclude</c>, as <paramref name="comparison"/> compares names - asked only of a name
    /// a pattern reads (<see cref="GlobPattern.Reads"/>), for of any other whether they take it cannot be asked: a name no
    /// pattern reads is listed, whatever they say, for <c>Kept</c> to say why it is not kept (<see cref="Sync.Unkept"/>). The one
    /// rule a sync keeps a path by and the files a tree differs in are told by; a name the graph does not keep - one its
    /// records cannot hold, or one no pattern reads - is kept out apart, said why (<see cref="Sync.Unkept"/>,
    /// <see cref="Holds"/>).
    /// </summary>
    /// <param name="path">A path relative to the tree, with forward separators.</param>
    /// <param name="never">What no graph lists (<see cref="NeverListed"/>).</param>
    /// <param name="shape">What the workflow's <c>codebaseGraph</c> says.</param>
    /// <param name="comparison">How this machine's file system compares names.</param>
    private static bool Lists(string path, IReadOnlyList<string> never, CodebaseGraphShape shape, StringComparison comparison)
        => !PathPatterns.Matches(never, path, comparison) && (!GlobPattern.Reads(path) || shape.Graphs(path, comparison));

    /// <summary>
    /// Whether a graph holds the file at <paramref name="path"/>: one it lists (<see cref="Lists"/>) by a name it keeps
    /// (<see cref="Sync.Unkept"/>). What the files a tree differs in and the files compared are told by.
    /// </summary>
    private static bool Holds(string path, IReadOnlyList<string> never, CodebaseGraphShape shape, StringComparison comparison)
        => Lists(path, never, shape, comparison) && Sync.Unkept(path) is null;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> DifferingAsync(CodebaseGraphSync request, string baseCommit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseCommit);

        var tree = request.Tree;
        var never = NeverListed(request.WorktreesRoot);
        var differing = await GitDiffering.NamesAsync(_gitClient, tree, baseCommit, cancellationToken).ConfigureAwait(false);

        // A name that is not UTF-8 is no path a graph lists.
        return [.. differing
            .Where(name => name.IsUtf8)
            .Select(name => name.Text)
            .Where(path => Holds(path, never, request.Shape, _platform.PathComparison))
            .Order(StringComparer.Ordinal)];
    }

    /// <inheritdoc/>
    public Task<CodebaseGraphChanges> ChangesAsync(CodebaseGraphSync request, CodebaseGraphRead read, string baseCommit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(read);
        return HoldingAsync(request, () => ChangesHeldAsync(request, read, baseCommit, cancellationToken), cancellationToken);
    }

    /// <summary><see cref="ChangesAsync"/>, the tree's toolchain held.</summary>
    private async Task<CodebaseGraphChanges> ChangesHeldAsync(CodebaseGraphSync request, CodebaseGraphRead read, string baseCommit, CancellationToken cancellationToken)
    {
        var paths = await DifferingAsync(request, baseCommit, cancellationToken).ConfigureAwait(false);

        if (paths.Count == 0)
        {
            return new CodebaseGraphChanges(baseCommit, [], []);
        }

        var tree = request.Tree;
        var held = await _gitClient.HeldAtAsync(tree, baseCommit, paths, cancellationToken).ConfigureAwait(false);

        // The base's side of each file is named as the view read names it now: under the build units its last bind kept.
        var bases = await BlobSidesAsync(
            tree,
            [.. paths.Where(path => held.TryGetValue(path, out var at) && at.Blob is not null).Select(path => (path, held[path].Blob!))],
            request.Shape,
            SettingsOf(request, cancellationToken),
            ReadingsOf(request, tree, cancellationToken),
            await UnitsOfAsync(request.Run, read.View, tree, read.Files, read.Extract, paths.ToHashSet(StringComparer.Ordinal), paths.Where(path => !read.Files.ContainsKey(path)).ToHashSet(StringComparer.Ordinal), request.Shape, cancellationToken, read.LinkedFiles?.Invoke()).ConfigureAwait(false),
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
                var lines = now is null ? null : await LinesNowAsync(Path.Combine(tree, path.Replace('/', Path.DirectorySeparatorChar)), entry.Charset, cancellationToken).ConfigureAwait(false);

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
    public Task<IReadOnlyDictionary<string, FileExtract>> ReadAloneAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(paths);
        return HoldingAsync(request, () => ReadAloneHeldAsync(request, paths, cancellationToken), cancellationToken);
    }

    /// <summary><see cref="ReadAloneAsync"/>, the tree's toolchain held: each file read as a side of a change is (<see cref="CompareHeldAsync"/>), from the disk.</summary>
    private async Task<IReadOnlyDictionary<string, FileExtract>> ReadAloneHeldAsync(CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var never = NeverListed(request.WorktreesRoot);
        var listed = paths.Where(path => Holds(path, never, request.Shape, _platform.PathComparison)).ToHashSet(StringComparer.Ordinal);
        var read = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

        if (listed.Count == 0)
        {
            return read;
        }

        var settings = SettingsOf(request, cancellationToken);
        var units = await UnitsOfAsync(request, listed, new HashSet<string>(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);
        var readings = ReadingsOf(request, request.Tree, cancellationToken);
        await ReadyAsync(readings, [.. listed], request.Shape, cancellationToken).ConfigureAwait(false);

        foreach (var path in listed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var side = await DecodedAsync(
                Path.Combine(request.Tree, path.Replace('/', Path.DirectorySeparatorChar)),
                digest: null,
                (decoded, length) => SideOf(Read(path, FileContentHash.OfText(path), decoded, length, request.Shape, written: null, settings, readings, units), decoded, FileContentHash.OfText(path)),
                cancellationToken,
                CharsetOf(readings, path, request.Shape)).ConfigureAwait(false);

            if (side.Text?.Extract is { } extract)
            {
                read[path] = extract;
            }
        }

        return read;
    }

    /// <inheritdoc/>
    public Task<CodebaseGraphCompared> CompareAsync(CodebaseGraphSync request, IReadOnlyList<CodeFileSides> files, bool reach, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(files);
        return HoldingAsync(request, () => CompareHeldAsync(request, files, reach, cancellationToken), cancellationToken);
    }

    /// <summary><see cref="CompareAsync"/>, the tree's toolchain held.</summary>
    private async Task<CodebaseGraphCompared> CompareHeldAsync(CodebaseGraphSync request, IReadOnlyList<CodeFileSides> files, bool reach, CancellationToken cancellationToken)
    {
        var never = NeverListed(request.WorktreesRoot);
        var listed = files.Select(file => file.Path).Where(path => Holds(path, never, request.Shape, _platform.PathComparison)).ToHashSet(StringComparer.Ordinal);

        // A commit's sides are read of the main checkout's repository, which holds every agent's base; each with the settings the
        // tree's files were read with and under the build units its graph names each file's declarations under, so the views
        // made of them are the tree's own.
        var settings = SettingsOf(request, cancellationToken);
        var units = await UnitsOfAsync(request, listed, files.Where(file => file.After is CodeFileSide.None).Select(file => file.Path).ToHashSet(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);
        var readings = ReadingsOf(request, request.Tree, cancellationToken);
        var blobs = await BlobSidesAsync(
            request.Repository.MainCheckoutRoot,
            [.. files.Where(file => listed.Contains(file.Path)).SelectMany(file => new[] { file.Before, file.After, file.Other }.OfType<CodeFileSide.Blob>().Distinct().Select(blob => (file.Path, blob.Id)))],
            request.Shape,
            settings,
            readings,
            units,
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
            CodeFileSide.Bytes or CodeFileSide.Copied => await ExtractedSideAsync(path, side).ConfigureAwait(false),
            _ => Unread(side),
        };

        // A side read from its bytes, by the readings of the tree made ready for its file first.
        async Task<SideRead> ExtractedSideAsync(string path, CodeFileSide side)
        {
            await ReadyAsync(readings, [path], request.Shape, cancellationToken).ConfigureAwait(false);
            return await FileSideAsync(side, (decoded, length, digest) => Extracted(path, decoded, length, digest), cancellationToken, CharsetOf(readings, path, request.Shape)).ConfigureAwait(false);
        }

        SideRead Extracted(string path, CodeFileDecoding decoded, long length, string digest)
        {
            var read = Read(path, digest, decoded, length, request.Shape, written: null, settings, readings, units);

            // The lines are kept past the text, which lets go of what it reads once it is disposed.
            return SideOf(read with { Lines = read.Lines is { } lines ? [.. lines] : null }, decoded, digest);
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
            told = told with { Documents = (after.Language ?? before.Language) is { } language && _extractors.Find(language)?.Documents == true };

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

        // None of a file that was not compared, whose change is not known.
        if (!reach || were.Count == 0)
        {
            return new CodebaseGraphCompared(compared);
        }

        // One the change did not touch, read as a side is, as its tree holds it: none where it does not read now. What names it
        // is of its path, for nothing keeps what is read of it.
        async Task<SideRead> StandingAsync(string path)
        {
            await ReadyAsync(readings, [path], request.Shape, cancellationToken).ConfigureAwait(false);
            var file = Path.Combine(request.Worktree?.Path ?? request.Repository.MainCheckoutRoot, path.Replace('/', Path.DirectorySeparatorChar));
            return await DecodedAsync(file, digest: null, (decoded, length) => Extracted(path, decoded, length, FileContentHash.OfText(path)), cancellationToken, CharsetOf(readings, path, request.Shape)).ConfigureAwait(false);
        }

        var (was, why, tests) = await BeforeAsync(request, were, are, files.Where(file => file.Runs).Select(file => file.Path).ToHashSet(StringComparer.Ordinal), StandingAsync, units, cancellationToken).ConfigureAwait(false);

        return new CodebaseGraphCompared(compared) { Before = was, Unheld = why, TestFiles = tests };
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

        return (new CodeComparedFile(path)
        {
            Nodes = nodes,
            Own = kind is null ? null : (change, kind),
            Beside = SaidBeside(then.Extract) != SaidBeside(now.Extract),
            Writes = (then.Extract?.CodeWritten ?? Nothing) != (now.Extract?.CodeWritten ?? Nothing),
            Shapes = ShapedIn(declaredThen, declaredNow, nodes),
        }, hunks);

        // A side that holds no file, or nothing beside its code, says nothing there.
        static string SaidBeside(FileExtract? extract) => extract?.BesideCode ?? Nothing;
    }

    /// <summary>What a file that says nothing beside its code, or writes nothing, says there (<see cref="FileExtract.BesideCode"/>, <see cref="FileExtract.CodeWritten"/>).</summary>
    private static readonly string Nothing = CodeOwnCode.Piece(CodeOwnCode.Says, []);

    /// <summary>Whether <paramref name="changed"/> holds a type or a member of one that came or went, or a declaration whose header says otherwise (<see cref="CodeComparedFile.Shapes"/>).</summary>
    private static bool ShapedIn(IReadOnlyList<ExtractNode> then, IReadOnlyList<ExtractNode> now, IReadOnlyList<CodeChangedNode> changed)
    {
        var types = then.Concat(now).Where(node => node.Kind == CodeNodeKinds.Type).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
        var (was, made) = (then.ToLookup(node => node.Qualified), now.ToLookup(node => node.Qualified));

        return changed.Any(node => node.Change != CodeChanges.Changed && (node.Kind == CodeNodeKinds.Type || (node.Parent is { } parent && types.Contains(parent))))
            || was.Any(named => made.Contains(named.Key) && !named.Select(Header).ToHashSet(StringComparer.Ordinal).SetEquals(made[named.Key].Select(Header)));

        // A section's header is its title, no declaration's.
        static string Header(ExtractNode node) => node.Kind == CodeNodeKinds.Section ? string.Empty : node.Signature;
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
    /// What the changes the files were compared in changed of the code (<see cref="CodebaseCodeChanges"/>), and what that was before
    /// them (<see cref="CodebaseAffected.Before"/>), told by the request's
    /// tree's view with those files as the changes made them and as they were before them - or why it
    /// could not be. A change of no code of theirs is told as none. The view is synced whole, as at a step's start, for every other file, and linked by that sync - from what
    /// this process holds of its link, or from its extracts, one that does not read made again by it - with each compared
    /// file at its side after the changes
    /// (<paramref name="are"/>), then at its side before them (<paramref name="were"/>): in memory alone. So the two views
    /// differ by just what was compared, whatever way a change came - a registry's rows, which no worktree holds - and
    /// whatever the tree holds of a compared file since its sides were read.
    /// </summary>
    /// <param name="request">The tree.</param>
    /// <param name="were">Each file the changes were compared in, as it was before them.</param>
    /// <param name="are">Each of those files as the changes made it.</param>
    /// <param name="runs">Those of them whose change is of whether they can be run too (<see cref="CodeFileSides.Runs"/>).</param>
    /// <param name="standing">Reads a file the changes were not compared in, to be compared.</param>
    /// <param name="units">The build units each file's declarations are named under.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    private async Task<(GraphBefore? Before, string? Why, IReadOnlySet<string> Tests)> BeforeAsync(
        CodebaseGraphSync request,
        IReadOnlyDictionary<string, SideRead> were,
        IReadOnlyDictionary<string, SideRead> are,
        IReadOnlySet<string> runs,
        Func<string, Task<SideRead>> standing,
        SideUnits units,
        CancellationToken cancellationToken)
    {
        if (!_fileSystem.IsFileOrUnlooked(request.Run.GraphManifestFile))
        {
            return (null, "the run has no codebase graph", new HashSet<string>(StringComparer.Ordinal));
        }

        var graph = GraphOf(request.Run);

        try
        {
            return await graph.RunningAsync(
                async () =>
                {
                    // Linked by the sync itself, never read back from the store after it: an extract that does not read is made
                    // again by this sync, so no file is linked here as holding none.
                    var tree = await WholeHeldAsync(graph, request, cancellationToken).ConfigureAwait(false);
                    var held = Followed(request.Run, tree, request.Shape.KeyNaming)
                        ?? await LinkedTreeAsync(request.Run, tree.Name, tree.Path, tree.Entries, tree.Base, request.AgentsWork, cancellationToken, request.Shape.KeyNaming, tree.Manifest, tree.View).ConfigureAwait(false);
                    var now = await WithAsync(held, are, request.Shape.KeyNaming, request.Run, request.Repository, cancellationToken).ConfigureAwait(false);
                    var then = await WithAsync(held, were, request.Shape.KeyNaming, request.Run, request.Repository, cancellationToken).ConfigureAwait(false);
                    using var before = ReadOf(request.Run, then, EmptyExtracts, request.Shape.Languages, request.Shape.Claims, request.AgentsWork, cancellationToken);
                    using var after = ReadOf(request.Run, now, EmptyExtracts, request.Shape.Languages, request.Shape.Claims, request.AgentsWork, cancellationToken);

                    var (told, tells) = (new CodebaseGraphQueries(before), new CodebaseGraphQueries(after));

                    // A side whose code holds conditions a build decides is read as each build of its view compiles it.
                    FileExtract? InBuilds(string path, SideRead side, CodebaseGraphQueries view)
                        => side is { Text.Extract: { } extract, Language: { } language, Whole: { } whole } && view.ExtractOf(path)?.Builds is { } builds && _extractors.Find(language) is { } reader
                            ? reader.Extract(new CodeFileInput(path, CodeText.Of(whole)) { Units = units.Of(language, path).Names, Type = units.Of(language, path).Type, Compared = true, Builds = builds })
                            : side.Text?.Extract;

                    var changes = await CodebaseCodeChanges.OfAsync([.. were.Keys.Select(path => Sides(path, were[path], InBuilds(path, were[path], told), are[path], InBuilds(path, are[path], tells), runs.Contains(path)))], told, tells, Differing(then.Files!, now.Files!), Relinked(then, now), async path => InBuilds(path, await standing(path).ConfigureAwait(false), tells)).ConfigureAwait(false);

                    return (
                        (GraphBefore?)CodebaseAffected.Before(told, tells, changes).Lacks([.. then.Lacking, .. now.Lacking]),
                        (string?)null,
                        (IReadOnlySet<string>)were.Keys.Where(path => told.TestFile(path) || tells.TestFile(path)).ToHashSet(StringComparer.Ordinal));
                },
                this,
                request.Run,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // The changes stand, and what is told of them goes on past this: what failed, said alone - a defect passes on as one.
            return (null, HarnessException.CauseOf(ex).TrimEnd('.'), new HashSet<string>(StringComparer.Ordinal));
        }
    }

    /// <summary>Each node whose edges <paramref name="then"/> or <paramref name="now"/> was linked otherwise for than the tree both are made of; null where a link says not which.</summary>
    private static IReadOnlyCollection<string>? Relinked(Tree then, Tree now)
        => then.Relinked is { } one && now.Relinked is { } other ? one.Union(other, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal) : null;

    /// <summary>Both sides of the file at <paramref name="path"/> as its code is compared, each with its extract as its builds compile it.</summary>
    private CodeComparedSides Sides(string path, SideRead before, FileExtract? then, SideRead after, FileExtract? now, bool runs)
    {
        var language = after.Language ?? before.Language;
        var reader = language is null ? null : _extractors.Find(language);

        return new CodeComparedSides(path, then, now)
        {
            Language = language,
            Compiled = _resolvers.Of(language) is not null,
            Built = reader?.BuiltBy is not null,
            Named = reader?.NamesByPath == true,
            ImportsRun = reader?.ImportsRun == true,

            // The same bytes: what changed is what no side's bytes tell, such as whether it can be run.
            Itself = runs || before.Binary || after.Binary || before.Holds(after),
        };
    }

    /// <summary>Each file two views hold another extract of, with both: one neither side's binding moved is the tree's own in each.</summary>
    private static IEnumerable<(string Path, FileExtract? Then, FileExtract? Now)> Differing(IReadOnlyDictionary<string, CodeGraphFile> then, IReadOnlyDictionary<string, CodeGraphFile> now)
        => ReferenceEquals(then, now) ? []
            : Work.Each(then.Keys.Union(now.Keys, StringComparer.Ordinal)).Select(path => (Path: path, Then: then.GetValueOrDefault(path), Now: now.GetValueOrDefault(path)))
                .Where(file => !ReferenceEquals(file.Then, file.Now)).Select(file => (file.Path, file.Then?.Extract, file.Now?.Extract)).Where(file => !ReferenceEquals(file.Item2, file.Item3));

    /// <summary>
    /// <paramref name="tree"/>, the tree as its sync left it, with each file of <paramref name="sides"/> as that side holds it - one
    /// where it holds none left out - linked again in memory from what its link holds (<see cref="CodeGraphLinker.Relink"/>), or its lookups do (<see cref="LinkPatcher"/>). A
    /// side that holds what the tree's file does (<see cref="StandsInAsync"/>) is that file as the tree holds it, bound and linked,
    /// so a side the tree stands as is the tree itself, nothing of it bound or linked again.
    /// Each of the tree's files is taken once and each of <paramref name="sides"/> once, in no order: the linker puts them
    /// in its own. Each project is given the generators its build runs that no table names as its side says it, told from what
    /// the tree's telling answered by the paths the sides hold alone (<see cref="GeneratingAsync"/>, comparing): a project no side
    /// changed keeps its tree's, what its build reads outside the tree held as the tree's telling read it.
    /// </summary>
    /// <remarks>
    /// Each file a resolver binds is bound as the sides hold the tree (<see cref="ICodeGraphResolver.BindVersionAsync"/>), by the records
    /// the sync of <paramref name="tree"/> kept - each that holds another text than the tree's, and each other whose binding one of
    /// them moves -, so a view of a side holds what the compiler binds, as the tree's does, never a name.
    /// </remarks>
    private async Task<Tree> WithAsync(Tree tree, IReadOnlyDictionary<string, SideRead> sides, IReadOnlyList<string>? keyNaming, OrchestratorLayout run, HarnessLayout repository, CancellationToken cancellationToken)
    {
        var moved = new Dictionary<string, SideRead>(StringComparer.Ordinal);

        foreach (var (path, side) in sides)
        {
            Work.Step();

            if (!await StandsInAsync(tree, path, side, cancellationToken).ConfigureAwait(false))
            {
                moved[path] = side;
            }
        }

        if (moved.Count == 0)
        {
            return tree with { Relinked = [] };
        }

        var files = new ChangedMap<CodeGraphFile>(tree.Files!, ReferenceEqualityComparer.Instance);
        var entries = new Dictionary<string, CodeGraphFileEntry>(tree.Entries, StringComparer.Ordinal);

        foreach (var (path, side) in moved)
        {
            if (side.Held)
            {
                // A project the side holds otherwise is compiled as the tree's says (ICodeGraphResolver.BindVersionAsync), so what its
                // own code reaches is what the tree's holds, where the version's bind does not say it again.
                files[path] = new CodeGraphFile(path, side.Language, side.Text?.Extract is { } read && tree.Files!.GetValueOrDefault(path)?.Extract?.Built is { } built ? read with { Built = built } : side.Text?.Extract);
                entries[path] = side.Entry ?? throw new System.Diagnostics.UnreachableException($"'{path}' was compared, and its side holds no entry.");
            }
            else
            {
                files.Remove(path);
                entries.Remove(path);
            }
        }

        var lacking = new List<GraphLacking>();

        foreach (var resolver in _resolvers.All)
        {
            var texts = Work.Each(moved)
                .Where(side => (side.Value.Language ?? tree.Entries.GetValueOrDefault(side.Key)?.Language) is { } language && resolver.Languages.Contains(language, StringComparer.Ordinal))
                .ToDictionary(side => side.Key, side => side.Value.Bound, StringComparer.Ordinal);
            var place = ResolvedPlace(run, tree.Name, resolver);
            var version = new CodeGraphVersion(
                new CodeGraphTree(tree.Path, place, tree.Entries) { LinkedFiles = tree.LinkedFiles, MadeFrom = tree.Name != BaseView ? FromBase(run, resolver) : null, Main = MainOf(tree.Path, repository) },
                new CodeGraphTree(tree.Path, place, entries),
                texts,
                path => files.GetValueOrDefault(path)?.Extract)
            {
                Was = path => tree.Files!.GetValueOrDefault(path)?.Extract,
                Saying = tree is { Linked: null, Lookups: { Unread: false } lookups } ? keys => SayingOf(run, tree, lookups, keys) : null,
            };

            // A tree lent the main checkout's binding keeps nothing of its own to bind a side by: it is bound itself first.
            if (texts.Count > 0 && await resolver.LentAsync(version.Tree, cancellationToken).UnwoundAsync().ConfigureAwait(false))
            {
                await _resolvers.BindAsync(resolver, version.Tree with { MadeFrom = null }, path => tree.Files!.GetValueOrDefault(path)?.Extract, _resolvers.Preparation(), cancellationToken).UnwoundAsync().ConfigureAwait(false);
            }

            IReadOnlyDictionary<string, FileExtract> bound;

            try
            {
                bound = await CodeGraphResolvers.BindVersionAsync(resolver, version, cancellationToken, said => _output.Warn("graph", ResolvedAnew(run, tree.Name, said))).UnwoundAsync().ConfigureAwait(false);

                // One it gave bound to nothing on this side is as little known as one it could not give.
                lacking.AddRange(Work.Each(bound).Select(file => (Path: file.Key, Lack: LackOfASide(resolver.Language, file.Value, file.Key))).Where(file => file.Lack is not null).Select(file => new GraphLacking(file.Lack!, [file.Path])));
            }
            catch (VersionNotBoundException ex)
            {
                // No name of the side's files leads anywhere, and what named them is the tree's as it stands: not known, and said so.
                lacking.Add(new GraphLacking(new ExtractLack(resolver.Language, ex.Why) { OfASide = true }, [.. texts.Keys.Order(StringComparer.Ordinal)]));
                bound = Work.Each(texts.Keys).Where(entries.ContainsKey).Select(path => (Path: path, files.GetValueOrDefault(path)?.Extract)).Where(file => file.Extract is not null)
                    .ToDictionary(file => file.Path, file => file.Extract!.UnboundBy(ex.Why), StringComparer.Ordinal);
            }

            foreach (var (path, extract) in bound)
            {
                Work.Step();
                files[path] = new CodeGraphFile(path, entries[path].Language, extract);
            }
        }

        var generated = await GeneratingAsync(files, entries, tree.Generated, [.. moved.Keys], NoneUnbound, tree.Path, run, tree.Name, cancellationToken, comparing: true, beneath: tree.Lookups).ConfigureAwait(false);

        var root = RootOf(tree.Path);
        var compared = tree with { Entries = entries, Files = files.ToImmutable(), Generated = generated, Compared = true, Lacking = lacking };

        if (tree.Linked is null && MovingFrom(run, tree, files, path => files.GetValueOrDefault(path), files.Changed, root, keyNaming, cancellationToken) is { } moving)
        {
            return Layered(run, compared, moving with { Moved = [.. moving.Moved.Union(moved.Keys, StringComparer.Ordinal)] }, keyNaming) with { Relinked = NodesOf(moving.Patch.Edges.Keys.Select(edge => edge.From)) };
        }

        var linked = tree.Linked is { } link ? CodeGraphLinker.Relink(link, [.. files.Values], root, keyNaming) : CodeGraphLinker.Link([.. files.Values], root, keyNaming);
        return compared with { Linked = linked, Lookups = null, Relinked = linked.Change is { } change ? NodesOf(Work.Each(change.Edges).Select(edge => edge.From)) : null };

        static HashSet<string> NodesOf(IEnumerable<string> nodes) => nodes.ToHashSet(StringComparer.Ordinal);

        // What was lacking to bind the file on this side alone: what its project lacked, but where the tree's own file lacks that too, which the tree's lack says; or
        // why the file itself was bound to nothing, where the tree's own is bound.
        ExtractLack? LackOfASide(string language, FileExtract extract, string path)
        {
            if (extract.Unbound is not { } why)
            {
                return null;
            }

            var own = tree.Files!.GetValueOrDefault(path)?.Extract;

            return extract.Lack is { } lack ? (own?.Lack == lack ? null : lack with { OfASide = true })
                : own is { Bound: true, Unbound: null } ? new ExtractLack(language, why) { OfASide = true }
                : null;
        }
    }

    /// <summary>
    /// Whether <paramref name="side"/> holds the file at <paramref name="path"/> as <paramref name="tree"/> does: none where the tree
    /// holds none; the blob the tree's entry names; or the very bytes the tree's file holds. What the tree's sync read, bound and
    /// linked of the file then stands for the side.
    /// </summary>
    private async Task<bool> StandsInAsync(Tree tree, string path, SideRead side, CancellationToken cancellationToken)
    {
        if (!tree.Entries.TryGetValue(path, out var entry))
        {
            return !side.Held;
        }

        if (!side.Held || side.Digest is not { } digest)
        {
            return false;
        }

        if (entry.Blob is { } blob && blob == side.Entry?.Blob)
        {
            return true;
        }

        var file = Path.Combine(tree.Path, path.Replace('/', Path.DirectorySeparatorChar));

        try
        {
            return side.Entry?.Bytes == entry.Bytes && await FileContentHash.OfFileAsync(_fileSystem, file, cancellationToken).ConfigureAwait(false) == digest;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // One that cannot be read now is not known to hold the side's bytes: the side is bound and linked as it was read.
            return false;
        }
    }

    /// <summary>
    /// Each project of <paramref name="files"/> - the tree's, whole, by path - given the generators its build runs that no table
    /// names, as each resolver tells them (<see cref="ICodeGraphResolver.GeneratingAsync"/>), asked in turn, per change from what its
    /// last telling of the tree answered (<paramref name="told"/>, which keeps what it was made from; whole where that holds none
    /// of it, or its resolver failed this sync - <paramref name="unbound"/>): each file it gives otherwise put in
    /// <paramref name="files"/>, and among what changed for the next. The tree is the one at
    /// <paramref name="treePath"/>, its resolver's place the view's (<see cref="OrchestratorLayout.GraphResolvedDirectory"/>),
    /// where its projects' builds named their restores - never another tree's. The one place the linker is given them, before
    /// every link.
    /// </summary>
    /// <param name="files">The tree's files, each as it is now: each a resolver gives otherwise is put in.</param>
    /// <param name="entries">The tree's entries, by path.</param>
    /// <param name="told">What each resolver's last telling of the tree answered, by its language; null to tell every project.</param>
    /// <param name="changed">The paths whose files changed since <paramref name="told"/>.</param>
    /// <param name="unbound">The languages whose resolver failed this sync as it judged or bound the tree (<see cref="CodeGraphBinding.Failed"/>): each told whole.</param>
    /// <param name="treePath">The tree, absolute.</param>
    /// <param name="run">The run whose graph it is.</param>
    /// <param name="view">The tree's view.</param>
    /// <param name="cancellationToken">Stops each resolver's telling.</param>
    /// <param name="linkedFiles">Which of <paramref name="entries"/> each resolver binds, where the tree's maker keeps it (<see cref="CodeGraphTree.LinkedFiles"/>); null to look at each entry.</param>
    /// <param name="comparing">Whether it is told for a comparison of the tree as its link holds it (<see cref="CodeGraphGenerating.Comparing"/>).</param>
    /// <param name="beneath">The lookups of the tree <paramref name="files"/> were changed from, which keep the files a telling reads (<see cref="CodeGraphGenerating.Telling"/>); null where it has none, or its own link.</param>
    /// <param name="whole">
    /// Where a telling of every project is a whole fallback - the link follows the tree's last, this tree's own, whose
    /// telling of every resolver is <paramref name="told"/> (<see cref="Tree.Generated"/>) - what is told the language of
    /// each resolver that told every project with why: it failed this sync (<see cref="WholeToldFailed"/>), that last
    /// telling failed (<see cref="WholeToldUntold"/>), or the resolver could not follow it, in its own words
    /// (<see cref="CodeGraphGenerating.ToldWhole"/>); null where none is one.
    /// </param>
    /// <returns>What each resolver's telling answered, by its language.</returns>
    private async Task<IReadOnlyDictionary<string, CodeGraphGenerated>> GeneratingAsync(
        ChangedMap<CodeGraphFile> files,
        IReadOnlyDictionary<string, CodeGraphFileEntry> entries,
        IReadOnlyDictionary<string, CodeGraphGenerated>? told,
        IReadOnlyCollection<string> changed,
        IReadOnlySet<string> unbound,
        string treePath,
        OrchestratorLayout run,
        string view,
        CancellationToken cancellationToken,
        CodeGraphLinkedFiles? linkedFiles = null,
        bool comparing = false,
        GraphLookupsKept? beneath = null,
        Action<string, string>? whole = null)
    {
        var answered = new Dictionary<string, CodeGraphGenerated>(StringComparer.Ordinal);
        var asked = new HashSet<string>(changed, StringComparer.Ordinal);
        var telling = TellingOver(beneath, files);

        foreach (var resolver in _resolvers.All)
        {
            var tree = new CodeGraphTree(treePath, ResolvedPlace(run, view, resolver), entries) { LinkedFiles = linkedFiles, MadeFrom = view == BaseView ? null : FromBase(run, resolver) };
            var last = told?.GetValueOrDefault(resolver.Language);
            var again = unbound.Contains(resolver.Language) ? WholeToldFailed
                : last?.Failed is not null && !comparing ? WholeToldUntold
                : null;
            var follows = again is null ? last : null;
            var answer = await CodeGraphResolvers.GeneratingAsync(resolver, new CodeGraphGenerating(tree, files, follows, follows is null ? [] : asked) { Telling = telling, Comparing = comparing, ToldWhole = why => whole?.Invoke(resolver.Language, why) }, cancellationToken).UnwoundAsync().ConfigureAwait(false);
            answered[resolver.Language] = answer;

            if (again is not null)
            {
                whole?.Invoke(resolver.Language, again);
            }

            // Said where a telling was tried: a comparison of a tree whose own failed says no more than its link said.
            if (answer.Failed is { } failed && follows?.Failed is null)
            {
                _output.Warn("graph", GeneratorsUntold(run, view, resolver.Language, failed));
            }

            foreach (var (path, file) in answer.Given)
            {
                Work.Step();
                files[path] = file;
                asked.Add(path);
            }
        }

        return answered;
    }

    /// <summary>
    /// The files that may be among those a telling of generators reads: each <paramref name="beneath"/>, the lookups of the tree
    /// <paramref name="files"/> were changed from, says one of, and each that changed since; null where there are none, or they do
    /// not read, which the link made over them says.
    /// </summary>
    private static IReadOnlyCollection<string>? TellingOver(GraphLookupsKept? beneath, ChangedMap<CodeGraphFile> files)
    {
        try
        {
            return beneath is null ? null : new SortedSet<string>(LinkKeptFile.Open(beneath).Generating().Concat(files.Changed), StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is InvalidDataException || KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Where <paramref name="resolver"/> keeps what it asks of the projects of the tree of <paramref name="run"/>'s view
    /// <paramref name="view"/>: its language's folder under the view's (<see cref="OrchestratorLayout.GraphResolvedDirectory"/>) -
    /// the one place a bind writes its records, and a judgement, a telling of the generators and a telling of the build units
    /// read them.
    /// </summary>
    private static string ResolvedPlace(OrchestratorLayout run, string view, ICodeGraphResolver resolver) => Path.Combine(run.GraphResolvedDirectory(view), resolver.Language);

    /// <summary>Where <paramref name="resolver"/> keeps what it asked of the main checkout of <paramref name="run"/>, which each view of an agent's tree is made over (<see cref="CodeGraphTree.MadeFrom"/>).</summary>
    private static CodeGraphMadeFrom FromBase(OrchestratorLayout run, ICodeGraphResolver resolver) => new(ResolvedPlace(run, BaseView, resolver), Stays: true);

    /// <summary>The main checkout's root, where <paramref name="tree"/> is another worktree of it (<see cref="CodeGraphTree.Main"/>); null of its own.</summary>
    private string? MainOf(string tree, HarnessLayout repository)
        => PathCase.Nearest(_fileSystem, tree).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository.MainCheckoutRoot))) ? null : repository.MainCheckoutRoot;

    /// <summary>No resolver failed: a telling of a tree's generators where no resolver bound it this sync (<see cref="GeneratingAsync"/>).</summary>
    private static readonly IReadOnlySet<string> NoneUnbound = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The view a request of <paramref name="agent"/>'s tree - the base's where it names none - reads, as its last sync left it
    /// (<see cref="ViewRead"/>): the tree's own as this process last linked it; else its own as its records say - an agent's
    /// view the overlay of its record over the base's manifest it stands on; else the base's, as this process last linked it,
    /// else as its manifest says. None where the run has no graph. The one owner of which view the settings
    /// (<see cref="SettingsOf"/>, <see cref="Sync.Settings"/>) and the build units (<see cref="UnitsOfAsync(CodebaseGraphSync, IReadOnlySet{string}, IReadOnlySet{string}, CancellationToken)"/>)
    /// of a request's files are of, so a side is never read with one view's settings under another's units.
    /// </summary>
    private ViewRead? ViewOf(OrchestratorLayout run, string? agent, CancellationToken cancellationToken)
    {
        var graph = GraphOf(run);

        if ((agent is null ? graph.Base : graph.Views.GetValueOrDefault(agent)) is { } held)
        {
            return new ViewRead(held.Name, held.Entries, held);
        }

        var (manifest, record) = (ManifestOrNull(run), agent is null ? null : ViewOrNull(run, agent));

        // The two are one reading: where a sync of the base came between them, both are read again where no process writes either.
        if (agent is not null && manifest is not null && record is not null && record.Base != manifest.Digest)
        {
            (manifest, record, _) = _store.ReadGraphViewOnItsBase(run, agent, cancellationToken);
        }

        if (agent is not null && manifest is not null && record is not null && record.Base == manifest.Digest)
        {
            return new ViewRead(agent, record.Whole(manifest.Files), null);
        }

        return graph.Base is { } based ? new ViewRead(based.Name, based.Entries, based)
            : manifest is not null ? new ViewRead(BaseView, manifest.Files, null)
            : null;
    }

    /// <summary>A view a request reads (<see cref="ViewOf"/>).</summary>
    /// <param name="Name">The view: <c>base</c>, or the agent's name.</param>
    /// <param name="Entries">Every file it keeps.</param>
    /// <param name="Held">The view as this process last linked it; null where it is read of its records.</param>
    private sealed record ViewRead(string Name, IReadOnlyDictionary<string, CodeGraphFileEntry> Entries, Tree? Held);

    /// <summary>
    /// What each side of a change of <paramref name="request"/>'s tree is read under (<see cref="SideUnits"/>): the build units each
    /// language's resolver tells of the view the request reads (<see cref="ViewOf"/>), with <paramref name="changed"/>, the
    /// files the change compares, beside its own, and those it takes out (<paramref name="takenOut"/>); none where the run has no graph, which names nothing under a unit.
    /// </summary>
    private async Task<SideUnits> UnitsOfAsync(CodebaseGraphSync request, IReadOnlySet<string> changed, IReadOnlySet<string> takenOut, CancellationToken cancellationToken)
    {
        var run = request.Run;
        var tree = request.Tree;

        if (ViewOf(run, request.Agent, cancellationToken) is not { } view)
        {
            return SideUnits.None;
        }

        return await UnitsOfAsync(run, view.Name, tree, view.Entries, path => view.Held?.Files?.GetValueOrDefault(path)?.Extract ?? Stored(path), changed, takenOut, request.Shape, cancellationToken, view.Held?.LinkedFiles).ConfigureAwait(false);

        // The extract the records hold of the file at path, as any read of the graph outside a sync's link finds it (ReadExtract);
        // null where they hold none, or one that does not read - taken out and said, or said not taken out and marked for the
        // graph's next sync to make again where the mark could be written: that file is then told its units as one
        // the last bind never saw is - by the records that bind kept, its project's listing of it, else the folders that hold
        // it (ICodeGraphResolver.UnitsOfAsync) -, never as declaring nothing.
        FileExtract? Stored(string path)
            => view.Entries.TryGetValue(path, out var entry) && entry.Extract is { } name ? ReadExtract(run, name, path, cancellationToken)?.Extract : null;
    }

    /// <summary>
    /// What each side of a change of the tree at <paramref name="tree"/> is read under (<see cref="SideUnits"/>): the build units
    /// each language's resolver tells (<see cref="ICodeGraphResolver.UnitsOfAsync"/>) of the view <paramref name="view"/> of its
    /// files <paramref name="entries"/>, of which the graph holds <paramref name="held"/>, the records its last bind kept under
    /// its place - with <paramref name="changed"/>, the files the change compares, beside its own, and <paramref name="takenOut"/>, those of them it takes out, each of the languages
    /// <paramref name="shape"/> gives its path to; <paramref name="linked"/>,
    /// which of the entries each resolver binds where the view holds it (<see cref="CodeGraphTree.LinkedFiles"/>), names the
    /// tree the records must stand for (<see cref="CodeGraphTree.DigestFor"/>) with no look at every entry.
    /// </summary>
    private async Task<SideUnits> UnitsOfAsync(OrchestratorLayout run, string view, string tree, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, Func<string, FileExtract?> held, IReadOnlySet<string> changed, IReadOnlySet<string> takenOut, CodebaseGraphShape shape, CancellationToken cancellationToken, CodeGraphLinkedFiles? linked = null)
    {
        var byLanguage = new Dictionary<string, Func<string, CodeGraphUnits>>(StringComparer.Ordinal);

        foreach (var resolver in _resolvers.All)
        {
            var units = await CodeGraphResolvers.UnitsOfAsync(resolver, new CodeGraphTree(tree, ResolvedPlace(run, view, resolver), entries) { LinkedFiles = linked, TakenOut = takenOut, MadeFrom = view == BaseView ? null : FromBase(run, resolver) }, held, changed, path => _extractors.LanguagesOf(path, shape.Languages, shape.Claims), cancellationToken).ConfigureAwait(false);

            foreach (var language in resolver.Languages)
            {
                byLanguage[language] = units;
            }
        }

        return new(byLanguage);
    }

    /// <summary>
    /// The build units a side of a change is read under (<see cref="CodeFileInput.Units"/>), by its language's resolver
    /// (<see cref="ICodeGraphResolver.UnitsOfAsync"/>): what makes what it declares named as the tree's graph names its file's
    /// declarations, so the views of it before and after a change are the graph's own. A file of a language no resolver binds
    /// is read alone, as a sync reads it.
    /// </summary>
    /// <param name="byLanguage">The units each resolver tells of a file, by its language.</param>
    private sealed class SideUnits(IReadOnlyDictionary<string, Func<string, CodeGraphUnits>> byLanguage)
    {
        /// <summary>Every file read alone: of a run that has no graph.</summary>
        public static SideUnits None { get; } = new(new Dictionary<string, Func<string, CodeGraphUnits>>(StringComparer.Ordinal));

        /// <summary>The units the file at <paramref name="path"/>, read by <paramref name="language"/>'s implementation, is read under.</summary>
        public CodeGraphUnits Of(string language, string path) => byLanguage.TryGetValue(language, out var units) ? units(path) : CodeGraphUnits.Alone;
    }

    /// <summary>
    /// The settings the files of <paramref name="request"/>'s tree were read with (<see cref="CodeGraphSettings"/>), of the view the
    /// request reads (<see cref="ViewOf"/>): as this process last linked it, else as its records say, of each file an
    /// implementation that gives settings read (<see cref="ICodeGraphExtractor.Gives"/>), the few a tree holds, alone looked
    /// at; none where the run has no graph.
    /// One of those whose extract none of the records holds that reads (<see cref="ReadExtract"/>), and one that may give
    /// settings the records hold as given to no implementation (<see cref="UntoldGiver"/>), as the sync that linked the tree
    /// holds it, is untold (<see cref="CodeGraphSettings.Untold"/>), never taken as giving none: a file it governs is read as
    /// one whose settings are not known (<see cref="Read(string, string, CodeText, string?, long, CodebaseGraphShape, DateTime?, CodeGraphSettings, CodeGraphReadings, SideUnits?, bool)"/>).
    /// </summary>
    private CodeGraphSettings SettingsOf(CodebaseGraphSync request, CancellationToken cancellationToken)
    {
        if (ViewOf(request.Run, request.Agent, cancellationToken) is not { } view)
        {
            return CodeGraphSettings.None;
        }

        if (view.Held?.Settings is { } settings)
        {
            return settings;
        }

        var entries = view.Entries;

        var given = new List<(string Path, FileExtract? Extract)>();
        var untold = new List<UntoldSettings>();

        foreach (var (path, entry) in entries)
        {
            if (UntoldGiver(path, entry, request.Shape) is { } unread)
            {
                untold.Add(unread);
                continue;
            }

            if (entry is not { Language: { } language, Extract: { } name } || _extractors.Find(language) is not { Gives.Count: > 0 } extractor)
            {
                continue;
            }

            if (ReadExtract(request.Run, name, path, cancellationToken) is { } stored)
            {
                given.Add((path, stored.Extract));
            }
            else
            {
                untold.Add(new UntoldSettings(path, extractor.Gives, "the graph holds it as read, and no extract of it reads"));
            }
        }

        return CodeGraphSettings.Of(given, untold);
    }

    /// <summary>
    /// Each blob of <paramref name="held"/> read as a sync reads a file, as the file at the path that names it: an
    /// implementation's answer may read the path. Every blob is read, whatever its size, its bytes let go once its extracts
    /// are made (<see cref="EachBlobAsync"/>); with the settings the tree's own files were read with (<see cref="SettingsOf"/>)
    /// and under the build units the tree's graph names its file's declarations under (<see cref="SideUnits"/>), so what is
    /// made of a side is what the tree's graph makes of its file.
    /// </summary>
    /// <param name="tree">A tree of the repository that holds them.</param>
    /// <param name="held">Each path with its blob.</param>
    /// <param name="shape">How the workflow shapes the graph.</param>
    /// <param name="settings">The settings the tree's configurations give its files (<see cref="CodeGraphSettings"/>).</param>
    /// <param name="readings">What the tree whose graph the sides are of reads its files with (<see cref="CodeGraphReadings"/>), made ready for them here.</param>
    /// <param name="units">The build units each file is read under.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    private async Task<IReadOnlyDictionary<(string Path, string Blob), SideRead>> BlobSidesAsync(string tree, IReadOnlyList<(string Path, string Blob)> held, CodebaseGraphShape shape, CodeGraphSettings settings, CodeGraphReadings readings, SideUnits units, CancellationToken cancellationToken)
    {
        await ReadyAsync(readings, held.Select(one => one.Path), shape, cancellationToken).ConfigureAwait(false);
        List<string> blobs = [.. held.Select(one => one.Blob).Distinct(StringComparer.Ordinal)];
        IReadOnlyList<long?> sizes = blobs.Count == 0 ? [] : await _gitClient.ReadBlobSizesAsync(tree, blobs, cancellationToken).ConfigureAwait(false);
        var pathsOf = held.ToLookup(one => one.Blob, one => one.Path, StringComparer.Ordinal);
        var sides = new Dictionary<(string Path, string Blob), SideRead>();

        // A blob no array of bytes holds is not read, whichever file it is of: every other side is told all the same.
        var past = blobs.Zip(sizes).ToLookup(one => one.Second > Array.MaxLength);

        foreach (var (blob, size) in past[true])
        {
            foreach (var path in pathsOf[blob])
            {
                sides[(path, blob)] = new SideRead(Held: true) { Why = string.Create(CultureInfo.InvariantCulture, $"its blob is {size:N0} bytes long, past the longest array .NET makes") };
            }
        }

        await EachBlobAsync(
            tree,
            [.. past[false].Select(one => one.First)],
            [.. past[false].Select(one => one.Second)],
            (blob, contents) =>
            {
                foreach (var path in pathsOf[blob])
                {
                    if (contents is not { } bytes)
                    {
                        sides[(path, blob)] = SideRead.NoBlob;
                        continue;
                    }

                    var decoded = CodeFileText.Decode(bytes, CharsetOf(readings, path, shape));
                    sides[(path, blob)] = SideOf(Read(path, blob, decoded, bytes.Length, shape, written: null, settings, readings, units), decoded, FileContentHash.Of(bytes));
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
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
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
    private async Task<SideRead> FileSideAsync(CodeFileSide side, Func<CodeFileDecoding, long, string, SideRead> read, CancellationToken cancellationToken, Func<CharacterSet?>? said = null)
    {
        var (digest, (file, why)) = side switch
        {
            CodeFileSide.Bytes bytes => (bytes.Digest, (bytes.At, (string?)null)),
            CodeFileSide.Copied copied => (copied.Digest, await copied.CopyAsync(cancellationToken).ConfigureAwait(false)),
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Not a side held by a file."),
        };

        return file is null
            ? new SideRead(Held: true) { Why = why }
            : await DecodedAsync(file, digest, (decoded, length) => read(decoded, length, digest), cancellationToken, said).ConfigureAwait(false);
    }

    /// <summary>
    /// The file at <paramref name="file"/> as <paramref name="read"/> reads it once decoded, given its size too - not read
    /// where it is gone, cannot be read, or no longer holds the content <paramref name="digest"/> names where that is given,
    /// which is asked once it was read, so what was read is that content.
    /// </summary>
    private async Task<SideRead> DecodedAsync(string file, string? digest, Func<CodeFileDecoding, long, SideRead> read, CancellationToken cancellationToken, Func<CharacterSet?>? said = null)
    {
        try
        {
            if (_fileSystem.StandingOf(file) is not { } standing)
            {
                return new SideRead(Held: true) { Why = "it is no longer there" };
            }

            SideRead side;

            using (var decoded = await CodeFileText.DecodeAsync(_fileSystem, file, standing.Length, cancellationToken, said).ConfigureAwait(false))
            {
                side = read(decoded, standing.Length);
            }

            return digest is null || (await FileContentHash.OfAsync(_fileSystem, file, cancellationToken).ConfigureAwait(false)).Content == digest
                ? side with { Digest = digest }
                : new SideRead(Held: true) { Why = "it holds other content now than when it was weighed" };
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
    /// where no implementation read it or it is kept out as generated code, none and why: kept out, its language and its whole
    /// text are kept all the same, for its build compiles it.
    /// </summary>
    private SideRead SideOf(FileRead read, CodeFileDecoding decoded, string digest)
        => read is { Stored: { } stored, Lines: { } lines } && !string.Equals(read.Entry.State, CodeFileStates.Generated, StringComparison.Ordinal)
            ? new SideRead(Held: true) { Digest = digest, Text = new CodeFileRead(stored.Extract, lines), Language = read.Entry.Language, Entry = read.Entry, Whole = WholeOf(read.Entry.Language, decoded) }
            : new SideRead(Held: true)
            {
                Digest = digest,
                Why = Unextracted(read.Entry.State, read.Entry.Why),
                Binary = string.Equals(read.Entry.State, CodeFileStates.Binary, StringComparison.Ordinal),
                Language = read.Entry.Language,
                Entry = read.Entry,
                Whole = WholeOf(read.Entry.Language, decoded),
            };

    /// <summary>The whole text of a side read as <paramref name="language"/>, where a resolver binds that language: what it is bound of; null otherwise, and where no string is so long.</summary>
    private string? WholeOf(string? language, CodeFileDecoding decoded)
        => decoded.Text is { Length: <= Processes.ProcessRunner.LongestLine } text && _resolvers.Of(language) is not null ? text.Substring(0, text.Length) : null;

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

        /// <summary>The implementation that read it, of one kept out as generated code too; null where none did.</summary>
        public string? Language { get; init; }

        /// <summary>Its text whole, where a resolver binds its language (<see cref="ICodeGraphResolver.BindVersionAsync"/>); null otherwise, and where it holds no file.</summary>
        public string? Whole { get; init; }

        /// <summary>What a version made of it holds of it, where a resolver binds its language: no file, its whole text, or one that was not read, with why.</summary>
        public CodeGraphSideText Bound => !Held ? CodeGraphSideText.Nothing
            : Whole is { } whole ? new CodeGraphSideText.Whole(whole)
            : new CodeGraphSideText.Unread(Why ?? "its text is longer than any string .NET makes");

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
    private async Task<IReadOnlyList<string>?> LinesNowAsync(string absolute, string? charset, CancellationToken cancellationToken)
    {
        try
        {
            if (_fileSystem.StandingOf(absolute) is not { } standing)
            {
                return null;
            }

            // The lines are kept past the text, which lets go of what it reads once it is disposed: the comparison holds them.
            using var decoded = await CodeFileText.DecodeAsync(_fileSystem, absolute, standing.Length, cancellationToken, CharacterSet.Asked(charset)).ConfigureAwait(false);
            return decoded.IsRead ? [.. decoded.Text.Lines] : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
    /// <param name="decoded">What the bytes are to the graph (<see cref="CodeFileText.Decode"/>, <see cref="CodeFileText.DecodeAsync(FileSystem.IFileSystem, string, long, CancellationToken, Func{CharacterSet?}?)"/>).</param>
    /// <param name="length">How many bytes they are.</param>
    /// <param name="shape">What the workflow's <c>codebaseGraph</c> says: the languages it uses, and whether generated code is kept out.</param>
    /// <param name="written">When the file was written, which its entry records; null for a blob.</param>
    /// <param name="settings">The settings the tree's configurations give its files (<see cref="CodeGraphSettings"/>).</param>
    /// <param name="units">
    /// The build units a side of a change is read under, as its tree's graph names its file's declarations (<see cref="SideUnits"/>);
    /// null for a sync's read of the file, its resolver naming it as it binds it.
    /// </param>
    /// <param name="readings">What the tree's files are read with (<see cref="CodeGraphReadings"/>), made ready for the file (<see cref="ReadyAsync"/>).</param>
    /// <param name="leave">Whether a file whose language's resolver reads it itself is left to it (<see cref="ICodeGraphResolver.ReadsEach"/>): its entry as it would be, and no extract made.</param>
    private FileRead Read(string path, string blob, CodeFileDecoding decoded, long length, CodebaseGraphShape shape, DateTime? written, CodeGraphSettings settings, CodeGraphReadings readings, SideUnits? units = null, bool leave = false)
    {
        if (!decoded.IsRead)
        {
            return new FileRead(new CodeGraphFileEntry(blob, decoded.State, length) { Why = decoded.Why, Mtime = written }, null, true, null);
        }

        try
        {
            return Read(path, blob, decoded.Text, decoded.Charset, length, shape, written, settings, readings, units, leave);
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
    /// claims it (<see cref="Read(string, string, CodeFileDecoding, long, CodebaseGraphShape, DateTime?, CodeGraphSettings, CodeGraphReadings, SideUnits?, bool)"/>),
    /// read by position - its lines are the text's, made strings only as they are read - with the settings of each kind it
    /// takes that <paramref name="settings"/> give the file, and under the build units <paramref name="units"/> tell of it, whose
    /// digest its extract's name and its entry hold. A side whose units are untold is not read: what it declares cannot be named
    /// as its graph names it, so it is not compared - a doubt, with why. It is read by the reading of its tree that governs it
    /// (<see cref="CodeGraphReadings.Of"/>), whose key its extract's name and its entry hold; one whose reading cannot be had is
    /// not read, with why, and tried again.
    /// </summary>
    private FileRead Read(string path, string blob, CodeText text, string? charset, long length, CodebaseGraphShape shape, DateTime? written, CodeGraphSettings settings, CodeGraphReadings readings, SideUnits? units, bool leave)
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

        // Settings a configuration that governs the file may give that are untold are not known, so the file is not read as if
        // it gave none: it is not read, with why, and tried again.
        if (settings.UntoldFor(path, extractor.Takes) is { } untold)
        {
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = $"the settings it is read with are untold: '{untold.Path}' may give them, and {untold.Why}", Mtime = written }, null, false, lines)
            {
                Untold = (extractor.Takes, untold),
            };
        }

        var (reader, key, unreadable, names) = readings.Of(extractor, path);

        if (unreadable is not null)
        {
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = $"the reading of its tree cannot be had: {unreadable}", Mtime = written }, null, false, lines);
        }

        var given = settings.For(path, extractor.Takes);
        var under = units?.Of(extractor.Language, path) ?? CodeGraphUnits.Alone;

        if (under.Untold is { } unknown)
        {
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = $"the build units its code is compiled into are not known: {unknown}", Mtime = written }, null, false, lines);
        }

        // The units it is read under are part of what its extract is of, a line of each: so a side's extract is never named as
        // one a sync keeps, which reads alone, and a view that holds no extract of the side - one kept out as generated code -
        // finds none by its name (CodebaseGraphRead.Extract). What its units see is no part of it: nothing reads a side's
        // name but that look-up, which misses whatever they see.
        var digest = CodeGraphReadings.Digest(given.Digest, under.Lines, CodeGraphReadings.KeyIn(key, charset));

        if (leave && !reader.MayBeGenerated(path, text) && _resolvers.Of(extractor.Language) is { ReadsEach: true })
        {
            return new FileRead(EntryOf(null), null, true, lines);
        }

        FileExtract extract;

        try
        {
            // A side of a change tells each declaration's own code too: what the change is told by (CodebaseCodeChanges).
            var input = new CodeFileInput(path, text) { Settings = given.Settings, Units = under.Names, Type = under.Type, Names = names, Compared = units is not null };
            extract = reader.Extract(input).WithDigests(text);

            if (input.Compared && extract.Codes is null)
            {
                extract = CodeOwnCode.Told(extract, reader.TokensOf(input) ?? CodeTokens.Lines(text));
            }

            // What a name it writes may be bound to is what its units see, as the records of their builds say.
            if (under.Sees is { } sees)
            {
                extract = extract with { Sees = sees };
            }
        }
        catch (Exception ex) when (!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex, length) && ex is not (CodeTextChangedException or UntoldPathException))
        {
            // The contract's kit holds every implementation to answering for any text; one that throws is a defect of
            // it, said for the one file and never the end of the sync.
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = $"its implementation '{extractor.Language}' failed on it: {KnownCauses.OfItsLength(ex, length)}", Mtime = written }, null, false, lines);
        }

        var stored = new CodeGraphStoredExtract(CodeGraphManifest.CurrentSchema, extractor.Language, extractor.Version, blob, path, lines.Count, extract) { Settings = digest };

        // A file gives settings only of a kind its implementation says it gives: those alone a graph read from its records looks
        // at to know what its files were read with (SettingsOf).
        if ((stored.Problem() ?? (extract.Gives is { } gives && !extractor.Gives.Contains(gives.Kind, StringComparer.Ordinal) ? $"it gives settings of '{gives.Kind}', which '{extractor.Language}' does not say it gives" : null)) is { } wrong)
        {
            return new FileRead(new CodeGraphFileEntry(blob, CodeFileStates.Unreadable, length) { Why = $"its implementation '{extractor.Language}' answered what is no extract: {wrong}", Mtime = written }, null, false, lines);
        }

        return new FileRead(EntryOf(extract.Generated), stored, true, lines);

        // A file read keeps why it is generated, where its implementation said, in its why: the mark a later sync keeps.
        CodeGraphFileEntry EntryOf(string? generated) => new(blob, StateOf(extractor, generated is not null, shape), length)
        {
            Language = extractor.Language,
            Why = generated,
            Lines = lines.Count,
            Mtime = written,
            Extract = CodeGraphIds.ExtractName(blob, path, extractor.Language, extractor.Version, digest),
            Settings = digest,
            App = reader.AppOf(path, text),
            Charset = charset,
        };
    }

    /// <summary>
    /// Makes <paramref name="readings"/> ready for the files at <paramref name="paths"/>: each reading that governs an
    /// implementation that may read one of them (<see cref="CodeGraphExtractors.ClaimantsOf"/>, the fallback among them) asked once.
    /// </summary>
    private Task ReadyAsync(CodeGraphReadings readings, IEnumerable<string> paths, CodebaseGraphShape shape, CancellationToken cancellationToken)
        => readings.ReadyAsync(
            paths.SelectMany(path => _extractors.ClaimantsOf(path, shape.Claims).Select(claimant => (claimant.Extractor, path)).Append((_extractors.Fallback, path))),
            cancellationToken);

    /// <inheritdoc/>
    public Func<string, Func<CharacterSet?>?> CharsetsOf(CodebaseGraphSync request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var readings = new CodeGraphReadings(_resolvers.All, request.Tree, resolver => ResolvedPlace(request.Run, request.Agent ?? BaseView, resolver), MainOf(request.Tree, request.Repository), isKept: false);
        return path => CharsetOf(readings, path, request.Shape);
    }

    /// <summary>What says the character set of the file at <paramref name="path"/>, asked only where its bytes are neither UTF-8 nor UTF-16 (<see cref="CodeGraphReadings.CharsetOf"/>).</summary>
    private Func<CharacterSet?>? CharsetOf(CodeGraphReadings readings, string path, CodebaseGraphShape shape)
        => readings.CharsetOf(_extractors.ClaimantsOf(path, shape.Claims).Select(claimant => claimant.Extractor.Language));

    /// <summary>What the files of <paramref name="tree"/> are read with, as the view <paramref name="request"/> reads keeps it.</summary>
    private CodeGraphReadings ReadingsOf(CodebaseGraphSync request, string tree, CancellationToken cancellationToken)
        => new(_resolvers.All, tree, ViewOf(request.Run, request.Agent, cancellationToken) is { } view ? resolver => ResolvedPlace(request.Run, view.Name, resolver) : null, MainOf(tree, request.Repository));

    /// <summary>What reading a file's bytes made: its entry, its extract where one was made, whether the bytes decided the entry, and its lines where it decoded.</summary>
    private sealed record FileRead(CodeGraphFileEntry Entry, CodeGraphStoredExtract? Stored, bool Settled, IReadOnlyList<string>? Lines)
    {
        /// <summary>Where it was not read as its settings are untold: the kinds its implementation takes, and the file that governs it (<see cref="CodeGraphSettings.UntoldFor"/>).</summary>
        public (IReadOnlyList<string> Takes, UntoldSettings By)? Untold { get; init; }
    }

    /// <summary>
    /// The file at <paramref name="path"/> as one that may give settings whose settings are untold (<see cref="CodeGraphSettings.Untold"/>):
    /// where <paramref name="entry"/> holds it given to no implementation (<see cref="CodeFileStates.Untold"/>) and one
    /// <paramref name="shape"/> uses that claims it gives a kind (<see cref="CodeGraphExtractors.MayGive"/>), what it may give,
    /// with what the graph could not read of it; null otherwise. The one rule of it, in a sync and in a read of its records.
    /// </summary>
    private UntoldSettings? UntoldGiver(string path, CodeGraphFileEntry entry, CodebaseGraphShape shape)
        => CodeFileStates.Untold(entry.State) && _extractors.MayGive(path, shape.Languages, shape.Claims) is { Count: > 0 } kinds
            ? new UntoldSettings(path, kinds, CodebaseAffected.CouldNotRead(entry))
            : null;

    /// <summary>
    /// <paramref name="resolvers"/>, each of a language an implementation of <paramref name="extractors"/> reads; refused, its
    /// language named, where none of the languages of one is read - no file of any of which the graph holds, so it could bind none: wiring
    /// that cannot be, told where the service is made, never passed over in silence at each sync. One that binds several, one of
    /// which none reads, binds the files of the others.
    /// </summary>
    private static CodeGraphResolvers Readable(CodeGraphResolvers resolvers, CodeGraphExtractors extractors)
    {
        ArgumentNullException.ThrowIfNull(resolvers);
        ArgumentNullException.ThrowIfNull(extractors);

        return resolvers.All.FirstOrDefault(resolver => resolver.Languages.All(language => extractors.Find(language) is null))?.Language is { } unread
            ? throw new ArgumentException($"the resolver of the language '{unread}' binds files no implementation of the graph reads", nameof(resolvers))
            : resolvers;
    }

    /// <summary>The state a file read by <paramref name="extractor"/> is in.</summary>
    private static string StateOf(ICodeGraphExtractor extractor, bool generated, CodebaseGraphShape shape)
        => generated && shape.ExcludeGenerated ? CodeFileStates.Generated
            : extractor.Claims.Fallback ? CodeFileStates.Listed
            : extractor.Outlines ? CodeFileStates.Outlined
            : CodeFileStates.Parsed;

    /// <summary>
    /// The extract <paramref name="name"/> of <paramref name="path"/> in <paramref name="run"/>'s graph, where it reads as the
    /// one that name is made of - its path, and the blob, the implementation and the version its name says - and null where
    /// it is none or another file's, which a sync makes again from its file as one not there; null with why
    /// (<paramref name="unread"/>) where one is there that does not read as one, never taken in silence for none: its caller
    /// says what becomes of it - a sync's link makes it again (<see cref="Sync"/>), a read of the graph takes it out
    /// (<see cref="ReadExtract"/>). One that could not be read at all is no extract that does not read, and fails the sync.
    /// </summary>
    private CodeGraphStoredExtract? ExtractOrNull(OrchestratorLayout run, string name, string path, out string? unread) => ExtractOrNull(run, name, path, out unread, out _);

    /// <summary>
    /// The extract <paramref name="name"/> of <paramref name="path"/>, as <see cref="ExtractOrNull(OrchestratorLayout, string, string, out string?)"/>
    /// reads it, with how its file stood as it was read (<paramref name="read"/>): what takes it out where it does not read.
    /// </summary>
    private CodeGraphStoredExtract? ExtractOrNull(OrchestratorLayout run, string name, string path, out string? unread, out FileStanding? read)
        => _store.ReadGraphExtract(run.GraphExtractFile(name), out unread, out read) is { } stored
            && stored.Path == path
            && CodeGraphIds.ExtractName(stored.Blob, stored.Path, stored.Language, stored.Version, stored.Settings) == name
            ? stored
            : null;

    /// <summary>
    /// The extract <paramref name="name"/> of <paramref name="path"/> as a read of <paramref name="run"/>'s graph outside a
    /// sync's link finds it (<see cref="TakenOutUnread"/>) - a read only, a check's answer, the settings and the build units
    /// of the records, a view linked in memory: one there that does not read as one is taken out of the graph and said, with why. Null where none
    /// reads: what the file holds is then untold to the read - never taken for nothing - which answers it so: named by every
    /// ask of what changes affect, choosing no test (<see cref="CodebaseAffected"/>, through <see cref="CodebaseGraphQueries.Unheld"/>), and settings
    /// that are not known (<see cref="CodeGraphSettings.Untold"/>); and made again by the graph's next sync, which finds it
    /// not there (<see cref="Sync"/>'s <c>Present</c>) - so it is said once, and no read after takes it for one that is there.
    /// One that could not be taken out is untold to the read all the same, and said with why it could not; it is marked for
    /// the graph's next sync to make again - which would otherwise take the file there for one present - where the mark
    /// could be written, and the next read that meets it tries again (<see cref="GraphExtractLeft.TakeOutOf"/> and
    /// <see cref="GraphExtractLeft.ThenOf"/>, the one wording of each).
    /// </summary>
    private CodeGraphStoredExtract? ReadExtract(OrchestratorLayout run, string name, string path, CancellationToken cancellationToken)
    {
        if (TakenOutUnread(run, name, path, cancellationToken, out var unread, out var left) is { } stored)
        {
            return stored;
        }

        if (unread is not null)
        {
            _output.Warn(
                "graph",
                $"'{run.GraphExtractFile(name)}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {unread}. "
                    + $"It {GraphExtractLeft.TakeOutOf(left)}; what '{path}' holds is untold here; {GraphExtractLeft.ThenOf([left])}.");
        }

        return null;
    }

    /// <summary>
    /// The extract <paramref name="name"/> of <paramref name="path"/> where it reads
    /// (<see cref="ExtractOrNull(OrchestratorLayout, string, string, out string?, out FileStanding?)"/>); null where it does
    /// not - one there that does not read as one taken out of the graph (<see cref="TakenOut"/>), with why
    /// (<paramref name="unread"/>), for its caller to say.
    /// </summary>
    private CodeGraphStoredExtract? TakenOutUnread(OrchestratorLayout run, string name, string path, CancellationToken cancellationToken, out string? unread, out GraphExtractLeft? left)
    {
        left = null;

        if (ExtractOrNull(run, name, path, out unread, out var read) is { } stored)
        {
            return stored;
        }

        if (unread is not null)
        {
            left = TakenOut(run, name, path, read, cancellationToken);
        }

        return null;
    }

    /// <summary>
    /// Takes the extract <paramref name="name"/> of <paramref name="path"/>, found not to read, out of the graph - the very file read alone, as it stood
    /// as it was read (<paramref name="read"/>; <see cref="OrchestrationStore.DeleteGraphExtract"/>): the one place a read
    /// outside a sync's link takes one out. Its moves wait while another program holds a file they rename, each wait told,
    /// until <paramref name="cancellationToken"/> - the caller's stop: the asking call's for a read of a view as asked
    /// (<see cref="CodebaseGraphRead.AskedBy"/>) - ends it, which leaves it as a failed move does. A
    /// take-out that could not be done fails no read: why is answered for its caller to say beside the rest, the file left
    /// there and marked for the graph's next sync to make again where the mark could be written - a sync of a process that
    /// linked its file already reads it no more (<see cref="Sync"/>'s <c>LinkAsync</c>), and one that finds it there would
    /// take it for present but for its mark; where it could not, why is said too - and the next read that meets it tries
    /// again. One found not to read that was not there as its standing was
    /// looked at is never said taken out: nothing confirms which file was read, so it is left so.
    /// </summary>
    /// <returns>Why it could not be taken out, and whether it is marked; null where it is out of the graph.</returns>
    private GraphExtractLeft? TakenOut(OrchestratorLayout run, string name, string path, FileStanding? read, CancellationToken cancellationToken)
        => _store.DeleteGraphExtract(run, name, path, read, cancellationToken);

    /// <summary>
    /// The refusal of a check of the files an answer names (<see cref="CheckAsync"/>) whose view holds files as read whose
    /// extracts are untold (<paramref name="untold"/>): each named, with why - not there, or there and not reading, taken out
    /// of the graph (<see cref="TakenOut"/>) or said with why it could not be - and what becomes of them, as every read says
    /// it (<see cref="GraphExtractLeft.TakeOutOf"/>, <see cref="GraphExtractLeft.ThenOf"/>). Made once the view's
    /// gate is let go: a take-out's move waits while another program holds its file, and no request of the view waits behind
    /// it.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">The view checked, as its refusal names it.</param>
    /// <param name="untold">Each file named whose extract is untold, in the order the check named them.</param>
    /// <param name="cancellationToken">Ends a take-out's wait: the caller's stop.</param>
    private HarnessException UntoldRefusal(OrchestratorLayout run, string view, IReadOnlyList<UntoldExtract> untold, CancellationToken cancellationToken)
    {
        var said = new List<string>(untold.Count);

        // What each take-out left there, none where nothing was there or it was taken out: what becomes of them is said by it.
        var lefts = new List<GraphExtractLeft?>(untold.Count);

        foreach (var (path, name, why, read) in untold)
        {
            var left = why is null ? null : TakenOut(run, name, path, read, cancellationToken);
            lefts.Add(left);
            said.Add(why is null
                ? $"'{path}' as read, and its extract '{run.GraphExtractFile(name)}' is not there"
                : $"'{path}' as read, and its extract '{run.GraphExtractFile(name)}' does not read as one: {why} - it {GraphExtractLeft.TakeOutOf(left)}");
        }

        var (one, holds) = said.Count == 1 ? ("it", "it holds") : ("them", "they hold");

        return new HarnessException(
            HarnessExit.Refused,
            $"the codebase graph's view '{view}' holds {ReportText.Clauses(said)}: what {holds} is untold, so the check of the files an answer names refuses {one} rather than answer {one} as holding nothing; {GraphExtractLeft.ThenOf(lefts)}");
    }

    /// <summary>
    /// What a check of a view's files found (<see cref="Sync.CheckAsync"/>), the tree it looked at with it: its answer, its
    /// read holding the extracts the files name; or the files named whose extracts are untold, its read held - this process
    /// still a sync under way, which no sweep comes between - until their refusal is made, and let go then, whatever the
    /// making of it meets: never both, so no read is left open beside a refusal.
    /// </summary>
    /// <param name="Tree">The tree the check looked at, written again where any file moved.</param>
    private abstract record CheckFound(Tree Tree)
    {
        /// <summary>The answer; or, where the files' extracts are untold, the refusal <paramref name="refusal"/> makes of them, raised.</summary>
        /// <param name="refusal">The refusal of the files named whose extracts are untold, in the order the check named them.</param>
        public abstract CodebaseGraphChecked AnswerOr(Func<IReadOnlyList<UntoldExtract>, Exception> refusal);

        /// <summary>A check answered: its read holds the extracts the files name.</summary>
        /// <param name="Tree">The tree the check looked at.</param>
        /// <param name="Checked">The answer.</param>
        public sealed record Answered(Tree Tree, CodebaseGraphChecked Checked) : CheckFound(Tree)
        {
            /// <inheritdoc/>
            public override CodebaseGraphChecked AnswerOr(Func<IReadOnlyList<UntoldExtract>, Exception> refusal) => Checked;
        }

        /// <summary>A check that names files whose extracts are untold: it gives no answer, and holds nothing of the graph once refused.</summary>
        /// <param name="Tree">The tree the check looked at.</param>
        /// <param name="Files">Each file named whose extract is untold, in the order the check named them.</param>
        /// <param name="Read">The check's read, held until the refusal is made.</param>
        public sealed record Untold(Tree Tree, IReadOnlyList<UntoldExtract> Files, IDisposable Read) : CheckFound(Tree)
        {
            /// <inheritdoc/>
            public override CodebaseGraphChecked AnswerOr(Func<IReadOnlyList<UntoldExtract>, Exception> refusal)
            {
                ArgumentNullException.ThrowIfNull(refusal);

                try
                {
                    throw refusal(Files);
                }
                finally
                {
                    Read.Dispose();
                }
            }
        }
    }

    /// <summary>A file a check named, held as read, whose extract is untold: not there (no why), or there and not reading.</summary>
    /// <param name="Path">The file's path.</param>
    /// <param name="Name">Its extract's name.</param>
    /// <param name="Why">Why the extract there does not read as one; null where none is there.</param>
    /// <param name="Read">How the extract's file stood as it was read; none where none was there as it was looked at.</param>
    private sealed record UntoldExtract(string Path, string Name, string? Why, FileStanding? Read);

    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;

    /// <summary>
    /// Binds each tree's files by their language's toolchain: each resolver one of a language an implementation of the graph
    /// reads (<see cref="Readable"/>).
    /// </summary>
    private readonly CodeGraphResolvers _resolvers = Readable(resolvers, extractors).Held();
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
