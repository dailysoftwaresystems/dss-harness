using DssHarness.Core.Platform;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The walk of the links along a path a name at a time, by handles (<see cref="HeldDirectory"/>): each directory on the way
/// held, each name opened in the one before it as itself, each link read as itself and followed as the system follows it,
/// and each step asked whether it is hidden - by its name before anything is opened, and by the name the system gives what
/// was opened. Where the walk ends, what it holds answers what is asked (<see cref="HeldReach"/>): so what a path is judged
/// to lead to is what is then asked of, by the very handle that was judged, and nothing put on the way since reaches
/// anything - a link to another machine among it, which is never followed to tell what it is.
/// </summary>
/// <remarks>
/// <para>
/// A link is followed as <see cref="LinkWalk"/> follows one, taking what a path and a link say the same way
/// (<see cref="LinkWalk.Put"/>): on Linux and macOS a name at a time from the directory the link is in, a <c>..</c> the
/// directory the one held stands in now; on Windows whole, by what it says alone, from the root. One it cannot follow is
/// no hidden place, which the system may still follow. One that says what is no path here it raises as the walk by paths
/// does (<see cref="LinkWalk.Nowhere"/>, the one owner); and so it raises one gone or no longer a link since it was
/// opened, which only a walk by handles meets, and one whose target its reader says this process may not read - which
/// the reader by paths says only where whether a link is there cannot be told, a step that walk takes for no link, as
/// this one finds nothing at a step in a directory it may not pass through. A link that is there whose target cannot be
/// read otherwise each walk raises as its reader does, naming the link.
/// </para>
/// <para>
/// One walk of a path for each question, each name opened once: what was asked before stands for nothing now. A link met
/// again on the way, through another that leads through it, is followed once - what it led to kept, held, until the walk's
/// handles are let go - so links that lead through each other however many times are followed as many times as there are
/// links. What is still to be walked is on a stack of its own.
/// </para>
/// </remarks>
internal abstract class HeldLinkWalk
{
    /// <summary>The name of the directory above.</summary>
    private const string Above = "..";

    /// <summary>Holds <paramref name="root"/>, the root of a path or of what a link says: the one place opened as it is.</summary>
    /// <param name="root">A root, whole.</param>
    /// <exception cref="IOException">It could not be held.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not hold it.</exception>
    protected abstract HeldDirectory HoldRoot(string root);

    /// <summary>
    /// Whether <paramref name="spelt"/> says a place that nothing is asked of, not even to make it whole, as another machine
    /// is: it is hidden, as it is spelt.
    /// </summary>
    /// <param name="spelt">A path, or what a link says, as it is spelt.</param>
    protected abstract bool IsElsewhere(string spelt);

    /// <summary><paramref name="spelt"/> made whole by what it says alone.</summary>
    /// <param name="spelt">A path, or what a link says, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole; null for the one this process is in.</param>
    protected abstract string Whole(string spelt, string? directory);

    /// <summary>Whether a step is hidden, told by its name alone, before anything is asked of it.</summary>
    /// <param name="step">The step, with no link on the way to it.</param>
    /// <param name="named">The step, in the directory above it as the system names that.</param>
    protected abstract bool Hides(string step, string named);

    /// <summary>Whether what the system names <paramref name="named"/> is hidden.</summary>
    /// <param name="named">A whole path, as the system names it.</param>
    protected abstract bool Holds(string named);

    /// <summary>Whether a file in the directory the system names <paramref name="directory"/> is told by the name the system gives it, as one beside a hidden file is.</summary>
    /// <param name="directory">A directory, as the system names it.</param>
    protected abstract bool NamedBeside(string directory);

    /// <summary>
    /// Where <paramref name="path"/> leads, held: from a hidden place on, as it is spelt, which is what is said of a path
    /// where nothing is, so nobody learns from it whether something is.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="itself">Whether what is at it is asked about, a link as itself, and not what that leads to.</param>
    /// <param name="telling">
    /// Told each link the walk follows, as <see cref="LinkWalk"/> tells it: once, as it ends following it, by where the link
    /// is and where it leads; none where nobody asks.
    /// </param>
    /// <exception cref="IOException">A link on the way could not be read or followed, or they lead round to each other.</exception>
    public HeldReach To(string path, bool itself, Action<string, string>? telling = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        var rest = new Stack<(string Name, string? Followed)>();
        var walk = new Walking(this, path, itself, rest, borrowed: null, telling);

        return walk.Run(walk.Begin(IsElsewhere(path) ? path : Whole(path, null)));
    }

    /// <summary>
    /// Where the entry <paramref name="name"/> of <paramref name="directory"/> leads, its links followed: the walk begun at a
    /// directory already held and judged, which this borrows and never lets go.
    /// </summary>
    /// <param name="directory">The directory, held.</param>
    /// <param name="path">Its path, as the walk reached it.</param>
    /// <param name="named">Its path, as the system names it.</param>
    /// <param name="name">One name in it.</param>
    /// <exception cref="IOException">A link on the way could not be read or followed, or they lead round to each other.</exception>
    public HeldReach From(HeldDirectory directory, string path, string named, string name)
    {
        ArgumentNullException.ThrowIfNull(directory);

        var rest = new Stack<(string Name, string? Followed)>();
        var walk = new Walking(this, Path.Join(path, name), itself: false, rest, borrowed: directory);

        rest.Push((name, null));
        walk.Names = 1;

        return walk.Run(new Place(path, named, Hidden: false, PathKind.Directory, directory));
    }

    /// <summary>Where the names so far led.</summary>
    /// <param name="Path">Where, with no link on the way.</param>
    /// <param name="Named">The same as the system names it, where the walk asked that.</param>
    /// <param name="Hidden">Whether that is in a hidden place, or beyond one.</param>
    /// <param name="Kind">What is there: nothing, a file, a directory, or a link asked about itself.</param>
    /// <param name="Directory">The directory there, held; null where none is, or it could not be held.</param>
    /// <param name="Parent">The directory the entry there is in, held; null at a root, or where it was not reached as an entry.</param>
    /// <param name="Name">The entry's name there.</param>
    private sealed record Place(string Path, string Named, bool Hidden, PathKind Kind, HeldDirectory? Directory = null, HeldDirectory? Parent = null, string? Name = null);

    /// <summary>
    /// One walk: what is still to be walked, the links being followed, and what each link followed led to, held; each link
    /// followed told to <paramref name="telling"/>, where something asks.
    /// </summary>
    private sealed class Walking(HeldLinkWalk walk, string path, bool itself, Stack<(string Name, string? Followed)> rest, HeldDirectory? borrowed, Action<string, string>? telling = null)
    {
        private readonly HashSet<string> _following = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Place> _known = new(StringComparer.Ordinal);
        private readonly HashSet<HeldDirectory> _kept = [];

        /// <summary>How many names are still to be walked, the marks of links being followed not among them.</summary>
        public int Names { get; set; }

        /// <summary>
        /// The root of <paramref name="whole"/>, as this system reads it (<see cref="PlatformPaths.Root"/>), the names below it
        /// put before the rest; one from a root its text cannot place is hidden whole, for nothing on it can be walked.
        /// </summary>
        public Place Begin(string whole)
        {
            if (PlatformPaths.Root(whole) is not { } root)
            {
                return new Place(whole, whole, Hidden: true, PathKind.None);
            }

            Names += LinkWalk.Put(whole[root.Length..], rest);

            // Asked of it whole too: a name alone can say a device.
            return walk.IsElsewhere(whole) ? new Place(root, root, Hidden: true, PathKind.None) : Root(root);
        }

        /// <summary>Walks from <paramref name="start"/> to where the rest leads, and what is held there.</summary>
        public HeldReach Run(Place start)
        {
            var at = start;

            try
            {
                while (!at.Hidden && rest.TryPop(out var next))
                {
                    if (next.Followed is { } followed)
                    {
                        _following.Remove(followed);
                        _known[followed] = at;
                        telling?.Invoke(followed, at.Path);
                        Keep(at.Directory);
                        Keep(at.Parent);
                        continue;
                    }

                    Names--;
                    at = Moved(at, next.Name == Above ? Up(at) : Step(at, next.Name));
                }

                var hidden = at.Hidden;
                var reach = new HeldReach(
                    hidden ? Path.Join([at.Path, .. rest.Where(one => one.Followed is null && one.Name != Above).Select(one => one.Name)]) : at.Path,
                    at.Named,
                    hidden,
                    hidden ? PathKind.None : at.Kind,
                    hidden ? null : at.Directory,
                    hidden ? null : at.Parent,
                    hidden ? null : at.Name,
                    [.. Owned(hidden ? null : at)]);

                if (hidden)
                {
                    Let(at.Directory);
                    Let(at.Parent);
                }

                return reach;
            }
            catch
            {
                Let(at.Directory);
                Let(at.Parent);

                foreach (var kept in _kept)
                {
                    kept.Dispose();
                }

                throw;
            }
        }

        /// <summary>Where the name <paramref name="name"/> leads from <paramref name="at"/>, the names a link there says put before the rest.</summary>
        private Place Step(Place at, string name)
        {
            var step = Path.Join(at.Path, name);
            var named = Path.Join(at.Named, name);

            // What is known of a link is where it leads, which is not what is asked of one asked about itself.
            var asked = itself && Names == 0;

            if (!asked && _known.TryGetValue(step, out var led))
            {
                return led;
            }

            // Asked of its name first: what is there is asked about only where that is not hidden.
            if (walk.Hides(step, named))
            {
                return new Place(step, named, Hidden: true, PathKind.None);
            }

            // Below what is no directory, or none that could be held, nothing is: the rest as it is spelt.
            if (at.Directory is not { } held)
            {
                return new Place(step, named, Hidden: false, PathKind.None);
            }

            HeldDirectory? below;
            PathKind kind;

            try
            {
                (below, kind) = held.Pass(name);
            }
            catch (UnauthorizedAccessException)
            {
                // There, but not to be passed through: what it is told by how it stands, and nothing below it.
                (below, kind) = (null, HeldStanding.KindOf(held.StandingOf(name)));
            }

            return kind switch
            {
                PathKind.Directory when below is not null => Entered(below, step, named, held, name),
                PathKind.Link => Linked(at, held, step, named, name, asked),
                PathKind.File => Filed(held, step, named, name),
                _ => new Place(step, named, walk.Holds(named), kind, Parent: held, Name: name),
            };
        }

        /// <summary>A directory entered, held, as the system names it - as it is spelt where the system names nothing.</summary>
        private Place Entered(HeldDirectory below, string step, string named, HeldDirectory parent, string name)
        {
            var told = NameOf(below.FinalPath, named);

            if (walk.Holds(told))
            {
                below.Dispose();
                return new Place(step, told, Hidden: true, PathKind.None);
            }

            return new Place(step, told, Hidden: false, PathKind.Directory, below, parent, name);
        }

        /// <summary>A file, as the system names it where one beside it is hidden, which a short name or another spelling can stand for.</summary>
        private Place Filed(HeldDirectory parent, string step, string named, string name)
        {
            var told = walk.NamedBeside(Path.GetDirectoryName(named) ?? named) ? NameOf(() => parent.NameOf(name), named) : named;

            return new Place(step, told, walk.Holds(told), PathKind.File, Parent: parent, Name: name);
        }

        /// <summary>A link: itself, where it is asked about; a volume mounted there, as the system names it; else followed.</summary>
        private Place Linked(Place at, HeldDirectory parent, string step, string named, string name, bool asked)
        {
            LinkTarget target;

            try
            {
                // Read as the walk spells it, as what it says from where it is is made whole from there: below a volume reached
                // by its number the directory held is spelt by that number, by which Windows takes nothing off a name. One no
                // longer there, or no longer a link, was put there since it was opened: where it leads cannot be told.
                target = parent.LinkOf(name, step) ?? new LinkTarget(step, LinkTargetKind.NoPlace);
            }
            catch (UnauthorizedAccessException)
            {
                // The system can still follow it, so where it leads is as unknown as where one this walk cannot follow does.
                target = new LinkTarget(step, LinkTargetKind.NoPlace);
            }

            if (target.Kind == LinkTargetKind.MountedVolume)
            {
                return Mounted(target, step, named, parent, name, asked);
            }

            if (asked)
            {
                return new Place(step, named, Hidden: false, PathKind.Link, Parent: parent, Name: name);
            }

            // One this walk cannot follow is no hidden place, which the system may follow: raised by the one owner of what
            // both walks raise at a link that says what is no path here, where a cycle is, so every directory held is let go.
            if (target.Kind == LinkTargetKind.NoPlace)
            {
                throw LinkWalk.Nowhere(step);
            }

            if (!_following.Add(step))
            {
                throw LinkWalk.Cycle(path, step);
            }

            rest.Push((string.Empty, step));

            if (OperatingSystem.IsWindows())
            {
                return Begin(walk.IsElsewhere(target.Path) ? target.Path : walk.Whole(target.Path, at.Path));
            }

            // A whole target begins again at its root - judged as the path asked about is (<see cref="Begin"/>): a device's is
            // nowhere, as a share's is on Windows. A relative one is walked on from the link's directory, each step judged.
            if (target.Kind == LinkTargetKind.Whole)
            {
                return Begin(target.Path);
            }

            Names += LinkWalk.Put(target.Path, rest);

            return at;
        }

        /// <summary>
        /// A volume mounted where a link says one by its number, which says nothing of where it is: its root held by that
        /// number and told by the name the system gives it - one the system does not name hidden - and the names the link
        /// says after it walked from there, as any link's are. Asked about itself, the link is what is asked of, told by where
        /// it leads, walked apart.
        /// </summary>
        private Place Mounted(LinkTarget target, string step, string named, HeldDirectory parent, string name, bool asked)
        {
            // What the link says starts with Windows' own \??\, which a path opened by Win32 spells \\?\; its root read as every
            // root is (PlatformPaths.Root), and one that names no volume by its number hidden, as nothing on it can be walked.
            var spelt = @"\\?\" + target.Path[4..];

            if (PlatformPaths.Root(spelt) is not { } root)
            {
                return new Place(step, named, Hidden: true, PathKind.None);
            }

            var volume = Volume(root, step, named);

            if (volume.Hidden)
            {
                return volume;
            }

            if (asked)
            {
                using var led = new Walking(walk, path, itself: false, new Stack<(string Name, string? Followed)>(), borrowed: null).Following(volume, spelt[root.Length..]);

                return led.Hidden
                    ? new Place(step, named, Hidden: true, PathKind.None)
                    : new Place(step, led.Named, Hidden: false, PathKind.Link, Parent: parent, Name: name);
            }

            if (!_following.Add(step))
            {
                Let(volume.Directory);
                throw LinkWalk.Cycle(path, step);
            }

            rest.Push((string.Empty, step));
            Names += LinkWalk.Put(spelt[root.Length..], rest);

            return volume;
        }

        /// <summary>Walks from <paramref name="start"/> through <paramref name="names"/>, and what is held where they lead.</summary>
        public HeldReach Following(Place start, string names)
        {
            Names += LinkWalk.Put(names, rest);

            return Run(start);
        }

        /// <summary>The root of a volume by its number, held, as the system names it; hidden as <paramref name="step"/> where it names nothing, or that is hidden.</summary>
        private Place Volume(string root, string step, string named)
        {
            HeldDirectory held;

            try
            {
                held = walk.HoldRoot(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new Place(step, named, Hidden: true, PathKind.None);
            }

            string told;

            try
            {
                told = held.FinalPath();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                held.Dispose();
                return new Place(step, named, Hidden: true, PathKind.None);
            }

            if (walk.Holds(told))
            {
                held.Dispose();
                return new Place(step, told, Hidden: true, PathKind.None);
            }

            return new Place(told, told, Hidden: false, PathKind.Directory, held);
        }

        /// <summary>The directory <paramref name="at"/> stands in, held, where it is a directory held; else where it is, as the system takes a <c>..</c> after what is no directory.</summary>
        private Place Up(Place at)
        {
            if (at.Directory is not { } held)
            {
                return at;
            }

            // Read from the root as every root is read (PlatformPaths.DirectoryAbove): at a root it stays.
            var above = PlatformPaths.DirectoryAbove(at.Path) ?? at.Path;
            var spelt = PlatformPaths.DirectoryAbove(at.Named) ?? at.Named;
            HeldDirectory up;

            try
            {
                up = held.Up();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // There, but not to be held: nothing below it is told.
                return new Place(above, spelt, walk.Holds(spelt), PathKind.Directory);
            }

            var told = NameOf(up.FinalPath, spelt);

            if (walk.Holds(told))
            {
                up.Dispose();
                return new Place(above, told, Hidden: true, PathKind.None);
            }

            return new Place(above, told, Hidden: false, PathKind.Directory, up);
        }

        /// <summary>A root, held, as the system names it; one that cannot be held has nothing below it.</summary>
        private Place Root(string root)
        {
            HeldDirectory held;

            try
            {
                held = walk.HoldRoot(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new Place(root, root, walk.Holds(root), PathKind.None);
            }

            var told = NameOf(held.FinalPath, root);

            if (walk.Holds(told))
            {
                held.Dispose();
                return new Place(root, told, Hidden: true, PathKind.None);
            }

            return new Place(root, told, Hidden: false, PathKind.Directory, held);
        }

        /// <summary>What <paramref name="name"/> says; <paramref name="spelt"/> where the system names nothing.</summary>
        private static string NameOf(Func<string> name, string spelt)
        {
            try
            {
                return name();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return spelt;
            }
        }

        /// <summary><paramref name="to"/>, the handles of <paramref name="from"/> it does not hold let go.</summary>
        private Place Moved(Place from, Place to)
        {
            foreach (var handle in new[] { from.Directory, from.Parent })
            {
                if (handle is not null && handle != to.Directory && handle != to.Parent)
                {
                    Let(handle);
                }
            }

            return to;
        }

        /// <summary>Keeps <paramref name="handle"/> for as long as the walk's handles are held, as what a link followed led to.</summary>
        private void Keep(HeldDirectory? handle)
        {
            if (handle is not null && handle != borrowed)
            {
                _kept.Add(handle);
            }
        }

        /// <summary>Lets <paramref name="handle"/> go, unless it is borrowed or kept.</summary>
        private void Let(HeldDirectory? handle)
        {
            if (handle is not null && handle != borrowed && !_kept.Contains(handle))
            {
                handle.Dispose();
            }
        }

        /// <summary>Every handle the walk still holds that is its own: what it kept, and what it ends at.</summary>
        private IEnumerable<HeldDirectory> Owned(Place? at)
            => _kept.Concat([at?.Directory, at?.Parent]).OfType<HeldDirectory>().Where(handle => handle != borrowed).Distinct();
    }
}

/// <summary>
/// Where a walk of a path led (<see cref="HeldLinkWalk"/>), and what it holds there: the directory reached, and the one the
/// entry reached is in, which answer what is asked of it. Lets every handle of the walk go once disposed.
/// </summary>
internal sealed class HeldReach : IDisposable
{
    private readonly IReadOnlyList<HeldDirectory> _owned;

    /// <summary>A reach, owning <paramref name="owned"/>.</summary>
    /// <param name="path">Where the path leads; from a hidden place on, as it is spelt.</param>
    /// <param name="named">The same as the system names it, where the walk asked that.</param>
    /// <param name="hidden">Whether it is in a hidden place, or beyond one.</param>
    /// <param name="kind">What is there: nothing - so where it is hidden - a file, a directory, or a link asked about itself.</param>
    /// <param name="directory">The directory there, held; null where none is, or it could not be held.</param>
    /// <param name="parent">The directory the entry there is in, held; null at a root.</param>
    /// <param name="name">The entry's name there.</param>
    /// <param name="owned">Every handle the reach lets go once disposed.</param>
    public HeldReach(string path, string named, bool hidden, PathKind kind, HeldDirectory? directory, HeldDirectory? parent, string? name, IReadOnlyList<HeldDirectory> owned)
    {
        Path = path;
        Named = named;
        Hidden = hidden;
        Kind = kind;
        Directory = directory;
        Parent = parent;
        Name = name;
        _owned = owned;
    }

    /// <summary>Where the path leads, with no link on the way; from a hidden place on, as it is spelt.</summary>
    public string Path { get; }

    /// <summary>The same as the system names it, where the walk asked that.</summary>
    public string Named { get; }

    /// <summary>Whether it is in a hidden place, or beyond one.</summary>
    public bool Hidden { get; }

    /// <summary>What is there: nothing - so where it is hidden - a file, a directory, or a link asked about itself.</summary>
    public PathKind Kind { get; }

    /// <summary>The directory there, held; null where none is, or it could not be held.</summary>
    public HeldDirectory? Directory { get; }

    /// <summary>The directory the entry there is in, held; null at a root, or where the walk did not reach it as an entry.</summary>
    public HeldDirectory? Parent { get; }

    /// <summary>The entry's name in <see cref="Parent"/>.</summary>
    public string? Name { get; }

    /// <summary>
    /// How what is there stands itself, a link as the link, read by what holds it: the entry in the directory it is in, or a
    /// directory reached as no entry by its own handle; null where nothing is there, or it is hidden.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="IOException">It could not be looked up.</exception>
    public HeldStanding? Standing()
        => Hidden || Kind == PathKind.None ? null
            : Parent is { } parent && Name is { } name ? parent.StandingOf(name)
            : Directory?.Standing();

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var handle in _owned)
        {
            handle.Dispose();
        }
    }
}
