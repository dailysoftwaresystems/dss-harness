namespace DssHarness.Core.Git;

/// <summary>
/// Which files of a work tree git's indexes record as ones that can be run, where git goes by that record: the tree's own
/// index, and that of each repository nested in it - a submodule, or any other - for the files below it
/// (<see cref="IGitClient.RecordedExecutableAsync"/>).
/// </summary>
/// <param name="recorded">Each file an index records, by its path from the tree's top, with whether it can be run.</param>
/// <param name="unlisted">The nested repositories no index could be listed of, by their paths: nothing says anything of a file below one.</param>
public sealed class RecordedExecutable(IReadOnlyDictionary<string, bool> recorded, IReadOnlySet<string> unlisted)
{
    private readonly Lazy<Dictionary<string, bool>> _inAnyCase = new(() =>
    {
        var folded = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, runs) in recorded)
        {
            folded.TryAdd(path, runs);
        }

        return folded;
    });

    /// <summary>
    /// Whether the file at <paramref name="path"/> can be run: as the index records it, and one no index holds cannot, as git
    /// would record it; <see langword="null"/> where it is below a repository whose index could not be listed.
    /// </summary>
    /// <param name="path">The file, from the tree's top, as the disk spells it.</param>
    /// <param name="ignoreCase">
    /// Whether the tree's file system finds a name in any case, so an index that spells the file otherwise than the disk
    /// records it still; the spelling the disk has is asked first.
    /// </param>
    public bool? Runs(string path, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (recorded.TryGetValue(path, out var runs) || (ignoreCase && _inAnyCase.Value.TryGetValue(path, out runs)))
        {
            return runs;
        }

        for (var slash = path.LastIndexOf('/'); unlisted.Count > 0 && slash > 0; slash = path.LastIndexOf('/', slash - 1))
        {
            if (unlisted.Contains(path[..slash]))
            {
                return null;
            }
        }

        return false;
    }
}
