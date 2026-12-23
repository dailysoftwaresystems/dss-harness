using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The source generators a C# project's build runs, and which of them write what the graph cannot place
/// (<see cref="CodeGraphFile.Generators"/>). .NET's own are taken by what each is documented to write - parts of partial types
/// and partial members the code marks for them, and helper types in namespaces of their own no repository code names - from
/// one table (<see cref="Known"/>), each by the full name of its <c>[Generator]</c> type. Every other generator is unknown: one
/// of .NET's own the table does not name - so a later SDK errs larger, never smaller - and each a package, an
/// <c>Analyzer</c> or a project built as one declares, whose types and members are the repository's though no file holds
/// them. Which generators an assembly declares is read from its metadata alone (<see cref="Declared"/>), nothing loaded,
/// once for each id it is told by (<see cref="CSharpAssemblyIds"/>); which assemblies a project's packages bring, from its
/// restore's assets (<c>project.assets.json</c>, the one its build names where its resolver tells it), read once for each
/// content; which .NET brings, from the targeting packs of each .NET the assets, or this process, run on - each framework's
/// the project references, for the version of .NET it targets, and every one where that is not told. Which folders of
/// packages and packs are there is read as they stand at each pass, once a folder (<see cref="Pass"/>), never kept with the
/// assets. They are told per change (<see cref="Of"/>): what a project's build reads outside the tree its resolver's record
/// keys (<see cref="Key"/>), the one owner of whether it moved, and the telling keeps the record each project was told by
/// (<see cref="CSharpGeneratorsTold.MovedSince"/>), so a project is told again where its record moved since that telling, or
/// a file of the tree that tells it moved - never read again at every link.
/// Where what a project takes in cannot be read - its packages not restored, a targeting pack it is built against found
/// nowhere, a folder of packs or packages that cannot be listed, an assembly that is no file - each is said, an unknown
/// generator too: larger, said why, never taken for none.
/// One is made for one sync's judgement or one telling and goes with it: what it reads of an assembly, a restore's assets and a
/// targeting pack it reads once, however many projects ask, and holds for no other - a process binds many trees and many
/// syncs of one, and nothing read of any of them outlives the sync that read it.
/// </summary>
/// <param name="fileSystem">Reads the assemblies, the restores' assets and the installations' packs.</param>
/// <param name="installation">The folder of the .NET installation whose targeting packs a project of an SDK of .NET's own is built with besides those its restore names; null for the one this process runs on.</param>
public sealed class CSharpGenerators(IFileSystem fileSystem, string? installation = null)
{
    /// <summary>The attribute that marks a source generator, by its full name.</summary>
    private const string GeneratorAttribute = "Microsoft.CodeAnalysis.GeneratorAttribute";

    /// <summary>The C# base types a generator of the repository's own is built on, by their names as written last.</summary>
    private static readonly HashSet<string> GeneratorBases = new(StringComparer.Ordinal) { "IIncrementalGenerator", "ISourceGenerator" };

    /// <summary>The beginnings of the names of the SDKs Microsoft ships with .NET, which run .NET's own generators of its targeting packs.</summary>
    private static readonly string[] OwnSdks = ["Microsoft.NET.Sdk", "Microsoft.Build."];

    /// <summary>What the folders of an assembly's analyzers name their languages by, but C#'s: theirs are no generator of C#.</summary>
    private static readonly HashSet<string> OtherLanguages = new(StringComparer.OrdinalIgnoreCase) { "vb", "fs" };

    /// <summary>
    /// The generators each assembly declares, by the id it is told by (<see cref="CSharpAssemblyIds"/>) - its module version
    /// id, else its content's digest, never its size and write time: read once an id, whatever path holds it, and
    /// its reading is no step of the call that asks it first (<see cref="Work.Uncounted{T}(Func{T})"/>).
    /// </summary>
    private readonly Dictionary<string, IReadOnlyList<string>?> _declared = new(StringComparer.Ordinal);

    /// <summary>What each restore's assets say, by their path and their content's digest (<see cref="FileContentHash"/>): read once a content, never told by their size and write time.</summary>
    private readonly Dictionary<(string Path, string Content), Assets?> _restored = [];

    /// <summary>
    /// The analyzers of each version of a targeting pack, by its folder, and the generators of .NET's own the table does not
    /// name they declare, each said (<see cref="OwnOf"/>): read once where each of its analyzers reads, as a version's
    /// folder is never written again.
    /// </summary>
    private readonly Dictionary<string, (IReadOnlyList<string> Analyzers, IReadOnlyList<string> Said)> _ownUnknown = new(StringComparer.Ordinal);

    /// <summary>
    /// The one table of .NET's own generators: each by the full name of its <c>[Generator]</c> type, as the targeting packs'
    /// analyzers declare it, with what it writes, the attributes it keys on and where its documentation says so. What each
    /// writes is a part of a partial type, or a partial member, the code marks for it with one of those attributes - a member
    /// none of such a type's parts declares is the generator's (<see cref="CodeGraphLimit.Generator"/>) - or a helper type in
    /// a namespace of its own, which no repository code names, or one that calls none of the repository's code.
    /// </summary>
    public static IReadOnlyDictionary<string, CSharpGenerator> Known { get; } = new CSharpGenerator[]
    {
        new("Microsoft.AspNetCore.Http.RequestDelegateGenerator.RequestDelegateGenerator", "interceptors of the calls that map a minimal API's endpoints, in a namespace of its own, each calling the handler it is given", [], "https://learn.microsoft.com/aspnet/core/fundamentals/aot/request-delegate-generator/rdg"),
        new("Microsoft.AspNetCore.SourceGenerators.PublicProgramSourceGenerator", "a part of the Program class top-level statements make, which makes it public and declares nothing else", [], "https://learn.microsoft.com/aspnet/core/test/integration-tests"),
        new("Microsoft.Extensions.Configuration.Binder.SourceGeneration.ConfigurationBindingGenerator", "interceptors of the calls that bind configuration - Bind, Get, Configure - in a namespace of its own", [], "https://learn.microsoft.com/dotnet/core/extensions/configuration-generator"),
        new("Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator", "the bodies of partial methods marked [LoggerMessage], each logging through the logger it is given", ["Microsoft.Extensions.Logging.LoggerMessageAttribute"], "https://learn.microsoft.com/dotnet/core/extensions/logger-message-generator"),
        new("Microsoft.Extensions.Options.Generators.OptionsValidatorGenerator", "a part of each partial class marked [OptionsValidator], its Validate, and the validators it uses, in types of their own", ["Microsoft.Extensions.Options.OptionsValidatorAttribute"], "https://learn.microsoft.com/dotnet/core/extensions/options-validation-generator"),
        new("Microsoft.Extensions.Validation.ValidationsGenerator", "an interceptor of the call that adds validation, and the types that validate what a minimal API's endpoints take, in a namespace of its own", [], "https://learn.microsoft.com/aspnet/core/fundamentals/minimal-apis#validation-support-in-minimal-apis"),
        new("Microsoft.Interop.ComClassGenerator", "a part of each partial class marked [GeneratedComClass], and the details of its COM interfaces, in types of their own", ["System.Runtime.InteropServices.Marshalling.GeneratedComClassAttribute"], "https://learn.microsoft.com/dotnet/standard/native-interop/comwrappers-source-generation"),
        new("Microsoft.Interop.ComInterfaceGenerator", "a part of each partial interface marked [GeneratedComInterface], and the types that call it over COM, in types of their own", ["System.Runtime.InteropServices.Marshalling.GeneratedComInterfaceAttribute"], "https://learn.microsoft.com/dotnet/standard/native-interop/comwrappers-source-generation"),
        new("Microsoft.Interop.JavaScript.JSExportGenerator", "a part of each partial class with methods marked [JSExport], which JavaScript calls them by", ["System.Runtime.InteropServices.JavaScript.JSExportAttribute"], "https://learn.microsoft.com/aspnet/core/client-side/dotnet-interop"),
        new("Microsoft.Interop.JavaScript.JSImportGenerator", "the bodies of partial methods marked [JSImport], each calling the JavaScript function it names", ["System.Runtime.InteropServices.JavaScript.JSImportAttribute"], "https://learn.microsoft.com/aspnet/core/client-side/dotnet-interop"),
        new("Microsoft.Interop.LibraryImportGenerator", "the bodies of partial methods marked [LibraryImport], each calling the native function it names", ["System.Runtime.InteropServices.LibraryImportAttribute"], "https://learn.microsoft.com/dotnet/standard/native-interop/pinvoke-source-generation"),
        new("Microsoft.Interop.VtableIndexStubGenerator", "a part of each partial interface with methods marked [VirtualMethodIndex], which calls them through a native table", ["System.Runtime.InteropServices.Marshalling.VirtualMethodIndexAttribute"], "https://learn.microsoft.com/dotnet/standard/native-interop/comwrappers-source-generation"),
        new("System.Text.Json.SourceGeneration.JsonSourceGenerator", "a part of each partial class marked [JsonSerializable] - a JsonSerializerContext - whose members give each type it names and read and write their members", ["System.Text.Json.Serialization.JsonSerializableAttribute"], "https://learn.microsoft.com/dotnet/standard/serialization/system-text-json/source-generation"),
        new("System.Text.RegularExpressions.Generator.RegexGenerator", "the bodies of partial methods and properties marked [GeneratedRegex], and the types that match each pattern, in a namespace of its own", ["System.Text.RegularExpressions.GeneratedRegexAttribute"], "https://learn.microsoft.com/dotnet/standard/base-types/regular-expression-source-generators"),
        new("System.Windows.Forms.CSharp.Generators.ApplicationConfiguration.ApplicationConfigurationGenerator", "the ApplicationConfiguration class, whose Initialize sets Windows Forms' defaults from the project's properties, calling none of the repository's code", [], "https://learn.microsoft.com/dotnet/desktop/winforms/whats-new/net60#new-application-bootstrap"),
        new("System.Windows.Forms.Generators.ApplicationConfigurationGenerator", "the ApplicationConfiguration class, whose Initialize sets Windows Forms' defaults from the project's properties, calling none of the repository's code", [], "https://learn.microsoft.com/dotnet/desktop/winforms/whats-new/net60#new-application-bootstrap"),
    }.ToDictionary(generator => generator.Name, StringComparer.Ordinal);

    /// <summary>
    /// The attributes the code marks a type or a member for one of .NET's own generators by (<see cref="CSharpGenerator.Marks"/>),
    /// by their class's name as written last, <c>Attribute</c> and all (<see cref="WrittenOf"/>): what a file no compiler binds
    /// is read by. A partial type a part or a member of which bears one is a type such a generator writes a part of.
    /// </summary>
    public static IReadOnlySet<string> Marks { get; } = Known.Values.SelectMany(generator => generator.Marks).Select(WrittenOf).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The attributes the code marks a type or a member for one of .NET's own generators by, by their class's full metadata
    /// name (<see cref="CSharpGenerator.Marks"/>), as a generator finds the attributes it keys on: what a file its compiler binds
    /// is read by (<see cref="CSharpMarks.IsForGenerator"/>), an attribute it binds to a class of one of these names, whatever
    /// assembly declares it - the repository's own among them - and whatever name writes it, an alias's among them.
    /// </summary>
    public static IReadOnlySet<string> MarkNames { get; } = Known.Values.SelectMany(generator => generator.Marks).ToHashSet(StringComparer.Ordinal);

    /// <summary>The name the attribute class <paramref name="mark"/>, a full metadata name, is written by last, <c>Attribute</c> and all: its own metadata name.</summary>
    /// <param name="mark">An attribute class's full metadata name (<see cref="CSharpGenerator.Marks"/>).</param>
    public static string WrittenOf(string mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return mark[(mark.LastIndexOf('.') + 1)..];
    }

    /// <summary>
    /// Each project file of <paramref name="files"/> with the generators its build runs that no table names
    /// (<see cref="CodeGraphFile.Generators"/>), every other file with none - each given otherwise than it is handed in the
    /// answer's <see cref="CodeGraphGenerated.Given"/> - told per change from <paramref name="told"/>, whole where it is null.
    /// A project is told again where its own file changed (<paramref name="changed"/>), where what its build reads outside the
    /// tree moved since <paramref name="told"/> (<paramref name="moved"/>: its record, which keys it, its one owner -
    /// <see cref="Key"/>, <see cref="CSharpGeneratorsTold.MovedSince"/>), where an <c>Analyzer</c> or an analyzer project it
    /// names changed, and where a C# file below the folder of an analyzer project it names changed the types it builds on a
    /// generator's base; every project is told again where a file projects import changed what it takes in that may run one -
    /// an <c>Analyzer</c>, a project built as one, an SDK, a package - as any may import it, and where such a file names what
    /// changed. A project's restore's assets are the ones its build names where <paramref name="restores"/> tells them, else
    /// looked for under <paramref name="root"/> (<see cref="AssetsOf"/>); the telling keeps, of each project told whose telling
    /// reads outside the tree, the record it was told by (<see cref="CSharpGeneratorsTold.Read"/>) - none where it has none, so
    /// it is told again at each telling (<see cref="CSharpGeneratorsTold.Unkeyed"/>) - and the position of the records it was
    /// made at (<paramref name="position"/>). A step a changed path, a folder above a changed C# file and a project told:
    /// linear in the change and what it tells.
    /// </summary>
    /// <param name="root">The tree's root, absolute: where a restore of its projects no build named is looked for.</param>
    /// <param name="told">What the last telling of the tree answered; null to tell every project.</param>
    /// <param name="files">The tree's files, each as it is now, by its path.</param>
    /// <param name="changed">The paths whose files changed since <paramref name="told"/> - added, removed, or another object - each once.</param>
    /// <param name="moved">The projects whose outside reads moved since <paramref name="told"/>, by their paths; null where every project's may have.</param>
    /// <param name="restores">
    /// Of a project, whether it has a record, where its build told its restore's assets are - none where it names none - and
    /// what the record was made of, which keys what its telling reads outside the tree; null where no record tells any.
    /// </param>
    /// <param name="position">The position among the records seen to move this telling is made at (<see cref="CSharpGeneratorsTold.At"/>): 0, before any, where none is kept.</param>
    /// <param name="telling">The files that may be any of what a telling reads (<see cref="CodeGraphGenerating.Telling"/>), which one of every project looks at; null to look at each.</param>
    public CSharpGeneratorsTold Of(
        string root,
        CSharpGeneratorsTold? told,
        IReadOnlyDictionary<string, CodeGraphFile> files,
        IReadOnlyCollection<string> changed,
        IReadOnlyCollection<string>? moved,
        Func<string, (bool Told, string? Assets, string? Record)>? restores = null,
        long position = 0,
        IReadOnlyCollection<string>? telling = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(changed);

        var state = (told ?? CSharpGeneratorsTold.Empty).Edit();
        var tell = new SortedSet<string>(StringComparer.Ordinal);
        var given = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal);
        var every = told is null;

        foreach (var path in told is null ? telling ?? files.Keys : changed)
        {
            Work.Step();

            var file = files.GetValueOrDefault(path);
            var project = file is not null && IsProject(file);

            if (project)
            {
                state.Projects.Add(path);
                tell.Add(path);
            }
            else
            {
                // A project no more - removed, or no project's file now - names nothing as one, and holds no generators.
                if (state.Projects.Remove(path))
                {
                    state.Rename(path, ([], []));
                    state.MadeFrom(path, outside: false, record: null);
                }

                if (file?.Generators is not null)
                {
                    given[path] = file with { Generators = null };
                }
            }

            // What a file projects import takes in is every project's: one that changed it tells every project again.
            var analyzers = project ? [] : SharedBy(file);

            if (!ListContents.Equal(state.Shared.GetValueOrDefault(path) ?? [], analyzers))
            {
                state.Share(path, analyzers);
                state.Rename(path, NamesOf(path, analyzers));
                every = true;
            }

            // A C# file below an analyzer project's folder whose types built on a generator's base moved tells each project that
            // names one at its folder or above it again: each folder above it looked up once.
            var built = BuiltBy(file);

            if (!ListContents.Equal(state.Builders.GetValueOrDefault(path) ?? [], built))
            {
                state.Build(path, built);

                for (var folder = CodeGraphIds.DirectoryOf(path); ; folder = CodeGraphIds.DirectoryOf(folder))
                {
                    Work.Step();

                    foreach (var namer in state.ByFolder.GetValueOrDefault(folder) ?? [])
                    {
                        Tell(namer);
                    }

                    if (folder.Length == 0)
                    {
                        break;
                    }
                }
            }

            foreach (var namer in state.ByPath.GetValueOrDefault(path) ?? [])
            {
                Tell(namer);
            }
        }

        foreach (var project in moved ?? state.Projects.ToList())
        {
            Work.Step();

            if (state.Projects.Contains(project))
            {
                tell.Add(project);
            }
        }

        if (every || tell.Count > 0)
        {
            var shared = state.Shared.SelectMany(file => file.Value.Select(analyzer => (file.Key, Analyzer: analyzer))).ToList();
            var pass = new Pass(path => CSharpProbes.State(fileSystem, path));

            foreach (var path in every ? state.Projects.Order(StringComparer.Ordinal).ToList() : [.. tell])
            {
                Work.Step();

                var file = files[path];
                state.Rename(path, NamesOf(path, file.Extract!.Analyzers ?? []));

                var generators = Unknown(root, file, shared, state.Builders, files, pass, restores, out var outside, out var record);
                state.MadeFrom(path, outside, record);

                if (!ListContents.Equal(file.Generators, generators))
                {
                    given[path] = file with { Generators = generators };
                }
            }
        }

        return state.Made(given, position);

        // What names a changed file tells again: a project, itself; a file projects import, every project.
        void Tell(string namer)
        {
            if (files.TryGetValue(namer, out var named) && IsProject(named))
            {
                tell.Add(namer);
            }
            else
            {
                every = true;
            }
        }
    }

    /// <summary>
    /// Appends to <paramref name="key"/> what telling a project's generators reads outside the tree beside its restore's
    /// assets, which its build names (<paramref name="assets"/>) and its resolver keys by their content, each a line: the
    /// targeting packs of each .NET the assets, or this process, run on - each pack's folder by its listing, every pack and
    /// version where the restore is not found or names none, as where it is told; a version's folder is never written again,
    /// so its listing holds what its analyzers declare - with its analyzers' folder and each folder below it they are found in
    /// by its listing (<see cref="AnalyzersOf"/>) and each analyzer by its id, so one that cannot be read or listed now is in
    /// doubt in the key until it reads -, whether each folder a targeting pack it downloaded may stand in is
    /// there, whether each folder a package with analyzers may stand in is there - up to the first that is - and each of its
    /// analyzers there by its id. Read as a project that takes in .NET's own and packages reads them, whatever its files say,
    /// so a project's key moves wherever its telling's reads might: the one list of those reads is the telling's own
    /// (<see cref="Outside"/>), read through <paramref name="probe"/> and <paramref name="assembly"/>, each once a sync by
    /// its owner. Its resolver's judgement holds it in each project's key (<see cref="CSharpResolver"/>), the one owner of
    /// whether a project's outside reads moved: what <see cref="Of"/> tells again by.
    /// </summary>
    /// <param name="key">The key, appended to.</param>
    /// <param name="assets">The restore's assets the project's build names, by their full path; null where it names none.</param>
    /// <param name="content">The id of their content as the key holds it (<see cref="CSharpAssemblyIds.ContentOf"/>), null where they are not there.</param>
    /// <param name="probe">What is at a path (<see cref="CSharpProbes.State"/>), as the key's owner tells it once a sync: null where it cannot be told, and why.</param>
    /// <param name="assembly">The id of an assembly (<see cref="CSharpAssemblyIds.Of(IFileSystem, string)"/>), as the key's owner tells it once a sync: null where it is not there; why where it cannot be read.</param>
    internal void Key(StringBuilder key, string? assets, string? content, Func<string, (string? State, string? Unread)> probe, Func<string, (string? Id, string? Unread)> assembly)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(assembly);

        var read = assets is not null && content is not null ? ReadAssets(assets, content) : null;
        Outside(read, own: true, packages: true, [], new SortedSet<string>(StringComparer.Ordinal), new Pass(probe, key, assembly));
    }

    /// <summary>
    /// The paths an <c>Analyzer</c> and an analyzer project of <paramref name="analyzers"/>, written in the file at
    /// <paramref name="from"/>, name - and the folder of each analyzer project, whose code below it is the generators it builds:
    /// what tells the file's projects again as it changes.
    /// </summary>
    private static (IReadOnlyList<string> Paths, IReadOnlyList<string> Folders) NamesOf(string from, IReadOnlyList<ExtractAnalyzer> analyzers)
    {
        var paths = new List<string>();
        var folders = new List<string>();

        foreach (var analyzer in analyzers)
        {
            Work.Step();

            if (analyzer.Kind is CodeAnalyzerKinds.Analyzer or CodeAnalyzerKinds.Project && CodeGraphIds.Beside(from, MSBuildPaths.Forward(analyzer.Name)) is { } path)
            {
                paths.Add(path);

                if (analyzer.Kind == CodeAnalyzerKinds.Project)
                {
                    folders.Add(CodeGraphIds.DirectoryOf(path));
                }
            }
        }

        return (paths, folders);
    }

    /// <summary>The <c>[Generator]</c> types the assembly <paramref name="assembly"/> holds declares, by their full names, in order, each once - read from its metadata alone, nothing loaded; <see langword="null"/> where it is no assembly.</summary>
    /// <param name="assembly">An assembly's bytes.</param>
    public static IReadOnlyList<string>? Declared(byte[] assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        try
        {
            using var reader = new PEReader(new MemoryStream(assembly, writable: false));

            if (!reader.HasMetadata)
            {
                return null;
            }

            var metadata = reader.GetMetadataReader();
            var declared = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var handle in metadata.TypeDefinitions)
            {
                Work.Step();

                var type = metadata.GetTypeDefinition(handle);

                if (type.GetCustomAttributes().Any(attribute => AttributeName(metadata, metadata.GetCustomAttribute(attribute)) == GeneratorAttribute))
                {
                    declared.Add(FullName(metadata, handle));
                }
            }

            return [.. declared];
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// The generators the project <paramref name="project"/>'s build runs that no table names, each said, in order; null where
    /// it runs none. What it and the files projects import (<paramref name="shared"/>) take in: an SDK of .NET's own runs
    /// .NET's own of its targeting packs, those the table does not name; any other SDK, what it says; a package, those of
    /// every package its restore holds; an <c>Analyzer</c>, those its assembly declares; a project built as one, the
    /// repository's own, where code below it is built on a generator's base (<paramref name="builders"/>). Its restore's assets
    /// are those its build names where <paramref name="restores"/> tells them, else looked for under <paramref name="root"/>.
    /// Which folders of packages and packs are there is read of <paramref name="pass"/>: as they stand now, each once a pass.
    /// Whether it read outside the tree - it takes in .NET's own or packages - and what the project's record it was read by
    /// was made of, null where it has none, are told back (<paramref name="outside"/>, <paramref name="record"/>).
    /// </summary>
    private IReadOnlyList<string>? Unknown(
        string root,
        CodeGraphFile project,
        IReadOnlyList<(string Path, ExtractAnalyzer Analyzer)> shared,
        IReadOnlyDictionary<string, IReadOnlyList<string>> builders,
        IReadOnlyDictionary<string, CodeGraphFile> files,
        Pass pass,
        Func<string, (bool Told, string? Assets, string? Record)>? restores,
        out bool outside,
        out string? record)
    {
        var said = new SortedSet<string>(StringComparer.Ordinal);
        var owned = new List<string>();
        var packages = false;
        var own = false;

        foreach (var (from, analyzer) in (project.Extract!.Analyzers ?? []).Select(analyzer => (project.Path, Analyzer: analyzer)).Concat(shared))
        {
            switch (analyzer.Kind)
            {
                case CodeAnalyzerKinds.Sdk when OwnSdks.Any(sdk => analyzer.Name.StartsWith(sdk, StringComparison.OrdinalIgnoreCase)):
                    own = true;
                    break;

                case CodeAnalyzerKinds.Sdk:
                    said.Add($"the SDK '{analyzer.Name}', whose generators are not read");
                    break;

                case CodeAnalyzerKinds.Package:
                    packages = true;

                    if (from == project.Path)
                    {
                        owned.Add(analyzer.Name);
                    }

                    break;

                case CodeAnalyzerKinds.Analyzer:
                    said.UnionWith(OfAnalyzer(root, from, analyzer.Name));
                    break;

                case CodeAnalyzerKinds.Project:
                    said.UnionWith(OfProject(from, analyzer.Name, files, builders));
                    break;
            }
        }

        outside = packages || own;
        var restore = outside ? restores?.Invoke(project.Path) : null;
        record = restore is (true, _, var made) ? made : null;
        var assets = !outside ? null
            : restore is (true, var named, _) ? (named is null ? null : ReadAssets(named))
            : AssetsOf(root, project.Path, pass);

        Outside(assets, own, packages, owned, said, pass);
        return said.Count > 0 ? [.. said] : null;
    }

    /// <summary>
    /// What a project of the restore <paramref name="assets"/> - null where none is found - takes in from outside the tree, said
    /// into <paramref name="said"/>: where it is built with an SDK of .NET's own (<paramref name="own"/>), the generators of
    /// .NET's own no table names of the targeting packs it is built against (<see cref="OwnPacks"/>); where it takes in packages
    /// (<paramref name="packages"/>), those of each package its restore holds - each of <paramref name="owned"/> its restore does
    /// not hold, each whose analyzers are not where its restore puts them, and each a folder it may stand in, up to the first
    /// that is there, cannot be listed of, said. The one list of what telling a project reads outside the tree, through
    /// <paramref name="pass"/>: what a project's key holds of it (<see cref="Key"/>) is read here.
    /// </summary>
    private void Outside(Assets? assets, bool own, bool packages, IReadOnlyList<string> owned, SortedSet<string> said, Pass pass)
    {
        if (own)
        {
            OwnPacks(assets, said, pass);
        }

        if (packages)
        {
            if (assets is null)
            {
                said.Add("the packages it takes in, whose restore is not found, so the generators they run are not read");
            }
            else
            {
                said.UnionWith(owned.Where(name => !assets.Libraries.Contains(name)).Select(name => $"the package '{name}', which its restore does not hold"));

                foreach (var package in assets.Analyzers)
                {
                    Work.Step();

                    // The first folder it may stand in that is there holds it; one before that cannot be listed may hold it.
                    var folder = package.Folders.FirstOrDefault(one => pass.Holds(one) || pass.Unread(one) is not null);

                    said.UnionWith(folder is null ? [$"the package '{package.Name}', whose analyzers are not where its restore puts them"]
                        : pass.Unread(folder) is { } why ? [$"the package '{package.Name}', whose folder could not be listed: {why}"]
                        : Unknowns(package.Files.Select(file => pass.Assembly(Path.Combine(folder, file.Replace('/', Path.DirectorySeparatorChar))))).Select(generator => $"'{generator}' of the package '{package.Name}'"));
                }
            }
        }
    }

    /// <summary>
    /// The generators of .NET's own no table names of the targeting packs a project built with an SDK of .NET's own is built
    /// against, said into <paramref name="said"/>: of each installation it is built with (<see cref="Installations"/>), each
    /// pack <paramref name="assets"/> names for the version of .NET it targets - every pack and version where they name none,
    /// as where they are not found - then each pack its restore downloaded that is there (<see cref="OwnOf"/>). What of them
    /// cannot be read is said as one, never taken for none: a folder of packs that cannot be listed, a pack named that no
    /// installation and no download holds, and, where none is named, no pack found at all.
    /// </summary>
    private void OwnPacks(Assets? assets, SortedSet<string> said, Pass pass)
    {
        var targeting = assets?.Targeting ?? [];
        var found = Installations(assets).SelectMany(at => PacksOf(at, targeting, pass, said)).ToList();
        var downloaded = new List<string>();

        foreach (var folder in assets?.Packs ?? [])
        {
            Work.Step();

            if (pass.Holds(folder))
            {
                downloaded.Add(folder);
            }
            else if (pass.Unread(folder) is { } why)
            {
                said.Add($"the targeting pack '{PackOf(folder)}' its restore downloaded, whose folder could not be listed: {why}");
            }
        }

        foreach (var pack in targeting.Distinct())
        {
            Work.Step();

            if (!found.Concat(downloaded).Any(folder => Is(folder, pack)))
            {
                said.Add($"the targeting pack '{pack.Name}' of .NET {pack.Version}, which is not found, so the generators of .NET's own it runs are not read");
            }
        }

        if (targeting.Count == 0 && found.Count == 0 && downloaded.Count == 0)
        {
            said.Add("the targeting packs of .NET it is built with, which are not found, so the generators of .NET's own they run are not read");
        }

        foreach (var pack in found.Concat(downloaded))
        {
            said.UnionWith(OwnOf(pack, pass));
        }

        // Whether the pack's folder at folder is of pack: its id, in any case, and a version for the version of .NET it targets.
        static bool Is(string folder, TargetingPack pack)
            => string.Equals(Path.GetFileName(Path.GetDirectoryName(folder)), pack.Name, StringComparison.OrdinalIgnoreCase) && Targets(Path.GetFileName(folder), pack.Version);
    }

    /// <summary>
    /// What the targeting pack whose version's folder is <paramref name="pack"/> runs that no table names, each said: the
    /// generators of .NET's own its analyzers declare, read once where each of them reads (<see cref="_ownUnknown"/>);
    /// a folder below its analyzers' that cannot be listed, and an analyzer that cannot be read, said with why and read again
    /// at the next pass. Each folder below its analyzers' and each analyzer are read through <paramref name="pass"/>, as a
    /// package's are, so a project's key holds them (<see cref="Key"/>), at every level its analyzers are found at
    /// (<see cref="AnalyzersOf"/>): one in doubt now - held by another process, a folder of them not listed - moves the key
    /// once it reads, and its project is read again and told again then, never left in doubt.
    /// </summary>
    private IReadOnlyList<string> OwnOf(string pack, Pass pass)
    {
        if (AnalyzersOf(pack, pass, out var unlisted) is not { } paths)
        {
            return [$"the targeting pack '{PackOf(pack)}', whose analyzers could not be listed: {unlisted}"];
        }

        if (_ownUnknown.TryGetValue(pack, out var known))
        {
            foreach (var path in known.Analyzers)
            {
                Work.Step();
                _ = pass.Assembly(path);
            }

            return known.Said;
        }

        var said = new List<string>();
        var whole = true;

        foreach (var path in paths)
        {
            Work.Step();

            var read = DeclaredAt(pass.Assembly(path));
            whole &= read.Declared is not null;
            said.AddRange(read.Declared is { } declared
                ? declared.Where(name => !Known.ContainsKey(name)).Select(name => $"'{name}', a generator of .NET's own no table names")
                : [$"the analyzer '{Path.GetFileName(path)}' of the targeting pack '{PackOf(pack)}', which {read.Unread}"]);
        }

        if (whole)
        {
            _ownUnknown[pack] = (paths, said);
        }

        return said;
    }

    /// <summary>A targeting pack's version folder <paramref name="folder"/>, by its pack's folder and its own: <c>Microsoft.NETCore.App.Ref/10.0.0</c>.</summary>
    private static string PackOf(string folder) => $"{Path.GetFileName(Path.GetDirectoryName(folder))}/{Path.GetFileName(folder)}";

    /// <summary>The generators no table names an <c>Analyzer</c> written <paramref name="written"/> in the file at <paramref name="from"/> declares, each said; it said where it is not read.</summary>
    private IEnumerable<string> OfAnalyzer(string root, string from, string written)
    {
        if (written.Contains("$(", StringComparison.Ordinal) || written.IndexOfAny(['*', '?', '@', '%']) >= 0 || CodeGraphTreeRoot.IsRooted(written))
        {
            return [$"the Analyzer '{written}', whose assembly is named by what is not seen"];
        }

        var at = CodeGraphIds.Beside(from, MSBuildPaths.Forward(written));
        var found = at is null ? null : Absolute(root, at) is var full && fileSystem.IsFileOrUnlooked(full) ? full : null;

        if (found is null)
        {
            return [$"the Analyzer '{written}', which {NoFile}"];
        }

        return DeclaredAt(found) is var read && read.Declared is { } declared ? declared.Where(name => !Known.ContainsKey(name)).Select(name => $"'{name}' of the Analyzer '{written}'")
            : [$"the Analyzer '{written}', which {read.Unread}"];
    }

    /// <summary>
    /// What the project written <paramref name="written"/> in the file at <paramref name="from"/>, built as an analyzer, runs:
    /// a generator of the repository's own for each type below its folder whose code is built on a generator's base, said by
    /// its full name, as the tree's C# files built on one say them (<paramref name="builders"/>); it said where it is no file of
    /// the tree.
    /// </summary>
    private static IEnumerable<string> OfProject(string from, string written, IReadOnlyDictionary<string, CodeGraphFile> files, IReadOnlyDictionary<string, IReadOnlyList<string>> builders)
    {
        if (CodeGraphIds.Beside(from, MSBuildPaths.Forward(written)) is not { } path || !files.ContainsKey(path))
        {
            return [$"the analyzer project '{written}', which is no file of the tree"];
        }

        var folder = CodeGraphIds.DirectoryOf(path);
        var below = folder.Length == 0 ? string.Empty : $"{folder}/";

        return builders
            .Where(file => file.Key.StartsWith(below, StringComparison.Ordinal))
            .SelectMany(file => file.Value.Select(type => $"'{type}' of the analyzer project '{written}'"));
    }

    /// <summary>The full name of each type of <paramref name="extract"/> whose code is built on a generator's base, as its file declares it.</summary>
    private static IEnumerable<string> Generating(FileExtract extract)
    {
        var built = extract.References
            .Where(reference => reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements && GeneratorBases.Contains(LastName(reference.Name)))
            .Select(reference => reference.From)
            .ToList();

        if (built.Count == 0)
        {
            return [];
        }

        var named = extract.Nodes.ToLookup(node => node.Id);
        return built.Select(id => named[id].FirstOrDefault() is { } node ? node.Qualified.Whole() : id.Whole());
    }

    /// <summary>The name the C# implementation is known by, which writes no file of its own here.</summary>
    private const string CSharpName = "csharp";

    /// <summary>The last part of a dotted name, less its type arguments.</summary>
    private static string LastName(string written)
    {
        var bare = written.IndexOf('<', StringComparison.Ordinal) is var open and >= 0 ? written[..open] : written;
        return bare[(bare.LastIndexOf('.') + 1)..];
    }

    /// <summary>The generators no table names that the assemblies at <paramref name="paths"/> declare, each once; an analyzer that cannot be read said as one, with why (<see cref="DeclaredAt"/>).</summary>
    private IEnumerable<string> Unknowns(IEnumerable<string> paths)
        => paths.SelectMany(path => DeclaredAt(path) is var read && read.Declared is { } declared ? declared.Where(name => !Known.ContainsKey(name)) : [$"the analyzer '{Path.GetFileName(path)}', which {read.Unread}"]);

    /// <summary>
    /// The generators the assembly at <paramref name="path"/> declares (<see cref="Declared"/>), read once for each id it is told
    /// by (<see cref="CSharpAssemblyIds"/>); or, where it cannot be read, why - it is no file, no assembly, or could not be read,
    /// in the system's words: the one reading of an analyzer, whatever runs it - a package's, a pack's, an <c>Analyzer</c>, or
    /// one a build's command line names (<see cref="CSharpResolver"/>).
    /// </summary>
    /// <param name="path">The assembly's full path.</param>
    public (IReadOnlyList<string>? Declared, string? Unread) DeclaredAt(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        try
        {
            if (CSharpAssemblyIds.Of(fileSystem, path) is not { } id)
            {
                return (null, NoFile);
            }

            if (!_declared.TryGetValue(id, out var declared))
            {
                var content = Bytes(path);
                using var image = new MemoryStream(content, writable: false);

                // Kept by the id of the bytes read, which the file may have moved from since its id was told.
                _declared[CSharpAssemblyIds.Of(image)] = declared = Work.Uncounted(() => Declared(content));
            }

            return declared is null ? (null, NoAssembly) : (declared, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, $"could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>Why an analyzer whose path names no file is not read (<see cref="DeclaredAt"/>).</summary>
    public const string NoFile = "is no file";

    /// <summary>Why an analyzer whose file is no assembly - no .NET metadata, or no image - is not read (<see cref="DeclaredAt"/>).</summary>
    public const string NoAssembly = "is no assembly";

    /// <summary>The folders of the .NET installations whose targeting packs a project of <paramref name="assets"/> is built with: those its restore ran on, and the one given, else this process's own.</summary>
    private IEnumerable<string> Installations(Assets? assets)
        => (assets?.Installations ?? []).Append(installation ?? Running()).OfType<string>().Distinct(StringComparer.Ordinal);

    /// <summary>The folder of the .NET installation this process runs on, where it can be told: three above the folder its runtime library stands in.</summary>
    private static string? Running()
        => Path.GetDirectoryName(typeof(object).Assembly.Location) is { Length: > 0 } runtime && Directory.GetParent(runtime)?.Parent?.Parent is { } installation ? installation.FullName : null;

    /// <summary>
    /// The folders of the targeting packs of the .NET installation at <paramref name="at"/> a project is built with: of each pack
    /// <paramref name="targeting"/> names, each version for the version of .NET it targets - every version of every pack where
    /// it names none, as where the project's restore is not found - in order; each folder looked at once a pass
    /// (<paramref name="pass"/>), however many projects are built with the installation. A folder of packs that cannot be
    /// listed is said into <paramref name="said"/> with why: what it holds is not read.
    /// </summary>
    private static List<string> PacksOf(string at, IReadOnlyList<TargetingPack> targeting, Pass pass, SortedSet<string> said)
    {
        var packs = Path.Combine(at, "packs");
        var found = new List<string>();

        if (!Holds(packs))
        {
            return found;
        }

        foreach (var pack in targeting.Count == 0 ? pass.Inside(packs) : [.. targeting.Select(pack => Path.Combine(packs, pack.Name)).Distinct(StringComparer.Ordinal)])
        {
            if (Holds(pack))
            {
                found.AddRange(pass.Inside(pack).Where(version => targeting.Count == 0 || targeting.Any(one => Path.Combine(packs, one.Name) == pack && Targets(Path.GetFileName(version), one.Version))));
            }
        }

        found.Sort(StringComparer.Ordinal);
        return found;

        // Whether the folder is there; one that cannot be listed said.
        bool Holds(string folder)
        {
            if (pass.Holds(folder))
            {
                return true;
            }

            if (pass.Unread(folder) is { } why)
            {
                said.Add($"the targeting packs of a .NET installation it is built with, a folder of which could not be listed: {why}");
            }

            return false;
        }
    }

    /// <summary>Whether a pack's version <paramref name="version"/> is one for the version of .NET <paramref name="targeted"/> (<c>10.0</c>): that, or a release of it.</summary>
    private static bool Targets(string version, string targeted)
        => version == targeted || version.StartsWith(targeted + ".", StringComparison.Ordinal) || version.StartsWith(targeted + "-", StringComparison.Ordinal);

    /// <summary>
    /// The version of .NET the target framework <paramref name="moniker"/> names - <c>10.0</c> of <c>net10.0</c> and of
    /// <c>net10.0-windows</c> - whose targeting packs a project of it is built with; null where it names none so.
    /// </summary>
    private static string? TargetedVersion(string moniker)
    {
        var bare = moniker.Split('-')[0];
        return bare.Length > 3 && bare.StartsWith("net", StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(bare[3]) && bare.Contains('.', StringComparison.Ordinal) ? bare[3..] : null;
    }

    /// <summary>
    /// The C# analyzer assemblies of the targeting pack at <paramref name="pack"/> (<see cref="IsAnalyzer"/>), in order, found
    /// through <paramref name="pass"/>: each folder below its <c>analyzers</c> listed by it once - one of another language's
    /// never walked, as none of its files is one - so a project's key holds every folder they are found in by its listing
    /// (<see cref="Key"/>). Null where one cannot be listed, why given (<paramref name="unlisted"/>): what it holds is in doubt,
    /// never taken for none. None where it has no <c>analyzers</c>. A step a folder and a name each holds.
    /// </summary>
    private static IReadOnlyList<string>? AnalyzersOf(string pack, Pass pass, out string? unlisted)
    {
        var analyzers = Path.Combine(pack, "analyzers");
        var found = new List<string>();
        var folders = new Stack<string>([analyzers]);
        unlisted = null;

        while (folders.TryPop(out var folder))
        {
            Work.Step();

            if (pass.Unread(folder) is { } why)
            {
                unlisted = why;
                return null;
            }

            found.AddRange(Work.Each(pass.FilesIn(folder)).Where(path => IsAnalyzer(PathContainment.Forward(Path.GetRelativePath(analyzers, path)))));

            foreach (var below in Work.Each(pass.Inside(folder)).Where(below => !OfAnotherLanguage(Path.GetFileName(below))))
            {
                folders.Push(below);
            }
        }

        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>Whether <paramref name="relative"/>, a file's path below a package's or a pack's <c>analyzers</c>, is a C# analyzer's assembly: none of its folders another language's (<see cref="OfAnotherLanguage"/>).</summary>
    private static bool IsAnalyzer(string relative)
        => relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            && !relative.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase)
            && !relative.Split('/').SkipLast(1).Any(OfAnotherLanguage);

    /// <summary>Whether a folder below a package's or a pack's <c>analyzers</c> named <paramref name="name"/> holds another language's analyzers.</summary>
    private static bool OfAnotherLanguage(string name) => OtherLanguages.Contains(name);

    /// <summary>
    /// The assets the restore of the project at <paramref name="project"/> wrote, where no build of it named them, read: under
    /// <paramref name="root"/>, in its folder's <c>obj</c>, else in <c>obj/&lt;its name&gt;</c> of a folder in its folder or one
    /// above it - an artifacts layout's - the first that says it is that project's restore; null where none is. The folders
    /// each folder holds are listed once a pass (<paramref name="pass"/>), however many projects look in it.
    /// </summary>
    private Assets? AssetsOf(string root, string project, Pass pass)
    {
        var name = Path.GetFileNameWithoutExtension(project);
        var file = Absolute(root, project);
        var folder = Path.GetDirectoryName(file)!;
        var candidates = new List<string> { Path.Combine(folder, "obj", "project.assets.json") };

        for (var at = folder; at is not null && IsWithin(root, at); at = Path.GetDirectoryName(at))
        {
            candidates.AddRange(pass.Inside(at).Select(inner => Path.Combine(inner, "obj", name, "project.assets.json")));
        }

        foreach (var candidate in candidates.Where(fileSystem.IsFileOrUnlooked))
        {
            if (ReadAssets(candidate) is { } assets && string.Equals(Path.GetFullPath(assets.Project), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            {
                return assets;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="folder"/> is <paramref name="root"/> or below it.</summary>
    private static bool IsWithin(string root, string folder)
    {
        var relative = Path.GetRelativePath(root, folder);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }

    /// <summary>The absolute path of <paramref name="path"/>, relative to <paramref name="root"/> with forward separators.</summary>
    private static string Absolute(string root, string path) => Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// The assets at <paramref name="path"/>, read once for each content (<see cref="CSharpAssemblyIds.ContentOf"/>), whatever
    /// its size and write time - not read at all where <paramref name="content"/>, the id of the content a key told, is one read
    /// before; null where they are not there, cannot be read, or are none a restore writes.
    /// </summary>
    private Assets? ReadAssets(string path, string? content = null)
    {
        if (content is not null && _restored.TryGetValue((path, content), out var known))
        {
            return known;
        }

        try
        {
            if (!fileSystem.IsFileOrUnlooked(path))
            {
                return null;
            }

            var bytes = Bytes(path);
            var read = (path, "content:" + FileContentHash.Of(bytes));
            return _restored.TryGetValue(read, out var held) ? held : _restored[read] = Parse(bytes);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The bytes of the file at <paramref name="path"/>, read whole.</summary>
    private byte[] Bytes(string path)
    {
        using var stream = fileSystem.OpenRead(path);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>
    /// What the assets <paramref name="content"/> holds say of generators: the project they are of; the packages they hold, by
    /// id; each package's C# analyzer assemblies and the folders its restore may have put them in; the .NET installations the
    /// restore ran on; and the folders the targeting packs it downloaded may stand in. Of the assets alone, nothing read of the
    /// disk, so it is kept by their content: which of those folders are there is read at each pass. Null where they are no
    /// restore's assets.
    /// </summary>
    private static Assets? Parse(byte[] content)
    {
        try
        {
            using var stream = new MemoryStream(content, writable: false);
            using var document = JsonDepth.ParseDocument(stream);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("project", out var projectSection) || projectSection.ValueKind != JsonValueKind.Object
                || !projectSection.TryGetProperty("restore", out var restore) || restore.ValueKind != JsonValueKind.Object
                || !restore.TryGetProperty("projectPath", out var projectPath) || projectPath.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var folders = new List<string>();

            if (restore.TryGetProperty("packagesPath", out var packagesPath) && packagesPath.ValueKind == JsonValueKind.String)
            {
                folders.Add(packagesPath.GetString()!);
            }

            if (root.TryGetProperty("packageFolders", out var packageFolders) && packageFolders.ValueKind == JsonValueKind.Object)
            {
                folders.AddRange(packageFolders.EnumerateObject().Select(folder => folder.Name));
            }

            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var analyzers = new List<PackageAnalyzers>();

            if (root.TryGetProperty("libraries", out var librarySection) && librarySection.ValueKind == JsonValueKind.Object)
            {
                foreach (var library in librarySection.EnumerateObject())
                {
                    Work.Step();

                    var id = library.Name.Split('/')[0];
                    libraries.Add(id);

                    if (library.Value.ValueKind != JsonValueKind.Object
                        || !library.Value.TryGetProperty("type", out var type) || type.GetString() != "package"
                        || !library.Value.TryGetProperty("path", out var at) || at.ValueKind != JsonValueKind.String
                        || !library.Value.TryGetProperty("files", out var listed) || listed.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    var files = listed.EnumerateArray().Where(file => file.ValueKind == JsonValueKind.String).Select(file => file.GetString()!)
                        .Where(file => file.StartsWith("analyzers/", StringComparison.OrdinalIgnoreCase) && IsAnalyzer(file["analyzers/".Length..])).ToList();

                    if (files.Count == 0)
                    {
                        continue;
                    }

                    // Where the package stands is a fact of now, never of the assets: each folder it may stand in is kept, and
                    // the one there is looked for at each pass (Unknown).
                    analyzers.Add(new PackageAnalyzers(library.Name, [.. folders.Select(one => Path.Combine(one, at.GetString()!.Replace('/', Path.DirectorySeparatorChar)))], files));
                }
            }

            var installations = new SortedSet<string>(StringComparer.Ordinal);
            var packs = new SortedSet<string>(StringComparer.Ordinal);
            var targeting = new List<TargetingPack>();

            if (projectSection.TryGetProperty("frameworks", out var frameworks) && frameworks.ValueKind == JsonValueKind.Object)
            {
                foreach (var framework in frameworks.EnumerateObject().Where(framework => framework.Value.ValueKind == JsonValueKind.Object))
                {
                    // The graph of runtime identifiers stands in the SDK's folder, two below the installation's.
                    if (framework.Value.TryGetProperty("runtimeIdentifierGraphPath", out var graph) && graph.ValueKind == JsonValueKind.String
                        && Directory.GetParent(graph.GetString()!)?.Parent?.Parent is { } sdkRoot)
                    {
                        installations.Add(sdkRoot.FullName);
                    }

                    // Each framework it references is built against that framework's targeting pack, of the version of .NET it targets.
                    if (TargetedVersion(framework.Name) is { } targeted
                        && framework.Value.TryGetProperty("frameworkReferences", out var references) && references.ValueKind == JsonValueKind.Object)
                    {
                        targeting.AddRange(references.EnumerateObject().Select(reference => new TargetingPack($"{reference.Name}.Ref", targeted)));
                    }

                    // A targeting pack the restore downloaded stands among the packages, by its lower-cased id and its version.
                    if (framework.Value.TryGetProperty("downloadDependencies", out var downloads) && downloads.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var download in downloads.EnumerateArray().Where(download => download.ValueKind == JsonValueKind.Object))
                        {
                            if (download.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String
                                && download.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String)
                            {
                                var exact = version.GetString()!.Trim('[', ']', '(', ')', ' ').Split(',')[0];
                                packs.UnionWith(folders.Select(one => Path.Combine(one, named.GetString()!.ToLowerInvariant(), exact)));
                            }
                        }
                    }
                }
            }

            return new Assets(projectPath.GetString()!, libraries, analyzers, [.. installations], [.. packs]) { Targeting = targeting };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException || KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="file"/> is a C# project's file (<see cref="CSharpResolver.IsProject"/>) that reads as one, whose build may run generators.</summary>
    internal static bool IsProject(CodeGraphFile file)
        => CSharpResolver.IsProject(file.Path) && file.Extract is { } extract && extract.Nodes.Any(node => node.Kind == CodeNodeKinds.Project);

    /// <summary>Whether what <paramref name="file"/> holds is any of what a telling reads of a file: that it is a project, the analyzers it shares, the types it builds on a generator's base.</summary>
    internal static bool Tells(CodeGraphFile file) => IsProject(file) || SharedBy(file).Count > 0 || BuiltBy(file).Count > 0;

    /// <summary>The analyzers <paramref name="file"/>, which projects may import, names.</summary>
    private static IReadOnlyList<ExtractAnalyzer> SharedBy(CodeGraphFile? file) => file?.Extract?.Analyzers is { Count: > 0 } held ? held : [];

    /// <summary>The types of <paramref name="file"/>, a C# file, whose code is built on a generator's base.</summary>
    private static IReadOnlyList<string> BuiltBy(CodeGraphFile? file) => file is { Language: CSharpName, Extract: { } extract } ? [.. Generating(extract)] : [];

    /// <summary>The name of the attribute <paramref name="attribute"/> is, by its type's full name: one its assembly references, or one of its own.</summary>
    private static string? AttributeName(MetadataReader metadata, CustomAttribute attribute)
    {
        EntityHandle type;

        switch (attribute.Constructor.Kind)
        {
            case HandleKind.MemberReference:
                type = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                break;

            case HandleKind.MethodDefinition:
                type = metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();
                break;

            default:
                return null;
        }

        return type.Kind switch
        {
            HandleKind.TypeReference when metadata.GetTypeReference((TypeReferenceHandle)type) is var reference
                => Joined(metadata.GetString(reference.Namespace), metadata.GetString(reference.Name)),
            HandleKind.TypeDefinition => FullName(metadata, (TypeDefinitionHandle)type),
            _ => null,
        };
    }

    /// <summary>The full name of the type <paramref name="handle"/>: its namespace and its name, a nested one's after those of the types it is in and a <c>+</c>, walked out on a loop.</summary>
    private static string FullName(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);
        var name = metadata.GetString(type.Name);

        while (type.GetDeclaringType() is { IsNil: false } outer)
        {
            type = metadata.GetTypeDefinition(outer);
            name = $"{metadata.GetString(type.Name)}+{name}";
        }

        return Joined(metadata.GetString(type.Namespace), name);
    }

    /// <summary>A name in a namespace, as a full name writes it.</summary>
    private static string Joined(string space, string name) => space.Length == 0 ? name : $"{space}.{name}";

    /// <summary>What a restore's assets say of generators (<see cref="Parse"/>).</summary>
    /// <param name="Project">The project file they are of, as the restore wrote it.</param>
    /// <param name="Libraries">The ids of what they hold, each once.</param>
    /// <param name="Analyzers">Each package with C# analyzers, with the folders it may stand in and its assemblies in it.</param>
    /// <param name="Installations">The .NET installations the restore ran on.</param>
    /// <param name="Packs">The folders the targeting packs it downloaded may stand in.</param>
    private sealed record Assets(string Project, IReadOnlySet<string> Libraries, IReadOnlyList<PackageAnalyzers> Analyzers, IReadOnlyList<string> Installations, IReadOnlyList<string> Packs)
    {
        /// <summary>The targeting packs its project is built against: of each framework it references, for each version of .NET it targets.</summary>
        public IReadOnlyList<TargetingPack> Targeting { get; init; } = [];
    }

    /// <summary>A targeting pack a project is built against: by its name (<c>Microsoft.NETCore.App.Ref</c>), and the version of .NET it is for (<c>10.0</c>).</summary>
    private sealed record TargetingPack(string Name, string Version);

    /// <summary>A package's C# analyzer assemblies, and where its restore may have put them: the first of its folders there holds them.</summary>
    /// <param name="Name">The package, by its id and version as its restore names it.</param>
    /// <param name="Folders">Each folder it may stand in, in the order its restore's folders are named.</param>
    /// <param name="Files">Its assemblies, by their paths in its folder, as its restore writes them.</param>
    private sealed record PackageAnalyzers(string Name, IReadOnlyList<string> Folders, IReadOnlyList<string> Files);

    /// <summary>
    /// What one pass over a tree's projects reads of the folders packages, packs and restores stand in, each once however many
    /// projects ask: whether a folder is there, and the folders it holds - facts of now, never kept past the pass - each read by
    /// its listing (<paramref name="probe"/>: <see cref="CSharpProbes.State"/> of its <c>*</c>); one that cannot be listed holds
    /// none, and why is kept (<see cref="Unread"/>), so what asks it says it rather than take it for none. Where a project's key
    /// is made (<see cref="Key"/>), each listing and the id of each analyzer it names (<see cref="Assembly"/>) are appended to
    /// <paramref name="key"/> as read, so the key holds what telling reads.
    /// </summary>
    private sealed class Pass(Func<string, (string? State, string? Unread)> probe, StringBuilder? key = null, Func<string, (string? Id, string? Unread)>? assembly = null)
    {
        private readonly Dictionary<string, (IReadOnlyList<string> Folders, IReadOnlyList<string> Files)?> _listed = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _unread = new(StringComparer.Ordinal);

        /// <summary>Whether the folder at <paramref name="folder"/> is there now, looked at once a pass.</summary>
        public bool Holds(string folder) => Listed(folder) is not null;

        /// <summary>Why the folder at <paramref name="folder"/> could not be listed, looked at once a pass; null where it was, or is not there.</summary>
        public string? Unread(string folder) => Listed(folder) is null ? _unread.GetValueOrDefault(folder) : null;

        /// <summary>The folders the folder at <paramref name="folder"/> holds, in order - none where it is not there - listed once a pass.</summary>
        public IReadOnlyList<string> Inside(string folder) => Listed(folder)?.Folders ?? [];

        /// <summary>The files the folder at <paramref name="folder"/> holds, in order - none where it is not there - listed once a pass.</summary>
        public IReadOnlyList<string> FilesIn(string folder) => Listed(folder)?.Files ?? [];

        /// <summary>The analyzer at <paramref name="path"/>, its id appended to the key where one is made.</summary>
        public string Assembly(string path)
        {
            if (key is not null && assembly is not null)
            {
                var (id, unread) = assembly(path);
                key.Append("generators-assembly\0").Append(path).Append('\0').Append(unread is null ? id ?? "absent" : "unread").Append('\n');
            }

            return path;
        }

        /// <summary>The folders and the files the folder at <paramref name="folder"/> holds, each in order; null where it is not there or cannot be listed.</summary>
        private (IReadOnlyList<string> Folders, IReadOnlyList<string> Files)? Listed(string folder)
        {
            if (_listed.TryGetValue(folder, out var known))
            {
                return known;
            }

            Work.Step();
            var (state, unread) = probe(Path.Combine(folder, "*"));
            key?.Append("generators\0").Append(folder).Append('\0').Append(state ?? "unread").Append('\n');

            if (state is null)
            {
                _unread[folder] = unread ?? "it cannot be told";
            }

            if (state is null || !state.StartsWith(CSharpProbes.Listed, StringComparison.Ordinal))
            {
                return _listed[folder] = null;
            }

            var names = state[CSharpProbes.Listed.Length..].Split('\0', StringSplitOptions.RemoveEmptyEntries);
            return _listed[folder] = (
                [.. names.Where(name => name.EndsWith('/')).Select(name => Path.Combine(folder, name[..^1])).Order(StringComparer.Ordinal)],
                [.. names.Where(name => !name.EndsWith('/')).Select(name => Path.Combine(folder, name)).Order(StringComparer.Ordinal)]);
        }
    }
}

/// <summary>A generator of .NET's own, as the one table says it (<see cref="CSharpGenerators.Known"/>).</summary>
/// <param name="Name">The full name of its <c>[Generator]</c> type.</param>
/// <param name="Writes">What it writes, as its documentation says.</param>
/// <param name="Marks">
/// The attributes it keys on, by their class's full metadata name, as it finds them (<see cref="CSharpGenerators.MarkNames"/>;
/// as written last, <see cref="CSharpGenerators.Marks"/>): a partial type, or one with a partial member, marked so is one it
/// writes a part of; none where it writes no part of the repository's types.
/// </param>
/// <param name="Documentation">Where its documentation says so.</param>
public sealed record CSharpGenerator(string Name, string Writes, IReadOnlyList<string> Marks, string Documentation);

/// <summary>
/// What the C# resolver's last telling of a tree's generators answered (<see cref="CSharpGenerators.Of"/>): each file it gave
/// otherwise than handed, and what the next telling tells per change by - the tree's projects; what each file projects import
/// takes in that may run a generator; the types of each C# file built on a generator's base; which project, or which file
/// projects import, names each path and each analyzer project's folder; and what it was made from - the record each project
/// whose telling reads outside the tree was told by, and the position of the records it was made at - so the next telling
/// tells again each project whose record moved since this one (<see cref="MovedSince"/>), whoever moved it and whatever
/// telling followed that was not kept. Each kept in a map that shares what a change leaves with the telling it was made
/// from, never a copy.
/// </summary>
public sealed class CSharpGeneratorsTold : CodeGraphGenerated
{
    private CSharpGeneratorsTold(
        IReadOnlyDictionary<string, CodeGraphFile> given,
        ImmutableHashSet<string> projects,
        ImmutableDictionary<string, IReadOnlyList<ExtractAnalyzer>> shared,
        ImmutableDictionary<string, IReadOnlyList<string>> builders,
        ImmutableDictionary<string, ImmutableHashSet<string>> byPath,
        ImmutableDictionary<string, ImmutableHashSet<string>> byFolder,
        ImmutableDictionary<string, (IReadOnlyList<string> Paths, IReadOnlyList<string> Folders)> names,
        ImmutableDictionary<string, string> read,
        ImmutableHashSet<string> unkeyed,
        long at)
        : base(given)
    {
        Projects = projects;
        Shared = shared;
        Builders = builders;
        ByPath = byPath;
        ByFolder = byFolder;
        Names = names;
        Read = read;
        Unkeyed = unkeyed;
        At = at;
    }

    /// <summary>What no telling answered: every project is told.</summary>
    internal static CSharpGeneratorsTold Empty { get; } = new(
        new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal),
        ImmutableHashSet.Create<string>(StringComparer.Ordinal),
        ImmutableDictionary.Create<string, IReadOnlyList<ExtractAnalyzer>>(StringComparer.Ordinal),
        ImmutableDictionary.Create<string, IReadOnlyList<string>>(StringComparer.Ordinal),
        ImmutableDictionary.Create<string, ImmutableHashSet<string>>(StringComparer.Ordinal),
        ImmutableDictionary.Create<string, ImmutableHashSet<string>>(StringComparer.Ordinal),
        ImmutableDictionary.Create<string, (IReadOnlyList<string>, IReadOnlyList<string>)>(StringComparer.Ordinal),
        ImmutableDictionary.Create<string, string>(StringComparer.Ordinal),
        ImmutableHashSet.Create<string>(StringComparer.Ordinal),
        0);

    /// <summary>
    /// What the record of each project told whose telling reads outside the tree - it takes in .NET's own or packages - was
    /// made of as it was told (<see cref="CSharpProjectRecord.Inputs"/>), by the project: which keys what its telling read,
    /// so a record made of other since tells it again (<see cref="MovedSince"/>).
    /// </summary>
    internal ImmutableDictionary<string, string> Read { get; }

    /// <summary>
    /// Each project told whose telling reads outside the tree with no record: no key holds what it read, so it is told again
    /// at each telling.
    /// </summary>
    internal ImmutableHashSet<string> Unkeyed { get; }

    /// <summary>The position it was made at among the records of its place the resolver sees move: each record seen to move after it moved since it.</summary>
    internal long At { get; }

    /// <summary>
    /// The projects to tell again since this telling, by their paths: each of <paramref name="since"/> - the projects whose
    /// record was seen to move since it was made (<see cref="At"/>) - whose telling read outside the tree by a record other
    /// than the one <paramref name="recordOf"/> gives now, and each told by no record (<see cref="Unkeyed"/>). A step each.
    /// </summary>
    /// <param name="since">The projects whose record was seen to move since it was made.</param>
    /// <param name="recordOf">What a project's record is made of now; null where it has none.</param>
    internal IReadOnlyCollection<string> MovedSince(IEnumerable<string> since, Func<string, string?> recordOf)
    {
        ArgumentNullException.ThrowIfNull(since);
        ArgumentNullException.ThrowIfNull(recordOf);

        var moved = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var project in since)
        {
            Work.Step();

            if (Read.TryGetValue(project, out var by) && by != recordOf(project))
            {
                moved.Add(project);
            }
        }

        foreach (var project in Unkeyed)
        {
            Work.Step();
            moved.Add(project);
        }

        return moved;
    }

    /// <summary>The tree's projects, by their paths.</summary>
    internal ImmutableHashSet<string> Projects { get; }

    /// <summary>What each file projects import that takes in any takes in that may run a generator, by its path.</summary>
    internal ImmutableDictionary<string, IReadOnlyList<ExtractAnalyzer>> Shared { get; }

    /// <summary>The full name of each type of a C# file built on a generator's base, by the file's path: one with none is not here.</summary>
    internal ImmutableDictionary<string, IReadOnlyList<string>> Builders { get; }

    /// <summary>The projects and the files projects import whose <c>Analyzer</c> or analyzer project names a path, by the path.</summary>
    internal ImmutableDictionary<string, ImmutableHashSet<string>> ByPath { get; }

    /// <summary>The projects and the files projects import whose analyzer project stands in a folder, by the folder.</summary>
    internal ImmutableDictionary<string, ImmutableHashSet<string>> ByFolder { get; }

    /// <summary>What each project and each file projects import names (<see cref="ByPath"/>, <see cref="ByFolder"/>), by its path.</summary>
    internal ImmutableDictionary<string, (IReadOnlyList<string> Paths, IReadOnlyList<string> Folders)> Names { get; }

    /// <summary>A telling made from this one, each map changed in place of a copy.</summary>
    internal Editing Edit() => new(this);

    /// <summary>A telling being made from one before (<see cref="Edit"/>).</summary>
    internal sealed class Editing(CSharpGeneratorsTold from)
    {
        private readonly ImmutableDictionary<string, (IReadOnlyList<string> Paths, IReadOnlyList<string> Folders)>.Builder _names = from.Names.ToBuilder();

        public ImmutableHashSet<string>.Builder Projects { get; } = from.Projects.ToBuilder();

        public ImmutableDictionary<string, IReadOnlyList<ExtractAnalyzer>>.Builder Shared { get; } = from.Shared.ToBuilder();

        public ImmutableDictionary<string, IReadOnlyList<string>>.Builder Builders { get; } = from.Builders.ToBuilder();

        public ImmutableDictionary<string, ImmutableHashSet<string>>.Builder ByPath { get; } = from.ByPath.ToBuilder();

        public ImmutableDictionary<string, ImmutableHashSet<string>>.Builder ByFolder { get; } = from.ByFolder.ToBuilder();

        private readonly ImmutableDictionary<string, string>.Builder _read = from.Read.ToBuilder();

        private readonly ImmutableHashSet<string>.Builder _unkeyed = from.Unkeyed.ToBuilder();

        /// <summary>
        /// What <paramref name="project"/> was told from: where its telling read outside the tree (<paramref name="outside"/>),
        /// the record it was read by - none where it has none (<see cref="Unkeyed"/>); nothing kept where it read none.
        /// </summary>
        public void MadeFrom(string project, bool outside, string? record)
        {
            _read.Remove(project);
            _unkeyed.Remove(project);

            if (!outside)
            {
                return;
            }

            if (record is null)
            {
                _unkeyed.Add(project);
            }
            else
            {
                _read[project] = record;
            }
        }

        /// <summary>What the file at <paramref name="path"/> takes in that may run a generator, as a file projects import: none takes it out.</summary>
        public void Share(string path, IReadOnlyList<ExtractAnalyzer> analyzers)
        {
            if (analyzers.Count > 0)
            {
                Shared[path] = analyzers;
            }
            else
            {
                Shared.Remove(path);
            }
        }

        /// <summary>The types of the C# file at <paramref name="path"/> built on a generator's base: none takes it out.</summary>
        public void Build(string path, IReadOnlyList<string> types)
        {
            if (types.Count > 0)
            {
                Builders[path] = types;
            }
            else
            {
                Builders.Remove(path);
            }
        }

        /// <summary>What the file at <paramref name="namer"/> names now, in place of what it named.</summary>
        public void Rename(string namer, (IReadOnlyList<string> Paths, IReadOnlyList<string> Folders) names)
        {
            if (_names.TryGetValue(namer, out var was))
            {
                Change(ByPath, was.Paths, namer, add: false);
                Change(ByFolder, was.Folders, namer, add: false);
                _names.Remove(namer);
            }

            if (names.Paths.Count > 0 || names.Folders.Count > 0)
            {
                Change(ByPath, names.Paths, namer, add: true);
                Change(ByFolder, names.Folders, namer, add: true);
                _names[namer] = names;
            }
        }

        /// <summary>The telling made, giving <paramref name="given"/>, at the records' <paramref name="position"/>.</summary>
        public CSharpGeneratorsTold Made(IReadOnlyDictionary<string, CodeGraphFile> given, long position)
            => new(given, Projects.ToImmutable(), Shared.ToImmutable(), Builders.ToImmutable(), ByPath.ToImmutable(), ByFolder.ToImmutable(), _names.ToImmutable(), _read.ToImmutable(), _unkeyed.ToImmutable(), position);

        private static void Change(ImmutableDictionary<string, ImmutableHashSet<string>>.Builder map, IReadOnlyList<string> keys, string namer, bool add)
        {
            foreach (var key in keys)
            {
                Work.Step();

                var namers = map.GetValueOrDefault(key) ?? ImmutableHashSet.Create<string>(StringComparer.Ordinal);
                namers = add ? namers.Add(namer) : namers.Remove(namer);

                if (namers.Count > 0)
                {
                    map[key] = namers;
                }
                else
                {
                    map.Remove(key);
                }
            }
        }
    }
}
