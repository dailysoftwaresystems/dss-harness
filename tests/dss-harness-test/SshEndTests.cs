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
