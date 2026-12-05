using DssHarness.Core.Platform;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The one walk of the links along a path, a name at a time: each link replaced by where it leads, worked out once and
/// kept, so one met again, through another that leads through it, is never followed twice. A link met while where it leads
/// is still being worked out leads back to itself: the cycle the walk ends at. <see cref="LinkPaths.Resolve(string)"/> is the walk
/// as it is, by paths; what hides places walks by handles (<see cref="HeldLinkWalk"/>), taking what a path and a link say
/// the same way (<see cref="Put"/>, <see cref="Cycle"/>).
/// </summary>
/// <remarks>
/// <para>
/// A link is followed as the system follows it. Linux and macOS take what it says a name at a time too, from the directory
/// the link is in: a <c>..</c> there is the directory above where the names before it led, through every link among them,
/// and not the name before it taken off. From what is no directory they reach nothing, and so does this, whatever follows.
/// Windows takes a <c>..</c> off what a link says with the name before it, as it reads the link.
/// </para>
/// <para>
/// The path asked about is made whole first, its own <c>..</c> taken off with the name before it: whoever asks where it
/// leads asks the system of it made whole too.
/// </para>
/// <para>
/// What is still to be walked is on a stack of its own, so links that lead through each other however deep never reach past
/// the thread's.
/// </para>
/// </remarks>
/// <param name="known">
/// Where each link and each directory met leads, by its path, for one walk: so one met again on the way, through another link,
/// is not asked about twice. With each one in it are the directories above where that leads.
/// </param>
/// <param name="telling">
/// Told each link the walk follows, once, as it ends following it: by where the link is, with no link on the way to it, and
/// where it leads, every link after it followed too - so a link that one leads through, or that is on the way of what one
/// says, is told before it. None where nobody asks.
/// </param>
internal class LinkWalk(IDictionary<string, LinkWalk.Place> known, Action<string, string>? telling = null)
{
    /// <summary>The name of the directory above.</summary>
    private const string Above = "..";

    /// <summary>The name of the directory it is in.</summary>
    private const string Here = ".";

    /// <summary>Where <paramref name="path"/> leads: from a hidden place on, as it is spelt.</summary>
    /// <param name="path">The path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <exception cref="IOException">A link on the way could not be read or followed, or they lead round to each other.</exception>
    public Place To(string path, bool itself = false)
    {
        ArgumentNullException.ThrowIfNull(path);

        var rest = new Stack<(string Name, string? Followed)>();
        var following = new HashSet<string>(StringComparer.Ordinal);
        var at = Begin(IsElsewhere(path) ? path : Whole(path, null), rest);

        while (!at.Hidden && rest.TryPop(out var next))
        {
            if (next.Followed is { } followed)
            {
                following.Remove(followed);
                known[followed] = at;
                telling?.Invoke(followed, at.Path);
                continue;
            }

            if (next.Name == Above)
            {
                // Up to the directory above as the one reading of a root has it, which the walk put: none above a root.
                if (IsDirectory(at.Path) && PlatformPaths.DirectoryAbove(at.Path) is { } above)
                {
                    at = known[above];
                }

                continue;
            }

            var step = Path.Join(at.Path, next.Name);

            // What is known of a link is where it leads, which is not what is asked of one asked about itself.
            var asked = itself && rest.Count == 0;

            if (asked || !known.TryGetValue(step, out var led))
            {
                // Asked of its name first: what is there is asked about only where that is not hidden.
                var named = Path.Join(at.Named, next.Name);
                var hidden = Hides(step, named);
                var target = hidden ? null : TargetAt(step);

                if (hidden)
                {
                    led = new Place(step, named, Hidden: true);
                }
                else if (target is null || target.Kind == LinkTargetKind.MountedVolume)
                {
                    led = Standing(step, named, mounted: target is not null);
                }
                else if (asked)
                {
                    return new Place(step, named, Hidden: false);
                }
                else if (target.Kind == LinkTargetKind.NoPlace)
                {
                    throw Nowhere(step);
                }
                else if (!following.Add(step))
                {
                    throw Cycle(path, step);
                }
                else
                {
                    rest.Push((string.Empty, step));
                    at = Follow(target, at, rest);
                    continue;
                }

                // What a path ends at is asked about once, and the directories on the way again and again.
                if (rest.Count > 0)
                {
                    known[step] = led;
                }
            }

            at = led;
        }

        return at.Hidden ? at with { Path = Path.Join([at.Path, .. rest.Where(one => one.Followed is null && one.Name != Above).Select(one => one.Name)]) } : at;
    }

    /// <summary>Where a path leads.</summary>
    /// <param name="Path">Where, with no link on the way.</param>
    /// <param name="Named">The same as the system names it, whatever it is spelt by, where the walk asks that.</param>
    /// <param name="Hidden">Whether that is in a hidden place, or beyond one.</param>
    internal readonly record struct Place(string Path, string Named, bool Hidden);

    /// <summary>
    /// Whether <paramref name="spelt"/> says a place that nothing is asked of, not even to make it whole, as another machine
    /// is: it is hidden, as it is spelt.
    /// </summary>
    /// <param name="spelt">A path, or what a link says, as it is spelt.</param>
    protected virtual bool IsElsewhere(string spelt) => false;

    /// <summary><paramref name="spelt"/> made whole, which can ask what is there, following each link on the way.</summary>
    /// <param name="spelt">A path, or what a link says, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole; null for the one this process is in.</param>
    protected virtual string Whole(string spelt, string? directory) => directory is null ? Path.GetFullPath(spelt) : Path.GetFullPath(spelt, directory);

    /// <summary>Whether a step is hidden, told by its name alone.</summary>
    /// <param name="step">The step, with no link on the way to it.</param>
    /// <param name="named">The step, in the directory above it as the system names that.</param>
    protected virtual bool Hides(string step, string named) => false;

    /// <summary>
    /// What a step is taken to lead to where nothing can be looked up, so that a link there cannot be told
    /// (<see cref="LinkPaths.TargetOf"/>): <see langword="null"/>, as one that is no link, which leaves the rest as it is
    /// spelt.
    /// </summary>
    /// <param name="step">The step, with no link on the way to it.</param>
    protected virtual LinkTarget? Unseen(string step) => null;

    /// <summary>
    /// What a step that no link is followed from comes to: the step itself, or, where a volume is mounted on it, whose
    /// number is no path, what the system names that.
    /// </summary>
    /// <param name="step">The step, with no link on the way to it.</param>
    /// <param name="named">The step, in the directory above it as the system names that.</param>
    /// <param name="mounted">Whether a volume is mounted on it.</param>
    protected virtual Place Standing(string step, string named, bool mounted)
    {
        if (mounted)
        {
            try
            {
                // Opened by the name its link was read by: asked for by a path that ends at it, Windows takes a dot or a space
                // off the end of that name, and opens another entry, which can be a link that leads anywhere.
                var volume = OpenedFiles.FinalPathAt(OperatingSystem.IsWindows() ? Win32Files.Extended(step) : step);

                return new Place(volume, volume, Hidden: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // One that cannot be opened is left as it is spelt.
            }
        }

        return new Place(step, named, Hidden: false);
    }

    /// <summary>
    /// What a walk of the links along a path raises where the link at <paramref name="step"/> leads to no place this walk
    /// can follow (<see cref="LinkTargetKind.NoPlace"/>): the one answer of both walks (<see cref="HeldLinkWalk"/> too), by
    /// the link's own path alone, nothing past it read - never taken for a place that is not there, nor for a hidden one,
    /// as the system may still follow it. The walk by handles raises it too where a link it opened is gone or no longer a
    /// link since - this walk opens nothing, and finds no link where none is there as it reads - and where its reader says
    /// this process may not read where a link leads;
    /// this walk's reader says it may not look only where whether a link is there cannot be told (<see cref="Unseen"/>).
    /// </summary>
    /// <param name="step">The link, with no link on the way to it.</param>
    internal static IOException Nowhere(string step)
        => new($"The link at '{step}' leads to no place that can be followed.");

    /// <summary>Whether a directory is at <paramref name="path"/>.</summary>
    /// <param name="path">A path with no link on the way, which is not hidden.</param>
    protected virtual bool IsDirectory(string path) => Directory.Exists(path);

    private LinkTarget? TargetAt(string step)
    {
        try
        {
            return LinkPaths.TargetOf(step);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or PathTooLongException)
        {
            return Unseen(step);
        }
    }

    /// <summary>Where what the link in <paramref name="at"/> says begins, the names in it put before the rest.</summary>
    private Place Follow(LinkTarget target, Place at, Stack<(string Name, string? Followed)> rest)
    {
        if (OperatingSystem.IsWindows())
        {
            return Begin(IsElsewhere(target.Path) ? target.Path : Whole(target.Path, at.Path), rest);
        }

        Put(target.Path, rest);

        // A whole target begins at the root, '/', on Linux and macOS (PlatformPaths.Root), which never fails to place one.
        return target.Kind == LinkTargetKind.Whole ? Root(PlatformPaths.Root(target.Path)!) : at;
    }

    /// <summary>
    /// The root of <paramref name="whole"/>, as this system reads it (<see cref="PlatformPaths.Root"/>), the names below it put
    /// before the rest; one from a root its text cannot place is hidden whole, for nothing on it can be walked.
    /// </summary>
    private Place Begin(string whole, Stack<(string Name, string? Followed)> rest)
    {
        if (PlatformPaths.Root(whole) is not { } root)
        {
            return new Place(whole, whole, Hidden: true);
        }

        Put(whole[root.Length..], rest);

        // Asked of it whole too: a name alone can say a device.
        return IsElsewhere(whole) ? new Place(root, root, Hidden: true) : Root(root);
    }

    private Place Root(string root)
    {
        if (!known.TryGetValue(root, out var place))
        {
            known[root] = place = Standing(root, root, mounted: false);
        }

        return place;
    }

    /// <summary>
    /// Puts the names of <paramref name="names"/> before the rest of a walk, the first on top, each <c>.</c> left out: the one
    /// way a walk of links takes what a path or a link says (<see cref="HeldLinkWalk"/> too).
    /// </summary>
    /// <param name="names">A path, or what a link says, without its root.</param>
    /// <param name="rest">What is still to be walked.</param>
    /// <returns>How many names were put.</returns>
    internal static int Put(string names, Stack<(string Name, string? Followed)> rest)
    {
        var put = 0;

        foreach (var name in names.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            if (name != Here)
            {
                rest.Push((name, null));
                put++;
            }
        }

        return put;
    }

    /// <summary>What a walk of the links along <paramref name="path"/> raises where they lead back to <paramref name="step"/>, a link still being followed.</summary>
    /// <param name="path">The path walked.</param>
    /// <param name="step">The link met again.</param>
    internal static IOException Cycle(string path, string step)
        => new LinkCycleException(path, step);
}
