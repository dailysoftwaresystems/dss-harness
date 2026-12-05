using System.Text;
using DssHarness.Core.Execution;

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
    /// <see cref="IFileSystem.ResolveLinks(string)"/> and every static caller share. The part of the path that does not exist is
    /// kept as spelled.
    /// </summary>
    /// <remarks>
    /// No count of links ends it: a chain of links however long is followed to its end, each link once, and the walk ends
    /// short only where links lead back to one still being followed - a cycle, which no count could tell from a long chain.
    /// Where the system itself is asked to follow the path, its own bound on a chain of links is its fact, met there.
    /// </remarks>
    /// <param name="path">The path.</param>
    /// <exception cref="IOException">A link could not be read, or leads to no place that can be followed.</exception>
    /// <exception cref="LinkCycleException">The links along the path lead back to one of themselves.</exception>
    public static string Resolve(string path) => Walked(path, followed: null);

    /// <summary>
    /// As <see cref="Resolve(string)"/>, the same one walk, telling <paramref name="followed"/> each link it follows, as it
    /// ends following it, by where it is and where it leads (<see cref="IFileSystem.ResolveLinks(string, Action{string, string})"/>).
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="followed">Told each link followed, and where it leads.</param>
    /// <exception cref="IOException">A link could not be read, or leads to no place that can be followed.</exception>
    /// <exception cref="LinkCycleException">The links along the path lead back to one of themselves.</exception>
    public static string Resolve(string path, Action<string, string> followed)
    {
        ArgumentNullException.ThrowIfNull(followed);

        return Walked(path, followed);
    }

    /// <summary>The one walk of <see cref="Resolve(string)"/>, telling <paramref name="followed"/> where something asks.</summary>
    private static string Walked(string path, Action<string, string>? followed)
        => new LinkWalk(new Dictionary<string, LinkWalk.Place>(StringComparer.Ordinal), followed).To(path).Path;

    /// <summary>What the link at <paramref name="path"/> says it leads to: the one reader of it. Null where no link is there.</summary>
    /// <remarks>
    /// Read exactly as the system follows it: on Windows as the characters it keeps, and on Linux and macOS as its bytes. What
    /// those cannot spell as a name - bytes that form no UTF-8, which Linux keeps - leads to no place: read as the runtime
    /// reads them, each such byte as U+FFFD, they spell a name the system does not follow, and nothing there would be told
    /// of what it does follow.
    /// </remarks>
    /// <param name="path">A whole path; a link on the way to what is at it is followed as the system follows it.</param>
    /// <exception cref="PathTooLongException">
    /// The system would not look it up at once - it, a name in it, or what a link on its way says with the rest of it is
    /// longer than the system takes - though what is there can still be reached by a shorter path, through a link. The
    /// system's own word tells it, never the path's length alone (<see cref="UnixFiles.LinkBytesOf"/>).
    /// </exception>
    /// <exception cref="IOException">It could not be looked up, or the link could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// This process may not look there, though the system may still follow a link that is, as Windows does.
    /// </exception>
    internal static LinkTarget? TargetOf(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsLinks.TargetOf(path);
        }

        // None is said only where the system says none is there: what it would not look up is raised, never taken for none.
        return UnixFiles.LinkBytesOf(path) is { } said ? TargetFrom(said) : null;
    }

    /// <summary>
    /// What a link on Linux or macOS that says <paramref name="said"/>, byte for byte, leads to: the one reading of those
    /// bytes, whichever way they were read (<see cref="TargetOf"/>, <see cref="IHeldNative.LinkAt"/>). Bytes that form no
    /// UTF-8 lead to no place, and so does a link that says nothing.
    /// </summary>
    /// <param name="said">What the link says.</param>
    internal static LinkTarget TargetFrom(byte[] said)
    {
        if (!Utf8Text.TryDecode(said, out var target, out _))
        {
            return new LinkTarget(Encoding.UTF8.GetString(said), LinkTargetKind.NoPlace);
        }

        return new LinkTarget(target, target.Length == 0 ? LinkTargetKind.NoPlace : Path.IsPathRooted(target) ? LinkTargetKind.Whole : LinkTargetKind.Relative);
    }

    /// <summary>
    /// Where the symbolic link at <paramref name="path"/> leads, as git stores it (<see cref="StoredTarget"/>), read by the one
    /// reader (<see cref="TargetOf"/>): null where no symbolic link is there - nothing, a file, a directory, or a junction
    /// (<see cref="LinkTarget.Junction"/>), which no commit holds.
    /// </summary>
    /// <param name="path">The path to look at, made whole by what it says alone (<see cref="SpeltPath.ByName"/>).</param>
    /// <exception cref="PathTooLongException">
    /// The system would not look it up at once - it, a name in it, or what a link on its way says with the rest of it is
    /// longer than the system takes - so whether a link is there cannot be told.
    /// </exception>
    /// <exception cref="IOException">The link could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look there.</exception>
    internal static string? StoredTargetOf(string path)
        => StoredTarget(TargetOf(SpeltPath.ByName(path)));

    /// <summary>
    /// Where the symbolic link <paramref name="link"/> leads, as git stores it: the target as the link names it, on Windows with
    /// forward slashes, whichever way it was read (<see cref="TargetOf"/>, <see cref="IHeldNative.LinkAt"/>). Null where there is
    /// no link, or it is a junction (<see cref="LinkTarget.Junction"/>), which no commit holds.
    /// </summary>
    /// <param name="link">What the link says it leads to; null where there is none.</param>
    internal static string? StoredTarget(LinkTarget? link)
        => link is not { Junction: false } ? null
            : OperatingSystem.IsWindows() ? link.Path.Replace('\\', '/') : link.Path;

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
    /// <param name="reachedRoot">Where the root reaches, as <see cref="IFileSystem.ResolveLinks(string)"/> gives it.</param>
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
