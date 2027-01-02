using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The branch a remote names its default, as one read of it: what the remote's own HEAD names where it names a branch
/// here, else the first of its conventional branches that resolves.
/// </summary>
/// <param name="Reference">The default branch, under the remote (<c>origin/main</c>); null where none resolves here.</param>
/// <param name="Named">What the remote's own HEAD names, where it names a branch at all - here or not; null where it names none.</param>
public sealed record GitDefaultBranch(string? Reference, string? Named);

/// <summary>The remotes a repository names (<see cref="GitRemotes.RemotesAsync"/>).</summary>
/// <param name="Names">Each remote's name, in order.</param>
/// <param name="Tracked">The remote each branch tracks, by the branch's name; one that tracks none is not there. <c>.</c> is the repository itself.</param>
public sealed record GitRemotesNamed(IReadOnlyList<string> Names, IReadOnlyDictionary<string, string> Tracked);

/// <summary>The repository on a forge a remote's address names (<see cref="GitRemotes.ForgeAddress"/>).</summary>
/// <param name="Host">The host, as the address names it - with the web address's port, where it gives one.</param>
/// <param name="Owner">Who owns the repository on the forge.</param>
/// <param name="Name">The repository's name, <c>.git</c> left out.</param>
/// <param name="OverSsh">
/// Whether the address reaches the host over ssh, whose own configuration may name the host otherwise - an alias for one
/// of several accounts (<see cref="SshHostNames"/>).
/// </param>
public sealed record GitForgeAddress(string Host, string Owner, string Name, bool OverSsh)
{
    /// <summary>The repository as the forge's tool takes it: <c>host/owner/name</c>.</summary>
    public string Repository => $"{Host}/{Owner}/{Name}";

    /// <summary>The port an address over ssh names, where it is not ssh's own; null for any other, a web address's among them, which stands in <see cref="Host"/>.</summary>
    public string? SshPort { get; init; }
}

/// <summary>
/// What a repository's remotes say: their names, the one a branch tracks, the branch each names its default, the address
/// each fetches from, and the repository on a forge that address names.
/// </summary>
public static partial class GitRemotes
{
    /// <summary>The branch names tried, in order, where a remote's own HEAD names no branch here.</summary>
    public static IReadOnlyList<string> ConventionalBranches { get; } = ["main", "master"];

    /// <summary>The remote looked for where nothing names one: the one git's own clone names.</summary>
    public const string ConventionalRemote = "origin";

    /// <summary>
    /// Whether git reads a remote of the name <paramref name="word"/> from its legacy files - <c>remotes/&lt;name&gt;</c>
    /// and <c>branches/&lt;name&gt;</c> of the common directory (git's <c>valid_remote_nick</c>): a word that is not empty,
    /// <c>.</c> or <c>..</c>, and holds no directory separator. A remote its configuration names is git's by any name that
    /// does not start with <c>/</c> (<see cref="Chosen"/>).
    /// </summary>
    /// <param name="word">The word the command line gives.</param>
    public static bool IsNick(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        return word is not ("" or "." or "..") && !word.Contains('/') && !word.Contains(Path.DirectorySeparatorChar);
    }

    /// <summary>The address <paramref name="remote"/> fetches from, as git's configuration says it.</summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="remote">The remote's name.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">Git could not read it (<see cref="GitFailure.Exit"/>).</exception>
    public static Task<string> UrlAsync(this IGitClient gitClient, string directory, string remote, CancellationToken cancellationToken = default)
        => AddressAsync(gitClient, directory, remote, ["remote", "get-url", remote], cancellationToken);

    /// <summary>Every address <paramref name="remote"/> is pushed to, as git's configuration says them: others than it fetches from where that says so, and one push goes to each.</summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="remote">The remote's name.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">Git could not read it (<see cref="GitFailure.Exit"/>).</exception>
    public static async Task<IReadOnlyList<string>> PushUrlsAsync(this IGitClient gitClient, string directory, string remote, CancellationToken cancellationToken = default)
        => (await AddressAsync(gitClient, directory, remote, ["remote", "get-url", "--push", "--all", remote], cancellationToken).ConfigureAwait(false))
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static async Task<string> AddressAsync(IGitClient gitClient, string directory, string remote, IReadOnlyList<string> asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(remote);

        var read = await gitClient.RunAsync(directory, asked, cancellationToken: cancellationToken).ConfigureAwait(false);

        return read.Succeeded && read.StandardOutput.Trim() is { Length: > 0 } url
            ? url
            : throw GitFailure.Of($"git could not read the address of remote '{remote}': {read.FailureSentence}", met: read);
    }

    /// <summary>
    /// The repository on a forge an address names, by the one reading of a git address
    /// (<see cref="HostedOperands.GitAddressOf"/>): its host, owner and name, of <c>https://host/owner/name.git</c>,
    /// <c>ssh://user@host:port/owner/name</c> and <c>user@host:owner/name.git</c> alike - the user left out, an IPv6 host in
    /// its brackets, and the port but where the address is the forge's web one, whose port is its own. Null where the
    /// address names none: a path on the machine git runs on, a <c>file://</c> address, an absolute path on an ssh server,
    /// one of more or fewer parts than an owner and a name, or a host or a port no address holds - its port as its transport
    /// reads one (<see cref="GitAddress.PortRead"/>, the one reading of it: <c>ssh://git@host:+22/o/n</c> is port 22, as git
    /// reads it, and <c>https://host:x/o/n</c> none a web client reads).
    /// </summary>
    /// <param name="url">The remote's address.</param>
    /// <param name="platform">The system git runs on, which says how it reads an address: on Windows one that starts with a drive's name is a path (<see cref="HostedOperands.GitAddressOf"/>).</param>
    public static GitForgeAddress? ForgeAddress(string url, IHostPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(platform);

        var address = HostedOperands.GitAddressOf(url, platform.Current == PlatformId.Windows);

        // A path from an ssh server's root is a repository on that machine, no owner and name on a forge.
        if (address is not { Transport: "https" or "http" or "ssh" or "git", Hosted: { } hosted }
            || hosted.Host.Length == 0
            || hosted.Host.AsSpan().IndexOfAny('@', '[', ']') >= 0
            || !address.PortRead
            || (!address.Url && hosted.Path.StartsWith('/')))
        {
            return null;
        }

        var parts = hosted.Path.Trim('/').Split('/');

        if (parts.Length != 2 || parts.Any(part => part.Length == 0))
        {
            return null;
        }

        var host = hosted.Host.Contains(':', StringComparison.Ordinal) ? $"[{hosted.Host}]" : hosted.Host;
        var web = address.Transport is "https" or "http";
        var name = parts[1].EndsWith(".git", StringComparison.Ordinal) ? parts[1][..^4] : parts[1];

        return name.Length == 0 ? null : new GitForgeAddress(web && address.Port is { Length: > 0 } port ? $"{host}:{port}" : host, parts[0], name, address.Transport == "ssh")
        {
            SshPort = address.Transport == "ssh" && address.Port is { } dialed && dialed != SshHostNames.DefaultPort ? dialed : null,
        };
    }

    /// <summary>
    /// The repository's remotes as git lists them, and the one each branch tracks, told by one git of its configuration: a configuration
    /// git could not read is never read as naming none.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">Git could not read the configuration (<see cref="GitFailure.Exit"/>).</exception>
    public static async Task<GitRemotesNamed> RemotesAsync(this IGitClient gitClient, string directory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gitClient);

        var read = await gitClient.RunAsync(directory, ["config", "--null", "--get-regexp", @"^(remote\..*|branch\..*\.remote)$"], cancellationToken: cancellationToken).ConfigureAwait(false);

        // Git's own exit for a setting nobody made is 1.
        if (!read.Succeeded && (read.TimedOut || read.ExitCode != 1))
        {
            throw GitFailure.Of($"git could not read the repository's remotes, and which one a branch tracks: {read.StandardError.Trim()}", met: read);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var tracked = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var setting in (read.Succeeded ? read.StandardOutput : string.Empty).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var (key, value) = setting.IndexOf('\n', StringComparison.Ordinal) is >= 0 and var end ? (setting[..end], setting[(end + 1)..].Trim()) : (setting, string.Empty);
            var (from, to) = (key.IndexOf('.', StringComparison.Ordinal) + 1, key.LastIndexOf('.'));

            // A setting of no remote in particular, as remote.pushDefault, names none; and git passes one by whose name begins with a slash.
            if (to <= from || (key[..from] == "remote." && key[from] == '/'))
            {
                continue;
            }

            if (key[..from] == "remote.")
            {
                names.Add(key[from..to]);
            }
            else
            {
                // Set more than once, the last is the one git takes.
                tracked[key[from..to]] = value;
            }
        }

        return new GitRemotesNamed([.. names.Order(StringComparer.Ordinal)], tracked.Where(branch => branch.Value.Length > 0).ToDictionary(StringComparer.Ordinal));
    }

    /// <summary>
    /// The branch <paramref name="remote"/> names its default: what its own HEAD names, where that is a branch here, and
    /// failing that its <see cref="ConventionalBranches"/>, each tried until one resolves. A remote's HEAD still naming a
    /// branch since renamed - as after master became main - names none here, and is said in <see cref="GitDefaultBranch.Named"/>.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="directory">A directory inside the repository.</param>
    /// <param name="remote">The remote's name.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    public static async Task<GitDefaultBranch> DefaultBranchAsync(this IGitClient gitClient, string directory, string remote, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(remote);

        var declared = await gitClient
            .RunAsync(directory, ["symbolic-ref", "--short", $"refs/remotes/{remote}/HEAD"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var named = declared.Succeeded ? declared.StandardOutput.Trim() : string.Empty;

        if (named.Length > 0 && await gitClient.ResolveCommitAsync(directory, named, cancellationToken).ConfigureAwait(false) is not null)
        {
            return new GitDefaultBranch(named, named);
        }

        foreach (var conventional in ConventionalBranches)
        {
            var candidate = $"{remote}/{conventional}";

            if (await gitClient.ResolveCommitAsync(directory, candidate, cancellationToken).ConfigureAwait(false) is not null)
            {
                return new GitDefaultBranch(candidate, named.Length > 0 ? named : null);
            }
        }

        return new GitDefaultBranch(null, named.Length > 0 ? named : null);
    }
}
