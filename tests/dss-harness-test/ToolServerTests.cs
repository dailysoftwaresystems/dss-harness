using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The client of a language's own tool that is asked while it runs (<see cref="ToolServer"/>), over the process seam and a real
/// child (<see cref="Serve"/>) that speaks each shape a tool of a language here does (<see cref="ToolProtocol"/>).
/// </summary>
public sealed class ToolServerTests
{
    /// <summary>The mode of the child that speaks a shape, which its first argument names.</summary>
    internal const string Child = "tool-server";

    private static readonly CancellationToken Token = TestContext.Current.CancellationToken;

    /// <summary>Every shape, by the name the child knows it by.</summary>
    public static TheoryData<string> Shapes => ["lsp", "tsserver", "dart"];

    private static ToolProtocol Protocol(string shape) => shape switch
    {
        "lsp" => new LanguageServerProtocol(),
        "tsserver" => new TypeScriptServerProtocol(),
        _ => new DartAnalyzerProtocol(),
    };

    private static ToolServer Start(string shape, Action<string, JsonPart?>? told = null, Func<string, JsonPart?, ToolReply?>? asked = null, CancellationToken cancellationToken = default)
        => ToolServer.Start(new HarnessFactory().ProcessRunner, TestHost.ChildRequest(Child, shape), Protocol(shape), told, asked, cancellationToken);

    /// <summary>
    /// Each question is answered while the tool runs on, its input open: a second asked only once the first was answered is
    /// answered too, so a message reaches the tool, and its answer this client, as each is written and not at the tool's end.
    /// Its length is of its bytes, never of its characters. Red where the seam hands on what a child wrote once it has gone.
    /// </summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task EachQuestionIsAnsweredWhileTheToolRuns_WhateverItsShape(string shape)
    {
        await using var server = Start(shape, cancellationToken: Token);

        foreach (var text in new[] { "first", "João – 猫 🐈", "" })
        {
            var answer = await server.AskAsync("echo", new JsonObject { ["text"] = text }, Token);

            Assert.Equal(text, answer!.Value.GetProperty("text").GetString());
        }
    }

    /// <summary>
    /// Any number of questions wait at once and each is given its own answer, in whatever order the tool gives them: the first
    /// asked is answered last here. Each holds more than a pipe does, so the client writes on while answers come. Red where an
    /// answer is given to the question that waited longest.
    /// </summary>
    [Fact]
    public async Task ManyQuestionsWaitAtOnce_EachGivenItsOwnAnswer_InWhateverOrderTheyCome()
    {
        await using var server = Start("lsp", cancellationToken: Token);
        var padding = new string('x', 100_000);
        var held = server.AskAsync("hold", null, Token);
        var asked = Enumerable.Range(0, 100).Select(number => server.AskAsync("echo", new JsonObject { ["number"] = number, ["padding"] = padding }, Token)).ToList();
        var answers = await Task.WhenAll(asked);

        Assert.False(held.IsCompleted);
        Assert.Equal(Enumerable.Range(0, 100), answers.Select(answer => answer!.Value.GetProperty("number").GetInt32()));

        server.Tell("release", null);

        Assert.Equal("released", (await held)!.Value.GetString());
    }

    /// <summary>What the tool tells of itself is handed on in order, and a question of its own is answered, which its own answer waits for.</summary>
    [Fact]
    public async Task WhatTheToolTells_IsHandedOn_AndWhatItAsks_IsAnswered()
    {
        var told = new List<string>();
        await using var server = Start(
            "lsp",
            (name, parameters) => told.Add($"{name} {parameters?.GetInt32()}"),
            (method, parameters) => ToolReply.Of(new JsonArray($"{method} of {parameters!.Value.GetString()}")),
            Token);

        var answer = await server.AskAsync("ask", JsonValue.Create("rootUri"), Token);

        Assert.Equal("""["client/configuration of rootUri"]""", answer!.Value.GetRawText());
        Assert.Equal(["progress 1", "progress 2"], told);
    }

    /// <summary>
    /// A question of the tool's own is never left waiting: one nothing here answers, or that who is asked does not know, is told
    /// to be no question it answers; one refused is told why; and one whose answer is nothing is answered with that, none of them
    /// taken for another.
    /// </summary>
    [Fact]
    public async Task WhatTheToolAsks_IsToldApart_AsUnknown_Refused_OrAnsweredWithNothing()
    {
        var unanswered = (-32601, "'client/configuration' is not answered here");

        await using var nothing = Start("lsp", cancellationToken: Token);
        await using var unknown = Start("lsp", asked: (_, _) => null, cancellationToken: Token);
        await using var refusing = Start("lsp", asked: (_, _) => ToolReply.Refusing("it has no settings"), cancellationToken: Token);
        await using var answering = Start("lsp", asked: (_, _) => ToolReply.Of(null), cancellationToken: Token);

        Assert.Equal(unanswered, await RefusedAsync(nothing));
        Assert.Equal(unanswered, await RefusedAsync(unknown));
        Assert.Equal((-32603, "it has no settings"), await RefusedAsync(refusing));
        Assert.Null(await answering.AskAsync("ask", null, Token));

        static async Task<(int, string?)> RefusedAsync(ToolServer server)
            => (await server.AskAsync("ask", null, Token))!.Value.GetProperty("error") is var error ? (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()) : default;
    }

    /// <summary>
    /// A tool that dies while it is written to says what it died of, every line of it, never that it took no more: here it says
    /// two lines and exits with most of a question it was asked still unread. Red where the broken pipe is the why.
    /// </summary>
    [Fact]
    public async Task AToolThatDiesWhileItIsWrittenTo_SaysWhatItDiedOf()
    {
        await using var server = Start("lsp", cancellationToken: Token);
        var dying = server.AskAsync("die", null, Token);
        var written = server.AskAsync("echo", JsonValue.Create(new string('x', 8_000_000)), Token);

        foreach (var asked in new[] { dying, written })
        {
            Assert.EndsWith(" answers no more: out of memory; the heap is full", (await Assert.ThrowsAsync<ToolServerException>(() => asked)).Message, StringComparison.Ordinal);
        }
    }

    /// <summary>A question the tool refuses fails alone, with the tool's own words, and the next is answered.</summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task AQuestionTheToolRefuses_FailsAlone_WithItsWords(string shape)
    {
        await using var server = Start(shape, cancellationToken: Token);

        var refused = await Assert.ThrowsAsync<ToolServerException>(() => server.AskAsync("refuse", null, Token));

        Assert.EndsWith(" does not answer 'refuse': no such place", refused.Message, StringComparison.Ordinal);
        Assert.Equal("no such place", refused.Refused);
        Assert.Equal(3, (await server.AskAsync("echo", JsonValue.Create(3), Token))!.Value.GetInt32());
    }

    /// <summary>
    /// A tool that ends fails every question under way and each asked after it, with what it said on its error stream: none
    /// waits for an answer that never comes.
    /// </summary>
    [Fact]
    public async Task AToolThatEnds_FailsEachQuestionUnderWay_AndEachAfterIt_WithWhatItSaid()
    {
        await using var server = Start("lsp", cancellationToken: Token);
        var held = server.AskAsync("hold", null, Token);
        var dying = server.AskAsync("die", null, Token);

        // Whoever waits for what it tells, and asked nothing, is told of its end too.
        Assert.EndsWith(" answers no more: out of memory; the heap is full", (await Assert.ThrowsAsync<ToolServerException>(() => server.Ended)).Message, StringComparison.Ordinal);

        foreach (var asked in new[] { () => held, () => dying, () => server.AskAsync("echo", null, Token) })
        {
            var gone = await Assert.ThrowsAsync<ToolServerException>(asked);

            Assert.EndsWith(" answers no more: out of memory; the heap is full", gone.Message, StringComparison.Ordinal);
            Assert.Null(gone.Refused);
        }
    }

    /// <summary>A tool that is not there says so to its first question: naming it, and why it could not be started.</summary>
    [Fact]
    public async Task AToolThatCannotBeStarted_SaysSoToItsFirstQuestion()
    {
        await using var server = ToolServer.Start(new HarnessFactory().ProcessRunner, new ProcessRequest { FileName = "no-such-language-server" }, new LanguageServerProtocol(), cancellationToken: Token);

        var gone = await Assert.ThrowsAsync<ToolServerException>(() => server.AskAsync("initialize", null, Token));

        Assert.StartsWith("no-such-language-server answers no more: 'no-such-language-server' could not be started: ", gone.Message, StringComparison.Ordinal);
    }

    /// <summary>A tool that writes what is no message is ended, and every question fails with what is wrong with it.</summary>
    [Fact]
    public async Task AToolThatWritesNoMessage_IsEnded_AndSaysWhatIsWrong()
    {
        await using var server = Start("lsp", cancellationToken: Token);

        var gone = await Assert.ThrowsAsync<ToolServerException>(() => server.AskAsync("chatter", null, Token));

        Assert.EndsWith(" answers no more: what stands where a message's header does is none: 'Starting up'", gone.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A tool let go whose end meets anything - a process it left that could not be ended, its output unread - costs nothing it answered: whoever lets it go is told, and the bind it was asked in says it,
    /// whichever language's tool it is. Red where its end is raised over the answers.
    /// </summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task AnEndThatIsNotWell_IsToldTheBind_AndNeverRaised(string shape)
    {
        var bind = Core.Codebase.CodeGraphBind.Begin();

        foreach (var (fails, by) in new (Exception, EndsUnwell.By)[] { (new ProcessStoppedException("pid 8 could not be ended", new CancellationToken(canceled: true)), EndsUnwell.By.ItsInput), (new IOException("the pipe is broken"), EndsUnwell.By.TheStop) })
        {
            await using (var server = ToolServer.Start(new EndsWith(new HarnessFactory().ProcessRunner, fails, by: by), TestHost.ChildRequest(Child, shape), Protocol(shape), cancellationToken: Token))
            {
                Assert.Equal(3, (await server.AskAsync("echo", JsonValue.Create(3), Token))!.Value.GetInt32());
            }
        }

        Assert.Collection(
            await bind.EndAsync(),
            said => Assert.EndsWith("The run was stopped, and pid 8 could not be ended", said, StringComparison.Ordinal),
            said => Assert.EndsWith(" was asked, and did not end well: the pipe is broken", said, StringComparison.Ordinal));
    }

    /// <summary>
    /// A question under way fails where the tool takes no more of what is written to it and a process of its tree cannot be ended, with both, and so does each after it; the bind is told of it only where
    /// no question was. Red where the question waits for ever on a tool that has gone.
    /// </summary>
    [Fact]
    public async Task AToolThatTakesNoMore_AndCannotBeEnded_FailsTheQuestionUnderWay()
    {
        var bind = Core.Codebase.CodeGraphBind.Begin();
        var unended = new ProcessStoppedException("pid 8 could not be ended", new CancellationToken(canceled: true));

        await using (var server = ToolServer.Start(new EndsWith(new HarnessFactory().ProcessRunner, unended, takes: 1), TestHost.ChildRequest(Child, "lsp"), new LanguageServerProtocol(), cancellationToken: Token))
        {
            Assert.Equal(3, (await server.AskAsync("echo", JsonValue.Create(3), Token))!.Value.GetInt32());

            foreach (var _ in new[] { "under way", "after it" })
            {
                var gone = await Assert.ThrowsAsync<ToolServerException>(() => server.AskAsync("echo", null, Token).WaitAsync(TestBound.Hang, Token));
                Assert.Contains("it takes nothing more: the pipe is closed", gone.Message, StringComparison.Ordinal);
                Assert.Contains("pid 8 could not be ended", gone.Message, StringComparison.Ordinal);
            }
        }

        await using (var server = ToolServer.Start(new EndsWith(new HarnessFactory().ProcessRunner, unended, takes: 1), TestHost.ChildRequest(Child, "lsp"), new LanguageServerProtocol(), cancellationToken: Token))
        {
            _ = await server.AskAsync("echo", JsonValue.Create(3), Token);
            server.Tell("release", null);
            _ = await Assert.ThrowsAsync<ToolServerException>(() => server.Ended.WaitAsync(TestBound.Hang, Token));
        }

        Assert.EndsWith("The run was stopped, and pid 8 could not be ended", Assert.Single(await bind.EndAsync()), StringComparison.Ordinal);
    }

    /// <summary>Runs a child as it is, its end once let go raised as <paramref name="fails"/> (<see cref="EndsUnwell"/>), and nothing written to it taken after <paramref name="takes"/> messages.</summary>
    private sealed class EndsWith(IProcessRunner inner, Exception fails, int takes = int.MaxValue, EndsUnwell.By by = EndsUnwell.By.Either) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (takes < int.MaxValue && request.StandardInput is { } input)
            {
                request = request with { StandardInput = ChildInput.WrittenBy((stream, exited) => input.WriteTo(new TakesNoMore(stream, takes), exited)) };
            }

            return EndsUnwell.RunAsync(inner, request, () => Task.FromResult(fails), by, cancellationToken);
        }

        public Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>What is written to it, passed on; past <paramref name="takes"/> messages, a pipe whose reader closed it.</summary>
    private sealed class TakesNoMore(Stream to, int takes) : MemoryStream
    {
        private int _taken;

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_taken++ >= takes)
            {
                throw new IOException("the pipe is closed");
            }

            to.Write(buffer);
        }

        public override void Flush() => to.Flush();
    }

    /// <summary>A stop of the sync is the stop to whoever asks, never a failure of the tool's; and one let go has ended with it.</summary>
    [Fact]
    public async Task AStop_IsTheStopToWhoAsks_AndTheToolHasGone()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        int id;

        await using (var server = Start("lsp", cancellationToken: stop.Token))
        {
            id = (await server.AskAsync("pid", null, Token))!.Value.GetInt32();
            var held = server.AskAsync("hold", null, Token);
            await stop.CancelAsync();

            Assert.True(Core.Results.KnownCauses.Stop(await Assert.ThrowsAnyAsync<OperationCanceledException>(() => held)));
            Assert.True(Core.Results.KnownCauses.Stop(await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server.AskAsync("echo", null, Token))));
        }

        Assert.Throws<ArgumentException>(() => Process.GetProcessById(id));
    }

    /// <summary>
    /// Messages are put together from pieces of any length - a byte at a time, two in one piece - under a header with other
    /// fields, in any case, and after a line a tool ends its message with; and a line that says nothing is none.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(1000)]
    public void MessagesArePutTogether_FromPiecesOfAnyLength(int piece)
    {
        Assert.Equal(["{\"a\":\"é\"}", "", "[1]"], Read(ToolFraming.ContentLength, "content-length: 10\r\nContent-Type: x\r\n\r\n{\"a\":\"é\"}\r\nContent-Length: 0\r\n\r\n\nContent-Length: 3\r\n\r\n[1]", piece));
        Assert.Equal(["{\"a\":\"é\"}", "[1]\r"], Read(ToolFraming.Lines, "{\"a\":\"é\"}\n\r\n\n  \n[1]\r\n[2", piece));
    }

    /// <summary>A header that gives no length, or none that is one, is refused, saying which.</summary>
    [Theory]
    [InlineData("Content-Type: x\r\n\r\n", "a message's header gives no Content-Length")]
    [InlineData("Content-Length: -1\r\n\r\n", "a message's Content-Length is no length: '-1'")]
    [InlineData("Content-Length: 1x\r\n\r\n", "a message's Content-Length is no length: '1x'")]
    [InlineData("hello\r\n", "what stands where a message's header does is none: 'hello'")]
    public void AHeaderThatGivesNoLength_IsRefused(string written, string said)
        => Assert.Equal(said, Assert.Throws<InvalidDataException>(() => Read(ToolFraming.ContentLength, written, 1000)).Message);

    /// <summary>The messages <paramref name="written"/> holds, its bytes arriving <paramref name="piece"/> at a time.</summary>
    private static List<string> Read(ToolFraming framing, string written, int piece)
    {
        var messages = new List<string>();
        var reader = framing.Read(message => messages.Add(Encoding.UTF8.GetString(message.Span)));

        foreach (var bytes in Encoding.UTF8.GetBytes(written).Chunk(piece))
        {
            reader.Take(bytes);
        }

        return messages;
    }

    /// <summary>
    /// The child: a tool that speaks the shape its first argument names, reading a message at a time and answering at once -
    /// written here by hand, so the client is held to the shape and not to its own reading of it.
    /// </summary>
    internal static int Serve(TextWriter error, string[] arguments)
    {
        var shape = arguments[0];
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        JsonPart held = default;

        while (Next(input, headed: shape == "lsp") is { } message)
        {
            var id = message.TryGetProperty(shape == "tsserver" ? "seq" : "id", out var named) ? named : default;
            var parameters = message.TryGetProperty(shape == "tsserver" ? "arguments" : "params", out var given) ? JsonNode.Parse(given.GetRawText()) : null;

            switch (message.GetProperty(shape == "tsserver" ? "command" : "method").GetString())
            {
                case "echo":
                    Answer(id, parameters);
                    break;
                case "pid":
                    Answer(id, Environment.ProcessId);
                    break;
                case "hold":
                    held = id;
                    break;
                case "release":
                    Answer(held, "released");
                    break;
                case "refuse":
                    Write(shape switch
                    {
                        "tsserver" => new JsonObject { ["seq"] = 0, ["type"] = "response", ["request_seq"] = Id(id), ["success"] = false, ["message"] = "no such place" },
                        _ => new JsonObject { ["id"] = Id(id), ["error"] = new JsonObject { ["code"] = 1, ["message"] = "no such place" } },
                    });
                    break;
                case "ask":
                    Write(new JsonObject { ["method"] = "progress", ["params"] = 1 });
                    Write(new JsonObject { ["method"] = "progress", ["params"] = 2 });
                    Write(new JsonObject { ["id"] = "its own", ["method"] = "client/configuration", ["params"] = parameters });
                    var reply = Next(input, headed: true)!.Value;
                    Answer(id, reply.GetProperty("id").GetString() != "its own" ? "another's answer"
                        : reply.TryGetProperty("result", out var result) ? JsonNode.Parse(result.GetRawText())
                        : new JsonObject { ["error"] = JsonNode.Parse(reply.GetProperty("error").GetRawText()) });
                    break;
                case "chatter":
                    output.Write("Starting up\n"u8);
                    output.Flush();
                    break;
                default:
                    error.Write("out of memory\nthe heap is full\n");
                    return 3;
            }
        }

        return 0;

        static JsonNode? Id(JsonPart id) => JsonNode.Parse(id.GetRawText());

        void Answer(JsonPart id, JsonNode? result)
            => Write(shape == "tsserver"
                ? new JsonObject { ["seq"] = 0, ["type"] = "response", ["request_seq"] = Id(id), ["success"] = true, ["body"] = result }
                : new JsonObject { ["id"] = Id(id), ["result"] = result });

        void Write(JsonObject message)
        {
            var body = Encoding.UTF8.GetBytes(message.ToJsonString());

            if (shape != "dart")
            {
                output.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n\r\n")));
            }

            output.Write(body);

            // A line's end: a message's own where one is a line, and one tsserver writes after each past the length it gave.
            if (shape != "lsp")
            {
                output.Write("\n"u8);
            }

            output.Flush();
        }
    }

    /// <summary>The next message of <paramref name="input"/>, read a byte at a time so none after it is taken; null at its end.</summary>
    private static JsonPart? Next(Stream input, bool headed)
    {
        if (Line(input) is not { } line)
        {
            return null;
        }

        if (!headed)
        {
            return JsonDepth.ParseDocument(line).RootElement;
        }

        var body = new byte[int.Parse(line["Content-Length: ".Length..], CultureInfo.InvariantCulture)];
        _ = Line(input);
        input.ReadExactly(body);
        return JsonDepth.ParseDocument(body).RootElement;

        static string? Line(Stream input)
        {
            var line = new ArrayBufferWriter<byte>();
            int read;

            while ((read = input.ReadByte()) is not (-1 or '\n'))
            {
                line.Write([(byte)read]);
            }

            return read == -1 && line.WrittenCount == 0 ? null : Encoding.UTF8.GetString(line.WrittenSpan).TrimEnd('\r');
        }
    }
}
