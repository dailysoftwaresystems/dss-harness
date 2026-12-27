using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Results;
using System.Globalization;

namespace DssHarness.Core.Sync;

/// <summary>
/// What one sync would do to a host's copy. What it overwrites, removes before the writes and leaves emptied is set by
/// <see cref="Between"/> alone, from what it deletes and the directories holding nothing the copy's reading names - left by
/// a removal of the sync's own refused or cut off, or made and left empty by anything else (<see cref="SyncManifest.Hollow"/>,
/// where they come from): a plan made otherwise names none, so nothing goes that the bound on deletions and
/// <c>sync.neverTransfer</c> did not see.
/// </summary>
/// <param name="Writes">
/// Files whose content differs, or which the copy does not have, or holds otherwise in whether the file can be run
/// (<see cref="SyncEntry.RunsOtherwise"/>, <see cref="RunningAlone"/>).
/// </param>
/// <param name="Deletes">Files the copy has and the source does not.</param>
/// <param name="Unchanged">
/// Files already identical. Counted rather than listed, and never rewritten: an unchanged file that
/// is rewritten gets a new modification time, and an incremental build decides what is stale by
/// ordering timestamps. Rewriting everything either rebuilds everything or, worse, leaves a source
/// looking older than the object built from it and the build reports a stale binary as success.
/// </param>
public sealed record SyncPlan(
    IReadOnlyList<SyncEntry> Writes,
    IReadOnlyList<string> Deletes,
    int Unchanged)
{
    /// <summary>
    /// The paths among <see cref="Writes"/> that the copy already had, holding something else.
    /// </summary>
    /// <remarks>
    /// Told apart from a file the copy never had, which is the other half of <see cref="Writes"/> and
    /// costs nobody anything. These are the ones where something is lost: an edit made in the copy and
    /// never committed reads exactly like a file that was simply never there, and a report that did not
    /// separate them would say "would write" over work about to disappear.
    /// </remarks>
    public IReadOnlyList<string> Overwrites { get; private init; } = [];

    /// <summary>
    /// The paths among <see cref="Writes"/> the copy already had holding the same, and otherwise only in whether the file can
    /// be run: written again as any write is, so the file lands with it. No content is lost by one, so none is in
    /// <see cref="Overwrites"/>.
    /// </summary>
    public IReadOnlyList<string> RunningAlone { get; private init; } = [];

    /// <summary>
    /// The directories this plan's deletions leave with no file the source has: each directory a deleted
    /// file was in, where the source keeps nothing at any depth - but those <see cref="Cleared"/> names,
    /// which go before the writes - and each directory the copy holds that holds nothing at all
    /// (<see cref="SyncManifest.Hollow"/>) where the source keeps nothing - left by a removal of the sync's own refused or
    /// cut off, or made and left empty by anything else, a leg's work among them.
    /// </summary>
    /// <remarks>
    /// What the copy may have to remove once the deletions are done; with <see cref="Cleared"/>, removed before the writes,
    /// all a sync may call emptied: a directory still holding a file the source has is no part of either, however many of
    /// its files went.
    /// Every deleted file's directory used to be taken for one, and the host, finding the source's own
    /// files still in it, warned that it "held only files this sync does not manage" - naming files a
    /// consumer then found identical to the source's, byte for byte.
    /// </remarks>
    public IReadOnlyList<string> Emptied { get; private init; } = [];

    /// <summary>
    /// The deletions among <see cref="Deletes"/> that stand where the source has the other kind of thing, which go before
    /// any write: a file of the copy where the source has a directory, a write's way running through it; and each file of
    /// the copy inside a directory where the source has a file; and a file of the copy that is a written file's own place in
    /// another spelling the copy's file system finds as the same (<see cref="SyncManifest.Names"/>), which
    /// the write would land in and its deletion after the write take away. The copy's own manifest names each, so each is the sync's
    /// to remove, as it would once the writes were done; written first, the source's file or directory would meet it, and
    /// the same run would meet it again. The rest of <see cref="Deletes"/> follow the writes.
    /// </summary>
    public IReadOnlyList<string> Displaced { get; private init; } = [];

    /// <summary>
    /// The directories the <see cref="Displaced"/> files inside a directory where the source has a file were in, and each
    /// directory there that holds nothing at all (<see cref="SyncManifest.Hollow"/>) - left by an earlier sync's removal
    /// refused or cut off, or made and left empty by anything else, a leg's work among them: each removed where it holds nothing once they are gone - and each above it that it empties in turn -
    /// before that file is written. One that still holds what the copy's manifest does not name - what
    /// <c>sync.neverTransfer</c> keeps there - stays, and the write that meets it is refused naming it.
    /// </summary>
    public IReadOnlyList<string> Cleared { get; private init; } = [];

    /// <summary>
    /// The directories of the copy holding nothing at all (<see cref="SyncManifest.Hollow"/>, where they come from: a removal
    /// of the sync's own refused or cut off, or anything else that made one and left it empty) that the plan may remove - none
    /// a deletion protects. Those among <see cref="Emptied"/> and <see cref="Cleared"/> are said, as each is removed, refused or
    /// warned of, to have held nothing, where the rest of those two the deletions emptied (<see cref="Pruned"/>).
    /// </summary>
    public IReadOnlyList<string> Hollow { get; private init; } = [];

    /// <summary>
    /// The directories the copy spells otherwise than the tree, in a spelling its file system finds as the same
    /// (<see cref="SyncManifest.Names"/>), on the way to a file the tree holds - each renamed to the tree's
    /// spelling before any removal or write, those above it first, so the writes land in, and the copy reads back as, the
    /// tree's spelling. Left as the copy spelt it, a write into it would land under the copy's spelling, which such a file
    /// system keeps, and the copy would differ from the tree on every run. The rest of the plan
    /// reads the copy as it is once they are renamed: a file of the tree the copy holds there is unchanged, never written and
    /// deleted again.
    /// </summary>
    public IReadOnlyList<RespeltDirectory> Respelt { get; private init; } = [];

    /// <summary>
    /// On a copy whose file system finds names in any case (<see cref="SyncManifest.NamesIgnoreCase"/>), or takes two of the
    /// tree's for one (<see cref="SyncManifest.Taken"/>), the first place the
    /// tree itself spells two such ways - a directory, a file or a link, or a file's name and a directory's - as the
    /// first of its paths that walks it spells it, and as the first after that spells it otherwise: which such a copy holds
    /// as one place, so it could never read back as the tree; <see langword="null"/>
    /// where the tree spells each place one way, or the copy keeps the two apart.
    /// </summary>
    internal LandingTwice.TwoSpellings? SpeltTwice { get; private init; }

    /// <summary>
    /// The links the copy holds, as this plan reads the copy - each directory it renames to the tree's spelling read so
    /// (<see cref="Respelt"/>) - and found among the plan's paths as the copy's file system finds names
    /// (<see cref="SyncManifest.Names"/>): what <see cref="WritesThrough"/> and <see cref="IsBeyondALink"/> read.
    /// </summary>
    private CopyLinks Linked { get; init; } = CopyLinks.None;

    /// <summary>
    /// Every path this plan acts on, relative to the copy's root, in the order the carrying acts on them: each way it
    /// renames, as the copy spells it and as the tree does (<see cref="Respelt"/>), each file it deletes before the writes
    /// (<see cref="Displaced"/>), each directory it removes before the writes (<see cref="Cleared"/>), each file it writes,
    /// each file it deletes after them (<see cref="DeletedAfterTheWrites"/>), and each directory left holding nothing
    /// (<see cref="Emptied"/>) - what the copy's machine admits before any of it is carried
    /// (<see cref="ISyncTransport.AdmitAsync"/>), the first it refuses the first the carrying would have met. Made in one
    /// pass over the plan.
    /// </summary>
    public IReadOnlyList<string> Named
        => [.. Respelt.SelectMany(way => new[] { way.Path, way.To }), .. Displaced, .. Cleared, .. Writes.Select(entry => entry.Path), .. DeletedAfterTheWrites, .. Emptied];

    /// <summary>
    /// The deletions that follow the writes: <see cref="Deletes"/> but those <see cref="Displaced"/>, which go before them,
    /// in the order of <see cref="Deletes"/>. The one reading of them, which the carrying deletes and <see cref="Named"/>
    /// names. Made in one pass over each.
    /// </summary>
    public IReadOnlyList<string> DeletedAfterTheWrites
    {
        get
        {
            var displaced = new HashSet<string>(Displaced, StringComparer.Ordinal);

            return [.. Deletes.Where(path => !displaced.Contains(path))];
        }
    }

    /// <summary>Whether the copy already matches the source.</summary>
    public bool IsUpToDate => Writes.Count == 0 && Deletes.Count == 0 && Respelt.Count == 0;

    /// <summary>
    /// <paramref name="directories"/> - <see cref="Emptied"/> or <see cref="Cleared"/> - each with whether it held nothing as
    /// the copy was read (<see cref="Hollow"/>), as the copy is asked to remove them.
    /// </summary>
    /// <param name="directories">Directories of this plan.</param>
    public IReadOnlyList<PrunedDirectory> Pruned(IReadOnlyList<string> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);

        var hollow = Hollow.ToHashSet(StringComparer.Ordinal);

        return [.. directories.Select(directory => new PrunedDirectory(directory, hollow.Contains(directory)))];
    }

    /// <summary>
    /// Compares a source manifest with a copy's and decides what to write and what to delete.
    /// </summary>
    /// <param name="source">The tree being synced from, as the sync read it.</param>
    /// <param name="destination">The copy as it stands.</param>
    /// <param name="exclusions">What is withheld from transfer and protected from deletion.</param>
    /// <returns>The plan, before its deletion bound has been checked.</returns>
    /// <remarks>
    /// Files are compared by content and size, and by whether each can be run where both sides keep that, never by timestamp order. Nothing here compares two
    /// times taken at different moments or on different machines: one host this tool serves steps
    /// its clock forward by about 25 seconds every few seconds, and a file written after a marker
    /// can carry a stamp from before it.
    /// </remarks>
    public static SyncPlan Between(SyncManifest source, SyncManifest destination, SyncExclusions exclusions)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(exclusions);

        // On a copy that finds names in any case, or takes two of these for one, a directory it spells otherwise than the tree
        // is renamed first, and the copy read as it then is: what it holds there is the tree's file in its own place, compared
        // exactly from here on.
        IReadOnlyList<RespeltDirectory> respelt = [];
        LandingTwice.TwoSpellings? speltTwice = null;

        if (destination.NamesIgnoreCase || destination.Taken.Count > 0)
        {
            var spellings = new Spellings(destination);

            spellings.Walk(source.Paths);
            spellings.Place(source.Links);
            speltTwice = spellings.SpeltTwice;

            if (spellings.Respelt.Count > 0)
            {
                respelt = spellings.Respelt;
                destination = spellings.Read(destination);
            }
        }

        var writes = new List<SyncEntry>();
        var overwrites = new List<string>();
        var runningAlone = new List<string>();
        var unchanged = 0;

        foreach (var path in source.Paths)
        {
            var entry = source.Entries[path];
            var had = destination.Entries.TryGetValue(path, out var existing);

            var same = had && existing!.Identity == entry.Identity;

            if (same && !SyncEntry.RunsOtherwise(entry.Executable, existing!.Executable))
            {
                unchanged++;
                continue;
            }

            if (had)
            {
                (same ? runningAlone : overwrites).Add(path);
            }

            writes.Add(entry);
        }

        var deletes = destination.Paths
            .Where(path => !source.Entries.ContainsKey(path))
            .Where(path => !exclusions.IsProtectedFromDeletion(path))
            .ToList();

        // The directories holding nothing that the sync may remove, as it may the files: never one deletion protects, nor one
        // the tree keeps with no file in it.
        var kept = source.Kept.ToHashSet(destination.Names);
        var hollow = destination.Hollow.Where(directory => !exclusions.IsProtectedFromDeletion(directory) && !kept.Contains(directory)).ToList();

        if (deletes.Count == 0 && hollow.Count == 0)
        {
            return new SyncPlan(writes, deletes, unchanged) { Overwrites = overwrites, RunningAlone = runningAlone, Respelt = respelt, SpeltTwice = speltTwice, Linked = new(destination) };
        }

        // Names compared as places of the copy as its file system compares them: a case-only difference on a copy that finds
        // names in any case is one place, never a write the deletion after it takes away.
        var deleted = new DeletedNames(deletes, hollow, destination.Names);
        var (displaced, cleared) = deleted.OtherKinds(writes);

        // A directory the tree keeps is held as one with a file in it is, and each above it.
        var emptied = deleted.Emptied(source.Entries.Keys.Concat(source.Kept.Select(directory => directory + "/.")));

        return new SyncPlan(writes, deletes, unchanged)
        {
            Overwrites = overwrites,
            RunningAlone = runningAlone,
            Emptied = emptied,
            Displaced = displaced,
            Cleared = cleared,
            Hollow = hollow,
            Respelt = respelt,
            SpeltTwice = speltTwice,
            Linked = new(destination),
        };
    }

    /// <summary>
    /// One trie of the copy's links by their names, found as the copy's file system finds names: a path is beyond a link where
    /// a directory on its way is one, told by walking its names once - linear in the links' names and the path's, never each
    /// path against each link.
    /// </summary>
    private sealed class CopyLinks
    {
        /// <summary>No links: a plan made of a copy holding none.</summary>
        public static readonly CopyLinks None = new([], StringComparer.Ordinal);

        private readonly Node _root;

        /// <summary>The copy's links, as the plan reads it.</summary>
        /// <param name="copy">The copy's reading, as the plan reads it.</param>
        public CopyLinks(SyncManifest copy)
            : this(copy.Links, copy.Names)
        {
        }

        private CopyLinks(IReadOnlyList<string> links, StringComparer names)
        {
            _root = new Node(names);
            Links = links;

            foreach (var link in links)
            {
                var node = _root;

                foreach (var name in link.Split('/'))
                {
                    Work.Step();
                    node = node.Below(name);
                }

                node.Link ??= link;
            }
        }

        /// <summary>The links, in the copy's order.</summary>
        public IReadOnlyList<string> Links { get; }

        /// <summary>
        /// The link <paramref name="path"/> is beyond - a directory on its way that is one - as the plan reads the copy;
        /// <see langword="null"/> where none is. At a link's own name is not beyond it: a file written there replaces it.
        /// </summary>
        public string? Beyond(string path)
        {
            var node = _root;
            var start = 0;

            for (var slash = path.IndexOf('/', start); slash >= 0; slash = path.IndexOf('/', start))
            {
                Work.Step();

                if (node.Find(path[start..slash]) is not { } next)
                {
                    return null;
                }

                if (next.Link is { } link)
                {
                    return link;
                }

                node = next;
                start = slash + 1;
            }

            return null;
        }

        /// <summary>A name of the trie, with the names below it.</summary>
        private sealed class Node(StringComparer names)
        {
            private Dictionary<string, Node>? _below;

            /// <summary>The link that ends here, where one does.</summary>
            public string? Link { get; set; }

            public Node Below(string name)
            {
                _below ??= new(names);

                if (!_below.TryGetValue(name, out var node))
                {
                    node = new Node(names);
                    _below.Add(name, node);
                }

                return node;
            }

            public Node? Find(string name) => _below is not null && _below.TryGetValue(name, out var node) ? node : null;
        }
    }

    /// <summary>
    /// One trie of a plan's deletions' names and of the hollow directories' it may remove, through which the plan finds what stands as the other kind
    /// (<see cref="DeletedNames.OtherKinds"/>) and which directories the rest of the deletions leave emptied
    /// (<see cref="DeletedNames.Emptied"/>): each
    /// deletion's and hollow directory's names put in once, each write's and each source file's names looked up once, and each place below a written
    /// file's walked once - so the work grows with the names the plan holds, never with how many deletions lie below a write
    /// or along its way, nor with how deep a path's directories go.
    /// </summary>
    private sealed class DeletedNames
    {
        /// <summary>The deletions, each a file the copy's manifest names and the source does not have.</summary>
        private readonly IReadOnlyList<string> _deletes;

        /// <summary>
        /// The place one name below a place: place 0 is the copy's root, every other one name below the place it is reached
        /// from - a name found as the copy's file system finds it (<see cref="PlaceNames"/>).
        /// </summary>
        private readonly Dictionary<(int Above, string Name), int> _next;

        /// <summary>The deletion that ends at each place, where one does; -1 where none does.</summary>
        private readonly List<int> _ending = [-1];

        /// <summary>The places one name below each place, where there are any.</summary>
        private readonly List<List<int>?> _below = [null];

        /// <summary>The place each place is one name below; the root's is itself.</summary>
        private readonly List<int> _above = [0];

        /// <summary>The place each deletion ends at, by its index.</summary>
        private readonly List<int> _ends = [];

        /// <summary>The directories of the copy that hold nothing at all, each the sync's to remove.</summary>
        private readonly IReadOnlyList<string> _hollow;

        /// <summary>The place each hollow directory ends at, by its index.</summary>
        private readonly List<int> _hollowEnds = [];

        /// <summary>The hollow directory that ends at each place, where one does; -1 where none does.</summary>
        private readonly List<int> _hollowAt = [-1];

        /// <summary>
        /// The places <see cref="OtherKinds"/> took before the writes: each whose deletion is on a write's way, and each at or
        /// below a written file's place (<see cref="SyncPlan.Displaced"/>).
        /// </summary>
        private readonly bool[] _taken;

        /// <summary>Puts each deletion's and each hollow directory's names in once.</summary>
        /// <param name="deletes">What the copy's manifest names and the source does not have, each a file.</param>
        /// <param name="hollow">The directories of the copy that hold nothing at all, which deletion protects none of.</param>
        /// <param name="names">How the copy's file system finds a name (<see cref="SyncManifest.NamesIgnoreCase"/>).</param>
        public DeletedNames(IReadOnlyList<string> deletes, IReadOnlyList<string> hollow, StringComparer names)
        {
            _next = new(new PlaceNames(names));
            _deletes = deletes;
            _hollow = hollow;

            for (var index = 0; index < deletes.Count; index++)
            {
                var place = Put(deletes[index]);

                _ending[place] = index;
                _ends.Add(place);
            }

            for (var index = 0; index < hollow.Count; index++)
            {
                var place = Put(hollow[index]);

                _hollowAt[place] = index;
                _hollowEnds.Add(place);
            }

            _taken = new bool[_ending.Count];
        }

        /// <summary>The place <paramref name="path"/> ends at, each of its names put in where it is not yet.</summary>
        /// <param name="path">A path of the copy, its names joined by '/'.</param>
        private int Put(string path)
        {
            var place = 0;

            foreach (var name in NamesOf(path))
            {
                if (!_next.TryGetValue((place, name), out var found))
                {
                    found = _ending.Count;
                    _next.Add((place, name), found);
                    _ending.Add(-1);
                    _hollowAt.Add(-1);
                    _below.Add(null);
                    _above.Add(place);
                    (_below[place] ??= []).Add(found);
                }

                place = found;
            }

            return place;
        }

        /// <summary>
        /// The deletions that stand where <paramref name="writes"/> have the other kind of thing (<see cref="SyncPlan.Displaced"/>),
        /// and the directories those inside a written file's place were in (<see cref="SyncPlan.Cleared"/>).
        /// </summary>
        /// <param name="writes">What the source writes, each a file.</param>
        public (IReadOnlyList<string> Displaced, IReadOnlyList<string> Cleared) OtherKinds(IReadOnlyList<SyncEntry> writes)
        {
            var displaced = new List<string>();
            var cleared = new List<string>();
            var clearedOnce = new HashSet<string>(StringComparer.Ordinal);

            foreach (var write in writes)
            {
                var place = 0;
                var reached = true;

                foreach (var name in NamesOf(write.Path))
                {
                    // A file of the copy on the way to a file of the source: the source has a directory there.
                    if (_ending[place] >= 0 && !_taken[place])
                    {
                        _taken[place] = true;
                        displaced.Add(_deletes[_ending[place]]);
                    }

                    if (!_next.TryGetValue((place, name), out var found))
                    {
                        reached = false;
                        break;
                    }

                    place = found;
                }

                // A file of the copy at the written file's own place, in another spelling the copy's file system finds it by: removed
                // before the write, which would land in it, and which its deletion after the write would take away.
                if (reached && _ending[place] >= 0 && !_taken[place])
                {
                    _taken[place] = true;
                    displaced.Add(_deletes[_ending[place]]);
                    continue;
                }

                // A directory of the copy where the source has a file: every file the copy's manifest names below it, and
                // every directory there that holds nothing, each place below it walked once.
                if (!reached || _taken[place] || (_below[place] is null && _hollowAt[place] < 0))
                {
                    continue;
                }

                var walk = new Stack<int>();
                walk.Push(place);

                while (walk.Count > 0)
                {
                    var at = walk.Pop();
                    Work.Step();
                    _taken[at] = true;

                    if (_ending[at] >= 0)
                    {
                        var file = _deletes[_ending[at]];

                        displaced.Add(file);

                        var directory = Work.Text(file[..file.LastIndexOf('/')]);

                        if (clearedOnce.Add(directory))
                        {
                            cleared.Add(directory);
                        }
                    }

                    if (_hollowAt[at] >= 0 && clearedOnce.Add(_hollow[_hollowAt[at]]))
                    {
                        cleared.Add(_hollow[_hollowAt[at]]);
                    }

                    foreach (var child in _below[at] ?? [])
                    {
                        walk.Push(child);
                    }
                }
            }

            return (displaced, cleared);
        }

        /// <summary>
        /// The directories the deletions that follow the writes - those <see cref="OtherKinds"/>, asked first, did not take -
        /// leave with no file of <paramref name="kept"/> at any depth (<see cref="SyncPlan.Emptied"/>), each named once, in the
        /// deletions' order; then each hollow directory not taken where <paramref name="kept"/> has no file. A directory the source keeps a file in is a place that file's names pass on their way: each file
        /// walked from the root along the deletions' names for as long as they go, a name at a time, so no directory's whole
        /// path is made for each level above a file, and a path as deep as its names costs as many names - never a text for
        /// each of its directories, each as long as the path up to it.
        /// </summary>
        /// <param name="kept">The source's files.</param>
        public IReadOnlyList<string> Emptied(IEnumerable<string> kept)
        {
            var holds = new bool[_ending.Count];

            foreach (var path in kept)
            {
                var place = 0;

                foreach (var name in NamesOf(path))
                {
                    // The place a name of the path is looked up in is a directory the path's file is in.
                    holds[place] = true;

                    if (!_next.TryGetValue((place, name), out var found))
                    {
                        break;
                    }

                    place = found;
                }
            }

            var emptied = new List<string>();
            var named = new bool[_ending.Count];

            for (var index = 0; index < _deletes.Count; index++)
            {
                Work.Step();

                var directory = _above[_ends[index]];

                if (_taken[_ends[index]] || directory == 0 || holds[directory] || named[directory])
                {
                    continue;
                }

                named[directory] = true;

                var file = _deletes[index];

                emptied.Add(Work.Text(file[..file.LastIndexOf('/')]));
            }

            // A directory holding nothing, where the source keeps nothing at any depth.
            for (var index = 0; index < _hollow.Count; index++)
            {
                Work.Step();

                var place = _hollowEnds[index];

                if (!_taken[place] && !holds[place])
                {
                    emptied.Add(_hollow[index]);
                }
            }

            return emptied;
        }

    }

    /// <summary>
    /// The places the paths of a tree walk, one each, each found by its name as the side the tree lands on finds names
    /// (<see cref="SyncManifest.Names"/>), and the first of them two paths land on as one: the paths spell it two ways - in
    /// case alone, where that side finds names in any case, or otherwise, where it takes the two names for one
    /// (<see cref="NamesTaken"/>) - or the files of two sources end at it, or a file ends where a
    /// path - of any source - passes it as a directory on its way: the one rule of paths landing on one place, which
    /// such a side holds as one place, one landing over the other, or in the other's way. A sync's plan walks its tree's
    /// directories and each file's and link's own name through it (<see cref="SyncPlan.SpeltTwice"/>, <see cref="Spellings"/>);
    /// a pull every file it brings back
    /// from every copy - each copy's listing and each file the user named, in a walk of each copy's own, then every copy's in
    /// one walk over where they land - and each directory on the way (<see cref="SpeltPlaces.Walk"/>,
    /// <see cref="SyncService.SyncHostsAsync"/>). Each name of each path is looked up once in each walk, so the work grows with
    /// the names the paths hold, never with how deep a path goes.
    /// </summary>
    /// <param name="names">How the side the tree lands on finds a name.</param>
    /// <param name="filesAlone">
    /// Whether a directory on the way to two files may be spelt two ways, as of files carried or pulled, each of which is there in
    /// either spelling: only a place a file ends at is then found spelt two ways, by its whole way - two files', or a file's and a
    /// directory's. A tree synced is read back whole, where one directory in two spellings never reads back as the tree.
    /// </param>
    internal sealed class SpeltPlaces(StringComparer names, bool filesAlone = false)
    {
        /// <summary>The place one name below a place, found as the side finds names: place 0 is the tree's root.</summary>
        private readonly Dictionary<(int Above, string Name), int> _next = new(new PlaceNames(names));

        /// <summary>For each place, the first path that walked it, where its way to the place ends, and the source it came from.</summary>
        private readonly List<(string Path, int End, int From)> _first = [(string.Empty, 0, 0)];

        /// <summary>The places a file ends at, each by the first file that ended there and the source it came from.</summary>
        private readonly Dictionary<int, (string Path, int From)> _files = [];

        /// <summary>
        /// The places a path's way passes as a directory, each by the first such path and the source it came from: so a file
        /// ending at one is found beside a directory there, whichever of the two is walked first, of any source.
        /// </summary>
        private readonly Dictionary<int, (string Path, int From)> _ways = [];

        /// <summary>
        /// The first place two paths land on as one (<see cref="LandingTwice"/>); <see langword="null"/> where every place is
        /// spelt one way, no two sources' files end at one, and no file ends where a path - of any source - passes as a
        /// directory on its way.
        /// </summary>
        public LandingTwice? Twice { get; private set; }

        /// <summary>
        /// Where every path walked is of one tree: the first place that tree spells two ways - of files carried, the first a
        /// file ends at, a directory spelt two ways on the way to others being none; <see langword="null"/> where there is no
        /// such place. The one reading of it, for a plan's tree (<see cref="SyncPlan.SpeltTwice"/>) and a run's kept
        /// artifacts carried (<see cref="SyncService"/>).
        /// </summary>
        public LandingTwice.TwoSpellings? SpeltTwice => Twice switch
        {
            null => null,
            LandingTwice.TwoSpellings twice => twice,

            // A tree's file never ends where its own path passes, nor is it reached twice from another source: a tree is one source.
            _ => throw new System.Diagnostics.UnreachableException($"A tree's own walk found {Twice}, which only paths of two sources make."),
        };

        /// <summary>
        /// Walks every place of <paramref name="path"/>, its last name's too (<see cref="Place"/>), the file of
        /// <paramref name="from"/> it names ending there: where a file of another source ended there before, spelt alike
        /// (<see cref="LandingTwice.Alike"/>), or a path - of any source - passed it as a directory on its way
        /// (<see cref="LandingTwice.InTheWay"/>), that place is <see cref="Twice"/>, when none is yet. One source's file reached
        /// twice is one file.
        /// </summary>
        /// <param name="path">A path of the tree, its names joined by '/'.</param>
        /// <param name="from">The source it comes from, as the walker numbers them.</param>
        public void Walk(string path, int from = 0)
        {
            ArgumentNullException.ThrowIfNull(path);

            var place = 0;
            var at = 0;

            foreach (var name in NamesOf(path))
            {
                var end = at + name.Length;

                place = Place(place, name, path, end, from);
                at = end + 1;
            }

            if (_files.TryGetValue(place, out var file))
            {
                // Spelt alike: another spelling of the place was found as it was walked (Place), and is Twice already.
                if (file.From != from && Twice is null)
                {
                    Twice = new LandingTwice.Alike(Work.Text(path), file.From, from);
                }

                return;
            }

            _files.Add(place, (path, from));

            // A file where a path passed as a directory before it: the two can never both land.
            if (Twice is null && _ways.TryGetValue(place, out var way))
            {
                Twice = new LandingTwice.InTheWay(Work.Text(path), from, Work.Text(way.Path), way.From, FileFirst: false);
            }
        }

        /// <summary>
        /// The place <paramref name="name"/> is below <paramref name="above"/>, put in where it is not yet, found as the side
        /// finds names: where it is found in another spelling, the first such found is <see cref="Twice"/>
        /// (<see cref="LandingTwice.TwoSpellings"/>), when none is yet; and where <paramref name="path"/> goes on past it - its way
        /// passes the place as a directory - and a file ended there, that place is (<see cref="Pass"/>).
        /// </summary>
        /// <param name="above">The place above.</param>
        /// <param name="name">The name, as <paramref name="path"/> spells it.</param>
        /// <param name="path">The path walked.</param>
        /// <param name="end">Where the way to the place ends in <paramref name="path"/>.</param>
        /// <param name="from">The source <paramref name="path"/> comes from.</param>
        public int Place(int above, string name, string path, int end, int from = 0)
        {
            // One look in the places a name is below: the step a walk's cost is made of, a name at a time.
            Work.Step();

            if (_next.TryGetValue((above, name), out var found))
            {
                var (first, firstEnd, firstFrom) = _first[found];

                // The whole way only where a file ends, once a path, so a path's depth costs as many names still.
                if (Twice is null && (filesAlone
                    ? (firstEnd == first.Length || end == path.Length) && !first.AsSpan(0, firstEnd).SequenceEqual(path.AsSpan(0, end))
                    : !EndsIn(first.AsSpan(0, firstEnd), name)))
                {
                    Twice = new LandingTwice.TwoSpellings(
                        Work.Text(first[..firstEnd]), firstFrom, firstEnd == first.Length, first,
                        Work.Text(path[..end]), from, end == path.Length, path);
                }

                Pass(found, path, end, from);

                return found;
            }

            found = _first.Count;
            _next.Add((above, name), found);
            _first.Add((path, end, from));
            Pass(found, path, end, from);

            return found;
        }

        /// <summary>
        /// Whether the last name of <paramref name="way"/> is <paramref name="name"/> as it is spelt: the whole of it, as two
        /// names taken for one may be of two lengths.
        /// </summary>
        private static bool EndsIn(ReadOnlySpan<char> way, string name)
            => way.EndsWith(name) && (way.Length == name.Length || way[way.Length - name.Length - 1] == '/');

        /// <summary>
        /// Where <paramref name="path"/> goes on past <paramref name="place"/> - its way passes the place as a directory - keeps
        /// the first such path there (<see cref="_ways"/>); and where a file ended at the place before, of any source, that
        /// place is <see cref="Twice"/>, when none is yet: a file where a directory is, which can never both land
        /// (<see cref="LandingTwice.InTheWay"/>). A path ending at the place passes nothing.
        /// </summary>
        /// <param name="place">The place.</param>
        /// <param name="path">The path walked.</param>
        /// <param name="end">Where the way to the place ends in <paramref name="path"/>.</param>
        /// <param name="from">The source <paramref name="path"/> comes from.</param>
        private void Pass(int place, string path, int end, int from)
        {
            if (end == path.Length)
            {
                return;
            }

            _ways.TryAdd(place, (path, from));

            if (Twice is null && _files.TryGetValue(place, out var file))
            {
                Twice = new LandingTwice.InTheWay(Work.Text(file.Path), file.From, Work.Text(path), from, FileFirst: true);
            }
        }
    }

    /// <summary>
    /// A place two paths land on as one (<see cref="SpeltPlaces"/>), one of three cases, each holding what it says: the place
    /// spelt two ways (<see cref="TwoSpellings"/>); two sources' files ending at it alike (<see cref="Alike"/>); or a
    /// file ending where another path passes it as a directory (<see cref="InTheWay"/>).
    /// </summary>
    internal abstract record LandingTwice
    {
        /// <summary>The three cases alone make one.</summary>
        private LandingTwice()
        {
        }

        /// <summary>
        /// One place spelt two ways, which the side holds as one - in case alone where it finds names in any case, otherwise
        /// where it takes the two names for one (<see cref="NamesTaken.CaseAlone"/> says which): as the first path that
        /// walked it spells its way, and as the one after it does, each with its source and its whole path.
        /// </summary>
        /// <param name="First">The place, as the first path spells its way to it.</param>
        /// <param name="FirstFrom">The source that path came from.</param>
        /// <param name="FirstEnds">Whether that path's way to the place is the whole path: the place is that path's own - a file's, a link's - never a directory on its way.</param>
        /// <param name="FirstPath">The whole first path, so whoever asks can tell where it came from.</param>
        /// <param name="Second">The place, as the path after it spells its way to it.</param>
        /// <param name="SecondFrom">The source that path came from.</param>
        /// <param name="SecondEnds">Whether that path's way to the place is the whole path (<paramref name="FirstEnds"/>).</param>
        /// <param name="SecondPath">The whole second path (<paramref name="FirstPath"/>).</param>
        internal sealed record TwoSpellings(
            string First, int FirstFrom, bool FirstEnds, string FirstPath, string Second, int SecondFrom, bool SecondEnds, string SecondPath)
            : LandingTwice
        {
            /// <summary>Whether both paths pass the place as a directory on their way.</summary>
            public bool Directory => !FirstEnds && !SecondEnds;

            /// <summary>
            /// The place as the one path that ends there spells it, where the other passes it as a directory - a file beside a
            /// directory, which can never both be there; <see langword="null"/> where both end there, or neither does.
            /// </summary>
            public string? FileByDirectory => FirstEnds == SecondEnds ? null : FirstEnds ? First : Second;

            /// <summary><see cref="First"/> as a refusal prints it: a directory's way ending in <c>/</c>, which is no part of its name.</summary>
            public string FirstSaid => Said(First, FirstEnds);

            /// <summary><see cref="Second"/> as a refusal prints it (<see cref="FirstSaid"/>).</summary>
            public string SecondSaid => Said(Second, SecondEnds);

            private static string Said(string way, bool ends) => ends ? way : way + "/";
        }

        /// <summary>Two sources' files ending at one place, spelt alike: one would land over the other.</summary>
        /// <param name="Place">The place, the files' path.</param>
        /// <param name="FirstFrom">The source whose file ended there first.</param>
        /// <param name="SecondFrom">The other source.</param>
        internal sealed record Alike(string Place, int FirstFrom, int SecondFrom) : LandingTwice;

        /// <summary>
        /// A file ending at a place another path passes as a directory on its way - of any source, one source's own two among
        /// them: the two can never both land. Each whole, as walked.
        /// </summary>
        /// <param name="File">The file's path: the place.</param>
        /// <param name="FileFrom">The source it came from.</param>
        /// <param name="Below">The path whose way passes the place as a directory.</param>
        /// <param name="BelowFrom">The source it came from.</param>
        /// <param name="FileFirst">Whether the file was walked before the path below it.</param>
        internal sealed record InTheWay(string File, int FileFrom, string Below, int BelowFrom, bool FileFirst) : LandingTwice;
    }

    /// <summary>A name below a place, compared as the copy's file system finds a name.</summary>
    /// <param name="names">How it finds one.</param>
    private sealed class PlaceNames(StringComparer names) : IEqualityComparer<(int Above, string Name)>
    {
        public bool Equals((int Above, string Name) x, (int Above, string Name) y) => x.Above == y.Above && names.Equals(x.Name, y.Name);

        public int GetHashCode((int Above, string Name) obj) => HashCode.Combine(obj.Above, names.GetHashCode(obj.Name));
    }

    /// <summary>The names a path is made of, each made once.</summary>
    /// <param name="path">The path, its names joined by '/'.</param>
    private static IEnumerable<string> NamesOf(string path)
    {
        var start = 0;

        for (var end = path.IndexOf('/'); end >= 0; end = path.IndexOf('/', start))
        {
            yield return Work.Text(path[start..end]);
            start = end + 1;
        }

        yield return Work.Text(path[start..]);
    }

    /// <summary>
    /// The copy's directories as it spells them and as the tree does, on a copy whose file system finds two spellings as one
    /// (<see cref="SyncManifest.Names"/>): one trie of every directory on the way to each file and link the copy's
    /// reading names, and of each directory it holds that holds nothing or only what its reading withholds
    /// (<see cref="SyncManifest.Withholding"/>), every one found by its name as that file system finds it and kept in
    /// the copy's spelling; then each directory on the way to each file of the tree walked down it, and each the copy spells
    /// otherwise than the tree renamed to the tree's spelling, once (<see cref="Respelt"/>), every path of the
    /// copy below it then read in that spelling (<see cref="Read(SyncManifest)"/>). Each name of each path is looked up once,
    /// so the work grows with the names the readings hold, never with how deep a path goes.
    /// </summary>
    private sealed class Spellings
    {
        /// <summary>The place one name below a place, found as the copy finds names (<see cref="SyncManifest.Names"/>): place 0 is the copy's root.</summary>
        private readonly Dictionary<(int Above, string Name), int> _next;

        /// <summary>
        /// Each place's name as the copy spells it - the tree's once it is renamed; <see langword="null"/> where the copy holds
        /// it in two spellings, as a directory whose own file system heeds case does, which no rename is made at or below.
        /// </summary>
        private readonly List<string?> _spelt = [string.Empty];

        /// <summary>Whether each place is renamed to the tree's spelling.</summary>
        private readonly List<bool> _renamed = [false];

        /// <summary>
        /// Whether a path of the tree has walked each place yet, renamed or not: settled then in the spelling it has, so a
        /// tree that spells it two ways renames it once at most, and a copy already in the first spelling never.
        /// </summary>
        private readonly List<bool> _settled = [false];

        /// <summary>The tree's own directories, one place each, found as the copy finds names (<see cref="SpeltPlaces"/>).</summary>
        private readonly SpeltPlaces _tree;

        /// <summary>Puts in the directories of every path <paramref name="copy"/> names, each name once.</summary>
        /// <param name="copy">The copy's reading.</param>
        public Spellings(SyncManifest copy)
        {
            _next = new(new PlaceNames(copy.Names));
            _tree = new SpeltPlaces(copy.Names);

            foreach (var path in copy.Entries.Keys)
            {
                Put(path, directory: false);
            }

            foreach (var link in copy.Links)
            {
                Put(link, directory: false);
            }

            foreach (var hollow in copy.Hollow)
            {
                Put(hollow, directory: true);
            }

            foreach (var withholding in copy.Withholding)
            {
                Put(withholding, directory: true);
            }
        }

        /// <summary>
        /// The ways the copy renames to the tree's spelling, in order: one for each path of the tree whose way meets a
        /// directory no earlier way renamed, as far down as the deepest such directory.
        /// </summary>
        public List<RespeltDirectory> Respelt { get; } = [];

        /// <summary>
        /// The first place the tree itself spells two ways the copy finds as one - a directory on the way to a file, or a file's
        /// or a link's own name - as the first path that walked it spells it and as the one after it that spells it otherwise
        /// (<see cref="SpeltPlaces.Twice"/>); <see langword="null"/> where the tree
        /// spells each place one way: the two are one place there, so the copy can never read back as the tree.
        /// </summary>
        public LandingTwice.TwoSpellings? SpeltTwice => _tree.SpeltTwice;

        /// <summary>
        /// Walks each of <paramref name="links"/> down the tree's places (<see cref="SpeltPlaces.Walk"/>), its own name too, so a
        /// link whose name the copy finds as one with a file's or a directory's of the tree, or another link's, is found
        /// (<see cref="SpeltTwice"/>). Each name of each link is looked up once.
        /// </summary>
        /// <param name="links">The paths of the links the tree holds.</param>
        public void Place(IEnumerable<string> links)
        {
            foreach (var link in links)
            {
                _tree.Walk(link);
            }
        }

        /// <summary>
        /// Walks the directories on the way to each of <paramref name="tree"/> down the copy's, settling each the first time
        /// any path walks it: renamed to that path's spelling where the copy spells it otherwise, left as it is
        /// where the copy already spells it so, and never renamed again by a later path, so a tree that spells one directory
        /// two ways renames it once at most, the same way on every run. A walk stops where the copy holds no such directory,
        /// or holds it in two spellings. Each walk that renames one names its way once (<see cref="Respelt"/>), as the copy
        /// spells it then and as the settled spellings of each directory on it do: a way no longer than the path it is walked
        /// for. The tree's own directories, and each file's own name, are walked alike, each found as the copy finds names, so a place it
        /// spells two ways - two files, or a file's name and a directory's - is found (<see cref="SpeltTwice"/>).
        /// </summary>
        /// <param name="tree">The paths of the files the tree holds.</param>
        public void Walk(IEnumerable<string> tree)
        {
            foreach (var path in tree)
            {
                var place = 0;
                var treePlace = 0;
                var at = 0;
                var deepest = 0;
                var walking = true;
                string? pending = null;
                List<string> copy = [];
                List<string> settled = [];

                foreach (var name in NamesOf(path))
                {
                    if (pending is not null)
                    {
                        var end = at + pending.Length;

                        treePlace = _tree.Place(treePlace, pending, path, end);

                        if (walking && _next.TryGetValue((place, pending), out var found) && _spelt[found] is { } spelt)
                        {
                            copy.Add(spelt);

                            if (!_settled[found])
                            {
                                _settled[found] = true;

                                if (!string.Equals(spelt, pending, StringComparison.Ordinal))
                                {
                                    _spelt[found] = pending;
                                    _renamed[found] = true;
                                    deepest = copy.Count;
                                }
                            }

                            settled.Add(_spelt[found]!);
                            place = found;
                        }
                        else
                        {
                            walking = false;
                        }

                        at = end + 1;
                    }

                    pending = name;
                }

                // The file's own name, a place of the tree as its directories are: two files, or a file and a directory,
                // whose names the copy finds as one are one place there.
                _tree.Place(treePlace, pending!, path, path.Length);

                if (deepest > 0)
                {
                    // The copy's spelling of each name as far as the deepest renamed, and the settled spelling of each.
                    Respelt.Add(new RespeltDirectory(Work.Text(string.Join('/', copy.Take(deepest))), Work.Text(string.Join('/', settled.Take(deepest)))));
                }
            }
        }


        /// <summary>
        /// <paramref name="copy"/> as it reads once the directories <see cref="Respelt"/> names are renamed: every list of paths
        /// it holds - its files, links, hollow directories and those holding only what it withholds - in the one spelling.
        /// </summary>
        /// <param name="copy">The copy's reading the trie was made from.</param>
        public SyncManifest Read(SyncManifest copy) => copy with
        {
            Entries = copy.Entries.Values
                .Select(entry => entry with { Path = Read(entry.Path, directory: false) })
                .ToDictionary(entry => entry.Path, StringComparer.Ordinal),
            Links = [.. copy.Links.Select(link => Read(link, directory: false))],
            Hollow = [.. copy.Hollow.Select(hollow => Read(hollow, directory: true))],
            Withholding = [.. copy.Withholding.Select(withholding => Read(withholding, directory: true))],
        };

        /// <summary>Puts in each directory on the way to <paramref name="path"/>, and <paramref name="path"/> where it is one.</summary>
        private void Put(string path, bool directory)
        {
            var place = 0;
            string? pending = null;

            foreach (var name in NamesOf(path))
            {
                if (pending is not null)
                {
                    place = Put(place, pending);
                }

                pending = name;
            }

            if (directory && pending is not null)
            {
                Put(place, pending);
            }
        }

        /// <summary>The place <paramref name="name"/> is below <paramref name="above"/>, put in where it is not yet.</summary>
        private int Put(int above, string name)
        {
            if (_next.TryGetValue((above, name), out var found))
            {
                if (_spelt[found] is { } spelt && !string.Equals(spelt, name, StringComparison.Ordinal))
                {
                    _spelt[found] = null;
                }

                return found;
            }

            found = _spelt.Count;
            _next.Add((above, name), found);
            _spelt.Add(name);
            _renamed.Add(false);
            _settled.Add(false);

            return found;
        }

        /// <summary><paramref name="path"/> of the copy, each renamed directory on its way spelt as the tree spells it.</summary>
        private string Read(string path, bool directory)
        {
            var names = NamesOf(path).ToList();
            var place = 0;
            var renamed = false;

            for (var at = 0; at < names.Count - (directory ? 0 : 1); at++)
            {
                place = _next[(place, names[at])];

                if (_renamed[place])
                {
                    names[at] = _spelt[place]!;
                    renamed = true;
                }
            }

            return renamed ? Work.Text(string.Join('/', names)) : path;
        }
    }

    /// <summary>
    /// What this plan would cost a copy that already holds work of its own, worst first, one to a line, for a refusal
    /// somebody has to read and act on: every line that fits <paramref name="room"/>, and for the rest how many there are
    /// and where the whole list is (<see cref="Names.Lines"/>), so a refusal over thirty thousand overwrites names what
    /// its message holds and sends its reader to the rest - never twenty of them and a count.
    /// </summary>
    /// <param name="whole">Where the whole list is, as the line after the names says it: <see cref="DryRunList"/>.</param>
    /// <param name="room">The characters the lines named take; <see cref="int.MaxValue"/> names every one.</param>
    /// <param name="links">
    /// Links the copy holds, which no plan can speak for: a link is in no entry, so a file written
    /// at its name replaces it and reads as an ordinary write, and everything behind a linked
    /// directory is outside every list this can build.
    /// </param>
    public IReadOnlyList<string> DescribeLoss(string whole, int room = PageRoom.Line, IReadOnlyList<string>? links = null)
    {
        // Overwrites first. A deleted file is obvious once it is named; a file whose content is
        // replaced looks like an ordinary write in every other report this command prints.
        var lost = new List<string>();
        lost.AddRange(Overwrites.OrderBy(path => path, StringComparer.Ordinal).Select(path => $"overwrite {path}"));
        lost.AddRange(Deletes.OrderBy(path => path, StringComparer.Ordinal).Select(path => $"delete    {path}"));

        // Links are never among what the room leaves for the whole list. There are few of them, each stands for an
        // unknown amount that no other line can show, and counted among the rest they would be the first thing left
        // unnamed - in exactly the copy that has the most hidden behind them.
        return
        [
            .. Names.Lines(lost, whole, room),
            .. (links ?? []).Select(path => $"through   {ReportText.Printable(path)} (a link; what it points at is not listed)"),
        ];
    }

    /// <summary>
    /// The links the copy holds that this plan would write through, so a write landing outside the copy can be said before
    /// it happens: each as the plan reads the copy - renamed where a directory on its way is (<see cref="Respelt"/>) - and
    /// each write found beyond it as the copy's file system finds names, so a write spelt otherwise than the link on a copy
    /// that finds names in any case is said too. In the copy's order, each once.
    /// </summary>
    /// <remarks>
    /// A link is in no entry, so a file written beneath a linked directory reads as an ordinary
    /// write to a path inside the copy while the kernel puts it wherever the link points. Only the
    /// links something is actually written through are returned: a linked directory nothing is
    /// written into costs nobody anything, and saying so every sync would train the reader to skip
    /// the line that matters.
    /// </remarks>
    public IReadOnlyList<string> WritesThrough()
    {
        var through = new HashSet<string>(StringComparer.Ordinal);

        foreach (var write in Writes)
        {
            if (Linked.Beyond(write.Path) is { } link)
            {
                through.Add(link);
            }
        }

        return [.. Linked.Links.Where(through.Contains)];
    }

    /// <summary>
    /// Whether <paramref name="path"/> is under one of the copy's links, and not at one, as the plan reads the copy and as its
    /// file system finds names (<see cref="WritesThrough"/>): a file written at a link's own name replaces the link, and is
    /// then a file of the copy like any other.
    /// </summary>
    /// <param name="path">A path relative to the copy's root, with forward separators.</param>
    public bool IsBeyondALink(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Linked.Beyond(path) is not null;
    }

    /// <summary>
    /// Refuses a plan that would delete more of the copy than the configuration allows.
    /// </summary>
    /// <param name="destination">The copy as it stands, which is what the share is measured against.</param>
    /// <param name="maxDeleteFraction">The share one sync may delete; zero allows any deletion.</param>
    /// <param name="adopting">
    /// Whether this sync is taking over a directory it did not make, which changes what the reader
    /// should check: not that the source is the tree they meant, but that the directory is.
    /// </param>
    /// <param name="reader">Whose refusal this is, which says what its reader can be told to do; the sync command's own by default.</param>
    /// <exception cref="HarnessException">The plan is over the bound, and nothing is changed.</exception>
    /// <remarks>
    /// Deletions have to propagate, or a copy that only ever gains files stops being a copy of the
    /// tree: a deleted source file keeps compiling, a deleted test keeps running, and a renamed file
    /// exists twice. The bound is what keeps the same rule from emptying a host when a repository
    /// path is mistyped, because a source that is not there looks exactly like a source that deleted
    /// everything.
    /// </remarks>
    public void RefuseWhenDeletingTooMuch(SyncManifest destination, double maxDeleteFraction, bool adopting = false, SyncBoundReader reader = SyncBoundReader.Sync)
    {
        if (OverTheBound(destination, maxDeleteFraction, adopting, reader) is { } refusal)
        {
            throw new HarnessException(HarnessExit.Refused, refusal);
        }
    }

    /// <summary>
    /// Why this plan deletes more of the copy than the configuration allows, in the words its refusal says it in; or
    /// <see langword="null"/> where it does not. What a dry run answers in place of the refusal, so it shows the list the
    /// refusal sends a reader to, and exits as the sync would.
    /// </summary>
    /// <param name="destination">The copy as it stands, which is what the share is measured against.</param>
    /// <param name="maxDeleteFraction">The share one sync may delete; zero allows any deletion.</param>
    /// <param name="adopting">Whether the directory is one this tool would be taking over, as for <see cref="RefuseWhenDeletingTooMuch"/>.</param>
    /// <param name="reader">Whose refusal this is, which says what its reader can be told to do; the sync command's own by default.</param>
    public string? OverTheBound(SyncManifest destination, double maxDeleteFraction, bool adopting = false, SyncBoundReader reader = SyncBoundReader.Sync)
    {
        ArgumentNullException.ThrowIfNull(destination);

        if (maxDeleteFraction <= 0 || destination.Entries.Count == 0 || Deletes.Count == 0)
        {
            return null;
        }

        var share = (double)Deletes.Count / destination.Entries.Count;

        if (share <= maxDeleteFraction)
        {
            return null;
        }

        // What to check differs by which of the two mistakes this is. A copy this tool already owns
        // that suddenly loses most of itself means the source is wrong; a directory being taken over
        // that loses most of itself means the directory is — which is what a mistyped repositoryPath
        // looks like, and is the reason this bound applies to a takeover at all.
        //
        // And what to do differs by who reads it. The sync command's reader can run it again with
        // --dry-run to see the list; a sweep's worker is refused where check-mutations was typed,
        // which takes no --dry-run, so its reader is told what that command's own tools can do.
        var check = reader switch
        {
            SyncBoundReader.Sweep =>
                "Nothing was changed. Confirm the tree is the one you meant, then raise "
                + "sync.maxDeleteFraction, or run '" + ToolPackage.Command
                + " clean --legs <leg>' to remove this sweep's workers, which the next sweep makes again whole.",
            _ when adopting =>
                "Nothing was changed. Confirm that is the directory you meant to take over — a "
                + "repositoryPath naming a home directory rather than a checkout under it looks exactly "
                + "like this — then run with --dry-run to see the list, or raise sync.maxDeleteFraction.",
            _ =>
                "Nothing was changed. Confirm the source tree is the one you meant, then raise "
                + "sync.maxDeleteFraction or run with --dry-run to see the list.",
        };

        // Every deletion is named: the sync command's reader is given those that fit the line and sent to the dry run's
        // list for the rest, and a sweep's reader, who has no dry run to run, is given every one here. The share the bound
        // would have to allow is said as the setting is written, rounded up, so it is the value that lets this sync go on.
        var deleted = Deletes.Order(StringComparer.Ordinal).ToList();
        var named = reader == SyncBoundReader.Sweep
            ? Names.Line(deleted, "this refusal", room: int.MaxValue)
            : Names.Line(deleted, DryRunList);
        var needed = (Math.Ceiling(share * 100) / 100).ToString("0.##", CultureInfo.InvariantCulture);

        return $"This sync would delete {Deletes.Count} of the {ReportText.Counted(destination.Entries.Count, "file")} in "
            + $"'{destination.Root}': {named}. That is {share:P0} of it, over the {maxDeleteFraction:P0} "
            + $"sync.maxDeleteFraction allows, which would have to be {needed} or more for it to go on. {check}";
    }

    /// <summary>
    /// Where a sync's message sends its reader for the whole of a list it names only in part: the lines a dry run prints
    /// (<see cref="Describe"/>), every one of them.
    /// </summary>
    public const string DryRunList = "the list --dry-run prints";

    /// <summary>The lines <c>--dry-run</c> prints, and the same lines a real sync reports afterwards.</summary>
    /// <param name="verb">Either what would happen, or what did.</param>
    public IReadOnlyList<string> Describe(SyncVerb verb)
    {
        var lines = new List<string>();
        var (write, delete) = verb == SyncVerb.Planned ? ("would write", "would delete") : ("wrote", "deleted");
        var over = verb == SyncVerb.Planned ? "would overwrite" : "overwrote";
        var rename = verb == SyncVerb.Planned ? "would rename" : "renamed";
        var overwritten = new HashSet<string>(Overwrites, StringComparer.Ordinal);

        // Each before the writes, as the sync makes them: what follows is named in the tree's spelling.
        foreach (var directory in Respelt)
        {
            lines.Add($"{rename} {directory.Path}/ to {directory.To}/");
        }

        // An overwrite is spelled apart from a write here too, not only in a refusal. This listing is
        // what a refusal sends the reader to for the whole of it, and a file holding an edit nobody
        // committed must not arrive looking like one the copy never had.
        foreach (var entry in Writes.OrderBy(entry => entry.Path, StringComparer.Ordinal))
        {
            lines.Add(overwritten.Contains(entry.Path) ? $"{over}  {entry.Path}" : $"{write}  {entry.Path}");
        }

        // Deletions are always listed, never summarised: what a sync removed from a host is the one
        // thing nobody can recover by running it again.
        foreach (var path in Deletes)
        {
            lines.Add($"{delete} {path}");
        }

        lines.Add($"unchanged {ReportText.Counted(Unchanged, "file")}");

        return lines;
    }
}

/// <summary>Whether a plan is being described before it runs or after.</summary>
public enum SyncVerb
{
    /// <summary>Nothing has happened yet.</summary>
    Planned,

    /// <summary>It has.</summary>
    Done,
}

/// <summary>
/// Whose copy a sync judges the delete bound on, which says what its reader can be told to do about
/// going over it.
/// </summary>
public enum SyncBoundReader
{
    /// <summary>
    /// The sync command's own: its reader can run it again with <c>--dry-run</c> to see the list the
    /// refusal sends them to.
    /// </summary>
    Sync,

    /// <summary>
    /// A sweep's worker, refused where <c>check-mutations</c> was typed, which takes no
    /// <c>--dry-run</c>: its reader is told what raises the bound and what makes the workers again.
    /// </summary>
    Sweep,
}
