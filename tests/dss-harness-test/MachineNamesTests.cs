using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>Whether a host a word or a path spells is this machine, by the names and addresses its system reports for itself (<see cref="MachineNames"/>).</summary>
public sealed class MachineNamesTests
{
    /// <summary>A machine of a test's: its own name and its fully qualified one, an address of each family, and one link-local in a scope.</summary>
    private static readonly MachineNames Own = new(
        ["build-07", "build-07.corp.example."],
        [IPAddress.Parse("192.0.2.7"), IPAddress.Parse("2001:db8::5"), IPAddress.Parse("fe80::1%3")]);

    /// <summary>
    /// A host is this machine where its name or address says so with no lookup of it: <c>localhost</c> and the names under
    /// it in any case, a dot after it or none; a loopback or the unspecified address however the system's reading of an
    /// address spells it (<c>127.1</c>, <c>0</c>, IPv4 mapped into IPv6); one of the names this machine reports for itself,
    /// in any case, a dot after either or none; and an address of its interfaces, mapped into IPv6 or not, an IPv6 one
    /// whatever its scope. Red where a host that reaches this machine is read as another's - its path then named nowhere -
    /// or another machine's as this one.
    /// </summary>
    [Theory]
    [InlineData("localhost", ServerIs.ThisMachine)]
    [InlineData("LocalHost.", ServerIs.ThisMachine)]
    [InlineData("db.localhost", ServerIs.ThisMachine)]
    [InlineData("127.0.0.1", ServerIs.ThisMachine)]
    [InlineData("127.0.0.2", ServerIs.ThisMachine)]
    [InlineData("127.1", ServerIs.ThisMachine)]
    [InlineData("::1", ServerIs.ThisMachine)]
    [InlineData("::ffff:127.0.0.1", ServerIs.ThisMachine)]
    [InlineData("::1%lo", ServerIs.ThisMachine)]
    [InlineData("0.0.0.0", ServerIs.ThisMachine)]
    [InlineData("0", ServerIs.ThisMachine)]
    [InlineData("::", ServerIs.ThisMachine)]
    [InlineData("BUILD-07", ServerIs.ThisMachine)]
    [InlineData("build-07.", ServerIs.ThisMachine)]
    [InlineData("build-07.corp.example", ServerIs.ThisMachine)]
    [InlineData("192.0.2.7", ServerIs.ThisMachine)]
    [InlineData("::ffff:192.0.2.7", ServerIs.ThisMachine)]
    [InlineData("2001:DB8::5", ServerIs.ThisMachine)]
    [InlineData("fe80::1", ServerIs.ThisMachine)]
    [InlineData("fe80::1%eth0", ServerIs.ThisMachine)]
    [InlineData("db.example", ServerIs.AnotherMachine)]
    [InlineData("localhost.example", ServerIs.AnotherMachine)]
    [InlineData("build-07.example", ServerIs.AnotherMachine)]
    [InlineData("corp.example", ServerIs.AnotherMachine)]
    [InlineData("10.0.0.1", ServerIs.AnotherMachine)]
    [InlineData("192.0.2.8", ServerIs.AnotherMachine)]
    [InlineData("::2", ServerIs.AnotherMachine)]
    [InlineData("fe80::2", ServerIs.AnotherMachine)]
    [InlineData("", ServerIs.AnotherMachine)]
    public void AHost_IsThisMachine_WhereItsNameOrAddressSaysSo(string host, ServerIs expected)
        => Assert.Equal(expected, Own.Tell(host).Is);

    /// <summary>
    /// Where a reading of this machine's own could not be read, a host only that reading could name cannot be told from it -
    /// never read as another machine's, its path named nowhere - and every other host is told still: an unread name or
    /// computer's name leaves any name untold, an address told; unread DNS names leave one of its names in any domain
    /// untold - its fully qualified name could be that - and any other name told, a name under one of its names among them;
    /// unread interfaces' addresses leave any address untold - but a loopback and the unspecified address - and any name
    /// told. Each untold host says the reading that left it so, from the one answer: red where a failed reading leaves
    /// every host untold, or one it could have named another machine's, or the reason of another said.
    /// </summary>
    [Theory]
    [InlineData("names", "localhost", ServerIs.ThisMachine, null)]
    [InlineData("names", "build-07", ServerIs.ThisMachine, null)]
    [InlineData("names", "db.example", ServerIs.Untold, "its name could not be read: x")]
    [InlineData("names", "10.0.0.1", ServerIs.AnotherMachine, null)]
    [InlineData("names", "192.0.2.7", ServerIs.ThisMachine, null)]
    [InlineData("domain", "build-07.other.example", ServerIs.Untold, "its DNS names could not be read: x")]
    [InlineData("domain", "BUILD-07.other.example.", ServerIs.Untold, "its DNS names could not be read: x")]
    [InlineData("domain", "db.example", ServerIs.AnotherMachine, null)]
    [InlineData("domain", "a.build-07", ServerIs.AnotherMachine, null)]
    [InlineData("names", "a.build-07", ServerIs.Untold, "its name could not be read: x")]
    [InlineData("domain", "build-07", ServerIs.ThisMachine, null)]
    [InlineData("domain", "10.0.0.1", ServerIs.AnotherMachine, null)]
    [InlineData("addresses", "10.0.0.1", ServerIs.Untold, "its interfaces' addresses could not be read: x")]
    [InlineData("addresses", "[::2]", ServerIs.Untold, "its interfaces' addresses could not be read: x")]
    [InlineData("addresses", "127.0.0.1", ServerIs.ThisMachine, null)]
    [InlineData("addresses", "::", ServerIs.ThisMachine, null)]
    [InlineData("addresses", "192.0.2.7", ServerIs.ThisMachine, null)]
    [InlineData("addresses", "db.example", ServerIs.AnotherMachine, null)]
    [InlineData("addresses", "build-07", ServerIs.ThisMachine, null)]
    public void AHostOnlyAnUnreadReadingCouldName_IsUntold_SayingWhich_AndEveryOtherIsTold(string unread, string host, ServerIs expected, string? why)
    {
        var names = new MachineNames(
            ["build-07"],
            [IPAddress.Parse("192.0.2.7")],
            unread switch
            {
                "names" => new MachineUnread(Names: "its name could not be read: x"),
                "domain" => new MachineUnread(Domain: "its DNS names could not be read: x"),
                _ => new MachineUnread(Addresses: "its interfaces' addresses could not be read: x"),
            });
        var bare = host.Trim('[', ']');

        var told = names.Tell(bare);

        Assert.Equal((expected, why), (told.Is, told.Why));
    }

    /// <summary>
    /// The reading holds each name the system's readings give, in the order asked, once in any case: the name the machine
    /// gives itself, the computer's name, its DNS host name and that name's first label in the DNS domain it is configured
    /// in - an empty domain adding none, a dot after it taken off - and every address of its interfaces; all read, nothing
    /// is untold. Red where any source is left unread, so a word naming this machine by it reads as another machine's.
    /// </summary>
    [Fact]
    public void TheReading_HoldsEveryNameAndAddressTheSystemGives_EachOnce()
    {
        var addresses = new[] { IPAddress.Parse("192.0.2.7"), IPAddress.Parse("fe80::1%3") };
        var read = MachineNames.Read(() => "build-07", () => "BUILD07NB", () => ("BUILD-07", "corp.example"), () => addresses);

        Assert.Equal(["build-07", "BUILD07NB", "BUILD-07.corp.example"], read.Names);
        Assert.Equal(addresses, read.Addresses);
        Assert.Null(read.Unread);
        Assert.Equal(["build-07", "BUILD07NB"], MachineNames.Read(() => "build-07", () => "BUILD07NB", () => ("build-07", string.Empty), () => []).Names);
        Assert.Equal(
            ["build-07.lan.example", "build-07", "build-07.corp.example"],
            MachineNames.Read(() => "build-07.lan.example", () => "build-07", () => ("build-07.lan.example", "corp.example."), () => []).Names);
    }

    /// <summary>
    /// A reading the system refuses is untold, saying which and why, while the rest is read: the name it gives itself and the
    /// computer's name together, the DNS names - a refused call, or the resolver's configuration that could not be read - and
    /// the interfaces' addresses. Red where a refused reading ends the reading, or is passed over as though it answered
    /// nothing - a host another machine's that may be this one.
    /// </summary>
    [Fact]
    public void AReadingTheSystemRefuses_IsUntold_SayingWhy_TheRestRead()
    {
        var name = new SocketException((int)SocketError.NetworkDown);
        var computer = new InvalidOperationException("The computer name could not be obtained.");
        var dns = new NetworkInformationException(5);
        var faces = new NetworkInformationException(6);
        var refused = MachineNames.Read(() => throw name, () => throw computer, () => throw dns, () => throw faces);

        Assert.Empty(refused.Names);
        Assert.Empty(refused.Addresses);
        Assert.Equal(
            new MachineUnread(
                $"its name could not be read: {Said(name)}; its computer name could not be read: The computer name could not be obtained",
                $"its DNS names could not be read: {Said(dns)}",
                $"its interfaces' addresses could not be read: {Said(faces)}"),
            refused.Unread);

        var unreadable = new UnauthorizedAccessException("Access to the path is denied.");
        var partly = MachineNames.Read(() => "build-07", () => "build-07", () => throw unreadable, () => []);

        Assert.Equal(["build-07"], partly.Names);
        Assert.Equal(new MachineUnread(Domain: "its DNS names could not be read: Access to the path is denied"), partly.Unread);

        // The system's abort of the read, which the runtime raises as a cancellation nobody gave, is no stop: told the same.
        Assert.Equal(
            new MachineUnread(Domain: "its DNS names could not be read: the system ended the read"),
            MachineNames.Read(() => "build-07", () => "build-07", () => throw new OperationCanceledException("the system ended the read."), () => []).Unread);

        static string Said(Exception failure) => failure.Message.TrimEnd().TrimEnd('.');
    }

    /// <summary>
    /// The DNS domain a Unix resolver's configuration names is its domain line's value, or its search line's first, the last
    /// of those lines winning; a comment, a keyword not at the line's start or with no white space after it, and the root
    /// name none, a dot after it taken off. Red where a line is read that the resolver reads not, or one it reads passed over.
    /// </summary>
    [Theory]
    [InlineData("domain corp.example", "corp.example")]
    [InlineData("domain\tcorp.example.", "corp.example")]
    [InlineData("search a.example b.example", "a.example")]
    [InlineData("domain x.example|search y.example z.example", "y.example")]
    [InlineData("search y.example|domain x.example", "x.example")]
    [InlineData("nameserver 192.0.2.1|options ndots:2", "")]
    [InlineData("# domain x.example|; search y.example", "")]
    [InlineData(" domain x.example|domainx.example|domain", "")]
    [InlineData("domain .", "")]
    [InlineData("", "")]
    public void TheConfiguredDomain_IsWhatTheResolversConfigurationNames(string lines, string expected)
        => Assert.Equal(expected, MachineNames.ConfiguredDomain(lines.Split('|')));

    /// <summary>The reading of the configuration's lines is linear in them: red where it grows faster than the file.</summary>
    [Fact]
    public void TheConfiguredDomain_IsReadInLinearWork()
        => LinearWork.Holds(count => () => MachineNames.ConfiguredDomain(Enumerable.Repeat("search a.example b.example", count)), 32, "steps of the resolver configuration's lines");

    /// <summary>
    /// This machine's own reading - the production one, asking no resolver - reads every reading, and holds the name its
    /// system gives itself, its computer's name and its name in the DNS domain it is configured in (Windows' primary DNS
    /// suffix, elsewhere the resolver's configuration); each name it holds, in any case, and each address of its interfaces
    /// it read is told as this machine: red where any of them is left unread, so a word naming this machine by it reads as
    /// another machine's. The interfaces are read once, by the reading itself - an address coming or going since is none
    /// of its - and nothing here asks a resolver or waits on one.
    /// </summary>
    [Fact]
    public void ThisMachinesOwnNamesAndAddresses_AreThisMachine_AsItsSystemIsConfiguredWithThem()
    {
        var own = new HostPlatform().OwnNames;
        var host = Dns.GetHostName();
        var label = host.Split('.')[0];
        var domain = OperatingSystem.IsWindows() ? IPGlobalProperties.GetIPGlobalProperties().DomainName
            : File.Exists(MachineNames.ResolverConfiguration) ? MachineNames.ConfiguredDomain(File.ReadLines(MachineNames.ResolverConfiguration))
            : string.Empty;

        Assert.Null(own.Unread);
        Assert.Contains(host, own.Names, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Environment.MachineName, own.Names, StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(own.Addresses);
        string[] told = [.. own.Names, .. own.Names.Select(name => name.ToUpperInvariant()), .. own.Addresses.Select(address => address.ToString()), .. domain.Length > 0 ? [$"{label}.{domain}"] : Array.Empty<string>()];

        Assert.All(told, name => Assert.Equal(ServerTold.ThisMachine, own.Tell(name)));
    }
}
