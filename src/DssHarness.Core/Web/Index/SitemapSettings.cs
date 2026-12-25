using System.Globalization;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Web.Index;

/// <summary>What an index of a site reads, as its source's keys say it.</summary>
/// <param name="Site">The site: its scheme and host, as <c>https://digital.gov</c>.</param>
/// <param name="Sitemap">The sitemap's address; <see langword="null"/> where those <c>robots.txt</c> names are read, else <c>/sitemap.xml</c>.</param>
/// <param name="Include">Patterns of the paths of the pages read; every page where empty.</param>
/// <param name="Exclude">Patterns of the paths of pages never read.</param>
/// <param name="Refresh">How old it may be, and how long a page that could not be read waits, before it is read again.</param>
/// <remarks>Its pace is not its own: the source's turn on this machine is the run's gate's to give (<see cref="WebFetchGate.Pace"/>), its crawl delay the site's.</remarks>
public sealed record SitemapSettings(string Site, string? Sitemap, IReadOnlyList<GlobPattern> Include, IReadOnlyList<GlobPattern> Exclude, TimeSpan Refresh)
{
    /// <summary>
    /// What its index holds depends on, said as one text: the site, the sitemap read and the patterns - not how old the
    /// index may be, nor its pace. An index filled under another is filled again.
    /// </summary>
    public string Fingerprint
    {
        get
        {
            string[] parts = [Site, Sitemap ?? string.Empty, string.Join('\n', Include), string.Join('\n', Exclude)];

            // An index filled while a brace and a bracket were characters of a name holds other pages than the same patterns
            // take now: a pattern that holds one is another pattern than its text was.
            var said = JsonSerializer.Serialize(Include.Concat(Exclude).Any(pattern => GlobPattern.IsChoice(pattern.ToString())) ? [.. parts, "choices"] : parts);

            return FileContentHash.OfText(said);
        }
    }

    /// <summary>
    /// Every setting said as one text: <see cref="Fingerprint"/> and how old the index may be, which is how long a page that
    /// could not be read waits. A fill that stopped short is held off under these alone; under any changed, it begins at once.
    /// </summary>
    public string All => $"{Fingerprint} {Refresh.Ticks.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Whether <paramref name="address"/> is a page of the site whose path the patterns let be read (<see cref="Reads"/>).</summary>
    /// <param name="address">The page's address, absolute.</param>
    public bool ReadsPage(string address)
        => Uri.TryCreate(address, UriKind.Absolute, out var page)
            && string.Equals(page.GetLeftPart(UriPartial.Authority), Site, StringComparison.OrdinalIgnoreCase)
            && Reads(page.AbsolutePath);

    /// <summary>
    /// Whether a page whose path is <paramref name="path"/> is one the patterns let be read: included, where any are, and
    /// not excluded. A path no pattern reads - the site's root, a doubled separator - is read where no pattern is to
    /// include, and left out where one is, which <see cref="Unasked"/> says why of.
    /// </summary>
    /// <param name="path">The page's path, as its address writes it.</param>
    public bool Reads(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var readable = GlobPattern.Reads(path) ? path : null;

        return (Include.Count == 0 || (readable is not null && Include.Any(pattern => pattern.Matches(readable))))
            && (readable is null || !Exclude.Any(pattern => pattern.Matches(readable)));
    }

    /// <summary>
    /// Why the page of the site at <paramref name="address"/> is left out though no pattern left it out, as
    /// <see cref="GlobPattern.Cause"/> says it: its path is no path a pattern reads (<see cref="GlobPattern.Unread"/>), and
    /// patterns to include are given, which cannot be asked of it (<see cref="Reads"/>); null where it is not left out so,
    /// or is no page of the site.
    /// </summary>
    /// <param name="address">The page's address, absolute.</param>
    public string? Unasked(string address)
        => Include.Count > 0
            && Uri.TryCreate(address, UriKind.Absolute, out var page)
            && string.Equals(page.GetLeftPart(UriPartial.Authority), Site, StringComparison.OrdinalIgnoreCase)
            && GlobPattern.Unread(page.AbsolutePath) is { } why
                ? GlobPattern.Cause(why)
                : null;

    /// <summary>What is said of a page whose path no pattern reads, for <paramref name="cause"/> (<see cref="Unasked"/>).</summary>
    /// <param name="cause">Why, as <see cref="Unasked"/> says it.</param>
    public static string UnaskedSaid(string cause) => $"its path is no path a pattern reads ({cause}), so the source's include cannot be asked of it";
}
