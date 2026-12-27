using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One compiler a bind's projects may be compiled by, as the run loads it (<see cref="ICompilerLoader"/>): what it binds
/// with, and what opens its share of a bind - or why it compiles nothing.
/// </summary>
/// <remarks>Made of a compiler that compiles (<see cref="Fit"/>) or of why it does not (<see cref="Unfit"/>) alone: what opens a share and why none is opened exclude each other.</remarks>
internal sealed record CompilerPart
{
    private CompilerPart(string? sdk, string? compiler, string? why, Func<IReadOnlyList<string>, string, string?>? unread, Func<IFileSystem, CompilerBind, ICompilerBinds, ICompilerShare>? open)
        => (Sdk, Compiler, Why, Unread, Open) = (sdk, compiler, why, unread, open);

    /// <summary>The version of the SDK it is of; null where it compiles nothing.</summary>
    public string? Sdk { get; }

    /// <summary>Its own version; null where it compiles nothing.</summary>
    public string? Compiler { get; }

    /// <summary>Why it compiles nothing; null where it compiles.</summary>
    public string? Why { get; }

    /// <summary>Why it does not read a build's command line, given its arguments and the folder of its project, or null where it does; none where it compiles nothing.</summary>
    public Func<IReadOnlyList<string>, string, string?>? Unread { get; }

    /// <summary>Opens its share of a bind, given the file system, what the bind is and the other compilers' shares; null where it compiles nothing.</summary>
    public Func<IFileSystem, CompilerBind, ICompilerBinds, ICompilerShare>? Open { get; }

    /// <summary>The compiler <paramref name="compiler"/> of SDK <paramref name="sdk"/>, which says why it does not read a command line by <paramref name="unread"/> and opens its share of a bind by <paramref name="open"/>.</summary>
    /// <param name="sdk">The SDK's version.</param>
    /// <param name="compiler">The compiler's own version.</param>
    /// <param name="unread">Why it does not read a build's command line (<see cref="Unread"/>).</param>
    /// <param name="open">Opens its share of a bind (<see cref="Open"/>).</param>
    public static CompilerPart Fit(string sdk, string compiler, Func<IReadOnlyList<string>, string, string?> unread, Func<IFileSystem, CompilerBind, ICompilerBinds, ICompilerShare> open)
        => new(sdk ?? throw new ArgumentNullException(nameof(sdk)), compiler ?? throw new ArgumentNullException(nameof(compiler)), null, unread ?? throw new ArgumentNullException(nameof(unread)), open ?? throw new ArgumentNullException(nameof(open)));

    /// <summary>A compiler that compiles nothing for <paramref name="why"/>.</summary>
    /// <param name="why">Why it compiles nothing.</param>
    public static CompilerPart Unfit(string why) => new(null, null, why ?? throw new ArgumentNullException(nameof(why)), null, null);
}

/// <summary>
/// Loads the compiler at a folder, once a run while the assemblies a load reads stand: what a resolver bound to one SDK's compiler asks for a project whose build
/// runs another's. Its answers are of the core's types and plain text alone, which every load context shares.
/// </summary>
internal interface ICompilerLoader
{
    /// <summary>The compiler at <paramref name="folder"/>, or why it compiles nothing.</summary>
    /// <param name="folder">The folder a project's build names its compiler in, by its full path.</param>
    CompilerPart At(string folder);

    /// <summary>The folder of the SDK a build run in <paramref name="folder"/> runs; or why nothing there is bound: it cannot be told, is older than C# is bound with, or its compiler binds nothing.</summary>
    /// <param name="folder">Where the build is run.</param>
    /// <param name="cancellationToken">Stops what is asked for it.</param>
    Task<(string? Folder, string? Why)> SdkFolderAsync(string folder, CancellationToken cancellationToken);
}

/// <summary>
/// A bind as each compiler's share of it is opened with: how the tree's file system compares paths, where the tree and what the
/// resolver keeps of it stand, and which of the tree's projects writes each file. Nothing of any one project: a share is told
/// its own as they are planned (<see cref="ICompilerShare.Add"/>), and asks the bind of any other (<see cref="ICompilerBinds"/>).
/// </summary>
/// <param name="Paths">How the tree's file system compares paths.</param>
/// <param name="Root">The tree's root, from which a share says each reason a reference is left out with, as the tree's own compiler does.</param>
/// <param name="Place">Where the resolver keeps what it made of the tree.</param>
/// <param name="Writers">Which of the tree's projects writes each file, the tree's own table, read where it stands.</param>
/// <param name="Version">The version of some of the tree's sources the bind is of; null where it is of the tree's.</param>
/// <param name="Reads">The sources of the tree every share reads, held to what the tree lists.</param>
internal sealed record CompilerBind(StringComparer Paths, string Root, string Place, CompilerWriters Writers, SourceReads Reads, CompilerVersion? Version = null);

/// <summary>A version of some of a tree's sources, which every share of a bind compiles in place of the tree's.</summary>
/// <param name="Texts">Each source the version is of, by its full path, with its text; null of one the version holds none of.</param>
/// <param name="Added">The sources the version holds that no command line of a project names, each of which its builds compile, by the project's full path.</param>
internal sealed record CompilerVersion(IReadOnlyDictionary<string, string?> Texts, IReadOnlyDictionary<string, List<string>> Added);

/// <summary>A file a project's build writes, which a file of the table of them is or copies (<see cref="CompilerWriters"/>).</summary>
/// <param name="Project">The project's full path.</param>
/// <param name="File">The file its build writes, by its full path.</param>
internal readonly record struct CompilerWritten(string Project, string File);

/// <summary>
/// What the C# part's table of which project writes or copies each file holds (<c>CSharpWriters</c>), of the core's types and
/// text alone: made once of the tree's projects, never changed after, and read by each compiler's code where it stands, so no
/// compiler more reads every project again.
/// </summary>
/// <param name="paths">How the tree's file system compares paths.</param>
internal sealed class CompilerWriters(StringComparer paths)
{
    /// <summary>How the tree's file system compares paths, which the table keys by.</summary>
    public StringComparer Paths { get; } = paths;

    /// <summary>Each file by its full path, with each project whose build writes it - or writes what it copies, at any remove - and the file of that project's it is or copies.</summary>
    public Dictionary<string, List<CompilerWritten>> At { get; } = new(paths);

    /// <summary>The projects that tell nothing a build of theirs writes, each once, in the order given.</summary>
    public List<string> Unwritten { get; } = [];

    /// <summary>Why each project of <see cref="Unwritten"/> tells nothing it writes, by its full path.</summary>
    public Dictionary<string, string> UnwrittenWhy { get; } = new(paths);
}

/// <summary>
/// What the C# part's table of the repository's assemblies holds (<c>CSharpAssemblies</c>), of the core's types and text
/// alone: made once of the tree's projects, never changed after, and read by each compiler's code where it stands.
/// </summary>
/// <param name="paths">How the tree's file system compares paths.</param>
internal sealed class CompilerAssemblies(StringComparer paths)
{
    /// <summary>The unit each build names its declarations under.</summary>
    public CompilerUnits Units { get; } = new(paths);
}

/// <summary>What the C# part's units are told of (<c>CSharpUnits</c>), of the core's types and text alone.</summary>
/// <param name="paths">How the tree's file system compares paths.</param>
internal sealed class CompilerUnits(StringComparer paths)
{
    /// <summary>The projects that build each assembly, by its name: each project's file by its path from the root.</summary>
    public Dictionary<string, SortedSet<string>> Projects { get; } = new(StringComparer.Ordinal);

    /// <summary>Each project's file's path from the root, by its full path.</summary>
    public Dictionary<string, string> FromRoot { get; } = new(paths);
}

/// <summary>The build of a project whose output a file is, as the bind's one plan says it; or why there is none that compiles: the one or the other, never both.</summary>
internal sealed record CompilerWriting
{
    private CompilerWriting(string? folder, string framework, int build, string? why) => (Folder, TargetFramework, Build, Why) = (folder, framework, build, why);

    /// <summary>The folder of the compiler that compiles the build; null where there is none.</summary>
    public string? Folder { get; }

    /// <summary>The framework it is for; empty where there is none.</summary>
    public string TargetFramework { get; }

    /// <summary>The build's place among its project's.</summary>
    public int Build { get; }

    /// <summary>Why there is none; null where there is one.</summary>
    public string? Why { get; }

    /// <summary>The build at <paramref name="build"/> of its project's, for <paramref name="framework"/>, which the compiler at <paramref name="folder"/> compiles.</summary>
    public static CompilerWriting Of(string folder, string framework, int build) => new(folder, framework, build, null);

    /// <summary>None, for <paramref name="why"/>.</summary>
    public static CompilerWriting None(string why) => new(null, string.Empty, 0, why);
}

/// <summary>
/// The shares of one bind, by the folder of the compiler of each: what each share asks of a project another compiler
/// compiles. A project is asked of only after every project it references is added, in the one order every share compiles
/// the bind's projects in, so no two shares ask each other in turn.
/// </summary>
internal interface ICompilerBinds
{
    /// <summary>The place of a project in the one order the bind's projects are compiled in; null where it is none of them.</summary>
    /// <param name="project">The project's file, by its full path.</param>
    int? PlaceOf(string project);

    /// <summary>The build of a planned project whose output the file at <paramref name="path"/> is or copies, as the bind's one plan says it, or why none stands for it.</summary>
    /// <param name="project">The project's file, by its full path: one planned already.</param>
    /// <param name="path">The file's full path.</param>
    /// <param name="marked">Whether the build tool marked the reference with the project, built as it is by itself.</param>
    /// <param name="framework">The framework it says the reference is to; null where it says none.</param>
    CompilerWriting WritingOf(string project, string path, bool marked, string? framework);

    /// <summary>Why the compiler at <paramref name="folder"/> compiles nothing; null where it compiles.</summary>
    /// <param name="folder">The folder a project's build names its compiler in.</param>
    string? Unfit(string folder);

    /// <summary>
    /// Why the compiler at <paramref name="folder"/>, one that compiles, does not read a build's command line, in its own words;
    /// null where it does: asked of it as the tree's own compiler plans the bind, so one plan says which builds compile.
    /// </summary>
    /// <param name="folder">The folder the project's build names its compiler in.</param>
    /// <param name="arguments">The build's command line.</param>
    /// <param name="directory">The folder of its project, which its paths are read from.</param>
    string? Unread(string folder, IReadOnlyList<string> arguments, string directory);

    /// <summary>The metadata of a build of a project the compiler at <paramref name="folder"/> compiles (<see cref="ICompilerShare.Image"/>).</summary>
    /// <param name="folder">The folder of the project's compiler.</param>
    /// <param name="project">The project's file, by its full path.</param>
    /// <param name="build">The build's place among the project's.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    CompilerImage Image(string folder, string project, int build, CancellationToken cancellationToken);

    /// <summary>Where a build of a project the compiler at <paramref name="folder"/> compiles declares a symbol (<see cref="ICompilerShare.DeclaredAt"/>).</summary>
    /// <param name="folder">The folder of the project's compiler.</param>
    /// <param name="project">The project's file, by its full path.</param>
    /// <param name="build">The build's place among the project's.</param>
    /// <param name="documented">The symbol's documentation id.</param>
    CompilerDeclared DeclaredAt(string folder, string project, int build, string documented);
}

/// <summary>
/// One compiler's share of a bind: the projects whose builds run it, compiled by it - each reference to a project of
/// another share's to the metadata that share emits of it - and their files bound by it.
/// </summary>
internal interface ICompilerShare
{
    /// <summary>Adds a project of its own - one whose build runs its compiler - once what it compiles is known, after each of its own that one references.</summary>
    /// <param name="read">What the build tool said of the project, as text its own code reads.</param>
    /// <param name="generated">What the generators of each of its builds wrote, as text.</param>
    void Add(string read, string generated);

    /// <summary>The metadata of a build of one of its projects, emitted once, or why there is none.</summary>
    /// <param name="project">The project's file, by its full path.</param>
    /// <param name="build">The build's place among the project's.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    CompilerImage Image(string project, int build, CancellationToken cancellationToken);

    /// <summary>
    /// Where the sources of a build of one of its projects declare the symbol of the documentation id
    /// <paramref name="documented"/>, and whether it is a member its compiler makes that is its type's - which its metadata,
    /// all another share holds of it, does not say.
    /// </summary>
    /// <param name="project">The project's file, by its full path.</param>
    /// <param name="build">The build's place among the project's.</param>
    /// <param name="documented">The symbol's documentation id.</param>
    CompilerDeclared DeclaredAt(string project, int build, string documented);

    /// <summary>The bound extract of each file of the repository the projects <paramref name="bind"/> names compile, and what each one's own code reaches.</summary>
    /// <param name="bind">What is bound, and what of it every share reads.</param>
    CompilerBound Bind(CompilerBinding bind);
}

/// <summary>What one compiler binds of the projects it is given.</summary>
/// <param name="Files">The bound extract of each file of the repository they compile, by its path from the root.</param>
/// <param name="Projects">What each one's own code reaches (<see cref="ExtractBuilt"/>), by its full path, the files it is read of not said; none of one no build of which is compiled.</param>
/// <param name="Builds">
/// Each build of each of them, by the project's full path, as that compiler compiled it: so whether a project is read of any
/// file, and why a file no build read is not, is said by the compiler that compiled it - never guessed by another from its plan.
/// </param>
internal sealed record CompilerBound(IReadOnlyDictionary<string, FileExtract> Files, IReadOnlyDictionary<string, ExtractBuilt> Projects, IReadOnlyDictionary<string, IReadOnlyList<CompilerBuild>> Builds);

/// <summary>A build of a project as the compiler that compiles it compiled it, or as it was planned where none did.</summary>
/// <param name="TargetFramework">The framework; empty where the project said none or was not read.</param>
/// <param name="Why">Why it is not compiled, or what it is compiled without; null where neither.</param>
/// <param name="Compiles">Whether it was compiled.</param>
internal sealed record CompilerBuild(string TargetFramework, string? Why, bool Compiles);

/// <summary>The metadata of a build's compilation, as a reference assembly holds it; or why there is none: the one or the other, never both.</summary>
internal sealed record CompilerImage
{
    private CompilerImage(byte[]? bytes, string? name, string? why) => (Bytes, Name, Why) = (bytes, name, why);

    /// <summary>The metadata; null where there is none.</summary>
    public byte[]? Bytes { get; }

    /// <summary>The name of its assembly; null where there is none.</summary>
    public string? Name { get; }

    /// <summary>Why there is none; null where there is one.</summary>
    public string? Why { get; }

    /// <summary>The metadata <paramref name="bytes"/> of the assembly <paramref name="name"/>.</summary>
    public static CompilerImage Of(byte[] bytes, string? name) => new(bytes, name, null);

    /// <summary>None, for <paramref name="why"/>.</summary>
    public static CompilerImage None(string why) => new(null, null, why);
}

/// <summary>Where the sources of a build declare a symbol, as the share of its compiler says it.</summary>
/// <param name="Spots">Each place, by its file's full path and where it begins; of a member the compiler makes, where what makes it is declared; none where no source declares it.</param>
/// <param name="ItsTypes">Whether it is a member its compiler makes that is its type's, no declaration of its own: a record's Equals, a delegate's Invoke; not a constructor.</param>
internal sealed record CompilerDeclared(IReadOnlyList<(string File, int At)> Spots, bool ItsTypes)
{
    /// <summary>No source declares it.</summary>
    public static CompilerDeclared Nowhere { get; } = new([], false);
}

/// <summary>What the shares of one bind bind together.</summary>
/// <param name="Root">The tree's root.</param>
/// <param name="Repository">The files of the repository whose declarations the graph links, by their paths from the root.</param>
/// <param name="Assemblies">The repository's assemblies, the tree's own table, read where it stands.</param>
/// <param name="Only">The projects of the share's own whose files are bound, by their full paths, in the order the tree lists them.</param>
/// <param name="Declared">The id of each declaration by its unit, its file and where it begins: what the files not bound again declare in it already, each share adding what it reads before any binds a reference.</param>
/// <param name="Read">Called once the share has added what it reads, before it binds a reference: what has every other share add its own.</param>
internal sealed record CompilerBinding(
    string Root,
    HashSet<string> Repository,
    CompilerAssemblies Assemblies,
    IReadOnlyList<string> Only,
    CompilerIds Declared,
    Action Read)
{
    /// <summary>Stops the bind before its next file.</summary>
    public CancellationToken Stop { get; init; }
}

/// <summary>
/// The id of each declaration of one bind, by its unit, its file and where it begins. What a file not bound again declares is
/// read of the extract the graph holds of it, once, the first time a declaration of that file is asked of: a bind reads the
/// extracts of the files its code names something of, never of each file its projects compile.
/// </summary>
/// <param name="unitOf">The unit an id is of.</param>
internal sealed class CompilerIds(Func<string, string?> unitOf)
{
    /// <summary>Held while the ids are read or added to: a bind's files are bound side by side.</summary>
    private readonly Lock _holding = new();

    private readonly Dictionary<(string? Unit, string Path, int At), string> _ids = [];
    private readonly Dictionary<string, Func<string, FileExtract?>> _unread = new(StringComparer.Ordinal);

    /// <summary>Holds <paramref name="id"/> as that of the declaration of <paramref name="path"/> that begins at <paramref name="at"/>, where none is held.</summary>
    /// <param name="unit">The unit the id is of.</param>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="at">Where the declaration begins.</param>
    /// <param name="id">The id.</param>
    public void Add(string? unit, string path, int at, string id)
    {
        lock (_holding)
        {
            _ids.TryAdd((unit, path, at), id);
        }
    }

    /// <summary>Holds what the file at <paramref name="path"/> declares as the extract <paramref name="extract"/> gives of it says, read once one is asked of.</summary>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="extract">Gives the bound extract of a file.</param>
    public void Hold(string path, Func<string, FileExtract?> extract)
    {
        lock (_holding)
        {
            _unread[path] = extract;
        }
    }

    /// <summary>The id of the declaration of <paramref name="path"/>, of <paramref name="unit"/>, that begins at <paramref name="at"/>; null where none is held.</summary>
    /// <param name="unit">The unit the id is of.</param>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="at">Where the declaration begins.</param>
    public string? Of(string? unit, string path, int at)
    {
        lock (_holding)
        {
            return Held(unit, path, at);
        }
    }

    private string? Held(string? unit, string path, int at)
    {
        if (_unread.Remove(path, out var held) && held(path) is { } extract)
        {
            foreach (var node in extract.Nodes)
            {
                Work.Step();

                if (node.At is { } start)
                {
                    var id = node.Id.Whole();
                    Add(unitOf(id), path, start, id);
                }
            }

            foreach (var (id, start) in extract.Surface?.Also ?? [])
            {
                Work.Step();
                Add(unitOf(id), path, start, id);
            }
        }

        return _ids.GetValueOrDefault((unit, path, at));
    }
}

/// <summary>The files of the repository a bind does not bind again, each known by the bound extract the graph holds of it, read only where the bind asks of it.</summary>
/// <param name="Paths">Their paths from the root.</param>
/// <param name="Extract">Gives the bound extract of one of them.</param>
internal sealed record CompilerKnown(IReadOnlySet<string> Paths, Func<string, FileExtract?> Extract)
{
    /// <summary>None.</summary>
    public static CompilerKnown None { get; } = new(new HashSet<string>(StringComparer.Ordinal), _ => null);

    /// <summary>The files <paramref name="extracts"/> holds, by their paths.</summary>
    public static CompilerKnown Of(IReadOnlyDictionary<string, FileExtract> extracts) => new(extracts.Keys.ToHashSet(StringComparer.Ordinal), extracts.GetValueOrDefault);
}
