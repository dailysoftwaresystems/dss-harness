using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Repository;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The one rule of which submodules work changes: each that a path it may write lies in, or is. A pattern counts by what stands before its first
/// wildcard, so <c>**/*.md</c> names no submodule, and <c>libs/inner/src/**</c> names <c>libs/inner</c>: a repository of its own is changed only where
/// someone wrote its name.
/// </summary>
internal static class SubmoduleMends
{
    /// <summary>The innermost of <paramref name="submodules"/> each of <paramref name="writes"/> lies in or is, in order; none where no path names one.</summary>
    /// <param name="writes">The paths the work may write, from the tree's root, as a work item gives them.</param>
    /// <param name="submodules">The submodules of the tree, at any depth.</param>
    public static IReadOnlyList<string> Of(IEnumerable<string> writes, IReadOnlyCollection<string> submodules)
        => [.. writes
            .Select(entry => NamedBy(entry, submodules))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary><paramref name="mended"/> with each of <paramref name="submodules"/> around one of them, in order: a commit in the inner one is recorded by one in each around it.</summary>
    /// <param name="mended">The submodules work changes.</param>
    /// <param name="submodules">The submodules of the tree, at any depth.</param>
    public static IReadOnlyList<string> WithThoseAround(IReadOnlyList<string> mended, IReadOnlyCollection<string> submodules)
        => [.. submodules
            .Where(submodule => mended.Any(inner => inner == submodule || inner.StartsWith(submodule + "/", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// <paramref name="tree"/> with the directories of each submodule its commit records that the main checkout holds at that commit, so a list of paths names one there
    /// as it does any other; git is asked nothing where the main checkout names no submodule.
    /// </summary>
    /// <param name="tree">The directories of a commit of the main repository.</param>
    /// <param name="git">Lists each submodule's.</param>
    /// <param name="files">Tells whether the main checkout names a submodule.</param>
    /// <param name="main">The main checkout.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public static async Task<TreeDirectories> WithSubmodulesAsync(TreeDirectories tree, IGitClient git, IFileSystem files, string main, CancellationToken cancellationToken)
    {
        var submodules = new AgentSubmodules(git, files);

        if (tree is not { Commit: { } commit, Unread: null } || !submodules.NamesAny(main))
        {
            return tree;
        }

        var directories = new List<string>();

        foreach (var submodule in (await submodules.RecordedAsync(main, commit, cancellationToken).ConfigureAwait(false)).Where(one => one.Missing is null))
        {
            // Its own directory, which the commit holds as a submodule's entry, then those inside it.
            directories.Add(submodule.Path);
            directories.AddRange((await git.ListDirectoriesAtCommitAsync(Path.Combine(main, submodule.Path), submodule.Commit, cancellationToken).ConfigureAwait(false))
                .Where(name => name.IsUtf8).Select(name => $"{submodule.Path}/{name.Text}"));
        }

        return tree.With(directories);
    }

    /// <summary>Whether the repository lets a run change <paramref name="submodule"/>: any, where <c>submodules.mayChange</c> is left out, else those it names.</summary>
    public static bool May(SubmoduleSettings? settings, string submodule)
        => settings?.MayChange?.Any(named => string.Equals(PathPatterns.Normalize(named).TrimEnd('/'), submodule, StringComparison.Ordinal)) ?? true;

    /// <summary>The submodule <paramref name="entry"/> lies in or is, the innermost; null where it names none.</summary>
    private static string? NamedBy(string entry, IReadOnlyCollection<string> submodules)
    {
        var named = GlobPattern.Begins(PathPatterns.Normalize(entry));

        return submodules
            .Where(submodule => string.Equals(named, submodule, StringComparison.Ordinal) || named.StartsWith(submodule + "/", StringComparison.Ordinal))
            .MaxBy(submodule => submodule.Length);
    }
}
