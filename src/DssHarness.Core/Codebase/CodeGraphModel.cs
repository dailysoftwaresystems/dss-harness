using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The kinds of node a codebase graph holds: the one vocabulary every implementation of <see cref="ICodeGraphExtractor"/>
/// answers in, and every record and answer is read by.
/// </summary>
public static class CodeNodeKinds
{
    /// <summary>A file the tree lists, whatever reads it. Made by the core for every file it keeps, never by an implementation.</summary>
    public const string File = "file";

    /// <summary>A project file that names others: a <c>.csproj</c>, a <c>.slnx</c>, a Dart package's <c>pubspec.yaml</c>, a Node package's <c>package.json</c>, a <c>tsconfig.json</c>, a Composer package's <c>composer.json</c>.</summary>
    public const string Project = "project";

    /// <summary>A namespace of a language that has them.</summary>
    public const string Namespace = "namespace";

    /// <summary>A declared type.</summary>
    public const string Type = "type";

    /// <summary>A declaration inside a type, or a function at file or namespace scope.</summary>
    public const string Member = "member";

    /// <summary>A Markdown heading and the lines under it, so one section can be served alone.</summary>
    public const string Section = "section";

    /// <summary>
    /// A set of files something reads at once - every file of a folder, every file a pattern names
    /// (<see cref="CodeFileSet"/>): made when linking, never by an implementation, so what reads a thousand files is one
    /// edge and not a thousand. Which files are in it is never kept: it is asked of it by a file's names, so a file added
    /// later is in it, and one taken away is told by its name to have been.
    /// </summary>
    public const string Files = "files";

    /// <summary>
    /// The declarations one reference, or one key of data, may be, where the linker is left with several: what a reference
    /// of one kind names when it is any of them (<see cref="CodeCandidateSet"/>). Made when linking, never by an
    /// implementation, so a name many declarations share is one node and its references each one edge to it - one edge from
    /// it to each of them, of the kind of those into it - and the graph grows with its references and what they may be,
    /// never with the two multiplied.
    /// </summary>
    public const string Candidates = "candidates";

    /// <summary>
    /// A declaration only generated code declares - a type or a member no file of the graph holds - that something names, or
    /// whose code runs or names code of the repository: by the one id its resolver names it by wherever it is named
    /// (<see cref="CodeGraphGeneratedMember"/>). A reference to one, in whichever project, is one edge to the node; what its own
    /// code names is one edge from it each - to a node of the repository's, or to another such declaration - said by the own code
    /// of the project that declares it alone, once a build (<see cref="ExtractBuilt.Edges"/>); and what answers or overrides
    /// it, one edge from it, said by the file that declares that. So what a reference reaches through such code is what a walk
    /// goes to through its node, never held at the reference; a member that comes to answer one joins
    /// every call of it already linked; and the graph grows with what names it and what it names, never with the two multiplied.
    /// Made when linking, never by an implementation, while an edge names it. One more node is of this kind and is no declaration: a
    /// type's initialization (<see cref="CodeGraphGeneratedMember.Initialization"/>), a written type's too, which an answer goes through
    /// and never shows.
    /// </summary>
    public const string Generated = "generated";

    /// <summary>
    /// The kinds that are declarations - a type, a member, a section of a document - rather than a file, a project or a
    /// namespace, whose lines hold others': what a change is told by, and what a context pack seeds from a file.
    /// </summary>
    public static IReadOnlyList<string> Declarations { get; } = [Type, Member, Section];

    /// <summary>Every kind an implementation may give a node of its extract: all but <see cref="File"/>, <see cref="Files"/>, <see cref="Candidates"/> and <see cref="Generated"/>, which are the core's.</summary>
    public static IReadOnlyList<string> Extracted { get; } = [Project, Namespace, Type, Member, Section];
}

/// <summary>The kinds of directed edge a codebase graph holds, each read from the structure, a reference or derived when linking.</summary>
public static class CodeEdgeKinds
{
    /// <summary>A file, project, namespace or type to what is declared inside it.</summary>
    public const string Contains = "contains";

    /// <summary>A file to a namespace or a file it imports.</summary>
    public const string Imports = "imports";

    /// <summary>A type to its base type.</summary>
    public const string Inherits = "inherits";

    /// <summary>A type to an interface it implements.</summary>
    public const string Implements = "implements";

    /// <summary>A type to a mixin it takes.</summary>
    public const string MixesIn = "mixesIn";

    /// <summary>A member to the member of a base type it overrides.</summary>
    public const string Overrides = "overrides";

    /// <summary>A member to a member it calls.</summary>
    public const string Calls = "calls";

    /// <summary>An interface's member to each member that implements it, and a base's or a mixin's to the one that stands in its place for a type that takes both: derived when linking.</summary>
    public const string Dispatches = "dispatches";

    /// <summary>A member to a type it makes: a call that names a type.</summary>
    public const string Instantiates = "instantiates";

    /// <summary>A member or a type to a type it names.</summary>
    public const string References = "references";

    /// <summary>
    /// A declaration to what it reads, writes or names without calling it: a field, a property, a constant or an enum
    /// member; a style rule a page's markup names; a configuration key a project's
    /// <c>$(Name)</c> names, and one the keys' join gives the member of the type its reader binds its document to. Of a
    /// project, whatever its own code reaches, its calls among it (<see cref="FileExtract.SaidEdges"/>).
    /// </summary>
    public const string Uses = "uses";

    /// <summary>
    /// A declaration to what a <c>nameof</c> of its code names: a text the compiler writes there, so an answer shows it and it
    /// is no use of what it names - it runs none of it, and no test is chosen by it.
    /// </summary>
    public const string Spells = "spells";

    /// <summary>
    /// One part of a declaration to another: a XAML view and the C# type its <c>x:Class</c> names - derived when linking, never asked for by an extract.
    /// </summary>
    public const string PartOf = "partOf";

    /// <summary>A declaration with no body to the one with a body and the same qualified name: derived when linking.</summary>
    public const string Declares = "declares";

    /// <summary>A test to a member it calls directly: derived when linking.</summary>
    public const string Tests = "tests";

    /// <summary>A project to a project it names.</summary>
    public const string ProjectReference = "projectReference";

    /// <summary>
    /// A declaration - or a file, for what it reads outside every declaration - to a file or a set of files
    /// (<see cref="CodeNodeKinds.Files"/>) it names: by a path, a folder, a pattern, or the name a project embeds the file
    /// by - derived when linking from the strings and the paths its extract keeps (<see cref="ExtractPath"/>), never asked
    /// for by an extract.
    /// </summary>
    public const string Reads = "reads";

    /// <summary>
    /// A project to a file or a set of files (<see cref="CodeNodeKinds.Files"/>) it takes in: what it embeds, copies,
    /// packs, or takes from elsewhere - derived when linking from what its extract says (<see cref="ExtractItem"/>).
    /// </summary>
    public const string Includes = "includes";

    /// <summary>The kinds an implementation's references may ask for: what a reference to resolve can be, before linking makes it an edge.</summary>
    public static IReadOnlyList<string> Referenced { get; } = [Inherits, Implements, MixesIn, Overrides, Calls, Instantiates, References, Uses, Spells, ProjectReference];

    /// <summary>Every kind an edge of a graph may be, with what it means as help says it: the one list of both.</summary>
    public static IReadOnlyList<(string Kind, string Meaning)> Described { get; } =
    [
        (Contains, "a file, project, namespace or type to what is declared inside it"),
        (Imports, "a file to a namespace or a file it imports"),
        (Inherits, "a type to its base type"),
        (Implements, "a type to an interface it implements"),
        (MixesIn, "a type to a mixin it takes"),
        (Overrides, "a member to the base type's member it overrides"),
        (Calls, "a member to a member it calls"),
        (Dispatches, "an interface's member, or one a type's mixins give or stand in the place of, to each member that answers it for a type"),
        (Instantiates, "a member to a type it makes"),
        (References, "a member or a type to a type it names"),
        (Uses, "a declaration to what it reads, writes or names without calling it: a member, a style rule its markup names, a configuration key its code names"),
        (Spells, "a declaration to what a nameof of its code names, which runs none of it"),
        (PartOf, "one part of a declaration to another: a view and the type its x:Class names"),
        (Declares, "a declaration with no body to the one with a body"),
        (Tests, "a test to a member it calls directly"),
        (ProjectReference, "a project to a project it names"),
        (Reads, "a declaration or a file to a file it names by a path or by the name a project embeds it by, or to a set of files it names by a folder or a pattern"),
        (Includes, "a project to a file or a set of files it embeds, copies, packs or takes from elsewhere"),
    ];

    /// <summary>Every kind an edge of a graph may be.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Described.Select(described => described.Kind)];

    /// <summary>
    /// Whether an edge of <paramref name="kind"/> is recall, never a doubt - a use, and a file read by a name that may be
    /// several files': what it reaches, or fails to, and how sure it is say nothing of how sure the graph is of what it
    /// declares, so no count of a node's or a file's unsureness, and no answer's, is read from it. The one owner of that
    /// rule, which the linker, the queries and the <c>graph</c> tool ask.
    /// </summary>
    /// <param name="kind">An edge's kind.</param>
    public static bool Recall(string kind) => kind is Uses or Spells or Reads;
}

/// <summary>
/// The kinds within a kind the core reads. Those of the nodes of data files and style sheets - a configuration key, an
/// element, each node a style sheet declares - no reference reaches by its name alone (<see cref="IsData"/>): only one whose qualifier
/// says it names one (<see cref="ReachedBy"/>), a use through an import's prefix, which names what the file it imports
/// declares, and a use an import binds by a name the file exports the node by - a CSS module's class.
/// Every kind a style sheet's node is of is one of these, spelt so no code's kind is, so a name code writes - a PHP
/// <c>$radius</c>, a C# <c>Button()</c> - reaches none of them. Every other kind within a kind is its implementation's
/// to name freely.
/// </summary>
public static class CodeSubKinds
{
    /// <summary>
    /// A configuration key - JSON's and YAML's, a <c>.resx</c>'s <c>data</c>, a <c>.props</c> file's property - named by
    /// its path: reached by a key qualifier, an MSBuild project's <c>$(Name)</c>, and joined by the keys' join to the
    /// member of the type its reader binds its document to.
    /// </summary>
    public const string Key = "key";

    /// <summary>An element of an XML file named by an id-like attribute: data, which no reference reaches by its name alone.</summary>
    public const string Element = "element";

    /// <summary>
    /// A style sheet's rule - a selector's simple part, <c>.btn</c>, <c>#main</c>, an element, or a suffix a <c>&amp;</c>
    /// writes onto several selectors (<c>&amp;-x</c>, <see cref="ExtractNode.SuffixOf"/>) standing for each name it writes:
    /// reached by a selector - markup's <c>class</c> and <c>id</c>, a sheet's <c>@extend</c>, <c>@apply</c> and
    /// <c>composes</c> - that names it, or one of those names.
    /// </summary>
    public const string Rule = "rule";

    /// <summary>A style sheet's <c>@keyframes</c>, by its animation's name: reached by an animation that names it.</summary>
    public const string Keyframes = "keyframes";

    /// <summary>A Sass <c>@mixin</c>: reached by an <c>@include</c> of it.</summary>
    public const string StyleMixin = "style-mixin";

    /// <summary>
    /// A Sass <c>@function</c>, or CSS's own custom one (<c>@function --x</c>): reached by a value's call of it - its name
    /// before its parenthesis, <c>rem(2px)</c> - and through a module's namespace, <c>m.rem(2px)</c>.
    /// </summary>
    public const string StyleFunction = "style-function";

    /// <summary>
    /// A style sheet's <c>@font-face</c>, by the family it names, its ASCII letters in lower case as CSS matches a family's
    /// name: reached by a <c>font-family</c> or a <c>font</c> that names the family.
    /// </summary>
    public const string FontFace = "font-face";

    /// <summary>
    /// A style sheet's variable - a custom property (<c>--x</c>, an <c>@property</c>'s among them), a Sass variable
    /// (<c>$x</c>), a Less variable or detached ruleset (<c>@x</c>): reached by a value that names it.
    /// </summary>
    public const string StyleVariable = "style-variable";

    /// <summary>
    /// A style sheet's top, <c>(sheet)</c>: what it does outside every node it declares - a top-level <c>@include</c>, a
    /// flow control's head, a rule of no parts - the node those references are made from, as a script's module node is;
    /// reached by no name.
    /// </summary>
    public const string Sheet = "sheet";

    /// <summary>
    /// A fixture a test framework provides a test's parameter by - pytest's, a function a test is given by its parameter's
    /// name (<c>@pytest.fixture</c>, a conftest.py's among them): reached by a fixture qualifier
    /// (<see cref="CodeQualifierKinds.Fixture"/>), the parameter's name, and by a call that writes its name as any function is.
    /// </summary>
    public const string Fixture = "fixture";

    /// <summary>
    /// A project that only names the projects built together - a <c>.slnx</c> solution: what builds each of them, and is
    /// built on none of them, so a change of it is a change of every project it names, and a change of one of them none of it.
    /// </summary>
    public const string Solution = "solution";

    /// <summary>
    /// A type's constructor: what makes a value of its type, reached by a new of the type, never a member of a value - so no
    /// call made on a value reaches it by its name.
    /// </summary>
    public const string Constructor = "constructor";

    /// <summary>
    /// A lambda given a call, or a local function: code that runs where what holds it invokes it, never where it is made -
    /// a node of its own inside the one whose code makes it.
    /// </summary>
    public const string Delegate = "delegate";

    /// <summary>A member a value is kept in, as the readers of the languages that declare one name it: read and written as its object's cell.</summary>
    public const string Field = "field";

    /// <summary>A member a value is read and written through, as C#, PHP and TypeScript's readers name it: its object's cell where no code of its own runs.</summary>
    public const string Property = "property";

    /// <summary>C#'s event: a member handlers are stored in; what a handler runs is reached from the member that writes it, never from a raise of the event.</summary>
    public const string Event = "event";

    /// <summary>Whether <paramref name="subKind"/> is a data file's or a style sheet's, which no reference reaches by its name alone.</summary>
    /// <param name="subKind">A node's kind within its kind, or <see langword="null"/>.</param>
    public static bool IsData(string? subKind) => subKind is Key or Element or Rule or Keyframes or StyleMixin or StyleFunction or FontFace or StyleVariable or Sheet;

    /// <summary>
    /// The kind within a kind a reference of the qualifier <paramref name="qualifier"/> reaches alone: a fixture for a
    /// fixture qualifier, a rule for a selector, a key for a key qualifier, and for each qualifier a style sheet writes where
    /// its syntax says what a name names - a variable, a mixin, a function, an animation's keyframes, a font's face - that
    /// kind; <see langword="null"/> for every other, which reaches no node of data by its name alone.
    /// </summary>
    /// <param name="qualifier">The kind of a reference's qualifier (<see cref="CodeQualifierKinds"/>), or <see langword="null"/>.</param>
    public static string? ReachedBy(string? qualifier) => qualifier switch
    {
        CodeQualifierKinds.Fixture => Fixture,
        CodeQualifierKinds.Selector => Rule,
        CodeQualifierKinds.Key => Key,
        CodeQualifierKinds.StyleVariable => StyleVariable,
        CodeQualifierKinds.StyleMixin => StyleMixin,
        CodeQualifierKinds.StyleFunction => StyleFunction,
        CodeQualifierKinds.Keyframes => Keyframes,
        CodeQualifierKinds.FontFace => FontFace,
        _ => null,
    };
}

/// <summary>The modifiers the core itself reads (<see cref="ExtractNode.Modifiers"/>); every other is its implementation's to name freely.</summary>
public static class CodeModifiers
{
    /// <summary>
    /// The modifier a member's own code says it is its type's own and no instance's by, as the readers of the languages that
    /// write it name it: JavaScript's and TypeScript's - a class's <c>static</c> members, and Backbone's second object -
    /// Dart's, PHP's, C#'s, and C's and C++'s, whose <c>static</c> a function or variable outside any type carries too, no
    /// type's member to be its own. Python's reader writes none - its <c>@staticmethod</c> is read as a call that takes no
    /// receiver - and a chain never reaches a Python member through it: a chain is read so for what an extension extends,
    /// and only C#, Dart and JavaScript declare extensions, or for the receivers a value's chain gives an extension of
    /// those languages, which no Python member is the type of. Code that binds a value's members as C# does
    /// (<see cref="FileExtract.InstancesByValueAt"/>) reaches none of these through a value of no known type by its name alone.
    /// </summary>
    public const string Static = "static";

    /// <summary>
    /// The modifier a constant's own code says the same by, as C#'s, Dart's and PHP's readers name it: it is its type's and
    /// no value's, whether or not it says <see cref="Static"/> too.
    /// </summary>
    public const string Constant = "const";

    /// <summary>
    /// The modifier a member's own code says nothing outside its type calls it by, as C#, PHP and TypeScript write it and
    /// their readers name it: code outside the tree, which may call any other member of a type handed to it, calls none of
    /// these; and code that binds a value's members as C# does (<see cref="FileExtract.InstancesByValueAt"/>) reaches one
    /// through a value of no known type by its name alone only from code written in its type.
    /// </summary>
    public const string Private = "private";

    /// <summary>
    /// The modifier a member's own code says it answers for a member of a type its own is built on by, as C# and TypeScript
    /// write it and their readers name it: a value of that type - one none of the repository's files declares among them - may
    /// be of this member's type, which then answers.
    /// </summary>
    public const string Override = "override";

    /// <summary>
    /// The modifier a type's own code says it is declared in parts by, as C# writes it and its reader names it: a part a
    /// generator writes, which no file of the tree holds, may declare what a value of it holds.
    /// </summary>
    public const string Partial = "partial";
}

/// <summary>How sure an edge is of its target.</summary>
public static class CodeConfidences
{
    /// <summary>The target is known from the code itself: a qualifier, or the scopes the reference is written in.</summary>
    public const string Exact = "exact";

    /// <summary>One declaration the reference can see has that name and arity.</summary>
    public const string Unique = "unique";

    /// <summary>
    /// Two or more declarations have that name and arity: an edge to each, none picked and none dropped, however many
    /// they are. The keys' join is candidates where a key's path names several members of the type its document is bound
    /// to, and a string an assembly's metadata key is named by is joined to it at candidates, for nothing else says the
    /// string reads it.
    /// </summary>
    public const string Candidates = "candidates";

    /// <summary>
    /// What the code names where the reader could not bind it - a member of a value whose type it cannot tell, a name no
    /// scope or import of the code declares, a file named from a root known only as the code runs: each declaration of the
    /// repository it may name, a doubt at the site and no link: an answer shows it, and nothing a change affects is reached
    /// by it (<see cref="CodebaseAffected"/>).
    /// </summary>
    public const string Doubted = "doubted";

    /// <summary>Every confidence an edge may carry, the surest first.</summary>
    public static IReadOnlyList<string> All { get; } = [Exact, Unique, Candidates, Doubted];

    /// <summary>Whether an edge of <paramref name="confidence"/> may be of another declaration than the one meant: candidates, or doubted.</summary>
    /// <param name="confidence">One of <see cref="All"/>.</param>
    public static bool Unsure(string confidence) => confidence is Candidates or Doubted;

    /// <summary>The less sure of <paramref name="one"/> and <paramref name="other"/>: how sure a way of several edges is.</summary>
    /// <param name="one">One confidence of <see cref="All"/>.</param>
    /// <param name="other">Another.</param>
    public static string Weaker(string one, string other) => Rank(one) >= Rank(other) ? one : other;

    /// <summary>The surer of <paramref name="one"/> and <paramref name="other"/>: how sure an edge found two ways is.</summary>
    /// <param name="one">One confidence of <see cref="All"/>.</param>
    /// <param name="other">Another.</param>
    public static string Surer(string one, string other) => Rank(one) <= Rank(other) ? one : other;

    /// <summary>The place of <paramref name="confidence"/> in <see cref="All"/>, the surest first: what every comparison of confidences is by.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="confidence"/> is none of <see cref="All"/>.</exception>
    internal static int Rank(string confidence)
    {
        for (var at = 0; at < All.Count; at++)
        {
            if (All[at] == confidence)
            {
                return at;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "Not a confidence an edge of the graph carries.");
    }
}

/// <summary>What became of a file the graph keeps: the one list of the states a file node and the manifest hold.</summary>
public static class CodeFileStates
{
    /// <summary>Read by an implementation of a language.</summary>
    public const string Parsed = "parsed";

    /// <summary>Read by an implementation that outlines its file (<see cref="ICodeGraphExtractor.Outlines"/>).</summary>
    public const string Outlined = "outlined";

    /// <summary>Read by the fallback alone: decoded and counted whole like any file read, and holding no declaration.</summary>
    public const string Listed = "listed";

    /// <summary>
    /// Generated code, under <c>codebaseGraph.generated: exclude</c>: read, its extract kept, and its declarations left out
    /// of the link, so a change of the shape alone reads nothing again.
    /// </summary>
    public const string Generated = "generated";

    /// <summary>A NUL in its first bytes, or a Git LFS pointer.</summary>
    public const string Binary = "binary";

    /// <summary>
    /// Retired: what an earlier build of this tool held a file larger than its <c>codebaseGraph.maxFileBytes</c> in, unread.
    /// No file is held in it now - every file claimed is read whole, whatever its size - and a view that still holds one says
    /// so once, at the sync that reads it.
    /// </summary>
    public const string TooLarge = "tooLarge";

    /// <summary>
    /// Not read, with why: neither UTF-8 nor UTF-16 by its mark; named in no UTF-8, or by a name no record can hold; gone,
    /// or changed, between its listing and the listing after its read; an I/O error; a content test that threw; or an
    /// implementation that threw on it or answered no sound extract - a defect of that implementation, which
    /// <c>failOn: incomplete</c> fails on too.
    /// </summary>
    public const string Unreadable = "unreadable";

    /// <summary>The implementations that claim it said yes several times, or none did.</summary>
    public const string Ambiguous = "ambiguous";

    /// <summary>A link git records as one, or a path a link lies along on disk, a directory junction among them: listed, and not followed.</summary>
    public const string Link = "link";

    /// <summary>A submodule: listed, and not entered.</summary>
    public const string Submodule = "submodule";

    /// <summary>Whether the graph holds the declarations of a file in <paramref name="state"/> and links them: one read, and not kept out as generated. The one owner of which states do.</summary>
    /// <param name="state">A file's state, one of these.</param>
    public static bool Declares(string? state) => state is Parsed or Outlined or Listed;

    /// <summary>
    /// Whether a file in <paramref name="state"/> was given to no implementation, though one may read it: one the graph could
    /// not read, one whose claimants each said it is theirs or none did, and one an earlier build held unread for its size -
    /// what it holds is untold, never nothing. The one owner of which states are so.
    /// </summary>
    /// <param name="state">A file's state, one of these.</param>
    public static bool Untold(string? state) => state is Unreadable or Ambiguous or TooLarge;

    /// <summary>The states whose file was read and given to an implementation, so its extract is kept.</summary>
    public static IReadOnlyList<string> Extracted { get; } = [Parsed, Outlined, Listed, Generated];

    /// <summary>Every state a file may be in.</summary>
    public static IReadOnlyList<string> All { get; } = [Parsed, Outlined, Listed, Generated, Binary, TooLarge, Unreadable, Ambiguous, Link, Submodule];
}

/// <summary>The handles and digests of a graph: the one place each is computed.</summary>
public static class CodeGraphIds
{
    /// <summary>The length of a handle where no other in its view begins alike.</summary>
    public const int HandleLength = 6;

    /// <summary>
    /// How many characters of a node's digest its hash is (<see cref="HashOf"/>): what an answer names a node's lines by,
    /// what an edit is given back, and what an edit's written lines are kept as.
    /// </summary>
    public const int HashLength = 8;

    /// <summary>
    /// A node's hash: the first <see cref="HashLength"/> characters of <paramref name="digest"/>, the digest of its lines
    /// (<see cref="Digest(IReadOnlyList{string}, int, int)"/>) - the one place a hash is cut from a digest.
    /// </summary>
    /// <param name="digest">The digest of the node's lines.</param>
    public static string HashOf(string digest)
    {
        ArgumentNullException.ThrowIfNull(digest);

        return digest[..HashLength];
    }

    /// <summary>
    /// The hash of line <paramref name="line"/> of <paramref name="lines"/> alone, as a node's of that one line is
    /// (<see cref="HashOf"/> of <see cref="Digest(IReadOnlyList{string}, int, int)"/>): what an edit's written lines are each
    /// kept by (<see cref="LineHashes"/>), and what a file's lines are matched to them by.
    /// </summary>
    /// <param name="lines">The file's lines, without their endings.</param>
    /// <param name="line">The line, from 1.</param>
    public static string LineHashOf(IReadOnlyList<string> lines, int line) => HashOf(Digest(lines, line, line));

    /// <summary>
    /// The hash of each line from <paramref name="start"/> to <paramref name="end"/> of <paramref name="lines"/>
    /// (<see cref="LineHashOf"/>), one after another in their order, <see cref="HashLength"/> characters each: what an edit's
    /// written lines are kept by beside their hash, so a later read finds them in time linear in the file and in them.
    /// </summary>
    /// <param name="lines">The file's lines, without their endings.</param>
    /// <param name="start">The first line, from 1.</param>
    /// <param name="end">The last line, inclusive.</param>
    public static string LineHashes(IReadOnlyList<string> lines, int start, int end)
        => string.Concat(Enumerable.Range(start, end - start + 1).Select(line => LineHashOf(lines, line)));

    /// <summary>The longest path any system opens, in characters, which is Windows': text that is longer names no file.</summary>
    public const int LongestPath = 32_767;

    /// <summary>
    /// <paramref name="written"/> - a path the code of a language the graph reads writes, or one an asker of the graph
    /// gives - with each backslash written <c>/</c>: either slash parts its names on every system. Every language the
    /// graph reads - C and C++, JavaScript and TypeScript, PHP, Python, C#, and the manifests and configurations beside
    /// them - is read with a backslash a separator on Windows, where the tree may be built, and the graph of a tree is one,
    /// whichever system reads it. The one owner of that reading; MSBuild's text is <see cref="Build.MSBuildPaths"/>'s.
    /// </summary>
    /// <param name="written">The path, as the code or the asker writes it; <see langword="null"/> where there is none.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(written))]
    public static string? Slashed(string? written) => written?.Replace('\\', '/');

    /// <summary>The id of the file node of <paramref name="path"/>: what every file of a graph is named by.</summary>
    /// <param name="path">The file's path, relative to the tree's root with forward separators.</param>
    public static string FileId(string path) => $"{CodeNodeKinds.File}:{path}";

    /// <summary>The path of the file the id <paramref name="id"/> names (<see cref="FileId"/>); <see langword="null"/> where it is no file's.</summary>
    /// <param name="id">A node's id.</param>
    public static string? PathOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return id.StartsWith(CodeNodeKinds.File + ":", StringComparison.Ordinal) ? id[(CodeNodeKinds.File.Length + 1)..] : null;
    }

    /// <summary>
    /// What the id <paramref name="id"/> begins with before its first colon: the language of a node an implementation read,
    /// <c>file</c> of a file's (<see cref="FileId"/>), the kind of a set's - the whole id where it holds no colon. What a
    /// language's part of a graph counts its nodes by (<see cref="CodebaseGraphLanguage.Nodes"/>).
    /// </summary>
    /// <param name="id">A node's id.</param>
    public static string Scheme(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return id.IndexOf(':', StringComparison.Ordinal) is var colon and >= 0 ? id[..colon] : id;
    }

    /// <summary>The name of the file <paramref name="path"/> names: its last part, which an exact claim and an import by a path's ending read.</summary>
    /// <param name="path">A path, relative to the tree's root with forward separators.</param>
    public static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>The directory <paramref name="path"/> stands in, relative to the tree's root - empty for the root itself.</summary>
    /// <param name="path">A file's or a directory's path, relative to the tree's root with forward separators.</param>
    public static string DirectoryOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : string.Empty;
    }

    /// <summary>The path <paramref name="relative"/> names in <paramref name="directory"/>, as written: <paramref name="relative"/> itself where that is the tree's root.</summary>
    /// <param name="directory">A directory, relative to the tree's root with forward separators; empty for the root.</param>
    /// <param name="relative">A path relative to it.</param>
    public static string In(string directory, string relative) => directory.Length == 0 ? relative : $"{directory}/{relative}";

    /// <summary>
    /// The path <paramref name="relative"/> names beside the file <paramref name="path"/> - in its directory, with its
    /// <c>.</c> and <c>..</c> taken out - as an import by a relative path and an address root name one; <see langword="null"/>
    /// where it climbs out of the tree.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree's root with forward separators.</param>
    /// <param name="relative">A path relative to that file's directory.</param>
    public static string? Beside(string path, string relative)
        => Normalize(In(DirectoryOf(path), relative));

    /// <summary><paramref name="path"/> with its <c>.</c> and <c>..</c> taken out; <see langword="null"/> where it climbs out of the tree.</summary>
    /// <param name="path">A path relative to the tree's root, with either separator.</param>
    public static string? Normalize(string path) => Parts(path, climbs: false) is { } parts ? string.Join('/', parts) : null;

    /// <summary>
    /// <paramref name="path"/>, relative to a directory, with its <c>.</c> and <c>..</c> taken out and forward separators -
    /// a <c>..</c> kept only where it climbs above that directory - and <c>.</c> where nothing is left: a path as a
    /// project file's extract writes one relative to its own directory.
    /// </summary>
    /// <param name="path">A path relative to a directory, with either separator.</param>
    public static string Clean(string path) => Parts(path, climbs: true) is { Count: > 0 } parts ? string.Join('/', parts) : ".";

    /// <summary>The parts of <paramref name="path"/> once its <c>.</c> and <c>..</c> are taken out; <see langword="null"/> where it climbs above where it begins and <paramref name="climbs"/> does not keep that.</summary>
    private static List<string>? Parts(string path, bool climbs)
    {
        var parts = new List<string>();

        foreach (var part in Slashed(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count == 0 || parts[^1] == "..")
                {
                    if (!climbs)
                    {
                        return null;
                    }

                    parts.Add(part);
                    continue;
                }

                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return parts;
    }

    /// <summary>
    /// Each of <paramref name="ids"/>'s handle: the first <see cref="HandleLength"/> hexadecimal characters of its
    /// SHA-256, lengthened, for every id that shares them, until no two of the given ids share one.
    /// </summary>
    /// <param name="ids">The ids of one view, each once.</param>
    public static IReadOnlyDictionary<string, string> Handles(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        var hashes = ids.Distinct(StringComparer.Ordinal).ToDictionary(id => id, FileContentHash.OfText, StringComparer.Ordinal);
        var handles = new Dictionary<string, string>(StringComparer.Ordinal);
        var length = HandleLength;
        var left = hashes.Keys.ToList();

        while (left.Count > 0)
        {
            var clashing = new List<string>();

            foreach (var group in left.GroupBy(id => hashes[id][..length], StringComparer.Ordinal))
            {
                if (group.Count() == 1 || length == hashes[group.First()].Length)
                {
                    foreach (var id in group)
                    {
                        handles[id] = group.Key;
                    }
                }
                else
                {
                    clashing.AddRange(group);
                }
            }

            left = clashing;
            length++;
        }

        return handles;
    }

    /// <summary>
    /// The digest of the lines <paramref name="start"/> to <paramref name="end"/> of <paramref name="lines"/>: the SHA-256
    /// of those lines joined by a line feed, so a file whose line endings changed and nothing else keeps every digest.
    /// What a node's <c>digest</c> is, and what a body read fresh is checked against.
    /// </summary>
    /// <param name="lines">The file's lines, without their endings.</param>
    /// <param name="start">The first line, from 1.</param>
    /// <param name="end">The last line, inclusive.</param>
    public static string Digest(IReadOnlyList<string> lines, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfLessThan(start, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, lines.Count);

        return FileContentHash.Of(into =>
        {
            var joined = new JoinedLines(into);

            for (var at = start - 1; at < end; at++)
            {
                joined.Line();
                joined.Write(lines[at]);
            }

            joined.End();
        });
    }

    /// <summary>
    /// The digest of the lines <paramref name="start"/> to <paramref name="end"/> of <paramref name="text"/>, as
    /// <see cref="Digest(IReadOnlyList{string}, int, int)"/> gives of its lines: each line's characters read by position a
    /// piece at a time and taken into the hash as they are read, so neither a line nor the lines together is ever one
    /// string - a node over a whole file of any size is digested in the memory of a piece.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="start">The first line, from 1.</param>
    /// <param name="end">The last line, inclusive.</param>
    public static string Digest(CodeText text, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.LineIndex;
        ArgumentOutOfRangeException.ThrowIfLessThan(start, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, lines.Count);

        return FileContentHash.Of(into =>
        {
            var joined = new JoinedLines(into);
            var piece = new char[DigestPiece];

            for (var line = start; line <= end; line++)
            {
                joined.Line();
                var (from, to) = lines.Span(text, line);

                for (var at = from; at < to;)
                {
                    var count = (int)Math.Min(piece.Length, to - at);
                    text.CopyTo(at, piece.AsSpan(0, count));
                    joined.Write(piece.AsSpan(0, count));
                    at += count;
                }
            }

            joined.End();
        });
    }

    /// <summary>How many characters of a line <see cref="Digest(CodeText, int, int)"/> reads at a time.</summary>
    private const int DigestPiece = 4096;

    /// <summary>
    /// Lines written into a stream as the UTF-8 bytes of their join by a line feed - what a digest hashes - through one
    /// encoder, so a line given in pieces is written as it would be whole and the bytes are those of the joined string's.
    /// </summary>
    private sealed class JoinedLines(Stream into)
    {
        private readonly Encoder _encoder = Encoding.UTF8.GetEncoder();
        private readonly byte[] _bytes = new byte[16 * 1024];
        private bool _begun;

        /// <summary>A line begins: the line feed that parts it from the one before, where there is one.</summary>
        public void Line()
        {
            if (_begun)
            {
                Write("\n");
            }

            _begun = true;
        }

        /// <summary>Characters of the line, in order.</summary>
        public void Write(ReadOnlySpan<char> characters) => Encode(characters, flush: false);

        /// <summary>The lines end: what the encoder holds is written.</summary>
        public void End() => Encode([], flush: true);

        private void Encode(ReadOnlySpan<char> characters, bool flush)
        {
            while (true)
            {
                _encoder.Convert(characters, _bytes, flush, out var used, out var written, out var completed);
                into.Write(_bytes, 0, written);
                characters = characters[used..];

                if (characters.IsEmpty && (!flush || completed))
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// The name, under a graph's <c>extracts</c> directory and with forward separators, of the extract of the file at
    /// <paramref name="path"/> whose content is <paramref name="blob"/>, made by <paramref name="language"/> at
    /// <paramref name="version"/>: <c>&lt;ab&gt;/&lt;blob&gt;-&lt;path&gt;.&lt;language&gt;-&lt;version&gt;.json.gz</c>, <c>ab</c> the blob's first
    /// two characters and the path's part its whole SHA-256 - an implementation's answer may read the path, so a file's
    /// extract is its path's, and two paths of one blob never share an extract, however many files a tree holds. Every name
    /// is of one length for a blob, a language and a version, whatever the path. A file read with settings a
    /// configuration above it gives (<see cref="CodeGraphSettings"/>) has their digest hashed with its path: an extract is of
    /// the settings it was read with too, and one read with others is another, of the same length.
    /// </summary>
    /// <param name="blob">The blob id git gives the file's content.</param>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="language">The implementation that made it.</param>
    /// <param name="version">Its version.</param>
    /// <param name="settings">The digest of the settings it was read with (<see cref="GivenSettings.Digest"/>); <see langword="null"/> where it was read with none.</param>
    public static string ExtractName(string blob, string path, string language, int version, string? settings = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blob);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        var read = settings is null ? path : $"{path}\n{settings}";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{blob[..2]}/{blob}-{FileContentHash.OfText(read)}.{language}-{version}{OrchestratorLayout.GraphExtractExtension}");
    }
}
