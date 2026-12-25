using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary>
/// MCP's stdio transport of a server of tools: a line for each message and each reply, a malformed line answered as
/// JSON-RPC says, calls beside the messages after them, and the serving ended as its input is.
/// </summary>
public sealed class AgentToolStdioTests
{
    private const string Ping = """{"jsonrpc":"2.0","id":"last","method":"ping"}""";
    private const string Pong = """{"jsonrpc":"2.0","id":"last","result":{}}""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Each line that is no request is answered with JSON-RPC's own error, its id null, and the server goes on to the next.
    /// Red where such a line ends the serving, or is answered with what a control channel is acknowledged by.
    /// </summary>
    [Theory]
    [InlineData("[]", "the list holds no message")]
    [InlineData("7", "the message is no object")]
    [InlineData("null", "the message is no object")]
    [InlineData("{}", "the message names no method")]
    [InlineData("""{"jsonrpc":"2.0","method":1}""", "the message names no method")]
    [InlineData("""{"jsonrpc":"2.0","id":{"a":1},"method":"ping"}""", "a request's id is a string or a number")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"id":2,"method":"ping"}""", "the message writes a member twice")]
    public async Task ALineThatIsNoRequest_IsAnsweredAsJsonRpcSays(string line, string why)
    {
        await using var client = new StdioClient(new Tools());

        await client.SendAsync(line, Ping);

        Assert.Equal("""{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":""" + $"\"{why}\"}}}}", await client.ReplyAsync());
        Assert.Equal(Pong, await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>A line that is no JSON is a parse error of no request, and the next line is answered.</summary>
    [Fact]
    public async Task ALineThatIsNoJson_IsAParseError()
    {
        await using var client = new StdioClient(new Tools());

        await client.SendAsync("{\"jsonrpc\":", Ping);
        var error = JsonNode.Parse(await client.ReplyAsync())!;

        Assert.Null(error["id"]);
        Assert.Equal(-32700, error["error"]!["code"]!.GetValue<int>());
        Assert.StartsWith("the line is no JSON: ", error["error"]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(Pong, await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>What is owed no answer is given none: a blank line, a notification, a client's response, the cancellation of no call, and a list of them alone.</summary>
    [Fact]
    public async Task WhatIsOwedNoAnswer_IsGivenNone()
    {
        const string Notification = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";
        await using var client = new StdioClient(new Tools());

        await client.SendAsync(
            string.Empty,
            Notification,
            """{"jsonrpc":"2.0","id":4,"result":{}}""",
            """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":99}}""",
            $"[{Notification}]",
            Ping);

        Assert.Equal(Pong, await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>A list of messages is answered with the list of their replies, in their order, a call's among them.</summary>
    [Fact]
    public async Task AListOfMessages_IsAnsweredWithTheListOfTheirReplies()
    {
        var tools = new Tools();
        tools.Hold.TrySetResult();
        await using var client = new StdioClient(tools);

        await client.SendAsync("[" + Call(1) + """,{"jsonrpc":"2.0","method":"notifications/initialized"},{"jsonrpc":"2.0","id":2,"method":"ping"}]""");

        Assert.Equal("[" + Answered(1) + """,{"jsonrpc":"2.0","id":2,"result":{}}]""", await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>
    /// A call runs beside the messages after it: a second call of its id is refused by the id, a ping is answered while it
    /// runs, and once it ends its answer is written - the call named to the tool by its request's id where the client names
    /// none.
    /// </summary>
    [Fact]
    public async Task ACall_RunsBesideTheMessagesAfterIt()
    {
        var tools = new Tools();
        await using var client = new StdioClient(tools);

        await client.SendAsync(Call(1), Call(1), Ping);

        Assert.Equal("""{"jsonrpc":"2.0","id":1,"error":{"code":-32600,"message":"a call of the id 1 is still running"}}""", await client.ReplyAsync());
        Assert.Equal(Pong, await client.ReplyAsync());

        tools.Hold.TrySetResult();

        Assert.Equal(Answered(1), await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());
        Assert.Equal(["1"], tools.Calls);
    }

    /// <summary>A call its client cancels is stopped and answered nothing, as MCP says. Red where its error of a cancelled call is written.</summary>
    [Fact]
    public async Task ACallCancelled_IsStopped_AndAnsweredNothing()
    {
        var tools = new Tools();
        await using var client = new StdioClient(tools);

        await client.SendAsync(Call(1));
        await tools.Began.Task.WaitAsync(Token);
        await client.SendAsync("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1}}""");
        await tools.Stopped.Task.WaitAsync(Token);
        await client.SendAsync(Ping);

        Assert.Equal(Pong, await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());
    }

    /// <summary>The input's end stops the call still running and ends the serving, nothing more written.</summary>
    [Fact]
    public async Task TheInputsEnd_StopsWhatRuns_AndEndsTheServing()
    {
        var tools = new Tools();
        await using var client = new StdioClient(tools);

        await client.SendAsync(Call(1));
        await tools.Began.Task.WaitAsync(Token);

        Assert.Equal([], await client.EndAsync());
        Assert.True(tools.Stopped.Task.IsCompletedSuccessfully);
    }

    /// <summary>A call's reply that cannot be written while the input stands open ends the serving, and is what it raises.</summary>
    [Fact]
    public async Task AReplyThatCannotBeWritten_EndsTheServing()
    {
        var tools = new Tools();
        using var client = new AnonymousPipeServerStream(PipeDirection.Out);
        using var input = new AnonymousPipeClientStream(PipeDirection.In, client.ClientSafePipeHandle);
        using var gone = new MemoryStream([], writable: false);
        var serving = new AgentToolStdio(new AgentToolServer(tools)).RunAsync(input, gone, Token);

        await client.WriteAsync(Encoding.UTF8.GetBytes(Call(1) + "\n"), Token);
        await tools.Began.Task.WaitAsync(Token);
        tools.Hold.TrySetResult();

        await Assert.ThrowsAsync<NotSupportedException>(() => serving);
    }

    /// <summary>
    /// A call whose client gave a progress token is told of as it runs, by that token as it was given - a text or a whole number -, each
    /// notification with a greater progress and none with a total, and all before the call's answer, which holds nothing of
    /// them; what is told once the call has ended is written nowhere. Red where a notification follows the answer.
    /// </summary>
    [Theory]
    [InlineData("7")]
    [InlineData("\"seven\"")]
    public async Task ACallThatAsksForItsProgress_IsToldOfItBeforeItsAnswer(string token)
    {
        var tools = new Tools { Telling = true };
        await using var client = new StdioClient(tools);

        await client.SendAsync(Call(1, token));
        await tools.Began.Task.WaitAsync(Token);

        Assert.Equal(Progress(1, "reading: 0 of 2 files"), await client.ReplyAsync());
        tools.Part!.One();
        Assert.Equal(Progress(2, "reading: 1 of 2 files"), await client.ReplyAsync());

        tools.Hold.TrySetResult();
        Assert.Equal(Answered(1), await client.ReplyAsync());
        tools.Part.One();

        await client.SendAsync(Ping);
        Assert.Equal(Pong, await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());

        string Progress(int told, string message)
            => """{"jsonrpc":"2.0","method":"notifications/progress","params":{"progressToken":""" + token + $",\"progress\":{told},\"message\":\"{message}\"}}}}";
    }

    /// <summary>A call that gives no progress token, or none MCP has, is told nothing of: its work has no progress to tell.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("1.5")]
    [InlineData("{}")]
    public async Task ACallThatAsksForNoProgress_IsToldNone(string? token)
    {
        var tools = new Tools { Telling = true };
        await using var client = new StdioClient(tools);

        await client.SendAsync(token is null ? Call(1) : Call(1, token));
        await tools.Began.Task.WaitAsync(Token);
        Assert.Null(tools.Part);
        tools.Hold.TrySetResult();

        Assert.Equal(Answered(1), await client.ReplyAsync());
        Assert.Equal([], await client.EndAsync());
    }

    private static string Call(int id, string token) => """{"jsonrpc":"2.0","id":""" + $"{id}" + ""","method":"tools/call","params":{"name":"held","_meta":{"progressToken":""" + token + "}}}";

    private static string Call(int id) => """{"jsonrpc":"2.0","id":""" + $"{id}" + ""","method":"tools/call","params":{"name":"held"}}""";

    private static string Answered(int id) => """{"jsonrpc":"2.0","id":""" + $"{id}" + ""","result":{"content":[{"type":"text","text":"done"}],"isError":false}}""";

    /// <summary>One tool, whose call answers once <see cref="Hold"/> is let go, or stops with its token.</summary>
    private sealed class Tools : IServedTools
    {
        public TaskCompletionSource Hold { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Began { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Calls { get; } = [];

        /// <summary>Whether a call tells how far it is, where that is asked.</summary>
        public bool Telling { get; init; }

        /// <summary>What it tells it by; null where nobody is shown it.</summary>
        public CallProgress.Part? Part { get; private set; }

        IReadOnlyList<AgentToolDefinition> IServedTools.Tools { get; } = [new("held", AgentCapability.Read, Barrier: false, "Waits.", """{"type":"object"}""")];

        public string ToolVersion => "1.2.3";

        public async Task<AgentToolCallResult> ServeAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
        {
            Calls.Add(call.Id);
            Part = Telling ? CallProgress.Current?.Begin(new WorkUnderWay("reading", Unit: "file", Done: 0, Total: 2)) : null;
            Began.TrySetResult();

            try
            {
                await Hold.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Stopped.TrySetResult();
                throw;
            }

            return new AgentToolCallResult(call.Id, Ok: true, "done", File: null, Ran: true);
        }
    }
}

/// <summary>A client of a server over standard input and output: two pipes, its messages written to one and the replies read from the other.</summary>
internal sealed class StdioClient : IAsyncDisposable
{
    private readonly AnonymousPipeServerStream _messages = new(PipeDirection.Out);
    private readonly AnonymousPipeServerStream _replies = new(PipeDirection.In);
    private readonly AnonymousPipeClientStream _input;
    private readonly AnonymousPipeClientStream _output;
    private readonly StreamReader _reader;
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    /// <summary>A client of the server of <paramref name="tools"/>.</summary>
    public StdioClient(IServedTools tools)
        : this((input, output, token) => new AgentToolStdio(new AgentToolServer(tools)).RunAsync(input, output, token))
    {
    }

    /// <summary>A client of what <paramref name="serve"/> serves over the two streams, its output closed as it ends.</summary>
    public StdioClient(Func<Stream, Stream, CancellationToken, Task> serve)
    {
        _input = new AnonymousPipeClientStream(PipeDirection.In, _messages.ClientSafePipeHandle);
        _output = new AnonymousPipeClientStream(PipeDirection.Out, _replies.ClientSafePipeHandle);
        _reader = new StreamReader(_replies, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Serving = Task.Run(async () =>
        {
            try
            {
                await serve(_input, _output, _token);
            }
            finally
            {
                _output.Dispose();
            }
        });
    }

    /// <summary>The serving, which ends once the client closes its end.</summary>
    public Task Serving { get; }

    /// <summary>Writes each of <paramref name="lines"/> as a message.</summary>
    public async Task SendAsync(params string[] lines)
    {
        await _messages.WriteAsync(Encoding.UTF8.GetBytes(string.Concat(lines.Select(line => line + "\n"))), _token);
        await _messages.FlushAsync(_token);
    }

    /// <summary>The next line the server wrote.</summary>
    public async Task<string> ReplyAsync() => await _reader.ReadLineAsync(_token) ?? throw new InvalidOperationException("the server closed its output with a reply still awaited");

    /// <summary>Closes the client's end, awaits the serving's, and gives every line written that was not read.</summary>
    public async Task<IReadOnlyList<string>> EndAsync()
    {
        _messages.Dispose();
        await Serving;
        return (await _reader.ReadToEndAsync(_token)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    public async ValueTask DisposeAsync()
    {
        _messages.Dispose();
        await Serving.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _input.Dispose();
        _output.Dispose();
        _reader.Dispose();
        _replies.Dispose();
    }
}
