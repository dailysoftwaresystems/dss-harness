namespace DssHarness.Core.Codebase;

/// <content>
/// The link of a part of a tree, which <see cref="LinkPatcher"/> makes again what a whole link answers from: the references and
/// the passes of some files alone found, against tables that hold what those read.
/// </content>
public static partial class CodeGraphLinker
{
    /// <summary>
    /// What of a tree a link finds, where that is not all of it: a tree given with the extract taken out of each file nothing
    /// found reads is the whole tree after a change that alters no key those findings read, so each finds what it finds in the
    /// whole tree (<see cref="Relink"/>'s own rule). A link of it made from another (<see cref="LinkOfPart"/>) finds what came
    /// alone, and again what read a key a file come alters.
    /// </summary>
    /// <param name="Found">The files whose references and passes are found.</param>
    /// <param name="Bases">The files the bases of whose types alone are found: what a type of another file is built on.</param>
    /// <param name="Ids">The nodes whose own passes - a type's dispatches, a test's <c>tests</c> - are made.</param>
    /// <param name="Names">The qualified names whose parts are joined.</param>
    /// <param name="Keys">The numbers of its keys, which another link of the change numbers alike.</param>
    internal sealed record LinkedPart(IReadOnlySet<string> Found, IReadOnlySet<string> Bases, IReadOnlySet<string> Ids, IReadOnlySet<string> Names, LinkKeys Keys)
    {
        /// <summary>The files whose part of the files' join (<see cref="OutputOwner.Joins"/>) is made, and of those not among <see cref="Found"/> nothing else.</summary>
        public IReadOnlySet<string> Joined { get; init; } = new HashSet<string>();

        /// <summary>The files of <see cref="Found"/>, <see cref="Bases"/> and <see cref="Joined"/> come to one of them since the link it is made from.</summary>
        public IReadOnlyCollection<string> Again { get; init; } = [];

        /// <summary>The nodes of <see cref="Ids"/> come since the link it is made from.</summary>
        public IReadOnlyCollection<string> IdsCome { get; init; } = [];

        /// <summary>The names of <see cref="Names"/> come since the link it is made from.</summary>
        public IReadOnlyCollection<string> NamesCome { get; init; } = [];

        /// <summary>What each file read gives the tables, by the file as it is read: made once for every link of the change, in either tree.</summary>
        public Dictionary<CodeGraphFile, FileTables> Tables { get; init; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The numbers of the keys each file come to stand holds a part of, made so too.</summary>
        public Dictionary<CodeGraphFile, int[]> Held { get; init; } = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>
    /// What a link of a part has that the one it is made from had not - all of it, of one made from none: what is still to stand
    /// for it to be the whole tree's is told by this alone, so no link goes through what one before it did.
    /// </summary>
    internal sealed class LinkGrowth
    {
        /// <summary>The numbers of the keys its findings and passes read that were read by none before; one read by none in the end may be among them.</summary>
        public HashSet<int> Keys { get; } = [];

        /// <summary>The owners of the passes it made.</summary>
        public HashSet<OutputOwner> Passes { get; } = [];

        /// <summary>The files it read, or found, that the one before did not, as it read them.</summary>
        public List<CodeGraphFile> Files { get; } = [];

        /// <summary>The types whose bases it made again.</summary>
        public HashSet<QualifiedName> Types { get; } = [];

        /// <summary>The part each owner it gave another gave before, and the one it gives.</summary>
        public Dictionary<OutputOwner, (OwnedOutput? Was, OwnedOutput? Now)> Owners { get; } = [];

        /// <summary>The place of each edge put in, taken out or made otherwise sure, of one made from another (<see cref="OutputTouched.Edges"/>).</summary>
        public IReadOnlyCollection<(string From, string To, string Kind, int Line)> Edges { get; set; } = [];
    }

    /// <summary>
    /// Links <paramref name="part"/> of a tree: what it answers is what the files, nodes and names of it give alone. Made from
    /// <paramref name="previous"/>, the link of what of it stood before, by <paramref name="come"/> - each file come to stand, or
    /// come to stand with its extract - as a link of a tree is made again by a change of it (<see cref="RelinkChange"/>): what it
    /// does is of what came and of what read that, never of what the part held. From none where there is none before it, <paramref name="come"/> every file of it.
    /// </summary>
    internal static CodeGraphLinked LinkOfPart(CodeGraphLinked? previous, IReadOnlyList<CodeGraphFile> come, CodeGraphTreeRoot root, IReadOnlyList<string> keyNaming, LinkedPart part)
        => new Linking(previous?.Memory, come, [], keyNaming, root, part).Link();

    /// <summary>
    /// What each of <paramref name="files"/> holds of each key a finding may read, by the key's number in <paramref name="keys"/>:
    /// what a change is told by (<see cref="Relink"/>). None of a file that is none.
    /// </summary>
    internal static List<Dictionary<int, List<object>>> PartsHeld(IEnumerable<CodeGraphFile?> files, LinkKeys keys, CodeGraphTreeRoot root)
    {
        var nothing = new HashSet<string>();
        return new Linking(memory: null, [], [], [], root, new LinkedPart(nothing, nothing, nothing, nothing, keys)).PartsOfEach(files);
    }

    /// <summary>The part a file holds of the key of the ids of a qualified name (<see cref="Read.QualifiedIds"/>): that a type or scope of it every file sees has an id. Every file that says so of one holds an equal part.</summary>
    /// <param name="Qualified">The qualified name.</param>
    /// <param name="Id">The id.</param>
    internal sealed record GivenId(QualifiedName Qualified, QualifiedName Id);

    /// <summary>The ids the files a change touched give one qualified name (<see cref="GivenId"/>), as they were and as they are.</summary>
    /// <param name="qualified">The qualified name.</param>
    internal sealed class GivenIds(QualifiedName qualified)
    {
        /// <summary>The qualified name.</summary>
        public QualifiedName Qualified { get; } = qualified;

        /// <summary>The ids they gave it.</summary>
        public HashSet<QualifiedName> Was { get; } = [];

        /// <summary>The ids they give it.</summary>
        public HashSet<QualifiedName> Now { get; } = [];

        /// <summary>Those they gave and give no more, and those they give and did not: every other stands under the name as it did.</summary>
        public IEnumerable<QualifiedName> Ids => Work.Each(Was).Where(id => !Now.Contains(id)).Concat(Work.Each(Now).Where(id => !Was.Contains(id)));

        /// <summary>Puts what one file held and holds of <paramref name="key"/> with what the others did in <paramref name="names"/>: false, and nothing is put, where it is a key of another kind.</summary>
        public static bool Take(Dictionary<int, GivenIds> names, int key, IReadOnlyList<object> held, IReadOnlyList<object> holds)
        {
            if ((held.Count > 0 ? held : holds) is not [GivenId { Qualified: var qualified }, ..])
            {
                return false;
            }

            var ids = names.TryGetValue(key, out var known) ? known : names[key] = new GivenIds(qualified);
            ids.Was.UnionWith(Work.Each(held).Cast<GivenId>().Select(part => part.Id));
            ids.Now.UnionWith(Work.Each(holds).Cast<GivenId>().Select(part => part.Id));
            return true;
        }
    }

    /// <summary>What one file holds of the keys a finding may read (<see cref="PartsHeld"/>), by their hashes, with the places in its extract of the nodes that hold each.</summary>
    /// <param name="File">The file, as it was given.</param>
    /// <param name="Parts">What it holds of each key, as the link reads it.</param>
    /// <param name="Nodes">The nodes that hold one.</param>
    internal sealed record FileParts(CodeGraphFile File, IReadOnlyDictionary<uint, List<object>> Parts, IReadOnlyDictionary<uint, HashSet<int>> Nodes)
    {
        /// <summary>The references that name a base, in their order.</summary>
        public IReadOnlyList<ExtractReference> Bases { get; } = [.. File.Extract!.References.Where(reference => IsBase(reference.Kind))];
    }

    /// <summary>Tells what files of a tree hold of the keys a finding may read, each key numbered and hashed once for them all.</summary>
    internal sealed class PartsReader
    {
        private readonly LinkKeyHashes _hashes;
        private readonly Linking _linking;
        private readonly Func<LinkTree?> _tree;

        /// <summary>A reader of the files of a tree at <paramref name="root"/>, each as a link of <paramref name="tree"/> reads it: in the scope a directory above it names there. As it is given while there is none.</summary>
        public PartsReader(CodeGraphTreeRoot root, Func<LinkTree?>? tree = null)
        {
            _tree = tree ?? (() => null);
            var (nothing, keys) = (new HashSet<string>(), new LinkKeys(told: true));
            _hashes = LinkKeyHashes.Following(keys);
            _linking = new Linking(memory: null, [], [], [], root, new LinkedPart(nothing, nothing, nothing, nothing, keys));
        }

        /// <summary>What <paramref name="file"/> holds of each such key; where <paramref name="asked"/> is given, of each of its nodes what it holds of those keys at least.</summary>
        public FileParts Of(CodeGraphFile file, IReadOnlySet<uint>? asked = null)
        {
            var nodes = new Dictionary<int, List<int>>();
            var parts = _linking.PartsByNodeOf(_tree() is { } tree ? Linking.ReadIn(file, tree) : file, nodes, asked);

            return new FileParts(file, By(parts, held => held, static (all, more) => all.AddRange(more)), By(nodes, held => held.ToHashSet(), static (all, more) => all.UnionWith(more)));
        }

        /// <summary>What is by the keys' numbers by their hashes: two keys of one hash are read as one.</summary>
        private Dictionary<uint, TTo> By<TFrom, TTo>(Dictionary<int, TFrom> by, Func<TFrom, TTo> made, Action<TTo, TTo> join)
        {
            var hashed = new Dictionary<uint, TTo>(by.Count);

            foreach (var (key, value) in Work.Each(by))
            {
                if (hashed.TryGetValue(_hashes[key], out var known))
                {
                    join(known, made(value));
                }
                else
                {
                    hashed[_hashes[key]] = made(value);
                }
            }

            return hashed;
        }
    }

    /// <summary>
    /// <paramref name="held"/>'s file with the nodes alone at <paramref name="nodes"/>, which hold each key of <paramref name="asked"/> a node of it does, and of its references none but their bases: to every finding that
    /// reads no other key of it, the same file (<see cref="Relink"/>'s own rule). The file whole where what is left holds one of those keys otherwise.
    /// </summary>
    internal static CodeGraphFile Cut(FileParts held, IReadOnlySet<uint> asked, HashSet<int> nodes, PartsReader reader)
    {
        var extract = held.File.Extract!;

        if (nodes.Count == extract.Nodes.Count)
        {
            return held.File;
        }

        List<ExtractNode> kept = [.. nodes.Order().Select(at => extract.Nodes[at])];
        var ids = kept.Select(node => node.Id).ToHashSet();
        var cut = held.File with
        {
            Extract = extract with { Nodes = kept, References = [.. held.Bases.Where(reference => ids.Contains(reference.From))], Literals = [] },
        };
        var left = reader.Of(cut, asked).Parts;

        return asked.All(key => left.GetValueOrDefault(key) is { } parts && parts.SequenceEqual(held.Parts[key])) ? cut : held.File;
    }

    /// <summary>Whether the last rounds of <paramref name="one"/> and <paramref name="other"/>, two links, hold the bases of <paramref name="type"/> otherwise.</summary>
    internal static bool BasesMoved(CodeGraphLinked one, CodeGraphLinked other, QualifiedName type)
        => !string.Equals(Linking.RanksText(one.Memory!.Rounds[^1].Bases.GetValueOrDefault(type)), Linking.RanksText(other.Memory!.Rounds[^1].Bases.GetValueOrDefault(type)), StringComparison.Ordinal);

    /// <summary>The language and the directory a file names the scope of (<see cref="ExtractImport.Namespace"/>), with the scope: what every file of that language under it is read in; none where it names none.</summary>
    internal static (string Directory, string Language, string Scope)? ScopeNamedBy(CodeGraphFile? file)
        => file is not null && Linking.Naming(file) is { } named ? (CodeGraphIds.DirectoryOf(file.Path), named.Language, named.Scope) : null;

    private sealed partial class Linking
    {
        /// <summary>What of the tree it finds; none where it finds all of it.</summary>
        private readonly LinkedPart? _part;

        /// <summary>The files a link of a part made from another finds that stood in that one as they stand, found by it not at all or for their bases alone, in their paths' order.</summary>
        private readonly List<CodeGraphFile> _again;

        /// <summary>What a link of a part has that the one it is made from had not; none of a link of a whole tree.</summary>
        private readonly LinkGrowth? _grown;

        /// <summary>
        /// The files whose references this link finds of itself, in their paths' order - every file of a whole link, those of
        /// its part, those a change touched of one made again - and, where <paramref name="bases"/>, those whose bases alone
        /// a link of a part finds.
        /// </summary>
        private IEnumerable<CodeGraphFile> ToFind(bool bases)
            => _previous is not null ? _touched.Select(touched => touched.Now).OfType<CodeGraphFile>().Concat(_again).Where(file => bases ? IsBased(file.Path) : IsFound(file.Path))
                : _part is null ? _files
                : (bases ? _part.Found.Union(_part.Bases) : _part.Found).Order(StringComparer.Ordinal).Select(path => _byPath.GetValueOrDefault(path)).OfType<CodeGraphFile>();

        /// <summary>Whether the passes of the node <paramref name="id"/> are made: every node's of a whole link, those of its part.</summary>
        private bool IsOfPart(string id) => _part is null || _part.Ids.Contains(id);

        /// <summary>Whether the references and the passes of the file at <paramref name="path"/> are found: every file's of a whole link, those of its part.</summary>
        private bool IsFound(string path) => _part is null || _part.Found.Contains(path);

        /// <summary>Whether of the file at <paramref name="path"/> its part of the files' join is made, and neither its references nor another pass.</summary>
        private bool IsJoinedAlone(string path) => _part is { } part && part.Joined.Contains(path) && !part.Found.Contains(path);

        /// <summary>Whether the bases of the types of the file at <paramref name="path"/> are found.</summary>
        private bool IsBased(string path) => IsFound(path) || _part!.Bases.Contains(path);

        /// <summary>Whether the parts of the qualified name <paramref name="name"/> are joined: every name's of a whole link, those of its part.</summary>
        private bool IsNamed(string name) => _part is null || _part.Names.Contains(name);

        /// <summary>The keys <paramref name="file"/>, a file of the part, holds a part of (<see cref="LinkedPart.Held"/>).</summary>
        private int[] HeldKeys(CodeGraphFile file) => _part!.Held.TryGetValue(file, out var held) ? held : _part.Held[file] = [.. Parts(file).Keys];

        /// <summary>What each of <paramref name="files"/> holds of each key a finding may read (<see cref="Parts(CodeGraphFile?, Dictionary{int, List{int}}?, IReadOnlySet{uint}?)"/>).</summary>
        public List<Dictionary<int, List<object>>> PartsOfEach(IEnumerable<CodeGraphFile?> files) => [.. files.Select(file => Parts(file))];

        /// <summary>What <paramref name="file"/> holds of each such key, and the places in its extract of the nodes that hold each, put in <paramref name="nodesOf"/>: of its nodes, what those of <paramref name="asked"/> are at least, where given.</summary>
        public Dictionary<int, List<object>> PartsByNodeOf(CodeGraphFile file, Dictionary<int, List<int>> nodesOf, IReadOnlySet<uint>? asked) => Parts(file, nodesOf, asked);

        /// <summary>A type's ranks of bases written out (<see cref="Ranks"/>).</summary>
        public static string RanksText(List<string[]>? ranks) => Ranks(ranks);

        /// <summary><paramref name="file"/> as a link of <paramref name="tree"/> reads it, its nodes each at its place (<see cref="InFolderScope"/>).</summary>
        public static CodeGraphFile ReadIn(CodeGraphFile file, LinkTree tree) => InFolderScope(file, tree.Folder, was: null).Read;

        /// <summary>The scope <paramref name="file"/> names for its language's files under its directory (<see cref="NamedBy"/>).</summary>
        public static (string Language, string Scope)? Naming(CodeGraphFile file) => NamedBy(file);
    }
}
