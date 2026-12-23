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
    /// follows each, the form git reports paths in: the one walk of links, by handles (<see cref="HeldLinkWalk"/>), with
    /// nothing hidden, which <see cref="IFileSystem.ResolveLinks(string)"/> and every static caller share - each name opened
    /// in the directory held before it, however deep, so a link the system follows is followed wherever it is - through a
    /// directory this process may search and not list too, held as the system passes it. On Windows each name of what is
    /// there is answered as the directory it is in keeps it where a short name spelt it - the path's own, or one a link
    /// says - so no comparison by one spelling reads it as another place. The part of the path that does not exist is kept
    /// as spelled; a place the walk cannot see past - a step this process may not look up or pass
    /// through, which the system may still - is untold, raised naming it, never kept as spelled.
    /// </summary>
    /// <remarks>
    /// No count of links ends it: a chain of links however long is followed to its end, each link once, and the walk ends
    /// short only where links lead back to one still being followed - a cycle, which no count could tell from a long chain.
    /// Where the system itself is asked to follow the path, its own bound on a chain of links is its fact, met there.
    /// Each place is told by the names the walk reached it by: none is recorded, and none checked again before the walk
    /// answers, as a walk that judges hidden places checks each it took - a place moved while it is walked is answered where
    /// the walk found it, the race any look before an open runs.
    /// </remarks>
    /// <param name="path">The path.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named, so nothing past it is answered as it is spelt: a step this process may
    /// not look up or pass through, which the system may still, or that could not be opened for a fault of the system's; a
    /// link whose target could not be read, or that leads to no place that can be followed; a root, a volume or the
    /// directory a <c>..</c> leads to on the way that could not be held; a volume whose name the system gives could not be
    /// taken (<see cref="HeldDirectory.Named"/>); or the path, or what a link says, from a root its text cannot place
    /// (<see cref="DssHarness.Core.Platform.PlatformPaths.Root"/>), which no walk holds; or, on Windows, a name that may be a
    /// short one whose long name could not be asked.
    /// </exception>
    /// <exception cref="IOException">
    /// The path, or a name in it or in what a link says, is none the system takes (<see cref="NoPathException"/>). Nothing is
    /// raised as moved while it was judged: this walk records no place it takes, and checks none again.
    /// </exception>
    /// <exception cref="LinkCycleException">The links along the path lead back to one of themselves.</exception>
    public static string Resolve(string path) => Walked(path, followed: null);

    /// <summary>
    /// As <see cref="Resolve(string)"/>, the same one walk, telling <paramref name="followed"/> each link it follows, as it
    /// ends following it, by where it is and where it leads (<see cref="IFileSystem.ResolveLinks(string, Action{string, string})"/>).
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="followed">Told each link followed, and where it leads.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named, so nothing past it is answered as it is spelt: a step this process may
    /// not look up or pass through, which the system may still, or that could not be opened for a fault of the system's; a
    /// link whose target could not be read, or that leads to no place that can be followed; a root, a volume or the
    /// directory a <c>..</c> leads to on the way that could not be held; a volume whose name the system gives could not be
    /// taken (<see cref="HeldDirectory.Named"/>); or the path, or what a link says, from a root its text cannot place
    /// (<see cref="DssHarness.Core.Platform.PlatformPaths.Root"/>), which no walk holds; or, on Windows, a name that may be a
    /// short one whose long name could not be asked.
    /// </exception>
    /// <exception cref="IOException">
    /// The path, or a name in it or in what a link says, is none the system takes (<see cref="NoPathException"/>). Nothing is
    /// raised as moved while it was judged: this walk records no place it takes, and checks none again.
    /// </exception>
    /// <exception cref="LinkCycleException">The links along the path lead back to one of themselves.</exception>
    public static string Resolve(string path, Action<string, string> followed)
    {
        ArgumentNullException.ThrowIfNull(followed);

        return Walked(path, followed);
    }

    /// <summary>
    /// Where the system opens <paramref name="spelt"/>, handed it as it stands, read from <paramref name="directory"/> where it
    /// is not whole: the one walk (<see cref="HeldLinkWalk.Opened"/>), which <see cref="IFileSystem.Opened"/> shares - every link
    /// along it followed as the system follows each, and each <c>..</c> of its own taken as the system takes it - with each
    /// directory it looks a name up in on the way. The part of the path that does not exist is kept as spelled.
    /// </summary>
    /// <param name="spelt">The path, as it is handed the system.</param>
    /// <param name="directory">The directory a path that is not whole is read from, whole.</param>
    /// <exception cref="UntoldPathException">
    /// A place the walk could not see past, named, so nothing past it is answered as it is spelt: a step this process may
    /// not look up or pass through, which the system may still, or that could not be opened for a fault of the system's; a
    /// link whose target could not be read, or that leads to no place that can be followed; a root, a volume or the
    /// directory a <c>..</c> leads to on the way that could not be held; a volume whose name the system gives could not be
    /// taken (<see cref="HeldDirectory.Named"/>); or the path, or what a link says, from a root its text cannot place
    /// (<see cref="DssHarness.Core.Platform.PlatformPaths.Root"/>), which no walk holds; or, on Windows, a name that may be a
    /// short one whose long name could not be asked.
    /// </exception>
    /// <exception cref="IOException">
    /// The path, or a name in it or in what a link says, is none the system takes (<see cref="NoPathException"/>). Nothing is
    /// raised as moved while it was judged: this walk records no place it takes, and checks none again.
    /// </exception>
    /// <exception cref="LinkCycleException">The links along the path lead back to one of themselves.</exception>
    public static OpenedPath Opened(string spelt, string directory) => Opened(HeldDirectory.SystemNative, spelt, directory);

    /// <summary>
    /// <see cref="Opened(string, string)"/>, every directory held acted on through <paramref name="native"/>: the seam a test
    /// stands in for the system on.
    /// </summary>
    /// <param name="native">How the directories are acted on.</param>
    /// <param name="spelt">The path, as it is handed the system.</param>
    /// <param name="directory">The directory a path that is not whole is read from, whole.</param>
    internal static OpenedPath Opened(IHeldNative native, string spelt, string directory)
        => OpenedPath.Walked(lookingIn =>
        {
            using var reach = new Walk(native).Opened(spelt, directory, lookingIn);

            return reach.Path;
        });

    /// <summary>The one walk of <see cref="Resolve(string)"/>, telling <paramref name="followed"/> where something asks.</summary>
    private static string Walked(string path, Action<string, string>? followed) => Walked(HeldDirectory.SystemNative, path, followed);

    /// <summary>
    /// <see cref="Resolve(string)"/>, every directory held acted on through <paramref name="native"/>: the seam a test counts
    /// what the walk asks of the system on.
    /// </summary>
    /// <param name="native">How the directories are acted on.</param>
    /// <param name="path">The path.</param>
    /// <param name="followed">Told each link followed, and where it leads; none where nobody asks.</param>
    internal static string Walked(IHeldNative native, string path, Action<string, string>? followed)
    {
        using var reach = new Walk(native).To(path, itself: false, followed);

        return reach.Path;
    }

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
    /// This process may not look there, or may not read the link that is there, though the system may still follow it, as
    /// Windows does.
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
    /// <exception cref="IOException">It could not be looked up, or the link could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// This process may not look there, or may not read the link that is there, though the system may still follow it, as
    /// Windows does.
    /// </exception>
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
            : PathContainment.Forward(link.Path);

    /// <summary>
    /// The names a relative link that says <paramref name="said"/> is walked by from the directory it is in, as this
    /// machine's system follows one and the tree's reader follows it on the disk (<see cref="HeldLinkWalk"/>): on Windows
    /// each <c>..</c> taken off with the name before it first, those that climb above its own names leading the way, a
    /// <c>..</c> each (<see cref="Platform.PlatformPaths.WindowsLinkSays"/>); on Linux and macOS each name as it is said,
    /// each <c>..</c> to be taken where the walk then stands, after each link before it is followed. Empty and <c>.</c>
    /// names dropped. The one reading of a link's way a commit's links are followed by too.
    /// </summary>
    /// <param name="said">What the link says: neither empty nor whole.</param>
    public static IReadOnlyList<string> Way(string said)
    {
        ArgumentNullException.ThrowIfNull(said);

        if (OperatingSystem.IsWindows())
        {
            var (_, names, climbs) = Platform.PlatformPaths.WindowsLinkSays(said);

            return [.. Enumerable.Repeat(Above, climbs), .. names];
        }

        return [.. said.Split('/').Where(name => name is not ("" or "."))];
    }

    /// <summary>
    /// The names of the whole path <paramref name="path"/> below <paramref name="top"/>, from it with forward separators, as
    /// this machine's system walks a path it is handed: on Windows made whole by its text first, each <c>..</c> taken off
    /// with the name before it, as Windows makes a path whole; on Linux and macOS each <c>..</c> once the path is below the
    /// top kept, to be taken where the walk then stands, after each link before it is followed (<see cref="Way"/>) - one
    /// before it taken off with the name before it, as nothing below the top is on its way. Empty and <c>.</c> names
    /// dropped; empty for the top itself; null where the path never comes below the top.
    /// </summary>
    /// <param name="top">The directory, whole, with no <c>..</c> of its own.</param>
    /// <param name="path">The path, whole.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static string? NamesBelow(string top, string path, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(top);
        ArgumentNullException.ThrowIfNull(path);

        if (OperatingSystem.IsWindows())
        {
            var whole = Path.GetFullPath(path);

            return !PathContainment.IsInsideOrSame(top, whole, comparison) ? null
                : PathContainment.AreSame(top, whole, comparison) ? string.Empty
                : PathContainment.Forward(Path.GetRelativePath(top, whole));
        }

        var tops = Path.GetFullPath(top).Split('/', StringSplitOptions.RemoveEmptyEntries);
        var at = new List<string>();
        var matched = 0;
        var below = new List<string>();

        foreach (var name in path.Split('/'))
        {
            Work.Step();

            if (name is "" or ".")
            {
                continue;
            }

            // Below the top, every name is kept as it is spelt, a '..' among them.
            if (below.Count > 0 || (matched == tops.Length && at.Count == tops.Length && name != Above))
            {
                below.Add(name);
                continue;
            }

            if (name == Above)
            {
                if (at.Count > 0)
                {
                    matched = Math.Min(matched, at.Count - 1);
                    at.RemoveAt(at.Count - 1);
                }

                continue;
            }

            if (matched == at.Count && at.Count < tops.Length && string.Equals(name, tops[at.Count], comparison))
            {
                matched++;
            }

            at.Add(name);
        }

        return below.Count > 0 ? string.Join('/', below)
            : matched == tops.Length && at.Count == tops.Length ? string.Empty
            : null;
    }

    /// <summary>The name of the directory above.</summary>
    private const string Above = "..";

    /// <summary>
    /// The directory a process started in <paramref name="directory"/> on this machine finds itself in, as
    /// <see cref="StartedIn(IFileSystem, string, bool)"/> says for the system it runs.
    /// </summary>
    /// <param name="fileSystem">What tells where a link leads.</param>
    /// <param name="directory">The directory, whole.</param>
    public static string StartedIn(IFileSystem fileSystem, string directory) => StartedIn(fileSystem, directory, OperatingSystem.IsWindows());

    /// <summary>
    /// The directory a process started in <paramref name="directory"/> finds itself in, whole - the one it reads its relative
    /// paths from and looks upward from: on Windows as it is given, which keeps the directory a process is started in with
    /// every link on the way as it is spelt (<c>GetCurrentDirectoryW</c>); on Linux and macOS with every link on the way
    /// followed, as the system names a process the directory it is in (<c>getcwd</c>) - so a tree reached through a link is
    /// looked above where it is, never above the link. The one rule of it.
    /// </summary>
    /// <param name="fileSystem">What tells where a link leads.</param>
    /// <param name="directory">The directory, from a root.</param>
    /// <param name="windows">Whether the process runs on Windows.</param>
    /// <exception cref="UntoldPathException">Where a link on the way leads cannot be told past a place (<see cref="IFileSystem.ResolveLinks(string)"/>).</exception>
    /// <exception cref="NoPathException">Its text is no path the system takes.</exception>
    public static string StartedIn(IFileSystem fileSystem, string directory, bool windows)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(directory);

        return windows ? Whole(directory) : fileSystem.ResolveLinks(directory);
    }

    /// <summary>
    /// <paramref name="path"/> made whole by its text alone, no link asked of: a text the system takes as no path is raised as
    /// a walk of it raises one, so whoever takes what a walk raises takes this too.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <exception cref="NoPathException">Its text is no path the system takes.</exception>
    public static string Whole(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return HeldLinkWalk.Walked(path, () => Path.GetFullPath(path));
    }

    /// <summary>As <see cref="Whole(string)"/>, read from <paramref name="from"/> where it is not whole.</summary>
    /// <param name="path">The path.</param>
    /// <param name="from">The directory, whole.</param>
    /// <exception cref="NoPathException">Its text is no path the system takes.</exception>
    public static string Whole(string path, string from)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(from);

        return HeldLinkWalk.Walked(path, () => Path.GetFullPath(path, from));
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
    /// <param name="reachedRoot">Where the root reaches, as <see cref="IFileSystem.ResolveLinks(string)"/> gives it.</param>
    /// <param name="relative">The path below the root.</param>
    /// <param name="comparison">How this platform compares paths.</param>
    /// <exception cref="IOException">The links along it lead round to themselves, or it is no path the system takes.</exception>
    /// <exception cref="UntoldPathException">It leads past a place the walk could not see past - a link it could not read or follow among them.</exception>
    public static string? LeadsElsewhere(IFileSystem fileSystem, string root, string reachedRoot, string relative, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var reached = fileSystem.ResolveLinks(Path.Combine(root, relative));
        return PathContainment.AreSame(reached, Path.Combine(reachedRoot, relative), comparison) ? null : reached;
    }

    /// <summary>
    /// The one walk of links as it is (<see cref="HeldLinkWalk"/>), for whoever asks where a path leads: nothing on the way
    /// hidden, nothing elsewhere, each root held as the system holds it, a path made whole as the runtime makes one - and
    /// no directory on the way told by the name the system gives it, which nothing here judges, so the system is asked for
    /// no whole name a step: on Windows only a name that may be a short one is asked the name its directory keeps for it,
    /// which it is walked as, so no answer holds a short name (<see cref="HeldLinkWalk"/>).
    /// </summary>
    /// <param name="native">How the directories are acted on.</param>
    private sealed class Walk(IHeldNative native) : HeldLinkWalk
    {
        protected override bool NamesEachPlace => false;

        protected override bool HidesWhatItCannotWalk => false;

        protected override HeldDirectory HoldRoot(string root) => HeldDirectory.Hold(native, root, root, make: false);

        protected override bool IsElsewhere(string spelt) => false;

        protected override string MadeWhole(string spelt, string? directory) => directory is null ? Path.GetFullPath(spelt) : Path.GetFullPath(spelt, directory);

        protected override bool Hides(WalkedPath step, WalkedPath named) => false;

        protected override bool Holds(WalkedPath named) => false;

        protected override bool NamedBeside(WalkedPath directory) => false;
    }
}
