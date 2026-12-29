using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Git;

/// <summary>
/// Where a repository's own records say its linked worktrees are, read by the tool itself where no git is asked for them: what
/// each <c>worktrees/&lt;name&gt;/gitdir</c> names, a worktree's <c>.git</c> file. The records may be the work's, so what is read
/// here is a place to weigh, never one a git or a program is led to.
/// </summary>
/// <param name="Records">Each record that names a place, whether or not a worktree still stands there: git keeps the record of one deleted by hand.</param>
/// <param name="Fault">Why a record is none git makes, naming it; null where each is one.</param>
internal sealed record LinkedWorktrees(IReadOnlyList<LinkedWorktreeRecord> Records, string? Fault)
{
    /// <summary>The records in <paramref name="worktrees"/>, a common git directory's <c>worktrees/</c>; none where it is not there.</summary>
    /// <param name="fileSystem">Reads them, through no link.</param>
    /// <param name="worktrees">The directory, whole.</param>
    /// <param name="windows">Whether git names places as Windows does.</param>
    /// <exception cref="IOException">A record could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    public static LinkedWorktrees In(IFileSystem fileSystem, string worktrees, bool windows)
    {
        var records = new List<LinkedWorktreeRecord>();

        if (!fileSystem.IsDirectoryOrUnlooked(worktrees))
        {
            return new(records, null);
        }

        foreach (var record in fileSystem.EnumerateDirectories(worktrees))
        {
            var (read, fault) = At(fileSystem, record, windows);

            if (fault is not null)
            {
                return new(records, fault);
            }

            if (read is not null)
            {
                records.Add(read);
            }
        }

        return new(records, null);
    }

    /// <summary>The record in <paramref name="record"/>, a linked worktree's git directory; none where it says no place, and why it is none git makes where it is not one.</summary>
    /// <param name="fileSystem">Reads it, through no link.</param>
    /// <param name="record">The directory, whole.</param>
    /// <param name="windows">Whether git names places as Windows does.</param>
    /// <exception cref="IOException">It could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static (LinkedWorktreeRecord? Record, string? Fault) At(IFileSystem fileSystem, string record, bool windows)
    {
        var file = Path.Combine(record, "gitdir");

        switch (fileSystem.KindOf(file))
        {
            case PathKind.None:
                return (null, null);
            case not PathKind.File:
                return (null, $"'{file}', which says where a linked worktree is, is no file git made");
        }

        using var stream = UnfollowedFiles.OpenRead(fileSystem, record, file);
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: false);
        var spelled = reader.ReadToEnd().TrimEnd('\r', '\n');

        // git may keep it relative to the record (worktree.useRelativePaths).
        return PlatformPaths.TryMadeWhole(Path.Combine(record, spelled), windows, directory: false, out var whole, out var why)
            ? (new LinkedWorktreeRecord(record, spelled, whole), null)
            : (null, PlatformPaths.Untold($"'{file}' says where a linked worktree is", why, "its .git file, which says where its git directory is, could not be held from the work"));
    }

    /// <summary>
    /// The worktrees the records name, as a listing of git's spells them: each at its place, or, where the record spells it as
    /// this system names none - one another system made, by its own names - as that record spells it.
    /// </summary>
    /// <param name="windows">Whether git names places as Windows does.</param>
    public (IReadOnlyList<GitWorktree> Placed, IReadOnlyList<UnplacedWorktree> Unplaced) Listed(bool windows)
    {
        var placed = new List<GitWorktree>();
        var unplaced = new List<UnplacedWorktree>();

        foreach (var record in Records)
        {
            var spelled = record.Spelled.EndsWith("/" + GitFile.Name, StringComparison.Ordinal) ? record.Spelled[..^(GitFile.Name.Length + 1)] : record.Spelled;

            if (record.Spelled.StartsWith('.'))
            {
                placed.Add(Linked(Path.GetDirectoryName(record.GitFile) ?? record.GitFile, spelled));
            }
            else if (PlatformPaths.TryMadeWhole(spelled, windows, directory: true, out var whole, out var why))
            {
                placed.Add(Linked(whole, spelled));
            }
            else
            {
                unplaced.Add(new UnplacedWorktree(spelled, why));
            }
        }

        return (placed, unplaced);
    }

    private static GitWorktree Linked(string path, string spelled) => new(path, Commit: null, Branch: null, IsMain: false, IsBare: false) { Spelled = spelled };

    /// <summary>
    /// The <c>.git</c> files of the worktrees the records name at or below one of <paramref name="trees"/>, each a regular file no
    /// link leads to that names its record in turn: a place a work there would write. Any other place is neither looked at nor
    /// told - a name on another machine among them, which the look alone would reach.
    /// </summary>
    /// <param name="fileSystem">Looks at them.</param>
    /// <param name="trees">The trees' roots, whole.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">One could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    public async Task<IReadOnlyList<string>> HeldBelowAsync(IFileSystem fileSystem, IReadOnlyList<string> trees, CancellationToken cancellationToken)
    {
        var files = new List<string>();

        foreach (var (record, _, file) in Records)
        {
            if (string.Equals(Path.GetFileName(file), GitFile.Name, PathCase.Compared)
                && Path.GetDirectoryName(file) is { } directory
                && trees.FirstOrDefault(tree => PathContainment.IsBelow(tree, file, PathCase.Compared)) is { } within
                && fileSystem.IsDirectoryOrUnlooked(within)
                && UnfollowedFiles.LinkOnTheWay(fileSystem, within, file, itself: true) is null
                && fileSystem.KindOf(file) == PathKind.File
                && await GitFile.NamedAsync(fileSystem, directory, cancellationToken).ConfigureAwait(false) is { } named
                && PathContainment.AreSame(named, record, PathCase.Compared))
            {
                files.Add(file);
            }
        }

        return files;
    }
}

/// <summary>One record of a linked worktree.</summary>
/// <param name="Directory">The record's directory, whole.</param>
/// <param name="Spelled">What its <c>gitdir</c> says, as it spells it.</param>
/// <param name="GitFile">The <c>.git</c> file that names, whole.</param>
internal sealed record LinkedWorktreeRecord(string Directory, string Spelled, string GitFile);
