using System.Globalization;
using Read = DssHarness.Core.Codebase.CodeGraphLinker.Read;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a link that is not in this process answers and keeps, read a question at a time: what a change of its tree is linked
/// from (<see cref="LinkPatcher"/>). A key is asked by its hash (<see cref="LinkKeyHash"/>), so what is read of one may be of
/// another too: that picks more files to link than the change needs, never fewer.
/// </summary>
internal interface ILinkKept
{
    /// <summary>The files that hold a part of <paramref name="key"/>.</summary>
    IReadOnlyCollection<string> Holding(uint key);

    /// <summary>The files a finding or a pass of which read <paramref name="key"/> itself, each read as it is come to: but the passes <see cref="Joining"/> answers for.</summary>
    IEnumerable<string> Reading(uint key);

    /// <summary>
    /// The files whose part of the files' join, or the keys' join made of it (<see cref="OutputOwner.IsOfJoins"/>), read <paramref name="key"/> itself, each read as it is come to. Kept apart, for a change makes
    /// those anew alone: what they read no more is taken from what they read, and never from what a reference of the file does, though the two be of one hash.
    /// </summary>
    IEnumerable<string> Joining(uint key);

    /// <summary>The parts of reads, each by its hash, that read <paramref name="key"/> themselves (<see cref="LinkReads"/>), each read as it is come to.</summary>
    IEnumerable<uint> ReadThrough(uint key);

    /// <summary>The node of <paramref name="id"/>; none where the link holds none.</summary>
    CodeGraphSymbol? Node(string id);

    /// <summary>Each edge that leaves the node <paramref name="id"/>.</summary>
    IEnumerable<CodeEdge> Leaving(string id);

    /// <summary>Each edge that reaches the node <paramref name="id"/>.</summary>
    IEnumerable<CodeEdge> Reaching(string id);

    /// <summary>How many references of the node <paramref name="id"/> named nothing the repository declares.</summary>
    int External(string id);

    /// <summary>The signs of the node <paramref name="id"/>.</summary>
    IReadOnlyList<string> Signs(string id);

    /// <summary>How often <paramref name="what"/> was given (<see cref="OutputGiven"/>); none where it was once, or not at all (<see cref="KeptOutput.GivenOften"/>).</summary>
    IReadOnlyList<int>? Given(string what);
}

/// <summary>
/// The hash a key of the linker's (<see cref="Read"/>) is kept by outside the process that numbered it: of what the key is, never
/// of a number. Two keys of one hash are read as one, so what is found by them is of both.
/// </summary>
internal static class LinkKeyHash
{
    /// <summary>The kinds of keys kept beside the linker's own: past every one of those.</summary>
    private const int Beside = 1000;

    /// <summary>The key every file is held under whose extract a lookup of the files' join reads, or which names the scope of others: what stands whole in every link of a part.</summary>
    public static uint Always { get; } = Kept(Beside, 0);

    /// <summary>The key of an edge a compiler says: the files that say it.</summary>
    public static uint Said(string from, string to, string kind) => Kept(Beside + 1, QualifiedName.HashOf($"{from}\0{to}\0{kind}"));

    /// <summary>The key of the edges a compiler says of the node <paramref name="from"/> that a pass over edges may read.</summary>
    public static uint SaidOf(string from) => Kept(Beside + 2, QualifiedName.HashOf(from));

    /// <summary>The key of what a file's last binding says (<see cref="ExtractBoundTo"/>), of <paramref name="kind"/> and <paramref name="text"/>: the files that say it.</summary>
    public static uint Bound(ExtractBoundToKind kind, string text = "") => Kept(Beside + 4 + (int)kind, QualifiedName.HashOf(text));

    /// <summary>The key of the part of reads of hash <paramref name="part"/>.</summary>
    public static uint Part(uint part) => Kept(Beside + 3, part);

    /// <summary>The key of <paramref name="kind"/> whose text is of <paramref name="hash"/>.</summary>
    public static uint Of(Read kind, ulong hash) => Kept((int)kind, hash);

    /// <summary>The key of <paramref name="kind"/> of <paramref name="text"/>.</summary>
    public static uint Of(Read kind, string text) => Of(kind, QualifiedName.HashOf(text));

    /// <summary>The hash of <paramref name="own"/> beneath what <paramref name="above"/> is the hash of.</summary>
    public static ulong Under(ulong above, ulong own)
    {
        // The finalizer of SplitMix64: every bit of what goes in moves every bit of what comes out.
        var mixed = (above * 0x9e3779b97f4a7c15) + own + 1;
        mixed = (mixed ^ (mixed >> 30)) * 0xbf58476d1ce4e5b9;
        mixed = (mixed ^ (mixed >> 27)) * 0x94d049bb133111eb;
        return mixed ^ (mixed >> 31);
    }

    private static uint Kept(int kind, ulong hash) => (uint)(Under((ulong)kind + 1, hash) >> 32);
}

/// <summary>
/// The hash of each key a link numbered (<see cref="LinkKeyHash"/>). A key told by a number of another - a directory's path
/// mappings by the directory above it, a place of the files' join by its own - is hashed by what that number stands for.
/// </summary>
internal sealed class LinkKeyHashes
{
    private readonly Dictionary<int, uint> _of = [];

    /// <summary>The keys, where each is hashed as it is asked for: those of links made one from another (<see cref="Follow"/>).</summary>
    private readonly CodeGraphLinker.LinkKeys? _following;

    /// <summary>The hash of each place met of each tree a lookup of those links' joins is keyed by the places of, by its number, by what reads it.</summary>
    private readonly Dictionary<Read, Dictionary<int, ulong>> _places = [];

    /// <summary>The hash of what each key of a directory's mappings stands for, by its number.</summary>
    private readonly Dictionary<int, ulong> _mappings = [];

    private LinkKeyHashes(CodeGraphLinker.LinkKeys following, Dictionary<Read, Dictionary<int, ulong>> places) => (_following, _places) = (following, places);

    /// <summary>
    /// The hashes of <paramref name="keys"/>, told by their numbers, as links each made from the one before number them: each hashed as it is first asked for, and never a walk of them
    /// all. The join of each such link is followed first (<see cref="Follow"/>).
    /// </summary>
    public static LinkKeyHashes Following(CodeGraphLinker.LinkKeys keys)
        => new(keys, Enum.GetValues<CodeFileJoin.Lookup>().Where(CodeFileJoin.IsByPlace).ToDictionary(CodeGraphLinker.ReadOf, _ => new Dictionary<int, ulong> { [KeptPrefixes.Top] = 0 }));

    /// <summary>These hashes and what <paramref name="join"/>, made of the join last followed, numbers beside it: for a change of it no link is made from.</summary>
    public LinkKeyHashes With(CodeFileJoin join)
    {
        var made = new LinkKeyHashes(_following!, _places.ToDictionary(places => places.Key, places => new Dictionary<int, ulong>(places.Value)));
        made.Follow(join);
        return made;
    }

    /// <summary>Takes the places <paramref name="join"/> made that the one it was made from did not hold: a step each key it altered. A place is numbered once for good.</summary>
    public void Follow(CodeFileJoin join)
    {
        foreach (var (lookup, key) in Work.Each(join.Altered))
        {
            if (key.IndexOf('?', StringComparison.Ordinal) is >= 0 and var asked && CodeFileJoin.IsByPlace(lookup)
                && int.Parse(key.AsSpan(0, asked), CultureInfo.InvariantCulture) is var above && join.PlaceOf(lookup, above, key[(asked + 1)..]) is { } place)
            {
                // The place above it was made first, so its key was altered first, or it stood.
                var places = _places[CodeGraphLinker.ReadOf(lookup)];
                places[place] = LinkKeyHash.Under(places[above], QualifiedName.HashOf(key[(asked + 1)..]));
            }
        }
    }

    /// <summary>Hashes every key of <paramref name="keys"/>, a place's by the first of <paramref name="joins"/> that holds it.</summary>
    public LinkKeyHashes(CodeGraphLinker.LinkKeys keys, params CodeFileJoin[] joins)
    {
        var places = Enum.GetValues<CodeFileJoin.Lookup>()
            .Where(lookup => lookup is CodeFileJoin.Lookup.FileEnding or CodeFileJoin.Lookup.DirectoryEnding or CodeFileJoin.Lookup.EmbeddedBegins or CodeFileJoin.Lookup.EmbeddedEnds)
            .ToDictionary(CodeGraphLinker.ReadOf, lookup => PlacesOf(lookup, joins));
        var mappings = new List<(int Number, string Text)>();

        foreach (var (table, number, hash, text) in keys.Every())
        {
            var kind = (Read)table;

            if (kind == Read.Mappings)
            {
                mappings.Add((number, text!()));
            }
            else
            {
                _of[number] = LinkKeyHash.Of(kind, places.TryGetValue(kind, out var known) ? OfPlace(text!(), known) : hash);
            }
        }

        // A directory's mappings are keyed by the number of those above it, which was given first.
        var above = new Dictionary<int, ulong>();

        foreach (var (number, text) in mappings.OrderBy(mapping => mapping.Number))
        {
            var at = text.IndexOf('/', StringComparison.Ordinal);
            above[number] = at < 0 ? QualifiedName.HashOf(text) : LinkKeyHash.Under(above[int.Parse(text.AsSpan(0, at), CultureInfo.InvariantCulture)], QualifiedName.HashOf(text[(at + 1)..]));
            _of[number] = LinkKeyHash.Of(Read.Mappings, above[number]);
        }
    }

    /// <summary>The hash of the key of <paramref name="number"/>.</summary>
    public uint this[int number] => _of.TryGetValue(number, out var hash) ? hash
        : _following is null ? throw new KeyNotFoundException(string.Create(CultureInfo.InvariantCulture, $"no key is numbered {number}"))
        : _of[number] = Hashed(number);

    /// <summary>The hash of the key of <paramref name="number"/>, made of what it is.</summary>
    private uint Hashed(int number)
    {
        var (table, hash, text) = _following!.At(number);
        var kind = (Read)table;

        return LinkKeyHash.Of(kind, kind == Read.Mappings ? OfMappings(number) : _places.TryGetValue(kind, out var known) ? OfPlace(text!(), known) : hash);
    }

    /// <summary>The hash of a directory's mappings, those of each directory above it hashed first, once.</summary>
    private ulong OfMappings(int number)
    {
        var beneath = new Stack<(int Number, string Name)>();
        ulong hash;

        for (var at = number; !_mappings.TryGetValue(at, out hash);)
        {
            Work.Step();
            var text = _following!.At(at).Text!();
            var cut = text.IndexOf('/', StringComparison.Ordinal);

            if (cut < 0)
            {
                _mappings[at] = hash = QualifiedName.HashOf(text);
                break;
            }

            beneath.Push((at, text[(cut + 1)..]));
            at = int.Parse(text.AsSpan(0, cut), CultureInfo.InvariantCulture);
        }

        while (beneath.TryPop(out var below))
        {
            _mappings[below.Number] = hash = LinkKeyHash.Under(hash, QualifiedName.HashOf(below.Name));
        }

        return hash;
    }

    /// <summary>Tells the hash of what a lookup of the files' join reads by a key of it, a place's by the first of <paramref name="joins"/> that holds it.</summary>
    public static Func<CodeFileJoin.Lookup, string, uint> OfJoins(params CodeFileJoin[] joins)
    {
        var places = new Dictionary<CodeFileJoin.Lookup, Dictionary<int, ulong>>();

        return (lookup, key) => LinkKeyHash.Of(
            CodeGraphLinker.ReadOf(lookup),
            lookup is CodeFileJoin.Lookup.FileEnding or CodeFileJoin.Lookup.DirectoryEnding or CodeFileJoin.Lookup.EmbeddedBegins or CodeFileJoin.Lookup.EmbeddedEnds
                ? OfPlace(key, places.TryGetValue(lookup, out var known) ? known : places[lookup] = PlacesOf(lookup, joins))
                : QualifiedName.HashOf(key));
    }

    /// <summary>The hash of each place of <paramref name="lookup"/>'s tree in <paramref name="joins"/>, by its number: of the names that come to it.</summary>
    private static Dictionary<int, ulong> PlacesOf(CodeFileJoin.Lookup lookup, CodeFileJoin[] joins)
    {
        var hashes = new Dictionary<int, ulong> { [KeptPrefixes.Top] = 0 };

        // A place is numbered after the one above it.
        foreach (var (place, above, name) in joins.SelectMany(join => join.PlacesOf(lookup)).DistinctBy(place => place.Place).OrderBy(place => place.Place))
        {
            hashes[place] = LinkKeyHash.Under(hashes[above], QualifiedName.HashOf(name));
        }

        return hashes;
    }

    /// <summary>The hash of a key of a tree's place: its values (<see cref="KeptPrefixes.Values"/>), or whether one stands (<see cref="KeptPrefixes.Stands"/>). One of a place no join holds is every such place's.</summary>
    private static ulong OfPlace(string key, Dictionary<int, ulong> places)
    {
        var asked = key.IndexOf('?', StringComparison.Ordinal);
        var place = int.Parse(asked < 0 ? key : key.AsSpan(0, asked), CultureInfo.InvariantCulture);

        return !places.TryGetValue(place, out var hash) ? 1
            : asked < 0 ? LinkKeyHash.Under(2, hash)
            : LinkKeyHash.Under(LinkKeyHash.Under(3, hash), QualifiedName.HashOf(key[(asked + 1)..]));
    }
}

/// <summary>
/// What the findings and the passes of a link read, by the hashes of the keys: each file's own, and - of a read many are made
/// through (<see cref="CodeGraphLinker.KeptReads.Through"/>) - the part's, held once by the hash of all it reads, whoever reads it.
/// </summary>
internal sealed class LinkReads
{
    /// <summary>How many keys a part that reads through none holds at most to be written with each that reads it: fewer bytes than its hash and its own entries take.</summary>
    private const int Inline = 8;

    /// <summary>The keys, and the parts by their keys (<see cref="LinkKeyHash.Part"/>), each file's findings and passes read themselves, but what its joins do.</summary>
    public Dictionary<string, HashSet<uint>> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>Those each file's joins read themselves (<see cref="ILinkKept.Joining"/>).</summary>
    public Dictionary<string, HashSet<uint>> Joins { get; } = new(StringComparer.Ordinal);

    /// <summary>The keys, and the parts by their keys, each part reads itself, by its hash.</summary>
    public Dictionary<uint, HashSet<uint>> Parts { get; } = [];

    /// <summary>What <paramref name="linked"/>'s findings and passes read, its keys hashed by <paramref name="hashes"/>.</summary>
    public static LinkReads Of(CodeGraphLinked linked, LinkKeyHashes hashes) => Of(Read(linked), hashes);

    /// <summary>What each finding and each pass of <paramref name="linked"/> read, by the file it is kept as read by, and whether the pass is a join (<see cref="OutputOwner.IsOfJoins"/>): in an order of no meaning.</summary>
    internal static IEnumerable<(string Path, CodeGraphLinker.KeptReads Read, bool Joins)> Read(CodeGraphLinked linked)
    {
        var memory = linked.Memory!;

        foreach (var (slot, read) in memory.Findings)
        {
            yield return (slot.Path, read, false);
        }

        foreach (var (owner, read) in memory.Passes.Reads.Pairs)
        {
            if (FilesOf(owner, memory.Tables, memory.JoinReaders.GetValueOrDefault(owner.Of)).FirstOrDefault() is { } path)
            {
                yield return (path, read, OutputOwner.IsOfJoins(owner.Pass));
            }
        }
    }

    /// <summary>What <paramref name="all"/> read, its keys hashed by <paramref name="hashes"/>: the same, and in as many steps, whatever order they come in.</summary>
    internal static LinkReads Of(IEnumerable<(string Path, CodeGraphLinker.KeptReads Read, bool Joins)> all, LinkKeyHashes hashes)
    {
        var reads = new LinkReads();
        var parts = new Dictionary<CodeGraphLinker.KeptReads, uint?>(ReferenceEqualityComparer.Instance);

        foreach (var (path, read, joins) in all)
        {
            Take(joins ? reads.Joins : reads.Files, path, read);
        }

        return reads;

        void Take(Dictionary<string, HashSet<uint>> into, string path, CodeGraphLinker.KeptReads read)
            => Put(into.TryGetValue(path, out var held) ? held : into[path] = [], read);

        // What a read reads, each part it reads through named, or put in its place where it is as short.
        void Put(HashSet<uint> into, CodeGraphLinker.KeptReads read)
        {
            into.UnionWith(Work.Each(read.Keys).Select(key => hashes[key]));

            foreach (var through in read.Through)
            {
                if (PartOf(through) is { } part)
                {
                    into.Add(LinkKeyHash.Part(part));
                }
                else
                {
                    into.UnionWith(through.Keys.Select(key => hashes[key]));
                }
            }
        }

        // The hash of a part, of what it reads: each part beneath it hashed first, whatever their depth; none of one written in place.
        uint? PartOf(CodeGraphLinker.KeptReads part)
        {
            var pending = new Stack<CodeGraphLinker.KeptReads>([part]);

            while (pending.TryPeek(out var at))
            {
                if (parts.ContainsKey(at))
                {
                    pending.Pop();
                    continue;
                }

                var beneath = at.Through.Where(through => !parts.ContainsKey(through)).ToList();

                if (beneath.Count > 0)
                {
                    beneath.ForEach(pending.Push);
                    continue;
                }

                // Counted as it is hashed, with each part it reads through: how often it is looked at before that hangs on which reader comes first, which no order says.
                Work.Steps(1 + at.Through.Count);
                pending.Pop();

                if (at.Through.Count == 0 && at.Keys.Length <= Inline)
                {
                    parts[at] = null;
                    continue;
                }

                var held = new HashSet<uint>();
                Put(held, at);
                var hash = held.Order().Aggregate(0ul, (above, key) => LinkKeyHash.Under(above, key));

                // Of 31 bits, so it is a number the record's lists hold (GraphNumbers).
                var named = (uint)(hash >> 33);
                parts[at] = named;
                (reads.Parts.TryGetValue(named, out var known) ? known : reads.Parts[named] = []).UnionWith(held);
            }

            return parts[part];
        }
    }

    /// <summary>
    /// The files a pass of <paramref name="owner"/> is made for, in their paths' order: the file it is of, each that declares its node, or each that holds a part of its name - and for the keys' join of
    /// a node, those of the files that declare it whose part of the files' join gave a read of it, for without one of them that join is not made.
    /// </summary>
    /// <param name="owner">The owner of the pass.</param>
    /// <param name="tables">The link's tables.</param>
    /// <param name="readers">The files whose join gave a read of what it is of (<see cref="CodeGraphLinker.LinkMemory.JoinReaders"/>); null where none did.</param>
    public static IEnumerable<string> FilesOf(OutputOwner owner, CodeGraphLinker.LinkTables tables, IEnumerable<string>? readers)
        => owner.Pass == OutputOwner.References || OutputOwner.FilePasses.Contains(owner.Pass) ? [owner.Of]
            : owner.Pass == OutputOwner.Parts ? tables.Parted[QualifiedName.Of(owner.Of)].Select(part => part.File.Path).Distinct(StringComparer.Ordinal)
            : owner.Pass == OutputOwner.Documents && readers is not null ? readers
            : CodeGraphIds.PathOf(owner.Of) is { } path ? [path]
            : tables.Ids[QualifiedName.Of(owner.Of)].Select(part => part.File.Path).Distinct(StringComparer.Ordinal);
}

/// <summary>What a whole link keeps beside its answer for a change of its tree to be linked from (<see cref="ILinkKept"/>).</summary>
/// <param name="Holds">The keys each file holds a part of (<see cref="ILinkKept.Holding"/>).</param>
/// <param name="Reads">What the findings and the passes read.</param>
/// <param name="Given">How often what was given more often than once was (<see cref="KeptOutput.GivenOften"/>).</param>
internal sealed record LinkKeeping(IReadOnlyDictionary<string, HashSet<uint>> Holds, LinkReads Reads, IEnumerable<(string Of, IReadOnlyList<int> Times)> Given)
{
    /// <summary>What <paramref name="linked"/>, a link of a whole tree, keeps.</summary>
    public static LinkKeeping Of(CodeGraphLinked linked)
    {
        var memory = linked.Memory ?? throw new InvalidOperationException("what a link keeps is read of one the linker made");
        return Of([.. memory.Tree.Files.Values], memory.Keys, memory.Root, linked.Join!, LinkReads.Read(linked), memory.Output.GivenOften());
    }

    /// <summary>What a link of <paramref name="files"/>, a whole tree, keeps, <paramref name="reads"/> what its findings and passes read (<see cref="LinkReads.Read"/>) and <paramref name="given"/> how often what it gave more often than once was.</summary>
    internal static LinkKeeping Of(IReadOnlyList<CodeGraphFile> files, CodeGraphLinker.LinkKeys keys, CodeGraphTreeRoot root, CodeFileJoin join, IEnumerable<(string Path, CodeGraphLinker.KeptReads Read, bool Joins)> reads, IEnumerable<(string Of, IReadOnlyList<int> Times)> given)
    {
        var held = CodeGraphLinker.KeysHeld(files, keys, root);
        var hashes = new LinkKeyHashes(keys, join);

        return new(
            files.Select((file, at) => (file.Path, Keys: HoldsOf(file, held[at], hashes, join))).ToDictionary(file => file.Path, file => file.Keys, StringComparer.Ordinal),
            LinkReads.Of(reads, hashes),
            given);
    }

    /// <summary>
    /// The keys <paramref name="file"/> is held under: each of <paramref name="parts"/>, what the linker's lookups find of it; itself,
    /// its path and its name; each key a lookup of <paramref name="join"/>, its tree's, finds it by; each edge its compiler says; what it is bound to, that a choice of the files to bind again asks (<see cref="ExtractBoundTo"/>); and <see cref="LinkKeyHash.Always"/> where every link of a
    /// part reads it - a project, a file whose items name others.
    /// </summary>
    public static HashSet<uint> HoldsOf(CodeGraphFile file, IEnumerable<int> parts, LinkKeyHashes hashes, CodeFileJoin join)
    {
        var held = parts.Select(part => hashes[part]).ToHashSet();
        held.Add(LinkKeyHash.Of(Read.Path, file.Path));
        held.Add(LinkKeyHash.Of(Read.FileName, CodeGraphIds.FileName(file.Path)));
        held.UnionWith(FoundBy(file.Path, join));

        if (file.Extract is not { } extract)
        {
            held.Add(LinkKeyHash.Bound(ExtractBoundToKind.Untold));
            return held;
        }

        held.UnionWith(ExtractBoundTo.Of(extract).Select(said => LinkKeyHash.Bound(said.Kind, said.Text)));

        if (extract.Items is not null || extract.Project is not null)
        {
            held.Add(LinkKeyHash.Always);
        }

        foreach (var edge in Work.Each(extract.SaidEdges(file.Path)))
        {
            held.Add(LinkKeyHash.Said(edge.From, edge.To, edge.Kind));

            if (KeptOutput.Indexed(edge.Kind))
            {
                held.Add(LinkKeyHash.SaidOf(edge.From));
            }
        }

        return held;
    }

    /// <summary>The keys a lookup of <paramref name="join"/> finds the file at <paramref name="path"/> by: its places, their endings, the directories above them and the names it is embedded by.</summary>
    public static IEnumerable<uint> FoundBy(string path, CodeFileJoin join)
    {
        var alone = join.Alone(path);
        var hash = LinkKeyHashes.OfJoins(alone);
        return alone.Altered.Select(key => hash(key.Lookup, key.Key));
    }
}
