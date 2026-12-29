using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Processes;
using DssHarness.Core.Text;

namespace DssHarness.Core.Hosts;

/// <summary>Why ssh ended before any session of the call it was making began.</summary>
public enum SshCause
{
    /// <summary>It never connected: the name did not resolve, nothing took the connection, or what took it never answered as an ssh server.</summary>
    NeverConnected,

    /// <summary>It refused the key the host showed: the host answered, and would show the same key however long it was waited for.</summary>
    KeyRefused,

    /// <summary>
    /// The host whose key was taken refused the login, in whatever words speak of authentication, and would refuse it again - and
    /// may shut out whoever goes on asking.
    /// </summary>
    LoginRefused,

    /// <summary>It and the host agreed on no way to speak - a key exchange, a cipher, a kind of key - and would agree on none again.</summary>
    NotAgreed,

    /// <summary>It could not read its own configuration, so it connected to nothing, and would not however long a host was waited for.</summary>
    ConfigurationUnread,
}

/// <summary>
/// How ssh itself ended a call before any session of it began, by its own last words: the one reading of them, for every
/// reader that says nothing ran on the host - a request never served (<see cref="HostOutages.NeverServed(ProcessResult, HostAgentStart, HostConnection)"/>),
/// a call made again without its pin, a host that may be waking, the reason a report gives.
/// </summary>
/// <param name="Cause">Why it ended.</param>
/// <param name="Line">The line that says so, as ssh printed it.</param>
/// <remarks>
/// <para>
/// ssh ends with its own code at once after the line that says why, so only that line, where nothing of another's follows
/// it, says how the call ended. The same line further up is somebody else's: a host's startup file that runs git or
/// ssh prints it on the same stream, in a session that had begun, and a connection that then broke is said by ssh after it -
/// every call is made at ssh's own log level, whatever a configuration asks (<see cref="HostCommandRunner"/>), so a quieter
/// one never hides that. So each cause is matched from its line's start and read only as ssh's last word, what ssh itself
/// says after it aside - that the connection whose banner never came timed out, right after the line that says so, and,
/// where the call goes through a jump host or a command (<see cref="HostConnection.Resolved"/> unset), that no server spoke
/// to it - and one that names where ssh went is its own only where that is where this call went: the host and the port it
/// dialled, the user it logged in as. A jump host is named by its own ssh, whose words nothing but such an end of this
/// call's follows.
/// </para>
/// <para>
/// One case is left undecidable: a host's own ssh session that ends 255 with no words of ssh's after a startup file's own
/// line of one of these causes that names no host, port or user - "Host key verification failed.", a configuration's
/// line - or, on a call through a jump host or a command, whose jump's own ssh may name any host, one that names another
/// host than this call's, reads as ssh's own end of this call, since nothing on the stream tells the two apart.
/// </para>
/// <para>
/// Measured with OpenSSH for Windows 9.5p2 and 10.0p2 and Git for Windows' 10.5p1. A name that does not
/// resolve is "ssh: Could not resolve hostname", and an address where nothing answers "ssh: connect to
/// host ... port ...: Connection timed out", from each. A refused connection is "ssh: connect to host"
/// from Git's, and "banner exchange: Connection to UNKNOWN port -1" from the Windows builds, whose
/// connection has no far end to name. One taken where nothing then said it was an ssh server within the
/// connect timeout - a host asleep behind whatever took the connection for it, or one still waking - is
/// "Connection timed out during banner exchange", then "Connection to ... port ... timed out", from
/// 10.0p2 and 10.5p1 alike, measured against a listener that never spoke. A key refused is
/// "Host key verification failed." from each, after the lines that say which key. The words for a configuration
/// are OpenSSH's own: each line it cannot take said, then the file's end, "terminating, 1 bad configuration options",
/// where the line was a file's; and a file others can write to refused whole.
/// </para>
/// </remarks>
public sealed record SshEnd(SshCause Cause, string Line)
{
    /// <summary>
    /// Each cause by the start of the line ssh says it with; what the line names of where ssh went - the host, the port, the
    /// user - in the groups of those names.
    /// </summary>
    private static readonly IReadOnlyList<(SshCause Cause, Regex Says)> Causes =
    [
        (SshCause.NeverConnected, LinearRegex.Compile(@"^ssh(?:\.exe)?: Could not resolve hostname (?<host>\S+): ")),
        (SshCause.NeverConnected, LinearRegex.Compile(@"^ssh(?:\.exe)?: connect to host (?<host>\S+) port (?<port>\S+): ")),
        (SshCause.NeverConnected, LinearRegex.Compile("^(?:banner exchange: Connection to UNKNOWN port -1: |" + Regex.Escape(BannerTimedOut) + "$)")),
        (SshCause.KeyRefused, LinearRegex.Compile(@"^Host key verification failed\.$")),
        (SshCause.NotAgreed, LinearRegex.Compile(@"^Unable to negotiate with (?<host>\S+) port (?<port>\S+): ")),
        (SshCause.LoginRefused, LinearRegex.Compile(@"^(?<user>.+)@(?<host>[^\s@]+): Permission denied \(")),
        (SshCause.LoginRefused, LinearRegex.Compile(
            @"^Received disconnect from (?<host>\S+)(?: port (?<port>\S+):|: )(?:(?:14|15): |(?:[0-46-9]|[0-9]{2,}): .*[Aa]uthenticat)")),
        (SshCause.ConfigurationUnread, LinearRegex.Compile(
            @"^(?:(?:\S.* line [0-9]+: )?Bad configuration option: |\S.*: terminating, [0-9]+ bad configuration options$|Bad owner or permissions on )")),
    ];

    /// <summary>
    /// What ssh says last of a connection it had and lost, by the start of its line: closed or reset by the host, broken as it was
    /// read or written, silent past its keep-alives, given up, gone with the connection it shared, or ended by the host's own disconnect or by a signal to ssh here.
    /// </summary>
    private static readonly IReadOnlyList<Regex> Losses =
    [
        LinearRegex.Compile(@"^Connection to (?<host>\S+) closed by remote host\.$"),
        LinearRegex.Compile(@"^Connection (?:closed|reset) by (?<host>\S+) port (?<port>\S+)$"),
        LinearRegex.Compile(@"^Connection to (?<host>\S+) port (?<port>\S+) timed out$"),
        LinearRegex.Compile(@"^(?:(?:[a-z0-9_]+|banner exchange): )+Connection to (?<host>\S+) port (?<port>\S+): "),
        LinearRegex.Compile(@"^Disconnected from (?<host>\S+) port (?<port>\S+)$"),
        LinearRegex.Compile(@"^Received disconnect from (?<host>\S+)(?: port (?<port>\S+):|: )[0-9]+: "),
        LinearRegex.Compile(@"^Read from remote host (?<host>\S+): "),
        LinearRegex.Compile(@"^Timeout, server (?<host>\S+) not responding\.$"),
        LinearRegex.Compile("^(?:kex|ssh)_exchange_identification: "),
        LinearRegex.Compile("^[a-z0-9_]+: send disconnect: "),
        LinearRegex.Compile("^Write failed: "),
        LinearRegex.Compile("^mux_client_[a-z_]+: read from master failed: "),
        LinearRegex.Compile(@"^Killed by signal [0-9]+\.$"),
    ];

    /// <summary>What ssh says after a disconnect the host sent it, whose own line before it says why.</summary>
    private static readonly Regex Disconnected = LinearRegex.Compile(@"^Disconnected from (?<host>\S+) port (?<port>\S+)$");

    /// <summary>What ssh says where a connection was taken and no server's banner came within its connect timeout.</summary>
    private const string BannerTimedOut = "Connection timed out during banner exchange";

    /// <summary>What ssh says once more after it never heard a server's banner (<see cref="BannerTimedOut"/>): the connection it gives up.</summary>
    private static readonly Regex GivenUp = LinearRegex.Compile(@"^Connection to \S+ port (?<port>\S+) timed out$");

    /// <summary>That nothing ever spoke to ssh as a server, as it says where the ssh of a jump host it went through ended.</summary>
    private static readonly Regex NeverSpokenTo = LinearRegex.Compile("^(?:(?:kex|ssh)_exchange_identification|banner exchange: Connection to UNKNOWN port 65535): ");

    /// <summary>What ssh says after that of a connection that is a pipe to the jump host's ssh, which has no far end to name.</summary>
    private static readonly Regex JumpClosed = LinearRegex.Compile(@"^Connection (?:closed|reset) by UNKNOWN port -?[0-9]+$");

    /// <summary>
    /// How ssh ended the call <paramref name="result"/> came of, before any session of it began; <see langword="null"/> where
    /// its own last words say no such thing, which leaves untold what ran: the host answered, the call reached its time, or
    /// the connection broke - and for anything but an ssh call.
    /// </summary>
    /// <param name="result">What the call produced: the last made, where one was made again (<see cref="ProcessResult.EarlierError"/>).</param>
    /// <param name="through">The connection it was made over, or <see langword="null"/> for a program this machine ran itself.</param>
    public static SshEnd? Of(ProcessResult result, HostConnection? through)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (through is null || !EndedByItsCode(result, through))
        {
            return null;
        }

        var lines = LinesOf(result);
        var last = lines.Count - 1;
        var jumped = false;

        if (last > 0 && GivenUp.Match(lines[last]) is { Success: true } givenUp)
        {
            // Said only right after the banner that never came, and by its port alone: of an address ssh looked up itself it
            // names the one that took the connection, which this machine's own lookup may not have found.
            if (!IsPortOf(through, givenUp.Groups["port"].Value) || lines[last - 1] != BannerTimedOut)
            {
                return null;
            }

            last--;
        }
        else if (through.Resolved is null)
        {
            // Only a call through a jump host or a command, which looks the name up on its side, has a jump's closing words.
            var closed = last > 0 && JumpClosed.IsMatch(lines[last]) ? last - 1 : last;

            if (closed > 0 && NeverSpokenTo.IsMatch(lines[closed]))
            {
                last = closed - 1;
                jumped = true;
            }
        }

        // The host's disconnect is said by the line before it, which is ssh's own as it is.
        if (last > 0 && Disconnected.Match(lines[last]) is { Success: true } disconnected && (jumped || WentWhere(disconnected, through)))
        {
            last--;
        }

        if (last < 0)
        {
            return null;
        }

        foreach (var (cause, says) in Causes)
        {
            if (says.Match(lines[last]) is { Success: true } said)
            {
                return jumped || WentWhere(said, through) ? new SshEnd(cause, lines[last]) : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether ssh says, as its last word, that it lost the connection the call <paramref name="result"/> came of was made over.
    /// Its code alone does not say so: a program on the host that ends by that code, or that a signal ended there, gives it too, and
    /// then the last words are that program's, or there are none.
    /// </summary>
    /// <param name="result">What the call produced.</param>
    /// <param name="through">The connection it was made over.</param>
    /// <remarks>
    /// Of a call through a jump host or a command (<see cref="HostConnection.Resolved"/> unset) the line may name any host: the
    /// jump's own ssh says its end on the same stream.
    /// </remarks>
    public static bool SaysItLost(ProcessResult result, HostConnection through)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(through);

        return EndedByItsCode(result, through)
            && LinesOf(result) is [.., var last]
            && Losses.Any(says => says.Match(last) is { Success: true } said && (through.Resolved is null || WentWhere(said, through)));
    }

    /// <summary>Whether <paramref name="result"/> is an ssh call over <paramref name="through"/> that ended by the code ssh ends itself with.</summary>
    private static bool EndedByItsCode(ProcessResult result, HostConnection through)
        => through.Host.Kind == HostKind.Ssh && !result.TimedOut && result.ExitCode == HostProbes.SshFailed;

    /// <summary>What <paramref name="result"/>'s last call said on its standard error, line by line, the empty ones left out.</summary>
    private static List<string> LinesOf(ProcessResult result)
        => [.. LineSplitter.LinesOf(result.StandardError).Select(line => line.Trim()).Where(line => line.Length > 0)];

    /// <summary>
    /// What ssh names a host by where the connection has no far end to name as it writes the line: one that is a pipe to a jump host's
    /// ssh, and any that the host has just reset, whose address the system no longer gives.
    /// </summary>
    private const string NoFarEnd = "UNKNOWN";

    /// <summary>Whether what <paramref name="said"/> names of where ssh went, if anything, is where <paramref name="through"/> goes.</summary>
    private static bool WentWhere(Match said, HostConnection through)
        => (!said.Groups["host"].Success
                || HostProbes.Dials(through, said.Groups["host"].Value)
                || said.Groups["host"].Value == NoFarEnd)
            && (!said.Groups["port"].Success || IsPortOf(through, said.Groups["port"].Value))
            && (!said.Groups["user"].Success || said.Groups["user"].Value == through.User);

    /// <summary>Whether <paramref name="port"/>, as ssh prints one, is <paramref name="through"/>'s, or the none of a connection that is a pipe.</summary>
    private static bool IsPortOf(HostConnection through, string port)
        => port is "65535" or "-1" || port == through.Port.ToString(CultureInfo.InvariantCulture);
}
