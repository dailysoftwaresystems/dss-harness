using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// C# is read and bound by the compiler of the SDK a tree's build runs (<see cref="CSharpCompilers"/>), that SDK the folder
/// <c>dotnet</c> itself resolves from the tree's root: loaded from that SDK beside the C# part, once a run however many trees
/// its builds bind, named with the SDK in each tree's index and in the reading of its files; an SDK whose compiler is not
/// there, or lacks a type or member the part calls of it, binds and reads nothing and says so, naming each; what the front is
/// asked is asked as its caller asks it, and what a failed <c>dotnet</c> wrote is said.
/// </summary>
public sealed class CSharpCompilersTests
{
    /// <summary>The framework this process runs on, whose targeting pack the machine's SDK holds: nothing is downloaded.</summary>
    private static readonly string Framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    /// <summary>
    /// Two trees whose builds run one SDK are bound by that SDK's compiler, loaded once for both, and each tree's index names
    /// the SDK and the compiler's own version as the project's own build names its compiler; its file bound whole.
    /// </summary>
    [Fact]
    public async Task EachTree_IsBoundByTheCompilerOfTheSdkItsBuildRuns_LoadedOnceARun_AndItsIndexNamesThem()
    {
        var machine = new HarnessFactory().ProcessRunner;
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        using var first = new TempDirectory();
        using var second = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var front = new CSharpSdkResolver(machine, CSharpTrees.Files, store, TestHost.System);
        var resolvers = new CodeGraphResolvers([front], machine);

        foreach (var temp in new[] { first, second })
        {
            var tree = new CodeGraphTree(temp.Path, temp.Combine(".resolved"), Fixture(temp));
            var bound = (await resolvers.BindAsync(resolvers.All[0], tree, _ => null, resolvers.Preparation(), TestContext.Current.CancellationToken)).Files;

            _ = Assert.Contains("Lib/Pages.cs", bound);

            var project = temp.Combine("Lib", "Lib.csproj");
            var read = await new CSharpProjects(machine, CSharpTrees.Files, TestHost.System).AskAsync(project, CSharpProjectsTests.Intermediate(project), cancellationToken: TestContext.Current.CancellationToken);
            var compiler = Path.GetDirectoryName(Path.GetFullPath(read.Compiler!))!;
            var sdk = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(compiler))!);
            var version = FileVersionInfo.GetVersionInfo(Path.Combine(compiler, "Microsoft.CodeAnalysis.dll")).ProductVersion!;
            var index = store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(CSharpResolver.IndexFile(tree.Place), CSharpResolver.IndexJournal(tree.Place), CSharpTreeIndex.What, out _);

            Assert.Equal(new CSharpBoundWith(sdk, version), index!.BoundWith);
        }

        Assert.Equal(1, front.Loads);
    }

    /// <summary>
    /// A tree's index names what bound it - the compiler the tool ships with, no SDK, for a resolver made in the process's own
    /// load context - and a resolver binding with another compiler takes on no index bound with this one: it binds the tree
    /// anew, its index naming what it bound with and its file bound under a tag of its own, which the key a project is bound by
    /// makes of the compiler it binds with.
    /// </summary>
    [Fact]
    public async Task AnIndexBoundWithAnotherCompiler_IsNotTakenOn_AndTheTreeIsBoundAnew()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var store = new HarnessFactory().OrchestrationStore;
        var tree = new CodeGraphTree(temp.Path, temp.Combine(".resolved"), CSharpTrees.Write(temp, ("P.csproj", new MsbuildProject().Text), ("A.cs", "public static class A { public static int B() => 1; }\n")));
        var bound = CSharpBinding.Of("0.0.1", Path.GetDirectoryName(build.Compiler)!);
        var shipped = new CSharpBoundWith(null, typeof(Compilation).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
        var other = new CSharpBoundWith("0.0.1", shipped.Compiler);
        var tags = new List<string>();

        foreach (var (resolver, named) in new[] { (new CSharpResolver(build, CSharpTrees.Files, store, TestHost.System, []), shipped), (new CSharpResolver(build, CSharpTrees.Files, store, TestHost.System, [], binding: bound), other) })
        {
            var resolvers = new CodeGraphResolvers([resolver], build);
            var binding = await resolvers.BindAsync(resolvers.All[0], tree, _ => null, resolvers.Preparation(), TestContext.Current.CancellationToken);

            Assert.Equal(named, store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(CSharpResolver.IndexFile(tree.Place), CSharpResolver.IndexJournal(tree.Place), CSharpTreeIndex.What, out _)!.BoundWith);
            Assert.Null(binding.Failed);
            tags.Add(Assert.Single(binding.Files, file => file.Key == "A.cs").Value.Tag);
        }

        // The file is bound anew under a tag of its own: one its first binding's names is the very extract handed back, which
        // the graph keeps as it was, bound by the compiler it no longer binds with.
        Assert.NotEqual(tags[0], tags[1]);
    }

    /// <summary>
    /// A tree whose root's build runs one SDK and a project of which runs another binds each project by its own build's
    /// compiler, each loaded once: a reference across the two, whichever way it goes, is to the node of what it names - a
    /// method, a type made, a positional record's Deconstruct -, and each file of a build that references a project the other
    /// compiler compiles is marked bound in part, naming it; one that references none bears no mark. A change of the one
    /// project's file leaves its references across, and those to it, bound. A file projects of the two
    /// compile declares in the unit of each.
    /// </summary>
    [Fact]
    public async Task AProjectWhoseBuildRunsAnotherSdk_IsBoundByItsCompiler_AndAReferenceAcrossThemIsToItsDeclaration()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        (string Path, string Text)[] files =
        [
            ("Base/Base.csproj", new MsbuildProject { BuildWrites = false, Included = ["../Shared.cs"] }.Text),
            ("Base/Root.cs", "namespace Base;\npublic static class Root { public static int One() => 1; }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false, References = ["../Base/Base.csproj"], Included = ["../Shared.cs"] }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic record Pair(int A, int B);\npublic static class Answer { public static int Of() => Base.Root.One(); }\n"),
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Answer.Of(); public static int Split() { var (a, b) = new Lib.Pair(1, 2); return a + b; } }\n"),
            ("Shared.cs", "internal static class Shared { internal static int Two() => 2; internal static int Four() => Two() + Two(); }\n"),
        ];
        var entries = CSharpTrees.Write(temp, files);
        build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        var front = new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);
        var resolvers = new CodeGraphResolvers([front], build);
        var held = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

        await BindAsync(entries);

        Assert.Equal(2, front.Loads);
        Assert.Equal(["csharp:/Lib/Lib.Answer.Of()"], TargetsOf("App/Use.cs", "csharp:/App/App.Use.Go()", "Of"));
        Assert.Equal(["csharp:/Lib/Lib.Pair"], TargetsOf("App/Use.cs", "csharp:/App/App.Use.Split()", "Pair"));
        Assert.Equal(["csharp:/Lib/Lib.Pair.Deconstruct(out int,out int)"], TargetsOf("App/Use.cs", "csharp:/App/App.Use.Split()", "Deconstruct"));
        Assert.Equal(["csharp:/Base/Base.Root.One()"], TargetsOf("Lib/Answer.cs", "csharp:/Lib/Lib.Answer.Of()", "One"));
        Assert.Equal([AcrossMark("Lib/Lib.csproj")], Marks("App/Use.cs"));
        Assert.Equal([AcrossMark("Base/Base.csproj")], Marks("Lib/Answer.cs"));
        Assert.Empty(held["Base/Root.cs"].Extract.Dynamic);
        Assert.Equal(["csharp:/Base/Shared.Two()", "csharp:/Lib/Shared.Two()"], held["Shared.cs"].Extract.Nodes.Select(node => node.Id.Whole()).Where(id => id.EndsWith("Two()", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        // The project of the other SDK changed: what references it is bound again, to its declaration where it stands now.
        files[3] = (files[3].Path, "// moved\n" + files[3].Text);
        var tags = held.ToDictionary(file => file.Key, file => file.Value.Tag, StringComparer.Ordinal);
        await BindAsync(CSharpTrees.Write(temp, files).ToDictionary(entry => entry.Key, entry => tags.TryGetValue(entry.Key, out var tag) ? entry.Value with { Settings = tag } : entry.Value, StringComparer.Ordinal));

        Assert.Equal(2, front.Loads);
        Assert.Equal(["csharp:/Lib/Lib.Answer.Of()"], TargetsOf("App/Use.cs", "csharp:/App/App.Use.Go()", "Of"));
        Assert.Equal(["csharp:/Base/Base.Root.One()"], TargetsOf("Lib/Answer.cs", "csharp:/Lib/Lib.Answer.Of()", "One"));
        // Bound to what it was bound to, a file's extract is the very one, named as it was.
        Assert.Equal(["Lib/Answer.cs"], tags.Where(tag => held[tag.Key].Tag != tag.Value).Select(tag => tag.Key));

        async Task BindAsync(IReadOnlyDictionary<string, CodeGraphFileEntry> of)
        {
            var binding = await resolvers.BindAsync(front, new CodeGraphTree(temp.Path, temp.Combine(".resolved"), of), path => held.GetValueOrDefault(path)?.Extract, new ResolverPreparation(build, CSharpTrees.RowEnvironment()), TestContext.Current.CancellationToken);
            Assert.Null(binding.Failed);

            foreach (var (path, file) in binding.Files)
            {
                held[path] = file;
            }
        }

        IReadOnlyList<string> TargetsOf(string path, string from, string name)
            => held[path].Extract.References.Where(reference => reference.From.Whole() == from && reference.Name == name).SelectMany(reference => reference.Targets!).Distinct(StringComparer.Ordinal).ToList();

        IReadOnlyList<(int, string, string)> Marks(string path) => MarksOf(held[path].Extract);
    }

    /// <summary>
    /// A type that implements an interface another SDK's project declares answers its member: the dispatch is from the node of
    /// the interface's member to the type's, as within one compiler.
    /// </summary>
    [Fact]
    public async Task AnInterfaceOfAnotherSdksProject_DispatchesToWhatImplementsIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();

        var bound = await AcrossAsync(
            build,
            temp,
            "Lib/Lib.csproj",
            CSharpTrees.Write(
                temp,
                ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }.Text),
                ("App/Job.cs", "namespace App;\npublic sealed class Job : Lib.IRun { public void Run() { } }\n"),
                ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
                ("Lib/IRun.cs", "namespace Lib;\npublic interface IRun { void Run(); }\n")));

        Assert.Equal([new ExtractEdge("csharp:/Lib/Lib.IRun.Run()", "csharp:/App/App.Job.Run()", CodeEdgeKinds.Dispatches, 2)], bound["App/Job.cs"].Extract.Edges);
    }

    /// <summary>
    /// A tree of three SDKs: a project of the second references another of its own SDK and one of the third, built for two
    /// frameworks each of which declares a member the other does not. Each compiler is loaded once, each reference is to the
    /// declaration it names - asked of the compiler that compiles it, of the build of the framework the command line names -
    /// and the file is marked bound in part for the one project another compiler compiles alone. Red where a share is told that
    /// the tree's own compiler compiles what a third does, is told another build of it, or asks the bind for a project of its own.
    /// </summary>
    [Fact]
    public async Task AReferenceBetweenProjectsOfTwoOtherSdks_IsToTheBuildItNames_AskedOfTheCompilerThatCompilesIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, Frameworks = ["net9.0"], References = ["../Near/Near.csproj", "../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Near.Root.One() + Lib.Answer.Nine(); }\n"),
            ("Base/Base.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Base/Own.cs", "namespace Base;\npublic static class Own { public static int Of() => 1; }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false, Frameworks = ["net10.0", "net9.0"] }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer\n{\n#if NET9_0\n    public static int Nine() => 9;\n#else\n    public static int Ten() => 10;\n#endif\n}\n"),
            ("Near/Near.csproj", new MsbuildProject { BuildWrites = false, Frameworks = ["net9.0"] }.Text),
            ("Near/Root.cs", "namespace Near;\npublic static class Root { public static int One() => 1; }\n"));
        build.RunsSdk(temp.Combine("App", "App.csproj"), "18.8.0");
        build.RunsSdk(temp.Combine("Near", "Near.csproj"), "18.8.0");
        build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.1");
        var front = new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

        var bound = await CSharpTrees.BoundByAsync(front, build, temp, entries);

        Assert.Equal(3, front.Loads);
        Assert.Equal(["csharp:/Near/Near.Root.One()"], CSharpTrees.Targets(bound["App/Use.cs"].Extract, "csharp:/App/App.Use.Go()", "One"));
        Assert.Equal(["csharp:/Lib/Lib.Answer.Nine()"], CSharpTrees.Targets(bound["App/Use.cs"].Extract, "csharp:/App/App.Use.Go()", "Nine"));
        Assert.Equal([AcrossMark("Lib/Lib.csproj", "net9.0")], MarksOf(bound["App/Use.cs"].Extract));
        Assert.Empty(bound["Near/Root.cs"].Extract.Dynamic);
        Assert.Empty(bound["Base/Own.cs"].Extract.Dynamic);
        Assert.Equal(["csharp:/Lib/Lib.Answer.Nine()", "csharp:/Lib/Lib.Answer.Ten()"], bound["Lib/Answer.cs"].Extract.Nodes.Select(node => node.Id.Whole()).Where(id => id.EndsWith("()", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A project of another SDK that references one of the tree's own whose compiler refuses its command line is compiled
    /// without it: its reference is to nothing, in error with why that project is not compiled, as within one compiler. Red
    /// where a share is told that no build stands for it and not why.
    /// </summary>
    [Fact]
    public async Task AReferenceAcrossTwoSdksToAProjectNotCompiled_IsInError_SayingWhyItIsNot()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        const string Why = "its compiler command line does not read: Invalid option '99.0' for /langversion. Use '/langversion:?' to list supported values.";

        var bound = await AcrossAsync(
            build,
            temp,
            "Lib/Lib.csproj",
            CSharpTrees.Write(
                temp,
                ("Base/Base.csproj", new MsbuildProject { BuildWrites = false, LangVersion = "99.0" }.Text),
                ("Base/Root.cs", "namespace Base;\npublic static class Root { public static int One() => 1; }\n"),
                ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false, References = ["../Base/Base.csproj"] }.Text),
                ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => Base.Root.One(); }\n")));

        Assert.Empty(bound["Lib/Answer.cs"].Extract.References.Single(reference => reference.Name == "One").Targets!);
        Assert.Equal(
            [
                WithoutMark("Base/Base.csproj", $"its build for net10.0 is not compiled: {Why}"),
                (2, CodeGraphResolverMarks.InError, $"the compiler cannot bind 'Root': CS0103: The name 'Base' does not exist in the current context - its build is compiled without the project 'Base/Base.csproj' it references: its build for net10.0 is not compiled: {Why}"),
            ],
            MarksOf(bound["Lib/Answer.cs"].Extract));
        Assert.Equal([$"its project 'Base/Base.csproj' is not compiled: {Why}"], bound["Base/Root.cs"].Extract.Dynamic.Select(mark => mark.Why));
    }

    /// <summary>
    /// Why a project of another SDK is compiled without one of the tree's own is said as the tree's own compiler says it, from
    /// the tree's root: its share of the bind is told where the tree and the resolver's place stand, so the doubt of its code
    /// in error says the one text the mark of what its generators ran without says. The project it references is planned, and
    /// its source taken away while the generators of another it references run, before any compilation is made of it, so its compilation fails saying the source's path. Red
    /// where a share says the reason with the paths the compilation gave, the tree's own place among them.
    /// </summary>
    [Fact]
    public async Task AReferenceAcrossTwoSdksToAProjectNotCompiled_SaysWhyFromTheTreesRoot()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        const string Why = "its build for net10.0 is not compiled: its source 'Lib/Lib.cs' is not there";
        build.RemovesWhileGenerating(temp.Combine("Mid", "Mid.csproj"), temp.Combine("Lib", "Lib.cs"));

        var bound = await AcrossAsync(
            build,
            temp,
            "App/App.csproj",
            CSharpTrees.Write(
                temp,
                ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
                ("Lib/Lib.cs", "namespace Lib;\npublic static class Thing { public static int Make() => 1; }\n"),
                ("Mid/Mid.csproj", new MsbuildProject { BuildWrites = false }.Text),
                ("Mid/Mid.cs", "namespace Mid;\npublic static class Other { }\n"),
                ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj", "../Mid/Mid.csproj"] }.Text),
                ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Thing.Make(); }\n")));

        Assert.Equal(
            new[]
            {
                WithoutMark("Lib/Lib.csproj", Why),
                (2, CodeGraphResolverMarks.InError, $"the compiler cannot bind 'Thing': CS0103: The name 'Lib' does not exist in the current context - its build is compiled without the project 'Lib/Lib.csproj' it references: {Why}"),
                AcrossMark("Mid/Mid.csproj"),
            }.Order(),
            MarksOf(bound["App/Use.cs"].Extract).Order());
    }

    /// <summary>
    /// A project whose generators run is given the metadata of the project of another SDK it references, so that SDK's
    /// compiler is asked before a later project of its own is planned: that one is bound by it all the same, with no mark.
    /// Red where a compiler is told of its projects only as it is first asked.
    /// </summary>
    [Fact]
    public async Task AProjectPlannedAfterAGeneratorsRunAskedItsSdksShare_IsBoundByThatShare()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, Packages = ["Shop.Generators"], References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Answer.Of(); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => 1; }\n"),
            ("Tool/Tool.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Tool/Own.cs", "namespace Tool;\npublic static class Own { public static int Two() => One() + One(); private static int One() => 1; }\n"));
        build.Generator("Shop.Generators", ("Made.g.cs", "namespace App;\npublic static class Made { }\n"));
        build.RunsSdk(temp.Combine("Tool", "Tool.csproj"), "18.8.8");

        var bound = await AcrossAsync(build, temp, "Lib/Lib.csproj", entries);

        // The premise: the compiler ran for the one project's generators, given the metadata of what it references.
        var ran = Assert.Single(build.Started, request => MsbuildDouble.Verb(request) == "exec" && string.Equals(request.WorkingDirectory, temp.Combine("App"), StringComparison.Ordinal));
        Assert.Contains(File.ReadAllLines(ran.Arguments[^1].TrimStart('@')), line => line.Contains($"{Path.DirectorySeparatorChar}metadata{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && line.Contains("Lib.dll", StringComparison.Ordinal));
        Assert.Equal(["csharp:/Lib/Lib.Answer.Of()"], CSharpTrees.Targets(bound["App/Use.cs"].Extract, "csharp:/App/App.Use.Go()", "Of"));
        Assert.Equal([AcrossMark("Lib/Lib.csproj")], MarksOf(bound["App/Use.cs"].Extract));
        Assert.Empty(bound["Tool/Own.cs"].Extract.Dynamic);
        Assert.All(bound["Tool/Own.cs"].Extract.References.Where(reference => reference.Name == "One"), reference => Assert.Equal(["csharp:/Tool/Tool.Own.One()"], reference.Targets));
        Assert.Equal(2, bound["Tool/Own.cs"].Extract.References.Count(reference => reference.Name == "One"));
    }

    /// <summary>
    /// Two projects of one assembly name, of two SDKs: a reference from a third to the one the other compiler compiles is to
    /// that project's own declaration, named under its unit, never to the other project's of the same name.
    /// </summary>
    [Fact]
    public async Task AReferenceAcrossTwoSdks_IsToItsOwnProjectsDeclaration_WhereAnotherBuildsTheSameAssemblyName()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        const string Answer = "namespace Api;\npublic static class Answer { public static int Of() => 1; }\n";

        var bound = await AcrossAsync(
            build,
            temp,
            "Two/Api.csproj",
            CSharpTrees.Write(
                temp,
                ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Two/Api.csproj"] }.Text),
                ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Api.Answer.Of(); }\n"),
                ("One/Api.csproj", new MsbuildProject { BuildWrites = false }.Text),
                ("One/Answer.cs", Answer),
                ("Two/Api.csproj", new MsbuildProject { BuildWrites = false }.Text),
                ("Two/Answer.cs", Answer)));

        Assert.Equal([$"csharp:/{CSharpIds.Unit("Api", "Two/Api.csproj")}/Api.Answer.Of()"], bound["App/Use.cs"].Extract.References.Single(reference => reference.Name == "Of").Targets);
    }

    /// <summary>
    /// A declaration of another SDK's project the graph holds no node of - in a source its listing holds none of, as what a
    /// generator or a build wrote is - is linked to nothing and never counted external, the type and its member alike: marked
    /// unplaced at the line that names them, once, by the first of them it names, naming the project, and what its code runs
    /// is not read through, as it is within one compiler.
    /// </summary>
    [Fact]
    public async Task ADeclarationOfAnotherSdksProjectWithNoNode_IsMarkedUnplaced_NamingTheProject()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Made.Of(); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => 1; }\n"));
        File.WriteAllText(temp.Combine("Lib", "Made.cs"), "namespace Lib;\npublic static class Made { public static int Of() => Answer.Of(); }\n");

        var use = (await AcrossAsync(build, temp, "Lib/Lib.csproj", entries))["App/Use.cs"].Extract;

        Assert.All(["Made", "Of"], name =>
        {
            var named = use.References.Single(reference => reference.Name == name);
            Assert.Empty(named.Targets!);
        });
        Assert.Contains((2, CodeGraphResolverMarks.Unplaced, "the compiler binds 'Made' to a declaration of Lib/Lib.csproj the graph holds no node of"), MarksOf(use));
        Assert.Contains(AcrossMark("Lib/Lib.csproj"), MarksOf(use));
        Assert.All(MarksOf(use), mark => Assert.True(mark == AcrossMark("Lib/Lib.csproj") || mark.Item2 == CodeGraphResolverMarks.Unplaced));
    }

    /// <summary>The tree at <paramref name="temp"/> of <paramref name="entries"/> bound with the build of <paramref name="project"/>, by its path from the root, running another SDK than the tree's.</summary>
    private static async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> AcrossAsync(MsbuildDouble build, TempDirectory temp, string project, IReadOnlyDictionary<string, CodeGraphFileEntry> entries)
    {
        build.RunsSdk(temp.Combine(project.Split('/')), "18.8.8");
        return await CSharpTrees.BoundByAsync(new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System), build, temp, entries);
    }

    /// <summary>
    /// A project its build signs - by a key file its command line names from the project's folder, not in the tree's listing -
    /// is referenced across two SDKs as any other is: its own compiler gives its metadata, the reference is to its
    /// declaration, and the key file rewritten binds what references it again, its assembly another's then.
    /// </summary>
    [Fact]
    public async Task ASignedProject_IsReferencedAcrossTwoSdks_AndItsKeyFileIsItsInput()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Answer.Of(); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => 1; }\n"));
        var project = temp.Combine("Lib", "Lib.csproj");
        build.RunsSdk(project, "18.8.8");
        build.Amends(project, arguments => [.. arguments, "/keyfile:../signing.snk"]);
        File.WriteAllBytes(temp.Combine("signing.snk"), CSharpTrees.StrongNameKey());
        var front = new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

        var bound = await CSharpTrees.BoundByAsync(front, build, temp, entries);

        Assert.Equal(["csharp:/Lib/Lib.Answer.Of()"], bound["App/Use.cs"].Extract.References.Single(reference => reference.Name == "Of").Targets);
        Assert.Equal([AcrossMark("Lib/Lib.csproj")], MarksOf(bound["App/Use.cs"].Extract));

        File.WriteAllBytes(temp.Combine("signing.snk"), CSharpTrees.StrongNameKey());
        var again = await CSharpTrees.BoundByAsync(front, build, temp, entries);

        Assert.NotEqual(bound["App/Use.cs"].Tag, again["App/Use.cs"].Tag);
        Assert.Equal(["csharp:/Lib/Lib.Answer.Of()"], again["App/Use.cs"].Extract.References.Single(reference => reference.Name == "Of").Targets);
    }

    /// <summary>
    /// A call of a member another SDK's compiler makes of a type - a record's Equals - names the type, as a call of one within
    /// a compiler does: a reference of it, never a call of it, which the link reads as a making; a <c>new</c> of it is one.
    /// </summary>
    [Fact]
    public async Task ACallOfWhatAnotherSdksCompilerMakesOfAType_IsAReferenceOfTheType_NeverAMakingOfIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static bool Same(Lib.Pair one, Lib.Pair other) => one.Equals(other); public static object Make() => new Lib.Pair(1, 2); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Lib/Pair.cs", "namespace Lib;\npublic record Pair(int A, int B);\n"));
        build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");

        var bound = await CSharpTrees.BoundByAsync(new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System), build, temp, entries);

        var equals = bound["App/Use.cs"].Extract.References.Single(reference => reference.Name == "Equals");
        Assert.Equal(CodeEdgeKinds.References, equals.Kind);
        Assert.Equal(["csharp:/Lib/Lib.Pair"], equals.Targets);

        var made = bound["App/Use.cs"].Extract.References.Single(reference => reference.Name == "Pair" && reference.From.Whole() == "csharp:/App/App.Use.Make()");
        Assert.Equal(CodeEdgeKinds.Instantiates, made.Kind);
        Assert.Equal(["csharp:/Lib/Lib.Pair"], made.Targets);
    }

    /// <summary>
    /// What a project of another SDK is in error over reaches what references it as far as that compiler gives its metadata: an
    /// error in a body leaves each declaration, and each reference to one is to its node; one in a declaration leaves none -
    /// the compiler emits no metadata of such a build -, so what references it is bound to nothing there, naming the project
    /// with the compiler's own words, and never bound by the assembly of another state of the tree.
    /// </summary>
    [Theory]
    [InlineData("public static int Of() => Missing.One;", true)]
    [InlineData("public static int Of() => 1; public static Missing Gone() => null!;", false)]
    public async Task AProjectInError_IsReferencedAcrossTwoSdks_AsFarAsItsCompilerGivesItsMetadata(string members, bool given)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Answer.Of(); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Lib/Answer.cs", $"namespace Lib;\npublic static class Answer {{ {members} }}\n"));
        build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");

        var bound = await CSharpTrees.BoundByAsync(new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System), build, temp, entries);

        var use = bound["App/Use.cs"].Extract;
        var reference = use.References.Single(reference => reference.Name == "Of");

        if (given)
        {
            Assert.Equal(["csharp:/Lib/Lib.Answer.Of()"], reference.Targets);
            Assert.Equal([AcrossMark("Lib/Lib.csproj")], MarksOf(use));
            return;
        }

        // Compiled without that project, so in error where it names it, never bound across; and its generators ran without it.
        const string Why = "its build for net10.0 gives no metadata: The type or namespace name 'Missing' could not be found (are you missing a using directive or an assembly reference?)";
        Assert.Empty(reference.Targets!);

        var marks = MarksOf(use);
        Assert.Equal(WithoutMark("Lib/Lib.csproj", Why), marks[0]);
        var (_, kind, said) = Assert.Single(marks.Skip(1));
        Assert.Equal(CodeGraphResolverMarks.InError, kind);
        Assert.EndsWith($" - its build is compiled without the project 'Lib/Lib.csproj' it references: {Why}", said, StringComparison.Ordinal);
    }

    /// <summary>The mark of a file whose build for <paramref name="framework"/> references <paramref name="project"/>, which another SDK's compiler binds.</summary>
    private static (int, string, string) AcrossMark(string project, string framework = "net10.0")
        => (1, CodeGraphResolverMarks.PartlyBound, $"its build for {framework} references '{project}', which another SDK's compiler binds: what it names of it is bound, and what its code does with a value it is given is not followed");

    /// <summary>
    /// The mark of a file whose build's generators - .NET's own, which every build runs - ran without <paramref name="project"/>,
    /// which it references and whose metadata they could not be given, for <paramref name="why"/>: the doubt of what they may
    /// not have written, beside the error at each name of that project.
    /// </summary>
    private static (int, string, string) WithoutMark(string project, string why)
        => (1, CodeGraphResolverMarks.PartlyBound, $"its build for net10.0 is compiled without what its generators write: they ran without the project '{project}' it references: {why}");

    /// <summary>The line, the kind and the why of each mark of <paramref name="extract"/>.</summary>
    private static IReadOnlyList<(int, string, string)> MarksOf(FileExtract extract) => [.. extract.Dynamic.Select(mark => (mark.Line, mark.Kind, mark.Why))];

    /// <summary>
    /// Each file's key holds the compiler its own project's build runs, not the tree's alone: where the compiler the one
    /// project's build runs comes to be another of the same folder, that project's file is bound anew under a tag of its own,
    /// and one of a project the tree's own compiler compiles keeps its tag. Red where every key names the tree's.
    /// </summary>
    [Fact]
    public async Task AFilesKey_HoldsTheCompilerItsOwnProjectsBuildRuns()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => 1; }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => 1; }\n"));
        build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        var store = new HarnessFactory().OrchestrationStore;
        var loader = new CSharpCompilers(build, CSharpTrees.Files, TestHost.System);

        var one = await BoundAsync("1.0.0");
        var two = await BoundAsync("2.0.0");

        Assert.Empty(one["Lib/Answer.cs"].Extract.Dynamic);
        Assert.Equal(one["App/Use.cs"].Tag, two["App/Use.cs"].Tag);
        Assert.NotEqual(one["Lib/Answer.cs"].Tag, two["Lib/Answer.cs"].Tag);

        Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BoundAsync(string compiler)
            => CSharpTrees.BoundByAsync(
                new CSharpResolver(build, CSharpTrees.Files, store, TestHost.System, binding: CSharpBinding.Of("19.9.9", Path.GetDirectoryName(build.Compiler)!)) { Compilers = new SaidCompilers(loader, compiler) },
                build,
                temp,
                entries);
    }

    /// <summary>
    /// Two projects that reference each other, each run by its own SDK's compiler: the one that comes first in the order the
    /// tree's projects are compiled in is compiled without the other, its reference in error saying why, as in a tree of one
    /// compiler; the other's is to the first's declaration.
    /// </summary>
    [Fact]
    public async Task ProjectsOfTwoSdksThatReferenceEachOther_AreCompiledOneWithoutTheOther_WithWhy()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Answer.Of(); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false, References = ["../App/App.csproj"] }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => App.Use.Go(); }\n"));
        build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        var front = new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

        var bound = await CSharpTrees.BoundByAsync(front, build, temp, entries);

        Assert.Equal(["csharp:/Lib/Lib.Answer.Of()"], bound["App/Use.cs"].Extract.References.Single(reference => reference.Name == "Of").Targets);
        Assert.Empty(bound["Lib/Answer.cs"].Extract.References.Single(reference => reference.Name == "Go").Targets!);
        Assert.Contains(
            bound["Lib/Answer.cs"].Extract.Dynamic,
            mark => mark.Kind == CodeGraphResolverMarks.InError && mark.Why.EndsWith(" - its build is compiled without the project 'App/App.csproj' it references: it references this project in turn, so it is compiled after it", StringComparison.Ordinal));
        Assert.Equal(2, front.Loads);
    }

    /// <summary>
    /// A project whose build runs a compiler no SDK holds - one a package brings - is bound to nothing, naming that compiler;
    /// one whose own compiler does not read its command line is too, in that compiler's words: never by the tree's. A file it
    /// compiles with a project the tree's compiler binds is bound by that one alone, with no mark, as in a tree of one compiler.
    /// </summary>
    [Theory]
    [InlineData(false, "its project 'Lib/Lib.csproj' is not compiled: its build runs the compiler at '{0}', which is no SDK's")]
    [InlineData(true, "its project 'Lib/Lib.csproj' is not compiled: its compiler command line does not read: Invalid option '99.0' for /langversion. Use '/langversion:?' to list supported values.")]
    public async Task AProjectItsOwnCompilerCannotBind_IsBoundToNothing_WithWhy(bool sdk, string why)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, Included = ["../Shared.cs"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Shared.Two(); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false, LangVersion = "99.0", Included = ["../Shared.cs"] }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => 1; }\n"),
            ("Shared.cs", SharedText));
        var project = temp.Combine("Lib", "Lib.csproj");
        var folder = sdk ? build.RunsSdk(project, "18.8.8") : build.RunsCompilerBelow(project, temp.Combine("packages", "toolset", "tasks"));

        var bound = await CSharpTrees.BoundByAsync(new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System), build, temp, entries);

        var mark = Assert.Single(bound["Lib/Answer.cs"].Extract.Dynamic);
        Assert.Equal((1, CodeGraphResolverMarks.Unbound), (mark.Line, mark.Kind));
        Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, why, folder), mark.Why);
        Assert.Empty(bound["App/Use.cs"].Extract.Dynamic);
        AssertSharedBoundBy(bound["Shared.cs"].Extract, "App");
    }

    /// <summary>
    /// A tree of projects of three SDKs, one of whose compilers is none's the run loads: a file the one of that compiler
    /// compiles with one the tree's binds is bound by the tree's alone, with no mark - whatever other compiler's share the
    /// bind has beside them; and what a project that references it names of it is in error, naming its build for that
    /// framework, whose outputs are known, as not compiled with why.
    /// </summary>
    [Fact]
    public async Task AFileAProjectNoCompilerBindsCompilesToo_IsBoundByTheOneThatDoes_WhateverSharesTheBindHas()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, Included = ["../Shared.cs"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Shared.Two(); }\n"),
            ("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Lib/Answer.cs", "namespace Lib;\npublic static class Answer { public static int Of() => 1; }\n"),
            ("Odd/Odd.csproj", new MsbuildProject { BuildWrites = false, Included = ["../Shared.cs"] }.Text),
            ("Odd/Own.cs", "namespace Odd;\npublic static class Own { public static int Of() => 1; }\n"),
            ("Shared.cs", SharedText),
            ("Uses/Uses.csproj", new MsbuildProject { BuildWrites = false, References = ["../Odd/Odd.csproj"] }.Text),
            ("Uses/Use.cs", "namespace Uses;\npublic static class Use { public static int Go() => Odd.Own.Of(); }\n"));
        build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        var folder = build.RunsCompilerBelow(temp.Combine("Odd", "Odd.csproj"), temp.Combine("packages", "toolset", "tasks"));
        var front = new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

        // What its project is compiled without is said of the file that references it as every tree says it, from the root: the
        // project's own mark says the build's words as they are.
        var named = PathContainment.Forward(Path.GetRelativePath(temp.Path, folder));
        var bound = await CSharpTrees.BoundByAsync(front, build, temp, entries);

        Assert.Equal(2, front.Loads);
        Assert.Empty(bound["Lib/Answer.cs"].Extract.Dynamic);
        Assert.Equal([$"its project 'Odd/Odd.csproj' is not compiled: its build runs the compiler at '{folder}', which is no SDK's"], bound["Odd/Own.cs"].Extract.Dynamic.Select(mark => mark.Why));
        Assert.Equal(
            [
                WithoutMark("Odd/Odd.csproj", $"its build for net10.0 is not compiled: its build runs the compiler at '{named}', which is no SDK's"),
                (2, CodeGraphResolverMarks.InError, $"the compiler cannot bind 'Own': CS0103: The name 'Odd' does not exist in the current context - its build is compiled without the project 'Odd/Odd.csproj' it references: its build for net10.0 is not compiled: its build runs the compiler at '{named}', which is no SDK's"),
            ],
            MarksOf(bound["Uses/Use.cs"].Extract));
        AssertSharedBoundBy(bound["Shared.cs"].Extract, "App");
    }

    /// <summary>
    /// What a command line names is told where the project's build runs another compiler, whose to read it is: an argument this
    /// one refuses - a language version it does not know - is left out of its reading, its sources and options beside it
    /// read; the same line of a project this one compiles keeps its error.
    /// </summary>
    [Fact]
    public void ACommandLineOfAProjectAnotherCompilerCompiles_IsReadWithoutWhatThisOneRefuses()
    {
        using var temp = new TempDirectory();
        var own = temp.Combine("19.9.9", "Roslyn", "bincore");
        var compilations = new CSharpCompilations(CSharpTrees.Files, StringComparer.Ordinal, temp.Path, CSharpTrees.PlaceOf(temp.Path), CSharpBinding.Of("19.9.9", own));
        IReadOnlyList<string> arguments = ["/langversion:99.0", "/out:Lib.dll", "/define:ONE", "Answer.cs"];
        var read = new CSharpProjectRead(temp.Combine("Lib", "Lib.csproj"), [new CSharpBuild(Framework, arguments, [])], null) { Compiler = temp.Combine("18.8.8", "Roslyn", "bincore", "csc.dll") };

        var line = Assert.Single(compilations.CommandLines(read));
        Assert.Empty(line.Errors);
        Assert.Equal([temp.Combine("Lib", "Answer.cs")], line.SourceFiles.Select(source => source.Path));
        Assert.Equal(("Lib", "ONE"), (line.CompilationName, Assert.Single(line.ParseOptions.PreprocessorSymbolNames)));

        var refused = Assert.Single(compilations.CommandLines(read with { Compiler = Path.Combine(own, "csc.dll") }));
        Assert.Equal(["CS1617"], refused.Errors.Select(error => error.Id));
    }

    /// <summary>
    /// Whether a build's command line reads is what the compiler the build runs says of it, never what the tree's does: a line
    /// the tree's refuses - a language version it does not know - is planned as one that compiles where its own compiler reads
    /// it, and one the tree's reads is planned as none where its own refuses it, in that compiler's words; of a project the
    /// tree's compiler compiles, what the tree's says of the same two lines decides.
    /// </summary>
    [Fact]
    public void WhetherACommandLineReads_IsWhatTheCompilerItsBuildRunsSays_NeverWhatTheTreesDoes()
    {
        using var temp = new TempDirectory();
        const string Refused = "its compiler command line does not read: ONE is no name this compiler knows";
        var (own, other) = (temp.Combine("19.9.9", "Roslyn", "bincore"), temp.Combine("18.8.8", "Roslyn", "bincore"));
        var source = temp.WriteFile(Path.Combine("Lib", "Answer.cs"), "public static class Answer { }\n");
        var asked = new List<(string Folder, string Directory)>();
        var loader = new ReadingCompilers((folder, arguments, directory) =>
        {
            asked.Add((folder, directory));
            return arguments.Contains("/define:ONE", StringComparer.Ordinal) ? Refused : null;
        });
        var compilations = new CSharpCompilations(CSharpTrees.Files, StringComparer.Ordinal, temp.Path, CSharpTrees.PlaceOf(temp.Path), CSharpBinding.Of("19.9.9", own)) { Others = new CSharpShares(loader, CSharpTrees.Files, StringComparer.Ordinal) };
        CSharpBuild[] builds = [new(Framework, ["/langversion:99.0", "Answer.cs"], []), new("net9.0", ["/define:ONE", "Answer.cs"], [])];
        var read = new CSharpProjectRead(temp.Combine("Lib", "Lib.csproj"), builds, null) { Compiler = Path.Combine(other, "csc.dll") };

        var elsewhere = compilations.Plan([new CSharpProjectSources(read, [])]);

        Assert.Equal([(true, (string?)null), (false, Refused)], elsewhere.Select(build => (build.Compiles, build.Why)));
        Assert.Equal([source], elsewhere[0].Sources);
        Assert.Empty(elsewhere[1].Sources);
        Assert.Equal([(other, temp.Combine("Lib")), (other, temp.Combine("Lib"))], asked);

        var here = compilations.Plan([new CSharpProjectSources(read with { Compiler = Path.Combine(own, "csc.dll") }, [])]);

        Assert.Equal(
            [(false, "its compiler command line does not read: Invalid option '99.0' for /langversion. Use '/langversion:?' to list supported values."), (true, null)],
            here.Select(build => (build.Compiles, build.Why)));
        Assert.Equal([source], here[1].Sources);
        Assert.Equal(2, asked.Count);
    }

    /// <summary>The text of a file two projects compile: a method that calls another of its own.</summary>
    private const string SharedText = "internal static class Shared { internal static int Two() => 2; internal static int Four() => Two() + Two(); }\n";

    /// <summary>Asserts <paramref name="shared"/>, <see cref="SharedText"/> bound, is bound by <paramref name="project"/> alone: no mark, each declaration once, in its unit, and each call bound to it.</summary>
    private static void AssertSharedBoundBy(FileExtract shared, string project)
    {
        Assert.Empty(shared.Dynamic);
        Assert.Equal([$"csharp:/{project}/Shared", $"csharp:/{project}/Shared.Four()", $"csharp:/{project}/Shared.Two()"], shared.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.All(shared.References.Where(reference => reference.Name == "Two"), reference => Assert.Equal([$"csharp:/{project}/Shared.Two()"], reference.Targets));
        Assert.Equal(2, shared.References.Count(reference => reference.Name == "Two"));
    }

    /// <summary>
    /// An SDK whose compiler folder lacks one of the compiler's assemblies binds nothing, naming the SDK, the folder and the
    /// assembly not there; one holding the compiler binds through a resolver of the part loaded beside that copy, its
    /// version the compiler's own, and is loaded once however often it is asked.
    /// </summary>
    [Fact]
    public async Task AnSdkHoldingNoCompiler_BindsNothing_AndOneHoldingItBindsThroughThePartLoadedBesideIt()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var folder = temp.Combine("19.9.9", "Roslyn", "bincore");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.dll"));
        var compilers = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System);
        var sdk = new DotnetSdk("19.9.9", temp.Combine("19.9.9"));

        var unfit = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System).Of(sdk);

        Assert.Equal($"SDK '19.9.9' holds no compiler at '{folder}': 'Microsoft.CodeAnalysis.CSharp.dll' is not there", unfit.Unbound);
        Assert.Null(unfit.Make);
        Assert.Null(unfit.BoundWith);

        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.CSharp.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.CSharp.dll"));
        var fit = compilers.Of(sdk);
        var resolver = fit.Make!(Substitute.For<IProcessRunner>(), CSharpTrees.Files, new HarnessFactory().OrchestrationStore);

        Assert.Null(fit.Unbound);
        Assert.Equal(new CSharpBoundWith("19.9.9", typeof(Compilation).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion), fit.BoundWith);
        Assert.Equal(CSharpExtractor.Name, resolver.Language);
        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(resolver.GetType().Assembly));
        Assert.NotSame(typeof(Compilation).Assembly, AssemblyLoadContext.GetLoadContext(resolver.GetType().Assembly)!.Assemblies.Single(assembly => assembly.GetName().Name == "Microsoft.CodeAnalysis"));
        Assert.Same(fit, compilers.Of(sdk));
        Assert.Equal(1, compilers.Loads);

        // Its tree's syntax is read by the part loaded beside that compiler too: its C# and Razor implementations and its
        // reader of a using directive's names; one made in the tool's own load context reads by the tool's own.
        var context = AssemblyLoadContext.GetLoadContext(resolver.GetType().Assembly);
        var reading = (await resolver.ReadingAsync(temp.Path, TestContext.Current.CancellationToken))!;

        Assert.Equal(["csharp", "razor"], reading.Extractors.Select(extractor => extractor.Language));
        Assert.All(reading.Extractors, extractor => Assert.Same(context, AssemblyLoadContext.GetLoadContext(extractor.GetType().Assembly)));
        Assert.Same(context, AssemblyLoadContext.GetLoadContext(reading.Names.GetType().Assembly));
        Assert.Equal($"C# by SDK '19.9.9''s compiler {fit.BoundWith!.Compiler}", reading.Key);
        Assert.Null(reading.Untold);
        Assert.Null(await new CSharpResolver(Substitute.For<IProcessRunner>(), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, []).ReadingAsync(temp.Path, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A compiler is loaded once a process, by the content of its assemblies, and kept until the process ends: two runs whose
    /// SDKs hold it in two folders bind through one load of it, one whose compiler is of another content through another, and
    /// none is in a context the runtime lets go. Red where each run loads its own, or a context is made collectible.
    /// </summary>
    [Fact]
    public void ACompiler_IsLoadedOnceAProcess_ByItsContent_AndNeverLetGo()
    {
        using var temp = new TempDirectory();
        Compilers(temp.Combine("one", "19.9.9"));
        Compilers(temp.Combine("two", "19.9.8"));
        Compilers(temp.Combine("other", "19.9.9"));
        Remade(temp.Combine("other", "19.9.9", "Roslyn", "bincore", CSharpCompilers.CompilerAssemblies[0] + ".dll"));

        var (one, two, other) = (PartOf("one", "19.9.9"), PartOf("two", "19.9.8"), PartOf("other", "19.9.9"));

        Assert.Same(one, two);
        Assert.NotSame(one, other);
        Assert.NotSame(typeof(CSharpResolver).Assembly, one);
        Assert.All([one, other], part => Assert.False(AssemblyLoadContext.GetLoadContext(part)!.IsCollectible));

        // The part a run of its own binds through, by the compiler of the SDK in that folder.
        Assembly PartOf(string folder, string version)
        {
            var fit = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System).Of(new DotnetSdk(version, temp.Combine(folder, version)));

            Assert.Equal((null, version), (fit.Unbound, fit.BoundWith?.Sdk));
            return fit.Make!(Substitute.For<IProcessRunner>(), CSharpTrees.Files, new HarnessFactory().OrchestrationStore).GetType().Assembly;
        }
    }

    /// <summary>
    /// C#'s resolver as the tool registers it answers every question of the contract its compiler's own does: one it does not hand on is answered by
    /// the contract's own default, which says nothing - no folder its children write, no SDK missing. Red where a member is added to the one and not the other.
    /// </summary>
    [Fact]
    public async Task TheRegisteredResolver_AnswersEachMemberOfTheContractItsCompilersOwnDoes()
    {
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate(Arg.Any<string>()).Returns(new DssHarness.Core.Hosts.ProgramLocation("dotnet", DssHarness.Core.Hosts.ProgramFound.Nowhere));
        var registered = CodeGraphResolvers.OfThisBuild(runner, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System).All.Single(resolver => resolver.Language == CSharpExtractor.Name);

        Assert.Empty(Answered(typeof(CSharpResolver)).Except(Answered(registered.GetType()), StringComparer.Ordinal));
        Assert.Equal(["intermediate", "generating"], registered.ChildrenWrite);
        Assert.Contains("the .NET SDK, which binds it, is not installed here", Assert.Single(await registered.LackingAsync("/tree", ["App/App.csproj"], TestContext.Current.CancellationToken)).Why, StringComparison.Ordinal);
        Assert.Empty(await registered.LackingAsync("/tree", ["App/App.md"], TestContext.Current.CancellationToken));

        static IEnumerable<string> Answered(Type type)
        {
            var map = type.GetInterfaceMap(typeof(ICodeGraphResolver));
            return map.InterfaceMethods.Zip(map.TargetMethods).Where(pair => pair.Second.DeclaringType != typeof(ICodeGraphResolver)).Select(pair => pair.First.Name);
        }
    }

    /// <summary>
    /// What a part built against the compiler's contract calls of it that a compiler lacks is each named - a type, a method, a
    /// field, the constructor of a type it lacks - and nothing it holds: a part loaded beside an older compiler.
    /// </summary>
    [Fact]
    public void WhatThePartCallsOfTheCompiler_ThatACompilerLacks_IsEachNamed()
    {
        using var temp = new TempDirectory();
        var contract = Emit(temp, "contract", "Microsoft.CodeAnalysis", "namespace Microsoft.CodeAnalysis { public class Thing { public static int A() => 1; public static int B() => 2; public static int Kept; public static int Gone; } public class Dropped { } }");
        var older = Emit(temp, "older", "Microsoft.CodeAnalysis", "namespace Microsoft.CodeAnalysis { public class Thing { public static int A() => 1; public static int Kept; } }");
        var part = Emit(temp, "part", "Part", "public static class Use { public static int Run() => Microsoft.CodeAnalysis.Thing.A() + Microsoft.CodeAnalysis.Thing.B() + Microsoft.CodeAnalysis.Thing.Kept + Microsoft.CodeAnalysis.Thing.Gone + (new Microsoft.CodeAnalysis.Dropped() is null ? 0 : 1); }", contract);
        var context = new Older(older);

        using var image = File.OpenRead(part);
        var lacking = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System).Lacking(context.LoadFromStream(image), part);

        Assert.Equal(
            ["Microsoft.CodeAnalysis.Dropped", "Microsoft.CodeAnalysis.Dropped..ctor", "Microsoft.CodeAnalysis.Thing.B", "Microsoft.CodeAnalysis.Thing.Gone"],
            lacking.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A compiler older than the package the part is built against - its assembly's version below the one the part names -
    /// serves the part where it holds every type and member the part calls: loaded once in the SDK's context, handed back
    /// whatever version is asked, so the part's code runs through it; one as old that lacks a member has that member named.
    /// </summary>
    [Fact]
    public void ACompilerOlderThanThePartsPackage_ServesThePart_WhereItHoldsWhatThePartCalls()
    {
        using var temp = new TempDirectory();
        const string Thing = "public class Thing { public static int A() => 1; public static int B() => 2; }";
        var contract = Emit(temp, "contract", "Microsoft.CodeAnalysis", $"[assembly: System.Reflection.AssemblyVersion(\"5.9.0.0\")] namespace Microsoft.CodeAnalysis {{ {Thing} }}");
        var whole = Emit(temp, "whole", "Microsoft.CodeAnalysis", $"[assembly: System.Reflection.AssemblyVersion(\"5.0.0.0\")] namespace Microsoft.CodeAnalysis {{ {Thing} }}");
        var lacking = Emit(temp, "lacking", "Microsoft.CodeAnalysis", "[assembly: System.Reflection.AssemblyVersion(\"5.0.0.0\")] namespace Microsoft.CodeAnalysis { public class Thing { public static int A() => 1; } }");
        var part = Emit(temp, "part", "Part", "public static class Use { public static int Run() => Microsoft.CodeAnalysis.Thing.A() + Microsoft.CodeAnalysis.Thing.B(); }", contract);
        var compilers = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System);

        // The other assembly a compiler is of, which the part calls nothing of.
        _ = Emit(temp, "whole", "Microsoft.CodeAnalysis.CSharp", "public static class None { }");
        _ = Emit(temp, "lacking", "Microsoft.CodeAnalysis.CSharp", "public static class None { }");

        foreach (var (compiler, lacks, runs) in new (string Compiler, string[] Lacks, int? Runs)[] { (whole, [], 3), (lacking, ["Microsoft.CodeAnalysis.Thing.B"], null) })
        {
            var context = CSharpCompilers.CompilerContext.Of(CSharpTrees.Files, Path.GetDirectoryName(compiler)!);

            using var image = File.OpenRead(part);
            var loaded = context.LoadFromStream(image);

            Assert.Equal(lacks, compilers.Lacking(loaded, part));
            Assert.Equal(new Version(5, 0, 0, 0), context.Assemblies.Single(assembly => assembly.GetName().Name == "Microsoft.CodeAnalysis").GetName().Version);

            if (runs is { } sum)
            {
                Assert.Equal(sum, (int)loaded.GetType("Use", throwOnError: true)!.GetMethod("Run")!.Invoke(null, null)!);
            }
        }
    }

    /// <summary>
    /// The compiler of every SDK on this machine loads into this process, whichever .NET it is made for: each of an SDK
    /// from the oldest C# is bound with on binds, and each older one is refused, its version said.
    /// </summary>
    [Fact]
    public async Task TheCompilerOfEachSdkOfThisMachine_LoadsHereAndBinds_OrIsRefusedAsTooOld()
    {
        var machine = new HarnessFactory().ProcessRunner;
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        var listed = await machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["--list-sdks"] }, TestContext.Current.CancellationToken);
        var compilers = new CSharpCompilers(machine, CSharpTrees.Files, TestHost.System);
        var sdks = HostProbes.ReadSdks(listed.StandardOutput);

        Assert.NotEmpty(sdks);

        foreach (var sdk in sdks)
        {
            var compiler = compilers.Of(new DotnetSdk(sdk.Version, Path.Combine(sdk.Location, sdk.Version)));

            TestContext.Current.TestOutputHelper?.WriteLine($"{sdk.Version}: {compiler.Unbound ?? "binds"}");
            Assert.Equal(CSharpCompilers.TooOld(sdk.Version), compiler.Unbound);
            Assert.Equal(sdk.Major < 10, compiler.Unbound is not null);
        }
    }

    /// <summary>C# is bound from .NET SDK 10 on, by the version alone: one that names no release is none known to be so.</summary>
    [Theory]
    [InlineData("10.0.100", false)]
    [InlineData("10.0.100-rc.1.25451.107", false)]
    [InlineData("11.0.101", false)]
    [InlineData("9.0.305", true)]
    [InlineData("8.0.404", true)]
    [InlineData("3.1.426", true)]
    [InlineData("unnamed", true)]
    public void AnSdkOlderThanTen_IsRefused_SayingItsVersionAndWhatToInstall(string version, bool refused)
        => Assert.Equal(
            refused ? $"its build runs .NET SDK {version}, and C# is bound from .NET SDK 10 on: install .NET SDK 10 or later and have its global.json name that one - the frameworks it targets may stay as they are" : null,
            CSharpCompilers.TooOld(version));

    /// <summary>
    /// A project whose global.json names an SDK older than C# is bound with is bound to nothing, said with that SDK's version and what to do, and nothing is started for it but the question of its SDK, once
    /// for two projects of the one choice; those of the tree's SDK beside them are bound, one built for .NET 8 among them. Its global.json moved to an SDK C# is bound with, it is bound.
    /// </summary>
    [Fact]
    public async Task AProjectOfAnSdkOlderThanTen_IsRefusedBeforeAnythingIsStarted_AndThoseBesideItAreBound()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        (string Path, string Text)[] files =
        [
            ("App/App.csproj", new MsbuildProject { BuildWrites = false, Frameworks = ["net8.0"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Two(); private static int Two() => 2; }\n"),
            ("Old/global.json", "{ \"sdk\": { \"version\": \"9.0.305\" } }\n"),
            ("Old/One/One.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Old/One/One.cs", "namespace One;\npublic static class Answer { public static int Of() => 1; }\n"),
            ("Old/Two/Two.csproj", new MsbuildProject { BuildWrites = false }.Text),
            ("Old/Two/Two.cs", "namespace Two;\npublic static class Answer { public static int Of() => 2; }\n"),
        ];
        build.Versions[temp.Combine("Old")] = "9.0.305";
        var front = new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

        var bound = await CSharpTrees.BoundByAsync(front, build, temp, CSharpTrees.Write(temp, files));

        foreach (var name in new[] { "One", "Two" })
        {
            var mark = Assert.Single(bound[$"Old/{name}/{name}.cs"].Extract.Dynamic);
            Assert.Equal((CodeGraphResolverMarks.Unbound, $"its project 'Old/{name}/{name}.csproj' is not compiled: {CSharpCompilers.TooOld("9.0.305")}"), (mark.Kind, mark.Why));
        }

        Assert.Empty(bound["App/Use.cs"].Extract.Dynamic);
        Assert.Contains(bound["App/Use.cs"].Extract.References, reference => reference.Name == "Two" && reference.Targets is ["csharp:/App/App.Use.Two()"]);
        var asked = Assert.Single(build.Started, request => request.WorkingDirectory!.StartsWith(temp.Combine("Old"), StringComparison.Ordinal) || request.Arguments.Any(argument => argument.Contains(temp.Combine("Old"), StringComparison.Ordinal)));
        Assert.Equal(["--version"], asked.Arguments);

        files[2] = (files[2].Path, "{ \"sdk\": { \"version\": \"10.0.100\" } }\n");
        build.Versions[temp.Combine("Old")] = "10.0.100";
        bound = await CSharpTrees.BoundByAsync(front, build, temp, CSharpTrees.Write(temp, files));

        Assert.Empty(bound["Old/One/One.cs"].Extract.Dynamic);
        Assert.Empty(bound["Old/Two/Two.cs"].Extract.Dynamic);
    }

    /// <summary>
    /// A tuple's element read by the name the code gives it is the tuple's own field, a field of <c>System.ValueTuple</c>'s -
    /// code outside the repository, no doubt of a declaration the graph holds no node of - bound by the compiler the tool ships
    /// with and by the compiler of each SDK on the machine that holds one, however a compiler places the name the code writes.
    /// </summary>
    [Fact]
    public async Task ATuplesElementReadByItsName_IsTheTuplesOwnField_ByEveryCompiler()
    {
        var machine = new HarnessFactory().ProcessRunner;
        Assert.SkipUnless(machine.Locate(CSharpProjects.Dotnet).Present, "The build tool is not on this machine.");

        var listed = await machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["--list-sdks"] }, TestContext.Current.CancellationToken);
        var compilers = new CSharpCompilers(machine, CSharpTrees.Files, TestHost.System);
        var makes = new List<(string Compiler, Func<IProcessRunner, IFileSystem, OrchestrationStore, ICodeGraphResolver> Make)> { ("shipped", (runner, files, store) => new CSharpResolver(runner, files, store, TestHost.System, [])) };

        foreach (var sdk in HostProbes.ReadSdks(listed.StandardOutput))
        {
            if (compilers.Of(new DotnetSdk(sdk.Version, Path.Combine(sdk.Location, sdk.Version))) is { Make: { } make })
            {
                makes.Add((sdk.Version, make));
            }
        }

        foreach (var (compiler, make) in makes)
        {
            using var temp = new TempDirectory();
            using var build = new MsbuildDouble();
            var resolvers = new CodeGraphResolvers([make(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore)], build);
            var tree = new CodeGraphTree(temp.Path, temp.Combine(".resolved"), CSharpTrees.Write(
                temp,
                ("P.csproj", new MsbuildProject().Text),
                ("A.cs", "using System.Linq;\n\npublic static class A\n{\n    public static string B() => Pairs().Select(pair => pair.Name).First();\n\n    private static (string Name, int Count)[] Pairs() => [(\"a\", 1)];\n}\n")));

            var bound = (await resolvers.BindAsync(resolvers.All[0], tree, _ => null, resolvers.Preparation(), TestContext.Current.CancellationToken)).Files;

            Assert.Equal((compiler, string.Empty), (compiler, string.Join("; ", bound["A.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.Unplaced).Select(mark => mark.Why))));
        }
    }

    /// <summary>
    /// The SDK a build runs is the one <c>dotnet</c> resolves from the folder the build runs in - an SDK of a folder a
    /// global.json's <c>sdk.paths</c> names among them -: its version as <c>--version</c> says, its folder the one
    /// <c>--info</c>'s Base Path names, asked in English, never a folder the version is listed under by <c>--list-sdks</c>; and
    /// one whose folder <c>--info</c> does not name is said so, naming the SDK and the folder.
    /// </summary>
    [Fact]
    public async Task TheSdkABuildRuns_IsTheFolderDotnetResolvesItFrom_NeverOneItsVersionIsListedUnder()
    {
        using var temp = new TempDirectory();
        var own = temp.Combine("tools", "dotnet", "sdk", "19.9.9");
        var listed = temp.Combine("installed", "sdk");
        var info = $".NET SDK:\n Version:           19.9.9\n\nRuntime Environment:\n OS Name:     any\n {CSharpCompilers.BasePath}   {own}{Path.DirectorySeparatorChar}\n\nHost:\n  Version:      9.0.0\n\n.NET SDKs installed:\n  19.9.9 [{listed}]\n";
        var dotnet = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = info, ["--list-sdks"] = $"19.9.9 [{listed}]\n" });

        var (sdk, why) = await new CSharpCompilers(dotnet, CSharpTrees.Files, TestHost.System).SdkAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.Null(why);
        Assert.Equal(new DotnetSdk("19.9.9", own), sdk);
        Assert.Equal(new List<(string, string?, string?)> { ("--version", temp.Path, null), ("--info", temp.Path, "en") }, dotnet.Asked);

        var nameless = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = "Host:\n  Version:      9.0.0\n" });
        (sdk, why) = await new CSharpCompilers(nameless, CSharpTrees.Files, TestHost.System).SdkAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.Null(sdk);
        Assert.Equal($"where the SDK '19.9.9' its build runs in '{temp.Path}' is installed cannot be told: 'dotnet --info' names no 'Base Path:'", why);
    }

    /// <summary>
    /// A tree whose SDK cannot be told is read by the compiler the tool ships with, so what its files declare is known; its projects of the one choice are each refused by one question more, asked in the bind they
    /// are of, and by the next bind's own.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseSdkCannotBeTold_IsRead_AndItsProjectsAreRefusedByOneQuestionABind()
    {
        using var temp = new TempDirectory();
        var dotnet = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "\n" });
        var compilers = new CSharpCompilers(dotnet, CSharpTrees.Files, TestHost.System);
        var reading = (await new CSharpSdkResolver(dotnet, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System).ReadingAsync(temp.Path, TestContext.Current.CancellationToken))!;

        Assert.Null(reading.Untold);
        Assert.NotEmpty(reading.Extractors);
        dotnet.Asked.Clear();

        for (var bind = 1; bind <= 2; bind++)
        {
            var begun = CodeGraphBind.Begin();

            foreach (var project in new[] { "One", "Two", "Three" })
            {
                Assert.Equal((null, $"the SDK its build runs in '{temp.Combine(project)}' cannot be told: 'dotnet --version' named no version"), await compilers.SdkFolderAsync(temp.Combine(project), TestContext.Current.CancellationToken));
            }

            Assert.Equal(bind, dotnet.Asked.Count);
            _ = await begun.EndAsync();
        }
    }

    /// <summary>
    /// A compiler whose load fails for any cause but a stop - here the part's own metadata, which cannot be read - binds
    /// nothing, said naming the SDK and the folder, never thrown; and it is kept so, loaded once however often it is asked.
    /// </summary>
    [Fact]
    public void ACompilerWhoseLoadFails_BindsNothing_NamingTheSdkAndTheFolder_LoadedOnce()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var folder = temp.Combine("19.9.9", "Roslyn", "bincore");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.dll"));
        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.CSharp.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.CSharp.dll"));
        var compilers = new CSharpCompilers(Substitute.For<IProcessRunner>(), new UnreadImage(CSharpTrees.Files, typeof(CSharpCompilers).Assembly.Location), TestHost.System);
        var sdk = new DotnetSdk("19.9.9", temp.Combine("19.9.9"));

        var unfit = compilers.Of(sdk);

        Assert.Equal($"SDK '19.9.9''s compiler at '{folder}' cannot be loaded to bind C# with: the file is held by another process", unfit.Unbound);
        Assert.Null(unfit.Make);
        Assert.Same(unfit, compilers.Of(sdk));
        Assert.Equal(1, compilers.Loads);
    }

    /// <summary>
    /// A compiler built for a newer .NET runtime than this process has - an SDK's as a system's own packages build it, of the runtime
    /// that SDK ships - binds nothing, and its why is that alone: the SDK, the runtime its compiler needs and the one this
    /// process runs on; never a member it is said to lack, nor the name of a file the runtime did not find.
    /// </summary>
    [Fact]
    public void ACompilerOfANewerRuntimeThanTheProcessHas_BindsNothing_NamingBothRuntimes()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var folder = temp.Combine("19.9.9", "Roslyn", "bincore");
        Directory.CreateDirectory(folder);
        var newer = Environment.Version.Major + 1;

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            File.Copy(Path.Combine(shipped, name + ".dll"), Path.Combine(folder, name + ".dll"));
            // A compiler of its own, by its id: the process keeps one load for each content.
            Remade(Path.Combine(folder, name + ".dll"));
            OfRuntime(Path.Combine(folder, name + ".dll"), newer);
        }

        var unfit = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System).Of(new DotnetSdk("19.9.9", temp.Combine("19.9.9")));

        Assert.Equal($"SDK '19.9.9''s compiler at '{folder}' needs the .NET runtime {newer}.0, and this process runs on {Environment.Version}, so it cannot be loaded to bind C# with - install that .NET runtime, or name in the tree's global.json an SDK whose compiler this process can load", unfit.Unbound);
        Assert.Null(unfit.Make);
        Assert.Null(unfit.BoundWith);
    }

    /// <summary>
    /// A compiler's load a stop ends - here while the part's metadata is read, the compiler loaded beside it - goes on as it
    /// came, no answer kept, so the next ask loads it again, in the one context the process keeps of that compiler. Red where
    /// a stop is taken for the compiler's why, or each load it ended leaves a compiler of its own for as long as the process runs.
    /// </summary>
    [Fact]
    public void ACompilersLoadAStopEnds_IsAskedAgain_InTheOneContextOfThatCompiler()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var folder = temp.Combine("19.9.6", "Roslyn", "bincore");
        Directory.CreateDirectory(folder);

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            File.Copy(Path.Combine(shipped, name + ".dll"), Path.Combine(folder, name + ".dll"));
        }

        Remade(Path.Combine(folder, CSharpCompilers.CompilerAssemblies[0] + ".dll"));
        var before = AssemblyLoadContext.All.Count(Ours);
        var stopped = new StoppedImage(CSharpTrees.Files, typeof(CSharpCompilers).Assembly.Location);
        var compilers = new CSharpCompilers(Substitute.For<IProcessRunner>(), stopped, TestHost.System);
        var sdk = new DotnetSdk("19.9.6", temp.Combine("19.9.6"));

        Assert.ThrowsAny<OperationCanceledException>(() => compilers.Of(sdk));
        Assert.Equal((1, 1), (stopped.Seen, AssemblyLoadContext.All.Count(Ours) - before));

        Assert.ThrowsAny<OperationCanceledException>(() => compilers.Of(sdk));
        Assert.Equal((2, 2, 1), (compilers.Loads, stopped.Seen, AssemblyLoadContext.All.Count(Ours) - before));

        // A context of this row's own compiler, which no other row's is: its id was made here.
        bool Ours(AssemblyLoadContext each) => each.Name!.Contains(CSharpAssemblyIds.Of(CSharpTrees.Files, Path.Combine(folder, CSharpCompilers.CompilerAssemblies[0] + ".dll"))!, StringComparison.Ordinal);
    }

    /// <summary>
    /// A root the front's judgements chose a compiler for is what a project below it is prepared by while a place of a tree at
    /// that root is held: a place let go leaves it to the places left, and the last one takes it with it, so a project below
    /// it - whose own global.json makes a choice of its own - is asked of <c>dotnet</c> from its own folder - never by a
    /// compiler no place holds. Two places of one root ask its choice once.
    /// </summary>
    [Fact]
    public async Task ARootsCompiler_GoesWithTheLastPlaceOfIt()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var sdk = temp.Combine("sdk", "19.9.9");
        var folder = Path.Combine(sdk, "Roslyn", "bincore");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.dll"));
        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.CSharp.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.CSharp.dll"));
        var root = temp.Combine("tree");
        var app = Path.Combine(root, "App");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "global.json"), "{ \"sdk\": { \"version\": \"19.9.9\" } }\n");
        var dotnet = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = $" {CSharpCompilers.BasePath}   {sdk}\n" });
        var front = new CSharpSdkResolver(dotnet, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);
        var none = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal);
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);

        _ = await front.GeneratingAsync(new CodeGraphGenerating(new CodeGraphTree(root, temp.Combine("one"), entries), none, null, []), TestContext.Current.CancellationToken);
        _ = await front.GeneratingAsync(new CodeGraphGenerating(new CodeGraphTree(root, temp.Combine("two"), entries), none, null, []), TestContext.Current.CancellationToken);
        front.Dropped(temp.Combine("one"));
        _ = await front.Preparation.StandingAsync(Path.Combine(app, "App.csproj"), TestContext.Current.CancellationToken);

        Assert.Equal(new List<(string, string?, string?)> { ("--version", root, null), ("--info", root, "en") }, dotnet.Asked);

        front.Dropped(temp.Combine("two"));
        _ = await front.Preparation.StandingAsync(Path.Combine(app, "App.csproj"), TestContext.Current.CancellationToken);

        Assert.Equal(new List<(string, string?, string?)> { ("--version", root, null), ("--info", root, "en"), ("--version", app, null), ("--info", app, "en") }, dotnet.Asked);
        Assert.Equal(1, front.Loads);
    }

    /// <summary>
    /// The SDK a tree's build runs is asked of <c>dotnet</c> once a choice - the <c>dotnet</c> found and the global.json found,
    /// by its content - however many times its trees are read, as every sync reads them: as many questions for one reading as
    /// for many, and for a second tree of the same choice none; a global.json come or changed, or another <c>dotnet</c>, asks
    /// anew. An answer that names no SDK is kept by none, said of each tree's own folder: each reading asks again until one is
    /// named, which is kept.
    /// </summary>
    [Fact]
    public async Task TheSdkATreesBuildRuns_IsAskedOnceAChoice_HoweverOftenItsTreesAreRead()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var sdk = temp.Combine("sdk", "19.9.9");
        var folder = Path.Combine(sdk, "Roslyn", "bincore");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.dll"));
        File.Copy(Path.Combine(shipped, "Microsoft.CodeAnalysis.CSharp.dll"), Path.Combine(folder, "Microsoft.CodeAnalysis.CSharp.dll"));
        var root = temp.Combine("tree");
        var other = temp.Combine("other");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(other);
        var answers = new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = $" {CSharpCompilers.BasePath}   {sdk}\n" };

        // As many questions whether its trees are read once or eight times.
        foreach (var times in new[] { 1, 8 })
        {
            var dotnet = new AskedDotnet(answers);
            var front = new CSharpSdkResolver(dotnet, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

            for (var time = 0; time < times; time++)
            {
                Assert.Null((await front.ReadingAsync(root, TestContext.Current.CancellationToken))!.Untold);
                Assert.Null((await front.ReadingAsync(other, TestContext.Current.CancellationToken))!.Untold);
            }

            Assert.Equal(new List<(string, string?, string?)> { ("--version", root, null), ("--info", root, "en") }, dotnet.Asked);
        }

        var asked = new AskedDotnet(answers);
        var reader = new CSharpSdkResolver(asked, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);
        _ = await reader.ReadingAsync(root, TestContext.Current.CancellationToken);

        // A global.json come, then changed, then another dotnet: each a choice asked once.
        File.WriteAllText(Path.Combine(root, "global.json"), "{ \"sdk\": { \"version\": \"19.9.9\" } }\n");
        _ = await reader.ReadingAsync(root, TestContext.Current.CancellationToken);
        _ = await reader.ReadingAsync(root, TestContext.Current.CancellationToken);
        File.WriteAllText(Path.Combine(root, "global.json"), "{ \"sdk\": { \"version\": \"19.9.9\", \"rollForward\": \"latestFeature\" } }\n");
        _ = await reader.ReadingAsync(root, TestContext.Current.CancellationToken);
        asked.At = temp.Combine("elsewhere", "dotnet");
        _ = await reader.ReadingAsync(root, TestContext.Current.CancellationToken);
        _ = await reader.ReadingAsync(root, TestContext.Current.CancellationToken);

        Assert.Equal(4 * 2, asked.Asked.Count);
        Assert.All(asked.Asked, question => Assert.Equal(root, question.Folder));
        Assert.Equal(1, reader.Loads);

        // An answer that names no SDK, asked each time under no bind, said of the folder of each tree that makes the choice.
        var finding = new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = "Host:\n  Version:      9.0.0\n" };
        var nameless = new AskedDotnet(finding);
        var untold = new CSharpCompilers(nameless, CSharpTrees.Files, TestHost.System);

        foreach (var tree in new[] { other, other, temp.Combine("sdk") })
        {
            Assert.Equal($"where the SDK '19.9.9' its build runs in '{tree}' is installed cannot be told: 'dotnet --info' names no 'Base Path:'", (await untold.SdkAsync(tree, TestContext.Current.CancellationToken)).Why);
        }

        Assert.Equal(3 * 2, nameless.Asked.Count);

        // Installed as the run lasts, it is named, and asked no more.
        finding["--info"] = answers["--info"];
        Assert.Null((await untold.SdkAsync(other, TestContext.Current.CancellationToken)).Why);
        Assert.Null((await untold.SdkAsync(other, TestContext.Current.CancellationToken)).Why);
        Assert.Equal(4 * 2, nameless.Asked.Count);
    }

    /// <summary>
    /// An ask another's stop ended answers no one who waited on it: one not stopped asks itself, and is told the SDK. Red where
    /// it is ended by a stop that was never its own.
    /// </summary>
    [Fact]
    public async Task AnAskAnothersStopEnded_IsAskedAgain_ByTheOneThatWaitedOnIt()
    {
        using var temp = new TempDirectory();
        var dotnet = new HeldDotnet(new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = $" {CSharpCompilers.BasePath}   {temp.Combine("19.9.9")}\n" }));
        var compilers = new CSharpCompilers(dotnet, CSharpTrees.Files, TestHost.System);
        using var stop = new CancellationTokenSource();
        var stopped = compilers.SdkAsync(temp.Path, stop.Token);
        await dotnet.Reached.Task.WaitAsync(TestContext.Current.CancellationToken);
        var waiting = compilers.SdkAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.False(waiting.IsCompleted);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);
        Assert.Equal((new DotnetSdk("19.9.9", temp.Combine("19.9.9")), (string?)null), await waiting);
        Assert.Equal(2, dotnet.Versions);
    }

    /// <summary>
    /// A tree whose global.json cannot be read makes a choice no one knows, so <c>dotnet</c> is asked of it each time - never
    /// answered for by what was told while it could not be. Red where such a choice is kept as that of no global.json.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseGlobalJsonCannotBeRead_IsAskedOfEachTime()
    {
        using var temp = new TempDirectory();
        var settings = temp.Combine("global.json");
        File.WriteAllText(settings, "{ }\n");
        var dotnet = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = $" {CSharpCompilers.BasePath}   {temp.Combine("19.9.9")}\n" });
        var compilers = new CSharpCompilers(dotnet, new UnreadImage(CSharpTrees.Files, CSharpTrees.Files.ResolveLinks(settings)), TestHost.System);

        Assert.Null((await compilers.SdkAsync(CSharpTrees.Files.ResolveLinks(temp.Path), TestContext.Current.CancellationToken)).Why);
        Assert.Null((await compilers.SdkAsync(CSharpTrees.Files.ResolveLinks(temp.Path), TestContext.Current.CancellationToken)).Why);
        Assert.Equal(2 * 2, dotnet.Asked.Count);
    }

    /// <summary>
    /// A tree reached through a link is looked above as the <c>dotnet</c> started in it looks: above where the link leads, as
    /// Linux and macOS name a process the folder it is in, and above the link on Windows - so the global.json that chooses its
    /// SDK is the choice asked anew once it changes, and the other, which chooses nothing there, asks nothing. Red where
    /// every system's look is of the path as it is spelled.
    /// </summary>
    [Fact]
    public async Task ATreeReachedThroughALink_IsLookedAboveAsDotnetLooks_ForTheGlobalJsonThatChoosesItsSdk()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("real", "tree"));
        Directory.CreateDirectory(temp.Combine("linked"));
        var tree = temp.Combine("linked", "tree");
        Link(tree, temp.Combine("real", "tree"));
        var read = OperatingSystem.IsWindows() ? "linked" : "real";
        var dotnet = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = $" {CSharpCompilers.BasePath}   {temp.Combine("19.9.9")}\n" });
        var compilers = new CSharpCompilers(dotnet, CSharpTrees.Files, TestHost.System);

        _ = await compilers.SdkAsync(tree, TestContext.Current.CancellationToken);
        File.WriteAllText(temp.Combine(read == "real" ? "linked" : "real", "global.json"), "{ }\n");
        _ = await compilers.SdkAsync(tree, TestContext.Current.CancellationToken);

        Assert.Equal(2, dotnet.Asked.Count);
        Assert.Equal(Path.Combine(OperatingSystem.IsWindows() ? tree : CSharpTrees.Files.ResolveLinks(tree), "global.json"), Nearest(() => File.WriteAllText(Path.Combine(tree, "global.json"), "{ }\n")));

        File.Delete(Path.Combine(tree, "global.json"));
        File.WriteAllText(temp.Combine(read, "global.json"), "{ \"sdk\": { \"version\": \"19.9.9\" } }\n");
        _ = await compilers.SdkAsync(tree, TestContext.Current.CancellationToken);

        Assert.Equal(4, dotnet.Asked.Count);

        string? Nearest(Action made)
        {
            made();
            return DssHarness.Core.Projects.DotnetTestPlatform.SettingsFrom(CSharpTrees.Files, tree);
        }

        static void Link(string link, string target)
        {
            if (OperatingSystem.IsWindows())
            {
                TestLinks.Junction(link, target);
            }
            else
            {
                Directory.CreateSymbolicLink(link, target);
            }
        }
    }

    /// <summary>
    /// A global.json the system would not let be looked at makes no choice known, as one that cannot be read makes none: the
    /// SDK is asked of <c>dotnet</c> at each reading of the tree, never once as of a tree with no global.json, whose answer
    /// would stand for whatever the file comes to say. Red where the look alone decides that none is there.
    /// </summary>
    [Fact]
    public async Task AGlobalJsonThatCannotBeLookedAt_MakesNoChoiceKnown_SoTheSdkIsAskedEachTime()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        Directory.CreateDirectory(root);
        var asked = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = "Host:\n  Version:      9.0.0\n" });
        var compilers = new CSharpCompilers(asked, new UnlookedAt(CSharpTrees.Files, Path.Combine(root, "global.json")), TestHost.System);

        for (var time = 0; time < 2; time++)
        {
            Assert.Equal(
                $"where the SDK '19.9.9' its build runs in '{root}' is installed cannot be told: 'dotnet --info' names no 'Base Path:'",
                (await compilers.SdkAsync(root, TestContext.Current.CancellationToken)).Why);
        }

        Assert.Equal(new List<(string, string?, string?)> { ("--version", root, null), ("--info", root, "en"), ("--version", root, null), ("--info", root, "en") }, asked.Asked);
    }

    /// <summary>
    /// A compiler a run found unfit for what an assembly it reads holds - bytes of no image where the compiler should be, there
    /// all the same - is loaded again in that run once the assembly is put right, as each project's key, which reads the same
    /// ids, sees it move, and binds; asked again while it stands as it was, it is not loaded again. Red where only a compiler
    /// an assembly of which was gone is loaded again: one unfit for any other cause stays so for the run.
    /// </summary>
    [Fact]
    public void ACompilerUnfitForWhatAnAssemblyItReadsHolds_IsLoadedAgainInTheRun_OnceItIsPutRight()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var sdk = temp.Combine("19.9.9");
        var folder = Path.Combine(sdk, "Roslyn", "bincore");
        var broken = Path.Combine(folder, CSharpCompilers.CompilerAssemblies[0] + ".dll");
        Directory.CreateDirectory(folder);

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            File.Copy(Path.Combine(shipped, name + ".dll"), Path.Combine(folder, name + ".dll"));
        }

        File.WriteAllText(broken, "no image\n");
        var compilers = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System);
        var unfit = compilers.Of(new DotnetSdk("19.9.9", sdk));
        _ = compilers.Of(new DotnetSdk("19.9.9", sdk));

        Assert.StartsWith($"SDK '19.9.9''s compiler at '{folder}' cannot be loaded to bind C# with: ", unfit.Unbound, StringComparison.Ordinal);
        Assert.Equal(1, compilers.Loads);

        File.Copy(Path.Combine(shipped, CSharpCompilers.CompilerAssemblies[0] + ".dll"), broken, overwrite: true);
        var fit = compilers.Of(new DotnetSdk("19.9.9", sdk));
        _ = compilers.Of(new DotnetSdk("19.9.9", sdk));

        Assert.Equal((null, true, 2), (fit.Unbound, fit.Make is not null, compilers.Loads));
    }

    /// <summary>
    /// A tree's compiler loaded again in the run - fit before and after, an assembly it reads rewritten in place under another
    /// MVID, as another build of the SDK leaves it - binds the tree through the new load: the next reading of the root is
    /// answered by a resolver made of that load, which the next judgement keeps, and the resolver of the load before forgets
    /// the place it held; asked again while the assembly stands, neither is made again. A telling of the tree's generators made
    /// before is handed to no resolver of the new load: every project is told, said why - another load of a compiler, its own
    /// SDK's loaded again among the causes. Red where the front keeps one resolver a folder, made of the first load, which
    /// every project's key - reading the new ids - is bound by all the same, or the why names another SDK alone.
    /// </summary>
    [Fact]
    public async Task ACompilerLoadedAgainAsAnAssemblyItReadsMoves_BindsTheTreeThroughTheNewLoad_TheOldOneLettingItsPlaceGo()
    {
        using var temp = new TempDirectory();
        var sdk = temp.Combine("19.9.9");
        Compilers(sdk);
        using var trees = new TempDirectory();
        var tree = new CodeGraphTree(trees.Path, temp.Combine("one"), new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal));
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        var made = new List<(CSharpCompiler Compiler, ToldResolver Resolver)>();
        var front = new CSharpSdkResolver(new AskedDotnet(answers), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, Made);
        Runs(answers, trees, sdk);

        var whole = new List<string>();
        _ = await front.JudgeAsync(tree, TestContext.Current.CancellationToken);
        _ = await front.ReadingAsync(trees.Path, TestContext.Current.CancellationToken);
        var told = await ToldAsync(null);

        Assert.Equal((1, 1), (front.Loads, made.Count));
        Assert.Empty(whole);

        Remade(Path.Combine(sdk, "Roslyn", "bincore", CSharpCompilers.CompilerAssemblies[0] + ".dll"));
        _ = await front.ReadingAsync(trees.Path, TestContext.Current.CancellationToken);
        _ = await front.JudgeAsync(tree, TestContext.Current.CancellationToken);
        _ = await ToldAsync(told);

        Assert.Equal((2, 2), (front.Loads, made.Count));
        Assert.NotSame(made[0].Compiler, made[1].Compiler);
        Assert.Equal([tree.Place], made[0].Resolver.Forgotten);
        Assert.Empty(made[1].Resolver.Forgotten);
        Assert.Equal([CSharpSdkResolver.WholeToldByAnother], whole);
        Assert.Contains("its own SDK's loaded again", whole[0], StringComparison.Ordinal);

        // The front's telling of the tree's generators, following the one given, each why every project is told kept in whole.
        Task<CodeGraphGenerated> ToldAsync(CodeGraphGenerated? given)
            => front.GeneratingAsync(
                new CodeGraphGenerating(tree, new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal), given, []) { ToldWhole = whole.Add },
                TestContext.Current.CancellationToken);

        // One resolver a load, recorded with the load it was made of.
        ICodeGraphResolver Made(CSharpCompiler compiler)
        {
            var resolver = new ToldResolver();
            made.Add((compiler, resolver));
            return resolver;
        }
    }

    /// <summary>
    /// What a failed child of a resolver said is what it wrote to its error stream, each line but a blank one or a web address
    /// alone: a <c>dotnet</c> whose global.json names an SDK not installed says so - never the address its message ends on -;
    /// a run that wrote no error says its last line, one that wrote nothing its exit code, and a build's error lines are
    /// said alone.
    /// </summary>
    [Fact]
    public void WhatAFailedChildSaid_IsItsErrorText_NeverTheAddressItEndsOn()
    {
        const string NotFound = "The command could not be loaded, possibly because:\n  * You intended to execute a .NET application:\n      The application '--version' does not exist.\n  * You intended to execute a .NET SDK command:\n      A compatible .NET SDK was not found.\n\nRequested SDK version: 99.0.100\nglobal.json file: /tree/global.json\n\nLearn about SDK resolution:\nhttps://aka.ms/dotnet/sdk-not-found\n";
        static string Said(int exit, string output, string error) => ResolverChildren.Said(new ProcessResult(exit, output, error, TimeSpan.Zero, TimedOut: false));

        Assert.Equal(
            "The command could not be loaded, possibly because:; * You intended to execute a .NET application:; The application '--version' does not exist; * You intended to execute a .NET SDK command:; A compatible .NET SDK was not found; Requested SDK version: 99.0.100; global.json file: /tree/global.json; Learn about SDK resolution:",
            Said(145, string.Empty, NotFound));
        Assert.Equal("the last line", Said(1, "a line\nthe last line\n", "http://example.invalid/more\n"));
        Assert.Equal("it exited with 3", Said(3, string.Empty, string.Empty));
        Assert.Equal("App.cs(1,1): error CS0103: no such name", Said(1, "App.cs(1,1): error CS0103: no such name\n", "a line it wrote\n"));
    }

    /// <summary>
    /// What the front is asked of a tree it has not judged - its telling of generators and of units, and the command that
    /// prepares a project of the tree - asks <c>dotnet</c> the SDK the tree's build runs as its caller asked it, awaited and
    /// stopped by the caller's stop: a stop asked before is the answer of each, never one the ask blocks on nor one it waits out.
    /// </summary>
    [Fact]
    public async Task WhatTheFrontIsAskedOfATreeItHasNotJudged_AsksTheSdkAsItsCallerAsks_StoppedByTheCallersStop()
    {
        using var temp = new TempDirectory();
        var dotnet = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = "Host:\n  Version:      9.0.0\n" });
        var front = new CSharpSdkResolver(dotnet, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);
        var tree = new CodeGraphTree(temp.Path, temp.Combine("resolved"), new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal));
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => front.GeneratingAsync(new CodeGraphGenerating(tree, new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal), null, []), stop.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => front.UnitsOfAsync(tree, _ => null, new HashSet<string>(StringComparer.Ordinal), stop.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => front.Preparation.PrepareAsync(temp.Combine("App", "App.csproj"), temp.Path, stop.Token));
        Assert.Equal(new List<(string, string?, string?)> { ("--version", temp.Path, null), ("--version", temp.Path, null), ("--version", temp.Combine("App"), null) }, dotnet.Asked);
    }

    /// <summary>
    /// A judgement of a tree whose build has come to run an SDK whose compiler binds nothing lets the tree's place go before it
    /// raises: no later question of the tree is answered by the compiler of the SDK it ran before, each refused with the new
    /// SDK's why.
    /// </summary>
    [Fact]
    public async Task AJudgementThatCannotChooseACompiler_LetsThePlaceGo_SoTheOldCompilerAnswersNothingOfIt()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var fit = temp.Combine("fit", "19.9.9");
        var bincore = Path.Combine(fit, "Roslyn", "bincore");
        var unfit = temp.Combine("unfit", "19.9.8");
        Directory.CreateDirectory(bincore);
        Directory.CreateDirectory(unfit);

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            File.Copy(Path.Combine(shipped, name + ".dll"), Path.Combine(bincore, name + ".dll"));
        }

        using var trees = new TempDirectory();
        var entries = CSharpTrees.Write(trees, ("P.csproj", new MsbuildProject().Text), ("A.cs", "public static class A { public static int B() => 1; }\n"));
        var tree = new CodeGraphTree(trees.Path, temp.Combine("resolved"), entries);
        var answers = new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = $" {CSharpCompilers.BasePath}   {fit}\n" };
        var front = new CSharpSdkResolver(new AskedDotnet(answers), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);

        _ = await front.JudgeAsync(tree, TestContext.Current.CancellationToken);

        // The tree's build comes to run another SDK: a global.json is a choice asked anew.
        File.WriteAllText(Path.Combine(trees.Path, "global.json"), "{ \"sdk\": { \"version\": \"19.9.8\" } }\n");
        answers["--version"] = "19.9.8\n";
        answers["--info"] = $" {CSharpCompilers.BasePath}   {unfit}\n";
        var compiler = await new CSharpCompilers(new AskedDotnet(answers), CSharpTrees.Files, TestHost.System).OfAsync(trees.Path, TestContext.Current.CancellationToken);
        var why = compiler.Unbound!;

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => front.JudgeAsync(tree, TestContext.Current.CancellationToken));
        var units = await front.UnitsOfAsync(tree, _ => null, new HashSet<string>(StringComparer.Ordinal), TestContext.Current.CancellationToken);

        Assert.Equal((why, why), (refused.Message, units("A.cs").Untold));
    }

    /// <summary>
    /// A judgement its caller stopped found nothing of the SDK the tree's build runs, so the place stays held by the resolver
    /// that holds it, which forgets nothing. Red where whatever ends a judgement lets the place go.
    /// </summary>
    [Fact]
    public async Task AJudgementItsCallerStopped_LeavesThePlaceHeld()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var bincore = temp.Combine("19.9.9", "Roslyn", "bincore");
        Directory.CreateDirectory(bincore);

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            File.Copy(Path.Combine(shipped, name + ".dll"), Path.Combine(bincore, name + ".dll"));
        }

        using var trees = new TempDirectory();
        var tree = new CodeGraphTree(trees.Path, temp.Combine("one"), new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal));
        var dotnet = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = $" {CSharpCompilers.BasePath}   {temp.Combine("19.9.9")}\n" });
        var told = new ToldResolver();
        var front = new CSharpSdkResolver(dotnet, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, _ => told);
        _ = await front.JudgeAsync(tree, TestContext.Current.CancellationToken);

        // A global.json is a choice asked anew, and the ask is stopped.
        File.WriteAllText(Path.Combine(trees.Path, "global.json"), "{ }\n");
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => front.JudgeAsync(tree, stop.Token));
        Assert.Empty(told.Forgotten);
        Assert.Equal(3, dotnet.Asked.Count);
    }

    /// <summary>
    /// The resolver that holds a place forgets it once its root is chosen another compiler - by a judgement of one of its
    /// trees, each place of the root then, or by a reading of the root - and once the place is dropped; every place of a root
    /// is held by the one compiler last chosen for it, so no question of a tree is answered by the compiler of an SDK its
    /// build no longer runs, and a place no resolver holds is told to none.
    /// </summary>
    [Fact]
    public async Task APlacesResolver_ForgetsIt_WhenItsRootIsChosenAnotherCompiler_AndWhenItIsDropped()
    {
        using var temp = new TempDirectory();
        Compilers(temp.Combine("a", "19.9.9"), temp.Combine("b", "19.9.7"));
        using var trees = new TempDirectory();
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);
        var none = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal);
        var (one, two) = (new CodeGraphTree(trees.Path, temp.Combine("one"), entries), new CodeGraphTree(trees.Path, temp.Combine("two"), entries));
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        var told = new Dictionary<string, ToldResolver>(StringComparer.Ordinal);
        var front = new CSharpSdkResolver(new AskedDotnet(answers), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, Made);

        Runs(answers, trees, temp.Combine("a", "19.9.9"));
        _ = await front.JudgeAsync(one, TestContext.Current.CancellationToken);
        _ = await front.GeneratingAsync(new CodeGraphGenerating(two, none, null, []), TestContext.Current.CancellationToken);

        Assert.Empty(told["19.9.9"].Forgotten);

        // A judgement of one tree of the root chooses another compiler: both places of the root are let go.
        Runs(answers, trees, temp.Combine("b", "19.9.7"));
        _ = await front.JudgeAsync(one, TestContext.Current.CancellationToken);

        Assert.Equal([one.Place, two.Place], told["19.9.9"].Forgotten);
        Assert.Empty(told["19.9.7"].Forgotten);

        // A reading of the root chooses the first again: the place the second held is let go before any judgement.
        Runs(answers, trees, temp.Combine("a", "19.9.9"));
        _ = await front.ReadingAsync(trees.Path, TestContext.Current.CancellationToken);

        Assert.Equal([one.Place], told["19.9.7"].Forgotten);

        // A place held again, then dropped, is forgotten by the one that holds it; one no resolver holds is told to none.
        _ = await front.GeneratingAsync(new CodeGraphGenerating(one, none, null, []), TestContext.Current.CancellationToken);
        front.Dropped(one.Place);
        front.Dropped(two.Place);

        Assert.Equal([one.Place, two.Place, one.Place], told["19.9.9"].Forgotten);
        Assert.Equal([one.Place], told["19.9.7"].Forgotten);
        Assert.Equal(["19.9.7", "19.9.9"], told.Keys.Order(StringComparer.Ordinal));

        // One resolver a compiler, made once, kept by its SDK's version.
        ICodeGraphResolver Made(CSharpCompiler compiler)
        {
            var made = new ToldResolver();
            told.Add(compiler.Sdk.Version, made);
            return made;
        }
    }

    /// <summary>
    /// Where no compiler is to be had for a root - its SDK holds none - a judgement of one of its trees and a reading of it
    /// alike let go of every place of the root, each forgotten by the resolver that held it; and a place judged at another
    /// root is let go by the resolver that held it at the first, by whichever of the two found none or another.
    /// </summary>
    [Fact]
    public async Task EveryPlaceOfARoot_IsLetGo_WhereNoCompilerIsToBeHad_AndAPlaceHeldAtAnotherRoot()
    {
        using var temp = new TempDirectory();
        using var trees = new TempDirectory();
        using var elsewhere = new TempDirectory();
        Compilers(temp.Combine("a", "19.9.9"));
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);
        var (one, two) = (new CodeGraphTree(trees.Path, temp.Combine("one"), entries), new CodeGraphTree(trees.Path, temp.Combine("two"), entries));
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        var told = new ToldResolver();
        var front = new CSharpSdkResolver(new AskedDotnet(answers), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, _ => told);

        foreach (var judged in new[] { true, false })
        {
            Runs(answers, trees, temp.Combine("a", "19.9.9"));
            _ = await front.JudgeAsync(one, TestContext.Current.CancellationToken);
            _ = await front.JudgeAsync(two, TestContext.Current.CancellationToken);
            told.Forgotten.Clear();

            // The root's global.json changed, so its SDK is asked anew, and it holds no compiler.
            answers["--info"] = $" {CSharpCompilers.BasePath}   {temp.Combine("none", "19.9.9")}\n";
            File.WriteAllText(Path.Combine(trees.Path, "global.json"), $"{{ \"sdk\": {{ \"version\": \"{(judged ? "1.0.0" : "2.0.0")}\" }} }}\n");

            if (judged)
            {
                await Assert.ThrowsAsync<CSharpCompilerException>(() => front.JudgeAsync(one, TestContext.Current.CancellationToken));
            }
            else
            {
                Assert.NotNull((await front.ReadingAsync(trees.Path, TestContext.Current.CancellationToken))!.Untold);
            }

            Assert.Equal([one.Place, two.Place], told.Forgotten);
        }

        // A place judged at another root: let go by the resolver that held it, which holds it at the new one.
        Runs(answers, trees, temp.Combine("a", "19.9.9"));
        _ = await front.JudgeAsync(one, TestContext.Current.CancellationToken);
        told.Forgotten.Clear();
        Runs(answers, elsewhere, temp.Combine("a", "19.9.9"));
        _ = await front.JudgeAsync(one with { Root = elsewhere.Path }, TestContext.Current.CancellationToken);

        Assert.Equal([one.Place], told.Forgotten);

        // Judged at the first again, where none is to be had now: no place of that root is held, and its own, held at the other, is let go.
        told.Forgotten.Clear();
        answers["--info"] = $" {CSharpCompilers.BasePath}   {temp.Combine("none", "19.9.9")}\n";
        File.WriteAllText(Path.Combine(trees.Path, "global.json"), "{ \"sdk\": { \"version\": \"3.0.0\" } }\n");
        await Assert.ThrowsAsync<CSharpCompilerException>(() => front.JudgeAsync(one, TestContext.Current.CancellationToken));

        Assert.Equal([one.Place], told.Forgotten);
    }

    /// <summary>
    /// A telling of a tree's generators made by the resolver of one SDK's compiler is never handed to another's: the sync after
    /// the tree's global.json chose another SDK tells every project, said once why, and fails at nothing; the telling it
    /// makes is followed by the next, which says none. Both compilers are loaded as a run loads them, each of a content of its
    /// own, so the two tellings are of types neither compiler's resolver could read of the other.
    /// </summary>
    [Fact]
    public async Task ATellingAnotherSdksCompilerMade_IsNotFollowed_AndEveryProjectIsToldSayingWhy()
    {
        using var temp = new TempDirectory();
        using var trees = new TempDirectory();
        Compilers(temp.Combine("a", "19.9.9"), temp.Combine("b", "19.9.7"));
        Remade(temp.Combine("b", "19.9.7", "Roslyn", "bincore", CSharpCompilers.CompilerAssemblies[0] + ".dll"));
        var text = new MsbuildProject().Text;
        var entries = CSharpTrees.Write(trees, ("P.csproj", text));
        var reader = CodeGraphExtractors.OfThisBuild.ClaimantsOf("P.csproj")[0].Extractor;
        var files = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal) { ["P.csproj"] = new("P.csproj", reader.Language, reader.Extract(new CodeFileInput("P.csproj", text))) };
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        var front = new CSharpSdkResolver(new AskedDotnet(answers), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);
        var tree = new CodeGraphTree(trees.Path, temp.Combine("resolved"), entries);
        var whole = new List<string>();

        Runs(answers, trees, temp.Combine("a", "19.9.9"));
        var first = await ToldAsync(null);
        var followed = await ToldAsync(first);

        Assert.Empty(whole);

        // The tree's build comes to run another SDK: its reading chooses that one's compiler, as a sync's does.
        Runs(answers, trees, temp.Combine("b", "19.9.7"));
        Assert.Null((await front.ReadingAsync(trees.Path, TestContext.Current.CancellationToken))!.Untold);
        var second = await ToldAsync(followed);

        Assert.Equal([CSharpSdkResolver.WholeToldByAnother], whole);
        Assert.Equal(2, front.Loads);
        Assert.NotEqual(first.GetType(), second.GetType());
        Assert.Equal(first.Given.Keys, second.Given.Keys);

        _ = await ToldAsync(second);
        Assert.Single(whole);

        async Task<CodeGraphGenerated> ToldAsync(CodeGraphGenerated? told)
        {
            var answer = await CodeGraphResolvers.GeneratingAsync(front, new CodeGraphGenerating(tree, files, told, []) { ToldWhole = whole.Add }, TestContext.Current.CancellationToken);
            Assert.Null(answer.Failed);
            return answer;
        }
    }

    /// <summary>
    /// A telling is followed only while the holding of the place it was made under lasts: the tree's SDK not told for a while -
    /// its reading asked then, no telling made - and told again, its resolver holds the place anew, having forgotten the
    /// records it saw move, so the sync that follows tells every project, said once why - the one whose record moved
    /// meanwhile as a whole telling tells it, one whose record did not as it was told - and the next follows that one, saying none. A comparison, which
    /// asks nothing of what moved, holds what the telling it follows read, and says none.
    /// </summary>
    [Fact]
    public async Task ATellingMadeBeforeItsPlaceWasLetGo_IsNotFollowed_ThoughTheSameCompilerHoldsItAgain()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        const string Project = "App/App.csproj";
        const string Still = "Still/Still.csproj";
        var text = new MsbuildProject { BuildWrites = false }.Text;
        var entries = CSharpTrees.Write(
            temp,
            (Project, text),
            ("App/A.cs", "public static class A { public static int B() => 1; }\n"),
            (Still, text),
            ("Still/C.cs", "public static class C { public static int D() => 1; }\n"));
        var reader = CodeGraphExtractors.OfThisBuild.ClaimantsOf(Project)[0].Extractor;
        var files = new[] { Project, Still }.ToDictionary(path => path, path => new CodeGraphFile(path, reader.Language, reader.Extract(new CodeFileInput(path, text))), StringComparer.Ordinal);
        var front = new CSharpSdkResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);
        var whole = new List<string>();
        Restored("Still", 3);

        // The project's record is seen to move more often before the telling than after the place is held again.
        for (var version = 4; version < 9; version++)
        {
            await MovedAsync(version);
        }

        var told = await ToldAsync(null);
        var before = ReadBy(told);
        _ = await ToldAsync(told);
        Assert.Empty(whole);

        // No SDK is told for a while, so the tree is read by the compiler the tool ships with, and no telling is made.
        build.Sdk = false;
        File.WriteAllText(temp.Combine("global.json"), "{ }\n");
        Assert.Null((await front.ReadingAsync(temp.Path, TestContext.Current.CancellationToken))!.Untold);
        File.Delete(temp.Combine("global.json"));
        build.Sdk = true;
        await MovedAsync(9);

        Assert.Equal(before, ReadBy(await ToldAsync(told, comparing: true)));
        Assert.Empty(whole);

        var again = await ToldAsync(told);

        Assert.Equal([CSharpSdkResolver.WholeToldBeforeLetGo], whole);
        Assert.Equal(1, front.Loads);
        Assert.NotEqual(before, ReadBy(again));
        Assert.Equal(ReadBy(await ToldAsync(null)), ReadBy(again));
        Assert.Equal(ReadBy(told, Still), ReadBy(again, Still));

        _ = await ToldAsync(again);
        Assert.Single(whole);

        // The project's restore writes other assets, which a sync's bind records.
        async Task MovedAsync(int version)
        {
            Restored("App", version);
            _ = await CSharpTrees.BoundByAsync(front, build, temp, entries);
        }

        void Restored(string project, int version)
        {
            Directory.CreateDirectory(temp.Combine(project, "obj"));
            File.WriteAllText(temp.Combine(project, "obj", "project.assets.json"), $"{{\n  \"version\": {version}\n}}\n");
        }

        async Task<CodeGraphGenerated> ToldAsync(CodeGraphGenerated? follows, bool comparing = false)
        {
            var tree = new CodeGraphTree(temp.Path, temp.Combine(".resolved"), entries);
            var answer = await CodeGraphResolvers.GeneratingAsync(front, new CodeGraphGenerating(tree, files, follows, []) { Comparing = comparing, ToldWhole = whole.Add }, TestContext.Current.CancellationToken);
            Assert.Null(answer.Failed);
            return answer;
        }

        // What a project's telling was told by, of a type of the load context of the SDK's own compiler.
        static string ReadBy(CodeGraphGenerated telling, string project = Project)
        {
            var read = telling.GetType().GetProperty(nameof(CSharpGeneratorsTold.Read), BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(telling);
            return Assert.IsAssignableFrom<IReadOnlyDictionary<string, string>>(read)[project];
        }
    }

    /// <summary>Puts a copy of the compiler the tool ships with in each of the SDK folders <paramref name="sdks"/>.</summary>
    private static void Compilers(params string[] sdks)
    {
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;

        foreach (var sdk in sdks)
        {
            var bincore = Path.Combine(sdk, "Roslyn", "bincore");
            Directory.CreateDirectory(bincore);

            foreach (var name in CSharpCompilers.CompilerAssemblies)
            {
                File.Copy(Path.Combine(shipped, name + ".dll"), Path.Combine(bincore, name + ".dll"));
            }
        }
    }

    /// <summary>Has the build of the tree at <paramref name="trees"/> run the SDK at <paramref name="sdk"/>, as <paramref name="answers"/> say it: its global.json a choice asked anew.</summary>
    private static void Runs(Dictionary<string, string> answers, TempDirectory trees, string sdk)
    {
        var version = Path.GetFileName(sdk);
        answers["--version"] = version + "\n";
        answers["--info"] = $" {CSharpCompilers.BasePath}   {sdk}\n";
        File.WriteAllText(Path.Combine(trees.Path, "global.json"), $"{{ \"sdk\": {{ \"version\": \"{version}\" }} }}\n");
    }

    /// <summary>
    /// The front asked to bind a tree whose SDK holds no compiler, or whose SDK's compiler lacks what
    /// the binding calls of it - as a sync of such a tree that holds a project asks it too, with no C# file it read left to
    /// bind - fails, and each C# file it was to bind is bound to nothing with that why, the one the compilers give - never bound by the compiler the tool ships with.
    /// </summary>
    [Fact]
    public async Task ATreeTheFrontCannotBind_HasEachFileBoundToNothing_WithTheCompilersWhy()
    {
        using var temp = new TempDirectory();
        var empty = temp.Combine("empty", "19.9.9");
        var stub = temp.Combine("stub", "19.9.9");
        var stubbed = Path.Combine(stub, "Roslyn", "bincore");
        Directory.CreateDirectory(empty);
        Directory.CreateDirectory(stubbed);
        File.Copy(Emit(temp, "stubs", "Microsoft.CodeAnalysis", "namespace Microsoft.CodeAnalysis { public class Nothing { } }"), Path.Combine(stubbed, "Microsoft.CodeAnalysis.dll"));
        File.Copy(Emit(temp, "stubs-csharp", "Microsoft.CodeAnalysis.CSharp", "namespace Microsoft.CodeAnalysis.CSharp { public class Nothing { } }"), Path.Combine(stubbed, "Microsoft.CodeAnalysis.CSharp.dll"));
        using var trees = new TempDirectory();
        var tree = trees.Path;
        var entries = CSharpTrees.Write(trees, ("P.csproj", new MsbuildProject().Text), ("A.cs", "public static class A { public static int B() => 1; }\n"));

        foreach (var info in new[] { $" {CSharpCompilers.BasePath}   {empty}\n", $" {CSharpCompilers.BasePath}   {stub}\n" })
        {
            var answers = new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n", ["--info"] = info };
            var compilers = new CSharpCompilers(new AskedDotnet(answers), CSharpTrees.Files, TestHost.System);
            var compiler = await compilers.OfAsync(tree, TestContext.Current.CancellationToken);
            var why = compiler.Unbound!;
            var resolvers = new CodeGraphResolvers([new CSharpSdkResolver(new AskedDotnet(answers), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System)], new AskedDotnet(answers));

            var binding = await resolvers.BindAsync(resolvers.All[0], new CodeGraphTree(tree, temp.Combine("resolved"), entries), _ => null, resolvers.Preparation(), TestContext.Current.CancellationToken);

            Assert.Null(compiler.Make);
            Assert.Equal($"its resolver failed: {why}", binding.Failed);
            Assert.Equal([$"its resolver failed: {why}"], binding.Files["A.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.Unbound).Select(mark => mark.Why));
        }
    }

    /// <summary>
    /// The SDK a build runs is asked from the folder each build is run in, and what a failed <c>dotnet</c> said is its why: a
    /// failed <c>--version</c> says none is chosen there, one that writes nothing that it named no version - <c>--info</c> not
    /// asked of either -, a failed <c>--info</c> that where the SDK is installed cannot be told,
    /// each with the error it wrote.
    /// </summary>
    [Fact]
    public async Task ADotnetThatFails_SaysWhyTheSdkCannotBeTold_InTheFolderItWasAskedIn()
    {
        using var temp = new TempDirectory();
        var versionless = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "A compatible .NET SDK was not found.\n" });
        var silent = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "\n \n" });
        var infoless = new AskedDotnet(new Dictionary<string, string>(StringComparer.Ordinal) { ["--version"] = "19.9.9\n" }, new Dictionary<string, string>(StringComparer.Ordinal) { ["--info"] = "it could not say\n" });

        Assert.Equal(
            (null, $"the SDK its build runs in '{temp.Path}' cannot be told: 'dotnet --version' failed: A compatible .NET SDK was not found."),
            await new CSharpCompilers(versionless, CSharpTrees.Files, TestHost.System).SdkAsync(temp.Path, TestContext.Current.CancellationToken));
        Assert.Equal(
            (null, $"where the SDK '19.9.9' its build runs in '{temp.Path}' is installed cannot be told: 'dotnet --info' failed: it could not say"),
            await new CSharpCompilers(infoless, CSharpTrees.Files, TestHost.System).SdkAsync(temp.Path, TestContext.Current.CancellationToken));
        Assert.Equal(
            (null, $"the SDK its build runs in '{temp.Path}' cannot be told: 'dotnet --version' named no version"),
            await new CSharpCompilers(silent, CSharpTrees.Files, TestHost.System).SdkAsync(temp.Path, TestContext.Current.CancellationToken));
        Assert.Equal(new List<(string, string?, string?)> { ("--version", temp.Path, null) }, versionless.Asked);
        Assert.Equal(new List<(string, string?, string?)> { ("--version", temp.Path, null) }, silent.Asked);
        Assert.Equal(new List<(string, string?, string?)> { ("--version", temp.Path, null), ("--info", temp.Path, "en") }, infoless.Asked);
    }

    /// <summary>
    /// An SDK's compiler a run loads holds none of its files open - each read whole and loaded from what was read, so the
    /// folder can be taken by any program after.
    /// </summary>
    [Fact]
    public void AnSdksCompilerLoaded_HoldsNoFileOfItOpen()
    {
        using var temp = new TempDirectory();
        var shipped = Path.GetDirectoryName(typeof(Compilation).Assembly.Location)!;
        var folder = temp.Combine("19.9.9", "Roslyn", "bincore");
        Directory.CreateDirectory(folder);

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            File.Copy(Path.Combine(shipped, name + ".dll"), Path.Combine(folder, name + ".dll"));
        }

        var fit = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System).Of(new DotnetSdk("19.9.9", temp.Combine("19.9.9")));
        var resolver = fit.Make!(Substitute.For<IProcessRunner>(), CSharpTrees.Files, new HarnessFactory().OrchestrationStore);

        Assert.NotSame(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(resolver.GetType().Assembly));

        foreach (var name in CSharpCompilers.CompilerAssemblies)
        {
            using var alone = new FileStream(Path.Combine(folder, name + ".dll"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(alone.CanWrite);
        }
    }

    /// <summary>
    /// A member of a generic type of the compiler's that the part calls with a type parameter of its own is looked for on the
    /// generic type itself, by its name and kind: a compiler holding it lacks nothing, one without it has it named.
    /// </summary>
    [Fact]
    public void AMemberOfAGenericTypeThePartCallsWithItsOwnTypeParameter_IsLookedForOnTheGenericType()
    {
        using var temp = new TempDirectory();
        const string Holding = "namespace Microsoft.CodeAnalysis { public class Box<T> { public static int Count(T item) => 1; } }";
        var contract = Emit(temp, "contract", "Microsoft.CodeAnalysis", Holding);
        var whole = Emit(temp, "whole", "Microsoft.CodeAnalysis", Holding);
        var lacking = Emit(temp, "lacking", "Microsoft.CodeAnalysis", "namespace Microsoft.CodeAnalysis { public class Box<T> { } }");
        var part = Emit(temp, "part", "Part", "public static class Use { public static int Run<T>(T item) => Microsoft.CodeAnalysis.Box<T>.Count(item); }", contract);
        var compilers = new CSharpCompilers(Substitute.For<IProcessRunner>(), CSharpTrees.Files, TestHost.System);

        foreach (var (compiler, lacks) in new (string Compiler, string[] Lacks)[] { (whole, []), (lacking, ["Microsoft.CodeAnalysis.Box`1.Count"]) })
        {
            var context = new Older(compiler);

            using var image = File.OpenRead(part);
            Assert.Equal(lacks, compilers.Lacking(context.LoadFromStream(image), part));
        }
    }

    /// <summary>The assembly at <paramref name="path"/> rewritten in place under another MVID: the same image, read as another build of it.</summary>
    private static void Remade(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var before = IdOf(bytes);
        var mvid = Guid.Parse(before["mvid:".Length..], System.Globalization.CultureInfo.InvariantCulture).ToByteArray();
        var other = Guid.NewGuid().ToByteArray();

        for (var at = bytes.AsSpan().IndexOf(mvid); at >= 0; at = bytes.AsSpan().IndexOf(mvid))
        {
            other.CopyTo(bytes, at);
        }

        File.WriteAllBytes(path, bytes);
        Assert.NotEqual(before, IdOf(bytes));

        // The id an image's bytes are read by, as a project's key reads the file.
        static string IdOf(byte[] bytes)
        {
            using var image = new MemoryStream(bytes);
            return CSharpAssemblyIds.Of(image);
        }
    }

    /// <summary>The assembly at <paramref name="path"/> rewritten in place as one built for the .NET runtime <paramref name="major"/>: the version it references that runtime's own assembly by.</summary>
    private static void OfRuntime(string path, int major)
    {
        var bytes = File.ReadAllBytes(path);

        using var image = new PEReader(new MemoryStream(bytes));
        var metadata = image.GetMetadataReader();
        var runtime = metadata.AssemblyReferences.Single(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name) == "System.Runtime");
        var row = image.PEHeaders.MetadataStartOffset + metadata.GetTableMetadataOffset(TableIndex.AssemblyRef) + ((MetadataTokens.GetRowNumber(runtime) - 1) * metadata.GetTableRowSize(TableIndex.AssemblyRef));

        // A reference's row begins with its version: major, minor, build and revision, two bytes each.
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(row), checked((ushort)major));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(row + sizeof(ushort)), 0);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>A file system that cannot read <paramref name="image"/>: held by another process.</summary>
    private sealed class UnreadImage(IFileSystem inner, string image) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => string.Equals(path, image, StringComparison.Ordinal) ? throw new IOException("the file is held by another process.") : base.OpenRead(path);
    }

    /// <summary>A file system that stops a read of the image <paramref name="image"/>, a stop as a caller's token gives it.</summary>
    private sealed class StoppedImage(IFileSystem inner, string image) : PassThroughFileSystem(inner)
    {
        /// <summary>How many reads of it were stopped.</summary>
        public int Seen { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (!string.Equals(path, image, StringComparison.Ordinal))
            {
                return base.OpenRead(path);
            }

            Seen++;
            throw new OperationCanceledException(new CancellationToken(canceled: true));
        }
    }

    /// <summary>A resolver of C# that binds nothing and keeps each place it is told to forget, in the order told.</summary>
    private sealed class ToldResolver : ICodeGraphResolver
    {
        /// <summary>Each place it was told to forget.</summary>
        public List<string> Forgotten { get; } = [];

        /// <inheritdoc/>
        public string Language => CSharpExtractor.Name;

        /// <inheritdoc/>
        public IResolverPreparationEntry? Preparation => null;

        /// <inheritdoc/>
        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Task.FromResult(new CodeGraphJudgement([]));

        /// <inheritdoc/>
        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, CodeGraphBoundFile>>(new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal));

        /// <inheritdoc/>
        public void Dropped(string place) => Forgotten.Add(place);
    }

    /// <summary>A <c>dotnet</c> that answers each question by its one argument, recording each question, the folder it was asked in and the language it was asked in; a question asked under a stop is stopped, as a process run is. It is found where <see cref="At"/> says.</summary>
    /// <param name="answers">What it writes to each question.</param>
    /// <param name="errors">What it writes to its error stream to each question it fails, exiting 1; none where none is given.</param>
    private sealed class AskedDotnet(IReadOnlyDictionary<string, string> answers, IReadOnlyDictionary<string, string>? errors = null) : IProcessRunner
    {
        /// <summary>Each question asked: its argument, the folder and the language variable given.</summary>
        public List<(string Argument, string? Folder, string? Language)> Asked { get; } = [];

        /// <inheritdoc/>
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var argument = Assert.Single(request.Arguments);
            Asked.Add((argument, request.WorkingDirectory, request.Environment.GetValueOrDefault(CSharpCompilers.UiLanguage)));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(errors?.GetValueOrDefault(argument) is { } error
                ? new ProcessResult(1, string.Empty, error, TimeSpan.Zero, TimedOut: false)
                : new ProcessResult(0, answers[argument], string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        /// <summary>Where the <c>dotnet</c> it is found as is; its own name where none is given.</summary>
        public string? At { get; set; }

        /// <inheritdoc/>
        public ProgramLocation Locate(string command) => new(command, ProgramFound.OnPath, At ?? command);

        /// <inheritdoc/>
        public ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>A <c>dotnet</c> that answers as <paramref name="inner"/> does, but whose first question is held until the stop it was asked under.</summary>
    private sealed class HeldDotnet(AskedDotnet inner) : IProcessRunner
    {
        private int _asked;

        /// <summary>Set once its first question was asked.</summary>
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>How many times it was asked its version, the held question among them.</summary>
        public int Versions => 1 + inner.Asked.Count(question => question.Argument == "--version");

        /// <inheritdoc/>
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _asked) == 1)
            {
                Reached.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return await inner.RunAsync(request, cancellationToken);
        }

        /// <inheritdoc/>
        public ProgramLocation Locate(string command) => inner.Locate(command);

        /// <inheritdoc/>
        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>The compilers <paramref name="inner"/> loads, each said to be of version <paramref name="compiler"/>.</summary>
    private sealed class SaidCompilers(ICompilerLoader inner, string compiler) : ICompilerLoader
    {
        public Task<(string? Folder, string? Why)> SdkFolderAsync(string folder, CancellationToken cancellationToken) => Task.FromResult<(string?, string?)>((null, null));

        /// <inheritdoc/>
        public CompilerPart At(string folder) => inner.At(folder) is { Sdk: { } sdk, Unread: { } unread, Open: { } open } ? CompilerPart.Fit(sdk, compiler, unread, open) : inner.At(folder);
    }

    /// <summary>The compiler at any folder one that says by <paramref name="unread"/>, given its folder, why it does not read a command line, and compiles in no bind.</summary>
    private sealed class ReadingCompilers(Func<string, IReadOnlyList<string>, string, string?> unread) : ICompilerLoader
    {
        public Task<(string? Folder, string? Why)> SdkFolderAsync(string folder, CancellationToken cancellationToken) => Task.FromResult<(string?, string?)>((null, null));

        /// <inheritdoc/>
        public CompilerPart At(string folder)
            => CompilerPart.Fit("18.8.8", "18.8.8-compiler", (arguments, directory) => unread(folder, arguments, directory), (_, _, _) => throw new InvalidOperationException("no share of it is opened"));
    }

    /// <summary>The fixture: one SDK project of the framework this process runs on, its one file declaring what it calls.</summary>
    private static Dictionary<string, CodeGraphFileEntry> Fixture(TempDirectory temp) => CSharpTrees.Write(
        temp,
        ("Lib/Lib.csproj", new MsbuildProject { Frameworks = [Framework] }.Text),
        ("Lib/Pages.cs", "namespace Lib;\n\npublic interface IPage { string Name(); }\n\npublic sealed class Home : IPage { public string Name() => \"home\"; }\n\npublic static class Pages { public static IPage Make() => new Home(); }\n"));

    /// <summary>Compiles <paramref name="source"/> into the assembly <paramref name="name"/>, in its own folder <paramref name="folder"/> below <paramref name="temp"/>, and gives its path.</summary>
    private static string Emit(TempDirectory temp, string folder, string name, string source, params string[] references)
    {
        var path = temp.Combine(folder, name + ".dll");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var compilation = CSharpCompilation.Create(
            name,
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
            [.. CSharpTrees.Framework.Concat(references).Select(file => MetadataReference.CreateFromFile(file))],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var emitted = compilation.Emit(path, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return path;
    }

    /// <summary>A load context whose <c>Microsoft.CodeAnalysis</c> is the one at <paramref name="compiler"/>, read whole, everything else the process's own.</summary>
    private sealed class Older(string compiler) : AssemblyLoadContext("older compiler", isCollectible: false)
    {
        /// <inheritdoc/>
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name != "Microsoft.CodeAnalysis")
            {
                return null;
            }

            using var stream = File.OpenRead(compiler);
            return LoadFromStream(stream);
        }
    }
}
