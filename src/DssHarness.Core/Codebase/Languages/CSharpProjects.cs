using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Agents;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a C# project is compiled from, as its build tool says: for each target framework, the compiler command line its build
/// gives the compiler - the sources, the references, the options, the generators - asked of <c>dotnet msbuild</c> as an IDE's
/// design-time build asks it (<see cref="AskAsync"/>), never made again by hand; and the sources its generators write, from
/// the build's own compiler run over that command line in a child, emitted to a place of the graph's and read as files
/// (<see cref="GenerateAsync"/>). No code of the repository - its build's tasks, its generators - runs in this process, and
/// each child is started without a secret-shaped name of the tool's environment (<see cref="AgentChildEnvironment.WithoutSecrets"/>).
/// A project the build tool cannot say this of is said, with the build tool's own words - one whose restore has not run as
/// <see cref="NotRestored"/>, which the resolver's preparation restores before it is asked (<see cref="CSharpPreparation"/>).
/// </summary>
/// <param name="runner">Starts the build tool and the compiler.</param>
/// <param name="fileSystem">Reads whether a project's restore ran, writes the compiler's response file and reads what its generators wrote.</param>
/// <param name="system">The system this machine is, which its build tool runs on, as the platform seam says it (<see cref="Responded"/>).</param>
/// <param name="own">The names of the tool's environment, which a child would otherwise inherit; the process's own where none are given.</param>
/// <param name="registry">What the registry holds of its views, its key and its value's name, which a project's evaluation may read (<see cref="CSharpListingProbes.Expand"/>); the machine's where none is given (<see cref="PlatformRegistry.Value"/>).</param>
public sealed class CSharpProjects(IProcessRunner runner, IFileSystem fileSystem, PlatformId system, IEnumerable<string>? own = null, Func<string, string, string, RegistryRead>? registry = null)
{
    /// <summary>The program that is the build tool, and starts the build's compiler.</summary>
    public const string Dotnet = "dotnet";

    /// <summary>What a project whose restore has not run is said to be, before the build tool's own words.</summary>
    public const string NotRestored = "not restored";

    /// <summary>The settings every child of C#'s toolchain runs with: no build server kept after it, nothing told of it, nothing done in the user's account at an SDK's first command (<see cref="DotnetFirstRun"/>), and what it says in English, whatever language the machine names for .NET's commands: what it says is kept as why, and read by whoever reads the tree.</summary>
    public static IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>(DotnetFirstRun.Settings, StringComparer.Ordinal)
    {
        ["MSBUILDDISABLENODEREUSE"] = "1",
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        [CSharpCompilers.UiLanguage] = "en",
        ["VSLANG"] = "1033",
        ["PreferredUILang"] = "en",
    };

    /// <summary>The folder under a build's place the compiler writes what the generators make to.</summary>
    public const string GeneratedFolder = "generated";

    /// <summary>The folder of a build's place what a run of its generators wrote is copied to, until it is put whole in <see cref="GeneratedFolder"/>.</summary>
    public const string TakingFolder = "taking";

    /// <summary>The variables <c>dotnet msbuild</c> starts the build tool with, which an evaluation reads as properties: each told by one, never guessed, and given where the tool is started without it (<see cref="ItemTypesAsync"/>).</summary>
    private static readonly string[] GivenByDotnet = ["MSBuildExtensionsPath", "MSBuildSDKsPath", "DOTNET_HOST_PATH", "MSBuildLoadMicrosoftTargetsReadOnly", "MSBUILDFAILONDRIVEENUMERATINGWILDCARD"];

    /// <summary>The properties of a project read before its compiler command line is asked.</summary>
    private static readonly string[] Evaluated = ["Language", "TargetFramework", "TargetFrameworks", "ProjectAssetsFile", "MSBuildProjectExtensionsPath", ToolsFolder, .. GivenByDotnet, "NetCoreRoot", "RoslynTargetsPath"];

    /// <summary>The property MSBuild names its own folder by: the SDK's.</summary>
    private const string ToolsFolder = "MSBuildToolsPath";

    /// <summary>
    /// The item types every design-time build is asked for on its command line, whatever its preprocessed project lists
    /// (<see cref="CSharpItemTypes"/>): its compiler command line, the references it resolved and what it copies of them,
    /// each read by its own rule (<see cref="CSharpBuild.Arguments"/>, <see cref="CSharpBuild.References"/>,
    /// <see cref="CSharpBuild.Copies"/>), never as files its items name (<see cref="CSharpBuild.ItemFiles"/>). Every other
    /// type is asked by a response file.
    /// </summary>
    public static IReadOnlyList<string> AskedItems { get; } = ["CscCommandLineArgs", "ReferencePathWithRefAssemblies", "ReferenceCopyLocalPaths"];

    /// <summary>The metadata of a resource that has a class made of it.</summary>
    private const string StronglyTyped = "StronglyTypedLanguage";

    /// <summary>
    /// The targets a design-time build of a project whose build makes classes of its resources runs before <c>Compile</c>, which runs none that makes one: what names each resource and what makes it, never
    /// what a repository hangs beside them (<c>BeforeResGen</c>) or before its build (<c>BeforeBuild</c>, a pre-build event) - a sync runs no program of a repository's its compile does not need.
    /// </summary>
    private static readonly string[] ResourceTargets = ["PrepareResourceNames", "CoreResGen"];

    /// <summary>
    /// The properties that name a folder a build writes to (<see cref="CSharpBuild.OutputFolders"/>) beside its <c>OutDir</c>:
    /// its outputs' and its intermediate files' - each framework's and their bases - and what its restore writes.
    /// </summary>
    public static IReadOnlyList<string> OutputProperties { get; } = ["BaseOutputPath", "BaseIntermediateOutputPath", "IntermediateOutputPath", "MSBuildProjectExtensionsPath"];

    /// <summary>
    /// The properties that say where a build of a framework writes, asked of its evaluation (<see cref="CSharpItemTypes.Written"/>):
    /// its assembly and its reference assembly (<see cref="CSharpBuild.Outputs"/>), its output folder and whether it is a
    /// common one (<see cref="CSharpBuild.Copies"/>), the folders it writes to (<see cref="OutputProperties"/>), and its
    /// documentation file (<see cref="DocumentationProperty"/>), which the design-time build is given a file of the graph's for.
    /// </summary>
    public static IReadOnlyList<string> WrittenProperties { get; } = ["TargetPath", "TargetRefPath", "OutDir", "UseCommonOutputDirectory", .. OutputProperties, DocumentationProperty];

    /// <summary>
    /// The global property the design-time build is given its own intermediate folder by, a folder of the graph's
    /// (<see cref="AskAsync"/>): what the targets of its <c>Compile</c> write through it - the folder itself, the assembly's
    /// attributes, its global usings, its analyzer configuration, the caches of its references and its inputs, the folders of
    /// its reference assemblies - written there, never in the tree; the restore's outputs, which its
    /// <c>MSBuildProjectExtensionsPath</c> names, read where the restore put them.
    /// </summary>
    public const string IntermediateProperty = "IntermediateOutputPath";

    /// <summary>
    /// The global property the design-time build is given its own output folder by, a folder of the graph's below its
    /// intermediate one (<see cref="AskAsync"/>): MSBuild's <c>PrepareForBuild</c>, which its <c>Compile</c> reaches through
    /// <c>ResolveAssemblyReferences</c>, makes it (<c>MakeDir</c> of <c>$(OutDir)</c>, and of <c>$(OutDir)ref</c> where the
    /// reference assembly is written there), never in the tree. Nothing it builds is written there: its compiler is not run.
    /// </summary>
    public const string OutputProperty = "OutDir";

    /// <summary>
    /// The global property the design-time build is given a documentation file of the graph's by, where its evaluation names
    /// one (<see cref="AskAsync"/>): <c>PrepareForBuild</c> makes the folder of the file it names (<c>MakeDir</c> of
    /// <c>@(DocFileItem->'%(RelativeDir)')</c>, its one item <c>$(DocumentationFile)</c>), never in the tree; its compiler
    /// command line still names one (<c>/doc:</c>), so its compilation reads documentation comments as its build does.
    /// </summary>
    public const string DocumentationProperty = "DocumentationFile";

    /// <summary>
    /// The property MSBuild's common targets read the global properties to take off each project a build's project references
    /// name (<c>Microsoft.Common.CurrentVersion.targets</c>: the <c>RemoveProperties</c> of each <c>MSBuild</c> task they run
    /// on a reference - <c>GetTargetFrameworks</c>, <c>GetTargetPath</c> among them - straight after the reference's own
    /// <c>GlobalPropertiesToRemove</c>): the design-time build's own places (<see cref="Placed"/>) given there,
    /// after what its build tool's response files give there, each after a <c>;</c>, so each project
    /// it references is evaluated as its own build evaluates it,
    /// and its assembly and its reference assembly - and an analyzer a project of the tree builds - named where that build
    /// writes them, never under the folder of the project that references it, where two references of one name would meet.
    /// </summary>
    public const string KeptFromReferences = "_GlobalPropertiesToRemoveFromProjectReferences";

    /// <summary>
    /// The properties a design-time build of a framework is given beside it - a design-time build, its compiler not run, its
    /// command line given, no referenced project built - and its preprocessed project too (<see cref="ItemTypesAsync"/>), so
    /// what that lists is what the build imports. Each spelt as a property a run gives of its own (<see cref="MSBuildResponseFiles.Set"/>).
    /// </summary>
    public static IReadOnlyList<string> DesignProperties { get; } = [.. new[] { "DesignTimeBuild", "SkipCompilerExecution", "ProvideCommandLineArgs" }.Select(name => MSBuildResponseFiles.Set(name, "true")), MSBuildResponseFiles.Set("BuildProjectReferences", "false")];

    /// <summary>
    /// The options of a compiler command line the run for the generators leaves out of its response file: those that say where
    /// it writes, which the run writes to a place of its own instead; <c>/reportanalyzer</c>, a report of the analyzers it skips;
    /// and <c>/noconfig</c>, which the compiler reads only on its command line - in a response file it is ignored, and the
    /// compiler's own default response file read - so the run gives it there. The documentation file is no such one: it is
    /// written to the run's place (<see cref="Documentation"/>).
    /// </summary>
    private static readonly string[] Writes = ["/out:", "/refout:", "/refonly", "/errorlog:", "/pdb:", "/generatedfilesout:", "/noconfig", "/reportanalyzer"];

    /// <summary>
    /// What has the run for the generators write its metadata alone: the generators run and what they write is compiled as
    /// before, and no body is, which no answer here reads - an error in one the binding says. A module's compiler refuses it.
    /// </summary>
    private const string MetadataAlone = "/refonly";

    /// <summary>The option that names an analyzer's assembly, as the build's targets write it.</summary>
    private const string Analyzer = "/analyzer:";

    /// <summary>The option that has a build write a module, no assembly.</summary>
    private const string Module = "/target:module";

    /// <summary>
    /// The option that names the build's documentation file, which the run for the generators gives a file of its own place in
    /// its stead, never leaves out: it also says the compiler reads documentation comments (Roslyn's
    /// <c>CSharpCommandLineParser</c>: <c>DocumentationMode.Diagnose</c> where it is given, <c>None</c> where not), so a generator
    /// reads a symbol's comment (<c>GetDocumentationCommentXml</c>) in the run as it does in the build.
    /// </summary>
    private const string Documentation = "/doc:";

    /// <summary>
    /// The ids of what the compiler says where a generator of its run failed or was not run, as Roslyn's <c>ErrorCode</c> names
    /// them: <c>WRN_GeneratorFailedDuringInitialization</c> (CS8784) and <c>WRN_GeneratorFailedDuringGeneration</c> (CS8785) - a
    /// generator that threw, which writes nothing - and those of an analyzer assembly it took no generator of:
    /// <c>WRN_AnalyzerCannotBeCreated</c> (CS8032), <c>WRN_UnableToLoadAnalyzer</c> (CS8034),
    /// <c>INF_UnableToLoadSomeTypesInAnalyzer</c> (CS8040), <c>WRN_AnalyzerReferencesFramework</c> (CS8850) and
    /// <c>WRN_AnalyzerReferencesNewerCompiler</c> (CS9057). Warnings, which the run goes on past - so how it ends says nothing of
    /// them - or errors where the build's options make them so: read whatever their severity and however the run ended.
    /// </summary>
    private static readonly FrozenSet<string> GeneratorFailures = new[] { "CS8032", "CS8034", "CS8040", "CS8784", "CS8785", "CS8850", "CS9057" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The ids of the errors the compiler says where it could not write a file, as Roslyn's <c>ErrorCode</c> names them:
    /// <c>ERR_OutputWriteFailed</c> (CS0016) and <c>ERR_CantOpenFileWrite</c> (CS2012). What the run writes is its own alone, so
    /// neither is the build's: a source its generators made may be the one that is not there.
    /// </summary>
    private static readonly FrozenSet<string> WriteFailures = new[] { "CS0016", "CS2012" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A line of the compiler's output that is a diagnostic, as Roslyn's command-line formatter writes one and MSBuild's
    /// canonical form of a tool's message reads it: where it is, if anywhere, then its severity and its id, then a colon -
    /// <c>App.cs(3,5): error CS1002: ; expected</c>, <c>CSC : warning CS8785: ...</c>, <c>error CS2001: ...</c>. The severity's
    /// word and the id are never translated, whatever the language of the message after them; the first of a line is its own.
    /// </summary>
    private static readonly Regex DiagnosticLine = LinearRegex.Compile(@"(?:^|:\s)(?<severity>error|warning|info)\s+(?<id>[A-Za-z]+[0-9]+)\s*:", RegexOptions.IgnoreCase);

    private readonly Dictionary<string, string?> _environment = ResolverChildren.Environment(own, Settings);

    /// <summary>
    /// The program its projects are asked of MSBuild through while a tree is bound, the bind's own and no other's (<see cref="CodeGraphBind"/>); null where each question is a start of the build
    /// tool's own, as under no bind.
    /// </summary>
    internal CSharpBuildTool? BuildTool => _through is { } through ? CodeGraphBind.Current?.Kept(this, () => new CSharpBuildTool(runner, _environment, through.Program, through.SdkOf)) : null;

    /// <summary>The program each project's generators are run through while a tree is bound, the bind's own as <see cref="BuildTool"/> is; null where each run is a start of the compiler.</summary>
    private CSharpGeneratorRuns? Generators => _through is { } through ? CodeGraphBind.Current?.Kept(_generators, () => new CSharpGeneratorRuns(runner, _environment, through.Program)) : null;

    /// <summary>What a bind keeps <see cref="Generators"/> by.</summary>
    private readonly object _generators = new();

    /// <summary>The program's assembly, and the SDK a build run in a folder runs; null where its projects are asked by starts alone.</summary>
    private (string Program, Func<string, CancellationToken, Task<(string? Folder, string? Why)>> SdkOf)? _through;

    /// <summary>Has its projects asked through the program, of the SDK <paramref name="sdkOf"/> says a build run in a folder runs.</summary>
    /// <param name="program">The program's assembly.</param>
    /// <param name="sdkOf">The SDK's folder; or why it is none.</param>
    internal void AskThrough(string program, Func<string, CancellationToken, Task<(string? Folder, string? Why)>> sdkOf) => _through = (program, sdkOf);

    /// <summary>
    /// Why the build tool is asked nothing of the project at <paramref name="project"/>, and nothing is started for it: the SDK its build runs is none C# is bound with
    /// (<see cref="CSharpCompilers.TooOld"/>), cannot be told, or holds a compiler that binds nothing. Null where it is asked.
    /// </summary>
    private async Task<string?> RefusedAsync(string project, CancellationToken cancellationToken)
        => _through is { } through ? (await through.SdkOf(Path.GetDirectoryName(project)!, cancellationToken).ConfigureAwait(false)).Why : null;

    /// <summary>
    /// Where each project's restore keeps its packages, as the dependency graph its build gave as its readiness was asked
    /// (<see cref="ReadyAsync"/>) names it (<see cref="CSharpPreparation.PackagesOf"/>), by the project's full path; or why it
    /// cannot be told.
    /// </summary>
    private readonly ConcurrentDictionary<string, (string? Folder, string? Why)> _packages = new(StringComparer.Ordinal);

    /// <summary>
    /// The assets file each project's build named (<c>ProjectAssetsFile</c>) as its readiness was last asked
    /// (<see cref="ReadyAsync"/>), by the project's full path: what its readiness's standing reads (<see cref="CSharpPreparation.StandingAsync"/>).
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _assets = new(StringComparer.Ordinal);

    /// <summary>
    /// The assets file the build of the project at <paramref name="project"/> named (<c>ProjectAssetsFile</c>) as its readiness
    /// was last asked (<see cref="ReadyAsync"/>); null where it was not asked, or its build named none.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    internal string? AssetsOf(string project) => _assets.TryGetValue(_apps.Named(project), out var assets) ? assets : null;

    /// <summary>What the build tool said of a project's properties as its readiness was asked (<see cref="ReadyAsync"/>), taken by the ask that follows where no restore ran between.</summary>
    private readonly ConcurrentDictionary<string, (JsonPart? Json, string? Why)> _evaluated = new(StringComparer.Ordinal);

    /// <summary>
    /// Where the restore of the project at <paramref name="project"/> keeps its packages, as the dependency graph its build
    /// gave as its readiness was last asked names it (<see cref="CSharpPreparation.PackagesOf"/>) - NuGet's own reading, in
    /// the environment its restore is started in; or why it cannot be told.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    internal (string? Folder, string? Why) PackagesOf(string project)
        => _packages.TryGetValue(_apps.Named(project), out var told) ? told : (null, "its readiness was not asked of its build tool, whose dependency graph of its restore names it");

    /// <summary>The dependency graph of its restore each project was told of with others (<see cref="ReadyingAsync"/>), by its full path, taken as its readiness is asked.</summary>
    private readonly ConcurrentDictionary<string, JsonObject> _graphs = new(StringComparer.Ordinal);

    /// <summary>
    /// Has the program they are asked through (<see cref="BuildTool"/>) give the dependency graph of the restores of <paramref name="projects"/> by one build
    /// for all that one SDK's builds run and that are evaluated alike, which reads each project they refer to once, where a build for each reads all that
    /// one refers to. Nothing where they are asked by starts of the build tool's own; what is not told so is asked of each as its readiness is.
    /// </summary>
    /// <param name="projects">Each project file's full path.</param>
    /// <param name="cancellationToken">Stops the build tool.</param>
    internal async Task ReadyingAsync(IReadOnlyList<string> projects, CancellationToken cancellationToken)
    {
        if (BuildTool is not { } tool)
        {
            return;
        }

        var alike = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        // An app is asked by itself: its project is told as it is.
        foreach (var project in projects.Where(project => !CSharpApps.Is(project)))
        {
            Work.Step();
            _graphs.TryRemove(project, out _);
            var restoring = Responded(project).Restoring;

            // A source or a configuration a response file names is read from the folder the build tool is started in, each project's own.
            if (await tool.SdkAsync(Path.GetDirectoryName(project)!, cancellationToken).ConfigureAwait(false) is { } sdk
                && MSBuildResponseFiles.GlobalProperties(restoring) is { } given && !given.Keys.Any(name => name.StartsWith("Restore", StringComparison.OrdinalIgnoreCase)))
            {
                var by = string.Join('\0', [sdk, .. restoring]);
                (alike.TryGetValue(by, out var held) ? held : alike[by] = []).Add(project);
            }
        }

        foreach (var together in alike.Values.Where(together => together.Count > 1))
        {
            var naming = Path.Combine(GraphToolchain.AskedIn(fileSystem), $"dssharness-restore-{Guid.NewGuid():N}.proj");
            using var output = new ToolOutput(fileSystem, $"dssharness-restore-{Guid.NewGuid():N}{CSharpPreparation.GraphEnding}");

            try
            {
                fileSystem.WriteAllTextAtomic(naming, CSharpPreparation.Naming(together), cancellationToken);
                var asked = await tool.AskAsync(naming, Responded(together[0]).Restoring, ["-t:GenerateRestoreGraphFile", MSBuildResponseFiles.Set("RestoreGraphOutputPath", output.Path)], [], Path.GetDirectoryName(together[0])!, null, cancellationToken).ConfigureAwait(false);

                // One that does not evaluate keeps every other from being told: each is asked by itself, and says why.
                tool.Started(naming, answered: false, naming);

                if (asked is null || CSharpPreparation.Read(fileSystem, output.Taken()) is not JsonObject { } graph || graph["projects"] is not JsonObject entries)
                {
                    continue;
                }

                var named = new Dictionary<string, string>(PathCase.Nearest(fileSystem, together[0]));

                foreach (var (entry, _) in entries)
                {
                    Work.Step();
                    named[entry] = entry;
                }

                foreach (var project in together)
                {
                    if (CSharpPreparation.Of(graph, project, named) is { } own)
                    {
                        _graphs[project] = own;
                    }
                }
            }
            finally
            {
                if (fileSystem.StandsAtNameOrUnlooked(naming))
                {
                    fileSystem.DeleteFile(naming);
                }
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="said"/>, a project's own properties, are a C# project's: its language is C#, or it builds for several frameworks, whatever language it then says -
    /// the targets that name the language are imported by each framework's evaluation alone, which its compiler command line then is asked of, and what stands there is a variable's of the machine
    /// (<c>LANGUAGE</c>, the translations a Linux shell asks for), which MSBuild takes for the property.
    /// </summary>
    private static bool IsCSharp(JsonPart said)
        => Property(said, "Language") == "C#" || (Property(said, "TargetFrameworks") is { Length: > 0 } && Property(said, "TargetFramework") is not { Length: > 0 });

    /// <summary>
    /// The assets file the restore of the project whose own properties <paramref name="said"/> are writes, as it names it (<c>ProjectAssetsFile</c>); of one that builds for several
    /// frameworks and names none, for each framework's evaluation alone does, the file each of those takes it to be: <c>project.assets.json</c> in the folder its restore writes to
    /// (<c>MSBuildProjectExtensionsPath</c>). Null where neither is said.
    /// </summary>
    private static string? AssetsIn(JsonPart said)
        => Property(said, "ProjectAssetsFile") is { Length: > 0 } stated ? stated
            : Property(said, "TargetFrameworks") is { Length: > 0 } && Property(said, "MSBuildProjectExtensionsPath") is { Length: > 0 } folder ? Path.Combine(folder, "project.assets.json")
            : null;

    /// <summary>
    /// Whether the C# project at <paramref name="project"/> is ready to be asked, as its build says: its properties read, the
    /// assets file its build names (<c>ProjectAssetsFile</c>) there (<see cref="CSharpPreparation.IsRestored"/>), and its
    /// restore's own no-op check holding against the dependency graph its build gives now, written by the same call
    /// (<c>GenerateRestoreGraphFile</c>, <see cref="CSharpPreparation.IsCurrent"/>) - or nothing for a restore to write, where
    /// the build tool names none, reads none of it, or says it is no C#; and where its restore keeps its packages, as that graph
    /// names it (<see cref="PackagesOf"/>), or why it cannot be told. What it read is kept for the ask of the project that
    /// follows, where no restore runs between, so it is read once. Each run is given what its response files give its
    /// restore's evaluation, the build tool told to read none of them itself (<see cref="Responded"/>,
    /// <see cref="MSBuildResponseFiles.Evaluated.Restoring"/>), so the graph written is the one its restore restores from:
    /// where that is not what they give the build's - a graph build's property, a restore's own properties - what it read is
    /// not the build's and not kept.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="cancellationToken">Stops the build tool.</param>
    public async Task<bool> ReadyAsync(string project, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);

        // Nothing is restored for it: the ask that follows says why it is not bound.
        if (await RefusedAsync(project, cancellationToken).ConfigureAwait(false) is not null)
        {
            _evaluated.TryRemove(project, out _);
            _assets.TryRemove(project, out _);
            return true;
        }

        if (CSharpApps.Is(project))
        {
            // One the SDK makes no project of: the ask that follows says why.
            if (await _apps.AskAsync(project, cancellationToken).ConfigureAwait(false) is not ({ } app, _))
            {
                return true;
            }

            project = app.Path;
        }

        // The dependency graph its restore would restore from is written by the same call that reads its properties, to a file
        // of the tool's own, so knowing whether its restore holds costs no start of the build tool more; where that call fails,
        // its properties alone are read, and the project, whose restore is then not known to hold, is restored.
        using var output = new ToolOutput(fileSystem, $"dssharness-restore-{Guid.NewGuid():N}{CSharpPreparation.GraphEnding}");
        var responded = Restoring(project);
        var restoring = responded.Restoring;

        JsonNode? graph = _graphs.TryRemove(project, out var told) ? told : null;

        // Told of it with others already (ReadyingAsync): its properties alone are left.
        var evaluated = graph is not null
            ? await MsbuildAsync(project, restoring, [.. Evaluated.Select(name => $"-getProperty:{name}")], cancellationToken).ConfigureAwait(false)
            : await MsbuildAsync(project, restoring, ["-t:GenerateRestoreGraphFile", MSBuildResponseFiles.Set("RestoreGraphOutputPath", output.Path), .. Evaluated.Select(name => $"-getProperty:{name}")], cancellationToken).ConfigureAwait(false);
        graph ??= CSharpPreparation.Read(fileSystem, output.Taken());
        _packages[project] = evaluated.Why is null
            ? CSharpPreparation.PackagesOf(fileSystem, project, graph)
            : (null, $"its build tool did not write the dependency graph its restore restores from: {evaluated.Why}");

        if (evaluated.Why is not null)
        {
            evaluated = await MsbuildAsync(project, restoring, [.. Evaluated.Select(name => $"-getProperty:{name}")], cancellationToken).ConfigureAwait(false);
        }

        _evaluated.TryRemove(project, out _);

        var said = evaluated.Json is { } json && json.TryGetProperty("Properties", out var named) ? named : default;

        if (evaluated.Why is null && AssetsIn(said) is { } stated)
        {
            _assets[project] = stated;
        }
        else
        {
            _assets.TryRemove(project, out _);
        }

        var ready = evaluated.Why is not null
            || !IsCSharp(said)
            || AssetsIn(said) is not { } assets
            || (CSharpPreparation.IsRestored(fileSystem, assets) && CSharpPreparation.IsCurrent(fileSystem, project, assets, graph));

        // What it read is the build's own where the restore is evaluated as the build is, and kept for the ask that follows
        // only then; else that ask reads the build's.
        if (restoring.SequenceEqual(responded.Carried, StringComparer.Ordinal))
        {
            _evaluated[project] = evaluated;
        }

        return ready;
    }

    /// <summary>
    /// The compiler command line of each target framework of the C# project at <paramref name="project"/>, as its build tool
    /// says: its properties read first - its language, its frameworks, where its restore writes - then, for each framework, a
    /// design-time build's <c>Compile</c> with the compiler not run, its <c>CscCommandLineArgs</c> and the references it
    /// resolved, each project's reference marked by the project it is of, the paths of what it writes that another
    /// project's build is given as its reference (<see cref="CSharpBuild.Outputs"/>), what it copies to its output folder
    /// of what it references (<see cref="CSharpBuild.Copies"/>), every item of every type its project and its imports declare
    /// (<see cref="CSharpItemTypes"/>, listed first of its preprocessed project for that framework, <see cref="ItemTypesAsync"/>,
    /// or as <paramref name="kept"/> keeps them, with what a fresh listing's evaluation looked at to decide what it imports
    /// made paths of the values its answer gives, each asked in it: <see cref="CSharpProbes"/>), asked by a response file - one a task's <c>Output</c> names through a
    /// value of its build's by each name the build's answer makes of it, asked once more where it makes one none asked, and
    /// said untold where it makes none (<see cref="CSharpItemNames"/>, <see cref="CSharpBuild.Untold"/>) -, whose files outside the project's folder, and
    /// those below its folder a file of the tree declares the items of, are kept (<see cref="CSharpBuild.ItemFiles"/>), and
    /// the folders it writes to
    /// (<see cref="CSharpBuild.OutputFolders"/>) - a framework it gives none of, or lists no item types of, said with
    /// why beside the others (<see cref="CSharpBuild.Why"/>); or why none can be said, each framework's why where it gives a
    /// command line of none.
    /// Every run of it is given what its response files give its evaluation, the build tool told to read none of them itself
    /// (<see cref="Responded"/>), and each listing of it is never kept, and asked again at the next sync, where the build tool
    /// refuses what they give (<see cref="MSBuildResponseFiles.Evaluated.Refused"/>).
    /// Its properties are those its readiness read where no restore ran since (<see cref="ReadyAsync"/>); a failure of the
    /// build tool is worded as its own where a restore ran, or its build's assets are there, and as the project's restore not
    /// run otherwise.
    /// The design-time build of each framework makes nothing in the tree that MSBuild's and the SDK's targets make: its
    /// intermediate files go to a folder of that framework's below <paramref name="intermediate"/>
    /// (<see cref="IntermediateProperty"/>), where the sources its targets write are read from, as what a generator writes is;
    /// the output folder its targets make, and the folder of a documentation file its evaluation names, below that folder
    /// (<see cref="OutputProperty"/>, <see cref="DocumentationProperty"/>) - each kept off the projects it references
    /// (<see cref="KeptFromReferences"/>). A target of the project's own, or a folder it adds for <c>PrepareForBuild</c> to make
    /// (a <c>CreateDirectory</c> item), writes where it names, as in its build. Where the build writes is asked of its evaluation, with the listing
    /// (<see cref="CSharpItemTypes.Written"/>).
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="intermediate">
    /// A folder of the graph's for this project alone, holding none of the tree's files: each framework's design-time build writes its
    /// intermediate files below it, in a folder of that framework's, kept from one ask to the next.
    /// </param>
    /// <param name="restoreRan">Whether the resolver's preparation restored it in this sync; none did where it is not said.</param>
    /// <param name="root">
    /// The tree's root: an item's file is kept where it, or the file that declares its item, is below it - an item of the
    /// SDK's or a package's naming a file outside the tree is of the compiler's and the restore's assets' ids. Every one is
    /// kept where it is not said.
    /// </param>
    /// <param name="kept">
    /// The item types listed of a framework before, by the framework and the build's compiler folder (<c>RoslynTargetsPath</c>),
    /// where none of what that listing read moved since; null where they are listed again. None are kept where it is not
    /// said.
    /// </param>
    /// <param name="holds">
    /// Whether the tree holds a file, by its full path: what its evaluation looks at that no path the tool can watch is made
    /// of, written in a file it does not hold, reading no property one it holds sets nor one of the project's place and built
    /// on no folder of the tree - below <paramref name="root"/> - is the toolset's, whose key covers it
    /// (<see cref="CSharpListingProbes.Expand"/>). Every file is the tree's where it is not said.
    /// </param>
    /// <param name="cancellationToken">Stops the build tool.</param>
    public async Task<CSharpProjectRead> AskAsync(string project, ToolFolder intermediate, bool restoreRan = false, string? root = null, Func<string, string?, CSharpItemTypes?>? kept = null, Func<string, bool>? holds = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentNullException.ThrowIfNull(intermediate);

        if (await RefusedAsync(project, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return CSharpProjectRead.Unread(project, refused);
        }

        if (CSharpApps.Is(project))
        {
            var (app, unmade) = await _apps.TakeAsync(project, cancellationToken).ConfigureAwait(false);
            return app is null ? CSharpProjectRead.Unread(project, unmade!) : app.Of(await AskAsync(app.Path, intermediate, restoreRan, root, kept, holds, cancellationToken).ConfigureAwait(false));
        }

        // Whether a full path is below a folder, as the tree's file system compares paths (Under), asked of it once.
        StringComparer? paths = null;
        bool Below(string path, string folder) => Under(path, folder, paths ??= PathCase.In(fileSystem, root ?? Path.GetDirectoryName(project)!));

        // What a target of a build names a file of the tree, or of the graph's own place, by is the path the system says its folder is at, and each is known here by the path it was given by.
        // Undone where what the build tool answers is read, and nowhere after (MsbuildAsync).
        var asGiven = CodeGraphTreeRoot.Spelling(fileSystem, new[] { root, intermediate.Path }.OfType<string>());

        (JsonPart? Json, string? Why) handed = _evaluated.TryRemove(project, out var read) ? read : (null, null);

        // What the build tool's response files give the project's evaluation, carried by each run of it after it is told to
        // read none of them itself (MSBuildResponseFiles.Evaluation).
        var responded = Responded(project);
        var given = responded.Properties();
        var evaluated = !restoreRan && (handed.Json is not null || handed.Why is not null)
            ? handed
            : await MsbuildAsync(project, responded.Carried, [.. Evaluated.Select(name => $"-getProperty:{name}")], cancellationToken, asGiven: asGiven).ConfigureAwait(false);

        if (evaluated.Why is { } unread)
        {
            return CSharpProjectRead.Unread(project, $"the build tool reads no properties of it: {unread}");
        }

        var properties = evaluated.Json!.Value;
        var said = properties.TryGetProperty("Properties", out var named) ? named : default;

        if (!IsCSharp(said))
        {
            return CSharpProjectRead.Unread(project, $"its build says its language is '{Property(said, "Language")}', not C#");
        }

        var frameworks = (Property(said, "TargetFrameworks") is { Length: > 0 } many ? many.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [Property(said, "TargetFramework") ?? string.Empty])
            .Where(framework => framework.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (frameworks.Count == 0)
        {
            return CSharpProjectRead.Unread(project, "its build names no target framework");
        }

        // What its preparation read of it was read with no root known.
        var assets = AssetsIn(said) is { } file ? asGiven?.Invoke(file) ?? file : null;
        var toolset = Property(said, "RoslynTargetsPath") is { Length: > 0 } roslyn ? roslyn : null;
        var dotnet = Property(said, "NetCoreRoot") is { Length: > 0 } netCoreRoot ? netCoreRoot : null;
        var restored = restoreRan || CSharpPreparation.IsRestored(fileSystem, assets);
        var builds = new List<CSharpBuild>();
        var failures = new List<string>();

        for (var index = 0; index < frameworks.Count; index++)
        {
            var framework = frameworks[index];

            // The design-time build's own intermediate folder, of the graph's, for this framework alone.
            var place = Path.Combine(intermediate.Path, index.ToString(System.Globalization.CultureInfo.InvariantCulture)) + Path.DirectorySeparatorChar;

            // Every item type its project and its imports declare, as its preprocessed project for the framework lists them -
            // one call more where nothing kept says them - asked whole of the design-time build by a response file: no table
            // of types the tool guesses. A listing kept from before where it writes was asked whole with it is listed again.
            var (types, preprocessed, unlisted) = kept?.Invoke(framework, toolset) is { WritesTold: true } held ? ((CSharpItemTypes?)held, (CSharpPreprocessed?)null, (string?)null) : await ItemTypesAsync(project, framework, toolset, said, responded.Carried, asGiven, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<CSharpProbe> probes = preprocessed?.Probes ?? [];

            if (types is null)
            {
                builds.Add(CSharpBuild.Unread(framework, Unlisted(null, unlisted)));
                failures.Add(Unlisted(framework, unlisted));
                continue;
            }

            // Each item type an Output makes through a value of its build's is asked by each name the answer makes of it, the
            // values it reads asked beside the items; one the answer names that none asked is asked once more, with every type
            // asked before, and kept among the types (CSharpItemNames.Told). One the answer makes no name of is said untold.
            // What a probe reads is never asked here: the answer's values are what its targets left, and the evaluation looked
            // with what its property pass held (CSharpPreprocessed.Values).
            var values = CSharpItemNames.Properties(types.Computed);
            var placed = Placed(place, types.Written!, given);
            var compiled = await DesignAsync(framework, placed, types, values).ConfigureAwait(false);
            IReadOnlyList<string> untold = [];

            if (compiled.Json is { } first && types.Computed.Count > 0)
            {
                var told = Told(first, types);

                if (told.Unasked.Count > 0)
                {
                    types = types with { Types = [.. new SortedSet<string>(types.Types.Concat(told.Unasked), StringComparer.OrdinalIgnoreCase)] };
                    compiled = await DesignAsync(framework, placed, types, values).ConfigureAwait(false);
                    told = compiled.Json is { } again ? Told(again, types) : told;
                }

                untold = [.. told.Untold, .. told.Unasked.Select(name => $"'{name}': its build names it only once asked again")];
            }

            // A framework the build tool gives no command line of is said with why, and the others are read on: their builds
            // bind the project's files, each marked bound in part by it (CSharpBinder), and the project is asked again at the
            // next sync (CSharpResolver).
            if (compiled.Why is { } why)
            {
                builds.Add(CSharpBuild.Unread(framework, Unsaid(null, why)));
                failures.Add(Unsaid(framework, why));
                continue;
            }

            // A class its build makes of a resource is made as it does, in the graph's folder, where every one is written there: one task makes
            // them all, so where it would write one elsewhere none is made at a sync, and each is said that no source of the build is. Nor is any where making them would run a target of the repository's or a package's. The folder is made anew first: what makes a class
            // goes by the times of the files, and a resource put back with an older one would keep the class it had.
            var unmade = types.Unrun.ToList();
            var (classes, elsewhere, outside) = ResourceClasses(compiled.Json!.Value, place);

            if (types.Hung is { Count: > 0 } hung)
            {
                unmade.AddRange(classes.Concat(elsewhere).Select(resource => $"the class of '{resource}', for making it runs {string.Join(" and ", hung)} too, which a sync does not"));
            }
            else if (classes.Count > 0 && !outside && types.Hung is null)
            {
                unmade.AddRange(classes.Select(resource => $"the class of '{resource}', which no file of the project's says it has made, so what making it runs is not known"));
            }
            else if (classes.Count > 0 && !outside)
            {
                intermediate.Below(index.ToString(System.Globalization.CultureInfo.InvariantCulture)).Fresh();
                var made = await DesignAsync(framework, placed, types, values, string.Join(';', ResourceTargets) + ";").ConfigureAwait(false);
                compiled = made.Json is null ? await DesignAsync(framework, placed, types, values).ConfigureAwait(false) : made;

                // Its answer went with the folder made anew, and the build tool gives none now.
                if (compiled.Why is { } gone)
                {
                    builds.Add(CSharpBuild.Unread(framework, Unsaid(null, gone)));
                    failures.Add(Unsaid(framework, gone));
                    continue;
                }

                unmade.AddRange(made.Why is { } untaken ? classes.Select(resource => $"the class of '{resource}', which its build tool did not make: {untaken}") : []);
            }
            else
            {
                unmade.AddRange(elsewhere.Concat(classes).Select(resource => $"the class of '{resource}', for its build writes one of a resource's outside its intermediate folder, where a sync writes nothing"));
            }

            var items = compiled.Json!.Value;
            var listed = items.TryGetProperty("Items", out var all) ? all : default;
            var arguments = Items(listed, "CscCommandLineArgs").Select(item => Metadata(item, "Identity")).OfType<string>().ToList();

            if (arguments.Count == 0)
            {
                builds.Add(CSharpBuild.Unread(framework, Unsaid(null, null)));
                failures.Add(Unsaid(framework, null));
                continue;
            }

            var references = Items(listed, "ReferencePathWithRefAssemblies")
                .Select(item => (Path: Metadata(item, "FullPath") ?? Metadata(item, "Identity"), Project: Metadata(item, "MSBuildSourceProjectFile") is { Length: > 0 } of ? of : null, Supplied: Supplied(item), Framework: FrameworkOf(item), Otherwise: Array.Exists(OfItsOwn, name => Metadata(item, name) is { Length: > 0 })))
                .Where(reference => reference.Path is { Length: > 0 })
                .Select(reference => new CSharpReference(reference.Path!, reference.Project) { Supplied = reference.Supplied, Framework = reference.Project is null ? null : reference.Framework, Otherwise = reference.Project is not null && reference.Otherwise })
                .ToList();

            // Where the build writes, as its evaluation said with the listing - never the design-time build's answer, whose
            // intermediate folder is the graph's.
            var built = types.Written!;

            // Why a fresh listing is never kept - a kept one's never is - the first of these, in order (CSharpItemTypes.Unkept):
            // what each property a probe of its property pass reads held where the pass makes it untold - the copy of that pass
            // gave no answer, or none of one - saying what the build tool said; else, of its probes, made paths of what each
            // property they read held where its evaluation looked (the copy of its property pass: CSharpPreprocessed.Values,
            // CSharpProbe.AtCall) - what its evaluation looked at, watched, a file whose text it read keyed as an import is - why
            // none can be; what a function of a list's looked at that no path tells; and a call whose answer no state the tool
            // keys tells. What the response files give that the build tool refuses - a build of it stops there, evaluating
            // nothing - is no reading its answer can be kept by either: never kept, naming it, apart from those (Refused).
            var expanded = preprocessed is { Uncaptured: null } && probes.Count > 0
                ? CSharpListingProbes.Expand(probes, preprocessed.Values, project, fileSystem, preprocessed, holds, root, registry)
                : ((IReadOnlyList<string> Probed, IReadOnlyList<string> Read, CSharpUnkept? Unkept)?)null;

            types = types with
            {
                Imports = expanded is { Read: var texts } ? [.. types.Imports.Concat(texts).Distinct(StringComparer.Ordinal)] : types.Imports,
                Probed = expanded?.Probed ?? types.Probed,
                Unkept = (preprocessed?.Uncaptured is { } uncaptured ? new CSharpUnkept(CSharpUnkeptKind.Run, uncaptured) : null)
                    ?? expanded?.Unkept
                    ?? (preprocessed?.Unlooked is { } unlooked ? new CSharpUnkept(CSharpUnkeptKind.Path, unlooked) : null)
                    ?? (preprocessed?.Unkeyed is { } call ? new CSharpUnkept(CSharpUnkeptKind.Call, $"its evaluation calls '{call}', whose answer no state the tool keys tells") : null),
                Refused = responded.Refused ?? types.Refused,
                DotnetRoot = dotnet,
            };

            // Each path a list's Exists asked of its items, as this answer gives them - a kept listing's too, whose lists move
            // with the tree's files, and one never kept, whose answer looked there still - and each a Remove of it after names,
            // as the listing made it (CSharpProbes.Made).
            if (types.Looks.Count > 0)
            {
                types = types with { Looked = CSharpProbes.Looked(types.Looks, list => Items(listed, list).Select(item => Metadata(item, "FullPath") ?? Metadata(item, "Identity")).OfType<string>(), project) };
            }

            // What a fresh listing that is kept reads where no file settles it keys it by its value: what the toolset's own
            // files - outside the tree's root - read kept once for every project under them, the project's own beside it.
            if (preprocessed is not null && types is { Unkept: null, Refused: null })
            {
                var (shared, own) = CSharpListingProbes.Unset(preprocessed, file => root is not null && !Below(file, root));
                types = types with { Unset = own, Sharing = shared };
            }

            // What the build writes that another project's build is given as its reference: its assembly, and its reference
            // assembly where it makes one - the build's own, by their full paths, so a reference names the one build it is of.
            var outputs = new[] { Said(built, "TargetPath"), Said(built, "TargetRefPath") }
                .Where(output => output is { Length: > 0 })
                .Select(output => Path.GetFullPath(output!, Path.GetDirectoryName(project)!))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            builds.Add(new CSharpBuild(framework, arguments, references) { Outputs = outputs, Copies = Copies(listed, built), ItemTypes = types, ItemFiles = ItemFiles(listed), OutputFolders = OutputFolders(built), Untold = untold, Unmade = unmade });
        }

        // What the design-time build of a framework the project no longer builds for wrote goes with it.
        intermediate.Keep(Enumerable.Range(0, frameworks.Count).Select(at => at.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal));

        if (failures.Count == builds.Count)
        {
            return CSharpProjectRead.Unread(project, ReportText.Apart(failures.Distinct(StringComparer.Ordinal))) with { Assets = assets };
        }

        return new CSharpProjectRead(project, builds, null) { Compiler = toolset is not null ? Path.Combine(CSharpCompilers.CompilerBelow(toolset), "csc.dll") : null, Assets = assets };

        // The design-time build's answer for the framework at: its Compile with the compiler not run, every folder its
        // targets make given of the graph's (placed: Placed) - kept off the projects it references, each evaluated as its own
        // build is - its own items on its command line, and every item of each type listed declares and the value of each
        // property of asking by a response file.
        async Task<(JsonPart? Json, string? Why)> DesignAsync(string at, IReadOnlyList<string> placed, CSharpItemTypes listed, IReadOnlyList<string> asking, string before = "")
        {
            return await MsbuildAsync(
                project,
                responded.Carried,
                [$"-t:{before}Compile", MSBuildResponseFiles.Set("TargetFramework", at), .. DesignProperties, .. placed, .. AskedItems.Select(type => $"-getItem:{type}")],
                cancellationToken,
                listed: [.. listed.Types.Where(type => !AskedItems.Contains(type, StringComparer.OrdinalIgnoreCase)).Select(type => $"-getItem:{type}"), .. asking.Select(name => $"-getProperty:{name}")],
                asGiven: asGiven).ConfigureAwait(false);
        }

        // The resources the build makes a class of, as they are written in the project - those whose class it writes in the
        // graph's folder at, which it was given for its intermediate one, and those whose class it writes elsewhere, but for one
        // that is a source of the build already, as one kept in the tree is; and whether it writes any elsewhere, that one too.
        (IReadOnlyList<string> Within, IReadOnlyList<string> Elsewhere, bool Outside) ResourceClasses(JsonPart answer, string at)
        {
            var items = answer.TryGetProperty("Items", out var all) ? all : default;
            var resources = Items(items, "EmbeddedResource")
                .Where(item => Metadata(item, StronglyTyped) is { Length: > 0 } && !string.Equals(Metadata(item, "GenerateResource"), "false", StringComparison.OrdinalIgnoreCase))
                .Select(item => (Resource: Metadata(item, "Identity") ?? string.Empty, Class: Metadata(item, "StronglyTypedFileName") is { Length: > 0 } file ? Path.GetFullPath(MSBuildPaths.Fixed(file), Path.GetDirectoryName(project)!) : null))
                .ToLookup(item => item.Class is null || Below(item.Class, at));

            if (!resources.Contains(false))
            {
                return ([.. resources[true].Select(item => item.Resource)], [], false);
            }

            var sources = Items(items, "Compile").Select(item => Metadata(item, "FullPath")).OfType<string>().ToHashSet(paths ??= PathCase.In(fileSystem, root ?? Path.GetDirectoryName(project)!));
            return ([.. resources[true].Select(item => item.Resource)], [.. resources[false].Where(item => !sources.Contains(item.Class!)).Select(item => item.Resource)], true);
        }

        // What answer tells of the names listed makes through values of its build's: each it makes that no type asked of it
        // holds - its own or one on the command line - and each it makes none of, with why.
        static (IReadOnlyList<string> Unasked, IReadOnlyList<string> Untold) Told(JsonPart answer, CSharpItemTypes listed)
        {
            var (named, untold) = CSharpItemNames.Told(
                listed.Computed,
                answer.TryGetProperty("Properties", out var properties) ? properties : default,
                answer.TryGetProperty("Items", out var items) ? items : default);
            var asked = new HashSet<string>(listed.Types.Concat(AskedItems), StringComparer.OrdinalIgnoreCase);
            return ([.. named.Where(name => !asked.Contains(name))], untold);
        }

        // What the build copies to its output folder of what it references, as its copy-local step copies it
        // (Microsoft.Common.CurrentVersion.targets, _CopyFilesMarkedCopyLocal): each ReferenceCopyLocalPaths item to
        // $(OutDir)%(DestinationSubDirectory)%(Filename)%(Extension), from the project's folder; none where the build uses a
        // common output directory, which it copies nothing to.
        IReadOnlyList<CSharpCopy> Copies(JsonPart listed, IReadOnlyDictionary<string, string> built)
        {
            if (string.Equals(Said(built, "UseCommonOutputDirectory"), "true", StringComparison.OrdinalIgnoreCase))
            {
                return [];
            }

            var folder = Path.GetDirectoryName(project)!;
            var into = Said(built, "OutDir") ?? string.Empty;

            return [.. Items(listed, "ReferenceCopyLocalPaths")
                .Select(item => (Source: Metadata(item, "FullPath") ?? Metadata(item, "Identity"), Under: Metadata(item, "DestinationSubDirectory") ?? string.Empty))
                .Where(copy => copy.Source is { Length: > 0 })
                .Select(copy =>
                {
                    var source = Path.GetFullPath(copy.Source!, folder);
                    return new CSharpCopy(Path.GetFullPath(into + copy.Under + Path.GetFileName(source), folder), source);
                })
                .Distinct()];
        }

        // Each file an item of the build names, of every type but those asked on the command line (AskedItems), as its
        // items name it from the project's folder, with the file that declares its item (DefiningProjectFullPath) - but,
        // where the tree's root is given, those neither below it nor declared by a file below it - the SDK's and the
        // packages' own; and below the project's folder, whose files the project is watched by whole, all but one there
        // whose item a file below the root declares, which the tree's listing may keep out - an item naming no file there is
        // a name (a package, a using, a capability) - each once, in order: linear in the items. What the build writes the
        // resolver sets apart, as the tree's file system compares paths (CSharpResolver.Apart): one owner of that rule.
        IReadOnlyList<CSharpItemFile> ItemFiles(JsonPart listed)
        {
            var folder = Path.GetDirectoryName(project)!;
            var files = new SortedSet<CSharpItemFile>(Comparer<CSharpItemFile>.Create((x, y) => string.CompareOrdinal(x.Path, y.Path) is var byPath and not 0 ? byPath : string.CompareOrdinal(x.DeclaredIn, y.DeclaredIn)));

            if (listed.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            foreach (var type in listed.EnumerateObject().Where(type => !AskedItems.Contains(type.Name, StringComparer.OrdinalIgnoreCase) && type.Value.ValueKind == JsonValueKind.Array))
            {
                foreach (var item in type.Value.EnumerateArray())
                {
                    Work.Step();

                    if ((Metadata(item, "FullPath") is { Length: > 0 } full ? full : Metadata(item, "Identity")) is not { Length: > 0 } named)
                    {
                        continue;
                    }

                    string file;

                    try
                    {
                        file = Path.GetFullPath(named, folder);
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        // What names no path names no file.
                        continue;
                    }

                    var declared = Metadata(item, "DefiningProjectFullPath") is { Length: > 0 } declarer ? declarer : null;
                    var declaredInTree = root is not null && declared is not null && Below(declared, root);

                    if ((root is not null && !Below(file, root) && !declaredInTree) || (Below(file, folder) && !(declaredInTree && fileSystem.IsFileOrUnlooked(file))))
                    {
                        continue;
                    }

                    files.Add(new CSharpItemFile(file, declared));
                }
            }

            return [.. files];
        }

        // Each folder the build writes to, as its properties name it, from the project's folder.
        IReadOnlyList<string> OutputFolders(IReadOnlyDictionary<string, string> built)
            => [.. OutputProperties.Prepend("OutDir")
                .Select(name => Said(built, name))
                .Where(folder => folder is { Length: > 0 })
                .Select(folder => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder!, Path.GetDirectoryName(project)!)))
                .Distinct(StringComparer.Ordinal)];

        // What the build tool's failure to give a framework's command line is said as - of the framework where it is named, in
        // the build tool's own words where it said any - and as the project's restore not run where it failed with none run.
        string Unsaid(string? framework, string? why)
            => why is not null && !restored ? $"{NotRestored}: {why}"
                : $"the build tool gives no compiler command line of it{(framework is null ? string.Empty : $" for {framework}")}{(why is null ? string.Empty : $": {why}")}";

        // What the build tool's failure to list a framework's item types is said as, of the framework where it is named, in
        // the build tool's own words where it said any: its preprocessed project needs no restore.
        static string Unlisted(string? framework, string? why)
            => $"the build tool lists no item types of its project{(framework is null ? string.Empty : $" for {framework}")}{(why is null ? string.Empty : $": {why}")}";
    }

    /// <summary>
    /// The sources the generators of <paramref name="build"/> write, from the build's own compiler run over its command line
    /// in a child, one for every project while a tree is bound (<see cref="CSharpGeneratorRuns"/>) - its analyzers not run, what it writes and the sources its generators make written under
    /// <paramref name="place"/>, a folder of the graph's, each reference <paramref name="given"/> names given as it says
    /// (<see cref="Given"/>) - read as the files it wrote there; and what keeps them from being all the build's generators
    /// write, so a reference into what it would have made is said, not guessed. The compiler's own words say which: a
    /// generator that failed or was not run (<see cref="GeneratorFailures"/>), whatever the run's end, is its failure, said
    /// and run again; a run that failed at errors - each an <c>error</c> line of its - ran its generators where it wrote any
    /// file, or where the compiler does not stop before them (<see cref="Stops"/>): what they wrote is all they write, and
    /// the errors the build's own, which its binding says; else they did not run (<see cref="CSharpGenerated.Stopped"/>).
    /// Neither is a failure: what the run read holds each, so it is kept while that holds. An error of writing a file
    /// (<see cref="WriteFailures"/>) is the run's failure, whatever else it wrote. Any other failure - the compiler
    /// not started, not ended in time, or ended saying no error - is said and run again.
    /// </summary>
    /// <param name="read">The project <paramref name="build"/> is of, which names its compiler.</param>
    /// <param name="build">The target framework's command line.</param>
    /// <param name="place">
    /// A folder of the graph's for this build alone, which no child writes. What the generators wrote is copied out of <paramref name="running"/>,
    /// then put whole in the one named by what they wrote (<see cref="GeneratedFolder"/>), so what a
    /// run before wrote stays as it was, and what one that stopped left is never taken for it.
    /// </param>
    /// <param name="running">The folder the compiler writes, for this run alone: made anew, and removed once what it wrote is taken.</param>
    /// <param name="given">
    /// Each reference of the command line the run is given otherwise, by its full path from the project's folder: the file it
    /// is given in its place - the metadata of the graph's compilation of a project the reference is to - or null where it is
    /// left out; every reference as the command line says where it is null.
    /// </param>
    /// <param name="asGiven">Writes a text's paths of the tree as the tree is given (<see cref="CSharpCompilations.AsGiven"/>), for the sections of the build's analyzer configurations; each as it stands where it is null.</param>
    /// <param name="tree">The tree's root: an analyzer below it, which a build of the tree may write again while the program holds it, is run from a copy (<see cref="CopiedAsync"/>). None is where it is null.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    public async Task<CSharpGenerated> GenerateAsync(CSharpProjectRead read, CSharpBuild build, string place, ToolFolder running, IReadOnlyDictionary<string, string?>? given = null, Func<string, string>? asGiven = null, string? tree = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentException.ThrowIfNullOrEmpty(place);

        if (read.Compiler is not { } compiler)
        {
            return new CSharpGenerated([], "its build names no compiler");
        }

        // The files its generators write are in a folder of their own, beside what the compiler itself writes.
        var generated = running.Below(GeneratedFolder);
        running.Fresh();

        // Its assembly is named as the build's: a generator reads the name, and what another assembly shows it alone is shown by it.
        // The compiler makes the folders of what a generator writes only inside a folder already there: made empty here.
        generated.Fresh();
        fileSystem.CreateDirectory(place);

        var directory = Path.GetDirectoryName(read.Project)!;
        var configured = 0;

        // Its sections name each file as the build's targets did: a copy names them as the run is given them, under the configuration's own name, which says how it is read.
        string Configuration(string path)
        {
            var at = configured++;

            if (asGiven is null || CSharpCompilations.TextOf(fileSystem, path) is not { } text || Sectioned(text, Path.GetFileName(path).Equals(".globalconfig", StringComparison.OrdinalIgnoreCase), asGiven) is not { } moved)
            {
                return path;
            }

            var copy = Path.Combine(place, "configurations", at.ToString(System.Globalization.CultureInfo.InvariantCulture), Path.GetFileName(path));
            fileSystem.CreateDirectory(Path.GetDirectoryName(copy)!);
            fileSystem.WriteAtomic(copy, stream => stream.Write(Encoding.UTF8.GetBytes(moved)), cancellationToken);
            return copy;
        }

        var lines = build.Arguments.Where(argument => !Writes.Any(write => argument.StartsWith(write, StringComparison.OrdinalIgnoreCase)))
            .Select(argument => argument.StartsWith(Documentation, StringComparison.OrdinalIgnoreCase) ? Documentation + Quoted(Path.Combine(running.Path, "generating.xml")) : argument)
            .SelectMany(argument => Given(argument, directory, given))
            .SelectMany(argument => Analyzing(argument, directory, given))
            .SelectMany(argument => Whole(argument, directory, Configuration))
            .Select(Worded)
            .Append($"/out:{Quoted(Path.Combine(running.Path, CSharpCompilations.AssemblyOf(CSharpCompilations.Parse(build.Arguments, directory), read.Project) + ".dll"))}")
            .Append($"/generatedfilesout:{Quoted(generated.Path)}")
            .Append("/skipanalyzers+")
            .Concat(build.Arguments.Any(argument => argument.StartsWith(Module, StringComparison.OrdinalIgnoreCase)) ? [] : [MetadataAlone])
            .ToList();
        ProcessResult? result = null;
        string? failed = null, unlike = null;

        if (Generators is { } through)
        {
            result = await through.RunAsync(read.Project, compiler, Responding("asked.rsp", await CopiedAsync(lines, directory, tree, given, place, through, cancellationToken).ConfigureAwait(false)), string.Join('\n', build.Arguments.Where(argument => argument.StartsWith(Analyzer, StringComparison.OrdinalIgnoreCase))), directory, cancellationToken).ConfigureAwait(false);

            // A failure that may be of the one process several projects' generators run in is a start's to say.
            if (result is not null && (unlike = Doubted(result)) is not null)
            {
                result = null;
            }

            if (result is null)
            {
                running.Fresh();
                generated.Fresh();
            }
            else
            {
                failed = result.Succeeded ? null : ResolverChildren.Said(result);
            }
        }

        if (result is null)
        {
            (result, failed) = await ResolverChildren.RunAsync(
                runner,
                new ProcessRequest
                {
                    FileName = Dotnet,
                    Arguments = ["exec", compiler, .. Responding("generating.rsp", lines)],
                    WorkingDirectory = directory,
                    Environment = _environment,
                },
                cancellationToken).ConfigureAwait(false);

            // One that fails so by its own start too is the project's failure, nothing of the program's.
            if (unlike is not null && result is not null && Doubted(result) is null)
            {
                Generators?.Unlike(read.Project, unlike);
            }
        }

        // The compiler's words for the lines, in a response file of the name.
        IReadOnlyList<string> Responding(string name, IEnumerable<string> lines)
        {
            var response = Path.Combine(place, name);
            fileSystem.WriteAtomic(response, stream => stream.Write(Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n")), cancellationToken);
            return ["/noconfig", $"@{response}"];
        }

        var taking = Path.Combine(place, TakingFolder);

        if (fileSystem.StandsAtNameOrUnlooked(taking))
        {
            fileSystem.DeleteDirectory(taking);
        }

        var unordinary = generated.TakeInto(taking, cancellationToken);
        running.Remove();

        if (unordinary is not null)
        {
            return new CSharpGenerated([], $"its generators wrote '{unordinary}', which is no ordinary file");
        }

        var files = await WrittenAsync(place, taking, cancellationToken).ConfigureAwait(false);
        var said = Diagnostics(result);

        if (said.Where(one => GeneratorFailures.Contains(one.Id)).Select(one => one.Line).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is [_, ..] generators)
        {
            return new CSharpGenerated(files, $"its compiler says a generator of it failed or was not run: {ReportText.Apart(generators)}");
        }

        if (failed is null)
        {
            return new CSharpGenerated(files, null);
        }

        // In one order, whichever the compiler, which reads its sources at once, said first.
        var errors = said.Where(one => one.Error).Select(one => one.Line).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        if (result is not { TimedOut: false } || errors.Count == 0)
        {
            return new CSharpGenerated(files, $"its compiler failed: {failed}");
        }

        if (said.Any(one => WriteFailures.Contains(one.Id)))
        {
            return new CSharpGenerated(files, $"its compiler could not write all it made: {ReportText.Apart(errors)}");
        }

        // It failed at errors: its generators ran where they wrote a file, or where the compiler goes on past those errors to
        // them - the build's own, which binding it says - and else it stopped before them.
        return files.Count > 0 || !Stops(CSharpCommandLineParser.Default.Parse(lines, directory, sdkDirectory: null))
            ? new CSharpGenerated(files, null)
            : new CSharpGenerated(files, null) { Stopped = $"they did not run: its compiler stopped before them: {ReportText.Apart(errors)}" };
    }

    /// <summary>
    /// <paramref name="lines"/> of a command line, each analyzer of the tree at <paramref name="tree"/> it names given by a copy of it in <paramref name="place"/>, which no child writes: the program keeps each it loaded
    /// open while it runs, where a start of the compiler does for that project's run alone, and on Windows a build of the tree meanwhile could not write its own generator. The copies are kept by what they hold, each folder's
    /// apart, and removed once the program has ended (<see cref="CSharpGeneratorRuns.Copied"/>). As they stand where none is the tree's, or one cannot be read, which the compiler then says.
    /// </summary>
    private async Task<IEnumerable<string>> CopiedAsync(IReadOnlyList<string> lines, string directory, string? tree, IReadOnlyDictionary<string, string?>? given, string place, CSharpGeneratorRuns through, CancellationToken cancellationToken)
    {
        var copies = new Dictionary<string, string>(StringComparer.Ordinal);
        var held = new StringBuilder();

        if (tree is null)
        {
            return lines;
        }

        // Another checkout's given in place of one of the tree's is that checkout's to write.
        var lent = (given ?? new Dictionary<string, string?>()).Values.OfType<string>().ToHashSet(StringComparer.Ordinal);

        foreach (var file in lines.SelectMany(Named).Where(file => lent.Contains(file) || PathContainment.IsStrictlyInside(tree, file, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal))
        {
            Work.Step();

            if (await FileContentHash.OfFileAsync(fileSystem, file, cancellationToken).ConfigureAwait(false) is not { } hash)
            {
                return lines;
            }

            copies[file] = string.Empty;
            held.Append(file).Append('\0').Append(hash).Append('\n');
        }

        if (copies.Count == 0)
        {
            return lines;
        }

        var kept = Path.Combine(place, "analyzers");
        var into = Path.Combine(kept, FolderOf(FileContentHash.OfText(held.ToString())));
        var folders = copies.Keys.Select(file => Path.GetDirectoryName(file)!).Distinct(StringComparer.Ordinal).Select((folder, at) => (folder, at)).ToDictionary(one => one.folder, one => Path.Combine(into, one.at.ToString(System.Globalization.CultureInfo.InvariantCulture)), StringComparer.Ordinal);
        through.Copied(() => fileSystem.DeleteDirectory(kept));

        foreach (var file in copies.Keys.ToList())
        {
            var folder = folders[Path.GetDirectoryName(file)!];
            var copy = copies[file] = Path.Combine(folder, Path.GetFileName(file));

            // One already there may be the program's by now, and holds the same.
            if (!fileSystem.StandsAtNameOrUnlooked(copy))
            {
                fileSystem.CreateDirectory(folder);
                fileSystem.CopyFile(file, copy);
            }
        }

        return lines.SelectMany(line => Named(line).ToList() is { Count: > 0 } named && named.Exists(copies.ContainsKey) ? named.Select(file => Analyzer + Quoted(copies.GetValueOrDefault(file, file))) : [line]);

        IEnumerable<string> Named(string line)
            => line.StartsWith(Analyzer, StringComparison.OrdinalIgnoreCase) ? CSharpCommandLineParser.Default.Parse([line], directory, sdkDirectory: null).AnalyzerReferences.Select(analyzer => Path.GetFullPath(analyzer.FilePath, directory)) : [];
    }

    /// <summary>
    /// Each file the generators wrote in <paramref name="run"/>, in order, once the folder is put whole in the one of
    /// <paramref name="place"/>'s named by the digest of what it holds - each file's path in it and its text - in place of one there,
    /// which held the same. None where they wrote none.
    /// </summary>
    private async Task<List<string>> WrittenAsync(string place, string run, CancellationToken cancellationToken)
    {
        var written = fileSystem.IsDirectoryOrUnlooked(run) ? fileSystem.EnumerateFiles(run, recursive: true).Select(file => Path.GetRelativePath(run, file)).Order(StringComparer.Ordinal).ToList() : [];

        if (written.Count == 0)
        {
            return written;
        }

        var held = new StringBuilder();

        foreach (var file in written)
        {
            Work.Step();
            held.Append(file).Append('\0').Append(await FileContentHash.OfFileAsync(fileSystem, Path.Combine(run, file), cancellationToken).ConfigureAwait(false)).Append('\n');
        }

        var folder = Path.Combine(place, GeneratedFolder, FolderOf(FileContentHash.OfText(held.ToString())));

        if (fileSystem.StandsAtNameOrUnlooked(folder))
        {
            fileSystem.DeleteDirectory(folder);
        }

        fileSystem.CreateDirectory(Path.GetDirectoryName(folder)!);
        await fileSystem.MoveDirectoryAsync(run, folder, cancellationToken).ConfigureAwait(false);
        return [.. written.Select(file => Path.Combine(folder, file))];
    }

    /// <summary>The name of the folder that holds what <paramref name="digest"/> is of: enough of it that no two differ, in a path that is not longer for the rest.</summary>
    internal static string FolderOf(string digest) => digest[..32];

    /// <summary>
    /// Whether the build's compiler, run over <paramref name="run"/> - the run's own command line, as the compiler's parser reads
    /// it - stops before it runs a generator, as Roslyn's <c>CommonCompiler</c> does (<c>RunCore</c>): at an error of its
    /// command line, never a warning - a symbol to define that is no name is one, the symbol left out; at what it reads
    /// before it compiles that is not there - an analyzer configuration, a source, a reference (CS0006), an analyzer, a file
    /// it embeds, never an additional file, which a generator reads as it asks it (<c>AdditionalTextFile</c>); and at an
    /// error of the parse, as <c>CompileAndEmit</c> stops where the diagnostics of the parse stage hold one
    /// <c>HasUnsuppressableErrors</c> finds: an error whose default severity is one (<c>Diagnostic.IsUnsuppressableError</c>),
    /// as every compiler error is, so a warning the build's options make an error, which a later stage stops at, is none.
    /// Those diagnostics are each source's syntax, and the parse options' own errors - none of a command line's: its parser
    /// makes them of what it reads alone, a language version it cannot read an error of the command line and a symbol that
    /// is no name left out. Read of the sources as they stand, each parsed once with the run's options, each a counted step.
    /// Every other error the compiler finds after its generators ran.
    /// </summary>
    private bool Stops(CSharpCommandLineArguments run)
    {
        if (run.Errors.Any(error => error.Severity == DiagnosticSeverity.Error))
        {
            return true;
        }

        var directory = run.BaseDirectory ?? string.Empty;

        var read = run.AnalyzerConfigPaths
            .Concat(run.MetadataReferences.Select(reference => reference.Reference))
            .Concat(run.AnalyzerReferences.Select(analyzer => analyzer.FilePath))
            .Concat(run.EmbeddedFiles.Select(file => file.Path));

        foreach (var path in read)
        {
            Work.Step();

            if (!fileSystem.FileExists(Path.GetFullPath(path, directory)))
            {
                return true;
            }
        }

        foreach (var source in run.SourceFiles)
        {
            Work.Step();

            if (CSharpCompilations.TextOf(fileSystem, source.Path) is not { } text
                || CSharpSyntaxTree.ParseText(SourceText.From(text), run.ParseOptions, source.Path).GetDiagnostics().Any(diagnostic => diagnostic.DefaultSeverity == DiagnosticSeverity.Error))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What <paramref name="result"/>, a run of a compiler, says that is no answer of the project's sources: that a generator failed or was not run (<see cref="GeneratorFailures"/>), that a file could not be written
    /// (<see cref="WriteFailures"/>), or a failure that names no error. Null where it says none.
    /// </summary>
    private static string? Doubted(ProcessResult result)
    {
        var said = Diagnostics(result);
        return said.FirstOrDefault(one => GeneratorFailures.Contains(one.Id) || (one.Error && WriteFailures.Contains(one.Id))).Line
            ?? (result.Succeeded || said.Any(one => one.Error) ? null : ResolverChildren.Said(result));
    }

    /// <summary>Each diagnostic line of what <paramref name="result"/> wrote (<see cref="DiagnosticLine"/>): whether it is an error, its id, and the line; none where it did not start.</summary>
    private static List<(bool Error, string Id, string Line)> Diagnostics(ProcessResult? result)
    {
        var said = new List<(bool Error, string Id, string Line)>();

        if (result is null)
        {
            return said;
        }

        foreach (var line in (result.StandardOutput + "\n" + result.StandardError).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Work.Step();

            if (DiagnosticLine.Match(line) is { Success: true } match)
            {
                said.Add((match.Groups["severity"].Value.Equals("error", StringComparison.OrdinalIgnoreCase), match.Groups["id"].Value, line));
            }
        }

        return said;
    }

    /// <summary>
    /// The item types the C# project at <paramref name="project"/> and its imports declare for <paramref name="framework"/>, as
    /// its build tool's preprocessed project lists them (<c>-pp</c>, which builds nothing: <see cref="Preprocessed"/>) under the
    /// design-time build's own properties (<see cref="DesignProperties"/>) and what its response files give its evaluation
    /// (<paramref name="carried"/>, <see cref="Responded"/>), so it imports what that build imports, with the files that read
    /// and <paramref name="toolset"/>, and what its evaluation looks at to decide what it imports, as written; or what the
    /// build tool said where it gave none. Its answer is a file and no property, so it is asked of the SDK's MSBuild itself, as
    /// <paramref name="told"/>, the project's own properties, name it and what <c>dotnet msbuild</c> starts it with (<see cref="GivenByDotnet"/>).
    /// </summary>
    private async Task<(CSharpItemTypes? Types, CSharpPreprocessed? Listed, string? Why)> ItemTypesAsync(string project, string framework, string? toolset, JsonPart told, IReadOnlyList<string> carried, Func<string, string>? asGiven, CancellationToken cancellationToken)
    {
        using var output = new ToolOutput(fileSystem, $"dssharness-preprocessed-{Guid.NewGuid():N}.xml");

        // Started past dotnet's own commands, which would do their first-run work at a new SDK's first (DotnetFirstRun), with what they give the tool.
        var environment = new Dictionary<string, string?>(_environment, _environment.Comparer);

        foreach (var name in GivenByDotnet)
        {
            if (Property(told, name) is { Length: > 0 } value)
            {
                environment[name] = value;
            }
        }

        try
        {
            string[] asks = [$"-pp:{output.Path}", MSBuildResponseFiles.Set("TargetFramework", framework), .. DesignProperties];
            var app = _apps.At(project);
            var answered = BuildTool is { } tool && await tool.AskAsync(project, carried, asks, [], Path.GetDirectoryName(project)!, app, cancellationToken).ConfigureAwait(false) is not null;

            if (!answered && app is not null)
            {
                return (null, null, BuildTool?.Unanswered(project) ?? Unprogrammed);
            }

            var (result, failed) = answered ? (null, null) : await ResolverChildren.RunAsync(
                runner,
                new ProcessRequest
                {
                    FileName = Dotnet,
                    Arguments = ["exec", Path.Combine(Property(told, ToolsFolder) ?? string.Empty, "MSBuild.dll"), .. Evaluating(project, carried).Skip(1), .. asks],
                    WorkingDirectory = Path.GetDirectoryName(project),
                    Environment = environment,
                },
                cancellationToken).ConfigureAwait(false);

            if (!answered)
            {
                BuildTool?.Started(project, failed is null && result is not null, project);
            }

            if (!answered && (failed is not null || result is null))
            {
                return (null, null, failed);
            }

            var file = output.Taken();

            if (!fileSystem.IsFileOrUnlooked(file))
            {
                return (null, null, "it wrote no preprocessed project");
            }

            CSharpPreprocessed listed;

            using (var stream = fileSystem.OpenRead(file))
            {
                listed = Preprocessed(stream);
                listed = asGiven is null ? listed : listed with { Imports = [.. listed.Imports.Select(asGiven).Distinct(StringComparer.Ordinal)] };
            }

            listed = await CapturedAsync(project, framework, file, listed, carried, asGiven, cancellationToken).ConfigureAwait(false);
            var (written, unwritten) = await WrittenAsync(project, framework, carried, asGiven, cancellationToken).ConfigureAwait(false);

            var unrun = unwritten is null ? await UnrunAsync(project, framework, listed.Targets, Property(told, "NetCoreRoot"), carried, asGiven, cancellationToken).ConfigureAwait(false) : (null, null, null);

            return (unwritten ?? unrun.Why) is { } untold
                ? (null, null, untold)
                : (new CSharpItemTypes(listed.Types, listed.Imports, toolset) { Unrun = unrun.Unrun!, Hung = unrun.Hung, Computed = listed.Computed, Looks = CSharpProbes.Made(listed.Looks, listed.Values, project), Written = written }, listed, null);
        }
        catch (XmlException ex)
        {
            return (null, null, $"its preprocessed project is no XML: {ex.Message}");
        }
    }

    /// <summary>
    /// Where the build of the C# project at <paramref name="project"/> for <paramref name="framework"/> writes, as its evaluation
    /// says it - each of <see cref="WrittenProperties"/>, empty where it gives none, nothing built - under the design-time build's own
    /// global properties (<see cref="DesignProperties"/>, and what its response files give its evaluation:
    /// <paramref name="carried"/>) but the places the graph gives that build (<see cref="Placed"/>) and their keeping
    /// off its references (<see cref="KeptFromReferences"/>), so it is where the project's own build writes; or what the build
    /// tool said where it told none. Asked with the listing
    /// and kept with it (<see cref="CSharpItemTypes.Written"/>): what the evaluation read is what the listing's key holds.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, string>? Written, string? Why)> WrittenAsync(string project, string framework, IReadOnlyList<string> carried, Func<string, string>? asGiven, CancellationToken cancellationToken)
    {
        var (json, why) = await MsbuildAsync(project, carried, [.. WrittenProperties.Select(name => $"-getProperty:{name}"), MSBuildResponseFiles.Set("TargetFramework", framework), .. DesignProperties], cancellationToken, asGiven: asGiven).ConfigureAwait(false);

        if (why is not null)
        {
            return (null, $"it says not where its build writes: {why}");
        }

        var said = json!.Value.TryGetProperty("Properties", out var named) ? named : default;
        var written = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in WrittenProperties)
        {
            written[name] = Property(said, name) ?? string.Empty;
        }

        return (written, null);
    }

    /// <summary>
    /// <paramref name="listed"/>, of the preprocessed project at <paramref name="preprocessed"/>, with what each property a
    /// probe its property pass makes reads held where the pass makes it (<see cref="CSharpProbe.Site"/>) - a look at the disk
    /// or the registry, a call of the machine - as the build tool tells it (<see cref="CSharpProbe.AtCall"/>), and what the
    /// pass left of each property what is read once every property is set reads (<see cref="CSharpPropertyPass.Finals"/>,
    /// <see cref="CSharpPreprocessed.Values"/>) - never what a target sets after the pass: the pass copied
    /// (<see cref="CSharpPropertyPass.Copy"/>) and evaluated once by the build tool, started from the project's folder - in the
    /// tool's temporary place, never the tree - with the preprocessed run's own properties and what the project's response
    /// files give its evaluation, as that run is given them (<paramref name="carried"/>, <see cref="Responded"/>), each value
    /// asked by a response file, the copy's own path beside so its answer is JSON however few are asked, both files gone
    /// after. A probe the evaluation never made - where the pass never reached it, or under a condition that did not hold - is
    /// no probe. Or why none is told (<see cref="CSharpPreprocessed.Uncaptured"/>). Nothing is asked where nothing is captured
    /// or read once every property is set; work linear in the text and what is asked.
    /// </summary>
    private async Task<CSharpPreprocessed> CapturedAsync(string project, string framework, string preprocessed, CSharpPreprocessed listed, IReadOnlyList<string> carried, Func<string, string>? asGiven, CancellationToken cancellationToken)
    {
        var captures = CSharpPropertyPass.Captures(listed.Probes);
        var finals = CSharpPropertyPass.Finals(listed.Probes, listed.Looks);

        if (captures.Count == 0 && finals.Count == 0)
        {
            return listed;
        }

        var copy = Path.Combine(GraphToolchain.AskedIn(fileSystem), $"dssharness-property-pass-{Guid.NewGuid():N}.proj");

        try
        {
            (string Text, IReadOnlyList<string> Asked) made;

            using (var stream = fileSystem.OpenRead(preprocessed))
            {
                made = CSharpPropertyPass.Copy(stream, project, [.. captures.Select(capture => capture.Capture)]);
            }

            IReadOnlyList<string> asked = [.. made.Asked, .. finals];
            fileSystem.WriteAtomic(copy, stream => stream.Write(Encoding.UTF8.GetBytes(made.Text)), cancellationToken);

            var (json, why) = await MsbuildAsync(copy, carried, [MSBuildResponseFiles.Set("TargetFramework", framework), .. DesignProperties], cancellationToken, Path.GetDirectoryName(project), of: project, listed: [.. asked.Append("MSBuildProjectFullPath").Select(name => $"-getProperty:{name}")], asGiven: asGiven).ConfigureAwait(false);

            if (why is not null)
            {
                return listed with { Uncaptured = $"{UncapturedSaid}{why}" };
            }

            var answer = json!.Value;
            var said = answer.TryGetProperty("Properties", out var named) ? named : default;

            foreach (var name in asked)
            {
                Work.Step();

                if (Property(said, name) is null)
                {
                    return listed with { Uncaptured = $"{UncapturedSaid}its answer gives no value of '{name}'" };
                }
            }

            var probes = listed.Probes.ToList();
            var unreached = new HashSet<int>();

            foreach (var (probe, capture) in captures)
            {
                Work.Step();

                if (Property(said, $"{CSharpPropertyPass.At}{capture.Index}") != CSharpPropertyPass.Reached)
                {
                    unreached.Add(probe);
                    continue;
                }

                var held = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                for (var input = 0; input < capture.Inputs.Count; input++)
                {
                    held[capture.Inputs[input]] = Property(said, $"{CSharpPropertyPass.At}{capture.Index}_{input}")!;
                }

                probes[probe] = probes[probe] with { AtCall = held };
            }

            return listed with
            {
                Probes = [.. probes.Where((_, at) => !unreached.Contains(at))],
                Values = finals.ToDictionary(name => name, name => Property(said, name)!, StringComparer.OrdinalIgnoreCase),
            };
        }
        finally
        {
            fileSystem.DeleteFile(copy);
        }
    }

    /// <summary>
    /// Each target of a file of the repository's or of a package's that adds a source its build compiles and the design-time build does not run (<see cref="CSharpUnrunTargets.Unrun"/>), said by its name, its file and
    /// the condition it runs under; and each such target making the classes of its resources would run (<see cref="CSharpUnrunTargets.Hung"/>). Asked one evaluation more where one of them may, for what says when each runs.
    /// </summary>
    private async Task<(IReadOnlyList<string>? Unrun, IReadOnlyList<string>? Hung, string? Why)> UnrunAsync(string project, string framework, CSharpUnrunTargets targets, string? dotnet, IReadOnlyList<string> carried, Func<string, string>? asGiven, CancellationToken cancellationToken)
    {
        var paths = PathCase.Nearest(fileSystem, project);

        var classes = targets.MakesClasses(Passed);

        if (targets.Properties(Passed) is not { } properties)
        {
            return ([], classes ? [] : null, null);
        }

        var (json, why) = await MsbuildAsync(project, carried, [MSBuildResponseFiles.Set("TargetFramework", framework), .. DesignProperties], cancellationToken, listed: [.. properties.Append("Language").Select(name => $"-getProperty:{name}")], asGiven: asGiven).ConfigureAwait(false);

        if (json is not { } answered)
        {
            return (null, null, why);
        }

        var said = answered.TryGetProperty("Properties", out var named) ? named : default;
        return ([.. targets.Unrun(Passed, ValueOf)
            .Select(target => $"what the target '{target.Name}' of '{target.File}' adds{(target.Condition.Length > 0 ? $", where {target.Condition}" : string.Empty)}, which its build runs before it compiles and a sync does not")],
            classes ? [.. targets.Hung(ResourceTargets, Passed, ValueOf).Select(target => $"the target '{target.Name}' of '{target.File}'")] : null, null);

        string ValueOf(string name) => Property(said, name) ?? string.Empty;

        bool Passed(string file) => dotnet is { Length: > 0 } && Under(file, dotnet, paths);
    }

    /// <summary>What begins why what each property a probe of the property pass reads held where it is made is not told (<see cref="CSharpPreprocessed.Uncaptured"/>), what the build tool said after it.</summary>
    internal const string UncapturedSaid = "its evaluation looks with what each property held where its property pass reads it, which the copy of that pass the build tool evaluates did not tell: ";

    /// <summary>
    /// What a preprocessed project (<c>-pp</c>, MSBuild's <c>Preprocessor</c>) lists: every item type it declares - the name of
    /// each element under an <c>ItemGroup</c>, in a target or not, whatever its condition, and each <c>ItemName</c> of a
    /// task's <c>Output</c> - each once, its case ignored, in order, but an <c>ItemName</c> made through a value of its
    /// build's, which is listed apart as it is written, once, in order (<see cref="CSharpItemNames"/>), with each item type
    /// whose items' metadata it reads among the types; each file it names, as the comment that opens each import names
    /// it (a line of <c>=</c> above and below, its path last before the lower one) and the one naming the project itself, in
    /// the order named; and what its evaluation looks at on the disk to decide what it imports, beside the file each is
    /// written in - each import's tag's and each import group's condition, each import that resolved to none or by a
    /// wildcard, and the condition and value of each property outside a target (<see cref="CSharpProbes"/>), the file each
    /// stands in told by the comments that open and close each import; and each property it sets outside a target, in the
    /// evaluation's order, with what it is made of and the condition it stands under - an import's, an import group's, a
    /// property group's, a <c>When</c>'s, beside those before it in its <c>Choose</c> (<see cref="CSharpPreprocessed.Sets"/>);
    /// and each property its evaluation reads outside a target, where the build tool reads it, and each a target reads - its
    /// attributes and what it holds - once every property is set (<see cref="CSharpPreprocessed.Reads"/>) - read once, linear
    /// in its text.
    /// </summary>
    /// <param name="text">The preprocessed project.</param>
    /// <exception cref="XmlException">It is no XML.</exception>
    public static CSharpPreprocessed Preprocessed(Stream text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var types = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var computed = new List<string>();
        var made = new HashSet<string>(StringComparer.Ordinal);
        var imports = new List<string>();
        var named = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>();
        var probes = new List<CSharpProbe>();
        var sets = new List<(string Name, string In, string Condition, StringBuilder Value, int Under)>();
        var conditions = new List<CSharpCondition>();
        var under = new Stack<int>();
        var chosen = new Stack<int>();
        var tracked = new CSharpImportFiles();
        var targets = 0;
        var ordered = new CSharpUnrunTargets();
        var reads = new List<CSharpRead>();
        string? unkeyed = null;
        var items = 0;
        var asking = new HashSet<(string Expression, string In)>();
        var sited = new HashSet<(string Expression, CSharpSite Site)>();
        var places = new Stack<(int Line, int Position)>();

        // Each list a list's Exists asks of its own items outside a target, with the item element it stands in - its own, or
        // the one whose metadata it is; -1 outside one, a property's value read where it is used - and each Remove of a list
        // with its own, a target's after every one; why one is no path the tool can watch; the item elements outside a target
        // so far, and the one read now.
        var looks = new List<(string List, int Order)>();
        var removes = new List<(string List, string In, string Text, int Order, bool ByMetadata)>();
        string? unlooked = null;
        var elements = 0;
        var looking = -1;

        // Read as text, so the encoding its declaration names is never looked up.
        using var unread = new StreamReader(text, detectEncodingFromByteOrderMarks: true);
        using var reader = XmlReader.Create(unread, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        var lines = (IXmlLineInfo)reader;

        while (reader.Read())
        {
            Work.Step();
            var current = tracked.Current;

            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    if (reader.LocalName == "Target" && targets == 0)
                    {
                        ordered.Open(reader, current);
                    }

                    if (string.Equals(reader.LocalName, StronglyTyped, StringComparison.OrdinalIgnoreCase) || reader.GetAttribute(StronglyTyped) is not null
                        || reader.GetAttribute("AdditionalMetadata")?.Contains(StronglyTyped, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        ordered.Classes(current);
                    }

                    if (open.TryPeek(out var parent) && parent == "ItemGroup")
                    {
                        if (targets > 0 && string.Equals(reader.LocalName, "Compile", StringComparison.OrdinalIgnoreCase) && reader.GetAttribute("Include") is not null)
                        {
                            ordered.Adds();
                        }

                        types.Add(reader.LocalName);
                        looking = targets == 0 ? ++elements : int.MaxValue;

                        if (reader.GetAttribute("Remove") is { Length: > 0 } remove)
                        {
                            removes.Add((reader.LocalName, current, remove, looking, reader.GetAttribute("MatchOnMetadata") is { Length: > 0 }));
                        }
                    }
                    else if (open.Count < 2 || open.ElementAt(1) != "ItemGroup")
                    {
                        looking = -1;
                    }

                    // Each property its attributes read outside a target: an item's, an item group's, an item definition's and
                    // a task's use once every property is set, the others where they stand.
                    var phase = items > 0 || reader.LocalName is "ItemGroup" or "ItemDefinitionGroup" or "UsingTask" ? int.MaxValue : sets.Count;

                    // Where a probe its property pass reads is made, by the element it stands in: a property's condition, a
                    // property group's, a When's - the rest read once every property is set.
                    var here = (lines.LineNumber, lines.LinePosition);
                    CSharpSite? site = phase == int.MaxValue ? null
                        : parent == "PropertyGroup" ? new(here.LineNumber, here.LinePosition, CSharpPlace.Condition)
                        : reader.LocalName == "PropertyGroup" ? new(here.LineNumber, here.LinePosition, CSharpPlace.Before)
                        : reader.LocalName == "When" ? new(here.LineNumber, here.LinePosition, CSharpPlace.When)
                        : null;

                    // What decides which files it imports is its properties, outside a target: the condition of each property
                    // group, each property and each When, each look made where the pass reads it.
                    if (targets == 0 && (reader.LocalName is "PropertyGroup" or "When" || parent == "PropertyGroup") && reader.GetAttribute("Condition") is { Length: > 0 } condition)
                    {
                        CSharpProbes.Calls(condition, current, probes, condition: true, site);
                    }

                    if (targets == 0 && reader.LocalName != "Target" && reader.MoveToFirstAttribute())
                    {
                        do
                        {
                            Note(reader.Value, phase, site, reader.Name == "Condition");
                        }
                        while (reader.MoveToNextAttribute());

                        reader.MoveToElement();
                    }
                    else if (reader.MoveToFirstAttribute())
                    {
                        // A target's attributes and each of what it holds: read as it runs, once every property is set.
                        do
                        {
                            Targeted(reader.Value, reader.Name == "Condition");
                        }
                        while (reader.MoveToNextAttribute());

                        reader.MoveToElement();
                    }

                    // Each property it sets outside a target, in the evaluation's order, in the file it is set in, with what it is
                    // made of - its own condition and its value, apart - and the condition it stands under: what tells the properties the
                    // tree can change (CSharpListingProbes.Expand).
                    var context = Standing();

                    if (targets == 0 && parent == "PropertyGroup")
                    {
                        sets.Add((reader.LocalName, current, reader.GetAttribute("Condition") ?? string.Empty, new StringBuilder(), context));
                    }

                    if (reader.LocalName == "Output" && reader.GetAttribute("ItemName") is { Length: > 0 } item)
                    {
                        if (string.Equals(item, "Compile", StringComparison.OrdinalIgnoreCase))
                        {
                            ordered.Adds();
                        }

                        if (!CSharpItemNames.Computed(item))
                        {
                            types.Add(item);
                        }
                        else if (made.Add(item))
                        {
                            computed.Add(item);
                            types.UnionWith(CSharpItemNames.ItemsRead(item));
                        }
                    }

                    if (!reader.IsEmptyElement)
                    {
                        open.Push(reader.LocalName);
                        places.Push(here);
                        targets += reader.LocalName == "Target" ? 1 : 0;
                        items += targets == 0 && reader.LocalName is "ItemGroup" or "ItemDefinitionGroup" or "UsingTask" ? 1 : 0;
                        under.Push(Opened(reader.LocalName, reader.GetAttribute("Condition"), context));
                    }

                    break;

                case XmlNodeType.EndElement:
                    var closed = open.Pop();
                    items -= targets == 0 && closed is "ItemGroup" or "ItemDefinitionGroup" or "UsingTask" ? 1 : 0;
                    targets -= closed == "Target" ? 1 : 0;
                    under.TryPop(out _);
                    places.TryPop(out _);

                    if (closed == "Choose")
                    {
                        chosen.TryPop(out _);
                    }

                    break;

                // A property's value outside a target, which an import's path or condition may read, and which it is made of.
                case XmlNodeType.Text or XmlNodeType.CDATA when targets == 0 && open.Count >= 2 && open.ElementAt(1) == "PropertyGroup":
                    // Read as its own property is set: before it, where it stands in its group, where its condition holds.
                    CSharpSite? valued = places.TryPeek(out var property) ? new(property.Line, property.Position, CSharpPlace.Value) : null;
                    CSharpProbes.Calls(reader.Value, current, probes, condition: false, valued);

                    if (sets.Count > 0)
                    {
                        sets[^1].Value.Append('\n').Append(reader.Value);
                    }

                    Note(reader.Value, sets.Count - 1, valued);
                    break;

                // Any other text outside a target - an item's metadata - read once every property is set, or where it stands.
                case XmlNodeType.Text or XmlNodeType.CDATA when targets == 0:
                    Note(reader.Value, items > 0 ? int.MaxValue : sets.Count, null);
                    break;

                // Text in a target - a property's value, an item's metadata - read as it runs, once every property is set.
                case XmlNodeType.Text or XmlNodeType.CDATA:
                    Targeted(reader.Value);
                    break;

                // A comment between two lines of '=' opens an import - its tag, in the file it stands in, then the file what
                // follows is written in - or closes one, back in the file it stands in; any other is a tag the preprocessor
                // writes whole - an import that resolved to none, an import group's - or a comment of the project's.
                case XmlNodeType.Comment:
                    var (tag, file) = CSharpImportFiles.Separated(reader.Value);

                    if (tag == "</Import>")
                    {
                        under.TryPop(out _);
                    }
                    else
                    {
                        CSharpProbes.Tag(tag ?? reader.Value, current, probes, (lines.LineNumber, lines.LinePosition));

                        // An import's tag and an import group's, taken or not, read where they stand - as the build tool reads
                        // its attributes, which the preprocessor writes in the comment as their XML: its condition, and the rest
                        // where that holds.
                        if ((tag ?? reader.Value.Trim()) is var importing && importing.StartsWith("<Import", StringComparison.Ordinal))
                        {
                            var (guard, rest) = CSharpPropertyPass.Guarded(importing);
                            Note(rest, sets.Count, new(lines.LineNumber, lines.LinePosition, CSharpPlace.Imported));
                            Note(guard ?? string.Empty, sets.Count, new(lines.LineNumber, lines.LinePosition, CSharpPlace.Before), condition: true);
                        }

                        // An import group the preprocessor writes as a comment opens, and closes, what stands under its condition.
                        if (reader.Value.Trim() is var written && (written == "<ImportGroup>" || (written.StartsWith("<ImportGroup ", StringComparison.Ordinal) && !written.EndsWith("/>", StringComparison.Ordinal))))
                        {
                            under.Push(Opened("ImportGroup", CSharpProbes.Attribute(written, "Condition"), Standing()));
                        }
                        else if (written == "</ImportGroup>")
                        {
                            under.TryPop(out _);
                        }
                    }

                    tracked.Move(tag, file);

                    if (file is not null)
                    {
                        if (tag is not (null or "</Import>"))
                        {
                            under.Push(Opened("Import", CSharpProbes.Attribute(tag, "Condition"), Standing()));
                        }

                        if (named.Add(file))
                        {
                            imports.Add(file);
                        }
                    }

                    break;
            }
        }

        // Each list a list's Exists asks of, once, its case ignored, from its first look, with each Remove of it after - a
        // target's after every one - by the file it stands in and as written: what the listing makes paths of
        // (CSharpProbes.Made), each answer's items beside (CSharpProbes.Looked); one of them that names no paths the answer
        // tells, why it is never kept. Each list is asked
        // of the design-time build among the types. A step a look and a Remove.
        var removing = removes.ToLookup(remove => remove.List, StringComparer.OrdinalIgnoreCase);
        var asked = new List<string>();

        foreach (var look in looks.GroupBy(look => look.List, StringComparer.OrdinalIgnoreCase))
        {
            Work.Step();

            var first = look.Min(each => each.Order);
            var parts = new List<string> { look.Key };

            foreach (var remove in removing[look.Key].Where(remove => remove.Order > first))
            {
                Work.Step();

                if (CSharpProbes.Unremoved(remove.Text, remove.ByMetadata, remove.Order == int.MaxValue) is { } why)
                {
                    unlooked ??= $"its evaluation asks whether each item of '{look.Key}' is there, and a Remove of it after names '{remove.Text}': {why}";
                }

                parts.Add(remove.In);
                parts.Add(remove.Text);
            }

            types.Add(look.Key);
            asked.Add(CSharpProbes.Join(parts));
        }

        return new([.. types], imports, computed)
        {
            Probes = probes,
            Sets = [.. sets.Select(set => new CSharpSet(set.Name, set.In, set.Condition, set.Value.ToString(), set.Under))],
            Conditions = conditions,
            Reads = reads,
            Unkeyed = unkeyed,
            Looks = asked,
            Unlooked = unlooked,
            Targets = ordered,
        };

        // The condition what stands open - an import's, an import group's, a property group's - stands its content under:
        // that, where it has one, else the one it stands under itself (standing); of a When, its condition beside the one
        // before it in its Choose, and of an Otherwise, none beside the last When's, as the build reads each only where those
        // before it are false.
        int Opened(string name, string? condition, int standing)
        {
            switch (name)
            {
                case "Choose":
                    chosen.Push(standing);
                    return standing;

                case "When" or "Otherwise":
                    conditions.Add(new(name == "When" ? condition ?? string.Empty : string.Empty, chosen.TryPop(out var before) ? before : standing));
                    chosen.Push(conditions.Count - 1);
                    return conditions.Count - 1;

                case "Import" or "ImportGroup" or "PropertyGroup" when condition is { Length: > 0 }:
                    conditions.Add(new(condition, standing));
                    return conditions.Count - 1;

                default:
                    return standing;
            }
        }

        // The condition what is read now stands under; -1 where none.
        int Standing() => under.TryPeek(out var at) ? at : -1;

        // What text written in a target in the current file reads of the build's properties and its environment - each property,
        // each environment variable a function reads - read as the target runs, after every definition: what an environment
        // variable no file settles gives the build, which keys the listing as a read outside a target does (CSharpListingProbes.Unset).
        // Nothing else a target calls decides what is imported or listed: its answer is the design-time build's own. A
        // condition is read as MSBuild's condition scanner cuts it.
        void Targeted(string text, bool condition = false)
            => CSharpFunctions.Read(text, name => reads.Add(new(name, tracked.Current, int.MaxValue)), _ => { }, condition: condition);

        // What text written in the current file reads, read after the definitions before at - each property, each environment
        // variable a function reads - the first function it calls whose answer no state the tool keys tells, and each whole
        // value a call of the machine stands in (CSharpFunctions.Read): a probe of it once a file, but one its property pass
        // makes at site, made of a property that is not one value wherever it is read, a probe of it once a site, captured
        // there (CSharpPropertyPass.Constant); and each function of a list's that looks at the disk: a list's Exists of its own
        // items, looked at from the item element read now; else - an Exists of what its functions made, a time - why none can be.
        // A condition is read as MSBuild's condition scanner cuts it.
        void Note(string text, int at, CSharpSite? site, bool condition = false)
            => CSharpFunctions.Read(
                text,
                name => reads.Add(new(name, tracked.Current, at)),
                call => unkeyed ??= call,
                expression =>
                {
                    var probe = CSharpProbes.Placed(new(CSharpProbeKind.Machine, expression, null, tracked.Current), site);

                    if (probe.Site is { } placed ? sited.Add((expression, placed)) : asking.Add((expression, tracked.Current)))
                    {
                        probes.Add(probe);
                    }
                },
                call =>
                {
                    if (call is { Kind: CSharpProbeKind.Items, Own: true })
                    {
                        looks.Add((call.List, looking));
                    }
                    else
                    {
                        unlooked ??= call.Kind == CSharpProbeKind.Items
                            ? $"its evaluation calls '{call.Written}' of what a function or a transform made of the items of '{call.List}', whose paths no list the build tool's answer gives tells"
                            : $"its evaluation reads '{call.Written}' of {(call.List.Length > 0 ? $"the items of '{call.List}'" : "an item")}, a time of what is at a path, which no state of a path the tool keeps tells";
                    }
                },
                condition);
    }

    /// <summary>
    /// What an answer of the machine that <paramref name="moves"/> moves stands on as it is now, for the build tool started in
    /// <paramref name="folder"/>: the SDK it would be and what stands in that SDK's folder, the <c>dotnet</c> that starts it, the whole environment
    /// it is given, whether it is held inside the isolation, and what <paramref name="moves"/> names. Never a time: two that are alike are answered
    /// alike. <see langword="null"/> where any of it cannot be told, and the answer is then asked.
    /// </summary>
    /// <param name="folder">Where the build tool is started.</param>
    /// <param name="moves">What moves the answer.</param>
    /// <param name="cancellationToken">Stops the ask which SDK it is.</param>
    internal async Task<string?> StandsOnAsync(string folder, CSharpMovedBy moves, CancellationToken cancellationToken)
    {
        if (_through is not { } through || (await through.SdkOf(folder, cancellationToken).ConfigureAwait(false)).Folder is not { } sdk || runner.Locate(Dotnet, folder).Path is not { } dotnet || !Path.IsPathFullyQualified(dotnet))
        {
            return null;
        }

        try
        {
            var held = GraphToolchain.Held(new ProcessRequest { FileName = Dotnet, WorkingDirectory = folder, Environment = _environment });
            var stands = new StringBuilder().Append(sdk).Append('\0').Append(dotnet).Append('\0').Append(held.Isolation is null).Append('\n');

            // The one a link of PATH's leads to too.
            foreach (var root in new[] { dotnet, fileSystem.ResolveLinks(dotnet) }.Select(program => Path.GetDirectoryName(program)!).Distinct(StringComparer.Ordinal))
            {
                Listed(root);

                // What starts an SDK, and the runtimes it may run on: an installed one is a name there, and moves none of the root's.
                Listed(Path.Combine(root, "host", "fxr"));
                Listed(Path.Combine(root, "shared", "Microsoft.NETCore.App"));
            }

            Listed(sdk);

            foreach (var (name, value) in runner.Sees(held.Environment).OrderBy(variable => variable.Key, StringComparer.Ordinal))
            {
                Work.Step();

                // The two the platform SDKs are looked for in place of the folders below.
                if (moves == CSharpMovedBy.PlatformSdks && name.StartsWith("MSBUILD", EnvironmentVariables.ConfiguredComparison) && name.Contains("SDKREFERENCEDIRECTORY", EnvironmentVariables.ConfiguredComparison))
                {
                    return null;
                }

                stands.Append(name).Append('=').Append(value).Append('\0');
            }

            return moves switch
            {
                CSharpMovedBy.Culture => Cultured() ? FileContentHash.OfText(stands.ToString()) : null,
                CSharpMovedBy.PlatformSdks => PlatformSdks() ? FileContentHash.OfText(stands.ToString()) : null,
                _ => FileContentHash.OfText(stands.ToString()),
            };

            void Listed(string directory, int below = 0)
            {
                Work.Step();
                stands.Append('\n').Append(directory).Append('\n');

                if (!fileSystem.IsDirectoryOrUnlooked(directory))
                {
                    return;
                }

                var (files, directories) = fileSystem.ListWritten(directory);

                foreach (var file in files.OrderBy(file => file.Path, StringComparer.Ordinal))
                {
                    Work.Step();
                    stands.Append(Path.GetFileName(file.Path)).Append('\0').Append(file.Length).Append('\0').Append(file.LastWriteTimeUtc.Ticks).Append('\n');
                }

                foreach (var directoryBelow in directories.Order(StringComparer.Ordinal))
                {
                    if (below > 0)
                    {
                        Listed(directoryBelow, below - 1);
                    }
                    else
                    {
                        stands.Append(directoryBelow).Append('\n');
                    }
                }
            }

            // What the system makes a new process's culture of, where no variable does.
            bool Cultured()
            {
                if (OperatingSystem.IsMacOS())
                {
                    foreach (var preferences in new[] { "/Library/Preferences", "/Library/Managed Preferences", Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "Library", "Preferences") }
                        .SelectMany(folder => new[] { folder, Path.Combine(folder, "ByHost") }).Where(fileSystem.IsDirectoryOrUnlooked)
                        .SelectMany(folder => fileSystem.ListWritten(folder).Files.Select(file => file.Path)).Where(file => Path.GetFileName(file).StartsWith(".GlobalPreferences", StringComparison.Ordinal))
                        .Order(StringComparer.Ordinal))
                    {
                        Work.Step();
                        stands.Append(preferences).Append('\0').Append(FileContentHash.Of(fileSystem.ReadAllBytes(preferences))).Append('\n');
                    }
                }

                return UserLanguage.All(key => Kept(key)) && Kept(@"Control Panel\Desktop", name => name.StartsWith("PreferredUILanguages", StringComparison.OrdinalIgnoreCase));
            }

            bool Kept(string key, Func<string, bool>? named = null)
            {
                if (RegistryBelow(key) is not { } values)
                {
                    return false;
                }

                foreach (var (place, name, text) in values.Where(value => named?.Invoke(value.Name) ?? true))
                {
                    Work.Step();
                    stands.Append(place).Append('\0').Append(name).Append('\0').Append(text).Append('\n');
                }

                return true;
            }

            // Where MSBuild finds them: two folders of the machine and the user, and what the registry names, an SDK's own folder among it.
            bool PlatformSdks()
            {
                const string Sdks = @"SOFTWARE\Microsoft\Microsoft SDKs";

                if (!Kept(Sdks))
                {
                    return false;
                }

                foreach (var installed in RegistryBelow(Sdks)!.Select(value => value.Text).Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    Listed(installed);
                }

                // A link there leads where no listing of the folder tells.
                foreach (var root in PlatformSdkRoots.Concat(RegistryBelow(Sdks)!.Select(value => value.Text).Where(Path.IsPathFullyQualified).Select(installed => Path.Combine(installed, "Platforms"))).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (fileSystem.IsDirectoryOrUnlooked(root) && fileSystem.EnumerateDirectoryLinks(root).Any())
                    {
                        return false;
                    }

                    Listed(root, below: 2);
                }

                return true;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The keys Windows keeps the culture of a user's new process and the languages it speaks to them in, a policy's among them; none elsewhere, where the registry holds nothing.</summary>
    private static readonly string[] UserLanguage =
        [@"Control Panel\International", @"Control Panel\Desktop\MuiCached", @"Control Panel\Desktop\LanguageConfiguration", @"SOFTWARE\Policies\Microsoft\MUI\Settings", @"SOFTWARE\Policies\Microsoft\Control Panel\Desktop"];

    /// <summary>Where MSBuild looks for platform SDKs beside what the registry names: a folder of the user's and one of the machine's.</summary>
    internal IReadOnlyList<string> PlatformSdkRoots { get; init; } =
        [.. new[] { System.Environment.SpecialFolder.LocalApplicationData, System.Environment.SpecialFolder.ProgramFilesX86 }.Select(System.Environment.GetFolderPath).Where(root => root.Length > 0).Select(root => Path.Combine(root, "Microsoft SDKs"))];

    /// <summary>What the registry holds below a key (<see cref="PlatformRegistry.Below"/>).</summary>
    internal Func<string, IReadOnlyList<(string Place, string Name, string Text)>?> RegistryBelow { get; init; } = PlatformRegistry.Below;

    /// <summary>
    /// The build tool's environment as it would be started now (<see cref="Variables(IReadOnlyDictionary{string, string?})"/>
    /// of what the runner that starts it says it sees, <see cref="IProcessRunner.Sees"/>): what keys a listing by what no file sets (<see cref="CSharpItemTypes.Unset"/>).
    /// </summary>
    internal IReadOnlyDictionary<string, string> Variables() => Variables(runner.Sees(_environment));

    /// <summary>
    /// The environment <paramref name="environment"/> a build tool sees, by each name in any case - as it reads
    /// a property of a variable - with each variable so named and its value, in order, told in a line: what the runner gives
    /// a child (<see cref="IProcessRunner.Sees"/>, the one reading of it, a setting reaching each spelling a name has where
    /// the system tells spellings apart) as MSBuild's properties (<see cref="EnvironmentVariables.AsProperties"/>), each
    /// secret-shaped name left out - the build tool is started without it
    /// (<see cref="ResolverChildren.Environment"/>), and its value is never kept. Read once of the environment as it stands,
    /// a step a variable.
    /// </summary>
    /// <param name="environment">What the build tool sees.</param>
    internal static IReadOnlyDictionary<string, string> Variables(IReadOnlyDictionary<string, string?> environment)
        => EnvironmentVariables.AsProperties(Work.Each(environment).Where(variable => !AgentChildEnvironment.SecretShaped(variable.Key)))
            .ToDictionary(
                named => named.Key,
                named => string.Join('\0', named.Select(variable => $"{variable.Key}={variable.Value}")),
                EnvironmentVariables.ConfiguredNames);

    /// <summary>
    /// Whether the full path <paramref name="path"/> is <paramref name="folder"/> or below it, as the tree's file system
    /// compares paths (<paramref name="paths"/>: <see cref="PathCase.In"/> of the tree's root, the listing's own rule;
    /// <see cref="CSharpBinder.PathOf(string, string, StringComparer)"/>) - never as the system the tool runs on does. The one
    /// owner of which files are the toolset's, which an item names in the tree, and which a probe points into it at - a
    /// probe built on the tree's root itself pointing into the tree as one built below it does.
    /// </summary>
    /// <param name="path">The path, whole.</param>
    /// <param name="folder">The folder, whole.</param>
    /// <param name="paths">How the tree's file system compares paths.</param>
    internal static bool Under(string path, string folder, StringComparer paths)
        => CSharpBinder.PathOf(folder, path, paths) is not null
            || (path.Length > 0 && paths.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))));

    /// <summary>
    /// What the build tool answers of each whole value a call of the machine stands in of <paramref name="asked"/>
    /// (<see cref="CSharpFunctions.Machine"/>: the value, and what the project's answer gave each property it reads), by each:
    /// one plain project written at <paramref name="file"/> - each value that of a property of its own, each property it
    /// reads one of its own holding the project's value, written so the build tool reads it back as it is
    /// (<see cref="MSBuildArguments.Escaped"/>) - evaluated by the build tool started from <paramref name="folder"/>, a
    /// project's of the toolset, whose global.json chooses the build tool its projects are evaluated by, told to call any
    /// function a property names (<see cref="AllFunctions"/>), so the culture it runs in is answered too, reading no response
    /// file of its own and given none's switches: each property a call reads is its own, holding the project's value, and
    /// no switch a response file gives an evaluation (<see cref="MSBuildResponseFiles.Evaluation"/>) reaches what a
    /// property function answers but through one; every value asked of it by a response file, two or more so its answer is
    /// JSON. A value whose call throws is its own answer - what the build
    /// tool said at its line of the project, past its place and its code, each property of the project's own named as the
    /// call reads it (<see cref="Throws"/>) - and the project is evaluated again without it, each other keeping its number:
    /// a run more than the values that throw, none more where none is left. Each value is answered on its own: where the
    /// build tool fails at no value's line - as it refuses a function it does not make available to a property
    /// (<c>MSB4185</c>), naming no line - each value left is asked again alone, so a value it will not answer leaves only
    /// itself unanswered, saying why, and each other is answered; as is one its answer gives no value of. Work linear in
    /// what is asked: a run more than the values that throw, and one a value where a run fails at no value's line.
    /// </summary>
    /// <param name="folder">The folder of a project of the toolset.</param>
    /// <param name="file">Where the project is written, the same each time for the toolset, so a value made of its place is made alike.</param>
    /// <param name="asked">What is asked, each a probe of the machine as a listing keeps it.</param>
    /// <param name="cancellationToken">Stops the build tool.</param>
    internal async Task<IReadOnlyDictionary<string, (string? Answer, string? Why)>> MachineAsync(string folder, string file, IReadOnlyList<string> asked, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentNullException.ThrowIfNull(asked);

        var answers = new Dictionary<string, (string? Answer, string? Why)>(StringComparer.Ordinal);
        var groups = new Stack<SortedSet<int>>();
        var parts = asked.Select(each => CSharpProbes.Parts(each[CSharpFunctions.Machine.Length..])).ToList();
        var inputs = parts.Select(each => CSharpFunctions.Inputs(each[0])).ToList();
        var response = Path.Combine(GraphToolchain.AskedIn(fileSystem), $"dssharness-machine-{Guid.NewGuid():N}.rsp");
        var machine = new Dictionary<string, string?>(_environment, _environment.Comparer) { [AllFunctions] = "1" };

        if (asked.Count > 0)
        {
            groups.Push(new SortedSet<int>(Enumerable.Range(0, asked.Count)));
        }

        try
        {
            fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);

            while (groups.TryPop(out var left))
            {
                while (left.Count > 0)
                {
                    var (project, lines, at) = Written(left);
                    fileSystem.WriteAtomic(file, stream => stream.Write(Encoding.UTF8.GetBytes(project)), cancellationToken);
                    fileSystem.WriteAtomic(response, stream => stream.Write(Encoding.UTF8.GetBytes(lines)), cancellationToken);

                    var (json, why) = await MsbuildAsync(file, [], [$"@{response}"], cancellationToken, folder, machine).ConfigureAwait(false);

                    // A value whose call throws fails the evaluation at its own line: that is its answer, and the rest are asked
                    // again without it.
                    if (why is not null && Thrown(why, file, at) is ({ } thrower, { } said))
                    {
                        for (var input = inputs[thrower].Count - 1; input >= 0; input--)
                        {
                            Work.Step();
                            said = said.Replace($"{MachineProperty}{thrower}_{input}", inputs[thrower][input], StringComparison.Ordinal);
                        }

                        answers[asked[thrower]] = (Throws + said, null);
                        left.Remove(thrower);
                        continue;
                    }

                    // A failure at no value's line is a lone value's own; of more, it tells not whose it is - a function the build
                    // tool will not call fails the whole evaluation naming no line - so each is asked again alone.
                    if (why is not null)
                    {
                        if (left.Count == 1)
                        {
                            answers[asked[left.Min]] = (null, why);
                        }
                        else
                        {
                            foreach (var each in left.Reverse())
                            {
                                Work.Step();
                                groups.Push([each]);
                            }
                        }

                        break;
                    }

                    var answer = json!.Value;
                    var named = answer.TryGetProperty("Properties", out var values) ? values : default;

                    foreach (var each in left)
                    {
                        Work.Step();
                        answers[asked[each]] = Property(named, $"{MachineProperty}{each}") is { } value ? (value, null) : (null, $"its answer gives no value of '{parts[each][0]}'");
                    }

                    break;
                }
            }

            return answers;
        }
        finally
        {
            fileSystem.DeleteFile(file);
            fileSystem.DeleteFile(response);
        }

        // The plain project of what is left, each keeping its number, the response file asking each, and the line each value's
        // property opens at.
        (string Project, string Lines, Dictionary<int, int> At) Written(SortedSet<int> left)
        {
            var project = new StringBuilder("<Project>\n  <PropertyGroup>\n");
            var lines = new StringBuilder();
            var at = new Dictionary<int, int>();
            var line = 3;

            foreach (var each in left)
            {
                var expression = parts[each][0];
                var read = inputs[each];
                var own = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                for (var input = 0; input < read.Count; input++)
                {
                    own[read[input]] = $"{MachineProperty}{each}_{input}";
                    Defined(own[read[input]], MSBuildArguments.Escaped(input + 1 < parts[each].Count ? parts[each][input + 1] : string.Empty));
                }

                // Each property it reads renamed its own, whose value is the project's: none of the plain project's - its place,
                // a reserved name - is read in its stead.
                var renamed = new StringBuilder(expression.Length);
                var from = 0;

                foreach (var (start, end) in CSharpFunctions.Named(expression))
                {
                    renamed.Append(expression, from, start - from).Append(own[expression[start..end]]);
                    from = end;
                }

                at[line] = each;
                Defined($"{MachineProperty}{each}", renamed.Append(expression, from, expression.Length - from).ToString());
                lines.Append("-getProperty:").Append(MachineProperty).Append(each).Append('\n');
            }

            project.Append("  </PropertyGroup>\n</Project>\n");
            lines.Append("-getProperty:MSBuildProjectFullPath\n");
            return (project.ToString(), lines.ToString(), at);

            // A property of the plain project, its value written as XML holds it, and the line the next opens at.
            void Defined(string name, string value)
            {
                var escaped = System.Security.SecurityElement.Escape(value);
                project.Append("    <").Append(name).Append('>').Append(escaped).Append("</").Append(name).Append(">\n");
                line += 1 + escaped.Count(character => character == '\n');
            }
        }
    }

    /// <summary>What begins the answer of a value of the machine whose call throws, before what the build tool said of it (<see cref="CSharpProjects.MachineAsync"/>).</summary>
    internal const string Throws = "throws: ";

    /// <summary>
    /// The first error of <paramref name="why"/> - what the build tool said, each error line apart (<see cref="ResolverChildren.Said"/>)
    /// - of the form <c>file(line,column): error code: said</c> at a line of the project <paramref name="file"/> that
    /// <paramref name="at"/> names a value's: that value's number, and what it said, but a project the console names after it
    /// (<c> [file]</c>); none where no error is at a value's line. Read once, linear in it.
    /// </summary>
    private static (int? Value, string? Said) Thrown(string why, string file, IReadOnlyDictionary<int, int> at)
    {
        var marker = file + "(";
        const string Error = "): error ";

        for (var start = why.IndexOf(marker, StringComparison.Ordinal); start >= 0; start = why.IndexOf(marker, start + marker.Length, StringComparison.Ordinal))
        {
            Work.Step();

            var digits = start + marker.Length;
            var end = Digits(digits);

            if (end == digits || end >= why.Length || why[end] != ',' || !int.TryParse(why.AsSpan(digits, end - digits), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var line) || !at.TryGetValue(line, out var value))
            {
                continue;
            }

            var closed = Digits(end + 1);

            if (!why.AsSpan(closed).StartsWith(Error, StringComparison.Ordinal) || why.IndexOf(": ", closed + Error.Length, StringComparison.Ordinal) is not (> 0 and var coded))
            {
                continue;
            }

            var next = why.IndexOf("; " + marker, coded, StringComparison.Ordinal);
            var said = why[(coded + 2)..(next < 0 ? why.Length : next)];
            var named = $" [{file}]";
            return (value, said.EndsWith(named, StringComparison.Ordinal) ? said[..^named.Length] : said);
        }

        return (null, null);

        int Digits(int from)
        {
            while (from < why.Length && char.IsAsciiDigit(why[from]))
            {
                Work.Step();
                from++;
            }

            return from;
        }
    }

    /// <summary>What the name of each property of the plain project a call of the machine is asked by begins with (<see cref="MachineAsync"/>).</summary>
    internal const string MachineProperty = "_DssHarnessMachine";

    /// <summary>
    /// The variable that has the build tool call any function a property names (MSBuild's <c>Traits.EnableAllPropertyFunctions</c>),
    /// set to <c>1</c> for the evaluation of the plain project a call of the machine is asked by (<see cref="MachineAsync"/>)
    /// and for no other run: the culture the build tool runs in is asked by <c>CultureInfo.CurrentCulture</c>
    /// (<see cref="CSharpFunctions.Culture"/>), which no SDK's evaluation calls otherwise - only <c>CurrentUICulture</c>,
    /// <c>GetCultureInfo</c> and a new one of <c>CultureInfo</c>'s are among the functions it calls (MSB4185, said of the whole
    /// project, at no value's line) - and every other value asked is a call a project's own evaluation reads.
    /// </summary>
    internal const string AllFunctions = "MSBUILDENABLEALLPROPERTYFUNCTIONS";

    /// <summary>
    /// The build tool's answer to <paramref name="arguments"/> about <paramref name="project"/>, given what its response files
    /// give it first (<paramref name="carried"/>, <see cref="Evaluating"/>), started from <paramref name="from"/> - the
    /// project's own folder where none is given - with <paramref name="environment"/>, the one every child of C#'s toolchain
    /// runs with where none is given: its JSON, or what it said where it failed. A target, or a property's function, that makes a path whole does so from where the system says the folder is, which is
    /// another path than the tree is given by where that leads through a link: each text of the answer, the one program's as a start's, is written by the one the tree and the graph's place are given by
    /// (<paramref name="asGiven"/>, <see cref="CodeGraphTreeRoot.Spelling"/>) here, so whoever reads one of them - an argument, a reference, where a build writes - knows the file by it; as it was answered
    /// where none is given. What the one program leaves of it is said of <paramref name="of"/>, the project of the tree <paramref name="project"/> is a copy of, where it is one.
    /// </summary>
    private async Task<(JsonPart? Json, string? Why)> MsbuildAsync(string project, IReadOnlyList<string> carried, IReadOnlyList<string> arguments, CancellationToken cancellationToken, string? from = null, IReadOnlyDictionary<string, string?>? environment = null, IReadOnlyList<string>? listed = null, string? of = null, Func<string, string>? asGiven = null)
    {
        var folder = from ?? Path.GetDirectoryName(project)!;

        // A question put in variables of its own is a start's: the programs stand in one set of them.
        var app = _apps.At(project);

        if (environment is null && BuildTool is { } tool && await tool.AskAsync(project, carried, arguments, listed ?? [], folder, app, cancellationToken).ConfigureAwait(false) is { } answered)
        {
            return (asGiven is null ? answered : JsonDepth.ParseDocument(JsonDepth.WithTexts(answered.GetRawText(), asGiven)).RootElement, null);
        }

        // No start is given a project that is no file.
        if (app is not null)
        {
            return (null, BuildTool?.Unanswered(project) ?? Unprogrammed);
        }

        var asked = await StartedAsync().ConfigureAwait(false);
        BuildTool?.Started(project, asked.Json is not null, of ?? project);
        return asked;

        async Task<(JsonPart? Json, string? Why)> StartedAsync()
        {
            if (listed is null)
            {
                return await RunAsync(arguments).ConfigureAwait(false);
            }

            var response = Path.Combine(GraphToolchain.AskedIn(fileSystem), $"dssharness-asked-{Guid.NewGuid():N}.rsp");

            try
            {
                fileSystem.WriteAtomic(response, stream => stream.Write(Encoding.UTF8.GetBytes(string.Concat(listed.Select(argument => argument + "\n")))), cancellationToken);
                return await RunAsync([.. arguments, $"@{response}"]).ConfigureAwait(false);
            }
            finally
            {
                if (fileSystem.StandsAtNameOrUnlooked(response))
                {
                    fileSystem.DeleteFile(response);
                }
            }
        }

        async Task<(JsonPart? Json, string? Why)> RunAsync(IReadOnlyList<string> given)
        {
            var (result, failed) = await ResolverChildren.RunAsync(
                runner,
                new ProcessRequest
                {
                    FileName = Dotnet,
                    Arguments = [.. Evaluating(project, carried), .. given],
                    WorkingDirectory = folder,
                    Environment = environment ?? _environment,
                },
                cancellationToken).ConfigureAwait(false);

            if (failed is not null || result is null)
            {
                return (null, failed);
            }

            var output = result.StandardOutput;
            var start = output.IndexOf('{', StringComparison.Ordinal);

            if (start < 0)
            {
                return (null, "it answered no JSON");
            }

            try
            {
                return (JsonDepth.ParseDocument(asGiven is null ? output[start..] : JsonDepth.WithTexts(output[start..], asGiven)).RootElement, null);
            }
            catch (JsonException ex)
            {
                return (null, $"its answer is no JSON: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// What every run of the build tool the graph starts begins with: <paramref name="project"/>, no logo, no build node kept
    /// after it, and none started beside it (<c>-maxcpucount:1</c>): a run asks of one project, and the build tool would start one for each project that one refers to at
    /// once, as many as the machine has processors, each costing more than it gives; no response file read by the build tool itself (<c>-noAutoResponse</c>) - one above the tool's own place, or
    /// a switch of one that names targets, writes a log in the tree or reads nothing an evaluation gives, would - and then
    /// what the project's response files give an evaluation (<paramref name="carried"/>, <see cref="Responded"/>), before
    /// what the run asks, as the build tool reads a response file's switches before its command line's - each property the
    /// run gives of its own spelt as they are (<see cref="MSBuildResponseFiles.Set"/>), so <c>dotnet</c>, which puts the
    /// properties it reads itself ahead of every other argument, passes it after them, and it wins.
    /// </summary>
    private static string[] Evaluating(string project, IReadOnlyList<string> carried)
        => ["msbuild", project, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", .. carried];

    /// <summary>
    /// What the build tool's response files give an evaluation of the project at <paramref name="project"/>, read as the
    /// build tool started from its folder reads them, a variable's value the one each child of the tool's is started with
    /// (<see cref="MSBuildResponseFiles.Evaluation"/>): what each run of it carries, and why that is not told where the build
    /// tool refuses what they give. A file-based app's are none: <c>dotnet</c> builds it with no response file read.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    internal MSBuildResponseFiles.Evaluated Responded(string project)
        => CSharpApps.Is(project) || _apps.At(project) is not null ? new([], null) : MSBuildResponseFiles.Evaluation(fileSystem, project, MSBuildResponseFiles.Variable(runner.Sees(_environment)), system);

    /// <summary>What a restore of the project at <paramref name="project"/> is given beside its own: what the response files give it (<see cref="Responded"/>), or of a file-based app where it is built (<see cref="CSharpApp.Placed"/>).</summary>
    /// <param name="project">The project file's full path.</param>
    internal MSBuildResponseFiles.Evaluated Restoring(string project)
        => _apps.At(_apps.Named(project)) is { } app ? new([], null) { Restored = app.Placed } : Responded(project);

    /// <summary>The file-based apps of the trees asked of.</summary>
    private readonly CSharpApps _apps = new(runner, fileSystem, ResolverChildren.Environment(own, Settings));

    /// <summary>Why a file-based app is not asked where there is no program to ask of its project's text.</summary>
    private const string Unprogrammed = "the project of a file-based app is no file, and nothing here asks MSBuild of one by its text";

    /// <summary>
    /// <paramref name="argument"/> of a command line as the run for the generators is given it, from the project's folder
    /// <paramref name="directory"/>: as it stands, but where the compiler's own parser reads it as giving a reference
    /// <paramref name="given"/> names - then each reference it gives is written again as the build's own compiler task writes
    /// one (<see cref="Referenced"/>), one <paramref name="given"/> names given the file it says in its place, or left out where
    /// it says none.
    /// </summary>
    private static IEnumerable<string> Given(string argument, string directory, IReadOnlyDictionary<string, string?>? given)
    {
        if (given is not { Count: > 0 } || argument is not ['/' or '-', ..])
        {
            return [argument];
        }

        var references = CSharpCommandLineParser.Default.Parse([argument], directory, sdkDirectory: null).MetadataReferences;

        if (!references.Any(reference => given.ContainsKey(Path.GetFullPath(reference.Reference, directory))))
        {
            return [argument];
        }

        return references.SelectMany(reference => given.TryGetValue(Path.GetFullPath(reference.Reference, directory), out var file)
            ? file is null ? [] : Referenced(reference, file)
            : Referenced(reference, reference.Reference));
    }

    /// <summary><paramref name="argument"/> of a command line, each analyzer <paramref name="given"/> names, by its full path, given by the file it says in its place; any other argument as it stands.</summary>
    private static IEnumerable<string> Analyzing(string argument, string directory, IReadOnlyDictionary<string, string?>? given)
    {
        if (given is not { Count: > 0 } || !argument.StartsWith(Analyzer, StringComparison.OrdinalIgnoreCase))
        {
            return [argument];
        }

        var analyzers = CSharpCommandLineParser.Default.Parse([argument], directory, sdkDirectory: null).AnalyzerReferences.Select(analyzer => Path.GetFullPath(analyzer.FilePath, directory)).ToList();

        return analyzers.Exists(given.ContainsKey) ? analyzers.Select(file => Analyzer + Quoted(given.GetValueOrDefault(file) ?? file)) : [argument];
    }

    /// <summary>
    /// <paramref name="argument"/> of a command line, each source, additional file and analyzer configuration it names named whole from the project's folder
    /// <paramref name="directory"/>, as the tree is given; any other argument as it stands. The compiler makes a relative one whole from the folder the system says it runs in, which off Windows
    /// is where the links of the path it was started in lead: a generator would then name a file by another path than the tree's, and the build's analyzer configuration, whose sections name
    /// each file whole, would say nothing of it.
    /// </summary>
    /// <param name="argument">The argument.</param>
    /// <param name="directory">The project's folder.</param>
    /// <param name="configuration">The analyzer configuration the run is given for one, by its full path.</param>
    private static IEnumerable<string> Whole(string argument, string directory, Func<string, string> configuration)
    {
        if (argument is ['/' or '-', ..])
        {
            var option = Named.FirstOrDefault(option => argument.AsSpan(1).StartsWith(option, StringComparison.OrdinalIgnoreCase));

            if (option is null)
            {
                return [argument];
            }

            var line = CSharpCommandLineParser.Default.Parse([argument], directory, sdkDirectory: null);
            return line.AdditionalFiles.Select(file => Path.GetFullPath(file.Path, directory)).Concat(line.AnalyzerConfigPaths.Select(path => configuration(Path.GetFullPath(path, directory))))
                .Select(path => $"/{option}{Quoted(path)}");
        }

        return [argument is [] or ['@', ..] || argument.Contains('\0') ? argument : Path.GetFullPath(argument, directory)];
    }

    /// <summary>
    /// The text of the analyzer configuration <paramref name="text"/> with each section that names a file of the tree by another path than the tree is given by naming it by that one, as the run for the
    /// generators is given the file; null where it stands as it is. Only one that is global names files so: a section of any other is read from the folder it stands in. A step each line.
    /// </summary>
    private static string? Sectioned(string text, bool global, Func<string, string> asGiven)
    {
        var (lines, moved, within) = (text.Split('\n'), false, false);

        for (var at = 0; at < lines.Length; at++)
        {
            Work.Step();
            var line = lines[at].Trim();

            if (line is ['[', .., ']'])
            {
                within = true;

                if (!global)
                {
                    return null;
                }

                if (CSharpRazorVersion.Unsectioned(line[1..^1]) is var named && Path.IsPathFullyQualified(named) && Path.GetFullPath(named) is var full && asGiven(full) is var given && given != full)
                {
                    lines[at] = $"[{CSharpRazorVersion.Section(PathContainment.Forward(given))}]";
                    moved = true;
                }
            }
            else if (!within && line.Split('=', 2) is [var key, var value] && key.Trim().Equals("is_global", StringComparison.OrdinalIgnoreCase))
            {
                global = value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        return moved ? string.Join('\n', lines) : null;
    }

    /// <summary>The options that name files a generator is given, each by its path (<see cref="Whole"/>).</summary>
    private static readonly string[] Named = ["additionalfile:", "analyzerconfig:"];

    /// <summary>
    /// <paramref name="reference"/> written as a compiler command line's arguments, naming <paramref name="file"/>, as the build's
    /// own compiler task writes one (Roslyn's <c>Csc.AddReferencesToCommandLine</c>): <c>/link:</c> where its types are
    /// embedded, else <c>/reference:</c>; once for each of its aliases, as <c>alias=file</c>, but the global one, written with
    /// none.
    /// </summary>
    private static IEnumerable<string> Referenced(CommandLineReference reference, string file)
    {
        var option = reference.Properties.EmbedInteropTypes ? "/link:" : "/reference:";
        var path = Quoted(file);

        return reference.Properties.Aliases.IsDefaultOrEmpty
            ? [option + path]
            : reference.Properties.Aliases.Select(alias => alias == "global" ? option + path : $"{option}{alias}={path}");
    }

    /// <summary><paramref name="path"/> as a response file's word: quoted where it holds a space, or a separator of the paths an option names.</summary>
    private static string Quoted(string path) => path.AsSpan().IndexOfAny(" ,;") >= 0 ? $"\"{path}\"" : path;

    /// <summary>
    /// <paramref name="argument"/> of a build's command line - one item of it, as its compiler task gave it - as a line of the
    /// response file the run for the generators reads, so the compiler reads it back as that one argument: a switch as it
    /// stands, since the task keeps the quotes of a switch's value in its item; any other - a source's path, which the task
    /// gives bare once it took the quotes round it away - as a response file's word (<see cref="Quoted"/>).
    /// </summary>
    private static string Worded(string argument) => argument is ['/' or '-', ..] ? argument : Quoted(argument);

    /// <summary>The value of the property <paramref name="name"/> the build tool gave; null where it gave none.</summary>
    private static string? Property(JsonPart properties, string name)
        => properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The value of the property <paramref name="name"/> of where a build writes, as its evaluation said it (<see cref="CSharpItemTypes.Written"/>); null where it said none, or an empty one.</summary>
    private static string? Said(IReadOnlyDictionary<string, string> written, string name) => written.GetValueOrDefault(name) is { Length: > 0 } value ? value : null;

    /// <summary>
    /// The global properties a design-time build is given of the graph's folder <paramref name="place"/>, one of a framework's
    /// alone - every folder MSBuild's and the SDK's targets its <c>Compile</c> reaches make or write to is one of them, or
    /// below one - each but one its build tool's response files set (<paramref name="given"/>),
    /// which is the user's build's own - made and named where it names, as in its build, and passed on to the projects it
    /// references: its intermediate folder there; its output folder below it; where its evaluation names a documentation file
    /// (<paramref name="written"/>), a file of that name there; and each of them that the response files do not set kept off
    /// the projects it references (<see cref="KeptFromReferences"/>), after what the response files keep off them, each name
    /// after a <c>;</c> - MSBuild joins the list straight after the <c>GlobalPropertiesToRemove</c> of each reference
    /// (<c>ResolveProjectReferences</c>), so a name there runs into none of them; none where it keeps none. Each spelt as a
    /// property a run gives of its own (<see cref="MSBuildResponseFiles.Set"/>).
    /// </summary>
    /// <param name="place">The folder, with a separator at its end.</param>
    /// <param name="written">Where the build writes, as its evaluation said it (<see cref="CSharpItemTypes.Written"/>): a documentation file's name read as the build tool reads a path, its backslashes separators.</param>
    /// <param name="given">The global properties its build tool's response files set (<see cref="MSBuildResponseFiles.Evaluated.Properties"/>).</param>
    internal static IReadOnlyList<string> Placed(string place, IReadOnlyDictionary<string, string> written, IReadOnlyDictionary<string, string> given)
    {
        (string Name, string? Value)[] places =
        [
            (IntermediateProperty, place),
            (OutputProperty, Path.Combine(place, "bin") + Path.DirectorySeparatorChar),
            (DocumentationProperty, Said(written, DocumentationProperty) is { } documentation ? Path.Combine(place, Path.GetFileName(MSBuildPaths.Fixed(documentation))) : null),
        ];
        var ours = places.Where(one => !given.ContainsKey(one.Name)).ToList();
        var kept = string.Concat(ours.Select(one => ";" + one.Name));

        return
        [
            .. ours.Where(one => one.Value is not null).Select(one => MSBuildResponseFiles.Set(one.Name, one.Value!)),
            .. kept.Length > 0 ? [MSBuildResponseFiles.Set(KeptFromReferences, given.GetValueOrDefault(KeptFromReferences) + kept)] : Array.Empty<string>(),
        ];
    }

    /// <summary>The items of the type <paramref name="name"/> the build tool gave.</summary>
    private static IEnumerable<JsonPart> Items(JsonPart items, string name)
        => items.ValueKind == JsonValueKind.Object && items.TryGetProperty(name, out var listed) && listed.ValueKind == JsonValueKind.Array ? listed.EnumerateArray() : [];

    /// <summary>
    /// Where a reference's resolution names the framework's or the machine's own folders (<c>ResolveAssemblyReference</c>'s
    /// <c>ResolvedFrom</c>: <c>{TargetFrameworkDirectory}</c>, <c>{GAC}</c>, <c>{AssemblyFolders}</c>, <c>{Registry:...}</c>,
    /// <c>{AssemblyFoldersFromConfig:...}</c>), by the start of what it names, its case ignored.
    /// </summary>
    private static readonly string[] SuppliedFrom = ["{TargetFrameworkDirectory}", "{GAC}", "{AssemblyFolders}", "{Registry:", "{AssemblyFoldersFromConfig:"];

    /// <summary>
    /// Whether the build took the reference <paramref name="item"/> from a package or the framework - the .NET SDK marks each
    /// it resolves so itself (<c>ExternallyResolved</c>: a NuGet package's assets and a targeting pack's alike) - or found it in
    /// the framework's or the machine's own folders (<see cref="SuppliedFrom"/>): a file no project of the repository writes
    /// (<see cref="CSharpReference.Supplied"/>).
    /// </summary>
    private static bool Supplied(JsonPart item)
        => string.Equals(Metadata(item, "ExternallyResolved"), "true", StringComparison.OrdinalIgnoreCase)
            || (Metadata(item, "ResolvedFrom") is { } from && SuppliedFrom.Any(folder => from.StartsWith(folder, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The metadata <paramref name="name"/> of <paramref name="item"/> in the build tool's answer, as its one reader reads it (<see cref="CSharpItemNames.MetadataOf"/>).</summary>
    /// <param name="item">An item of the answer.</param>
    /// <param name="name">The metadata's name.</param>
    internal static string? Metadata(JsonPart item, string name) => CSharpItemNames.MetadataOf(item, name);

    /// <summary>What a reference to a project says of the properties it has the project built under beside its framework's, by the metadata's names.</summary>
    internal static readonly string[] OfItsOwn = ["SetConfiguration", "SetPlatform", "Properties", "AdditionalProperties"];

    /// <summary>The framework of the build of a project a reference is to (<see cref="CSharpReference.Framework"/>), as its item says it: the one the reference sets, else the nearest the build tool chose of the project's own.</summary>
    private static string? FrameworkOf(JsonPart item)
    {
        const string Sets = "TargetFramework=";
        var set = (Metadata(item, "SetTargetFramework") ?? string.Empty).Split(';', StringSplitOptions.TrimEntries).FirstOrDefault(one => one.StartsWith(Sets, StringComparison.OrdinalIgnoreCase));
        return set is { Length: > 0 } && set[Sets.Length..].Trim() is { Length: > 0 } framework ? framework : Metadata(item, "NearestTargetFramework") is { Length: > 0 } nearest ? nearest : null;
    }
}

/// <summary>What the build tool says a C# project is compiled from: a command line for each of its target frameworks, or why none can be said.</summary>
/// <param name="Project">The project file's full path.</param>
/// <param name="Builds">Each target framework's command line, or why the build tool gives none of it (<see cref="CSharpBuild.Why"/>) where it gives another's; none where <paramref name="Why"/> is said.</param>
/// <param name="Why">Why the build tool says none; null where it said one.</param>
public sealed record CSharpProjectRead(string Project, IReadOnlyList<CSharpBuild> Builds, string? Why)
{
    /// <summary>The build's own compiler, which runs its generators; null where the build names none.</summary>
    public string? Compiler { get; init; }

    /// <summary>The file its restore writes, whose standing says when it was restored again; null where its build names none.</summary>
    public string? Assets { get; init; }

    /// <summary>
    /// Of a file-based app, the file of each other app it refers to, at any remove, and each file that one includes, by its full path, one with a wildcard as it is written: the SDK makes the project of each by the
    /// directives of all of them. None of any other project; what the app includes itself is among its build's sources.
    /// </summary>
    public IReadOnlyList<string> Referred { get; init; } = [];

    /// <summary>A project the build tool says nothing of, with why.</summary>
    public static CSharpProjectRead Unread(string project, string why) => new(project, [], why);
}

/// <summary>A target framework's compiler command line, as the build gives it the compiler, and the references its build resolved.</summary>
/// <param name="TargetFramework">The framework.</param>
/// <param name="Arguments">Each argument of the command line, in the compiler's own form.</param>
/// <param name="References">Each reference the build resolved, by its path; one of another project with that project.</param>
public sealed record CSharpBuild(string TargetFramework, IReadOnlyList<string> Arguments, IReadOnlyList<CSharpReference> References)
{
    /// <summary>
    /// Each file the build writes that another project's build is given as its reference, by its full path: its assembly
    /// (<c>TargetPath</c>) and its reference assembly (<c>TargetRefPath</c>, where the build makes one) - which build of a
    /// project a reference is of, exactly (<see cref="CSharpCompilations.Compile"/>).
    /// </summary>
    public IReadOnlyList<string> Outputs { get; init; } = [];

    /// <summary>
    /// Each file the build copies to its output folder of what it references (copy-local: <c>ReferenceCopyLocalPaths</c>,
    /// as its build tool says), by its full path, with the file it copies: another project's assembly a reference may name by
    /// where the build copied it (<see cref="CSharpWriters.Writing"/>). None where the build copies nothing.
    /// </summary>
    public IReadOnlyList<CSharpCopy> Copies { get; init; } = [];

    /// <summary>
    /// The item types its project and its imports declare for its framework, as its preprocessed project lists them, which
    /// its build was asked the items of (<see cref="CSharpItemTypes"/>); null where none were listed.
    /// </summary>
    public CSharpItemTypes? ItemTypes { get; init; }

    /// <summary>
    /// Each file an item of the build names - of every type its project and its imports declare (<see cref="ItemTypes"/>),
    /// but those its own rules read (<see cref="CSharpProjects.AskedItems"/>) - outside its project's folder, or below its
    /// folder and there where a file of the tree declares its item (one the tree's listing may keep out), by its full path,
    /// with the file that declares its item: what a step of it may read, so moving may ask the build tool again
    /// (<see cref="CSharpResolver"/>), which sets apart what it writes. None where its items name none.
    /// </summary>
    public IReadOnlyList<CSharpItemFile> ItemFiles { get; init; } = [];

    /// <summary>
    /// Each folder the build writes to - its output and intermediate folders, and its restore's (<see cref="CSharpProjects.OutputProperties"/>,
    /// <c>OutDir</c>) - by its full path: no file below one is what the build reads, so what a build writes there asks
    /// nothing again. None where the build tool names none.
    /// </summary>
    public IReadOnlyList<string> OutputFolders { get; init; } = [];

    /// <summary>
    /// Each name of an item type a task's <c>Output</c> makes through a value of its build's that the build's answer makes no
    /// type of (<see cref="CSharpItemNames.Told"/>) - as it is written, with why: items whose files nothing watches, so each
    /// file of its project is bound in part (<see cref="CSharpBinder"/>). None where its answer tells each.
    /// </summary>
    public IReadOnlyList<string> Untold { get; init; } = [];

    /// <summary>
    /// What the build compiles that no sync makes, each said with why: what a target of the repository's or a package's adds that a design-time build does not run (<see cref="CSharpItemTypes.Unrun"/>), and the class
    /// of a resource written where a sync writes nothing. Each file of its project is bound in part (<see cref="CSharpBinder"/>). None where all is made.
    /// </summary>
    public IReadOnlyList<string> Unmade { get; init; } = [];

    /// <summary>
    /// Why the build tool gives no command line of this framework while it gives another's of the project - its own words -
    /// so it holds none, compiles nothing and is said where the others bind; null where it gives one.
    /// </summary>
    public string? Why { get; init; }

    /// <summary>A framework of a project the build tool gives no command line of, with why.</summary>
    /// <param name="framework">The framework.</param>
    /// <param name="why">Why it gives none.</param>
    public static CSharpBuild Unread(string framework, string why) => new(framework, [], []) { Why = why };
}

/// <summary>A reference a build resolved: an assembly's path, and the project it is the output of where it is another project's.</summary>
/// <param name="Path">The assembly's path.</param>
/// <param name="Project">The project file it is the output of; null where it is no project's.</param>
public sealed record CSharpReference(string Path, string? Project)
{
    /// <summary>
    /// Whether the build took it from a package or the framework, or found it in the framework's or the machine's own folders,
    /// as its build tool says (<c>ExternallyResolved</c>, <c>ResolvedFrom</c>): no project of the repository writes it, so a
    /// project whose build does not read never may (<see cref="CSharpWriters.MayWrite"/>).
    /// </summary>
    public bool Supplied { get; init; }

    /// <summary>
    /// The target framework of the project's build it is the output of, as the build tool says of the reference (<c>SetTargetFramework</c>, else <c>NearestTargetFramework</c>); null where it says none, as of a project of one.
    /// </summary>
    public string? Framework { get; init; }

    /// <summary>Whether the reference has its project built under properties of its own (<see cref="CSharpProjects.OfItsOwn"/>): a build that project alone is not asked of, whose code may be another.</summary>
    public bool Otherwise { get; init; }
}

/// <summary>
/// The item types a C# project and its imports declare for a framework, as its build tool's preprocessed project lists them
/// (<see cref="CSharpProjects.Preprocessed"/>): asked of its design-time build whole, and kept while nothing the listing
/// read moves (<see cref="Key"/>).
/// </summary>
/// <param name="Types">Each item type, once, its case ignored, in order.</param>
/// <param name="Imports">Each file the preprocessed project names - the project's own and each import's - by its full path, in the order named; then each its evaluation reads the text of (<see cref="CSharpProbes"/>): what its key holds by its content.</param>
/// <param name="Toolset">The build's compiler folder (<c>RoslynTargetsPath</c>) it was listed under, which an SDK of another release names otherwise; null where the build names none.</param>
public sealed record CSharpItemTypes(IReadOnlyList<string> Types, IReadOnlyList<string> Imports, string? Toolset)
{
    /// <summary>
    /// Each path its evaluation looked at to decide what it imports, by its full path, once, in order - a file or a folder
    /// it asked is there, an import that resolved to none, a wildcard's pattern, each folder an <c>Above</c> function looked
    /// in - made of what each property it reads held where its property pass looked (<see cref="CSharpListingProbes.Expand"/>):
    /// what its key holds by what is there, so what comes or goes at one lists them again.
    /// None where none is, and where it is not kept (<see cref="Unkept"/>, <see cref="Refused"/>).
    /// </summary>
    public IReadOnlyList<string> Probed { get; init; } = [];

    /// <summary>
    /// Each property the project's own files - below the tree's root - read where no file has settled it - an environment
    /// variable's, a global property's - outside a target or in one, once, its case ignored, in order (<see cref="CSharpListingProbes.Unset"/>): what its key
    /// holds by what the build tool's environment gives each, so a change of one lists them again. None where none is, and
    /// where it is not kept.
    /// </summary>
    public IReadOnlyList<string> Unset { get; init; } = [];

    /// <summary>
    /// The id of the properties the toolset's own files read where no file of theirs has settled them
    /// (<see cref="CSharpListingProbes.Unset"/>), kept once for every project whose listing reads the same: what its key holds by
    /// what the build tool's environment gives each, beside <see cref="Unset"/>; null where they read none, and where it is
    /// not kept.
    /// </summary>
    public string? Shared { get; init; }

    /// <summary>The properties <see cref="Shared"/> names, as a fresh listing gives them, before they are kept; never written.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string>? Sharing { get; init; }

    /// <summary>
    /// The dotnet root the build tool says its SDK is installed in (<c>NetCoreRoot</c>), as it said it with the listing: what
    /// the SDK reads below it - the SDKs a global.json rolling forward chooses among, the workloads its evaluation imports -
    /// keys the listing, so an SDK or a workload installed or removed there lists it again though nothing of the tree moved
    /// (<see cref="CSharpSdkReads"/>); null where the build tool tells none, which leaves the listing unkeyed
    /// (<see cref="Unkeyed"/>).
    /// </summary>
    public string? DotnetRoot { get; init; }

    /// <summary>
    /// Why the listing is never kept, with its kind (<see cref="CSharpUnkept"/>): its evaluation looked at a path the tool
    /// cannot watch - one made through what its design-time build's answer does not give, or that asks what no state of a
    /// path tells -, called what no state the tool keeps tells, or was read with what a run of the build tool did not tell
    /// this sync; null where it may be. Set, it takes the listing's key away (<see cref="Key"/>).
    /// </summary>
    public CSharpUnkept? Unkept
    {
        get => _unkept;
        init => (_unkept, _key) = (value, value is null ? _key : null);
    }

    private readonly CSharpUnkept? _unkept;

    /// <summary>
    /// Why the listing is never kept where the build tool refuses what the project's response files give - the first it
    /// refuses, naming it (<see cref="DssHarness.Core.Build.MSBuildResponseFiles.Evaluated.Refused"/>): a build of the project
    /// stops there, so the listing is read without it, as no build of it is; null where it refuses nothing. Set, it takes the
    /// listing's key away (<see cref="Key"/>).
    /// </summary>
    public string? Refused
    {
        get => _refused;
        init => (_refused, _key) = (value, value is null ? _key : null);
    }

    private readonly string? _refused;

    /// <summary>
    /// Each list an item function <c>Exists</c> asks of its own items outside a target (<c>@(Name-&gt;Exists())</c>) - whether
    /// a file or a folder is at each of its paths, from the project's folder - once, its case ignored: its name, then each path
    /// a <c>Remove</c> of it after its first look names - a target's after every one - made of what the property pass left of
    /// each property it reads, by its full path (<see cref="CSharpProbes.Made"/>), joined (<see cref="CSharpProbes.Join"/>):
    /// what is kept while the listing is, as nothing that made them moved; its list's items asked of each answer
    /// (<see cref="Looked"/>). None where none is.
    /// </summary>
    public IReadOnlyList<string> Looks { get; init; } = [];

    /// <summary>
    /// Each path <see cref="Looks"/> asks as the last answer gives its list (<see cref="CSharpProbes.Looked"/>) - each item the
    /// list held, and each path a <c>Remove</c> of it after names - by its full path, once, in order: what the project's own key
    /// holds by what is there, never the listing's, so a file that comes or goes at one asks the project again, and an item
    /// the tree adds is looked at from the next answer - its listing kept or not. None where none is.
    /// </summary>
    public IReadOnlyList<string> Looked { get; init; } = [];

    /// <summary>
    /// Each <c>ItemName</c> of a task's <c>Output</c> made through a value of its build's (<see cref="CSharpItemNames"/>), as
    /// its project writes it, once, in order: told by its design-time build's answer each time it is asked - each name it
    /// makes asked among <see cref="Types"/>, which keep it - never a name of its own. None where none is.
    /// </summary>
    public IReadOnlyList<string> Computed { get; init; } = [];

    /// <summary>
    /// What each target adds to the sources its build compiles that no design-time build runs, said by its name and its file (<see cref="CSharpUnrunTargets"/>): kept with the listing, for what tells it is what the
    /// listing read. None where none does.
    /// </summary>
    public IReadOnlyList<string> Unrun { get; init; } = [];

    /// <summary>
    /// Each target of the repository's or a package's that making the classes of its resources would run beside the SDK's own, said by its name and its file (<see cref="CSharpUnrunTargets.Hung"/>): no class is made at a sync
    /// where there is one, for it may start any program. None where none would; null where no file but the SDK's says a class is made of a resource, so what making one would run was not asked.
    /// </summary>
    public IReadOnlyList<string>? Hung { get; init; }

    /// <summary>
    /// Where the build writes, as its evaluation says beside the listing - each of <see cref="CSharpProjects.WrittenProperties"/>
    /// by its name, as it gives it, empty where it gives none - which its design-time build, writing to the graph's folders
    /// (<see cref="CSharpProjects.Placed"/>), does not tell: its assembly and reference assembly
    /// (<see cref="CSharpBuild.Outputs"/>), its output folder (<see cref="CSharpBuild.Copies"/>), the folders it writes to
    /// (<see cref="CSharpBuild.OutputFolders"/>), and whether it names a documentation file, which the design-time build is
    /// given one of the graph's for. Kept with the listing, as nothing its evaluation
    /// read moved; null where it was not asked - a listing kept from before it was - which is listed again, as one is that
    /// does not hold each of them (<see cref="WritesTold"/>).
    /// </summary>
    public IReadOnlyDictionary<string, string>? Written { get; init; }

    /// <summary>
    /// Whether where the build writes is told whole (<see cref="Written"/>): each of <see cref="CSharpProjects.WrittenProperties"/>
    /// held, empty or not. A listing that does not - kept from before one of them was asked - is listed again, never read as
    /// if the one it lacks were empty.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool WritesTold => Written is { } written && CSharpProjects.WrittenProperties.All(written.ContainsKey);

    /// <summary>
    /// The digest of what the listing read as it stood when it was listed - each of <see cref="Imports"/> by its id, each of
    /// <see cref="Probed"/> by what is there, each of <see cref="Shared"/> and <see cref="Unset"/> by its value, and the tree's
    /// props and targets files by their paths - whose moving lists them again; null where it is not kept, for any reason
    /// (<see cref="Unkept"/>, <see cref="Refused"/>, <see cref="Unkeyed"/>) - none where one says why, whatever it is given,
    /// and taken away as one is set, never held beneath it, so taking the why off again gives none: its type holds the rule,
    /// the one owner of a listing never kept, which is never cached - its project asked again at the next sync, whatever
    /// moved, as a failure is (<see cref="CSharpResolver"/>'s <c>Stale</c>).
    /// </summary>
    public string? Key
    {
        get => _key;
        init => _key = Unkept is null && Refused is null && Unkeyed is null ? value : null;
    }

    private readonly string? _key;

    /// <summary>
    /// Why no key is made of what the listing read as it stands, where it is not never kept for another reason: the first
    /// part of it not told now - a file it imports not there or that cannot be read, a folder it lists that cannot be listed,
    /// a value of the registry it reads that cannot be read, a call of the machine no answer tells, a dotnet root the build
    /// tool does not tell, what the SDK reads that cannot be read (<see cref="DotnetRoot"/>, <see cref="CSharpSdkReads"/>),
    /// the toolset's names kept by an id no longer there, or what the
    /// response files give refused - so it is listed again at the next sync; never a mark, as its listing is fresh. Null
    /// where it is keyed, or never kept for another reason. Set, it takes the listing's key away (<see cref="Key"/>).
    /// </summary>
    public string? Unkeyed
    {
        get => _unkeyed;
        init => (_unkeyed, _key) = (value, value is null ? _key : null);
    }

    private readonly string? _unkeyed;
}

/// <summary>
/// What a listing is never kept for (<see cref="CSharpItemTypes.Unkept"/>): each kind said apart where a file of its project
/// is marked (<see cref="CSharpBinder"/>), so a reader looks for a path only where one is, and tells a run of the build tool
/// that failed this sync from what lasts.
/// </summary>
public enum CSharpUnkeptKind
{
    /// <summary>
    /// What its evaluation looked at is at a path the tool cannot watch: one made through what no answer gives, a wildcard
    /// in a folder, a time or the attributes of what is there, an <c>Exists</c> of what a list's functions made, a value of
    /// the registry that cannot be read.
    /// </summary>
    Path,

    /// <summary>
    /// Its evaluation calls what no state the tool keeps tells the answer of: a function of a time or a random id, a call of
    /// the machine made of items, which no value of the build tool's answer fills.
    /// </summary>
    Call,

    /// <summary>
    /// A run of the build tool this sync did not tell what the listing is keyed by - the copy of its property pass, the plain
    /// project of the machine's calls: what heals once a run tells it, at the next sync.
    /// </summary>
    Run,
}

/// <summary>Why a listing is never kept, and of what kind (<see cref="CSharpItemTypes.Unkept"/>).</summary>
/// <param name="Kind">What it is never kept for.</param>
/// <param name="Why">What it looked at, called or was not told, and why, in words a mark carries whole.</param>
public sealed record CSharpUnkept(CSharpUnkeptKind Kind, string Why);

/// <summary>What a preprocessed project lists (<see cref="CSharpProjects.Preprocessed"/>).</summary>
/// <param name="Types">Each item type it declares by its name, and each whose items' metadata a name of <paramref name="Computed"/> reads, once, its case ignored, in order.</param>
/// <param name="Imports">Each file it names - the project's own and each import's - by its full path, in the order named.</param>
/// <param name="Computed">Each <c>ItemName</c> of a task's <c>Output</c> made through a value of its build's, as it is written, once, in order.</param>
public sealed record CSharpPreprocessed(IReadOnlyList<string> Types, IReadOnlyList<string> Imports, IReadOnlyList<string> Computed)
{
    /// <summary>What its evaluation looks at on the disk to decide what it imports, as written, in order (<see cref="CSharpProbes"/>).</summary>
    public IReadOnlyList<CSharpProbe> Probes { get; init; } = [];

    /// <summary>Each property it sets outside a target - each definition once - in the evaluation's order.</summary>
    public IReadOnlyList<CSharpSet> Sets { get; init; } = [];

    /// <summary>Each condition a property it sets stands under (<see cref="CSharpSet.Under"/>), in the order met.</summary>
    public IReadOnlyList<CSharpCondition> Conditions { get; init; } = [];

    /// <summary>
    /// Each property its evaluation reads outside a target - in an attribute, a value, an import's or an import group's tag,
    /// taken or not - and each a target reads, in its attributes or what it holds, each environment variable a function
    /// reads among them (<see cref="CSharpFunctions.Variable"/>) - each time, in the order written, with where it is read
    /// (<see cref="CSharpRead.At"/>).
    /// </summary>
    public IReadOnlyList<CSharpRead> Reads { get; init; } = [];

    /// <summary>
    /// The first call its evaluation makes outside a target of a function whose answer no state the tool keys tells - a time,
    /// a random id, any the table does not hold (<see cref="CSharpFunctions"/>) - as written; null where it makes none.
    /// </summary>
    public string? Unkeyed { get; init; }

    /// <summary>
    /// Why what each property a probe of its property pass reads held where it is made, or what the pass left of one read once
    /// every property is set, is not told - the copy of that pass the build tool evaluates
    /// (<see cref="CSharpPropertyPass.Copy"/>) gave no answer, or none of a value asked; null where it is told, or none is
    /// asked.
    /// </summary>
    public string? Uncaptured { get; init; }

    /// <summary>
    /// What the property pass left of each property what is read once every property is set reads - a probe made at no site,
    /// a <c>Remove</c> of a list a look asks of (<see cref="CSharpPropertyPass.Finals"/>) - by its name, its case ignored, as
    /// the copy of that pass the build tool evaluates tells it: never what a target sets after it. None where none is asked.
    /// </summary>
    public IReadOnlyDictionary<string, string> Values { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Each list an item function <c>Exists</c> asks of its own items outside a target, once, with each <c>Remove</c> of it
    /// after its first look - a target's after every one - by the file it stands in and as written, joined
    /// (<see cref="CSharpProbes.Join"/>): what a listing makes paths of (<see cref="CSharpProbes.Made"/>,
    /// <see cref="CSharpItemTypes.Looks"/>).
    /// </summary>
    public IReadOnlyList<string> Looks { get; init; } = [];

    /// <summary>
    /// Why what a function of a list's looks at outside a target is no path the tool can watch - an <c>Exists</c> of what a
    /// function or a transform made of its items, a <c>Remove</c> after a look that names no paths the answer tells, a time
    /// of what is at an item's path (<see cref="CSharpFunctions.Read"/>); null where none is.
    /// </summary>
    public string? Unlooked { get; init; }

    /// <summary>Its targets, as they are written.</summary>
    internal CSharpUnrunTargets Targets { get; init; } = new();
}

/// <summary>A property a preprocessed project sets outside a target (<see cref="CSharpPreprocessed.Sets"/>).</summary>
/// <param name="Name">Its name, as written.</param>
/// <param name="In">The file it is set in, by its full path.</param>
/// <param name="Condition">Its own condition, as written - its <c>Condition</c> attribute's value, each entity the character it stands for; empty where it has none.</param>
/// <param name="Value">Its value, as written: each text of it, each after a line break.</param>
/// <param name="Under">The condition it stands under, by its place in <see cref="CSharpPreprocessed.Conditions"/>; -1 where none.</param>
public sealed record CSharpSet(string Name, string In, string Condition, string Value, int Under);

/// <summary>A property a preprocessed project's evaluation, or a target of it, reads (<see cref="CSharpPreprocessed.Reads"/>).</summary>
/// <param name="Name">Its name, as written.</param>
/// <param name="In">The file it is read in, by its full path.</param>
/// <param name="At">Where it is read: after each definition of <see cref="CSharpPreprocessed.Sets"/> at an index below it - <see cref="int.MaxValue"/> for an item's, an item group's, an item definition's, a task's or a target's, read once every property is set.</param>
public sealed record CSharpRead(string Name, string In, int At);

/// <summary>
/// A condition a property a preprocessed project sets stands under (<see cref="CSharpPreprocessed.Conditions"/>): an
/// import's, an import group's, a property group's or a <c>When</c>'s - none of an <c>Otherwise</c>, which the conditions
/// before it decide.
/// </summary>
/// <param name="Text">The condition, as written.</param>
/// <param name="Under">The condition it stands under in its turn, by its place - of a <c>When</c> or an <c>Otherwise</c> the <c>When</c> before it in its <c>Choose</c>, where there is one; -1 where none.</param>
public sealed record CSharpCondition(string Text, int Under);

/// <summary>A file an item of a build names (<see cref="CSharpBuild.ItemFiles"/>).</summary>
/// <param name="Path">The file, by its full path.</param>
/// <param name="DeclaredIn">The file that declares its item (<c>DefiningProjectFullPath</c>), by its full path; null where the build tool names none.</param>
public sealed record CSharpItemFile(string Path, string? DeclaredIn);

/// <summary>A file a build copies to its output folder of what it references (<see cref="CSharpBuild.Copies"/>).</summary>
/// <param name="Path">Where the copy is made, by its full path.</param>
/// <param name="Source">The file it copies, by its full path.</param>
public sealed record CSharpCopy(string Path, string Source);

/// <summary>
/// The sources a build's generators wrote, as files, and what keeps them from being all its generators write as its build
/// runs them: their run failed, it stopped before them, or it ran without a reference the build is given.
/// </summary>
/// <param name="Files">Each file a generator wrote, by its full path.</param>
/// <param name="Why">
/// What the compiler said where a generator of it failed or was not run, or where its run failed otherwise than at errors -
/// it did not start, did not end in time or ended saying none: run again at the next sync. Null where it ran through, or
/// failed at errors alone (<see cref="Stopped"/>).
/// </param>
public sealed record CSharpGenerated(IReadOnlyList<string> Files, string? Why)
{
    /// <summary>
    /// Where the run failed at errors before its generators ran - its command line's, a file it reads before it compiles not
    /// there, a source's syntax (<see cref="CSharpProjects.GenerateAsync"/>) - that they did not run, with the compiler's
    /// errors; null where they ran, which a run that failed at the build's own errors after them did. Kept while what the
    /// run read holds, as those errors are, never run again for nothing.
    /// </summary>
    public string? Stopped { get; init; }

    /// <summary>
    /// Each reference the build is given that the run was not - one to a project of the tree no compilation stands for, or to
    /// an assembly that is not there - with why: what its generators ran without, so what they wrote may not be what its
    /// build's write. None where it was given each.
    /// </summary>
    public IReadOnlyList<CSharpLeftOut> Without { get; init; } = [];

    /// <summary>
    /// Each of <see cref="Files"/> the SDK's Razor generator wrote, with the Razor file it is of, both by their full paths
    /// (<see cref="CSharpRazor.SourcesOf"/>); null where it wrote none.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? Razor { get; init; }
}

/// <summary>
/// A reference of a build its generators' run was not given, and why (<see cref="CSharpGenerated.Without"/>): made by
/// <see cref="To"/> or <see cref="NotThere"/> alone, so its reason is one every tree says alike, and read back as it was written.
/// </summary>
public sealed record CSharpLeftOut
{
    /// <summary>One made by <see cref="To"/> or <see cref="NotThere"/>, or read back from a record as it was written.</summary>
    /// <param name="reference">The file it names.</param>
    /// <param name="project">The project of the tree it is to; null where it is to an assembly of no project.</param>
    /// <param name="why">Why the run was not given it.</param>
    [System.Text.Json.Serialization.JsonConstructor]
    private CSharpLeftOut(string reference, string? project, string why) => (Reference, Project, Why) = (reference, project, why);

    /// <summary>The file it names, by its path from the tree's root where it is in the tree, else by its full path.</summary>
    public string Reference { get; }

    /// <summary>The project of the tree it is to, by its path from the tree's root; null where it is to an assembly of no project.</summary>
    public string? Project { get; }

    /// <summary>Why the run was not given it, as every tree says it (<see cref="CSharpUnreferenced.Of"/>).</summary>
    public string Why { get; }

    /// <summary>A reference to <paramref name="project"/> left out, with why as <paramref name="unreferenced"/> says it.</summary>
    /// <param name="reference">The file it names, by its path from the tree's root where it is in the tree, else by its full path.</param>
    /// <param name="project">The project, by its path from the tree's root.</param>
    /// <param name="unreferenced">Why no compilation of the project stands for the file, as every tree says it.</param>
    internal static CSharpLeftOut To(string reference, string project, CSharpUnreferenced unreferenced) => new(reference, project, unreferenced.Why);

    /// <summary>A reference to an assembly no compilation of the graph's stands for that is not there: of a project no sync compiles, one in another language, with what makes it.</summary>
    /// <param name="reference">The file it names, by its path from the tree's root where it is in the tree, else by its full path.</param>
    /// <param name="project">The project its build says writes it, by its path from the tree's root; null where it says none, or one outside the tree.</param>
    internal static CSharpLeftOut NotThere(string reference, string? project = null) => new(reference, null, "it is not there" + (project is null ? string.Empty : $", for no sync builds '{project}': '{CSharpProjects.Dotnet} build {ResolverCommand.Typed(project)}' from the tree's root does, and {NextSync}"));

    /// <summary>What takes up what a build of the user's made, as a doubt that asks for one ends.</summary>
    internal const string NextSync = "the next sync takes it up";

    /// <summary>What the run ran without, as a doubt says it: the project and why (<see cref="OfProject"/>), or the assembly and why.</summary>
    public string Said() => Project is { } project ? OfProject(project, Why) : $"the assembly '{Reference}' it references: {Why}";

    /// <summary>
    /// A project of the tree a build is made without, and why, as a doubt says it: the one sentence of it, what a build's
    /// compilation is compiled without (<see cref="CSharpBinder"/>) and what its generators ran without alike.
    /// </summary>
    /// <param name="project">The project, by its path from the tree's root.</param>
    /// <param name="why">Why, as every tree says it (<see cref="CSharpUnreferenced.Of"/>).</param>
    public static string OfProject(string project, string why) => $"the project '{project}' it references: {why}";
}
