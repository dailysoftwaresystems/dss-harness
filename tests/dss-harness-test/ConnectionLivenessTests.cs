using System.Net;
using System.Net.Sockets;
using System.Text;
using DssHarness.Core.Agents.Http;
using DssHarness.Core.Help;
using DssHarness.Core.Web;

namespace DssHarness.Tests;

/// <summary>
/// A connection is asked whether its other end is there (<see cref="ConnectionLiveness"/>): one whose other end answers
/// nothing fails as a network that failed, and one whose answer is only long in coming is never cut. The other end that
/// went without a word is a server here that takes the connection and answers no ping of it, for the system of this machine
/// answers every probe of a socket of its own.
/// </summary>
public sealed class ConnectionLivenessTests
{
    /// <summary>Asked after a second of stillness, gone after a second unanswered.</summary>
    private static readonly ConnectionLiveness Quick = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), 1);

    /// <summary>Past which a wait of these tests has hung.</summary>
    private static readonly TestBound Bound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A server that takes the request and goes silent, answering nothing ever again, not even a ping: the request fails as
    /// a network that failed, with no bound of the asker's. Red where the handler pings nothing (ConnectionLiveness.Pinging),
    /// the wait then having no end.
    /// </summary>
    [Fact]
    public async Task AnOtherEndThatAnswersNothing_FailsTheRequest_WithNoBoundOfTheAskers()
    {
        await using var server = new Http2Server(answersPings: false, answersAfter: null);
        using var client = new HttpMessageInvoker(ApiConnection.Connecting(Quick));

        var failed = await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(server.Asked(), Token)).WaitAsync(Bound, Token);

        Assert.True(server.Pinged, failed.ToString());
    }

    /// <summary>
    /// A server that answers only after several times as long as a gone one is known by, and is as long still within the body
    /// of its answer, as a model that thinks is, is waited for and read whole: each ping of it was answered. Red where a
    /// silent answer, not the connection, is what ends the wait.
    /// </summary>
    [Fact]
    public async Task ASlowLiveOtherEnd_IsNeverCut()
    {
        await using var server = new Http2Server(answersPings: true, answersAfter: Quick.Known * 3);
        using var client = new HttpMessageInvoker(ApiConnection.Connecting(Quick));

        using var answered = await client.SendAsync(server.Asked(), Token).WaitAsync(Bound, Token);

        Assert.Equal((HttpStatusCode.OK, true), (answered.StatusCode, server.Pinged));

        // The body came, so a ping came in its silence too: the server sends neither before it was pinged (SilentAsync).
        Assert.Equal("late", await answered.Content.ReadAsStringAsync(Token).WaitAsync(Bound, Token));
    }

    /// <summary>
    /// Over HTTP/1.1, where the system's probes of the socket are what asks, a server that sends the head of its answer, then
    /// its first words after several times as long as a gone one is known by, is read whole; and one whose socket goes as
    /// it is waited on ends the answer as a stream cut, which the clients ask again for.
    /// </summary>
    /// <param name="goes">Whether the server's socket goes instead of answering.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverHttp11_ASlowAnswerIsReadWhole_AndOneWhoseSocketGoesIsCut(bool goes)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        var serving = Task.Run(
            async () =>
            {
                using var taken = await listener.AcceptTcpClientAsync(Token);
                var stream = taken.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);

                while (await reader.ReadLineAsync(Token) is { Length: > 0 })
                {
                }

                await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n"u8.ToArray(), Token);
                await Task.Delay(Quick.Known * 3, Token);

                if (goes)
                {
                    // Gone at once, nothing said of an end: what is waited on is reset.
                    taken.Client.LingerState = new LingerOption(true, 0);
                    return;
                }

                // One chunk and the last: its size counted, for .NET 11 cuts an answer whose chunk does not end in CRLF where its size says.
                const string Late = "data: late\n\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"{Late.Length:x}\r\n{Late}\r\n0\r\n\r\n"), Token);
            },
            Token);

        using var connection = new ApiConnection(TimeProvider.System, ApiConnection.Connecting(Quick));
        var address = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1");
        var heard = new List<ApiEvent>();

        await foreach (var each in connection.PostAsync(new ApiPost(address, [], "{}"u8.ToArray()), Token))
        {
            heard.Add(each);
        }

        await serving;

        var only = Assert.Single(heard);

        if (goes)
        {
            Assert.IsType<ApiEvent.Cut>(only);
            return;
        }

        // The whole event, so one cut says why it was.
        Assert.Equal(new ApiEvent.Item("message", "late"), only);
    }

    /// <summary>
    /// Each connection the clients make is asked by the system so: probed once it has been still a minute, four times a
    /// quarter of a minute apart. Red where a socket is left to the system's own, which on most asks nothing.
    /// </summary>
    [Fact]
    public async Task AConnectedSocket_IsAskedByTheSystem()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, Token);
        ConnectionLiveness.Standard.Ask(socket);

        Assert.NotEqual(0, (int)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive)!);
        Assert.Equal(
            (60, 15, 4),
            ((int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime)!,
                (int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval)!,
                (int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount)!));
    }

    /// <summary>The clients' connection pings an HTTP/2 one it waits on, connects by a socket asked so, and asks for HTTP/2 where the API speaks it.</summary>
    [Fact]
    public async Task TheClientsConnection_AsksItsConnections_AndSpeaksHttp2WhereTheApiDoes()
    {
        using (var handler = ApiConnection.Connecting())
        {
            Assert.Equal(
                (HttpKeepAlivePingPolicy.WithActiveRequests, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60)),
                (handler.KeepAlivePingPolicy, handler.KeepAlivePingDelay, handler.KeepAlivePingTimeout));
            Assert.NotNull(handler.ConnectCallback);
        }

        using var seen = new Seen();
        using var connection = new ApiConnection(TimeProvider.System, seen);

        await foreach (var _ in connection.PostAsync(new ApiPost(new Uri("https://api.test/v1"), [], "{}"u8.ToArray()), Token))
        {
        }

        Assert.Equal((HttpVersion.Version20, HttpVersionPolicy.RequestVersionOrLower), seen.Spoke);
    }

    /// <summary>The help of the clients and of the fetch, and the README, say what becomes of a connection whose other end has gone.</summary>
    [Fact]
    public void HelpAndTheReadme_SayWhatBecomesOfADeadConnection()
    {
        const string Said = "a connection nothing moved on for 60 s is asked whether its other end is there: one that answers is waited on however long its answer takes, and one that answers nothing for 60 s more is gone and fails as a network that failed";

        Assert.Equal(Said, ConnectionLiveness.Standard.Said);
        Assert.Contains($"{Said}, its request asked again", Prose.Words(HelpTopics.Render("agent-clients")), StringComparison.Ordinal);
        Assert.Contains($"{Said}, the page then answered as not read and why", Prose.Words(HelpTopics.Render("agent-clients")), StringComparison.Ordinal);
        Assert.Contains($"{Said}, its request asked again", Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains($"{Said}, the page then answered as not read and why", Prose.Document("README.md"), StringComparison.Ordinal);
    }

    /// <summary>A handler that keeps the version a request asks for.</summary>
    private sealed class Seen : HttpMessageHandler
    {
        public (Version Version, HttpVersionPolicy Policy) Spoke { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Spoke = (request.Version, request.VersionPolicy);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Empty, Encoding.UTF8, "text/event-stream") });
        }
    }

    /// <summary>
    /// A server of one HTTP/2 connection on this machine, by its frames alone (RFC 9113): it takes the connection and the
    /// request, answers each ping or none, and answers the request 200 after a time, its body after as long again, or never.
    /// </summary>
    private sealed class Http2Server : IAsyncDisposable
    {
        private const byte DataFrame = 0x0;
        private const byte HeadersFrame = 0x1;
        private const byte SettingsFrame = 0x4;
        private const byte PingFrame = 0x6;
        private const byte Acknowledged = 0x1;

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _ends = CancellationTokenSource.CreateLinkedTokenSource(Token);
        private readonly SemaphoreSlim _writes = new(1);
        private readonly bool _answersPings;
        private readonly TimeSpan? _answersAfter;
        private readonly Task _serving;
        private volatile bool _pinged;
        private volatile TaskCompletionSource _ping = Awaited();

        public Http2Server(bool answersPings, TimeSpan? answersAfter)
        {
            (_answersPings, _answersAfter) = (answersPings, answersAfter);
            _listener.Start();
            _serving = Task.Run(ServeAsync);
        }

        /// <summary>Whether a ping of the client's came.</summary>
        public bool Pinged => _pinged;

        /// <summary>A request of the server, over HTTP/2 from its first byte.</summary>
        public HttpRequestMessage Asked()
            => new(HttpMethod.Get, $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/")
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            };

        public async ValueTask DisposeAsync()
        {
            await _ends.CancelAsync();
            await _serving;
            _listener.Stop();
            _writes.Dispose();
            _ends.Dispose();
        }

        private async Task ServeAsync()
        {
            try
            {
                using var taken = await _listener.AcceptTcpClientAsync(_ends.Token);
                var stream = taken.GetStream();
                var preface = new byte[24];
                await stream.ReadExactlyAsync(preface, _ends.Token);
                await FrameAsync(stream, SettingsFrame, 0, 0, []);

                var head = new byte[9];
                Task answering = Task.CompletedTask;

                while (await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, _ends.Token) == head.Length)
                {
                    var payload = new byte[(head[0] << 16) | (head[1] << 8) | head[2]];
                    await stream.ReadExactlyAsync(payload, _ends.Token);

                    switch (head[3])
                    {
                        case SettingsFrame when (head[4] & Acknowledged) == 0:
                            await FrameAsync(stream, SettingsFrame, Acknowledged, 0, []);
                            break;
                        case PingFrame when (head[4] & Acknowledged) == 0:
                            _pinged = true;
                            _ping.TrySetResult();

                            if (_answersPings)
                            {
                                await FrameAsync(stream, PingFrame, Acknowledged, 0, payload);
                            }

                            break;
                        case HeadersFrame when _answersAfter is { } after:
                            answering = AnswerAsync(stream, after, head[8]);
                            break;
                    }
                }

                await answering;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException)
            {
                // The client went, or the test ended.
            }
        }

        /// <summary>The request answered 200 - the one indexed field of the header table that says it - and, as long after, its body, the stream ended.</summary>
        private async Task AnswerAsync(NetworkStream stream, TimeSpan after, byte id)
        {
            const byte StreamEnded = 0x1;
            const byte HeadersEnded = 0x4;

            await SilentAsync(after);
            await FrameAsync(stream, HeadersFrame, HeadersEnded, id, [0x88]);
            await SilentAsync(after);
            await FrameAsync(stream, DataFrame, StreamEnded, id, "late"u8.ToArray());
        }

        /// <summary>Says nothing of the answer for <paramref name="after"/>, and on until the client has pinged within it, however late its machine lets it.</summary>
        private async Task SilentAsync(TimeSpan after)
        {
            var ping = _ping = Awaited();

            await Task.Delay(after, _ends.Token);
            await ping.Task.WaitAsync(_ends.Token);
        }

        private static TaskCompletionSource Awaited() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        private async Task FrameAsync(NetworkStream stream, byte type, byte flags, byte id, byte[] payload)
        {
            await _writes.WaitAsync(_ends.Token);

            try
            {
                await stream.WriteAsync((byte[])[0, 0, (byte)payload.Length, type, flags, 0, 0, 0, id, .. payload], _ends.Token);
            }
            finally
            {
                _writes.Release();
            }
        }
    }
}
