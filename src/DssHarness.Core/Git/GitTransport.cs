namespace DssHarness.Core.Git;

/// <summary>
/// The transport git reaches an address by, read as git's own transport layer reads one (git's <c>transport.c</c> and
/// <c>connect.c</c>), and the one rule of which a git of the tool's may use where the address came from a configuration the
/// work wrote: git's known-safe four (<see cref="Safe"/>), each run by git's own code and the user's own programs alone - so
/// no address runs a program it names. Given to git as the transports it may use at all (<see cref="Allowed"/>), which
/// outranks every configuration, the user's own rewrites of an address among it.
/// </summary>
internal static class GitTransport
{
    /// <summary>
    /// The transports git counts safe whatever names them (git's <c>protocol.allow</c> default), none of which runs a program
    /// an address or a repository's configuration names: <c>http</c> and <c>https</c>, through git's own helper; <c>ssh</c>,
    /// through the user's own ssh; and <c>git</c>, a connection of git's own.
    /// </summary>
    public static IReadOnlyList<string> Safe { get; } = ["http", "https", "ssh", "git"];

    /// <summary>The transports git may use, as <c>GIT_ALLOW_PROTOCOL</c> lists them: <see cref="Safe"/>, parted by colons.</summary>
    public static string Allowed { get; } = string.Join(':', Safe);

    /// <summary>
    /// The transport git reaches <paramref name="address"/> by: the name before a <c>::</c> where the address starts with
    /// one of URL-scheme characters (a letter or digit, then letters, digits, <c>+</c>, <c>-</c> and <c>.</c>) - a helper
    /// git runs as <c>git-remote-&lt;name&gt;</c>, <c>ext</c> and <c>fd</c> among them; else the scheme before a <c>://</c>,
    /// <c>ssh</c> for each spelling git reads as ssh; else <c>ssh</c> for git's scp-like form
    /// (<see cref="GitSsh.IsSshAddress"/>); else <c>file</c>, a path on this machine.
    /// </summary>
    /// <param name="address">The address, as a configuration holds it.</param>
    public static string Of(string address)
    {
        ArgumentNullException.ThrowIfNull(address);

        var at = 0;

        while (at < address.Length && (char.IsAsciiLetterOrDigit(address[at]) || (at > 0 && address[at] is '+' or '-' or '.')))
        {
            at++;
        }

        if (at > 0 && address.AsSpan(at).StartsWith("::", StringComparison.Ordinal))
        {
            return address[..at];
        }

        if (at > 0 && address.AsSpan(at).StartsWith("://", StringComparison.Ordinal))
        {
            var scheme = address[..at];

            return scheme is "ssh" or "git+ssh" or "ssh+git" ? "ssh" : scheme;
        }

        return GitSsh.IsSshAddress(address) ? "ssh" : "file";
    }

    /// <summary>
    /// Why git may not be given <paramref name="address"/> from a configuration the work wrote; null where it may: where its
    /// transport (<see cref="Of"/>) is one of <see cref="Safe"/>.
    /// </summary>
    /// <param name="address">The address, as a configuration holds it.</param>
    public static string? Refused(string address)
    {
        var transport = Of(address);

        if (Safe.Contains(transport, StringComparer.Ordinal))
        {
            return null;
        }

        var does = transport switch
        {
            "ext" => "it runs the command the address names",
            "fd" => "it talks over descriptors the address names",
            "file" => "it reaches a repository on this machine, where git runs under that repository's configuration and, for a push, its hooks",
            _ => $"git runs the program git-remote-{transport} for it",
        };

        return $"its transport '{transport}' is none of the {Safe.Count} git counts safe ({string.Join(", ", Safe)}): {does}";
    }
}
