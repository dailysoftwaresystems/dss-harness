using System.Collections.Concurrent;

namespace DssHarness.Tests;

/// <summary>
/// The repository most tests begin from, made once in a test process and copied for each: a repository of one commit is
/// three programs started, and one init has run in is some fifteen, for each of thousands of tests - minutes of every
/// runner's suite, and most on macOS, where starting a program from this process costs tens of milliseconds.
/// </summary>
/// <remarks>
/// Each copy is a repository of its own, sharing nothing with the one made or with another. git holds in its index what
/// the system said of each file as it stood, which no copy keeps, so a copy's index is told of its own files before the
/// copy is given (<see cref="CopyAsync"/>): git then asks nothing of it that it would not of one made in place.
/// </remarks>
internal static class RepositoryMadeOnce
{
    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Made = new(StringComparer.Ordinal);

    /// <summary>
    /// Makes <paramref name="path"/> a copy of the repository named <paramref name="name"/>, which the first asking of that
    /// name makes. False where <paramref name="path"/> already holds something, which no copy may be laid over: nothing was
    /// done.
    /// </summary>
    /// <param name="harness">Starts git.</param>
    /// <param name="path">The directory, there or not.</param>
    /// <param name="name">The repository's name, one for each way of making one: every asker of a name gives the same <paramref name="make"/>.</param>
    /// <param name="make">
    /// Makes the repository at the path it is given, by a harness of its own. What it makes is copied elsewhere, so it is to
    /// hold no path of its own: no linked worktree and no other repository's objects.
    /// </param>
    /// <param name="cancellationToken">Stops git; the making, which others wait on too, is not stopped by it.</param>
    public static async Task<bool> CopyAsync(HarnessFactory harness, string path, string name, Func<HarnessFactory, string, Task> make, CancellationToken cancellationToken)
    {
        if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
        {
            return false;
        }

        var made = await Made.GetOrAdd(name, name => new(() => MadeAsync(name, make))).Value;
        Copy(made, path);
        await harness.RunGitAsync(path, ["update-index", "-q", "--refresh"], cancellationToken);
        return true;
    }

    private static async Task<string> MadeAsync(string name, Func<HarnessFactory, string, Task> make)
    {
        var path = Directory.CreateDirectory(Path.Combine(TestHost.UserStateDirectory, "repositories", name)).FullName;
        await make(new HarnessFactory(), path);

        // git's samples of its hooks, which it runs none of: fourteen files a copy would carry for nothing.
        foreach (var sample in Directory.GetFiles(Path.Combine(path, ".git", "hooks"), "*.sample"))
        {
            File.Delete(sample);
        }

        // Said at once rather than by a test that reads another's tree: each is a path into the one made.
        Assert.False(Directory.Exists(Path.Combine(path, ".git", "worktrees")), $"The repository '{name}' holds a linked worktree, whose place no copy has.");
        Assert.False(File.Exists(Path.Combine(path, ".git", "objects", "info", "alternates")), $"The repository '{name}' borrows its objects, from a place no copy may read.");

        return path;
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);

        foreach (var directory in Directory.GetDirectories(from))
        {
            Copy(directory, Path.Combine(to, Path.GetFileName(directory)));
        }

        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
    }
}
