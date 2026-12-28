using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>
/// What a .NET build inside the isolation is told where a package feed refused it for want of a sign-in: the user's
/// credentials for a feed are hidden from what the agents write, as every credential is, and NuGet's own words are a bare 401.
/// </summary>
internal static class PrivateFeed
{
    private static readonly Regex Address = LinearRegex.Compile(@"https?://[^\s\[\]]+", RegexOptions.CultureInvariant);
    private static readonly Regex UserInfo = LinearRegex.Compile("^(https?://)[^/]*@", RegexOptions.CultureInvariant);
    private static readonly Regex Refused = LinearRegex.Compile(@"(?:^|[^0-9])40[13] \(", RegexOptions.CultureInvariant);

    /// <summary>NuGet's code for a source it could not reach or was refused by.</summary>
    private const string Unreached = "NU1301";

    /// <summary>
    /// Which feed asked for a sign-in, why it was given none and what lets the build restore, as a clause; null where none did.
    /// Read from the codes and the address alone, in whatever language NuGet speaks: each line of its code, the address last
    /// named before the one that says 401 or 403.
    /// </summary>
    /// <param name="build">The build that failed; null too where its log cannot be read back, which its failure says elsewhere.</param>
    public static string? SignInHidden(PhaseResult build)
    {
        ArgumentNullException.ThrowIfNull(build);

        try
        {
            return SignInHidden(build.Output.Lines());
        }
        catch (PhaseOutputUnreadException)
        {
            return null;
        }
    }

    /// <summary>As <see cref="SignInHidden(PhaseResult)"/>, of the lines a build printed.</summary>
    /// <param name="lines">What the build printed.</param>
    public static string? SignInHidden(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        string? feed = null;

        foreach (var line in lines)
        {
            var at = line.IndexOf(Unreached, StringComparison.Ordinal);

            if (at < 0)
            {
                continue;
            }

            var said = line[(at + Unreached.Length)..];

            if (Address.Match(said) is { Success: true } address)
            {
                // A sign-in written in the address is a secret, whatever printed it.
                feed = UserInfo.Replace(address.Value.TrimEnd('.', '\'', '"'), "$1");
            }

            if (Refused.IsMatch(said))
            {
                return $"the package feed {(feed is null ? "it restores from" : $"'{feed}'")} asked for a sign-in, and no credential of the user's for a feed is given to what the agents write: "
                    + "a nuget.config in the tree that clears packageSources and names only feeds that ask for none, or a folder of the packages it needs, lets it restore inside the isolation";
            }
        }

        return null;
    }
}
