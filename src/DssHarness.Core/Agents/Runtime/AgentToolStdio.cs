using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// MCP's stdio transport for a server of tools (<see cref="AgentToolServer"/>, which owns what each message means): one
/// JSON-RPC message to a line, in UTF-8, read from the client's end of the input until it is closed, each reply a line of
/// its own on the output, which holds nothing else. A call runs beside the messages after it, so a ping is answered and a
/// call cancelled while one runs.
/// </summary>
/// <remarks>
/// What the engine's own channel acknowledges with nothing of its own - a notification, a client's response - is not
/// answered here, nor is a call its client cancelled, as MCP says. A line that is no JSON, and one that is no message, are
/// answered with JSON-RPC's error of no request. A list of messages, which the protocol's version 2025-03-26 has a server
/// take, is answered with the list of their replies. A call whose client gave a <c>progressToken</c> is told of as it runs, each
/// notification a line of its own before the call's reply.
/// </remarks>
/// <param name="server">The server whose messages are carried.</param>
/// <param name="person">Whom a tool of the server asks through its client; none where no tool asks anybody.</param>
public sealed class AgentToolStdio(AgentToolServer server, McpPerson? person = null)
{
    private readonly AgentToolServer _server = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>Answers each message of <paramref name="input"/> on <paramref name="output"/> until the input ends, which cancels the calls still running.</summary>
    /// <param name="input">The client's messages, a line each.</param>
    /// <param name="output">Where the replies go.</param>
    /// <param name="cancellationToken">Ends the serving before the input does.</param>
    /// <exception cref="IOException">A reply could not be written while the client's input stood open.</exception>
    public async Task RunAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        using var session = new Session(_server, person, output, cancellationToken);
        await session.RunAsync(new StreamReader(input, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true)).ConfigureAwait(false);
    }

    /// <summary>One client's messages, from its first to the end of its input.</summary>
    private sealed class Session(AgentToolServer server, McpPerson? person, Stream output, CancellationToken cancellationToken) : IDisposable
    {
        private readonly CancellationTokenSource _ended = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        private readonly SemaphoreSlim _writing = new(1, 1);
        private readonly Lock _gate = new();

        /// <summary>Each call running, by its request's id (<see cref="AgentToolServer.Key"/>), with what cancels it.</summary>
        private readonly Dictionary<string, CancellationTokenSource> _calls = new(StringComparer.Ordinal);

        /// <summary>Each reply still owed, by a number of its own: dropped as it is given, so what is held is what runs.</summary>
        private readonly Dictionary<long, Task> _owed = [];
        private long _numbered;
        private Exception? _unwritten;

        public async Task RunAsync(TextReader messages)
        {
            person?.ReachedBy(WriteAsync);

            try
            {
                // A read of a console's input hears no stop, so the wait for it does.
                while (await messages.ReadLineAsync().WaitAsync(_ended.Token).ConfigureAwait(false) is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    var reply = ReplyOf(line);

                    if (reply.IsCompletedSuccessfully)
                    {
                        await WriteAsync(await reply.ConfigureAwait(false)).ConfigureAwait(false);
                    }
                    else
                    {
                        Owe(reply);
                    }
                }
            }
            catch (OperationCanceledException) when (_unwritten is not null && _ended.IsCancellationRequested)
            {
                // The client's end of the output went while its input stood: what a reply met is what is raised.
            }
            finally
            {
                await _ended.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(Owed()).ConfigureAwait(false);
            }

            if (_unwritten is { } met)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(met);
            }
        }

        public void Dispose()
        {
            _ended.Dispose();
            _writing.Dispose();
        }

        /// <summary>The reply a line is owed, made or on its way; none for one that is owed none.</summary>
        private Task<JsonNode?> ReplyOf(string line)
        {
            JsonNode? message;

            try
            {
                message = JsonDepth.ParseNode(line);
            }
            catch (JsonNameTwiceException)
            {
                return Task.FromResult<JsonNode?>(AgentToolServer.Unread(AgentToolServer.InvalidRequest, "the message writes a member twice"));
            }
            catch (JsonException ex)
            {
                return Task.FromResult<JsonNode?>(AgentToolServer.Unread(AgentToolServer.ParseError, $"the line is no JSON: {ex.Message}"));
            }

            if (message is not JsonArray batch)
            {
                return MessageAsync(message);
            }

            return batch.Count == 0
                ? Task.FromResult<JsonNode?>(AgentToolServer.Unread(AgentToolServer.InvalidRequest, "the list holds no message"))
                : ListAsync([.. batch.Select(MessageAsync)]);
        }

        /// <summary>The replies of a list of messages, as one list; none where none of them is owed one.</summary>
        private static async Task<JsonNode?> ListAsync(IReadOnlyList<Task<JsonNode?>> asked)
        {
            var replies = (await Task.WhenAll(asked).ConfigureAwait(false)).OfType<JsonNode>().ToArray();

            return replies.Length == 0 ? null : new JsonArray(replies);
        }

        /// <summary>
        /// The reply one message is owed. A call is begun before this returns, so a cancellation read after it finds it.
        /// </summary>
        private Task<JsonNode?> MessageAsync(JsonNode? message)
        {
            if (message is not JsonObject request)
            {
                return Task.FromResult<JsonNode?>(AgentToolServer.Unread(AgentToolServer.InvalidRequest, "the message is no object"));
            }

            if (request["method"] is null && (request.ContainsKey("result") || request.ContainsKey("error")))
            {
                // A response: to what a tool asked the client's person, and to nothing else, for the server asks nothing.
                person?.Answered(request);
                return Task.FromResult<JsonNode?>(null);
            }

            if (request["id"] is { } id && id.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number))
            {
                return Task.FromResult<JsonNode?>(AgentToolServer.Unread(AgentToolServer.InvalidRequest, "a request's id is a string or a number"));
            }

            if (request["method"]?.GetValueKind() != JsonValueKind.String && request["id"] is null)
            {
                return Task.FromResult<JsonNode?>(AgentToolServer.Unread(AgentToolServer.InvalidRequest, "the message names no method"));
            }

            if (request["method"] is JsonValue method && method.TryGetValue<string>(out var asked) && asked == "initialize")
            {
                person?.Greeted(request);
            }

            var read = server.Read(request);

            switch (read)
            {
                case AgentToolServerMessage.Answered answered:
                    // What the engine's channel acknowledges with no id of a request is owed nothing here.
                    return Task.FromResult<JsonNode?>(answered.Reply.ContainsKey("id") ? answered.Reply : null);
                case AgentToolServerMessage.Cancelled cancelled:
                    Cancel(cancelled.RequestId);
                    return Task.FromResult<JsonNode?>(null);
                case AgentToolServerMessage.Call call:
                    return Begun(call);
                default:
                    throw new InvalidOperationException($"a message of the kind '{read.GetType().Name}' is carried by no arm of the channel");
            }
        }

        /// <summary>A call begun, named by its request's id: MCP has a client use an id once, and one still running is told apart by it.</summary>
        private Task<JsonNode?> Begun(AgentToolServerMessage.Call call)
        {
            var key = AgentToolServer.Key(call.Id);
            var stop = CancellationTokenSource.CreateLinkedTokenSource(_ended.Token);

            lock (_gate)
            {
                if (!_calls.TryAdd(key, stop))
                {
                    stop.Dispose();
                    return Task.FromResult<JsonNode?>(AgentToolServer.Unread(AgentToolServer.InvalidRequest, $"a call of the id {key} is still running", call.Id));
                }
            }

            return Task.Run(async () =>
            {
                try
                {
                    var (reply, result) = await server.CallAsync(call with { CallId = call.CallId ?? key }, stop.Token, WriteAsync).ConfigureAwait(false);

                    // A cancelled call is answered nothing.
                    return result is null ? null : (JsonNode?)reply;
                }
                finally
                {
                    lock (_gate)
                    {
                        _calls.Remove(key);
                    }

                    stop.Dispose();
                }
            });
        }

        /// <summary>Cancels the call of the request <paramref name="key"/> names; one that ended, or never was, is nothing to cancel.</summary>
        private void Cancel(string key)
        {
            CancellationTokenSource? stop;

            lock (_gate)
            {
                _calls.TryGetValue(key, out stop);
            }

            try
            {
                stop?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // It ended between the two.
            }
        }

        /// <summary>Has <paramref name="reply"/> written once it is made, whatever is read meanwhile.</summary>
        private void Owe(Task<JsonNode?> reply)
        {
            lock (_gate)
            {
                var number = _numbered++;

                _owed.Add(number, Task.Run(async () =>
                {
                    try
                    {
                        await WriteAsync(await reply.ConfigureAwait(false)).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        // A reply no client is left to read is lost with it; any other ends the serving, and is raised.
                        if (!_ended.IsCancellationRequested)
                        {
                            lock (_gate)
                            {
                                _unwritten ??= ex;
                            }

                            await _ended.CancelAsync().ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            _owed.Remove(number);
                        }
                    }
                }));
            }
        }

        private Task[] Owed()
        {
            lock (_gate)
            {
                return [.. _owed.Values];
            }
        }

        /// <summary>Writes one reply, or a notification, as a line of its own, whole; nothing where none is owed.</summary>
        private async Task WriteAsync(JsonNode? reply)
        {
            if (reply is null)
            {
                return;
            }

            var line = Encoding.UTF8.GetBytes(reply.ToText(JsonStateFile.LineOptions) + "\n");
            await _writing.WaitAsync().ConfigureAwait(false);

            try
            {
                await output.WriteAsync(line, CancellationToken.None).ConfigureAwait(false);
                await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _writing.Release();
            }
        }
    }
}
