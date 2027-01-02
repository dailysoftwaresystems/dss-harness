using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The person at an MCP client, asked through it by a call that runs (<c>elicitation/create</c>): what a tool that acts only on a
/// person's own word asks by, where the client said it can ask, and never answered by the model.
/// </summary>
/// <remarks>
/// One of it stands between a server of tools and the transport that carries it (<see cref="AgentToolStdio"/>), which tells it what
/// the client can do, writes what it asks, and hands it each response.
/// </remarks>
public sealed class McpPerson
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, TaskCompletionSource<JsonObject>> _asked = new(StringComparer.Ordinal);
    private Func<JsonNode?, Task>? _write;
    private long _numbered;

    /// <summary>Whether the client said it can ask its person, by a form.</summary>
    public bool CanBeAsked { get; private set; }

    /// <summary>
    /// Asks the person <paramref name="message"/> with a form of <paramref name="schema"/>, for as long as they take.
    /// </summary>
    /// <param name="message">What is asked.</param>
    /// <param name="schema">The form: an object of plain members, as MCP has it.</param>
    /// <param name="cancellationToken">Ends the asking, which the client is told.</param>
    /// <returns>What they filled in; <see langword="null"/> where they declined, closed the form, or the client could not ask.</returns>
    /// <exception cref="InvalidOperationException">The client cannot ask (<see cref="CanBeAsked"/>).</exception>
    public async Task<JsonObject?> AskAsync(string message, JsonObject schema, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(schema);

        if (!CanBeAsked || _write is not { } write)
        {
            throw new InvalidOperationException("the client said nothing of asking its person");
        }

        var answered = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        string id;

        lock (_gate)
        {
            id = $"ask-{(++_numbered).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            _asked.Add(id, answered);
        }

        try
        {
            await write(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = "elicitation/create",
                ["params"] = new JsonObject { ["message"] = message, ["requestedSchema"] = schema.Copy() },
            }).ConfigureAwait(false);

            var response = await answered.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

            return response["result"] is JsonObject result && result["action"] is JsonValue action && action.TryGetValue<string>(out var said) && said == "accept"
                ? result["content"] as JsonObject ?? []
                : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await write(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "notifications/cancelled",
                ["params"] = new JsonObject { ["requestId"] = id, ["reason"] = "the call that asked was cancelled" },
            }).ConfigureAwait(false);
            throw;
        }
        finally
        {
            lock (_gate)
            {
                _asked.Remove(id);
            }
        }
    }

    /// <summary>Takes how the client is written to, once, as its serving begins.</summary>
    /// <param name="write">Writes one message to it.</param>
    internal void ReachedBy(Func<JsonNode?, Task> write) => _write = write;

    /// <summary>Reads what the client's <c>initialize</c> says it can do: a form is asked where it names elicitation, and no mode of it alone but another.</summary>
    /// <param name="request">The request.</param>
    internal void Greeted(JsonObject request)
        => CanBeAsked = ((request["params"] as JsonObject)?["capabilities"] as JsonObject)?["elicitation"] is JsonObject elicitation
            && (elicitation.Count == 0 || elicitation.ContainsKey("form"));

    /// <summary>Hands on the client's response to the asking it names; one to none is nothing.</summary>
    /// <param name="response">The response.</param>
    internal void Answered(JsonObject response)
    {
        if (response["id"] is JsonValue named && named.TryGetValue<string>(out var id))
        {
            lock (_gate)
            {
                _asked.GetValueOrDefault(id)?.TrySetResult(response);
            }
        }
    }
}
