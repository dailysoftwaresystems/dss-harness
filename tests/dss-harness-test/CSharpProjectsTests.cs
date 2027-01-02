using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

/// <summary>
/// What a C# project is compiled from is asked of its build tool, never made again by hand: its compiler command line for each
/// target framework, the sources its generators write from the build's own compiler in a child, and the compilation of each,
/// a project it references compiled first and referenced as a compilation.
/// </summary>
public sealed class CSharpProjectsTests
{
    private static readonly IFileSystem Files = new PhysicalFileSystem(FilePermissionsFactory.Create());

    /// <summary>
    /// A folder of the graph's for the design-time builds of the project at <paramref name="project"/>, as the resolver gives
    /// one (<see cref="CSharpProjects.AskAsync"/>): beside the project's folder, outside it.
    /// </summary>
    internal static ToolFolder Intermediate(string project) => new(Files, Path.GetDirectoryName(Path.GetDirectoryName(project))!, Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(project))!, ".graph", Path.GetFileNameWithoutExtension(project)));

    /// <summary>The folder a run of a build's generators writes, beside <paramref name="place"/>, which what it wrote is kept in.</summary>
    internal static ToolFolder Running(string place) => new(Files, Directory.CreateDirectory(Path.GetDirectoryName(place)!).FullName, place + "-running");

    /// <summary>
    /// A project's properties are read first, then each target framework's compiler command line by a design-time build that
    /// runs no compiler - from the project's folder, with every secret-shaped name of the tool's environment taken away - its
    /// sources as its items name them, each reference to another project's output marked by that project, the paths of
    /// the assembly and the reference assembly it writes, which another project's build is given, what it copies to its
    /// output folder of each project it references, the item types its preprocessed project lists for each framework (its
    /// own and the SDK's, by one call of each framework before its design-time build), every item of them asked by a
    /// response file, each file an item names outside its folder - the project it references, one embedded and a protocol
    /// buffers file - by its full path with the file declaring its item, a resource of its folder never, and each folder it
    /// writes to, its output and intermediate folders' and its restore's, once each. Where its build writes is asked of its
    /// evaluation beside the listing; its design-time build writes its intermediate files below the folder it is given, one
    /// of each framework's, which it keeps off the project it references - whose reference assembly is named where its own
    /// build writes it - and the sources it writes are read from there.
    /// </summary>
    [Fact]
    public async Task AProjectsCompilerCommandLine_IsAskedOfItsBuildTool_ForEachTargetFramework_WithoutASecretOfTheTool()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var lib = new MsbuildProject { Frameworks = ["net8.0", "net10.0"] }.WriteTo(temp.Combine("Lib", "Lib.csproj"));
        var project = new MsbuildProject { Frameworks = ["net8.0", "net10.0"], References = ["../Lib/Lib.csproj"], Embedded = ["../Shared/logo.txt"], Protos = ["../Protos/shop.proto"] }.WriteTo(temp.Combine("App", "App.csproj"));
        File.WriteAllText(temp.Combine("App", "Program.cs"), "public static class Program { }\n");
        File.WriteAllText(temp.Combine("App", "Strings.resx"), "<root />\n");
        Directory.CreateDirectory(temp.Combine("App", "obj"));
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{}");

        var read = await new CSharpProjects(runner, Files, TestHost.System, ["PATH", "ONE_API_KEY", "Deploy_Token"]).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(read.Why);
        Assert.Equal(runner.Compiler, read.Compiler);
        Assert.Equal(temp.Combine("App", "obj", "project.assets.json"), read.Assets);
        Assert.Equal(["net8.0", "net10.0"], read.Builds.Select(build => build.TargetFramework));
        Assert.All(read.Builds, build =>
        {
            Assert.Contains("/nullable:enable", build.Arguments);
            Assert.Equal(
                ["Program.cs", .. MsbuildDouble.Written(project, build.TargetFramework, runner.IntermediateOf(project, build.TargetFramework))],
                build.Arguments.Where(argument => !CSharpTrees.IsOption(argument)));
            Assert.Equal(
                [.. MsbuildDouble.Framework.Select(path => new CSharpReference(path, null) { Supplied = true }), new CSharpReference(temp.Combine("Lib", "obj", "Debug", build.TargetFramework, "ref", "Lib.dll"), lib)],
                build.References);
            Assert.Equal([temp.Combine("App", "bin", "Debug", build.TargetFramework, "App.dll"), temp.Combine("App", "obj", "Debug", build.TargetFramework, "ref", "App.dll")], build.Outputs);
            Assert.Equal([new CSharpCopy(temp.Combine("App", "bin", "Debug", build.TargetFramework, "Lib.dll"), temp.Combine("Lib", "bin", "Debug", build.TargetFramework, "Lib.dll"))], build.Copies);
            Assert.Equal(["CscCommandLineArgs", "EmbeddedResource", "ProjectReference", "Protobuf"], build.ItemTypes!.Types);
            Assert.Equal(3, build.ItemTypes.Imports.Count);
            Assert.Equal(project, build.ItemTypes.Imports[0]);
            Assert.Equal(runner.RoslynTargetsPath, build.ItemTypes.Toolset);
            Assert.Equal(runner.DotnetRoot, build.ItemTypes.DotnetRoot);
            Assert.Equal(
                [new CSharpItemFile(temp.Combine("Lib", "Lib.csproj"), project), new CSharpItemFile(temp.Combine("Protos", "shop.proto"), project), new CSharpItemFile(temp.Combine("Shared", "logo.txt"), project)],
                build.ItemFiles);
            Assert.Equal(
                [temp.Combine("App", "bin", "Debug", build.TargetFramework), temp.Combine("App", "bin"), temp.Combine("App", "obj"), temp.Combine("App", "obj", "Debug", build.TargetFramework)],
                build.OutputFolders);
        });
        string[] Written(string framework) =>
            ["msbuild", project, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", "-getProperty:TargetPath", "-getProperty:TargetRefPath", "-getProperty:OutDir", "-getProperty:UseCommonOutputDirectory", "-getProperty:BaseOutputPath", "-getProperty:BaseIntermediateOutputPath", "-getProperty:IntermediateOutputPath", "-getProperty:MSBuildProjectExtensionsPath", "-getProperty:DocumentationFile", $"-Property:TargetFramework={framework}", "-Property:DesignTimeBuild=true", "-Property:SkipCompilerExecution=true", "-Property:ProvideCommandLineArgs=true", "-Property:BuildProjectReferences=false"];
        string[] Compile(string framework, int at) =>
            ["msbuild", project, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", "-t:Compile", $"-Property:TargetFramework={framework}", "-Property:DesignTimeBuild=true", "-Property:SkipCompilerExecution=true", "-Property:ProvideCommandLineArgs=true", "-Property:BuildProjectReferences=false", $"-Property:IntermediateOutputPath={MSBuildArguments.Switched(Path.Combine(Intermediate(project).Path, at.ToString(CultureInfo.InvariantCulture)) + Path.DirectorySeparatorChar)}", $"-Property:OutDir={MSBuildArguments.Switched(Path.Combine(Intermediate(project).Path, at.ToString(CultureInfo.InvariantCulture), "bin") + Path.DirectorySeparatorChar)}", "-Property:_GlobalPropertiesToRemoveFromProjectReferences=%3BIntermediateOutputPath%3BOutDir%3BDocumentationFile", "-getItem:CscCommandLineArgs", "-getItem:ReferencePathWithRefAssemblies", "-getItem:ReferenceCopyLocalPaths", "@"];
        string[][] asked =
            [
                ["msbuild", project, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", "-getProperty:Language", "-getProperty:TargetFramework", "-getProperty:TargetFrameworks", "-getProperty:ProjectAssetsFile", "-getProperty:MSBuildProjectExtensionsPath", "-getProperty:MSBuildToolsPath", "-getProperty:MSBuildExtensionsPath", "-getProperty:MSBuildSDKsPath", "-getProperty:DOTNET_HOST_PATH", "-getProperty:MSBuildLoadMicrosoftTargetsReadOnly", "-getProperty:MSBUILDFAILONDRIVEENUMERATINGWILDCARD", "-getProperty:NetCoreRoot", "-getProperty:RoslynTargetsPath"],
                ["msbuild", project, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", "-pp:", "-Property:TargetFramework=net8.0", "-Property:DesignTimeBuild=true", "-Property:SkipCompilerExecution=true", "-Property:ProvideCommandLineArgs=true", "-Property:BuildProjectReferences=false"],
                Written("net8.0"),
                Compile("net8.0", 0),
                ["msbuild", project, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse", "-pp:", "-Property:TargetFramework=net10.0", "-Property:DesignTimeBuild=true", "-Property:SkipCompilerExecution=true", "-Property:ProvideCommandLineArgs=true", "-Property:BuildProjectReferences=false"],
                Written("net10.0"),
                Compile("net10.0", 1),
            ];

        // The preprocessed project and the response file are files of the tool's own, each its name made anew.
        Assert.Equal(asked, runner.Started.Select(request => MsbuildDouble.Given(request).Select(argument => argument.StartsWith("-pp:", StringComparison.Ordinal) ? "-pp:" : argument.StartsWith('@') ? "@" : argument).ToArray()));
        Assert.All(runner.Started, request =>
        {
            Assert.Equal(CSharpProjects.Dotnet, request.FileName);
            Assert.Equal(temp.Combine("App"), request.WorkingDirectory);
            Assert.Equal(
                ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false", "DOTNET_CLI_TELEMETRY_OPTOUT=1", "DOTNET_CLI_UI_LANGUAGE=en", "DOTNET_GENERATE_ASPNET_CERTIFICATE=false", "Deploy_Token=", "MSBUILDDISABLENODEREUSE=1", "ONE_API_KEY=", "PreferredUILang=en", "VSLANG=1033"],
                request.Environment.Select(pair => $"{pair.Key}={pair.Value}").Order(StringComparer.Ordinal));
        });
    }

    /// <summary>
    /// The design-time build of each framework makes nothing in the tree: what its targets write through its intermediate
    /// folder - its analyzer configuration, its global usings, its framework's attribute, its assembly's information - is
    /// written below the folder it is given, one of each framework's, and its command line names each there; the output
    /// folder its targets make, and the folder of the documentation file its project names, are given below that folder too,
    /// and its command line names that file there; the project's folder holds what it held and its restore wrote alone. The
    /// project it references is evaluated without those, so its reference names the reference assembly where that project's
    /// own build writes it - one of the outputs of that project's build - and the assembly it copies is that build's own. A
    /// framework the project no longer builds for takes its folder with it.
    /// </summary>
    [Fact]
    public async Task TheDesignTimeBuild_WritesBelowTheFolderItIsGiven_NeverInTheProjectsObj()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var lib = new MsbuildProject { Frameworks = ["net8.0", "net10.0"] }.WriteTo(temp.Combine("Lib", "Lib.csproj"));
        var project = new MsbuildProject { Frameworks = ["net8.0", "net10.0"], References = ["../Lib/Lib.csproj"], DocumentationFile = "doc/App.xml" }.WriteTo(temp.Combine("App", "App.csproj"));
        File.WriteAllText(temp.Combine("App", "Program.cs"), "public static class Program { }\n");

        foreach (var one in new[] { "App", "Lib" })
        {
            Directory.CreateDirectory(temp.Combine(one, "obj"));
            File.WriteAllText(temp.Combine(one, "obj", "project.assets.json"), "{}");
        }

        var projects = new CSharpProjects(runner, Files, TestHost.System, []);
        var read = await projects.AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);
        var libRead = await projects.AskAsync(lib, Intermediate(lib), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(read.Why);
        Assert.Null(libRead.Why);
        Assert.Equal(
            [temp.Combine("App", "App.csproj"), temp.Combine("App", "Program.cs"), temp.Combine("App", "obj"), temp.Combine("App", "obj", "project.assets.json")],
            Directory.EnumerateFileSystemEntries(temp.Combine("App"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
        Assert.Equal(
            [temp.Combine("Lib", "Lib.csproj"), temp.Combine("Lib", "obj"), temp.Combine("Lib", "obj", "project.assets.json")],
            Directory.EnumerateFileSystemEntries(temp.Combine("Lib"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));

        Assert.Equal(["net8.0", "net10.0"], read.Builds.Select(build => build.TargetFramework));
        Assert.All(read.Builds.Index(), one =>
        {
            var folder = Path.Combine(Intermediate(project).Path, one.Index.ToString(CultureInfo.InvariantCulture));
            var written = MsbuildDouble.Written(project, one.Item.TargetFramework, folder);
            var started = Assert.Single(runner.Started, request => request.Arguments.Contains("-t:Compile") && request.Arguments.Contains($"-Property:TargetFramework={one.Item.TargetFramework}") && request.FileName == CSharpProjects.Dotnet && MsbuildDouble.Given(request)[1] == project);

            Assert.Equal(folder + Path.DirectorySeparatorChar, runner.IntermediateOf(project, one.Item.TargetFramework));
            Assert.Contains($"-Property:OutDir={MSBuildArguments.Switched(Path.Combine(folder, "bin") + Path.DirectorySeparatorChar)}", started.Arguments);
            Assert.Contains($"-Property:DocumentationFile={MSBuildArguments.Switched(Path.Combine(folder, "App.xml"))}", started.Arguments);
            Assert.Contains("-Property:_GlobalPropertiesToRemoveFromProjectReferences=%3BIntermediateOutputPath%3BOutDir%3BDocumentationFile", started.Arguments);
            Assert.True(Directory.Exists(Path.Combine(folder, "bin")));
            Assert.Contains($"/doc:{Path.Combine(folder, "App.xml")}", one.Item.Arguments);
            Assert.Equal(3, written.Count);
            Assert.All(written, file => Assert.True(File.Exists(file), file));
            Assert.Equal(["Program.cs", .. written], one.Item.Arguments.Where(argument => !CSharpTrees.IsOption(argument)));
            Assert.Contains($"/analyzerconfig:{Path.Combine(folder, "App.GeneratedMSBuildEditorConfig.editorconfig")}", one.Item.Arguments);
            Assert.True(File.Exists(Path.Combine(folder, "App.GeneratedMSBuildEditorConfig.editorconfig")));

            var reference = Assert.Single(one.Item.References, reference => reference.Project is not null);
            Assert.Equal(temp.Combine("Lib", "obj", "Debug", one.Item.TargetFramework, "ref", "Lib.dll"), reference.Path);
            Assert.Contains(reference.Path, Assert.Single(libRead.Builds, build => build.TargetFramework == one.Item.TargetFramework).Outputs);
            Assert.Equal([new CSharpCopy(temp.Combine("App", "bin", "Debug", one.Item.TargetFramework, "Lib.dll"), temp.Combine("Lib", "bin", "Debug", one.Item.TargetFramework, "Lib.dll"))], one.Item.Copies);
        });

        new MsbuildProject { Frameworks = ["net8.0"], References = ["../Lib/Lib.csproj"] }.WriteTo(project);
        var fewer = await projects.AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["net8.0"], fewer.Builds.Select(build => build.TargetFramework));
        Assert.Equal([Path.Combine(Intermediate(project).Path, "0")], Directory.EnumerateDirectories(Intermediate(project).Path));
    }

    /// <summary>
    /// A global property the build tool's response files set - an output folder - is the user's build's own, as a target of
    /// a project's is: the design-time build is given no value of the graph's for it and keeps it off no project it
    /// references, so it makes that folder where it names, as its build does, and the assembly it copies of a project it
    /// references and the analyzer a project of the tree builds for it are named where those projects' own builds write
    /// them. The places the response files do not set are the graph's still, kept off those projects after what the
    /// response files keep off them.
    /// </summary>
    [Fact]
    public async Task AGlobalPropertyTheResponseFilesSet_IsTheUsersBuilds_PassedOnToWhatItReferences_NeverTheGraphsInItsPlace()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        File.WriteAllText(temp.Combine("Directory.Build.rsp"), "-p:OutDir=out/ -p:_GlobalPropertiesToRemoveFromProjectReferences=Platform\n");
        var lib = new MsbuildProject().WriteTo(temp.Combine("Lib", "Lib.csproj"));
        var generator = new MsbuildProject().WriteTo(temp.Combine("Gen", "Gen.csproj"));
        var project = new MsbuildProject { References = ["../Lib/Lib.csproj"], Generators = ["../Gen/Gen.csproj"] }.WriteTo(temp.Combine("App", "App.csproj"));
        File.WriteAllText(temp.Combine("App", "Program.cs"), "public static class Program { }\n");

        foreach (var one in new[] { "App", "Lib", "Gen" })
        {
            Directory.CreateDirectory(temp.Combine(one, "obj"));
            File.WriteAllText(temp.Combine(one, "obj", "project.assets.json"), "{}");
        }

        var projects = new CSharpProjects(runner, Files, TestHost.System, []);
        var read = await projects.AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);
        var libRead = await projects.AskAsync(lib, Intermediate(lib), cancellationToken: TestContext.Current.CancellationToken);
        var generatorRead = await projects.AskAsync(generator, Intermediate(generator), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(read.Why);
        Assert.Null(libRead.Why);
        Assert.Null(generatorRead.Why);

        var build = Assert.Single(read.Builds);
        var folder = Path.Combine(Intermediate(project).Path, "0");
        var started = Assert.Single(runner.Started, request => request.Arguments.Contains("-t:Compile") && MsbuildDouble.Given(request)[1] == project);

        Assert.Equal(["-Property:OutDir=out/"], started.Arguments.Where(argument => argument.StartsWith("-Property:OutDir=", StringComparison.Ordinal)));
        Assert.Contains($"-Property:IntermediateOutputPath={MSBuildArguments.Switched(folder + Path.DirectorySeparatorChar)}", started.Arguments);
        Assert.Equal("-Property:_GlobalPropertiesToRemoveFromProjectReferences=Platform%3BIntermediateOutputPath%3BDocumentationFile", started.Arguments.Last(argument => argument.StartsWith("-Property:_GlobalPropertiesToRemoveFromProjectReferences=", StringComparison.Ordinal)));
        Assert.True(Directory.Exists(temp.Combine("App", "out")));
        Assert.False(Directory.Exists(Path.Combine(folder, "bin")));
        Assert.Contains($"/analyzer:{temp.Combine("Gen", "out", "Gen.dll")}", build.Arguments);
        Assert.Contains(temp.Combine("Gen", "out", "Gen.dll"), Assert.Single(generatorRead.Builds).Outputs);
        Assert.Equal([new CSharpCopy(temp.Combine("App", "out", "Lib.dll"), temp.Combine("Lib", "out", "Lib.dll"))], build.Copies);
        Assert.Contains(temp.Combine("Lib", "out", "Lib.dll"), Assert.Single(libRead.Builds).Outputs);

        var reference = Assert.Single(build.References, reference => reference.Project is not null);
        Assert.Equal(temp.Combine("Lib", "obj", "Debug", "net10.0", "ref", "Lib.dll"), reference.Path);
        Assert.Contains(reference.Path, Assert.Single(libRead.Builds).Outputs);
    }

    /// <summary>
    /// The places the design-time build keeps off the projects it references are kept off each, whatever the item that
    /// references it keeps off it of its own (its <c>GlobalPropertiesToRemove</c>), which MSBuild joins the list straight
    /// after: so the list starts with a <c>;</c>, and the reference assembly of a project referenced by such an item, and the
    /// assembly copied of it, are named where that project's own build writes them.
    /// </summary>
    [Fact]
    public async Task AReferenceThatKeepsAPropertyOfItsOwnOffItsProject_StillHasTheGraphsPlacesKeptOffIt()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var lib = new MsbuildProject().WriteTo(temp.Combine("Lib", "Lib.csproj"));
        var project = new MsbuildProject { References = ["../Lib/Lib.csproj"], ReferencesRemove = "RuntimeIdentifier" }.WriteTo(temp.Combine("App", "App.csproj"));
        File.WriteAllText(temp.Combine("App", "Program.cs"), "public static class Program { }\n");

        foreach (var one in new[] { "App", "Lib" })
        {
            Directory.CreateDirectory(temp.Combine(one, "obj"));
            File.WriteAllText(temp.Combine(one, "obj", "project.assets.json"), "{}");
        }

        var projects = new CSharpProjects(runner, Files, TestHost.System, []);
        var read = await projects.AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);
        var libRead = await projects.AskAsync(lib, Intermediate(lib), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(read.Why);
        Assert.Null(libRead.Why);

        var build = Assert.Single(read.Builds);
        var reference = Assert.Single(build.References, reference => reference.Project is not null);

        Assert.Equal(temp.Combine("Lib", "obj", "Debug", "net10.0", "ref", "Lib.dll"), reference.Path);
        Assert.Contains(reference.Path, Assert.Single(libRead.Builds).Outputs);
        Assert.Equal([new CSharpCopy(temp.Combine("App", "bin", "Debug", "net10.0", "Lib.dll"), temp.Combine("Lib", "bin", "Debug", "net10.0", "Lib.dll"))], build.Copies);
    }

    /// <summary>
    /// A listing kept from before where its build writes was asked with it - a record of an earlier release - is listed again,
    /// where its build writes asked with it, never read of the design-time build's answer: its outputs are its build's own;
    /// so is one kept from before one of the properties of where it writes was asked - each held after, empty where the
    /// build gives none; one kept with each is not.
    /// </summary>
    [Fact]
    public async Task AListingKeptWithoutWhereItsBuildWrites_IsListedAgain_AndOneKeptWithItIsNot()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject().WriteTo(temp.Combine("App", "App.csproj"));
        Directory.CreateDirectory(temp.Combine("App", "obj"));
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{}");
        var projects = new CSharpProjects(runner, Files, TestHost.System, []);
        var listed = Assert.Single((await projects.AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken)).Builds).ItemTypes!;
        string[] outputs = [temp.Combine("App", "bin", "Debug", "net10.0", "App.dll"), temp.Combine("App", "obj", "Debug", "net10.0", "ref", "App.dll")];
        runner.Started.Clear();

        var older = Assert.Single((await projects.AskAsync(project, Intermediate(project), kept: (_, _) => listed with { Written = null }, cancellationToken: TestContext.Current.CancellationToken)).Builds);

        Assert.Equal(outputs, older.Outputs);
        Assert.NotNull(older.ItemTypes!.Written);
        Assert.Single(runner.Started, request => MsbuildDouble.Given(request)[6].StartsWith("-pp:", StringComparison.Ordinal));
        Assert.Single(runner.Started, request => MsbuildDouble.Given(request)[6] == "-getProperty:TargetPath");

        runner.Started.Clear();
        var lacking = Assert.Single((await projects.AskAsync(project, Intermediate(project), kept: (_, _) => listed with { Written = listed.Written!.Where(pair => pair.Key != "DocumentationFile").ToDictionary(StringComparer.Ordinal) }, cancellationToken: TestContext.Current.CancellationToken)).Builds);

        Assert.Equal(outputs, lacking.Outputs);
        Assert.Equal(CSharpProjects.WrittenProperties.Order(StringComparer.Ordinal), lacking.ItemTypes!.Written!.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(string.Empty, lacking.ItemTypes.Written["DocumentationFile"]);
        Assert.Single(runner.Started, request => MsbuildDouble.Given(request)[6].StartsWith("-pp:", StringComparison.Ordinal));
        Assert.Single(runner.Started, request => MsbuildDouble.Given(request)[6] == "-getProperty:TargetPath");

        runner.Started.Clear();
        var kept = Assert.Single((await projects.AskAsync(project, Intermediate(project), kept: (_, _) => listed, cancellationToken: TestContext.Current.CancellationToken)).Builds);

        Assert.Equal(outputs, kept.Outputs);
        Assert.DoesNotContain(runner.Started, request => MsbuildDouble.Given(request)[6].StartsWith("-pp:", StringComparison.Ordinal) || MsbuildDouble.Given(request)[6] == "-getProperty:TargetPath");
    }

    /// <summary>
    /// A project whose restore has not run is said so, with the build tool's own error, and one the build tool cannot say a
    /// command line of, with what it said: asking a project never restores it - the resolver's preparation restores before it
    /// asks - nor makes a command line of its own.
    /// </summary>
    [Fact]
    public async Task AProjectNotRestored_IsSaidSo_WithTheBuildToolsOwnWords()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject().WriteTo(temp.Combine("App", "App.csproj"));
        var assets = temp.Combine("App", "obj", "project.assets.json");
        const string Failed = "App.csproj : error MSB4057: The target \"Compile\" does not exist.";

        var unrestored = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal($"{CSharpProjects.NotRestored}: {runner.Unrestored(project)}", unrestored.Why);
        Assert.Empty(unrestored.Builds);

        Directory.CreateDirectory(Path.GetDirectoryName(assets)!);
        File.WriteAllText(assets, "{}");
        runner.Fail(project, MsbuildStep.CommandLine, Failed);
        var failed = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal($"the build tool gives no compiler command line of it for net10.0: {Failed}", failed.Why);

        runner.Answer(project, MsbuildStep.Properties, new ProcessResult(0, """{"Properties":{"Language":"VB","TargetFramework":"net10.0"}}""", string.Empty, TimeSpan.Zero, TimedOut: false));
        var other = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("its build says its language is 'VB', not C#", other.Why);
    }

    /// <summary>
    /// A framework of a project the build tool gives no command line of while it gives another's is said with the build tool's
    /// own words, holding nothing, and the others are read as their builds give them; a project it gives a command line of no
    /// framework of is said not read, with what it said of each.
    /// </summary>
    [Fact]
    public async Task AFrameworkTheBuildToolGivesNoCommandLineOf_IsSaidWithWhy_AndTheOthersAreRead()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject { Frameworks = ["net8.0", "net10.0"] }.WriteTo(temp.Combine("App", "App.csproj"));
        var assets = temp.Combine("App", "obj", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(assets)!);
        File.WriteAllText(assets, "{}");
        const string Failed = "App.csproj : error MSB4057: The target \"Compile\" does not exist.";
        runner.Fail(project, "net8.0", Failed);

        var read = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(read.Why);
        Assert.Equal(["net8.0", "net10.0"], read.Builds.Select(build => build.TargetFramework));
        Assert.Equal($"the build tool gives no compiler command line of it: {Failed}", read.Builds[0].Why);
        Assert.Empty(read.Builds[0].Arguments);
        Assert.Empty(read.Builds[0].Outputs);
        Assert.Null(read.Builds[1].Why);
        Assert.NotEmpty(read.Builds[1].Arguments);
        Assert.NotEmpty(read.Builds[1].Outputs);

        runner.Fail(project, "net10.0", Failed);
        var none = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal($"the build tool gives no compiler command line of it for net8.0: {Failed.TrimEnd('.')}; the build tool gives no compiler command line of it for net10.0: {Failed}", none.Why);
        Assert.Empty(none.Builds);
    }

    /// <summary>
    /// A project the build tool gives no preprocessed project of lists no item types: each framework is said not read with the
    /// build tool's own words, and its design-time build is never asked a table of item types in their place.
    /// </summary>
    [Fact]
    public async Task AProjectTheBuildToolListsNoItemTypesOf_IsSaidNotReadWithWhy_NeverAskedATableInTheirPlace()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject { Frameworks = ["net8.0", "net10.0"] }.WriteTo(temp.Combine("App", "App.csproj"));
        var assets = temp.Combine("App", "obj", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(assets)!);
        File.WriteAllText(assets, "{}");
        const string Failed = "App.csproj : error MSB4025: The project file could not be loaded.";
        runner.Fail(project, MsbuildStep.Preprocess, Failed);

        var read = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal($"the build tool lists no item types of its project for net8.0: {Failed.TrimEnd('.')}; the build tool lists no item types of its project for net10.0: {Failed}", read.Why);
        Assert.Empty(read.Builds);
        Assert.DoesNotContain(runner.Started, request => request.Arguments.Contains("-t:Compile"));
    }

    /// <summary>
    /// An item type a task's <c>Output</c> names through a value of its build's is asked by each name the design-time build's
    /// own answer makes of it - a property's value, asked beside the items, and each value an item of the type it names holds
    /// of that metadata, an item holding none making none - asked once more where none asked it, and kept among the types, so
    /// an ask from what is kept makes one call; and one its answer makes no name of - a property function, an item's metadata
    /// of no type, a value that is no item type's name - is said untold, with why.
    /// </summary>
    [Fact]
    public async Task AnItemTypeAnOutputNamesThroughAValue_IsAskedByTheNamesTheBuildsAnswerMakes_AndOneItMakesNoneOfIsUntold()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject { Imports = ["../Build/Ship.targets"] }.WriteTo(temp.Combine("App", "App.csproj"));
        var targets = temp.Combine("Build", "Ship.targets");
        Directory.CreateDirectory(Path.GetDirectoryName(targets)!);
        File.WriteAllText(targets, """
            <Project>
              <PropertyGroup>
                <ShippedKind>Shipped</ShippedKind>
                <SpacedKind>Two Words</SpacedKind>
              </PropertyGroup>
              <ItemGroup>
                <Shipping Include="../Data/tables.json" Kind="Table" />
                <Shipping Include="../Data/plain.json" />
              </ItemGroup>
              <Target Name="Ship">
                <CreateItem Include="../Data/shipped.json">
                  <Output TaskParameter="Include" ItemName="$(ShippedKind)" />
                </CreateItem>
                <CreateItem Include="../Data/rows.json">
                  <Output TaskParameter="Include" ItemName="%(Shipping.Kind)" />
                </CreateItem>
                <CreateItem Include="../Data/made.json">
                  <Output TaskParameter="Include" ItemName="$([System.String]::Copy('Made'))" />
                </CreateItem>
                <CreateItem Include="../Data/batched.json">
                  <Output TaskParameter="Include" ItemName="%(Kind)" />
                </CreateItem>
                <CreateItem Include="../Data/spaced.json">
                  <Output TaskParameter="Include" ItemName="$(SpacedKind)" />
                </CreateItem>
              </Target>
            </Project>

            """);
        Directory.CreateDirectory(temp.Combine("App", "obj"));
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{}");
        string[] untold =
            [
                "'$([System.String]::Copy('Made'))': it calls a property function, whose value the build tool's answer does not give",
                "'%(Kind)': it names the metadata 'Kind' of no item type, which the items its task batches give",
                "'$(SpacedKind)': its build makes 'Two Words' of it, which names no item type",
            ];
        CSharpItemFile[] files = [new(temp.Combine("Data", "plain.json"), targets), new(temp.Combine("Data", "rows.json"), targets), new(temp.Combine("Data", "shipped.json"), targets), new(temp.Combine("Data", "tables.json"), targets)];

        var read = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(read.Why);
        var build = Assert.Single(read.Builds);
        Assert.Equal(["$(ShippedKind)", "%(Shipping.Kind)", "$([System.String]::Copy('Made'))", "%(Kind)", "$(SpacedKind)"], build.ItemTypes!.Computed);
        Assert.Equal(["CscCommandLineArgs", "EmbeddedResource", "Shipped", "Shipping", "Table"], build.ItemTypes.Types);
        Assert.Equal(untold, build.Untold);
        Assert.Equal(files, build.ItemFiles);
        Assert.Equal(2, runner.Started.Count(request => request.Arguments.Contains("-t:Compile")));

        var again = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), kept: (_, _) => build.ItemTypes, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(3, runner.Started.Count(request => request.Arguments.Contains("-t:Compile")));
        Assert.Equal(untold, again.Builds[0].Untold);
        Assert.Equal(files, again.Builds[0].ItemFiles);
    }

    /// <summary>
    /// An item type whose items' metadata an <c>Output</c> makes a name of is asked from the first call, though its build makes
    /// its items only through a value of its own, so its preprocessed project lists no element of it: the name its items make
    /// is told by the one call more its told name costs, never left untold for want of another.
    /// </summary>
    [Fact]
    public async Task AnItemTypeWhoseMetadataNamesAnother_IsAskedFromTheFirstCall_SoWhatItsItemsNameIsToldByOneCallMore()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject { Imports = ["../Build/Ship.targets"] }.WriteTo(temp.Combine("App", "App.csproj"));
        var targets = temp.Combine("Build", "Ship.targets");
        Directory.CreateDirectory(Path.GetDirectoryName(targets)!);
        File.WriteAllText(targets, """
            <Project>
              <PropertyGroup>
                <ShippedKind>Shipped</ShippedKind>
              </PropertyGroup>
              <Target Name="Ship">
                <CreateItem Include="../Data/shipped.json" AdditionalMetadata="Kind=Table">
                  <Output TaskParameter="Include" ItemName="$(ShippedKind)" />
                </CreateItem>
                <CreateItem Include="../Data/rows.json">
                  <Output TaskParameter="Include" ItemName="%(Shipped.Kind)" />
                </CreateItem>
              </Target>
            </Project>

            """);
        Directory.CreateDirectory(temp.Combine("App", "obj"));
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{}");

        var read = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        var build = Assert.Single(read.Builds);
        Assert.Equal(["CscCommandLineArgs", "EmbeddedResource", "Shipped", "Table"], build.ItemTypes!.Types);
        Assert.Empty(build.Untold);
        Assert.Equal([new CSharpItemFile(temp.Combine("Data", "rows.json"), targets), new CSharpItemFile(temp.Combine("Data", "shipped.json"), targets)], build.ItemFiles);
        Assert.Equal(2, runner.Started.Count(request => request.Arguments.Contains("-t:Compile")));
    }

    /// <summary>
    /// A name a task's output makes through a <c>$(</c> reads that <c>$(</c> whole as MSBuild's expander reads it
    /// (<see cref="CSharpFunctions.PropertyRead"/>): blanks around a name make no property at all - blank, never a property
    /// function - each to where the expander closes it, a parenthesis in its marks text; and the registry is said as itself.
    /// </summary>
    [Fact]
    public void ANameAnOutputMakes_ReadsEachPropertyWholeAsTheExpanderDoes()
    {
        var document = JsonDepth.ParseDocument("{\"Properties\":{\"P\":\"V\"},\"Items\":{}}");
        string[] names = ["Kind$( P )x", "$( ')' )y", @"$(Registry:HKEY_CURRENT_USER\A@V)"];

        var (named, untold) = CSharpItemNames.Told(names, document.RootElement.GetProperty("Properties"), document.RootElement.GetProperty("Items"));

        Assert.Equal(["Kindx", "y"], named);
        Assert.Equal([@"'$(Registry:HKEY_CURRENT_USER\A@V)': it reads the registry, whose value the build tool's answer does not give"], untold);
        Assert.Empty(CSharpItemNames.Properties(names));
    }

    /// <summary>
    /// What the names an <c>Output</c> makes through values of its build's are told of - the properties and the items the
    /// build's answer gives - is told in work linear in them: a step for each, and one for each part of a name for each item
    /// of a type it reads the metadata of.
    /// </summary>
    [Fact]
    public void WhatNamesMadeThroughValuesAreToldOf_IsToldInWorkLinearInTheValuesAndTheItems()
    {
        IReadOnlyList<string>? named = null;

        LinearWork.Holds(
            size =>
            {
                var properties = string.Join(',', Enumerable.Range(0, size).Select(at => $"\"P{at}\":\"V{at}\""));
                var shipping = string.Join(',', Enumerable.Range(0, size).Select(at => $"{{\"Identity\":\"s{at}.json\",\"Kind\":\"T{at}\"}}"));
                var answer = JsonDepth.ParseDocument("{\"Properties\":{" + properties + "},\"Items\":{\"Shipping\":[" + shipping + "]}}").RootElement;
                string[] names = ["%(Shipping.Kind)", .. Enumerable.Range(0, size).Select(at => $"Kind$(P{at})")];
                return () => named = CSharpItemNames.Told(names, answer.GetProperty("Properties"), answer.GetProperty("Items")).Named;
            },
            10,
            "telling what names made through values name");

        Assert.Equal([.. Enumerable.Range(0, 30).Select(at => $"T{at}"), .. Enumerable.Range(0, 30).Select(at => $"KindV{at}")], named);
    }

    /// <summary>
    /// What a project's evaluation looks at on the disk to decide what it imports is read of its preprocessed project and made
    /// paths of what each property it reads held where its property pass looks, as the build tool's evaluation of the copy of
    /// that pass tells it, each once, in order: the folders an <c>Above</c> function
    /// looks in for its name, up to the first holding it; a folder a property's condition asks is there; the names a
    /// property's listing takes; a relative path a property's condition in an import asks, from the import's folder and from
    /// the project's; an import's condition's path; an import of a wildcard that took no file, by its pattern; and the SDK's
    /// import of the project's <c>.user</c> file, which is not there. A file whose text a property reads is keyed as an import
    /// is.
    /// </summary>
    [Fact]
    public async Task WhatAnEvaluationLooksAtToDecideItsImports_IsReadAndMadePathsOfItsAnswersValues_EachOnce()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = temp.Combine("App", "App.csproj");
        Directory.CreateDirectory(temp.Combine("App", "obj"));
        Directory.CreateDirectory(temp.Combine("Shared"));
        File.WriteAllText(project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Outer>$([MSBuild]::GetDirectoryNameOfFileAbove($(MSBuildProjectDirectory), 'Outer.props'))</Outer>
                <Settings Condition="Exists('../Shared')">$([System.IO.File]::ReadAllText('../Shared/settings.txt'))</Settings>
                <Listed>$([System.IO.Directory]::GetFiles('../Shared', '*.json'))</Listed>
              </PropertyGroup>
              <Import Project="$(Outer)/Outer.props" Condition="Exists('$(Outer)/Outer.props')" />
              <Import Project="../Shared/*.targets" Condition="Exists('../Shared/on.txt')" />
            </Project>

            """);
        File.WriteAllText(temp.Combine("Outer.props"), "<Project>\n  <PropertyGroup>\n    <Near Condition=\"Exists('near.txt')\">1</Near>\n  </PropertyGroup>\n</Project>\n");
        File.WriteAllText(temp.Combine("Shared", "settings.txt"), "on\n");
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{}");

        var read = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        var types = Assert.Single(read.Builds).ItemTypes!;
        Assert.Null(types.Unkept);
        Assert.Equal(
            [
                temp.Combine("App", "Outer.props"), temp.Combine("Outer.props"), temp.Combine("Shared"), temp.Combine("Shared", "*.json"), temp.Combine("near.txt"), temp.Combine("App", "near.txt"),
                temp.Combine("Shared", "on.txt"), temp.Combine("Shared", "*.targets"), temp.Combine("App", "App.csproj.user"),
            ],
            types.Probed);
        Assert.Equal([project, temp.Combine("Outer.props"), temp.Combine("Shared", "settings.txt")], types.Imports.Where(file => file.StartsWith(temp.Path, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A path a project's evaluation looks at that is made by a property function, whose value no design-time build's answer
    /// gives, is no path the tool can watch: its listing names none and says why, so it is never kept.
    /// </summary>
    [Fact]
    public async Task APathAnEvaluationLooksAtThroughAPropertyFunction_IsNoneWatched_AndItsListingSaysWhyItIsNeverKept()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = temp.Combine("App", "App.csproj");
        Directory.CreateDirectory(temp.Combine("App", "obj"));
        File.WriteAllText(project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
              </PropertyGroup>
              <Import Project="$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))" Condition="Exists('$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))')" />
            </Project>

            """);
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{}");

        var read = await new CSharpProjects(runner, Files, TestHost.System, []).AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        var types = Assert.Single(read.Builds).ItemTypes!;
        Assert.Equal(new CSharpUnkept(CSharpUnkeptKind.Path, "its evaluation looks at '$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))': it is made by a property function, whose value the build tool's answer does not give"), types.Unkept);
        Assert.Empty(types.Probed);
    }

    /// <summary>
    /// A path a call looks at is read as the build tool reads a call's arguments - between their marks, each entity of the
    /// project's XML the character it stands for - and each <c>%XX</c> written in it as the character it escapes, so the file looked at is the one the
    /// build tool asks of, never the escape as written; a call found by its name as the build tool finds one, blanks before
    /// its parenthesis; and a tag's attribute read as the build tool reads it, each entity the character it stands for. The
    /// calls an import's <c>Project</c> makes are looked at too, of one that resolved - its tag left open - as of one that did
    /// not: a file looked for above one moves what it imports as it moves. A <c>$(</c> is read whole as the expander reads it
    /// (<see cref="CSharpFunctions.PropertyRead"/>): blanks around a name make no property at all, blank.
    /// </summary>
    [Theory]
    [InlineData("<Import Project=\"a.props\" Condition=\"$([System.IO.File]::Exists('a%3Bb.props'))\" />", "a;b.props")]
    [InlineData("<Import Project=\"a.props\" Condition=\"Exists(&quot;c%20d.props&quot;)\" />", "c d.props")]
    [InlineData("<Import Project=\"a.props\" Condition=\"Exists ('e.props')\" />", "e.props")]
    [InlineData("<Import Project=\"a.props\" Condition=\"Exists('f&amp;g.props')\" />", "f&g.props")]
    [InlineData("<Import Project=\"$([MSBuild]::GetDirectoryNameOfFileAbove($(MSBuildThisFileDirectory), 'i.marker'))/x.targets\">", "i.marker")]
    [InlineData("<Import Project=\"$( Relative )j.props\" />", "j.props")]
    public void APathACallLooksAt_IsReadAsTheBuildToolReadsItsArguments_EachEscapeTheCharacterItEscapes(string tag, string looked)
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var probes = new List<CSharpProbe>();

        CSharpProbes.Tag(tag, project, probes);
        var (probed, _, why) = CSharpListingProbes.Expand(probes, new Dictionary<string, string>(), project, Files);

        Assert.Null(why);
        Assert.Contains(temp.Combine("App", looked), probed);
    }

    /// <summary>
    /// Where a condition's <c>Exists</c> ends, and what it names, is read one way - by the one reader of a call's arguments -
    /// by its probes and by the copy of the property pass, as MSBuild's condition scanner reads it: a parenthesis in a quoted
    /// argument is text, so the call closes and the one after it is read too; an item list in one is whole, its own
    /// apostrophes ending none; a quoted argument no apostrophe closes leaves the call never closed for both, a probe of the
    /// whole rest that makes no path and no call the copy finds; each closed is found by both alike, its argument out of its
    /// marks.
    /// </summary>
    [Fact]
    public void WhereAConditionsExistsEnds_IsReadOneWay_ByItsProbesAndByTheCopyOfThePropertyPass()
    {
        var probes = new List<CSharpProbe>();

        CSharpProbes.Calls("Exists('a(b.props') and Exists('c(d.props')", "/repo/App.csproj", probes, condition: true);

        Assert.Equal(["a(b.props", "c(d.props"], probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Null(probe.Broken));
        Assert.Equal(
            [(0, 18, "a(b.props"), (24, 42, "c(d.props")],
            CSharpPropertyPass.Called("Exists('a(b.props') and Exists('c(d.props')"));
        Assert.Equal([(0, 18, "@(A, ')')")], CSharpPropertyPass.Called("Exists('@(A, ')')')"));

        probes.Clear();
        CSharpProbes.Calls("Exists('a(b.props)", "/repo/App.csproj", probes, condition: true);

        Assert.Equal("a call it makes is never closed", Assert.Single(probes).Broken);
        Assert.Empty(CSharpPropertyPass.Called("Exists('a(b.props)"));

        probes.Clear();
        CSharpProbes.Calls("Exists('a.props') and '$(X)' == '' and Exists ( \"c d.props\" )", "/repo/App.csproj", probes, condition: true);

        Assert.Equal(["a.props", "c d.props"], probes.Select(probe => probe.Path));
        Assert.Equal(
            [(0, 16, "a.props"), (39, 60, "c d.props")],
            CSharpPropertyPass.Called("Exists('a.props') and '$(X)' == '' and Exists ( \"c d.props\" )"));
    }

    /// <summary>
    /// The calls a text makes are read as the build tool makes them - each a property function makes by the one reading of
    /// which <c>$(</c> its expander reads as a property and of the static call at its start
    /// (<see cref="MSBuildArguments.Properties"/>, <see cref="CSharpFunctions.PropertyCall"/>), and of a condition each it
    /// makes of its own by the one reader of those (<see cref="CSharpFunctions.OwnCalls(string)"/>) - so text that only names a
    /// function makes no probe: a property's value makes no call a condition makes of its own, a condition's quoted string
    /// none, a quoted argument's text none - no probe never closed, whose listing would never be kept. A probe in another's
    /// argument is one too, in the order written.
    /// </summary>
    [Fact]
    public void TheCallsATextMakes_AreReadAsTheBuildToolMakesThem_TextThatOnlyNamesAFunctionNoProbe()
    {
        var probes = new List<CSharpProbe>();

        CSharpProbes.Calls("Checks Exists( on each item", "/repo/App.csproj", probes, condition: false);
        CSharpProbes.Calls("$([System.String]::Copy('Exists('))", "/repo/App.csproj", probes, condition: false);
        CSharpProbes.Calls("'$(A)' == 'Exists(' and '$([System.String]::Copy(`Exists(`))' != ''", "/repo/App.csproj", probes, condition: true);

        Assert.Empty(probes);

        CSharpProbes.Calls("Exists('a') and $([System.IO.File]::Exists($([MSBuild]::GetDirectoryNameOfFileAbove('b', 'c.props'))))", "/repo/App.csproj", probes, condition: true);
        CSharpProbes.Calls("$([System.IO.File]::Exists('d'))", "/repo/App.csproj", probes, condition: false);

        Assert.Equal(["a", "$([MSBuild]::GetDirectoryNameOfFileAbove('b', 'c.props'))", "c.props", "d"], probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Null(probe.Broken));
    }

    /// <summary>
    /// A probe held in what one before it keeps, holding another in what it keeps itself, is made of a property function's
    /// value as that one is, which asks all it asks: it makes none, and what it keeps is never copied - the probes of calls
    /// nested in each other's paths, or in a name an <c>Above</c> function looks for, are the outermost and the innermost,
    /// made in work linear in the text however deep they nest. Red where each keeps the whole of those nested in it.
    /// </summary>
    [Fact]
    public void TheProbesOfCallsNestedInEachOther_AreTheOutermostAndTheInnermost_MadeInWorkLinearInTheText()
    {
        IReadOnlyList<(string Path, string? Start)> exists = [];
        IReadOnlyList<(string Path, string? Start)> above = [];
        var expected = (Exists: string.Empty, Above: string.Empty);

        LinearWork.Holds(
            size =>
            {
                var path = string.Concat(Enumerable.Repeat("$([System.IO.File]::Exists(", size)) + "'a'" + new string(')', 2 * size);
                var name = string.Concat(Enumerable.Repeat("$([MSBuild]::GetDirectoryNameOfFileAbove('s', ", size)) + "'a'" + new string(')', 2 * size);
                return () =>
                {
                    var made = new List<CSharpProbe>();
                    CSharpProbes.Calls("$([System.IO.File]::Exists(" + path + "))", "/repo/App.csproj", made, condition: false);
                    exists = [.. made.Select(probe => (probe.Path, probe.Start))];
                    made.Clear();
                    CSharpProbes.Calls("$([MSBuild]::GetDirectoryNameOfFileAbove('s', " + name + "))", "/repo/App.csproj", made, condition: false);
                    above = [.. made.Select(probe => (probe.Path, probe.Start))];
                    expected = (path, name);
                };
            },
            10,
            "making the probes of nested calls");

        Assert.Equal([(expected.Exists, (string?)null), ("a", null)], exists);
        Assert.Equal([(expected.Above, (string?)"s"), ("a", "s")], above);
    }

    /// <summary>
    /// A probe held in what a call that makes none keeps - one whose name is the bare word <c>null</c> - is covered by the
    /// probe that holds that call: none of its own where it holds another, its own where it holds none. Red where a call
    /// that makes no probe covers what it holds.
    /// </summary>
    [Fact]
    public void AProbeHeldInACallThatMakesNone_IsCoveredByTheProbeThatHoldsThatCall()
    {
        var probes = new List<CSharpProbe>();
        const string Above = "$([MSBuild]::GetDirectoryNameOfFileAbove($([System.IO.File]::Exists($([System.IO.File]::Exists('a')))), null))";

        CSharpProbes.Calls("$([System.IO.File]::Exists(" + Above + "))", "/repo/App.csproj", probes, condition: false);
        CSharpProbes.Calls(Above, "/repo/App.csproj", probes, condition: false);

        Assert.Equal([Above, "a", "$([System.IO.File]::Exists('a'))", "a"], probes.Select(probe => probe.Path));
    }

    /// <summary>
    /// A read of the registry keeps no default value - its probe asks the registry by its key, its value's name and its
    /// views, never by what that value is made of - so a call written there is held in nothing that read keeps: one that
    /// holds another makes its own probe, and the one it holds its own, beside the registry's. Red where a read of the
    /// registry keeps its default value, covering a probe it never asks.
    /// </summary>
    [Fact]
    public void ACallInARegistryReadsDefaultValue_IsHeldInNothingThatReadKeeps_AndMakesItsOwnProbe()
    {
        var probes = new List<CSharpProbe>();
        const string Held = "$([System.IO.File]::Exists($([System.IO.File]::Exists('a'))))";

        CSharpProbes.Calls("$([MSBuild]::GetRegistryValueFromView('k', 'v', " + Held + ", RegistryView.Default))", "/repo/App.csproj", probes, condition: false);

        Assert.Equal(["RegistryView.Default|k|v", "$([System.IO.File]::Exists('a'))", "a"], probes.Select(probe => probe.Path));
    }

    /// <summary>
    /// Calls nested in each other through a registry read's default value - a place that read keeps not - are held in what
    /// the probe outside that read keeps: each one that holds another makes none and copies nothing, and no read of the
    /// registry copies the default value it passes, so the probes are the outermost, each read of the registry's and the
    /// innermost, made in work linear in the text however deep they nest. Red where a call in a passed place is held in
    /// nothing, or a read of the registry takes its default value, each copying the whole of what it holds.
    /// </summary>
    [Fact]
    public void CallsNestedThroughARegistryReadsDefaultValue_AreHeldInTheProbeOutsideIt_MadeInWorkLinearInTheText()
    {
        IReadOnlyList<string> made = [];
        var expected = (Path: string.Empty, Depth: 0);

        LinearWork.Holds(
            size =>
            {
                var inner = "'a'";

                for (var depth = 0; depth < size; depth++)
                {
                    inner = "$([MSBuild]::GetRegistryValueFromView('k', 'v', $([System.IO.File]::Exists(" + inner + ")), RegistryView.Default))";
                }

                return () =>
                {
                    var probes = new List<CSharpProbe>();
                    CSharpProbes.Calls("$([System.IO.File]::Exists(" + inner + "))", "/repo/App.csproj", probes, condition: false);
                    made = [.. probes.Select(probe => probe.Path)];
                    expected = (inner, size);
                };
            },
            10,
            "making the probes of calls nested through a registry read's default value");

        Assert.Equal([expected.Path, .. Enumerable.Repeat("RegistryView.Default|k|v", expected.Depth), "a"], made);
    }

    /// <summary>
    /// A condition is read as MSBuild's condition scanner cuts it (<see cref="MSBuildArguments.ConditionCut"/>), by every
    /// reader of what it calls, looks at and reads: a quoted string ends at its next apostrophe though a <c>$(</c> in it is
    /// never closed - malformed in that string's text alone - so each part after it is read afresh: its own <c>Exists</c>, a
    /// property function's look at the disk, a registry property, a variable a function gets, a property, each as MSBuild
    /// makes it - by its probes, by the property pass's copy (its <c>Exists</c>, the folder a one-argument
    /// <c>GetPathOfFileAbove</c> is given and each property of the project's place it renames), by the names it reads and
    /// by what a project's conditions, its imports' and its targets' read.
    /// </summary>
    [Fact]
    public void AConditionsQuotedStringThatLeavesAPropertyOpen_HidesNothingAfterIt_FromAnyReaderOfTheCondition()
    {
        const string Own = "'$(Foo' != '' and Exists('b.props')";
        const string Static = "'$(Foo' != '' and $([System.IO.File]::Exists('c.props'))";
        const string Registry = @"'$(Foo' != '' and '$(Registry:HKEY_CURRENT_USER\Software\A@V)' != ''";
        const string Variable = "'$(Foo' != '' and '$([System.Environment]::GetEnvironmentVariable(`X`))' == '$(Bar)'";
        var probes = new List<CSharpProbe>();

        foreach (var condition in new[] { Own, Static, Registry })
        {
            CSharpProbes.Calls(condition, "/repo/App.csproj", probes, condition: true);
        }

        Assert.Equal(["b.props", "c.props", @"|HKEY_CURRENT_USER\Software\A|V"], probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Null(probe.Broken));
        Assert.Equal([(18, 34, "b.props")], CSharpPropertyPass.Called(Own));

        var read = new List<string>();
        var called = new List<string>();

        CSharpFunctions.Read(Variable, read.Add, called.Add, condition: true);

        Assert.Equal(["Foo", "Environment:X", "Bar"], read);
        Assert.Empty(called);
        Assert.Equal(["Foo", "Bar"], CSharpFunctions.Named(Variable, condition: true).Select(name => Variable[name.Start..name.End]));

        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var text = $"<!--\n====\n{project}\n====\n-->\n<Project>\n<PropertyGroup>\n<P Condition=\"'$(Foo' != '' and '$([System.Environment]::GetEnvironmentVariable(`X`))' == ''\">p</P>\n</PropertyGroup>\n<!--<Import Project=\"x.props\" Condition=\"'$(Foo' != '' and '$([System.Environment]::GetEnvironmentVariable(`Z`))' == ''\" />-->\n<Target Name=\"T\" Condition=\"'$(Foo' != '' and '$([System.Environment]::GetEnvironmentVariable(`Y`))' == ''\" />\n</Project>\n";

        Assert.Equal(["Foo", "Environment:X", "Foo", "Environment:Z", "Foo", "Environment:Y"], CSharpProjects.Preprocessed(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))).Reads.Select(made => made.Name));

        var above = $"<!--\n====\n{project}\n====\n-->\n<Project>\n<PropertyGroup>\n<P Condition=\"'$(Foo' != '' and '$([MSBuild]::GetPathOfFileAbove(`a`))' != ''\">p</P>\n</PropertyGroup>\n</Project>\n";
        var (copy, _) = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(above)), project, []);

        Assert.Contains($"<P Condition=\"'$(Foo' != '' and '$([MSBuild]::GetPathOfFileAbove(`a`, {MSBuildArguments.Argued(Path.GetDirectoryName(project)!)}))' != ''\">p</P>", copy, StringComparison.Ordinal);

        var placed = $"<!--\n====\n{project}\n====\n-->\n<Project>\n<PropertyGroup>\n<P Condition=\"'$(MSBuildProjectName' != '' and '$(MSBuildProjectName)' != ''\">p</P>\n</PropertyGroup>\n</Project>\n";
        var (renamed, _) = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(placed)), project, []);

        Assert.Contains("<P Condition=\"'$(_DssHarnessProject_MSBuildProjectName' != '' and '$(_DssHarnessProject_MSBuildProjectName)' != ''\">p</P>", renamed, StringComparison.Ordinal);
    }

    /// <summary>
    /// What is no condition makes no call a condition makes of its own: a property's value outside a target and an import's
    /// <c>Project</c> that only name <c>Exists</c> make no probe of it - none never closed, whose listing would never be kept,
    /// so every sync would evaluate the project again - the import's file its one probe.
    /// </summary>
    [Fact]
    public void AValueAndAnImportsProject_MakeNoCallAConditionMakesOfItsOwn()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var text = $"<!--\n====\n{project}\n====\n-->\n<Project>\n<PropertyGroup>\n<Note>Checks Exists( on each item</Note>\n</PropertyGroup>\n</Project>\n";
        var probes = new List<CSharpProbe>();

        Assert.Empty(CSharpProjects.Preprocessed(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))).Probes);

        CSharpProbes.Tag("<Import Project=\"Checks Exists( x.props\" />", "/repo/App.csproj", probes);

        Assert.Equal([(CSharpProbeKind.Import, "Checks Exists( x.props", (string?)null)], probes.Select(probe => (probe.Kind, probe.Path, probe.Broken)));
    }

    /// <summary>
    /// Quoted text runs to the next mark of its own kind - a mark of another kind in it text - for every reader of a call's
    /// arguments: a condition's own <c>Exists</c>, as MSBuild's condition scanner reads it, and the name a function that
    /// gets an environment variable is given, as its expander reads it (<see cref="MSBuildArguments.Written"/>).
    /// </summary>
    [Fact]
    public void QuotedText_RunsToTheNextMarkOfItsOwnKind_InAConditionsExistsAndInAVariablesName()
    {
        var probes = new List<CSharpProbe>();
        const string Text = "GetEnvironmentVariable(\"a'b\")";

        CSharpProbes.Calls("Exists(\"a'b.props\") and Exists(`c\"d.props`)", "/repo/App.csproj", probes, condition: true);

        Assert.Equal(["a'b.props", "c\"d.props"], probes.Select(probe => probe.Path));
        Assert.Equal("a'b", MSBuildArguments.Written(MSBuildArguments.Walks.Whole(Text), Text, "GetEnvironmentVariable".Length));
    }

    /// <summary>
    /// Where a property function's call ends, and what of it is called, is read one way by every reader - what a text reads
    /// and calls, and its probes - as MSBuild's expander reads it, by the one walk of the text: a quoted argument runs to the
    /// next mark of its kind, so <c>Exists('$(X.Frob(')</c> closes at the first <c>)</c> past it, for both; what
    /// that quote holds is text, its <c>$(</c> whose own scan never closes no property, so nothing in it is called; and the
    /// property after the call's is read again.
    /// </summary>
    [Fact]
    public void WhereAQuotedArgumentEnds_IsReadOneWay_ByWhatATextReadsAndByItsProbes()
    {
        const string Text = "$([System.IO.File]::Exists('$(X.Frob(')) $(Y.Frob2())";
        var read = new List<string>();
        var called = new List<string>();
        var probes = new List<CSharpProbe>();

        CSharpFunctions.Read(Text, read.Add, called.Add);
        CSharpProbes.Calls(Text, "/repo/App.csproj", probes, condition: false);

        Assert.Equal(["X", "Y"], read);
        Assert.Equal([".Frob2"], called);
        Assert.Equal(["$(X.Frob("], probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Null(probe.Broken));
    }

    /// <summary>
    /// An argument MSBuild's expander passes as no value - the bare word <c>null</c>, in any case and unquoted - names no path,
    /// key or pattern: a call looking by it looks at nothing (an <c>Exists</c> answers false, the rest stop the evaluation),
    /// so it is no probe - a folder listed by none of a pattern too; a value of the registry named so is its key's default
    /// one. Quoted, or a condition's own call's, it is the text. And a registry property's place is read as the expander
    /// reads it, raw: a comma in it is text.
    /// </summary>
    [Fact]
    public void AnArgumentTheExpanderPassesAsNoValue_IsNoPathACallLooksAt()
    {
        var probes = new List<CSharpProbe>();

        CSharpProbes.Calls("$([System.IO.File]::Exists(null))$([System.IO.Directory]::Exists( NULL ))$([MSBuild]::GetDirectoryNameOfFileAbove(null, 'a.props'))$([MSBuild]::GetPathOfFileAbove('b.props', null))$([System.IO.Directory]::GetFiles('c', null))$([System.IO.File]::Exists('null')) and Exists(null)", "/repo/App.csproj", probes, condition: true);
        CSharpProbes.Calls(@"$([MSBuild]::GetRegistryValue('HKEY_CURRENT_USER\Software\Two', null)) $(Registry:HKEY_CURRENT_USER\Software\A, B@V)", "/repo/App.csproj", probes, condition: false);

        Assert.Equal(["null", "null", @"|HKEY_CURRENT_USER\Software\Two|", @"|HKEY_CURRENT_USER\Software\A, B|V"], probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Null(probe.Broken));
    }

    /// <summary>
    /// Where a member a type's <c>::</c> calls ends is read as MSBuild's expander reads it: each quoted argument - between
    /// apostrophes, double quotes or backticks - is text to the next mark of its kind, a parenthesis in it counting nothing,
    /// so the call closes, its argument out of its marks, and the call after it is read too; one no mark of its kind closes
    /// leaves the call never closed, a probe of the whole rest.
    /// </summary>
    [Fact]
    public void WhereAFunctionAPropertyFunctionCallsEnds_IsReadAsMSBuildsExpanderReadsIt_AParenthesisInAQuotedArgumentText()
    {
        var probes = new List<CSharpProbe>();

        CSharpProbes.Calls(
            "$([System.IO.File]::Exists('a(b.props'))$([System.IO.File]::Exists(\"c)d.props\"))$([System.IO.File]::Exists(`e(f.props`))",
            "/repo/App.csproj",
            probes,
            condition: false);

        Assert.Equal(["a(b.props", "c)d.props", "e(f.props"], probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Null(probe.Broken));

        probes.Clear();
        CSharpProbes.Calls("$([System.IO.File]::Exists('a(b.props\"))", "/repo/App.csproj", probes, condition: false);

        Assert.Equal("a call it makes is never closed", Assert.Single(probes).Broken);
    }

    /// <summary>
    /// What marks a quoted argument is read in the text MSBuild reads - the project's XML read, each entity the character it
    /// stands for - as its expander and its condition scanner read it: an apostrophe, a double quote or a backtick, and no
    /// entity, which they never read - an <c>&amp;apos;</c> or an <c>&amp;quot;</c> left there is the file's
    /// <c>&amp;amp;apos;</c>, six characters of text. So a quoted argument such text alone would close is never closed - a
    /// probe of the whole rest, which makes no path, as the build tool refuses it - never a path made of its marks; one closed
    /// by its own mark is its text, the entity in it; and an argument is out of its marks only where a mark of one kind stands
    /// at each end. And a member a type's <c>::</c> calls is a property function's, blanks after the <c>::</c> or not, as the
    /// expander trims its name: its quoted argument text to the next mark of its kind at any depth.
    /// </summary>
    [Fact]
    public void WhatMarksAQuotedArgument_IsReadInTheTextMSBuildReads_AnEntityThereText_AndAMemberPastBlanksAPropertyFunctions()
    {
        var probes = new List<CSharpProbe>();

        foreach (var text in new[] { "$([System.IO.File]::Exists('a.props&apos;))", "$([System.IO.File]::Exists(\"c.props&quot;))", "Exists('e.props&apos;)" })
        {
            probes.Clear();
            CSharpProbes.Calls(text, "/repo/App.csproj", probes, condition: true);

            Assert.Equal(new CSharpProbe(CSharpProbeKind.Exists, text[text.IndexOf("Exists", StringComparison.Ordinal)..], null, "/repo/App.csproj") { Broken = "a call it makes is never closed" }, Assert.Single(probes));
        }

        probes.Clear();
        CSharpProbes.Calls("Exists('f.props&apos;') and Exists('a' + \"b\") and $([System.IO.File]::  Exists ($([System.String]::Copy('g)h'))))", "/repo/App.csproj", probes, condition: true);

        Assert.Equal(["f.props&apos;", "'a' + \"b\"", "$([System.String]::Copy('g)h'))"], probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Null(probe.Broken));

        // The project's own entities are the XML reader's: what it gives is read.
        probes.Clear();
        CSharpProbes.Tag("<ImportGroup Condition=\"$([System.IO.File]::Exists(&apos;i(j.props&apos;))\">", "/repo/App.csproj", probes);

        Assert.Equal("i(j.props", Assert.Single(probes).Path);
    }

    /// <summary>
    /// What an evaluation looks at that no state of a path tells - a time, the folders below one a listing takes, a folder a
    /// wildcard takes, a call never closed, one a condition's quoted string ends inside as MSBuild's condition scanner ends
    /// it, at its next apostrophe - is no path the tool can watch: none is, and why is said, so the listing is never kept.
    /// </summary>
    [Theory]
    [InlineData("<Import Project=\"a.props\" Condition=\"'$([System.IO.File]::GetLastWriteTime(`b.txt`))' != ''\" />", "its evaluation looks at 'GetLastWriteTime(`b.txt`)': it reads a time or the attributes of what is there, which no state of a path the tool keeps tells")]
    [InlineData("<Import Project=\"a.props\" Condition=\"'$([System.IO.Directory]::GetFiles(`d`, `*`, System.IO.SearchOption.AllDirectories))' != ''\" />", "its evaluation looks at 'GetFiles(`d`, `*`, System.IO.SearchOption.AllDirectories)': it lists every folder below one, whose listings no one folder's listing tells")]
    [InlineData("<Import Project=\"a.props\" Condition=\"'$([System.IO.File]::GetLastWriteTime('b.txt'))' != ''\" />", "its evaluation looks at 'GetLastWriteTime(': a call it makes is never closed")]
    [InlineData("<Import Project=\"../*/x.props\" />", "its evaluation looks at '../*/x.props': a wildcard in a folder of it takes files no one folder's listing tells")]
    [InlineData("<Import Project=\"a.props\" Condition=\"Exists('a.props'\" />", "its evaluation looks at 'Exists('a.props'': a call it makes is never closed")]
    public void WhatAnEvaluationLooksAtThatNoStateOfAPathTells_IsNoneWatched_AndSaysWhy(string tag, string unkept)
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var probes = new List<CSharpProbe>();

        CSharpProbes.Tag(tag, project, probes);
        var (probed, read, why) = CSharpListingProbes.Expand(probes, new Dictionary<string, string>(), project, Files);

        Assert.Equal(new CSharpUnkept(CSharpUnkeptKind.Path, unkept), why);
        Assert.Empty(probed);
        Assert.Empty(read);
    }

    /// <summary>
    /// A property of the project's place a probe reads - its folder, its name - is the project's wherever the probe is
    /// written, as the build tool sets it before any file is read: an <c>Exists</c> a toolset's file asks of the project's
    /// folder looks there, whatever values the property pass is told.
    /// </summary>
    [Fact]
    public void APropertyOfTheProjectsPlaceAProbeReads_IsTheProjects_WhereverTheProbeIsWritten()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var probes = new List<CSharpProbe>();

        CSharpProbes.Calls("Exists('$(MSBuildProjectDirectory)/$(MSBuildProjectName).props')", temp.Combine("sdk", "Sdk.targets"), probes, condition: true);
        var (probed, read, why) = CSharpListingProbes.Expand(probes, new Dictionary<string, string> { ["MSBuildProjectDirectory"] = temp.Path }, project, Files);

        Assert.Null(why);
        Assert.Equal([temp.Combine("App", "App.props")], probed);
        Assert.Empty(read);
    }

    /// <summary>
    /// What an evaluation looks at is read of its text and made paths of the values its property pass held in work linear in
    /// them: a step a character of each condition, and a step for each value and each path made.
    /// </summary>
    [Fact]
    public void WhatAnEvaluationLooksAt_IsReadAndMadePaths_InWorkLinearInItsTextAndItsValues()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        IReadOnlyList<string>? probed = null;

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Range(0, size).Select(at => $"Exists('$(P{at})/x{at}.props') and "));
                var answer = Enumerable.Range(0, size).ToDictionary(at => $"P{at}", at => $"V{at}");
                return () =>
                {
                    var probes = new List<CSharpProbe>();
                    CSharpProbes.Calls(text, project, probes, condition: true);
                    probed = CSharpListingProbes.Expand(probes, answer, project, Files).Probed;
                };
            },
            10,
            "reading and making paths of what an evaluation looks at");

        Assert.Equal([.. Enumerable.Range(0, 30).Select(at => Path.GetFullPath($"V{at}/x{at}.props", temp.Combine("App")))], probed);
    }

    /// <summary>
    /// What a toolset file's evaluation looks at that no path the tool can watch is made of - an import of a file of the build
    /// tool's own folder, which a property function names, as the SDK writes it - is the toolset's, which its key covers:
    /// passed over and the listing kept, each path the rest look at made as ever - one a property names of the answer's value,
    /// none of one a property function sets the property of, none of an import an SDK resolver finds - and each call of the
    /// machine its files make, which no toolset's key covers, a probe of the whole value it stands in. The same written in a
    /// file the tree holds, or reading a property one sets or one of the project's place, the tree can change: never kept, with
    /// why; and so each where what the tree holds is not said.
    /// </summary>
    [Fact]
    public void WhatAToolsetFileLooksAtThatNoPathMakes_IsCoveredByItsKey_AndOnlyWhatTheTreeCanChangeMustBeAPath()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        const string DesignTime = """<!--<Import Project="$([MSBuild]::GetToolsDirectory32())\..\Microsoft.DesignTime.targets" Condition="'$(MSBuildRuntimeType)' == 'Full' and exists('$([MSBuild]::GetToolsDirectory32())\..\Microsoft.DesignTime.targets')" />-->""";
        const string Shared = """<!--<Import Project="$([MSBuild]::NormalizePath($(SharedProps)))" Condition="Exists('$([MSBuild]::NormalizePath($(SharedProps)))')" />-->""";
        const string Placed = """<!--<Import Project="$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))" />-->""";
        var values = new Dictionary<string, string> { ["DirectoryBuildPropsPath"] = temp.Combine("Directory.Build.props"), ["NuGetPropsFile"] = string.Empty, ["SharedProps"] = toolset.Combine("shared.props") };
        bool Tree(string file) => file.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal);

        var (probed, read, unkept) = Expanded(DesignTime + Shared, string.Empty, string.Empty, Tree);
        Assert.Null(unkept);
        Assert.Equal([CSharpFunctions.Machine + "$([MSBuild]::GetToolsDirectory32())", temp.Combine("Directory.Build.props"), CSharpFunctions.Machine + "$([MSBuild]::IsOSPlatform('windows'))"], probed);
        Assert.Empty(read);

        Assert.Equal(@"its evaluation looks at '$([MSBuild]::GetToolsDirectory32())\..\Microsoft.DesignTime.targets': " + Function, Expanded(DesignTime, string.Empty, string.Empty, null).Unkept?.Why);
        Assert.Equal(@"its evaluation looks at '$([MSBuild]::GetToolsDirectory32())\..\Microsoft.DesignTime.targets': " + Function, Expanded(string.Empty, string.Empty, DesignTime, Tree).Unkept?.Why);
        Assert.Equal("its evaluation looks at '$([MSBuild]::NormalizePath($(SharedProps)))': " + Function, Expanded(DesignTime + Shared, "<SharedProps>../shared.props</SharedProps>", string.Empty, Tree).Unkept?.Why);
        Assert.Equal("its evaluation looks at '$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))': " + Function, Expanded(DesignTime + Placed, string.Empty, string.Empty, Tree).Unkept?.Why);

        (IReadOnlyList<string> Probed, IReadOnlyList<string> Read, CSharpUnkept? Unkept) Expanded(string inProps, string sets, string inTree, Func<string, bool>? holds)
        {
            var listed = Preprocessed(project, toolset, inProps, sets, inTree, string.Empty);
            return CSharpListingProbes.Expand(listed.Probes, values, project, Files, listed, holds);
        }
    }

    /// <summary>
    /// A property a toolset file sets of one the tree sets before it, in the evaluation's order - by its value, through
    /// another so made, by its condition, or by a condition it stands under: a property group's, a <c>When</c>'s before its
    /// <c>Otherwise</c>, an import's; a condition - its own as one it stands under - read in each text MSBuild's condition
    /// scanner hands the expander, so a <c>$(</c> a string leaves never closed is read to that string's end - is the tree's too, so what a toolset file looks at through it by a property function
    /// must be a path, and its listing is never kept; where the tree sets nothing it is made of before it, it is the
    /// toolset's, covered by its key.
    /// </summary>
    [Fact]
    public void APropertyMadeOfOneTheTreeSetsBeforeIt_IsTheTrees_SoWhatIsLookedAtThroughItMustBeAPath()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        const string Looked = """<!--<Import Project="$([MSBuild]::NormalizePath($(_X)))" />-->""";
        const string Set = "<TreeProp>../shared</TreeProp>";
        const string Unkept = "its evaluation looks at '$([MSBuild]::NormalizePath($(_X)))': " + Function;
        var values = new Dictionary<string, string> { ["_X"] = toolset.Combine("x.props") };
        var more = $"""
              <!--
            ============
              <Import Project="more.props" Condition="'$(TreeProp)' != ''">

            {toolset.Combine("sdk", "more.props")}
            ============
            -->
              <PropertyGroup>
                <_X>C:/x.props</_X>
              </PropertyGroup>
              <!--
            ============
              </Import>

            {toolset.Combine("sdk", "Sdk.targets")}
            ============
            -->
            """;

        Assert.Equal(Unkept, Expanded(string.Empty, Set, "<PropertyGroup><_Y>$(TreeProp)</_Y><_X>$([System.IO.Path]::Combine($(_Y), 'x.props'))</_X></PropertyGroup>"));
        Assert.Null(Expanded(string.Empty, string.Empty, "<PropertyGroup><_Y>$(TreeProp)</_Y><_X>$([System.IO.Path]::Combine($(_Y), 'x.props'))</_X></PropertyGroup>"));
        Assert.Null(Expanded("<PropertyGroup><_Y>$(TreeProp)</_Y><_X>$([System.IO.Path]::Combine($(_Y), 'x.props'))</_X></PropertyGroup>", Set, string.Empty));
        Assert.Equal(Unkept, Expanded(string.Empty, Set, "<PropertyGroup><_X Condition=\"'$(TreeProp)' != ''\">C:/x.props</_X></PropertyGroup>"));
        Assert.Equal(Unkept, Expanded(string.Empty, Set, "<PropertyGroup Condition=\"'$(TreeProp)' != ''\"><_X>C:/x.props</_X></PropertyGroup>"));
        Assert.Equal(Unkept, Expanded(string.Empty, Set, "<PropertyGroup Condition=\"'$(TreeProp' != ''\"><_X>C:/x.props</_X></PropertyGroup>"));
        Assert.Equal(Unkept, Expanded(string.Empty, Set, "<PropertyGroup><_X Condition=\"'$(TreeProp' != ''\">C:/x.props</_X></PropertyGroup>"));
        Assert.Equal(Unkept, Expanded(string.Empty, Set, "<Choose><When Condition=\"'$(TreeProp)' == ''\"><PropertyGroup><_Z>z</_Z></PropertyGroup></When><Otherwise><PropertyGroup><_X>C:/x.props</_X></PropertyGroup></Otherwise></Choose>"));
        Assert.Null(Expanded(string.Empty, Set, "<Choose><When Condition=\"'$(Other)' == ''\"><PropertyGroup><_Z>z</_Z></PropertyGroup></When><Otherwise><PropertyGroup><_X>C:/x.props</_X></PropertyGroup></Otherwise></Choose>"));
        Assert.Equal(Unkept, Expanded(string.Empty, Set, more));
        Assert.Null(Expanded(string.Empty, string.Empty, more));

        // Why what the SDK's targets look at through _X is never kept; null where it is covered.
        string? Expanded(string inProps, string sets, string inTargets)
        {
            var listed = Preprocessed(project, toolset, inProps, sets, string.Empty, inTargets + "\n" + Looked);
            return CSharpListingProbes.Expand(listed.Probes, values, project, Files, listed, file => file.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal)).Unkept?.Why;
        }
    }

    /// <summary>
    /// What a toolset file looks at through a property function that is built on a folder of the tree is the tree's, never
    /// covered: on the project's folder - the evaluation's current one - a relative path written where a property function
    /// starts, a property whose value is a relative path there, one the expander reads as no property, blank, whatever the
    /// name before what is no name holds (<c>$(Rooted:x)</c>), a call that gives the current folder, where an
    /// <c>Exists</c>'s path starts, a time read of a relative path; below the tree's root, whatever set it, a property whose
    /// value is a path there, where a property function starts or as a later argument, and a path there written where one
    /// starts; one made of the registry is said as itself. Built on the folder of the toolset's own file, on a property whose
    /// value is rooted outside the tree, on a path written there rooted outside it, or on a function of no arguments - and an
    /// import, which starts from the file it is written in - it is covered; built on a function called of such a property's
    /// value, or an index of it (<c>$(Rooted.Substring(1))</c>, <c>$(Rooted[0])</c>), it is the tree's, as a property MSBuild
    /// reads as none is (<c>$( Rooted [0])</c>): MSBuild's result of it is no value of the answer's, and may be a relative path. A written path is read past blanks and the mark it stands in, any of the three MSBuild's
    /// expander reads (<see cref="MSBuildArguments.IsMark"/>), a backtick's as an apostrophe's; and a property function's call
    /// as the one reader of a static call reads it (<see cref="CSharpFunctions.PropertyCall"/>), where a base starts as
    /// where it is called: at its <c>$(</c>'s text's start past blanks, as the expander trims that text - so
    /// <c>$( [MSBuild]::NormalizePath(...))</c> is judged by its own base, never read as a property of no name - its member
    /// past blanks after the <c>::</c>, its parenthesis past blanks after the member, its letter case ignored, as MSBuild's
    /// expander binds it. A probe held in another's text, and covered by it, is judged by its own rule through it
    /// (<c>CSharpProbes.StartOf</c>): a <c>GetPathOfFileAbove</c> by its start folder, its second argument - a
    /// relative one the project's folder, a rooted one the toolset's covered, none given its file's folder - and a read of
    /// the registry never passed over, whatever the text it is held in starts with - a registry's place
    /// (<c>$(Registry:K@V)</c>) wherever it stands, as a call of it is; red where a call met in a probe's text is judged by its
    /// first argument alone. A read of the registry
    /// made through what the answer does not give is never passed over, whatever its views name.
    /// </summary>
    [Theory]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath('shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath('shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($(Relative), 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath($(Relative), 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([System.IO.Directory]::GetCurrentDirectory())/shared.props" />""", "its evaluation looks at '$([System.IO.Directory]::GetCurrentDirectory())/shared.props': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([System.Environment]::CurrentDirectory)/shared.props" />""", "its evaluation looks at '$([System.Environment]::CurrentDirectory)/shared.props': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="a.props" Condition="Exists('$(Relative)$([MSBuild]::GetToolsDirectory32())')" />""", "its evaluation looks at '$(Relative)$([MSBuild]::GetToolsDirectory32())': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="a.props" Condition="Exists('$(Relative)$(Registry:HKEY_LOCAL_MACHINE\Software\A@V)')" />""", @"its evaluation looks at '$(Relative)$(Registry:HKEY_LOCAL_MACHINE\Software\A@V)': it is made of the registry, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="a.props" Condition="'$([System.IO.File]::GetLastWriteTime(`b.txt`))' != ''" />""", "its evaluation looks at 'GetLastWriteTime(`b.txt`)': it reads a time or the attributes of what is there, which no state of a path the tool keeps tells")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($(InTree), 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath($(InTree), 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($(Rooted:x), 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath($(Rooted:x), 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([System.IO.Path]::Combine($(Rooted), $(InTree)))" />""", "its evaluation looks at '$([System.IO.Path]::Combine($(Rooted), $(InTree)))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath('{tree}', 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath('{tree}', 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)../shared.props'))" />""", null)]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), '..', 'shared.props'))" />""", null)]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($(Rooted), 'shared.props'))" />""", null)]
    [InlineData("""<Import Project="$(Relative)$([MSBuild]::GetToolsDirectory32())" />""", null)]
    [InlineData("""<Import Project="$([MSBuild]::GetToolsDirectory32())/../x.targets" />""", null)]
    [InlineData("""<Import Project="$([MSBuild]:: NormalizePath ('shared.props'))" />""", "its evaluation looks at '$([MSBuild]:: NormalizePath ('shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([System.IO.Directory]::GetCurrentDirectory ( ))/shared.props" />""", "its evaluation looks at '$([System.IO.Directory]::GetCurrentDirectory ( ))/shared.props': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$( [System.IO.Directory]::GetCurrentDirectory())/shared.props" />""", "its evaluation looks at '$( [System.IO.Directory]::GetCurrentDirectory())/shared.props': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([System.Environment]:: currentDirectory)/shared.props" />""", "its evaluation looks at '$([System.Environment]:: currentDirectory)/shared.props': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath(`{toolset}`, 'shared.props'))" />""", null)]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath( `{toolset}`, 'shared.props'))" />""", null)]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath(`{tree}`, 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath(`{tree}`, 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="a.props" Condition="Exists('$( [MSBuild]::NormalizePath(`{toolset}`, `shared.props`))')" />""", null)]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($(Rooted.Substring(1)), 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath($(Rooted.Substring(1)), 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($( Rooted [0]), 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath($( Rooted [0]), 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::NormalizePath($(Rooted[0]), 'shared.props'))" />""", "its evaluation looks at '$([MSBuild]::NormalizePath($(Rooted[0]), 'shared.props'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([System.IO.File]::Exists($([MSBuild]::GetPathOfFileAbove($([System.IO.File]::ReadAllText('{toolset}/n.txt')), 'sub'))))" />""", "its evaluation looks at '$([MSBuild]::GetPathOfFileAbove($([System.IO.File]::ReadAllText('{toolset}/n.txt')), 'sub'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([System.IO.File]::Exists($([MSBuild]::GetPathOfFileAbove('x.props', '{toolset}'))))" />""", null)]
    [InlineData("""<Import Project="a.props" Condition="Exists('$([System.IO.Path]::Combine($(MSBuildThisFileDirectory), $(Registry:HKEY_CURRENT_USER\X@P)))')" />""", @"its evaluation looks at '$([System.IO.Path]::Combine($(MSBuildThisFileDirectory), $(Registry:HKEY_CURRENT_USER\X@P)))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::GetPathOfFileAbove('x.props'))" />""", null)]
    [InlineData("""<Import Project="$([System.IO.File]::Exists($([MSBuild]::GetRegistryValue($([System.IO.File]::ReadAllText('{toolset}/k.txt')), 'v'))))" />""", "its evaluation looks at '$([MSBuild]::GetRegistryValue($([System.IO.File]::ReadAllText('{toolset}/k.txt')), 'v'))': it is made by a property function, whose value the build tool's answer does not give")]
    [InlineData("""<Import Project="$([MSBuild]::GetRegistryValueFromView($([System.IO.File]::ReadAllText('{toolset}/k.txt')), 'v', null, $(Rooted)))" />""", "its evaluation looks at '$(Rooted)|$([System.IO.File]::ReadAllText('{toolset}/k.txt'))|v': it is made by a property function, whose value the build tool's answer does not give")]
    public void WhatAToolsetFileLooksAtBuiltOnTheProjectsFolder_IsTheTrees_AndWhatIsBuiltOnTheToolsetsIsCovered(string tag, string? unkept)
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var probes = new List<CSharpProbe>();
        var values = new Dictionary<string, string> { ["Relative"] = "obj/", ["Rooted"] = toolset.Path, ["InTree"] = temp.Combine("build") };

        CSharpProbes.Tag(tag.Replace("{tree}", temp.Path, StringComparison.Ordinal).Replace("{toolset}", toolset.Path, StringComparison.Ordinal), toolset.Combine("sdk", "Sdk.targets"), probes);

        Assert.Equal(unkept?.Replace("{tree}", temp.Path, StringComparison.Ordinal).Replace("{toolset}", toolset.Path, StringComparison.Ordinal), CSharpListingProbes.Expand(probes, values, project, Files, null, file => file.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal), temp.Path).Unkept?.Why);
    }

    /// <summary>
    /// What the evaluation reads where no file has settled it - an environment variable, a global property - is told by its
    /// name, each once, in the order read, the toolset's own files' apart from the project's: an import's condition, taken or
    /// not, and a probe's path, read before the property's definition that stands under no condition, but not after it; a
    /// definition's value reading its own name; one read after a definition of a condition of its own, or under a property
    /// group's; an item group's condition, an item's and its metadata, read once every property is set, so not of one set
    /// after them; what a target reads - its condition, a property's value in it - read as it runs, once every property is
    /// set; and what the toolset's files read that only the project sets. The file's own and the project's place are none -
    /// <c>MSBuildProjectExtensionsPath</c>, which a file or the environment sets, no part of that place.
    /// </summary>
    [Fact]
    public void WhatTheEvaluationReadsWhereNoFileSettlesIt_IsToldByItsName_TheToolsetsApart()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var listed = Preprocessed(
            project,
            toolset,
            """
            <!--<Import Project="a.props" Condition="Exists('$(Foo)')" />-->
            <PropertyGroup>
              <Foo>bar</Foo>
              <Bar>x</Bar>
              <Self>$(Self);s</Self>
              <Cond Condition="'$(Flag)' == 'on'">c</Cond>
            </PropertyGroup>
            <!--<Import Project="b.props" Condition="Exists('$(Foo)$(Bar)$(Cond)')" />-->
            """,
            "<Mine>$(Home)</Mine>",
            """<PropertyGroup Condition="'$(Bar)' == '$(Gate)'"><Late2>$(Foo)$(MSBuildThisFileDirectory)$(MSBuildProjectDirectory)$(MSBuildProjectExtensionsPath)</Late2></PropertyGroup><PropertyGroup><Own2>$(Late2)</Own2></PropertyGroup>""",
            """
            <ItemGroup Condition="'$(ItemGate)' == 'on' and '$(Late)' == ''"><None Include="$(Mine)"><Link>$(Linked)$(Late)</Link></None></ItemGroup>
            <PropertyGroup><Late>l</Late></PropertyGroup>
            <!--<Import Project="c.props" Condition="'$(Mine)' == ''" />-->
            <Target Name="T" Condition="'$(InTarget)' == ''"><PropertyGroup><X>$(InTargetToo)</X></PropertyGroup></Target>
            """);

        var (shared, own) = CSharpListingProbes.Unset(listed, file => !file.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal));

        Assert.Equal(["NuGetPropsFile", "MSBuildUseVisualStudioDirectoryLayout", "DirectoryBuildPropsPath", "ImportDirectoryBuildProps", "Foo", "Self", "Flag", "Cond", "ItemGate", "Mine", "Linked", "InTarget", "InTargetToo"], shared);
        Assert.Equal(["Home", "Gate", "MSBuildProjectExtensionsPath", "Late2"], own);
    }

    /// <summary>
    /// The environment that keys what no file settles is what the runner that starts the build tool says it sees, the machine's
    /// variables with it, and never what else the process that asks holds: every row of this suite runs in that one process, and
    /// one that set a variable of it would change what those beside it read, and count.
    /// </summary>
    [Fact]
    public void TheEnvironmentThatKeysWhatNoFileSettles_IsWhatTheRunnerSaysTheBuildToolSees_NeverTheProcesssOwn()
    {
        using var runner = new MsbuildDouble();
        var named = $"DssHarnessGraphRow{Guid.NewGuid():N}";
        var none = new CSharpProjects(runner, Files, TestHost.System, []).Variables();
        runner.Variables[named] = "machine";
        runner.Variables[named + "_TOKEN"] = "kept from it";
        var seen = new CSharpProjects(runner, Files, TestHost.System, []).Variables();

        Assert.DoesNotContain(none.Keys, name => name.Equals("PATH", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([named], seen.Keys.Except(none.Keys));
        Assert.Equal($"{named}=machine", seen[named]);
    }

    /// <summary>
    /// The environment that keys what no file settles is the one the build tool sees: a setting it is started with under
    /// another spelling of a name the tool's own environment holds is that variable's value - in each spelling where the
    /// system tells them apart - never the old value beside it.
    /// </summary>
    [Fact]
    public void TheEnvironmentThatKeysWhatNoFileSettles_IsTheOneTheBuildToolSees_ASettingInAnotherSpellingItsValue()
    {
        var named = $"DssHarnessGraphRow{Guid.NewGuid():N}";

        try
        {
            System.Environment.SetEnvironmentVariable(named, "old");

            var line = CSharpProjects.Variables(ProcessRunner.Sees(new Dictionary<string, string?> { [named.ToLowerInvariant()] = "new" }).AsReadOnly())[named];

            Assert.All(line.Split('\0'), variable => Assert.EndsWith("=new", variable, StringComparison.Ordinal));
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(named, null);
        }
    }

    /// <summary>
    /// What no file settles is told in work linear in what is set and what is read: a step each definition and each read -
    /// many read before their definitions, and as many after them.
    /// </summary>
    [Fact]
    public void WhatNoFileSettles_IsToldInWorkLinearInWhatIsSetAndRead()
    {
        using var toolset = new TempDirectory();
        var targets = toolset.Combine("sdk", "Sdk.targets");
        IReadOnlyList<string> told = [];
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var listed = new CSharpPreprocessed([], [], [])
                {
                    Sets = [.. Enumerable.Range(0, size).Select(at => new CSharpSet($"P{at}", targets, string.Empty, string.Empty, -1))],
                    Reads = [.. Enumerable.Range(0, size).Select(at => new CSharpRead($"P{at}", targets, at)), .. Enumerable.Range(0, size).Select(at => new CSharpRead($"P{at}", targets, at + 1))],
                };
                return () =>
                {
                    told = CSharpListingProbes.Unset(listed, _ => true).Shared;
                    expected = size;
                };
            },
            10,
            "telling what no file settles");

        Assert.Equal([.. Enumerable.Range(0, expected).Select(at => $"P{at}")], told);
    }

    /// <summary>
    /// What a text reads beside its properties is read by the one table of the functions it may call: an environment
    /// variable a function gets by a written name, quoted or not, by that name as the build tool reads it - every
    /// parenthesis outside its marks counted, a <c>&lt;</c> text (<c>ProgramFiles(x86)</c> unquoted); each a text it
    /// expands names between two <c>%</c>, as one; one it gets by a name made of properties, or the whole environment, as
    /// the whole; and a function the table does not hold - a time, a random id, a value's member none of its own - named as
    /// written; each a member a type's <c>::</c> calls, blanks after the <c>::</c> and before its parenthesis or not, as
    /// the build tool trims a member's name, the type's and the member's letter case ignored, as it binds them (<see
    /// cref="CSharpFunctions.Static"/>). A property's name is read as the expander reads it: past the blanks after its
    /// <c>$(</c> where a member is called of it (<c>$( Root.Trim())</c> reads <c>Root</c>, and <c>$(A .Frob())</c> calls
    /// <c>Frob</c>, as a member past the blanks after any value is called - a call's close, a static call's member, a
    /// member, an index's close: <c>$(A.Trim() .Frob())</c>, <c>$(A.Split(';')[0] .Frob())</c>), and where an index follows
    /// it right after the name (<c>$( Root[0])</c>); none where blanks stand around a name alone (<c>$( Root )</c>,
    /// <c>$(Root )</c>, <c>$( Lead)</c>, which the expander reads as nothing), none where what is no name follows it
    /// (<c>$(Foo:Bar)</c>, <c>$(Foo!)</c>, <c>$(Foo'x')</c>, <c>$(Foo+1)</c>, <c>$(Foo [0])</c>, <c>$(A$(B))</c>, which it
    /// looks up as written, finding no property, or refuses), none of text no name begins - a letter or <c>_</c> -
    /// (<c>$(1st)</c>); a registry's place is one that starts <c>Registry:</c>, in any case, alone. A call is read only
    /// where the expander makes one: the static call at a property's start, and a member called in the property's own text
    /// outside every argument list - never one written in an argument's text, quoted or not, which the expander passes to
    /// its function as text (<c>Combine('a', [System.DateTime]::Now)</c>), nor in a registry's place, nor past a <c>$(</c>
    /// of a property's own text, which is text there. An index's text is an argument's, to the first <c>]</c> after its
    /// <c>[</c>: what a property it holds calls is read (<c>$(A.Split(';')[$(B.Frob())])</c> calls <c>Frob</c>), what
    /// stands after one there is text, and a <c>$(</c> that runs past that <c>]</c> is no property. Quoted arguments, a
    /// value's own members - but one the culture makes (<c>Now.ToString('yy')</c>), which reads the variables .NET makes
    /// the culture of - and what the machine answers read none: a call in a quoted argument is read only where the expander
    /// reads a property there - not one whose own scan runs past that argument, as <c>Concat('$(X.Frob(')</c>'s does - and
    /// the bare word <c>null</c> names no variable, the whole environment read.
    /// </summary>
    [Theory]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('Lit'))", "Environment:Lit", "")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(Bare))$([System.Environment]::GetEnvironmentVariable('ProgramFiles(x86)'))", "Environment:Bare|Environment:ProgramFiles(x86)", "")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(ProgramFiles(x86)))$([System.Environment]::GetEnvironmentVariable(a<b))", "Environment:ProgramFiles(x86)|Environment:a<b", "")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable( `Lit` ))$([System.Environment]::GetEnvironmentVariable($(Which)))", "Environment:Lit|Environment:*|Which", "")]
    [InlineData("$([System.Environment]::ExpandEnvironmentVariables('%X%'))$([System.Environment]::GetEnvironmentVariables())", "Environment:X|Environment:*", "")]
    [InlineData("$([System.Environment]::ExpandEnvironmentVariables('a%%X%b%Y% 100%'))$([System.Environment]::ExpandEnvironmentVariables('$(Root)%X%'))$([System.Environment]::ExpandEnvironmentVariables('none'))", "Environment:X|Environment:b|Environment:Y|Environment: 100|Environment:*|Root", "")]
    [InlineData("$([System.DateTime]::Now.ToString('yy'))$([System.Guid]::NewGuid())", Culture, "[System.DateTime]::Now|[System.Guid]::NewGuid")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('$(Made)'))", "Environment:*|Made", "")]
    [InlineData("$([System.IO.Path]::Combine('a.b', $(Foo.Trim().Length), Some.Enum))$(Bar.Frob())$(Baz.Trim().Frob2())", "Foo|Bar|Baz", ".Frob|.Frob2")]
    [InlineData("$([System.IO.Path]::Combine('[System.Guid]::NewGuid().x)', $(Q)))", "Q", "")]
    [InlineData("'$(Cond)' == 'x.y' and $([MSBuild]::IsOSPlatform('Windows')) and $([System.Environment]::MachineName.Trim()) != ''", "Cond", "")]
    [InlineData(@"$(Registry:HKEY_LOCAL_MACHINE\Software\Microsoft.NET\v$(Ver)@V) $(After)", "Ver|After", "")]
    [InlineData("$([System.Environment]::  GetEnvironmentVariable ('Lit'))$([System.DateTime]:: Now)", "Environment:Lit", "[System.DateTime]::Now")]
    [InlineData("$([system.environment]:: getEnvironmentVariable  (Low))", "Environment:Low", "")]
    [InlineData("$([System.String]::Concat('$(X.Frob(').Trim()) $(Y.Frob2())", "X|Y", ".Frob2")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable(null))$([System.Environment]::GetEnvironmentVariable('null'))", "Environment:*|Environment:null", "")]
    [InlineData(@"$(Registry:HKEY_LOCAL_MACHINE\Software\a(b $(C.Frob())@V)", "C", "")]
    [InlineData("$(A$(B.M(x, '$(C.Frob())')))", "B|C", "")]
    [InlineData("$( Root.Trim())$(A .Frob())", "Root|A", ".Frob")]
    [InlineData("$(A.Trim() .Frob())$([System.Guid]::NewGuid() .Frob2())$(B.Length .Frob3())$([System.DateTime]::Now .Frob4())", "A|B", ".Frob|[System.Guid]::NewGuid|.Frob2|.Frob3|[System.DateTime]::Now|.Frob4")]
    [InlineData("$( Root )$(Root )$( Lead)$(Foo:Bar)$(Foo!)$(Foo'x')$(Foo+1)$(Foo [0])$(registry:HKEY_LOCAL_MACHINE\\Software@V)$( Bar[0])", "Bar", "")]
    [InlineData("$(A.Split(';')[0].Frob())$(B.Split(';')[0] .Frob2())", "A|B", ".Frob|.Frob2")]
    [InlineData("$(1st)$(_a)$(A1)$(-b)", "_a|A1", "")]
    [InlineData("$([System.IO.Path]::Combine('a', [System.DateTime]::Now, x.Frob()))", "", "")]
    [InlineData(@"$(Registry:HKEY_LOCAL_MACHINE\Software\$(C).Frob@V)", "C", "")]
    [InlineData("$(A.Split(';')[$(B.Frob())].Frob2())", "A|B", ".Frob|.Frob2")]
    [InlineData("$(A.Split(';')[$(B).Frob()][$(C.Frob2())])", "A|B|C", ".Frob2")]
    [InlineData("$(A.Split(';')[$(B.Frob(']'))])$(C.Frob2())", "A|B|C", ".Frob2")]
    public void WhatAFunctionReadsOfTheMachine_IsReadByTheOneTable(string text, string reads, string unknown)
    {
        var read = new List<string>();
        var called = new List<string>();

        CSharpFunctions.Read(text, read.Add, called.Add);

        // A text the culture makes reads the variables .NET makes it of, which differ by system.
        Assert.Equal(reads == Culture ? string.Join('|', CultureVariables.Select(name => $"Environment:{name}")) : reads, string.Join('|', read));
        Assert.Equal(unknown, string.Join('|', called));
    }

    /// <summary>What a text the culture makes reads, in a row of <see cref="WhatAFunctionReadsOfTheMachine_IsReadByTheOneTable"/>: the variables .NET makes the culture of (<see cref="CultureVariables"/>).</summary>
    private const string Culture = "culture";

    /// <summary>
    /// The properties a whole value reads are named by the one reading of the name a <c>$(</c> reads
    /// (<see cref="CSharpFunctions.PropertyName"/>), as what a text reads is: past the blanks after its <c>$(</c> where a
    /// member is called of it, none where blanks stand around a name alone, none in a registry's place, in any case.
    /// </summary>
    [Fact]
    public void ThePropertiesAWholeValueReads_AreNamedAsWhatATextReadsIsRead()
    {
        const string Whole = @"$([MSBuild]::IsOSPlatform($( Root.Trim()))) $( Alone ) $(registry:HKEY_LOCAL_MACHINE\Software@V) $(Next)";
        var read = new List<string>();

        CSharpFunctions.Read(Whole, read.Add, _ => { });

        Assert.Equal(["Root", "Next"], CSharpFunctions.Inputs(Whole));
        Assert.Equal(read, CSharpFunctions.Inputs(Whole));
    }

    /// <summary>
    /// A registry's value read in an index's text - of a property's value, or of what a call answers - is a probe, as one in
    /// any argument is: the expander reads each property an index's argument holds (its <c>ConstructIndexerFunction</c> and
    /// <c>ExpandFunctionArgumentProperties</c>, dotnet/msbuild main's Expander.Function.cs); red where an index's text is
    /// read as the property's own, every <c>$(</c> of it text.
    /// </summary>
    [Fact]
    public void ARegistrysValueInAnIndex_IsAProbe_AsOneInAnyArgumentIs()
    {
        using var temp = new TempDirectory();
        var probes = new List<CSharpProbe>();

        CSharpProbes.Calls(@"$(Paths[$(Registry:HKEY_CURRENT_USER\Software\A@One)]) $(Paths.Split(';')[0][$(Registry:HKEY_CURRENT_USER\Software\A@Two)])", temp.Combine("App", "App.csproj"), probes, condition: false);

        Assert.Equal([@"|HKEY_CURRENT_USER\Software\A|One", @"|HKEY_CURRENT_USER\Software\A|Two"], probes.Select(probe => probe.Path));
    }

    /// <summary>The indexes a property's text writes are read in work linear in it, however many it writes and though none is closed: where each ends is looked for once.</summary>
    [Theory]
    [InlineData("[$(B)]", true)]
    [InlineData("[", false)]
    public void TheIndexesAPropertysTextWrites_AreReadInWorkLinearInIt(string index, bool reads)
    {
        var read = 0;
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var text = "$(A" + string.Concat(Enumerable.Repeat(index, size)) + ")";
                return () =>
                {
                    read = 0;
                    CSharpFunctions.Read(text, _ => read++, _ => { });
                    expected = reads ? size + 1 : 1;
                };
            },
            10,
            "reading the indexes a property's text writes");

        Assert.Equal(expected, read);
    }

    /// <summary>
    /// What the arguments of one call read is read in work linear in them, however many it is given: where each argument
    /// ends is found once a comma, never again for each property they hold.
    /// </summary>
    [Fact]
    public void WhatTheArgumentsOfOneCallRead_IsReadInWorkLinearInThem_HoweverManyItIsGiven()
    {
        var read = 0;
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var text = "$([System.IO.Path]::Combine(" + string.Join(", ", Enumerable.Repeat("'$(A)'", size)) + "))";
                return () =>
                {
                    read = 0;
                    CSharpFunctions.Read(text, _ => read++, _ => { });
                    expected = size;
                };
            },
            10,
            "reading what one call's arguments read");

        Assert.Equal(expected, read);
    }

    /// <summary>What a text reads and calls by the one table, each whole value a call of the machine stands in, and the culture - asked once - is read in work linear in the text.</summary>
    [Fact]
    public void WhatATextReadsByTheOneTable_IsReadInWorkLinearInIt()
    {
        var read = 0;
        var called = 0;
        var machine = 0;
        var listed = 0;
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Repeat("$([System.Environment]::GetEnvironmentVariable('V'))$(A.Trim().Length)$([System.DateTime]::Now)'$(B)' == 'x.y' $([System.IO.Path]::Combine($(C), $([MSBuild]::IsOSPlatform('x')))) @(I-> ToLower()->'%(F)') $(D.Equals('a', StringComparison.CurrentCulture)) @(L->Exists()) %(L.ModifiedTime) ", size));
                return () =>
                {
                    read = 0;
                    called = 0;
                    machine = 0;
                    listed = 0;
                    CSharpFunctions.Read(text, _ => read++, _ => called++, _ => machine++, _ => listed++);
                    expected = size;
                };
            },
            10,
            "reading what a text calls");

        Assert.Equal((5 * expected) + CultureVariables.Count, read);
        Assert.Equal(expected, called);
        Assert.Equal(expected + 1, machine);
        Assert.Equal(2 * expected, listed);
    }

    /// <summary>
    /// A list's own functions are read by the one table, as the build tool's item functions are: <c>Exists</c> looks at each
    /// path the list holds - of its own items, or of what a function or a transform before it made of them - and a modifier
    /// of a time, called as a function or read as a metadata anywhere, reads a time of what is at an item's path; the rest -
    /// the other modifiers, <c>Count</c>, <c>Combine</c>, <c>DirectoryName</c>, <c>GetPathsOfAllDirectoriesAbove</c>, the
    /// metadata's - and a string's member called of a list, a metadata of no time, a condition's <c>Exists</c> and a property named so look at nothing.
    /// </summary>
    [Theory]
    [InlineData("@(PotentialEditorConfigFiles->Exists())", "PotentialEditorConfigFiles|->Exists()|Items|True")]
    [InlineData("@( Pe->exists( ) )", "Pe|->exists()|Items|True")]
    [InlineData("@(Pe->Distinct()->Exists())", "Pe|->Exists()|Items|False")]
    [InlineData("@(Pe->'%(FullPath)'->Exists())", "Pe|->Exists()|Items|False")]
    [InlineData("@(Pe->ModifiedTime())", "Pe|->ModifiedTime()|Unwatched|True")]
    [InlineData("@(Pe->'%(CreatedTime)', ';')", "|%(CreatedTime)|Unwatched|False")]
    [InlineData("Condition=\"'%(Compile.AccessedTime)' != ''\"", "Compile|%(Compile.AccessedTime)|Unwatched|False")]
    [InlineData("$([System.String]::Copy('%( ModifiedTime )'))", "|%( ModifiedTime )|Unwatched|False")]
    [InlineData("@(Compile->GetPathsOfAllDirectoriesAbove())@(A->'%(FullPath)'->Distinct()->Combine('.editorconfig'))@(B->Count())@(C->DirectoryName())@(D->FullPath())@(E->WithMetadataValue('X', 'Y'))@(F->Replace('a', 'b'))", "")]
    [InlineData("%(Compile.FullPath) %(ModifiedTimeX) $(Exists) Exists('x') @(Pe)", "")]
    public void WhatAListsFunctionLooksAt_IsReadByTheOneTable(string text, string listed)
    {
        var calls = new List<CSharpListCall>();

        CSharpFunctions.Read(text, _ => { }, _ => { }, _ => { }, calls.Add);

        Assert.Equal(listed, string.Join('/', calls.Select(call => $"{call.List}|{call.Written}|{call.Kind}|{call.Own}")));
    }

    /// <summary>
    /// What a list's <c>Exists</c> asks of its own items outside a target is each list it asks of, once, its case ignored -
    /// the editorconfig discovery's, as the SDK writes it - with each <c>Remove</c> of it after its first look, by the file it
    /// stands in and as written, a target's after every one; never one before it - but of a look in a property's value, read
    /// where the property is used, every one. Each list is asked among the types.
    /// </summary>
    [Fact]
    public void WhatAListsExistsAsks_IsEachListItAsksOf_WithEachRemoveOfItAfter()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var targets = toolset.Combine("sdk", "Sdk.targets");

        var listed = Preprocessed(project, toolset, string.Empty, string.Empty, string.Empty, """
            <ItemGroup>
                <PotentialEditorConfigFiles Remove="*.early" />
                <Later Remove="early.later" />
                <_AllDirectoriesAbove Include="@(Compile->GetPathsOfAllDirectoriesAbove())" />
                <PotentialEditorConfigFiles Include="@(_AllDirectoriesAbove->'%(FullPath)'->Distinct()->Combine('.editorconfig'))" />
                <EditorConfigFiles Include="@(PotentialEditorConfigFiles->Exists())" />
                <PotentialEditorConfigFiles Remove="$(Gone)\late.cfg;other.cfg" />
                <GlobalAnalyzerConfigFiles Include="@(globalanalyzerconfigfiles->Exists())" Condition="'@(PotentialEditorConfigFiles->Exists())' != ''" />
              </ItemGroup>
              <Target Name="T">
                <ItemGroup>
                  <potentialeditorconfigfiles Remove="target.cfg" />
                </ItemGroup>
              </Target>
              <PropertyGroup>
                <LaterLook>@(Later->Exists())</LaterLook>
              </PropertyGroup>
            """);

        Assert.Equal(
            [CSharpProbes.Join(["PotentialEditorConfigFiles", targets, "$(Gone)\\late.cfg;other.cfg", targets, "target.cfg"]), CSharpProbes.Join(["globalanalyzerconfigfiles"]), CSharpProbes.Join(["Later", targets, "early.later"])],
            listed.Looks);
        Assert.Null(listed.Unlooked);
        Assert.Contains("PotentialEditorConfigFiles", listed.Types);
        Assert.Contains("GlobalAnalyzerConfigFiles", listed.Types);
        Assert.Equal(["Gone"], CSharpPropertyPass.Finals([], listed.Looks));
    }

    /// <summary>
    /// What a function of a list's looks at outside a target that no path tells is said why - an <c>Exists</c> of what a
    /// function or a transform made of its items, a time read as a function or a metadata, a <c>Remove</c> after a look that
    /// takes paths by a wildcard, by items or by metadata, or that reads a property in a target - and none where it looks at
    /// paths: a <c>Remove</c> before the look - an item's metadata looking where its item stands - a time read in a target,
    /// which the evaluation does not run.
    /// </summary>
    [Theory]
    [InlineData("<ItemGroup><A Include=\"@(P->Distinct()->Exists())\" /></ItemGroup>", "its evaluation calls '->Exists()' of what a function or a transform made of the items of 'P', whose paths no list the build tool's answer gives tells", 0)]
    [InlineData("<ItemGroup><A Include=\"@(P->Exists())\" /><P Remove=\"*.cfg\" /></ItemGroup>", "its evaluation asks whether each item of 'P' is there, and a Remove of it after names '*.cfg': a wildcard of it takes paths no one path tells", 1)]
    [InlineData("<ItemGroup><A Include=\"@(P->Exists())\" /><P Remove=\"@(Q)\" /></ItemGroup>", "its evaluation asks whether each item of 'P' is there, and a Remove of it after names '@(Q)': it is made of items, which no value of the build tool's answer gives", 1)]
    [InlineData("<ItemGroup><A Include=\"@(P->Exists())\" /><P Remove=\"$([System.IO.Path]::GetFullPath('x'))\" /></ItemGroup>", "its evaluation asks whether each item of 'P' is there, and a Remove of it after names '$([System.IO.Path]::GetFullPath('x'))': it is made by a property function, whose value the build tool's answer does not give", 1)]
    [InlineData("<ItemGroup><A Include=\"@(P->Exists())\" /><P Remove=\"x\" MatchOnMetadata=\"M\" /></ItemGroup>", "its evaluation asks whether each item of 'P' is there, and a Remove of it after names 'x': it removes the items whose metadata match, which no path tells", 1)]
    [InlineData("<ItemGroup><A Include=\"@(P->Exists())\" /></ItemGroup><Target Name=\"T\"><ItemGroup><P Remove=\"$(X)\" /></ItemGroup></Target>", "its evaluation asks whether each item of 'P' is there, and a Remove of it after names '$(X)': it stands in a target, which sets properties as it runs, so what it reads there no value of the build tool's answer tells", 1)]
    [InlineData("<ItemGroup><A Include=\"@(P->'%(ModifiedTime)')\" /></ItemGroup>", "its evaluation reads '%(ModifiedTime)' of an item, a time of what is at a path, which no state of a path the tool keeps tells", 0)]
    [InlineData("<ItemGroup><A Include=\"@(P->ModifiedTime())\" /><B Include=\"x\"><M>%(P.CreatedTime)</M></B></ItemGroup>", "its evaluation reads '->ModifiedTime()' of the items of 'P', a time of what is at a path, which no state of a path the tool keeps tells", 0)]
    [InlineData("<ItemGroup><B Include=\"x\"><M>%(P.CreatedTime)</M></B></ItemGroup>", "its evaluation reads '%(P.CreatedTime)' of the items of 'P', a time of what is at a path, which no state of a path the tool keeps tells", 0)]
    [InlineData("<ItemGroup><P Remove=\"*.cfg;@(Q)\" MatchOnMetadata=\"M\" /><A Include=\"@(P->Exists())\" /></ItemGroup>", null, 1)]
    [InlineData("<ItemGroup><P Remove=\"*.cfg\" /><B Include=\"x\"><M Condition=\"'@(P->Exists())' != ''\">@(P->Exists())</M></B></ItemGroup>", null, 1)]
    [InlineData("<Target Name=\"T\"><ItemGroup><A Include=\"@(P->ModifiedTime())\" /><B Include=\"@(P->Distinct()->Exists())\" /></ItemGroup></Target>", null, 0)]
    public void WhatAListsFunctionLooksAtThatNoPathTells_IsSaidWhy(string inTargets, string? unlooked, int looks)
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();

        var listed = Preprocessed(temp.Combine("App", "App.csproj"), toolset, string.Empty, string.Empty, string.Empty, inTargets);

        Assert.Equal(unlooked, listed.Unlooked);
        Assert.Equal(looks, listed.Looks.Count);
    }

    /// <summary>
    /// The paths a list's <c>Exists</c> asks, as an answer gives them, are each item of its list - by its full path, else its
    /// spec from the project's folder - and each path a <c>Remove</c> of it after names, made at its listing of what the
    /// property pass left of each property it reads, at each <c>;</c>, trimmed, its escapes read, from the project's folder:
    /// each once, in order.
    /// </summary>
    [Fact]
    public void WhatAListsExistsLooksAt_IsEachItemOfItsListAndEachPathARemoveAfterNames()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var file = temp.Combine("sdk", "Sdk.targets");
        var values = new Dictionary<string, string> { ["Gone"] = "..\\up" };
        var items = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["P"] = [temp.Combine("a", ".editorconfig"), "rel/.editorconfig"],
            ["Q"] = [temp.Combine("a", ".editorconfig")],
        };

        var looked = CSharpProbes.Looked(
            CSharpProbes.Made([CSharpProbes.Join(["P", file, "$(Gone)\\late.cfg; other%3Bx.cfg ;", file, "target.cfg"]), CSharpProbes.Join(["q"])], values, project),
            list => items.GetValueOrDefault(list) ?? [],
            project);

        Assert.Equal(
            [temp.Combine("a", ".editorconfig"), temp.Combine("App", "rel", ".editorconfig"), temp.Combine("up", "late.cfg"), temp.Combine("App", "other;x.cfg"), temp.Combine("App", "target.cfg")],
            looked);
    }

    /// <summary>
    /// What a call of the machine stands in is read whole, as the build tool evaluates it: the outermost <c>$(...)</c> holding
    /// it - a call made of another's answer, or whose answer another is made of, with it - each in order; a function that
    /// gets an environment variable given a second argument, which reads what the machine keeps for a user or for itself, is
    /// one - by a comma among its own arguments alone; the rest of the text where it is never closed. None of a call the
    /// machine does not answer, of a comma quoted, in a call of its own or of a member called on its answer, or of a
    /// registry's place - nor of one the expander never makes: written in another's argument with no <c>$(</c> of its own
    /// (<c>Combine(a, [MSBuild]::IsOSPlatform('Windows'))</c>, which the expander passes as text), or in a quoted argument
    /// where its <c>$(</c>'s own scan runs past that argument, or never ends, or where a <c>$(</c> of that argument before
    /// it was left text. Read where the expander makes a call alone: the static call at the start of a <c>$(</c> it reads as
    /// a property (<see cref="CSharpFunctions.PropertyCall"/>), past the blanks after the <c>$(</c> too.
    /// </summary>
    [Theory]
    [InlineData("'$(Cond)' == 'x' and $([MSBuild]::IsOSPlatform('Windows')) and $([System.Globalization.CultureInfo]::CurrentUICulture.Name) != ''", "$([MSBuild]::IsOSPlatform('Windows'))|$([System.Globalization.CultureInfo]::CurrentUICulture.Name)")]
    [InlineData("$([System.IO.Path]::Combine('$([MSBuild]::GetToolsDirectory32())', 'x.props'))/y", "$([System.IO.Path]::Combine('$([MSBuild]::GetToolsDirectory32())', 'x.props'))")]
    [InlineData("$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation($(Id), $(Ver.Trim())))", "$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation($(Id), $(Ver.Trim())))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('X', 'User'))$([System.Environment]::GetEnvironmentVariable( Y ,Machine))$([System.Environment]::GetEnvironmentVariable('Z'))", "$([System.Environment]::GetEnvironmentVariable('X', 'User'))|$([System.Environment]::GetEnvironmentVariable( Y ,Machine))")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('A,B'))$([System.Environment]::GetEnvironmentVariable($([System.IO.Path]::Combine('A', 'B'))))", "")]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('Z').Insert(0, 'x'))$([System.Environment]::GetEnvironmentVariable.Insert(0, 'x'))", "")]
    [InlineData("x $([MSBuild]::IsOSPlatform('Windows') and y", "$([MSBuild]::IsOSPlatform('Windows') and y")]
    [InlineData(@"$(Registry:HKEY_LOCAL_MACHINE\Software@V)$([MSBuild]::ValueOrDefault('$(A)', 'b'))", "")]
    [InlineData("$([System.IO.Path]::Combine(a, [System.Environment]::GetEnvironmentVariable('X', 'User')))", "")]
    [InlineData("$([System.String]::Concat('$([MSBuild]::IsOSPlatform(').Trim())", "")]
    [InlineData("$([System.String]::Copy('$([MSBuild]::IsOSPlatform(').Trim()) '))", "")]
    [InlineData("$([System.String]::Copy('$(X.Trim(.$([MSBuild]::IsOSPlatform(x))'))", "")]
    [InlineData("$([System.IO.Path]::Combine(a, [MSBuild]::IsOSPlatform('Windows')))", "")]
    [InlineData("$( [MSBuild]::IsOSPlatform('Windows'))", "$( [MSBuild]::IsOSPlatform('Windows'))")]
    public void ACallOfTheMachine_IsReadAsTheWholeValueItStandsIn(string text, string machine)
    {
        var whole = new List<string>();

        CSharpFunctions.Read(text, _ => { }, _ => { }, whole.Add);

        Assert.Equal(machine, string.Join('|', whole));
    }

    /// <summary>
    /// A member whose answer is made of the culture the build tool runs in - a string's casing, comparing or searching, a
    /// number's reading or writing, a character's casing, a regular expression's matching - called of a value, of a type or
    /// as a list's function, or an argument comparing by the current culture's rules, asks the culture's name as a call of
    /// the machine, once a text; never one that answers alike in every culture - invariant casing, an ordinal comparison, a
    /// regular expression's escaping - nor a transform's quoted text, nor a call the table does not hold. And it reads each
    /// variable .NET makes the culture of, which tells a build that asks the build tool nothing that it is another. Red where
    /// only the build tool's answer tells it.
    /// </summary>
    [Theory]
    [InlineData("$(X.ToLower())", true)]
    [InlineData("$(X.ToLowerInvariant().Contains('a'))$(X.Replace('a', 'b').Trim())", false)]
    [InlineData("$(X.Trim().StartsWith('a'))$(X.ToUpper())$([System.Int32]::Parse('1').ToString())", true)]
    [InlineData("$([System.String]::Compare($(A), $(B)))", true)]
    [InlineData("$([System.String]::CompareOrdinal($(A), $(B)))$([System.Char]::ToUpperInvariant('a'))", false)]
    [InlineData("$([System.Char]::ToLower('I'))", true)]
    [InlineData("$([System.Double]::TryParse('1.5', out _))", true)]
    [InlineData("$([System.Convert]::ToDouble('1.5'))", true)]
    [InlineData("$([System.Convert]::ToBase64String('a'))$([System.Version]::Parse('1.2').Major)", false)]
    [InlineData("$([System.Text.RegularExpressions.Regex]::Replace($(A), '(?i)a', 'b'))", true)]
    [InlineData("$([System.Text.RegularExpressions.Regex]::Escape($(A)))", false)]
    [InlineData("$(X.Equals('a', StringComparison.CurrentCultureIgnoreCase))", true)]
    [InlineData("$(X.Equals('a', 'StringComparison.CurrentCulture'))", true)]
    [InlineData("$(X.Equals('a', StringComparison.OrdinalIgnoreCase))$(X.Equals('a', StringComparison.InvariantCulture))", false)]
    [InlineData("'@(Item -> ToUpper())' != ''", true)]
    [InlineData("@(Item->Metadata('A')->Distinct()->  IndexOf('b'))", true)]
    [InlineData("@(Item->'%(Identity).ToLower()->ToUpper()', ';')->ToLower @(Item->Distinct()) x->ToLower()", false)]
    [InlineData("@(Item->'$(X.ToLower())')", true)]
    [InlineData("$([System.DateTime]::Now.Frob())", false)]
    public void AMemberMadeOfTheCulture_AsksTheCulturesName_OnceAText(string text, bool asked)
    {
        var read = new List<string>();
        var whole = new List<string>();
        var called = new List<string>();

        string[] culture = asked ? [CSharpFunctions.Culture] : [];
        string[] unknown = text.StartsWith("$([System.DateTime]", StringComparison.Ordinal) ? ["[System.DateTime]::Now", ".Frob"] : [];

        CSharpFunctions.Read(text, read.Add, called.Add, whole.Add);

        Assert.Equal(culture, whole);
        Assert.Equal(unknown, called);
        Assert.Equal(asked ? CultureVariables.Select(variable => "Environment:" + variable) : [], read.Where(name => name.StartsWith("Environment:", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The culture is asked once a text however many members made of it are called - and before the whole value a call of the
    /// machine stands in, which a member called on its answer is part of, as it is called.
    /// </summary>
    [Fact]
    public void TheCulture_IsAskedOnceAText_AsItIsCalled()
    {
        var whole = new List<string>();
        const string Ui = "$([System.Globalization.CultureInfo]::CurrentUICulture.Name.ToLower())";

        CSharpFunctions.Read($"{Ui} $(A.ToUpper()) @(I->ToLower()) $([System.String]::Compare('a', 'b'))", _ => { }, _ => { }, whole.Add);

        Assert.Equal([CSharpFunctions.Culture, Ui], whole);
    }

    /// <summary>
    /// Each function of the one table, and each member of a value's own, is read as what it reads beside its arguments - so
    /// a function the table turns to another kind fails here, one case a function: called in a text, a call of the machine
    /// is the whole value it stands in, one made of the culture asks the culture's name, a function that looks at the disk or
    /// the registry is a probe of its kind, an environment variable's read is that read, and one made of its arguments alone
    /// reads nothing. What each reads is held here apart from the table, function by function.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryFunction))]
    public void EachFunctionOfTheOneTable_IsReadAsWhatItReadsBesideItsArguments(string text, string reads)
    {
        var read = new List<string>();
        var called = new List<string>();
        var machine = new List<string>();
        var probes = new List<CSharpProbe>();

        CSharpFunctions.Read(text, read.Add, called.Add, machine.Add);
        CSharpProbes.Calls(text, Path.Combine(Path.GetTempPath(), "App", "App.csproj"), probes, condition: true);

        Assert.Equal(
            reads,
            string.Join('|', [
                .. read,
                .. called.Select(call => $"unknown {call}"),
                .. machine.Select(whole => whole == CSharpFunctions.Culture ? "culture" : whole == text ? "machine" : whole),
                .. probes.Select(probe => probe.Kind.ToString()),
            ]));
    }

    /// <summary>
    /// An item's metadata in the build tool's answer is read by its name in any case, as the build tool reads a metadata's
    /// name - the one reader of it, the names a value makes reading it too; none where the item holds none, or no text.
    /// </summary>
    [Theory]
    [InlineData("""{"FullPath":"a"}""", "a")]
    [InlineData("""{"fullpath":"b"}""", "b")]
    [InlineData("""{"Other":"c"}""", null)]
    [InlineData("""{"FullPath":1}""", null)]
    public void AnItemsMetadata_IsReadByItsNameInAnyCase(string item, string? read)
    {
        var answer = JsonDepth.ParseDocument(item);

        Assert.Equal(read, CSharpProjects.Metadata(answer.RootElement, "FullPath"));
    }

    /// <summary>
    /// Each function of a list's own, and each metadata of an item's, is read as what it looks at: <c>Exists</c> the paths
    /// the list holds, a time of what is at an item's path a time no state of a path tells, and the rest nothing - one case
    /// a function, held here apart from the table.
    /// </summary>
    [Theory]
    [InlineData("@(L->Exists())", "Items")]
    [InlineData("%(ModifiedTime)", "Unwatched")]
    [InlineData("%(CreatedTime)", "Unwatched")]
    [InlineData("%(AccessedTime)", "Unwatched")]
    [InlineData("@(L->Count())", "")]
    [InlineData("@(L->Combine('a'))", "")]
    [InlineData("@(L->GetPathsOfAllDirectoriesAbove())", "")]
    [InlineData("@(L->DirectoryName())", "")]
    [InlineData("@(L->Metadata('A'))", "")]
    [InlineData("@(L->DistinctWithCase())", "")]
    [InlineData("@(L->Distinct())", "")]
    [InlineData("@(L->Reverse())", "")]
    [InlineData("@(L->ClearMetadata())", "")]
    [InlineData("@(L->HasMetadata('A'))", "")]
    [InlineData("@(L->WithMetadataValue('A', 'b'))", "")]
    [InlineData("@(L->WithoutMetadataValue('A', 'b'))", "")]
    [InlineData("@(L->AnyHaveMetadataValue('A', 'b'))", "")]
    [InlineData("%(FullPath)", "")]
    [InlineData("%(RootDir)", "")]
    [InlineData("%(Filename)", "")]
    [InlineData("%(Extension)", "")]
    [InlineData("%(RelativeDir)", "")]
    [InlineData("%(Directory)", "")]
    [InlineData("%(RecursiveDir)", "")]
    [InlineData("%(Identity)", "")]
    [InlineData("%(DefiningProjectFullPath)", "")]
    [InlineData("%(DefiningProjectDirectory)", "")]
    [InlineData("%(DefiningProjectName)", "")]
    [InlineData("%(DefiningProjectExtension)", "")]
    public void EachFunctionOfAList_IsReadAsWhatItLooksAt(string text, string looks)
    {
        var listed = new List<CSharpListCall>();

        CSharpFunctions.Read(text, _ => { }, _ => { }, _ => { }, listed.Add);

        Assert.Equal(looks, string.Join('|', listed.Select(call => call.Kind.ToString())));
    }

    /// <summary>The variables .NET makes the folders it keeps for a user of, off Windows; none on it.</summary>
    internal static IReadOnlyList<string> FolderVariables { get; } = OperatingSystem.IsWindows()
        ? []
        :
        [
            "HOME", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_DESKTOP_DIR", "XDG_DOCUMENTS_DIR", "XDG_MUSIC_DIR", "XDG_PICTURES_DIR",
            "XDG_TEMPLATES_DIR", "XDG_VIDEOS_DIR",
        ];

    /// <summary>The variables .NET makes the culture it starts in of.</summary>
    internal static IReadOnlyList<string> CultureVariables { get; } = OperatingSystem.IsWindows()
        ? ["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"]
        : ["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", "LC_ALL", "LC_MESSAGES", "LANG"];

    /// <summary>
    /// Each function of the one table and each member of a value's own, called in a text, with what it reads beside its
    /// arguments (<see cref="EachFunctionOfTheOneTable_IsReadAsWhatItReadsBesideItsArguments"/>).
    /// </summary>
    public static TheoryData<string, string> EveryFunction()
    {
        var data = new TheoryData<string, string>();
        string[] numbers =
        [
            "System.Byte", "System.SByte", "System.Int16", "System.UInt16", "System.Int32", "System.UInt32", "System.Int64",
            "System.UInt64", "System.Single", "System.Double", "System.Decimal",
        ];

        // What the machine and its installed tools answer: the whole value the call stands in.
        foreach (var member in new[]
        {
            "GetToolsDirectory32", "GetToolsDirectory64", "GetCurrentToolsDirectory", "GetMSBuildExtensionsPath",
            "GetVsInstallRoot", "GetProgramFiles32", "IsRunningFromVisualStudio", "IsOSPlatform", "IsOSUnixLike", "DoesTaskHostExist",
        })
        {
            data.Add($"$([MSBuild]::{member}('a'))", "machine");
        }

        data.Add("$([MSBuild]::GetMSBuildSDKsPath())", "Environment:MSBuildSDKsPath|machine");

        foreach (var member in new[]
        {
            "Is64BitOperatingSystem", "Is64BitProcess", "OSVersion", "ProcessorCount", "MachineName", "UserName", "UserDomainName",
            "SystemDirectory", "Version",
        })
        {
            data.Add($"$([System.Environment]::{member})", "machine");
        }

        // A folder kept for a user, which .NET makes of the environment where Windows does not keep it.
        data.Add(
            "$([System.Environment]::GetFolderPath(SpecialFolder.ApplicationData))",
            string.Concat(FolderVariables.Select(variable => $"Environment:{variable}|")) + "machine");

        data.Add("$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation('a', 'b'))", "machine");
        data.Add("$([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture)", "machine");
        data.Add("$([System.OperatingSystem]::IsWindows())", "machine");

        // The culture, which .NET makes of the environment too.
        var variables = string.Concat(CultureVariables.Select(variable => $"Environment:{variable}|"));
        var culture = variables + "culture";

        data.Add("$([System.Globalization.CultureInfo]::CurrentUICulture)", $"Environment:DOTNET_CLI_UI_LANGUAGE|Environment:VSLANG|{variables}machine");
        data.Add("$([System.Globalization.CultureInfo]::CurrentCulture)", variables + "machine");

        // The disk or the registry: a probe of its kind.
        data.Add("Exists('a')", "Exists");
        data.Add("$([System.IO.File]::Exists('a'))", "Exists");
        data.Add("$([System.IO.Directory]::Exists('a'))", "Exists");
        data.Add("$([MSBuild]::GetDirectoryNameOfFileAbove('a', 'x.props'))", "Above");
        data.Add("$([MSBuild]::GetPathOfFileAbove('x.props', 'a'))", "Above");
        data.Add("$([System.IO.File]::ReadAllText('a'))", "Read");
        data.Add("$([System.IO.Directory]::GetFiles('a', '*.props'))", "Listing");
        data.Add("$([System.IO.Directory]::GetDirectories('a'))", "Listing");

        foreach (var (type, member) in new[]
        {
            ("File", "GetCreationTime"), ("File", "GetLastAccessTime"), ("File", "GetLastWriteTime"), ("File", "GetAttributes"),
            ("Directory", "GetCreationTime"), ("Directory", "GetLastAccessTime"), ("Directory", "GetLastWriteTime"),
        })
        {
            data.Add($"$([System.IO.{type}]::{member}('a'))", "Unwatched");
        }

        data.Add(@"$([MSBuild]::GetRegistryValue('HKEY_LOCAL_MACHINE\Software\A', 'V'))", "Registry");
        data.Add(@"$([MSBuild]::GetRegistryValueFromView('HKEY_LOCAL_MACHINE\Software\A', 'V', null, RegistryView.Default))", "Registry");

        // The environment: a variable by its name, or the whole.
        data.Add("$([System.Environment]::GetEnvironmentVariable('X'))", "Environment:X");
        data.Add("$([System.Environment]::GetEnvironmentVariables())", "Environment:*");
        data.Add("$([System.Environment]::ExpandEnvironmentVariables('%X%'))", "Environment:X");
        data.Add("$([MSBuild]::AreFeaturesEnabled('17.10'))", "Environment:MSBUILDDISABLEFEATURESFROMVERSION");

        // The culture: its name asked, and what it is made of read.
        data.Add("$([System.String]::Compare('a', 'b'))", culture);
        data.Add("$([System.Char]::ToLower('a'))", culture);
        data.Add("$([System.Char]::ToUpper('a'))", culture);
        data.Add("$([System.Text.RegularExpressions.Regex]::IsMatch('a', 'b'))", culture);

        foreach (var type in numbers)
        {
            data.Add($"$([{type}]::Parse('1'))", culture);
            data.Add($"$([{type}]::TryParse('1'))", culture);
            data.Add($"$([{type}]::MaxValue)", string.Empty);
        }

        foreach (var member in new[]
        {
            "ToByte", "ToSByte", "ToInt16", "ToUInt16", "ToInt32", "ToUInt32", "ToInt64", "ToUInt64", "ToSingle", "ToDouble",
            "ToDecimal", "ToDateTime", "ToString",
        })
        {
            data.Add($"$([System.Convert]::{member}('1'))", culture);
        }

        // Of its arguments alone: nothing.
        data.Add("$([System.Globalization.CultureInfo]::InvariantCulture)", string.Empty);
        data.Add("$([System.Environment]::NewLine)", string.Empty);
        data.Add("$([System.Environment]::CurrentDirectory)", string.Empty);
        data.Add("$([System.IO.Directory]::GetCurrentDirectory())", string.Empty);
        data.Add("$([System.IO.Directory]::GetParent('a'))", string.Empty);
        data.Add("$([System.Text.RegularExpressions.Regex]::Escape('a'))", string.Empty);
        data.Add("$([System.Text.RegularExpressions.Regex]::Unescape('a'))", string.Empty);
        data.Add("$([System.String]::Concat('a', 'b'))", string.Empty);
        data.Add("$([System.Math]::Max(1, 2))", string.Empty);
        data.Add("$([System.Version]::Parse('1.2'))", string.Empty);
        data.Add("$([System.Convert]::ToBase64String('a'))", string.Empty);
        data.Add("$([System.Char]::IsDigit('1'))", string.Empty);
        data.Add("$([System.Boolean]::Parse('true'))", string.Empty);

        foreach (var member in new[]
        {
            "Add", "Subtract", "Multiply", "Divide", "Modulo", "BitwiseOr", "BitwiseAnd", "BitwiseXor", "BitwiseNot", "Escape",
            "Unescape", "EnsureTrailingSlash", "NormalizePath", "NormalizeDirectory", "MakeRelative", "ValueOrDefault",
            "VersionEquals", "VersionNotEquals", "VersionGreaterThan", "VersionGreaterThanOrEquals", "VersionLessThan",
            "VersionLessThanOrEquals", "GetTargetFrameworkIdentifier", "GetTargetFrameworkVersion", "GetTargetPlatformIdentifier",
            "GetTargetPlatformVersion", "IsTargetFrameworkCompatible", "FilterTargetFrameworks", "StableStringHash",
            "SubstringByAsciiChars", "ConvertToBase64", "ConvertFromBase64", "CheckFeatureAvailability",
        })
        {
            data.Add($"$([MSBuild]::{member}('a'))", string.Empty);
        }

        foreach (var member in new[]
        {
            "Combine", "Join", "GetDirectoryName", "GetFileName", "GetFileNameWithoutExtension", "GetExtension", "ChangeExtension",
            "GetFullPath", "GetPathRoot", "HasExtension", "IsPathRooted", "IsPathFullyQualified", "GetRelativePath",
            "TrimEndingDirectorySeparator", "EndsInDirectorySeparator", "DirectorySeparatorChar", "AltDirectorySeparatorChar",
            "PathSeparator", "VolumeSeparatorChar", "GetInvalidPathChars", "GetInvalidFileNameChars",
        })
        {
            data.Add($"$([System.IO.Path]::{member}('a'))", string.Empty);
        }

        // A value's own members: the property it is called of, and the culture's name where its answer is made of it.
        foreach (var member in new[]
        {
            "Contains", "Replace", "Split", "Substring", "IndexOfAny", "LastIndexOfAny", "Trim", "TrimStart", "TrimEnd",
            "ToLowerInvariant", "ToUpperInvariant", "Length", "Chars", "get_Chars", "PadLeft", "PadRight", "Remove", "Insert",
            "Equals", "Normalize", "IsNormalized", "Major", "Minor", "Build", "Revision", "Name", "FullName",
        })
        {
            data.Add($"$(X.{member}('a'))", "X");
        }

        foreach (var member in new[] { "ToLower", "ToUpper", "StartsWith", "EndsWith", "IndexOf", "LastIndexOf", "CompareTo", "ToString" })
        {
            data.Add($"$(X.{member}('a'))", "X|" + culture);
        }

        return data;
    }

    /// <summary>
    /// A call of the machine, wherever it is written - the toolset's files or the tree's; a property's value, a condition, an
    /// import's tag as the build tool reads its attributes - is a probe of the whole value it stands in, once a file - but one
    /// the property pass makes reading a property that is not one value wherever it is read, once where it is made: the probe
    /// is made of the value each property it reads held there, else as the property pass left it - a file's own of the file
    /// it is written in - joined so a <c>|</c> or a <c>%</c> in any is read back as it is; one that reads no other property
    /// asks the pass nothing. Made of items or their metadata, which no value of the answer fills, it leaves the listing never
    /// kept, saying why.
    /// </summary>
    [Fact]
    public void ACallOfTheMachine_IsAProbeOfTheWholeValueItStandsIn_MadeOfTheAnswersValues()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        const string Sdk = "$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation($(_Platform), $(_Version.Trim()), $(_platform)))";
        const string Linux = "$([MSBuild]::IsOSPlatform('Linux'))";
        const string User = "$([System.Environment]::GetEnvironmentVariable('$(MSBuildThisFileDirectory)|x', 'User'))";
        var values = new Dictionary<string, string> { ["DirectoryBuildPropsPath"] = temp.Combine("Directory.Build.props"), ["NuGetPropsFile"] = string.Empty, ["_Platform"] = "Win|do%ws", ["_Version"] = "10.0" };
        bool Tree(string file) => file.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        var listed = Preprocessed(project, toolset, string.Empty, $"<_Sdk>{Sdk}</_Sdk><_Again Condition=\"'{Sdk}' != ''\">{Sdk}</_Again><_Tools>$([MSBuild]::GetToolsDirectory32())</_Tools><_Tools2>$([MSBuild]::GetToolsDirectory32())</_Tools2>", $"""<!--<Import Project="a.props" Condition="{Linux.Replace("'", "&apos;", StringComparison.Ordinal)} and {User} != ''" />-->""", string.Empty);
        var machine = listed.Probes.Where(probe => probe.Kind == CSharpProbeKind.Machine).ToList();

        Assert.Equal(
            [("$([MSBuild]::GetToolsDirectory32())", toolset.Combine("sdk", "Sdk.props")), ("$([MSBuild]::IsOSPlatform('windows'))", toolset.Combine("sdk", "Sdk.props")), (Sdk, project), (Sdk, project), (Sdk, project), ("$([MSBuild]::GetToolsDirectory32())", project), (Linux, project), (User, project)],
            machine.Select(probe => (probe.Path, probe.In)));
        Assert.Equal([null, null, CSharpPlace.Value, CSharpPlace.Condition, CSharpPlace.Value, null, null, null], machine.Select(probe => probe.Site?.Place));
        Assert.Equal(["_Platform", "_Version"], CSharpProbes.Inputs(machine[2]));
        Assert.Empty(CSharpPropertyPass.Finals(machine, []));
        Assert.Equal(["_Platform", "_Version"], CSharpFunctions.Inputs(Sdk));
        Assert.Equal(["Os"], CSharpFunctions.Inputs(@"$([MSBuild]::IsOSPlatform('$(Registry:HKEY_CURRENT_USER\X@$(Os))'))"));

        var (probed, _, unkept) = CSharpListingProbes.Expand(listed.Probes, values, project, Files, listed, Tree);

        Assert.Null(unkept);
        Assert.Equal(
            [
                CSharpFunctions.Machine + "$([MSBuild]::GetToolsDirectory32())",
                CSharpFunctions.Machine + "$([MSBuild]::IsOSPlatform('windows'))",
                CSharpFunctions.Machine + Sdk + "|Win%7Cdo%25ws|10.0",
                CSharpFunctions.Machine + Linux,
                CSharpFunctions.Machine + User.Replace("|", "%7C", StringComparison.Ordinal) + "|" + temp.Combine("App") + Path.DirectorySeparatorChar,
            ],
            probed.Where(each => each.StartsWith(CSharpFunctions.Machine, StringComparison.Ordinal)));

        foreach (var items in new[] { "$([System.IO.Path]::Combine(@(Other), $([MSBuild]::GetToolsDirectory32())))", "$([System.IO.Path]::Combine(%(Identity), $([MSBuild]::GetToolsDirectory32())))" })
        {
            var made = Preprocessed(project, toolset, string.Empty, string.Empty, $"""<ItemGroup><None Include="{items}" /></ItemGroup>""", string.Empty);

            Assert.Equal(
                new CSharpUnkept(CSharpUnkeptKind.Call, $"its evaluation asks the machine in '{items}': it is made of items or their metadata, which no value of the build tool's answer fills"),
                CSharpListingProbes.Expand(made.Probes, values, project, Files, made, Tree).Unkept);
        }
    }

    /// <summary>
    /// A probe the property pass makes reading a property that is not one value wherever it is read - a call of the machine,
    /// the file an import names - is captured where the build tool makes it - a property group's condition before the group, a
    /// property's condition before it in its group and its value there under its condition, a When's before its Choose where
    /// no When before it was taken, an import's condition where it stands and the rest of its tag, as the build tool reads it,
    /// under that condition - each
    /// reading the property as it stands there, but a file's own or the project's, in a copy of the preprocessed project that
    /// holds its property pass alone: its items, item definitions, tasks, extensions, targets and comments gone, its text
    /// written as XML holds it, each base the evaluation implies of where a file stands made explicit - the file's own values
    /// and the project's properties of the copy's own, defined raw, an <c>Exists</c> of a condition found from the folder the
    /// build tool finds it from, a one-argument <c>GetPathOfFileAbove</c> given its file's folder. A call that reads no other
    /// property, a look that reads none, and one an item makes, read once every property is set, are no capture.
    /// </summary>
    [Fact]
    public void ACallOfThePropertyPass_IsCapturedWhereTheBuildToolMakesIt_InACopyOfThePassAlone()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("A$(B)", "App.csproj");
        var folder = Path.GetDirectoryName(project)!;
        var noRoot = folder[Path.GetPathRoot(folder)!.Length..];
        var separator = Path.DirectorySeparatorChar;
        const string Os = "$([MSBuild]::IsOSPlatform($(Os)))";
        const string Both = "$([MSBuild]::IsOSPlatform('$(MSBuildProjectName)$(Os)'))";
        const string Own = "$([MSBuild]::IsOSPlatform($(MSBuildProjectName)))";
        const string Quoted = "$([MSBuild]::IsOSPlatform('$(Os)'))";
        var text = $$"""
            <!--
            ====
            {{project}}
            ====
            -->
            <Project>
            <PropertyGroup Condition="'$(B)' != '' and {{Os}}">
            <U Condition="{{Os}} and '&quot;&lt;&gt;&amp;&#xA;' != ''">u</U>
            <V Condition="Exists('a.props')">{{Os}}</V>
            <W>$([MSBuild]::GetPathOfFileAbove('d.props'))$(MSBuildThisFileName)</W>
            <Y>{{Both}}</Y>
            <Z>{{Own}}</Z>
            </PropertyGroup>
            <Choose>
            <When Condition="{{Os}}" />
            <When Condition="'$(B)' == ''">
            <PropertyGroup>
            <X>$(MSBuildProjectDirectory)</X>
            </PropertyGroup>
            </When>
            </Choose>
            <!--<Import Project="{{Quoted.Replace("'", "&apos;", StringComparison.Ordinal)}}.props" Condition="'$(B)' != '' and {{Os}}" />-->
            <ItemGroup>
            <None Include="{{Os}}" />
            </ItemGroup>
            <ItemDefinitionGroup>
            <None>
            <M>{{Os}}</M>
            </None>
            </ItemDefinitionGroup>
            <UsingTask TaskName="T" AssemblyFile="t.dll" />
            <ProjectExtensions>
            <E />
            </ProjectExtensions>
            <Target Name="T" />
            </Project>

            """;
        var listed = CSharpProjects.Preprocessed(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));
        var captures = CSharpPropertyPass.Captures(listed.Probes);

        Assert.Equal([CSharpPlace.Before, CSharpPlace.Condition, CSharpPlace.Value, CSharpPlace.Value, CSharpPlace.When, CSharpPlace.Imported, CSharpPlace.Imported, CSharpPlace.Before], captures.Select(capture => capture.Capture.Site.Place));
        Assert.Equal([Os, Os, Os, Both, Os, Quoted + ".props", Quoted, Os], captures.Select(capture => listed.Probes[capture.Probe].Path));
        Assert.All(captures, capture => Assert.Equal(["Os"], capture.Capture.Inputs));
        Assert.Equal([(Own, (CSharpSite?)null), (Os, null)], listed.Probes.Where(probe => probe.Kind == CSharpProbeKind.Machine && probe.Site is null).Select(probe => (probe.Path, probe.Site)));

        var (copy, asked) = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), project, [.. captures.Select(capture => capture.Capture)]);
        var exists = $"('$(_DssHarnessExists0.Trim())' != '' and Exists('$([System.IO.Path]::Combine({MSBuildArguments.Argued(folder)}, $(_DssHarnessExists0.Trim())))'))";

        Assert.Equal(
            $$"""

            <Project><PropertyGroup>
            <_DssHarnessProject_MSBuildProjectDirectory>{{Raw(folder)}}</_DssHarnessProject_MSBuildProjectDirectory>
            <_DssHarnessProject_MSBuildProjectDirectoryNoRoot>{{Raw(noRoot)}}</_DssHarnessProject_MSBuildProjectDirectoryNoRoot>
            <_DssHarnessProject_MSBuildProjectFile>App.csproj</_DssHarnessProject_MSBuildProjectFile>
            <_DssHarnessProject_MSBuildProjectExtension>.csproj</_DssHarnessProject_MSBuildProjectExtension>
            <_DssHarnessProject_MSBuildProjectFullPath>{{Raw(project)}}</_DssHarnessProject_MSBuildProjectFullPath>
            <_DssHarnessProject_MSBuildProjectName>App</_DssHarnessProject_MSBuildProjectName>
            <_DssHarnessThis0_MSBuildThisFile>App.csproj</_DssHarnessThis0_MSBuildThisFile>
            <_DssHarnessThis0_MSBuildThisFileName>App</_DssHarnessThis0_MSBuildThisFileName>
            <_DssHarnessThis0_MSBuildThisFileFullPath>{{Raw(project)}}</_DssHarnessThis0_MSBuildThisFileFullPath>
            <_DssHarnessThis0_MSBuildThisFileExtension>.csproj</_DssHarnessThis0_MSBuildThisFileExtension>
            <_DssHarnessThis0_MSBuildThisFileDirectory>{{Raw(folder + separator)}}</_DssHarnessThis0_MSBuildThisFileDirectory>
            <_DssHarnessThis0_MSBuildThisFileDirectoryNoRoot>{{Raw(noRoot + separator)}}</_DssHarnessThis0_MSBuildThisFileDirectoryNoRoot>
            </PropertyGroup>

            <PropertyGroup>
            <_DssHarnessAt0>.</_DssHarnessAt0>
            <_DssHarnessAt0_0>$(Os)</_DssHarnessAt0_0>
            </PropertyGroup>
            <PropertyGroup Condition="'$(B)' != '' and {{Os}}">
            <_DssHarnessAt1>.</_DssHarnessAt1>
            <_DssHarnessAt1_0>$(Os)</_DssHarnessAt1_0>
            <U Condition="{{Os}} and '&quot;&lt;&gt;&amp;&#xA;' != ''">u</U>
            <_DssHarnessExists0>a.props</_DssHarnessExists0>
            <_DssHarnessHeld0 Condition="{{Attribute(exists)}}">.</_DssHarnessHeld0>
            <_DssHarnessAt2 Condition="'$(_DssHarnessHeld0)' == '.'">.</_DssHarnessAt2>
            <_DssHarnessAt2_0>$(Os)</_DssHarnessAt2_0>
            <V Condition="{{Attribute(exists)}}">{{Os}}</V>
            <W>$([MSBuild]::GetPathOfFileAbove('d.props', {{Text(MSBuildArguments.Argued(folder))}}))$(_DssHarnessThis0_MSBuildThisFileName)</W>
            <_DssHarnessAt3>.</_DssHarnessAt3>
            <_DssHarnessAt3_0>$(Os)</_DssHarnessAt3_0>
            <Y>$([MSBuild]::IsOSPlatform('$(_DssHarnessProject_MSBuildProjectName)$(Os)'))</Y>
            <Z>$([MSBuild]::IsOSPlatform($(_DssHarnessProject_MSBuildProjectName)))</Z>
            </PropertyGroup>
            <PropertyGroup>
            <_DssHarnessAt4 Condition="'$(_DssHarnessChose0)' != '.'">.</_DssHarnessAt4>
            <_DssHarnessAt4_0>$(Os)</_DssHarnessAt4_0>
            <_DssHarnessChose0 Condition="'$(_DssHarnessChose0)' != '.' and ({{Os}})">.</_DssHarnessChose0>
            <_DssHarnessChose0 Condition="'$(_DssHarnessChose0)' != '.' and ('$(B)' == '')">.</_DssHarnessChose0>
            </PropertyGroup>
            <Choose>
            <When Condition="{{Os}}"/>
            <When Condition="'$(B)' == ''">
            <PropertyGroup>
            <X>$(_DssHarnessProject_MSBuildProjectDirectory)</X>
            </PropertyGroup>
            </When>
            </Choose>
            <PropertyGroup>
            <_DssHarnessHeld1 Condition="'$(B)' != '' and {{Os}}">.</_DssHarnessHeld1>
            <_DssHarnessAt5 Condition="'$(_DssHarnessHeld1)' == '.'">.</_DssHarnessAt5>
            <_DssHarnessAt5_0>$(Os)</_DssHarnessAt5_0>
            <_DssHarnessAt6 Condition="'$(_DssHarnessHeld1)' == '.'">.</_DssHarnessAt6>
            <_DssHarnessAt6_0>$(Os)</_DssHarnessAt6_0>
            <_DssHarnessAt7>.</_DssHarnessAt7>
            <_DssHarnessAt7_0>$(Os)</_DssHarnessAt7_0>
            </PropertyGroup>






            </Project>

            """,
            copy);
        Assert.Equal([.. Enumerable.Range(0, 8).SelectMany(index => new[] { $"_DssHarnessAt{index}", $"_DssHarnessAt{index}_0" })], asked);

        // A value as the copy defines it raw: each $ escaped so it is not read as a property's, then as XML holds it.
        static string Raw(string value) => Text(value.Replace("$", "%24", StringComparison.Ordinal));

        // A text as XML holds it in an element.
        static string Text(string value) => value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

        // A text as XML holds it in an attribute.
        static string Attribute(string value) => Text(value).Replace("\"", "&quot;", StringComparison.Ordinal);
    }

    /// <summary>
    /// An <c>Exists</c> of a condition the property pass reads is found, in the copy of the pass, from the folder the build tool
    /// finds it from, its argument a property of the copy's own set where the condition stands: what it names - the text its
    /// quote holds, past the quotes of a function called in it, blanks and all, fixed as the build tool fixes a path - as the
    /// build tool's condition reader finds a call: its name, its case ignored, outside quoted text, outside a
    /// <c>$(...)</c>, and not the end of another name.
    /// </summary>
    [Theory]
    [InlineData("Exists('a.props')", "a.props")]
    [InlineData("exists('$([MSBuild]::NormalizePath('$(A)', 'b'))')", "$([MSBuild]::NormalizePath('$(A)', 'b'))")]
    [InlineData("!Exists ( $(X) ) and Exists(' c\\d ')", "$(X)| c\\d ")]
    [InlineData("'Exists(a)' == '$(Exists)' and $(X.Contains('Exists(b)')) or NotExists('x') or Exists('y')", "y")]
    [InlineData("$([System.IO.File]::Exists('z')) and Exists('y')", "y")]
    [InlineData("'$(Foo' != '' and Exists('b.props')", "b.props")]
    public void AnExistsOfAConditionThePassReads_IsFoundFromItsBase_ItsArgumentWhatItNames(string condition, string named)
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var text = $"<!--\n====\n{project}\n====\n-->\n<Project>\n<PropertyGroup>\n<P Condition=\"{condition}\">p</P>\n</PropertyGroup>\n</Project>\n";

        var (copy, _) = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), project, []);

        Assert.Equal(named.Replace('\\', Path.DirectorySeparatorChar), string.Join('|', System.Text.RegularExpressions.Regex.Matches(copy, "<_DssHarnessExists[0-9]+>(.*?)</").Select(match => match.Groups[1].Value)));
    }

    /// <summary>
    /// What the property pass finds from a folder is found, in the copy of the pass, from the folder the build tool finds it
    /// from: an <c>Exists</c> of a property group's condition and of an import group's from the folder of the file it is
    /// written in, of a property's and a <c>When</c>'s from the project's; a <c>GetPathOfFileAbove</c> given one argument from
    /// the folder of its element's file - blanks around its name or not, its type's letter case ignored, but its name in
    /// that case alone, as the build tool gives it the folder; one inside another's argument too, quoted or not - one given
    /// two as it is; the folder written with no mark around it, each character the expander reads as more than text escaped,
    /// so the quoted argument it stands in keeps its quoting; one the expander never calls as it is - in text outside every
    /// <c>$(</c>, in a <c>$(</c> never closed or after one, which leaves the rest text - left as it stands, but one whose
    /// <c>$(</c> has blanks before its type, which the expander trims; and a file's own value of the file it is read in.
    /// </summary>
    [Fact]
    public void WhatThePassFindsFromAFolder_IsFoundInTheCopyFromTheOneTheBuildToolFindsItFrom()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var other = temp.Combine("Other", "o.props");
        var app = MSBuildArguments.Argued(Path.GetDirectoryName(project)!);
        var there = Path.GetDirectoryName(other)!;
        var text = $"""
            <!--
            ====
            {project}
            ====
            -->
            <Project>
            <!--
            ====
            <Import Project="../Other/o.props">

            {other}
            ====
            -->
            <PropertyGroup Condition="Exists('g')">
            <P Condition="Exists('p')">$(MSBuildThisFileDirectory)$([MSBuild]::GetPathOfFileAbove('a'))$([MSBuild]::GetPathOfFileAbove('b', 'c'))</P>
            <Q>$([MSBuild]:: GetPathOfFileAbove ('d'))$([msbuild]::GetPathOfFileAbove('e'))$([MSBuild]::getPathOfFileAbove('f'))$([MSBuild]::GetPathOfFileAbove($([MSBuild]::GetPathOfFileAbove(g))))</Q>
            <R>$([System.String]::Copy('$([MSBuild]::GetPathOfFileAbove("h"))'))[MSBuild]::GetPathOfFileAbove('j')$( [MSBuild]::GetPathOfFileAbove(k))$([MSBuild]::GetPathOfFileAbove('l')$([MSBuild]::GetPathOfFileAbove(m))</R>
            </PropertyGroup>
            <Choose>
            <When Condition="Exists('w')" />
            </Choose>
            <!--<ImportGroup Condition="Exists('i')">-->
            <!--</ImportGroup>-->
            <!--
            ====
            </Import>

            {project}
            ====
            -->
            </Project>

            """;

        var (copy, _) = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), project, []);

        Assert.Equal([MSBuildArguments.Argued(there), app, app, app, MSBuildArguments.Argued(there)], System.Text.RegularExpressions.Regex.Matches(copy, @"Combine\(([^,]*),").Select(match => match.Groups[1].Value));
        Assert.Contains($"<P Condition=\"('$(_DssHarnessExists1.Trim())' != '' and Exists('$([System.IO.Path]::Combine({app}, $(_DssHarnessExists1.Trim())))'))\">$(_DssHarnessThis0_MSBuildThisFileDirectory)$([MSBuild]::GetPathOfFileAbove('a', {MSBuildArguments.Argued(there)}))$([MSBuild]::GetPathOfFileAbove('b', 'c'))</P>", copy, StringComparison.Ordinal);
        Assert.Contains($"<_DssHarnessThis0_MSBuildThisFileDirectory>{there}{Path.DirectorySeparatorChar}</_DssHarnessThis0_MSBuildThisFileDirectory>", copy, StringComparison.Ordinal);
        Assert.Contains($"<Q>$([MSBuild]:: GetPathOfFileAbove ('d', {MSBuildArguments.Argued(there)}))$([msbuild]::GetPathOfFileAbove('e', {MSBuildArguments.Argued(there)}))$([MSBuild]::getPathOfFileAbove('f'))$([MSBuild]::GetPathOfFileAbove($([MSBuild]::GetPathOfFileAbove(g, {MSBuildArguments.Argued(there)})), {MSBuildArguments.Argued(there)}))</Q>", copy, StringComparison.Ordinal);
        Assert.Contains($"<R>$([System.String]::Copy('$([MSBuild]::GetPathOfFileAbove(\"h\", {MSBuildArguments.Argued(there)}))'))[MSBuild]::GetPathOfFileAbove('j')$( [MSBuild]::GetPathOfFileAbove(k, {MSBuildArguments.Argued(there)}))$([MSBuild]::GetPathOfFileAbove('l')$([MSBuild]::GetPathOfFileAbove(m))</R>", copy, StringComparison.Ordinal);
    }

    /// <summary>
    /// A folder written as an argument with no mark around it reads back as it is - each character the expander reads as
    /// more than text escaped, a comma and each mark too, and the bare word <c>null</c> its first letter - so the one walk
    /// of the text reads no parenthesis, mark or comma in it, wherever it stands.
    /// </summary>
    [Theory]
    [InlineData("C:\\a b\\x", "C:\\a%20b\\x")]
    [InlineData("/r/a,b'c\"d`e(f)$g@h%i;j", "/r/a%2Cb%27c%22d%60e%28f%29%24g%40h%25i%3Bj")]
    [InlineData("null", "%6Eull")]
    [InlineData("nulls", "nulls")]
    public void AFolderWrittenAsAnArgument_ReadsBackAsItIs(string folder, string written)
    {
        Assert.Equal(written, MSBuildArguments.Argued(folder));
        Assert.Equal(folder, MSBuildArguments.Unescaped(written));
        Assert.Equal([folder], MSBuildArguments.Each($"{written})", 0).Arguments!.Select(argument => MSBuildArguments.Unescaped(argument!)));
    }

    /// <summary>
    /// Each <c>GetPathOfFileAbove</c> given one argument is given its file's folder in work linear in the value, however deep
    /// the calls nest each inside another's argument: the value read once, by one walk, each folder written where its call
    /// closes.
    /// </summary>
    [Fact]
    public void AGetPathOfFileAboveGivenItsFolder_IsGivenItInWorkLinearInTheValue_HoweverDeepTheCallsNest()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var given = $", {MSBuildArguments.Argued(Path.GetDirectoryName(project)!)})";
        var copied = string.Empty;
        var expected = 0;

        LinearWork.Holds(
            size =>
            {
                var value = string.Concat(Enumerable.Repeat("$([MSBuild]::GetPathOfFileAbove(", size)) + "x" + string.Concat(Enumerable.Repeat("))", size));
                var text = $"<!--\n====\n{project}\n====\n-->\n<Project>\n<PropertyGroup>\n<P>{value}</P>\n</PropertyGroup>\n</Project>\n";
                return () =>
                {
                    copied = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), project, []).Text;
                    expected = size;
                };
            },
            10,
            "giving each GetPathOfFileAbove its folder");

        Assert.Equal(expected, copied.Split(given).Length - 1);
    }

    /// <summary>
    /// An import in an import group the preprocessor writes as comments is read where the group's condition holds: a call of
    /// the machine its condition makes captured under the group's, the file it names and a call the rest of its tag makes
    /// under its own too, and those of one after the group closes under none, its tag read as the build tool reads its
    /// attributes - each condition told once, where a group opens or an import a capture stands at.
    /// </summary>
    [Fact]
    public void AnImportInAnImportGroup_IsCapturedWhereTheGroupsConditionHolds_TheRestOfItsTagWhereItsOwnDoesToo()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        const string Os = "$([MSBuild]::IsOSPlatform($(Os)))";
        const string Oc = "$([MSBuild]::IsOSPlatform($(Oc)))";
        const string Quoted = "$([MSBuild]::IsOSPlatform('$(Os)'))";
        var text = $"""
            <!--
            ====
            {project}
            ====
            -->
            <Project>
            <!--<ImportGroup Condition="'$(G)' != ''">-->
            <!--<Import Project="{Os}.props" Condition="'$(C)' != '' and {Oc}" />-->
            <!--<Import Project="x.props" Condition="'$(D)' != ''" />-->
            <!--</ImportGroup>-->
            <!--<Import Project="{Quoted.Replace("'", "&apos;", StringComparison.Ordinal)}.props" />-->
            </Project>

            """;
        var listed = CSharpProjects.Preprocessed(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));
        var captures = CSharpPropertyPass.Captures(listed.Probes);

        Assert.Equal(
            [(CSharpPlace.Imported, Os + ".props"), (CSharpPlace.Imported, Os), (CSharpPlace.Before, Oc), (CSharpPlace.Imported, Quoted + ".props"), (CSharpPlace.Imported, Quoted)],
            captures.Select(capture => (capture.Capture.Site.Place, listed.Probes[capture.Probe].Path)));

        var (copy, _) = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), project, [.. captures.Select(capture => capture.Capture)]);

        Assert.Contains("\n<PropertyGroup>\n<_DssHarnessHeld0 Condition=\"'$(G)' != ''\">.</_DssHarnessHeld0>\n</PropertyGroup>\n", copy, StringComparison.Ordinal);
        Assert.Contains(
            $"\n<PropertyGroup>\n<_DssHarnessHeld1 Condition=\"'$(_DssHarnessHeld0)' == '.' and ('$(C)' != '' and {Oc})\">.</_DssHarnessHeld1>\n<_DssHarnessAt0 Condition=\"'$(_DssHarnessHeld1)' == '.'\">.</_DssHarnessAt0>\n<_DssHarnessAt0_0>$(Os)</_DssHarnessAt0_0>\n<_DssHarnessAt1 Condition=\"'$(_DssHarnessHeld1)' == '.'\">.</_DssHarnessAt1>\n<_DssHarnessAt1_0>$(Os)</_DssHarnessAt1_0>\n<_DssHarnessAt2 Condition=\"'$(_DssHarnessHeld0)' == '.'\">.</_DssHarnessAt2>\n<_DssHarnessAt2_0>$(Oc)</_DssHarnessAt2_0>\n</PropertyGroup>\n",
            copy,
            StringComparison.Ordinal);
        Assert.Contains("\n<PropertyGroup>\n<_DssHarnessAt3>.</_DssHarnessAt3>\n<_DssHarnessAt3_0>$(Os)</_DssHarnessAt3_0>\n<_DssHarnessAt4>.</_DssHarnessAt4>\n<_DssHarnessAt4_0>$(Os)</_DssHarnessAt4_0>\n</PropertyGroup>\n", copy, StringComparison.Ordinal);
        Assert.DoesNotContain("$(D)", copy, StringComparison.Ordinal);
        Assert.Equal(5, System.Text.RegularExpressions.Regex.Count(copy, "<_DssHarnessAt[0-9]+[ >]"));
    }

    /// <summary>
    /// The copy of the property pass is made in work linear in the preprocessed project's text and the probes it captures: a
    /// property group, a property under its condition, a When and an import's tag each making a call of their own, and the
    /// import the file it names.
    /// </summary>
    [Fact]
    public void TheCopyOfThePropertyPass_IsMadeInWorkLinearInTheTextAndTheCaptures()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var copied = string.Empty;

        LinearWork.Holds(
            size =>
            {
                var blocks = string.Concat(Enumerable.Range(0, size).Select(at => $"<PropertyGroup Condition=\"Exists('g{at}')\"><V{at} Condition=\"'$(B)' == ''\">$([MSBuild]::IsOSPlatform($(Os{at})))$(MSBuildThisFileDirectory)</V{at}></PropertyGroup>\n<Choose><When Condition=\"$([MSBuild]::IsOSPlatform($(W{at})))\" /></Choose>\n<!--<Import Project=\"$([MSBuild]::IsOSPlatform($(I{at}))).props\" Condition=\"Exists('i{at}')\" />-->\n"));
                var text = $"<!--\n====\n{project}\n====\n-->\n<Project>\n{blocks}</Project>\n";
                var captures = CSharpPropertyPass.Captures(CSharpProjects.Preprocessed(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))).Probes);
                return () => copied = CSharpPropertyPass.Copy(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), project, [.. captures.Select(capture => capture.Capture)]).Text;
            },
            10,
            "copying the property pass");

        Assert.Equal(120, System.Text.RegularExpressions.Regex.Count(copied, "<_DssHarnessAt[0-9]+ Condition="));
    }

    /// <summary>
    /// An answer of the machine is kept only of a call whose movers are known: one call of those, given texts and properties, and at most the
    /// name read of its answer. Any other is asked each time.
    /// </summary>
    [Theory]
    [InlineData("$([MSBuild]::IsOSPlatform('windows'))", "Sdk")]
    [InlineData("$([MSBuild]::IsOsPlatform(`Windows`))", "Sdk")]
    [InlineData("$([MSBuild]::GetToolsDirectory32())", "Sdk")]
    [InlineData("$([System.OperatingSystem]::IsLinux())", "Sdk")]
    [InlineData("$([System.Globalization.CultureInfo]::CurrentUICulture.Name)", "Culture")]
    [InlineData("$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation($(Id), $(Ver)))", "PlatformSdks")]
    [InlineData("$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPathToDotNetFramework('4.8'))", null)]
    [InlineData("$([MSBuild]::GetVsInstallRoot())", null)]
    [InlineData("$([System.Environment]::ProcessorCount)", null)]
    [InlineData("$([System.Environment]::GetFolderPath(SpecialFolder.UserProfile))", null)]
    [InlineData("$([System.Environment]::GetEnvironmentVariable('X', 'User'))", null)]
    [InlineData("$([MSBuild]::IsOSPlatform($([System.Environment]::MachineName)))", null)]
    [InlineData("$([MSBuild]::IsOSPlatform('a').ToString())", null)]
    [InlineData("$([MSBuild]::IsOSPlatform('a')", null)]
    [InlineData("a$([MSBuild]::IsOSPlatform('a'))", null)]
    public void AnAnswerOfTheMachine_IsKeptOnlyWhereWhatMovesItIsKnown(string value, string? moves)
        => Assert.Equal(moves, CSharpFunctions.MovedBy(value)?.ToString());

    /// <summary>
    /// What an answer of the machine stands on is the same while nothing of it moved, and another once any one thing did: the SDK
    /// chosen, the SDK's folder, the dotnet beside it, an environment variable; for the platform SDKs what stands in their folders and what
    /// the registry names; for the culture what the system keeps of it - and none, so the answer is asked, where any of it cannot be told.
    /// </summary>
    /// <param name="moved">What moves.</param>
    /// <param name="of">The answers it moves: every one, or those of one kind.</param>
    [Theory]
    [InlineData("nothing", "")]
    [InlineData("the SDK chosen", "Sdk Culture PlatformSdks")]
    [InlineData("the SDK's files", "Sdk Culture PlatformSdks")]
    [InlineData("the dotnet that starts it", "Sdk Culture PlatformSdks")]
    [InlineData("an SDK beside it", "Sdk Culture PlatformSdks")]
    [InlineData("a runtime beside it", "Sdk Culture PlatformSdks")]
    [InlineData("a variable", "Sdk Culture PlatformSdks")]
    [InlineData("a platform SDK installed", "PlatformSdks")]
    [InlineData("a platform installed in the one the registry names", "PlatformSdks")]
    [InlineData("what the registry names", "PlatformSdks")]
    [InlineData("the user's culture", "Culture")]
    [InlineData("the user's language", "Culture")]
    [InlineData("the registry unread", "Culture PlatformSdks")]
    [InlineData("a link among the platform SDKs", "PlatformSdks")]
    [InlineData("a variable naming where platform SDKs are", "Sdk Culture PlatformSdks")]
    [InlineData("the SDK untold", "Sdk Culture PlatformSdks")]
    public async Task WhatAnAnswerOfTheMachineStandsOn_IsAnotherOnceAnyOfItMoves(string moved, string of)
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        const string Sdks = @"SOFTWARE\Microsoft\Microsoft SDKs";
        var token = TestContext.Current.CancellationToken;
        var kits = Directory.CreateDirectory(temp.Combine("kits", "Platforms", "UAP", "10.0.1")).Parent!.Parent!.Parent!.FullName;
        var roots = Directory.CreateDirectory(temp.Combine("sdks", "Windows", "v10.0")).Parent!.Parent!.FullName;
        var sdk = Directory.CreateDirectory(temp.Combine("dotnet", "sdk", "10.0.1")).FullName;
        var other = Directory.CreateDirectory(temp.Combine("elsewhere", "sdk", "10.0.2")).FullName;
        var dotnet = temp.Combine("dotnet", "dotnet.exe");
        Directory.CreateDirectory(temp.Combine("dotnet", "shared", "Microsoft.NETCore.App", "10.0.1"));
        File.WriteAllText(dotnet, "one");
        File.WriteAllText(Path.Combine(sdk, "MSBuild.dll"), "one");
        runner.LocatedAs = command => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, dotnet);
        runner.Variables["ROW"] = "one";
        string? chosen = sdk;
        var registry = new Dictionary<string, IReadOnlyList<(string Place, string Name, string Text)>?>(StringComparer.Ordinal)
        {
            [Sdks] = [("a", "InstallationFolder", kits)],
            [@"Control Panel\International"] = [("a", "LocaleName", "en-US")],
            [@"Control Panel\Desktop"] = [("a", "PreferredUILanguages", "en-US"), ("a", "Wallpaper", "one")],
        };
        var projects = new CSharpProjects(runner, Files, TestHost.System, [])
        {
            PlatformSdkRoots = [roots],
            RegistryBelow = key => registry.TryGetValue(key, out var held) ? held : [],
        };
        projects.AskThrough("program", (_, _) => Task.FromResult<(string? Folder, string? Why)>((chosen, null)));
        var before = await StandsAsync();
        Assert.All(before.Values, Assert.NotNull);

        switch (moved)
        {
            case "nothing":
                registry[@"Control Panel\Desktop"] = [("a", "PreferredUILanguages", "en-US"), ("a", "Wallpaper", "two")];
                break;
            case "the SDK chosen":
                chosen = other;
                break;
            case "the SDK's files":
                File.WriteAllText(Path.Combine(sdk, "MSBuild.dll"), "another");
                break;
            case "the dotnet that starts it":
                File.WriteAllText(dotnet, "another");
                break;
            case "an SDK beside it":
                Directory.CreateDirectory(temp.Combine("dotnet", "sdk-manifests"));
                break;
            case "a runtime beside it":
                Directory.CreateDirectory(temp.Combine("dotnet", "shared", "Microsoft.NETCore.App", "10.0.2"));
                break;
            case "a variable":
                runner.Variables["ROW"] = "two";
                break;
            case "a platform SDK installed":
                File.WriteAllText(Path.Combine(roots, "Windows", "v10.0", "SDKManifest.xml"), "<FileList />");
                break;
            case "a platform installed in the one the registry names":
                File.WriteAllText(Path.Combine(kits, "Platforms", "UAP", "10.0.1", "Platform.xml"), "<ApplicationPlatform />");
                break;
            case "what the registry names":
                registry[Sdks] = [("a", "InstallationFolder", temp.Combine("gone"))];
                break;
            case "the user's culture":
                registry[@"Control Panel\International"] = [("a", "LocaleName", "de-DE")];
                break;
            case "the user's language":
                registry[@"Control Panel\Desktop"] = [("a", "PreferredUILanguages", "de-DE"), ("a", "Wallpaper", "one")];
                break;
            case "the registry unread":
                registry[Sdks] = null;
                registry[@"Control Panel\International"] = null;
                break;
            case "a link among the platform SDKs":
                TestLinks.DirectoryLink(Path.Combine(roots, "Linked"), other);
                break;
            case "a variable naming where platform SDKs are":
                runner.Variables["MSBUILDSDKREFERENCEDIRECTORY"] = other;
                break;
            case "the SDK untold":
                chosen = null;
                break;
        }

        var after = await StandsAsync();

        Assert.Equal(of.Split(' ', StringSplitOptions.RemoveEmptyEntries), before.Keys.Where(kind => before[kind] != after[kind]).Select(kind => kind.ToString()));
        Assert.Equal(
            moved switch { "the registry unread" => 2, "a link among the platform SDKs" or "a variable naming where platform SDKs are" => 1, "the SDK untold" => 3, _ => 0 },
            after.Values.Count(stands => stands is null));

        async Task<SortedDictionary<CSharpMovedBy, string?>> StandsAsync()
        {
            var stands = new SortedDictionary<CSharpMovedBy, string?>();

            foreach (var kind in Enum.GetValues<CSharpMovedBy>())
            {
                stands[kind] = await projects.StandsOnAsync(temp.Path, kind, token);
            }

            return stands;
        }
    }

    /// <summary>
    /// What the machine answers of each call asked is the build tool's evaluation of one plain project, started from a folder
    /// of the toolset: each property a call reads one of the project's own, holding the value it was made of written so the
    /// build tool reads it back as it is, read in its stead - a member called on it or not, its case ignored - and each call
    /// the value of a property of its own, asked by a response file with the project's path beside, so its answer is JSON
    /// however few are asked; both files gone after. A call that throws is its own answer, what the build tool said at its line
    /// past its place and its code, its properties named as the call reads them; where the build tool fails at no value's
    /// line, what it said is why of a call asked alone; where its answer gives no value of one, that is that call's why.
    /// </summary>
    [Fact]
    public async Task WhatTheMachineAnswers_IsOnePlainProjectsEvaluation_EachCallAPropertyOfItsOwn()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var folder = Directory.CreateDirectory(temp.Combine("App")).FullName;
        var file = temp.Combine("graph", "machine", "toolset.proj");
        const string Sdk = "$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation($(Id), $(Ver), $(id)))";
        const string Windows = "$([MSBuild]::IsOSPlatform('windows'))";
        string[] asked = [CSharpFunctions.Machine + CSharpProbes.Join([Sdk, "Win dows;%x|y", "10.0 <&>"]), CSharpFunctions.Machine + Windows];
        runner.Machine["$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation(Win dows;%x|y, 10.0 <&>, Win dows;%x|y))"] = "sdk";
        runner.Machine[Windows] = "True";
        var projects = new CSharpProjects(runner, Files, TestHost.System, []);

        var answers = await projects.MachineAsync(folder, file, asked, TestContext.Current.CancellationToken);

        Assert.Equal(2, answers.Count);
        Assert.Equal(("sdk", null), answers[asked[0]]);
        Assert.Equal(("True", null), answers[asked[1]]);
        var started = Assert.Single(runner.Started);
        Assert.Equal(folder, started.WorkingDirectory);
        Assert.Equal(["msbuild", file, "-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse"], started.Arguments.Take(6));
        Assert.Equal(
            (
                """
                <Project>
                  <PropertyGroup>
                    <_DssHarnessMachine0_0>Win%20dows%3B%25x|y</_DssHarnessMachine0_0>
                    <_DssHarnessMachine0_1>10.0%20&lt;&amp;&gt;</_DssHarnessMachine0_1>
                    <_DssHarnessMachine0>$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation($(_DssHarnessMachine0_0), $(_DssHarnessMachine0_1), $(_DssHarnessMachine0_0)))</_DssHarnessMachine0>
                    <_DssHarnessMachine1>$([MSBuild]::IsOSPlatform(&apos;windows&apos;))</_DssHarnessMachine1>
                  </PropertyGroup>
                </Project>

                """,
                folder),
            Assert.Single(runner.Machined));
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(started.Arguments[6][1..]));

        var one = await projects.MachineAsync(folder, file, [asked[1]], TestContext.Current.CancellationToken);

        Assert.Equal([(asked[1], ((string?)"True", (string?)null))], one.Select(answer => (answer.Key, answer.Value)));

        string[] throwing = [CSharpFunctions.Machine + CSharpProbes.Join(["$([MSBuild]::IsOSPlatform($(Os.Trim())))", "linux"])];
        var thrown = await projects.MachineAsync(folder, file, throwing, TestContext.Current.CancellationToken);

        Assert.Equal([(throwing[0], ((string?)"throws: The expression \"$([MSBuild]::IsOSPlatform($(Os.Trim())))\" cannot be evaluated.", (string?)null))], thrown.Select(answer => (answer.Key, answer.Value)));
        Assert.Contains("    <_DssHarnessMachine0>$([MSBuild]::IsOSPlatform($(_DssHarnessMachine0_0.Trim())))</_DssHarnessMachine0>\n", runner.Machined[2].Text, StringComparison.Ordinal);
        Assert.Equal(3, runner.Machined.Count);

        runner.Fail(file, MsbuildStep.Machine, $"{file}(1,2): error MSB4025: The project file could not be loaded.");

        var failed = await projects.MachineAsync(folder, file, [asked[1]], TestContext.Current.CancellationToken);

        Assert.Equal([(asked[1], ((string?)null, (string?)$"{file}(1,2): error MSB4025: The project file could not be loaded."))], failed.Select(answer => (answer.Key, answer.Value)));

        runner.Answer(file, MsbuildStep.Machine, new ProcessResult(0, "{\"Properties\":{\"MSBuildProjectFullPath\":\"x.proj\"}}", string.Empty, TimeSpan.Zero, TimedOut: false));

        var missing = await projects.MachineAsync(folder, file, [asked[1]], TestContext.Current.CancellationToken);

        Assert.Equal([(asked[1], ((string?)null, (string?)$"its answer gives no value of '{Windows}'"))], missing.Select(answer => (answer.Key, answer.Value)));
    }

    /// <summary>
    /// The culture the build tool runs in is answered by the build tool's own evaluation of the plain project, beside a call
    /// of the machine any evaluation makes: asked by <c>CultureInfo.CurrentCulture</c>, which an evaluation calls only told
    /// to call any function a property names - else it fails the whole project (MSB4185, at no value's line), and only the
    /// calls asked again alone beside it are answered.
    /// </summary>
    [Fact]
    public async Task TheCulture_IsAnsweredByTheBuildToolsEvaluation_BesideACallOfTheMachine()
    {
        var machine = new HarnessFactory().ProcessRunner;
        BuildTools.Need(machine, "the build tool's evaluation of the machine's calls", CSharpProjects.Dotnet);

        using var temp = new TempDirectory();
        var folder = Directory.CreateDirectory(temp.Combine("App")).FullName;
        const string Windows = "$([MSBuild]::IsOSPlatform('windows'))";
        string[] asked = [CSharpFunctions.Machine + CSharpFunctions.Culture, CSharpFunctions.Machine + Windows];

        var answers = await new CSharpProjects(machine, Files, TestHost.System, CSharpTrees.RowEnvironment()).MachineAsync(folder, temp.Combine("graph", "machine", "toolset.proj"), asked, TestContext.Current.CancellationToken);

        Assert.Equal(((string?)null, (string?)null), (answers[asked[0]].Why, answers[asked[1]].Why));
        Assert.Matches("^(?:[a-z]{2,3}(?:-[A-Za-z0-9]+)*)?$", answers[asked[0]].Answer!);
        Assert.Equal(OperatingSystem.IsWindows().ToString(), answers[asked[1]].Answer);
    }

    /// <summary>
    /// Of many calls of the machine asked, each that throws is its own answer, found by the line the build tool fails at - a
    /// value spanning lines among them - and the project is evaluated again without it, each other keeping its number and
    /// its line moving: a run more than the calls that throw, each other answered, each run's project holding what is left.
    /// </summary>
    [Fact]
    public async Task CallsOfTheMachineThatThrow_AreEachTheirOwnAnswer_InARunMoreThanThey()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var folder = Directory.CreateDirectory(temp.Combine("App")).FullName;
        var file = temp.Combine("graph", "machine", "toolset.proj");
        string[] calls = ["$([MSBuild]::IsOSPlatform('a'))", "$([MSBuild]::IsOSPlatform($(P)))", "$([MSBuild]::IsOSPlatform('c\nd'))", "$([MSBuild]::IsOSPlatform($(Q)))", "$([MSBuild]::IsOSPlatform('e'))"];
        string[] asked = [CSharpFunctions.Machine + CSharpProbes.Join([calls[0]]), CSharpFunctions.Machine + CSharpProbes.Join([calls[1], "p"]), CSharpFunctions.Machine + CSharpProbes.Join([calls[2]]), CSharpFunctions.Machine + CSharpProbes.Join([calls[3], "q"]), CSharpFunctions.Machine + CSharpProbes.Join([calls[4]])];
        runner.Machine[calls[0]] = "A";
        runner.Machine[calls[2]] = "CD";
        runner.Machine[calls[4]] = "E";
        var projects = new CSharpProjects(runner, Files, TestHost.System, []);

        var answers = await projects.MachineAsync(folder, file, asked, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["A", "throws: The expression \"$([MSBuild]::IsOSPlatform(p))\" cannot be evaluated.", "CD", "throws: The expression \"$([MSBuild]::IsOSPlatform(q))\" cannot be evaluated.", "E"],
            asked.Select(call => answers[call].Answer));
        Assert.All(answers.Values, answer => Assert.Null(answer.Why));
        Assert.Equal(3, runner.Machined.Count);
        Assert.Equal(
            [
                ["_DssHarnessMachine0", "_DssHarnessMachine1_0", "_DssHarnessMachine1", "_DssHarnessMachine2", "_DssHarnessMachine3_0", "_DssHarnessMachine3", "_DssHarnessMachine4"],
                ["_DssHarnessMachine0", "_DssHarnessMachine2", "_DssHarnessMachine3_0", "_DssHarnessMachine3", "_DssHarnessMachine4"],
                ["_DssHarnessMachine0", "_DssHarnessMachine2", "_DssHarnessMachine4"],
            ],
            runner.Machined.Select(made => System.Xml.Linq.XDocument.Parse(made.Text).Root!.Element("PropertyGroup")!.Elements().Select(element => element.Name.LocalName).ToArray()));
    }

    /// <summary>
    /// Each call of the machine is answered on its own: where one calls a function the build tool will not call for a property
    /// (<see cref="MsbuildDouble.Refused"/>, as it refuses one it does not make available) - the whole evaluation fails naming no line,
    /// so each call is asked again alone: that call alone is unanswered, saying what the build tool said, a call that throws is
    /// its own answer as ever, and every other is answered - a run more than the calls. Red where such a call left every call
    /// unanswered, as it did: the culture asked so left every listing never kept, and each sync listed every project again.
    /// </summary>
    [Fact]
    public async Task ACallTheBuildToolDoesNotMakeAvailable_LeavesItselfAloneUnanswered_EachOtherAnswered()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var folder = Directory.CreateDirectory(temp.Combine("App")).FullName;
        var file = temp.Combine("graph", "machine", "toolset.proj");
        string[] calls = ["$([MSBuild]::IsOSPlatform('a'))", "$([System.Globalization.CultureInfo]::CurrentCulture.Name)", "$([MSBuild]::IsOSPlatform($(P)))", "$([MSBuild]::IsOSPlatform('c'))"];
        string[] asked = [CSharpFunctions.Machine + CSharpProbes.Join([calls[0]]), CSharpFunctions.Machine + CSharpProbes.Join([calls[1]]), CSharpFunctions.Machine + CSharpProbes.Join([calls[2], "p"]), CSharpFunctions.Machine + CSharpProbes.Join([calls[3]])];
        runner.Machine[calls[0]] = "A";
        runner.Machine[calls[1]] = "tr-TR";
        runner.Machine[calls[3]] = "C";
        runner.Refused.Add("[System.Globalization.CultureInfo]::CurrentCulture");
        var projects = new CSharpProjects(runner, Files, TestHost.System, []);

        var answers = await projects.MachineAsync(folder, file, asked, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ((string?)"A", (string?)null),
                ((string?)null, (string?)$"MSBUILD : error MSB4185: The function \"CurrentCulture\" on type \"System.Globalization.CultureInfo\" is not available for execution as an MSBuild property function. [{file}]"),
                ((string?)"throws: The expression \"$([MSBuild]::IsOSPlatform(p))\" cannot be evaluated.", (string?)null),
                ((string?)"C", (string?)null),
            ],
            asked.Select(call => answers[call]));
        Assert.Equal(asked.Length, answers.Count);
        Assert.Equal(
            [
                ["_DssHarnessMachine0", "_DssHarnessMachine1", "_DssHarnessMachine2_0", "_DssHarnessMachine2", "_DssHarnessMachine3"],
                ["_DssHarnessMachine0"],
                ["_DssHarnessMachine1"],
                ["_DssHarnessMachine2_0", "_DssHarnessMachine2"],
                ["_DssHarnessMachine3"],
            ],
            runner.Machined.Select(made => System.Xml.Linq.XDocument.Parse(made.Text).Root!.Element("PropertyGroup")!.Elements().Select(element => element.Name.LocalName).ToArray()));
        Assert.False(File.Exists(file));
    }

    /// <summary>
    /// What an environment read keys a listing by: a variable by its name, its line, or none; the whole environment by every
    /// variable's line in the order of their names, so a change of any changes it.
    /// </summary>
    [Fact]
    public void WhatAnEnvironmentReadKeysAListingBy_IsItsVariable_OrEveryOne()
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Two"] = "Two=2", ["one"] = "one=1" };

        Assert.Equal("Two=2", CSharpFunctions.ValueOf("Environment:two", variables));
        Assert.Equal("one=1", CSharpFunctions.ValueOf("ONE", variables));
        Assert.Equal(string.Empty, CSharpFunctions.ValueOf("Environment:Three", variables));
        Assert.Equal("one=1\nTwo=2", CSharpFunctions.ValueOf("Environment:*", variables));

        variables["Three"] = "Three=3";

        Assert.Equal("one=1\nThree=3\nTwo=2", CSharpFunctions.ValueOf("Environment:*", variables));
    }

    /// <summary>
    /// A read of the registry - a registry property, <c>GetRegistryValue</c>, <c>GetRegistryValueFromView</c> - is a probe of
    /// it: its place made of the answer's values, its views, key and value's name kept each apart - a <c>|</c> one holds, or a
    /// value made into one, never taken for one between two - and it found by what the registry
    /// holds there as it stands - a value, an empty one apart from none; one that cannot be read is no state at all, and
    /// where it cannot be read as it is listed, the listing is never kept, saying where and why. A registry property's
    /// place is read as MSBuild's expander reads it (its <c>TryExpandRegistryValue</c>, dotnet/msbuild main's), raw: its key to the first
    /// <c>@</c> and its value's name after it, no blank trimmed and no property read in it - <c>$(Odd)</c> there is the
    /// value's name as written - each <c>%XX</c> the character it escapes.
    /// </summary>
    [Fact]
    public void AReadOfTheRegistry_IsAProbeOfIt_FoundByTheValueItHolds()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var probes = new List<CSharpProbe>();

        CSharpProbes.Calls(@"$(Registry:HKEY_CURRENT_USER\Software\One@Name) $([MSBuild]::GetRegistryValue('HKEY_CURRENT_USER\Software\Two', ''))", project, probes, condition: false);
        CSharpProbes.Calls(@"$([MSBuild]::GetRegistryValueFromView('HKEY_LOCAL_MACHINE\Software\v$(Ver)', InstallationFolder, null, RegistryView.Registry32, RegistryView.Default))", project, probes, condition: false);
        CSharpProbes.Calls(@"$(Registry:HKEY_CURRENT_USER\Software\A|B@$(Odd))$(REGISTRY:HKEY_CURRENT_USER\Software\Se%3Bmi@V )", project, probes, condition: false);

        Assert.Equal(
            [@"|HKEY_CURRENT_USER\Software\One|Name", @"|HKEY_CURRENT_USER\Software\Two|", @"RegistryView.Registry32,RegistryView.Default|HKEY_LOCAL_MACHINE\Software\v$(Ver)|InstallationFolder", @"|HKEY_CURRENT_USER\Software\A|B|%24(Odd)", @"|HKEY_CURRENT_USER\Software\Se;mi|V "],
            probes.Select(probe => probe.Path));
        Assert.All(probes, probe => Assert.Equal(CSharpProbeKind.Registry, probe.Kind));

        var values = new Dictionary<string, string> { ["Ver"] = "10", ["Odd"] = "C|D%7C" };
        var (probed, read, unkept) = CSharpListingProbes.Expand(probes, values, project, Files, registry: (_, _, _) => RegistryRead.Absent);

        Assert.Null(unkept);
        Assert.Empty(read);
        Assert.Equal(
            [@"Registry:|HKEY_CURRENT_USER\Software\One|Name", @"Registry:|HKEY_CURRENT_USER\Software\Two|", @"Registry:RegistryView.Registry32,RegistryView.Default|HKEY_LOCAL_MACHINE\Software\v10|InstallationFolder", @"Registry:|HKEY_CURRENT_USER\Software\A%7CB|$(Odd)", @"Registry:|HKEY_CURRENT_USER\Software\Se;mi|V "],
            probed);
        Assert.Equal(("registry\0value\0seven", null), CSharpProbes.State(Files, probed[0], (views, key, name) => views.Length == 0 && key == @"HKEY_CURRENT_USER\Software\One" && name == "Name" ? RegistryRead.Of("seven") : RegistryRead.Absent));
        Assert.Equal(("registry\0value\0", null), CSharpProbes.State(Files, probed[1], (_, _, _) => RegistryRead.Of(string.Empty)));
        Assert.Equal(("registry\0absent", null), CSharpProbes.State(Files, probed[2], (_, _, _) => RegistryRead.Absent));
        Assert.Equal((null, "access is denied"), CSharpProbes.State(Files, probed[2], (_, _, _) => RegistryRead.Unreadable("access is denied")));
        Assert.Equal(("registry\0value\0parted", null), CSharpProbes.State(Files, probed[3], (views, key, name) => (views, key, name) == (string.Empty, @"HKEY_CURRENT_USER\Software\A|B", "$(Odd)") ? RegistryRead.Of("parted") : RegistryRead.Absent));
        Assert.Equal(("registry\0value\0raw", null), CSharpProbes.State(Files, probed[4], (views, key, name) => (views, key, name) == (string.Empty, @"HKEY_CURRENT_USER\Software\Se;mi", "V ") ? RegistryRead.Of("raw") : RegistryRead.Absent));

        var denied = CSharpListingProbes.Expand(probes, values, project, Files, registry: (views, _, _) => views.Length > 0 ? RegistryRead.Unreadable("access is denied") : RegistryRead.Of("1"));
        var parted = CSharpListingProbes.Expand(probes, values, project, Files, registry: (_, key, _) => key.EndsWith("A|B", StringComparison.Ordinal) ? RegistryRead.Unreadable("access is denied") : RegistryRead.Of("1"));

        Assert.Equal(new CSharpUnkept(CSharpUnkeptKind.Path, @"its evaluation reads the registry at 'HKEY_LOCAL_MACHINE\Software\v10@InstallationFolder': access is denied"), denied.Unkept);
        Assert.Empty(denied.Probed);
        Assert.Equal(new CSharpUnkept(CSharpUnkeptKind.Path, @"its evaluation reads the registry at 'HKEY_CURRENT_USER\Software\A|B@$(Odd)': access is denied"), parted.Unkept);
    }

    /// <summary>
    /// What a toolset file looks at that no path the tool can watch is made of is passed over in work linear in it and in what
    /// is set: a step a character of each and a step each property set, each file asked once whether the tree holds it.
    /// </summary>
    [Fact]
    public void WhatAToolsetFileLooksAt_IsPassedOver_InWorkLinearInItsTextAndWhatIsSet()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        var targets = toolset.Combine("sdk", "Sdk.targets");
        string? unkept = "unread";
        var asked = 0;

        LinearWork.Holds(
            size =>
            {
                var text = string.Concat(Enumerable.Range(0, size).Select(at => $"Exists('$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(T{at})))') and "));
                var listed = new CSharpPreprocessed([], [], []) { Sets = [.. Enumerable.Range(0, size).SelectMany(at => new[] { new CSharpSet($"P{at}", project, string.Empty, string.Empty, -1), new CSharpSet($"T{at}", targets, string.Empty, string.Empty, -1) })] };
                return () =>
                {
                    var probes = new List<CSharpProbe>();
                    CSharpProbes.Calls(text, targets, probes, condition: true);
                    asked = 0;
                    unkept = CSharpListingProbes.Expand(probes, new Dictionary<string, string>(), project, Files, listed, file =>
                    {
                        asked++;
                        return file == project;
                    }).Unkept?.Why;
                };
            },
            10,
            "passing over what a toolset file looks at");

        Assert.Null(unkept);
        Assert.Equal(2, asked);
    }

    /// <summary>
    /// What the tree can change is told in one pass over what is set, each definition once and each condition it stands under
    /// judged once: a <c>When</c> after each of many in a <c>Choose</c>, each standing under those before it, is linear in them.
    /// </summary>
    [Fact]
    public void WhatTheTreeCanChange_IsToldOnceADefinitionAndACondition_InWorkLinearInThem()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        const string Looked = """<!--<Import Project="$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(_X)))" />-->""";
        (string? Unkept, string Expected) told = (null, string.Empty);

        LinearWork.Holds(
            size =>
            {
                var whens = string.Concat(Enumerable.Range(0, size).Select(at => $"<When Condition=\"'$(W{at})' == ''\"><PropertyGroup><_T{at}>v</_T{at}></PropertyGroup></When>\n"));
                var listed = Preprocessed(project, toolset, string.Empty, "<TreeProp>t</TreeProp>", string.Empty, $"<Choose>\n{whens}</Choose>\n<PropertyGroup><_X>$(TreeProp)</_X></PropertyGroup>\n{Looked}");
                return () => told = (CSharpListingProbes.Expand(listed.Probes, new Dictionary<string, string>(), project, Files, listed, file => file.StartsWith(temp.Path + Path.DirectorySeparatorChar, StringComparison.Ordinal)).Unkept?.Why, "its evaluation looks at '$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(_X)))': " + Function);
            },
            10,
            "telling what the tree can change");

        Assert.Equal(told.Expected, told.Unkept);
    }

    /// <summary>Why a path made by a property function is none the tool can watch.</summary>
    private const string Function = "it is made by a property function, whose value the build tool's answer does not give";

    /// <summary>
    /// The preprocessed project of <paramref name="project"/>, trimmed, as the SDK writes it: the SDK's props from the folder
    /// of <paramref name="toolset"/> - what they look at, then <paramref name="inProps"/> - the project's own property group,
    /// which sets <paramref name="sets"/> beside its framework, then <paramref name="inTree"/>, and the SDK's targets, which
    /// hold <paramref name="inTargets"/>.
    /// </summary>
    private static CSharpPreprocessed Preprocessed(string project, TempDirectory toolset, string inProps, string sets, string inTree, string inTargets)
    {
        var text = $$"""
            <!--
            ============
            {{project}}
            ============
            -->
            <Project DefaultTargets="Build">
              <!--
            ============
              <Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk">
              This import was added implicitly because the Project element's Sdk attribute specified "Microsoft.NET.Sdk".

            {{toolset.Combine("sdk", "Sdk.props")}}
            ============
            -->
              <PropertyGroup>
                <NuGetPropsFile Condition="'$(NuGetPropsFile)'=='' and '$(MSBuildUseVisualStudioDirectoryLayout)'=='true'">$([MSBuild]::GetToolsDirectory32())\..\NuGet.props</NuGetPropsFile>
              </PropertyGroup>
              <!--<Import Project="$(NuGetPropsFile)" Condition="Exists('$(NuGetPropsFile)')" />-->
              <!--<Import Project="$(DirectoryBuildPropsPath)" Condition="'$(ImportDirectoryBuildProps)' == 'true' and exists('$(DirectoryBuildPropsPath)')" />-->
              <!--<Import Project="Sdk.props" Sdk="Microsoft.iOS.Windows.Sdk.Aliased.net10.0_26.0" Condition=" $([MSBuild]::IsOSPlatform('windows'))" />-->
              {{inProps}}
              <!--
            ============
              </Import>

            {{project}}
            ============
            -->
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>{{sets}}
              </PropertyGroup>
              {{inTree}}
              <!--
            ============
              <Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk">
              This import was added implicitly because the Project element's Sdk attribute specified "Microsoft.NET.Sdk".

            {{toolset.Combine("sdk", "Sdk.targets")}}
            ============
            -->
              {{inTargets}}
              <!--
            ============
              </Import>

            {{project}}
            ============
            -->
            </Project>
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        return CSharpProjects.Preprocessed(stream);
    }

    /// <summary>
    /// What a build's generators write comes from the build's own compiler, run in a child over the build's command line with
    /// what it writes moved to a place of the graph's - its documentation file among it, so it reads documentation comments
    /// as the build does - and its analyzers not run - from the project's folder, each file a generator is given named whole as the tree names it, without a secret of the tool's environment -
    /// and is read as the files it wrote there, laid out as the compiler lays them out; a run that failed saying no error is
    /// said, with what it said last.
    /// </summary>
    [Fact]
    public async Task TheSourcesABuildsGeneratorsWrite_AreItsCompilersRunInAChild_ReadAsFiles()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var place = temp.Combine("graph", "App", "net10.0");
        var project = new MsbuildProject().WriteTo(temp.Combine("App", "App.csproj"));
        var read = new CSharpProjectRead(project, [], null) { Compiler = runner.Compiler };
        var build = new CSharpBuild("net10.0", ["/noconfig", "/out:obj/App.dll", "/refout:obj/ref/App.dll", "/doc:obj/App.xml", "/nullable:enable", "/additionalfile:Pages/Home.razor", "/additionalfile:\"One, two.razor\"", "/analyzerconfig:obj/App.editorconfig", "Program.cs"], []);
        runner.Fail(project, MsbuildStep.Generators, "Unhandled exception. System.InvalidOperationException: the compiler server went away");

        var failed = await new CSharpProjects(runner, Files, TestHost.System, ["A_SECRET"]).GenerateAsync(read, build, place, Running(place), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([], failed.Files);
        Assert.Equal("its compiler failed: Unhandled exception. System.InvalidOperationException: the compiler server went away", failed.Why);
        Assert.Null(failed.Stopped);
        var started = Assert.Single(runner.Started);
        Assert.Equal(["exec", runner.Compiler, "/noconfig", $"@{Path.Combine(place, "generating.rsp")}"], started.Arguments);
        Assert.Equal(temp.Combine("App"), started.WorkingDirectory);
        Assert.Null(started.Environment["A_SECRET"]);
        Assert.Equal(
            $"/doc:{Quoted(Path.Combine(Running(place).Path, "generating.xml"))}\n/nullable:enable\n/additionalfile:{Quoted(temp.Combine("App", "Pages", "Home.razor"))}\n/additionalfile:\"{temp.Combine("App", "One, two.razor")}\"\n/analyzerconfig:{Quoted(temp.Combine("App", "obj", "App.editorconfig"))}\n{Quoted(temp.Combine("App", "Program.cs"))}\n/out:{Quoted(Path.Combine(Running(place).Path, "App.dll"))}\n/generatedfilesout:{Quoted(Path.Combine(Running(place).Path, CSharpProjects.GeneratedFolder))}\n/skipanalyzers+\n/refonly\n",
            File.ReadAllText(Path.Combine(place, "generating.rsp")));

        using var other = new TempDirectory();
        using var making = new MsbuildDouble();
        making.Generator("Shop.Generators", ("Made.g.cs", "partial class P { }\n"));
        var shop = new MsbuildProject { Packages = ["Shop.Generators"] }.WriteTo(other.Combine("App", "App.csproj"));
        File.WriteAllText(other.Combine("App", "P.cs"), "partial class P { }\n");
        Directory.CreateDirectory(other.Combine("App", "obj"));
        File.WriteAllText(other.Combine("App", "obj", "project.assets.json"), "{}");
        var projects = new CSharpProjects(making, Files, TestHost.System, []);
        var asked = await projects.AskAsync(shop, Intermediate(shop), cancellationToken: TestContext.Current.CancellationToken);

        var made = await projects.GenerateAsync(asked, Assert.Single(asked.Builds), other.Combine("graph"), Running(other.Combine("graph")), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(made.Why);
        Assert.Equal(["Made.g.cs"], Whole(other.Combine("graph"), made.Files));
    }

    /// <summary>
    /// A global analyzer configuration of a build whose targets named the tree's files by another path than the tree is given by is given to the run as a copy that names each by that one, as the run is
    /// given the file, under its own name; one that is not global, or names each so already, is given as it stands.
    /// </summary>
    [Fact]
    public async Task ASectionThatNamesAFileByAnotherPathOfTheTree_NamesItAsTheTreeIsGiven()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var place = temp.Combine("graph", "App", "net10.0");
        var project = new MsbuildProject().WriteTo(temp.Combine("tree", "App", "App.csproj"));
        var (real, given) = (temp.Combine("real"), temp.Combine("tree"));
        string At(string folder, string file) => CSharpRazorVersion.Section(PathContainment.Forward(Path.Combine(folder, "App", file)));
        var other = $"is_global = true\n[{At(given, "a[1].txt")}]\nk = v\n";
        temp.WriteFile("tree/App/moved.editorconfig", $"is_global = true\n[{At(real, "a[1].txt")}]\nk = v\n");
        temp.WriteFile("tree/App/given.editorconfig", other);
        temp.WriteFile("tree/App/.editorconfig", $"[{At(real, "a[1].txt")}]\nk = v\n");
        var build = new CSharpBuild("net10.0", ["/analyzerconfig:.editorconfig", "/analyzerconfig:moved.editorconfig", "/analyzerconfig:given.editorconfig", "Program.cs"], []);

        await new CSharpProjects(runner, Files, TestHost.System, []).GenerateAsync(new CSharpProjectRead(project, [], null) { Compiler = runner.Compiler }, build, place, Running(place),
            asGiven: text => text.Replace(real, given, StringComparison.Ordinal), cancellationToken: TestContext.Current.CancellationToken);

        var copy = Path.Combine(place, "configurations", "1", "moved.editorconfig");
        Assert.Equal(
            new[] { temp.Combine("tree", "App", ".editorconfig"), copy, temp.Combine("tree", "App", "given.editorconfig") }.Select(path => $"/analyzerconfig:{Quoted(path)}"),
            File.ReadAllLines(Path.Combine(place, "generating.rsp")).Where(line => line.StartsWith("/analyzerconfig:", StringComparison.Ordinal)));
        Assert.Equal(other, File.ReadAllText(copy));
    }

    /// <summary>
    /// Whether a build's generators ran is what its compiler says, never how its run ended: a generator that failed or was not
    /// run - each id of it, a warning the run goes on past or an error the build's options make it - is the run's failure,
    /// said in the compiler's words; a run that failed at errors where the compiler goes on past them to its generators - a
    /// name it cannot bind, a warning the build's options make an error - ran them, its errors the build's own and no failure;
    /// one that failed where the compiler stops before them - a source's syntax, an <c>#error</c>, a source not there - says
    /// they did not run, with the compiler's errors; and one that failed saying no error is said.
    /// </summary>
    [Theory]
    [InlineData("public static class Program { }\n", 0, "CSC : warning CS8785: Generator 'Made' failed to generate source. It will not contribute to the output and compilation errors may occur as a result.", "its compiler says a generator of it failed or was not run: CSC : warning CS8785: Generator 'Made' failed to generate source. It will not contribute to the output and compilation errors may occur as a result.", null)]
    [InlineData("public static class Program { }\n", 1, "error CS8784: Generator 'Made' failed to initialize. It will not contribute to the output and compilation errors may occur as a result.", "its compiler says a generator of it failed or was not run: error CS8784: Generator 'Made' failed to initialize. It will not contribute to the output and compilation errors may occur as a result.", null)]
    [InlineData("public static class Program { }\n", 0, "warning CS8032: An instance of analyzer Made cannot be created from Shop.dll: missing.", "its compiler says a generator of it failed or was not run: warning CS8032: An instance of analyzer Made cannot be created from Shop.dll: missing.", null)]
    [InlineData("public static class Program { }\n", 0, "warning CS8034: Unable to load Analyzer assembly Shop.dll : missing", "its compiler says a generator of it failed or was not run: warning CS8034: Unable to load Analyzer assembly Shop.dll : missing", null)]
    [InlineData("public static class Program { }\n", 0, "info CS8040: Some types in the analyzer assembly Shop.dll were skipped.", "its compiler says a generator of it failed or was not run: info CS8040: Some types in the analyzer assembly Shop.dll were skipped.", null)]
    [InlineData("public static class Program { }\n", 0, "warning CS8850: The assembly Shop.dll references .NET Framework, which is not supported.", "its compiler says a generator of it failed or was not run: warning CS8850: The assembly Shop.dll references .NET Framework, which is not supported.", null)]
    [InlineData("public static class Program { }\n", 0, "warning CS9057: The analyzer assembly 'Shop.dll' references version '9.0.0.0' of the compiler.", "its compiler says a generator of it failed or was not run: warning CS9057: The analyzer assembly 'Shop.dll' references version '9.0.0.0' of the compiler.", null)]
    [InlineData("public static class Program { static int A() => x; }\n", 1, "Program.cs(1,49): error CS0103: The name 'x' does not exist in the current context", null, null)]
    [InlineData("#warning careful\npublic static class Program { }\n", 1, "Program.cs(1,10): error CS1030: #warning: 'careful'", null, null)]
    [InlineData("public static class Program { static int A() => 1 }\n", 1, "Program.cs(1,50): error CS1002: ; expected", null, "they did not run: its compiler stopped before them: Program.cs(1,50): error CS1002: ; expected")]
    [InlineData("#error stop\npublic static class Program { }\n", 1, "Program.cs(1,8): error CS1029: #error: 'stop'", null, "they did not run: its compiler stopped before them: Program.cs(1,8): error CS1029: #error: 'stop'")]
    [InlineData(null, 1, "error CS2001: Source file 'Program.cs' could not be found.", null, "they did not run: its compiler stopped before them: error CS2001: Source file 'Program.cs' could not be found.")]
    [InlineData("public static class Program { }\n", 1, "Unhandled exception. System.InvalidOperationException: the compiler server went away", "its compiler failed: Unhandled exception. System.InvalidOperationException: the compiler server went away", null)]
    public async Task WhetherABuildsGeneratorsRan_IsWhatItsCompilerSays_NeverHowItsRunEnded(string? source, int exit, string said, string? why, string? stopped)
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject().WriteTo(temp.Combine("App", "App.csproj"));
        var read = new CSharpProjectRead(project, [], null) { Compiler = runner.Compiler };
        var build = new CSharpBuild("net10.0", ["/nullable:enable", "/warnaserror+", "Program.cs"], []);

        if (source is not null)
        {
            File.WriteAllText(temp.Combine("App", "Program.cs"), source);
        }

        runner.Answer(project, MsbuildStep.Generators, new ProcessResult(exit, said + "\n", string.Empty, TimeSpan.Zero, TimedOut: false));

        var generated = await new CSharpProjects(runner, Files, TestHost.System, []).GenerateAsync(read, build, temp.Combine("graph"), Running(temp.Combine("graph")), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([], generated.Files);
        Assert.Equal(why, generated.Why);
        Assert.Equal(stopped, generated.Stopped);
        Assert.Equal([], generated.Without);
    }

    /// <summary>
    /// A run that failed at errors where the compiler stops at what it reads before it compiles - an error of its command line,
    /// a reference, an analyzer, an analyzer configuration or a file it embeds that is not there - says its generators did not
    /// run, with the compiler's errors; one whose every such file is there ran them, its errors the build's own - and so did
    /// one whose command line says no more than a warning: a symbol to define that is no name, which its parser leaves out
    /// of the parse options, so they hold no error of their own.
    /// </summary>
    [Theory]
    [InlineData("/langversion:nonsense", "error CS1617: Invalid option 'nonsense' for /langversion. Use '/langversion:?' to list supported values.", true)]
    [InlineData("/define:1x", "Program.cs(1,49): error CS0103: The name 'x' does not exist in the current context", false)]
    [InlineData("/reference:Gone.dll", "error CS0006: Metadata file 'Gone.dll' could not be found", true)]
    [InlineData("/analyzer:Gone.dll", "error CS0006: Metadata file 'Gone.dll' could not be found", true)]
    [InlineData("/analyzerconfig:Gone.editorconfig", "error CS2001: Source file 'Gone.editorconfig' could not be found.", true)]
    [InlineData("/embed:Gone.cs", "error CS2001: Source file 'Gone.cs' could not be found.", true)]
    [InlineData("/reference:Here.dll", "Program.cs(1,49): error CS0103: The name 'x' does not exist in the current context", false)]
    public async Task ABuildWhoseCompilerStopsAtWhatItReadsFirst_SaysItsGeneratorsDidNotRun_ElseTheyRan(string argument, string said, bool stops)
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var project = new MsbuildProject().WriteTo(temp.Combine("App", "App.csproj"));
        var read = new CSharpProjectRead(project, [], null) { Compiler = runner.Compiler };
        var build = new CSharpBuild("net10.0", ["/nullable:enable", "/debug:portable", argument, "Program.cs"], []);
        File.WriteAllText(temp.Combine("App", "Program.cs"), "public static class Program { static int A() => x; }\n");
        File.WriteAllText(temp.Combine("App", "Here.dll"), string.Empty);
        runner.Answer(project, MsbuildStep.Generators, new ProcessResult(1, said + "\n", string.Empty, TimeSpan.Zero, TimedOut: false));

        var generated = await new CSharpProjects(runner, Files, TestHost.System, []).GenerateAsync(read, build, temp.Combine("graph"), Running(temp.Combine("graph")), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([], generated.Files);
        Assert.Null(generated.Why);
        Assert.Equal(stops ? $"they did not run: its compiler stopped before them: {said}" : null, generated.Stopped);
    }

    /// <summary>
    /// A run that wrote what its generators make ran them, whatever errors it failed at after: what they wrote is all they
    /// write, and the run no failure - nothing of the build's sources read to tell it, though their syntax would stop the
    /// compiler.
    /// </summary>
    [Fact]
    public async Task ARunThatWroteWhatItsGeneratorsMake_RanThem_WhateverErrorsItFailedAtAfter()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        runner.Generator("Shop.Generators", ("Made.g.cs", "partial class P { }\n"));
        var project = new MsbuildProject { Packages = ["Shop.Generators"] }.WriteTo(temp.Combine("App", "App.csproj"));
        File.WriteAllText(temp.Combine("App", "P.cs"), "partial class P { int A() => 1 }\n");
        Directory.CreateDirectory(temp.Combine("App", "obj"));
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{}");
        runner.FailAfterGenerators(project, "P.cs(1,32): error CS1002: ; expected");
        var projects = new CSharpProjects(runner, Files, TestHost.System, []);
        var asked = await projects.AskAsync(project, Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);

        var made = await projects.GenerateAsync(asked, Assert.Single(asked.Builds), temp.Combine("graph"), Running(temp.Combine("graph")), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["Made.g.cs"], Whole(temp.Combine("graph"), made.Files));
        Assert.Null(made.Why);
        Assert.Null(made.Stopped);
    }

    /// <summary>
    /// The names of <paramref name="files"/>, what a run of the generators of <c>Shop.Generators</c> wrote under <paramref name="place"/>:
    /// each there, in the generator's own folder below the one folder named by what they wrote, the run's own put there whole.
    /// </summary>
    private static IEnumerable<string> Whole(string place, IReadOnlyList<string> files)
    {
        var folder = Assert.Single(Directory.GetDirectories(Path.Combine(place, CSharpProjects.GeneratedFolder)));
        Assert.False(Directory.Exists(Path.Combine(place, CSharpProjects.TakingFolder)));
        Assert.False(Directory.Exists(Running(place).Path));
        Assert.All(files, file => Assert.Equal(Path.Combine(folder, "Shop.Generators", "Shop.Generators.Made"), Path.GetDirectoryName(file)));
        Assert.All(files, file => Assert.True(File.Exists(file), file));
        return files.Select(file => Path.GetFileName(file));
    }

    /// <summary>
    /// A project that references another is compiled with the other's compilation, compiled first, and a generated source as a
    /// tree of its own: a call in it binds to the declaration in the other project's source, and one into what a generator
    /// wrote, to the generated declaration - the compiler's symbols, never a name.
    /// </summary>
    [Fact]
    public void AProjectReferencingAnother_IsCompiledWithItsCompilation_AndBindsByTheCompilersSymbols()
    {
        using var temp = new TempDirectory();
        var lib = temp.Combine("Lib", "Lib.csproj");
        var app = temp.Combine("App", "App.csproj");
        var libSource = temp.Combine("Lib", "Pages.cs");
        var appSource = temp.Combine("App", "Shop.cs");
        var made = temp.Combine("graph", "App", "Made.g.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(made)!);
        File.WriteAllText(made, "public static partial class Shop { public static string Made() => \"m\"; }\n");
        var framework = Framework().ToList();
        var libOut = temp.Combine("Lib", "bin", "Lib.dll");
        var appBuild = new CSharpBuild("net10.0", ["/target:library", "/nostdlib+", .. framework.Select(path => $"/reference:{Quoted(path)}"), $"/reference:{Quoted(libOut)}", "Shop.cs"], [new CSharpReference(libOut, lib)]);
        var libBuild = new CSharpBuild("net10.0", ["/target:library", "/nostdlib+", .. framework.Select(path => $"/reference:{Quoted(path)}"), "Pages.cs"], []) { Outputs = [libOut] };
        temp.WriteFile(libSource, "public static class Pages { public static string A() => \"a\"; }\npublic static class Other { public static string A() => \"o\"; }\n");
        temp.WriteFile(appSource, "public static partial class Shop { public static string Use() => Pages.A() + Made(); }\n");

        var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));
        var compiled = CSharpTrees.Compile(compilations, temp.Path,
            [
                new CSharpProjectSources(new CSharpProjectRead(app, [appBuild], null), [new CSharpGenerated([made], null)]),
                new CSharpProjectSources(new CSharpProjectRead(lib, [libBuild], null), [new CSharpGenerated([], null)]),
            ]).Compiled;

        Assert.Equal([lib, app], compiled.Select(one => one.Project));
        Assert.All(compiled, one => Assert.Null(one.Why));
        var shop = compiled[1].Compilation!;
        Assert.Equal([appSource], compiled[1].Sources);
        Assert.Equal([made], compiled[1].Generated);
        Assert.Contains(shop.References, reference => reference is CompilationReference { Compilation: var other } && ReferenceEquals(other, compiled[0].Compilation));
        var tree = shop.SyntaxTrees.Single(one => one.FilePath == appSource);
        var model = shop.GetSemanticModel(tree);
        var bound = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(call => model.GetSymbolInfo(call, TestContext.Current.CancellationToken).Symbol)
            .Select(symbol => $"{symbol!.ContainingType.Name}.{symbol.Name} in {Path.GetFileName(symbol.DeclaringSyntaxReferences.Single().SyntaxTree.FilePath)}");

        Assert.Equal(["Pages.A in Pages.cs", "Shop.Made in Made.g.cs"], bound);
        Assert.Empty(shop.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
    }

    /// <summary>
    /// A reference to a project of several target frameworks is the compilation of the very build of it whose output the
    /// reference names - not one of the referencing build's framework, nor the first: a call binds to the overload that build's
    /// defines give.
    /// </summary>
    [Fact]
    public void AReferenceToAProjectOfSeveralFrameworks_IsTheCompilationOfTheBuildWhoseOutputItNames()
    {
        using var temp = new TempDirectory();
        var lib = temp.Combine("Lib", "Lib.csproj");
        var app = temp.Combine("App", "App.csproj");
        var framework = Framework().ToList();
        var older = temp.Combine("Lib", "obj", "Debug", "netstandard2.0", "Lib.dll");
        var newer = temp.Combine("Lib", "obj", "Debug", "net8.0", "ref", "Lib.dll");
        string[] referenced = ["/target:library", "/nostdlib+", .. framework.Select(path => $"/reference:{Quoted(path)}")];
        temp.WriteFile(temp.Combine("Lib", "Sizes.cs"), "public static class Sizes\n{\n#if NET8_0_OR_GREATER\n    public static int Size(int n) => n;\n#else\n    public static int Size(long n) => 0;\n#endif\n}\n");
        temp.WriteFile(temp.Combine("App", "Shop.cs"), "public static class Shop { public static int Use() => Sizes.Size(1); }\n");
        var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));

        var compiled = CSharpTrees.Compile(compilations, temp.Path,
            [
                new CSharpProjectSources(new CSharpProjectRead(app, [new CSharpBuild("net10.0", [.. referenced, $"/reference:{Quoted(newer)}", "Shop.cs"], [new CSharpReference(newer, lib)])], null), [new CSharpGenerated([], null)]),
                new CSharpProjectSources(
                    new CSharpProjectRead(
                        lib,
                        [
                            new CSharpBuild("netstandard2.0", [.. referenced, "Sizes.cs"], []) { Outputs = [temp.Combine("Lib", "bin", "Debug", "netstandard2.0", "Lib.dll"), older] },
                            new CSharpBuild("net8.0", [.. referenced, "/define:NET8_0_OR_GREATER", "Sizes.cs"], []) { Outputs = [temp.Combine("Lib", "bin", "Debug", "net8.0", "Lib.dll"), newer] },
                        ],
                        null),
                    [new CSharpGenerated([], null), new CSharpGenerated([], null)]),
            ]).Compiled;

        Assert.Equal([("netstandard2.0", lib), ("net8.0", lib), ("net10.0", app)], compiled.Select(one => (one.TargetFramework, one.Project)));
        var shop = compiled[2].Compilation!;
        Assert.Empty(compiled[2].Unreferenced);
        Assert.Contains(shop.References, reference => reference is CompilationReference { Compilation: var other } && ReferenceEquals(other, compiled[1].Compilation));
        Assert.DoesNotContain(shop.References, reference => reference is CompilationReference { Compilation: var other } && ReferenceEquals(other, compiled[0].Compilation));
        var tree = shop.SyntaxTrees.Single();
        var call = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
        var size = (IMethodSymbol)shop.GetSemanticModel(tree).GetSymbolInfo(call, TestContext.Current.CancellationToken).Symbol!;

        Assert.Equal(SpecialType.System_Int32, size.Parameters.Single().Type.SpecialType);
    }

    /// <summary>
    /// A reference that names by its path alone - no project marked - a file a build of another project of the repository
    /// writes is the compilation of that build, as one marked with the project is, the old file there never read: a call binds
    /// to the member the project's source declares, which the old file does not hold; where that build does not compile it is
    /// to nothing, said; where builds of two projects each write the file, to nothing, each project said; and where two builds
    /// of one project do, as of a reference marked with it.
    /// </summary>
    [Fact]
    public void AReferenceByPathAloneToAFileABuildWrites_IsThatBuildsCompilation_ElseToNothingSaid()
    {
        using var temp = new TempDirectory();
        var lib = temp.Combine("Lib", "Lib.csproj");
        var app = temp.Combine("App", "App.csproj");
        var twin = temp.Combine("Twin", "Twin.csproj");
        var framework = Framework().ToList();
        var libOut = temp.Combine("Lib", "bin", "Debug", "net10.0", "Lib.dll");
        string[] referenced = ["/target:library", "/nostdlib+", .. framework.Select(path => $"/reference:{Quoted(path)}")];
        Directory.CreateDirectory(Path.GetDirectoryName(libOut)!);
        var old = CSharpCompilation.Create("Lib", [CSharpSyntaxTree.ParseText("public static class Pages { public static string Old() => \"old\"; }\n", cancellationToken: TestContext.Current.CancellationToken)], framework.Select(path => MetadataReference.CreateFromFile(path)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.True(old.Emit(libOut, cancellationToken: TestContext.Current.CancellationToken).Success);
        temp.WriteFile(temp.Combine("Lib", "Pages.cs"), "public static class Pages { public static string A() => \"a\"; }\n");
        temp.WriteFile(temp.Combine("App", "Shop.cs"), "public static class Shop { public static string Use() => Pages.A(); }\n");
        var appRead = new CSharpProjectRead(app, [new CSharpBuild("net10.0", [.. referenced, $"/reference:{Quoted(libOut)}", "Shop.cs"], [new CSharpReference(libOut, null)])], null);

        IReadOnlyList<CSharpCompiled> Made(params CSharpProjectRead[] others)
        {
            var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));
            return CSharpTrees.Compile(compilations, temp.Path, [new CSharpProjectSources(appRead, [new CSharpGenerated([], null)]), .. others.Select(other => new CSharpProjectSources(other, [.. other.Builds.Select(_ => new CSharpGenerated([], null))]))]).Compiled;
        }

        CSharpProjectRead Writing(string project, string source) => new(project, [new CSharpBuild("net10.0", [.. referenced, source], []) { Outputs = [libOut] }], null);

        var compiled = Made(Writing(lib, "Pages.cs"));
        var shop = compiled.Single(one => one.Project == app);

        Assert.Equal([lib, app], compiled.Select(one => one.Project));
        Assert.Empty(shop.Unreferenced);
        Assert.Contains(shop.Compilation!.References, reference => reference is CompilationReference { Compilation: var other } && ReferenceEquals(other, compiled[0].Compilation));
        Assert.DoesNotContain(shop.Compilation.References, reference => string.Equals(reference.Display, libOut, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(shop.Compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        Assert.Equal(
            [(lib, "its build for net10.0 is not compiled: its source 'Lib/Gone.cs' is not there")],
            Left(Made(Writing(lib, "Gone.cs")).Single(one => one.Project == app).Unreferenced));
        Assert.Equal(
            [(lib, "its build and another project's each write 'Lib/bin/Debug/net10.0/Lib.dll'"), (twin, "its build and another project's each write 'Lib/bin/Debug/net10.0/Lib.dll'")],
            Left(Made(Writing(lib, "Pages.cs"), Writing(twin, "Pages.cs")).Single(one => one.Project == app).Unreferenced));
        Assert.Equal(
            [(lib, "its builds for net8.0 and net10.0 each write 'Lib/bin/Debug/net10.0/Lib.dll'")],
            Left(Made(new CSharpProjectRead(lib, [new CSharpBuild("net8.0", [.. referenced, "Pages.cs"], []) { Outputs = [libOut] }, new CSharpBuild("net10.0", [.. referenced, "Pages.cs"], []) { Outputs = [libOut] }], null)).Single(one => one.Project == app).Unreferenced));
    }

    /// <summary>
    /// References that name by their paths alone the files many projects' builds write are each the compilation of the build
    /// writing it, in work linear in the projects: which build writes a file is looked up once a reference.
    /// </summary>
    [Fact]
    public void ManyReferencesByPathAlone_AreEachTheCompilationOfItsBuild_InWorkLinearInTheProjects()
    {
        using var temp = new TempDirectory();
        string[] referenced = ["/target:library", "/nostdlib+", .. Framework().Select(path => $"/reference:{Quoted(path)}")];
        IReadOnlyList<CSharpCompiled>? compiled = null;

        LinearWork.Holds(
            size =>
            {
                var folder = temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var outputs = Enumerable.Range(0, size).Select(at => Path.Combine(folder, $"L{at}", "bin", $"L{at}.dll")).ToList();
                var projects = new List<CSharpProjectSources>();
                temp.WriteFile(Path.Combine(folder, "App", "Shop.cs"), "public static class Shop { }\n");
                projects.Add(new CSharpProjectSources(new CSharpProjectRead(Path.Combine(folder, "App", "App.csproj"), [new CSharpBuild("net10.0", [.. referenced, .. outputs.Select(path => $"/reference:{Quoted(path)}"), "Shop.cs"], [.. outputs.Select(path => new CSharpReference(path, null))])], null), [new CSharpGenerated([], null)]));

                for (var at = 0; at < size; at++)
                {
                    temp.WriteFile(Path.Combine(folder, $"L{at}", $"P{at}.cs"), $"public static class P{at} {{ }}\n");
                    projects.Add(new CSharpProjectSources(new CSharpProjectRead(Path.Combine(folder, $"L{at}", $"L{at}.csproj"), [new CSharpBuild("net10.0", [.. referenced, $"P{at}.cs"], []) { Outputs = [outputs[at]] }], null), [new CSharpGenerated([], null)]));
                }

                var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));
                var planned = compilations.Plan(projects);
                var writers = CSharpTrees.Writers(compilations, projects);
                return () => compiled = compilations.Compile(planned, writers);
            },
            10,
            "compiling references by their paths alone");

        var shop = compiled!.Single(one => one.Project.EndsWith("App.csproj", StringComparison.Ordinal));

        Assert.Equal(31, compiled!.Count);
        Assert.Empty(shop.Unreferenced);
        Assert.Equal(30, shop.Compilation!.References.OfType<CompilationReference>().Count());
    }

    /// <summary>
    /// Why a reference is left out - of a build's compilation, or of what its generators ran without - is made by its one maker
    /// alone, which says it as every tree says it: neither record can be made with a reason as it was given, which may name a
    /// place of one tree's own. Red where either has a constructor any other type may call.
    /// </summary>
    [Fact]
    public void AReasonAReferenceIsLeftOutWith_IsMadeByItsOneMakerAlone()
    {
        foreach (var made in new[] { typeof(CSharpUnreferenced), typeof(CSharpLeftOut) })
        {
            var constructors = made.GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

            Assert.NotEmpty(constructors);
            Assert.All(constructors, constructor => Assert.True(constructor.IsPrivate, $"{made.Name} is made by {constructor}, which other code may call"));
        }
    }

    /// <summary>
    /// A reference to a project of the repository no compilation stands for - its build that writes the file referenced does
    /// not compile, none of its builds writes it - each the build tool gives no command line of said, which might -, several
    /// do, it is not read, or it references the build's own project in turn - is to nothing, its file never read however it
    /// stands: the build is compiled without it, and each reference into it in error names the project and why, never bound
    /// to the old output as code outside - a deconstruction in error alike, whose Deconstruct that project may declare.
    /// </summary>
    [Fact]
    public void AReferenceToAProjectNotCompiled_IsToNothing_NeverItsOldOutput_AndItsErrorsNameTheProjectAndWhy()
    {
        using var temp = new TempDirectory();
        var lib = temp.Combine("Lib", "Lib.csproj");
        var app = temp.Combine("App", "App.csproj");
        var framework = Framework().ToList();
        var libOut = temp.Combine("Lib", "obj", "Debug", "net10.0", "ref", "Lib.dll");
        var gone = temp.Combine("Lib", "Gone.cs");
        string[] referenced = ["/target:library", "/nostdlib+", .. framework.Select(path => $"/reference:{Quoted(path)}")];
        Directory.CreateDirectory(Path.GetDirectoryName(libOut)!);
        var old = CSharpCompilation.Create("Lib", [CSharpSyntaxTree.ParseText("public static class Pages { public static string A() => \"old\"; }\n", cancellationToken: TestContext.Current.CancellationToken)], framework.Select(path => MetadataReference.CreateFromFile(path)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.True(old.Emit(libOut, cancellationToken: TestContext.Current.CancellationToken).Success);
        var appSource = temp.Combine("App", "Shop.cs");
        temp.WriteFile(appSource, "public static class Shop\n{\n    public static string Use() => Pages.A();\n}\npublic sealed class Point { }\npublic static class Shapes { public static void Sum() { (int x, int y) = new Point(); } }\n");
        var appRead = new CSharpProjectRead(app, [new CSharpBuild("net10.0", [.. referenced, $"/reference:{Quoted(libOut)}", "Shop.cs"], [new CSharpReference(libOut, lib)])], null);

        CSharpCompiled Compiled(params CSharpBuild[] builds) => Made(
            [
                new CSharpProjectSources(appRead, [new CSharpGenerated([], null)]),
                new CSharpProjectSources(new CSharpProjectRead(lib, builds, null), [.. builds.Select(_ => new CSharpGenerated([], null))]),
            ]).Single(one => one.Project == app);

        IReadOnlyList<CSharpCompiled> Made(IReadOnlyList<CSharpProjectSources> projects)
        {
            var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));
            return CSharpTrees.Compile(compilations, temp.Path, projects).Compiled;
        }

        var failed = Compiled(new CSharpBuild("net10.0", [.. referenced, "Gone.cs"], []) { Outputs = [libOut] });

        Assert.Equal([(lib, "its build for net10.0 is not compiled: its source 'Lib/Gone.cs' is not there")], Left(failed.Unreferenced));
        Assert.DoesNotContain(failed.Compilation!.References, reference => string.Equals(reference.Display, libOut, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(failed.Compilation.GetDiagnostics(TestContext.Current.CancellationToken), diagnostic => diagnostic.Id == "CS0103");
        var libDll = temp.Combine("Lib", "bin", "Debug", "net10.0", "Lib.dll");
        // Its only build stands for a file none of its builds writes, for the build tool names the project; of several, the one of the framework it names does, and none where it names none of them.
        Assert.Equal([(lib, "its build for net10.0 is not compiled: its source 'Lib/Gone.cs' is not there")], Left(Compiled(new CSharpBuild("net10.0", [.. referenced, "Gone.cs"], []) { Outputs = [libDll] }).Unreferenced));
        Assert.Equal(
            [(lib, "none of its builds writes 'Lib/obj/Debug/net10.0/ref/Lib.dll'; its build for net8.0 is not compiled: the build tool gives no compiler command line of it")],
            Left(Compiled(CSharpBuild.Unread("net8.0", "the build tool gives no compiler command line of it"), new CSharpBuild("net10.0", [.. referenced, "Gone.cs"], []) { Outputs = [libDll] }).Unreferenced));
        Assert.Equal(
            [(lib, "its builds for net8.0 and net10.0 each write 'Lib/obj/Debug/net10.0/ref/Lib.dll'")],
            Left(Compiled(new CSharpBuild("net8.0", [.. referenced, "Gone.cs"], []) { Outputs = [libOut] }, new CSharpBuild("net10.0", [.. referenced, "Gone.cs"], []) { Outputs = [libOut] }).Unreferenced));
        var unread = Made([new CSharpProjectSources(appRead, [new CSharpGenerated([], null)]), new CSharpProjectSources(CSharpProjectRead.Unread(lib, "its restore failed"), [])]).Single(one => one.Project == app);
        Assert.Equal([(lib, "it is not compiled: its restore failed")], Left(unread.Unreferenced));
        var appOut = temp.Combine("App", "obj", "Debug", "net10.0", "ref", "App.dll");
        temp.WriteFile(temp.Combine("Lib", "Pages.cs"), "public static class Pages { }\n");
        var round = Made(
            [
                new CSharpProjectSources(appRead with { Builds = [appRead.Builds[0] with { Outputs = [appOut] }] }, [new CSharpGenerated([], null)]),
                new CSharpProjectSources(new CSharpProjectRead(lib, [new CSharpBuild("net10.0", [.. referenced, $"/reference:{Quoted(appOut)}", "Pages.cs"], [new CSharpReference(appOut, app)]) { Outputs = [libOut] }], null), [new CSharpGenerated([], null)]),
            ]).Single(one => one.Project == lib);
        Assert.Equal([(app, "it references this project in turn, so it is compiled after it")], Left(round.Unreferenced));

        var bound = CSharpBinder.Bind([failed], temp.Path, new HashSet<string>(["App/Shop.cs"], StringComparer.Ordinal), CSharpAssemblies.Of([], temp.Path, CSharpWriters.Of([], PathCase.In(Files, temp.Path))), cancellationToken: TestContext.Current.CancellationToken).Files;

        var without = " - its build is compiled without the project 'Lib/Lib.csproj' it references: its build for net10.0 is not compiled: its source 'Lib/Gone.cs' is not there";
        var errors = bound["App/Shop.cs"].Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.InError).ToList();
        Assert.Equal([3, 6], errors.Select(mark => mark.Line));
        Assert.StartsWith("the compiler cannot bind '", errors[0].Why, StringComparison.Ordinal);
        Assert.EndsWith($": CS0103: The name 'Pages' does not exist in the current context{without}", errors[0].Why, StringComparison.Ordinal);
        Assert.Equal(
            "the compiler cannot bind 'Deconstruct': CS1061: 'Point' does not contain a definition for 'Deconstruct' and no accessible extension method 'Deconstruct' accepting a first argument of type 'Point' could be found (are you missing a using directive or an assembly reference?)" + without,
            errors[1].Why);
        Assert.DoesNotContain(bound["App/Shop.cs"].References.SelectMany(reference => reference.Targets ?? []), target => target.StartsWith("outside:Lib:", StringComparison.Ordinal));
    }

    /// <summary>
    /// A build of a project that does not compile beside one of it that does leaves what it alone would compile bound by none:
    /// each file the other binds is bound as it binds it and marked at its first line with why that build does not compile -
    /// once, however many builds bind the file - and a project all of whose builds compile marks none.
    /// </summary>
    [Fact]
    public void AFileOfAProjectOneOfWhoseBuildsDoesNotCompile_IsBoundByTheOthers_AndMarkedBoundInPart()
    {
        using var temp = new TempDirectory();
        var lib = temp.Combine("Lib", "Lib.csproj");
        var framework = Framework().ToList();
        string[] referenced = ["/target:library", "/nostdlib+", .. framework.Select(path => $"/reference:{Quoted(path)}")];
        temp.WriteFile(temp.Combine("Lib", "Pages.cs"), "public static class Pages\n{\n    public static string A() => B();\n    public static string B() => \"b\";\n}\n");
        var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));

        var (_, compiled, assemblies) = CSharpTrees.Compile(compilations, temp.Path,
            [
                new CSharpProjectSources(
                    new CSharpProjectRead(
                        lib,
                        [new CSharpBuild("net48", [.. referenced, "/unknownoption", "Pages.cs"], []), new CSharpBuild("net8.0", [.. referenced, "Pages.cs"], []), new CSharpBuild("net10.0", [.. referenced, "Pages.cs"], [])],
                        null),
                    [new CSharpGenerated([], null), new CSharpGenerated([], null), new CSharpGenerated([], null)]),
            ]);
        var why = Assert.Single(compiled, one => one.Compilation is null).Why;

        var bound = CSharpBinder.Bind(compiled, temp.Path, new HashSet<string>(["Lib/Pages.cs"], StringComparer.Ordinal), assemblies, cancellationToken: TestContext.Current.CancellationToken).Files;

        Assert.StartsWith("its compiler command line does not read: ", why, StringComparison.Ordinal);
        Assert.Equal([new ExtractDynamic(1, $"its build for net48 is not compiled: {why}", CodeGraphResolverMarks.PartlyBound)], bound["Lib/Pages.cs"].Dynamic);
        Assert.Equal(["csharp:/Pages/Pages.B()"], bound["Lib/Pages.cs"].References.Where(reference => reference.Name == "B").SelectMany(reference => reference.Targets!));
        Assert.Empty(CSharpBinder.Bind([.. compiled.Where(one => one.Compilation is not null)], temp.Path, new HashSet<string>(["Lib/Pages.cs"], StringComparer.Ordinal), assemblies, cancellationToken: TestContext.Current.CancellationToken).Files["Lib/Pages.cs"].Dynamic);
    }

    /// <summary>
    /// A build's command line is parsed once however often it is asked: its plan reads that one parse, and its compilation is
    /// made of what its plan says - a source gone since it was planned is said with the plan's own words, no compilation made.
    /// </summary>
    [Fact]
    public void ABuildsCommandLine_IsParsedOnce_AndItsCompilationIsMadeOfItsPlan()
    {
        using var temp = new TempDirectory();
        var source = temp.WriteFile(Path.Combine("App", "Shop.cs"), "public static class Shop { public static int Use() => 1; }\n");
        var read = new CSharpProjectRead(temp.Combine("App", "App.csproj"), [new CSharpBuild("net10.0", ["/target:library", "/nostdlib+", .. Framework().Select(path => $"/reference:{Quoted(path)}"), "Shop.cs"], [])], null);
        var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));

        var commandLines = compilations.CommandLines(read);
        var plan = Assert.Single(compilations.Plan([new CSharpProjectSources(read, [new CSharpGenerated([], null)])]));
        var writers = CSharpTrees.Writers(compilations, [new CSharpProjectSources(read, [new CSharpGenerated([], null)])]);

        Assert.Same(commandLines, compilations.CommandLines(read));
        Assert.Same(commandLines[0], plan.CommandLine);
        Assert.Equal([source], plan.Sources);
        Assert.NotNull(Assert.Single(compilations.Compile([plan], writers)).Compilation);

        File.Delete(source);
        var gone = Assert.Single(compilations.Compile([plan], writers));

        Assert.Null(gone.Compilation);
        Assert.Equal("its source 'App/Shop.cs' is not there", gone.Why);
        Assert.Equal(gone.Why, Assert.Single(compilations.Plan([new CSharpProjectSources(read, [new CSharpGenerated([], null)])])).Why);
    }

    /// <summary>
    /// An assembly a build references is read once by the compilations that read it - a second compilation of theirs takes that
    /// one reading - and kept by them alone: another bind's compilations read it anew, so no store of the process's keeps every
    /// assembly a sync ever read.
    /// </summary>
    [Fact]
    public void AnAssemblyABuildReferences_IsReadOnceByItsCompilations_AndKeptByThemAlone()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Path.Combine("App", "Shop.cs"), "public static class Shop { public static int Use() => 1; }\n");
        var read = new CSharpProjectRead(temp.Combine("App", "App.csproj"), [new CSharpBuild("net10.0", ["/target:library", "/nostdlib+", .. Framework().Select(path => $"/reference:{Quoted(path)}"), "Shop.cs"], [])], null);
        CSharpProjectSources[] sources = [new CSharpProjectSources(read, [new CSharpGenerated([], null)])];
        var bind = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));
        var plan = Assert.Single(bind.Plan(sources));
        var writers = CSharpTrees.Writers(bind, sources);
        var other = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));

        var once = Assert.Single(bind.Compile([plan], writers)).Compilation!.References.First();
        var again = Assert.Single(bind.Compile([plan], writers)).Compilation!.References.First();
        var anew = Assert.Single(other.Compile(other.Plan(sources), CSharpTrees.Writers(other, sources))).Compilation!.References.First();

        Assert.Same(once, again);
        Assert.NotSame(once, anew);
        Assert.Equal(once.Display, anew.Display);
    }

    /// <summary>
    /// A real project of the SDK's alone - restored by the test, as the resolver's preparation restores before it asks - is read by
    /// its build tool, asked as the resolver asks it, the tree's root and what the tree holds told, its listing of its item
    /// types kept - what the SDK's own files look at, built on no folder of the tree, the toolset's - each call of the machine its property pass makes told where it is
    /// made by the build tool's evaluation of the copy of that pass -, its generators run by the build's compiler in a child,
    /// and compiled: its call of a partial method <c>[GeneratedRegex]</c> marks binds to the body the SDK's
    /// regular-expression generator wrote, in a file of the graph's.
    /// </summary>
    [Fact]
    public async Task ARealProject_IsReadByItsBuildTool_AndWhatItsGeneratorWritesIsCompiledWithIt()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("App", "App.csproj");
        Directory.CreateDirectory(temp.Combine("App"));
        File.WriteAllText(project, $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.{Environment.Version.Minor}</TargetFramework><Nullable>enable</Nullable></PropertyGroup></Project>\n");
        File.WriteAllText(temp.Combine("App", "Words.cs"), "using System.Text.RegularExpressions;\npublic static partial class Words\n{\n    [GeneratedRegex(\"a+\")]\n    private static partial Regex As();\n\n    public static bool Has(string text) => As().IsMatch(text);\n}\n");
        var runner = new HarnessFactory().ProcessRunner;
        var restored = await runner.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["restore", project, "-nologo"], WorkingDirectory = temp.Combine("App") }, TestContext.Current.CancellationToken);
        Assert.True(restored.Succeeded, restored.StandardOutput + restored.StandardError);
        var projects = new CSharpProjects(runner, Files, TestHost.System);

        // Asked as the resolver asks it: the tree's root and the files the tree holds told, so what the SDK's own files look
        // at, built on none of the tree's folders, is the toolset's.
        var read = await projects.AskAsync(project, Intermediate(project), root: temp.Path, holds: file => CSharpProjects.Under(file, temp.Path, PathCase.In(Files, temp.Path)), cancellationToken: TestContext.Current.CancellationToken);
        var build = Assert.Single(read.Builds);
        var generated = await projects.GenerateAsync(read, build, temp.Combine("graph", "App"), Running(temp.Combine("graph", "App")), cancellationToken: TestContext.Current.CancellationToken);
        var compilations = new CSharpCompilations(Files, PathCase.In(Files, temp.Path), temp.Path, CSharpTrees.PlaceOf(temp.Path));
        var compiled = Assert.Single(CSharpTrees.Compile(compilations, temp.Path, [new CSharpProjectSources(read, [generated])]).Compiled);

        Assert.Null(read.Why);
        Assert.Null(Assert.IsType<CSharpItemTypes>(build.ItemTypes).Unkept);
        Assert.True(generated.Why is null, generated.Why);
        Assert.Null(compiled.Why);
        var framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        Assert.Equal([temp.Combine("App", "bin", "Debug", framework, "App.dll"), temp.Combine("App", "obj", "Debug", framework, "ref", "App.dll")], build.Outputs);
        // The sources the build itself writes are in the design-time build's own folder, never the tree's obj/.
        Assert.Equal([temp.Combine("App", "Words.cs")], compiled.Sources.Where(source => !source.StartsWith(Intermediate(project).Path + Path.DirectorySeparatorChar, StringComparison.Ordinal)));
        Assert.Contains(compiled.Generated, file => file.StartsWith(temp.Combine("graph", "App", CSharpProjects.GeneratedFolder), StringComparison.Ordinal));
        var compilation = compiled.Compilation!;
        var tree = compilation.SyntaxTrees.Single(one => one.FilePath == temp.Combine("App", "Words.cs"));
        var call = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>().First(invocation => invocation.Expression.ToString() == "As");
        var method = (IMethodSymbol)compilation.GetSemanticModel(tree).GetSymbolInfo(call, TestContext.Current.CancellationToken).Symbol!;

        Assert.Contains((method.PartialImplementationPart ?? method).DeclaringSyntaxReferences, reference => compiled.Generated.Contains(reference.SyntaxTree.FilePath));
    }

    /// <summary>The assemblies of the .NET this process runs on, offline: what a test's compilation references.</summary>
    private static IEnumerable<string> Framework()
        => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "mscorlib.dll" or "netstandard.dll"));

    private static string Quoted(string path) => path.Contains(' ', StringComparison.Ordinal) ? $"\"{path}\"" : path;

    /// <summary>Each project a compilation is made without, and why, as its one maker said it (<see cref="CSharpUnreferenced.Of"/>).</summary>
    private static List<(string Project, string Why)> Left(IEnumerable<CSharpUnreferenced> unreferenced) => [.. unreferenced.Select(each => (each.Project, each.Why))];

    /// <summary>
    /// What a build copies to its output folder is where its copy-local step copies each item its build tool gives
    /// (<c>ReferenceCopyLocalPaths</c>): to its <c>OutDir</c>, from the project's folder, under the item's
    /// <c>DestinationSubDirectory</c>, by the name of the file it copies - an item named by a path from the project's folder
    /// read from there; and nothing of a build that writes to a common output directory, which copies nothing.
    /// </summary>
    [Fact]
    public async Task WhatABuildCopiesToItsOutputFolder_IsWhereItsCopyLocalStepCopiesEachItem_NothingToACommonOutputDirectory()
    {
        using var temp = new TempDirectory();
        using var runner = new MsbuildDouble();
        var app = new MsbuildProject().WriteTo(temp.Combine("App", "App.csproj"));
        var common = new MsbuildProject().WriteTo(temp.Combine("Common", "Common.csproj"));
        object[] items =
            [
                new Dictionary<string, string> { ["Identity"] = temp.Combine("Lib", "bin", "Lib.dll"), ["FullPath"] = temp.Combine("Lib", "bin", "Lib.dll") },
                new Dictionary<string, string> { ["Identity"] = "../Lib/bin/de/Lib.resources.dll", ["DestinationSubDirectory"] = "de/" },
                new Dictionary<string, string> { ["Identity"] = temp.Combine("packages", "N.dll"), ["FullPath"] = temp.Combine("packages", "N.dll"), ["DestinationSubDirectory"] = "runtimes/win/lib/net10.0/" },
            ];
        runner.Answer(app, MsbuildStep.Written, Written("out/", string.Empty));
        runner.Answer(common, MsbuildStep.Written, Written("../shared/", "true"));
        runner.Answer(app, MsbuildStep.CommandLine, Answered());
        runner.Answer(common, MsbuildStep.CommandLine, Answered());
        var projects = new CSharpProjects(runner, Files, TestHost.System);

        var copies = Assert.Single((await projects.AskAsync(app, Intermediate(app), cancellationToken: TestContext.Current.CancellationToken)).Builds).Copies;

        Assert.Equal(
            [
                new CSharpCopy(temp.Combine("App", "out", "Lib.dll"), temp.Combine("Lib", "bin", "Lib.dll")),
                new CSharpCopy(temp.Combine("App", "out", "de", "Lib.resources.dll"), temp.Combine("Lib", "bin", "de", "Lib.resources.dll")),
                new CSharpCopy(temp.Combine("App", "out", "runtimes", "win", "lib", "net10.0", "N.dll"), temp.Combine("packages", "N.dll")),
            ],
            copies);
        Assert.Empty(Assert.Single((await projects.AskAsync(common, Intermediate(common), cancellationToken: TestContext.Current.CancellationToken)).Builds).Copies);

        ProcessResult Written(string into, string shared)
            => new(
                0,
                System.Text.Json.JsonSerializer.Serialize(new { Properties = new Dictionary<string, string> { ["TargetPath"] = temp.Combine("bin", "One.dll"), ["OutDir"] = into, ["UseCommonOutputDirectory"] = shared } }),
                string.Empty,
                TimeSpan.Zero,
                TimedOut: false);

        ProcessResult Answered()
            => new(
                0,
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    Properties = new Dictionary<string, string>(),
                    Items = new Dictionary<string, object[]> { ["CscCommandLineArgs"] = [new Dictionary<string, string> { ["Identity"] = "/target:library" }], ["ReferenceCopyLocalPaths"] = items },
                }),
                string.Empty,
                TimeSpan.Zero,
                TimedOut: false);
    }
}
