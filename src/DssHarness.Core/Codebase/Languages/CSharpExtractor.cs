using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using DssHarness.Core.Hosts;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Walks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// C#, through the compiler's own parser: Roslyn's syntax tree of a file - its syntax alone, with no compilation, no
/// references and no restore, so nothing of a repository is built to graph it - gives every namespace, type and member
/// with its lines, signature and summary; the usings, as imports; base lists, overrides and what attributes say
/// (<see cref="CSharpMarks"/>); each call, creation and type a member names, with what its receiver is where the file
/// says; and its strings and the paths it makes of them (<see cref="CSharpPaths"/>). A file that does not compile is read
/// as far as it parses.
/// </summary>
/// <remarks>
/// <para>
/// A node's id is its qualified name - a generic type's or method's with a backtick and its count of type parameters -
/// and a callable's parameter types, under the unit its compilation builds where a compiler binds its file
/// (<see cref="CSharpIds"/>) - its assembly, and its project where two of the repository's projects build one assembly
/// name (<see cref="CSharpUnits"/>): <c>csharp:/Shop/A.B.Box`1.Put(T,int)</c>, <c>csharp:/Api?orders/Api/Api.csproj?/Api.Handler</c>,
/// so two declarations of one full name in two units are two nodes; a namespace's, and what a file no compiler binds declares, by its name alone:
/// <c>csharp:A.B</c>. An extension block's member is named with the block's receiver, and the statements at a file's top
/// with the file's path, since several programs of one repository have them, as a file-local type and what it declares
/// are, since several files may each have one alike. A partial type's parts in several files of one assembly share one
/// id, so the graph holds it once, and two parts of one type, or two blocks of one
/// namespace, in one file are one node over the lines from the first to the last. Namespaces and types are open scopes,
/// since a namespace and a partial type are declared in many files; a file-local type's is closed, its file's alone. A
/// record's positional parameters are its properties.
/// </para>
/// <para>
/// A call is a reference by its name and number of arguments, qualified by its receiver: <c>this</c>, <c>base</c>, the
/// type a variable, parameter, field or property of the file is declared with, or a type made or cast, as a type
/// qualifier; a name the code writes that begins with a capital letter as a type's or a namespace's does, as a named one,
/// which a value nearer may be - else a value whose type the file does not say, by the name it is written as where it
/// is one: the linker finds the member it is, and the call through that member's type, or by its name alone - an
/// instance's member alone (<see cref="FileExtract.InstancesByValue"/>). A value its own expression says the type of - a
/// literal, a <c>typeof</c>, what <c>GetType()</c> gives, an <c>as</c>, a <c>default</c> - is of that type too; and a value
/// a call gives, where nothing the call is written with can make what it returns a type of the repository's - no type
/// arguments, on a type written with none, given nothing but values of the language's own types - is a link to the call
/// (<see cref="ExtractQualifier.Link"/>), which the linker reads as a value of a type of none of the repository's files
/// where the call is a member of one, as a variable given it is. A chain of
/// two names or more, of any length, is written as a link to the use made for its last name (<see cref="ExtractQualifier.Link"/>),
/// each name's use linked to the one before it, so no reference writes the names before it again - past a variable of a
/// declared type, its first name's use qualified by that type, so the chain is read through each name's type as one past a
/// field is. A variable is seen
/// where C# scopes it - a block's, a statement's, a lambda's, a clause's - and hides a field of its name there alone. A
/// type a declaration names is a type qualifier's. A field, a property and an event say the type their value is declared
/// with, and an extension method the type it extends - <c>object</c>, which every value is of, where the file says none: a
/// type parameter no type constrains, an array, a tuple. What it cannot bind - a call on a <c>dynamic</c> value, a
/// delegate's invocation, what reflection finds or makes - is marked dynamic, and so is a directive's branch the parse
/// leaves out.
/// </para>
/// <para>
/// What a test is given by a name is an edge of its own. A test names the members its cases are in, by the strings its
/// data attributes hold, in its own type and in each type they name. A type of the collection <c>[Collection("Db")]</c>
/// uses the fixture of that name, wherever it is defined: a member of the type <c>[CollectionDefinition("Db")]</c> stands
/// on, over that attribute alone, which names that type and what its bases are made with. It is named as no code can name
/// a member - the collection's name in its quotes, or the constant that says it as <c>Type.Name</c> - so it is reached by
/// that use alone. The attributes of the assembly and the module are a member of the file's own, run for its project.
/// </para>
/// <para>
/// No depth is refused. The parser recurses once for each level a file nests, and a stack overflow cannot be caught, so
/// the depth is measured first, by a pass over the text of this reader's own (<see cref="Nesting"/>), and the parse is
/// run on a thread whose stack holds it (<see cref="DeepCalls.RunSized"/>); what is read from the tree is read on stacks
/// of this reader's own, every walk of it a loop. A file whose depth no thread's stack can hold is marked dynamic at the
/// line it nests deepest at, with why: an extract is never empty without its reason.
/// </para>
/// </remarks>
public sealed class CSharpExtractor : ICodeGraphExtractor
{
    /// <summary>The newest syntax the parser reads, its documentation comments read, and no preprocessor symbol defined.</summary>
    private static readonly CSharpParseOptions Options = new(LanguageVersion.Preview, DocumentationMode.Parse);

    /// <summary>
    /// The syntax <see cref="Closing"/> lexes by: <see cref="Options"/>' with documentation comments as comments, which
    /// hold no bracket of the code either way and so are not read as XML.
    /// </summary>
    private static readonly CSharpParseOptions Tokens = Options.WithDocumentationMode(DocumentationMode.None);

    /// <summary>
    /// The stack one level the parser or its lexer nests to takes, at most, as <see cref="Nesting"/> counts levels: what
    /// <see cref="DeepCalls.RunSized"/> gives a parse of each.
    /// </summary>
    /// <remarks>
    /// Measured on Roslyn 5.9 under .NET 10 on Windows x64 - whose calls take the most stack of the systems this tool runs
    /// on - by a probe outside the repository that searched, each try in a process of its own, for the least stack texts of
    /// 2,000 to 8,000 levels of one shape each parse on with no overflow and no short-stack error, as the runtime first
    /// compiles the parser. As this measure counts levels, a lambda in a lambda's body took up to 1,777 bytes a level, a
    /// generic's type argument 1,188, a call in a call's arguments 1,155 for each of the two levels it counts, an array in
    /// an array's initializer 1,105 for each of two, a class in a class 909, an interpolated string in another's hole 614
    /// for each of two, a documentation comment's element 598, a parenthesis 565, a block 483, a unary operator 450 and an
    /// if in an if 352 for each of two. 4096 bytes is more than twice the most measured: the margin for a level the
    /// measure reads as fewer than the parser takes, other processors, other compilations of the runtime's and later
    /// versions of the parser.
    /// </remarks>
    internal const int FrameBytes = 4096;

    /// <summary>The compiler's code for a parse its own guard ended short of stack: the whole text a skipped token, no member read.</summary>
    private const string ShortOfStack = "CS8078";

    /// <summary>
    /// The kinds of the marks the reading makes, each the sign of a limit of C#'s help and of every implementation's whose C# it reads
    /// (<see cref="CodeGraphLimit.Signs"/>): a call it cannot bind, what reflection finds or makes, a directive's branch the parse
    /// leaves out, a file of more characters than the compiler counts, one that nests deeper than any thread's stack can be given
    /// to parse, and a data source found by its name where its framework's assembly tells no release it is of.
    /// </summary>
    internal const string
        DynamicCall = "dynamic-call",
        Reflection = "reflection",
        LeftOutBranch = "preprocessor-branch",
        HugeFile = "huge-file",
        TooDeep = "too-deep",
        UntoldRelease = "untold-release";

    /// <summary>The implementation's name, which its own nodes' ids begin with and a test names the fixtures of: the language a project of MSBuild's compiles as its code.</summary>
    internal const string Name = "csharp";

    /// <inheritdoc/>
    public string Language => Name;

    /// <inheritdoc/>
    /// <remarks>
    /// 19: what a file its compiler binds declares named under its assembly (<see cref="CSharpIds"/>), and under its project
    /// too where two projects build one assembly name (<see cref="CSharpUnits"/>); every reference what the compiler binds it
    /// to, a construction to the constructor it runs (<see cref="ExtractReference.Constructor"/>), a type named only as the
    /// type a declaration is of said to make no value of it (<see cref="ExtractReference.MakesNone"/>), and a constructor's run
    /// no word of the code writes said as one (<see cref="ExtractReference.Implied"/>); a declaration only generated code
    /// declares a node of its own, kind <c>generated</c>, named by its assembly's unit and the documentation id of what a
    /// generic declares, a reference to it naming it alone and its project's own code saying from it what it reaches
    /// (<see cref="ExtractBuilt.Edges"/>); a static constructor run by what it stores to, a field's or a property's
    /// initializer said apart from what else runs with its type (<see cref="ExtractNode.Initialized"/>), and the builds that
    /// compile a file that holds conditions (<see cref="FileExtract.Builds"/>); and nothing of where a value goes: no list, no argument given, no delegate held.
    /// 0.7.2 read C# at 4; every reading since, unreleased, is held in 26 - 5 to 25 held with it, as no release read any - so
    /// a graph a build of 0.7.2 stored binds its C# again. 22: what a file shows holds what its names mean to its compiler
    /// (<see cref="ExtractSurfaceRow.Digest"/>), so a graph kept with their words alone is made again. 23: a type argument, a <c>typeof</c> and what a static
    /// member is named on make no value of the type, but where what it is given to says one is made (<see cref="CSharpMakers"/>), which a
    /// file shows of its generics, and a <c>nameof</c> names what it does by an edge of its own (<see cref="CodeEdgeKinds.Spells"/>).
    /// 24: what a library or a test framework makes of what it is given is told by its signature or by the one table of those that say nothing.
    /// 25: what is given one is filled only by what fills it, and what gives one that stood makes none.
    /// 26: two more libraries' deserializers fill what they give. 27: a file-based app declares the project it is of its own (<see cref="CSharpApps.Projected"/>).
    /// 28: the names the branches no build takes write (<see cref="FileExtract.LeftOut"/>). 0.8.1 read it at 26.
    /// </remarks>
    public int Version => Current;

    /// <summary>
    /// Its version (<see cref="Version"/>), which each implementation that reads C# by its reading
    /// (<see cref="Read(string, CodeFileInput)"/>) and carries what it reads in its extracts holds in its own - Razor's
    /// (<see cref="RazorExtractor.Version"/>), as <see cref="ReadingVersions"/> holds it - so a raise of it reaches theirs.
    /// </summary>
    internal const int Current = 29;

    /// <inheritdoc/>
    public IReadOnlyList<string> SharesNamesWith { get; } = ["razor"];

    /// <inheritdoc/>
    public IReadOnlyList<string> RootTypes { get; } = [ObjectType, "Object", "System.Object"];

    /// <inheritdoc/>
    public IEnumerable<CodeOutsideNaming> OutsideNamesOf(FileExtract extract, ILookup<int, string> imported)
    {
        ArgumentNullException.ThrowIfNull(extract);

        return extract.References.Where(reference => !reference.Probe).SelectMany(reference => (reference.Targets ?? [])
            .Where(CodeGraphOutside.Is)
            .Select(CodeGraphOutside.SymbolOf)
            .Select(id => new CodeOutsideNaming(CSharpLibraries.QualifiedOf(id), reference.From, reference.Kind, reference.Line) { On = CSharpLibraries.OnItsFirst(id) }));
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> BuiltInTypes { get; } = [.. NativeTypes.Order(StringComparer.Ordinal)];

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = CodeGraphClaims.OfExtensions(".cs");

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public IReadOnlyList<string>? BuiltBy { get; } = ["msbuild"];

    /// <inheritdoc/>
    public bool BindsInProject => true;

    /// <inheritdoc/>
    /// <remarks>
    /// An operator, a conversion and a finalizer; a constructor, which <c>new()</c> runs; what C# looks up by the syntax that asks for it (<see cref="CSharpSurface.IsLookedUp"/>) - an indexer, a
    /// <c>foreach</c>'s, an <c>await</c>'s and a <c>using</c>'s members, a collection's <c>Add</c> -, of a value or an extension, but the method that makes a collection, which is a type's own; and what every value's
    /// equality, hashing, ordering and printing calls (<see cref="CalledUnnamed"/>).
    /// </remarks>
    public bool RunsUnnamed(ExtractNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        return node.SubKind is "operator" or "destructor" or "indexer" or CodeSubKinds.Constructor
            || (node.SubKind is "method" or CodeSubKinds.Property
                && (node.Name == CSharpSurface.Builder
                    ? node.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal)
                    : (CSharpSurface.IsLookedUp(node.Name) || CalledUnnamed.Contains(node.Name)) && (node.Extends is not null || !node.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal))));
    }

    /// <inheritdoc/>
    /// <remarks>Its unit - its assembly, and its project where two projects build one assembly name - as its id names it (<see cref="CSharpIds.AssemblyOf(string)"/>).</remarks>
    public string? UnitOf(string id) => CSharpIds.AssemblyOf(id);

    /// <inheritdoc/>
    public bool PrivateToType => true;

    /// <summary>
    /// What the reading of C# does not see in the code it reads, wherever that code stands: a .cs file's, and that of every
    /// implementation whose C# this reader reads (<see cref="Read(string, CodeFileInput)"/>) - a Razor file's - whose help says them too.
    /// </summary>
    internal static IReadOnlyList<CodeGraphLimit> CodeUnseen { get; } =
    [
        new CodeGraphLimit("preprocessor-branches", "code under a preprocessor branch the parse does not take - it defines no symbol but those the file does, so code under #if DEBUG is out: each such branch marked where its code begins, and the names it writes kept, for an answer to say which files may name a declaration there, but one that is a word of the language in some places (value, type, from), which no parse says is a name") { Signs = [LeftOutBranch], StandsAlone = true },
        new CodeGraphLimit("untyped-values", "the type of a value no declaration says - a var given a call's result, a lambda's parameter: a call on it may be, as a doubt at its site, each member of its name - an instance's of what its project compiles against, never a constructor, one private to a type only from inside it; but a value a call gives where nothing it is written with can make it the repository's - no type arguments, on a type written with none, given nothing but literals, a typeof and variables of the language's own types - is of a type of none of the repository's files where the call is a member of one, so a call on it reaches nothing but an extension of such a type; one given a value of any other expression - another call's, a member's - is a value of no said type") { Signs = [CodeGraphLimit.Candidates] },
        ("local-functions", "where a delegate runs: a lambda, a local function and a method named as a value belong to the member that writes them, so what one reaches is reached from that member, and what is done with the value - given a call, held in a field, given back, invoked elsewhere - is not followed; a lambda and a local function are nodes of their own, and a call of a local function is a call of it"),
        new CodeGraphLimit("dynamic-calls", "a call on a dynamic value: marked dynamic, and not linked; a delegate's invocation: marked dynamic too, though a field's, a property's or an event's value invoked by its name is a call of that member (local-functions)") { Signs = [DynamicCall] },
        new CodeGraphLimit("reflection", $"what code finds or makes while it runs, as the compiler binds each call or read of reflection's - {CSharpLibraries.ReflectionSaid} - and each assembly given to code outside the repository, which may look through its types: marked in the declaration its call is part of, with what it asks for, and linked only to what it names by typeof, nameof or a type argument, as the compiler binds it, so a type or a member only reflection comes to is reached from no code; a call that looks through an assembly given nothing but a type argument, and a file no build binds, are not marked") { Signs = [Reflection] },
        new CodeGraphLimit("generic-extensions", "a generic extension method on a type parameter with no constraint, or on an array or a tuple, which is read as one on object: a doubt at its site on a value of no said type, found by its name on a value of a type of none of the repository's files, never on one of a type it declares; a constructor's base(...) in a part of a partial class whose base list is in another file") { Signs = [CodeGraphLimit.Candidates] },
        ("untyped-reads", "a read of a member through a value no declaration types: no link but a doubt at its site, naming each instance's member it may be by its name; a read of another file's field or property whose name its type's members also carry, linked to each of them"),
        new CodeGraphLimit("generated-sources", "code a source generator writes while the project builds, which is in no file of the tree: .NET's own generators are taken by what each is documented to write, from one table - parts of partial types, partial members marked for them, and helper types in namespaces of their own no code names; any other is unknown - one a package, an Analyzer or a project built as one declares, read from the assemblies the project's restore brings, and one of .NET's own no table names - and where what a project takes in cannot be read, that is said as one. A member none of the parts of a partial type a generator writes declares - one a part or a member of which bears an attribute the table says a generator of .NET's own keys on, or any where an unknown generator runs - and, where a project the code compiles against runs an unknown generator, a member of a type no file declares and any name bound to nothing, are signed and never linked by the name alone, so they choose no test; and a member a csproj's static using makes visible by its name alone is not seen") { Signs = [CodeGraphLimit.Generator] },
        ("build-steps", "a source a target of the repository's or of a package's adds before the build compiles, but outside what a compile alone runs - BeforeBuild, a pre-build event, a target before PrepareResources - and the class of a resource written into the tree: a sync runs no such step, and says each target or resource of the project's by its name, so what names what it makes is bound to nothing; the class of a resource made in the intermediate folder is made at a sync too, but where making it would run a target of the project's or a package's, or another resource's is written into the tree"),
        ("project-code", "which project builds a file where several of them stand above it: it is taken for the code of each, and a name it writes reaches what each of them, and each project they reference, declares; where a project names one by a file name two projects have, both; where one names a project no file of the tree is, takes an assembly in by its path, or takes in an SDK of no one's but Microsoft's, or a file projects import references a project, a name reaches every project's code"),
        ("same-named-types", "two types of one name in two projects - a Program in each - of a file no build binds, which are one node, as a partial type's parts are (what a file its compiler binds declares is named under the unit its build compiles it into - its assembly, and its project where two of the repository's projects build one assembly name - so each is a node of its own); a record's positional property as an override of its base's"),
        ("computed-paths", "a path the code computes: a variable, a constant, a parameter such as [CallerFilePath]'s, a number a sum or a cast makes or that is not whole, where the program runs from and what any other call gives are values not seen, so a path is the names its one expression writes around them, and one with no name written whole is none; a string given to a helper - Document(\"docs\", \"a.md\") - is read by itself, and a directory's name written as one bare word names nothing"),
        ("other-listings", "a directory or a pattern given to anything but Directory's and DirectoryInfo's listings, and the includes of a FileSystemGlobbing Matcher in a file that uses its namespace: no more than the string's own name is read"),
        new CodeGraphLimit("test-attributes", "a test marked by an attribute whose class another file declares under a name that does not end as one of xUnit's, NUnit's or MSTest's does; a title, a category or a trait that is no constant written out, or that a base type or a custom attribute gives; a case's label, and the title one case of several is given, but the one all of an xUnit test's data gives; which framework a test is of where its attributes and its file's usings do not say, as under global usings: each it may be is said; and the member a data source names where its framework's assembly tells no release it is of - no informational version that is a release's number - a prerelease's is none -, nor an assembly version its framework stamps with its release: found by its name, as of a release no rule is read of, and marked with why; a member a data source is found by its name to be - NUnit's, and each a text of the repository's own data attribute may name - is a doubt there, shown and never followed to choose a test, though a nameof that names it is a link; and whether a generic class's type parameters are filled by a fixture attribute whose code hands NUnit's its arguments through code no chain of its constructors and setters says: taken for not") { Signs = [UntoldRelease] },
        ("shared-collections", "an xUnit collection named by a string on one side and by another file's constant on the other - where a test says it and where it is defined - unless that constant is a member of the type that defines it"),
        ("conventions", "what a framework finds by a convention and no attribute - a controller or a page model by its name's ending, what implements an interface it looks for - which is not marked as found"),
        new CodeGraphLimit("deep-nesting", "a file that nests so deep - some hundreds of thousands of levels - that no thread can be given the stack the compiler's parser needs for it, a .NET thread's stack being counted in an Int32: nothing in it parsed, the line it nests deepest on marked dynamic, with why") { Signs = [TooDeep] },
    ];

    /// <summary>The limits of the reading of syntax alone (<see cref="CodeUnseen"/>) a file the compiler binds has not: what its binding reads exactly, or says otherwise.</summary>
    private static readonly string[] BoundAway = ["preprocessor-branches", "untyped-values", "untyped-reads", "generic-extensions", "project-code"];

    /// <summary>What is said of a file taken out that no project file names, to follow it.</summary>
    internal const string TakenInByNone = "it was taken out, and no project file says it took it in: a project that compiled it all the same, by a value its file does not tell, is not known, "
        + $"so a test of it may be missed - `{ToolPackage.Command} {TestService.CommandName}` without {AffectedSince.Option} runs every one";

    /// <inheritdoc/>
    /// <remarks>
    /// Each source no project file of the tree says it takes in, though one may have compiled it, for a project file there takes in code by what is not seen (<see cref="FileExtract.TakesUnseenCode"/>), or imports a file the tree does not hold. None of a file whose project
    /// went with it, nor where every project file tells all it takes in: an item the change took out ran its project's tests.
    /// </remarks>
    public IEnumerable<(string Path, string Why)> CompiledByNone(CodeFilesTakenOut taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var sources = taken.Files.Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToList();

        if (sources.Count == 0 || !Work.Each(taken.Tree.Files).Any(IsProject))
        {
            return [];
        }

        var projects = taken.Files.Where(IsProject).Select(CodeGraphIds.DirectoryOf).ToHashSet(StringComparer.Ordinal);
        sources = [.. sources.Where(path => !Below(path) && !taken.IsBuilt(path))];

        if (sources.Count == 0)
        {
            return [];
        }

        var takers = TakersOf(taken.Tree);
        return [.. sources.Where(path => !takers.Saying(path).Any() && takers.MayBeTaken(path)).Select(path => (path, TakenInByNone))];

        bool Below(string path)
        {
            for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
            {
                Work.Step();

                if (projects.Contains(folder) || folder.Length == 0)
                {
                    return projects.Contains(folder);
                }
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A C# file may be built there where a project file says it takes it in, or may by what is not seen (<see cref="CSharpTakers"/>), and where a project's build references one through the link the file is met by
    /// (<see cref="ExtractBuilt.Elsewhere"/>, or a reference the tree holds as a link), whose build may take in any file by it, beside its own folder too, or was not read, which may; a file-based app is such a project as a project file's is. A project's own file is one any may name.
    /// </remarks>
    public Func<string, bool> MayTakeIn(CodeFilesStanding tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var takers = new Lazy<CSharpTakers>(() => TakersOf(tree));
        var links = new Lazy<HashSet<string>?>(() =>
        {
            var builds = Work.Each(tree.Files.Where(IsProject).Concat(tree.Projects.Where(CSharpApps.Is))).Select(path => tree.ExtractOf(path)?.Built).ToList();
            return builds.Exists(built => built?.References is null) ? null : builds.SelectMany(built => (built!.Elsewhere ?? []).Concat(built.References!.Where(path => tree.ExtractOf(path) is null))).Select(tree.LinkOf).OfType<string>().ToHashSet(tree.Paths);
        });

        return path => !path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || takers.Value.Saying(path).Any() || takers.Value.MayBeTaken(path)
            || links.Value is not { } through || (tree.LinkOf(path) is { } link && through.Contains(link));
    }

    /// <summary>What the project files of <paramref name="tree"/> say they take in.</summary>
    private static CSharpTakers TakersOf(CodeFilesStanding tree)
    {
        var standing = new Lazy<HashSet<string>>(() => tree.Files.ToHashSet(StringComparer.Ordinal));
        return new CSharpTakers(tree.Files.Where(path => MsbuildExtractor.Reads(path) || XmlExtractor.IsBuild(path)), path => standing.Value.Contains(path), tree.ExtractOf, tree.Paths);
    }

    private static bool IsProject(string path) => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>The types of each file read that an attribute lays out, told once a file.</summary>
    private static readonly ConditionalWeakTable<FileExtract, HashSet<QualifiedName>> LaidOut = [];

    /// <summary>A type whose values are held where they are declared, and a constant, an enumeration's among them.</summary>
    /// <param name="named">A declaration.</param>
    public bool LaysOut(ExtractNode named)
    {
        ArgumentNullException.ThrowIfNull(named);
        return named.SubKind is "enum" or "constant" || IsValue(named) || named.Modifiers.Contains(CodeModifiers.Constant, StringComparer.Ordinal);
    }

    /// <summary>A field of a type that is laid out (<see cref="IsLaidOut"/>), or its property that may be one, of a type that is a value itself - what one of a class points to lies elsewhere -, and one a constant says a size of.</summary>
    /// <param name="field">A member of a type.</param>
    /// <param name="named">What the field names.</param>
    /// <param name="isBound">Never so: the compiler says nothing of this.</param>
    public bool LiesBy(ExtractNode field, ExtractNode named, bool isBound = false)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(named);
        return field is { SubKind: "field" or "property" } && !field.Modifiers.Contains(CodeModifiers.Static, StringComparer.Ordinal) && !field.Modifiers.Contains(CodeModifiers.Constant, StringComparer.Ordinal)
            && LaysOut(named);
    }

    /// <summary>A struct, and a class an attribute lays out: where the fields of any other class lie no code asks.</summary>
    /// <param name="type">A type, as the file declares it.</param>
    /// <param name="file">What was read of the file.</param>
    public bool IsLaidOut(ExtractNode type, FileExtract file)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(file);
        return IsValue(type) || LaidOut.GetValue(file, LaidOutIn).Contains(type.Id);

        static HashSet<QualifiedName> LaidOutIn(FileExtract file)
            => [.. Work.Each(file.References).Where(reference => reference is { Kind: CodeEdgeKinds.References, Name: "StructLayoutAttribute" }).Select(reference => reference.From)];
    }

    private static bool IsValue(ExtractNode type) => type.SubKind == "struct" || (type.SubKind == "record" && type.Signature.Contains("record struct ", StringComparison.Ordinal));

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "C# (.cs), bound by its compiler: each project's compilation - of a file-based app, a .cs with a #: line or that begins with #!, as of a project file - made, for each target framework, from the compiler command line its build tool gives - its restore run first where it has not run (the resolver's preparation) - with the sources its generators write, from the build's own compiler run in a child - every generator its build references run there, each deciding itself what it writes by what the compiler binds, never by a text of the code, after each project it references, given the metadata of the graph's own compilation of each, and run again only where what it reads moved - read as files, no code of the repository run in this tool - and only a project whose key moved since the last sync compiled again, with the projects it references, its key what its command line compiles and why a build does not, its sources' blobs, what its generators wrote, the ids of the files outside the tree its compilation reads, the keys of what it references and of the repository's projects whose output it runs as an analyzer, and the repository's assemblies its code loads, so a tree nothing moved in asks its build tool nothing and reads no source, and a build file of the tree moved asks again only the projects whose build may read it - binding again only those whose answer moved; every reference linked to what the compiler binds it to and nothing by a name, a member that implements an interface's or overrides a base's linked as the dispatch it is; what code runs that no word of it names linked as the compiler binds it - an operator, a conversion, a deconstruction, a foreach's enumerator, an await's awaiter, a using's Dispose, a with's clone, a collection expression's builder, a constructor's chain to its base's and its type's initializers, a type's static constructor and static initializers from any use of it, each type of the repository's handed as a type argument to code outside it (a container's registration) made there, and a member only what a generator wrote declares reached through to what it runs of the repository's; a handler an event's += stores is named by the member that writes it; and, read from each file: every namespace, type and member with its signature, summary and body; usings, base lists and overrides; xUnit's, NUnit's and MSTest's tests, with the name, title, cases and categories a runner lists each by, the types no runner runs the tests of, the fixtures, collections and data sources tests name - each bound as its framework finds it as it runs, by the compiler's types and the constants it reads, never a name the file writes - and what is run around them; the attributes of the assembly and the module; each call with what its receiver is where the file says; each member a member reads or writes without calling it - a field, a property, a constant, an enum member, and any name a nameof names; each string literal the file holds, an interpolated string's constant parts each one of its own, by its value as the compiler reads it, its line and the node it is written in; and each path its code makes of them: joined by +, in an interpolated string, by string.Concat and by Path's calls, through FileInfo and DirectoryInfo, the directories Directory and DirectoryInfo list with their patterns, the globs a FileSystemGlobbing Matcher includes, and one that begins at ~/ - none that begins at a folder of the machine's own (Path.GetTempPath, Path.GetTempFileName, Directory.CreateTempSubdirectory, Environment.GetFolderPath), nor the path File's writes, File.Create, File.Delete and Directory.Delete write or delete by, which the code reads nothing of; and the type a generic deserialize call - Deserialize<T>, DeserializeAsync<T>, DeserializeObject<T>, a configuration's Get<T> - reads into: the file a path the code makes, or a string, names is bound to T where the call is given what reads it in the same member - through a variable it is given to, an await, a call's arguments and what it is called on, a new's arguments - below the section a GetSection or a GetRequiredSection of one string names, and the keys of a bound file are the members of T their paths come to (codebaseGraph.keyNaming)",
        [
            .. CodeUnseen.Where(limit => !BoundAway.Contains(limit.Name, StringComparer.Ordinal)),
            new CodeGraphLimit("preprocessor-branches", "code under a preprocessor branch the defines of no build that compiles the file take, as each build's compiler command line gives them: each such branch marked where its code begins, and the names it writes kept, for an answer to say which files may name a declaration there, but one that is a word of the language in some places (value, type, from), which no parse says is a name") { Signs = [LeftOutBranch], StandsAlone = true },
            new CodeGraphLimit("unbound-files", "a file no project's build compiles, one that is no file-based app of its own, and each file of a project whose build tool gives no compiler command line of it, whose restore failed, or whose compilation fails once it is planned - a source of it gone meanwhile - while no build of it compiles: no reference of it linked, the file marked at its first line with why - the build tool's or the restore's own words -, and named once by every ask of what changes affect (unbound), choosing no test") { Signs = [CodeGraphResolverMarks.Unbound] },
            new CodeGraphLimit("partly-bound-files", "each file of a project one of whose target frameworks' builds does not compile, or its build tool gives no command line of, while another's does: bound as the builds that compile bind it, code only that framework's defines take bound by none, the file marked at its first line with why that build does not compile, said (unbound) where a change is of the file, what is not bound choosing no test; and each file of a build whose generators may not have written all they write as its build runs them - a generator of their run failed or was not run, as its compiler says (CS8784, CS8785, an analyzer it took none of: CS8032, CS8034, CS8040, CS8850, CS9057), the run failed otherwise than at errors, it stopped before them at errors of its command line, of a file it reads first or of a source's syntax, or it ran without a project the build references that no compilation stands for or an assembly that is not there, or an analyzer it runs cannot be read - no file, no assembly, or not readable: bound with what they wrote, marked at its first line with why - what the run said, each it ran without and why, or why the analyzer is not read - and said alike; and each file of a build that references a project whose own build runs another SDK's compiler, which binds it and gives the metadata of it: what the file names of that project linked, the file marked at its first line naming the project, and said alike; a run whose errors are the build's own, after its generators ran, says nothing of theirs, and is kept while what it read holds; and each file of a project one of whose builds makes items of a type whose name its build tool does not tell - a task's Output naming it through a property function, an item list or an item's metadata of no type: bound as its builds bind it, no file those items name watched, marked at its first line naming each such name and why, and said alike; and each file of a project whose build depends on what is at a path the tool cannot watch, on what a call answers that no state the tool keeps tells, or on what a run of its build tool did not tell this sync - a path its evaluation decides what it imports by, made through a property function or an item, or a time or the attributes of what is there, written in a file of the repository, reading a property one sets, one of the project's place or one made of such before it, or built on the project's folder or a rooted value below the repository's root, whatever set it (each path the evaluation looks at - what it imports, an Exists, a file it reads or lists, one it searches for above the project - made of each property as it held where the evaluation looked, an item's of each as the property pass left it, never as the evaluation's end or a target sets it after; each path a list's Exists asks of its own items - each item the list held, each path a Remove of it after names - watched by what is there, the editorconfig discovery's among them, a file coming there asking its project again; what a file of the toolset looks at otherwise, the toolset's key covers, and what its evaluation reads that no file set before - an environment variable, one a property function gets by its name or all of them, what the registry holds - its listing's key by its value, none apart from an empty one; what the machine answers - its platform, its culture, where an SDK is installed, an environment variable kept for a user or for the machine - by what the build tool answers of the whole value it is asked in, each property it reads as it held where the call is made - a copy of the evaluation's property pass the build tool evaluates telling it, a call an item makes reading the final value, a call that pass never makes asked never -, a call that throws by what the build tool says of it, once a sync, each call on its own, and where a member whose answer is made of the culture is called - a string's casing, comparing or searching, a number's or a date's reading or writing, a regular expression's matching, of a type, a value or a list, or a comparison by the current culture's rules - by the culture's name, so asked; a call of a function whose answer no state the tool keeps tells - a time, a random id -, a value of the registry that cannot be read - a hive or a view it does not hold, a key it may not open -, a call of the machine the build tool does not answer, or whose properties where it is made that copy does not tell, a time of what is at an item's path, an Exists of what a list's functions made of its items, a Remove after one that names no paths the answer tells, and a call of the machine made of items or their metadata are never kept, naming the call or where and why - a value of the registry, a time of what is at an item's path, an Exists or a Remove so made said as a path the tool cannot watch, a call of a function no state tells or of the machine made of items as a call whose answer no state the tool keeps tells, and a call of the machine the build tool does not answer or whose properties that copy does not tell as what a run of the build tool did not tell this sync; what the build tool's response files give the evaluation - the nearest Directory.Build.rsp above the project and the MSBuild.rsp beside it, read as the build tool reads them, each run of it the graph starts, its restore too, told to read none itself and given each global property, toolset and interactive switch they set, a graph build as the property it evaluates each project of one with but to the restore, each restore property they set to the restore alone, and no other switch of them, so none runs a target or writes a log they name, each property a run gives of its own after them - by what they give, a file of them outside the tree among them): bound as its builds bind it, what comes or goes there - what the call answers, what the run did not tell - not watched, its listing never kept for any reason never cached - its project asked again at the next sync, whatever moved, its item types listed again -, marked at its first line naming the path, the call or the run and why, and said alike; and each file of a project whose build tool refuses what its response files give - a switch it does not know there, a file of them named again or not there, or any other it refuses: read without it, as no build of it is, since a build of it stops there before it begins, its listing never kept and never cached - its project asked again at the next sync, whatever moved, its item types listed again -, marked at its first line naming the first it refuses and where, and said alike") { Signs = [CodeGraphResolverMarks.PartlyBound] },
            new CodeGraphLimit("compile-errors", "a reference the compiler finds in error - one into a project of the repository whose build that writes the assembly referenced does not compile, or that is not read, among them: never bound to that assembly's old bytes as code outside - not linked, marked at its line with the compiler's diagnostic, its id and its words, and each project of the repository its build is compiled without with why, and choosing no test") { Signs = [CodeGraphResolverMarks.InError] },
            new CodeGraphLimit("unplaced-declarations", "a reference the compiler binds to a declaration of a file of the repository the graph holds no node of - a file of a project not read again whose record holds none: not linked, never counted external, marked at its line naming the file (the link's sign where only the declaration's id says it), and choosing no test; a source no file of the listing is - what a build or a generator wrote, below the root or not - declares no node a file holds: each declaration of it a reference names, or that runs code of the repository's, is a node of its own (kind generated, in no file, named by its assembly and the id its compiler gives what a generic declares), which a reference to it and a written override of it (overrides) name wherever bound, and from which its own project says, once, what its own code names - a body, an accessor's, an initializer, an attribute's arguments, of a type its members and what it derives from or implements, of a constructor its compiler makes what making one runs - and each type that answers it, wherever declared, an edge to what answers - dispatches to a written member, calls to one only generated code declares -; a part of its code the compiler gives none of marked so at the declaration, naming that part; one of a project another SDK's compiler binds that the graph holds no node of - what a generator or a build wrote there among them - never read through: so marked, naming that project") { Signs = [CodeGraphResolverMarks.Unplaced] },
            new CodeGraphLimit("huge-files", "a file of more than 2,147,483,647 characters, past the Int32 the compiler counts a text's characters in (SourceText.Length): nothing in it parsed, the line its count ends on marked dynamic, with why") { Signs = [HugeFile] },
        ])
    {
        Holds = "the compiler's syntax tree of the file, whole by the compiler's design - as Roslyn's documentation has it, a syntax tree holds every bit of the text it was parsed from: every token and every run of trivia is an entry of it, its text kept where it is 42 characters or more and a shorter one shared - so reading a file holds as much as its code writes, though the text itself is given the compiler by position (SourceText over the core's text), never as one string",
    };

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Read under the units its build compiles it into (<see cref="CodeFileInput.Units"/>), what it declares is named as
    /// a compilation of each binds it (<see cref="CSharpIds.Assembly"/>): one reading for each, joined (<see cref="FileExtract.Joined"/>).
    /// </remarks>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        return CSharpApps.Projected(Read(Language, input), input.Path, input.Text);
    }

    /// <summary>
    /// Reads C# text as another implementation's extract - a Razor file's code blocks among them - every id prefixed by
    /// <paramref name="language"/>, or named under the units it is read under, as a C# file's are: the one walker every
    /// implementation's C# is read by.
    /// </summary>
    /// <param name="language">The implementation the extract is part of: the prefix of every id.</param>
    /// <param name="input">The C# text, at the lines it stands on in its own file.</param>
    internal static FileExtract Read(string language, CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return Read(input, input.Units.Count == 0
            ? [() => CSharpIds.Unbound(language)]
            : [.. input.Units.Distinct(StringComparer.Ordinal).Select(unit => (Func<CSharpIds>)(() => CSharpIds.Assembly(unit)))]);
    }

    /// <summary>
    /// Reads C# text once by syntax alone, its tree parsed once, for each way of naming what it declares
    /// <paramref name="readings"/> makes - each a reading of its own - the readings joined in their order
    /// (<see cref="FileExtract.Joined"/>).
    /// </summary>
    /// <param name="input">The C# text, at the lines it stands on in its own file.</param>
    /// <param name="readings">Makes the ids of each reading, one or more.</param>
    private static FileExtract Read(CodeFileInput input, IReadOnlyList<Func<CSharpIds>> readings)
    {
        var lines = input.Text.LineIndex;
        var (root, unread) = Parse(input.Text, Options);

        if (root is null)
        {
            var untold = new FileExtract([]) { Dynamic = [new ExtractDynamic(lines.LineAt(unread!.Value.At), unread.Value.Why, unread.Value.Kind) { Unread = true }] };
            return input.Compared ? CodeOwnCode.Told(untold, CodeTokens.Lines(input.Text)) : untold;
        }

        var read = Of(root);

        if (input.Compared)
        {
            read = read with { BesideCode = CodeOwnCode.Piece(CodeOwnCode.Says, Beside(root)), CodeWritten = CodeOwnCode.Piece(CodeOwnCode.Says, WholeCode(root)) };
        }

        // Read to be compared, code under a condition is told of each build as that build compiles it: by its symbols and the
        // file's own.
        if (input.Compared && Conditions(root) is { Count: > 0 } symbols)
        {
            IReadOnlyList<ExtractBuild> builds = input.Builds.Count > 0 ? input.Builds : [new(string.Empty, []), new("*", symbols)];
            var told = new Dictionary<string, FileExtract>(StringComparer.Ordinal);

            return CodeOwnCode.OfBuilds(read, [.. builds.Select(build =>
            {
                var defines = string.Join(' ', build.Symbols.Order(StringComparer.Ordinal));
                return (build.Name, told.TryGetValue(defines, out var same) ? same : told[defines] = Of(Parse(input.Text, Options.WithPreprocessorSymbols(build.Symbols)).Root ?? root));
            })]);
        }

        return read;

        FileExtract Of(CompilationUnitSyntax root)
        {
            var usings = root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>().ToList();
            FileExtract? read = null;

            foreach (var ids in readings)
            {
                var paths = new CSharpPaths(usings, lines);
                var one = new Reading(ids(), input.Path, lines, root, usings, paths, new CSharpMarks(root, usings, paths.Constant)) { Compared = input.Compared }.Read();
                read = read is null ? one : read.Joined(one);
            }

            return read ?? throw new ArgumentException("C# text is read one way at least", nameof(readings));
        }
    }

    /// <summary>Each comment of <paramref name="root"/>, its documentation among them, by its words.</summary>
    private static IEnumerable<string> Beside(CompilationUnitSyntax root)
        => root.DescendantTrivia()
            .Where(trivia => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia)
            .Select(trivia => CodeTokens.Beside(trivia.ToFullString(), 0).Text);

    /// <summary>
    /// All of <paramref name="root"/> but its comments and how it is laid out, in order: each token, each directive's but a
    /// region's, and what a condition leaves out of the parse.
    /// </summary>
    private static IEnumerable<string> WholeCode(CompilationUnitSyntax root)
    {
        foreach (var token in root.DescendantTokens())
        {
            foreach (var said in token.LeadingTrivia.SelectMany(Said).Append(CSharpOwnCode.Said(token)).Concat(token.TrailingTrivia.SelectMany(Said)))
            {
                yield return said;
            }
        }

        static IEnumerable<string> Said(SyntaxTrivia trivia)
            => trivia.IsKind(SyntaxKind.DisabledTextTrivia) ? trivia.ToFullString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                : !trivia.IsDirective || trivia.Kind() is SyntaxKind.RegionDirectiveTrivia or SyntaxKind.EndRegionDirectiveTrivia ? []
                : trivia.GetStructure()!.DescendantTokens().Select(token => token.Text).Where(text => !string.IsNullOrWhiteSpace(text));
    }

    /// <summary>The symbols the conditions of <paramref name="root"/>'s directives name, each once.</summary>
    internal static IReadOnlyList<string> Conditions(CompilationUnitSyntax root)
        => !root.ContainsDirectives ? []
            : [.. root.DescendantTrivia(node => node.ContainsDirectives).Where(trivia => trivia.IsKind(SyntaxKind.IfDirectiveTrivia) || trivia.IsKind(SyntaxKind.ElifDirectiveTrivia))
                .SelectMany(trivia => ((ConditionalDirectiveTriviaSyntax)trivia.GetStructure()!).Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                .Select(name => name.Identifier.ValueText).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// Reads the C# file <paramref name="input"/> is of as its project's compiler parsed it (<paramref name="root"/>, a tree of
    /// a compilation), telling <paramref name="sites"/> the syntax each node is declared by and each reference is made at: what
    /// the binder binds the extract's references by (<see cref="CSharpBinder"/>). Its extract is what <see cref="Extract"/>
    /// makes of the same tree but for what the compiler's binding tells instead: each member that overrides or implements one
    /// of code outside the repository run with its holder (<see cref="CSharpReadSites.RunsByContract"/>) in place of the names
    /// C# calls by a contract; a deconstruction left to the binder, never read by its arity; and the facts a library's model
    /// says of the members the compiler binds (<see cref="CSharpLibraries"/>) - a command line's chooser, what a registration
    /// registers, an alias, a command's nested words and a command object's word as its value - read here alone.
    /// </summary>
    /// <param name="input">The file, its text the tree's.</param>
    /// <param name="root">The tree's root, as the compilation holds it.</param>
    /// <param name="sites">What is told the sites, and answers what the compiler says of a member.</param>
    internal static FileExtract Read(CodeFileInput input, CompilationUnitSyntax root, CSharpReadSites sites) => ReadBy(input, root, sites, heads: false);

    /// <summary>
    /// Reads of the C# file <paramref name="input"/> is of, as its project's compiler parsed it, its declarations alone, telling
    /// <paramref name="sites"/> what a reading of it whole (<see cref="Read(CodeFileInput, CompilationUnitSyntax, CSharpReadSites)"/>)
    /// tells of them: the syntax each node that code elsewhere may name is declared by, and the collections of a test framework
    /// it defines. None of its members' code is read, so the compiler binds none of it.
    /// </summary>
    /// <param name="input">The file, its text the tree's.</param>
    /// <param name="root">The tree's root, as the compilation holds it.</param>
    /// <param name="sites">What is told the sites, and answers what the compiler says of a member.</param>
    internal static void Heads(CodeFileInput input, CompilationUnitSyntax root, CSharpReadSites sites) => ReadBy(input, root, sites, heads: true);

    private static FileExtract ReadBy(CodeFileInput input, CompilationUnitSyntax root, CSharpReadSites sites, bool heads)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sites);

        var lines = input.Text.LineIndex;
        var usings = root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>().ToList();
        var paths = new CSharpPaths(usings, lines, sites.Model);

        return new Reading(CSharpIds.Bound(sites.Model.Compilation, sites.Units), input.Path, lines, root, usings, paths, new CSharpMarks(root, usings, paths.Constant, sites), sites) { Heads = heads }.Read();
    }

    /// <summary>
    /// <paramref name="text"/>'s syntax tree, parsed on a thread whose stack holds the depth it nests to
    /// (<see cref="Nesting"/>) - and again on twice the stack where the parser's own guard still ends it short of stack,
    /// as a nesting the measure reads shallower than the parser recurses into would - or, where the stack its depth needs
    /// is more than one thread can be given, where it nests deepest and why it is not read: the one way a file goes
    /// unread, and said.
    /// </summary>
    private static (CompilationUnitSyntax? Root, (long At, string Why, string Kind)? Unread) Parse(CodeText text, CSharpParseOptions options)
    {
        // Roslyn counts a text's characters in an Int32 (SourceText.Length): a file of more is no text it can be given.
        if (text.Length > int.MaxValue)
        {
            return (null, (int.MaxValue, string.Create(CultureInfo.InvariantCulture, $"the file holds {text.Length:N0} characters, past the {int.MaxValue:N0} the C# compiler's text counts in an Int32 (SourceText.Length), so it is not parsed"), HugeFile));
        }

        var (depth, deepest) = Nesting.Of(text);
        var source = new CodeSourceText(text);

        for (var levels = Math.Max(depth, 1); ; levels *= 2)
        {
            CompilationUnitSyntax root;

            try
            {
                root = DeepCalls.RunSized(levels, FrameBytes, () => CSharpSyntaxTree.ParseText(source, options).GetCompilationUnitRoot());
            }
            catch (InsufficientExecutionStackException exception)
            {
                var deeper = levels > Math.Max(depth, 1) ? $" - deeper as the parser reads it, which ran short of stack with room for {levels / 2} -" : string.Empty;
                return (null, (deepest, $"the file nests {depth} levels deep here{deeper}, which no thread can be given the stack to parse ({exception.Message.TrimEnd('.')})", TooDeep));
            }

            if (!root.ContainsDiagnostics || !root.GetDiagnostics().Any(diagnostic => diagnostic.Id == ShortOfStack))
            {
                return (root, null);
            }
        }
    }

    /// <summary>
    /// Each name that <paramref name="code"/>, a piece of a file no parse reads, writes, with its line in it: every identifier, one in what a string holds among them, spelt as a reference's name is, and
    /// one within square brackets as an attribute's whole name too, for no parse says which it is there. None of a word that is the language's in some places, but where an <c>@</c> makes it a name. Its
    /// tokens alone are read, once, with no tree made of them: what its strings hold is code beside the rest of it (<see cref="Nesting.Flat"/>), so the lexer recurses into none.
    /// </summary>
    private static IEnumerable<(int Line, string Name)> NamesIn(string code)
    {
        const string Suffix = "Attribute";
        var lines = CodeText.Of(code).LineIndex;
        var open = new Stack<SyntaxKind>();

        foreach (var token in Work.Each(SyntaxFactory.ParseTokens(Nesting.Flat(code), options: Tokens)))
        {
            if (token.Kind() is SyntaxKind.OpenBracketToken or SyntaxKind.OpenParenToken or SyntaxKind.OpenBraceToken)
            {
                open.Push(token.Kind());
            }
            else if (token.Kind() is SyntaxKind.CloseBracketToken or SyntaxKind.CloseParenToken or SyntaxKind.CloseBraceToken)
            {
                _ = open.TryPop(out _);
            }
            else if (token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText.Length > 0 && (token.Text[0] == '@' || SyntaxFacts.GetContextualKeywordKind(token.ValueText) == SyntaxKind.None))
            {
                var line = lines.LineAt(token.SpanStart);
                yield return (line, token.ValueText);

                if (open.TryPeek(out var around) && around == SyntaxKind.OpenBracketToken && !token.ValueText.EndsWith(Suffix, StringComparison.Ordinal))
                {
                    yield return (line, token.ValueText + Suffix);
                }
            }
        }
    }

    /// <summary>
    /// Where the bracket at <paramref name="open"/> of <paramref name="text"/> - a <c>{</c>, a <c>(</c> or a <c>[</c> - is closed, as
    /// the compiler's own lexer reads what it holds: a string, an interpolated or raw one among them, a character and a
    /// comment each one token, so no bracket inside one counts; the text's length where nothing closes it. How another
    /// implementation finds the C# its markup holds - a Razor file's code blocks and expressions - by C#'s rules. The lexer
    /// recurses into an interpolated string's holes and a directive's expression, so it lexes on a stack that holds what
    /// the text could nest to (<see cref="Nesting.Lexed"/>).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="open">Where the bracket stands.</param>
    internal static long Closing(CodeText text, long open)
    {
        ArgumentNullException.ThrowIfNull(text);

        var (opens, closes) = text[open] switch
        {
            '(' => (SyntaxKind.OpenParenToken, SyntaxKind.CloseParenToken),
            '[' => (SyntaxKind.OpenBracketToken, SyntaxKind.CloseBracketToken),
            _ => (SyntaxKind.OpenBraceToken, SyntaxKind.CloseBraceToken),
        };

        return DeepCalls.RunSized(Nesting.Lexed(text), FrameBytes, () =>
        {
            var depth = 0;

            foreach (var (kind, start, _) in TokensFrom(text, open, Tokens))
            {
                if (kind == SyntaxKind.EndOfFileToken)
                {
                    break;
                }

                if (kind == opens)
                {
                    depth++;
                }
                else if (kind == closes && --depth == 0)
                {
                    return start;
                }
            }

            return text.Length;
        });
    }

    /// <summary>
    /// The tokens of <paramref name="text"/> from <paramref name="at"/> on as the compiler's own lexer reads them - a string,
    /// an interpolated or raw one among them, a character and a comment each one token - each with where it begins and
    /// ends, the text's end last: what reading C# a markup file holds goes by. The text is lexed from
    /// <paramref name="at"/> a piece at a time, each twice the one before, as far as the tokens are asked for - a token the
    /// piece's end may have cut short, one that runs to it, is given from the next piece - so what the lexer is given is
    /// never the whole text, only as far as the reader reads, and each piece is lexed from <paramref name="at"/> as the
    /// lexer reads from there.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="at">Where the lexing begins.</param>
    /// <param name="options">What the lexer reads by; its own defaults where none is given.</param>
    internal static IEnumerable<(SyntaxKind Kind, long Start, long End)> TokensFrom(CodeText text, long at, CSharpParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        var given = at;

        for (var size = (long)PieceCharacters; ; size *= 2)
        {
            var end = Math.Min(text.Length, at + size);
            var whole = end == text.Length;
            var piece = text.Slice(at, end);

            foreach (var token in SyntaxFactory.ParseTokens(piece, options: options))
            {
                var (start, past) = (at + token.SpanStart, at + token.Span.End);

                if (!whole && (token.IsKind(SyntaxKind.EndOfFileToken) || token.Span.End >= piece.Length))
                {
                    break;
                }

                if (start < given)
                {
                    continue;
                }

                yield return (token.Kind(), start, past);

                if (token.IsKind(SyntaxKind.EndOfFileToken))
                {
                    yield break;
                }

                given = past;
            }
        }
    }

    /// <summary>How many characters of a text <see cref="TokensFrom"/> lexes first, twice as many each time after.</summary>
    private const int PieceCharacters = 4096;

    /// <summary>
    /// The type a value is of where its own expression says, past its parentheses and its null-forgiving marks: a <c>new</c>
    /// of a named type, a cast, an <c>as</c>, a <c>default</c> of a type; a literal of the language's own types, an
    /// interpolated string and a <c>nameof</c>, a string; and a type's description - a <c>typeof</c>, what <c>GetType()</c>
    /// and <c>GetTypeInfo()</c> give. The one rule a <c>var</c>'s type and a receiver's are read by where the expression says
    /// it, a Razor file's markup's locals among them; <see langword="null"/> where it does not.
    /// </summary>
    internal static TypeSyntax? Inferred(ExpressionSyntax? value) => Bare(value) switch
    {
        ObjectCreationExpressionSyntax created => created.Type,
        CastExpressionSyntax cast => cast.Type,
        BinaryExpressionSyntax { Right: TypeSyntax type } binary when binary.IsKind(SyntaxKind.AsExpression) => type,
        DefaultExpressionSyntax given => given.Type,
        TypeOfExpressionSyntax => DescriptionType,
        InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0, Expression: IdentifierNameSyntax { Identifier.ValueText: "GetType" } or MemberAccessExpressionSyntax { Name: IdentifierNameSyntax { Identifier.ValueText: "GetType" } } } => DescriptionType,
        InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0, Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax { Identifier.ValueText: "GetTypeInfo" } } } => DescribedType,
        InvocationExpressionSyntax named when IsNameOf(named) => OwnTypes[SyntaxKind.StringKeyword],
        InterpolatedStringExpressionSyntax => OwnTypes[SyntaxKind.StringKeyword],
        LiteralExpressionSyntax literal => LiteralType(literal),
        _ => null,
    };

    /// <summary>
    /// The value <paramref name="pattern"/> tests, as C# gives it: past the <c>not</c>, <c>and</c>, <c>or</c> and parentheses
    /// it stands in, which test the one value - an <c>is</c>'s operand, a switch expression's or a switch statement's
    /// governing value; <see langword="null"/> for a pattern nested in another's, which tests a member of that one's value,
    /// a list's element or a part of it, and for one of nothing else. The one rule a pattern's members and what it declares
    /// are read by.
    /// </summary>
    internal static ExpressionSyntax? TestedBy(PatternSyntax pattern)
    {
        SyntaxNode at = pattern;

        while (at.Parent is UnaryPatternSyntax or ParenthesizedPatternSyntax or BinaryPatternSyntax)
        {
            at = at.Parent;
        }

        return at.Parent switch
        {
            IsPatternExpressionSyntax tested => tested.Expression,
            SwitchExpressionArmSyntax { Parent: SwitchExpressionSyntax switched } => switched.GoverningExpression,
            CasePatternSwitchLabelSyntax { Parent.Parent: SwitchStatementSyntax switched } => switched.Expression,
            _ => null,
        };
    }

    /// <summary>What a <c>typeof</c> and <c>GetType()</c> give: a type's description.</summary>
    private static readonly TypeSyntax DescriptionType = SyntaxFactory.ParseTypeName("System.Type");

    /// <summary>What <c>GetTypeInfo()</c> gives.</summary>
    private static readonly TypeSyntax DescribedType = SyntaxFactory.ParseTypeName("System.Reflection.TypeInfo");

    /// <summary>The language's own types a literal may be of, by their keywords.</summary>
    private static readonly Dictionary<SyntaxKind, TypeSyntax> OwnTypes = new SyntaxKind[]
    {
        SyntaxKind.StringKeyword, SyntaxKind.CharKeyword, SyntaxKind.BoolKeyword, SyntaxKind.IntKeyword, SyntaxKind.UIntKeyword,
        SyntaxKind.LongKeyword, SyntaxKind.ULongKeyword, SyntaxKind.FloatKeyword, SyntaxKind.DoubleKeyword, SyntaxKind.DecimalKeyword,
    }.ToDictionary(keyword => keyword, keyword => (TypeSyntax)SyntaxFactory.PredefinedType(SyntaxFactory.Token(keyword)));

    /// <summary>The type <paramref name="literal"/> is of, as the compiler types it: none for <c>null</c>, <c>default</c> and a UTF-8 string, which is no string.</summary>
    private static TypeSyntax? LiteralType(LiteralExpressionSyntax literal) => literal.Kind() switch
    {
        SyntaxKind.StringLiteralExpression => OwnTypes[SyntaxKind.StringKeyword],
        SyntaxKind.CharacterLiteralExpression => OwnTypes[SyntaxKind.CharKeyword],
        SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression => OwnTypes[SyntaxKind.BoolKeyword],
        SyntaxKind.NumericLiteralExpression => literal.Token.Value switch
        {
            int => OwnTypes[SyntaxKind.IntKeyword],
            uint => OwnTypes[SyntaxKind.UIntKeyword],
            long => OwnTypes[SyntaxKind.LongKeyword],
            ulong => OwnTypes[SyntaxKind.ULongKeyword],
            float => OwnTypes[SyntaxKind.FloatKeyword],
            double => OwnTypes[SyntaxKind.DoubleKeyword],
            decimal => OwnTypes[SyntaxKind.DecimalKeyword],
            _ => null,
        },
        _ => null,
    };

    /// <summary>
    /// The types the language itself gives (<see cref="BuiltInTypes"/>), which a value given to a call may be of so that no
    /// type argument the call infers is the repository's: the language's own, by their keywords, and a type's description as a
    /// <c>typeof</c>, <c>GetType()</c> and <c>GetTypeInfo()</c> give it.
    /// </summary>
    private static readonly HashSet<string> NativeTypes = new(StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "nint", "nuint", "long", "ulong", "short", "ushort", "object", "string", "System.Type",
        "System.Reflection.TypeInfo",
    };

    /// <summary>What every value is of: what an extension method is on where the file names no type it is.</summary>
    private const string ObjectType = "object";

    /// <summary>The delegate types of the base library, by name: a variable of one is called only through the delegate.</summary>
    private static readonly HashSet<string> Delegates = new(StringComparer.Ordinal) { "Func", "Action", "Predicate", "Comparison", "Converter", "EventHandler", "AsyncCallback" };

    /// <summary>How the name of a file a generator wrote ends, as the compiler's own check reads it.</summary>
    private static readonly string[] GeneratedEndings = [".g.cs", ".g.i.cs", ".generated.cs", ".designer.cs"];

    /// <summary>How the name of a file a build writes for a moment begins.</summary>
    private const string GeneratedStart = "TemporaryGeneratedFile_";

    /// <inheritdoc/>
    /// <remarks>By its name, and by any line of it that holds what a marker begins with (<see cref="Generated(string, CompilationUnitSyntax)"/>), wherever it stands.</remarks>
    public bool MayBeGenerated(string path, CodeText text)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);

        var name = CodeGraphIds.FileName(path);
        return name.StartsWith(GeneratedStart, StringComparison.OrdinalIgnoreCase)
            || GeneratedEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            || Work.Each(text.Lines).Any(line => line.Contains("<auto", StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc/>
    /// <remarks>A file-based app's, <c>dotnet run app.cs</c>'s: by its <c>#:</c> lines (<see cref="CSharpApps.DirectivesOf"/>).</remarks>
    public string? AppOf(string path, CodeText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return CSharpApps.DirectivesOf(text);
    }

    /// <summary>Why the file at <paramref name="path"/>, parsed as <paramref name="root"/>, is generated code: its name, or the marker a generator writes in the comments it begins with; <see langword="null"/> where it is none.</summary>
    internal static string? Generated(string path, CompilationUnitSyntax root)
    {
        var name = CodeGraphIds.FileName(path);

        if (GeneratedEndings.FirstOrDefault(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) is { } ending)
        {
            return $"its name ends with {name[^ending.Length..]}, as a generator's files are";
        }

        if (name.StartsWith(GeneratedStart, StringComparison.OrdinalIgnoreCase))
        {
            return $"its name begins with {GeneratedStart}, as a build's passing files are";
        }

        return root.GetLeadingTrivia().Any(trivia => (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
            && (trivia.ToString().Contains("<auto-generated", StringComparison.OrdinalIgnoreCase) || trivia.ToString().Contains("<autogenerated", StringComparison.OrdinalIgnoreCase)))
            ? "it begins with a comment marking it <auto-generated>"
            : null;
    }

    /// <summary>What <c>dynamic</c> is to the values a member reads: a type no call on it is bound by.</summary>
    private const string DynamicType = "dynamic";

    /// <summary>The type a member is declared in, as its code sees it.</summary>
    /// <param name="Node">The type's node.</param>
    /// <param name="IdName">The name its id is made of, and its members' ids after it: its qualified name, a file-local type's with its file's path before it.</param>
    /// <param name="Local">Whether it is a file-local type, or declared in one: its file's alone.</param>
    /// <param name="Identifier">Its name as written, without its type parameters: what its constructors are named.</param>
    /// <param name="Inherited">The name of the class it inherits, as its constructors are named; <see langword="null"/> where it inherits none.</param>
    /// <param name="Interface">Whether it is an interface, whose members without a body are prototypes.</param>
    /// <param name="Fields">Its fields, properties, events and primary constructor's parameters, by name, each with its declared type where the file says.</param>
    /// <remarks>
    /// Its type parameters, and the names of the members and type parameters of every type it is declared in, are no part
    /// of it: the reading's one table of the names in scope holds them where the reading stands (<see cref="NamesInScope"/>).
    /// </remarks>
    private sealed record TypeFrame(ExtractNode Node, QualifiedName IdName, bool Local, string Identifier, string? Inherited, bool Interface, IReadOnlyDictionary<string, string?> Fields)
    {
        /// <summary>What each of <see cref="Fields"/> of a .NET collection's type holds (<see cref="Holds"/>), by name.</summary>
        public IReadOnlyDictionary<string, Holding> Held { get; init; } = new Dictionary<string, Holding>(StringComparer.Ordinal);

        /// <summary>The receiver's type of the extension block its members are declared in; <see langword="null"/> outside one.</summary>
        public TypeSyntax? Receiver { get; init; }

        /// <summary>What the block's instance members extend (<see cref="ExtractNode.Extends"/>), as an extension method's <c>this</c> says it (<see cref="Reading.Extended"/>).</summary>
        public string? Extending { get; init; }

        /// <summary>
        /// The parameters among <see cref="Fields"/> - a class's or a struct's primary constructor's - which its members read by their
        /// names as fields, though no member is declared of them.
        /// </summary>
        public IReadOnlySet<string> Captured { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The place of each parameter of its primary constructor, by name: what its members read of one is the type's parameter.</summary>
        public IReadOnlyDictionary<string, int> Primary { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    /// <summary>The type parameters seen where the reading stands: a type the code writes there by one of their names is that type parameter, never a type it names.</summary>
    private interface ITypeParameters
    {
        /// <summary>Whether <paramref name="name"/> is a type parameter seen where the reading stands.</summary>
        bool Contains(string name);

        /// <summary>Whether any type parameter is seen where the reading stands: the code is generic, or in a generic type.</summary>
        bool Any { get; }
    }

    /// <summary>
    /// The names C# looks a simple name up in past a member's own locals, where the reading stands, as the file declares them:
    /// the type parameters, the fields, properties and events, the methods and the nested types of the type whose code it reads
    /// and of every type that type is declared in, at any depth - each member with the type it is declared with and what it
    /// holds -, the receiver of the extension block it reads, and the type parameters of the method, the delegate or the extension
    /// block - one table for the whole file. Each declarer's names are pushed where the reading enters it (<see cref="Enter"/>,
    /// <see cref="Members"/>, <see cref="Received"/>) and popped where it leaves it (<see cref="Leave"/>), a name mapped to its
    /// innermost declarer; so a type nested any depth, or an extension block, costs what its own names add, never a copy of every
    /// name around it.
    /// </summary>
    /// <remarks>
    /// The reading enters and leaves declarers in the order the file nests them (<see cref="Reading.Declare"/>): a type's
    /// members are read while the type is entered, its nested types' among them, and it is left once the last is read. C# looks a
    /// name up in each type with its bases and its other parts before the type around it, which a file no compiler binds does not
    /// say: a member past a type that may hold one of its name so (<see cref="Enter"/>) is a member still, of no type told here,
    /// so the link, which reads bases and parts, says which it is.
    /// </remarks>
    private sealed class NamesInScope : ITypeParameters
    {
        /// <summary>Each name in scope, by what declares it, the innermost last.</summary>
        private readonly Dictionary<string, Declarers> _named = new(StringComparer.Ordinal);

        /// <summary>The names each declarer entered pushed, and how deep the innermost declarer that may hold names the file does not say is from there - none, -1 -, the innermost on top.</summary>
        private readonly Stack<(List<string> Names, int Open)> _entered = new();

        /// <summary>How many type parameters are in scope.</summary>
        private int _typeParameters;

        /// <summary>Whether the file is given the members of a type by a <c>using static</c>.</summary>
        public bool StaticUsing { get; init; }

        /// <summary>
        /// Whether <paramref name="name"/>, written where a type is, is a type parameter of a declarer the reading stands in: the
        /// innermost that declares a type or a type parameter of the name declares it so, as no member hides one there.
        /// </summary>
        public bool Contains(string name) => _named.TryGetValue(name, out var declarers) && declarers.Types is [.., true];

        /// <inheritdoc/>
        public bool Any => _typeParameters > 0;

        /// <summary>How deep the innermost declarer entered that may hold names the file does not say is; -1 where none is.</summary>
        private int Open => _entered.TryPeek(out var top) ? top.Open : -1;

        /// <summary>What declares <paramref name="name"/>, read alone where a value may be: its innermost declarer; <see langword="null"/> where the file has none around the code.</summary>
        private Declarer? Innermost(string name) => _named.TryGetValue(name, out var declarers) ? declarers.Kinds[^1] : null;

        /// <summary>
        /// Whether <paramref name="name"/> may be, where the reading stands, a member the file does not say: of a type nearer the
        /// code than what the file declares it by - or of any around the code, where it declares it by nothing - that has bases or
        /// other parts, or, past every type, one a <c>using static</c> gives.
        /// </summary>
        public bool MayHold(string name) => Innermost(name) is { } declarer ? Open > declarer.Depth : Open >= 0 || StaticUsing;

        /// <summary>Whether <paramref name="name"/>, read alone where a value may be, is a type parameter: the innermost that declares it declares it one.</summary>
        public bool TypeParameter(string name) => Innermost(name) is { Kind: Declares.TypeParameter };

        /// <summary>Whether <paramref name="name"/>, read alone where a value may be, is a type declared inside one the reading stands in, nearer than any member of the name.</summary>
        public bool Type(string name) => Innermost(name) is { Kind: Declares.Type };

        /// <summary>Whether <paramref name="name"/>, read alone, is a parameter its type's members read as a field, no member being declared of it (<see cref="TypeFrame.Captured"/>), or the receiver of the extension block the reading stands in.</summary>
        public bool Captured(string name) => Innermost(name) is { Kind: Declares.Captured };

        /// <summary>
        /// Whether <paramref name="name"/>, read alone as a value, is a member of a type the reading stands in: the innermost
        /// that declares it declares it a field, a property or an event - a parameter read as one -, never a type parameter, a
        /// method or a type.
        /// </summary>
        public bool Member(string name) => Member(name, out _, out _);

        /// <summary>
        /// Whether <paramref name="name"/>, read alone as a value, is a member of a type the reading stands in
        /// (<see cref="Member(string)"/>), with the type it is declared with where the file says (<paramref name="declared"/>)
        /// and what it holds where that is a .NET collection's type (<paramref name="held"/>) - as its own type's code reads it,
        /// so a nested type's code reads a member of a type around it as precisely; neither where a type nearer the code may hold
        /// another of the name the file does not say (<see cref="MayHold"/>), which the link tells.
        /// </summary>
        public bool Member(string name, out string? declared, out Holding? held)
        {
            var member = Innermost(name) is { Kind: Declares.Member or Declares.Captured } found ? found : (Declarer?)null;
            (declared, held) = member is { } told && Open <= told.Depth ? (told.Type, told.Held) : (null, null);
            return member is not null;
        }

        /// <summary>
        /// Enters a declarer whose type parameters <paramref name="list"/> declares (none where it is none): its names are seen until
        /// it is left. A type written with bases that may give it members, or in parts, is <paramref name="open"/>: it may hold
        /// names the file does not say.
        /// </summary>
        public void Enter(TypeParameterListSyntax? list, bool open = false)
        {
            _entered.Push(([], open ? _entered.Count : Open));

            foreach (var parameter in list?.Parameters ?? default)
            {
                Push(parameter.Identifier.ValueText, Declares.TypeParameter);
            }
        }

        /// <summary>
        /// The members of the type entered last, <paramref name="declared"/>: those of <paramref name="frame"/> that hold a value, by name with the
        /// type each is declared with where the file says and what each of a .NET collection's type holds, and its methods and the
        /// types it declares, each once: each seen until it is left.
        /// </summary>
        public void Members(TypeFrame frame, BaseTypeDeclarationSyntax declared)
        {
            foreach (var (name, type) in frame.Fields)
            {
                Push(name, frame.Captured.Contains(name) ? Declares.Captured : Declares.Member, type, frame.Held.GetValueOrDefault(name));
            }

            var said = new HashSet<(string Name, Declares Kind)>();

            foreach (var member in (declared as TypeDeclarationSyntax)?.Members ?? default)
            {
                (string Name, Declares Kind)? names = member switch
                {
                    // An interface's member implemented explicitly is no member read by its name.
                    MethodDeclarationSyntax { ExplicitInterfaceSpecifier: null } method => (method.Identifier.ValueText, Declares.Method),
                    BaseTypeDeclarationSyntax nested => (nested.Identifier.ValueText, Declares.Type),
                    DelegateDeclarationSyntax nested => (nested.Identifier.ValueText, Declares.Type),
                    _ => null,
                };

                if (names is { } one && said.Add(one))
                {
                    Push(one.Name, one.Kind);
                }
            }
        }

        /// <summary>The receiver <paramref name="name"/> of the extension block entered last, of the type <paramref name="type"/> where the file says: its members read it as a field, until it is left.</summary>
        public void Received(string name, string? type) => Push(name, Declares.Captured, type);

        /// <summary>Leaves the declarer entered last: each name it pushed is popped, the one it hid seen again.</summary>
        public void Leave()
        {
            foreach (var name in _entered.Pop().Names)
            {
                Work.Step();
                var declarers = _named[name];
                var kind = declarers.Kinds[^1].Kind;
                declarers.Kinds.RemoveAt(declarers.Kinds.Count - 1);

                if (kind is Declares.TypeParameter or Declares.Type)
                {
                    declarers.Types.RemoveAt(declarers.Types.Count - 1);
                    _typeParameters -= kind == Declares.TypeParameter ? 1 : 0;
                }

                if (declarers.Kinds.Count == 0)
                {
                    _named.Remove(name);
                }
            }
        }

        /// <summary>One name the declarer entered last declares a <paramref name="kind"/>, of <paramref name="type"/> and holding <paramref name="held"/>: seen, over any an outer one declares alike, until it is left.</summary>
        private void Push(string name, Declares kind, string? type = null, Holding? held = null)
        {
            if (name.Length == 0)
            {
                return;
            }

            Work.Step();

            if (!_named.TryGetValue(name, out var declarers))
            {
                _named[name] = declarers = new Declarers();
            }

            declarers.Kinds.Add(new Declarer(kind, type, held, _entered.Count - 1));

            if (kind is Declares.TypeParameter or Declares.Type)
            {
                declarers.Types.Add(kind == Declares.TypeParameter);
                _typeParameters += kind == Declares.TypeParameter ? 1 : 0;
            }

            _entered.Peek().Names.Add(name);
        }

        /// <summary>What a declaration of a name in scope declares it.</summary>
        private enum Declares
        {
            /// <summary>A type parameter.</summary>
            TypeParameter,

            /// <summary>A field, a property or an event.</summary>
            Member,

            /// <summary>A parameter the members of its type read as a field, no member being declared of it, or an extension block's receiver.</summary>
            Captured,

            /// <summary>A method: no value, but where a delegate is made of it.</summary>
            Method,

            /// <summary>A type declared inside the type.</summary>
            Type,
        }

        /// <summary>What declares one name in scope, the innermost last.</summary>
        private sealed class Declarers
        {
            /// <summary>Each declarer of the name, the innermost last.</summary>
            public List<Declarer> Kinds { get; } = [];

            /// <summary>Of each of <see cref="Kinds"/> that declares a type or a type parameter, whether it is a type parameter, the innermost last.</summary>
            public List<bool> Types { get; } = [];
        }

        /// <summary>One declaration of a name in scope.</summary>
        /// <param name="Kind">What it declares.</param>
        /// <param name="Type">Of a member, the type it is declared with where the file says.</param>
        /// <param name="Held">Of a member of a .NET collection's type, what it holds (<see cref="TypeFrame.Held"/>).</param>
        /// <param name="Depth">How many declarers the one that declares it is entered in.</param>
        private readonly record struct Declarer(Declares Kind, string? Type, Holding? Held, int Depth);
    }

    /// <summary>A declaration still to read, with what it is declared in (<see cref="Reading.Declare"/>).</summary>
    /// <param name="Member">The declaration.</param>
    /// <param name="Scope">The qualified name of the namespace or type it is declared in; <see langword="null"/> at a file's level.</param>
    /// <param name="Parent">The node it is declared inside; <see langword="null"/> at a file's level.</param>
    /// <param name="Type">The type it is a member of; <see langword="null"/> outside one.</param>
    /// <param name="Leaves">
    /// Whether it is no declaration but where the reading leaves <paramref name="Member"/> - a type, an extension block - once
    /// every one it holds is read: the names it put in scope go (<see cref="NamesInScope.Leave"/>).
    /// </param>
    private readonly record struct Declaration(MemberDeclarationSyntax Member, QualifiedName? Scope, ExtractNode? Parent, TypeFrame? Type, bool Leaves = false);

    /// <summary>
    /// The values a member's code reads by a name alone where its walk stands - its parameters, variables and local
    /// functions, each seen where C# scopes it, then its type's fields - each value with the type it is declared with where
    /// the file says, and the type parameters a type it writes there may be. The walk tells it where it stands
    /// (<see cref="At"/>), in the order the file writes its code.
    /// </summary>
    /// <remarks>
    /// Each declaration's scope is a span of the text (<see cref="Scopes"/>), and scopes nest as the syntax does: a scope
    /// is entered once the walk reaches its start and left at its end, on a stack, the innermost of a name the one seen.
    /// The walk stands where each node's full span begins, which the tree keeps, as a scope's ends are full spans' too. A
    /// name declared twice in one scope with two types says neither.
    /// </remarks>
    private sealed class Known
    {
        /// <summary>The declarations, by where their scope begins - the outer of two that begin alike first.</summary>
        private readonly List<Local> _declared;

        /// <summary>The scopes the walk stands in, the innermost on top.</summary>
        private readonly Stack<Local> _open = new();

        /// <summary>The declarations seen now, by name, the innermost last.</summary>
        private readonly Dictionary<string, List<Local>> _seen = new(StringComparer.Ordinal);

        /// <summary>The names in scope where the code is declared - its types', its member's type parameters - which no local of it hides from a type's context.</summary>
        private readonly NamesInScope _around;

        /// <summary>How many generic local functions the walk stands in declare each type parameter.</summary>
        private readonly Dictionary<string, int> _localTypeParameters = new(StringComparer.Ordinal);

        /// <summary>How many of <see cref="_declared"/> the walk has reached.</summary>
        private int _reached;

        /// <param name="nodes">The code walked, in the order the file writes it.</param>
        /// <param name="outer">Parameters the code sees but is not part of, seen throughout it: a primary constructor's, to its base's arguments.</param>
        /// <param name="around">The names in scope where the code is declared, which a declared type of a value may be a type parameter of.</param>
        /// <param name="fields">Its type's fields, properties and events.</param>
        public Known(IReadOnlyList<SyntaxNode> nodes, IEnumerable<ParameterSyntax>? outer, NamesInScope around, IReadOnlyDictionary<string, string?> fields)
        {
            Fields = fields;
            _around = around;
            TypeParameters = new Seen(this);

            var declared = new List<Local>();

            foreach (var parameter in outer ?? [])
            {
                Add(declared, parameter.Identifier, parameter.Type, (int.MinValue, int.MaxValue), around, declarer: parameter);
            }

            foreach (var node in nodes)
            {
                Scopes.Declared(node, declared, around);
            }

            _declared = [.. declared.OrderBy(local => local.Start).ThenByDescending(local => local.End)];
        }

        /// <summary>Its type's fields, properties and events, each with the type it is declared with where the file says: what a name written after <c>this</c> is one of.</summary>
        public IReadOnlyDictionary<string, string?> Fields { get; }

        /// <summary>Whether <paramref name="name"/>, read alone, is a parameter the code reads as a field, no member being declared of it (<see cref="NamesInScope.Captured"/>).</summary>
        public bool Captured(string name) => _around.Captured(name);

        /// <summary>What each of <see cref="Fields"/> of a .NET collection's type holds (<see cref="TypeFrame.Held"/>).</summary>
        public IReadOnlyDictionary<string, Holding> FieldsHeld { get; init; } = new Dictionary<string, Holding>(StringComparer.Ordinal);

        /// <summary>
        /// Whether a name the code reads alone, <paramref name="name"/>, is a member of its type's or of a type its type is
        /// declared in - a value, the innermost of what the file declares by the name (<see cref="NamesInScope.Member(string)"/>) -
        /// rather than, written with a capital, a type's name.
        /// </summary>
        public bool Member(string name) => _around.Member(name);

        /// <summary>Whether <paramref name="name"/>, read alone, is a type declared inside the code's type or one around it (<see cref="NamesInScope.Type"/>).</summary>
        public bool Type(string name) => _around.Type(name);

        /// <summary>Whether <paramref name="name"/>, read alone where a value may be, is a type parameter: a local function's the walk stands in, or the innermost of what the file declares by the name (<see cref="NamesInScope.TypeParameter"/>).</summary>
        public bool TypeParameter(string name) => _localTypeParameters.ContainsKey(name) || _around.TypeParameter(name);

        /// <summary>Whether <paramref name="name"/>, read alone, may be a member the file does not say (<see cref="NamesInScope.MayHold"/>).</summary>
        public bool MayHold(string name) => _around.MayHold(name);

        /// <summary>
        /// Whether <paramref name="name"/>, read alone, is a member of its type's or of a type its type is declared in
        /// (<see cref="Member"/>), and the type it is declared with where the file says it, and says that member it is
        /// (<see cref="NamesInScope.Member(string, out string?, out Holding?)"/>).
        /// </summary>
        public bool Field(string name, out string? declared) => _around.Member(name, out declared, out _);

        /// <summary>
        /// The type parameters seen where the walk stands - its types' and its member's (<see cref="NamesInScope"/>), and those
        /// each generic local function it stands in declares - which no type the code writes there names: a view that follows
        /// the walk, read where it stands.
        /// </summary>
        public ITypeParameters TypeParameters { get; }

        /// <summary>Stands the walk at <paramref name="position"/>: the scopes it has left are closed, and those it has reached opened.</summary>
        public void At(int position)
        {
            while (_open.TryPeek(out var top) && top.End <= position)
            {
                _open.Pop();

                if (top.TypeParameter)
                {
                    Closed(top.Name);
                    continue;
                }

                var seen = _seen[top.Name];
                seen.RemoveAt(seen.LastIndexOf(top));
            }

            while (_reached < _declared.Count && _declared[_reached].Start <= position)
            {
                var entering = _declared[_reached++];

                if (entering.End <= position)
                {
                    continue;
                }

                // A local function's type parameter is no value: it is seen as a type parameter, on the same stack.
                if (entering.TypeParameter)
                {
                    Opened(entering.Name);
                    _open.Push(entering);
                    continue;
                }

                if (!_seen.TryGetValue(entering.Name, out var seen))
                {
                    _seen[entering.Name] = seen = [];
                }

                // One name declared twice in one scope is one local, of no type where its two say two, and given neither's value.
                if (seen.Count > 0 && seen[^1] is { } same && same.Start == entering.Start && same.End == entering.End)
                {
                    if (same.Type != entering.Type)
                    {
                        same.Type = null;
                    }

                    if (same.Held != entering.Held)
                    {
                        same.Held = null;
                    }

                    same.Value = null;
                    continue;
                }

                seen.Add(entering);
                _open.Push(entering);
            }
        }

        /// <summary>One more generic local function the walk stands in declares the type parameter <paramref name="name"/>.</summary>
        private void Opened(string name) => _localTypeParameters[name] = _localTypeParameters.GetValueOrDefault(name) + 1;

        /// <summary>The walk has left one generic local function that declares the type parameter <paramref name="name"/>.</summary>
        private void Closed(string name)
        {
            if (--_localTypeParameters[name] == 0)
            {
                _localTypeParameters.Remove(name);
            }
        }

        /// <summary>The type parameters seen where a walk stands (<see cref="TypeParameters"/>): a local function's, then the table's.</summary>
        private sealed class Seen(Known known) : ITypeParameters
        {
            /// <inheritdoc/>
            public bool Contains(string name) => known._localTypeParameters.ContainsKey(name) || known._around.Contains(name);

            /// <inheritdoc/>
            public bool Any => known._localTypeParameters.Count > 0 || known._around.Any;
        }

        /// <summary>Whether <paramref name="name"/> is a parameter or a variable seen where the walk stands, and the type it is declared with where the file says.</summary>
        public bool Local(string name, out string? declared)
        {
            declared = null;

            if (!_seen.TryGetValue(name, out var seen) || seen.Count == 0 || seen[^1].Function)
            {
                return false;
            }

            declared = seen[^1].Type;
            return true;
        }

        /// <summary>
        /// What a variable <paramref name="name"/> seen where the walk stands, of no type the file says, is given where it is
        /// declared - a <c>var</c>'s initializer, what a pattern that declares it tests - and whose type it is so;
        /// <see langword="null"/> where it is no such variable, or is given none.
        /// </summary>
        public ExpressionSyntax? ValueOf(string name)
            => _seen.TryGetValue(name, out var seen) && seen.Count > 0 && !seen[^1].Function && seen[^1].Type is null ? seen[^1].Value : null;

        /// <summary>Whether <paramref name="name"/> is a local function seen where the walk stands: what it calls, its member calls.</summary>
        public bool Function(string name) => _seen.TryGetValue(name, out var seen) && seen.Count > 0 && seen[^1].Function;

        /// <summary>The syntax that declares what <paramref name="name"/> is where the walk stands - a parameter, a variable, a local function - none where it is no local's.</summary>
        public SyntaxNode? DeclarerOf(string name) => _seen.TryGetValue(name, out var seen) && seen.Count > 0 ? seen[^1].Declarer : null;

        /// <summary>Whether <paramref name="name"/> is a value the member reads, and the type it is declared with where the file says.</summary>
        public bool TryGet(string name, out string? declared) => Local(name, out declared) || Field(name, out declared);

        /// <summary>
        /// What the value <paramref name="name"/> holds, where it is declared of a .NET collection's type
        /// (<see cref="Holds"/>): the variable or parameter seen where the walk stands, else the field - the innermost
        /// type's around the code that declares it, where the file says it is that one (<see cref="Field"/>), its type's alone where it is named
        /// through <c>this</c> (<paramref name="throughThis"/>); <see langword="null"/> where it is of any other type, or none
        /// the file says.
        /// </summary>
        public Holding? HeldBy(string name, bool throughThis)
            => !throughThis && _seen.TryGetValue(name, out var seen) && seen.Count > 0 ? (seen[^1].Function ? null : seen[^1].Held)
                : throughThis ? FieldsHeld.GetValueOrDefault(name)
                : _around.Member(name, out _, out var held) ? held : null;

        /// <summary>
        /// A declaration of <paramref name="identifier"/>, of <paramref name="written"/>'s type where the file says one, seen in
        /// <paramref name="scope"/>, given <paramref name="value"/> where it is declared, which says its type where the file does not.
        /// </summary>
        public static void Add(List<Local> declared, SyntaxToken identifier, TypeSyntax? written, (int Start, int End) scope, ITypeParameters typeParameters, bool function = false, ExpressionSyntax? value = null, SyntaxNode? declarer = null)
        {
            if (identifier.ValueText is { Length: > 0 } name)
            {
                declared.Add(new Local(name, scope.Start, scope.End, written is null ? null : ValueKey(written, typeParameters), function, typeParameter: false)
                {
                    Value = value,
                    Held = Holds(written, typeParameters),
                    Declarer = declarer,
                });
            }
        }

        /// <summary>Each type parameter <paramref name="list"/> declares, seen in <paramref name="scope"/>; none where it is none.</summary>
        public static void AddTypeParameters(List<Local> declared, TypeParameterListSyntax? list, (int Start, int End) scope)
        {
            foreach (var parameter in list?.Parameters ?? default)
            {
                if (parameter.Identifier.ValueText is { Length: > 0 } name)
                {
                    declared.Add(new Local(name, scope.Start, scope.End, type: null, function: false, typeParameter: true));
                }
            }
        }
    }

    /// <summary>A parameter, a variable, a local function or a local function's type parameter, and the span of the text it is seen in.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="start">Where its scope begins.</param>
    /// <param name="end">Where its scope ends: past its last character.</param>
    /// <param name="type">The type it is declared with where the file says.</param>
    /// <param name="function">Whether it is a local function.</param>
    /// <param name="typeParameter">Whether it is a type parameter a local function declares, which names a type and no value.</param>
    private sealed class Local(string name, int start, int end, string? type, bool function, bool typeParameter)
    {
        public string Name { get; } = name;

        public int Start { get; } = start;

        public int End { get; } = end;

        public string? Type { get; set; } = type;

        public bool Function { get; } = function;

        public bool TypeParameter { get; } = typeParameter;

        /// <summary>What it is given where it is declared, whose type it is of where the file says none (<see cref="Known.ValueOf"/>).</summary>
        public ExpressionSyntax? Value { get; set; }

        /// <summary>What it holds, where it is declared of a .NET collection's type (<see cref="Holds"/>).</summary>
        public Holding? Held { get; set; }

        /// <summary>The syntax that declares it: a parameter, a variable, a local function; none where nothing in the walk does.</summary>
        public SyntaxNode? Declarer { get; init; }
    }

    /// <summary>
    /// One walk of a member's code as it is read: the node its references are made from, what its names are where it
    /// stands, and what it has read of the chains its receivers write - each node's chain, the use made for each member a
    /// chain reads, each chain's top and dynamic root - kept, so a chain of any length is read once whatever reads it.
    /// </summary>
    private sealed class Walked(ExtractNode from, IReadOnlyList<SyntaxNode> nodes, Known known)
    {
        /// <summary>The node the walk's references are made from where it stands: the member's, or a delegate's inside it (<see cref="Delegates"/>).</summary>
        public ExtractNode From { get; set; } = from;

        /// <summary>The member the walk reads.</summary>
        public ExtractNode Member { get; } = from;

        /// <summary>The node of each delegate the code makes that is one of its own: each lambda, each local function.</summary>
        public Dictionary<SyntaxNode, ExtractNode> Delegates { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The deconstruction each part of a deconstruction's left side is of, by its syntax: none where it is part of none - each climbed once.</summary>
        public Dictionary<SyntaxNode, SyntaxNode?> Taken { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The type the code walked is of; none outside one.</summary>
        public TypeFrame? Type { get; init; }

        /// <summary>The semantic model of the walk's file, where its compiler binds it (<see cref="CSharpReadSites.Model"/>); null where none does.</summary>
        public SemanticModel? Model { get; init; }

        public Known Known { get; } = known;

        /// <summary>The nodes the walk reads: a use is made of a member it reads alone.</summary>
        public HashSet<SyntaxNode> Nodes { get; } = new(nodes, ReferenceEqualityComparer.Instance);

        /// <summary>Each node's chain of names (<see cref="Reading.ChainOf"/>), none where it writes none.</summary>
        public Dictionary<ExpressionSyntax, Chain?> Chains { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The use made for each member access, and whether its qualifier writes its receiver's chain; none where none is made.</summary>
        public Dictionary<MemberAccessExpressionSyntax, (int Index, bool Writes)?> Uses { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The call made for each invocation, by its place among the references; none where none is made (<see cref="Reading.Called"/>).</summary>
        public Dictionary<InvocationExpressionSyntax, int?> Calls { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Of each invocation, the call made for it where nothing it is written with can make what it returns a type of the
        /// repository's; none where something can (<see cref="Reading.Returned"/>).
        /// </summary>
        public Dictionary<InvocationExpressionSyntax, int?> Returns { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The dynamic value each receiver's chain begins at, none where it begins at none (<see cref="Reading.DynamicRoot"/>).</summary>
        public Dictionary<ExpressionSyntax, string?> Roots { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The member access each node's chain ends at (<see cref="Reading.Top"/>).</summary>
        public Dictionary<SyntaxNode, SyntaxNode> Tops { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The nodes a climb to a chain's top passes, kept for one climb at a time.</summary>
        public List<SyntaxNode> Climbed { get; } = [];

        /// <summary>The nodes a read down a chain passes, kept for one read at a time.</summary>
        public List<ExpressionSyntax> Down { get; } = [];

        /// <summary>The nodes a read down to a dynamic root passes, kept for one read at a time.</summary>
        public List<ExpressionSyntax> Rooted { get; } = [];
    }

    /// <summary>The chain of names a receiver writes - <c>a.b.c</c> - as read from its end (<see cref="Reading.ChainOf"/>).</summary>
    /// <param name="Head">Its first name.</param>
    /// <param name="Count">How many names it writes.</param>
    /// <param name="ThroughThis">Whether <c>this.</c> is written before it.</param>
    /// <param name="Generic">Whether a name of it is given type arguments, and so is a type's.</param>
    /// <param name="Last">Its last name.</param>
    /// <param name="Before">What writes the names before its last; <see langword="null"/> where it writes one.</param>
    private sealed record Chain(string Head, int Count, bool ThroughThis, bool Generic, string Last, ExpressionSyntax? Before)
    {
        /// <summary>The member access that writes its last name, whose use a chain written as links links to; none for a qualified name's.</summary>
        public MemberAccessExpressionSyntax? Access { get; init; }
    }

    /// <summary>
    /// Where C# scopes what a declaration declares, as a span of the text: a parameter its member's, lambda's or local
    /// function's; a local, a local function and a variable an expression declares - a pattern's, an <c>out</c> one -
    /// the statements they stand among, a switch's sections one span for them all, or, where a statement declares it as a
    /// loop, a <c>using</c>, a <c>fixed</c> or a <c>while</c>'s condition does, that statement; a variable a switch arm, a
    /// case label, a catch's filter, a lambda's or a member's expression, a query clause, an initializer or an attribute
    /// declares, that; a loop's, a catch's and a query's range variables theirs, a range variable from the end of the
    /// clause that declares it.
    /// </summary>
    private static class Scopes
    {
        /// <summary>What <paramref name="node"/> declares, each added to <paramref name="declared"/> with its scope; nothing where it declares none.</summary>
        public static void Declared(SyntaxNode node, List<Local> declared, ITypeParameters typeParameters)
        {
            switch (node)
            {
                case ParameterSyntax parameter:
                    Known.Add(declared, parameter.Identifier, parameter.Type, Span(parameter.Parent is BaseParameterListSyntax list ? list.Parent ?? list : parameter.Parent ?? parameter), typeParameters, declarer: parameter);
                    break;

                case VariableDeclarationSyntax declaration:
                {
                    var scope = declaration.Parent switch
                    {
                        LocalDeclarationStatementSyntax statement => Statements(statement),
                        { } holder => Span(holder),
                        null => Span(declaration),
                    };

                    foreach (var variable in declaration.Variables)
                    {
                        Known.Add(declared, variable.Identifier, declaration.Type.IsVar ? Inferred(variable.Initializer?.Value) : declaration.Type, scope, typeParameters, value: declaration.Type.IsVar ? variable.Initializer?.Value : null, declarer: variable);
                    }

                    break;
                }

                // What a pattern of no type declares - x is { } held, x is var held, x is not { } held, a switch's arm's
                // { } held - is what it tests, of its type, as C# types it: the value its pattern stands for (TestedBy). An out
                // variable of no type a TryGetValue gives - out var held - is given the argument it is, which says what of the
                // receiver's it holds (Holder).
                case SingleVariableDesignationSyntax designation:
                {
                    var tested = designation.Parent is RecursivePatternSyntax { Type: null } or VarPatternSyntax ? TestedBy((PatternSyntax)designation.Parent)
                        : designation.Parent is DeclarationExpressionSyntax { Type.IsVar: true } given && Holder(given) is not null ? given
                        : null;

                    Known.Add(declared, designation.Identifier, designation.Parent switch
                    {
                        DeclarationExpressionSyntax written => written.Type,
                        DeclarationPatternSyntax written => written.Type,
                        RecursivePatternSyntax { Type: { } written } => written,
                        _ => Inferred(tested),
                    }, Expressed(designation), typeParameters, value: tested, declarer: designation);
                    break;
                }

                // A loop's variable of no type the file says is each item of what it walks (Walks).
                case ForEachStatementSyntax loop:
                    Known.Add(declared, loop.Identifier, loop.Type, Span(loop), typeParameters, value: loop.Type.IsVar ? loop.Expression : null, declarer: loop);
                    break;

                case CatchDeclarationSyntax caught:
                    Known.Add(declared, caught.Identifier, caught.Type, Span(caught.Parent ?? caught), typeParameters);
                    break;

                // A generic local function's type parameters are seen over all of it: its return type, its parameters,
                // its constraints and its body.
                case LocalFunctionStatementSyntax function:
                    Known.Add(declared, function.Identifier, null, Statements(function), typeParameters, function: true, declarer: function);
                    Known.AddTypeParameters(declared, function.TypeParameterList, Span(function));
                    break;

                case FromClauseSyntax clause:
                    Known.Add(declared, clause.Identifier, clause.Type, (clause.Expression.FullSpan.End, QueryEnd(clause)), typeParameters, value: clause.Type is null ? clause.Expression : null);
                    break;

                case LetClauseSyntax clause:
                    Known.Add(declared, clause.Identifier, null, (clause.FullSpan.End, QueryEnd(clause)), typeParameters);
                    break;

                // A join's variable is seen by what it is joined on, and on through the query where no into renames it.
                case JoinClauseSyntax clause:
                    Known.Add(declared, clause.Identifier, clause.Type, (clause.InExpression.FullSpan.End, clause.Into is { } into ? into.FullSpan.Start : QueryEnd(clause)), typeParameters, value: clause.Type is null ? clause.InExpression : null);
                    break;

                case JoinIntoClauseSyntax clause:
                    Known.Add(declared, clause.Identifier, null, (clause.FullSpan.End, clause.Parent is JoinClauseSyntax join ? QueryEnd(join) : clause.FullSpan.End), typeParameters);
                    break;

                case QueryContinuationSyntax clause:
                    Known.Add(declared, clause.Identifier, null, (clause.Identifier.FullSpan.End, clause.FullSpan.End), typeParameters);
                    break;
            }
        }

        /// <summary>
        /// The scope of a variable an expression declares - a pattern's, an <c>out</c> one, a deconstruction's: the first
        /// of what holds it that scopes one, climbed to on a loop.
        /// </summary>
        private static (int Start, int End) Expressed(SyntaxNode designation)
        {
            for (var at = designation.Parent; at is not null; at = at.Parent)
            {
                switch (at)
                {
                    // A loop's, a using's and a fixed's head, and a while's condition, scope theirs to the statement; any
                    // other statement's - an if's condition among them - to the statements it stands among.
                    case WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax or UsingStatementSyntax or FixedStatementSyntax:
                        return Span(at);

                    case StatementSyntax statement:
                        return Statements(statement);

                    case SwitchExpressionArmSyntax or CatchClauseSyntax or AnonymousFunctionExpressionSyntax or QueryClauseSyntax or SelectOrGroupClauseSyntax or AttributeSyntax or PrimaryConstructorBaseTypeSyntax or MemberDeclarationSyntax:
                        return Span(at);

                    // A case label's variables are its section's.
                    case SwitchLabelSyntax label:
                        return Span(label.Parent ?? label);

                    // An expression body's are its member's, a constructor's initializer's its constructor's.
                    case ArrowExpressionClauseSyntax or ConstructorInitializerSyntax:
                        return Span(at.Parent ?? at);

                    // A field's, a property's, a parameter's and an enum member's initializer scopes its own; a local's is
                    // its statement's.
                    case EqualsValueClauseSyntax value when value.Parent is not VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: not BaseFieldDeclarationSyntax } }:
                        return Span(value);
                }
            }

            return (int.MinValue, int.MaxValue);
        }

        /// <summary>
        /// The span of the statements <paramref name="statement"/> stands among - past any labels it has: a block's, a
        /// switch's sections' together, the file's top for a top-level one; an embedded one - a loop's or an if's statement
        /// that is no block - its own.
        /// </summary>
        private static (int Start, int End) Statements(SyntaxNode statement)
        {
            var at = statement;

            while (at.Parent is LabeledStatementSyntax labeled)
            {
                at = labeled;
            }

            return at.Parent switch
            {
                BlockSyntax block => Span(block),
                SwitchSectionSyntax { Parent: SwitchStatementSyntax switched } => (switched.OpenBraceToken.FullSpan.Start, switched.FullSpan.End),
                GlobalStatementSyntax => (int.MinValue, int.MaxValue),
                _ => Span(at),
            };
        }

        /// <summary>Where the query body a clause is part of selects, past which its range variables are seen no more: a continuation's into begins anew.</summary>
        private static int QueryEnd(SyntaxNode clause) => clause.Parent switch
        {
            QueryBodySyntax body => body.SelectOrGroup.FullSpan.End,
            QueryExpressionSyntax query => query.Body.SelectOrGroup.FullSpan.End,
            _ => clause.FullSpan.End,
        };

        /// <summary>
        /// <paramref name="node"/>'s full span, the trivia about it with it: the tree keeps where a node begins and how wide
        /// it is, while its span's ends are found down its first and its last token, as deep as it nests.
        /// </summary>
        private static (int Start, int End) Span(SyntaxNode node) => (node.FullSpan.Start, node.FullSpan.End);
    }

    /// <summary>One file's reading: what it declares, imports, references and cannot bind, gathered as its tree is walked, each declaration's id made by <c>ids</c>.</summary>
    private sealed class Reading(CSharpIds ids, string path, CodeLineIndex lines, CompilationUnitSyntax root, IReadOnlyList<UsingDirectiveSyntax> usings, CSharpPaths paths, CSharpMarks marks, CSharpReadSites? sites = null)
    {
        /// <summary>What makes a use one of a fixture a name alone says, wherever a C# file declares it.</summary>
        private static readonly ExtractQualifier Shared = new(CodeQualifierKinds.Fixture, Name);

        private readonly List<ExtractNode> _nodes = [];
        private readonly Dictionary<QualifiedName, ExtractScope> _scopes = new();

        /// <summary>The names in scope where the reading stands (<see cref="NamesInScope"/>): its types', and its member's type parameters.</summary>
        private readonly NamesInScope _inScope = new() { StaticUsing = usings.Any(directive => directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)) };
        private readonly List<ExtractImport> _imports = [];
        private readonly List<ExtractReference> _references = [];
        private readonly List<ExtractDynamic> _dynamic = [];
        private readonly ExtractLiterals _literals = new();
        /// <summary>Whether the file is read to be compared, so each declaration's own code is read too (<see cref="CodeFileInput.Compared"/>).</summary>
        public bool Compared { get; init; }

        /// <summary>Whether the file's declarations alone are read, none of their code (<see cref="CSharpExtractor.Heads"/>).</summary>
        public bool Heads { get; init; }

        /// <summary>Each syntax that declares a node, with its id, where the file is read to be compared.</summary>
        private readonly List<(SyntaxNode Syntax, QualifiedName Id)> _declares = [];

        /// <summary>Where each string literal a walk read is kept among the literals, for a read to bind what it names (<see cref="Bind"/>).</summary>
        private readonly Dictionary<SyntaxNode, (int Literal, int Place)> _literalsAt = new(ReferenceEqualityComparer.Instance);

        /// <summary>What each alias the file's using directives declare stands for, as they write it, by its name: each, where namespaces declare one name twice.</summary>
        private readonly ILookup<string, TypeSyntax> _aliases = usings
            .Where(directive => directive.Alias is not null)
            .ToLookup(directive => directive.Alias!.Name.Identifier.ValueText, directive => directive.NamespaceOrType, StringComparer.Ordinal);

        /// <summary>The index in the nodes of each namespace's and type's first node, by its id, kind and parent: where a later part of it runs on.</summary>
        private readonly Dictionary<(QualifiedName Id, string Kind, QualifiedName? Parent), int> _parts = [];

        /// <summary>The class each type of the file inherits, by the type's id, as its constructors are named: a partial type's base list may be on another part.</summary>
        private readonly Dictionary<QualifiedName, string> _inherited = new();

        /// <summary>What the parts of each type say of it together, by its id, put on its node once all are read.</summary>
        private readonly Dictionary<QualifiedName, CSharpTypeMarks> _types = new();

        /// <summary>The one type that declares each of the file's constants, by the constant's name; none where several do.</summary>
        private readonly Dictionary<string, string?> _declaring = new(StringComparer.Ordinal);

        /// <summary>Each constant the file's types declare, by its type's and its own name, with its text in quotes (<see cref="Quoted"/>) where the file writes that out: found the first time a constant names a collection, and held once however many say it.</summary>
        private Dictionary<(string Type, string Name), string?>? _constants;

        /// <summary>The names of the types and delegates the file declares (<see cref="DeclaredTypes"/>), once read.</summary>
        private HashSet<string>? _declaredTypes;

        /// <summary>The delegate types the file declares, by name: a variable of one is called only through the delegate.</summary>
        private readonly HashSet<string> _delegates = root.DescendantNodes(node => node is not BlockSyntax).OfType<DelegateDeclarationSyntax>()
            .Select(declared => declared.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);

        public FileExtract Read()
        {
            foreach (var directive in root.Usings)
            {
                Import(directive);
            }

            if (root.AttributeLists.Count > 0)
            {
                UnitAttributes();
            }

            if (root.Members.OfType<GlobalStatementSyntax>().ToList() is { Count: > 0 } statements)
            {
                TopLevel(statements);
            }

            Declare(root.Members.Where(member => member is not GlobalStatementSyntax).Select(member => new Declaration(member, Scope: null, Parent: null, Type: null)));
            LeftOut();

            var own = Compared ? new CSharpOwnCode(_declares) : null;

            return new FileExtract([.. _nodes.Select(Settled)])
            {
                Codes = own?.Read(),
                CodeOutside = own is null ? null : CSharpOwnCode.Outside(root),
                CodeOrders = own?.Orders(),
                InstancesByValue = true,
                Scopes = [.. _scopes.Values],
                Imports = _imports,
                References = _references,
                Generated = Generated(),
                Dynamic = _dynamic,
                                Literals = _literals.Kept(),
                Paths = paths.Made,
            }.LeavingOut(_leftOut);
        }

        /// <summary><paramref name="node"/> with what only the whole file says: a type's with what all its parts say of it, a test with its type's tags.</summary>
        private ExtractNode Settled(ExtractNode node)
            => _types.TryGetValue(node.Id, out var type) ? type.Marked(node)
                : node is { Listed: not null, Parent: { } parent } && _types.TryGetValue(parent, out var holder) ? holder.Tagged(node)
                : node;

        /// <summary>
        /// Each branch of a directive the parse leaves out that holds more than white space, marked where that begins: code
        /// that is no part of the extract, but for the names it writes (<see cref="FileExtract.LeftOut"/>). What is read of the tree is what holds a directive alone.
        /// </summary>
        private void LeftOut()
        {
            // The parser begins another piece at each line a # begins, one of a string's own among them: the names are read of the whole, to the directive that ends the branch.
            var (branch, first) = (new StringBuilder(), 0);

            foreach (var trivia in root.DescendantTrivia(node => node.ContainsDirectives))
            {
                if (trivia.IsDirective && trivia.GetStructure() is DirectiveTriviaSyntax { IsActive: true })
                {
                    Told();
                }
                else if (trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                {
                    first = branch.Length == 0 ? Line(trivia.FullSpan.Start) : first;
                    var text = trivia.ToFullString();
                    var blank = text.AsSpan().IndexOfAnyExcept(" \t\r\n");
                    _ = branch.Append(text);

                    if (blank >= 0)
                    {
                        _dynamic.Add(new ExtractDynamic(Line(trivia.FullSpan.Start + blank), "code under a preprocessor branch the parse does not take", LeftOutBranch) { Unread = true });
                    }
                }
                else if (branch.Length > 0)
                {
                    _ = branch.Append(trivia.ToFullString());
                }
            }

            Told();

            void Told()
            {
                _leftOut.AddRange(NamesIn(branch.ToString()).Select(name => (first + name.Line - 1, name.Name)));
                _ = branch.Clear();
            }
        }

        /// <summary>The names the branches left out write, each with the line it stands on.</summary>
        private readonly List<(int Line, string Name)> _leftOut = [];

        /// <summary>
        /// The attributes of the assembly and the module, as a member of the file's own over their lines, by a name no code
        /// writes: what they name, read and hold is its, and it is run for the file's project.
        /// </summary>
        private void UnitAttributes()
        {
            const string Unit = "[assembly]";

            var node = Add(new ExtractNode(Id($"{path}:{Unit}"), CodeNodeKinds.Member, Unit, Unit, Line(root.AttributeLists[0].SpanStart), EndLine(root.AttributeLists[^1]), "assembly and module attributes")
            {
                SubKind = "attributes",
                WithProject = true,
            });

            foreach (var list in root.AttributeLists)
            {
                Declares(list, node.Id);
            }

            Attributes(node, root.AttributeLists, _inScope);
            Walk(node, type: null, root.AttributeLists);
        }

        /// <summary>
        /// The xUnit collection <paramref name="node"/>, the type <paramref name="declared"/> declares or is a part of, is of or
        /// defines, where an attribute says it by a name: a use of the fixture so named, and a reference to the type whose
        /// constant says it, which most often defines it; or the fixture itself, over that attribute's lines - so a change of
        /// the rest of the type is the type's - which names the type, and what its bases are made with: the first does, and
        /// each other names the first, so any number of them costs what they write. Of a file its compiler binds, a use is bound to
        /// each fixture its compilation defines by the name the compiler reads of the constant (<see cref="CSharpReadSites.Collected"/>),
        /// as the framework joins them, never by a name the file writes. A type no other assembly is given defines none - xUnit
        /// lists the exported types of a test assembly alone. A collection is said by a type too - xUnit v3's typeof or type
        /// argument, and a definition that says no name, of its own type - as a fixture named by the type's name in typeof (no
        /// member is named so); of a bound file, a use so is bound to each fixture its type's definitions make, of whatever
        /// name, and to the type itself where it says none: the framework makes a collection of that type whether or not it
        /// defines one (<see cref="CSharpReadSites.Collected"/>, a key of either: <see cref="CollectionKey"/>) - the collection a
        /// use is of read of the compiler's reading of the attribute (<see cref="CSharpReadSites.CollectionSaid"/>), as a base's
        /// is. Of a bound file, a class is in the collections its bases
        /// say too, as reflection gives the framework the attributes a class inherits (<see cref="CSharpReadSites.InheritedCollections"/>):
        /// a use of each, at the class's name, bound as one the class says itself.
        /// </summary>
        private void Collections(ExtractNode node, QualifiedName idName, BaseTypeDeclarationSyntax declared, ITypeParameters typeParameters)
        {
            ExtractNode? first = null;

            foreach (var attribute in declared.AttributeLists.SelectMany(list => list.Attributes))
            {
                var named = marks.FrameworkNameOf(attribute);
                var defines = named == "CollectionDefinition";
                var written = attribute.ArgumentList?.Arguments.FirstOrDefault(argument => argument.NameEquals is null)?.Expression;
                var typed = defines ? null : written is TypeOfExpressionSyntax of ? of.Type : written is null ? TypeArguments(attribute.Name).FirstOrDefault() : null;

                // A collection a type no other assembly is given defines is none: its framework lists the exported types alone.
                if ((!defines && named != "Collection") || (written is null && !defines && typed is null) || (defines && !(sites?.IsExported(declared) ?? MayBeExported(declared))))
                {
                    continue;
                }

                var line = Line(attribute.SpanStart);

                // Of a bound file, a use is of the collection the compiler reads the attribute to say, by the one reader of
                // what a collection attribute says, a base's alike; its name and its line are the attribute's as written.
                if (typed is not null)
                {
                    if (NameOf(typed) is { } type)
                    {
                        var use = Refer(new ExtractReference(node.Id, CodeEdgeKinds.Uses, ByType(CSharpExtractor.Plain(type.Name)), line) { Qualifier = Shared }, site: null);
                        sites?.Collected.Add(use, sites.CollectionSaid(attribute));
                    }

                    continue;
                }

                var collection = written is null || !defines ? null : sites?.Constant(written);

                foreach (var name in written is null ? [ByType(declared.Identifier.ValueText)] : CollectionNames(written, declared.Identifier.ValueText))
                {
                    if (!defines)
                    {
                        var use = Refer(new ExtractReference(node.Id, CodeEdgeKinds.Uses, name, line) { Qualifier = Shared }, site: null);
                        sites?.Collected.Add(use, sites.CollectionSaid(attribute));
                        continue;
                    }

                    var fixture = Add(new ExtractNode(Id(idName.Under(name)), CodeNodeKinds.Member, name, node.Qualified.Under(name), line, EndLine(attribute), ExtractText.Signature(ExtractText.Flat(attribute.ToString())))
                    {
                        SubKind = CodeSubKinds.Fixture,
                        Scope = node.Qualified,
                        Parent = node.Id,
                    });

                    if (collection is not null)
                    {
                        sites!.Collections.Add((CollectionKey.ByName(collection), fixture.Id));
                    }

                    if (sites?.TypeOf(null, attribute) is { } definition)
                    {
                        sites.Collections.Add((CollectionKey.ByType(definition), fixture.Id));
                    }

                    Refer(new ExtractReference(fixture.Id, CodeEdgeKinds.References, node.Name, line) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Own, node.Id), Targets = Own(node) }, site: null);

                    if (first is not null)
                    {
                        Refer(new ExtractReference(fixture.Id, CodeEdgeKinds.References, first.Name, line) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Own, first.Id), Targets = Own(first) }, site: null);
                        continue;
                    }

                    first = fixture;

                    foreach (var made in declared.BaseList?.Types ?? default)
                    {
                        Arguments(fixture, made.Type, typeParameters);
                    }
                }

                if (!defines && written is MemberAccessExpressionSyntax access && Written(access.Expression) is { } holder)
                {
                    var dot = holder.LastIndexOf('.');
                    Reference(node, CodeEdgeKinds.References, holder[(dot + 1)..], dot < 0 ? null : QualifiedName.Of(holder[..dot]), line, access.Expression);
                }
            }

            // A class is in the collections its bases say, as reflection gives the framework the attributes they bear.
            foreach (var said in sites?.InheritedCollections(declared) ?? [])
            {
                var line = Line(declared.Identifier.SpanStart);

                if ((said.Type is { } type ? ByType(CSharpExtractor.Plain(type.Name)) : Quoted(said.Name)) is { } name)
                {
                    sites!.Collected.Add(Refer(new ExtractReference(node.Id, CodeEdgeKinds.Uses, name, line) { Qualifier = Shared }, site: null), said);
                }
            }
        }

        /// <summary>
        /// What the collection <paramref name="written"/>, in an attribute of the type <paramref name="type"/>, says is found by:
        /// the constant that says it, after its type's name - so one another file declares is found by it alone - and its own
        /// name in its quotes, where the file writes that out, there or at the constant. No member of a type is named so.
        /// </summary>
        private List<string> CollectionNames(ExpressionSyntax written, string type)
        {
            var names = new List<string>();
            string? quoted;

            if (ConstantOf(written, type) is { } constant)
            {
                names.Add($"{constant.Type}.{constant.Name}");
                quoted = Constants().GetValueOrDefault(constant);
            }
            else
            {
                quoted = Quoted(paths.Constant(written));
            }

            if (quoted is not null)
            {
                names.Add(quoted);
            }

            return names;
        }

        /// <summary>The name of the fixture of the collection a type of the name <paramref name="type"/> is: the type's name in typeof, which no member is named.</summary>
        private static string ByType(string type) => $"typeof({type})";

        /// <summary>
        /// Whether the type <paramref name="declared"/> declares may be public, as each type it is declared in may - what its file
        /// alone says: a part of a partial type that says no access may be made public by another part, and a type an interface
        /// declares is public unless it says otherwise.
        /// </summary>
        private static bool MayBeExported(BaseTypeDeclarationSyntax declared)
        {
            for (SyntaxNode? at = declared; at is BaseTypeDeclarationSyntax type; at = at.Parent)
            {
                var access = type.Modifiers.Where(modifier => modifier.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword or SyntaxKind.PrivateKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.FileKeyword).ToList();

                if (access.Count > 0 ? !access.TrueForAll(modifier => modifier.IsKind(SyntaxKind.PublicKeyword)) : !type.Modifiers.Any(SyntaxKind.PartialKeyword) && type.Parent is not InterfaceDeclarationSyntax)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary><paramref name="text"/> in quotes, as no name a C# file declares is; <see langword="null"/> where it is empty, or none.</summary>
        private static string? Quoted(string? text) => text is { Length: > 0 } ? ExtractText.Whole(SymbolDisplay.FormatLiteral(text, quote: true)) : null;

        /// <summary>
        /// The constant <paramref name="written"/> names, by its type's and its own name: a member of the type written before
        /// it, or by its name alone one of <paramref name="type"/>, else of the one type of the file that declares it;
        /// <see langword="null"/> where it names none.
        /// </summary>
        private (string Type, string Name)? ConstantOf(ExpressionSyntax written, string type)
        {
            switch (written)
            {
                case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && LastName(access.Expression) is { Length: > 0 } holder && access.Name.Identifier.ValueText.Length > 0:
                    return (holder, access.Name.Identifier.ValueText);

                case IdentifierNameSyntax name when Constants().ContainsKey((type, name.Identifier.ValueText)):
                    return (type, name.Identifier.ValueText);

                case IdentifierNameSyntax name when _declaring.GetValueOrDefault(name.Identifier.ValueText) is { } declaring:
                    return (declaring, name.Identifier.ValueText);

                default:
                    return null;
            }
        }

        /// <summary>The constants the file's types declare (<see cref="_constants"/>), and which type alone declares each (<see cref="_declaring"/>), found once.</summary>
        private Dictionary<(string Type, string Name), string?> Constants()
        {
            if (_constants is not null)
            {
                return _constants;
            }

            _constants = new Dictionary<(string Type, string Name), string?>();

            foreach (var field in root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax).OfType<FieldDeclarationSyntax>())
            {
                if (field.Parent is not TypeDeclarationSyntax { Identifier.ValueText: var type } || !field.Modifiers.Any(SyntaxKind.ConstKeyword))
                {
                    continue;
                }

                foreach (var variable in field.Declaration.Variables)
                {
                    var name = variable.Identifier.ValueText;
                    _constants.TryAdd((type, name), Quoted(paths.Constant(variable.Initializer?.Value)));

                    if (!_declaring.TryAdd(name, type) && _declaring[name] != type)
                    {
                        _declaring[name] = null;
                    }
                }
            }

            return _constants;
        }

        /// <summary>
        /// Where <paramref name="attributes"/> say the cases of the tests of <paramref name="from"/> are: a use of each name
        /// they hold, in the type of those tests and in the one type its attribute says it is of - one <c>nameof</c> gives,
        /// which is a use as it is, in that type alone. That is the type a property says for the property that gives the name
        /// (<see cref="CSharpMarks.TypedBy"/>), else the one it says the cases are of (<see cref="CSharpMarks.MemberType"/>),
        /// else the first it names. Of an attribute that names no member its cases are in, each type it names is used by what
        /// reads it from its first; a property that says a text to a reader (<see cref="CSharpMarks.IsText"/>) names none. Of
        /// <paramref name="tests"/>, the attributes that mark the test, only what a property names beside its cases is read.
        /// Of a file its compiler binds, which arguments name a member is the one owner's reading of the attribute
        /// (<see cref="CSharpDataSource.NamesOf"/>), the same for a class of another project that runs the test - of a
        /// framework's own data attribute whose rule is read the member its constructor names, of any other each argument
        /// and named argument, an array's items each, that may be a name, and of every one the member a framework's property
        /// names beside the cases - and each is bound by the compiler's types as its framework finds it as it runs: by the rule
        /// of the framework's attribute it is built on (<see cref="CSharpDataSources"/>), xUnit v3's SkipUnless and SkipWhen by
        /// theirs, each where its framework's assembly is of a release that rule was read of
        /// (<see cref="CSharpLibraries.DataLines"/>); else a member by its name on the type the compiler binds the type it is of to - the test's own where it says
        /// none - and the types that type is built on (<see cref="CSharpReadSites.MembersNamed"/>), never one of the test's type
        /// the attribute does not look in; the enumerator by the interface member its type implements
        /// (<see cref="CSharpReadSites.Enumerators"/>). Each is said at the argument that gives it. A member found by its name where
        /// no rule is read, and one a text of the repository's own attribute only may name, is said to be only perhaps the one
        /// (<see cref="CSharpDataName.Perhaps"/>): shown, and chooses no test.
        /// </summary>
        private void Sources(ExtractNode from, IEnumerable<AttributeSyntax> attributes, IEnumerable<AttributeSyntax> tests)
        {
            var untold = new HashSet<(int Line, string Why)>();

            foreach (var (attribute, besideOnly) in attributes.Select(one => (one, false)).Concat(tests.Select(one => (one, true))))
            {
                List<AttributeArgumentSyntax> arguments = [.. attribute.ArgumentList?.Arguments.Where(argument => !CSharpMarks.IsText(PropertyOf(argument))) ?? []];
                var line = Line(attribute.SpanStart);

                // The types its cases may be in, in order, and the type each of its properties says, each as the file names it and as written.
                var types = new List<(ExtractQualifier Qualifier, TypeSyntax Written)>();
                var said = new Dictionary<string, (ExtractQualifier Qualifier, TypeSyntax Written)>(StringComparer.Ordinal);

                foreach (var type in TypeArguments(attribute.Name))
                {
                    Says(property: null, type);
                }

                // Of a file its compiler binds, the one owner's reading of the attribute; and a named argument that sets a
                // property of the repository's own attribute, which hides the framework's, says no type the framework reads.
                var read = sites?.DataNamesOf(attribute);

                foreach (var argument in arguments)
                {
                    if (sites is { } binds && read is { Data: var data } && PropertyOf(argument) is { } property && !CSharpDataSource.IsFrameworks(data, property, binds.Bases, out _))
                    {
                        continue;
                    }

                    Says(PropertyOf(argument), (argument.Expression as TypeOfExpressionSyntax)?.Type);
                }

                (ExtractQualifier Qualifier, TypeSyntax Written)? cases = said.TryGetValue(CSharpMarks.MemberType, out var typed) ? typed : types.Count > 0 ? types[0] : null;
                var named = false;

                if (sites is { } bound)
                {
                    // Each name the one owner reads, said at the argument that gives it.
                    foreach (var name in read?.Names ?? [])
                    {
                        if (besideOnly && name.TypedBy is null)
                        {
                            continue;
                        }

                        var site = SiteOf(attribute, name.At, read?.Constructor);
                        (ExtractQualifier Qualifier, TypeSyntax Written)? on = name.TypedBy is not { } by ? cases : said.TryGetValue(by, out var beside) ? beside : null;
                        named |= name.TypedBy is null;

                        // What no rule read says it finds, a nameof does: the member its compiler binds there.
                        var given = site is InvocationExpressionSyntax written && NamedBy(written) is not null ? bound.Model.GetSymbolInfo(written.ArgumentList.Arguments[0].Expression) : (SymbolInfo?)null;

                        if (given is { } binding && (name.Perhaps || name.Source is null))
                        {
                            Uses(name.Name, new ExtractQualifier(CodeQualifierKinds.This), site, binding.Symbol is { } symbol ? [symbol] : binding.CandidateSymbols);
                        }

                        if (name.Source is { } source)
                        {
                            Asks(name.Name, source, site, on, name.Perhaps);
                            continue;
                        }

                        // Of a framework whose assembly tells no release: found by its name, as of a release no rule is read of, and said.
                        if (name.Untold is { } why && untold.Add((Line(site.SpanStart), why)))
                        {
                            _dynamic.Add(new ExtractDynamic(Line(site.SpanStart), why, UntoldRelease) { Node = from.Id });
                        }

                        // Looked for on the type it says, else on the test's own: once, where a nameof gives no other.
                        if (on is not null || given is null)
                        {
                            Uses(name.Name, on?.Qualifier ?? new ExtractQualifier(CodeQualifierKinds.This), site, bound.MembersNamed(bound.TypeOf(on?.Written, attribute), name.Name), perhaps: true);
                        }
                    }
                }
                else
                {
                    foreach (var argument in arguments)
                    {
                        var by = CSharpMarks.TypedBy(PropertyOf(argument));
                        var given = NamedBy(argument.Expression);

                        if ((besideOnly && by is null) || (given ?? paths.Constant(argument.Expression)) is not { } member || !SyntaxFacts.IsValidIdentifier(member))
                        {
                            continue;
                        }

                        named |= by is null;
                        var on = by is null ? cases : said.TryGetValue(by, out var beside) ? beside : null;

                        if (given is null)
                        {
                            Uses(member, new ExtractQualifier(CodeQualifierKinds.This), argument.Expression, null);
                        }

                        if (on is { } type)
                        {
                            Uses(member, type.Qualifier, argument.Expression, null);
                        }
                    }
                }

                if (!named && !besideOnly)
                {
                    foreach (var type in types.DistinctBy(one => one.Qualifier))
                    {
                        Uses("GetEnumerator", type.Qualifier, type.Written, sites is { } enumerated ? CSharpReadSites.Enumerators(enumerated.TypeOf(type.Written, attribute)) : null);
                    }
                }

                void Says(string? property, TypeSyntax? type)
                {
                    if (type is not NameSyntax || Key(type) is not { } key)
                    {
                        return;
                    }

                    var qualifier = new ExtractQualifier(CodeQualifierKinds.Type, key);

                    if (property is not null)
                    {
                        said.TryAdd(property, (qualifier, type));
                    }

                    if (!CSharpMarks.IsTypeBeside(property))
                    {
                        types.Add((qualifier, type));
                    }
                }

                // A use of the member, bound to the symbols the compiler's types give it where the file is bound.
                void Uses(string member, ExtractQualifier qualifier, SyntaxNode site, IReadOnlyList<ISymbol>? symbols, bool perhaps = false)
                {
                    var index = Refer(new ExtractReference(from.Id, CodeEdgeKinds.Uses, member, line) { Qualifier = qualifier }, site: null);

                    if (symbols is not null)
                    {
                        sites!.Referenced(index, site, symbols, perhaps);
                    }
                }

                // A use of the member a framework's attribute names, bound to what the framework finds once every file is read.
                void Asks(string member, CSharpDataSource source, SyntaxNode site, (ExtractQualifier Qualifier, TypeSyntax Written)? on, bool perhaps)
                {
                    var index = Refer(new ExtractReference(from.Id, CodeEdgeKinds.Uses, member, line) { Qualifier = on?.Qualifier ?? new ExtractQualifier(CodeQualifierKinds.This) }, site: null);
                    sites!.Referenced(index, site, source, perhaps);
                }
            }

            static string? PropertyOf(AttributeArgumentSyntax argument) => argument.NameEquals?.Name.Identifier.ValueText;

            // The syntax an argument the compiler reads stands at: a named one by its property; a constructor's by the name of
            // its parameter where one names it, else by its place - an item of what a params parameter takes written out as an
            // argument of its own; the attribute where none is written.
            static SyntaxNode SiteOf(AttributeSyntax attribute, CSharpDataArgument at, IMethodSymbol? constructor)
            {
                var written = attribute.ArgumentList?.Arguments ?? default;

                if (at.Property is { } property)
                {
                    return written.FirstOrDefault(argument => PropertyOf(argument) == property)?.Expression ?? (SyntaxNode)attribute;
                }

                var parameter = constructor is { } bound && at.Parameter >= 0 && at.Parameter < bound.Parameters.Length ? bound.Parameters[at.Parameter] : null;
                List<AttributeArgumentSyntax> positional = [.. written.Where(argument => argument.NameEquals is null)];

                if (parameter is not null && positional.FirstOrDefault(argument => argument.NameColon?.Name.Identifier.ValueText == parameter.Name) is { } byName)
                {
                    return byName.Expression;
                }

                var place = at.Parameter + (parameter is { IsParams: true } ? Math.Max(at.Item, 0) : 0);
                return positional.Count == 0 || place < 0 ? attribute : positional[Math.Min(place, positional.Count - 1)].Expression;
            }
        }

        /// <summary>
        /// A using directive, as an import of a scope: a namespace, the type <c>using static</c> names, or what an alias
        /// stands for, reached through the alias as its prefix; every C# file of the repository makes a <c>global</c> one.
        /// </summary>
        private void Import(UsingDirectiveSyntax directive)
        {
            if (directive.NamespaceOrType is not NameSyntax named || Written(named) is not { } target)
            {
                return;
            }

            _imports.Add(new ExtractImport(CodeImportForms.Scope, target, Line(directive.SpanStart))
            {
                Prefix = directive.Alias is { } alias && alias.Name.Identifier.ValueText is { Length: > 0 } name ? name : null,
                Global = directive.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword),
            });
        }

        /// <summary>
        /// Declarations at a file's or a namespace's level, or inside a type, and every one they hold, read in the order the
        /// file writes them: on a stack of their own, a namespace's or a type's members stacked once it is read, its first
        /// on top, and below them where the reading leaves the type (<see cref="Declaration.Leaves"/>) - so a declaration nested
        /// any depth is read as one nested once is, no nesting is a call deeper, and the names a type put in scope go once
        /// all it holds is read.
        /// </summary>
        private void Declare(IEnumerable<Declaration> declarations)
        {
            var pending = new Stack<Declaration>();
            Stacked(pending, declarations);

            while (pending.TryPop(out var next))
            {
                if (next.Leaves)
                {
                    _inScope.Leave();
                    continue;
                }

                Stacked(pending, Declared(next));
            }
        }

        /// <summary>
        /// One declaration at a file's or a namespace's level, or one inside its type: what it declares, and the
        /// declarations it holds, each with the scope, the node and the type it is declared in, for <see cref="Declare"/>.
        /// </summary>
        private IEnumerable<Declaration> Declared(Declaration declaration)
        {
            var (member, scope, parent, type, _) = declaration;

            switch (member)
            {
                case BaseNamespaceDeclarationSyntax declared:
                    return Namespace(declared, scope, parent);

                // An extension block's members are its static class's, each called on the block's receiver, which they
                // read by its name as a member reads a field.
                case ExtensionBlockDeclarationSyntax block when type is not null:
                {
                    var receiver = block.ParameterList?.Parameters.FirstOrDefault();
                    _inScope.Enter(block.TypeParameterList);

                    if (receiver is { Identifier.ValueText: { Length: > 0 } received })
                    {
                        _inScope.Received(received, receiver.Type is { } written ? ValueKey(written, _inScope) : null);
                    }

                    var frame = type with
                    {
                        Receiver = receiver?.Type,
                        Extending = receiver?.Type is { } extended ? Extended(extended, block.ConstraintClauses, _inScope) : null,
                    };

                    return [.. block.Members.Select(inner => new Declaration(inner, scope, parent, frame)), new Declaration(block, scope, parent, frame, Leaves: true)];
                }

                case BaseTypeDeclarationSyntax declared:
                    return Type(declared, scope, parent, type);

                case DelegateDeclarationSyntax declared:
                    Delegate(declared, scope, parent, type);
                    return [];

                // A member at a namespace's level is no C#: a file cut short, or not yet written.
                default:
                    if (type is not null)
                    {
                        Member(member, type);
                    }

                    return [];
            }
        }

        /// <summary>A namespace: its node, its scopes and imports; answers the declarations it holds.</summary>
        private IEnumerable<Declaration> Namespace(BaseNamespaceDeclarationSyntax declared, QualifiedName? scope, ExtractNode? parent)
        {
            if (Written(declared.Name) is not { } written)
            {
                return [.. declared.Members.Select(member => new Declaration(member, scope, parent, Type: null))];
            }

            var qualified = ExtractText.Qualify(scope, written);

            // Each name a declaration such as `namespace A.B` opens is a scope inside the one before it.
            var at = scope;

            foreach (var part in written.Split('.'))
            {
                var opened = ExtractText.Qualify(at, part);
                Scope(opened, at);
                at = opened;
            }

            var node = Part(qualified, CodeNodeKinds.Namespace, parent, declared, () => new ExtractNode(string.Empty, CodeNodeKinds.Namespace, qualified.PastLastDot(), qualified, Line(declared.SpanStart), EndLine(declared), ExtractText.Signature($"namespace {written}"))
            {
                Scope = qualified.BeforeLastDot(),
                Parent = parent?.Id,
                BodyStart = declared is NamespaceDeclarationSyntax block ? LineOf(block.OpenBraceToken) : null,
            });

            foreach (var directive in declared.Usings)
            {
                Import(directive);
            }

            return [.. declared.Members.Select(member => new Declaration(member, qualified, node, Type: null))];
        }

        /// <summary>A type: its node, its scope, bases and head, an enum's members; answers the declarations it holds.</summary>
        private IEnumerable<Declaration> Type(BaseTypeDeclarationSyntax declared, QualifiedName? scope, ExtractNode? parent, TypeFrame? outer)
        {
            var identifier = declared.Identifier.ValueText;

            if (identifier.Length == 0)
            {
                return [];
            }

            var list = (declared as TypeDeclarationSyntax)?.TypeParameterList;
            var name = Generic(identifier, list?.Parameters.Count ?? 0);
            var qualified = ExtractText.Qualify(scope, name);
            var (idName, local) = Named(outer, declared.Modifiers, name, qualified);

            // The type's type parameters are seen from here, its members once they are read, until the reading leaves it.
            _inScope.Enter(list, open: declared.Modifiers.Any(SyntaxKind.PartialKeyword)
                || (declared is { BaseList: not null } and (ClassDeclarationSyntax or InterfaceDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: not (int)SyntaxKind.StructKeyword })));
            var typeParameters = _inScope;

            // How many arguments the constructor its head declares takes, a primary one, which is no node of its own: the type's.
            var heads = declared is TypeDeclarationSyntax { ParameterList: { } head } ? Arity(head, 0, 0) : ((int? Min, int? Max)?)null;

            // A type with no body - a record's one line - ends its header at its semicolon.
            var opens = LineOf(declared.OpenBraceToken) is null ? declared.SemicolonToken : declared.OpenBraceToken;

            var node = Part(idName, CodeNodeKinds.Type, parent, declared, () => new ExtractNode(string.Empty, CodeNodeKinds.Type, name, qualified, Line(declared.SpanStart), EndLine(declared), Header(declared, opens))
            {
                SubKind = declared switch
                {
                    RecordDeclarationSyntax => "record",
                    ClassDeclarationSyntax => "class",
                    StructDeclarationSyntax => "struct",
                    InterfaceDeclarationSyntax => "interface",
                    EnumDeclarationSyntax => "enum",
                    TypeDeclarationSyntax other => other.Keyword.ValueText,
                    _ => null,
                },
                Scope = scope,
                Parent = parent?.Id,
                BodyStart = LineOf(declared.OpenBraceToken),
                Summary = Summary(declared),
                Modifiers = Modifiers(declared.Modifiers),
                Part = declared.Modifiers.Any(SyntaxKind.PartialKeyword),
                MinArity = heads?.Min,
                MaxArity = heads?.Max,
            });

            if (!_types.TryGetValue(node.Id, out var said))
            {
                _types[node.Id] = said = new CSharpTypeMarks();
            }

            marks.Add(said, declared, typeParameters.Any);
            Scope(qualified, scope, open: !local);
            Attributes(node, declared.AttributeLists, typeParameters);
            Collections(node, idName, declared, typeParameters);
            Sources(node, marks.Sources(declared.AttributeLists, others: false), tests: []);

            var isInterface = declared is InterfaceDeclarationSyntax;
            var isStruct = declared is StructDeclarationSyntax || (declared is RecordDeclarationSyntax record && record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword));
            var inherited = _inherited.GetValueOrDefault(node.Id);

            if (declared is not EnumDeclarationSyntax && declared.BaseList is { } bases)
            {
                for (var at = 0; at < bases.Types.Count; at++)
                {
                    var written = bases.Types[at].Type;

                    if (NameOf(written) is not { } target || typeParameters.Contains(target.Name))
                    {
                        continue;
                    }

                    // An interface extends its bases; a struct implements every one; a class inherits its first unless it
                    // is an interface - as its compiler binds it, and only in a file no compiler binds as it is named -
                    // and implements the rest.
                    var kind = isInterface ? CodeEdgeKinds.Inherits
                        : isStruct || at > 0 || (sites is null ? LooksLikeInterface(target.Name) : sites.IsInterface(written)) ? CodeEdgeKinds.Implements
                        : CodeEdgeKinds.Inherits;

                    Reference(node, kind, target, written);
                    Arguments(node, written, typeParameters);

                    if (kind == CodeEdgeKinds.Inherits && !isInterface)
                    {
                        inherited = _inherited[node.Id] = Plain(target.Name);
                    }
                }
            }

            if (declared is TypeDeclarationSyntax typed)
            {
                MentionParameters(node, typed.ParameterList, typeParameters);
                Constraints(node, typed.ConstraintClauses, typeParameters);
            }

            var primary = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var at = 0; declared is TypeDeclarationSyntax { ParameterList: { } heading } && at < heading.Parameters.Count; at++)
            {
                primary.TryAdd(heading.Parameters[at].Identifier.ValueText, at);
            }

            var captured = Captured(declared, typeParameters);
            var frame = new TypeFrame(node, idName, local, identifier, inherited, isInterface, FieldTypes(declared, typeParameters))
            {
                Captured = captured,
                Held = FieldsHeld(declared, typeParameters),
                Primary = primary,
            };

            // A name its code - a nested type's too - reads alone that it declares a member of is that member, of the type it is
            // declared with (Known.Member, Known.Field).
            _inScope.Members(frame, declared);

            // What the type's own head reads and holds - its attributes' arguments and what it passes its base's
            // constructor, where a primary constructor's parameter is the parameter - is the type's.
            Walk(node, frame, [.. declared.AttributeLists, .. declared.BaseList?.Types.OfType<PrimaryConstructorBaseTypeSyntax>().Select(primary => primary.ArgumentList) ?? []],
                scope: (declared as TypeDeclarationSyntax)?.ParameterList?.Parameters);

            Chains(node, inherited, declared);

            // A record's positional parameters are its properties, but for one its body declares itself; what another
            // primary constructor's parameter holds - its attributes, its default - is the type's.
            if (declared is TypeDeclarationSyntax { ParameterList: { } primaryParameters })
            {
                var positional = declared as RecordDeclarationSyntax;
                var own = positional is not null ? FieldTypes(positional.WithParameterList(null), typeParameters) : null;

                foreach (var parameter in primaryParameters.Parameters)
                {
                    if (positional is not null && own is not null && parameter.Identifier.ValueText is { Length: > 0 } named && !own.ContainsKey(named))
                    {
                        Positional(parameter, positional, frame);
                    }
                    else
                    {
                        Walk(node, frame, [parameter]);
                    }
                }

                if (positional is not null)
                {
                    Deconstructs(positional, frame);
                }
            }

            if (declared is EnumDeclarationSyntax enumeration)
            {
                foreach (var member in enumeration.Members)
                {
                    Member(member, frame);
                }
            }

            if (declared is not TypeDeclarationSyntax withMembers)
            {
                _inScope.Leave();
                return [];
            }

            return [.. withMembers.Members.Select(member => new Declaration(member, qualified, node, frame)), new Declaration(declared, qualified, node, frame, Leaves: true)];
        }

        /// <summary>
        /// Of a file no compiler binds, each constructor of the class <paramref name="declared"/>, whose base is named
        /// <paramref name="inherited"/> - or, of a part of a partial class that names none, by another part, if any
        /// (<see cref="ExtractReference.BaseConstructor"/>) -, that chains to a constructor of the base no word of it names, given no argument - one it
        /// writes with no initializer, a primary one that gives its base none, the one its compiler makes of a class that writes
        /// none: a call no word writes (<see cref="ExtractReference.Implied"/>), of a base the repository may not declare
        /// (<see cref="ExtractReference.Probe"/>). A bound file's compiler says its own.
        /// </summary>
        private void Chains(ExtractNode node, string? inherited, BaseTypeDeclarationSyntax declared)
        {
            if (sites is not null || declared is not (ClassDeclarationSyntax or RecordDeclarationSyntax) || declared is not TypeDeclarationSyntax type
                || (inherited is { Length: > 0 } ? inherited : IsPart(declared) ? ExtractReference.BaseConstructor : null) is not { } based)
            {
                return;
            }

            var written = type.Members.OfType<ConstructorDeclarationSyntax>().Where(constructor => !constructor.Modifiers.Any(SyntaxKind.StaticKeyword)).ToList();

            if (written.Count == 0 && (inherited is not null || !IsPart(declared)) && type.BaseList?.Types.OfType<PrimaryConstructorBaseTypeSyntax>().Any() != true)
            {
                Chain(Line(type.Identifier.SpanStart), type);
            }

            foreach (var constructor in written)
            {
                Work.Step();

                if (constructor.Initializer is null)
                {
                    Chain(Line(constructor.Identifier.SpanStart), constructor);
                }
            }

            // Said of the type, whose every constructor's chain gives the base's parameters alike.
            void Chain(int line, SyntaxNode site)
                => Refer(new ExtractReference(node.Id, CodeEdgeKinds.Calls, based, line) { Arity = 0, Qualifier = new ExtractQualifier(CodeQualifierKinds.Base), Probe = true, Implied = true }, site);
        }

        /// <summary>Whether <paramref name="declared"/> is one part of a type whose other parts, of this file or another, may say the rest: its base among it.</summary>
        private static bool IsPart(SyntaxNode? declared) => declared is TypeDeclarationSyntax type && type.Modifiers.Any(SyntaxKind.PartialKeyword);

        private void Delegate(DelegateDeclarationSyntax declared, QualifiedName? scope, ExtractNode? parent, TypeFrame? outer)
        {
            var identifier = declared.Identifier.ValueText;

            if (identifier.Length == 0)
            {
                return;
            }

            var name = Generic(identifier, declared.TypeParameterList?.Parameters.Count ?? 0);
            var qualified = ExtractText.Qualify(scope, name);
            var (idName, local) = Named(outer, declared.Modifiers, name, qualified);
            _inScope.Enter(declared.TypeParameterList);
            var typeParameters = _inScope;

            var node = Add(new ExtractNode(Id(idName), CodeNodeKinds.Type, name, qualified, Line(declared.SpanStart), EndLine(declared), Header(declared, declared.SemicolonToken))
            {
                SubKind = "delegate",
                Scope = scope,
                Parent = parent?.Id,
                Summary = Summary(declared),
                Modifiers = Modifiers(declared.Modifiers),
            });
            Declares(declared, node.Id);

            // A file-local delegate's own scope, though nothing is declared in it, says it is its file's alone.
            if (local)
            {
                Scope(qualified, scope, open: false);
            }

            Attributes(node, declared.AttributeLists, typeParameters);
            Mention(node, declared.ReturnType, typeParameters);
            MentionParameters(node, declared.ParameterList, typeParameters);
            Constraints(node, declared.ConstraintClauses, typeParameters);
            Walk(node, outer, [declared]);
            _inScope.Leave();
        }

        /// <summary>A member of <paramref name="type"/>: a method, a constructor, a property, a field and the rest.</summary>
        private void Member(MemberDeclarationSyntax member, TypeFrame type)
        {
            switch (member)
            {
                case MethodDeclarationSyntax method:
                {
                    var identifier = method.Identifier.ValueText;
                    _inScope.Enter(method.TypeParameterList);
                    var typeParameters = _inScope;

                    // A classic extension method is called on its first parameter; an extension block's instance method is
                    // called on the block's receiver, which its static form takes first.
                    var first = method.ParameterList.Parameters.FirstOrDefault();
                    var extension = first?.Modifiers.Any(SyntaxKind.ThisKeyword) == true;
                    var received = type.Receiver is not null && !method.Modifiers.Any(SyntaxKind.StaticKeyword);

                    var node = Callable(method, type, identifier, $"{Explicit(method.ExplicitInterfaceSpecifier)}{Generic(identifier, method.TypeParameterList?.Parameters.Count ?? 0)}({ParameterTypes(method.ParameterList)})", "method", method.Body, method.ExpressionBody, Arity(method.ParameterList, extension ? 1 : 0, received ? 1 : 0), node => node with
                    {
                        Extends = extension ? Extended(first!.Type, method.ConstraintClauses, typeParameters) : received ? type.Extending : null,
                        Entry = type.Receiver is null && (sites is { } bound ? IsEntryPoint(bound.Model, method) : IsEntry(method, typeParameters)),
                    });

                    if (node is not null)
                    {
                        Mention(node, method.ReturnType, typeParameters);
                        Constraints(node, method.ConstraintClauses, typeParameters);
                    }

                    _inScope.Leave();
                    break;
                }

                case ConstructorDeclarationSyntax constructor:
                {
                    // A static constructor is run by the runtime alone: named so no call is linked to it.
                    var isStatic = constructor.Modifiers.Any(SyntaxKind.StaticKeyword);
                    var identifier = isStatic ? $"static {type.Identifier}" : type.Identifier;
                    Callable(constructor, type, identifier, $"{identifier}({ParameterTypes(constructor.ParameterList)})", CodeSubKinds.Constructor, constructor.Body, constructor.ExpressionBody, Arity(constructor.ParameterList, 0, 0));
                    break;
                }

                case DestructorDeclarationSyntax destructor:
                    Callable(destructor, type, $"~{type.Identifier}", $"~{type.Identifier}()", "destructor", destructor.Body, destructor.ExpressionBody, (0, 0));
                    break;

                case OperatorDeclarationSyntax operation:
                {
                    var name = $"operator {(operation.CheckedKeyword.IsKind(SyntaxKind.CheckedKeyword) ? "checked " : string.Empty)}{operation.OperatorToken.ValueText}";
                    var node = Callable(operation, type, name, $"{Explicit(operation.ExplicitInterfaceSpecifier)}{name}({ParameterTypes(operation.ParameterList)})", "operator", operation.Body, operation.ExpressionBody, Arity(operation.ParameterList, 0, 0));

                    if (node is not null)
                    {
                        Mention(node, operation.ReturnType, _inScope);
                    }

                    break;
                }

                case ConversionOperatorDeclarationSyntax conversion:
                {
                    var name = $"{conversion.ImplicitOrExplicitKeyword.ValueText} operator {TypeText(conversion.Type)}";
                    var node = Callable(conversion, type, name, $"{Explicit(conversion.ExplicitInterfaceSpecifier)}{name}({ParameterTypes(conversion.ParameterList)})", "operator", conversion.Body, conversion.ExpressionBody, Arity(conversion.ParameterList, 0, 0));

                    if (node is not null)
                    {
                        Mention(node, conversion.Type, _inScope);
                    }

                    break;
                }

                case PropertyDeclarationSyntax property:
                    Property(property, type, property.Identifier.ValueText, $"{Explicit(property.ExplicitInterfaceSpecifier)}{property.Identifier.ValueText}", CodeSubKinds.Property, property.ExpressionBody, null);
                    break;

                case IndexerDeclarationSyntax indexer:
                    Property(indexer, type, "this[]", $"{Explicit(indexer.ExplicitInterfaceSpecifier)}this[{ParameterTypes(indexer.ParameterList)}]", "indexer", indexer.ExpressionBody, indexer.ParameterList);
                    break;

                case EventDeclarationSyntax declared:
                    Property(declared, type, declared.Identifier.ValueText, $"{Explicit(declared.ExplicitInterfaceSpecifier)}{declared.Identifier.ValueText}", CodeSubKinds.Event, null, null);
                    break;

                case BaseFieldDeclarationSyntax field:
                    Fields(field, type);
                    break;

                case EnumMemberDeclarationSyntax constant when constant.Identifier.ValueText is { Length: > 0 } name:
                {
                    var node = Add(new ExtractNode(Id(ExtractText.Qualify(type.IdName, name)), CodeNodeKinds.Member, name, ExtractText.Qualify(type.Node.Qualified, name), Line(constant.SpanStart), EndLine(constant), Header(constant, default))
                    {
                        SubKind = "constant",
                        Scope = type.Node.Qualified,
                        Parent = type.Node.Id,
                        Summary = Summary(constant),
                        ValueType = type.Node.Name,
                        CountsOn = constant is { EqualsValue: null, Parent: EnumDeclarationSyntax { Members: [var first, ..] } } && first != constant,
                    });
                    Declares(constant, node.Id);

                    Attributes(node, constant.AttributeLists, _inScope);
                    Walk(node, type, [constant]);
                    break;
                }
            }
        }

        /// <summary>
        /// A member with parameters and a body - a method, a constructor, a destructor, an operator - named
        /// <paramref name="name"/> and identified by <paramref name="tail"/> after its type's qualified name: a prototype
        /// where it has no body (abstract, an interface's, extern, the declaring half of a partial method). One its
        /// attributes mark a test is that alone, whatever else they or its name say.
        /// </summary>
        private ExtractNode? Callable(BaseMethodDeclarationSyntax member, TypeFrame type, string name, string tail, string subKind, BlockSyntax? body, ArrowExpressionClauseSyntax? arrow, (int? Min, int? Max) arity, Func<ExtractNode, ExtractNode>? more = null)
        {
            var typeParameters = _inScope;

            if (name.Length == 0 || name.EndsWith(' '))
            {
                return null;
            }

            var opens = body is not null ? body.OpenBraceToken : arrow is not null ? arrow.ArrowToken : member.SemicolonToken;
            var test = member is MethodDeclarationSyntax tested ? marks.Listed(tested) : null;
            var around = test is null && (marks.IsAround(member) || (sites is null ? RunsUnnamed(member) : sites.RunsByContract(member)));
            var project = test is null && marks.IsProject(member.AttributeLists);

            var made = new ExtractNode(MemberId(type, tail), CodeNodeKinds.Member, name, ExtractText.Qualify(type.Node.Qualified, name), Line(member.SpanStart), EndLine(member), Header(member, opens))
            {
                SubKind = subKind,
                Scope = type.Node.Qualified,
                Parent = type.Node.Id,
                BodyStart = body is not null ? LineOf(body.OpenBraceToken) : arrow is not null ? LineOf(arrow.ArrowToken) : null,
                Summary = Summary(member),
                Modifiers = Modifiers(member.Modifiers),
                MinArity = arity.Min,
                MaxArity = arity.Max,
                Prototype = body is null && arrow is null,
                Test = test is not null,
                Listed = test,
                WithHolder = around,
                WithProject = project,
            };

            var node = Add(more is null ? made : more(made));
            Declares(member, node.Id);

            if (test is not null)
            {
                _types[type.Node.Id].HoldsTest = true;
                Sources(node, marks.Sources(member.AttributeLists, others: true).Concat(member.ParameterList.Parameters.SelectMany(parameter => marks.Sources(parameter.AttributeLists, others: true))), marks.Marking(member.AttributeLists));
            }

            Attributes(node, member.AttributeLists, typeParameters);
            MentionParameters(node, member.ParameterList, typeParameters);
            Mention(node, type.Receiver, typeParameters);
            Overrides(node, member.Modifiers, member.ParameterList.Parameters.Count, Line(member is MethodDeclarationSyntax method ? method.Identifier.SpanStart : member.SpanStart), member);
            Walk(node, type, [member]);
            return node;
        }

        /// <summary>
        /// A property, an indexer or an event with accessors: a prototype where neither it nor an accessor has a body and it
        /// is abstract, extern, an interface's or the declaring half of a partial one - an automatic property has a body
        /// the compiler writes.
        /// </summary>
        private void Property(BasePropertyDeclarationSyntax member, TypeFrame type, string name, string tail, string subKind, ArrowExpressionClauseSyntax? arrow, BracketedParameterListSyntax? parameters)
        {
            if (name.Length == 0 || tail.EndsWith('.'))
            {
                return;
            }

            var accessors = member.AccessorList;
            var bodiless = arrow is null && (accessors?.Accessors.All(accessor => accessor.Body is null && accessor.ExpressionBody is null) ?? true);
            var declaredOnly = member.Modifiers.Any(SyntaxKind.AbstractKeyword) || member.Modifiers.Any(SyntaxKind.ExternKeyword) || member.Modifiers.Any(SyntaxKind.PartialKeyword) || (type.Interface && !member.Modifiers.Any(SyntaxKind.StaticKeyword));
            var opens = accessors is not null ? accessors.OpenBraceToken : arrow?.ArrowToken ?? default;
            var arity = parameters is null ? (null, null) : Arity(parameters, 0, 0);

            var node = Add(new ExtractNode(MemberId(type, tail), CodeNodeKinds.Member, name, ExtractText.Qualify(type.Node.Qualified, name), Line(member.SpanStart), EndLine(member), Header(member, opens))
            {
                SubKind = subKind,
                Scope = type.Node.Qualified,
                Parent = type.Node.Id,
                BodyStart = accessors is not null ? LineOf(accessors.OpenBraceToken) : arrow is not null ? LineOf(arrow.ArrowToken) : null,
                Summary = Summary(member),
                Modifiers = Modifiers(member.Modifiers),
                MinArity = arity.Min,
                MaxArity = arity.Max,
                Prototype = bodiless && declaredOnly,
                ValueType = parameters is null ? NodeValueType(member.Type, _inScope) : null,
                Extends = type.Receiver is not null && !member.Modifiers.Any(SyntaxKind.StaticKeyword) ? type.Extending : null,
                // An indexer is read and written by brackets on a value, and by no name the code writes.
                WithHolder = marks.IsAround(member.AttributeLists) || (sites is null ? member is IndexerDeclarationSyntax : sites.RunsByContract(member)),
                Initialized = member is PropertyDeclarationSyntax { Initializer: not null } && !member.Modifiers.Any(SyntaxKind.StaticKeyword),
            });
            Declares(member, node.Id);

            Attributes(node, member.AttributeLists, _inScope);
            Mention(node, member.Type, _inScope);
            Mention(node, type.Receiver, _inScope);
            MentionParameters(node, parameters, _inScope);
            Overrides(node, member.Modifiers, null, Line(member.SpanStart), member);
            Walk(node, type, [member]);
        }

        /// <summary>Each variable of a field, constant or event field declaration, a node of its own over the declaration's lines.</summary>
        private void Fields(BaseFieldDeclarationSyntax field, TypeFrame type)
        {
            var subKind = field is EventFieldDeclarationSyntax ? CodeSubKinds.Event : field.Modifiers.Any(SyntaxKind.ConstKeyword) ? "constant" : CodeSubKinds.Field;

            var around = marks.IsAround(field.AttributeLists);
            var shared = field.Modifiers.Any(SyntaxKind.StaticKeyword) || field.Modifiers.Any(SyntaxKind.ConstKeyword);

            // The declaration's attributes are read once, by its first variable's node.
            IEnumerable<SyntaxNode> attributes = field.AttributeLists;

            foreach (var variable in field.Declaration.Variables)
            {
                var name = variable.Identifier.ValueText;

                if (name.Length == 0)
                {
                    continue;
                }

                var node = Add(new ExtractNode(Id(ExtractText.Qualify(type.IdName, name)), CodeNodeKinds.Member, name, ExtractText.Qualify(type.Node.Qualified, name), Line(field.SpanStart), EndLine(field), ExtractText.Signature(ExtractText.Flat($"{Header(field, field.Declaration.Variables[0].Identifier)} {name}")))
                {
                    SubKind = subKind,
                    Scope = type.Node.Qualified,
                    Parent = type.Node.Id,
                    Summary = Summary(field),
                    Modifiers = Modifiers(field.Modifiers),
                    Prototype = subKind == CodeSubKinds.Event && type.Interface && !field.Modifiers.Any(SyntaxKind.StaticKeyword),
                    ValueType = NodeValueType(field.Declaration.Type, _inScope),
                    WithHolder = around,
                    Initialized = variable.Initializer is not null && !shared,
                });
                Declares(variable, node.Id);

                Attributes(node, field.AttributeLists, _inScope);
                Mention(node, field.Declaration.Type, _inScope);
                Walk(node, type, [.. attributes, variable]);
                attributes = [];
            }
        }

        /// <summary>
        /// The statements at a file's top - a program with no <c>Main</c> - as the method the compiler makes of them,
        /// <c>Program.&lt;Main&gt;$</c>, so what they call is linked from it, marked what its file's top does - and, where the
        /// file writes no part of it, the type the compiler makes to hold that, by which a test names the program it runs. The
        /// ids of both hold the file's path, since every program of a repository has one.
        /// </summary>
        private void TopLevel(IReadOnlyList<GlobalStatementSyntax> statements)
        {
            const string Program = "Program";
            const string Main = "<Main>$";
            var (start, end) = (Line(statements[0].SpanStart), EndLine(statements[^1]));

            var type = root.Members.Any(member => member is BaseTypeDeclarationSyntax { Identifier.ValueText: Program })
                ? null
                : Add(new ExtractNode(Id($"{path}:{Program}"), CodeNodeKinds.Type, Program, Program, start, end, "class Program") { SubKind = "class" });

            var node = Add(new ExtractNode(Id($"{path}:{Program}.{Main}(string[])"), CodeNodeKinds.Member, Main, $"{Program}.{Main}", start, end, "top-level statements")
            {
                SubKind = "method",
                Scope = Program,
                Parent = type?.Id,
                Top = true,
                Entry = true,
            });

            // A statement that is a local function's declaration declares that function (its delegate's node), as its symbol says,
            // never the program: both begin where it does, and the compiler's symbol of the function is declared by it alone.
            foreach (var statement in statements)
            {
                if (statement.Statement is not LocalFunctionStatementSyntax)
                {
                    Declares(statement, node.Id);
                }
            }

            Walk(node, type: null, statements);
        }

        /// <summary>
        /// Whether <paramref name="method"/> is where its program begins as its compiler binds it: its compilation's entry point -
        /// of a program, the <c>Main</c> its compiler takes, or the one its build names; of a library, none; of a program of
        /// top-level statements, never a <c>Main</c> beside them.
        /// </summary>
        private static bool IsEntryPoint(SemanticModel model, MethodDeclarationSyntax method)
            => model.Compilation.GetEntryPoint(CancellationToken.None) is { } entry && SymbolEqualityComparer.Default.Equals(model.GetDeclaredSymbol(method), entry);

        /// <summary>
        /// Of a file no compiler binds, whether the compiler may take <paramref name="method"/> for where its program begins: a static <c>Main</c> with a
        /// body, of no type parameter of its own or of a type around it, taking nothing or a <c>string[]</c> alone, and
        /// returning nothing, an <c>int</c>, a <c>Task</c> or a <c>Task&lt;int&gt;</c> - by the types as written, their
        /// nullability no part of them, and an alias the file declares read as what it stands for as well as by its own name.
        /// A type written as a name the file cannot read - neither an alias of its own, nor a type it declares, nor one the
        /// rule names - may be any, a <c>global using</c> alias another file declares among them: it is taken for what the
        /// rule asks wherever it stands. More programs, never fewer.
        /// </summary>
        /// <param name="method">The method.</param>
        /// <param name="typeParameters">The type parameters in its scope: its own and those of the types around it.</param>
        private bool IsEntry(MethodDeclarationSyntax method, ITypeParameters typeParameters)
        {
            var parameters = method.ParameterList.Parameters;

            return method.Identifier.ValueText == "Main"
                && method.Modifiers.Any(SyntaxKind.StaticKeyword)
                && (method.Body is not null || method.ExpressionBody is not null)
                && !typeParameters.Any
                && (parameters.Count == 0 || (parameters.Count == 1 && parameters[0].Type is { } given && Strings(given)))
                && Returns(method.ReturnType);
        }

        /// <summary>Whether <paramref name="type"/> may be <c>string[]</c>: an array of one rank, of strings.</summary>
        private bool Strings(TypeSyntax type)
            => Forms(type).Any(one => Unread(one)
                || (one is ArrayTypeSyntax { RankSpecifiers.Count: 1 } strings
                    && strings.RankSpecifiers[0].Sizes.Count == 1
                    && Forms(strings.ElementType).Any(element => element is PredefinedTypeSyntax { Keyword.ValueText: "string" } || WrittenAs(element) is "String" || Unread(element))));

        /// <summary>
        /// Whether <paramref name="type"/> may be what a program's beginning returns: nothing, an <c>int</c>, a <c>Task</c> or a
        /// <c>Task&lt;int&gt;</c>.
        /// </summary>
        private bool Returns(TypeSyntax type)
            => Forms(type).Any(one => one is PredefinedTypeSyntax { Keyword.ValueText: "void" }
                || Int(one)
                || WrittenAs(one) is "Task"
                || Unread(one)
                || (Unqualified(one) is GenericNameSyntax { Identifier.ValueText: "Task", TypeArgumentList.Arguments: [{ } result] } && Forms(result).Any(argument => Int(argument) || Unread(argument))));

        /// <summary>
        /// Whether <paramref name="type"/> is a name the file cannot read: a name alone - an alias is never qualified nor
        /// generic - that no alias of the file is, no type the file declares and none the rule of a program's beginning names.
        /// </summary>
        private bool Unread(TypeSyntax type)
            => type is IdentifierNameSyntax { Identifier.ValueText: var name }
                && name is not ("String" or "Int32" or "Task")
                && !_aliases.Contains(name)
                && !DeclaredTypes.Contains(name);

        /// <summary>The names of the types and delegates the file declares, read once, the first time a program's beginning asks.</summary>
        private HashSet<string> DeclaredTypes => _declaredTypes ??= root
            .DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
            .Select(node => node switch
            {
                BaseTypeDeclarationSyntax declared => declared.Identifier.ValueText,
                DelegateDeclarationSyntax declared => declared.Identifier.ValueText,
                _ => null,
            })
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        /// <summary>Whether <paramref name="type"/>, read, is an <c>int</c>.</summary>
        private static bool Int(TypeSyntax type) => type is PredefinedTypeSyntax { Keyword.ValueText: "int" } || WrittenAs(type) is "Int32";

        /// <summary>
        /// What <paramref name="type"/> may be as written: itself, and where it is an alias the file declares, what that stands
        /// for, read again; a reference type's nullability left off, an alias read once however its targets name one another.
        /// </summary>
        private IEnumerable<TypeSyntax> Forms(TypeSyntax type)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<TypeSyntax>([type]);

            while (pending.TryPop(out var next))
            {
                // int? is no int, but string? and Task? are what they annotate, as string[]? is the array.
                if (next is NullableTypeSyntax nullable && !Int(nullable.ElementType))
                {
                    pending.Push(nullable.ElementType);

                    continue;
                }

                yield return next;

                if (next is IdentifierNameSyntax { Identifier.ValueText: var name } && seen.Add(name))
                {
                    foreach (var target in _aliases[name])
                    {
                        pending.Push(target);
                    }
                }
            }
        }

        /// <summary>The last name <paramref name="type"/> is written with, past any qualifier: <c>Task&lt;int&gt;</c> of <c>System.Threading.Tasks.Task&lt;int&gt;</c>.</summary>
        private static TypeSyntax Unqualified(TypeSyntax type) => type switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax alias => alias.Name,
            _ => type,
        };

        /// <summary>The name <paramref name="type"/> is written with last where that has no type arguments; <see langword="null"/> otherwise.</summary>
        private static string? WrittenAs(TypeSyntax type) => Unqualified(type) is IdentifierNameSyntax named ? named.Identifier.ValueText : null;

        /// <summary>
        /// The node of a namespace or a type whose id <paramref name="idName"/> makes, declared by <paramref name="declared"/>: a
        /// new one where none of this file is yet, else - for a later part of a partial type, or a later block of one
        /// namespace, in the same place - the first one, its lines running on to this part's last, its summary the first said
        /// and what its primary constructor takes the one said, on whichever part: two nodes of one would make every reference to it name both.
        /// </summary>
        private ExtractNode Part(QualifiedName idName, string kind, ExtractNode? parent, SyntaxNode declared, Func<ExtractNode> made)
        {
            var key = (ids.Keyed(idName, kind == CodeNodeKinds.Namespace), kind, parent?.Id);

            if (!_parts.TryGetValue(key, out var at))
            {
                var node = Add(made() with { Id = ids.Of(idName, kind == CodeNodeKinds.Namespace) });
                Declares(declared, node.Id);

                // One told apart from an earlier one by its place is no part of it, nor a later one's.
                if (node.Id == key.Item1)
                {
                    _parts[key] = _nodes.Count - 1;
                }

                return node;
            }

            var first = _nodes[at];
            Declares(declared, first.Id);

            // The head of a primary constructor stands on one part, whichever it is.
            var head = first.MinArity is null && declared is TypeDeclarationSyntax { ParameterList: { } heads } ? Arity(heads, 0, 0) : (Min: first.MinArity, Max: first.MaxArity);
            return _nodes[at] = first with { End = Math.Max(first.End, EndLine(declared)), Summary = first.Summary ?? Summary(declared), MinArity = head.Min, MaxArity = head.Max };
        }

        /// <summary>
        /// The <c>Deconstruct</c> the compiler makes of <paramref name="record"/>'s positional parameters - an <c>out</c>
        /// parameter of each, given the property of its name - where its body declares none of as many parameters: a member of
        /// its own over the parameters' lines, which reads each such property, so a deconstruction of a value of the record,
        /// which calls it, reads what they hold.
        /// </summary>
        private void Deconstructs(RecordDeclarationSyntax record, TypeFrame type)
        {
            var parameters = record.ParameterList!.Parameters;

            if (parameters.Count == 0
                || record.Members.OfType<MethodDeclarationSyntax>().Any(method => method.Identifier.ValueText == Deconstruct && method.ParameterList.Parameters.Count == parameters.Count))
            {
                return;
            }

            var tail = $"{Deconstruct}({string.Join(',', parameters.Select(parameter => $"out {(parameter.Type is { } written ? TypeText(written) : "?")}"))})";
            var node = Add(new ExtractNode(MemberId(type, tail), CodeNodeKinds.Member, Deconstruct, ExtractText.Qualify(type.Node.Qualified, Deconstruct), Line(record.ParameterList.SpanStart), EndLine(record.ParameterList), ExtractText.Signature($"public void {Deconstruct}({string.Join(", ", parameters.Select(parameter => $"out {(parameter.Type is { } written ? TypeText(written) : "?")} {parameter.Identifier.ValueText}"))})"))
            {
                SubKind = "method",
                Scope = type.Node.Qualified,
                Parent = type.Node.Id,
                Modifiers = ["public"],
                MinArity = parameters.Count,
                MaxArity = parameters.Count,
            });

            // Declared by the parameter list it is made of: where its binder finds the one the compiler makes.
            Declares(record.ParameterList, node.Id);

            foreach (var parameter in parameters)
            {
                if (parameter.Identifier.ValueText is { Length: > 0 } name)
                {
                    Refer(new ExtractReference(node.Id, CodeEdgeKinds.Uses, name, Line(parameter.SpanStart)), parameter);
                }
            }
        }

        /// <summary>
        /// A positional parameter of <paramref name="record"/>, the property the compiler makes of it: over the parameter's
        /// own lines, its summary the record's documentation of it.
        /// </summary>
        private void Positional(ParameterSyntax parameter, RecordDeclarationSyntax record, TypeFrame type)
        {
            var name = parameter.Identifier.ValueText;
            var node = Add(new ExtractNode(MemberId(type, name), CodeNodeKinds.Member, name, ExtractText.Qualify(type.Node.Qualified, name), Line(parameter.SpanStart), EndLine(parameter), ExtractText.Signature(ExtractText.Flat(parameter.ToString())))
            {
                SubKind = CodeSubKinds.Property,
                Scope = type.Node.Qualified,
                Parent = type.Node.Id,
                Summary = Summary(record, parameter: name),
                ValueType = parameter.Type is { } written ? NodeValueType(written, _inScope) : null,
            });
            Declares(parameter, node.Id);

            Mention(node, parameter.Type, _inScope);
            Walk(node, type, [parameter]);
        }

        /// <summary>
        /// What <paramref name="code"/> calls, makes and names, from <paramref name="from"/>: each invocation with its
        /// receiver's kind, each <c>new</c> - a target-typed one by the type it is given to - and each type a local
        /// variable, a <c>typeof</c>, a <c>sizeof</c>, a cast, an <c>as</c>, an <c>is</c> or a pattern names, an array or a
        /// <c>default</c> is of, or a member is given as a type argument; its strings, and the paths it makes, each read
        /// before the strings that are part of it. <paramref name="scope"/> are parameters the code sees but is not part
        /// of: a primary constructor's, to its base's arguments. A lambda's, an anonymous method's and a local function's
        /// own types - its parameters', its return's, a local function's constraints and attributes - and a query's range
        /// variables' are named by the member too, as the code's other types are, but for the type parameters a generic
        /// local function declares, which are seen over that function alone (<see cref="Known.TypeParameters"/>).
        /// </summary>
        private void Walk(ExtractNode from, TypeFrame? type, IEnumerable<SyntaxNode> code, IEnumerable<ParameterSyntax>? scope = null)
        {
            if (Heads)
            {
                return;
            }

            var nodes = code.SelectMany(part => part.DescendantNodesAndSelf()).ToList();
            var fields = type?.Fields ?? new Dictionary<string, string?>(StringComparer.Ordinal);
            var held = type?.Held ?? new Dictionary<string, Holding>(StringComparer.Ordinal);
            var walk = new Walked(from, nodes, new Known(nodes, scope, _inScope, fields) { FieldsHeld = held })
            {
                Type = type,
                Model = sites?.Model,
            };

            // The type parameters seen where the walk stands, which follow it into and out of each generic local function.
            var typeParameters = walk.Known.TypeParameters;

            // Each generic deserialize call the code makes, with the place among the references of its type argument's.
            List<(InvocationExpressionSyntax Call, int Reference)>? deserializing = null;

            // A delegate the code makes runs where it is invoked, never where it is made: each lambda and each local function is a
            // node of its own, inside the one whose code makes it, and what its code does is made from it.
            Delegated(walk, nodes);
            var walked = from;
            var open = new Stack<(int End, ExtractNode Node)>();

            foreach (var node in nodes)
            {
                walk.Known.At(node.FullSpan.Start);

                while (open.TryPeek(out var inner) && node.SpanStart >= inner.End)
                {
                    open.Pop();
                }

                if (walk.Delegates.TryGetValue(node, out var opened))
                {
                    open.Push((node.Span.End, opened));
                }

                from = walk.From = open.TryPeek(out var innermost) ? innermost.Node : walked;
                paths.Read(node, from.Id);

                switch (node)
                {
                    case InvocationExpressionSyntax invocation:
                        Returned(invocation, walk);
                        break;

                    // A constructor's call of another of its type, or of its base's.
                    case ConstructorInitializerSyntax initializer when walk.Member.SubKind == CodeSubKinds.Constructor && type is not null:
                    {
                        var line = Line(initializer.ThisOrBaseKeyword.SpanStart);
                        var arity = initializer.ArgumentList.Arguments.Count;

                        if (initializer.IsKind(SyntaxKind.ThisConstructorInitializer))
                        {
                            Call(walk.Member, type.Identifier, arity, line, new ExtractQualifier(CodeQualifierKinds.This), initializer);
                        }
                        else if ((type.Inherited ?? (IsPart(initializer.Parent?.Parent) ? ExtractReference.BaseConstructor : null)) is { } based)
                        {
                            Call(walk.Member, based, arity, line, new ExtractQualifier(CodeQualifierKinds.Base), initializer);
                        }

                        break;
                    }

                    // A primary constructor's call of its base's.
                    case ArgumentListSyntax { Parent: PrimaryConstructorBaseTypeSyntax } list when type is { Inherited: { } inherited } && walk.Member.Id == type.Node.Id:
                        Call(walk.Member, inherited, list.Arguments.Count, Line(list.SpanStart), new ExtractQualifier(CodeQualifierKinds.Base), list.Parent!);
                        break;

                    case ObjectCreationExpressionSyntax created when NameOf(created.Type) is { } made && !typeParameters.Contains(made.Name):
                        Reference(from, CodeEdgeKinds.Instantiates, made, created.Type);
                        Arguments(from, created.Type, typeParameters);
                        break;

                    case ImplicitObjectCreationExpressionSyntax created when MadeBy(created) is { } made && !typeParameters.Contains(made.Name):
                        Reference(from, CodeEdgeKinds.Instantiates, made, created);
                        break;

                    // A with makes a value of the record its compiler binds: a making of its own, whatever else of the code makes one.
                    case WithExpressionSyntax with when sites?.CopyOf(with) is { } record:
                        sites.Referenced(Refer(new ExtractReference(from.Id, CodeEdgeKinds.Instantiates, record.Name, Line(with.SpanStart)), null), with, [record]);
                        break;

                    case VariableDeclarationSyntax declaration when declaration.Parent is not BaseFieldDeclarationSyntax:
                        Mention(from, declaration.Type, typeParameters);
                        break;

                    case ForEachStatementSyntax loop:
                        Mention(from, loop.Type, typeParameters);
                        break;

                    case CatchDeclarationSyntax caught:
                        Mention(from, caught.Type, typeParameters);
                        break;

                    case DeclarationExpressionSyntax declared:
                        Mention(from, declared.Type, typeParameters);
                        break;

                    case TypeOfExpressionSyntax typeOf:
                        Mention(from, typeOf.Type, typeParameters);
                        break;

                    case SizeOfExpressionSyntax sizeOf:
                        Mention(from, sizeOf.Type, typeParameters);
                        break;

                    case DefaultExpressionSyntax given:
                        Mention(from, given.Type, typeParameters);
                        break;

                    case ArrayCreationExpressionSyntax array:
                        Mention(from, array.Type, typeParameters);
                        break;

                    case StackAllocArrayCreationExpressionSyntax array:
                        Mention(from, array.Type, typeParameters);
                        break;

                    // A lambda's, an anonymous method's and a local function's parameter - (CartRequest request) => ... -
                    // with its attributes; a member's own are its declaration's, named where it is read.
                    case ParameterSyntax parameter when parameter.Parent is ParameterListSyntax { Parent: AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax }:
                        Mention(from, parameter.Type, typeParameters);
                        Attributes(from, parameter.AttributeLists, typeParameters);
                        break;

                    case LambdaExpressionSyntax lambda:
                        Mention(from, (lambda as ParenthesizedLambdaExpressionSyntax)?.ReturnType, typeParameters);
                        Attributes(from, lambda.AttributeLists, typeParameters);
                        break;

                    case LocalFunctionStatementSyntax function:
                        Mention(from, function.ReturnType, typeParameters);
                        Constraints(from, function.ConstraintClauses, typeParameters);
                        Attributes(from, function.AttributeLists, typeParameters);
                        break;

                    // A query's range variable of a type it says - from Cart cart in ..., join Cart cart in ... - which the
                    // query casts each value to.
                    case FromClauseSyntax clause:
                        Mention(from, clause.Type, typeParameters);
                        break;

                    case JoinClauseSyntax clause:
                        Mention(from, clause.Type, typeParameters);
                        break;

                    // What a member, or the type it is a member of, is given - Add<Cart>(), Box<Cart>.Open() - where the
                    // name is no type's itself, whose type arguments are named with it; and a generic method passed by its
                    // name alone - Select(Map<Cart>) - a use of it, as such a name without type arguments is, a local
                    // function's of its node: a call's callee is the call's, a member access's names and a conditional
                    // access's member their own, and the code of a local function that has no node is its member's.
                    case GenericNameSyntax generic when !SyntaxFacts.IsInNamespaceOrTypeContext(generic):
                        {
                            var argumentsAt = _references.Count;
                            Arguments(from, generic, typeParameters);

                            // A deserialize call binds what it is given to read to its type argument, as the reads that give it
                            // say once the walk has read them (Bind).
                            if (_references.Count > argumentsAt && Deserializing(generic) is { } deserialize)
                            {
                                (deserializing ??= []).Add((deserialize, argumentsAt));
                            }
                        }

                        if (generic.Parent is not (InvocationExpressionSyntax or MemberAccessExpressionSyntax or MemberBindingExpressionSyntax))
                        {
                            if (LocalFunctionNamed(generic, walk) is { } genericLocal)
                            {
                                NameLocal(from, generic, genericLocal);
                            }
                            else if (!walk.Known.Function(generic.Identifier.ValueText))
                            {
                                Used(from, generic, qualifier: null);
                            }
                        }

                        break;

                    case CastExpressionSyntax cast:
                        Mention(from, cast.Type, typeParameters);
                        break;

                    case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AsExpression) || binary.IsKind(SyntaxKind.IsExpression):
                        Mention(from, binary.Right as TypeSyntax, typeParameters);

                        // x is State.Done tests a constant as often as it does a nested type, which the syntax cannot
                        // tell apart: a use of its last name too, qualified by the rest, as the pattern x is State.Done
                        // or State.Failed reads each.
                        if (binary.IsKind(SyntaxKind.IsExpression) && binary.Right is QualifiedNameSyntax constant)
                        {
                            Used(from, constant.Right, Receiver(constant.Left, walk));
                        }

                        break;

                    case DeclarationPatternSyntax pattern:
                        Mention(from, pattern.Type, typeParameters);
                        break;

                    case TypePatternSyntax pattern:
                        Mention(from, pattern.Type, typeParameters);
                        break;

                    // A positional pattern - Item(var a, _), (1, var b) - calls the Deconstruct of what it tests, of as many out
                    // parameters as it has parts; one that tests a tuple the code writes takes it apart by C# itself. Of a file a
                    // compiler binds, each Deconstruct a deconstruction calls is its binder's, as the compiler binds it
                    // (CSharpBinder's Deconstructions): the reader makes these four calls of a file none binds alone.
                    case RecursivePatternSyntax pattern:
                        Mention(from, pattern.Type, typeParameters);

                        if (sites is null && pattern.PositionalPatternClause is { } positional && TestedBy(pattern) is not TupleExpressionSyntax)
                        {
                            Call(from, Deconstruct, positional.Subpatterns.Count, Line(pattern.SpanStart), Tested(pattern, walk), pattern);
                        }

                        break;

                    // A deconstruction - var (a, b) = x, (a, b) = x - calls the Deconstruct of what it takes apart, of as many out
                    // parameters as it names; a tuple the code writes there is taken apart by C# itself.
                    case AssignmentExpressionSyntax deconstructing when deconstructing.IsKind(SyntaxKind.SimpleAssignmentExpression) && Parts(deconstructing.Left) is { } parts:
                        if (sites is null && deconstructing.Right is not TupleExpressionSyntax)
                        {
                            Call(from, Deconstruct, parts, Line(deconstructing.SpanStart), Receiver(deconstructing.Right, walk, out _), deconstructing);
                        }

                        break;

                    // Each item a foreach takes apart - foreach (var (a, b) in xs) - alike, an item of what it walks.
                    case ForEachVariableStatementSyntax loop when Parts(loop.Variable) is { } parts:
                        if (sites is null)
                        {
                            Call(from, Deconstruct, parts, Line(loop.SpanStart), ItemOf(loop.Expression, walk), loop);
                        }

                        break;

                    // A part of a deconstruction taken apart in turn - var (a, (b, c)) = x - of a value of no type the file says,
                    // but where what the whole takes apart is a tuple the code writes.
                    case ParenthesizedVariableDesignationSyntax inner when sites is null && inner.Parent is ParenthesizedVariableDesignationSyntax or DeclarationExpressionSyntax { Parent: ArgumentSyntax { Parent: TupleExpressionSyntax } }
                        && Taken(inner, walk) is { } whole && !ApartByItself(whole):
                        Call(from, Deconstruct, inner.Variables.Count, Line(inner.SpanStart), new ExtractQualifier(CodeQualifierKinds.Value), inner);
                        break;

                    case TupleExpressionSyntax { Parent: ArgumentSyntax { Parent: TupleExpressionSyntax } } inner when sites is null && Taken(inner, walk) is { } whole && !ApartByItself(whole):
                        Call(from, Deconstruct, inner.Arguments.Count, Line(inner.SpanStart), new ExtractQualifier(CodeQualifierKinds.Value), inner);
                        break;

                    // A member read or written without a call of it - x.Y - and x?.Y: a use of the member, qualified by
                    // what its receiver is where the file says. A member of an invoked access is the call's, not a use; one
                    // a property pattern's path names past its first, a member of a value of no type the file says.
                    case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && access.Parent is not InvocationExpressionSyntax:
                        Use(access, walk);
                        break;

                    case MemberBindingExpressionSyntax binding when binding.Parent is not InvocationExpressionSyntax
                        && BoundOn(binding) is { } on:
                        Used(from, binding.Name, Receiver(on, walk));
                        break;

                    // A member an object or a with initializer sets: a use of the made type's member, not the enclosing one's -
                    // a write of it, never a read.
                    case AssignmentExpressionSyntax { Left: IdentifierNameSyntax member, Parent: InitializerExpressionSyntax initializer }
                        when initializer.IsKind(SyntaxKind.ObjectInitializerExpression) || initializer.IsKind(SyntaxKind.WithInitializerExpression):
                        Used(from, member, Initialized(initializer, walk));
                        break;

                    // A member a property pattern reads - { Name: ... } - of the type the pattern tests.
                    case SubpatternSyntax { NameColon.Name: IdentifierNameSyntax member, Parent: PropertyPatternClauseSyntax { Parent: RecursivePatternSyntax pattern } }:
                        Used(from, member, Tested(pattern, walk));
                        break;

                    // A member an attribute's named argument sets - [Display(Name = "x")] - of the attribute's class.
                    case AttributeArgumentSyntax { NameEquals.Name: IdentifierNameSyntax member, Parent.Parent: AttributeSyntax attribute }:
                        Used(from, member, NameOf(attribute.Name) is { } named ? new ExtractQualifier(CodeQualifierKinds.Type, ExtractText.Qualify(named.Qualifier is null ? null : QualifiedName.Of(named.Qualifier), AttributeClass(named.Name))) : new ExtractQualifier(CodeQualifierKinds.Value));
                        break;

                    // A local function named and not called - handed as a delegate - is a use of its node.
                    case IdentifierNameSyntax localName when LocalFunctionNamed(localName, walk) is { } local && localName.Parent is not InvocationExpressionSyntax:
                        NameLocal(from, localName, local);
                        break;

                    case IdentifierNameSyntax read when Readable(read, walk, out var asks):
                        Used(from, read, PatternOfPath(read, walk) is { } tested ? Tested(tested, walk) : null, asks);
                        break;

                    case LiteralExpressionSyntax or InterpolatedStringExpressionSyntax:
                        Literal(node, from.Id);
                        break;
                }
            }

            Bind(deserializing, nodes);
        }

        /// <summary>
        /// The nodes of the delegates <paramref name="nodes"/> make that are nodes of their own (<see cref="Walked.Delegates"/>):
        /// each lambda or anonymous method, wherever the code makes it - given a call, held, given back, given a <c>new</c> - and
        /// each local function, inside the one whose code makes it, the member or a delegate around it, named
        /// <c>&lt;lambda1&gt;</c> by its place among the lambdas of the one that makes it, and a local function
        /// <c>&lt;name&gt;</c>: names no code can write, so none is found by one. Each delegate's name is its own among those
        /// of the one that makes it (<see cref="DelegateNames"/>): one whose name another made there before holds - a local
        /// function named <c>lambda1</c> beside the first lambda, two local functions of one name in blocks side by side - is
        /// that name and its place among those that share it. Made before the walk reads their code, as a local function may
        /// be called above where it is declared.
        /// </summary>
        private void Delegated(Walked walk, IReadOnlyList<SyntaxNode> nodes)
        {
            var open = new Stack<(int End, ExtractNode Node)>();
            var lambdas = new Dictionary<QualifiedName, int>();
            var names = new DelegateNames();

            foreach (var node in nodes)
            {
                while (open.TryPeek(out var inner) && node.SpanStart >= inner.End)
                {
                    open.Pop();
                }

                var (name, signature) = node switch
                {
                    AnonymousFunctionExpressionSyntax lambda => ("lambda", Head(lambda)),
                    LocalFunctionStatementSyntax function when function.Identifier.ValueText.Length > 0 => ($"<{function.Identifier.ValueText}>", $"{function.Identifier.ValueText}{function.ParameterList}"),
                    _ => (null, null),
                };

                if (name is null)
                {
                    continue;
                }

                var maker = open.TryPeek(out var around) ? around.Node : walk.Member;

                if (name == "lambda")
                {
                    var count = lambdas[maker.Id] = lambdas.GetValueOrDefault(maker.Id) + 1;
                    name = string.Create(CultureInfo.InvariantCulture, $"<lambda{count}>");
                }

                name = names.Own(maker.Id, name);

                var made = Add(new ExtractNode(Id(ids.NameOf(maker.Id).Under(name)), CodeNodeKinds.Member, name, ExtractText.Qualify(maker.Qualified, name), Line(node.SpanStart), EndLine(node), ExtractText.Signature(ExtractText.Flat(signature!)))
                {
                    SubKind = CodeSubKinds.Delegate,
                    Anonymous = node is AnonymousFunctionExpressionSyntax,
                    Scope = walk.Member.Scope,
                    Parent = maker.Id,
                });
                Declares(node, made.Id);

                walk.Delegates[node] = made;
                open.Push((node.Span.End, made));
            }

            // A lambda's head: what it is given, and its arrow or its delegate keyword.
            static string Head(AnonymousFunctionExpressionSyntax lambda) => lambda switch
            {
                SimpleLambdaExpressionSyntax simple => $"{simple.Parameter} =>",
                ParenthesizedLambdaExpressionSyntax parenthesized => $"{parenthesized.ParameterList} =>",
                AnonymousMethodExpressionSyntax method => $"delegate{method.ParameterList}",
                _ => "=>",
            };
        }

        /// <summary>
        /// The names the delegates a file's code makes take, each its own among those of the one that makes it, so no two are
        /// one node: a delegate takes the name it is given (<c>&lt;lambda1&gt;</c>, <c>&lt;name&gt;</c>) where none made there
        /// before holds it, else that name and its place among those that share it from 2 (<c>&lt;name&gt;2</c>) - which no
        /// name given ends with, as each given one ends with its bracket, so the two kinds never meet. A name a step.
        /// </summary>
        private sealed class DelegateNames
        {
            private readonly Dictionary<(QualifiedName Maker, string Name), int> _sharing = [];

            /// <summary>The name of a delegate <paramref name="maker"/> makes that is given <paramref name="given"/>.</summary>
            public string Own(QualifiedName maker, string given)
            {
                Work.Step();
                var sharing = _sharing[(maker, given)] = _sharing.GetValueOrDefault((maker, given)) + 1;
                return sharing == 1 ? given : string.Create(CultureInfo.InvariantCulture, $"{given}{sharing}");
            }
        }

        /// <summary>The local function <paramref name="name"/> names, generic or not, where the walk made it a node of its own; none otherwise.</summary>
        private static ExtractNode? LocalFunctionNamed(SimpleNameSyntax name, Walked walk)
            => walk.Known.DeclarerOf(name.Identifier.ValueText) is LocalFunctionStatementSyntax function ? walk.Delegates.GetValueOrDefault(function) : null;

        /// <summary>Makes the use <paramref name="from"/>'s code makes of the local function <paramref name="local"/> by <paramref name="name"/>, named and not called: handed as a delegate, a use of its node.</summary>
        private void NameLocal(ExtractNode from, SimpleNameSyntax name, ExtractNode local)
            => Used(from, name, new ExtractQualifier(CodeQualifierKinds.Own, local.Id));

        /// <summary>
        /// The string literal <paramref name="node"/> is, its value decoded as the compiler reads it - a raw one's as written -
        /// or an interpolated string's constant parts, each a literal of its own, its holes code read as code: kept as held by
        /// the node of <paramref name="holder"/>, and as part of a path where the expression it stands in makes one.
        /// </summary>
        private void Literal(SyntaxNode node, QualifiedName holder)
        {
            var joined = paths.Joins(node);

            switch (node)
            {
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) || literal.IsKind(SyntaxKind.Utf8StringLiteralExpression):
                    // A raw string over lines begins its value on the line after its quotes.
                    if (_literals.Place(literal.Token.ValueText, Line(literal.SpanStart) + (literal.Token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken) || literal.Token.IsKind(SyntaxKind.Utf8MultiLineRawStringLiteralToken) ? 1 : 0), holder, joined) is { } kept)
                    {
                        _literalsAt[literal] = kept;
                    }

                    break;

                case InterpolatedStringExpressionSyntax interpolated:
                    foreach (var part in interpolated.Contents.OfType<InterpolatedStringTextSyntax>())
                    {
                        _literals.Add(part.TextToken.ValueText, Line(part.SpanStart), holder, joined);
                    }

                    break;
            }
        }

        /// <summary>
        /// The deserialize calls a generic name names - <c>Deserialize</c>, <c>DeserializeAsync</c>, <c>DeserializeObject</c>, a
        /// configuration's <c>Get</c> - each given one type argument, which is the type it reads what it is given into.
        /// </summary>
        private static readonly HashSet<string> Deserializers = new(StringComparer.Ordinal) { "Deserialize", "DeserializeAsync", "DeserializeObject", "Get" };

        /// <summary>The call <paramref name="generic"/> is the name of, where it is a deserialize call (<see cref="Deserializers"/>) of one type argument; none where it is not.</summary>
        private static InvocationExpressionSyntax? Deserializing(GenericNameSyntax generic)
        {
            if (generic.TypeArgumentList.Arguments.Count != 1 || !Deserializers.Contains(generic.Identifier.ValueText))
            {
                return null;
            }

            return generic.Parent switch
            {
                InvocationExpressionSyntax call when call.Expression == generic => call,
                MemberAccessExpressionSyntax access when access.Name == generic && access.Parent is InvocationExpressionSyntax call && call.Expression == access => call,
                _ => null,
            };
        }

        /// <summary>
        /// Says of what each of <paramref name="calls"/> - the deserialize calls a walk of <paramref name="nodes"/> read, each with
        /// its type argument's reference - is given to read the type it reads it into (<see cref="ExtractBinding"/>): each path the
        /// code makes and each string it writes that a call's argument, or what it is called on, comes from - through a variable it
        /// is given to, a parenthesis, a cast, an await, a call's arguments and what it is called on, a new's arguments - below
        /// the section of a configuration it is read at. Read once the walk has read the paths and the strings it binds, on a
        /// stack of its own, each expression once a call.
        /// </summary>
        private void Bind(List<(InvocationExpressionSyntax Call, int Reference)>? calls, IReadOnlyList<SyntaxNode> nodes)
        {
            if (calls is null)
            {
                return;
            }

            var values = Values(nodes, sites?.Model);

            foreach (var (call, reference) in calls)
            {
                var receiver = call.Expression is MemberAccessExpressionSyntax access ? access.Expression : null;
                var binds = new ExtractBinding(reference) { Under = Section(receiver, values) };
                var pending = new Stack<ExpressionSyntax>();
                var seen = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);

                Stacked(pending, call.ArgumentList.Arguments.Select(argument => argument.Expression));

                if (receiver is not null)
                {
                    pending.Push(receiver);
                }

                while (pending.TryPop(out var expression))
                {
                    // A path made here binds each file it names; its parts name nothing of their own.
                    if (!seen.Add(expression) || paths.Bind(expression, binds))
                    {
                        continue;
                    }

                    switch (expression)
                    {
                        case LiteralExpressionSyntax literal when _literalsAt.TryGetValue(literal, out var place):
                            _literals.Bind(place, binds);
                            break;

                        case ParenthesizedExpressionSyntax parenthesized:
                            pending.Push(parenthesized.Expression);
                            break;

                        case CastExpressionSyntax cast:
                            pending.Push(cast.Expression);
                            break;

                        case AwaitExpressionSyntax awaited:
                            pending.Push(awaited.Expression);
                            break;

                        case PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                            pending.Push(suppressed.Operand);
                            break;

                        case InvocationExpressionSyntax invoked:
                            // The name a section is read by is a key's, never a file's: what it is read from is gone on with alone.
                            if (!IsSection(invoked))
                            {
                                Stacked(pending, invoked.ArgumentList.Arguments.Select(argument => argument.Expression));
                            }

                            if (invoked.Expression is MemberAccessExpressionSyntax called)
                            {
                                pending.Push(called.Expression);
                            }

                            break;

                        case BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments }:
                            Stacked(pending, arguments.Arguments.Select(argument => argument.Expression));
                            break;

                        case MemberAccessExpressionSyntax member:
                            pending.Push(member.Expression);
                            break;

                        case IdentifierNameSyntax name when values.Of(name) is { } given:
                            Stacked(pending, given);
                            break;
                    }
                }
            }
        }

        /// <summary>
        /// What each variable the code of <paramref name="nodes"/> declares or writes is given, as the one owner of what declares
        /// and writes one says (<see cref="CSharpWrites.Declared"/>, <see cref="CSharpWrites.Of"/>): each expression its value
        /// is made of (<see cref="CSharpWrites.Made"/>) - every form, an <c>out</c>, an <c>out var</c> or a <c>ref</c> argument's
        /// call, a coalescing or a compound assignment's operand, a subscription's handler, a deconstruction's, a pattern's tested
        /// value among them; a removal gives none. Of a file its compiler
        /// binds (<paramref name="model"/>), each variable by the symbol it binds it to, so two of one name - in two lambdas of
        /// one member - are two; of one none binds, by its name.
        /// </summary>
        private static VariableValues Values(IReadOnlyList<SyntaxNode> nodes, SemanticModel? model)
        {
            var values = new VariableValues(model);

            foreach (var node in nodes)
            {
                Work.Step();

                foreach (var declared in CSharpWrites.Declared(node))
                {
                    values.Add(declared.Declarer, declared.Name.ValueText, declared.Made);
                }

                foreach (var write in CSharpWrites.Of(node, model))
                {
                    if (Variable(write.Target) is ({ } variable, var name) && CSharpWrites.Made(node, write) is { } made)
                    {
                        values.Add(variable, name.ValueText, made);
                    }
                }
            }

            return values;

            // The variable a write's target is: one it names, or one it declares where it writes it - an out var's, a typed
            // element's of a deconstruction's tuple.
            static (SyntaxNode Variable, SyntaxToken Name)? Variable(ExpressionSyntax target) => target switch
            {
                IdentifierNameSyntax named => (named, named.Identifier),
                DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax single } => (single, single.Identifier),
                _ => null,
            };
        }

        /// <summary>
        /// What each variable a walk's code declares or writes is given (<see cref="Values"/>): by the symbol its compiler binds
        /// it to where <paramref name="model"/> binds the file, else by its name.
        /// </summary>
        private sealed class VariableValues(SemanticModel? model)
        {
            private readonly Dictionary<ISymbol, List<ExpressionSyntax>> _bound = new(SymbolEqualityComparer.Default);
            private readonly Dictionary<string, List<ExpressionSyntax>> _named = new(StringComparer.Ordinal);

            /// <summary>Tells that the variable <paramref name="variable"/> declares or names, called <paramref name="name"/>, is given what <paramref name="made"/> makes.</summary>
            public void Add(SyntaxNode variable, string name, ExpressionSyntax made)
            {
                if (model is null)
                {
                    (_named.TryGetValue(name, out var named) ? named : _named[name] = []).Add(made);
                }
                else if (SymbolOf(variable) is { } symbol)
                {
                    (_bound.TryGetValue(symbol, out var bound) ? bound : _bound[symbol] = []).Add(made);
                }
            }

            /// <summary>What the variable <paramref name="name"/> reads is given; none where it is given nothing the code says.</summary>
            public IReadOnlyList<ExpressionSyntax>? Of(IdentifierNameSyntax name)
                => model is null ? _named.GetValueOrDefault(name.Identifier.ValueText)
                    : SymbolOf(name) is { } symbol ? _bound.GetValueOrDefault(symbol)
                    : null;

            /// <summary>The symbol the compiler binds <paramref name="variable"/> to: a name's, or what a declaration declares.</summary>
            private ISymbol? SymbolOf(SyntaxNode variable)
                => variable is IdentifierNameSyntax named ? model!.GetSymbolInfo(named).Symbol : model!.GetDeclaredSymbol(variable);
        }

        /// <summary>
        /// The key path of the section of a configuration <paramref name="receiver"/> - what a <c>Get</c> is called on - is: the
        /// name each <c>GetSection</c> and <c>GetRequiredSection</c> of one string it is made by gives, outermost first, through a
        /// variable given one value (<paramref name="values"/>), as a path is written; <see langword="null"/> where it is made by
        /// none, or a section is named by what is not seen.
        /// </summary>
        private static string? Section(ExpressionSyntax? receiver, VariableValues values)
        {
            var sections = new List<string>();
            var seen = new HashSet<SyntaxNode>(ReferenceEqualityComparer.Instance);
            var at = receiver;

            while (at is not null && seen.Add(at))
            {
                if (at is ParenthesizedExpressionSyntax parenthesized)
                {
                    at = parenthesized.Expression;
                }
                else if (at is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } section && IsSection(section))
                {
                    if (section.ArgumentList.Arguments.Count != 1 || section.ArgumentList.Arguments[0].Expression is not LiteralExpressionSyntax name || !name.IsKind(SyntaxKind.StringLiteralExpression))
                    {
                        return null;
                    }

                    sections.Add(name.Token.ValueText);
                    at = access.Expression;
                }
                else if (at is IdentifierNameSyntax variable && values.Of(variable) is [var given])
                {
                    at = given;
                }
                else
                {
                    break;
                }
            }

            if (sections.Count == 0)
            {
                return null;
            }

            sections.Reverse();
            var written = string.Join(':', sections);

            return CodeKeyPaths.Dotted(written) ?? CodeKeyPaths.Name(written);
        }

        /// <summary>Whether <paramref name="call"/> reads a section of a configuration by its name: a <c>GetSection</c> or a <c>GetRequiredSection</c> called on what it reads. The one place that is said.</summary>
        private static bool IsSection(InvocationExpressionSyntax call)
            => call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetSection" or "GetRequiredSection" };

        /// <summary>
        /// A member read or written without a call of it: a use of the member by its name, qualified by
        /// <paramref name="qualifier"/> - what its receiver is where the file says; none where it is read by its name alone.
        /// Answers where among the references it is; none where the name is empty and no use is made. One that
        /// <paramref name="asks"/> asks for a value of the name, which may be a type's (<see cref="ExtractReference.Probe"/>).
        /// </summary>
        private int? Used(ExtractNode from, SimpleNameSyntax name, ExtractQualifier? qualifier, bool asks = false)
        {
            var member = name.Identifier.ValueText;

            if (member.Length == 0)
            {
                return null;
            }

            return Refer(new ExtractReference(from.Id, CodeEdgeKinds.Uses, member, Line(name.SpanStart)) { Qualifier = qualifier, Probe = asks }, name);
        }

        /// <summary>
        /// The use made for the member <paramref name="access"/> reads - <c>x.Y</c> - and whether its qualifier writes the
        /// names of its receiver's chain, by a name or a link; none where the walk makes none of it: an invoked access's
        /// member is the call's. Each is made once, as the walk first needs it: the uses of a chain's members before it are
        /// made first, the innermost first, so the use of each name is made before - and links to - the one before it, and a
        /// chain of any length is walked once.
        /// </summary>
        private (int Index, bool Writes)? Use(MemberAccessExpressionSyntax access, Walked walk)
        {
            var pending = new Stack<MemberAccessExpressionSyntax>();

            for (MemberAccessExpressionSyntax? at = access; at is not null && !walk.Uses.ContainsKey(at); at = Inner(at))
            {
                pending.Push(at);
            }

            while (pending.TryPop(out var next))
            {
                walk.Uses[next] = Made(next);
            }

            return walk.Uses[access];

            // The member access a chain's receiver is, past its parentheses and its null-forgiving marks.
            static MemberAccessExpressionSyntax? Inner(MemberAccessExpressionSyntax outer) => Bare(outer.Expression) as MemberAccessExpressionSyntax;

            (int Index, bool Writes)? Made(MemberAccessExpressionSyntax member)
            {
                if (!walk.Nodes.Contains(member) || !member.IsKind(SyntaxKind.SimpleMemberAccessExpression) || member.Parent is InvocationExpressionSyntax)
                {
                    return null;
                }

                var writes = false;
                var qualifier = PatternOfPath(member, walk) is null ? Receiver(member.Expression, walk, out writes) : new ExtractQualifier(CodeQualifierKinds.Value);

                return Used(walk.From, member.Name, qualifier) is { } index ? (index, writes) : null;
            }
        }

        /// <summary>
        /// Whether <paramref name="read"/> names a value the member reads by the name alone - the first of a receiver's chain
        /// among them, where its compiler binds it to a field, a property or an event; in a file none binds, where it is a field of
        /// its type's or a type's around it, a name no capital begins, the member a property pattern's path
        /// begins with, or what a member assigned is reached through, a capital else beginning the name of a type or a
        /// namespace a member is reached through, or one the syntax cannot tell (<paramref name="asks"/>): not a call's callee, not a member of a receiver, nothing the compiler reads
        /// as a type or a namespace, no label a <c>goto</c> names, no name a named argument, an initializer, an anonymous
        /// type, a tuple or a pattern declares or sets - those of an initializer and a pattern are read as their type's - no
        /// discard, and none of its own locals, parameters, local functions or type parameters where it stands, nor a primary
        /// constructor's parameter or an extension block's receiver, of which no member is declared. The syntax alone cannot
        /// tell a field of another type from a value the language itself holds, and a use of either is what the graph
        /// wants, resolved or not.
        /// </summary>
        /// <param name="read">The name.</param>
        /// <param name="walk">The walk that stands at it.</param>
        /// <param name="asks">
        /// Of a file no compiler binds, whether the syntax cannot tell the name for a member's or a type's: written with a capital
        /// where a member is reached through it, and declared a member by no type of the file around the code, where one of those
        /// nearer than a type it declares of the name may inherit it or have it in another part, or a <c>using static</c> may give it (<see cref="Known.MayHold"/>). Its use
        /// asks for a value of the name (<see cref="ExtractReference.Probe"/>), which the link finds as C# looks a name up.
        /// </param>
        private static bool Readable(IdentifierNameSyntax read, Walked walk, out bool asks)
        {
            var name = read.Identifier.ValueText;
            var known = walk.Known;
            asks = false;

            if (name.Length == 0 || SyntaxFacts.IsInNamespaceOrTypeContext(read))
            {
                return false;
            }

            // What its compiler binds the name to, where one binds it: a field, a property or an event is a member read, wherever it is
            // declared - inherited, in another part of its type, in a type around it or that type's base, by a using static -, whatever
            // else the file declares of the name.
            bool? member = walk.Model?.GetSymbolInfo(read).Symbol is { } symbol ? symbol is IFieldSymbol or IPropertySymbol or IEventSymbol : null;

            if (member is not true && (name == "value" || known.TypeParameter(name) || known.Function(name) || known.Local(name, out _) || known.Captured(name)
                || (name == "_" && !(member ?? known.Member(name)))))
            {
                return false;
            }

            if (read.Parent is MemberAccessExpressionSyntax reached && ReferenceEquals(reached.Expression, read))
            {
                // A chain's first name is read where it is a value: as its compiler binds it, else as the syntax tells - a field of its
                // type's or of a type it is declared in (Known.Member), a name no type's is, the member of the tested type a property
                // pattern's path begins with - { Owner.Name: ... } - or what a member is assigned through - Checkout.IsEnabled = true,
                // a control a markup file declares - a value's as often as a type's, and the use is what reaches the field.
                if (member is { } told)
                {
                    return told;
                }

                if (known.Member(name) || (!char.IsUpper(name[0]) && !known.Type(name)) || PatternOfPath(read, walk) is not null
                    || (Top(read, walk) is var top && top.Parent is AssignmentExpressionSyntax set && ReferenceEquals(set.Left, top)))
                {
                    return true;
                }

                return asks = walk.Model is null && known.MayHold(name);
            }

            return read.Parent switch
            {
                InvocationExpressionSyntax or MemberBindingExpressionSyntax or NameColonSyntax or NameEqualsSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax => false,

                // A label a goto names is no value; a goto case's constant is one.
                GotoStatementSyntax jump => !jump.IsKind(SyntaxKind.GotoStatement),

                MemberAccessExpressionSyntax => false,
                AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax initializer } assignment => !ReferenceEquals(assignment.Left, read)
                    || !(initializer.IsKind(SyntaxKind.ObjectInitializerExpression) || initializer.IsKind(SyntaxKind.WithInitializerExpression)),
                _ => true,
            };
        }

        /// <summary>
        /// What the members <paramref name="initializer"/> sets are qualified by: the type a <c>new</c> makes - a
        /// target-typed one's where the code says it - the value a <c>with</c> copies; a value of no type the file says for
        /// an initializer of a member's value.
        /// </summary>
        private ExtractQualifier Initialized(InitializerExpressionSyntax initializer, Walked walk) => initializer.Parent switch
        {
            ObjectCreationExpressionSyntax created => Receiver(created, walk),
            ImplicitObjectCreationExpressionSyntax created when TargetType(created) is { } target && Key(target) is { } made => new ExtractQualifier(CodeQualifierKinds.Type, made),
            WithExpressionSyntax copied => Receiver(copied.Expression, walk),
            _ => new ExtractQualifier(CodeQualifierKinds.Value),
        };

        /// <summary>
        /// What the members <paramref name="pattern"/> reads are qualified by: the type it names, else what it tests
        /// (<see cref="TestedBy"/>) - an <c>is</c>'s operand, a switch's governing value, past a <c>not</c>, an <c>and</c>, an
        /// <c>or</c> - and a value of no type the file says for a pattern nested in another's.
        /// </summary>
        private ExtractQualifier Tested(RecursivePatternSyntax pattern, Walked walk)
        {
            if (pattern.Type is { } type)
            {
                return Key(type) is { } named ? new ExtractQualifier(CodeQualifierKinds.Type, named) : new ExtractQualifier(CodeQualifierKinds.Value);
            }

            return TestedBy(pattern) is { } tested ? Receiver(tested, walk) : new ExtractQualifier(CodeQualifierKinds.Value);
        }

        /// <summary>
        /// The property pattern whose path - what an extended pattern writes before its colon, <c>{ A.B: 1 }</c> - is
        /// <paramref name="node"/> or holds it as the receiver of a member it names, however long the path; <see langword="null"/>
        /// where none does. The path's first name is a member of what the pattern tests.
        /// </summary>
        private static RecursivePatternSyntax? PatternOfPath(ExpressionSyntax node, Walked walk)
            => Top(node, walk) is var top && top.Parent is ExpressionColonSyntax { Parent: SubpatternSyntax { Parent: PropertyPatternClauseSyntax { Parent: RecursivePatternSyntax pattern } } } colon && ReferenceEquals(colon.Expression, top)
                ? pattern
                : null;

        /// <summary>
        /// The member access whose chain <paramref name="node"/> begins or is part of - the last of those it is the receiver
        /// of, in turn - or the node itself where it is the receiver of none: climbed once for each node, and kept, so a chain
        /// of any length is climbed once.
        /// </summary>
        private static SyntaxNode Top(ExpressionSyntax node, Walked walk)
        {
            var climbed = walk.Climbed;
            SyntaxNode at = node;

            climbed.Clear();

            while (!walk.Tops.ContainsKey(at))
            {
                if (at.Parent is not MemberAccessExpressionSyntax access || !ReferenceEquals(access.Expression, at))
                {
                    break;
                }

                climbed.Add(at);
                at = access;
            }

            var top = walk.Tops.GetValueOrDefault(at, at);

            foreach (var each in climbed)
            {
                walk.Tops[each] = top;
            }

            return top;
        }

        /// <summary>
        /// The call <paramref name="value"/> is - past its parentheses and its null-forgiving marks - where nothing it is written
        /// with can make what it returns a type of the repository's (<see cref="Gives"/>): the place among the references of the
        /// call made for it, which a value it gives links to (<see cref="ExtractQualifier.Link"/>); none where it is no such call.
        /// Every call on its receiver's spine is made first, the innermost first, each once - so what a call on what another
        /// returns is qualified by is made before it, and a chain of calls of any length is no call deeper.
        /// </summary>
        private int? Returned(ExpressionSyntax? value, Walked walk)
        {
            var pending = new Stack<InvocationExpressionSyntax>();

            for (var at = Bare(value); at is not null;)
            {
                switch (at)
                {
                    case InvocationExpressionSyntax invocation when !walk.Returns.ContainsKey(invocation):
                        pending.Push(invocation);
                        at = invocation.Expression is MemberAccessExpressionSyntax callee ? Bare(callee.Expression) : null;
                        continue;

                    case MemberAccessExpressionSyntax access:
                        at = Bare(access.Expression);
                        continue;
                }

                break;
            }

            while (pending.TryPop(out var invocation))
            {
                walk.Returns[invocation] = Called(invocation, walk) is { } call && Gives(invocation, call, walk) ? call : null;
            }

            return Bare(value) is InvocationExpressionSyntax made ? walk.Returns.GetValueOrDefault(made) : null;
        }

        /// <summary>What the member a null-conditional access binds is read, written or called on: <c>x</c> of <c>x?.Y</c>, the innermost access <paramref name="binding"/> stands past the mark of; none where code cut short leaves none.</summary>
        private static ExpressionSyntax? BoundOn(MemberBindingExpressionSyntax binding)
            => binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault(access => access.WhenNotNull.Span.Contains(binding.Span))?.Expression;

        /// <summary>The call made for <paramref name="invocation"/>, by its place among the references - none where none is made - made once, as the walk or a value it gives first needs it.</summary>
        private int? Called(InvocationExpressionSyntax invocation, Walked walk)
        {
            if (!walk.Calls.TryGetValue(invocation, out var made))
            {
                walk.Calls[invocation] = made = walk.Nodes.Contains(invocation) ? Invocation(invocation, walk) : null;
            }

            return made;
        }

        /// <summary>
        /// Whether nothing <paramref name="invocation"/>, made as the call at <paramref name="call"/>, is written with can make
        /// what it returns a type of the repository's where what it is on is none: a call of a member by a name given no type
        /// arguments, on a type written with none, a name, or a value its qualifier writes names of - which the linker reads -
        /// given nothing but values of the language's own types (<see cref="Native"/>), so no type argument it infers is the
        /// repository's.
        /// </summary>
        private bool Gives(InvocationExpressionSyntax invocation, int call, Walked walk)
            => invocation.Expression is MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } access
                && access.IsKind(SyntaxKind.SimpleMemberAccessExpression)
                && _references[call].Qualifier is { } qualifier
                && (qualifier is { Kind: CodeQualifierKinds.Type, Name: { } type }
                    ? !type.Whole().Contains('`', StringComparison.Ordinal) && type.Whole() != DynamicType && !walk.Known.TypeParameters.Contains(type.Whole())
                    : qualifier is { Kind: CodeQualifierKinds.Named or CodeQualifierKinds.Value, WritesNames: true })
                && invocation.ArgumentList.Arguments.All(argument => Native(argument, walk));

        /// <summary>
        /// Whether <paramref name="argument"/> is given a value of the language's own types alone (<see cref="NativeTypes"/>) -
        /// a literal, an interpolated string, a <c>typeof</c>, a <c>nameof</c>, a variable or a cast the file says is of one,
        /// with a sign before it - or is a variable an <c>out</c> declares with <c>var</c> or one of those types, or a discard:
        /// none a type argument a call infers is the repository's by.
        /// </summary>
        private static bool Native(ArgumentSyntax argument, Walked walk)
        {
            var value = Bare(argument.Expression);

            while (value is PrefixUnaryExpressionSyntax signed)
            {
                value = Bare(signed.Operand);
            }

            if (argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword) && value is IdentifierNameSyntax { Identifier.ValueText: "_" } && !walk.Known.TryGet("_", out _))
            {
                return true;
            }

            var type = value switch
            {
                LiteralExpressionSyntax => ObjectType,
                DeclarationExpressionSyntax { Type.IsVar: true } => ObjectType,
                DeclarationExpressionSyntax declared => Key(declared.Type),
                IdentifierNameSyntax name when walk.Known.TryGet(name.Identifier.ValueText, out var typed) => typed,
                _ => Inferred(value) is { } inferred ? Key(inferred) : null,
            };

            return type is not null && NativeTypes.Contains(type);
        }

        /// <summary>One invocation: a call by its name, its argument count and its receiver, or a mark where it cannot be bound; the place of the call made among the references, none where none is.</summary>
        private int? Invocation(InvocationExpressionSyntax invocation, Walked walk)
        {
            var arity = invocation.ArgumentList.Arguments.Count;

            switch (invocation.Expression)
            {
                case IdentifierNameSyntax called:
                {
                    var name = called.Identifier.ValueText;

                    // nameof names and calls nothing; a local function is called by its node.
                    if (name == "nameof")
                    {
                        return null;
                    }

                    if (walk.Known.Function(name))
                    {
                        return walk.Known.DeclarerOf(name) is { } function && walk.Delegates.TryGetValue(function, out var local)
                            ? Call(walk.From, name, arity, Line(called.SpanStart), new ExtractQualifier(CodeQualifierKinds.Own, local.Id), called)
                            : null;
                    }

                    // What its compiler binds to a method is a call of it, whatever value a type around it declares of the name.
                    if ((walk.Model is { } model ? CSharpBinder.Named(model, called).Symbol : null) is not IMethodSymbol && walk.Known.TryGet(name, out var declared))
                    {
                        Dynamic(called, declared == DynamicType ? $"a call on '{name}', which is dynamic" : $"a delegate invoked through '{name}'", walk.From);

                        // A field's, a property's or an event's value invoked by its name is a call of that member, which a
                        // delegate it holds is followed to; a local's and a primary constructor's parameter's are their own.
                        return walk.Known.Local(name, out _) || (walk.Known.Captured(name) && walk.Type is { } type && type.Primary.ContainsKey(name))
                            ? null
                            : Call(walk.From, name, arity, Line(called.SpanStart), qualifier: null, called);
                    }

                    return Call(walk.From, name, arity, Line(called.SpanStart), qualifier: null, called);
                }

                case GenericNameSyntax called when !walk.Known.Function(called.Identifier.ValueText):
                    return Call(walk.From, called.Identifier.ValueText, arity, Line(called.SpanStart), qualifier: null, called);

                case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression):
                    return Accessed(invocation, access.Expression, access.Name, walk);

                // x?.Call(): the receiver is what the conditional access reads.
                case MemberBindingExpressionSyntax binding:
                    return Accessed(invocation, BoundOn(binding), binding.Name, walk);

                default:
                    return null;
            }
        }

        /// <summary>
        /// A call of <paramref name="name"/> on <paramref name="receiver"/>, qualified by what the receiver is where the file says,
        /// or marked where it cannot be bound; the place of the call made among the references, none where none is. One on a
        /// <c>dynamic</c> value is marked, and in a file its compiler binds a reference too, which it binds to nothing.
        /// </summary>
        private int? Accessed(InvocationExpressionSyntax invocation, ExpressionSyntax? receiver, SimpleNameSyntax name, Walked walk)
        {
            var member = name.Identifier.ValueText;

            if (member.Length == 0)
            {
                return null;
            }

            var arity = invocation.ArgumentList.Arguments.Count;
            var line = Line(name.SpanStart);

            if (DynamicRoot(receiver, walk) is { } loose)
            {
                Dynamic(name, $"a call on '{loose}', which is dynamic", walk.From);
                return sites is null ? null : Call(walk.From, member, arity, line, new ExtractQualifier(CodeQualifierKinds.Value), name);
            }

            if (member == "Invoke" && receiver is not null && ChainOf(receiver, walk) is { Count: 1 } value && walk.Known.TryGet(value.Head, out var declared) && IsDelegate(receiver, declared))
            {
                Dynamic(name, $"a delegate invoked through '{value.Head}'", walk.From);
                return null;
            }

            return Call(walk.From, member, arity, line, Receiver(receiver, walk), name);
        }

        /// <summary>The last name <paramref name="receiver"/> writes, where it is a name or a member of something; <see langword="null"/> where it is anything else.</summary>
        private static string? LastName(ExpressionSyntax? receiver) => receiver switch
        {
            SimpleNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            _ => null,
        };

        /// <summary>What a call's or a use's <paramref name="receiver"/> is: <see cref="Receiver(ExpressionSyntax?, Walked, out bool)"/>.</summary>
        private ExtractQualifier Receiver(ExpressionSyntax? receiver, Walked walk) => Receiver(receiver, walk, out _);

        /// <summary>
        /// What a call's or a use's <paramref name="receiver"/> is - the one owner of it for both: <c>this</c> and
        /// <c>base</c>; a type it is made or cast as, or its own expression otherwise says (<see cref="Inferred"/>); a variable,
        /// parameter or field the member reads, by the type it is declared with - each a type qualifier - a chain of members
        /// past a variable or a field, of any length, for the linker to follow through the type of each, or a value of no said
        /// type; a name no variable has, as a named qualifier - a type's, a namespace's or a value's - where it begins with a
        /// capital letter, else as a value of another file by its name; what a call returns where nothing it is written with
        /// can make it the repository's (<see cref="Returned"/>) - and a variable of no said type given it - a link to that
        /// call; a member of anything else, a link to the use made for it where that use's qualifier writes names; anything else
        /// a value of no said type. A chain of two names or more is written as a link to the use of its last (<see cref="Chained"/>).
        /// <paramref name="writes"/> says whether the qualifier writes the receiver's chain - its names, by a name or a link.
        /// </summary>
        private ExtractQualifier Receiver(ExpressionSyntax? receiver, Walked walk, out bool writes)
        {
            writes = false;

            switch (receiver)
            {
                case ThisExpressionSyntax:
                    return new ExtractQualifier(CodeQualifierKinds.This);

                case BaseExpressionSyntax:
                    return new ExtractQualifier(CodeQualifierKinds.Base);

                case ObjectCreationExpressionSyntax created when NameOf(created.Type) is { } made:
                    return new ExtractQualifier(CodeQualifierKinds.Type, ExtractText.Qualify(made.Qualifier is null ? null : QualifiedName.Of(made.Qualifier), made.Name));

                case ParenthesizedExpressionSyntax { Expression: CastExpressionSyntax cast } when Key(cast.Type) is { } to:
                    return new ExtractQualifier(CodeQualifierKinds.Type, to);

                case PredefinedTypeSyntax predefined:
                    return new ExtractQualifier(CodeQualifierKinds.Type, predefined.Keyword.ValueText);
            }

            if (Inferred(receiver) is { } inferred && ValueKey(inferred, walk.Known.TypeParameters) is { } of && of != DynamicType)
            {
                return new ExtractQualifier(CodeQualifierKinds.Type, of);
            }

            if (Returned(receiver, walk) is { } call)
            {
                writes = true;
                return new ExtractQualifier(CodeQualifierKinds.Value) { Link = call };
            }

            if (ChainOf(receiver, walk) is not { } chain)
            {
                // A member of what writes no chain of names - what a call returns, a typeof, a literal - is the value of the use
                // made for it, where that use's qualifier writes names the linker reads it through.
                if (Bare(receiver) is MemberAccessExpressionSyntax access && Use(access, walk) is { } use && _references[use.Index].Qualifier is { WritesNames: true })
                {
                    writes = true;
                    return new ExtractQualifier(CodeQualifierKinds.Value) { Link = use.Index };
                }

                return new ExtractQualifier(CodeQualifierKinds.Value);
            }

            // A field named through this is the field, whatever variable the member names alike. A variable of a declared type
            // is a value of that type: its one name's qualifier the type, and a chain of any length past it a link to the use
            // of its last name, the use of its first qualified by the type - so the linker reads each name through the type of
            // the one before, as it reads a field's.
            if (!chain.ThroughThis && walk.Known.Local(chain.Head, out var local))
            {
                if (local is null)
                {
                    // A variable of no said type given a value where it is declared is what that value is (Given).
                    if (walk.Known.ValueOf(chain.Head) is { } given && Given(given, walk) is { } givenAs)
                    {
                        writes = true;
                        return chain.Count == 1 ? givenAs : Chained(CodeQualifierKinds.Value, receiver!, chain, walk);
                    }

                    return new ExtractQualifier(CodeQualifierKinds.Value);
                }

                writes = true;
                return chain.Count == 1 ? new ExtractQualifier(CodeQualifierKinds.Type, local) : Chained(CodeQualifierKinds.Value, receiver!, chain, walk);
            }

            // A field named alone is its type's own or, past it, the innermost type's around it that declares it, of its declared
            // type where the file says it is that one (Known.Field); one named through this its type's alone.
            string? field;

            if ((chain.ThroughThis ? walk.Known.Fields.TryGetValue(chain.Head, out field) : walk.Known.Field(chain.Head, out field)) && field is not null && chain.Count == 1)
            {
                return new ExtractQualifier(CodeQualifierKinds.Type, field);
            }

            // A parameter the members read as a field - a primary constructor's, an extension block's receiver - of no type the
            // file says, which no member is declared of: a value of no said type, never a name the linker looks for.
            if (!chain.ThroughThis && field is null && walk.Known.Captured(chain.Head))
            {
                return new ExtractQualifier(CodeQualifierKinds.Value);
            }

            writes = true;

            // A name given type arguments is a type's, and no value's: a type's chain is written out, as only a value's and
            // a name's are linked.
            return walk.Known.Member(chain.Head) || (!char.IsUpper(chain.Head[0]) && !walk.Known.Type(chain.Head)) || chain.ThroughThis ? Chained(CodeQualifierKinds.Value, receiver!, chain, walk)
                : chain.Generic ? new ExtractQualifier(CodeQualifierKinds.Type, ChainText(receiver!, walk))
                : Chained(CodeQualifierKinds.Named, receiver!, chain, walk);
        }

        /// <summary>
        /// What a variable of no type the file says is, given <paramref name="value"/> where it is declared - a <c>var</c>'s
        /// initializer, what a pattern that declares it tests, the <c>out</c> argument it is (<see cref="Known.ValueOf"/>):
        /// what a call returns where nothing it is written with can make that the repository's (<see cref="Returned"/>),
        /// linked to the call; the member a member access reads, linked to the use made for it where that use's qualifier
        /// writes the names the linker reads it through; what of a variable's, a parameter's or a field's a
        /// <c>TryGetValue</c> gives as its out argument, and each item a loop, a query's <c>from</c> or a <c>join</c> walks of
        /// one - never what is walked itself - where that is declared of a .NET collection's type, of what it holds
        /// (<see cref="Holds"/>); a variable, a parameter or a field of a type the file says, of that type; another
        /// variable of no said type, what that one is given - followed on a loop, each once. A variable's value stands before
        /// what reads the variable, so the walk made its uses and its calls first, and none is made deeper.
        /// <see langword="null"/> where it is anything else: a value of no type the reader can tell.
        /// </summary>
        private ExtractQualifier? Given(ExpressionSyntax value, Walked walk)
        {
            var followed = new HashSet<string>(StringComparer.Ordinal);

            for (var at = value; ;)
            {
                if (Walks(at))
                {
                    return ValueNamed(at) is (var walked, var throughThis) && walk.Known.HeldBy(walked, throughThis) is { Each: { } each }
                        ? new ExtractQualifier(CodeQualifierKinds.Type, each)
                        : null;
                }

                if (Returned(at, walk) is { } call)
                {
                    return new ExtractQualifier(CodeQualifierKinds.Value) { Link = call };
                }

                switch (Bare(at))
                {
                    case MemberAccessExpressionSyntax access when Use(access, walk) is { } use && _references[use.Index].Qualifier is { WritesNames: true }:
                        return new ExtractQualifier(CodeQualifierKinds.Value) { Link = use.Index };

                    case DeclarationExpressionSyntax given when Holder(given) is (var name, var throughThis) && walk.Known.HeldBy(name, throughThis) is { Got: { } held }:
                        return new ExtractQualifier(CodeQualifierKinds.Type, held);

                    case IdentifierNameSyntax { Identifier.ValueText: var name } when walk.Known.TryGet(name, out var declared):
                        if (declared is not null)
                        {
                            return new ExtractQualifier(CodeQualifierKinds.Type, declared);
                        }

                        if (walk.Known.ValueOf(name) is { } next && followed.Add(name))
                        {
                            at = next;
                            continue;
                        }

                        break;
                }

                return null;
            }
        }

        /// <summary>
        /// A chain's qualifier of <paramref name="kind"/>: a link to the use made for its last name, where it writes two
        /// names or more and that use's own qualifier writes the names before it (<see cref="ExtractQualifier.Link"/>); else
        /// its names written out - a single name, or a chain whose last name's use does not write the ones before it: a
        /// field's of a declared type, one generic name's, a qualified name's an <c>is</c> tests.
        /// </summary>
        private ExtractQualifier Chained(string kind, ExpressionSyntax receiver, Chain chain, Walked walk)
            => chain is { Count: > 1, Access: { Name: IdentifierNameSyntax } access } && Use(access, walk) is { Writes: true } use
                ? new ExtractQualifier(kind) { Link = use.Index }
                : new ExtractQualifier(kind, ChainText(receiver, walk));

        /// <summary>
        /// The variable or cast a receiver's chain begins at, where it is <c>dynamic</c>: what the call is on, written as the
        /// code names it; <see langword="null"/> where it is not. Each node's answer is kept, so a chain of any length is read
        /// once, as <see cref="Receiver(ExpressionSyntax?, Walked, out bool)"/> reads it.
        /// </summary>
        private static string? DynamicRoot(ExpressionSyntax? receiver, Walked walk)
        {
            var down = walk.Rooted;
            string? root = null;

            down.Clear();

            for (var at = receiver; at is not null;)
            {
                if (walk.Roots.TryGetValue(at, out var known))
                {
                    root = known;
                    break;
                }

                down.Add(at);

                switch (at)
                {
                    case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access:
                        root = walk.Known.Fields.TryGetValue(access.Name.Identifier.ValueText, out var field) && field == DynamicType ? access.Name.Identifier.ValueText : null;
                        break;

                    case MemberAccessExpressionSyntax access:
                        at = access.Expression;
                        continue;

                    case ElementAccessExpressionSyntax element:
                        at = element.Expression;
                        continue;

                    case InvocationExpressionSyntax invocation:
                        at = invocation.Expression;
                        continue;

                    case ConditionalAccessExpressionSyntax conditional:
                        at = conditional.Expression;
                        continue;

                    case PostfixUnaryExpressionSyntax postfix:
                        at = postfix.Operand;
                        continue;

                    case ParenthesizedExpressionSyntax { Expression: CastExpressionSyntax cast } when Key(cast.Type) == DynamicType:
                        root = $"({DynamicType})";
                        break;

                    case ParenthesizedExpressionSyntax parenthesized:
                        at = parenthesized.Expression;
                        continue;

                    case IdentifierNameSyntax identifier:
                        root = walk.Known.TryGet(identifier.Identifier.ValueText, out var declared) && declared == DynamicType ? identifier.Identifier.ValueText : null;
                        break;
                }

                break;
            }

            foreach (var each in down)
            {
                walk.Roots[each] = root;
            }

            return root;
        }

        /// <summary>
        /// The chain of names <paramref name="receiver"/> writes - an identifier, a type's name, members of it, with
        /// <c>this.</c> before it left out and said - or <see langword="null"/> where it is anything else: read from its
        /// end, each node's chain its receiver's with a name more, and kept, so a chain of any length is read once.
        /// </summary>
        private static Chain? ChainOf(ExpressionSyntax? receiver, Walked walk)
        {
            if (receiver is null)
            {
                return null;
            }

            // Down to the chain's first name, or to a node read before.
            var down = walk.Down;
            Chain? below = null;
            var ended = false;
            var at = receiver;

            down.Clear();

            while (!walk.Chains.TryGetValue(at, out below))
            {
                down.Add(at);

                if (Through(at) is not { } next)
                {
                    ended = true;
                    break;
                }

                at = next;
            }

            // Up from it, each node's chain made of the one below.
            for (var index = down.Count - 1; index >= 0; index--)
            {
                var node = down[index];
                var inner = ended && index == down.Count - 1 ? null : index + 1 < down.Count ? walk.Chains[down[index + 1]] : below;

                walk.Chains[node] = node switch
                {
                    IdentifierNameSyntax identifier when identifier.Identifier.ValueText.Length > 0 => new Chain(identifier.Identifier.ValueText, 1, false, false, identifier.Identifier.ValueText, null),
                    GenericNameSyntax named when named.Identifier.ValueText.Length > 0 => new Chain(Generic(named.Identifier.ValueText, named.TypeArgumentList.Arguments.Count), 1, false, true, Generic(named.Identifier.ValueText, named.TypeArgumentList.Arguments.Count), null),
                    MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && access.Name.Identifier.ValueText.Length > 0
                        => new Chain(access.Name.Identifier.ValueText, 1, true, false, access.Name.Identifier.ValueText, null),
                    AliasQualifiedNameSyntax or PostfixUnaryExpressionSyntax or ParenthesizedExpressionSyntax => inner,
                    QualifiedNameSyntax qualified when inner is not null => new Chain(inner.Head, inner.Count + 1, inner.ThroughThis, inner.Generic || qualified.Right is GenericNameSyntax, SimpleName(qualified.Right), qualified.Left),
                    MemberAccessExpressionSyntax access when inner is not null => new Chain(inner.Head, inner.Count + 1, inner.ThroughThis, inner.Generic || access.Name is GenericNameSyntax, SimpleName(access.Name), access.Expression) { Access = access },
                    _ => null,
                };
            }

            return walk.Chains[receiver];

            // The node a chain's node is read on from: what `x!`, `(x)` and `global::x` are, the receiver of a name a qualified
            // name or a member access writes after it; none where the node is a chain's first name, or none.
            static ExpressionSyntax? Through(ExpressionSyntax node) => node switch
            {
                AliasQualifiedNameSyntax aliased => aliased.Name,
                PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression) => suppressed.Operand,
                ParenthesizedExpressionSyntax parenthesized => parenthesized.Expression,
                QualifiedNameSyntax qualified when qualified.Right.Identifier.ValueText.Length > 0 => qualified.Left,
                MemberAccessExpressionSyntax { Expression: not ThisExpressionSyntax } access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) && access.Name.Identifier.ValueText.Length > 0 => access.Expression,
                _ => null,
            };
        }

        /// <summary>The names the chain <paramref name="receiver"/> writes, joined by dots: read from its end, its first name last.</summary>
        private static string ChainText(ExpressionSyntax receiver, Walked walk)
        {
            var names = new List<string>();
            var at = receiver;

            while (walk.Chains.GetValueOrDefault(at) is { } chain)
            {
                if (chain.Before is not { } before)
                {
                    names.Add(chain.Head);
                    break;
                }

                names.Add(chain.Last);
                at = before;
            }

            names.Reverse();
            return string.Join('.', names);
        }

        /// <summary>
        /// The parameters of a class's or a struct's primary constructor no member of <paramref name="declared"/> is declared
        /// of: what its members read by their names as fields, though no node is of them. A record's are its properties.
        /// </summary>
        private static HashSet<string> Captured(BaseTypeDeclarationSyntax declared, ITypeParameters typeParameters)
        {
            if (declared is not TypeDeclarationSyntax { ParameterList: { } primary } typed || declared is RecordDeclarationSyntax)
            {
                return new HashSet<string>(StringComparer.Ordinal);
            }

            var members = FieldTypes(typed.WithParameterList(null), typeParameters);
            return primary.Parameters.Select(parameter => parameter.Identifier.ValueText).Where(name => name.Length > 0 && !members.ContainsKey(name)).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>
        /// <paramref name="declared"/>'s fields, properties, events and primary constructor's parameters, by name, each
        /// with the type it is declared with: what a member of it reads by a name alone.
        /// </summary>
        private static Dictionary<string, string?> FieldTypes(BaseTypeDeclarationSyntax declared, ITypeParameters typeParameters)
        {
            var fields = new Dictionary<string, string?>(StringComparer.Ordinal);

            if (declared is not TypeDeclarationSyntax typed)
            {
                return fields;
            }

            foreach (var parameter in typed.ParameterList?.Parameters ?? default)
            {
                fields.TryAdd(parameter.Identifier.ValueText, parameter.Type is { } written ? ValueKey(written, typeParameters) : null);
            }

            foreach (var member in typed.Members)
            {
                switch (member)
                {
                    case BaseFieldDeclarationSyntax field:
                        foreach (var variable in field.Declaration.Variables)
                        {
                            fields.TryAdd(variable.Identifier.ValueText, ValueKey(field.Declaration.Type, typeParameters));
                        }

                        break;

                    // An interface's member implemented explicitly is no member read by its name.
                    case PropertyDeclarationSyntax { ExplicitInterfaceSpecifier: null } property:
                        fields.TryAdd(property.Identifier.ValueText, ValueKey(property.Type, typeParameters));
                        break;

                    case EventDeclarationSyntax { ExplicitInterfaceSpecifier: null } declaredEvent:
                        fields.TryAdd(declaredEvent.Identifier.ValueText, ValueKey(declaredEvent.Type, typeParameters));
                        break;
                }
            }

            fields.Remove(string.Empty);
            return fields;
        }

        /// <summary>
        /// The type a target-typed <c>new()</c> makes, as a reference names it: of a file its compiler binds, the type it binds it to,
        /// wherever it stands - an argument, a return, an assignment as well as a declaration; of one none binds, the one written
        /// where it is given (<see cref="TargetType"/>).
        /// </summary>
        private (string Name, string? Qualifier)? MadeBy(ImplicitObjectCreationExpressionSyntax created)
            => sites is { } bound
                ? bound.Model.GetTypeInfo(created).Type is INamedTypeSymbol { TypeKind: not TypeKind.Error } made ? (Generic(made.Name, made.Arity), null) : null
                : TargetType(created) is { } target ? NameOf(target) : null;

        /// <summary>
        /// Of a file no compiler binds, the type a target-typed <c>new()</c> makes: the one written where it is given - a variable's, a field's, a property's,
        /// a parameter's default - or, as an item of a collection written out where it is given, the type of that collection's
        /// items: an array's, or the one type argument of a generic collection's (<c>IReadOnlyList&lt;Topic&gt;</c>).
        /// </summary>
        private static TypeSyntax? TargetType(ExpressionSyntax created) => created.Parent switch
        {
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } } when !declaration.Type.IsVar => declaration.Type,
            EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => property.Type,
            EqualsValueClauseSyntax { Parent: ParameterSyntax parameter } => parameter.Type,
            ExpressionElementSyntax { Parent: CollectionExpressionSyntax collection } => ItemType(TargetType(collection)),
            _ => null,
        };

        /// <summary>The type of the items of a collection of <paramref name="collection"/>: an array's element type, or a generic type's one type argument; none of any other.</summary>
        private static TypeSyntax? ItemType(TypeSyntax? collection) => collection switch
        {
            ArrayTypeSyntax array => array.RankSpecifiers.Count == 1 ? array.ElementType : null,
            NullableTypeSyntax nullable => ItemType(nullable.ElementType),
            QualifiedNameSyntax qualified => ItemType(qualified.Right),
            AliasQualifiedNameSyntax alias => ItemType(alias.Name),
            GenericNameSyntax { TypeArgumentList.Arguments: [var item] } => item,
            _ => null,
        };

        /// <summary>
        /// The type an extension's receiver is - an extension method's <c>this</c> parameter, an extension block's - for a type
        /// parameter, the type it is constrained to - as a named qualifier names it; <c>object</c>, which every value is of,
        /// where the file names none: a type parameter no type constrains, an array, a tuple. Never none, so an extension is
        /// always one (<see cref="ExtractNode.Extends"/>), whatever value it is called on.
        /// </summary>
        private static string Extended(TypeSyntax? receiver, SyntaxList<TypeParameterConstraintClauseSyntax> clauses, ITypeParameters typeParameters)
        {
            var key = receiver is null ? null : Key(receiver);

            if (key is not null && key != DynamicType && !typeParameters.Contains(key))
            {
                return key;
            }

            return key is not null && typeParameters.Contains(key)
                && clauses.FirstOrDefault(clause => clause.Name.Identifier.ValueText == key)?.Constraints.OfType<TypeConstraintSyntax>().FirstOrDefault() is { } constraint
                && ValueKey(constraint.Type, typeParameters) is { } constrained
                ? constrained
                : ObjectType;
        }

        /// <summary>
        /// Whether what <paramref name="typed"/> is of - a type as written, or the value an expression is - may hold a delegate:
        /// as the compiler binds its type where it binds the file (<see cref="CSharpReadSites.IsDelegate"/>); else by the name
        /// <paramref name="declared"/> a value is declared with (<see cref="IsDelegate(string)"/>), none where it is declared
        /// with none.
        /// </summary>
        private bool IsDelegate(SyntaxNode typed, string? declared)
            => sites is { } bound ? bound.IsDelegate(typed) : declared is not null && IsDelegate(declared);

        /// <summary>Whether <paramref name="declared"/> is a delegate type by its name - one of the base library's, or one the file declares: what a file no compiler binds is read by.</summary>
        private bool IsDelegate(string declared)
        {
            var name = TypeName(declared);
            return Delegates.Contains(name) || _delegates.Contains(name);
        }

        /// <summary>The name of the type a value is declared with as <paramref name="declared"/>, with nothing written before it and no type arguments' count.</summary>
        private static string TypeName(string declared) => Plain(declared[(declared.LastIndexOf('.') + 1)..]);

        /// <summary>The types <paramref name="type"/> names (<see cref="Mention(ExtractNode, IEnumerable{TypeSyntax}, ITypeParameters)"/>); none where it is none.</summary>
        private void Mention(ExtractNode from, TypeSyntax? type, ITypeParameters typeParameters) => Mention(from, type is null ? [] : [type], typeParameters);

        /// <summary>
        /// The types <paramref name="types"/> name, each a <c>references</c> from <paramref name="from"/>: itself where it
        /// is named, each type argument, an array's or a nullable's element, a tuple's parts, in the order they are written -
        /// on a stack of their own, so a type nested in another any depth is no call deeper. A type parameter, a built-in
        /// type, <c>var</c> and <c>dynamic</c> are none.
        /// </summary>
        private void Mention(ExtractNode from, IEnumerable<TypeSyntax> types, ITypeParameters typeParameters)
        {
            var pending = new Stack<TypeSyntax>();
            Stacked(pending, types);

            while (pending.TryPop(out var type))
            {
                switch (type)
                {
                    case NameSyntax named when NameOf(named) is { } target && !typeParameters.Contains(target.Name) && !IsContextual(named):
                        Reference(from, CodeEdgeKinds.References, target, named);
                        Stacked(pending, TypeArguments(named));
                        break;

                    case NullableTypeSyntax nullable:
                        pending.Push(nullable.ElementType);
                        break;

                    case ArrayTypeSyntax array:
                        pending.Push(array.ElementType);
                        break;

                    case PointerTypeSyntax pointer:
                        pending.Push(pointer.ElementType);
                        break;

                    case RefTypeSyntax reference:
                        pending.Push(reference.Type);
                        break;

                    case ScopedTypeSyntax scoped:
                        pending.Push(scoped.Type);
                        break;

                    case TupleTypeSyntax tuple:
                        Stacked(pending, tuple.Elements.Select(element => element.Type));
                        break;
                }
            }
        }

        /// <summary>The type arguments a named type is written with, each mentioned.</summary>
        private void Arguments(ExtractNode from, TypeSyntax type, ITypeParameters typeParameters) => Mention(from, TypeArguments(type), typeParameters);

        /// <summary>
        /// The type arguments <paramref name="type"/> is written with, where it is a name or a nullable one: every generic
        /// part's, in the order they are written - <c>Dictionary&lt;string, Cart&gt;.ValueCollection</c>'s and
        /// <c>Outer&lt;Cart&gt;.Inner&lt;Line&gt;</c>'s among them - read from its end on a loop, so a name of any length is
        /// no call deeper.
        /// </summary>
        private static List<TypeSyntax> TypeArguments(TypeSyntax type)
        {
            // Its parts, last first.
            var parts = new List<SimpleNameSyntax>();
            var at = type is NullableTypeSyntax nullable ? nullable.ElementType : type;

            while (at is not null)
            {
                switch (at)
                {
                    case QualifiedNameSyntax qualified:
                        parts.Add(qualified.Right);
                        at = qualified.Left;
                        break;

                    case AliasQualifiedNameSyntax alias:
                        parts.Add(alias.Name);
                        at = null;
                        break;

                    case SimpleNameSyntax simple:
                        parts.Add(simple);
                        at = null;
                        break;

                    default:
                        at = null;
                        break;
                }
            }

            var arguments = new List<TypeSyntax>();

            for (var part = parts.Count - 1; part >= 0; part--)
            {
                if (parts[part] is GenericNameSyntax generic)
                {
                    arguments.AddRange(generic.TypeArgumentList.Arguments);
                }
            }

            return arguments;
        }

        private void MentionParameters(ExtractNode from, BaseParameterListSyntax? parameters, ITypeParameters typeParameters)
        {
            foreach (var parameter in parameters?.Parameters ?? default)
            {
                Mention(from, parameter.Type, typeParameters);
            }
        }

        private void Constraints(ExtractNode from, SyntaxList<TypeParameterConstraintClauseSyntax> clauses, ITypeParameters typeParameters)
        {
            foreach (var constraint in clauses.SelectMany(clause => clause.Constraints).OfType<TypeConstraintSyntax>())
            {
                Mention(from, constraint.Type, typeParameters);
            }
        }

        /// <summary>
        /// Each attribute <paramref name="lists"/> put on <paramref name="from"/>, a reference to its class: its name as written,
        /// with <c>Attribute</c> after it where it is left out - and whether it marks <paramref name="from"/> for one of .NET's own
        /// generators (<see cref="CSharpMarks.IsForGenerator"/>).
        /// </summary>
        private void Attributes(ExtractNode from, SyntaxList<AttributeListSyntax> lists, ITypeParameters typeParameters)
        {
            foreach (var attribute in lists.SelectMany(list => list.Attributes))
            {
                if (NameOf(attribute.Name) is not { } named)
                {
                    continue;
                }

                Reference(from, CodeEdgeKinds.References, AttributeClass(named.Name), named.Qualifier is null ? null : QualifiedName.Of(named.Qualifier), Line(attribute.SpanStart), attribute, marks.IsForGenerator(attribute));

                Arguments(from, attribute.Name, typeParameters);
            }
        }

        /// <summary>The class an attribute written <paramref name="name"/> is: its name with <c>Attribute</c> after it where it is left out, a generic one's count kept.</summary>
        private static string AttributeClass(string name)
        {
            var tick = name.IndexOf('`', StringComparison.Ordinal);
            var plain = tick < 0 ? name : name[..tick];
            var arity = tick < 0 ? string.Empty : name[tick..];

            return CSharpMarks.Long(plain) + arity;
        }

        /// <summary>An <c>override</c>'s reference to the member of a base type it overrides, by its name and parameters.</summary>
        private void Overrides(ExtractNode node, SyntaxTokenList modifiers, int? parameters, int line, SyntaxNode declared)
        {
            if (modifiers.Any(SyntaxKind.OverrideKeyword))
            {
                Refer(
                    new ExtractReference(node.Id, CodeEdgeKinds.Overrides, node.Name, line)
                    {
                        Arity = parameters,
                        Qualifier = new ExtractQualifier(CodeQualifierKinds.Base),
                    },
                    declared);
            }
        }

        /// <summary>A call of <paramref name="name"/>: the place of its reference among the references; none where the name is empty and none is made.</summary>
        private int? Call(ExtractNode from, string name, int arity, int line, ExtractQualifier? qualifier, SyntaxNode site)
        {
            if (name.Length == 0)
            {
                return null;
            }

            return Refer(new ExtractReference(from.Id, CodeEdgeKinds.Calls, name, line) { Arity = arity, Qualifier = qualifier }, site);
        }

        private void Reference(ExtractNode from, string kind, (string Name, string? Qualifier) target, SyntaxNode at)
            => Reference(from, kind, target.Name, target.Qualifier is null ? null : QualifiedName.Of(target.Qualifier), Line(at.SpanStart), at);

        private int Reference(ExtractNode from, string kind, string name, QualifiedName? qualifier, int line, SyntaxNode site, bool generator = false)
            => Refer(
                new ExtractReference(from.Id, kind, name, line)
                {
                    Qualifier = qualifier is null ? null : new ExtractQualifier(CodeQualifierKinds.Type, qualifier),
                    Generator = generator,
                },
                site);

        /// <summary>
        /// Of a file its compiler binds, the targets of a reference to <paramref name="node"/>, a node of the file it names by its
        /// id: that node, as bound as any; <see langword="null"/> of a file none binds.
        /// </summary>
        private IReadOnlyList<string>? Own(ExtractNode node) => sites is null ? null : [node.Id.Whole()];

        /// <summary>
        /// Keeps <paramref name="reference"/> among the file's, and tells a binder reading the file that it is made at
        /// <paramref name="site"/>, the syntax the compiler binds what it names by: none where it names nothing the compiler
        /// binds by itself - a test framework's fixture named by a string, which the binder joins by what the compiler reads of
        /// it, a data source's member, which the reader gives its symbols, a node of the file it names by its id. Answers where
        /// among the references it is.
        /// </summary>
        private int Refer(ExtractReference reference, SyntaxNode? site)
        {
            _references.Add(reference);

            if (site is not null)
            {
                sites?.Referenced(_references.Count - 1, site);
            }

            return _references.Count - 1;
        }

        /// <summary>
        /// A mark at <paramref name="at"/> of a call that binds while the code runs, in the declaration <paramref name="from"/>
        /// its code is part of (<see cref="ExtractDynamic.Node"/>) - never of its line alone, which another declaration may share.
        /// </summary>
        private void Dynamic(SyntaxNode at, string why, ExtractNode from) => _dynamic.Add(new ExtractDynamic(Line(at.SpanStart), why, DynamicCall) { Node = from.Id });

        private void Scope(QualifiedName name, QualifiedName? parent, bool open = true) => _scopes.TryAdd(name, new ExtractScope(name, open) { Parent = parent });

        private ExtractNode Add(ExtractNode node)
        {
            _nodes.Add(node);
            return node;
        }

        /// <summary>Tells that <paramref name="syntax"/> declares the node <paramref name="id"/>: its binder, where one binds the file, and what reads its own code, where that is asked (<see cref="Compared"/>).</summary>
        private void Declares(SyntaxNode syntax, QualifiedName id)
        {
            sites?.Declared(syntax, id);

            if (Compared)
            {
                _declares.Add((syntax, id));
            }
        }

        /// <summary>The id of a declaration named so, none a namespace (<see cref="CSharpIds.Of"/>).</summary>
        private QualifiedName Id(QualifiedName name) => ids.Of(name);

        /// <summary>The id of a member of <paramref name="type"/> identified by <paramref name="tail"/>: an extension block's with the block's receiver.</summary>
        private QualifiedName MemberId(TypeFrame type, string tail)
            => Id(type.IdName.Under($"{(type.Receiver is { } receiver ? $"extension({TypeText(receiver)})." : string.Empty)}{tail}"));

        /// <summary>
        /// The name a type's id is made of, and whether it is its file's alone: a file-local type's - and one declared in
        /// it - holds its file's path, as the statements at a file's top do, since many files may each have one alike.
        /// </summary>
        private (QualifiedName IdName, bool Local) Named(TypeFrame? outer, SyntaxTokenList modifiers, string name, QualifiedName qualified)
            => outer is not null ? (ExtractText.Qualify(outer.IdName, name), outer.Local)
                : modifiers.Any(SyntaxKind.FileKeyword) ? ($"{path}:{qualified}", true)
                : (qualified, false);

        /// <summary>Why the file is generated code: its name, or the marker a generator writes in the comments it begins with.</summary>
        private string? Generated() => CSharpExtractor.Generated(path, root);

        private int Line(int position) => lines.LineAt(position);

        /// <summary>The line <paramref name="node"/>'s last character is on.</summary>
        private int EndLine(SyntaxNode node) => Line(Math.Max(node.SpanStart, node.Span.End - 1));

        /// <summary>The line <paramref name="token"/> is on, where the file holds it; <see langword="null"/> where it is missing.</summary>
        private int? LineOf(SyntaxToken token) => token.RawKind == 0 || token.IsMissing ? null : Line(token.SpanStart);
    }

    /// <summary>
    /// <paramref name="declaration"/>'s header on one line, as a signature: its tokens from the first after its attributes
    /// up to <paramref name="stop"/> - the token its body or its end begins with - each run of trivia between them one
    /// space.
    /// </summary>
    private static string Header(MemberDeclarationSyntax declaration, SyntaxToken stop)
    {
        var header = new StringBuilder();
        var token = declaration.AttributeLists.Count > 0 ? declaration.AttributeLists[^1].GetLastToken().GetNextToken() : declaration.GetFirstToken();
        var previous = default(SyntaxToken);

        while (token.RawKind != 0 && token.SpanStart < declaration.Span.End && token != stop)
        {
            if (header.Length > 0 && (previous.HasTrailingTrivia || token.HasLeadingTrivia))
            {
                header.Append(' ');
            }

            header.Append(token.Text);
            previous = token;
            token = token.GetNextToken();
        }

        return ExtractText.Signature(ExtractText.Flat(header.ToString()));
    }

    /// <summary>
    /// The first sentence of the <c>&lt;summary&gt;</c> of <paramref name="declaration"/>'s documentation comment - or, of
    /// its <c>&lt;param&gt;</c> that names <paramref name="parameter"/>; <see langword="null"/> where it has none.
    /// </summary>
    private static string? Summary(SyntaxNode declaration, string? parameter = null)
    {
        var summary = declaration.GetLeadingTrivia()
            .Select(trivia => trivia.GetStructure())
            .OfType<DocumentationCommentTriviaSyntax>()
            .LastOrDefault()?
            .Content.OfType<XmlElementSyntax>()
            .FirstOrDefault(element => parameter is null
                ? element.StartTag.Name.LocalName.ValueText == "summary"
                : element.StartTag.Name.LocalName.ValueText == "param" && element.StartTag.Attributes.OfType<XmlNameAttributeSyntax>().Any(named => named.Identifier.Identifier.ValueText == parameter));

        return summary is not null && ExtractText.Flat(Prose(summary.Content)) is { Length: > 0 } text ? ExtractText.Summary(text) : null;
    }

    /// <summary>
    /// The text of a documentation comment's content as it reads: a <c>&lt;see cref&gt;</c> as what it names, an element as
    /// its text - read on a stack of its own, so an element nested any depth is no call deeper.
    /// </summary>
    private static string Prose(SyntaxList<XmlNodeSyntax> content)
    {
        var prose = new StringBuilder();

        // The contents still to read, each from where it stands: an element's is read before the rest of what holds it.
        var pending = new Stack<(SyntaxList<XmlNodeSyntax> Nodes, int At)>();
        pending.Push((content, 0));

        while (pending.TryPop(out var next))
        {
            if (next.At >= next.Nodes.Count)
            {
                continue;
            }

            pending.Push((next.Nodes, next.At + 1));

            switch (next.Nodes[next.At])
            {
                case XmlTextSyntax text:
                    foreach (var token in text.TextTokens)
                    {
                        prose.Append(token.IsKind(SyntaxKind.XmlTextLiteralNewLineToken) ? " " : token.ValueText);
                    }

                    break;

                case XmlElementSyntax element:
                    pending.Push((element.Content, 0));
                    break;

                case XmlEmptyElementSyntax empty:
                    prose.Append(empty.Attributes.FirstOrDefault() switch
                    {
                        XmlCrefAttributeSyntax cref => cref.Cref.ToString(),
                        XmlNameAttributeSyntax name => name.Identifier.Identifier.ValueText,
                        XmlTextAttributeSyntax text => string.Concat(text.TextTokens.Select(token => token.ValueText)),
                        _ => string.Empty,
                    });
                    break;

                case XmlCDataSectionSyntax data:
                    foreach (var token in data.TextTokens)
                    {
                        prose.Append(token.ValueText);
                    }

                    break;
            }
        }

        return prose.ToString();
    }

    private static IReadOnlyList<string> Modifiers(SyntaxTokenList modifiers)
        => [.. modifiers.Select(modifier => modifier.ValueText).Where(text => text.Length > 0)];

    /// <summary>
    /// The fewest and the most arguments a call of a member with <paramref name="parameters"/> takes: no most where it
    /// takes a <c>params</c> list; <paramref name="received"/> fewer at least where a call on its receiver gives one of
    /// them - an extension method's; <paramref name="extra"/> more at most where its static form takes its receiver first.
    /// </summary>
    private static (int? Min, int? Max) Arity(BaseParameterListSyntax parameters, int received, int extra)
    {
        var list = parameters.Parameters;
        var required = list.Count(parameter => parameter.Default is null && !parameter.Modifiers.Any(SyntaxKind.ParamsKeyword));
        var most = list.Any(parameter => parameter.Modifiers.Any(SyntaxKind.ParamsKeyword)) ? (int?)null : list.Count + extra;

        return (Math.Max(0, required - received), most);
    }

    /// <summary>A member's parameter types, as its id holds them: each as written, with <c>ref</c>, <c>out</c> or <c>in</c> where it says one.</summary>
    private static string ParameterTypes(BaseParameterListSyntax parameters)
        => string.Join(',', parameters.Parameters.Select(parameter =>
            string.Concat(parameter.Modifiers.Where(modifier => modifier.IsKind(SyntaxKind.RefKeyword) || modifier.IsKind(SyntaxKind.OutKeyword) || modifier.IsKind(SyntaxKind.InKeyword) || modifier.IsKind(SyntaxKind.ReadOnlyKeyword))
                .Select(modifier => $"{modifier.ValueText} ")) + (parameter.Type is { } type ? TypeText(type) : "?")));

    /// <summary>The interface an explicit implementation names, as the member's id begins with it.</summary>
    private static string Explicit(ExplicitInterfaceSpecifierSyntax? specifier)
        => specifier is not null && Written(specifier.Name) is { } written ? $"{written}." : string.Empty;

    /// <summary>
    /// <paramref name="type"/> as written with no trivia and no tuple element's name, which changes no type: a space only
    /// between two words, so <c>(int a, int b)</c> is <c>(int,int)</c>.
    /// </summary>
    private static string TypeText(SyntaxNode type)
    {
        var text = new StringBuilder();

        foreach (var token in type.DescendantTokens().Where(token => token.Text.Length > 0 && !(token.Parent is TupleElementSyntax element && token == element.Identifier)))
        {
            if (text.Length > 0 && IsWordy(text[^1]) && IsWordy(token.Text[0]))
            {
                text.Append(' ');
            }

            text.Append(token.Text);
        }

        return text.ToString();

        static bool IsWordy(char at) => char.IsLetterOrDigit(at) || at is '_' or '@';
    }

    /// <summary>
    /// The type a type's syntax names, as a reference names it: its name - a generic one's with its count of type
    /// arguments - and the qualifier written before it; <see langword="null"/> where it names none, or the file is cut
    /// inside it.
    /// </summary>
    internal static (string Name, string? Qualifier)? NameOf(TypeSyntax type)
    {
        // `A?` and `global::A` name A: unwrapped on a loop, however many the parser nests.
        while (true)
        {
            switch (type)
            {
                case AliasQualifiedNameSyntax aliased:
                    type = aliased.Name;
                    continue;

                case NullableTypeSyntax nullable:
                    type = nullable.ElementType;
                    continue;

                case QualifiedNameSyntax qualified:
                    return Named(qualified.Right) is { } right && Written(qualified.Left) is { } left ? (right, left) : null;

                case SimpleNameSyntax simple:
                    return Named(simple) is { } name ? (name, null) : null;

                default:
                    return null;
            }
        }

        static string? Named(SimpleNameSyntax name) => name.Identifier.ValueText.Length > 0 ? SimpleName(name) : null;
    }

    /// <summary>
    /// A type as a value of it is qualified by: its name as written, a generic one with its count of type arguments;
    /// <c>dynamic</c> as itself; <see langword="null"/> where the file does not say one - <c>var</c>, an array, a tuple, a
    /// pointer.
    /// </summary>
    private static string? Key(TypeSyntax type)
    {
        // `A?`, `ref A` and `scoped A` are A: unwrapped on a loop, however many the parser nests.
        while (true)
        {
            switch (type)
            {
                case NullableTypeSyntax nullable:
                    type = nullable.ElementType;
                    continue;

                case RefTypeSyntax reference:
                    type = reference.Type;
                    continue;

                case ScopedTypeSyntax scoped:
                    type = scoped.Type;
                    continue;

                case IdentifierNameSyntax { IsVar: true }:
                    return null;

                case IdentifierNameSyntax { Identifier.ValueText: DynamicType }:
                    return DynamicType;

                case NameSyntax or PredefinedTypeSyntax:
                    return Written(type);

                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// The .NET collections whose <c>TryGetValue</c> gives as its out argument what they hold - a dictionary's value, a
    /// set's own item, a keyed collection's item - which is their last type argument, by their names as the file writes
    /// them, since no reference is resolved.
    /// </summary>
    private static readonly HashSet<string> HeldByLast = new(StringComparer.Ordinal)
    {
        "Dictionary", "IDictionary", "IReadOnlyDictionary", "ReadOnlyDictionary", "ConcurrentDictionary", "SortedDictionary", "SortedList",
        "OrderedDictionary", "FrozenDictionary", "ImmutableDictionary", "ImmutableSortedDictionary", "IImmutableDictionary", "ConditionalWeakTable",
        "KeyedCollection", "HashSet", "SortedSet", "FrozenSet", "ImmutableHashSet", "ImmutableSortedSet", "IImmutableSet",
    };

    /// <summary>
    /// The .NET collections a <c>foreach</c> walks each of their items of - a list's, a set's, a queue's, a span's, a
    /// grouping's, a keyed collection's - which is their last type argument, by their names as the file writes them; a
    /// dictionary, whose items are its pairs, is none.
    /// </summary>
    private static readonly HashSet<string> EachByLast = new(StringComparer.Ordinal)
    {
        "IEnumerable", "IAsyncEnumerable", "ICollection", "IReadOnlyCollection", "IList", "IReadOnlyList", "List", "LinkedList",
        "Collection", "ReadOnlyCollection", "ObservableCollection", "KeyedCollection", "ISet", "IReadOnlySet", "HashSet", "SortedSet",
        "FrozenSet", "ImmutableHashSet", "ImmutableSortedSet", "IImmutableSet", "ImmutableArray", "ImmutableList", "IImmutableList",
        "ImmutableQueue", "IImmutableQueue", "ImmutableStack", "IImmutableStack", "Queue", "Stack", "ConcurrentBag", "ConcurrentQueue",
        "ConcurrentStack", "BlockingCollection", "IProducerConsumerCollection", "IOrderedEnumerable", "IQueryable", "IOrderedQueryable",
        "IGrouping", "Span", "ReadOnlySpan", "ArraySegment",
    };

    /// <summary>
    /// What a value of a .NET collection's type gives of what it holds, as the type it is declared with says: what its
    /// <c>TryGetValue</c> gives as its out argument, and each item a <c>foreach</c>, a query's <c>from</c> or a <c>join</c>
    /// walks of it - each as a named qualifier names it, <see langword="null"/> where it gives none.
    /// </summary>
    /// <param name="Got">What its <c>TryGetValue</c> gives (<see cref="HeldByLast"/>).</param>
    /// <param name="Each">Each item it is walked of (<see cref="EachByLast"/>, an array's element).</param>
    private sealed record Holding(string? Got, string? Each);

    /// <summary>
    /// What a value declared as <paramref name="type"/> holds (<see cref="Holding"/>): where it is an array, each item its
    /// element type; where it is one of <see cref="HeldByLast"/> or <see cref="EachByLast"/> given type arguments, the type
    /// its last one is, as a named qualifier names it (<see cref="ValueKey"/>); <see langword="null"/> where it is any
    /// other, that type is one of <paramref name="typeParameters"/> or <c>dynamic</c>, or <paramref name="type"/> is none.
    /// </summary>
    private static Holding? Holds(TypeSyntax? type, ITypeParameters typeParameters)
    {
        while (type is NullableTypeSyntax nullable)
        {
            type = nullable.ElementType;
        }

        if (type is ArrayTypeSyntax array)
        {
            return ValueKey(array.ElementType, typeParameters) is { } element && element != DynamicType ? new Holding(null, element) : null;
        }

        var generic = type switch
        {
            GenericNameSyntax named => named,
            QualifiedNameSyntax { Right: GenericNameSyntax named } => named,
            AliasQualifiedNameSyntax { Name: GenericNameSyntax named } => named,
            _ => null,
        };

        if (generic is not { TypeArgumentList.Arguments.Count: > 0 }
            || ValueKey(generic.TypeArgumentList.Arguments[^1], typeParameters) is not { } held || held == DynamicType)
        {
            return null;
        }

        var name = generic.Identifier.ValueText;
        var holding = new Holding(HeldByLast.Contains(name) ? held : null, EachByLast.Contains(name) ? held : null);

        return holding is { Got: null, Each: null } ? null : holding;
    }

    /// <summary>The name of the method C# calls to take a value apart: a deconstruction's and a positional pattern's.</summary>
    private const string Deconstruct = "Deconstruct";

    /// <summary>
    /// How many parts the left side of a deconstruction, or what a <c>foreach</c> takes each item apart into, names -
    /// <c>var (a, b)</c>, <c>(a, b)</c>, <c>(var a, var b)</c>; none where it is no deconstruction.
    /// </summary>
    private static int? Parts(ExpressionSyntax? left) => left switch
    {
        DeclarationExpressionSyntax { Designation: ParenthesizedVariableDesignationSyntax designation } => designation.Variables.Count,
        TupleExpressionSyntax tuple => tuple.Arguments.Count,
        _ => null,
    };

    /// <summary>
    /// The deconstruction a part of whose left side <paramref name="inner"/> is - climbed through the tuples and designations
    /// around it - where it is one: what takes the whole apart, a <c>foreach</c> or an assignment; none where it is no part of
    /// one. Each node's answer is kept (<see cref="Walked.Taken"/>), so the parts of a deconstruction of any depth are climbed
    /// once.
    /// </summary>
    private static SyntaxNode? Taken(SyntaxNode inner, Walked walk)
    {
        var climbed = new List<SyntaxNode>();
        SyntaxNode? whole = null;

        for (var at = inner; ;)
        {
            if (walk.Taken.TryGetValue(at, out var known))
            {
                whole = known;
                break;
            }

            climbed.Add(at);

            if (at.Parent is ParenthesizedVariableDesignationSyntax or ArgumentSyntax { Parent: TupleExpressionSyntax } or TupleExpressionSyntax or DeclarationExpressionSyntax { Parent: ArgumentSyntax })
            {
                at = at.Parent;
                continue;
            }

            whole = at.Parent switch
            {
                DeclarationExpressionSyntax { Parent: AssignmentExpressionSyntax assignment } declaration when ReferenceEquals(assignment.Left, declaration) => assignment,
                DeclarationExpressionSyntax { Parent: ForEachVariableStatementSyntax loop } => loop,
                AssignmentExpressionSyntax assignment when ReferenceEquals(assignment.Left, at) && assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) => assignment,
                ForEachVariableStatementSyntax loop when ReferenceEquals(loop.Variable, at) => loop,
                _ => null,
            };

            break;
        }

        foreach (var at in climbed)
        {
            walk.Taken[at] = whole;
        }

        return whole;
    }

    /// <summary>Whether <paramref name="whole"/>, a deconstruction, takes apart a tuple the code writes, which C# takes apart by itself.</summary>
    private static bool ApartByItself(SyntaxNode whole) => whole is AssignmentExpressionSyntax { Right: TupleExpressionSyntax };

    /// <summary>
    /// What an item of <paramref name="walked"/>, what a <c>foreach</c> walks, is: of the type of what a variable, a parameter or
    /// a field of a .NET collection's type it names holds (<see cref="Holds"/>); else a value of no type the file says.
    /// </summary>
    private static ExtractQualifier ItemOf(ExpressionSyntax walked, Walked walk)
        => ValueNamed(walked) is (var name, var throughThis) && walk.Known.HeldBy(name, throughThis) is { Each: { } each }
            ? new ExtractQualifier(CodeQualifierKinds.Type, each)
            : new ExtractQualifier(CodeQualifierKinds.Value);

    /// <summary>
    /// Whether <paramref name="value"/> is what a <c>foreach</c>, a query's <c>from</c> or a <c>join</c> walks, whose
    /// variable is each item of it, never it.
    /// </summary>
    private static bool Walks(ExpressionSyntax value) => value.Parent switch
    {
        ForEachStatementSyntax loop => ReferenceEquals(loop.Expression, value),
        FromClauseSyntax clause => ReferenceEquals(clause.Expression, value),
        JoinClauseSyntax clause => ReferenceEquals(clause.InExpression, value),
        _ => false,
    };

    /// <summary>
    /// The value <paramref name="written"/> names, by its name and whether it is named through <c>this</c>: a variable, a
    /// parameter or a field named alone, or a field after <c>this.</c> - past its parentheses and its null-forgiving marks;
    /// <see langword="null"/> where it is anything else.
    /// </summary>
    private static (string Name, bool ThroughThis)? ValueNamed(ExpressionSyntax? written) => Bare(written) switch
    {
        IdentifierNameSyntax name => (name.Identifier.ValueText, false),
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax name } => (name.Identifier.ValueText, true),
        _ => null,
    };

    /// <summary>
    /// The value whose <c>TryGetValue</c> gives <paramref name="given"/> as its out argument, by its name and whether it is
    /// named through <c>this</c> (<see cref="ValueNamed"/>); <see langword="null"/> where it is given to anything else.
    /// </summary>
    private static (string Name, bool ThroughThis)? Holder(DeclarationExpressionSyntax given)
        => given.Parent is ArgumentSyntax argument && argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
            && argument.Parent is ArgumentListSyntax { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "TryGetValue" } call } }
            ? ValueNamed(call.Expression)
            : null;

    /// <summary>
    /// <paramref name="declared"/>'s fields, properties and primary constructor's parameters of a .NET collection's type, by
    /// name, each with what it holds (<see cref="Holds"/>).
    /// </summary>
    private static Dictionary<string, Holding> FieldsHeld(BaseTypeDeclarationSyntax declared, ITypeParameters typeParameters)
    {
        var held = new Dictionary<string, Holding>(StringComparer.Ordinal);

        if (declared is not TypeDeclarationSyntax typed)
        {
            return held;
        }

        // Each name as FieldTypes takes it: the first that declares it.
        var named = new HashSet<string>(StringComparer.Ordinal);

        void Add(string name, TypeSyntax? type)
        {
            if (named.Add(name) && name.Length > 0 && Holds(type, typeParameters) is { } key)
            {
                held[name] = key;
            }
        }

        foreach (var parameter in typed.ParameterList?.Parameters ?? default)
        {
            Add(parameter.Identifier.ValueText, parameter.Type);
        }

        foreach (var member in typed.Members)
        {
            switch (member)
            {
                case BaseFieldDeclarationSyntax field:
                    foreach (var variable in field.Declaration.Variables)
                    {
                        Add(variable.Identifier.ValueText, field.Declaration.Type);
                    }

                    break;

                case PropertyDeclarationSyntax { ExplicitInterfaceSpecifier: null } property:
                    Add(property.Identifier.ValueText, property.Type);
                    break;

                case EventDeclarationSyntax { ExplicitInterfaceSpecifier: null } declaredEvent:
                    Add(declaredEvent.Identifier.ValueText, declaredEvent.Type);
                    break;
            }
        }

        return held;
    }

    /// <summary>
    /// The type a value declared as <paramref name="type"/> is, as a named qualifier names it: its <see cref="Key"/>,
    /// <c>dynamic</c> kept; <see langword="null"/> for one of <paramref name="typeParameters"/>, which is whatever it is
    /// given.
    /// </summary>
    private static string? ValueKey(TypeSyntax type, ITypeParameters typeParameters)
        => Key(type) is { } key && !typeParameters.Contains(key) ? key : null;

    /// <summary>The type a member's value is declared with, as its node says it: a <c>dynamic</c> one says none, since no call on it binds.</summary>
    private static string? NodeValueType(TypeSyntax type, ITypeParameters typeParameters)
        => ValueKey(type, typeParameters) is { } key && key != DynamicType ? key : null;

    /// <summary>Stacks <paramref name="items"/> on <paramref name="pending"/>, the first on top: read in the order given, before what was stacked before them.</summary>
    private static void Stacked<T>(Stack<T> pending, IEnumerable<T> items)
    {
        var listed = items as IReadOnlyList<T> ?? [.. items];

        for (var at = listed.Count - 1; at >= 0; at--)
        {
            pending.Push(listed[at]);
        }
    }

    /// <summary>
    /// The instance methods C# calls by a contract and by no name the code writes - a <c>foreach</c>'s
    /// <c>GetEnumerator</c>, an <c>await</c>'s <c>GetAwaiter</c> - and those every value's equality, hashing, ordering and
    /// printing call, wherever a value of the type is used. A deconstruction's <c>Deconstruct</c> is none: each deconstruction
    /// is a call of it - the one its compiler binds, where one binds the file, else the reader's (<see cref="Deconstruct"/>).
    /// </summary>
    private static readonly HashSet<string> CalledUnnamed = new(StringComparer.Ordinal)
    {
        "GetEnumerator", "GetAsyncEnumerator", "GetAwaiter", "Equals", "GetHashCode", "ToString", "CompareTo",
    };

    /// <summary>
    /// Whether <paramref name="member"/> runs where a value of its type is used, though no code names it: an operator and a
    /// conversion, which an expression's operators and casts run, and an instance method C# or every value calls by a
    /// contract (<see cref="CalledUnnamed"/>) - what runs it is whatever uses its type.
    /// </summary>
    private static bool RunsUnnamed(BaseMethodDeclarationSyntax member) => member switch
    {
        OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax => true,
        MethodDeclarationSyntax method => !method.Modifiers.Any(SyntaxKind.StaticKeyword) && CalledUnnamed.Contains(method.Identifier.ValueText),
        _ => false,
    };

    /// <summary>Whether <paramref name="type"/> is a word C# reads as a type of its own where it is written alone: <c>var</c>, <c>dynamic</c>, <c>nint</c> and their kin.</summary>
    private static bool IsContextual(TypeSyntax type)
        => type.IsVar || type.IsNint || type.IsNuint || type.IsUnmanaged || type.IsNotNull || type is IdentifierNameSyntax { Identifier.ValueText: DynamicType };

    /// <summary>
    /// The name <paramref name="written"/> - a namespace, a type or an alias as a project file's <c>Using</c> item writes it - is,
    /// read as a using directive's name is (<see cref="Written"/>); <see langword="null"/> where it is no such name, whole.
    /// </summary>
    /// <param name="written">The text, as the project file gives it.</param>
    internal static string? NameOf(string written)
    {
        var text = written.Trim();
        var name = SyntaxFactory.ParseName(text);

        return text.Length == 0 || name.ContainsDiagnostics || name.FullSpan.Length != text.Length ? null : Written(name);
    }

    /// <summary>
    /// A name the code writes - a namespace, a type, a chain of member access - as one dotted name, each generic part
    /// with its count of type arguments, <c>global::</c> left out; <see langword="null"/> where it is anything else. Read
    /// from its end on a loop, so a name of any length is no call deeper.
    /// </summary>
    internal static string? Written(ExpressionSyntax? name)
    {
        // Its names, last first.
        var names = new List<string>();

        for (var at = name; ;)
        {
            switch (at)
            {
                case SimpleNameSyntax simple when simple.Identifier.ValueText.Length > 0:
                    names.Add(SimpleName(simple));
                    break;

                case PredefinedTypeSyntax predefined:
                    names.Add(predefined.Keyword.ValueText);
                    break;

                case AliasQualifiedNameSyntax aliased:
                    at = aliased.Name;
                    continue;

                case QualifiedNameSyntax { Right.Identifier.ValueText.Length: > 0 } qualified:
                    names.Add(SimpleName(qualified.Right));
                    at = qualified.Left;
                    continue;

                case MemberAccessExpressionSyntax { Name.Identifier.ValueText.Length: > 0 } access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression):
                    names.Add(SimpleName(access.Name));
                    at = access.Expression;
                    continue;

                default:
                    return null;
            }

            names.Reverse();
            return string.Join('.', names);
        }
    }

    /// <summary>The name <paramref name="name"/> writes: a generic one's with its count of type arguments.</summary>
    private static string SimpleName(SimpleNameSyntax name)
        => name is GenericNameSyntax generic ? Generic(generic.Identifier.ValueText, generic.TypeArgumentList.Arguments.Count) : name.Identifier.ValueText;

    /// <summary>Whether <paramref name="expression"/> is <c>nameof(...)</c>, which names a member by the code and not by a string.</summary>
    private static bool IsNameOf(ExpressionSyntax expression)
        => expression is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } };

    /// <summary><paramref name="expression"/> past its parentheses and its null-forgiving marks, on a loop, however many there are.</summary>
    internal static ExpressionSyntax? Bare(ExpressionSyntax? expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;

                case PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    expression = suppressed.Operand;
                    continue;

                default:
                    return expression;
            }
        }
    }

    /// <summary>The text <paramref name="expression"/> gives where it is <c>nameof(...)</c> - the last name its argument writes; <see langword="null"/> where it is anything else.</summary>
    internal static string? NamedBy(ExpressionSyntax expression)
    {
        if (!IsNameOf(expression) || expression is not InvocationExpressionSyntax { ArgumentList.Arguments: { Count: 1 } arguments })
        {
            return null;
        }

        var given = arguments[0].Expression switch
        {
            SimpleNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            AliasQualifiedNameSyntax aliased => aliased.Name.Identifier.ValueText,
            _ => string.Empty,
        };

        return given.Length > 0 ? given : null;
    }

    /// <summary>A name with its count of type parameters after a backtick, where it has some.</summary>
    private static string Generic(string name, int count) => count > 0 ? $"{name}`{count.ToString(CultureInfo.InvariantCulture)}" : name;

    /// <summary>A name without its count of type parameters.</summary>
    internal static string Plain(string name) => name.IndexOf('`', StringComparison.Ordinal) is var tick and >= 0 ? name[..tick] : name;

    /// <summary>
    /// Whether a base a class names first is named as an interface is in C#: an I, a capital letter and then a small one -
    /// <c>IShape</c>, not <c>IOException</c>. Read only of a file no compiler binds: of a bound one, what the base is comes from
    /// the type its compiler binds it to (<see cref="CSharpReadSites.IsInterface"/>), never from its name.
    /// </summary>
    internal static bool LooksLikeInterface(string name) => name.Length > 2 && name[0] == 'I' && char.IsUpper(name[1]) && char.IsLower(name[2]);

    /// <summary>
    /// How deep a C# text nests as the compiler reads it: a measure taken before the parse, by one pass over its characters
    /// on a loop of this reader's own, so the parse is given a stack that holds it (<see cref="Parse"/>). It reads the text
    /// as the lexer does - a string, a character and a comment one token each, an interpolated string's holes code, what a
    /// directive's branch leaves out no code, the parse defining no symbol but those the file defines - and counts a level
    /// for each bracket and brace open - two for a call's argument list - each interpolated string and each of its holes, each angle bracket a generic may
    /// open, each element of a documentation comment, each parenthesis and negation of a directive's condition, and each
    /// thing that holds the next with no bracket - a lambda's arrow, an assignment, a conditional, a unary operator, a cast,
    /// a statement that holds a statement, a label - until the statement or the item of the list it is in ends.
    /// </summary>
    /// <remarks>
    /// The parser's own guard ends a parse short of stack where its recursion nears the stack's end, but its speculative
    /// scans of types, its lexer's interpolated strings and its documentation comments recurse unguarded, and those nest
    /// by brackets, holes and elements, each counted. What nests with no bracket is counted once a level, however the
    /// parser takes it, and where it reads a nesting as ended that the parser still holds - a statement's head before a
    /// block that is no statement's - the parser's guard ends the parse, and it is parsed again on more
    /// (<see cref="Parse"/>). A level counted that the parser does not take costs a thread a little more stack, reserved
    /// and taken only as it is reached.
    /// </remarks>
    private sealed class Nesting
    {
        /// <summary>How much the lexer could recurse for each text <see cref="Lexed"/> was asked of, kept while the text is.</summary>
        private static readonly ConditionalWeakTable<CodeText, StrongBox<long>> LexedDepths = new();

        private readonly CodeText _text;

        /// <summary>The brackets, braces, interpolated strings and holes open, the innermost on top.</summary>
        private readonly Stack<Frame> _frames = new();

        /// <summary>The directives' branches open, the innermost on top.</summary>
        private readonly Stack<Branch> _branches = new();

        /// <summary>The symbols the file defines where its code is read.</summary>
        private readonly HashSet<string> _defined = new(StringComparer.Ordinal);

        private long _at;

        /// <summary>The levels the open frames are themselves.</summary>
        private long _levels;

        /// <summary>The levels the open frames hold below them, beyond themselves: what nested with no bracket where each opened.</summary>
        private long _held;

        /// <summary>The levels an expression nests to with no bracket in the item of the list or the statement the read is in.</summary>
        private long _expression;

        /// <summary>The levels statements that hold the next nest to, in the statement the read is in.</summary>
        private long _statement;

        /// <summary>The angle brackets a generic may have open since the statement or the block began.</summary>
        private long _angles;

        /// <summary>How many interpolated strings' holes are open, in which no directive stands.</summary>
        private int _holes;

        private long _most;
        private long _mostAt;

        /// <summary>Whether the token before is an operand, after which an operator is a binary one.</summary>
        private bool _operand;

        /// <summary>Whether the token before is a <c>)</c>: an operand after it is a cast's.</summary>
        private bool _closedParen;

        /// <summary>Whether a statement begins here: a name read here and a colon after it are a label.</summary>
        private bool _statementStart = true;

        /// <summary>Whether the token before is a name a statement begins with, which a colon makes a label.</summary>
        private bool _labelCandidate;

        /// <summary>Whether a brace opened now begins an expression's - an initializer, a lambda's body, a switch's arms - and not a statement's or a declaration's.</summary>
        private bool _expressionBrace;

        /// <summary>Whether an initializer may follow - after <c>new</c>, <c>delegate</c>, <c>stackalloc</c>, <c>is</c> or <c>case</c> - so a brace begins an expression's.</summary>
        private bool _initializes;

        /// <summary>Whether only whitespace stands before the read on its line, where a directive may begin.</summary>
        private bool _lineStart = true;

        /// <summary>The elements of the documentation comment read open, and what the read of its XML is in.</summary>
        private long _elements;
        private XmlPart _xml;
        private char _xmlQuote;

        /// <summary>The text as <see cref="Flat"/> gives it, as far as it is read; null where only its depth is asked.</summary>
        private char[]? _flat;

        private Nesting(CodeText text) => _text = text;

        private enum XmlPart
        {
            Content,
            Tag,
            Quoted,
            EndTag,
            Comment,
            Data,
            Instruction,
        }

        /// <summary>How deep <paramref name="text"/> nests, in levels the parser takes, and where it nests deepest.</summary>
        public static (long Depth, long At) Of(CodeText text)
        {
            var nesting = new Nesting(text);
            nesting.Read();
            return (nesting._most, nesting._mostAt);
        }

        /// <summary>
        /// <paramref name="code"/> with each interpolated string of it as the code its holes hold, each hole between braces: what else the string writes - its quotes, its text, a hole's format - is spaces, so
        /// every character of code, and every line, stands where it stood; a directive's line is spaces too, for it is no code and would have a lexer leave some of the rest out. A lexer reads the whole of it on one level.
        /// </summary>
        public static string Flat(string code)
        {
            var nesting = new Nesting(CodeText.Of(code)) { _flat = code.ToCharArray() };
            nesting.Read();
            return new string(nesting._flat);
        }

        /// <summary>
        /// How deep the lexer alone could recurse into <paramref name="text"/> lexed from any place in it - into an
        /// interpolated string's holes and what they hold, no more than every dollar sign and every bracket the text holds
        /// where it holds a dollar sign, and into a directive's condition, no more than one line's parentheses and
        /// negations - counted once for each text, so many lexes of one text cost one count.
        /// </summary>
        public static long Lexed(CodeText text) => LexedDepths.GetValue(text, static counted =>
        {
            long dollars = 0, brackets = 0, directive = 0, line = 0;
            var (lineStart, inDirective) = (true, false);

            for (long at = 0; at < counted.Length; at++)
            {
                var character = counted[at];

                if (character is '\r' or '\n')
                {
                    (directive, line, lineStart, inDirective) = (Math.Max(directive, line), 0, true, false);
                    continue;
                }

                inDirective |= lineStart && character == '#';
                lineStart &= char.IsWhiteSpace(character);
                dollars += character == '$' ? 1 : 0;
                brackets += character is '(' or '[' or '{' ? 1 : 0;
                line += inDirective && character is '(' or '!' ? 1 : 0;
            }

            return new StrongBox<long>((dollars > 0 ? dollars + brackets : 0) + Math.Max(directive, line));
        }).Value;

        /// <summary>What stands from <paramref name="from"/> to the read is no code: spaces, but for its line breaks, and <paramref name="brace"/> last where it opens or closes a hole.</summary>
        private void Blank(long from, char? brace = null)
        {
            for (var at = from; _flat is not null && at < _at; at++)
            {
                _flat[at] = brace is { } last && at == _at - 1 ? last : _flat[at] is '\r' or '\n' ? _flat[at] : ' ';
            }
        }

        private long Depth => _levels + _held + _expression + _statement + _angles;

        private bool Active => !_branches.TryPeek(out var branch) || branch.Active;

        private void Read()
        {
            while (_at < _text.Length)
            {
                if (!Active)
                {
                    Disabled();
                }
                else if (_frames.TryPeek(out var top) && top.Kind == Frame.Interpolated)
                {
                    var (from, frames) = (_at, _frames.Count);
                    StringPart(top);
                    Blank(from, _frames.Count > frames ? '{' : null);
                }
                else
                {
                    Token();
                }
            }
        }

        /// <summary>Records the depth now, and <paramref name="beyond"/> more levels, where it is the deepest yet, at <paramref name="at"/>.</summary>
        private void Note(long beyond = 0, long at = -1)
        {
            if (Depth + beyond > _most)
            {
                _most = Depth + beyond;
                _mostAt = Math.Clamp(at < 0 ? _at : at, 0, Math.Max(0, _text.Length - 1));
            }
        }

        private char Peek(int ahead) => _at + ahead < _text.Length ? _text[_at + ahead] : '\0';

        /// <summary>How long the longest keyword the read tells a word apart by is: <c>stackalloc</c>'s ten, and room to spare.</summary>
        private const int LongestKeyword = 16;

        /// <summary>How many of <paramref name="character"/> stand in a run from the read on.</summary>
        private long Run(char character)
        {
            var at = _at;

            while (at < _text.Length && _text[at] == character)
            {
                at++;
            }

            return at - _at;
        }

        /// <summary>Where the line <paramref name="at"/> is on ends: at its line break, or the text's end.</summary>
        private long LineEnd(long at)
        {
            var found = at < _text.Length ? _text.FindAny("\r\n", at, _text.Length) : -1;
            return found < 0 ? _text.Length : found;
        }

        /// <summary>One line a directive's branch leaves out: no code, read for a directive alone.</summary>
        private void Disabled()
        {
            var at = _at;

            while (at < _text.Length && _text[at] is ' ' or '\t' or '\f' or '\v')
            {
                at++;
            }

            if (at < _text.Length && _text[at] == '#')
            {
                _at = at;
                Directive();
            }
            else
            {
                _at = LineEnd(at);
            }

            _at += _at < _text.Length && _text[_at] == '\r' ? 1 : 0;
            _at += _at < _text.Length && _text[_at] == '\n' ? 1 : 0;
            _lineStart = true;
        }

        /// <summary>One token of code, or the whitespace, the comment or the directive before the next.</summary>
        private void Token()
        {
            var character = _text[_at];

            if (character is '\r' or '\n')
            {
                _at++;
                _lineStart = true;
                return;
            }

            if (char.IsWhiteSpace(character))
            {
                _at++;
                return;
            }

            if (character == '#' && _lineStart && _holes == 0)
            {
                if (_flat is not null)
                {
                    var from = _at;
                    _at = LineEnd(from);
                    Blank(from);
                    return;
                }

                Directive();
                return;
            }

            _lineStart = false;
            var next = Peek(1);

            if (character == '/' && next == '/')
            {
                if (Peek(2) == '/' && Peek(3) != '/')
                {
                    DocumentationLines();
                }
                else
                {
                    _at = LineEnd(_at);
                }

                return;
            }

            if (character == '/' && next == '*')
            {
                var end = _at + 2 <= _text.Length ? _text.IndexOf("*/", _at + 2) : -1;
                var close = end < 0 ? _text.Length : end + 2;

                if (Peek(2) == '*' && Peek(3) != '/')
                {
                    Documentation(_at + 3, end < 0 ? _text.Length : end);
                }

                _at = close;
                return;
            }

            var label = _labelCandidate;
            var cast = _closedParen;
            var statementStart = _statementStart;
            (_labelCandidate, _closedParen, _statementStart) = (false, false, false);

            if (IsNameStart(character) || (character == '@' && IsNameStart(next)) || character == '\\')
            {
                Word(cast, statementStart);
                return;
            }

            if (char.IsDigit(character) || (character == '.' && char.IsDigit(next)))
            {
                Operand(cast);
                Number();
                return;
            }

            if (character is '"' or '$' || (character == '@' && next is '"' or '$'))
            {
                Operand(cast);
                OpenString();
                return;
            }

            if (character == '\'')
            {
                Operand(cast);
                Character();
                return;
            }

            Punctuation(character, next, cast, label);
        }

        /// <summary>A name or a keyword: what nests after it counted, an operand else.</summary>
        private void Word(bool cast, bool statementStart)
        {
            var start = _at;
            _at++;

            while (_at < _text.Length && (IsNamePart(_text[_at]) || _text[_at] == '\\'))
            {
                _at++;
            }

            if (cast)
            {
                _expression++;
            }

            // No word the read tells apart is longer than a keyword: a longer one is none of them, and is never made a string.
            switch (_at - start <= LongestKeyword ? _text.Slice(start, _at) : string.Empty)
            {
                // A statement that holds the next, its block a statement's.
                case "if" or "else" or "while" or "for" or "foreach" or "do" or "using" or "lock" or "fixed" or "try" or "catch" or "finally" or "checked" or "unchecked" or "unsafe":
                    _statement++;
                    (_operand, _expressionBrace) = (false, false);
                    break;

                // What may be followed by an initializer, its braces an expression's.
                case "new" or "delegate" or "stackalloc" or "is" or "case":
                    _expression++;
                    (_operand, _expressionBrace, _initializes) = (false, true, true);
                    break;

                // What holds the expression after it.
                case "await" or "throw" or "return" or "yield" or "ref" or "out" or "in" or "not" or "and" or "or" or "with" or "switch" or "from" or "when" or "typeof" or "sizeof":
                    _expression++;
                    (_operand, _expressionBrace) = (false, true);
                    break;

                default:
                    (_operand, _expressionBrace, _labelCandidate) = (true, false, statementStart);
                    break;
            }

            Note();
        }

        /// <summary>A number, a string or a character: an operand, a cast's where a <c>)</c> is before it.</summary>
        private void Operand(bool cast)
        {
            if (cast)
            {
                _expression++;
                Note();
            }

            (_operand, _expressionBrace) = (true, false);
        }

        private void Number()
        {
            while (_at < _text.Length && (IsNamePart(_text[_at]) || (_text[_at] == '.' && char.IsDigit(Peek(1)))))
            {
                _at++;
            }
        }

        /// <summary>A character literal: to its closing quote, or its line's end.</summary>
        private void Character()
        {
            _at += Peek(1) == '\\' ? 3 : 2;

            while (_at < _text.Length && _text[_at] is not ('\'' or '\r' or '\n'))
            {
                _at++;
            }

            _at = Math.Min(_at + (_at < _text.Length && _text[_at] == '\'' ? 1 : 0), _text.Length);
        }

        /// <summary>An operator or a bracket.</summary>
        private void Punctuation(char character, char next, bool cast, bool label)
        {
            switch (character)
            {
                case '(':
                    if (cast)
                    {
                        _expression++;
                    }

                    // A call's argument list holds its arguments a level below the call: two levels for one parenthesis.
                    Open(Frame.Paren, expression: true, levels: _operand ? 2 : 1);
                    return;

                case '[':
                    Open(Frame.Bracket, expression: true);
                    return;

                case '{':
                    Open(Frame.Brace, expression: _expressionBrace || _initializes);
                    return;

                case ')':
                    Close(Frame.Paren);
                    _closedParen = true;
                    return;

                case ']':
                    Close(Frame.Bracket);
                    return;

                case '}':
                    CloseBrace();
                    return;

                case ';':
                    _at++;
                    (_expression, _statement, _angles) = (0, 0, 0);
                    (_initializes, _statementStart, _operand, _expressionBrace) = (false, true, false, false);
                    return;

                case ',':
                    _at++;
                    _expression = 0;
                    (_initializes, _operand, _expressionBrace) = (false, false, true);
                    return;

                case '=' when next == '=':
                    Binary(2);
                    return;

                // An assignment and a lambda's arrow hold what is after them.
                case '=':
                    Nest(next == '>' ? 2 : 1);
                    return;

                case '?' when next == '.' && !char.IsDigit(Peek(2)):
                    _at += 2;
                    (_operand, _expressionBrace) = (false, false);
                    return;

                case '?' when next == '[':
                    _at++;
                    (_operand, _expressionBrace) = (false, false);
                    return;

                // A conditional, a null-coalescing and a nullable type's mark.
                case '?':
                    Nest(next == '?' ? Peek(2) == '=' ? 3 : 2 : 1);
                    return;

                case ':' when next == ':':
                    _at += 2;
                    (_operand, _expressionBrace) = (false, false);
                    return;

                // A colon in a hole begins its format, which is no code.
                case ':' when _frames.TryPeek(out var top) && top.Kind == Frame.Hole:
                    Format(top);
                    return;

                case ':':
                    _at++;

                    if (label)
                    {
                        _statement++;
                        Note();
                    }

                    (_operand, _expressionBrace, _initializes, _statementStart) = (false, false, false, true);
                    return;

                case '!' when next == '=':
                    Binary(2);
                    return;

                // A postfix ! forgives a null, and holds nothing.
                case '!' when _operand:
                    _at++;
                    return;

                case '!' or '~':
                    Nest(1);
                    return;

                case '+' or '-' when next == character:
                    if (_operand)
                    {
                        _at += 2;
                    }
                    else
                    {
                        Nest(2);
                    }

                    return;

                case '-' when next == '>':
                    _at += 2;
                    (_operand, _expressionBrace) = (false, false);
                    return;

                case '+' or '-' or '*' or '&' or '^' or '|' or '/' or '%' when next == '=':
                    Nest(2);
                    return;

                case '&' when next == '&':
                case '|' when next == '|':
                    Binary(2);
                    return;

                // A unary operator holds its operand; a binary one, read on a loop, nothing.
                case '+' or '-' or '*' or '&' or '^':
                    if (_operand)
                    {
                        Binary(1);
                    }
                    else
                    {
                        Nest(1);
                    }

                    return;

                case '|' or '/' or '%':
                    Binary(1);
                    return;

                // A generic's type arguments nest as its angle brackets do; a shift's and a comparison's are counted alike,
                // and a scan of a type ends where the next statement or block begins.
                case '<':
                {
                    var run = Run('<');
                    _at += run;
                    _angles += run;
                    Note();
                    Shifted(run);
                    return;
                }

                case '>':
                {
                    var run = Run('>');
                    _at += run;
                    _angles = Math.Max(0, _angles - run);
                    Shifted(run);
                    return;
                }

                case '.' when next == '.':
                    Nest(2);
                    return;

                case '.':
                    _at++;
                    (_operand, _expressionBrace) = (false, false);
                    return;

                default:
                    _at++;
                    return;
            }
        }

        /// <summary>An operator that holds what is after it, <paramref name="width"/> characters wide: a level more.</summary>
        private void Nest(int width)
        {
            _at += width;
            _expression++;
            (_operand, _expressionBrace) = (false, true);
            Note();
        }

        /// <summary>
        /// What a run of <paramref name="run"/> angle brackets read is with an <c>=</c> after it: a shift's assignment, which
        /// holds what is after it, or a comparison, read on a loop.
        /// </summary>
        private void Shifted(long run)
        {
            if (Peek(0) == '=')
            {
                if (run > 1)
                {
                    Nest(1);
                }
                else
                {
                    Binary(1);
                }

                return;
            }

            (_operand, _expressionBrace) = (false, true);
        }

        /// <summary>A binary operator <paramref name="width"/> characters wide, read on a loop: no level.</summary>
        private void Binary(int width)
        {
            _at += width;
            (_operand, _expressionBrace) = (false, true);
        }

        /// <summary>A bracket, a brace or a hole opened: a level, what nested with no bracket before it held below it.</summary>
        private void Open(char kind, bool expression, int levels = 1)
        {
            _at++;
            Push(new Frame(kind, _expression, _statement, _initializes, expression) { Levels = levels });

            if (kind == Frame.Brace)
            {
                _angles = 0;
            }

            (_operand, _expressionBrace, _statementStart) = (false, kind != Frame.Brace, kind == Frame.Brace && !expression);
        }

        private void Push(Frame frame)
        {
            _frames.Push(frame);
            _levels += frame.Levels;
            _held += frame.Expression + frame.Statement;
            (_expression, _statement, _initializes) = (0, 0, false);
            Note();
        }

        /// <summary>
        /// The frame on top closed: what nested with no bracket where it opened goes on - but past a statement's or a
        /// declaration's block, whose heads it ends.
        /// </summary>
        private void Pop(Frame frame)
        {
            _frames.Pop();
            _levels -= frame.Levels;
            _held -= frame.Expression + frame.Statement;

            (_expression, _statement, _initializes) = frame.Kind != Frame.Brace || frame.ExpressionBrace
                ? (frame.Expression, frame.Statement, frame.Kind != Frame.Brace && frame.Initializes)
                : (0, 0, false);
        }

        /// <summary>A <c>)</c> or a <c>]</c>: it closes the frame on top where that is its own, and nothing else.</summary>
        private void Close(char kind)
        {
            _at++;

            if (_frames.TryPeek(out var top) && top.Kind == kind)
            {
                Pop(top);
            }

            (_operand, _expressionBrace) = (true, false);
        }

        /// <summary>A <c>}</c>: it closes a hole, as many as the string's dollar signs, or a brace.</summary>
        private void CloseBrace()
        {
            if (_frames.TryPeek(out var top) && top.Kind == Frame.Hole)
            {
                var run = Math.Min(Run('}'), top.Dollars);

                _at += Math.Max(run, 1);

                if (run >= top.Dollars)
                {
                    Blank(_at - run, '}');
                    Pop(top);
                    _holes--;
                }

                return;
            }

            _at++;

            if (top.Kind == Frame.Brace && _frames.Count > 0)
            {
                Pop(top);
                (_operand, _statementStart) = (top.ExpressionBrace, !top.ExpressionBrace);
            }

            (_angles, _expressionBrace) = (0, false);
        }

        /// <summary>A hole's format, after its colon: no code, to the hole's end - or the string's, where a line ends a regular one.</summary>
        private void Format(Frame hole)
        {
            var from = _at++;

            while (_at < _text.Length)
            {
                var character = _text[_at];

                if (character == '}')
                {
                    var run = Run('}');

                    if (run >= hole.Dollars)
                    {
                        _at += hole.Dollars;
                        Blank(from, '}');
                        Pop(hole);
                        _holes--;
                        return;
                    }

                    _at += run;
                    continue;
                }

                if ((character is '\r' or '\n' || character == '"') && hole.Quotes == 1 && !hole.Verbatim)
                {
                    Blank(from, '}');
                    Pop(hole);
                    _holes--;
                    return;
                }

                _at++;
            }
        }

        /// <summary>
        /// A string opened: <c>$</c>, <c>@</c> and the quotes it begins with read. A plain, a verbatim or a raw one is read
        /// to its end at once; an interpolated one is a frame, read on in <see cref="StringPart"/>, each of its holes a
        /// frame above it.
        /// </summary>
        private void OpenString()
        {
            var from = _at;
            var verbatim = Peek(0) == '@';
            _at += verbatim ? 1 : 0;

            var dollars = Run('$');
            _at += dollars;

            if (!verbatim && Peek(0) == '@')
            {
                verbatim = true;
                _at++;
            }

            if (Peek(0) != '"')
            {
                return;
            }

            var quotes = verbatim ? 1 : Run('"');

            if (quotes == 2)
            {
                _at += 2;
                return;
            }

            quotes = quotes >= 3 ? quotes : 1;
            _at += quotes;

            if (dollars == 0)
            {
                Unholed(quotes, verbatim);
                return;
            }

            Blank(from);
            Push(new Frame(Frame.Interpolated, _expression, _statement, _initializes, false) { Quotes = quotes, Dollars = quotes >= 3 ? dollars : 1, Verbatim = verbatim });
        }

        /// <summary>A string with no holes, to its end: a raw one at as many quotes as it opened with, a regular one at its line's end too.</summary>
        private void Unholed(long quotes, bool verbatim)
        {
            while (_at < _text.Length)
            {
                var character = _text[_at];

                if (quotes >= 3)
                {
                    var run = character == '"' ? Run('"') : 1;
                    _at += run;

                    if (character == '"' && run >= quotes)
                    {
                        return;
                    }

                    continue;
                }

                if (character == '"')
                {
                    if (verbatim && Peek(1) == '"')
                    {
                        _at += 2;
                        continue;
                    }

                    _at++;
                    return;
                }

                if (!verbatim && character is '\r' or '\n')
                {
                    return;
                }

                _at = Math.Min(_at + (!verbatim && character == '\\' ? 2 : 1), _text.Length);
            }
        }

        /// <summary>An interpolated string's text, to its end or its next hole.</summary>
        private void StringPart(Frame text)
        {
            while (_at < _text.Length)
            {
                var character = _text[_at];

                if (text.Quotes >= 3)
                {
                    var run = character is '"' or '{' ? Run(character) : 1;
                    _at += run;

                    if (character == '"' && run >= text.Quotes)
                    {
                        Pop(text);
                        _operand = true;
                        return;
                    }

                    if (character == '{' && run >= text.Dollars)
                    {
                        Hole(text);
                        return;
                    }

                    continue;
                }

                switch (character)
                {
                    case '"' when text.Verbatim && Peek(1) == '"':
                        _at += 2;
                        continue;

                    case '"':
                        _at++;
                        Pop(text);
                        _operand = true;
                        return;

                    case '\\' when !text.Verbatim:
                        _at = Math.Min(_at + 2, _text.Length);
                        continue;

                    // A regular string ends at its line's end.
                    case '\r' or '\n' when !text.Verbatim:
                        Pop(text);
                        return;

                    case '{' when Peek(1) == '{':
                    case '}' when Peek(1) == '}':
                        _at += 2;
                        continue;

                    case '{':
                        _at++;
                        Hole(text);
                        return;

                    default:
                        _at++;
                        continue;
                }
            }
        }

        /// <summary>A hole of <paramref name="text"/> opened: a frame, its code read as code.</summary>
        private void Hole(Frame text)
        {
            Push(new Frame(Frame.Hole, _expression, _statement, _initializes, false) { Quotes = text.Quotes, Dollars = text.Dollars, Verbatim = text.Verbatim });
            _holes++;
            (_operand, _expressionBrace) = (false, true);
        }

        /// <summary>
        /// A line's documentation comment and those on the lines right after it, one comment: its XML read on from line to
        /// line, the <c>///</c> each begins with left out.
        /// </summary>
        private void DocumentationLines()
        {
            (_elements, _xml) = (0, XmlPart.Content);

            while (true)
            {
                var end = LineEnd(_at);
                Xml(_at + 3, end);
                _at = end;

                var next = end + (end < _text.Length && _text[end] == '\r' ? 1 : 0);
                next += next < _text.Length && _text[next] == '\n' ? 1 : 0;

                while (next < _text.Length && _text[next] is ' ' or '\t')
                {
                    next++;
                }

                if (next == end || !_text.At(next, "///") || (next + 3 < _text.Length && _text[next + 3] == '/'))
                {
                    return;
                }

                _at = next;
            }
        }

        /// <summary>A block's documentation comment from <paramref name="from"/> to <paramref name="to"/>: its XML.</summary>
        private void Documentation(long from, long to)
        {
            (_elements, _xml) = (0, XmlPart.Content);
            Xml(from, to);
        }

        /// <summary>The XML of a documentation comment from <paramref name="from"/> to <paramref name="to"/>, read on from where the read of it stands: each element open a level.</summary>
        private void Xml(long from, long to)
        {
            for (var at = from; at < to; at++)
            {
                var character = _text[at];
                var next = at + 1 < _text.Length ? _text[at + 1] : '\0';

                switch (_xml)
                {
                    case XmlPart.Content when character == '<':
                        if (next == '/')
                        {
                            (_elements, _xml) = (Math.Max(0, _elements - 1), XmlPart.EndTag);
                        }
                        else if (_text.At(at, "<!--"))
                        {
                            _xml = XmlPart.Comment;
                        }
                        else if (_text.At(at, "<![CDATA["))
                        {
                            _xml = XmlPart.Data;
                        }
                        else if (next is '?' or '!')
                        {
                            _xml = next == '?' ? XmlPart.Instruction : XmlPart.EndTag;
                        }
                        else if (char.IsLetter(next) || next is '_' or ':')
                        {
                            (_elements, _xml) = (_elements + 1, XmlPart.Tag);
                            Note(_elements, at);
                        }

                        break;

                    case XmlPart.Tag when character is '"' or '\'':
                        (_xmlQuote, _xml) = (character, XmlPart.Quoted);
                        break;

                    case XmlPart.Tag when character == '/' && next == '>':
                        (_elements, _xml) = (Math.Max(0, _elements - 1), XmlPart.Content);
                        at++;
                        break;

                    case XmlPart.Tag or XmlPart.EndTag when character == '>':
                        _xml = XmlPart.Content;
                        break;

                    case XmlPart.Quoted when character == _xmlQuote:
                        _xml = XmlPart.Tag;
                        break;

                    case XmlPart.Comment when _text.At(at, "-->"):
                    case XmlPart.Data when _text.At(at, "]]>"):
                    case XmlPart.Instruction when _text.At(at, "?>"):
                        _xml = XmlPart.Content;
                        break;
                }
            }
        }

        /// <summary>
        /// A directive, to its line's end: its condition's parentheses and negations each a level the directive parser takes;
        /// an <c>#if</c>'s, an <c>#elif</c>'s and an <c>#else</c>'s branch taken or left out as the compiler takes it, with no
        /// symbol defined but those the file defines; a <c>#define</c> and an <c>#undef</c> read where their code is.
        /// </summary>
        private void Directive()
        {
            var end = LineEnd(_at);
            var line = _text.Slice(_at + 1, end).AsSpan().TrimStart();
            var named = 0;

            while (named < line.Length && char.IsLetter(line[named]))
            {
                named++;
            }

            var name = line[..named];
            var rest = line[named..];

            if (rest.IndexOf("//", StringComparison.Ordinal) is var comment and >= 0)
            {
                rest = rest[..comment];
            }

            Note(rest.Count('(') + rest.Count('!'), _at);

            switch (name)
            {
                case "if":
                {
                    var taken = Active && Evaluate(rest);
                    _branches.Push(new Branch(Active, taken, taken));
                    break;
                }

                case "elif" when _branches.TryPop(out var branch):
                {
                    var taken = branch.Outer && !branch.Taken && Evaluate(rest);
                    _branches.Push(new Branch(branch.Outer, branch.Taken || taken, taken));
                    break;
                }

                case "else" when _branches.TryPop(out var branch):
                    _branches.Push(new Branch(branch.Outer, true, branch.Outer && !branch.Taken));
                    break;

                case "endif":
                    _branches.TryPop(out _);
                    break;

                case "define" or "undef" when Active && rest.Trim() is { Length: > 0 } symbol:
                    if (name is "define")
                    {
                        _defined.Add(symbol.ToString());
                    }
                    else
                    {
                        _defined.Remove(symbol.ToString());
                    }

                    break;
            }

            _at = end;
        }

        /// <summary>
        /// What a directive's <paramref name="condition"/> is, as the compiler takes it - a symbol true where the file
        /// defines it, <c>!</c>, <c>==</c>, <c>!=</c>, <c>&amp;&amp;</c> and <c>||</c> by their precedence, parentheses
        /// - on stacks of its own, however deep it nests; what is missing is false.
        /// </summary>
        private bool Evaluate(ReadOnlySpan<char> condition)
        {
            var values = new Stack<bool>();
            var operators = new Stack<char>();

            for (var at = 0; at < condition.Length;)
            {
                var character = condition[at];
                var next = at + 1 < condition.Length ? condition[at + 1] : '\0';

                if (char.IsWhiteSpace(character))
                {
                    at++;
                }
                else if (IsNameStart(character))
                {
                    var start = at;

                    while (at < condition.Length && IsNamePart(condition[at]))
                    {
                        at++;
                    }

                    var symbol = condition[start..at];
                    values.Push(symbol is "true" || (symbol is not "false" && _defined.Contains(symbol.ToString())));
                }
                else if (character == '(' || (character == '!' && next != '='))
                {
                    operators.Push(character);
                    at++;
                }
                else if (character == ')')
                {
                    while (operators.TryPop(out var open) && open != '(')
                    {
                        Apply(open);
                    }

                    at++;
                }
                else if ((character, next) is ('=', '=') or ('!', '=') or ('&', '&') or ('|', '|'))
                {
                    var binary = character == '!' ? 'n' : character;

                    while (operators.TryPeek(out var before) && before != '(' && Precedence(before) >= Precedence(binary))
                    {
                        Apply(operators.Pop());
                    }

                    operators.Push(binary);
                    at += 2;
                }
                else
                {
                    break;
                }
            }

            while (operators.TryPop(out var pending))
            {
                if (pending != '(')
                {
                    Apply(pending);
                }
            }

            return values.TryPeek(out var value) && value;

            void Apply(char operation)
            {
                if (operation == '!')
                {
                    values.Push(!(values.TryPop(out var operand) && operand));
                    return;
                }

                var right = values.TryPop(out var second) && second;
                var left = values.TryPop(out var first) && first;

                values.Push(operation switch
                {
                    '=' => left == right,
                    'n' => left != right,
                    '&' => left && right,
                    _ => left || right,
                });
            }

            static int Precedence(char operation) => operation switch
            {
                '!' => 4,
                '=' or 'n' => 3,
                '&' => 2,
                _ => 1,
            };
        }

        private static bool IsNameStart(char character) => char.IsLetter(character) || character == '_';

        private static bool IsNamePart(char character) => char.IsLetterOrDigit(character) || character == '_';

        /// <summary>
        /// A bracket, a brace, an interpolated string or one of its holes open, and what nested with no bracket where it
        /// opened, which it holds below it.
        /// </summary>
        /// <param name="Kind">What opened it.</param>
        /// <param name="Expression">The levels an expression nested to with no bracket where it opened.</param>
        /// <param name="Statement">The levels statements that hold the next nested to where it opened.</param>
        /// <param name="Initializes">Whether an initializer could follow where it opened.</param>
        /// <param name="ExpressionBrace">Whether it is a brace an expression opened, after which the expression goes on.</param>
        private readonly record struct Frame(char Kind, long Expression, long Statement, bool Initializes, bool ExpressionBrace)
        {
            public const char Paren = '(';
            public const char Bracket = '[';
            public const char Brace = '{';
            public const char Interpolated = '"';
            public const char Hole = 'h';

            /// <summary>A string's: how many quotes it opened with, one for a regular or a verbatim one.</summary>
            public long Quotes { get; init; }

            /// <summary>A string's: how many braces open and close a hole - its dollar signs for a raw one, else one.</summary>
            public long Dollars { get; init; }

            /// <summary>A string's: whether it is a verbatim one, which a line's end does not end.</summary>
            public bool Verbatim { get; init; }

            /// <summary>How many levels it is: two for a call's argument list, else one.</summary>
            public int Levels { get; init; } = 1;
        }

        /// <summary>A directive's branch: whether what holds it is code, whether a branch of it was taken, and whether this one is.</summary>
        private readonly record struct Branch(bool Outer, bool Taken, bool Active);
    }
}
