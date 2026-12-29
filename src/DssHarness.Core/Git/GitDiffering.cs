using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// What a work tree holds otherwise than a commit: the one owner of those reads, which the codebase graph's view of
/// a tree and the copy a red test is run again in both ask.
/// </summary>
public static class GitDiffering
{
    /// <summary>
    /// Every name the work tree at <paramref name="tree"/> holds otherwise than <paramref name="commit"/>: each tracked path
    /// whose working state differs from it, its deletion among them (<see cref="IGitClient.ListNamesChangedSinceAsync"/>), one the index marks as git's not to look at
    /// as any other (<see cref="IGitClient.ListMarkedNamesChangedAsync"/>),
    /// and each untracked file git does not ignore (<see cref="IGitClient.ListWorkingFilesAsync(string, CancellationToken)"/>) - every name as git holds
    /// it, one that is not UTF-8 among them, each once, in ordinal order. Nothing is written.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="tree">The work tree's root.</param>
    /// <param name="commit">The commit it is compared with.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    /// <exception cref="HarnessException">git could not compare the work tree with the commit, or list its files.</exception>
    public static async Task<IReadOnlyList<GitName>> NamesAsync(IGitClient git, string tree, string commit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        var changed = await git.ListNamesChangedSinceAsync(tree, commit, cancellationToken).ConfigureAwait(false);
        var marked = await git.ListMarkedNamesChangedAsync(tree, cancellationToken).ConfigureAwait(false);
        var untracked = (await git.ListWorkingFilesAsync(tree, cancellationToken).ConfigureAwait(false)).Where(file => file.Untracked).Select(file => file.Name);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        return [.. changed.Concat(marked).Concat(untracked).Where(name => seen.Add(name.Quoted)).OrderBy(name => name.Quoted, StringComparer.Ordinal)];
    }
}
