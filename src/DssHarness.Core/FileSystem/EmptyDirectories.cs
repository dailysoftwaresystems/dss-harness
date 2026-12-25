namespace DssHarness.Core.FileSystem;

/// <summary>
/// The one test of a directory holding nothing, and the one walk that removes a directory a deletion emptied with each
/// parent it empties in turn: every tree that removes what it emptied asks the same question the same way.
/// </summary>
public static class EmptyDirectories
{
    /// <summary>
    /// Whether <paramref name="directory"/> holds nothing: no file, no directory, and no link to either - a directory
    /// holding nothing but a link is not empty, since removing it would take what nothing weighed.
    /// </summary>
    /// <param name="fileSystem">Lists the directory.</param>
    /// <param name="directory">The directory, which must exist.</param>
    public static bool IsEmpty(this IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return !fileSystem.EnumerateFiles(directory, recursive: false).Any() && !fileSystem.EnumerateDirectories(directory).Any();
    }

    /// <summary>
    /// Removes <paramref name="directory"/> where it holds nothing, then each parent that leaves holding nothing, up to -
    /// never including - <paramref name="root"/>; stops at the first that holds something, is not there, or is no
    /// directory. The way is held down once from <paramref name="root"/>, each directory from the one above it as itself
    /// with no link on the way (<see cref="HeldDirectory"/>), and the one above let go once the one below is held, kept as
    /// what tells it (<see cref="HeldDirectory.LetGoBelow"/>); then each is removed upward through the one above it, held
    /// again as itself from the one below (<see cref="HeldDirectory.LeftAbove.Back"/>), which is let go before it is removed,
    /// and only where it is empty as the system removes one. So a directory is opened once each way however deep it is,
    /// never held again from the root for each level; the walk holds two directories at once at any depth - every one above
    /// kept held only on a volume that keeps nothing to tell a directory by, a Windows volume that keeps no file id - and
    /// never the one it removes, which a volume that takes no POSIX removal would leave pending, holding up the one above
    /// it; each level's path is carried a name after the one above it (<see cref="HeldDirectory.Below(string, bool, string?)"/>),
    /// its text made only where a fault names it, and what went is answered as one chain - the one asked and how many went
    /// (<see cref="EmptiedChain"/>) - so no level's path is made unless it is said or a fault names it: a step for each level
    /// each way (<see cref="Work.Step"/>). A link on the way, or in a place, stops the walk before anything is removed and is
    /// never followed - the trees it walks are places an isolated process may write. A directory above found gone on the way
    /// back - another removal took it - ends the walk as one not there does.
    /// </summary>
    /// <param name="fileSystem">Holds the directories.</param>
    /// <param name="root">The tree the walk never leaves, and never removes; taken as it is.</param>
    /// <param name="directory">Where to start; nothing is removed where it is null or not below the tree (<see cref="HeldDirectory.IsBelow"/>).</param>
    /// <returns>What went: the one asked and how many went, deepest first.</returns>
    /// <exception cref="IOException">A directory could not be looked at or removed for any reason but holding something.</exception>
    public static EmptiedChain RemoveEmptiedDirectories(this IFileSystem fileSystem, string root, string? directory)
        => fileSystem.RemoveEmptiedDirectories(new EmptiedChain(root, directory));

    /// <summary>
    /// <see cref="RemoveEmptiedDirectories(IFileSystem, string, string?)"/> for the walk <paramref name="chain"/> says, each
    /// directory that goes counted in it as it goes: so a caller whose walk then fails on a directory above knows how many
    /// went before it.
    /// </summary>
    /// <param name="fileSystem">Holds the directories.</param>
    /// <param name="chain">The walk: its tree and where it starts, never walked before.</param>
    /// <returns><paramref name="chain"/>, each directory that went counted.</returns>
    /// <exception cref="IOException">A directory could not be looked at or removed for any reason but holding something.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="chain"/> was walked already: a chain is one walk's.</exception>
    public static EmptiedChain RemoveEmptiedDirectories(this IFileSystem fileSystem, EmptiedChain chain)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(chain);

        chain.Begin();

        var root = chain.Root;
        var directory = chain.Directory;

        // Whether it is below the tree, and the names on the way to it, read once.
        if (directory is null || HeldDirectory.NamesBelow(root, directory) is not { } names)
        {
            return chain;
        }

        var start = Path.TrimEndingDirectorySeparator(directory);

        // The directory held now, the root first: on the way down the one names[at] is in, then on the way up each in turn.
        // Each above it let go (left[at] the one names[at] is in), held again as the walk comes back to it.
        HeldDirectory? current = null;
        var left = new List<HeldDirectory.LeftAbove>(names.Count);

        try
        {
            try
            {
                current = fileSystem.Hold(root, root, make: false, start);

                for (var at = 0; at < names.Count - 1; at++)
                {
                    Work.Step();
                    var below = current.Below(names[at], make: false, start);

                    try
                    {
                        left.Add(current.LetGoBelow(below));
                    }
                    catch
                    {
                        below.Dispose();
                        throw;
                    }

                    current = below;
                }
            }
            catch (Exception ex) when (ex is LinkOnTheWayException or DirectoryNotFoundException)
            {
                return chain;
            }

            for (var at = names.Count - 1; ; at--)
            {
                Work.Step();

                if (!current.RemoveIfEmpty(names[at]))
                {
                    break;
                }

                chain.Went();

                if (at == 0)
                {
                    break;
                }

                // The one above held again from this one, then this one let go before the one above removes it.
                HeldDirectory above;

                try
                {
                    above = left[at - 1].Back(current);
                }
                catch (HeldAboveGoneException)
                {
                    break;
                }

                current.Dispose();
                current = above;
            }
        }
        finally
        {
            current?.Dispose();

            foreach (var level in left)
            {
                level.Dispose();
            }
        }

        return chain;
    }
}
