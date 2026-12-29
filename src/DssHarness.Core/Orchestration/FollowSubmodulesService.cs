using DssHarness.Core.Application;
using DssHarness.Core.Ci;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// Has the branch checked out follow its submodules' merged pull requests: each submodule that records a commit whose pull request was merged as another one - a
/// squash, a rebase - records that one from then on, in one commit of its own, pushed. A submodule whose pull request is still open is looked into in turn, and its
/// branch follows what it holds. Never the branch a remote names its default, and never forced.
/// </summary>
public interface IFollowSubmodulesService : IUseCase
{
    /// <summary>Follows the merged pull requests of the submodules of the checkout at <paramref name="directory"/>.</summary>
    /// <param name="directory">A directory of the checkout.</param>
    /// <param name="cancellationToken">Stops git and the forge's tool.</param>
    /// <exception cref="HarnessException">git or the forge's tool could not do what was asked; what was done before stands, and asked again goes on.</exception>
    Task<CommandOutcome> FollowAsync(string directory, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IFollowSubmodulesService"/>
/// <param name="contextLoader">Finds the checkout and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="git">Reads the repositories, fetches a merged commit and checks it out.</param>
/// <param name="publisher">Asks the forge, commits and pushes.</param>
/// <param name="fileSystem">Writes the commit's message, and finds what names a submodule.</param>
/// <param name="sshHosts">Says which host an address over ssh reaches.</param>
/// <param name="output">Says what could not be cleaned up.</param>
public sealed class FollowSubmodulesService(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IGitClient git,
    IGitPublisher publisher,
    IFileSystem fileSystem,
    SshHostNames sshHosts,
    IHarnessOutput output) : IFollowSubmodulesService
{
    /// <summary>The command's name.</summary>
    public const string CommandName = SubmoduleBranches.FollowCommand;

    /// <inheritdoc/>
    public async Task<CommandOutcome> FollowAsync(string directory, CancellationToken cancellationToken = default)
    {
        var context = await contextLoader.LoadAsync(directory, cancellationToken).ConfigureAwait(false);
        var root = context.Layout.RepositoryRoot;

        // What a run folds and commits here waits, as this waits for it.
        using var tree = await MainTreeWriteLock.TakeAsync(root, cancellationToken).ConfigureAwait(false);
        using var scratch = new ScratchDirectory(fileSystem, "follow", warning => output.Warn(CommandName, warning));
        fileSystem.CreateDirectory(scratch.Path);

        var said = new List<string>();
        var followed = await FollowAsync(new(root, string.Empty, null), context.Config.Commit.SignOff, scratch.Path, said, cancellationToken).ConfigureAwait(false);

        return CommandOutcome.Ok(followed is null
            ? said.Any(line => line.StartsWith(Pushed, StringComparison.Ordinal)) ? "this branch is as it was, and a commit made before is pushed" : "nothing to follow: this branch is as it was"
            : $"this branch records each merged commit, in {ReportText.Commit(followed)}", said);
    }

    /// <summary>One repository followed in: its checkout, how a line names what is in it, and the branch its pull request comes from, where that is known of the forge.</summary>
    private sealed record Place(string Directory, string Prefix, string? Branch);

    /// <summary>Follows in one repository, the innermost first; the commit made there, or null where nothing in it moved.</summary>
    private async Task<string?> FollowAsync(Place place, bool signOff, string scratch, List<string> said, CancellationToken cancellationToken)
    {
        var submodules = new AgentSubmodules(git, fileSystem);

        if (!submodules.NamesAny(place.Directory) || await git.ResolveCommitAsync(place.Directory, "HEAD", cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return null;
        }

        var moved = new List<string>();

        foreach (var submodule in (await submodules.RecordedAsync(place.Directory, head, cancellationToken).ConfigureAwait(false)).Where(one => one.In.Length == 0))
        {
            var name = place.Prefix + submodule.Path;

            if (submodule.Missing is { } missing)
            {
                said.Add($"submodule '{name}' was not looked at: {missing}");
                continue;
            }

            if (await SubmoduleAsync(place, submodule.Path, name, submodule.Commit, signOff, scratch, said, cancellationToken).ConfigureAwait(false))
            {
                moved.Add(submodule.Path);
            }
        }

        return moved.Count == 0
            ? await OwedAsync(place, head, said, cancellationToken).ConfigureAwait(false)
            : await RecordAsync(place, head, moved, signOff, scratch, said, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Pushes the commit this command made here before and could not push, or was ended before it did; null where there is none. It is the branch's newest, and the remote
    /// has the branch behind it: a branch the remote has no more, as after its pull request was merged, is not made anew.
    /// </summary>
    private async Task<string?> OwedAsync(Place place, string head, List<string> said, CancellationToken cancellationToken)
    {
        var subject = await git.RunAsync(place.Directory, ["log", "-1", "--format=%s", head], cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!subject.Succeeded || !subject.StandardOutput.StartsWith(Recorded, StringComparison.Ordinal))
        {
            return null;
        }

        var checkout = await SubmoduleBranches.CheckoutAsync(git, place.Directory, platform, cancellationToken).ConfigureAwait(false);

        if ((place.Branch ?? checkout.Branch) is not { } branch || checkout.Remote is not { } remote)
        {
            return null;
        }

        var there = await publisher.HeadsAsync(place.Directory, remote, cancellationToken).ConfigureAwait(false);

        if (there.Default is null || there.Default == branch || there.Branches.GetValueOrDefault(branch) is not { } stands || stands == head
            || await git.ResolveCommitAsync(place.Directory, stands, cancellationToken).ConfigureAwait(false) is null
            || !await HoldsAsync(place.Directory, head, stands, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        await PushedAsync(place, head, remote, branch, said, cancellationToken).ConfigureAwait(false);
        return head;
    }

    /// <summary>
    /// Whether <paramref name="head"/> stands on <paramref name="recorded"/> by commits of this command alone: made by an earlier call that ended before what holds the
    /// submodule recorded them, as where their push was refused.
    /// </summary>
    private async Task<bool> OwnAsync(string directory, string recorded, string head, CancellationToken cancellationToken)
    {
        if (!await HoldsAsync(directory, head, recorded, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var made = await git.RunAsync(directory, ["log", "--format=%s", $"{recorded}..{head}"], cancellationToken: cancellationToken).ConfigureAwait(false);

        return made.Succeeded && made.OutputLines.Where(line => line.Length > 0).All(line => line.StartsWith(Recorded, StringComparison.Ordinal));
    }

    /// <summary>How the message of a commit this command makes begins.</summary>
    private const string Recorded = "Record the merged commit of ";

    /// <summary>How the line of a push begins.</summary>
    private const string Pushed = "pushed ";

    /// <summary>Whether the submodule at <paramref name="path"/> stands at another commit now than the one recorded, which is to be recorded: its pull request's merged one, or one made in it for what it holds itself.</summary>
    private async Task<bool> SubmoduleAsync(Place around, string path, string name, string recorded, bool signOff, string scratch, List<string> said, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(around.Directory, path);
        var checkout = await SubmoduleBranches.CheckoutAsync(git, directory, platform, cancellationToken).ConfigureAwait(false);

        if (checkout is not { Remote: { } remote, Forge: { } forge })
        {
            said.Add($"submodule '{name}' was not looked at: its remote has no pull requests");
            return false;
        }

        // On the remote's default branch already, nothing of it waits to be merged: most are, and the forge is asked of none.
        var main = (await publisher.HeadsAsync(directory, remote, cancellationToken).ConfigureAwait(false)).Default;
        await FetchAsync(directory, remote, main is not null ? $"+refs/heads/{main}:refs/remotes/{remote}/{main}" : "HEAD", cancellationToken).ConfigureAwait(false);

        if (main is { } known && await HoldsAsync(directory, $"refs/remotes/{remote}/{known}", recorded, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var address = forge.OverSsh && await sshHosts.HostNameAsync(forge.Host, directory, cancellationToken).ConfigureAwait(false) is { } dialed ? forge with { Host = dialed } : forge;

        if (await publisher.PullRequestOfAsync(scratch, address.Repository, recorded, cancellationToken).ConfigureAwait(false) is not { } request)
        {
            said.Add($"submodule '{name}' stays at {ReportText.Commit(recorded)}: {address.Repository} has no pull request that holds it, or its forge does not find it yet");
            return false;
        }

        if (request.Merged is not { } merged)
        {
            said.Add($"submodule '{name}' stays at {ReportText.Commit(recorded)}: {request.Url} {(request.Open ? "is not merged yet" : "was closed and not merged")}");

            // What it holds itself may be merged: its branch follows that, and this one then records its branch.
            if (!request.Open || checkout.Head is not { } stands || (stands != recorded && !await OwnAsync(directory, recorded, stands, cancellationToken).ConfigureAwait(false)))
            {
                return false;
            }

            _ = await FollowAsync(new(directory, name + "/", request.Branch), signOff, scratch, said, cancellationToken).ConfigureAwait(false);

            return await git.ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false) != recorded;
        }

        await FetchAsync(directory, remote, merged, cancellationToken).ConfigureAwait(false);

        if (await HoldsAsync(directory, merged, recorded, cancellationToken).ConfigureAwait(false))
        {
            said.Add($"submodule '{name}' stays at {ReportText.Commit(recorded)}, which {request.Url} was merged with");
            return false;
        }

        if (checkout.Head != merged)
        {
            if (checkout.Head != recorded || checkout.Dirty.Count > 0)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"submodule '{name}' is to stand at {ReportText.Commit(merged)}, which {request.Url} was merged as, and it "
                        + (checkout.Dirty.Count > 0 ? $"has changes of its own: {Names.Line(checkout.Dirty, "git status")}" : $"stands at {(checkout.Head is { } stands ? ReportText.Commit(stands) : "no commit")}, not at {ReportText.Commit(recorded)}, which is recorded")
                        + ". Commit or put them away, then run this again: nothing of it was moved.");
            }

            var moved = await git.RunAsync(directory, ["checkout", "--quiet", "--detach", merged], cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!moved.Succeeded)
            {
                throw new HarnessException(HarnessExit.CommandFailed, $"git did not check {merged} out in submodule '{name}': {moved.FailureSentence}");
            }
        }

        said.Add($"submodule '{name}' moves from {ReportText.Commit(recorded)} to {ReportText.Commit(merged)}, which {request.Url} was merged as");
        return true;
    }

    /// <summary>Commits that <paramref name="moved"/> stand where they do, on the branch the repository's pull request comes from, and pushes it.</summary>
    private async Task<string> RecordAsync(Place place, string head, IReadOnlyList<string> moved, bool signOff, string scratch, List<string> said, CancellationToken cancellationToken)
    {
        var checkout = await SubmoduleBranches.CheckoutAsync(git, place.Directory, platform, cancellationToken).ConfigureAwait(false);
        var where = Where(place);
        // Asked of the remote, for a checkout knows its default only as its clone found it, or not at all.
        var main = checkout.Remote is { } to ? (await publisher.HeadsAsync(place.Directory, to, cancellationToken).ConfigureAwait(false)).Default : null;
        var refusal = (place.Branch ?? checkout.Branch) is not { } branch ? $"{where} has its HEAD detached: check out the branch its pull request comes from"
            : checkout.Remote is null ? $"{where} has no remote its branch goes to"
            : main is null ? $"the remote '{checkout.Remote}' of {where} does not say which branch is its default, which this command never writes: name one there"
            : branch == main ? $"{where} is on '{branch}', its remote's default branch, which this command never writes: check out the branch its pull request comes from"
            : checkout.Staged.Count > 0 ? $"the index of {where} holds {Names.Line(checkout.Staged, "git status")}: commit or unstage it"
            : null;

        if (refusal is not null)
        {
            throw new HarnessException(HarnessExit.Refused, $"{refusal}, then run this again. The submodules it is to record stand where they were merged, and nothing was committed.");
        }

        var (on, remote) = ((place.Branch ?? checkout.Branch)!, checkout.Remote!);
        var file = Path.Combine(scratch, "message.txt");
        fileSystem.WriteAllTextAtomic(file, $"{Recorded}{ReportText.Listed(moved, "and")}\n", cancellationToken);
        var commits = new MainTreeCommits(git, publisher);
        var made = await commits.MadeAsync(place.Directory, moved, [], file, signOff, limit: null, isolation: null, cancellationToken).ConfigureAwait(false);

        if (made.Refused is { } refused)
        {
            throw refused;
        }

        var sha = made.Sha!;

        if (await commits.StrayAsync(place.Directory, head, sha, moved, "git status", cancellationToken).ConfigureAwait(false) is { } stray)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"{ReportText.Commit(sha)} was made in {where}, and it is not what was to be recorded alone: {stray.Said}. It was not pushed: keep it, or undo it with {stray.Undo}.");
        }

        await PushedAsync(place, sha, remote, on, said, cancellationToken).ConfigureAwait(false);
        return sha;
    }

    private static string Where(Place place) => place.Prefix.Length == 0 ? "this checkout" : $"submodule '{place.Prefix.TrimEnd('/')}'";

    /// <summary>Pushes <paramref name="sha"/> to the branch <paramref name="on"/>, and says it; a push that fails names the one to make.</summary>
    private async Task PushedAsync(Place place, string sha, string remote, string on, List<string> said, CancellationToken cancellationToken)
    {
        var where = Where(place);

        try
        {
            await publisher.PushAsync(place.Directory, remote, sha, on, limit: null, isolation: null, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException unpushed) when (KnownCauses.Answerable(unpushed))
        {
            throw new HarnessException(unpushed.ExitCode, $"{ReportText.Commit(sha)} was made in {where} and not pushed: {ReportText.Clause(unpushed.Message)}. Push it with git push {remote} {sha}:refs/heads/{on}.", unpushed);
        }

        said.Add($"{Pushed}{ReportText.Commit(sha)} to {remote}'s '{on}' in {where}");
    }

    /// <summary>Whether <paramref name="tip"/> is <paramref name="commit"/> or stands on it.</summary>
    private async Task<bool> HoldsAsync(string directory, string tip, string commit, CancellationToken cancellationToken)
        => await git.CountCommitsAsync(directory, [commit, $"^{tip}"], cancellationToken).ConfigureAwait(false) == 0;

    private async Task FetchAsync(string directory, string remote, string what, CancellationToken cancellationToken)
    {
        var fetched = await git.RunRemoteAsync(directory, ["fetch", "--quiet", "--no-tags", "--no-recurse-submodules", remote, what], values: null, standardInput: null, cancellationToken).ConfigureAwait(false);

        if (!fetched.Succeeded)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"git could not fetch {what} from {remote} in '{directory}': {fetched.FailureSentence}");
        }
    }
}
