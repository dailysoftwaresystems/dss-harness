using System.Globalization;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which branch the run's work in a submodule is on, there and on its remote: the one rule of the names it may take, so no branch the run did not make is moved in
/// either place.
/// </summary>
internal static class SubmoduleBranches
{
    /// <summary>
    /// The names tried, in order: the run's, numbered from its second. Never the branch the run is on: the submodule's repository may be read by others than the
    /// main one is, and nothing the harness adds there names anything of that.
    /// </summary>
    /// <param name="run">The run.</param>
    public static IEnumerable<string> Names(string run)
    {
        for (var n = 1; ; n++)
        {
            yield return n == 1 ? $"dssharness-{run}" : string.Create(CultureInfo.InvariantCulture, $"dssharness-{run}-{n}");
        }
    }

    /// <summary>The first of <see cref="Names"/> git can hold beside <paramref name="there"/>: none has it, begins with it as a directory, or is one it begins with.</summary>
    public static string Free(string run, IReadOnlyCollection<string> there)
        => Names(run).First(name => !there.Any(other => other == name || other.StartsWith(name + "/", StringComparison.Ordinal) || name.StartsWith(other + "/", StringComparison.Ordinal)));

    /// <summary>
    /// The branch of <paramref name="remote"/> the run's work in a submodule goes to: one of the names that stands there at a commit the run made, else the first
    /// free one - never a branch somebody else made, nor the one the remote says is its default, wherever that stands. Null where the remote does not say which
    /// that is, for then nothing tells that it is not written.
    /// </summary>
    /// <param name="publisher">Lists the remote's branches.</param>
    /// <param name="directory">The submodule's checkout.</param>
    /// <param name="remote">The remote.</param>
    /// <param name="run">The run.</param>
    /// <param name="commits">Every commit the run made there.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public static async Task<(string Branch, string Default, string? DefaultAt)?> OnRemoteAsync(IGitPublisher publisher, string directory, string remote, string run, IReadOnlySet<string> commits, CancellationToken cancellationToken)
    {
        var (there, main) = await publisher.HeadsAsync(directory, remote, cancellationToken).ConfigureAwait(false);

        // As many names as branches there are, and one more, hold a free one.
        return main is null ? null
            : (Names(run).Take(there.Count + 1).FirstOrDefault(name => name != main && there.TryGetValue(name, out var stands) && commits.Contains(stands)) ?? Free(run, [.. there.Keys, main]), main, there.GetValueOrDefault(main));
    }

    /// <summary>
    /// Whether the remote's default branch holds <paramref name="commit"/> already, as after its pull request was merged with its commits: it then needs neither a branch
    /// there nor a pull request, which the forge refuses where it would hold no commit.
    /// </summary>
    /// <param name="git">Fetches the default branch where the checkout lacks its commit, and compares.</param>
    /// <param name="directory">The submodule's checkout.</param>
    /// <param name="remote">The remote.</param>
    /// <param name="commit">The newest commit the run made there.</param>
    /// <param name="main">The remote's default branch.</param>
    /// <param name="at">The commit that names; null where the remote has no such branch yet.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public static async Task<bool> MergedAsync(IGitClient git, string directory, string remote, string commit, string main, string? at, CancellationToken cancellationToken)
    {
        if (at is null)
        {
            return false;
        }

        if (await git.ResolveCommitAsync(directory, at, cancellationToken).ConfigureAwait(false) is null)
        {
            // One that cannot be fetched says nothing: the push then says what is wrong with the remote.
            _ = await git.RunRemoteAsync(directory, ["fetch", "--quiet", "--no-tags", "--no-recurse-submodules", remote, $"refs/heads/{main}"], values: null, standardInput: null, cancellationToken).ConfigureAwait(false);

            if (await git.ResolveCommitAsync(directory, at, cancellationToken).ConfigureAwait(false) is null)
            {
                return false;
            }
        }

        return await git.CountCommitsAsync(directory, [commit, $"^{at}"], cancellationToken).ConfigureAwait(false) == 0;
    }

    /// <summary>Why nothing goes to a submodule's <paramref name="remote"/>, ending a sentence, where it does not say which branch is its default (<see cref="OnRemoteAsync"/>).</summary>
    public static string NoDefault(string remote)
        => $"its remote '{remote}' does not say which branch is its default, which no run writes: name one there";

    /// <summary>The command that has the main repository's branch follow a submodule whose pull request was merged as another commit than the one it records.</summary>
    public const string FollowCommand = "follow-submodules";

    /// <summary>A submodule's checkout as the run publishes it: its remote its own, the one its branch tracks, else origin, else the only one - never one the flow names, which is the main repository's.</summary>
    public static Task<FlowCheckout> CheckoutAsync(IGitClient git, string directory, IHostPlatform platform, CancellationToken cancellationToken)
        => FlowCheckout.ReadAsync(git, directory, (string?)null, platform, cancellationToken);

    /// <summary>
    /// A submodule as a person is shown it: the repository what is committed there goes to, by the address its remote is pushed to - on a forge as <c>host/owner/name</c>, else the
    /// address with no sign-in in it, none where no remote is the one it goes to - and where ssh takes the push, where that is another server than the address names or cannot be told.
    /// </summary>
    /// <param name="path">The submodule, by its path from the main checkout.</param>
    /// <param name="git">Reads the remote.</param>
    /// <param name="directory">The submodule's checkout.</param>
    /// <param name="checkout">The same, as it was read (<see cref="CheckoutAsync"/>).</param>
    /// <param name="platform">The system git runs on.</param>
    /// <param name="sshHosts">Says where ssh takes a push.</param>
    /// <param name="cancellationToken">Stops git and ssh.</param>
    public static async Task<FlowSubmodule> ReadAsync(string path, IGitClient git, string directory, FlowCheckout checkout, IHostPlatform platform, SshHostNames sshHosts, CancellationToken cancellationToken)
    {
        if (checkout.Remote is not { } remote)
        {
            return new(path, null);
        }

        var address = (await git.PushUrlsAsync(directory, remote, cancellationToken).ConfigureAwait(false))[0];

        return new(path, Said(address, platform), await sshHosts.LeadsAsync(address, directory, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>An address as a person reads it: on a forge as <c>host/owner/name</c>, with a port of ssh's it names that is not ssh's own, for another server may answer there; else with no sign-in in it.</summary>
    private static string Said(string address, IHostPlatform platform)
    {
        if (GitRemotes.ForgeAddress(address, platform) is not { } forge)
        {
            return WithNoSignIn(address);
        }

        return (forge.SshPort is { } port && !SshHostNames.SshOnlyHosts.ContainsKey(forge.Host) ? forge with { Host = $"{forge.Host}:{port}" } : forge).Repository;
    }

    /// <summary>
    /// Why what is pushed to a submodule's remote would reach another repository than the one a person is shown, as a clause: it is pushed to more than one address, or
    /// fetched from another repository, whose branches would be read and whose pull request asked for. Null where it is one repository, by whichever transport.
    /// </summary>
    /// <param name="git">Reads the remote.</param>
    /// <param name="directory">The submodule's checkout.</param>
    /// <param name="checkout">The same, as it was read (<see cref="CheckoutAsync"/>).</param>
    /// <param name="platform">The system git runs on.</param>
    /// <param name="sshHosts">Says which host an address over ssh reaches.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public static async Task<string?> NotOneRepositoryAsync(IGitClient git, string directory, FlowCheckout checkout, IHostPlatform platform, SshHostNames sshHosts, CancellationToken cancellationToken)
    {
        if (checkout.Remote is not { } remote)
        {
            return null;
        }

        var to = await git.PushUrlsAsync(directory, remote, cancellationToken).ConfigureAwait(false);
        var from = await git.UrlAsync(directory, remote, cancellationToken).ConfigureAwait(false);
        var named = Output.ReportText.Printable(remote);

        if (to.Count > 1)
        {
            return $"its remote '{named}' is pushed to {to.Count} addresses at once, and a run writes in one repository alone: leave one of those git remote get-url --push --all {named} lists";
        }

        return await SameAsync(from, to[0]).ConfigureAwait(false) ? null
            : $"its remote '{named}' is fetched from {Output.ReportText.Printable(Said(from, platform))} and pushed to {Output.ReportText.Printable(Said(to[0], platform))}: give it one repository for both";

        async Task<bool> SameAsync(string one, string other)
        {
            if (GitRemotes.ForgeAddress(one, platform) is not { } a || GitRemotes.ForgeAddress(other, platform) is not { } b)
            {
                return WithNoSignIn(one) == WithNoSignIn(other);
            }

            if (!string.Equals($"{a.Owner}/{a.Name}", $"{b.Owner}/{b.Name}", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!a.OverSsh && !b.OverSsh)
            {
                return string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase);
            }

            // One name is one forge, which may serve ssh from a server of another name; where ssh takes it is shown to the person (ReadAsync). ssh is asked of an alias alone.
            return string.Equals(Named(a), Named(b), StringComparison.OrdinalIgnoreCase)
                || string.Equals(await HostAsync(a).ConfigureAwait(false), await HostAsync(b).ConfigureAwait(false), StringComparison.OrdinalIgnoreCase);
        }

        async Task<string> HostAsync(GitForgeAddress address)
            => address.OverSsh ? await sshHosts.HostNameAsync(address.Host, directory, cancellationToken).ConfigureAwait(false) ?? address.Host : Named(address);

        // The web address's port is none of the ssh one's.
        static string Named(GitForgeAddress address)
            => !address.OverSsh && address.Host.LastIndexOf(':') is var port && port > address.Host.LastIndexOf(']') ? address.Host[..port] : address.Host;
    }

    /// <summary>Those of <paramref name="paths"/> that are not among what a person approved, each as it is read now (<see cref="ReadAsync"/>).</summary>
    /// <param name="approved">What was approved (<see cref="FlowStepRun.Approved"/>).</param>
    /// <param name="git">Reads each submodule's remote.</param>
    /// <param name="main">The main checkout.</param>
    /// <param name="paths">The submodules, by their paths from there.</param>
    /// <param name="platform">The system git runs on.</param>
    /// <param name="sshHosts">Says where ssh takes a push.</param>
    /// <param name="cancellationToken">Stops git and ssh.</param>
    public static async Task<IReadOnlyList<FlowSubmodule>> UnapprovedAsync(IReadOnlyList<FlowSubmodule> approved, IGitClient git, string main, IReadOnlyList<string> paths, IHostPlatform platform, SshHostNames sshHosts, CancellationToken cancellationToken)
    {
        var unapproved = new List<FlowSubmodule>();

        foreach (var path in paths)
        {
            var directory = Path.Combine(main, path);
            var checkout = await CheckoutAsync(git, directory, platform, cancellationToken).ConfigureAwait(false);
            var one = await ReadAsync(path, git, directory, checkout, platform, sshHosts, cancellationToken).ConfigureAwait(false);

            if (!approved.Any(shown => shown.Covers(one)))
            {
                unapproved.Add(one);
            }
        }

        return unapproved;
    }

    /// <summary>
    /// Why the run does nothing in the submodule at <paramref name="path"/>, ending a sentence: no person approved that it changes that one, or its remote, or the server ssh takes a push to, is another
    /// than the one approved, or it is more than one repository (<see cref="NotOneRepositoryAsync"/>). Null where one did. The last door of each step that commits, pushes or opens there, whatever brought the work so far.
    /// </summary>
    /// <param name="run">The step, with what was approved.</param>
    /// <param name="git">Reads the submodule's remote.</param>
    /// <param name="main">The main checkout.</param>
    /// <param name="path">The submodule, by its path from there.</param>
    /// <param name="platform">The system git runs on.</param>
    /// <param name="sshHosts">Says which host an address over ssh reaches.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public static async Task<string?> NotApprovedAsync(FlowStepRun run, IGitClient git, string main, string path, IHostPlatform platform, SshHostNames sshHosts, CancellationToken cancellationToken)
    {
        if (await UnapprovedAsync(run.Approved, git, main, [path], platform, sshHosts, cancellationToken).ConfigureAwait(false) is [var one])
        {
            return $"'{run.Spelling}' does nothing in submodule {one.Said}: "
                + (run.Approved.FirstOrDefault(approved => approved.Path == path) is { } other
                    ? $"a person approved that this run changes it as {(other.Repository is null ? "one of no remote" : other.To)}. {(other.Repository == one.Repository ? "Have ssh take its push there as it did then" : "Put that remote back")}, then resume"
                    : "no person approved that this run changes it");
        }

        var directory = Path.Combine(main, path);
        var checkout = await CheckoutAsync(git, directory, platform, cancellationToken).ConfigureAwait(false);

        return await NotOneRepositoryAsync(git, directory, checkout, platform, sshHosts, cancellationToken).ConfigureAwait(false) is { } many
            ? $"'{run.Spelling}' does nothing in submodule '{Output.ReportText.Printable(path)}': {many}, then resume"
            : null;
    }

    /// <summary>An address as it may be shown: what stands before its host's <c>@</c>, a name or a token, left out.</summary>
    private static string WithNoSignIn(string address)
        => address.IndexOf("://", StringComparison.Ordinal) is var scheme and >= 0
            && address.IndexOf('/', scheme + 3) is var path
            && address.LastIndexOf('@', (path < 0 ? address.Length : path) - 1) is var at && at > scheme
                ? $"{address[..(scheme + 3)]}{address[(at + 1)..]}"
                : address;
}
