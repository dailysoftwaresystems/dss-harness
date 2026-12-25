using System.Diagnostics.CodeAnalysis;

namespace DssHarness.Core.Hosts;

/// <summary>How a host is reached.</summary>
public enum HostKind
{
    /// <summary>The machine running the harness.</summary>
    Local,

    /// <summary>A WSL distribution on that machine, reached through wsl.exe.</summary>
    Wsl,

    /// <summary>A machine reached over ssh.</summary>
    Ssh,
}

/// <summary>What a kind of host reaches of the machine running the harness.</summary>
public static class HostKinds
{
    /// <summary>
    /// Whether a host of <paramref name="kind"/> reaches this machine's files: this machine itself, and a WSL distribution
    /// on it, which reaches its drives through their mounts (<c>/mnt/c</c> by default, <see cref="WindowsDriveMounts"/>); a
    /// machine reached over ssh reaches its own, whatever it is named. The one rule of it, decided by the kind alone, for
    /// every reader that keeps this machine's places from what a host reads.
    /// </summary>
    /// <param name="kind">The host's kind.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is no kind this build knows.</exception>
    public static bool ReachesThisMachinesFiles(this HostKind kind) => kind switch
    {
        HostKind.Local or HostKind.Wsl => true,
        HostKind.Ssh => false,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No kind of host this build knows."),
    };

    /// <summary>
    /// Whether a host of <paramref name="kind"/> reaches this machine's files through mounts of its own, which its mount table
    /// lists (<see cref="WindowsMountTable"/>): a WSL distribution, by its mounts of this machine's drives and shares. This
    /// machine judges where each reaches (<see cref="WindowsMountReach"/>), as it alone can ask where a place of it really is.
    /// </summary>
    /// <param name="kind">The host's kind.</param>
    public static bool ReachesThroughItsMounts(this HostKind kind) => kind == HostKind.Wsl;

    /// <summary>
    /// The places of this machine <paramref name="host"/> is handed to keep its reads from, each as the host names it: none
    /// for a host that reaches none of this machine's files (<see cref="ReachesThisMachinesFiles"/>); for this machine itself
    /// every spelling by long names Windows has for each, its short ones read there (<paramref name="spelt"/>, <see cref="Agents.Isolation.PlaceSpellings"/>); for a
    /// WSL distribution, where it reaches them through its mounts (<paramref name="mounted"/>, <see cref="WindowsMountReach"/>),
    /// and a place in its own files by the share Windows serves them under (<c>\\wsl$\&lt;distribution&gt;</c>,
    /// <c>\\wsl.localhost\&lt;distribution&gt;</c>) as the distribution names it (<see cref="WslShares.InDistribution"/>) -
    /// another distribution reaches that one only through a mount of the share, which its mounts say. Each once, in order.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="spelt">Each place of this machine by each of its spellings.</param>
    /// <param name="mounted">
    /// Where a host that reaches this machine's files through its mounts (<see cref="ReachesThroughItsMounts"/>) reaches
    /// them, as it names them; none for another.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The host is of no kind this build knows.</exception>
    public static IReadOnlyList<Processes.IsolatedPath> HandedTo(this HostId host, IReadOnlyList<Processes.IsolatedPath> spelt, IReadOnlyList<Processes.IsolatedPath> mounted)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(spelt);
        ArgumentNullException.ThrowIfNull(mounted);

        return !host.Kind.ReachesThisMachinesFiles() ? []
            : !host.Kind.ReachesThroughItsMounts() ? spelt
            : [.. spelt.Select(place => WslShares.InDistribution(place.Path, host.Name) is { } own ? place with { Path = own } : null)
                .OfType<Processes.IsolatedPath>()
                .Concat(mounted)
                .Distinct()];
    }
}

/// <summary>
/// A host, named the way the command line selects it: this machine, <c>--wsl &lt;distro&gt;</c> or
/// <c>--ssh &lt;name&gt;</c>. Names compare ignoring case, as configuration keys do.
/// </summary>
public sealed class HostId : IEquatable<HostId>
{
    private HostId(HostKind kind, string name)
    {
        Kind = kind;
        Name = name;
    }

    /// <summary>The machine running the harness.</summary>
    public static HostId Local { get; } = new(HostKind.Local, "local");

    /// <summary>How the host is reached.</summary>
    public HostKind Kind { get; }

    /// <summary>The distribution or ssh host name; <c>local</c> for this machine.</summary>
    public string Name { get; }

    /// <summary>A WSL distribution.</summary>
    public static HostId Wsl(string distribution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(distribution);
        return new HostId(HostKind.Wsl, distribution);
    }

    /// <summary>An ssh host.</summary>
    public static HostId Ssh(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new HostId(HostKind.Ssh, name);
    }

    public bool Equals(HostId? other)
        => other is not null
            && Kind == other.Kind
            && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => Equals(obj as HostId);

    public override int GetHashCode() => HashCode.Combine(Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(Name));

    /// <summary>Whether two hosts are one host, as <see cref="Equals(HostId?)"/> says - never whether they are one object.</summary>
    /// <remarks>
    /// Without it, <c>==</c> compared references: two ids made for one distribution were two hosts
    /// to it and one host to every dictionary, and a leg sharing a host with another was provisioned
    /// as though it stood on a host of its own.
    /// </remarks>
    public static bool operator ==(HostId? left, HostId? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Whether two hosts are different hosts.</summary>
    public static bool operator !=(HostId? left, HostId? right) => !(left == right);

    /// <summary>
    /// The physical machine this host runs on, which two hosts share when they contend for one
    /// machine's processors, memory and disk.
    /// </summary>
    /// <remarks>
    /// A WSL distribution runs on the machine running the harness, so it and <see cref="Local"/> are
    /// one machine however many distributions are declared; each ssh host is its own. This is what
    /// legs are chunked by, because two legs on one machine take that machine's cores from each
    /// other whatever their operating systems say, and a build timed while another build had the
    /// same processors measured something nobody asked about. Two ssh names that happen to reach one
    /// machine are counted as two, because nothing here can tell that they do.
    /// </remarks>
    public string MachineKey => Kind == HostKind.Ssh ? $"ssh:{Name.ToLowerInvariant()}" : "machine:local";

    /// <summary>
    /// How the host is reached, as the command line names its kind - <c>local</c>, <c>wsl</c>, <c>ssh</c> - the first word of
    /// <see cref="ToString"/>, and the first name of the place a pull by host lands its files under (<c>wsl/Ubuntu</c>).
    /// </summary>
    public string KindName => Kind switch
    {
        HostKind.Local => "local",
        HostKind.Wsl => "wsl",
        _ => "ssh",
    };

    /// <summary>The host as the command line names it: <c>local</c>, <c>wsl Ubuntu</c>, <c>ssh vps</c>.</summary>
    public override string ToString() => Kind == HostKind.Local ? KindName : $"{KindName} {Name}";

    /// <summary>
    /// Reads a host as <see cref="ToString"/> spells it, which is how a machine that dispatches a leg
    /// tells the host it sends it to which host that is.
    /// </summary>
    /// <param name="text">The host as it was spelled.</param>
    /// <param name="host">The host, when <paramref name="text"/> names one.</param>
    public static bool TryParse(string? text, [NotNullWhen(true)] out HostId? host)
    {
        host = (text?.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? []) switch
        {
            ["local"] => Local,
            ["wsl", var distribution] => Wsl(distribution),
            ["ssh", var name] => Ssh(name),
            _ => null,
        };

        return host is not null;
    }
}
