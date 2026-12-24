using System.Collections.Immutable;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using Read = DssHarness.Core.Codebase.CodeGraphLinker.Read;

namespace DssHarness.Core.Codebase;

/// <summary>
/// Links again a tree a change was made to where no link of it is in this process: from what the link on the disk answers
/// and keeps (<see cref="ILinkKept"/>), two links of the part of the tree the change reaches - as it was and as it is - and what
/// the one gives that the other does not.
/// </summary>
/// <remarks>
/// <para>
/// A link of a part is the link of the whole tree with each file taken out nothing in the part reads. That is a
/// change of the tree as the linker knows one, so by the rule a link is made again by (<see cref="CodeGraphLinker.Relink"/>) what
/// reads no key it alters is found as in the whole tree. So a part is linked until it holds, of everything it finds,
/// whatever holds a key the finding read; the types whose bases it went through, found too, and those those are built on; and
/// every file that read something the change altered, or that what is found otherwise in the two links alters in turn. Each such
/// file is told by the keys written with the link, and none is chosen by anything else.
/// </para>
/// <para>
/// By that same rule each link of the part is made from the one before it by the files come to stand, or to be found, since
/// (<see cref="CodeGraphLinker.LinkOfPart"/>), and what is to stand next is told by what that link has that the one before had not
/// (<see cref="CodeGraphLinker.LinkGrowth"/>): a file is found once, and a reference found again only where a
/// file come holds a key it read; a file is placed again only while it stands cut (<see cref="HeldFile"/>), for no more than it costs whole. So the work is of what the change reaches, whatever the number of links it takes, and the last link of
/// each tree alone is held.
/// </para>
/// <para>
/// What the whole link gives is what each file and node gives, summed (<see cref="KeptOutput"/>). Those outside the part give what
/// they gave, so what the two links give otherwise is all that moved of the sum, and the sum is in the record.
/// </para>
/// </remarks>
internal sealed class LinkPatcher
{
    private readonly ILinkKept _kept;
    private readonly LinkPatchTree _was;
    private readonly LinkPatchTree _now;
    private readonly IReadOnlyList<string> _keyNaming;

    /// <summary>The files the change touched, or whose extract is read otherwise for one it touched (<see cref="CodeGraphLinker.ScopeNamedBy"/>).</summary>
    private readonly HashSet<string> _changed = new(StringComparer.Ordinal);

    /// <summary>The files whose references and passes are found.</summary>
    private readonly HashSet<string> _found = new(StringComparer.Ordinal);

    /// <summary>The files the bases of whose types are found.</summary>
    private readonly HashSet<string> _bases = new(StringComparer.Ordinal);

    /// <summary>
    /// The files whose part of the files' join is made, and, but for those of <see cref="_found"/>, no reference found: those that read a key of that join the change altered, which only that
    /// join and the keys' join after it read. A test that reads every file below a directory is asked so by each file that comes there or goes, whatever else it holds.
    /// </summary>
    private readonly HashSet<string> _joined = new(StringComparer.Ordinal);

    /// <summary>The files that stand for what is read of them, with their extracts.</summary>
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);

    /// <summary>The files that stand by their paths alone: those a lookup of a path, or of the files' join, finds.</summary>
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);

    /// <summary>The files every link of a part reads, whole.</summary>
    private readonly HashSet<string> _always = new(StringComparer.Ordinal);

    /// <summary>As what each file that stands does so, by its path.</summary>
    private readonly Dictionary<string, Standing> _stands = new(StringComparer.Ordinal);

    /// <summary>What each file that stands with what is read of it alone does so with, by the file as its tree holds it: one in both trees where neither changed it.</summary>
    private readonly Dictionary<CodeGraphFile, HeldFile> _parts = new(ReferenceEqualityComparer.Instance);

    /// <summary>The keys first asked since of each file that stands so.</summary>
    private Dictionary<string, List<uint>> _keysCome = new(StringComparer.Ordinal);

    /// <summary>The files come to stand, or to stand as more, since the links under way were given theirs.</summary>
    private HashSet<string> _come = new(StringComparer.Ordinal);

    /// <summary>The files come to be found, or to have the bases of their types found or their part of the files' join made, since.</summary>
    private HashSet<string> _again = new(StringComparer.Ordinal);

    /// <summary>The nodes come to <see cref="_ids"/> since.</summary>
    private HashSet<string> _idsCome = new(StringComparer.Ordinal);

    /// <summary>The names come to <see cref="_names"/> since.</summary>
    private HashSet<string> _namesCome = new(StringComparer.Ordinal);

    /// <summary>What each file read gives the links' tables (<see cref="CodeGraphLinker.LinkedPart.Tables"/>).</summary>
    private readonly Dictionary<CodeGraphFile, CodeGraphLinker.FileTables> _tables = new(ReferenceEqualityComparer.Instance);

    /// <summary>The keys each file come to stand holds (<see cref="CodeGraphLinker.LinkedPart.Held"/>).</summary>
    private readonly Dictionary<CodeGraphFile, int[]> _keysHeld = new(ReferenceEqualityComparer.Instance);

    /// <summary>The keys whose holders were first asked since: what one holds may stand in neither of the links under way.</summary>
    private readonly HashSet<uint> _askedSince = [];

    /// <summary>The nodes the files found declare, in either tree: those whose passes are made.</summary>
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    /// <summary>The qualified names the files found hold a part of, in either tree: those whose parts are joined.</summary>
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);

    /// <summary>The keys whose holders were asked of the record.</summary>
    private readonly HashSet<uint> _askedHolding = [];

    /// <summary>The keys whose readers were asked of the record.</summary>
    private readonly HashSet<uint> _askedReading = [];

    /// <summary>The edges the record says leave a node, by their places: read once a node.</summary>
    private readonly Dictionary<string, Dictionary<(string From, string To, string Kind, int Line), CodeEdge>> _leaving = new(StringComparer.Ordinal);

    /// <summary>What the links of the tree as it is gave more than those of the tree as it was, as each was last made.</summary>
    private readonly OutputMoved _moved = new();

    /// <summary>The types whose bases a link found since the two were last held to one another.</summary>
    private readonly HashSet<QualifiedName> _typesSince = [];

    /// <summary>Each edge a file found says.</summary>
    private readonly HashSet<(string From, string To, string Kind)> _said = [];

    /// <summary>The types that may be built otherwise on one tests are built on, met so far.</summary>
    private readonly HashSet<string> _builtOtherwise = new(StringComparer.Ordinal);

    /// <summary>The macros that may write a test otherwise, met so far.</summary>
    private readonly HashSet<string> _writtenOtherwise = new(StringComparer.Ordinal);

    /// <summary>The nodes asked whether they are macros before what declares them stood.</summary>
    private HashSet<string> _macrosAsked = new(StringComparer.Ordinal);

    /// <summary>How many references the files found hold, in both trees.</summary>
    private long _references;

    /// <summary>Whether the part came to hold more than the links under way were given.</summary>
    private bool _grown;

    private LinkPatcher(ILinkKept kept, LinkPatchTree was, LinkPatchTree now, IReadOnlyList<string> keyNaming)
        => (_kept, _was, _now, _keyNaming) = (kept, was, now, keyNaming);

    /// <summary>
    /// What the change of <paramref name="changed"/> moved of what the link of <paramref name="was"/> answers and keeps, as the link of
    /// <paramref name="now"/> does; null where only a link of the whole tree tells, for its bases, found a round at a time, come
    /// back to what they were, and where that link is less work (<paramref name="whole"/>): so what it does is never more than linear in the tree, however much a change reaches.
    /// </summary>
    /// <param name="kept">What the link of <paramref name="was"/> answers and keeps.</param>
    /// <param name="was">The tree as it was linked.</param>
    /// <param name="now">The tree as it stands.</param>
    /// <param name="changed">Each path come, gone or given another file.</param>
    /// <param name="keyNaming">The naming policies it was linked under; null for the default.</param>
    /// <param name="cancellationToken">Stops it between its links.</param>
    /// <param name="whole">How many references a link of the whole tree finds: null is answered before the files found come to hold more in the two trees, for that link is less work then. None where the part is linked however much it is.</param>
    /// <exception cref="InvalidDataException">The record is not what the link of <paramref name="was"/> left.</exception>
    public static LinkPatch? Make(ILinkKept kept, LinkPatchTree was, LinkPatchTree now, IEnumerable<string> changed, IReadOnlyList<string>? keyNaming, CancellationToken cancellationToken, long? whole = null)
        => new LinkPatcher(kept, was, now, CodebaseGraphShape.NamingOf(keyNaming)).Make(changed, whole, cancellationToken);

    private LinkPatch? Make(IEnumerable<string> changed, long? whole, CancellationToken cancellationToken)
    {
        _changed.UnionWith(changed);
        Rescoped();
        Find(_changed);
        _always.UnionWith(_kept.Holding(LinkKeyHash.Always));

        foreach (var path in Work.Each(_always))
        {
            Stand(path);
        }

        // Every other file of the trees stands beside those by its path, where the change moved the names items give files it did not touch.
        if (_changed.Any(path => !NamesAlike(_was.File(path)?.Extract?.Items, _now.File(path)?.Extract?.Items)))
        {
            foreach (var (path, _) in Work.Each(_was.Paths.Concat(_now.Paths)))
            {
                Stand(path, Standing.Named);
            }
        }

        var keys = new CodeGraphLinker.LinkKeys(told: true);
        var (before, after) = (new Chain(_was, keys), new Chain(_now, keys));
        ChangeTold? told = null;

        for (var links = 1; ; links++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_references > whole)
            {
                return null;
            }

            var (was, now) = Linked(before, after, keys);

            if (was.Cycled || now.Cycled)
            {
                return null;
            }

            // What the change altered of what a finding reads is the same whatever stands beside it, so it is told once.
            if (told is null)
            {
                told = AlteredBy(was, now, keys, before.Hashes, before.Reader);
                FindReaders(told.Keys);

                foreach (var id in told.Ids)
                {
                    HoldAll(Read.Id, LinkKeyHash.Of(Read.Id, id));
                    FirstMoved(was, now, id);
                }
            }

            var (grownWas, grownNow) = (was.Grown!, now.Grown!);
            Close(before, keys);
            Close(after, keys);
            Says(was, now, grownWas.Files.Concat(grownNow.Files));
            _typesSince.UnionWith(grownWas.Types);
            _typesSince.UnionWith(grownNow.Types);
            Summed(grownWas.Owners, grownNow.Owners);

            // What the two links give otherwise is told once each found all that what it finds reads: a name whose declaration is not
            // there yet is found otherwise in the two, and in neither as in its tree. What moved since that was last told is told alone.
            if (_grown)
            {
                continue;
            }

            FindReaders(Work.Each(_typesSince).Where(type => CodeGraphLinker.BasesMoved(was, now, type)).Select(type => LinkKeyHash.Of(Read.Bases, type.Hash)));
            _typesSince.Clear();

            var moved = MovedSince();
            FindReaders(moved.Select(edge => LinkKeyHash.Of(Read.Edges, edge.From)));
            Tests(was, now, moved, told.Tests);
            told.Tests = false;

            if (_grown)
            {
                continue;
            }

            var patch = new LinkPatch();
            Applied(patch, _moved);
            Nodes(patch, now, told);
            Kept(patch, told, LinkReads.Of(was, before.Hashes), LinkReads.Of(now, after.Hashes));
            patch.Reached = (_found.Count, _held.Union(_found).Union(_bases).Union(_joined).Count(), links);
            patch.Resolved = _found.Sum(path => _now.File(path)?.Extract?.References.Count ?? 0)
                + _bases.Where(path => !_found.Contains(path)).Sum(path => _now.File(path)?.Extract?.References.Count(reference => CodeGraphLinker.IsBase(reference.Kind)) ?? 0);
            return patch;
        }
    }

    /// <summary>The links of the part of one tree, each made from the one before: the last of them, and how far what it holds was told.</summary>
    private sealed class Chain
    {
        /// <summary>The links of the part of <paramref name="tree"/>, none made yet, which number their keys by <paramref name="keys"/>.</summary>
        public Chain(LinkPatchTree tree, CodeGraphLinker.LinkKeys keys)
        {
            (Tree, Hashes) = (tree, LinkKeyHashes.Following(keys));

            // What names a directory's scope stands from the first link on, and a file is held by what a link read.
            Reader = new(tree.Root, () => Link?.Memory!.Tree);
        }

        /// <summary>The tree.</summary>
        public LinkPatchTree Tree { get; }

        /// <summary>The last link; none before the first.</summary>
        public CodeGraphLinked? Link { get; set; }

        /// <summary>The hashes of the keys as its links number them.</summary>
        public LinkKeyHashes Hashes { get; }

        /// <summary>Tells what its files that stand with what is read of them alone hold.</summary>
        public CodeGraphLinker.PartsReader Reader { get; }

        /// <summary>The keys whose holders were asked.</summary>
        public HashSet<int> Keys { get; } = [];

        /// <summary>The types whose bases were walked up.</summary>
        public HashSet<string> Based { get; } = new(StringComparer.Ordinal);

        /// <summary>The types walked up for a base tests are built on.</summary>
        public HashSet<string> Built { get; } = new(StringComparer.Ordinal);

        /// <summary>The macros walked down.</summary>
        public HashSet<string> Macros { get; } = new(StringComparer.Ordinal);

        /// <summary>The nodes the walk of the macros came to before what declares them stood.</summary>
        public HashSet<string> MacrosAsked { get; set; } = new(StringComparer.Ordinal);
    }

    /// <summary>As what a file stands: more of it the greater.</summary>
    private enum Standing
    {
        /// <summary>By its path alone.</summary>
        Named,

        /// <summary>With what is read of its extract.</summary>
        Held,

        /// <summary>As its tree holds it.</summary>
        Whole,
    }

    /// <summary>
    /// A file that stands with what is read of it: the nodes that hold a key asked, taken as each is first asked. The first asking goes
    /// through its nodes for those keys alone, and the next for every key, kept from then on. What taking them
    /// costs is counted, and once it comes to what the whole file does, the file stands whole: so it is a step each node
    /// of the file, however many links ask a key of it more.
    /// </summary>
    private sealed class HeldFile(CodeGraphFile file, CodeGraphLinker.PartsReader reader)
    {
        private readonly HashSet<uint> _asked = [];
        private readonly HashSet<int> _nodes = [];

        /// <summary>What it holds of every key; none before it is asked twice.</summary>
        private CodeGraphLinker.FileParts? _parts;
        private bool _scanned;
        private bool _whole;
        private long _cost;

        /// <summary>The file with what holds each of <paramref name="keys"/>, none asked before, and each asked before.</summary>
        public CodeGraphFile Ask(IEnumerable<uint> keys)
        {
            if (_whole)
            {
                return file;
            }

            var come = Work.Each(keys).ToHashSet();
            var held = _scanned ? _parts ??= reader.Of(file) : reader.Of(file, come);
            var extract = file.Extract!;
            Work.Steps(_scanned ? 0 : extract.Nodes.Count);
            _scanned = true;

            foreach (var key in come.Where(held.Parts.ContainsKey))
            {
                _asked.Add(key);
                _nodes.UnionWith(held.Nodes.GetValueOrDefault(key) ?? []);
            }

            // What every cut holds beside its nodes.
            var beside = (extract.Edges?.Count ?? 0) + extract.Scopes.Count + extract.Imports.Count + held.Bases.Count;
            var cost = _asked.Count + _nodes.Count + beside;
            Work.Steps(cost);

            var cut = (_cost += cost) > held.Parts.Count + extract.Nodes.Count + (2L * beside) ? file : CodeGraphLinker.Cut(held, _asked, _nodes, reader);

            if (ReferenceEquals(cut, file))
            {
                (_whole, _parts) = (true, null);
            }

            return cut;
        }
    }

    /// <summary>What a change altered.</summary>
    /// <param name="Keys">The keys a finding reads, by their hashes.</param>
    /// <param name="Ids">The ids whose declarations are others.</param>
    /// <param name="Named">The files whose names the files' join moved.</param>
    /// <param name="Holds">The keys each file it touched held, and those it holds.</param>
    private sealed record ChangeTold(HashSet<uint> Keys, List<string> Ids, List<string> Named, Dictionary<string, (HashSet<uint> Was, HashSet<uint> Now)> Holds)
    {
        /// <summary>Whether what the change made otherwise of the bases and the macros of tests is still to be told.</summary>
        public bool Tests { get; set; } = true;
    }

    /// <summary>Takes each file of a language beneath a directory whose scope for it a changed file names otherwise as changed: it is read otherwise, though its own bytes stand.</summary>
    private void Rescoped()
    {
        var moved = new HashSet<(string Directory, string Language)>();

        foreach (var path in _changed)
        {
            var before = CodeGraphLinker.ScopeNamedBy(_was.File(path));
            var after = CodeGraphLinker.ScopeNamedBy(_now.File(path));

            if (before != after)
            {
                moved.UnionWith(new[] { before, after }.OfType<(string Directory, string Language, string Scope)>().Select(scope => (scope.Directory, scope.Language)));
            }
        }

        foreach (var (directory, language) in moved)
        {
            _changed.UnionWith(Work.Each(_was.Paths.Concat(_now.Paths))
                .Where(file => file.Value == language && (directory.Length == 0 || file.Key.StartsWith(directory + "/", StringComparison.Ordinal)))
                .Select(file => file.Key));
        }
    }

    /// <summary>Whether two files' items name the same files.</summary>
    private static bool NamesAlike(IReadOnlyList<ExtractItem>? one, IReadOnlyList<ExtractItem>? other)
        => ReferenceEquals(one, other) || string.Equals(Written(one), Written(other), StringComparison.Ordinal);

    private static string Written(IReadOnlyList<ExtractItem>? items) => JsonSerializer.Serialize(items ?? [], JsonStateFile.LineOptions);

    /// <summary>The links of the part of both trees as it is now, each made from its last by what came since.</summary>
    private (CodeGraphLinked Was, CodeGraphLinked Now) Linked(Chain before, Chain after, CodeGraphLinker.LinkKeys keys)
    {
        var part = new CodeGraphLinker.LinkedPart(_found, _bases, _ids, _names, keys) { Again = _again, IdsCome = _idsCome, NamesCome = _namesCome, Joined = _joined, Tables = _tables, Held = _keysHeld };
        var (come, asked) = (_come, _keysCome);

        (_come, _again, _idsCome, _namesCome, _keysCome) = (new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        _askedSince.Clear();
        _grown = false;

        foreach (var path in Work.Each(come))
        {
            asked.TryAdd(path, []);
        }

        Dictionary<CodeGraphFile, CodeGraphFile> stood = new(ReferenceEqualityComparer.Instance);

        return (Of(before), Of(after));

        CodeGraphLinked Of(Chain chain)
        {
            List<CodeGraphFile> files = [.. Work.Each(asked.Keys).Select(chain.Tree.File).OfType<CodeGraphFile>()];

            var linked = CodeGraphLinker.LinkOfPart(chain.Link, [.. files.Select(StandsAs)], chain.Tree.Root, _keyNaming, part);
            chain.Hashes.Follow(linked.Join!);
            return chain.Link = linked;

            // One the change did not touch stands as the same object in both trees.
            CodeGraphFile StandsAs(CodeGraphFile file) => stood.TryGetValue(file, out var made) ? made : stood[file] = _stands[file.Path] switch
            {
                Standing.Named => new CodeGraphFile(file.Path, file.Language, null),
                Standing.Held when file.Extract is not null => (_parts.TryGetValue(file, out var held) ? held : _parts[file] = new HeldFile(file, chain.Reader)).Ask(asked[file.Path]),
                _ => file,
            };
        }
    }

    /// <summary>Has the file at <paramref name="path"/> stand as <paramref name="standing"/>, where it does not as much.</summary>
    private void Stand(string path, Standing standing = Standing.Whole)
    {
        if (_stands.TryGetValue(path, out var stands) && stands >= standing)
        {
            return;
        }

        _stands[path] = standing;
        _come.Add(path);
        _grown = true;
    }

    /// <summary>Has the references and the passes of <paramref name="paths"/> found.</summary>
    private void Find(IEnumerable<string> paths)
    {
        foreach (var path in Work.Each(paths))
        {
            if (_found.Add(path))
            {
                Stand(path);
                _again.Add(path);
                _grown = true;
                _references += (_was.File(path)?.Extract?.References.Count ?? 0) + (_now.File(path)?.Extract?.References.Count ?? 0);
            }
        }
    }

    /// <summary>Has the bases of the types of <paramref name="paths"/> found.</summary>
    private void FindBases(IEnumerable<string> paths)
    {
        foreach (var path in Work.Each(paths))
        {
            if (_bases.Add(path) && !_found.Contains(path))
            {
                Stand(path);
                _again.Add(path);
                _grown = true;
            }
        }
    }

    /// <summary>Has the part each of <paramref name="paths"/> gives the files' join made.</summary>
    private void Join(IEnumerable<string> paths)
    {
        foreach (var path in Work.Each(paths))
        {
            if (_joined.Add(path) && !_found.Contains(path))
            {
                Stand(path);
                _again.Add(path);
                _grown = true;
            }
        }
    }

    /// <summary>Has every file that holds a part of <paramref name="key"/>, one of <paramref name="kind"/>, stand: by its path alone where that is all the key reads of it.</summary>
    private void HoldAll(Read kind, uint key) => Holding(key, kind is Read.Path or Read.FileName || CodeGraphLinker.IsOfJoin(kind));

    /// <summary>Has every file that holds <paramref name="key"/> stand, by its path alone where <paramref name="byPath"/>.</summary>
    private void Holding(uint key, bool byPath = false)
    {
        if (!_askedHolding.Add(key))
        {
            return;
        }

        _askedSince.Add(key);

        foreach (var path in Work.Each(_kept.Holding(key)))
        {
            Stand(path, byPath ? Standing.Named : Standing.Held);

            if (byPath)
            {
                continue;
            }

            _held.Add(path);

            // One that stands with what is read of it stands with what holds this key too.
            if (_stands[path] == Standing.Held)
            {
                (_keysCome.TryGetValue(path, out var keys) ? keys : _keysCome[path] = []).Add(key);
                _grown = true;
            }
        }
    }

    /// <summary>
    /// Has every file found whose findings or passes read one of <paramref name="keys"/>, itself or through a part of reads - and of one whose joins alone read it, its part of the files' join made and no reference
    /// found (<see cref="ILinkKept.Joining"/>).
    /// </summary>
    private void FindReaders(IEnumerable<uint> keys)
    {
        var pending = new Stack<uint>(keys);

        while (pending.TryPop(out var key))
        {
            Work.Step();

            if (!_askedReading.Add(key))
            {
                continue;
            }

            Find(_kept.Reading(key));
            Join(_kept.Joining(key));

            foreach (var part in _kept.ReadThrough(key))
            {
                pending.Push(LinkKeyHash.Part(part));
            }
        }
    }

    /// <summary>The files that declare the node <paramref name="id"/> in the tree as it was: those of the change are found already.</summary>
    private IReadOnlyCollection<string> Declaring(string id) => CodeGraphIds.PathOf(id) is { } path ? [path] : _kept.Holding(LinkKeyHash.Of(Read.Id, id));

    /// <summary>
    /// Has the first of the files the change did not touch that declare the node <paramref name="id"/> found where it is the first of all in one tree alone: what the node's own passes read is kept as read by
    /// that one (<see cref="LinkReads.FilesOf"/>), so a part of a type gone, come or given another path takes it to another file, or lets it go, though nothing of what those passes read moved.
    /// None for a namespace, which has no such pass: the first file of one is found for no reason of its own.
    /// </summary>
    private void FirstMoved(CodeGraphLinked was, CodeGraphLinked now, string id)
    {
        if ((Any(was.Memory!, id, HasPasses) || Any(now.Memory!, id, HasPasses))
            && Work.Each(Declaring(id)).Where(path => !_changed.Contains(path)).Min(StringComparer.Ordinal) is { } first && Leads(was, id, first) != Leads(now, id, first))
        {
            Find([first]);
        }
    }

    /// <summary>Whether a node such as <paramref name="node"/> may have passes of its own - its dispatches, its tests: any but a namespace, which is built on nothing and is no test.</summary>
    private static bool HasPasses(ExtractNode node) => node.Kind != CodeNodeKinds.Namespace;

    /// <summary>Whether no file the change touched declares the node <paramref name="id"/> in <paramref name="linked"/>'s tree before the one at <paramref name="first"/>.</summary>
    private bool Leads(CodeGraphLinked linked, string id, string first)
        => !Work.Each(linked.Memory!.Tables.Ids[QualifiedName.Of(id)]).Any(part => _changed.Contains(part.File.Path) && string.CompareOrdinal(part.File.Path, first) < 0);

    /// <summary>What the change altered, told of the files it touched as each link reads them.</summary>
    private ChangeTold AlteredBy(CodeGraphLinked was, CodeGraphLinked now, CodeGraphLinker.LinkKeys keys, LinkKeyHashes ofWas, CodeGraphLinker.PartsReader reader)
    {
        string[] changed = [.. _changed.Order(StringComparer.Ordinal)];
        var before = changed.Select(path => was.Memory!.Tree.Files.GetValueOrDefault(path)).ToList();
        var after = changed.Select(path => now.Memory!.Tree.Files.GetValueOrDefault(path)).ToList();
        var (held, holds) = (CodeGraphLinker.PartsHeld(before, keys, _was.Root), CodeGraphLinker.PartsHeld(after, keys, _now.Root));

        // The join of the tree as it was, with the change made: what its lookups find otherwise.
        var join = was.Join!.Changed(changed.Zip(after, (path, file) => (path, file)));
        var ofJoin = LinkKeyHashes.OfJoins(was.Join, join);
        var hashes = ofWas.With(join);
        var told = new ChangeTold(
            [.. join.Altered.Select(moved => ofJoin(moved.Lookup, moved.Key))],
            [],
            [.. join.Altered.Where(moved => moved.Lookup == CodeFileJoin.Lookup.Names).Select(moved => moved.Key)],
            new(StringComparer.Ordinal));
        var numbers = new HashSet<int>();
        var given = new Dictionary<int, CodeGraphLinker.GivenIds>();

        // What names a file by the machine's absolute path reads where the tree stands.
        if (!CodeGraphTreeRoot.Same(_was.Root, _now.Root))
        {
            told.Keys.Add(LinkKeyHash.Of(Read.TreeRoot, string.Empty));
        }

        for (var at = 0; at < changed.Length; at++)
        {
            if (before[at] is null || after[at] is null)
            {
                told.Keys.Add(LinkKeyHash.Of(Read.Path, changed[at]));
                told.Keys.Add(LinkKeyHash.Of(Read.FileName, CodeGraphIds.FileName(changed[at])));
            }

            foreach (var key in held[at].Keys.Union(holds[at].Keys))
            {
                IReadOnlyList<object> had = held[at].GetValueOrDefault(key) ?? [];
                IReadOnlyList<object> has = holds[at].GetValueOrDefault(key) ?? [];

                if (!CodeGraphLinker.GivenIds.Take(given, key, had, has) && !had.SequenceEqual(has))
                {
                    numbers.Add(key);
                    told.Keys.Add(hashes[key]);
                }
            }

            told.Holds[changed[at]] = (
                before[at] is { } one ? LinkKeeping.HoldsOf(one, held[at].Keys, hashes, was.Join) : [],
                after[at] is { } other ? LinkKeeping.HoldsOf(other, holds[at].Keys, hashes, now.Join!) : []);
        }

        // An id comes to stand under a name, or goes from it, where no file the change did not touch gives it: those say what they said.
        var read = new Dictionary<string, CodeGraphLinker.FileParts>(StringComparer.Ordinal);
        told.Keys.UnionWith(Work.Each(given).Where(name => !GivenByOthers(name.Value, hashes[name.Key], reader, read)).Select(name => hashes[name.Key]));

        // A file whose names the items of another moved is found by others, though it is what it was.
        foreach (var path in told.Named.Where(path => !told.Holds.ContainsKey(path)).ToList())
        {
            told.Holds[path] = ([.. LinkKeeping.FoundBy(path, was.Join)], [.. LinkKeeping.FoundBy(path, now.Join!)]);
        }

        told.Ids.AddRange(numbers.Select(keys.At).Where(key => key.Table == (int)Read.Id).Select(key => key.Text!()));
        return told;
    }

    /// <summary>
    /// Whether each id the changed files give <paramref name="name"/> in one tree alone is given it by a file they are not among: read of those held under <paramref name="key"/>
    /// one after another, until each id is met - the first gives a namespace's, however many files it has.
    /// </summary>
    /// <param name="name">What the changed files give the name.</param>
    /// <param name="key">The hash of its key.</param>
    /// <param name="reader">Reads what a file of the tree as it was holds.</param>
    /// <param name="read">What each file read so holds, read once whatever names are asked of it.</param>
    private bool GivenByOthers(CodeGraphLinker.GivenIds name, uint key, CodeGraphLinker.PartsReader reader, Dictionary<string, CodeGraphLinker.FileParts> read)
    {
        var left = name.Ids.ToHashSet();

        if (left.Count == 0)
        {
            return true;
        }

        foreach (var path in Work.Each(_kept.Holding(key)).Where(path => !_changed.Contains(path)))
        {
            if (_was.File(path) is not { Extract: not null } file)
            {
                continue;
            }

            var parts = (read.TryGetValue(path, out var known) ? known : read[path] = reader.Of(file)).Parts.GetValueOrDefault(key) ?? [];

            // One held for another key of this hash gives another name's.
            left.ExceptWith(parts.OfType<CodeGraphLinker.GivenId>().Where(part => part.Qualified == name.Qualified).Select(part => part.Id));

            if (left.Count == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Has everything stand that the last link of <paramref name="chain"/> read and the one before it did not: each file that holds a part of a key; each
    /// that gives a type's bases it went through, found, and so on up; and each that gives the calls it read, found. And has each
    /// file found that declares a node, or holds a part of a name, whose passes it made: so all of what those read is known.
    /// </summary>
    private void Close(Chain chain, CodeGraphLinker.LinkKeys keys)
    {
        var (memory, grown) = (chain.Link!.Memory!, chain.Link.Grown!);
        var (built, macros, based) = (new List<string>(), new List<string>(), new List<string>());

        foreach (var number in Work.Each(grown.Keys))
        {
            if ((!memory.Reads.Reads(number) && !memory.Passes.Readers.Reads(number)) || !chain.Keys.Add(number))
            {
                continue;
            }

            var (table, _, text) = keys.At(number);
            HoldAll((Read)table, chain.Hashes[number]);

            switch ((Read)table)
            {
                case Read.Bases:
                    based.Add(text!());
                    break;

                // The bases that leave a type; a test's own calls leave a node whose files are found below.
                case Read.Edges:
                    based.Add(text!());
                    Find(_kept.Holding(LinkKeyHash.SaidOf(text!())));
                    break;

                case Read.TestBuilt:
                    built.Add(text!());
                    break;

                case Read.TestMacro:
                    macros.Add(text!());
                    break;
            }
        }

        // An edge come to leave a node a walk went through is one it goes on by.
        foreach (var edge in Work.Each(grown.Edges))
        {
            if (CodeGraphLinker.IsBuilt(edge.Kind))
            {
                based.AddRange(chain.Based.Contains(edge.From) ? [edge.To] : []);
                built.AddRange(chain.Built.Contains(edge.From) ? [edge.To] : []);
            }
            else if (edge.Kind == CodeEdgeKinds.Calls && chain.Macros.Contains(edge.From))
            {
                macros.Add(edge.To);
            }
        }

        // A type's bases, and theirs, as far up as either tree's are known: each lap has them all, not one more.
        Walk(based, chain.Based, id =>
        {
            FindBases(Declaring(id));
            return Leaving(memory, id).Concat(Before(id)).Where(edge => CodeGraphLinker.IsBuilt(edge.Kind)).Select(edge => edge.To);
        });

        // Whether a type is built on one tests are built on is told by its bases, however far up.
        Walk(built, chain.Built, id =>
        {
            FindBases(Declaring(id));
            Find(_kept.Holding(LinkKeyHash.SaidOf(id)));
            return Leaving(memory, id).Concat(Before(id)).Where(edge => CodeGraphLinker.IsBuilt(edge.Kind)).Select(edge => edge.To);
        });

        // Whether a macro writes a test is told by the macros it calls, however far down.
        macros.AddRange(chain.MacrosAsked);
        chain.MacrosAsked = new(StringComparer.Ordinal);
        Walk(
            macros,
            chain.Macros,
            id =>
            {
                Find(Declaring(id));
                Find(_kept.Holding(LinkKeyHash.SaidOf(id)));
                return Leaving(memory, id).Concat(Before(id)).Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.To);
            },
            id => InMacros(memory, id, chain.MacrosAsked));

        foreach (var owner in Work.Each(grown.Passes).Where(memory.Passes.Reads.ContainsKey))
        {
            if (owner.Pass is OutputOwner.Dispatches or OutputOwner.Tests)
            {
                Find(Declaring(owner.Of));
            }
            else if (owner.Pass == OutputOwner.Documents)
            {
                // Made of what the join of each file that declares the node gives.
                Join(Declaring(owner.Of));
            }
            else if (owner.Pass == OutputOwner.Parts)
            {
                Find(_kept.Holding(LinkKeyHash.Of(Read.Parted, owner.Of)));
            }
        }

        // A read that binds what it reads to a type is joined by what the reference that names the type found.
        Find(Work.Each(grown.Passes).Where(owner => owner.Pass == OutputOwner.Joins && memory.JoinBound.TryGetValue(owner.Of, out var given) && given.Bound.Length > 0).Select(owner => owner.Of));

        // The passes of what either tree declares are made in both links: a node one declares no more gave something in the other.
        foreach (var node in grown.Files.Where(file => _found.Contains(file.Path)).SelectMany(file => Work.Each(file.Extract?.Nodes ?? [])))
        {
            var id = node.Id.Whole();

            if (Come(_ids, _idsCome, id) && HasPasses(node))
            {
                Declared(id);
            }

            if (node.Part)
            {
                Come(_names, _namesCome, node.Qualified.Whole());
            }
        }

        bool Come(HashSet<string> all, HashSet<string> since, string one)
        {
            if (!all.Add(one))
            {
                return false;
            }

            since.Add(one);
            _grown = true;
            return true;
        }
    }

    /// <summary>
    /// Has stand what tells which passes of the node <paramref name="id"/>, one a file found declares, are made, for another file that declares it may: a base another gives it, by which its members answer
    /// those of its bases - so that one is found - and what says a declaration of it may be a test. A pass not made for want of it would be taken for one that gives nothing in either tree.
    /// </summary>
    private void Declared(string id)
    {
        if (Before(id).Any(edge => CodeGraphLinker.IsBase(edge.Kind)))
        {
            Find(Declaring(id));
        }

        HoldAll(Read.Id, LinkKeyHash.Of(Read.Id, id));
    }

    /// <summary>Has what each owner either link gave another part than its last did summed (<see cref="_moved"/>).</summary>
    private void Summed(Dictionary<OutputOwner, (OwnedOutput? Was, OwnedOutput? Now)> was, Dictionary<OutputOwner, (OwnedOutput? Was, OwnedOutput? Now)> now)
    {
        // An owner's parts in both trees are taken together, so what both give is held no longer than that.
        foreach (var owner in Work.Each(was.Keys.Union(now.Keys)))
        {
            var (before, after) = (was.GetValueOrDefault(owner), now.GetValueOrDefault(owner));
            _moved.Give(before.Was, 1);
            _moved.Give(before.Now, -1);
            _moved.Give(after.Was, -1);
            _moved.Give(after.Now, 1);
        }
    }

    private static IEnumerable<CodeEdge> Leaving(CodeGraphLinker.LinkMemory memory, string id) => memory.Output.From.TryGetValue(id, out var leaving) ? leaving : [];

    private static IEnumerable<CodeEdge> Reaching(CodeGraphLinker.LinkMemory memory, string id) => memory.Output.To.TryGetValue(id, out var reaching) ? reaching : [];

    /// <summary>
    /// Whether the node <paramref name="id"/> is one the walk of the macros goes through, its files standing with their extracts: put in
    /// <paramref name="asked"/>, to be asked again of the next link, where they may not stand yet.
    /// </summary>
    private bool InMacros(CodeGraphLinker.LinkMemory memory, string id, HashSet<string> asked)
    {
        var key = LinkKeyHash.Of(Read.Id, id);

        if (!CodeCandidateSet.IsId(id))
        {
            HoldAll(Read.Id, key);
        }

        if (CodeGraphLinker.InMacroWalk(id, at => Any(memory, at, CodeGraphLinker.IsMacro)))
        {
            return true;
        }

        if (_askedSince.Contains(key))
        {
            asked.Add(id);
        }

        return false;
    }

    /// <summary>Whether a declaration of <paramref name="id"/> in <paramref name="memory"/>'s tree is what <paramref name="asked"/> asks.</summary>
    private static bool Any(CodeGraphLinker.LinkMemory memory, string id, Func<ExtractNode, bool> asked) => memory.Tables.Ids[QualifiedName.Of(id)].Any(part => asked(part.Node));

    /// <summary>
    /// Goes from each of <paramref name="from"/> - of those <paramref name="through"/> says it goes through, where given - to what <paramref name="next"/> gives of it, each
    /// not in <paramref name="met"/> once, and put there: those it met.
    /// </summary>
    private static List<string> Walk(IEnumerable<string> from, HashSet<string> met, Func<string, IEnumerable<string>> next, Func<string, bool>? through = null)
    {
        var (come, pending) = (new List<string>(), new Stack<string>(from));

        while (pending.TryPop(out var id))
        {
            Work.Step();

            if (!met.Contains(id) && through?.Invoke(id) != false)
            {
                met.Add(id);
                come.Add(id);

                foreach (var one in next(id))
                {
                    pending.Push(one);
                }
            }
        }

        return come;
    }

    /// <summary>
    /// Has the files stand that say an edge a file found says, for the first of them alone gives it; and has the one found that
    /// is the first now, or was, where the change moved it: of the edges said by <paramref name="come"/>, the files the last links read otherwise than those before.
    /// </summary>
    private void Says(CodeGraphLinked was, CodeGraphLinked now, IEnumerable<CodeGraphFile> come)
    {
        var asked = new HashSet<(string From, string To, string Kind)>();

        foreach (var file in come)
        {
            foreach (var said in Work.Each(file.Extract?.SaidEdges(file.Path) ?? []))
            {
                var edge = (said.From, said.To, said.Kind);

                if (_found.Contains(file.Path) && _said.Add(edge))
                {
                    Holding(LinkKeyHash.Said(said.From, said.To, said.Kind));
                }

                asked.Add(edge);
            }
        }

        foreach (var edge in asked.Where(_said.Contains))
        {
            var (before, after) = (First(was, edge), First(now, edge));

            if (before != after)
            {
                Find(new[] { before, after }.OfType<string>());
            }
        }

        static string? First(CodeGraphLinked linked, (string From, string To, string Kind) said) => linked.Memory!.Tables.Said[said] is [var first, ..] ? first : null;
    }

    /// <summary>
    /// Has every file found that read whether a type is built on one tests are built on, or whether a macro writes a test, where
    /// the change may have moved that: of each type and macro it made otherwise, or whose bases or calls moved, and of every
    /// one built on it, or that calls it, however far.
    /// </summary>
    /// <param name="was">The link of the tree as it was.</param>
    /// <param name="now">The link of the tree as it is.</param>
    /// <param name="moved">The edges the passes over edges read that moved since this was last asked.</param>
    /// <param name="first">Whether this was never asked: what the change made otherwise of each type and macro is told once.</param>
    private void Tests(CodeGraphLinked was, CodeGraphLinked now, List<CodeEdge> moved, bool first)
    {
        var (before, after) = (was.Memory!, now.Memory!);
        List<string> declared = !first ? [] : [.. _changed.SelectMany(path => new[] { before, after }.SelectMany(memory => memory.Tree.Files.GetValueOrDefault(path)?.Extract?.Nodes ?? []))
            .Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal)];

        var built = Walk(
            moved.Where(edge => CodeGraphLinker.IsBuilt(edge.Kind)).Select(edge => edge.From).Concat(Work.Each(declared).Where(id => Otherwise(id, CodeGraphLinker.IsTestBase))),
            _builtOtherwise,
            id => To(id, CodeGraphLinker.IsBuilt));
        FindReaders(built.Select(id => LinkKeyHash.Of(Read.TestBuilt, id)));

        // What the change made a macro, or one no more, is met whichever it is now.
        List<string> made = [.. Work.Each(declared).Where(id => Otherwise(id, CodeGraphLinker.IsMacro) || Otherwise(id, CodeGraphLinker.IsTestMacro))];
        _writtenOtherwise.UnionWith(made);

        var asked = _macrosAsked;
        _macrosAsked = new(StringComparer.Ordinal);

        var written = Walk(
            moved.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.From).Concat(asked).Concat(made.SelectMany(Calling)),
            _writtenOtherwise,
            Calling,
            Macro);
        FindReaders(made.Concat(written).Select(id => LinkKeyHash.Of(Read.TestMacro, id)));

        IEnumerable<string> Calling(string id) => To(id, static kind => kind == CodeEdgeKinds.Calls);

        bool Otherwise(string id, Func<ExtractNode, bool> asked) => Any(before, id, asked) != Any(after, id, asked);

        bool Macro(string id) => InMacros(before, id, _macrosAsked) || InMacros(after, id, _macrosAsked);

        IEnumerable<string> To(string id, Func<string, bool> kind)
            => _kept.Reaching(id).Concat(Reaching(after, id)).Where(edge => kind(edge.Kind)).Select(edge => edge.From).Distinct(StringComparer.Ordinal);
    }

    /// <summary>The edges of those the passes over edges read (<see cref="KeptOutput.Indexed"/>) that moved of the record: of what the links gave otherwise since this was last asked alone.</summary>
    private List<CodeEdge> MovedSince()
    {
        var (since, sets) = _moved.TakeSince();
        var (moved, asked) = (new List<CodeEdge>(), new LinkPatch());

        foreach (var place in Work.Each(since))
        {
            if (_moved.Edges.TryGetValue(place, out var by) && Edge(asked, place, by) is { } edge)
            {
                moved.Add(edge);
            }
        }

        // A set leads to its members while some owner holds it.
        foreach (var id in Work.Each(sets))
        {
            if (_moved.Sets.TryGetValue(id, out var set) && Held(asked, id, set.By) is { } held)
            {
                foreach (var edge in Work.Each(KeptOutput.MembersOf(set.Set)).Where(edge => KeptOutput.Indexed(edge.Kind)))
                {
                    var by = new int[CodeConfidences.All.Count];
                    by[CodeConfidences.Rank(edge.Confidence)] = held ? 1 : -1;

                    if (Edge(asked, (edge.From, edge.To, edge.Kind, edge.Line), by) is { } member)
                    {
                        moved.Add(member);
                    }
                }
            }
        }

        return moved;
    }

    /// <summary>
    /// Puts what <paramref name="moved"/>, the difference of what the two links' owners gave, makes of what the record sums over every
    /// owner in <paramref name="patch"/>.
    /// </summary>
    private void Applied(LinkPatch patch, OutputMoved moved)
    {
        foreach (var (id, (set, by)) in Work.Each(moved.Sets))
        {
            if (Held(patch, id, by) is not { } held)
            {
                continue;
            }

            patch.Nodes[id] = held ? new CodeGraphSymbol(id, CodeNodeKinds.Candidates, []) : null;

            // A set leads to its members while some owner holds it.
            foreach (var edge in KeptOutput.MembersOf(set))
            {
                var place = (edge.From, edge.To, edge.Kind, edge.Line);
                (moved.Edges.TryGetValue(place, out var counts) ? counts : moved.Edges[place] = new int[CodeConfidences.All.Count])[CodeConfidences.Rank(edge.Confidence)] += held ? 1 : -1;
            }
        }

        foreach (var (id, (set, by)) in Work.Each(moved.Files))
        {
            if (Held(patch, id, by) is { } held)
            {
                patch.Nodes[id] = held ? new CodeGraphSymbol(id, CodeNodeKinds.Files, []) { Set = set } : null;
            }
        }

        foreach (var (id, by) in Work.Each(moved.Generated))
        {
            if (Held(patch, id, by) is { } held)
            {
                patch.Nodes[id] = held ? new CodeGraphSymbol(id, CodeNodeKinds.Generated, []) : null;
            }
        }

        foreach (var (id, node) in patch.Nodes)
        {
            Count(patch.Schemes, CodeGraphIds.Scheme(id), node is null ? -1 : 1);
        }

        foreach (var (place, by) in Work.Each(moved.Edges).Where(edge => edge.Value.Any(count => count != 0)))
        {
            Edge(patch, place, by);
        }

        foreach (var (id, by) in Work.Each(moved.External).Where(node => node.Value != 0))
        {
            patch.External[id] = Counted(id, _kept.External(id) + by);
        }

        foreach (var node in Work.Each(moved.Signs).Where(sign => sign.Value != 0).GroupBy(sign => sign.Key.Id, StringComparer.Ordinal))
        {
            var signs = _kept.Signs(node.Key).ToImmutableSortedSet(StringComparer.Ordinal);
            var now = signs;

            foreach (var ((id, sign), by) in node)
            {
                now = Times(patch, OutputGiven.Sign(id, sign), signs.Contains(sign), by) > 0 ? now.Add(sign) : now.Remove(sign);
            }

            if (!now.SetEquals(signs))
            {
                patch.Signs[node.Key] = [.. now];
            }
        }
    }

    /// <summary>
    /// Puts the edge at <paramref name="place"/> in <paramref name="patch"/> as it is given <paramref name="by"/> times more, by how
    /// sure: the edge that moved - as it was, where it is none now - or none where it is as sure as it was.
    /// </summary>
    private CodeEdge? Edge(LinkPatch patch, (string From, string To, string Kind, int Line) place, int[] by)
    {
        var what = OutputGiven.Edge(place);
        var (known, before) = (_kept.Given(what), EdgeAt(place));
        var was = known is not null ? [.. known] : new int[CodeConfidences.All.Count];

        if (known is null && before is not null)
        {
            was[CodeConfidences.Rank(before.Confidence)] = 1;
        }

        int[] now = [.. was.Zip(by, (count, more) => Counted(what, count + more))];
        Kept(patch, what, known, now);
        var surest = KeptOutput.SurestOf(now);

        if (surest == before?.Confidence)
        {
            return null;
        }

        var edge = patch.Edges[place] = surest is null ? null : new CodeEdge(place.From, place.To, place.Kind, place.Line, surest);

        if (edge is null || before is null)
        {
            Count(patch.Kinds, place.Kind, edge is null ? -1 : 1);
        }

        return edge ?? before;
    }

    /// <summary>Whether the node <paramref name="id"/>, held while an edge names it, is held now it is <paramref name="by"/> times more; none where that is what it was.</summary>
    private bool? Held(LinkPatch patch, string id, int by)
    {
        if (by == 0)
        {
            return null;
        }

        var was = _kept.Node(id) is not null;
        var now = Times(patch, OutputGiven.Held(id), was, by) > 0;
        return now == was ? null : now;
    }

    /// <summary>How often <paramref name="what"/>, which the record holds or not, is given now it is <paramref name="by"/> times more.</summary>
    private int Times(LinkPatch patch, string what, bool held, int by)
    {
        var known = _kept.Given(what);
        var now = Counted(what, (known?[0] ?? (held ? 1 : 0)) + by);
        Kept(patch, what, known, [now]);
        return now;
    }

    /// <summary>Has how often <paramref name="what"/> is given said where it is more than once, and no more where it was.</summary>
    private static void Kept(LinkPatch patch, string what, IReadOnlyList<int>? known, IReadOnlyList<int> now)
    {
        if (now.Sum() > 1 || known is not null)
        {
            patch.Given[what] = now.Sum() > 1 ? now : null;
        }
    }

    private static int Counted(string what, int count)
        => count >= 0 ? count : throw new InvalidDataException($"the graph's record says '{what.Replace('\0', ' ')}' was given less often than what gave it did");

    private static void Count(Dictionary<string, int> counts, string key, int by) => counts[key] = counts.GetValueOrDefault(key) + by;

    /// <summary>The edge at <paramref name="place"/> in the record; none where it holds none.</summary>
    private CodeEdge? EdgeAt((string From, string To, string Kind, int Line) place) => LeavingBefore(place.From).GetValueOrDefault(place);

    /// <summary>The edges the record says leave the node <paramref name="id"/>.</summary>
    private IEnumerable<CodeEdge> Before(string id) => LeavingBefore(id).Values;

    private Dictionary<(string From, string To, string Kind, int Line), CodeEdge> LeavingBefore(string id)
        => _leaving.TryGetValue(id, out var leaving) ? leaving : _leaving[id] = _kept.Leaving(id).ToDictionary(edge => (edge.From, edge.To, edge.Kind, edge.Line));

    /// <summary>Puts each node of a file or a declaration the change moved in <paramref name="patch"/>, beside those held while an edge names them, and the owners whose parts moved.</summary>
    private void Nodes(LinkPatch patch, CodeGraphLinked now, ChangeTold told)
    {
        foreach (var id in Work.Each(told.Ids.Concat(_changed.Concat(told.Named).Select(CodeGraphIds.FileId)).Distinct(StringComparer.Ordinal)))
        {
            var (before, after) = (_kept.Node(id), now.SymbolOf(id));

            if (LinkChange.Alike(before, after))
            {
                continue;
            }

            patch.Nodes[id] = after;

            if (CodeGraphIds.PathOf(id) is null && (before is null || after is null))
            {
                Count(patch.Schemes, CodeGraphIds.Scheme(id), after is null ? -1 : 1);
            }
        }

        // A node come to be another's, or its own, takes its edges with it: the part it leaves moved, and the one it joins.
        var leaves = patch.Nodes.Keys.Concat(patch.Edges.Keys.Select(edge => edge.From)).Concat(patch.External.Keys).Concat(patch.Signs.Keys).Distinct(StringComparer.Ordinal);
        patch.Owners = [.. Work.Each(leaves).SelectMany(id => new[] { OwnerOf(_kept.Node(id)), OwnerOf(patch.Nodes.TryGetValue(id, out var node) ? node : _kept.Node(id)) }).OfType<LinkOwner>().Distinct().Order()];

        // A node one side holds none of is part of no owner there.
        static LinkOwner? OwnerOf(CodeGraphSymbol? node) => node is null ? null : LinkOwner.Of(node);
    }

    /// <summary>Puts what the change moved of the keys the files hold and read in <paramref name="patch"/>.</summary>
    private void Kept(LinkPatch patch, ChangeTold told, LinkReads was, LinkReads now)
    {
        foreach (var (path, (before, after)) in told.Holds)
        {
            foreach (var key in before.Except(after))
            {
                patch.Holds.Go(key, path);
            }

            foreach (var key in after.Except(before))
            {
                patch.Holds.Put(key, path);
            }
        }

        // What a file reads now is told by the two links alone, never by the record's readers of a key, which may be every file: a part of
        // reads is named by all it reads, and so is a cycle's, whichever of its members was asked first.
        // Of a file whose part of the files' join alone was made they tell what its joins read, which the record keeps apart.
        Told(patch.Reads, _found, was.Files, now.Files);
        Told(patch.Joins, _found.Union(_joined), was.Joins, now.Joins);

        // One the record holds for a file outside the part is put again as it stands there: a part is named by all it reads.
        foreach (var (part, keys) in Work.Each(now.Parts).Where(part => !was.Parts.ContainsKey(part.Key)))
        {
            foreach (var key in keys)
            {
                patch.Through.Put(key, part);
            }
        }

        // A part nothing reads through any more goes, and then each that only it read through. The record holds no count of who reads
        // one: its readers are read until the first that is left, past those alone the change took out.
        var left = was.Parts.Keys.Where(part => !now.Parts.ContainsKey(part)).ToLookup(LinkKeyHash.Part);
        var (gone, pending) = (new HashSet<uint>(), new Stack<uint>(left.SelectMany(parts => parts)));

        while (pending.TryPop(out var part))
        {
            Work.Step();
            var key = LinkKeyHash.Part(part);

            if (gone.Contains(part) || patch.Reads.Come.ContainsKey(key) || patch.Joins.Come.ContainsKey(key) || patch.Through.Come.ContainsKey(key)
                || _kept.Reading(key).Any(path => patch.Reads.Gone.GetValueOrDefault(key)?.Contains(path) != true)
                || _kept.Joining(key).Any(path => patch.Joins.Gone.GetValueOrDefault(key)?.Contains(path) != true)
                || _kept.ReadThrough(key).Any(reader => !gone.Contains(reader)))
            {
                continue;
            }

            gone.Add(part);

            foreach (var read in was.Parts[part])
            {
                patch.Through.Go(read, part);

                foreach (var beneath in left[read])
                {
                    pending.Push(beneath);
                }
            }
        }

        static void Told(LinkMoved<string> moved, IEnumerable<string> paths, Dictionary<string, HashSet<uint>> was, Dictionary<string, HashSet<uint>> now)
        {
            foreach (var path in Work.Each(paths))
            {
                var (before, after) = (was.GetValueOrDefault(path) ?? [], now.GetValueOrDefault(path) ?? []);

                foreach (var key in Work.Each(before).Where(key => !after.Contains(key)))
                {
                    moved.Go(key, path);
                }

                foreach (var key in Work.Each(after).Where(key => !before.Contains(key)))
                {
                    moved.Put(key, path);
                }
            }
        }
    }
}
