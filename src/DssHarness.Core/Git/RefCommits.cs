using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// What the refs of a repository name, asked of that repository: what a repository that borrows its objects may lose of its
/// own with nothing lost, as the other keeps it. git's own <c>--alternate-refs</c> finds them beside the objects, but not over
/// a mirror whose borrowed objects are mirrored too, as they are wherever a launch's work may write the repository they are
/// of: they stand there alone, and every commit would be counted as kept nowhere. It never finds one that is not there, so
/// what it counts as nothing is nothing, and only where it counts something are they asked here.
/// </summary>
internal static class RefCommits
{
    private static readonly string[] Asked = ["for-each-ref", "--format=%(objectname)"];

    /// <summary>What the refs of the repository of <paramref name="checkout"/> name, each once.</summary>
    /// <param name="git">Asks it.</param>
    /// <param name="checkout">A work tree of it.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not say.</exception>
    public static async Task<IReadOnlyList<string>> OfAsync(IGitClient git, string checkout, CancellationToken cancellationToken)
        => Named(await git.RunAsync(checkout, Asked, cancellationToken: cancellationToken).ConfigureAwait(false), checkout);

    /// <summary>What the refs of the repository at <paramref name="gitDirectory"/>, a submodule's of the main checkout, name, each once.</summary>
    /// <param name="git">Asks it.</param>
    /// <param name="gitDirectory">Its git directory.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not say.</exception>
    public static async Task<IReadOnlyList<string>> OfRepositoryAsync(IGitClient git, string gitDirectory, CancellationToken cancellationToken)
        => Named(await git.RunInRepositoryAsync(gitDirectory, Asked, cancellationToken).ConfigureAwait(false), gitDirectory);

    private static List<string> Named(GitCommandResult listed, string where)
        => listed.Succeeded
            ? [.. listed.OutputLines.Where(line => line.Length > 0).Distinct(StringComparer.Ordinal)]
            : throw GitFailure.Of($"git could not list the refs of '{where}', which keep commits of a repository that borrows its objects: {listed.FailureSentence}", met: listed);
}
