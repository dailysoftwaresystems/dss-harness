using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// What git answered of the directories of one tree it enters for no question that keeps to its ignore rules, kept from one walk of the tree
/// (<see cref="GitPointers"/>) to the next: git is asked again only of a directory it was not asked of, or once a file its answer came from holds something else.
/// </summary>
/// <remarks>
/// The files are the <c>.gitignore</c> of each directory above one, the repository's own excludes and configuration, and the index, each told by what it holds and
/// never by its date, which work can set. What a person's own settings outside the repository say is taken to stand while the process runs.
/// </remarks>
/// <param name="fileSystem">Reads the files, through no link.</param>
/// <param name="tree">The tree's root, whole.</param>
/// <param name="gitDirectory">The tree's own git directory, whole.</param>
/// <param name="commonDirectory">The one its worktrees share, whole.</param>
/// <param name="writes">Whether work writes a place, whole.</param>
internal sealed class UnenteredDirectories(IFileSystem fileSystem, string tree, string gitDirectory, string commonDirectory, Func<string, bool> writes)
{
    private readonly Lock _lock = new();

    /// <summary>What was answered last, with what the files it came from held.</summary>
    private UnenteredAnswers _kept = UnenteredAnswers.None;

    /// <summary>What was answered before and still stands, looked at once as a walk begins; none where a file it came from holds something else.</summary>
    public UnenteredAnswers Standing()
    {
        UnenteredAnswers kept;

        lock (_lock)
        {
            kept = _kept;
        }

        try
        {
            return kept.Held!.All(file => Content(file.Key) == file.Value) ? kept : UnenteredAnswers.None;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return UnenteredAnswers.None;
        }
    }

    /// <summary>
    /// Asks <paramref name="unentered"/> of <paramref name="directories"/> and keeps what it answers with <paramref name="standing"/>, what the walk
    /// knows already: each answer beside what its own files held as it was given, so one never stands by what a file came to hold since.
    /// </summary>
    /// <param name="directories">Directories, by their paths from the tree, their names parted by <c>/</c>.</param>
    /// <param name="standing">What <see cref="Standing"/> or this answered last in the walk.</param>
    /// <param name="unentered">Those of the directories given that git does not enter, each with the file whose rule says so, whole.</param>
    /// <returns>All that is answered now.</returns>
    public async Task<UnenteredAnswers> AskAsync(IReadOnlyList<string> directories, UnenteredAnswers standing, Func<IReadOnlyList<string>, Task<IReadOnlyDictionary<string, string>>> unentered)
    {
        ArgumentNullException.ThrowIfNull(standing);
        ArgumentNullException.ThrowIfNull(unentered);

        // Read before git reads them: one that changes meanwhile is found to hold something else at the next walk.
        var read = Read(directories);
        var left = await unentered(directories).ConfigureAwait(false);
        var answers = standing.With(directories, left);

        // A rule of a file of a person's own that work writes stands for no walk but this one: what it held as git read it is not known.
        if (read is null || standing.Held is not { } before || left.Values.Distinct(StringComparer.Ordinal).Any(source => !read.ContainsKey(source) && writes(source)))
        {
            return answers with { Held = null };
        }

        var held = new Dictionary<string, string?>(before, StringComparer.Ordinal);

        foreach (var (file, content) in read)
        {
            // One read before keeps what it held then: were it another now, none of the answers stands at the next walk.
            held.TryAdd(file, content);
        }

        answers = answers with { Held = held };

        lock (_lock)
        {
            _kept = answers;
        }

        return answers;
    }

    /// <summary>What each file the answers of <paramref name="directories"/> come from holds; null where one cannot be read, so nothing is kept.</summary>
    private Dictionary<string, string?>? Read(IReadOnlyList<string> directories)
    {
        var above = new HashSet<string>(StringComparer.Ordinal) { string.Empty };

        foreach (var directory in directories)
        {
            for (var at = directory.LastIndexOf('/'); at > 0 && above.Add(directory[..at]); at = directory.LastIndexOf('/', at - 1))
            {
            }
        }

        try
        {
            return above.Select(directory => Path.Combine(tree, directory.Replace('/', Path.DirectorySeparatorChar), ".gitignore"))
                .Concat([Path.Combine(gitDirectory, "index"), Path.Combine(gitDirectory, "config.worktree"), Path.Combine(commonDirectory, "config"), Path.Combine(commonDirectory, "info", "exclude")])
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(file => file, Content, StringComparer.Ordinal);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    private string? Content(string file)
    {
        switch (fileSystem.KindOf(file))
        {
            case PathKind.None:
                return null;
            case PathKind.File:
                using (var opened = UnfollowedFiles.OpenRead(fileSystem, Path.GetDirectoryName(file)!, file))
                {
                    return FileContentHash.OfStream(opened);
                }

            default:
                throw new IOException($"'{file}' is no regular file.");
        }
    }
}

/// <summary>What git answered of directories of one tree, with what the files the answers came from held (<see cref="UnenteredDirectories"/>).</summary>
/// <param name="Left">Of each directory asked of, by its path from the tree, whether it is one git does not enter.</param>
/// <param name="Held">What each of the files held as it was asked, by its whole path; null where there was none. Null itself where that is not known, so nothing of it is kept.</param>
internal sealed record UnenteredAnswers(IReadOnlyDictionary<string, bool> Left, IReadOnlyDictionary<string, string?>? Held)
{
    /// <summary>Nothing asked yet.</summary>
    public static UnenteredAnswers None { get; } = new(new Dictionary<string, bool>(), new Dictionary<string, string?>());

    /// <summary>These, with those of <paramref name="directories"/> that <paramref name="left"/> holds as ones git does not enter, and the rest as ones it does.</summary>
    public UnenteredAnswers With(IReadOnlyList<string> directories, IReadOnlyDictionary<string, string> left)
    {
        var all = new Dictionary<string, bool>(Left, StringComparer.Ordinal);

        foreach (var directory in directories)
        {
            all[directory] = left.ContainsKey(directory);
        }

        return this with { Left = all };
    }
}
