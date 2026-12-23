using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>Where a change began, measured against a reference (<see cref="GitChangeBase.ChangeBeganAtAsync"/>).</summary>
/// <param name="Reference">The commit the reference names.</param>
/// <param name="Commit">The commit the change's history left the reference's at: the reference's own where it is an ancestor.</param>
/// <param name="Merging">The commits an unfinished merge brings in, by which the change was measured too; none where there is none.</param>
public sealed record GitChangeBegan(string Reference, string Commit, IReadOnlyList<string> Merging);

/// <summary>
/// The point a checkout's change began from: the branch it is measured against, and the commit where its history left
/// that branch's. The one owner of both, for every command that measures what a checkout changed.
/// </summary>
public static class GitChangeBase
{
    /// <summary>
    /// The branch a pull request would be opened against: what the remote says is its default, where
    /// that names a commit here, and failing that the conventional names, each tried until one resolves.
    /// Guessing one that does not exist would compare against nothing and pass;
    /// and a remote's HEAD still naming a branch since renamed, as after master became main, names none.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="root">The checkout's root.</param>
    /// <param name="otherwise">What could be given instead, completing "Fetch the remote, or ...".</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">No default branch is here (<see cref="HarnessExit.Refused"/>), or git could not answer.</exception>
    public static async Task<string> RequireDefaultBranchAsync(this IGitClient gitClient, string root, string otherwise, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(otherwise);

        const string Remote = GitRemotes.ConventionalRemote;
        var remote = await gitClient.DefaultBranchAsync(root, Remote, cancellationToken).ConfigureAwait(false);

        if (remote.Reference is { } found)
        {
            return found;
        }

        // A repository with no remote, or one never fetched, is compared with its own default branch.
        foreach (var local in GitRemotes.ConventionalBranches)
        {
            if (await gitClient.ResolveCommitAsync(root, local, cancellationToken).ConfigureAwait(false) is not null)
            {
                return local;
            }
        }

        var dangling = remote.Named is not null;
        IReadOnlyList<string> tried = [.. GitRemotes.ConventionalBranches.Select(branch => $"{Remote}/{branch}"), .. GitRemotes.ConventionalBranches];

        throw new HarnessException(
            HarnessExit.Refused,
            $"No default branch was found to compare with (tried the remote's own HEAD"
            + (dangling ? $", which names {remote.Named}, a branch not here" : string.Empty)
            + $", then {string.Join(", ", tried)}). Fetch the remote"
            + (dangling ? $", or run git remote set-head {Remote} --auto" : string.Empty)
            + $", or {otherwise}.");
    }

    /// <summary>
    /// The commit the checkout's change began from, measured against <paramref name="reference"/>: where the history of
    /// HEAD - with what an unfinished merge brings in, which the working tree already holds - left the reference's. That is
    /// the reference itself where it is an ancestor of HEAD; compared with directly, a reference that has moved on since
    /// would count its own later changes, reversed, as the checkout's.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="root">The checkout's root.</param>
    /// <param name="reference">The commit or branch measured against, as it was given: a refusal names it so.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">
    /// HEAD names no commit (<see cref="HarnessExit.Refused"/>); the reference names none, or shares no history with HEAD
    /// (<see cref="HarnessExit.CommandFailed"/>); or git could not answer.
    /// </exception>
    public static async Task<GitChangeBegan> ChangeBeganAtAsync(this IGitClient gitClient, string root, string reference, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);

        await gitClient
            .RequireHeadAsync(root, "there is no point this change began from to compare against", cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (await gitClient.ResolveCommitAsync(root, reference, cancellationToken).ConfigureAwait(false) is not { } named)
        {
            // A shallow clone holds no commit before where its history was cut, so HEAD~1 there names none.
            throw new HarnessException(
                HarnessExit.CommandFailed,
                await gitClient.IsShallowAsync(root, cancellationToken).ConfigureAwait(false) == true
                    ? $"'{reference}' names no commit this clone holds, so there is nothing to compare against: its history is "
                      + "shallow, and the commit may lie beyond it. Fetch the rest of it (git fetch --unshallow), or fetch "
                      + "the base, and run again."
                    : $"'{reference}' does not name a commit, so there is nothing to compare against.");
        }

        var (commit, merging) = await gitClient.PartedFromAsync(
            root,
            reference,
            unfinished => $"'{reference}' shares no history with HEAD{(unfinished ? " or the commits its unfinished merge brings in" : string.Empty)}, "
                + "so there is no point this change began from to compare against. Where it should share some, git fsck "
                + "reports a commit between them that git cannot read.",
            cancellationToken).ConfigureAwait(false);

        return new GitChangeBegan(named, commit, merging);
    }

    /// <summary>
    /// Where the history of HEAD, merged with each commit an unfinished merge brings in, left <paramref name="reference"/>'s:
    /// during such a merge the working tree holds what it brings, so the change is measured as the commit finishing it would
    /// be. Asked by the names given rather than the commits they resolve to, so a refusal names them as they were written.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="root">The checkout's root.</param>
    /// <param name="reference">The commit or branch measured against, which names a commit.</param>
    /// <param name="unrelated">The refusal where they share no history, given whether a merge is unfinished.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <returns>That commit, and the commits an unfinished merge brings in.</returns>
    /// <exception cref="HarnessException">They share no history (<see cref="HarnessExit.CommandFailed"/>), or git could not answer.</exception>
    public static async Task<(string Commit, IReadOnlyList<string> Merging)> PartedFromAsync(this IGitClient gitClient, string root, string reference, Func<bool, string> unrelated, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gitClient);
        ArgumentNullException.ThrowIfNull(unrelated);

        var merging = await gitClient.ListMergeHeadsAsync(root, cancellationToken).ConfigureAwait(false);

        var commit = await gitClient.MergeBaseAsync(root, reference, ["HEAD", .. merging], cancellationToken).ConfigureAwait(false)
            ?? throw new HarnessException(HarnessExit.CommandFailed, unrelated(merging.Count > 0));

        return (commit, merging);
    }
}
