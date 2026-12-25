using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// What the build tool and the compiler say where a project does not compile reaches each of its files as their doubt, in their
/// own words and never as a name: each way the build tool's answer or its command line fails is the project's files' why, and
/// a project whose code is in error binds what its compiler binds, each error a doubt at its line.
/// </summary>
public sealed class CSharpResolverFailuresTests
{
    private const string Shop = "namespace Shop;\npublic static class Use { public static int Go() => 1; }\n";

    /// <summary>The ways the build tool's answer, or the command line it gives, says no compilation of a project.</summary>
    public static TheoryData<string> Failures() => new(["properties", "language", "framework", "command line", "empty", "no JSON", "wrong JSON", "unread", "missing source"]);

    /// <summary>
    /// Each way the build tool's answer or its compiler command line says no compilation - its properties not read, another
    /// language, no framework, no command line, an empty one, an answer that is no JSON or JSON that does not read, a command
    /// line the compiler does not read, a source not there - is each file of the project's doubt, with exactly that why, and
    /// none of its references bound.
    /// </summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task EachWayAProjectIsNotCompiled_IsItsFilesWhy_InItsOwnWords(string failure)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(temp, ("App/App.csproj", new MsbuildProject().Text), ("App/Shop.cs", Shop));
        var project = temp.Combine("App", "App.csproj");
        MsbuildDouble.Restored(project);
        var why = failure switch
        {
            "properties" => Failing(build, project, MsbuildStep.Properties, "App.csproj(1,1): error MSB4025: The project file could not be loaded.", "the build tool reads no properties of it: App.csproj(1,1): error MSB4025: The project file could not be loaded."),
            "language" => Answering(build, project, MsbuildStep.Properties, """{"Properties":{"Language":"VB","TargetFramework":"net10.0","TargetFrameworks":"","ProjectAssetsFile":"","RoslynTargetsPath":""}}""", "its build says its language is 'VB', not C#"),
            "framework" => Answering(build, project, MsbuildStep.Properties, """{"Properties":{"Language":"C#","TargetFramework":"","TargetFrameworks":"","ProjectAssetsFile":"","RoslynTargetsPath":""}}""", "its build names no target framework"),
            "command line" => Failing(build, project, MsbuildStep.CommandLine, "App.csproj : error MSB4057: The target \"Compile\" does not exist.", "the build tool gives no compiler command line of it for net10.0: App.csproj : error MSB4057: The target \"Compile\" does not exist."),
            "empty" => Answering(build, project, MsbuildStep.CommandLine, Items(), "the build tool gives no compiler command line of it for net10.0"),
            "no JSON" => Answering(build, project, MsbuildStep.CommandLine, "Build succeeded.\n", "the build tool gives no compiler command line of it for net10.0: it answered no JSON"),
            "wrong JSON" => Answering(build, project, MsbuildStep.CommandLine, "{ not json\n", $"the build tool gives no compiler command line of it for net10.0: its answer is no JSON: {Unparsed("{ not json\n")}"),
            "unread" => Answering(build, project, MsbuildStep.CommandLine, Items("/langversion:bogus", "Shop.cs"), $"its compiler command line does not read: {Unread(temp.Combine("App"), "/langversion:bogus", "Shop.cs")}"),
            "missing source" => Answering(build, project, MsbuildStep.CommandLine, Items("/target:library", "Gone.cs"), $"its source '{temp.Combine("App", "Gone.cs")}' is not there"),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "no such failure"),
        };

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(new ExtractDynamic(1, $"its project 'App/App.csproj' is not compiled: {why}", CodeGraphResolverMarks.Unbound), bound["App/Shop.cs"].Extract.Dynamic[0]);
        Assert.All(bound["App/Shop.cs"].Extract.References, reference => Assert.Equal([], reference.Targets!));

        // Bound to nothing whole, the project is said lacking.
        Assert.Equal(new ExtractLack("csharp", $"its project 'App/App.csproj' is not compiled: {why}") { Project = "App/App.csproj" }, bound["App/Shop.cs"].Extract.Lack);
    }

    /// <summary>
    /// What a project's build resolved of its references to the tree's projects is on its file's extract, a reference held by a file it imports as one of its own; one
    /// whose build gives no command line says none. Red where the graph has only what the project files write.
    /// </summary>
    [Fact]
    public async Task AProjectsExtract_SaysTheProjectsItsBuildReferences_AndNoneWhereItsBuildDoesNotRead()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("Lib/Lib.csproj", new MsbuildProject().Text),
            ("Lib/Lib.cs", "namespace Lib;\npublic static class Thing { public static int Make() => 1; }\n"),
            ("App/App.csproj", new MsbuildProject { References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Shop.cs", "public static class Use { public static int Go() => Lib.Thing.Make(); }\n"),
            ("Gone/Gone.csproj", new MsbuildProject().Text),
            ("Gone/Gone.cs", "public static class Gone { }\n"));
        build.Fail(temp.Combine("Gone", "Gone.csproj"), MsbuildStep.CommandLine, "Gone.csproj : error MSB4057: no such target.");

        var projects = (await CSharpTrees.BindingAsync(build, temp, entries, path => path.EndsWith(".csproj", StringComparison.Ordinal) ? new FileExtract([]) : null)).Projects;

        Assert.Equal(["Lib/Lib.csproj"], projects["App/App.csproj"].Extract.Built!.References!);
        Assert.Equal([], projects["Lib/Lib.csproj"].Extract.Built!.References!);
        Assert.Null(projects["Gone/Gone.csproj"].Extract.Built!.References);
    }

    /// <summary>
    /// A project whose code is in error is bound as its compiler binds it: what binds is bound, and a call the compiler cannot
    /// bind is a doubt at its line in the compiler's words - never bound by its name to the member of that name the call
    /// cannot reach.
    /// </summary>
    [Fact]
    public async Task AProjectInError_BindsWhatItsCompilerBinds_AndEachErrorIsADoubt_NeverAName()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject().Text),
            ("App/Shop.cs", "namespace Shop;\n\npublic static class Use\n{\n    public static int Go() => Missing() + Count();\n\n    private static int Count() => 1;\n}\n\npublic static class Elsewhere { public static int Missing() => 0; }\n"));

        var bound = await CSharpTrees.BindAsync(build, temp, entries);
        var shop = bound["App/Shop.cs"].Extract;
        var linked = CodeGraphLinker.Link([new CodeGraphFile("App/Shop.cs", CSharpExtractor.Name, shop)], TreeRoots.Any);

        Assert.Equal([new ExtractDynamic(5, "the compiler cannot bind 'Missing': CS0103: The name 'Missing' does not exist in the current context", CodeGraphResolverMarks.InError) { Node = "csharp:/App/Shop.Use.Go()" }], shop.Dynamic);
        Assert.Equal([], CSharpTrees.Targets(shop, "csharp:/App/Shop.Use.Go()", "Missing"));
        Assert.Equal(["csharp:/App/Shop.Use.Count()"], CSharpTrees.Targets(shop, "csharp:/App/Shop.Use.Go()", "Count"));
        EdgeAssert.Held(new CodeEdge("csharp:/App/Shop.Use.Go()", "csharp:/App/Shop.Use.Count()", CodeEdgeKinds.Calls, 5, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind != CodeEdgeKinds.Contains && edge.To == "csharp:/App/Shop.Elsewhere.Missing()");
    }

    /// <summary>Answers <paramref name="step"/> of <paramref name="project"/> as a failure that says <paramref name="said"/>, and gives <paramref name="why"/>.</summary>
    private static string Failing(MsbuildDouble build, string project, MsbuildStep step, string said, string why)
    {
        build.Fail(project, step, said);
        return why;
    }

    /// <summary>Answers <paramref name="step"/> of <paramref name="project"/> with <paramref name="output"/>, and gives <paramref name="why"/>.</summary>
    private static string Answering(MsbuildDouble build, string project, MsbuildStep step, string output, string why)
    {
        build.Answer(project, step, new ProcessResult(0, output, string.Empty, TimeSpan.Zero, TimedOut: false));
        return why;
    }

    /// <summary>A design-time build's answer whose command line is <paramref name="arguments"/>, with no references.</summary>
    private static string Items(params string[] arguments)
        => $$$"""{"Items":{"CscCommandLineArgs":[{{{string.Join(",", arguments.Select(argument => $$"""{"Identity":"{{argument}}"}"""))}}}],"ReferencePathWithRefAssemblies":[]}}""";

    /// <summary>What reading <paramref name="json"/> says where it is no JSON.</summary>
    private static string Unparsed(string json)
    {
        try
        {
            var document = JsonDepth.ParseDocument(json.AsSpan());
            throw new InvalidOperationException($"'{json}' reads as JSON");
        }
        catch (JsonException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>What the compiler says first of the command line <paramref name="arguments"/>, read from <paramref name="folder"/>, where it does not read.</summary>
    private static string Unread(string folder, params string[] arguments)
        => CSharpCommandLineParser.Default.Parse(arguments, folder, sdkDirectory: null).Errors.First(error => error.Severity == DiagnosticSeverity.Error).GetMessage(CultureInfo.InvariantCulture);
}
