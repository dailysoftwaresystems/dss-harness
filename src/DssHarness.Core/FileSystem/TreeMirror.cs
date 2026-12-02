using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.Git;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A mirror of a tree for a program that opens files by name to be asked over, as git is asked of a tree an isolated
/// agent works in (<see cref="Hold"/>): every entry of the tree is taken by handle and told by its inode, which cannot
/// change. A directory is made anew and entered; a regular file is hard-linked, so the mirror holds the very inode and
/// how it stands is the tree's own; a pipe, a socket or a device is linked and at once removed, left out and said
/// (<see cref="LeftOut"/>): an open of one waits for ever, and a device acts as it is opened. A link is made again only
/// where the walk by handles (<see cref="HeldLinkWalk"/>) finds the tree's to lead to a regular file, a directory or
/// nothing that is visible here, as git follows links to read <c>.gitattributes</c> and <c>.gitmodules</c>, by
/// <c>fopen</c>, though not <c>.gitignore</c>, which it opens following no link. The tree's own <c>.git</c> is never
/// mirrored: the mirror holds a link to the tree's real git directory, which the isolation seals. A <c>.git</c> file
/// below is kept as the tree has it where the repository it names is inside the tree, and left out where it names one out
/// of the tree, which nothing here verified.
/// </summary>
/// <remarks>
/// <para>
/// Made once for a tree and synced before each question (<see cref="Sync"/>): each entry the walk meets is taken once;
/// what the mirror already holds, told by the file's own identity, stands, and its changes are the mirror's by its inode;
/// what changed is taken again; what the tree no longer holds is removed. A directory found at the times of last write and
/// last change the last sync found it at is not walked into, nor listed: nothing was made, removed or renamed in it since.
/// So a sync costs as the tree's root and what changed below it. A directory changed within <see cref="Settled"/> of a sync
/// is walked again the next time whatever its times say, as a file system that keeps its times in a coarse grain could give
/// a change made as the directory was listed the time it had before.
/// </para>
/// <para>
/// The link moves the change time of every file it names, once (measured on ext4: all 3000, then all 20000). A program
/// that keeps each file's change time, as git does in its index, so reads each file again once: with git 2.43.0, 20000
/// files of 4000 bytes, a status went from 14 ms to about 200 ms after the links, and stayed there over an index no
/// question writes. So the mirror keeps a copy of the tree's index beside the tree (<see cref="TakeIndex"/>), for a question
/// to read instead of the tree's own: taken again where the tree's index changed, and said fresh for the owner to refresh
/// once in place (measured: one refresh 177 ms, a status over the refreshed copy 14 ms). Let go, the mirror is removed
/// whole (<see cref="Dispose"/>); what a crash left is removed before one is made anew (<see cref="Hold"/>). Linux and
/// macOS only, where an open can wait (<see cref="IHeldNative.WaitsOnOpens"/>).
/// </para>
/// </remarks>
internal sealed class TreeMirror : IDisposable
{
    /// <summary>What the work tree of the mirror is called in the mirror's own place.</summary>
    private const string Work = "tree";

    /// <summary>What the copy of the tree's index is called in the mirror's own place: the name git gives the index, as git names it there.</summary>
    private const string Index = "index";

    /// <summary>
    /// How long before a sync a directory's times must be for it to be stood, not walked into again: longer than any grain a
    /// file system keeps its times in (two seconds on FAT), so a change made as the directory was listed - which the system
    /// could give the very time it had before - is found the next time.
    /// </summary>
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(4);

    private readonly IHeldNative _native;
    private readonly HiddenPlaces _hidden;
    private readonly string _tree;
    private readonly string _gitDirectory;
    private readonly string _place;

    /// <summary>
    /// Each directory a sync walked into, by the directory it is in and its name in it, with the times the tree's directory
    /// was found at: not walked into again while they are those. A name the tree no longer holds under a directory walked
    /// into is dropped with it.
    /// </summary>
    private readonly Dictionary<string, Dictionary<string, (DateTime Written, DateTime Changed)>> _stood = new(StringComparer.Ordinal);

    /// <summary>How the tree's index stood, and which inode it was, when the copy was made or last found the same; null while none is.</summary>
    private (byte[] Identity, long Length, DateTime Written, DateTime Changed)? _taken;

    /// <summary>The hash of the tree's index's bytes the copy was made from, as they were before any refresh; null while none is.</summary>
    private byte[]? _takenHash;

    private TreeMirror(IHeldNative native, HiddenPlaces hidden, string tree, string gitDirectory, string place)
    {
        _native = native;
        _hidden = hidden;
        _tree = tree;
        _gitDirectory = gitDirectory;
        _place = place;
    }

    /// <summary>The mirror's own place: the work tree of the mirror (<see cref="Path"/>) in a directory named <c>tree</c> in it, the copy of the index beside it.</summary>
    public string Place => _place;

    /// <summary>The work tree of the mirror: the tree as the program asked over it is given it, in place of the tree.</summary>
    public string Path => System.IO.Path.Join(_place, Work);

    /// <summary>The copy of the tree's index, where the mirror keeps it (<see cref="TakeIndex"/>); nothing is there until one is taken.</summary>
    public string IndexPath => System.IO.Path.Join(_place, Index);

    /// <summary>
    /// What the last <see cref="Sync"/> left out of the mirror, by its path from the tree and why; nothing where all of the tree
    /// is in it. A name that is no UTF-8 is said by its bytes as the system gave them, escaped (<see cref="HeldName.Said"/>).
    /// </summary>
    public IReadOnlyList<LeftOutOf> LeftOut { get; private set; } = [];

    /// <summary>
    /// Makes the mirror of <paramref name="tree"/> in <paramref name="place"/>: what a crash left there, or an earlier
    /// mirror, removed whole first; then the place made, and in it the work tree's root, holding one link named <c>.git</c>
    /// to <paramref name="gitDirectory"/>, the tree's real git directory. Nothing of the tree is in it until <see cref="Sync"/>.
    /// </summary>
    /// <param name="native">How the directories held are acted on; this system's own, or what a test stands in for it.</param>
    /// <param name="hidden">What is hidden here, which a link leading into is left out for.</param>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="gitDirectory">Its real git directory, whole: the one the mirror's own <c>.git</c> leads to, and where its index is read for <see cref="TakeIndex"/>.</param>
    /// <param name="place">
    /// The mirror's own place, whole and below a root: on the tree's own file system, as every file is linked into it, and
    /// where the work cannot write - within the git directory the isolation seals.
    /// </param>
    /// <exception cref="ArgumentException">This system's opens wait on nothing, so no mirror is made; or <paramref name="place"/> is no whole path below a root.</exception>
    /// <exception cref="IOException">What was there could not be removed, or the place could not be made.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not remove what was there, or make the place.</exception>
    public static TreeMirror Hold(IHeldNative native, HiddenPlaces hidden, string tree, string gitDirectory, string place)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(gitDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        if (!native.WaitsOnOpens)
        {
            throw new ArgumentException("No mirror is made on this system: an open of a file waits on nothing here.", nameof(native));
        }

        if (!System.IO.Path.IsPathFullyQualified(place) || System.IO.Path.GetDirectoryName(place) is not { })
        {
            throw new ArgumentException($"'{place}' is no whole path below a root, and a mirror is made below one.", nameof(place));
        }

        Removed(native, place);

        using var own = HeldDirectory.Hold(native, System.IO.Path.GetDirectoryName(place)!, place, make: true);
        using var root = own.Below(Work, make: true);

        root.MakeLink(gitDirectory, GitFile.Name);

        return new TreeMirror(native, hidden, tree, gitDirectory, place);
    }

    /// <summary>
    /// The mirror's copy of the tree's index, for a question to read where it names it by <c>GIT_INDEX_FILE</c> instead of
    /// the tree's own: the tree's index read by its handle in the git directory, never by a path the work wrote. Compared
    /// first by how it stands - which inode, how long, its times - and, where that moved, by its bytes: a copy is made only
    /// where the bytes differ from those the copy was made from, so an index git rewrote with the same bytes is not copied
    /// again. A copy newly made is said fresh (<see cref="IndexCopy.Fresh"/>), for the owner to refresh once in place, as
    /// the link moved every file's change time; where the tree has no index, none is in the mirror, and git reads an empty
    /// one there as it would in the tree.
    /// </summary>
    /// <returns>The copy's path, and whether it was made now.</returns>
    /// <exception cref="IOException">The tree's index could not be read, or the copy not written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read the tree's index or write the copy.</exception>
    public IndexCopy TakeIndex()
    {
        using var git = HeldDirectory.Hold(_native, _gitDirectory, _gitDirectory, make: false);
        using var own = HeldDirectory.Hold(_native, _place, _place, make: false);

        if (git.StandingOf(Index) is not { } standing || git.IdentityOf(Index) is not { } identity)
        {
            // No index of the tree's, so none of the mirror's.
            Gone(own, Index);
            _taken = null;
            _takenHash = null;

            return new IndexCopy(IndexPath, Fresh: false);
        }

        if (_taken is { } taken && taken.Identity.AsSpan().SequenceEqual(identity) && standing.Length == taken.Length
            && standing.Written == taken.Written && standing.Changed == taken.Changed && own.KindOf(Index) == PathKind.File)
        {
            return new IndexCopy(IndexPath, Fresh: false);
        }

        byte[] bytes;

        using (var opened = git.OpenRead(Index))
        {
            using var whole = new MemoryStream();
            opened.CopyTo(whole);
            bytes = whole.ToArray();
        }

        var hash = System.Security.Cryptography.SHA256.HashData(bytes);
        var same = _takenHash is not null && _takenHash.AsSpan().SequenceEqual(hash) && own.KindOf(Index) == PathKind.File;

        if (!same)
        {
            own.Write(Index, stream => stream.Write(bytes));
            _takenHash = hash;
        }

        _taken = (identity, standing.Length, standing.Written, standing.Changed);

        return new IndexCopy(IndexPath, Fresh: !same);
    }

    /// <summary>
    /// Takes into the mirror what changed in the tree since the last sync, and removes what the tree no longer holds: the
    /// tree walked by handles, two directories held at a time (<see cref="HeldDirectory.WalkWhere"/>), a directory stood
    /// since the last sync passed by. What is left out is said (<see cref="LeftOut"/>), and the question asked over the
    /// mirror is asked of all else as the tree has it.
    /// </summary>
    /// <param name="cancellationToken">Stops the sync between entries; what was taken before stands.</param>
    /// <exception cref="IOException">The tree could not be listed, or an entry could not be taken or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list the tree or the mirror.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public void Sync(CancellationToken cancellationToken)
    {
        var left = new List<LeftOutOf>();

        // Before anything is listed: a directory found at times older than these by Settled cannot be given one of them again.
        var now = DateTime.UtcNow;

        // The walk takes the tree's root over and lets it go at its end; this lets it go again where the walk never began.
        using var real = HeldDirectory.Hold(_native, _tree, _tree, make: false);

        // The mirror's work tree, the tree as the program will be given it.
        using var mirror = HeldDirectory.Hold(_native, Path, Path, make: false);
        var named = real.FinalPath();
        var levels = new Stack<Level>();
        levels.Push(new Level(mirror, new HashSet<string>(StringComparer.Ordinal), string.Empty, null));

        try
        {
            foreach (var step in HeldDirectory.WalkWhere(real, Enters, cancellationToken))
            {
                var top = levels.Peek();

                switch (step.Kind)
                {
                    case HeldWalkKind.Entering:
                        top.Seen.Add(step.Entry.Name);
                        levels.Push(Enter(top, step.Child!, step.Entry.Name));
                        break;

                    case HeldWalkKind.Met:
                        top.Seen.Add(step.Entry.Name);

                        // A name that is no UTF-8 (HeldName.Bytes): no told name reaches it, so nothing is done through one to it -
                        // said, with its bytes as the system gave them, and a directory so named whole with what it holds.
                        if (step.Entry is { Told: false } untold)
                        {
                            left.Add(new LeftOutOf(System.IO.Path.Join(step.Relative, untold.Said), "a name that is no UTF-8, as the system gave it: taken nothing of it, as no name the system takes for it can be told"));
                            break;
                        }

                        // A directory passed by is the mirror's from the last sync; the tree's own .git is never mirrored.
                        if (step.Entry.Kind != PathKind.Directory && !(top.Relative.Length == 0 && step.Entry.Name == GitFile.Name))
                        {
                            Met(step.Directory, top.Mirror, step.Entry, step.Relative, System.IO.Path.Join(named, step.Relative), left);
                        }

                        break;

                    case HeldWalkKind.Left:
                        var done = levels.Pop();
                        Left(done, now);
                        done.Mirror.Dispose();
                        break;

                    case HeldWalkKind.Fell or HeldWalkKind.Unread:
                        // Gone since it was listed, a link or a file put in its place, or not to be listed: the mirror holds none
                        // of what it held under the name, and takes what stands there now as what that is. One that was entered
                        // and could not be listed was pushed at its entering, as the walk pushed none for it: let go here.
                        if (step.Kind == HeldWalkKind.Unread)
                        {
                            levels.Pop().Mirror.Dispose();
                        }

                        top = levels.Peek();
                        top.Seen.Add(step.Entry.Name);
                        Gone(top.Mirror, step.Entry.Name);

                        // Nothing is asked of the system through a name that is no UTF-8: said with its bytes, and left.
                        if (step.Entry is { Told: false } unnamed)
                        {
                            left.Add(new LeftOutOf(System.IO.Path.Join(step.Relative, unnamed.Said), $"a name that is no UTF-8, as the system gave it: a directory that could not be entered: {step.Why!.Message}"));
                            break;
                        }

                        switch (step.Directory.KindOf(step.Entry.Name))
                        {
                            case PathKind.File:
                                Filed(step.Directory, top.Mirror, step.Entry.Name, step.Relative, left);
                                break;

                            case PathKind.Link:
                                Linked(step.Directory, top.Mirror, step.Entry.Name, step.Relative, System.IO.Path.Join(named, step.Relative), left);
                                break;

                            case PathKind.Directory:
                                left.Add(new LeftOutOf(System.IO.Path.Join(step.Relative, step.Entry.Name), $"a directory that could not be entered: {step.Why!.Message}"));
                                break;
                        }

                        break;
                }
            }

            Left(levels.Pop(), now);
            LeftOut = left;
        }
        finally
        {
            // Where the sync was stopped or failed, the directories still in are let go; the root's by its own using.
            foreach (var level in levels)
            {
                if (level.Mirror != mirror)
                {
                    level.Mirror.Dispose();
                }
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Removed(_native, _place);

    /// <summary>
    /// Whether the walk enters the directory <paramref name="entry"/> of <paramref name="parent"/>: never the tree's own
    /// <c>.git</c>, never one whose name is no UTF-8 (<see cref="HeldName.Bytes"/>), which is said whole as the walk meets it;
    /// and not one found at the times the last sync found it at, which nothing was made, removed or renamed in since - unless
    /// it changed within <see cref="Settled"/> of that sync.
    /// </summary>
    private bool Enters(HeldDirectory parent, HeldName entry, string relative)
        => entry.Kind == PathKind.Directory
            && entry.Told
            && !(relative.Length == 0 && entry.Name == GitFile.Name)
            && !(_stood.TryGetValue(relative, out var known)
                && known.TryGetValue(entry.Name, out var found)
                && parent.StandingOf(entry.Name) is { } standing
                && standing.Written == found.Written
                && standing.Changed == found.Changed);

    /// <summary>
    /// The mirror's directory for one the walk enters: made where the mirror holds none under the name, whatever it holds
    /// there that is no directory removed first. What the mirror held in it from the last sync stands - each entry the tree
    /// still has is kept or taken again by what it is (<see cref="Filed"/>, <see cref="Linked"/>), and what the tree no
    /// longer has goes at the level's end (<see cref="Left"/>) - so a sync takes as much as changed in the directory, not
    /// as the directory holds. The tree's times of the directory are kept, to know it by then.
    /// </summary>
    private static Level Enter(Level top, HeldDirectory child, string name)
    {
        if (top.Mirror.KindOf(name) is not (PathKind.Directory or PathKind.None))
        {
            Gone(top.Mirror, name);
        }

        return new Level(top.Mirror.Below(name, make: true), new HashSet<string>(StringComparer.Ordinal), System.IO.Path.Join(top.Relative, name), child.Standing());
    }

    /// <summary>Takes the entry <paramref name="entry"/> the walk met, as what it is: a file linked, a link read and made again or left out.</summary>
    private void Met(HeldDirectory real, HeldDirectory mirror, HeldName entry, string relative, string named, List<LeftOutOf> left)
    {
        switch (entry.Kind)
        {
            case PathKind.Link:
                Linked(real, mirror, entry.Name, relative, named, left);
                break;

            case PathKind.File:
                Filed(real, mirror, entry.Name, relative, left);
                break;
        }
    }

    /// <summary>
    /// Links the file <paramref name="name"/> of the tree's directory into the mirror's, and keeps it only where what the
    /// link holds is a regular file: a pipe, a socket or a device is removed at once and said. What the mirror held under
    /// the name that is not this very file is removed first.
    /// </summary>
    private void Filed(HeldDirectory real, HeldDirectory mirror, string name, string relative, List<LeftOutOf> left)
    {
        byte[]? identity;

        try
        {
            identity = real.IdentityOf(name);
        }
        catch (FileNotFoundException)
        {
            // Gone since it was listed: nothing to take this time.
            return;
        }

        if (identity is null)
        {
            return;
        }

        if (mirror.IdentityOf(name) is { } kept && kept.AsSpan().SequenceEqual(identity))
        {
            // The very file is in the mirror already; its changes are the mirror's by its inode.
            return;
        }

        Gone(mirror, name);

        try
        {
            real.Link(name, mirror, name);
        }
        catch (IOException) when (real.StandingOf(name) is not { Regular: true })
        {
            // No regular file any more - a directory or a link put in its place since it was listed: taken as that the next time.
            return;
        }

        if (mirror.StandingOf(name) is not { Regular: true })
        {
            mirror.DeleteFile(name);
            left.Add(new LeftOutOf(System.IO.Path.Join(relative, name), "a pipe, a socket or a device, which an open would wait on or that would act as it is opened"));
            return;
        }

        if (name == GitFile.Name && !NamesRepositoryInside(real, mirror, name))
        {
            mirror.DeleteFile(name);
            left.Add(new LeftOutOf(System.IO.Path.Join(relative, name), "a .git file naming a git directory out of the tree"));
        }
    }

    /// <summary>
    /// Makes the link <paramref name="name"/> again in the mirror where the tree's leads to a regular file, a directory or
    /// nothing visible (<see cref="LeadsTo"/>), saying what the tree's says; else removes it from the mirror and says why.
    /// The same link already in the mirror stands.
    /// </summary>
    private void Linked(HeldDirectory real, HeldDirectory mirror, string name, string relative, string named, List<LeftOutOf> left)
    {
        LinkTarget? target;

        try
        {
            target = real.LinkOf(name);
        }
        catch (UnauthorizedAccessException)
        {
            // Not to be read: nothing can be taken of it this time.
            return;
        }

        if (target is null)
        {
            // No link there any more, since it was listed: taken as what there is the next time.
            return;
        }

        var why = target.Kind == LinkTargetKind.NoPlace ? "a link that says what is no path that can be followed" : LeadsTo(real, name, named);

        if (why is not null)
        {
            Gone(mirror, name);
            left.Add(new LeftOutOf(System.IO.Path.Join(relative, name), why));
            return;
        }

        if (mirror.LinkOf(name) is { } kept && kept == target)
        {
            return;
        }

        Gone(mirror, name);
        real.CopyLink(name, mirror, name);
    }

    /// <summary>
    /// Why the link <paramref name="name"/> of the tree's directory <paramref name="real"/> is left out of the mirror: null
    /// where the walk by handles finds it leads to a regular file, a directory or nothing that is visible here.
    /// </summary>
    private string? LeadsTo(HeldDirectory real, string name, string named)
    {
        try
        {
            using var reach = _hidden.ReachFrom(real, real.Path, named, name);

            if (reach.Hidden)
            {
                return "a link into a hidden place";
            }

            return reach.Kind == PathKind.File && reach.Standing() is not { Regular: true } ? "a link to a pipe, a socket or a device" : null;
        }
        catch (IOException ex)
        {
            return $"a link that cannot be followed: {ex.Message}";
        }
        catch (UnauthorizedAccessException)
        {
            return "a link whose target this process may not look up";
        }
    }

    /// <summary>
    /// Whether the <c>.git</c> file <paramref name="name"/> of the mirror's directory names a git directory inside the tree,
    /// read by its handle there as git reads it (<see cref="GitFile.Named(string, string)"/>): one out of the tree would
    /// have git read what nothing here verified.
    /// </summary>
    private bool NamesRepositoryInside(HeldDirectory real, HeldDirectory mirror, string name)
    {
        string? line;

        using (var opened = mirror.OpenRead(name))
        {
            using var reader = new StreamReader(opened);
            line = reader.ReadLine();
        }

        try
        {
            return GitFile.Named(line, real.Path) is { } repository && SpeltPath.Holds(_tree, repository, HeldDirectory.NamesCompared);
        }
        catch (IOException)
        {
            // It names nothing.
            return false;
        }
    }

    /// <summary>
    /// Once a directory's entries are all met: what the mirror holds that the tree no longer does is removed; the directory
    /// is stood by its times where it can be, else forgotten; and the directories stood under it that the tree no longer
    /// holds are forgotten with them.
    /// </summary>
    private void Left(Level level, DateTime now)
    {
        foreach (var entry in level.Mirror.Entries())
        {
            if (!level.Seen.Contains(entry.Name) && !(level.Relative.Length == 0 && entry.Name == GitFile.Name))
            {
                Gone(level.Mirror, entry.Name);
            }
        }

        if (level.Relative.Length > 0)
        {
            var above = System.IO.Path.GetDirectoryName(level.Relative) ?? string.Empty;
            var name = System.IO.Path.GetFileName(level.Relative);

            if (level.Stood is { } stood && stood.Written < now - Settled && stood.Changed < now - Settled)
            {
                Stood(above)[name] = (stood.Written, stood.Changed);
            }
            else if (_stood.TryGetValue(above, out var known))
            {
                known.Remove(name);
            }
        }

        if (_stood.TryGetValue(level.Relative, out var below))
        {
            foreach (var name in below.Keys.Where(name => !level.Seen.Contains(name)).ToList())
            {
                below.Remove(name);
            }

            if (below.Count == 0)
            {
                _stood.Remove(level.Relative);
            }
        }
    }

    /// <summary>The directories stood under the directory at <paramref name="relative"/> from the tree, by name: made where none is kept yet.</summary>
    private Dictionary<string, (DateTime Written, DateTime Changed)> Stood(string relative)
    {
        if (!_stood.TryGetValue(relative, out var known))
        {
            _stood[relative] = known = new(StringComparer.Ordinal);
        }

        return known;
    }

    /// <summary>Removes from <paramref name="mirror"/> whatever is held under <paramref name="name"/>, a link as itself and a directory whole.</summary>
    private static void Gone(HeldDirectory mirror, string name)
    {
        switch (mirror.KindOf(name))
        {
            case PathKind.Directory:
                mirror.DeleteDirectory(name);
                break;

            case PathKind.None:
                break;

            default:
                mirror.DeleteFile(name);
                break;
        }
    }

    /// <summary>Removes the mirror at <paramref name="place"/> whole where one is there: what a crash left, or a mirror let go.</summary>
    private static void Removed(IHeldNative native, string place)
    {
        var parent = System.IO.Path.GetDirectoryName(place)!;
        var name = System.IO.Path.GetFileName(place);

        using var held = HeldDirectory.Hold(native, parent, parent, make: false);

        // Whatever stands there under the mirror's name: the mirror's own directory, or what a crash left half-made.
        Gone(held, name);
    }

    /// <summary>One directory a sync is in: the mirror's, held; the names the tree has in it; its path from the tree; and the tree's own times of it.</summary>
    /// <param name="Mirror">The mirror's directory, held until the walk leaves it.</param>
    /// <param name="Seen">Each name the tree has in it, this sync.</param>
    /// <param name="Relative">Its path from the tree; empty for the root.</param>
    /// <param name="Stood">How the tree's directory stands, as found on entering it; null for the root.</param>
    private sealed record Level(HeldDirectory Mirror, HashSet<string> Seen, string Relative, HeldStanding? Stood);
}

/// <summary>What a sync left out of a mirror (<see cref="TreeMirror.LeftOut"/>).</summary>
/// <param name="Path">Its path from the tree.</param>
/// <param name="Why">Why it is left out, as a refusal says it.</param>
internal readonly record struct LeftOutOf(string Path, string Why);

/// <summary>The mirror's copy of the tree's index, as <see cref="TreeMirror.TakeIndex"/> leaves it.</summary>
/// <param name="Path">Where the copy is, in the mirror's own place.</param>
/// <param name="Fresh">Whether it was made now, its entries still holding how each file stood before the link moved its change time: for the owner to refresh once, in place.</param>
internal readonly record struct IndexCopy(string Path, bool Fresh);
