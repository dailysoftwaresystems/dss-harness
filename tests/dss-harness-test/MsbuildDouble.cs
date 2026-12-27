using System.Collections.Concurrent;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>
/// The build tool at the process seam, for the tests: it answers the exact commands C#'s resolver gives the build tool
/// (<see cref="CSharpProjects"/>, <see cref="CSharpPreparation"/>) of the project files on disk, in the build tool's own
/// shape, as <c>dotnet</c> answers them - a restore, writing the assets file the project's build names and the dependency
/// graph it restored from, where it takes its packages from as its arguments say (<c>--configfile</c>, <c>--source</c>) and
/// as a build's own restore takes them otherwise, the one the build gives of a project now saying the latter; the project's
/// properties; each framework's compiler command line from a design-time build, its sources as the project's items say them
/// (the project folder's <c>.cs</c> files, relative, and the ones the build writes under its intermediate folder), its
/// references resolved against the framework's own assemblies, another project's marked by that project, its analyzers and
/// its analyzer configuration, what it copies to its output folder - each project's assembly it references, from the
/// folder that project's build writes it to - the items of each type its response file asks (each its project and its
/// imports declare, each <c>.resx</c> of its folder an <c>EmbeddedResource</c> of the SDK's), each with the file declaring it,
/// and the folders it writes to; its preprocessed project (<c>-pp</c>), the SDK's props and targets and each import it names
/// inlined as MSBuild's preprocessor inlines them, each named in a comment between two lines of <c>=</c>; and the build's own
/// compiler run for the generators, writing what each generator it was told
/// of makes and what its stand-in of the SDK's regular-expression generator decides to write by what the compiler binds
/// (<see cref="RegexStandIn"/>). It reads of a project file what an SDK project says of it (<see cref="MsbuildProject"/>), refuses every other
/// command, and fails as the build tool fails: a project file not there or not read, a restore not run, a package no source
/// holds. Nothing is downloaded, nothing of a tree runs, and a row needing the build tool to fail another way gives the
/// step its answer (<see cref="Answer"/>); one needing a file of the tree gone while a sync binds it - as another process
/// may take it - has a run of generators take it (<see cref="RemovesWhileGenerating"/>).
/// </summary>
internal sealed class MsbuildDouble : IProcessRunner, IDisposable
{
    /// <summary>The properties the resolver asks of a project, each as <c>-getProperty:</c> names it, in the order it asks them.</summary>
    private static readonly string[] Properties = ["-getProperty:Language", "-getProperty:TargetFramework", "-getProperty:TargetFrameworks", "-getProperty:ProjectAssetsFile", "-getProperty:MSBuildProjectExtensionsPath", "-getProperty:MSBuildToolsPath", "-getProperty:MSBuildExtensionsPath", "-getProperty:MSBuildSDKsPath", "-getProperty:DOTNET_HOST_PATH", "-getProperty:MSBuildLoadMicrosoftTargetsReadOnly", "-getProperty:MSBUILDFAILONDRIVEENUMERATINGWILDCARD", "-getProperty:NetCoreRoot", "-getProperty:RoslynTargetsPath"];

    /// <summary>The design-time build's own properties, which follow the framework in each run of the resolver's that evaluates a framework as that build does.</summary>
    private static readonly string[] Designed = ["-Property:DesignTimeBuild=true", "-Property:SkipCompilerExecution=true", "-Property:ProvideCommandLineArgs=true", "-Property:BuildProjectReferences=false"];

    /// <summary>The item types the resolver's design-time build of a framework's compiler command line asks on its command line, before the response file of the other item types it asks.</summary>
    private static readonly string[] AskedItems = ["-getItem:CscCommandLineArgs", "-getItem:ReferencePathWithRefAssemblies", "-getItem:ReferenceCopyLocalPaths"];

    /// <summary>What the resolver asks of a framework's evaluation of where its build writes, each as <c>-getProperty:</c> names it, in order.</summary>
    private static readonly string[] WrittenAsked = ["-getProperty:TargetPath", "-getProperty:TargetRefPath", "-getProperty:OutDir", "-getProperty:UseCommonOutputDirectory", "-getProperty:BaseOutputPath", "-getProperty:BaseIntermediateOutputPath", "-getProperty:IntermediateOutputPath", "-getProperty:MSBuildProjectExtensionsPath", "-getProperty:DocumentationFile"];

    /// <summary>How the resolver's design-time build is given its own intermediate folder: a global property, spelt as a response file's is carried.</summary>
    private const string IntermediateSet = "-Property:IntermediateOutputPath=";

    /// <summary>How the resolver's design-time build is given its own output folder: a global property, spelt as a response file's is carried.</summary>
    private const string OutDirSet = "-Property:OutDir=";

    /// <summary>How the resolver's design-time build is given its own documentation file: a global property, spelt as a response file's is carried.</summary>
    private const string DocumentationSet = "-Property:DocumentationFile=";

    /// <summary>How the resolver's design-time build keeps the global properties it names off the projects it references, as MSBuild's common targets read it: a list, its <c>;</c> written <c>%3B</c>.</summary>
    private const string KeptSet = "-Property:_GlobalPropertiesToRemoveFromProjectReferences=";

    /// <summary>How a run of the resolver's gives the framework it asks of its own: a global property, spelt as a response file's is carried.</summary>
    private const string FrameworkSet = "-Property:TargetFramework=";

    /// <summary>How a run is given a global property, its own or a response file's, as the owner of response files carries one.</summary>
    private const string PropertySet = "-Property:";

    /// <summary>How a run of the resolver's that writes the dependency graph a restore restores from gives the file it writes it to.</summary>
    private const string GraphOutput = "-Property:RestoreGraphOutputPath=";

    /// <summary>The line of <c>=</c> MSBuild's preprocessor writes above and below what a comment names.</summary>
    private static readonly string Rule = new('=', 140);

    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The usings an SDK project with implicit usings gives each of its files.</summary>
    private static readonly string[] Usings = ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

    private static readonly Lazy<byte[]> Regex = new(() => Emit("System.Text.RegularExpressions.Generator", Generating("System.Text.RegularExpressions.Generator", "RegexGenerator")));

    /// <summary>The package of xUnit v3's own assemblies, those this suite runs with: no stand-in.</summary>
    internal const string RealXunit = "xunit.v3.real";

    /// <summary>The package of a stand-in of xUnit v2's fixtures and data classes, as xunit.core 2.9.3 declares them (<see cref="FormerSource"/>).</summary>
    internal const string FormerXunit = "xunit.core.former";

    private const string FormerSource = """
        using System;
        using System.Threading.Tasks;

        namespace Xunit
        {
            public class FactAttribute : Attribute { }

            public class TheoryAttribute : FactAttribute { }

            public interface IClassFixture<TFixture> where TFixture : class { }

            public interface ICollectionFixture<TFixture> where TFixture : class { }

            public interface IAsyncLifetime { Task InitializeAsync(); Task DisposeAsync(); }

            public sealed class CollectionAttribute(string name) : Attribute { public string Name { get; } = name; }

            public sealed class CollectionDefinitionAttribute(string name) : Attribute { public string Name { get; } = name; }

            public class ClassDataAttribute(Type @class) : Attribute { public Type Class { get; } = @class; }
        }
        """;

    private static readonly Lazy<byte[]> Former = new(() => Emit("xunit.core", FormerSource));
    private static readonly Lazy<byte[]> Xunit = new(() => Emit("xunit.v3.core", XunitSource));

    private readonly TempDirectory _sdk = new();
    private readonly Dictionary<string, ProcessResult> _answers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _after = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Hint, string Said, string? Framework)> _unwritten = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _removes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<IReadOnlyList<string>, IEnumerable<string>>> _amends = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<Action>> _then = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<(string Hint, string Text)>> _generators = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Source, string? Release, string? Version)> _libraries = new(StringComparer.Ordinal);
    private string? _roslyn;

    /// <summary>Every command it was given, in order.</summary>
    public List<ProcessRequest> Started { get; } = [];

    /// <summary>What <paramref name="request"/> asks of <c>dotnet</c>: a restore, the build tool - by its command or by its own assembly -, or an assembly run.</summary>
    /// <param name="request">The start.</param>
    public static string Verb(ProcessRequest request)
        => request.Arguments.Contains(CSharpPreparation.RestoreTarget) ? "restore" : request.Arguments is ["exec", var run, ..] && Path.GetFileName(run) == "MSBuild.dll" ? "msbuild" : request.Arguments[0];

    /// <summary>The arguments of <paramref name="request"/> as <c>dotnet msbuild</c> is given them, whichever way the build tool is started.</summary>
    /// <param name="request">The start.</param>
    public static IReadOnlyList<string> Given(ProcessRequest request)
        => request.Arguments[0] == "exec" && Verb(request) == "msbuild" ? ["msbuild", .. request.Arguments.Skip(2)] : request.Arguments;

    /// <summary>Whether the build tool is on the machine; where it is not, nothing it is asked to run can be started.</summary>
    public bool Installed { get; set; } = true;

    /// <summary>How the runner answers where a program is, in place of the double's own answer (<see cref="Installed"/>); null for that.</summary>
    public Func<string, DssHarness.Core.Hosts.ProgramLocation>? LocatedAs { get; set; }

    /// <summary>Whether a .NET SDK is installed; where none is, every command fails as <c>dotnet</c> fails with no SDK.</summary>
    public bool Sdk { get; set; } = true;

    /// <summary>
    /// What the SDK's targets hold besides their own, written as the real SDK writes it - imports its evaluation decides by what
    /// no path the tool can watch makes, an import an <c>Sdk</c> attribute names - before they are first placed; none where
    /// it is not said.
    /// </summary>
    public string SdkTargetsMore { get; set; } = string.Empty;

    /// <summary>
    /// What the SDK's props hold besides their own, written as the real SDK writes it - what its evaluation sets and calls
    /// before the project's own properties - before they are first placed; none where it is not said.
    /// </summary>
    public string SdkPropsMore { get; set; } = string.Empty;

    /// <summary>
    /// What the build tool answers of a whole value a call of the machine stands in, by the value as the resolver's plain
    /// project of them makes it - each property it reads filled with the value that project gives it
    /// (<see cref="CSharpProjects.MachineAsync"/>): one it holds no answer of fails the evaluation at its property's line, as
    /// the build tool fails one whose call throws, naming the project after.
    /// </summary>
    public Dictionary<string, string> Machine { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The functions the build tool does not make available to a property, each as a call of it begins - its type in brackets,
    /// <c>::</c> and its member: a value that calls one fails the whole evaluation naming no line, as the build tool refuses
    /// one (<c>MSB4185</c>), whatever else the project holds - but in a run told to call any function a property names
    /// (<see cref="CSharpProjects.AllFunctions"/>), as the build tool calls any then. <c>CultureInfo.CurrentCulture</c> is one,
    /// as it is the build tool's (dotnet/msbuild main's <c>AvailableStaticMethods</c> holds <c>CurrentUICulture</c> of that
    /// type, not it).
    /// </summary>
    public List<string> Unavailable { get; } = ["[System.Globalization.CultureInfo]::CurrentCulture"];

    /// <summary>
    /// The functions the build tool refuses to a property whatever its run is told, each written as <see cref="Unavailable"/>'s:
    /// a value that calls one fails the whole evaluation naming no line, as an unavailable one does. None but where a row
    /// names one, to stand for a call no evaluation will answer.
    /// </summary>
    public List<string> Refused { get; } = [];

    /// <summary>Each project a restore was asked of, in order, those one start names among them.</summary>
    public List<string> RestoresOf { get; } = [];

    /// <summary>Each plain project of calls of the machine it evaluated, as written, in order; with the folder it was started from.</summary>
    public List<(string Text, string? From)> Machined { get; } = [];

    /// <summary>
    /// Each copy of a project's property pass it evaluated (<see cref="CSharpPropertyPass.Copy"/>), as written, in order; with
    /// the folder it was started from and what it was given before the response file of what it is asked: what the project's
    /// response files give its evaluation, then the copy's own properties.
    /// </summary>
    public List<(string Text, string? From, IReadOnlyList<string> Given)> Passed { get; } = [];

    /// <summary>
    /// The SDK's Roslyn folder the build names (<c>RoslynTargetsPath</c>): its own, unless another is set - as an SDK of
    /// another release names its own - where the build's compiler is (<see cref="Compiler"/>).
    /// </summary>
    public string RoslynTargetsPath
    {
        get => _roslyn ?? Path.Combine(SdkFolder, CSharpCompilers.Targets);
        set => _roslyn = value;
    }

    /// <summary>The compiler's Roslyn folder of each project whose build runs another SDK (<see cref="RunsSdk"/>), by the project's full path.</summary>
    private readonly Dictionary<string, string> _others = new(Paths);

    /// <summary>
    /// Has the build of the project at <paramref name="project"/> run the SDK <paramref name="version"/>, installed beside the
    /// tree's own - as a global.json nearer the project than the tree's root chooses one -, which holds a copy of the compiler
    /// the tool ships with; the folder of that compiler.
    /// </summary>
    public string RunsSdk(string project, string version)
    {
        var targets = Path.Combine(DotnetRoot, "sdk", version, CSharpCompilers.Targets);
        CompilerCopied(targets);
        return RunsCompilerBelow(project, targets);
    }

    /// <summary>Has the build of the project at <paramref name="project"/> name <paramref name="targets"/> as its compiler's Roslyn folder, whatever is there; the folder of that compiler.</summary>
    public string RunsCompilerBelow(string project, string targets) => CSharpCompilers.CompilerBelow(_others[project] = targets);

    /// <summary>Copies the compiler the tool ships with below <paramref name="targets"/>, where it is not there.</summary>
    private static void CompilerCopied(string targets)
    {
        var bincore = CSharpCompilers.CompilerBelow(targets);
        Directory.CreateDirectory(bincore);

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            var to = Path.Combine(bincore, name + ".dll");

            if (!File.Exists(to))
            {
                File.Copy(Path.Combine(Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!, name + ".dll"), to);
            }
        }
    }

    /// <summary>The build's own compiler, which runs its generators.</summary>
    public string Compiler => Path.Combine(CSharpCompilers.CompilerBelow(RoslynTargetsPath), "csc.dll");

    /// <summary>The version <c>dotnet --version</c> answers in a folder and below it, in place of <see cref="SdkVersion"/>, by the folder's full path: what a global.json there names. An empty one is none it finds.</summary>
    public Dictionary<string, string> Versions { get; } = new(Paths);

    /// <summary>The version of the SDK it is, as <c>dotnet --version</c> answers it.</summary>
    public const string SdkVersion = "19.9.9";

    /// <summary>
    /// The SDK's own folder, as <c>dotnet --info</c>'s Base Path names it: the one whose Roslyn folder its builds name unless
    /// another is set (<see cref="RoslynTargetsPath"/>), so a tree is bound by the compiler its build runs.
    /// </summary>
    public string SdkFolder => Path.Combine(_sdk.Path, "sdk");

    /// <summary>
    /// What <c>dotnet</c> answers of the SDK a build runs, as the real one does: its version to <c>--version</c>, and to
    /// <c>--info</c> its folder (<see cref="SdkFolder"/>), whose compiler - the one the tool ships with, copied there the first
    /// time it is asked - binds the tree; null for any other question.
    /// </summary>
    private ProcessResult? SdkAnswer(IReadOnlyList<string> arguments, string? folder)
    {
        switch (arguments)
        {
            case ["--version"]:
                var version = UpwardLookups.FoldersFrom(folder!).Select(Versions.GetValueOrDefault).FirstOrDefault(version => version is not null) ?? SdkVersion;
                return version.Length > 0 ? Result(0, version + "\n") : Result(145, "A compatible .NET SDK was not found.\n");
            case ["--info"]:
                lock (_sdk)
                {
                    CompilerCopied(Path.Combine(SdkFolder, CSharpCompilers.Targets));
                }

                return Result(0, $".NET SDK:\n Version:           {SdkVersion}\n\nRuntime Environment:\n {CSharpCompilers.BasePath}   {SdkFolder}{Path.DirectorySeparatorChar}\n");
            default:
                return null;
        }
    }

    /// <summary>
    /// The dotnet root its SDK says it is installed in (<c>NetCoreRoot</c>), whose <c>sdk</c> folder's folders are the SDKs
    /// installed beside it: the double's own folder.
    /// </summary>
    public string DotnetRoot => _sdk.Path;

    /// <summary>
    /// The environment of the machine the build tool's runs are started on, beneath what each run is started with: what NuGet
    /// reads of it in a run (<c>NUGET_PACKAGES</c>), what a property no file sets is, and what the tool is told a run sees
    /// (<see cref="Sees"/>). Empty by default, the tool's own never read: so a row gives a machine a variable, and never the
    /// process it runs in, which every row beside it runs in too.
    /// </summary>
    public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The folder the user's own NuGet configuration names its packages be kept in (<c>globalPackagesFolder</c>); none by default.</summary>
    public string? UserPackages { get; set; }

    /// <summary>
    /// The package files each restore lays out and its cache expects (<c>expectedPackageFiles</c>), by their full paths: each
    /// written, empty, where it is not there, as a restore extracts a package the packages folder lacks. None by default.
    /// </summary>
    public IReadOnlyList<string> ExpectedPackageFiles { get; set; } = [];

    /// <summary>The folder NuGet keeps the machine's packages in where nothing names one: <c>.nuget/packages</c> in the user's home.</summary>
    public string DefaultPackages => Path.Combine(_sdk.Path, "home", ".nuget", "packages");

    /// <summary>The SDK's Razor generator, which the build of a project of a Razor SDK runs.</summary>
    public string RazorGenerator => Path.Combine(_sdk.Path, "sdk", "Sdks", "Microsoft.NET.Sdk.Razor", "source-generators", RazorDouble.Assembly + ".dll");

    /// <summary>The assembly of ASP.NET Core's targeting pack the build of such a project compiles against.</summary>
    private string RazorLibrary => Path.Combine(_sdk.Path, "packs", "Microsoft.AspNetCore.App.Ref", "ref", RazorDouble.Library + ".dll");

    /// <summary>The analyzer of .NET's own targeting pack every project's build runs, which declares the regular expressions' generator; placed when a build first names it.</summary>
    public string RegexGenerator => Path.Combine(_sdk.Path, "packs", "Microsoft.NETCore.App.Ref", "analyzers", "dotnet", "cs", "System.Text.RegularExpressions.Generator.dll");

    /// <summary>The framework's own assemblies, each a reference of every project it answers of.</summary>
    public static IReadOnlyList<string> Framework { get; } = [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Where(path => Path.GetFileName(path) is var file && (file.StartsWith("System.", StringComparison.Ordinal) || file is "netstandard.dll" or "mscorlib.dll"))
        .Order(StringComparer.Ordinal)];

    /// <summary>
    /// Answers <paramref name="step"/> of the project at <paramref name="project"/> with <paramref name="answer"/> in place of
    /// its own: what a row needs the build tool to say that no project file makes it say. The generators' run is answered so
    /// for the project its folder holds.
    /// </summary>
    public void Answer(string project, MsbuildStep step, ProcessResult answer) => _answers[Key(step, project)] = answer;

    /// <summary>Answers <paramref name="step"/> of the project at <paramref name="project"/> as a failure that says <paramref name="said"/>.</summary>
    public void Fail(string project, MsbuildStep step, string said) => Answer(project, step, Result(1, said + "\n"));

    /// <summary>
    /// Answers the generators' run for the project at <paramref name="project"/> - for the project its folder holds - as a
    /// compiler that ran them, writing what they make, then went on to errors of the build's own and failed saying
    /// <paramref name="said"/>.
    /// </summary>
    public void FailAfterGenerators(string project, string said) => _after[Key(MsbuildStep.Generators, project)] = said;

    /// <summary>
    /// Answers the generators' run for the project at <paramref name="project"/> - for the project its folder holds - as one that
    /// writes all they make but the file named <paramref name="hint"/>, and fails saying <paramref name="said"/>: each build's, or that of the build for <paramref name="framework"/> alone.
    /// </summary>
    public void FailWriting(string project, string hint, string said, string? framework = null) => _unwritten[Key(MsbuildStep.Generators, project)] = (hint, said, framework);

    /// <summary>
    /// Has the generators' run for the project at <paramref name="project"/> - for the project its folder holds - take the
    /// file at <paramref name="file"/> away as it starts, as another process may take a file of the tree while a sync binds
    /// it: what was planned of the file before is not there after.
    /// </summary>
    public void RemovesWhileGenerating(string project, string file) => _removes[Key(MsbuildStep.Generators, project)] = file;

    /// <summary>Has a run of generators of the project at <paramref name="project"/> take no file away from now on (<see cref="RemovesWhileGenerating"/>).</summary>
    public void KeepsWhileGenerating(string project) => _removes.Remove(Key(MsbuildStep.Generators, project));

    /// <summary>Answers <paramref name="step"/> of the project at <paramref name="project"/> as its own again, no answer given in its place.</summary>
    public void Unanswer(string project, MsbuildStep step) => _answers.Remove(Key(step, project));

    /// <summary>
    /// Has the design-time build of each framework of the project at <paramref name="project"/> give the compiler command line
    /// <paramref name="amend"/> makes of its own, the rest of its answer as its own: what a row needs a build's command line to
    /// say that no project file makes the double say - an option it never writes, a source no item names - from the next ask.
    /// </summary>
    public void Amends(string project, Func<IReadOnlyList<string>, IEnumerable<string>> amend) => _amends[Key(MsbuildStep.CommandLine, project)] = amend;

    /// <summary>Answers the compiler command line of the project at <paramref name="project"/> for <paramref name="framework"/> alone as a failure that says <paramref name="said"/>; its other frameworks answered as their own.</summary>
    public void Fail(string project, string framework, string said) => _answers[$"{Key(MsbuildStep.CommandLine, project)}|{framework}"] = Result(1, said + "\n");

    /// <summary>
    /// Tells of a package of generators, <paramref name="package"/>, no table of generators names, which a project holds by a
    /// <c>PackageReference</c>: its one generator, <c>{package}.Made</c>, writes <paramref name="files"/> by their hint names.
    /// </summary>
    public void Generator(string package, params (string Hint, string Text)[] files) => _generators[package] = files;

    /// <summary>
    /// Tells of a package of a library, <paramref name="package"/>, the double serves no other way, which a project holds by a
    /// <c>PackageReference</c>: its one assembly, of the package's name, compiled of <paramref name="source"/> - a stand-in of
    /// another version of a library than the ones every row is given - saying it is of the release <paramref name="release"/>;
    /// where none is given, of the one the double gives an assembly of its name (<see cref="Emit(string, string)"/>) - but where
    /// it is given an assembly version (<paramref name="version"/>), which it bears then, and of no informational version
    /// where it is given no release.
    /// </summary>
    public void Library(string package, string source, string? release = null, string? version = null) => _libraries[package] = (source, release, version);

    /// <summary>What a run started with <paramref name="environment"/> sees: it, over the machine's own (<see cref="Variables"/>).</summary>
    public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        var sees = Variables.ToDictionary(variable => variable.Key, variable => (string?)variable.Value, Variables.Comparer);

        foreach (var (name, value) in environment)
        {
            if (value is null)
            {
                sees.Remove(name);
            }
            else
            {
                sees[name] = value;
            }
        }

        return sees;
    }

    /// <inheritdoc/>
    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The program C#'s projects are asked through runs the SDK's own MSBuild, and the one their generators run through its compiler, and this one is neither: each question and each run is a start's.
        if (request.Arguments.Contains(CSharpBuildTool.Program))
        {
            return Task.FromResult(Result(1, "error: the build tool double runs no program that asks MSBuild or a compiler\n"));
        }

        Started.Add(request);

        if (!Installed)
        {
            throw new ExecutableNotFoundException(request.FileName);
        }

        if (request.FileName != CSharpProjects.Dotnet)
        {
            return Task.FromResult(Result(1, $"error: '{request.FileName}' is not the build tool\n"));
        }

        if (!Sdk)
        {
            return Task.FromResult(Result(145, "The command could not be loaded, possibly because:\n  * You intended to execute a .NET SDK command:\n      A compatible .NET SDK was not found.\n"));
        }

        if (SdkAnswer(request.Arguments, request.WorkingDirectory) is { } sdk)
        {
            return Task.FromResult(sdk);
        }

        if (request.Arguments.FirstOrDefault(ReadByDotnet) is { } moved)
        {
            return Task.FromResult(Result(1, $"error: the build tool double does not answer a run given '{moved}', which dotnet passes MSBuild ahead of every other argument, so a response file's property given before it would win over it\n"));
        }

        return Task.FromResult(request.Arguments.ToArray() switch
        {
            ["msbuild", var naming, "-nologo", "-noAutoResponse", "-t:Restore", .. var rest, "-getProperty:MSBuildProjectFullPath"] when naming.EndsWith(".proj", StringComparison.Ordinal) && Restoring(rest) is { } from => RestoreAll(naming, from),
            ["msbuild", var path, "-nologo", "-noAutoResponse", "-t:Restore", .. var rest, "-getProperty:MSBuildProjectFullPath"] when Restoring(rest) is { } from => Step(MsbuildStep.Restore, path, () => Restore(path, from)),
            ["msbuild", var path, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", .. var rest] => Evaluating(request, path, rest[..Own(rest)], rest[Own(rest)..]),
            ["exec", var tool, var path, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", .. var rest] when tool == Path.Combine(SdkFolder, "MSBuild.dll") && rest[Own(rest)..] is [var asks, ..] && asks.StartsWith("-pp:", StringComparison.Ordinal) => Evaluating(request, path, rest[..Own(rest)], rest[Own(rest)..]),
            ["exec", var compiler, "/noconfig", var response] when _others.Values.Select(targets => Path.Combine(CSharpCompilers.CompilerBelow(targets), "csc.dll")).Append(Compiler).Contains(compiler, Paths) && response.StartsWith('@') && request.WorkingDirectory is { } folder
                => Step(MsbuildStep.Generators, Path.Combine(folder, "-"), () => Generated(response[1..], folder, cancellationToken)),
            _ => Unanswered(request),
        });
    }

    /// <summary>
    /// The answer of a run of the build tool on <paramref name="path"/>, told to read no response file of its own, given
    /// <paramref name="carried"/> - what the project's response files give its evaluation, each spelt by a name the owner of
    /// them carries (<see cref="MSBuildResponseFiles.CarriedNames"/>) - before <paramref name="own"/>, what the run asks. A run
    /// of the machine is given none.
    /// </summary>
    private ProcessResult Evaluating(ProcessRequest request, string path, string[] carried, string[] own) => own switch
    {
        _ when own.SequenceEqual(Properties) => Step(MsbuildStep.Properties, path, () => Evaluate(path)),
        ["-t:GenerateRestoreGraphFile", var graph, .. var asked] when graph.StartsWith(GraphOutput, StringComparison.Ordinal) && asked.SequenceEqual(Properties)
            => Step(MsbuildStep.RestoreGraph, path, () => Step(MsbuildStep.Properties, path, () => Graphed(path, Uri.UnescapeDataString(graph[GraphOutput.Length..]), request))),
        ["-t:Compile", var framework, .. var asked, var response] when framework.StartsWith(FrameworkSet, StringComparison.Ordinal) && asked.Where(argument => !Placing.Any(set => argument.StartsWith(set, StringComparison.Ordinal))).SequenceEqual(Designed.Concat(AskedItems)) && response.StartsWith('@')
            => _answers.TryGetValue($"{Key(MsbuildStep.CommandLine, path)}|{framework[FrameworkSet.Length..]}", out var one) ? one : Step(MsbuildStep.CommandLine, path, () => CommandLine(path, framework[FrameworkSet.Length..], Asked(response[1..], "-getItem:"), Asked(response[1..], "-getProperty:"), Compiling([.. carried, .. asked]))),
        [var preprocessed, var framework, .. var design] when preprocessed.StartsWith("-pp:", StringComparison.Ordinal) && framework.StartsWith(FrameworkSet, StringComparison.Ordinal) && design.SequenceEqual(Designed)
            => Step(MsbuildStep.Preprocess, path, () => Preprocess(path, preprocessed["-pp:".Length..])),
        _ when own.Length == WrittenAsked.Length + 1 + Designed.Length && own[..WrittenAsked.Length].SequenceEqual(WrittenAsked) && own[WrittenAsked.Length].StartsWith(FrameworkSet, StringComparison.Ordinal) && own[(WrittenAsked.Length + 1)..].SequenceEqual(Designed)
            => Step(MsbuildStep.Written, path, () => WhereWritten(path, own[WrittenAsked.Length][FrameworkSet.Length..], carried)),
        [var response] when carried.Length == 0 && response.StartsWith('@')
            => Step(MsbuildStep.Machine, path, () => Answered(path, response[1..], request.WorkingDirectory, request.Environment.TryGetValue(CSharpProjects.AllFunctions, out var all) && all == "1")),
        [var framework, .. var design, var response] when framework.StartsWith(FrameworkSet, StringComparison.Ordinal) && design.SequenceEqual(Designed) && response.StartsWith('@') && request.WorkingDirectory is { } started
            => Step(MsbuildStep.PropertyPass, Path.Combine(started, "-"), () => Pass(path, response[1..], started, [.. carried, framework, .. design])),
        _ => Unanswered(request),
    };

    /// <summary>The switches a design-time build of the resolver's is given its own places by, beside its design properties and the items it asks on its command line.</summary>
    private static readonly string[] Placing = [IntermediateSet, OutDirSet, DocumentationSet, KeptSet];

    /// <summary>
    /// The places a design-time build's arguments <paramref name="arguments"/> - what its response files give, then what the
    /// resolver's run asks - give it: its global properties (<see cref="Globals"/>), the resolver's own after the response
    /// files' and winning over them.
    /// </summary>
    private static Placement Compiling(string[] arguments) => new(Globals(arguments));

    /// <summary>
    /// The global properties <paramref name="arguments"/> give a run, as MSBuild reads each <c>-Property</c> switch: its
    /// parameters split at each <c>;</c> and <c>,</c>, each a name before its first <c>=</c> and its value after it, unescaped,
    /// the last of a name winning, names told apart by no case.
    /// </summary>
    private static Dictionary<string, string> Globals(IEnumerable<string> arguments)
    {
        var globals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var argument in arguments.Where(argument => argument.StartsWith(PropertySet, StringComparison.Ordinal)))
        {
            foreach (var value in argument[PropertySet.Length..].Split([';', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                if (value.Split('=', 2) is [{ Length: > 0 } name, var held])
                {
                    globals[name] = Uri.UnescapeDataString(held);
                }
            }
        }

        return globals;
    }

    /// <summary>
    /// The places a design-time build is given (<see cref="Compiling"/>): its global properties <paramref name="Globals"/> -
    /// its intermediate folder, its output folder and its documentation file among them, each null where none is given -
    /// and the global properties it keeps off a project it references.
    /// </summary>
    private sealed record Placement(IReadOnlyDictionary<string, string> Globals)
    {
        public string? Into => Globals.GetValueOrDefault("IntermediateOutputPath");

        public string? OutDir => Globals.GetValueOrDefault("OutDir");

        public string? Documentation => Globals.GetValueOrDefault("DocumentationFile");

        /// <summary>
        /// The intermediate folder a project it references by an item keeping <paramref name="removes"/> off it is evaluated
        /// with, as MSBuild passes a global property on: its own, unless it is kept off them (<see cref="Kept"/>).
        /// </summary>
        public string? IntoReferences(string removes) => Kept(removes).Contains("IntermediateOutputPath") ? null : Into;

        /// <summary>The output folder a project it references by an item keeping <paramref name="removes"/> off it is evaluated with: its own, unless it is kept off them (<see cref="Kept"/>).</summary>
        public string? OutDirOfReferences(string removes) => Kept(removes).Contains("OutDir") ? null : OutDir;

        /// <summary>
        /// The global properties kept off a project it references by an item whose <c>GlobalPropertiesToRemove</c> is
        /// <paramref name="removes"/>, as <c>ResolveProjectReferences</c> joins it with the build's
        /// <c>_GlobalPropertiesToRemoveFromProjectReferences</c> - straight after it, no separator between - and its
        /// <c>MSBuild</c> task splits them at each <c>;</c>.
        /// </summary>
        private HashSet<string> Kept(string removes)
            => new((removes + Globals.GetValueOrDefault("_GlobalPropertiesToRemoveFromProjectReferences")).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Where the resolver's run's own arguments begin in <paramref name="rest"/>, after what the project's response files give
    /// it (<see cref="Carried"/>): at the first no response file's switch is spelt as - or, of the copy of a property pass, which
    /// begins with the framework it asks, a global property spelt as a carried one is, at that framework before the design
    /// properties and the response file it ends with.
    /// </summary>
    private static int Own(string[] rest)
        => rest is [.., var framework, _, _, _, _, var response] && framework.StartsWith(FrameworkSet, StringComparison.Ordinal) && rest[^5..^1].SequenceEqual(Designed) && response.StartsWith('@')
            ? rest.Length - 6
            : rest.TakeWhile(Carried).Count();

    /// <summary>
    /// The restore of every project the one at <paramref name="naming"/> names, as NuGet's targets restore them: each as its own restore is
    /// answered, every other restored where one fails, and the run failed then, saying what each that failed said.
    /// </summary>
    private ProcessResult RestoreAll(string naming, Sources from)
    {
        var results = XDocument.Parse(File.ReadAllText(naming)).Descendants("RestoreGraphProjectInputItems")
            .Select(item => Uri.UnescapeDataString(item.Attribute("Include")!.Value))
            .Select(path => Step(MsbuildStep.Restore, path, () => Restore(path, from)))
            .ToList();
        return Result(results.Any(result => result.ExitCode != 0) ? 1 : 0, string.Concat(results.Select(result => result.StandardOutput)));
    }

    /// <summary>
    /// Where a restore given <paramref name="rest"/> after the project and the switches every restore of the resolver's is
    /// given takes its packages from: each a switch a response file's is carried as (<see cref="Carried"/>), the properties
    /// it is evaluated by its own (<c>-RestoreProperty</c>) where one is given, else the global properties (<c>-Property</c>),
    /// as MSBuild restores - the last of a name winning, each <c>%XX</c> the character it escapes - their
    /// <c>RestoreConfigFile</c> the configuration it reads alone and <c>RestoreSources</c> its source alone. Null - no restore
    /// the double answers - where an argument is no such switch, or neither is given.
    /// </summary>
    private static Sources? Restoring(string[] rest)
    {
        if (!rest.All(Carried))
        {
            return null;
        }

        var properties = rest.Any(argument => argument.StartsWith("-RestoreProperty:", StringComparison.Ordinal)) ? "-RestoreProperty:" : "-Property:";
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var argument in rest.Where(argument => argument.StartsWith(properties, StringComparison.Ordinal)))
        {
            if (argument[properties.Length..].Split('=', 2) is [var name, var value])
            {
                values[name] = Uri.UnescapeDataString(value);
            }
        }

        var from = new Sources(values.GetValueOrDefault("RestoreConfigFile"), values.GetValueOrDefault("RestoreSources"));
        // A restore of the graph's writes beside no project it was not asked for.
        return from == Sources.Build || values.GetValueOrDefault("RestoreRecursive") != "false" ? null : from;
    }

    /// <summary>
    /// Whether <paramref name="argument"/> is a property <c>dotnet</c> reads itself - spelt as one of its own options' names, in
    /// their case (<c>-p</c>, <c>-property</c>, <c>-restoreProperty</c>, <c>-rp</c> and their like) - which it passes MSBuild
    /// ahead of every other argument it is given.
    /// </summary>
    private static bool ReadByDotnet(string argument)
        => new[] { "--property", "-property", "/property", "/p", "-p", "--p", "--restoreProperty", "-restoreProperty", "/restoreProperty", "-rp", "--rp", "/rp" }
            .Any(name => argument.StartsWith(name, StringComparison.Ordinal) && argument.Length > name.Length && argument[name.Length] is ':' or '=');

    /// <summary>Whether <paramref name="argument"/> is a switch a project's response files give its evaluation, as the owner of them carries one (<see cref="MSBuildResponseFiles.CarriedNames"/>).</summary>
    private static bool Carried(string argument)
        => MSBuildResponseFiles.CarriedNames.Any(name => argument.StartsWith($"-{name}", StringComparison.Ordinal) && (argument.Length == name.Length + 1 || argument[name.Length + 1] == ':'));

    /// <summary>What the double says of a command line it does not answer.</summary>
    /// <summary>
    /// <paramref name="path"/> as the build's compiler task writes it on its command line, and so as its <c>CommandLineArgs</c>
    /// item holds it: quoted where it holds whitespace or a character the command line reads otherwise (MSBuild's
    /// <c>CommandLineBuilder</c>), the quotes kept in the item, since the task splits its command line into items keeping
    /// every quote of an argument that does not begin with one (Roslyn's <c>SplitCommandLineIntoArguments</c>) - a switch's
    /// value; a source's path, quoted whole, is held bare.
    /// </summary>
    internal static string Spelt(string path) => path.Any(character => char.IsWhiteSpace(character) || character is '|' or '<' or '>' or ',' or ';' or '"') ? $"\"{path}\"" : path;

    private static ProcessResult Unanswered(ProcessRequest request) => Result(1, $"error: the build tool double does not answer 'dotnet {string.Join(' ', request.Arguments)}'\n");

    /// <inheritdoc/>
    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => LocatedAs is { } answers ? answers(command) : Installed ? new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command) : new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);

    /// <inheritdoc/>
    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

    /// <inheritdoc/>
    public void Dispose() => _sdk.Dispose();

    /// <summary>
    /// The files the build writes as sources of the project at <paramref name="project"/> for <paramref name="framework"/>, by
    /// their full paths, in the order its command line lists them: below <paramref name="intermediate"/> where its build is
    /// given that intermediate folder (<see cref="IntermediateOf"/>), else below its own.
    /// </summary>
    public static IReadOnlyList<string> Written(string project, string framework = "net10.0", string? intermediate = null)
    {
        var evaluation = Evaluation.Of(Path.GetFullPath(project), XDocument.Parse(File.ReadAllText(project)));
        return [.. evaluation.Writes(framework, intermediate is { } given ? Path.TrimEndingDirectorySeparator(given) : evaluation.Intermediate(framework)).Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)).Select(file => Path.GetFullPath(Path.Combine(evaluation.Folder, file.Path)))];
    }

    /// <summary>
    /// The intermediate folder the last design-time build of the project at <paramref name="project"/> for
    /// <paramref name="framework"/> it was given was given, as MSBuild reads it; null where it was given none, or no such build.
    /// </summary>
    public string? IntermediateOf(string project, string framework = "net10.0")
        => Started.LastOrDefault(request => request.Arguments is [_, var path, ..] && Paths.Equals(path, project) && request.Arguments.Contains("-t:Compile") && request.Arguments.Contains(FrameworkSet + framework)) is { } compiled
            ? Compiling([.. compiled.Arguments]).Into
            : null;

    private static string Key(MsbuildStep step, string project)
        => $"{step}|{Path.GetFullPath(step is MsbuildStep.Generators or MsbuildStep.PropertyPass ? Path.GetDirectoryName(Path.GetFullPath(project))! : project)}";

    private ProcessResult Step(MsbuildStep step, string project, Func<ProcessResult> answer)
    {
        var answered = _answers.TryGetValue(Key(step, project), out var given) ? given : answer();

        if (_then.TryGetValue(Key(step, project), out var queued) && queued.TryDequeue(out var then))
        {
            then();
        }

        return answered;
    }

    /// <summary>
    /// Has the next run of <paramref name="step"/> of the project at <paramref name="project"/> do <paramref name="then"/> once
    /// its answer is made, before it is given back - as another process may write while the build tool runs: each given
    /// once, in the order given.
    /// </summary>
    public void Then(string project, MsbuildStep step, Action then)
        => (_then.TryGetValue(Key(step, project), out var queued) ? queued : _then[Key(step, project)] = new()).Enqueue(then);

    /// <summary>
    /// The project file at <paramref name="path"/> as its build reads it, given the global properties <paramref name="globals"/>
    /// where a run is given any; or the build tool's failure where it is not there or does not load.
    /// </summary>
    private (Evaluation? Project, ProcessResult? Failed) Load(string path, IReadOnlyDictionary<string, string>? globals = null)
    {
        var full = Path.GetFullPath(path);

        if (!File.Exists(full))
        {
            return (null, Result(1, $"MSBUILD : error MSB1009: Project file does not exist.\nSwitch: {path}\n"));
        }

        try
        {
            return (Evaluation.Of(full, XDocument.Parse(File.ReadAllText(full)), globals, Variables), null);
        }
        catch (XmlException ex)
        {
            return (null, Result(1, $"{full}({ex.LineNumber},{ex.LinePosition}): error MSB4025: The project file could not be loaded. {ex.Message}\n"));
        }
    }

    /// <summary>
    /// A restore of the project at <paramref name="path"/> alone, which reads each it references, taking its packages from where
    /// <paramref name="from"/> says: its assets written where its build names them, or the package no source holds.
    /// </summary>
    private ProcessResult Restore(string path, Sources from)
    {
        RestoresOf.Add(path);
        var (project, failed) = Load(path);

        if (project is null)
        {
            return failed!;
        }

        var restored = new List<Evaluation>();
        var seen = new HashSet<string>(Paths);

        for (var pending = new Queue<Evaluation>([project]); pending.TryDequeue(out var next);)
        {
            if (!seen.Add(next.Full))
            {
                continue;
            }

            if (next.Packages.FirstOrDefault(package => Packaged(package) is null) is { } missing)
            {
                return Result(1, $"{next.Full} : error NU1101: Unable to find package {missing}. No packages exist with this id in source(s): offline\n");
            }

            restored.Add(next);

            foreach (var reference in next.References.Where(File.Exists))
            {
                pending.Enqueue(Evaluation.Of(reference, XDocument.Parse(File.ReadAllText(reference))));
            }
        }

        foreach (var one in restored.Take(1))
        {
            Write(one, from, ExpectedPackageFiles, Path.Combine(_sdk.Path, "packages"), package => _generators.ContainsKey(package) ? Analyzer(package) : null);
        }

        return Result(0, string.Join(string.Empty, restored.Take(1).Select(one => $"  Restored {one.Full}.\n")));
    }

    /// <summary>
    /// Writes what a restore of the project at <paramref name="project"/> writes beside its assets - the assets, the
    /// dependency graph it restored from, the props and targets files for its build and its no-op cache - as the double's
    /// restore writes them: a row's project restored as it stands, by its build's own restore, with no restore asked.
    /// </summary>
    public static void Restored(string project) => Write(Evaluation.Of(Path.GetFullPath(project), XDocument.Parse(File.ReadAllText(project))), Sources.Build, []);

    /// <summary>
    /// Writes the assets, the dependency graph, the props and targets files and the no-op cache of a restore of
    /// <paramref name="one"/> that took its packages from where <paramref name="from"/> says, where its build names its assets -
    /// the cache expecting each of <paramref name="expected"/>, each laid out where it is not there. Its assets say the project
    /// they are of and hold each package it took, as NuGet's do: the folder <paramref name="packages"/> its packages stand in
    /// and the analyzer <paramref name="analyzers"/> says each brought there - no package, where they are not given.
    /// </summary>
    private static void Write(Evaluation one, Sources from, IReadOnlyList<string> expected, string? packages = null, Func<string, string?>? analyzers = null)
    {
        foreach (var file in expected.Where(file => !File.Exists(file)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, string.Empty);
        }

        var folder = Path.GetDirectoryName(one.Assets)!;
        Directory.CreateDirectory(folder);
        File.WriteAllText(one.Assets, Json(writer =>
        {
            writer.WriteNumber("version", 3);
            writer.WriteStartObject("libraries");

            foreach (var package in analyzers is null ? [] : one.Packages.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                writer.WriteStartObject($"{package}/1.0.0");
                writer.WriteString("type", "package");
                writer.WriteString("path", package.ToLowerInvariant());
                writer.WriteStartArray("files");
                (analyzers?.Invoke(package) is { } analyzer ? [$"{Analyzers}/{Path.GetFileName(analyzer)}"] : Array.Empty<string>()).ToList().ForEach(writer.WriteStringValue);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteStartObject("packageFolders");

            if (packages is not null)
            {
                writer.WriteStartObject(packages);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteStartObject("project");
            writer.WriteStartObject("restore");
            writer.WriteString("projectPath", one.Full);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }));
        File.WriteAllText(Path.Combine(folder, Path.GetFileName(one.Full) + CSharpPreparation.GraphEnding), Graph(one, from));
        File.WriteAllText(Path.Combine(folder, Path.GetFileName(one.Full) + CSharpSdkReads.PropsEnding), "<Project />\n");
        File.WriteAllText(Path.Combine(folder, Path.GetFileName(one.Full) + CSharpSdkReads.TargetsEnding), "<Project />\n");
        File.WriteAllText(Path.Combine(folder, CSharpPreparation.NoOpCache), Json(writer =>
        {
            writer.WriteNumber("version", 2);
            writer.WriteString("dgSpecHash", "double");
            writer.WriteBoolean("success", true);
            writer.WriteString("projectFilePath", one.Full);
            writer.WriteStartArray("expectedPackageFiles");
            expected.ToList().ForEach(writer.WriteStringValue);
            writer.WriteEndArray();
            writer.WriteStartArray("logs");
            writer.WriteEndArray();
        }));
    }

    /// <summary>
    /// The dependency graph a restore of <paramref name="project"/> restores from, as the build gives it: the project, and each
    /// project of the closure of its references with its frameworks, its packages and its references - what a change of
    /// which a restore must be run again for - and where it takes its packages from, as <paramref name="from"/> says: the
    /// configuration files it reads and its sources, as NuGet writes them in each project's restore metadata, with the
    /// project's path and - where <paramref name="packagesOf"/> tells it - the folder its restore keeps its packages in.
    /// </summary>
    private static string Graph(Evaluation project, Sources from, Func<Evaluation, string>? packagesOf = null)
    {
        var closure = new List<Evaluation>();
        var seen = new HashSet<string>(Paths);

        for (var pending = new Queue<Evaluation>([project]); pending.TryDequeue(out var next);)
        {
            if (!seen.Add(next.Full))
            {
                continue;
            }

            closure.Add(next);

            foreach (var reference in next.References.Where(File.Exists))
            {
                pending.Enqueue(Evaluation.Of(Path.GetFullPath(reference), XDocument.Parse(File.ReadAllText(reference))));
            }
        }

        return Json(writer =>
        {
            writer.WriteNumber("format", 1);
            writer.WriteStartObject("restore");

            // The build gives every project of the closure as one to restore; a restore writes beside a project's assets that project alone.
            foreach (var one in packagesOf is null ? [project] : closure)
            {
                writer.WriteStartObject(one.Full);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteStartObject("projects");

            foreach (var one in closure)
            {
                writer.WriteStartObject(one.Full);
                writer.WriteStartArray("frameworks");
                one.Frameworks.ToList().ForEach(writer.WriteStringValue);
                writer.WriteEndArray();
                writer.WriteStartArray("packages");
                one.Packages.ToList().ForEach(writer.WriteStringValue);
                writer.WriteEndArray();
                writer.WriteStartArray("references");
                one.References.ToList().ForEach(writer.WriteStringValue);
                writer.WriteEndArray();
                writer.WriteStartObject("restore");
                writer.WriteString("projectPath", one.Full);

                if (packagesOf is not null)
                {
                    writer.WriteString("packagesPath", packagesOf(one));
                }

                writer.WriteStartArray("configFilePaths");
                (from.Configuration is { } only ? [only] : Configurations(one.Full)).ToList().ForEach(writer.WriteStringValue);
                writer.WriteEndArray();
                writer.WriteStartObject("sources");
                writer.WriteStartObject(from.Source ?? NuGetOrg);
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        });
    }

    /// <summary>
    /// The properties of the project at <paramref name="path"/>, as <see cref="Evaluate"/> gives them, with the dependency graph
    /// of its restore written to <paramref name="graph"/> first - each project's packages folder as NuGet reads it in the run
    /// <paramref name="request"/> (<see cref="PackagesOf"/>).
    /// </summary>
    private ProcessResult Graphed(string path, string graph, ProcessRequest request)
    {
        var (project, failed) = Load(path);

        if (project is null)
        {
            return failed!;
        }

        File.WriteAllText(graph, Graph(project, Sources.Build, one => PackagesOf(one, request)));
        return Evaluate(path);
    }

    /// <summary>
    /// The folder a restore of <paramref name="project"/> keeps its packages in, as NuGet reads it in the run
    /// <paramref name="request"/>: the project's <c>RestorePackagesPath</c>, else <c>NUGET_PACKAGES</c> of the environment the
    /// run sees - what it is started with over the machine's (<see cref="Variables"/>) - else the user's configuration's
    /// (<see cref="UserPackages"/>), else NuGet's default (<see cref="DefaultPackages"/>).
    /// </summary>
    private string PackagesOf(Evaluation project, ProcessRequest request)
        => project.Declared("RestorePackagesPath") is { Length: > 0 } declared ? declared
            : (request.Environment.TryGetValue("NUGET_PACKAGES", out var started) ? started : Variables.GetValueOrDefault("NUGET_PACKAGES")) is { Length: > 0 } variable ? variable
            : UserPackages ?? DefaultPackages;

    /// <summary>The source every NuGet configuration names, as the double reads them: nuget.org's.</summary>
    private const string NuGetOrg = "https://api.nuget.org/v3/index.json";

    /// <summary>The user's own NuGet configuration, which a build's own restore reads after the repository's.</summary>
    private const string UserConfiguration = "~/.nuget/NuGet/NuGet.Config";

    /// <summary>The configuration files a build's own restore of the project at <paramref name="project"/> reads: each <c>nuget.config</c> at its folder or above it, nearest first, then the user's.</summary>
    private static IEnumerable<string> Configurations(string project)
    {
        for (var folder = Path.GetDirectoryName(project); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (File.Exists(Path.Combine(folder, "nuget.config")))
            {
                yield return Path.Combine(folder, "nuget.config");
            }
        }

        yield return UserConfiguration;
    }

    /// <summary>Where a restore takes its packages from: the one configuration it reads alone, the one source alone, or neither - every configuration a build's own restore reads, and the sources they name.</summary>
    /// <param name="Configuration">The configuration file it reads alone (<c>RestoreConfigFile</c>).</param>
    /// <param name="Source">The source it takes its packages from alone (<c>RestoreSources</c>).</param>
    private sealed record Sources(string? Configuration, string? Source)
    {
        /// <summary>A build's own restore's: every configuration it reads, and the sources they name.</summary>
        public static Sources Build { get; } = new(null, null);
    }

    /// <summary>The properties the resolver asks of the project at <paramref name="path"/>, as the build tool gives them.</summary>
    private ProcessResult Evaluate(string path)
    {
        var (project, failed) = Load(path);

        return project is null ? failed! : Result(0, Json(writer =>
        {
            writer.WriteStartObject("Properties");
            writer.WriteString("Language", project.Many ? string.Empty : "C#");
            writer.WriteString("TargetFramework", project.Many ? string.Empty : project.Frameworks.FirstOrDefault() ?? string.Empty);
            writer.WriteString("TargetFrameworks", project.Many ? string.Join(';', project.Frameworks) : string.Empty);
            writer.WriteString("ProjectAssetsFile", project.Many ? string.Empty : project.Assets);
            writer.WriteString("MSBuildProjectExtensionsPath", Path.GetDirectoryName(project.Assets) + Path.DirectorySeparatorChar);
            writer.WriteString("MSBuildToolsPath", SdkFolder);
            writer.WriteString("NetCoreRoot", DotnetRoot);
            writer.WriteString("RoslynTargetsPath", _others.GetValueOrDefault(path) ?? RoslynTargetsPath);
            writer.WriteEndObject();
        }));
    }

    /// <summary>What a response file asks by <paramref name="switch"/> - the item types (<c>-getItem:</c>) or the properties (<c>-getProperty:</c>), one a line - in its order.</summary>
    private static IReadOnlyList<string> Asked(string response, string @switch)
        => [.. File.ReadAllLines(response).Where(line => line.StartsWith(@switch, StringComparison.Ordinal)).Select(line => line[@switch.Length..])];

    /// <summary>The SDK's props, which an SDK project imports first; placed when a preprocessed project first names it.</summary>
    private string SdkProps => Placed(Path.Combine("sdk", "Sdks", "Microsoft.NET.Sdk", "Sdk", "Sdk.props"), () => Encoding.UTF8.GetBytes("<Project>\n  <PropertyGroup>\n    <UsingMicrosoftNETSdk>true</UsingMicrosoftNETSdk>\n  </PropertyGroup>\n" + SdkPropsMore + "</Project>\n"));

    /// <summary>
    /// The SDK's targets, which an SDK project imports last - its default <c>.resx</c> items and the task that gives the
    /// compiler's command line (<c>CscCommandLineArgs</c>) - placed when a preprocessed project first names it.
    /// </summary>
    private string SdkTargets => Placed(
        Path.Combine("sdk", "Sdks", "Microsoft.NET.Sdk", "Sdk", "Sdk.targets"),
        () => Encoding.UTF8.GetBytes("<Project>\n  <ItemGroup>\n    <EmbeddedResource Include=\"**/*.resx\" />\n  </ItemGroup>\n  <Import Project=\"$(MSBuildProjectFullPath).user\" Condition=\"Exists('$(MSBuildProjectFullPath).user')\" />\n" + SdkTargetsMore + "  <Target Name=\"CoreCompile\">\n    <Csc SkipCompilerExecution=\"true\">\n      <Output TaskParameter=\"CommandLineArgs\" ItemName=\"CscCommandLineArgs\" />\n    </Csc>\n  </Target>\n</Project>\n"));

    /// <summary>
    /// The preprocessed project of the project at <paramref name="path"/>, written to <paramref name="file"/> as MSBuild's
    /// preprocessor writes it: a comment naming the project, then its element with the SDK's props first and its targets last,
    /// and each import whose file is there, inlined in its place - each opened by a comment naming its tag and its file and
    /// closed by one naming the file it is in.
    /// </summary>
    private ProcessResult Preprocess(string path, string file)
    {
        var (project, failed) = Load(path);

        if (project is null)
        {
            return failed!;
        }

        Evaluation loaded = project;
        var root = new XElement("Project");
        Inline(root, "Project=\"Sdk.props\"", SdkProps, loaded.Full);

        foreach (var child in loaded.Root.Nodes())
        {
            if (child is XElement { Name.LocalName: "Import" } import)
            {
                Import(root, import, loaded.Full);
            }
            else
            {
                root.Add(child is XElement element ? new XElement(element) : child);
            }
        }

        Inline(root, "Project=\"Sdk.targets\"", SdkTargets, loaded.Full);
        new XDocument(new XDeclaration("1.0", "utf-8", null), new XComment($"\r\n{Rule}\r\n{loaded.Full}\r\n{Rule}\r\n"), root).Save(file);
        return Result(0, string.Empty);

        // The file at full, inlined into into where an import of it with the attributes said stands in the file at from, as
        // the preprocessor writes it.
        void Inline(XElement into, string said, string full, string from)
        {
            into.Add(new XComment($"\r\n{Rule}\r\n  <Import {said}>\r\n\r\n{full}\r\n{Rule}\r\n"));

            foreach (var child in XDocument.Parse(File.ReadAllText(full)).Root!.Nodes())
            {
                if (child is XElement { Name.LocalName: "Import" } import)
                {
                    Import(into, import, full);
                }
                else
                {
                    into.Add(child is XElement element ? new XElement(element) : child);
                }
            }

            into.Add(new XComment($"\r\n{Rule}\r\n  </Import>\r\n\r\n{from}\r\n{Rule}\r\n"));
        }

        // The import standing in the file at from: its file inlined where it is there, else its tag closed in a comment, as
        // the preprocessor writes an import that resolved to none.
        void Import(XElement into, XElement import, string from)
        {
            var named = (string?)import.Attribute("Project");
            var said = $"Project=\"{named}\"{((string?)import.Attribute("Sdk") is { } sdk ? $" Sdk=\"{sdk}\"" : string.Empty)}{((string?)import.Attribute("Condition") is { } condition ? $" Condition=\"{condition}\"" : string.Empty)}";

            if (Evaluation.Imported(loaded, from, import) is { } imported)
            {
                Inline(into, said, imported, from);
                return;
            }

            into.Add(new XComment($"<Import {said} />"));
        }
    }

    /// <summary>
    /// The compiler command line, the resolved references, what it copies to its output folder (<c>ReferenceCopyLocalPaths</c>),
    /// the items of each type of <paramref name="types"/> with the file declaring each and their metadata, and the value of each
    /// property of <paramref name="properties"/> its property groups set (empty where none does) of the project at
    /// <paramref name="path"/> for <paramref name="framework"/>, as a design-time build gives them; the files the build writes as
    /// sources written first, below the intermediate folder <paramref name="placed"/> gives where it gives one, else below its
    /// own; its output folder and its documentation file's made, as <c>PrepareForBuild</c> makes them, each where it is given
    /// one, else its own - its command line naming that file. Each project it references is evaluated with the intermediate
    /// folder and the output folder given unless they are kept off them, as MSBuild passes a global property on: its
    /// reference assembly named below the one, and the assembly it copies in the other, then.
    /// </summary>
    private ProcessResult CommandLine(string path, string framework, IReadOnlyList<string> types, IReadOnlyList<string> properties, Placement placed)
    {
        var (project, failed) = Load(path);

        if (project is null)
        {
            return failed!;
        }

        if (!File.Exists(project.Assets))
        {
            return Result(1, Unrestored(path) + "\n");
        }

        if (!project.Frameworks.Contains(framework, StringComparer.OrdinalIgnoreCase))
        {
            return Result(1, $"{Resolution}(266,5): error NETSDK1005: Assets file '{project.Assets}' doesn't have a target for '{framework}'. Ensure that restore has run and that you have included '{framework}' in the TargetFrameworks for your project. [{project.Full}]\n");
        }

        // Its intermediate files are written where it is given them, as MSBuild's targets write through IntermediateOutputPath;
        // PrepareForBuild makes its output folder and its documentation file's, each where it is given one, else its own.
        var intermediate = placed.Into is { } given ? Path.TrimEndingDirectorySeparator(given) : project.Intermediate(framework);
        var documentation = placed.Documentation ?? project.Documentation;

        foreach (var folder in new[] { placed.OutDir ?? project.Output(framework), documentation is { } file ? Path.GetDirectoryName(file) : null }.Where(folder => folder is { Length: > 0 }).OfType<string>())
        {
            Directory.CreateDirectory(Path.GetFullPath(folder, project.Folder));
        }

        foreach (var (file, text) in project.Writes(framework, intermediate))
        {
            var full = Path.GetFullPath(Path.Combine(project.Folder, file));

            if (!File.Exists(full) || File.ReadAllText(full) != text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
        }

        var regex = Placed(RegexGenerator, () => Regex.Value);
        var packaged = project.Packages.SelectMany(package => Packaged(package) ?? []).ToList();
        var analyzers = project.Packages.Where(_generators.ContainsKey).Select(Analyzer).Prepend(regex)
            .Concat(project.Generators.Select(generator => Built(generator, framework, placed.OutDirOfReferences(project.Removes(generator)))))
            .ToList();
        var referenced = project.References.Select(reference => (Project: reference, Assembly: Referenced(reference, framework, placed.IntoReferences(project.Removes(reference))))).ToList();
        var arguments = new List<string> { "/noconfig", "/unsafe-", "/checked-", "/fullpaths", "/nostdlib+", "/errorreport:prompt", "/warn:9", $"/define:TRACE;DEBUG;NET;{framework.ToUpperInvariant().Replace('.', '_')};NETCOREAPP", "/highentropyva+" };

        if (project.Nullable is { } nullable)
        {
            arguments.Add($"/nullable:{nullable}");
        }

        if (project.LangVersion is { } language)
        {
            arguments.Add($"/langversion:{language}");
        }

        arguments.AddRange(Framework.Concat(packaged).Concat(project.IsRazor ? [Placed(RazorLibrary, () => RazorDouble.Image)] : []).Concat(project.Assemblies).Concat(referenced.Select(reference => reference.Assembly)).Select(reference => $"/reference:{Spelt(reference)}"));
        arguments.AddRange(["/debug+", "/debug:portable", "/filealign:512", "/optimize-", $"/out:{Spelt(Path.Combine(intermediate, project.Name + ".dll"))}", $"/refout:{Spelt(Path.Combine(intermediate, "refint", project.Name + ".dll"))}", project.Exe ? "/target:exe" : "/target:library", "/warnaserror-", "/utf8output", "/deterministic+"]);
        if (documentation is { } documented)
        {
            arguments.Add($"/doc:{Spelt(Path.GetFullPath(documented, project.Folder))}");
        }

        arguments.Add($"/analyzerconfig:{Spelt(Path.Combine(intermediate, project.Name + ".GeneratedMSBuildEditorConfig.editorconfig"))}");
        arguments.AddRange(analyzers.Select(analyzer => $"/analyzer:{Spelt(analyzer)}"));
        arguments.AddRange(project.IsRazor ? [$"/analyzer:{Spelt(Placed(RazorGenerator, () => Regex.Value))}"] : []);
        arguments.AddRange(project.Additional.Concat(project.Razor).Select(file => $"/additionalfile:{Spelt(file)}"));
        arguments.AddRange(project.Sources());
        arguments.AddRange(project.Writes(framework, intermediate).Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)).Select(file => file.Path));
        arguments.Add("/warnaserror+:NU1605,SYSLIB0011");

        if (_amends.TryGetValue(Key(MsbuildStep.CommandLine, path), out var amend))
        {
            arguments = [.. amend(arguments)];
        }

        return Result(0, Json(writer =>
        {
            writer.WriteStartObject("Properties");

            foreach (var property in properties)
            {
                writer.WriteString(property, project.Answered(property));
            }

            writer.WriteEndObject();
            writer.WriteStartObject("Items");
            writer.WriteStartArray("CscCommandLineArgs");

            foreach (var argument in arguments)
            {
                writer.WriteStartObject();
                writer.WriteString("Identity", argument);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("ReferencePathWithRefAssemblies");

            // The framework's and the packages' assemblies as the SDK resolves them, marked so (ExternallyResolved); one named by
            // its path as the build's HintPath step found it.
            foreach (var assembly in Framework.Concat(packaged))
            {
                writer.WriteStartObject();
                writer.WriteString("Identity", assembly);
                writer.WriteString("FullPath", assembly);
                writer.WriteString("ExternallyResolved", "true");
                writer.WriteEndObject();
            }

            foreach (var assembly in project.Assemblies)
            {
                writer.WriteStartObject();
                writer.WriteString("Identity", assembly);
                writer.WriteString("FullPath", assembly);
                writer.WriteString("ResolvedFrom", "{HintPathFromItem}");
                writer.WriteEndObject();
            }

            foreach (var (reference, assembly) in referenced)
            {
                writer.WriteStartObject();
                writer.WriteString("Identity", assembly);
                writer.WriteString("FullPath", assembly);
                writer.WriteString("MSBuildSourceProjectFile", reference);
                writer.WriteString("ReferenceSourceTarget", "ProjectReference");
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("ReferenceCopyLocalPaths");

            foreach (var reference in project.References)
            {
                var assembly = Built(reference, framework, placed.OutDirOfReferences(project.Removes(reference)));
                writer.WriteStartObject();
                writer.WriteString("Identity", assembly);
                writer.WriteString("FullPath", assembly);
                writer.WriteString("MSBuildSourceProjectFile", reference);
                writer.WriteString("CopyLocal", "true");
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            foreach (var type in types)
            {
                writer.WriteStartArray(type);

                foreach (var (identity, full, declared, metadata) in project.Read(type, SdkTargets))
                {
                    writer.WriteStartObject();
                    writer.WriteString("Identity", identity);
                    writer.WriteString("FullPath", full);
                    writer.WriteString("DefiningProjectFullPath", declared);

                    foreach (var (name, value) in metadata)
                    {
                        writer.WriteString(name, value);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }));
    }

    /// <summary>
    /// Where the build of the project at <paramref name="path"/> for <paramref name="framework"/> writes, as its evaluation gives
    /// it, nothing built: the paths of its assembly and its reference assembly, its output folder and whether it is a common one,
    /// the folders it writes to (<c>BaseOutputPath</c>, <c>BaseIntermediateOutputPath</c>, <c>IntermediateOutputPath</c>,
    /// <c>MSBuildProjectExtensionsPath</c>) and its documentation file, as it names it (empty where none); or the build tool's
    /// failure where it is not there or does not load.
    /// </summary>
    private ProcessResult WhereWritten(string path, string framework, string[] carried)
    {
        var (project, failed) = Load(path, Globals(carried));

        if (project is null)
        {
            return failed!;
        }

        var intermediate = project.Intermediate(framework);

        return Result(0, Json(writer =>
        {
            writer.WriteStartObject("Properties");
            writer.WriteString("TargetPath", Path.GetFullPath(Path.Combine(project.Folder, project.Output(framework), project.Name + ".dll")));
            writer.WriteString("TargetRefPath", Path.Combine(Path.GetFullPath(Path.Combine(project.Folder, intermediate)), "ref", project.Name + ".dll"));
            writer.WriteString("OutDir", project.Output(framework) + Path.DirectorySeparatorChar);
            writer.WriteString("UseCommonOutputDirectory", project.CommonOutput);
            writer.WriteString("BaseOutputPath", project.BaseOutput + Path.DirectorySeparatorChar);
            writer.WriteString("BaseIntermediateOutputPath", project.BaseIntermediate + Path.DirectorySeparatorChar);
            writer.WriteString("IntermediateOutputPath", intermediate + Path.DirectorySeparatorChar);
            writer.WriteString("MSBuildProjectExtensionsPath", Path.GetFullPath(Path.Combine(project.Folder, project.BaseIntermediate)) + Path.DirectorySeparatorChar);
            writer.WriteString("DocumentationFile", project.Documentation ?? string.Empty);
            writer.WriteEndObject();
        }));
    }

    /// <summary>The SDK's targets that read a project's assets file, which say where the assets file is not there.</summary>
    private string Resolution => Path.Combine(_sdk.Path, "sdk", "Sdks", "Microsoft.NET.Sdk", "targets", "Microsoft.PackageDependencyResolution.targets");

    /// <summary>What the build tool says of the project at <paramref name="project"/> where its restore has not run: its error, naming the assets file its build names.</summary>
    public string Unrestored(string project)
    {
        var evaluation = Evaluation.Of(Path.GetFullPath(project), XDocument.Parse(File.ReadAllText(project)));
        return $"{Resolution}(266,5): error NETSDK1004: Assets file '{evaluation.Assets}' not found. Run a NuGet package restore to generate this file. [{evaluation.Full}]";
    }

    /// <summary>
    /// The reference assembly the build of the project at <paramref name="reference"/> writes for <paramref name="framework"/>
    /// where it builds for it, else for its first framework, which a project that references it is compiled against: below the
    /// intermediate folder <paramref name="into"/> where the build that references it passes it one - MSBuild passes a global
    /// property on to a reference's evaluation - else below its own.
    /// </summary>
    private string Referenced(string reference, string framework, string? into)
    {
        var (other, _) = Load(reference);
        var name = Path.GetFileNameWithoutExtension(reference);

        if (other is null)
        {
            return Path.Combine(Path.GetDirectoryName(reference)!, "obj", "Debug", framework, "ref", name + ".dll");
        }

        var nearest = other.Frameworks.FirstOrDefault(one => string.Equals(one, framework, StringComparison.OrdinalIgnoreCase)) ?? other.Frameworks.FirstOrDefault() ?? framework;
        return Path.Combine(Path.GetFullPath(Path.Combine(other.Folder, into ?? other.Intermediate(nearest))), "ref", name + ".dll");
    }

    /// <summary>
    /// The assembly the build of the project at <paramref name="generator"/> writes for <paramref name="framework"/> where it
    /// builds for it, else for its first framework (its <c>TargetPath</c>), which a project that runs it as an analyzer is given,
    /// and one that references it copies to its output folder; there or not: in the output folder <paramref name="outDir"/>
    /// where the build that references it passes it one - MSBuild passes a global property on to a reference's evaluation -
    /// else in its own.
    /// </summary>
    private string Built(string generator, string framework, string? outDir = null)
    {
        var (other, _) = Load(generator);
        var name = Path.GetFileNameWithoutExtension(generator);

        if (other is null)
        {
            return Path.Combine(outDir ?? Path.Combine(Path.GetDirectoryName(generator)!, "bin", "Debug", framework), name + ".dll");
        }

        var nearest = other.Frameworks.FirstOrDefault(one => string.Equals(one, framework, StringComparison.OrdinalIgnoreCase)) ?? other.Frameworks.FirstOrDefault() ?? framework;
        return Path.GetFullPath(Path.Combine(other.Folder, outDir ?? other.Output(nearest), name + ".dll"));
    }

    /// <summary>
    /// The build's compiler run for the generators over the response file at <paramref name="response"/>, from
    /// <paramref name="folder"/> (<see cref="Generate"/>), taking a file away as it starts where it is told to
    /// (<see cref="RemovesWhileGenerating"/>) and failing after them where it is told to (<see cref="FailAfterGenerators"/>).
    /// </summary>
    private ProcessResult Generated(string response, string folder, CancellationToken cancellationToken)
    {
        if (_removes.TryGetValue(Key(MsbuildStep.Generators, Path.Combine(folder, "-")), out var taken))
        {
            File.Delete(taken);
        }

        var ran = Generate(response, folder, stops: !_after.ContainsKey(Key(MsbuildStep.Generators, Path.Combine(folder, "-"))), cancellationToken);
        return ran.Succeeded && _after.TryGetValue(Key(MsbuildStep.Generators, Path.Combine(folder, "-")), out var said) ? Result(1, said + "\n") : ran;
    }

    /// <summary>
    /// The build's compiler run for the generators over the response file at <paramref name="response"/>, from
    /// <paramref name="folder"/>: what each generator it was told of makes, and what the SDK's regular-expression generator
    /// decides to write where the build runs it (<see cref="Regexes"/>), written where the run says, as the compiler lays it out;
    /// and, as the compiler fails before it runs a generator, CS0006 where a reference it is given is not there - a project's
    /// output no build made among them. As the compiler writes them (<c>CommonCompiler.CompileAndEmit</c>), the folders of a
    /// source a generator makes are made only where the folder the run says is there; else the source cannot be written, an
    /// error CS0016 of each.
    /// </summary>
    private ProcessResult Generate(string response, string folder, bool stops, CancellationToken cancellationToken)
    {
        var parsed = CSharpCommandLineParser.Default.Parse(["/noconfig", $"@{response}"], folder, sdkDirectory: null);

        if (parsed.MetadataReferences.FirstOrDefault(reference => !File.Exists(Path.GetFullPath(reference.Reference, folder))) is { Reference: { } missing })
        {
            return Result(1, $"error CS0006: Metadata file '{missing}' could not be found\n");
        }

        // As the compiler stops at an error of a source's syntax before it runs a generator, but where a row says it failed after them.
        var unparsed = parsed.SourceFiles.Where(source => stops && File.Exists(source.Path))
            .SelectMany(source => CSharpSyntaxTree.ParseText(File.ReadAllText(source.Path), parsed.ParseOptions, source.Path, cancellationToken: cancellationToken).GetDiagnostics(cancellationToken))
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic + "\n").ToList();

        if (unparsed.Count > 0)
        {
            return Result(1, string.Concat(unparsed));
        }

        var lines = File.ReadAllLines(response).Select(line => line.Trim()).ToList();
        var written = lines.Where(line => line.StartsWith("/generatedfilesout:", StringComparison.Ordinal)).Select(line => Unquoted(line["/generatedfilesout:".Length..])).LastOrDefault();

        if (written is null)
        {
            return Result(0, string.Empty);
        }

        var analyzers = lines.Where(line => line.StartsWith("/analyzer:", StringComparison.Ordinal)).Select(line => Unquoted(line["/analyzer:".Length..])).ToList();
        var unwritten = new List<string>();
        var (kept, said, only) = _unwritten.GetValueOrDefault(Key(MsbuildStep.Generators, Path.Combine(folder, "-")));

        if (only is not null && !parsed.AnalyzerConfigPaths.Where(File.Exists).SelectMany(File.ReadAllLines).Contains($"build_property.TargetFramework = {only}"))
        {
            kept = null;
        }


        void Write(string file, string text)
        {
            if (Path.GetFileName(file) == kept)
            {
                unwritten.Add(said + "\n");
                return;
            }

            if (!Directory.Exists(written))
            {
                unwritten.Add($"error CS0016: Could not write to output file '{file}' -- 'Could not find a part of the path '{file}'.'\n");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        foreach (var analyzer in analyzers)
        {
            var package = Path.GetFileNameWithoutExtension(analyzer);

            foreach (var (hint, text) in _generators.GetValueOrDefault(package) ?? [])
            {
                Write(Path.Combine(written, package, $"{package}.Made", hint), text);
            }
        }

        if (analyzers.Contains(RegexGenerator, Paths))
        {
            Regexes(parsed, written, Write, cancellationToken);
        }

        if (analyzers.Contains(RazorGenerator, Paths))
        {
            Razors(parsed, written, Write, cancellationToken);
        }

        return unwritten.Count == 0 ? Result(0, string.Empty) : Result(1, string.Concat(unwritten));
    }

    /// <summary>The framework's own assemblies as the double's compiler run reads them, each read once: they never change while the suite runs.</summary>
    private static readonly ConcurrentDictionary<string, MetadataReference> FrameworkReferences = new(StringComparer.Ordinal);

    /// <summary>
    /// What the SDK's regular-expression generator writes in the compiler run over the response file the compiler's parser read
    /// as <paramref name="parsed"/>: its stand-in (<see cref="RegexStandIn"/>) run on the compilation the response file makes -
    /// its sources, its references that are assemblies there, its options - by the compiler's own generator driver, and each
    /// source it writes put under <paramref name="written"/> as the compiler lays out the real generator's: its assembly's
    /// name, then its type's full name - each through <paramref name="write"/>, as the compiler writes it.
    /// </summary>
    private static void Regexes(CSharpCommandLineArguments parsed, string written, Action<string, string> write, CancellationToken cancellationToken)
    {
        var run = CSharpGeneratorDriver.Create(new RegexStandIn()).RunGenerators(Generating(parsed, cancellationToken), cancellationToken).GetRunResult();

        foreach (var made in run.Results.SelectMany(result => result.GeneratedSources))
        {
            write(Path.Combine(written, RegexStandIn.Assembly, $"{RegexStandIn.Assembly}.{RegexStandIn.Type}", made.HintName), made.SourceText.ToString());
        }
    }

    /// <summary>
    /// What the SDK's Razor generator writes in that run: its stand-in's (<see cref="RazorDouble"/>), of each Razor file the
    /// response file gives, by the path from the project's folder and the root namespace its analyzer configurations say, as
    /// the real one is told them.
    /// </summary>
    private void Razors(CSharpCommandLineArguments parsed, string written, Action<string, string> write, CancellationToken cancellationToken)
    {
        var (root, section, placed) = (string.Empty, string.Empty, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        foreach (var line in parsed.AnalyzerConfigPaths.Where(File.Exists).SelectMany(File.ReadAllLines))
        {
            if (line.StartsWith('['))
            {
                // As the compiler reads one: a character it reads as a pattern's, not written after a backslash, names no file.
                section = System.Text.RegularExpressions.Regex.Replace(line[1..^1], @"\\[*?{,;}\[\]#!]", string.Empty).IndexOfAny(['*', '?', '{', ',', '}', '[']) >= 0
                    ? string.Empty
                    : Path.GetFullPath(System.Text.RegularExpressions.Regex.Replace(line[1..^1], @"\\([*?{,;}\[\]#!])", "$1"));
            }
            else if (line.StartsWith("build_property.RootNamespace = ", StringComparison.Ordinal))
            {
                root = line["build_property.RootNamespace = ".Length..];
            }
            else if (line.StartsWith("build_metadata.AdditionalFiles.TargetPath = ", StringComparison.Ordinal))
            {
                placed[section] = Encoding.UTF8.GetString(Convert.FromBase64String(line["build_metadata.AdditionalFiles.TargetPath = ".Length..])).Replace('\\', '/');
            }
        }

        // A file no analyzer configuration places is one the real generator writes nothing of.
        var files = parsed.AdditionalFiles.Select(file => Path.GetFullPath(file.Path)).Where(file => RazorDouble.Is(file) && File.Exists(file) && placed.ContainsKey(file)).Select(file => (file, placed[file], File.ReadAllText(file))).ToList();

        foreach (var (hint, text) in RazorDouble.Of(files, root, Generating(parsed, cancellationToken)))
        {
            write(Path.Combine(written, RazorDouble.Assembly, RazorDouble.Type, hint), text);
        }
    }

    /// <summary>The compilation the response file the compiler's parser read as <paramref name="parsed"/> makes: its sources, its references that are assemblies there, its options.</summary>
    private static CSharpCompilation Generating(CSharpCommandLineArguments parsed, CancellationToken cancellationToken)
        => CSharpCompilation.Create(
            "generating",
            parsed.SourceFiles.Where(source => File.Exists(source.Path)).Select(source => CSharpSyntaxTree.ParseText(File.ReadAllText(source.Path), parsed.ParseOptions, source.Path, cancellationToken: cancellationToken)),
            parsed.MetadataReferences.Select(reference => reference.Reference).Where(IsAssembly)
                .Select(path => Framework.Contains(path, StringComparer.Ordinal) ? FrameworkReferences.GetOrAdd(path, one => MetadataReference.CreateFromFile(one)) : MetadataReference.CreateFromFile(path)),
            parsed.CompilationOptions);

    /// <summary>Whether the file at <paramref name="path"/> is there and is an image of .NET metadata - not a native image, not bytes of no image.</summary>
    private static bool IsAssembly(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new PEReader(stream);
            return reader.HasMetadata;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// A stand-in of the SDK's regular-expression generator, which the double's compiler run runs where a build runs the real
    /// one: it finds what to write as the real one does - each method the attribute it keys on marks, as the compiler binds the
    /// attribute (<c>ForAttributeWithMetadataName</c>), however the code writes the mark - and writes the body of each partial
    /// method so marked that returns a regular expression and takes nothing, of a class in no other type, in one file of the
    /// hint name the real one uses; nothing where the code marks nothing.
    /// </summary>
    private sealed class RegexStandIn : IIncrementalGenerator
    {
        /// <summary>The name of the real generator's assembly.</summary>
        public const string Assembly = "System.Text.RegularExpressions.Generator";

        /// <summary>The name of the real generator's type in its namespace, its assembly's name.</summary>
        public const string Type = "RegexGenerator";

        /// <summary>The name of the file it writes.</summary>
        public const string Hint = "RegexGenerator.g.cs";

        /// <inheritdoc/>
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var bodies = context.SyntaxProvider.ForAttributeWithMetadataName(
                "System.Text.RegularExpressions.GeneratedRegexAttribute",
                static (node, _) => node is MethodDeclarationSyntax,
                static (attributed, _) => attributed.TargetSymbol is IMethodSymbol { IsPartialDefinition: true, Parameters.Length: 0, ContainingType: { ContainingType: null, TypeKind: TypeKind.Class, IsGenericType: false } } method
                    && method.ReturnType.ToDisplayString() == "System.Text.RegularExpressions.Regex"
                    && attributed.Attributes[0].ConstructorArguments is [{ Value: string pattern }, ..]
                        ? Body(method, pattern)
                        : string.Empty);

            context.RegisterSourceOutput(bodies.Collect(), static (output, made) =>
            {
                if (made.Any(body => body.Length > 0))
                {
                    output.AddSource(Hint, "// <auto-generated/>\n" + string.Concat(made));
                }
            });
        }

        /// <summary>The part of <paramref name="method"/>'s class that gives it its body: the regular expression of <paramref name="pattern"/>.</summary>
        public static string Body(IMethodSymbol method, string pattern)
        {
            var type = method.ContainingType;
            var access = method.DeclaredAccessibility switch
            {
                Accessibility.Public => "public",
                Accessibility.Internal => "internal",
                Accessibility.Protected => "protected",
                Accessibility.ProtectedOrInternal => "protected internal",
                Accessibility.ProtectedAndInternal => "private protected",
                _ => "private",
            };
            var part = $"{(type.IsStatic ? "static " : string.Empty)}partial class {type.Name}\n{{\n    {access} {(method.IsStatic ? "static " : string.Empty)}partial global::System.Text.RegularExpressions.Regex {method.Name}() => new global::System.Text.RegularExpressions.Regex({Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(pattern, quote: true)});\n}}\n";

            return type.ContainingNamespace.IsGlobalNamespace ? part : $"namespace {type.ContainingNamespace.ToDisplayString()}\n{{\n{part}}}\n";
        }
    }

    /// <summary>The assemblies the package <paramref name="name"/> gives a project that references it; none for a package of generators alone; null where no source holds it.</summary>
    private IReadOnlyList<string>? Packaged(string name) => name switch
    {
        "xunit.v3" => [Placed(Path.Combine("packages", "xunit.v3", "lib", "net8.0", "xunit.v3.core.dll"), () => Xunit.Value)],
        RealXunit => [.. new[] { "xunit.v3.core.dll", "xunit.v3.common.dll", "xunit.v3.assert.dll", "Microsoft.Bcl.AsyncInterfaces.dll" }.Select(file => Path.Combine(AppContext.BaseDirectory, file))],
        FormerXunit => [Placed(Path.Combine("packages", FormerXunit, "lib", "netstandard1.1", "xunit.core.dll"), () => Former.Value)],
        LibraryStandIns.NUnit => [Placed(Path.Combine("packages", LibraryStandIns.NUnit, "lib", "net8.0", LibraryStandIns.NUnit + ".dll"), LibraryStandIns.CompiledNUnit)],
        "Microsoft.Extensions.DependencyInjection" => [typeof(Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions).Assembly.Location, typeof(Microsoft.Extensions.DependencyInjection.IServiceCollection).Assembly.Location],
        "System.CommandLine" => [typeof(System.CommandLine.Command).Assembly.Location],
        LibraryStandIns.Package =>
        [
            Placed(Path.Combine("packages", LibraryStandIns.Package.ToLowerInvariant(), "lib", "net10.0", LibraryStandIns.Package + ".dll"), LibraryStandIns.Compiled),
            Placed(Path.Combine("packages", LibraryStandIns.Package.ToLowerInvariant(), "lib", "net10.0", LibraryStandIns.TestFramework + ".dll"), LibraryStandIns.CompiledTestFramework),
        ],
        _ when _libraries.TryGetValue(name, out var library) => [Placed(Path.Combine("packages", name.ToLowerInvariant(), "lib", "net10.0", name + ".dll"), () => library.Version is not null || library.Release is not null ? Emit(name, library.Source, library.Release, library.Version) : Emit(name, library.Source))],
        _ when _generators.ContainsKey(name) => [],
        _ => null,
    };

    /// <summary>The folder of a package its C# analyzers stand in, as NuGet lays one out.</summary>
    private const string Analyzers = "analyzers/dotnet/cs";

    /// <summary>The full path of the generator the package <paramref name="package"/> brings, laid out where its restore puts it.</summary>
    private string Analyzer(string package) => Placed(Path.Combine(["packages", package.ToLowerInvariant(), .. Analyzers.Split('/'), package + ".dll"]), () => Emit(package, Generating(package, "Made")));

    /// <summary>The full path of the assembly <paramref name="bytes"/> makes, written at <paramref name="path"/> under the double's own folder where it is not there yet.</summary>
    private string Placed(string path, Func<byte[]> bytes)
    {
        var full = Path.Combine(_sdk.Path, path);

        if (!File.Exists(full))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes());
        }

        return full;
    }

    /// <summary>The source of one generator, <paramref name="type"/> in <paramref name="space"/>, which makes nothing in this process.</summary>
    private static string Generating(string space, string type)
        => $"namespace {space} {{ [Microsoft.CodeAnalysis.Generator] public sealed class {type} : Microsoft.CodeAnalysis.IIncrementalGenerator {{ public void Initialize(Microsoft.CodeAnalysis.IncrementalGeneratorInitializationContext context) {{ }} }} }}\n";

    /// <summary>
    /// A stand-in of xUnit v3's attributes and assertions, which no build of the suite may fetch: the attributes its data
    /// sources are read by (<see cref="CSharpLibraries.DataSources"/>) declared as xunit.v3.core declares them - by namespace,
    /// type, constructors, what each is built on and where it may be written - so the documentation ids the rules name are the
    /// ones the compiler binds a use of the stand-in to.
    /// </summary>
    internal const string XunitSource = """
        using System;

        namespace Xunit.v3
        {
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
            public abstract class DataAttribute : Attribute
            {
                public string Label { get; set; }

                public string Skip { get; set; }

                public Type SkipType { get; set; }

                public string SkipUnless { get; set; }

                public string SkipWhen { get; set; }

                public string TestDisplayName { get; set; }

                public string[] Traits { get; set; }
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
            public abstract class MemberDataAttributeBase : DataAttribute
            {
                protected MemberDataAttributeBase(string memberName, object[] arguments) { }

                public Type MemberType { get; set; }
            }
        }

        namespace Xunit
        {
            public class FactAttribute : Attribute
            {
                public string DisplayName { get; set; }

                public string Skip { get; set; }

                public Type SkipType { get; set; }

                public string SkipUnless { get; set; }

                public string SkipWhen { get; set; }
            }

            public class TheoryAttribute : FactAttribute { }

            public sealed class InlineDataAttribute(params object[] data) : Attribute { public object[] Data { get; } = data; }

            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Assembly, AllowMultiple = true)]
            public sealed class TraitAttribute(string name, string value) : Attribute
            {
                public string Name { get; } = name;

                public string Value { get; } = value;
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
            public sealed class MemberDataAttribute : Xunit.v3.MemberDataAttributeBase
            {
                public MemberDataAttribute(string memberName, params object[] arguments) : base(memberName, arguments) { }
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
            public class ClassDataAttribute : Xunit.v3.DataAttribute
            {
                public ClassDataAttribute(Type @class) { }
            }

            public sealed class ClassDataAttribute<TClass> : ClassDataAttribute
            {
                public ClassDataAttribute() : base(typeof(TClass)) { }
            }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
            public sealed class CollectionAttribute : Attribute
            {
                public CollectionAttribute(string name) { }

                public CollectionAttribute(Type type) { }
            }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
            public sealed class CollectionAttribute<TCollectionDefinition> : Attribute { }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
            public sealed class CollectionDefinitionAttribute : Attribute
            {
                public CollectionDefinitionAttribute() { }

                public CollectionDefinitionAttribute(string name) { }

                public bool DisableParallelization { get; set; }
            }

            public interface ICollectionFixture<TFixture> where TFixture : class { }

            public static class Assert
            {
                public static void Equal<T>(T expected, T actual) { }

                public static void Equal<T>(T expected, T actual, Func<T, T, bool> comparer) { }

                public static void Equal(double expected, double actual, int precision) { }

                public static void NotEqual<T>(T expected, T actual) { }

                public static void True(bool condition) { }

                public static void False(bool condition) { }

                public static void Null(object value) { }

                public static void NotNull(object value) { }

                public static void Empty(System.Collections.IEnumerable collection) { }

                public static void NotEmpty(System.Collections.IEnumerable collection) { }

                public static T Single<T>(System.Collections.Generic.IEnumerable<T> collection) => default!;

                public static void Contains<T>(T expected, System.Collections.Generic.IEnumerable<T> collection) { }

                public static void StartsWith(string expectedStartString, string actualString, StringComparison comparisonType) { }

                public static T Throws<T>(Action action) where T : Exception => default!;
            }
        }
        """;

    /// <summary>
    /// The assembly <paramref name="name"/> compiled of <paramref name="source"/> against the framework's own assemblies and the
    /// compiler's: of a framework's assembly whose data rules are read, saying it is of the newest release they are read of
    /// (<see cref="CSharpLibraries.DataLines"/>), as a package restored of that release is; of any other, of none.
    /// </summary>
    internal static byte[] Emit(string name, string source)
        => Emit(name, source, CSharpLibraries.DataLines.Values.Where(line => line.Assembly == name).Select(line => line.Highest.ToString(3)).FirstOrDefault());

    /// <summary>
    /// The assembly <paramref name="name"/> compiled of <paramref name="source"/> against the framework's own assemblies, the
    /// compiler's and each of <paramref name="references"/> - other assemblies' images - saying it is of the release
    /// <paramref name="release"/> as a package's build stamps it - its informational version - where one is given, and bearing
    /// the assembly version <paramref name="version"/> where one is given.
    /// </summary>
    internal static byte[] Emit(string name, string source, string? release, string? version = null, params IReadOnlyList<byte[]> references)
    {
        SyntaxTree[] trees =
        [
            CSharpSyntaxTree.ParseText(source),
            .. release is null ? [] : new[] { CSharpSyntaxTree.ParseText($"[assembly: System.Reflection.AssemblyInformationalVersion(\"{release}\")]") },
            .. version is null ? [] : new[] { CSharpSyntaxTree.ParseText($"[assembly: System.Reflection.AssemblyVersion(\"{version}\")]") },
        ];
        var compilation = CSharpCompilation.Create(
            name,
            trees,
            [
                .. Framework.Append(typeof(IIncrementalGenerator).Assembly.Location).Distinct(StringComparer.Ordinal).Select(path => MetadataReference.CreateFromFile(path)),
                .. references.Select(image => MetadataReference.CreateFromImage(image)),
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);

        return emitted.Success
            ? stream.ToArray()
            : throw new InvalidOperationException($"The stand-in '{name}' does not compile: {string.Join("; ", emitted.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))}");
    }

    private static string Unquoted(string text) => text.Length > 1 && text[0] == '"' && text[^1] == '"' ? text[1..^1] : text;

    /// <summary>The build tool's JSON of what <paramref name="write"/> writes, indented as it writes it.</summary>
    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static ProcessResult Result(int code, string output) => new(code, output, string.Empty, TimeSpan.Zero, TimedOut: false);

    /// <summary>
    /// The build tool's answer of the plain project of calls of the machine at <paramref name="path"/>, started from
    /// <paramref name="from"/>: each property its response file asks - each call's value as its own properties fill it, each
    /// <c>%XX</c> of theirs the character it escapes, answered by <see cref="Machine"/>, and the project's own path - as JSON,
    /// but one asked alone as its bare value, as the build tool answers it; or a failure naming the first value it holds no
    /// answer of; or, where a value calls a function the build tool does not make available (<see cref="Unavailable"/>), a
    /// failure naming no line, as the build tool refuses it before it evaluates any.
    /// </summary>
    private ProcessResult Answered(string path, string response, string? from, bool allFunctions)
    {
        var text = File.ReadAllText(path);
        Machined.Add((text, from));
        var elements = XDocument.Parse(text, LoadOptions.SetLineInfo).Root!.Elements("PropertyGroup").Elements().ToDictionary(element => element.Name.LocalName, StringComparer.OrdinalIgnoreCase);
        var defined = elements.ToDictionary(element => element.Key, element => element.Value.Value, StringComparer.OrdinalIgnoreCase);
        var answers = new List<(string Name, string Value)>();

        foreach (var value in defined.Values)
        {
            foreach (var refused in allFunctions ? Refused : [.. Unavailable, .. Refused])
            {
                var at = value.IndexOf(refused, StringComparison.OrdinalIgnoreCase);

                if (at >= 0 && (at + refused.Length == value.Length || !char.IsAsciiLetterOrDigit(value[at + refused.Length])))
                {
                    var type = refused[1..refused.IndexOf(']', StringComparison.Ordinal)];
                    var member = refused[(refused.IndexOf("::", StringComparison.Ordinal) + 2)..];
                    return Result(1, $"MSBUILD : error MSB4185: The function \"{member}\" on type \"{type}\" is not available for execution as an MSBuild property function. [{path}]\n");
                }
            }
        }

        foreach (var name in Asked(response, "-getProperty:"))
        {
            if (name == "MSBuildProjectFullPath")
            {
                answers.Add((name, Path.GetFullPath(path)));
                continue;
            }

            var filled = System.Text.RegularExpressions.Regex.Replace(defined[name], @"\$\(([A-Za-z_][A-Za-z0-9_-]*)\)", match => defined.TryGetValue(match.Groups[1].Value, out var value) ? Uri.UnescapeDataString(value) : match.Value);

            if (!Machine.TryGetValue(filled, out var answer))
            {
                var at = (System.Xml.IXmlLineInfo)elements[name];
                return Result(1, $"{path}({at.LineNumber},{at.LinePosition - 1}): error MSB4184: The expression \"{filled}\" cannot be evaluated. [{path}]\n");
            }

            answers.Add((name, answer));
        }

        if (answers is [var alone])
        {
            return Result(0, alone.Value + "\n");
        }

        return Result(0, Json(writer =>
        {
            writer.WriteStartObject("Properties");

            foreach (var (name, value) in answers)
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
        }));
    }

    /// <summary>
    /// The build tool's answer of the copy of a project's property pass at <paramref name="path"/>, started from
    /// <paramref name="from"/>, given <paramref name="given"/>: its properties set in order, as the build tool's first pass sets
    /// them - the global properties given first (<c>-p:</c>), never set over; each property group, each property and each
    /// <c>When</c> of a <c>Choose</c> - the first that holds, else its <c>Otherwise</c> - read where its condition holds; each
    /// <c>$(Name)</c> and <c>$(Name.Trim())</c> filled with the value set so far - else, as the build tool reads a property
    /// none sets, the environment variable so named; empty where none is - and each folder a
    /// <c>GetDirectoryNameOfFileAbove</c> finds its name in, as <see cref="Evaluation.Valued"/> finds it - and each property
    /// its response file asks, each <c>%XX</c> of its value the character it escapes, as JSON; empty where none is set. A
    /// condition holds as the double reads it (<see cref="Holds"/>). A namespace declaration on any element but the project's
    /// fails it at that element's line, as the build tool refuses one (<c>MSB4066</c>).
    /// </summary>
    private ProcessResult Pass(string path, string response, string from, IReadOnlyList<string> given)
    {
        var text = File.ReadAllText(path);
        Passed.Add((text, from, given));

        if (XDocument.Parse(text, LoadOptions.SetLineInfo).Root!.Descendants().FirstOrDefault(element => element.Attributes().Any(attribute => attribute.IsNamespaceDeclaration)) is { } declaring)
        {
            var at = (IXmlLineInfo)declaring;
            return Result(1, $"{path}({at.LineNumber},{at.LinePosition}): error MSB4066: The attribute \"xmlns\" in element <{declaring.Name.LocalName}> is unrecognized.\n");
        }
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Each global property given, by either spelling, the last of a name winning, as the build tool reads them.
        foreach (var argument in given)
        {
            if (new[] { "-p:", "-Property:" }.FirstOrDefault(prefix => argument.StartsWith(prefix, StringComparison.Ordinal)) is { } prefix
                && argument[prefix.Length..].Split('=', 2) is [var name, var value])
            {
                values[name] = value;
            }
        }

        var global = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);

        Read(XDocument.Parse(text).Root!);

        return Result(0, Json(writer =>
        {
            writer.WriteStartObject("Properties");

            foreach (var name in Asked(response, "-getProperty:"))
            {
                writer.WriteString(name, Uri.UnescapeDataString(values.GetValueOrDefault(name, string.Empty)));
            }

            writer.WriteEndObject();
        }));

        // What an element of property groups and Chooses sets, in order.
        void Read(XElement holding)
        {
            foreach (var child in holding.Elements())
            {
                if (child.Name.LocalName == "PropertyGroup" && Holds(Filled((string?)child.Attribute("Condition"))))
                {
                    foreach (var property in child.Elements().Where(property => Holds(Filled((string?)property.Attribute("Condition")))))
                    {
                        if (!global.ContainsKey(property.Name.LocalName))
                        {
                            values[property.Name.LocalName] = Filled(property.Value);
                        }
                    }
                }
                else if (child.Name.LocalName == "Choose" && child.Elements().FirstOrDefault(when => when.Name.LocalName == "Otherwise" || Holds(Filled((string?)when.Attribute("Condition")))) is { } taken)
                {
                    Read(taken);
                }
            }
        }

        // A text, each property it reads filled with the value set so far, else the environment's, and each folder above it
        // looks its name up in found.
        string Filled(string? said)
            => Aboves(System.Text.RegularExpressions.Regex.Replace(said ?? string.Empty, @"\$\(([A-Za-z_][A-Za-z0-9_-]*)(\.Trim\(\))?\)", match => match.Groups[2].Success ? Value(match.Groups[1].Value).Trim() : Value(match.Groups[1].Value)));

        // The value set so far of a property, else the environment variable so named, as the build tool reads one none sets.
        string Value(string name)
            => values.TryGetValue(name, out var value) ? value : Variables.GetValueOrDefault(name, string.Empty);
    }

    /// <summary><paramref name="text"/> with each <c>$([MSBuild]::GetDirectoryNameOfFileAbove(start, 'name'))</c> its start's properties filled the folder it finds its name in (<see cref="Above"/>).</summary>
    private static string Aboves(string text)
        => System.Text.RegularExpressions.Regex.Replace(text, @"\$\(\[MSBuild\]::GetDirectoryNameOfFileAbove\(([^,()]+),\s*'([^']+)'\)\)", match => Above(match.Groups[1].Value.Trim(), match.Groups[2].Value));

    /// <summary>The first folder from <paramref name="start"/> up that holds <paramref name="name"/>, as the build tool walks them; empty where none does.</summary>
    private static string Above(string start, string name)
    {
        for (var at = start; at is not null; at = Path.GetDirectoryName(at))
        {
            if (File.Exists(Path.Combine(at, name)))
            {
                return at;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Whether a condition, its properties filled, holds as the double reads it: empty, it holds; <c>or</c>, <c>and</c>,
    /// <c>!</c> and parentheses as the build tool reads them; two operands - quoted text, which a function's quoted arguments
    /// stand in, or a word - compared by <c>==</c> or <c>!=</c>, their case ignored; an operand alone holds unless it is
    /// <c>false</c> - a function's call, <c>Exists</c> among them, holds.
    /// </summary>
    private static bool Holds(string condition)
    {
        var at = 0;
        return condition.Trim().Length == 0 || Or();

        bool Or()
        {
            var value = And();

            while (Word("or"))
            {
                value = And() | value;
            }

            return value;
        }

        bool And()
        {
            var value = Unary();

            while (Word("and"))
            {
                value = Unary() & value;
            }

            return value;
        }

        bool Unary()
        {
            Skip();

            if (Take("!"))
            {
                return !Unary();
            }

            if (Take("("))
            {
                var value = Or();
                Skip();
                Take(")");
                return value;
            }

            var left = Operand();
            Skip();
            return Take("==") ? string.Equals(left, Operand(), StringComparison.OrdinalIgnoreCase)
                : Take("!=") ? !string.Equals(left, Operand(), StringComparison.OrdinalIgnoreCase)
                : !string.Equals(left, "false", StringComparison.OrdinalIgnoreCase);
        }

        string Operand()
        {
            Skip();

            // Quoted text ends at the first quote outside the parentheses it opens, as a function's quoted arguments stand.
            if (at < condition.Length && condition[at] == '\'')
            {
                var from = ++at;

                for (var depth = 0; at < condition.Length && (depth > 0 || condition[at] != '\''); at++)
                {
                    depth += condition[at] == '(' ? 1 : condition[at] == ')' ? -1 : 0;
                }

                return condition[from..at++];
            }

            var start = at;

            while (at < condition.Length && !char.IsWhiteSpace(condition[at]) && condition[at] is not (')' or '=' or '!'))
            {
                if (condition[at] == '(')
                {
                    for (var depth = 0; at < condition.Length; at++)
                    {
                        depth += condition[at] == '(' ? 1 : condition[at] == ')' ? -1 : 0;

                        if (depth == 0)
                        {
                            break;
                        }
                    }
                }

                at++;
            }

            return condition[start..at];
        }

        bool Word(string word)
        {
            Skip();

            if (at + word.Length <= condition.Length && string.Compare(condition, at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0 && (at + word.Length == condition.Length || !char.IsLetter(condition[at + word.Length])))
            {
                at += word.Length;
                return true;
            }

            return false;
        }

        bool Take(string token)
        {
            if (string.CompareOrdinal(condition, at, token, 0, token.Length) == 0)
            {
                at += token.Length;
                return true;
            }

            return false;
        }

        void Skip()
        {
            while (at < condition.Length && char.IsWhiteSpace(condition[at]))
            {
                at++;
            }
        }
    }

    /// <summary>What a project file says to its build, as an SDK project's evaluation reads it: the parts the double answers of.</summary>
    private sealed class Evaluation
    {
        private readonly XDocument _document;

        /// <summary>The global properties it is evaluated with, which win over what its property groups set.</summary>
        private readonly IReadOnlyDictionary<string, string> _globals;

        /// <summary>The variables of the machine it is evaluated on (<see cref="Variables"/>), which a property none sets is read of.</summary>
        private readonly IReadOnlyDictionary<string, string> _variables;

        private Evaluation(string full, XDocument document, IReadOnlyDictionary<string, string>? globals, IReadOnlyDictionary<string, string>? variables)
        {
            _variables = variables ?? new Dictionary<string, string>();
            Full = full;
            Folder = Path.GetDirectoryName(full)!;
            Name = Path.GetFileNameWithoutExtension(full);
            _document = document;
            _globals = globals ?? new Dictionary<string, string>();
        }

        public string Full { get; }

        public string Folder { get; }

        public string Name { get; }

        public static Evaluation Of(string full, XDocument document, IReadOnlyDictionary<string, string>? globals = null, IReadOnlyDictionary<string, string>? variables = null) => new(full, document, globals, variables);

        /// <summary>The project file's element.</summary>
        public XElement Root => _document.Root!;

        /// <summary>
        /// The full path of the file <paramref name="import"/> of the file at <paramref name="from"/> names, its folder put for
        /// <c>$(MSBuildThisFileDirectory)</c> and the project's for <c>$(MSBuildProjectDirectory)</c>, relative to its own
        /// folder; null where it names none there, which the build skips, and where an <c>Sdk</c> attribute names the SDK
        /// whose resolver finds it, which the double has none of besides the SDK it places itself.
        /// </summary>
        public static string? Imported(Evaluation project, string from, XElement import)
        {
            if ((string?)import.Attribute("Project") is not { Length: > 0 } named || import.Attribute("Sdk") is not null)
            {
                return null;
            }

            if (project.Valued(named, from) is not { Length: > 0 } made)
            {
                return null;
            }

            var full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(from)!, made));
            return File.Exists(full) ? full : null;
        }

        /// <summary>
        /// What <paramref name="text"/>, written in the file at <paramref name="from"/>, makes: its folder put for
        /// <c>$(MSBuildThisFileDirectory)</c>, the project's for <c>$(MSBuildProjectDirectory)</c>, the project file for
        /// <c>$(MSBuildProjectFullPath)</c>, the folder a <c>GetDirectoryNameOfFileAbove</c> finds its name in (empty where
        /// none), and each other property's value its property groups set (empty where none); null where it calls another
        /// function, which the double does not evaluate.
        /// </summary>
        public string? Valued(string text, string from)
        {
            var made = text.Replace("$(MSBuildThisFileDirectory)", Path.GetDirectoryName(from) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                .Replace("$(MSBuildProjectDirectory)", Folder, StringComparison.Ordinal)
                .Replace("$(MSBuildProjectFullPath)", Full, StringComparison.Ordinal);
            made = Aboves(made);
            made = System.Text.RegularExpressions.Regex.Replace(made, @"\$\(([A-Za-z_][A-Za-z0-9_-]*)\)", match => Property(match.Groups[1].Value) is { } value ? Valued(value, Full) ?? "$(" : string.Empty);
            return made.Contains("$(", StringComparison.Ordinal) ? null : made;
        }

        /// <summary>
        /// The value a design-time build's answer gives the property <paramref name="name"/>: the project file's and its
        /// folder for <c>MSBuildProjectFullPath</c> and <c>MSBuildProjectDirectory</c>; else the last value a property group of
        /// a target of the project and its imports sets - its targets run before the answer is given, after the evaluation -
        /// else the last value the project and its imports set, made as <see cref="Valued"/> makes it where it can be, as
        /// written where it calls a function the double does not evaluate; else, as the build tool reads a property none sets,
        /// the environment variable so named; empty where none is.
        /// </summary>
        public string Answered(string name)
            => name switch
            {
                "MSBuildProjectFullPath" => Full,
                "MSBuildProjectDirectory" => Folder,
                _ => (Targeted(name) ?? Declared(name)) is { } value ? Valued(value, Full) ?? value : _variables.GetValueOrDefault(name, string.Empty),
            };

        /// <summary>The last value of the property <paramref name="name"/> a property group of a target of the project and the files it imports sets, in the order the build reads them; null where none sets it.</summary>
        private string? Targeted(string name)
            => Declaring().SelectMany(declaring => declaring.Root.Elements("Target").Elements("PropertyGroup").Elements(name)).Select(element => element.Value.Trim()).LastOrDefault();

        /// <summary>The project file and each file it imports, at any remove, each with its element, in the order the build reads them.</summary>
        private IEnumerable<(string Full, XElement Root)> Declaring()
        {
            var seen = new HashSet<string>(Paths);
            var order = new List<(string, XElement)>();
            Walk(Full, Root);

            // The SDK's targets import the project's .user file last, where it is there.
            if (File.Exists(Full + ".user"))
            {
                Walk(Full + ".user", XDocument.Parse(File.ReadAllText(Full + ".user")).Root!);
            }

            return order;

            void Walk(string full, XElement root)
            {
                if (!seen.Add(full))
                {
                    return;
                }

                order.Add((full, root));

                foreach (var import in root.Elements("Import"))
                {
                    if (Imported(this, full, import) is { } imported)
                    {
                        Walk(imported, XDocument.Parse(File.ReadAllText(imported)).Root!);
                    }
                }
            }
        }

        /// <summary>Whether it names its frameworks as many (<c>TargetFrameworks</c>).</summary>
        public bool Many => Property("TargetFrameworks") is { Length: > 0 };

        public IReadOnlyList<string> Frameworks => Many
            ? Property("TargetFrameworks")!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : Property("TargetFramework") is { Length: > 0 } one ? [one] : [];

        public bool Exe => string.Equals(Property("OutputType"), "Exe", StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether its builds write to a common output directory (<c>UseCommonOutputDirectory</c>), which they copy nothing to, as the build gives it: empty where it is not set.</summary>
        public string CommonOutput => Property("UseCommonOutputDirectory") ?? string.Empty;

        public string? Nullable => Property("Nullable");

        /// <summary>The C# its compiler is given to compile in (<c>LangVersion</c>); its framework's default where it names none.</summary>
        public string? LangVersion => Property("LangVersion");

        public IReadOnlyList<string> References => [.. ProjectReferences(analyzer: false)];

        /// <summary>The projects whose output its builds run as an analyzer - a <c>ProjectReference</c> whose <c>OutputItemType</c> is <c>Analyzer</c> - by their full paths.</summary>
        public IReadOnlyList<string> Generators => [.. ProjectReferences(analyzer: true)];

        public IReadOnlyList<string> Packages => Items("PackageReference", "Include");

        /// <summary>Whether it is of an SDK whose builds compile Razor files.</summary>
        public bool IsRazor => (string?)_document.Root?.Attribute("Sdk") is "Microsoft.NET.Sdk.Razor" or "Microsoft.NET.Sdk.Web";

        /// <summary>The Razor files its build compiles, by their full paths: each below its folder, but what its builds write, and each elsewhere its <c>Content</c> items name.</summary>
        public IReadOnlyList<string> Razor
            => !IsRazor ? [] : [.. Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
                .Where(file => RazorDouble.Is(file) && !Path.GetRelativePath(Folder, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" || part.StartsWith('.')))
                .Concat(Items("Content", "Include").Select(file => Path.GetFullPath(Path.Combine(Folder, file))).Where(RazorDouble.Is)).Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)];

        /// <summary>The path its build gives the Razor file at <paramref name="file"/> in the project: from its folder, or, of one elsewhere, its name, as a linked item's.</summary>
        private string Linked(string file) => Path.GetRelativePath(Folder, file) is var from && from.StartsWith("..", StringComparison.Ordinal) ? Path.GetFileName(file) : from;

        /// <summary>The files its analyzers and generators are given to read (its <c>AdditionalFiles</c> items), by their full paths.</summary>
        public IReadOnlyList<string> Additional => [.. Items("AdditionalFiles", "Include").Select(file => Path.GetFullPath(Path.Combine(Folder, file)))];

        /// <summary>The assemblies its <c>Reference</c> items name by a <c>HintPath</c>, by their full paths: each that is there, as the build's resolution of them finds it - one that is not, it leaves unresolved.</summary>
        public IReadOnlyList<string> Assemblies
            => [.. _document.Root?.Elements("ItemGroup").Elements("Reference").Select(item => item.Element("HintPath")?.Value.Trim()).OfType<string>().Select(hint => Path.GetFullPath(Path.Combine(Folder, hint))).Where(File.Exists) ?? []];

        /// <summary>The folder its restore and its builds write under: its artifacts' where it uses them, else <c>obj</c> beside it.</summary>
        private string? Artifacts => string.Equals(Property("UseArtifactsOutput"), "true", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(Property("ArtifactsPath") ?? Path.Combine(Folder, "artifacts"))
            : null;

        public string Assets => Path.Combine(Artifacts is { } artifacts ? Path.Combine(artifacts, "obj", Name) : Path.Combine(Folder, "obj"), "project.assets.json");

        /// <summary>The folder a build for <paramref name="framework"/> writes its intermediate files to, as its build names it: relative to the project's where it is beside it.</summary>
        public string Intermediate(string framework) => Artifacts is { } artifacts
            ? Path.Combine(artifacts, "obj", Name, Many ? $"debug_{framework}" : "debug")
            : Path.Combine("obj", "Debug", framework);

        /// <summary>The folder its builds write their outputs under (<c>BaseOutputPath</c>), as its build names it: relative to the project's where it is beside it.</summary>
        public string BaseOutput => Artifacts is { } artifacts ? Path.Combine(artifacts, "bin", Name) : "bin";

        /// <summary>The folder its builds and its restore write their intermediate files under (<c>BaseIntermediateOutputPath</c>; <c>MSBuildProjectExtensionsPath</c>, whole), as its build names it: relative to the project's where it is beside it.</summary>
        public string BaseIntermediate => Artifacts is { } artifacts ? Path.Combine(artifacts, "obj", Name) : "obj";

        /// <summary>The folder a build for <paramref name="framework"/> writes its assembly to, as its build names it: the one its <c>OutDir</c> names where it names one, else relative to the project's where it is beside it.</summary>
        public string Output(string framework) => Property("OutDir") is { Length: > 0 } set
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(set, Folder))
            : Artifacts is { } artifacts
                ? Path.Combine(artifacts, "bin", Name, Many ? $"debug_{framework}" : "debug")
                : Path.Combine("bin", "Debug", framework);

        /// <summary>The documentation file its builds write, as its <c>DocumentationFile</c> names it, from the project's folder or whole; null where it names none.</summary>
        public string? Documentation => Property("DocumentationFile") is { Length: > 0 } documentation ? documentation : null;

        /// <summary>The sources its items compile: each <c>.cs</c> file under its folder - none under <c>bin</c>, <c>obj</c> or a folder whose name starts with a dot - then each it includes, less each it removes, as the items name them.</summary>
        public IReadOnlyList<string> Sources()
        {
            var removed = Items("Compile", "Remove").Select(path => Path.GetFullPath(Path.Combine(Folder, path))).ToHashSet(Paths);
            return [.. Globbed("*.cs").Concat(Items("Compile", "Include").SelectMany(Expanded)).Where(file => !removed.Contains(Path.GetFullPath(Path.Combine(Folder, file))))];
        }

        /// <summary>
        /// The items of the type <paramref name="type"/> its build holds, each as its item names it, by its full path from the
        /// project's folder, the file declaring it and its metadata (each attribute but its <c>Include</c>): each the project
        /// and the files it imports include, its folder put for <c>$(MSBuildThisFileDirectory)</c>, one whose file name holds
        /// a <c>*</c> each file of its folder that name matches - and, of its <c>EmbeddedResource</c> items, each <c>.resx</c>
        /// under its folder first, as the SDK's default items (<paramref name="sdk"/>) take them - then each a task of a target
        /// makes of that type, with the metadata its task gives it (<see cref="Made"/>).
        /// </summary>
        public IReadOnlyList<(string Identity, string FullPath, string DeclaredIn, IReadOnlyList<(string Name, string Value)> Metadata)> Read(string type, string sdk)
            => [.. (type == "EmbeddedResource" ? Globbed("*.resx").Select(file => (file, sdk, (IReadOnlyList<(string, string)>)[])) : [])
                .Concat(Declaring().SelectMany(declaring => declaring.Root.Elements("ItemGroup").Elements(type)
                    .Where(item => item.Attribute("Include") is not null)
                    .SelectMany(item => Expanded(((string)item.Attribute("Include")!).Replace("$(MSBuildThisFileDirectory)", Path.GetDirectoryName(declaring.Full)! + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        .Select(include => (include, declaring.Full, (IReadOnlyList<(string, string)>)[.. item.Attributes().Where(attribute => attribute.Name.LocalName != "Include").Select(attribute => (attribute.Name.LocalName, attribute.Value))])))))
                .Concat(Made(type, new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Select(made => (made.Include, made.DeclaredIn, made.Metadata)))
                .Select(item => (item.Item1, Path.GetFullPath(Path.Combine(Folder, item.Item1)), item.Item2, item.Item3))
                .DistinctBy(item => item.Item2, Paths)];

        /// <summary>
        /// The items of the type <paramref name="type"/> a task of a target of the project or a file it imports makes: the file
        /// its <c>Include</c> names, with the metadata its <c>AdditionalMetadata</c> gives (<c>Name=Value</c>, <c>;</c> between),
        /// where an <c>Output</c> of it names the type - its <c>ItemName</c> with the value its property groups give put for each
        /// <c>$(Name)</c>, and each value an item of the type it names holds for <c>%(Type.Name)</c>, those a task makes among
        /// them, as the build batches its task; one naming a property function, or the metadata of no type, names none. A type
        /// among <paramref name="making"/>, whose items are being made, makes none again, so a name made of its own items ends.
        /// </summary>
        private IEnumerable<(string Include, string DeclaredIn, IReadOnlyList<(string Name, string Value)> Metadata)> Made(string type, IReadOnlySet<string> making)
        {
            var now = new HashSet<string>(making, StringComparer.OrdinalIgnoreCase);

            if (!now.Add(type))
            {
                return [];
            }

            return [.. Declaring().SelectMany(declaring => declaring.Root.Elements("Target").Elements()
                .Where(task => task.Attribute("Include") is not null && task.Elements("Output").Any(output => Names((string?)output.Attribute("ItemName") ?? string.Empty, now).Contains(type, StringComparer.OrdinalIgnoreCase)))
                .Select(task => ((string)task.Attribute("Include")!, declaring.Full, (IReadOnlyList<(string, string)>)[.. ((string?)task.Attribute("AdditionalMetadata") ?? string.Empty)
                    .Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(pair => pair.Split('=', 2))
                    .Where(pair => pair.Length == 2)
                    .Select(pair => (pair[0].Trim(), pair[1].Trim()))])))];
        }

        /// <summary>The item types <paramref name="named"/>, an <c>ItemName</c>, names as the build makes them (<see cref="Made"/>), none made again of a type among <paramref name="making"/>.</summary>
        private IEnumerable<string> Names(string named, IReadOnlySet<string> making)
        {
            var start = named.IndexOf("%(", StringComparison.Ordinal);

            if (start >= 0)
            {
                var end = named.IndexOf(')', start);
                var dot = named.IndexOf('.', start);

                return end < 0 || dot < 0 || dot > end ? []
                    : Declaring().SelectMany(declaring => declaring.Root.Elements("ItemGroup").Elements(named[(start + 2)..dot]))
                        .Select(item => (string?)item.Attribute(named[(dot + 1)..end]) ?? string.Empty)
                        .Concat(Made(named[(start + 2)..dot], making).Select(made => made.Metadata.FirstOrDefault(pair => string.Equals(pair.Name, named[(dot + 1)..end], StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty))
                        .Distinct(StringComparer.Ordinal)
                        .SelectMany(value => Names(named[..start] + value + named[(end + 1)..], making));
            }

            var expanded = named;

            for (var at = expanded.IndexOf("$(", StringComparison.Ordinal); at >= 0; at = expanded.IndexOf("$(", StringComparison.Ordinal))
            {
                var close = expanded.IndexOf(')', at);

                if (close < 0 || expanded[(at + 2)..close] is var property && !property.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-'))
                {
                    return [];
                }

                expanded = expanded[..at] + (Declared(property) ?? string.Empty) + expanded[(close + 1)..];
            }

            return expanded.Length > 0 && !expanded.Contains("@(", StringComparison.Ordinal) ? [expanded] : [];
        }

        /// <summary>The include <paramref name="include"/> itself, or, where its file name holds a <c>*</c>, each file of its folder that name matches by its full path, in order, as the build tool expands a glob.</summary>
        private IEnumerable<string> Expanded(string include)
        {
            var full = Path.GetFullPath(Path.Combine(Folder, include));
            var folder = Path.GetDirectoryName(full)!;
            return !Path.GetFileName(full).Contains('*') ? [include]
                : Directory.Exists(folder) ? Directory.EnumerateFiles(folder, Path.GetFileName(full)).Order(StringComparer.Ordinal)
                : [];
        }

        /// <summary>Each file under its folder <paramref name="pattern"/> matches, by its path from it, in order: none under <c>bin</c>, <c>obj</c> or a folder whose name starts with a dot, as an SDK project's default items leave them out.</summary>
        private IEnumerable<string> Globbed(string pattern)
            => Directory.EnumerateFiles(Folder, pattern, SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(Folder, file))
                .Where(file => file.Split(Path.DirectorySeparatorChar) is var parts && parts[0] is not ("bin" or "obj") && !parts[..^1].Any(part => part.StartsWith('.')))
                .Order(StringComparer.Ordinal);

        /// <summary>The files its build writes for <paramref name="framework"/> before its compiler runs, each with its text: its analyzer configuration, and the sources an SDK project's build writes - its global usings, its framework's attribute, its assembly's information - below its intermediate folder <paramref name="intermediate"/>, where it writes them.</summary>
        public IReadOnlyList<(string Path, string Text)> Writes(string framework, string intermediate)
        {
            var written = new List<(string Path, string Text)>
            {
                (Path.Combine(intermediate, Name + ".GeneratedMSBuildEditorConfig.editorconfig"), $"is_global = true\nbuild_property.TargetFramework = {framework}\nbuild_property.RootNamespace = {Name}\nbuild_property.ProjectDir = {Folder}{Path.DirectorySeparatorChar}\n{string.Concat(Razor.Select(file => $"\n[{System.Text.RegularExpressions.Regex.Replace(file.Replace('\\', '/'), @"[*?{,;}\[\]#!]", @"\$0")}]\nbuild_metadata.AdditionalFiles.TargetPath = {Convert.ToBase64String(Encoding.UTF8.GetBytes(Linked(file)))}\n"))}"),
            };

            if (Property("ImplicitUsings") is "enable" or "true")
            {
                var usings = Packages.Contains("xunit.v3", StringComparer.Ordinal) ? Usings.Append("Xunit") : Usings;
                written.Add((Path.Combine(intermediate, Name + ".GlobalUsings.g.cs"), "// <auto-generated/>\n" + string.Concat(usings.Select(name => $"global using global::{name};\n"))));
            }

            if (Property("GenerateTargetFrameworkAttribute") is not "false" && framework.StartsWith("net", StringComparison.Ordinal) && framework.Contains('.', StringComparison.Ordinal))
            {
                var version = framework[3..];
                written.Add((Path.Combine(intermediate, $".NETCoreApp,Version=v{version}.AssemblyAttributes.cs"), $"// <autogenerated />\nusing System;\nusing System.Reflection;\n[assembly: global::System.Runtime.Versioning.TargetFrameworkAttribute(\".NETCoreApp,Version=v{version}\", FrameworkDisplayName = \".NET {version}\")]\n"));
            }

            if (Property("GenerateAssemblyInfo") is not "false")
            {
                written.Add((Path.Combine(intermediate, Name + ".AssemblyInfo.cs"), $"// <auto-generated/>\nusing System;\nusing System.Reflection;\n\n[assembly: System.Reflection.AssemblyCompanyAttribute(\"{Name}\")]\n[assembly: System.Reflection.AssemblyConfigurationAttribute(\"Debug\")]\n[assembly: System.Reflection.AssemblyProductAttribute(\"{Name}\")]\n[assembly: System.Reflection.AssemblyTitleAttribute(\"{Name}\")]\n[assembly: System.Reflection.AssemblyVersionAttribute(\"1.0.0.0\")]\n"));
            }

            return written;
        }

        /// <summary>The last value of the property <paramref name="name"/> the property groups of the project and the files it imports set, in the order the build reads them; null where none sets it.</summary>
        public string? Declared(string name)
            => Declaring().SelectMany(declaring => declaring.Root.Elements("PropertyGroup").Elements(name)).Select(element => element.Value.Trim()).LastOrDefault();

        /// <summary>The value of the global property <paramref name="name"/> it is evaluated with; else the last value its property groups set, its project's folder put for <c>$(MSBuildProjectDirectory)</c>; null where none sets it.</summary>
        private string? Property(string name)
            => _globals.TryGetValue(name, out var global) ? global : _document.Root?.Elements("PropertyGroup").Elements(name).Select(element => element.Value.Trim().Replace("$(MSBuildProjectDirectory)", Folder, StringComparison.Ordinal)).LastOrDefault();

        /// <summary>Each project it references, by its full path: those whose output is an analyzer where <paramref name="analyzer"/>, the others otherwise.</summary>
        private IEnumerable<string> ProjectReferences(bool analyzer)
            => (_document.Root?.Elements("ItemGroup").Elements("ProjectReference") ?? [])
                .Where(item => string.Equals((string?)item.Attribute("OutputItemType"), "Analyzer", StringComparison.OrdinalIgnoreCase) == analyzer)
                .Select(item => (string?)item.Attribute("Include"))
                .OfType<string>()
                .Select(include => Path.GetFullPath(Path.Combine(Folder, include)));

        /// <summary>
        /// The global properties its item of the project at <paramref name="reference"/> keeps off that project, as its
        /// <c>GlobalPropertiesToRemove</c> metadata names them; empty where it names none.
        /// </summary>
        public string Removes(string reference)
            => (_document.Root?.Elements("ItemGroup").Elements("ProjectReference") ?? [])
                .Where(item => (string?)item.Attribute("Include") is { } include && Paths.Equals(Path.GetFullPath(Path.Combine(Folder, include)), reference))
                .Select(item => (string?)item.Attribute("GlobalPropertiesToRemove"))
                .LastOrDefault() ?? string.Empty;

        /// <summary>The <paramref name="attribute"/> of each item of the type <paramref name="type"/> its item groups hold, in order.</summary>
        private IReadOnlyList<string> Items(string type, string attribute)
            => [.. _document.Root?.Elements("ItemGroup").Elements(type).Select(item => (string?)item.Attribute(attribute)).OfType<string>() ?? []];
    }
}

/// <summary>A step of what C#'s resolver asks the build tool, which a row may answer in place of the double (<see cref="MsbuildDouble.Answer"/>).</summary>
internal enum MsbuildStep
{
    /// <summary>The project's restore.</summary>
    Restore,

    /// <summary>The project's properties.</summary>
    Properties,

    /// <summary>The dependency graph of the project's restore, written by the call that reads its properties: a failure of it answers that call.</summary>
    RestoreGraph,

    /// <summary>A framework's compiler command line.</summary>
    CommandLine,

    /// <summary>A framework's preprocessed project, which lists the item types it declares.</summary>
    Preprocess,

    /// <summary>The build's compiler run for its generators, from the project's folder.</summary>
    Generators,

    /// <summary>The evaluation of the plain project of calls of the machine, from a project's folder of the toolset.</summary>
    Machine,

    /// <summary>The evaluation of the copy of a project's property pass, from the project's folder.</summary>
    PropertyPass,

    /// <summary>A framework's evaluation of where its build writes, which the resolver asks beside the listing of its item types.</summary>
    Written,
}

/// <summary>
/// A C# project file, as a row writes one: an SDK project with nullable on, and implicit usings unless its build writes no
/// sources of its own (<see cref="BuildWrites"/>), of the frameworks, project
/// references, packages, assemblies by their paths, sources beyond its folder's, files its analyzers read, files its build
/// embeds or compiles from protocol buffers and kinds of output it is given. The build tool's double reads it as the build tool does (<see cref="MsbuildDouble"/>), and the real
/// build tool reads the same text.
/// </summary>
internal sealed record MsbuildProject
{
    /// <summary>The frameworks it builds for; more than one is said as <c>TargetFrameworks</c>.</summary>
    public IReadOnlyList<string> Frameworks { get; init; } = ["net10.0"];

    /// <summary>Each project it references, by its path from the project's folder.</summary>
    public IReadOnlyList<string> References { get; init; } = [];

    /// <summary>Each project whose output it runs as an analyzer - a source generator of the repository's - by its path from the project's folder.</summary>
    public IReadOnlyList<string> Generators { get; init; } = [];

    /// <summary>Each package it references.</summary>
    public IReadOnlyList<string> Packages { get; init; } = [];

    /// <summary>Each assembly it references by its path (a <c>Reference</c> item's <c>HintPath</c>), from the project's folder or whole.</summary>
    public IReadOnlyList<string> Assemblies { get; init; } = [];

    /// <summary>Each source it compiles beyond its folder's, by its path from the project's folder.</summary>
    public IReadOnlyList<string> Included { get; init; } = [];

    /// <summary>Each source of its folder it does not compile, by its path from the project's folder.</summary>
    public IReadOnlyList<string> Removed { get; init; } = [];

    /// <summary>Each file its analyzers and generators are given to read (an <c>AdditionalFiles</c> item), by its path from the project's folder.</summary>
    public IReadOnlyList<string> Additional { get; init; } = [];

    /// <summary>Each file its build carries along (a <c>Content</c> item), by its path from the project's folder: a Razor file of another folder among them, which its build compiles.</summary>
    public IReadOnlyList<string> Content { get; init; } = [];

    /// <summary>Each file its build embeds beyond its folder's <c>.resx</c> files (an <c>EmbeddedResource</c> item), by its path from the project's folder or whole.</summary>
    public IReadOnlyList<string> Embedded { get; init; } = [];

    /// <summary>Each protocol buffers file a step of its build compiles to sources (a <c>Protobuf</c> item), by its path from the project's folder or whole.</summary>
    public IReadOnlyList<string> Protos { get; init; } = [];

    /// <summary>Each file it imports (an <c>Import</c>), by its path from the project's folder.</summary>
    public IReadOnlyList<string> Imports { get; init; } = [];

    /// <summary>Whether its build writes the sources an SDK project's build writes: its global usings, its framework's attribute, its assembly's information.</summary>
    public bool BuildWrites { get; init; } = true;

    /// <summary>Whether it builds a program, not a library.</summary>
    public bool Exe { get; init; }

    /// <summary>Whether its SDK is the one whose builds compile Razor files.</summary>
    public bool Razor { get; init; }

    /// <summary>The C# it is compiled in, as its <c>LangVersion</c> names it - <c>preview</c> among them; its framework's default where null.</summary>
    public string? LangVersion { get; init; }

    /// <summary>Its artifacts' folder, from the project's folder, where its build writes under one; null where it writes beside it.</summary>
    public string? Artifacts { get; init; }

    /// <summary>The folder its builds write their assembly to (<c>OutDir</c>), from the project's folder, where it names one; null where its build chooses.</summary>
    public string? OutDir { get; init; }

    /// <summary>The documentation file its builds write (<c>DocumentationFile</c>), from the project's folder, where it names one; null where it names none.</summary>
    public string? DocumentationFile { get; init; }

    /// <summary>The global properties each of its project references keeps off the project it names (its <c>GlobalPropertiesToRemove</c> metadata), as written; null where they keep none.</summary>
    public string? ReferencesRemove { get; init; }

    /// <summary>The project file's text.</summary>
    public string Text
    {
        get
        {
            var properties = new StringBuilder();
            properties.Append(Frameworks.Count == 1 ? $"    <TargetFramework>{Frameworks[0]}</TargetFramework>\n" : $"    <TargetFrameworks>{string.Join(';', Frameworks)}</TargetFrameworks>\n");
            properties.Append(Exe ? "    <OutputType>Exe</OutputType>\n" : string.Empty);
            properties.Append("    <Nullable>enable</Nullable>\n");
            properties.Append(LangVersion is { } language ? $"    <LangVersion>{language}</LangVersion>\n" : string.Empty);
            properties.Append(BuildWrites ? "    <ImplicitUsings>enable</ImplicitUsings>\n" : "    <ImplicitUsings>disable</ImplicitUsings>\n    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>\n    <GenerateTargetFrameworkAttribute>false</GenerateTargetFrameworkAttribute>\n");
            properties.Append(Artifacts is { } artifacts ? $"    <UseArtifactsOutput>true</UseArtifactsOutput>\n    <ArtifactsPath>$(MSBuildProjectDirectory)/{artifacts}</ArtifactsPath>\n" : string.Empty);
            properties.Append(OutDir is { } outDir ? $"    <OutDir>$(MSBuildProjectDirectory)/{outDir}/</OutDir>\n" : string.Empty);
            properties.Append(DocumentationFile is { } documentation ? $"    <DocumentationFile>{documentation}</DocumentationFile>\n" : string.Empty);
            var removes = ReferencesRemove is { } removed ? $" GlobalPropertiesToRemove=\"{removed}\"" : string.Empty;
            var items = References.Select(reference => $"    <ProjectReference Include=\"{reference}\"{removes} />\n")
                .Concat(Generators.Select(generator => $"    <ProjectReference Include=\"{generator}\" OutputItemType=\"Analyzer\" ReferenceOutputAssembly=\"false\"{removes} />\n"))
                .Concat(Packages.Select(package => $"    <PackageReference Include=\"{package}\" Version=\"1.0.0\" />\n"))
                .Concat(Assemblies.Select(assembly => $"    <Reference Include=\"{Path.GetFileNameWithoutExtension(assembly)}\">\n      <HintPath>{assembly}</HintPath>\n    </Reference>\n"))
                .Concat(Included.Select(source => $"    <Compile Include=\"{source}\" />\n"))
                .Concat(Removed.Select(source => $"    <Compile Remove=\"{source}\" />\n"))
                .Concat(Additional.Select(file => $"    <AdditionalFiles Include=\"{file}\" />\n"))
                .Concat(Content.Select(file => $"    <Content Include=\"{file}\" />\n"))
                .Concat(Embedded.Select(file => $"    <EmbeddedResource Include=\"{file}\" />\n"))
                .Concat(Protos.Select(file => $"    <Protobuf Include=\"{file}\" />\n"));
            var group = string.Concat(items);

            return $"<Project Sdk=\"Microsoft.NET.Sdk{(Razor ? ".Razor" : string.Empty)}\">\n  <PropertyGroup>\n{properties}  </PropertyGroup>\n{(group.Length > 0 ? $"  <ItemGroup>\n{group}  </ItemGroup>\n" : string.Empty)}{string.Concat(Imports.Select(import => $"  <Import Project=\"{import}\" />\n"))}</Project>\n";
        }
    }

    /// <summary>Writes the project file at <paramref name="path"/>.</summary>
    public string WriteTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Text);
        return path;
    }
}
