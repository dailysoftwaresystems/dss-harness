using DssHarness.Core.Agents.Http;
using DssHarness.Core.Agents.Loop;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Agents.ClaudeApi;

/// <summary>
/// The claude-api client: a step worked through the Claude API by the loop the two API clients share
/// (<see cref="ToolLoop"/>) over the Claude API's provider (<see cref="ClaudeApiProvider"/>), every call run by the
/// harness's own tool runtime and every request signed with a key of the provider's. What it reaches, how and with what
/// is the run's entries': the provider's address, the model's entry, and its own entry's tries, cache and additions.
/// </summary>
/// <param name="fileSystem">Keeps the conversation and the step's records.</param>
/// <param name="tools">The host each run's tool runtime is opened on.</param>
/// <param name="clock">Times the run's bounds and each wait.</param>
/// <param name="connection">How each request is posted and its answer read.</param>
/// <param name="wait">Waits before a request is asked again; the clock's own where none is given.</param>
/// <param name="jitter">
/// A number from naught up to one, which takes up to a quarter off each doubled wait - a wait the provider names is kept as
/// named; a random one where none is given.
/// </param>
public sealed class ClaudeApiClient(
    IFileSystem fileSystem,
    AgentToolHost tools,
    TimeProvider clock,
    ApiConnection connection,
    Func<TimeSpan, CancellationToken, Task>? wait = null,
    Func<double>? jitter = null) : IAgentClient
{
    /// <summary>The client's key under <c>agentClients</c>.</summary>
    public const string ClientName = "claude-api";

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly ToolLoop _loop = new(fileSystem, tools, Descriptor.GoesOnWith, clock, wait, jitter);
    private readonly ApiConnection _connection = connection ?? throw new ArgumentNullException(nameof(connection));

    /// <summary>What this client can do, as the capabilities table states it.</summary>
    public static AgentClientCapabilities Descriptor { get; } = new(
        Streaming: true,
        Thinking: true,
        WritableWhileWorking: true,
        GoesOnWith: AgentConversationHandling.Handed,
        SchemaEnforcedOutput: ClaudeApiRequest.HoldsToSchema,
        FileAndCommandTools: AgentToolsOwner.Harness,
        Web: AgentToolsOwner.Harness,
        ReportsCost: false,
        EffortLevels: Kind.Efforts,
        ProviderType: Kind.ProviderType,
        ToldModelBy: "the request's model",
        PacesRequests: true);

    /// <summary>The client's kind, as the tool builds it in.</summary>
    private static AgentClientKind Kind => AgentProviders.ClientKinds.First(kind => kind.Name == ClientName);

    /// <inheritdoc/>
    public string Name => ClientName;

    /// <inheritdoc/>
    public AgentClientCapabilities Capabilities => Descriptor;

    /// <inheritdoc/>
    public Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(events);

        if (ToolLoopTerms.Unstartable(run, Kind) is { } why)
        {
            return Task.FromResult(AgentEndings.NotStarted(ClientName, AgentNotStartedBecause.ConfigurationWrong, why, run.Model, run.Mask));
        }

        var entries = run.Entries!;
        var records = new ApiRecords(_fileSystem, run.StepDirectory);
        var provider = new ClaudeApiProvider(_connection, entries.Provider.Api, ClaudeApiSettings.Of(entries.Client), records);

        return _loop.RunAsync(WithNativeSearch(_connection, run, entries, records), events, provider, ToolLoopTerms.Of(ClientName, entries), cancellationToken);
    }

    /// <summary>
    /// <paramref name="run"/> as the loop is given it: a side-task's web search asks the provider's own beside the
    /// configured sources, as its native part - a request of the harness's own, which the loop asks with the entry
    /// serving the run when the agent asks, through the gate as every request of the loop's goes - and a step's search
    /// asks the configured sources alone.
    /// </summary>
    /// <param name="connection">How the native search's request is posted.</param>
    /// <param name="run">The run.</param>
    /// <param name="entries">The run's entries: its provider, model and client.</param>
    /// <param name="records">Where the body of a search the API refuses is kept whole: the step's records.</param>
    internal static AgentRun WithNativeSearch(ApiConnection connection, AgentRun run, AgentEntries entries, ApiRecords? records)
        => run.Ground is { SideTask: true } && run.WebSearch is not null && run.Credential?.Keys is [_, ..]
            ? run with { NativeSearch = new ClaudeApiNativeSearch(connection, entries.Provider.Api, records, MostOutput(run, entries)) }
            : run;

    /// <summary>
    /// Each model the loop may ask the native search of - the run's own, then each later entry's of the same provider and
    /// client the loop walks to, up to the first of another - with the most a reply of it holds, as its entry says it.
    /// </summary>
    private static Dictionary<string, long> MostOutput(AgentRun run, AgentEntries entries)
    {
        var most = new Dictionary<string, long>(StringComparer.Ordinal) { [run.Model!] = entries.Model.MaxOutputTokens };

        foreach (var entry in run.Fallback)
        {
            if (!string.Equals(entry.Provider, entries.Provider.Name, StringComparison.Ordinal) || !string.Equals(entry.Client, ClientName, StringComparison.Ordinal))
            {
                break;
            }

            if (entry.Entries is { } its)
            {
                most.TryAdd(entry.Model, its.Model.MaxOutputTokens);
            }
        }

        return most;
    }
}
