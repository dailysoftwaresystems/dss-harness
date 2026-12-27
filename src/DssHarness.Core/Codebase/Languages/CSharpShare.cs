using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One SDK's compiler's share of a bind of a tree another SDK's compiler binds (<see cref="ICompilerShare"/>): the projects
/// whose builds run that compiler, each compiled and bound by it as a tree of its own SDK's is
/// (<see cref="CSharpCompilations"/>, <see cref="CSharpBinder"/>), in that SDK's load context. It is handed its own projects
/// alone, each as the text of what its record holds: no type of one compiler's reaches another's. Of any other project it asks
/// the bind (<see cref="ICompilerBinds"/>), and the two tables of every project of the tree - which writes each file, what each
/// gives the repository's assemblies - it reads where they stand, of the core's types alone (<see cref="CSharpWriters.Table"/>,
/// <see cref="CSharpAssemblies.Table"/>): so the work of the shares is linear in the projects they bind, however many
/// compilers there are.
/// </summary>
internal sealed class CSharpShare : ICompilerShare
{
    private readonly StringComparer _paths;
    private readonly CSharpWriters _writers;
    private readonly CSharpCompiling _compiling;

    private CSharpShare(IFileSystem fileSystem, CSharpBinding binding, CompilerBind bind, ICompilerBinds others)
    {
        _paths = bind.Paths;
        _writers = new CSharpWriters(bind.Writers);
        _compiling = new CSharpCompiling(new CSharpCompilations(fileSystem, bind.Paths, bind.Root, bind.Place, binding) { Others = others, Version = bind.Version, Reads = bind.Reads }, _writers, others);
    }

    /// <summary>The share of <paramref name="bind"/> of the compiler loaded beside this code, SDK <paramref name="sdk"/>'s at <paramref name="compiler"/>: what a load of that compiler hands the run (<see cref="CSharpCompilers"/>).</summary>
    /// <param name="fileSystem">Reads the sources and the referenced assemblies.</param>
    /// <param name="sdk">The SDK's version.</param>
    /// <param name="compiler">The folder of the SDK's compiler.</param>
    /// <param name="bind">The bind.</param>
    /// <param name="others">The other compilers' shares.</param>
    internal static ICompilerShare Open(IFileSystem fileSystem, string sdk, string compiler, CompilerBind bind, ICompilerBinds others)
        => new CSharpShare(fileSystem, CSharpBinding.Of(sdk, compiler), bind, others);

    /// <summary>Why the compiler loaded beside this code does not read a build's command line (<see cref="CSharpCompilations.Refusal"/>); null where it does: what a load of that compiler hands the run (<see cref="CompilerPart.Unread"/>).</summary>
    /// <param name="arguments">The build's command line.</param>
    /// <param name="directory">The folder of its project.</param>
    internal static string? Unread(IReadOnlyList<string> arguments, string directory) => CSharpCompilations.Refusal(CSharpCompilations.Parse(arguments, directory));

    /// <inheritdoc/>
    public void Add(string read, string generated)
        => _compiling.Take(new CSharpProjectSources(CSharpShares.Read<CSharpProjectRead>(read), CSharpShares.Read<List<CSharpGenerated>>(generated)));

    /// <inheritdoc/>
    public CompilerImage Image(string project, int build, CancellationToken cancellationToken) => _compiling.Image(project, build, cancellationToken);

    /// <inheritdoc/>
    public CompilerDeclared DeclaredAt(string project, int build, string documented) => _compiling.DeclaredAt(project, build, documented);

    /// <inheritdoc/>
    public CompilerBound Bind(CompilerBinding bind)
    {
        ArgumentNullException.ThrowIfNull(bind);
        return CSharpBinder.Bind(_compiling.CompileThese(bind.Only), bind.Root, bind.Repository, new CSharpAssemblies(bind.Assemblies, _writers), bind.Only.ToHashSet(_paths), null, bind.Declared, bind.Read, cancellationToken: bind.Stop);
    }
}

/// <summary>
/// The shares of one resolver's binds (<see cref="ICompilerBinds"/>): the tree's own compiler's, which runs the bind, and
/// one of each other compiler a project's build runs, opened the first time a project of it is asked of - so a tree every
/// project of which runs the tree's own opens none. Held by the resolver of the tree's own compiler, in its load context;
/// each share is in its own, and what they hand one another is the core's types and plain text alone.
/// </summary>
/// <param name="loader">Loads a compiler by its folder, once a run while the assemblies a load reads stand.</param>
/// <param name="fileSystem">Reads the sources and the referenced assemblies.</param>
/// <param name="paths">How the tree's file system compares paths.</param>
internal sealed class CSharpShares(ICompilerLoader loader, IFileSystem fileSystem, StringComparer paths) : ICompilerBinds
{
    /// <summary>Held while a file of a bind asks where another compiler's project declares what it names (<see cref="DeclaredAt"/>).</summary>
    private readonly Lock _asking = new();

    private readonly Dictionary<string, CompilerPart> _parts = new(paths);
    private readonly Dictionary<string, (ICompilerShare Share, int Taken)> _open = new(paths);

    /// <summary>The projects of the bind each other compiler compiles, by its folder, in the order they were planned.</summary>
    private readonly Dictionary<string, List<CSharpProjectSources>> _added = new(paths);
    private (CSharpCompiling Compiling, CSharpWriters Writers)? _bind;

    /// <summary>The version of some of the tree's sources each share compiles in place of the tree's; null where they are the tree's.</summary>
    internal CompilerVersion? Version { get; init; }

    /// <summary>What the compiler at <paramref name="folder"/> is, or why it compiles nothing: asked once a sync, of what loads it once a run while the assemblies a load reads stand.</summary>
    /// <param name="folder">The folder a project's build names its compiler in.</param>
    public CompilerPart At(string folder) => _parts.TryGetValue(folder, out var part) ? part : _parts[folder] = loader.At(folder);

    /// <summary>Begins a bind: no share of the one before answers of it.</summary>
    /// <param name="compiling">The tree's own compiler's compiling of it: its order, and the one plan of its projects.</param>
    /// <param name="writers">Which of the tree's projects writes each file.</param>
    public void Begin(CSharpCompiling compiling, CSharpWriters writers)
    {
        _open.Clear();
        _added.Clear();
        _bind = (compiling, writers);
    }

    /// <summary>Adds a project of the bind the compiler at <paramref name="folder"/> compiles, which that one's share alone is told of as it is next asked.</summary>
    /// <param name="folder">The folder the project's build names its compiler in.</param>
    /// <param name="project">The project, with what its generators wrote.</param>
    public void Add(string folder, CSharpProjectSources project) => (_added.TryGetValue(folder, out var those) ? those : _added[folder] = []).Add(project);

    /// <summary>The share of the compiler at <paramref name="folder"/>, opened the first time it is asked, told of every project of its own added.</summary>
    /// <param name="folder">The folder a project's build names its compiler in.</param>
    public ICompilerShare ShareOf(string folder)
    {
        var (compiling, writers) = _bind ?? throw new InvalidOperationException("no bind is begun");

        if (!_open.TryGetValue(folder, out var held))
        {
            var open = At(folder).Open ?? throw new InvalidOperationException($"the compiler at '{folder}' compiles nothing");
            _open[folder] = held = (open(fileSystem, new CompilerBind(paths, compiling.Compilations.Root, compiling.Compilations.Place, writers.Table, compiling.Compilations.Reads, Version), this), 0);
        }

        var told = held.Taken;

        for (var own = _added.GetValueOrDefault(folder) ?? []; held.Taken < own.Count; held.Taken++)
        {
            Work.Step();
            var project = own[held.Taken];
            held.Share.Add(Text(project.Read), Text(project.Generated));
        }

        if (held.Taken != told)
        {
            _open[folder] = held;
        }

        return held.Share;
    }

    /// <inheritdoc/>
    public int? PlaceOf(string project) => _bind!.Value.Compiling.PlaceOf(project);

    /// <inheritdoc/>
    public CompilerWriting WritingOf(string project, string path, bool marked, string? framework) => _bind!.Value.Compiling.WritingOf(project, path, marked, framework);

    /// <inheritdoc/>
    public string? Unfit(string folder) => At(folder).Why;

    /// <inheritdoc/>
    public string? Unread(string folder, IReadOnlyList<string> arguments, string directory)
        => (At(folder).Unread ?? throw new InvalidOperationException($"the compiler at '{folder}' compiles nothing"))(arguments, directory);

    /// <inheritdoc/>
    public CompilerImage Image(string folder, string project, int build, CancellationToken cancellationToken)
        => _bind!.Value.Compiling.Compiles(folder) ? _bind.Value.Compiling.Image(project, build, cancellationToken) : ShareOf(folder).Image(project, build, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>Asked by the files of a bind, which are bound side by side: one at a time, for a share is opened and a project compiled the first time one of it is asked.</remarks>
    public CompilerDeclared DeclaredAt(string folder, string project, int build, string documented)
    {
        lock (_asking)
        {
            return _bind!.Value.Compiling.Compiles(folder) ? _bind.Value.Compiling.DeclaredAt(project, build, documented) : ShareOf(folder).DeclaredAt(project, build, documented);
        }
    }

    /// <summary>What <paramref name="value"/> holds, as the text another compiler's share reads (<see cref="Read"/>).</summary>
    internal static string Text<T>(T value) => JsonSerializer.Serialize(value, JsonStateFile.LineOptions);

    /// <summary>What <see cref="Text"/> wrote.</summary>
    internal static T Read<T>(string text) => JsonSerializer.Deserialize<T>(text, JsonStateFile.LineOptions) ?? throw new InvalidOperationException($"a compiler's share was handed no {typeof(T).Name}");
}

/// <summary>A project of the tree another compiler compiles, as a compilation of this one's references it: by the metadata that compiler emits of it.</summary>
/// <param name="Reference">The reference to its metadata.</param>
/// <param name="Project">The project's file, by its full path.</param>
/// <param name="DeclaredAt">Where its sources declare the symbol of a documentation id (<see cref="ICompilerShare.DeclaredAt"/>).</param>
internal sealed record CSharpAcross(Microsoft.CodeAnalysis.MetadataReference Reference, string Project, Func<string, CompilerDeclared> DeclaredAt);
