using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What an implementation of <see cref="ICodeGraphExtractor"/> makes of one file: language-neutral, the model of the graph
/// and nothing of any language - its declarations, the scopes they are put in, what the file imports, what an address
/// means, the references it makes by name, unresolved, the strings and the paths its code holds and what a project takes
/// in, and the marks of its declarations - a prototype, a test and what a runner lists it by, a part of a declaration
/// another file holds the rest of - of generated code and of what it cannot bind, which the core reads without knowing
/// why they were set.
/// </summary>
/// <remarks>
/// The linker resolves every reference by the same steps for every language - the qualifier's scope, the enclosing
/// scopes from the inside out, the imports in order, the repository by name and arity where the file's names are not bound
/// within it (<see cref="BoundWithin"/>), the type of a name's whole qualified name alone where the file writes them whole
/// (<see cref="WrittenWhole"/>), a declaration of the kind a reference names alone where the file keeps its names' kinds
/// apart (<see cref="KindsApart"/>), and an instance's member alone through a value of no known type where the code a
/// reference is made in binds a value's members as C# does (<see cref="InstancesByValueAt"/>) (<see cref="CodeGraphLinker"/>) - so a language says in its extract what its scopes,
/// imports and names are, and never adds a rule to the linker.
/// <para>
/// Its record (<see cref="FileExtractJson"/>) writes each node's names against its parent's and every node a field names
/// by its place, so what is kept of a file nested any depth grows with the file, never with the square of its depth; and
/// each text and each list of texts once, a text or a list met again as its place (<see cref="StoredTexts"/>), so what is
/// kept never grows with what the file repeats either; read back, it is the extract written, each name and each text held once.
/// </para>
/// </remarks>
/// <param name="Nodes">Its declarations; the file's own node is the core's, and is not among them.</param>
[JsonConverter(typeof(FileExtractJson))]
public sealed record FileExtract(IReadOnlyList<ExtractNode> Nodes)
{
    /// <summary>An extract that holds nothing: what the fallback gives every file it lists, whose declarations nothing reads.</summary>
    public static FileExtract Empty { get; } = new([]);

    /// <summary>
    /// Takes the text <paramref name="texts"/> holds for each its nodes, its references and its edges say, one that spells the same, so
    /// that extracts held together hold each once: the extract is what it was, in value and in the object it is.
    /// </summary>
    internal void Share(SharedTexts texts)
    {
        foreach (var node in Nodes)
        {
            node.Share(texts);
        }

        foreach (var reference in References)
        {
            reference.Share(texts);
        }

        foreach (var edge in Edges ?? [])
        {
            edge.Share(texts);
        }
    }

    /// <summary>The named containers its declarations are put in, each by its qualified name.</summary>
    public IReadOnlyList<ExtractScope> Scopes { get; init; } = [];

    /// <summary>What the file makes visible, in the order it imports it: the order the linker looks in.</summary>
    public IReadOnlyList<ExtractImport> Imports { get; init; } = [];

    /// <summary>What an address prefix means, for every file's imports by address: declared by a project file's implementation.</summary>
    public IReadOnlyList<ExtractAddressRoot> AddressRoots { get; init; } = [];

    /// <summary>
    /// What a TypeScript project's <c>paths</c> make of the names the files in its directory, and below it, import
    /// (<see cref="CodeImportForms.Mapped"/>); <see langword="null"/> where the file maps none, as no other file does.
    /// </summary>
    public ExtractPathMappings? PathMappings { get; init; }

    /// <summary>
    /// What the package whose manifest the file is gives the names of its own the files in its directory, and below it, import
    /// (<see cref="CodeImportForms.Own"/>), as its <c>imports</c> write them: each name or pattern of them, which begins with a
    /// <c>#</c>, with what a name that picks it gets, in the order it is tried - a file from the manifest's directory
    /// (<c>./src/db.js</c>), or another package's name or one under it. None, and no <see langword="null"/>, where the manifest
    /// gives none, for the nearest manifest over a file alone is asked; <see langword="null"/> where the file is no such manifest.
    /// </summary>
    public IReadOnlyList<ExtractExport>? OwnNames { get; init; }

    /// <summary>Every reference the file makes, by name, for the linker to resolve.</summary>
    public IReadOnlyList<ExtractReference> References { get; init; } = [];

    /// <summary>
    /// The ways by which what the file's code names has a say in what its variables are given as it is loaded, before any test of it
    /// runs: each reference that has one names the way it begins (<see cref="ExtractReference.Way"/>). <see langword="null"/> where none has.
    /// </summary>
    public IReadOnlyList<ExtractWay>? Ways { get; init; }

    /// <summary>
    /// Why the file is generated code, where the implementation knows a generator wrote it; <see langword="null"/> where
    /// it is not. Its declarations are then kept, its file's entry naming why it is generated, or left out under
    /// <c>codebaseGraph.generated: exclude</c>.
    /// </summary>
    public string? Generated { get; init; }

    /// <summary>
    /// Each place the implementation saw something it cannot bind - a call a macro writes, a member named by a string, the
    /// point a file stops parsing, past which nothing is read - with why.
    /// </summary>
    public IReadOnlyList<ExtractDynamic> Dynamic { get; init; } = [];

    /// <summary>
    /// Whether it holds a place its implementation could not bind: each of <see cref="Dynamic"/> but one that is no want of a binding (<see cref="ExtractDynamic.IsUnbound"/>). The one rule of the word
    /// <c>dynamic</c> on a node's line, and of whether the graph is sure of the file.
    /// </summary>
    [JsonIgnore]
    internal bool HoldsUnbound => Dynamic.Any(mark => mark.IsUnbound);

    /// <summary>
    /// The string literals the file holds, each value once however many times the file writes it, with every place it is
    /// written - its line and the node whose code holds it: the values the data of the code is written in - what the
    /// files' join reads, a literal naming a file - interpolated and template strings giving their constant
    /// parts. Every one that holds a character is kept, however many the file holds and however short, the values in the
    /// order the file first writes each; <see langword="null"/> where the file holds none.
    /// </summary>
    public IReadOnlyList<ExtractLiteral>? Literals { get; init; }

    /// <summary>
    /// The paths the file's code makes rather than writes as one string - joined by its language's path calls and its
    /// operators, begun at the file's own folder, a folder it lists, a pattern it looks for - each as far as the code
    /// says it: what the files' join reads beside the literals (<see cref="CodeFileJoin"/>). One whose names are all
    /// values the implementation does not see is not among them. <see langword="null"/> where the code makes none.
    /// </summary>
    public IReadOnlyList<ExtractPath>? Paths { get; init; }

    /// <summary>
    /// Each call of a function the language itself gives - Python's <c>hasattr</c> - by the file's code, where nothing of the file binds that name: what an
    /// answer shows of who calls one (<see cref="ICodeGraphExtractor.OutsideNamesOf"/>). No reference, for no declaration a graph may hold is one:
    /// the linker reads none of them. <see langword="null"/> where the file calls none, or its implementation says none.
    /// </summary>
    public IReadOnlyList<ExtractBuiltInCall>? BuiltInCalls { get; init; }

    /// <summary>
    /// What a project file says the project takes in - what it embeds, copies, packs or takes from elsewhere - in its
    /// order: of those that embed a file the last says by what name, and of those that copy it the last says where.
    /// <see langword="null"/> where it says none.
    /// </summary>
    public IReadOnlyList<ExtractItem>? Items { get; init; }

    /// <summary>
    /// What of the files below a project file its project builds as its code, where that is not every one standing there of
    /// a language it compiles (<see cref="ExtractCode"/>): what its items say, as its build works them out - what an SDK
    /// includes by itself, less what an item takes out, and what one takes in besides - and whether what it imports may say
    /// more (<see cref="ExtractCode.Untold"/>). <see langword="null"/> where every such file below it is its code by where it
    /// stands, and for every file that is no project.
    /// </summary>
    public ExtractCode? Code { get; init; }

    /// <summary>
    /// The languages the build of a project a file says of - a project file, or one projects import - may write code in that
    /// no file of the tree holds, in order, each once: what a generator a package, an analyzer or a project built as one runs
    /// writes, whose types and members are the repository's though no file declares them, and the imports a package's own
    /// build files make for every file. <see langword="null"/> where it says none may, and for every other file.
    /// </summary>
    public IReadOnlyList<string>? Generates { get; init; }

    /// <summary>
    /// What the build of a project a file says of - a project file, or one projects import - takes in that may run a source
    /// generator, each once, in order of kind and name (<see cref="ExtractAnalyzer"/>): each SDK, a package that leaves its
    /// analyzers in, an <c>Analyzer</c>, a project built as one - which of them run generators no table names, and so write
    /// types and members of the repository's no file holds, told by what their assemblies declare (<see cref="ICodeGraphResolver.GeneratingAsync"/>).
    /// <see langword="null"/> where it takes in none, and for every other file.
    /// </summary>
    public IReadOnlyList<ExtractAnalyzer>? Analyzers { get; init; }

    /// <summary>
    /// Of a file projects import (a <c>.props</c>, a <c>.targets</c>), whether it may say which of the files below a project that
    /// imports it are that project's code - include code, turn the SDK's own items on, import what is not seen - which the
    /// project's own <see cref="Code"/> does not read: a project that imports such a file, at any remove, keeps every file below it
    /// as its code. False of every other file.
    /// </summary>
    public bool SaysOfCode { get; init; }

    /// <summary>
    /// Of a project or a file projects import, whether it takes in code no reading of it names: a <c>Compile</c> item by a value not seen, or an import of a file that is not seen, or that nothing reads as one. A file such an
    /// item took in is known by no project file once it is gone. Not said of a package's own build files, which take in the package's.
    /// </summary>
    public bool TakesUnseenCode { get; init; }

    /// <summary>
    /// Whether what the file says may give a project code to compile against that the projects a project file's own references
    /// name do not tell - a file projects import that references a project, a reference to an assembly by its path, an SDK whose
    /// own files are not seen - so which of the repository's code a C# name of the projects it is of binds to is not told
    /// (<see cref="ICodeGraphExtractor.BindsInProject"/>): of a project file, its own and those built on it; of a file projects
    /// import, every one's. Of a project file of a language that binds names otherwise, that what the project depends on is not
    /// all in it. False of every other file.
    /// </summary>
    public bool ProjectsUnseen { get; init; }

    /// <summary>
    /// The build units whose declarations a name the file's code writes may be bound to, where it is read under build units
    /// beside a graph whose binding names its declarations under them (<see cref="CodeFileInput.Units"/>) - those it is read
    /// under and each one their builds reference, as the last bind's records say (<see cref="CodeGraphUnits.Sees"/>): a name
    /// it writes reaches no declaration of another unit (<see cref="ICodeGraphExtractor.UnitOf"/>), and one only another
    /// unit declares is a doubt. <see langword="null"/> where it may reach any: a file read as a sync reads it, read alone, or
    /// one whose units' builds the records do not tell all of.
    /// </summary>
    public IReadOnlyList<string>? Sees { get; init; }

    /// <summary>
    /// The language of the file's code, where the fallback knows by its name that it is code no implementation reads: what
    /// is in it, its tests among it, is nothing the graph can say. <see langword="null"/> for every other file.
    /// </summary>
    public string? Unread { get; init; }

    /// <summary>
    /// What its language's resolver lacked to bind the project of it (<see cref="ExtractLack"/>), where the whole project is
    /// bound to nothing, or without what it is built on, for that: every test of the project then runs
    /// where a change comes to it (<see cref="CodebaseAffected.Lacking"/>). <see langword="null"/> of every other file, one no project builds among them.
    /// </summary>
    public ExtractLack? Lack { get; init; }

    /// <summary>
    /// What its compiler shows of it to the files that import it, and what it takes of them (<see cref="ExtractShape"/>): what a change of another file is followed to it by. <see langword="null"/>
    /// where its resolver tells none, and of one bound to nothing.
    /// </summary>
    public ExtractShape? Shape { get; init; }

    /// <summary>
    /// The names an import of the file that takes what it publishes alone makes visible (<see cref="ExtractImport.Published"/>):
    /// what the file publishes to such an import - a Python module's <c>__all__</c> where it is a list or a tuple of string
    /// literals, else every name bound at its top that is not written with a leading underscore, as the implementation says - and,
    /// where <see cref="PublishesTaken"/>, what its own such imports take besides. <see langword="null"/> where nothing of the
    /// file's language imports it so.
    /// </summary>
    public IReadOnlyList<string>? Published { get; init; }

    /// <summary>
    /// Whether what the file publishes holds, besides <see cref="Published"/>, every name each of its own imports that takes a
    /// file's published names takes (<see cref="ExtractImport.Published"/>), those files' own taken in turn: a Python module with
    /// no literal <c>__all__</c>, whose <c>from m import *</c> binds names that are its own, so a <c>*</c> import of it binds them
    /// too. The linker walks such imports with every file visited once, so imports that come round end.
    /// </summary>
    public bool PublishesTaken { get; init; }

    /// <summary>
    /// The directories a project file says its language's layout looks a bare name up in, each relative to the file's own
    /// directory with forward separators - a Python project's <c>package-dir</c> or <c>where</c> - besides the ones the tree
    /// itself shows, the directory each outermost unit of the layout stands in (<see cref="FolderUnit"/>,
    /// <see cref="CodeImportForms.Rooted"/>). <see langword="null"/> where it names none.
    /// </summary>
    public IReadOnlyList<string>? LayoutRoots { get; init; }

    /// <summary>
    /// The directories of the projects that a project built with the file is built on, each relative to the file's own directory with
    /// forward separators: what a file that is no project says of the project that imports it, as a <c>requirements.txt</c> installs
    /// <c>../lib</c>. For running tests alone, never a link (<see cref="CodebaseAffectedIndex.BuiltOn"/>). <see langword="null"/> where it says none.
    /// </summary>
    public IReadOnlyList<string>? ProjectsAt { get; init; }

    /// <summary>
    /// The roots a test runner's configuration gives the files it loads are named from, as a configuration that merges this
    /// one in names its own loads from them (<see cref="ExtractImport.RootFrom"/>): every one it gives, each once - none where
    /// it gives none - each a directory from that of the run's configuration, the one that merges this one in, or, where it
    /// is joined to the file's own directory (<see cref="ExtractRoot.Beside"/>), from this file's. <see langword="null"/>
    /// where they are not all told - a root it gives a value the reader does not read, a configuration it merges in from
    /// another file under no root of its own or one that may give one over it, whose roots no merging configuration's reader
    /// follows - and for every file no reader of roots reads.
    /// </summary>
    public IReadOnlyList<ExtractRoot>? LoadRoots { get; init; }

    /// <summary>
    /// What the directory the file stands in is loaded as by a path that names it, as a package's manifest says of its own: the
    /// files of each lookup that asks (<see cref="CodeDirectoryLookups"/>), one entry each. An import asks it by its lookup
    /// (<see cref="ExtractImport.Through"/>). <see langword="null"/> where the file says none, as every file but a manifest does.
    /// </summary>
    public IReadOnlyList<ExtractDirectoryFiles>? DirectoryFiles { get; init; }

    /// <summary>
    /// Whether a name the file's code reads that none of its scopes declares and none of its imports makes visible is bound by
    /// nothing: the linker then does not look for it among the repository's declarations, as a Python module's name is bound by
    /// its module's own names and its imports or not at all - nor, where a qualifier names a type or a scope, for the type or
    /// scope whose whole qualified name it is or whose name ends with it. False where a name bound by neither may still be one
    /// any file declares.
    /// </summary>
    public bool BoundWithin { get; init; }

    /// <summary>
    /// Whether the file's language keeps the kinds of its names apart - a function's, a value's, a type's each its own, as PHP keeps
    /// its functions, its constants and its classes: a call it makes then reaches a member that takes arguments alone, a use a value
    /// alone - a constant, a property, an enum's case - and neither a type, which a <c>new</c> (<see cref="CodeEdgeKinds.Instantiates"/>)
    /// and a type's place (<see cref="CodeEdgeKinds.References"/>) name; nor is a <c>new</c> of it ever a constructor function's.
    /// False where one name may stand for any of them, as a C# or a JavaScript name may.
    /// </summary>
    public bool KindsApart { get; init; }

    /// <summary>
    /// Whether every type or scope name the file writes - a qualifier's (<see cref="CodeQualifierKinds.Type"/>), a value's type
    /// (<see cref="ExtractNode.ValueType"/>) - is written whole, as its language resolved it: the linker then finds the type or scope
    /// whose whole qualified name it is, and no other - never one the scopes its code is in declare by that name, one an import makes
    /// visible, the repository's of its last name, nor one whose name ends with it - as PHP's reader writes every class name out by
    /// the file's <c>use</c> declarations and its namespace. False where a name may be written from where the code stands.
    /// </summary>
    public bool WrittenWhole { get; init; }

    /// <summary>
    /// Whether what the file's code names is bound by its language's rules and the types its declarations write alone, as PHP's
    /// reader binds it: a member of a value whose type no declaration says is bound to nothing (<see cref="CodeGraphLimit.Untyped"/>),
    /// never looked for by its name; what a call gives is of the type its declaration returns (<see cref="ExtractNode.Returns"/>); and a
    /// callable is found by its name, whatever arguments it is given, since the language has one of a name in a type. Of a reference
    /// of it, a link may be to one whose qualifier writes no name (<see cref="ExtractQualifier.Link"/>).
    /// </summary>
    public bool ByDeclaration { get; init; }

    /// <summary>
    /// What may give a variable of the file's another value than its code shows (<see cref="ExtractChange"/>), in the order the code
    /// meets them: what the conditions its qualifiers are said on are of (<see cref="Unless"/>). <see langword="null"/> where there is none.
    /// </summary>
    public IReadOnlyList<ExtractChange>? Changes { get; init; }

    /// <summary>
    /// The conditions what the file's code says a value is depends on (<see cref="ExtractQualifier.Unless"/>), each after those it is made
    /// of: said by a file bound by its declarations (<see cref="ByDeclaration"/>). <see langword="null"/> where there is none.
    /// </summary>
    public IReadOnlyList<ExtractUnless>? Unless { get; init; }

    /// <summary>
    /// The variables of a file's top the functions of this one name as globals, and so may change whichever file declares them, each once;
    /// <c>*</c> where the code computes the name, which may be any. <see langword="null"/> where there is none.
    /// </summary>
    public IReadOnlyList<string>? Globals { get; init; }

    /// <summary>
    /// The simple names the code of the file writes that no build compiles - a branch of an <c>#if</c> each of them leaves out - spelt as a reference's
    /// (<see cref="ExtractReference.Name"/>), each once, in ordinal order. No build runs that code, so nothing is linked by them and no test is chosen: an answer of
    /// who names a declaration says the file may (<see cref="IGraphLookups.FilesLeavingOut"/>). <see langword="null"/> where there is none.
    /// </summary>
    public IReadOnlyList<string>? LeftOut { get; init; }

    /// <summary>
    /// Whether what the file's code reaches through a value by a member's name alone - a value whose type the code does not
    /// say - is an instance's member, and one a type keeps to itself only from inside that type: never one its type holds
    /// alone (<see cref="CodeModifiers.Static"/>, <see cref="CodeModifiers.Constant"/>), which the type's name alone reaches,
    /// nor one <see cref="CodeModifiers.Private"/> to a type the code is not written in at any depth - but a member declared to
    /// extend a type (<see cref="ExtractNode.Extends"/>), whose receiver the value is, whatever it says: as C# binds a member
    /// read or called on a value. And what a member of a type none of the repository's files declares gives - or a call of
    /// one returns, where nothing it is written with can make it a type of the repository's (<see cref="ExtractQualifier.Link"/>) -
    /// is a value of such a type, unless that type is written with type arguments: it reaches nothing the repository declares
    /// but a member declared to extend such a type, any of them, as what such a type converts to - its bases, object - no file
    /// shows. False where a value may reach either, as a PHP object reaches its class's static methods - and where the file's
    /// code is of parts that do not all bind so, each node's part saying (<see cref="NodesByValue"/>). What reads it asks of
    /// the node the code is in (<see cref="InstancesByValueAt"/>).
    /// </summary>
    public bool InstancesByValue { get; init; }

    /// <summary>
    /// The nodes whose code binds a value's members as C# does (<see cref="InstancesByValue"/>), each by its id, where the file's
    /// code is of parts that do not all bind so - a markup file's, the C# it embeds binding so and its markup and a script it
    /// holds not, each as its own reader says, as the markup's reader merges them; <see langword="null"/> where the
    /// file binds so as a whole or not at all, as <see cref="InstancesByValue"/> says. Read through
    /// <see cref="InstancesByValueAt"/> alone.
    /// </summary>
    public IReadOnlySet<QualifiedName>? NodesByValue { get; init; }

    /// <summary>
    /// Whether the code of the node <paramref name="node"/> - the one a reference is made in - binds a value's members as C#
    /// does (<see cref="InstancesByValue"/>): the whole file's, else what the part of the file the node is of says
    /// (<see cref="NodesByValue"/>). The one question the linker asks of it.
    /// </summary>
    /// <param name="node">The id of one of <see cref="Nodes"/>.</param>
    public bool InstancesByValueAt(QualifiedName node)
        => InstancesByValue || (NodesByValue is { } byValue && byValue.Contains(node));

    /// <summary>
    /// This extract with the nodes whose code binds a value's members as C# does those <paramref name="byValue"/> says, each
    /// by its place among <see cref="Nodes"/>, in the one form an extract holds them: the whole file where every node's does
    /// (<see cref="InstancesByValue"/>), none where none does, else those nodes (<see cref="NodesByValue"/>); as it says where
    /// it holds no node, of which nothing is asked. Where the parts of a markup file's code are put together by its reader,
    /// and two readings of a file are (<see cref="Joined"/>).
    /// </summary>
    /// <param name="byValue">Whether the node at a place binds so.</param>
    internal FileExtract WithInstancesByValue(Func<int, bool> byValue)
    {
        ArgumentNullException.ThrowIfNull(byValue);

        if (Nodes.Count == 0)
        {
            return this with { NodesByValue = null };
        }

        var nodes = new HashSet<QualifiedName>();

        for (var at = 0; at < Nodes.Count; at++)
        {
            Work.Step();

            if (byValue(at))
            {
                nodes.Add(Nodes[at].Id);
            }
        }

        var whole = nodes.Count == Nodes.Count;
        return this with { InstancesByValue = whole, NodesByValue = whole || nodes.Count == 0 ? null : nodes };
    }

    /// <summary>
    /// Whether the file is the one that says its directory is one unit of its language's layout - a Python package's
    /// <c>__init__.py</c>, whatever it holds, an empty one among them. An import marked <see cref="ExtractImport.Layout"/> is passed
    /// over where it names a place in a unit around its file, so a bare name is looked for from the first directory above the units
    /// the file is in, as a Python import is from above the file's package; and the directory an outermost unit stands in - one
    /// whose own directory is no unit - is a root of the layout (<see cref="CodeImportForms.Rooted"/>), as <c>src/</c> is of the
    /// packages in it.
    /// </summary>
    public bool FolderUnit { get; init; }

    /// <summary>
    /// Whether every test below the file's directory runs with what the file says, though no test names it and it is no project:
    /// a test runner's configuration the runner finds by where the tests are - pytest's own, whose directory is the root pytest
    /// runs the tests under it from. A change of the file's text, or of a file it loads, is then a change of each test below its
    /// directory, whatever project holds them, or none.
    /// </summary>
    public bool TestsBelow { get; init; }

    /// <summary>
    /// The settings the file gives the reading of every file below its directory, as a tool's configuration does - pytest's,
    /// which says what names it collects tests by - where it is such a configuration: a file of an implementation that takes
    /// their kind (<see cref="ICodeGraphExtractor.Takes"/>) below it is read with them, beside those of every other
    /// configuration above it a run may take (<see cref="CodeGraphSettings"/>). <see langword="null"/> where it gives none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtractSettings? Gives { get; init; }

    /// <summary>
    /// Whether it was read by its language's resolver (<see cref="ExtractReference.Targets"/>): each reference is linked to what
    /// the resolver bound it to and to nothing else, none found by its name, and what the resolver says of declarations of
    /// other files - which member answers an interface's for a type - is given as edges (<see cref="Edges"/>), never derived
    /// by names. A file of such a language that no project of it binds, or whose resolver failed, is bound too: to nothing,
    /// every reference's targets none, with an unbound mark that says why (<see cref="UnboundBy(string, bool)"/>,
    /// <see cref="CodeGraphResolverMarks.Unbound"/>). A file of a language no resolver reads is not.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Bound { get; init; }

    /// <summary>
    /// Each declaration's own code, by its id, as a change of it is told by (<see cref="CodeOwnCode"/>): its tokens but those of
    /// what is declared in it, a type's its head's. Read where the file is read to be compared
    /// (<see cref="CodeFileInput.Compared"/>), and kept in no record; <see langword="null"/> elsewhere.
    /// </summary>
    [JsonIgnore]
    internal IReadOnlyDictionary<QualifiedName, string>? Codes { get; init; }

    /// <summary>
    /// All the code of the file together, where its reader tells it by tokens (<see cref="ICodeGraphExtractor.TokensOf"/>): alike
    /// on both sides, no declaration's changed, whatever lines it was laid out on; <see langword="null"/> elsewhere.
    /// </summary>
    [JsonIgnore]
    internal string? CodeWhole { get; init; }

    /// <summary>
    /// What the file says beside its code, by its words - its comments, and the documentation its declarations begin with
    /// (<see cref="CodeToken.Beside"/>): what a change of them alone, or among code, is told by; <see langword="null"/> where it
    /// was not read to be compared (<see cref="CodeFileInput.Compared"/>).
    /// </summary>
    [JsonIgnore]
    internal string? BesideCode { get; init; }

    /// <summary>
    /// All the file writes but what it says beside its code and how it is laid out: its code whole, with the statements that only
    /// bind names (<see cref="CodeToken.Binds"/>) and what no build compiles, which no declaration's own code tells;
    /// <see langword="null"/> where it was not read to be compared (<see cref="CodeFileInput.Compared"/>).
    /// </summary>
    [JsonIgnore]
    internal string? CodeWritten { get; init; }

    /// <summary>
    /// The code of the file no declaration of it holds, as a change of it is told by (<see cref="CodeOwnCode"/>): empty where it
    /// holds none, <see langword="null"/> where it was not read to be compared (<see cref="CodeFileInput.Compared"/>).
    /// </summary>
    [JsonIgnore]
    internal string? CodeOutside { get; init; }

    /// <summary>The order the members of its types whose order is code stand in, as a change of it is told by (<see cref="CodeOrder"/>); null where none is told.</summary>
    [JsonIgnore]
    internal IReadOnlyList<CodeOrder>? CodeOrders { get; init; }

    /// <summary>
    /// The builds that compile the file, where its code holds conditions a build decides (<c>#if</c>) and its resolver binds it:
    /// each with the symbols it defines of those the conditions name. What a build compiles of the file is told by it, where the
    /// file is read to be compared (<see cref="CodeFileInput.Builds"/>). Null where the file holds none, or no compiler reads it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractBuild>? Builds { get; init; }

    /// <summary>
    /// What the file shows the other files a compiler binds with it (<see cref="ExtractSurface"/>), as its resolver read it
    /// where it bound the file: by what of it moved, which other files are bound again. Null where no compiler read it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtractSurface? Surface { get; init; }

    /// <summary>
    /// The edges its resolver says run between declarations wherever they are declared, where the file is
    /// <see cref="Bound"/>: from a member of an interface one of the file's types implements to the member that answers it for
    /// that type (<see cref="CodeEdgeKinds.Dispatches"/>), the one a base declares among them; from what runs a member no
    /// reference names to it (<see cref="CodeEdgeKinds.Calls"/>); and from a test another file declares, which one of the
    /// file's types runs, to what its data source finds on that type (<see cref="CodeEdgeKinds.Uses"/>); and from a declaration
    /// with no body to the one its compiler knows for its body (<see cref="CodeEdgeKinds.Declares"/>). The linker makes each
    /// whose ends it holds; <see langword="null"/> where there are none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractEdge>? Edges { get; init; }

    /// <summary>
    /// What of the file runs around every test of the programs the file is built into (<see cref="ExtractNode.WithProject"/>), and the files that hold those tests, where the builds
    /// its resolver reads say which they are: a change of it is one for those tests. <see langword="null"/> where it holds none, and where no build says it, which is then every test's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtractPrograms? Programs { get; init; }

    /// <summary>
    /// Every edge a resolver says between declarations, by this extract of the file at <paramref name="path"/>: each of
    /// <see cref="Edges"/>, one from the project to each node its own code reaches (<see cref="ExtractBuilt.Reaches"/>),
    /// said at its first line, for such code is no node of its own - the file's, where nothing read a project of it - and each
    /// its own code says of a declaration only generated code declares (<see cref="ExtractBuilt.Edges"/>). The one way the linker
    /// reads them.
    /// </summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    internal IEnumerable<ExtractEdge> SaidEdges(string path)
    {
        if (Built is not { } built)
        {
            return Edges ?? [];
        }

        var owner = OwnerIn(path);
        return (Edges ?? []).Concat(built.Reaches.Select(reached => new ExtractEdge(owner, reached, CodeEdgeKinds.Uses, 1))).Concat(built.Edges ?? []);
    }

    /// <summary>The project this extract of a project's file declares, by its id; <see langword="null"/> where it declares none.</summary>
    [JsonIgnore]
    internal string? Project => Nodes.FirstOrDefault(node => node.Kind == CodeNodeKinds.Project)?.Id.Whole();

    /// <summary>What the file at <paramref name="path"/> says of no declaration of its own is of, by id: its project, or the file itself where it declares none.</summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    internal string OwnerIn(string path) => Project ?? CodeGraphIds.FileId(path);

    /// <summary>
    /// Every place the file's reader or its resolver could not bind: its own (<see cref="Dynamic"/>), and those of its project's
    /// own code (<see cref="ExtractBuilt.Dynamic"/>), at its first line - so whatever says what the graph does not hold of a
    /// project's file says them too.
    /// </summary>
    [JsonIgnore]
    internal IEnumerable<ExtractDynamic> Marks => Dynamic.Concat(OwnMarks);

    /// <summary>
    /// The places its project's own code could not bind, or finds declarations at as it runs (<see cref="ExtractBuilt.Dynamic"/>),
    /// each standing in the project (<see cref="ExtractDynamic.Node"/>, <see cref="Project"/>), or in the declaration only that code
    /// declares it is of: such code is no node of the
    /// file's, and the line its mark says is of a file the graph keeps out, never of this one - so what reads where a mark is
    /// (<c>CodebaseGraphQueries.MarkedIn</c>) reads the project, whatever kind the mark is. As they are where no project is read.
    /// </summary>
    [JsonIgnore]
    internal IEnumerable<ExtractDynamic> OwnMarks
        => Built?.Dynamic is not { } own ? []
            : Project is { } project ? own.Select(mark => mark.Node is null ? mark with { Node = QualifiedName.Of(project) } : mark)
            : own;

    /// <summary>
    /// Of a project's file, what the project's own code reaches as its compiler binds it: the code its builds compile that is
    /// no file the graph links - what a build or a generator wrote, a file the graph keeps out - but what written code of the
    /// project carries (<see cref="ExtractBuilt"/>). Said by the language's resolver beside the bound files
    /// (<see cref="ICodeGraphResolver.BindAsync"/>), never by the file's reader; <see langword="null"/> where none bound it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtractBuilt? Built { get; init; }

    /// <summary>
    /// What is wrong with this extract of a file of <paramref name="lineCount"/> lines made by
    /// <paramref name="language"/>; <see langword="null"/> where nothing is. The shape alone: a node's digest is checked
    /// against the file's lines where the lines are at hand.
    /// </summary>
    /// <remarks>
    /// One found sound is not looked over again, whoever asks it of it - its resolver's answer, the write of it, the read of the very bytes
    /// written (<see cref="KnownSound"/>): it never changes, so it is as sound each time. A copy made of it with anything else in it is another, looked over itself.
    /// </remarks>
    /// <param name="language">The implementation that made it, whose name prefixes every id.</param>
    /// <param name="lineCount">How many lines the file has (<see cref="CodeFileText.Lines"/>).</param>
    public string? Problem(string language, int lineCount)
    {
        if (FoundSound.TryGetValue(this, out var found) && found.Language == language && found.Lines == lineCount)
        {
            return null;
        }

        var problem = ProblemLookedFor(language, lineCount);

        if (problem is null)
        {
            KnownSound(language, lineCount);
        }

        return problem;
    }

    /// <summary>What an extract was found sound as: of a file of so many lines, made by an implementation.</summary>
    private sealed record Sound(string Language, int Lines);

    /// <summary>Each extract found sound that anything still holds, by itself and never by what it holds.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FileExtract, Sound> FoundSound = [];

    /// <summary>
    /// Holds that this extract has nothing wrong with it as one <paramref name="language"/> made of a file of <paramref name="lineCount"/> lines: what
    /// <see cref="Problem(string, int)"/> found of it, or of the one whose very bytes it was read of.
    /// </summary>
    internal void KnownSound(string language, int lineCount) => FoundSound.AddOrUpdate(this, new Sound(language, lineCount));

    /// <summary>What is wrong with its ways (<see cref="Ways"/>), and with what names one; <see langword="null"/> where nothing is.</summary>
    private string? WayProblem(Dictionary<QualifiedName, ExtractNode> ids)
        => Ways is { Count: 0 } ? "it lists no way: where there is none, the list is absent"
            : (Ways ?? []).Any(way => way is null || (way.To ?? []).Any(to => !IsWay(to)) || (way.Variables ?? []).Any(variable => variable is null || !ids.ContainsKey(variable))) ? "one of its ways is null, goes on by one it does not hold, or comes to a variable it holds no node of"
            : (References ?? []).FirstOrDefault(reference => reference.Way is { } way && !IsWay(way)) is { } wrong ? $"a reference to '{wrong.Name}' has a way it does not hold"
            : null;

    private bool IsWay(int at) => at >= 0 && at < (Ways?.Count ?? 0);

    /// <summary>What <see cref="Problem(string, int)"/> answers of one it has not found sound: everything it holds looked over.</summary>
    private string? ProblemLookedFor(string language, int lineCount)
    {
        var ids = new Dictionary<QualifiedName, ExtractNode>();
        var members = new Dictionary<QualifiedName, QualifiedName>();

        foreach (var node in Nodes ?? [])
        {
            Work.Step();

            if (node is null)
            {
                return "it holds a node that is null";
            }

            if (node.Problem(language, lineCount) is { } wrong)
            {
                return $"its node '{node.Id}': {wrong}";
            }

            if (!ids.TryAdd(node.Id, node))
            {
                return $"two of its nodes are '{node.Id}': a node's id is unique in its extract";
            }
        }

        foreach (var node in Nodes ?? [])
        {
            Work.Step();

            if (node.Parent is { } parent)
            {
                if (!ids.TryGetValue(parent, out var holder))
                {
                    return $"its node '{node.Id}' is declared inside '{parent}', which it holds no node of";
                }

                if (holder.Start > node.Start || holder.End < node.End)
                {
                    return $"its node '{node.Id}' (lines {Lines(node)}) is declared inside '{parent}' (lines {Lines(holder)}), whose lines do not hold it";
                }

                // A member is a test by its type where the type that holds it is: one held by anything else never is.
                if (node is { TestByType: true, Kind: CodeNodeKinds.Member } && holder.Kind != CodeNodeKinds.Type)
                {
                    return $"its node '{node.Id}' is a test by its type, and '{parent}', which holds it, is no type";
                }

                if (node is { Listed.ByType: true } && holder.Kind != CodeNodeKinds.Type)
                {
                    return $"its node '{node.Id}' is a test only a test type runs, and '{parent}', which holds it, is no type";
                }
            }
        }

        // Two nodes of one span may each say the other holds it, and one may name itself: what holds what is a tree, which
        // whatever walks it up - the type a reference is made in - ends at its root. A node found to end there is never
        // walked up again, so the whole tree is walked once, however deep it nests.
        var rooted = new HashSet<QualifiedName>();

        foreach (var node in Nodes ?? [])
        {
            var seen = new List<QualifiedName> { node.Id };
            var walked = new HashSet<QualifiedName> { node.Id };

            for (var parent = node.Parent; parent is not null && !rooted.Contains(parent); parent = ids[parent].Parent)
            {
                Work.Step();

                if (!walked.Add(parent))
                {
                    return $"its node '{node.Id}' is declared inside itself, through '{parent}'";
                }

                seen.Add(parent);
            }

            rooted.UnionWith(seen);
        }

        if (SuffixProblem(ids) is { } suffixed)
        {
            return suffixed;
        }

        var scopes = new HashSet<QualifiedName>();

        foreach (var scope in Scopes ?? [])
        {
            if (scope is null || scope.Name.WhitespaceOnly())
            {
                return "it holds a scope with no name";
            }

            if (!scopes.Add(scope.Name))
            {
                return $"it declares the scope '{scope.Name}' twice";
            }
        }

        // The keys it declares outside every scope, which a program its project runs may be given under: read once, however
        // many programs it runs.
        var keys = (Nodes ?? []).Where(node => node.SubKind == CodeSubKinds.Key && node.Scope is null).Select(node => node.Name).ToHashSet(StringComparer.Ordinal);

        return (Imports ?? []).Select(import => import?.Problem(lineCount) is { } wrong ? $"an import of '{import.Target}': {wrong}" : import is null ? "it holds an import that is null" : null).FirstOrDefault(found => found is not null)
            ?? (Imports ?? []).Select((import, at) => import.Fallback && (at == 0 || Imports![at - 1].Form == CodeImportForms.Scope)
                ? $"its import of '{import.Target}' stands in for the import before it, and no import of a file is before it" : null).FirstOrDefault(found => found is not null)
            ?? (AddressRoots ?? []).Select(root => root is null || string.IsNullOrWhiteSpace(root.Prefix) || string.IsNullOrWhiteSpace(root.Directory) ? "it holds an address root with no prefix or no directory"
                : root.Problem() is { } wrong ? $"its address root of '{root.Prefix}': {wrong}" : null).FirstOrDefault(found => found is not null)
            ?? GroupsOutOfOrder(AddressRoots ?? [])
            ?? (PathMappings?.Problem() is { } unmapped ? $"its path mappings: {unmapped}" : null)
            ?? (OwnNames is { } own && (own.Any(name => name is not { Key: { } key, Targets: { } targets } || !PackageExports.IsOwnName(key) || targets.Any(string.IsNullOrWhiteSpace)) || own.DistinctBy(name => name.Key, StringComparer.Ordinal).Count() < own.Count)
                ? "a name of its package's own it gives does not begin with # or is given twice, or what one gets is empty" : null)
            ?? (References ?? []).Select(reference => reference is null ? "it holds a reference that is null"
                : !ids.ContainsKey(reference.From) ? $"a reference to '{reference.Name}' is made from '{reference.From}', which it holds no node of"
                : reference.Problem(lineCount) is { } wrong ? $"a reference to '{reference.Name}': {wrong}"
                : reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } own } && !ids.ContainsKey(own) ? $"a reference to '{reference.Name}' names the node '{own}' of its own file, which it holds no node of"
                : reference.Qualifier is { } said && (said.IsOnCondition || said.Or is not null) && !ByDeclaration ? $"a reference to '{reference.Name}' says what its value is on a condition, or beside another, and only a file bound by its declarations does"
                : new[] { reference.Qualifier?.Unless, reference.Qualifier?.Proven, reference.Qualifier?.Or?.Unless, reference.Qualifier?.Or?.Proven }.Any(on => on < 0 || on >= (Unless?.Count ?? 0)) ? $"a reference to '{reference.Name}' is said on a condition the extract does not hold"
                : reference.Targets is not null && !Bound ? $"a reference to '{reference.Name}' is bound by a compiler, and the extract is not read with one"
                : reference.Targets is null && Bound && !reference.IsByName ? $"a reference to '{reference.Name}' is bound by no compiler, and the extract is read with one"
                : null).FirstOrDefault(found => found is not null)
            ?? WayProblem(ids)
            ?? ChangeProblem()
            ?? (Edges is { Count: 0 } ? "it lists no edge the compiler says: where there is none, the list is absent" : null)
            ?? (Edges is not null && !Bound ? "it holds edges a compiler says, and is not read with one" : null)
            ?? (Edges ?? []).Select(edge => edge?.Problem(lineCount) is { } wrong ? $"an edge the compiler says: {wrong}" : edge is null ? "it holds an edge the compiler says that is null" : null).FirstOrDefault(found => found is not null)
            ?? (Programs?.Problem(Bound, id => ids.TryGetValue(id, out var node) && node.WithProject) is { } around ? $"what runs around a program's tests: {around}" : null)
            ?? (Published is { } published && published.Any(string.IsNullOrWhiteSpace) ? "a name it publishes is empty" : null)
            ?? (PublishesTaken && Published is null ? "it publishes what its imports take, and publishes nothing of its own: only a file it publishes names of does" : null)
            ?? (ProjectsAt is { } projectsAt && (projectsAt.Count == 0 || projectsAt.Any(string.IsNullOrWhiteSpace)) ? "a directory of a project it installs is empty, or it names none" : null)
            ?? (LayoutRoots is { } layoutRoots && (layoutRoots.Count == 0 || layoutRoots.Any(string.IsNullOrWhiteSpace)) ? "a root of its layout it names is empty, or it names none" : null)
            ?? (LeftOut is { } leftOut && (leftOut.Count == 0 || leftOut.Any(string.IsNullOrWhiteSpace) || leftOut.Zip(leftOut.Skip(1)).Any(pair => string.CompareOrdinal(pair.First, pair.Second) >= 0))
                ? "a name of the code no build compiles is empty, named twice or out of ordinal order, or it names none" : null)
            ?? (Sees is { } sees && (sees.Count == 0 || sees.Any(string.IsNullOrWhiteSpace) || sees.Distinct(StringComparer.Ordinal).Count() < sees.Count)
                ? "a build unit it sees is empty or named twice, or it names none" : null)
            ?? (Surface?.Problem() is { } shown ? $"what it shows other files: {shown}" : null)
            ?? (Built?.Problem() is { } built ? $"what its project's own code reaches: {built}" : null)
            ?? (NodesByValue is { } byValue && (InstancesByValue || byValue.Count == 0)
                ? "it names the nodes whose code binds a value's members as C# does, and none, or the whole file binds so: where the whole file does or none does, the set is absent" : null)
            ?? (NodesByValue ?? Enumerable.Empty<QualifiedName>()).Select(node => node is null ? "it says the code of a node that is null binds a value's members as C# does"
                : !ids.ContainsKey(node) ? $"it says the code of '{node}' binds a value's members as C# does, which it holds no node of"
                : null).FirstOrDefault(found => found is not null)
            ?? (LoadRoots is { } loadRoots && (loadRoots.Any(root => root is null || root.Problem() is not null) || loadRoots.Distinct().Count() < loadRoots.Count)
                ? "a root a runner names what it loads from that it gives is null, empty or not cleaned, or given twice" : null)
            ?? (DirectoryFiles is { } loaded && (loaded.Count == 0 || loaded.Any(one => one is null || !one.Sound()) || loaded.DistinctBy(one => one.Lookup, StringComparer.Ordinal).Count() < loaded.Count)
                ? $"what it says its directory is loaded as is none, is of a lookup that is none of {string.Join(", ", CodeDirectoryLookups.All)} or given twice, or names no file, or one empty, not cleaned or twice" : null)
            ?? (Generated is { } generated && string.IsNullOrWhiteSpace(generated) ? "it says it is generated and not why" : null)
            ?? Gives?.Problem()
            ?? (Dynamic ?? []).Select(mark => MarkProblem(mark, ids.ContainsKey, lineCount)).FirstOrDefault(found => found is not null)
            ?? LinkProblem()
            ?? LiteralProblem(ids, members, lineCount)
            ?? (Paths is { Count: 0 } ? "it lists no path its code makes: where there is none, the list is absent" : null)
            ?? (Paths ?? []).Select(path => path is null ? "it holds a path that is null"
                : path.Problem(lineCount) is { } wrong ? $"the path '{path.Names}' its code makes: {wrong}"
                : path.Node is { } holder && !ids.ContainsKey(holder) ? $"the path '{path.Names}' its code makes is made by '{holder}', which it holds no node of"
                : BindingProblem(path.Binds, path.Node, ids, members) is { } unbound ? $"the path '{path.Names}' its code makes {unbound}"
                : null).FirstOrDefault(found => found is not null)
            ?? (BuiltInCalls is { Count: 0 } ? "it lists no call of a function its language gives: where there is none, the list is absent" : null)
            ?? (BuiltInCalls ?? []).Select(call => call is null ? "it holds a call of a function its language gives that is null"
                : string.IsNullOrWhiteSpace(call.Name) ? "a function its language gives that it calls has no name"
                : call.Line < 1 || call.Line > lineCount ? $"it calls '{call.Name}' on line {call.Line.ToString(CultureInfo.InvariantCulture)}, outside the file's {lineCount.ToString(CultureInfo.InvariantCulture)}"
                : call.Node is { } caller && !ids.ContainsKey(caller) ? $"'{call.Name}' is called by '{caller}', which it holds no node of"
                : null).FirstOrDefault(found => found is not null)
            ?? (Items is { Count: 0 } ? "it lists nothing its project takes in: where there is nothing, the list is absent" : null)
            ?? (Items ?? []).Select(item => item is null ? "it holds an item that is null"
                : item.Problem(lineCount) is { } wrong ? $"what its project takes in on line {item.Line.ToString(CultureInfo.InvariantCulture)}: {wrong}"
                : null).FirstOrDefault(found => found is not null)
            ?? (Code is { } ownCode && ownCode.Problem() is { } codeProblem ? $"what of the files below it its project builds as its code: {codeProblem}" : null)
            ?? (Generates is { Count: 0 } ? "it names no language a generator writes code in: where there is none, the list is absent" : null)
            ?? (SaysOfCode && Code is not null ? "it says which of the code below it is its own, as a project does, and that it may say so of the projects that import it, as a file they import does" : null)
            ?? (Generates is { } generates && (generates.Any(string.IsNullOrWhiteSpace) || generates.Distinct(StringComparer.Ordinal).Count() != generates.Count) ? "a language it says a generator writes code in is empty, or named twice" : null)
            ?? (Analyzers is { Count: 0 } ? "it lists nothing it takes in that may run a generator: where there is none, the list is absent" : null)
            ?? (Analyzers ?? []).Select(analyzer => analyzer is null ? "what it takes in that may run a generator holds a null" : analyzer.Problem() is { } wrong ? $"what it takes in that may run a generator: {wrong}" : null).FirstOrDefault(found => found is not null)
            ?? (Analyzers is { } analyzers && !analyzers.SequenceEqual(analyzers.Order(ExtractAnalyzer.InOrder)) ? "what it takes in that may run a generator is not in order of kind and name" : null)
            ?? (Analyzers is { } taken && taken.Distinct().Count() != taken.Count ? "what it takes in that may run a generator names one twice" : null)
            ?? (Unread is { } unread && string.IsNullOrWhiteSpace(unread) ? "it says its code is in a language nothing reads and not which" : null)
            ?? Lack?.Problem()
            ?? Shape?.Problem()
            ?? (Lack is not null && !(Dynamic ?? []).Any(mark => mark is not null && CodeGraphResolverMarks.IsWholeFile(mark.Kind)) ? "it says what its resolver lacked, and is marked bound whole" : null)
            ?? (TagsOfTests().Any(tag => string.IsNullOrEmpty(tag.Name)) ? "a tag a test of it carries is empty" : null)
            ?? (Texts().FirstOrDefault(text => !IsWhole(text)) is { } cut ? $"it holds text that is no whole UTF-16, a surrogate cut from its pair: '{cut}'" : null);
    }

    /// <summary>What is wrong with what may change its variables, and with the conditions made of those; none where nothing is.</summary>
    private string? ChangeProblem()
    {
        var changes = Changes ?? [];

        for (var at = 0; at < changes.Count; at++)
        {
            if (changes[at] is not { } change || !CodeChangeKinds.All.Contains(change.Kind, StringComparer.Ordinal) || string.IsNullOrWhiteSpace(change.Name) || change.Argument is < 0
                || (change.Kind == CodeChangeKinds.Assertion ? string.IsNullOrWhiteSpace(change.On) || string.IsNullOrWhiteSpace(change.Of) || string.IsNullOrWhiteSpace(change.Through) : (change.On ?? change.Of ?? change.Through) is not null))
            {
                return "what may change a variable of its is of no kind there is, or names nothing";
            }

            if (change.Next is { } next && (next <= at || next >= changes.Count))
            {
                return $"what may change a variable of its by '{change.Name}' is followed by one that is not after it";
            }
        }

        for (var at = 0; at < (Unless?.Count ?? 0); at++)
        {
            if (Unless![at] is not { } unless || unless.From < 0 || unless.To < unless.From || unless.To > changes.Count
                || unless.Before is < 0 || unless.Before >= at || unless.Also is < 0 || unless.Also >= at)
            {
                return "a condition it says a value on is of no change it holds, or of a condition not before it";
            }
        }

        return Changes is { Count: 0 } || Unless is { Count: 0 } || Globals is { Count: 0 } ? "it lists no change of a variable, no condition or no global: where there is none, the list is absent"
            : (Globals ?? []).Any(string.IsNullOrWhiteSpace) || (Globals ?? []).Distinct(StringComparer.Ordinal).Count() < (Globals?.Count ?? 0) ? "a global its functions name is empty, or named twice"
            : null;
    }

    /// <summary>
    /// The names <paramref name="qualifier"/>, the qualifier of one of this extract's references, writes, joined by dots:
    /// its own name, or - where it is a chain written as links (<see cref="ExtractQualifier.Link"/>) - the names of each
    /// link's qualifier and the link's own name, from the chain's first to its last, its links followed back from the last
    /// on a loop of their own; <see langword="null"/> where it writes none. The one reading of a chain's names.
    /// </summary>
    /// <param name="qualifier">A qualifier of one of <see cref="References"/>, or none.</param>
    public string? Written(ExtractQualifier? qualifier)
    {
        if (qualifier?.Link is not { } link)
        {
            return qualifier?.Name?.ToString();
        }

        var names = new List<string>();
        var references = References ?? [];

        // Each link's name, last first. Every link names a reference made before its own, so the walk ends; one that does
        // not - which Problem refuses - ends it there.
        for (var at = link; at >= 0 && at < references.Count;)
        {
            names.Add(references[at].Name);

            if (references[at].Qualifier is { Link: { } next } && next < at)
            {
                at = next;
                continue;
            }

            if (references[at].Qualifier is { Link: null, Name: { } first })
            {
                names.Add(first.ToString());
            }

            break;
        }

        names.Reverse();
        return string.Join('.', names);
    }

    /// <summary>
    /// What is wrong with the chains its references write as links (<see cref="ExtractQualifier.Link"/>); none where
    /// nothing is. A link names a reference made before its own, so following links always ends; a linked qualifier is a
    /// chain's - of a value, a name or a type - and names nothing itself; and the reference it links writes names of its own or
    /// links on, so the chain's names are read whole - but in a file bound by its declarations (<see cref="ByDeclaration"/>), where a
    /// link is to what that reference is bound to, and no chain of names.
    /// </summary>
    private string? LinkProblem()
    {
        var references = References ?? [];

        for (var at = 0; at < references.Count; at++)
        {
            if (references[at]?.Qualifier is { Or: { } or } && (or.Or is not null || or.Link < 0 || or.Link >= at || (or.Link is not null && (or.Name is not null || or.Kind != CodeQualifierKinds.Value))))
            {
                return $"a reference to '{references[at].Name}' says beside what its value is that it is what no reference before it gives, or more than one thing more";
            }

            if (references[at]?.Qualifier is not { Link: { } link } qualifier)
            {
                continue;
            }

            var named = $"a reference to '{references[at].Name}'";

            if (link < 0 || link >= at)
            {
                return $"{named} links its qualifier to reference {link.ToString(CultureInfo.InvariantCulture)}, which is not one made before it";
            }

            if (qualifier.Kind is not (CodeQualifierKinds.Value or CodeQualifierKinds.Named or CodeQualifierKinds.Type))
            {
                return $"{named} links its qualifier of kind '{qualifier.Kind}', and only a chain of a value, of a name or of a type is written as links";
            }

            if (qualifier.Name is not null)
            {
                return $"{named} links its qualifier and names '{qualifier.Name}' too: a linked chain's names are its links'";
            }

            if (!ByDeclaration && references[link]?.Qualifier is not { WritesNames: true })
            {
                return $"{named} links its qualifier to the reference to '{references[link]?.Name}', whose qualifier writes no name";
            }
        }

        return null;
    }

    /// <summary>
    /// What is wrong with the order of the groups of <paramref name="roots"/>, the address roots of one file in the order it
    /// declares them (<see cref="ExtractAddressRoot.Group"/>): the roots of one prefix that are one of several
    /// (<see cref="ExtractAddressRoot.Either"/>) stand in their groups' order, from 0 - the link tries them in the order they
    /// are declared, and a later group stands only where no earlier one names a file, so a root of a group lower than one
    /// declared before it, or than 0, would be tried after a group that stands before it, and a group met again after another
    /// would be split by it. One pass, a step each root; null where nothing is wrong.
    /// </summary>
    private static string? GroupsOutOfOrder(IReadOnlyList<ExtractAddressRoot> roots)
    {
        var reached = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var root in roots)
        {
            Work.Step();

            if (!root.Either)
            {
                continue;
            }

            if (root.Group < reached.GetValueOrDefault(root.Prefix))
            {
                return string.Create(CultureInfo.InvariantCulture, $"its address root of '{root.Prefix}' stands in the group {root.Group} of the files its address may be, after one of a later group of that prefix, or below 0: the groups of one prefix stand in their order");
            }

            reached[root.Prefix] = root.Group;
        }

        return null;
    }

    /// <summary>What is wrong with the literals it holds: each value once, holding a character, each place on one of its lines and in one of its nodes.</summary>
    private string? LiteralProblem(Dictionary<QualifiedName, ExtractNode> ids, Dictionary<QualifiedName, QualifiedName> members, int lineCount)
    {
        var values = new HashSet<string>(StringComparer.Ordinal);

        foreach (var literal in Literals ?? [])
        {
            if (literal is null)
            {
                return "it holds a literal that is null";
            }

            if (string.IsNullOrEmpty(literal.Value))
            {
                return "it holds a literal of no value, and only a literal that holds a character is kept";
            }

            if (!values.Add(literal.Value))
            {
                return $"it holds the literal '{literal.Value}' twice: a value is kept once, with every place it is written";
            }

            if (literal.Places is not { Count: > 0 } places)
            {
                return $"its literal '{literal.Value}' is written nowhere";
            }

            foreach (var place in places)
            {
                if (place is null)
                {
                    return $"its literal '{literal.Value}' holds a place that is null";
                }

                if (!Within(place.Line, lineCount))
                {
                    return $"its literal '{literal.Value}' is on line {place.Line.ToString(CultureInfo.InvariantCulture)}, outside its {lineCount.ToString(CultureInfo.InvariantCulture)} lines";
                }

                if (place.Node is { } node && !ids.ContainsKey(node))
                {
                    return $"its literal '{literal.Value}' is held by '{node}', which it holds no node of";
                }

                if (BindingProblem(place.Binds, place.Node, ids, members) is { } unbound)
                {
                    return $"its literal '{literal.Value}' on line {place.Line.ToString(CultureInfo.InvariantCulture)} {unbound}";
                }
            }
        }

        return null;
    }

    /// <summary>The place of each reference a read of its literals or its paths binds what it reads by (<see cref="ExtractBinding.Reference"/>), each once.</summary>
    [JsonIgnore]
    internal IEnumerable<int> Binds
        => (Literals ?? []).SelectMany(literal => literal.Places).Select(place => place.Binds).Concat((Paths ?? []).Select(path => path.Binds)).OfType<ExtractBinding>().Select(binds => binds.Reference).Distinct();

    /// <summary>
    /// What is wrong with <paramref name="binds"/>, the type what is read where the code of <paramref name="node"/> reads it is
    /// bound to, said of what reads; <see langword="null"/> where nothing is, or none is bound: the reference it names must be
    /// one of the extract's, of a type, made in the member that code is of - by it, or by a lambda or a local function of the same
    /// member, which reads what a variable of the member holds (<see cref="MemberOf"/>) -, and the key it binds below a key's path as a path is written.
    /// </summary>
    private string? BindingProblem(ExtractBinding? binds, QualifiedName? node, Dictionary<QualifiedName, ExtractNode> ids, Dictionary<QualifiedName, QualifiedName> members)
    {
        if (binds is null)
        {
            return null;
        }

        var at = binds.Reference.ToString(CultureInfo.InvariantCulture);

        if (binds.Reference < 0 || binds.Reference >= (References ?? []).Count)
        {
            return $"binds what it reads to the type its reference {at} names, and it holds no reference there";
        }

        var reference = References![binds.Reference];

        if (reference is null || reference.Kind != CodeEdgeKinds.References)
        {
            return $"binds what it reads to its reference {at}, which names no type";
        }

        if (node is null || (reference.From != node && MemberOf(reference.From, ids, members) != MemberOf(node, ids, members)))
        {
            return $"binds what it reads to its reference {at}, which no code of the member that reads makes";
        }

        return binds.Under is { } under && (under.Length == 0 || under != CodeKeyPaths.Canonical(under))
            ? $"binds what it reads below '{under}', which is no key's path as a path is written"
            : null;
    }

    /// <summary>
    /// The member the node <paramref name="id"/> is of: the outermost one a lambda or a local function stands in, at any depth;
    /// itself where it stands in none. Each node is climbed once, its answer kept in <paramref name="members"/>.
    /// </summary>
    private static QualifiedName MemberOf(QualifiedName id, Dictionary<QualifiedName, ExtractNode> ids, Dictionary<QualifiedName, QualifiedName> members)
    {
        var climbed = new List<QualifiedName>();
        var at = id;
        QualifiedName? found;

        while (!members.TryGetValue(at, out found))
        {
            Work.Step();
            climbed.Add(at);

            if (!ids.TryGetValue(at, out var node) || node.Parent is not { } parent || !ids.TryGetValue(parent, out var holder) || holder.Kind != CodeNodeKinds.Member)
            {
                found = at;
                break;
            }

            at = parent;
        }

        foreach (var each in climbed)
        {
            members[each] = found;
        }

        return found;
    }

    /// <summary>
    /// This extract bound to nothing, as its resolver could not bind it: bound, every reference's targets and constructor
    /// none and none said to make no value (<see cref="ExtractReference.MakesNone"/>) or to be no word's run (<see cref="ExtractReference.Implied"/>), no edge the compiler says and no instance it tells, and marked unbound at its first line with
    /// why <paramref name="lack"/> says (<see cref="CodeGraphResolverMarks.Unbound"/>) in place of each of the contract's marks it held
    /// (<see cref="CodeGraphResolverMarks.IsOne"/>); every other mark kept, and its declarations, so what names them is still
    /// told.
    /// </summary>
    /// <param name="lack">What its resolver lacked to bind its project.</param>
    /// <returns>This very extract where it is bound to nothing for that already, so a tool that stays away has nothing written or linked again.</returns>
    public FileExtract UnboundBy(ExtractLack lack)
    {
        ArgumentNullException.ThrowIfNull(lack);
        return Lack == lack ? this : UnboundBy(lack.Why) with { Lack = lack };
    }

    /// <summary>Why its resolver bound it to nothing (<see cref="CodeGraphResolverMarks.Unbound"/>); null where it did not.</summary>
    [JsonIgnore]
    internal string? Unbound => (Dynamic ?? []).FirstOrDefault(mark => mark?.Kind == CodeGraphResolverMarks.Unbound)?.Why;

    /// <summary>
    /// This extract without what its resolver lacked (<see cref="Lack"/>) where it is no more marked bound to nothing for that: one a
    /// resolver binds is made of the extract the graph held of the file, which may be one a tool that was missing left unbound.
    /// </summary>
    internal FileExtract LackAsMarked()
        => Lack is { } lack && !(Dynamic ?? []).Any(mark => mark?.Kind == CodeGraphResolverMarks.Unbound && mark.Why == lack.Why) ? this with { Lack = null } : this;

    /// <summary>This extract bound to nothing as <see cref="UnboundBy(ExtractLack)"/> binds it, for what is wrong with it alone, its project's other files bound or not: no test runs for it, but where its tool failed.</summary>
    /// <param name="why">Why it is not bound.</param>
    /// <param name="toolFailed">Whether its language's tool failed on it (<see cref="ExtractDynamic.ToolFailed"/>).</param>
    public FileExtract UnboundBy(string why, bool toolFailed = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        return this with
        {
            Bound = true,
            Nodes = [.. Nodes.Select(node => node.InitializedBy is null ? node : node with { InitializedBy = null })],
            References = [.. References.Select(reference => reference.IsByName ? reference : reference with { Targets = [], Perhaps = null, Constructor = reference.Constructor is null ? null : [], MakesNone = false, Implied = false })],
            Edges = null,
            Programs = null,
            Lack = null,
            Shape = null,
            Dynamic = [new ExtractDynamic(1, why, CodeGraphResolverMarks.Unbound) { ToolFailed = toolFailed }, .. Dynamic.Where(mark => !CodeGraphResolverMarks.IsOne(mark.Kind))],
        };
    }

    /// <summary>
    /// This extract with every node's digest set from <paramref name="text"/>, the file's text it was made from: what the
    /// core does once an implementation has answered, and nothing else does - a digest an implementation set is never
    /// kept. Each is read from the text by position (<see cref="CodeGraphIds.Digest(CodeText, int, int)"/>), so a node over
    /// a whole file of any size is digested without its lines made strings, and once for all the nodes of the same lines, so a
    /// file written on one line is read once, however many it declares there. A node whose lines are not the file's is left
    /// without one, for <see cref="Problem"/> to refuse.
    /// </summary>
    /// <param name="text">The file's text.</param>
    public FileExtract WithDigests(CodeText text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var count = text.LineIndex.Count;
        using var digests = new LineDigests();
        Dictionary<(int Start, int End), string> made = [];

        return this with
        {
            Nodes = [.. (Nodes ?? []).Select(node => node is null ? node! : node with
            {
                Digest = node.Start >= 1 && node.End >= node.Start && node.End <= count ? Of(node.Start, node.End) : null,
            })],
        };

        string Of(int start, int end)
        {
            if (!made.TryGetValue((start, end), out var digest))
            {
                made[(start, end)] = digest = digests.Of(text, start, end);
            }

            return digest;
        }
    }

    /// <summary>Each name of <see cref="LeftOut"/> with each line that writes it, of an extract its reader made in this process; on no line of one that was stored, which keeps the names alone.</summary>
    [JsonIgnore]
    internal IReadOnlyList<(int Line, string Name)> LeftOutAt { get => field ?? [.. (LeftOut ?? []).Select(name => (0, name))]; private init; }

    /// <summary>This extract with <paramref name="names"/>, each with its line, as those its code no build compiles writes (<see cref="LeftOut"/>).</summary>
    internal FileExtract LeavingOut(IEnumerable<(int Line, string Name)> names)
    {
        var at = Work.Each(names).Distinct().ToList();
        return this with { LeftOutAt = at, LeftOut = at.Count == 0 ? null : [.. at.Select(name => name.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] };
    }

    /// <summary>
    /// This extract with every field that names a line given the line <paramref name="line"/> gives - each node's first
    /// and last lines and the line its body begins on, and the line of each import, reference, dynamic mark, literal,
    /// path its code makes, thing its project takes in and edge -
    /// the one way an extract's lines are moved: where a markup file's reader gives embedded code a text of its own whose
    /// lines are not the host's, each written where its pieces need, and says on which of the host's lines each stands. Each
    /// place in the text (<see cref="ExtractNode.At"/>, <see cref="ExtractReference.At"/>) is of that text of its own too: given
    /// the host's where <paramref name="place"/> says it, and none where it does not.
    /// </summary>
    /// <param name="line">The line each line is given.</param>
    /// <param name="place">The place in the host's text each place is given, null for none; no place is kept where this is null.</param>
    internal FileExtract Relined(Func<int, int> line, Func<int, int?>? place = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        return (this with
        {
            Nodes = [.. Nodes.Select(node => node with { Start = line(node.Start), End = line(node.End), BodyStart = node.BodyStart is { } body ? line(body) : null, At = Placed(node.At) })],
            Imports = [.. Imports.Select(import => import with { Line = line(import.Line) })],
            References = [.. References.Select(reference => reference with { Line = line(reference.Line), At = Placed(reference.At) })],
            Dynamic = [.. Dynamic.Select(dynamic => dynamic with { Line = line(dynamic.Line) })],
            Literals = Literals is null ? null : [.. Literals.Select(literal => literal with { Places = [.. literal.Places.Select(place => place with { Line = line(place.Line) })] })],
            Paths = Paths is null ? null : [.. Paths.Select(path => path with { Line = line(path.Line) })],
            BuiltInCalls = BuiltInCalls is null ? null : [.. BuiltInCalls.Select(call => call with { Line = line(call.Line) })],
            Items = Items is null ? null : [.. Items.Select(item => item with { Line = line(item.Line) })],
            Edges = Edges is null ? null : [.. Edges.Select(edge => edge with { Line = line(edge.Line) })],
        }).LeavingOut(LeftOutAt.Select(name => (line(name.Line), name.Name)));

        int? Placed(int? at) => at is { } there ? place?.Invoke(there) : null;
    }

    /// <summary>
    /// This extract with every field that names a reference by its place - a chain's link (<see cref="ExtractQualifier.Link"/>),
    /// what a literal or a path binds what it reads by (<see cref="ExtractBinding"/>) -
    /// naming it where <paramref name="reference"/> puts it: the one way an extract's references are moved, where they are put
    /// after others' (<see cref="Joined"/>, and a markup reader's merge of the code it embeds). The references themselves stand as they are: whoever moves them puts them where it says.
    /// </summary>
    /// <param name="reference">The place each reference's place is given.</param>
    internal FileExtract Placed(Func<int, int> reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        return this with
        {
            References = [.. References.Select(made => made.Qualifier is { } qualifier && (qualifier.Link ?? qualifier.Or?.Link) is not null
                ? made with
                {
                    Qualifier = qualifier with
                    {
                        Link = qualifier.Link is { } link ? reference(link) : null,
                        Or = qualifier.Or is { Link: { } beside } or ? or with { Link = reference(beside) } : qualifier.Or,
                    },
                }
                : made)],
            Literals = Literals is null ? null : [.. Literals.Select(literal => literal with { Places = [.. literal.Places.Select(place => place.Binds is { } binds ? place with { Binds = binds with { Reference = reference(binds.Reference) } } : place)] })],
            Paths = Paths is null ? null : [.. Paths.Select(path => path.Binds is { } binds ? path with { Binds = binds with { Reference = reference(binds.Reference) } } : path)],
        };
    }

    /// <summary>
    /// This extract with its ways (<see cref="Ways"/>) standing after <paramref name="before"/> others, each field that names one naming it
    /// there: where a markup file's reader puts the ways of the code it embeds after others'.
    /// </summary>
    /// <param name="before">How many ways stand before.</param>
    internal FileExtract WaysAfter(int before)
        => Ways is null || before == 0 ? this : this with
        {
            Ways = [.. Ways.Select(way => way.To is { } to ? way with { To = [.. to.Select(at => at + before)] } : way)],
            References = [.. References.Select(reference => reference.Way is { } way ? reference with { Way = way + before } : reference)],
        };

    /// <summary>This extract with each node that says whether some of what its code names has a way (<see cref="ExtractNode.OnWay"/>) saying so by its references: what each reader that makes them does last.</summary>
    internal FileExtract OnWays()
    {
        if (Ways is null)
        {
            return this;
        }

        var from = Work.Each(References).Where(reference => reference.Way is not null).Select(reference => reference.From).ToHashSet();
        return this with { Nodes = [.. Nodes.Select(node => node.OnWay == from.Contains(node.Id) ? node : node with { OnWay = !node.OnWay })] };
    }

    /// <summary>
    /// This extract with every field that names one of its nodes given the id <paramref name="renamed"/> gives - each
    /// node's id, the id of the node it is declared inside and of each node its name is written onto
    /// (<see cref="ExtractNode.SuffixOf"/>), the node each reference is made from and the node of its own file it names
    /// (<see cref="CodeQualifierKinds.Own"/>), the nodes a reference is bound to, each end of an edge, the node each literal and each path its code makes is held by, and of
    /// each mark the node it stands in (<see cref="ExtractDynamic.Node"/>) - an id of code outside kept as it is - and each node whose code binds a value's
    /// members as C# does (<see cref="NodesByValue"/>), so no field is left naming a node by an id the extract no longer gives it: the one way an
    /// extract's ids are moved, where a reader gives each node its id once the file is read, where a markup file's reader
    /// tells apart the ids of the code it embeds, and where one node is folded into another.
    /// </summary>
    /// <param name="renamed">The id each id is given: itself, where it is kept.</param>
    internal FileExtract Renamed(Func<QualifiedName, QualifiedName> renamed)
    {
        ArgumentNullException.ThrowIfNull(renamed);

        return this with
        {
            Nodes = [.. Nodes.Select(node => node with
            {
                Id = renamed(node.Id),
                Parent = node.Parent is { } parent ? renamed(parent) : null,
                SuffixOf = node.SuffixOf is { } onto ? [.. onto.Select(renamed)] : null,
                InitializedBy = node.InitializedBy is { } binds ? [.. binds.Select(Id)] : null,
            })],
            References = [.. References.Select(reference => reference with
            {
                From = renamed(reference.From),
                Qualifier = reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } own } named ? named with { Name = renamed(own) } : reference.Qualifier,
                Targets = reference.Targets is { } targets ? [.. targets.Select(Id)] : null,
                Perhaps = reference.Perhaps is { } perhaps ? [.. perhaps.Select(Id)] : null,
                Constructor = reference.Constructor is { } constructor ? [.. constructor.Select(Id)] : null,
            })],
            Edges = Edges is null ? null : [.. Edges.Select(edge => edge with { From = Id(edge.From), To = Id(edge.To) })],
            Programs = Programs is { } programs ? programs with { Around = [.. programs.Around.Select(Id)] } : null,
            Literals = Literals is null ? null : [.. Literals.Select(literal => literal with { Places = [.. literal.Places.Select(place => place.Node is { } node ? place with { Node = renamed(node) } : place)] })],
            Paths = Paths is null ? null : [.. Paths.Select(path => path.Node is { } node ? path with { Node = renamed(node) } : path)],
            BuiltInCalls = BuiltInCalls is null ? null : [.. BuiltInCalls.Select(call => call.Node is { } node ? call with { Node = renamed(node) } : call)],
            Dynamic = [.. Dynamic.Select(mark => mark with { Node = mark.Node is { } node ? renamed(node) : null })],
            Ways = Ways is null ? null : [.. Ways.Select(way => way.Variables is { } variables ? way with { Variables = [.. variables.Select(renamed)] } : way)],
            NodesByValue = NodesByValue is { } byValue ? byValue.Select(renamed).ToHashSet() : null,
            Surface = Surface is { Also: { } also } surface ? surface with { Also = [.. also.Select(place => place with { Id = Id(place.Id) })] } : Surface,
        };

        // A node's id as a field holds it: the one it is given, one of code outside kept as it is.
        string Id(string id) => CodeGraphOutside.Is(id) ? id : renamed(QualifiedName.Of(id)).Whole();
    }

    /// <summary>What <paramref name="one"/> and <paramref name="other"/>, one reference as two readings bind it, only may be of: what neither says it is; null for nothing.</summary>
    private static IReadOnlyList<string>? PerhapsOf(ExtractReference one, ExtractReference other)
    {
        if (one.Perhaps is null && other.Perhaps is null)
        {
            return null;
        }

        var sure = one.SureTargets().Concat(other.SureTargets()).ToHashSet(StringComparer.Ordinal);
        List<string> perhaps = [.. (one.Perhaps ?? []).Union(other.Perhaps ?? [], StringComparer.Ordinal).Where(target => !sure.Contains(target))];

        return perhaps.Count > 0 ? perhaps : null;
    }

    /// <summary>
    /// This extract, one reading of a file's text, joined with <paramref name="other"/>, another reading of the same text - as
    /// another build reads it, its defines taking other code, or as it is read under another build unit
    /// (<see cref="CodeFileInput.Units"/>) - so the file holds what either says of it: the one owner of how two readings of one
    /// text are one extract. A node of an id both hold is one, with what either says of it (<see cref="ExtractNode.JoinedWith"/>);
    /// one the other holds alone is added. A reference of the other's that <paramref name="pairs"/> pairs with one of this - the
    /// same reference, as both readings made it - is given every target and constructor either binds it to, and names only the type a declaration
    /// is of (<see cref="ExtractReference.MakesNone"/>), or runs a constructor no word writes (<see cref="ExtractReference.Implied"/>),
    /// only where both say so, and only may be of a target (<see cref="ExtractReference.Perhaps"/>) where neither says it is; every other is
    /// added, and each field that names a reference by its place - a chain's link, what a literal or a path binds what it reads
    /// by - names it where it now stands (<see cref="Placed"/>). Each scope, import, address root, literal's place, path, mark and edge
    /// either holds is held once - but a mark of code one leaves unread (<see cref="ExtractDynamic.Unread"/>), which stands only where both do: the branch of a directive the
    /// other's defines take is read, and a name is one of code left out (<see cref="LeftOut"/>) only of a place both leave out; and a node's
    /// code binds a value's members as C# does where either reading says it does (<see cref="InstancesByValueAt"/>). What only a
    /// build file says - what its project takes in and builds - and what else the extract says of itself as a whole
    /// are this reading's. The work is linear in the two extracts.
    /// </summary>
    /// <param name="other">The other reading of the same text.</param>
    /// <param name="pairs">
    /// For each of <paramref name="other"/>'s references, by its place, the place among this extract's of the reference it is,
    /// or null where it is one of its own; null to pair each with the one alike - made from the same node, of the same kind
    /// and name, on the same line and at the same place of it where its reader says one - in the order each reading made them.
    /// </param>
    internal FileExtract Joined(FileExtract other, IReadOnlyList<int?>? pairs = null)
    {
        ArgumentNullException.ThrowIfNull(other);

        // What a value is said on the condition of is said by the one reading of a file bound by its declarations.
        if (other.Unless is not null)
        {
            throw new ArgumentException("the other reading says what a value is on a condition, which a joined extract holds of its first reading alone", nameof(other));
        }

        pairs ??= Alike(other);

        if (pairs.Count != other.References.Count)
        {
            throw new ArgumentException($"{pairs.Count.ToString(CultureInfo.InvariantCulture)} pairings are given of {other.References.Count.ToString(CultureInfo.InvariantCulture)} references", nameof(pairs));
        }

        // Where each of the other's references stands among the joined ones, and every field of the other's that names one
        // by its place naming it there.
        var placeOf = new int[other.References.Count];
        var next = References.Count;

        for (var at = 0; at < other.References.Count; at++)
        {
            Work.Step();
            placeOf[at] = pairs[at] ?? next++;
        }

        var moved = other.Placed(at => at >= 0 && at < placeOf.Length ? placeOf[at] : at).WaysAfter(Ways?.Count ?? 0);
        var references = new List<ExtractReference>(References);

        for (var at = 0; at < moved.References.Count; at++)
        {
            Work.Step();
            var reference = moved.References[at];

            if (pairs[at] is { } held)
            {
                references[held] = references[held].Targets is { } targets && reference.Targets is { } more
                    ? references[held] with { Targets = [.. targets.Union(more, StringComparer.Ordinal)], Perhaps = PerhapsOf(references[held], reference), Constructor = UnionOf(references[held].Constructor, reference.Constructor), MakesNone = references[held].MakesNone && reference.MakesNone, Implied = references[held].Implied && reference.Implied }
                    : references[held];
            }
            else
            {
                references.Add(reference);
            }
        }

        // Each node's code binds a value's members as C# does where either reading says it does.
        var nodes = new List<ExtractNode>(Nodes);
        var byValue = new List<bool>(Nodes.Count + other.Nodes.Count);
        var placed = new Dictionary<QualifiedName, int>();

        for (var at = 0; at < Nodes.Count; at++)
        {
            Work.Step();
            placed.TryAdd(Nodes[at].Id, at);
            byValue.Add(InstancesByValueAt(Nodes[at].Id));
        }

        foreach (var node in other.Nodes)
        {
            Work.Step();

            if (placed.TryGetValue(node.Id, out var held))
            {
                nodes[held] = nodes[held].JoinedWith(node);
                byValue[held] |= other.InstancesByValueAt(node.Id);
            }
            else
            {
                placed[node.Id] = nodes.Count;
                nodes.Add(node);
                byValue.Add(other.InstancesByValueAt(node.Id));
            }
        }

        var scopes = Scopes.Select(scope => scope.Name).ToHashSet();
        var imports = Imports.Select(ImportKey).ToHashSet();
        var paths = (Paths ?? []).ToHashSet();
        var edges = (Edges ?? []).Union(other.Edges ?? []).ToList();
        var calls = (BuiltInCalls ?? []).Union(moved.BuiltInCalls ?? []).ToList();
        List<ExtractPath> made = [.. Paths ?? [], .. (moved.Paths ?? []).Where(paths.Add)];

        // What one reading leaves unread is read where the other reads it.
        var unread = other.Dynamic.Where(mark => mark.Unread).ToHashSet();

        return (this with
        {
            Nodes = nodes,
            Codes = Codes is null ? other.Codes : other.Codes is null ? Codes : CodeOwnCode.Joined([Codes, other.Codes]),
            CodeOutside = CodeOutside is { Length: > 0 } ? CodeOutside : other.CodeOutside ?? CodeOutside,
            CodeOrders = CodeOrders is null ? other.CodeOrders : [.. CodeOrders, .. (other.CodeOrders ?? []).Where(order => CodeOrders.All(held => held.Type != order.Type))],
            Surface = ExtractSurface.Joined(this, other),
            Ways = Ways is null ? other.Ways : [.. Ways, .. moved.Ways ?? []],
            Builds = Builds is null ? other.Builds : [.. Builds, .. (other.Builds ?? []).Where(build => Builds.All(held => held.Name != build.Name))],
            References = references,
            Scopes = [.. Scopes, .. other.Scopes.Where(scope => scopes.Add(scope.Name))],
            Imports = [.. Imports, .. other.Imports.Where(import => imports.Add(ImportKey(import)))],
            AddressRoots = [.. AddressRoots.Union(other.AddressRoots)],
            Dynamic = [.. Dynamic.Where(mark => !mark.Unread || unread.Contains(mark)).Union(other.Dynamic.Where(mark => !mark.Unread))],
            Literals = JoinedLiterals(Literals, moved.Literals),
            Paths = made.Count > 0 ? made : null,
            BuiltInCalls = calls.Count > 0 ? calls : null,
            Edges = edges.Count > 0 ? edges : null,
        }).LeavingOut(LeftOutAt.Intersect(other.LeftOutAt)).WithInstancesByValue(at => byValue[at]);

        // An import by all it says, its lists by their contents.
        static (ExtractImport Import, string? Show, string? Hide) ImportKey(ExtractImport import)
            => (import with { Show = null, Hide = null }, import.Show is null ? null : string.Join('\0', import.Show), import.Hide is null ? null : string.Join('\0', import.Hide));
    }

    /// <summary>
    /// Two lists of names joined, each name once, <paramref name="held"/>'s first: either alone where the other is none - one
    /// rule for every list of names a join of extracts or of nodes keeps.
    /// </summary>
    internal static IReadOnlyList<string>? UnionOf(IReadOnlyList<string>? held, IReadOnlyList<string>? more)
        => held is null ? more : more is null ? held : [.. held.Union(more, StringComparer.Ordinal)];

    /// <summary>
    /// For each of <paramref name="other"/>'s references, by its place, the place among this extract's of the one alike - made
    /// from the same node, of the same kind and name, on the same line, at the same place where one is said - two alike in all that paired in the order each reading
    /// made them; null where this holds none (<see cref="Joined"/>).
    /// </summary>
    private int?[] Alike(FileExtract other)
    {
        var held = new Dictionary<(QualifiedName From, string Kind, string Name, int Line, int? At, int Order), int>();

        foreach (var (at, key) in Keyed(this))
        {
            held.Add(key, at);
        }

        var pairs = new int?[other.References.Count];

        foreach (var (at, key) in Keyed(other))
        {
            pairs[at] = held.TryGetValue(key, out var found) ? found : null;
        }

        return pairs;

        // Each reference's place, with what makes it one and how many alike in all that the reading made before it.
        static IEnumerable<(int At, (QualifiedName, string, string, int, int?, int) Key)> Keyed(FileExtract extract)
        {
            var alike = new Dictionary<(QualifiedName, string, string, int, int?), int>();

            for (var at = 0; at < extract.References.Count; at++)
            {
                Work.Step();
                var reference = extract.References[at];
                var key = (reference.From, reference.Kind, reference.Name, reference.Line, reference.At);
                var order = alike.GetValueOrDefault(key);
                alike[key] = order + 1;
                yield return (at, (reference.From, reference.Kind, reference.Name, reference.Line, reference.At, order));
            }
        }
    }

    /// <summary>
    /// The literals of two readings of one text joined (<see cref="Joined"/>): each value once, with every place either writes
    /// it at, once - the other's already binding what they read by the references where the joined ones stand
    /// (<see cref="Placed"/>); null where neither holds any.
    /// </summary>
    private static List<ExtractLiteral>? JoinedLiterals(IReadOnlyList<ExtractLiteral>? literals, IReadOnlyList<ExtractLiteral>? other)
    {
        if (literals is null && other is null)
        {
            return null;
        }

        List<ExtractLiteral> joined = [.. literals ?? []];
        var at = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var index = 0; index < joined.Count; index++)
        {
            Work.Step();
            at.TryAdd(joined[index].Value, index);
        }

        foreach (var literal in other ?? [])
        {
            Work.Step();
            var places = literal.Places;

            if (at.TryGetValue(literal.Value, out var held))
            {
                var kept = joined[held].Places.ToHashSet();
                joined[held] = joined[held] with { Places = [.. joined[held].Places, .. places.Where(kept.Add)] };
            }
            else
            {
                at[literal.Value] = joined.Count;
                joined.Add(literal with { Places = places });
            }
        }

        return joined;
    }

    /// <summary>Whether <paramref name="line"/> is one of a file's <paramref name="lineCount"/> lines.</summary>
    internal static bool Within(int line, int lineCount) => line >= 1 && line <= lineCount;

    /// <summary>
    /// The line of a file of <paramref name="lineCount"/> lines nearest <paramref name="line"/>: what a reader's position
    /// before the file's first line or past its last is said as, so every line an extract names is the file's.
    /// </summary>
    /// <param name="line">A line a reader names, from 1.</param>
    /// <param name="lineCount">The file's lines.</param>
    public static int LineWithin(int line, int lineCount) => Math.Clamp(line, 1, Math.Max(lineCount, 1));

    /// <summary>
    /// Whether <paramref name="text"/> is whole UTF-16 - no surrogate apart from its pair - as a record is written in and
    /// read back: a cut that splits a pair is no text a store holds.
    /// </summary>
    internal static bool IsWhole(string text) => Apart(text, 0) < 0;

    /// <summary>The index of the first surrogate apart from its pair in <paramref name="text"/> from <paramref name="from"/> on; -1 where none is.</summary>
    internal static int Apart(string text, int from)
    {
        for (var at = from; at < text.Length; at++)
        {
            if (char.IsHighSurrogate(text[at]) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]))
            {
                at++;
            }
            else if (char.IsSurrogate(text[at]))
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>
    /// What is wrong with the nodes whose names are written onto others' (<see cref="ExtractNode.SuffixOf"/>): each must
    /// name nodes of <paramref name="ids"/>, and none its own names in turn - what they stand for is read back to names of
    /// their own, which a node written onto itself never reaches. Each node is walked once, from the first that names it.
    /// </summary>
    private static string? SuffixProblem(Dictionary<QualifiedName, ExtractNode> ids)
    {
        // 1 while a node's own are being walked, 2 once they are done.
        var walked = new Dictionary<QualifiedName, int>();

        foreach (var start in ids.Values.Where(node => node.SuffixOf is not null))
        {
            if (walked.ContainsKey(start.Id))
            {
                continue;
            }

            var path = new Stack<(ExtractNode Node, int Next)>();
            path.Push((start, 0));
            walked[start.Id] = 1;

            while (path.TryPop(out var at))
            {
                var onto = at.Node.SuffixOf ?? [];

                if (at.Next == onto.Count)
                {
                    walked[at.Node.Id] = 2;
                    continue;
                }

                path.Push(at with { Next = at.Next + 1 });
                var id = onto[at.Next];

                if (!ids.TryGetValue(id, out var under))
                {
                    return $"its node '{at.Node.Id}' stands for names written onto '{id}', which it holds no node of";
                }

                switch (walked.GetValueOrDefault(id))
                {
                    case 1:
                        return $"its node '{at.Node.Id}' stands for names written onto its own, through '{id}'";

                    case 0:
                        walked[id] = 1;
                        path.Push((under, 0));
                        break;
                }
            }
        }

        return null;
    }

    /// <summary>The texts of <paramref name="node"/>'s header as a store writes them: its type and its own part where it is held so (<see cref="ExtractNode.Signed"/>), else the whole header.</summary>
    private static IEnumerable<string> HeaderOf(ExtractNode node)
        => node.Signed is { Head: { } shared } ? [shared, node.Signed.Own] : [node.Signature];

    /// <summary>
    /// Every text the extract holds, each of which a store writes. A header held in parts (<see cref="ExtractNode.Signed"/>)
    /// is its type and its own part, as a store writes them, and is not joined.
    /// </summary>
    private IEnumerable<string> Texts()
        => (Nodes ?? []).SelectMany(node => (string?[])[node.Id.ToString(), node.Kind, node.Name, node.Qualified.ToString(), .. HeaderOf(node), node.SubKind, node.Scope?.ToString(), node.Parent?.ToString(), node.Summary, node.ValueType, node.Returns, node.Extends, node.SeenIn?.ToString(), .. node.Modifiers ?? [], .. node.Exports ?? [], .. (node.SuffixOf ?? []).Select(id => id.ToString()), .. node.Selectors ?? [], .. node.Templates ?? []])
            .Concat((Scopes ?? []).SelectMany(scope => (string?[])[scope.Name.ToString(), scope.Parent?.ToString()]))
            .Concat((Imports ?? []).SelectMany(import => (string?[])[import.Form, import.Target, import.From, import.Under, import.RootFrom, import.Through, import.Prefix, import.Serves, import.Of, .. import.Show ?? [], .. import.Hide ?? []]))
            .Concat((AddressRoots ?? []).SelectMany(root => (string?[])[root.Prefix, root.Directory, .. (root.Exports ?? []).SelectMany(export => (string[])[export.Key, .. export.Targets]), .. (root.Endings ?? []).SelectMany(ending => ending.Ends.Concat(ending.Becomes)), .. root.Mappings?.Texts() ?? [], root.Index, root.MappedIndex, root.DirectoryLookup]))
            .Concat(PathMappings?.Texts() ?? [])
            .Concat((OwnNames ?? []).SelectMany(name => (string[])[name.Key, .. name.Targets]))
            .Concat(Published ?? [])
            .Concat((Changes ?? []).SelectMany(change => (string?[])[change?.Kind, change?.Name, change?.On, change?.Of, change?.Through]))
            .Concat(Globals ?? [])
            .Concat(LeftOut ?? [])
            .Concat((References ?? []).Select(reference => reference?.Qualifier?.Or).OfType<ExtractQualifier>().SelectMany(or => (string?[])[or.Kind, or.Name?.ToString()]))
            .Concat(LayoutRoots ?? [])
            .Concat(ProjectsAt ?? [])
            .Concat(Sees ?? [])
            .Concat((LoadRoots ?? []).Select(root => root?.Directory))
            .Concat((DirectoryFiles ?? []).SelectMany(one => (string?[])[one?.Lookup, .. one?.Files ?? []]))
            .Concat((References ?? []).SelectMany(reference => (string?[])[reference.From.ToString(), reference.Kind, reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Name?.ToString(), .. reference.Targets ?? [], .. reference.Constructor ?? []]))
            .Concat(TextsOf(Edges))
            .Concat(Programs is { } programs ? [.. programs.Around ?? [], .. programs.Files ?? []] : [])
            .Concat(TextsOf(Dynamic))
            .Concat(Surface is { } surface ? [.. surface.Builds ?? [], .. (surface.Rows ?? []).SelectMany(row => (string?[])[row?.Kind, row?.In, row?.Name, row?.Digest]), .. (surface.Also ?? []).Select(place => place?.Id)] : [])
            .Concat(Built is { } built ? [.. built.Reaches ?? [], .. built.Files ?? [], .. TextsOf(built.Dynamic), .. TextsOf(built.Edges), .. (built.Types ?? []).SelectMany(type => type is null ? [] : (string?[])[type.Id, type.Scope, .. type.Names ?? []])] : [])
            .Concat((Literals ?? []).SelectMany(literal => (string?[])[literal.Value, .. (literal.Places ?? []).SelectMany(place => (string?[])[place?.Node?.ToString(), place?.Binds?.Under])]))
            .Concat((Nodes ?? []).SelectMany(node => node.Listed is { } listed ? (string?[])[.. listed.Frameworks, listed.Name, listed.Title] : []))
            .Concat(GroupsOfTests().Select(group => group.Name))
            .Concat(TagsOfTests().Select(tag => tag.Name))
            .Concat((Paths ?? []).SelectMany(path => (string?[])[path.Names, path.Within, path.Node?.ToString(), path.Binds?.Under]))
            .Concat((BuiltInCalls ?? []).SelectMany(call => (string?[])[call?.Name, call?.Node?.ToString()]))
            .Concat((Items ?? []).SelectMany(item => (string?[])[.. item.Files, .. item.Except ?? [], item.Seen, item.Embedded]))
            .Concat(Code?.Languages ?? [])
            .Concat(Generates ?? [])
            .Concat((Analyzers ?? []).SelectMany(analyzer => analyzer is null ? [] : (string?[])[analyzer.Kind, analyzer.Name]))
            .Concat((Code?.Steps ?? []).SelectMany(step => step is null ? [] : (string?[])[.. step.Files ?? [], .. step.Except ?? []]))
            .Append(Generated)
            .Append(Unread)
            .Append(Lack?.Language)
            .Append(Lack?.Project)
            .Append(Lack?.Why)
            .Concat(Shape is { } shape ? [.. (shape.Rows ?? []).SelectMany(row => row is null ? [] : (string?[])[row.Name, row.Digest, .. row.Of ?? []]), .. shape.Takes ?? [], .. shape.Stars ?? [], .. shape.Through ?? [], .. (shape.Modules ?? new Dictionary<string, string>()).SelectMany(module => (string?[])[module.Key, module.Value])] : [])
            .OfType<string>();

    /// <summary>What is wrong with <paramref name="dynamic"/>, a mark of a file of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    /// <param name="dynamic">The mark.</param>
    /// <param name="holds">Whether what holds it holds a node, by its id.</param>
    /// <param name="lineCount">The file's lines.</param>
    internal static string? MarkProblem(ExtractDynamic? dynamic, Func<QualifiedName, bool> holds, int lineCount)
        => dynamic is null || string.IsNullOrWhiteSpace(dynamic.Why) ? "it marks a line dynamic and not why"
            : dynamic.Kind is null ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} dynamic and names no kind of what it saw"
            : string.IsNullOrWhiteSpace(dynamic.Kind) ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} dynamic with a kind that is empty"
            : !Within(dynamic.Line, lineCount) ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} dynamic, outside its {lineCount.ToString(CultureInfo.InvariantCulture)} lines"
            : dynamic.Node is { } node && !holds(node) ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} in '{node}', which it holds no node of"
            : null;

    /// <summary>The texts of <paramref name="marks"/>, as <see cref="Texts"/> gives them.</summary>
    private static IEnumerable<string?> TextsOf(IReadOnlyList<ExtractDynamic>? marks)
        => (marks ?? []).SelectMany(dynamic => dynamic is null ? [] : (string?[])[dynamic.Why, dynamic.Kind, dynamic.Node?.ToString()]);

    /// <summary>The texts of <paramref name="edges"/> - the file's, or what its project's own code says -, as <see cref="Texts"/> gives them.</summary>
    private static IEnumerable<string?> TextsOf(IReadOnlyList<ExtractEdge>? edges)
        => (edges ?? []).SelectMany(edge => edge is null ? [] : (string?[])[edge.From, edge.To, edge.Kind]);

    /// <summary>Each group a test of the extract is in, those around it before it, each once, however many tests are in it.</summary>
    internal IEnumerable<CodeTestNames<string?>> GroupsOfTests() => CodeTestNames<string?>.Each((Nodes ?? []).Select(node => node?.Listed?.Groups));

    /// <summary>Each tag a test of the extract carries, those it carries before it first, each once, however many tests carry the same ones.</summary>
    internal IEnumerable<CodeTestNames<string>> TagsOfTests() => CodeTestNames<string>.Each((Nodes ?? []).Select(node => node?.Listed?.Tags));

    private static string Lines(ExtractNode node)
        => string.Create(CultureInfo.InvariantCulture, $"{node.Start}-{node.End}");
}

/// <summary>
/// A declaration's header as a node holds it (<see cref="ExtractNode.Signed"/>): whole, or the type its declaration writes
/// - one text, shared by every later declarator of the declaration - and the declarator's own part. The whole text is made
/// the first time it is asked for and kept then, so a declaration of many names of a long type holds the type once and each
/// name's own part, and nothing more until a header is read. Two are equal, and hash alike, as their whole texts are.
/// </summary>
/// <param name="head">The type the declaration writes, shared by every later declarator of it; <see langword="null"/> where the header is whole (<see cref="Own"/>).</param>
/// <param name="own">The declarator's own part after the type, or the whole header where <paramref name="head"/> is <see langword="null"/>.</param>
internal sealed class HeaderText(string? head, string own) : IEquatable<HeaderText>
{
    /// <summary>The whole text, made once it is first asked for.</summary>
    private string? _whole;

    /// <summary>The type the declaration writes, shared by every later declarator of it; <see langword="null"/> where the header is whole.</summary>
    public string? Head { get; } = head;

    /// <summary>The declarator's own part after the type, or the whole header.</summary>
    public string Own { get; } = own;

    /// <summary>Whether the whole text was made: a header was read.</summary>
    public bool Joined => _whole is not null;

    /// <summary>The whole header on one line.</summary>
    public string Text => _whole ??= Head is { } shared ? string.Concat(shared, " ", Own) : Own;

    /// <summary>A header whole, as a declaration's first declarator's is.</summary>
    /// <param name="text">The whole header.</param>
    public static HeaderText Whole(string text) => new(null, text);

    /// <summary>A later declarator's header: the declaration's type and its own part.</summary>
    /// <param name="head">The type the declaration writes, one text shared by every later declarator of it.</param>
    /// <param name="own">The declarator's own part.</param>
    public static HeaderText After(string head, string own) => new(head, own);

    /// <inheritdoc/>
    public bool Equals(HeaderText? other) => other is not null && string.Equals(Text, other.Text, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is HeaderText other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Text.GetHashCode(StringComparison.Ordinal);

    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>One declaration of a file's extract.</summary>
/// <param name="Id">
/// Its id: the implementation's <see cref="ICodeGraphExtractor.Language"/>, a colon and its qualified name, with its
/// parameters' types where it takes some - stable across syncs while the declaration keeps its name and parameters. A
/// name (<see cref="QualifiedName"/>) held as the one before it and its own part, so a declaration nested any depth
/// holds an id that grows with its own part and not with the square of its depth.
/// </param>
/// <param name="Kind">One of <see cref="CodeNodeKinds.Extracted"/>.</param>
/// <param name="Name">Its simple name, as a reference names it.</param>
/// <param name="Qualified">
/// Its name with every scope it is declared in, as a qualified reference names it - held, too, as the name before its
/// own part, the whole name made again where a text is asked for (<see cref="QualifiedName.Whole"/>).
/// </param>
/// <param name="Start">Its first line, from 1.</param>
/// <param name="End">Its last line.</param>
/// <param name="Signature">
/// Its header on one line, whole however long it is: what serves it gives a wide one in pieces. Held whole, or - for a
/// declaration's later declarator, whose header is its type and what is its own (<see cref="Signed"/>) - as a type every
/// declarator of it holds the once and its own part, joined when it is read.
/// </param>
public sealed record ExtractNode(QualifiedName Id, string Kind, string Name, QualifiedName Qualified, int Start, int End, string Signature)
{
    /// <summary>The header as it is held: whole, or a type shared with every other declarator of its declaration and the own part.</summary>
    private HeaderText? _signature = HeaderText.Whole(Signature);

    private string _name = Name;

    /// <summary>Its simple name.</summary>
    public string Name { get => _name; init => _name = value; }

    /// <summary>Takes the text <paramref name="texts"/> holds for its name and for its own part of its id and of its qualified name, one that spells the same: the node is what it was.</summary>
    internal void Share(SharedTexts texts)
    {
        _name = texts.Of(_name);
        Id.Share(texts);
        Qualified.Share(texts);
    }

    /// <summary>
    /// The header as it is held (<see cref="HeaderText"/>): whole where <see cref="HeaderText.Head"/> is <see langword="null"/>,
    /// else a type shared by every later declarator of its declaration and the declarator's own part, joined only when
    /// <see cref="Signature"/> is read - so a declaration of many names of a long type costs the type once.
    /// </summary>
    [JsonIgnore]
    internal HeaderText? Signed
    {
        get => _signature;
        init => _signature = value;
    }

    /// <summary>Its header on one line: the whole text, made where it is held in parts the first time it is read.</summary>
    public string Signature
    {
        get => (_signature ??= HeaderText.Whole(string.Empty)).Text;
        init => _signature = HeaderText.Whole(value);
    }

    /// <summary>
    /// The kind within its kind, which the implementation names freely - a <c>class</c>, a <c>method</c> - but for the
    /// kinds of data the linker reads (<see cref="CodeSubKinds"/>): a configuration key, an element, a style rule.
    /// </summary>
    public string? SubKind { get; init; }

    /// <summary>
    /// The scope it is declared in, by its qualified name; <see langword="null"/> where it is the repository's own. A
    /// name held as the one before its own part, so a scope nested any depth is held once by each of its names.
    /// </summary>
    public QualifiedName? Scope { get; init; }

    /// <summary>The id of the node of this extract it is declared inside; <see langword="null"/> where it is the file's.</summary>
    public QualifiedName? Parent { get; init; }

    /// <summary>The line its body begins on, after its signature, where it has one.</summary>
    public int? BodyStart { get; init; }

    /// <summary>What the code says of itself: the first sentence of its documentation on one line, whole however long it runs.</summary>
    public string? Summary { get; init; }

    /// <summary>Its modifiers, as the implementation names them.</summary>
    public IReadOnlyList<string> Modifiers { get; init; } = [];

    /// <summary>The fewest arguments a call of it takes - of a type, the constructor its own head declares; <see langword="null"/> where it takes any number, or is called by none.</summary>
    public int? MinArity { get; init; }

    /// <summary>The most arguments a call of it takes; <see langword="null"/> beside <see cref="MinArity"/> where there is no most.</summary>
    public int? MaxArity { get; init; }

    /// <summary>
    /// Where it stands in its file's text, from 0, in UTF-16 characters, by the place its language's toolchain says a declaration
    /// is at: C#'s where the syntax that declares it begins, as its resolver read the file; another's where its name does, as its
    /// reader read it. What a resolver finds the node of a declaration it binds a reference to by, in a file it does not read
    /// again (<see cref="CodeGraphPlaces"/>); <see langword="null"/> where neither says one, as no reader of a language with no resolver does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? At { get; init; }

    /// <summary>Whether it is a declaration with no body - a prototype - which linking binds to the one with a body.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Prototype { get; init; }

    /// <summary>Whether it is a test, which linking gives a <c>tests</c> edge to each member it calls.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Test { get; init; }

    /// <summary>
    /// Whether it is a test, or a group of them, marked so its runner runs no other - <c>it.only</c>, <c>describe.only</c>,
    /// <c>fit</c> - as far as the framework's mark reaches (<see cref="CodeTestFrameworks.ReachOfOnly"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Only { get; init; }

    /// <summary>
    /// Whether it is a test, or a group of them, whose own code says it may not run - skipped, to do, or run only under a condition
    /// (<see cref="Languages.Scanning.ScanCalls.MaySkip"/>): so where any test of a file does, another is chosen before it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Skips { get; init; }

    /// <summary>
    /// What a group of tests, or a class whose language runs its body, gives the variables of its file as the file is loaded,
    /// before any test of it runs, and the functions of the file it calls then, in the order it does - and of a function of a
    /// file with tests, what its own code does so -; <see langword="null"/> where it does neither. What a hook, a test or any other function given to a call does
    /// is none of it: that runs later, by the order the tests run in, which nothing here follows. What such a statement names leads
    /// to the variable by its way (<see cref="ExtractReference.Way"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractLoaded>? AtLoad { get; init; }

    /// <summary>Whether some of what its code names has a say in what a variable of its file is given as the file is loaded (<see cref="ExtractReference.Way"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OnWay { get; init; }

    /// <summary>
    /// Whether it is a test where a type is a test type that its own file cannot tell is one - a type built on bases, of which
    /// one may be a type tests are built on that another file declares (<see cref="TestBase"/>), and each member such a type
    /// holds that is named as its language names a test: a type so marked is a test type where a type tests are built on is
    /// among its bases, along the bases the linker found, however many levels up and through whatever types between, and a
    /// member so marked is a test where the type that holds it is - as a Python test file's class built on a <c>TestCase</c>
    /// subclass another module declares is, with its <c>test*</c> methods. The linker gives each such test its <c>tests</c>
    /// edges as it gives a marked one (<see cref="Test"/>). Only a type and a member a type holds say it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TestByType { get; init; }

    /// <summary>
    /// Whether it is a test where the macro it is written by makes one, which its own file cannot tell - a use of a macro
    /// another file defines, given arguments and a body where a declaration stands (<c>MY_TEST(Cart, adds) { ... }</c>), that
    /// calls the macro: a test, listed as it says (<see cref="Listed"/>), where the linker finds the macro it calls is one whose
    /// text writes a framework's test - a macro its own file marks a test (<see cref="Test"/>), or one whose text calls such a
    /// macro, any number of macros up - and else the code it is, its
    /// listing passed over (<see cref="CodeGraphLinker.TestsByMacro"/>). The linker gives each such test its <c>tests</c>
    /// edges as it gives a marked one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TestByMacro { get; init; }

    /// <summary>
    /// Whether it is a type tests are built on: a type every type built on it, any number of levels down, is a test type by -
    /// a Python <c>TestCase</c> subclass, which unittest runs by its type wherever it is declared - where that type says it
    /// may be one (<see cref="TestByType"/>). The types the linker walks from to the tests by their type. Only a type says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TestBase { get; init; }

    /// <summary>
    /// What a runner lists it by, where it is a test a runner runs, or is one wherever a type that holds it or is built on
    /// the one that does is a test type (<see cref="ExtractTest.ByType"/>): how a runner's own listing is matched to it.
    /// <see langword="null"/> for what only holds tests - a group of them, a type - and for everything that is none.
    /// </summary>
    public ExtractTest? Listed { get; init; }

    /// <summary>
    /// Whether a runner runs no test of the type itself, but only of the types built on it: an abstract class, a trait, a
    /// generic one no runner fills. Only a type says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RunsNone { get; init; }

    /// <summary>
    /// Whether what makes or runs what it is declared in runs it too, and not a call of its name alone: a constructor, a
    /// finalizer, what disposes of a value, and what a test framework runs around a type's, a group's or a file's tests -
    /// a set-up, a tear-down, a fixture it takes for every test. What changes it changes what it is declared in: its type
    /// - but of a constructor of a file its resolver binds, that type only as what may make one and names no constructor
    /// (<see cref="CodebaseAffectedPlaces.OfConstructed"/>), never a <c>new</c> bound to another of its constructors
    /// - and where it is the type's own and no value's (<see cref="CodeModifiers.Static"/>), every member of that - its
    /// group, or, where it is declared in neither, its file.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WithHolder { get; init; }

    /// <summary>
    /// Whether code runs it by no name it writes - an operator, what a loop over a range calls -, which is why it is run with what holds it
    /// (<see cref="WithHolder"/>): in a file a compiler binds each expression that runs it is linked to it, and nothing else is a run of it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unwritten { get; init; }

    /// <summary>
    /// Whether its name is the first argument, by place and as it is given, of the call of the function that makes it: of the test or the group a function
    /// of the project's own makes of a framework's, handing its caller's title on.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TitledByCaller { get; init; }

    /// <summary>
    /// The function of the repository that makes this test or group where it is called, by id, the call bound to it: that function runs a test framework's own
    /// with what it is given, so the call declares the test, and what else that function makes for its other callers is none of this one's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MadeBy { get; init; }

    /// <summary>
    /// Whether it is a field or a property a value of its type is made with a value of, by its own initializer: what makes a
    /// value of the type runs that, so a change of it, or of what it calls, is one for what makes the type too - but never one
    /// of the rest of the member, an attribute or an accessor of it (<see cref="GraphAffecting.Own"/>). Never a static one,
    /// whose value is what reads it alone. Only a file its implementation tells its parts apart of says it, C#'s; another
    /// language's is <see cref="WithHolder"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Initialized { get; init; }

    /// <summary>
    /// What the code of its initializer (<see cref="Initialized"/>) binds, as its compiler reads it where its file was read by
    /// one (<see cref="FileExtract.Bound"/>): each constructor, method, operator, conversion and member it runs or reads, once,
    /// in order, by its id as a reference's targets are (<see cref="ExtractReference.Targets"/>). What a <c>new()</c>, a
    /// <c>[]</c> or a conversion runs is said by the member's type, so the same tokens may run another
    /// (<see cref="CodebaseCodeChanges"/>). <see langword="null"/> where it binds none, or was not bound.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? InitializedBy { get; init; }

    /// <summary>
    /// Where its code stands in the file's text, each run of it by its first character and the one past its last, where its reader tells it of a file read to be compared
    /// (<see cref="CodeFileInput.Compared"/>), so that two declarations of one line are told apart (<see cref="CodeOwnCode.Told"/>): the type several variables share is a run of each. Null
    /// where it does not, and its lines alone say it.
    /// </summary>
    [JsonIgnore]
    internal IReadOnlyList<(long Start, long End)>? Written { get; init; }

    /// <summary>What it is counted in, where it is a constant of an enumeration whose place may say its value and its reader tells it of a file read to be compared; null of any other.</summary>
    [JsonIgnore]
    internal CodeCounted? Counted { get; init; }

    /// <summary>Whether it is a constant of an enumeration that says no value and is not the first of it, so it is counted from the one its file declares before it there: another value of that one is another of this.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CountsOn { get; init; }

    /// <summary>
    /// Whether it is run for a whole project, whatever names it: a module initializer, what a test framework runs once
    /// around every test of an assembly. What changes it changes the project. A member says it, or a type that is so run.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WithProject { get; init; }

    /// <summary>
    /// Whether it is an anonymous function - a lambda, an anonymous method, an arrow function, a closure literal - which no
    /// code can name, as its language's implementation says: it runs where what it is handed to, or what holds the value it
    /// is part of, runs it, and a value it is given back as is the function itself. A named local function is none. Only a
    /// delegate's node says it (<see cref="CodeSubKinds.Delegate"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Anonymous { get; init; }

    /// <summary>
    /// Whether it stands for what its file's top does outside its declarations - a module's, a script's, a program's: what
    /// loading the file runs, so what changes it changes every file that loads this one - but where what it is declared in
    /// runs it (<see cref="WithHolder"/>), as a Vue component runs its <c>&lt;script setup&gt;</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Top { get; init; }

    /// <summary>
    /// Whether it is text that takes the place of its name wherever a file that takes its own in writes it, before that
    /// code is read - a C or C++ macro - and a place no reference is read from may hold its name too: a conditional, a
    /// declaration's head. What changes it changes its whole file. Only a member says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Textual { get; init; }

    /// <summary>
    /// Whether a program begins at it - a C or C++ <c>main</c>; a C# <c>Main</c> the compiler takes for one, and a C# file's
    /// top statements - which a build may run as a test under a name no source says, and a test may run as a program it built.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Entry { get; init; }

    /// <summary>
    /// Whether it says it is one part of a declaration another file holds the rest of - a XAML view whose
    /// <c>x:Class</c> names a C# partial type - which the linker joins as
    /// <see cref="CodeEdgeKinds.PartOf"/> to every other part of the same qualified name that says so.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Part { get; init; }

    /// <summary>
    /// Whether members are reached from their own code by a receiver alone - <c>this</c> - and never by a name written alone,
    /// as a JavaScript class's are: said by a type of its own members, and by a member a file adds to a type from outside its
    /// body (<see cref="Extends"/>) of the members of the scope it is declared in. A name such members' code writes by itself
    /// is looked for past that scope, its bases passed over too, so a method's call of a function of the module that shares
    /// its name reaches the function, not the method. Only a type and a member that extends one say it, and the extract is
    /// refused where any other node does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MembersByReceiver { get; init; }

    /// <summary>
    /// The type a value of it is declared with - a field's, a property's, an event's - as a type qualifier names it, where
    /// the code says one: what a call on that value is looked for through; where the file writes its names whole
    /// (<see cref="FileExtract.WrittenWhole"/>), the type or scope of that whole qualified name alone.
    /// </summary>
    public string? ValueType { get; init; }

    /// <summary>What <see cref="Returns"/> says of a member that returns a value of the very type it is called on, as PHP's <c>static</c> does.</summary>
    public const string ReturnsItsOwn = "static";

    /// <summary>
    /// The type a call of it gives a value of, where it is declared to return one type - a function's, a method's - as a type
    /// qualifier names it, or <see cref="ReturnsItsOwn"/>: what a member of what the call gives is looked for in, from a file whose
    /// code is bound by its declarations (<see cref="FileExtract.ByDeclaration"/>). <see langword="null"/> where it says none, or its
    /// implementation tells none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Returns { get; init; }

    /// <summary>
    /// The arguments it takes by reference, each by its place from 0: a variable given to it there may hold anything after the call.
    /// <see langword="null"/> where it takes none so, or its reader does not say.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? ByReference { get; init; }

    /// <summary>The first of the arguments it takes by reference however many there are; <see langword="null"/> where it takes none so.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ByReferenceFrom { get; init; }

    /// <summary>
    /// The arguments, each by its place from 0, its body binds to another object or class, as closures: what <c>$this</c> is in one given there
    /// is what that says, not what is around it. <see langword="null"/> where it binds none, or its reader does not say.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? Rebinds { get; init; }

    /// <summary>
    /// The type it is declared to be called on though that type does not declare it - an extension method's receiver - as a
    /// type qualifier names it from its own file: a call on a value of that type, or of a type built on it, finds it where
    /// the call's file reaches it.
    /// </summary>
    public string? Extends { get; init; }

    /// <summary>
    /// Whether, a member that extends a type (<see cref="Extends"/>), it is the type's own wherever the type is - a member a
    /// prototype is given, which the assignment adds to the type itself when its file runs - and no member a file must reach to
    /// call, as an extension method is, whose namespace or library a call's file imports: a call on a value of the type, or of a
    /// type built on it, finds it wherever the call is written, whatever loaded the file that adds it - an import for its side
    /// effect alone, which binds no name, or none of the caller's. Only a member that extends a type says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Joined { get; init; }

    /// <summary>
    /// The scope whose declarations alone see it, by its qualified name, where it is kept to them: a declaration written in
    /// that scope, or in a scope inside it, sees it, and one anywhere else does not - a Dart library's private name, which
    /// the library's file and its parts see and no importer does. <see langword="null"/> where every declaration that
    /// reaches it sees it.
    /// </summary>
    public QualifiedName? SeenIn { get; init; }

    /// <summary>
    /// The names another file imports it by besides its own, where it is exported so - a JavaScript module's
    /// <c>default</c>, the name an <c>export { a as b }</c> gives it - and its own among them where what it is declared in keeps
    /// even that from its importers, as a member's body does what it declares (<see cref="ExtractScope"/>): an import of its
    /// file - or of a file that exports that file's names - finds it by one of them whatever scope keeps it, and nothing else
    /// finds it by one: no reference written in its own file, and none in the repository by name; <see langword="null"/> where
    /// it is exported by none.
    /// </summary>
    public IReadOnlyList<string>? Exports { get; init; }

    /// <summary>
    /// The ids of the nodes of its extract whose names its own are written onto, where it stands for one name written onto
    /// each of several - a style sheet's nested <c>&amp;-x</c> under a list of selectors: its <see cref="Name"/> is
    /// <c>&amp;</c> and the suffix it writes, and the names it stands for are each name of each of those nodes - their own,
    /// or in turn the ones they stand for - with that suffix appended, matched when linking and never written out, so a list
    /// nested in a list nested in a list is as many nodes as the sheet writes, not the product of every list. Where it is
    /// exported, each of its <see cref="Exports"/> is <c>&amp;</c> and a suffix too: the first appended to the first name
    /// each of those nodes is exported by, the second to the second, and the last of either standing for those past it.
    /// <see langword="null"/> where it is a name of its own.
    /// </summary>
    public IReadOnlyList<QualifiedName>? SuffixOf { get; init; }

    /// <summary>
    /// The names markup reaches a declaration by, each a name the repository finds it by as its own, from markup alone: an
    /// element selector a component or a directive declares itself by, as Angular's <c>@Component</c> and <c>@Directive</c>
    /// write them - <c>app-cart</c>, an element's name with a dash, so a tag markup writes (<c>&lt;app-cart&gt;</c>)
    /// instantiates the component whose selector it is - and a pipe's name after a bar, as a <c>@Pipe</c>'s <c>name</c> gives
    /// it - <c>|money</c>, so a template's <c>{{ total | money }}</c> instantiates the pipe. No code's name holds a dash or a bar,
    /// so nothing code writes reaches one (<see cref="IsSelector"/>). A selector naming a class, an attribute or a combinator, or
    /// an element with no dash, names none. <see langword="null"/> where it declares none.
    /// </summary>
    public IReadOnlyList<string>? Selectors { get; init; }

    /// <summary>
    /// The files that are a component's templates, each a path relative to its own file's directory as Angular's
    /// <c>templateUrl</c> names one: what a template's code reads by itself is a member of this declaration, as
    /// <c>this</c> reads one, wherever the template names no type of its own - the linker finds each such name on
    /// the declarations that name the template theirs (<see cref="CodeQualifierKinds.This"/>). <see langword="null"/>
    /// where it has none.
    /// </summary>
    public IReadOnlyList<string>? Templates { get; init; }

    /// <summary>
    /// The SHA-256 of its lines (<see cref="CodeGraphIds.Digest(CodeText, int, int)"/>): set by the core once the implementation has answered,
    /// never by it, and what says whether the bytes served are the ones extracted.
    /// </summary>
    public string? Digest { get; init; }

    /// <summary>Whether a call of <paramref name="arity"/> arguments may call it.</summary>
    /// <param name="arity">How many arguments the call gives; <see langword="null"/> where that is not known.</param>
    public bool TakesArity(int? arity)
        => arity is not { } given || MinArity is not { } least || (given >= least && (MaxArity is not { } most || given <= most));

    /// <summary>
    /// This node, as one reading of its file's text declares it, with what <paramref name="other"/> - the same declaration, as
    /// another reading of that text declares it (<see cref="FileExtract.Joined"/>) - says of it besides: what either says it is
    /// - a test, of a type tests are built on, run with its holder or its project, found, a program's entry, a part - it is; it
    /// has no body, runs no test of its own or has no value made of itself only where both say so; it takes the fewest
    /// arguments either takes and the most, any number where either does; every modifier, name and selector either gives, and
    /// the kinds a scanner may find it by where both name some; where its syntax begins, the first. Its lines, header, summary,
    /// kind, scope and what it is declared in are this reading's, and what one says alone of what a runner lists it by.
    /// </summary>
    /// <param name="other">The same declaration, as another reading of the text declares it.</param>
    internal ExtractNode JoinedWith(ExtractNode other)
    {
        ArgumentNullException.ThrowIfNull(other);

        var least = MinArity is { } mine && other.MinArity is { } theirs ? Math.Min(mine, theirs) : (int?)null;

        return this with
        {
            SubKind = SubKind ?? other.SubKind,
            Summary = Summary ?? other.Summary,
            Modifiers = [.. Modifiers.Union(other.Modifiers, StringComparer.Ordinal)],
            MinArity = least,
            MaxArity = least is not null && MaxArity is { } most && other.MaxArity is { } more ? Math.Max(most, more) : null,
            At = At is { } at && other.At is { } there ? Math.Min(at, there) : At ?? other.At,
            Prototype = Prototype && other.Prototype,
            Test = Test || other.Test,
            Only = Only || other.Only,
            Skips = Skips || other.Skips,
            OnWay = OnWay || other.OnWay,
            AtLoad = AtLoad is null ? other.AtLoad : other.AtLoad is null ? AtLoad : [.. AtLoad, .. other.AtLoad],
            TestByType = TestByType || other.TestByType,
            TestByMacro = TestByMacro || other.TestByMacro,
            TestBase = TestBase || other.TestBase,
            Listed = Listed ?? other.Listed,
            RunsNone = RunsNone && other.RunsNone,
            WithHolder = WithHolder || other.WithHolder,
            Unwritten = Unwritten && other.Unwritten,
            CountsOn = CountsOn || other.CountsOn,
            Initialized = Initialized || other.Initialized,
            InitializedBy = InitializedBy is null ? other.InitializedBy : other.InitializedBy is null ? InitializedBy : [.. InitializedBy.Union(other.InitializedBy, StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            WithProject = WithProject || other.WithProject,
            Anonymous = Anonymous || other.Anonymous,
            Top = Top || other.Top,
            Textual = Textual || other.Textual,
            Entry = Entry || other.Entry,
            Part = Part || other.Part,
            MembersByReceiver = MembersByReceiver || other.MembersByReceiver,
            ValueType = ValueType ?? other.ValueType,
            Returns = Returns ?? other.Returns,
            ByReference = ByReference is null ? other.ByReference : other.ByReference is null ? ByReference : [.. ByReference.Union(other.ByReference).Order()],
            ByReferenceFrom = ByReferenceFrom ?? other.ByReferenceFrom,
            Rebinds = Rebinds is null ? other.Rebinds : other.Rebinds is null ? Rebinds : [.. Rebinds.Union(other.Rebinds).Order()],
            Extends = Extends ?? other.Extends,
            Joined = Joined || other.Joined,
            SeenIn = SeenIn ?? other.SeenIn,
            Exports = FileExtract.UnionOf(Exports, other.Exports),
            SuffixOf = SuffixOf ?? other.SuffixOf,
            Selectors = FileExtract.UnionOf(Selectors, other.Selectors),
            Templates = FileExtract.UnionOf(Templates, other.Templates),
        };
    }

    /// <summary>
    /// Whether an extract of <paramref name="reader"/>'s may hold it by another implementation's name: a declaration of the language its own is compiled to (<see cref="ICodeGraphExtractor.CompiledTo"/>), or a project of
    /// a kind that builds its language (<see cref="ICodeGraphExtractor.BuiltBy"/>), which a file of code that is a project of its own declares.
    /// </summary>
    private bool IsOfAnother(ICodeGraphExtractor? reader)
        => (reader?.CompiledTo is { } compiled && Id.StartsWith(compiled + ":"))
            || (Kind == CodeNodeKinds.Project && reader?.BuiltBy?.Any(kind => Id.StartsWith(kind + ":")) == true);

    /// <summary>What is wrong with this node of an extract of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(string language, int lineCount)
        => Id.WhitespaceOnly() ? "it has no id"
            : !Id.StartsWith(language + ":") && !IsOfAnother(CodeGraphExtractors.OfThisBuild.Find(language)) ? $"its id does not begin '{language}:', its implementation's name"
            : !CodeNodeKinds.Extracted.Contains(Kind, StringComparer.Ordinal) ? $"its kind is '{Kind}', which is none of {string.Join(", ", CodeNodeKinds.Extracted)}"
            : string.IsNullOrWhiteSpace(Name) || Qualified.WhitespaceOnly() ? "it has no name"
            : Name.AsSpan().IndexOfAny('\r', '\n') >= 0 || Qualified.Whole().AsSpan().IndexOfAny('\r', '\n') >= 0 ? "its name is not one line"
            : !FileExtract.Within(Start, lineCount) || End < Start || End > lineCount ? string.Create(CultureInfo.InvariantCulture, $"its lines {Start}-{End} are not lines of the file's {lineCount}")
            : BodyStart is { } body && (body < Start || body > End) ? string.Create(CultureInfo.InvariantCulture, $"its body begins on line {body}, outside its lines {Start}-{End}")
            : At is < 0 ? string.Create(CultureInfo.InvariantCulture, $"it begins at {At} of its file's text, before the text begins")
            : Signature is null || Signature.AsSpan().IndexOfAny('\r', '\n') >= 0 ? "its signature is not one line"
            : Summary is { } summary && summary.AsSpan().IndexOfAny('\r', '\n') >= 0 ? "its summary is not one line"
            : MinArity is < 0 || (MaxArity is { } most && (MinArity is not { } least || most < least)) ? "its arity is no range of argument counts"
            : ValueType is { } valueType && string.IsNullOrWhiteSpace(valueType) ? "its value's type is empty"
            : Returns is { } returns && (string.IsNullOrWhiteSpace(returns) || MinArity is null) ? "the type it returns is empty, or it is called by none"
            : (ByReference is { } places && (places.Count == 0 || places.Any(place => place < 0) || MinArity is null)) || (ByReferenceFrom is { } rest && (rest < 0 || MinArity is null)) ? "an argument it takes by reference is before its first, or it is called by none"
            : Rebinds is { } rebinds && (rebinds.Count == 0 || rebinds.Any(place => place < 0) || MinArity is null) ? "an argument it binds is before its first, or it is called by none"
            : Extends is { } extends && string.IsNullOrWhiteSpace(extends) ? "the type it extends is empty"
            : Joined && Extends is null ? "it is the own member of the type it extends, and it extends none"
            : SeenIn is { } seenIn && seenIn.WhitespaceOnly() ? "the scope it is seen in is empty"
            : Exports is { } exports && (exports.Count == 0 || exports.Any(string.IsNullOrWhiteSpace)) ? "a name it is exported by is empty, or it lists none"
            : SuffixOf is { } suffixOf && (suffixOf.Count == 0 || suffixOf.Any(id => string.IsNullOrWhiteSpace(id.Whole()))) ? "a node its names are written onto is empty, or it names none"
            : SuffixOf is not null && Name is not ['&', _, ..] ? "it stands for names written onto others', and its name is no & and the suffix it writes"
            : SuffixOf is not null && Exports is { } suffixes && suffixes.Any(exported => exported is not ['&', ..]) ? "it stands for names written onto others', and a name it is exported by is no & and a suffix"
            : Only && !Test ? "its runner runs no test but it, and it is no test nor a group of them"
            : AtLoad is { } loaded && (loaded.Count == 0 || loaded.Any(one => string.IsNullOrWhiteSpace(one.Name) || one.Of is { Length: 0 })) ? "what it does as its file is loaded names nothing, or is none"
            : TestByType && Kind is not (CodeNodeKinds.Type or CodeNodeKinds.Member) ? $"it is a test by its type, and a node of kind '{Kind}' is neither a type nor a member a type holds"
            : TestByType && Kind == CodeNodeKinds.Member && Parent is null ? "it is a member that is a test by its type, and no type holds it"
            : TestBase && Kind != CodeNodeKinds.Type ? $"it is a type tests are built on, and a node of kind '{Kind}' is no type"
            : MembersByReceiver && Kind != CodeNodeKinds.Type && (Kind != CodeNodeKinds.Member || Extends is null) ? $"its members are reached by a receiver alone, and a node of kind '{Kind}' is no type, nor a member that extends one"
            : Selectors is { } selectors && (selectors.Count == 0 || !selectors.All(IsSelector)) ? "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"
            : Templates is { } templates && (templates.Count == 0 || templates.Any(string.IsNullOrWhiteSpace)) ? "a template it names is empty, or it names none"
            : TestByMacro && (Kind != CodeNodeKinds.Member || Listed is null) ? "it is a test by the macro it is written by, and it is no member a runner lists"
            : Listed is { } test && (Kind != CodeNodeKinds.Member || (test.ByType ? Parent is null : !Test && !TestByType && !TestByMacro)) ? "it says what a runner lists it by, and it is no member that is a test, nor one a test type or its macro makes one"
            : Listed?.Problem() is { } listed ? listed
            : RunsNone && Kind != CodeNodeKinds.Type ? $"a runner runs no test of it but of the types built on it, and a node of kind '{Kind}' is no type"
            : WithProject && Kind is not (CodeNodeKinds.Type or CodeNodeKinds.Member) ? $"its project runs it, and a node of kind '{Kind}' is neither a type nor a member"
            : Anonymous && SubKind != CodeSubKinds.Delegate ? $"it is an anonymous function, and a node of sub-kind '{SubKind}' is no delegate"
            : WithHolder && Kind != CodeNodeKinds.Member ? $"what makes or runs what it is declared in runs it, and a node of kind '{Kind}' is no member"
            : Unwritten && !WithHolder ? "no name code writes runs it, and it is not said to be run with what holds it"
            : Initialized && Kind != CodeNodeKinds.Member ? $"what makes a value of its type gives it one, and a node of kind '{Kind}' is no member"
            : InitializedBy is { } binds && (!Initialized || binds.Count == 0 || binds.Any(string.IsNullOrWhiteSpace)) ? "it says what its initializer binds, and it has none, or names nothing"
            : (Top || Textual || Entry) && Kind != CodeNodeKinds.Member ? $"it stands for what its file's top does, it is text that takes its name's place, or a program begins at it, and a node of kind '{Kind}' is no member"
            : Digest is { } digest && !OrchestrationRules.IsDigest(digest) ? "its digest is no SHA-256"
            : null;

    /// <summary>
    /// Whether <paramref name="selector"/> is one a declaration may be reached by from markup (<see cref="Selectors"/>): an element's
    /// name - an ASCII letter, then letters, digits and dashes - holding a dash; or a bar, then a name of ASCII letters, digits,
    /// <c>_</c> and <c>$</c> that does not begin with a digit.
    /// </summary>
    internal static bool IsSelector(string selector)
        => selector is ['|', var first, .. var rest] ? (char.IsAsciiLetter(first) || first is '_' or '$') && rest.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '$')
            : selector.Length > 0 && char.IsAsciiLetter(selector[0]) && selector.Contains('-', StringComparison.Ordinal) && selector.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');
}

/// <summary>One named container a file's declarations are put in.</summary>
/// <param name="Name">
/// Its qualified name, held as the name before its own part (<see cref="QualifiedName"/>), so a scope nested any depth
/// is held once by each of its names and never whole by each.
/// </param>
/// <param name="Open">
/// Whether other files contribute to it - a namespace, a library and its parts - so that its name is one scope for every
/// file that declares it; a closed scope is its file's alone, and what is declared in it - and the type or scope it is
/// the scope of - is seen from no other file.
/// </param>
/// <remarks>
/// A closed scope a file declares under the qualified name of one of its members - no type's and no namespace's - is that
/// member's body: what the member declares inside it is put in it, and a reference the member makes is looked for from it
/// first, then from its parent, save one made around the member (<see cref="ExtractReference.Around"/>) - as a Python
/// function's body is, whose parent is the function or the module around it and never a class, which encloses no
/// function's body. What is declared in a body is seen from it and the scopes inside it alone, whatever
/// <see cref="ExtractNode.SeenIn"/> says: no other code of its file finds it, by its name or through a qualifier, and an
/// importer by a name it is exported by alone (<see cref="ExtractNode.Exports"/>).
/// </remarks>
public sealed record ExtractScope(QualifiedName Name, bool Open)
{
    /// <summary>The scope it is declared in, by its qualified name, which the linker looks in next; <see langword="null"/> where none is.</summary>
    public QualifiedName? Parent { get; init; }
}

/// <summary>One call of a function a file's language itself gives (<see cref="FileExtract.BuiltInCalls"/>).</summary>
/// <param name="Name">The function's name, as the language's documentation writes it whole: <c>builtins.hasattr</c>.</param>
/// <param name="Line">The line it is written on.</param>
public sealed record ExtractBuiltInCall(string Name, int Line)
{
    /// <summary>The node whose code calls it; <see langword="null"/> where that is the file's top.</summary>
    public QualifiedName? Node { get; init; }
}

/// <summary>What a file imports: how the linker finds what it makes visible.</summary>
/// <param name="Form">How <paramref name="Target"/> is read: one of <see cref="CodeImportForms"/>.</param>
/// <param name="Target">A scope's qualified name, a path relative to the file, an address, an address relative to the file's own, a name of the file's package's own, or a path's ending.</param>
/// <param name="Line">The line it is written on.</param>
public sealed record ExtractImport(string Form, string Target, int Line)
{
    /// <summary>The <see cref="Prefix"/> of what is run before a file's own top, as its language runs it whoever imports the file: one no code writes, so no name is reached by it.</summary>
    internal const string BeforeTop = "(before)";

    /// <summary>
    /// The directory, from the file's own, that <see cref="Target"/> is looked for in first, and then in each above it up
    /// to the tree's root: the import is of the nearest one's, as MSBuild's <c>GetPathOfFileAbove</c> finds one.
    /// <see langword="null"/> where it names one place. Only an import by a relative path says it.
    /// </summary>
    public string? From { get; init; }

    /// <summary>
    /// The folder, relative to the file's own, that <see cref="Target"/> stands under: a Compose service's Dockerfile, under
    /// the context its build names - which the extract holds once as a folder (<see cref="FileExtract.Paths"/>), whatever
    /// services name a file under it. Only an import by a relative path says it, and it names one file.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Under { get; init; }

    /// <summary>
    /// The test runner's configuration, relative to the file's own directory, that this one - a configuration too - merges
    /// in, from whose roots (<see cref="FileExtract.LoadRoots"/>) <see cref="Target"/> is named: Vitest names what its own
    /// configuration loads from the root of a Vite configuration it merges in - one written alone from this file's directory,
    /// the run's, and one joined to that configuration's own directory from that one's. None where it gives none, or does
    /// not tell them, or is no file of the tree, so an import standing in for this one is taken - from this file's directory.
    /// Only an import by a relative path says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RootFrom { get; init; }

    /// <summary>
    /// The lookup (<see cref="CodeDirectoryLookups"/>) the import is found by, where it is not code's. Of an import of one place, by a
    /// path from the file, by one of the machine or by an address: the lookup by which the file <see cref="Target"/> names says what
    /// its own directory is loaded as (<see cref="FileExtract.DirectoryFiles"/>), where that is what is imported and not the file
    /// named - Node takes the directory <c>./x</c> as what <c>./x/package.json</c> gives by its <c>main</c> - the first file of the
    /// tree it gives that lookup, and none where it gives none, or is no file of the tree itself, so an import standing in for this
    /// one is taken. Of a name of its package's own (<see cref="CodeImportForms.Own"/>): the tool's lookup that takes what the
    /// package's <c>imports</c> give the name, as a configuration's <c>extends</c> names one - <see cref="CodeDirectoryLookups.Main"/>
    /// or <see cref="CodeDirectoryLookups.Configuration"/>; such a name code imports says none. No other import says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Through { get; init; }

    /// <summary>
    /// Whether it is TypeScript's code that writes it, where what another file says of <see cref="Target"/> decides which file it
    /// is: a mapping is asked before a page's import map, which TypeScript knows nothing of, where a browser loads a name by
    /// that map first; and a path another file gives it is tried as TypeScript tries one, its source and its declarations before the
    /// file they are compiled to, where Node loads the file itself (the endings the reading of JavaScript tries). Only an import whose file others say - by what maps its name, by an address, by a name of its package's
    /// own, or by what a directory says it is loaded as - says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TypeScript { get; init; }

    /// <summary>
    /// Whether it is of types alone, as its statement says (<c>import type</c>, <c>export type</c>), so no run loads the file for it: a change of
    /// what loading that file does leads to the importing one by no such import. One that marks each name it lists
    /// (<c>import { type A }</c>) does not say it, for a setting keeps the import.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TypeOnly { get; init; }

    /// <summary>
    /// Whether <see cref="Target"/> is looked for in the file's own directory and in each above it up to the tree's root,
    /// and every one that holds it is imported, as tools that read each level's settings find them: one import, whose text
    /// is one name however deep the file stands. Only an import by a path relative to the file says it, of no nearest one
    /// (<see cref="From"/>) and no place of a layout.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EveryLevel { get; init; }

    /// <summary>
    /// The name the import is reached by, where it has one (<c>as p</c>, an alias): its names are then seen only through it,
    /// and an import of a scope by it is that scope wherever its prefix is written as a type's or a scope's name.
    /// </summary>
    public string? Prefix { get; init; }

    /// <summary>The only names it makes visible, where it names some (<c>show</c>).</summary>
    public IReadOnlyList<string>? Show { get; init; }

    /// <summary>Names it does not make visible (<c>hide</c>).</summary>
    public IReadOnlyList<string>? Hide { get; init; }

    /// <summary>Whether it is made by every file of the implementation's language in the repository, as a C# <c>global using</c> is.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Global { get; init; }

    /// <summary>
    /// The implementation whose files make it, where it is not the one of the file that says it: a C# <c>global using</c> a
    /// project file's <c>Using</c> item makes for the project's code. Only an import every file of that language makes
    /// (<see cref="Global"/>) says one; <see langword="null"/> where the file's own language's files make it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Of { get; init; }

    /// <summary>
    /// Whether it stands in for the import before it, of a file: it is taken only where that one - and each that one
    /// stands in for in turn - names no file of the tree, so a run of imports is one import, the first of them that names a
    /// file - as <c>#include "x.h"</c> looks beside its file, then anywhere in the tree.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fallback { get; init; }

    /// <summary>
    /// Whether it stands within braces that are no declaration's of the extract - an enumeration's with no name -, where the file it names holds text of theirs, whatever its lines are read as.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unheld { get; init; }

    /// <summary>
    /// Whether it is an export: what the file it names makes visible - its filters applied - is made visible to every file
    /// that imports this one, and not to this file itself, as Dart's <c>export</c> and JavaScript's <c>export ... from</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Export { get; init; }

    /// <summary>
    /// Whether the names it binds in the file that makes it are that file's importers's too, and not only its own: a module's
    /// own imported names are names of the module, so an importer of the module reaches them through it - <c>from pkg import
    /// a</c> reaches what a package's <c>__init__.py</c> binds by <c>from .x import a</c>, by the name it binds it under, and what it
    /// binds by <c>from .x import *</c> where <c>x</c> publishes it. One by a prefix that shows nothing is reached by its prefix as the
    /// file it names, whose own open scopes are what the name stands for: <c>from . import views</c> in a package's
    /// <c>__init__.py</c> makes the module <c>views</c> a name of the package.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reexports { get; init; }

    /// <summary>
    /// Whether it makes visible the names the file it names publishes alone (<see cref="FileExtract.Published"/>), and none of
    /// its others: an import that takes every name the module gives, as a Python <c>from m import *</c> does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Published { get; init; }

    /// <summary>
    /// Whether it names one place a bare name of the file's language is looked for - in the file's own directory or in one above
    /// it, each further place standing in for the one before it - and is passed over where that directory is a unit of the layout
    /// around the file (<see cref="FileExtract.FolderUnit"/>): the first directory above the units the file is in is tried first.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Layout { get; init; }

    /// <summary>
    /// Whether its prefix stands for the one name it shows, rather than for the file it names: what the code reaches through the
    /// prefix is a member of what the file makes visible by that name - a Python <c>from m import a</c> where <c>a</c> is no module
    /// of <c>m</c>'s but a class <c>m</c> binds, so <c>a.f()</c> reaches the class's <c>f</c>. Its <see cref="Show"/> is that one name.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Binds { get; init; }

    /// <summary>
    /// Whether it is one of two places its run's name may stand at that its file cannot tell apart: where it names a file of the
    /// tree, the next place of its run that names one is taken beside it, and what each makes visible is a candidate - a Python
    /// file in a directory that is no package, whose bare import is its own directory's module when the file is run as a script
    /// and the one above when it is imported as a module of a namespace package.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Either { get; init; }

    /// <summary>
    /// The kind of qualifier whose references alone it serves (<see cref="CodeQualifierKinds"/>), and no other reference of the
    /// files it is made for: a <c>conftest.py</c>'s fixtures, which pytest gives every test under its directory by a parameter's
    /// name (<see cref="CodeQualifierKinds.Fixture"/>) and no other name of a test file reaches. Only an import of the
    /// <see cref="CodeImportForms.Directory"/> form that is not every file's (<see cref="Global"/>) serves one, and the extract is
    /// refused where any other does. <see langword="null"/> where it serves every reference.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Serves { get; init; }

    /// <summary>
    /// Whether the file it names shares its imports with this one: what that file imports - each import's filters and
    /// prefix with it - this file imports too, after its own, as a Dart part does its library's. What the file it names
    /// shares in turn is not followed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Shares { get; init; }

    /// <summary>Whether the import makes <paramref name="name"/> visible, by its filters.</summary>
    /// <param name="name">A simple name.</param>
    public bool Lets(string name)
        => (Show is null || Show.Contains(name, StringComparer.Ordinal)) && (Hide is null || !Hide.Contains(name, StringComparer.Ordinal));

    /// <summary>What is wrong with this import; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => !CodeImportForms.All.Contains(Form, StringComparer.Ordinal) ? $"its form is '{Form}', which is none of {string.Join(", ", CodeImportForms.All)}"
            : string.IsNullOrWhiteSpace(Target) ? "it names nothing"
            : Form == CodeImportForms.Own && !PackageExports.IsOwnName(Target) ? "it is of a name of its package's own, which begins with # and holds more after it"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : From is { } from && string.IsNullOrWhiteSpace(from) ? "the directory it is looked for from is empty"
            : From is not null && (Form != CodeImportForms.Relative || Layout) ? "it is looked for in the directories above one, which only a path relative to the file, and no place of a layout, is"
            : EveryLevel && (Form != CodeImportForms.Relative || Layout || From is not null || Fallback) ? "it is looked for at every level above the file, which only a path relative to the file is, of no nearest one, no place of a layout, and standing in for no other"
            : Under is not null && Form != CodeImportForms.Relative ? "it stands under a folder, which only an import by a relative path does"
            : Under is { Length: 0 } ? "the folder it stands under is empty"
            : Under is { } under && under != CodeGraphIds.Clean(under) ? "the folder it stands under is not cleaned"
            : RootFrom is not null && (Form != CodeImportForms.Relative || Under is not null || From is not null || EveryLevel || Layout) ? "it is named from the root of a configuration merged in, which only an import by a relative path of one place is"
            : RootFrom is { } rootFrom && (string.IsNullOrWhiteSpace(rootFrom) || rootFrom != CodeGraphIds.Clean(rootFrom)) ? "the configuration it is named from the root of is empty or not cleaned"
            : Through is not null && (Form is not (CodeImportForms.Relative or CodeImportForms.Machine or CodeImportForms.Address or CodeImportForms.Own) || Under is not null || From is not null || RootFrom is not null || EveryLevel || Layout)
                ? "it is of what the file it names says its directory is loaded as, which only an import of one place, by a path, an address or a name of its package's own, is"
            : Through is { } through && !CodeDirectoryLookups.All.Contains(through, StringComparer.Ordinal) ? $"it is of what the file it names says its directory is loaded as by '{through}', which is none of {string.Join(", ", CodeDirectoryLookups.All)}"
            : Form == CodeImportForms.Own && Through is not null && (Through == CodeDirectoryLookups.Code || TypeScript)
                ? "it is a name of its package's own a tool's lookup takes, which is no lookup of code: an import of code says none, and a tool's is read as no language reads one"
            : TypeScript && Form is not (CodeImportForms.Mapped or CodeImportForms.Address or CodeImportForms.Own) && Through is null ? "it is read as TypeScript reads what another file says of its target, which only a name mapped, an address, a name of its package's own and what a directory is loaded as are"
            : Prefix is { } prefix && string.IsNullOrWhiteSpace(prefix) ? "its prefix is empty"
            : Fallback && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and stands in for another import: only an import of a file does"
            : Export && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and is an export: only an import of a file is exported"
            : Export && Prefix is not null ? "it is an export with a prefix: an export makes names visible by themselves"
            : Published && (Prefix is not null || Show is not null || Hide is not null || Export || Binds) ? "it takes the names a file publishes, and so names no prefix, filters none and stands for nothing else"
            : Published && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and takes the names a file publishes: only an import of a file does"
            : Layout && Form != CodeImportForms.Relative ? "it names a place of a layout, which only a path relative to the file does"
            : Layout && Export ? "it names a place a name is looked for, which is no export: an export names a file"
            : Binds && (Prefix is null || Show is not [_] || Hide is not null) ? "its prefix stands for the one name it shows, and so it has a prefix and shows one name, hiding none"
            : Binds && (Export || Form is CodeImportForms.Scope or CodeImportForms.Directory) ? "its prefix stands for a name a file shows, which only an import of a file that is no export does"
            : Either && (Export || Form is CodeImportForms.Scope or CodeImportForms.Directory) ? "it is one of two places a name may stand at, which only an import of a file that is no export is"
            : Serves is { } serves && !CodeQualifierKinds.All.Contains(serves, StringComparer.Ordinal) ? $"it serves the references of the qualifier '{serves}', which is none of {string.Join(", ", CodeQualifierKinds.All)}"
            : Serves is not null && (Form != CodeImportForms.Directory || Global) ? "it serves one qualifier's references, which only an import of a directory's every file, made for that directory's files alone, does"
            : Of is not null && (!Global || string.IsNullOrWhiteSpace(Of)) ? "it is made by the files of another language, which only an import every file of a language makes, naming that language, is"
            : Shares && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and shares its imports: only a file's are shared"
            : Shares && (Export || Prefix is not null || Show is not null || Hide is not null) ? "it shares its imports, and is an export or has a prefix or a filter: what is shared is the file's imports as they are"
            : null;
}

/// <summary>How an import names what it imports.</summary>
public static class CodeImportForms
{
    /// <summary>A scope, by its qualified name: a namespace, a type's members.</summary>
    public const string Scope = "scope";

    /// <summary>A file, by a path relative to the importing file's directory.</summary>
    public const string Relative = "relative";

    /// <summary>A file, by an address an address root gives a meaning (<see cref="ExtractAddressRoot"/>): a directory its prefix stands for, or the one file a whole address is.</summary>
    public const string Address = "address";

    /// <summary>
    /// A file, by an address read from the importing file's own, which its address roots say whole (<see cref="ExtractAddressRoot.Whole"/>):
    /// a document's <c>$id</c>, as JSON Schema reads a <c>$ref</c> from it. Kept as written, its fragment left out, and read by the
    /// linker from that address - so the address is held once and each reference costs its own characters alone.
    /// </summary>
    public const string RelativeAddress = "relativeAddress";

    /// <summary>A file, by the ending of its path: every file of the tree whose path ends so.</summary>
    public const string Ending = "ending";

    /// <summary>
    /// A scope, by its qualified name, that every file of the implementation's language under the declaring file's
    /// directory - the whole subtree - imports, as pytest gives each test the fixtures of the <c>conftest.py</c> above it.
    /// </summary>
    public const string Directory = "directory";

    /// <summary>
    /// A file, by its path under a root of the layout the importing file's language looks a bare name up by: the directory each
    /// outermost unit of the layout stands in - a unit whose own directory is no unit (<see cref="FileExtract.FolderUnit"/>), as
    /// <c>src/</c> holds a Python package's top - and each directory a project file declares one (<see cref="FileExtract.LayoutRoots"/>).
    /// Every root that holds it: one a <c>unique</c> place, several each a candidate.
    /// </summary>
    public const string Rooted = "rooted";

    /// <summary>
    /// A file, by an absolute path of the machine the tree stands on, as a tool that takes such a path finds the file: the
    /// tree's file at that path, where the tree's root begins it (<see cref="CodeGraphTreeRoot.PathOf"/>), and none where it
    /// does not. Kept as written, its separators forward ones; what stands where a tree stands is the machine's, so an extract
    /// holds the path and the link, which is always told where the tree stands, reads it.
    /// </summary>
    public const string Machine = "machine";

    /// <summary>
    /// A file, by a name as what stands over the importing file maps one: the file the import map of a page in whose directory
    /// it is gives the name (<see cref="ExtractAddressRoot.Local"/>), as a browser loads it, or, as TypeScript maps one, what
    /// the path mappings (<see cref="FileExtract.PathMappings"/>) of the
    /// projects in whose directories the importing file is make of it (<see cref="Codebase.PathMappings"/>), the nearest
    /// project's first - the map first, and for TypeScript's code (<see cref="ExtractImport.TypeScript"/>) the mappings. Kept as
    /// written, for a mapping may take any name that is no path from the importing file - a package's, a URL, an absolute path.
    /// </summary>
    public const string Mapped = "mapped";

    /// <summary>
    /// A file, by a name the importing file's own package gives its files alone, which begins with a <c>#</c>, as Node and
    /// TypeScript read one: what the nearest package manifest over the file gives it (<see cref="FileExtract.OwnNames"/>), and
    /// nothing where that one gives it none, whatever one above it gives - taken as code takes it, or, where the import says a
    /// tool's lookup (<see cref="ExtractImport.Through"/>), as that tool's lookup takes it.
    /// </summary>
    public const string Own = "own";

    /// <summary>
    /// The form of an import of the file a tool names by the path <paramref name="path"/>, which it joins to a directory:
    /// <see cref="Machine"/> for an absolute path of the machine (<see cref="CodeGraphTreeRoot.IsAbsolute"/>), which every such
    /// tool takes as it stands, whatever the directory; <see cref="Relative"/> for any other.
    /// </summary>
    /// <param name="path">The path, as the tool is given it.</param>
    public static string OfPath(string path) => CodeGraphTreeRoot.IsAbsolute(path) ? Machine : Relative;

    /// <summary>Every form.</summary>
    public static IReadOnlyList<string> All { get; } = [Scope, Relative, Address, RelativeAddress, Ending, Directory, Rooted, Machine, Mapped, Own];
}

/// <summary>
/// What asks for the file a directory is loaded as by a path that names it (<see cref="FileExtract.DirectoryFiles"/>,
/// <see cref="ExtractImport.Through"/>): each reads the manifest there by fields of its own.
/// </summary>
public static class CodeDirectoryLookups
{
    /// <summary>An import code makes, as a compiler, a bundler or the runtime takes a package's entry.</summary>
    public const string Code = "code";

    /// <summary>
    /// A module a tool loads as Node's <c>require.resolve</c> finds it: the manifest's <c>main</c> alone; and, of a name of a
    /// package's own (<see cref="CodeImportForms.Own"/>), what its <c>imports</c> give the name as Node takes it, a file of the
    /// package as written and a package's name as <c>require.resolve</c> finds one (<see cref="NodeLookup.IOwnNameLookups.OwnGiven"/>).
    /// </summary>
    public const string Main = "main";

    /// <summary>
    /// A configuration a TypeScript project extends: the manifest's <c>tsconfig</c> - <c>tsconfig</c> itself where it has none - as
    /// its <c>typesVersions</c> map it, then as it is named; and, of a name of a package's own (<see cref="CodeImportForms.Own"/>),
    /// what its <c>imports</c> give the name as TypeScript's lookup of a configuration takes it
    /// (<see cref="NodeLookup.IOwnNameLookups.OwnGiven"/>).
    /// </summary>
    public const string Configuration = "configuration";

    /// <summary>Every lookup.</summary>
    public static IReadOnlyList<string> All { get; } = [Code, Main, Configuration];
}

/// <summary>The files the directory a manifest stands in is loaded as by one lookup (<see cref="FileExtract.DirectoryFiles"/>).</summary>
/// <param name="Lookup">The lookup: one of <see cref="CodeDirectoryLookups"/>.</param>
/// <param name="Files">
/// The files, relative to the manifest's own directory, cleaned (<see cref="CodeGraphIds.Clean"/>), each once, in the order they
/// are tried: the first the tree holds is it - to code (<see cref="CodeDirectoryLookups.Code"/>) each as the manifest names it, tried
/// as the importing file's language tries a path (the endings the reading of JavaScript tries).
/// </param>
public sealed record ExtractDirectoryFiles(string Lookup, IReadOnlyList<string> Files)
{
    /// <summary>Whether <paramref name="other"/> is of the same lookup with the same files in the same order.</summary>
    public bool Equals(ExtractDirectoryFiles? other) => other is not null && Lookup == other.Lookup && ListContents.Equal(Files, other.Files);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Lookup, ListContents.Hash(Files));

    /// <summary>Whether it is of a lookup there is, and names a file or more, each cleaned and once.</summary>
    internal bool Sound()
        => CodeDirectoryLookups.All.Contains(Lookup, StringComparer.Ordinal) && Files is { Count: > 0 } files
            && files.All(file => !string.IsNullOrWhiteSpace(file) && file == CodeGraphIds.Clean(file)) && files.Distinct(StringComparer.Ordinal).Count() == files.Count;
}

/// <summary>
/// What an address prefix means, as a project file declares it: <c>package:foo/</c> is the directory <c>lib/</c> beside
/// it, and every address it begins is a path under that directory - or, where it is <see cref="Whole"/>, one address alone
/// is one file, as an npm package's name is its entry - or, where it has <see cref="Exports"/> or <see cref="Mappings"/>, a
/// file those give the name the address goes on with. An address is the first root's that matches it and names a file of
/// the tree, with those that may be it beside that one (<see cref="Either"/>): first the <see cref="Local"/> roots of the files in whose directories the importing file is, the nearest
/// file's first; then every other; in each, the longest prefix first, roots of one prefix in the order their files declare
/// them, the files in their paths' order.
/// </summary>
/// <param name="Prefix">The prefix of an address, or the whole address of one file.</param>
/// <param name="Directory">The directory it stands for - the file, for a whole address - relative to the declaring file's own, with forward separators.</param>
public sealed record ExtractAddressRoot(string Prefix, string Directory)
{
    /// <summary>Whether <see cref="Prefix"/> is a whole address, which <see cref="Directory"/> - a file - is the one file of.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Whole { get; init; }

    /// <summary>
    /// Whether it gives its meaning to the addresses only the files in its file's directory, or below it, import - a page's
    /// import map, which the scripts of its folder and below resolve a name by, as it is written, before any other way, a
    /// project's path mappings among them - but for TypeScript's code, which asks those first (<see cref="CodeImportForms.Mapped"/>) -
    /// rather than to every file's, as a package's name is everyone's. Its file's own imports ask that file's first; to another,
    /// what each file of the nearest directory that has one names is a candidate.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Local { get; init; }

    /// <summary>
    /// Whether the file it stands for is tried as the importing file's language tries a path of code
    /// (the endings the reading of JavaScript tries), as a package's entry is: TypeScript's source and declarations of it before it for
    /// TypeScript's code, and it before them for any other's. Only a whole address's file is.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AsCode { get; init; }

    /// <summary>
    /// Whether what it names is one of the files its address may be, by conditions no file says which of a run takes - those of a
    /// package's <c>exports</c>, and its entry's fields where the tree holds none of the files those give: where it names a file
    /// of the tree, so does each such root of its file with its prefix and <see cref="Group"/>, and each target the key of its
    /// <see cref="Exports"/> picks gives, and each is a candidate. Where false, the first that names one is it. Only a root
    /// every file's imports meet, whole or with exports, is - and a root with exports is exactly where they are code's, of no
    /// <see cref="Endings"/>, as code's lookup takes each file they give and every other lookup the first.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Either { get; init; }

    /// <summary>
    /// The group, among the roots of its file with its prefix that are <see cref="Either"/>, it is one of: the roots of one group
    /// that name files of the tree are candidates together, and a later group's stand only where no root of an earlier one names
    /// a file of the tree - a package's entry fields (1) after what its <c>exports</c> give (0), so the fields are candidates
    /// exactly where the tree holds none of those files, whatever the <c>exports</c> write. 0 for every other root; past 0 only
    /// on a whole address's root of several. The roots of one prefix that are of several are declared in their groups' order,
    /// from 0, as the link tries them (<see cref="FileExtract.Problem(string, int)"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Group { get; init; }

    /// <summary>
    /// What the <c>exports</c> of the package in <see cref="Directory"/> give the names under it: <see cref="Prefix"/> is the
    /// lookup's own (a package's exports, TypeScript's lookup of a configuration it extends),
    /// the package's name and a <c>/</c>, and an address it begins is one of the files the key its name picks makes of it, and no other
    /// (<see cref="PackageExports"/>) - a key whose files the tree does not hold names none, whatever another key gives.
    /// <see langword="null"/> where it is no such root: an address it begins is then what its <see cref="Mappings"/> give, where it
    /// has them, or else a path under the directory.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractExport>? Exports { get; init; }

    /// <summary>
    /// The files the lookup the root is of takes each path its <see cref="Exports"/> give for, by how that ends
    /// (<see cref="ExtractEnding.Files"/>); <see langword="null"/> where it is code's, which takes each as the importing file's
    /// language tries a path (the endings the reading of JavaScript tries).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractEnding>? Endings { get; init; }

    /// <summary>
    /// Whether the lookup the root is of reads the <c>$</c> sequences of what a <c>*</c> of its <see cref="Exports"/> stands for
    /// where it puts that in a target, as JavaScript's <c>replace</c> does (<see cref="StarredText.Put"/>): TypeScript's own, where
    /// Node and what follows it put it there as it is - so exactly where its exports are a lookup of its own's, of
    /// <see cref="Endings"/>, never code's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Sequences { get; init; }

    /// <summary>
    /// What the package in <see cref="Directory"/> maps the names under it to, as its <c>typesVersions</c> do for TypeScript's
    /// lookup of a package with no <c>exports</c>: <see cref="Prefix"/> is the lookup's own, the package's name and a <c>/</c>, and an
    /// address it begins is one of the files the pattern its name picks makes of it (<see cref="Codebase.PathMappings"/>), a file
    /// of the directory, and none where no pattern takes the name. <see langword="null"/> where it maps none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtractPathMappings? Mappings { get; init; }

    /// <summary>
    /// Whether a name its <see cref="Mappings"/> would map is left to the directory it names under <see cref="Directory"/> where
    /// that one holds a <c>package.json</c> of its own, and gets nothing by this root, as TypeScript looks for that one first.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NestedFirst { get; init; }

    /// <summary>
    /// The name its <see cref="Mappings"/> are asked for, each place from the directory an address it begins names under
    /// <see cref="Directory"/>, in place of what follows its prefix: as TypeScript asks a package's <c>typesVersions</c> for the
    /// index of a directory under it, which it takes with the package's own <c>package.json</c>
    /// (the lookup of a configuration's index, <c>tsconfig-index:</c>). <see langword="null"/> where they are asked for that.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Index { get; init; }

    /// <summary>
    /// The name its <see cref="Mappings"/> are asked for again from each place they give what follows its prefix, as that place
    /// is tried as a directory - before its own index, each place of that asking from it - as TypeScript tries each place a
    /// package's <c>typesVersions</c> map a name under it to with the package's own <c>package.json</c>, which it asks them for
    /// that directory's index by (<c>loadModuleFromSpecificNodeModulesDirectory</c>'s loader,
    /// <c>loadNodeModuleFromDirectoryWorker</c>); <see langword="null"/> where a place is tried by their endings alone.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MappedIndex { get; init; }

    /// <summary>
    /// The lookup (one of <see cref="CodeDirectoryLookups"/>) whose files the directory of its file is loaded as
    /// (<see cref="FileExtract.DirectoryFiles"/>) stand, where a place its <see cref="Mappings"/> give - or the directory an address
    /// names, where it asks them for its <see cref="Index"/> - is <see cref="Directory"/> itself, in place of what they give
    /// <see cref="MappedIndex"/> or <see cref="Index"/> from it: as TypeScript tries the package's own directory with its
    /// <c>package.json</c>'s <c>tsconfig</c> field, and no other directory by it (<c>loadNodeModuleFromDirectoryWorker</c>, which
    /// reads the field only where what it tries is the package's directory). <see langword="null"/> where no directory is tried so.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DirectoryLookup { get; init; }

    /// <summary>Whether <paramref name="other"/> means the same: every member alike, each list it holds by its contents (<see cref="ListContents"/>).</summary>
    public bool Equals(ExtractAddressRoot? other)
        => other is not null && Prefix == other.Prefix && Directory == other.Directory && Whole == other.Whole && Local == other.Local && AsCode == other.AsCode && Either == other.Either && Group == other.Group && Sequences == other.Sequences && NestedFirst == other.NestedFirst
            && Index == other.Index && MappedIndex == other.MappedIndex && DirectoryLookup == other.DirectoryLookup && ListContents.Equal(Exports, other.Exports) && ListContents.Equal(Endings, other.Endings) && Equals(Mappings, other.Mappings);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Prefix, Directory, Whole, Local, HashCode.Combine(AsCode, Either, Group, Sequences, NestedFirst, Index, MappedIndex, DirectoryLookup), ListContents.Hash(Exports), ListContents.Hash(Endings), Mappings);

    /// <summary>What is wrong with what it gives by <see cref="Exports"/> or by <see cref="Mappings"/>, and with what it asks them for; <see langword="null"/> where nothing is, or it has neither.</summary>
    internal string? Problem()
        => Mappings is { } mappings && (Exports is not null || Whole || !Prefix.EndsWith('/')) ? "it has path mappings, which only a root of the names under a package with no exports has, whose prefix ends with /"
            : Mappings?.Problem() is { } unmapped ? $"its path mappings: {unmapped}"
            : AsCode && !Whole ? "its file is tried as code tries a path, which only a whole address's is"
            : Either && (Local || (!Whole && Exports is null)) ? "it is one of the files its address may be, which only a root of every file's imports, whole or with exports, is"
            : Group != 0 && !(Either && Whole) ? "it stands in a group of the files its address may be past the first, which only a whole address's root of them does"
            : NestedFirst && Mappings is null ? "it leaves a name to a package.json of the directory it names, and has no path mappings"
            : Index is not null && (Mappings is null || NamesNoFile(Index)) ? "it asks its path mappings for a file of the directory an address names, and has none, or names no file there"
            : MappedIndex is not null && (Mappings is null || Index is not null || NamesNoFile(MappedIndex)) ? "it asks its path mappings again for a file of each directory they give, and has none, asks them for a directory's file in place of an address's, or names no file there"
            : DirectoryLookup is { } lookup && (!CodeDirectoryLookups.All.Contains(lookup, StringComparer.Ordinal) || (Index is null && MappedIndex is null) || Directory != ".")
                ? "it tries its own directory by a lookup of what that directory is loaded as, which only a root of its file's own directory that asks its path mappings for a directory's file does, by a lookup there is"
            : Exports is not { } exports ? Endings is not null ? "it has endings of the files its exports give, and no exports" : Sequences ? "it says how its exports read a name, and has no exports" : null
            : Whole || !Prefix.EndsWith('/') ? "it has exports, which only a root of the names under a package has, whose prefix ends with /"
            : exports.Any(export => export is not { Key: ['.', ..], Targets: { } targets } || targets.Any(string.IsNullOrEmpty)) ? "a key of its exports does not begin with ., or a target of one is empty"
            : exports.Select(export => export.Key).Distinct(StringComparer.Ordinal).Count() < exports.Count ? "it has a key of its exports twice"
            : Endings is { } endings && !ExtractEnding.Sound(endings) ? "the endings of the files its exports give hold one of no ending, or one that is null"
            : Either != (Endings is null) ? "whether it is one of the files its address may be is not whether its exports are code's, which have no endings: code's lookup takes each file they give, and every other lookup the first"
            : Sequences == (Endings is null) ? "whether it says how its exports read a name as a lookup of its own does is not whether they are a lookup of its own's, which has endings: code's, of none, reads no $ sequence, and TypeScript's own reads them"
            : null;

    /// <summary>Whether <paramref name="name"/>, a name its mappings are asked for from a directory, names no file there: empty, <c>.</c>, <c>..</c>, or one with a <c>/</c>.</summary>
    private static bool NamesNoFile(string name) => name.Length == 0 || name.Contains('/', StringComparison.Ordinal) || name is "." or "..";
}

/// <summary>
/// What a TypeScript project's <c>compilerOptions.paths</c> say, as its file writes them: which names each pattern takes, and
/// the places it gives them, which the link reads as TypeScript does (<see cref="Codebase.PathMappings"/>).
/// </summary>
/// <param name="From">The directory each place is from, as the project's <c>baseUrl</c> writes it - from its file's own, or the machine's path - and <c>.</c> where it writes none.</param>
/// <param name="Patterns">The patterns, in the order the file writes them, each once.</param>
/// <param name="Endings">
/// The files the lookup takes each place for, by how it ends (<see cref="ExtractEnding.Files"/>); <see langword="null"/> where it is
/// code's, which takes each as the importing file's language tries a path (the endings the reading of JavaScript tries).
/// </param>
public sealed record ExtractPathMappings(
    string From,
    IReadOnlyList<ExtractPathMapping> Patterns,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ExtractEnding>? Endings = null)
{
    /// <summary>Whether <paramref name="other"/> means the same: every member alike, each list it holds by its contents (<see cref="ListContents"/>).</summary>
    public bool Equals(ExtractPathMappings? other)
        => other is not null && From == other.From && ListContents.Equal(Patterns, other.Patterns) && ListContents.Equal(Endings, other.Endings);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(From, ListContents.Hash(Patterns), ListContents.Hash(Endings));

    /// <summary>Every text they hold, each of which a store writes.</summary>
    internal IEnumerable<string> Texts()
        => [From, .. Patterns.SelectMany(mapping => (string[])[mapping.Pattern, .. mapping.Places]), .. (Endings ?? []).SelectMany(ending => ending.Ends.Concat(ending.Becomes))];

    /// <summary>What is wrong with them; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => string.IsNullOrWhiteSpace(From) ? "they are from a directory that is empty"
            : Patterns is not { Count: > 0 } ? "they have no pattern: where there is none, they are absent"
            : Patterns.Any(mapping => mapping is not { Pattern: not null, Places: { } places } || places.Any(place => place is null)) ? "a pattern of them, its places or one of those is null"
            : Patterns.Select(mapping => mapping.Pattern).Distinct(StringComparer.Ordinal).Count() < Patterns.Count ? "they have a pattern twice"
            : Endings is { } endings && !ExtractEnding.Sound(endings) ? "the endings of the files they give hold one of no ending, or one that is null"
            : null;
}

/// <summary>A pattern of a TypeScript project's <c>paths</c>, as the project writes it, with the places it gives a name that picks it.</summary>
/// <param name="Pattern">The pattern: <c>@app/*</c>, <c>@config</c>, the catch-all <c>*</c>.</param>
/// <param name="Places">Its places, in the order they are tried, each as it is written; none where it gives a name no file.</param>
public sealed record ExtractPathMapping(string Pattern, IReadOnlyList<string> Places)
{
    /// <summary>Whether <paramref name="other"/> is the same pattern with the same places in the same order.</summary>
    public bool Equals(ExtractPathMapping? other) => other is not null && Pattern == other.Pattern && ListContents.Equal(Places, other.Places);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Pattern, ListContents.Hash(Places));
}

/// <summary>A key of a package's <c>exports</c>, or of its <c>imports</c>, as the package writes it, with what it gives a name that picks it (<see cref="PackageExports"/>).</summary>
/// <param name="Key">The key: <c>./strict</c>, <c>./presets/*.json</c>, a directory's <c>./presets/</c>; of <c>imports</c>, <c>#db</c>.</param>
/// <param name="Targets">Its targets, in the order they are written, from the package's directory - one of <c>imports</c> that begins with no <c>./</c> another package's name - each <c>*</c> of one as written; none where it gives a name no file.</param>
public sealed record ExtractExport(string Key, IReadOnlyList<string> Targets)
{
    /// <summary>Whether <paramref name="other"/> is the same key with the same targets in the same order.</summary>
    public bool Equals(ExtractExport? other) => other is not null && Key == other.Key && ListContents.Equal(Targets, other.Targets);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Key, ListContents.Hash(Targets));
}

/// <summary>The files a lookup takes a path that ends one of some ways for (<see cref="Files"/>): as Node and TypeScript take <c>x.js</c> for its source <c>x.ts</c> too, and <c>x</c> for <c>x.js</c> and <c>x/index.js</c>.</summary>
/// <param name="Ends">The endings; an empty one is every path's.</param>
/// <param name="Becomes">What each of the files has in the ending's place, in the order they are tried; none where the path is taken as it is.</param>
public sealed record ExtractEnding(IReadOnlyList<string> Ends, IReadOnlyList<string> Becomes)
{
    /// <summary>Whether <paramref name="other"/> is of the same endings with the same in their place, each in the same order.</summary>
    public bool Equals(ExtractEnding? other) => other is not null && ListContents.Equal(Ends, other.Ends) && ListContents.Equal(Becomes, other.Becomes);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(ListContents.Hash(Ends), ListContents.Hash(Becomes));

    /// <summary>Whether each of <paramref name="endings"/> is of an ending or more, and none of their texts is null.</summary>
    internal static bool Sound(IReadOnlyList<ExtractEnding> endings)
        => endings.All(ending => ending is { Ends: { Count: > 0 } ends, Becomes: { } becomes } && !ends.Concat(becomes).Any(text => text is null));

    /// <summary>
    /// The files a lookup of <paramref name="endings"/> takes <paramref name="path"/> for, in the order it tries them: what the
    /// first of them the path ends with makes of it; none where it ends with none.
    /// </summary>
    /// <param name="endings">The endings, in the order they are asked.</param>
    /// <param name="path">The path, as it was named.</param>
    internal static IEnumerable<string> Files(IReadOnlyList<ExtractEnding> endings, string path)
    {
        foreach (var ending in endings)
        {
            if (ending.Ends.FirstOrDefault(end => path.EndsWith(end, StringComparison.Ordinal)) is { } taken)
            {
                return ending.Becomes.Count == 0 ? [path] : ending.Becomes.Select(becomes => $"{path.AsSpan(0, path.Length - taken.Length)}{becomes}");
            }
        }

        return [];
    }
}

/// <summary>One reference a file makes, by name, for the linker to resolve into an edge.</summary>
/// <param name="From">The id of the node of the extract it is made in.</param>
/// <param name="Kind">The edge it becomes: one of <see cref="CodeEdgeKinds.Referenced"/>.</param>
/// <param name="Name">The simple name it names.</param>
/// <param name="Line">The line it is written on.</param>
public sealed record ExtractReference(QualifiedName From, string Kind, string Name, int Line)
{
    private string _kind = Kind;
    private string _name = Name;
    private ExtractQualifier? _qualifier;
    private IReadOnlyList<string>? _targets;
    private IReadOnlyList<string>? _perhaps;
    private IReadOnlyList<string>? _constructor;

    /// <summary>The edge it becomes: one of <see cref="CodeEdgeKinds.Referenced"/>.</summary>
    public string Kind { get => _kind; init => _kind = value; }

    /// <summary>The simple name it names.</summary>
    public string Name { get => _name; init => _name = value; }

    /// <summary>
    /// The name of a constructor's call of its base's where no word of its file names the base, which another part of the type
    /// may: the word the call is written with, no name of a declaration. The linker reads it as a constructor of each type the
    /// type it is made in is built on.
    /// </summary>
    internal const string BaseConstructor = "base";

    /// <summary>How many arguments a call gives; <see langword="null"/> where it is no call, or that is not known.</summary>
    public int? Arity { get; init; }

    /// <summary>
    /// Where the name it names begins in its file's text, from 0, in UTF-16 characters, as its reader read it, where its
    /// language's resolver asks its toolchain by the place a name is written at (<see cref="CodeGraphPlaces"/>): what tells two
    /// of one name on one line apart; <see langword="null"/> where its reader says none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? At { get; init; }

    /// <summary>Where the name is looked for, and nowhere else, where the code says: a receiver's type or value, a type's name, <c>this</c>, an import's prefix, a scope.</summary>
    public ExtractQualifier? Qualifier { get => _qualifier; init => _qualifier = value; }

    /// <summary>
    /// Whether it asks whether a declaration is there rather than naming one the code depends on: where none is, that is no doubt -
    /// never counted an external callee of the node it is made from, so it makes no node unsure - as a method's name asked of its
    /// type's bases is in a language where no word says it overrides, and a decorator an import of a package binds is, which is that
    /// package's where the repository declares none; where one is, an edge is made as of any reference. A use that asks is of a
    /// name its file's syntax cannot tell for a value's or a type's - a C# name with a capital a member is reached through, which
    /// a base, another part or a <c>using static</c> may declare: it reaches a value alone.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Probe { get; init; }

    /// <summary>Whether it gives what it names, a variable, a value whatever it had, itself or by a member of it, and so reads none of what it was.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Gives { get; init; }

    /// <summary>
    /// The way by which what it names has a say in what a variable of its file is given as the file is loaded, by its place among the
    /// file's (<see cref="FileExtract.Ways"/>): a change of what it names reaches each variable the way comes to, and so what reads
    /// that. <see langword="null"/> where it has none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Way { get; init; }

    /// <summary>
    /// Whether it is made around the node it is made from rather than in that node's body - a function's decorator, a
    /// parameter's annotation or default, a fixture a parameter names - where the body is a scope of its own: a closed scope
    /// the file declares under the node's qualified name (<see cref="ExtractScope"/>), which every other reference the node
    /// makes is looked for from first, and that scope's parent after it, as a Python function's body is looked up, which the
    /// class around it does not enclose. One made around the node is looked for from where the node itself is declared, as
    /// Python evaluates a function's header where the function is defined. Of a node whose body is no scope of its own, it
    /// changes nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Around { get; init; }

    /// <summary>
    /// Whether it is to a mark that tells one of the generators its language's build runs - one its own table names -
    /// to write a part of the node it is made from, as its language's reader tells it: a node it marks, or one it marks a
    /// member of, is one such a generator writes a part of, unseen.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Generator { get; init; }

    /// <summary>
    /// What its resolver bound it to, where its file was read by one (<see cref="FileExtract.Bound"/>): each
    /// declaration of the repository's by its node's id - every part of a partial one - and each declaration of no file of
    /// the repository's by its outside id (<see cref="CodeGraphOutside.Of"/>). The linker links it to these alone and finds
    /// nothing by its name; empty where it names nothing the graph holds or counts - a local, a parameter, a namespace - and
    /// where its compiler binds it to nothing.
    /// <see langword="null"/> where it was not bound - never of a file a resolver read, every reference of which it binds,
    /// to none where it names nothing (<see cref="FileExtract.Problem"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Targets { get => _targets; init => _targets = value; }

    /// <summary>
    /// Those of <see cref="Targets"/> it only may be of, as nothing its compiler binds says which it is: a text that may name a
    /// member, one a framework finds by a rule no code read here says. Each is linked as a doubt
    /// (<see cref="CodeConfidences.Doubted"/>), shown by an answer and never followed to choose a test;
    /// <see langword="null"/> where it is of each target.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Perhaps { get => _perhaps; init => _perhaps = value; }

    /// <summary>Those of <see cref="Targets"/> it is of: each but what it only may be of (<see cref="Perhaps"/>), and none where no resolver bound it.</summary>
    public IEnumerable<string> SureTargets() => Perhaps is null ? Targets ?? [] : (Targets ?? []).Except(Perhaps, StringComparer.Ordinal);

    /// <summary>
    /// The constructor it runs, where it makes a value or is a constructor's call of another - a <c>new</c>, a constructor's
    /// initializer, a primary constructor's call of its base's - as its resolver bound it, where its file was read by one
    /// (<see cref="FileExtract.Bound"/>): the declaration whose parameters its arguments are bound to, and takes the defaults it
    /// gives from, by its node's id - every part of a partial one; of a primary constructor, or one the language makes, its
    /// type's, whose parameters are the type's own; of a <c>with</c>, the first copy constructor code writes that it runs, as one
    /// its compiler makes runs its base's and stands in no code; its outside id where no file of the repository declares it; none where its
    /// resolver binds none. <see cref="Targets"/> names the type a <c>new</c> makes, which says no one of its
    /// constructors. <see langword="null"/> where it runs no constructor, or was not bound.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Constructor { get => _constructor; init => _constructor = value; }

    /// <summary>
    /// Whether it names a type only as the type a declaration is of, which makes no value of it, as its compiler binds it where
    /// its file was read by one (<see cref="FileExtract.Bound"/>): a name the compiler binds to a type, written where a
    /// parameter's, a return's, a field's, a property's, an event's or a variable's type stands - a local's, a loop's, a
    /// catch's, an <c>out</c> one's, a query's range variable's - or the type a value is cast to or tested against - a cast, an
    /// <c>as</c>, an <c>is</c>, a pattern - itself or as what a nullable, an array, a pointer or a tuple is of; what a static member is
    /// named on; a constraint; and a type argument or a <c>typeof</c> given to what does not say it makes one. Never a
    /// <c>default</c>, an array a <c>new</c> makes, a base or an attribute, whose code may make one; never of a file no compiler binds. A change of a constructor of the
    /// type leads to no code by it (<see cref="CodebaseAffectedPlaces.OfConstructed"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MakesNone { get; init; }

    /// <summary>
    /// Whether it is a constructor's run its compiler says and no word of the code writes, as its file was read by one
    /// (<see cref="FileExtract.Bound"/>). With its <see cref="Constructor"/>, a constructor's call of its base's where it names
    /// none, given no argument: each parameter its default, a <c>params</c> one no item. With none, the constructor a <c>new</c>
    /// or a <c>with</c> of its node runs, named besides the type the making's own reference names: that reference says what the
    /// constructor is given, this one nothing. Any other call of a constructor that says none - a container's registration of
    /// its type - may give it anything. Of a file no compiler binds, the first alone, as its syntax tells it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Implied { get; init; }

    /// <summary>Takes the text, the list and the qualifier <paramref name="texts"/> holds for each of its own, one that says the same: the reference is what it was.</summary>
    internal void Share(SharedTexts texts)
    {
        _kind = texts.Of(_kind);
        _name = texts.Of(_name);
        _qualifier = _qualifier is { } qualifier ? texts.Of(qualifier) : null;

        // One list in two places stays one, whose record holds it once.
        var (targets, perhaps, constructor) = (_targets, _perhaps, _constructor);
        _targets = targets is null ? null : texts.Of(targets);
        _perhaps = perhaps is null ? null : ReferenceEquals(perhaps, targets) ? _targets : texts.Of(perhaps);
        _constructor = constructor is null ? null : ReferenceEquals(constructor, targets) ? _targets : texts.Of(constructor);
    }

    /// <summary>
    /// Whether it names a rule that styles an element - a class, an id - as a file's markup does, which no compiler of the file
    /// reads: of a file a resolver read it is bound to nothing and by nothing, and linked by the rule's name as any markup's is.
    /// </summary>
    [JsonIgnore]
    public bool Styles => Qualifier?.Kind == CodeQualifierKinds.Selector;

    /// <summary>
    /// Whether it is linked by the name it writes, whatever compiler read its file: a rule's (<see cref="Styles"/>), and a project's, which a file of code that is a project of its own names for its build tool
    /// (<see cref="CodeEdgeKinds.ProjectReference"/>), never for its compiler.
    /// </summary>
    [JsonIgnore]
    public bool IsByName => Styles || Kind == CodeEdgeKinds.ProjectReference;

    /// <summary>What is wrong with this reference; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => !CodeEdgeKinds.Referenced.Contains(Kind, StringComparer.Ordinal) ? $"its kind is '{Kind}', which is none of {string.Join(", ", CodeEdgeKinds.Referenced)}"
            : string.IsNullOrWhiteSpace(Name) ? "it names nothing"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : Arity is < 0 ? "its arity is below zero"
            : At is < 0 ? string.Create(CultureInfo.InvariantCulture, $"its name begins at {At} of its file's text, before the text begins")
            : Qualifier is { } qualifier && !CodeQualifierKinds.All.Contains(qualifier.Kind, StringComparer.Ordinal) ? $"its qualifier's kind is '{qualifier.Kind}', which is none of {string.Join(", ", CodeQualifierKinds.All)}"
            : Qualifier is { Kind: CodeQualifierKinds.Named or CodeQualifierKinds.Type or CodeQualifierKinds.Prefix or CodeQualifierKinds.Own } named && (named.Name is not { } namedName || namedName.WhitespaceOnly())
                && named is not { Kind: CodeQualifierKinds.Named or CodeQualifierKinds.Type, Name: null, Link: not null } ? "its qualifier names nothing"
            : Qualifier is { OfThis: true, Kind: not CodeQualifierKinds.Type } or { OfThis: true, OfValue: true } ? "its qualifier is reached as a base, and names no type"
            : Qualifier is { Or: not null, Kind: not CodeQualifierKinds.Type } ? "its qualifier is another thing beside, and names no type it is proved to be"
            : Qualifier is { OfValue: true, Kind: not CodeQualifierKinds.Type } ? "its qualifier is of a value, and names no type"
            : Qualifier is { Kind: CodeQualifierKinds.Value or CodeQualifierKinds.This or CodeQualifierKinds.Scope or CodeQualifierKinds.Key, Name: { } value } && value.WhitespaceOnly() ? "its qualifier's name is empty"
            : Targets is { } targets && targets.Any(string.IsNullOrWhiteSpace) ? "a declaration it is bound to is named by nothing"
            : (Targets ?? []).Select(CodeGraphGeneratedMember.Problem).FirstOrDefault(wrong => wrong is not null) is { } misnamed ? $"it is bound to {misnamed}"
            : Constructor is { } constructor && constructor.Any(string.IsNullOrWhiteSpace) ? "a constructor it runs is named by nothing"
            : Constructor is not null && Targets is null ? "it runs a constructor its compiler binds, and is bound to nothing"
            : Perhaps is { } perhaps && (perhaps.Count == 0 || Targets is not { } of || perhaps.Except(of, StringComparer.Ordinal).Any()) ? "it only may be of what its compiler bound it to none of, or it says so of nothing"
            : MakesNone && Kind is not (CodeEdgeKinds.References or CodeEdgeKinds.Uses) ? "it names only the type a declaration is of, and names no type"
            : MakesNone && Targets is not { Count: > 0 } ? "it names only the type a declaration is of, and its compiler bound it to none"
            : Implied && Kind != CodeEdgeKinds.Calls ? "it runs a constructor no word writes, and calls nothing"
            : Implied && Targets is { Count: 0 } ? "it runs a constructor no word writes, and its compiler bound it to none"
            : null;
}

/// <summary>
/// What a file shows the other files a compiler binds with it (<see cref="FileExtract.Surface"/>): each declaration of it by a
/// digest of all of it but the code inside bodies - with what each name of it means to its compiler, and what of that code a
/// binding of another file reads -, and the
/// builds that compile it. Two readings of a file whose surfaces are alike are bound against alike by every other file, so a
/// change inside a body binds that file alone.
/// </summary>
/// <param name="Builds">Each build that compiles the file, by its project's path from the root and its framework (<see cref="Build"/>), in ordinal order.</param>
/// <param name="Rows">Each declaration, in the file's order; of a file several builds compile, those of each together.</param>
public sealed record ExtractSurface(IReadOnlyList<string> Builds, IReadOnlyList<ExtractSurfaceRow> Rows)
{
    /// <summary>
    /// Each other place a declaration of the file begins at than the one its node holds (<see cref="ExtractNode.At"/>), which
    /// is the first: a declaration written once for each of two builds, a partial type's second part in the one file. Null where none does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractPlace>? Also { get; init; }

    /// <summary>How <see cref="Builds"/> names a build.</summary>
    /// <param name="project">Its project's path from the root.</param>
    /// <param name="framework">Its target framework.</param>
    internal static string Build(string project, string framework) => $"{project}|{framework}";

    /// <summary>The project's path a name of <see cref="Builds"/> holds.</summary>
    /// <param name="build">One of <see cref="Builds"/>.</param>
    internal static string ProjectOf(string build) => build[..build.LastIndexOf('|')];

    /// <summary>
    /// Two builds' readings of one file as one, in the order they are given: a declaration both show alike as it is; one they
    /// show otherwise, or one of them alone shows, by a digest of what each does - so what any build is shown moves it.
    /// </summary>
    internal static ExtractSurface? Joined(FileExtract one, FileExtract other)
    {
        if (one.Surface is not { } mine || other.Surface is not { } theirs)
        {
            return one.Surface ?? other.Surface;
        }

        var rows = Joined(mine.Rows, theirs.Rows);
        var places = (mine.Also ?? []).Concat(theirs.Also ?? []).ToHashSet();

        // A node both hold keeps the first of the two places it begins at (ExtractNode.JoinedWith).
        var begins = one.Nodes.Where(node => node.At is not null).ToDictionary(node => node.Id, node => node.At!.Value);

        foreach (var node in Work.Each(other.Nodes))
        {
            if (node.At is { } at && begins.TryGetValue(node.Id, out var before) && at != before)
            {
                places.Add(new ExtractPlace(node.Id.Whole(), Math.Max(at, before)));
            }
        }

        return new ExtractSurface([.. mine.Builds.Union(theirs.Builds, StringComparer.Ordinal).Order(StringComparer.Ordinal)], rows)
        {
            Also = places.Count == 0 ? null : [.. places.OrderBy(place => place.Id, StringComparer.Ordinal).ThenBy(place => place.At)],
        };
    }

    /// <summary>The rows of two builds' readings of one file as one (<see cref="Joined(FileExtract, FileExtract)"/>).</summary>
    internal static IReadOnlyList<ExtractSurfaceRow> Joined(IReadOnlyList<ExtractSurfaceRow> mine, IReadOnlyList<ExtractSurfaceRow> theirs)
    {
        if (mine.SequenceEqual(theirs))
        {
            return mine;
        }

        var others = theirs.GroupBy(row => row.Key).ToDictionary(group => group.Key, group => new Queue<ExtractSurfaceRow>(group));
        var rows = new List<ExtractSurfaceRow>();

        foreach (var row in mine)
        {
            Work.Step();
            var with = others.TryGetValue(row.Key, out var held) && held.TryDequeue(out var next) ? next : null;
            rows.Add(with is not null && with.Digest == row.Digest && with.But == row.But ? row
                : row with { Digest = Both(row.Digest, with?.Digest), But = row.But is { } but && with?.But is { } its ? Both(but, its) : null });
        }

        foreach (var row in theirs)
        {
            Work.Step();

            if (others[row.Key].TryDequeue(out var alone))
            {
                rows.Add(alone with { Digest = Both(null, alone.Digest), But = null });
            }
        }

        return rows;

        static string Both(string? one, string? other) => FileContentHash.HalfOf(FileContentHash.OfText($"{one}\n{other}"));
    }

    /// <summary>What is wrong with it; null where nothing is.</summary>
    internal string? Problem()
        => Builds is null || Rows is null || Builds.Any(build => build is null || build.LastIndexOf('|') < 1) ? "it names a build by no project, or holds no list of rows"
            : Rows.Any(row => row is null || row.In is null || row.Name is null || string.IsNullOrEmpty(row.Digest) || !ExtractSurfaceKinds.All.Contains(row.Kind, StringComparer.Ordinal)) ? "it holds a declaration of no kind, name or digest"
            : (Also ?? []).Any(place => place is null || string.IsNullOrEmpty(place.Id)) ? "it holds a place of no declaration"
            : null;
}

/// <summary>One declaration as its file shows it to others (<see cref="ExtractSurface.Rows"/>).</summary>
/// <param name="Kind">What it is (<see cref="ExtractSurfaceKinds"/>).</param>
/// <param name="In">The namespace and the types it is declared in, dotted; empty for none.</param>
/// <param name="Name">Its name; empty for what the file says of its whole project.</param>
/// <param name="Digest">The digest of what it shows.</param>
/// <param name="At">Where it begins in the file, which no reading of whether it moved asks.</param>
public sealed record ExtractSurfaceRow(string Kind, string In, string Name, string Digest, int At)
{
    /// <summary>What makes two rows one declaration's: overloads share it, told apart by their order.</summary>
    internal (string Kind, string In, string Name) Key => (Kind, In, Name);

    /// <summary>
    /// The digest of what a property or a field shows but its type: where it alone stands and the type is another, the member is
    /// found wherever it was. Null of any other declaration, and of one whose type writes the member's own name.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? But { get; init; }

    /// <summary>The declaration's whole name.</summary>
    [JsonIgnore]
    internal string Whole => In.Length == 0 ? Name : $"{In}.{Name}";
}

/// <summary>A place a declaration begins at (<see cref="ExtractSurface.Also"/>).</summary>
/// <param name="Id">The declaration's id.</param>
/// <param name="At">Where it begins.</param>
public sealed record ExtractPlace(string Id, int At);

/// <summary>What a row of a file's surface is of (<see cref="ExtractSurfaceRow.Kind"/>).</summary>
public static class ExtractSurfaceKinds
{
    /// <summary>What the file says of its whole project: its global usings, its assembly's attributes, whether it holds statements at its top.</summary>
    public const string Project = "project";

    /// <summary>A namespace.</summary>
    public const string Space = "space";

    /// <summary>A type: its kind, its modifiers and its type parameters; a delegate whole.</summary>
    public const string Type = "type";

    /// <summary>What a type is built on, its attributes and its constraints; none of a type that says none.</summary>
    public const string Head = "head";

    /// <summary>A member of a type.</summary>
    public const string Member = "member";

    /// <summary>All the code of a class built on another, which is read where it is an attribute's: what its constructors give a test framework.</summary>
    public const string Code = "code";

    /// <summary>What each value of a structure holds: the types of its fields, of its properties with no code and of the parameters its code keeps, by which it is <c>unmanaged</c> or not.</summary>
    public const string Storage = "storage";

    /// <summary>Which type parameters of a type or a method its code makes a value of what they are given of, or hands on to what does: none of one that makes of none. A file that names it says by that what it makes, and so does one that hands its own on to it. Its name is the declaration's, a space, and what it says.</summary>
    public const string Makes = "makes";

    /// <summary>Every kind.</summary>
    public static IReadOnlyList<string> All { get; } = [Project, Space, Type, Head, Member, Code, Storage, Makes];
}

/// <summary>A build that compiles a file (<see cref="FileExtract.Builds"/>).</summary>
/// <param name="Name">What names it among the file's: its project, and the framework it is for.</param>
/// <param name="Symbols">The symbols it defines, of those the file's conditions name.</param>
public sealed record ExtractBuild(string Name, IReadOnlyList<string> Symbols);

/// <summary>What of a file runs around every test of the programs the file is built into (<see cref="FileExtract.Programs"/>).</summary>
/// <param name="Around">The ids of the nodes that do, in order.</param>
/// <param name="Files">Each file that holds what may be a test of one of those programs, relative to the tree with forward separators, in order.</param>
public sealed record ExtractPrograms(IReadOnlyList<string> Around, IReadOnlyList<string> Files)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    /// <param name="isBound">Whether a compiler read the file.</param>
    /// <param name="isAround">Whether the file holds a node of an id, which runs with its whole program.</param>
    internal string? Problem(bool isBound, Func<QualifiedName, bool> isAround)
        => !isBound ? "a build says it, and the extract is not read with a compiler"
            : Around is not { Count: > 0 } || Files is null ? "it names none, or no list of files"
            : Around.FirstOrDefault(id => string.IsNullOrWhiteSpace(id) || !isAround(QualifiedName.Of(id))) is { } none ? $"'{none}' is no node of the file that runs with its whole program"
            : Files.Any(string.IsNullOrWhiteSpace) ? "a file of them is empty"
            : null;
}

/// <summary>An edge a resolver says between two declarations, wherever each is declared (<see cref="FileExtract.Edges"/>).</summary>
/// <param name="From">The id of the node it runs from.</param>
/// <param name="To">The id of the node it runs to.</param>
/// <param name="Kind">The edge: one of <see cref="Kinds"/>.</param>
/// <param name="Line">The line of the file it is said on.</param>
public sealed record ExtractEdge(string From, string To, string Kind, int Line)
{
    private string _from = From;
    private string _to = To;

    /// <summary>The id of the node it runs from.</summary>
    public string From { get => _from; init => _from = value; }

    /// <summary>The id of the node it runs to.</summary>
    public string To { get => _to; init => _to = value; }

    /// <summary>Takes the text <paramref name="texts"/> holds for each of its nodes' ids, one that spells the same: the edge is what it was.</summary>
    internal void Share(SharedTexts texts) => (_from, _to) = (texts.Of(_from), texts.Of(_to));

    /// <summary>
    /// Whether it only says that making a value of a type - by its head, a constructor or its initialization as a whole - runs the
    /// initializer of the member it runs to, or the constructor of a type above one that writes none, which no code writes: never a reference to that member, as a constructor's call
    /// of the delegate it holds is. What makes the type meets a change of the initializer; what else changed of the member, none
    /// but what names it (<see cref="CodebaseAffectedIndex.OnlyInitializes"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Initializes { get; init; }

    /// <summary>The kinds of edge a resolver says between declarations of any files.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [CodeEdgeKinds.Dispatches, CodeEdgeKinds.Calls, CodeEdgeKinds.Uses, CodeEdgeKinds.Declares];

    /// <summary>The kinds one from a declaration only generated code declares may be besides: those a reference is of, for what its code names no reference says.</summary>
    public static IReadOnlyList<string> Named { get; } = [.. Kinds, .. CodeEdgeKinds.Referenced.Except(Kinds)];

    /// <summary>The kinds one from a file's node to a declaration only generated code declares may be besides: what makes a value, for a type a file declares a part of leads to the constructor a generator added to it.</summary>
    public static IReadOnlyList<string> Added { get; } = [.. Kinds, CodeEdgeKinds.Instantiates];

    /// <summary>What is wrong with this edge; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => string.IsNullOrWhiteSpace(From) || string.IsNullOrWhiteSpace(To) ? "it runs from or to nothing"
            : (CodeGraphGeneratedMember.Problem(From) ?? CodeGraphGeneratedMember.Problem(To)) is { } misnamed ? $"it runs from or to {misnamed}"
            : (CodeGraphGeneratedMember.Is(From) ? Named : CodeGraphGeneratedMember.Is(To) ? Added : Kinds) is var kinds && !kinds.Contains(Kind, StringComparer.Ordinal) ? $"its kind is '{Kind}', which is none of {string.Join(", ", kinds)}"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : Initializes && Kind != CodeEdgeKinds.Calls ? $"it says an initializer is run, and its kind is '{Kind}'"
            : null;
}

/// <summary>
/// What a project's own code reaches as its compiler binds it (<see cref="FileExtract.Built"/>): the code its builds compile
/// that is no file the graph links - what a build or a generator wrote, a file the graph keeps out - read by the compiler that
/// compiles it, never by the names it says. No file of the graph holds such code: what each of its declarations names is said
/// from that one's id (<see cref="Edges"/>), and what runs whatever names it is the project's - but not a declaration of such code
/// that written code of the project names, which each of its references leads to. A declaration no written code of the project names, one
/// something runs whatever names it - an override, a member that answers an interface's, an entry point - and one only another
/// project's code names are the project's.
/// </summary>
/// <param name="Language">The language of that code, its resolver's: what a string of it names is read as names of it.</param>
/// <param name="Reaches">The id of each node of the repository's, and of each declaration of its own, that it reaches whatever names it, once each, in order: what one of those names in turn is said from that one (<see cref="Edges"/>).</param>
/// <param name="Files">Each file of the repository's the graph keeps out that it is read of, by its path from the root, in order: what it says of those files is all they reach.</param>
public sealed record ExtractBuilt(string Language, IReadOnlyList<string> Reaches, IReadOnlyList<string> Files)
{
    /// <summary>
    /// Where what it reaches is not told: a mark of each place the compiler cannot bind, gives no code of, or finds
    /// declarations as it runs, at the project's first line, saying which of its files it is in: in the member of it whose code
    /// that is, by its id, so what reaches that code meets the mark and nothing else does; in none where it is of a type's head or of no declaration, the project's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractDynamic>? Dynamic { get; init; }

    /// <summary>
    /// What the code of each declaration only that code declares names (<see cref="CodeNodeKinds.Generated"/>), at
    /// the project's first line, each once: from its id, to a node of the repository's or to another such declaration by its id,
    /// of the kind the code names it by; and to it, from what it answers or overrides - so a call bound in any project joins what
    /// this one's code runs for it, as one of a member a file holds joins what answers it (<see cref="FileExtract.Edges"/>). An
    /// edge to a declaration of its own that leads to nothing of the repository's, nor may, is not said: no walk goes on from it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractEdge>? Edges { get; init; }

    /// <summary>
    /// Each type only that code declares that leads to a node of the repository's, once, by its id in order: what a node of a type a
    /// file declares says of it by itself (<see cref="ExtractBuiltType"/>), for no file holds a node of this one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ExtractBuiltType>? Types { get; init; }

    /// <summary>
    /// The project files of the tree its builds reference, as its build tool resolved them, whatever file or name gives them, by
    /// their paths from the tree's root, in order: whom the project is built on, told whole. <see langword="null"/> where a build of it was not read.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? References { get; init; }

    /// <summary>
    /// The project files its builds reference by a path below the tree's root where the tree holds none, as one a link of the tree leads to, by those paths, in order. <see langword="null"/> where there is none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Elsewhere { get; init; }

    /// <summary>
    /// What its language's resolver lacked to bind the project whole, though other projects may compile files of it and bind those: every test of the project then runs where a
    /// change comes to it, as for a file that says so (<see cref="FileExtract.Lack"/>). <see langword="null"/> where it lacked nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtractLack? Lack { get; init; }

    /// <summary><paramref name="names"/> once each, in order.</summary>
    /// <param name="names">Ids, or paths.</param>
    internal static IReadOnlyList<string> InOrder(IEnumerable<string> names) => [.. names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => string.IsNullOrWhiteSpace(Language) ? "its language is named by nothing"
            : Reaches is null || Reaches.Any(id => string.IsNullOrWhiteSpace(id) || CodeGraphOutside.Is(id)) ? "it reaches what is no node of the repository's"
            : Reaches.Select(CodeGraphGeneratedMember.Problem).FirstOrDefault(wrong => wrong is not null) is { } misnamed ? $"it reaches {misnamed}"
            : Files is null || Files.Any(string.IsNullOrWhiteSpace) ? "it is read of a file named by nothing"
            : References?.Any(string.IsNullOrWhiteSpace) == true || Elsewhere?.Any(string.IsNullOrWhiteSpace) == true ? "it references a project named by nothing"
            : Lack?.Problem() is { } lacking ? lacking
            : Dynamic is { Count: 0 } || Edges is { Count: 0 } || Types is { Count: 0 } ? "it lists no mark, no edge or no type: where there is none, the list is absent"
            : (Edges ?? []).Any(edge => edge is null || !(CodeGraphGeneratedMember.Is(edge.From) || CodeGraphGeneratedMember.Is(edge.To) || edge.Kind == CodeEdgeKinds.Dispatches)) ? "it says an edge between declarations no declaration only generated code declares is an end of"
            : (Dynamic ?? []).Select(mark => FileExtract.MarkProblem(mark, node => CodeGraphGeneratedMember.Is(node.Whole()) && CodeGraphGeneratedMember.Problem(node.Whole()) is null, 1)).FirstOrDefault(wrong => wrong is not null)
                ?? (Edges ?? []).Select(edge => edge.Problem(1)).FirstOrDefault(wrong => wrong is not null)
                ?? (Types ?? []).Select(type => type is null ? "it holds a type that is null" : type.Problem()).FirstOrDefault(wrong => wrong is not null);
}

/// <summary>
/// A type only a project's own code declares (<see cref="ExtractBuilt.Types"/>): what it is, as the node of a type a file declares says it, and what a
/// runner lists it by, which its id - a scope and the types around it told apart by nothing - does not say.
/// </summary>
/// <param name="Id">Its id (<see cref="CodeNodeKinds.Generated"/>).</param>
/// <param name="Names">Its name, after those of the types around it, outermost first, each as its toolchain names it: a generic one's with its arity.</param>
/// <param name="Scope">The scope the outermost of <paramref name="Names"/> is declared in; <see langword="null"/> where it is in none.</param>
public sealed record ExtractBuiltType(string Id, IReadOnlyList<string> Names, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Scope)
{
    /// <summary>Whether a runner runs no test of it but of the types built on it (<see cref="ExtractNode.RunsNone"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RunsNone { get; init; }

    /// <summary>Whether it is marked a type whose tests are run (<see cref="ExtractNode.Test"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Test { get; init; }

    /// <summary>What is wrong with this type; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => string.IsNullOrWhiteSpace(Id) || !CodeGraphGeneratedMember.Is(Id) ? $"it holds the type '{Id}', which is no declaration only generated code declares"
            : CodeGraphGeneratedMember.Problem(Id) is { } misnamed ? $"it holds the type {misnamed}"
            : Names is not { Count: > 0 } || Names.Any(string.IsNullOrWhiteSpace) || (Scope is not null && string.IsNullOrWhiteSpace(Scope)) ? $"it holds the type {Id}, named or scoped by nothing" : null;
}

/// <summary>Where a reference's name is looked for first.</summary>
/// <param name="Kind">One of <see cref="CodeQualifierKinds"/>.</param>
/// <param name="Name">
/// The type, scope, prefix, value or chain of names it names, where its kind names one and it writes them itself - a
/// name as a whole, or a node of its own file named by its id - none where it is a chain written as links
/// (<see cref="Link"/>).
/// </param>
public sealed record ExtractQualifier(string Kind, QualifiedName? Name = null)
{
    /// <summary>
    /// Where the qualifier is a chain of two names or more - a receiver's <c>a.b.c</c> - of a value, of a name or of a type
    /// (<see cref="CodeQualifierKinds.Value"/>, <see cref="CodeQualifierKinds.Named"/>, <see cref="CodeQualifierKinds.Type"/>,
    /// as a type a module's names write past an import's prefix, <c>models.Cart.Line</c>): the place, among its extract's
    /// references, of the reference made for the chain's last name - <c>c</c>'s - which is made before this one and whose
    /// own qualifier writes the names before it, by a name or by a link in turn. So a chain of n names is n references of
    /// one name each, never each name written again by every reference after it, and the linker reads each link once
    /// whatever follows it. A link to a call (<see cref="CodeEdgeKinds.Calls"/>) is to the value it returns: a value's
    /// qualifier that links to one says the receiver is what that call gives, as a reader writes it where nothing the call
    /// is given or written with can make it give a type of the repository's (<see cref="CodeQualifierKinds.Value"/>).
    /// <see cref="FileExtract.Written"/> reads the chain's names. <see langword="null"/> where the qualifier writes its names
    /// itself.
    /// </summary>
    public int? Link { get; init; }

    /// <summary>
    /// Whether the type it names (<see cref="CodeQualifierKinds.Type"/>) is the one a value is declared to be of - a parameter's, a
    /// property's - and not the type itself, written before its member, or one just made: so a type outside the repository may have been
    /// given one of the repository's built on it, which answers what it declares of the name. Said by a file that names both alike.
    /// </summary>
    public bool OfValue { get; init; }

    /// <summary>
    /// Whether the type named is reached as the base of the code's own object, <c>parent::</c>: what it calls is called on that object, and
    /// gives what is of its class where it gives its own (<see cref="ExtractNode.ReturnsItsOwn"/>).
    /// </summary>
    public bool OfThis { get; init; }

    /// <summary>
    /// What the value is besides, where the code proves it to be of the type named (<see cref="OfValue"/>) by a test, <c>instanceof</c>: what
    /// it is declared to be, or was given. A member is the one of the more derived of the two that declares it, a class's before an
    /// interface's. Itself beside nothing: of several types proved, the last is named.
    /// </summary>
    public ExtractQualifier? Or { get; init; }

    /// <summary>
    /// The place, among its extract's conditions (<see cref="FileExtract.Unless"/>), of the one it is said on: where that does not hold,
    /// the code does not say what the value is. <see langword="null"/> where it is said on none.
    /// </summary>
    public int? Unless { get; init; }

    /// <summary>
    /// The place, among those conditions, of the one the type named is proved on, where only other files say that what the code calls proves it - a test
    /// framework's assertion, by what the class it is called on inherits: where that does not hold, the value is what it was (<see cref="Or"/>), and where nothing
    /// says that, the code does not say what it is. <see langword="null"/> where the code alone proves it.
    /// </summary>
    public int? Proven { get; init; }

    /// <summary>Whether what it says is said on a condition (<see cref="Unless"/>, <see cref="Proven"/>), which the linker judges.</summary>
    internal bool IsOnCondition => Unless is not null || Proven is not null;

    /// <summary>
    /// Whether it writes names - a name of its own, or a link to a reference whose qualifier writes them in turn - so a chain
    /// may go on as a link to the reference it qualifies: the one rule the extract holds every link to, and every reader asks
    /// before it writes one, so no reader writes a link the extract refuses.
    /// </summary>
    internal bool WritesNames => Link is not null || Name is not null;
}

/// <summary>
/// What may give a variable another value than the code that has it shows, which only another file says: a call it is given to, where
/// what is called takes it by reference (<see cref="ExtractNode.ByReference"/>); or, of a variable of the file's top, a function that names
/// it as a global (<see cref="FileExtract.Globals"/>).
/// </summary>
/// <param name="Kind">One of <see cref="CodeChangeKinds"/>.</param>
/// <param name="Name">The function's or the class's whole name, or the method's or the variable's own.</param>
public sealed record ExtractChange(string Kind, string Name)
{
    /// <summary>The place among the call's arguments it is given at, from 0; <see langword="null"/> where it is given by a parameter's name, or is no call's.</summary>
    public int? Argument { get; init; }

    /// <summary>
    /// Whether it is of a closure given to the call, whose <c>$this</c> and class what is called may bind to others
    /// (<see cref="ExtractNode.Rebinds"/>), and of no variable.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Closure { get; init; }

    /// <summary>Of an assertion (<see cref="CodeChangeKinds.Assertion"/>), the whole name of the class the method is called on.</summary>
    public string? On { get; init; }

    /// <summary>Of an assertion, the whole name of the class whose method proves what it says.</summary>
    public string? Of { get; init; }

    /// <summary>Of an assertion, the whole name of one that inherits it, which code outside the repository declares.</summary>
    public string? Through { get; init; }

    /// <summary>The place of the next change of the same variable among the file's; <see langword="null"/> past the last.</summary>
    public int? Next { get; init; }
}

/// <summary>What may change a variable (<see cref="ExtractChange.Kind"/>).</summary>
public static class CodeChangeKinds
{
    /// <summary>A call of a function by its name.</summary>
    public const string Function = "function";

    /// <summary>A call of a method of whichever type.</summary>
    public const string Method = "method";

    /// <summary>A value made of a class, by its whole name.</summary>
    public const string Constructor = "constructor";

    /// <summary>A function that names a variable of the top as a global.</summary>
    public const string Global = "global";

    /// <summary>
    /// No change of a variable, but an assertion that proves nothing of one: a call of a method (<see cref="ExtractChange.Name"/>) on a class
    /// (<see cref="ExtractChange.On"/>) whose method of the name is not the one that asserts (<see cref="ExtractChange.Of"/>).
    /// </summary>
    public const string Assertion = "assertion";

    /// <summary>Every kind.</summary>
    public static IReadOnlyList<string> All { get; } = [Function, Method, Constructor, Global, Assertion];
}

/// <summary>
/// A condition what a value is said to be depends on (<see cref="ExtractQualifier.Unless"/>): that no change of one variable, from the one at
/// <paramref name="From"/> among the file's (<see cref="FileExtract.Changes"/>) on, before the one at <paramref name="To"/>, is made; and that those it is
/// made of hold. A run of a variable's changes is so named by two numbers, however many they are.
/// </summary>
/// <param name="From">The first of the variable's changes it is of.</param>
/// <param name="To">The place past the last it may be of; <paramref name="From"/> where it is of none.</param>
public sealed record ExtractUnless(int From, int To)
{
    /// <summary>A condition before it that must hold too.</summary>
    public int? Before { get; init; }

    /// <summary>Another.</summary>
    public int? Also { get; init; }
}

/// <summary>The kinds of qualifier.</summary>
public static class CodeQualifierKinds
{
    /// <summary>
    /// The type the reference is written in, and its bases. With a name, a value of that type by the names the code writes after
    /// <c>this</c> - <c>this.cart.lines</c> - each a member of what the one before is, the reference looked for in the type the last
    /// is declared with, by its name alone where nothing says that type, or where a name the chain passes through is none the type
    /// it comes to declares - a member the code adds at run time, or one a base the repository does not hold gives - never by
    /// nothing: what a receiver reaches through <c>this</c>, never a name written alone, which a type whose members are reached by
    /// a receiver alone does not answer (<see cref="ExtractNode.MembersByReceiver"/>).
    /// </summary>
    public const string This = "this";

    /// <summary>The bases of the type the reference is written in, and not the type itself.</summary>
    public const string Base = "base";

    /// <summary>
    /// A name the code writes before a member that may be a type's, a scope's or a value's - a type's name before a static
    /// call, a member of a base by its name: a value the scopes hold nearer than any type or scope of its name, and the
    /// call through its type, a chain of names through each one's in turn; else a type or a scope found as a name is.
    /// </summary>
    public const string Named = "named";

    /// <summary>
    /// A type, by its name as the code writes it where the code says it is a type's - a variable's declared type, a type
    /// made or cast, a type named in a declaration, a name C++ writes before <c>::</c>: looked for as a type or a scope alone,
    /// never as a value; where the file
    /// writes its names whole (<see cref="FileExtract.WrittenWhole"/>), the type or scope of that whole qualified name alone.
    /// </summary>
    public const string Type = "type";

    /// <summary>An import's prefix: the name is looked for in what that import makes visible, and nowhere else.</summary>
    public const string Prefix = "prefix";

    /// <summary>
    /// A value whose type the code does not say where the call is written - a variable given a call's result, a member of
    /// another file - by the name it is written as, where it is a name: the name is looked for as a member of the scopes the
    /// call is written in, nearest first, and its call through the type that member is declared with - a chain of names
    /// through each one's type in turn, a type the repository does not declare holding nothing it declares - else in the
    /// repository by name and arity alone, where nothing is known of its type - never in those scopes as a call of their own.
    /// A name no such member has that an import of the file is reached by is that import's prefix: the call is looked for
    /// where <see cref="Prefix"/> looks, as a file that shares another's imports writes that file's prefixes. Linked to a
    /// call (<see cref="ExtractQualifier.Link"/>), what that call returns, which a reader writes so where no type of the
    /// repository's can be what it returns by what the code shows - a call written with no type arguments, given nothing
    /// but values of the language's own types and variables an <c>out</c> declares, on a type written with none: where the
    /// call is on a type no file of the repository declares, or on what such a call or a member of it gives, and no member
    /// declared to extend a type is what it calls, the value is of a type of none of the repository's files - nothing but
    /// such a member reached through it - else nothing is known of its type. Where the code it is written in binds a value's
    /// members as C# does (<see cref="FileExtract.InstancesByValueAt"/>), what a value of no known type reaches by its name alone is an
    /// instance's member, and one private to a type only from inside it.
    /// </summary>
    public const string Value = "value";

    /// <summary>
    /// A scope by its qualified name, and past it the repository's own top: the name is looked for as that scope declares
    /// it, else as a declaration in no scope, and nowhere else - as PHP finds a function or a constant its namespace declares,
    /// else the global one; with no name, among the declarations in no scope alone - a name PHP writes from its global namespace,
    /// or after a leading <c>\</c>. Either is looked for among the declarations of the reference's own language alone.
    /// </summary>
    public const string Scope = "scope";

    /// <summary>
    /// A selector, as markup writes one - <c>.class</c>, <c>#id</c>, an element - and a sheet's <c>@extend</c>,
    /// <c>@apply</c> and <c>composes</c> do: the name looked for among rules alone (<see cref="CodeSubKinds.Rule"/>),
    /// nearest first, as every name a style sheet's syntax says the kind of is - what the reference's own file declares,
    /// what each file it imports or links declares, then the repository's - a rule that stands for a suffix written onto
    /// several (<see cref="ExtractNode.SuffixOf"/>) found where it writes the name; a rule a file keeps to itself - a CSS
    /// module's class, a scoped style block's - seen from that file alone.
    /// </summary>
    public const string Selector = "selector";

    /// <summary>
    /// A configuration key, by its name, as an MSBuild project's <c>$(Name)</c> writes one: the name looked for among keys
    /// alone (<see cref="CodeSubKinds.Key"/>), wherever the repository declares them - and its own file's, where it keeps
    /// them to itself; with a name, among the keys of the language it names alone - MSBuild's for a project's own
    /// properties, the xml extractor's for an imported <c>.props</c> file's.
    /// </summary>
    public const string Key = "key";

    /// <summary>
    /// A style sheet's variable, as a value names one - <c>var(--x)</c>, <c>$x</c>, <c>@x</c>: the name looked for among
    /// style variables alone (<see cref="CodeSubKinds.StyleVariable"/>), nearest first as a selector is - the sheet's own,
    /// what it imports by no namespace, else the repository's.
    /// </summary>
    public const string StyleVariable = CodeSubKinds.StyleVariable;

    /// <summary>
    /// A Sass mixin, as an <c>@include</c> names one: the name looked for among mixins alone
    /// (<see cref="CodeSubKinds.StyleMixin"/>), nearest first as a variable is.
    /// </summary>
    public const string StyleMixin = CodeSubKinds.StyleMixin;

    /// <summary>
    /// A style sheet's function, as a value's call names one - <c>rem(2px)</c>: the name looked for among functions alone
    /// (<see cref="CodeSubKinds.StyleFunction"/>), nearest first as a variable is.
    /// </summary>
    public const string StyleFunction = CodeSubKinds.StyleFunction;

    /// <summary>
    /// An animation's keyframes, as an <c>animation</c> or <c>animation-name</c> value names them: the name looked for
    /// among keyframes alone (<see cref="CodeSubKinds.Keyframes"/>), nearest first as a selector is.
    /// </summary>
    public const string Keyframes = CodeSubKinds.Keyframes;

    /// <summary>
    /// A font's face, as a <c>font-family</c> or a <c>font</c> names its family - in lower case, as CSS matches one: the
    /// name looked for among font faces alone (<see cref="CodeSubKinds.FontFace"/>), nearest first as a selector is.
    /// </summary>
    public const string FontFace = CodeSubKinds.FontFace;

    /// <summary>
    /// A node of the reference's own file, by its id, which its implementation names where it knows it: the one node it
    /// names, exact, of whatever kind - a YAML alias to the node its anchor names, a mapping to each mapping its merge key
    /// merges, a Python method's <c>cls(...)</c> or <c>type(self)(...)</c> to the class its receiver is. The file reads what it
    /// repeats once, and each reference to it is this.
    /// </summary>
    public const string Own = "own";

    /// <summary>
    /// A fixture a test is given a parameter by, as pytest names one - by the parameter's name alone, never by an import: the
    /// name is looked for among the fixtures (<see cref="ExtractNode.SubKind"/> <c>fixture</c>) the test's own scopes declare -
    /// its class, its module - then among those of each import made for the test's file that serves fixtures alone
    /// (<see cref="ExtractImport.Serves"/>), the nearest directory's first - a conftest.py's, which pytest gives every test under its
    /// directory and no test imports - the first that holds one deciding, exact; and nowhere else, so a fixture a plugin provides
    /// names nothing the repository declares. The node the reference is made from is never what it reaches: a fixture that asks for
    /// its own name is given the one a level out, which it overrides. With a name, a language's: a fixture of that language
    /// by its name, wherever the repository declares one, and nothing else - what a test says it shares by a name alone, as
    /// xUnit's <c>[Collection("Db")]</c> names the definition of that collection.
    /// </summary>
    public const string Fixture = "fixture";

    /// <summary>
    /// A member of an anonymous type the extract holds no node of - an anonymous class's, in the body of one - which
    /// <c>$this</c>, <c>self</c> and <c>static</c> name there: found nowhere, for no node is that type's, and never in the type
    /// the code around the body is written in.
    /// </summary>
    public const string Anonymous = "anonymous";

    /// <summary>Every kind.</summary>
    public static IReadOnlyList<string> All { get; } = [This, Base, Named, Type, Prefix, Value, Scope, Selector, Key, StyleVariable, StyleMixin, StyleFunction, Keyframes, FontFace, Own, Fixture, Anonymous];
}

/// <summary>
/// The settings of one kind a configuration file gives the reading of every file below its directory (<see cref="FileExtract.Gives"/>):
/// a file of an implementation that takes the kind (<see cref="ICodeGraphExtractor.Takes"/>) is read with those of each directory
/// above it, its own first, that holds a file giving the kind - of the files there, the one of the lowest rank alone, as a tool
/// takes one configuration of a directory and no other - each whole, for a run takes the first it finds from where it starts; a
/// setting one of them does not set is the tool's default where a run takes it (<see cref="CodeGraphSettings"/>).
/// </summary>
/// <param name="Kind">The kind, which what reads them names: lower-case letters, digits and dashes.</param>
/// <param name="Rank">Its place among the files of one directory that give the kind, the lowest the one taken: zero or more.</param>
/// <param name="Values">
/// Each setting it sets, by its name, with its words in the order the file writes them - none where it sets an empty list; one it
/// does not set is absent.
/// </param>
public sealed record ExtractSettings(string Kind, int Rank, IReadOnlyDictionary<string, IReadOnlyList<string>> Values)
{
    /// <summary>
    /// Whether <paramref name="kind"/> is a kind's name: lower-case letters, digits and dashes - what an extract gives and what an
    /// implementation says it takes or gives (<see cref="ICodeGraphExtractor.Takes"/>, <see cref="ICodeGraphExtractor.Gives"/>).
    /// </summary>
    /// <param name="kind">The name.</param>
    public static bool IsKind(string? kind)
        => !string.IsNullOrEmpty(kind) && kind.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');

    /// <summary>
    /// Whether <paramref name="other"/> gives the very settings: the kind, the rank, and each setting by its name with its words
    /// in their order - compared by what they hold, never by the object that holds them, so settings a file gives again when it
    /// is read again are the ones it gave.
    /// </summary>
    /// <param name="other">Other settings.</param>
    public bool Equals(ExtractSettings? other)
        => other is not null && Kind == other.Kind && Rank == other.Rank && Values.Count == other.Values.Count
            && Values.All(value => other.Values.TryGetValue(value.Key, out var words) && value.Value.SequenceEqual(words, StringComparer.Ordinal));

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Kind, Rank, Values.Count);

    /// <summary>What is wrong with these settings; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => !IsKind(Kind) ? $"it gives settings of the kind '{Kind}', which is no kind's name"
            : Rank < 0 ? $"it gives settings of '{Kind}' at the rank {Rank.ToString(CultureInfo.InvariantCulture)}, below zero"
            : Values is null || Values.Any(value => string.IsNullOrWhiteSpace(value.Key) || value.Value is null || value.Value.Any(word => word is null)) ? $"it gives a setting of '{Kind}' with no name, or with no words"
            : null;
}

/// <summary>A place an implementation saw something it cannot bind, or stopped reading, and the kind of thing it saw there.</summary>
/// <param name="Line">The line.</param>
/// <param name="Why">What it saw: a call a macro writes, a member named by a string to reflection, a call through a pointer, a file that stops parsing there.</param>
/// <param name="Kind">
/// The kind of thing it saw: the sign of the limit of its implementation's help that says it (<see cref="CodeGraphLimit.Signs"/>),
/// the same word in that limit and in every mark of the kind, so an answer says in full of a file the limits its marks show. Every
/// mark has one, a constant of the reader that makes it: a reader marks nothing its help says no limit of.
/// </param>
public sealed record ExtractDynamic(int Line, string Why, string Kind)
{
    /// <summary>
    /// Whether the graph may lack something for it: false of a macro some use of which is not told (<see cref="CodeGraphResolverMarks.UsesUntold"/>), which says how wide a change of that macro is and
    /// nothing of what else its file holds, and of a file its build reads in another character set (<see cref="CodeGraphResolverMarks.OtherCharset"/>).
    /// </summary>
    [JsonIgnore]
    internal bool IsUnbound => Kind is not (CodeGraphResolverMarks.UsesUntold or CodeGraphResolverMarks.OtherCharset);

    /// <summary>
    /// Whether what follows its line may be read wrong for it, to the file's end: a string or a bracket that never closes, a head the reader cannot read. Not where
    /// the limit that says what is not read says that it stands for its own lines alone (<see cref="CodeGraphLimit.StandsAlone"/>).
    /// </summary>
    [JsonIgnore]
    internal bool ReachesOn => Unread && !CodeGraphExtractors.OfThisBuild.StandsAlone(Kind);

    /// <summary>
    /// Whether code written there, or from there on, is no part of the extract: a file that stops parsing, a branch of a
    /// conditional that is not read, code a macro writes. A change of the file may be one of what is not read.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unread { get; init; }

    /// <summary>
    /// Whether a file is marked unbound (<see cref="CodeGraphResolverMarks.Unbound"/>) because its language's tool failed on it alone: what it imports is
    /// still what its text says, so a change of it, or of a file it imports at any remove, takes the tests of each file that imports it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ToolFailed { get; init; }

    /// <summary>
    /// The name written there that its resolver binds to nothing, where the place may be of what any declaration of that name is: a change of one says
    /// how many there are (<see cref="GraphAffectedDoubts.UnboundName"/>). <see langword="null"/> where it writes none, or says none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unbound { get; init; }

    /// <summary>
    /// The declaration the code it marks is part of, by id, where its reader binds it - a call in a member, outside each lambda
    /// that begins on its line - so it stands in that declaration;
    /// <see langword="null"/> where it does not say, and the mark stands in what its line is part of.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public QualifiedName? Node { get; init; }
}

/// <summary>
/// One string value a file's literals hold, kept once however many literals of it the file writes, with every place one
/// is written: a value a minified bundle writes a million times costs its characters once.
/// </summary>
/// <param name="Value">
/// The literal's value as its language reads it, in every language alike: what its opener and closer hold - a prefix, a
/// raw string's delimiter, a triple quote and a heredoc's label and closing indentation no part of it - its escapes
/// decoded, a raw one's text as written, its line endings one newline; a constant part of an interpolated or template
/// string, each part a literal of its own.
/// </param>
/// <param name="Places">Each place a literal of the value is written, in the order its reader read them.</param>
public sealed record ExtractLiteral(string Value, IReadOnlyList<ExtractLiteralPlace> Places);

/// <summary>One place a file writes a string literal.</summary>
/// <param name="Line">The line its value begins on.</param>
public sealed record ExtractLiteralPlace(int Line)
{
    /// <summary>
    /// The id of the node of the extract whose code holds it - the innermost declaration it is written in, or the node of
    /// what a file's top does outside its declarations; <see langword="null"/> where none does, and the file's own holds it.
    /// </summary>
    public QualifiedName? Node { get; init; }

    /// <summary>
    /// Whether its text is part of a path the code makes there (<see cref="FileExtract.Paths"/>) - an argument of a path
    /// call, an operand joined to others, a pattern a folder is read by - so that it names no file of its own:
    /// <c>README.md</c> in <c>Path.Combine("docs", "README.md")</c> is never the root's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Joined { get; init; }

    /// <summary>The type the code reads the file it names into, where its reader tells it there (<see cref="ExtractBinding"/>); <see langword="null"/> where it tells none.</summary>
    public ExtractBinding? Binds { get; init; }
}

/// <summary>
/// One path a file's code makes rather than writes as one string: what its language's path calls and its operators join,
/// what begins at the file's own folder, a folder the code lists, a pattern it looks for. What the code says of it, and
/// nothing of the tree: the files' join finds what it can mean (<see cref="CodeFileJoin"/>).
/// </summary>
/// <param name="Names">
/// The names the code says, whole, joined by forward separators and cleaned (<see cref="CodeGraphIds.Clean"/>) - those
/// after a first value the implementation does not see, which may be any folder, and before a later one - a <c>..</c>
/// kept only where it climbs from where the path begins; <c>.</c> where it says none.
/// </param>
/// <param name="Line">The line it begins on.</param>
public sealed record ExtractPath(string Names, int Line)
{
    /// <summary>The id of the node of the extract whose code makes it, as a literal's is (<see cref="ExtractLiteralPlace.Node"/>); <see langword="null"/> for the file's own.</summary>
    public QualifiedName? Node { get; init; }

    /// <summary>
    /// Whether it begins at the folder of its own file - JavaScript's <c>__dirname</c>, Python's
    /// <c>Path(__file__).parent</c>, PHP's <c>__DIR__</c> - and so names one place, and none elsewhere; where not, it
    /// begins wherever the code runs, or at a value that may be any folder.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Beside { get; init; }

    /// <summary>
    /// Whether it begins at a value the implementation does not see - a folder known only as the code runs, a user's
    /// configuration folder, one a setting names - so that the tree's file at <see cref="Names"/> is what it reads only
    /// where that value is the tree, which nothing says: what it may name is a doubt where it is made
    /// (<see cref="CodeConfidences.Doubted"/>), never a link.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Open { get; init; }

    /// <summary>
    /// The glob of what is read below the folder <see cref="Names"/> names (<see cref="CodeFileSet.Pattern"/>'s grammar):
    /// the pattern the code gives, or what follows a value the implementation does not see - <c>**</c> where nothing does.
    /// <see langword="null"/> where the names are the whole path: a file's, or a folder's, which is every file in it.
    /// </summary>
    public string? Within { get; init; }

    /// <summary>The type the code reads each file it names into, where its reader tells it there (<see cref="ExtractBinding"/>); <see langword="null"/> where it tells none.</summary>
    public ExtractBinding? Binds { get; init; }

    /// <summary>What is wrong with it in a file of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => string.IsNullOrEmpty(Names) ? "it has no names: a path that says none is '.'"
            : Names != CodeGraphIds.Clean(Names) ? "its names are not cleaned"
            : Within is null && Names.Split('/').All(name => name is "." or "..") ? "it names nothing, and says nothing of what is read where it begins"
            : Within is { } within && GlobPattern.ProblemOfFiles(within) is { } wrong ? $"what is read below it, '{within}', {wrong}"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it begins on line {Line}, outside the file's {lineCount}")
            : null;
}

/// <summary>
/// The type code reads a file into, where its reader tells it at the read: the type argument of a generic deserialize call -
/// <c>JsonSerializer.Deserialize&lt;T&gt;</c>, YAML's <c>Deserialize&lt;T&gt;</c>, a configuration's <c>Get&lt;T&gt;</c> - that
/// what the code reads there is given to in the same member. A key of the file is the member of that type its path comes to,
/// named as <c>codebaseGraph.keyNaming</c> says, and no other type's: what binds a document is its reader, never a name alone.
/// </summary>
/// <param name="Reference">The place among the extract's references of the one that names the type: a <c>references</c> made in the member the code that reads is of, by it or by a lambda or a local function of that member.</param>
public sealed record ExtractBinding(int Reference)
{
    /// <summary>
    /// The path of the key the type is bound at - the section a configuration is read from, <c>GetSection("Payments")</c>,
    /// written as a key's path is (<see cref="CodeKeyPaths"/>); <see langword="null"/> where it is bound at the file's top.
    /// </summary>
    public string? Under { get; init; }
}

/// <summary>
/// Files a project file says its project takes in: what it embeds, copies, packs or takes from elsewhere, by path or by
/// pattern. The files' join makes the project include them, and gives each the names it is found by where the project
/// puts it (<see cref="CodeFileNames"/>).
/// </summary>
/// <param name="Files">
/// The files, each a path or a glob relative to the project file's own folder, cleaned (<see cref="CodeGraphIds.Clean"/>),
/// a <c>..</c> kept only where it climbs above that folder. A path is the file of that path alone, never a folder's
/// files, which a project that takes them in names by a glob of them (<c>data/**</c>).
/// </param>
/// <param name="Line">The line it is written on.</param>
/// <remarks>
/// A name it gives each file is a template, its parts in braces filled for each: <c>{dir}</c>, the folders between the
/// one the glob begins with - its names before the first that holds a wildcard - and the file, each followed by a
/// separator, and none where it holds no wildcard; <c>{name}</c> and <c>{ext}</c>, the file's
/// name without its last extension and that extension with its dot; and, in <see cref="Embedded"/>, <c>{path}</c>, where
/// the project sees the file, and <c>{dotted}</c>, the folders of that, each made an identifier and followed by a dot.
/// </remarks>
public sealed record ExtractItem(IReadOnlyList<string> Files, int Line)
{
    /// <summary>What is left out of <see cref="Files"/>, each as they are written; <see langword="null"/> where nothing is.</summary>
    public IReadOnlyList<string>? Except { get; init; }

    /// <summary>
    /// The template of where, below its own folder, the project sees each file, where it says so - an MSBuild item's
    /// <c>Link</c>; <see langword="null"/> where it sees it where it stands, and one outside its folder as
    /// <c>{dir}{name}{ext}</c>.
    /// </summary>
    public string? Seen { get; init; }

    /// <summary>Whether the project puts a copy of each file beside what it builds, where it sees it: what code that is run there finds it by.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Copies { get; init; }

    /// <summary>The template of the name the project embeds each file by; <see langword="null"/> where it embeds none.</summary>
    public string? Embedded { get; init; }

    /// <summary>
    /// Whether the build makes something of the files, rather than carrying them along for code to read - each
    /// <c>.proto</c> below a folder - so that they are part of how the project is built, and the project file imports
    /// them, whichever they are.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Builds { get; init; }

    /// <summary>What is wrong with it in a file of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => Files is not { Count: > 0 } ? "it names no file"
            : Except is { Count: 0 } ? "it leaves nothing out, and lists what it does"
            : Files.Concat(Except ?? []).FirstOrDefault(file => string.IsNullOrEmpty(file) || file != CodeGraphIds.Clean(file)) is { } unclean ? $"'{unclean}' is not cleaned"
            : Files.Concat(Except ?? []).Select(file => (File: file, Wrong: GlobPattern.ProblemOfFiles(Below(file)))).FirstOrDefault(file => file.File != "." && file.Wrong is not null) is ({ } pattern, { } wrong) ? $"'{pattern}' {wrong}"
            : Seen is { Length: 0 } || Embedded is { Length: 0 } ? "a name it gives each file is empty"
            : Seen is { } seen && (seen.Contains("{path}", StringComparison.Ordinal) || seen.Contains("{dotted}", StringComparison.Ordinal)) ? "where the project sees a file is told from where it sees it"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : null;

    /// <summary><paramref name="file"/> past the climbs it begins with.</summary>
    private static string Below(string file)
    {
        while (file.StartsWith("../", StringComparison.Ordinal))
        {
            file = file[3..];
        }

        return file;
    }
}

/// <summary>
/// What of the files below a project file its project builds as its code (<see cref="FileExtract.Code"/>). Of those of
/// <see cref="Languages"/>, a file is its code where the last of <see cref="Steps"/> that names it - one that takes files in
/// naming none it leaves out - takes it in, and is not where that one takes it out; where none names it, it is where
/// <see cref="ByPlace"/>. A file of any other language below it is its code by where it stands. So a project's own tests are
/// those its code holds, and a file's project, of each kind, the nearest above it whose code holds it - every file below it,
/// where what it imports may say more (<see cref="Untold"/>).
/// </summary>
/// <param name="Languages">The implementations, by name, whose files the project compiles as its code: those the steps say of.</param>
/// <param name="Steps">What the project's items take in and out of its code below it, in the order its build takes them; none where they take nothing.</param>
public sealed record ExtractCode(IReadOnlyList<string> Languages, IReadOnlyList<ExtractCodeStep> Steps)
{
    /// <summary>Whether a file of <see cref="Languages"/> below it that no step names is its code: every one standing there is, as an SDK includes them by itself.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByPlace { get; init; }

    /// <summary>
    /// Whether what the project imports may say more of its code than its own items do: it takes in no SDK, so its code is
    /// what the files it imports include; an <c>Include</c> of its code names what is not seen; or it imports what is not
    /// seen - a package's own build files, an SDK of no one's but Microsoft's. Every file below it is its code then, the
    /// project kept whole, and <see cref="Steps"/> say what its own items alone take in and out - so a file they leave out is
    /// built only where what is not seen takes it in, which a runner's listing says of its tests.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Untold { get; init; }

    /// <summary>
    /// Whether it builds nothing below it but what the steps take in, whatever language it is of: an app of one file, which stands beside others' code and no project's folder. A file of any other language
    /// there is no more its own than one of <see cref="Languages"/> no step names.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Alone { get; init; }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => Languages is not { Count: > 0 } ? "it names no language whose files it says of"
            : Languages.Any(string.IsNullOrWhiteSpace) || Languages.Distinct(StringComparer.Ordinal).Count() < Languages.Count ? "a language whose files it says of is empty or named twice"
            : Steps is null ? "it lists no steps: where its items take nothing, the list is empty"
            : Steps.Select(step => step is null ? "it holds a step that is null" : step.Problem()).FirstOrDefault(found => found is not null)
                ?? (ByPlace && !Steps.Any(step => step.Out) ? "it says nothing where a file stands does not: where so, it is absent" : null)
                ?? (Alone && (ByPlace || Untold) ? "it builds what its steps take in alone, and says others below it are its code" : null);
}

/// <summary>
/// One step a project's items take of its code below it (<see cref="ExtractCode"/>): an item of its code that includes files
/// takes those it names in, less those it leaves out, and one that removes them takes them out.
/// </summary>
/// <param name="Files">
/// The files, each a path or a glob relative to the project file's own folder, cleaned (<see cref="CodeGraphIds.Clean"/>),
/// none climbing out of it: a path is the file of that path alone, as an item's is (<see cref="ExtractItem"/>).
/// </param>
public sealed record ExtractCodeStep(IReadOnlyList<string> Files)
{
    /// <summary>Whether it takes its files out of the code, rather than in.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Out { get; init; }

    /// <summary>What is left out of the files it takes in, each written as <see cref="Files"/> are; <see langword="null"/> where nothing is, and always of one that takes files out.</summary>
    public IReadOnlyList<string>? Except { get; init; }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => Files is not { Count: > 0 } ? "it names no file"
            : Except is { Count: 0 } ? "it leaves nothing out, and lists what it does"
            : Out && Except is not null ? "it takes files out, and leaves some of them out"
            : Files.Concat(Except ?? []).FirstOrDefault(file => string.IsNullOrEmpty(file) || file != CodeGraphIds.Clean(file) || file is "." or ".." || file.StartsWith("../", StringComparison.Ordinal)) is { } wrong
                ? $"'{wrong}' is not cleaned, or names no file below the project's folder"
            : Files.Concat(Except ?? []).Select(file => (File: file, Wrong: GlobPattern.ProblemOfFiles(file))).FirstOrDefault(file => file.Wrong is not null) is ({ } pattern, { } why) ? $"'{pattern}' {why}"
            : null;
}

/// <summary>
/// What the build of a project takes in that may run a source generator (<see cref="FileExtract.Analyzers"/>), as the file
/// that takes it in writes it.
/// </summary>
/// <param name="Kind">Which kind it is, one of <see cref="CodeAnalyzerKinds.All"/>.</param>
/// <param name="Name">
/// Its name as written: an SDK's, without its version; a package's id; an <c>Analyzer</c>'s path, or a project's, as its
/// <c>Include</c> writes it, relative to the folder of the file that takes it in.
/// </param>
public sealed record ExtractAnalyzer(string Kind, string Name)
{
    /// <summary>The order a file's are in: by kind, then by name, each ordinal.</summary>
    public static IComparer<ExtractAnalyzer> InOrder { get; } = Comparer<ExtractAnalyzer>.Create(
        (one, other) => string.CompareOrdinal(one.Kind, other.Kind) is var kind and not 0 ? kind : string.CompareOrdinal(one.Name, other.Name));

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => !CodeAnalyzerKinds.All.Contains(Kind, StringComparer.Ordinal) ? $"'{Kind}' is no kind of what may run a generator"
            : string.IsNullOrWhiteSpace(Name) ? $"a {Kind} is named by nothing"
            : null;
}

/// <summary>The kinds of what a project's build takes in that may run a source generator (<see cref="ExtractAnalyzer"/>).</summary>
public static class CodeAnalyzerKinds
{
    /// <summary>An <c>Analyzer</c> item: an assembly by its path, whose generators run in the build.</summary>
    public const string Analyzer = "analyzer";

    /// <summary>A package a <c>PackageReference</c> or a <c>GlobalPackageReference</c> takes in, leaving its analyzers in: those of every package its restore holds run.</summary>
    public const string Package = "package";

    /// <summary>A project a <c>ProjectReference</c> builds as an analyzer (its <c>OutputItemType</c> says so): the repository's own generators.</summary>
    public const string Project = "project";

    /// <summary>An SDK the project takes in: one of Microsoft's .NET runs .NET's own generators, of its targeting packs; any other, what it says.</summary>
    public const string Sdk = "sdk";

    /// <summary>Every kind, in order.</summary>
    public static IReadOnlyList<string> All { get; } = [Analyzer, Package, Project, Sdk];
}

/// <summary>
/// A root a test runner's configuration gives the files it loads are named from (<see cref="FileExtract.LoadRoots"/>), as a
/// configuration that merges it in names its own loads from it.
/// </summary>
/// <param name="Directory">The directory, cleaned (<see cref="CodeGraphIds.Clean"/>), with forward separators.</param>
public sealed record ExtractRoot(string Directory)
{
    /// <summary>
    /// Whether it is joined to the configuration's own directory - <c>path.resolve(__dirname, 'src')</c> - and so is from
    /// this file's directory; one written alone is from the directory of the run's configuration, as its runner names it:
    /// the one that merges this one in, where one does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Beside { get; init; }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => string.IsNullOrWhiteSpace(Directory) || Directory != CodeGraphIds.Clean(Directory) ? $"'{Directory}' is empty or not cleaned" : null;
}

/// <summary>One thing code run as its file is loaded does to what the file declares (<see cref="ExtractNode.AtLoad"/>).</summary>
/// <param name="Name">The variable of the file it gives a value, or the function of the file it calls.</param>
public sealed record ExtractLoaded(string Name)
{
    /// <summary>
    /// A digest of the value it gives, by the text of all that has a say in it: the statement, the conditions and the loops around it, what
    /// the names it reads were given in the same code, and what a function it stands in is called with; <see langword="null"/>
    /// where it calls a function.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Of { get; init; }

    /// <summary>The type of the file it is a static member of, by its name alone; <see langword="null"/> where it is of none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? On { get; init; }
}

/// <summary>
/// One way what the code of a test file names comes to have a say in the value of a variable of the file as it is loaded
/// (<see cref="FileExtract.Ways"/>): the ways it goes on by, and the variables it comes to. What many variables are made of is told
/// once so, and each of them by the ways to it.
/// </summary>
public sealed record ExtractWay
{
    /// <summary>The ways it goes on by, by their places among the file's; <see langword="null"/> for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? To { get; init; }

    /// <summary>The variables of the file it comes to, by id; <see langword="null"/> for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<QualifiedName>? Variables { get; init; }
}

/// <summary>
/// What a runner lists a test by, said by the implementation that reads it in no runner's terms: with the types its node
/// is declared in, its scope and its lines, all that says which unit of a runner's own listing holds it.
/// </summary>
/// <param name="Frameworks">
/// The framework it is written for (<see cref="CodeTestFrameworks"/>) - each it may be, where the file and what it
/// imports do not say which; empty where nothing says any.
/// </param>
public sealed record ExtractTest(IReadOnlyList<string> Frameworks)
{
    /// <summary>
    /// The names a runner prints before its own besides the types it is declared in, outermost first - the titles of the
    /// groups around it, a GoogleTest suite, Boost's suites - a <see langword="null"/> where code makes one;
    /// <see langword="null"/> where there is none. Held with those of every other test in the same groups
    /// (<see cref="CodeTestNames{T}"/>), however deep they nest.
    /// </summary>
    public IReadOnlyList<string?>? Groups
    {
        get => _groups;
        init => _groups = CodeTestNames<string?>.Of(value);
    }

    private readonly CodeTestNames<string?>? _groups;

    /// <summary>Its own name: a method's or a function's, a macro's argument, the title it is given; <see langword="null"/> where code makes it.</summary>
    public string? Name { get; init; }

    /// <summary>The title a runner prints in the place of its name, where its marks give it one - a <c>DisplayName</c>; <see langword="null"/> where they give none, or code makes it.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// Whether a runner makes several cases of it, each printed by its name and what its framework adds - a theory, a
    /// <c>parametrize</c>, an <c>each</c>, a data provider, a value- or type-parameterized test.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cases { get; init; }

    /// <summary>
    /// Whether only a test type runs it - a type that holds it, or is built on the one that does, and is marked a test or
    /// is one by its type (<see cref="ExtractNode.Test"/>, <see cref="ExtractNode.TestByType"/>): a <c>test_*</c> method of
    /// a mixin, a base class's <c>[TestMethod]</c>. Where not, every such type runs it, but for one a runner runs none of
    /// (<see cref="ExtractNode.RunsNone"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByType { get; init; }

    /// <summary>
    /// Whether only a type built on the one that holds it runs it, never that one, where only a test type runs it
    /// (<see cref="ByType"/>): a method of a test class that no run of its own file names, that a run of another file - where a
    /// class built on it may stand - does (pytest's python_functions of another configuration).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BuiltOn { get; init; }

    /// <summary>
    /// The tags it carries, as its framework names them, where a filter may need them to name it - those of what holds it
    /// first; <see langword="null"/> where it carries none. Held, as <see cref="Groups"/> are, with those of every other
    /// test that carries the same ones.
    /// </summary>
    public IReadOnlyList<string>? Tags
    {
        get => _tags;
        init => _tags = CodeTestNames<string>.Of(value);
    }

    private readonly CodeTestNames<string>? _tags;

    /// <summary>What is wrong with it, but for its groups and its tags, which are its whole extract's; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => Frameworks is null || Frameworks.FirstOrDefault(framework => !CodeTestFrameworks.All.Contains(framework, StringComparer.Ordinal)) is not null ? $"the frameworks a runner lists it by are not all ones of {string.Join(", ", CodeTestFrameworks.All)}"
            : Name is { Length: 0 } || Title is { Length: 0 } ? "a name a runner lists it by is empty"
            : BuiltOn && !ByType ? "it is run only by a type built on the one that holds it, and not only by a test type"
            : null;
}

/// <summary>How far a test marked to run alone keeps others from running (<see cref="CodeTestFrameworks.ReachOfOnly"/>).</summary>
public enum CodeOnlyReach
{
    /// <summary>Not at all: its runner takes no notice of the mark, or has none.</summary>
    None,

    /// <summary>Those of its own file.</summary>
    File,

    /// <summary>Those of every file run with it.</summary>
    Run,
}

/// <summary>
/// The test frameworks an implementation reads tests of: the one vocabulary a test says its own by
/// (<see cref="ExtractTest.Frameworks"/>), and a runner's strategy reads.
/// </summary>
public static class CodeTestFrameworks
{
    /// <summary>xUnit, of .NET.</summary>
    public const string XUnit = "xunit";

    /// <summary>NUnit, of .NET.</summary>
    public const string NUnit = "nunit";

    /// <summary>MSTest, of .NET.</summary>
    public const string MSTest = "mstest";

    /// <summary>GoogleTest, of C++.</summary>
    public const string GoogleTest = "googletest";

    /// <summary>Catch2, of C++.</summary>
    public const string Catch2 = "catch2";

    /// <summary>doctest, of C++.</summary>
    public const string Doctest = "doctest";

    /// <summary>Boost.Test, of C++.</summary>
    public const string Boost = "boost";

    /// <summary>Jest, of JavaScript and TypeScript.</summary>
    public const string Jest = "jest";

    /// <summary>Vitest, of JavaScript and TypeScript.</summary>
    public const string Vitest = "vitest";

    /// <summary>Playwright Test, of JavaScript and TypeScript.</summary>
    public const string Playwright = "playwright";

    /// <summary>Mocha, of JavaScript and TypeScript.</summary>
    public const string Mocha = "mocha";

    /// <summary>Jasmine, of JavaScript and TypeScript.</summary>
    public const string Jasmine = "jasmine";

    /// <summary>Node's own runner, <c>node:test</c>.</summary>
    public const string Node = "node";

    /// <summary>Cypress, of JavaScript and TypeScript.</summary>
    public const string Cypress = "cypress";

    /// <summary>
    /// The configuration files Cypress looks for where its project is, in the order it looks: Cypress 16.5.0's
    /// <c>packages/data-context/src/data/ProjectLifecycleManager.ts</c>, read - it takes the one it finds, and stops a run that
    /// finds more than one with its <c>CONFIG_FILES_LANGUAGE_CONFLICT</c> error. The one list of them, which the codebase graph
    /// looks for above a package and Cypress's shards read.
    /// </summary>
    public static IReadOnlyList<string> CypressConfigurations { get; } =
        ["cypress.config.ts", "cypress.config.mjs", "cypress.config.cjs", "cypress.config.js", "cypress.config.mts", "cypress.config.cts"];

    /// <summary>Dart's <c>package:test</c>, and Flutter's on it.</summary>
    public const string Dart = "dart";

    /// <summary>PHPUnit.</summary>
    public const string PhpUnit = "phpunit";

    /// <summary>Pest, of PHP.</summary>
    public const string Pest = "pest";

    /// <summary>pytest, of Python.</summary>
    public const string Pytest = "pytest";

    /// <summary>Python's own unittest.</summary>
    public const string Unittest = "unittest";

    /// <summary>
    /// How far a test marked to run alone (<see cref="ExtractNode.Only"/>) keeps the others of <paramref name="framework"/>
    /// from running. Measured with Mocha 12.0.3, Jasmine 7.0.0, Playwright 1.56.0, Jest 30.5.2, Vitest 3.0.0 and Node.js
    /// 26.15.1 and Pest 5.3.7, each over two files; Cypress runs each file by itself, and Dart's <c>solo</c> is a file's, by their
    /// documentation. Mocha's <c>--parallel</c> refuses
    /// the mark, and Node.js takes no notice of it but with <c>--test-only</c>, which no shard is given.
    /// </summary>
    /// <param name="framework">One of <see cref="All"/>.</param>
    public static CodeOnlyReach ReachOfOnly(string framework) => framework switch
    {
        Playwright or Mocha or Jasmine or Pest => CodeOnlyReach.Run,
        Jest or Vitest or Cypress or Dart => CodeOnlyReach.File,
        _ => CodeOnlyReach.None,
    };

    /// <summary>
    /// Whether the tests of <paramref name="framework"/> are run by <paramref name="other"/> with its own where a project names that, so
    /// a mark of the other's silences them as well: PHPUnit's classes, by Pest.
    /// </summary>
    /// <param name="framework">One of <see cref="All"/>.</param>
    /// <param name="other">Another.</param>
    public static bool RunsWith(string framework, string other) => (framework, other) is (PhpUnit, Pest);

    /// <summary>
    /// Whether a mark inside a marked group of <paramref name="framework"/> silences the rest of that group; Pest runs every
    /// test of the group all the same, as measured.
    /// </summary>
    /// <param name="framework">One of <see cref="All"/>.</param>
    public static bool NarrowsOnly(string framework) => framework != Pest;

    /// <summary>Every framework a test may say is its own.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        XUnit, NUnit, MSTest, GoogleTest, Catch2, Doctest, Boost, Jest, Vitest, Playwright, Mocha, Jasmine, Node, Cypress, Dart, PhpUnit, Pest, Pytest, Unittest,
    ];

    /// <summary>The frameworks a test written in <paramref name="language"/> may be of, whatever its code names; none where that is not said here, so it may be of any.</summary>
    /// <param name="language">A language, by its implementation's name (<see cref="ICodeGraphExtractor.Language"/>), or one no implementation reads, as its project file's says it (<see cref="ICodeGraphExtractor.UnreadLanguageOf"/>).</param>
    public static IReadOnlyList<string> Of(string language) => language switch
    {
        "csharp" or "razor" or "F#" or "Visual Basic" => [XUnit, NUnit, MSTest],
        "c" or "cpp" => [GoogleTest, Catch2, Doctest, Boost],
        "javascript" or "typescript" or "vue" => [Jest, Vitest, Playwright, Mocha, Jasmine, Node, Cypress],
        "dart" => [Dart],
        "php" => [PhpUnit, Pest],
        "python" => [Pytest, Unittest],
        _ => [],
    };
}

/// <summary>
/// What a language's resolver lacked to bind a project - a tool that is not installed here, one that failed, one that could not
/// be isolated - so nothing says what the project's code names. A lack is of the whole of a language in a project, never of one
/// file or one reference: those are marks (<see cref="CodeGraphResolverMarks"/>), for which no test runs.
/// </summary>
/// <param name="Language">The language, as what is said names it (<see cref="ICodeGraphResolver.Language"/>).</param>
/// <param name="Why">Why, as a sentence with no full stop: what is missing or failed, and what a person does about it - the tool to install, and how a project gets it.</param>
public sealed record ExtractLack(string Language, string Why)
{
    /// <summary>The project, by its file's or folder's path from the tree's root with forward separators; <see langword="null"/> where it is every project of the language.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Project { get; init; }

    /// <summary>
    /// Whether it is of the files of a change as a side of it held them, which the change was compared by, and not of the tree's: its project is bound, and
    /// what of the tree named what the change took away is what is not known (<see cref="GraphBefore.Lacking"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OfASide { get; init; }

    /// <summary>What is lacking it: the language, in its project where it is of one, on a side of the change where it is of one.</summary>
    [JsonIgnore]
    public string Of => (Project is null ? Language : $"{Language} in '{Project}'") + (OfASide ? " on a side of the change" : string.Empty);

    /// <summary>It as a line says it: what is bound to nothing, and why.</summary>
    [JsonIgnore]
    public string Said => $"{Of} is bound to nothing here: {Why}";

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Language) ? "it says its resolver lacked something, and not of which language"
            : string.IsNullOrWhiteSpace(Why) ? "it says its resolver lacked something, and not what"
            : Project is { } project && string.IsNullOrWhiteSpace(project) ? "it says its resolver lacked something for a project that is empty"
            : null;
}
