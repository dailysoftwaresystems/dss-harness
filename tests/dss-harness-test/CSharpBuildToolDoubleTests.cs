using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// The build tool's double answers as the build tool does: one fixture of two SDK projects, one referencing the other, is
/// restored, asked and bound through the machine's build tool and through the double alike, and the two answers are of one
/// shape - the same frameworks, every option the double gives one the build tool gives, the sources the same and named alike
/// (relative where the build tool names them relative; those its design-time build writes below the folder of the graph's
/// it is given), the same compiler output there, another project's reference the same - where that project's own build
/// writes it - and marked by it, the assets file where the build names it, item types its preprocessed project lists among the build tool's
/// (the SDK's own, and a task's output among them), the project named first of the files it reads and the project it
/// references named by an item the project declares - and bind the fixture's files to the same declarations.
/// </summary>
public sealed class CSharpBuildToolDoubleTests
{
    /// <summary>The framework this process runs on, whose targeting pack the machine's SDK holds: nothing is downloaded.</summary>
    private static readonly string Framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    /// <summary>
    /// The double's answer for a fixture is the build tool's in its kinds and shape, and binds the fixture as the build tool's
    /// answer binds it - each reference to the same targets, the same edges, the same doubts.
    /// </summary>
    [Fact]
    public async Task TheDoublesAnswer_IsTheBuildToolsShape_AndBindsTheFixtureAsItDoes()
    {
        var machine = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create());
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        using var real = new TempDirectory();
        using var doubled = new TempDirectory();
        using var build = new MsbuildDouble();

        var realBound = await CSharpTrees.BindAsync(machine, real, Fixture(real));
        var doubleBound = await CSharpTrees.BindAsync(build, doubled, Fixture(doubled));
        var realRead = await new CSharpProjects(machine, CSharpTrees.Files, TestHost.System).AskAsync(real.Combine("App", "App.csproj"), CSharpProjectsTests.Intermediate(real.Combine("App", "App.csproj")), cancellationToken: TestContext.Current.CancellationToken);
        var doubleRead = await new CSharpProjects(build, CSharpTrees.Files, TestHost.System).AskAsync(doubled.Combine("App", "App.csproj"), CSharpProjectsTests.Intermediate(doubled.Combine("App", "App.csproj")), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(realRead.Why);
        Assert.Null(doubleRead.Why);
        Assert.Equal(Path.GetRelativePath(real.Path, realRead.Assets!), Path.GetRelativePath(doubled.Path, doubleRead.Assets!));
        Assert.True(Path.IsPathRooted(realRead.Compiler));
        Assert.True(Path.IsPathRooted(doubleRead.Compiler));
        Assert.Equal(realRead.Builds.Select(one => one.TargetFramework), doubleRead.Builds.Select(one => one.TargetFramework));

        var realBuild = Assert.Single(realRead.Builds);
        var doubleBuild = Assert.Single(doubleRead.Builds);

        Assert.Empty(Kinds(doubleBuild).Except(Kinds(realBuild), StringComparer.Ordinal));
        Assert.Equal(["/analyzer", "/analyzerconfig", "/out", "/reference", "/target"], Kinds(realBuild).Intersect(["/analyzer", "/analyzerconfig", "/out", "/reference", "/target"], StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Equal(Sources(realBuild, real), Sources(doubleBuild, doubled));
        Assert.Equal(Path.GetRelativePath(real.Path, Option(realBuild, "/out:")), Path.GetRelativePath(doubled.Path, Option(doubleBuild, "/out:")));
        Assert.Equal(Option(realBuild, "/target:"), Option(doubleBuild, "/target:"));
        Assert.All(realBuild.References.Concat(doubleBuild.References), reference => Assert.True(Path.IsPathRooted(reference.Path), reference.Path));
        Assert.Equal(Projects(realBuild, real), Projects(doubleBuild, doubled));
        Assert.Contains("EmbeddedResource", realBuild.ItemTypes!.Types);
        Assert.Contains("CscCommandLineArgs", realBuild.ItemTypes.Types);
        Assert.StartsWith(Path.Combine(realBuild.ItemTypes.DotnetRoot!, "sdk") + Path.DirectorySeparatorChar, realBuild.ItemTypes.Toolset!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(doubleBuild.ItemTypes!.Types.Except(realBuild.ItemTypes.Types, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(real.Combine("App", "App.csproj"), realBuild.ItemTypes.Imports[0]);
        Assert.Equal(doubled.Combine("App", "App.csproj"), doubleBuild.ItemTypes.Imports[0]);
        Assert.Contains(realBuild.ItemTypes.Imports, import => Path.GetFileName(import) == "Sdk.props");
        Assert.Contains(new CSharpItemFile(real.Combine("Lib", "Lib.csproj"), real.Combine("App", "App.csproj")), realBuild.ItemFiles);
        Assert.Contains(new CSharpItemFile(doubled.Combine("Lib", "Lib.csproj"), doubled.Combine("App", "App.csproj")), doubleBuild.ItemFiles);

        Assert.Equal(realBound.Keys.Order(StringComparer.Ordinal), doubleBound.Keys.Order(StringComparer.Ordinal));
        Assert.All(realBound, file =>
        {
            Assert.Equal(Bound(file.Value.Extract), Bound(doubleBound[file.Key].Extract));
            Assert.Equal(file.Value.Extract.Edges, doubleBound[file.Key].Extract.Edges);
            Assert.Equal(file.Value.Extract.Dynamic, doubleBound[file.Key].Extract.Dynamic);
        });
        Assert.Equal(["csharp:/Lib/Lib.IPage.Name()"], CSharpTrees.Targets(doubleBound["App/Shop.cs"].Extract, "csharp:/App/App.Shop.Go()", "Name"));
    }

    /// <summary>
    /// The machine's own compiler, run for a build's generators and asked for no more than its metadata, runs them and says of
    /// each what it says of a build's: what one writes is there, and one that fails as it begins or as it writes is told in the
    /// compiler's words.
    /// </summary>
    /// <param name="begins">What the generator does as it begins.</param>
    /// <param name="writes">What it does as it writes.</param>
    /// <param name="told">The id its compiler tells its failure by; null where it writes.</param>
    [Theory]
    [InlineData("", "made.AddSource(\"Made.g.cs\", \"public static class Made { public static int Go() => 1; }\")", null)]
    [InlineData("", "throw new System.InvalidOperationException(\"no\")", "CS8785")]
    [InlineData("throw new System.InvalidOperationException(\"no\");", "made.AddSource(\"Made.g.cs\", \"\")", "CS8784")]
    public async Task ABuildsGenerators_RunByItsOwnCompilerForItsMetadataAlone_AreToldAsABuildTellsThem(string begins, string writes, string? told)
    {
        var machine = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create());
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        using var temp = new TempDirectory();
        await CSharpTrees.BindAsync(machine, temp, Fixture(temp));
        var projects = new CSharpProjects(machine, CSharpTrees.Files, TestHost.System);
        var lib = temp.Combine("Lib", "Lib.csproj");
        var read = await projects.AskAsync(lib, CSharpProjectsTests.Intermediate(lib), cancellationToken: TestContext.Current.CancellationToken);
        var build = Assert.Single(read.Builds);

        // Compiled against the build's own compiler, so it is no newer than what runs it.
        var source = $$"""
            [Microsoft.CodeAnalysis.Generator] public sealed class Making : Microsoft.CodeAnalysis.IIncrementalGenerator
            {
                public void Initialize(Microsoft.CodeAnalysis.IncrementalGeneratorInitializationContext context)
                {
                    {{begins}}
                    context.RegisterSourceOutput(context.CompilationProvider, (made, _) => {{writes}});
                }
            }
            """;
        var generator = CSharpCompilation.Create(
            "Making",
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            CSharpTrees.Framework.Append(Path.Combine(Path.GetDirectoryName(read.Compiler)!, "Microsoft.CodeAnalysis.dll")).Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(temp.Combine("Making.dll"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(generator.Success, string.Join("; ", generator.Diagnostics));

        var generated = await projects.GenerateAsync(read, build with { Arguments = [.. build.Arguments, $"/analyzer:{temp.Combine("Making.dll")}"] }, temp.Combine("graph"), CSharpProjectsTests.Running(temp.Combine("graph")), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(generated.Stopped);

        if (told is null)
        {
            Assert.Null(generated.Why);
            Assert.Contains(generated.Files, file => Path.GetFileName(file) == "Made.g.cs");
        }
        else
        {
            Assert.Contains(told, generated.Why, StringComparison.Ordinal);
        }
    }

    /// <summary>The fixture, written under <paramref name="temp"/>: a library of an interface and its implementation, and a program's project that references it and calls through it, with the usings its build gives it.</summary>
    private static Dictionary<string, CodeGraphFileEntry> Fixture(TempDirectory temp) => CSharpTrees.Write(
        temp,
        ("Lib/Lib.csproj", new MsbuildProject { Frameworks = [Framework] }.Text),
        ("Lib/Pages.cs", "namespace Lib;\n\npublic interface IPage { string Name(); }\n\npublic sealed class Home : IPage { public string Name() => \"home\"; }\n\npublic static class Pages { public static IPage Make() => new Home(); }\n"),
        ("App/App.csproj", new MsbuildProject { Frameworks = [Framework], References = ["../Lib/Lib.csproj"] }.Text),
        ("App/Shop.cs", "namespace App;\n\npublic static class Shop\n{\n    public static string Go() => Lib.Pages.Make().Name() + string.Join(\",\", new List<int> { 1 }.Select(one => one.ToString()));\n}\n"));

    /// <summary>The kinds of option of <paramref name="build"/>'s command line: each option's name, before its value or its sign.</summary>
    private static IReadOnlyList<string> Kinds(CSharpBuild build)
        => [.. build.Arguments.Where(CSharpTrees.IsOption).Select(argument => argument.Split(':')[0].TrimEnd('+', '-')).Distinct(StringComparer.Ordinal)];

    /// <summary>The sources of <paramref name="build"/>'s command line as it names them, in its order: one by its full path - one its design-time build wrote, below the folder it is given - by its path from <paramref name="temp"/>.</summary>
    private static IReadOnlyList<string> Sources(CSharpBuild build, TempDirectory temp)
        => [.. build.Arguments.Where(argument => !CSharpTrees.IsOption(argument)).Select(argument => Path.IsPathRooted(argument) ? Path.GetRelativePath(temp.Path, argument) : argument)];

    /// <summary>The value of the option <paramref name="option"/> of <paramref name="build"/>'s command line.</summary>
    private static string Option(CSharpBuild build, string option) => Assert.Single(build.Arguments, argument => argument.StartsWith(option, StringComparison.Ordinal))[option.Length..];

    /// <summary>Each reference of <paramref name="build"/> to another project's output, the assembly and the project by their paths from <paramref name="temp"/>.</summary>
    private static IReadOnlyList<(string Assembly, string Project)> Projects(CSharpBuild build, TempDirectory temp)
        => [.. build.References.Where(reference => reference.Project is not null).Select(reference => (Path.GetRelativePath(temp.Path, reference.Path), Path.GetRelativePath(temp.Path, reference.Project!)))];

    /// <summary>
    /// Each reference of <paramref name="extract"/>, where it is made, by its kind and name, and what it is bound to - a member
    /// outside the repository by its documentation id alone: the double gives the running framework's own assemblies, where
    /// the build tool gives its targeting pack's, which name another assembly for the same member.
    /// </summary>
    private static IReadOnlyList<string> Bound(FileExtract extract)
        => [.. extract.References.Select(reference => $"{reference.From.Whole()} {reference.Kind} {reference.Name} {reference.Line}: {string.Join(", ", (reference.Targets ?? []).Select(Documented))}")];

    /// <summary><paramref name="target"/> with the assembly it names left out, where it is outside the repository.</summary>
    private static string Documented(string target)
        => target.StartsWith("outside:", StringComparison.Ordinal) && target.IndexOf(':', "outside:".Length) is var at and > 0 ? $"outside:{target[(at + 1)..]}" : target;
}
