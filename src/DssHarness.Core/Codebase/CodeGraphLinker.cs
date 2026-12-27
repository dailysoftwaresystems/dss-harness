using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The one linker: turns the references every extract keeps, by name, into directed edges, for every language alike. It
/// knows no language - what differs between them is what their extracts say their scopes and imports are, never a rule
/// of this.
/// </summary>
/// <remarks>
/// <para>
/// A reference with a qualifier is looked for where the qualifier says alone - a type and its bases, a scope, an
/// import's prefix, a value's type. One without is looked for in the scopes it is written in, from the inside out, then
/// as a scope import's prefix (an alias) for what that import stands for, then in what its file imports, in order, each
/// import's filter applied - a file imported making visible what it declares, what it declares exported by another
/// name by that name, and what it exports, an export's filter applied in turn - then in the repository by name and arity - a
/// call to what takes arguments alone and a use to a value alone where the file keeps its names' kinds apart
/// (<see cref="FileExtract.KindsApart"/>). A type qualifier is a type or a scope found as such a name is: where the file writes
/// its names whole (<see cref="FileExtract.WrittenWhole"/>), the one of that whole qualified name alone; else in those scopes,
/// by its whole qualified name, as an alias it is or begins with, in the imports, in
/// the repository; else every type or scope its name ends. A named qualifier is that too, unless a value the scopes hold
/// is nearer - a member, and the call goes through the type that member is declared with, a chain of names through each
/// one's type in turn. A value of a type the code does not say is looked for through the member it is, else by the
/// call's name in the repository alone; a chain that comes to a type the repository does not declare holds nothing it
/// declares. A call a type does not hold is a member that extends that type or a base of it, which the call's file
/// reaches - <c>unique</c>, since no declaration of the type says so. The first place that holds the name decides: one
/// declaration is an edge <c>exact</c> where the code itself said where to look (a qualifier, an enclosing scope) and
/// <c>unique</c> where it did not; two or more are an edge to each, of <c>candidates</c>, however many they are - every
/// declaration it may be, none dropped; none is counted external, a callee the repository does not declare.
/// </para>
/// <para>
/// A node that stands for a suffix written onto others' names (<see cref="ExtractNode.SuffixOf"/>) is found where a name
/// it writes is looked for, by the end of the name its suffix is: the rest is a name a node it is written onto stands for
/// in turn, each node at each place of the name walked once however many reach it.
/// </para>
/// <para>
/// What a closed scope declares is seen from its file alone, as is a type or a scope whose own scope is closed; a
/// declaration kept to a scope (<see cref="ExtractNode.SeenIn"/>) is seen from the declarations written in that scope or
/// inside it alone; and what a member's body declares - a closed scope under the member's qualified name - from that body
/// and the scopes inside it alone, whatever its extract keeps it to, and by no name the repository's step looks up. A file
/// that shares another's imports (<see cref="ExtractImport.Shares"/>) imports what that one does, after its own. A name an import's prefix is stands for that import wherever a value or a type is written with
/// it. A type is looked in before its bases, and its bases nearest first: a mixin before what it is applied over, the last
/// one first, the first base that holds the name deciding. A type's bases are found a round at a time - the first with no
/// base known, each next through the bases the round before found - until a round finds what the one before did, or
/// comes back to bases a round before found, a cycle no round leaves: a base named through any number of bases of bases
/// is found, and what a base is never hangs on the order the files come in.
/// </para>
/// <para>
/// A chain of names written as links (<see cref="ExtractQualifier.Link"/>) is read a link at a time, each link's chain
/// answered once for each declaration that reads through it (<see cref="Memo{TKey, TAnswer}"/>) and each link stepped once
/// for each declaration, chain before it and name - so a chain of any length costs a step a link, every reference made on
/// it reads the links before it once, and a chain several statements write alike is stepped once. What a link read is kept
/// once (<see cref="KeptReads"/>), the reads of the link before it read through whole, so a chain of n links keeps n links'
/// reads however many of its references read it. A chain whose head names a type - a qualifier's, or the declared type of a
/// variable - is looked for as the whole name its links write, that name carried as the one before it and the link's own,
/// never written out: it is found through the declarations' qualified names split at their dots, and past an import's prefix
/// it begins with - however many names the prefix writes - a name at a time from what the import makes visible, so a chain of
/// n links costs a step a link however long the name it writes grows. A chain is bound where its head is: the imports its
/// head's qualifier is reached by are the chain's, for the sign a reference of it gives. A link to a call is what the call
/// returns: where the code the chain is written in binds a value's members as C# does (<see cref="FileExtract.InstancesByValueAt"/>) and the call is a
/// member of a type none of the repository's files declares - one a first name no value is names where nothing of the
/// repository's is named so, one a first link's type is, what such a member or call gave - and no member declared to extend
/// a type is named so, a value of a type of none of its files (<see cref="Linking.ChainedKind.Outside"/>), which reaches
/// nothing the repository declares but such a member; else nothing is known of it.
/// </para>
/// <para>
/// What a file exposes through the files it exports, an export's filter applied in turn, is walked once for each file and
/// name it is asked for, each file once however many exports reach it, and kept for every reference that asks it again.
/// </para>
/// <para>
/// <c>dispatches</c>, <c>declares</c>, <c>tests</c> and <c>partOf</c> are derived after, from the <c>implements</c> edges and
/// the marks every extract may set, and so are the files' join, the <c>reads</c> of the files code names and the
/// <c>includes</c> of those a project takes in (<see cref="CodeFileJoin"/>), and after it the keys' join - the <c>uses</c> a
/// document's key gains from the member of the type its reader binds it to, and the doubt at a reader that binds none. The extracts keep names and not targets, so linking again after
/// a file changed binds a name it added to callers in files that did not change: each reference keeps what its finding
/// read - the names it looked up, the scopes it climbed, the types whose bases it went through, the imports and paths it
/// followed - and linking again (<see cref="Relink"/>) finds again only the references of the files that changed and
/// those that read something a change altered, every other one keeping what it found.
/// </para>
/// </remarks>
public static partial class CodeGraphLinker
{
    /// <summary>
    /// This linker's revision: raised whenever what it answers for the same extracts changes. Every graph's lookups name the
    /// revision that made it (<see cref="GraphLookupsMade.Linker"/>), so a graph linked by another one is linked again
    /// though no file changed, and no file is read again.
    /// </summary>
    public const int Revision = 26;

    /// <summary>
    /// Links <paramref name="files"/>, one tree's every file, into its symbols and edges. The keys of a document a reader binds
    /// to a type are joined to the members of that type they name under <paramref name="keyNaming"/> - the naming policies
    /// the repository declares - or under the default of <see cref="CodebaseGraphShape.DefaultKeyNaming"/> where none is given.
    /// </summary>
    /// <param name="files">Every file the graph keeps, each once: those whose declarations are kept with their extracts.</param>
    /// <param name="root">Where the tree stands on the machine: what the machine's absolute path is read from, whatever names a file by one - an import (<see cref="CodeImportForms.Machine"/>), a project reference, a place of a project's path mappings. Every link is of a tree that stands somewhere, so it is never left out: none of them ever names nothing for want of it.</param>
    /// <param name="keyNaming">The naming policies a bound document's key is joined to a member's name by; null for the default.</param>
    /// <exception cref="ArgumentException">Two of <paramref name="files"/> have one path.</exception>
    public static CodeGraphLinked Link(IReadOnlyList<CodeGraphFile> files, CodeGraphTreeRoot root, IReadOnlyList<string>? keyNaming = null)
        => Whole(files, root, keyNaming, indexed: true);

    /// <summary>
    /// The link of <paramref name="files"/>, what its findings and passes read indexed backwards where <paramref name="indexed"/>: not for a
    /// sync that writes it as lookups, from which the next link is made. One made from this one all the same has the index made then
    /// (<see cref="LinkMemory.Reads"/>).
    /// </summary>
    internal static CodeGraphLinked Whole(IReadOnlyList<CodeGraphFile> files, CodeGraphTreeRoot root, IReadOnlyList<string>? keyNaming, bool indexed)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(root);
        return new Linking(memory: null, files, [], CodebaseGraphShape.NamingOf(keyNaming), root, indexed: indexed).Link();
    }

    /// <summary>
    /// What <see cref="Link"/> answers of <paramref name="files"/>, with what is kept for a change of them to be linked from (<see cref="LinkKeeping"/>), as it
    /// is written: made by the same passes, but none of what a link made from it in this process would ask is held - what a reference found is let go of as
    /// its file is done, and each edge is a record (<see cref="EdgeRecord"/>).
    /// </summary>
    internal static LinkWritten Written(IReadOnlyList<CodeGraphFile> files, CodeGraphTreeRoot root, IReadOnlyList<string>? keyNaming)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(root);
        return new Linking(memory: null, files, [], CodebaseGraphShape.NamingOf(keyNaming), root, indexed: false, written: true).Write();
    }

    /// <summary>
    /// Links <paramref name="files"/> again from what linking gave <paramref name="previous"/>: a file given as the very
    /// object that link was given is unchanged, and only the references a change could have changed are found again -
    /// those of the files that changed, and those whose finding read something a change altered. What it gives is what
    /// <see cref="Link"/> gives for the same files; <see cref="CodeGraphLinked.References"/> counts what it found again.
    /// The files' join and the keys' join are kept with the rest and changed by what the change reaches
    /// (<see cref="LinkMemory.Join"/>); under naming policies other than those the link it is made from was made under,
    /// nothing of that link is kept but the tree it read, and the link is made whole (<see cref="LinkMemory.KeyNaming"/>).
    /// </summary>
    /// <param name="previous">What an earlier link of the tree gave.</param>
    /// <param name="files">Every file the graph keeps now, each once.</param>
    /// <param name="root">Where the tree stands on the machine (<see cref="Link"/>): where it stands elsewhere than the tree that link read, what reads where it stands - an import, a project reference or a place of a project's path mappings by the machine's absolute path - is found again, and only that.</param>
    /// <param name="keyNaming">The naming policies a bound document's key is joined to a member's name by; null for the default.</param>
    /// <exception cref="ArgumentException">Two of <paramref name="files"/> have one path.</exception>
    public static CodeGraphLinked Relink(CodeGraphLinked previous, IReadOnlyList<CodeGraphFile> files, CodeGraphTreeRoot root, IReadOnlyList<string>? keyNaming = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(files);

        // No root is refused by the link it makes, whole or by the change.
        if (previous.Memory is not { } memory)
        {
            return Link(files, root, keyNaming);
        }

        // The change, told apart from what the link it is made from was given: each file not the very object given at its
        // path then, and each path given then and not now.
        var held = new HashSet<string>(StringComparer.Ordinal);
        var changed = new List<CodeGraphFile>();

        foreach (var file in files)
        {
            if (!held.Add(file.Path))
            {
                throw new ArgumentException($"two files of the tree have the path '{file.Path}'", nameof(files));
            }

            if (!ReferenceEquals(memory.Tree.Files.GetValueOrDefault(file.Path), file))
            {
                changed.Add(file);
            }
        }

        return RelinkChange(previous, changed, [.. memory.Tree.Files.Keys.Where(path => !held.Contains(path))], root, keyNaming);
    }

    /// <summary>
    /// Links again from what linking gave <paramref name="previous"/> the tree it linked with a change made: each file of
    /// <paramref name="changed"/> come or changed, each path of <paramref name="gone"/> taken out - a file given as the very
    /// object that link was given at its path is no change. What it gives is what <see cref="Link"/> gives for the tree as it
    /// then stands, as <see cref="Relink"/> gives it;
    /// the tree's paths and directories are changed by the paths the change gives alone
    /// (<see cref="CodeGraphLinked.Placed"/>). Under naming policies other than those the link it is made from was made
    /// under, nothing of that link is kept but the tree it read, and the link is made whole (<see cref="LinkMemory.KeyNaming"/>).
    /// </summary>
    /// <param name="previous">What an earlier link of the tree gave, with what it keeps for one made again from it.</param>
    /// <param name="changed">Each file come or changed since, each once.</param>
    /// <param name="gone">Each path of a file that link held and the tree holds no more.</param>
    /// <param name="root">Where the tree stands on the machine (<see cref="Link"/>): where it stands elsewhere than the tree that link read, what reads where it stands - an import, a project reference or a place of a project's path mappings by the machine's absolute path - is found again, and only that.</param>
    /// <param name="keyNaming">The naming policies a bound document's key is joined to a member's name by; null for the default.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="previous"/> keeps nothing for a link made again from it (one read back from the store); two of
    /// <paramref name="changed"/> have one path; a path of <paramref name="gone"/> is one of them too, or one that link did not
    /// hold.
    /// </exception>
    public static CodeGraphLinked RelinkChange(CodeGraphLinked previous, IReadOnlyCollection<CodeGraphFile> changed, IReadOnlyCollection<string> gone, CodeGraphTreeRoot root, IReadOnlyList<string>? keyNaming = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(gone);
        ArgumentNullException.ThrowIfNull(root);

        if (previous.Memory is not { } memory)
        {
            throw new ArgumentException("the link keeps nothing for one made again from it; link the whole tree", nameof(previous));
        }

        return new Linking(memory, changed, gone, CodebaseGraphShape.NamingOf(keyNaming), root).Link();
    }

    /// <summary>
    /// The declarations of <paramref name="nodes"/> that are tests by their type (<see cref="ExtractNode.TestByType"/>), by id, as
    /// <paramref name="edges"/> - a link's - say: each type so marked that is built on a type tests are built on
    /// (<see cref="ExtractNode.TestBase"/>) - along the <c>inherits</c> and <c>mixesIn</c> edges, however many levels up and
    /// through whatever types stand between, a type no file marks among them - and each member so marked that such a type holds.
    /// Walked from the types tests are built on out along the edges, each type once, so a chain of bases of any length, a cycle
    /// among them, is walked once. The one owner of which those are: the link's <c>tests</c> edges are made from them, and a view
    /// counts a file that declares one as test code (<see cref="CodebaseGraphQueries"/>) - never one only marked so, which a
    /// runner may not collect.
    /// </summary>
    /// <param name="nodes">Every declaration the link holds, each as its extract says it.</param>
    /// <param name="edges">The link's edges: its <c>inherits</c> and <c>mixesIn</c> among them.</param>
    internal static List<string> TestsByType(IEnumerable<ExtractNode> nodes, IEnumerable<CodeEdge> edges)
    {
        var all = nodes.ToList();
        var built = edges.Where(edge => IsBuilt(edge.Kind)).ToLookup(edge => edge.To, edge => edge.From, StringComparer.Ordinal);

        // Every type built on one tests are built on is reached, so a type between them that no file marks - a base of a test
        // file's class built on another module's TestCase subclass, declared where no runner looks - passes the walk on.
        var reached = KeptReach.Whole(all.Where(IsTestBase).Select(node => node.Id.Whole()), id => built[id]);
        var tested = all.GroupBy(node => node.Id.Whole(), StringComparer.Ordinal)
            .Where(parts => TestedByType([.. parts], reached.Contains(parts.Key)))
            .Select(parts => parts.Key)
            .ToHashSet(StringComparer.Ordinal);

        return [.. tested, .. all.Where(node => MemberTestedByType(node, tested.Contains)).Select(node => node.Id.Whole())];
    }

    /// <summary>Whether an edge of <paramref name="kind"/> builds a type on another: what the walk of the tests built on a type goes down.</summary>
    internal static bool IsBuilt(string kind) => kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.MixesIn;

    /// <summary>Whether <paramref name="node"/> is a type tests are built on (<see cref="ExtractNode.TestBase"/>): where the walk of the types built on one starts.</summary>
    internal static bool IsTestBase(ExtractNode node) => node is { TestBase: true, Kind: CodeNodeKinds.Type };

    /// <summary>
    /// Whether the declaration of the parts <paramref name="parts"/> is a test by its type: a type one of them marks so
    /// (<see cref="ExtractNode.TestByType"/>), none of them one its file knows tests are built on, that the walk from those
    /// <paramref name="reached"/> - built on such a type, however many levels up, or one itself, where its resolver finds one no
    /// file of the graph declares among its bases (<see cref="ExtractNode.TestBase"/> beside the mark).
    /// </summary>
    internal static bool TestedByType(IReadOnlyList<ExtractNode> parts, bool reached)
        => reached && parts.Any(node => node is { TestByType: true, Kind: CodeNodeKinds.Type }) && !parts.Any(node => IsTestBase(node) && !node.TestByType);

    /// <summary>Whether <paramref name="node"/> is a member that is a test by its type: so marked, and held by a type <paramref name="tested"/> says is one (<see cref="TestedByType"/>).</summary>
    internal static bool MemberTestedByType(ExtractNode node, Func<string, bool> tested)
        => node is { TestByType: true, Kind: CodeNodeKinds.Member, Parent: { } holder } && tested(holder.Whole());

    /// <summary>Whether <paramref name="node"/> is a macro (<see cref="ExtractNode.SubKind"/>).</summary>
    internal static bool IsMacro(ExtractNode node) => node.SubKind == "macro";

    /// <summary>Whether <paramref name="node"/> is a macro whose text writes a framework's test: where the walk of the macros that write one starts.</summary>
    internal static bool IsTestMacro(ExtractNode node) => node is { Test: true, SubKind: "macro" };

    /// <summary>
    /// Whether the walk of the macros that write a test goes through the node <paramref name="id"/>: a macro, as
    /// <paramref name="macro"/> says, or a set of candidates a call names (<see cref="CodeCandidateSet"/>), which stands between
    /// the call and each macro it may be, gone through as a macro would be and never one.
    /// </summary>
    internal static bool InMacroWalk(string id, Func<string, bool> macro) => CodeCandidateSet.IsId(id) || macro(id);

    /// <summary>Whether <paramref name="call"/> makes a test by its macro of the node it leaves: a call, of a node so <paramref name="marked"/> (<see cref="ExtractNode.TestByMacro"/>), of a macro <paramref name="writesTest"/> says writes one.</summary>
    internal static bool TestByMacroCall(bool marked, CodeEdge call, Func<string, bool> writesTest)
        => marked && call.Kind == CodeEdgeKinds.Calls && writesTest(call.To);

    /// <summary>Whether <paramref name="node"/> may be a test: marked one by its file, or by its type or its macro, which the link's walks decide.</summary>
    private static bool MayBeTest(ExtractNode node) => node.Test || node.TestByType || node.TestByMacro;

    /// <summary>
    /// The declarations of <paramref name="nodes"/> that are tests by the macro they are written by
    /// (<see cref="ExtractNode.TestByMacro"/>), by id, as <paramref name="edges"/> - a link's - say: each so marked that calls a
    /// macro its own file marks a test - one whose text writes a framework's test - or a macro whose text calls one of those,
    /// any number of macros up, wherever another file defines it, and the link found it through what the file includes; with
    /// those macros, and each of them their text calls in turn, whose tests are their uses. The one owner of which
    /// those are: the link's <c>tests</c> edges are made from them, and a view lists each as a test, each other so marked as
    /// the code it is, and each of those macros as none (<see cref="CodebaseGraphQueries"/>).
    /// </summary>
    /// <param name="nodes">Every declaration the link holds, each as its extract says it.</param>
    /// <param name="edges">The link's edges: its <c>calls</c> among them.</param>
    internal static (HashSet<string> Tests, HashSet<string> Macros) TestsByMacro(IEnumerable<ExtractNode> nodes, IEnumerable<CodeEdge> edges)
    {
        var all = nodes.ToList();
        var marked = all.Where(node => node.TestByMacro).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
        var tests = new HashSet<string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);

        if (marked.Count == 0)
        {
            return (tests, used);
        }

        // A macro whose text writes a framework's test, and each whose text calls one of those, any number of macros up -
        // through what each file includes, wherever each is defined - and each set of candidates between (InMacroWalk).
        var defined = all.Where(IsMacro).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
        var calls = edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).ToList();
        var between = calls.Where(edge => InMacroWalk(edge.From, defined.Contains) && InMacroWalk(edge.To, defined.Contains)).ToList();
        var callers = between.ToLookup(edge => edge.To, edge => edge.From, StringComparer.Ordinal);
        var macros = KeptReach.Whole(all.Where(IsTestMacro).Select(node => node.Id.Whole()), id => callers[id]);

        foreach (var edge in calls.Where(edge => TestByMacroCall(marked.Contains(edge.From), edge, macros.Contains)))
        {
            tests.Add(edge.From);
            used.Add(edge.To);
        }

        // A macro a used one's text calls, of those, is what its uses are made of too.
        var called = between.ToLookup(edge => edge.From, edge => edge.To, StringComparer.Ordinal);
        used.UnionWith(Walk.Visit([.. used], id => id, id => called[id].Where(macros.Contains), comparer: StringComparer.Ordinal));
        used.RemoveWhere(CodeCandidateSet.IsId);

        return (tests, used);
    }

    /// <summary>One declaration of one file, placed.</summary>
    /// <param name="Node">What its extract says of it.</param>
    /// <param name="File">The file that declares it.</param>
    /// <param name="ScopeKey">The scope it is declared in, by key.</param>
    /// <param name="FileOnly">Whether it is its file's alone: declared in a closed scope, or a type or scope whose own scope is closed.</param>
    /// <param name="SeenKey">The scope whose declarations alone see it, by key; <see langword="null"/> where it is kept to none.</param>
    /// <param name="Linked">Its id as the link writes it: the one text every edge from or to it names (<see cref="LinkedId"/>).</param>
    internal sealed record Declaration(ExtractNode Node, CodeGraphFile File, ScopeKey? ScopeKey, bool FileOnly, ScopeKey? SeenKey, LinkedId Linked)
    {
        public QualifiedName Id => Node.Id;

        /// <summary>Its place among its file's declarations, in its nodes' order, from 0 (<see cref="FileTables.Declarations"/>).</summary>
        public int At { get; init; }

        /// <summary>Its id's text: the very string each edge from or to it names.</summary>
        public string Text => Linked.Text;
    }

    /// <summary>
    /// A node's id as the links write it: its text, one string for the id however many edges name it - the one the link that
    /// first wrote it made, which every link made from that one since names it by. It holds nothing else, so a link made
    /// again shares it with the links before it, and what it keeps of their declarations and findings names it alike.
    /// </summary>
    /// <param name="text">The id's text.</param>
    internal sealed class LinkedId(string text)
    {
        /// <summary>The id's text: the very string each edge from or to the node names.</summary>
        public string Text { get; } = text;
    }


    /// <summary>
    /// A set of candidates as it is being made: its kind and its members' ids, in ordinal order - what tells it apart from
    /// every other, whatever link made its members' declarations.
    /// </summary>
    private sealed class MembersKey(string kind, string[] members) : IEquatable<MembersKey>
    {
        private readonly int _hash = Hashed(kind, members);

        public string Kind { get; } = kind;

        public string[] Members { get; } = members;

        public bool Equals(MembersKey? other)
            => other is not null && _hash == other._hash && string.Equals(Kind, other.Kind, StringComparison.Ordinal) && Members.AsSpan().SequenceEqual(other.Members);

        public override bool Equals(object? obj) => Equals(obj as MembersKey);

        public override int GetHashCode() => _hash;

        private static int Hashed(string kind, string[] members)
        {
            var hash = new HashCode();
            hash.Add(kind, StringComparer.Ordinal);

            foreach (var member in members)
            {
                hash.Add(member, StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }
    }

    /// <summary>
    /// A scope as the linker holds it and a finding reads it: its qualified name, and the path of the file whose own it is
    /// where that file declares it closed - every file's where it is open. The name is the very name its extract holds -
    /// the one before its own part and that part - never a copy or a writing-out of it, so a scope nested any depth costs
    /// its tables a reference and the part the name adds, not its whole name again.
    /// </summary>
    /// <param name="Closed">The path of the file it is the closed scope of; <see langword="null"/> where it is open.</param>
    /// <param name="Name">Its qualified name.</param>
    internal readonly record struct ScopeKey(string? Closed, QualifiedName Name)
    {
        /// <summary>The scope as a part a file holds of a key is written (<see cref="Linking"/>'s parts): its file and name, apart.</summary>
        public override string ToString() => Closed is { } path ? $"closed\u0000{path}\u0000{Name.Whole()}" : $"open\u0000{Name.Whole()}";
    }

    /// <summary>
    /// The path from the tree's root of <paramref name="given"/>, a path of code the file at <paramref name="path"/> gives from its own
    /// directory, as the link tries one (the files the reading of JavaScript tries for a path): with a <c>/</c> at its end where it names a
    /// directory alone; <see langword="null"/> where it climbs out of the tree.
    /// </summary>
    private static string? CodePath(string path, string given)
        => CodeGraphIds.Beside(path, given) is not { } named ? null
            : given is "." or ".." || given.EndsWith('/') || given.EndsWith("/..", StringComparison.Ordinal) ? $"{named}/" : named;

    /// <summary>
    /// The files each of <paramref name="files"/> - what the manifest at <paramref name="manifest"/> says its directory is loaded as
    /// by <paramref name="lookup"/> (<see cref="FileExtract.DirectoryFiles"/>), each from that directory - is tried as, from the
    /// tree's root, in the order they are tried: to code (<see cref="CodeDirectoryLookups.Code"/>) as the importing file's language
    /// tries a path, TypeScript's where <paramref name="typescript"/>; to any other lookup, the file alone. None of one that climbs
    /// out of the tree. The one rule of it, for a path that names the directory and for a place that is the directory alike.
    /// </summary>
    private static IEnumerable<IEnumerable<string>> DirectoryTried(string manifest, IReadOnlyList<string> files, string lookup, bool typescript)
        => files.Select(IEnumerable<string> (given) => (lookup == CodeDirectoryLookups.Code ? CodePath(manifest, given) : CodeGraphIds.Beside(manifest, given)) is not { } path ? []
            : lookup == CodeDirectoryLookups.Code ? NodeLookup.NodePaths.FilesOf(path, typescript) : [path]);

    /// <summary>One address root an extract declares, placed.</summary>
    /// <param name="Prefix">The prefix of an address, or the whole address of one file.</param>
    /// <param name="Directory">The directory it stands for - the file, for a whole address - from the tree's root.</param>
    /// <param name="Whole">Whether <paramref name="Prefix"/> is a whole address.</param>
    /// <param name="Under">The directory of the file that declares it where it is that directory's files' alone (<see cref="ExtractAddressRoot.Local"/>), the tree's root as empty; <see langword="null"/> where it is every file's.</param>
    /// <param name="Path">The path of the file that declares it.</param>
    /// <param name="At">Its place among the roots its file's extract declares.</param>
    internal sealed record AddressRoot(string Prefix, string Directory, bool Whole, string? Under, string Path, int At)
    {
        /// <summary>
        /// What the package its directory is gives the names under it, where its <c>exports</c> say (<see cref="ExtractAddressRoot.Exports"/>):
        /// made once for what the file declares, and kept with the root however many links are made from it.
        /// </summary>
        public PackageExports? Exports { get; init; }

        /// <summary>What the package its directory is maps the names under it to, where it maps them (<see cref="ExtractAddressRoot.Mappings"/>): made once, and kept as <see cref="Exports"/> are.</summary>
        public PathMappings? Mappings { get; init; }

        /// <summary>The files the lookup it is of takes each path its <see cref="Exports"/> give for (<see cref="ExtractAddressRoot.Endings"/>); <see langword="null"/> where it is code's.</summary>
        public IReadOnlyList<ExtractEnding>? Endings { get; init; }

        /// <summary>Whether its file is tried as the importing file's language tries a path (<see cref="ExtractAddressRoot.AsCode"/>); <see cref="Directory"/> then ends with a <c>/</c> where it names a directory alone.</summary>
        public bool AsCode { get; init; }

        /// <summary>Whether each file it names is one its address may be (<see cref="ExtractAddressRoot.Either"/>).</summary>
        public bool Either { get; init; }

        /// <summary>The group of those its address may be it is one of (<see cref="ExtractAddressRoot.Group"/>).</summary>
        public int Group { get; init; }

        /// <summary>Whether a name is left to the directory it names where that holds a <c>package.json</c> (<see cref="ExtractAddressRoot.NestedFirst"/>).</summary>
        public bool NestedFirst { get; init; }

        /// <summary>The name its <see cref="Mappings"/> are asked for from the directory an address names, in place of the address's (<see cref="ExtractAddressRoot.Index"/>); <see langword="null"/> where they are asked for that.</summary>
        public string? Index { get; init; }

        /// <summary>The name its <see cref="Mappings"/> are asked for again from each place they give, tried as a directory (<see cref="ExtractAddressRoot.MappedIndex"/>); <see langword="null"/> where a place is tried by their endings alone.</summary>
        public string? MappedIndex { get; init; }

        /// <summary>
        /// What its file says its directory is loaded as by the lookup a place of its <see cref="Mappings"/>, or the directory an
        /// address names, that is <see cref="Directory"/> itself is tried by (<see cref="ExtractAddressRoot.DirectoryLookup"/>) - no
        /// file where it says none; <see langword="null"/> where that directory is tried as every other.
        /// </summary>
        public ExtractDirectoryFiles? OwnDirectory { get; init; }

        /// <summary>
        /// The <c>package.json</c> that, where the tree holds it, answers for <paramref name="address"/> in this root's stead
        /// (<see cref="NestedFirst"/>): that of the directory the address names; <see langword="null"/> where none does, or the
        /// directory climbs out of the tree.
        /// </summary>
        /// <param name="address">The address: made where it is asked for, and only then.</param>
        public string? Nested(Func<string> address)
            => NestedFirst ? CodeGraphIds.Normalize(NodeLookup.NodePaths.ManifestOf($"{Directory}/{address()[Prefix.Length..]}")) : null;

        /// <summary>
        /// What it names <paramref name="address"/>, an address it matches, by: for each thing it gives it the files that one is tried
        /// as, from the tree's root, in the order they are tried, the first the tree holds being it - none of a path that climbs out
        /// of the tree. Its one file where it is whole, tried as code tries a path where it is
        /// (<see cref="AsCode"/>); each target its <see cref="Exports"/> give the name the address is under its package, written as
        /// they write one - <c>.</c> and what follows from the <c>/</c> its prefix ends with - as its lookup takes it
        /// (<see cref="Endings"/>); what its <see cref="Mappings"/> give what follows its prefix, each place tried as a directory
        /// by what they give its <see cref="MappedIndex"/> from it too - or give its <see cref="Index"/>, each place from the
        /// directory what follows its prefix names - but <see cref="Directory"/> itself, as its file says that is loaded, where it
        /// says (<see cref="OwnDirectory"/>); an
        /// absolute place, which no package names a file of itself by, none; else what follows its prefix, under its directory.
        /// </summary>
        /// <param name="address">The address: made where it is asked for, and only then.</param>
        /// <param name="typescript">Whether TypeScript's code imports it (<see cref="ExtractImport.TypeScript"/>).</param>
        public IEnumerable<IEnumerable<string?>> FilesOf(Func<string> address, bool typescript)
            => Whole ? [AsCode ? (IEnumerable<string?>)NodeLookup.NodePaths.FilesOf(Directory, typescript) : Alone(Directory)]
                : Exports is not null ? Exports.TargetsOf($".{address()[(Prefix.Length - 1)..]}").Select(target => Taken(target.Named, typescript))
                : Mappings is not null ? [Index is null ? Mappings.FilesOf(address()[Prefix.Length..], static _ => null, typescript, index: MappedIndex, own: OwnFiles(typescript)) : Mappings.FilesOf(Index, static _ => null, typescript, under: address()[Prefix.Length..], own: OwnFiles(typescript))]
                : [Alone($"{Directory}/{address()[Prefix.Length..]}")];

        /// <summary>The files, from the tree's root, <see cref="OwnDirectory"/> says its directory is loaded as, in the order they are tried (<see cref="DirectoryTried"/>); <see langword="null"/> where it says nothing of it.</summary>
        private IReadOnlyList<string>? OwnFiles(bool typescript)
            => OwnDirectory is { } own ? [.. DirectoryTried(Path, own.Files, own.Lookup, typescript).SelectMany(tried => tried)] : null;

        /// <summary>The path <paramref name="given"/> is, from the tree's root, tried as nothing else.</summary>
        private static string?[] Alone(string given) => [CodeGraphIds.Normalize(given)];

        /// <summary>The files its lookup takes <paramref name="target"/>, a path its <see cref="Exports"/> give, for, from the tree's root.</summary>
        private IEnumerable<string?> Taken(string target, bool typescript)
            => ExtractEnding.Files(Endings ?? NodeLookup.NodePaths.Endings(typescript), target).Select(file => CodeGraphIds.Normalize($"{Directory}/{file}"));

        /// <summary>
        /// The order of every root: the longest prefix first, roots of one prefix in the order their files - in their paths'
        /// order - declare them. A root's place in it is its own, whatever other roots the tree holds.
        /// </summary>
        public static readonly IComparer<AddressRoot> ByOrder = Comparer<AddressRoot>.Create(static (one, other)
            => other.Prefix.Length.CompareTo(one.Prefix.Length) is var longer and not 0 ? longer
                : string.CompareOrdinal(one.Prefix, other.Prefix) is var prefix and not 0 ? prefix
                : string.CompareOrdinal(one.Path, other.Path) is var path and not 0 ? path
                : one.At.CompareTo(other.At));

        /// <summary>What a prefix ends with among the characters it is kept by (<see cref="LinkTables.PrefixRoots"/>): no character.</summary>
        public const string Ended = "";

        /// <summary>What it is kept by among the prefix roots (<see cref="LinkTables.PrefixRoots"/>): its file's path and its place among that file's roots.</summary>
        public string Key => string.Concat(Path, "\u0000", At.ToString(CultureInfo.InvariantCulture));

        /// <summary>What a prefix root is put in the tree of prefixes by (<see cref="LinkTables.PrefixRoots"/>): each character of its prefix, then <see cref="Ended"/>.</summary>
        public string[] Named => [.. Characters(Prefix), Ended];

        /// <summary>
        /// What a prefix root that is one directory's files' alone is put in the tree of those by (<see cref="LinkTables.LocalPrefixRoots"/>):
        /// its directory (<see cref="Over"/>), then what it is put in the tree of every file's by (<see cref="Named"/>).
        /// </summary>
        /// <param name="under">The directory whose files' alone it is (<see cref="Under"/>).</param>
        public string[] NamedUnder(string under) => [Over(under), .. Named];

        /// <summary>
        /// The name <paramref name="directory"/> is first among those of each prefix root of its files' alone
        /// (<see cref="LinkTables.LocalPrefixRoots"/>): the directory and a <c>/</c>, so never <see cref="Ended"/> - the tree's own
        /// root, whose path is empty, would be read there as the end of every root of its files - and one name for one directory.
        /// </summary>
        /// <param name="directory">The directory, from the tree's root; empty for the root itself.</param>
        public static string Over(string directory) => string.Concat(directory, "/");

        /// <summary>The characters of <paramref name="text"/>, each a name of the tree the prefix roots are kept in (<see cref="LinkTables.PrefixRoots"/>).</summary>
        public static string[] Characters(string text)
        {
            var names = new string[text.Length];

            for (var at = 0; at < text.Length; at++)
            {
                names[at] = text[at].ToString();
            }

            return names;
        }

        /// <summary>
        /// The absolute address it is, which a reference read from a file's own address is resolved against - RFC 3986 resolves
        /// a reference against an absolute address alone (section 5.2): a whole root whose prefix begins with a scheme of two
        /// characters or more - a letter, then letters, digits, <c>+</c>, <c>-</c> or <c>.</c> - and a colon, as
        /// <see cref="Uri"/> reads it. <see langword="null"/> for every other: a package's name, a path, a
        /// drive's letter - no address a reference is read from.
        /// </summary>
        public Uri? Address => Whole && SchemeOf(Prefix) is > 1 and var scheme && Uri.TryCreate(Prefix, UriKind.Absolute, out var address) && address.Scheme.Length == scheme ? address : null;

        /// <summary>
        /// Whether it is its file's own address: a whole root, every file's, whose file declares it of itself - its directory the file's own
        /// path, as a schema's <c>$id</c> is (JSON Schema 2020-12, section 8.2.1). What a reference the file reads from its own
        /// address is read from (<see cref="LinkTables.OwnRoots"/>); an import map's name, a package's or any other root one file
        /// declares of another is that file's word for the other, never the other's own address. The one rule of which roots
        /// are, which the whole making of the tables and a change's putting in and taking out read alike.
        /// </summary>
        public bool Own => Whole && Under is null && string.Equals(Directory, Path, StringComparison.Ordinal);

        /// <summary>How long the scheme <paramref name="text"/> begins with is, up to its colon; -1 where it begins with none.</summary>
        private static int SchemeOf(string text)
        {
            var colon = text.IndexOf(':', StringComparison.Ordinal);
            return colon > 0 && char.IsAsciiLetter(text[0]) && text[1..colon].All(character => char.IsAsciiLetterOrDigit(character) || character is '+' or '-' or '.') ? colon : -1;
        }
    }

    /// <summary>
    /// What the prefix roots say of a place of the tree of addresses (<see cref="AddressPlaces"/>): where the tree of prefixes
    /// (<see cref="LinkTables.PrefixRoots"/>) stands once the place's address is walked a character a step - none where no prefix
    /// goes on so - and the prefix roots that address begins with, the longest first.
    /// </summary>
    /// <param name="At">The place of the tree of prefixes the address comes to; none where it comes to none.</param>
    /// <param name="Begun">The prefix roots the address begins with, the longest first; none where it begins with none.</param>
    private sealed record PlacePrefixes(int? At, PrefixRootsBegun? Begun);

    /// <summary>A prefix root an address begins with, and the shorter ones it begins with before it: a chain each place shares with the place above it.</summary>
    /// <param name="root">The prefix root.</param>
    /// <param name="before">The shorter ones; none where there are none.</param>
    private sealed class PrefixRootsBegun(AddressRoot root, PrefixRootsBegun? before)
    {
        /// <summary>The prefix root.</summary>
        public AddressRoot Root => root;

        /// <summary>The shorter ones; none where there are none.</summary>
        public PrefixRootsBegun? Before => before;
    }

    /// <summary>
    /// One place in the tree of every whole address (<see cref="AddressPlaces"/>): the place above it, the segment it ends with,
    /// how many segments it is from the tree's root, how many whole roots' addresses come to it or pass it, and the whole roots
    /// whose address ends here, in their order (<see cref="AddressRoot.ByOrder"/>).
    /// </summary>
    /// <param name="Above">The place above it; none for the tree's root.</param>
    /// <param name="Name">Its segment: the scheme, the empty one after <c>//</c>, the host, then the path's names - the last empty where the address is a directory's, and with the address's query where it has one (<see cref="AddressPlaces.SegmentsOf"/>).</param>
    /// <param name="Depth">How many segments it is from the tree's root.</param>
    /// <param name="Roots">How many whole roots' addresses come to it or pass it: it is kept while one does.</param>
    /// <param name="Whole">The whole roots whose address ends here, in their order.</param>
    internal sealed record AddressPlace(int Above, string Name, int Depth, int Roots, ImmutableList<AddressRoot> Whole);

    /// <summary>
    /// Every whole root's address as a tree of its segments, each place numbered once and known by its number while a whole
    /// root's address comes to it or passes it: an address is split into the tree once, when its root is put in, and two
    /// addresses are the same where they come to one place - so a place is reached from another by one step a segment, a step
    /// up or down, never by a whole address made again. Persistent (<see cref="KeptTable{TKey, TValue}"/>): a root put in or
    /// taken out changes the places of its address alone, a step each, and two tables made from one share all neither changed;
    /// a place no root's address reaches any more is taken out with the root that took the last.
    /// </summary>
    internal sealed class AddressPlaces
    {
        /// <summary>How deep the host is: the scheme, the empty one, the host. A climb stops there, as <see cref="Uri"/> stops at the root of a path.</summary>
        public const int Host = 3;

        /// <summary>The tree's root: the place every address begins under.</summary>
        public const int Top = 0;

        /// <summary>The tree of no address.</summary>
        public static readonly AddressPlaces Empty = new(
            KeptTable<(int Above, string Name), int>.Whole(new Dictionary<(int Above, string Name), int>()),
            KeptTable<int, AddressPlace>.Whole(new Dictionary<int, AddressPlace> { [Top] = new AddressPlace(-1, string.Empty, 0, 0, []) }),
            KeptTable<string, int>.Whole(new Dictionary<string, int>(StringComparer.Ordinal), StringComparer.Ordinal),
            Top + 1);

        /// <summary>Each place below another, by the place above it and the segment.</summary>
        private readonly KeptTable<(int Above, string Name), int> _below;

        /// <summary>Each place, by its number.</summary>
        private readonly KeptTable<int, AddressPlace> _places;

        /// <summary>The place each whole address ends at, by the address.</summary>
        private readonly KeptTable<string, int> _ends;

        /// <summary>The number the next place made is given: never one a place had before, so a place is never mistaken for one gone.</summary>
        private readonly int _next;

        private AddressPlaces(KeptTable<(int Above, string Name), int> below, KeptTable<int, AddressPlace> places, KeptTable<string, int> ends, int next)
        {
            _below = below;
            _places = places;
            _ends = ends;
            _next = next;
        }

        /// <summary>The place numbered <paramref name="place"/>.</summary>
        public AddressPlace this[int place] => _places[place];

        /// <summary>The place the segment <paramref name="name"/> below <paramref name="place"/> goes to, where it has one.</summary>
        public int? Down(int place, string name) => _below.TryGetValue((place, name), out var below) ? below : null;

        /// <summary>
        /// The segments of the whole address <paramref name="address"/>: what stands between the <c>/</c> of it before its
        /// query, which is no part of its path whatever it holds (RFC 3986, sections 3.3 and 3.4) - the last segment goes on
        /// with it whole - so the place above an address's own is the directory a reference read from it begins in.
        /// </summary>
        private static string[] SegmentsOf(string address)
        {
            var query = address.IndexOf('?', StringComparison.Ordinal);

            if (query < 0)
            {
                return address.Split('/');
            }

            var segments = address[..query].Split('/');
            segments[^1] += address[query..];
            return segments;
        }

        /// <summary>The place the whole address <paramref name="address"/> ends at, where a root's address is it.</summary>
        public int? EndOf(string address) => _ends.TryGetValue(address, out var end) ? end : null;

        /// <summary>A builder of the tree made from this one by roots put in and taken out, which shares all it does not change.</summary>
        public Builder ToBuilder() => new(_below.ToBuilder(), _places.ToBuilder(), _ends.ToBuilder(), _next);

        /// <summary>The changes of a tree of addresses under way.</summary>
        internal sealed class Builder(KeptTable<(int Above, string Name), int>.Builder below, KeptTable<int, AddressPlace>.Builder places, KeptTable<string, int>.Builder ends, int next)
        {
            /// <summary>Puts the whole root <paramref name="root"/> in: its address's places made where they are not yet, and it among the roots its address ends at, at its place in their order.</summary>
            public void Put(AddressRoot root)
            {
                var at = Top;

                foreach (var segment in SegmentsOf(root.Prefix))
                {
                    Work.Step();

                    if (!below.TryGetValue((at, segment), out var place))
                    {
                        place = next++;
                        below.Set((at, segment), place);
                        places.Set(place, new AddressPlace(at, segment, Place(at).Depth + 1, 0, []));
                    }

                    at = place;
                    places.Set(at, Place(at) with { Roots = KeptCounts.Moved(root.Prefix, Place(at).Roots, 1) });
                }

                var whole = Place(at).Whole;
                var index = whole.BinarySearch(root, AddressRoot.ByOrder);
                places.Set(at, Place(at) with { Whole = whole.Insert(index < 0 ? ~index : index, root) });
                ends.Set(root.Prefix, at);
            }

            /// <summary>Takes the whole root <paramref name="root"/>, put in before, out: out of the roots its address ends at, and each place of its address no other root's reaches then out of the tree.</summary>
            /// <exception cref="InvalidOperationException">The root was never put in: a defect of what takes it out.</exception>
            public void Take(AddressRoot root)
            {
                var segments = SegmentsOf(root.Prefix);
                var way = new int[segments.Length];
                var at = Top;

                // Each root taken out was put in when its file's roots were: a place it does not stand at is a defect.
                for (var index = 0; index < segments.Length; index++)
                {
                    Work.Step();

                    if (!below.TryGetValue((at, segments[index]), out at))
                    {
                        throw new InvalidOperationException($"the whole root '{root.Prefix}' of '{root.Path}' is taken out of places it was never put in");
                    }

                    way[index] = at;
                }

                var whole = Place(at).Whole;
                var found = whole.BinarySearch(root, AddressRoot.ByOrder);

                if (found < 0)
                {
                    throw new InvalidOperationException($"the whole root '{root.Prefix}' of '{root.Path}' is taken out of a place it was never put in");
                }

                places.Set(at, Place(at) with { Whole = whole.RemoveAt(found) });

                if (Place(at).Whole.IsEmpty)
                {
                    ends.Remove(root.Prefix);
                }

                for (var index = segments.Length - 1; index >= 0; index--)
                {
                    Work.Step();

                    var place = Place(way[index]);

                    if (KeptCounts.Moved(root.Prefix, place.Roots, -1) is > 0 and var roots)
                    {
                        places.Set(way[index], place with { Roots = roots });
                        continue;
                    }

                    places.Remove(way[index]);
                    below.Remove((place.Above, place.Name));
                }
            }

            /// <summary>The tree as the changes left it.</summary>
            public AddressPlaces ToImmutable() => new(below.ToImmutable(), places.ToImmutable(), ends.ToImmutable(), next);

            /// <summary>The place numbered <paramref name="place"/> as the changes left it.</summary>
            private AddressPlace Place(int place) => places[place];
        }
    }

    /// <summary>What a finding may read, each kind of key in a table of its own.</summary>
    internal enum Read
    {
        /// <summary>The declarations of a simple name, in every index that holds them by it.</summary>
        Name,

        /// <summary>
        /// The declarations whose reading compares their names by a fold, by what every fold makes of a name alike
        /// (<see cref="NameCase.Key"/>): what a key is found by in any case its reading takes for one (<see cref="LinkTables.Folded"/>).
        /// </summary>
        Folded,

        /// <summary>The parts of one id.</summary>
        Id,

        /// <summary>The types and scopes of one qualified name.</summary>
        Qualified,

        /// <summary>The qualified names a run of a name's characters ends.</summary>
        Trailing,

        /// <summary>The scope one scope is declared in: keyed in a table of its own, by the scope as the linker holds it (<see cref="ScopeKey"/>).</summary>
        Scope,

        /// <summary>The bases of one type, by its id.</summary>
        Bases,

        /// <summary>What every file of one language imports, and what every file of it under a directory does.</summary>
        Global,

        /// <summary>The address roots every extract declares but the local ones, which are told by their directory (<see cref="Mappings"/>).</summary>
        Roots,

        /// <summary>
        /// What the files that stand in one directory say the names the files in it, and below it, import mean - their path
        /// mappings (<see cref="FileExtract.PathMappings"/>), their local roots (<see cref="ExtractAddressRoot.Local"/>) and the
        /// names of a package's own they give (<see cref="FileExtract.OwnNames"/>) - by that directory:
        /// keyed a name of it at a time below the directory above it (<see cref="Linking.MappingKeys"/>), never by its whole path.
        /// </summary>
        Mappings,

        /// <summary>Whether one path is a file of the tree.</summary>
        Path,

        /// <summary>The paths of one file name.</summary>
        FileName,

        /// <summary>
        /// The open scopes one file declares - what an import of it by its path makes visible - and, under its path, what it says of itself
        /// that a finding made in another file reads: the names it publishes and whether what its own such imports take is among them,
        /// whether it binds its names within it and whether it writes its type names whole, the roots a test runner's configuration
        /// gives one that merges it in names its loads from (<see cref="FileExtract.LoadRoots"/>), and what it says its directory is
        /// loaded as (<see cref="FileExtract.DirectoryFiles"/>), each a part the link keeps of the file (<c>Parts</c>).
        /// </summary>
        Opens,

        /// <summary>What one file imports, and its language.</summary>
        Imports,

        /// <summary>
        /// How long the suffixes one file's nodes write onto others' names are (<see cref="ExtractNode.SuffixOf"/>), those
        /// they are exported by among them - and, under no file's path, every file's: what a name is cut by to be matched.
        /// </summary>
        Suffixes,

        /// <summary>
        /// The declarations of other files that name one file their template (<see cref="ExtractNode.Templates"/>), by the
        /// template's path: what a template's code reads by itself is found on.
        /// </summary>
        Templates,

        /// <summary>
        /// The directories a unit of their language's layout is around the files in them (<see cref="FileExtract.FolderUnit"/>), each by
        /// its path: what an import of a layout's place in one is passed over by.
        /// </summary>
        Unit,

        /// <summary>
        /// The roots of the layout, under no one key's text: every unit's directory, which says whether a unit is outermost, and the
        /// roots each project file declares (<see cref="FileExtract.LayoutRoots"/>) - what an import under a root is found through
        /// (<see cref="CodeImportForms.Rooted"/>).
        /// </summary>
        LayoutRoots,

        /// <summary>
        /// The members declared to extend a type of one name (<see cref="ExtractNode.Extends"/>), by the name's last part: what tells a
        /// function their prototype's members extend - a constructor function - from any other.
        /// </summary>
        Extending,

        /// <summary>
        /// The projects of the tree, under no one key's text: each project file's path, what it references, the folders its items
        /// take files in from, and whether it says what it compiles against is not seen - and each file projects import that says
        /// so (<see cref="FileExtract.ProjectsUnseen"/>): which of the repository's code a name of a language that binds names in
        /// its project alone may reach (<see cref="CodeProjectsSeen"/>).
        /// </summary>
        Projects,

        /// <summary>The declarations with a body of one qualified name: what a prototype of it declares (<see cref="LinkTables.Defined"/>).</summary>
        Defined,

        /// <summary>
        /// The edges of the kinds the passes over edges read that leave one node, by its id (<see cref="KeptOutput.From"/>): never a
        /// finding's read, for the edges are what the findings make; a pass's, put among the keys a link altered as the edges move.
        /// </summary>
        Edges,

        /// <summary>The declarations one scope holds, whatever their names: keyed in a table of its own, by the scope as the linker holds it (<see cref="ScopeKey"/>).</summary>
        Members,

        /// <summary>
        /// What a pass reads of one file's declarations that no other key holds - the line each stands at, its marks as a test, whether a
        /// resolver bound the file - by its path.
        /// </summary>
        File,

        /// <summary>
        /// What a document says to the code that reads it, by its file's path (<c>DocumentsAmong</c>): altered by every change of a file that holds
        /// a document's key, and by none of another's.
        /// </summary>
        Document,

        /// <summary>Whether one node is a type built on one tests are built on, or one of those (<see cref="PassesRead.Built"/>): altered as a change puts it in the walk or takes it out.</summary>
        TestBuilt,

        /// <summary>Whether one node is a macro that writes a test, or a set between (<see cref="PassesRead.Macros"/>): altered as a change puts it in the walk or takes it out.</summary>
        TestMacro,

        /// <summary>The declarations that say they are parts of one qualified name (<see cref="LinkTables.Parted"/>).</summary>
        Parted,

        /// <summary>The keys of an assembly's metadata of one name (<see cref="LinkTables.Keys"/>): what a string of that name is joined to.</summary>
        Keys,

        /// <summary>
        /// Where the tree stands on the machine, under no one key's text (<see cref="CodeGraphTreeRoot"/>): what an import by the
        /// machine's absolute path is found from (<see cref="CodeImportForms.Machine"/>), a project a reference names by one
        /// (<see cref="CodeEdgeKinds.ProjectReference"/>) and a place a project's path mappings give a name by one
        /// (<see cref="PathMappings"/>) - altered where a link is made again of the tree standing elsewhere.
        /// </summary>
        TreeRoot,

        /// <summary>What a lookup of the files' join reads (<see cref="CodeFileJoin.Lookup"/>, each paired with its read by <see cref="ReadOf"/>): what stands at a place.</summary>
        JoinAt,

        /// <summary>Of the files' join: a last name.</summary>
        JoinLast,

        /// <summary>Of the files' join: a project's directory.</summary>
        JoinProject,

        /// <summary>Of the files' join: the places that end with some names, by the place of the names in its tree of endings.</summary>
        JoinFileEnding,

        /// <summary>Of the files' join: the directories that end with some names, by the place of the names in its tree of endings.</summary>
        JoinDirectoryEnding,

        /// <summary>Of the files' join: the files embedded by a name.</summary>
        JoinEmbedded,

        /// <summary>Of the files' join: the files embedded by names with a beginning, or whether any is, by the place of its names in its tree of beginnings.</summary>
        JoinEmbeddedBegins,

        /// <summary>Of the files' join: the files embedded by names with an ending.</summary>
        JoinEmbeddedEnds,

        /// <summary>Of the files' join: a file's names.</summary>
        JoinNames,

        /// <summary>Of the files' join: the places below a directory.</summary>
        JoinBelow,

        /// <summary>
        /// Which ids the types and scopes of one qualified name that every file sees have: what an import of that name reads (<c>IdsNamed</c>). Altered where one comes to stand under the name or none of it is
        /// left there, never by one more or fewer of the files that declare it (<see cref="GivenId"/>) - a namespace's are all the files in it, and those that import it as many.
        /// </summary>
        QualifiedIds,

        /// <summary>The files whose functions name a variable of a file's top as a global, by its name (<see cref="FileExtract.Globals"/>).</summary>
        TopVariable,

        /// <summary>The closed scopes at the top of a file, by its path, which everything it declares is written in: a finding goes through those of another file too, for what a member of it that extends a type extends.</summary>
        Tops,
    }

    /// <summary>What reading the files' join by <paramref name="lookup"/> is read as (<see cref="Read.JoinAt"/> and those after it): the one place the two are paired.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A lookup no read stands for.</exception>
    internal static Read ReadOf(CodeFileJoin.Lookup lookup) => lookup switch
    {
        CodeFileJoin.Lookup.At => Read.JoinAt,
        CodeFileJoin.Lookup.Last => Read.JoinLast,
        CodeFileJoin.Lookup.Project => Read.JoinProject,
        CodeFileJoin.Lookup.FileEnding => Read.JoinFileEnding,
        CodeFileJoin.Lookup.DirectoryEnding => Read.JoinDirectoryEnding,
        CodeFileJoin.Lookup.Embedded => Read.JoinEmbedded,
        CodeFileJoin.Lookup.EmbeddedBegins => Read.JoinEmbeddedBegins,
        CodeFileJoin.Lookup.EmbeddedEnds => Read.JoinEmbeddedEnds,
        CodeFileJoin.Lookup.Names => Read.JoinNames,
        CodeFileJoin.Lookup.Below => Read.JoinBelow,
        _ => throw new ArgumentOutOfRangeException(nameof(lookup), lookup, "a lookup of the files' join no read stands for"),
    };

    /// <summary>Whether <paramref name="kind"/> is what a lookup of the files' join reads (<see cref="ReadOf"/>): of a file, no more than its path.</summary>
    internal static bool IsOfJoin(Read kind) => Enum.GetValues<CodeFileJoin.Lookup>().Any(lookup => ReadOf(lookup) == kind);

    /// <summary>One reference's finding: its edges, whether it named nothing, the sign it gives of what the graph does not see, and every key it read.</summary>
    /// <param name="Edges">The edges it makes.</param>
    /// <param name="External">Whether it named nothing the repository declares, so it makes none and is counted external.</param>
    /// <param name="Sign">
    /// What the finding shows the graph does not see where the reference is made (<see cref="CodeGraphLimit.Signs"/>): why it named
    /// nothing, or why it left candidates, where the linker knows; <see langword="null"/> where it gives none.
    /// </param>
    /// <param name="Reads">Every key its finding read.</param>
    internal sealed record Finding(IReadOnlyList<CodeEdge> Edges, bool External, string? Sign, KeptReads Reads)
    {
        /// <summary>The sets of candidates its edges name (<see cref="CodeCandidateSet"/>): one for each kind it left several of.</summary>
        public IReadOnlyList<CodeCandidateSet> Sets { get; init; } = [];
    }

    /// <summary>
    /// What a finding read, kept so that a part many findings read is kept once: the keys read directly, as
    /// <see cref="LinkKeys"/> numbers them, and the reads read through whole - a chain's link's, its own keys and the reads
    /// of the link before it - so a chain of n links keeps each link's keys once, however many of its references read it.
    /// What one is read through is never one made after it, so reads read through never come round.
    /// </summary>
    /// <param name="keys">The keys read directly.</param>
    /// <param name="through">The reads read through, each whole.</param>
    internal sealed class KeptReads(int[] keys, IReadOnlyList<KeptReads> through)
    {
        /// <summary>No read at all.</summary>
        public static KeptReads None { get; } = new([], []);

        /// <summary>The keys read directly.</summary>
        public int[] Keys { get; } = keys;

        /// <summary>The reads read through, each whole.</summary>
        public IReadOnlyList<KeptReads> Through { get; } = through;

        /// <summary>Whether nothing was read.</summary>
        public bool IsNone => Keys.Length == 0 && Through.Count == 0;
    }

    /// <summary>
    /// What a cycle of the link's makings read, all of it (<see cref="Linking.Cached"/>): one <see cref="KeptReads"/> read through
    /// every member's made reads, each joined in as the cycle closes, so that the same object is what every member's kept
    /// answer carries and a finding reading any member after the cycle closed reads the whole cycle. Grown only while the
    /// cycle closes, read only after: a member's made reads are the placeholder's, none, where it read another member.
    /// </summary>
    private sealed class CycleReads(List<KeptReads> through)
    {
        /// <summary>The reads of the whole cycle, which every member's kept answer carries.</summary>
        public KeptReads Joined { get; } = new([], through);

        /// <summary>Joins what a member <paramref name="made"/> its reads into the cycle's, and gives the cycle's.</summary>
        /// <param name="made">The member's made reads.</param>
        public KeptReads Joins(KeptReads made)
        {
            through.Add(made);
            return Joined;
        }
    }

    /// <summary>
    /// Whether reads read a key <paramref name="hit"/> holds of: each part that findings share looked at once, on the memo's
    /// own stack however long the chain of parts.
    /// </summary>
    /// <param name="hit">Whether a key is one looked for.</param>
    internal sealed class ReadHits(Func<int, bool> hit)
    {
        private readonly Memo<KeptReads, bool> _hits = new(
            reads => reads.Through,
            (reads, through) => through.Any(found => found) || reads.Keys.Any(hit),
            _ => false,
            ReferenceEqualityComparer.Instance);

        /// <summary>Whether <paramref name="reads"/> read any of the keys, directly or through any part.</summary>
        public bool Of(KeptReads reads) => reads.Keys.Any(hit) || reads.Through.Any(_hits.Of);
    }

    /// <summary>
    /// What one file's references found, by each one's place among the file's: a base's in each round of the bases
    /// (<see cref="Linking.Link"/>) - the round's finding each, cut after the last round it changed in, so a round past them
    /// found what that last one did - and every other one's once the bases are known. Kept by the memory of each link made
    /// since (<see cref="LinkMemory.Found"/>) and never changed there: a link that finds a reference of the file again makes
    /// its own copy (<see cref="Copy"/>) and shares every other file's.
    /// </summary>
    internal sealed class FileFound
    {
        private readonly Finding[]?[] _bases;
        private readonly Finding?[] _others;

        /// <summary>The findings of a file of <paramref name="count"/> references, none found yet.</summary>
        public FileFound(int count)
        {
            _bases = new Finding[]?[count];
            _others = new Finding?[count];
        }

        private FileFound(Finding[]?[] bases, Finding?[] others)
        {
            _bases = bases;
            _others = others;
        }

        /// <summary>How many references the file holds.</summary>
        public int Count => _others.Length;

        /// <summary>A copy of these findings, which the link that makes it changes alone: a step each reference the file holds.</summary>
        public FileFound Copy()
        {
            for (var at = 0; at < Count; at++)
            {
                Work.Step();
            }

            return new((Finding[]?[])_bases.Clone(), (Finding?[])_others.Clone());
        }

        /// <summary>What the reference at <paramref name="at"/>, no base's, found; none where it was found in none.</summary>
        public Finding? Other(int at) => _others[at];

        /// <summary>Sets what the reference at <paramref name="at"/>, no base's, found.</summary>
        public void SetOther(int at, Finding finding) => _others[at] = finding;

        /// <summary>What the base's reference at <paramref name="at"/> found in <paramref name="round"/>; none where it was found in none.</summary>
        public Finding? Base(int at, int round) => _bases[at] is { } rounds ? rounds[Math.Min(round, rounds.Length - 1)] : null;

        /// <summary>What the base's reference at <paramref name="at"/> found in each round, cut after the last it changed in; none where it was found in none.</summary>
        public IReadOnlyList<Finding>? Rounds(int at) => _bases[at];

        /// <summary>Sets what the base's reference at <paramref name="at"/> found in each round, cut after the last it changed in.</summary>
        public void SetRounds(int at, Finding[] rounds) => _bases[at] = rounds;

        /// <summary>Each finding the reference at <paramref name="at"/> holds, each once: a base's of each round, or another's.</summary>
        public IEnumerable<Finding> Held(int at)
            => _bases[at] is { } rounds ? rounds.Distinct<Finding>(ReferenceEqualityComparer.Instance) : _others[at] is { } other ? [other] : [];
    }

    /// <summary>
    /// The findings a link keeps, by what they read, backwards (<see cref="LinkMemory.Reads"/>): each key with the parts of
    /// reads that read it directly, each part with the parts that read it through, and each part that is a finding's own
    /// reads with the references whose finding it is (<see cref="KeptReads"/>) - so the references whose finding read any
    /// of some keys are found by a walk up from those keys over the parts that reach them alone (<see cref="Builder.Readers"/>),
    /// whatever else the tree holds. It holds the parts the findings it keeps reach and no other: a part no finding reaches
    /// any more goes with the finding that let go of it last. Persistent, as the link's tables are: two links made from one
    /// memory change their own, and neither the memory's.
    /// </summary>
    /// <typeparam name="THolder">What holds a read: a reference, by its file's path and its place among the file's references; or a part of the output a pass made (<see cref="OutputOwner"/>).</typeparam>
    internal sealed class ReadIndex<THolder>
        where THolder : notnull
    {
        /// <summary>The index of no finding: what a whole link is made from.</summary>
        public static readonly ReadIndex<THolder> Empty = new(
            KeptTable<int, ImmutableHashSet<KeptReads>>.Whole(new Dictionary<int, ImmutableHashSet<KeptReads>>()),
            KeptTable<KeptReads, ImmutableHashSet<KeptReads>>.Whole(new Dictionary<KeptReads, ImmutableHashSet<KeptReads>>(ReferenceEqualityComparer.Instance), ReferenceEqualityComparer.Instance),
            KeptTable<KeptReads, ImmutableHashSet<THolder>>.Whole(new Dictionary<KeptReads, ImmutableHashSet<THolder>>(ReferenceEqualityComparer.Instance), ReferenceEqualityComparer.Instance));

        /// <summary>The parts that read each key directly.</summary>
        private readonly KeptTable<int, ImmutableHashSet<KeptReads>> _byKey;

        /// <summary>The parts that read each part through.</summary>
        private readonly KeptTable<KeptReads, ImmutableHashSet<KeptReads>> _above;

        /// <summary>The references, by their file's path and their place among its references, whose finding each part is the reads of.</summary>
        private readonly KeptTable<KeptReads, ImmutableHashSet<THolder>> _held;

        /// <summary>The index of the reads each holder of <paramref name="held"/> holds, made whole: a step each part they reach.</summary>
        public static ReadIndex<THolder> Of(IEnumerable<(THolder Holder, KeptReads Reads)> held)
        {
            var made = Empty.ToBuilder();

            foreach (var (holder, reads) in held)
            {
                made.Hold(holder, reads);
            }

            return made.ToImmutable();
        }

        private ReadIndex(KeptTable<int, ImmutableHashSet<KeptReads>> byKey, KeptTable<KeptReads, ImmutableHashSet<KeptReads>> above, KeptTable<KeptReads, ImmutableHashSet<THolder>> held)
        {
            _byKey = byKey;
            _above = above;
            _held = held;
        }

        /// <summary>How many parts it holds: each a finding it keeps reads, or reads through, once - a whole walk of it.</summary>
        public int Parts => _held.Pairs.Select(pair => pair.Key).Concat(_above.Pairs.Select(pair => pair.Key)).Distinct<KeptReads>(ReferenceEqualityComparer.Instance).Count();

        /// <summary>Each key some part it holds reads directly, once: a whole walk of it.</summary>
        public IEnumerable<int> Keys => _byKey.Pairs.Where(pair => !pair.Value.IsEmpty).Select(pair => pair.Key);

        /// <summary>Whether some part it holds reads <paramref name="key"/> directly.</summary>
        public bool Reads(int key) => _byKey.TryGetValue(key, out var parts) && !parts.IsEmpty;

        /// <summary>A builder of the index made from this one by changes, which shares all it does not change; each key a part new to it reads put in <paramref name="come"/>, where one is given.</summary>
        public Builder ToBuilder(HashSet<int>? come = null) => new(_byKey.ToBuilder(), _above.ToBuilder(), _held.ToBuilder()) { Come = come };

        /// <summary>The changes of an index under way: each a step in the depth of its persistent maps, never a copy of the rest.</summary>
        /// <param name="byKey">The parts that read each key directly, being changed.</param>
        /// <param name="above">The parts that read each part through, being changed.</param>
        /// <param name="held">The references whose finding each part is the reads of, being changed.</param>
        internal sealed class Builder(KeptTable<int, ImmutableHashSet<KeptReads>>.Builder byKey, KeptTable<KeptReads, ImmutableHashSet<KeptReads>>.Builder above, KeptTable<KeptReads, ImmutableHashSet<THolder>>.Builder held)
        {
            /// <summary>Takes each key a part new to the index reads, where it is asked for (<see cref="LinkGrowth.Keys"/>).</summary>
            public HashSet<int>? Come { get; init; }

            /// <summary>
            /// Holds <paramref name="reads"/> as what the finding of the reference at <paramref name="slot"/> read: where no finding
            /// or part held it before, it is put in under each key it reads, and above each part it reads through - each such part
            /// held before kept as it stands, each other put in alike, in turn: a step each part new to the index.
            /// </summary>
            public void Hold(THolder slot, KeptReads reads)
            {
                var holders = held.TryGetValue(reads, out var holding) ? holding : [];

                if (holders.Contains(slot))
                {
                    return;
                }

                var live = holders.Count > 0 || above.TryGetValue(reads, out _);
                held.Set(reads, holders.Add(slot));

                if (live)
                {
                    return;
                }

                var pending = new Stack<KeptReads>([reads]);

                while (pending.TryPop(out var part))
                {
                    Work.Step();
                    Come?.UnionWith(part.Keys);

                    foreach (var key in part.Keys)
                    {
                        byKey.Set(key, (byKey.TryGetValue(key, out var parts) ? parts : []).Add(part));
                    }

                    foreach (var through in part.Through)
                    {
                        var readers = above.TryGetValue(through, out var reading) ? reading : [];
                        var known = readers.Count > 0 || held.TryGetValue(through, out _);
                        above.Set(through, readers.Add(part));

                        if (!known)
                        {
                            pending.Push(through);
                        }
                    }
                }
            }

            /// <summary>
            /// Lets go of <paramref name="reads"/> as what the finding of the reference at <paramref name="slot"/> read: where no
            /// finding and no part holds it then, it is taken out of each key it reads and from above each part it reads through -
            /// each such part no other holds taken out alike, in turn: a step each part that leaves the index.
            /// </summary>
            public void Release(THolder slot, KeptReads reads)
            {
                if (!held.TryGetValue(reads, out var holders) || !holders.Contains(slot))
                {
                    return;
                }

                holders = holders.Remove(slot);

                if (holders.Count > 0)
                {
                    held.Set(reads, holders);
                    return;
                }

                held.Remove(reads);

                if (above.TryGetValue(reads, out _))
                {
                    return;
                }

                var pending = new Stack<KeptReads>([reads]);

                while (pending.TryPop(out var part))
                {
                    Work.Step();

                    foreach (var key in part.Keys)
                    {
                        if (byKey.TryGetValue(key, out var parts))
                        {
                            Put(byKey, key, parts.Remove(part));
                        }
                    }

                    foreach (var through in part.Through)
                    {
                        if (!above.TryGetValue(through, out var readers))
                        {
                            continue;
                        }

                        var left = readers.Remove(part);
                        Put(above, through, left);

                        if (left.IsEmpty && !held.TryGetValue(through, out _))
                        {
                            pending.Push(through);
                        }
                    }
                }
            }

            /// <summary>
            /// The references whose finding read any of <paramref name="keys"/>, directly or through any part: a walk up from the
            /// keys, each part on the way once - a step each - and no other.
            /// </summary>
            public HashSet<THolder> Readers(IEnumerable<int> keys)
            {
                var slots = new HashSet<THolder>();
                var met = new HashSet<KeptReads>(ReferenceEqualityComparer.Instance);
                var pending = new Stack<KeptReads>();

                foreach (var key in keys)
                {
                    foreach (var part in byKey.TryGetValue(key, out var parts) ? parts : [])
                    {
                        if (met.Add(part))
                        {
                            pending.Push(part);
                        }
                    }
                }

                while (pending.TryPop(out var part))
                {
                    Work.Step();
                    slots.UnionWith(held.TryGetValue(part, out var holders) ? holders : []);

                    foreach (var reader in above.TryGetValue(part, out var readers) ? readers : [])
                    {
                        if (met.Add(reader))
                        {
                            pending.Push(reader);
                        }
                    }
                }

                return slots;
            }

            /// <summary>The index as the changes left it.</summary>
            public ReadIndex<THolder> ToImmutable() => new(byKey.ToImmutable(), above.ToImmutable(), held.ToImmutable());

            /// <summary>Holds <paramref name="set"/> at <paramref name="key"/>, the key taken out where it is empty.</summary>
            private static void Put<TKey, TValue>(KeptTable<TKey, ImmutableHashSet<TValue>>.Builder into, TKey key, ImmutableHashSet<TValue> set)
                where TKey : notnull
            {
                if (set.IsEmpty)
                {
                    into.Remove(key);
                }
                else
                {
                    into.Set(key, set);
                }
            }
        }
    }

    /// <summary>
    /// What one round of the bases found (<see cref="Linking.Link"/>): each type's bases, by id, in ranks nearest first; the
    /// types whose bases are not what the round before found - none before the first - each by the key a finding that went
    /// through it read (<see cref="Read.Bases"/>); and the order-free sum of every type's bases (<see cref="OrderFreeSum"/>),
    /// which tells two rounds' bases apart. A round of a link made again is made from the same round of the link it is made
    /// from, or from its own round before, by the types whose bases a change may have moved alone.
    /// </summary>
    /// <param name="Bases">Each type's bases, by id, in ranks nearest first.</param>
    /// <param name="Moved">Each type whose bases are not what the round before found, by its key.</param>
    /// <param name="Sum">The order-free sum of every type's bases.</param>
    internal sealed record BasesFound(KeptTable<QualifiedName, List<string[]>> Bases, ImmutableDictionary<int, QualifiedName> Moved, OrderFreeSum Sum)
    {
        /// <summary>No type's bases: what the first round is found through.</summary>
        public static readonly BasesFound None = new(KeptTable<QualifiedName, List<string[]>>.Whole(new Dictionary<QualifiedName, List<string[]>>()), ImmutableDictionary<int, QualifiedName>.Empty, default);
    }

    /// <summary>
    /// The number of every key a finding may read: one table for a graph and every link made again from it, which links of
    /// several views may add to at once. A key that is a name (<see cref="QualifiedName"/>) holds the name - the one before
    /// its own part and that part - so what the tables hold grows with the names' own parts and never with the square of
    /// how deep they nest.
    /// </summary>
    internal sealed class LinkKeys
    {
        private readonly ConcurrentDictionary<string, int>[] _texts = [.. Enumerable.Range(0, Enum.GetValues<Read>().Length).Select(_ => new ConcurrentDictionary<string, int>(StringComparer.Ordinal))];

        /// <summary>The tables whose keys are names: an id's and a qualified name's.</summary>
        private readonly ConcurrentDictionary<QualifiedName, int>[] _names = [.. Enumerable.Range(0, Enum.GetValues<Read>().Length).Select(_ => new ConcurrentDictionary<QualifiedName, int>())];

        /// <summary>The tables whose keys are scopes, each a scope as the linker holds it: its name the extract's own.</summary>
        private readonly ConcurrentDictionary<ScopeKey, int>[] _scopes = [.. Enumerable.Range(0, Enum.GetValues<Read>().Length).Select(_ => new ConcurrentDictionary<ScopeKey, int>())];
        private int _next;
        private long _characters;

        /// <summary>Each key by its number less one, where the keys are told (<see cref="At"/>): in the order they were numbered.</summary>
        private readonly List<(int Table, object Key)>? _told;

        /// <summary>The keys of a graph; <paramref name="told"/> where each is asked again by its number (<see cref="At"/>).</summary>
        public LinkKeys(bool told = false) => _told = told ? [] : null;

        /// <summary>The key of <paramref name="number"/> as <see cref="Every"/> gives it, a step, of keys that are told.</summary>
        public (int Table, ulong Hash, Func<string>? Text) At(int number)
        {
            var (table, key) = (_told ?? throw new InvalidOperationException("the keys are not told by their numbers"))[number - 1];

            return key switch
            {
                string text => (table, QualifiedName.HashOf(text), () => text),
                QualifiedName name => (table, name.Hash, name.Whole),
                ScopeKey scope => (table, HashOf(scope), null),
                _ => throw new InvalidOperationException($"a key is no {key.GetType()}"),
            };
        }

        /// <summary>The hash of what the scope <paramref name="scope"/> is.</summary>
        public static ulong HashOf(ScopeKey scope) => scope.Closed is { } path ? LinkKeyHash.Under(QualifiedName.HashOf(path), scope.Name.Hash) : scope.Name.Hash;

        /// <summary>
        /// How many characters the texts of every key held come to, each once: what the link keeps for every one made again
        /// from it, which grows with what the findings read - each text a name the tree holds, or one a reference writes - and
        /// never with what a chain of links rebuilt. A key that is a name counts what the name itself holds, its own part,
        /// for the name before it is held by that and counted with it, never by each of its own.
        /// </summary>
        public long Characters => Interlocked.Read(ref _characters);

        public int Of(int table, string text) => Of(table, _texts[table], text, text.Length);

        /// <summary>
        /// Every key numbered so far with the table it is of, its number, the hash of what it is (<see cref="QualifiedName.HashOf(string)"/>)
        /// and its text - none of a scope, whose name and file its hash is of: a walk of them all.
        /// </summary>
        public IEnumerable<(int Table, int Number, ulong Hash, Func<string>? Text)> Every()
        {
            for (var table = 0; table < _texts.Length; table++)
            {
                foreach (var (text, number) in Work.Each(_texts[table]))
                {
                    yield return (table, number, QualifiedName.HashOf(text), () => text);
                }

                foreach (var (name, number) in Work.Each(_names[table]))
                {
                    yield return (table, number, name.Hash, name.Whole);
                }

                foreach (var (scope, number) in Work.Each(_scopes[table]))
                {
                    yield return (table, number, HashOf(scope), null);
                }
            }
        }

        /// <summary>The number of <paramref name="text"/> in <paramref name="table"/> where it has one: none where no read ever numbered it, so nothing read it.</summary>
        public int? Known(int table, string text) => _texts[table].TryGetValue(text, out var number) ? number : null;

        public int Of(int table, QualifiedName name) => Of(table, _names[table], name, name.Held);

        /// <summary>The key of the scope <paramref name="scope"/> itself: its place, the scope it is declared in, whether a receiver alone reaches its members (<see cref="Read.Scope"/>).</summary>
        public int Of(ScopeKey scope) => Of((int)Read.Scope, scope);

        public int Of(int table, ScopeKey scope) => Of(table, _scopes[table], scope, scope.Name.Held);

        /// <summary>The number of <paramref name="key"/> in <paramref name="table"/>, given it where it has none: its characters counted once, by the add that held.</summary>
        private int Of<TKey>(int kind, ConcurrentDictionary<TKey, int> table, TKey key, int characters)
            where TKey : notnull
        {
            if (table.TryGetValue(key, out var number))
            {
                return number;
            }

            if (_told is { } told)
            {
                // Numbered one at a time, so a key's number says its place among those told.
                lock (told)
                {
                    if (!table.TryGetValue(key, out number))
                    {
                        told.Add((kind, key));
                        table[key] = number = told.Count;
                        _characters += characters;
                    }

                    return number;
                }
            }

            number = Interlocked.Increment(ref _next);

            if (table.TryAdd(key, number))
            {
                Interlocked.Add(ref _characters, characters);
                return number;
            }

            return table[key];
        }
    }

    /// <summary>
    /// What the passes a link makes of each file alone (<see cref="OutputOwner.FilePasses"/>) and of each type's dispatches
    /// (<see cref="OutputOwner.Dispatches"/>) read, kept for the next link made from it: each owner's reads, and the owners by
    /// what they read, backwards (<see cref="ReadIndex{THolder}"/>) - so a
    /// link made from it makes again the owners whose reads its change altered, found by a walk up from the keys it altered
    /// alone. An owner that read nothing is held by neither.
    /// </summary>
    /// <param name="Reads">What making each owner's part read, by the owner.</param>
    /// <param name="Indexed">The owners by what they read, backwards, where the link that made it had to have them; null for one made for its lookups alone.</param>
    /// <param name="Built">The types built on a type tests are built on, however many levels up, and those types (<see cref="TestsByType"/>).</param>
    /// <param name="Macros">The macros that write a framework's test, themselves or through those they call, and the sets of candidates between (<see cref="TestsByMacro"/>).</param>
    internal sealed record PassesRead(KeptTable<OutputOwner, KeptReads> Reads, ReadIndex<OutputOwner>? Indexed, KeptReach Built, KeptReach Macros)
    {
        private readonly Lazy<ReadIndex<OutputOwner>> _readers = new(() => Indexed ?? ReadIndex<OutputOwner>.Of(Reads.Pairs.Select(pair => (pair.Key, pair.Value))));

        /// <summary>The owners by what they read, backwards: made as it is first asked where the link was made without (<see cref="LinkMemory.Reads"/>).</summary>
        public ReadIndex<OutputOwner> Readers => _readers.Value;

        /// <summary>What no pass read: what a whole link is made from.</summary>
        public static readonly PassesRead None = new(KeptTable<OutputOwner, KeptReads>.Whole(new Dictionary<OutputOwner, KeptReads>()), ReadIndex<OutputOwner>.Empty, KeptReach.None, KeptReach.None);
    }

    /// <summary>What the keys' join follows of what one file gives the files' join (<see cref="CodeFileJoin.FileOf"/>).</summary>
    /// <param name="Bound">The reads that bind what they read to a type.</param>
    /// <param name="Reads">Each other <c>reads</c> edge not in doubt, as the join names its nodes.</param>
    internal sealed record JoinGiven(ImmutableArray<CodeFileBound> Bound, ImmutableArray<CodeEdge> Reads);

    /// <summary>What a link keeps for the next to be made from it: the tree it read, what each reference found and the findings by what they read, each type's bases after each round, the tables its lookups read, and what its passes of each file read.</summary>
    internal sealed class LinkMemory
    {
        internal LinkMemory(LinkKeys keys, LinkTree tree, KeptTable<string, FileFound> found, IReadOnlyList<BasesFound> rounds, KeptOutput output, LinkTables tables, ReadIndex<(string Path, int At)>? reads, KeptTable<int, ImmutableHashSet<(string Path, int At)>> lasting, PassesRead passes, CodeFileJoin join, KeptTable<string, JoinGiven> joinBound, KeptTable<string, ImmutableSortedSet<string>> joinReaders, KeptSymbols symbols, IReadOnlyList<string> keyNaming, CodeGraphTreeRoot root)
        {
            KeyNaming = keyNaming;
            Root = root;
            Join = join;
            JoinBound = joinBound;
            JoinReaders = joinReaders;
            Symbols = symbols;
            Keys = keys;
            Tree = tree;
            Found = found;
            Rounds = rounds;
            Output = output;
            Tables = tables;
            _reads = reads is null ? new(() => ReadIndex<(string Path, int At)>.Of(Findings)) : new(reads);
            Lasting = lasting;
            Passes = passes;
        }

        /// <summary>
        /// What the passes the link made of each file alone read (<see cref="PassesRead"/>): what a link made from it finds the
        /// owners whose reads its change altered by.
        /// </summary>
        internal PassesRead Passes { get; }

        /// <summary>
        /// The naming policies the link joined a bound document's keys to members' names by, each once, in order
        /// (<see cref="CodebaseGraphShape.NamingOf"/>): a link made from it under others keeps nothing of it but the tree it
        /// read, and is made whole.
        /// </summary>
        internal IReadOnlyList<string> KeyNaming { get; }

        /// <summary>
        /// Where the tree the link read stood on the machine (<see cref="CodeGraphTreeRoot"/>): a link made from it of a tree
        /// standing elsewhere finds again what read it alone (<see cref="Read.TreeRoot"/>).
        /// </summary>
        internal CodeGraphTreeRoot Root { get; }

        /// <summary>The files' join of the tree (<see cref="CodeFileJoin"/>): what a link made from it changes by the paths a change touched alone.</summary>
        internal CodeFileJoin Join { get; }

        /// <summary>What the keys' join follows of what each file's join gave, by its path (<see cref="CodeFileJoin.FileOf"/>, <see cref="JoinGiven"/>).</summary>
        internal KeptTable<string, JoinGiven> JoinBound { get; }

        /// <summary>
        /// The paths of the files whose join gave reads of each node, in ordinal order, by the node's id: what the keys' join of
        /// one node reads (<see cref="OutputOwner.Documents"/>), found by the node alone.
        /// </summary>
        internal KeptTable<string, ImmutableSortedSet<string>> JoinReaders { get; }

        /// <summary>
        /// The node of each id the tree declares, where its first declaration stands (<see cref="KeptSymbols"/>): with each
        /// file's own node's (<see cref="FileTables.Id"/>), what a link made from it names an id one of them wrote by
        /// (<see cref="Held"/>).
        /// </summary>
        internal KeptSymbols Symbols { get; }

        /// <summary>
        /// The id <paramref name="text"/> as the tree it read holds it - a file's own node's, by the file's path
        /// (<see cref="CodeGraphIds.PathOf"/>), else a declared id's, as its first declaration (<see cref="Symbols"/>) names it -
        /// so a link made from it names an id one of them wrote by that very id, and what it keeps of their declarations and
        /// findings shares their ids; none where no file of the tree holds it, an id gone with the change that took out the
        /// last that did.
        /// </summary>
        internal LinkedId? Held(string text)
            => CodeGraphIds.PathOf(text) is { } path ? (Tables.Files.TryGetValue(path, out var file) ? file.Id : null)
                : Symbols.Kept.TryGetValue(text, out var kept) ? Tables.Files[kept.Path].Declarations[kept.At].Linked
                : Tables.Ids[QualifiedName.Of(text)] is { Count: > 0 } parts ? parts[0].Linked
                : null;

        /// <summary>
        /// The findings it keeps, by what they read, backwards (<see cref="ReadIndex{THolder}"/>): what a link made from it finds the
        /// references whose finding read what its change altered by, a walk up from those keys alone. A link made whole for
        /// its lookups alone has none (<see cref="Whole"/>):
        /// it is made of the findings as it is first asked, once.
        /// </summary>
        internal ReadIndex<(string Path, int At)> Reads => _reads.Value;

        private readonly Lazy<ReadIndex<(string Path, int At)>> _reads;

        /// <summary>Whether what its findings read stands backwards: not of a link made for its lookups alone that none was made from.</summary>
        internal bool Indexed => _reads.IsValueCreated;

        /// <summary>What each finding it keeps read, by the reference whose it is: a whole walk of them.</summary>
        internal IEnumerable<((string Path, int At) Slot, KeptReads Reads)> Findings
            => Found.Pairs.SelectMany(file => Enumerable.Range(0, file.Value.Count).SelectMany(at => file.Value.Held(at).Select(finding => ((file.Key, at), finding.Reads))));

        /// <summary>
        /// The bases' references whose findings change after the first round, by how many rounds they hold
        /// (<see cref="FileFound.Rounds"/>): every one holds as many as the link ran at most, so a link made from it that runs
        /// fewer cuts those that hold more alone, and a round past what a reference holds found what its last one did.
        /// </summary>
        internal KeptTable<int, ImmutableHashSet<(string Path, int At)>> Lasting { get; }

        /// <summary>The tree the link read (<see cref="LinkTree"/>): what a link made from it changes by the paths a change touched alone.</summary>
        internal LinkTree Tree { get; }


        /// <summary>The tables the link's lookups read (<see cref="LinkTables"/>): what a link made from it changes by the files a change touched alone.</summary>
        internal LinkTables Tables { get; }

        /// <summary>
        /// What the link answered, kept by what gave it (<see cref="KeptOutput"/>): a link made from it replaces the part of each
        /// owner its change reaches alone; and each set of candidates it held, by id - a link made from it that makes one of them
        /// again holds this one, which what it keeps of this link's findings names.
        /// </summary>
        internal KeptOutput Output { get; }

        internal LinkKeys Keys { get; }

        /// <summary>What each file's references found (<see cref="FileFound"/>), by its path: a file a link made from it found nothing of again is shared, never copied.</summary>
        internal KeptTable<string, FileFound> Found { get; }

        /// <summary>What each round of the bases found (<see cref="BasesFound"/>), the last the bases every other reference was found through.</summary>
        internal IReadOnlyList<BasesFound> Rounds { get; }
    }

    /// <summary>
    /// The tree a link reads, kept from link to link (<see cref="LinkMemory.Tree"/>) and changed by the paths a change touched
    /// alone (<see cref="Linking"/>): every file, in its paths' order; and the tree's directories. Persistent: a link made
    /// from it makes its own anew a step each path it changes, in the depth of each map, and shares every other part with the
    /// one it was made from, which it never changes.
    /// </summary>
    /// <param name="Files">Every file, by its path, in ordinal order.</param>
    /// <param name="Folder">The tree's directories from its root, each with those it holds and its files (<see cref="TreeFolder"/>).</param>
    internal sealed record LinkTree(
        ImmutableSortedDictionary<string, CodeGraphFile> Files,
        TreeFolder Folder)
    {
        /// <summary>The tree of no file: what a whole link is made from.</summary>
        public static readonly LinkTree Empty = new(
            ImmutableSortedDictionary.Create<string, CodeGraphFile>(StringComparer.Ordinal),
            TreeFolder.Empty);
    }

    /// <summary>
    /// What one file, as the link reads it, gives the link's tables: its declarations placed - each by its own file alone -
    /// what the lookups of its own file read of them, and its share of each table every file's lookups read
    /// (<see cref="LinkTables"/>), each key's values in the order the file gave them. Made once for each file a link reads,
    /// and kept by the memory of every link made from that one since (<see cref="LinkMemory.Tables"/>): a file no change
    /// touched is never placed again, and its share is what a change of it takes out of the tables.
    /// </summary>
    /// <param name="file">The file as the link reads it.</param>
    /// <param name="id">The id of the file's own node, as the links write it.</param>
    internal sealed class FileTables(CodeGraphFile file, LinkedId id)
    {
        /// <summary>The file as the link reads it.</summary>
        public CodeGraphFile File { get; } = file;

        /// <summary>The id of the file's own node, as the links write it.</summary>
        public LinkedId Id { get; } = id;

        /// <summary>Its declarations, in its nodes' order.</summary>
        public readonly List<Declaration> Declarations = [];

        /// <summary>Its declarations by id, the first of each.</summary>
        public readonly Dictionary<QualifiedName, Declaration> Owners = [];

        /// <summary>Its declarations at its top - in no node and no scope - by name.</summary>
        public readonly Dictionary<string, List<Declaration>> Top = new(StringComparer.Ordinal);

        /// <summary>The names of the closed scopes it declares.</summary>
        public HashSet<QualifiedName> Closed = [];

        /// <summary>What it declares by each name another file imports it by besides its own; none where it is exported by none.</summary>
        public Dictionary<string, List<Declaration>>? Exported;

        /// <summary>What its closed scopes keep to it, by name: what the repository's step looks up for its own code alone.</summary>
        public Dictionary<string, List<Declaration>>? Kept;

        /// <summary>How long the suffixes its nodes write onto others' names are (<see cref="ExtractNode.SuffixOf"/>), shortest first.</summary>
        public int[] Suffixes = [];

        /// <summary>The most names any one of its nodes is exported by.</summary>
        public int MostExports;

        /// <summary>Its directory, where it says that is a unit of its language's layout (<see cref="FileExtract.FolderUnit"/>).</summary>
        public string? Unit;

        /// <summary>The roots of the layout it declares (<see cref="FileExtract.LayoutRoots"/>), each in the tree.</summary>
        public List<string>? DeclaredRoots;

        /// <summary>The scopes it says hold members reached by a receiver alone (<see cref="ExtractNode.MembersByReceiver"/>).</summary>
        public List<ScopeKey>? ByReceiver;

        /// <summary>Its share of <see cref="LinkTables.Named"/>.</summary>
        public Dictionary<string, List<Declaration>>? Named;

        /// <summary>Its share of <see cref="LinkTables.Folded"/>.</summary>
        public Dictionary<string, List<Declaration>>? Folded;

        /// <summary>Its share of <see cref="LinkTables.Ids"/>.</summary>
        public Dictionary<QualifiedName, List<Declaration>>? Ids;

        /// <summary>Its share of <see cref="LinkTables.ScopeNamed"/>.</summary>
        public Dictionary<(ScopeKey Scope, string Name), List<Declaration>>? ScopeNamed;

        /// <summary>Its share of <see cref="LinkTables.InScope"/>.</summary>
        public Dictionary<ScopeKey, List<Declaration>>? InScope;

        /// <summary>Its share of <see cref="LinkTables.Containers"/>.</summary>
        public Dictionary<QualifiedName, List<Declaration>>? Containers;

        /// <summary>Its share of <see cref="LinkTables.Defined"/>.</summary>
        public Dictionary<QualifiedName, List<Declaration>>? Defined;

        /// <summary>Its share of <see cref="LinkTables.Parted"/>.</summary>
        public Dictionary<QualifiedName, List<Declaration>>? Parted;

        /// <summary>Its share of <see cref="LinkTables.Said"/>: its path, once under each edge its compiler says.</summary>
        public Dictionary<(string From, string To, string Kind), List<string>>? Said;

        /// <summary>Its share of <see cref="LinkTables.DottedNames"/>: each name of a declaration of it that holds a dot - its own, and each it is exported by - once a declaration.</summary>
        public List<string>? Dotted;

        /// <summary>Its share of <see cref="LinkTables.Keys"/>: each key of an assembly's metadata it declares (<see cref="IsMetadataKey"/>), by its name.</summary>
        public Dictionary<string, List<Declaration>>? Keys;

        /// <summary>
        /// Each other key it declares that a file of the tree may see (<see cref="IsKey"/>) - a document's, which the keys' join
        /// binds to what reads the document - in the order it declares them.
        /// </summary>
        public List<Declaration>? DocumentKeys;

        /// <summary>Its share of <see cref="LinkTables.Extensions"/>.</summary>
        public Dictionary<string, List<Declaration>>? Extensions;

        /// <summary>Its share of <see cref="LinkTables.Extending"/>.</summary>
        public Dictionary<string, List<Declaration>>? Extending;

        /// <summary>Its share of <see cref="LinkTables.Templates"/>.</summary>
        public Dictionary<string, List<Declaration>>? Templates;

        /// <summary>Its share of <see cref="LinkTables.TopVariables"/>: its own path, under each global's name.</summary>
        public Dictionary<string, List<string>>? TopVariables;

        /// <summary>Its share of <see cref="LinkTables.FileNamed"/>: its own path, under its name.</summary>
        public Dictionary<string, List<string>>? FileNamed;

        /// <summary>The place among its references of each that names a base (<see cref="IsBase"/>), in their order.</summary>
        public List<int>? BaseAt;

        /// <summary>Its share of <see cref="LinkTables.BaseSlots"/>: each reference that names a base, by its path and place, under the id of the type it is made from.</summary>
        public Dictionary<QualifiedName, List<(string Path, int At)>>? BaseSlots;

        /// <summary>Its share of <see cref="LinkTables.Global"/>.</summary>
        public Dictionary<string, List<(CodeGraphFile File, ExtractImport Import)>>? Global;

        /// <summary>Its share of <see cref="LinkTables.Generated"/>.</summary>
        public Dictionary<string, List<CodeGraphFile>>? Generated;

        /// <summary>Its share of <see cref="LinkTables.OfDirectory"/>.</summary>
        public Dictionary<string, List<(string Directory, CodeGraphFile File, ExtractImport Import)>>? OfDirectory;

        /// <summary>Its share of <see cref="LinkTables.Parents"/>: each scope's parent it says, in the order it says them.</summary>
        public Dictionary<ScopeKey, List<(string Path, ScopeKey? Parent)>>? Parents;

        /// <summary>The address roots it declares, each placed (<see cref="AddressRoot"/>), in the order it declares them: none that climbs out of the tree.</summary>
        public List<AddressRoot>? Roots;

        /// <summary>What its path mappings make of the names the files in its directory, and below it, import (<see cref="FileExtract.PathMappings"/>), where it has any.</summary>
        public PathMappings? Mappings;

        /// <summary>Whether a root it declares is the files' in its directory, and below it, alone (<see cref="ExtractAddressRoot.Local"/>), as a page's import map's are.</summary>
        public bool LocalRoots;

        /// <summary>What the package it is the manifest of gives the names of its own the files in its directory, and below it, import (<see cref="FileExtract.OwnNames"/>), where it is one's: made once, as <see cref="AddressRoot.Exports"/> are.</summary>
        public PackageExports? OwnNames;

        /// <summary>
        /// Each way it says what names the files in its directory, and below it, import mean, by the end it is put in the tree of
        /// the files that map names under (<see cref="LinkTables.MappingFiles"/>): by its path mappings, by a root that is those files'
        /// alone, as the manifest of their package.
        /// </summary>
        public IEnumerable<string> MapsBy
        {
            get
            {
                if (Mappings is not null)
                {
                    yield return ByMappings;
                }

                if (LocalRoots)
                {
                    yield return ByLocalRoots;
                }

                if (OwnNames is not null)
                {
                    yield return ByManifest;
                }
            }
        }

        /// <summary>The end of the names a file with path mappings is put in the tree of the files that map names by: no directory's name, as each of the three.</summary>
        public const string ByMappings = "/mappings";

        /// <summary>The end of the names a file with local roots is put there by.</summary>
        public const string ByLocalRoots = "/local-roots";

        /// <summary>The end of the names a package's manifest is put there by.</summary>
        public const string ByManifest = "/manifest";

        /// <summary>What the file at <paramref name="path"/> is put in the tree of the files that map names by, for <paramref name="way"/>, one of its ways (<see cref="MapsBy"/>): each name of its directory, then the way.</summary>
        public static string[] MappingNames(string path, string way) => [.. CodeGraphIds.DirectoryOf(path).Split('/', StringSplitOptions.RemoveEmptyEntries), way];

        /// <summary>The project it is (<see cref="CodeProjectsSeen.Of"/>), where it is one.</summary>
        public CodeProject? Project;

        /// <summary>Whether it says what the projects compile against is not seen (<see cref="CodeProjectsSeen.Of"/>).</summary>
        public bool ProjectsUntold;

        /// <summary>Puts <paramref name="value"/> in a file's share <paramref name="into"/> under <paramref name="key"/>, after what it holds there.</summary>
        public static void Share<TKey, TValue>(ref Dictionary<TKey, List<TValue>>? into, TKey key, TValue value)
            where TKey : notnull
        {
            into ??= [];

            if (!into.TryGetValue(key, out var values))
            {
                into[key] = values = [];
            }

            values.Add(value);
        }
    }

    /// <summary>The node of one declared id a link keeps: where its first declaration stands, and the files that declare it.</summary>
    /// <param name="Path">The path of the file of its first declaration, the files in their paths' order.</param>
    /// <param name="At">The first declaration's place among its file's (<see cref="Declaration.At"/>).</param>
    /// <param name="Paths">Every file that declares it, once each, in ordinal order of their paths.</param>
    internal sealed record KeptSymbol(string Path, int At, ImmutableList<string> Paths);

    /// <summary>
    /// The node of each id the tree declares, as a link keeps it from link to link: each where its first declaration stands -
    /// its file's path, then its place among that file's declarations - so they are in the order the links list them in, with
    /// the files that declare it. Persistent: a link made again makes again the nodes of the ids the files its change touched
    /// held or hold, each file put in or taken out of an id's files alone, and shares every other.
    /// </summary>
    /// <param name="Declared">Each id's node, by where its first declaration stands (<see cref="Order"/>).</param>
    /// <param name="Kept">Each id's place and files, by the id's text.</param>
    /// <param name="Schemes">How many of the ids are of each scheme (<see cref="CodeGraphIds.Scheme"/>), by scheme in ordinal order (<see cref="KeptCounts"/>).</param>
    internal sealed record KeptSymbols(ImmutableSortedDictionary<(string Path, int At), CodeGraphSymbol> Declared, ImmutableDictionary<string, KeptSymbol> Kept, ImmutableSortedDictionary<string, int> Schemes)
    {
        /// <summary>The order of the places declarations stand at: by their file's path, ordinal, then by their place in it.</summary>
        public static IComparer<(string Path, int At)> Order { get; } = Comparer<(string Path, int At)>.Create(static (one, other) => string.CompareOrdinal(one.Path, other.Path) is var byPath and not 0 ? byPath : one.At.CompareTo(other.At));

        /// <summary>No id's node.</summary>
        public static KeptSymbols Empty { get; } = new(ImmutableSortedDictionary.Create<(string Path, int At), CodeGraphSymbol>(Order), ImmutableDictionary.Create<string, KeptSymbol>(StringComparer.Ordinal), KeptCounts.None);
    }

    /// <summary>
    /// Every node a link holds, as <see cref="CodeGraphLinked.Symbols"/> lists them, read from what the link keeps as they
    /// are gone through: each file's, in their paths' order, with the names the join knows it by (<see cref="CodeFileJoin.NamesOf"/>);
    /// each set of files the output holds, then each set of candidates, then each declaration only generated code declares, by id;
    /// then each declared id's (<see cref="KeptSymbols"/>). Never a list made again of every node a link.
    /// </summary>
    internal sealed class LinkedSymbols(ImmutableSortedDictionary<string, CodeGraphFile> files, LinkTables tables, CodeFileJoin join, ILinkSets output, KeptSymbols declared) : IReadOnlyCollection<CodeGraphSymbol>
    {
        /// <summary>What the link answered beside its nodes, where it is kept in memory.</summary>
        /// <exception cref="InvalidOperationException">It is a link that is written alone.</exception>
        public KeptOutput Output => output as KeptOutput ?? throw new InvalidOperationException("a link that is written keeps no output");

        /// <inheritdoc/>
        public int Count => files.Count + output.Files.Count + output.Sets.Count + output.Generated.Count + declared.Declared.Count;

        /// <summary>
        /// The node of id <paramref name="id"/>, as going through them makes it, read by its id alone - a step in the depth of
        /// a map: a file's by its path, a set's and a generated member's by its id, a declared id's where its first declaration
        /// stands; none where the link holds none.
        /// </summary>
        public CodeGraphSymbol? Of(string id)
        {
            if (CodeGraphIds.PathOf(id) is { } path)
            {
                return files.ContainsKey(path) ? new CodeGraphSymbol(tables.Files[path].Id.Text, CodeNodeKinds.File, [path]) { Names = join.NamesOf(path) } : null;
            }

            if (output.Files.TryGetValue(id, out var set))
            {
                return new CodeGraphSymbol(id, CodeNodeKinds.Files, []) { Set = set };
            }

            if (output.Sets.ContainsKey(id))
            {
                return new CodeGraphSymbol(id, CodeNodeKinds.Candidates, []);
            }

            if (output.Generated.Contains(id))
            {
                return new CodeGraphSymbol(id, CodeNodeKinds.Generated, []);
            }

            // A link of a part keeps no node of a declared id: it is made of what declares it where it is asked.
            return declared.Kept.TryGetValue(id, out var kept) ? declared.Declared[(kept.Path, kept.At)]
                : tables.Ids[QualifiedName.Of(id)] is { Count: > 0 } parts ? new CodeGraphSymbol(parts[0].Text, parts[0].Node.Kind, [.. parts.Select(part => part.File.Path).Distinct(StringComparer.Ordinal)])
                : null;
        }

        /// <summary>Whose the node of id <paramref name="id"/> is, by the one rule of it (<see cref="LinkOwner.Of(CodeGraphSymbol)"/>); null where the link holds none, which is part of no owner.</summary>
        public LinkOwner? OwnerOf(string id) => Of(id) is { } node ? LinkOwner.Of(node) : null;

        /// <summary>Every owner, each once: each file, then each node that is its own, both in ordinal order.</summary>
        public IEnumerable<LinkOwner> Owners()
            => files.Keys.Select(path => new LinkOwner(true, path))
                .Concat(this.Select(LinkOwner.Of).Where(owner => !owner.OfFile).OrderBy(owner => owner.Name, StringComparer.Ordinal));

        /// <summary>The nodes that are <paramref name="owner"/>'s, by id in ordinal order: read of its own file's declarations alone.</summary>
        public IReadOnlyList<CodeGraphSymbol> NodesOf(LinkOwner owner)
        {
            IEnumerable<string> ids = !owner.OfFile ? [owner.Name]
                : files.ContainsKey(owner.Name) ? [tables.Files[owner.Name].Id.Text, .. (tables.Files[owner.Name].Ids?.Keys ?? Enumerable.Empty<QualifiedName>()).Select(id => id.Whole())]
                : [];
            return [.. Work.Each(ids.Distinct(StringComparer.Ordinal)).Select(Of).OfType<CodeGraphSymbol>().Where(node => LinkOwner.Of(node) == owner).OrderBy(node => node.Id, StringComparer.Ordinal)];
        }

        /// <inheritdoc/>
        public IEnumerator<CodeGraphSymbol> GetEnumerator()
        {
            foreach (var path in files.Keys)
            {
                yield return new CodeGraphSymbol(tables.Files[path].Id.Text, CodeNodeKinds.File, [path]) { Names = join.NamesOf(path) };
            }

            foreach (var (id, set) in output.Files)
            {
                yield return new CodeGraphSymbol(id, CodeNodeKinds.Files, []) { Set = set };
            }

            foreach (var set in output.Sets.Values)
            {
                yield return new CodeGraphSymbol(set.Id, CodeNodeKinds.Candidates, []);
            }

            foreach (var id in output.Generated)
            {
                yield return new CodeGraphSymbol(id, CodeNodeKinds.Generated, []);
            }

            foreach (var symbol in declared.Declared.Values)
            {
                yield return symbol;
            }
        }

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// Names parted at their dots, each a place of the trie, with how many names held run through it and end at it: kept from
    /// link to link in the tables (<see cref="LinkTables.QualifiedNames"/>, <see cref="LinkTables.DottedNames"/>) and changed
    /// by the names of the files a change touched alone. Persistent: a name put in or taken out makes its own places along
    /// the name anew, a step a name, and shares every other with the trie it was made from, which it never changes; a place
    /// no name runs through any more is gone, so the trie holds what one made of the names it holds now would.
    /// </summary>
    internal sealed class NameTrie
    {
        private static readonly ImmutableDictionary<string, NameTrie> NoNext = ImmutableDictionary.Create<string, NameTrie>(StringComparer.Ordinal);

        private NameTrie(ImmutableDictionary<string, NameTrie> next, int through, int ends, QualifiedName? ended)
        {
            Next = next;
            Through = through;
            Ends = ends;
            Ended = ended;
        }

        /// <summary>The trie of no name.</summary>
        public static NameTrie Empty { get; } = new(NoNext, 0, 0, null);

        /// <summary>The places one name further, by that name.</summary>
        public ImmutableDictionary<string, NameTrie> Next { get; }

        /// <summary>How many names held run through it or end at it.</summary>
        public int Through { get; }

        /// <summary>How many names held end at it.</summary>
        public int Ends { get; }

        /// <summary>Whether some name held is the names walked here.</summary>
        public bool Named => Ends > 0;

        /// <summary>The qualified name the names walked here write, where a qualified name held ends here; none where none does.</summary>
        public QualifiedName? Ended { get; }

        /// <summary>The trie with each of <paramref name="names"/> put in once more, or - where <paramref name="by"/> is -1 - taken out once.</summary>
        /// <exception cref="InvalidOperationException">A name is taken out more often than it was put in (<see cref="KeptCounts.Moved"/>).</exception>
        public NameTrie With(IEnumerable<string> names, int by)
        {
            var trie = this;

            foreach (var name in names)
            {
                trie = trie.With(name, by, null);
            }

            return trie;
        }

        /// <summary>The trie with each of <paramref name="names"/> put in once more, or taken out once, each the qualified name ending at its place.</summary>
        /// <exception cref="InvalidOperationException">A name is taken out more often than it was put in (<see cref="KeptCounts.Moved"/>).</exception>
        public NameTrie With(IEnumerable<QualifiedName> names, int by)
        {
            var trie = this;

            foreach (var name in names)
            {
                trie = trie.With(name.Whole(), by, name);
            }

            return trie;
        }

        /// <summary>
        /// The trie with <paramref name="name"/> put in or taken out: the places along its parts made anew from the last up,
        /// each other shared; how many names end at a place and run through it moved by the one count rule.
        /// </summary>
        /// <exception cref="InvalidOperationException">The name is taken out more often than it was put in (<see cref="KeptCounts.Moved"/>).</exception>
        private NameTrie With(string name, int by, QualifiedName? qualified)
        {
            var parts = name.Split('.');
            var path = new NameTrie[parts.Length + 1];
            path[0] = this;

            for (var at = 0; at < parts.Length; at++)
            {
                Work.Step();
                path[at + 1] = path[at].Next.TryGetValue(parts[at], out var next) ? next : Empty;
            }

            var last = path[parts.Length];
            var ends = KeptCounts.Moved(name, last.Ends, by);
            var made = new NameTrie(last.Next, KeptCounts.Moved(name, last.Through, by), ends, ends == 0 ? null : last.Ended ?? qualified);

            for (var at = parts.Length - 1; at >= 0; at--)
            {
                var above = path[at];
                made = new NameTrie(made.Through == 0 ? above.Next.Remove(parts[at]) : above.Next.SetItem(parts[at], made), KeptCounts.Moved(name, above.Through, by), above.Ends, above.Ended);
            }

            return made;
        }
    }

    /// <summary>
    /// The tables a link's lookups read, kept from link to link (<see cref="LinkMemory.Tables"/>) and changed by the files a
    /// change touched alone (<see cref="Changed"/>): each file's own (<see cref="FileTables"/>), and each table every file
    /// shares, its values each file's together in the files' paths' order - as the whole making of every file in that order
    /// lays them (<see cref="Whole"/>) - so a link made again reads what the whole link of the same files would. Persistent:
    /// two links made from one memory change their own tables, and neither the memory's.
    /// </summary>
    internal sealed class LinkTables
    {
        /// <summary>Each file's own, by its path.</summary>
        public required KeptTable<string, FileTables> Files { get; init; }

        /// <summary>The declarations any file sees, by each name the repository's step looks a declaration up by: its own and its selectors.</summary>
        public required KeptLists<string, Declaration> Named { get; init; }

        /// <summary>
        /// Those of <see cref="Named"/> whose reading compares their names by a fold - an MSBuild property's, in any case - by what
        /// every fold makes of their names alike (<see cref="NameCase.Key"/>): what a key qualifier finds them by in any spelling
        /// their reading takes for theirs, each compared then by its own reading's rule (<see cref="Folding"/>).
        /// </summary>
        public required KeptLists<string, Declaration> Folded { get; init; }

        /// <summary>The declarations of each id: a type of several, one for each part.</summary>
        public required KeptLists<QualifiedName, Declaration> Ids { get; init; }

        /// <summary>What each scope declares, by name.</summary>
        public required KeptLists<(ScopeKey Scope, string Name), Declaration> ScopeNamed { get; init; }

        /// <summary>What each scope declares.</summary>
        public required KeptLists<ScopeKey, Declaration> InScope { get; init; }

        /// <summary>The types and scopes of each qualified name.</summary>
        public required KeptLists<QualifiedName, Declaration> Containers { get; init; }

        /// <summary>
        /// Every type's and scope's qualified name (<see cref="Containers"/>) parted at its dots, once a container: what a chain of
        /// names is walked down, a name a step, to the containers of the name it writes - changed by the containers of each
        /// file a change touched alone.
        /// </summary>
        public required NameTrie QualifiedNames { get; init; }

        /// <summary>
        /// Every declaration's name that holds a dot - its own, and each it is exported by - parted at its dots, once a
        /// declaration: whether some declaration is named as a chain of names writes - changed by the declarations of each
        /// file a change touched alone.
        /// </summary>
        public required NameTrie DottedNames { get; init; }

        /// <summary>The declarations with a body - no prototype (<see cref="ExtractNode.Prototype"/>) - of each qualified name: what a prototype of it declares.</summary>
        public required KeptLists<QualifiedName, Declaration> Defined { get; init; }

        /// <summary>The declarations that say they are parts (<see cref="ExtractNode.Part"/>) of each qualified name, whatever their language: the parts of one name are one declaration.</summary>
        public required KeptLists<QualifiedName, Declaration> Parted { get; init; }

        /// <summary>
        /// The files whose compiler says each edge (<see cref="FileExtract.SaidEdges"/>), by its ends and its kind, in their paths'
        /// order: the first is the file whose part of the link makes it, at its line, however many say it.
        /// </summary>
        public required KeptLists<(string From, string To, string Kind), string> Said { get; init; }

        /// <summary>
        /// Each key of an assembly's metadata (<see cref="IsMetadataKey"/>), by its name, the files in their paths' order: what
        /// a string of that name in a file below its project's folder is joined to (<see cref="Linking"/>'s keys pass).
        /// </summary>
        public required KeptLists<string, Declaration> Keys { get; init; }

        /// <summary>The qualified names of every type and scope, by the run of a name's characters each ends with, in the order of their text.</summary>
        public required KeptLists<string, QualifiedName> Trailing { get; init; }

        /// <summary>The members declared to extend a type, by name.</summary>
        public required KeptLists<string, Declaration> Extensions { get; init; }

        /// <summary>The members declared to extend a type, by the type's own name.</summary>
        public required KeptLists<string, Declaration> Extending { get; init; }

        /// <summary>The declarations that name a file their template, by that file's path.</summary>
        public required KeptLists<string, Declaration> Templates { get; init; }

        /// <summary>The paths of the files, by their names.</summary>
        public required KeptLists<string, string> FileNamed { get; init; }

        /// <summary>The paths of the files whose functions name a variable of a file's top as a global, by its name.</summary>
        public required KeptLists<string, string> TopVariables { get; init; }

        /// <summary>
        /// The references that name a base, each by its file's path and its place among the file's references, by the id of
        /// the type each is made from: what a type's bases in a round are made of, in the order a whole link meets them.
        /// </summary>
        public required KeptLists<QualifiedName, (string Path, int At)> BaseSlots { get; init; }

        /// <summary>What every file of a language imports, by the language, each with the file that says it.</summary>
        public required KeptLists<string, (CodeGraphFile File, ExtractImport Import)> Global { get; init; }

        /// <summary>The files that generate code of a language, by the language.</summary>
        public required KeptLists<string, CodeGraphFile> Generated { get; init; }

        /// <summary>The imports a file makes for every file under its directory, by its language, each with that directory and the file.</summary>
        public required KeptLists<string, (string Directory, CodeGraphFile File, ExtractImport Import)> OfDirectory { get; init; }

        /// <summary>The parents each scope is said to have, by the scope, each with the file that says it: the first is its parent.</summary>
        public required KeptLists<ScopeKey, (string Path, ScopeKey? Parent)> Parents { get; init; }

        /// <summary>The directories that are units of their language's layout.</summary>
        public required KeptCounts<string> Units { get; init; }

        /// <summary>Each directory with how many units stand right below it: the units its own being a unit makes outermost or not.</summary>
        public required KeptCounts<string> UnitsBelow { get; init; }

        /// <summary>
        /// The roots of the layout, in ordinal order (<see cref="Linking.LayoutRoots"/>): the directory each outermost unit stands
        /// in - a unit whose own directory is no unit, the tree's root's own unit standing in none - counted once for each such
        /// unit, and each root a project file declares, once for each time it does; laid as units and declared roots come and
        /// go (<see cref="Laid"/>), a whole link's a file at a time from none, never made of every unit.
        /// </summary>
        public required KeptCounts<string> LayoutRoots { get; init; }

        /// <summary>The scopes that hold members reached by a receiver alone.</summary>
        public required KeptCounts<ScopeKey> ByReceiver { get; init; }

        /// <summary>How long the suffixes nodes write onto others' names are, shortest first.</summary>
        public required KeptCounts<int> Suffixes { get; init; }

        /// <summary>The most names a node of each file is exported by: the greatest is the tree's.</summary>
        public required KeptCounts<int> Exports { get; init; }

        /// <summary>The whole address roots that are every file's, by the address each is, in their order (<see cref="AddressRoot.ByOrder"/>): an address is looked up among them, never held against each.</summary>
        public required KeptLists<string, AddressRoot> WholeRoots { get; init; }

        /// <summary>
        /// The roots that are a file's own address (<see cref="AddressRoot.Own"/>), by that file, in their order: what a
        /// reference of that file is read from. A root another file declares of it - an import map's name that is an absolute
        /// address, say - is none.
        /// </summary>
        public required KeptLists<string, AddressRoot> OwnRoots { get; init; }

        /// <summary>
        /// The roots of every file that are prefixes, by the characters of each prefix (<see cref="AddressRoot.Named"/>): each root's key
        /// (<see cref="AddressRoot.Key"/>) where its prefix ends, so the prefixes an address begins with are found a step a
        /// character of the address (<see cref="KeptPrefixes.Along"/>), however many the tree holds.
        /// </summary>
        public required KeptPrefixes PrefixRoots { get; init; }

        /// <summary>The roots that are prefixes, every file's and the local ones, by their keys (<see cref="AddressRoot.Key"/>).</summary>
        public required KeptTable<string, AddressRoot> PrefixRootOf { get; init; }

        /// <summary>
        /// The whole roots that are one directory's files' alone (<see cref="AddressRoot.Under"/>), by that directory and the address
        /// each is, in their order: a name is asked of the directories over the file that imports it, each a step, and never of a
        /// root of another, however many folders map the name.
        /// </summary>
        public required KeptLists<(string Under, string Address), AddressRoot> LocalWholeRoots { get; init; }

        /// <summary>The prefixes that are one directory's files' alone, as <see cref="PrefixRoots"/> keeps the rest, their directory the first name of each (<see cref="AddressRoot.NamedUnder"/>): those a name begins with are found, for one directory, a step a character of it.</summary>
        public required KeptPrefixes LocalPrefixRoots { get; init; }

        /// <summary>The address of every whole root that is every file's as a tree of its segments (<see cref="AddressPlaces"/>).</summary>
        public required AddressPlaces Places { get; init; }

        /// <summary>
        /// The path of each file that maps names, a package's manifest among them, by the names of the directory it stands in and
        /// then each way it maps them (<see cref="FileTables.MapsBy"/>, <see cref="FileTables.MappingNames"/>): what is over a file is
        /// found a step a directory it is in (<see cref="Linking.MappedOver"/>), however many the tree holds, and however many pages
        /// with an import map one directory does.
        /// </summary>
        public required KeptPrefixes MappingFiles { get; init; }

        /// <summary>Every project (<see cref="FileTables.Project"/>) by the folder its file stands in, in their paths' order.</summary>
        public required KeptLists<string, CodeProject> ProjectsIn { get; init; }

        /// <summary>Every project by its file's name, in their paths' order: what a project's reference names.</summary>
        public required KeptLists<string, CodeProject> ProjectsNamed { get; init; }

        /// <summary>How many files say what the projects compile against is not seen (<see cref="FileTables.ProjectsUntold"/>).</summary>
        public required int ProjectsUntold { get; init; }

        /// <summary>How many projects run a generator no table names (<see cref="CodeProject.Generated"/>).</summary>
        public required int ProjectsGenerating { get; init; }

        /// <summary>How many declarations the files hold together.</summary>
        public required long Declared { get; init; }

        /// <summary>The projects as the tables hold them (<see cref="CodeProjectsSeen"/>): read from them alone, never from every file.</summary>
        public CodeProjectsSeen ProjectsSeen() => new(ProjectsIn, ProjectsNamed, ProjectsUntold > 0, ProjectsGenerating > 0);

        /// <summary>The qualified name of each container <paramref name="file"/> declares, once a container (<see cref="FileTables.Containers"/>).</summary>
        private static IEnumerable<QualifiedName> ContainerNames(FileTables file)
            => file.Containers is null ? [] : file.Containers.SelectMany(pair => pair.Value.Select(_ => pair.Key));

        /// <summary>The tables of <paramref name="files"/>, every file of a tree in their paths' order: a step each value they give.</summary>
        public static LinkTables Whole(IReadOnlyList<FileTables> files)
        {
            var containers = Gathered(files, file => file.Containers);
            var trailing = new Dictionary<string, List<QualifiedName>>(StringComparer.Ordinal);

            foreach (var qualified in containers.Keys.Order(ByText))
            {
                Add(trailing, CodeGraphLinker.Trailing(qualified.Whole()), qualified);
            }

            // The roots, each kept in the tables that hold its kind: the whole by their address, a file's own also by the file, in their order.
            var (wholeRoots, ownRoots, places) = (new Dictionary<string, List<AddressRoot>>(StringComparer.Ordinal), new Dictionary<string, List<AddressRoot>>(StringComparer.Ordinal), AddressPlaces.Empty.ToBuilder());
            var localPrefixRoots = KeptPrefixes.Empty.ToBuilder();
            var roots = files.SelectMany(file => file.Roots ?? []).Order(AddressRoot.ByOrder).ToList();

            foreach (var root in roots.Where(root => root.Whole && root.Under is null))
            {
                Add(wholeRoots, root.Prefix, root);
                places.Put(root);

                if (root.Own)
                {
                    Add(ownRoots, root.Path, root);
                }
            }

            var (prefixRoots, prefixRootOf) = (KeptPrefixes.Empty.ToBuilder(), new Dictionary<string, AddressRoot>(StringComparer.Ordinal));

            foreach (var root in roots.Where(root => !root.Whole))
            {
                if (root.Under is { } under)
                {
                    localPrefixRoots.Put(root.NamedUnder(under), root.Key, static _ => { });
                }
                else
                {
                    prefixRoots.Put(root.Named, root.Key, static _ => { });
                }

                prefixRootOf.Add(root.Key, root);
            }

            var localWholeRoots = roots.Where(root => root is { Whole: true, Under: not null }).GroupBy(root => (Under: root.Under!, Address: root.Prefix)).ToDictionary(group => group.Key, group => group.ToList());

            var mappingFiles = KeptPrefixes.Empty.ToBuilder();

            foreach (var file in files)
            {
                foreach (var way in file.MapsBy)
                {
                    mappingFiles.Put(FileTables.MappingNames(file.File.Path, way), file.File.Path, static _ => { });
                }
            }

            var (qualifiedNames, dottedNames) = (NameTrie.Empty, NameTrie.Empty);

            foreach (var file in files)
            {
                qualifiedNames = qualifiedNames.With(ContainerNames(file), 1);
                dottedNames = dottedNames.With(file.Dotted ?? [], 1);
            }

            // The units and the roots of the layout, made by what a link made again changes them by (Laid): each file's unit put
            // in, and its declared roots, a file at a time.
            var (units, unitsBelow, layoutRoots) = (
                KeptCounts<string>.Whole([], StringComparer.Ordinal).ToBuilder(),
                KeptCounts<string>.Whole([], StringComparer.Ordinal).ToBuilder(),
                KeptCounts<string>.Whole([], StringComparer.Ordinal, StringComparer.Ordinal).ToBuilder());

            foreach (var file in files)
            {
                Laid(units, unitsBelow, layoutRoots, was: null, now: file);
            }

            return new LinkTables
            {
                Files = KeptTable<string, FileTables>.Whole(files.ToDictionary(file => file.File.Path, StringComparer.Ordinal), StringComparer.Ordinal),
                QualifiedNames = qualifiedNames,
                DottedNames = dottedNames,
                Named = Kept(files, file => file.Named, StringComparer.Ordinal),
                Folded = Kept(files, file => file.Folded, StringComparer.Ordinal),
                Ids = Kept(files, file => file.Ids),
                ScopeNamed = Kept(files, file => file.ScopeNamed),
                InScope = Kept(files, file => file.InScope),
                Containers = KeptLists<QualifiedName, Declaration>.Whole(containers),
                Defined = Kept(files, file => file.Defined),
                Parted = Kept(files, file => file.Parted),
                Said = Kept(files, file => file.Said),
                Keys = Kept(files, file => file.Keys, StringComparer.Ordinal),
                Trailing = KeptLists<string, QualifiedName>.Whole(trailing, StringComparer.Ordinal),
                Extensions = Kept(files, file => file.Extensions, StringComparer.Ordinal),
                Extending = Kept(files, file => file.Extending, StringComparer.Ordinal),
                Templates = Kept(files, file => file.Templates, StringComparer.Ordinal),
                FileNamed = Kept(files, file => file.FileNamed, StringComparer.Ordinal),
                TopVariables = Kept(files, file => file.TopVariables, StringComparer.Ordinal),
                BaseSlots = Kept(files, file => file.BaseSlots),
                Global = Kept(files, file => file.Global, StringComparer.Ordinal),
                Generated = Kept(files, file => file.Generated, StringComparer.Ordinal),
                OfDirectory = Kept(files, file => file.OfDirectory, StringComparer.Ordinal),
                Parents = Kept(files, file => file.Parents),
                Units = units.ToImmutable(),
                UnitsBelow = unitsBelow.ToImmutable(),
                LayoutRoots = layoutRoots.ToImmutable(),
                ByReceiver = KeptCounts<ScopeKey>.Whole(files.SelectMany(file => file.ByReceiver ?? [])),
                Suffixes = KeptCounts<int>.Whole(files.SelectMany(file => file.Suffixes), order: Comparer<int>.Default),
                Exports = KeptCounts<int>.Whole(files.SelectMany(ExportsOf), order: Comparer<int>.Default),
                WholeRoots = KeptLists<string, AddressRoot>.Whole(wholeRoots, StringComparer.Ordinal),
                OwnRoots = KeptLists<string, AddressRoot>.Whole(ownRoots, StringComparer.Ordinal),
                PrefixRoots = prefixRoots.ToImmutable(),
                LocalWholeRoots = KeptLists<(string Under, string Address), AddressRoot>.Whole(localWholeRoots),
                LocalPrefixRoots = localPrefixRoots.ToImmutable(),
                PrefixRootOf = KeptTable<string, AddressRoot>.Whole(prefixRootOf, StringComparer.Ordinal),
                MappingFiles = mappingFiles.ToImmutable(),
                Places = places.ToImmutable(),
                ProjectsIn = KeptLists<string, CodeProject>.Whole(files.Where(file => file.Project is not null).GroupBy(file => file.Project!.Folder, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Select(file => file.Project!).ToList(), StringComparer.Ordinal), StringComparer.Ordinal),
                ProjectsNamed = KeptLists<string, CodeProject>.Whole(files.Where(file => file.Project is not null).GroupBy(file => CodeGraphIds.FileName(file.File.Path), StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Select(file => file.Project!).ToList(), StringComparer.Ordinal), StringComparer.Ordinal),
                Declared = files.Sum(file => (long)file.Declarations.Count),
                ProjectsUntold = files.Count(file => file.ProjectsUntold),
                ProjectsGenerating = files.Count(file => file.Project is { Generated: true }),
            };
        }

        /// <summary>
        /// These tables with each of <paramref name="changes"/> made: what the file a change touched gave them before taken
        /// out, what it gives now put in - a step each value of the two - and the names of the types and scopes come or gone
        /// with them put in or taken out of <see cref="Trailing"/>. Never these tables changed: the tables made are new ones,
        /// sharing all these hold that no change touched.
        /// </summary>
        /// <param name="changes">Each file a change touched: what it gave before, none where it came; what it gives now, none where it went.</param>
        public LinkTables Changed(IReadOnlyList<(FileTables? Was, FileTables? Now)> changes)
        {
            var (files, named, folded, ids, scopeNamed, inScope, containers, trailing) = (Files.ToBuilder(), Named.ToBuilder(), Folded.ToBuilder(), Ids.ToBuilder(), ScopeNamed.ToBuilder(), InScope.ToBuilder(), Containers.ToBuilder(), Trailing.ToBuilder());
            var (extensions, extending, templates, fileNamed, global, generated, ofDirectory) = (Extensions.ToBuilder(), Extending.ToBuilder(), Templates.ToBuilder(), FileNamed.ToBuilder(), Global.ToBuilder(), Generated.ToBuilder(), OfDirectory.ToBuilder());
            var topVariables = TopVariables.ToBuilder();
            var (baseSlots, defined, said, parted, keys) = (BaseSlots.ToBuilder(), Defined.ToBuilder(), Said.ToBuilder(), Parted.ToBuilder(), Keys.ToBuilder());
            var (qualifiedNames, dottedNames) = (QualifiedNames, DottedNames);
            var (parents, units, unitsBelow, layoutRoots, byReceiver, suffixes, exports) = (Parents.ToBuilder(), Units.ToBuilder(), UnitsBelow.ToBuilder(), LayoutRoots.ToBuilder(), ByReceiver.ToBuilder(), Suffixes.ToBuilder(), Exports.ToBuilder());
            var (wholeRoots, ownRoots, prefixRoots, prefixRootOf, places) = (WholeRoots.ToBuilder(), OwnRoots.ToBuilder(), PrefixRoots.ToBuilder(), PrefixRootOf.ToBuilder(), Places.ToBuilder());
            var (localWholeRoots, localPrefixRoots, mappingFiles) = (LocalWholeRoots.ToBuilder(), LocalPrefixRoots.ToBuilder(), MappingFiles.ToBuilder());
            var (projectsIn, projectsNamed, projectsUntold, projectsGenerating) = (ProjectsIn.ToBuilder(), ProjectsNamed.ToBuilder(), ProjectsUntold, ProjectsGenerating);
            var touched = new HashSet<QualifiedName>();

            foreach (var (was, now) in changes)
            {
                var path = (now ?? was)!.File.Path;

                // The project the file was taken out where it stands, the one it is put in, at its place by its path.
                foreach (var (project, by) in (ReadOnlySpan<(CodeProject?, int)>)[(was?.Project, -1), (now?.Project, 1)])
                {
                    if (project is not null)
                    {
                        projectsIn.Replace(project.Folder, path, by > 0 ? [project] : [], static held => held.Path);
                        projectsNamed.Replace(CodeGraphIds.FileName(path), path, by > 0 ? [project] : [], static held => held.Path);
                        projectsGenerating = KeptCounts.Moved(nameof(ProjectsGenerating), projectsGenerating, project.Generated ? by : 0);
                    }
                }

                // What the file said taken out before what it says now is put in, as every count a link keeps moves.
                projectsUntold = KeptCounts.Moved(nameof(ProjectsUntold), KeptCounts.Moved(nameof(ProjectsUntold), projectsUntold, was?.ProjectsUntold == true ? -1 : 0), now?.ProjectsUntold == true ? 1 : 0);

                // Each root the file declared taken out of the tables of its kind, each it declares now put in, at its place.
                foreach (var root in was?.Roots ?? [])
                {
                    if (root is { Whole: true, Under: { } over })
                    {
                        localWholeRoots.Remove((over, root.Prefix), root, AddressRoot.ByOrder);
                    }
                    else if (root.Whole)
                    {
                        wholeRoots.Remove(root.Prefix, root, AddressRoot.ByOrder);
                        places.Take(root);

                        if (root.Own)
                        {
                            ownRoots.Remove(root.Path, root, AddressRoot.ByOrder);
                        }
                    }
                    else
                    {
                        if (root.Under is { } under)
                        {
                            localPrefixRoots.Take(root.NamedUnder(under), root.Key, static _ => { });
                        }
                        else
                        {
                            prefixRoots.Take(root.Named, root.Key, static _ => { });
                        }

                        prefixRootOf.Remove(root.Key);
                    }
                }

                foreach (var root in now?.Roots ?? [])
                {
                    if (root is { Whole: true, Under: { } over })
                    {
                        localWholeRoots.Insert((over, root.Prefix), root, AddressRoot.ByOrder);
                    }
                    else if (root.Whole)
                    {
                        wholeRoots.Insert(root.Prefix, root, AddressRoot.ByOrder);
                        places.Put(root);

                        if (root.Own)
                        {
                            ownRoots.Insert(root.Path, root, AddressRoot.ByOrder);
                        }
                    }
                    else
                    {
                        if (root.Under is { } under)
                        {
                            localPrefixRoots.Put(root.NamedUnder(under), root.Key, static _ => { });
                        }
                        else
                        {
                            prefixRoots.Put(root.Named, root.Key, static _ => { });
                        }

                        prefixRootOf.Set(root.Key, root);
                    }
                }

                // A file stands among those that map names one way while it maps any so; what it says of them is its own tables'.
                foreach (var way in (was?.MapsBy ?? []).Except(now?.MapsBy ?? []))
                {
                    mappingFiles.Take(FileTables.MappingNames(path, way), path, static _ => { });
                }

                foreach (var way in (now?.MapsBy ?? []).Except(was?.MapsBy ?? []))
                {
                    mappingFiles.Put(FileTables.MappingNames(path, way), path, static _ => { });
                }

                Replace(named, path, was?.Named, now?.Named, DeclaredIn);
                Replace(folded, path, was?.Folded, now?.Folded, DeclaredIn);
                Replace(ids, path, was?.Ids, now?.Ids, DeclaredIn);
                Replace(scopeNamed, path, was?.ScopeNamed, now?.ScopeNamed, DeclaredIn);
                Replace(inScope, path, was?.InScope, now?.InScope, DeclaredIn);
                Replace(containers, path, was?.Containers, now?.Containers, DeclaredIn);
                (qualifiedNames, dottedNames) = (
                    qualifiedNames.With(was is null ? [] : ContainerNames(was), -1).With(now is null ? [] : ContainerNames(now), 1),
                    dottedNames.With(was?.Dotted ?? [], -1).With(now?.Dotted ?? [], 1));
                Replace(defined, path, was?.Defined, now?.Defined, DeclaredIn);
                Replace(parted, path, was?.Parted, now?.Parted, DeclaredIn);
                Replace(said, path, was?.Said, now?.Said, static held => held);
                Replace(keys, path, was?.Keys, now?.Keys, DeclaredIn);
                Replace(extensions, path, was?.Extensions, now?.Extensions, DeclaredIn);
                Replace(extending, path, was?.Extending, now?.Extending, DeclaredIn);
                Replace(templates, path, was?.Templates, now?.Templates, DeclaredIn);
                Replace(fileNamed, path, was?.FileNamed, now?.FileNamed, static held => held);
                Replace(topVariables, path, was?.TopVariables, now?.TopVariables, static held => held);
                Replace(baseSlots, path, was?.BaseSlots, now?.BaseSlots, static held => held.Path);
                Replace(global, path, was?.Global, now?.Global, static held => held.File.Path);
                Replace(generated, path, was?.Generated, now?.Generated, static held => held.Path);
                Replace(ofDirectory, path, was?.OfDirectory, now?.OfDirectory, static held => held.File.Path);
                Replace(parents, path, was?.Parents, now?.Parents, static held => held.Path);
                Laid(units, unitsBelow, layoutRoots, was, now);
                Recount(byReceiver, was?.ByReceiver ?? [], now?.ByReceiver ?? []);
                Recount(suffixes, was?.Suffixes ?? [], now?.Suffixes ?? []);
                Recount(exports, ExportsOf(was), ExportsOf(now));

                foreach (var share in (ReadOnlySpan<Dictionary<QualifiedName, List<Declaration>>?>)[was?.Containers, now?.Containers])
                {
                    touched.UnionWith(Work.Each(share?.Keys ?? Enumerable.Empty<QualifiedName>()));
                }

                if (now is null)
                {
                    files.Remove(path);
                }
                else
                {
                    files.Set(path, now);
                }
            }

            // A type's or a scope's qualified name stands in the trailing table while one declares it: one come where none
            // did is put in at its place by its text, one gone where none does now taken out.
            foreach (var qualified in touched)
            {
                var (had, has) = (Containers.ContainsKey(qualified), containers.ContainsKey(qualified));

                if (had && !has)
                {
                    trailing.Remove(CodeGraphLinker.Trailing(qualified.Whole()), qualified, ByText);
                }
                else if (has && !had)
                {
                    trailing.Insert(CodeGraphLinker.Trailing(qualified.Whole()), qualified, ByText);
                }
            }

            return new LinkTables
            {
                Files = files.ToImmutable(),
                QualifiedNames = qualifiedNames,
                DottedNames = dottedNames,
                Named = named.ToImmutable(),
                Folded = folded.ToImmutable(),
                Ids = ids.ToImmutable(),
                ScopeNamed = scopeNamed.ToImmutable(),
                InScope = inScope.ToImmutable(),
                Containers = containers.ToImmutable(),
                Defined = defined.ToImmutable(),
                Parted = parted.ToImmutable(),
                Said = said.ToImmutable(),
                Keys = keys.ToImmutable(),
                Trailing = trailing.ToImmutable(),
                Extensions = extensions.ToImmutable(),
                Extending = extending.ToImmutable(),
                Templates = templates.ToImmutable(),
                FileNamed = fileNamed.ToImmutable(),
                TopVariables = topVariables.ToImmutable(),
                BaseSlots = baseSlots.ToImmutable(),
                Global = global.ToImmutable(),
                Generated = generated.ToImmutable(),
                OfDirectory = ofDirectory.ToImmutable(),
                Parents = parents.ToImmutable(),
                Units = units.ToImmutable(),
                UnitsBelow = unitsBelow.ToImmutable(),
                LayoutRoots = layoutRoots.ToImmutable(),
                ByReceiver = byReceiver.ToImmutable(),
                Suffixes = suffixes.ToImmutable(),
                Exports = exports.ToImmutable(),
                WholeRoots = wholeRoots.ToImmutable(),
                OwnRoots = ownRoots.ToImmutable(),
                PrefixRoots = prefixRoots.ToImmutable(),
                LocalWholeRoots = localWholeRoots.ToImmutable(),
                LocalPrefixRoots = localPrefixRoots.ToImmutable(),
                PrefixRootOf = prefixRootOf.ToImmutable(),
                MappingFiles = mappingFiles.ToImmutable(),
                Places = places.ToImmutable(),
                ProjectsIn = projectsIn.ToImmutable(),
                ProjectsNamed = projectsNamed.ToImmutable(),
                Declared = Declared + changes.Sum(change => (long)(change.Now?.Declarations.Count ?? 0) - (change.Was?.Declarations.Count ?? 0)),
                ProjectsUntold = projectsUntold,
                ProjectsGenerating = projectsGenerating,
            };
        }

        /// <summary>The path of the file that declares <paramref name="declaration"/>: what a table of declarations keeps each file's together by.</summary>
        private static string DeclaredIn(Declaration declaration) => declaration.File.Path;

        /// <summary>The unit <paramref name="file"/> says its directory is, where it says one.</summary>
        private static IEnumerable<string> UnitOf(FileTables? file) => file?.Unit is { } unit ? [unit] : [];

        /// <summary>The most names a node of <paramref name="file"/> is exported by, where one is exported by any.</summary>
        private static IEnumerable<int> ExportsOf(FileTables? file) => file is { MostExports: > 0 and var most } ? [most] : [];

        /// <summary>Each file's share <paramref name="share"/> of a table, gathered: each key's values each file's together, the files in the order given.</summary>
        private static Dictionary<TKey, List<TValue>> Gathered<TKey, TValue>(IReadOnlyList<FileTables> files, Func<FileTables, Dictionary<TKey, List<TValue>>?> share, IEqualityComparer<TKey>? comparer = null)
            where TKey : notnull
        {
            var whole = new Dictionary<TKey, List<TValue>>(comparer);

            foreach (var file in files)
            {
                foreach (var (key, values) in share(file) ?? [])
                {
                    Work.Step();

                    if (!whole.TryGetValue(key, out var held))
                    {
                        whole[key] = held = [];
                    }

                    held.AddRange(values);
                }
            }

            return whole;
        }

        /// <summary>The table of each file's share <paramref name="share"/>, made whole (<see cref="Gathered{TKey, TValue}"/>).</summary>
        private static KeptLists<TKey, TValue> Kept<TKey, TValue>(IReadOnlyList<FileTables> files, Func<FileTables, Dictionary<TKey, List<TValue>>?> share, IEqualityComparer<TKey>? comparer = null)
            where TKey : notnull
            => KeptLists<TKey, TValue>.Whole(Gathered(files, share, comparer), comparer);

        /// <summary>
        /// Puts the share <paramref name="now"/> of the file at <paramref name="path"/> in a table in place of its share
        /// <paramref name="was"/>: each key it held a value of and holds none of now emptied of its values, each it holds
        /// values of now given them, where its file's values stand.
        /// </summary>
        private static void Replace<TKey, TValue>(KeptLists<TKey, TValue>.Builder into, string path, Dictionary<TKey, List<TValue>>? was, Dictionary<TKey, List<TValue>>? now, Func<TValue, string> pathOf)
            where TKey : notnull
        {
            foreach (var key in Work.Each(was?.Keys ?? Enumerable.Empty<TKey>()))
            {
                if (now is null || !now.ContainsKey(key))
                {
                    into.Replace(key, path, [], pathOf);
                }
            }

            foreach (var (key, values) in now ?? [])
            {
                into.Replace(key, path, values, pathOf);
            }
        }

        /// <summary>
        /// The units of the layout and its roots (<see cref="Units"/>, <see cref="UnitsBelow"/>, <see cref="LayoutRoots"/>) with
        /// what a file gave them before (<paramref name="was"/>, none where it came) taken out and what it gives now
        /// (<paramref name="now"/>, none where it went) put in: its unit, and where that came to the units or went from them
        /// the roots it makes or ends (<see cref="Layout"/>), then the roots it declares. The one way the tables are laid,
        /// whole a file at a time from none (<see cref="Whole"/>) and by a change (<see cref="Changed"/>), so a link made again
        /// holds the roots a whole link of the same tree does.
        /// </summary>
        private static void Laid(KeptCounts<string>.Builder units, KeptCounts<string>.Builder below, KeptCounts<string>.Builder roots, FileTables? was, FileTables? now)
        {
            foreach (var unit in UnitOf(was))
            {
                if (units.Remove(unit))
                {
                    Layout(units, below, roots, unit, came: false);
                }
            }

            foreach (var unit in UnitOf(now))
            {
                if (units.Add(unit))
                {
                    Layout(units, below, roots, unit, came: true);
                }
            }

            Recount(roots, was?.DeclaredRoots ?? [], now?.DeclaredRoots ?? []);
        }

        /// <summary>
        /// The roots of the layout with <paramref name="unit"/> come to the units or gone from them (<see cref="LayoutRoots"/>),
        /// <paramref name="units"/> holding it or not already: the directory it stands in a root once more or once less where
        /// that is no unit, and its own directory a root once less for each unit right below it where it came - they are
        /// outermost no longer - or once more where it went; a step each, whatever the tree holds.
        /// </summary>
        private static void Layout(KeptCounts<string>.Builder units, KeptCounts<string>.Builder below, KeptCounts<string>.Builder roots, string unit, bool came)
        {
            Work.Step();

            if (unit.Length > 0)
            {
                var standsIn = CodeGraphIds.DirectoryOf(unit);
                _ = came ? below.Add(standsIn) : below.Remove(standsIn);

                if (!units.Contains(standsIn))
                {
                    _ = came ? roots.Add(standsIn) : roots.Remove(standsIn);
                }
            }

            if (below.CountOf(unit) is var outermost and > 0)
            {
                _ = came ? roots.Remove(unit, outermost) : roots.Add(unit, outermost);
            }
        }

        /// <summary>Takes what a file put in a set (<paramref name="was"/>) out of it, and puts what it puts in now (<paramref name="now"/>) in.</summary>
        private static void Recount<T>(KeptCounts<T>.Builder into, IEnumerable<T> was, IEnumerable<T> now)
            where T : notnull
        {
            foreach (var value in was)
            {
                into.Remove(value);
            }

            foreach (var value in now)
            {
                into.Add(value);
            }
        }
    }

    /// <summary>
    /// A directory of the tree: the directories it holds and its files, each by its name, a file with its path - a directory
    /// that holds no file, at any depth, held by none. Persistent: a file put in or taken out makes the
    /// directories on its way anew, a step each, and shares every other with the tree it was made from - so the link's memory
    /// keeps the tree, and a link made from it changes it by the paths a change touched alone (<see cref="LinkMemory.Tree"/>).
    /// </summary>
    internal sealed class TreeFolder
    {
        /// <summary>The tree that holds no file.</summary>
        public static readonly TreeFolder Empty = new(
            ImmutableDictionary.Create<string, TreeFolder>(StringComparer.Ordinal),
            ImmutableDictionary.Create<string, string>(StringComparer.Ordinal));

        private TreeFolder(ImmutableDictionary<string, TreeFolder> folders, ImmutableDictionary<string, string> files)
        {
            Folders = folders;
            Files = files;
        }

        public ImmutableDictionary<string, TreeFolder> Folders { get; }

        public ImmutableDictionary<string, string> Files { get; }

        /// <summary>
        /// This with the file at <paramref name="path"/>, from the tree's root, put in below it - or taken out, where
        /// <paramref name="holds"/> is false, with each directory on its way that then holds nothing: a step each directory on
        /// its way.
        /// </summary>
        /// <param name="path">The file's path from the tree's root.</param>
        /// <param name="holds">Whether the tree holds it after.</param>
        public TreeFolder With(string path, bool holds)
            => Changed(path, folder => new TreeFolder(folder.Folders, holds ? folder.Files.SetItem(Name(path), path) : folder.Files.Remove(Name(path))));

        /// <summary>The path of the file <paramref name="parts"/> - a path's names, the last a file's - name from this; <see langword="null"/> where it holds none.</summary>
        public string? Find(string[] parts)
        {
            var folder = this;

            foreach (var name in parts.AsSpan(0, parts.Length - 1))
            {
                if (!folder.Folders.TryGetValue(name, out var next))
                {
                    return null;
                }

                folder = next;
            }

            return folder.Files.TryGetValue(parts[^1], out var path) ? path : null;
        }

        /// <summary>Whether it holds no file and no directory.</summary>
        private bool IsEmpty => Folders.IsEmpty && Files.IsEmpty;

        /// <summary>The name of the file at <paramref name="path"/>: what follows its last slash.</summary>
        private static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];

        /// <summary>
        /// This with the directory of the file at <paramref name="path"/> made by <paramref name="change"/>, and each directory
        /// above it made anew to hold it - none where it then holds nothing: down the path's names and back up, a step each.
        /// </summary>
        private TreeFolder Changed(string path, Func<TreeFolder, TreeFolder> change)
        {
            var names = path.Split('/');
            var way = new TreeFolder[names.Length];
            var folder = this;

            // Down to the file's directory, each directory on the way kept to be made again on the way back up.
            for (var at = 0; at < names.Length - 1; at++)
            {
                Work.Step();
                way[at] = folder;
                folder = folder.Folders.GetValueOrDefault(names[at]) ?? Empty;
            }

            var made = change(folder);

            for (var at = names.Length - 2; at >= 0; at--)
            {
                Work.Step();
                var above = way[at];
                made = new TreeFolder(made.IsEmpty ? above.Folders.Remove(names[at]) : above.Folders.SetItem(names[at], made), above.Files);
            }

            return made;
        }
    }

    private sealed partial class Linking
    {
        /// <summary>The tree the link reads: the memory's, changed by the paths a change touched alone; else made of every file given (<see cref="Read"/>).</summary>
        private readonly LinkTree _read;

        /// <summary>Every file as the link reads it, by its path, in ordinal order (<see cref="LinkTree.Files"/>).</summary>
        private readonly ImmutableSortedDictionary<string, CodeGraphFile> _byPath;

        /// <summary>The tree's directories from its root, each with those it holds and its files, by their names: where a name looked for in a directory and in those above it is found by one walk down to it.</summary>
        private readonly TreeFolder _tree;

        /// <summary>How many files the link read for the change it is made for (<see cref="CodeGraphLinked.Placed"/>).</summary>
        private int _placed;

        /// <summary>Each folder a file's imports name a file under (<see cref="ExtractImport.Under"/>), by the file and the folder's names beside it: its place in <see cref="_tree"/>, found once.</summary>
        private readonly Dictionary<(string Path, string Under), TreeFolder?> _foldersUnder = [];

        /// <summary>Each file's own address as <see cref="Uri"/> reads it, by its root (<see cref="OwnAddress"/>): read once a link.</summary>
        private readonly Dictionary<AddressRoot, (Uri Uri, bool BySegments)?> _ownAddresses = new(ReferenceEqualityComparer.Instance);

        /// <summary>What the prefix roots say of each place of the tree of addresses a reference is read from, or one above it (<see cref="PrefixesOf"/>): found once a link.</summary>
        private readonly Dictionary<int, PlacePrefixes> _placePrefixes = [];

        /// <summary>The address of each place of the tree of addresses a prefix root asked what follows it of (<see cref="AddressOf"/>): made once a link.</summary>
        private readonly Dictionary<int, string> _addresses = [];

        private readonly LinkMemory? _previous;
        private readonly LinkKeys _keys;

        /// <summary>
        /// Each node's id as the link writes it, by its text (<see cref="Linked(string)"/>): one string an id, which every edge
        /// from or to the node names, so an edge costs a reference an end and never the id's text again.
        /// </summary>
        private readonly Dictionary<string, LinkedId> _ids = new(StringComparer.Ordinal);

        /// <summary>Each set of candidates made, by its kind and its members (<see cref="SetOf"/>): made once a link, however many findings leave the same.</summary>
        private readonly Dictionary<MembersKey, CodeCandidateSet> _setsMade = [];

        /// <summary>
        /// What the link answers, kept by what gave it (<see cref="KeptOutput"/>): the memory's, the part of each owner a change
        /// reaches replaced - every owner's made anew, and at once (<see cref="KeptOutput.Whole"/>), for a whole link.
        /// </summary>
        private KeptOutput.Builder _output;

        /// <summary>What the link gathers in place of what one made from it would ask, where it is written and never linked from (<see cref="Written(IReadOnlyList{CodeGraphFile}, CodeGraphTreeRoot, IReadOnlyList{string}?)"/>); null of every other link.</summary>
        private readonly Writing? _writing;

        /// <summary>What the link gives, as its passes ask it and give to it: the one kept, or the one written.</summary>
        private ILinkOutput Output => _writing is null ? _output : _writing.Output;

        /// <summary>The part of the output under way (<see cref="OwnedOutput"/>): what the owner being made gives as it gives it; none outside one.</summary>
        private OwnedOutput.Builder? _making;

        /// <summary>How many files' references the link took what they found of (<see cref="CodeGraphLinked.Taken"/>).</summary>
        private int _taken;

        /// <summary>What the passes of each file alone read, by owner: the memory's, changed by each owner made again (<see cref="Pass"/>).</summary>
        private readonly KeptTable<OutputOwner, KeptReads>.Builder _passReads;

        /// <summary>The owners of the passes of each file alone by what they read, backwards: the memory's, changed by each owner made again.</summary>
        private readonly ReadIndex<OutputOwner>.Builder? _passReaders;

        /// <summary>How many parts of the passes of each file alone and of each node the link made (<see cref="CodeGraphLinked.Passed"/>).</summary>
        private int _passed;

        /// <summary>The files' join of the tree, once the change made it (<see cref="JoinOf"/>).</summary>
        private CodeFileJoin? _join;

        /// <summary>What the keys' join follows of what each file's join gave, by its path (<see cref="Documents"/>, <see cref="JoinGiven"/>).</summary>
        private KeptTable<string, JoinGiven>.Builder? _joinBound;

        /// <summary>The paths of the files whose join gave reads of each node, by the node's id (<see cref="LinkMemory.JoinReaders"/>), changed as each file's join is made (<see cref="Given"/>).</summary>
        private KeptTable<string, ImmutableSortedSet<string>>.Builder? _joinReaders;

        /// <summary>The id of each node whose reads a file's join made in this link gave or gave before (<see cref="Given"/>): the keys' join of each is made again.</summary>
        private readonly HashSet<string> _readsGiven = new(StringComparer.Ordinal);

        /// <summary>The types built on one tests are built on: the memory's, changed where the change reaches (<see cref="Tests"/>).</summary>
        private KeptReach _built;

        /// <summary>The macros that write a test, and the sets between: the memory's, changed where the change reaches (<see cref="Tests"/>).</summary>
        private KeptReach _macros;


        /// <summary>The set of <c>tests</c> of each set of <c>calls</c> a test makes, by the latter's id.</summary>
        private readonly Dictionary<string, CodeCandidateSet> _testsOf = new(StringComparer.Ordinal);

        /// <summary>The naming policies a key's last segment is joined to a member's name by, in the order declared.</summary>
        private readonly IReadOnlyList<string> _keyNaming;

        /// <summary>Where the tree stands on the machine: what the machine's absolute path is read from, whatever names a file by one (<see cref="Read.TreeRoot"/>).</summary>
        private readonly CodeGraphTreeRoot _root;

        /// <summary>Whether the tree stands elsewhere than the one the memory read: what read where it stands is found again (<see cref="Read.TreeRoot"/>).</summary>
        private readonly bool _rootMoved;

        /// <summary>The files each import of each file names, once found, with what finding them read.</summary>
        private readonly Dictionary<CodeGraphFile, MadeOnce<ExtractImport, (IReadOnlyList<string> Value, KeptReads Reads)>> _imported = new(ReferenceEqualityComparer.Instance);

        /// <summary>What maps names over the files of each directory (<see cref="MappedOver"/>), found once for the directory, with what finding it read.</summary>
        private readonly MadeOnce<string, (MappingsOver Value, KeptReads Reads)> _mappedOver = Store<string, MappingsOver>(MappingsOver.None, StringComparer.Ordinal);

        /// <summary>
        /// The files each name is mapped to (<see cref="Mapped"/>), by what the importing file asks what maps names over it from
        /// (<see cref="MappedFrom"/>) - the directory of the nearest file with path mappings or local roots over it, a nearer
        /// manifest not counted, or the file itself where it has local roots - the name and whether TypeScript's code asks, which
        /// decides the order it is asked in: found once, whatever files import it.
        /// </summary>
        private readonly MadeOnce<(string Asker, string Name, bool TypeScript), (IReadOnlyList<string> Value, KeptReads Reads)> _mapped = Store<(string Asker, string Name, bool TypeScript), IReadOnlyList<string>>([]);

        /// <summary>
        /// The files each name of a package's own may be (<see cref="OwnNamed"/>), by the path of the package's manifest, the name, what
        /// the importing file asks what maps names over it from (<see cref="MappedFrom"/>) - which maps a package's name the manifest
        /// gives - whether TypeScript's code asks, and the tool's lookup that takes it, none where code imports it: found once, whatever
        /// files import it.
        /// </summary>
        private readonly MadeOnce<(string Manifest, string Name, string? Asker, bool TypeScript, string? Lookup), (IReadOnlyList<string> Value, KeptReads Reads)> _ownNamed = Store<(string Manifest, string Name, string? Asker, bool TypeScript, string? Lookup), IReadOnlyList<string>>([]);

        /// <summary>The shape of each document a read binds, as the keys' join goes through it (<see cref="Shaped"/>).</summary>
        private readonly Dictionary<CodeGraphFile, (List<Declaration> Top, Dictionary<QualifiedName, List<Declaration>> Children, Dictionary<QualifiedName, List<QualifiedName>> Refers)> _shapes = new(ReferenceEqualityComparer.Instance);

        /// <summary>Which of the repository's code a name of a language that binds names in its project alone may reach (<see cref="CodeProjectsSeen"/>), read from the link's tables.</summary>
        private readonly CodeProjectsSeen _projectsSeen;

        /// <summary>Each file's closed scopes at its top, by key: found once for each file.</summary>
        private readonly Dictionary<CodeGraphFile, IReadOnlyList<ScopeKey>> _tops = new(ReferenceEqualityComparer.Instance);

        /// <summary>The chains of names the bases of each type a file declares are written as, by the file and the type's id (<see cref="WrittenBases"/>): read once a file.</summary>
        private readonly Dictionary<CodeGraphFile, ILookup<QualifiedName, string>> _writtenBases = new(ReferenceEqualityComparer.Instance);

        /// <summary>Each member whose body is a scope of its own, as what the references made in that body are looked for from (<see cref="LookedFrom"/>): made once a member.</summary>
        private readonly Dictionary<Declaration, Declaration> _bodies = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// The containers a written name was found to be, as doubted as they are, from one file and scope, by whether what asks is
        /// reached by a receiver alone (<see cref="ByReceiver"/>) - everything the answer depends on
        /// (<see cref="NamedContainers(Declaration, string)"/>): a name such as a type no file declares is looked for once.
        /// </summary>
        private readonly MadeOnce<(string Path, ScopeKey? Scope, bool ByReceiver, string Written), (Finds Value, KeptReads Reads)> _containersFound = Store<(string Path, ScopeKey? Scope, bool ByReceiver, string Written), Finds>(Finds.None);

        /// <summary>The types and scopes of each language each whole name written in another case is, by the language's fold: looked for once (<see cref="Whole"/>).</summary>
        private readonly MadeOnce<(string Language, string Written), (IReadOnlyList<Declaration> Value, KeptReads Reads)> _foldedContainers = Store<(string Language, string Written), IReadOnlyList<Declaration>>([]);

        /// <summary>The declarations of each language of the names one key of every fold holds, by their scope and their folded name: parted once (<see cref="ScopeFolded"/>).</summary>
        private readonly MadeOnce<(string Language, string Key), (IReadOnlyDictionary<(ScopeKey? Scope, string Name), List<Declaration>> Value, KeptReads Reads)> _foldedInScope
            = Store<(string Language, string Key), IReadOnlyDictionary<(ScopeKey? Scope, string Name), List<Declaration>>>(new Dictionary<(ScopeKey? Scope, string Name), List<Declaration>>());

        /// <summary>Of each file, which of the conditions its values are said on do not hold, by their places: told once (<see cref="Broken"/>).</summary>
        private readonly MadeOnce<string, (IReadOnlyList<bool> Value, KeptReads Reads)> _broken = Store<string, IReadOnlyList<bool>>([], StringComparer.Ordinal);

        /// <summary>The containers each written name ends, as the last way a qualifier is found: looked for once.</summary>
        private readonly MadeOnce<string, (IReadOnlyList<Declaration> Value, KeptReads Reads)> _endings = Store<string, IReadOnlyList<Declaration>>([], StringComparer.Ordinal);

        /// <summary>
        /// The documents of each set of files a read names, by the set's id (<see cref="DocumentsAmong"/>): found once, by the join's
        /// lookups and each file's own key, however many nodes read the set (<see cref="DocumentsOf"/>) - each node's pass reads what
        /// finding them read, a reference to it, and goes through the set's documents alone, never each file it holds.
        /// </summary>
        private readonly MadeOnce<string, (IReadOnlyList<(string Path, IReadOnlyList<Declaration> Keys)> Value, KeptReads Reads)> _setDocuments = Store<string, IReadOnlyList<(string Path, IReadOnlyList<Declaration> Keys)>>([], StringComparer.Ordinal);

        /// <summary>Each chain of names written as links, by the chain before its last name and that name: one for each such names, however many write them.</summary>
        private readonly Dictionary<(ChainName? Before, string Name), ChainName> _chainNames = [];

        /// <summary>The names the chain each linked reference ends writes, by its file and its place among the file's references.</summary>
        private readonly Dictionary<(CodeGraphFile File, int At), ChainName> _chainOf = [];

        /// <summary>The place of the first reference of the chain each linked reference ends, by its file and its place (<see cref="HeadOf"/>).</summary>
        private readonly Dictionary<(CodeGraphFile File, int At), int> _chainHeadOf = [];

        /// <summary>
        /// The containers a chain of names was found to be, as doubted as they are, from one file and scope, by whether what asks is
        /// reached by a receiver alone (<see cref="NamedContainers(Declaration, ChainName)"/>).
        /// </summary>
        private readonly MadeOnce<(string Path, ScopeKey? Scope, bool ByReceiver, ChainName Written), (Finds Value, KeptReads Reads)> _chainContainersFound = Store<(string Path, ScopeKey? Scope, bool ByReceiver, ChainName Written), Finds>(Finds.None);

        /// <summary>The containers each chain of names ends (<see cref="Ending(Declaration, ChainName)"/>), looked for once.</summary>
        private readonly MadeOnce<ChainName, (IReadOnlyList<Declaration> Value, KeptReads Reads)> _chainEndings = Store<ChainName, IReadOnlyList<Declaration>>([], ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Where each chain of names stands in the tables' qualified names and dotted names (<see cref="LinkTables.QualifiedNames"/>,
        /// <see cref="LinkTables.DottedNames"/>) - its first name walked from their tops: each found once, from where the chain
        /// before it stands.
        /// </summary>
        private readonly Dictionary<(NameTrie From, ChainName Chain), NameTrie?> _chainsAt = [];

        /// <summary>What each chain of names stands for past the prefixes of its file's imports, by the file's path (<see cref="AliasedBy"/>).</summary>
        private Memo<(string Path, ChainName Chain), AliasAnswer> _aliases;

        /// <summary>The imports each file makes by a prefix, by the chain of names the prefix writes (<see cref="PrefixedBy"/>), found once for the file.</summary>
        private readonly MadeOnce<string, (Dictionary<ChainName, List<(ExtractImport Import, CodeGraphFile File)>> Value, KeptReads Reads)> _prefixesFound = Store<string, Dictionary<ChainName, List<(ExtractImport Import, CodeGraphFile File)>>>(NoPrefixes, StringComparer.Ordinal);

        /// <summary>No import by a prefix: what is known of a file's imports by a prefix while they are being found, and of one of a cycle kept (<see cref="Cached"/>), which nothing adds to.</summary>
        private static readonly Dictionary<ChainName, List<(ExtractImport Import, CodeGraphFile File)>> NoPrefixes = new(ReferenceEqualityComparer.Instance);

        /// <summary>What each file imported by path makes visible of each name, its exports followed: found once, every later finding reading it again.</summary>
        private readonly MadeOnce<(string Path, string Name, bool Suffixed), (IReadOnlyList<Declaration> Value, KeptReads Reads)> _visible = Store<(string Path, string Name, bool Suffixed), IReadOnlyList<Declaration>>([]);

        /// <summary>Whether each file publishes each name to an import that takes its published names (<see cref="Publishes"/>): found once.</summary>
        private readonly MadeOnce<(string Path, string Name), (bool Value, KeptReads Reads)> _publishes = Store<(string Path, string Name), bool>(false);

        /// <summary>The names each file's own list publishes, as a set (<see cref="PublishedOf"/>).</summary>
        private readonly Dictionary<CodeGraphFile, HashSet<string>> _publishedSets = new(ReferenceEqualityComparer.Instance);

        /// <summary>What each file imported makes visible by each name an extension is let by (<see cref="Exposed"/>): found once, every later check reading it again.</summary>
        private readonly MadeOnce<(string Start, string Shown), (Exposure Value, KeptReads Reads)> _exposed = Store<(string Start, string Shown), Exposure>(Exposure.None);

        /// <summary>What of each type's members its files may not show (<see cref="Unshown"/>): found once.</summary>
        private readonly MadeOnce<QualifiedName, (Unseen Value, KeptReads Reads)> _unshown = Store<QualifiedName, Unseen>(Unseen.None);

        /// <summary>The types and members each file marks for one of .NET's own generators, and the types those members are of (<see cref="MarkedForGenerator"/>), by the file's extract: found once.</summary>
        private readonly Dictionary<FileExtract, HashSet<QualifiedName>> _generatorMarked = new(ReferenceEqualityComparer.Instance);

        /// <summary>What each extension extends, as its own file names it (<see cref="Extended"/>): found once.</summary>
        private readonly MadeOnce<Declaration, (IReadOnlyList<Declaration> Value, KeptReads Reads)> _extended = Store<Declaration, IReadOnlyList<Declaration>>([], ReferenceEqualityComparer.Instance);

        /// <summary>Whether each function is a constructor function another file writes the prototype of (<see cref="Constructs"/>): found once.</summary>
        private readonly MadeOnce<Declaration, (bool Value, KeptReads Reads)> _constructs = Store<Declaration, bool>(false, ReferenceEqualityComparer.Instance);

        /// <summary>
        /// What the references of each file this link found anything of found, by the file's path: a new one for each file a
        /// change touched - every file of a whole link - and a copy of the memory's for each other whose reference it found
        /// again (<see cref="Owned"/>). Every other file's is the memory's, shared (<see cref="FoundOf"/>).
        /// </summary>
        private readonly Dictionary<string, FileFound> _foundMade = new(StringComparer.Ordinal);

        /// <summary>The paths a change touched (<see cref="_touched"/>): the files whose findings are made anew, none of the memory's kept.</summary>
        private readonly HashSet<string> _touchedPaths = new(StringComparer.Ordinal);

        /// <summary>
        /// What each base's reference this link found or kept otherwise than the one it is made from did found in each round so
        /// far, by its file's path and its place among the file's references: each of a file a change touched - every one of
        /// a whole link - and each other whose finding a round of this link found again or took from another round.
        /// </summary>
        private readonly Dictionary<(string Path, int At), List<Finding>> _histories = [];

        /// <summary>The types whose bases each round of this link made again (<see cref="Round"/>), the first round's first.</summary>
        private readonly List<HashSet<QualifiedName>> _typesMoved = [];

        /// <summary>
        /// The findings by what they read, backwards: the memory's, changed by what this link finds and lets go of. None of a link
        /// made for its lookups alone, which asks none: what is made from it has it made (<see cref="LinkMemory.Reads"/>).
        /// </summary>
        private readonly ReadIndex<(string Path, int At)>.Builder? _readers;

        /// <summary>How many references the rounds of the bases and the other references' finding looked at (<see cref="CodeGraphLinked.Looked"/>).</summary>
        private int _looked;

        /// <summary>The build units each file read under them sees (<see cref="FileExtract.Sees"/>), as a set, made as its first name is looked for.</summary>
        private readonly Dictionary<CodeGraphFile, HashSet<string>> _unitsSeen = new(ReferenceEqualityComparer.Instance);

        /// <summary>Each reference found in this link, by its file and its place among the file's references, once: but those a whole link counts alone (<see cref="_others"/>).</summary>
        private readonly HashSet<(CodeGraphFile File, int At)> _resolved = [];

        /// <summary>How many references a whole link found that name no base: each once, so none is among <see cref="_resolved"/>.</summary>
        private int _others;

        /// <summary>How many references the link found (<see cref="CodeGraphLinked.References"/>).</summary>
        private int References => _resolved.Count + _others;

        /// <summary>
        /// Each type's bases, by id, that a finding looks through now - none in the first round of the bases - as
        /// <see cref="BaseRanksOf"/> ranks them.
        /// </summary>
        private KeptTable<QualifiedName, List<string[]>> _bases = BasesFound.None.Bases;

        /// <summary>What the finding under way has read; null outside one.</summary>
        private Reading? _reads;

        /// <summary>
        /// The makings under way of every cache a finding asks - each <see cref="Cached"/> store, the chains' and the aliases' memos,
        /// the links of chains stepped: one for them all, so a making that asks for its own key through another cache is told as one
        /// that asks it directly, and every key of a cycle keeps nothing known of it, with all that the cycle read.
        /// </summary>
        private readonly Makings _makings = new();

        /// <summary>What each chain a link ends comes to, from each declaration that reads through it (<see cref="ChainTo"/>).</summary>
        private Memo<ChainKey, ChainAnswer> _chains;

        /// <summary>Each link of a chain stepped, by its declaration, the chain before it and its names (<see cref="NewChains"/>).</summary>
        private readonly MadeOnce<ChainLink, ChainAnswer> _chainSteps = new(_ => ChainAnswer.None, (_, made, cycle) => NothingKnown(made, cycle), ChainLink.Comparer);

        /// <summary>How many links of chains were stepped (<see cref="CodeGraphLinked.ChainLinks"/>).</summary>
        private int _chainLinks;

        /// <summary>How many files the walks of what a file imported exposes visited (<see cref="CodeGraphLinked.ExposedFiles"/>).</summary>
        private int _exposedFiles;

        /// <summary>The tables the link's lookups read: the memory's, changed by the files a change touched alone; else made whole.</summary>
        private readonly LinkTables _tables;

        /// <summary>Each path whose file the link this is made from read otherwise than this one does (<see cref="ReadTree"/>); none for a whole link.</summary>
        private readonly List<(string Path, CodeGraphFile? Was, CodeGraphFile? Now)> _touched;

        /// <summary>What each file of <see cref="_touched"/> gave the tables of the link this is made from, and what it gives this one's: none where it came, none where it went.</summary>
        private readonly List<(FileTables? Was, FileTables? Now)> _tablesChanged;

        /// <summary>Each declared id whose node a link made again made again, by its text (<see cref="DeclaredSymbols"/>).</summary>
        private readonly HashSet<string> _idsTouched = new(StringComparer.Ordinal);

        /// <summary>How many files the link placed the declarations of and gave their share of its tables (<see cref="Tabled"/>).</summary>
        private int _tabled;

        /// <summary>Every declaration of the tree, made once a link where a pass reads them all (<see cref="AllDeclarations"/>).</summary>
        private List<Declaration>? _allDeclarations;

        /// <summary>Every file as the link reads it, in their paths' order (<see cref="LinkTree.Files"/>).</summary>
        private readonly IEnumerable<CodeGraphFile> _files;

        /// <summary>
        /// A link of the tree the link <paramref name="memory"/> remembers read with <paramref name="changed"/> and
        /// <paramref name="gone"/> made - each file given there come or changed, each path gone taken out; of every file given,
        /// for a link made from none. Made whole where <paramref name="memory"/> was made under naming policies other than
        /// <paramref name="keyNaming"/> (<see cref="LinkMemory.KeyNaming"/>).
        /// </summary>
        /// <exception cref="ArgumentException">Two of <paramref name="changed"/> have one path; a path of <paramref name="gone"/> is one of them too, or one the tree does not hold.</exception>
        public Linking(LinkMemory? memory, IReadOnlyCollection<CodeGraphFile> changed, IReadOnlyCollection<string> gone, IReadOnlyList<string> keyNaming, CodeGraphTreeRoot root, LinkedPart? part = null, bool indexed = true, bool written = false)
        {
            _part = part;
            _writing = written ? new Writing() : null;
            // A memory made under other naming policies (CodebaseGraphShape.SameNaming, the one rule a manifest is held to
            // too) joined every bound document's keys by those, wherever the change reaches or not: nothing of it is kept but
            // the tree it read, which the change is read against, and the link is made whole.
            var previous = memory is not null && CodebaseGraphShape.SameNaming(memory.KeyNaming, keyNaming) ? memory : null;

            _chains = NewChains();
            _aliases = NewAliases();
            _previous = previous;
            _keys = part?.Keys ?? previous?.Keys ?? new LinkKeys();
            _keyNaming = keyNaming;
            _root = root;
            _rootMoved = previous is not null && !CodeGraphTreeRoot.Same(previous.Root, root);

            // The tree the link reads: the memory's changed by the paths the change touched alone, or one of every file given -
            // in their paths' order either way, whatever order they came in, so a link made again is the whole link of the
            // same files.
            List<(string Path, CodeGraphFile? Was, CodeGraphFile? Now)> touched;
            (_read, touched) = ReadTree(memory?.Tree ?? LinkTree.Empty, changed, gone);
            _byPath = _read.Files;
            _tree = _read.Folder;
            _files = _byPath.Values;
            _touched = previous is null ? [] : touched;
            _touchedPaths.UnionWith(_touched.Select(touched => touched.Path));
            _again = previous is null || part is null ? [] : [.. Work.Each(part.Again).Where(path => !_touchedPaths.Contains(path)).Order(StringComparer.Ordinal).Select(path => _byPath.GetValueOrDefault(path)).OfType<CodeGraphFile>()];
            _touchedPaths.UnionWith(_again.Select(file => file.Path));
            _grown = part is null ? null : new LinkGrowth();
            _readers = previous is null && _grown is null && !indexed ? null : (previous?.Reads ?? ReadIndex<(string Path, int At)>.Empty).ToBuilder(_grown?.Keys);
            _output = (previous?.Output ?? KeptOutput.Empty).ToBuilder();
            _passReads = (previous?.Passes ?? PassesRead.None).Reads.ToBuilder();
            _passReaders = _readers is null ? null : (previous?.Passes ?? PassesRead.None).Readers.ToBuilder(_grown?.Keys);
            _output.Replaced = _grown?.Owners;
            (_built, _macros) = ((previous?.Passes ?? PassesRead.None).Built, (previous?.Passes ?? PassesRead.None).Macros);

            // A link of every file holds the extract of each until it is made: they are read back here together, for asked one
            // after another as the tables are made each would be waited for.
            if (previous is null && part is null)
            {
                _ = SideBySide.Each([.. _files], static file => file.Extract is not null);
            }

            // The memory's tables changed by the files a change touched alone - each placed again, what it gave before taken
            // out - so a file no change touched is never placed again; made whole, of every file, for a link made from none.
            _tablesChanged = previous is null ? [] : [.. _touched.Select(touched => (touched.Was is null ? null : previous.Tables.Files[touched.Path], touched.Now is null ? null : Tabled(touched.Now)))];
            // A part come to by as much as it held has its tables made whole too, for a declaration costs less there than put in tables
            // that stand: each such making goes through no more than twice what came, so it is a step each declaration still.
            _tables = previous is null ? LinkTables.Whole([.. _files.Select(Tabled)])
                : part is not null && _tablesChanged.Sum(change => (long)(change.Now?.Declarations.Count ?? 0)) >= previous.Tables.Declared
                    ? LinkTables.Whole([.. Work.Each(_files).Select(file => _touchedPaths.Contains(file.Path) ? Tabled(file) : previous.Tables.Files[file.Path])])
                    : previous.Tables.Changed(_tablesChanged);
            _projectsSeen = _tables.ProjectsSeen();
        }

        /// <summary>
        /// What <paramref name="file"/> gives the link's tables (<see cref="FileTables"/>): its declarations placed, each by its
        /// own file alone (<see cref="Placed"/>), what its own file's lookups read of them, and its share of each table every
        /// file shares - made once for the file as the link reads it, and counted (<see cref="CodeGraphLinked.Tabled"/>).
        /// </summary>
        private FileTables Tabled(CodeGraphFile file)
        {
            _tabled++;

            // The two links of one change read a file neither changed as the very same: what it gives is made of it alone.
            if (_part is null)
            {
                return MadeTables(file);
            }

            return _part.Tables.TryGetValue(file, out var made) ? made : _part.Tables[file] = MadeTables(file);
        }

        /// <summary>What <paramref name="file"/> gives the link's tables, made (<see cref="Tabled"/>).</summary>
        private FileTables MadeTables(CodeGraphFile file)
        {
            var tables = new FileTables(file, Linked(CodeGraphIds.FileId(file.Path)));
            FileTables.Share(ref tables.FileNamed, CodeGraphIds.FileName(file.Path), file.Path);

            foreach (var global in file.Extract?.Globals ?? [])
            {
                FileTables.Share(ref tables.TopVariables, global, file.Path);
            }
            (tables.Project, tables.ProjectsUntold) = CodeProjectsSeen.Of(file);

            if (file.Extract is not { } extract)
            {
                return tables;
            }

            var closed = tables.Closed = Closed(extract);
            var bodies = Bodies(extract, closed);

            // What every file of a language imports, which the file says of that language's files (ExtractImport.Of) or of its own.
            foreach (var import in extract.Imports.Where(import => import.Global && (import.Of ?? file.Language) is not null))
            {
                FileTables.Share(ref tables.Global, (import.Of ?? file.Language)!, (file, import));
            }

            foreach (var language in extract.Generates ?? [])
            {
                FileTables.Share(ref tables.Generated, language, file);
            }

            foreach (var import in extract.Imports.Where(import => import.Form == CodeImportForms.Directory && file.Language is not null))
            {
                FileTables.Share(ref tables.OfDirectory, file.Language!, (file.Path[..(file.Path.LastIndexOf('/') + 1)], file, import));
            }

            // A scope's parent is the first a file says of it, the files in their paths' order: each said is kept, in order.
            foreach (var scope in extract.Scopes)
            {
                FileTables.Share(ref tables.Parents, KeyOf(file, scope.Name, closed), (file.Path, scope.Parent is { } parent ? KeyOf(file, parent, closed) : (ScopeKey?)null));
            }

            tables.Suffixes = SuffixLengths(extract);

            // The file that says its directory is a unit of its language's layout: the files in it look a bare name up from above it.
            if (extract.FolderUnit)
            {
                tables.Unit = CodeGraphIds.DirectoryOf(file.Path);
            }

            // An address root that climbs out of the tree stands for nothing in it; each other is placed, at its place among
            // the file's own (AddressRoot.ByOrder).
            foreach (var root in extract.AddressRoots ?? [])
            {
                if ((root.AsCode ? CodePath(file.Path, root.Directory) : CodeGraphIds.Beside(file.Path, root.Directory)) is { } directory)
                {
                    tables.LocalRoots |= root.Local;
                    (tables.Roots ??= []).Add(new AddressRoot(root.Prefix, directory, root.Whole, root.Local ? file.Path[..Math.Max(file.Path.LastIndexOf('/'), 0)] : null, file.Path, tables.Roots?.Count ?? 0)
                    {
                        Exports = root.Exports is { } exports ? new PackageExports(exports, root.Sequences) : null,
                        Endings = root.Endings,
                        AsCode = root.AsCode,
                        Either = root.Either,
                        Group = root.Group,
                        Mappings = root.Mappings is { } named ? new PathMappings(named, directory) : null,
                        NestedFirst = root.NestedFirst,
                        Index = root.Index,
                        MappedIndex = root.MappedIndex,
                        OwnDirectory = root.DirectoryLookup is { } lookup ? extract.DirectoryFiles?.FirstOrDefault(given => given.Lookup == lookup) ?? new(lookup, []) : null,
                    });
                }
            }

            if (extract.PathMappings is { } mappings)
            {
                tables.Mappings = new PathMappings(mappings, CodeGraphIds.DirectoryOf(file.Path));
            }

            if (extract.OwnNames is { } own)
            {
                tables.OwnNames = new PackageExports(own);
            }

            // A root a project file declares that climbs out of the tree stands for nothing in it.
            foreach (var root in extract.LayoutRoots ?? [])
            {
                if (CodeGraphIds.Beside(file.Path, root) is { } directory)
                {
                    (tables.DeclaredRoots ??= []).Add(directory);
                }
            }

            var projects = ProjectsOf(extract);
            var folding = Folding(file);

            foreach (var node in extract.Nodes)
            {
                tables.MostExports = Math.Max(tables.MostExports, node.Exports?.Count ?? 0);
                var (scopeKey, fileOnly, seenKey, local) = Placed(file, node, closed, bodies);
                var declaration = new Declaration(node, file, scopeKey, fileOnly, seenKey, Linked(node.Id.Whole())) { At = tables.Declarations.Count };
                tables.Declarations.Add(declaration);
                FileTables.Share(ref tables.Ids, node.Id, declaration);
                tables.Owners.TryAdd(node.Id, declaration);

                foreach (var dotted in ((string[])[node.Name, .. node.Exports ?? []]).Where(name => name.Contains('.', StringComparison.Ordinal)))
                {
                    (tables.Dotted ??= []).Add(dotted);
                }

                // A key the file lets others see: one of an assembly's metadata by its name, a document's in its order.
                if (IsMetadataKey(node, fileOnly, projects))
                {
                    FileTables.Share(ref tables.Keys, node.Name, declaration);
                }
                else if (IsKey(node, fileOnly))
                {
                    (tables.DocumentKeys ??= []).Add(declaration);
                }

                if (node.Parent is null && node.Scope is null)
                {
                    Add(tables.Top, node.Name, declaration);
                }

                // A name it is exported by is its importers' to see, whatever scope its own name is kept to.
                foreach (var exported in node.Exports ?? [])
                {
                    FileTables.Share(ref tables.Exported, exported, declaration with { FileOnly = false, SeenKey = null });
                }

                if (declaration.ScopeKey is { } key)
                {
                    FileTables.Share(ref tables.ScopeNamed, (key, node.Name), declaration);
                    FileTables.Share(ref tables.InScope, key, declaration);
                }

                // The names the repository's step looks up: any file's, and a closed scope's its file's alone - but what a member's
                // body declares, which is found from that body alone, through the scopes its code is written in, and by no name the
                // repository's step looks up, from its own file either.
                if (!local)
                {
                    if (declaration.FileOnly)
                    {
                        FileTables.Share(ref tables.Kept, node.Name, declaration);
                    }
                    else
                    {
                        FileTables.Share(ref tables.Named, node.Name, declaration);
                    }

                    if (FoldedName(folding, declaration) is { } foldedName)
                    {
                        FileTables.Share(ref tables.Folded, foldedName, declaration);
                    }
                }

                // A component's element selectors and a pipe's name after its bar are names the repository finds it by, as
                // its own: a tag or a pipe markup writes names one, and no code's name does - nothing code writes holds a dash
                // or a bar (ExtractNode.IsSelector).
                foreach (var selector in node.Selectors ?? [])
                {
                    FileTables.Share(ref tables.Named, selector, declaration);
                }

                // A file a declaration names its template: what that file's code reads by itself is its member.
                foreach (var template in node.Templates ?? [])
                {
                    if (CodeGraphIds.Beside(file.Path, template) is { } named)
                    {
                        FileTables.Share(ref tables.Templates, named, declaration);
                    }
                }

                if (node.Extends is not null)
                {
                    FileTables.Share(ref tables.Extensions, node.Name, declaration);
                    FileTables.Share(ref tables.Extending, SimpleName(node.Extends), declaration);
                }

                // Members reached by a receiver alone: a type's own scope, or the one a member added from outside its type's
                // body is declared in, holds members a name written alone passes over.
                if (node.MembersByReceiver && (node.Kind == CodeNodeKinds.Type ? KeyOf(file, node.Qualified, closed) : declaration.ScopeKey) is { } passed)
                {
                    (tables.ByReceiver ??= []).Add(passed);
                }

                // What a prototype of its qualified name declares, where it has a body.
                if (!node.Prototype)
                {
                    FileTables.Share(ref tables.Defined, node.Qualified, declaration);
                }

                if (node.Part)
                {
                    FileTables.Share(ref tables.Parted, node.Qualified, declaration);
                }

                if (IsContainer(node))
                {
                    FileTables.Share(ref tables.Containers, node.Qualified, declaration);

                    // A container's members are put in the scope of its qualified name, whose parent is the scope the
                    // container itself is declared in, where no extract declares that scope with a parent of its own.
                    FileTables.Share(ref tables.Parents, KeyOf(file, node.Qualified, closed), (file.Path, declaration.ScopeKey));
                }
            }

            // Each edge its compiler says, once, by its ends and its kind: which file says it first is where the link makes it.
            foreach (var edge in extract.SaidEdges(file.Path))
            {
                if (tables.Said?.ContainsKey((edge.From, edge.To, edge.Kind)) != true)
                {
                    FileTables.Share(ref tables.Said, (edge.From, edge.To, edge.Kind), file.Path);
                }
            }

            // Each reference that names a base, under the type it is made from: what that type's bases each round are made of.
            for (var at = 0; at < extract.References.Count; at++)
            {
                if (IsBase(extract.References[at].Kind))
                {
                    (tables.BaseAt ??= []).Add(at);
                    FileTables.Share(ref tables.BaseSlots, extract.References[at].From, (file.Path, at));
                }
            }

            return tables;
        }

        /// <summary>
        /// The tree <paramref name="from"/> with <paramref name="changed"/> and <paramref name="gone"/> made - each file given
        /// there come or changed, each path gone taken out - and each path whose file is another than in
        /// <paramref name="from"/>, with the file there and the one now, in their paths' order:
        /// what the change touched, and no other: a step each path the change gives,
        /// in the depth of each map, whatever else the tree holds. A file given as
        /// the very object the tree holds is no change. <see cref="CodeGraphLinked.Placed"/> counts the files read.
        /// </summary>
        /// <exception cref="ArgumentException">Two of <paramref name="changed"/> have one path; a path of <paramref name="gone"/> is one of them too, or one the tree does not hold.</exception>
        private (LinkTree Tree, List<(string Path, CodeGraphFile? Was, CodeGraphFile? Now)> Touched) ReadTree(LinkTree from, IReadOnlyCollection<CodeGraphFile> changed, IReadOnlyCollection<string> gone)
        {
            // Each path the change gives, with the file given there now: none where it went.
            var given = new Dictionary<string, CodeGraphFile?>(StringComparer.Ordinal);

            foreach (var file in Work.Each(changed))
            {
                if (!given.TryAdd(file.Path, file))
                {
                    throw new ArgumentException($"two files of the tree have the path '{file.Path}'", nameof(changed));
                }
            }

            foreach (var path in Work.Each(gone))
            {
                if (given.ContainsKey(path))
                {
                    throw new ArgumentException($"the path '{path}' is both given and gone", nameof(gone));
                }

                if (!from.Files.ContainsKey(path))
                {
                    throw new ArgumentException($"the path '{path}' is gone from a tree that does not hold it", nameof(gone));
                }

                given[path] = null;
            }

            var folder = from.Folder;
            var files = from.Files.ToBuilder();
            var touched = new List<(string Path, CodeGraphFile? Was, CodeGraphFile? Now)>();

            foreach (var (path, now) in given.OrderBy(change => change.Key, StringComparer.Ordinal))
            {
                var was = from.Files.GetValueOrDefault(path);

                if (ReferenceEquals(was, now))
                {
                    continue;
                }

                _placed += now is null ? 0 : 1;

                // Given anew and saying what it did, by the very extract, it alters no key: nothing is read of it again, nor any key of its numbered.
                if (was == now)
                {
                    continue;
                }

                touched.Add((path, was, now));

                if (now is null)
                {
                    folder = folder.With(path, holds: false);
                    files.Remove(path);
                    continue;
                }

                files[path] = now;

                if (was is null)
                {
                    folder = folder.With(path, holds: true);
                }
            }

            return (new LinkTree(files.ToImmutable(), folder), touched);
        }

        /// <summary>What <paramref name="file"/>, a file of the tree, gives the link's tables (<see cref="FileTables"/>).</summary>
        private FileTables TablesOf(CodeGraphFile file) => _tables.Files[file.Path];

        /// <summary>Every declaration of the tree, its files in their paths' order and each file's in its nodes' order: made once a link, where a pass reads them all.</summary>
        private List<Declaration> AllDeclarations => _allDeclarations ??= [.. _files.SelectMany(file => TablesOf(file).Declarations)];

        /// <summary>The most names any one node of the tree is exported by.</summary>
        private int MostExports => _tables.Exports.TryLast(out var most) ? most : 0;

        /// <summary>
        /// The id <paramref name="text"/> as the link writes it: the one made for it before, else the one the links this is made
        /// from wrote it by, else a new one - so each id is one string, shared by every edge that names it and by what this
        /// link keeps of the ones before.
        /// </summary>
        private LinkedId Linked(string text)
        {
            if (_ids.TryGetValue(text, out var known))
            {
                return known;
            }

            return _ids[text] = _previous?.Held(text) ?? new LinkedId(text);
        }

        /// <summary>The id <paramref name="name"/> names, as the link writes it (<see cref="Linked(string)"/>).</summary>
        private string IdOf(QualifiedName name) => Linked(name.Whole()).Text;

        /// <summary>
        /// The set of candidates of <paramref name="kind"/> whose members are <paramref name="found"/> - each id once, in
        /// ordinal order - made once a link; <see langword="null"/> where they are fewer than two ids, which are no set.
        /// </summary>
        private CodeCandidateSet? SetOf(string kind, IEnumerable<Declaration> found)
        {
            string[] members = [.. found.Select(declaration => declaration.Text).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

            if (members.Length < 2)
            {
                return null;
            }

            var key = new MembersKey(kind, members);

            if (_setsMade.TryGetValue(key, out var made))
            {
                return made;
            }

            return _setsMade[key] = Known(new CodeCandidateSet(kind, [.. members]));
        }

        /// <summary>
        /// <paramref name="set"/> as the link holds it: the one of its id the link holds, else the one the link it is made from
        /// held, else <paramref name="set"/> - one set, and one string of its id, whether a finding that names it is kept or
        /// made again.
        /// </summary>
        private CodeCandidateSet Known(CodeCandidateSet set)
            => HeldSet(set.Id) ?? _previous?.Output.Sets.GetValueOrDefault(set.Id) ?? set;

        /// <summary>
        /// The set of candidates of id <paramref name="id"/> the link holds as it stands: one the part under way holds, else one
        /// an owner's part the output holds does; none where neither does.
        /// </summary>
        private CodeCandidateSet? HeldSet(string id) => _making?.Set(id) ?? Output.Set(id);

        /// <summary>
        /// Holds <paramref name="set"/> among the sets of candidates of the part under way, once however many edges name it: the
        /// output holds it, with its edge to each member, while any part does (<see cref="KeptOutput.Builder.Replace"/>).
        /// </summary>
        private void Hold(CodeCandidateSet set) => _making!.Hold(set);

        /// <summary>The set of <c>tests</c> whose members are those of <paramref name="calls"/>, a set of <c>calls</c> a test makes: made and held once.</summary>
        private CodeCandidateSet TestsOf(CodeCandidateSet calls)
        {
            if (!_testsOf.TryGetValue(calls.Id, out var tests))
            {
                _testsOf[calls.Id] = tests = Known(new CodeCandidateSet(CodeEdgeKinds.Tests, calls.Members));
            }

            Hold(tests);
            return tests;
        }

        /// <summary>
        /// <paramref name="edge"/>, or - where it names a set of candidates the link holds - an edge like it to each member of
        /// the set: what an edge stands for where each declaration it may be is asked of.
        /// </summary>
        private IEnumerable<CodeEdge> Members(CodeEdge edge)
            => HeldSet(edge.To) is { } set ? set.Members.Select(member => edge with { To = member }) : [edge];

        /// <summary>What a link that is written gathers as it goes (<see cref="Write"/>).</summary>
        private sealed class Writing
        {
            /// <summary>What it gives.</summary>
            public WrittenOutput Output { get; } = new();

            /// <summary>What each file's findings, and each pass, read, by the file it is kept as read by, and whether it is a join of files (<see cref="LinkReads.Read"/>).</summary>
            public List<(string Path, KeptReads Read, bool Joins)> Reads { get; } = [];

            /// <summary>What each reference a read binds what it reads by found, by its file and its place.</summary>
            public Dictionary<(string Path, int At), Finding> Bound { get; } = [];
        }

        /// <summary>One round of the bases (<see cref="Link"/>): which it is, and what it found.</summary>
        private sealed record BaseRound(int Round, BasesFound Found);

        /// <summary>The rounds of the bases the link ran, whether they came back to one before, and what it keeps of its findings: nothing of one that is written.</summary>
        private sealed record PassesMade(List<BasesFound> Rounds, bool Cycled, KeptTable<string, FileFound> Found, KeptTable<int, ImmutableHashSet<(string Path, int At)>> Lasting);

        /// <summary>Finds every reference and makes every pass: what the link answers is in its output then, whichever keeps it.</summary>
        private PassesMade Make()
        {
            var changed = Changed();
            _grown?.Files.AddRange(_previous is null ? _files : _touched.Select(touched => touched.Now).OfType<CodeGraphFile>().Concat(_again));

            // The findings of each file the change touched - every file of a whole link - are made anew; every other file's
            // are the memory's until one of its references is found again.
            foreach (var file in ToFind(bases: true))
            {
                if (file.Extract is { } extract)
                {
                    _foundMade[file.Path] = new FileFound(extract.References.Count);
                }
            }

            // Bases first: a member is looked for in a type's bases, which their own references name - and a base may be
            // named through a base of a base, any number of levels up. So the bases are found a round at a time, each round
            // through the bases the round before found, the first through none, until a round finds what the one before did
            // - a base forty levels up is found in the forty-first - or comes back to bases a round before found, which is
            // a cycle no further round leaves. A round finds again only what read a base that moved; and no base hangs on
            // the order the files come in.
            var rounds = new List<BasesFound>();
            var end = Fixpoint.Run(
                new BaseRound(-1, BasesFound.None),
                round =>
                {
                    var bases = Round(round.Round + 1, changed, rounds);
                    rounds.Add(bases);
                    return new FixpointStep<BaseRound>(new BaseRound(round.Round + 1, bases), Done: false);
                },
                round => round.Found.Sum.ToString());

            _bases = end.State.Found.Bases;
            Forget();

            var moved = OthersMoved(rounds);
            KeptTable<string, FileFound> found;
            KeptTable<int, ImmutableHashSet<(string Path, int At)>> lasting;

            if (_writing is null)
            {
                Others(changed, moved);
                (found, lasting) = KeptFindings(rounds);
                TakeReferences(rounds.Count - 1);
            }
            else
            {
                (found, lasting) = KeptFindings(rounds);
                _histories.Clear();
                WriteReferences(rounds.Count - 1);
            }

            // The passes made of each file alone are made again where the change reaches them (PassFiles). The dispatches of
            // each type come after both the references and the files' passes, whose base edges they read, and before the
            // tests; the keys' join of each node that reads comes after the files' join, whose reads it follows.
            // The files' join: of a link made again, the one the link it is made from kept, changed by the paths its change
            // touched alone; each file's part of it is one of the passes of each file alone, made again where the change
            // touched the file or altered what its lookups read.
            _join = _previous is null ? CodeFileJoin.Join([.. _files]) : _previous.Join.Changed(_touched.Select(touched => (touched.Path, touched.Now)));
            _joinBound = (_previous?.JoinBound ?? KeptTable<string, JoinGiven>.Whole(new Dictionary<string, JoinGiven>(StringComparer.Ordinal), StringComparer.Ordinal)).ToBuilder();
            _joinReaders = (_previous?.JoinReaders ?? KeptTable<string, ImmutableSortedSet<string>>.Whole(new Dictionary<string, ImmutableSortedSet<string>>(StringComparer.Ordinal), StringComparer.Ordinal)).ToBuilder();

            foreach (var gone in _touched.Where(touched => touched.Now is null))
            {
                Given(gone.Path, null);
            }

            var reached = _previous is null ? [] : _passReaders!.Readers([.. changed, .. moved, .. _join.Altered.Select(altered => _keys.Known((int)ReadOf(altered.Lookup), altered.Key)).OfType<int>()]);
            PassFiles(reached);

            // The edges the passes over edges read that moved since, and the owners that read those leaving a node one leaves.
            var edgesMoved = _output.TakeMoved();

            if (_previous is not null)
            {
                reached.UnionWith(_passReaders!.Readers(KeysKnown(Read.Edges, edgesMoved.Select(edge => edge.From))));
            }

            Dispatches(reached, edgesMoved);
            Tests(reached, edgesMoved);
            Parts(reached);
            Documents(reached);
            return new(rounds, end.Cycled, found, lasting);
        }

        /// <summary>The link as it is written (<see cref="CodeGraphLinker.Written"/>).</summary>
        public LinkWritten Write()
        {
            Make();

            var declared = DeclaredSymbols();
            var output = _writing!.Output.ToAnswer();
            var symbols = new LinkedSymbols(_byPath, _tables, _join!, output, declared);

            return new(symbols, output, Merged(output.Schemes, declared.Schemes), References, _root, _keyNaming, LinkKeeping.Of([.. _files], _keys, _root, _join!, _writing.Reads, output.GivenOften));
        }

        public CodeGraphLinked Link()
        {
            var (rounds, cycled, found, lasting) = Make();

            // Every edge once, in the one order of edges, as sure as its surest finding (KeptOutput).
            var output = _output.ToImmutable();

            // Each declared id once, where its first declaration stands: the files in their paths' order, each file's nodes in theirs.
            var declared = _part is null ? DeclaredSymbols() : KeptSymbols.Empty;
            var join = _join!;

            // What a link made again changed of the one it was made from, by key: of each file the change touched and each whose
            // names the join moved, each set held or let go, each declared id a touched file held or holds, and each edge, count
            // and sign the output's changes touched, those whose value is another now.
            var symbols = new LinkedSymbols(_byPath, _tables, join, output, declared);
            var touched = _output.Touched;

            if (_grown is { } grown)
            {
                grown.Edges = touched.Edges;
            }

            var change = _previous is null || _part is not null ? null : LinkChange.Between(
                _previous,
                symbols,
                output,
                [.. _touched.Select(file => CodeGraphIds.FileId(file.Path)), .. join.Altered.Where(altered => altered.Lookup == CodeFileJoin.Lookup.Names).Select(altered => CodeGraphIds.FileId(altered.Key)), .. touched.Sets, .. _idsTouched],
                touched.Edges,
                touched.External,
                touched.Signs);

            return new CodeGraphLinked(symbols, output.Edges, output.External, References)
            {
                Signs = output.Signs,
                Change = change,
                Kinds = output.Kinds,
                Schemes = Merged(output.Schemes, declared.Schemes),
                Memory = new LinkMemory(_keys, _read, found, rounds, output, _tables, _readers?.ToImmutable(), lasting, new PassesRead(_passReads.ToImmutable(), _passReaders?.ToImmutable(), _built, _macros), join, _joinBound!.ToImmutable(), _joinReaders!.ToImmutable(), declared, _keyNaming, _root),
                Tabled = _tabled,
                Looked = _looked,
                Cycled = cycled,
                Placed = _placed,
                Taken = _taken,
                Passed = _passed,
                ChainLinks = _chainLinks,
                ExposedFiles = _exposedFiles,
                Join = join,
                Grown = _grown,
            };
        }

        /// <summary>How many nodes of each scheme <paramref name="one"/> and <paramref name="other"/> count together, by scheme in ordinal order: a step each scheme.</summary>
        private static ImmutableSortedDictionary<string, int> Merged(ImmutableSortedDictionary<string, int> one, ImmutableSortedDictionary<string, int> other)
        {
            var merged = one.ToBuilder();

            foreach (var (scheme, count) in other)
            {
                KeptCounts.Add(merged, scheme, count);
            }

            return merged.ToImmutable();
        }

        /// <summary>
        /// The node of each id the tree declares (<see cref="KeptSymbols"/>), each at its first declaration by one rule
        /// (<see cref="Declare"/>): of a whole link, each id of every file's declarations put in once, a step each declaration;
        /// of a link made again, the memory's, made again for each id a file the change touched held or holds - a step each of
        /// each file, and a step each id - in two steps over every file the change touched: first each such id's old place taken
        /// out and the changed files put in or taken out of its files, then each one put in at its place. A declaration put in
        /// or taken out shifts the place of every one after it in its file, so an id's new place may be another's old one: taken
        /// out first, every old place goes before any new one comes, in any file, in any order of the ids.
        /// </summary>
        private KeptSymbols DeclaredSymbols()
        {
            if (_previous is null)
            {
                var (whole, kept, counted) = (KeptSymbols.Empty.Declared.ToBuilder(), KeptSymbols.Empty.Kept.ToBuilder(), KeptCounts.None.ToBuilder());

                foreach (var declaration in Work.Each(AllDeclarations))
                {
                    if (!kept.ContainsKey(declaration.Text))
                    {
                        Declare(whole, kept, counted, declaration.Id, declaration.Text, ImmutableList.CreateRange(_tables.Ids[declaration.Id].Select(part => part.File.Path).Distinct(StringComparer.Ordinal)));
                    }
                }

                return new KeptSymbols(whole.ToImmutable(), kept.ToImmutable(), counted.ToImmutable());
            }

            var (declared, held, schemes) = (_previous.Symbols.Declared.ToBuilder(), _previous.Symbols.Kept.ToBuilder(), _previous.Symbols.Schemes.ToBuilder());

            // Each id a changed file held or holds, with its files as the change leaves them, its old place out of every table.
            var touched = new Dictionary<string, (QualifiedName Id, ImmutableList<string> Paths)>(StringComparer.Ordinal);

            foreach (var (was, now) in _tablesChanged)
            {
                var path = (now ?? was)!.File.Path;

                foreach (var id in Work.Each((was?.Ids?.Keys ?? Enumerable.Empty<QualifiedName>()).Union(now?.Ids?.Keys ?? Enumerable.Empty<QualifiedName>())))
                {
                    var text = id.Whole();

                    if (!touched.TryGetValue(text, out var ofId))
                    {
                        _idsTouched.Add(text);
                        ofId = (id, []);

                        if (held.TryGetValue(text, out var before))
                        {
                            ofId.Paths = before.Paths;
                            declared.Remove((before.Path, before.At));
                            held.Remove(text);
                            KeptCounts.Add(schemes, CodeGraphIds.Scheme(text), -1);
                        }
                    }

                    // The file is put in the id's files where it declares the id now alone, and taken out where it did before alone.
                    var at = ofId.Paths.BinarySearch(path, StringComparer.Ordinal);

                    if (now?.Ids?.ContainsKey(id) is true && at < 0)
                    {
                        ofId.Paths = ofId.Paths.Insert(~at, path);
                    }
                    else if (now?.Ids?.ContainsKey(id) is not true && at >= 0)
                    {
                        ofId.Paths = ofId.Paths.RemoveAt(at);
                    }

                    touched[text] = ofId;
                }
            }

            // Each such id still declared put in at its first declaration's place, every old place being out already.
            foreach (var (text, (id, paths)) in Work.Each(touched))
            {
                Declare(declared, held, schemes, id, text, paths);
            }

            return new KeptSymbols(declared.ToImmutable(), held.ToImmutable(), schemes.ToImmutable());
        }

        /// <summary>
        /// <paramref name="id"/>, whose text is <paramref name="text"/>, put in at its first declaration's place - the first of
        /// its declarations as the tables keep them (<see cref="LinkTables.Ids"/>: the files in their paths' order, each file's
        /// in its nodes' order) - with <paramref name="paths"/>, the files that declare it: the one rule of the node an id's
        /// symbol stands at, a whole link's and a link made again's alike. Nothing where the tree declares it no more.
        /// </summary>
        /// <param name="declared">Each id's node by its place, being made.</param>
        /// <param name="held">Each id's place and files by its text, being made.</param>
        /// <param name="schemes">How many ids each scheme names, being made.</param>
        /// <param name="id">The id.</param>
        /// <param name="text">The id's text.</param>
        /// <param name="paths">The files that declare it, in their paths' order.</param>
        private void Declare(
            ImmutableSortedDictionary<(string Path, int At), CodeGraphSymbol>.Builder declared,
            ImmutableDictionary<string, KeptSymbol>.Builder held,
            ImmutableSortedDictionary<string, int>.Builder schemes,
            QualifiedName id,
            string text,
            ImmutableList<string> paths)
        {
            if (_tables.Ids[id] is { Count: > 0 } parts)
            {
                var first = parts[0];
                held[text] = new KeptSymbol(first.File.Path, first.At, paths);
                declared.Add((first.File.Path, first.At), new CodeGraphSymbol(first.Text, first.Node.Kind, paths));
                KeptCounts.Add(schemes, CodeGraphIds.Scheme(text), 1);
            }
        }

        /// <summary>
        /// One round of the bases: each base's reference found through the bases the round before found - none for the first
        /// - and the bases that gives, by type. A reference keeps what it found where finding it again would find the same:
        /// what the link this is made from found in the same round, where its file did not change and it read nothing
        /// <paramref name="changed"/> holds, nor a type whose bases that round was given otherwise; else what it found in the
        /// round before, where it read no type whose bases moved between the two rounds. Only the references that may hold
        /// otherwise than the link made from are looked at (<see cref="CodeGraphLinked.Looked"/>): each of a file the change
        /// touched - every one of a whole link - each this link holds a finding of its own for, and each whose finding read
        /// what moved, found by what it read (<see cref="ReadIndex{THolder}.Builder.Readers"/>) and never by a walk of every reference;
        /// and the round's bases are made from the same round of the link made from, or from the round before, by the types
        /// they reach alone (<see cref="BasesOfRound"/>).
        /// </summary>
        /// <param name="round">The round, from 0.</param>
        /// <param name="changed">Every key a change altered since the link this is made from.</param>
        /// <param name="rounds">What each round before found.</param>
        private BasesFound Round(int round, HashSet<int> changed, List<BasesFound> rounds)
        {
            var given = round == 0 ? BasesFound.None : rounds[round - 1];
            var previous = _previous is { } memory && round < memory.Rounds.Count ? memory : null;

            // What moved between the bases the round before was given and those this one is, in this link; and between those
            // this round was given in the link this is made from and now, where that link ran this round.
            var moved = new ReadHits(given.Moved.ContainsKey);
            var movedSince = previous is null || round == 0 ? [] : Moved(previous.Rounds[round - 1].Bases, given.Bases, _typesMoved[round - 1]);
            var since = previous is null ? null : new ReadHits(key => changed.Contains(key) || movedSince.Contains(key));

            _bases = given.Bases;
            Forget();

            // Looked at: each base's reference this link holds a finding of its own for - each of a file the change touched
            // among them, from the first round - and, of every other, each whose finding read what moved: since the link made
            // from ran this round, where it did, else since the round before.
            var looked = new SortedSet<(string Path, int At)>(_histories.Keys, BySlot);

            if (round == 0)
            {
                foreach (var file in ToFind(bases: true))
                {
                    looked.UnionWith((TablesOf(file).BaseAt ?? []).Select(at => (file.Path, at)));
                }
            }

            if (_previous is not null)
            {
                looked.UnionWith(ReadersOf(previous is not null ? [.. changed, .. movedSince] : given.Moved.Keys, bases: true));
            }

            var types = new HashSet<QualifiedName>();

            foreach (var slot in looked)
            {
                _looked++;

                var file = _byPath[slot.Path];
                var reference = file.Extract!.References[slot.At];
                var own = _histories.GetValueOrDefault(slot);
                var before = _previous is null || _touchedPaths.Contains(slot.Path) ? null : _previous.Found[slot.Path].Base(slot.At, round);
                var last = round == 0 ? null : BaseAt(slot, round - 1);
                var kept = since is not null && before is not null && !since.Of(before.Reads) ? before : null;

                if (kept is null && last is not null && !moved.Of(last.Reads))
                {
                    kept = last;
                }

                if (kept is null)
                {
                    kept = Find(TablesOf(file).Owners[reference.From], reference, file, slot.At);
                    _resolved.Add((file, slot.At));
                    _readers?.Hold(slot, kept.Reads);
                }

                // What the reference holds where a round does not look at it: what the link made from found in this round,
                // where it ran it, else what this one found in the round before.
                var standing = previous is not null ? before : last;

                if (own is null)
                {
                    if (ReferenceEquals(kept, standing))
                    {
                        continue;
                    }

                    _histories[slot] = own = [.. Enumerable.Range(0, round).Select(at => BaseAt(slot, at))];
                }

                own.Add(kept);

                if (!ReferenceEquals(kept, standing))
                {
                    types.Add(reference.From);
                }
            }

            // A type the change gave or took a base's reference of is made again in each round made from the link made from.
            if (previous is not null)
            {
                foreach (var (was, now) in _tablesChanged.Concat(_again.Select(file => ((FileTables?)null, (FileTables?)TablesOf(file)))))
                {
                    types.UnionWith((was?.BaseSlots?.Keys ?? Enumerable.Empty<QualifiedName>()).Concat(now?.BaseSlots?.Keys ?? Enumerable.Empty<QualifiedName>()));
                }
            }

            _typesMoved.Add(types);
            return BasesOfRound(round, previous, given, types);
        }

        /// <summary>
        /// What round <paramref name="round"/> found, of what each base's reference found in it: every type's bases made whole
        /// in the first round of a whole link; else those of the same round of the link made from (<paramref name="previous"/>),
        /// where it ran it, or of the round before (<paramref name="given"/>), with each of <paramref name="types"/> made again -
        /// a step each of their references - and with them the types whose bases moved since the round before and the sum,
        /// each type made again put in and taken out of them alone.
        /// </summary>
        private BasesFound BasesOfRound(int round, LinkMemory? previous, BasesFound given, HashSet<QualifiedName> types)
        {
            if (_previous is null && round == 0)
            {
                var whole = new Dictionary<QualifiedName, List<string[]>>();

                foreach (var file in ToFind(bases: true))
                {
                    foreach (var at in TablesOf(file).BaseAt ?? [])
                    {
                        var type = file.Extract!.References[at].From;

                        if (Ranked(whole.GetValueOrDefault(type), BaseAt((file.Path, at), 0)) is { } ranks)
                        {
                            whole[type] = ranks;
                        }
                    }
                }

                var (sum, first) = (default(OrderFreeSum), ImmutableDictionary.CreateBuilder<int, QualifiedName>());

                foreach (var (type, ranks) in whole)
                {
                    sum = sum.Plus(Digested(type, ranks));
                    first[_keys.Of((int)Read.Bases, type)] = type;
                }

                return new BasesFound(KeptTable<QualifiedName, List<string[]>>.Whole(whole), first.ToImmutable(), sum);
            }

            var from = previous is not null ? previous.Rounds[round] : given;
            var bases = from.Bases.ToBuilder();
            var total = from.Sum;

            foreach (var type in types)
            {
                var (was, now) = (from.Bases.GetValueOrDefault(type), RanksOf(type, round));

                if (was is not null)
                {
                    total = total.Minus(Digested(type, was));
                }

                if (now is null)
                {
                    bases.Remove(type);
                }
                else
                {
                    bases.Set(type, now);
                    total = total.Plus(Digested(type, now));
                }
            }

            var made = bases.ToImmutable();

            // The types moved since the round before: those of the same round of the link made from, but each made again here
            // or in the round before told again; else each made again here that moved.
            var moves = (previous is not null ? previous.Rounds[round].Moved : ImmutableDictionary<int, QualifiedName>.Empty).ToBuilder();

            foreach (var type in previous is not null && round > 0 ? types.Concat(_typesMoved[round - 1]) : types)
            {
                var key = _keys.Of((int)Read.Bases, type);

                if (Ranks(given.Bases.GetValueOrDefault(type)) != Ranks(made.GetValueOrDefault(type)))
                {
                    moves[key] = type;
                }
                else
                {
                    moves.Remove(key);
                }
            }

            return new BasesFound(made, moves.ToImmutable(), total);
        }

        /// <summary>The bases of the type <paramref name="type"/> in round <paramref name="round"/>, of what each of its bases' references found in it, in the order a whole link meets them; none where they found none.</summary>
        private List<string[]>? RanksOf(QualifiedName type, int round)
        {
            List<string[]>? ranks = null;

            foreach (var slot in _tables.BaseSlots[type])
            {
                Work.Step();

                if (IsBased(slot.Path))
                {
                    ranks = Ranked(ranks, BaseAt(slot, round));
                }
            }

            return ranks;
        }

        /// <summary>What the base's reference at <paramref name="slot"/> found in <paramref name="round"/>: what this link found, where it holds a finding of its own for it, else what the link made from did.</summary>
        private Finding BaseAt((string Path, int At) slot, int round)
            => _histories.TryGetValue(slot, out var history) ? history[round] : _previous!.Found[slot.Path].Base(slot.At, round)!;

        /// <summary>The text the sum of a round's bases takes the type <paramref name="type"/>'s bases <paramref name="ranks"/> in by (<see cref="BasesFound.Sum"/>).</summary>
        private static string Digested(QualifiedName type, List<string[]> ranks) => $"{type.Whole()}{FieldEnd}{FieldEnd}{Ranks(ranks)}";

        /// <summary>The keys of each of <paramref name="types"/> whose bases <paramref name="before"/> and <paramref name="after"/> hold otherwise: what a finding that went through one read.</summary>
        private HashSet<int> Moved(KeptTable<QualifiedName, List<string[]>> before, KeptTable<QualifiedName, List<string[]>> after, IEnumerable<QualifiedName> types)
            => [.. types.Where(type => Ranks(before.GetValueOrDefault(type)) != Ranks(after.GetValueOrDefault(type))).Select(type => _keys.Of((int)Read.Bases, type))];

        /// <summary>
        /// The keys of the types whose bases the last round of this link found otherwise than the last of the link it is made
        /// from: of the types each round of the two made again or moved past the rounds the other ran alone - none for a whole
        /// link.
        /// </summary>
        private HashSet<int> OthersMoved(List<BasesFound> rounds)
        {
            if (_previous is not { } previous)
            {
                _grown?.Types.UnionWith(rounds[^1].Bases.Pairs.Select(pair => pair.Key));
                return [];
            }

            var (made, held) = (rounds.Count, previous.Rounds.Count);
            var types = new HashSet<QualifiedName>(_typesMoved[Math.Min(made, held) - 1]);

            for (var round = held; round < made; round++)
            {
                types.UnionWith(_typesMoved[round]);
            }

            for (var round = made; round < held; round++)
            {
                types.UnionWith(previous.Rounds[round].Moved.Values);
            }

            _grown?.Types.UnionWith(types);
            return Moved(previous.Rounds[^1].Bases, rounds[^1].Bases, types);
        }

        /// <summary>
        /// The references whose finding read any of <paramref name="keys"/> (<see cref="ReadIndex{THolder}.Builder.Readers"/>) - those that
        /// name a base where <paramref name="bases"/>, else every other - of the files no change touched.
        /// </summary>
        private IEnumerable<(string Path, int At)> ReadersOf(IEnumerable<int> keys, bool bases)
            => _readers!.Readers(keys).Where(slot => !_touchedPaths.Contains(slot.Path)
                && _byPath.TryGetValue(slot.Path, out var file) && file.Extract is { } extract && slot.At < extract.References.Count
                && IsBase(extract.References[slot.At].Kind) == bases);

        /// <summary>What the references of the file at <paramref name="path"/> found: this link's own where it holds them, else the memory's; none for a file with no extract.</summary>
        private FileFound? FoundOf(string path)
            => _foundMade.TryGetValue(path, out var made) ? made
                : _previous is null || _touchedPaths.Contains(path) ? null
                : _previous.Found.GetValueOrDefault(path);

        /// <summary>What the reference at <paramref name="at"/> of the file at <paramref name="path"/>, one that names no base, found; none where the file holds none there. Of a link that is written, of those a read binds what it reads by alone.</summary>
        private Finding? FindingAt(string path, int at)
            => _writing is { } writing ? writing.Bound.GetValueOrDefault((path, at))
                : FoundOf(path) is { } found && at < found.Count ? found.Other(at) : null;

        /// <summary>The findings of the file at <paramref name="path"/> this link changes: its own, made a copy of the memory's the first time it changes one.</summary>
        private FileFound Owned(string path)
            => _foundMade.TryGetValue(path, out var made) ? made : _foundMade[path] = _previous!.Found[path].Copy();

        /// <summary>
        /// Takes what the references of each file found whose take may give otherwise than the output holds
        /// (<see cref="TakenOf"/>): every file of a whole link; of a link made again, each file the change touched - the part
        /// of one gone taken out - and each whose findings this link found or kept otherwise (<see cref="Owned"/>, the one door a
        /// finding changes by), a step each, whatever else the tree holds. A take reads nothing else a change may alter: what it
        /// asks of a declaration found (<see cref="ForConstants"/>) is part of what the finding read of it.
        /// </summary>
        /// <param name="round">The last round of the bases.</param>
        private void TakeReferences(int round)
        {
            if (_previous is null)
            {
                var parts = new List<(OutputOwner Owner, OwnedOutput Part)>();

                foreach (var file in ToFind(bases: true))
                {
                    if (TakenOf(file, round) is { } taken)
                    {
                        parts.Add((OutputOwner.ReferencesOf(file.Path), taken));
                    }
                }

                _output = KeptOutput.Whole(parts).ToBuilder();
                _output.Replaced = _grown?.Owners;

                foreach (var (owner, part) in _grown is null ? [] : parts)
                {
                    _grown!.Owners[owner] = (null, part);
                }

                return;
            }

            var paths = new HashSet<string>(_touchedPaths.Concat(_foundMade.Keys), StringComparer.Ordinal);

            foreach (var path in paths)
            {
                _output.Replace(OutputOwner.ReferencesOf(path), _byPath.TryGetValue(path, out var file) ? TakenOf(file, round) : null);
            }
        }

        /// <summary>
        /// What the references of <paramref name="file"/> found, taken (<see cref="Take"/>) as the file's part of the link's
        /// output (<see cref="OutputOwner.ReferencesOf"/>): each base's as the last round of the bases found it, then each
        /// other's - of a use that names a type only to read its constants through it (<see cref="ForConstants"/>), its counts
        /// alone - counted (<see cref="CodeGraphLinked.Taken"/>); none where the file holds no extract.
        /// </summary>
        private OwnedOutput? TakenOf(CodeGraphFile file, int round)
        {
            if (file.Extract is not { } extract || FoundOf(file.Path) is not { } found)
            {
                return null;
            }

            _taken++;
            _making = new OwnedOutput.Builder();

            var references = extract.References;
            var owners = TablesOf(file).Owners;

            foreach (var at in TablesOf(file).BaseAt ?? [])
            {
                Take(owners[references[at].From], found.Base(at, round)!, references[at]);
            }

            var findings = new Finding?[references.Count];

            for (var at = 0; at < references.Count; at++)
            {
                Work.Step();
                findings[at] = IsBase(references[at].Kind) ? null : found.Other(at);
            }

            var forConstants = ForConstants(references, findings);

            for (var at = 0; at < references.Count; at++)
            {
                if (findings[at] is { } kept)
                {
                    Take(owners[references[at].From], forConstants.Contains(at) ? kept with { Edges = [], Sets = [] } : kept, references[at]);
                }
            }

            var taken = _making.ToOwned();
            _making = null;
            return taken;
        }

        /// <summary>
        /// Finds each reference that names no base, through the bases the last round found - or keeps what the link it is
        /// made from found for it, where its file did not change and it read nothing <paramref name="changed"/> or
        /// <paramref name="moved"/> holds. Only the references that may find otherwise are looked at
        /// (<see cref="CodeGraphLinked.Looked"/>): each of a file the change touched - every one of a whole link - and each
        /// whose finding read what changed or moved, found by what it read (<see cref="ReadIndex{THolder}.Builder.Readers"/>). What each
        /// found is taken after (<see cref="TakeReferences"/>).
        /// </summary>
        private void Others(HashSet<int> changed, HashSet<int> moved)
        {
            if (_previous is null)
            {
                foreach (var file in ToFind(bases: false))
                {
                    OthersOf(file);
                }

                return;
            }

            var hits = new ReadHits(key => changed.Contains(key) || moved.Contains(key));
            var looked = new SortedSet<(string Path, int At)>(BySlot);

            foreach (var file in ToFind(bases: false))
            {
                for (var at = 0; at < (file.Extract?.References.Count ?? 0); at++)
                {
                    if (!IsBase(file.Extract!.References[at].Kind))
                    {
                        looked.Add((file.Path, at));
                    }
                }
            }

            looked.UnionWith(ReadersOf([.. changed, .. moved], bases: false));

            foreach (var slot in looked)
            {
                _looked++;

                var kept = FoundOf(slot.Path)!.Other(slot.At);

                if (kept is not null && !hits.Of(kept.Reads))
                {
                    continue;
                }

                var file = _byPath[slot.Path];
                var reference = file.Extract!.References[slot.At];
                var found = Find(TablesOf(file).Owners[reference.From], reference, file, slot.At);

                Owned(slot.Path).SetOther(slot.At, found);
                _resolved.Add((file, slot.At));
                _readers?.Hold(slot, found.Reads);

                if (kept is not null && !ReferenceEquals(kept.Reads, found.Reads))
                {
                    _readers!.Release(slot, kept.Reads);
                }
            }
        }

        /// <summary>Finds, for a whole link, each reference of <paramref name="file"/> that names no base, in their order.</summary>
        private void OthersOf(CodeGraphFile file)
        {
            if (file.Extract is not { } extract)
            {
                return;
            }

            var (found, owners) = (_foundMade[file.Path], TablesOf(file).Owners);

            for (var at = 0; at < extract.References.Count; at++)
            {
                if (extract.References[at] is not { } reference || IsBase(reference.Kind))
                {
                    continue;
                }

                _looked++;
                _others++;
                var finding = Find(owners[reference.From], reference, file, at);
                found.SetOther(at, finding);
                _readers?.Hold((file.Path, at), finding.Reads);
            }
        }

        /// <summary>
        /// Finds and takes the references of each file in turn, for a link that is written: once a file's are taken (<see cref="TakenOf"/>) what they read is
        /// gathered as the file's, and what they found is let go of - but what a read of it binds is found by (<see cref="BoundTypes"/>).
        /// </summary>
        /// <param name="round">The last round of the bases.</param>
        private void WriteReferences(int round)
        {
            foreach (var file in ToFind(bases: true))
            {
                if (file.Extract is not { } extract)
                {
                    continue;
                }

                OthersOf(file);
                Output.Replace(OutputOwner.ReferencesOf(file.Path), TakenOf(file, round));

                var found = _foundMade[file.Path];
                var reading = new Reading();

                for (var at = 0; at < found.Count; at++)
                {
                    foreach (var finding in found.Held(at))
                    {
                        reading.Keys.UnionWith(finding.Reads.Keys);
                        reading.Through.UnionWith(finding.Reads.Through);
                    }
                }

                foreach (var at in Work.Each(extract.Binds))
                {
                    if (found.Other(at) is { } bound)
                    {
                        _writing!.Bound[(file.Path, at)] = bound;
                    }
                }

                _writing!.Reads.Add((file.Path, reading.Kept(), false));
                _foundMade.Remove(file.Path);
            }
        }

        /// <summary>
        /// What the link keeps of its findings for one made from it (<see cref="LinkMemory.Found"/>, <see cref="LinkMemory.Lasting"/>),
        /// before any is taken (<see cref="TakeReferences"/>): each base's reference
        /// this link holds a finding of its own for given what it found in each of the <paramref name="rounds"/>' rounds, cut
        /// after the last it changed in (<see cref="Cut"/>); each one that held more rounds than this link ran cut to them, so
        /// a round past what a reference holds found what its last one did whichever link reads it; and each finding a
        /// reference held and holds no more let go of in the index of what findings read - the files the change touched
        /// letting go of all theirs. A step each reference this link found or kept otherwise, and each of a file the change
        /// touched, whatever else the tree holds.
        /// </summary>
        private (KeptTable<string, FileFound> Found, KeptTable<int, ImmutableHashSet<(string Path, int At)>> Lasting) KeptFindings(List<BasesFound> rounds)
        {
            var count = rounds.Count;
            var lasting = (_previous?.Lasting ?? NoneLasting).ToBuilder();

            foreach (var path in _touchedPaths)
            {
                if (_previous!.Found.GetValueOrDefault(path) is not { } was)
                {
                    continue;
                }

                for (var at = 0; at < was.Count; at++)
                {
                    Work.Step();
                    LetGo((path, at), was.Held(at), []);
                    Last(lasting, (path, at), was.Rounds(at)?.Count ?? 0, 0);
                }
            }

            foreach (var (slot, history) in _histories)
            {
                var cut = Cut(history, count);
                var before = _previous is null || _touchedPaths.Contains(slot.Path) ? null : _previous.Found[slot.Path].Rounds(slot.At);

                Owned(slot.Path).SetRounds(slot.At, cut);
                LetGo(slot, before ?? [], cut);
                Last(lasting, slot, before?.Count ?? 0, cut.Length);
            }

            // A link that ran fewer rounds than the one it is made from cuts each base's reference that held more to them.
            for (var length = count + 1; length <= (_previous?.Rounds.Count ?? 0); length++)
            {
                foreach (var slot in _previous!.Lasting.GetValueOrDefault(length) ?? [])
                {
                    if (_touchedPaths.Contains(slot.Path) || _histories.ContainsKey(slot))
                    {
                        continue;
                    }

                    var before = _previous.Found[slot.Path].Rounds(slot.At)!;
                    var cut = Cut(before, count);

                    Owned(slot.Path).SetRounds(slot.At, cut);
                    LetGo(slot, before, cut);
                    Last(lasting, slot, before.Count, cut.Length);
                }
            }

            KeptTable<string, FileFound> found;

            if (_previous is null)
            {
                found = KeptTable<string, FileFound>.Whole(_foundMade, StringComparer.Ordinal);
            }
            else
            {
                var changing = _previous.Found.ToBuilder();

                foreach (var path in _touchedPaths)
                {
                    if (!_foundMade.ContainsKey(path))
                    {
                        changing.Remove(path);
                    }
                }

                foreach (var (path, made) in _foundMade)
                {
                    changing.Set(path, made);
                }

                found = changing.ToImmutable();
            }

            return (found, lasting.ToImmutable());
        }

        /// <summary>Lets go of what each finding of <paramref name="before"/> read, where no finding of <paramref name="now"/> the reference at <paramref name="slot"/> holds read it, in the index of what findings read.</summary>
        private void LetGo((string Path, int At) slot, IEnumerable<Finding> before, IReadOnlyCollection<Finding> now)
        {
            var held = now.Select(finding => finding.Reads).ToHashSet<KeptReads>(ReferenceEqualityComparer.Instance);

            foreach (var reads in before.Select(finding => finding.Reads).Distinct<KeptReads>(ReferenceEqualityComparer.Instance))
            {
                Work.Step();

                if (!held.Contains(reads))
                {
                    _readers?.Release(slot, reads);
                }
            }
        }

        /// <summary>Holds the base's reference at <paramref name="slot"/> among those of <paramref name="now"/> rounds in <paramref name="lasting"/>, out of those of <paramref name="was"/>: one of a round or none among none.</summary>
        private static void Last(KeptTable<int, ImmutableHashSet<(string Path, int At)>>.Builder lasting, (string Path, int At) slot, int was, int now)
        {
            if (was == now)
            {
                return;
            }

            if (was > 1 && lasting.TryGetValue(was, out var held))
            {
                if (held.Remove(slot) is { IsEmpty: false } left)
                {
                    lasting.Set(was, left);
                }
                else
                {
                    lasting.Remove(was);
                }
            }

            if (now > 1)
            {
                lasting.Set(now, (lasting.TryGetValue(now, out var holding) ? holding : []).Add(slot));
            }
        }

        /// <summary>
        /// What a base's reference found in each of the first <paramref name="count"/> rounds of <paramref name="rounds"/>, cut
        /// after the last it changed in: a round past them found what that one did.
        /// </summary>
        private static Finding[] Cut(IReadOnlyList<Finding> rounds, int count)
        {
            var length = Math.Min(rounds.Count, count);

            while (length > 1 && ReferenceEquals(rounds[length - 1], rounds[length - 2]))
            {
                length--;
            }

            return [.. rounds.Take(length)];
        }

        /// <summary>No base's reference whose findings change after the first round: what a whole link's memory is made from.</summary>
        private static readonly KeptTable<int, ImmutableHashSet<(string Path, int At)>> NoneLasting = KeptTable<int, ImmutableHashSet<(string Path, int At)>>.Whole(new Dictionary<int, ImmutableHashSet<(string Path, int At)>>());

        /// <summary>The order of references by their file's path, ordinal, and their place among its references: the order a whole link finds them in.</summary>
        private static readonly Comparer<(string Path, int At)> BySlot = Comparer<(string Path, int At)>.Create(
            static (one, other) => string.CompareOrdinal(one.Path, other.Path) is var path and not 0 ? path : one.At.CompareTo(other.At));

        /// <summary>
        /// Of <paramref name="references"/>, a file's, by what each found (<paramref name="findings"/>), the uses that name a
        /// type only to read its constants through it: a use whose every edge is to a type, which qualifies one reference or
        /// more as a link of their chains (<see cref="ExtractQualifier.Link"/>) and nothing else - each of which found
        /// constants alone, fixed where they are declared and the type's (<see cref="CodeModifiers.Constant"/>). Such a use
        /// names the type for nothing a change of it does: what reads a constant reads its value, which its own edge to the
        /// constant carries, and makes no value of the type - so the use makes no edge of its own, and a change of the type
        /// reaches it only through a constant it reads. Each reference is read once, and each link once.
        /// </summary>
        private HashSet<int> ForConstants(IReadOnlyList<ExtractReference> references, Finding?[] findings)
        {
            var qualified = new Dictionary<int, List<int>>();

            for (var at = 0; at < references.Count; at++)
            {
                if (references[at].Qualifier is { } qualifier && (qualifier.Link ?? qualifier.Or?.Link) is { } link && link >= 0 && link < at)
                {
                    (qualified.TryGetValue(link, out var by) ? by : qualified[link] = []).Add(at);
                }
            }

            var only = new HashSet<int>();

            foreach (var (link, by) in qualified)
            {
                if (references[link].Kind == CodeEdgeKinds.Uses
                    && findings[link] is { } named && FoundBy(named) is { Count: > 0 } types && types.All(type => type.Node.Kind == CodeNodeKinds.Type)
                    && by.All(at => findings[at] is { } reads && FoundBy(reads) is { Count: > 0 } constants
                        && constants.All(constant => constant.Node.Kind == CodeNodeKinds.Member && constant.Node.Modifiers.Contains(CodeModifiers.Constant, StringComparer.Ordinal))))
                {
                    only.Add(link);
                }
            }

            return only;
        }

        /// <summary>
        /// The declarations <paramref name="finding"/>'s edges are to - each member of a set of candidates one is to - none where
        /// one is to what the repository declares no node of. What it asks of them - their kind, their modifiers - is part of
        /// what the finding read of each, by whichever key reached it (<see cref="Changed"/>), so a change of it finds the
        /// reference again.
        /// </summary>
        private List<Declaration> FoundBy(Finding finding)
        {
            var found = new List<Declaration>();

            foreach (var edge in finding.Edges)
            {
                foreach (var id in finding.Sets.FirstOrDefault(set => string.Equals(set.Id, edge.To, StringComparison.Ordinal))?.Members ?? [edge.To])
                {
                    if (!_tables.Ids.TryGetValue(QualifiedName.Of(id), out var parts) || parts.Count == 0)
                    {
                        return [];
                    }

                    found.Add(parts[0]);
                }
            }

            return found;
        }

        /// <summary>
        /// <paramref name="ranks"/>, a type's bases so far - none before the first of its bases' references found any - with
        /// what one more of them found: a mixin's findings a rank of their own, nearer than every base named before it; an
        /// implemented base's joining the rank before the last, an inherited one's the last - each empty while the type names
        /// none - as <see cref="BaseRanksOf"/> ranks them. Made anew where it was none, else changed in place.
        /// </summary>
        private static List<string[]>? Ranked(List<string[]>? ranks, Finding finding)
        {
            if (finding.Edges.Count == 0)
            {
                return ranks;
            }

            var found = finding.Edges.SelectMany(edge => finding.Sets.FirstOrDefault(set => string.Equals(set.Id, edge.To, StringComparison.Ordinal))?.Members ?? [edge.To]).ToArray();

            ranks ??= [[], []];

            var kind = finding.Edges[0].Kind;

            if (kind == CodeEdgeKinds.MixesIn)
            {
                ranks.Insert(0, found);
            }
            else
            {
                var at = kind == CodeEdgeKinds.Implements ? ranks.Count - 2 : ranks.Count - 1;
                ranks[at] = [.. ranks[at], .. found];
            }

            return ranks;
        }

        /// <summary>Takes what one reference found: its edges and its counts.</summary>
        private void Take(Declaration from, Finding finding, ExtractReference reference)
        {
            foreach (var set in finding.Sets)
            {
                Hold(set);
            }

            foreach (var edge in finding.Edges)
            {
                _making!.Edge(edge);
            }

            // A use that names nothing the repository declares is the common case - a member of a type the repository
            // does not hold, a value of the language's own - and says nothing of how sure the graph is of what it does
            // declare: a use is recall, never a doubt, so its findings count nowhere the unsureness of a node or a file
            // is read from. But for one of what the graph cannot see - what a source generator may write, a declaration of
            // the repository no file of the graph holds (Bound): its sign, the only one a use gives, is a doubt where it is named,
            // as any reference's is. A reference that asked whether a declaration is there, and found none
            // (<see cref="ExtractReference.Probe"/>), is no external callee: nothing it depends on is missing.
            if (!CodeEdgeKinds.Recall(reference.Kind) && finding.External && !reference.Probe)
            {
                _making!.External(from.Text);
            }

            if (finding.Sign is { } sign)
            {
                Signed(from.Text, sign);
            }
        }

        /// <summary>Keeps <paramref name="sign"/> among those the node <paramref name="id"/> gave in the part under way, each once.</summary>
        private void Signed(string id, string sign) => _making!.Sign(id, sign);

        /// <summary>What a written name or a chain was found to be while other bases were known may be otherwise now.</summary>
        private void Forget()
        {
            _containersFound.Clear();
            _foldedContainers.Clear();
            _foldedInScope.Clear();
            _broken.Clear();
            _chainContainersFound.Clear();
            _extended.Clear();
            _constructs.Clear();
            _unshown.Clear();
            _chains = NewChains();
            _aliases = NewAliases();
            _chainSteps.Clear();
        }

        /// <summary>
        /// Makes the passes made of each file alone (<see cref="OutputOwner.FilePasses"/>) - its declarations' structure, its
        /// imports, the edges its compiler says first of every file, what its prototypes declare, what it gives the files' join
        /// (<see cref="JoinOf"/>) - each file's each pass the
        /// part of its owner, made under what it reads (<see cref="Pass"/>): every file's of a whole link; of a link made
        /// again, each of a file the change touched - the part of one gone taken out - each <paramref name="reached"/> holds,
        /// found by what it read (<see cref="ReadIndex{THolder}.Builder.Readers"/>) and never by a walk of every file, and the
        /// said edges of each file that says one first now or did before (<see cref="SaidMoved"/>): a step each, whatever else
        /// the tree holds (<see cref="CodeGraphLinked.Passed"/>).
        /// </summary>
        /// <param name="reached">The owners whose reads hold a key a change altered since the link this is made from, or one of a type whose bases moved since.</param>
        private void PassFiles(HashSet<OutputOwner> reached)
        {
            if (_previous is null)
            {
                foreach (var file in ToFind(bases: false))
                {
                    foreach (var pass in OutputOwner.FilePasses)
                    {
                        Pass(new OutputOwner(pass, file.Path));
                    }
                }

                foreach (var path in ((IEnumerable<string>?)_part?.Joined ?? []).Where(path => IsJoinedAlone(path) && _byPath.ContainsKey(path)).Order(StringComparer.Ordinal))
                {
                    Pass(new OutputOwner(OutputOwner.Joins, path));
                }

                return;
            }

            var owners = reached.Where(owner => OutputOwner.FilePasses.Contains(owner.Pass)).ToHashSet();

            foreach (var path in _touchedPaths.Where(IsFound))
            {
                owners.UnionWith(OutputOwner.FilePasses.Select(pass => new OutputOwner(pass, path)));
            }

            owners.UnionWith(_touchedPaths.Where(IsJoinedAlone).Select(path => new OutputOwner(OutputOwner.Joins, path)));
            owners.UnionWith(SaidMoved().Where(IsFound).Select(path => new OutputOwner(OutputOwner.Said, path)));

            foreach (var owner in owners)
            {
                Pass(owner);
            }
        }

        /// <summary>
        /// Makes the part of <paramref name="owner"/> - a pass of one file, the dispatches of one type, the tests of one test - in
        /// place of the one it gave before, and keeps what making it read in place of what the one before read: what a link made
        /// from this one finds it by (<see cref="PassesRead"/>). An owner that stands for nothing now - its file gone, its type with no base
        /// (<see cref="HasDispatches"/>), no declaration of its id one that may be a test (<see cref="IsMaybeTest"/>) - gives
        /// nothing and reads nothing, so neither its part nor its reads outlast it.
        /// </summary>
        /// <exception cref="ArgumentException">The owner's pass is none of one file, nor one of one node.</exception>
        private void Pass(OutputOwner owner)
        {
            var make = owner.Pass switch
            {
                OutputOwner.Structure => OfFile(owner, Structure),
                OutputOwner.Imports => OfFile(owner, Imports),
                OutputOwner.Said => OfFile(owner, SaidEdges),
                OutputOwner.Declares => OfFile(owner, Declares),
                OutputOwner.Joins => OfFile(owner, JoinOf),
                OutputOwner.Keys => OfFile(owner, KeysOf),
                OutputOwner.Dispatches => HasDispatches(owner.Of) ? () => DispatchesOf(owner.Of) : null,
                OutputOwner.Tests => IsMaybeTest(owner.Of) ? () => TestsFor(owner.Of) : null,
                OutputOwner.Parts => _tables.Parted[QualifiedName.Of(owner.Of)].Count > 0 ? () => PartsNamed(QualifiedName.Of(owner.Of)) : null,
                OutputOwner.Documents => _joinReaders!.TryGetValue(owner.Of, out var readers) ? () => DocumentsOf(owner.Of, readers) : null,
                _ => throw new ArgumentException($"no pass of one file or one node is named '{owner.Pass}'", nameof(owner)),
            };

            _passed++;
            _grown?.Passes.Add(owner);

            var outer = _reads;
            _reads = new Reading();
            _making = new OwnedOutput.Builder();
            make?.Invoke();

            var reads = _reads.Kept();
            _reads = outer;
            Output.Replace(owner, _making.ToOwned());
            _making = null;

            if (_writing is not null)
            {
                if (!reads.IsNone && LinkReads.FilesOf(owner, _tables, _joinReaders!.TryGetValue(owner.Of, out var given) ? given : null).FirstOrDefault() is { } path)
                {
                    _writing.Reads.Add((path, reads, OutputOwner.IsOfJoins(owner.Pass)));
                }

                return;
            }

            if (_passReads.TryGetValue(owner, out var was))
            {
                _passReaders?.Release(owner, was);
                _passReads.Remove(owner);
            }

            if (!reads.IsNone)
            {
                _passReaders?.Hold(owner, reads);
                _passReads.Set(owner, reads);
            }
        }

        /// <summary>
        /// What <paramref name="file"/> gives the files' join (<see cref="CodeFileJoin.FileOf"/>), each edge naming its nodes by
        /// the link's one string of each id, as every other edge does; each set of files it leads to held; what its node shows
        /// of its names kept among the signs; and the reads that bind what they read kept by its path for the keys' join - each
        /// lookup it made read by its key, so a change that alters what it found makes it again.
        /// </summary>
        private void JoinOf(CodeGraphFile file)
        {
            var (edges, bound, sets, signs) = _join!.FileOf(file, (lookup, key) => Touch(ReadOf(lookup), key));

            foreach (var edge in edges)
            {
                _making!.Edge(edge with { From = Linked(edge.From).Text, To = Linked(edge.To).Text });
            }

            foreach (var set in sets)
            {
                _making!.Hold(set);
            }

            foreach (var sign in signs)
            {
                Signed(Linked(CodeGraphIds.FileId(file.Path)).Text, sign);
            }

            // What the keys' join follows of it: the reads that bind what they read, and each other read not in doubt.
            ImmutableArray<CodeEdge> reads = [.. edges.Where(edge => edge.Kind == CodeEdgeKinds.Reads && edge.Confidence != CodeConfidences.Doubted)];

            Given(file.Path, bound.Count + reads.Length > 0 ? new JoinGiven([.. bound], reads) : null);
        }

        /// <summary>
        /// Keeps <paramref name="now"/> as what the join of the file at <paramref name="path"/> gives the keys' join - none
        /// where it gives none, or the file went - in place of what it gave: the file among the readers of each node it gives
        /// reads of now (<see cref="LinkMemory.JoinReaders"/>), and of no other; and each node it gave or gives reads of one
        /// whose keys' join is made again (<see cref="Documents"/>).
        /// </summary>
        private void Given(string path, JoinGiven? now)
        {
            static HashSet<string> Reading(JoinGiven? given)
                => given is null ? [] : [.. given.Bound.Select(read => read.From), .. given.Reads.Select(edge => edge.From)];

            var was = _joinBound!.TryGetValue(path, out var held) ? held : null;

            if (now is null)
            {
                _joinBound.Remove(path);
            }
            else
            {
                _joinBound.Set(path, now);
            }

            var (before, after) = (Reading(was), Reading(now));

            foreach (var from in before.Where(from => !after.Contains(from)))
            {
                Work.Step();
                var readers = _joinReaders!.TryGetValue(from, out var kept) ? kept.Remove(path) : [];

                if (readers.IsEmpty)
                {
                    _joinReaders.Remove(from);
                }
                else
                {
                    _joinReaders.Set(from, readers);
                }
            }

            foreach (var from in after.Where(from => !before.Contains(from)))
            {
                Work.Step();
                _joinReaders!.Set(from, (_joinReaders.TryGetValue(from, out var readers) ? readers : ImmutableSortedSet.Create<string>(StringComparer.Ordinal)).Add(path));
            }

            _readsGiven.UnionWith(before);
            _readsGiven.UnionWith(after);
        }

        /// <summary>The pass <paramref name="make"/> of the file <paramref name="owner"/> is of, where the tree holds it; none where it holds it no more.</summary>
        private Action? OfFile(OutputOwner owner, Action<CodeGraphFile> make)
            => _byPath.TryGetValue(owner.Of, out var file) ? () => make(file) : null;

        /// <summary>
        /// The file that says first an edge a file the change touched says or said (<see cref="LinkTables.Said"/>), and the one
        /// that said it first in the link this is made from, where the two differ: the file whose part makes it now, and the one
        /// whose part made it - a step each such edge the touched files say or said.
        /// </summary>
        private IEnumerable<string> SaidMoved()
        {
            static string? First(IReadOnlyList<string> givers) => givers.Count > 0 ? givers[0] : null;

            foreach (var (was, now) in _tablesChanged)
            {
                foreach (var said in (was?.Said?.Keys ?? Enumerable.Empty<(string From, string To, string Kind)>()).Concat(now?.Said?.Keys ?? Enumerable.Empty<(string From, string To, string Kind)>()))
                {
                    Work.Step();

                    var (before, after) = (First(_previous!.Tables.Said[said]), First(_tables.Said[said]));

                    if (string.Equals(before, after, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (before is not null)
                    {
                        yield return before;
                    }

                    if (after is not null)
                    {
                        yield return after;
                    }
                }
            }
        }

        /// <summary>Each <c>contains</c> edge of a declaration of <paramref name="file"/>, from what it is declared inside: its parent node, or the file.</summary>
        private void Structure(CodeGraphFile file)
        {
            foreach (var declaration in TablesOf(file).Declarations)
            {
                _making!.Edge(new CodeEdge(declaration.Node.Parent is { } parent ? IdOf(parent) : FileIdOf(file.Path), declaration.Text, CodeEdgeKinds.Contains, declaration.Node.Start, CodeConfidences.Exact));
            }
        }

        /// <summary>One reference found - the one at <paramref name="at"/> among <paramref name="file"/>'s - its edges or its count, with every key the finding read.</summary>
        private Finding Find(Declaration from, ExtractReference reference, CodeGraphFile file, int at)
        {
            var outer = _reads;
            _reads = new Reading();

            try
            {
                // What a compiler bound is linked to that alone, by no name (ExtractReference.Targets).
                if (reference.Targets is { } targets)
                {
                    return Bound(from, reference, targets, _reads);
                }

                var foundAll = Found(LookedFrom(from, reference), reference, new ReferenceAt(file, at));
                var (all, confidence, doubt) = foundAll;
                var found = Bodied(all);
                var unseen = false;

                // A file read under build units names what its units see alone (InUnits): a name nothing it sees declares, that a
                // unit it does not see does, is a doubt at the site naming each such declaration - never a link, and never nothing.
                if (found.Count == 0 && OfUnitsUnseen(from, reference) is { Count: > 0 } hidden)
                {
                    (found, unseen) = (Bodied(hidden), true);
                }

                if (found.Count == 0)
                {
                    return new Finding([], External: true, (foundAll.Untyped && !CodeEdgeKinds.Recall(reference.Kind)) || IsUndeclared(from, reference, new ReferenceAt(file, at)) ? CodeGraphLimit.Untyped : SignOf(from, reference, file, found, doubt, foundAll.Generated), _reads.Kept());
                }

                // Several found are candidates for one another, whichever was meant - save where every one of them is (<see cref="Finds.Every"/>);
                // what was found by its name alone where nothing binds it is a doubt at the site, however many (<see cref="Finds.Unbound"/>).
                var several = found.Count > 1 && !foundAll.Every;
                var sure = foundAll.Unbound || unseen ? CodeConfidences.Doubted : several ? CodeConfidences.Candidates : confidence;

                string KindOf(Declaration target) => reference.Kind == CodeEdgeKinds.Calls && target.Node.Kind == CodeNodeKinds.Type ? CodeEdgeKinds.Instantiates : reference.Kind;

                // One found as a candidate - through an import the linker takes as several places - is signed as several are.
                if (!several && sure != CodeConfidences.Candidates)
                {
                    return new Finding([.. found.Select(target => new CodeEdge(from.Text, target.Text, KindOf(target), reference.Line, sure))], External: false, foundAll.Generated ? CodeGraphLimit.Generator : null, _reads.Kept());
                }

                // The candidates of each kind are one set, the reference one edge to it - where they are two ids or more -
                // so a name many declarations share is one node, and each reference of it one edge (<see cref="CodeCandidateSet"/>).
                var edges = new List<CodeEdge>();
                var sets = new List<CodeCandidateSet>();

                foreach (var alike in found.GroupBy(KindOf, StringComparer.Ordinal))
                {
                    if (SetOf(alike.Key, alike) is { } set)
                    {
                        sets.Add(set);
                        edges.Add(new CodeEdge(from.Text, set.Id, alike.Key, reference.Line, sure));
                    }
                    else
                    {
                        edges.AddRange(alike.Select(target => new CodeEdge(from.Text, target.Text, alike.Key, reference.Line, sure)));
                    }
                }

                return new Finding(edges, External: false, SignOf(from, reference, file, found, doubt, foundAll.Generated), _reads.Kept()) { Sets = sets };
            }
            finally
            {
                _reads = outer;
            }
        }

        /// <summary>
        /// The sign <paramref name="reference"/>, made from <paramref name="from"/>, gives of what the graph does not see there
        /// (<see cref="CodeGraphLimit.Signs"/>), told by what it found - nothing, or <paramref name="found"/>, left candidates - and the
        /// way it is written, no language named. Where it found nothing: a fixture no scope of the test declares and no import serving fixtures
        /// holds (<see cref="CodeGraphLimit.UnprovidedFixture"/>); a name, or its qualifier's head, that imports of the file bind and none
        /// of them names a file of the tree (<see cref="CodeGraphLimit.OutsideImport"/>); a name written alone that no import lets, in a
        /// file that binds its names within it (<see cref="CodeGraphLimit.Unbound"/>). Where it left candidates: found through an import
        /// the linker takes as several places, as the place that found it says (<paramref name="doubt"/>, <see cref="ImportDoubt"/>) -
        /// whatever it found there, one or several (<see cref="CodeGraphLimit.CandidateImports"/>) - else
        /// <see cref="CodeGraphLimit.Candidates"/>; never told by the files what it found lies in. None of a probe that found nothing,
        /// which misses nothing, of a use, which is recall and never a doubt - but for what a generator writes, below - nor where
        /// nothing tells why. Read while the finding reads, so a change that would tell otherwise finds the reference again.
        /// <paramref name="file"/> is the file whose references hold it, which a chain written as links is read in. Before all of
        /// these but the probe, of any reference but a file's read by its path (<see cref="CodeEdgeKinds.Reads"/>), a use among them: what a
        /// source generator may write (<see cref="CodeGraphLimit.Generator"/>) - a member none of the parts of a type declared in
        /// parts declares, a member of a type a generator no table names may write, as the place that found it says
        /// (<paramref name="generated"/>), a name written alone in a type declared in parts that names nothing, and, where a
        /// project <paramref name="from"/>'s code sees runs a generator no table names (<see cref="UnknownGenerated"/>), any
        /// reference that names nothing. A use of it is no recall the graph keeps but what it cannot see: the doubt is where it is
        /// named.
        /// </summary>
        private string? SignOf(Declaration from, ExtractReference reference, CodeGraphFile file, IReadOnlyList<Declaration> found, ImportDoubt doubt, bool generated)
        {
            if (found.Count == 0 && reference.Probe)
            {
                return null;
            }

            if (reference.Kind != CodeEdgeKinds.Reads
                && (generated || (found.Count == 0 && ((reference.Qualifier is null && BindsByValue(from) && Selves(from).Any(type => Unshown(type.Id).Written)) || UnknownGenerated(from)))))
            {
                return CodeGraphLimit.Generator;
            }

            if (CodeEdgeKinds.Recall(reference.Kind))
            {
                return null;
            }

            if (found.Count == 0 && reference.Qualifier is { Kind: CodeQualifierKinds.Fixture })
            {
                return CodeGraphLimit.UnprovidedFixture;
            }

            if (found.Count > 0)
            {
                return doubt == ImportDoubt.None ? CodeGraphLimit.Candidates : CodeGraphLimit.CandidateImports;
            }

            var binding = BindingImports(from.File, Head(file, reference));

            return binding.Count > 0 ? binding.All(made => FilesOf(made.Import, made.File).Count == 0) ? CodeGraphLimit.OutsideImport : null
                : reference.Qualifier is null && BoundWithin(from) ? CodeGraphLimit.Unbound
                : null;
        }

        /// <summary>
        /// The imports <paramref name="file"/> makes, or is given, that bind the name <paramref name="reference"/> is reached by: each whose
        /// prefix its qualifier's name - or the name itself, written alone - is, or begins with at a name's boundary
        /// (<see cref="BeginsWith"/>), as an import's prefix is read past the scopes; and, for a name written alone, each with no prefix
        /// that lets it. None of a scope, which binds no name of its own, nor of a directory, which is the scope import of the files under
        /// it and names no file - another file's that every file of the language is given among them - nor where the qualifier names no
        /// head an import could bind - <c>this</c>, a base, a selector, a value by no name.
        /// </summary>
        private List<(ExtractImport Import, CodeGraphFile File)> BindingImports(CodeGraphFile file, ExtractReference reference)
        {
            var written = reference.Qualifier switch
            {
                null => reference.Name,
                { Kind: CodeQualifierKinds.Prefix or CodeQualifierKinds.Type or CodeQualifierKinds.Named or CodeQualifierKinds.Value, Name: { } name } => name.Whole(),
                _ => null,
            };

            return written is null
                ? []
                : [.. ImportsOf(file).Where(made => made.Import.Form is not (CodeImportForms.Scope or CodeImportForms.Directory)
                    && (made.Import.Prefix is { } prefix ? BeginsWith(written, prefix) : reference.Qualifier is null && made.Import.Lets(written)))];
        }

        /// <summary>
        /// <paramref name="reference"/>, of <paramref name="file"/>, where its qualifier writes its names itself; where it is a chain
        /// written as links (<see cref="ExtractQualifier.Link"/>), the reference its first link ends at, whose qualifier writes the
        /// chain's head - a chain is bound where its head is, as its names written out begin with the head's.
        /// </summary>
        private ExtractReference Head(CodeGraphFile file, ExtractReference reference)
            => reference.Qualifier is { Link: { } link } ? file.Extract!.References[HeadOf(file, link)] : reference;

        /// <summary>Whether <paramref name="written"/>, a name of dots, is <paramref name="prefix"/> or begins with it and a dot: the prefix at a name's boundary.</summary>
        private static bool BeginsWith(string written, string prefix)
            => written.StartsWith(prefix, StringComparison.Ordinal) && (written.Length == prefix.Length || written[prefix.Length] == '.');

        /// <summary>
        /// Where <paramref name="reference"/>, made from <paramref name="member"/>, is looked for from: the member's body, where
        /// its file declares a closed scope under the qualified name of the member it is (<see cref="ExtractScope"/>) - that
        /// scope first and its parent after it, as a Python function's body is, which the class around it does not enclose -
        /// save a reference made around the member (<see cref="ExtractReference.Around"/>), looked for where the member is
        /// declared; else the member itself, from the scope it is declared in. Its edges are the member's either way.
        /// </summary>
        private Declaration LookedFrom(Declaration member, ExtractReference reference)
        {
            if (reference.Around || !IsBody(member.Node, TablesOf(member.File).Closed))
            {
                return member;
            }

            if (!_bodies.TryGetValue(member, out var body))
            {
                _bodies[member] = body = member with { ScopeKey = ClosedKey(member.File.Path, member.Node.Qualified) };
            }

            return body;
        }

        /// <summary>
        /// What <paramref name="reference"/> names, one declaration for each id, how sure the place it was found makes it, and the
        /// doubt the imports it was found through leave on it: none where nothing the repository declares has that name.
        /// </summary>
        private Finds Found(Declaration from, ExtractReference reference, ReferenceAt place)
        {
            bool Accepts(Declaration target) => (Takes(from, reference, target, imported: false) || Made(target)) && Sees(from, target);

            // What an import of the file that declares it makes visible: a name it binds may be data the file exports.
            bool Imports(Declaration target) => (Takes(from, reference, target, imported: true) || Made(target)) && Sees(from, target);

            // A new of a constructor function another file writes the prototype of makes one, as a new of a type does - save in a file
            // that keeps its names' kinds apart (FileExtract.KindsApart), where a new names a type alone.
            bool Made(Declaration target) => from.File.Extract is not { KindsApart: true } && reference.Kind == CodeEdgeKinds.Instantiates && Constructs(target);

            // A project a reference names by an absolute path of the machine: the project of the tree's file there, read where the
            // tree stands (CodeGraphTreeRoot.PathOf), as an import by such a path is - none where the tree's root does not begin it.
            if (reference.Kind == CodeEdgeKinds.ProjectReference && CodeGraphTreeRoot.IsAbsolute(reference.Name))
            {
                Touch(Read.TreeRoot, string.Empty);

                return _root.PathOf(reference.Name) is { } named ? Unqualified(from, named, Accepts, Imports) : Finds.None;
            }

            // What the code proves of the value beside what it was, or says of it on a condition of what other files hold.
            if (reference.Qualifier is { } said && (said.Or is not null || said.IsOnCondition))
            {
                return Proved(from, reference, place).Found;
            }

            // A value of a type the code does not say: through the type of the member it is - nothing the repository
            // declares where that type is not the repository's - else, where no value is so named and an import's prefix
            // is, through that import alone, as a file that shares another's imports writes that file's prefixes; else by
            // its name alone, where nothing is known of its type; never in the scopes it is written in, as though it were
            // a call of their own. A chain written as links is two names or more, and so no import's prefix.
            if (reference.Qualifier is { Kind: CodeQualifierKinds.Value } value)
            {
                if (value.WritesNames)
                {
                    var chain = ValuesOf(from, value, place);

                    if (chain is { Values: { } values })
                    {
                        return Doubted(Through(from, values, reference.Name, Accepts), chain.Doubt);
                    }

                    // A value of a type none of the repository's files declares reaches nothing they declare but a member
                    // declared to extend such a type.
                    // A value of the type a declaration says a call, or a member, gives.
                    if (chain.Kind == ChainedKind.Types)
                    {
                        return Typed(from, from, new Finds(chain.Found, CodeConfidences.Exact, chain.Doubt), chain.Head, reference.Name, Accepts, withSelf: true, value: true);
                    }

                    if (chain.Kind == ChainedKind.Outside)
                    {
                        return new Finds(Outside(from, reference.Name, Accepts, []), CodeConfidences.Unique);
                    }

                    if (value.Name is { } written && ImportsOf(from.File).Any(made => string.Equals(made.Import.Prefix, written.Whole(), StringComparison.Ordinal)))
                    {
                        return Prefixed(from, written.Whole(), reference.Name, Imports);
                    }
                }

                // A value it is reached through - one of no names, what a call returns - and never a chain of names written out
                // or linked to the use of its last, whose first may be a scope's or a type's name.
                var onValue = !value.WritesNames || (value.Link is { } link && place.File.Extract!.References[link].Kind == CodeEdgeKinds.Calls);

                return ByName(from, reference.Name, Accepts, onValue);
            }

            // The qualifier's scope: where the code says, and nowhere else - a callee the qualifier's type does not hold is
            // one the repository does not declare there, but for an extension of that type.
            if (reference.Qualifier is { } qualifier)
            {
                return Qualified(from, qualifier, reference.Name, Accepts, Imports, place);
            }

            return Unqualified(from, reference.Name, Accepts, Imports);
        }

        /// <summary>
        /// Whether <paramref name="reference"/>, which found nothing, calls a member no declaration of its value's type says, though that
        /// type is one of the tree's, of a file bound by its declarations (<see cref="FileExtract.ByDeclaration"/>) - a trait's, of the class that
        /// takes it, a derived type's only an assertion proves, an anonymous type's own - while the tree declares a method of that name: what
        /// runs may be that one, so nothing found is no answer, and is marked. None of a type no file of the tree declares, whose member is
        /// the library's; none of a constructor, which a base outside the tree has.
        /// </summary>
        private bool IsUndeclared(Declaration from, ExtractReference reference, ReferenceAt place)
        {
            return reference.Kind == CodeEdgeKinds.Calls && !reference.Probe && ByDeclaration(from) && reference.Qualifier is { } qualifier && !IsOutside(qualifier)
                && FoldedNamed(reference.Name).Any(member => member.File.Language == from.File.Language && member.Node is { SubKind: "method" });

            bool IsOutside(ExtractQualifier of) => of.Kind switch
            {
                CodeQualifierKinds.This or CodeQualifierKinds.Base or CodeQualifierKinds.Anonymous => false,
                CodeQualifierKinds.Type => Containers(from, of.Name!.Whole()).Found.All(container => container.Node.Kind != CodeNodeKinds.Type),
                CodeQualifierKinds.Value => of.WritesNames && ValuesOf(from, of, place).Kind == ChainedKind.Outside,
                _ => true,
            };
        }

        /// <summary>
        /// What <paramref name="reference"/>, whose qualifier says what a value is on a condition (<see cref="ExtractQualifier.Unless"/>) or
        /// beside what a test proves it to be (<see cref="ExtractQualifier.Or"/>), names, and the reference as the one thing that found it
        /// qualifies it: nothing said where the condition does not hold, and what the value was alone where the one it is proved on does
        /// not (<see cref="ExtractQualifier.Proven"/>); else the member of the type proved and the one of what the value
        /// was, the more derived of the two that declare one, a class's before an interface's, and either before what a type outside the
        /// tree may be answered by.
        /// </summary>
        private (ExtractReference Reference, Finds Found) Proved(Declaration from, ExtractReference reference, ReferenceAt place)
        {
            var qualifier = reference.Qualifier!;

            if (qualifier.Unless is { } unless && Broken(place.File)[unless])
            {
                return Of(new ExtractQualifier(CodeQualifierKinds.Value));
            }

            var holds = qualifier.Proven is not { } proven || !Broken(place.File)[proven];

            if (qualifier.Or is not { } or)
            {
                return Of(holds ? qualifier with { Unless = null, Proven = null } : new ExtractQualifier(CodeQualifierKinds.Value));
            }

            var given = or.IsOnCondition ? Proved(from, reference with { Qualifier = or }, place) : Of(or);

            // What was to prove more of it proves nothing: it is what it was.
            if (!holds)
            {
                return given;
            }

            var proved = Of(qualifier with { Or = null, Unless = null, Proven = null });

            return Rank(given.Found) is var second && Rank(proved.Found) is var first && first != second ? (first > second ? proved : given)
                : first > 0 && Derives(given.Found, proved.Found) ? given
                : proved;

            (ExtractReference Reference, Finds Found) Of(ExtractQualifier one)
            {
                var alone = reference with { Qualifier = one };
                return (alone, Found(from, alone, place));
            }

            // Declared by a class of the tree, by an interface alone, one a value of a type outside may be, none.
            static int Rank(Finds finds)
                => finds.Found.Count == 0 || finds.Unbound ? 0
                    : finds.Confidence == CodeConfidences.Unique ? 1
                    : finds.Found.All(found => found.Node is { Prototype: true, Modifiers: var modifiers } && !modifiers.Contains("abstract", StringComparer.Ordinal)) ? 2
                    : 3;

            // Whether what one finds is of a type built on the other's.
            bool Derives(Finds one, Finds other)
                => one.Found.Count > 0 && one.Found.All(member => member.Node.Parent is { } type && InType(type, reference.Name, _ => true, withSelf: false, climbs: true).Any(up => other.Found.Any(found => found.Id == up.Id)));
        }

        /// <summary>
        /// Which of the conditions <paramref name="file"/> says its values on (<see cref="FileExtract.Unless"/>) do not hold, each by its place:
        /// the changes read once from the last, each knowing the first of its variable's from it on that is made, and the conditions
        /// from the first, each after those it is made of. A step each change and each condition.
        /// </summary>
        private IReadOnlyList<bool> Broken(CodeGraphFile file) => Cached(_broken, file.Path, () =>
        {
            var changes = file.Extract?.Changes ?? [];
            var unless = file.Extract?.Unless ?? [];
            var made = new Dictionary<ExtractChange, bool>();
            var first = new int[changes.Count];
            var broken = new bool[unless.Count];

            for (var at = changes.Count - 1; at >= 0; at--)
            {
                Work.Step();
                var change = changes[at];
                var key = change with { Next = null };

                if (!made.TryGetValue(key, out var may))
                {
                    made[key] = may = MayChange(file, change);
                }

                first[at] = may ? at : change.Next is { } next ? first[next] : int.MaxValue;
            }

            for (var at = 0; at < unless.Count; at++)
            {
                Work.Step();
                var one = unless[at];
                broken[at] = (one.From < one.To && first[one.From] < one.To) || (one.Before is { } before && broken[before]) || (one.Also is { } also && broken[also]);
            }

            return (IReadOnlyList<bool>)broken;
        });

        /// <summary>
        /// Whether <paramref name="change"/> may change the variable of <paramref name="file"/> it is of: a function of the repository's names the
        /// variable as a global; or one of the name called takes by reference the argument it is given as - of a method, any type's,
        /// since a name can only take away what is said of the variable, and links nothing.
        /// </summary>
        private bool MayChange(CodeGraphFile file, ExtractChange change)
        {
            if (change.Kind == CodeChangeKinds.Global)
            {
                Touch(Read.TopVariable, change.Name);
                Touch(Read.TopVariable, "*");
                return _tables.TopVariables[change.Name].Count > 0 || _tables.TopVariables["*"].Count > 0;
            }

            if (change.Kind == CodeChangeKinds.Assertion)
            {
                return !Asserts(file, change);
            }

            var name = SimpleName(change.Name);
            var named = FoldedNamed(name).Where(declared => declared.File.Language == file.Language);

            // A function by its whole name, or the global one of its own name, which PHP falls back on; the constructor the class
            // named has, its own or a base's.
            return change.Kind switch
            {
                CodeChangeKinds.Function => named.Any(function => function.Node.SubKind == "function" && (Same(function, change.Name) || Same(function, name)) && Takes(function)),
                CodeChangeKinds.Constructor => named.Any(type => type.Node.Kind == CodeNodeKinds.Type && Same(type, change.Name)
                    && InType(type.Id, "__construct", _ => true, withSelf: true, climbs: true).Any(Takes)),
                _ => named.Any(method => method.Node.SubKind is "method" or CodeSubKinds.Constructor && Takes(method)),
            };

            bool Same(Declaration declared, string whole) => Folding(file)!.Same(declared.Node.Qualified.Whole(), whole);

            bool Takes(Declaration declared) => change.Closure ? declared.Node.Rebinds is { } rebinds && (change.Argument is not { } given || rebinds.Contains(given))
                : change.Argument is { } argument
                ? declared.Node.ByReference?.Contains(argument) == true || declared.Node.ByReferenceFrom <= argument
                : declared.Node.ByReference is not null || declared.Node.ByReferenceFrom is not null;
        }

        /// <summary>
        /// Whether the method <paramref name="call"/> calls (<see cref="CodeChangeKinds.Assertion"/>) is the one that asserts: what the class it is called on declares or
        /// inherits of the name, the nearest first, is that class's; or none of the repository's does, and what it is built on outside the repository is
        /// that class, or the one known to inherit it. Of several classes of the name called on, each. A base outside the repository of another name says nothing.
        /// </summary>
        private bool Asserts(CodeGraphFile file, ExtractChange call)
        {
            var types = TypesNamed(call.On!).DistinctBy(type => type.Id).ToList();

            return types.Count == 0 ? IsAsserting(call.On!)
                : types.TrueForAll(type => InType(type.Id, call.Name, member => member.Node.SubKind == "method", withSelf: true, climbs: true) is { Count: > 0 } found
                    ? found.All(member => member.Node.Parent is { } holder && PartsOf(holder).Any(part => Same(part.Node.Qualified.Whole(), call.Of!)))
                    : Unshown(type.Id).Outside.Any(IsAsserting));

            IEnumerable<Declaration> TypesNamed(string whole)
                => FoldedNamed(SimpleName(whole)).Where(type => type.File.Language == file.Language && type.Node.Kind == CodeNodeKinds.Type && Same(type.Node.Qualified.Whole(), whole));

            bool IsAsserting(string whole) => Same(whole, call.Of!) || Same(whole, call.Through!);

            // A language that compares no name by a fold has each as it is written.
            bool Same(string one, string other) => Folding(file) is { } names ? names.Same(one, other) : string.Equals(one, other, StringComparison.Ordinal);
        }

        /// <summary>
        /// What <paramref name="name"/> written with no qualifier names: what the scopes <paramref name="from"/> is written
        /// in declare, nearest first - exact - else, where its language binds names in its project's compilation alone
        /// (<see cref="ICodeGraphExtractor.BindsInProject"/>), whose top - C#'s global namespace - every file of it sees, the
        /// type or scope it names from that top (<see cref="FromTheTop"/>) - exact - else what lies beyond them
        /// (<see cref="Beyond"/>), what an import makes visible taken by <paramref name="imported"/>. A language whose files see
        /// another's top-level names only through an import - a module, a file a header is included in - finds none from the top
        /// by a name written alone.
        /// </summary>
        private Finds Unqualified(Declaration from, string name, Func<Declaration, bool> accepts, Func<Declaration, bool> imported)
            => Scoped(from, name, accepts) is { Count: > 0 } scoped ? new Finds(scoped, CodeConfidences.Exact)
                : CodeProjectsSeen.Binds(from.File.Language) && FromTheTop(from, name, accepts) is { Count: > 0 } top ? new Finds(top, CodeConfidences.Exact)
                : Beyond(from, name, accepts, imported);

        /// <summary>
        /// The types and scopes whose whole qualified name <paramref name="written"/> is, that <paramref name="from"/> sees
        /// (<see cref="Sees(Declaration, Declaration)"/>) and <paramref name="accepts"/> takes: what a name written from the top
        /// of every scope names, as C#'s global namespace holds what no namespace does, and every namespace is named from it -
        /// bound so, never by a name alone. None where <paramref name="from"/>'s file binds its names within it
        /// (<see cref="BoundWithin"/>). The one place that rule is read.
        /// </summary>
        private IReadOnlyList<Declaration> FromTheTop(Declaration from, string written, Func<Declaration, bool> accepts)
            => BoundWithin(from) ? [] : Distinct(ContainersOf(written).Where(container => IsContainer(container) && Sees(from, container) && accepts(container)));

        /// <summary>What the file at <paramref name="path"/> declares that another file imports by the name <paramref name="name"/> besides its own.</summary>
        private IReadOnlyList<Declaration> ExportedNamed(string path, string name)
        {
            Touch(Read.Name, name);
            return _tables.Files.TryGetValue(path, out var tables) && tables.Exported is { } exported && exported.TryGetValue(name, out var named) ? named : [];
        }

        /// <summary>
        /// What the scopes <paramref name="from"/> is written in declare named <paramref name="name"/>, from the inside out, with each
        /// type's bases: the first that holds one decides - but the members reached by a receiver alone
        /// (<see cref="ExtractNode.MembersByReceiver"/>, <see cref="ByReceiver"/>), which a name written alone does not look for, nor
        /// their type's bases. A scope that holds them holds what else is declared in it all the same - a namespace's members, where
        /// TypeScript merges a class and a namespace of one name into one scope - which the namespace's own code finds; a member
        /// reached by a receiver alone finds nothing of the scope it is declared in, its type's members and a merged namespace's alike,
        /// as a method's body is no scope of its class's.
        /// </summary>
        private IReadOnlyList<Declaration> Scoped(Declaration from, string name, Func<Declaration, bool> accepts)
        {
            foreach (var scope in Chain(from))
            {
                // Whether a scope holds members a name written alone passes over is read under the scope's key, which a type come,
                // gone or changed alters.
                _reads?.Keys.Add(_keys.Of(scope));
                var passed = _tables.ByReceiver.Contains(scope);

                if (passed && scope == from.ScopeKey && ByReceiver(from))
                {
                    continue;
                }

                if (InScope(scope, name, passed ? declaration => !ByReceiver(declaration) && accepts(declaration) : accepts, withBases: !passed) is { Count: > 0 } found)
                {
                    return found;
                }
            }

            return [];
        }

        /// <summary>
        /// Whether <paramref name="declaration"/> is reached by a receiver alone (<see cref="ExtractNode.MembersByReceiver"/>): a member of a
        /// type that says so, or a member added to a type from outside its body, which says so itself.
        /// </summary>
        private bool ByReceiver(Declaration declaration)
            => declaration.Node.Kind != CodeNodeKinds.Type && declaration.Node.MembersByReceiver
                || (declaration.Node.Parent is { } parent && TablesOf(declaration.File).Owners.TryGetValue(parent, out var holder) && holder.Node is { Kind: CodeNodeKinds.Type, MembersByReceiver: true });

        /// <summary>
        /// What <paramref name="name"/> is past the scopes <paramref name="from"/> is written in: a prefix written alone,
        /// what its import stands for; else what its file imports, in order, and what every file of its language imports,
        /// each taken by <paramref name="imported"/>; else, where its language binds no name by its project's compilation
        /// (<see cref="ICodeGraphExtractor.BindsInProject"/>), whose scopes alone say what a file sees, what its own file
        /// declares at its top, which the file's own code sees - C's file scope, where a name declared beside the code is the
        /// one it names; else the repository's, unbound.
        /// </summary>
        private Finds Beyond(Declaration from, string name, Func<Declaration, bool> accepts, Func<Declaration, bool> imported)
        {
            if (Aliased(from.File, name, accepts) is { Found.Count: > 0 } aliased)
            {
                return aliased;
            }

            foreach (var (import, owner) in ImportsOf(from.File).Where(made => made.Import.Prefix is null && made.Import.Lets(name)))
            {
                if (Imported(import, owner, name, imported) is { Count: > 0 } visible)
                {
                    return ThroughRun(import, owner, visible, place => place.Prefix is null && place.Lets(name) ? Imported(place, owner, name, imported) : []);
                }
            }

            // What the code's own file declares of the name is in the file's own scope, bound so wherever else the name is declared:
            // looked for in that file alone, for of one id several files declare the repository's step finds one of them.
            if (!CodeProjectsSeen.Binds(from.File.Language) && !BoundWithin(from) && InOwnFile(from, name, accepts) is { Count: > 0 } own)
            {
                return new Finds(own, CodeConfidences.Unique);
            }

            // A name this file's language binds within the file alone - by its scopes or its imports - is bound by nothing where
            // neither does (<see cref="FileExtract.BoundWithin"/>): the repository's names are not looked through for it. Nor is a
            // member reached by a receiver alone (ByReceiver) one a name written alone reaches, wherever it is declared. What the
            // repository declares of the name elsewhere is unbound (Finds.Unbound): a doubt at the site, never a link - but a
            // project, whose name is what it is known by in the repository's whole (a workspace's package by the name it
            // declares, a .NET project by its file's), which its tools bind a reference of a project to wherever it stands.
            var named = BoundWithin(from) ? [] : Repository(from, name, declaration => !ByReceiver(declaration) && accepts(declaration));

            return new Finds(named, CodeConfidences.Unique) { Unbound = !named.All(target => target.Node.Kind == CodeNodeKinds.Project) };
        }

        /// <summary>
        /// What <paramref name="name"/>, written where a style sheet's syntax says what it names - a selector, a variable,
        /// a mixin, a function, an animation's keyframes, a font's face (<paramref name="kind"/>) - names: nearest first, as
        /// a name written alone is found past its scopes. What <paramref name="from"/>'s own file declares, exact - a page's
        /// own style block, the sheet's own rule; else what each file its file imports or links makes visible, in order,
        /// unique - an import by a namespace's prefix among them for what a sheet compiles into CSS (a rule, keyframes, a
        /// font face), which no namespace holds, and none for a Sass member (a variable, a mixin, a function), which its
        /// namespace's prefix alone reaches; else what the repository declares of the name, which nothing says the file sees -
        /// unbound, a doubt at the site and no link (<see cref="Finds.Unbound"/>). What a file keeps to itself - a CSS module's
        /// class, a scoped style block's rule - is seen from it alone (<see cref="Sees(Declaration, Declaration)"/>), so no
        /// other file's selector reaches it. A selector is found at each of those places by the rules named so, and by the
        /// ones that stand for a suffix written onto others' (<see cref="ExtractNode.SuffixOf"/>) whose names it is one of
        /// (<see cref="Suffixed"/>). The imports are walked as one: a file a walk of one import reached is not walked again
        /// for the next, which would find there what it found the first time - nothing.
        /// </summary>
        private Finds Styled(Declaration from, string kind, string name, Func<Declaration, bool> accepts)
        {
            var selector = kind == CodeQualifierKinds.Selector;
            var written = selector ? Suffixed(from.File, name, exported: false) : [];

            if (Distinct(RepositoryNamed(from.File, name).Where(target => ReferenceEquals(target.File, from.File)).Concat(written).Where(accepts)) is { Count: > 0 } own)
            {
                return new Finds(own, CodeConfidences.Exact);
            }

            var member = kind is CodeQualifierKinds.StyleVariable or CodeQualifierKinds.StyleMixin or CodeQualifierKinds.StyleFunction;
            var walked = new HashSet<string>(StringComparer.Ordinal);

            foreach (var (import, owner) in ImportsOf(from.File).Where(made => !member || (made.Import.Prefix is null && made.Import.Lets(name))))
            {
                if (Imported(import, owner, name, accepts, walked, suffixed: selector) is { Count: > 0 } visible)
                {
                    return ThroughRun(import, owner, visible, place => !member || (place.Prefix is null && place.Lets(name)) ? Imported(place, owner, name, accepts, walked, suffixed: selector) : []);
                }
            }

            // What the syntax says it names is a style sheet's, whichever language writes the sheet: no name of the code's own
            // language, which a name alone keeps to (Repository).
            return new Finds(Distinct(RepositoryNamed(from.File, name).Where(accepts).Concat(selector ? Suffixed(from.File, name, exported: false, everywhere: true).Where(accepts) : [])), CodeConfidences.Unique) { Unbound = true };
        }

        /// <summary>
        /// The nodes of <paramref name="file"/> - of every file where <paramref name="everywhere"/>, as the repository's are
        /// seen from it - standing for a suffix written onto others' names (<see cref="ExtractNode.SuffixOf"/>) that stand
        /// for <paramref name="name"/>: by their names, or where <paramref name="exported"/> by a name they are exported by. Each is looked for by the end of the name its suffix
        /// is - the name cut at each length the suffixes there are - and matched by what it is written onto (<see cref="Writes"/>).
        /// </summary>
        private List<Declaration> Suffixed(CodeGraphFile file, string name, bool exported, bool everywhere = false)
        {
            Touch(Read.Suffixes, everywhere ? string.Empty : file.Path);
            var found = new List<Declaration>();

            // The places in the name each node stands for a prefix at are found once for all the candidates (<see cref="Writes"/>),
            // from what each is written onto up: a suffix written onto a chain is read once at each of its links, not once
            // from each candidate above it.
            var ends = new Dictionary<(QualifiedName Id, int Form), HashSet<int>?>();

            foreach (var length in everywhere ? _tables.Suffixes.Ordered : (IEnumerable<int>)TablesOf(file).Suffixes)
            {
                Work.Step();
                // What a suffix is written onto writes a character of the name at least.
                if (length >= name.Length)
                {
                    break;
                }

                var end = $"&{name[^length..]}";
                var named = everywhere ? RepositoryNamed(file, end)
                    : exported ? ExportedNamed(file.Path, end)
                    : TopNamed(file.Path, end);

                foreach (var candidate in named.Where(candidate => candidate.Node.SuffixOf is not null))
                {
                    Work.Step();
                    if (exported ? Enumerable.Range(0, MostExports).Any(form => Writes(candidate, name, form, ends)) : Writes(candidate, name, -1, ends))
                    {
                        found.Add(candidate);
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Whether <paramref name="written"/>, a node standing for a suffix written onto others' names
        /// (<see cref="ExtractNode.SuffixOf"/>), stands for <paramref name="name"/>: by their names, where
        /// <paramref name="form"/> is below 0 - its suffix past its <c>&amp;</c> the end of the name, and the rest one of
        /// the nodes it is written onto stands for in turn, a name of its own or one written onto others' again - or else by
        /// the <paramref name="form"/>-th name each is exported by, the last standing for those past it.
        /// <see cref="Ends"/> tells.
        /// </summary>
        private bool Writes(Declaration written, string name, int form, Dictionary<(QualifiedName Id, int Form), HashSet<int>?> ends)
            => Ends(written, name, form, ends).Contains(name.Length);

        /// <summary>No length: what a node that stands for none of the name does, read by many and added to by none.</summary>
        private static readonly HashSet<int> NoEnds = [];

        /// <summary>The one length <paramref name="length"/>: what a node standing for a whole prefix of the name does.</summary>
        private static HashSet<int> End(int length) => [length];

        /// <summary>
        /// The lengths of the prefixes of <paramref name="name"/> that <paramref name="node"/> stands for, each once: by
        /// its name - or the <paramref name="form"/>-th name it is exported by, the last standing for those past it
        /// (<paramref name="form"/> below 0 its own) - where that is the whole prefix; and, where it stands for a suffix
        /// written onto others' names, by each prefix one of the nodes it is written onto stands for, followed by its
        /// suffix. Found from what each is written onto up, each node once for every candidate asked of the same name
        /// (<paramref name="ends"/> keeps them, and that one is being found, which a chain that comes back to itself does):
        /// a suffix written onto a chain is read once at each of its links, and a node many candidates reach is read once,
        /// however many reach it - each prefix read a step. Walked with a stack, never a call a link.
        /// </summary>
        private HashSet<int> Ends(Declaration node, string name, int form, Dictionary<(QualifiedName Id, int Form), HashSet<int>?> ends)
        {
            var pending = new Stack<(Declaration Node, bool Below)>();
            pending.Push((node, false));

            while (pending.TryPop(out var at))
            {
                Work.Step();
                var key = (at.Node.Id, form);

                if (at.Below)
                {
                    ends[key] = Stood(at.Node, name, form, ends);
                    continue;
                }

                if (ends.ContainsKey(key))
                {
                    // Found, or being found: read once, however many candidates reach it.
                    continue;
                }

                if (Own(at.Node.Node, form) is null || at.Node.Node.SuffixOf is not { } onto)
                {
                    ends[key] = Stood(at.Node, name, form, ends);
                    continue;
                }

                // Being found: what it is written onto is found first, a node asked for twice found once.
                ends[key] = null;
                pending.Push((at.Node, true));

                foreach (var id in onto)
                {
                    foreach (var under in PartsOf(id).Where(under => ReferenceEquals(under.File, at.Node.File)))
                    {
                        pending.Push((under, false));
                    }
                }
            }

            return ends[(node.Id, form)] ?? NoEnds;
        }

        /// <summary>
        /// What <paramref name="at"/> stands for, once every node it is written onto stands for its prefixes (<paramref name="ends"/>):
        /// the prefix equal to its name, where it stands for a name of its own; else each prefix of a node it is written
        /// onto that, followed by its suffix past its <c>&amp;</c>, is one of the name's - each read a step, kept once.
        /// </summary>
        private HashSet<int> Stood(Declaration at, string name, int form, Dictionary<(QualifiedName Id, int Form), HashSet<int>?> ends)
        {
            if (Own(at.Node, form) is not { } own)
            {
                return NoEnds;
            }

            if (at.Node.SuffixOf is not { } onto)
            {
                return own.Length <= name.Length && name.AsSpan(0, own.Length).SequenceEqual(own) ? End(own.Length) : NoEnds;
            }

            var suffix = own.AsSpan(1);
            var told = new HashSet<int>();
            foreach (var id in onto)
            {
                foreach (var under in PartsOf(id).Where(under => ReferenceEquals(under.File, at.File)))
                {
                    foreach (var before in ends.GetValueOrDefault((under.Id, form)) ?? NoEnds)
                    {
                        Work.Step();
                        var past = before + suffix.Length;

                        if (before > 0 && past <= name.Length && name.AsSpan(0, past).EndsWith(suffix))
                        {
                            told.Add(past);
                        }
                    }
                }
            }

            return told.Count == 0 ? NoEnds : told;
        }

        /// <summary>The node's name, or the <paramref name="form"/>-th name it is exported by, the last standing for those past it; its own where <paramref name="form"/> is below 0.</summary>
        private static string? Own(ExtractNode of, int form)
            => form < 0 ? of.Name : of.Exports is { Count: > 0 } exports ? exports[Math.Min(form, exports.Count - 1)] : null;

        /// <summary>
        /// What the repository declares named <paramref name="name"/> that <paramref name="from"/> may name: what any file can see,
        /// and what <paramref name="from"/>'s own file keeps to itself - of the code its project compiles against where its
        /// language binds names in its project alone (<see cref="InProject"/>), and what is private to a type from what that type
        /// holds alone (<see cref="Accessible"/>): code of a project it does not compile against is none of what it may name.
        /// </summary>
        private IReadOnlyList<Declaration> Repository(Declaration from, string name, Func<Declaration, bool> accepts)
            => Candidates(from, name, accepts, unitsSeen: true);

        /// <summary>What <paramref name="from"/>'s own file declares named <paramref name="name"/>, of what <see cref="Repository"/> would find of it.</summary>
        private IReadOnlyList<Declaration> InOwnFile(Declaration from, string name, Func<Declaration, bool> accepts)
        {
            Touch(Read.Name, name);

            var tables = TablesOf(from.File);
            var seen = tables.Named?.GetValueOrDefault(name) ?? [];
            var kept = tables.Kept?.GetValueOrDefault(name) ?? [];

            return Distinct(seen.Concat(kept).Where(target => !ByReceiver(target) && accepts(target) && InProject(from, target) && Accessible(from, target)));
        }

        /// <summary>
        /// What the repository declares named <paramref name="name"/> that <paramref name="from"/> may name, taken by
        /// <paramref name="accepts"/>: of a file whose names its file shares, of the code its project compiles against
        /// (<see cref="InProjects"/>) and accessible from it (<see cref="Accessible"/>) - of a build unit its file sees where
        /// <paramref name="unitsSeen"/> (<see cref="InProject"/>: the look-up's own, <see cref="Repository"/>), else of one it
        /// does not see (<see cref="OfUnitsUnseen"/>). The one filter of both, so a rule either keeps the other keeps too.
        /// </summary>
        private IReadOnlyList<Declaration> Candidates(Declaration from, string name, Func<Declaration, bool> accepts, bool unitsSeen)
            => Distinct(RepositoryNamed(from.File, name).Where(target => (SharesNames(from.File, target.File) || AreOfOneKind(from, target)) && accepts(target)
                && (unitsSeen ? InProject(from, target) : !InUnits(from.File, target) && InProjects(from, target))
                && Accessible(from, target)));

        /// <summary>What the qualifier of a reference names <paramref name="name"/> in, and how sure where it was found makes it; what an import makes visible taken by <paramref name="imported"/>.</summary>
        private Finds Qualified(Declaration from, ExtractQualifier qualifier, string name, Func<Declaration, bool> accepts, Func<Declaration, bool> imported, ReferenceAt place)
        {
            switch (qualifier.Kind)
            {
                case CodeQualifierKinds.This:
                    var selves = Selves(from);

                    // A value this holds, by the names the code writes after it - this.cart.lines: the name is looked for in the
                    // type the last of them is declared with, by its name alone where nothing says that type - a value whose type
                    // is not said, or a name what this is declares no value of, which the code adds at run time - as a value's is.
                    if (qualifier.Name is { } written)
                    {
                        var onThis = OfThis(from, selves, written.Whole());

                        return onThis is { Values: { } reached } ? Several(selves, Doubted(Through(from, reached, name, accepts), onThis.Doubt))
                            : onThis.Kind == ChainedKind.Outside ? new Finds(Outside(from, name, accepts, []), CodeConfidences.Unique)
                            : ByName(from, name, accepts, onValue: true);
                    }

                    return selves.Count > 0 ? WithHeads(Several(selves, Typed(from, from, new Finds(selves, CodeConfidences.Exact), null, name, accepts, withSelf: true)), selves, name, place) : new Finds([], CodeConfidences.Exact);

                // A call of a constructor of the base, whose name no word of its file says: of each type the enclosing one is built on, by its own.
                case CodeQualifierKinds.Base when name == ExtractReference.BaseConstructor && place.File.Extract?.References[place.At].Kind == CodeEdgeKinds.Calls:
                    return LevelUp(EnclosingTypes(from).Select(type => new BaseRank([type.Id], Mixin: false))).SelectMany(rank => rank.Ids).SelectMany(PartsOf)
                        .Select(type => type.Node.Name.IndexOf('`', StringComparison.Ordinal) is var tick and >= 0 ? type.Node.Name[..tick] : type.Node.Name).Distinct(StringComparer.Ordinal)
                        .Select(named => Qualified(from, qualifier, named, accepts, imported, place)).Where(found => found.Found.Count > 0).DefaultIfEmpty(new Finds([], CodeConfidences.Exact)).First();

                case CodeQualifierKinds.Base:
                    return EnclosingTypes(from) is { Count: > 0 } derived ? OfBase(from, derived, name, accepts, place) : new Finds([], CodeConfidences.Exact);

                case CodeQualifierKinds.Prefix:
                    return Prefixed(from, qualifier.Name!.Whole(), name, imported);

                case CodeQualifierKinds.Own:
                    // The node of its own file its implementation names by id - what a YAML alias or merge repeats, read
                    // once where it is written: that one, exact. Its file changing finds the reference again, so nothing is read.
                    return new Finds(TablesOf(from.File).Owners.TryGetValue(qualifier.Name!, out var own) && accepts(own) ? [own] : [], CodeConfidences.Exact);

                case CodeQualifierKinds.Type:
                    // A type a chain written as links names - its names the ones its links hold - is found as its names written out
                    // are, a step a link from the chain before its last name, never written out.
                    if (qualifier.Link is { } typeLink)
                    {
                        var typeChain = ChainNameOf(place.File, typeLink);
                        return InChain(from, Containers(from, typeChain), () => Containers(from, Names(typeChain, name)), typeChain.Name, name, accepts, qualifier.OfValue || BindsByValue(from));
                    }

                    return InChain(from, Containers(from, qualifier.Name!.Whole()), () => Containers(from, $"{qualifier.Name!.Whole()}.{name}"), qualifier.Name!.Whole(), name, accepts, qualifier.OfValue || BindsByValue(from));

                case CodeQualifierKinds.Scope:
                    // The scope the code names, else what no scope holds: a PHP function's or constant's namespace, then the global one -
                    // its language's, as another language's top is no namespace of its own.
                    bool Own(Declaration target) => target.File.Language == from.File.Language && accepts(target);

                    return qualifier.Name is { } scope && Distinct([.. InScope(OpenKey(scope), name, Own, withBases: false), .. ScopeFolded(from.File, OpenKey(scope), name).Where(Own)]) is { Count: > 0 } held
                        ? new Finds(held, CodeConfidences.Exact)
                        : new Finds(Distinct(RepositoryNamed(from.File, name).Where(target => target.Node.Scope is null && Own(target)).Concat(ScopeFolded(from.File, null, name).Where(Own))), CodeConfidences.Exact);

                case CodeQualifierKinds.Selector or CodeQualifierKinds.StyleVariable or CodeQualifierKinds.StyleMixin or CodeQualifierKinds.StyleFunction
                    or CodeQualifierKinds.Keyframes or CodeQualifierKinds.FontFace:
                    // A name a style sheet's syntax says the kind of - a selector, a variable, a mixin, a function, an
                    // animation's keyframes, a font's face - is found nearest first, of that kind alone, as Takes keeps it.
                    return Styled(from, qualifier.Kind, name, accepts);

                case CodeQualifierKinds.Anonymous:
                    // A member of an anonymous type the extract holds no node of: found nowhere, and never in the type the code
                    // around the anonymous body is written in, which is not <c>$this</c>'s there.
                    return new Finds([], CodeConfidences.Exact);

                case CodeQualifierKinds.Key:
                    // A key qualifier names a configuration key wherever the repository declares one so - the property a
                    // project reads - of its own kind alone, as Takes keeps it; one with a name, of the language it names alone.
                    // A key its reading compares by a fold - an MSBuild property - is found in any spelling that reading takes for its
                    // name too (FoldedNamed): $(ratelimit) reads <RateLimit> a .props declares.
                    return new Finds(Distinct(RepositoryNamed(from.File, name).Concat(FoldedNamed(name)).Where(target => accepts(target) && (qualifier.Name is null || target.File.Language is { } language && qualifier.Name.Is(language)))), CodeConfidences.Exact);

                case CodeQualifierKinds.Fixture:
                    // A fixture a test's parameter names: what the test's own scopes declare so - its class's, its module's -
                    // else what the scope imports made for the test's file that serve fixtures alone hold, the nearest
                    // directory's first, the first that holds one deciding - a conftest.py's, which pytest gives every test under
                    // it and no test imports; exact, and nowhere else: one no file of the tree provides is none of its
                    // declarations. Takes keeps it to fixtures (<see cref="CodeSubKinds.Fixture"/>). What the reference is made
                    // from is never what it reaches: a fixture that asks for its own name overrides the one a level out - its
                    // module's, a conftest.py's above - and is given that one, as pytest gives it.
                    // With a language's name, one of that language wherever it is declared: what a test says it shares by a
                    // name alone.
                    bool Provided(Declaration target) => accepts(target) && target.Id != from.Id;

                    if (qualifier.Name is { } shared)
                    {
                        return new Finds(Distinct(RepositoryNamed(from.File, name).Where(target => Provided(target) && target.File.Language is { } language && shared.Is(language))), CodeConfidences.Exact) { Every = true };
                    }

                    if (Scoped(from, name, Provided) is { Count: > 0 } near)
                    {
                        return new Finds(near, CodeConfidences.Exact);
                    }

                    foreach (var serving in ServingImports(from.File, CodeQualifierKinds.Fixture).Where(serving => serving.Lets(name)))
                    {
                        if (InScope(OpenKey(serving.Target), name, Provided, withBases: false) is { Count: > 0 } provided)
                        {
                            return new Finds(provided, CodeConfidences.Exact);
                        }
                    }

                    return new Finds([], CodeConfidences.Exact);

                default:
                    // A value the scopes hold, nearer than any type or scope of its name, is that value; a type or a scope is
                    // found as one is named - its names read whole, a chain written as links as the names its links hold,
                    // the chain before its last name carried as that one's and never written out again; a name that is
                    // neither is every type or scope it ends.
                    var valued = ValuesOf(from, qualifier, place);

                    if (valued is { Values: { } values })
                    {
                        return Doubted(Through(from, values, name, accepts), valued.Doubt);
                    }

                    // A chain from a value, whose type nothing says, is looked for by the name alone, as a value qualifier's
                    // chain is - never as a type's names.
                    if (valued.Kind == ChainedKind.None && FromValue(from, qualifier, place))
                    {
                        return ByName(from, name, accepts, onValue: true);
                    }

                    var chain = qualifier.Link is { } link ? ChainNameOf(place.File, link) : null;
                    var named = chain is not null
                        ? InChain(from, Containers(from, chain), () => Containers(from, Names(chain, name)), chain.Name, name, accepts)
                        : InChain(from, Containers(from, qualifier.Name!.Whole()), () => Containers(from, $"{qualifier.Name!.Whole()}.{name}"), qualifier.Name!.Whole(), name, accepts);

                    // One whose names name nothing of the repository's that holds the name, and that comes to a value of a type none
                    // of its files declares, reaches what such a value does, as a value qualifier's chain does.
                    return named.Found.Count == 0 && valued.Kind == ChainedKind.Outside ? new Finds(Outside(from, name, accepts, []), CodeConfidences.Unique) : named;
            }
        }

        /// <summary>
        /// What <paramref name="name"/>, written after a chain of names that names <paramref name="containers"/> - <paramref name="written"/>
        /// where a name does - is: a member of each type, or a declaration of each scope, as <see cref="Typed"/> finds it, of a value of
        /// the type where <paramref name="value"/> - a variable's declared type, a type made or cast, in a file that binds a value's
        /// members as C# does, or one its qualifier says (<see cref="ExtractQualifier.OfValue"/>); and, where the
        /// chain names none, the type or the scope the chain and the name name together (<paramref name="whole"/>, as
        /// <see cref="Containers(Declaration, string)"/> finds it, as sure and as doubted as it is found) - one declared under the
        /// qualified names of a scope no node stands for, which is no container: a constructor function a chain is assigned,
        /// <c>App.Cart = function () {}</c>, in a scope <c>App</c> no declaration of the repository's is, so <c>new App.Cart()</c>
        /// makes it.
        /// </summary>
        private Finds InChain(Declaration from, Finds containers, Func<Finds> whole, string? written, string name, Func<Declaration, bool> accepts, bool value = false)
            => containers.Found.Count == 0 && whole() is var together && Distinct(together.Found.Where(accepts)) is { Count: > 0 } named
                ? together with { Found = named }
                : Typed(from, from, containers, written, name, accepts, withSelf: true, value);

        /// <summary>
        /// <paramref name="found"/>, what a name was found to be on <paramref name="types"/>, the types a receiver may be: as found where
        /// they are one; where they are several - each a declaration a written name ends, none it names alone - one found is the one
        /// of its name among them, unique and never exact, and several are candidates, as a finding says of any.
        /// </summary>
        private static Finds Several(IReadOnlyList<Declaration> types, Finds found)
            => Distinct(types).Count > 1 && found.Confidence == CodeConfidences.Exact ? found with { Confidence = CodeConfidences.Unique } : found;

        /// <summary>
        /// What <paramref name="name"/> is through each import <paramref name="from"/>'s file makes by the prefix <paramref name="prefix"/>:
        /// what the import makes visible by it, its filter applied - or, where the prefix stands for the one name the import shows
        /// (<see cref="ExtractImport.Binds"/>), a member of each type or scope the import makes visible by that name - exact, doubted by
        /// each import it is found through (<see cref="Joined"/>).
        /// </summary>
        private Finds Prefixed(Declaration from, string prefix, string name, Func<Declaration, bool> accepts)
            => Joined(ImportsOf(from.File)
                .Where(made => string.Equals(made.Import.Prefix, prefix, StringComparison.Ordinal) && (made.Import.Binds || made.Import.Lets(name)))
                .Select(made => Doubting(made.Import, made.File, made.Import.Binds ? Inside(Stood(made.Import, made.File), name, accepts, withSelf: true) : Imported(made.Import, made.File, name, accepts))));

        /// <summary>
        /// What a name is through each of <paramref name="each"/> - what an import makes visible by it, and the doubt that import leaves
        /// on it (<see cref="Doubting"/>) - all of it, exact, as doubted as the most doubtful import that makes some of it visible
        /// (<see cref="Doubted"/>).
        /// </summary>
        private static Finds Joined(IEnumerable<(IReadOnlyList<Declaration> Visible, ImportDoubt Doubt)> each)
        {
            var found = new List<Declaration>();
            var doubt = ImportDoubt.None;

            foreach (var (visible, through) in each.Where(through => through.Visible.Count > 0))
            {
                found.AddRange(visible);
                doubt = Doubtier(doubt, through);
            }

            return Doubted(new Finds(Distinct(found), CodeConfidences.Exact), doubt);
        }

        /// <summary><paramref name="visible"/>, what <paramref name="import"/>, made by <paramref name="file"/>, makes visible by a name, with the doubt the import leaves on it where it makes some visible (<see cref="DoubtOf"/>).</summary>
        private (IReadOnlyList<Declaration> Visible, ImportDoubt Doubt) Doubting(ExtractImport import, CodeGraphFile file, IReadOnlyList<Declaration> visible)
            => (visible, visible.Count > 0 ? DoubtOf(import, file) : ImportDoubt.None);

        /// <summary>The types and scopes an import whose prefix stands for the one name it shows (<see cref="ExtractImport.Binds"/>) makes visible by that name.</summary>
        private IReadOnlyList<Declaration> Stood(ExtractImport import, CodeGraphFile file) => Imported(import, file, import.Show![0], IsContainer);

        /// <summary>
        /// What <paramref name="name"/> is in <paramref name="containers"/>, which <paramref name="written"/> names where a
        /// name does - a chain written where <paramref name="writer"/> is declared, the containers found from there:
        /// <paramref name="from"/> itself, or the value whose type the chain says: a member of each type - itself where
        /// <paramref name="withSelf"/>, then its bases, one level alone where not <paramref name="climbs"/> - or a declaration of each scope, exact; else an extension of one of those
        /// types that <paramref name="from"/> reaches, unique - each as doubted as the imports the containers were found through
        /// leave them (<see cref="Doubted"/>): a member of a type an import of two places reached is a candidate as the type is.
        /// How sure the way a container was named makes it is the container's, never its members'. An extension of the language's
        /// root type (<see cref="Rooted"/>) is beside what a type holds, every value being of that type too; and a value
        /// (<paramref name="value"/>) of a type the chain names none of the repository's for may be one of the repository's built
        /// on it, which answers what it declares (<see cref="Dispatched"/>). Where nothing is found, what a generator may write
        /// (<see cref="Finds.Generated"/>): a member of a type declared in parts (<see cref="Unshown"/>), one of which a generator
        /// writes, or of a value of a type none of the repository's files declares that one no table names may write (<see cref="MayBeGenerated"/>);
        /// of a look-up that climbs no further than one level, whoever asks for it says so of that level.
        /// </summary>
        private Finds Typed(Declaration from, Declaration writer, Finds containers, string? written, string name, Func<Declaration, bool> accepts, bool withSelf, bool value = false, bool climbs = true)
        {
            // A value's member is never its type's constructor, which a new of the type makes.
            if (value)
            {
                var given = accepts;
                accepts = target => target.Node.SubKind != CodeSubKinds.Constructor && given(target);
            }

            var found = Inside(containers.Found, name, accepts, withSelf, climbs);

            if (found.Count > 0)
            {
                var sure = ByDeclaration(from) && found.Any(member => MayBeAnothers(from, member, name, accepts)) ? CodeConfidences.Candidates : CodeConfidences.Exact;
                return Doubted(new Finds(Distinct([.. found, .. RootedNamed(from, name, accepts)]), sure), containers.Doubt);
            }

            var extensions = Extensions(from, writer, containers.Found, written, name, accepts, withSelf);
            IReadOnlyList<Declaration> dispatched = value && containers.Found.Count == 0 && written is not null ? Dispatched(from, name, accepts, [written]) : [];
            var generated = (climbs && containers.Found.Any(type => type.Node.Kind == CodeNodeKinds.Type && Unshown(type.Id).Written))
                || (value && containers.Found.Count == 0 && written is not null && MayBeGenerated(from, written));

            return Doubted(new Finds(Distinct([.. extensions, .. dispatched]), CodeConfidences.Unique) { Generated = generated }, containers.Doubt);
        }

        /// <summary>
        /// Whether <paramref name="member"/>, found by <paramref name="name"/> in a type from <paramref name="from"/>, is of one of two
        /// types or more of one whole name - in two files, or one written where a condition holds and one where it does not - of which
        /// another declares none of the name: only one of them is loaded, and no file says which, so the name may be nothing of this
        /// one's. Never of the type <paramref name="from"/> is itself written in, which is the one running.
        /// </summary>
        private bool MayBeAnothers(Declaration from, Declaration member, string name, Func<Declaration, bool> accepts)
        {
            if (member.Node.Parent is not { } parent || (from.File.Path == member.File.Path && (from.Node.Parent == parent || from.Node.Id == parent)) || member.Node.Scope is not { } of)
            {
                return false;
            }

            var key = KeyOf(member.File, of);
            var alike = ContainersOf(key.Name).Where(type => type.Node is { Kind: CodeNodeKinds.Type, Part: false } && KeyOf(type.File, type.Node.Qualified) == key).ToList();

            if (alike.Count < 2)
            {
                return false;
            }

            var holding = ScopeNamed(key, name).Concat(ScopeFolded(member.File, key, name)).Where(accepts).Select(each => (each.File.Path, each.Node.Parent)).ToHashSet();
            return alike.Exists(type => !holding.Contains((type.File.Path, type.Node.Id)));
        }

        /// <summary>
        /// The members named <paramref name="name"/> declared to extend the language's root type (<see cref="Rooted"/>) that
        /// <paramref name="from"/> reaches, or that are the type's own wherever they are: what a value of any type reaches by the name.
        /// </summary>
        private IReadOnlyList<Declaration> RootedNamed(Declaration from, string name, Func<Declaration, bool> accepts)
            => [.. ExtensionsNamed(name).Where(extension => accepts(extension) && Rooted(extension) && (extension.Node.Joined || Reaches(from, extension)))];

        /// <summary>
        /// Whether <paramref name="extension"/>, a member declared to extend a type, extends its language's root type
        /// (<see cref="ICodeGraphExtractor.RootTypes"/>) - one no type of the repository's is named so (<see cref="Extended"/>) -
        /// which every value is of: it is reached from a value of any type, the repository's or not, by its name.
        /// </summary>
        private bool Rooted(Declaration extension)
            => extension.File.Language is { } language && Roots.Value[language].Contains(extension.Node.Extends!, StringComparer.Ordinal) && Extended(extension).Count == 0;

        /// <summary>Of each implementation, the names its code writes its language's root type by (<see cref="ICodeGraphExtractor.RootTypes"/>).</summary>
        private static readonly Lazy<ILookup<string, string>> Roots = new(() => CodeGraphExtractors.OfThisBuild.All
            .SelectMany(extractor => extractor.RootTypes.Select(root => (Of: extractor.Language, Root: root)))
            .ToLookup(pair => pair.Of, pair => pair.Root, StringComparer.Ordinal));

        /// <summary>Of each implementation, the names its code writes the types the language itself gives by (<see cref="ICodeGraphExtractor.BuiltInTypes"/>).</summary>
        private static readonly Lazy<ILookup<string, string>> BuiltIns = new(() => CodeGraphExtractors.OfThisBuild.All
            .SelectMany(extractor => extractor.BuiltInTypes.Select(type => (Of: extractor.Language, Type: type)))
            .ToLookup(pair => pair.Of, pair => pair.Type, StringComparer.Ordinal));

        /// <summary>
        /// The members named <paramref name="name"/> a value of a type none of the repository's files declares - one of
        /// <paramref name="types"/>, as the code writes it - may answer by being of a type of the repository's built on that one:
        /// a value's, of a language that shares names with <paramref name="from"/>'s, never one its type holds alone
        /// (<see cref="CodeModifiers.Static"/>, <see cref="CodeModifiers.Constant"/>), one private to it, nor a constructor. Of a
        /// value of the language's root type (<see cref="ICodeGraphExtractor.RootTypes"/>), what every type is built on, a member
        /// its own code says overrides one (<see cref="CodeModifiers.Override"/>); of one of any other type, one of a type built,
        /// at any depth along the bases found, on a type written by that name - by that whole name, from a file that writes its names whole (<see cref="Unshown"/>) - what derives from it,
        /// and never a type built on another outside the tree, which nothing says the value's is. Of a value of an array's type,
        /// none; of one whose type the code does not write, none - what is told of it is a doubt's.
        /// </summary>
        private IReadOnlyList<Declaration> Dispatched(Declaration from, string name, Func<Declaration, bool> accepts, IReadOnlyList<string> types)
        {
            if (types.Count == 0 || from.File.Language is not { } language)
            {
                return [];
            }

            var rooted = false;

            // A file that writes its names whole writes a type outside the tree so too: that one, and none of its last name alone.
            var whole = WrittenWhole(from);
            string Written(string type) => whole ? type : WrittenName(type);
            var named = new HashSet<string>(whole && Folding(from.File) is { } names ? names.Comparer : StringComparer.Ordinal);

            foreach (var written in types)
            {
                var type = written.Trim().TrimEnd('?');

                if (type.EndsWith(']'))
                {
                    continue;
                }

                if (Roots.Value[language].Contains(type, StringComparer.Ordinal))
                {
                    rooted = true;
                }
                else
                {
                    named.Add(Written(type));
                }
            }

            return !rooted && named.Count == 0 ? [] : Distinct(RepositoryNamed(from.File, name).Where(target => target.Node is { Kind: CodeNodeKinds.Member, Extends: null }
                && target.Node.SubKind != CodeSubKinds.Constructor
                && SharesNames(from.File, target.File)
                && !target.Node.Modifiers.Any(modifier => modifier is CodeModifiers.Static or CodeModifiers.Constant or CodeModifiers.Private)
                && accepts(target)
                && ((rooted && target.Node.Modifiers.Contains(CodeModifiers.Override, StringComparer.Ordinal))
                    || (target.Node.Parent is { } holder && Unshown(holder).Outside is { Count: > 0 } outside
                        && outside.Any(basis => named.Contains(Written(basis)))))));
        }

        /// <summary>The last name of <paramref name="written"/>, a type as code writes it: past its scopes, less its type arguments.</summary>
        private static string WrittenName(string written)
        {
            var bare = written.IndexOf('<', StringComparison.Ordinal) is var open and >= 0 ? written[..open] : written;
            return bare[(bare.LastIndexOf('.') + 1)..].Trim();
        }

        /// <summary>
        /// What of the members of the type <paramref name="id"/> - and of every type it is built on, at any depth along the bases
        /// found, each once - its files may not show: the chains of names each of their bases is written as where it names no type
        /// of the repository's there (<see cref="WrittenBasesOf"/>), a type that may declare what a value of it holds; and whether one
        /// of them is declared in parts (<c>partial</c>) a generator writes one of, unseen (<see cref="PartWritten"/>). Found once.
        /// </summary>
        private Unseen Unshown(QualifiedName id)
            => Cached(_unshown, id, () =>
            {
                var outside = new List<string>();
                var generated = false;
                var seen = new HashSet<QualifiedName> { id };
                var pending = new Stack<QualifiedName>([id]);

                while (pending.TryPop(out var at))
                {
                    var parts = PartsOf(at).Where(part => part.Node.Kind == CodeNodeKinds.Type).ToList();

                    generated |= PartWritten(parts);

                    foreach (var part in parts)
                    {
                        outside.AddRange(WrittenBases(part.File)[part.Id].Where(written => !Containers(part, written).Found.Any(type => type.Node.Kind == CodeNodeKinds.Type)));
                    }

                    foreach (var basis in BasesOf(at).Where(seen.Add))
                    {
                        pending.Push(basis);
                    }
                }

                return new Unseen([.. outside.Distinct(StringComparer.Ordinal)], generated);
            });

        /// <summary>
        /// Whether a type, all its <paramref name="parts"/> given, is declared in parts one of which a generator writes, unseen: one a
        /// part or a member of which is marked for one of .NET's own (<see cref="MarkedForGenerator"/>), or of a project whose code
        /// sees one no table names run (<see cref="UnknownGenerated"/>).
        /// </summary>
        private bool PartWritten(IReadOnlyList<Declaration> parts)
            => parts.Any(part => part.Node.Modifiers.Contains(CodeModifiers.Partial, StringComparer.Ordinal)) && parts.Any(part => MarkedForGenerator(part) || UnknownGenerated(part));

        /// <summary>
        /// Whether the part of a type <paramref name="part"/> is, or a member of it, is marked for one of .NET's own generators
        /// by its file: by a reference to an attribute its reader says marks one (<see cref="ExtractReference.Generator"/>) - of
        /// a file its compiler bound, by the full metadata name of the class bound, whatever assembly declares it; of one none
        /// bound, by the name it is written by. Read under the file's own key, each file's marks found once.
        /// </summary>
        private bool MarkedForGenerator(Declaration part)
        {
            if (Said(part) is not { } extract)
            {
                return false;
            }

            if (!_generatorMarked.TryGetValue(extract, out var marked))
            {
                var parents = new Dictionary<QualifiedName, QualifiedName?>();

                foreach (var node in Work.Each(extract.Nodes))
                {
                    parents.TryAdd(node.Id, node.Parent);
                }

                _generatorMarked[extract] = marked = [];

                foreach (var reference in Work.Each(extract.References).Where(reference => reference.Generator))
                {
                    marked.Add(reference.From);

                    if (parents.GetValueOrDefault(reference.From) is { } holder)
                    {
                        marked.Add(holder);
                    }
                }
            }

            return marked.Contains(part.Id);
        }

        /// <summary>What of a type's members its files may not show (<see cref="Unshown"/>): the bases no type of the repository's is, as written, and whether a generator writes a part of it or of a type it is built on.</summary>
        private sealed record Unseen(IReadOnlyList<string> Outside, bool Written)
        {
            /// <summary>Nothing unseen: what is known of a type while it is being found.</summary>
            public static Unseen None { get; } = new([], false);
        }

        /// <summary>What <paramref name="containers"/> hold named <paramref name="name"/>: a member of each type - itself where <paramref name="withSelf"/>, then its bases - or a declaration of each scope.</summary>
        private IReadOnlyList<Declaration> Inside(IReadOnlyList<Declaration> containers, string name, Func<Declaration, bool> accepts, bool withSelf, bool climbs = true)
            => Distinct(containers.SelectMany(container => container.Node.Kind == CodeNodeKinds.Type
                ? InTypes([container], name, accepts, withSelf, climbs)
                : InScope(KeyOf(container.File, container.Node.Qualified), name, accepts, withBases: false).Concat(ScopeFolded(container.File, KeyOf(container.File, container.Node.Qualified), name).Where(accepts))));

        /// <summary>
        /// The members named <paramref name="name"/> declared to extend a type, that <paramref name="from"/> reaches - or that are
        /// the type's own wherever it is (<see cref="ExtractNode.Joined"/>), a prototype's - which extend one of the types of
        /// <paramref name="containers"/> - itself where <paramref name="withSelf"/> - or one of their bases, as its own file names the
        /// type it extends (<see cref="Extended"/>), a constructor function among them; and one extending a type the repository does
        /// not declare written alike (<see cref="WrittenAlike"/>) with <paramref name="written"/>, where none of
        /// <paramref name="containers"/> is, or with a base one of those types or of their bases is written as built on
        /// (<see cref="WrittenBasesOf"/>) - a type built on <c>Backbone.View</c> reaching what the repository adds to its prototype.
        /// The chain is read where <paramref name="writer"/> is declared, which writes it - <paramref name="from"/>, or the value whose
        /// type it says - and the extensions are those <paramref name="from"/> reaches.
        /// </summary>
        private IReadOnlyList<Declaration> Extensions(Declaration from, Declaration writer, IReadOnlyList<Declaration> containers, string? written, string name, Func<Declaration, bool> accepts, bool withSelf)
        {
            if (ExtensionsNamed(name) is not { Count: > 0 } named)
            {
                return [];
            }

            // The types the receiver may be: those the chain names; where it names none, each constructor function a call of the chain
            // finds, read where the chain is written, as an extension finds the one it extends - a value a new of Cart, whose prototype
            // another file writes, makes, declared in a file of its own that binds Cart, whatever the caller's binds.
            var receivers = new HashSet<QualifiedName>();
            var typed = containers.Count == 0 && written is not null ? FunctionsCalled(writer, written) : containers;
            var pending = new Queue<QualifiedName>(typed.Where(container => container.Node.Kind == CodeNodeKinds.Type || IsFunction(container))
                .SelectMany(type => withSelf ? [type.Id] : BasesOf(type.Id)));

            while (pending.TryDequeue(out var id))
            {
                if (receivers.Add(id))
                {
                    foreach (var basis in BasesOf(id))
                    {
                        pending.Enqueue(basis);
                    }
                }
            }

            // The chains the receivers' bases are written as, by their last name - which a chain written alike ends with too - found
            // where an extension of a type the repository does not declare first asks.
            ILookup<string, string>? bases = null;

            // Code that binds a value's members as C# does reaches, on a value of a type none of the repository's files
            // declares, every member declared to extend such a type: what that type converts to - its bases, object - the
            // repository does not show (Outside).
            var outside = containers.Count == 0 && written is not null && BindsByValue(from);

            bool BuiltOn(string extends)
                => (bases ??= receivers.SelectMany(WrittenBasesOf).Distinct(StringComparer.Ordinal).ToLookup(SimpleName, StringComparer.Ordinal))[SimpleName(extends)]
                    .Any(basis => WrittenAlike(extends, basis));

            return Distinct(named.Where(extension => accepts(extension)
                && (Extended(extension) is { Count: > 0 } extended
                    ? extended.Any(type => receivers.Contains(type.Id))
                    : outside || Rooted(extension) || (containers.Count == 0 && written is not null && WrittenAlike(extension.Node.Extends!, written)) || BuiltOn(extension.Node.Extends!))
                && (extension.Node.Joined || Reaches(from, extension))));
        }

        /// <summary>
        /// The chains of names the bases of the type <paramref name="id"/> are written as, by every file that declares a part of it -
        /// each base reference's qualifier's names and its own (<see cref="FileExtract.Written"/>): what a type built on one the
        /// repository does not declare names it by. Read with the type's parts, whose key holds them (<see cref="NodePart"/>).
        /// </summary>
        private IEnumerable<string> WrittenBasesOf(QualifiedName id) => PartsOf(id).SelectMany(part => WrittenBases(part.File)[part.Id]);

        /// <summary>The chains of names the bases of each type <paramref name="file"/> declares are written as, by the type's id: found once a file.</summary>
        private ILookup<QualifiedName, string> WrittenBases(CodeGraphFile file)
        {
            if (!_writtenBases.TryGetValue(file, out var bases))
            {
                var extract = file.Extract!;
                _writtenBases[file] = bases = extract.References.Where(reference => IsBase(reference.Kind))
                    .ToLookup(reference => reference.From, reference => extract.Written(reference.Qualifier) is { } before ? $"{before}.{reference.Name}" : reference.Name);
            }

            return bases;
        }

        /// <summary>
        /// Whether <paramref name="one"/> and <paramref name="other"/>, two chains of names that name a type the repository does not
        /// declare as two files write it, name it alike: the one is the other, or ends it at a name's boundary - <c>String</c> and
        /// <c>System.String</c>, <c>View</c> and <c>Backbone.View</c> - never two whose names before a shared last one differ, as two
        /// modules' defaults do (<c>Pkg.default</c>, <c>Other.default</c>).
        /// </summary>
        private static bool WrittenAlike(string one, string other)
            => string.Equals(one, other, StringComparison.Ordinal) || EndsWithName(one, other) || EndsWithName(other, one);

        /// <summary>
        /// What <paramref name="extension"/>, a member declared to extend a type (<see cref="ExtractNode.Extends"/>), extends, as
        /// its own file names it: each type of that name; else, where none is, each function a call of that chain finds from the
        /// extension (<see cref="FunctionsCalled"/>) - a constructor function another file declares, whose prototype the extension's
        /// file writes. Found once.
        /// </summary>
        private IReadOnlyList<Declaration> Extended(Declaration extension)
            => Cached(_extended, extension, () =>
            {
                var extends = extension.Node.Extends!;

                return Distinct(Containers(extension, extends).Found.Where(container => container.Node.Kind == CodeNodeKinds.Type)) is { Count: > 0 } types
                    ? types
                    : FunctionsCalled(extension, extends);
            });

        /// <summary>
        /// The functions a call of the chain <paramref name="chain"/> finds from <paramref name="from"/>, that it sees, by the ways a
        /// call's reference written with it finds what its names hold - a name alone as one written alone is (its scopes, its file's
        /// imports, the repository's), and a chain's last name as what the names before it hold by it statically: through the import its
        /// prefix is (<see cref="Prefixed"/>, as a constructor a <c>require</c> or a default import binds is, its module's
        /// <c>default</c>), else in the types and scopes those names name (<see cref="Inside"/>) - a declaration no type holds, and a
        /// type's member its own code says is the type's own (<see cref="OfAnInstance"/>) - never an instance's member, a member a
        /// prototype is given among them, whether the type's own file gives it or another (<see cref="Extensions"/>):
        /// <c>Lib.Widget</c> is what <c>Lib</c> holds, never <c>Lib.prototype.Widget</c>, wherever that is written. The one reading of
        /// a chain that names a constructor function, what a prototype's members extend (<see cref="Extended"/>) and what a value of the
        /// type the chain writes is (<see cref="Extensions"/>) alike; and since it reads no extension, what one extension extends is
        /// never found from what another extends, so no finding of what an extension extends asks for itself, through however many
        /// others.
        /// </summary>
        private IReadOnlyList<Declaration> FunctionsCalled(Declaration from, string chain)
        {
            bool Function(Declaration function) => IsFunction(function) && Sees(from, function);

            if (chain.LastIndexOf('.') is not (var dot and > 0))
            {
                return Distinct(Unqualified(from, chain, Function, Function).Found);
            }

            var (before, last) = (chain[..dot], chain[(dot + 1)..]);

            // What a chain reaches by the names before its last is what they hold statically, never an instance's member.
            bool Held(Declaration function) => Function(function) && !OfAnInstance(function);

            return Prefixed(from, before, last, Held) is { Found.Count: > 0 } through
                ? through.Found
                : Inside(Containers(from, before).Found, last, Held, withSelf: true);
        }

        /// <summary>
        /// Whether <paramref name="member"/> is an instance's: a type of its file holds it, and its own code does not say it is the
        /// type's own (<see cref="CodeModifiers.Static"/>) - a method, a member a prototype is given in the type's own file.
        /// </summary>
        private bool OfAnInstance(Declaration member)
            => !member.Node.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal)
                && member.Node.Parent is { } parent && TablesOf(member.File).Owners.TryGetValue(parent, out var holder) && holder.Node.Kind == CodeNodeKinds.Type;

        /// <summary>
        /// Whether <paramref name="function"/> is a constructor function another file writes the prototype of: a function some member
        /// declared to extend a type extends (<see cref="Extended"/>) - the type it is, though its own file declares no type, so its
        /// body's <c>this</c> is read on it (<see cref="EnclosingTypes"/>) and a <c>new</c> of it makes one. The members are looked for
        /// by each name the function is reached by - its own, and each it is exported by, as a file that imports it writes the
        /// chain it extends (<c>Cart.default</c>). Found once.
        /// </summary>
        private bool Constructs(Declaration function)
            => IsFunction(function) && Cached(_constructs, function, () =>
            {
                foreach (var name in ((string[])[function.Node.Name, .. function.Node.Exports ?? []]).Distinct(StringComparer.Ordinal))
                {
                    Touch(Read.Extending, name);

                    if (_tables.Extending.TryGetValue(name, out var extending) && extending.Any(extension => Extended(extension).Any(extended => extended.Id == function.Id)))
                    {
                        return true;
                    }
                }

                return false;
            });

        /// <summary>
        /// Whether <paramref name="from"/> reaches <paramref name="declaration"/>, an extension: the scope it is declared in,
        /// or the one that scope is declared in, is one <paramref name="from"/> is written in, or is at the top of none; or
        /// an import of its file makes it visible - an import of that scope with no prefix, since an alias names a scope and
        /// imports nothing, or of a file that declares it, declares that scope open, or exports one that does - each filter
        /// on the way letting the name it is visible by, the declaration that holds it; or the build writes code for its
        /// file's language unseen (<see cref="WritesUnseen"/>), whose imports - a package's for every file - may make any scope
        /// visible. One its file keeps, or kept to a scope, is reached where it is seen alone.
        /// </summary>
        private bool Reaches(Declaration from, Declaration declaration)
        {
            if (!Sees(from, declaration))
            {
                return false;
            }

            if (declaration.ScopeKey is not { } key || WritesUnseen(from))
            {
                return true;
            }

            var holders = new HashSet<ScopeKey> { key };

            if (ParentOf(key, out var parent))
            {
                if (parent is null)
                {
                    return true;
                }

                holders.Add(parent.Value);
            }

            if (Chain(from).Any(holders.Contains))
            {
                return true;
            }

            // The name an import's filter lets it by: an extension's, whose member this is - itself where nothing holds it.
            var shown = declaration.Node.Parent is { } holderId && PartsOf(holderId) is [var holder, ..] ? holder.Node.Name : declaration.Node.Name;

            return ImportsOf(from.File).Any(made => made.Import.Lets(shown) && (made.Import.Form == CodeImportForms.Scope
                ? made.Import.Prefix is null && holders.Contains(OpenKey(made.Import.Target))
                : FilesOf(made.Import, made.File).Any(target => Exposes(target, shown, holders, declaration.File.Path))));
        }

        /// <summary>
        /// Whether the file at <paramref name="start"/>, imported, makes visible what one of <paramref name="holders"/> holds
        /// or the file <paramref name="declared"/> declares: it is that file, it declares one of those scopes open, or a file
        /// it exports does - the export's filter letting <paramref name="shown"/> - as what the file exposes of that name says
        /// (<see cref="Exposed"/>), found once.
        /// </summary>
        private bool Exposes(string start, string shown, HashSet<ScopeKey> holders, string declared)
        {
            var exposed = Exposed(start, shown);
            return exposed.Files.Contains(declared) || holders.Any(exposed.Opens.Contains);
        }

        /// <summary>
        /// What the file at <paramref name="start"/>, imported, makes visible by <paramref name="shown"/>: itself and each file
        /// it exports - the export's filter letting the name - in turn, and the open scopes each declares. Each file visited
        /// once, however its exports come round, followed on a stack of its own rather than the call's; found once for a file
        /// and a name, every later check reading the first one's answer and what it read.
        /// </summary>
        private Exposure Exposed(string start, string shown)
            => Cached(_exposed, (start, shown), () =>
            {
                var exposure = new Exposure(new HashSet<string>(StringComparer.Ordinal), []);
                var pending = new Stack<string>([start]);

                while (pending.TryPop(out var path))
                {
                    if (!exposure.Files.Add(path))
                    {
                        continue;
                    }

                    _exposedFiles++;
                    exposure.Opens.UnionWith(OpensOf(path).Select(OpenKey));
                    Touch(Read.Imports, path);

                    if (!_byPath.TryGetValue(path, out var file) || file.Extract is null)
                    {
                        continue;
                    }

                    // The files it exports, in the order it exports them: the first pushed last.
                    foreach (var target in Taken(file).Where(export => export.Export && export.Lets(shown)).SelectMany(export => FilesOf(export, file)).Reverse())
                    {
                        pending.Push(target);
                    }
                }

                return exposure;
            });

        /// <summary>What a file imported makes visible by a name (<see cref="Exposed"/>): the files it reaches, and the open scopes they declare.</summary>
        private sealed record Exposure(HashSet<string> Files, HashSet<ScopeKey> Opens)
        {
            /// <summary>Nothing made visible: what is known of an exposure while it is being found, and of one of a cycle kept (<see cref="Cached"/>), which nothing adds to.</summary>
            public static Exposure None { get; } = new(new HashSet<string>(StringComparer.Ordinal), []);
        }

        /// <summary>
        /// A call of <paramref name="name"/> on the value each of <paramref name="values"/> is: through the type each is
        /// declared with; by its name alone where one does not say its type.
        /// </summary>
        private Finds Through(Declaration from, IReadOnlyList<Declaration> values, string name, Func<Declaration, bool> accepts)
            => values.Any(value => value.Node.ValueType is null)
                ? ByName(from, name, accepts, onValue: true)
                : Of(from, values, name, accepts);

        /// <summary>
        /// A member of a value whose type nothing says, by its name in the repository alone - unbound (<see cref="Finds.Unbound"/>),
        /// a doubt at the site and no link: never a type, which no call on a value makes; and, where it is reached through a value
        /// (<paramref name="onValue"/>) - never a name that may be a scope's or a type's - and <paramref name="from"/>'s code binds
        /// a value's members as C# does (<see cref="BindsByValue"/>), what a value reaches alone (<see cref="ByValue"/>). Of code bound by
        /// its declarations alone (<see cref="ByDeclaration"/>), none: the reference is bound to nothing, and signed so.
        /// </summary>
        private Finds ByName(Declaration from, string name, Func<Declaration, bool> accepts, bool onValue)
        {
            if (ByDeclaration(from))
            {
                return Finds.None with { Untyped = true };
            }

            var instances = onValue && BindsByValue(from);

            return new(Repository(from, name, target => accepts(target) && target.Node.Kind != CodeNodeKinds.Type && (!instances || ByValue(from, target))), CodeConfidences.Unique) { Unbound = true };
        }

        /// <summary>
        /// Whether <paramref name="target"/> is what a value reaches by its name, as C# binds it: a member declared to extend a
        /// type (<see cref="ExtractNode.Extends"/>), whose receiver the value is; else an instance's - never one its type holds
        /// alone (<see cref="CodeModifiers.Static"/>, <see cref="CodeModifiers.Constant"/>), which the type's name reaches, nor a
        /// constructor (<see cref="CodeSubKinds.Constructor"/>), which a new of the type does - and one
        /// <see cref="CodeModifiers.Private"/> to its type only from code written in that type, at any depth.
        /// </summary>
        private bool ByValue(Declaration from, Declaration target)
        {
            var modifiers = target.Node.Modifiers;

            return target.Node.Extends is not null
                || (!modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal) && !modifiers.Contains(CodeModifiers.Constant, StringComparer.Ordinal)
                    && target.Node.SubKind != CodeSubKinds.Constructor
                    && (!modifiers.Contains(CodeModifiers.Private, StringComparer.Ordinal) || (target.Node.Parent is { } holder && WrittenIn(from, holder))));
        }

        /// <summary>Whether <paramref name="from"/> is <paramref name="holder"/> or is written in it, at any depth: its parents in its own file, walked up on a loop.</summary>
        private bool WrittenIn(Declaration from, QualifiedName holder)
        {
            var owners = TablesOf(from.File).Owners;
            var walked = new HashSet<QualifiedName>();

            for (var at = from; ;)
            {
                if (at.Id == holder)
                {
                    return true;
                }

                if (at.Node.Parent is not { } parent || !walked.Add(parent) || !owners.TryGetValue(parent, out var next))
                {
                    return false;
                }

                at = next;
            }
        }

        /// <summary>
        /// What <paramref name="name"/> is on a value of a type none of the repository's files declares (<see cref="ChainedKind.Outside"/>):
        /// a member named so declared to extend such a type - one whose own file names no type of the repository's as what it
        /// extends (<see cref="Extended"/>), the language's root type among them - that <paramref name="from"/> reaches, or that is
        /// the type's own wherever it is; and a member a type of the repository's built on such a type answers it with
        /// (<see cref="Dispatched"/>), the value being of that one: nothing else the repository declares.
        /// </summary>
        private IReadOnlyList<Declaration> Outside(Declaration from, string name, Func<Declaration, bool> accepts, IReadOnlyList<string> types)
            => Distinct([.. ExtensionsNamed(name).Where(extension => accepts(extension) && Extended(extension).Count == 0 && (extension.Node.Joined || Reaches(from, extension))), .. Dispatched(from, name, accepts, types)]);

        /// <summary>
        /// What <paramref name="name"/> - a value's member, or what a call of it returns (<paramref name="call"/>) - gives on a value
        /// of a type none of the repository's files declares - one <paramref name="types"/> names where the code writes it - where
        /// <paramref name="from"/>'s code binds a value's members as C# does (<see cref="BindsByValue"/>): a value
        /// of such a type too (<see cref="ChainedKind.Outside"/>) - but nothing known where that type is written with type arguments
        /// (<paramref name="generic"/>), which may be the repository's types, or where what the repository declares is reached by
        /// the name on such a value (<see cref="Outside"/>), which may give one of its own; and of a type a generator no table names
        /// may write (<see cref="MayBeGenerated"/>), whose members' types are the repository's unseen, a value of what such a
        /// generator writes (<see cref="Chained.OfGenerator"/>), a doubt of its own and never a name looked for alone. Where the
        /// code does not bind so, its reader vouches for no type of a value of such a type's member, nor of what a call returns:
        /// nothing says.
        /// </summary>
        private Chained Unheld(Declaration from, bool generic, string name, bool call, IReadOnlyList<string> types)
            => !BindsByValue(from) ? Chained.None
                : generic || Outside(from, name, _ => true, types).Count > 0 ? Chained.None
                : types.Any(type => MayBeGenerated(from, type)) ? Chained.OfGenerator
                : Chained.Outside;

        /// <summary>
        /// Whether <paramref name="type"/>, a type's name written where <paramref name="from"/> is declared that no file of the
        /// repository's declares, may be one a generator writes unseen: one of none of the types the language itself gives
        /// (<see cref="ICodeGraphExtractor.BuiltInTypes"/>), where a project <paramref name="from"/>'s code sees runs a generator no
        /// table names (<see cref="UnknownGenerated"/>). .NET's own the table names write their types in namespaces of their own,
        /// which no code of the repository's names.
        /// </summary>
        private bool MayBeGenerated(Declaration from, string type)
            => from.File.Language is { } language && !BuiltIns.Value[language].Contains(type, StringComparer.Ordinal) && UnknownGenerated(from);

        /// <summary>
        /// Whether a project whose code <paramref name="from"/>'s code sees - one that may build its file, and each it references
        /// at any remove - runs a generator no table names (<see cref="CodeGraphFile.Generators"/>), where its language binds names
        /// in its project alone (<see cref="CodeProjectsSeen.Generated"/>): any project of the tree's, where which it sees is not
        /// told. Read under the projects' one key, which holds each project's generators, so a finding that read it is found again
        /// where they change.
        /// </summary>
        private bool UnknownGenerated(Declaration from)
        {
            if (!CodeProjectsSeen.Binds(from.File.Language))
            {
                return false;
            }

            Touch(Read.Projects, string.Empty);
            return _projectsSeen.Generated(from.File.Path);
        }

        /// <summary>
        /// Whether the build writes code of <paramref name="from"/>'s language, or of one that shares names with it, that no file
        /// of the tree holds (<see cref="FileExtract.Generates"/>): a generator's types and members, and what a package's own build
        /// files import for every file. Which project's code that is the link does not ask - any project's is: read under the
        /// language's key, as what every file of it imports is.
        /// </summary>
        private bool WritesUnseen(Declaration from)
            => from.File.Language is { } language && NamingLanguages(language).Any(named =>
            {
                Touch(Read.Global, named);
                return _tables.Generated.ContainsKey(named);
            });

        /// <summary><paramref name="language"/>, and each implementation it shares names with (<see cref="SharesNames"/>), in order.</summary>
        private static IReadOnlyList<string> NamingLanguages(string language) => CodeGraphExtractors.OfThisBuild.Naming(language);

        /// <summary>
        /// Whether <paramref name="name"/>, a chain's first name that no value the scopes hold is and nothing of the repository's is
        /// named, names no value the code may yet reach by it alone: none an import with no prefix makes visible - a member of the
        /// type a C# <c>using static</c> names - nor one a type <paramref name="from"/> is written in may hold through a base written
        /// with type arguments, whose members' values may be of those types, the repository's. Of a base written with none, a value
        /// is of a type of none of the repository's files, as what the name of such a type reaches is.
        /// </summary>
        private bool Unbound(Declaration from, string name)
        {
            if (ImportsOf(from.File).Any(made => made.Import.Prefix is null && made.Import.Lets(name) && Imported(made.Import, made.File, name, IsValue).Count > 0))
            {
                return false;
            }

            var owners = TablesOf(from.File).Owners;
            var walked = new HashSet<QualifiedName>();
            var pending = new Stack<QualifiedName>();

            for (var at = from; ;)
            {
                if (at.Node.Kind == CodeNodeKinds.Type)
                {
                    pending.Push(at.Id);
                }

                if (at.Node.Parent is not { } parent || !walked.Add(parent) || !owners.TryGetValue(parent, out var holder))
                {
                    break;
                }

                at = holder;
            }

            var seen = new HashSet<QualifiedName>();

            while (pending.TryPop(out var type))
            {
                if (!seen.Add(type))
                {
                    continue;
                }

                if (WrittenBasesOf(type).Any(WrittenGeneric))
                {
                    return false;
                }

                foreach (var basis in BasesOf(type))
                {
                    pending.Push(basis);
                }
            }

            return true;
        }

        /// <summary>Whether <paramref name="type"/>, a type as a reader writes it, is given type arguments - their count after a backtick, as a generic name is written.</summary>
        private static bool WrittenGeneric(string type) => type.Contains('`', StringComparison.Ordinal);

        /// <summary>
        /// What <paramref name="name"/> is in the type each of <paramref name="values"/> is declared with, as that member's own file names it -
        /// the types its chain names, and where it names none the constructor functions a call of it finds, read alike from the value
        /// (<see cref="Typed"/>) - as sure as the least sure and as doubted as the most doubted of those that find it.
        /// </summary>
        private Finds Of(Declaration from, IReadOnlyList<Declaration> values, string name, Func<Declaration, bool> accepts)
        {
            var each = values.Select(value => Typed(from, value, Containers(value, value.Node.ValueType!), value.Node.ValueType!, name, accepts, withSelf: true, value: true)).ToList();
            var finding = each.Where(typed => typed.Found.Count > 0).ToList();

            return new Finds(
                Distinct(each.SelectMany(typed => typed.Found)),
                finding.Select(typed => typed.Confidence).Aggregate(CodeConfidences.Exact, CodeConfidences.Weaker),
                finding.Select(typed => typed.Doubt).Aggregate(ImportDoubt.None, Doubtier))
            {
                Generated = each.Exists(typed => typed.Generated),
            };
        }

        /// <summary>
        /// What <paramref name="qualifier"/>, the qualifier of the reference at <paramref name="place"/>, comes to from where
        /// <paramref name="from"/> stands (<see cref="Chained.Values"/>): a chain written as links read link by link, each link's chain
        /// read once whatever reads it - so a chain of n names costs n steps, the use of each of its names and the call on it reading the
        /// links before them once - and one that writes its names, by them (<see cref="Fold"/>): its first name a value the scopes it is
        /// written in hold - nearest first, with each type's bases, and none past one that declares a type or a scope of that name - or a
        /// type's, whose value its second name is; each next one a value of the type the one before is declared with; or the values of the
        /// first link whose type is not said, which a call is looked for through by its name alone. No values where its first name is no
        /// value; none where a link's type is not the repository's, or holds no value of the next name.
        /// </summary>
        private Chained ValuesOf(Declaration from, ExtractQualifier qualifier, ReferenceAt place)
            => qualifier.Link is { } link ? ChainTo(from, place with { At = link }) : qualifier.Name is { } written ? Fold(from, written.Whole(), qualifier.Kind == CodeQualifierKinds.Named) : Chained.None;

        /// <summary>
        /// What the chain the reference at <paramref name="place"/> ends - its qualifier's names, then its own - comes to from
        /// where <paramref name="from"/> stands: answered once, link by link on the memo's own stack, never a call into
        /// itself however long the chain; the finding under way reads what answering it read, through the link's reads whole.
        /// </summary>
        private Chained ChainTo(Declaration from, ReferenceAt place)
        {
            var answer = _chains.Of(new ChainKey(from, place));
            _reads?.Through.Add(answer.Reads);
            return answer.State;
        }

        /// <summary>
        /// A memo of the chains links end, emptied whenever the bases they were read through are not the ones known now. A
        /// link is stepped once for each declaration, chain before it and name: two chains a declaration writes alike - the
        /// same names on the same first name - are one chain, however many statements write it, each link read once.
        /// </summary>
        private Memo<ChainKey, ChainAnswer> NewChains() => new(
            key => key.Place.File.Extract!.References[key.Place.At].Qualifier is { } qualifier && (qualifier.Link ?? qualifier.Or?.Link) is { } link ? [key with { Place = key.Place with { At = link } }] : [],
            (key, before) =>
            {
                var reference = key.Place.File.Extract!.References[key.Place.At];
                var prefix = before.Count > 0 ? before[0] : null;

                if (ByDeclaration(key.From))
                {
                    return DeclaredAt(key.From, reference, key.Place);
                }

                var link = new ChainLink(key.From, prefix, prefix is null ? reference.Qualifier?.Name?.Whole() : null, prefix is null && reference.Qualifier?.Kind is CodeQualifierKinds.Type or CodeQualifierKinds.This or CodeQualifierKinds.Named ? reference.Qualifier.Kind : null, reference.Name, reference.Kind == CodeEdgeKinds.Calls);

                return _chainSteps.Of(_makings, link, () =>
                {
                    var outer = _reads;
                    var reads = _reads = new Reading();

                    try
                    {
                        // A first link's qualifier of a type - a variable's declared type, which no lookup of the variable finds -
                        // begins the chain at that type's value; one of this at what this is, its names read on it; any other at
                        // what its names come to. A link that is a call is what it returns.
                        var head = link.HeadKind == CodeQualifierKinds.This ? OfThis(key.From, Selves(key.From), link.Head)
                            : link.Head is not { } written ? Chained.None
                            : link.HeadKind == CodeQualifierKinds.Type ? Typing(Containers(key.From, written), written)
                            : Fold(key.From, written, link.HeadKind == CodeQualifierKinds.Named);
                        var state = Step(key.From, prefix?.State ?? head, reference.Name, link.Call);
                        _chainLinks++;

                        if (prefix is not null)
                        {
                            reads.Through.Add(prefix.Reads);
                        }

                        return new ChainAnswer(state, reads.Kept());
                    }
                    finally
                    {
                        _reads = outer;
                    }
                });
            },
            _ => ChainAnswer.None,
            ChainKey.Comparer,
            _makings,
            (_, made, cycle) => NothingKnown(made, cycle));

        /// <summary>
        /// What the reference at <paramref name="place"/>, of code bound by its declarations alone (<see cref="ByDeclaration"/>), gives
        /// - a call what its callee returns, any other the value it names: a value of the type each declaration it is bound to says it
        /// is of (<see cref="ExtractNode.Returns"/>, <see cref="ExtractNode.ValueType"/>), one that returns its own a value of what it is
        /// called on; nothing known where it is bound to none, or they do not all say one.
        /// </summary>
        private ChainAnswer DeclaredAt(Declaration from, ExtractReference reference, ReferenceAt place)
        {
            var outer = _reads;
            var reads = _reads = new Reading();

            try
            {
                _chainLinks++;
                var (alone, found) = reference.Qualifier is { } said && (said.Or is not null || said.IsOnCondition)
                    ? Proved(LookedFrom(from, reference), reference, place)
                    : (reference, Found(LookedFrom(from, reference), reference, place));
                var types = found.Unbound ? [] : found.Found.Select(target => IsFunction(target) ? target.Node.Returns : target.Node.ValueType).Distinct(StringComparer.Ordinal).ToList();
                var state = types is not [{ } type] ? Chained.None
                    : type == ExtractNode.ReturnsItsOwn ? CalledOn(from, alone, place)
                    : Typing(Containers(found.Found[0], type) with { Doubt = found.Doubt }, type);

                return new ChainAnswer(state, reads.Kept());
            }
            finally
            {
                _reads = outer;
            }
        }

        /// <summary>The type the member <paramref name="reference"/> names is called on, as its qualifier says it: this, a type, or what a value linked to is.</summary>
        private Chained CalledOn(Declaration from, ExtractReference reference, ReferenceAt place) => reference.Qualifier switch
        {
            { Kind: CodeQualifierKinds.This, Name: null } or { OfThis: true } => new Chained(ChainedKind.Types, Selves(from), null),
            { Kind: CodeQualifierKinds.Type, Name: { } name } => Typing(Containers(from, name.Whole()), name.Whole()),
            { Kind: CodeQualifierKinds.Value, Link: { } link } => ChainTo(from, place with { At = link }),
            _ => Chained.None,
        };

        /// <summary>
        /// What the chain of names <paramref name="written"/> comes to from where <paramref name="from"/> stands, a name at a time:
        /// its first a name the code writes where a type's may be (<paramref name="named"/>, <see cref="CodeQualifierKinds.Named"/>), or a value's.
        /// </summary>
        private Chained Fold(Declaration from, string written, bool named)
        {
            var parts = written.Split('.');
            var state = Head(from, parts[0], named);

            for (var at = 1; at < parts.Length; at++)
            {
                state = Step(from, state, parts[at]);
            }

            return state;
        }

        /// <summary>
        /// A chain's first name, <paramref name="name"/>: a value the scopes hold - nearest first, with each type's bases, none past
        /// one that declares a type or a scope of that name - else a name a type may be, which the code writes where a type's may be
        /// where <paramref name="named"/> (<see cref="Chained.Named"/>).
        /// </summary>
        private Chained Head(Declaration from, string name, bool named)
        {
            IReadOnlyList<Declaration> values = [.. Scoped(from, name, declaration => (IsValue(declaration) || IsContainer(declaration)) && Sees(from, declaration)).Where(IsValue)];

            return values.Count > 0 ? new Chained(ChainedKind.Values, values, null) : new Chained(ChainedKind.Head, [], name) { Named = named };
        }

        /// <summary>
        /// The chain <paramref name="before"/> stands for, one name longer - a value's member, or, where it is a call
        /// (<paramref name="call"/>), what the call returns: after a first name no value is, the member of the type it names -
        /// <c>Cache.Instance</c> - else no value at all, but where the code writes it where a type's may be
        /// (<see cref="Chained.Named"/>) and it names nothing of the repository's nor any value the code may reach by it unseen
        /// (<see cref="Unbound"/>), what a member of a type of none of its files gives (<see cref="Unheld"/>) - a value's name
        /// no value of the repository's is may be one the language gives the code, a setter's <c>value</c>;
        /// after values, the value of the next name in the type each is declared with, none where those types hold none - the
        /// rest of the chain then holding none - and the values themselves where one does not say its type, which a call is
        /// looked for through by its name alone; after the types a first link's type names, alike; after values, or a type, of
        /// none of the repository's files, and after a value of such a type, what a member of such a type gives. What a call of a
        /// member of the repository's returns, nothing here says.
        /// </summary>
        private Chained Step(Declaration from, Chained before, string name, bool call = false)
        {
            switch (before.Kind)
            {
                case ChainedKind.Head:
                    var containers = WrittenWhole(from) ? Containers(from, before.Head!) : NamedContainers(from, before.Head!);
                    var held = Step(from, Typing(containers, before.Head), name, call);

                    return held.Kind == ChainedKind.Values || held.Generated || (held.Kind == ChainedKind.Outside && before.Named && containers.Found.Count == 0 && Unbound(from, before.Head!)) ? held : Chained.None;

                case ChainedKind.Types when before.Found.Count == 0 && before.Head is { } type:
                    return Unheld(from, WrittenGeneric(type), name, call, [type]);

                case ChainedKind.Types when call:
                    return before.Found.Count > 0 && InTypes(before.Found, name, _ => true, withSelf: true).Count == 0 ? Missing(from, before.Found, name, call) : Chained.None;

                case ChainedKind.Types:
                    var typed = before.Found.Count > 0 ? InTypes(before.Found, name, IsValue, withSelf: true) : [];

                    return typed.Count > 0 ? new Chained(ChainedKind.Values, typed, null, before.Doubt) : Missing(from, before.Found, name, call);

                case ChainedKind.Values when before.Found.Any(value => value.Node.ValueType is null):
                    return call ? Chained.None : before with { Kind = ChainedKind.Untyped };

                case ChainedKind.Values:
                    if (!call && Of(from, before.Found, name, IsValue) is { Found.Count: > 0 } next)
                    {
                        return new Chained(ChainedKind.Values, next.Found, null, Doubtier(before.Doubt, next.Doubt));
                    }

                    // What each value's type is: the repository's - which holds none of the name - or none of its files'.
                    var typing = before.Found.Select(value => (Value: value, Types: Containers(value, value.Node.ValueType!).Found)).ToList();
                    var unheld = typing.Where(of => of.Types.Count == 0).Select(of => of.Value.Node.ValueType!).ToList();
                    var missing = typing.Count > unheld.Count ? Missing(from, Distinct(typing.SelectMany(of => of.Types).Where(type => type.Node.Kind == CodeNodeKinds.Type)), name, call) : null;
                    var outside = unheld.Count > 0 ? Unheld(from, unheld.Any(WrittenGeneric), name, call, unheld) : null;

                    return Larger(missing, outside);

                case ChainedKind.Outside:
                    return Unheld(from, generic: false, name, call, []);

                default:
                    return call ? Chained.None : before;
            }
        }

        /// <summary>
        /// What <paramref name="name"/> - a member, or what a call of one returns (<paramref name="call"/>) - gives on a value or a
        /// type of <paramref name="types"/>, the repository's, none of which holds a value so named nor any type of the repository's
        /// they are built on: what a call returns, nothing says; where <paramref name="from"/>'s code does not bind a value's members
        /// as C# does (<see cref="BindsByValue"/>), its reader vouches for no member a type does not declare - code
        /// may give one as it runs - so nothing says either; of a type declared in parts, one of which a generator may write
        /// unseen (<see cref="Unshown"/>), a value of what a generator writes (<see cref="Chained.OfGenerator"/>), a call of it
        /// too - a doubt of its own, never a name looked for alone; of a type built on one no file of the repository's declares,
        /// what a member of that one gives (<see cref="Unheld"/>); else nothing the repository declares.
        /// </summary>
        private Chained Missing(Declaration from, IReadOnlyList<Declaration> types, string name, bool call)
        {
            if (!BindsByValue(from))
            {
                return Chained.None;
            }

            var unshown = types.Select(type => Unshown(type.Id)).ToList();

            if (unshown.Exists(type => type.Written))
            {
                return Chained.OfGenerator;
            }

            if (call)
            {
                return Chained.None;
            }

            var outside = unshown.SelectMany(type => type.Outside).Distinct(StringComparer.Ordinal).ToList();

            return outside.Count > 0 ? Unheld(from, outside.Exists(WrittenGeneric), name, call, outside) : Chained.Empty;
        }

        /// <summary>
        /// What either of two answers for one chain's link, each where given, lets the rest of the chain reach: nothing known
        /// (<see cref="ChainedKind.None"/>) where either says so; else a value of a type none of the repository's files declares
        /// where either is one - of what a generator writes where either is (<see cref="Chained.Generated"/>); else nothing the
        /// repository declares.
        /// </summary>
        private static Chained Larger(Chained? one, Chained? other)
            => one is null ? other ?? Chained.Empty
                : other is null ? one
                : one.Kind == ChainedKind.None || other.Kind == ChainedKind.None ? Chained.None
                : one.Generated || other.Generated ? Chained.OfGenerator
                : one.Kind == ChainedKind.Outside || other.Kind == ChainedKind.Outside ? Chained.Outside
                : Chained.Empty;

        /// <summary>
        /// What the file of <paramref name="from"/> says of itself (<see cref="CodeGraphFile.Extract"/>), read under the file's own key -
        /// <see cref="Read.Opens"/> by its path, which holds what a file says of itself (<c>Parts</c>): whether it binds its names
        /// within it (<see cref="BoundWithin"/>) and whether it writes its type names whole (<see cref="WrittenWhole"/>) are read of another
        /// file through the value it declares, so a finding that read either is found again when it changes. The one place that key is read;
        /// a file's own findings read it of their own file, and are found again when it changes whatever they read.
        /// </summary>
        private FileExtract? Said(Declaration from)
        {
            Touch(Read.Opens, from.File.Path);
            return from.File.Extract;
        }

        /// <summary>
        /// Whether the code of <paramref name="from"/>, the node a reference is made in, binds a value's members as C# does, as its
        /// file's extract says of the part of the file it is of (<see cref="FileExtract.InstancesByValueAt"/>) - a Razor file's C#
        /// so, a script a markup file holds not: read as what the file says of itself is (<see cref="Said"/>). The one way the
        /// linker asks it.
        /// </summary>
        private bool BindsByValue(Declaration from) => Said(from) is { } said && said.InstancesByValueAt(from.Node.Id);

        /// <summary>
        /// Whether <paramref name="from"/>'s file writes its type and scope names whole (<see cref="FileExtract.WrittenWhole"/>): a name it
        /// writes is the type or scope of that whole qualified name alone. The one place that rule is read.
        /// </summary>
        private bool WrittenWhole(Declaration from) => Said(from) is { WrittenWhole: true };

        /// <summary>
        /// Whether the code of <paramref name="from"/>'s file is bound by its declarations alone (<see cref="FileExtract.ByDeclaration"/>).
        /// The one place that rule is read.
        /// </summary>
        private bool ByDeclaration(Declaration from) => Said(from) is { ByDeclaration: true };

        /// <summary>
        /// The types and scopes <paramref name="written"/> names from where <paramref name="from"/> stands: where <paramref name="from"/>'s
        /// file writes its names whole (<see cref="WrittenWhole"/>), those whose whole qualified name it is, alone and <c>exact</c> - never
        /// one looked for from where the code stands; else those <see cref="NamedContainers(Declaration, string)"/> finds, else every one
        /// whose qualified name ends with it - but where <paramref name="from"/>'s file binds its names within it (<see cref="BoundWithin"/>),
        /// where a name is no ending's.
        /// </summary>
        private Finds Containers(Declaration from, string written)
            => WrittenWhole(from) ? new Finds(Whole(from, written), CodeConfidences.Exact)
                : NamedContainers(from, written) is { Found.Count: > 0 } named ? named : new Finds(BoundWithin(from) ? [] : Ending(from, written), CodeConfidences.Unique);

        /// <summary>
        /// The types and scopes of the whole qualified name <paramref name="written"/> that <paramref name="from"/> sees; where none is
        /// and <paramref name="from"/>'s language compares such names by a fold, those of a name it takes for it, found once for each
        /// spelling. A type and a scope of one name, as PHP lets a class and a namespace be, are one id, and the type stands for it:
        /// it is what a value is of, and holds what the scope does.
        /// </summary>
        private IReadOnlyList<Declaration> Whole(Declaration from, string written)
        {
            bool Seen(Declaration container) => IsContainer(container) && Sees(from, container);

            return Distinct(TypesFirst(ContainersOf(written).Where(Seen))) is { Count: > 0 } exact ? exact
                : Folding(from.File) is not { } names ? []
                : Distinct(Cached(_foldedContainers, (from.File.Language!, written), () => (IReadOnlyList<Declaration>)
                    [.. FoldedNamed(SimpleName(written)).Where(container => container.File.Language == from.File.Language && names.Same(container.Node.Qualified.Whole(), written))]).Where(Seen) is var folded ? TypesFirst(folded) : []);

            static IEnumerable<Declaration> TypesFirst(IEnumerable<Declaration> containers)
                => containers.ToLookup(container => container.Node.Kind == CodeNodeKinds.Type) is var parted ? [.. parted[true], .. parted[false]] : [];
        }

        /// <summary>The types among <paramref name="containers"/>, a chain's first types (<see cref="ChainedKind.Types"/>), which <paramref name="written"/> names, as doubted as they are.</summary>
        private static Chained Typing(Finds containers, string? written)
            => new(ChainedKind.Types, Distinct(containers.Found.Where(container => container.Node.Kind == CodeNodeKinds.Type)), written, containers.Doubt);

        /// <summary>
        /// The types and scopes <paramref name="written"/> names from where <paramref name="from"/> stands, nearest first:
        /// one the scopes it is written in declare; else the one whose qualified name it is, where <paramref name="from"/>'s file
        /// does not bind its names within it (<see cref="BoundWithin"/>); else what it is past those scopes - an alias it is or
        /// begins with, an import's, the repository's - as doubted as the imports it is found through leave it (<see cref="Beyond"/>).
        /// </summary>
        private Finds NamedContainers(Declaration from, string written)
        {
            bool Seen(Declaration container) => IsContainer(container) && Sees(from, container);

            // What a name is from one place it is the same from every declaration there that is alike reached by a receiver alone or
            // not - which the scopes looked in (Scoped) and what is seen (Sees) answer by: found once for each.
            return Cached(_containersFound, (from.File.Path, from.ScopeKey, ByReceiver(from), written), () =>
            {
                if (Scoped(from, written, Seen) is { Count: > 0 } scoped)
                {
                    return new Finds(scoped, CodeConfidences.Exact);
                }

                return FromTheTop(from, written, Seen) is { Count: > 0 } named
                    ? new Finds(named, CodeConfidences.Exact)
                    : Beyond(from, written, Seen, Seen);
            });
        }

        /// <summary>
        /// Whether <paramref name="from"/>'s file binds its names within it (<see cref="FileExtract.BoundWithin"/>): a name neither its
        /// scopes nor its imports bind is bound by nothing - neither a declaration of the repository's by its name, nor the type or
        /// scope whose whole qualified name a qualifier writes or whose name ends with it. The one place that rule is read, of the file
        /// under its own key (<see cref="Said"/>).
        /// </summary>
        private bool BoundWithin(Declaration from) => Said(from) is { BoundWithin: true };

        /// <summary>Every type and scope <paramref name="from"/>'s file sees whose qualified name ends with <paramref name="written"/> at a name's boundary: found once for each.</summary>
        private IReadOnlyList<Declaration> Ending(Declaration from, string written)
        {
            var ending = Cached(_endings, written, () => Distinct(QualifiedEnding(Trailing(written))
                .Where(qualified => EndsWithName(qualified.Whole(), written))
                .SelectMany(qualified => ContainersOf(qualified))));

            return ending.Any(container => container.FileOnly || container.SeenKey is not null) ? [.. ending.Where(container => Sees(from, container))] : ending;
        }

        /// <summary>
        /// The types and scopes the chain <paramref name="written"/> names from where <paramref name="from"/> stands, as
        /// <see cref="Containers(Declaration, string)"/> finds those its names written out name: where <paramref name="from"/>'s file
        /// writes its names whole (<see cref="WrittenWhole"/>), those of the whole name its names spell; else those
        /// <see cref="NamedContainers(Declaration, ChainName)"/> finds, else every one whose qualified name ends with it.
        /// </summary>
        private Finds Containers(Declaration from, ChainName written)
            => WrittenWhole(from) ? Containers(from, written.Text())
                : NamedContainers(from, written) is { Found.Count: > 0 } named ? named : new Finds(BoundWithin(from) ? [] : Ending(from, written), CodeConfidences.Unique);

        /// <summary>
        /// What <see cref="NamedContainers(Declaration, string)"/> finds of the names the chain <paramref name="written"/>
        /// writes, each step from what the chain before its last name found, never from its names written out: where some
        /// declaration is named as the chain writes - a name of dots, which only such a name reaches in the scopes, the
        /// imports and the repository - by its names written out, as that one finds them; else the one whose qualified name
        /// it is, else what an alias it begins with stands for, its names past the alias in that scope, as doubted as the imports it
        /// is found through leave it (<see cref="AliasedBy"/>). Found once from one file and scope for what is reached by a receiver
        /// alone and once for what is not, as the scopes looked in answer.
        /// </summary>
        private Finds NamedContainers(Declaration from, ChainName written)
        {
            bool Seen(Declaration container) => IsContainer(container) && Sees(from, container);

            return Cached(_chainContainersFound, (from.File.Path, from.ScopeKey, ByReceiver(from), written), () =>
            {
                if (At(_tables.DottedNames, written) is { Named: true })
                {
                    return NamedContainers(from, written.Text());
                }

                // No declaration is named so, whatever scope it is looked for in: a name of its end come or gone finds it again.
                Touch(Read.Name, DottedEnd(written.Name));

                if (!BoundWithin(from) && Distinct(Held(At(_tables.QualifiedNames, written), written).Where(Seen)) is { Count: > 0 } named)
                {
                    return new Finds(named, CodeConfidences.Exact);
                }

                return AliasedBy(from.File, written, Seen);
            });
        }

        /// <summary>
        /// What the chain <paramref name="written"/> stands for past the prefix of each import <paramref name="file"/> makes that it
        /// is or begins with - however many names the prefix writes - as <see cref="Aliased(CodeGraphFile, string, Func{Declaration, bool})"/> reads its names
        /// written out: a scope import's, the types and scopes of its target's name and the chain's names past the prefix; a file
        /// import's, the types and scopes it makes visible by the first name past the prefix - those of the one name it shows where
        /// its prefix stands for that name - and each next name a member of the one before. Each chain is answered once for the
        /// file, a step from the chain before its last name (<see cref="NewAliases"/>), so a chain of any length costs a step a
        /// name, its names never written out; the finding under way reads what answering it read.
        /// </summary>
        private Finds AliasedBy(CodeGraphFile file, ChainName written, Func<Declaration, bool> accepts)
        {
            var answer = _aliases.Of((file.Path, written));
            _reads?.Through.Add(answer.Reads);

            // Each import's place as doubted as the import leaves what it reaches (<see cref="AliasState.Doubt"/>): a type an import of
            // two places reached a candidate, as a name it reached is.
            return Joined(answer.Reached.Select(reached => ((IReadOnlyList<Declaration>)[.. reached.Containers.Where(accepts)], reached.Doubt)));
        }

        /// <summary>
        /// A memo of what each chain of names stands for past the prefixes of its file's imports (<see cref="AliasedBy"/>), emptied
        /// whenever the bases its members were looked for through are not the ones known now: a chain's answer is the chain before
        /// it stepped by its last name, with the imports whose prefix it writes begun.
        /// </summary>
        private Memo<(string Path, ChainName Chain), AliasAnswer> NewAliases() => new(
            key => key.Chain.Before is { } before ? [(key.Path, before)] : [],
            (key, before) =>
            {
                var outer = _reads;
                var reads = _reads = new Reading();

                try
                {
                    var states = new List<AliasState>();

                    if (before.Count > 0)
                    {
                        reads.Through.Add(before[0].Reads);

                        foreach (var state in before[0].States)
                        {
                            if (Stepped(state, key.Chain.Name) is { } next)
                            {
                                states.Add(next);
                            }
                        }
                    }

                    // An import whose prefix the chain writes is begun at it: a scope import's at its target's name, a file import's at
                    // what it makes visible.
                    foreach (var (import, owner) in PrefixedBy(_byPath[key.Path], key.Chain))
                    {
                        states.Add(new AliasState(import, owner, import.Form == CodeImportForms.Scope ? TrieAt(import.Target) : null, null, DoubtOf(import, owner)));
                    }

                    // A scope import's place is its containers - the target's own at its prefix; a file import's prefix alone names no
                    // type or scope of it, only the names past it.
                    IReadOnlyList<(IReadOnlyList<Declaration> Containers, ImportDoubt Doubt)> reached = [.. states.Select(state => (state.Import.Form == CodeImportForms.Scope ? Held(state.Scope, key.Chain) : state.Found ?? [], state.Doubt))];
                    return new AliasAnswer(states, reached, reads.Kept());
                }
                finally
                {
                    _reads = outer;
                }
            },
            _ => new AliasAnswer([], [], KeptReads.None),
            makings: _makings,
            cycled: (_, made, cycle) => new AliasAnswer([], [], ReadsOfCycle(cycle, made.Reads)));

        /// <summary>
        /// Where <paramref name="state"/> stands one name - <paramref name="name"/> - further: a scope import's, at that name under
        /// its place in the qualified names, none where no container's name runs so; a file import's, at what it makes visible by the
        /// name - by the one name it shows, where its prefix stands for that one, the name a member of what that one is - and past
        /// that at the name's members of what it stood at; <see langword="null"/> where it holds nothing more.
        /// </summary>
        private AliasState? Stepped(AliasState state, string name)
        {
            if (state.Import.Form == CodeImportForms.Scope)
            {
                return state with { Scope = state.Scope?.Next.GetValueOrDefault(name) };
            }

            var found = state.Found is { } held ? Inside(held, name, IsContainer, withSelf: true)
                : state.Import.Binds ? Inside(Stood(state.Import, state.File), name, IsContainer, withSelf: true)
                : state.Import.Lets(name) ? Imported(state.Import, state.File, name, IsContainer)
                : [];

            return found.Count > 0 ? state with { Found = found } : null;
        }

        /// <summary>
        /// The imports <paramref name="file"/> makes whose prefix is <paramref name="chain"/>'s names: each prefix parted at its dots
        /// into the chain it writes, once for the file, the finding under way reading what finding its imports read.
        /// </summary>
        private IReadOnlyList<(ExtractImport Import, CodeGraphFile File)> PrefixedBy(CodeGraphFile file, ChainName chain)
            => Cached(_prefixesFound, file.Path, () =>
            {
                var byChain = new Dictionary<ChainName, List<(ExtractImport Import, CodeGraphFile File)>>(ReferenceEqualityComparer.Instance);

                foreach (var made in ImportsOf(file))
                {
                    if (made.Import.Prefix is { Length: > 0 } prefix)
                    {
                        var written = Names(null, prefix);
                        (byChain.TryGetValue(written, out var imports) ? imports : byChain[written] = []).Add(made);
                    }
                }

                return byChain;
            }).GetValueOrDefault(chain) ?? [];

        /// <summary>Where the qualified name <paramref name="target"/> stands among every type's and scope's (<see cref="LinkTables.QualifiedNames"/>): none where no container's qualified name begins so.</summary>
        private NameTrie? TrieAt(string target)
        {
            var at = _tables.QualifiedNames;

            foreach (var part in target.Split('.'))
            {
                if (!at.Next.TryGetValue(part, out var next))
                {
                    return null;
                }

                at = next;
            }

            return at;
        }

        /// <summary>
        /// The containers whose qualified name is where <paramref name="at"/> stands, the names of <paramref name="written"/>
        /// walked to it: read as the very name a container holds where one does, and else as the name every qualified name the
        /// chain's names end ends with, which one come under that name alters.
        /// </summary>
        private IReadOnlyList<Declaration> Held(NameTrie? at, ChainName written)
        {
            if (at?.Ended is { } qualified && _tables.Containers[qualified] is { Count: > 0 } here)
            {
                Touch(Read.Qualified, here[0].Node.Qualified);
                return here;
            }

            Touch(Read.Trailing, Trailing(written.Name));
            return [];
        }

        /// <summary>
        /// Where <paramref name="written"/>'s names stand from <paramref name="from"/>: from where the chain before its last name
        /// stands, each chain found once, walked down from the first not found yet on a stack of its own; none where no name of
        /// the trie runs so.
        /// </summary>
        private NameTrie? At(NameTrie from, ChainName written)
        {
            var pending = new Stack<ChainName>();

            for (var at = written; at is not null && !_chainsAt.ContainsKey((from, at)); at = at.Before)
            {
                pending.Push(at);
            }

            while (pending.TryPop(out var chain))
            {
                _chainsAt[(from, chain)] = chain.Before is { } prefix
                    ? _chainsAt[(from, prefix)]?.Next.GetValueOrDefault(chain.Name)
                    : from.Next.GetValueOrDefault(chain.Name);
            }

            return _chainsAt[(from, written)];
        }

        /// <summary>The containers each chain of names ends, as <see cref="Ending(Declaration, string)"/> finds those its names written out end, each compared from its last name back: found once.</summary>
        private IReadOnlyList<Declaration> Ending(Declaration from, ChainName written)
        {
            var ending = Cached(_chainEndings, written, () => Distinct(QualifiedEnding(Trailing(written.Name))
                .Where(qualified => written.EndsName(qualified.Whole()))
                .SelectMany(qualified => ContainersOf(qualified))));

            return ending.Any(container => container.FileOnly || container.SeenKey is not null) ? [.. ending.Where(container => Sees(from, container))] : ending;
        }

        /// <summary>
        /// Whether the chain <paramref name="qualifier"/> writes at <paramref name="place"/> begins at a value, where
        /// <paramref name="from"/> stands: its first reference's qualifier is <c>this</c> or a value's, or - of none that names a
        /// type - its first name is a value the scopes hold (<see cref="Head(Declaration, string, bool)"/>), nearer than any type or scope so named.
        /// </summary>
        private bool FromValue(Declaration from, ExtractQualifier qualifier, ReferenceAt place)
        {
            if (qualifier.Link is not { } link)
            {
                return Head(from, qualifier.Name!.Whole().Split('.')[0], named: true).Kind == ChainedKind.Values;
            }

            var first = place.File.Extract!.References[HeadOf(place.File, link)];

            return first.Qualifier?.Kind is CodeQualifierKinds.This or CodeQualifierKinds.Value
                || (first.Qualifier?.Kind is not CodeQualifierKinds.Type && Head(from, ChainNameOf(place.File, link).First.Name, named: true).Kind == ChainedKind.Values);
        }

        /// <summary>
        /// The place among <paramref name="file"/>'s references of the first of the chain the reference at <paramref name="at"/>
        /// ends: the one whose qualifier writes the chain's head, found with its names (<see cref="ChainNameOf"/>).
        /// </summary>
        private int HeadOf(CodeGraphFile file, int at)
        {
            ChainNameOf(file, at);
            return _chainHeadOf[(file, at)];
        }

        /// <summary>
        /// The names the chain the reference at <paramref name="at"/> of <paramref name="file"/> ends writes - its qualifier's,
        /// by a name or a link in turn, then its own - each link's made once from the one it links to, the links not made yet
        /// followed on a stack of their own; and with them the place of the chain's first reference (<see cref="HeadOf"/>).
        /// </summary>
        private ChainName ChainNameOf(CodeGraphFile file, int at)
        {
            var references = file.Extract!.References;
            var pending = new Stack<int>();

            // Every link names a reference made before its own, so the walk ends; one that does not - which Problem refuses -
            // ends the chain there, as FileExtract.Written reads it.
            static int? Linked(ExtractReference reference, int place) => reference.Qualifier is { Link: { } link } && link >= 0 && link < place ? link : null;

            for (var place = at; !_chainOf.ContainsKey((file, place));)
            {
                pending.Push(place);

                if (Linked(references[place], place) is not { } link)
                {
                    break;
                }

                place = link;
            }

            while (pending.TryPop(out var place))
            {
                var reference = references[place];
                var linked = Linked(reference, place);
                var before = linked is { } link ? _chainOf[(file, link)]
                    : reference.Qualifier is { Link: null, Name: { } head } ? Names(null, head.Whole())
                    : null;

                _chainOf[(file, place)] = Names(before, reference.Name);
                _chainHeadOf[(file, place)] = linked is { } through ? _chainHeadOf[(file, through)] : place;
            }

            return _chainOf[(file, at)];
        }

        /// <summary><paramref name="before"/> with each name <paramref name="written"/> parts into at its dots after it, each chain held once.</summary>
        private ChainName Names(ChainName? before, string written)
        {
            var chain = before;

            foreach (var name in written.Split('.'))
            {
                var key = (chain, name);

                if (!_chainNames.TryGetValue(key, out var next))
                {
                    _chainNames[key] = next = new ChainName(chain, name);
                }

                chain = next;
            }

            return chain!;
        }

        /// <summary>
        /// The names a chain written as links writes (<see cref="ExtractQualifier.Link"/>), held as the chain before its last
        /// name and that name: so a chain of n names is n of these, each one more than the one before, and none of them writes
        /// the names before it out - what the linker looks a chain up by, each step from the one before.
        /// </summary>
        private sealed class ChainName
        {
            public ChainName(ChainName? before, string name)
            {
                Before = before;
                Name = name;
                First = before?.First ?? this;
                Count = (before?.Count ?? 0) + 1;
                Length = before is null ? name.Length : before.Length + 1 + name.Length;
            }

            /// <summary>The chain before its last name; none where it is one name.</summary>
            public ChainName? Before { get; }

            /// <summary>Its last name, which holds no dot.</summary>
            public string Name { get; }

            /// <summary>The chain of its first name alone.</summary>
            public ChainName First { get; }

            /// <summary>How many names it writes.</summary>
            public int Count { get; }

            /// <summary>How long its names are written out, joined by dots.</summary>
            public int Length { get; }

            /// <summary>Its names written out, joined by dots: made where a declaration is named so, and never kept.</summary>
            public string Text() => string.Create(Length, this, static (span, chain) =>
            {
                var end = span.Length;

                for (var at = chain; at is not null; at = at.Before)
                {
                    end -= at.Name.Length;
                    at.Name.AsSpan().CopyTo(span[end..]);

                    if (at.Before is not null)
                    {
                        span[--end] = '.';
                    }
                }
            });

            /// <summary>Whether <paramref name="qualified"/> ends with its names at a name's boundary, as a name written out is matched (<see cref="EndsWithName"/>), compared from its last name back.</summary>
            public bool EndsName(string qualified)
            {
                if (qualified.Length <= Length)
                {
                    return false;
                }

                var end = qualified.Length;

                for (var at = this; at is not null; at = at.Before)
                {
                    end -= at.Name.Length;

                    if (!qualified.AsSpan(end, at.Name.Length).SequenceEqual(at.Name))
                    {
                        return false;
                    }

                    if (at.Before is not null && qualified[--end] != '.')
                    {
                        return false;
                    }
                }

                return !IsNamePart(qualified[end - 1]);
            }
        }

        /// <summary>
        /// The types and scopes <paramref name="written"/> stands for in <paramref name="file"/> through an alias: the
        /// target of each scope import it sees - its own, and what every file of its language imports - whose prefix is
        /// that name, or begins it at a dot and the rest of it names what is inside the target. The prefix names the scope
        /// itself, so it is found wherever a type's or a scope's name is written. A file imported by a prefix names no
        /// scope, written alone: its prefix and a name after it are what that import makes visible of that name, its filter
        /// applied - or, where the prefix stands for the one name the import shows (<see cref="ExtractImport.Binds"/>), that name
        /// inside what it makes visible by that one - and each name past that one a type or scope inside the one before. A
        /// prefix alone is the scope a scope import is, and nothing an import of a file is: what a name it shows is found as
        /// every name an import shows is (<see cref="Beyond"/>). Those <paramref name="accepts"/> takes, exact, as doubted as the
        /// imports they are found through leave them (<see cref="Joined"/>).
        /// </summary>
        private Finds Aliased(CodeGraphFile file, string written, Func<Declaration, bool> accepts)
            => Joined(ImportsOf(file)
                .Where(made => made.Import.Prefix is { } prefix && BeginsWith(written, prefix))
                .Select(made => Doubting(made.Import, made.File, [.. AliasedThrough(made.Import, made.File, written[made.Import.Prefix!.Length..]).Where(accepts)])));

        /// <summary>
        /// The types and scopes the names <paramref name="rest"/> - nothing, or a dot and names joined by dots - stand for past the
        /// prefix of <paramref name="import"/>, made by <paramref name="file"/>, as <see cref="Aliased(CodeGraphFile, string, Func{Declaration, bool})"/> reads them: each name stepped
        /// into what the one before came to, a name at a time.
        /// </summary>
        private IReadOnlyList<Declaration> AliasedThrough(ExtractImport import, CodeGraphFile file, string rest)
        {
            if (import.Form == CodeImportForms.Scope)
            {
                return ContainersOf(import.Target + rest);
            }

            var names = rest.Length == 0 ? [] : rest[1..].Split('.');

            if (names.Length == 0 || (!import.Binds && !import.Lets(names[0])))
            {
                return [];
            }

            var at = import.Binds ? Stood(import, file) : Imported(import, file, names[0], IsContainer);

            for (var next = import.Binds ? 0 : 1; next < names.Length && at.Count > 0; next++)
            {
                at = Inside(at, names[next], IsContainer, withSelf: true);
            }

            return at;
        }

        /// <summary>The scopes a reference made in <paramref name="from"/> is looked for in, from the inside out.</summary>
        private IEnumerable<ScopeKey> Chain(Declaration from)
        {
            var seen = new HashSet<ScopeKey>();
            var key = from.ScopeKey;

            while (key is { } scope && seen.Add(scope))
            {
                yield return scope;

                // Read only where the scope before decided nothing: its parent is what is looked in next.
                key = ParentOf(scope, out var parent) ? parent : null;
            }

            // Then the closed scopes at its file's top, which every declaration of the file is written in.
            foreach (var top in TopsOf(from.File).Where(seen.Add))
            {
                yield return top;
            }
        }

        /// <summary>
        /// The closed scopes at the top of <paramref name="file"/>, by key: those no scope holds and that are no type's or
        /// namespace's own, nor a member's body (<see cref="IsBody"/>) - what the file keeps to itself throughout, as a C file's
        /// <c>static</c> names. Read under a key of the file's own (<see cref="Read.Tops"/>): the finding may be of another file's
        /// reference, which asks what a member of this file extends (<see cref="Extended"/>).
        /// </summary>
        private IReadOnlyList<ScopeKey> TopsOf(CodeGraphFile file)
        {
            Touch(Read.Tops, file.Path);

            if (_tops.TryGetValue(file, out var tops))
            {
                return tops;
            }

            if (file.Extract is not { } extract)
            {
                return _tops[file] = [];
            }

            return _tops[file] = [.. TopsIn(extract, TablesOf(file).Closed).Select(scope => ClosedKey(file.Path, scope))];
        }

        /// <summary>The names of the closed scopes at the top of <paramref name="extract"/>, whose closed scopes are <paramref name="closed"/> (<see cref="TopsOf"/>).</summary>
        private static List<QualifiedName> TopsIn(FileExtract extract, HashSet<QualifiedName> closed)
        {
            List<QualifiedName> tops = [.. Work.Each(extract.Scopes).Where(scope => !scope.Open && scope.Parent is null).Select(scope => scope.Name)];

            if (tops.Count > 0)
            {
                var own = Work.Each(extract.Nodes).Where(node => IsContainer(node) || IsBody(node, closed)).Select(node => node.Qualified).ToHashSet();
                tops.RemoveAll(own.Contains);
            }

            return tops;
        }

        /// <summary>What the scope <paramref name="key"/> declares named <paramref name="name"/>, and - where it is a type's, and <paramref name="withBases"/> - what its bases do.</summary>
        private IReadOnlyList<Declaration> InScope(ScopeKey key, string name, Func<Declaration, bool> accepts, bool withBases)
        {
            var found = Distinct(ScopeNamed(key, name).Where(accepts));

            if (found.Count > 0 || !withBases)
            {
                return found;
            }

            var types = ContainersOf(key.Name).Where(container => container.Node.Kind == CodeNodeKinds.Type && KeyOf(container.File, container.Node.Qualified) == key).ToList();

            if (types.Count == 0)
            {
                return [];
            }

            return InTypes(types, name, accepts, withSelf: false);
        }

        /// <summary>
        /// What <paramref name="types"/> declare named <paramref name="name"/>: what each of them does, as
        /// <see cref="InType"/> finds it.
        /// </summary>
        private IReadOnlyList<Declaration> InTypes(IReadOnlyList<Declaration> types, string name, Func<Declaration, bool> accepts, bool withSelf, bool climbs = true)
            => Distinct(types.DistinctBy(type => type.Id).SelectMany(type => InType(type.Id, name, accepts, withSelf, climbs)));

        /// <summary>
        /// What the type <paramref name="id"/> declares named <paramref name="name"/> - itself where <paramref name="withSelf"/>,
        /// then its bases a level at a time, each level a rank at a time as <see cref="LevelUp"/> ranks it: the first rank
        /// that holds one decides, all it holds answering. The first level looked in is the last where not <paramref name="climbs"/>.
        /// In a language bound by its declarations (<see cref="FileExtract.ByDeclaration"/>) an interface says only that there is one,
        /// and runs none, as a mixin's member with no body does: what a class or a mixin gives a body answers before it, however far up, and it where none does.
        /// </summary>
        private IReadOnlyList<Declaration> InType(QualifiedName id, string name, Func<Declaration, bool> accepts, bool withSelf, bool climbs)
        {
            var seen = new HashSet<QualifiedName>();

            List<BaseRank> level = [new BaseRank([id], Mixin: false)];
            level = withSelf ? level : LevelUp(level);
            IReadOnlyList<Declaration> said = [];

            while (level.Count > 0)
            {
                foreach (var rank in level)
                {
                    var types = rank.Ids.Where(seen.Add).SelectMany(PartsOf).ToLookup(type => type is { File.Extract.ByDeclaration: true, Node.SubKind: "interface" });
                    var found = Declared(types[false]);

                    // A mixin's with no body is one its class has to have, by itself or a base: it hides none that does.
                    var none = rank.Mixin && found.Count > 0 && found.All(member => member is { File.Extract.ByDeclaration: true, Node.Prototype: true });

                    if (found.Count > 0 && !none)
                    {
                        return found;
                    }

                    said = said.Count > 0 ? said : none ? found : Declared(types[true]);
                }

                level = climbs ? [.. LevelUp(level).Select(rank => rank with { Ids = [.. rank.Ids.Where(next => !seen.Contains(next))] }).Where(rank => rank.Ids.Length > 0)] : [];
            }

            return said;

            IReadOnlyList<Declaration> Declared(IEnumerable<Declaration> types)
                => Distinct(types.SelectMany(type => ScopeNamed(KeyOf(type.File, type.Node.Qualified), name).Concat(ScopeFolded(type.File, KeyOf(type.File, type.Node.Qualified), name)))
                    .Where(accepts));
        }

        /// <summary>
        /// What the reference at <paramref name="place"/>, made through the base in the code of <paramref name="from"/>, names
        /// <paramref name="name"/> in the bases of <paramref name="derived"/>, a level at a time (<see cref="InType"/>). A call by
        /// the name of a type one level up is of that type's constructor where a constructor makes it - one its reader says no word
        /// writes (<see cref="ExtractReference.Implied"/>), one of a base its own file does not name
        /// (<see cref="ExtractReference.BaseConstructor"/>), a primary one's, whose code is its type's, one a constructor's own code
        /// writes - and no type inherits a constructor, so it is looked for at that one level: its written constructors and its
        /// head (<see cref="WithHeads"/>). Any other call by that name is of a method a type further up declares, never a
        /// constructor, and is looked for up every level; so is one a constructor's code writes that finds no constructor, which
        /// its reference does not tell from a call of such a method, where some member that is no constructor has the name.
        /// </summary>
        private Finds OfBase(Declaration from, IReadOnlyList<Declaration> derived, string name, Func<Declaration, bool> accepts, ReferenceAt place)
        {
            if (place.File.Extract?.References[place.At] is not { Kind: CodeEdgeKinds.Calls } call)
            {
                return Up(accepts, climbs: true);
            }

            var direct = LevelUp(derived.Select(type => new BaseRank([type.Id], Mixin: false))).SelectMany(rank => rank.Ids).SelectMany(PartsOf).ToList();

            if (!call.Implied && !direct.Exists(type => type.Node.Kind == CodeNodeKinds.Type && NamesType(type, name)))
            {
                return Up(accepts, climbs: true);
            }

            var chains = call.Implied || call.Name == ExtractReference.BaseConstructor || from.Node.Kind == CodeNodeKinds.Type;

            if (chains || Constructs(from))
            {
                var made = WithHeads(Up(target => Constructs(target) && accepts(target), climbs: false), direct, name, place);

                if (chains || made.Found.Count > 0 || !RepositoryNamed(from.File, name).Any(target => target.Node.Kind == CodeNodeKinds.Member && !Constructs(target)))
                {
                    // One none of its files declares may be in a part of the direct base a generator writes, and of no type further up.
                    return made.Found.Count > 0 ? made : made with { Generated = direct.DistinctBy(type => type.Id).Any(type => type.Node.Kind == CodeNodeKinds.Type && PartWritten(PartsOf(type.Id))) };
                }
            }

            return Up(target => !Constructs(target) && accepts(target), climbs: true);

            Finds Up(Func<Declaration, bool> taken, bool climbs)
                => Several(derived, Typed(from, from, new Finds(derived, CodeConfidences.Exact), null, name, taken, withSelf: false, climbs: climbs));

            static bool Constructs(Declaration declaration) => declaration.Node.SubKind == CodeSubKinds.Constructor;
        }

        /// <summary>Whether <paramref name="name"/> is the type <paramref name="type"/>'s, whatever parameters of its own its name counts.</summary>
        private static bool NamesType(Declaration type, string name)
            => type.Node.Name.StartsWith(name, StringComparison.Ordinal) && (type.Node.Name.Length == name.Length || type.Node.Name[name.Length] == '`');

        /// <summary>
        /// <paramref name="found"/>, what the reference at <paramref name="place"/> names <paramref name="name"/> in one of
        /// <paramref name="types"/>, with each of them so named whose own head declares a constructor that takes the call's
        /// arguments (<see cref="ExtractNode.MinArity"/>): a constructor's call of another reaches a primary one by the type,
        /// which holds no node of it.
        /// </summary>
        private static Finds WithHeads(Finds found, IEnumerable<Declaration> types, string name, ReferenceAt place)
        {
            if (place.File.Extract?.References[place.At] is not { Kind: CodeEdgeKinds.Calls } call)
            {
                return found;
            }

            var heads = types.Where(type => type.Node is { Kind: CodeNodeKinds.Type, MinArity: not null } && type.Node.TakesArity(call.Arity)
                && NamesType(type, name)).ToList();

            return heads.Count == 0 ? found
                : found.Found.Count == 0 ? new Finds(Distinct(heads), CodeConfidences.Exact)
                : found with { Found = Distinct([.. found.Found, .. heads]) };
        }

        /// <summary>One rank of the bases a level holds: the ids in it, and whether they are a mixin's, applied over what the rest of the level's type holds.</summary>
        private readonly record struct BaseRank(QualifiedName[] Ids, bool Mixin);

        /// <summary>One reference of a file, by its place among the file's references.</summary>
        private readonly record struct ReferenceAt(CodeGraphFile File, int At);

        /// <summary>
        /// A chain a link ends, read from where one declaration stands: the declaration and the reference whose name ends
        /// the chain. Two keys are one where they are of the very declaration, file and place.
        /// </summary>
        private readonly record struct ChainKey(Declaration From, ReferenceAt Place)
        {
            public static IEqualityComparer<ChainKey> Comparer { get; } = new ByIdentity();

            private sealed class ByIdentity : IEqualityComparer<ChainKey>
            {
                public bool Equals(ChainKey x, ChainKey y)
                    => ReferenceEquals(x.From, y.From) && ReferenceEquals(x.Place.File, y.Place.File) && x.Place.At == y.Place.At;

                public int GetHashCode(ChainKey key)
                    => HashCode.Combine(RuntimeHelpers.GetHashCode(key.From), RuntimeHelpers.GetHashCode(key.Place.File), key.Place.At);
            }
        }

        /// <summary>What a chain a link ends comes to, with everything reading it read.</summary>
        private sealed record ChainAnswer(Chained State, KeptReads Reads)
        {
            /// <summary>
            /// Nothing known: a chain no value is, which read nothing - what a link is while it is being stepped, and what one of a
            /// cycle is read as while its cycle is made; kept for a link of a cycle with all the cycle read instead
            /// (<see cref="NothingKnown"/>).
            /// </summary>
            public static ChainAnswer None { get; } = new(Chained.None, KeptReads.None);
        }

        /// <summary>
        /// What a chain of names stands for past the prefixes of its file's imports (<see cref="AliasedBy"/>): where it stands past
        /// each import whose prefix it is or begins with, the types and scopes it names past each with the doubt that import leaves on
        /// them, and what answering it read.
        /// </summary>
        private sealed record AliasAnswer(IReadOnlyList<AliasState> States, IReadOnlyList<(IReadOnlyList<Declaration> Containers, ImportDoubt Doubt)> Reached, KeptReads Reads);

        /// <summary>
        /// Where a chain of names stands past the prefix of <paramref name="Import"/>, made by <paramref name="File"/>: a scope import's at
        /// a place in the qualified names (<paramref name="Scope"/>), none where no container's name runs so; a file import's at the types
        /// and scopes the names past its prefix came to (<paramref name="Found"/>), none at the prefix itself; and the doubt the import
        /// leaves on what it reaches (<paramref name="Doubt"/>, <see cref="DoubtOf"/>), found once where it is begun.
        /// </summary>
        private sealed record AliasState(ExtractImport Import, CodeGraphFile File, NameTrie? Scope, IReadOnlyList<Declaration>? Found, ImportDoubt Doubt);

        /// <summary>
        /// One link of a chain as a declaration reads it: the declaration, what the chain before the link came to - none for
        /// the first link - the names the first link's qualifier writes and its kind, which says whether they name a type or
        /// are read on this, the link's own name, and whether it is a call, whose link is what it returns. Two are one where
        /// they are of the very declaration and the very answer before, and of the same names and kind, alike a call or not.
        /// </summary>
        private readonly record struct ChainLink(Declaration From, ChainAnswer? Prefix, string? Head, string? HeadKind, string Name, bool Call)
        {
            public static IEqualityComparer<ChainLink> Comparer { get; } = new ByIdentity();

            private sealed class ByIdentity : IEqualityComparer<ChainLink>
            {
                public bool Equals(ChainLink x, ChainLink y)
                    => ReferenceEquals(x.From, y.From) && ReferenceEquals(x.Prefix, y.Prefix) && string.Equals(x.HeadKind, y.HeadKind, StringComparison.Ordinal)
                    && string.Equals(x.Head, y.Head, StringComparison.Ordinal) && string.Equals(x.Name, y.Name, StringComparison.Ordinal) && x.Call == y.Call;

                public int GetHashCode(ChainLink link)
                    => HashCode.Combine(
                        RuntimeHelpers.GetHashCode(link.From),
                        link.Prefix is null ? 0 : RuntimeHelpers.GetHashCode(link.Prefix),
                        link.Head is null ? 0 : StringComparer.Ordinal.GetHashCode(link.Head),
                        link.HeadKind is null ? 0 : StringComparer.Ordinal.GetHashCode(link.HeadKind),
                        StringComparer.Ordinal.GetHashCode(link.Name),
                        link.Call);
            }
        }

        /// <summary>What the finding under way has read so far: keys directly, and reads it read through whole.</summary>
        private sealed class Reading
        {
            /// <summary>The keys read directly.</summary>
            public HashSet<int> Keys { get; } = [];

            /// <summary>The reads read through whole, each once.</summary>
            public HashSet<KeptReads> Through { get; } = new(ReferenceEqualityComparer.Instance);

            /// <summary>What was read, kept.</summary>
            public KeptReads Kept() => new([.. Keys], [.. Through]);
        }

        /// <summary>What a chain of names has come to so far (<see cref="ValuesOf"/>).</summary>
        private enum ChainedKind
        {
            /// <summary>
            /// No value the repository declares says what it is: its first name is none, nor a type's value; or it is read on
            /// <c>this</c> and steps a name what it has come to declares no value of (<see cref="Linking.OfThis"/>).
            /// </summary>
            None,

            /// <summary>Its one name is no value the scopes hold; a type of that name may hold the next.</summary>
            Head,

            /// <summary>
            /// Its first link is qualified by a type - a variable's declared type - whose value the next name is a member of: the types
            /// of that name; or by this, whose value the next name is: what this is (<see cref="Linking.Selves"/>).
            /// </summary>
            Types,

            /// <summary>The values its last name is, each of a type it says.</summary>
            Values,

            /// <summary>Values one of which says no type: what the rest of the chain is, nothing says.</summary>
            Untyped,

            /// <summary>A link's type holds no value of the next name, so the chain holds nothing the repository declares.</summary>
            Empty,

            /// <summary>
            /// A value of a type none of the repository's files declares, as code that binds a value's members as C# does
            /// (<see cref="FileExtract.InstancesByValueAt"/>) shows it (<see cref="Linking.Unheld"/>): what a member of such a type
            /// gives, or a call of one returns, where nothing it is written with can make it the repository's - so it reaches
            /// nothing the repository declares but a member declared to extend such a type (<see cref="Linking.Outside"/>).
            /// </summary>
            Outside,
        }

        /// <summary>
        /// What doubt an import a name was found through leaves on what it is found to be (<see cref="DoubtOf"/>), the more doubtful
        /// later: none, where the linker takes the import as one place; several places - an ending several files of the tree end with, a
        /// path under several roots of the layout, a name a package's conditions give several files - each a candidate as its imports edges are, so a reference left candidates there is
        /// left them by the import (<see cref="CodeGraphLimit.CandidateImports"/>); one of two places a name may stand at, what it found
        /// there a candidate of each whatever else it is (<see cref="Doubted"/>).
        /// </summary>
        private enum ImportDoubt
        {
            /// <summary>Found through no import the linker takes as more than one place.</summary>
            None,

            /// <summary>Found through an import the linker takes as several places: a reference left candidates there is left them by the import.</summary>
            Places,

            /// <summary>Found through one of two places a name may stand at: a candidate of each, however many it found.</summary>
            Pair,
        }

        /// <summary>
        /// What a written name, a qualifier or a chain was found to be from where a reference stands (<paramref name="Found"/>), how
        /// sure the way it was found makes it (<paramref name="Confidence"/>), and the doubt the imports it was found through leave on it
        /// (<paramref name="Doubt"/>) - carried from the place that finds it to the finding, which tells by it alone why a reference it
        /// leaves candidates is left them (<see cref="SignOf"/>), never by the files what it found lies in.
        /// </summary>
        private readonly record struct Finds(IReadOnlyList<Declaration> Found, string Confidence, ImportDoubt Doubt = ImportDoubt.None)
        {
            /// <summary>
            /// Whether every one found is meant, however many there are, so each is as sure as the way it was found makes it
            /// (<see cref="Confidence"/>): a fixture a test shares by a name alone, which each file of its language provides. Where
            /// false, several found are candidates for one another, whichever was meant.
            /// </summary>
            public bool Every { get; init; }

            /// <summary>
            /// Whether what is looked for may be what a source generator writes, which no file holds: a member none of the parts of a
            /// type declared in parts declares, or one of a value of a type a generator no table names may write - the reference's
            /// sign (<see cref="CodeGraphLimit.Generator"/>), a doubt where it is made. What a chain reaches past such a member is
            /// signed by it, in the same declaration.
            /// </summary>
            public bool Generated { get; init; }

            /// <summary>
            /// Whether it was found by its name alone where nothing the code says binds it - a member of a value whose type the reader
            /// cannot tell, a name no scope or import of the code declares: each found is a doubt at the site
            /// (<see cref="CodeConfidences.Doubted"/>), however many, and no link.
            /// </summary>
            public bool Unbound { get; init; }

            /// <summary>Whether nothing was looked for, since no declaration says the type of the value it is a member of (<see cref="CodeGraphLimit.Untyped"/>).</summary>
            public bool Untyped { get; init; }

            /// <summary>Nothing found: what is known of a finding while it is being made, and of one of a cycle kept (<see cref="Cached"/>).</summary>
            public static Finds None { get; } = new([], CodeConfidences.Exact);
        }

        /// <summary>
        /// What a chain of names has come to so far: of which kind, the values found, the first name where no value is it, and the doubt
        /// the imports its types were found through leave on what it reaches (<see cref="Doubted"/>).
        /// </summary>
        private sealed record Chained(ChainedKind Kind, IReadOnlyList<Declaration> Found, string? Head, ImportDoubt Doubt = ImportDoubt.None)
        {
            public static Chained None { get; } = new(ChainedKind.None, [], null);

            /// <summary>A chain that holds nothing the repository declares (<see cref="ChainedKind.Empty"/>).</summary>
            public static Chained Empty { get; } = new(ChainedKind.Empty, [], null);

            /// <summary>A value of a type none of the repository's files declares (<see cref="ChainedKind.Outside"/>).</summary>
            public static Chained Outside { get; } = new(ChainedKind.Outside, [], null);

            /// <summary>
            /// A value of what a source generator writes, which no file holds (<see cref="Generated"/>): a member none of the parts of a
            /// type declared in parts declares, what a call of one returns, or a value of a type a generator no table names may write.
            /// </summary>
            public static Chained OfGenerator { get; } = new(ChainedKind.Outside, [], null) { Generated = true };

            /// <summary>
            /// Whether the chain's value is what a source generator writes (<see cref="OfGenerator"/>): reaching what a value of a type
            /// none of the repository's files declares does - never a name looked for alone - and a doubt where it is named
            /// (<see cref="CodeGraphLimit.Generator"/>).
            /// </summary>
            public bool Generated { get; init; }

            /// <summary>
            /// Of a first name no value is (<see cref="ChainedKind.Head"/>), whether the code writes it where a type's may be
            /// (<see cref="CodeQualifierKinds.Named"/>), never as a value's alone: one a value's qualifier writes may be one the
            /// language gives the code, which no declaration is.
            /// </summary>
            public bool Named { get; init; }

            /// <summary>The values the chain comes to, as <see cref="Linking.ValuesOf"/> answers them.</summary>
            public IReadOnlyList<Declaration>? Values => Kind switch
            {
                ChainedKind.Values or ChainedKind.Untyped => Found,
                ChainedKind.Empty => [],
                _ => null,
            };
        }

        /// <summary>
        /// The ranks of the bases one level up from <paramref name="level"/>'s types, nearest first: the mixins each type
        /// names, a rank each, last first, the types taken in the order the level ranks them; then one rank of everything
        /// they inherit and implement, whatever order they are named in and by whichever type - as a member two of those
        /// declare is either's - with nothing a mixin itself inherits, though what it implements: a mixin is applied over
        /// the base of the type that names it, which is on the way already, and what it is declared on only says what that
        /// base must be.
        /// </summary>
        private List<BaseRank> LevelUp(IEnumerable<BaseRank> level)
        {
            var ranks = new List<BaseRank>();
            var inherited = new List<QualifiedName>();

            foreach (var rank in level)
            {
                foreach (var id in rank.Ids)
                {
                    if (BaseRanksOf(id) is not { Count: > 0 } bases)
                    {
                        continue;
                    }

                    ranks.AddRange(bases.Take(bases.Count - 2).SelectMany(mixin => WithMixins(new BaseRank([.. mixin.Select(QualifiedName.Of)], Mixin: true))));
                    inherited.AddRange(bases[^2].Select(QualifiedName.Of));

                    if (!rank.Mixin)
                    {
                        inherited.AddRange(bases[^1].Select(QualifiedName.Of));
                    }
                }
            }

            if (inherited.Count > 0)
            {
                ranks.Add(new BaseRank([.. inherited.Distinct()], Mixin: false));
            }

            return ranks;
        }

        /// <summary>
        /// The mixins <paramref name="mixin"/>, then, in a language bound by its declarations, those each of them mixes in, and so on: their
        /// members are its own there, and stand before what the type that takes it inherits.
        /// </summary>
        private IEnumerable<BaseRank> WithMixins(BaseRank mixin)
        {
            var seen = new HashSet<QualifiedName>(mixin.Ids);
            var pending = new Queue<BaseRank>([mixin]);

            while (pending.TryDequeue(out var rank))
            {
                Work.Step();
                yield return rank;

                foreach (var next in rank.Ids.Where(IsByDeclaration).Select(BaseRanksOf).Where(bases => bases.Count > 2).SelectMany(bases => bases.Take(bases.Count - 2)))
                {
                    if (next.Select(QualifiedName.Of).Where(seen.Add).ToArray() is { Length: > 0 } ids)
                    {
                        pending.Enqueue(new BaseRank(ids, Mixin: true));
                    }
                }
            }
        }

        /// <summary>Whether a file bound by its declarations (<see cref="FileExtract.ByDeclaration"/>) declares the type <paramref name="id"/>.</summary>
        private bool IsByDeclaration(QualifiedName id) => PartsOf(id).Any(part => FileOf(part).Extract?.ByDeclaration == true);

        /// <summary>The bases of the type <paramref name="id"/>, by id, nearest first (<see cref="BaseRanksOf"/>).</summary>
        private IEnumerable<QualifiedName> BasesOf(QualifiedName id) => BaseRanksOf(id).SelectMany(rank => rank.Select(QualifiedName.Of));

        /// <summary>
        /// The bases of the type <paramref name="id"/>, by id, in ranks nearest first: each mixin it names a rank of its own,
        /// the last of them first - each applied over what comes before it, as Dart's are - with the candidates it was found
        /// among; then what it implements, then what it inherits, in the order it names them - two ranks one to a lookup
        /// (<see cref="LevelUp"/>), as a member two of those declare is either's, and apart so that a mixin's own inherited
        /// bases are told from what it implements. Each of the two is empty where the type names none; a type that names no
        /// base has no ranks.
        /// </summary>
        private IReadOnlyList<string[]> BaseRanksOf(QualifiedName id)
        {
            Touch(Read.Bases, id);
            return _bases.TryGetValue(id, out var bases) ? bases : [];
        }

        /// <summary>
        /// What <paramref name="import"/>, made by <paramref name="file"/>, makes visible named <paramref name="name"/> - with
        /// the nodes standing for a suffix written onto others' that stand for it where <paramref name="suffixed"/> - the files
        /// <paramref name="walked"/> holds, which a walk before reached, not walked again. An import that takes what the file it
        /// names publishes (<see cref="ExtractImport.Published"/>) makes visible what the file makes visible by a name it publishes
        /// (<see cref="Publishes"/>) alone - the name asked, which is the one the file binds and publishes, whatever the declaration
        /// it reaches is named.
        /// </summary>
        private IReadOnlyList<Declaration> Imported(ExtractImport import, CodeGraphFile file, string name, Func<Declaration, bool> accepts, HashSet<string>? walked = null, bool suffixed = false)
        {
            if (import.Form == CodeImportForms.Scope)
            {
                return InScope(OpenKey(import.Target), name, accepts, withBases: true);
            }

            var found = new List<Declaration>();

            foreach (var path in FilesOf(import, file))
            {
                if (!import.Published || Publishes(path, name))
                {
                    found.AddRange(Visible(path, name, walked, suffixed));
                }
            }

            return Distinct(found.Where(accepts));
        }

        /// <summary>
        /// Whether the file at <paramref name="path"/> publishes <paramref name="name"/> to an import that takes its published names
        /// (<see cref="ExtractImport.Published"/>): its own list holds it (<see cref="FileExtract.Published"/>), or - where what it
        /// publishes holds what its own such imports take (<see cref="FileExtract.PublishesTaken"/>) - a file one of them names
        /// publishes it, as that file says in turn. Each file walked once on a stack of its own, so imports that come round end;
        /// found once for a file and a name, every later finding reading the first one's answer and what it read. What a file
        /// publishes is read under the file's own key, as what an import of it by its path makes visible is.
        /// </summary>
        private bool Publishes(string path, string name)
            => Cached(_publishes, (path, name), () =>
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var pending = new Stack<string>([path]);

                while (pending.TryPop(out var next))
                {
                    Work.Step();
                    if (!seen.Add(next))
                    {
                        continue;
                    }

                    Touch(Read.Opens, next);

                    if (_byPath.GetValueOrDefault(next) is not { Extract: { } extract } held)
                    {
                        continue;
                    }

                    if (PublishedOf(held).Contains(name))
                    {
                        return true;
                    }

                    if (extract.PublishesTaken)
                    {
                        Touch(Read.Imports, next);

                        foreach (var target in Taken(held).Where(taken => taken.Published).SelectMany(taken => FilesOf(taken, held)))
                        {
                            pending.Push(target);
                        }
                    }
                }

                return false;
            });

        /// <summary>The names <paramref name="file"/>'s own list publishes (<see cref="FileExtract.Published"/>), as a set made once a file.</summary>
        private HashSet<string> PublishedOf(CodeGraphFile file)
            => _publishedSets.TryGetValue(file, out var set) ? set : _publishedSets[file] = new HashSet<string>(file.Extract?.Published ?? [], StringComparer.Ordinal);

        /// <summary>
        /// What a file imported by path makes visible named <paramref name="name"/>: its own top-level declarations, those of
        /// the open scopes it declares, those it declares exported by that name (<see cref="ExtractNode.Exports"/>) - a node
        /// standing for a suffix written onto others' exported by one it stands for among them - and what each file it
        /// exports makes visible, that export's filter applied. Where <paramref name="suffixed"/>, the top-level nodes standing
        /// for a suffix written onto others' whose names it is one of besides (<see cref="Suffixed"/>). A walk that shares
        /// <paramref name="walked"/> with walks before it - a style sheet's imports walked as one - visits none of the files
        /// they reached and adds those it reaches; any other is found once a file, a name and <paramref name="suffixed"/>,
        /// every later finding of it reading the first one's answer and what it read (<see cref="VisibleFrom"/>).
        /// </summary>
        private IReadOnlyList<Declaration> Visible(string start, string name, HashSet<string>? walked, bool suffixed)
            => walked is null
                ? Cached(_visible, (start, name, suffixed), () => VisibleFrom(start, name, new HashSet<string>(StringComparer.Ordinal), suffixed))
                : VisibleFrom(start, name, walked, suffixed);

        /// <summary>
        /// What <see cref="Visible"/> finds from the file at <paramref name="start"/>, the files <paramref name="seen"/> holds
        /// not visited and each it visits added to it: each file visited once, so exports that come round again end, followed
        /// on a stack of its own rather than the call's. Each file reached is asked for the name it is reached by: the one asked
        /// of <paramref name="start"/>, or the one a renamed re-export shows a file's name by (<see cref="Reached"/>) - where a
        /// re-export by a prefix stands for the file itself, the containers of the open scopes it declares, its module.
        /// </summary>
        private List<Declaration> VisibleFrom(string start, string name, HashSet<string> seen, bool suffixed)
        {
            var visible = new List<Declaration>();
            var pending = new Stack<(string Path, string? Name)>([(start, name)]);

            while (pending.TryPop(out var next))
            {
                Work.Step();
                if (!seen.Add(next.Path))
                {
                    continue;
                }

                if (next.Name is null)
                {
                    visible.AddRange(ModuleOf(next.Path));
                    continue;
                }

                visible.AddRange(TopNamed(next.Path, next.Name).Concat(OpensOf(next.Path).SelectMany(scope => ScopeNamed(OpenKey(scope), next.Name))).Concat(ExportedNamed(next.Path, next.Name)));
                var file = _byPath.GetValueOrDefault(next.Path);

                if (file is not null)
                {
                    visible.AddRange(Suffixed(file, next.Name, exported: true));

                    if (suffixed)
                    {
                        visible.AddRange(Suffixed(file, next.Name, exported: false));
                    }
                }

                Touch(Read.Imports, next.Path);

                if (file?.Extract is not null)
                {
                    // Each file whose names this one makes its importers's, the file before what it reaches in turn.
                    foreach (var reached in Reached(file, next.Name).Reverse())
                    {
                        pending.Push(reached);
                    }
                }
            }

            return visible;
        }

        /// <summary>
        /// Each file whose names <paramref name="file"/> makes its importers's, asked for the name <paramref name="name"/>: those of
        /// its exports, and - where what an import binds is the importing file's importers's too (<see cref="ExtractImport.Reexports"/>) -
        /// those of the imports that bind that name: a renamed one reached by the name it binds it under there, since that is the name
        /// the file it names declares; one by a prefix that shows nothing reached by its prefix as the file itself, a
        /// <see langword="null"/> name (<see cref="VisibleFrom"/>); and one that takes the names a file publishes where that file
        /// publishes the name (<see cref="Publishes"/>). In the order the file writes them; none for a name none of them lets.
        /// </summary>
        private IEnumerable<(string Path, string? Name)> Reached(CodeGraphFile file, string name)
        {
            foreach (var import in Taken(file))
            {
                if (!(import.Export || import.Reexports))
                {
                    continue;
                }

                // One with no name of its own lets the name asked or nothing; a renamed one is reached by the name the file gives
                // it, and shows the name the file it names declares it by - or, showing none, is the file it names.
                var (lets, shown) = import.Prefix is null ? (import.Lets(name), name)
                    : import.Prefix != name ? (false, null)
                    : import.Show is [var one] ? (true, one)
                    : import.Show is null && import.Hide is null && !import.Export ? (true, (string?)null)
                    : (false, null);

                if (!lets)
                {
                    continue;
                }

                foreach (var target in FilesOf(import, file))
                {
                    if (!import.Published || Publishes(target, name))
                    {
                        yield return (target, shown);
                    }
                }
            }
        }

        /// <summary>The files of the tree <paramref name="import"/> names, by its form: found once for each import of each file.</summary>
        private IReadOnlyList<string> FilesOf(ExtractImport import, CodeGraphFile file)
            => Cached(_imported.TryGetValue(file, out var ofFile) ? ofFile : _imported[file] = Store<ExtractImport, IReadOnlyList<string>>([], ReferenceEqualityComparer.Instance), import, () => FindFiles(import, file));

        /// <summary>
        /// The files <paramref name="import"/> names, or, where it is of what the file it names says its directory is loaded as
        /// (<see cref="ExtractImport.Through"/>), that file (<see cref="LoadedAs"/>) - but of a name of its package's own, whose lookup
        /// is the tool's that takes it (<see cref="OwnNamed"/>).
        /// </summary>
        private IReadOnlyList<string> FindFiles(ExtractImport import, CodeGraphFile file)
            => import.Through is { } lookup && import.Form != CodeImportForms.Own ? [.. FilesNamed(import, file).SelectMany(manifest => LoadedAs(manifest, lookup, import.TypeScript))] : FilesNamed(import, file);

        /// <summary>
        /// The files the directory of the one at <paramref name="manifest"/> is loaded as by <paramref name="lookup"/>, of those that
        /// one gives it (<see cref="FileExtract.DirectoryFiles"/>), each read whether the tree holds it or not, so one come where it
        /// was missing is found by a link made again; none where it gives none. To code (<see cref="CodeDirectoryLookups.Code"/>),
        /// each field of the package's entry that names a file of the tree, tried as the importing file's language tries a path,
        /// TypeScript's where <paramref name="typescript"/> - which of them a run reads no file says, so each is one it may be; to any
        /// other lookup, the first file of the tree. What the manifest gives is what the finding read of it.
        /// </summary>
        private IReadOnlyList<string> LoadedAs(string manifest, string lookup, bool typescript)
        {
            Touch(Read.Opens, manifest);

            var given = DirectoryTried(manifest, _byPath[manifest].Extract?.DirectoryFiles?.FirstOrDefault(given => given.Lookup == lookup)?.Files ?? [], lookup, typescript);

            return lookup == CodeDirectoryLookups.Code
                ? [.. given.Select(tried => tried.FirstOrDefault(IsFile)).OfType<string>().Distinct(StringComparer.Ordinal)]
                : given.SelectMany(tried => tried).FirstOrDefault(IsFile) is { } file ? [file] : [];
        }

        /// <summary>The files the target of <paramref name="import"/> names, by its form.</summary>
        private IReadOnlyList<string> FilesNamed(ExtractImport import, CodeGraphFile file)
        {
            switch (import.Form)
            {
                case CodeImportForms.Relative when import.Under is { } under:
                    return Under(file.Path, under, import.Target);

                case CodeImportForms.Relative when import.RootFrom is { } config:
                    return RootedBy(file.Path, config, import.Target);

                case CodeImportForms.Relative when import.From is { } from:
                    return Nearest(file.Path, from, import.Target) is { } nearest ? [nearest] : [];

                case CodeImportForms.Relative when import.EveryLevel:
                    return Levels(CodeGraphIds.DirectoryOf(file.Path), import.Target);

                case CodeImportForms.Relative:
                    // A place of a layout (<see cref="ExtractImport.Layout"/>) in a directory that is a unit of it around the file is
                    // passed over: the name is looked for from the first directory above the units the file is in.
                    if (import.Layout && IsUnit(ReadFrom(file.Path, import.Target)))
                    {
                        return [];
                    }

                    var relative = CodeGraphIds.Beside(file.Path, import.Target);

                    if (relative is null)
                    {
                        return [];
                    }

                    return IsFile(relative) ? [relative] : [];

                case CodeImportForms.RelativeAddress:
                    return FromOwn(file.Path, import.Target);

                case CodeImportForms.Address:
                    // The first root that matches and names a file of the tree: a prefix every address it begins, a whole address
                    // its own alone - several roots may share one, as two files give one address.
                    return Addressed(file.Path, import.Target, import.TypeScript);

                case CodeImportForms.Mapped:
                    return Mapped(file.Path, import.Target, import.TypeScript);

                case CodeImportForms.Own:
                    return OwnNamed(file.Path, import.Target, import.TypeScript, import.Through);

                case CodeImportForms.Machine:
                    // The tree's file at the machine's path, where the tree's root begins it (CodeGraphTreeRoot.PathOf).
                    Touch(Read.TreeRoot, string.Empty);

                    return _root.PathOf(import.Target) is { } machine && IsFile(machine) ? [machine] : [];

                case CodeImportForms.Rooted:
                    // Every root of the layout that holds the path, in the roots' order: one is the place, several each a candidate.
                    var rooted = CodeGraphIds.Normalize(import.Target);

                    return rooted is null ? [] : [.. LayoutRoots().Select(root => root.Length == 0 ? rooted : $"{root}/{rooted}").Where(IsFile)];

                default:
                    var ending = CodeGraphIds.Normalize(import.Target);

                    if (ending is null)
                    {
                        return [];
                    }

                    return [.. PathsNamed(CodeGraphIds.FileName(ending)).Where(path => path == ending || path.EndsWith("/" + ending, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
            }
        }

        /// <summary>
        /// The files <paramref name="target"/> names from the roots of the test runner's configuration <paramref name="config"/>
        /// names beside the file at <paramref name="path"/>, which that one merges in (<see cref="ExtractImport.RootFrom"/>): from
        /// each root it gives (<see cref="FileExtract.LoadRoots"/>) - one written alone from the directory of the run's
        /// configuration, the file at <paramref name="path"/>, as the runner names it, and one joined to that configuration's own
        /// directory from that one's (<see cref="ExtractRoot.Beside"/>) - each a file of the tree; none where it gives none or
        /// does not tell them, or is no file of the tree, so an import standing in for this one is taken, from the file's own
        /// directory. Whether that configuration is a file of the tree, and the roots it gives, are what
        /// the finding read of it.
        /// </summary>
        private IReadOnlyList<string> RootedBy(string path, string config, string target)
        {
            if (CodeGraphIds.Beside(path, config) is not { } merged || !IsFile(merged))
            {
                return [];
            }

            Touch(Read.Opens, merged);
            IEnumerable<string?> named = (_byPath[merged].Extract?.LoadRoots ?? []).Select(root => CodeGraphIds.Beside(root.Beside ? merged : path, CodeGraphIds.In(root.Directory, target)));
            return [.. named.OfType<string>().Where(IsFile).Distinct(StringComparer.Ordinal)];
        }

        /// <summary>
        /// The file named <paramref name="target"/> under the folder <paramref name="under"/> of the file at <paramref name="path"/>
        /// (<see cref="ExtractImport.Under"/>): a Compose service's Dockerfile under its build's context. The folder's place in
        /// the tree (<see cref="TreeFolder"/>) is found once for each folder a file names - its path beside the file's, then one
        /// step down the tree per name of it - and the file by its name there, so each file under one folder costs its own name.
        /// </summary>
        /// <param name="path">The importing file's path, from the tree's root.</param>
        /// <param name="under">The folder, relative to the importing file's own, cleaned.</param>
        /// <param name="target">The file's name, relative to the folder, cleaned.</param>
        private List<string> Under(string path, string under, string target)
        {
            Touch(Read.FileName, target);

            if (!_foldersUnder.TryGetValue((path, under), out var folder))
            {
                folder = _foldersUnder[(path, under)] = Folder(CodeGraphIds.Beside(path, under));
            }

            if (folder is { Files: { } files } && files.TryGetValue(target, out var file) && IsFile(file))
            {
                return [file];
            }

            return [];
        }

        /// <summary>
        /// The tree's place of the directory <paramref name="directory"/> - a path from the tree's root - by one step down the
        /// tree per name of it; <see langword="null"/> where there is none or the tree holds it not.
        /// </summary>
        /// <param name="directory">The directory's path from the tree's root, cleaned, or none.</param>
        private TreeFolder? Folder(string? directory)
        {
            var at = _tree;

            foreach (var name in directory?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [])
            {
                if (!at.Folders.TryGetValue(name, out var below))
                {
                    return null;
                }

                at = below;
            }

            return directory is null ? null : at;
        }

        /// <summary>
        /// The file <paramref name="target"/> names in the nearest directory that holds it, of the one <paramref name="from"/>
        /// names from that of the file at <paramref name="path"/> and each above it; <see langword="null"/> where none does:
        /// the deepest of its levels (<see cref="Levels"/>).
        /// </summary>
        private string? Nearest(string path, string from, string target)
            => CodeGraphIds.Beside(path, from) is { } first && Levels(first, target) is [.., var nearest] ? nearest : null;

        /// <summary>
        /// The files <paramref name="target"/> names in <paramref name="directory"/> and in each directory above it, the tree's
        /// root first, found by one walk down the tree's directories along the directory's names - never a path made for each
        /// level - so its cost is the target's beside the names of the directories the tree holds on the way, however deep the
        /// directory stands: one with no file under it ends the walk. A file of that name come or gone is what may change it.
        /// </summary>
        private List<string> Levels(string directory, string target)
        {
            var found = new List<string>();

            if (CodeGraphIds.Normalize(target) is not { Length: > 0 } named)
            {
                return found;
            }

            var parts = named.Split('/');
            var folder = _tree;

            Touch(Read.FileName, parts[^1]);

            for (var start = 0; ;)
            {
                Work.Step();
                if (folder.Find(parts) is { } file)
                {
                    found.Add(file);
                }

                var end = start < directory.Length ? directory.IndexOf('/', start) : -1;

                if (start >= directory.Length || !folder.Folders.TryGetValue(directory[start..(end < 0 ? directory.Length : end)], out var next))
                {
                    return found;
                }

                folder = next;
                start = end < 0 ? directory.Length : end + 1;
            }
        }

        /// <summary>Whether <paramref name="directory"/> is a unit of its language's layout: a file in it says so (<see cref="FileExtract.FolderUnit"/>).</summary>
        private bool IsUnit(string directory)
        {
            Touch(Read.Unit, directory);
            return _tables.Units.Contains(directory);
        }

        /// <summary>
        /// The roots of the layout, in ordinal order, each once: the directory each outermost unit stands in - a unit whose own
        /// directory is no unit, the tree's root's own unit standing in none - and each directory a project file declares one
        /// (<see cref="FileExtract.LayoutRoots"/>), as the tables keep them (<see cref="LinkTables.LayoutRoots"/>); a finding
        /// that reads them reads the roots' one key, which every unit and every declared root is a part of.
        /// </summary>
        private IEnumerable<string> LayoutRoots()
        {
            Touch(Read.LayoutRoots, string.Empty);
            return _tables.LayoutRoots.Ordered;
        }

        /// <summary>The directory a relative <paramref name="target"/> is read from for the file at <paramref name="path"/>: the file's own, one level less for each <c>../</c> the target begins with.</summary>
        private static string ReadFrom(string path, string target)
        {
            var directory = CodeGraphIds.DirectoryOf(path);

            for (var at = 0; target.AsSpan(at).StartsWith("../"); at += 3)
            {
                directory = CodeGraphIds.DirectoryOf(directory);
            }

            return directory;
        }

        /// <summary>
        /// What <paramref name="file"/> imports, in order; then what each file it shares the imports of imports; then what
        /// every file of its language imports, and of each language that shares names with it - one compilation's, as a C#
        /// <c>global using</c> is a Razor component's too - each with the file that made it, which an import by a relative path
        /// is read from.
        /// </summary>
        private IEnumerable<(ExtractImport Import, CodeGraphFile File)> ImportsOf(CodeGraphFile file)
        {
            Touch(Read.Imports, file.Path);

            foreach (var language in file.Language is { } written ? NamingLanguages(written) : [])
            {
                Touch(Read.Global, language);
            }

            // An export makes names visible to the file's importers, not to the file; a directory import is applied to
            // the declaring file too, below, as one of the subtree it declares for; and one that serves one qualifier's references
            // alone serves no other reference (<see cref="ServingImports"/>).
            var own = Taken(file).Where(import => !import.Export && import.Form != CodeImportForms.Directory && import.Serves is null).ToList();

            return own.Select(import => (import, file))
                .Concat(own.Where(import => import.Shares).SelectMany(import => FilesOf(import, file)).Distinct(StringComparer.Ordinal).SelectMany(SharedOf))
                .Concat((file.Language is { } named ? NamingLanguages(named) : [])
                    .SelectMany(language => _tables.Global[language])
                    .Where(made => !ReferenceEquals(made.File, file))
                    .Select(made => (made.Import, made.File)))
                // A directory's scope imports are its language's, read as what every file of it imports is: a file that
                // declares one come, gone or changed alters that key, so every finding that looked past its scopes is found
                // again - whether or not a file declaring one stood under it before.
                .Concat(file.Language is { } declared && _tables.OfDirectory.TryGetValue(declared, out var ofDirectory)
                    ? ofDirectory.Where(held => held.Import.Serves is null && Under(file.Path, held.Directory)).Select(held => (held.Import with { Form = CodeImportForms.Scope }, file))
                    : []);
        }

        /// <summary>
        /// The scope imports made for <paramref name="file"/> that serve the references of the qualifier <paramref name="kind"/>
        /// alone (<see cref="ExtractImport.Serves"/>), the nearest directory's first: those of the directories it is under, each
        /// of the subtree its declaring file's directory is - a <c>conftest.py</c>'s fixtures. Read under the language's key, as
        /// every directory import is.
        /// </summary>
        private IEnumerable<ExtractImport> ServingImports(CodeGraphFile file, string kind)
        {
            if (file.Language is not { } language)
            {
                return [];
            }

            Touch(Read.Global, language);

            return _tables.OfDirectory.TryGetValue(language, out var ofDirectory)
                ? ofDirectory.Where(held => held.Import.Serves == kind && Under(file.Path, held.Directory))
                    .OrderByDescending(held => held.Directory.Length)
                    .Select(held => held.Import)
                : [];
        }

        /// <summary>What the file at <paramref name="path"/> imports of its own, as a file that shares its imports takes them: none it shares or exports.</summary>
        private IEnumerable<(ExtractImport Import, CodeGraphFile File)> SharedOf(string path)
        {
            // Read whether or not the file has an extract now: one that gains one changes what it imports.
            Touch(Read.Imports, path);

            if (!_byPath.TryGetValue(path, out var shared) || shared.Extract is null)
            {
                return [];
            }

            return Taken(shared).Where(import => !import.Export && !import.Shares).Select(import => (import, shared));
        }

        /// <summary>
        /// The two places a name may stand at that the run of <paramref name="import"/>, made by <paramref name="file"/>, is taken as
        /// (<see cref="ExtractImport.Either"/>, <see cref="TakenRuns"/>): both of its imports; none where the run is taken as one.
        /// Only an import of the two places, or one standing in for another, may be either of them.
        /// </summary>
        private IReadOnlyList<ExtractImport>? PairOf(ExtractImport import, CodeGraphFile file)
            => (import.Either || import.Fallback) && file.Extract is not null
                ? TakenRuns(file).FirstOrDefault(run => run.Count > 1 && run.Any(place => ReferenceEquals(place, import)))
                : null;

        /// <summary>
        /// What a name found through <paramref name="import"/>, made by <paramref name="file"/>, is - <paramref name="found"/>, what the
        /// import makes visible by it - and how sure: unique, as doubted as the import leaves it (<see cref="DoubtOf"/>); and where the
        /// import is one of two places a name may stand at that its run is taken as (<see cref="PairOf"/>), what each of the two makes
        /// visible by it (<paramref name="find"/>, the other's), a candidate of each (<see cref="Doubted"/>).
        /// </summary>
        private Finds ThroughRun(ExtractImport import, CodeGraphFile file, IReadOnlyList<Declaration> found, Func<ExtractImport, IReadOnlyList<Declaration>> find)
            => PairOf(import, file) is { } pair
                ? Doubted(new Finds(Distinct(pair.SelectMany(place => ReferenceEquals(place, import) ? found : find(place))), CodeConfidences.Unique), ImportDoubt.Pair)
                : Doubted(new Finds(found, CodeConfidences.Unique), DoubtOf(import, file));

        /// <summary>
        /// The doubt <paramref name="import"/>, made by <paramref name="file"/>, leaves on what a name is found to be through it, as the
        /// linker takes the import: one of two places a name may stand at that its run is taken as (<see cref="PairOf"/>,
        /// <see cref="ImportDoubt.Pair"/>); else several places, where its imports edges are candidates (<see cref="ImportConfidence"/>,
        /// <see cref="ImportDoubt.Places"/>); else none.
        /// </summary>
        private ImportDoubt DoubtOf(ExtractImport import, CodeGraphFile file)
            => PairOf(import, file) is not null ? ImportDoubt.Pair
                : (MayNameSeveral(import) || MayBeEither(import)) && ImportConfidence([import], import, FilesOf(import, file)) == CodeConfidences.Candidates ? ImportDoubt.Places
                : ImportDoubt.None;

        /// <summary>
        /// <paramref name="found"/>, reached through what leaves the doubt <paramref name="doubt"/> on it: as doubted as the more doubtful of
        /// the two, and candidates where that is one of two places a name may stand at (<see cref="ImportDoubt.Pair"/>), since the file
        /// cannot tell which of them it imports, as its imports edges say - a name, a type, a member of that type, a value of it alike. The
        /// one place that rule is kept.
        /// </summary>
        private static Finds Doubted(Finds found, ImportDoubt doubt)
            => Doubtier(found.Doubt, doubt) is var most && most == ImportDoubt.Pair
                ? found with { Confidence = CodeConfidences.Candidates, Doubt = most }
                : found with { Doubt = most };

        /// <summary>The more doubtful of <paramref name="one"/> and <paramref name="other"/>.</summary>
        private static ImportDoubt Doubtier(ImportDoubt one, ImportDoubt other) => one >= other ? one : other;

        /// <summary>
        /// The imports <paramref name="file"/> makes, in order, each run of an import and those that stand in for it
        /// (<see cref="ExtractImport.Fallback"/>) taken as <see cref="TakenRuns"/> takes it.
        /// </summary>
        private IEnumerable<ExtractImport> Taken(CodeGraphFile file) => TakenRuns(file).SelectMany(run => run);

        /// <summary>
        /// What each run of an import and those that stand in for it (<see cref="ExtractImport.Fallback"/>) that
        /// <paramref name="file"/> makes is taken as, in order: the first of them that names a file of the tree - the run's first
        /// where none does - and, where that one is one of two places the name may stand at (<see cref="ExtractImport.Either"/>),
        /// the next of the run that is none of those and names a file too, beside it.
        /// </summary>
        private IEnumerable<IReadOnlyList<ExtractImport>> TakenRuns(CodeGraphFile file)
        {
            var imports = file.Extract!.Imports;

            for (var at = 0; at < imports.Count;)
            {
                var past = at + 1;

                while (past < imports.Count && imports[past].Fallback)
                {
                    past++;
                }

                IReadOnlyList<ExtractImport> taken = [imports[at]];

                for (var standing = at; past - at > 1 && standing < past; standing++)
                {
                    if (FilesOf(imports[standing], file).Count == 0)
                    {
                        continue;
                    }

                    taken = [imports[standing]];

                    for (var beside = standing + 1; imports[standing].Either && beside < past; beside++)
                    {
                        if (!imports[beside].Either && FilesOf(imports[beside], file).Count > 0)
                        {
                            taken = [imports[standing], imports[beside]];
                            break;
                        }
                    }

                    break;
                }

                yield return taken;
                at = past;
            }
        }

        /// <summary>
        /// How sure the <c>imports</c> edges of <paramref name="import"/>, one of the <paramref name="run"/> a file's imports are taken
        /// as (<see cref="TakenRuns"/>), to the files it names, <paramref name="targets"/>, are: <c>exact</c> where the path, or what
        /// another file says of it, says the one file, <c>unique</c> where an ending or a root of the layout finds one, and
        /// <c>candidates</c> where those find several or the run takes two places a name may stand at. The one rule of an import of
        /// several places.
        /// </summary>
        private static string ImportConfidence(IReadOnlyList<ExtractImport> run, ExtractImport import, IReadOnlyList<string> targets)
            => run.Count > 1 ? CodeConfidences.Candidates
                : MayNameSeveral(import)
                    ? targets.Count == 1 ? CodeConfidences.Unique : CodeConfidences.Candidates
                    : MayBeEither(import) && targets.Count > 1 ? CodeConfidences.Candidates
                    : CodeConfidences.Exact;

        /// <summary>Whether <paramref name="import"/> is of a form that may name several files of the tree, each a candidate: an ending several end with, a path under several roots of the layout.</summary>
        private static bool MayNameSeveral(ExtractImport import) => import.Form is CodeImportForms.Ending or CodeImportForms.Rooted;

        /// <summary>Whether <paramref name="import"/> is of a form whose file others say, which may say several and not which of them it is: what the conditions of a package give a name (<see cref="ExtractAddressRoot.Either"/>), what the pages of one folder each map it to (<see cref="NamedLocally"/>), and what a package's entry fields load its directory as to code (<see cref="LoadedAs"/>).</summary>
        private static bool MayBeEither(ExtractImport import) => import.Form is CodeImportForms.Address or CodeImportForms.RelativeAddress or CodeImportForms.Mapped or CodeImportForms.Own || import.Through == CodeDirectoryLookups.Code;

        /// <summary>
        /// The <c>imports</c> edges of <paramref name="file"/>: to a scope the repository declares, and to each file a path
        /// names, as sure as <see cref="ImportConfidence"/> says - a file an import of which names files as candidates giving
        /// the sign of it (<see cref="CodeGraphLimit.CandidateImports"/>).
        /// </summary>
        private void Imports(CodeGraphFile file)
        {
            if (file.Extract is null)
            {
                return;
            }

            var from = FileIdOf(file.Path);

            foreach (var run in TakenRuns(file))
            {
                foreach (var import in run.Where(import => import.Form != CodeImportForms.Directory))
                {
                    if (import.Form == CodeImportForms.Scope)
                    {
                        foreach (var id in IdsNamed(file, import.Target))
                        {
                            _making!.Edge(new CodeEdge(from, IdOf(id), CodeEdgeKinds.Imports, import.Line, CodeConfidences.Exact));
                        }

                        continue;
                    }

                    var targets = FilesOf(import, file);
                    var sure = ImportConfidence(run, import, targets);

                    foreach (var target in targets)
                    {
                        _making!.Edge(new CodeEdge(from, FileIdOf(target), CodeEdgeKinds.Imports, import.Line, sure));
                    }

                    if (sure == CodeConfidences.Candidates && targets.Count > 0)
                    {
                        Signed(from, CodeGraphLimit.CandidateImports);
                    }
                }
            }
        }

        /// <summary>
        /// What a reference a compiler bound found (<see cref="ExtractReference.Targets"/>): an edge, exact, to each declaration
        /// of the repository it was bound to - each part of one of parts - of its kind, a call that makes a type an
        /// instantiation of it; counted external where it was bound to code outside the repository alone
        /// (<see cref="CodeGraphOutside.Is"/>); an edge of its kind to the node of a declaration only generated code declares
        /// where it was bound to one (<see cref="CodeGraphGeneratedMember"/>), held while an edge names it; signed unplaced where it
        /// was bound to a declaration of the repository no file of the graph holds (<see cref="CodeGraphResolverMarks.Unplaced"/>),
        /// never external, a doubt where it is made; and nothing where it was bound to none, as a local is. It reads no name: what it reads is the parts of each id it was bound to
        /// (<see cref="PartsOf"/>), so a change of what declares one - come, gone, or of another kind or other modifiers - finds
        /// it again, as a change of its own file does, and no other.
        /// </summary>
        /// <param name="from">The declaration whose code the reference is in.</param>
        /// <param name="reference">The reference.</param>
        /// <param name="targets">What its compiler bound it to.</param>
        /// <param name="reading">What the finding under way reads, kept with it once every target is read.</param>
        private Finding Bound(Declaration from, ExtractReference reference, IReadOnlyList<string> targets, Reading reading)
        {
            var edges = new List<CodeEdge>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var perhaps = reference.Perhaps?.ToHashSet(StringComparer.Ordinal);
            var elsewhere = false;
            var unplaced = false;

            foreach (var target in targets)
            {
                Work.Step();

                if (CodeGraphOutside.Is(target))
                {
                    elsewhere = true;
                    continue;
                }

                // One it only may be of is shown at the site, and is no link.
                var sure = perhaps?.Contains(target) == true ? CodeConfidences.Doubted : CodeConfidences.Exact;

                if (CodeGraphGeneratedMember.Is(target))
                {
                    if (seen.Add(target))
                    {
                        edges.Add(new CodeEdge(from.Text, target, reference.Kind, reference.Line, sure));
                    }

                    continue;
                }

                if (PartsOf(QualifiedName.Of(target)) is not { Count: > 0 } parts)
                {
                    unplaced = true;
                    continue;
                }

                var kind = reference.Kind == CodeEdgeKinds.Calls && parts[0].Node.Kind == CodeNodeKinds.Type ? CodeEdgeKinds.Instantiates : reference.Kind;

                if (seen.Add(parts[0].Text))
                {
                    edges.Add(new CodeEdge(from.Text, parts[0].Text, kind, reference.Line, sure));
                }
            }

            return new Finding(edges, External: edges.Count == 0 && elsewhere && !unplaced, unplaced ? CodeGraphResolverMarks.Unplaced : null, reading.Kept());
        }

        /// <summary>
        /// Each edge the compiler of <paramref name="file"/> says between declarations of any files (<see cref="FileExtract.SaidEdges"/>)
        /// that no file before it in the paths' order says (<see cref="LinkTables.Said"/>), made where the graph holds both its
        /// ends (<see cref="PartsOf"/>), exact, at the line of the first the file says - so each is made once, however many
        /// files say it, by the first that does. One from the file itself - what the own code of a project nothing read
        /// reaches - is from its node; an end that is a declaration only generated code declares is its node, held while an edge
        /// names it (<see cref="CodeGraphGeneratedMember"/>), so what answers it joins whatever calls it, whichever file says either.
        /// </summary>
        private void SaidEdges(CodeGraphFile file)
        {
            var made = new HashSet<(string From, string To, string Kind)>();

            foreach (var edge in file.Extract?.SaidEdges(file.Path) ?? [])
            {
                Work.Step();

                var said = (edge.From, edge.To, edge.Kind);

                if (made.Add(said) && string.Equals(_tables.Said[said][0], file.Path, StringComparison.Ordinal)
                    && (CodeGraphIds.PathOf(edge.From) is not null ? FileIdOf(file.Path) : Said(edge.From)) is { } from
                    && Said(edge.To) is { } to)
                {
                    _making!.Edge(new CodeEdge(from, to, edge.Kind, edge.Line, CodeConfidences.Exact));
                }
            }

            // The node an end of a said edge is: a generated member's own, else the first part of the declaration it names.
            string? Said(string id) => CodeGraphGeneratedMember.Is(id) ? id : PartsOf(QualifiedName.Of(id)) is [{ } declared, ..] ? declared.Text : null;
        }

        /// <summary>
        /// Whether every declaration of the id <paramref name="id"/> is of a file a resolver bound (<see cref="FileExtract.Bound"/>):
        /// what it says of it is given, never derived by names. It reads the id's parts and each part's file.
        /// </summary>
        private bool BoundOf(string id)
            => PartsOf(QualifiedName.Of(id)) is { Count: > 0 } parts && parts.All(part => FileOf(part).Extract?.Bound == true);

        /// <summary>
        /// The <c>dispatches</c> of every type with a base, each the part of its own owner (<see cref="OutputOwner.Dispatches"/>),
        /// made under what it reads (<see cref="DispatchesOf"/>): every such type's of a whole link; of a link made again, each
        /// whose reads <paramref name="reached"/> holds - what the change altered, the edges leaving a node that moved since - and
        /// each whose own bases moved - the part of one with none now taken out: a step each, whatever else the tree holds.
        /// </summary>
        /// <param name="reached">The owners whose reads hold a key a change altered since the link this is made from, one of a type whose bases moved since, or the edges leaving a node one of <paramref name="moved"/> leaves.</param>
        /// <param name="moved">The edges the passes over edges read that moved since (<see cref="KeptOutput.Builder.TakeMoved"/>).</param>
        private void Dispatches(HashSet<OutputOwner> reached, List<CodeEdge> moved)
        {
            // Each type's ways up and answers are made once for the pass, from its bases' as the link holds them now.
            (_ways, _nearest) = (NewWays(), NewNearest());

            try
            {
                if (_previous is null)
                {
                    foreach (var type in Output.Leaving.Where(id => IsOfPart(id) && HasDispatches(id)).ToList())
                    {
                        Pass(new OutputOwner(OutputOwner.Dispatches, type));
                    }

                    return;
                }

                var owners = reached.Where(owner => owner.Pass == OutputOwner.Dispatches).ToHashSet();
                owners.UnionWith(moved.Where(edge => IsBase(edge.Kind) && IsOfPart(edge.From) && HeldSet(edge.From) is null).Select(edge => new OutputOwner(OutputOwner.Dispatches, edge.From)));
                owners.UnionWith((_part?.IdsCome ?? []).Where(HasDispatches).Select(id => new OutputOwner(OutputOwner.Dispatches, id)));

                foreach (var owner in owners)
                {
                    Pass(owner);
                }
            }
            finally
            {
                (_ways, _nearest) = (null, null);
            }
        }

        /// <summary>The ways up of each type the dispatches pass under way asked of (<see cref="NewWays"/>); none outside it.</summary>
        private Memo<(string Type, bool Above), Ways>? _ways;

        /// <summary>What answers each member for each type the dispatches pass under way asked of (<see cref="NewNearest"/>); none outside it.</summary>
        private Memo<AnswerKey, Answers>? _nearest;

        /// <summary>
        /// Each <c>dispatches</c> edge of the type <paramref name="type"/>, where no resolver bound it (<see cref="BoundOf"/>) - a
        /// bound one's are what its resolver says (<see cref="SaidEdges"/>) - from a member of an interface the type implements -
        /// itself or through a base, and of every interface that one extends - to the member that answers it for that type. What
        /// answers is a member with a body, of that kind, name and arity: the type's own, else its nearest base's it inherits or
        /// mixes in - never an interface's own, which has none. Each is as sure as the least sure edge on its way, up from the
        /// type to the interface and to the base whose member answers; <c>candidates</c> where several bases answer alike. None
        /// of a set of candidates, nor of a type with no base. What the type implements and what answers each member for it are
        /// parts of the type made once a link, each from its direct bases' own (<see cref="ImplementedBy"/>,
        /// <see cref="AnswersOf"/>) and read through whole, so a type a chain of any length up from another reads its direct
        /// bases alone and the pass is a step a type and a way, never a walk up its every base; it reads each interface's
        /// members (<see cref="MembersIn"/>) and each answer's file, which says its line (<see cref="StartOf"/>).
        /// </summary>
        private void DispatchesOf(string type)
        {
            if (BoundOf(type))
            {
                return;
            }

            foreach (var (owner, way) in ImplementedBy(type))
            {
                // A cycle of bases leads back to the type itself, which is none of what it implements.
                if (string.Equals(owner, type, StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var member in MembersOf(owner))
                {
                    Answered(member, way, AnswersOf(new AnswerKey(type, Mixin: false, member.Node.Name, member.Node.MinArity is null, member.Node.MaxArity)).Found);
                }
            }

            MixedIn(type);
        }

        /// <summary>Makes a <c>dispatches</c> edge from <paramref name="member"/>, reached as sure as <paramref name="way"/>, to each of <paramref name="found"/>, what answers it.</summary>
        private void Answered(Declaration member, string way, IReadOnlyList<(Declaration Answer, string Sure)> found)
        {
            foreach (var (answer, sure) in found.Count == 1 ? found : [.. found.Select(answer => (answer.Answer, CodeConfidences.Candidates))])
            {
                if (answer.Id != member.Id)
                {
                    _making!.Edge(new CodeEdge(member.Text, answer.Text, CodeEdgeKinds.Dispatches, StartOf(answer), CodeConfidences.Weaker(way, sure)));
                }
            }
        }

        /// <summary>
        /// The <c>dispatches</c> edges the mixins of <paramref name="type"/> make, in a language bound by its declarations
        /// (<see cref="FileExtract.ByDeclaration"/>), whose mixins' members are the type's own: from each mixin's member, with a body or none, to the one
        /// that answers its name for the type where that is another - the type's own, a rule's, a base's, another mixin's -, since what the
        /// mixin's own code calls is that one; and from the member a base declares of a mixin's name, with a body or none, to the one that
        /// stands in its place for the type, where the type itself or a mixin holds that - no <c>overrides</c> edge of either
        /// says it, since the mixin knows no such base. Of a member the base keeps to itself, none.
        /// </summary>
        private void MixedIn(string type)
        {
            var mixes = BasesLeaving(type).Where(edge => edge.Kind == CodeEdgeKinds.MixesIn).ToList();
            var id = QualifiedName.Of(type);

            // A mixin runs as a part of the type that takes it, never as itself.
            if (mixes.Count == 0 || !IsByDeclaration(id) || PartsOf(id).Any(part => part.Node.SubKind == "trait"))
            {
                return;
            }

            var bases = BasesLeaving(type).Where(edge => edge.Kind == CodeEdgeKinds.Inherits).ToList();
            var asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<QualifiedName>();

            foreach (var mix in mixes)
            {
                foreach (var mixin in WithMixins(new BaseRank([QualifiedName.Of(mix.To)], Mixin: true)).SelectMany(rank => rank.Ids).Where(seen.Add))
                {
                    foreach (var member in MembersOf(mixin).Where(member => member.Node.MinArity is not null))
                    {
                        Work.Step();
                        var answers = AnswersOf(new AnswerKey(type, Mixin: false, member.Node.Name, Uncalled: false, member.Node.MaxArity));

                        Answered(member, mix.Confidence, answers.Found);

                        if (answers is not ({ Depth: 0 } or { Inherited: 0 }) || !asked.Add(member.Node.Name))
                        {
                            continue;
                        }

                        foreach (var basis in bases)
                        {
                            foreach (var (hidden, sure) in AnswersOf(new AnswerKey(basis.To, Mixin: false, member.Node.Name, Uncalled: false, member.Node.MaxArity) { Bodiless = true }).Found
                                .Where(hidden => !hidden.Answer.Node.Modifiers.Contains("private", StringComparer.Ordinal)))
                            {
                                Answered(hidden, CodeConfidences.Weaker(basis.Confidence, sure), answers.Found);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Whether the type <paramref name="id"/> has dispatches to make: a type - no set of candidates, nor a declaration only
        /// generated code declares, whose own compiler says what answers for it - that leaves an edge of a
        /// base's kind, as the link holds them so far. A type's own base edges moved make its dispatches again, so this reads none.
        /// </summary>
        private bool HasDispatches(string id) => HeldSet(id) is null && !CodeGraphGeneratedMember.Is(id) && Output.From(id).Any(edge => IsBase(edge.Kind));

        /// <summary>
        /// The edges of a base's kind leaving the node <paramref name="id"/>, as the link holds them so far (<see cref="KeptOutput.From"/>)
        /// - one to a set of candidates an edge like it to each member, for a base found among candidates is each of them.
        /// </summary>
        private IEnumerable<CodeEdge> BasesLeaving(string id)
        {
            Touch(Read.Edges, id);
            return Output.From(id).Where(edge => IsBase(edge.Kind)).SelectMany(Members);
        }

        /// <summary>The file of <paramref name="declaration"/>: what the pass under way reads of the declaration beyond its keys - its line, its file's binding - read under the file's own key.</summary>
        private CodeGraphFile FileOf(Declaration declaration)
        {
            Touch(Read.File, declaration.File.Path);
            return declaration.File;
        }

        /// <summary>The line <paramref name="declaration"/> stands at, which its file says alone: read under the file's own key (<see cref="FileOf"/>).</summary>
        private int StartOf(Declaration declaration) => FileOf(declaration) is not null ? declaration.Node.Start : 0;

        /// <summary>The declarations the scope <paramref name="key"/> holds, whatever their names.</summary>
        private IReadOnlyList<Declaration> MembersIn(ScopeKey key)
        {
            Touch(Read.Members, key);
            return _tables.InScope[key];
        }

        /// <summary>
        /// The declarations the scope <paramref name="key"/> holds named <paramref name="name"/>, read under the key of every
        /// declaration it holds (<see cref="Read.Members"/>): what the dispatches of one type read of it and of its bases, which a
        /// declaration of that name elsewhere in the tree alters nothing of - as a name's own key would tie them to every one.
        /// </summary>
        private IReadOnlyList<Declaration> MembersNamed(ScopeKey key, string name)
        {
            Touch(Read.Members, key);
            return _tables.ScopeNamed[(key, name)];
        }

        /// <summary>
        /// What <paramref name="make"/> gives, read under no key: what a part of a type's made once asks to learn which parts of
        /// its bases it is made of, which the making then reads again under its own keys.
        /// </summary>
        private T Unread<T>(Func<T> make)
        {
            var outer = _reads;
            _reads = null;

            try
            {
                return make();
            }
            finally
            {
                _reads = outer;
            }
        }

        /// <summary>
        /// The part <paramref name="make"/> gives with what it read: read under a reading of its own, which the part keeps and every
        /// reader of it reads through whole (<see cref="KeptReads"/>).
        /// </summary>
        private T ReadAlone<T>(Func<Reading, T> make)
        {
            var outer = _reads;
            var reads = _reads = new Reading();

            try
            {
                return make(reads);
            }
            finally
            {
                _reads = outer;
            }
        }

        /// <summary>
        /// Every interface the type <paramref name="type"/> is one of - each it or a base of it implements, and each that one
        /// extends - with how sure the surest way up to it is: as sure as that way's least sure edge (<see cref="Ways"/>). The
        /// pass under way reads the part whole.
        /// </summary>
        private ImmutableDictionary<string, string> ImplementedBy(string type)
        {
            var ways = _ways!.Of((type, Above: false));
            _reads?.Through.Add(ways.Reads);
            return ways.Sure;
        }

        /// <summary>
        /// The ways up of each type the dispatches of a link ask of, each made once from its direct bases' own on the memo's
        /// stack, never a thread's, however long a chain of bases: of a type (<c>Above</c> false), every type up from it on a way
        /// that crosses an <c>implements</c> edge - the base it implements and every type up from that one, and what each base it
        /// inherits or mixes in implements; of a type an <c>implements</c> edge reaches (<c>Above</c> true), every type up from
        /// it on any way. Each as sure as the surest way's least sure edge, the parts shared where an edge is <c>exact</c>, so a
        /// chain of one base each is a step a type. A part reads the base edges leaving its type and its bases' parts through
        /// whole; a cycle of bases reads all of the cycle and holds nothing.
        /// </summary>
        private Memo<(string Type, bool Above), Ways> NewWays() => new(
            key => Unread(() => BasesLeaving(key.Type).Select(edge => (edge.To, key.Above || edge.Kind == CodeEdgeKinds.Implements)).ToList()),
            (key, gathered) => ReadAlone(reads =>
            {
                var edges = BasesLeaving(key.Type).ToList();
                var sure = Ways.None.Sure;

                for (var at = 0; at < edges.Count; at++)
                {
                    reads.Through.Add(gathered[at].Reads);

                    if (key.Above || edges[at].Kind == CodeEdgeKinds.Implements)
                    {
                        sure = Surest(sure, edges[at].To, edges[at].Confidence);
                    }

                    sure = JoinedWays(sure, gathered[at].Sure, edges[at].Confidence);
                }

                return new Ways(sure, reads.Kept());
            }),
            _ => Ways.None,
            makings: _makings,
            cycled: (_, made, cycle) => new Ways(Ways.None.Sure, ReadsOfCycle(cycle, made.Reads)));

        /// <summary><paramref name="ways"/> with <paramref name="id"/> reached as sure as <paramref name="sure"/>, where that is surer than it held it.</summary>
        private static ImmutableDictionary<string, string> Surest(ImmutableDictionary<string, string> ways, string id, string sure)
            => ways.TryGetValue(id, out var known) && string.Equals(CodeConfidences.Surer(known, sure), known, StringComparison.Ordinal) ? ways : ways.SetItem(id, sure);

        /// <summary>
        /// <paramref name="ways"/> with every way of <paramref name="other"/>, each no surer than <paramref name="edge"/>, the
        /// surer of the two kept: the smaller put in the larger, and <paramref name="other"/> itself taken as it is where the edge
        /// is <c>exact</c> and it is the larger - a step a way of the smaller, whatever the larger holds.
        /// </summary>
        private static ImmutableDictionary<string, string> JoinedWays(ImmutableDictionary<string, string> ways, ImmutableDictionary<string, string> other, string edge)
        {
            if (other.Count == 0)
            {
                return ways;
            }

            if (string.Equals(edge, CodeConfidences.Exact, StringComparison.Ordinal) && other.Count > ways.Count)
            {
                (ways, other) = (other, ways);
            }

            foreach (var (id, sure) in other)
            {
                Work.Step();
                ways = Surest(ways, id, CodeConfidences.Weaker(edge, sure));
            }

            return ways;
        }

        /// <summary>
        /// The ways up of one type (<see cref="NewWays"/>): each type reached, by id, with how sure the surest way to it is; and
        /// what making them read.
        /// </summary>
        /// <param name="Sure">Each type reached, by id, with how sure the surest way to it is.</param>
        /// <param name="Reads">What making them read: the type's base edges and its bases' parts, through.</param>
        private sealed record Ways(ImmutableDictionary<string, string> Sure, KeptReads Reads)
        {
            /// <summary>No way: what a type with no base holds, and a type of a cycle while the cycle is made.</summary>
            public static Ways None { get; } = new(ImmutableDictionary.Create<string, string>(StringComparer.Ordinal), KeptReads.None);
        }

        /// <summary>
        /// What answers the member <paramref name="key"/> names for its type (<see cref="NewNearest"/>), the pass under way reading
        /// the part whole.
        /// </summary>
        private Answers AnswersOf(AnswerKey key)
        {
            var answers = _nearest!.Of(key);
            _reads?.Through.Add(answers.Reads);
            return answers;
        }

        /// <summary>
        /// What answers a member - by its name and arity - for each type the dispatches of a link ask of, each made once from its
        /// direct bases' own on the memo's stack, never a thread's, however long a chain of bases: a member with a body of that
        /// name, taking alike, of the type itself; else of the bases one level nearer than any other answer, a level a step
        /// up from the type: of those, the first mixin's rank that holds one - a rank before another where it is reached with
        /// fewer inherited bases before its first mixin, then by the type's own order of its bases, as each level ranks them
        /// (<see cref="LevelUp"/>) - else every one reached by inherited bases alone. Each with how sure the surest way up to
        /// it is; a type reached as a mixin follows none of what it inherits, and a part reads its type's members of the name,
        /// its bases' ranks and edges, and its bases' parts through whole; a cycle of bases reads all of the cycle and answers
        /// nothing.
        /// </summary>
        private Memo<AnswerKey, Answers> NewNearest() => new(
            key => Unread(() => Own(key).Count > 0 ? [] : BasesOfLevel(key).Select(basis => key with { Type = basis.Id, Mixin = basis.Mixin }).ToList()),
            (key, gathered) => ReadAlone(reads =>
            {
                if (Own(key) is { Count: > 0 } own)
                {
                    return new Answers(0, Inherited: null, own, reads.Kept());
                }

                var bases = BasesOfLevel(key);
                var (depth, rank, found) = (int.MaxValue, (Inherited: int.MaxValue, Rank: int.MaxValue, At: int.MaxValue), new List<(Declaration Answer, string Sure)>());
                int? inherited = null;

                for (var at = 0; at < bases.Count; at++)
                {
                    var (basis, answers) = (bases[at], gathered[at]);
                    reads.Through.Add(answers.Reads);

                    // Where a mixin's members are its type's own, those of the mixins it takes stand as near as its.
                    var up = basis.Mixin && answers.Depth > 0 && IsByDeclaration(QualifiedName.Of(basis.Id)) ? 1 : answers.Depth + 1;

                    if (answers.Depth < 0 || up > depth)
                    {
                        continue;
                    }

                    // Reached by inherited bases alone where the base's own rank is one and it answers itself or by those alone;
                    // else the rank its answer stands in: after so many inherited bases a first mixin, and the base's place - a
                    // rank of mixins answering itself is one, whichever of its candidates answers.
                    var alone = !basis.Mixin && (answers.Depth == 0 || answers.Inherited is null);
                    var stands = alone ? (int.MaxValue, int.MaxValue, int.MaxValue) : (basis.Mixin ? 0 : answers.Inherited!.Value + 1, basis.Rank, answers.Depth == 0 ? 0 : basis.At);

                    if (up < depth || stands.CompareTo(rank) < 0)
                    {
                        (depth, rank, inherited) = (up, stands, alone ? null : stands.Item1);
                        found.Clear();
                    }
                    else if (stands.CompareTo(rank) > 0)
                    {
                        continue;
                    }

                    found.AddRange(answers.Found.Select(answer => (answer.Answer, CodeConfidences.Weaker(basis.Sure, answer.Sure))));
                }

                return depth == int.MaxValue ? Answers.None with { Reads = reads.Kept() } : new Answers(depth, inherited, Surest(found), reads.Kept());
            }),
            _ => Answers.None,
            AnswerKey.Comparer,
            _makings,
            (_, made, cycle) => Answers.None with { Reads = ReadsOfCycle(cycle, made.Reads) });

        /// <summary>
        /// The members with a body the type <paramref name="key"/> names declares of its name, taking alike (<see cref="TakeAlike"/>),
        /// each once, <c>exact</c>: in a language bound by its declarations of the name in any case it takes for one, whatever it takes, since a type has one of a name there.
        /// </summary>
        private List<(Declaration Answer, string Sure)> Own(AnswerKey key)
            => [.. PartsOf(QualifiedName.Of(key.Type))
                .SelectMany(part => MembersNamed(KeyOf(part.File, part.Node.Qualified), key.Name).Concat(ScopeFolded(part.File, KeyOf(part.File, part.Node.Qualified), key.Name)))
                .Where(candidate => candidate.Node.Kind == CodeNodeKinds.Member
                    && (key.Bodiless || !candidate.Node.Prototype)
                    && (candidate.Node.MinArity is null) == key.Uncalled
                    && (candidate.Node.MaxArity == key.Most || FileOf(candidate).Extract?.ByDeclaration == true))
                .DistinctBy(answer => answer.Id)
                .Select(answer => (answer, CodeConfidences.Exact))];

        /// <summary>
        /// The bases one level up from the type <paramref name="key"/> names, as that level ranks them (<see cref="LevelUp"/>) -
        /// each a mixin's or not, by its rank and place in it - that it inherits or mixes in, none of what a mixin inherits, and
        /// never the type itself; each as sure as the surest edge to it of those kinds.
        /// </summary>
        private List<LevelBase> BasesOfLevel(AnswerKey key)
        {
            var ways = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var edge in BasesLeaving(key.Type).Where(edge => edge.Kind == CodeEdgeKinds.MixesIn || (edge.Kind == CodeEdgeKinds.Inherits && !key.Mixin)))
            {
                ways[edge.To] = ways.TryGetValue(edge.To, out var known) ? CodeConfidences.Surer(known, edge.Confidence) : edge.Confidence;
            }

            var bases = new List<LevelBase>();
            var ranks = LevelUp([new BaseRank([QualifiedName.Of(key.Type)], key.Mixin)]);

            for (var rank = 0; rank < ranks.Count; rank++)
            {
                var at = 0;

                foreach (var id in ranks[rank].Ids.Select(id => id.Whole()))
                {
                    if (!string.Equals(id, key.Type, StringComparison.Ordinal) && ways.TryGetValue(id, out var sure))
                    {
                        bases.Add(new LevelBase(id, ranks[rank].Mixin, rank, at++, sure));
                    }
                }
            }

            return bases;
        }

        /// <summary>
        /// <paramref name="found"/>, each answer once, as sure as the surest it was found at.
        /// </summary>
        private static List<(Declaration Answer, string Sure)> Surest(List<(Declaration Answer, string Sure)> found)
            => [.. found.GroupBy(answer => answer.Answer.Id).Select(alike => (alike.First().Answer, alike.Select(answer => answer.Sure).Aggregate(CodeConfidences.Surer)))];

        /// <summary>One base of a level up from a type (<see cref="BasesOfLevel"/>).</summary>
        /// <param name="Id">The base's id.</param>
        /// <param name="Mixin">Whether it stands in a mixin's rank, which follows none of what it inherits.</param>
        /// <param name="Rank">Its rank's place among the level's ranks.</param>
        /// <param name="At">Its place in its rank.</param>
        /// <param name="Sure">How sure the surest edge to it is.</param>
        private readonly record struct LevelBase(string Id, bool Mixin, int Rank, int At, string Sure);

        /// <summary>A member asked of a type (<see cref="NewNearest"/>): the type, whether it is reached as a mixin, and the member's name and arity.</summary>
        /// <param name="Type">The type's id.</param>
        /// <param name="Mixin">Whether the type is reached as a mixin, which follows none of what it inherits.</param>
        /// <param name="Name">The member's name.</param>
        /// <param name="Uncalled">Whether the member is not called (<see cref="ExtractNode.MinArity"/> none).</param>
        /// <param name="Most">The most arguments a call of it takes.</param>
        private readonly record struct AnswerKey(string Type, bool Mixin, string Name, bool Uncalled, int? Most)
        {
            /// <summary>Whether one with no body answers too: what the type declares, whatever runs.</summary>
            public bool Bodiless { get; init; }

            /// <summary>Two keys are one where their type and name are ordinally one and the rest equal.</summary>
            public static IEqualityComparer<AnswerKey> Comparer { get; } = EqualityComparer<AnswerKey>.Create(
                (one, other) => string.Equals(one.Type, other.Type, StringComparison.Ordinal) && string.Equals(one.Name, other.Name, StringComparison.Ordinal)
                    && one.Mixin == other.Mixin && one.Uncalled == other.Uncalled && one.Most == other.Most && one.Bodiless == other.Bodiless,
                key => HashCode.Combine(StringComparer.Ordinal.GetHashCode(key.Type), StringComparer.Ordinal.GetHashCode(key.Name), key.Mixin, key.Uncalled, key.Most));
        }

        /// <summary>What answers a member for a type (<see cref="NewNearest"/>).</summary>
        /// <param name="Depth">How many levels up the answers stand: 0 the type's own; -1 where none answers.</param>
        /// <param name="Inherited">
        /// Of answers in a mixin's rank, how many inherited bases come before the first mixin on the way up to them; none of the
        /// type's own and of answers reached by inherited bases alone.
        /// </param>
        /// <param name="Found">Each answer once, with how sure the surest way up to it is.</param>
        /// <param name="Reads">What making it read: the type's members of the name, its bases' ranks and edges, and its bases' parts, through.</param>
        private sealed record Answers(int Depth, int? Inherited, IReadOnlyList<(Declaration Answer, string Sure)> Found, KeptReads Reads)
        {
            /// <summary>No answer: what a type with no base that answers holds, and a type of a cycle while the cycle is made.</summary>
            public static Answers None { get; } = new(-1, null, [], KeptReads.None);
        }
        /// <summary>The members the type <paramref name="id"/> declares, each once.</summary>
        private IReadOnlyList<Declaration> MembersOf(QualifiedName id)
            => Distinct(PartsOf(id)
                // Name by name, each in the order the first of it stands, as the scope's declarations come.
                .SelectMany(type => MembersIn(KeyOf(type.File, type.Node.Qualified)).GroupBy(declared => declared.Node.Name, StringComparer.Ordinal).SelectMany(named => named))
                .Where(member => member.Node.Kind == CodeNodeKinds.Member));

        /// <summary>
        /// Each <c>declares</c> edge of <paramref name="file"/>: from a declaration of it with no body to each one with a body,
        /// the same qualified name and arity, of its language, that it can see (<see cref="DefinedAs"/>). None of a file its
        /// language's resolver bound, whose edges are those it says (<see cref="SaidEdges"/>).
        /// </summary>
        private void Declares(CodeGraphFile file)
        {
            if (file.Extract?.Bound == true)
            {
                return;
            }

            foreach (var prototype in TablesOf(file).Declarations.Where(declaration => declaration.Node.Prototype))
            {
                var bodies = Distinct(DefinedAs(prototype.Node.Qualified)
                    .Where(body => body.Id != prototype.Id && Declared(prototype, body) && Sees(prototype.File, body)));

                if (bodies.Count > 0)
                {
                    foreach (var body in bodies)
                    {
                        _making!.Edge(new CodeEdge(prototype.Text, body.Text, CodeEdgeKinds.Declares, prototype.Node.Start, bodies.Count == 1 ? CodeConfidences.Unique : CodeConfidences.Candidates));
                    }
                }
            }
        }

        /// <summary>
        /// The <c>tests</c> edges of every test, each the part of its own owner (<see cref="OutputOwner.Tests"/>), made under what
        /// it reads (<see cref="TestsFor"/>). A whole link walks the types built on one tests are built on and the macros that
        /// write a test whole (<see cref="KeptReach.Whole"/>) and makes the part of every declaration that may be a test
        /// (<see cref="MayBeTest"/>). A link made again changes those walks where its change reaches alone
        /// (<see cref="KeptReach.Update"/>) - from each node a base edge or a call that moved leaves, each type and macro of the
        /// files it touched, and each node that calls such a macro - and makes the part of each declaration of those files that
        /// may be a test, of each whose reads <paramref name="reached"/> holds, and of each that read whether a node is in a
        /// walk that put it in or took it out: a step each, whatever else the tree holds.
        /// </summary>
        /// <param name="reached">The owners whose reads hold a key a change altered since the link this is made from, one of a type whose bases moved since, or the edges leaving a node one of <paramref name="moved"/> leaves.</param>
        /// <param name="moved">The edges the passes over edges read that moved since (<see cref="KeptOutput.Builder.TakeMoved"/>).</param>
        private void Tests(HashSet<OutputOwner> reached, List<CodeEdge> moved)
        {
            if (_previous is null)
            {
                _built = KeptReach.Whole(AllDeclarations.Where(declaration => IsTestBase(declaration.Node)).Select(declaration => declaration.Text), DerivedOf);
                _macros = KeptReach.Whole(AllDeclarations.Where(declaration => IsTestMacro(declaration.Node)).Select(declaration => declaration.Text), CalledBy);

                foreach (var id in AllDeclarations.Where(declaration => MayBeTest(declaration.Node)).Select(declaration => declaration.Text).Distinct(StringComparer.Ordinal).Where(IsOfPart).ToList())
                {
                    Pass(new OutputOwner(OutputOwner.Tests, id));
                }

                return;
            }

            var touched = _tablesChanged.SelectMany(change => (change.Was?.Declarations ?? []).Concat(change.Now?.Declarations ?? [])).ToList();
            var macros = touched.Where(declaration => IsMacro(declaration.Node)).Select(declaration => declaration.Text).Distinct(StringComparer.Ordinal).ToList();
            var (built, written) = (new List<string>(), new List<string>());

            _built = _built.Update(
                moved.Where(edge => IsBuilt(edge.Kind)).Select(edge => edge.From).Concat(touched.Where(declaration => declaration.Node.Kind == CodeNodeKinds.Type).Select(declaration => declaration.Text)),
                id => DeclarationsOf(id).Any(declaration => IsTestBase(declaration.Node)),
                id => Output.From(id).Where(edge => IsBuilt(edge.Kind)).Select(edge => edge.To),
                DerivedOf,
                built);

            // A macro come, gone or no longer one changes what the calls of it are to the walk: each node that calls it is one
            // the change altered too.
            _macros = _macros.Update(
                moved.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.From)
                    .Concat(macros)
                    .Concat(macros.SelectMany(id => Output.To(id).Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => edge.From))),
                id => DeclarationsOf(id).Any(declaration => IsTestMacro(declaration.Node)),
                MacrosCalled,
                CalledBy,
                written);

            var owners = reached.Where(owner => owner.Pass == OutputOwner.Tests).ToHashSet();
            owners.UnionWith(_passReaders!.Readers([.. KeysKnown(Read.TestBuilt, built), .. KeysKnown(Read.TestMacro, written)]).Where(owner => owner.Pass == OutputOwner.Tests));
            owners.UnionWith(touched.Where(declaration => MayBeTest(declaration.Node) && IsOfPart(declaration.Text)).Select(declaration => new OutputOwner(OutputOwner.Tests, declaration.Text)));
            owners.UnionWith((_part?.IdsCome ?? []).Where(IsMaybeTest).Select(id => new OutputOwner(OutputOwner.Tests, id)));

            foreach (var owner in owners)
            {
                Pass(owner);
            }
        }

        /// <summary>
        /// Each <c>tests</c> edge of <paramref name="id"/>, where it is a test (<see cref="IsTest"/>): from it to each member it
        /// calls directly, as sure as the call. A call of a set of candidates is one edge to the set of <c>tests</c> of the same
        /// members (<see cref="TestsOf"/>), never one to each. It reads the calls leaving it (<see cref="CallsLeaving"/>).
        /// </summary>
        private void TestsFor(string id)
        {
            if (!IsTest(id))
            {
                return;
            }

            foreach (var call in CallsLeaving(id).ToList())
            {
                _making!.Edge(HeldSet(call.To) is { } set ? call with { Kind = CodeEdgeKinds.Tests, To = TestsOf(set).Id } : call with { Kind = CodeEdgeKinds.Tests });
            }
        }

        /// <summary>
        /// Whether the declaration <paramref name="id"/> is a test: one its own file marks, one by its type - a type or a member
        /// of one (<see cref="TestedByType"/>, <see cref="MemberTestedByType"/>) - and one by its macro (<see cref="TestByMacroCall"/>).
        /// It reads its parts, its holder's, whether each is in the walk of the types built on a test base
        /// (<see cref="TestBuilt"/>), the calls leaving it and whether each macro they call is in the walk of the macros that
        /// write a test (<see cref="WritesTest"/>).
        /// </summary>
        private bool IsTest(string id)
        {
            var parts = PartsOf(QualifiedName.Of(id));

            if (parts.Any(part => part.Node.Test) || TestedByTypeId(id) || parts.Any(part => MemberTestedByType(part.Node, TestedByTypeId)))
            {
                return true;
            }

            var marked = parts.Any(part => part.Node.TestByMacro);
            return marked && CallsLeaving(id).Any(call => TestByMacroCall(marked, call, WritesTest));
        }

        /// <summary>
        /// Whether the declaration <paramref name="id"/> is a test by its type (<see cref="TestedByType"/>): it reads its parts,
        /// the marks of each (<see cref="MarksOf"/>) - a type of parts in several files marked in one - and whether it is in the
        /// walk of the types built on a test base.
        /// </summary>
        private bool TestedByTypeId(string id) => TestedByType([.. PartsOf(QualifiedName.Of(id)).Select(MarksOf)], TestBuilt(id));

        /// <summary>
        /// The node of <paramref name="part"/> as its file says it, read under the file's own key (<see cref="Read.File"/>): its
        /// marks as a test, which no key of the part holds, among what it says.
        /// </summary>
        private ExtractNode MarksOf(Declaration part)
        {
            Touch(Read.File, part.File.Path);
            return part.Node;
        }

        /// <summary>Whether the node <paramref name="id"/> is in the walk of the types built on one tests are built on, read under its key (<see cref="Read.TestBuilt"/>).</summary>
        private bool TestBuilt(string id)
        {
            Touch(Read.TestBuilt, id);
            return _built.Contains(id);
        }

        /// <summary>Whether the node <paramref name="id"/> is in the walk of the macros that write a test, read under its key (<see cref="Read.TestMacro"/>).</summary>
        private bool WritesTest(string id)
        {
            Touch(Read.TestMacro, id);
            return _macros.Contains(id);
        }

        /// <summary>The <c>calls</c> edges leaving the node <paramref name="id"/>, as the link holds them so far (<see cref="KeptOutput.From"/>), read under the key of the edges leaving it (<see cref="Read.Edges"/>).</summary>
        private IEnumerable<CodeEdge> CallsLeaving(string id)
        {
            Touch(Read.Edges, id);
            return Output.From(id).Where(edge => edge.Kind == CodeEdgeKinds.Calls);
        }

        /// <summary>Whether a declaration of the id <paramref name="id"/> may be a test (<see cref="MayBeTest"/>): what its owner stands for. Reads nothing, for a file come, gone or changed that declares one makes its owner again.</summary>
        private bool IsMaybeTest(string id) => DeclarationsOf(id).Any(declaration => MayBeTest(declaration.Node));

        /// <summary>The declarations of the id <paramref name="id"/>, as the tables hold them, read under no key: what the walks kept and the owners' own standing are changed by, never what a pass reads.</summary>
        private IReadOnlyList<Declaration> DeclarationsOf(string id) => _tables.Ids[QualifiedName.Of(id)];

        /// <summary>The nodes built on the node <paramref name="id"/>: each an edge that builds a type on another (<see cref="IsBuilt"/>) reaching it leaves.</summary>
        private IEnumerable<string> DerivedOf(string id) => Output.To(id).Where(edge => IsBuilt(edge.Kind)).Select(edge => edge.From);

        /// <summary>The nodes in the walk of the macros that call the node <paramref name="id"/>, where it is in it (<see cref="InMacroWalk"/>).</summary>
        private IEnumerable<string> CalledBy(string id)
            => InMacroWalk(id, IsMacroId) ? Output.To(id).Where(edge => edge.Kind == CodeEdgeKinds.Calls && InMacroWalk(edge.From, IsMacroId)).Select(edge => edge.From) : [];

        /// <summary>The nodes in the walk of the macros the node <paramref name="id"/> calls, where it is in it (<see cref="InMacroWalk"/>).</summary>
        private IEnumerable<string> MacrosCalled(string id)
            => InMacroWalk(id, IsMacroId) ? Output.From(id).Where(edge => edge.Kind == CodeEdgeKinds.Calls && InMacroWalk(edge.To, IsMacroId)).Select(edge => edge.To) : [];

        /// <summary>Whether a declaration of the id <paramref name="id"/> is a macro (<see cref="IsMacro"/>).</summary>
        private bool IsMacroId(string id) => DeclarationsOf(id).Any(declaration => IsMacro(declaration.Node));

        /// <summary>The number of each text of <paramref name="texts"/> among the keys of <paramref name="kind"/>, each once, where one read it: none of a text no read numbered.</summary>
        private IEnumerable<int> KeysKnown(Read kind, IEnumerable<string> texts)
            => texts.Distinct(StringComparer.Ordinal).Select(text => _keys.Known((int)kind, text)).OfType<int>();

        /// <summary>
        /// Each <c>partOf</c> edge: one part of a declaration to the first of its parts, among the declarations that say
        /// they are parts (<see cref="ExtractNode.Part"/>) and are one declaration - those of one qualified name, exact: a
        /// XAML view and the C# type its <c>x:Class</c> names. Ids stay per language; the edge is derived, so no stored extract changes meaning.
        /// Those of each qualified name are its own part of the output (<see cref="OutputOwner.Parts"/>), made under what they
        /// read (<see cref="PartsNamed"/>): every name's of a whole link; of a link made again, each of a part of a file it
        /// touched and each whose reads <paramref name="reached"/> holds: a step each, whatever else the tree holds.
        /// </summary>
        /// <param name="reached">The owners whose reads hold a key a change altered since the link this is made from.</param>
        private void Parts(HashSet<OutputOwner> reached)
        {
            if (_previous is null)
            {
                foreach (var name in AllDeclarations.Where(declaration => declaration.Node.Part).Select(declaration => declaration.Node.Qualified).Distinct().Where(name => IsNamed(name.Whole())).ToList())
                {
                    Pass(new OutputOwner(OutputOwner.Parts, name.Whole()));
                }

                return;
            }

            var owners = reached.Where(owner => owner.Pass == OutputOwner.Parts).ToHashSet();
            owners.UnionWith(_tablesChanged
                .SelectMany(change => (change.Was?.Declarations ?? []).Concat(change.Now?.Declarations ?? []))
                .Where(declaration => declaration.Node.Part)
                .Select(declaration => declaration.Node.Qualified.Whole())
                .Where(IsNamed)
                .Concat(_part?.NamesCome ?? [])
                .Select(name => new OutputOwner(OutputOwner.Parts, name)));

            foreach (var owner in owners)
            {
                Pass(owner);
            }
        }

        /// <summary>
        /// Each <c>partOf</c> edge of the parts of the qualified name <paramref name="name"/>: from the id of each - of those of
        /// one id, the first in the files' order - to the first of their ids in ordinal order. It reads the name's parts
        /// (<see cref="Read.Parted"/>). The line of a part, which no key holds, is read by none: a part's file changed makes
        /// again the pass of the part's own name.
        /// </summary>
        private void PartsNamed(QualifiedName name)
        {
            Touch(Read.Parted, name);

            var byId = new Dictionary<QualifiedName, Declaration>();

            foreach (var part in Work.Each(_tables.Parted[name]).OrderBy(part => part.File.Path, StringComparer.Ordinal))
            {
                byId.TryAdd(part.Id, part);
            }

            var ids = byId.Keys.Order(ByText).ToList();

            foreach (var part in ids.Skip(1).Select(id => byId[id]))
            {
                _making!.Edge(new CodeEdge(part.Text, byId[ids[0]].Text, CodeEdgeKinds.PartOf, part.Node.Start, CodeConfidences.Exact));
            }
        }

        /// <summary>
        /// The keys' join of the documents. A key of a document a reader binds to a type (<see cref="ExtractBinding"/>) - a generic deserialize
        /// call's type argument, given in the same member what the code reads there - gains a <c>uses</c> edge from the member of
        /// that type its path comes to: its first place below where the type is bound a value of the type named as a naming
        /// policy the repository declares writes the place's name (<c>codebaseGraph.keyNaming</c>), each next one a value of the
        /// type the one before is declared with, as far as the path and the repository's types go - the member that holds what the
        /// key holds, as sure as the type and the read were found; and where the document repeats what holds the key by a reference
        /// of its own - a mapping merged by an alias - the member each place that refers to it comes to too. No member of any other
        /// type is joined to a key, for what binds a
        /// document is what reads it, never a name alone. A reader that binds none of what it reads - it reads the document as
        /// text, as a tree of nodes, by a call that names no type - says nothing of which of its keys its code reads: a
        /// <c>uses</c> of <see cref="CodeConfidences.Doubted"/> from it to the document's keys - to the one, or to the set of them
        /// (<see cref="CodeCandidateSet"/>) - a doubt at the code that reads, which a change of any of them meets. Each node that
        /// reads is a part of its own (<see cref="OutputOwner.Documents"/>), made under what it reads (<see cref="DocumentsOf"/>):
        /// every one of a whole link, whose files' joins are all made; of a link made again, each whose reads a file's join made
        /// again gave or gave before (<see cref="Given"/>), each whose read binds by a reference found again, and each whose
        /// reads <paramref name="reached"/> holds - a step each, whatever else the tree holds. A key of an assembly's metadata is
        /// joined to the strings of its name by each file's pass of its own (<see cref="KeysOf"/>).
        /// </summary>
        /// <param name="reached">The owners whose reads hold a key a change altered since the link this is made from.</param>
        private void Documents(HashSet<OutputOwner> reached)
        {
            var owners = reached.Where(owner => owner.Pass == OutputOwner.Documents).ToHashSet();
            owners.UnionWith(_readsGiven.Select(from => new OutputOwner(OutputOwner.Documents, from)));

            // What a read binds is what the reference at its binding found: of a file whose references were found again, each
            // node whose read binds is joined again.
            foreach (var path in _foundMade.Keys)
            {
                if (_joinBound!.TryGetValue(path, out var given))
                {
                    owners.UnionWith(given.Bound.Select(read => new OutputOwner(OutputOwner.Documents, read.From)));
                }
            }

            foreach (var owner in owners)
            {
                Pass(owner);
            }
        }

        /// <summary>
        /// The keys' join of the strings of <paramref name="file"/>: each string equal to the name of a key of an assembly's
        /// metadata (<see cref="LinkTables.Keys"/>) - one a project declares, which the assembly's code reads by its name - is
        /// joined to each key of that name a project above the file declares, the first of its id (<see cref="FirstOfItsId"/>),
        /// at <see cref="CodeConfidences.Candidates"/>, for nothing else says the string reads it: from the node whose code holds
        /// the string, the file's own where none does, an edge to the key, or to the set of them where several projects above the
        /// file give one of the name. A key its file keeps to itself - an MSBuild project's own property - joins none. Each
        /// string's name is read by its key (<see cref="Read.Keys"/>), so a key come, gone or changed joins again the strings of
        /// its name alone.
        /// </summary>
        private void KeysOf(CodeGraphFile file)
        {
            static bool Below(string path, string folder) => folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.Ordinal);

            foreach (var literal in file.Extract?.Literals ?? [])
            {
                Touch(Read.Keys, literal.Value);

                if (Distinct(_tables.Keys[literal.Value].Where(key => Below(file.Path, CodeGraphIds.DirectoryOf(key.File.Path)) && FirstOfItsId(key))) is not { Count: > 0 } held)
                {
                    continue;
                }

                var to = SetOf(CodeEdgeKinds.Uses, held) is { } set ? Held(set) : held[0].Text;

                foreach (var place in literal.Places)
                {
                    _making!.Edge(new CodeEdge(place.Node is { } node ? IdOf(node) : FileIdOf(file.Path), to, CodeEdgeKinds.Uses, place.Line, CodeConfidences.Candidates));
                }
            }
        }

        /// <summary>
        /// Whether <paramref name="key"/> is the first key of its id the tree lets its files see (<see cref="IsKey"/>), the files
        /// in their paths' order and each file's in its order: of several keys of one id the keys' join links the first alone.
        /// What it reads, the declarations of the id, is read by its key (<see cref="Read.Id"/>).
        /// </summary>
        private bool FirstOfItsId(Declaration key)
        {
            Touch(Read.Id, key.Id);
            return ReferenceEquals(_tables.Ids[key.Id].FirstOrDefault(declaration => IsKey(declaration.Node, declaration.FileOnly)), key);
        }

        /// <summary>
        /// The keys' join of what the node <paramref name="from"/> reads (<see cref="Documents"/>), of the reads the joins of
        /// <paramref name="readers"/> gave of it, the files in their paths' order: each read that binds a document to a type,
        /// each key to the member of the type it comes to - a document once, by the first read that binds it; each other read
        /// of one, a doubt at the code that reads. A document is a file that holds a key the files of the tree may see, the
        /// first of its id (<see cref="FirstOfItsId"/>), read by the file's own key (<see cref="Read.Document"/>); the files a read
        /// reaches, the one it names or those of the set it names, found by the join's lookups, each read by its key
        /// (<see cref="CodeFileJoin.FilesOf"/>) - a set's documents once in the link, however many reads of however many nodes
        /// name it (<see cref="_setDocuments"/>), so a node goes through the documents a set holds and never each of its files.
        /// </summary>
        private void DocumentsOf(string from, ImmutableSortedSet<string> readers)
        {
            var files = new Dictionary<string, IReadOnlyList<(string Path, IReadOnlyList<Declaration> Keys)>>(StringComparer.Ordinal);

            // The documents of what a read names: those of the set it names, else the file it names where that is one.
            IReadOnlyList<(string Path, IReadOnlyList<Declaration> Keys)> DocumentsRead(string id)
            {
                if (Output.FileSet(id) is { } set)
                {
                    return Cached(_setDocuments, id, () => DocumentsAmong(_join!.FilesOf(set, (lookup, key) => Touch(ReadOf(lookup), key))));
                }

                if (CodeGraphIds.PathOf(id) is not { } path)
                {
                    return [];
                }

                return files.TryGetValue(path, out var known) ? known : files[path] = DocumentsAmong([path]);
            }

            var given = readers.Select(path => _joinBound!.TryGetValue(path, out var each) ? each : throw new InvalidOperationException($"the files' join kept no reads of {path}")).ToList();
            var bound = new HashSet<string>(StringComparer.Ordinal);
            var linked = Linked(from).Text;

            foreach (var read in given.SelectMany(each => each.Bound).Where(read => string.Equals(read.From, from, StringComparison.Ordinal)))
            {
                var (types, sure) = BoundTypes(read.Reader, read.Binds.Reference);

                if (types.Count == 0)
                {
                    continue;
                }

                var members = new BoundMembers(this, types);

                foreach (var (path, keys) in read.Read.SelectMany(DocumentsRead))
                {
                    if (bound.Add(path))
                    {
                        Bind(members, keys[0].File, read.Binds.Under, CodeConfidences.Weaker(sure, read.Confidence));
                    }
                }
            }

            // What reads a document and binds none of it: a doubt at that code, of every key the document holds.
            var doubted = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var edge in given.SelectMany(each => each.Reads).Where(edge => string.Equals(edge.From, from, StringComparison.Ordinal)))
            {
                foreach (var (path, keys) in DocumentsRead(edge.To))
                {
                    if (bound.Contains(path))
                    {
                        continue;
                    }

                    if (!doubted.TryGetValue(path, out var to))
                    {
                        doubted[path] = to = SetOf(CodeEdgeKinds.Uses, keys) is { } set ? Held(set) : keys[0].Text;
                    }

                    _making!.Edge(new CodeEdge(linked, to, CodeEdgeKinds.Uses, edge.Line, CodeConfidences.Doubted));
                }
            }
        }

        /// <summary>
        /// The documents among <paramref name="paths"/>, in their order: each path whose file holds a key the tree lets its files
        /// see, with its keys, the first of each id (<see cref="FirstOfItsId"/>) - none of a file that holds none - each file read by
        /// its own key (<see cref="Read.Document"/>).
        /// </summary>
        private List<(string Path, IReadOnlyList<Declaration> Keys)> DocumentsAmong(IEnumerable<string> paths)
        {
            var documents = new List<(string Path, IReadOnlyList<Declaration> Keys)>();

            foreach (var path in paths)
            {
                Touch(Read.Document, path);

                if (_byPath.TryGetValue(path, out var file) && Work.Each(TablesOf(file).DocumentKeys ?? []).Where(FirstOfItsId).ToList() is { Count: > 0 } keys)
                {
                    documents.Add((path, keys));
                }
            }

            return documents;
        }

        /// <summary>
        /// Joins each key of <paramref name="document"/>, which a read binds to the types <paramref name="members"/> steps
        /// through below the key path <paramref name="under"/>, to the member each place it is read at comes to: a <c>uses</c>
        /// edge from each member that holds what the key holds, as sure as <paramref name="sure"/> - the type's finding and the
        /// read's - and several members leave it. A key is read where it is written and, where the document repeats what holds
        /// it by a reference of its own - a mapping merged by an alias, an alias of a node - at each place that refers to it:
        /// so the document is gone through from where the type is bound, each node with the place of the type it is read at, and
        /// what a node refers to read at that node's place too; each node at each place once, so a mapping a thousand others
        /// merge is gone through once for each place of the type they are read at, never once for each of them.
        /// </summary>
        private void Bind(BoundMembers members, CodeGraphFile document, string? under, string sure)
        {
            var (top, children, refers) = Shaped(document);
            List<string?> at = under is null ? [] : [.. CodeKeyPaths.Names(under)];

            // The place a node stands at: a key's path, or a section's past its file's own (CodeKeyPaths.OfNode); none of no path.
            IEnumerable<string?> Places(Declaration node) => CodeKeyPaths.OfNode(node.Node, document.Path) is { } path ? CodeKeyPaths.Names(path) : [];

            // The nodes the type is bound at: the document's top, or each node whose path is the one it is bound under.
            IEnumerable<QualifiedName?> starts = under is null
                ? [null]
                : TablesOf(document).Owners.Values.DistinctBy(node => node.Id).Where(node => CodeKeyPaths.OfNode(node.Node, document.Path) is not null && Places(node).SequenceEqual(at, StringComparer.Ordinal)).Select(node => (QualifiedName?)node.Node.Id);

            var seen = new HashSet<(QualifiedName? Node, int Place)>();
            var joined = new HashSet<(string Member, string Key)>();
            var pending = new Stack<(QualifiedName? Node, int Place, IReadOnlyList<Declaration> Holding)>();

            foreach (var start in starts)
            {
                pending.Push((start, 0, []));
            }

            while (pending.Count > 0)
            {
                Work.Step();
                var (node, place, holding) = pending.Pop();

                if (!seen.Add((node, place)))
                {
                    continue;
                }

                foreach (var child in node is { } parent ? children.GetValueOrDefault(parent) ?? [] : top)
                {
                    // Past a place no type says, a node is held by what holds the place before it, as an item by its list's member.
                    // A node of no path - a value the document holds as no key - is at the place what holds it is.
                    var (next, held) = CodeKeyPaths.OfNode(child.Node, document.Path) is null ? (place, (IReadOnlyList<Declaration>)[]) : members.Step(place, Places(child).LastOrDefault());
                    var holds = held.Count > 0 ? held : holding;

                    if (child.Node.SubKind == CodeSubKinds.Key)
                    {
                        var confidence = CodeConfidences.Weaker(sure, holds.Count > 1 ? CodeConfidences.Candidates : CodeConfidences.Exact);

                        // The member's line is its file's to say: read under that file's key, as every pass reads a line.
                        foreach (var member in holds.Where(member => joined.Add((member.Text, child.Text))))
                        {
                            _making!.Edge(new CodeEdge(member.Text, child.Text, CodeEdgeKinds.Uses, StartOf(member), confidence));
                        }
                    }

                    pending.Push((child.Node.Id, next, holds));
                }

                // What the node refers to is read where the node is.
                foreach (var target in node is { } referrer ? refers.GetValueOrDefault(referrer) ?? [] : [])
                {
                    pending.Push((target, place, holding));
                }
            }
        }

        /// <summary>
        /// The shape of <paramref name="document"/> as a read goes through it (<see cref="Bind"/>): the nodes at its top, the
        /// nodes each node holds, and the nodes of its own each refers to (<see cref="CodeQualifierKinds.Own"/>), found once for
        /// the document however many reads bind it.
        /// </summary>
        private (List<Declaration> Top, Dictionary<QualifiedName, List<Declaration>> Children, Dictionary<QualifiedName, List<QualifiedName>> Refers) Shaped(CodeGraphFile document)
        {
            if (_shapes.TryGetValue(document, out var known))
            {
                return known;
            }

            var own = TablesOf(document).Owners;
            var top = new List<Declaration>();
            var children = new Dictionary<QualifiedName, List<Declaration>>();
            var refers = new Dictionary<QualifiedName, List<QualifiedName>>();

            foreach (var node in own.Values.DistinctBy(node => node.Id))
            {
                Work.Step();

                if (node.Node.Parent is { } parent && own.ContainsKey(parent))
                {
                    Add(children, parent, node);
                }
                else
                {
                    top.Add(node);
                }
            }

            foreach (var reference in document.Extract?.References ?? [])
            {
                if (reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } target } && own.ContainsKey(reference.From) && own.ContainsKey(target))
                {
                    Add(refers, reference.From, target);
                }
            }

            return _shapes[document] = (top, children, refers);
        }

        /// <summary>
        /// The types the reference at <paramref name="at"/> of <paramref name="file"/> - a read's binding - was found to name, and
        /// how sure: none where it found none of the repository's, or found them by a name alone, which binds nothing.
        /// </summary>
        private (IReadOnlyList<Declaration> Types, string Sure) BoundTypes(CodeGraphFile file, int at)
        {
            if (FindingAt(file.Path, at) is not { } finding)
            {
                return ([], CodeConfidences.Exact);
            }

            var types = new List<Declaration>();
            var sure = CodeConfidences.Exact;

            foreach (var edge in finding.Edges.Where(edge => edge.Kind == CodeEdgeKinds.References && edge.Confidence != CodeConfidences.Doubted))
            {
                IReadOnlyList<string> named = finding.Sets.FirstOrDefault(held => held.Id == edge.To) is { } set ? set.Members : [edge.To];
                types.AddRange(named.SelectMany(id => _tables.Ids.TryGetValue(QualifiedName.Of(id), out var parts) ? parts.Take(1) : []).Where(type => type.Node.Kind == CodeNodeKinds.Type));
                sure = CodeConfidences.Weaker(sure, edge.Confidence);
            }

            return (Distinct(types), sure);
        }

        /// <summary>
        /// The members a bound document's key paths come to, from the types a read binds it to: each place a step from the place
        /// before it - a name to the values of the types before named so by a declared naming policy (<see cref="MemberNames"/>),
        /// and on to the types those are declared with; an item, which is a value of what the member before holds, to none past
        /// that member - each step from a place made once, on a trie of the places, so a path of n places is n steps whatever
        /// other paths share them.
        /// </summary>
        private sealed class BoundMembers(Linking linking, IReadOnlyList<Declaration> types)
        {
            private readonly List<(IReadOnlyList<Declaration> Types, IReadOnlyList<Declaration> Members)> _places = [(types, [])];
            private readonly Dictionary<(int From, string? Name), int> _next = [];

            /// <summary>
            /// The place a key's place named <paramref name="name"/> - an item's none - comes to from the place <paramref name="from"/>,
            /// and the members that hold what is at it; a place no type says stays where it is, holding none.
            /// </summary>
            public (int Place, IReadOnlyList<Declaration> Members) Step(int from, string? name)
            {
                if (_places[from].Types.Count == 0)
                {
                    return (from, []);
                }

                if (!_next.TryGetValue((from, name), out var at))
                {
                    var (placeTypes, placeMembers) = _places[from];

                    // An item is a value of what the member before holds, whose type no path says: no member past that one.
                    _places.Add(name is null ? ([], placeMembers) : linking.BoundStep(placeTypes, name));
                    at = _next[(from, name)] = _places.Count - 1;
                }

                return (at, _places[at].Members);
            }
        }

        /// <summary>
        /// The values of <paramref name="types"/> a key's place <paramref name="name"/> names as the declared naming policies write
        /// it - a field or a property of the type or its bases a deserializer sets, none it holds alone - and the repository's
        /// types they are declared with, none found by a name alone.
        /// </summary>
        private (IReadOnlyList<Declaration> Types, IReadOnlyList<Declaration> Members) BoundStep(IReadOnlyList<Declaration> types, string name)
        {
            static bool Set(Declaration member)
                => IsValue(member) && !CodeSubKinds.IsData(member.Node.SubKind)
                    && !(member.Node.Modifiers ?? []).Any(modifier => modifier is CodeModifiers.Static or CodeModifiers.Constant);

            var members = Distinct(MemberNames(name).SelectMany(member => InTypes(types, member, Set, withSelf: true)));

            var valued = members.Where(member => member.Node.ValueType is not null)
                .Select(member => Containers(member, member.Node.ValueType!))
                .Where(found => !found.Unbound)
                .SelectMany(found => found.Found.Where(container => container.Node.Kind == CodeNodeKinds.Type));

            return (Distinct(valued), members);
        }

        /// <summary>Holds <paramref name="set"/> (<see cref="Hold"/>), and gives its id.</summary>
        private string Held(CodeCandidateSet set)
        {
            Hold(set);
            return set.Id;
        }

        /// <summary>
        /// The names of the members a key's place <paramref name="segment"/> is as the naming policies the repository
        /// declares write them: the segment itself under <c>exact</c>, and under each of the others the member's name the
        /// policy's shape of the segment gives - <c>calling_convention</c>, <c>calling-convention</c> and
        /// <c>callingConvention</c> each the member <c>CallingConvention</c>, <c>timeout</c> under any of them
        /// <c>Timeout</c>. A policy takes only a segment shaped as it writes one: a camelCase one has no separator and
        /// begins lower-case; a snake_case one is lower-case words and digits joined by underscores, a kebab-case one by
        /// dashes - one word alone among them, <c>s3_bucket</c> <c>S3Bucket</c>.
        /// </summary>
        private IEnumerable<string> MemberNames(string segment)
        {
            if (segment.Length == 0)
            {
                return [];
            }

            static bool Words(string text, char separator)
                => text.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == separator) && char.IsAsciiLetterLower(text[0]);

            var names = new HashSet<string>(StringComparer.Ordinal);

            foreach (var naming in _keyNaming)
            {
                var words = naming switch
                {
                    CodebaseGraphShape.Exact => null,
                    CodebaseGraphShape.SnakeCase when Words(segment, '_') => segment.Split('_', StringSplitOptions.RemoveEmptyEntries),
                    CodebaseGraphShape.KebabCase when Words(segment, '-') => segment.Split('-', StringSplitOptions.RemoveEmptyEntries),
                    CodebaseGraphShape.CamelCase when segment.IndexOfAny(['_', '-']) < 0 && char.IsLower(segment[0]) => [segment],
                    _ => [],
                };

                if (words is null)
                {
                    names.Add(segment);
                }
                else if (words.Length > 0)
                {
                    names.Add(string.Concat(words.Select(word => string.Create(CultureInfo.InvariantCulture, $"{char.ToUpperInvariant(word[0])}{word[1..]}"))));
                }
            }

            return names;
        }

        /// <summary>
        /// The types <paramref name="from"/> is declared in, or is: the one what holds it reaches - else, where what holds it
        /// reaches none, every type whose scope it is declared in, as a member defined outside its type's body is; else what a
        /// member declared to extend one extends (<see cref="ExtractNode.Extends"/>, <see cref="Extended"/>), as a prototype
        /// assignment's member does, as its own file names it - each type of that name, else the constructor function it finds;
        /// else, where it is a constructor function another file writes the prototype of (<see cref="Constructs"/>), itself; none
        /// where neither is. Several are every one of them, never the first of them.
        /// </summary>
        private IReadOnlyList<Declaration> EnclosingTypes(Declaration from)
        {
            var at = from;
            var seen = new HashSet<QualifiedName>();

            while (at.Node.Kind != CodeNodeKinds.Type)
            {
                if (at.Node.Parent is not { } parent || !seen.Add(parent) || !TablesOf(from.File).Owners.TryGetValue(parent, out var holder))
                {
                    if (from.ScopeKey is { } key && Distinct(ContainersOf(key.Name).Where(container => container.Node.Kind == CodeNodeKinds.Type && KeyOf(container.File, container.Node.Qualified) == key)) is { Count: > 0 } scoped)
                    {
                        return scoped;
                    }

                    // A constructor function another file writes the prototype of is the type its own body's this is.
                    return from.Node.Extends is not null ? Extended(from) : Constructs(from) ? [from] : [];
                }

                at = holder;
            }

            return [at];
        }

        /// <summary>
        /// What <c>this</c> is where <paramref name="from"/> is written: the types it is declared in or extends
        /// (<see cref="EnclosingTypes"/>); else, where it declares none - a template's own code - the declarations that name its
        /// file their template, whose members a template's own names are.
        /// </summary>
        private IReadOnlyList<Declaration> Selves(Declaration from)
        {
            if (EnclosingTypes(from) is { Count: > 0 } enclosing)
            {
                return enclosing;
            }

            Touch(Read.Templates, from.File.Path);
            return _tables.Templates[from.File.Path];
        }

        /// <summary>
        /// What <c>this</c> - <paramref name="selves"/>, what it is where <paramref name="from"/> is written - and the names
        /// <paramref name="written"/> after it come to: a value of the types and the constructor functions it is - with each
        /// one's bases - by the first name, each next one a value of the type the one before is declared with, as a chain's
        /// names are (<see cref="Step"/>); what this is where no name is written; none where this is nothing the repository
        /// declares, or where what it has come to declares no value of a name it steps - a member the code adds at run time, or
        /// one a base the repository does not hold gives, which nothing it holds declares - so what is reached through the chain
        /// is bound by its name alone, as where no type is said, and never by nothing.
        /// </summary>
        private Chained OfThis(Declaration from, IReadOnlyList<Declaration> selves, string? written)
        {
            if (selves.Count == 0)
            {
                return Chained.None;
            }

            var state = new Chained(ChainedKind.Types, selves, null);

            foreach (var name in written?.Split('.') ?? [])
            {
                state = Step(from, state, name);

                if (state.Kind == ChainedKind.Empty)
                {
                    return Chained.None;
                }
            }

            return state;
        }

        /// <summary>Says that the finding under way read the key <paramref name="text"/> of <paramref name="kind"/>.</summary>
        private void Touch(Read kind, string text) => _reads?.Keys.Add(_keys.Of((int)kind, text));

        private void Touch(Read kind, QualifiedName name) => _reads?.Keys.Add(_keys.Of((int)kind, name));

        private void Touch(Read kind, ScopeKey scope) => _reads?.Keys.Add(_keys.Of((int)kind, scope));

        // What a finding reads of the tree, each through the one way it is read, which says the key it read: no index is
        // looked in otherwise while a reference is found - only where a whole link derives its edges after, once.

        /// <summary>
        /// Whether the code of <paramref name="from"/> names what <paramref name="to"/> declares by a name alone: a file of its
        /// own language, or of one its implementation or that one's says they share names with
        /// (<see cref="ICodeGraphExtractor.SharesNamesWith"/>) - never a name of another language, which other code names.
        /// </summary>
        private static bool SharesNames(CodeGraphFile from, CodeGraphFile to)
            => from.Language == to.Language || (from.Language is { } language && to.Language is { } other && NamingLanguages(language).Contains(other, StringComparer.Ordinal));

        /// <summary>Whether both are projects of one kind, by their ids: one a file of code declares of itself, as a file-based app's does, names a project file's as another project file names it.</summary>
        private static bool AreOfOneKind(Declaration from, Declaration to)
            => from.Node.Kind == CodeNodeKinds.Project && to.Node.Kind == CodeNodeKinds.Project && CodebaseAffectedIndex.LanguageOf(from.Id.Whole()) == CodebaseAffectedIndex.LanguageOf(to.Id.Whole());

        /// <summary>The declarations named <paramref name="name"/> that any file can see, and those <paramref name="file"/>'s closed scopes keep to it.</summary>
        private IEnumerable<Declaration> RepositoryNamed(CodeGraphFile file, string name)
        {
            Touch(Read.Name, name);

            return _tables.Named[name].Concat(TablesOf(file).Kept is { } own && own.TryGetValue(name, out var kept) ? kept : []);
        }

        /// <summary>
        /// The declarations any file sees whose reading compares their names by a fold and takes <paramref name="name"/> for theirs
        /// (<see cref="LinkTables.Folded"/>, <see cref="NameCase.Same"/>): looked up by what every fold makes of it alike, which
        /// is the key read, and each compared by its own reading's rule.
        /// </summary>
        private IEnumerable<Declaration> FoldedNamed(string name)
        {
            return FoldedKeyed(NameCase.Key(name)).Where(declaration => Folding(declaration.File)?.Same(declaration.Node.Name, name) == true);
        }

        /// <summary>The declarations any file sees of the names every fold makes <paramref name="key"/> of: the one place that index is looked in, under the key read.</summary>
        private IReadOnlyList<Declaration> FoldedKeyed(string key)
        {
            Touch(Read.Folded, key);
            return _tables.Folded[key];
        }

        /// <summary>The members named <paramref name="name"/> declared to extend a type.</summary>
        private IReadOnlyList<Declaration> ExtensionsNamed(string name)
        {
            Touch(Read.Name, name);
            return _tables.Extensions[name];
        }

        /// <summary>What the scope <paramref name="key"/> declares named <paramref name="name"/>.</summary>
        private IReadOnlyList<Declaration> ScopeNamed(ScopeKey key, string name)
        {
            Touch(Read.Name, name);
            return _tables.ScopeNamed[(key, name)];
        }

        /// <summary>
        /// What the scope <paramref name="key"/> - none, the top of no scope - declares of a name <paramref name="file"/>'s language takes
        /// for <paramref name="name"/> by a fold, where its code is bound by its declarations (<see cref="FileExtract.ByDeclaration"/>):
        /// the declarations of each such name parted by their scopes once, whatever asks.
        /// </summary>
        private IEnumerable<Declaration> ScopeFolded(CodeGraphFile file, ScopeKey? key, string name)
        {
            if (file.Extract is not { ByDeclaration: true } || Folding(file) is not { } names)
            {
                return [];
            }

            var spelled = Cached(_foldedInScope, (file.Language!, NameCase.Key(name)), () =>
            {
                var parted = new Dictionary<(ScopeKey? Scope, string Name), List<Declaration>>();

                foreach (var declaration in FoldedKeyed(NameCase.Key(name)).Where(declaration => declaration.File.Language == file.Language))
                {
                    Work.Step();
                    var at = (declaration.ScopeKey, names.Fold(declaration.Node.Name));

                    if (!parted.TryGetValue(at, out var held))
                    {
                        parted[at] = held = [];
                    }

                    held.Add(declaration);
                }

                return (IReadOnlyDictionary<(ScopeKey? Scope, string Name), List<Declaration>>)parted;
            });

            return spelled.TryGetValue((key, names.Fold(name)), out var found) ? found.Where(declaration => declaration.Node.Name != name) : [];
        }

        /// <summary>The declarations at the top of the file at <paramref name="path"/> - in no node and no scope - named <paramref name="name"/>.</summary>
        private IReadOnlyList<Declaration> TopNamed(string path, string name)
        {
            Touch(Read.Name, name);
            return _tables.Files[path].Top.TryGetValue(name, out var named) ? named : [];
        }

        /// <summary>Whether the scope <paramref name="key"/> is placed, and the scope it is declared in, where it is: none at the top.</summary>
        private bool ParentOf(ScopeKey key, out ScopeKey? parent)
        {
            _reads?.Keys.Add(_keys.Of(key));

            // The first a file says, the files in their paths' order.
            if (_tables.Parents.TryGetValue(key, out var said))
            {
                parent = said[0].Parent;
                return true;
            }

            parent = null;
            return false;
        }

        /// <summary>
        /// The types and scopes of the qualified name <paramref name="qualified"/>, held as the name the extract holds and
        /// compared by the text it writes.
        /// </summary>
        private IReadOnlyList<Declaration> ContainersOf(QualifiedName qualified)
        {
            Touch(Read.Qualified, qualified);
            return _tables.Containers[qualified];
        }

        /// <summary>The ids, each once, of the types and scopes of the qualified name <paramref name="qualified"/> that <paramref name="file"/> sees: what is asked of them where nothing else they hold is, under a key of its own (<see cref="Read.QualifiedIds"/>).</summary>
        private IEnumerable<QualifiedName> IdsNamed(CodeGraphFile file, QualifiedName qualified)
        {
            Touch(Read.QualifiedIds, qualified);
            return _tables.Containers[qualified].Where(container => Sees(file, container)).Select(container => container.Id).Distinct();
        }

        /// <summary>The declarations with a body of the qualified name <paramref name="qualified"/> (<see cref="LinkTables.Defined"/>).</summary>
        private IReadOnlyList<Declaration> DefinedAs(QualifiedName qualified)
        {
            Touch(Read.Defined, qualified);
            return _tables.Defined[qualified];
        }

        /// <summary>The qualified names of every type and scope that end with the run of a name's characters <paramref name="trailing"/>.</summary>
        private IReadOnlyList<QualifiedName> QualifiedEnding(string trailing)
        {
            Touch(Read.Trailing, trailing);
            return _tables.Trailing[trailing];
        }

        /// <summary>The parts of the declaration <paramref name="id"/>: a type of several, one for each file.</summary>
        private IReadOnlyList<Declaration> PartsOf(QualifiedName id)
        {
            Touch(Read.Id, id);
            return _tables.Ids[id];
        }

        /// <summary>The id of the node of the file at <paramref name="path"/>, a file of the tree: the one text every edge names it by.</summary>
        private string FileIdOf(string path) => _tables.Files[path].Id.Text;

        /// <summary>Whether <paramref name="path"/> is a file of the tree.</summary>
        private bool IsFile(string path)
        {
            Touch(Read.Path, path);
            return _byPath.ContainsKey(path);
        }

        /// <summary>
        /// The address roots of every file that match <paramref name="address"/>, in no order: the whole roots that are it, and every
        /// prefix root it begins with - found a step a character of it (<see cref="LinkTables.PrefixRoots"/>), never by every root.
        /// </summary>
        private IEnumerable<AddressRoot> RootsOf(string address)
        {
            Touch(Read.Roots, string.Empty);

            return (_tables.WholeRoots.TryGetValue(address, out var whole) ? whole : [])
                .Concat(_tables.PrefixRoots.Along(AddressRoot.Characters(address), AddressRoot.Ended).Select(key => _tables.PrefixRootOf[key]));
        }

        /// <summary>The local roots of the files of <paramref name="directory"/> that match <paramref name="address"/>, in no order, as <see cref="RootsOf"/> finds every file's: read by the directory they are over (<see cref="MappedOver"/>), which who asks has read.</summary>
        private IEnumerable<AddressRoot> LocalRootsOf(string directory, string address)
            => (_tables.LocalWholeRoots.TryGetValue((directory, address), out var whole) ? whole : [])
                .Concat(_tables.LocalPrefixRoots.Along([AddressRoot.Over(directory), .. AddressRoot.Characters(address)], AddressRoot.Ended).Select(key => _tables.PrefixRootOf[key]));

        /// <summary>
        /// The files an address names by <paramref name="matching"/>, roots that match it - every file's, or one page's: what the
        /// first of them, in their order (<see cref="AddressRoot.ByOrder"/>), that names it by a file of the tree gives it
        /// (<see cref="AddressRoot.FilesOf"/>), a root that leaves the address to a <c>package.json</c> the tree holds
        /// (<see cref="AddressRoot.Nested"/>) passed over. That is one file, but where it is one of those the address may be
        /// (<see cref="AddressRoot.Either"/>): then each the root gives, and what each such root of its file and group gives beside
        /// it (<see cref="AddressRoot.Group"/>) - a later group of them tried only where no root of an earlier one named a file. Each path
        /// tried is read whether the tree holds it or not, so a file come where
        /// one was missing is found by a link made again. The one rule of which file an address names, however
        /// the address is read: an address import's (<see cref="Addressed"/>), a name a page maps (<see cref="NamedLocally"/>) and a
        /// reference's read from a file's own address (<see cref="FromOwn"/>) alike.
        /// </summary>
        /// <param name="matching">The roots that match the address: the whole roots that are it, and each prefix root it begins with.</param>
        /// <param name="address">The address: made where a prefix root asks what follows its prefix, and only then.</param>
        /// <param name="typescript">Whether TypeScript's code imports it (<see cref="ExtractImport.TypeScript"/>).</param>
        private IReadOnlyList<string> Named(IEnumerable<AddressRoot> matching, Func<string> address, bool typescript)
        {
            var named = new List<string>();
            AddressRoot? taken = null;

            foreach (var root in Work.Each(matching).Order(AddressRoot.ByOrder))
            {
                // Beside one that is one of several, those of its file and group alone, which stand together in the order.
                if (taken is not null && !(root.Either && root.Path == taken.Path && root.Prefix == taken.Prefix && root.Group == taken.Group))
                {
                    break;
                }

                if (root.Nested(address) is { } nested && IsFile(nested))
                {
                    continue;
                }

                foreach (var tried in root.FilesOf(address, typescript))
                {
                    if (tried.FirstOrDefault(file => file is not null && IsFile(file)) is not { } file)
                    {
                        continue;
                    }

                    if (!root.Either)
                    {
                        return [file];
                    }

                    named.Add(file);
                    taken = root;
                }
            }

            return [.. named.Distinct(StringComparer.Ordinal)];
        }

        /// <summary>
        /// The files the address <paramref name="address"/> names as the file at <paramref name="path"/> imports it
        /// (<see cref="CodeImportForms.Address"/>): by the local roots of the pages over it (<see cref="NamedLocally"/>), and where those
        /// name none by the roots of every file that match it (<see cref="RootsOf"/>), as <see cref="Named"/> names them.
        /// </summary>
        private IReadOnlyList<string> Addressed(string path, string address, bool typescript)
            => NamedLocally(path, MappedOver(CodeGraphIds.DirectoryOf(path)), address, typescript) is { Count: > 0 } local ? local : Named(RootsOf(address), () => address, typescript);

        /// <summary>
        /// The files the address <paramref name="address"/> names as the file at <paramref name="path"/> imports it by the local roots of
        /// the files in whose directories it is (<see cref="ExtractAddressRoot.Local"/>), which are pages with an import map: those of the
        /// nearest directory's that name one. A page's own code asks its own page's map, which alone the browser loads it by, and only where
        /// that names no file those beside it; any other file may be loaded by each page of the folder, so what each of them names it is
        /// a candidate. The directories are <paramref name="over"/>'s, which its caller read, and a name is looked for among the roots
        /// of each alone (<see cref="LocalRootsOf"/>).
        /// </summary>
        /// <param name="path">The importing file's path, from the tree's root.</param>
        /// <param name="over">What maps names over the importing file's directory (<see cref="MappedOver"/>), read by the caller.</param>
        /// <param name="address">The address, as the code writes it.</param>
        /// <param name="typescript">Whether TypeScript's code imports it (<see cref="ExtractImport.TypeScript"/>).</param>
        private IReadOnlyList<string> NamedLocally(string path, MappingsOver over, string address, bool typescript)
        {
            foreach (var directory in over.LocalRoots)
            {
                var pages = LocalRootsOf(directory, address).GroupBy(root => root.Path, StringComparer.Ordinal).ToList();

                if (pages.Find(page => page.Key == path) is { } own && Named(own, () => address, typescript) is { Count: > 0 } mapped)
                {
                    return mapped;
                }

                if (pages.SelectMany(page => Named(page, () => address, typescript)).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } files)
                {
                    return files;
                }
            }

            return [];
        }

        /// <summary>
        /// The files <paramref name="name"/> names as the file at <paramref name="path"/> imports it by what maps names over it
        /// (<see cref="CodeImportForms.Mapped"/>): those the local roots the name matches as it is written name - a page's import
        /// map's, by which the browser loads it whatever a project says (<see cref="NamedLocally"/>) -
        /// else, of the projects it is in the directory of, the first file of the tree that their path mappings give the name
        /// (<see cref="PathMappings.FilesOf"/>), the nearest project's before those of one above it
        /// (<see cref="MappedOver"/>) - and to TypeScript's code the mappings' first and the map's where they name none, as
        /// TypeScript, which knows no import map, asks them. Each path they give is read whether the tree holds it or not, so a file come where one was
        /// missing is found by a link made again; and where the tree stands is read where a place is the machine's path.
        /// </summary>
        /// <param name="path">The importing file's path, from the tree's root.</param>
        /// <param name="name">The name, as the code writes it.</param>
        /// <param name="typescript">Whether TypeScript's code writes it (<see cref="ExtractImport.TypeScript"/>).</param>
        private IReadOnlyList<string> Mapped(string path, string name, bool typescript)
            => MappedBy(path, MappedOver(CodeGraphIds.DirectoryOf(path)), name, typescript);

        /// <summary>
        /// What <see cref="Mapped"/> gives, of what maps names over the importing file's directory as its caller read it
        /// (<paramref name="over"/>). The answer is kept for every file that asks alike (<see cref="MappedFrom"/>), so its making
        /// reads nothing of the asking file's own directory: the files beside the one that made it, and below it, read only the
        /// directories over their own, each as its own walk read them, and a project come below one of them finds that one again
        /// alone.
        /// </summary>
        /// <param name="path">The importing file's path, from the tree's root.</param>
        /// <param name="over">What maps names over the importing file's directory (<see cref="MappedOver"/>), read by the caller.</param>
        /// <param name="name">The name, as the code writes it.</param>
        /// <param name="typescript">Whether TypeScript's code writes it (<see cref="ExtractImport.TypeScript"/>).</param>
        private IReadOnlyList<string> MappedBy(string path, MappingsOver over, string name, bool typescript)
        {
            return MappedFrom(path, over) is not { } asker ? [] : Cached(_mapped, (asker, name, typescript), () => typescript
                ? ByMappings() is { Count: > 0 } mapped ? mapped : ByLocalRoots()
                : ByLocalRoots() is { Count: > 0 } local ? local : ByMappings());

            IReadOnlyList<string> ByMappings() => [.. over.Mappings.SelectMany(mappings => mappings.FilesOf(name, OfMachine, typescript)).Where(IsFile).Take(1)];

            IReadOnlyList<string> ByLocalRoots() => NamedLocally(path, over, name, typescript);

            string? OfMachine(string place)
            {
                Touch(Read.TreeRoot, string.Empty);
                return _root.FolderOf(place);
            }
        }

        /// <summary>What a tool's lookup takes a target a package's <c>imports</c> give a name of its own as: the one the registry holds.</summary>
        private static readonly Lazy<NodeLookup.IOwnNameLookups> OwnNameLookups = new(() => CodeGraphExtractors.OfThisBuild.All.OfType<NodeLookup.IOwnNameLookups>().Single());

        /// <summary>
        /// The files <paramref name="name"/>, a name of the package's own of the file at <paramref name="path"/>
        /// (<see cref="CodeImportForms.Own"/>), may be: what each target the nearest manifest over the file gives it
        /// (<see cref="MappedOver"/>, <see cref="PackageExports.TargetsOf"/>) names, for which of its conditions a run takes no file
        /// says. A file of the package is the one from the manifest's directory, tried as the importing file's language tries a path;
        /// a package's name is what an import of it names: by what maps names over the importing file, whose project TypeScript asks
        /// wherever the name is written (TypeScript 6.0.3, <c>src/compiler/moduleNameResolver.ts</c>,
        /// <c>getLoadModuleFromTargetExportOrImport</c>, which asks the lookup again with the importer's own options), then by each place
        /// it is looked for at from the manifest's directory (the places the reading of JavaScript tries for a package). Where a tool's
        /// lookup takes the name (<paramref name="lookup"/>, a configuration's <c>extends</c>), each target is tried as that lookup tries
        /// it, and nothing maps a package's name first, for the tool asks no project's mappings (what the reading of a configuration's
        /// <c>extends</c> gives an own name's target). None where that manifest gives it none, whatever one above gives. Each place is
        /// read whether the tree holds a file there or not, as <see cref="Mapped"/> reads them.
        /// </summary>
        /// <param name="path">The importing file's path, from the tree's root.</param>
        /// <param name="name">The name, as the code writes it.</param>
        /// <param name="typescript">Whether TypeScript's code writes it (<see cref="ExtractImport.TypeScript"/>).</param>
        /// <param name="lookup">The tool's lookup that takes it (<see cref="ExtractImport.Through"/>); <see langword="null"/> where code imports it.</param>
        private IReadOnlyList<string> OwnNamed(string path, string name, bool typescript, string? lookup)
        {
            var over = MappedOver(CodeGraphIds.DirectoryOf(path));

            return over.Package is not { OwnNames: { } names, File.Path: var manifest } ? []
                : Cached(_ownNamed, (manifest, name, lookup is null ? MappedFrom(path, over) : null, typescript, lookup), IReadOnlyList<string> () => [.. names.TargetsOf(name).SelectMany(target => target.OfPackage ? FileAt(target) : Imported(target)).Distinct(StringComparer.Ordinal)]);

            IEnumerable<string> FileAt(PackageTarget target)
                => lookup is null ? CodePath(manifest, target.Named) is { } file ? NodeLookup.NodePaths.FilesOf(file, typescript).Where(IsFile).Take(1) : []
                    : OwnNameLookups.Value.OwnGiven(lookup, target).Select(given => CodeGraphIds.Beside(manifest, given.Named)).OfType<string>().Where(IsFile).Take(1);

            IReadOnlyList<string> Imported(PackageTarget target)
                => lookup is not null ? OwnNameLookups.Value.OwnGiven(lookup, target).Select(place => Looked(place.Named, place.Through)).FirstOrDefault(files => files.Count > 0) ?? []
                    : MappedBy(path, over, target.Named, typescript) is { Count: > 0 } mapped ? mapped
                    : NodeLookup.NodePaths.Places(target.Named, typescript, node: !typescript, address: true)
                        .Select(place => Looked(place.Target, place.Through)).FirstOrDefault(files => files.Count > 0) ?? [];

            IReadOnlyList<string> Looked(string target, string? through)
                => Addressed(manifest, target, typescript) is var files && through is { } lookup ? [.. files.SelectMany(file => LoadedAs(file, lookup, typescript))] : files;
        }

        /// <summary>
        /// What maps names over the files of <paramref name="directory"/>: the path mappings of each file that stands in it or in
        /// one above it, the nearest directory's first and of one directory in their paths' order, the directories whose files
        /// have local roots, and the nearest manifest of a package. Found by one walk down the directory's
        /// names, a step each - whether a directory holds a page with an import map is one answer, however many it holds - which
        /// reads of each directory on the way that what its files map names by is as it is
        /// (<see cref="MappingKeys"/>): so one come, gone or changed is found again by the files under its directory alone.
        /// </summary>
        private MappingsOver MappedOver(string directory)
            => Cached(_mappedOver, directory, () =>
            {
                var (mappings, local) = (new Stack<PathMappings>(), new Stack<string>());
                var (nearest, package) = ((string?)null, (string?)null);
                var length = 0;
                int? at = KeptPrefixes.Top;

                foreach (var (name, key) in MappingKeys(directory))
                {
                    _reads?.Keys.Add(key);
                    length += name is null ? 0 : name.Length + (length > 0 ? 1 : 0);
                    at = name is null || at is not { } above ? at : _tables.MappingFiles.Below(above, name);

                    if (at is not { } place)
                    {
                        continue;
                    }

                    var mapping = _tables.MappingFiles.Ending(place, FileTables.ByMappings);

                    // What is put last is asked first: the nearest directory's, and of one directory's the first by its path.
                    foreach (var path in Work.Each(mapping.Reverse()))
                    {
                        mappings.Push(_tables.Files[path].Mappings!);
                    }

                    var paged = !_tables.MappingFiles.Ending(place, FileTables.ByLocalRoots).IsEmpty;

                    if (paged)
                    {
                        local.Push(directory[..length]);
                    }

                    if (paged || !mapping.IsEmpty)
                    {
                        nearest = directory[..length];
                    }

                    package = _tables.MappingFiles.Ending(place, FileTables.ByManifest) is [var manifest, ..] ? manifest : package;
                }

                return nearest is null && package is null ? MappingsOver.None : new MappingsOver(nearest, [.. local], [.. mappings], package is null ? null : _tables.Files[package]);
            });

        /// <summary>
        /// The keys of what the files of <paramref name="directory"/> and of each directory above it map names by (<see cref="Read.Mappings"/>),
        /// the tree's root first, each with the name it adds to the one before it, the root's none: a directory's key is of the
        /// number of the key above it and its own name, so the keys of a directory cost its names, however deep it stands.
        /// </summary>
        private IEnumerable<(string? Name, int Key)> MappingKeys(string directory)
        {
            var key = _keys.Of((int)Read.Mappings, string.Empty);
            yield return (null, key);

            foreach (var name in directory.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                key = _keys.Of((int)Read.Mappings, string.Create(CultureInfo.InvariantCulture, $"{key}/{name}"));
                yield return (name, key);
            }
        }

        /// <summary>
        /// What an answer of what maps a name as the file at <paramref name="path"/> asks it is kept by: the directory of the nearest file
        /// that does over it, which every file under that one asks alike - or the file itself where it maps names for its own code, as
        /// a page with an import map does (<see cref="NamedLocally"/>); <see langword="null"/> where nothing maps one.
        /// </summary>
        private string? MappedFrom(string path, MappingsOver over) => _tables.Files[path].LocalRoots ? path : over.Nearest;

        /// <summary>What maps names over a directory's files (<see cref="MappedOver"/>).</summary>
        /// <param name="Nearest">The directory the nearest file with path mappings or local roots stands in - which tells them all, for those over it are the rest; <see langword="null"/> where there is none.</param>
        /// <param name="LocalRoots">The directories whose files have local roots, the nearest first, each from the tree's root.</param>
        /// <param name="Mappings">The path mappings, in the order they are asked.</param>
        /// <param name="Package">The nearest manifest of a package, which alone is asked a name of the package's own; <see langword="null"/> where there is none.</param>
        private sealed record MappingsOver(string? Nearest, IReadOnlyList<string> LocalRoots, IReadOnlyList<PathMappings> Mappings, FileTables? Package)
        {
            /// <summary>Nothing that maps a name.</summary>
            public static MappingsOver None { get; } = new(null, [], [], null);
        }

        /// <summary>
        /// The files a reference <paramref name="target"/> of the file at <paramref name="path"/>, read from the file's own
        /// address, names (<see cref="CodeImportForms.RelativeAddress"/>): those of the first of the file's own addresses
        /// (<see cref="LinkTables.OwnRoots"/>, <see cref="OwnAddress"/>) the reference comes to a file by. One reading, however it
        /// is read: the address the reference makes is the one RFC 3986 resolves it to against the file's (section 5.2), as
        /// <see cref="Uri"/> resolves it, and the file it names the one an address import of that address names by the roots of every
        /// file (<see cref="Named"/>) - every whole root that is it and every prefix root it begins with tried alike, and no page's
        /// import map, which maps what scripts import alone - save that the
        /// file's own address names nothing, nor does the file itself, as a file's own name does not. Where the file's address
        /// is a web one written as <see cref="Uri"/> writes it, and the reference can be read by its own segments alone
        /// (<see cref="Relative"/>), it is read so (<see cref="BySegments"/>): from the place that address ends at in the tree of
        /// addresses (<see cref="LinkTables.Places"/>), split once when its root was put in and never walked again for a
        /// reference, nor is a whole address made for one but where a prefix root begins the address it makes - which then
        /// names its file by what follows the prefix, as an address import's does. Else <see cref="Uri"/> reads it from the
        /// whole address (<see cref="ByWhole"/>). Which way it is read is the reference's and its file's own to say: no other
        /// file's root decides it, and either way gives the same file.
        /// </summary>
        /// <param name="path">The importing file's path, from the tree's root.</param>
        /// <param name="target">The reference as written, its fragment left out.</param>
        private IReadOnlyList<string> FromOwn(string path, string target)
        {
            Touch(Read.Roots, string.Empty);

            if (!_tables.OwnRoots.TryGetValue(path, out var own))
            {
                return [];
            }

            var relative = Relative(target);

            foreach (var root in own)
            {
                if (OwnAddress(root) is not { } address)
                {
                    continue;
                }

                var named = relative is { } segments && address.BySegments ? BySegments(root, segments) : ByWhole(address.Uri, target);

                // A reference that comes to the file itself names nothing, as its own name does not.
                if (named.Where(file => file != path).ToList() is { Count: > 0 } others)
                {
                    return others;
                }
            }

            return [];
        }

        /// <summary>
        /// The absolute address the file's own root <paramref name="root"/> is (<see cref="AddressRoot.Address"/>), and whether a
        /// reference read from it may be read by its segments (<see cref="BySegments"/>): an <c>http</c> or <c>https</c>
        /// address - whose third segment is its host, as the tree of addresses holds it (<see cref="AddressPlaces.Host"/>) -
        /// written as <see cref="Uri"/> writes it, its query with it, so the tree, which splits its path as written, holds the
        /// address <see cref="Uri"/> reads. Read once a link, whatever references are read from it; <see langword="null"/> where it is
        /// no absolute address.
        /// </summary>
        private (Uri Uri, bool BySegments)? OwnAddress(AddressRoot root)
        {
            if (!_ownAddresses.TryGetValue(root, out var own))
            {
                _ownAddresses[root] = own = root.Address is { } address
                    ? (address, (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps) && address.AbsoluteUri == root.Prefix)
                    : null;
            }

            return own;
        }

        /// <summary>
        /// The file a reference <paramref name="target"/> read from the absolute address <paramref name="from"/> names, read by
        /// <see cref="Uri"/> from the whole address as RFC 3986 resolves a reference (section 5.2) and named as an address
        /// import of the address it makes is by the roots of every file (<see cref="RootsOf"/>); none where that is the file's own address. For a
        /// reference its segments alone cannot say (<see cref="Relative"/>), and one read from an address the tree of addresses
        /// does not hold as <see cref="Uri"/> reads it (<see cref="OwnAddress"/>).
        /// </summary>
        /// <param name="from">The file's own address the reference is read from.</param>
        /// <param name="target">The reference as written, its fragment left out.</param>
        private IReadOnlyList<string> ByWhole(Uri from, string target)
            => Uri.TryCreate(from, target, out var to) && to.AbsoluteUri is var made && made != from.AbsoluteUri ? Named(RootsOf(made), () => made, typescript: false) : [];

        /// <summary>
        /// The file a reference read from the file's own address <paramref name="root"/> by its own segments
        /// (<paramref name="relative"/>) names: walked from the directory that address names - the place above its last
        /// segment, a file's or a directory's own empty one - one place up per directory the reference climbs, stopping under
        /// the host as a path's root stops a climb; then one place down per name it goes on with, and through the empty name
        /// where it names a directory. That is the address <see cref="Uri"/> makes of it, a whole root's where it comes to a
        /// place; the prefix roots it begins with are found along it (<see cref="PrefixesAlong"/>); and the file named is the
        /// one an address import of it names (<see cref="Named"/>) - none where it comes back to the file's own address. The
        /// file <see cref="ByWhole"/> finds, in steps of the reference's own.
        /// </summary>
        /// <param name="root">The file's own whole root: a web address written as <see cref="Uri"/> writes it (<see cref="OwnAddress"/>).</param>
        /// <param name="relative">The reference by its own segments (<see cref="Relative"/>).</param>
        private IReadOnlyList<string> BySegments(AddressRoot root, (int Climbs, string[] Names, bool Directory) relative)
        {
            var places = _tables.Places;
            var end = places.EndOf(root.Prefix) ?? throw new InvalidOperationException($"the whole root '{root.Prefix}' ends at no place");
            var start = places[end].Depth <= AddressPlaces.Host ? end : places[end].Above;

            for (var climb = 0; climb < relative.Climbs && places[start].Depth > AddressPlaces.Host; climb++)
            {
                Work.Step();
                start = places[start].Above;
            }

            // The segments the address goes on with past its directory's: the reference's names, and the empty one where it names a directory.
            string[] names = relative.Directory ? [.. relative.Names, string.Empty] : relative.Names;
            int? reached = start;

            foreach (var name in names)
            {
                Work.Step();
                reached = reached is { } from ? places.Down(from, name) : null;
            }

            // The file's own address names nothing else, whatever else is said to stand there.
            if (reached == end)
            {
                return [];
            }

            string? made = null;

            return Named(
                (reached is { } at ? places[at].Whole : []).Concat(PrefixesAlong(start, names)),
                () => made ??= AddressOf(start) + string.Concat(names.Select(name => "/" + name)),
                typescript: false);
        }

        /// <summary>
        /// The prefix roots the address made of the place <paramref name="start"/> and the segments <paramref name="names"/> past it
        /// begins with - those <see cref="RootsOf"/> finds along the whole address: those that end within the place's own address,
        /// found once a link (<see cref="PrefixesOf"/>), and those that end within the segments past it, a step a character of them.
        /// </summary>
        private List<AddressRoot> PrefixesAlong(int start, string[] names)
        {
            var (at, begun) = PrefixesOf(start);
            var found = new List<AddressRoot>();

            for (; begun is not null; begun = begun.Before)
            {
                found.Add(begun.Root);
            }

            foreach (var name in names)
            {
                at = Further(at, "/" + name, found.Add);
            }

            return found;
        }

        /// <summary>
        /// Where the tree of prefixes (<see cref="LinkTables.PrefixRoots"/>) stands once the address of the place
        /// <paramref name="place"/> of the tree of addresses is walked, and the prefix roots that address begins with: made once a
        /// link from the place above it's, a step a character of the place's own segment - so each place's address is walked
        /// once a link, however many references are read from it.
        /// </summary>
        private PlacePrefixes PrefixesOf(int place)
        {
            var places = _tables.Places;

            if (!_placePrefixes.ContainsKey(AddressPlaces.Top))
            {
                PrefixRootsBegun? begun = null;

                foreach (var key in _tables.PrefixRoots.Ending(KeptPrefixes.Top, AddressRoot.Ended))
                {
                    begun = new PrefixRootsBegun(_tables.PrefixRootOf[key], begun);
                }

                _placePrefixes[AddressPlaces.Top] = new PlacePrefixes(KeptPrefixes.Top, begun);
            }

            var way = new Stack<int>();

            for (var at = place; !_placePrefixes.ContainsKey(at); at = places[at].Above)
            {
                Work.Step();
                way.Push(at);
            }

            var prefixes = _placePrefixes[way.TryPeek(out var first) ? places[first].Above : place];

            while (way.TryPop(out var next))
            {
                var segment = places[next];
                var begun = prefixes.Begun;
                var at = Further(prefixes.At, segment.Depth > 1 ? "/" + segment.Name : segment.Name, root => begun = new PrefixRootsBegun(root, begun));
                _placePrefixes[next] = prefixes = new PlacePrefixes(at, begun);
            }

            return prefixes;
        }

        /// <summary>
        /// Where the tree of prefixes (<see cref="LinkTables.PrefixRoots"/>) stands from its place <paramref name="at"/> once the
        /// characters of <paramref name="text"/> are walked, a step each - none where no prefix goes on so - each prefix root that
        /// ends on the way told to <paramref name="ended"/>, the shortest first.
        /// </summary>
        private int? Further(int? at, string text, Action<AddressRoot> ended)
        {
            foreach (var character in text)
            {
                if (at is not { } from)
                {
                    break;
                }

                at = _tables.PrefixRoots.Below(from, character.ToString());

                if (at is not { } to)
                {
                    break;
                }

                foreach (var key in _tables.PrefixRoots.Ending(to, AddressRoot.Ended))
                {
                    ended(_tables.PrefixRootOf[key]);
                }
            }

            return at;
        }

        /// <summary>
        /// The address of the place <paramref name="place"/> of the tree of addresses, its segments joined as they are written:
        /// made once a link, a step a segment, where a prefix root asks what follows its prefix in an address made from it.
        /// </summary>
        private string AddressOf(int place)
        {
            if (!_addresses.TryGetValue(place, out var address))
            {
                var places = _tables.Places;
                var segments = new Stack<string>();

                for (var at = place; at != AddressPlaces.Top; at = places[at].Above)
                {
                    Work.Step();
                    segments.Push(places[at].Name);
                }

                _addresses[place] = address = string.Join('/', segments);
            }

            return address;
        }

        /// <summary>
        /// What the reference <paramref name="target"/>, read from a file's own address, is by its own segments: how many
        /// directories it climbs, the names it goes on with, and whether it names a directory. Each name is read by
        /// <see cref="Uri"/> as a path's name alone (<see cref="Escaped"/>), escaped as the whole address's path is.
        /// <see langword="null"/> where it cannot be read by segments alone - an empty reference, one that begins with its
        /// query, another authority (<c>//host/..</c>), a name percent-encoded dots could make a <c>.</c> or a <c>..</c> of, a
        /// <c>.</c> or a <c>..</c> with a query after it, a backslash in one, a query inside one, an empty one before the last,
        /// a scheme in the first - which <see cref="Uri"/> reads from the whole address instead (<see cref="ByWhole"/>).
        /// </summary>
        /// <param name="target">The reference as written, its fragment left out.</param>
        private static (int Climbs, string[] Names, bool Directory)? Relative(string target)
        {
            // An empty reference is the address it is read from, and one that begins with its query that address's path with
            // that query; another authority (//host/..) is the reference's own, with the scheme of the address it is read from:
            // Uri resolves each against that whole address, as RFC 3986 resolves a reference (section 5.2.2).
            if (target.Length == 0 || target[0] == '?' || target.StartsWith("//", StringComparison.Ordinal))
            {
                return null;
            }

            var written = target.Split('/');
            var names = new List<string>(written.Length);
            var climbs = 0;
            var directory = false;

            for (var at = 0; at < written.Length; at++)
            {
                Work.Step();

                var name = written[at];

                if (name == ".")
                {
                    directory |= at == written.Length - 1;
                    continue;
                }

                if (name == "..")
                {
                    if (names.Count > 0)
                    {
                        names.RemoveAt(names.Count - 1);
                    }
                    else
                    {
                        climbs++;
                    }

                    directory |= at == written.Length - 1;
                    continue;
                }

                if (name.Length == 0)
                {
                    if (at == written.Length - 1)
                    {
                        directory = true;
                        continue;
                    }

                    return null;
                }

                // The last name's query is no part of what it names: a '..' before one climbs as one alone does.
                var query = name.IndexOf('?', StringComparison.Ordinal);
                var named = query < 0 ? name : name[..query];

                if (name.Contains('\\') || (at == 0 && name.Contains(':')) || (at < written.Length - 1 && query >= 0) || named is "." or ".." || Dots(named) || Escaped(name) is not { } escaped)
                {
                    return null;
                }

                names.Add(escaped);
            }

            return (climbs, [.. names], directory);
        }

        /// <summary>Whether <paramref name="name"/> is dots alone, some of them percent-encoded: what <see cref="Uri"/> may read as <c>.</c> or <c>..</c>, which by segments it is not.</summary>
        /// <param name="name">A name of the reference as written.</param>
        private static bool Dots(string name)
        {
            var encoded = false;

            for (var at = 0; at < name.Length; at++)
            {
                if (name[at] == '.')
                {
                    continue;
                }

                if (name.AsSpan(at).StartsWith("%2e", StringComparison.OrdinalIgnoreCase))
                {
                    encoded = true;
                    at += 2;
                    continue;
                }

                return false;
            }

            return encoded;
        }

        /// <summary><paramref name="name"/> as <see cref="Uri"/> writes a path's name, escaped as it escapes a whole address's path; <see langword="null"/> where Uri reads no name in it.</summary>
        /// <param name="name">A name of the reference as written.</param>
        private static string? Escaped(string name)
            => Uri.TryCreate("http://x/" + name, UriKind.Absolute, out var uri) && uri.AbsoluteUri.StartsWith("http://x/", StringComparison.Ordinal)
                ? uri.AbsoluteUri["http://x/".Length..]
                : null;

        /// <summary>The paths of the files named <paramref name="fileName"/>.</summary>
        private IReadOnlyList<string> PathsNamed(string fileName)
        {
            Touch(Read.FileName, fileName);
            return _tables.FileNamed[fileName];
        }

        /// <summary>
        /// What the file at <paramref name="path"/> is as a name stands for it: the containers its own nodes declare of the open
        /// scopes it declares - a Python module's namespace, which a name an import binds to the module stands for.
        /// </summary>
        private IReadOnlyList<Declaration> ModuleOf(string path)
            => Distinct(OpensOf(path).SelectMany(ContainersOf).Where(container => container.File.Path == path));

        /// <summary>The open scopes the file at <paramref name="path"/> declares: what an import of it by its path makes visible, with its top.</summary>
        private IEnumerable<QualifiedName> OpensOf(string path)
        {
            Touch(Read.Opens, path);
            return _byPath[path].Extract is { } extract ? extract.Scopes.Where(scope => scope.Open).Select(scope => scope.Name) : [];
        }

        /// <summary>
        /// What <paramref name="cache"/> holds for <paramref name="key"/>, made once by <paramref name="make"/>: the finding
        /// under way reads what making it read, whether it made it or found it made - those reads kept once, with the answer,
        /// and read through whole (<see cref="KeptReads"/>), so a check every finding makes costs each of them a reference.
        /// Every cache of the link shares its makings (<see cref="_makings"/>). A key asked again while it is being made - directly
        /// or through any store that shares the makings - is a cycle. Every key of a strongly connected set of makings that holds a
        /// cycle answers its placeholder - nothing known, what its cache was made with (<see cref="Store{TKey, T}"/>), which reads
        /// nothing - with whatever its store keeps beside it of what the whole set read: each member's made reads, joined once into
        /// the one <see cref="KeptReads"/> every member's kept answer carries (<see cref="CycleReads"/>); every read of such a key,
        /// while the set is made and after, is given that answer. Every other key keeps the answer its making made. Each key is made once,
        /// each set is closed once as its outermost making ends, and nothing kept is ever made again: the link's work is linear in
        /// the makings and the reads, whatever key is asked first and however deep the cycles nest
        /// (<see cref="MadeOnce{TKey, TAnswer}"/>). What comes round in the imports,
        /// re-exports and bases of a language is walked inside one making, each file once, the union of what it reaches, so none of these reaches
        /// a cycle today; types built on one another come round in what the dispatches ask (<see cref="NewWays"/>, <see cref="NewNearest"/>).
        /// </summary>
        private T Cached<TKey, T>(MadeOnce<TKey, (T Value, KeptReads Reads)> cache, TKey key, Func<T> make)
            where TKey : notnull
        {
            if (!cache.TryKept(key, out var known))
            {
                known = cache.Of(_makings, key, () =>
                {
                    var outer = _reads;
                    var reads = _reads = new Reading();

                    try
                    {
                        var value = make();
                        return (value, reads.Kept());
                    }
                    finally
                    {
                        _reads = outer;
                    }
                });
            }

            _reads?.Through.Add(known.Reads);
            return known.Value;
        }

        /// <summary>
        /// A cache of the link (<see cref="Cached"/>): a key's answer is made once, and what is known of it while it is made,
        /// and kept for it on a cycle, is <paramref name="none"/> - then with all the cycle read (<see cref="ReadsOfCycle"/>).
        /// </summary>
        /// <param name="none">What is known of a key while it is being made: nothing.</param>
        /// <param name="comparer">What makes two keys one; the key's own equality where none is given.</param>
        private static MadeOnce<TKey, (T Value, KeptReads Reads)> Store<TKey, T>(T none, IEqualityComparer<TKey>? comparer = null)
            where TKey : notnull
            => new(_ => (none, KeptReads.None), (_, made, cycle) => (none, ReadsOfCycle(cycle, made.Reads)), comparer);

        /// <summary>
        /// What a cycle of the link read, kept for a key of it: every member's made reads joined once, into the one
        /// <see cref="KeptReads"/> each of their kept answers carries.
        /// </summary>
        /// <param name="cycle">The cycle closing.</param>
        /// <param name="made">The reads the member's making made.</param>
        private static KeptReads ReadsOfCycle(Cycle cycle, KeptReads made) => cycle.Shared(() => new CycleReads([])).Joins(made);

        /// <summary>What a chain's link, a key of a cycle, keeps: nothing known of it, with all the cycle read.</summary>
        /// <param name="made">The answer its making made.</param>
        /// <param name="cycle">The cycle closing.</param>
        private static ChainAnswer NothingKnown(ChainAnswer made, Cycle cycle) => new(Chained.None, ReadsOfCycle(cycle, made.Reads));

        /// <summary>
        /// Every key a change altered since the link this is made from: of each file not given as the very object that link
        /// was given, each key whose part it holds there is not the part it held - a name's declarations, a type's bases'
        /// way in, an import, a scope's parent - and, for a file come or gone, its path and its name; but the ids of a qualified
        /// name (<see cref="Read.QualifiedIds"/>) where one is another in the whole tree alone. None for a whole link, which finds every reference.
        /// </summary>
        private HashSet<int> Changed()
        {
            var changed = new HashSet<int>();
            var given = new Dictionary<int, GivenIds>();

            if (_previous is not { } previous)
            {
                return changed;
            }

            foreach (var (path, was, now) in _touched)
            {
                if (was is null || now is null)
                {
                    changed.Add(_keys.Of((int)Read.Path, path));
                    changed.Add(_keys.Of((int)Read.FileName, CodeGraphIds.FileName(path)));
                }

                // A file come to stand holds each key it holds otherwise.
                if (was?.Extract is null && now is not null && _part is not null)
                {
                    changed.UnionWith(HeldKeys(now));
                    continue;
                }

                var before = Parts(was);
                var after = Parts(now);

                foreach (var key in before.Keys.Union(after.Keys))
                {
                    IReadOnlyList<object> held = before.TryGetValue(key, out var had) ? had : [];
                    IReadOnlyList<object> holds = after.TryGetValue(key, out var has) ? has : [];

                    if (!GivenIds.Take(given, key, held, holds) && !held.SequenceEqual(holds))
                    {
                        changed.Add(key);
                    }
                }
            }

            // Whether an id the changed files give a name stands under it is told by every file, as each link's tables hold them.
            changed.UnionWith(Work.Each(given).Where(name => name.Value.Ids.ToHashSet() is { Count: > 0 } moved && !Standing(previous.Tables, name.Value.Qualified, moved).SetEquals(Standing(_tables, name.Value.Qualified, moved))).Select(name => name.Key));

            // Those of the ids asked that stand under the name: looked for until each is met, and the first file of a namespace gives its.
            static HashSet<QualifiedName> Standing(LinkTables tables, QualifiedName qualified, HashSet<QualifiedName> asked)
            {
                var met = new HashSet<QualifiedName>();

                foreach (var container in tables.Containers[qualified])
                {
                    Work.Step();

                    if (!container.FileOnly && asked.Contains(container.Id) && met.Add(container.Id) && met.Count == asked.Count)
                    {
                        break;
                    }
                }

                return met;
            }

            if (_rootMoved)
            {
                changed.Add(_keys.Of((int)Read.TreeRoot, string.Empty));
            }

            return changed;
        }

        /// <summary>
        /// What <paramref name="file"/> holds of each key a finding may read, in order: each of its declarations under its
        /// name and its id - and, for a type or a scope, under its qualified name, its name's last run and its own scope's -
        /// each scope's parent, its open scopes, whether its names are bound within it and written whole, its imports with its
        /// language, what every file of its language imports, and
        /// its address roots, each whole or not and local or not. A declaration's part is what a finding reads of it, by
        /// whichever key it was reached: its id, its file's language, its kind and its kind within it - what
        /// <see cref="Takes"/> decides by - the scope it is declared in and the scope it is, the declaration that holds it - which says whether it is its file's top - what it takes, its value's type, what
        /// it extends, the scope it is kept to and the names it is exported by. Its name, its qualified name and each name it is exported by
        /// are keys and no field - a declaration whose name changed leaves one key for another, and a scope's key holds its
        /// qualified name; a line, which the passes alone read, is under the file's own key, and a body is never read. A file with no extract holds no part: one that gains or loses its extract
        /// changes its open scopes'.
        /// </summary>
        /// <param name="file">The file; none is of none.</param>
        /// <param name="nodesOf">Where given, what each key a node of the file holds is put in with the node's place in the extract.</param>
        /// <param name="asked">Where given, the hashes of the keys what its nodes hold is told of (<see cref="LinkKeyHash"/>): what they hold of the others may be left out, and is not made.</param>
        private Dictionary<int, List<object>> Parts(CodeGraphFile? file, Dictionary<int, List<int>>? nodesOf = null, IReadOnlySet<uint>? asked = null)
        {
            var parts = new Dictionary<int, List<object>>();
            var place = -1;

            void Add(int key, object part)
            {
                (parts.TryGetValue(key, out var held) ? held : parts[key] = []).Add(part);

                if (nodesOf is not null && place >= 0)
                {
                    (nodesOf.TryGetValue(key, out var nodes) ? nodes : nodesOf[key] = []).Add(place);
                }
            }

            void Named(Read kind, string text, object part) => Add(_keys.Of((int)kind, text), part);

            bool Asked(Read kind, ulong hash) => asked!.Contains(LinkKeyHash.Of(kind, hash));

            if (file?.Extract is not { } extract)
            {
                return [];
            }

            var closed = Closed(extract);
            var bodies = Bodies(extract, closed);

            // What a project says of what its code compiles against, and a file that says that is not seen: under the projects'
            // one key, since a reference come or gone moves what a name of every project built on it may bind to.
            if (extract.Nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Project) is { } project)
            {
                var references = extract.References.Where(reference => reference.Kind == CodeEdgeKinds.ProjectReference).Select(reference => reference.Name);
                var climbing = (extract.Items ?? []).SelectMany(item => item.Files).Where(written => written.StartsWith("../", StringComparison.Ordinal));
                Named(Read.Projects, string.Empty, $"project{FieldEnd}{file.Path}{FieldEnd}{file.Language ?? None}{FieldEnd}{project.SubKind ?? None}{FieldEnd}{string.Join(PartEnd, references)}{FieldEnd}{string.Join(PartEnd, climbing)}{FieldEnd}{string.Join(PartEnd, file.Generators ?? [])}");
            }

            if (extract.ProjectsUnseen)
            {
                Named(Read.Projects, string.Empty, $"unseen{FieldEnd}{file.Path}");
            }

            Named(Read.Opens, file.Path, file.Path);

            foreach (var scope in extract.Scopes.Where(scope => scope.Open))
            {
                Named(Read.Opens, file.Path, scope.Name);
            }

            // What a file publishes to an import that takes its published names (<see cref="ExtractImport.Published"/>), and whether what
            // its own such imports take is published too: under the file's own key, so a name it gains or loses is found again.
            Named(Read.Opens, file.Path, extract.Published is { } published ? string.Join(PartEnd, published) : None);
            Named(Read.Opens, file.Path, extract.PublishesTaken ? "publishes-taken" : None);

            // Whether a name the file's code reads that none of its scopes or imports binds is bound by nothing (<see cref="FileExtract.BoundWithin"/>),
            // and whether every type name it writes is written whole (<see cref="FileExtract.WrittenWhole"/>): both read of another file through
            // the value it declares (BoundWithin, WrittenWhole), so under the file's own key, as each is touched where it is read.
            Named(Read.Opens, file.Path, extract.BoundWithin ? "bound-within" : None);
            Named(Read.Opens, file.Path, extract.WrittenWhole ? "written-whole" : None);
            Named(Read.Opens, file.Path, extract.ByDeclaration ? "by-declaration" : None);

            foreach (var global in extract.Globals ?? [])
            {
                Named(Read.TopVariable, global, file.Path);
            }

            // The roots a test runner's configuration gives, each with where it is from, which a configuration that merges it in
            // names its loads from (RootedBy): under the file's own key, as they are touched where they are read.
            Named(Read.Opens, file.Path, extract.LoadRoots is { } loadRoots ? $"load-roots{FieldEnd}{string.Join(PartEnd, loadRoots.Select(root => $"{root.Directory}{FieldEnd}{(root.Beside ? "beside" : None)}"))}" : None);

            // What the file says its directory is loaded as, by each lookup (LoadedAs), so too.
            Named(Read.Opens, file.Path, extract.DirectoryFiles is { } loaded ? $"directory-files{FieldEnd}{string.Join(PartEnd, loaded.Select(given => $"{given.Lookup}{FieldEnd}{string.Join(FieldEnd, given.Files)}"))}" : None);

            // Whether the file says its directory is a unit of its language's layout: under the directory's key, so a unit come or gone
            // is found again by every import of a layout's place passed over or taken in it - and under the roots' one key, since a
            // unit come or gone may make another outermost or no longer, and so move a root.
            if (extract.FolderUnit)
            {
                Named(Read.Unit, CodeGraphIds.DirectoryOf(file.Path), file.Path);
                Named(Read.LayoutRoots, string.Empty, $"unit{FieldEnd}{CodeGraphIds.DirectoryOf(file.Path)}");
            }

            if (extract.LayoutRoots is { } layoutRoots)
            {
                Named(Read.LayoutRoots, string.Empty, $"declared{FieldEnd}{file.Path}{FieldEnd}{string.Join(PartEnd, layoutRoots)}");
            }

            Named(Read.Imports, file.Path, file.Language ?? None);

            foreach (var import in extract.Imports)
            {
                Named(Read.Imports, file.Path, ImportPart(import));
            }

            // What every file of a language imports - the file's own, or another's it says it for (ExtractImport.Of) - what every
            // file under a directory of it does, and whether a generator may write code of it unseen: all read under the
            // language's key, so a finding that read none is found again when one comes. A directory's import stands there either way, so
            // one of every file besides says so.
            foreach (var import in extract.Imports.Where(import => (import.Global && (import.Of ?? file.Language) is not null) || (import.Form == CodeImportForms.Directory && file.Language is not null)))
            {
                Named(Read.Global, (import.Global ? import.Of ?? file.Language : file.Language)!, import is { Global: true, Form: CodeImportForms.Directory } ? $"{ImportPart(import)}{FieldEnd}global" : ImportPart(import));
            }

            foreach (var language in extract.Generates ?? [])
            {
                Named(Read.Global, language, $"generates{FieldEnd}{file.Path}");
            }

            // What maps names over the files in its directory and below is under that directory's key too: its path mappings, each
            // root that is those files' alone, and the names of its package's own.
            int? mapsUnder = null;

            void Maps(string part) => Add(mapsUnder ??= MappingKeys(CodeGraphIds.DirectoryOf(file.Path)).Last().Key, part);

            foreach (var root in extract.AddressRoots)
            {
                // What its exports give, each key before its targets, and how its lookup takes a path by its end, each told by what it is.
                var exports = root.Exports is { } keys
                    ? string.Join(PartEnd, ExportParts(keys).Concat(EndingParts(root.Endings)))
                    : None;

                // A root that asks its mappings again from each place they give says so after the rest, and only then, and one that
                // tries its own directory as its file says that is loaded says so last, with those files, and only then: every other
                // root's part stays as an earlier build of this linker wrote it.
                var part = $"{file.Path}{FieldEnd}{root.Prefix}{FieldEnd}{root.Directory}{FieldEnd}{(root.Whole ? "whole" : None)}{FieldEnd}{(root.AsCode ? "as-code" : None)}{FieldEnd}{(root.Either ? root.Group == 0 ? "either" : $"either/{root.Group}" : None)}{FieldEnd}{(root.Local ? "local" : None)}{FieldEnd}{(root.Sequences ? "sequences" : None)}{FieldEnd}{exports}{FieldEnd}{(root.Mappings is { } named ? MappingsPart(named) : None)}{FieldEnd}{(root.NestedFirst ? "nested-first" : None)}{FieldEnd}{root.Index ?? None}{(root.MappedIndex is { } mappedIndex ? $"{FieldEnd}{mappedIndex}" : null)}{(root.DirectoryLookup is { } lookup ? $"{FieldEnd}directory/{lookup}{FieldEnd}{string.Join(FieldEnd, extract.DirectoryFiles?.FirstOrDefault(given => given.Lookup == lookup)?.Files ?? [])}" : null)}";

                // A local one is asked by the files under its directory alone, so it is under that directory's key and no other.
                if (root.Local)
                {
                    Maps(part);
                }
                else
                {
                    Named(Read.Roots, string.Empty, part);
                }
            }

            if (extract.PathMappings is { } mappings)
            {
                Maps(MappingsPart(mappings));
            }

            // The package it is the manifest of, whatever names of its own it gives, for the nearest over a file is the one asked.
            if (extract.OwnNames is { } names)
            {
                Maps($"own-names{FieldEnd}{string.Join(PartEnd, ExportParts(names))}");
            }

            foreach (var scope in extract.Scopes)
            {
                Add(_keys.Of(KeyOf(file, scope.Name, closed)), scope.Parent is { } parent ? KeyOf(file, parent, closed) : None);
            }

            // Held of a file with a closed scope no scope holds, though each be a declaration's own, for which of them are is told by its declarations: one cut to a few of them holds others.
            if (extract.Scopes.Any(scope => !scope.Open && scope.Parent is null))
            {
                Named(Read.Tops, file.Path, string.Join(PartEnd, TopsIn(extract, closed).Select(scope => scope.Whole())));
            }

            if (SuffixLengths(extract) is { Length: > 0 } suffixes)
            {
                var lengths = string.Join(',', suffixes);
                Named(Read.Suffixes, file.Path, lengths);
                Named(Read.Suffixes, string.Empty, lengths);
            }

            var projects = ProjectsOf(extract);
            var folding = Folding(file);
            var document = false;

            // What the passes read of its declarations beside what the findings do.
            Named(Read.File, file.Path, extract.Bound);

            foreach (var node in extract.Nodes)
            {
                Named(Read.File, file.Path, (node.Id, node.Start, node.Test, node.TestByType, node.TestByMacro, node.TestBase));
            }

            foreach (var node in extract.Nodes)
            {
                place++;

                // Whether it is its file's alone is no field of its own: a closed scope's key is its file's, so the two keys say it.
                var (scopeKey, fileOnly, seenKey, local) = Placed(file, node, closed, bodies);
                var own = IsContainer(node) ? KeyOf(file, node.Qualified, closed) : (ScopeKey?)null;
                NodePart? made = null;

                NodePart Shape() => made ??= new NodePart(
                    node.Id,
                    file.Language,
                    node.Kind,
                    node.SubKind,
                    scopeKey,
                    own,
                    node.Parent,
                    node.MinArity,
                    node.MaxArity,
                    node.ValueType,
                    node.Returns,
                    string.Join(PartEnd, node.ByReference ?? []),
                    node.ByReferenceFrom,
                    string.Join(PartEnd, node.Rebinds ?? []),
                    node.Extends,
                    string.Join(PartEnd, node.Modifiers),
                    seenKey,
                    node.Qualified,
                    node.Prototype,
                    string.Join(PartEnd, node.Exports ?? []),
                    string.Join(PartEnd, (node.SuffixOf ?? []).Select(id => id.Whole())),
                    string.Join(PartEnd, node.Selectors ?? []),
                    string.Join(PartEnd, node.Templates ?? []),
                    string.Join(PartEnd, WrittenBases(file)[node.Id]),
                    node.Joined,
                    node.MembersByReceiver);

                // What it holds of a key none asks is not made.
                void Text(Read kind, string text)
                {
                    if (asked is null || Asked(kind, QualifiedName.HashOf(text)))
                    {
                        Named(kind, text, Shape());
                    }
                }

                void Name(Read kind, QualifiedName name)
                {
                    if (asked is null || Asked(kind, name.Hash))
                    {
                        Add(_keys.Of((int)kind, name), Shape());
                    }
                }

                void Scope(ScopeKey scope, object part)
                {
                    if (asked is null || Asked(Read.Scope, LinkKeys.HashOf(scope)))
                    {
                        Add(_keys.Of(scope), part);
                    }
                }

                Text(Read.Name, node.Name);

                // A key its reading compares by a fold is found by what every fold makes of its name too: one come, gone or
                // changed alters that key, so a key qualifier that found none in another spelling is found again.
                if (!local && FoldedName(folding, node, fileOnly) is { } folded)
                {
                    Text(Read.Folded, folded);
                }

                // A member extending a type is read by the name it extends too, which tells a constructor function from another.
                if (node.Extends is { } extends)
                {
                    Text(Read.Extending, SimpleName(extends));
                }

                // A selector is a name the declaration is found by, as its own: one changed moves it from one name's key to another's.
                foreach (var selector in node.Selectors ?? [])
                {
                    Text(Read.Name, selector);
                }

                // What a template's code reads is found on the declarations naming it their template, each under the template's
                // own path: a component that names a file its template, stops naming it or names another alters that file's key.
                foreach (var template in node.Templates ?? [])
                {
                    if (CodeGraphIds.Beside(file.Path, template) is { } named)
                    {
                        Named(Read.Templates, named, $"{node.Id.Whole()}{FieldEnd}{template}");
                    }
                }

                foreach (var exported in node.Exports ?? [])
                {
                    Text(Read.Name, exported);
                }

                // A name of dots is read whole by a chain of links only where some declaration is so named, and else by
                // the name it ends with (DottedEnd): one come, gone or changed alters that key too.
                foreach (var dotted in ((string[])[node.Name, .. node.Exports ?? []]).Where(name => name.Contains('.', StringComparison.Ordinal)))
                {
                    Text(Read.Name, DottedEnd(dotted));
                }

                // The id and the qualified name are names: their keys are held as the names the extract holds, each its
                // own part, so what the parts keep of a file nested any depth grows with its depth, not its square.
                Name(Read.Id, node.Id);

                // A declaration in a scope is one of the scope's members, which a pass reads whatever their names.
                if (scopeKey is { } holder && (asked is null || Asked(Read.Members, LinkKeys.HashOf(holder))))
                {
                    Add(_keys.Of((int)Read.Members, holder), Shape());
                }

                // A declaration with a body is what a prototype of its qualified name declares: one come, gone or changed alters it.
                if (!node.Prototype)
                {
                    Name(Read.Defined, node.Qualified);
                }

                // A part of a qualified name is one declaration with the others: one come, gone or changed alters the name's parts.
                if (node.Part)
                {
                    Name(Read.Parted, node.Qualified);
                }

                // A key of an assembly's metadata is what a string of its name is joined to: one come, gone or changed alters the name's.
                if (IsMetadataKey(node, fileOnly, projects))
                {
                    Text(Read.Keys, node.Name);
                }
                else if (IsKey(node, fileOnly) && !document)
                {
                    document = true;
                    Named(Read.Document, file.Path, extract);
                }

                if (own is { } scope)
                {
                    Name(Read.Qualified, node.Qualified);

                    // One its file keeps is seen by no import of another's.
                    if (!fileOnly && (asked is null || Asked(Read.QualifiedIds, node.Qualified.Hash)))
                    {
                        Add(_keys.Of((int)Read.QualifiedIds, node.Qualified), new GivenId(node.Qualified, node.Id));
                    }

                    Named(Read.Trailing, Trailing(node.Qualified.Whole()), node.Qualified);
                    Scope(scope, node.MembersByReceiver ? (scopeKey, node.MembersByReceiver) : (object?)scopeKey ?? None);
                }
                else if (node.MembersByReceiver && scopeKey is { } passed)
                {
                    // A member a name written alone passes over makes the scope it is declared in one that holds such members: it is
                    // read under that scope's key, as a type whose own scope holds its members is.
                    Scope(passed, (node.Id, node.MembersByReceiver));
                }
            }

            return parts;
        }

        /// <summary>
        /// What a finding reads of one declaration, as a part of a key a file holds: its id, its file's language, its kind and
        /// its kind within it, the scope it is declared in and the scope it is, the declaration that holds it, what it takes,
        /// its value's type, what it extends, its modifiers, the scope it is kept to, its qualified name, whether it is a prototype, and the
        /// names it is exported by and the nodes its names are written onto - each the extract's own text, held by reference,
        /// never joined into a text of its own - its selectors, its templates, the names it parametrizes tests by, the chains its
        /// bases are written as, whether it is the own member of the type it extends, and whether its members are reached by a
        /// receiver alone.
        /// </summary>
        private sealed record NodePart(
            QualifiedName Id,
            string? Language,
            string Kind,
            string? SubKind,
            ScopeKey? Scope,
            ScopeKey? Own,
            QualifiedName? Parent,
            int? MinArity,
            int? MaxArity,
            string? ValueType,
            string? Returns,
            string ByReference,
            int? ByReferenceFrom,
            string Rebinds,
            string? Extends,
            string Modifiers,
            ScopeKey? SeenIn,
            QualifiedName Qualified,
            bool Prototype,
            string Exports,
            string SuffixOf,
            string Selectors,
            string Templates,
            string Bases,
            bool Joined,
            bool MembersByReceiver);

        /// <summary>One type's ranks of bases written out: each rank's ids and where it ends, so a base moved from one rank to another is a change too.</summary>
        private static string Ranks(List<string[]>? ranks) => ranks is null ? string.Empty : string.Join(RankEnd, ranks.Select(rank => string.Join(FieldEnd, rank)));

        /// <summary>What ends one rank of a type's bases written out.</summary>
        private const string RankEnd = "\u0003";

        /// <summary>What path mappings are, as a finding reads them: where each place is from, each pattern before its places, and how the lookup takes a place by its end, each told by what it is.</summary>
        private static string MappingsPart(ExtractPathMappings mappings)
            => string.Join(PartEnd, mappings.Patterns.SelectMany(mapping => (string[])[$"pattern{FieldEnd}{mapping.Pattern}", .. mapping.Places.Select(place => $"place{FieldEnd}{place}")]).Concat(EndingParts(mappings.Endings)).Prepend($"from{FieldEnd}{mappings.From}"));

        /// <summary>What the keys of a package's <c>exports</c>, or of its <c>imports</c>, give, as a finding reads it: each key before its targets, told by what it is.</summary>
        private static IEnumerable<string> ExportParts(IReadOnlyList<ExtractExport> keys)
            => keys.SelectMany(export => (string[])[$"key{FieldEnd}{export.Key}", .. export.Targets.Select(target => $"target{FieldEnd}{target}")]);

        /// <summary>How a lookup takes a path by its end, as a finding reads it: each ending's own ends and what each becomes, told by what it is; that it is code's where it says none.</summary>
        private static IEnumerable<string> EndingParts(IReadOnlyList<ExtractEnding>? endings)
            => endings is null ? ["as-code"] : endings.SelectMany(ending => (string[])["ending", .. ending.Ends.Select(end => $"ends{FieldEnd}{end}"), .. ending.Becomes.Select(becomes => $"becomes{FieldEnd}{becomes}")]);

        /// <summary>
        /// What an import is, as a finding reads it: its form, its target, the directory that is looked for from, the folder it
        /// stands under, the configuration it is named from the roots of and the lookup it is what its target's directory is loaded
        /// as by, whether TypeScript's code writes it, whether it is looked for at every level, its prefix, its filters, whether it stands in for the one before it, whether it is an export, whether it shares the
        /// imports of the file it names, whether its importers reach what it binds, whether it takes the names a file
        /// publishes, whether it is a place of a layout, whether its prefix stands for the name it shows, whether it is one
        /// of two places a name may stand at, and the qualifier whose references alone it serves - never its line, and not
        /// whether it is global, which only what every file of its language imports holds it under.
        /// </summary>
        private static string ImportPart(ExtractImport import)
            => string.Join(
                FieldEnd,
                import.Form,
                import.Target,
                import.From ?? None,
                import.Under ?? None,
                import.RootFrom ?? None,
                import.Through ?? None,
                import.TypeScript ? "typescript" : None,
                import.EveryLevel ? "every level" : None,
                import.Prefix ?? None,
                import.Show is { } show ? string.Join(',', show) : None,
                import.Hide is { } hide ? string.Join(',', hide) : None,
                import.Fallback ? "fallback" : None,
                import.Export ? "export" : None,
                import.Shares ? "shares" : None,
                import.Reexports ? "reexports" : None,
                import.Published ? "published" : None,
                import.Layout ? "layout" : None,
                import.Binds ? "binds" : None,
                import.Either ? "either" : None,
                import.Serves ?? None,
                import.Of ?? None);

        /// <summary>The names of the closed scopes <paramref name="extract"/> declares.</summary>
        private static HashSet<QualifiedName> Closed(FileExtract extract) => extract.Scopes.Where(scope => !scope.Open).Select(scope => scope.Name).ToHashSet();

        /// <summary>
        /// How long the suffixes the nodes of <paramref name="extract"/> write onto others' names are
        /// (<see cref="ExtractNode.SuffixOf"/>) - each past its <c>&amp;</c>, those they are exported by among them - shortest first.
        /// </summary>
        private static int[] SuffixLengths(FileExtract extract)
            => [.. extract.Nodes.Where(node => node.SuffixOf is not null).SelectMany(node => (string[])[node.Name, .. node.Exports ?? []]).Select(suffix => suffix.Length - 1).Distinct().Order()];

        /// <summary>
        /// The scope <paramref name="node"/> of <paramref name="file"/> is declared in, by key; whether it is its file's alone - a
        /// type or a scope whose own scope is closed is, as what it declares is; the scope whose declarations alone see it, by key;
        /// and whether it is a local of a member's body - declared in one of <paramref name="bodies"/>. What a member's body declares
        /// is seen from that body and the scopes inside it alone, whatever its extract keeps it to - a narrower scope than the
        /// one it is declared in there is none - and from the rest of its file no more than from any other.
        /// </summary>
        private static (ScopeKey? ScopeKey, bool FileOnly, ScopeKey? SeenKey, bool Local) Placed(CodeGraphFile file, ExtractNode node, HashSet<QualifiedName> closed, HashSet<QualifiedName> bodies)
        {
            var scopeKey = node.Scope is { } scope ? KeyOf(file, scope, closed) : (ScopeKey?)null;
            var local = node.Scope is { } declared && bodies.Contains(declared);

            return (
                scopeKey,
                (node.Scope is { } inClosed && closed.Contains(inClosed)) || (IsContainer(node) && closed.Contains(node.Qualified)),
                local ? scopeKey : node.SeenIn is { } seenIn ? KeyOf(file, seenIn, closed) : null,
                local);
        }

        /// <summary>
        /// The members' bodies <paramref name="extract"/> declares, by name: each closed scope it declares under the qualified name
        /// of one of its members (<see cref="ExtractScope"/>).
        /// </summary>
        private static HashSet<QualifiedName> Bodies(FileExtract extract, HashSet<QualifiedName> closed)
            => [.. extract.Nodes.Where(node => IsBody(node, closed)).Select(node => node.Qualified)];

        /// <summary>Whether the closed scope of <paramref name="node"/>'s qualified name is its body: it is a member, and the scope closed - one of <paramref name="closed"/>.</summary>
        private static bool IsBody(ExtractNode node, HashSet<QualifiedName> closed) => node.Kind == CodeNodeKinds.Member && closed.Contains(node.Qualified);

        /// <summary>What stands for nothing in a part: no name has it.</summary>
        private const string None = "\u0004";

        /// <summary>What ends one field of a part.</summary>
        private const string FieldEnd = "\u0002";

        /// <summary>What ends one part a file holds of a key.</summary>
        private const char PartEnd = '\u0001';

        /// <summary>
        /// The scope <paramref name="name"/> is from <paramref name="file"/>: that file's own where it declares it closed, and
        /// the one every file shares otherwise.
        /// </summary>
        private ScopeKey KeyOf(CodeGraphFile file, QualifiedName name)
            => _tables.Files.TryGetValue(file.Path, out var tables) && tables.Closed.Contains(name) ? ClosedKey(file.Path, name) : OpenKey(name);

        /// <summary>Whether <paramref name="file"/> sees <paramref name="declaration"/>: one that is its file's alone is seen from that file alone.</summary>
        private static bool Sees(CodeGraphFile file, Declaration declaration) => !declaration.FileOnly || ReferenceEquals(declaration.File, file);

        /// <summary>
        /// Whether <paramref name="from"/> sees <paramref name="declaration"/>: from its file, and - where it is kept to a
        /// scope - from that scope, or a scope inside it, as the scopes <paramref name="from"/> is written in climb. But a member
        /// reached by a receiver alone (<see cref="ByReceiver"/>) sees, of what its own scope keeps to itself, its type's members
        /// alone - never what a namespace TypeScript merges with its type into that scope keeps to the namespace - as a name it
        /// writes alone finds nothing of that scope (<see cref="Scoped"/>).
        /// </summary>
        private bool Sees(Declaration from, Declaration declaration)
            => Sees(from.File, declaration)
                && (declaration.SeenKey is not { } seen
                    || (Chain(from).Contains(seen) && !(seen == from.ScopeKey && ByReceiver(from) && !ByReceiver(declaration))))
                && InProject(from, declaration)
                && Accessible(from, declaration);

        /// <summary>
        /// Whether <paramref name="declaration"/> is of the code <paramref name="from"/>'s project compiles against: of a project
        /// that may build its file and of the projects those reference (<see cref="InProjects"/>), and, where its file is read
        /// under build units, of a unit that file sees (<see cref="InUnits"/>). Of one in <paramref name="from"/>'s own file, always.
        /// </summary>
        private bool InProject(Declaration from, Declaration declaration)
            => ReferenceEquals(from.File, declaration.File) || (InProjects(from, declaration) && InUnits(from.File, declaration));

        /// <summary>
        /// Whether <paramref name="declaration"/> is of the code <paramref name="from"/>'s project compiles against, where both
        /// their languages bind names in their project alone (<see cref="ICodeGraphExtractor.BindsInProject"/>): its file is of
        /// a project that builds <paramref name="from"/>'s, or of one such a project references, at any remove
        /// (<see cref="CodeProjectsSeen"/>). Of any other, and of one in <paramref name="from"/>'s own file, always.
        /// </summary>
        private bool InProjects(Declaration from, Declaration declaration)
        {
            if (ReferenceEquals(from.File, declaration.File))
            {
                return true;
            }

            Touch(Read.Projects, string.Empty);
            return _projectsSeen.Sees(from.File.Path, from.File.Language, declaration.File.Path, declaration.File.Language);
        }

        /// <summary>
        /// Whether <paramref name="declaration"/> is of a build unit <paramref name="file"/> sees, where that file is read under
        /// build units beside the graph (<see cref="FileExtract.Sees"/>) - a side of a change read by its text alone, whose
        /// compiler binds a name to what its own units and those their builds reference declare, never to another's. Of one its
        /// language names no unit of (<see cref="ICodeGraphExtractor.UnitOf"/>) - a namespace, a declaration of a file no build
        /// binds - and from a file that may see any, always. What a file sees is read once, however many names it writes.
        /// </summary>
        private bool InUnits(CodeGraphFile file, Declaration declaration)
        {
            if (file.Extract?.Sees is not { } sees
                || declaration.File.Language is not { } language
                || CodeGraphExtractors.OfThisBuild.Find(language)?.UnitOf(declaration.Text) is not { } unit)
            {
                return true;
            }

            if (!_unitsSeen.TryGetValue(file, out var seen))
            {
                _unitsSeen[file] = seen = sees.ToHashSet(StringComparer.Ordinal);
            }

            return seen.Contains(unit);
        }

        /// <summary>
        /// What <paramref name="reference"/>, made from <paramref name="from"/>, names where nothing its file sees does: each
        /// declaration of its name the reference takes, of a file whose names its file shares, in its project and accessible
        /// from it, but of a build unit its file does not see (<see cref="InUnits"/>) - what the reference may name where the
        /// records its file's units were told by are not what its compiler reads now. None from a file that may see any.
        /// </summary>
        private IReadOnlyList<Declaration> OfUnitsUnseen(Declaration from, ExtractReference reference)
            => from.File.Extract?.Sees is null ? []
                : Candidates(from, reference.Name, target => Takes(from, reference, target, imported: false) && Sees(from.File, target), unitsSeen: false);

        /// <summary>
        /// Whether <paramref name="from"/> may name <paramref name="declaration"/> where both their languages keep what is private
        /// to the type that holds it (<see cref="ICodeGraphExtractor.PrivateToType"/>): of it, and of each type it is declared in
        /// at any depth, one that is <see cref="CodeModifiers.Private"/> is named only from code written in what holds it - a
        /// part of that, or a type declared in it (<see cref="WrittenIn"/>). Of any other, always.
        /// </summary>
        private bool Accessible(Declaration from, Declaration declaration)
        {
            if (from.File.Language is not { } language || declaration.File.Language is not { } other || !PrivateTo.Value.Contains(language) || !PrivateTo.Value.Contains(other))
            {
                return true;
            }

            var owners = TablesOf(declaration.File).Owners;
            var walked = new HashSet<QualifiedName>();

            for (var at = declaration; ;)
            {
                if (at.Node.Parent is not { } holder)
                {
                    return true;
                }

                if (at.Node.Modifiers.Contains(CodeModifiers.Private, StringComparer.Ordinal) && !WrittenIn(from, holder))
                {
                    return false;
                }

                Touch(Read.Id, holder);

                if (!walked.Add(holder) || !owners.TryGetValue(holder, out var next))
                {
                    return true;
                }

                at = next;
            }
        }

        /// <summary>The implementations whose code keeps what is private to the type that holds it (<see cref="ICodeGraphExtractor.PrivateToType"/>).</summary>
        private static readonly Lazy<HashSet<string>> PrivateTo = new(() => CodeGraphExtractors.OfThisBuild.All.Where(extractor => extractor.PrivateToType).Select(extractor => extractor.Language).ToHashSet(StringComparer.Ordinal));

        /// <summary>Whether <paramref name="path"/> is under the directory <paramref name="directory"/>, the tree's root as empty: a scope import a file declares for its directory's subtree.</summary>
        private static bool Under(string path, string directory)
            => directory.Length == 0 || path.StartsWith(directory, StringComparison.Ordinal);

        private static ScopeKey KeyOf(CodeGraphFile file, QualifiedName name, HashSet<QualifiedName> closed)
            => closed.Contains(name) ? ClosedKey(file.Path, name) : OpenKey(name);

        private static ScopeKey OpenKey(QualifiedName name) => new(null, name);

        private static ScopeKey ClosedKey(string path, QualifiedName name) => new(path, name);
    }

    /// <summary>
    /// Whether two declarations take the same parameters, as far as their counts say: both called or neither, and the same
    /// most arguments - a default one gives and the other does not changes no parameter.
    /// </summary>
    private static bool TakeAlike(ExtractNode one, ExtractNode other)
        => (one.MinArity is null) == (other.MinArity is null) && one.MaxArity == other.MaxArity;

    /// <summary>
    /// <paramref name="found"/> with each declaration that has no body left out where one with a body, of its language,
    /// qualified name and parameters, is among them: a prototype found beside the definition it declares is that
    /// definition, as <c>declares</c> binds them.
    /// </summary>
    private static IReadOnlyList<Declaration> Bodied(IReadOnlyList<Declaration> found)
        => found.Any(declaration => declaration.Node.Prototype) && found.Any(declaration => !declaration.Node.Prototype)
            ? [.. found.Where(declaration => !declaration.Node.Prototype || !found.Any(body => !body.Node.Prototype && Declared(declaration, body)))]
            : found;

    /// <summary>Whether <paramref name="prototype"/>, a declaration with no body, declares <paramref name="body"/>: of one language, one qualified name, and taking alike.</summary>
    private static bool Declared(Declaration prototype, Declaration body)
        => body.File.Language == prototype.File.Language && body.Node.Qualified == prototype.Node.Qualified && TakeAlike(body.Node, prototype.Node);

    /// <summary>
    /// Whether <paramref name="node"/> is what a CSS module keeps to itself and exports - a class, an id, keyframes the
    /// module renames, which a script reaches by the names it is exported by (<see cref="ExtractNode.Exports"/>) and no
    /// class markup writes reaches by its own.
    /// </summary>
    private static bool Renamed(ExtractNode node) => CodeSubKinds.IsData(node.SubKind) && node.SeenIn is not null && node.Exports is not null;

    /// <summary>Whether a reference of <paramref name="kind"/> names a base of the type it is made in.</summary>
    internal static bool IsBase(string kind) => kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements or CodeEdgeKinds.MixesIn;

    /// <summary>
    /// Whether <paramref name="target"/> is something <paramref name="reference"/> can name: of a kind its edge reaches, and
    /// taking its arity. A node of data - a configuration key, an element, a node a style sheet declares
    /// (<see cref="CodeSubKinds"/>) - is reached only by a reference that says it names one: a selector a rule, a key
    /// qualifier a key, a style sheet's variable, mixin, function, keyframes or font face qualifier its kind - and a fixture
    /// qualifier a fixture - (<see cref="CodeSubKinds.ReachedBy"/>), each of the kind it names alone; a use through an import's prefix whatever
    /// the file it imports declares; and a use an import makes visible (<paramref name="imported"/>) by a name the file
    /// that declares the node exports it by - <c>import { btn } from './x.module.css'</c> as <c>styles.btn</c> is, and a
    /// node standing for a suffix written onto others' (<see cref="ExtractNode.SuffixOf"/>), which no name finds but one
    /// it was matched to stand for - never one that names it by its name alone, as code names code; and a reference to a
    /// node of its own file by its id (<see cref="CodeQualifierKinds.Own"/>) reaches that node, whatever it is: the one
    /// place that says what a reference may reach. What a CSS module keeps to itself and exports - a class, an id,
    /// keyframes (<see cref="Renamed"/>) - is reached by its name only from a node of a style sheet, its own sheet's
    /// <c>composes</c> or <c>@extend</c>: the module renames it, so a class markup writes - a component's
    /// <c>class="red"</c> beside its <c>&lt;style module&gt;</c> - reaches none of it; its exports do, through an import; and from a
    /// file that keeps its names' kinds apart (<see cref="FileExtract.KindsApart"/>) a call reaches what takes arguments alone, a use a
    /// value alone and a new a type alone - none of them the other's kind, a call and a use never a type. A use that asks whether a
    /// value of its name is there (<see cref="ExtractReference.Probe"/>) reaches a value alone. A base is never the type it is a base of: a
    /// Python class named as the one it imports and is built on is built on that one, and a C++ template on itself of other arguments says nothing.
    /// </summary>
    /// <param name="from">The declaration the reference is made in.</param>
    /// <param name="reference">The reference.</param>
    /// <param name="target">A declaration it may name.</param>
    /// <param name="imported">Whether the declaration is what an import makes visible.</param>
    private static bool Takes(Declaration from, ExtractReference reference, Declaration target, bool imported)
    {
        // A reference to a node of its own file by id names that node, whatever kind it is.
        if (reference.Qualifier?.Kind == CodeQualifierKinds.Own)
        {
            return true;
        }

        if (CodeSubKinds.ReachedBy(reference.Qualifier?.Kind) is { } reached)
        {
            return target.Node.Kind == CodeNodeKinds.Member && target.Node.SubKind == reached
                && (!Renamed(target.Node) || CodeSubKinds.IsData(from.Node.SubKind));
        }

        if (CodeSubKinds.IsData(target.Node.SubKind)
            && (reference.Kind != CodeEdgeKinds.Uses
                || !(reference.Qualifier?.Kind == CodeQualifierKinds.Prefix
                    || (imported && (target.Node.SuffixOf is not null || target.Node.Exports?.Contains(reference.Name, StringComparer.Ordinal) == true)))))
        {
            return false;
        }

        // A file that keeps its names' kinds apart calls what takes arguments alone and reads a value alone: neither a type - which a new
        // and a type's place name - nor a member of the other kind (FileExtract.KindsApart).
        if (from.File.Extract is { KindsApart: true } && reference.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Uses)
        {
            // PHP gives a type one method of a name, which a call reaches whatever it is given (FileExtract.ByDeclaration).
            return reference.Kind == CodeEdgeKinds.Calls ? IsFunction(target) && (from.File.Extract.ByDeclaration || target.Node.TakesArity(reference.Arity)) : IsValue(target);
        }

        return reference.Kind switch
        {
            CodeEdgeKinds.Calls => (target.Node.Kind == CodeNodeKinds.Member && target.Node.TakesArity(reference.Arity)) || target.Node.Kind == CodeNodeKinds.Type,
            CodeEdgeKinds.Uses when reference.Probe => IsValue(target),
            CodeEdgeKinds.Uses => target.Node.Kind is CodeNodeKinds.Member or CodeNodeKinds.Type,
            // A private method is its class's alone, which none of its name overrides.
            CodeEdgeKinds.Overrides => target.Node is { Kind: CodeNodeKinds.Member, Extends: null } && target.Node.TakesArity(reference.Arity)
                && !(from.File.Extract is { ByDeclaration: true } && target.Node.Modifiers.Contains(CodeModifiers.Private, StringComparer.Ordinal)),
            CodeEdgeKinds.ProjectReference => target.Node.Kind == CodeNodeKinds.Project,
            _ => target.Node.Kind == CodeNodeKinds.Type && !(IsBase(reference.Kind) && target.Id == from.Id),
        };
    }

    /// <summary>Whether <paramref name="declaration"/> is a type or a scope: what a qualifier may name to be looked in.</summary>
    private static bool IsContainer(Declaration declaration) => IsContainer(declaration.Node);

    private static bool IsContainer(ExtractNode node) => node.Kind is CodeNodeKinds.Type or CodeNodeKinds.Namespace;

    /// <summary>
    /// Whether <paramref name="node"/>, placed by its file as <paramref name="fileOnly"/> says, is a key the files of the tree
    /// may see - a document's, or one of an assembly's metadata (<see cref="IsMetadataKey"/>), each of which the keys' join
    /// links - and not one its file keeps to itself, as an MSBuild project keeps its own properties.
    /// </summary>
    private static bool IsKey(ExtractNode node, bool fileOnly) => node.SubKind == CodeSubKinds.Key && !fileOnly;

    /// <summary>
    /// How the reading of <paramref name="file"/>'s language compares the names it declares (<see cref="ICodeGraphExtractor.NameCaseOf"/>);
    /// null where no reading of this build reads it or none of its names is compared by a fold.
    /// </summary>
    private static NameCase? Folding(CodeGraphFile file)
        => file.Language is { } language && CodeGraphExtractors.OfThisBuild.Find(language)?.NameCaseOf(file.Path) is { IgnoresAny: true } names ? names : null;

    /// <summary>
    /// What every fold makes of the name of <paramref name="node"/> alike (<see cref="NameCase.Key"/>), where its reading's rule
    /// (<paramref name="folding"/>) compares it by a fold and any file sees it (<paramref name="fileOnly"/> false) - a key a
    /// <c>.props</c> declares, which MSBuild reads in any case; null otherwise: the one rule of which declarations
    /// <see cref="LinkTables.Folded"/> holds, and which the link's parts keep under <see cref="Read.Folded"/>.
    /// </summary>
    private static string? FoldedName(NameCase? folding, ExtractNode node, bool fileOnly)
        => folding is not null && !fileOnly && folding.IgnoresCaseOf(node.Kind, node.SubKind, node.Scope?.Whole()) ? NameCase.Key(node.Name) : null;

    /// <inheritdoc cref="FoldedName(NameCase?, ExtractNode, bool)"/>
    private static string? FoldedName(NameCase? folding, Declaration declaration) => FoldedName(folding, declaration.Node, declaration.FileOnly);

    /// <summary>
    /// Whether <paramref name="node"/> is a key the files of the tree may see (<see cref="IsKey"/>) that one of its own file's
    /// projects holds - <paramref name="projects"/> the ids of those its file declares (<see cref="ProjectsOf"/>): a key of the
    /// assembly's metadata, which its code reads by the key's name.
    /// </summary>
    private static bool IsMetadataKey(ExtractNode node, bool fileOnly, IReadOnlySet<QualifiedName> projects)
        => IsKey(node, fileOnly) && node.Parent is { } parent && projects.Contains(parent);

    /// <summary>The ids of the project nodes <paramref name="extract"/> declares.</summary>
    private static HashSet<QualifiedName> ProjectsOf(FileExtract extract) => [.. extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Project).Select(node => node.Id)];

    /// <summary>
    /// Whether <paramref name="declaration"/> is a function: a member a call is made of by its arguments, which a constructor function is.
    /// What a call alone reaches from a file that keeps its names' kinds apart (<see cref="Takes"/>), as a value is what a use does.
    /// </summary>
    private static bool IsFunction(Declaration declaration) => declaration.Node is { Kind: CodeNodeKinds.Member, MinArity: not null };

    /// <summary>
    /// Whether <paramref name="declaration"/> is a value: a member no call is made of by its arguments - a field, a property, an event, a
    /// constant, an enum's case. What a use alone reaches from a file that keeps its names' kinds apart (<see cref="Takes"/>), as a function
    /// is what a call does.
    /// </summary>
    private static bool IsValue(Declaration declaration)
        => declaration.Node is { Kind: CodeNodeKinds.Member, MinArity: null, MaxArity: null };

    /// <summary>One declaration of each id among <paramref name="declarations"/>: a type of several parts is one target.</summary>
    private static IReadOnlyList<Declaration> Distinct(IEnumerable<Declaration> declarations)
        => [.. declarations.DistinctBy(declaration => declaration.Id)];

    private static void Add<T>(Dictionary<string, List<T>> into, string key, T value)
    {
        if (!into.TryGetValue(key, out var values))
        {
            into[key] = values = [];
        }

        values.Add(value);
    }

    private static void Add<T>(Dictionary<QualifiedName, List<T>> into, QualifiedName key, T value)
    {
        if (!into.TryGetValue(key, out var values))
        {
            into[key] = values = [];
        }

        values.Add(value);
    }

    /// <summary>Whether <paramref name="qualified"/> ends with <paramref name="written"/> at a name's boundary.</summary>
    private static bool EndsWithName(string qualified, string written)
        => qualified.Length > written.Length
            && qualified.EndsWith(written, StringComparison.Ordinal)
            && !IsNamePart(qualified[qualified.Length - written.Length - 1]);

    /// <summary>
    /// The run of a name's characters <paramref name="name"/> ends with: what every qualified name that ends with it at a
    /// name's boundary ends with too.
    /// </summary>
    private static string Trailing(string name)
    {
        var start = name.Length;

        while (start > 0 && IsNamePart(name[start - 1]))
        {
            start--;
        }

        return name[start..];
    }

    /// <summary>
    /// The key a name of dots is also held under: the name it ends with, past its last dot, after a mark no name holds - what
    /// a chain written as links reads where no declaration is named as the chain's names write (<see cref="Linking"/>), so a
    /// declaration of that name come, gone or changed finds the chain again.
    /// </summary>
    private static string DottedEnd(string name) => $"\u0005{name[(name.LastIndexOf('.') + 1)..]}";

    /// <summary>Whether <paramref name="character"/> is one a name is made of, and no boundary between two.</summary>
    private static bool IsNamePart(char character) => char.IsLetterOrDigit(character) || character is '_' or '$';

    /// <summary>The last part of a dotted name: a type's own name, as an extension names the type it extends.</summary>
    private static string SimpleName(string written) => written[(written.LastIndexOf('.') + 1)..];

    /// <summary>The last part of a dotted name a name holds, read from its own parts.</summary>
    private static string SimpleName(QualifiedName written) => written.PastLastDot();

    /// <summary>How names are told apart by the text they write, where their order is read.</summary>
    private static readonly Comparer<QualifiedName> ByText = Comparer<QualifiedName>.Create((one, other) => string.CompareOrdinal(one.Whole(), other.Whole()));

}

/// <summary>One file of a tree, as the linker is given it.</summary>
/// <param name="Path">Its path, relative to the tree's root with forward separators.</param>
/// <param name="Language">The implementation that read it; <see langword="null"/> where none did.</param>
/// <param name="Extract">Its extract, where its declarations are kept; <see langword="null"/> where the file is a node and nothing more.</param>
public sealed record CodeGraphFile(string Path, string? Language, FileExtract? Extract)
{
    /// <summary>Its extract where it is kept on the disk; null where it is held here.</summary>
    private CodeGraphKeptExtract? Stored { get; init; }

    /// <summary>Its extract, where its declarations are kept; <see langword="null"/> where the file is a node and nothing more.</summary>
    public FileExtract? Extract
    {
        get => Stored is null ? field : Stored.Value;
        init => (Stored, field) = (null, value);
    }
    = Extract;

    /// <summary>A file whose extract is <paramref name="stored"/> on the disk, read where it is asked.</summary>
    internal static CodeGraphFile Kept(string path, string? language, CodeGraphKeptExtract stored) => new(path, language, null) { Stored = stored };

    /// <summary>
    /// Of a project file, each generator its build runs that no table names (<see cref="ICodeGraphResolver.GeneratingAsync"/>), said - one a
    /// package, an <c>Analyzer</c>, a project built as one or an SDK of no one's but Microsoft's declares, one of .NET's own
    /// the table does not name, and what could not be read of those - in order, each once: the types and members it writes
    /// are the repository's, though no file of the tree holds them. <see langword="null"/> where it runs none, and of every
    /// other file.
    /// </summary>
    public IReadOnlyList<string>? Generators { get; init; }
}

/// <summary>One directed edge of a graph.</summary>
/// <param name="From">The id of the node it leaves.</param>
/// <param name="To">The id of the node it reaches.</param>
/// <param name="Kind">One of <see cref="CodeEdgeKinds.All"/>.</param>
/// <param name="Line">The line of the source file it was seen at.</param>
/// <param name="Confidence">How sure it is: one of <see cref="CodeConfidences.All"/>.</param>
public sealed record CodeEdge(string From, string To, string Kind, int Line, string Confidence);

/// <summary>One node of a linked graph: its id, its kind and every file a part of it is declared in.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind">One of <see cref="CodeNodeKinds"/>.</param>
/// <param name="Paths">The files that declare it: one, or each of a type's parts; none of a set of files, which are asked of it.</param>
public sealed record CodeGraphSymbol(string Id, string Kind, IReadOnlyList<string> Paths)
{
    /// <summary>The names a file is known by besides its path, where a project gives it some; <see langword="null"/> for every other node.</summary>
    public CodeFileNames? Names { get; init; }

    /// <summary>What a set of files holds (<see cref="CodeNodeKinds.Files"/>); <see langword="null"/> for every other node.</summary>
    public CodeFileSet? Set { get; init; }
}

/// <summary>What linking one tree gave.</summary>
/// <param name="Symbols">Every node: each file's, and each declaration's, a declaration of several parts once.</param>
/// <param name="Edges">Every edge, each once, in the one order of edges (<see cref="KeptOutput.EdgeOrder"/>).</param>
/// <param name="External">For each node, in ordinal order of their ids, how many of its references named nothing the repository declares.</param>
/// <param name="References">How many references were found: every one by a whole link, those a change could have changed by a link made again.</param>
public sealed record CodeGraphLinked(
    IReadOnlyCollection<CodeGraphSymbol> Symbols,
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyDictionary<string, int> External,
    int References)
{
    /// <summary>
    /// For each node, the signs its references - and, of a file's node, its imports - gave of what the graph does not see where they
    /// are made (<see cref="CodeGraphLimit.Signs"/>), each once, in ordinal order, the nodes in ordinal order of their ids: why a reference
    /// counted external named nothing, why one was left candidates, an import taken as several places. A node that gave none is not here.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Signs { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    private CodeGraphLinker.LinkMemory? _memory;

    /// <summary>What the link keeps for one made again from it (<see cref="CodeGraphLinker.Relink"/>), until it is let go (<see cref="Forget"/>).</summary>
    internal CodeGraphLinker.LinkMemory? Memory
    {
        get => _memory;
        init => _memory = value;
    }

    /// <summary>
    /// Lets go of what the link keeps for one made again from it - what each finding read, about a third of all it holds -
    /// whoever still holds the link: a tree whose lookups are being written is linked from those next. What the link answers
    /// stays, and one asked to be made again from it links every file.
    /// </summary>
    internal void Forget() => _memory = null;

    /// <summary>
    /// What a link made again changed of what the link it was made from answered, by key (<see cref="LinkChange"/>); none of a
    /// whole link, which changed all it answers.
    /// </summary>
    internal LinkChange? Change { get; init; }

    /// <summary>
    /// The node of <paramref name="id"/> the link holds, read by its id alone (<see cref="CodeGraphLinker.LinkedSymbols.Of"/>):
    /// a step in the depth of a map; none where it holds none. What a link made again is written by, key by key
    /// (<see cref="Change"/>), so only of a link the linker made.
    /// </summary>
    /// <param name="id">The node's id.</param>
    /// <exception cref="InvalidOperationException">The link was made otherwise than by the linker.</exception>
    internal CodeGraphSymbol? SymbolOf(string id)
        => ByKeys.Of(id);

    /// <summary>
    /// The edge the link holds at <paramref name="place"/> - its ends, its kind and its line - as sure as it holds it, read by
    /// its place alone (<see cref="KeptOutput.EdgeAt"/>); none where it holds none. Only of a link the linker made.
    /// </summary>
    /// <param name="place">The edge's place.</param>
    /// <exception cref="InvalidOperationException">The link was made otherwise than by the linker.</exception>
    internal CodeEdge? EdgeAt((string From, string To, string Kind, int Line) place)
        => ByKeys.Output.EdgeAt(place);

    /// <summary>Every owner of a part of what the link answers (<see cref="PartOf"/>), each once: each file, then each node that is its own, both in ordinal order. Only of a link the linker made.</summary>
    /// <exception cref="InvalidOperationException">The link was made otherwise than by the linker.</exception>
    internal IEnumerable<LinkOwner> Owners => ByKeys.Owners();

    /// <summary>
    /// The part of what the link answers that is <paramref name="owner"/>'s, read by its nodes alone: they, each edge that
    /// leaves one, and their counts and signs; null where the link holds no node of it. The parts of <see cref="Owners"/> are
    /// all it answers, each thing once. Only of a link the linker made.
    /// </summary>
    /// <param name="owner">The owner.</param>
    /// <exception cref="InvalidOperationException">The link was made otherwise than by the linker.</exception>
    internal LinkPart? PartOf(LinkOwner owner)
    {
        if (ByKeys.NodesOf(owner) is not { Count: > 0 } nodes)
        {
            return null;
        }

        var output = ByKeys.Output;

        return new LinkPart(
            owner,
            nodes,
            [.. nodes.SelectMany(node => output.EdgesFrom(node.Id))],
            [.. nodes.Where(node => output.External.ContainsKey(node.Id)).Select(node => KeyValuePair.Create(node.Id, output.External[node.Id]))],
            [.. nodes.Where(node => output.Signs.ContainsKey(node.Id)).Select(node => KeyValuePair.Create(node.Id, output.Signs[node.Id]))]);
    }

    private CodeGraphLinker.LinkedSymbols ByKeys => Symbols as CodeGraphLinker.LinkedSymbols ?? throw new InvalidOperationException("a link is read by its keys where the linker made it");

    /// <summary>
    /// Whether the link holds <paramref name="edge"/> whole: an edge of its ends, its kind and its line, as sure as it says -
    /// the one way an edge is asked of a link. <see cref="Edges"/> as the linker makes them are a set in the one order of
    /// edges (<see cref="KeptOutput.InOrder"/>), which holds one edge at a place and reads the place alone, so a set's own
    /// look finds an edge of the place however sure it is; here the edge at the place is found in a step in the depth of the
    /// set and compared whole. Edges given otherwise - a link made again by <see langword="with"/> - are compared whole each.
    /// </summary>
    /// <param name="edge">The edge asked.</param>
    public bool Holds(CodeEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);

        return KeptOutput.InOrder(Edges) is { } set
            ? set.TryGetValue(edge, out var held) && held == edge
            : Edges.Any(held => held == edge);
    }

    /// <summary>
    /// How many of <see cref="Edges"/> are of each kind, by kind in ordinal order, as the link keeps them from link to link
    /// (<see cref="KeptOutput.Kinds"/>); none of a link made otherwise than by the linker, whose edges are counted where asked.
    /// </summary>
    internal IReadOnlyDictionary<string, int>? Kinds { get; init; }

    /// <summary>
    /// How many of <see cref="Symbols"/> other than files' are of each scheme (<see cref="CodeGraphIds.Scheme"/>) - each
    /// declared id's and each set's - by scheme in ordinal order, as the link keeps them from link to link; none of a link
    /// made otherwise than by the linker.
    /// </summary>
    internal IReadOnlyDictionary<string, int>? Schemes { get; init; }

    /// <summary>Whether the rounds of its bases came back to bases an earlier round found, rather than to a round that moved none: what it then holds is of the very rounds it ran.</summary>
    internal bool Cycled { get; init; }

    /// <summary>
    /// How many links of chains of names the link stepped (<see cref="ExtractQualifier.Link"/>): each once for each
    /// declaration, chain before it and name - two statements that write one chain step it once - and again for each round
    /// of the bases that might move what it comes to.
    /// </summary>
    internal int ChainLinks { get; init; }

    /// <summary>What a link of a part found, read and gave otherwise than the one it is made from (<see cref="CodeGraphLinker.LinkGrowth"/>); none of a link of a whole tree.</summary>
    internal CodeGraphLinker.LinkGrowth? Grown { get; init; }

    /// <summary>
    /// The join of the files the link made, kept while the link is: what a set's files are found
    /// by, so the tree is joined once. Kept in memory
    /// alone, as <see cref="Memory"/> is: a graph read back from the store holds none.
    /// </summary>
    internal CodeFileJoin? Join { get; init; }

    /// <summary>
    /// How many files the walks of what a file imported makes visible visited - itself and each file it exports, in turn:
    /// each once for each file and name it is asked for, however many references ask it.
    /// </summary>
    internal int ExposedFiles { get; init; }

    /// <summary>
    /// How many files the link placed the declarations of and gave their share of its tables (<see cref="CodeGraphLinker.FileTables"/>):
    /// every file of a whole link; of one made again (<see cref="CodeGraphLinker.Relink"/>), each a change touched alone -
    /// come or changed - whatever else the tree holds.
    /// </summary>
    internal int Tabled { get; init; }

    /// <summary>
    /// How many references the link looked at to find or keep what they found: in each round of the bases, each base's
    /// reference that might find otherwise than it kept - every one of a whole link each round - and each other reference
    /// that might, once. Of a link made again (<see cref="CodeGraphLinker.Relink"/>): each of the files a change touched, each
    /// whose finding read what the change altered or what moved among the bases, and each base's it found otherwise in a round
    /// before - found by what they read, whatever else the tree holds.
    /// </summary>
    internal int Looked { get; init; }

    /// <summary>
    /// How many files' references the link took what they found of, as their part of what it answers (<see cref="OwnedOutput"/>):
    /// every file with an extract of a whole link; of one made again (<see cref="CodeGraphLinker.Relink"/>), each a change
    /// touched and each one of whose references it found or kept otherwise, whatever else the tree holds.
    /// </summary>
    internal int Taken { get; init; }

    /// <summary>
    /// How many parts of the passes made of each file alone and of each node the link made (<see cref="OutputOwner.FilePasses"/>,
    /// and the node's own - its dispatches, its tests, its parts, its documents): each of every file and node of a whole link;
    /// of one made again (<see cref="CodeGraphLinker.Relink"/>), each of a file the change touched, each part whose reads it
    /// altered, and the said edges of each file that says one first now or did before - found by what they read, whatever
    /// else the tree holds.
    /// </summary>
    internal int Passed { get; init; }

    /// <summary>
    /// How many files the link read into its tree (<see cref="CodeGraphLinker.LinkTree"/>): every file of a whole link; of one
    /// made again, each file the change gave - come or changed -, whatever else the tree holds.
    /// </summary>
    internal int Placed { get; init; }
}

/// <summary>
/// What a link made again (<see cref="CodeGraphLinker.Relink"/>) changed of what the link it was made from answered, by key:
/// every key whose value differs - a node, an edge, a node's count of references that named nothing, a node's signs - and
/// none whose value is what it was, whatever of it was made again (<see cref="Between"/>). What it answers is read again by these
/// keys alone (<see cref="CodeGraphLinker.LinkedSymbols.Of"/>, <see cref="KeptOutput.EdgeAt"/>), so what is written of it
/// is written by its change.
/// </summary>
/// <param name="Nodes">The id of each node that came, went or changed.</param>
/// <param name="Edges">The place of each edge that came, went or was made otherwise sure: its ends, its kind and its line.</param>
/// <param name="External">Each node whose count of references that named nothing the repository declares moved.</param>
/// <param name="Signs">Each node whose signs moved.</param>
internal sealed record LinkChange(
    IReadOnlyCollection<string> Nodes,
    IReadOnlyCollection<(string From, string To, string Kind, int Line)> Edges,
    IReadOnlyCollection<string> External,
    IReadOnlyCollection<string> Signs)
{
    /// <summary>
    /// What a link that answers <paramref name="nodes"/> and <paramref name="output"/> changed of the one <paramref name="was"/>
    /// keeps: of the keys it made again, each whose value there is another - a file bound again to what it was bound to
    /// moves none -, a lookup in each of the two a key, never one for the rest of what they hold.
    /// </summary>
    /// <param name="was">What the link it was made from keeps.</param>
    /// <param name="nodes">Every node it holds.</param>
    /// <param name="output">What it answered of each owner.</param>
    /// <param name="ids">The id of each node it made again.</param>
    /// <param name="edges">The place of each edge it made again.</param>
    /// <param name="external">Each node whose count of references that named nothing it made again.</param>
    /// <param name="signs">Each node whose signs it made again.</param>
    internal static LinkChange Between(CodeGraphLinker.LinkMemory was, CodeGraphLinker.LinkedSymbols nodes, KeptOutput output, IEnumerable<string> ids, IEnumerable<(string From, string To, string Kind, int Line)> edges, IEnumerable<string> external, IEnumerable<string> signs)
    {
        var before = new CodeGraphLinker.LinkedSymbols(was.Tree.Files, was.Tables, was.Join, was.Output, was.Symbols);

        var change = new LinkChange(
            [.. Work.Each(ids.Distinct(StringComparer.Ordinal)).Where(id => !Alike(before.Of(id), nodes.Of(id)))],
            [.. Work.Each(edges.Distinct()).Where(place => was.Output.EdgeAt(place) != output.EdgeAt(place))],
            [.. Work.Each(external.Distinct(StringComparer.Ordinal)).Where(id => was.Output.External.GetValueOrDefault(id) != output.External.GetValueOrDefault(id))],
            [.. Work.Each(signs.Distinct(StringComparer.Ordinal)).Where(id => !(was.Output.Signs.GetValueOrDefault(id) ?? []).SequenceEqual(output.Signs.GetValueOrDefault(id) ?? [], StringComparer.Ordinal))]);

        // A node come to be another's, or its own, takes its edges with it: the part it leaves moved, and the one it joins.
        var leaves = change.Nodes.Concat(change.Edges.Select(edge => edge.From)).Concat(change.External).Concat(change.Signs).Distinct(StringComparer.Ordinal);
        return change with { Owners = [.. Work.Each(leaves).SelectMany(id => new[] { before.OwnerOf(id), nodes.OwnerOf(id) }).OfType<LinkOwner>().Distinct().Order()] };
    }

    /// <summary>Each owner whose part (<see cref="CodeGraphLinked.PartOf"/>) is another, one whose part came or is gone among them, in order: no other's moved.</summary>
    internal IReadOnlyList<LinkOwner> Owners { get; private init; } = [];

    /// <summary>Whether <paramref name="one"/> and <paramref name="other"/>, the nodes of one id, are the same in all they say; both none too.</summary>
    internal static bool Alike(CodeGraphSymbol? one, CodeGraphSymbol? other)
        => one is null || other is null
            ? one is null && other is null
            : one.Kind == other.Kind && one.Set?.Id == other.Set?.Id && one.Paths.SequenceEqual(other.Paths, StringComparer.Ordinal)
                && (one.Names?.Copied ?? []).SequenceEqual(other.Names?.Copied ?? [], StringComparer.Ordinal)
                && (one.Names?.Embedded ?? []).SequenceEqual(other.Names?.Embedded ?? [], StringComparer.Ordinal);
}

/// <summary>
/// Whose a part of what a link answers is: a file's, or a node's own. By one rule (<see cref="Of(CodeGraphSymbol)"/>): a node one file
/// alone declares is that file's, the file's own node among them; any other - a type of several files' parts, a namespace, a set of
/// files or of candidates, what only generated code declares - is its own. An edge, a count and signs are of the node
/// they leave or are of.
/// </summary>
/// <param name="OfFile">Whether it is a file.</param>
/// <param name="Name">The file's path, else the node's id.</param>
internal readonly record struct LinkOwner(bool OfFile, string Name) : IComparable<LinkOwner>
{
    /// <summary>Whose <paramref name="node"/> is.</summary>
    public static LinkOwner Of(CodeGraphSymbol node) => node.Paths is [var path] ? new(true, path) : new(false, node.Id);

    /// <summary>Files first, then nodes, each by name in ordinal order.</summary>
    public int CompareTo(LinkOwner other) => OfFile != other.OfFile ? (OfFile ? -1 : 1) : string.CompareOrdinal(Name, other.Name);
}

/// <summary>The part of what a link answers that is one owner's (<see cref="CodeGraphLinked.PartOf"/>).</summary>
/// <param name="Owner">Whose it is.</param>
/// <param name="Nodes">Its nodes, by id in ordinal order.</param>
/// <param name="Edges">Each edge that leaves one of them, in the one order of edges (<see cref="KeptOutput.EdgeOrder"/>).</param>
/// <param name="External">How many references of each of them named nothing the repository declares, by id; one of none is not here.</param>
/// <param name="Signs">The signs of each of them, by id; one given none is not here.</param>
internal sealed record LinkPart(
    LinkOwner Owner,
    IReadOnlyList<CodeGraphSymbol> Nodes,
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyList<KeyValuePair<string, int>> External,
    IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> Signs);
