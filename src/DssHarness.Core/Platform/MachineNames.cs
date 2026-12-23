using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Platform;

/// <summary>
/// The names and addresses by which this machine's system reports itself (<see cref="IHostPlatform.OwnNames"/>), and the
/// one owner of whether a host - a name or an address, as a word or a path spells it - is this machine
/// (<see cref="Tell(string)"/>): a set-up's word its program reads as a place on a machine by its host
/// (<see cref="Processes.HostedOperands"/>), and a share's server (<see cref="IWindowsPlaces.Server"/>).
/// </summary>
/// <remarks>
/// Only what the system is configured with is read - the name it gives itself, its computer's name, the DNS domain it is
/// configured in and the addresses of its interfaces - never by asking a resolver or any other machine: no check makes a
/// network contact, and none waits on one. Never another name the user's own configuration points here - an alias of ssh's
/// configuration (<c>Host</c>, <c>HostName</c>), a line of the hosts file, a record of DNS: <see cref="Tell(string)"/> asks
/// no lookup of the host spelt, for what the program connecting resolves it to is its own reading of the user's own
/// configuration, which no tree holds - a file a word names instead, as ssh's <c>-F</c> does, is read as the place it is.
/// </remarks>
public sealed class MachineNames
{
    /// <summary>The names, one trailing dot taken off, in any case: a host's name is DNS's, which no case tells apart.</summary>
    private readonly HashSet<string> _names;

    /// <summary>The addresses, each as <see cref="Bare"/> reads it.</summary>
    private readonly HashSet<IPAddress> _addresses;

    /// <summary>A machine that reports <paramref name="names"/> and <paramref name="addresses"/> for itself.</summary>
    /// <param name="names">Its own names: the name it gives itself, and its fully qualified name.</param>
    /// <param name="addresses">Every address of its interfaces.</param>
    /// <param name="unread">Which of its readings could not be read, and why; <see langword="null"/> where all were.</param>
    public MachineNames(IReadOnlyList<string> names, IReadOnlyList<IPAddress> addresses, MachineUnread? unread = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(addresses);

        Names = names;
        Addresses = addresses;
        Unread = unread is { Names: null, Domain: null, Addresses: null } ? null : unread;
        _names = names.Select(Undotted).Where(name => name.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _addresses = addresses.Select(Bare).ToHashSet();
    }

    /// <summary>
    /// A machine that reports no name or address of its own: only the names every system gives itself - <c>localhost</c>, a
    /// loopback and the unspecified address - are this machine. What a test's double stands for, asking no resolver.
    /// </summary>
    public static MachineNames None { get; } = new([], []);

    /// <summary>Its own names: the name it gives itself, and its fully qualified name.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Every address of its interfaces.</summary>
    public IReadOnlyList<IPAddress> Addresses { get; }

    /// <summary>
    /// Which of its readings could not be read, and why; <see langword="null"/> where all were. A host only an unread
    /// reading could name is untold, saying why (<see cref="Tell(string)"/>), never another machine's; every other host is
    /// told still.
    /// </summary>
    public MachineUnread? Unread { get; }

    /// <summary>The file the resolver of a Unix system reads its configuration from: its DNS domain among it.</summary>
    internal const string ResolverConfiguration = "/etc/resolv.conf";

    /// <summary>
    /// The names and addresses this machine's system is configured with now - asked each time, for a machine's name follows
    /// the network it joins, and none of it asked of a resolver or any other machine: the name it gives itself
    /// (<c>gethostname</c>, <see cref="Dns.GetHostName"/>), the computer's name (<see cref="Environment.MachineName"/>:
    /// Windows' NetBIOS name, elsewhere the first label of the name), its fully qualified name in the DNS domain it is
    /// configured in - on Windows its DNS host name in its primary DNS suffix as <c>GetNetworkParams</c> says them
    /// (<see cref="IPGlobalProperties"/>), elsewhere its name in the domain its resolver's configuration names
    /// (<see cref="ConfiguredDomain"/>; the system's own domain name there is NIS's, no DNS name) - and every unicast address
    /// of every interface (<see cref="NetworkInterface.GetAllNetworkInterfaces"/>). A reading the system refuses is untold,
    /// saying why, and leaves the rest told.
    /// </summary>
    public static MachineNames OfThisMachine() => Read(
        Dns.GetHostName,
        () => Environment.MachineName,
        OperatingSystem.IsWindows() ? WindowsDnsNames : ResolverDnsNames,
        () => NetworkInterface.GetAllNetworkInterfaces().SelectMany(face => face.GetIPProperties().UnicastAddresses).Select(unicast => unicast.Address));

    /// <summary>
    /// The names and addresses the system's readings give (<see cref="OfThisMachine"/>), each asked once: the name it gives
    /// itself, the computer's name, its DNS host name and that name's first label in the DNS domain it is configured in,
    /// where one is, and every address of its interfaces; the names in the order asked, empty ones and each spelt again in
    /// another case left out. A reading refused is untold, saying why (<see cref="MachineUnread"/>): the name or the
    /// computer's name, any name; the DNS names, one of the names read in any domain - its first label one of them, a label
    /// after it - for its fully qualified name could be that; the addresses, any address.
    /// </summary>
    /// <param name="hostName">The name the machine gives itself.</param>
    /// <param name="computerName">The computer's name.</param>
    /// <param name="dnsNames">Its DNS host name and the DNS domain it is configured in, empty where it is in none.</param>
    /// <param name="addresses">Every address of its interfaces.</param>
    internal static MachineNames Read(
        Func<string> hostName,
        Func<string> computerName,
        Func<(string HostName, string DomainName)> dnsNames,
        Func<IEnumerable<IPAddress>> addresses)
    {
        var names = new List<string>();
        var interfaces = new List<IPAddress>();
        var unnamed = new List<string>();
        string? domainUnread = null;
        string? addressesUnread = null;

        try
        {
            names.Add(hostName());
        }
        catch (SocketException ex)
        {
            unnamed.Add($"its name could not be read: {Said(ex)}");
        }

        try
        {
            names.Add(computerName());
        }
        catch (InvalidOperationException ex)
        {
            unnamed.Add($"its computer name could not be read: {Said(ex)}");
        }

        try
        {
            var (dnsHost, domain) = dnsNames();

            names.Add(dnsHost);

            if (domain.Length > 0 && FirstLabel(dnsHost) is { Length: > 0 } label)
            {
                names.Add($"{label}.{Undotted(domain)}");
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is NetworkInformationException or SocketException)
        {
            domainUnread = $"its DNS names could not be read: {Said(ex)}";
        }

        try
        {
            interfaces.AddRange(addresses());
        }
        catch (NetworkInformationException ex)
        {
            addressesUnread = $"its interfaces' addresses could not be read: {Said(ex)}";
        }

        return new MachineNames(
            [.. names.Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
            interfaces,
            new MachineUnread(unnamed.Count == 0 ? null : ReportText.Apart(unnamed), domainUnread, addressesUnread));

        // Another's words in the middle of the sentence its reader ends: no stop after them.
        static string Said(Exception failure) => failure.Message.TrimEnd().TrimEnd('.');
    }

    /// <summary>
    /// The DNS domain a Unix resolver's configuration names (<c>resolv.conf</c>): the value of its <c>domain</c> line, or the
    /// first of its <c>search</c> line's, the last of those lines winning, as the resolver's manual says them - each a
    /// keyword at a line's start, white space after it; a line starting <c>#</c> or <c>;</c> a comment. Empty where it names
    /// none, or the root (<c>.</c>). Each line read once.
    /// </summary>
    /// <param name="lines">The configuration's lines.</param>
    internal static string ConfiguredDomain(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var domain = string.Empty;

        foreach (var line in lines)
        {
            Work.Step();

            foreach (var keyword in (ReadOnlySpan<string>)["domain", "search"])
            {
                if (line.Length > keyword.Length && line.StartsWith(keyword, StringComparison.Ordinal) && line[keyword.Length] is ' ' or '\t')
                {
                    var values = line[keyword.Length..].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

                    domain = values.Length == 0 ? domain : Undotted(values[0]);
                }
            }
        }

        return domain;
    }

    /// <summary>
    /// Windows' DNS host name and its primary DNS suffix, as <c>GetNetworkParams</c> says them: the fully qualified name the
    /// system gives itself.
    /// </summary>
    private static (string HostName, string DomainName) WindowsDnsNames()
    {
        var properties = IPGlobalProperties.GetIPGlobalProperties();

        return (properties.HostName, properties.DomainName);
    }

    /// <summary>
    /// A Unix system's name and the DNS domain its resolver's configuration names (<see cref="ConfiguredDomain"/>), the file
    /// read and nothing asked of the resolver; no domain where the file is not there.
    /// </summary>
    private static (string HostName, string DomainName) ResolverDnsNames()
        => (Dns.GetHostName(), File.Exists(ResolverConfiguration) ? ConfiguredDomain(File.ReadLines(ResolverConfiguration)) : string.Empty);

    /// <summary>The first label of a name: all of it before its first dot.</summary>
    private static string FirstLabel(string name) => name.IndexOf('.', StringComparison.Ordinal) is var dot and >= 0 ? name[..dot] : name;

    /// <summary>
    /// Whether <paramref name="host"/> - brackets taken off - is this machine, no lookup of it asked: <c>localhost</c> or a
    /// name under it (<c>a.localhost</c>), or one of <see cref="Names"/>, in any case, a dot after it or none; or an address
    /// - IPv4 as the system's own reading of one takes it (<c>127.1</c>), IPv6 with or without its scope - as
    /// <see cref="Tell(IPAddress)"/> tells it. Any other is another machine's, or untold where a reading that could have
    /// named it could not be read, saying that reading's why: for a name, the machine's name or its computer's name, or,
    /// for one of its names in a domain, its DNS names (<see cref="NameUnread"/>). The verdict and its why are one reading.
    /// </summary>
    /// <param name="host">The host, a name or an address.</param>
    public ServerTold Tell(string host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var name = Undotted(host);

        if (name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return ServerTold.ThisMachine;
        }

        if (Address(name) is { } address)
        {
            return Tell(address);
        }

        return _names.Contains(name) ? ServerTold.ThisMachine : NameUnread(name) is { } why ? ServerTold.Untold(why) : ServerTold.AnotherMachine;
    }

    /// <summary>The address <paramref name="name"/> spells, its scope taken off; none where it spells none.</summary>
    private static IPAddress? Address(string name)
    {
        var scope = name.IndexOf('%', StringComparison.Ordinal);

        return IPAddress.TryParse(scope < 0 ? name : name[..scope], out var address) ? address : null;
    }

    /// <summary>
    /// Why a name none of <see cref="Names"/> is could still be this machine's: its name or its computer's name unread, or
    /// its DNS names unread and the name one of its names in a domain - its first label one of them, a label after it -
    /// which the fully qualified name that reading gives could be (<c>build-07.other.example</c>; a name under one of its
    /// names, <c>a.build-07</c>, no reading of its gives). None where it is another machine's.
    /// </summary>
    private string? NameUnread(string name)
        => Unread?.Names
            ?? (Unread?.Domain is { } domain && FirstLabel(name) is var label && label.Length < name.Length && _names.Contains(label) ? domain : null);

    /// <summary>
    /// Whether <paramref name="address"/> is this machine: a loopback address (<c>127.0.0.0/8</c>, <c>::1</c>) or the
    /// unspecified address (<c>0.0.0.0</c>, <c>::</c>), which a connection reaches this machine by, or one of
    /// <see cref="Addresses"/> - each as <see cref="Bare"/> reads it, an IPv4 address mapped into IPv6 as itself and an
    /// IPv6 address whatever its scope, the cautious side of a link-local address another link may hold too. Any other is
    /// another machine's, or untold where its interfaces' addresses could not be read, saying why.
    /// </summary>
    /// <param name="address">The address.</param>
    public ServerTold Tell(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        var bare = Bare(address);

        return IPAddress.IsLoopback(bare) || bare.Equals(IPAddress.Any) || bare.Equals(IPAddress.IPv6Any) || _addresses.Contains(bare)
            ? ServerTold.ThisMachine
            : Unread?.Addresses is { } why ? ServerTold.Untold(why) : ServerTold.AnotherMachine;
    }

    /// <summary>A name with the one dot after it that makes it absolute taken off.</summary>
    private static string Undotted(string name) => name.EndsWith('.') ? name[..^1] : name;

    /// <summary>An address as compared: one mapped into IPv6 as the IPv4 address it maps, an IPv6 one with no scope.</summary>
    private static IPAddress Bare(IPAddress address)
        => address.IsIPv4MappedToIPv6 ? address.MapToIPv4()
            : address.AddressFamily == AddressFamily.InterNetworkV6 ? new IPAddress(address.GetAddressBytes())
            : address;
}

/// <summary>
/// Which of a machine's readings of its own names and addresses could not be read, each saying why
/// (<see cref="MachineNames.Unread"/>): a host only that reading could name is untold, every other told still.
/// </summary>
/// <param name="Names">Why its name or its computer's name could not be read: any name is untold then.</param>
/// <param name="Domain">Why its DNS names could not be read: one of its names in any domain is untold then.</param>
/// <param name="Addresses">Why its interfaces' addresses could not be read: any address is untold then.</param>
public sealed record MachineUnread(string? Names = null, string? Domain = null, string? Addresses = null);

/// <summary>What a host is, as <see cref="MachineNames.Tell(string)"/> tells it.</summary>
public enum ServerIs
{
    /// <summary>This machine.</summary>
    ThisMachine,

    /// <summary>Another machine.</summary>
    AnotherMachine,

    /// <summary>Which machine it is cannot be told.</summary>
    Untold,
}

/// <summary>
/// What a host - a server's name, a word's host, an address - is, and, where that cannot be told, why: one that cannot be
/// told always says why (<see cref="MachineNames.Tell(string)"/>).
/// </summary>
public sealed record ServerTold
{
    private ServerTold(ServerIs @is, string? why)
    {
        Is = @is;
        Why = why;
    }

    /// <summary>The host is this machine.</summary>
    public static ServerTold ThisMachine { get; } = new(ServerIs.ThisMachine, null);

    /// <summary>The host is another machine.</summary>
    public static ServerTold AnotherMachine { get; } = new(ServerIs.AnotherMachine, null);

    /// <summary>What it is.</summary>
    public ServerIs Is { get; }

    /// <summary>Why which machine it is cannot be told, where it cannot; <see langword="null"/> else.</summary>
    public string? Why { get; }

    /// <summary>Which machine the host is cannot be told, for <paramref name="why"/>.</summary>
    /// <param name="why">Why it cannot be told.</param>
    public static ServerTold Untold(string why)
    {
        ArgumentException.ThrowIfNullOrEmpty(why);

        return new ServerTold(ServerIs.Untold, why);
    }
}
