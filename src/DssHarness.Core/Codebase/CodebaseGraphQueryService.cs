using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Application;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Codebase;

/// <summary>One read of a codebase graph a person asked for: the graph, the view, the operation, and what it reads.</summary>
/// <param name="Run">The run whose graph it is, as its orchestrator is named; <see langword="null"/> for the checkout's own (<see cref="CheckoutGraph"/>).</param>
/// <param name="Agent">The agent of the run whose view to read; <see langword="null"/> for the base.</param>
public sealed record CodebaseGraphQuery(string? Run, string? Agent)
{
    /// <summary>A <c>uses</c>: the names whose uses to give.</summary>
    public IReadOnlyList<string>? Uses { get; init; }

    /// <summary>A <c>uses</c>'s names each of which a member must use too, handed on with whichever operation was asked, as <see cref="Relation"/> is.</summary>
    public IReadOnlyList<string>? Also { get; init; }

    /// <summary>A <c>find</c>: the words to match.</summary>
    public string? Find { get; init; }

    /// <summary>A <c>node</c>: the symbol to card.</summary>
    public string? Node { get; init; }

    /// <summary>A <c>related</c>: the symbol to walk from.</summary>
    public string? Related { get; init; }

    /// <summary>
    /// A <c>related</c>'s relation (<see cref="GraphRelations.All"/>), handed on with whichever operation was asked, so the
    /// graph tool's usage check says one given to another, or none given to a <c>related</c>, as it says an agent's call.
    /// </summary>
    public string? Relation { get; init; }

    /// <summary>
    /// A <c>related</c>'s depth, from 1, as the person wrote it: the JSON number the graph tool is given
    /// (<see cref="CodebaseGraphQueryService.Written"/>) with whichever operation was asked, held to its bounds, and refused
    /// beside another operation, as an agent's call is.
    /// </summary>
    public string? Depth { get; init; }

    /// <summary>
    /// A file or directory that narrows the answer, handed on with whichever operation was asked, so the graph tool's usage
    /// check says which read it, as it says an agent's call.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>Whether <c>--outline</c> was given.</summary>
    public bool Outline { get; init; }

    /// <summary>A <c>--outline</c>'s file, directory or symbol; <see langword="null"/> for the repository's.</summary>
    public string? OutlineOf { get; init; }

    /// <summary>An <c>around</c>: the symbol whose place to give.</summary>
    public string? Around { get; init; }

    /// <summary>An <c>impact</c>: the symbol whose change's reach to give.</summary>
    public string? Impact { get; init; }

    /// <summary>A <c>body</c>: the symbols to read, in the order given.</summary>
    public IReadOnlyList<string>? Body { get; init; }

    /// <summary>A <c>sites</c>: the data whose deciding places are asked.</summary>
    public string? Sites { get; init; }

    /// <summary>
    /// The page of the answer to give, from 1, as the person wrote it - the JSON number the graph tool is given
    /// (<see cref="CodebaseGraphQueryService.Written"/>), held to its bounds as an agent's call is; the first where it is
    /// left out.
    /// </summary>
    public string? Page { get; init; }
}

/// <summary>
/// <c>query-codebase-graph [&lt;run&gt;]</c>: runs one of the <c>graph</c> tool's read operations on a graph and prints the
/// answer an agent would be given. With no run the graph is the checkout's own, synced before it answers
/// (<see cref="CheckoutGraph"/>). With a run it is the run's - the base, or the view of <c>--agent</c> - so what was served
/// can be checked by hand, and it reads only: no sync, no lock, nothing written but an extract found that does not read, taken out and said,
/// which the graph's next sync makes again, or said with why it could not be taken out - a stop leaves it where its
/// take-out waits while another program holds its file, each wait told - and the name it reads by, which keeps the run from
/// being deleted until the answer is made (<see cref="OrchestrationStore.BeginGraphSyncs"/>); a view not made yet is said,
/// and the base is answered. Only a view left standing on a base that is gone is written: it is
/// synced whole first, as the run's engine would (<see cref="FlowGraphSyncs.RequestOfTheRunAsync"/>). Its document names where the graph is kept on every exit that found it. No host is ever asked
/// to run it.
/// </summary>
/// <param name="contextLoader">Finds the repository the run's graph is of.</param>
/// <param name="store">Tells which orchestrator of the run's name stands, so nothing is read or written of another made since.</param>
/// <param name="graph">The run's graph, read only.</param>
/// <param name="gitClient">Lists a tree for the text search a fallback runs.</param>
/// <param name="fileSystem">Reads a body fresh from the tree.</param>
/// <param name="platform">How the tree compares names, for what the graph never lists.</param>
/// <param name="time">Times the text search's pattern.</param>
/// <param name="output">Tells where the checkout's own graph is kept, before anything is read of it.</param>
public sealed class CodebaseGraphQueryService(
    IHarnessContextLoader contextLoader,
    OrchestrationStore store,
    ICodebaseGraphService graph,
    IGitClient gitClient,
    IFileSystem fileSystem,
    IHostPlatform platform,
    TimeProvider time,
    IHarnessOutput output) : IUseCase
{
    /// <summary>The command's name.</summary>
    public const string CommandName = "query-codebase-graph";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly OrchestrationStore _store = store;
    private readonly ICodebaseGraphService _graph = graph;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;
    private readonly TimeProvider _time = time;
    private readonly IHarnessOutput _output = output;

    /// <summary>Runs <paramref name="query"/> on the run's graph, or on the checkout's own, of the tree <paramref name="startDirectory"/> is in.</summary>
    /// <param name="startDirectory">A directory of the repository the graph is of.</param>
    /// <param name="query">The graph, the view, the operation, and what it reads.</param>
    /// <param name="json">Whether the answer is the command's document.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public async Task<CommandOutcome> QueryAsync(string startDirectory, CodebaseGraphQuery query, bool json, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        // A run and an agent are named as every verb names them: a name that is no name is a usage error, never a path.
        if (((query.Run is { } named ? OrchestrationRules.NameProblem(named) : null) ?? (query.Agent is { } agent ? OrchestrationRules.NameProblem(agent) : null)) is { } badName)
        {
            return CodebaseGraphQueryReports.Render(CommandOutcome.Usage(badName), query.Run, view: null, head: null, op: null, json);
        }

        if (query is { Run: null, Agent: not null })
        {
            return CodebaseGraphQueryReports.Render(CommandOutcome.Usage("--agent names a view of a run's graph: give the run"), query.Run, view: null, head: null, op: null, json);
        }

        if (query.OutlineOf is { } outline && string.IsNullOrWhiteSpace(outline))
        {
            return CodebaseGraphQueryReports.Render(CommandOutcome.Usage("--outline's value is empty: give a file, a directory, a symbol, or nothing for the repository"), query.Run, null, null, op: "outline", json);
        }

        if (Input(query) is not { } chosen)
        {
            return CodebaseGraphQueryReports.Render(
                CommandOutcome.Usage("give exactly one of --uses, --find, --node, --related, --outline, --around, --impact, --body or --sites"),
                query.Run,
                view: null,
                head: null,
                op: null,
                json);
        }

        var (op, input) = chosen;

        // --path, --also, --relation, --depth and --page go on with whichever operation was asked: the tool's usage check is the one owner of
        // which operation reads each and which needs it, so a --related with no --relation, or a --relation or --depth beside
        // another operation, is told in the words an agent's call meets.
        if (query.Path is { } path)
        {
            input["path"] = path;
        }

        if (query.Also is { } also)
        {
            input["also"] = new JsonArray([.. also.Select(symbol => (JsonNode)symbol)]);
        }

        if (query.Relation is { } relation)
        {
            input["relation"] = relation;
        }

        if (query.Depth is { } depth)
        {
            input["depth"] = Written(depth);
        }

        if (query.Page is { } page)
        {
            input["page"] = Written(page);
        }

        // A misuse is told before anything is read, as the tool tells it: a run with no graph never hides one.
        if (CodebaseGraphTool.Misused(input, op) is { } misused)
        {
            return CodebaseGraphQueryReports.Render(CommandOutcome.Usage(misused), query.Run, null, null, Name(op), json);
        }

        if (query.Run is not { } name)
        {
            return await QueryCheckoutAsync(startDirectory, query, op, input, json, cancellationToken).ConfigureAwait(false);
        }

        // A run's records are the main checkout's, wherever the verb is typed: an agent's worktree has a configuration of its own.
        var context = await MainTree.LoadAsync(_contextLoader, _platform, startDirectory, cancellationToken).ConfigureAwait(false);
        var run = _store.AsItStands(OrchestratorLayout.Of(context.Layout, name));
        var said = string.Empty;
        var view = query.Agent;
        var directory = _output.Shown(run.GraphDirectory);

        CodebaseGraphRead? read;

        try
        {
            read = await ReadAsync(context, run, query.Agent, cancellationToken).ConfigureAwait(false);

            if (read is null && query.Agent is not null)
            {
                // The view is not made yet: say so, and answer the base, so the reader is never left with nothing where the base stands.
                read = await _graph.ReadOnlyAsync(run, null, GraphAgentsWork.OfTheRun(context, null), cancellationToken).ConfigureAwait(false);

                if (read is not null)
                {
                    said = $"the view of '{query.Agent}' is not made yet; the base is answered. ";
                    view = CodebaseGraphService.BaseView;
                }
            }
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
        {
            // A refusal of the read is said in its own words, with the exit code it refused with - a record that is there and
            // does not read, with why, what an agent was served then not to be checked against it; a lock of the graph's
            // journal another user on this machine holds, which refuses alike and is no record that does not read; and a run
            // deleted as the read began. None is taken for a graph that is not there; any other end goes on as it came, by its own exit code.
            return CodebaseGraphQueryReports.Render(CommandOutcome.Refused(ex.Message), query.Run, view: null, head: null, op: Name(op), json, directory: directory);
        }
        catch (Exception ex)
        {
            RaisedDocuments.Carry(ex, CommandName, (exitCode, summary) => CodebaseGraphQueryReports.Stopped(exitCode, summary, directory, Name(op)));
            throw;
        }

        if (read is null)
        {
            return CodebaseGraphQueryReports.Render(
                CommandOutcome.Refused($"run '{query.Run}' has no codebase graph{(query.Agent is null ? string.Empty : $" with a view of '{query.Agent}'")} in '{run.GraphDirectory}'"),
                query.Run,
                view: null,
                head: null,
                op: Name(op),
                json,
                directory: directory);
        }

        // The read holds the graph until the answer is made of it.
        using var holding = read;
        var queries = new CodebaseGraphQueries(read);

        PlaceOutline(query, op, input, queries);

        // A person reads what the graph lists: never the credential slots or the tool's own state, which a text search would otherwise reach.
        var files = new AgentFiles(_gitClient, _fileSystem);
        var tool = new CodebaseGraphTool(queries, files, _fileSystem, CodebaseGraphService.PlacesOf(_fileSystem, _platform, queries.Tree, context.Config.Worktrees.Root, policy: null));
        var answer = await tool.RunAsync(input, new HashSet<GraphOp>(CodebaseGraphTool.Read), cancellationToken).ConfigureAwait(false);

        return Answered(query, op, answer, said, view ?? read.View, queries, $"run '{query.Run}'", directory, json);
    }

    /// <summary>
    /// The run's graph, read only; a view left standing on a base that is gone is first synced whole, as the run's engine would
    /// (<see cref="FlowGraphSyncs.RequestOfTheRunAsync"/>), and read again. The sync waits for whoever writes the graph's records, as every sync does.
    /// </summary>
    /// <exception cref="HarnessException">It does not read, or such a view cannot be made again: said with why, by what of the run is not there or does not read, in the code of that.</exception>
    private async Task<CodebaseGraphRead?> ReadAsync(HarnessContext context, OrchestratorLayout run, string? agent, CancellationToken cancellationToken)
    {
        try
        {
            return await _graph.ReadOnlyAsync(run, agent, GraphAgentsWork.OfTheRun(context, agent), cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.OffItsBase && agent is not null)
        {
            try
            {
                var inspector = new WorktreeInspector(_gitClient, _fileSystem, _platform, _output);
                var request = await FlowGraphSyncs.RequestOfTheRunAsync(context, _store, _fileSystem, inspector, run, agent, CodebaseGraphService.MadeByItsRead, cancellationToken).ConfigureAwait(false);

                _ = await _graph.SyncAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException wrong) when (KnownCauses.Answerable(wrong))
            {
                throw KnownCauses.InOtherWords(wrong, why => $"{ex.Message}. It is not made again here: {why}");
            }
        }

        return await _graph.ReadOnlyAsync(run, agent, GraphAgentsWork.OfTheRun(context, agent), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the operation on the checkout's own graph, synced first (<see cref="CheckoutGraph"/>). Where it is kept is told
    /// before anything of it is read, and is in the document of every end from there on, a failure's among them
    /// (<see cref="RaisedDocuments"/>).
    /// </summary>
    private async Task<CommandOutcome> QueryCheckoutAsync(string startDirectory, CodebaseGraphQuery query, GraphOp op, JsonObject input, bool json, CancellationToken cancellationToken)
    {
        var context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        using var checkout = new CheckoutGraph(_graph, _gitClient, _fileSystem, _platform, context, CommandName);
        var directory = _output.Shown(checkout.Directory);

        try
        {
            _output.Info(CommandName, $"graph: {checkout.Directory}");

            var tool = await checkout.SyncedAsync(cancellationToken).ConfigureAwait(false);
            PlaceOutline(query, op, input, tool.Queries);
            var answer = await tool.RunAsync(input, new HashSet<GraphOp>(CodebaseGraphTool.Read), cancellationToken).ConfigureAwait(false);

            // The tool answers from the view it ends on: a body whose file moved since the sync is read again.
            return Answered(query, op, answer, said: string.Empty, CodebaseGraphService.BaseView, tool.Queries, "the checkout", directory, json);
        }
        catch (Exception ex)
        {
            RaisedDocuments.Carry(ex, CommandName, (exitCode, summary) => CodebaseGraphQueryReports.Stopped(exitCode, summary, directory, Name(op)));
            throw;
        }
    }

    /// <summary>The command's end where the tool answered: the answer, after what the command says of its view.</summary>
    private static CommandOutcome Answered(CodebaseGraphQuery query, GraphOp op, GraphToolAnswer answer, string said, string view, CodebaseGraphQueries queries, string of, string directory, bool json)
    {
        var text = said + answer.Text;

        var outcome = answer.Outcome == GraphToolOutcome.Usage
            ? CommandOutcome.Usage(text)
            : CommandOutcome.Ok($"graph {Name(op)} of {of} ({view})") with { Data = [text], Quiet = true };

        return CodebaseGraphQueryReports.Render(outcome, query.Run, view, queries.Head, Name(op), json, text, answer.Paging, queries.Graph, directory, answer.NotBound);
    }

    /// <summary>
    /// Gives an <c>outline</c> what <c>--outline</c> named, a file, a directory or a symbol: a file where the view holds one at
    /// it; a path where it names no node and is written as a file is, or is a directory the view holds files under; a symbol
    /// otherwise.
    /// </summary>
    private void PlaceOutline(CodebaseGraphQuery query, GraphOp op, JsonObject input, CodebaseGraphQueries queries)
    {
        if (op != GraphOp.Outline || query.OutlineOf is not { } outlineOf)
        {
            return;
        }

        input.Remove("symbol");

        if (queries.HeldPath(outlineOf) is { } file)
        {
            input["path"] = file;
        }
        else if (queries.Resolve(outlineOf) is GraphResolve.NotFound && (CodebaseGraphQueries.NamesAFile(outlineOf) || queries.FilesUnder(outlineOf, _platform.PathComparison) is not null))
        {
            input["path"] = outlineOf;
        }
        else
        {
            input["symbol"] = outlineOf;
        }
    }

    private static (GraphOp Op, JsonObject Input)? Input(CodebaseGraphQuery query)
    {
        var chosen = new List<(GraphOp Op, JsonObject Input)>();

        if (query.Uses is { } uses)
        {
            chosen.Add((GraphOp.Uses, new JsonObject { ["op"] = Name(GraphOp.Uses), ["symbols"] = new JsonArray([.. uses.Select(symbol => (JsonNode)symbol)]) }));
        }

        if (query.Find is { } find)
        {
            chosen.Add((GraphOp.Find, new JsonObject { ["op"] = "find", ["query"] = find }));
        }

        if (query.Node is { } node)
        {
            chosen.Add((GraphOp.Node, new JsonObject { ["op"] = "node", ["symbol"] = node }));
        }

        if (query.Related is { } related)
        {
            chosen.Add((GraphOp.Related, new JsonObject { ["op"] = "related", ["symbol"] = related }));
        }

        if (query.Outline)
        {
            var input = new JsonObject { ["op"] = "outline" };

            if (query.OutlineOf is { } outlineOf)
            {
                input["symbol"] = outlineOf;
            }

            chosen.Add((GraphOp.Outline, input));
        }

        if (query.Around is { } around)
        {
            chosen.Add((GraphOp.Around, new JsonObject { ["op"] = Name(GraphOp.Around), ["symbol"] = around }));
        }

        if (query.Impact is { } impact)
        {
            chosen.Add((GraphOp.Impact, new JsonObject { ["op"] = Name(GraphOp.Impact), ["symbol"] = impact }));
        }

        if (query.Body is { Count: > 0 } body)
        {
            chosen.Add((GraphOp.Body, new JsonObject { ["op"] = "body", ["symbols"] = new JsonArray([.. body.Select(symbol => (JsonNode)symbol)]) }));
        }

        if (query.Sites is { } sites)
        {
            chosen.Add((GraphOp.Sites, new JsonObject { ["op"] = "sites", ["data"] = sites }));
        }

        return chosen.Count == 1 ? chosen[0] : null;
    }

    private static string Name(GraphOp op) => CodebaseGraphTool.NameOf(op);

    /// <summary>
    /// A whole number a person wrote - <c>--page</c>, <c>--depth</c> - as a call of the graph tool holds it: the JSON number
    /// the text is, at any size and in any spelling JSON writes one (<c>2</c>, <c>2.0</c>, <c>2e0</c>), so the tool's usage
    /// check holds it as a whole number and to its bounds in the words an agent's call meets
    /// (<see cref="CodebaseGraphTool.Misused"/>); any other text - <c>null</c> among them, never read as no page - as the
    /// text it is, which that check says is no integer in those words (<c>$.page: "abc" is not an integer</c>). Read in work
    /// linear in the text.
    /// </summary>
    /// <param name="text">The option's value, as written.</param>
    internal static JsonNode Written(string text)
    {
        try
        {
            if (JsonDepth.ParseNode(text) is JsonValue number && number.GetValueKind() == JsonValueKind.Number)
            {
                return number;
            }
        }
        catch (JsonException)
        {
            // No JSON at all: the text itself, which no whole number is.
        }

        return JsonValue.Create(text);
    }
}
