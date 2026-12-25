using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Which files a runner that chooses them by a part of their paths chooses with another: each whose path, below a
/// directory that holds both, holds the other's whole path below it, whatever its case. Which directory a runner reads
/// them below is its configuration's, so every one that holds both is read: a file is tied to each it may choose, and to
/// some it does not.
/// </summary>
/// <remarks>
/// The paths below each directory are looked for in each other at once, by the one search for many runs at once
/// (<see cref="RunsSearch{T}"/>, Aho and Corasick's), in a time that grows with their length there and no more, however many there are.
/// Each path is lowered once and its directories found by a walk of a tree of their names, each name read once: a file
/// below a directory is read from its place in its one lowered text, never copied below each directory on its way.
/// <para>
/// Only a directory where its files part is searched (<see cref="Folder.Parts"/>): one that holds a file of its own beside
/// another, or files in two of its directories. Where all of them go on into the same directory, a file's path stands in
/// another's below that one wherever it stands in it from above, so the deepest directory two files share finds every tie, and
/// files below one deep chain cost their paths' length.
/// </para>
/// <para>
/// The work is an exception to the linear rule the owner named (2026-12-21): a path is read again at each directory on its way
/// where files part, so with N the length of all the paths together it is about N times the square root of N at worst - one
/// chain of directories with a file at every level (<c>a.js</c>, <c>d/a.js</c>, <c>d/d/a.js</c>, ...) - and linear in trees whose
/// depth does not grow with their files. No strictly linear way that finds the same ties is known.
/// </para>
/// </remarks>
internal static class PartsOfPaths
{
    /// <summary>Each pair of files of which the first may choose the second with itself, and every pair they lead to.</summary>
    /// <param name="paths">The files' paths, each once, with <c>/</c> between and none before.</param>
    public static IEnumerable<(string Chosen, string With)> Of(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        // Each file's path and its text lowered, once; and each directory, in the order first met, with the files below it,
        // each by where its path below the directory begins.
        List<(string Path, string Lowered)> files = [];
        var root = new Folder();
        List<Folder> directories = [root];

        foreach (var path in paths)
        {
            var file = files.Count;
            Work.Steps(path.Length);
            files.Add((path, path.ToLowerInvariant()));

            // Below nothing, and below each directory on its way: each name on the way read once, as the next directory's.
            var at = root;

            for (var from = 0; ; )
            {
                at.Files.Add((file, from));

                var end = path.IndexOf('/', from);

                if (end < 0)
                {
                    at.Own++;
                    break;
                }

                Work.Steps(end - from + 1);
                var name = path[from..end];

                if (!at.Below.TryGetValue(name, out var below))
                {
                    at.Below[name] = below = new Folder();
                    directories.Add(below);
                }

                at = below;
                from = end + 1;
            }
        }

        return directories.Where(directory => directory.Parts).SelectMany(directory => In(files, directory.Files));
    }

    /// <summary>
    /// The pairs of one directory's files: each file's path below it, read in its lower case, a run of one search
    /// (<see cref="RunsSearch{T}"/>), and each path read through it - at each of its places, the longest other path that ends
    /// there is told with it: every shorter one that does is a part of that one, and is told with it. Two paths that differ in
    /// their case alone choose each other, the first told with each after it.
    /// </summary>
    /// <param name="files">Every file's path, and its text lowered.</param>
    /// <param name="below">The directory's files, each by its place among <paramref name="files"/> and where its path below the directory begins.</param>
    private static IEnumerable<(string Chosen, string With)> In(IReadOnlyList<(string Path, string Lowered)> files, IReadOnlyList<(int File, int From)> below)
    {
        var search = new RunsSearch<char>([.. below.Select(file => files[file.File].Lowered.AsMemory(file.From))]);

        for (var file = 0; file < below.Count; file++)
        {
            var (path, lowered) = files[below[file].File];
            var matched = 0;

            for (var at = below[file].From; at < lowered.Length; at++)
            {
                matched = search.Next(matched, lowered[at]);

                // Its own path, where it ends whole here, is none of another's: the longest a shorter start of it ends with is.
                var longest = search.Longest(matched);

                if (longest == file)
                {
                    longest = search.Longest(search.Shorter(matched));
                }

                if (longest >= 0)
                {
                    yield return (files[below[longest].File].Path, path);
                }
            }
        }
    }

    /// <summary>A directory: the files below it, each by its place and where its path below it begins, and the directories in it by their names.</summary>
    private sealed class Folder
    {
        public List<(int File, int From)> Files { get; } = [];

        /// <summary>How many files it holds itself, in no directory of it.</summary>
        public int Own { get; set; }

        /// <summary>Whether its files part here: there are two at least, and they do not all go on into one directory.</summary>
        public bool Parts => Own + Below.Count > 1;

        public Dictionary<string, Folder> Below { get; } = new(StringComparer.Ordinal);
    }
}
