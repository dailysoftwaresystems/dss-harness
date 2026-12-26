namespace DssHarness.Core.Git;

/// <summary>
/// The files of a work tree as a person editing it calls them: those git tracks and those it would add, its ignore rules
/// applied. The one spelling of that listing, which a citation check of the current tree, init's reading of the
/// repository's runner actions and workflows, and an agent's file tools all ask for.
/// </summary>
public static class GitTreeFiles
{
    /// <summary>
    /// The files git tracks and would add under <paramref name="directory"/> - untracked ones its ignore rules leave in, or
    /// every untracked one where <paramref name="ignoredToo"/> - relative to it, as git lists them; those under
    /// <paramref name="under"/> alone, where it is given. A repository of its own in it that git does not look into is listed
    /// as itself, a separator after it.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="directory">The directory git lists, inside a work tree.</param>
    /// <param name="under">A path below the directory the listing is held to; null for the whole directory.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="nested">The repository in its work tree whose files are listed instead, by its own root and its own rules.</param>
    /// <param name="ignoredToo">Whether those its ignore rules leave out are listed too, as a program that reads the tree finds them.</param>
    /// <exception cref="Results.HarnessException">git could not list them.</exception>
    public static Task<IReadOnlyList<GitName>> ListTreeFilesAsync(
        this IGitClient gitClient,
        string directory,
        string? under = null,
        CancellationToken cancellationToken = default,
        NestedRepository? nested = null,
        bool ignoredToo = false)
    {
        ArgumentNullException.ThrowIfNull(gitClient);

        IReadOnlyList<string> arguments = ["ls-files", "-z", "--cached", "--others", .. ignoredToo ? [] : Rules(nested)];

        return gitClient.ListNamesAsync(directory, under is null ? arguments : [.. arguments, "--", under], cancellationToken, nested);
    }

    /// <summary>
    /// The files under <paramref name="directory"/> that git's ignore rules leave out of
    /// <see cref="ListTreeFilesAsync"/>, relative to it: a person's own settings beside a project, such as
    /// <c>App.csproj.user</c>. None of a directory the rules leave out whole, where tools keep what they make or fetch.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="directory">The directory git lists, inside a work tree.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="nested">The repository in its work tree whose files are listed instead, by its own root and its own rules.</param>
    /// <exception cref="Results.HarnessException">git could not list them.</exception>
    public static async Task<IReadOnlyList<GitName>> ListIgnoredFilesAsync(
        this IGitClient gitClient,
        string directory,
        CancellationToken cancellationToken = default,
        NestedRepository? nested = null)
    {
        // A directory left out whole is listed as itself, and a separator after it says so.
        return [.. (await gitClient.ListIgnoredAsync(directory, cancellationToken, nested).ConfigureAwait(false)).Where(name => !name.Text.EndsWith('/'))];
    }

    /// <summary>
    /// What git's ignore rules leave out of <see cref="ListTreeFilesAsync"/>, relative to <paramref name="directory"/>: each
    /// file, and each directory they leave out whole as itself, with a separator after it.
    /// </summary>
    /// <param name="gitClient">Git.</param>
    /// <param name="directory">The directory git lists, inside a work tree.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <param name="nested">The repository in its work tree whose files are listed instead, by its own root and its own rules.</param>
    /// <exception cref="Results.HarnessException">git could not list them.</exception>
    public static Task<IReadOnlyList<GitName>> ListIgnoredAsync(
        this IGitClient gitClient,
        string directory,
        CancellationToken cancellationToken = default,
        NestedRepository? nested = null)
    {
        ArgumentNullException.ThrowIfNull(gitClient);

        return gitClient.ListNamesAsync(directory, ["ls-files", "-z", "--others", "--ignored", .. Rules(nested), "--directory"], cancellationToken, nested);
    }

    /// <summary>
    /// The ignore rules a listing is by: a tree's own, as git has them, and those of a repository in it by the files that say
    /// them (<see cref="NestedRepository.Excludes"/>), as git would take the tree's for that one's. git asks the last file
    /// first, and each after the <c>.gitignore</c> files.
    /// </summary>
    private static IEnumerable<string> Rules(NestedRepository? nested)
        => nested is null ? ["--exclude-standard"] : ["--exclude-per-directory=.gitignore", .. nested.Excludes.Select(file => "--exclude-from=" + file)];
}
