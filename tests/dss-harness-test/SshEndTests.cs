using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>How ssh says it ended before any session began, told from the same words anybody else prints on its stream.</summary>
public sealed class SshEndTests
{
    /// <summary>
    /// ssh's own words for each cause it ends by before a session, as each client measured says them, read from its last
    /// word - with what it says after one of its own accord, a jump's closing words where the call goes through one - and for
    /// this call's host, port and user, whichever way ssh names the host: as declared, as its own configuration does, as the
    /// address it was pinned to or one the name resolved to.
    /// </summary>
    [Theory]
    [InlineData(SshCause.NeverConnected, "Connection timed out during banner exchange\r\nConnection to 192.0.2.10 port 2222 timed out\r\n", "Connection timed out during banner exchange")]
    [InlineData(SshCause.NeverConnected, "Connection timed out during banner exchange\nConnection to 198.51.100.9 port 2222 timed out\n", "Connection timed out during banner exchange")]
    [InlineData(SshCause.NeverConnected, "ssh: Could not resolve hostname mac.local: No such host is known. \r\n", "ssh: Could not resolve hostname mac.local: No such host is known.")]
    [InlineData(SshCause.NeverConnected, "ssh: Could not resolve hostname real.example.test: Name or service not known\n", "ssh: Could not resolve hostname real.example.test: Name or service not known")]
    [InlineData(SshCause.NeverConnected, "ssh: connect to host 192.0.2.10 port 2222: Connection timed out\n", "ssh: connect to host 192.0.2.10 port 2222: Connection timed out")]
    [InlineData(SshCause.NeverConnected, "ssh.exe: connect to host MAC.local port 2222: Connection refused\n", "ssh.exe: connect to host MAC.local port 2222: Connection refused")]
    [InlineData(SshCause.NeverConnected, "banner exchange: Connection to UNKNOWN port -1: Connection refused\r\n", "banner exchange: Connection to UNKNOWN port -1: Connection refused")]
    [InlineData(
        SshCause.NeverConnected,
        "Pseudo-terminal will not be allocated because stdin is not a terminal.\nssh: connect to host fe80::1%eth0 port 2222: Network is unreachable\n",
        "ssh: connect to host fe80::1%eth0 port 2222: Network is unreachable")]
    [InlineData(
        SshCause.NeverConnected,
        "ssh: connect to host jump.example.test port 22: Connection timed out\nkex_exchange_identification: Connection closed by remote host\nConnection closed by UNKNOWN port 65535\n",
        "ssh: connect to host jump.example.test port 22: Connection timed out",
        true)]
    [InlineData(SshCause.KeyRefused, "Host key for mac.local has changed and you have requested strict checking.\nHost key verification failed.\n", "Host key verification failed.")]
    [InlineData(SshCause.LoginRefused, "harness@mac.local: Permission denied (publickey).\n", "harness@mac.local: Permission denied (publickey).")]
    [InlineData(SshCause.LoginRefused, "harness@192.0.2.10: Permission denied (publickey).\n", "harness@192.0.2.10: Permission denied (publickey).")]
    [InlineData(
        SshCause.LoginRefused,
        "Received disconnect from 192.0.2.10 port 2222:2: Too many authentication failures\r\nDisconnected from 192.0.2.10 port 2222\r\n",
        "Received disconnect from 192.0.2.10 port 2222:2: Too many authentication failures")]
    [InlineData(
        SshCause.LoginRefused,
        "Received disconnect from 192.0.2.10: 2: Too many authentication failures for harness\n",
        "Received disconnect from 192.0.2.10: 2: Too many authentication failures for harness")]
    [InlineData(
        SshCause.LoginRefused,
        "Received disconnect from fe80::1%2 port 2222:14: No supported methods left\nDisconnected from fe80::1%2 port 2222\n",
        "Received disconnect from fe80::1%2 port 2222:14: No supported methods left")]
    [InlineData(
        SshCause.LoginRefused,
        "Received disconnect from UNKNOWN port 65535:2: Too many authentication failures\nDisconnected from UNKNOWN port 65535\n",
        "Received disconnect from UNKNOWN port 65535:2: Too many authentication failures",
        true)]
    [InlineData(
        SshCause.LoginRefused,
        "Received disconnect from UNKNOWN port 65535:2: Too many authentication failures\r\nDisconnected from UNKNOWN port 65535\r\n",
        "Received disconnect from UNKNOWN port 65535:2: Too many authentication failures")]
    [InlineData(
        SshCause.NotAgreed,
        "Unable to negotiate with 192.0.2.10 port 2222: no matching key exchange method found. Their offer: sntrup761x25519-sha512\n",
        "Unable to negotiate with 192.0.2.10 port 2222: no matching key exchange method found. Their offer: sntrup761x25519-sha512")]
    [InlineData(SshCause.ConfigurationUnread, "command-line: line 0: Bad configuration option: hostt\n", "command-line: line 0: Bad configuration option: hostt")]
    [InlineData(
        SshCause.ConfigurationUnread,
        "/home/dev/.ssh/config line 3: Bad port 'abc'.\n/home/dev/.ssh/config: terminating, 1 bad configuration options\n",
        "/home/dev/.ssh/config: terminating, 1 bad configuration options")]
    [InlineData(SshCause.ConfigurationUnread, "Bad owner or permissions on /home/dev/.ssh/config\n", "Bad owner or permissions on /home/dev/.ssh/config")]
    public void SshsOwnLastWord_SaysWhyItEndedBeforeAnySession(SshCause cause, string standardError, string line, bool jumped = false)
        => Assert.Equal(new SshEnd(cause, line), SshEnd.Of(HostResults.Failed(255, standardError), jumped ? Jumped() : Mac()));

    /// <summary>
    /// Nothing else is such an end: what ssh fails over once the host answered, another program's line that holds its words,
    /// the same line of a startup file's own ssh or git ahead of the connection that then broke, and one that names another
    /// host, port or user than this call's; ssh's words for a connection given up after any line but the banner that never
    /// came, and a jump's closing words on a call that goes through no jump host. Red where each was looked for anywhere in
    /// what the connection carried, and where those words of ssh's were passed over after any line.
    /// </summary>
    [Theory]
    [InlineData("Connection to mac.local closed by remote host.\n")]
    [InlineData("kex_exchange_identification: read: Connection reset by peer\n")]
    [InlineData("banner exchange: Connection to 192.0.2.10 port 2222: invalid format\n")]
    [InlineData("Timeout, server mac.local not responding.\n")]
    [InlineData("Received disconnect from 192.0.2.10 port 2222:11: shutting down\nDisconnected from 192.0.2.10 port 2222\n")]
    [InlineData("Received disconnect from 192.0.2.10 port 2222:5: message authentication code incorrect\nDisconnected from 192.0.2.10 port 2222\n")]
    [InlineData("Received disconnect from 198.51.100.7 port 2222:2: Too many authentication failures\n")]
    [InlineData("Received disconnect from 192.0.2.10 port 2222:2: Too many authentication failures\nclient_loop: send disconnect: Broken pipe\n")]
    [InlineData("the build said: ssh: connect to host 192.0.2.10 port 2222: Connection refused\n")]
    [InlineData("the build said: Host key verification failed.\n")]
    [InlineData("ssh: connect to host mac.local port 2222: Connection timed out\nConnection closed by remote host.\n")]
    [InlineData("Host key verification failed.\nConnection closed by remote host.\n")]
    [InlineData("harness@mac.local: Permission denied (publickey).\nConnection closed by remote host.\n")]
    [InlineData("/home/dev/.ssh/config: line 3: Bad configuration option: hostt\nConnection closed by remote host.\n")]
    [InlineData("Bad owner or permissions on /home/dev/.ssh/config\nclient_loop: send disconnect: Broken pipe\n")]
    [InlineData("ssh: connect to host git.example.test port 2222: Connection timed out\n")]
    [InlineData("ssh: connect to host mac.local port 22: Connection timed out\n")]
    [InlineData("ssh: Could not resolve hostname git.example.test: No such host is known.\n")]
    [InlineData("git@mac.local: Permission denied (publickey).\n")]
    [InlineData("harness@git.example.test: Permission denied (publickey).\n")]
    [InlineData("Host key verification failed.\nConnection to 192.0.2.10 port 2222 timed out\n")]
    [InlineData("ssh: connect to host gitjump.example port 22: Connection timed out\nkex_exchange_identification: Connection closed by remote host\nConnection closed by UNKNOWN port 65535\n")]
    [InlineData("")]
    public void AnythingElse_IsNoSuchEnd(string standardError)
        => Assert.Null(SshEnd.Of(HostResults.Failed(255, standardError), Mac()));

    /// <summary>
    /// The words are ssh's only where ssh ended itself: not from a program that ran and gave another code, a call that
    /// reached its time, a WSL distribution, whose programs keep their own codes, or a program this machine ran itself - nor
    /// where an earlier call said them.
    /// </summary>
    [Fact]
    public void SshsWords_AreReadOnlyWhereItsLastCallEndedItself()
    {
        var refused = HostResults.Failed(255, "Host key verification failed.\n");

        Assert.NotNull(SshEnd.Of(refused, Mac()));
        Assert.Null(SshEnd.Of(refused with { ExitCode = 1 }, Mac()));
        Assert.Null(SshEnd.Of(refused with { TimedOut = true }, Mac()));
        Assert.Null(SshEnd.Of(refused with { StandardError = string.Empty, EarlierError = refused.StandardError }, Mac()));
        Assert.Null(SshEnd.Of(refused, new HostConnection { Host = HostId.Wsl("Example-Linux"), Distribution = "Example-Linux" }));
        Assert.Null(SshEnd.Of(refused, null));
    }

    /// <summary>
    /// A connection lost is what ssh's own last word says it lost, each way it says so; no other last word is, whatever code it
    /// ended with: a program's of the host, ssh's own of another host, ssh's own further up, one that ended before any session for
    /// a cause of its own, or none, as where a signal ended the program there. Red where what is left over is read as lost.
    /// </summary>
    [Theory]
    [InlineData(true, "Read from remote host mac.local: Connection reset by peer\r\nclient_loop: send disconnect: Connection reset by peer\r\n")]
    [InlineData(true, "client_loop: send disconnect: Broken pipe\n")]
    [InlineData(true, "Read from remote host mac.local: Connection reset by peer\n")]
    [InlineData(true, "Connection to mac.local closed by remote host.\r\n")]
    [InlineData(true, "Connection closed by 192.0.2.10 port 2222\r\n")]
    [InlineData(true, "kex_exchange_identification: read: Connection reset by peer\nConnection reset by 192.0.2.10 port 2222\n")]
    [InlineData(true, "kex_exchange_identification: Connection closed by remote host\n")]
    [InlineData(true, "Timeout, server mac.local not responding.\r\n")]
    [InlineData(true, "Connection to 192.0.2.10 port 2222 timed out\n")]
    [InlineData(true, "client_loop: ssh_packet_write_poll: Connection to 192.0.2.10 port 2222: Broken pipe\n")]
    [InlineData(true, "ssh_dispatch_run_fatal: Connection to 192.0.2.10 port 2222: message authentication code incorrect\n")]
    [InlineData(true, "Received disconnect from 192.0.2.10 port 2222:11: shutting down\nDisconnected from 192.0.2.10 port 2222\n")]
    [InlineData(true, "Killed by signal 15.\n")]
    [InlineData(true, "a line of the host's\nWrite failed: Broken pipe\n")]
    [InlineData(true, "mux_client_request_session: read from master failed: Broken pipe\n")]
    [InlineData(true, "Connection reset by UNKNOWN port 65535\r\n")]
    [InlineData(true, "Connection reset by UNKNOWN port -1\r\n")]
    [InlineData(true, "Connection closed by UNKNOWN port 65535\r\n")]
    [InlineData(true, "Connection to UNKNOWN port 65535 timed out\r\n")]
    [InlineData(true, "client_loop: ssh_packet_write_poll: Connection to UNKNOWN port 65535: Broken pipe\r\n")]
    [InlineData(true, "Connection closed by UNKNOWN port 65535\n", true)]
    [InlineData(true, "Connection to jump.example.test closed by remote host.\n", true)]
    [InlineData(false, "")]
    [InlineData(false, "Unhandled exception. System.IO.IOException: Connection reset by peer\n   at Program.Main()\n")]
    [InlineData(false, "Process terminated. Couldn't find a valid ICU package installed on the system.\nAborted\n")]
    [InlineData(false, "client_loop: send disconnect: Broken pipe\nAborted (core dumped)\n")]
    [InlineData(false, "Connection closed by 198.51.100.7 port 22\n")]
    [InlineData(false, "Connection reset by UNKNOWN port 22\n")]
    [InlineData(false, "Connection to git.example.test closed by remote host.\n")]
    [InlineData(false, "the build said: Write failed: Broken pipe\n")]
    [InlineData(false, "Host key verification failed.\n")]
    public void AConnectionLost_IsWhatSshsOwnLastWordSaysItLost(bool lost, string standardError, bool jumped = false)
    {
        var through = jumped ? Jumped() : Mac();
        var result = HostResults.Failed(255, standardError);

        Assert.Equal(lost, SshEnd.SaysItLost(result, through));
        Assert.Equal(lost, HostOutages.LostUnder(result, through) is not null);
        Assert.False(SshEnd.SaysItLost(result with { ExitCode = 134 }, through));
        Assert.False(SshEnd.SaysItLost(result with { TimedOut = true }, through));
        Assert.False(SshEnd.SaysItLost(result, new HostConnection { Host = HostId.Wsl("Example-Linux"), Distribution = "Example-Linux" }));
    }

    /// <summary>The connection to mac.local through a jump host its own configuration names: no name looked up here, no pin.</summary>
    private static HostConnection Jumped() => Mac() with { Pin = null, Resolved = null };

    /// <summary>The connection to mac.local, which ssh's own configuration maps to another name, resolved to two addresses and pinned to one.</summary>
    private static HostConnection Mac() => new()
    {
        Host = HostId.Ssh("mac"),
        Address = "mac.local",
        HostName = "real.example.test",
        User = "harness",
        Port = 2222,
        Pin = new SshPin("192.0.2.10", "[real.example.test]:2222"),
        Resolved = new ResolvedAddresses(new AddressResolution("real.example.test", Attempts: 1, ["192.0.2.10", "fe80::1%2"]), Substitute.For<IHostAddressResolver>()),
    };
}
