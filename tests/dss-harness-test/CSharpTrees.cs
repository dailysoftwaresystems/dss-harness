using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// Trees of C# files on disk, bound as a sync binds them: C#'s resolver, through the service's rules of binding
/// (<see cref="CodeGraphResolvers"/>), asking the build tool's double (<see cref="MsbuildDouble"/>) of the project files the
/// tree holds - its preparation, its properties, its compiler command lines - so every row reaches the resolver at the
/// process seam alone.
/// </summary>
internal static class CSharpTrees
{
    /// <summary>The file system the resolver reads through.</summary>
    public static IFileSystem Files { get; } = new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <summary>
    /// Where a row's compilations take it the resolver keeps what it made of the tree at <paramref name="root"/>: a folder below
    /// it whose name begins with a dot, as the tool's own does (<see cref="CSharpCompilations.Said"/>).
    /// </summary>
    /// <param name="root">The tree's root.</param>
    public static string PlaceOf(string root) => Path.Combine(root, ".place");

    /// <summary>
    /// Whether <paramref name="argument"/> of a C# compiler's command line is an option, as the compiler itself reads it on every
    /// system: one that begins with a <c>/</c>, but for a path from a root spelled <c>/</c> - one with another <c>/</c> before any
    /// <c>:</c> - which is a source.
    /// </summary>
    public static bool IsOption(string argument)
        => argument.StartsWith('/') && argument.AsSpan(1).IndexOfAny('/', ':') is var next && (next < 0 || argument[next + 1] == ':');

    /// <summary>
    /// Writes each of <paramref name="files"/> under <paramref name="temp"/>, by its path from it, and gives the entries a
    /// tree's listing gives them: each <c>.cs</c> file read as C# and each Razor file as Razor, one a generator wrote (<see cref="CSharpExtractor.Generated"/>)
    /// kept out of the graph as a sync keeps it, every other file listed, each by its text's blob.
    /// </summary>
    public static Dictionary<string, CodeGraphFileEntry> Write(TempDirectory temp, params IReadOnlyList<(string Path, string Text)> files)
    {
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);

        foreach (var (path, text) in files)
        {
            var full = temp.Combine([.. path.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            // One that stands so already keeps its time.
            if (!File.Exists(full) || File.ReadAllText(full) != text)
            {
                File.WriteAllText(full, text);
            }

            var blob = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..40];

            entries[path] = path.EndsWith(".cs", StringComparison.Ordinal)
                ? new CodeGraphFileEntry(blob, CSharpExtractor.Generated(path, CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot()) is null ? CodeFileStates.Parsed : CodeFileStates.Generated, text.Length) { Language = CSharpExtractor.Name, Extract = "x", Lines = CodeText.Of(text).Lines.Count }
                : CSharpRazor.Is(path) ? new CodeGraphFileEntry(blob, CodeFileStates.Parsed, text.Length) { Language = RazorExtractor.Name, Extract = "x", Lines = CodeText.Of(text).Lines.Count }
                : new CodeGraphFileEntry(blob, CodeFileStates.Listed, text.Length);
        }

        return entries;
    }

    /// <summary>
    /// The tree at <paramref name="temp"/> of <paramref name="entries"/> bound as a sync binds it, with nothing held of it:
    /// C#'s resolver on <paramref name="build"/> - the build tool's double, or the machine's build tool where a row compares
    /// the two - its place under a folder whose name starts with a dot, as the harness's is. Its preparation runs as the tool
    /// does in an environment that holds no secret-shaped name (<see cref="RowEnvironment"/>), so what a row reads of a restore
    /// is the row's, whatever names the process that runs the rows holds.
    /// </summary>
    public static Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(IProcessRunner build, TempDirectory temp, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
        => BoundByAsync(new CSharpResolver(build, Files, new HarnessFactory().OrchestrationStore, TestHost.System, []), build, temp, entries);

    /// <summary>
    /// The tree at <paramref name="temp"/> bound as <see cref="BindAsync"/> binds it, by <paramref name="resolver"/>, the graph
    /// holding the extract of each project file of it, as a sync has read them before it binds: so each project is asked what
    /// its own code reaches, one that does not compile among them.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BoundByAsync(ICodeGraphResolver resolver, IProcessRunner build, TempDirectory temp, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
        => (await BindingAsync(resolver, build, temp, entries, path => path.EndsWith(".csproj", StringComparison.Ordinal) ? new FileExtract([]) : null)).Files;

    /// <summary>
    /// The binding itself of the tree at <paramref name="temp"/> by C#'s resolver, as <see cref="BindAsync"/> makes it, over the
    /// extracts <paramref name="held"/> says the graph holds: its files, and its projects with what their own code reaches.
    /// </summary>
    public static Task<CodeGraphBinding> BindingAsync(IProcessRunner build, TempDirectory temp, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, Func<string, FileExtract?> held)
        => BindingAsync(new CSharpResolver(build, Files, new HarnessFactory().OrchestrationStore, TestHost.System, []), build, temp, entries, held);

    private static Task<CodeGraphBinding> BindingAsync(ICodeGraphResolver resolver, IProcessRunner build, TempDirectory temp, IReadOnlyDictionary<string, CodeGraphFileEntry> entries, Func<string, FileExtract?> held)
    {
        var resolvers = new CodeGraphResolvers([resolver], build);
        return resolvers.BindAsync(resolvers.All[0], new CodeGraphTree(temp.Path, temp.Combine(".resolved"), entries), held, new ResolverPreparation(build, RowEnvironment()), TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// What a project that builds for <paramref name="framework"/> and <c>netstandard2.1</c> says of the second, so it is compiled against the assemblies of the first: an SDK carries the pack of
    /// its own release, and not every machine's the older one, which a restore would download.
    /// </summary>
    public static string WithoutItsPack(string framework)
        => "<PropertyGroup Condition=\"'$(TargetFramework)' == 'netstandard2.1'\"><DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences></PropertyGroup>"
            + $"<ItemGroup Condition=\"'$(TargetFramework)' == 'netstandard2.1'\"><Reference Include=\"$(NetCoreTargetingPackRoot)/Microsoft.NETCore.App.Ref/*/ref/{framework}/*.dll\" /></ItemGroup>";

    /// <summary>A strong name's key file as the SDK's <c>sn -k</c> writes one: a new pair of keys, the private one with it.</summary>
    public static byte[] StrongNameKey()
    {
        using var keys = new RSACryptoServiceProvider(2048);
        return keys.ExportCspBlob(includePrivateParameters: true);
    }

    /// <summary>
    /// The names of the tool's environment a row's preparation runs with: this process's, each secret-shaped one left out
    /// (<see cref="DssHarness.Core.Agents.AgentChildEnvironment.SecretShaped"/>) - none a child would be kept from, so a row
    /// that reads a preparation's doubt reads no name the machine that runs it happens to hold. A row of what is kept from a
    /// child names its environment itself.
    /// </summary>
    public static IReadOnlyList<string> RowEnvironment()
        => [.. DssHarness.Core.Agents.AgentChildEnvironment.Own().Keys.Where(name => !DssHarness.Core.Agents.AgentChildEnvironment.SecretShaped(name))];

    /// <summary>
    /// The bound extract of <paramref name="name"/>, holding <paramref name="text"/>, the one file of an SDK project beside it
    /// (<see cref="MsbuildProject"/>): restored, asked and bound through the build tool's double.
    /// </summary>
    public static async Task<FileExtract> BoundAsync(TempDirectory temp, string name, string text)
    {
        using var build = new MsbuildDouble();
        return await BoundAsync(build, temp, new MsbuildProject(), name, text);
    }

    /// <summary>
    /// The bound extract of <paramref name="name"/>, holding <paramref name="text"/>, the one file of <paramref name="project"/>
    /// beside it: restored, asked and bound through <paramref name="build"/>, the build tool's double a row has told of what
    /// it serves.
    /// </summary>
    public static async Task<FileExtract> BoundAsync(MsbuildDouble build, TempDirectory temp, MsbuildProject project, string name, string text)
    {
        var bound = await BindAsync(build, temp, Write(temp, ("P.csproj", project.Text), (name, text)));

        return bound[name].Extract;
    }

    /// <summary>
    /// The binding of <paramref name="files"/>, each a file of the repository written in <paramref name="root"/> by its name, as
    /// C#'s binder alone binds them (<see cref="CSharpBinder.Bind"/>): compiled first, as one library of the framework's
    /// assemblies that C#'s resolver plans and compiles as it does a build, so what a row counts of the binding is the
    /// binder's own work.
    /// </summary>
    public static Func<IReadOnlyDictionary<string, FileExtract>> Binding(string root, params (string Name, string Text)[] files)
        => Binding(root, [], files);

    /// <summary>
    /// The binding of <paramref name="files"/> as the binding of files alone binds them, the library's build compiling
    /// <paramref name="generated"/> too: what a generator wrote, each by its name in a folder beside <paramref name="root"/> -
    /// outside the tree, so none of the repository's.
    /// </summary>
    public static Func<IReadOnlyDictionary<string, FileExtract>> Binding(string root, IReadOnlyList<(string Name, string Text)> generated, params (string Name, string Text)[] files)
    {
        var bind = Bind(root, [Library(root, generated, files)], files.Select(file => file.Name));
        return () => bind.Of(null);
    }

    /// <summary>
    /// What the own code of the library <see cref="Binding(string, IReadOnlyList{ValueTuple{string, string}}, ValueTuple{string, string}[])"/>
    /// binds reaches (<see cref="ExtractBuilt"/>), with the bound extract of each of its written files: <paramref name="generated"/>
    /// is that code.
    /// </summary>
    public static Func<(ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)> Owning(string root, IReadOnlyList<(string Name, string Text)> generated, params (string Name, string Text)[] files)
    {
        var project = Library(root, generated, files);
        var bind = Compiling(root, [project], paths => new HashSet<string>(files.Select(file => file.Name), paths)).Bind;

        return () =>
        {
            var bound = bind(null, null);
            return (bound.Projects[project.Read.Project], bound.Files);
        };
    }

    /// <summary>
    /// What the own code of the library of <paramref name="files"/>, compiled in the order given, reaches, with the bound extract
    /// of each that is the repository's: those named in <paramref name="kept"/> stand in the tree and are none of its files.
    /// </summary>
    public static (ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files) Keeping(string root, IReadOnlyList<string> kept, params (string Name, string Text)[] files)
    {
        var project = Library(root, [], files);
        var bound = Compiling(root, [project], paths => new HashSet<string>(files.Select(file => file.Name).Except(kept, StringComparer.Ordinal), paths)).Bind(null, null);
        return (bound.Projects[project.Read.Project], bound.Files);
    }

    /// <summary>What the own code of each of <paramref name="projects"/> reaches, by its project file's full path, as C#'s binder alone binds those of <paramref name="only"/> - every one where null - with <paramref name="files"/> the repository's.</summary>
    public static IReadOnlyDictionary<string, ExtractBuilt> Owning(string root, IReadOnlyList<CSharpProjectSources> projects, IReadOnlySet<string>? only, params IEnumerable<string> files)
        => Compiling(root, projects, paths => new HashSet<string>(files, paths)).Bind(only, null).Projects;

    /// <summary>
    /// What binds every one of <paramref name="projects"/>, compiled first, as C#'s binder alone binds them, with
    /// <paramref name="files"/> the repository's: what each project's own code reaches, by its project file's full path, and
    /// each file's extract - both of one bind, so what a row counts of it is the binder's own work.
    /// </summary>
    public static Func<(IReadOnlyDictionary<string, ExtractBuilt> Built, IReadOnlyDictionary<string, FileExtract> Files)> OwningEach(string root, IReadOnlyList<CSharpProjectSources> projects, params IEnumerable<string> files)
    {
        var bind = Compiling(root, projects, paths => new HashSet<string>(files, paths)).Bind;

        return () =>
        {
            var bound = bind(null, null);
            return (bound.Projects, bound.Files);
        };
    }

    /// <summary>The library of <paramref name="files"/>, written in <paramref name="root"/>, whose build compiles <paramref name="generated"/> too, written beside it.</summary>
    private static CSharpProjectSources Library(string root, IReadOnlyList<(string Name, string Text)> generated, IReadOnlyList<(string Name, string Text)> files)
    {
        Directory.CreateDirectory(root);

        foreach (var (written, text) in files)
        {
            File.WriteAllText(Path.Combine(root, written), text);
        }

        var beside = root + ".generated";

        foreach (var (written, text) in generated)
        {
            Directory.CreateDirectory(beside);
            File.WriteAllText(Path.Combine(beside, written), text);
        }

        return Project(Path.Combine(root, "Tree.csproj"), [Library("net10.0", files.Select(file => file.Name))], [.. generated.Select(file => Path.Combine(beside, file.Name))]);
    }

    /// <summary>The framework's assemblies a row's C# compiles against: the running runtime's of System, mscorlib's and netstandard's.</summary>
    public static IReadOnlyList<string> Framework { get; } = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "mscorlib.dll" or "netstandard.dll"))];

    /// <summary>A build for <paramref name="target"/> of a library compiled against <see cref="Framework"/>, its compiler given <paramref name="more"/> after them: other references, its sources by name.</summary>
    public static CSharpBuild Library(string target, params IEnumerable<string> more)
        => new(target, ["/target:library", "/nostdlib+", .. Framework.Select(path => $"/reference:\"{path}\""), .. more], []);

    /// <summary>
    /// The project <paramref name="project"/> of <paramref name="builds"/>, what its generators write <paramref name="generated"/>:
    /// each build's compiler writing the project's assembly, named as the project is, below the project's folder, as its build
    /// tool runs it - where its command line names no output of its own.
    /// </summary>
    public static CSharpProjectSources Project(string project, IReadOnlyList<CSharpBuild> builds, params IReadOnlyList<string> generated)
        => new(new CSharpProjectRead(project, [.. builds.Select(build => Written(project, build))], null), [new CSharpGenerated(generated, null)]);

    /// <summary><paramref name="build"/> of <paramref name="project"/>, its command line writing the project's assembly where it names no output.</summary>
    private static CSharpBuild Written(string project, CSharpBuild build)
        => build.Arguments.Any(argument => argument.StartsWith("/out:", StringComparison.Ordinal))
            ? build
            : build with { Arguments = [.. build.Arguments, $"/out:\"{Path.Combine(Path.GetDirectoryName(project)!, "bin", build.TargetFramework, Path.GetFileNameWithoutExtension(project) + ".dll")}\""] };

    /// <summary>
    /// <paramref name="projects"/>, below <paramref name="root"/>, planned and compiled as C#'s resolver plans and compiles a
    /// build, and what binds <paramref name="files"/> - the repository's, by their paths from the root - as C#'s binder alone
    /// binds them (<see cref="CSharpBinder.Bind"/>), of the projects a call names where it names any - and, again, of the
    /// projects a call names, given what an earlier bind made of the files of the others: the one scaffold of the rows that bind
    /// C#, so what a row counts of a binding is the binder's own work.
    /// </summary>
    public static (IReadOnlyList<CSharpCompiled> Compiled, Func<IReadOnlySet<string>?, IReadOnlyDictionary<string, FileExtract>> Of, Func<IReadOnlySet<string>, IReadOnlyDictionary<string, FileExtract>, IReadOnlyDictionary<string, FileExtract>> Again) Bind(string root, IReadOnlyList<CSharpProjectSources> projects, params IEnumerable<string> files)
        => Listed(root, projects, paths => new HashSet<string>(files, paths));

    /// <summary>
    /// <see cref="Bind"/> of a listing <paramref name="listed"/> gives, of the comparer the bind compares the tree's paths by:
    /// the repository's files as that listing spells them, under the comparer it says.
    /// </summary>
    public static (IReadOnlyList<CSharpCompiled> Compiled, Func<IReadOnlySet<string>?, IReadOnlyDictionary<string, FileExtract>> Of, Func<IReadOnlySet<string>, IReadOnlyDictionary<string, FileExtract>, IReadOnlyDictionary<string, FileExtract>> Again) Listed(string root, IReadOnlyList<CSharpProjectSources> projects, Func<StringComparer, HashSet<string>> listed)
    {
        var (compiled, bind) = Compiling(root, projects, listed);
        return (compiled, only => bind(only, null).Files, (only, known) => bind(only, known).Files);
    }

    /// <summary><paramref name="projects"/>, compiled, with what binds them whole, as C#'s binder answers: each file's extract and what each project's own code reaches.</summary>
    private static (IReadOnlyList<CSharpCompiled> Compiled, Func<IReadOnlySet<string>?, IReadOnlyDictionary<string, FileExtract>?, CompilerBound> Bind) Compiling(string root, IReadOnlyList<CSharpProjectSources> projects, Func<StringComparer, HashSet<string>> listed)
    {
        var compilations = new CSharpCompilations(Files, PathCase.In(Files, root), root, CSharpTrees.PlaceOf(root));
        var (_, compiled, assemblies) = Compile(compilations, root, projects);
        var repository = listed(compilations.Paths);
        return (compiled, (only, known) => CSharpBinder.Bind(compiled, root, repository, assemblies, only, known is null ? null : CompilerKnown.Of(known)));
    }

    /// <summary>
    /// What a resolver makes of <paramref name="projects"/> under <paramref name="root"/>: each build planned, each compiled -
    /// those of <paramref name="only"/> with what they reference, every one where it is null - by which project writes or copies
    /// each file as the build tool said of each (<see cref="Writers"/>), and the repository's assemblies a load names.
    /// </summary>
    public static (IReadOnlyList<CSharpPlanned> Planned, IReadOnlyList<CSharpCompiled> Compiled, CSharpAssemblies Assemblies) Compile(CSharpCompilations compilations, string root, IReadOnlyList<CSharpProjectSources> projects, IReadOnlySet<string>? only = null)
    {
        var planned = compilations.Plan(projects);
        var writers = Writers(compilations, projects);
        return (planned, compilations.Compile(planned, writers, only), CSharpAssemblies.Of(planned, root, writers));
    }

    /// <summary>The repository's assemblies a load names of <paramref name="projects"/> under <paramref name="root"/>, as a resolver makes them: nothing compiled.</summary>
    public static CSharpAssemblies Assemblies(CSharpCompilations compilations, string root, IReadOnlyList<CSharpProjectSources> projects)
        => CSharpAssemblies.Of(compilations.Plan(projects), root, Writers(compilations, projects));

    /// <summary>Which project writes or copies each file of <paramref name="projects"/>, as a resolver reads it off its records: what the build tool said of each, with the files a build of it writes.</summary>
    public static CSharpWriters Writers(CSharpCompilations compilations, IEnumerable<CSharpProjectSources> projects)
        => CSharpWriters.Of(projects.Select(project => (project.Read, (IEnumerable<string>)CSharpWriters.Writes(project.Read, compilations))), compilations.Paths);

    /// <summary>The text of each of <paramref name="size"/> places, from 0, <paramref name="text"/> of each, one after another: what a counting row writes of a size.</summary>
    public static string Each(int size, Func<int, string> text) => string.Concat(Enumerable.Range(0, size).Select(text));

    /// <summary>The targets of the reference from <paramref name="from"/> by the name <paramref name="name"/> in <paramref name="extract"/>.</summary>
    public static IReadOnlyList<string> Targets(FileExtract extract, string from, string name) => Reference(extract, from, name).Targets!;

    /// <summary>
    /// How <paramref name="extract"/> joins the member only generated code declares <paramref name="id"/> to what answers or
    /// overrides it: each edge it says from it, by its kind and what it leads to, and each reference bound to it, by its kind
    /// and what it is from - an override's of what it overrides.
    /// </summary>
    public static IReadOnlyList<string> Joined(FileExtract extract, string id)
        => [.. (extract.Edges ?? []).Where(edge => edge.From == id).Select(edge => $"{edge.Kind} {edge.To}")
            .Concat(extract.References.Where(reference => reference.Kind != CodeEdgeKinds.Calls && reference.Targets?.Contains(id) == true).Select(reference => $"{reference.Kind} {reference.From.Whole()}"))];

    /// <summary>
    /// Each of <paramref name="ids"/> and each the edges <paramref name="own"/> - the own code of a bind's projects - says lead to
    /// from one, once, in order: what a walk through the declarations only generated code declares comes to.
    /// </summary>
    public static IReadOnlyList<string> Led(IEnumerable<ExtractBuilt> own, IEnumerable<string> ids)
    {
        var said = own.SelectMany(built => built.Edges ?? []).ToLookup(edge => edge.From, edge => edge.To, StringComparer.Ordinal);
        var led = new SortedSet<string>(StringComparer.Ordinal);
        var left = new Stack<string>(ids);

        while (left.TryPop(out var id))
        {
            if (led.Add(id))
            {
                foreach (var to in said[id])
                {
                    left.Push(to);
                }
            }
        }

        return [.. led];
    }

    /// <summary>
    /// The declarations of the repository's files the reference from <paramref name="from"/> by the name <paramref name="name"/> in
    /// <paramref name="extract"/> comes to, in order: those it names, and those it leads to through what only generated code
    /// declares, as <paramref name="own"/> says (<see cref="Led(IEnumerable{ExtractBuilt}, IEnumerable{string})"/>).
    /// </summary>
    public static IReadOnlyList<string> Reached(IEnumerable<ExtractBuilt> own, FileExtract extract, string from, string name)
        => [.. Led(own, Targets(extract, from, name)).Where(id => !CodeGraphGeneratedMember.Is(id))];

    /// <summary>What <paramref name="own"/> leads to, by the edges it says (<see cref="Led(IEnumerable{ExtractBuilt}, IEnumerable{string})"/>): from what it reaches whatever names it, and from each declaration of its own.</summary>
    public static IReadOnlyList<string> Led(ExtractBuilt own) => Led([own], own.Reaches.Concat((own.Edges ?? []).Select(edge => edge.From).Where(CodeGraphGeneratedMember.Is)));

    /// <summary>The one reference from <paramref name="from"/> by the name <paramref name="name"/> in <paramref name="extract"/>.</summary>
    public static ExtractReference Reference(FileExtract extract, string from, string name)
    {
        var matched = extract.References.Where(reference => reference.From.Whole() == from && reference.Name == name).ToList();

        // Where not one matches, each reference from the node is named, so a failing row says what the extract holds.
        Must.Hold(matched.Count == 1, $"{matched.Count} references from '{from}' by the name '{name}'; all from it: {string.Join("; ", extract.References.Where(reference => reference.From.Whole() == from).Select(reference => $"{reference.Kind} {reference.Name} at line {reference.Line} to [{string.Join(", ", reference.Targets ?? [])}]"))}");
        return matched[0];
    }
}
