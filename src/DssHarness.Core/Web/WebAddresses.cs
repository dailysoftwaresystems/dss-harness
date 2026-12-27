using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace DssHarness.Core.Web;

/// <summary>
/// Which addresses the harness's own fetch asks and connects to: <c>http</c> and <c>https</c> addresses written whole
/// alone, and public hosts alone - never this machine, its network, a range no public host holds, or a cloud's metadata
/// service - so a page an agent asks for cannot reach what only this machine reaches. The one rule of each, asked of
/// every address a reader of the web takes, of every address a host resolves to and of the one a connection was in fact
/// made to.
/// </summary>
public static class WebAddresses
{
    /// <summary>The ranges no public host holds, IPv4's, each with what it is.</summary>
    private static readonly (byte[] Prefix, int Bits, string What)[] Version4 =
    [
        ([0, 0, 0, 0], 8, "'this network'"),
        ([10, 0, 0, 0], 8, "a private range"),
        ([100, 64, 0, 0], 10, "the carrier-shared range"),
        ([127, 0, 0, 0], 8, "this machine (loopback)"),
        ([169, 254, 0, 0], 16, "a link-local range, a cloud's metadata service among it"),
        ([172, 16, 0, 0], 12, "a private range"),
        ([192, 0, 0, 0], 24, "the protocols' own range"),
        ([192, 0, 2, 0], 24, "a range for documentation"),
        ([192, 88, 99, 0], 24, "the 6to4 relays' range"),
        ([192, 168, 0, 0], 16, "a private range"),
        ([198, 18, 0, 0], 15, "the benchmarking range"),
        ([198, 51, 100, 0], 24, "a range for documentation"),
        ([203, 0, 113, 0], 24, "a range for documentation"),
        ([224, 0, 0, 0], 4, "a multicast range"),
        ([240, 0, 0, 0], 4, "a reserved range"),
    ];

    /// <summary>The ranges no public host holds, IPv6's, each with what it is; one that embeds an IPv4 address is read by it.</summary>
    private static readonly (byte[] Prefix, int Bits, string What)[] Version6 =
    [
        (new byte[16], 128, "the unspecified address"),
        ([.. new byte[15], 1], 128, "this machine (loopback)"),
        ([0x01, 0x00, .. new byte[14]], 64, "the discard range"),
        ([0x00, 0x64, 0xFF, 0x9B, 0x00, 0x01, .. new byte[10]], 48, "a local network's own NAT64 range"),
        ([0x20, 0x01, 0x00, 0x00, .. new byte[12]], 23, "the protocols' own range"),
        ([0x20, 0x01, 0x0D, 0xB8, .. new byte[12]], 32, "a range for documentation"),
        ([0x20, 0x02, .. new byte[14]], 16, "the 6to4 range"),
        ([0xFC, .. new byte[15]], 7, "a unique local range, a cloud's metadata service among it"),
        ([0xFE, 0x80, .. new byte[14]], 10, "a link-local range"),
        ([0xFE, 0xC0, .. new byte[14]], 10, "a site-local range"),
        ([0xFF, .. new byte[15]], 8, "a multicast range"),
    ];

    /// <summary>The prefix of NAT64's well-known range, whose last four bytes are an IPv4 address.</summary>
    private static readonly byte[] Nat64 = [0x00, 0x64, 0xFF, 0x9B, .. new byte[12]];

    /// <summary>Whether <paramref name="address"/> is an absolute <c>http</c> or <c>https</c> address with a host.</summary>
    /// <param name="address">The address.</param>
    public static bool IsWeb([NotNullWhen(true)] string? address) => IsWeb(address, out _);

    /// <summary>Whether <paramref name="address"/> is an absolute <c>http</c> or <c>https</c> address with a host: <paramref name="uri"/>, as read.</summary>
    /// <param name="address">The address.</param>
    /// <param name="uri">The address as read; <see langword="null"/> where it is none.</param>
    public static bool IsWeb([NotNullWhen(true)] string? address, [NotNullWhen(true)] out Uri? uri)
    {
        if (Uri.TryCreate(address, UriKind.Absolute, out var read) && read.Scheme is "http" or "https")
        {
            uri = read;
            return true;
        }

        uri = null;
        return false;
    }

    /// <summary>
    /// How long a sitemap's <c>&lt;loc&gt;</c> may be: less than 2,048 characters, as the sitemaps protocol writes it - a fact of
    /// that protocol alone, which no other link is held to. A longer one is refused by name where a sitemap is read
    /// (<see cref="Index.SitemapDocument"/>), never dropped unsaid.
    /// </summary>
    public const int SitemapLocLength = 2048;

    /// <summary>
    /// <paramref name="link"/> as an absolute <c>http</c> or <c>https</c> address - read against <paramref name="relativeTo"/>
    /// where it is relative - or <see langword="null"/> where it names none. A link is an address however long it is: the
    /// one bound on a link's length is a sitemap's (<see cref="SitemapLocLength"/>), its reader's to hold.
    /// </summary>
    /// <param name="link">The link, as a page or an answer wrote it.</param>
    /// <param name="relativeTo">The address a relative link is read against; none where there is none.</param>
    public static string? Absolute(string? link, string? relativeTo)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return null;
        }

        var trimmed = link.Trim();

        // Asked as relative first: on Linux and macOS a path from the root ('/docs/x') also reads as an absolute address,
        // a file's, which it never is here.
        if (Uri.TryCreate(trimmed, UriKind.Relative, out var relative))
        {
            return relativeTo is not null
                && Uri.TryCreate(relativeTo, UriKind.Absolute, out var basis)
                && Uri.TryCreate(basis, relative, out var read)
                && IsWeb(read.AbsoluteUri)
                    ? read.AbsoluteUri
                    : null;
        }

        return IsWeb(trimmed, out var whole) ? whole.AbsoluteUri : null;
    }

    /// <summary>Why <paramref name="address"/> is no public address, in a few words; null where it is one.</summary>
    /// <param name="address">The address.</param>
    public static string? NotPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            return NotPublic(address.MapToIPv4());
        }

        var bytes = address.GetAddressBytes();

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return Version4.FirstOrDefault(range => Within(bytes, range.Prefix, range.Bits)).What;
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return "no internet address";
        }

        // An IPv4 address carried inside one of IPv6's: read as the address it carries, as the network reaches it.
        if (Within(bytes, Nat64, 96) || (bytes.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0 && (bytes[12] | bytes[13]) != 0))
        {
            return NotPublic(new IPAddress(bytes[12..]));
        }

        return Version6.FirstOrDefault(range => Within(bytes, range.Prefix, range.Bits)).What;
    }

    /// <summary>Whether <paramref name="bytes"/> stand in the range of <paramref name="prefix"/>'s first <paramref name="bits"/> bits.</summary>
    private static bool Within(byte[] bytes, byte[] prefix, int bits)
    {
        if (bytes.Length != prefix.Length)
        {
            return false;
        }

        var whole = bits / 8;

        if (!bytes.AsSpan(0, whole).SequenceEqual(prefix.AsSpan(0, whole)))
        {
            return false;
        }

        var rest = bits % 8;

        if (rest == 0)
        {
            return true;
        }

        var mask = (byte)(0xFF << (8 - rest));

        return (bytes[whole] & mask) == (prefix[whole] & mask);
    }
}

/// <summary>Finds the addresses a host's name stands for: the system's own lookup, which a test replaces.</summary>
public interface IWebNames
{
    /// <summary>Every address <paramref name="host"/> resolves to.</summary>
    /// <param name="host">A host's name.</param>
    /// <param name="cancellationToken">Stops the lookup.</param>
    Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken);
}

/// <summary>The system's own lookup of a name.</summary>
public sealed class SystemWebNames : IWebNames
{
    /// <inheritdoc/>
    public async Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
        => await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
}
