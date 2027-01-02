using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Application;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Space;

namespace DssHarness.Core.Codebase;

/// <summary>
/// <c>query-codebase-graph --serve</c>: the checkout's own graph (<see cref="CheckoutGraph"/>) served to a person's own agent
/// as an MCP server over the process's standard input and output (<see cref="AgentToolStdio"/>) - <c>graph</c>,
/// with its read operations alone, and beside it the two tools of <c>free-disk</c> (<see cref="FreeDiskTools"/>). The graph is loaded at the first call, never before a client that asks nothing, and
/// synced before each answer.
/// </summary>
/// <param name="contextLoader">Finds the checkout.</param>
/// <param name="graph">The one graph service.</param>
/// <param name="gitClient">Lists the tree.</param>
/// <param name="fileSystem">Reads the graph's records and a body's file.</param>
/// <param name="platform">How the tree compares names.</param>
/// <param name="identity">The version the server names itself by.</param>
/// <param name="output">Tells, on standard error, where the graph is kept.</param>
/// <param name="freeDisk">The list of what may go from the person's disk, and the deletion they decide; none where only the graph is served.</param>
public sealed class CodebaseGraphServer(
    IHarnessContextLoader contextLoader,
    ICodebaseGraphService graph,
    IGitClient gitClient,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IToolIdentityProvider identity,
    IHarnessOutput output,
    FreeDiskTools? freeDisk = null) : IUseCase
{
    /// <summary>The option that asks for the server.</summary>
    public const string Option = "--serve";

    /// <summary>What a person types once, in the checkout, to give their own Claude Code the server, as help and the README say it.</summary>
    public const string Registration = $"claude mcp add --transport stdio {AgentToolServer.Name} -- {ToolPackage.Command} {CodebaseGraphQueryService.CommandName} {Option}";

    /// <summary>Serves the graph of the checkout <paramref name="startDirectory"/> is in until <paramref name="input"/> ends.</summary>
    /// <param name="startDirectory">A directory of the checkout.</param>
    /// <param name="query">What was asked beside the serving, which takes nothing: each call names its own operation.</param>
    /// <param name="json">Whether the command was asked for its document.</param>
    /// <param name="input">The client's messages.</param>
    /// <param name="replies">Where the replies go, and nothing else.</param>
    /// <param name="cancellationToken">Ends the serving.</param>
    public async Task<CommandOutcome> ServeAsync(string startDirectory, CodebaseGraphQuery query, bool json, Stream input, Stream replies, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (json || query != new CodebaseGraphQuery(null, null))
        {
            return CodebaseGraphQueryReports.Render(
                CommandOutcome.Usage($"{Option} is given alone: it serves the checkout's own graph, and each call names its operation"),
                query.Run,
                view: null,
                head: null,
                op: null,
                json);
        }

        var context = await contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        using var checkout = new CheckoutGraph(graph, gitClient, fileSystem, platform, context, $"{CodebaseGraphQueryService.CommandName} {Option}");
        output.Info(CodebaseGraphQueryService.CommandName, $"graph: {checkout.Directory}");

        using var tools = new GraphAlone(checkout, identity.Current.Version);
        var person = new McpPerson();
        var free = freeDisk is null ? null : await freeDisk.ForAsync(person, identity.Current.Version, cancellationToken).ConfigureAwait(false);
        await new AgentToolStdio(new AgentToolServer(free is null ? tools : new Both(tools, free)), person).RunAsync(input, replies, cancellationToken).ConfigureAwait(false);

        return CommandOutcome.Ok("the client closed its input") with { Quiet = true };
    }

    /// <summary>The tools of two servers as one's.</summary>
    /// <param name="first">The first's, told first.</param>
    /// <param name="second">The second's.</param>
    private sealed class Both(IServedTools first, IServedTools second) : IServedTools
    {
        public IReadOnlyList<AgentToolDefinition> Tools { get; } = [.. first.Tools, .. second.Tools];

        public string ToolVersion => first.ToolVersion;

        public Task<AgentToolCallResult> ServeAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
            => (first.Tools.Any(tool => tool.Name == call.Name) ? first : second).ServeAsync(call, cancellationToken);
    }

    /// <summary>The checkout's graph as the one tool a server serves.</summary>
    /// <param name="checkout">The graph.</param>
    /// <param name="version">This tool's version.</param>
    private sealed class GraphAlone(CheckoutGraph checkout, string version) : IServedTools, IDisposable
    {
        private static readonly IReadOnlySet<GraphOp> Ops = CodebaseGraphTool.Operations(write: false, narrow: false);

        /// <summary>One call at a time: each syncs the one graph and answers from the view that sync left.</summary>
        private readonly SemaphoreSlim _one = new(1, 1);

        /// <summary>The giving back of memory after the last call that linked (<see cref="GiveBack"/>), ended before the server is.</summary>
        private Task _givingBack = Task.CompletedTask;

        public IReadOnlyList<AgentToolDefinition> Tools { get; } =
            [new(AgentGraphSupport.ToolName, AgentCapability.Read, Barrier: false, CodebaseGraphTool.Description(Ops), CodebaseGraphTool.Schema(Ops))];

        public string ToolVersion => version;

        public async Task<AgentToolCallResult> ServeAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
        {
            await _one.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                // A read of the view an earlier call made waits on this call's stop, never on that one's, ended by now.
                using var asked = CodebaseGraphRead.AskedBy(cancellationToken);
                var input = (JsonObject)JsonDepth.ParseNode(call.Input)!;

                // A misuse is told before the graph is made or synced, as the verb tells it.
                if (OpAsked(input) is { } op && CodebaseGraphTool.Misused(input, op) is { } misused)
                {
                    return Answer(false, misused);
                }

                var tool = await checkout.SyncedAsync(cancellationToken).ConfigureAwait(false);
                var answer = await tool.RunAsync(input, Ops, cancellationToken).ConfigureAwait(false);

                return Answer(answer.Outcome == GraphToolOutcome.Answered, answer.Text);
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex))
            {
                // What a call met is its answer - git that failed, a record held - and the server stands for the next.
                return Answer(false, $"{AgentGraphSupport.ToolName} failed: {KnownCauses.Words(ex)}");
            }
            finally
            {
                checkout.LetGo();

                if (checkout.TakeLinked())
                {
                    // Held before it runs: once it lets the next call in, that one holds its own.
                    var giving = new Task(GiveBack);
                    _givingBack = giving;
                    giving.Start(TaskScheduler.Default);
                }
                else
                {
                    _one.Release();
                }
            }

            AgentToolCallResult Answer(bool ok, string text) => new(call.Id, ok, text, File: null, Ran: ok);
        }

        /// <summary>
        /// Gives the machine back what a sync that linked held on its way and let go of, then lets the next call in: a server
        /// stands all day between calls, and a runtime keeps such memory for a next need this process may never have. No caller
        /// waits on it but one that asks at once.
        /// </summary>
        private void GiveBack()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }
            finally
            {
                _one.Release();
            }
        }

        public void Dispose()
        {
            _givingBack.Wait();
            _one.Dispose();
        }

        private static GraphOp? OpAsked(JsonObject input)
            => input["op"] is JsonValue named && named.TryGetValue<string>(out var name) && CodebaseGraphTool.OpOf(name) is { } op && Ops.Contains(op) ? op : null;
    }
}
