namespace DssHarness.Core.FileSystem;

/// <summary>
/// Whether a path reaches somewhere other than itself.
/// </summary>
/// <remarks>
/// One test, because every walk of a tree needs it and needs the same answer. A directory link
/// inside a tree makes a walk unbounded, and one that leaves the tree puts files outside it into
/// whatever the walk was collecting; a walk that asks the question differently from its neighbour is
/// a walk that is unbounded on a tree its neighbour handles.
/// </remarks>
public static class LinkPaths
{
    /// <summary>
    /// <paramref name="path"/> as an absolute path with every symbolic link and junction along it followed as the system
    /// follows each, the form git reports paths in: the one resolution (<see cref="LinkWalk"/>), which
    /// <see cref="IFileSystem.ResolveLinks"/> and every static caller share. The part of the path that does not exist is
    /// kept as spelled.
    /// </summary>
    /// <remarks>
    /// No count of links ends it: a chain of links however long is followed to its end, each link once, and the walk ends
    /// short only where links lead back to one still being followed - a cycle, which no count could tell from a long chain.
    /// Where the system itself is asked to follow the path, its own bound on a chain of links is its fact, met there.
    /// </remarks>
    /// <param name="path">The path.</param>
    /// <exception cref="IOException">
    /// A link could not be read, or leads to no place that can be followed, or the links along the path lead back to one of
    /// themselves.
    /// </exception>
    public static string Resolve(string path) => new LinkWalk(new Dictionary<string, LinkWalk.Place>(StringComparer.Ordinal)).To(path).Path;

    /// <summary>What the link at <paramref name="path"/> says it leads to: the one reader of it. Null where no link is there.</summary>
    /// <param name="path">A whole path, with no link on the way to what is at it.</param>
    /// <exception cref="PathTooLongException">
    /// It is longer than the system looks up at once, though what is there can still be reached by a shorter path, through
    /// a link.
    /// </exception>
    /// <exception cref="IOException">The link could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// This process may not look there, though the system may still follow a link that is, as Windows does.
    /// </exception>
    internal static LinkTarget? TargetOf(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsLinks.TargetOf(path);
        }

        // The runtime says none is there where the system would not look it up, too.
        if (new FileInfo(path).LinkTarget is not { } target)
        {
            return UnixFiles.IsTooLong(path)
                ? throw new PathTooLongException($"'{path}' is longer than the system looks up at once, so whether a link is there cannot be told.")
                : null;
        }

        return new LinkTarget(target, target.Length == 0 ? LinkTargetKind.NoPlace : Path.IsPathRooted(target) ? LinkTargetKind.Whole : LinkTargetKind.Relative);
    }

    /// <summary>Whether a link is at <paramref name="path"/>: one that cannot be read is one.</summary>
    /// <param name="path">The path.</param>
    internal static bool IsLinkAt(string path) => OperatingSystem.IsWindows() ? WindowsLinks.IsLink(Path.GetFullPath(path)) : new FileInfo(path).LinkTarget is not null;

    /// <summary>
    /// Whether <paramref name="path"/> reaches somewhere other than itself, so that reading or
    /// walking it would act on something the tree does not contain.
    /// </summary>
    /// <param name="fileSystem">Resolves the path.</param>
    /// <param name="path">The path to test.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    public static bool IsLink(IFileSystem fileSystem, string path, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var resolved = fileSystem.ResolveLinks(path);

        return !string.Equals(
            Path.TrimEndingDirectorySeparator(resolved),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)),
            comparison);
    }

    /// <summary>
    /// Where <paramref name="relative"/> below <paramref name="root"/> leads, where a link lies along it below the root;
    /// null where none does. A root reached through a link of its own - a temporary directory, a worktrees root on another
    /// disk - is no link below it: the path is compared with the same path below where the root reaches.
    /// </summary>
    /// <param name="fileSystem">Resolves the path.</param>
    /// <param name="root">The tree's root, as spelt.</param>
    /// <param name="reachedRoot">Where the root reaches, as <see cref="IFileSystem.ResolveLinks"/> gives it.</param>
    /// <param name="relative">The path below the root.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <exception cref="IOException">A link along it cannot be followed.</exception>
    public static string? LeadsElsewhere(IFileSystem fileSystem, string root, string reachedRoot, string relative, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var reached = fileSystem.ResolveLinks(Path.Combine(root, relative));
        return PathContainment.AreSame(reached, Path.Combine(reachedRoot, relative), comparison) ? null : reached;
    }
}
