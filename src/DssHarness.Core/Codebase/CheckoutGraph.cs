using System.Text;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A checkout's own codebase graph, with no run: what a person asks through <c>query-codebase-graph</c> and their own agent
/// through its server (<see cref="CodebaseGraphServer"/>). It is kept in the checkout's harness state
/// (<see cref="HarnessLayout.CodebaseGraphDirectoryRelative"/>), a linked worktree's in its own, in the one shape every
/// graph's records take, as a side-task's is (<see cref="Agents.SideTasks.SideTaskGraph"/>): started from the newest graph
/// of the repository where it holds none, and synced before each answer, so an answer is of the files as they are.
/// </summary>
/// <remarks>
/// Two askers at once are two processes' syncs of one graph, which the graph service holds to each other: what one wrote
/// since the other read is followed, and no extract either reads is swept.
/// </remarks>
/// <param name="graph">The one graph service every graph is read and written by.</param>
/// <param name="git">Lists the tree for the tool's text search.</param>
/// <param name="files">The file system the graph's records and a body's file are read with.</param>
/// <param name="platform">How the tree compares names.</param>
/// <param name="context">The checkout, whose own configuration names the worktrees root.</param>
/// <param name="asker">The command that asks, as each sync's line says it.</param>
public sealed class CheckoutGraph(
    ICodebaseGraphService graph,
    IGitClient git,
    IFileSystem files,
    IHostPlatform platform,
    HarnessContext context,
    string asker) : IDisposable
{
    /// <summary>The graph's name, as its syncs and a graph seeded from it say it: no orchestrator's, which no name of one holds a space.</summary>
    public const string Name = "the checkout";

    private readonly CodebaseGraphSync _request = new(
        context.Layout,
        LayoutOf(context.Layout.RepositoryRoot),
        CodebaseGraphShape.Default,
        context.Config.Worktrees.Root,
        Rebuild: false,
        $"'{asker}'")
    {
        Checkout = context.Layout.RepositoryRoot,

        AgentsWork = GraphAgentsWork.OfCheckout(context, platform),
    };

    /// <summary>The view answered from, held while it is the one: a later sync's or check's takes its place.</summary>
    private readonly CodebaseGraphViewHeld _views = new();

    private CodebaseGraphTool? _tool;

    /// <summary>What holds the graph for the ask under way, beside the view's own hold: taken before the sync, so a view made by an earlier ask is read again safely.</summary>
    private IDisposable? _asking;

    /// <summary>The digest of the base the last sync left, which tells whether the next one moved it.</summary>
    private string? _synced;

    /// <summary>
    /// Whether a sync linked the graph since this was last asked: what it made on the way - each compilation it bound by,
    /// each text it read - is let go of by now, and still the process's until its heap is collected.
    /// </summary>
    public bool TakeLinked()
    {
        var linked = _linked;
        _linked = false;
        return linked;
    }

    private bool _linked;

    /// <summary>Where the graph of the checkout at <paramref name="tree"/> is kept: under its harness directory, beside no orchestrator's record.</summary>
    /// <param name="tree">The checkout's root.</param>
    public static OrchestratorLayout LayoutOf(string tree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return OrchestratorLayout.RecordLessGraph(Name, Path.Combine(tree, HarnessLayout.DirectoryName));
    }

    /// <summary>The directory the graph is kept in.</summary>
    public string Directory => _request.Run.GraphDirectory;

    /// <summary>
    /// What a sync of this graph is asked by, for whoever asks the graph service more of it than its tool answers: the
    /// one door to the graph's directory, which keeps itself out of git from the first ask on.
    /// </summary>
    /// <exception cref="Results.HarnessException">The directory's own ignore file could not be written, by its cause.</exception>
    public CodebaseGraphSync Asked()
    {
        Ignored();
        return _request;
    }

    /// <summary>
    /// The graph tool over the checkout as it stands: the graph synced whole first - a listing of the tree, reading again
    /// only the files that changed - and the view loaded once, read again only where a sync moved it. The tool holds its
    /// reads to what the graph lists, as a person's read of a run's graph is held. The graph is held from here until
    /// <see cref="LetGo"/>, so no extract the answer reads is swept.
    /// </summary>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <exception cref="Results.HarnessException">git could not list the tree, or a record could not be read or written, by its cause.</exception>
    public async Task<CodebaseGraphTool> SyncedAsync(CancellationToken cancellationToken)
    {
        var request = Asked();

        // Held before the sync: where the sync then finds the very base the view was made of, the records named every
        // extract the view may read as this hold began, and none is swept while it stands.
        if (_tool is not null)
        {
            Hold((await graph.CheckAsync(request, [], cancellationToken).ConfigureAwait(false)).Read);
        }

        var synced = await graph.SyncAsync(request, cancellationToken).ConfigureAwait(false);
        _linked |= synced.Resolved is not null;

        // A sync that linked, or that stands on another base - another process's among them - left another view.
        if (_tool is { } made && synced.Base == _synced && synced.Resolved is null)
        {
            return made;
        }

        if (_tool is null)
        {
            _tool = new CodebaseGraphTool(
                _views.Take(await ViewAsync([], cancellationToken).ConfigureAwait(false)),
                new AgentFiles(git, files),
                files,
                CodebaseGraphService.PlacesOf(files, platform, _request.Tree, _request.WorktreesRoot, policy: null),
                new CodebaseGraphCheckAgain(ViewAsync, _views),
                charsetsOf: () => graph.CharsetsOf(_request));
        }
        else
        {
            await _tool.RefreshAsync(token => ViewAsync([], token), _tool.Writes, cancellationToken).ConfigureAwait(false);
        }

        _synced = synced.Base;
        return _tool;
    }

    /// <summary>
    /// Lets go of the graph once an ask is answered, keeping the view for the next (<see cref="SyncedAsync"/>): where no one
    /// else holds it, what the ask's sync left that no record names is swept now. So a server that stands for days keeps
    /// the graph as large as its checkout, and never keeps another process's sweep off between two calls.
    /// </summary>
    public void LetGo()
    {
        _views.Current?.Dispose();
        Hold(null);
    }

    /// <summary>Lets go of the graph and of the view answered from.</summary>
    public void Dispose()
    {
        _views.Dispose();
        Hold(null);
    }

    private void Hold(IDisposable? asking) => Interlocked.Exchange(ref _asking, asking)?.Dispose();

    /// <summary>The view as this process now holds it, once the files at <paramref name="paths"/> are looked at again.</summary>
    private async Task<CodebaseGraphQueries> ViewAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
        => new((await graph.CheckAsync(_request, paths, cancellationToken).ConfigureAwait(false)).Read);

    /// <summary>
    /// Has the graph's directory keep itself out of git before anything is written there, whatever the checkout's own
    /// .gitignore says, as the runs' records do: a checkout initialised by an earlier release is asked as any other is.
    /// </summary>
    private void Ignored()
    {
        var ignore = context.Layout.CodebaseGraphIgnoreFile;

        if (files.IsFileOrUnlooked(ignore))
        {
            return;
        }

        MachineWideFile.Written(
            $"The codebase graph's own ignore file '{ignore}'",
            "Until it can be, the graph would show in git status and be committed with the tree.",
            () => UnfollowedFiles.Write(files, context.Layout.RepositoryRoot, ignore, stream => stream.Write(Encoding.UTF8.GetBytes(HarnessLayout.SelfIgnoreRule))));
    }
}
