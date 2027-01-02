using System.Globalization;
using System.Text;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The way back from a mirror to its tree: what a command that writes the tree or its git directory did to the mirror's
/// work tree and to the mirror of the git directory, carried to the tree and to the git directory themselves through held
/// directories (<see cref="SyncBack"/>), journaled before its first write and finished at the next hold of the mirror where
/// it was stopped part way (<see cref="Finished"/>).
/// </summary>
internal sealed partial class TreeMirror
{
    /// <summary>The journal of a sync back under way, in the mirror's place: its plan, written whole before its first write.</summary>
    internal const string Journal = "sync-back";

    /// <summary>The pathspecs a command over the mirror is given to leave out what the mirror leaves out, in the mirror's place.</summary>
    private const string PathspecFile = "pathspecs";

    /// <summary>Why what git did to a file the tool made is not carried to the tree, as a sync back says it.</summary>
    private const string MadeNotCarried = "a file the tool made in the mirror, in place of the work's, which git rewrote or removed: the tree's is left as it is";

    /// <summary>What git names the lock it takes on a file of its git directory: the file's name and this.</summary>
    private const string LockSuffix = ".lock";

    /// <summary>Why a link git made in the mirror of a git directory is not carried, as a sync back says it.</summary>
    private const string GitLinkNotCarried = "a link git made in the mirror of the git directory, which the tool carries none of: the git directory's is left as it is";

    /// <summary>Why a reflog git wrote is not carried where a ref's step was not, as a sync back says it.</summary>
    private const string ReflogNotCarried = "a reflog git wrote beside a ref the way back did not carry, which would record a move the git directory never made: the git directory's is left as it is";

    /// <summary>A listing of no directory: the work tree's, where it is not listed.</summary>
    private static readonly IReadOnlyDictionary<string, ListedDirectory> NoDirectories = new Dictionary<string, ListedDirectory>(StringComparer.Ordinal);

    /// <summary>The entries of a directory one listing holds and the other does not: one git made, or removed.</summary>
    private static readonly IReadOnlyDictionary<string, MirrorEntry> NoEntries = new Dictionary<string, MirrorEntry>(StringComparer.Ordinal);

    /// <summary>
    /// What the sync back a crash left part way did not carry to the tree, each by its path and why: finished when the
    /// mirror was held (<see cref="Hold"/>), before what the crash left was removed; empty where none was pending.
    /// </summary>
    public IReadOnlyList<LeftOutOf> Finished { get; private init; } = [];

    /// <summary>
    /// Each entry the mirror leaves out (<see cref="LeftOut"/>), by its path from the tree's root as bytes, names that are no
    /// UTF-8 by the bytes the system gave them: what names it to git exactly, in a file of pathspecs (<see cref="Pathspecs"/>).
    /// None inside a git directory the mirror holds (<see cref="Nameable"/>).
    /// </summary>
    internal IEnumerable<byte[]> LeftOutPaths() => Nameable().Select(one => one.Bytes);

    /// <summary>
    /// Each entry the mirror leaves out that git can name (<see cref="Nameable"/>), by its path as said and why: what a command
    /// that stages from the work tree is weighed against (<see cref="GitMirrors.Staged"/>).
    /// </summary>
    internal IReadOnlyList<LeftOutOf> LeftOutNamed => [.. Nameable().Select(one => one.Said)];

    /// <summary>
    /// Each entry of the mirror's work tree the mirror leaves out that git can name, by its path's bytes and as said
    /// (<see cref="LeftOut"/>), and why: every one but those inside a git directory the mirror holds - a <c>.git</c> directory
    /// below the root, or the tree's own git directories, mirrored apart - which is no path git tracks, stages or names, as
    /// git refuses every path through a <c>.git</c>. A <c>.git</c> left out itself is one: it is what tells git a submodule is
    /// there; and a linked worktree inside the tree is one whole (<see cref="StandIn"/>). Walked on a stack of its own, never a recursion.
    /// </summary>
    private IEnumerable<(byte[] Bytes, LeftOutOf Said)> Nameable()
    {
        var pending = new Stack<(byte[] Prefix, string Said, Known Known)>();
        pending.Push(([], string.Empty, _known));

        while (pending.TryPop(out var at))
        {
            // Another tree, of this repository or of another, none of whose files the index holds: nothing of it is this one's to stage.
            if (_stoodIn.Contains(at.Said))
            {
                yield return (at.Prefix, new LeftOutOf(at.Said, _gitMirrored ? OthersOut : GitFileOut));
                continue;
            }

            foreach (var (name, why) in at.Known.LeftOut)
            {
                yield return (Joined(at.Prefix, at.Known.Untold.TryGetValue(name, out var bytes) ? bytes : Encoding.UTF8.GetBytes(name)), new LeftOutOf(BackRoots.Below(at.Said, name), why));
            }

            foreach (var (name, below) in at.Known.Below.Where(pair => !Names.Equals(pair.Key, GitFile.Name)))
            {
                pending.Push((Joined(at.Prefix, Encoding.UTF8.GetBytes(name)), BackRoots.Below(at.Said, name), below));
            }
        }
    }

    /// <summary>
    /// Writes the file of pathspecs that gives a command over the mirror every path of the tree, from any directory of it
    /// (<c>:(top)</c>), but those the mirror leaves out (<see cref="LeftOutPaths"/>), each by its bytes as a name and never a
    /// pattern (<c>:(top,literal,exclude)</c>), each ended by a NUL - as git reads <c>--pathspec-from-file</c> with
    /// <c>--pathspec-file-nul</c>, where no name needs quoting and none is too long for a command line. Measured with git
    /// 2.56.0.windows.4: <c>git add -A -- ':(top)' ':(top,literal,exclude)a?b'</c> stages <c>axb</c> and leaves <c>a?b</c>,
    /// as git matches a pathspec literally first and then as a glob. A <c>.git</c> left out is not named: git stages none, leaves
    /// a submodule whose <c>.git</c> is not there as the index holds it, and refuses whole a command given a pathspec into one.
    /// </summary>
    /// <returns>The file, whole.</returns>
    /// <exception cref="IOException">It could not be written.</exception>
    internal string Pathspecs()
    {
        using var own = HeldDirectory.Hold(_native, _place, _place, make: false);

        own.Write(PathspecFile, stream =>
        {
            stream.Write(":(top)\0"u8);

            foreach (var path in LeftOutPaths().Where(path => !path.AsSpan().EndsWith("/.git"u8)))
            {
                stream.Write(":(top,literal,exclude)"u8);
                stream.Write(path);
                stream.WriteByte(0);
            }
        }, waits: false);

        return System.IO.Path.Join(_place, PathspecFile);
    }

    /// <summary>
    /// Forgets what the syncs knew of each directory of the mirror of the git directory - and of the mirror's work tree, where
    /// <paramref name="tree"/> says - and what the listings found in each, so the next syncs and listings read every one:
    /// they were written by another than the sync, at places it cannot tell.
    /// </summary>
    /// <param name="tree">Whether what was known of the mirror's work tree is forgotten too.</param>
    internal void Forget(bool tree = true)
    {
        if (tree)
        {
            _known = new Known();
            _listedTree = null;
        }

        _knownGit = new Known();
        _listedGit = null;
    }

    /// <summary>What a sync back applies its steps to: the tree and the mirror's work tree, the common directory and its mirror.</summary>
    private BackRoots Roots => new(_tree, Path, _commonDirectory, GitPath) { Anchor = _anchor };

    /// <summary>
    /// What the mirror holds now, by handles: the mirror's work tree where <paramref name="tree"/> asks, and the mirror of the
    /// common directory always - each directory with how it stood (<see cref="ListedDirectory"/>), and each entry by its path
    /// from its root, what it is, what tells it from every other file (its device and inode), and for a file of a git
    /// directory git locks to write, which the mirror links, that with its length and time (<see cref="MirrorEntry.Weighed"/>),
    /// looked at again at every listing (<see cref="StillWeighed"/>). What told the tree's
    /// or the git directory's own file from every other as the mirror took it is the syncs' record, asked of what changed
    /// alone (<see cref="Expected"/>), and so is whether the tool made a file (<see cref="Known.Made"/>). The work tree's own
    /// <c>.git</c> link, what a git directory's walk passes or leaves out (<see cref="GitListed"/>) and every lock git took
    /// there are kept apart (<see cref="ListedDirectory.Others"/>): never carried, but a change among them a change of their
    /// directory. A name that is no UTF-8 is listed by its bytes, as the system gave them, and a directory so named entered by
    /// them (<see cref="HeldName.Bytes"/>): git can make one in a work tree, and the sync back carries it to the tree by them.
    /// A directory found at the very times the last listing found it at, settled before that one read it, is taken as that
    /// one found it, unread, only the directories in it entered - as a sync stands a directory (<see cref="Sync"/>): so a
    /// listing costs as the directories and what changed in them, never as every entry. The baseline a command that writes
    /// the tree or its git directory over the mirror is weighed against (<see cref="SyncBack"/>).
    /// </summary>
    /// <param name="cancellationToken">Stops the listing between entries.</param>
    /// <param name="tree">Whether the mirror's work tree is listed: false for a command that opens no name of it, which is not synced for it.</param>
    /// <exception cref="IOException">A directory of the mirror could not be held or listed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal MirrorListing Listed(CancellationToken cancellationToken, bool tree = true)
    {
        // Before anything is read: a directory found at times older than these by Settled cannot be given one of them again.
        var at = DateTime.UtcNow;

        if (tree)
        {
            _listedTree = ListedOf(Path, _listedTree, (relative, entry) => !(Names.Equals(entry.Name, GitFile.Name) && (relative.Length == 0 || _stoodIn.Contains(PathContainment.Forward(relative)))), git: false, at, cancellationToken);
        }

        _listedGit = ListedOf(GitPath, _listedGit, GitListed, git: true, at, cancellationToken);

        return new MirrorListing(tree ? _listedTree! : NoDirectories, _listedGit, tree);
    }

    /// <summary>
    /// Whether the entry <paramref name="entry"/> of the mirror of the common directory, in its directory at
    /// <paramref name="relative"/>, is one a sync back weighs: a told name, which every file of git's has, never one the walk
    /// of a git directory passes in silence (<see cref="Passed"/>) or leaves out of one the work writes, never a lock git took
    /// - each the git's own while it runs, carried by none.
    /// </summary>
    private bool GitListed(string relative, HeldName entry)
    {
        var inGit = PathContainment.Forward(relative);

        return entry.Told
            && !Passed(inGit, entry.Name, _gitMirrored)
            && !(inGit.Length == 0 && _gitMirrored && GitDirectoryOut(entry.Name) is not null)
            && !entry.Name.EndsWith(LockSuffix, StringComparison.Ordinal);
    }

    /// <summary>
    /// The listing of the mirror's directory <paramref name="root"/> (<see cref="Listed"/>): each directory of it by its key -
    /// empty for the root - with each entry <paramref name="held"/> keeps, given the path of the directory it is in from the
    /// root and the entry, and every other apart. A directory <paramref name="before"/> found at the very times it stands at
    /// now, settled then (<see cref="ListedDirectory.Stands"/>), is taken again as found: nothing was made, removed or
    /// renamed in it since, and no file it weighed moved (<see cref="StillWeighed"/>). Every other is read, and weighed
    /// settled or not by <paramref name="at"/>. Of a git directory's (<paramref name="git"/>), each file git locks to write
    /// that the mirror links is weighed with how it stood (<see cref="Weighed(byte[], long, DateTime)"/>), as the way back
    /// weighs the git directory's file then (<see cref="AsAtBaseline"/>).
    /// </summary>
    private Dictionary<string, ListedDirectory> ListedOf(string root, IReadOnlyDictionary<string, ListedDirectory>? before, Func<string, HeldName, bool> held, bool git, DateTime at, CancellationToken cancellationToken)
    {
        // Keyed as spelt, whatever the system takes for one: an entry git renamed to another letter case is a name gone and one
        // made, carried as a removal and a making - on a file system that takes one case for another, as macOS's and
        // Windows' do, the very file under its new spelling - never one entry that stood.
        var listing = new Dictionary<string, ListedDirectory>(StringComparer.Ordinal);
        var top = HeldDirectory.Hold(_native, root, root, make: false);
        ListedDirectory first;

        try
        {
            // The root is read at every listing, as a walk lists the directory it begins at.
            var standing = top.Standing();
            first = new ListedDirectory(top.Identity(), standing, Settles(standing, at));
        }
        catch
        {
            top.Dispose();
            throw;
        }

        listing[string.Empty] = first;

        // Each directory entered: the bytes of its path, whether every name on the way to it is told, its listing, and whether
        // that is the last listing's, taken again unread - whose directories alone the walk is given.
        var levels = new Stack<(byte[] Bytes, bool Told, ListedDirectory Listed, bool Again)>();
        levels.Push(([], true, first, false));

        foreach (var step in HeldDirectory.WalkWhere(
            top,
            (_, entry, relative) => entry.Kind == PathKind.Directory && held(relative, entry),
            _ => levels.Peek().Again ? levels.Peek().Listed.Directories : null,
            cancellationToken))
        {
            var (prefix, toldOnTheWay, listed, again) = levels.Peek();

            // Parted by '/' on every system, as every step of the way back reads a path (InNestedGit, Carried, Depth).
            var said = step.Relative.Length == 0 ? step.Entry.Said : PathContainment.Forward(step.Relative) + "/" + step.Entry.Said;
            var bytes = Joined(prefix, step.Entry.Bytes ?? Encoding.UTF8.GetBytes(step.Entry.Name));
            var told = toldOnTheWay && step.Entry.Told;
            var key = Keyed(said, told);

            switch (step.Kind)
            {
                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    throw new IOException($"the mirror's '{said}' could not be listed: {step.Why?.Message}", step.Why);

                case HeldWalkKind.Left:
                    levels.Pop();
                    break;

                case HeldWalkKind.Entering:
                    var child = step.Child!;
                    var identity = child.Identity();
                    var standing = child.Standing();
                    var found = before?.GetValueOrDefault(key);
                    var taken = found is not null && found.Stands(identity, standing) && StillWeighed(found, child);

                    // What a directory taken again holds is as found: only one read is written.
                    if (!again)
                    {
                        listed.Entries[key] = new MirrorEntry(PathKind.Directory, identity, null, bytes);
                        listed.Directories.Add(step.Entry);
                    }

                    var below = taken ? found! : new ListedDirectory(identity, standing, Settles(standing, at));
                    listing[key] = below;
                    levels.Push((bytes, told, below, taken));
                    break;

                default:
                    // Nothing but directories is met in one taken again.
                    if (again)
                    {
                        break;
                    }

                    var entry = new MirrorEntry(step.Entry.Kind, step.Directory.IdentityOf(step.Entry), null, bytes);

                    // What is no entry the way back weighs - the work tree's own .git link, what a git directory's walk passes
                    // or leaves out, a lock git took - kept apart: a change among them is a change of the directory all the same.
                    if (!held(step.Relative, step.Entry))
                    {
                        listed.Others[key] = entry;
                        break;
                    }

                    // A file git locks to write that the mirror links, the git directory's own inode: weighed with how it stands.
                    // One git writes in place is the mirror's copy, weighed by the record of it (CopiedFrom).
                    if (git && told && entry.Kind == PathKind.File && Carried(said) is GitCarried.Locked && !WrittenInPlace(said)
                        && step.Directory.StandingOf(step.Entry.Name) is { } stood)
                    {
                        entry = entry with { Weighed = Weighed(entry.Identity, stood.Length, stood.Written) };
                        listed.Weighs.Add(key);
                    }

                    listed.Entries[key] = entry;
                    break;
            }
        }

        return listing;
    }

    /// <summary>Whether a directory standing as <paramref name="standing"/>, read at <paramref name="at"/>, was settled then: its times older than any a change since could be given (<see cref="Settled"/>).</summary>
    private static bool Settles(HeldStanding standing, DateTime at) => standing.Written < at - Settled && standing.Changed < at - Settled;

    /// <summary>
    /// Whether every file of <paramref name="found"/> weighed with how it stood (<see cref="ListedDirectory.Weighs"/>) still
    /// stands at that length and time in <paramref name="directory"/>, the directory it lists: one written in place since -
    /// the git directory's own inode, which the mirror links, by anything of the work's - moves no time of its directory, so
    /// the directory is read again, and the way back weighs the file against how it stood before the command, never before
    /// an earlier one. A look at each such file alone, none of its bytes.
    /// </summary>
    private static bool StillWeighed(ListedDirectory found, HeldDirectory directory)
        => found.Weighs.All(key => found.Entries[key] is var entry
            && directory.StandingOf(key[(key.LastIndexOf('/') + 1)..]) is { } stood
            && Same(Weighed(entry.Identity, stood.Length, stood.Written), entry.Weighed));

    /// <summary>
    /// The key of an entry of a listing: its path as said, where every name on the way is told; else the same after a NUL,
    /// which no told path holds, so a name that is no UTF-8, said by its bytes escaped (<see cref="HeldName.Said"/>), is
    /// never taken for a told one that reads alike.
    /// </summary>
    private static string Keyed(string said, bool told) => told ? said : "\0" + said;

    /// <summary>The path a listing's key says (<see cref="Keyed"/>).</summary>
    private static string Unkeyed(string key) => key.StartsWith('\0') ? key[1..] : key;

    /// <summary>A path's bytes, a name's bytes after it, parted by <c>/</c>.</summary>
    private static byte[] Joined(byte[] prefix, byte[] name) => prefix.Length == 0 ? name : [.. prefix, (byte)'/', .. name];

    /// <summary>
    /// Carries to the tree and to its git directory what a command did to the mirror since <paramref name="baseline"/> was
    /// listed: the mirror listed again, the directories whose entries differ found (<see cref="Changes"/>) and those weighed
    /// alone - the work tree's (<see cref="Planned"/>) where the baseline lists it, and the git directory's
    /// (<see cref="PlannedGit"/>) - the plan journaled whole in the mirror's place before the first write, each step applied
    /// through held directories (<see cref="Applied"/>), and the journal removed. A step whose entry the work changed since the
    /// baseline - or whose name the mirror left out, which the tree holds as something git never saw - is not applied,
    /// nothing else changed for it, and said; and so is one of the git directory whose lock git's own protocol finds taken.
    /// Linear in the directories and in what changed; never stopped part way once begun but by a crash, which the next hold
    /// of the mirror finishes (<see cref="Finished"/>). Each directory git changed is listed again at the next sync
    /// (<see cref="Unstood"/>), as git wrote the mirror's whatever was carried, and a directory stood by the real one's times
    /// would else keep git's writes as the real one's; what the syncs knew of every other directory, and every copy that
    /// stands on both sides, is kept - so a fold of many writers reads and copies the git directory once, and a writer that
    /// lists no work tree leaves all that was known of it. Where it fails, what the syncs knew of all it listed is forgotten
    /// (<see cref="Forget"/>), as what git changed is no longer told.
    /// </summary>
    /// <param name="baseline">The mirror as it was listed before the command, with what the syncs knew then: no sync comes between.</param>
    /// <returns>Each entry not applied, by its path and why.</returns>
    /// <exception cref="IOException">The mirror could not be listed again, or the journal not written: nothing was applied.</exception>
    internal IReadOnlyList<LeftOutOf> SyncBack(MirrorListing baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);

        try
        {
            var at = DateTime.UtcNow;

            // A copy git wrote in place is made a file of its own first, so the listing weighs it as git's write.
            if (baseline.HasTree)
            {
                Rewritten(Path, _known, at);
            }

            Rewritten(GitPath, _knownGit, at);

            var now = Listed(CancellationToken.None, baseline.HasTree);
            var treeChanges = baseline.HasTree ? Changes(baseline.Tree, now.Tree) : new List<DirectoryChange>();
            var gitChanges = Changes(baseline.Git, now.Git);
            var links = new List<LeftOutOf>();
            var treeLinks = new List<LeftOutOf>();
            var made = new SortedSet<string>(StringComparer.Ordinal);
            var gitMade = new SortedSet<string>(StringComparer.Ordinal);
            List<BackStep> steps = [.. Planned(treeChanges, _known, treeLinks, made), .. PlannedGit(gitChanges, _knownGit, links, gitMade)];

            // A file the tool made that git rewrote or removed is the tool's, never carried, and said.
            var roots = Roots;
            List<LeftOutOf> left =
            [
                .. made.Select(path => new LeftOutOf(path, MadeNotCarried)),
                .. gitMade.Select(path => new LeftOutOf(roots.SaidInGit(path), MadeNotCarried)),
                .. links.OrderBy(one => one.Path, StringComparer.Ordinal).Select(one => one with { Path = roots.SaidInGit(one.Path) }),
                .. treeLinks.OrderBy(one => one.Path, StringComparer.Ordinal),
            ];

            if (steps.Count > 0)
            {
                using (var own = HeldDirectory.Hold(_native, _place, _place, make: false))
                {
                    // Durable before the first step: a machine that stops part way finds the journal of what it began.
                    own.Write(Journal, stream => Journaled(stream, steps), durable: true, waits: false);
                }

                left.AddRange(AppliedAll(_native, Roots, steps));

                using (var own = HeldDirectory.Hold(_native, _place, _place, make: false))
                {
                    own.DeleteFile(Journal);
                }
            }

            Unstood(_known, treeChanges);
            Unstood(_knownGit, gitChanges);

            return left;
        }
        catch
        {
            Forget(tree: baseline.HasTree);
            throw;
        }
    }

    /// <summary>
    /// Each directory whose entries differ between <paramref name="baseline"/> and <paramref name="now"/> - one only either
    /// holds among them - by its key, in order, with what each found in it: what the command changed, and all a sync back
    /// weighs. A directory the second listing took again unread holds what it held (<see cref="ListedDirectory.Holds"/>);
    /// one read again is weighed entry by entry, those kept apart among them. Linear in the directories, and in the entries
    /// of those read again.
    /// </summary>
    private static List<DirectoryChange> Changes(IReadOnlyDictionary<string, ListedDirectory> baseline, IReadOnlyDictionary<string, ListedDirectory> now)
    {
        var changes = new List<DirectoryChange>();

        foreach (var (key, stands) in now)
        {
            if (!baseline.TryGetValue(key, out var was))
            {
                changes.Add(new DirectoryChange(key, NoEntries, stands.Entries));
            }
            else if (!was.Holds(stands))
            {
                changes.Add(new DirectoryChange(key, was.Entries, stands.Entries));
            }
        }

        foreach (var (key, was) in baseline)
        {
            if (!now.ContainsKey(key))
            {
                changes.Add(new DirectoryChange(key, was.Entries, NoEntries));
            }
        }

        changes.Sort((one, other) => string.CompareOrdinal(one.Key, other.Key));

        return changes;
    }

    /// <summary>
    /// Makes each directory of <paramref name="changes"/> the syncs record in <paramref name="known"/> one the next sync lists
    /// whatever the real one's times: git changed the mirror's, and the real one may not have changed with it. Every other
    /// stands as the syncs knew it.
    /// </summary>
    private static void Unstood(Known known, IEnumerable<DirectoryChange> changes)
    {
        foreach (var change in changes)
        {
            if (!change.Key.StartsWith('\0') && KnownOf(known, change.Key) is { } record)
            {
                record.Stood = null;
            }
        }
    }

    /// <summary>Whether the entry at <paramref name="key"/>, as <paramref name="entry"/> is, is a file the tool made (<see cref="Known.Made"/>): never carried back, and what git did to it said.</summary>
    private static bool Made(Known known, string key, MirrorEntry entry)
        => entry.Kind != PathKind.Directory && !key.StartsWith('\0') && IsMade(known, key);

    /// <summary>
    /// The steps that carry each directory that changed (<paramref name="changes"/>) as it is now to the tree, weighed against
    /// what it held at the baseline: removals first, the deepest first - an entry git removed, or one whose kind it changed - then what git made, the shallowest first - a
    /// directory, a regular file of another inode or none before, a link - so a directory is emptied before it is removed
    /// and made before anything goes into it. A regular file of the same inode is none: git wrote it through its link, or did
    /// not touch it. Each says what the tree held at the baseline, so a step is applied only where the tree still does. What
    /// git made inside a git directory the work tree holds - the repository an init made in the mirror - is carried last, as a
    /// git directory's is, by git's own lock protocol (<see cref="InNestedGit"/>): its directories, the shallowest first, what
    /// git writes once, then every other file through its lock; a link git made there, which it writes none of, not at all,
    /// said in <paramref name="links"/>. A file the tool made that git rewrote or removed is put in <paramref name="toolMade"/>
    /// instead, never carried. Only the directories that changed are weighed (<see cref="Changes"/>), each entry's expected
    /// identity asked of the syncs' record, <paramref name="known"/>, for what changed alone (<see cref="Expected"/>).
    /// </summary>
    private static List<BackStep> Planned(IReadOnlyList<DirectoryChange> changes, Known known, List<LeftOutOf> links, SortedSet<string> toolMade)
    {
        var removed = new List<BackStep>();
        var made = new List<BackStep>();
        var nestedDirectories = new List<BackStep>();
        var nestedOnce = new List<BackStep>();
        var nestedLocked = new List<BackStep>();

        foreach (var (_, baseline, now) in changes)
        {
            foreach (var (key, was) in baseline)
            {
                if (now.TryGetValue(key, out var stands) && stands.Kind == was.Kind)
                {
                    continue;
                }

                if (Made(known, key, was))
                {
                    toolMade.Add(Unkeyed(key));
                    continue;
                }

                removed.Add(new BackStep(BackAct.Remove, Unkeyed(key), was.Bytes, was.Kind, Expected(known, key, was, git: false), null));
            }

            foreach (var (key, stands) in now)
            {
                var had = baseline.TryGetValue(key, out var was) && was.Kind == stands.Kind;
                var path = Unkeyed(key);

                if (had && (stands.Kind == PathKind.Directory || Same(was.Identity, stands.Identity)))
                {
                    continue;
                }

                if (Made(known, key, stands))
                {
                    toolMade.Add(path);
                    continue;
                }

                var expected = had ? Expected(known, key, was, git: false) : null;

                if (InNestedGit(path) is { } inGit)
                {
                    switch (stands.Kind)
                    {
                        case PathKind.Directory when !had:
                            nestedDirectories.Add(new BackStep(BackAct.NestedGitMake, path, stands.Bytes, PathKind.None, null, null));
                            break;

                        case PathKind.File when Carried(inGit) == GitCarried.Once:
                            nestedOnce.Add(new BackStep(BackAct.NestedGitOnce, path, stands.Bytes, PathKind.None, null, stands.Identity));
                            break;

                        case PathKind.File when Carried(inGit) == GitCarried.Locked:
                            nestedLocked.Add(new BackStep(BackAct.NestedGitPut, path, stands.Bytes, had ? PathKind.File : PathKind.None, expected, stands.Identity));
                            break;

                        case PathKind.Link:
                            links.Add(new LeftOutOf(path, GitLinkNotCarried));
                            break;
                    }

                    continue;
                }

                switch (stands.Kind)
                {
                    case PathKind.Directory when !had:
                        made.Add(new BackStep(BackAct.Make, path, stands.Bytes, PathKind.None, null, null));
                        break;

                    case PathKind.File:
                        made.Add(new BackStep(BackAct.Put, path, stands.Bytes, had ? PathKind.File : PathKind.None, expected, stands.Identity));
                        break;

                    case PathKind.Link:
                        made.Add(new BackStep(BackAct.Relink, path, stands.Bytes, had ? PathKind.Link : PathKind.None, expected, stands.Identity));
                        break;
                }
            }
        }

        return
        [
            .. removed.OrderByDescending(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
            .. made.OrderBy(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
            .. nestedDirectories.OrderBy(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
            .. nestedOnce.OrderBy(step => step.Path, StringComparer.Ordinal),
            .. nestedLocked.OrderBy(step => step.Path, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The path of the work tree's entry <paramref name="path"/> - its names parted by <c>/</c> - inside the git directory of
    /// a repository the work tree holds, the <c>.git</c> directory it is below; null where it is below none.
    /// </summary>
    private static string? InNestedGit(string path)
    {
        var parts = path.Split('/');

        for (var at = 0; at < parts.Length - 1; at++)
        {
            if (Names.Equals(parts[at], GitFile.Name))
            {
                return string.Join('/', parts[(at + 1)..]);
            }
        }

        return null;
    }

    /// <summary>
    /// The steps that carry each directory of the mirror of the git directory that changed (<paramref name="changes"/>), as
    /// it is now, to the git directory, weighed against what it held at the baseline, each as git's own lock protocol has it
    /// carried (<see cref="Carried"/>): a file of
    /// git's it locks to write - a ref, <c>HEAD</c>, <c>packed-refs</c>, the index, a reflog git made, the list of a
    /// reftable's tables - put where the git directory still holds what it held at the baseline, or removed so where git
    /// removed it; an object, a pack or a reftable's table, written once and named by what it holds, linked where nothing is
    /// there under its name and never removed; a directory made, and never removed. Removals first, the deepest first, then
    /// the directories, the shallowest first, then what is written once, so no ref is put before the objects it names, then
    /// what is locked, then every reflog's step - put or removed - after every ref's, so none is carried where its ref was
    /// not (<see cref="AppliedAll"/>). A link git made there - git writes none - is not carried, and said in
    /// <paramref name="links"/>; a file the tool made that git rewrote or removed is put in <paramref name="toolMade"/>
    /// instead. Only the directories that changed are weighed (<see cref="Changes"/>), each entry's expected identity asked
    /// of the syncs' record, <paramref name="known"/>, for what changed alone (<see cref="Expected"/>).
    /// </summary>
    private static List<BackStep> PlannedGit(IReadOnlyList<DirectoryChange> changes, Known known, List<LeftOutOf> links, SortedSet<string> toolMade)
    {
        var removed = new List<BackStep>();
        var directories = new List<BackStep>();
        var once = new List<BackStep>();
        var locked = new List<BackStep>();

        foreach (var (_, baseline, now) in changes)
        {
            foreach (var (key, was) in baseline)
            {
                if (was.Kind != PathKind.File || (now.TryGetValue(key, out var stands) && stands.Kind == PathKind.File))
                {
                    continue;
                }

                if (Made(known, key, was))
                {
                    toolMade.Add(Unkeyed(key));
                }
                else if (Carried(Unkeyed(key)) == GitCarried.Locked)
                {
                    removed.Add(new BackStep(BackAct.GitRemove, Unkeyed(key), was.Bytes, PathKind.File, Expected(known, key, was, git: true), null));
                }
            }

            foreach (var (key, stands) in now)
            {
                var had = baseline.TryGetValue(key, out var was) && was.Kind == stands.Kind;
                var path = Unkeyed(key);

                if (had && (stands.Kind == PathKind.Directory || Same(was.Identity, stands.Identity)))
                {
                    continue;
                }

                if (Made(known, key, stands))
                {
                    toolMade.Add(path);
                    continue;
                }

                switch (stands.Kind)
                {
                    case PathKind.Directory when !had:
                        directories.Add(new BackStep(BackAct.GitMake, path, stands.Bytes, PathKind.None, null, null));
                        break;

                    case PathKind.File:
                        switch (Carried(path))
                        {
                            case GitCarried.Once:
                                once.Add(new BackStep(BackAct.GitOnce, path, stands.Bytes, PathKind.None, null, stands.Identity));
                                break;

                            case GitCarried.Locked:
                                locked.Add(new BackStep(BackAct.GitPut, path, stands.Bytes, had ? PathKind.File : PathKind.None, had ? Expected(known, key, was, git: true) : null, stands.Identity));
                                break;
                        }

                        break;

                    case PathKind.Link:
                        links.Add(new LeftOutOf(path, GitLinkNotCarried));
                        break;
                }
            }
        }

        return
        [
            .. removed.Where(step => !InLogs(step.Path)).OrderByDescending(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
            .. directories.OrderBy(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
            .. once.OrderBy(step => step.Path, StringComparer.Ordinal),
            .. locked.Where(step => !InLogs(step.Path)).OrderBy(step => step.Path, StringComparer.Ordinal),
            .. removed.Where(step => InLogs(step.Path)).OrderByDescending(step => Depth(step.Path)).ThenBy(step => step.Path, StringComparer.Ordinal),
            .. locked.Where(step => InLogs(step.Path)).OrderBy(step => step.Path, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The names of the file of a git directory at <paramref name="path"/> - from it, parted by <c>/</c> - as from the git
    /// directory it is a file of: a linked worktree's own in its record (<c>worktrees/&lt;name&gt;/</c>) from that record.
    /// </summary>
    private static string[] OwnNames(string path)
        => path.Split('/') is ["worktrees", _, _, ..] parts ? parts[2..] : path.Split('/');

    /// <summary>Whether the file of a git directory at <paramref name="path"/> is a reflog (<c>logs/</c>), a linked worktree's among them.</summary>
    private static bool InLogs(string path) => OwnNames(path) is ["logs", _, ..];

    /// <summary>Whether the step <paramref name="step"/> puts or removes a ref of a git directory: <c>HEAD</c>, <c>packed-refs</c>, or one below <c>refs/</c>.</summary>
    private static bool OfRef(BackStep step)
        => step.Act is BackAct.GitPut or BackAct.GitRemove && OwnNames(step.Path) is ["HEAD"] or ["packed-refs"] or ["refs", _, ..];

    /// <summary>
    /// Whether git may write the file of a git directory at <paramref name="path"/> - from it, its names parted by <c>/</c> -
    /// in place, through the very inode, so the mirror holds it as a copy (<see cref="Walking.Filed"/>): every file but those
    /// of the object store (<c>objects/</c>) and of the large-file store's (<c>lfs/objects/</c>, and the temporaries it is
    /// written through, <c>lfs/tmp/</c>), which git and git-lfs write as new files and rename - often gigabytes, linked, never
    /// copied - and those git writes only through its lock and a rename - a ref (<c>refs/</c>, a reftable's
    /// <c>reftable/</c>), <c>HEAD</c>, <c>packed-refs</c>, the index, <c>shallow</c> and a configuration, a linked
    /// worktree's own of these in its record among them. A reflog git appends to, <c>FETCH_HEAD</c>, <c>ORIG_HEAD</c>, and a
    /// message or a state file git rewrites are among the rest, and so is any file a git to come writes that none of these
    /// names.
    /// </summary>
    private static bool WrittenInPlace(string path)
        => OwnNames(path) switch
        {
            ["objects", ..] or ["refs", ..] or ["reftable", ..] or ["lfs", "objects" or "tmp", ..] => false,
            ["HEAD" or "index" or "packed-refs" or "shallow" or "config" or "config.worktree"] => false,
            _ => true,
        };

    /// <summary>What the file <paramref name="name"/> of <paramref name="directory"/> holds, by its SHA-256, read through the handle a regular file alone is opened by.</summary>
    /// <exception cref="IOException">It is no regular file, or could not be read.</exception>
    private static byte[] Digest(HeldDirectory directory, string name)
    {
        using var read = directory.OpenRead(name);

        return FileContentHash.BytesOfStream(read);
    }

    /// <summary>
    /// Each copy the mirror holds below <paramref name="root"/>, as <paramref name="known"/> records them
    /// (<see cref="Known.Copies"/>), whose bytes git wrote in place since it was made (<see cref="Copy.Digest"/>) - a reflog
    /// it appended to, a <c>FETCH_HEAD</c> it rewrote, the very inode - made a file of its own before the mirror is listed
    /// again: its bytes written anew beside it and renamed over it, so the listing weighs it as git's write by the identity that
    /// changed, and the way back carries it by the same protocol as every other write. A copy's bytes are read only where its
    /// own standing moved since it was made (<see cref="HeldCopy.Stands"/>), or where it was made too lately for a write since
    /// to have moved it; the very copy found as made that long after is recorded settled, and read no more while it stands.
    /// One git removed, or put other than a regular file in place of, is listed as it stands. Linear in the copies, and in
    /// the bytes of those read.
    /// </summary>
    /// <param name="root">The mirror's directory <paramref name="known"/> is the record of.</param>
    /// <param name="known">What the syncs know of it.</param>
    /// <param name="now">When the sync back began: a copy last written before it by more than <see cref="Settled"/> is settled.</param>
    /// <exception cref="IOException">A directory of the mirror could not be held, or a copy read or made anew.</exception>
    private void Rewritten(string root, Known known, DateTime now)
    {
        var pending = new Stack<(HeldDirectory Directory, Known Known)>();
        pending.Push((HeldDirectory.Hold(_native, root, root, make: false), known));

        try
        {
            while (pending.TryPop(out var at))
            {
                using var directory = at.Directory;
                List<(string Name, Copy Copy)>? settled = null;

                foreach (var (name, copy) in at.Known.Copies)
                {
                    if (directory.StandingOf(name) is not { Regular: true } standing)
                    {
                        continue;
                    }

                    var identity = directory.IdentityOf(name);

                    // The very copy, settled as made and standing as it stood then: nothing was written in it since.
                    if (copy.Held.Settled && copy.Held.Stands(identity, standing))
                    {
                        continue;
                    }

                    if (!Digest(directory, name).AsSpan().SequenceEqual(copy.Digest))
                    {
                        // Written beside itself and renamed over itself (HeldDirectory.Write): the same bytes under a new inode.
                        directory.CopyInto(name, directory, name);
                    }
                    else if (Same(identity, copy.Held.Identity) && standing.Written < now - Settled)
                    {
                        (settled ??= []).Add((name, copy with { Held = new HeldCopy(identity, standing.Length, standing.Written, standing.Changed, Settled: true) }));
                    }
                }

                foreach (var (name, copy) in settled ?? [])
                {
                    at.Known.Copies[name] = copy;
                }

                foreach (var (name, below) in at.Known.Below)
                {
                    if (directory.KindOf(name) == PathKind.Directory)
                    {
                        pending.Push((directory.Below(name, make: false), below));
                    }
                }
            }
        }
        finally
        {
            while (pending.TryPop(out var left))
            {
                left.Directory.Dispose();
            }
        }
    }

    /// <summary>How many names a path holds past its first, parted by <c>/</c>.</summary>
    private static int Depth(string path) => path.Count(character => character == '/');

    /// <summary>
    /// How a file of a git directory at <paramref name="path"/> - from it, its names parted by <c>/</c> - is carried back, as
    /// git writes it: an object (<c>objects/</c> two hexadecimal digits, then its name), a pack's file
    /// (<c>objects/pack/pack-*</c>), a reftable's table (<c>reftable/</c> but its <c>tables.list</c>), a commit graph's
    /// layer (<c>objects/info/commit-graphs/graph-*</c>) and a large-file object (<c>lfs/objects/</c> two levels of two
    /// hexadecimal digits, then its name), each written once and named by what it holds, linked where nothing is there; a
    /// lock git took, and a temporary of its object store (<c>tmp_*</c>, <c>incoming-*</c>) or of the large-file store's
    /// (<c>lfs/tmp/</c>), its own while it runs, not at all; every other file through its lock, as git writes one.
    /// </summary>
    private static GitCarried Carried(string path)
    {
        var parts = path.Split('/');
        var name = parts[^1];

        if (name.EndsWith(LockSuffix, StringComparison.Ordinal) || name.StartsWith("tmp_", StringComparison.Ordinal) || parts.Any(part => part.StartsWith("incoming-", StringComparison.Ordinal)))
        {
            return GitCarried.Not;
        }

        return parts switch
        {
            ["objects", var fan, var loose] when fan.Length == 2 && fan.All(char.IsAsciiHexDigit) && loose.Length > 0 && loose.All(char.IsAsciiHexDigit) => GitCarried.Once,
            ["objects", "pack", var pack] when pack.StartsWith("pack-", StringComparison.Ordinal) => GitCarried.Once,
            ["objects", "info", "commit-graphs", var layer] when layer.StartsWith("graph-", StringComparison.Ordinal) => GitCarried.Once,
            ["reftable", var table] when table != "tables.list" => GitCarried.Once,
            ["lfs", "objects", var first, var second, var large] when Hex(first, 2) && Hex(second, 2) && Hex(large, large.Length) && large.Length > 0 => GitCarried.Once,
            ["lfs", "tmp", ..] => GitCarried.Not,
            _ => GitCarried.Locked,
        };
    }

    /// <summary>Whether <paramref name="name"/> is <paramref name="length"/> hexadecimal digits.</summary>
    private static bool Hex(string name, int length) => name.Length == length && name.All(char.IsAsciiHexDigit);

    /// <summary>
    /// Each of <paramref name="steps"/> applied in order (<see cref="Applied"/>); those not applied, said. A reflog records the
    /// moves of the ref git writes it beside, under its lock: where that ref's step was not carried, the reflog's is not
    /// either, so none records a move the git directory never made (<see cref="Withheld"/>), and every other reflog's is -
    /// every reflog's step comes after every ref's (<see cref="PlannedGit"/>).
    /// </summary>
    private static List<LeftOutOf> AppliedAll(IHeldNative native, BackRoots roots, IReadOnlyList<BackStep> steps)
    {
        var left = new List<LeftOutOf>();
        var refsLeft = new HashSet<string>(StringComparer.Ordinal);

        foreach (var step in steps)
        {
            if (step.Act is BackAct.GitPut or BackAct.GitRemove && InLogs(step.Path) && Withheld(native, roots, step.Path, refsLeft))
            {
                left.Add(GitNotApplied(roots, step, ReflogNotCarried));
                continue;
            }

            if (Applied(native, roots, step) is { } notApplied)
            {
                left.Add(notApplied);

                if (OfRef(step))
                {
                    refsLeft.Add(step.Path);
                }
            }
        }

        return left;
    }

    /// <summary>
    /// Whether the reflog at <paramref name="path"/> - of a git directory, its names parted by <c>/</c> - records a move of a
    /// ref whose step was not carried (<paramref name="refsLeft"/>): the ref of its own name, <c>logs/</c> taken away - a
    /// linked worktree's in its record; for a <c>HEAD</c>'s, the branch that <c>HEAD</c> names in the mirror as well, every
    /// ref where that cannot be read; and every reflog where the packed refs' step was not carried, which holds every ref at
    /// once.
    /// </summary>
    private static bool Withheld(IHeldNative native, BackRoots roots, string path, HashSet<string> refsLeft)
    {
        if (refsLeft.Count == 0)
        {
            return false;
        }

        if (refsLeft.Contains("packed-refs"))
        {
            return true;
        }

        // Where logs/ is among its names: first, or after a linked worktree's record (InLogs).
        var parts = path.Split('/');
        var logs = parts is ["worktrees", _, _, ..] ? 2 : 0;
        var own = string.Join('/', parts.Where((_, index) => index != logs));

        if (refsLeft.Contains(own))
        {
            return true;
        }

        return parts.Length == logs + 2 && parts[logs + 1] == "HEAD" && (HeadNames(native, roots, own) is not { } named || refsLeft.Contains(named));
    }

    /// <summary>
    /// The ref the <c>HEAD</c> at <paramref name="path"/> of the mirror of the common directory names, as git reads it -
    /// <c>refs/heads/main</c> where it says <c>ref: refs/heads/main</c> - or that <c>HEAD</c> itself where it names none, as
    /// a detached one; null where it cannot be read.
    /// </summary>
    private static string? HeadNames(IHeldNative native, BackRoots roots, string path)
    {
        const string Symbolic = "ref: ";

        try
        {
            var names = Named(Encoding.UTF8.GetBytes(path));
            using var directory = Along(native, roots.GitWork, roots.GitWork, names);
            using var reader = new StreamReader(directory.OpenRead(names[^1].Name), StrictUtf8);

            return reader.ReadLine() is not { } line ? null
                : line.StartsWith(Symbolic, StringComparison.Ordinal) ? line[Symbolic.Length..].Trim()
                : path;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// Applies <paramref name="step"/>: to the tree from the mirror's work tree (<see cref="AppliedToTree"/>); to the
    /// common directory from its mirror, or to a git directory the tree holds from the mirror's work tree, by git's own lock
    /// protocol (<see cref="AppliedByLocks"/>), as the step's act says.
    /// </summary>
    /// <returns>Why it was not applied; null where it was, or was already.</returns>
    private static LeftOutOf? Applied(IHeldNative native, BackRoots roots, BackStep step)
        => step.Act switch
        {
            BackAct.GitMake or BackAct.GitOnce or BackAct.GitPut or BackAct.GitRemove
                => roots.Common is { } common
                    ? AppliedByLocks(native, roots.Anchor ?? common, common, roots.GitWork, step, why => GitNotApplied(roots, step, why))
                    : GitNotApplied(roots, step, "the mirror's place names no git directory, as an earlier version left it: what git wrote over the mirror of it may not all be there"),
            BackAct.NestedGitMake or BackAct.NestedGitOnce or BackAct.NestedGitPut => AppliedByLocks(native, roots.Anchor ?? roots.Tree, roots.Tree, roots.Work, step, why => NotApplied(step, why)),
            _ => AppliedToTree(native, roots.Anchor ?? roots.Tree, roots.Tree, roots.Work, step),
        };

    /// <summary>
    /// Applies <paramref name="step"/> to <paramref name="tree"/> from the mirror's work tree <paramref name="work"/>, each
    /// directory held from its root by its handle, name by name as the step's bytes give them - a name that is no UTF-8 by
    /// its bytes (<see cref="HeldName.Bytes"/>) - never through a link; done already where the tree holds what the step
    /// makes, so a journal applied again finishes what was begun and repeats nothing. A regular file is hard-linked from the
    /// mirror into the tree under a name of its own and renamed over the entry - the very inode git wrote, as the mirror
    /// holds the tree's files - and copied by its bytes there where the system refuses the link; a link made again saying
    /// what the mirror's says; a directory made, or removed where it is empty.
    /// </summary>
    /// <param name="native">The handle operations every directory is held by.</param>
    /// <param name="anchor">What <paramref name="tree"/> is held from where it is below it (<see cref="TreeMirror.Anchored"/>): the launch's tree.</param>
    /// <param name="tree">The tree's root.</param>
    /// <param name="work">The mirror's work tree.</param>
    /// <param name="step">The step, its path by its bytes from both roots.</param>
    /// <returns>Why it was not applied; null where it was, or was already.</returns>
    private static LeftOutOf? AppliedToTree(IHeldNative native, string anchor, string tree, string work, BackStep step)
    {
        var names = Named(step.Bytes);
        var entry = names[^1];
        HeldDirectory? into = null;

        try
        {
            into = Along(native, anchor, tree, names);
            var kind = into.KindOf(entry);

            switch (step.Act)
            {
                case BackAct.Remove:
                    if (kind == PathKind.None)
                    {
                        return null;
                    }

                    if (!AsAtBaseline(into, entry, kind, step))
                    {
                        return NotApplied(step, ChangedMeanwhile);
                    }

                    if (kind == PathKind.Directory)
                    {
                        return into.RemoveIfEmpty(entry) ? null : NotApplied(step, "git removed it, and the tree's holds what git never had in the mirror: what the work made since, or what the mirror leaves out");
                    }

                    into.DeleteFile(entry);
                    return null;

                case BackAct.Make:
                    if (kind == PathKind.Directory)
                    {
                        return null;
                    }

                    if (kind != PathKind.None)
                    {
                        return NotApplied(step, ChangedMeanwhile);
                    }

                    into.MakeBelow(entry);
                    return null;

                default:
                    using (var from = Along(native, work, work, names))
                    {
                        return Placed(from, into, entry, kind, step);
                    }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return NotApplied(step, $"it could not be written: {ex.Message.TrimEnd('.')}");
        }
        finally
        {
            into?.Dispose();
        }
    }

    /// <summary>
    /// Applies <paramref name="step"/> to a git directory below <paramref name="intoRoot"/> from its mirror below
    /// <paramref name="fromRoot"/> - the common directory from its mirror, or a git directory the tree holds, an init's, from
    /// the mirror's work tree - each directory held from its root by its
    /// handle, name by name, never through a link, by git's own lock protocol, so a git of the work's and the tool's way back
    /// exclude each other as two gits do: a file git locks to write is hard-linked from the mirror as its lock -
    /// <c>&lt;name&gt;.lock</c>, made where nothing is there alone, so a lock the work's git holds, or anything put there, keeps
    /// it from being carried, said - then weighed against the baseline, where the git directory's file changed since it is
    /// not carried, its lock taken away, said; and renamed over the file; one git removed is locked by a link of the file
    /// itself, weighed the same, and removed with its lock. What is written once is linked where nothing is there under its
    /// name - what is there holds the same by git's naming - and a directory made. A lock a crash left is told the tool's by
    /// the inode it is a link of, and the step finished; done already where the git directory holds what the step makes, so
    /// a journal applied again repeats nothing. Each path said from the tree (<see cref="BackRoots.SaidInGit"/>).
    /// </summary>
    /// <remarks>
    /// A rule of its own, never <see cref="Git.GitLockFile"/> - the one way the tool writes a file of a git directory whose
    /// bytes it made itself: this carries back what git wrote in the mirror. What it puts is the very inode git wrote there,
    /// linked from the mirror as the lock, never a staging the tool writes, so the journal's record of that inode proves a
    /// lock a crash left the tool's, with no record of the write's own written into the git directory; under the lock it
    /// weighs the file against the baseline, carrying nothing a git of the work's changed since, which a write of the
    /// tool's own bytes never asks; and a step it cannot carry is said and the rest carried, never a refusal of the
    /// command. The protocol both keep is git's own - a lock made where nothing is there alone, renamed over the file, or the
    /// file removed under it and the lock let go - and neither writes past a lock another git holds.
    /// </remarks>
    /// <param name="native">The handle operations every directory is held by.</param>
    /// <param name="anchor">What <paramref name="intoRoot"/> is held from where it is below it (<see cref="TreeMirror.Anchored"/>): the launch's tree.</param>
    /// <param name="intoRoot">The root the step's path is below on the real side: the pin's common directory, or the tree.</param>
    /// <param name="fromRoot">The same root on the mirror's side: the mirror's common directory, or its work tree.</param>
    /// <param name="step">The step, its path by its bytes from both roots.</param>
    /// <param name="notApplied">Says a step not applied, from why.</param>
    /// <returns>Why it was not applied; null where it was, or was already.</returns>
    private static LeftOutOf? AppliedByLocks(IHeldNative native, string anchor, string intoRoot, string fromRoot, BackStep step, Func<string, LeftOutOf> notApplied)
    {
        var names = Named(step.Bytes);
        var entry = names[^1];

        if (names.Any(name => !name.Told))
        {
            return notApplied("a name that is no UTF-8, which git gives none of its files");
        }

        HeldDirectory? into = null;

        try
        {
            into = Along(native, anchor, intoRoot, names);

            switch (step.Act)
            {
                case BackAct.GitMake or BackAct.NestedGitMake:
                    var kind = into.KindOf(entry);

                    if (kind == PathKind.Directory)
                    {
                        return null;
                    }

                    if (kind != PathKind.None)
                    {
                        return notApplied(ChangedMeanwhile);
                    }

                    into.MakeBelow(entry);
                    return null;

                case BackAct.GitRemove:
                    return Unlinked(into, entry, step) is { } kept ? notApplied(kept) : null;

                default:
                    using (var from = Along(native, fromRoot, fromRoot, names))
                    {
                        var why = step.Act is BackAct.GitOnce or BackAct.NestedGitOnce ? Once(from, into, entry, step) : Locked(from, into, entry, step);

                        return why is null ? null : notApplied(why);
                    }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return notApplied($"it could not be written: {ex.Message.TrimEnd('.')}");
        }
        finally
        {
            into?.Dispose();
        }
    }

    /// <summary>What is said of a step of the git directory's whose file git wrote in the mirror is gone or another since.</summary>
    private const string NoLongerThere = "what git wrote in the mirror is no longer there as it was";

    /// <summary>
    /// A file of the git directory's written once, named by what it holds (<see cref="GitCarried.Once"/>), linked from the
    /// mirror into <paramref name="into"/> where nothing is there under its name; done where something is.
    /// </summary>
    /// <returns>Why it was not carried; null where it was, or was there already.</returns>
    private static string? Once(HeldDirectory from, HeldDirectory into, HeldName entry, BackStep step)
    {
        if (from.KindOf(entry) != PathKind.File || !Same(from.IdentityOf(entry), step.MirrorIdentity))
        {
            return NoLongerThere;
        }

        if (into.KindOf(entry) != PathKind.None)
        {
            return null;
        }

        try
        {
            from.Link(entry, into, entry.Name);
        }
        catch (IOException) when (into.KindOf(entry) != PathKind.None)
        {
            // Put there by another meanwhile: it holds the same, by git's naming.
        }

        return null;
    }

    /// <summary>
    /// A file of the git directory's that git locks to write, put in <paramref name="into"/> through its lock: the mirror's
    /// inode hard-linked as <c>&lt;name&gt;.lock</c>, which fails where anything is there - a lock a git holds - then the file
    /// weighed against the baseline, and the lock renamed over it. Whose the lock is is told once: the tool's where this
    /// step linked it, or where one is there that is the mirror's inode, a crash's; from there it is let go where the file
    /// changed since or the rename failed (<see cref="LetGo"/>), and said where it could not be.
    /// </summary>
    /// <returns>Why it was not carried; null where it was, or was already.</returns>
    private static string? Locked(HeldDirectory from, HeldDirectory into, HeldName entry, BackStep step)
    {
        if (from.KindOf(entry) != PathKind.File || !Same(from.IdentityOf(entry), step.MirrorIdentity))
        {
            return NoLongerThere;
        }

        // Done already: the very inode git wrote.
        if (Same(into.IdentityOf(entry), step.MirrorIdentity))
        {
            return null;
        }

        var locked = entry.Name + LockSuffix;

        // A lock of the tool's a crash left, told by the inode it is a link of: taken as this step's.
        if (!Same(into.IdentityOf(locked), step.MirrorIdentity))
        {
            try
            {
                from.Link(entry, into, locked);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return into.KindOf(locked) != PathKind.None ? LockHeld(locked) : $"it could not be locked: {ex.Message.TrimEnd('.')}";
            }
        }

        // The lock is the tool's from here: whatever ends the step short of the rename lets it go, or says it was left.
        try
        {
            if (!AsAtBaseline(into, entry, into.KindOf(entry), step))
            {
                return ReportText.ClauseAfter(ChangedMeanwhile, LetGo(into, locked));
            }

            into.Move(locked, into, entry);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ReportText.ClauseAfter($"it could not be written: {ex.Message.TrimEnd('.')}", LetGo(into, locked));
        }
    }

    /// <summary>
    /// A file of the git directory's that git removed, removed from <paramref name="into"/> through its lock: the file itself
    /// hard-linked as <c>&lt;name&gt;.lock</c>, which fails where anything is there, then weighed against the baseline, and
    /// the file and its lock removed. Whose the lock is is told once: the tool's where this step linked it - the very file
    /// as it stands, changed since or not - or where one is there that a crash left, told by the inode it is a link of: the
    /// file's very own, changed since or not, or the baseline's file, as where the step removed the file; from there
    /// it is let go however the step ends (<see cref="LetGo"/>) - the file changed since, the weighing or the removal
    /// failed, or the file removed - and said where it could not be.
    /// </summary>
    /// <returns>Why it was not removed, or what its removal left; null where it was, or was already, and left nothing.</returns>
    private static string? Unlinked(HeldDirectory into, HeldName entry, BackStep step)
    {
        var locked = entry.Name + LockSuffix;

        // A lock of the tool's a crash left, told by the inode it is a link of - no git makes its lock a link of the file it
        // locks: the file's very own, where the file is there, whether it changed since or not; or the baseline's file, as
        // where the step removed the file after linking it.
        var ours = Same(into.IdentityOf(locked), into.IdentityOf(entry)) || Same(WeighedAs(into, locked, step.ExpectedIdentity), step.ExpectedIdentity);

        if (into.KindOf(entry) == PathKind.None)
        {
            // Gone already; a lock of the tool's a crash left after the removal taken away.
            var kept = ours ? LetGo(into, locked) : null;

            return kept is null ? null : ReportText.ClauseAfter("it was removed", kept);
        }

        if (!ours)
        {
            try
            {
                into.Link(entry, into, locked);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return into.KindOf(locked) != PathKind.None ? LockHeld(locked) : $"it could not be locked: {ex.Message.TrimEnd('.')}";
            }
        }

        // The lock is the tool's from here - a link of the file as it stands, never weighed against the baseline again:
        // whatever ends the step lets it go, or says it was left.
        try
        {
            if (!AsAtBaseline(into, entry, into.KindOf(entry), step))
            {
                return ReportText.ClauseAfter(ChangedMeanwhile, LetGo(into, locked));
            }

            into.DeleteFile(entry);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ReportText.ClauseAfter($"it could not be removed: {ex.Message.TrimEnd('.')}", LetGo(into, locked));
        }

        var left = LetGo(into, locked);

        return left is null ? null : ReportText.ClauseAfter("it was removed", left);
    }

    /// <summary>
    /// Takes away <paramref name="locked"/>, a lock of <paramref name="into"/> known to be the tool's - told once, by the step
    /// that took it (<see cref="Locked"/>, <see cref="Unlinked"/>), never by weighing it again: the one letting go of a lock
    /// the way back took, however its step ended.
    /// </summary>
    /// <returns>Null where it was taken away; where it could not be, the clause said after what is said of the step.</returns>
    private static string? LetGo(HeldDirectory into, string locked)
    {
        try
        {
            into.DeleteFile(locked);
            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return LockLeft(locked, ex);
        }
    }

    /// <summary>What is said of a lock of the tool's that <paramref name="ex"/> kept from being taken away: a clause after the step's own words.</summary>
    private static string LockLeft(string locked, Exception ex)
        => $"its lock '{locked}', the tool's, could not be taken away ({ex.Message.TrimEnd('.')}): git there waits on it until it is removed";

    /// <summary>Why a step of the git directory's whose lock is held is not carried.</summary>
    private static string LockHeld(string locked)
        => $"'{locked}' is there: a git of the work's holds the lock, or the work put something in its place, and git's own protocol carries nothing over it";

    /// <summary>A step of the git directory's not applied, said by its path from the tree and why.</summary>
    private static LeftOutOf GitNotApplied(BackRoots roots, BackStep step, string why) => new(roots.SaidInGit(step.Path), why);

    /// <summary>The names of a path's bytes, parted by <c>/</c>, each told where its bytes are UTF-8 and kept as bytes where not.</summary>
    private static List<HeldName> Named(byte[] path)
    {
        var names = new List<HeldName>();
        var start = 0;

        for (var at = 0; at <= path.Length; at++)
        {
            if (at == path.Length || path[at] == (byte)'/')
            {
                names.Add(HeldName.Of(path[start..at], PathKind.None));
                start = at + 1;
            }
        }

        return names;
    }

    /// <summary>A path as said, from its bytes (<see cref="HeldName.Said"/>, name by name).</summary>
    private static string Said(byte[] path) => string.Join('/', Named(path).Select(name => name.Said));

    /// <summary>
    /// The directory of <paramref name="root"/> the last of <paramref name="names"/> is in, held from the root by handles, name
    /// by name, never through a link - the root itself held from <paramref name="anchor"/> so where it is below it
    /// (<see cref="TreeMirror.Anchored"/>).
    /// </summary>
    private static HeldDirectory Along(IHeldNative native, string anchor, string root, List<HeldName> names)
    {
        var held = TreeMirror.Anchored(native, anchor, root);

        try
        {
            foreach (var name in names.Take(names.Count - 1))
            {
                var next = held.Below(name, make: false);
                held.Dispose();
                held = next;
            }

            return held;
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    /// <summary>What is said of a step whose entry the tree no longer holds as it did at the baseline.</summary>
    private const string ChangedMeanwhile = "the tree's entry is not what the mirror held before git was asked: the work changed it since, or the mirror leaves it out";

    /// <summary>A file or a link of the mirror's put in the tree (<see cref="AppliedToTree"/>), under a told name of its own first, then renamed over the entry by its own name.</summary>
    private static LeftOutOf? Placed(HeldDirectory from, HeldDirectory into, HeldName entry, PathKind kind, BackStep step)
    {
        var link = step.Act == BackAct.Relink;

        if (from.KindOf(entry) != (link ? PathKind.Link : PathKind.File) || !Same(from.IdentityOf(entry), step.MirrorIdentity))
        {
            return NotApplied(step, NoLongerThere);
        }

        // Done already: the very inode, or a link that says the same.
        if (link ? kind == PathKind.Link && SameLink(from, into, entry) : kind == PathKind.File && Same(into.IdentityOf(entry), step.MirrorIdentity))
        {
            return null;
        }

        if (!AsAtBaseline(into, entry, kind, step))
        {
            return NotApplied(step, ChangedMeanwhile);
        }

        var temporary = Temporary(entry, step);

        // What a crash between this step's link and its rename left under the step's own name: the step's, made again below.
        Swept(into, temporary);

        try
        {
            try
            {
                if (link)
                {
                    from.CopyLink(entry, into, temporary);
                }
                else
                {
                    from.Link(entry, into, temporary);
                }
            }
            catch (Exception ex) when (!link && KnownCauses.FileFailure(ex))
            {
                // The system refused the link: the bytes, written as the step's own temporary itself - never through a
                // whole write's file of its own, which a crash would leave under a name the finish never looks for - and
                // renamed over the entry below.
                from.CopyAs(entry, into, temporary);
            }

            into.Move(temporary, into, entry);
        }
        catch (Exception ex)
        {
            // Whatever ended the step before its rename - a refused rename, a copy that failed, a defect - what it made under
            // its own name goes, by the one rule every whole write keeps (TemporaryBeside.TakeBack), and where it cannot, it
            // is said beside why the step ended, never in its place, nor dropped. A crash runs none of this: what it leaves
            // is found by that name at the finish (TemporariesSwept).
            TemporaryBeside.TakeBack(ex, temporary, entry.Said, () => Swept(into, temporary));
            throw;
        }

        return null;
    }

    /// <summary>
    /// The name a step that puts a file or a link in the tree (<see cref="Placed"/>) makes it under first, beside the entry,
    /// before renaming it over the entry: the one temporary name every whole write gives (<see cref="TemporaryBeside.For(string, ReadOnlySpan{byte})"/>),
    /// beside the entry's name - <c>untold</c> for one that is no UTF-8 - and of the step's own seed - what it does, its
    /// path's bytes and the identity of git's entry in the mirror - the same each time the step is applied, so the finish
    /// of a sync back a crash stopped between a step's link and its rename finds what it left by its name
    /// (<see cref="FinishPending"/>).
    /// </summary>
    private static string Temporary(HeldName entry, BackStep step)
        => TemporaryBeside.For(entry.Told ? entry.Name : "untold", [.. Encoding.UTF8.GetBytes(step.Act.ToString()), 0, .. step.Bytes, 0, .. step.MirrorIdentity ?? []]);

    /// <summary>
    /// Removes what stands in <paramref name="into"/> under <paramref name="temporary"/>, a step's own name
    /// (<see cref="Temporary"/>), where it is a file or a link - never a directory, which no step makes there - nothing where
    /// nothing is there: raises a file failure where it cannot be looked at or removed.
    /// </summary>
    private static void Swept(HeldDirectory into, string temporary)
    {
        if (into.KindOf(temporary) is PathKind.File or PathKind.Link)
        {
            into.DeleteFile(temporary);
        }
    }

    /// <summary>
    /// Removes what a crash between the link and the rename of a step of <paramref name="steps"/> that puts a file or a link
    /// in the tree left under the step's own name (<see cref="Swept"/>) where the step, applied again, did not rename it: it
    /// found its entry done already, changed since or gone from the mirror. Where the directory the step made it in is no
    /// longer on the way - gone, a file or a link - nothing of the step's is left there; one that cannot be removed, or
    /// looked for, the directory not entered, is said in the one sentence of a temporary left
    /// (<see cref="TemporaryBeside.Unremoved"/>), its path from the tree. Never dropped silently.
    /// </summary>
    /// <returns>Each that cannot be removed, said; empty where none is left.</returns>
    private static List<LeftOutOf> TemporariesSwept(IHeldNative native, BackRoots roots, IReadOnlyList<BackStep> steps)
    {
        var left = new List<LeftOutOf>();

        foreach (var step in steps.Where(step => step.Act is BackAct.Put or BackAct.Relink))
        {
            var names = Named(step.Bytes);
            var temporary = Temporary(names[^1], step);
            HeldDirectory into;

            try
            {
                into = Along(native, roots.Anchor ?? roots.Tree, roots.Tree, names);
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or LinkOnTheWayException)
            {
                // The step's directory is gone, or no longer one: nothing of the step's is left where it made it.
                continue;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                left.Add(Unswept(names, temporary, ex));
                continue;
            }

            using (into)
            {
                try
                {
                    Swept(into, temporary);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    left.Add(Unswept(names, temporary, ex));
                }
            }
        }

        return left;
    }

    /// <summary>
    /// What is said of <paramref name="temporary"/>, a step's own name beside the last of <paramref name="names"/>, that
    /// <paramref name="met"/> kept from being removed: its path from the tree, and the one sentence of a temporary left
    /// (<see cref="TemporaryBeside.Unremoved"/>) by its name and the entry's.
    /// </summary>
    private static LeftOutOf Unswept(List<HeldName> names, string temporary, Exception met)
        => new(string.Join('/', names.Take(names.Count - 1).Select(name => name.Said).Append(temporary)), TemporaryBeside.Unremoved(temporary, names[^1].Said, met));

    /// <summary>Whether the links named <paramref name="entry"/> of <paramref name="from"/> and <paramref name="into"/> say the same: as they lead, for a told name; byte for byte, for one that is no UTF-8.</summary>
    private static bool SameLink(HeldDirectory from, HeldDirectory into, HeldName entry)
        => entry.Told ? Equals(into.LinkOf(entry.Name), from.LinkOf(entry.Name)) : Same(into.LinkSays(entry), from.LinkSays(entry));

    /// <summary>
    /// Whether the entry <paramref name="entry"/> of <paramref name="into"/>, of <paramref name="kind"/>, is what
    /// <paramref name="step"/> says the tree held at the baseline: of the same kind, and the very inode - a file by the one
    /// the mirror took, weighed as the baseline weighed it (<see cref="WeighedAs(HeldDirectory, HeldName, byte[])"/>), a link
    /// or a directory by the one the sync held, where the system told it - so one the work made anew meanwhile, wrote in place
    /// where the mirror holds a copy, re-aimed or removed and made again, is not.
    /// </summary>
    private static bool AsAtBaseline(HeldDirectory into, HeldName entry, PathKind kind, BackStep step)
        => kind == step.Expected
            && (step.Expected == PathKind.File
                ? Same(WeighedAs(into, entry, step.ExpectedIdentity), step.ExpectedIdentity)
                : step.ExpectedIdentity is null || Same(into.IdentityOf(entry), step.ExpectedIdentity));

    /// <summary>
    /// What tells a file of a git directory as it stands from what it was (<see cref="BackAct.GitPut"/>,
    /// <see cref="BackAct.GitRemove"/>): <paramref name="identity"/>, and its length and when it was last written - so a file
    /// written in place, the very inode, a reflog appended to or a <c>FETCH_HEAD</c> rewritten, is told another; null where
    /// nothing tells it.
    /// </summary>
    private static byte[]? Weighed(byte[]? identity, long length, DateTime written)
        => identity is null ? null : [.. identity, .. BitConverter.GetBytes(length), .. BitConverter.GetBytes(written.Ticks)];

    /// <summary>
    /// What tells the file <paramref name="entry"/> of <paramref name="directory"/> as it stands from what it was, in the form
    /// <paramref name="expected"/> is in: its identity alone, as a file the mirror holds by its inode is weighed; with its
    /// length and time (<see cref="Weighed(byte[], long, DateTime)"/>), as a file of a git directory git locks to write is;
    /// and with what it holds as well, as a file the mirror holds a copy of is (<see cref="CopiedFrom"/>) - so one rewritten
    /// in place to the same length within one tick of its clock is told another. Its bytes are read only where all else is as
    /// expected: a sync back reads no more than the copies it carries. Null where nothing is there.
    /// </summary>
    private static byte[]? WeighedAs(HeldDirectory directory, HeldName entry, byte[]? expected)
    {
        if (directory.StandingOf(entry) is not { } standing)
        {
            return null;
        }

        var identity = directory.IdentityOf(entry);

        if (identity is null || expected is null || expected.Length == identity.Length)
        {
            return identity;
        }

        var weighed = Weighed(identity, standing.Length, standing.Written)!;

        if (!entry.Told || expected.Length != weighed.Length + FileContentHash.ByteLength || !expected.AsSpan(0, weighed.Length).SequenceEqual(weighed))
        {
            return weighed;
        }

        try
        {
            return [.. weighed, .. Digest(directory, entry.Name)];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // What cannot be read is not what was copied: weighed so, it is left as it is, and said.
            return weighed;
        }
    }

    /// <summary><see cref="WeighedAs(HeldDirectory, HeldName, byte[])"/> of the told name <paramref name="name"/>.</summary>
    private static byte[]? WeighedAs(HeldDirectory directory, string name, byte[]? expected) => WeighedAs(directory, new HeldName(name, PathKind.File), expected);

    /// <summary>A step not applied, said by its path and why.</summary>
    private static LeftOutOf NotApplied(BackStep step, string why) => new(step.Path, why);

    /// <summary>Whether two identities are both told and the same.</summary>
    private static bool Same(byte[]? one, byte[]? other) => one is not null && other is not null && one.AsSpan().SequenceEqual(other);

    /// <summary>The record the syncs keep of the directory at <paramref name="path"/>, its names parted by <c>/</c>, below <paramref name="known"/>'s; null where they keep none.</summary>
    private static Known? KnownOf(Known known, string path)
    {
        foreach (var name in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!known.Below.TryGetValue(name, out var below))
            {
                return null;
            }

            known = below;
        }

        return known;
    }

    /// <summary>
    /// What told the real regular file at <paramref name="path"/> from every other where the mirror holds a copy of it, as
    /// <paramref name="known"/> records it (<see cref="Known.Copies"/>): its identity with how it stood when copied
    /// (<see cref="Weighed(byte[], long, DateTime)"/>) and what it held then (<see cref="Copy.Digest"/>), weighed so at the
    /// way back (<see cref="WeighedAs(HeldDirectory, HeldName, byte[])"/>); null where the mirror holds the very inode.
    /// </summary>
    private static byte[]? CopiedFrom(Known known, string path)
    {
        var names = path.Split('/');

        foreach (var name in names[..^1])
        {
            if (!known.Below.TryGetValue(name, out var below))
            {
                return null;
            }

            known = below;
        }

        return known.Copies.TryGetValue(names[^1], out var copy) ? [.. Weighed(copy.Identity, copy.Length, copy.Written)!, .. copy.Digest] : null;
    }

    /// <summary>
    /// What told the tree's or the git directory's own entry at <paramref name="key"/> from every other as the mirror took it,
    /// <paramref name="entry"/> being what a listing found there, as the syncs recorded it in <paramref name="known"/>: a file
    /// the mirror holds a copy of, with how it stood and what it held when copied (<see cref="CopiedFrom"/>); a file of a git
    /// directory (<paramref name="git"/>) git locks to write, the very inode, with how it stood as listed
    /// (<see cref="MirrorEntry.Weighed"/>); every other file, the very inode; a link and a directory, as the sync held them
    /// (<see cref="Known.Links"/>, <see cref="Known.Identity"/>). Asked of what changed alone, of the record the baseline
    /// was listed under - no sync comes between a baseline and its sync back.
    /// </summary>
    private static byte[]? Expected(Known known, string key, MirrorEntry entry, bool git)
    {
        var told = !key.StartsWith('\0');
        var path = Unkeyed(key);
        var parent = path.LastIndexOf('/');

        return entry.Kind switch
        {
            PathKind.File => (told ? CopiedFrom(known, path) : null) ?? (git && Carried(path) is GitCarried.Locked ? entry.Weighed : entry.Identity),
            PathKind.Link when told && KnownOf(known, path[..Math.Max(0, parent)]) is { } holding && holding.Links.TryGetValue(path[(parent + 1)..], out var linked) => linked,
            PathKind.Directory when told => KnownOf(known, path)?.Identity,
            _ => null,
        };
    }

    /// <summary>Whether the file at <paramref name="path"/>, a told path from the mirror's root <paramref name="known"/> records, is one the tool made (<see cref="Known.Made"/>).</summary>
    private static bool IsMade(Known known, string path)
    {
        var names = path.Split('/');

        foreach (var name in names[..^1])
        {
            if (!known.Below.TryGetValue(name, out var below))
            {
                return false;
            }

            known = below;
        }

        return known.Made.Contains(names[^1]);
    }

    /// <summary>The journal's lines, one a step: what it does, the bytes of its path in base 64, what the tree held, and the identities in hex.</summary>
    private static void Journaled(Stream stream, IReadOnlyList<BackStep> steps)
        => TemporaryBeside.Written(new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true) { NewLine = "\n" }, writer =>
        {
            foreach (var step in steps)
            {
                writer.WriteLine(string.Join(
                    ' ',
                    step.Act.ToString(),
                    Convert.ToBase64String(step.Bytes),
                    step.Expected.ToString(),
                    step.ExpectedIdentity is { } expected ? Convert.ToHexString(expected) : "-",
                    step.MirrorIdentity is { } mirrored ? Convert.ToHexString(mirrored) : "-"));
            }
        });

    /// <summary>The steps a journal holds (<see cref="Journaled"/>).</summary>
    /// <exception cref="FormatException">A line is none a journal holds.</exception>
    private static List<BackStep> Read(HeldDirectory own)
    {
        var steps = new List<BackStep>();
        using var reader = new StreamReader(own.OpenRead(Journal), Encoding.UTF8);

        while (reader.ReadLine() is { } line)
        {
            if (line.Split(' ') is not [var act, var path, var expected, var expectedIdentity, var mirrorIdentity]
                || !Enum.TryParse<BackAct>(act, out var backAct)
                || !Enum.TryParse<PathKind>(expected, out var expectedKind))
            {
                throw new FormatException($"'{line}' is no step of a sync back");
            }

            var bytes = Convert.FromBase64String(path);

            steps.Add(new BackStep(
                backAct,
                Said(bytes),
                bytes,
                expectedKind,
                expectedIdentity == "-" ? null : Convert.FromHexString(expectedIdentity),
                mirrorIdentity == "-" ? null : Convert.FromHexString(mirrorIdentity)));
        }

        return steps;
    }

    /// <summary>
    /// Finishes the sync back a crash left part way in the mirror at <paramref name="place"/>, where its journal is there:
    /// each step applied again (<see cref="Applied"/>) to <paramref name="roots"/>, which repeats nothing done, from the mirror
    /// the crash left - kept until now - what a step left under its own name between its link and its rename removed
    /// (<see cref="TemporariesSwept"/>), one that cannot be said, and the journal removed. Where the mirror's files are gone,
    /// each step that needed one is said not applied; where the journal cannot be read, that is said. Never dropped
    /// silently.
    /// </summary>
    /// <returns>What was not applied; empty where nothing was pending.</returns>
    private static IReadOnlyList<LeftOutOf> FinishPending(IHeldNative native, BackRoots roots, string place)
    {
        var parent = System.IO.Path.GetDirectoryName(place)!;
        HeldDirectory own;

        try
        {
            using var above = HeldDirectory.Hold(native, parent, parent, make: false);

            if (above.KindOf(System.IO.Path.GetFileName(place)) != PathKind.Directory)
            {
                return [];
            }

            own = above.Below(System.IO.Path.GetFileName(place), make: false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [];
        }

        using (own)
        {
            if (own.KindOf(Journal) != PathKind.File)
            {
                return [];
            }

            List<LeftOutOf> left;

            try
            {
                var steps = Read(own);
                left = AppliedAll(native, roots, steps);
                left.AddRange(TemporariesSwept(native, roots, steps));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is FormatException)
            {
                left = [new LeftOutOf(string.Empty, $"a sync back of the mirror stopped part way and its journal could not be read ({ex.Message.TrimEnd('.')}): what git wrote over the mirror may not all be in the tree")];
            }

            own.DeleteFile(Journal);

            return left;
        }
    }
}

/// <summary>The mirror as listed (<see cref="TreeMirror.Listed"/>).</summary>
/// <param name="Tree">
/// Each directory of the mirror's work tree by its key: its path from the root as said, empty for the root; one with a name
/// that is no UTF-8 on the way after a NUL, which no told path holds. None where the work tree was not listed.
/// </param>
/// <param name="Git">Each directory of the mirror of the common directory, by its key.</param>
/// <param name="HasTree">Whether the mirror's work tree was listed: else its way back is weighed not at all.</param>
internal sealed record MirrorListing(IReadOnlyDictionary<string, ListedDirectory> Tree, IReadOnlyDictionary<string, ListedDirectory> Git, bool HasTree);

/// <summary>
/// One directory of the mirror as a listing read it (<see cref="TreeMirror.Listed"/>): how it stood, and each entry of it -
/// those a sync back weighs, and every other apart - kept for the next listing to take again, unread, while the directory
/// stands at the same times.
/// </summary>
/// <param name="identity">What told the directory from every other; null where the system cannot say.</param>
/// <param name="standing">How it stood as it was read.</param>
/// <param name="settled">Whether its times were older, as it was read, than any a change since could be given.</param>
internal sealed class ListedDirectory(byte[]? identity, HeldStanding standing, bool settled)
{
    /// <summary>Each entry a sync back weighs, by its key: its path from the mirror's root, as <see cref="MirrorListing.Tree"/> keys a directory.</summary>
    public Dictionary<string, MirrorEntry> Entries { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Each other entry, by its key: the work tree's own <c>.git</c> link, what a git directory's walk passes or leaves out, a
    /// lock git took. None is carried, but a change among them is a change of the directory: one git left in the mirror is
    /// taken away by the next sync, as the directory is listed again.
    /// </summary>
    public Dictionary<string, MirrorEntry> Others { get; } = new(StringComparer.Ordinal);

    /// <summary>Each directory of it the listing entered, as named: all the next listing enters of it where it takes it again.</summary>
    public List<HeldName> Directories { get; } = [];

    /// <summary>
    /// The key of each entry of it weighed with how it stood (<see cref="MirrorEntry.Weighed"/>): a file git locks to write
    /// that the mirror links, which a write in place changes with nothing of the directory's times - looked at again before
    /// the next listing takes this one again.
    /// </summary>
    public List<string> Weighs { get; } = [];

    /// <summary>
    /// Whether a listing may take this one again, unread, for the directory that is <paramref name="now"/> and stands as
    /// <paramref name="stands"/>: settled as it was read, the very directory, at the very times - nothing was made, removed or
    /// renamed in it since, as each of those moves them. What each of <see cref="Weighs"/> holds is looked at apart.
    /// </summary>
    public bool Stands(byte[]? now, HeldStanding stands)
        => settled && identity is not null && now is not null && now.AsSpan().SequenceEqual(identity)
            && stands.Written == standing.Written && stands.Changed == standing.Changed;

    /// <summary>Whether <paramref name="other"/> holds what this one does: the very same listing, or the same entries, each of the same kind and identity.</summary>
    public bool Holds(ListedDirectory other)
        => ReferenceEquals(this, other) || (Alike(Entries, other.Entries) && Alike(Others, other.Others));

    /// <summary>Whether two sets of entries hold the same names, each of the same kind and the same identity, told.</summary>
    private static bool Alike(Dictionary<string, MirrorEntry> one, Dictionary<string, MirrorEntry> other)
        => one.Count == other.Count
            && one.All(pair => other.TryGetValue(pair.Key, out var entry) && entry.Kind == pair.Value.Kind
                && entry.Identity is not null && pair.Value.Identity is not null && entry.Identity.AsSpan().SequenceEqual(pair.Value.Identity));
}

/// <summary>One entry of the mirror as listed.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Identity">What tells it from every other file: its device and inode; null where the system cannot say.</param>
/// <param name="Weighed">
/// For a file of a git directory git locks to write that the mirror links - the git directory's own, the very inode -
/// <paramref name="Identity"/> with its length and time as it stood (<see cref="TreeMirror"/>'s weighing); null for any other.
/// </param>
/// <param name="Bytes">Its path from the mirror's root, as the bytes of its names parted by <c>/</c>.</param>
internal readonly record struct MirrorEntry(PathKind Kind, byte[]? Identity, byte[]? Weighed, byte[] Bytes);

/// <summary>A directory of the mirror a sync back weighs (<see cref="TreeMirror.SyncBack"/>): its key, and its entries at the baseline and now - none on the side that holds no such directory.</summary>
/// <param name="Key">Its key, as <see cref="MirrorListing.Tree"/> keys it.</param>
/// <param name="Was">Its entries at the baseline.</param>
/// <param name="Now">Its entries now.</param>
internal readonly record struct DirectoryChange(string Key, IReadOnlyDictionary<string, MirrorEntry> Was, IReadOnlyDictionary<string, MirrorEntry> Now);

/// <summary>What a step of a sync back does (<see cref="BackStep"/>).</summary>
internal enum BackAct
{
    /// <summary>Removes the tree's entry.</summary>
    Remove,

    /// <summary>Makes a directory in the tree.</summary>
    Make,

    /// <summary>Puts the mirror's regular file in the tree.</summary>
    Put,

    /// <summary>Makes in the tree the link the mirror holds.</summary>
    Relink,

    /// <summary>Makes a directory in the git directory.</summary>
    GitMake,

    /// <summary>Links into the git directory a file git writes once, named by what it holds, where nothing is there.</summary>
    GitOnce,

    /// <summary>Puts the mirror's file in the git directory through its lock.</summary>
    GitPut,

    /// <summary>Removes the git directory's file through its lock.</summary>
    GitRemove,

    /// <summary>Makes a directory in a git directory the tree holds: an init's, made in the mirror's work tree.</summary>
    NestedGitMake,

    /// <summary>Links into a git directory the tree holds a file git writes once, named by what it holds, where nothing is there.</summary>
    NestedGitOnce,

    /// <summary>Puts the mirror's file in a git directory the tree holds through its lock.</summary>
    NestedGitPut,
}

/// <summary>How a file of a git directory is carried back (<see cref="TreeMirror"/>), as git writes it.</summary>
internal enum GitCarried
{
    /// <summary>Not at all: a lock git took, or a temporary of its object store, its own while it runs.</summary>
    Not,

    /// <summary>Written once and named by what it holds: linked where nothing is there under its name, never removed.</summary>
    Once,

    /// <summary>Written through its lock, as git writes it: put or removed so.</summary>
    Locked,
}

/// <summary>One step of a sync back (<see cref="TreeMirror.SyncBack"/>).</summary>
/// <param name="Act">What it does.</param>
/// <param name="Path">The entry's path from the tree's root, or from the common directory for a step of the git directory's, as said (<see cref="HeldName.Said"/>).</param>
/// <param name="Bytes">The same path as the bytes of its names parted by <c>/</c>: what the step is applied by.</param>
/// <param name="Expected">What the tree or the git directory held there at the baseline; the step is applied only where it still does.</param>
/// <param name="ExpectedIdentity">For a regular file it held, what told it from every other.</param>
/// <param name="MirrorIdentity">For what git wrote in the mirror, what tells it from every other.</param>
internal readonly record struct BackStep(BackAct Act, string Path, byte[] Bytes, PathKind Expected, byte[]? ExpectedIdentity, byte[]? MirrorIdentity);

/// <summary>What a sync back applies its steps to (<see cref="TreeMirror.SyncBack"/>).</summary>
/// <param name="Tree">The tree, whole.</param>
/// <param name="Work">The mirror's work tree, whole.</param>
/// <param name="Common">The common directory, whole; null where the mirror's place names none, as an earlier version left it.</param>
/// <param name="GitWork">The mirror of the common directory, whole.</param>
internal readonly record struct BackRoots(string Tree, string Work, string? Common, string GitWork)
{
    /// <summary>
    /// What the tree, and a git directory below it, are held from (<see cref="TreeMirror.Anchored"/>): the launch's tree for
    /// a tree met below it; the tree itself where null.
    /// </summary>
    public string? Anchor { get; init; }

    /// <summary>
    /// How a path of the common directory is said from the tree: after the tree's <c>.git</c> where the common directory is
    /// that, else after the common directory whole (<see cref="TreeMirror"/>).
    /// </summary>
    public string GitSaid => Common is { } common && string.Equals(System.IO.Path.TrimEndingDirectorySeparator(common), System.IO.Path.Join(Tree, GitFile.Name), PathCase.Compared)
        ? GitFile.Name
        : Common ?? GitFile.Name;

    /// <summary>How the way back says <paramref name="path"/> of the common directory (<see cref="GitSaid"/>), by <see cref="Below"/>.</summary>
    /// <param name="path">A path from the common directory, as a step says it (<see cref="BackStep.Path"/>).</param>
    public string SaidInGit(string path) => Below(GitSaid, path);

    /// <summary>
    /// How a mirror says <paramref name="name"/> below <paramref name="said"/>, the one owner of a mirror path's spelling,
    /// what it leaves out, narrows or copies on the way there as on the way back (<see cref="TreeMirror"/>): from the tree -
    /// a path of the tree, or of its <c>.git</c> - by its names parted by <c>/</c> on every system, as git names one; below
    /// a directory said whole - a common directory apart from the tree, an object directory an alternates names - as the
    /// system spells a whole path.
    /// </summary>
    /// <param name="said">The path above it as said: empty for the tree's root.</param>
    /// <param name="name">The name, or a path of names parted by <c>/</c>.</param>
    public static string Below(string said, string name)
        => said.Length == 0 ? name
            : System.IO.Path.IsPathFullyQualified(said) ? System.IO.Path.Join(said, name.Replace('/', System.IO.Path.DirectorySeparatorChar))
            : $"{said}/{name}";
}
