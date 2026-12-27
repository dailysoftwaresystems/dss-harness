using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Git;

/// <summary>
/// Whether git's own work reaches the user's SSH agent: a push to a remote over ssh, and a commit the repository signs with
/// an ssh key. The one rule of when a commit's or a push's hooks are given the agent's socket inside the operating system's
/// isolation - and of nothing else, so no other hook signs as the user.
/// </summary>
public static class GitSsh
{
    /// <summary>
    /// Whether git reaches <paramref name="url"/> over ssh, by the one reading of a git address
    /// (<see cref="HostedOperands.GitAddressOf"/>): <c>ssh://</c>, <c>git+ssh://</c> and <c>ssh+git://</c>, and the
    /// scp-like <c>[user@]host:path</c> - a <c>:</c> before any <c>/</c>, a host in brackets read to its <c>]</c>, which on
    /// Windows is no drive.
    /// </summary>
    /// <param name="url">The address, as git is handed it.</param>
    /// <param name="windows">Whether git runs on Windows, where an address that starts with a drive's name is a path (<see cref="HostedOperands.GitAddressOf"/>).</param>
    public static bool IsSshAddress(string url, bool windows) => HostedOperands.GitAddressOf(url, windows).Transport == "ssh";

    /// <summary>
    /// Whether a push from <paramref name="tree"/> to <paramref name="remote"/> goes over ssh: any address git pushes it to
    /// (<c>git remote get-url --push</c>, every rewrite applied), or the remote itself where it is an address.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="tree">The tree the push is from.</param>
    /// <param name="remote">The remote, by its name or its address.</param>
    /// <param name="platform">The system git runs on, which says how it reads an address: on Windows one that starts with a drive's name is a path (<see cref="HostedOperands.GitAddressOf"/>).</param>
    /// <param name="cancellationToken">Stops git.</param>
    public static async Task<bool> PushesOverSshAsync(IGitClient git, string tree, string remote, IHostPlatform platform, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrWhiteSpace(remote);
        ArgumentNullException.ThrowIfNull(platform);

        var windows = platform.Current == PlatformId.Windows;

        var addresses = await git.RunAsync(tree, ["remote", "get-url", "--push", "--all", remote], cancellationToken: cancellationToken).ConfigureAwait(false);

        return addresses.Succeeded ? addresses.OutputLines.Any(address => IsSshAddress(address, windows)) : IsSshAddress(remote, windows);
    }

    /// <summary>
    /// Whether a commit in <paramref name="tree"/> is signed with an ssh key, which ssh-keygen signs through the user's SSH
    /// agent: <c>commit.gpgSign</c> true and <c>gpg.format</c> <c>ssh</c>.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="tree">The tree the commit is made in.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public static async Task<bool> SignsCommitsWithSshAsync(IGitClient git, string tree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);

        // How a commit is signed is asked only where commits are signed.
        if (await git.RunAsync(tree, ["config", "--type=bool", "--get", "commit.gpgsign"], cancellationToken: cancellationToken).ConfigureAwait(false) is not { Succeeded: true, OutputLines: ["true", ..] })
        {
            return false;
        }

        var format = await git.RunAsync(tree, ["config", "--get", "gpg.format"], cancellationToken: cancellationToken).ConfigureAwait(false);

        return format is { Succeeded: true, OutputLines: [var named, ..] } && named.Trim() == "ssh";
    }
}
