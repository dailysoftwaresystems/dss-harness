using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Git;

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
    private const string Journal = "sync-back";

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
    /// there. Walked on a stack of its own, never a recursion.
    /// </summary>
    private IEnumerable<(byte[] Bytes, LeftOutOf Said)> Nameable()
    {
        var pending = new Stack<(byte[] Prefix, string Said, Known Known)>();
        pending.Push(([], string.Empty, _known));

        while (pending.TryPop(out var at))
        {
            foreach (var (name, why) in at.Known.LeftOut)
            {
                yield return (Joined(at.Prefix, at.Known.Untold.TryGetValue(name, out var bytes) ? bytes : Encoding.UTF8.GetBytes(name)), new LeftOutOf(System.IO.Path.Join(at.Said, name), why));
            }

            foreach (var (name, below) in at.Known.Below.Where(pair => !Names.Equals(pair.Key, GitFile.Name)))
            {
                pending.Push((Joined(at.Prefix, Encoding.UTF8.GetBytes(name)), System.IO.Path.Join(at.Said, name), below));
            }
        }
    }

    /// <summary>
    /// Writes the file of pathspecs that gives a command over the mirror every path of the tree, from any directory of it
    /// (<c>:(top)</c>), but those the mirror leaves out (<see cref="LeftOutPaths"/>), each by its bytes as a name and never a
    /// pattern (<c>:(top,literal,exclude)</c>), each ended by a NUL - as git reads <c>--pathspec-from-file</c> with
    /// <c>--pathspec-file-nul</c>, where no name needs quoting and none is too long for a command line. Measured with git
    /// 2.56.0.windows.4: <c>git add -A -- ':(top)' ':(top,literal,exclude)a?b'</c> stages <c>axb</c> and leaves <c>a?b</c>,
    /// as git matches a pathspec literally first and then as a glob.
    /// </summary>
    /// <returns>The file, whole.</returns>
    /// <exception cref="IOException">It could not be written.</exception>
    internal string Pathspecs()
    {
        using var own = HeldDirectory.Hold(_native, _place, _place, make: false);

        own.Write(PathspecFile, stream =>
        {
            stream.Write(":(top)\0"u8);

            foreach (var path in LeftOutPaths())
            {
                stream.Write(":(top,literal,exclude)"u8);
                stream.Write(path);
                stream.WriteByte(0);
            }
        });

        return System.IO.Path.Join(_place, PathspecFile);
    }

    /// <summary>
    /// Forgets what the syncs knew of each directory of the mirror's work tree and of the mirror of the git directory, so the
    /// next syncs list every one: both were written by another than the sync.
    /// </summary>
    internal void Forget()
    {
        _known = new Known();
        _knownGit = new Known();
    }

    /// <summary>What a sync back applies its steps to: the tree and the mirror's work tree, the common directory and its mirror.</summary>
    private BackRoots Roots => new(_tree, Path, _commonDirectory, GitPath) { Anchor = _anchor };

    /// <summary>
    /// What the mirror holds now, listings by handles, O(entries): the mirror's work tree where <paramref name="tree"/> asks,
    /// and the mirror of the common directory always - each entry by its path from its root, what it is, what tells it from
    /// every other file (its device and inode), and for a regular file what told the tree's or the git directory's own from
    /// every other as the mirror took it - the same where it is linked, the real file's where it is a copy. The work tree's own
    /// <c>.git</c> link is left out, and so is what a git directory's walk passes or leaves out (<see cref="GitListed"/>) and
    /// every lock git took there; every file the tool made (<see cref="Known.Made"/>) is kept apart, by its identity alone
    /// (<see cref="MirrorListing.Made"/>). A name that is no UTF-8 is listed by its bytes, as the system gave them, and a
    /// directory so named entered by them (<see cref="HeldName.Bytes"/>): git can make one in a work tree, and the sync back
    /// carries it to the tree by them. The baseline a command that writes the tree or its git directory over the mirror is
    /// weighed against (<see cref="SyncBack"/>).
    /// </summary>
    /// <param name="cancellationToken">Stops the listing between entries.</param>
    /// <param name="tree">Whether the mirror's work tree is listed: false for a command that opens no name of it, which is not synced for it.</param>
    /// <exception cref="IOException">A directory of the mirror could not be held or listed.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal MirrorListing Listed(CancellationToken cancellationToken, bool tree = true)
    {
        var (entries, made) = tree
            ? ListedOf(Path, _known, (relative, entry) => !(relative.Length == 0 && Names.Equals(entry.Name, GitFile.Name)), git: false, cancellationToken)
            : (Entries: new Dictionary<string, MirrorEntry>(StringComparer.Ordinal), Made: new Dictionary<string, byte[]?>(StringComparer.Ordinal));
        var (git, gitMade) = ListedOf(GitPath, _knownGit, GitListed, git: true, cancellationToken);

        return new MirrorListing(entries) { Made = made, Git = git, GitMade = gitMade, HasTree = tree };
    }

    /// <summary>
    /// Whether the entry <paramref name="entry"/> of the mirror of the common directory, in its directory at
    /// <paramref name="relative"/>, is one a sync back weighs: a told name, which every file of git's has, never one the walk
    /// of a git directory passes in silence (<see cref="Passed"/>) or leaves out of one the work writes, never a lock git took
    /// - each the git's own while it runs, carried by none.
    /// </summary>
    private bool GitListed(string relative, HeldName entry)
    {
        var inGit = relative.Replace(System.IO.Path.DirectorySeparatorChar, '/');

        return entry.Told
            && !Passed(inGit, entry.Name, _gitMirrored)
            && !(inGit.Length == 0 && _gitMirrored && GitDirectoryOut(entry.Name) is not null)
            && !entry.Name.EndsWith(LockSuffix, StringComparison.Ordinal);
    }

    /// <summary>
    /// The listing of the mirror's directory <paramref name="root"/> (<see cref="Listed"/>), each entry <paramref name="held"/>
    /// keeps - given the path of the directory it is in from the root and the entry - and every file the tool made in it, as
    /// <paramref name="known"/> records them, apart. Of a git directory's (<paramref name="git"/>), what told each real file
    /// git locks to write from every other is weighed with how it stood (<see cref="Weighed(byte[], long, DateTime)"/>), as
    /// the way back weighs the git directory's file then (<see cref="AsAtBaseline"/>).
    /// </summary>
    private (Dictionary<string, MirrorEntry> Entries, Dictionary<string, byte[]?> Made) ListedOf(string root, Known known, Func<string, HeldName, bool> held, bool git, CancellationToken cancellationToken)
    {
        // Keyed as spelt, whatever the system takes for one: an entry git renamed to another letter case is a name gone and one
        // made, carried as a removal and a making - on a file system that takes one case for another, as macOS's and
        // Windows' do, the very file under its new spelling - never one entry that stood.
        var entries = new Dictionary<string, MirrorEntry>(StringComparer.Ordinal);
        var made = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        var top = HeldDirectory.Hold(_native, root, root, make: false);

        // Each directory entered, by the bytes of its path, and whether every name on the way to it is told.
        var at = new Stack<(byte[] Bytes, bool Told)>();
        at.Push(([], true));

        foreach (var step in HeldDirectory.WalkWhere(top, (_, entry, relative) => entry.Kind == PathKind.Directory && held(relative, entry), cancellationToken))
        {
            var (prefix, toldOnTheWay) = at.Peek();

            // Parted by '/' on every system, as every step of the way back reads a path (InNestedGit, Carried, Depth).
            var said = step.Relative.Length == 0 ? step.Entry.Said : step.Relative.Replace(System.IO.Path.DirectorySeparatorChar, '/') + "/" + step.Entry.Said;
            var bytes = Joined(prefix, step.Entry.Bytes ?? Encoding.UTF8.GetBytes(step.Entry.Name));
            var told = toldOnTheWay && step.Entry.Told;
            var key = Keyed(said, told);

            switch (step.Kind)
            {
                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    throw new IOException($"the mirror's '{said}' could not be listed: {step.Why?.Message}", step.Why);

                case HeldWalkKind.Left:
                    at.Pop();
                    break;

                case HeldWalkKind.Entering:
                    entries[key] = new MirrorEntry(PathKind.Directory, step.Child!.Identity(), told ? KnownOf(known, said)?.Identity : null, bytes);
                    at.Push((bytes, told));
                    break;

                default:
                    // What is no entry of the listing's: the work tree's own .git link, what a git directory's walk passes.
                    if (!held(step.Relative, step.Entry))
                    {
                        break;
                    }

                    var identity = step.Directory.IdentityOf(step.Entry);

                    // A file the tool made: never carried back, and what git did to it said.
                    if (told && IsMade(known, said))
                    {
                        made[said] = identity;
                        break;
                    }

                    entries[key] = new MirrorEntry(
                        step.Entry.Kind,
                        identity,
                        step.Entry.Kind switch
                        {
                            PathKind.File when git => (told ? CopiedFrom(known, said, weighed: true) : null) ?? (Carried(said) is GitCarried.Locked ? WeighedOf(step.Directory, step.Entry.Name) : identity),
                            PathKind.File => (told ? CopiedFrom(known, said, weighed: false) : null) ?? identity,
                            PathKind.Link when told && KnownOf(known, said[..Math.Max(0, said.LastIndexOf('/'))]) is { } holding && holding.Links.TryGetValue(step.Entry.Name, out var linked) => linked,
                            _ => null,
                        },
                        bytes);
                    break;
            }
        }

        return (entries, made);
    }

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
    /// listed: the mirror listed again, the two weighed - the work tree's (<see cref="Planned"/>) where the baseline lists it,
    /// and the git directory's (<see cref="PlannedGit"/>) - the plan journaled whole in the mirror's place before the first
    /// write, each step applied through held directories (<see cref="Applied"/>), the journal removed, and what the syncs knew
    /// forgotten, as the mirror was written by another. A step whose entry the work changed since the baseline - or whose
    /// name the mirror left out, which the tree holds as something git never saw - is not applied, nothing else changed for
    /// it, and said; and so is one of the git directory whose lock git's own protocol finds taken. Linear in the entries;
    /// never stopped part way once begun but by a crash, which the next hold of the mirror finishes (<see cref="Finished"/>).
    /// What the syncs knew is forgotten however it ends - a failure among it - as git wrote the mirror's directories whatever
    /// was carried, and a directory stood by the real one's times would else keep git's writes as the real one's.
    /// </summary>
    /// <param name="baseline">The mirror as it was listed before the command.</param>
    /// <returns>Each entry not applied, by its path and why.</returns>
    /// <exception cref="IOException">The mirror could not be listed again, or the journal not written: nothing was applied.</exception>
    internal IReadOnlyList<LeftOutOf> SyncBack(MirrorListing baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);

        try
        {
            // A copy git wrote in place is made a file of its own first, so the listing weighs it as git's write.
            if (baseline.HasTree)
            {
                Rewritten(Path, _known);
            }

            Rewritten(GitPath, _knownGit);

            var now = Listed(CancellationToken.None, baseline.HasTree);
            var links = new List<LeftOutOf>();
            var treeLinks = new List<LeftOutOf>();
            List<BackStep> steps = [.. baseline.HasTree ? Planned(baseline.Entries, now.Entries, treeLinks) : new List<BackStep>(), .. PlannedGit(baseline.Git, now.Git, links)];

            // A file the tool made that git rewrote or removed is the tool's, never carried, and said.
            var said = Roots.GitSaid;
            List<LeftOutOf> left = [.. MadeChanged(baseline.Made, now.Made, string.Empty), .. MadeChanged(baseline.GitMade, now.GitMade, said), .. links.Select(one => one with { Path = System.IO.Path.Join(said, one.Path) }), .. treeLinks];

            if (steps.Count > 0)
            {
                using (var own = HeldDirectory.Hold(_native, _place, _place, make: false))
                {
                    // Durable before the first step: a machine that stops part way finds the journal of what it began.
                    own.Write(Journal, stream => Journaled(stream, steps), durable: true);
                }

                left.AddRange(AppliedAll(_native, Roots, steps));

                using (var own = HeldDirectory.Hold(_native, _place, _place, make: false))
                {
                    own.DeleteFile(Journal);
                }
            }

            return left;
        }
        finally
        {
            Forget();
        }
    }

    /// <summary>Each file the tool made at the baseline that git rewrote or removed since, by its path after <paramref name="prefix"/>: said, never carried.</summary>
    private static IEnumerable<LeftOutOf> MadeChanged(IReadOnlyDictionary<string, byte[]?> baseline, IReadOnlyDictionary<string, byte[]?> now, string prefix)
        => baseline
            .Where(pair => !now.TryGetValue(pair.Key, out var after) || after is null || pair.Value is null || !after.AsSpan().SequenceEqual(pair.Value))
            .Select(pair => new LeftOutOf(System.IO.Path.Join(prefix, pair.Key), MadeNotCarried));

    /// <summary>
    /// The steps that carry <paramref name="now"/> to the tree, weighed against <paramref name="baseline"/>: removals first,
    /// the deepest first - an entry git removed, or one whose kind it changed - then what git made, the shallowest first - a
    /// directory, a regular file of another inode or none before, a link - so a directory is emptied before it is removed
    /// and made before anything goes into it. A regular file of the same inode is none: git wrote it through its link, or did
    /// not touch it. Each says what the tree held at the baseline, so a step is applied only where the tree still does. What
    /// git made inside a git directory the work tree holds - the repository an init made in the mirror - is carried last, as a
    /// git directory's is, by git's own lock protocol (<see cref="InNestedGit"/>): its directories, the shallowest first, what
    /// git writes once, then every other file through its lock; a link git made there, which it writes none of, not at all,
    /// said in <paramref name="links"/>.
    /// </summary>
    private static List<BackStep> Planned(IReadOnlyDictionary<string, MirrorEntry> baseline, IReadOnlyDictionary<string, MirrorEntry> now, List<LeftOutOf> links)
    {
        var removed = new List<BackStep>();
        var made = new List<BackStep>();
        var nestedDirectories = new List<BackStep>();
        var nestedOnce = new List<BackStep>();
        var nestedLocked = new List<BackStep>();

        foreach (var (key, was) in baseline)
        {
            if (!now.TryGetValue(key, out var stands) || stands.Kind != was.Kind)
            {
                removed.Add(new BackStep(BackAct.Remove, Unkeyed(key), was.Bytes, was.Kind, was.TreeIdentity, null));
            }
        }

        foreach (var (key, stands) in now)
        {
            var had = baseline.TryGetValue(key, out var was) && was.Kind == stands.Kind;
            var path = Unkeyed(key);

            if (InNestedGit(path) is { } inGit)
            {
                switch (stands.Kind)
                {
                    case PathKind.Directory when !had:
                        nestedDirectories.Add(new BackStep(BackAct.NestedGitMake, path, stands.Bytes, PathKind.None, null, null));
                        break;

                    case PathKind.File when (!had || !Same(was.Identity, stands.Identity)) && Carried(inGit) == GitCarried.Once:
                        nestedOnce.Add(new BackStep(BackAct.NestedGitOnce, path, stands.Bytes, PathKind.None, null, stands.Identity));
                        break;

                    case PathKind.File when (!had || !Same(was.Identity, stands.Identity)) && Carried(inGit) == GitCarried.Locked:
                        nestedLocked.Add(new BackStep(BackAct.NestedGitPut, path, stands.Bytes, had ? PathKind.File : PathKind.None, had ? was.TreeIdentity : null, stands.Identity));
                        break;

                    case PathKind.Link when !had || !Same(was.Identity, stands.Identity):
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

                case PathKind.File when !had || !Same(was.Identity, stands.Identity):
                    made.Add(new BackStep(BackAct.Put, path, stands.Bytes, had ? PathKind.File : PathKind.None, had ? was.TreeIdentity : null, stands.Identity));
                    break;

                case PathKind.Link when !had || !Same(was.Identity, stands.Identity):
                    made.Add(new BackStep(BackAct.Relink, path, stands.Bytes, had ? PathKind.Link : PathKind.None, had ? was.TreeIdentity : null, stands.Identity));
                    break;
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
    /// The steps that carry the mirror of the git directory as it is <paramref name="now"/> to the git directory, weighed
    /// against <paramref name="baseline"/>, each as git's own lock protocol has it carried (<see cref="Carried"/>): a file of
    /// git's it locks to write - a ref, <c>HEAD</c>, <c>packed-refs</c>, the index, a reflog git made, the list of a
    /// reftable's tables - put where the git directory still holds what it held at the baseline, or removed so where git
    /// removed it; an object, a pack or a reftable's table, written once and named by what it holds, linked where nothing is
    /// there under its name and never removed; a directory made, and never removed. Removals first, the deepest first, then
    /// the directories, the shallowest first, then what is written once, so no ref is put before the objects it names, then
    /// what is locked, then every reflog's step - put or removed - after every ref's, so none is carried where its ref was
    /// not (<see cref="AppliedAll"/>). A link git made there - git writes none - is not carried, and said in
    /// <paramref name="links"/>.
    /// </summary>
    private static List<BackStep> PlannedGit(IReadOnlyDictionary<string, MirrorEntry> baseline, IReadOnlyDictionary<string, MirrorEntry> now, List<LeftOutOf> links)
    {
        var removed = new List<BackStep>();
        var directories = new List<BackStep>();
        var once = new List<BackStep>();
        var locked = new List<BackStep>();

        foreach (var (key, was) in baseline)
        {
            if (was.Kind == PathKind.File && (!now.TryGetValue(key, out var stands) || stands.Kind != PathKind.File) && Carried(Unkeyed(key)) == GitCarried.Locked)
            {
                removed.Add(new BackStep(BackAct.GitRemove, Unkeyed(key), was.Bytes, PathKind.File, was.TreeIdentity, null));
            }
        }

        foreach (var (key, stands) in now)
        {
            var had = baseline.TryGetValue(key, out var was) && was.Kind == stands.Kind;
            var path = Unkeyed(key);

            switch (stands.Kind)
            {
                case PathKind.Directory when !had:
                    directories.Add(new BackStep(BackAct.GitMake, path, stands.Bytes, PathKind.None, null, null));
                    break;

                case PathKind.File when !had || !Same(was.Identity, stands.Identity):
                    switch (Carried(path))
                    {
                        case GitCarried.Once:
                            once.Add(new BackStep(BackAct.GitOnce, path, stands.Bytes, PathKind.None, null, stands.Identity));
                            break;

                        case GitCarried.Locked:
                            locked.Add(new BackStep(BackAct.GitPut, path, stands.Bytes, had ? PathKind.File : PathKind.None, had ? was.TreeIdentity : null, stands.Identity));
                            break;
                    }

                    break;

                case PathKind.Link when !had || !Same(was.Identity, stands.Identity):
                    links.Add(new LeftOutOf(path, GitLinkNotCarried));
                    break;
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
    /// of the object store (<c>objects/</c>), which git writes as new files and renames, and those it writes only through its
    /// lock and a rename - a ref (<c>refs/</c>, a reftable's <c>reftable/</c>), <c>HEAD</c>, <c>packed-refs</c>, the index,
    /// <c>shallow</c> and a configuration, a linked worktree's own of these in its record among them. A reflog git appends
    /// to, <c>FETCH_HEAD</c>, <c>ORIG_HEAD</c>, and a message or a state file git rewrites are among the rest, and so is any
    /// file a git to come writes that none of these names.
    /// </summary>
    private static bool WrittenInPlace(string path)
        => OwnNames(path) switch
        {
            ["objects", ..] or ["refs", ..] or ["reftable", ..] => false,
            ["HEAD" or "index" or "packed-refs" or "shallow" or "config" or "config.worktree"] => false,
            _ => true,
        };

    /// <summary>What the file <paramref name="name"/> of <paramref name="directory"/> holds, by its SHA-256, read through the handle a regular file alone is opened by.</summary>
    /// <exception cref="IOException">It is no regular file, or could not be read.</exception>
    private static byte[] Digest(HeldDirectory directory, string name)
    {
        using var read = directory.OpenRead(name);

        return SHA256.HashData(read);
    }

    /// <summary>
    /// Each copy the mirror holds below <paramref name="root"/>, as <paramref name="known"/> records them
    /// (<see cref="Known.Copies"/>), whose bytes git wrote in place since it was made (<see cref="Copy.Digest"/>) - a reflog
    /// it appended to, a <c>FETCH_HEAD</c> it rewrote, the very inode - made a file of its own before the mirror is listed
    /// again: its bytes written anew beside it and renamed over it, so the listing weighs it as git's write by the identity that
    /// changed, and the way back carries it by the same protocol as every other write. One git replaced or removed is listed
    /// as it stands. Linear in the copies' bytes.
    /// </summary>
    /// <exception cref="IOException">A directory of the mirror could not be held, or a copy read or made anew.</exception>
    private void Rewritten(string root, Known known)
    {
        var pending = new Stack<(HeldDirectory Directory, Known Known)>();
        pending.Push((HeldDirectory.Hold(_native, root, root, make: false), known));

        try
        {
            while (pending.TryPop(out var at))
            {
                using var directory = at.Directory;

                foreach (var (name, copy) in at.Known.Copies)
                {
                    if (directory.KindOf(name) == PathKind.File && !Digest(directory, name).AsSpan().SequenceEqual(copy.Digest))
                    {
                        // Written beside itself and renamed over itself (HeldDirectory.Write): the same bytes under a new inode.
                        directory.CopyInto(name, directory, name);
                    }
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
    /// (<c>objects/pack/pack-*</c>), a reftable's table (<c>reftable/</c> but its <c>tables.list</c>) and a commit graph's
    /// layer (<c>objects/info/commit-graphs/graph-*</c>), each written once and named by what it holds, linked where nothing
    /// is there; a lock git took, and a temporary of its object store (<c>tmp_*</c>, <c>incoming-*</c>), its own while it runs,
    /// not at all; every other file through its lock, as git writes one.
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
            _ => GitCarried.Locked,
        };
    }

    /// <summary>
    /// Each of <paramref name="steps"/> applied in order (<see cref="Applied"/>); those not applied, said. A reflog records the
    /// moves of the refs git writes it beside, under their locks: where a ref's step was not carried, no reflog's is, so none
    /// records a move the git directory never made - every reflog's step comes after every ref's (<see cref="PlannedGit"/>).
    /// </summary>
    private static List<LeftOutOf> AppliedAll(IHeldNative native, BackRoots roots, IReadOnlyList<BackStep> steps)
    {
        var left = new List<LeftOutOf>();
        var refLeft = false;

        foreach (var step in steps)
        {
            if (refLeft && step.Act is BackAct.GitPut or BackAct.GitRemove && InLogs(step.Path))
            {
                left.Add(GitNotApplied(roots, step, ReflogNotCarried));
                continue;
            }

            if (Applied(native, roots, step) is { } notApplied)
            {
                left.Add(notApplied);
                refLeft |= OfRef(step);
            }
        }

        return left;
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
    /// a journal applied again repeats nothing. Each path said from the tree (<see cref="BackRoots.GitSaid"/>).
    /// </summary>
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
    /// weighed against the baseline, and the lock renamed over it; the lock taken away where the file changed since, or
    /// the rename failed.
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return into.KindOf(locked) != PathKind.None ? LockHeld(locked) : $"it could not be locked: {ex.Message.TrimEnd('.')}";
            }
        }

        try
        {
            if (!AsAtBaseline(into, entry, into.KindOf(entry), step))
            {
                return ChangedMeanwhile + Unlocked(into, locked, step.MirrorIdentity);
            }

            into.Move(locked, into, entry);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"it could not be written: {ex.Message.TrimEnd('.')}{Unlocked(into, locked, step.MirrorIdentity)}";
        }
    }

    /// <summary>
    /// A file of the git directory's that git removed, removed from <paramref name="into"/> through its lock: the file itself
    /// hard-linked as <c>&lt;name&gt;.lock</c>, which fails where anything is there, then weighed against the baseline, and
    /// the file and its lock removed; the lock taken away where the file changed since.
    /// </summary>
    /// <returns>Why it was not removed; null where it was, or was already.</returns>
    private static string? Unlinked(HeldDirectory into, HeldName entry, BackStep step)
    {
        var locked = entry.Name + LockSuffix;
        var ours = Same(WeighedOf(into, locked), step.ExpectedIdentity);

        if (into.KindOf(entry) == PathKind.None)
        {
            // Gone already; a lock of the tool's a crash left after the removal taken away.
            var kept = ours ? Unlocked(into, locked, step.ExpectedIdentity, weighed: true) : string.Empty;

            return kept.Length == 0 ? null : $"it was removed{kept}";
        }

        if (!ours)
        {
            try
            {
                into.Link(entry, into, locked);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return into.KindOf(locked) != PathKind.None ? LockHeld(locked) : $"it could not be locked: {ex.Message.TrimEnd('.')}";
            }
        }

        if (!AsAtBaseline(into, entry, into.KindOf(entry), step))
        {
            return ChangedMeanwhile + Unlocked(into, locked, step.ExpectedIdentity, weighed: true);
        }

        into.DeleteFile(entry);
        into.DeleteFile(locked);
        return null;
    }

    /// <summary>
    /// Takes away the lock <paramref name="locked"/> of <paramref name="into"/> where it is the tool's - a link of
    /// <paramref name="identity"/>, told as a listing of the git directory tells it where <paramref name="weighed"/>
    /// (<see cref="WeighedOf"/>) - and nothing else.
    /// </summary>
    /// <returns>Nothing where it was taken away or was another's; where it could not be, what to add to why the step was not carried.</returns>
    private static string Unlocked(HeldDirectory into, string locked, byte[]? identity, bool weighed = false)
    {
        try
        {
            if (Same(weighed ? WeighedOf(into, locked) : into.IdentityOf(locked), identity))
            {
                into.DeleteFile(locked);
            }

            return string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"; and its lock '{locked}', the tool's, could not be taken away ({ex.Message.TrimEnd('.')}): git there waits on it until it is removed";
        }
    }

    /// <summary>Why a step of the git directory's whose lock is held is not carried.</summary>
    private static string LockHeld(string locked)
        => $"'{locked}' is there: a git of the work's holds the lock, or the work put something in its place, and git's own protocol carries nothing over it";

    /// <summary>A step of the git directory's not applied, said by its path from the tree and why.</summary>
    private static LeftOutOf GitNotApplied(BackRoots roots, BackStep step, string why) => new(System.IO.Path.Join(roots.GitSaid, step.Path), why);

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
        if (into.KindOf(temporary) is PathKind.File or PathKind.Link)
        {
            into.DeleteFile(temporary);
        }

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
        catch (Exception ex) when (!link && ex is IOException or UnauthorizedAccessException)
        {
            // The system refused the link: the bytes, written beside and renamed over it below.
            from.CopyInto(entry, into, temporary);
        }

        try
        {
            into.Move(temporary, into, entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The rename refused: what the step made under its own name goes. A fault of another kind leaves it, as a crash
            // does, for the finish to find by that name.
            Gone(into, temporary);
            throw;
        }

        return null;
    }

    /// <summary>
    /// The name a step that puts a file or a link in the tree (<see cref="Placed"/>) makes it under first, beside the entry,
    /// before renaming it over the entry: the entry's name and a token of the step's own - what it does, its path's bytes
    /// and the identity of git's entry in the mirror - the same each time the step is applied, so the finish of a sync back
    /// a crash stopped between a step's link and its rename finds what it left by its name (<see cref="FinishPending"/>).
    /// </summary>
    private static string Temporary(HeldName entry, BackStep step)
    {
        var token = SHA256.HashData([.. Encoding.UTF8.GetBytes(step.Act.ToString()), 0, .. step.Bytes, 0, .. step.MirrorIdentity ?? []]);

        return $"{(entry.Told ? entry.Name : "untold")}.dssharness-{Convert.ToHexString(token, 0, 8).ToLowerInvariant()}";
    }

    /// <summary>
    /// Removes what a crash between the link and the rename of a step of <paramref name="steps"/> that puts a file or a link
    /// in the tree left under the step's own name (<see cref="Temporary"/>) - a file or a link alone, never a directory - where
    /// the step, applied again, did not rename it: it found its entry done already, changed since or gone from the mirror.
    /// </summary>
    private static void TemporariesSwept(IHeldNative native, BackRoots roots, IReadOnlyList<BackStep> steps)
    {
        foreach (var step in steps.Where(step => step.Act is BackAct.Put or BackAct.Relink))
        {
            var names = Named(step.Bytes);
            HeldDirectory? into = null;

            try
            {
                into = Along(native, roots.Anchor ?? roots.Tree, roots.Tree, names);
                var temporary = Temporary(names[^1], step);

                if (into.KindOf(temporary) is PathKind.File or PathKind.Link)
                {
                    into.DeleteFile(temporary);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The step's directory is gone or no longer one: nothing of the step's is left in it.
            }
            finally
            {
                into?.Dispose();
            }
        }
    }

    /// <summary>Whether the links named <paramref name="entry"/> of <paramref name="from"/> and <paramref name="into"/> say the same: as they lead, for a told name; byte for byte, for one that is no UTF-8.</summary>
    private static bool SameLink(HeldDirectory from, HeldDirectory into, HeldName entry)
        => entry.Told ? Equals(into.LinkOf(entry.Name), from.LinkOf(entry.Name)) : Same(into.LinkSays(entry), from.LinkSays(entry));

    /// <summary>
    /// Whether the entry <paramref name="entry"/> of <paramref name="into"/>, of <paramref name="kind"/>, is what
    /// <paramref name="step"/> says the tree held at the baseline: of the same kind, and the very inode - a file by the one
    /// the mirror took, a link or a directory by the one the sync held, where the system told it - so one the work made anew
    /// meanwhile, a link re-aimed or a directory removed and made again, is not.
    /// </summary>
    private static bool AsAtBaseline(HeldDirectory into, HeldName entry, PathKind kind, BackStep step)
        => kind == step.Expected
            && (step.Expected == PathKind.File
                ? Same(step.Act is BackAct.GitPut or BackAct.GitRemove ? WeighedOf(into, entry.Name) : into.IdentityOf(entry), step.ExpectedIdentity)
                : step.ExpectedIdentity is null || Same(into.IdentityOf(entry), step.ExpectedIdentity));

    /// <summary>
    /// What tells a file of a git directory as it stands from what it was (<see cref="BackAct.GitPut"/>,
    /// <see cref="BackAct.GitRemove"/>): <paramref name="identity"/>, and its length and when it was last written - so a file
    /// written in place, the very inode, a reflog appended to or a <c>FETCH_HEAD</c> rewritten, is told another; null where
    /// nothing tells it.
    /// </summary>
    private static byte[]? Weighed(byte[]? identity, long length, DateTime written)
        => identity is null ? null : [.. identity, .. BitConverter.GetBytes(length), .. BitConverter.GetBytes(written.Ticks)];

    /// <summary>The file <paramref name="name"/> of <paramref name="directory"/> as it stands, weighed (<see cref="Weighed(byte[], long, DateTime)"/>); null where nothing is there.</summary>
    private static byte[]? WeighedOf(HeldDirectory directory, string name)
        => directory.StandingOf(name) is { } standing ? Weighed(directory.IdentityOf(name), standing.Length, standing.Written) : null;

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
    /// <paramref name="known"/> records it (<see cref="Known.Copies"/>) - with how it stood when copied where
    /// <paramref name="weighed"/> (<see cref="Weighed(byte[], long, DateTime)"/>); null where it holds the very inode.
    /// </summary>
    private static byte[]? CopiedFrom(Known known, string path, bool weighed)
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

        return !known.Copies.TryGetValue(names[^1], out var copy) ? null : weighed ? Weighed(copy.Identity, copy.Length, copy.Written) : copy.Identity;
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
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true) { NewLine = "\n" };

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
    }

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
    /// (<see cref="TemporariesSwept"/>), and the journal removed. Where the mirror's files are gone, each step that needed
    /// one is said not applied; where the journal cannot be read, that is said. Never dropped silently.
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
                TemporariesSwept(native, roots, steps);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
            {
                left = [new LeftOutOf(string.Empty, $"a sync back of the mirror stopped part way and its journal could not be read ({ex.Message.TrimEnd('.')}): what git wrote over the mirror may not all be in the tree")];
            }

            own.DeleteFile(Journal);

            return left;
        }
    }
}

/// <summary>The mirror as listed (<see cref="TreeMirror.Listed"/>).</summary>
/// <param name="Entries">Each entry of the mirror's work tree by its path from its root as said; one with a name that is no UTF-8 on the way after a NUL, which no told path holds. None where the work tree was not listed.</param>
internal sealed record MirrorListing(IReadOnlyDictionary<string, MirrorEntry> Entries)
{
    /// <summary>Each file the tool made in the mirror's work tree, by its path as said, with what tells it from every other: never carried to the tree.</summary>
    public IReadOnlyDictionary<string, byte[]?> Made { get; init; } = new Dictionary<string, byte[]?>();

    /// <summary>Each entry of the mirror of the common directory, by its path from it as said.</summary>
    public IReadOnlyDictionary<string, MirrorEntry> Git { get; init; } = new Dictionary<string, MirrorEntry>();

    /// <summary>Each file the tool made in the mirror of the common directory - its configuration, its alternates - by its path from it: never carried.</summary>
    public IReadOnlyDictionary<string, byte[]?> GitMade { get; init; } = new Dictionary<string, byte[]?>();

    /// <summary>Whether the mirror's work tree was listed: else its way back is weighed not at all.</summary>
    public bool HasTree { get; init; } = true;
}

/// <summary>One entry of the mirror as listed.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Identity">What tells it from every other file: its device and inode; null where the system cannot say.</param>
/// <param name="TreeIdentity">For a regular file, what told the real one - the tree's, or the git directory's - from every other as the mirror took it; null for any other.</param>
/// <param name="Bytes">Its path from the mirror's root, as the bytes of its names parted by <c>/</c>.</param>
internal readonly record struct MirrorEntry(PathKind Kind, byte[]? Identity, byte[]? TreeIdentity, byte[] Bytes);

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
    public string GitSaid => Common is { } common && string.Equals(System.IO.Path.TrimEndingDirectorySeparator(common), System.IO.Path.Join(Tree, GitFile.Name), HeldDirectory.NamesCompared)
        ? GitFile.Name
        : Common ?? GitFile.Name;
}
