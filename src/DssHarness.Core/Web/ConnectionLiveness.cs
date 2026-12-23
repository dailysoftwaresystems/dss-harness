using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace DssHarness.Core.Web;

/// <summary>
/// How a connection is asked whether its other end is still there, while an answer is waited for on it: the one owner of it
/// for every connection an answer may be long in coming on - the API clients' (<see cref="Agents.Http.ApiConnection"/>) and
/// the harness's own fetch's (<see cref="HarnessFetch"/>). A connection whose other end went without a word - a machine
/// that lost its power, a cable, a network address translation that forgot it - carries nothing ever again and says
/// nothing of it, so a wait on it would have no end. The system probes the socket once it has been still for
/// <paramref name="Still"/>, then every <paramref name="Between"/>, and closes it after <paramref name="Probes"/> of them
/// unanswered; a connection that speaks HTTP/2 is pinged too, which reaches the server itself through a proxy, whose own
/// end of the socket answers the probes. Either fails what waits on it as a network's failure. The other end's system
/// answers a probe, and its HTTP/2 a ping, whatever its program is at, so an answer that is long in coming is never cut:
/// what is measured is the connection, never the wait. Bytes sent and never acknowledged are the system's own retries' to
/// give up on, and so is a connection that never comes.
/// </summary>
/// <param name="Still">How long nothing moved on a connection before it is asked, in whole seconds.</param>
/// <param name="Between">How long between one probe unanswered and the next, in whole seconds.</param>
/// <param name="Probes">How many probes in a row go unanswered before the other end is gone.</param>
internal sealed record ConnectionLiveness(TimeSpan Still, TimeSpan Between, int Probes)
{
    /// <summary>What every connection of the tool is asked by: still a minute, then four probes a quarter of a minute apart.</summary>
    public static ConnectionLiveness Standard { get; } = new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(15), 4);

    /// <summary>How long after the last sign of it a gone other end is known gone, at most.</summary>
    public TimeSpan Known => Still + (Between * Probes);

    /// <summary>
    /// Has the system ask <paramref name="connected"/> so. A connected one: .NET on Linux and macOS connects to a host of
    /// more addresses than one only by a socket no such option was set on.
    /// </summary>
    /// <param name="connected">A connected socket.</param>
    public void Ask(Socket connected)
    {
        ArgumentNullException.ThrowIfNull(connected);

        connected.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, (int)Still.TotalSeconds);
        connected.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, (int)Between.TotalSeconds);
        connected.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, Probes);
        connected.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
    }

    /// <summary>Has <paramref name="handler"/> ping each HTTP/2 connection a request waits on, as long still and as long unanswered as a socket's probes are.</summary>
    /// <param name="handler">The handler.</param>
    public SocketsHttpHandler Pinging(SocketsHttpHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        handler.KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests;
        handler.KeepAlivePingDelay = Still;
        handler.KeepAlivePingTimeout = Between * Probes;
        return handler;
    }

    /// <summary>Connects to <paramref name="endpoint"/> by a socket asked so: the host's own, or the proxy's the machine names.</summary>
    /// <param name="endpoint">The host and port.</param>
    /// <param name="cancellationToken">Stops the connection.</param>
    public async ValueTask<Stream> ConnectAsync(DnsEndPoint endpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
            Ask(socket);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>What becomes of a connection whose other end has gone, as help says it.</summary>
    public string Said
        => string.Create(CultureInfo.InvariantCulture, $"a connection nothing moved on for {Still.TotalSeconds:0} s is asked whether its other end is there: one that answers is waited on however long its answer takes, and one that answers nothing for {(Known - Still).TotalSeconds:0} s more is gone and fails as a network that failed");
}
